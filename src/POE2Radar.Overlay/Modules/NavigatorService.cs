using NumVec2 = System.Numerics.Vector2;
using GameVec2 = POE2Radar.Core.Game.Vector2;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Core.Geometry;
using POE2Radar.Core.Pathfinding;
using POE2Radar.Core.Time;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Scripting;

namespace POE2Radar.Overlay.Modules;

public enum NavStepStatus
{
    Arrived,
    Moving,
    StuckRecovering,
    Unreachable,
    NoTerrain,
}

public sealed record NavStepResult(
    NavStepStatus Status,
    float Distance,
    int NextX,
    int NextY,
    int ScreenX,
    int ScreenY,
    string Note);

public sealed class NavigatorService
{
    private const float CacheDestTolerance = 6f;
    private const float CachePlayerDeviationTolerance = 15f;
    private const double CacheMaxAgeMs = 1500.0;
    private const float StepLookaheadGrid = 18f;
    private const int DefaultMoveHoldMs = 140;
    private const int AStarMaxNodes = 300_000;

    private readonly object _lock = new();
    private readonly IClock _clock;
    private readonly Action<List<(int X, int Y)>?, string?>? _setPathHighlight;
    private readonly HashSet<(int X, int Y)> _blockedCells = new();
    private int _blockedTerrainRev = -1;
    private readonly KnownMapCoveragePlanner _knownMapPlanner = new();
    private readonly FrontierCommitmentController _frontier = new();
    private readonly NavRecoveryController _recovery;

    private uint _areaHash;
    private byte[]? _wallClearanceCost;
    private int _wallClearanceWidth;
    private int _wallClearanceHeight;
    private int _wallClearanceRev = -1;
    private int _cachedTerrainRev = -1;
    private NumVec2 _cachedDest;
    private DateTime _cachedAtUtc = DateTime.MinValue;
    private PathCorridor? _cachedCorridor;
    private int _cachedPathIdx;

    private uint _lastTargetEntityId;

    public NavigatorService(
        IClock? clock = null,
        Action<List<(int X, int Y)>?, string?>? setPathHighlight = null,
        double stuckThresholdMs = 2000.0)
    {
        _clock = clock ?? SystemClock.Instance;
        _setPathHighlight = setPathHighlight;
        _recovery = new NavRecoveryController(stuckThresholdMs);
    }

    public NavStepResult StepToward(
        ScriptGameSnapshot snap,
        WorldModel world,
        InputArbiter arbiter,
        float destX,
        float destY,
        float arriveDist = 14f,
        string moveKey = "LMB",
        uint targetEntityId = 0,
        string? label = null,
        CancellationToken ct = default)
    {
        return StepTowardCore(
            snap, world, arbiter, destX, destY, arriveDist, moveKey, targetEntityId, label, InputPriority.Navigation, ct);
    }

    public NavStepResult ExploreFrontier(
        ScriptGameSnapshot snap,
        WorldModel world,
        InputArbiter arbiter,
        string moveKey = "LMB",
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snap);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(arbiter);
        ct.ThrowIfCancellationRequested();

        lock (_lock)
        {
            EnsureZoneLocked(snap.AreaHash);
        }

        if (!HasValidTerrain(snap.Terrain))
        {
            return new NavStepResult(
                NavStepStatus.NoTerrain,
                0f,
                (int)MathF.Round(snap.PlayerGrid.X),
                (int)MathF.Round(snap.PlayerGrid.Y),
                0,
                0,
                "no_terrain");
        }

        var terrain = snap.Terrain!;
        HashSet<(int X, int Y)>? blockedSnapshot;
        lock (_lock)
        {
            EnsureBlockedCellsRevLocked(terrain.Revision);
            blockedSnapshot = _blockedCells.Count > 0 ? new HashSet<(int X, int Y)>(_blockedCells) : null;
        }

        var now = _clock.UtcNow;
        Func<int, int, bool>? blockedFn = blockedSnapshot is not null ? (x, y) => blockedSnapshot.Contains((x, y)) : null;

        // Primary: Known-Map Global Coverage (AOI Watchman Route + Rare .tdt Semantic Prior) directly on memory TerrainData
        var coverageWp = _knownMapPlanner.SelectNextWaypoint(
            snap.AreaHash,
            terrain,
            snap.PlayerGrid.X,
            snap.PlayerGrid.Y,
            now,
            tilePaths: snap.TilePaths,
            landmarks: snap.Landmarks,
            isBlocked: blockedFn,
            arriveDist: 16f,
            isExplored: snap.IsCellExplored);

        if (coverageWp is { } wp)
        {
            var covRes = StepTowardCore(
                snap,
                world,
                arbiter,
                wp.X,
                wp.Y,
                arriveDist: 14f,
                moveKey: moveKey,
                targetEntityId: 0,
                label: $"Coverage:{wp.Label} ({wp.X},{wp.Y})",
                priority: InputPriority.Explore,
                ct: ct);

            if (covRes.Status == NavStepStatus.Unreachable)
                _knownMapPlanner.MarkBlockedNear(wp.X, wp.Y, _clock.UtcNow);

            return covRes;
        }

        // Secondary fallback: fine-grained committed frontier sweep if known-map AOI tour completed
        var frontier = _frontier.SelectOrMaintainTarget(
            snap.AreaHash,
            terrain.Walkable,
            terrain.Width,
            terrain.Height,
            snap.PlayerGrid.X,
            snap.PlayerGrid.Y,
            snap.IsCellExplored,
            now,
            minDist: 18,
            maxDist: 260,
            isBlocked: blockedFn,
            arriveDist: 14f);

        if (frontier is not { } target)
        {
            _setPathHighlight?.Invoke(null, null);
            return new NavStepResult(
                NavStepStatus.Unreachable,
                0f,
                (int)MathF.Round(snap.PlayerGrid.X),
                (int)MathF.Round(snap.PlayerGrid.Y),
                0,
                0,
                "fully_explored");
        }

        var res = StepTowardCore(
            snap,
            world,
            arbiter,
            target.X,
            target.Y,
            arriveDist: 14f,
            moveKey: moveKey,
            targetEntityId: 0,
            label: $"Explore ({target.X},{target.Y})",
            priority: InputPriority.Explore,
            ct: ct);

