using NumVec2 = System.Numerics.Vector2;
using POE2Radar.Core.Game;
using POE2Radar.Core.Pathfinding;
using POE2Radar.Overlay.Input;

#pragma warning disable IDE1006 // camelCase method names are intentional for JavaScript API ergonomics

namespace POE2Radar.Overlay.Scripting;

public sealed class NavApi
{
    private const float CacheDestTolerance = 6f;
    private const float CachePlayerDeviationTolerance = 15f;
    private const double CacheMaxAgeMs = 1500.0;

    private readonly ScriptHostContext _ctx;
    private readonly GameApi _game;
    private readonly PlayerApi _player;
    private readonly WorldApi _world;
    private readonly InputApi _input;
    private readonly UiApi _ui;
    private readonly Func<IDictionary<string, object?>?, object> _clearNearby;
    private readonly Func<object> _dodgeHazard;

    private uint _cachedAreaHash;
    private byte[]? _wallClearanceCost;
    private int _wallClearanceW;
    private int _wallClearanceH;
    private NumVec2 _cachedDest;
    private DateTime _cachedAtUtc = DateTime.MinValue;
    private List<(int X, int Y)>? _cachedPoints;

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
        var res = AStarPathfinder.FindPath(
            t.Walkable, t.Width, t.Height,
            (int)s.PlayerGrid.X, (int)s.PlayerGrid.Y,
            (int)destX, (int)destY,
            dangerCost: clearance, dangerWeight: 1.5f, maxNodes: maxNodes);

        if (res is not { } pr)
            return new { found = false, distance = 0.0, points = Array.Empty<object>() };

