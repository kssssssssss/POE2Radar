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
    private const float StuckMoveThreshold = 2.0f;
    private const float StepLookaheadGrid = 18f;
    private const int DefaultMoveHoldMs = 140;
    private const int AStarMaxNodes = 300_000;
    private const ushort DodgeRollVk = 0x20;

    private readonly object _lock = new();
    private readonly IClock _clock;
    private readonly Action<List<(int X, int Y)>?, string?>? _setPathHighlight;
    private readonly double _stuckThresholdMs;
    private readonly HashSet<(int X, int Y)> _blockedCells = new();
    private int _blockedTerrainRev = -1;
    private readonly KnownMapCoveragePlanner _knownMapPlanner = new();
    private readonly FrontierCommitmentController _frontier = new();

    private uint _areaHash;
    private byte[]? _wallClearanceCost;
    private int _wallClearanceWidth;
    private int _wallClearanceHeight;
    private int _wallClearanceRev = -1;
    private int _cachedTerrainRev = -1;
    private NumVec2 _cachedDest;
    private DateTime _cachedAtUtc = DateTime.MinValue;
    private List<(int X, int Y)>? _cachedPath;
    private int _cachedPathIdx;

    private bool _hasProgressSample;
    private NumVec2 _lastProgressPos;
    private DateTime _lastProgressAtUtc = DateTime.MinValue;
    private int _stuckTier;
    private uint _lastTargetEntityId;

    public NavigatorService(
        IClock? clock = null,
        Action<List<(int X, int Y)>?, string?>? setPathHighlight = null,
        double stuckThresholdMs = 2000.0)
    {
        _clock = clock ?? SystemClock.Instance;
        _setPathHighlight = setPathHighlight;
        _stuckThresholdMs = Math.Max(100.0, stuckThresholdMs);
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
            _cachedPath = null;
            _cachedPathIdx = 0;
            _cachedTerrainRev = -1;
            _cachedAtUtc = DateTime.MinValue;
            _blockedCells.Clear();
            _blockedTerrainRev = -1;
            _knownMapPlanner.Reset();
            _frontier.Reset();
            _hasProgressSample = false;
            _stuckTier = 0;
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
                _stuckTier = 0;
                _lastProgressPos = snap.PlayerGrid;
                _lastProgressAtUtc = now;
                _hasProgressSample = true;
            }
        }

        if (dist <= arriveDist)
        {
            lock (_lock)
            {
                _stuckTier = 0;
                _hasProgressSample = false;
            }

            _setPathHighlight?.Invoke(null, null);
            return new NavStepResult(NavStepStatus.Arrived, dist, destIx, destIy, 0, 0, "arrived");
        }

        if (!HasValidTerrain(snap.Terrain))
        {
            return new NavStepResult(NavStepStatus.NoTerrain, dist, destIx, destIy, 0, 0, "no_terrain");
        }

        var terrain = snap.Terrain!;
        var triggeredTier = EvaluateStuckTier(snap.PlayerGrid, now);

        if (triggeredTier > 0)
        {
            return ExecuteStuckRecovery(
                triggeredTier, snap, world, arbiter, terrain, destVec, dist, moveKey, targetEntityId, label, priority, now, ct);
        }

        var path = GetOrComputePath(snap, terrain, destVec, now, forceReplan: false, out var startIdx);
        if (path is null || path.Count == 0)
        {
            _setPathHighlight?.Invoke(null, null);
            return new NavStepResult(NavStepStatus.Unreachable, dist, destIx, destIy, 0, 0, "no_path");
        }

        var remaining = startIdx > 0 && startIdx < path.Count - 1
            ? path.GetRange(startIdx, path.Count - startIdx)
            : path;
        _setPathHighlight?.Invoke(remaining, label ?? $"Nav ({destIx},{destIy})");

        var nextPt = SelectLookaheadPoint(terrain, path, startIdx, snap.PlayerGrid);
        var (sx, sy) = ComputeSafeScreenPoint(snap, nextPt.X, nextPt.Y);
        DispatchMove(arbiter, moveKey, sx, sy, priority, ct);

        return new NavStepResult(NavStepStatus.Moving, dist, nextPt.X, nextPt.Y, sx, sy, label ?? "moving");
    }

    private int EvaluateStuckTier(NumVec2 playerGrid, DateTime now)
    {
        lock (_lock)
        {
            if (!_hasProgressSample)
            {
                _hasProgressSample = true;
                _lastProgressPos = playerGrid;
                _lastProgressAtUtc = now;
                _stuckTier = 0;
                return 0;
            }

            if ((playerGrid - _lastProgressPos).Length() >= StuckMoveThreshold)
            {
                _lastProgressPos = playerGrid;
                _lastProgressAtUtc = now;
                _stuckTier = 0;
                return 0;
            }

            if ((now - _lastProgressAtUtc).TotalMilliseconds < _stuckThresholdMs)
            {
                return 0;
            }

            _lastProgressAtUtc = now;
            _stuckTier++;
            return _stuckTier;
        }
    }

    private NavStepResult ExecuteStuckRecovery(
        int tier,
        ScriptGameSnapshot snap,
        WorldModel world,
        InputArbiter arbiter,
        Poe2Live.TerrainData terrain,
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

        switch (tier)
        {
            case 1:
            {
                var side = FindPerpendicularSidestep(terrain, snap.PlayerGrid, destVec);
                var (sx, sy) = ComputeSafeScreenPoint(snap, side.X, side.Y);
                DispatchMove(arbiter, moveKey, sx, sy, priority, ct);
                return new NavStepResult(
                    NavStepStatus.StuckRecovering, dist, side.X, side.Y, sx, sy, "stuck_tier1_sidestep");
            }
            case 2:
            {
                MarkStalledCellBlocked(terrain, snap.PlayerGrid, destVec);
                var path = GetOrComputePath(snap, terrain, destVec, now, forceReplan: true, out var startIdx);
                if (path is null || path.Count == 0)
                {
                    return new NavStepResult(
                        NavStepStatus.StuckRecovering, dist, destIx, destIy, 0, 0, "stuck_tier2_no_alt_path");
                }

                var remaining = startIdx > 0 && startIdx < path.Count - 1
                    ? path.GetRange(startIdx, path.Count - startIdx)
                    : path;
                _setPathHighlight?.Invoke(remaining, label ?? $"Replan ({destIx},{destIy})");

                var nextPt = SelectLookaheadPoint(terrain, path, startIdx, snap.PlayerGrid);
                var (sx, sy) = ComputeSafeScreenPoint(snap, nextPt.X, nextPt.Y);
                DispatchMove(arbiter, moveKey, sx, sy, priority, ct);
                return new NavStepResult(
                    NavStepStatus.StuckRecovering, dist, nextPt.X, nextPt.Y, sx, sy, "stuck_tier2_replan");
            }
            case 3:
            {
                lock (_lock)
                {
                    _cachedPath = null;
                    _cachedAtUtc = DateTime.MinValue;
                }

                var (sx, sy) = ComputeSafeScreenPoint(snap, destVec.X, destVec.Y);
                var isTownArea = !string.IsNullOrEmpty(snap.AreaCode)
                    && snap.AreaCode.Contains("town", StringComparison.OrdinalIgnoreCase);
                if (isTownArea)
                {
                    DispatchMove(arbiter, moveKey, sx, sy, priority, ct);
                    return new NavStepResult(
                        NavStepStatus.StuckRecovering, dist, destIx, destIy, sx, sy, "stuck_tier3_town_walk");
                }
                var liveMouse = arbiter.Capabilities.OccupiesPhysicalMouse;
                var hybrid = arbiter.Capabilities.Mode == InputExecutionMode.HybridBackgroundKeys;
                arbiter.Execute(priority, inp =>
                {
                    inp.MouseMove(sx, sy);
                    if (liveMouse)
                    {
                        if (ct.CanBeCanceled) ct.WaitHandle.WaitOne(24);
                        else Thread.Sleep(24);
                        ct.ThrowIfCancellationRequested();
                        inp.MouseMove(sx, sy);
                        if (ct.CanBeCanceled) ct.WaitHandle.WaitOne(6);
                        else Thread.Sleep(6);
                        ct.ThrowIfCancellationRequested();
                    }
                    if (liveMouse && hybrid)
                        SendInputNative.Tap(DodgeRollVk, 45, ct);
                    else
                        inp.Tap(DodgeRollVk, 40, ct);
                }, ct);

                return new NavStepResult(
                    NavStepStatus.StuckRecovering, dist, destIx, destIy, sx, sy, "stuck_tier3_dodge_roll");
            }
            default:
            {
                lock (_lock)
                {
                    _cachedPath = null;
                    _cachedAtUtc = DateTime.MinValue;
                    _stuckTier = 0;
                    _hasProgressSample = false;
                }

                _setPathHighlight?.Invoke(null, null);

                if (targetEntityId != 0)
                {
                    world.Blacklist(targetEntityId, TimeSpan.FromSeconds(30), "nav_stuck");
                    return new NavStepResult(
                        NavStepStatus.Unreachable, dist, destIx, destIy, 0, 0, "stuck_tier4_blacklisted");
                }

                return new NavStepResult(
                    NavStepStatus.Unreachable, dist, destIx, destIy, 0, 0, "stuck_tier4_unreachable");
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
        var (px, py) = AStarPathfinder.NearestWalkable(terrain.Walkable, terrain.Width, terrain.Height, rawPx, rawPy, minValue: 2, maxRadius: 8);

        lock (_lock)
        {
            EnsureBlockedCellsRevLocked(terrain.Revision);
            _blockedCells.Add((px, py));
            _blockedCells.Add((blockX, blockY));
            _cachedPath = null;
            _cachedAtUtc = DateTime.MinValue;
        }
    }

    private List<(int X, int Y)>? GetOrComputePath(
        ScriptGameSnapshot snap,
        Poe2Live.TerrainData terrain,
        NumVec2 destVec,
        DateTime now,
        bool forceReplan,
        out int startIdx)
    {
        HashSet<(int X, int Y)>? blockedSnapshot = null;

        lock (_lock)
        {
            EnsureBlockedCellsRevLocked(terrain.Revision);

            if (!forceReplan && _cachedPath is { Count: > 0 } cached
                && _areaHash == snap.AreaHash
                && _cachedTerrainRev == terrain.Revision
                && (destVec - _cachedDest).Length() <= CacheDestTolerance
                && (now - _cachedAtUtc).TotalMilliseconds < CacheMaxAgeMs)
            {
                // Monotonic Pure Pursuit progress search with strict arc-length cap (<= 75 cells) + walkable LOS
                // so U-turns / cliff walls never snap _cachedPathIdx across a wall onto a far-future segment.
                var rawPx = Math.Clamp((int)MathF.Round(snap.PlayerGrid.X), 0, terrain.Width - 1);
                var rawPy = Math.Clamp((int)MathF.Round(snap.PlayerGrid.Y), 0, terrain.Height - 1);
                var (px, py) = AStarPathfinder.NearestWalkable(terrain.Walkable, terrain.Width, terrain.Height, rawPx, rawPy, minValue: 2, maxRadius: 8);
                var searchStart = Math.Clamp(_cachedPathIdx, 0, cached.Count - 1);
                var nearestIdx = searchStart;
                var nearestDist = float.MaxValue;
                var scannedArc = 0f;
                for (var i = searchStart; i < cached.Count; i++)
                {
                    var pt = cached[i];
                    if (i > searchStart)
                    {
                        var prev = cached[i - 1];
                        scannedArc += MathF.Sqrt((pt.X - prev.X) * (pt.X - prev.X) + (pt.Y - prev.Y) * (pt.Y - prev.Y));
                        if (scannedArc > 75f)
                            break;
                    }
                    var d = (new NumVec2(pt.X, pt.Y) - snap.PlayerGrid).Length();
                    if (d > CachePlayerDeviationTolerance)
                        continue;
                    if (!AStarPathfinder.HasLineOfSight(terrain.Walkable, terrain.Width, terrain.Height, px, py, pt.X, pt.Y))
                        continue;
                    if (d < nearestDist)
                    {
                        nearestDist = d;
                        nearestIdx = i;
                    }
                }

                if (nearestDist <= CachePlayerDeviationTolerance)
                {
                    _cachedPathIdx = Math.Max(_cachedPathIdx, nearestIdx);
                    startIdx = _cachedPathIdx;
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
        if (pathResult is not { Path: var pr } || pr.Points.Count == 0)
        {
            lock (_lock)
            {
                _cachedPath = null;
                _cachedAtUtc = DateTime.MinValue;
            }
            return null;
        }

        var simplified = AStarPathfinder.SimplifyLos(walkable, terrain.Width, terrain.Height, pr.Points, maxSegmentGrid: 20, clearanceRadius: 1);
        if (simplified.Count == 0)
        {
            simplified = pr.Points;
        }

        lock (_lock)
        {
            _cachedPath = simplified;
            _cachedPathIdx = 0;
            _cachedTerrainRev = terrain.Revision;
            _cachedDest = destVec;
            _cachedAtUtc = now;
        }

        return simplified;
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

    private static (int X, int Y) SelectLookaheadPoint(
        Poe2Live.TerrainData terrain,
        List<(int X, int Y)> path,
        int startIdx,
        NumVec2 playerGrid)
    {
        var rawPx = Math.Clamp((int)MathF.Round(playerGrid.X), 0, terrain.Width - 1);
        var rawPy = Math.Clamp((int)MathF.Round(playerGrid.Y), 0, terrain.Height - 1);
        var (px, py) = AStarPathfinder.NearestWalkable(terrain.Walkable, terrain.Width, terrain.Height, rawPx, rawPy, minValue: 2, maxRadius: 8);
        var start = Math.Clamp(startIdx, 0, path.Count - 1);
        var bestVisible = path[Math.Min(start + 1, path.Count - 1)];
        var foundClear = false;
        var foundLos = false;

        for (var i = start + 1; i < path.Count; i++)
        {
            var pt = path[i];
            var d = (new NumVec2(pt.X, pt.Y) - playerGrid).Length();
            if (d < 2.0f && i < path.Count - 1)
                continue;
            if (d > StepLookaheadGrid && (foundClear || foundLos))
                break;

            if (AStarPathfinder.HasClearLineOfSight(terrain.Walkable, terrain.Width, terrain.Height, px, py, pt.X, pt.Y, clearanceRadius: 1))
            {
                bestVisible = pt;
                if (d >= 2.0f)
                    foundClear = true;
                if (d >= StepLookaheadGrid)
                    break;
            }
            else if (!foundClear && AStarPathfinder.HasLineOfSight(terrain.Walkable, terrain.Width, terrain.Height, px, py, pt.X, pt.Y))
            {
                bestVisible = pt;
                if (d >= 2.0f)
                    foundLos = true;
                if (d >= StepLookaheadGrid * 0.65f)
                    break;
            }
            else if (foundClear || foundLos)
            {
                // Path bends around a wall corner — stop at the last visible apex first
                break;
            }
        }

        return bestVisible;
    }

    private static (int X, int Y) FindPerpendicularSidestep(Poe2Live.TerrainData terrain, NumVec2 playerGrid, NumVec2 destVec)
    {
        var dir = destVec - playerGrid;
        var len = dir.Length();
        var forward = len > 0.01f ? dir / len : NumVec2.UnitX;

        ReadOnlySpan<NumVec2> candidates =
        [
            new NumVec2(-forward.Y, forward.X),
            new NumVec2(forward.Y, -forward.X),
            -forward,
        ];

        ReadOnlySpan<float> distances = [14f, 10f, 6f];

        foreach (var d in distances)
        {
            foreach (var cand in candidates)
            {
                var cx = (int)MathF.Round(playerGrid.X + cand.X * d);
                var cy = (int)MathF.Round(playerGrid.Y + cand.Y * d);
                if ((uint)cx < (uint)terrain.Width && (uint)cy < (uint)terrain.Height
                    && terrain.Walkable[cy * terrain.Width + cx] != 0)
                {
                    return (cx, cy);
                }
            }
        }

        var fallbackX = Math.Clamp((int)MathF.Round(playerGrid.X - forward.Y * 10f), 0, terrain.Width - 1);
        var fallbackY = Math.Clamp((int)MathF.Round(playerGrid.Y + forward.X * 10f), 0, terrain.Height - 1);
        return (fallbackX, fallbackY);
    }

    private void EnsureZoneLocked(uint areaHash)
    {
        if (areaHash == _areaHash)
            return;

        _areaHash = areaHash;
        _cachedPath = null;
        _cachedPathIdx = 0;
        _wallClearanceCost = null;
        _wallClearanceRev = -1;
        _cachedTerrainRev = -1;
        _cachedAtUtc = DateTime.MinValue;
        _blockedCells.Clear();
        _blockedTerrainRev = -1;
        _hasProgressSample = false;
        _stuckTier = 0;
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
        double skipAvoidNearGy = double.NaN)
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
            holdingMoveDrag, skipAvoidNearGx, skipAvoidNearGy);
        return (snap.WindowX + cx, snap.WindowY + cy);
    }

    /// <summary>
    /// Deflects movement/kite LMB click points off Checkpoints, Waypoints, Area Transitions, Portals,
    /// NPCs, Chests, Shrines, and floating UiRoot[8] labels so combat movement never misclicks them.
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
        double skipAvoidNearGy = double.NaN)
    {
        var forbidden = CollectInteractableScreenRects(snap, w, h, holdingMoveDrag, skipAvoidNearGx, skipAvoidNearGy);
        if (forbidden.Count == 0 || !HitsAnyRect(forbidden, cx, cy))
            return (cx, cy);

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

        // 1) Try shorter or vaulting steps along the exact same movement ray first (keeps intended direction
        //    and vaults past an adjacent Checkpoint/Waypoint whose modal hitbox blankets the ray).
        ReadOnlySpan<float> sameRayScales = [0.72f, 0.52f, 0.36f, 1.22f, 1.75f, 2.4f];
        for (int i = 0; i < sameRayScales.Length; i++)
        {
            var tx = Math.Clamp((int)MathF.Round(originX + vx * sameRayScales[i]), minX, maxX);
            var ty = Math.Clamp((int)MathF.Round(originY + vy * sameRayScales[i]), minY, maxY);
            if (!HitsAnyRect(forbidden, tx, ty))
                return (tx, ty);
        }

        // 2) Try symmetric forward angular deflections only (never steer >=75 deg sideways/backwards
        //    on dense town decks like G2_town, which causes ping-pong oscillation).
        ReadOnlySpan<float> angleOffsetsDeg = [18f, -18f, 36f, -36f, 54f, -54f];
        ReadOnlySpan<float> radialScales = [1.0f, 0.72f, 0.50f, 1.25f, 1.8f, 2.5f];
        for (int rIdx = 0; rIdx < radialScales.Length; rIdx++)
        {
            var rad = MathF.Max(64f, dist * radialScales[rIdx]);
            for (int aIdx = 0; aIdx < angleOffsetsDeg.Length; aIdx++)
            {
                var ang = baseAngle + angleOffsetsDeg[aIdx] * (MathF.PI / 180f);
                var tx = Math.Clamp((int)MathF.Round(originX + MathF.Cos(ang) * rad), minX, maxX);
                var ty = Math.Clamp((int)MathF.Round(originY + MathF.Sin(ang) * rad), minY, maxY);
                if (!HitsAnyRect(forbidden, tx, ty))
                    return (tx, ty);
            }
        }

        // 3) Last-resort fallback: if every forward ray hit a crowded NPC/object deck, try shorter
        //    same-ray steps or +-72 deg deflections so we never click dead-center onto an NPC hitbox.
        ReadOnlySpan<float> fallbackShortScales = [0.28f, 0.20f];
        for (int i = 0; i < fallbackShortScales.Length; i++)
        {
            var tx = Math.Clamp((int)MathF.Round(originX + vx * fallbackShortScales[i]), minX, maxX);
            var ty = Math.Clamp((int)MathF.Round(originY + vy * fallbackShortScales[i]), minY, maxY);
            if (!HitsAnyRect(forbidden, tx, ty))
                return (tx, ty);
        }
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
                if (!HitsAnyRect(forbidden, tx, ty))
                    return (tx, ty);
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
