using NumVec2 = System.Numerics.Vector2;
using POE2Radar.Core.Game;
using POE2Radar.Core.Pathfinding;
using POE2Radar.Overlay.Input;

#pragma warning disable IDE1006 // camelCase method names are intentional for JavaScript API ergonomics

namespace POE2Radar.Overlay.Scripting;

public sealed class NavApi
{
    private const float CacheDestTolerance = 12f;
    private const float CrossTrackReplanThreshold = 36f;
    private const double CacheMaxAgeMs = 120_000.0;
    private const int DynamicBlockedTtlSec = 12;

    private readonly ScriptHostContext _ctx;
    private readonly GameApi _game;
    private readonly PlayerApi _player;
    private readonly WorldApi _world;
    private readonly InputApi _input;
    private readonly UiApi _ui;
    private readonly Func<IDictionary<string, object?>?, object> _clearNearby;
    private readonly Func<object> _dodgeHazard;

    private uint _cachedAreaHash;
    private uint _wallClearanceAreaHash;
    private byte[]? _wallClearanceCost;
    private int _wallClearanceW;
    private int _wallClearanceH;
    private int _wallClearanceRev = -1;
    private uint _dynamicBlockedAreaHash;
    private int _dynamicBlockedTerrainRev = -1;
    private readonly Dictionary<int, DateTime> _dynamicBlocked = new();
    private readonly Dictionary<uint, int> _gateDoorAttempts = new();
    private uint _gateDoorAreaHash;
    private bool _inGateDoorInteract;
    private readonly KnownMapCoveragePlanner _knownMapPlanner = new();
    private readonly FrontierCommitmentController _frontier = new();
    private NumVec2 _lastStepTarget;
    private NumVec2 _cachedDest;
    private DateTime _cachedAtUtc = DateTime.MinValue;
    private DateTime _lastBlindReplanUtc = DateTime.MinValue;
    private int _cachedTerrainRev = -1;
    private bool _cachedPathIsGateBridge;
    private bool _cachedPathReachedGoal;
    private List<(int X, int Y)>? _cachedPoints;
    private int _cachedPathIdx;

    internal NavApi(
        ScriptHostContext ctx,
        GameApi game,
        PlayerApi player,
        WorldApi world,
        InputApi input,
        UiApi ui,
        Func<IDictionary<string, object?>?, object> clearNearby,
        Func<object> dodgeHazard)
    {
        _ctx = ctx;
        _game = game;
        _player = player;
        _world = world;
        _input = input;
        _ui = ui;
        _clearNearby = clearNearby;
        _dodgeHazard = dodgeHazard;
    }

    public object findPath(double destX, double destY, int maxNodes = 400_000)
    {
        var s = _ctx.Snap();
        if (s.Terrain is not { } t)
            return new { found = false, distance = 0.0, points = Array.Empty<object>() };

        var clearance = GetOrBuildWallClearance(s.AreaHash, t);
        var res = AStarPathfinder.FindGlobalPath(
            t.Walkable, t.Width, t.Height,
            (int)MathF.Round(s.PlayerGrid.X), (int)MathF.Round(s.PlayerGrid.Y),
            (int)MathF.Round((float)destX), (int)MathF.Round((float)destY),
            dangerCost: clearance, dangerWeight: 1.5f, maxNodes: maxNodes);

        if (res is not { Path: var pr })
            return new { found = false, reachedGoal = false, isGateBridge = false, distance = 0.0, points = Array.Empty<object>() };

        var simple = SimplifyPath(t, pr.Points);
        return new
        {
            found = true,
            reachedGoal = res.Value.ReachedGoal,
            isGateBridge = res.Value.IsGateBridge,
            distance = Math.Round(pr.GridDistance, 1),
            points = simple.Select(p => new { x = p.X, y = p.Y }).ToArray(),
        };
    }

    public void setHighlight(double destX, double destY, string? label = null)
    {
        var s = _ctx.Snap();
        if (s.Terrain is not { } t) { _ctx.Runtime.SetScriptPathHighlight(null, label); return; }
        var clearance = GetOrBuildWallClearance(s.AreaHash, t);
        var res = AStarPathfinder.FindGlobalPath(t.Walkable, t.Width, t.Height,
            (int)MathF.Round(s.PlayerGrid.X), (int)MathF.Round(s.PlayerGrid.Y),
            (int)MathF.Round((float)destX), (int)MathF.Round((float)destY),
            dangerCost: clearance, dangerWeight: 1.5f, maxNodes: 400_000);
        _ctx.Runtime.SetScriptPathHighlight(
            res is { Path: var pr } ? SimplifyPath(t, pr.Points) : null,
            label);
    }

    public void clearHighlight()
    {
        _ctx.Runtime.SetScriptPathHighlight(null, null);
        _ctx.Runtime.SetScriptLookahead(null);
    }

    public object stepToward(double destX, double destY, IDictionary<string, object?>? opts = null)
    {
        var hold = false;
        return StepTowardCore(destX, destY, opts, holdDragMode: false, ref hold);
    }

    private object StepTowardCore(
        double destX,
        double destY,
        IDictionary<string, object?>? opts,
        bool holdDragMode,
        ref bool holdingLmb,
        bool allowApproachTarget = false)
    {
        var s = _ctx.Snap();
        var moveKey = ScriptHostContext.OptString(opts, "moveKey", "LMB");
        var stepGrid = ScriptHostContext.OptDouble(opts, "stepGrid", 22);
        var arriveDist = ScriptHostContext.OptDouble(opts, "arriveDist", 10);
        var holdMs = ScriptHostContext.OptInt(opts, "holdMs", 200);
        var label = ScriptHostContext.OptString(opts, "label", $"Script ({destX:F0},{destY:F0})");

        var destVec = new NumVec2((float)destX, (float)destY);
        var dist = (destVec - s.PlayerGrid).Length();
        if (dist <= arriveDist)
            return new { moved = false, arrived = true, unreachable = false, dist = Math.Round(dist, 1), nextX = destX, nextY = destY, screenX = 0, screenY = 0 };

        var isCaravanTown = IsCaravanTown(s.AreaCode);
        if (isCaravanTown)
        {
            // Look further down Ardura Caravan gangplanks so fresh LMB holds land past deck guards/NPCs.
            stepGrid = dist > 30f ? Math.Max(stepGrid, 38.0) : Math.Max(stepGrid, 24.0);
        }

        double nextX = destX, nextY = destY;
        if (s.Terrain is { } t)
        {
            var points = GetOrComputePath(s, t, destVec, out var startIdx, out var projPos);
            if (points != null && points.Count > 1)
            {
                // Single-source Route Telemetry: render remaining global route from player position to destination
                var remaining = BuildRemainingRouteForOverlay(s.PlayerGrid, points, startIdx);
                _ctx.Runtime.SetScriptPathHighlight(remaining, label);

                var chosen = SelectPurePursuitLookahead(t, points, startIdx, projPos, s.PlayerGrid, (float)stepGrid, out var hadVisibleLookahead);
                if (!hadVisibleLookahead && (_ctx.Clock.UtcNow - _lastBlindReplanUtc).TotalMilliseconds >= 2500.0)
                {
                    // Cached route vertex was behind a wall/cliff (e.g. U-turn corridor or client knockback);
                    // throttle replans so narrow bridges/catwalks never trigger full-map A* storms every tick.
                    _lastBlindReplanUtc = _ctx.Clock.UtcNow;
                    InvalidateCache();
                    var freshPts = GetOrComputePath(s, t, destVec, out var freshIdx, out var freshProj);
                    if (freshPts != null && freshPts.Count > 1)
                    {
                        points = freshPts;
                        startIdx = freshIdx;
                        projPos = freshProj;
                        remaining = BuildRemainingRouteForOverlay(s.PlayerGrid, points, startIdx);
                        _ctx.Runtime.SetScriptPathHighlight(remaining, label);
                        chosen = SelectPurePursuitLookahead(t, points, startIdx, projPos, s.PlayerGrid, (float)stepGrid, out _);
                    }
                }
                nextX = chosen.X;
                nextY = chosen.Y;
                _ctx.Runtime.SetScriptLookahead(chosen);
            }
            else
            {
                _ctx.Runtime.SetScriptLookahead(null);
                // Never blindly click straight through a solid wall when A* finds no path.
                var px = Math.Clamp((int)MathF.Round(s.PlayerGrid.X), 0, t.Width - 1);
                var py = Math.Clamp((int)MathF.Round(s.PlayerGrid.Y), 0, t.Height - 1);
                var (spx, spy) = AStarPathfinder.NearestWalkable(t.Walkable, t.Width, t.Height, px, py);
                var gx = Math.Clamp((int)MathF.Round((float)destX), 0, t.Width - 1);
                var gy = Math.Clamp((int)MathF.Round((float)destY), 0, t.Height - 1);
                if (!AStarPathfinder.HasLineOfSight(t.Walkable, t.Width, t.Height, spx, spy, gx, gy))
                {
                    return new { moved = false, arrived = false, unreachable = true, dist = Math.Round(dist, 1), nextX = (double)s.PlayerGrid.X, nextY = (double)s.PlayerGrid.Y, screenX = 0, screenY = 0 };
                }
            }
        }

        _lastStepTarget = new NumVec2((float)nextX, (float)nextY);
        var onNarrowChoke = !isCaravanTown
            && s.Terrain is { } ht
            && IsNarrowWalkableChoke(ht, (int)MathF.Round(s.PlayerGrid.X), (int)MathF.Round(s.PlayerGrid.Y), maxRatio: 0.62f);
        if (isCaravanTown)
        {
            // G2_town (Ardura Caravan) gangplanks pause/snap PlayerGrid on rapid cursor re-targeting;
            // steady fixed-cursor LMB holds (no 95ms MouseMove jitter) cross seams cleanly.
            holdMs = dist > 30f ? Math.Max(holdMs, 950) : Math.Max(holdMs, 450);
        }
        else if (onNarrowChoke)
        {
            // Narrow hairpin bridges (e.g. G2_10_1 catwalks) stall under 95ms hold-drag cursor jitter;
            // discrete >=320ms LMB holds match diag_bridge.js (cleared 135 cells in 2.1s).
            holdMs = Math.Max(holdMs, 320);
        }
        var effectiveHoldDrag = holdDragMode && !onNarrowChoke;
        var (clickSx, clickSy) = ComputeSafeMoveScreenPoint(
            s, nextX, nextY,
            holdingMoveDrag: holdingLmb,
            skipAvoidNearGx: allowApproachTarget ? destX : double.NaN,
            skipAvoidNearGy: allowApproachTarget ? destY : double.NaN);
        var needPreRelease = holdingLmb && (
            !s.IsFocused
            || s.ModalOverlay is { IsOpen: true }
            || (_ctx.IsLiveNativeInput && _ctx.EffectiveInput.Capabilities.OccupiesPhysicalMouse
                && SendInputNative.IsUserMouseYielding(_ctx.Clock.UtcNow)));
        if (needPreRelease)
        {
            _ctx.EffectiveInput.MouseUp(MouseButton.Left);
            holdingLmb = false;
        }
        if (_ctx.EnsureInputReady($"stepToward ({nextX:F0},{nextY:F0}) -> screen({clickSx},{clickSy}) key={moveKey}", needsMouse: true))
        {
            if (SendInputNative.TryParseKey(moveKey, out var vk, out var mb))
            {
                if (mb is { } btn)
                {
                    if (effectiveHoldDrag && btn == MouseButton.Left && !_ctx.DryRun)
                    {
                        _ctx.EffectiveInput.MouseMove(clickSx, clickSy);
                        if (!holdingLmb)
                        {
                            _ctx.EffectiveInput.MouseDown(MouseButton.Left);
                            holdingLmb = true;
                        }
                    }
                    else
                    {
                        if (holdingLmb)
                        {
                            _ctx.EffectiveInput.MouseUp(MouseButton.Left);
                            holdingLmb = false;
                        }
                        _ctx.EffectiveInput.MouseClick(clickSx, clickSy, btn, holdMs, _ctx.CancellationToken);
                    }
                }
                else
                {
                    if (holdingLmb)
                    {
                        _ctx.EffectiveInput.MouseUp(MouseButton.Left);
                        holdingLmb = false;
                    }
                    _ctx.EffectiveInput.MouseMove(clickSx, clickSy);
                    _ctx.EffectiveInput.Tap(vk, holdMs, _ctx.CancellationToken);
                }
            }
        }
        else if (holdingLmb)
        {
            _ctx.EffectiveInput.MouseUp(MouseButton.Left);
            holdingLmb = false;
        }
        return new { moved = true, arrived = false, unreachable = false, dist = Math.Round(dist, 1), nextX, nextY, screenX = clickSx, screenY = clickSy };
    }

    public object moveTo(double destX, double destY, IDictionary<string, object?>? opts = null)
        => MoveToInternal(destX, destY, opts, onAfterCombat: null, shouldAbortEarly: null, onEnRouteTick: null);

    /// <summary>
    /// Pre-plans one complete global A* path on the known memory map to (<paramref name="destX"/>, <paramref name="destY"/>)
    /// and follows it monotonically while invoking mission hooks (target-found early exit, post-combat loot,
    /// and en-route quest/POI object interaction such as PrisonerCartDoor).
    /// </summary>
    internal object MoveToAlongPlannedRoute(
        double destX,
        double destY,
        IDictionary<string, object?>? opts,
        Func<bool>? shouldAbortEarly,
        Action? onAfterCombat,
        Func<bool>? onEnRouteTick)
        => MoveToInternal(destX, destY, opts, onAfterCombat, shouldAbortEarly, onEnRouteTick);