        var simple = SimplifyPath(t, pr.Points);
        return new
        {
            found = true,
            distance = Math.Round(pr.GridDistance, 1),
            points = simple.Select(p => new { x = p.X, y = p.Y }).ToArray(),
        };
    }

    public void setHighlight(double destX, double destY, string? label = null)
    {
        var s = _ctx.Snap();
        if (s.Terrain is not { } t) { _ctx.Runtime.SetScriptPathHighlight(null, label); return; }
        var clearance = GetOrBuildWallClearance(s.AreaHash, t);
        var res = AStarPathfinder.FindPath(t.Walkable, t.Width, t.Height,
            (int)s.PlayerGrid.X, (int)s.PlayerGrid.Y, (int)destX, (int)destY,
            dangerCost: clearance, dangerWeight: 1.5f, maxNodes: 400_000);
        _ctx.Runtime.SetScriptPathHighlight(
            res is { } pr ? SimplifyPath(t, pr.Points) : null,
            label);
    }

    public void clearHighlight() => _ctx.Runtime.SetScriptPathHighlight(null, null);

    public object stepToward(double destX, double destY, IDictionary<string, object?>? opts = null)
    {
        var s = _ctx.Snap();
        var moveKey = ScriptHostContext.OptString(opts, "moveKey", "LMB");
        var stepGrid = ScriptHostContext.OptDouble(opts, "stepGrid", 18);
        var arriveDist = ScriptHostContext.OptDouble(opts, "arriveDist", 10);
        var holdMs = ScriptHostContext.OptInt(opts, "holdMs", 160);
        var label = ScriptHostContext.OptString(opts, "label", $"Script ({destX:F0},{destY:F0})");

        var destVec = new NumVec2((float)destX, (float)destY);
        var dist = (destVec - s.PlayerGrid).Length();
        if (dist <= arriveDist)
            return new { moved = false, arrived = true, dist = Math.Round(dist, 1), nextX = destX, nextY = destY, screenX = 0, screenY = 0 };

        double nextX = destX, nextY = destY;
        if (s.Terrain is { } t)
        {
            var points = GetOrComputePath(s, t, destVec, out var startIdx);
            if (points != null && points.Count > 1)
            {
                var remaining = startIdx > 0 && startIdx < points.Count - 1
                    ? points.GetRange(startIdx, points.Count - startIdx)
                    : points;
                _ctx.Runtime.SetScriptPathHighlight(SimplifyPath(t, remaining), label);

                var chosen = SelectCornerSafeWaypoint(t, points, startIdx, s.PlayerGrid, (float)stepGrid);
                nextX = chosen.X;
                nextY = chosen.Y;
            }
        }

        var (clickSx, clickSy) = ComputeSafeMoveScreenPoint(s, nextX, nextY);
        if (_ctx.EnsureForegroundOrDryRun($"stepToward ({nextX:F0},{nextY:F0}) -> screen({clickSx},{clickSy}) key={moveKey}"))
        {
            if (SendInputNative.TryParseKey(moveKey, out var vk, out var mb))
            {
                if (mb is { } btn)
                {
                    _ctx.EffectiveInput.MouseClick(clickSx, clickSy, btn, holdMs, _ctx.CancellationToken);
                }
                else
                {
                    _ctx.EffectiveInput.MouseMove(clickSx, clickSy);
                    _ctx.EffectiveInput.Tap(vk, holdMs, _ctx.CancellationToken);
                }
            }
        }
        return new { moved = true, arrived = false, dist = Math.Round(dist, 1), nextX, nextY, screenX = clickSx, screenY = clickSy };
    }

    public object moveTo(double destX, double destY, IDictionary<string, object?>? opts = null)
    {
        var arriveDist = ScriptHostContext.OptDouble(opts, "arriveDist", 12);
        var timeoutMs = ScriptHostContext.OptInt(opts, "timeoutMs", 45000);
        var combatRadius = ScriptHostContext.OptDouble(opts, "combatRadius", 0);
        var stuckMs = ScriptHostContext.OptInt(opts, "stuckTimeoutMs", 2200);
        var stepDelayMs = ScriptHostContext.OptInt(opts, "stepDelayMs", 120);
        var dodgeHazards = ScriptHostContext.OptBool(opts, "dodgeHazards", true);
        var autoResurrect = ScriptHostContext.OptBool(opts, "autoResurrect", true);

        var startAreaHash = _ctx.Snap().AreaHash;
        var deadline = _ctx.Clock.UtcNow.AddMilliseconds(timeoutMs);
        var lastProgressAt = _ctx.Clock.UtcNow;
        var lastPos = _ctx.Snap().PlayerGrid;
        int steps = 0;
        int stuckRecoveries = 0;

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

            if (dodgeHazards && _world.inHazard())
            {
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

            if (combatRadius > 0)
            {
                var nearby = _world.findMonsters(combatRadius);
                if (nearby.Length > 0)
                    _clearNearby(opts);
            }

            if ((s.PlayerGrid - lastPos).Length() >= 2.5f)
            {
                lastPos = s.PlayerGrid;
                lastProgressAt = _ctx.Clock.UtcNow;
                stuckRecoveries = 0;
            }
            else if (!_ctx.DryRun && (_ctx.Clock.UtcNow - lastProgressAt).TotalMilliseconds >= stuckMs)
            {
                stuckRecoveries++;
                _ctx.Log($"[NAV] 检测到墙角卡位 (#{stuckRecoveries})，寻找开阔方向偏航脱困");
                PerformCornerUnstuck(s, destX, destY, stuckRecoveries);
                InvalidateCache();
                lastProgressAt = _ctx.Clock.UtcNow;
            }

            stepToward(destX, destY, opts);
            steps++;

            if (_ctx.DryRun && steps >= 3)
                return new { arrived = false, reason = "dry_run_preview", dist = Math.Round(dist, 1), steps };

            _ctx.Sleep(stepDelayMs);
        }

        return new { arrived = false, reason = "timeout", dist = _player.distanceTo(destX, destY), steps };
    }

    public object moveToEntity(object patternOrFilter, IDictionary<string, object?>? opts = null)
    {
        var arriveDist = ScriptHostContext.OptDouble(opts, "arriveDist", 16);
        var timeoutMs = ScriptHostContext.OptInt(opts, "timeoutMs", 45000);
        var combatRadius = ScriptHostContext.OptDouble(opts, "combatRadius", 0);
        var stepDelayMs = ScriptHostContext.OptInt(opts, "stepDelayMs", 120);
        var deadline = _ctx.Clock.UtcNow.AddMilliseconds(timeoutMs);
        var startHash = _ctx.Snap().AreaHash;
        int steps = 0;

        while (_ctx.Clock.UtcNow <= deadline)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            var s = _ctx.Snap();
            if (!s.InGame || s.AreaHash != startHash)
                return new { arrived = false, reason = "zone_changed", entity = (ScriptEntity?)null };

            var target = _world.findNearest(patternOrFilter);
            if (target == null)
                return new { arrived = false, reason = "not_found", entity = (ScriptEntity?)null };

            if (target.dist <= arriveDist)
            {
                clearHighlight();
                return new { arrived = true, reason = "arrived", entity = target };
            }

            if (combatRadius > 0 && _world.findMonsters(combatRadius).Length > 0)
                _clearNearby(opts);

            stepToward(target.x, target.y, opts);
            steps++;
            if (_ctx.DryRun && steps >= 2)
                return new { arrived = false, reason = "dry_run_preview", entity = target };

            _ctx.Sleep(stepDelayMs);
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

    public ScriptGridPoint? findUnexploredPoint(double minDist = 25, double maxDist = 280)
    {
        var s = _ctx.Snap();
        if (s.Terrain is not { } t) return null;

        var frontier = FrontierExplorer.FindBestFrontier(
            t.Walkable, t.Width, t.Height,
            (int)s.PlayerGrid.X, (int)s.PlayerGrid.Y,
            s.IsCellExplored,
            minDist: (int)Math.Round(minDist),
            maxDist: (int)Math.Round(maxDist));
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
        var minDist = ScriptHostContext.OptDouble(opts, "minDist", 25);
        var maxDist = ScriptHostContext.OptDouble(opts, "maxDist", 280);
        var target = findUnexploredPoint(minDist, maxDist);
        if (target == null)
            return new { moved = false, arrived = false, reason = "fully_explored", target = (object?)null };

        var res = stepToward(target.x, target.y, opts);
        return new { moved = true, target, step = res, reason = "exploring" };
    }

    public object interact(object patternOrFilter, IDictionary<string, object?>? opts = null)
    {
        var expectZoneChange = ScriptHostContext.OptBool(opts, "expectZoneChange", false);
        var retries = ScriptHostContext.OptInt(opts, "retries", 3);
        var arriveDist = ScriptHostContext.OptDouble(opts, "arriveDist", 18);

        var moveOpts = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["arriveDist"] = arriveDist,
            ["timeoutMs"] = ScriptHostContext.OptInt(opts, "timeoutMs", 45000),
            ["combatRadius"] = ScriptHostContext.OptDouble(opts, "combatRadius", 0),
            ["moveKey"] = ScriptHostContext.OptString(opts, "moveKey", "LMB"),
        };

        moveToEntity(patternOrFilter, moveOpts);
        var entity = _world.findNearest(patternOrFilter);
        if (entity == null)
            return new { ok = false, reason = "not_found", zoneChanged = false, entity = (ScriptEntity?)null };

        var beforeHash = _ctx.Snap().AreaHash;
        for (int i = 0; i < retries; i++)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            entity = _world.findNearest(patternOrFilter);
            if (entity == null) break;

            var sp = _world.entityToScreen(entity);
            if (!sp.onScreen)
            {
                stepToward(entity.x, entity.y, moveOpts);
                _ctx.Sleep(150);
                continue;
            }

            _input.click(sp.screenX, sp.screenY, "LMB", 50);
            if (_ctx.DryRun)
                return new { ok = true, reason = "dry_run_clicked", zoneChanged = false, entity };

            if (expectZoneChange)
            {
                if (_game.waitForZoneChange(beforeHash, 3500))
                    return new { ok = true, reason = "zone_changed", zoneChanged = true, entity };
            }
            else
            {
                _ctx.Sleep(350);
                return new { ok = true, reason = "clicked", zoneChanged = _ctx.Snap().AreaHash != beforeHash, entity };
            }
        }

        return new { ok = false, reason = "interact_failed", zoneChanged = _ctx.Snap().AreaHash != beforeHash, entity };
    }

    private List<(int X, int Y)>? GetOrComputePath(
        ScriptGameSnapshot s,
        Poe2Live.TerrainData t,
        NumVec2 destVec,
        out int startIdx)
    {
        var now = _ctx.Clock.UtcNow;
        var cacheValid = _cachedPoints is { Count: > 1 }
            && _cachedAreaHash == s.AreaHash
            && (destVec - _cachedDest).Length() <= CacheDestTolerance
            && (now - _cachedAtUtc).TotalMilliseconds < CacheMaxAgeMs;

        if (cacheValid && _cachedPoints != null)
        {
            var nearestIdx = 0;
            var nearestDist = float.MaxValue;
            for (int i = 0; i < _cachedPoints.Count; i++)
            {
                var pt = _cachedPoints[i];
                var d = (new NumVec2(pt.X, pt.Y) - s.PlayerGrid).Length();
                if (d < nearestDist)
                {
                    nearestDist = d;
                    nearestIdx = i;
                }
            }

            if (nearestDist <= CachePlayerDeviationTolerance)
            {
                startIdx = nearestIdx;
                return _cachedPoints;
            }
        }

        var clearance = GetOrBuildWallClearance(s.AreaHash, t);
        var path = AStarPathfinder.FindPath(
            t.Walkable, t.Width, t.Height,
            (int)s.PlayerGrid.X, (int)s.PlayerGrid.Y,
            (int)destVec.X, (int)destVec.Y,
            dangerCost: clearance, dangerWeight: 1.5f, maxNodes: 400_000);

        startIdx = 0;
        if (path is { } pr && pr.Points.Count > 1)
        {
            _cachedPoints = pr.Points;
            _cachedAreaHash = s.AreaHash;
            _cachedDest = destVec;
            _cachedAtUtc = now;
            return pr.Points;
        }

        InvalidateCache();
        return null;
    }

    private static List<(int X, int Y)> SimplifyPath(Poe2Live.TerrainData t, List<(int X, int Y)> points)
        => points.Count <= 2
            ? points
            : AStarPathfinder.SimplifyLos(t.Walkable, t.Width, t.Height, points, maxSegmentGrid: 24);

    private byte[]? GetOrBuildWallClearance(uint areaHash, Poe2Live.TerrainData t)
    {
        if (_wallClearanceCost is not null
            && _cachedAreaHash == areaHash
            && _wallClearanceW == t.Width
            && _wallClearanceH == t.Height)
            return _wallClearanceCost;

        _wallClearanceCost = AStarPathfinder.ComputeWallClearanceCost(t.Walkable, t.Width, t.Height);
        _wallClearanceW = t.Width;
        _wallClearanceH = t.Height;
        return _wallClearanceCost;
    }

    private static (int X, int Y) SelectCornerSafeWaypoint(
        Poe2Live.TerrainData t,
        List<(int X, int Y)> points,
        int startIdx,
        NumVec2 playerGrid,
        float stepGrid)
    {
        var px = Math.Clamp((int)MathF.Round(playerGrid.X), 0, t.Width - 1);
        var py = Math.Clamp((int)MathF.Round(playerGrid.Y), 0, t.Height - 1);
        var start = Math.Clamp(startIdx, 0, points.Count - 1);
        var chosen = points[Math.Min(start + 1, points.Count - 1)];
        var foundClear = false;
        var foundLos = false;

        for (int i = start + 1; i < points.Count; i++)
        {
            var pt = points[i];
            var d = (new NumVec2(pt.X, pt.Y) - playerGrid).Length();
            if (d < 2.0f && i < points.Count - 1) continue;
            if (d > stepGrid && (foundClear || foundLos)) break;

            if (AStarPathfinder.HasClearLineOfSight(t.Walkable, t.Width, t.Height, px, py, pt.X, pt.Y, clearanceRadius: 1))
            {
                chosen = pt;
                if (d >= 2.0f) foundClear = true;
                if (d >= stepGrid) break;
            }
            else if (!foundClear && AStarPathfinder.HasLineOfSight(t.Walkable, t.Width, t.Height, px, py, pt.X, pt.Y))
            {
                chosen = pt;
                if (d >= 2.0f) foundLos = true;
                if (d >= stepGrid * 0.65f) break;
            }
            else if (foundClear || foundLos)
            {
                break;
            }
        }
        return chosen;
    }

    private void PerformCornerUnstuck(ScriptGameSnapshot s, double destX, double destY, int attempt)
    {
        double escapeX = s.PlayerGrid.X;
        double escapeY = s.PlayerGrid.Y;
        var foundOpen = false;

        if (s.Terrain is { } t)
        {
            var clearance = GetOrBuildWallClearance(s.AreaHash, t);
            var blockedDir = new NumVec2((float)(destX - s.PlayerGrid.X), (float)(destY - s.PlayerGrid.Y));
            var blen = blockedDir.Length();
            blockedDir = blen > 0.01f ? blockedDir / blen : NumVec2.UnitX;

            var bestScore = float.NegativeInfinity;
            var px = Math.Clamp((int)MathF.Round(s.PlayerGrid.X), 0, t.Width - 1);
            var py = Math.Clamp((int)MathF.Round(s.PlayerGrid.Y), 0, t.Height - 1);
            var sideSign = (attempt % 2 == 1) ? 1f : -1f;

            for (int k = 0; k < 12; k++)
            {
                var angle = k * (MathF.PI * 2f / 12f);
                var dir = new NumVec2(MathF.Cos(angle), MathF.Sin(angle));
                foreach (var dist in new[] { 14f, 9f })
                {
                    var cx = (int)MathF.Round(s.PlayerGrid.X + dir.X * dist);
                    var cy = (int)MathF.Round(s.PlayerGrid.Y + dir.Y * dist);
                    if ((uint)cx >= (uint)t.Width || (uint)cy >= (uint)t.Height) continue;
                    var idx = cy * t.Width + cx;
                    if (t.Walkable[idx] == 0) continue;
                    if (!AStarPathfinder.HasLineOfSight(t.Walkable, t.Width, t.Height, px, py, cx, cy)) continue;

                    var wallPenalty = clearance is not null && idx < clearance.Length ? clearance[idx] : 0;
                    // Prefer open cells (low wall penalty) and perpendicular/away from blocked direction
                    var dotBlocked = NumVec2.Dot(dir, blockedDir);
                    var cross = blockedDir.X * dir.Y - blockedDir.Y * dir.X;
                    var score = (12f - wallPenalty) * 3f + (1f - MathF.Abs(dotBlocked)) * 6f + cross * sideSign * 2f - MathF.Max(0f, dotBlocked) * 8f;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        escapeX = cx;
                        escapeY = cy;
                        foundOpen = true;
                    }
                }
            }
        }

        if (foundOpen)
        {
            var (sx, sy) = ComputeSafeMoveScreenPoint(s, escapeX, escapeY);
            if (_ctx.EnsureForegroundOrDryRun($"cornerUnstuck -> ({escapeX:F0},{escapeY:F0})"))
            {
                _ctx.EffectiveInput.MouseMove(sx, sy);
                if (attempt >= 2)
                    _ctx.EffectiveInput.Tap(0x20, 40, _ctx.CancellationToken); // Space roll toward open cell
                else
                    _ctx.EffectiveInput.MouseClick(sx, sy, MouseButton.Left, 180, _ctx.CancellationToken);
            }
        }
        else
        {
            _input.tap("Space", 40);
        }
    }

    private void InvalidateCache()
    {
        _cachedPoints = null;
        _cachedAtUtc = DateTime.MinValue;
    }

    private (int screenX, int screenY) ComputeSafeMoveScreenPoint(ScriptGameSnapshot s, double targetGx, double targetGy)
    {
        var w = Math.Max(800, s.WindowWidth);
        var h = Math.Max(600, s.WindowHeight);
        var sp = _world.gridToScreen(targetGx, targetGy);
        int cx, cy;
        if (sp.onScreen && sp.x > 0 && sp.y > 0)
        {
            cx = sp.x;
            cy = sp.y;
        }
        else
        {
            // Fallback: isometric screen direction from player toward target grid cell
            var delta = new Vector2 { X = (float)(targetGx - s.PlayerGrid.X), Y = (float)(targetGy - s.PlayerGrid.Y) };
            var md = MapProjection.GridDeltaToMapDelta(delta, 1f);
            var len = MathF.Sqrt(md.X * md.X + md.Y * md.Y);
            var dirX = len > 0.001f ? md.X / len : 0f;
            var dirY = len > 0.001f ? md.Y / len : -1f;
            cx = (int)(w * 0.5f + dirX * w * 0.28f);
            cy = (int)(h * 0.46f + dirY * h * 0.25f);
        }

        // Clamp inside safe playable box so we never click bottom skill/flask HUD or top bar
        cx = Math.Clamp(cx, (int)(w * 0.14f), (int)(w * 0.86f));
        cy = Math.Clamp(cy, (int)(h * 0.14f), (int)(h * 0.78f));
        return (s.WindowX + cx, s.WindowY + cy);
    }
}