        if (res.Status == NavStepStatus.Unreachable)
            _frontier.BlacklistNear(target.X, target.Y, _clock.UtcNow);

        return res;
    }

    public void ClearCache()
    {
        lock (_lock)
        {
            _cachedCorridor = null;
            _cachedPathIdx = 0;
            _cachedTerrainRev = -1;
            _cachedAtUtc = DateTime.MinValue;
            _blockedCells.Clear();
            _blockedTerrainRev = -1;
            _knownMapPlanner.Reset();
            _frontier.Reset();
            _recovery.Reset();
            _lastTargetEntityId = 0;
        }
        _frontier.Reset();

        _setPathHighlight?.Invoke(null, null);
    }

    private NavStepResult StepTowardCore(
        ScriptGameSnapshot snap,
        WorldModel world,
        InputArbiter arbiter,
        float destX,
        float destY,
        float arriveDist,
        string moveKey,
        uint targetEntityId,
        string? label,
        InputPriority priority,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(snap);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(arbiter);
        ct.ThrowIfCancellationRequested();

        var now = _clock.UtcNow;
        var destVec = new NumVec2(destX, destY);
        var dist = (destVec - snap.PlayerGrid).Length();
        var destIx = (int)MathF.Round(destX);
        var destIy = (int)MathF.Round(destY);

        lock (_lock)
        {
            EnsureZoneLocked(snap.AreaHash);

            if (targetEntityId != 0 && targetEntityId != _lastTargetEntityId)
            {
                _lastTargetEntityId = targetEntityId;
                _recovery.Reset();
            }
        }

        if (dist <= arriveDist)
        {
            lock (_lock)
            {
                _recovery.Reset();
            }

            _setPathHighlight?.Invoke(null, null);
            return new NavStepResult(NavStepStatus.Arrived, dist, destIx, destIy, 0, 0, "arrived");
        }

        if (!HasValidTerrain(snap.Terrain))
        {
            return new NavStepResult(NavStepStatus.NoTerrain, dist, destIx, destIy, 0, 0, "no_terrain");
        }

        var terrain = snap.Terrain!;
        var corridor = GetOrComputeCorridor(snap, terrain, destVec, now, forceReplan: false, out var startIdx, out var proj);
        var remArc = corridor is not null ? proj.RemainingArcLength : float.NaN;
        var isTownArea = !string.IsNullOrEmpty(snap.AreaCode)
            && snap.AreaCode.Contains("town", StringComparison.OrdinalIgnoreCase);

        NavRecoveryDecision recoveryDec;
        lock (_lock)
        {
            recoveryDec = _recovery.UpdateAndEvaluate(
                now,
                snap.PlayerGrid,
                remArc,
                terrain.Walkable,
                terrain.Width,
                terrain.Height,
                corridor,
                startIdx,
                destVec,
                isTownArea,
                maxTierBeforeAbort: 4);
        }

        if (recoveryDec.Action != NavRecoveryActionKind.None)
        {
            return ExecuteStuckRecovery(
                recoveryDec, snap, world, arbiter, terrain, corridor, startIdx, destVec, dist, moveKey, targetEntityId, label, priority, now, ct);
        }

        if (corridor is null || corridor.Points.Count == 0)
        {
            _setPathHighlight?.Invoke(null, null);
            return new NavStepResult(NavStepStatus.Unreachable, dist, destIx, destIy, 0, 0, "no_path");
        }

        var path = corridor.Points;
        var remaining = startIdx > 0 && startIdx < path.Count - 1
            ? path.GetRange(startIdx, path.Count - startIdx)
            : path;
        _setPathHighlight?.Invoke(remaining, label ?? $"Nav ({destIx},{destIy})");

        var lookahead = CorridorPurePursuit.SelectLookahead(
            terrain.Walkable, terrain.Width, terrain.Height, corridor, startIdx, proj.ClosestPoint, snap.PlayerGrid, StepLookaheadGrid);
        var (sx, sy) = ComputeSafeScreenPoint(
            snap, lookahead.X, lookahead.Y,
            skipAvoidNearGx: targetEntityId != 0 ? destX : double.NaN,
            skipAvoidNearGy: targetEntityId != 0 ? destY : double.NaN,
            activeCorridor: corridor, corridorSegIdx: startIdx);
        DispatchMove(arbiter, moveKey, sx, sy, priority, ct);

        return new NavStepResult(NavStepStatus.Moving, dist, lookahead.X, lookahead.Y, sx, sy, label ?? "moving");
    }

    private NavStepResult ExecuteStuckRecovery(
        NavRecoveryDecision decision,
        ScriptGameSnapshot snap,
        WorldModel world,
        InputArbiter arbiter,
        Poe2Live.TerrainData terrain,
        PathCorridor? corridor,
        int corridorSegIdx,
        NumVec2 destVec,
        float dist,
        string moveKey,
        uint targetEntityId,
        string? label,
        InputPriority priority,
        DateTime now,
        CancellationToken ct)
    {
        var destIx = (int)MathF.Round(destVec.X);
        var destIy = (int)MathF.Round(destVec.Y);

        switch (decision.Action)
        {
            case NavRecoveryActionKind.MedialRecenter:
            {
                var (sx, sy) = ComputeSafeScreenPoint(snap, decision.TargetX, decision.TargetY, activeCorridor: corridor, corridorSegIdx: corridorSegIdx);
                DispatchMove(arbiter, moveKey, sx, sy, priority, ct);
                return new NavStepResult(
                    NavStepStatus.StuckRecovering, dist, decision.TargetX, decision.TargetY, sx, sy, "stuck_tier1_medial_recenter");
            }
            case NavRecoveryActionKind.LateralSidestep:
            {
                var (sx, sy) = ComputeSafeScreenPoint(snap, decision.TargetX, decision.TargetY, activeCorridor: corridor, corridorSegIdx: corridorSegIdx);
                DispatchMove(arbiter, moveKey, sx, sy, priority, ct);
                return new NavStepResult(
                    NavStepStatus.StuckRecovering, dist, decision.TargetX, decision.TargetY, sx, sy, "stuck_tier2_latched_sidestep");
            }
            case NavRecoveryActionKind.SoftReplan:
            {
                if (decision.CanStampDynamicBlock)
                    MarkStalledCellBlocked(terrain, snap.PlayerGrid, destVec);

                var replanned = GetOrComputeCorridor(snap, terrain, destVec, now, forceReplan: true, out var startIdx, out var proj);
                if (replanned is null || replanned.Points.Count == 0)
                {
                    return new NavStepResult(
                        NavStepStatus.StuckRecovering, dist, destIx, destIy, 0, 0, "stuck_tier3_no_alt_path");
                }

                var path = replanned.Points;
                var remaining = startIdx > 0 && startIdx < path.Count - 1
                    ? path.GetRange(startIdx, path.Count - startIdx)
                    : path;
                _setPathHighlight?.Invoke(remaining, label ?? $"Replan ({destIx},{destIy})");

                var nextPt = CorridorPurePursuit.SelectLookahead(
                    terrain.Walkable, terrain.Width, terrain.Height, replanned, startIdx, proj.ClosestPoint, snap.PlayerGrid, StepLookaheadGrid);
                var (sx, sy) = ComputeSafeScreenPoint(snap, nextPt.X, nextPt.Y, activeCorridor: replanned, corridorSegIdx: startIdx);
                DispatchMove(arbiter, moveKey, sx, sy, priority, ct);
                return new NavStepResult(
                    NavStepStatus.StuckRecovering, dist, nextPt.X, nextPt.Y, sx, sy,
                    decision.CanStampDynamicBlock ? "stuck_tier3_replan" : "stuck_tier3_replan_choke_protected");
            }
            case NavRecoveryActionKind.BacktrackAlongCorridor:
            {
                // Walk cleanly back along the corridor Medial Axis — DodgeRoll is structurally forbidden in non-combat navigation.
                lock (_lock)
                {
                    _cachedCorridor = null;
                    _cachedAtUtc = DateTime.MinValue;
                }

                var (sx, sy) = ComputeSafeScreenPoint(snap, decision.TargetX, decision.TargetY, activeCorridor: corridor, corridorSegIdx: corridorSegIdx);
                DispatchMove(arbiter, moveKey, sx, sy, priority, ct);
                return new NavStepResult(
                    NavStepStatus.StuckRecovering, dist, decision.TargetX, decision.TargetY, sx, sy, "stuck_tier4_corridor_backtrack");
            }
            default:
            {
                lock (_lock)
                {
                    _cachedCorridor = null;
                    _cachedAtUtc = DateTime.MinValue;
                    _recovery.Reset();
                }

                _setPathHighlight?.Invoke(null, null);

                if (targetEntityId != 0)
                {
                    world.Blacklist(targetEntityId, TimeSpan.FromSeconds(30), "nav_stuck");
                    return new NavStepResult(
                        NavStepStatus.Unreachable, dist, destIx, destIy, 0, 0, "stuck_tier5_blacklisted");
                }

                return new NavStepResult(
                    NavStepStatus.Unreachable, dist, destIx, destIy, 0, 0, "stuck_tier5_unreachable");
            }
        }
    }

    private void MarkStalledCellBlocked(Poe2Live.TerrainData terrain, NumVec2 playerGrid, NumVec2 destVec)
    {
        var dir = destVec - playerGrid;
        var len = dir.Length();
        var step = len > 0.01f ? dir / len : NumVec2.UnitX;

        var blockX = Math.Clamp((int)MathF.Round(playerGrid.X + step.X * 2f), 0, terrain.Width - 1);
        var blockY = Math.Clamp((int)MathF.Round(playerGrid.Y + step.Y * 2f), 0, terrain.Height - 1);
        var rawPx = Math.Clamp((int)MathF.Round(playerGrid.X), 0, terrain.Width - 1);
        var rawPy = Math.Clamp((int)MathF.Round(playerGrid.Y), 0, terrain.Height - 1);
        var (px, py) = AStarPathfinder.NearestWalkable(terrain.Walkable, terrain.Width, terrain.Height, rawPx, rawPy, minValue: 1, maxRadius: 8);
        var fwdX = Math.Clamp((int)MathF.Round(playerGrid.X + step.X * 12f), 0, terrain.Width - 1);
        var fwdY = Math.Clamp((int)MathF.Round(playerGrid.Y + step.Y * 12f), 0, terrain.Height - 1);

        var localHw = PathCorridor.MeasureLocalHalfWidth(terrain.Walkable, terrain.Width, terrain.Height, blockX, blockY, step);
        var wouldSever = PathCorridor.WouldBlockSoleCorridor(
            terrain.Walkable, terrain.Width, terrain.Height, blockX, blockY, blockRadius: 2, px, py, fwdX, fwdY);
        var ctx = new NavFeasibilityContext(
            IsCombatEvasion: false,
            IsTownArea: false,
            IsNarrowCorridor: localHw <= PathCorridor.DefaultNarrowHalfWidth,
            LocalHalfWidth: localHw,
            WouldSeverCorridor: wouldSever);
        if (!NavigationActionFeasibilityFilter.IsAllowed(NavMotionPrimitive.StampDynamicBlock, ctx))
            return;

        lock (_lock)
        {
            EnsureBlockedCellsRevLocked(terrain.Revision);
            _blockedCells.Add((px, py));
            _blockedCells.Add((blockX, blockY));
            _cachedCorridor = null;
            _cachedAtUtc = DateTime.MinValue;
        }
    }

    private PathCorridor? GetOrComputeCorridor(
        ScriptGameSnapshot snap,
        Poe2Live.TerrainData terrain,
        NumVec2 destVec,
        DateTime now,
        bool forceReplan,
        out int startIdx,
        out CorridorProjection projection)
    {
        HashSet<(int X, int Y)>? blockedSnapshot = null;

        lock (_lock)
        {
            EnsureBlockedCellsRevLocked(terrain.Revision);

            if (!forceReplan && _cachedCorridor is { Nodes.Count: >= 2 } cached
                && _areaHash == snap.AreaHash
                && _cachedTerrainRev == terrain.Revision
                && (destVec - _cachedDest).Length() <= CacheDestTolerance
                && (now - _cachedAtUtc).TotalMilliseconds < CacheMaxAgeMs)
            {
                var proj = cached.Project(terrain.Walkable, terrain.Width, terrain.Height, snap.PlayerGrid, _cachedPathIdx, maxForwardArc: 75f);
                if (proj.CrossTrackError <= CachePlayerDeviationTolerance)
                {
                    _cachedPathIdx = Math.Max(_cachedPathIdx, proj.SegmentIndex);
                    startIdx = _cachedPathIdx;
                    projection = proj;
                    return cached;
                }
            }

            if (_blockedCells.Count > 0)
            {
                blockedSnapshot = new HashSet<(int X, int Y)>(_blockedCells);
            }
        }

        var startX = Math.Clamp((int)MathF.Round(snap.PlayerGrid.X), 0, terrain.Width - 1);
        var startY = Math.Clamp((int)MathF.Round(snap.PlayerGrid.Y), 0, terrain.Height - 1);
        var goalX = Math.Clamp((int)MathF.Round(destVec.X), 0, terrain.Width - 1);
        var goalY = Math.Clamp((int)MathF.Round(destVec.Y), 0, terrain.Height - 1);

        var walkable = BuildEffectiveWalkable(terrain, blockedSnapshot, snap.Entities, startX, startY, goalX, goalY);
        var clearance = GetOrBuildWallClearance(terrain);
        var pathResult = AStarPathfinder.FindGlobalPath(
            walkable, terrain.Width, terrain.Height, startX, startY, goalX, goalY,
            dangerCost: clearance, dangerWeight: 1.5f, maxNodes: AStarMaxNodes);

        startIdx = 0;
        projection = new CorridorProjection(0, snap.PlayerGrid, float.NaN, 0f, 14f, false);
        if (pathResult is not { Path: var pr } || pr.Points.Count == 0)
        {
            lock (_lock)
            {
                _cachedCorridor = null;
                _cachedAtUtc = DateTime.MinValue;
            }
            return null;
        }

        var corridor = PathCorridor.Build(walkable, terrain.Width, terrain.Height, pr.Points, maxSegmentGrid: 20);
        projection = corridor.Project(walkable, terrain.Width, terrain.Height, snap.PlayerGrid, 0, maxForwardArc: 75f);

        lock (_lock)
        {
            _cachedCorridor = corridor;
            _cachedPathIdx = 0;
            _cachedTerrainRev = terrain.Revision;
            _cachedDest = destVec;
            _cachedAtUtc = now;
        }

        return corridor;
    }

    private static byte[] BuildEffectiveWalkable(
        Poe2Live.TerrainData terrain,
        HashSet<(int X, int Y)>? blocked,
        IReadOnlyList<Poe2Live.EntityDot>? entities,
        int startX,
        int startY,
        int goalX,
        int goalY)
    {
        var hasDynamicBarriers = false;
        if (entities is { Count: > 0 })
        {
            for (int i = 0; i < entities.Count; i++)
            {
                if (IsDynamicNavigationBarrier(entities[i]))
                {
                    hasDynamicBarriers = true;
                    break;
                }
            }
        }

        if ((blocked is null || blocked.Count == 0) && !hasDynamicBarriers)
            return terrain.Walkable;

        var copy = new byte[terrain.Walkable.Length];
        Buffer.BlockCopy(terrain.Walkable, 0, copy, 0, copy.Length);

        if (blocked is { Count: > 0 })
        {
            foreach (var (bx, by) in blocked)
            {
                if ((uint)bx >= (uint)terrain.Width || (uint)by >= (uint)terrain.Height)
                    continue;
                if ((bx == startX && by == startY) || (bx == goalX && by == goalY))
                    continue;
                copy[by * terrain.Width + bx] = 0;
            }
        }

        if (hasDynamicBarriers && entities is not null)
        {
            for (int i = 0; i < entities.Count; i++)
            {
                var e = entities[i];
                if (!IsDynamicNavigationBarrier(e))
                    continue;
                int ex = (int)MathF.Round(e.Grid.X);
                int ey = (int)MathF.Round(e.Grid.Y);
                const int r = 2;
                for (int dy = -r; dy <= r; dy++)
                {
                    for (int dx = -r; dx <= r; dx++)
                    {
                        int gx = ex + dx;
                        int gy = ey + dy;
                        if ((uint)gx >= (uint)terrain.Width || (uint)gy >= (uint)terrain.Height)
                            continue;
                        if (Math.Abs(gx - startX) <= 1 && Math.Abs(gy - startY) <= 1)
                            continue;
                        if (Math.Abs(gx - goalX) <= 1 && Math.Abs(gy - goalY) <= 1)
                            continue;
                        copy[gy * terrain.Width + gx] = 0;
                    }
                }
            }
        }

        return copy;
    }

    private static bool IsDynamicNavigationBarrier(Poe2Live.EntityDot e)
    {
        var meta = e.Metadata ?? "";
        if (meta.Contains("ForceField", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("BossForceFieldDoor", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return e.Category == Poe2Live.EntityCategory.Transition
            && e.HasTargetableComponent
            && !e.IsTargetable;
    }

    private byte[]? GetOrBuildWallClearance(Poe2Live.TerrainData terrain)
    {
        lock (_lock)
        {
            if (_wallClearanceCost is not null
                && _wallClearanceRev == terrain.Revision
                && _wallClearanceWidth == terrain.Width
                && _wallClearanceHeight == terrain.Height)
            {
                return _wallClearanceCost;
            }
        }

        var computed = AStarPathfinder.ComputeWallClearanceCost(terrain.Walkable, terrain.Width, terrain.Height);
        lock (_lock)
        {
            _wallClearanceCost = computed;
            _wallClearanceWidth = terrain.Width;
            _wallClearanceHeight = terrain.Height;
            _wallClearanceRev = terrain.Revision;
        }
        return computed;
    }

    private void EnsureZoneLocked(uint areaHash)
    {
        if (areaHash == _areaHash)
            return;

        _areaHash = areaHash;
        _cachedCorridor = null;
        _cachedPathIdx = 0;
        _wallClearanceCost = null;
        _wallClearanceRev = -1;
        _cachedTerrainRev = -1;
        _cachedAtUtc = DateTime.MinValue;
        _blockedCells.Clear();
        _blockedTerrainRev = -1;
        _recovery.Reset();
        _lastTargetEntityId = 0;
        _frontier.Reset();
    }

    private void EnsureBlockedCellsRevLocked(int terrainRev)
    {
        if (_blockedTerrainRev == terrainRev)
            return;
        _blockedCells.Clear();
        _blockedTerrainRev = terrainRev;
    }

    private static bool HasValidTerrain(Poe2Live.TerrainData? terrain)
        => terrain is { Walkable: not null, Width: > 0, Height: > 0 }
           && (long)terrain.Width * terrain.Height <= terrain.Walkable.Length;

    private readonly record struct ScreenRect(int Left, int Top, int Right, int Bottom)
    {
        public bool Contains(int x, int y) => x >= Left && x <= Right && y >= Top && y <= Bottom;
    }

    internal static (int ScreenX, int ScreenY) ComputeSafeScreenPoint(
        ScriptGameSnapshot snap,
        double targetGx,
        double targetGy,
        bool holdingMoveDrag = false,
        double skipAvoidNearGx = double.NaN,
        double skipAvoidNearGy = double.NaN,
        PathCorridor? activeCorridor = null,
        int corridorSegIdx = 0)
    {
        var w = Math.Max(800, snap.WindowWidth);
        var h = Math.Max(600, snap.WindowHeight);
        var projected = CameraProjection.GridToScreen(
            targetGx,
            targetGy,
            snap.PlayerWorld.Z,
            snap.CameraMatrix,
            snap.WindowX,
            snap.WindowY,
            snap.WindowWidth,
            snap.WindowHeight);

        int cx, cy;
        if (projected.OnScreen && projected.ClientX > 0 && projected.ClientY > 0)
        {
            cx = projected.ClientX;
            cy = projected.ClientY;

            // Live-verified on G2_town caravan gangplank (g2_wp_diag + ztest2):
            // Narrow-corridor lookahead (6-8 cells) projects only 40-60px from the player's projected position,
            // landing inside the character model's ~60px click deadzone (or shifted backward by stair Z-elevation)
            // and producing 0.0 movement. Push short movement clicks out to >=135px along the exact screen ray!
            var gridDist = Math.Sqrt(
                (targetGx - snap.PlayerGrid.X) * (targetGx - snap.PlayerGrid.X) +
                (targetGy - snap.PlayerGrid.Y) * (targetGy - snap.PlayerGrid.Y));
            if (gridDist >= 3.0)
            {
                var pSelf = CameraProjection.GridToScreen(
                    snap.PlayerGrid.X,
                    snap.PlayerGrid.Y,
                    snap.PlayerWorld.Z,
                    snap.CameraMatrix,
                    snap.WindowX,
                    snap.WindowY,
                    snap.WindowWidth,
                    snap.WindowHeight);
                var originX = pSelf.OnScreen ? pSelf.ClientX : w / 2;
                var originY = pSelf.OnScreen ? pSelf.ClientY : (int)(h * 0.46f);
                var vx = (double)(cx - originX);
                var vy = (double)(cy - originY);
                var vLen = Math.Sqrt(vx * vx + vy * vy);
                const double minMoveClickRadiusPx = 135.0;
                if (vLen >= 2.0 && vLen < minMoveClickRadiusPx)
                {
                    var scale = minMoveClickRadiusPx / vLen;
                    cx = (int)Math.Round(originX + vx * scale);
                    cy = (int)Math.Round(originY + vy * scale);
                }
            }
        }
        else
        {
            var delta = new GameVec2 { X = (float)(targetGx - snap.PlayerGrid.X), Y = (float)(targetGy - snap.PlayerGrid.Y) };
            var md = MapProjection.GridDeltaToMapDelta(delta, 1f);
            var len = MathF.Sqrt(md.X * md.X + md.Y * md.Y);
            var dirX = len > 0.001f ? md.X / len : 0f;
            var dirY = len > 0.001f ? md.Y / len : -1f;
            cx = (int)(w * 0.5f + dirX * w * 0.28f);
            cy = (int)(h * 0.46f + dirY * h * 0.25f);
        }

        var minX = (int)(w * 0.14f);
        var maxX = (int)(w * 0.86f);
        var minY = (int)(h * 0.14f);
        var maxY = (int)(h * 0.78f);
        cx = Math.Clamp(cx, minX, maxX);
        cy = Math.Clamp(cy, minY, maxY);

        (cx, cy) = AvoidInteractableScreenHitboxes(
            snap, w, h, minX, maxX, minY, maxY, cx, cy,
            holdingMoveDrag, skipAvoidNearGx, skipAvoidNearGy,
            activeCorridor, corridorSegIdx);
        return (snap.WindowX + cx, snap.WindowY + cy);
    }

    /// <summary>
    /// Checks that a deflected click point back-projects onto walkable terrain and stays inside the
    /// active <see cref="PathCorridor"/> when navigating narrow bridges/doorways/caravan gangplanks.
    /// </summary>
    private static bool IsDeflectedScreenPointInCorridor(
        ScriptGameSnapshot snap,
        int clientX,
        int clientY,
        PathCorridor? activeCorridor,
        int corridorSegIdx,
        bool isNarrow)
    {
        if (snap.Terrain is not { } t || !HasValidTerrain(t) || snap.CameraMatrix is not { Length: >= 16 })
            return true;

        var gridOpt = CameraProjection.ScreenToGridApprox(
            snap.WindowX + clientX,
            snap.WindowY + clientY,
            snap.PlayerGrid.X,
            snap.PlayerGrid.Y,
            snap.PlayerWorld.Z,
            snap.CameraMatrix,
            snap.WindowX,
            snap.WindowY,
            snap.WindowWidth,
            snap.WindowHeight);
        if (gridOpt is not { } g)
            return !isNarrow;

        var gx = (int)MathF.Round((float)g.GridX);
        var gy = (int)MathF.Round((float)g.GridY);
        if ((uint)gx >= (uint)t.Width || (uint)gy >= (uint)t.Height)
            return false;
        if (t.Walkable[gy * t.Width + gx] == 0)
            return false;

        if (activeCorridor is { Nodes.Count: >= 2 })
        {
            var slack = isNarrow ? 0.5f : 2.5f;
            return activeCorridor.IsPointInsideCorridor(t.Walkable, t.Width, t.Height, gx, gy, corridorSegIdx, slack);
        }

        return true;
    }

    /// <summary>
    /// Deflects movement/kite LMB click points off Checkpoints, Waypoints, Area Transitions, Portals,
    /// NPCs, Chests, Shrines, and floating UiRoot[8] labels while constraining every deflected landing
    /// point to remain on walkable floor inside the active <see cref="PathCorridor"/>.
    /// </summary>
    private static (int ClientX, int ClientY) AvoidInteractableScreenHitboxes(
        ScriptGameSnapshot snap,
        int w,
        int h,
        int minX,
        int maxX,
        int minY,
        int maxY,
        int cx,
        int cy,
        bool holdingMoveDrag = false,
        double skipAvoidNearGx = double.NaN,
        double skipAvoidNearGy = double.NaN,
        PathCorridor? activeCorridor = null,
        int corridorSegIdx = 0)
    {
        var forbidden = CollectInteractableScreenRects(snap, w, h, holdingMoveDrag, skipAvoidNearGx, skipAvoidNearGy);
        if (forbidden.Count == 0 || !HitsAnyRect(forbidden, cx, cy))
            return (cx, cy);

        var isNarrow = false;
        if (activeCorridor is { Nodes.Count: > 0 })
        {
            var clampedIdx = Math.Clamp(corridorSegIdx, 0, activeCorridor.Nodes.Count - 1);
            isNarrow = activeCorridor.Nodes[clampedIdx].IsNarrow
                || (clampedIdx + 1 < activeCorridor.Nodes.Count && activeCorridor.Nodes[clampedIdx + 1].IsNarrow);
        }
        if (!isNarrow && snap.Terrain is { } nt && HasValidTerrain(nt))
        {
            isNarrow = PathCorridor.IsNarrowChoke(
                nt.Walkable, nt.Width, nt.Height,
                (int)MathF.Round(snap.PlayerGrid.X),
                (int)MathF.Round(snap.PlayerGrid.Y));
        }

        // 0) Narrow-corridor centerline deflection: inside narrow bridges/doorways/gangplanks, sample clean
        //    FORWARD Medial-Axis centerline points that stay clear of interactable entities BEFORE trying off-axis pixels.
        if (isNarrow && activeCorridor is { Nodes.Count: >= 2 } && snap.CameraMatrix is { Length: >= 16 })
        {
            var lo = Math.Clamp(corridorSegIdx, 0, activeCorridor.Nodes.Count - 2);
            var hi = Math.Min(activeCorridor.Nodes.Count - 1, lo + 5);
            var desiredGridOpt = CameraProjection.ScreenToGridApprox(
                snap.WindowX + cx, snap.WindowY + cy,
                snap.PlayerGrid.X, snap.PlayerGrid.Y, snap.PlayerWorld.Z,
                snap.CameraMatrix, snap.WindowX, snap.WindowY, snap.WindowWidth, snap.WindowHeight);
            var desiredDir = desiredGridOpt is { } dg
                ? new NumVec2((float)dg.GridX, (float)dg.GridY) - snap.PlayerGrid
                : new NumVec2(activeCorridor.Nodes[lo + 1].X, activeCorridor.Nodes[lo + 1].Y) - snap.PlayerGrid;
            var hasForwardDir = desiredDir.LengthSquared() > 1f;
            if (hasForwardDir) desiredDir = NumVec2.Normalize(desiredDir);

            for (int i = lo; i < hi; i++)
            {
                var a = new NumVec2(activeCorridor.Nodes[i].X, activeCorridor.Nodes[i].Y);
                var b = new NumVec2(activeCorridor.Nodes[i + 1].X, activeCorridor.Nodes[i + 1].Y);
                ReadOnlySpan<float> fracs = [0.5f, 0.75f, 1.0f, 0.25f];
                for (int f = 0; f < fracs.Length; f++)
                {
                    var sample = a + (b - a) * fracs[f];
                    var delta = sample - snap.PlayerGrid;
                    var distSq = delta.LengthSquared();
                    if (distSq < 6.25f) // >= 2.5 cells from player
                        continue;
                    if (hasForwardDir && NumVec2.Dot(delta, desiredDir) < 0.35f * MathF.Sqrt(distSq))
                        continue;
                    var sp = CameraProjection.GridToScreen(
                        sample.X, sample.Y, snap.PlayerWorld.Z,
                        snap.CameraMatrix, snap.WindowX, snap.WindowY, snap.WindowWidth, snap.WindowHeight);
                    if (!sp.OnScreen) continue;
                    var tx = Math.Clamp(sp.ClientX, minX, maxX);
                    var ty = Math.Clamp(sp.ClientY, minY, maxY);
                    if (!HitsAnyRect(forbidden, tx, ty)
                        && IsDeflectedScreenPointInCorridor(snap, tx, ty, activeCorridor, corridorSegIdx, isNarrow))
                    {
                        return (tx, ty);
                    }
                }
            }
        }

        var originX = w * 0.5f;
        var originY = h * 0.46f;
        if (snap.CameraMatrix is { Length: >= 16 })
        {
            var playerProj = CameraProjection.GridToScreen(
                snap.PlayerGrid.X,
                snap.PlayerGrid.Y,
                snap.PlayerWorld.Z,
                snap.CameraMatrix,
                snap.WindowX,
                snap.WindowY,
                snap.WindowWidth,
                snap.WindowHeight);
            if (playerProj.OnScreen && playerProj.ClientX > 0 && playerProj.ClientY > 0)
            {
                originX = playerProj.ClientX;
                originY = playerProj.ClientY;
            }
        }

        var vx = cx - originX;
        var vy = cy - originY;
        var dist = MathF.Sqrt(vx * vx + vy * vy);
        if (dist < 24f)
        {
            vx = 0f;
            vy = -MathF.Max(80f, h * 0.14f);
            dist = MathF.Abs(vy);
        }
        var baseAngle = MathF.Atan2(vy, vx);

        // 1) Try shorter or vaulting steps along the exact same movement ray first (corridor-checked).
        ReadOnlySpan<float> sameRayScales = [0.72f, 0.52f, 0.36f, 1.22f, 1.75f, 2.4f];
        for (int i = 0; i < sameRayScales.Length; i++)
        {
            var tx = Math.Clamp((int)MathF.Round(originX + vx * sameRayScales[i]), minX, maxX);
            var ty = Math.Clamp((int)MathF.Round(originY + vy * sameRayScales[i]), minY, maxY);
            if (!HitsAnyRect(forbidden, tx, ty)
                && IsDeflectedScreenPointInCorridor(snap, tx, ty, activeCorridor, corridorSegIdx, isNarrow))
                return (tx, ty);
        }

        // 2) Try symmetric forward angular deflections — narrowed to +-12/+-22 deg inside narrow corridors
        //    so deflections never leave the bridge/catwalk/caravan gangplank.
        ReadOnlySpan<float> narrowAnglesDeg = [12f, -12f, 22f, -22f];
        ReadOnlySpan<float> openAnglesDeg = [18f, -18f, 36f, -36f, 54f, -54f];
        var angleOffsetsDeg = isNarrow ? narrowAnglesDeg : openAnglesDeg;
        ReadOnlySpan<float> radialScales = isNarrow
            ? [0.85f, 0.65f, 0.45f, 1.0f, 1.20f]
            : [1.0f, 0.72f, 0.50f, 1.25f, 1.8f, 2.5f];
        for (int rIdx = 0; rIdx < radialScales.Length; rIdx++)
        {
            var rad = MathF.Max(52f, dist * radialScales[rIdx]);
            for (int aIdx = 0; aIdx < angleOffsetsDeg.Length; aIdx++)
            {
                var ang = baseAngle + angleOffsetsDeg[aIdx] * (MathF.PI / 180f);
                var tx = Math.Clamp((int)MathF.Round(originX + MathF.Cos(ang) * rad), minX, maxX);
                var ty = Math.Clamp((int)MathF.Round(originY + MathF.Sin(ang) * rad), minY, maxY);
                if (!HitsAnyRect(forbidden, tx, ty)
                    && IsDeflectedScreenPointInCorridor(snap, tx, ty, activeCorridor, corridorSegIdx, isNarrow))
                    return (tx, ty);
            }
        }

        // 3) Last-resort fallback: shorter same-ray steps (still corridor-checked); only try wide +-72 deg
        //    in open areas when NOT inside a narrow corridor.
        ReadOnlySpan<float> fallbackShortScales = [0.28f, 0.20f];
        for (int i = 0; i < fallbackShortScales.Length; i++)
        {
            var tx = Math.Clamp((int)MathF.Round(originX + vx * fallbackShortScales[i]), minX, maxX);
            var ty = Math.Clamp((int)MathF.Round(originY + vy * fallbackShortScales[i]), minY, maxY);
            if (!HitsAnyRect(forbidden, tx, ty)
                && IsDeflectedScreenPointInCorridor(snap, tx, ty, activeCorridor, corridorSegIdx, isNarrow))
                return (tx, ty);
        }
        if (!isNarrow)
        {
            ReadOnlySpan<float> fallbackAnglesDeg = [72f, -72f];
            ReadOnlySpan<float> fallbackRadScales = [1.0f, 0.72f, 0.45f];
            for (int rIdx = 0; rIdx < fallbackRadScales.Length; rIdx++)
            {
                var rad = MathF.Max(64f, dist * fallbackRadScales[rIdx]);
                for (int aIdx = 0; aIdx < fallbackAnglesDeg.Length; aIdx++)
                {
                    var ang = baseAngle + fallbackAnglesDeg[aIdx] * (MathF.PI / 180f);
                    var tx = Math.Clamp((int)MathF.Round(originX + MathF.Cos(ang) * rad), minX, maxX);
                    var ty = Math.Clamp((int)MathF.Round(originY + MathF.Sin(ang) * rad), minY, maxY);
                    if (!HitsAnyRect(forbidden, tx, ty)
                        && IsDeflectedScreenPointInCorridor(snap, tx, ty, activeCorridor, corridorSegIdx, isNarrow: false))
                        return (tx, ty);
                }
            }
        }

        return (cx, cy);
    }

    private static List<ScreenRect> CollectInteractableScreenRects(
        ScriptGameSnapshot snap,
        int w,
        int h,
        bool holdingMoveDrag = false,
        double skipAvoidNearGx = double.NaN,
        double skipAvoidNearGy = double.NaN)
    {
        var rects = new List<ScreenRect>();
        var hScale = h / 1080f;
        var hasSkipTarget = double.IsFinite(skipAvoidNearGx) && double.IsFinite(skipAvoidNearGy);
        int skipClientX = 0, skipClientY = 0;
        var hasSkipScreen = false;
        if (hasSkipTarget && snap.CameraMatrix is { Length: >= 16 })
        {
            var sp = CameraProjection.GridToScreen(
                skipAvoidNearGx, skipAvoidNearGy, snap.PlayerWorld.Z,
                snap.CameraMatrix, snap.WindowX, snap.WindowY, snap.WindowWidth, snap.WindowHeight);
            if (sp.OnScreen)
            {
                skipClientX = sp.ClientX;
                skipClientY = sp.ClientY;
                hasSkipScreen = true;
            }
        }

        if (snap.GroundLabels is { Count: > 0 } labels)
        {
            var basePad = (int)MathF.Round(20f * hScale);
            var modalPad = (int)MathF.Round(42f * hScale);
            for (int i = 0; i < labels.Count; i++)
            {
                var lb = labels[i];
                var meta = lb.Metadata ?? "";
                var isTransitionLabel = meta.Contains("Transition", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("Portal", StringComparison.OrdinalIgnoreCase);
                if (holdingMoveDrag && !isTransitionLabel)
                    continue;
                var isHighRiskLabel = isTransitionLabel
                    || meta.Contains("Waypoint", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("Checkpoint", StringComparison.OrdinalIgnoreCase);
                var pad = isHighRiskLabel ? modalPad : basePad;
                var scale = h / Math.Max(1.0, lb.CanvasHeight > 0 ? lb.CanvasHeight : 1600.0);
                var left = (int)Math.Round(lb.X * scale) - pad;
                var top = (int)Math.Round(lb.Y * scale) - pad;
                var right = (int)Math.Round((lb.X + lb.Width) * scale) + pad;
                var bottom = (int)Math.Round((lb.Y + lb.Height) * scale) + pad;
                if (right < 0 || left > w || bottom < 0 || top > h) continue;
                if (hasSkipScreen && skipClientX >= left && skipClientX <= right && skipClientY >= top && skipClientY <= bottom)
                    continue;
                rects.Add(new ScreenRect(left, top, right, bottom));
            }
        }

        if (snap.CameraMatrix is { Length: >= 16 } && snap.Entities is { Count: > 0 } entities)
        {
            var halfW = (int)MathF.Round(54f * hScale);
            var topPad = (int)MathF.Round(96f * hScale);
            var botPad = (int)MathF.Round(34f * hScale);
            var modalHalfW = (int)MathF.Round(84f * hScale);
            var modalTopPad = (int)MathF.Round(132f * hScale);
            var modalBotPad = (int)MathF.Round(54f * hScale);
            var transHalfW = (int)MathF.Round(155f * hScale);
            var transTopPad = (int)MathF.Round(210f * hScale);
            var transBotPad = (int)MathF.Round(105f * hScale);

            for (int i = 0; i < entities.Count; i++)
            {
                var e = entities[i];
                if (!IsAccidentalInteractRisk(e)) continue;
                var isTransition = e.Category == Poe2Live.EntityCategory.Transition
                    || (e.Metadata?.Contains("AreaTransition", StringComparison.OrdinalIgnoreCase) ?? false);
                if (holdingMoveDrag && !isTransition) continue;
                if (hasSkipTarget)
                {
                    var sdx = e.Grid.X - skipAvoidNearGx;
                    var sdy = e.Grid.Y - skipAvoidNearGy;
                    if (sdx * sdx + sdy * sdy <= 100.0) continue;
                }
                if ((e.Grid - snap.PlayerGrid).LengthSquared() > 95f * 95f) continue;

                var ep = CameraProjection.GridToScreen(
                    e.Grid.X,
                    e.Grid.Y,
                    e.World.Z != 0f ? e.World.Z : snap.PlayerWorld.Z,
                    snap.CameraMatrix,
                    snap.WindowX,
                    snap.WindowY,
                    snap.WindowWidth,
                    snap.WindowHeight);
                if (!ep.OnScreen) continue;

                var isHighRiskModal = IsModalTriggerInteractable(e);
                var isMinorChestOrLoot = e.Category is Poe2Live.EntityCategory.Chest or Poe2Live.EntityCategory.Loot;
                var rw = isTransition ? transHalfW : (isHighRiskModal ? modalHalfW : (isMinorChestOrLoot ? (int)MathF.Round(24f * hScale) : halfW));
                var rt = isTransition ? transTopPad : (isHighRiskModal ? modalTopPad : (isMinorChestOrLoot ? (int)MathF.Round(36f * hScale) : topPad));
                var rb = isTransition ? transBotPad : (isHighRiskModal ? modalBotPad : (isMinorChestOrLoot ? (int)MathF.Round(12f * hScale) : botPad));

                rects.Add(new ScreenRect(
                    ep.ClientX - rw,
                    ep.ClientY - rt,
                    ep.ClientX + rw,
                    ep.ClientY + rb));
            }
        }

        return rects;
    }

    private static bool IsModalTriggerInteractable(Poe2Live.EntityDot e)
    {
        if (e.Category == Poe2Live.EntityCategory.Transition)
            return true;
        var m = e.Metadata;
        if (string.IsNullOrEmpty(m)) return false;
        return m.Contains("Checkpoint", StringComparison.OrdinalIgnoreCase)
            || m.Contains("Waypoint", StringComparison.OrdinalIgnoreCase)
            || m.Contains("Portal", StringComparison.OrdinalIgnoreCase)
            || m.Contains("Transition", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsAccidentalInteractRisk(Poe2Live.EntityDot e)
    {
        if (e.Category is Poe2Live.EntityCategory.Transition
            or Poe2Live.EntityCategory.Npc
            or Poe2Live.EntityCategory.Chest
            or Poe2Live.EntityCategory.Loot)
            return e.IsTargetable && !e.Opened;

        if (e.Category is not (Poe2Live.EntityCategory.Object or Poe2Live.EntityCategory.Other))
            return false;

        if (IsModalTriggerInteractable(e))
            return true;

        if (!e.IsTargetable)
            return false;

        var m = e.Metadata;
        if (string.IsNullOrEmpty(m)) return false;

        return m.Contains("HealingWell", StringComparison.OrdinalIgnoreCase)
            || m.Contains("Altar", StringComparison.OrdinalIgnoreCase)
            || m.Contains("Shrine", StringComparison.OrdinalIgnoreCase)
            || m.Contains("Stash", StringComparison.OrdinalIgnoreCase)
            || m.Contains("Bench", StringComparison.OrdinalIgnoreCase)
            || m.Contains("PrisonerCartDoor", StringComparison.OrdinalIgnoreCase)
            || m.Contains("CaravanDoor", StringComparison.OrdinalIgnoreCase)
            || m.Contains("WagonDoor", StringComparison.OrdinalIgnoreCase)
            || m.Contains("CartDoor", StringComparison.OrdinalIgnoreCase)
            || m.Contains("Lever", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HitsAnyRect(List<ScreenRect> rects, int x, int y)
    {
        for (int i = 0; i < rects.Count; i++)
        {
            if (rects[i].Contains(x, y)) return true;
        }
        return false;
    }

    private static void DispatchMove(
        InputArbiter arbiter,
        string moveKey,
        int screenX,
        int screenY,
        InputPriority priority,
        CancellationToken ct)
    {
        if (!SendInputNative.TryParseKey(moveKey, out var vk, out var mb))
        {
            arbiter.MouseClickWithPriority(screenX, screenY, MouseButton.Left, DefaultMoveHoldMs, priority, ct);
            return;
        }

        if (mb is { } btn)
        {
            arbiter.MouseClickWithPriority(screenX, screenY, btn, DefaultMoveHoldMs, priority, ct);
        }
        else
        {
            arbiter.Execute(priority, inp =>
            {
                inp.MouseMove(screenX, screenY);
                inp.Tap(vk, DefaultMoveHoldMs, ct);
            }, ct);
        }
    }
}