    private object MoveToInternal(
        double destX,
        double destY,
        IDictionary<string, object?>? opts,
        Action? onAfterCombat,
        Func<bool>? shouldAbortEarly,
        Func<bool>? onEnRouteTick)
    {
        var arriveDist = ScriptHostContext.OptDouble(opts, "arriveDist", 12);
        var timeoutMs = ScriptHostContext.OptInt(opts, "timeoutMs", 45000);
        var combatRadius = ScriptHostContext.OptDouble(opts, "combatRadius", 0);
        var stuckMs = ScriptHostContext.OptInt(opts, "stuckTimeoutMs", 1800);
        var maxStuckRecoveries = ScriptHostContext.OptInt(opts, "maxStuckRecoveries", 5);
        var stepDelayMs = ScriptHostContext.OptInt(opts, "stepDelayMs", 110);
        var dodgeHazards = ScriptHostContext.OptBool(opts, "dodgeHazards", true);
        var autoResurrect = ScriptHostContext.OptBool(opts, "autoResurrect", true);
        var label = ScriptHostContext.OptString(opts, "label", $"Route ({destX:F0},{destY:F0})");

        var startSnap = _ctx.Snap();
        var startAreaHash = startSnap.AreaHash;
        var isCaravanTown = IsCaravanTown(startSnap.AreaCode);
        if (isCaravanTown)
            stuckMs = Math.Max(stuckMs, 2800);
        var deadline = _ctx.Clock.UtcNow.AddMilliseconds(timeoutMs);
        var lastProgressAt = _ctx.Clock.UtcNow;
        var lastEnRouteTickAt = DateTime.MinValue;
        var lastDialogEscAt = DateTime.MinValue;
        var consecDialogEscCount = 0;
        var dlgSideSign = 1;
        var lastPos = startSnap.PlayerGrid;
        var netAnchorPos = startSnap.PlayerGrid;
        var netAnchorAt = _ctx.Clock.UtcNow;
        int circleRecoveries = 0;
        int steps = 0;
        int stuckRecoveries = 0;
        int terrainRefreshRetries = 0;
        int consecutiveClearLoops = 0;
        int gateApproachAttempts = 0;
        int deadEndHits = 0;

        // Pre-plan the full global route upfront on the known memory map so the user sees the entire
        // planned navigation line immediately and Regulated Pure Pursuit tracks it monotonically.
        if (startSnap.Terrain is { } initTerrain)
        {
            var destVec = new NumVec2((float)destX, (float)destY);
            var planned = GetOrComputePath(startSnap, initTerrain, destVec, out var initIdx, out _);
            if (planned is { Count: > 1 })
                _ctx.Runtime.SetScriptPathHighlight(BuildRemainingRouteForOverlay(startSnap.PlayerGrid, planned, initIdx), label);
        }
        var netAnchorRemArc = ComputeRemainingArcLength(startSnap.PlayerGrid);
        var bestRemArc = netAnchorRemArc;

        var moveKeyOpt = ScriptHostContext.OptString(opts, "moveKey", "LMB");
        var useHoldDrag = !_ctx.DryRun && !isCaravanTown && string.Equals(moveKeyOpt, "LMB", StringComparison.OrdinalIgnoreCase);
        var holdingLmb = false;
        void ReleaseHeldLmb()
        {
            if (!holdingLmb) return;
            _ctx.EffectiveInput.MouseUp(MouseButton.Left);
            holdingLmb = false;
        }

        try
        {
        while (_ctx.Clock.UtcNow <= deadline)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            var s = _ctx.Snap();
            if (!s.InGame) return new { arrived = false, reason = "not_in_game", dist = 0.0, steps };
            if (s.AreaHash != startAreaHash) return new { arrived = false, reason = "zone_changed", dist = 0.0, steps };

            if (_player.isDead() || _ui.isResurrectOpen())
            {
                if (autoResurrect)
                {
                    _ctx.Log("[NAV] 检测到角色死亡，尝试点击重生");
                    _ui.clickResurrect();
                }
                return new { arrived = false, reason = "player_died", dist = Math.Round((new NumVec2((float)destX, (float)destY) - s.PlayerGrid).Length(), 1), steps };
            }

            if (shouldAbortEarly is not null && shouldAbortEarly())
            {
                clearHighlight();
                return new { arrived = false, reason = "target_spotted", dist = Math.Round((new NumVec2((float)destX, (float)destY) - s.PlayerGrid).Length(), 1), steps };
            }

            if (!_ctx.DryRun && _ui.isDialogOpen() && (_ctx.Clock.UtcNow - lastDialogEscAt).TotalMilliseconds >= 600.0)
            {
                ReleaseHeldLmb();
                var nowDlg = _ctx.Clock.UtcNow;
                consecDialogEscCount = (nowDlg - lastDialogEscAt).TotalMilliseconds <= 4000.0 ? consecDialogEscCount + 1 : 1;
                lastDialogEscAt = nowDlg;
                _ctx.Log("[NAV] 移动途中检测到意外 NPC 对话框阻塞，自动按 ESC 关闭");
                _input.tap("ESCAPE", 45);
                _ctx.Sleep(180);
                if (consecDialogEscCount >= 2 && s.WindowWidth > 0 && s.WindowHeight > 0)
                {
                    var ang = ((consecDialogEscCount - 2) * 0.785398f) + (dlgSideSign > 0 ? 0.55f : -0.55f);
                    var rad = Math.Min(260, 170 + (consecDialogEscCount - 2) * 20);
                    var sx = s.WindowX + s.WindowWidth / 2 + (int)Math.Round(MathF.Cos(ang) * rad);
                    var sy = s.WindowY + s.WindowHeight / 2 + (int)Math.Round(MathF.Sin(ang) * rad);
                    _ctx.Log($"[NAV] 连续误点路边 NPC (#{consecDialogEscCount})，侧移至 ({sx},{sy}) 绕开点击框");
                    _input.click(sx, sy, "left", 50);
                    _ctx.Sleep(240);
                }
                continue;
            }

            if (dodgeHazards && _world.inHazard())
            {
                ReleaseHeldLmb();
                _dodgeHazard();
                _ctx.Sleep(120);
                continue;
            }

            var dist = (new NumVec2((float)destX, (float)destY) - s.PlayerGrid).Length();
            if (dist <= arriveDist)
            {
                clearHighlight();
                return new { arrived = true, reason = "arrived", dist = Math.Round(dist, 1), steps };
            }

            var endpointAction = TryHandleGateBridgeOrDeadEnd(
                s, startAreaHash, destX, destY, arriveDist, onEnRouteTick,
                ref gateApproachAttempts, ref deadEndHits);
            if (endpointAction == PathEndpointAction.Continue)
            {
                var postSnap = _ctx.Snap();
                lastProgressAt = _ctx.Clock.UtcNow;
                lastPos = postSnap.PlayerGrid;
                netAnchorPos = postSnap.PlayerGrid;
                netAnchorAt = _ctx.Clock.UtcNow;
                netAnchorRemArc = ComputeRemainingArcLength(postSnap.PlayerGrid);
                continue;
            }
            if (endpointAction == PathEndpointAction.AbortGateApproach)
            {
                _ctx.Sleep(240);
                return new { arrived = false, reason = "gate_approach_reached", dist = Math.Round(dist, 1), steps };
            }
            if (endpointAction == PathEndpointAction.AbortDeadEnd)
            {
                clearHighlight();
                return new { arrived = false, reason = "unreachable_deadend", dist = Math.Round(dist, 1), steps };
            }

            if (combatRadius > 0)
            {
                if (HasEngageableMonsterNearby(s, combatRadius))
                {
                    ReleaseHeldLmb();
                    var encOpts = opts is not null
                        ? new Dictionary<string, object?>(opts, StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                    if (!encOpts.ContainsKey("caller"))
                        encOpts["caller"] = "nav.moveTo.encounter";
                    encOpts["radius"] = Math.Max(combatRadius, 48.0);
                    encOpts["combatTimeoutMs"] = Math.Min(22_000, Math.Max(6000, (int)(deadline - _ctx.Clock.UtcNow).TotalMilliseconds));
                    _clearNearby(encOpts);
                    // Reset stuck timer and step-rollback baseline after legitimate combat
                    onAfterCombat?.Invoke();
                    s = _ctx.Snap();
                    lastProgressAt = _ctx.Clock.UtcNow;
                    lastPos = s.PlayerGrid;
                    netAnchorPos = s.PlayerGrid;
                    netAnchorAt = _ctx.Clock.UtcNow;
                    netAnchorRemArc = ComputeRemainingArcLength(s.PlayerGrid);
                    lastEnRouteTickAt = _ctx.Clock.UtcNow;

                    // Never rush forward past surviving reachable monsters: re-engage up to 3 consecutive clear passes.
                    if (!_ctx.DryRun && HasEngageableMonsterNearby(s, combatRadius) && ++consecutiveClearLoops < 3)
                    {
                        _ctx.Sleep(80);
                        continue;
                    }
                }
                else
                {
                    consecutiveClearLoops = 0;
                }
            }

            // Independent ProgressChecker invariant: only reset lastProgressAt when onEnRouteTick actually
            // performed a real loot or POI interaction (never on idle 900ms polls, which would mask stuck detection!).
            if (onEnRouteTick is not null && (_ctx.Clock.UtcNow - lastEnRouteTickAt).TotalMilliseconds >= 900.0)
            {
                lastEnRouteTickAt = _ctx.Clock.UtcNow;
                if (holdingLmb) ReleaseHeldLmb();
                if (onEnRouteTick())
                {
                    _ctx.Runtime.RequestTerrainRefresh();
                    s = _ctx.Snap();
                    lastProgressAt = _ctx.Clock.UtcNow;
                    lastPos = s.PlayerGrid;
                    netAnchorPos = s.PlayerGrid;
                    netAnchorAt = _ctx.Clock.UtcNow;
                    netAnchorRemArc = ComputeRemainingArcLength(s.PlayerGrid);
                }
            }

            // Anti-circling / oscillation watchdog: moving >2.5 cells every 1.8s in a 30-cell loop
            // resets point-stall checks while making zero net progress along the global route.
            // Detect <34-cell net displacement AND <20-cell remaining-path reduction over 8s and break out!
            if (!_ctx.DryRun)
            {
                var curRemArc = ComputeRemainingArcLength(s.PlayerGrid);
                var netDisp = (s.PlayerGrid - netAnchorPos).Length();
                var arcGain = (float.IsFinite(netAnchorRemArc) && float.IsFinite(curRemArc))
                    ? (netAnchorRemArc - curRemArc)
                    : 0f;
                var newBestGain = (float.IsFinite(bestRemArc) && float.IsFinite(curRemArc))
                    ? (bestRemArc - curRemArc)
                    : 0f;
                if (newBestGain >= 20f)
                {
                    bestRemArc = curRemArc;
                    netAnchorPos = s.PlayerGrid;
                    netAnchorAt = _ctx.Clock.UtcNow;
                    netAnchorRemArc = curRemArc;
                    circleRecoveries = 0;
                }
                else if (arcGain >= 22f)
                {
                    netAnchorPos = s.PlayerGrid;
                    netAnchorAt = _ctx.Clock.UtcNow;
                    netAnchorRemArc = curRemArc;
                }
                else if (!float.IsFinite(netAnchorRemArc) && float.IsFinite(curRemArc))
                {
                    netAnchorRemArc = curRemArc;
                    if (!float.IsFinite(bestRemArc))
                        bestRemArc = curRemArc;
                }
                else if (netDisp >= 34f)
                {
                    // Displaced laterally/backwards (e.g. cornerUnstuck kick) without approaching the goal:
                    // move the anchor window forward without clearing circleRecoveries so ping-pong aborts cleanly.
                    netAnchorPos = s.PlayerGrid;
                    netAnchorAt = _ctx.Clock.UtcNow;
                    netAnchorRemArc = curRemArc;
                }
                else if (
                    ((_ctx.EffectiveInput.Capabilities.RequiresFocusFor(needsMouse: true)
                        || ReferenceEquals(_ctx.EffectiveInput.Capabilities, InputCapabilities.Virtual))
                        && !s.IsFocused)
                    || _ctx.LastPauseEndedUtc > netAnchorAt
                    || (_ctx.IsLiveNativeInput
                        && _ctx.EffectiveInput.Capabilities.OccupiesPhysicalMouse
                        && SendInputNative.IsUserMouseYielding(_ctx.Clock.UtcNow)))
                {
                    netAnchorAt = _ctx.Clock.UtcNow;
                }
                else if ((_ctx.Clock.UtcNow - netAnchorAt).TotalMilliseconds >= 8000.0)
                {
                    circleRecoveries++;
                    _ctx.Log($"[NAV][ANTI-CIRCLE] 检测到原地转圈/往返振荡 (#{circleRecoveries}/4: 8s 净位移={netDisp:F1}格, 路径推进={arcGain:F1}格, 剩余={curRemArc:F0}格)，标记动态障碍并重算全局路径");
                    if (circleRecoveries > 4)
                    {
                        clearHighlight();
                        return new { arrived = false, reason = "circling_aborted", dist = Math.Round(dist, 1), steps };
                    }
                    var onChoke = s.Terrain is { } act && IsNarrowWalkableChoke(act, (int)MathF.Round(s.PlayerGrid.X), (int)MathF.Round(s.PlayerGrid.Y), maxRatio: 0.62f);
                    // On #1 recovery (or narrow bridges/chokes), avoid stamping a dynamic wall that could seal
                    // the sole forward path during a transient PoE2 server rubberband/desync.
                    if (circleRecoveries >= 2 && !onChoke)
                    {
                        ReleaseHeldLmb();
                        MarkDynamicObstacleAhead(s, destX, destY, radius: 3);
                        PerformCornerUnstuck(s, destX, destY, circleRecoveries);
                    }
                    _ctx.Runtime.RequestTerrainRefresh();
                    InvalidateCache();
                    netAnchorPos = _ctx.Snap().PlayerGrid;
                    netAnchorAt = _ctx.Clock.UtcNow;
                    netAnchorRemArc = curRemArc;
                    lastProgressAt = _ctx.Clock.UtcNow;
                    _ctx.Sleep(180);
                    continue;
                }
            }

            if ((s.PlayerGrid - lastPos).Length() >= 2.5f)
            {
                lastPos = s.PlayerGrid;
                lastProgressAt = _ctx.Clock.UtcNow;
                stuckRecoveries = 0;
            }
            else if (!_ctx.DryRun && (
                ((_ctx.EffectiveInput.Capabilities.RequiresFocusFor(needsMouse: true)
                    || ReferenceEquals(_ctx.EffectiveInput.Capabilities, InputCapabilities.Virtual))
                    && !s.IsFocused)
                || _ctx.LastPauseEndedUtc > lastProgressAt
                || (_ctx.IsLiveNativeInput
                    && _ctx.EffectiveInput.Capabilities.OccupiesPhysicalMouse
                    && SendInputNative.IsUserMouseYielding(_ctx.Clock.UtcNow))))
            {
                lastProgressAt = _ctx.Clock.UtcNow;
            }
            else if (!_ctx.DryRun && (_ctx.Clock.UtcNow - lastProgressAt).TotalMilliseconds >= stuckMs)
            {
                stuckRecoveries++;
                if (stuckRecoveries > maxStuckRecoveries)
                {
                    _ctx.Log($"[NAV] 连续卡位 {maxStuckRecoveries} 次，放弃当前路径点 ({destX:F0},{destY:F0}) 交由上层重新规划");
                    clearHighlight();
                    return new { arrived = false, reason = "stuck_aborted", dist = Math.Round(dist, 1), steps };
                }

                _ctx.Log($"[NAV] 检测到墙角卡位 (#{stuckRecoveries})，标记动态障碍并沿开阔梯度脱困");
                ReleaseHeldLmb();
                MarkDynamicObstacleAhead(s, destX, destY);
                PerformCornerUnstuck(s, destX, destY, stuckRecoveries);
                InvalidateCache();
                lastProgressAt = _ctx.Clock.UtcNow;
                _ctx.Sleep(160);
                continue;
            }

            var stepRes = StepTowardCore(destX, destY, opts, useHoldDrag, ref holdingLmb);
            if (stepRes is not null && stepRes.GetType().GetProperty("unreachable")?.GetValue(stepRes) is true)
            {
                ReleaseHeldLmb();
                if (_ctx.DryRun)
                    return new { arrived = false, reason = "unreachable", dist = Math.Round(dist, 1), steps };

                // Event-driven Costmap refresh: dynamic doors/caravan gates can open in GridWalkableData after zone load.
                if (terrainRefreshRetries < 2)
                {
                    terrainRefreshRetries++;
                    _ctx.Runtime.RequestTerrainRefresh();
                    InvalidateCache();
                    _ctx.Sleep(160);
                    continue;
                }

                stuckRecoveries++;
                if (stuckRecoveries > maxStuckRecoveries)
                {
                    clearHighlight();
                    return new { arrived = false, reason = "unreachable", dist = Math.Round(dist, 1), steps };
                }
                PerformCornerUnstuck(s, destX, destY, stuckRecoveries);
                InvalidateCache();
                _ctx.Sleep(180);
                continue;
            }
            terrainRefreshRetries = 0;
            consecutiveClearLoops = 0;
            steps++;

            if (_ctx.DryRun && steps >= 3)
                return new { arrived = false, reason = "dry_run_preview", dist = Math.Round(dist, 1), steps };

            _ctx.Sleep(holdingLmb ? Math.Min(stepDelayMs, 95) : stepDelayMs);
        }
        }
        finally
        {
            ReleaseHeldLmb();
        }

        return new { arrived = false, reason = "timeout", dist = _player.distanceTo(destX, destY), steps };
    }

    public object moveToEntity(object patternOrFilter, IDictionary<string, object?>? opts = null)
    {
        var arriveDist = ScriptHostContext.OptDouble(opts, "arriveDist", 16);
        var timeoutMs = ScriptHostContext.OptInt(opts, "timeoutMs", 45000);
        var stuckMs = ScriptHostContext.OptInt(opts, "stuckTimeoutMs", 2200);
        var maxStuckRecoveries = ScriptHostContext.OptInt(opts, "maxStuckRecoveries", 2);
        var combatRadius = ScriptHostContext.OptDouble(opts, "combatRadius", 0);
        var stepDelayMs = ScriptHostContext.OptInt(opts, "stepDelayMs", 120);
        var dodgeHazards = ScriptHostContext.OptBool(opts, "dodgeHazards", true);
        var autoResurrect = ScriptHostContext.OptBool(opts, "autoResurrect", true);
        var deadline = _ctx.Clock.UtcNow.AddMilliseconds(timeoutMs);
        var startSnapEnt = _ctx.Snap();
        var startHash = startSnapEnt.AreaHash;
        var isCaravanTown = IsCaravanTown(startSnapEnt.AreaCode);
        if (isCaravanTown)
            stuckMs = Math.Max(stuckMs, 2800);
        var lastProgressPos = startSnapEnt.PlayerGrid;
        var lastProgressUtc = _ctx.Clock.UtcNow;
        var lastDialogEscUtc = DateTime.MinValue;
        var consecEntDialogEscCount = 0;
        var entDlgSideSign = 1;
        var netAnchorPos = lastProgressPos;
        var netAnchorUtc = lastProgressUtc;
        var bestRemArc = float.NaN;
        int stuckRecoveries = 0;
        int circleRecoveries = 0;
        int gateApproachAttempts = 0;
        int deadEndHits = 0;
        int steps = 0;
        int entityClearLoops = 0;
        var moveKeyOpt = ScriptHostContext.OptString(opts, "moveKey", "LMB");
        var useHoldDrag = !_ctx.DryRun && !isCaravanTown && string.Equals(moveKeyOpt, "LMB", StringComparison.OrdinalIgnoreCase);
        var holdingLmb = false;
        void ReleaseHeldLmb()
        {
            if (!holdingLmb) return;
            _ctx.EffectiveInput.MouseUp(MouseButton.Left);
            holdingLmb = false;
        }

        try
        {
        while (_ctx.Clock.UtcNow <= deadline)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            var s = _ctx.Snap();
            if (!s.InGame || s.AreaHash != startHash)
                return new { arrived = false, reason = "zone_changed", entity = (ScriptEntity?)null };

            if (_player.isDead() || _ui.isResurrectOpen())
            {
                ReleaseHeldLmb();
                if (autoResurrect)
                {
                    _ctx.Log("[NAV] 检测到角色死亡，尝试点击重生");
                    _ui.clickResurrect();
                }
                return new { arrived = false, reason = "player_died", entity = (ScriptEntity?)null };
            }

            if (dodgeHazards && _world.inHazard())
            {
                ReleaseHeldLmb();
                _dodgeHazard();
                _ctx.Sleep(120);
                continue;
            }

            if (!_ctx.DryRun && _ui.isDialogOpen() && (_ctx.Clock.UtcNow - lastDialogEscUtc).TotalMilliseconds >= 600.0)
            {
                ReleaseHeldLmb();
                var nowEntDlg = _ctx.Clock.UtcNow;
                consecEntDialogEscCount = (nowEntDlg - lastDialogEscUtc).TotalMilliseconds <= 4000.0 ? consecEntDialogEscCount + 1 : 1;
                lastDialogEscUtc = nowEntDlg;
                _ctx.Log("[NAV][ENTITY] 接近目标途中检测到意外 NPC 对话框阻塞，自动按 ESC 关闭");
                _input.tap("ESCAPE", 45);
                _ctx.Sleep(180);
                if (consecEntDialogEscCount >= 2 && s.WindowWidth > 0 && s.WindowHeight > 0)
                {
                    var ang = ((consecEntDialogEscCount - 2) * 0.785398f) + (entDlgSideSign > 0 ? 0.55f : -0.55f);
                    var rad = Math.Min(260, 170 + (consecEntDialogEscCount - 2) * 20);
                    var sx = s.WindowX + s.WindowWidth / 2 + (int)Math.Round(MathF.Cos(ang) * rad);
                    var sy = s.WindowY + s.WindowHeight / 2 + (int)Math.Round(MathF.Sin(ang) * rad);
                    _ctx.Log($"[NAV][ENTITY] 连续误点路边 NPC (#{consecEntDialogEscCount})，侧移至 ({sx},{sy}) 绕开点击框");
                    _input.click(sx, sy, "left", 50);
                    _ctx.Sleep(240);
                }
                continue;
            }

            var target = _world.findNearest(patternOrFilter);
            if (target == null)
                return new { arrived = false, reason = "not_found", entity = (ScriptEntity?)null };

            if (target.dist <= arriveDist)
            {
                clearHighlight();
                return new { arrived = true, reason = "arrived", entity = target };
            }

            var entEndpointAction = TryHandleGateBridgeOrDeadEnd(
                s, startHash, target.x, target.y, arriveDist, onEnRouteTick: null,
                ref gateApproachAttempts, ref deadEndHits);
            if (entEndpointAction == PathEndpointAction.Continue)
            {
                var postSnap = _ctx.Snap();
                lastProgressPos = postSnap.PlayerGrid;
                lastProgressUtc = _ctx.Clock.UtcNow;
                netAnchorPos = postSnap.PlayerGrid;
                netAnchorUtc = _ctx.Clock.UtcNow;
                continue;
            }
            if (entEndpointAction == PathEndpointAction.AbortGateApproach)
            {
                clearHighlight();
                return new { arrived = false, reason = "gate_approach_reached", entity = target };
            }
            if (entEndpointAction == PathEndpointAction.AbortDeadEnd)
            {
                clearHighlight();
                return new { arrived = false, reason = "unreachable_deadend", entity = target };
            }

            if (!_ctx.DryRun)
            {
                var curRemArc = ComputeRemainingArcLength(s.PlayerGrid);
                var netDisp = (s.PlayerGrid - netAnchorPos).Length();
                var improvedBestArc = float.IsFinite(curRemArc)
                    && (!float.IsFinite(bestRemArc) || curRemArc <= bestRemArc - 10f);
                if (improvedBestArc)
                {
                    bestRemArc = curRemArc;
                    netAnchorPos = s.PlayerGrid;
                    netAnchorUtc = _ctx.Clock.UtcNow;
                    circleRecoveries = 0;
                }
                else if (netDisp >= 24f && !float.IsFinite(curRemArc))
                {
                    netAnchorPos = s.PlayerGrid;
                    netAnchorUtc = _ctx.Clock.UtcNow;
                    circleRecoveries = 0;
                }
                else if (netDisp >= 24f)
                {
                    // Oscillation guard: move anchor forward without clearing circleRecoveries.
                    netAnchorPos = s.PlayerGrid;
                }
                else if (
                    ((_ctx.EffectiveInput.Capabilities.RequiresFocusFor(needsMouse: true)
                        || ReferenceEquals(_ctx.EffectiveInput.Capabilities, InputCapabilities.Virtual))
                        && !s.IsFocused)
                    || _ctx.LastPauseEndedUtc > netAnchorUtc
                    || (_ctx.IsLiveNativeInput
                        && _ctx.EffectiveInput.Capabilities.OccupiesPhysicalMouse
                        && SendInputNative.IsUserMouseYielding(_ctx.Clock.UtcNow)))
                {
                    netAnchorUtc = _ctx.Clock.UtcNow;
                }
                else if ((_ctx.Clock.UtcNow - netAnchorUtc).TotalMilliseconds >= (isCaravanTown ? 11000.0 : 7000.0))
                {
                    circleRecoveries++;
                    var threshSec = isCaravanTown ? 11 : 7;
                    _ctx.Log($"[NAV][ENTITY][ANTI-CIRCLE] 接近 {target.shortName} 原地打转 (#{circleRecoveries}/3: {threshSec}s 净位移={netDisp:F1}格)，标记动态障碍并脱困");
                    if (circleRecoveries > 3)
                    {
                        clearHighlight();
                        return new { arrived = false, reason = "circling_aborted", entity = target };
                    }
                    if (!isCaravanTown || circleRecoveries >= 2)
                        MarkDynamicObstacleAhead(s, target.x, target.y, radius: 2);
                    _ctx.Runtime.RequestTerrainRefresh();
                    if (circleRecoveries >= 2)
                    {
                        ReleaseHeldLmb();
                        PerformCornerUnstuck(s, target.x, target.y, circleRecoveries);
                    }
                    InvalidateCache();
                    netAnchorPos = _ctx.Snap().PlayerGrid;
                    netAnchorUtc = _ctx.Clock.UtcNow;
                    lastProgressUtc = _ctx.Clock.UtcNow;
                    _ctx.Sleep(180);
                    continue;
                }
            }

            if ((s.PlayerGrid - lastProgressPos).Length() >= 2.0f)
            {
                lastProgressPos = s.PlayerGrid;
                lastProgressUtc = _ctx.Clock.UtcNow;
                stuckRecoveries = 0;
            }
            else if (!_ctx.DryRun && (
                ((_ctx.EffectiveInput.Capabilities.RequiresFocusFor(needsMouse: true)
                    || ReferenceEquals(_ctx.EffectiveInput.Capabilities, InputCapabilities.Virtual))
                    && !s.IsFocused)
                || _ctx.LastPauseEndedUtc > lastProgressUtc
                || (_ctx.IsLiveNativeInput
                    && _ctx.EffectiveInput.Capabilities.OccupiesPhysicalMouse
                    && SendInputNative.IsUserMouseYielding(_ctx.Clock.UtcNow))))
            {
                lastProgressUtc = _ctx.Clock.UtcNow;
            }
            else if (!_ctx.DryRun && (_ctx.Clock.UtcNow - lastProgressUtc).TotalMilliseconds >= stuckMs)
            {
                stuckRecoveries++;
                if (stuckRecoveries > maxStuckRecoveries)
                {
                    clearHighlight();
                    return new { arrived = false, reason = "stuck", entity = target };
                }
                _ctx.Log($"[NAV][ENTITY] 接近 {target.shortName} 墙角卡位 (#{stuckRecoveries}/{maxStuckRecoveries})，标记动态障碍并脱困");
                ReleaseHeldLmb();
                MarkDynamicObstacleAhead(s, target.x, target.y);
                PerformCornerUnstuck(s, target.x, target.y, stuckRecoveries);
                InvalidateCache();
                lastProgressUtc = _ctx.Clock.UtcNow;
                _ctx.Sleep(180);
                continue;
            }

            if (combatRadius > 0)
            {
                if (_world.findMonsters(combatRadius).Length > 0)
                {
                    ReleaseHeldLmb();
                    var encOpts = opts is not null
                        ? new Dictionary<string, object?>(opts, StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                    encOpts["radius"] = Math.Max(combatRadius, 48.0);
                    encOpts["combatTimeoutMs"] = Math.Min(22_000, Math.Max(6000, (int)(deadline - _ctx.Clock.UtcNow).TotalMilliseconds));
                    _clearNearby(encOpts);
                    lastProgressUtc = _ctx.Clock.UtcNow;
                    lastProgressPos = _ctx.Snap().PlayerGrid;
                    if (!_ctx.DryRun && _world.findMonsters(combatRadius).Length > 0 && ++entityClearLoops < 3)
                    {
                        _ctx.Sleep(80);
                        continue;
                    }
                }
                else
                {
                    entityClearLoops = 0;
                }
            }

            var stepRes = StepTowardCore(target.x, target.y, opts, useHoldDrag, ref holdingLmb, allowApproachTarget: true);
            if (stepRes is not null && stepRes.GetType().GetProperty("unreachable")?.GetValue(stepRes) is true)
            {
                ReleaseHeldLmb();
                if (_ctx.DryRun || ++stuckRecoveries > maxStuckRecoveries)
                {
                    clearHighlight();
                    return new { arrived = false, reason = "unreachable", entity = target };
                }
                PerformCornerUnstuck(s, target.x, target.y, stuckRecoveries);
                InvalidateCache();
                _ctx.Sleep(160);
                continue;
            }
            steps++;
            if (_ctx.DryRun && steps >= 2)
                return new { arrived = false, reason = "dry_run_preview", entity = target };

            _ctx.Sleep(holdingLmb ? Math.Min(stepDelayMs, 95) : stepDelayMs);
        }
        }
        finally
        {
            ReleaseHeldLmb();
        }

        return new { arrived = false, reason = "timeout", entity = _world.findNearest(patternOrFilter) };
    }

    public object moveToLandmark(string pattern, IDictionary<string, object?>? opts = null)
    {
        var lm = _world.nearestLandmark(pattern);
        if (lm == null) return new { arrived = false, reason = "landmark_not_found", landmark = (ScriptLandmark?)null };
        var res = moveTo(lm.x, lm.y, opts);
        return new { result = res, landmark = lm };
    }

    public object[] getCoveragePlan()
    {
        var s = _ctx.Snap();
        if (s.Terrain is not { } t)
            return Array.Empty<object>();
        _knownMapPlanner.SelectNextWaypoint(
            s.AreaHash, t, s.PlayerGrid.X, s.PlayerGrid.Y, _ctx.Clock.UtcNow,
            tilePaths: s.TilePaths, landmarks: s.Landmarks, isExplored: s.IsCellExplored);
        return _knownMapPlanner.SnapshotRemainingWaypoints(s.PlayerGrid.X, s.PlayerGrid.Y)
            .Select(wp => (object)new
            {
                x = wp.X,
                y = wp.Y,
                dist = Math.Round(wp.Distance, 1),
                kind = wp.Kind.ToString(),
                label = wp.Label,
                coveredCells = wp.CoveredCells,
            })
            .ToArray();
    }

    public object[] findRareTilePois(int maxTileCount = 4)
    {
        var s = _ctx.Snap();
        var pois = KnownMapCoveragePlanner.ExtractRareTilePois(s.TilePaths, maxTileCount);
        return pois.Select(p => (object)new
        {
            name = p.Label,
            path = p.Path,
            x = Math.Round(p.Center.X, 1),
            y = Math.Round(p.Center.Y, 1),
            tileCount = p.TileCount,
            dist = Math.Round((p.Center - s.PlayerGrid).Length(), 1),
        }).ToArray();
    }

    public ScriptGridPoint? findUnexploredPoint(double minDist = 25, double maxDist = 280)
    {
        var s = _ctx.Snap();
        if (s.Terrain is not { } t) return null;

        var now = _ctx.Clock.UtcNow;
        EnsureDynamicBlockedFresh(s.AreaHash, t.Revision);
        // Never pick an exploration waypoint right on top of / behind an AreaTransition doorway
        // (prevents immediate entrance ping-pong right after entering zones like G1_5 Red Vale!).
        var transitionPts = new List<NumVec2>();
        if (s.Entities is { Count: > 0 } ents)
        {
            for (int i = 0; i < ents.Count; i++)
            {
                var e = ents[i];
                if (e.Category == Poe2Live.EntityCategory.Transition
                    && !e.Metadata.Contains("MultiplexPortal", StringComparison.OrdinalIgnoreCase)
                    && !e.Metadata.Contains("TownPortal", StringComparison.OrdinalIgnoreCase))
                {
                    transitionPts.Add(e.Grid);
                }
            }
        }
        Func<int, int, bool>? blockedFn = null;
        if (_dynamicBlocked.Count > 0 || transitionPts.Count > 0)
        {
            var tw = t.Width;
            var th = t.Height;
            const float transitionKeepoutSq = 65f * 65f;
            blockedFn = (gx, gy) =>
            {
                if (_dynamicBlocked.Count > 0
                    && (uint)gx < (uint)tw && (uint)gy < (uint)th
                    && _dynamicBlocked.TryGetValue(gy * tw + gx, out var exp)
                    && exp > now)
                    return true;
                for (int ti = 0; ti < transitionPts.Count; ti++)
                {
                    var dx = gx - transitionPts[ti].X;
                    var dy = gy - transitionPts[ti].Y;
                    if (dx * dx + dy * dy <= transitionKeepoutSq)
                        return true;
                }
                return false;
            };
        }

        // Primary: Known-Map Global Coverage (AOI Watchman Route + Rare .tdt Semantic Tile Prior)
        // Directly uses full memory-read TerrainData with ~88-cell AOI radius + 2-opt TSP ordering
        // so navigation never zigzags or backtracks to spawn.
        var covWp = _knownMapPlanner.SelectNextWaypoint(
            s.AreaHash,
            t,
            s.PlayerGrid.X,
            s.PlayerGrid.Y,
            now,
            tilePaths: s.TilePaths,
            landmarks: s.Landmarks,
            isBlocked: blockedFn,
            arriveDist: 16f,
            isExplored: s.IsCellExplored);
        if (covWp is { } wp)
            return new ScriptGridPoint(wp.X, wp.Y, Math.Round(wp.Distance, 1));

        // Fallback: committed frontier sweep if AOI Watchman Route has already covered the zone
        var frontier = _frontier.SelectOrMaintainTarget(
            s.AreaHash,
            t.Walkable, t.Width, t.Height,
            s.PlayerGrid.X, s.PlayerGrid.Y,
            s.IsCellExplored,
            now,
            minDist: (int)Math.Round(minDist),
            maxDist: (int)Math.Round(maxDist),
            isBlocked: blockedFn,
            arriveDist: 14f);
        if (frontier is { } ft)
            return new ScriptGridPoint(ft.X, ft.Y, Math.Round(ft.Distance, 1));

        const int stride = 12;
        int bestX = -1, bestY = -1;
        double bestDist = double.MaxValue;

        for (int y = stride; y < t.Height - stride; y += stride)
        {
            for (int x = stride; x < t.Width - stride; x += stride)
            {
                if (t.Walkable[y * t.Width + x] == 0) continue;
                if (s.IsCellExplored(x, y)) continue;
                if (blockedFn is not null && blockedFn(x, y)) continue;
                var d = (new NumVec2(x, y) - s.PlayerGrid).Length();
                if (d < minDist || d > maxDist) continue;
                if (d < bestDist) { bestDist = d; bestX = x; bestY = y; }
            }
        }

        if (bestX < 0) return null;
        return new ScriptGridPoint(bestX, bestY, Math.Round(bestDist, 1));
    }

    public object exploreNext(IDictionary<string, object?>? opts = null)
    {
        var combatRadius = ScriptHostContext.OptDouble(opts, "combatRadius", 0);
        if (combatRadius > 0 && _world.findMonsters(combatRadius).Length > 0)
        {
            var encOpts = opts is not null
                ? new Dictionary<string, object?>(opts, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            encOpts["radius"] = Math.Max(combatRadius, 48.0);
            encOpts["combatTimeoutMs"] = 22_000;
            if (!encOpts.ContainsKey("caller"))
                encOpts["caller"] = "nav.exploreNext.clear";
            _clearNearby(encOpts);
            return new { moved = true, arrived = false, reason = "cleared_monsters", target = (object?)null };
        }

        var minDist = ScriptHostContext.OptDouble(opts, "minDist", 25);
        var maxDist = ScriptHostContext.OptDouble(opts, "maxDist", 280);
        var target = findUnexploredPoint(minDist, maxDist);
        if (target == null)
            return new { moved = false, arrived = false, reason = "fully_explored", target = (object?)null };

        var res = stepToward(target.x, target.y, opts);
        if (res is not null && res.GetType().GetProperty("unreachable")?.GetValue(res) is true)
        {
            var now = _ctx.Clock.UtcNow;
            _knownMapPlanner.MarkBlockedNear(target.x, target.y, now);
            _frontier.BlacklistNear(target.x, target.y, now);
            var retryTarget = findUnexploredPoint(minDist, maxDist);
            if (retryTarget != null)
            {
                var retryRes = stepToward(retryTarget.x, retryTarget.y, opts);
                return new { moved = true, target = retryTarget, step = retryRes, reason = "exploring_rerouted" };
            }
            return new { moved = false, arrived = false, reason = "unreachable", target };
        }
        return new { moved = true, target, step = res, reason = "exploring" };
    }

    public object interact(object patternOrFilter, IDictionary<string, object?>? opts = null)
    {
        if (!_ctx.AllowSideEffect("nav.interact", $"interact({patternOrFilter})"))
            return new { ok = false, reason = "blocked_by_qa_guard", zoneChanged = false, entity = (ScriptEntity?)null };
        var expectZoneChange = ScriptHostContext.OptBool(opts, "expectZoneChange", false);
        var expectWorldScreen = ScriptHostContext.OptBool(opts, "expectWorldScreen", false);
        ScriptEntity? initialEntity = null;
        if (patternOrFilter is string strPat)
        {
            initialEntity = _world.findNearest(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["pattern"] = strPat,
                ["targetable"] = true,
            }) ?? _world.findNearest(patternOrFilter);
        }
        else
        {
            initialEntity = _world.findNearest(patternOrFilter);
        }
        if (initialEntity == null)
            return new { ok = false, reason = "not_found", zoneChanged = false, portalUnavailable = false, entity = (ScriptEntity?)null };

        var isTownPortal = IsTownPortal(initialEntity);
        var isPortalOrTransition = IsPortalOrTransition(initialEntity);
        var defaultRetries = isTownPortal ? 2 : (expectZoneChange ? 4 : 3);
        var retries = ScriptHostContext.OptInt(opts, "retries", defaultRetries);
        var arriveDist = ScriptHostContext.OptDouble(opts, "arriveDist", isTownPortal ? 22 : 16);
        var zoneWaitMs = ScriptHostContext.OptInt(opts, "zoneChangeWaitMs", isTownPortal ? 2000 : 3000);
        var moveTimeoutMs = ScriptHostContext.OptInt(opts, "moveTimeoutMs",
            isTownPortal ? Math.Max(18_000, ScriptHostContext.OptInt(opts, "timeoutMs", 18_000))
                         : ScriptHostContext.OptInt(opts, "timeoutMs", 45000));

        var moveOpts = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["arriveDist"] = arriveDist,
            ["timeoutMs"] = moveTimeoutMs,
            ["stuckTimeoutMs"] = isTownPortal ? 2200 : 2200,
            ["maxStuckRecoveries"] = isTownPortal ? 2 : 2,
            ["combatRadius"] = ScriptHostContext.OptDouble(opts, "combatRadius", 0),
            ["moveKey"] = ScriptHostContext.OptString(opts, "moveKey", "LMB"),
        };

        var isChestEntity = string.Equals(initialEntity.category, "Chest", StringComparison.OrdinalIgnoreCase);
        var initialSp = _world.entityToScreen(initialEntity);
        var directClickDist = isChestEntity ? arriveDist : Math.Max(arriveDist, isTownPortal ? 28.0 : 22.0);
        var hasDirectLos = true;
        if (isChestEntity && _ctx.Snap() is { Terrain: { } initT } initS)
        {
            hasDirectLos = AStarPathfinder.HasLineOfSight(
                initT.Walkable, initT.Width, initT.Height,
                Math.Clamp((int)MathF.Round(initS.PlayerGrid.X), 0, initT.Width - 1),
                Math.Clamp((int)MathF.Round(initS.PlayerGrid.Y), 0, initT.Height - 1),
                Math.Clamp((int)MathF.Round((float)initialEntity.x), 0, initT.Width - 1),
                Math.Clamp((int)MathF.Round((float)initialEntity.y), 0, initT.Height - 1));
        }
        if (!initialSp.onScreen || initialEntity.dist > directClickDist || !hasDirectLos)
            moveToEntity(patternOrFilter, moveOpts);

        if (_player.isDead() || _ui.isResurrectOpen())
            return new { ok = false, reason = "player_died", zoneChanged = false, portalUnavailable = false, entity = (ScriptEntity?)null };

        var entity = _world.findNearest(patternOrFilter);
        if (entity == null)
            return new { ok = false, reason = isTownPortal ? "portal_collapsed_or_expired" : "not_found", zoneChanged = false, portalUnavailable = isTownPortal, entity = (ScriptEntity?)null };
        if (!_ctx.DryRun && entity.dist > Math.Max(arriveDist + 14.0, isTownPortal ? 34.0 : 28.0))
            return new { ok = false, reason = "too_far_after_approach", zoneChanged = false, portalUnavailable = false, entity };

        var beforeHash = _ctx.Snap().AreaHash;
        var totalAttempts = isTownPortal
            ? Math.Clamp(retries, 1, 3)
            : (isPortalOrTransition && expectZoneChange ? Math.Max(retries, 4) : Math.Max(retries, 1));

        for (int i = 0; i < totalAttempts; i++)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            if (_player.isDead() || _ui.isResurrectOpen())
                return new { ok = false, reason = "player_died", zoneChanged = false, portalUnavailable = false, entity };
            entity = _world.findNearest(patternOrFilter);
            if (entity == null)
            {
                if (expectZoneChange && _ctx.Snap().AreaHash != beforeHash)
                    return new { ok = true, reason = "zone_changed", zoneChanged = true, portalUnavailable = false, entity = initialEntity };
                if (isTownPortal)
                {
                    _ctx.Log($"[NAV-INTERACT] 传送门 {initialEntity.shortName} (#{initialEntity.id}) 已消失或坍塌，停止重试并回退常规路线");
                    return new { ok = false, reason = "portal_collapsed_or_expired", zoneChanged = false, portalUnavailable = true, entity = (ScriptEntity?)null };
                }
                break;
            }

            if (isTownPortal && !entity.targetable)
            {
                _ctx.Log($"[NAV-INTERACT] 传送门 {entity.shortName} (#{entity.id}) 不可交互/已失效，立即回退常规路线");
                return new { ok = false, reason = "portal_untargetable", zoneChanged = false, portalUnavailable = true, entity };
            }

            if (i > 0 && !isPortalOrTransition && (!entity.targetable || entity.opened || entity.iconComplete))
            {
                return new { ok = true, reason = "already_triggered", zoneChanged = _ctx.Snap().AreaHash != beforeHash, portalUnavailable = false, entity };
            }

            var s = _ctx.Snap();
            if (expectZoneChange && s.AreaHash != beforeHash)
                return new { ok = true, reason = "zone_changed", zoneChanged = true, portalUnavailable = false, entity };

            // On later retries, step closer if still > 11 grid cells away so doorway/portal hitbox is unobstructed
            if (i >= 2 && entity.dist > 11.0 && !_ctx.DryRun)
            {
                var closeOpts = new Dictionary<string, object?>(moveOpts, StringComparer.OrdinalIgnoreCase)
                {
                    ["arriveDist"] = 9.5,
                    ["holdMs"] = 140,
                };
                stepToward(entity.x, entity.y, closeOpts);
                _ctx.Sleep(180);
                entity = _world.findNearest(patternOrFilter);
                if (entity == null) break;
                s = _ctx.Snap();
            }

            var sp = _world.entityToScreen(entity);
            if (!sp.onScreen)
            {
                stepToward(entity.x, entity.y, moveOpts);
                _ctx.Sleep(150);
                continue;
            }

            // 1) Prefer exact clickable UiRoot[8] floating nameplate (Portals, AreaTransitions, Waypoints, Shrines)
            var (clickX, clickY, targetSource) = ResolveInteractClickPoint(s, entity, sp, isPortalOrTransition, i);

            // 2) Hover for 2-3 game frames (~55ms) before pressing LMB so PoE2 registers HoveredEntity instead of ground-walk!
            if (!_ctx.DryRun)
            {
                SendInputNative.ReleaseStuckModifiersIfNotHeldByBot();
                _input.moveMouse(clickX, clickY);
                _ctx.Sleep(55);
            }

            _ctx.Log($"[NAV-INTERACT] 点击 {entity.shortName} (#{i + 1}/{totalAttempts}, {targetSource}) -> ({clickX},{clickY}) dist={entity.dist:F1}");
            _input.click(clickX, clickY, "LMB", 65);
            if (_ctx.DryRun)
                return new { ok = true, reason = "dry_run_clicked", zoneChanged = false, portalUnavailable = false, entity };

            if (expectZoneChange)
            {
                var waitMs = i == 0 ? zoneWaitMs : Math.Max(1400, zoneWaitMs - 400);
                if (_game.waitForZoneChange(beforeHash, waitMs))
                    return new { ok = true, reason = "zone_changed", zoneChanged = true, portalUnavailable = false, entity };

                // Fail-fast if a town portal collapsed right after clicking it (destination instance expired/closed)
                if (isTownPortal)
                {
                    var afterPortal = _world.findNearest(patternOrFilter);
                    if (afterPortal == null || !afterPortal.targetable)
                    {
                        _ctx.Log($"[NAV-INTERACT] 传送门 {initialEntity.shortName} (#{initialEntity.id}) 点击后消失/不可用（另一端副本可能已过期），立即切换备用路线");
                        return new { ok = false, reason = "portal_collapsed_or_expired", zoneChanged = false, portalUnavailable = true, entity = afterPortal };
                    }
                }
            }
            else
            {
                var isSummonObj = (entity.metadata ?? "").Contains("QuestChest", StringComparison.OrdinalIgnoreCase)
                    || (entity.metadata ?? "").Contains("Obelisk", StringComparison.OrdinalIgnoreCase)
                    || (entity.metadata ?? "").Contains("Altar", StringComparison.OrdinalIgnoreCase)
                    || (entity.metadata ?? "").Contains("Ritual", StringComparison.OrdinalIgnoreCase);
                ScriptEntity? afterClick = null;
                if (isChestEntity && !isSummonObj)
                {
                    for (int poll = 0; poll < 7; poll++)
                    {
                        _ctx.Sleep(100);
                        afterClick = _world.findNearest(patternOrFilter);
                        if (afterClick is null || afterClick.opened || !afterClick.targetable || afterClick.iconComplete)
                            break;
                    }
                }
                else
                {
                    _ctx.Sleep(isSummonObj ? 620 : 350);
                    afterClick = _world.findNearest(patternOrFilter);
                }
                var afterSnap = _ctx.Snap();
                var triggeredSummonDaemon = isSummonObj && afterSnap.Entities.Any(e =>
                    (e.Metadata ?? "").Contains("QuestChestDaemon", StringComparison.OrdinalIgnoreCase)
                    || (e.Category == Poe2Live.EntityCategory.Monster && e.IsAlive && (e.Metadata ?? "").Contains("Quest", StringComparison.OrdinalIgnoreCase)
                        && (e.Grid - afterSnap.PlayerGrid).Length() <= 120f));
                if (triggeredSummonDaemon)
                {
                    return new { ok = true, reason = "summon_triggered", zoneChanged = afterSnap.AreaHash != beforeHash, portalUnavailable = false, entity = afterClick ?? entity };
                }
                if (expectWorldScreen && afterSnap.WorldMap is { IsWorldScreenOpen: true })
                {
                    return new { ok = true, reason = "world_map_opened", zoneChanged = afterSnap.AreaHash != beforeHash, portalUnavailable = false, entity = afterClick ?? entity };
                }
                if (i + 1 < totalAttempts
                    && (entity.category is "Object" or "Chest")
                    && !_ui.isDialogOpen()
                    && afterClick is not null
                    && afterClick.targetable && !afterClick.opened && !afterClick.iconComplete)
                {
                    continue;
                }
                return new { ok = true, reason = "clicked", zoneChanged = afterSnap.AreaHash != beforeHash, portalUnavailable = false, entity = afterClick ?? entity };
            }
        }

        var changed = _ctx.Snap().AreaHash != beforeHash;
        if (!changed && isTownPortal)
        {
            _ctx.Log($"[NAV-INTERACT] 传送门 {initialEntity.shortName} (#{initialEntity.id}) 连续 {totalAttempts} 次未能进入（另一端无法使用或副本已重置），自动跳过并回退常规出口");
            return new { ok = false, reason = "portal_destination_unavailable", zoneChanged = false, portalUnavailable = true, entity };
        }

        return new { ok = changed, reason = changed ? "zone_changed" : "interact_failed", zoneChanged = changed, portalUnavailable = false, entity };
    }

    private static bool IsTownPortal(ScriptEntity entity)
    {
        var m = entity.metadata ?? "";
        return m.Contains("MultiplexPortal", StringComparison.OrdinalIgnoreCase)
            || m.Contains("TownPortal", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPortalOrTransition(ScriptEntity entity)
    {
        if (string.Equals(entity.category, "Transition", StringComparison.OrdinalIgnoreCase))
            return true;
        var m = entity.metadata ?? "";
        return m.Contains("Portal", StringComparison.OrdinalIgnoreCase)
            || m.Contains("Transition", StringComparison.OrdinalIgnoreCase)
            || m.Contains("Waypoint", StringComparison.OrdinalIgnoreCase)
            || m.Contains("Door", StringComparison.OrdinalIgnoreCase)
            || m.Contains("Stairs", StringComparison.OrdinalIgnoreCase);
    }

    private static (int ScreenX, int ScreenY, string Source) ResolveInteractClickPoint(
        ScriptGameSnapshot s,
        ScriptEntity entity,
        ScriptScreenPoint sp,
        bool isPortalOrTransition,
        int attempt)
    {
        var winW = Math.Max(800, s.WindowWidth);
        var winH = Math.Max(600, s.WindowHeight);
        var hScale = winH / 1080.0;

        int ClampX(int sx) => Math.Clamp(sx, s.WindowX + 12, s.WindowX + winW - 12);
        int ClampY(int sy) => Math.Clamp(sy, s.WindowY + 12, s.WindowY + winH - 12);

        var isAnimatedAreaGate = (entity.metadata ?? "").Contains("AreaTransition_Animate", StringComparison.OrdinalIgnoreCase);
        if (isAnimatedAreaGate && attempt == 0)
            return (ClampX(sp.screenX), ClampY(sp.screenY - (int)Math.Round(52 * hScale)), "portal_body_mid");

        if (((!isAnimatedAreaGate && (attempt == 0 || attempt == 2)) || (isAnimatedAreaGate && attempt == 1))
            && TryFindMatchingInteractLabel(s, entity, sp, out var lx, out var ly, out var labelText))
            return (ClampX(lx), ClampY(ly), $"ui_label:{labelText}");

        if (isPortalOrTransition)
        {
            // Sweep anchor -> vertical portal vortex/arch body -> elevated nameplate zone -> lateral arch offsets
            var (dx, dy, tag) = (attempt % 5) switch
            {
                0 => (0, 0, "entity_anchor"),
                1 => (0, -(int)Math.Round(52 * hScale), "portal_body_mid"),
                2 => (0, -(int)Math.Round(88 * hScale), "portal_body_high"),
                3 => (-(int)Math.Round(24 * hScale), -(int)Math.Round(52 * hScale), "portal_offset_left"),
                _ => ((int)Math.Round(24 * hScale), -(int)Math.Round(52 * hScale), "portal_offset_right"),
            };
            return (ClampX(sp.screenX + dx), ClampY(sp.screenY + dy), tag);
        }

        if (string.Equals(entity.category, "Chest", StringComparison.OrdinalIgnoreCase))
        {
            var (cdx, cdy, ctag) = (attempt % 3) switch
            {
                0 => (0, 0, "chest_anchor"),
                1 => (0, -(int)Math.Round(18 * hScale), "chest_body_low"),
                _ => (0, -(int)Math.Round(34 * hScale), "chest_body_mid"),
            };
            return (ClampX(sp.screenX + cdx), ClampY(sp.screenY + cdy), ctag);
        }

        var (ndx, ndy, ntag) = (attempt % 3) switch
        {
            0 => (0, 0, "entity_anchor"),
            1 => (0, -(int)Math.Round(34 * hScale), "entity_body_mid"),
            _ => (0, -(int)Math.Round(62 * hScale), "entity_body_high"),
        };
        return (ClampX(sp.screenX + ndx), ClampY(sp.screenY + ndy), ntag);
    }

    private static bool TryFindMatchingInteractLabel(
        ScriptGameSnapshot s,
        ScriptEntity entity,
        ScriptScreenPoint sp,
        out int screenX,
        out int screenY,
        out string matchedText)
    {
        screenX = 0;
        screenY = 0;
        matchedText = "";
        if (s.GroundLabels is not { Count: > 0 } labels || s.WindowHeight <= 0 || s.WindowWidth <= 0)
            return false;

        var hScale = s.WindowHeight / 1080.0;
        var maxDx = 165.0 * hScale;
        var maxAboveDy = 230.0 * hScale;
        var maxBelowDy = 55.0 * hScale;
        var bestScore = double.MaxValue;
        var found = false;

        for (int i = 0; i < labels.Count; i++)
        {
            var lb = labels[i];
            if (string.IsNullOrWhiteSpace(lb.Text)) continue;
            // Exclude ground loot items so we never accidentally click a dropped item instead of a portal/transition
            var meta = lb.Metadata ?? "";
            if (meta.Contains("/Items/", StringComparison.OrdinalIgnoreCase)
                || meta.Contains("WorldItem", StringComparison.OrdinalIgnoreCase)
                || meta.Contains("Gold", StringComparison.OrdinalIgnoreCase))
                continue;
            if (string.Equals(entity.category, "Chest", StringComparison.OrdinalIgnoreCase)
                && !IsMatchingChestLabel(lb.Text, meta, entity.shortName))
                continue;

            // Uniform height scaling verified on live PoE2 (virtual height 1600 -> WindowHeight)
            var scale = s.WindowHeight / Math.Max(1.0, lb.CanvasHeight > 0 ? lb.CanvasHeight : 1600.0);
            var cx = (int)Math.Round((lb.X + lb.Width * 0.5) * scale);
            var cy = (int)Math.Round((lb.Y + lb.Height * 0.5) * scale);
            if (cx < 12 || cx > s.WindowWidth - 12 || cy < 12 || cy > s.WindowHeight - 60)
                continue;

            var sx = s.WindowX + cx;
            var sy = s.WindowY + cy;
            var dx = Math.Abs(sx - sp.screenX);
            var dy = sp.screenY - sy; // positive when label floats ABOVE entity base
            if (dx > maxDx || dy > maxAboveDy || dy < -maxBelowDy)
                continue;

            // Favor labels floating cleanly right above the entity's screen anchor
            var distScore = dx * 1.4 + Math.Abs(dy - 55.0 * hScale);
            if (!string.IsNullOrWhiteSpace(entity.shortName)
                && (lb.Text.Contains(entity.shortName, StringComparison.OrdinalIgnoreCase)
                    || meta.Contains(entity.shortName, StringComparison.OrdinalIgnoreCase)))
                distScore -= 80.0;

            if (distScore < bestScore)
            {
                bestScore = distScore;
                screenX = sx;
                screenY = sy;
                matchedText = lb.Text.Length > 28 ? lb.Text[..28] : lb.Text;
                found = true;
            }
        }

        return found;
    }

    private List<(int X, int Y)>? GetOrComputePath(
        ScriptGameSnapshot s,
        Poe2Live.TerrainData t,
        NumVec2 destVec,
        out int startIdx,
        out NumVec2 projectedPos)
    {
        var now = _ctx.Clock.UtcNow;
        var cacheValid = _cachedPoints is { Count: > 1 }
            && _cachedAreaHash == s.AreaHash
            && _cachedTerrainRev == t.Revision
            && (destVec - _cachedDest).Length() <= CacheDestTolerance
            && (now - _cachedAtUtc).TotalMilliseconds < CacheMaxAgeMs;

        if (cacheValid && _cachedPoints != null)
        {
            // Monotonic arc-length projection with strict arc-length window (<= 75 cells ahead) AND walkable LOS!
            // Without arc-length cap + LOS, U-turn corridors / cliffs allow bestSeg to jump across a thin wall
            // onto a far-future segment (<36 cells Euclidean) and permanently lock _cachedPathIdx across the wall.
            var rawPx = Math.Clamp((int)MathF.Round(s.PlayerGrid.X), 0, t.Width - 1);
            var rawPy = Math.Clamp((int)MathF.Round(s.PlayerGrid.Y), 0, t.Height - 1);
            var (px, py) = AStarPathfinder.NearestWalkable(t.Walkable, t.Width, t.Height, rawPx, rawPy, minValue: 2, maxRadius: 8);

            var searchStart = Math.Clamp(_cachedPathIdx, 0, Math.Max(0, _cachedPoints.Count - 2));
            var bestSeg = searchStart;
            var bestCte = float.MaxValue;
            var bestProj = new NumVec2(_cachedPoints[searchStart].X, _cachedPoints[searchStart].Y);
            var foundVisibleSeg = false;
            var scannedArc = 0f;

            for (int i = searchStart; i <= _cachedPoints.Count - 2; i++)
            {
                var a = new NumVec2(_cachedPoints[i].X, _cachedPoints[i].Y);
                var b = new NumVec2(_cachedPoints[i + 1].X, _cachedPoints[i + 1].Y);
                if (i > searchStart && scannedArc > 75f)
                    break;
                scannedArc += (b - a).Length();

                var proj = ProjectPointOnSegment(s.PlayerGrid, a, b);
                var cte = (proj - s.PlayerGrid).Length();
                if (cte > CrossTrackReplanThreshold)
                    continue;

                var gx = Math.Clamp((int)MathF.Round(proj.X), 0, t.Width - 1);
                var gy = Math.Clamp((int)MathF.Round(proj.Y), 0, t.Height - 1);
                if (!AStarPathfinder.HasLineOfSight(t.Walkable, t.Width, t.Height, px, py, gx, gy))
                    continue;

                if (cte < bestCte)
                {
                    bestCte = cte;
                    bestSeg = i;
                    bestProj = proj;
                    foundVisibleSeg = true;
                }
            }

            if (foundVisibleSeg && bestCte <= CrossTrackReplanThreshold)
            {
                _cachedPathIdx = Math.Max(_cachedPathIdx, bestSeg);
                startIdx = _cachedPathIdx;
                projectedPos = bestProj;
                return _cachedPoints;
            }
        }

        var clearance = BuildEffectiveDangerCost(s.AreaHash, t, now);
        var partial = AStarPathfinder.FindGlobalPath(
            t.Walkable, t.Width, t.Height,
            (int)MathF.Round(s.PlayerGrid.X), (int)MathF.Round(s.PlayerGrid.Y),
            (int)MathF.Round(destVec.X), (int)MathF.Round(destVec.Y),
            dangerCost: clearance, dangerWeight: 1.5f, maxNodes: 400_000);

        startIdx = 0;
        projectedPos = s.PlayerGrid;
        if (partial is { Path.Points.Count: > 1 } pr)
        {
            var simplified = SimplifyPath(t, pr.Path.Points);
            if (simplified.Count < 2) simplified = pr.Path.Points;
            _cachedPoints = simplified;
            _cachedPathIdx = 0;
            _cachedAreaHash = s.AreaHash;
            _cachedTerrainRev = t.Revision;
            _cachedPathIsGateBridge = pr.IsGateBridge;
            _cachedPathReachedGoal = pr.ReachedGoal;
            _cachedDest = destVec;
            _cachedAtUtc = now;
            projectedPos = new NumVec2(simplified[0].X, simplified[0].Y);
            return simplified;
        }

        InvalidateCache();
        return null;
    }

    private static List<(int X, int Y)> SimplifyPath(Poe2Live.TerrainData t, List<(int X, int Y)> points)
        => points.Count <= 2
            ? points
            : AStarPathfinder.SimplifyLos(t.Walkable, t.Width, t.Height, points, maxSegmentGrid: 20, clearanceRadius: 1);

    private static List<(int X, int Y)> BuildRemainingRouteForOverlay(
        NumVec2 playerGrid,
        List<(int X, int Y)> points,
        int startIdx)
    {
        var idx = Math.Clamp(startIdx, 0, points.Count - 1);
        var rem = new List<(int X, int Y)>(points.Count - idx + 1)
        {
            ((int)MathF.Round(playerGrid.X), (int)MathF.Round(playerGrid.Y)),
        };
        for (int i = idx + 1; i < points.Count; i++)
            rem.Add(points[i]);
        if (rem.Count < 2 && points.Count >= 1)
            rem.Add(points[^1]);
        return rem;
    }

    private static NumVec2 ProjectPointOnSegment(NumVec2 p, NumVec2 a, NumVec2 b)
    {
        var ab = b - a;
        var lenSq = ab.LengthSquared();
        if (lenSq < 1e-4f) return a;
        var t = Math.Clamp(NumVec2.Dot(p - a, ab) / lenSq, 0f, 1f);
        return a + ab * t;
    }

    private void EnsureDynamicBlockedFresh(uint areaHash, int terrainRev)
    {
        if (_dynamicBlockedAreaHash == areaHash && _dynamicBlockedTerrainRev == terrainRev)
            return;
        _dynamicBlocked.Clear();
        _dynamicBlockedAreaHash = areaHash;
        _dynamicBlockedTerrainRev = terrainRev;
    }

    private byte[]? GetOrBuildWallClearance(uint areaHash, Poe2Live.TerrainData t)
    {
        EnsureDynamicBlockedFresh(areaHash, t.Revision);
        if (_cachedPoints is not null && (_cachedAreaHash != areaHash || _cachedTerrainRev != t.Revision))
            InvalidateCache();

        if (_wallClearanceCost is not null
            && _wallClearanceAreaHash == areaHash
            && _wallClearanceRev == t.Revision
            && _wallClearanceW == t.Width
            && _wallClearanceH == t.Height)
            return _wallClearanceCost;

        _wallClearanceCost = AStarPathfinder.ComputeWallClearanceCost(t.Walkable, t.Width, t.Height);
        // Penalize G2_town's false-walkable fish-table tent pole (393..416, 326..356) so A* routes via open deck stairs.
        if (string.Equals(_ctx.Snap().AreaCode, "G2_town", StringComparison.OrdinalIgnoreCase) && _wallClearanceCost is not null)
        {
            int x0 = Math.Clamp(393, 0, t.Width - 1);
            int x1 = Math.Clamp(416, 0, t.Width - 1);
            int y0 = Math.Clamp(326, 0, t.Height - 1);
            int y1 = Math.Clamp(356, 0, t.Height - 1);
            for (int y = y0; y <= y1; y++)
            {
                int row = y * t.Width;
                for (int x = x0; x <= x1; x++)
                    _wallClearanceCost[row + x] = Math.Max(_wallClearanceCost[row + x], (byte)200);
            }
        }
        _wallClearanceW = t.Width;
        _wallClearanceH = t.Height;
        _wallClearanceRev = t.Revision;
        _wallClearanceAreaHash = areaHash;
        return _wallClearanceCost;
    }

    private byte[]? BuildEffectiveDangerCost(uint areaHash, Poe2Live.TerrainData t, DateTime now)
    {
        var baseCost = GetOrBuildWallClearance(areaHash, t);
        if (_dynamicBlocked.Count == 0)
            return baseCost;

        List<int>? expired = null;
        foreach (var kv in _dynamicBlocked)
        {
            if (kv.Value <= now)
                (expired ??= new List<int>()).Add(kv.Key);
        }
        if (expired != null)
        {
            for (int i = 0; i < expired.Count; i++)
                _dynamicBlocked.Remove(expired[i]);
        }

        if (_dynamicBlocked.Count == 0 || baseCost is null)
            return baseCost;

        var merged = new byte[baseCost.Length];
        Buffer.BlockCopy(baseCost, 0, merged, 0, baseCost.Length);
        foreach (var idx in _dynamicBlocked.Keys)
        {
            if ((uint)idx < (uint)merged.Length)
                merged[idx] = (byte)Math.Min(255, merged[idx] + 220);
        }
        return merged;
    }

    private float ComputeRemainingArcLength(NumVec2 playerGrid)
    {
        if (_cachedPoints is not { Count: > 1 } pts)
            return float.NaN;
        var idx = Math.Clamp(_cachedPathIdx, 0, pts.Count - 1);
        var sum = (new NumVec2(pts[idx].X, pts[idx].Y) - playerGrid).Length();
        for (int i = idx; i < pts.Count - 1; i++)
        {
            var dx = pts[i + 1].X - pts[i].X;
            var dy = pts[i + 1].Y - pts[i].Y;
            sum += MathF.Sqrt(dx * dx + dy * dy);
        }
        return sum;
    }

    private void MarkDynamicObstacleAhead(ScriptGameSnapshot s, double destX, double destY, int radius = 4)
    {
        if (s.Terrain is not { } t) return;
        EnsureDynamicBlockedFresh(s.AreaHash, t.Revision);
        var dir = _lastStepTarget != default && (_lastStepTarget - s.PlayerGrid).LengthSquared() > 1f
            ? _lastStepTarget - s.PlayerGrid
            : new NumVec2((float)(destX - s.PlayerGrid.X), (float)(destY - s.PlayerGrid.Y));
        var len = dir.Length();
        if (len < 0.01f) return;
        dir /= len;

        var expireAt = _ctx.Clock.UtcNow.AddSeconds(DynamicBlockedTtlSec);
        var cx = (int)MathF.Round(s.PlayerGrid.X + dir.X * 6f);
        var cy = (int)MathF.Round(s.PlayerGrid.Y + dir.Y * 6f);
        // Never stamp a dynamic obstacle across a narrow bridge/catwalk/doorway choke point
        // (would block the sole forward path and bounce the character backward).
        int probeTotal = 0, probeWalkable = 0;
        for (int pdy = -3; pdy <= 3; pdy++)
        {
            var py = cy + pdy;
            if ((uint)py >= (uint)t.Height) continue;
            var prow = py * t.Width;
            for (int pdx = -3; pdx <= 3; pdx++)
            {
                var px = cx + pdx;
                if ((uint)px >= (uint)t.Width) continue;
                probeTotal++;
                if (t.Walkable[prow + px] != 0) probeWalkable++;
            }
        }
        if (probeTotal > 0 && probeWalkable / (float)probeTotal < 0.55f)
            return;
        for (int dy = -radius; dy <= radius; dy++)
        {
            var ny = cy + dy;
            if ((uint)ny >= (uint)t.Height) continue;
            var row = ny * t.Width;
            for (int dx = -radius; dx <= radius; dx++)
            {
                var nx = cx + dx;
                if ((uint)nx >= (uint)t.Width) continue;
                _dynamicBlocked[row + nx] = expireAt;
            }
        }
    }

    /// <summary>
    /// Regulated Pure Pursuit lookahead selector over the active simplified global navigation line.
    /// Walks forward along the route polyline by arc-length lookahead (regulated down on sharp turns),
    /// prefers 1-cell wall-clearance LOS, and refuses degenerate self-feet clicks (&lt; 6 cells) unless
    /// at the final destination.
    /// </summary>
    internal static (int X, int Y) SelectPurePursuitLookahead(
        Poe2Live.TerrainData t,
        List<(int X, int Y)> points,
        int startIdx,
        NumVec2 projectedPos,
        NumVec2 playerGrid,
        float stepGrid,
        out bool hadVisibleLookahead)
    {
        hadVisibleLookahead = false;
        var rawPx = Math.Clamp((int)MathF.Round(playerGrid.X), 0, t.Width - 1);
        var rawPy = Math.Clamp((int)MathF.Round(playerGrid.Y), 0, t.Height - 1);
        var (px, py) = AStarPathfinder.NearestWalkable(t.Walkable, t.Width, t.Height, rawPx, rawPy, minValue: 2, maxRadius: 8);
        var start = Math.Clamp(startIdx, 0, Math.Max(0, points.Count - 2));
        var goalPt = points[^1];
        var distToGoal = (new NumVec2(goalPt.X, goalPt.Y) - playerGrid).Length();
        var minLookahead = distToGoal <= 9f ? 2.0f : 6.0f;

        // Curvature regulation: never cut straight across a sharp corner/hairpin (> ~50 deg),
        // because on elevated bridges/catwalks that projects the click into the chasm/railing inside the turn.
        // On narrow bridges/catwalks (7x7 walk ratio < 55% or player on low-clearance cell), cap lookahead to <= 14
        // cells so clicks never pierce railings onto an underlying/return walkway.
        var desiredLookahead = Math.Clamp(stepGrid, 14f, 28f);
        var onNarrowBridge = t.Walkable[py * t.Width + px] <= 2;
        if (!onNarrowBridge)
        {
            int pTot = 0, pWalk = 0;
            for (int dy = -3; dy <= 3; dy++)
            {
                var ny = py + dy;
                if ((uint)ny >= (uint)t.Height) continue;
                var row = ny * t.Width;
                for (int dx = -3; dx <= 3; dx++)
                {
                    var nx = px + dx;
                    if ((uint)nx >= (uint)t.Width) continue;
                    pTot++;
                    if (t.Walkable[row + nx] != 0) pWalk++;
                }
            }
            onNarrowBridge = pTot > 0 && pWalk / (float)pTot < 0.55f;
        }
        if (onNarrowBridge)
            desiredLookahead = Math.Min(desiredLookahead, 14f);
        var hasSharpCornerStop = false;
        var cornerStopIdx = points.Count - 1;
        var accumForCorner = 0f;
        var cornerCursor = projectedPos;
        for (int i = start + 1; i < points.Count - 1 && accumForCorner <= desiredLookahead + 6f; i++)
        {
            var pCur = new NumVec2(points[i].X, points[i].Y);
            var segLen = (pCur - cornerCursor).Length();
            accumForCorner += segLen;
            cornerCursor = pCur;

            var dPlayerCorner = (pCur - playerGrid).Length();
            if (dPlayerCorner < 7.0f)
                continue;

            var v1 = pCur - new NumVec2(points[i - 1].X, points[i - 1].Y);
            var v2 = new NumVec2(points[i + 1].X, points[i + 1].Y) - pCur;
            var l1 = v1.Length();
            var l2 = v2.Length();
            if (l1 >= 10f && l2 >= 10f)
            {
                var cos = Math.Clamp(NumVec2.Dot(v1, v2) / (l1 * l2), -1f, 1f);
                if (cos < 0.65f)
                {
                    hasSharpCornerStop = true;
                    cornerStopIdx = i;
                    desiredLookahead = Math.Min(desiredLookahead, Math.Max(minLookahead, accumForCorner));
                    break;
                }
            }
        }

        // Sample candidate lookahead points forward along the route polyline every ~3 cells up to desiredLookahead
        var candidates = new List<(int X, int Y, float Dist)>(16);
        var curPos = projectedPos;
        var accumArc = 0f;
        var maxSegIdx = hasSharpCornerStop ? cornerStopIdx : points.Count - 1;
        for (int i = start + 1; i <= maxSegIdx && accumArc <= desiredLookahead + 6f; i++)
        {
            var nextPos = new NumVec2(points[i].X, points[i].Y);
            var seg = nextPos - curPos;
            var segLen = seg.Length();
            if (segLen < 0.5f) continue;

            var subSteps = Math.Max(1, (int)MathF.Ceiling(segLen / 3.5f));
            for (int s = 1; s <= subSteps; s++)
            {
                var frac = s / (float)subSteps;
                var pt = curPos + seg * frac;
                var stepArc = accumArc + segLen * frac;
                if (stepArc > desiredLookahead && accumArc < desiredLookahead)
                {
                    frac = (desiredLookahead - accumArc) / segLen;
                    pt = curPos + seg * frac;
                    stepArc = desiredLookahead;
                }
                var gx = Math.Clamp((int)MathF.Round(pt.X), 0, t.Width - 1);
                var gy = Math.Clamp((int)MathF.Round(pt.Y), 0, t.Height - 1);
                if (t.Walkable[gy * t.Width + gx] == 0)
                    (gx, gy) = AStarPathfinder.NearestWalkable(t.Walkable, t.Width, t.Height, gx, gy, minValue: 2, maxRadius: 4);
                var dPlayer = (new NumVec2(gx, gy) - playerGrid).Length();
                if (dPlayer >= minLookahead || (i == maxSegIdx && s == subSteps))
                    candidates.Add((gx, gy, dPlayer));
                if (stepArc >= desiredLookahead)
                    break;
            }

            accumArc += segLen;
            curPos = nextPos;
            if (hasSharpCornerStop && i == cornerStopIdx)
                break;
        }

        // 1) Prefer farthest candidate with 1-cell clearance LOS (regulated pure pursuit carrot)
        var maxAcceptDist = onNarrowBridge ? desiredLookahead + 1.5f : desiredLookahead + 6f;
        for (int i = candidates.Count - 1; i >= 0; i--)
        {
            var c = candidates[i];
            if (c.Dist > maxAcceptDist) continue;
            if (t.Walkable[c.Y * t.Width + c.X] < 2) continue;
            if (AStarPathfinder.HasClearLineOfSight(t.Walkable, t.Width, t.Height, px, py, c.X, c.Y, clearanceRadius: 1))
            {
                hadVisibleLookahead = true;
                return (c.X, c.Y);
            }
        }
        for (int i = candidates.Count - 1; i >= 0; i--)
        {
            var c = candidates[i];
            if (c.Dist > maxAcceptDist) continue;
            if (AStarPathfinder.HasClearLineOfSight(t.Walkable, t.Width, t.Height, px, py, c.X, c.Y, clearanceRadius: 1))
            {
                hadVisibleLookahead = true;
                return (c.X, c.Y);
            }
        }

        // 2) Fallback: farthest candidate with standard walkable LOS (narrow doorways)
        for (int i = candidates.Count - 1; i >= 0; i--)
        {
            var c = candidates[i];
            if (c.Dist > maxAcceptDist) continue;
            if (t.Walkable[c.Y * t.Width + c.X] < 2) continue;
            if (AStarPathfinder.HasLineOfSight(t.Walkable, t.Width, t.Height, px, py, c.X, c.Y))
            {
                hadVisibleLookahead = true;
                return (c.X, c.Y);
            }
        }
        for (int i = candidates.Count - 1; i >= 0; i--)
        {
            var c = candidates[i];
            if (c.Dist > maxAcceptDist) continue;
            if (AStarPathfinder.HasLineOfSight(t.Walkable, t.Width, t.Height, px, py, c.X, c.Y))
            {
                hadVisibleLookahead = true;
                return (c.X, c.Y);
            }
        }

        // 3) Corner-pinched/narrow-bridge fallback: honor sharp-corner stop if set; otherwise walk
        //    forward ~14 cells along the catwalk rather than clicking our own feet/hitbox.
        if (hasSharpCornerStop)
            return points[cornerStopIdx];

        var bridgeMinLookahead = distToGoal <= 16f ? minLookahead : Math.Max(minLookahead, 14f);
        for (int i = candidates.Count - 1; i >= 0; i--)
        {
            var c = candidates[i];
            if (c.Dist >= bridgeMinLookahead && c.Dist <= desiredLookahead + 4f)
                return (c.X, c.Y);
        }
        for (int i = start + 1; i <= maxSegIdx; i++)
        {
            var pt = points[i];
            var d = (new NumVec2(pt.X, pt.Y) - playerGrid).Length();
            if (d >= bridgeMinLookahead || i == maxSegIdx)
                return pt;
        }

        return points[maxSegIdx];
    }

    private void PerformCornerUnstuck(ScriptGameSnapshot s, double destX, double destY, int attempt)
    {
        double escapeX = s.PlayerGrid.X;
        double escapeY = s.PlayerGrid.Y;
        var foundOpen = false;

        if (s.Terrain is { } t)
        {
            var clearance = GetOrBuildWallClearance(s.AreaHash, t);
            var blockedDir = _lastStepTarget != default && (_lastStepTarget - s.PlayerGrid).LengthSquared() > 1f
                ? _lastStepTarget - s.PlayerGrid
                : new NumVec2((float)(destX - s.PlayerGrid.X), (float)(destY - s.PlayerGrid.Y));
            var blen = blockedDir.Length();
            blockedDir = blen > 0.01f ? blockedDir / blen : NumVec2.UnitX;

            var bestScore = float.NegativeInfinity;
            var rawPx = Math.Clamp((int)MathF.Round(s.PlayerGrid.X), 0, t.Width - 1);
            var rawPy = Math.Clamp((int)MathF.Round(s.PlayerGrid.Y), 0, t.Height - 1);
            // Critical fix: snap player cell out of [0] wall edge before testing escape LOS rays!
            var (px, py) = AStarPathfinder.NearestWalkable(t.Walkable, t.Width, t.Height, rawPx, rawPy, minValue: 2, maxRadius: 8);
            var sideSign = (attempt % 2 == 1) ? 1f : -1f;

            for (int k = 0; k < 16; k++)
            {
                var angle = k * (MathF.PI * 2f / 16f);
                var dir = new NumVec2(MathF.Cos(angle), MathF.Sin(angle));
                foreach (var dist in new[] { 18f, 12f, 7f })
                {
                    var cx = (int)MathF.Round(px + dir.X * dist);
                    var cy = (int)MathF.Round(py + dir.Y * dist);
                    if ((uint)cx >= (uint)t.Width || (uint)cy >= (uint)t.Height) continue;
                    // Avoid kicking the character into G2_town's false-walkable side wagon (378..415, 320..360)
                    if (string.Equals(s.AreaCode, "G2_town", StringComparison.OrdinalIgnoreCase)
                        && cx >= 378 && cx <= 415 && cy >= 320 && cy <= 360)
                        continue;
                    var idx = cy * t.Width + cx;
                    var walkVal = t.Walkable[idx];
                    if (walkVal == 0) continue;
                    if (!AStarPathfinder.HasLineOfSight(t.Walkable, t.Width, t.Height, px, py, cx, cy)) continue;

                    var wallPenalty = clearance is not null && idx < clearance.Length ? clearance[idx] : 0;
                    var dynPenalty = _dynamicBlocked.ContainsKey(idx) ? 20f : 0f;
                    // Prefer open cells (high native clearance nibble 4/5, low wall penalty), perpendicular or backing away from wall
                    var dotBlocked = NumVec2.Dot(dir, blockedDir);
                    var cross = blockedDir.X * dir.Y - blockedDir.Y * dir.X;
                    var score = walkVal * 4f + (14f - wallPenalty) * 2.5f - dynPenalty
                        + (1f - MathF.Abs(dotBlocked)) * 6f
                        + cross * sideSign * 3f
                        - MathF.Max(0f, dotBlocked) * 12f;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        escapeX = cx;
                        escapeY = cy;
                        foundOpen = true;
                    }
                }
            }

            // Secondary fallback if every ray was blocked (tight alcove): head straight to nearest high-clearance open cell.
            if (!foundOpen)
            {
                var (ox, oy) = AStarPathfinder.NearestWalkable(t.Walkable, t.Width, t.Height, rawPx, rawPy, minValue: 4, maxRadius: 20);
                if (t.Walkable[oy * t.Width + ox] != 0 && (ox != rawPx || oy != rawPy))
                {
                    escapeX = ox;
                    escapeY = oy;
                    foundOpen = true;
                }
            }
        }

        var isTownArea = !string.IsNullOrEmpty(s.AreaCode)
            && s.AreaCode.Contains("town", StringComparison.OrdinalIgnoreCase);

        if (foundOpen)
        {
            var onNarrowChoke = false;
            if (s.Terrain is { } ct)
            {
                int total = 0, walk = 0;
                var cpx = Math.Clamp((int)MathF.Round(s.PlayerGrid.X), 0, ct.Width - 1);
                var cpy = Math.Clamp((int)MathF.Round(s.PlayerGrid.Y), 0, ct.Height - 1);
                for (int dy = -3; dy <= 3; dy++)
                {
                    var ny = cpy + dy;
                    if ((uint)ny >= (uint)ct.Height) continue;
                    var row = ny * ct.Width;
                    for (int dx = -3; dx <= 3; dx++)
                    {
                        var nx = cpx + dx;
                        if ((uint)nx >= (uint)ct.Width) continue;
                        total++;
                        if (ct.Walkable[row + nx] != 0) walk++;
                    }
                }
                onNarrowChoke = total > 0 && walk / (float)total < 0.60f;
            }
            var (sx, sy) = ComputeSafeMoveScreenPoint(s, escapeX, escapeY);
            if (_ctx.EnsureInputReady($"cornerUnstuck -> ({escapeX:F0},{escapeY:F0})", needsMouse: true))
            {
                _ctx.EffectiveInput.MouseMove(sx, sy);
                if (attempt >= 2 && !onNarrowChoke && !isTownArea)
                {
                    _ctx.EffectiveInput.Tap(0x20, 45, _ctx.CancellationToken); // Space roll toward open floor
                    _ctx.Sleep(120);
                    _ctx.EffectiveInput.MouseClick(sx, sy, MouseButton.Left, 220, _ctx.CancellationToken);
                }
                else
                {
                    _ctx.EffectiveInput.MouseClick(sx, sy, MouseButton.Left, 240, _ctx.CancellationToken);
                }
            }
        }
        else
        {
            // Never dodge-roll blindly toward the wall! Point opposite to blocked direction first.
            // In town areas, walk only (never trigger Space dodge-roll in towns/caravans).
            var oppositeX = s.PlayerGrid.X - (destX - s.PlayerGrid.X);
            var oppositeY = s.PlayerGrid.Y - (destY - s.PlayerGrid.Y);
            var (sx, sy) = ComputeSafeMoveScreenPoint(s, oppositeX, oppositeY);
            if (_ctx.EnsureInputReady($"cornerUnstuckFallback -> ({oppositeX:F0},{oppositeY:F0})", needsMouse: true))
            {
                _ctx.EffectiveInput.MouseMove(sx, sy);
                if (isTownArea)
                    _ctx.EffectiveInput.MouseClick(sx, sy, MouseButton.Left, 240, _ctx.CancellationToken);
                else
                    _ctx.EffectiveInput.Tap(0x20, 45, _ctx.CancellationToken);
            }
        }
    }

    internal static Poe2Live.EntityDot? FindBlockingDoorNearGate(ScriptGameSnapshot s, (int X, int Y) gatePt)
    {
        var gateVec = new NumVec2(gatePt.X, gatePt.Y);
        Poe2Live.EntityDot? best = null;
        var bestDist = float.MaxValue;
        for (int i = 0; i < s.Entities.Count; i++)
        {
            var e = s.Entities[i];
            if (!e.HasTargetableComponent || !e.IsTargetable || e.Opened || e.IsLocked)
                continue;
            if (e.Category is Poe2Live.EntityCategory.Monster or Poe2Live.EntityCategory.Player or Poe2Live.EntityCategory.Loot or Poe2Live.EntityCategory.Transition)
                continue;
            var meta = e.Metadata ?? "";
            if (meta.Contains("AreaTransition", StringComparison.OrdinalIgnoreCase)
                || meta.Contains("BossForceFieldDoor", StringComparison.OrdinalIgnoreCase)
                || meta.Contains("BossRootDoor", StringComparison.OrdinalIgnoreCase))
                continue;
            var isDoorOrGate = meta.Contains("Door", StringComparison.OrdinalIgnoreCase)
                || meta.Contains("Gate", StringComparison.OrdinalIgnoreCase)
                || meta.Contains("Portcullis", StringComparison.OrdinalIgnoreCase)
                || meta.Contains("Barricade", StringComparison.OrdinalIgnoreCase)
                || meta.Contains("Lever", StringComparison.OrdinalIgnoreCase)
                || meta.Contains("Switch", StringComparison.OrdinalIgnoreCase);
            if (!isDoorOrGate)
                continue;
            var dGate = (e.Grid - gateVec).Length();
            var dPlayer = (e.Grid - s.PlayerGrid).Length();
            if (dGate > 30f && dPlayer > 28f)
                continue;
            if (dGate < bestDist)
            {
                bestDist = dGate;
                best = e;
            }
        }
        return best;
    }

    internal static bool IsMatchingChestLabel(string text, string meta, string? shortName)
    {
        if (!string.IsNullOrWhiteSpace(shortName)
            && (text.Contains(shortName, StringComparison.OrdinalIgnoreCase)
                || meta.Contains(shortName, StringComparison.OrdinalIgnoreCase)))
            return true;
        return text.Contains('箱') || text.Contains('匣') || text.Contains('櫃') || text.Contains('柜')
            || text.Contains("補給", StringComparison.Ordinal) || text.Contains("补给", StringComparison.Ordinal)
            || text.Contains("Chest", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Crate", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Box", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Cache", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Coffer", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Strongbox", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Stash", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Suppl", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("/Chests", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("Crate", StringComparison.OrdinalIgnoreCase);
    }

    private void ClearDynamicBlockedNear(ScriptGameSnapshot s, (int X, int Y) center, int radius)
    {
        if (s.Terrain is not { } t || _dynamicBlocked.Count == 0)
            return;
        for (int dy = -radius; dy <= radius; dy++)
        {
            var ny = center.Y + dy;
            if ((uint)ny >= (uint)t.Height) continue;
            var row = ny * t.Width;
            for (int dx = -radius; dx <= radius; dx++)
            {
                var nx = center.X + dx;
                if ((uint)nx >= (uint)t.Width) continue;
                _dynamicBlocked.Remove(row + nx);
            }
        }
    }

    private enum PathEndpointAction { None, Continue, AbortGateApproach, AbortDeadEnd }

    private PathEndpointAction TryHandleGateBridgeOrDeadEnd(
        ScriptGameSnapshot s,
        uint startAreaHash,
        double destX,
        double destY,
        double arriveDist,
        Func<bool>? onEnRouteTick,
        ref int gateApproachAttempts,
        ref int deadEndHits)
    {
        if (_cachedPoints is not { Count: > 0 })
            return PathEndpointAction.None;

        var tip = _cachedPoints[^1];
        var distTip = (new NumVec2(tip.X, tip.Y) - s.PlayerGrid).Length();

        if (_cachedPathIsGateBridge)
        {
            if (distTip > Math.Max(arriveDist, 18.0))
                return PathEndpointAction.None;

            if (_inGateDoorInteract)
                return PathEndpointAction.None;

            if (_gateDoorAreaHash != startAreaHash)
            {
                _gateDoorAreaHash = startAreaHash;
                _gateDoorAttempts.Clear();
            }

            _ctx.Log($"[NAV] 已抵达动态门/路障前 ({tip.X},{tip.Y})，尝试开门、刷新地形并直行通过");
            var prevRev = s.Terrain?.Revision ?? -1;
            var blockingDoor = FindBlockingDoorNearGate(s, tip);
            var doorOpened = false;
            if (!_ctx.DryRun && blockingDoor is { } door)
            {
                _gateDoorAttempts.TryGetValue(door.Id, out var prevTries);
                if (prevTries < 2)
                {
                    _gateDoorAttempts[door.Id] = prevTries + 1;
                    _inGateDoorInteract = true;
                    try
                    {
                        interact(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["id"] = (int)door.Id },
                            new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                            {
                                ["arriveDist"] = 19.0,
                                ["expectZoneChange"] = false,
                                ["retries"] = 2,
                                ["timeoutMs"] = 5000,
                            });
                    }
                    finally
                    {
                        _inGateDoorInteract = false;
                    }
                }
                else
                {
                    _ctx.Log($"[NAV] 动态门 {door.Id} 已尝试 {prevTries} 次，跳过重复点击直接刷新地形");
                }
            }
            onEnRouteTick?.Invoke();
            ClearDynamicBlockedNear(s, tip, radius: 14);
            _ctx.Runtime.RequestTerrainRefresh();

            var terrainRefreshed = false;
            var gateCleared = false;
            if (!_ctx.DryRun)
            {
                var waitEnd = _ctx.Clock.UtcNow.AddMilliseconds(900);
                var secondRefreshSent = false;
                var waitStart = _ctx.Clock.UtcNow;
                while (_ctx.Clock.UtcNow < waitEnd)
                {
                    _ctx.Sleep(100);
                    var cur = _ctx.Snap();
                    if (!cur.InGame || cur.AreaHash != startAreaHash)
                        break;
                    if (!secondRefreshSent && (_ctx.Clock.UtcNow - waitStart).TotalMilliseconds >= 380)
                    {
                        secondRefreshSent = true;
                        _ctx.Runtime.RequestTerrainRefresh();
                    }
                    if (blockingDoor is { } bd && !doorOpened)
                    {
                        var updated = cur.Entities.FirstOrDefault(e => e.Id == bd.Id);
                        if (updated.Id == 0 || !updated.IsTargetable || updated.Opened)
                        {
                            doorOpened = true;
                            _ctx.Runtime.RequestTerrainRefresh();
                        }
                    }
                    if (cur.Terrain is { } ct && ct.Revision != prevRev)
                    {
                        terrainRefreshed = true;
                        var probe = AStarPathfinder.FindGlobalPath(
                            ct.Walkable, ct.Width, ct.Height,
                            (int)MathF.Round(cur.PlayerGrid.X), (int)MathF.Round(cur.PlayerGrid.Y),
                            (int)MathF.Round((float)destX), (int)MathF.Round((float)destY),
                            maxNodes: 200_000);
                        if (probe is { IsGateBridge: false })
                        {
                            gateCleared = true;
                            break;
                        }
                    }
                }
            }

            InvalidateCache();
            if (!_ctx.DryRun && (doorOpened || terrainRefreshed || gateCleared) && ++gateApproachAttempts <= 2)
            {
                var afterDoorSnap = _ctx.Snap();
                if (doorOpened && !gateCleared && blockingDoor is { } bd)
                {
                    var thruDir = bd.Grid - afterDoorSnap.PlayerGrid;
                    var thruLen = thruDir.Length();
                    if (thruLen > 0.5f)
                    {
                        var thruPt = bd.Grid + (thruDir / thruLen) * 14f;
                        var (tsx, tsy) = ComputeSafeMoveScreenPoint(afterDoorSnap, thruPt.X, thruPt.Y);
                        if (_ctx.EnsureInputReady($"doorWalkThrough -> ({thruPt.X:F0},{thruPt.Y:F0})", needsMouse: true))
                            _ctx.EffectiveInput.MouseClick(tsx, tsy, MouseButton.Left, 240, _ctx.CancellationToken);
                        _ctx.Sleep(180);
                    }
                }
                return PathEndpointAction.Continue;
            }
            return PathEndpointAction.AbortGateApproach;
        }

        if (!_cachedPathReachedGoal && distTip <= 14.0)
        {
            var destDist = (new NumVec2((float)destX, (float)destY) - s.PlayerGrid).Length();
            if (destDist > arriveDist)
            {
                deadEndHits++;
                _ctx.Log($"[NAV] 局部路径止于墙角/死路 ({tip.X},{tip.Y})，目标 ({destX:F0},{destY:F0}) 隔墙不可达 (#{deadEndHits}/2)，标记动态障碍并刷新地形");
                MarkDynamicObstacleAhead(s, destX, destY, radius: 6);
                _ctx.Runtime.RequestTerrainRefresh();
                InvalidateCache();
                if (_ctx.DryRun || deadEndHits >= 2)
                    return PathEndpointAction.AbortDeadEnd;
                PerformCornerUnstuck(s, destX, destY, deadEndHits);
                _ctx.Sleep(180);
                return PathEndpointAction.Continue;
            }
        }

        return PathEndpointAction.None;
    }

    private bool HasEngageableMonsterNearby(ScriptGameSnapshot s, double maxDist)
    {
        var monsters = _world.findMonsters(maxDist);
        if (monsters.Length == 0)
            return false;
        if (s.Terrain is not { } t)
            return true;
        var px = Math.Clamp((int)MathF.Round(s.PlayerGrid.X), 0, t.Width - 1);
        var py = Math.Clamp((int)MathF.Round(s.PlayerGrid.Y), 0, t.Height - 1);
        var (spx, spy) = AStarPathfinder.NearestWalkable(t.Walkable, t.Width, t.Height, px, py, minValue: 1, maxRadius: 6);
        for (int i = 0; i < monsters.Length; i++)
        {
            var m = monsters[i];
            if (m.dist <= 16.0 && Math.Abs(m.worldZ - s.PlayerWorld.Z) <= 55.0)
                return true;
            var mx = Math.Clamp((int)MathF.Round((float)m.x), 0, t.Width - 1);
            var my = Math.Clamp((int)MathF.Round((float)m.y), 0, t.Height - 1);
            if (Math.Abs(m.worldZ - s.PlayerWorld.Z) > 55.0)
                continue;
            if (AStarPathfinder.HasLineOfSight(t.Walkable, t.Width, t.Height, spx, spy, mx, my))
                return true;
        }
        return false;
    }

    private static bool IsCaravanTown(string? areaCode)
        => string.Equals(areaCode, "G2_town", StringComparison.OrdinalIgnoreCase)
            || string.Equals(areaCode, "C_G2_town", StringComparison.OrdinalIgnoreCase);

    private static bool IsNarrowWalkableChoke(Poe2Live.TerrainData t, int cx, int cy, float maxRatio = 0.55f)
    {
        if (cx < 0 || cy < 0 || cx >= t.Width || cy >= t.Height)
            return false;
        if (t.Walkable[cy * t.Width + cx] <= 2)
            return true;
        int total = 0, walk = 0;
        for (int dy = -3; dy <= 3; dy++)
        {
            var ny = cy + dy;
            if ((uint)ny >= (uint)t.Height) continue;
            var row = ny * t.Width;
            for (int dx = -3; dx <= 3; dx++)
            {
                var nx = cx + dx;
                if ((uint)nx >= (uint)t.Width) continue;
                total++;
                if (t.Walkable[row + nx] != 0) walk++;
            }
        }
        return total > 0 && walk / (float)total < maxRatio;
    }

    private void InvalidateCache()
    {
        _cachedPoints = null;
        _cachedPathIdx = 0;
        _cachedTerrainRev = -1;
        _cachedPathIsGateBridge = false;
        _cachedPathReachedGoal = false;
        _cachedAtUtc = DateTime.MinValue;
    }

    private (int screenX, int screenY) ComputeSafeMoveScreenPoint(
        ScriptGameSnapshot s,
        double targetGx,
        double targetGy,
        bool holdingMoveDrag = false,
        double skipAvoidNearGx = double.NaN,
        double skipAvoidNearGy = double.NaN)
        => Modules.NavigatorService.ComputeSafeScreenPoint(s, targetGx, targetGy, holdingMoveDrag, skipAvoidNearGx, skipAvoidNearGy);
}
