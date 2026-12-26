using Vector2 = System.Numerics.Vector2;
using POE2Radar.Core.Game;

namespace POE2Radar.Core.Pathfinding;

public enum CoverageWaypointKind
{
    RareTilePoi = 0,
    LandmarkPoi = 1,
    AoiCoverage = 2,
}

public readonly record struct CoverageWaypoint(
    int X,
    int Y,
    float Distance,
    CoverageWaypointKind Kind,
    string Label,
    int CoveredCells);

/// <summary>
/// Known-Map Global Coverage &amp; Watchman Route planner built directly over PoE2's full memory-read
/// <see cref="Poe2Live.TerrainData"/> (walkable grid + native wall-clearance nibbles) and static
/// <see cref="Poe2Live.TilePathEntry"/> (<c>.tdt</c>) layout.
///
/// <para>Instead of pretending a 100%-known static map is an unknown SLAM space (chasing 36-cell local
/// frontiers and backtracking), this planner computes a one-shot global route per zone:</para>
/// <list type="number">
/// <item>4x (or 2x on tiny zones) coarse medial-axis grid preserving native clearance nibbles.</item>
/// <item>BFS connected-component filter from player spawn (drops unreachable map islands).</item>
/// <item>Semantic Tile Prior: rare singleton/low-frequency <c>.tdt</c> tiles (<c>TileCount &lt;= 4</c>)
///       that often correspond to unmapped exits, Boss rooms, shrines, and quest alcoves.</item>
/// <item>AOI-Radius Greedy Set Cover (~88 cells, matching PoE2's ~100–130 cell server AOI streaming bubble)
///       so 6–15 waypoints cover an entire zone.</item>
/// <item>Nearest-Neighbor + 2-opt TSP ordering for a monotonic, zero-backtracking tour with dynamic
///       obstacle blacklisting.</item>
/// </list>
/// </summary>
public sealed class KnownMapCoveragePlanner
{
    public const float DefaultAoiDiscoveryRadius = 88f;
    private const double DefaultBlacklistTtlSec = 45.0;
    private const int MaxCoverageWaypoints = 48;

    private sealed class ZoneCoverageCache(
        int width,
        int height,
        int coarseScale,
        bool[] sweptCoarse,
        List<(int X, int Y)> visitedAnchors,
        List<(int X, int Y, float RadiusSq, DateTime ExpiresUtc)> blockedHistory)
    {
        public int Width { get; } = width;
        public int Height { get; } = height;
        public int CoarseScale { get; } = coarseScale;
        public bool[] SweptCoarse { get; } = sweptCoarse;
        public List<(int X, int Y)> VisitedAnchors { get; } = visitedAnchors;
        public List<(int X, int Y, float RadiusSq, DateTime ExpiresUtc)> BlockedHistory { get; } = blockedHistory;
        public long LastTouchedSeq { get; set; }
    }

    private const int MaxCachedZoneCoverages = 4;

    private readonly object _lock = new();
    private readonly Dictionary<uint, ZoneCoverageCache> _zoneCache = new();
    private long _zoneCacheSeq;

    private uint _areaHash;
    private int _terrainW;
    private int _terrainH;
    private int _terrainRev = -1;
    private float _aoiRadius = DefaultAoiDiscoveryRadius;
    private int _coarseScale = 4;
    private int _cw;
    private int _ch;
    private bool[]? _reachableCoarse;
    private bool[]? _persistentSweptCoarse;
    private readonly List<(int X, int Y)> _visitedAnchors = new();
    private readonly List<(int X, int Y, float RadiusSq, DateTime ExpiresUtc)> _blockedHistory = new();
    private int _reachableCount;
    private List<TourNode> _tour = new();
    private int _activeIndex = -1;
    private float _bestDistToActive = float.MaxValue;
    private DateTime _lastProgressUtc = DateTime.MinValue;
    private bool _built;

    private sealed class TourNode
    {
        public int X;
        public int Y;
        public int CoarseIdx;
        public CoverageWaypointKind Kind;
        public string Label = "";
        public int CoveredCells;
        public bool Visited;
        public DateTime BlockedUntilUtc;
    }

    public int TotalWaypoints
    {
        get { lock (_lock) return _tour.Count; }
    }

    public int RemainingWaypoints
    {
        get
        {
            lock (_lock)
            {
                var c = 0;
                for (int i = 0; i < _tour.Count; i++)
                    if (!_tour[i].Visited) c++;
                return c;
            }
        }
    }

    public float EffectiveAoiRadius
    {
        get { lock (_lock) return _aoiRadius; }
    }

    public void Reset()
    {
        lock (_lock)
        {
            _built = false;
            _areaHash = 0;
            _terrainW = 0;
            _terrainH = 0;
            _terrainRev = -1;
            _zoneCache.Clear();
            _zoneCacheSeq = 0;
            _reachableCoarse = null;
            _persistentSweptCoarse = null;
            _visitedAnchors.Clear();
            _blockedHistory.Clear();
            _reachableCount = 0;
            _tour.Clear();
            _activeIndex = -1;
            _bestDistToActive = float.MaxValue;
            _lastProgressUtc = DateTime.MinValue;
        }
    }

    public IReadOnlyList<CoverageWaypoint> SnapshotRemainingWaypoints(float playerX, float playerY)
    {
        lock (_lock)
        {
            var p = new Vector2(playerX, playerY);
            var list = new List<CoverageWaypoint>(_tour.Count);
            for (int i = 0; i < _tour.Count; i++)
            {
                var n = _tour[i];
                if (n.Visited) continue;
                list.Add(new CoverageWaypoint(
                    n.X, n.Y,
                    Vector2.Distance(p, new Vector2(n.X, n.Y)),
                    n.Kind, n.Label, n.CoveredCells));
            }
            return list;
        }
    }

    /// <summary>
    /// Marks waypoints near (<paramref name="x"/>, <paramref name="y"/>) temporarily blocked (e.g. closed Boss gate
    /// or <c>TutorialBlocker</c>) and immediately advances to the next unblocked waypoint in the tour.
    /// </summary>
    public void MarkBlockedNear(int x, int y, DateTime nowUtc, float radius = 26f, double ttlSec = DefaultBlacklistTtlSec)
    {
        lock (_lock)
        {
            var rSq = radius * radius;
            var exp = nowUtc.AddSeconds(Math.Max(5.0, ttlSec));
            PruneBlockedHistoryLocked(nowUtc);
            _blockedHistory.Add((x, y, rSq, exp));
            for (int i = 0; i < _tour.Count; i++)
            {
                var n = _tour[i];
                var dx = n.X - x;
                var dy = n.Y - y;
                if (dx * dx + dy * dy <= rSq)
                {
                    n.BlockedUntilUtc = exp;
                    if (i == _activeIndex)
                        ClearActiveLocked();
                }
            }
        }
    }

    /// <summary>
    /// Selects or maintains the active global Watchman Route waypoint on the already-known memory map.
    /// Returns <c>null</c> once the entire reachable map has been swept by the player's AOI bubble.
    /// </summary>
    public CoverageWaypoint? SelectNextWaypoint(
        uint areaHash,
        Poe2Live.TerrainData terrain,
        float playerX,
        float playerY,
        DateTime nowUtc,
        IReadOnlyList<Poe2Live.TilePathEntry>? tilePaths = null,
        IReadOnlyList<Poe2Live.Landmark>? landmarks = null,
        Func<int, int, bool>? isBlocked = null,
        float arriveDist = 16f,
        float? aoiRadiusOverride = null,
        double stallTimeoutMs = 4500.0,
        Func<int, int, bool>? isExplored = null)
    {
        if (terrain is null || terrain.Walkable is null || terrain.Width <= 0 || terrain.Height <= 0)
            return null;

        lock (_lock)
        {
            if (!_built
                || (areaHash != 0 && areaHash != _areaHash)
                || _terrainW != terrain.Width
                || _terrainH != terrain.Height
                || _terrainRev != terrain.Revision)
            {
                BuildPlanLocked(areaHash, terrain, playerX, playerY, nowUtc, tilePaths, landmarks, aoiRadiusOverride, isExplored);
            }

            if (_tour.Count == 0)
                return null;

            var playerPos = new Vector2(playerX, playerY);
            // Record player's live swept footprint into persistent per-zone coarse memory so frequent PoE2
            // dynamic TerrainData.Revision bumps never erase explored map progress.
            StampPlayerSweepPersistentLocked(terrain, playerX, playerY, arriveDist);

            // Passively tick off any waypoint whose AOI zone we already walked through (e.g. during combat/questing)
            var passiveSweepRadius = MathF.Max(arriveDist + 6f, _aoiRadius * 0.58f);
            var passiveSweepSq = passiveSweepRadius * passiveSweepRadius;
            var arriveSq = arriveDist * arriveDist;

            for (int i = 0; i < _tour.Count; i++)
            {
                var n = _tour[i];
                if (n.Visited) continue;
                var dx = n.X - playerPos.X;
                var dy = n.Y - playerPos.Y;
                var dSq = dx * dx + dy * dy;
                if (dSq <= arriveSq)
                {
                    MarkNodeVisitedLocked(i, stampDisk: true);
                }
                else if (isExplored is not null && isExplored(n.X, n.Y))
                {
                    // ExplorationTracker only marks cells inside the 36-cell LOS visibility disc,
                    // meaning PoE2's 100-130 cell server AOI already streamed this area.
                    MarkNodeVisitedLocked(i, stampDisk: dSq <= passiveSweepSq);
                }
                else if (dSq <= passiveSweepSq && n.Kind == CoverageWaypointKind.AoiCoverage)
                {
                    // For generic AOI coverage points, passing well within the AOI bubble with clear LOS marks it swept.
                    if (AStarPathfinder.HasLineOfSight(
                        terrain.Walkable, terrain.Width, terrain.Height,
                        Math.Clamp((int)MathF.Round(playerPos.X), 0, terrain.Width - 1),
                        Math.Clamp((int)MathF.Round(playerPos.Y), 0, terrain.Height - 1),
                        n.X, n.Y))
                    {
                        MarkNodeVisitedLocked(i, stampDisk: true);
                    }
                }
            }

            // Maintain currently committed active waypoint unless visited, blocked, or stalled
            if (_activeIndex >= 0 && _activeIndex < _tour.Count)
            {
                var active = _tour[_activeIndex];
                var blocked = active.BlockedUntilUtc > nowUtc || (isBlocked is not null && isBlocked(active.X, active.Y));
                if (active.Visited || blocked)
                {
                    ClearActiveLocked();
                }
                else
                {
                    var dist = Vector2.Distance(playerPos, new Vector2(active.X, active.Y));
                    if (dist <= _bestDistToActive - 2.5f)
                    {
                        _bestDistToActive = dist;
                        _lastProgressUtc = nowUtc;
                    }
                    else if (_lastProgressUtc != DateTime.MinValue
                        && (nowUtc - _lastProgressUtc).TotalMilliseconds >= stallTimeoutMs)
                    {
                        var exp = nowUtc.AddSeconds(DefaultBlacklistTtlSec);
                        active.BlockedUntilUtc = exp;
                        PruneBlockedHistoryLocked(nowUtc);
                        _blockedHistory.Add((active.X, active.Y, 26f * 26f, exp));
                        ClearActiveLocked();
                    }
                    else
                    {
                        return new CoverageWaypoint(active.X, active.Y, dist, active.Kind, active.Label, active.CoveredCells);
                    }
                }
            }

            // Pick next unvisited, unblocked waypoint in monotonic TSP tour order
            var chosenIdx = -1;
            for (int i = 0; i < _tour.Count; i++)
            {
                var n = _tour[i];
                if (n.Visited) continue;
                if (n.BlockedUntilUtc > nowUtc) continue;
                if (isBlocked is not null && isBlocked(n.X, n.Y)) continue;
                chosenIdx = i;
                break;
            }

            if (chosenIdx < 0)
                return null;

            _activeIndex = chosenIdx;
            var chosen = _tour[chosenIdx];
            var chosenDist = Vector2.Distance(playerPos, new Vector2(chosen.X, chosen.Y));
            _bestDistToActive = chosenDist;
            _lastProgressUtc = nowUtc;
            return new CoverageWaypoint(chosen.X, chosen.Y, chosenDist, chosen.Kind, chosen.Label, chosen.CoveredCells);
        }
    }

    /// <summary>
    /// Extracts rare/singleton static <c>.tdt</c> tiles (excluding boring walls/fills/roads) from
    /// <see cref="Poe2Live.TilePathEntry"/> as high-value semantic POI priors.
    /// </summary>
    public static List<(string Label, string Path, Vector2 Center, int TileCount)> ExtractRareTilePois(
        IReadOnlyList<Poe2Live.TilePathEntry>? tilePaths,
        int maxTileCount = 4)
    {
        var result = new List<(string, string, Vector2, int)>();
        if (tilePaths is null || tilePaths.Count == 0)
            return result;

        for (int i = 0; i < tilePaths.Count; i++)
        {
            var tp = tilePaths[i];
            if (tp.TileCount <= 0 || tp.TileCount > maxTileCount) continue;
            if (string.IsNullOrWhiteSpace(tp.Path)) continue;
            if (Poe2Live.IsBoringTilePath(tp.Path)) continue;

            var slash = tp.Path.LastIndexOf('/');
            var name = slash >= 0 ? tp.Path[(slash + 1)..] : tp.Path;
            if (name.EndsWith(".tdt", StringComparison.OrdinalIgnoreCase))
                name = name[..^4];
            if (string.IsNullOrWhiteSpace(name)) continue;

            result.Add((name, tp.Path, tp.Center, tp.TileCount));
        }

        result.Sort((a, b) => a.Item4.CompareTo(b.Item4));
        return result;
    }

    private void ClearActiveLocked()
    {
        _activeIndex = -1;
        _bestDistToActive = float.MaxValue;
        _lastProgressUtc = DateTime.MinValue;
    }

    private void PruneBlockedHistoryLocked(DateTime nowUtc)
    {
        for (int i = _blockedHistory.Count - 1; i >= 0; i--)
        {
            if (_blockedHistory[i].ExpiresUtc <= nowUtc)
                _blockedHistory.RemoveAt(i);
        }
    }

    private void RecordVisitedAnchorLocked(int x, int y)
    {
        const float dedupSq = 12f * 12f;
        for (int i = 0; i < _visitedAnchors.Count; i++)
        {
            var dx = _visitedAnchors[i].X - x;
            var dy = _visitedAnchors[i].Y - y;
            if (dx * dx + dy * dy <= dedupSq)
                return;
        }
        _visitedAnchors.Add((x, y));
    }

    private void MarkNodeVisitedLocked(int index, bool stampDisk)
    {
        var n = _tour[index];
        n.Visited = true;
        if (index == _activeIndex)
            ClearActiveLocked();

        RecordVisitedAnchorLocked(n.X, n.Y);
        if (_persistentSweptCoarse is { } swept && _reachableCoarse is { } reachable && _cw > 0 && _ch > 0)
        {
            if ((uint)n.CoarseIdx < (uint)swept.Length)
                swept[n.CoarseIdx] = true;
            if (stampDisk)
            {
                var r = Math.Max(3, (int)MathF.Round((_aoiRadius * 0.72f) / Math.Max(1, _coarseScale)));
                StampCoarseDisk(n.CoarseIdx % _cw, n.CoarseIdx / _cw, r, r * r, _cw, _ch, reachable, swept);
            }
        }
    }

    private void StampPlayerSweepPersistentLocked(Poe2Live.TerrainData terrain, float playerX, float playerY, float arriveDist)
    {
        if (_persistentSweptCoarse is not { } swept || _reachableCoarse is not { } reachable || _cw <= 0 || _ch <= 0)
            return;

        var scale = Math.Max(1, _coarseScale);
        var px = Math.Clamp((int)MathF.Round(playerX), 0, terrain.Width - 1);
        var py = Math.Clamp((int)MathF.Round(playerY), 0, terrain.Height - 1);
        var pcx = Math.Clamp(px / scale, 0, _cw - 1);
        var pcy = Math.Clamp(py / scale, 0, _ch - 1);

        var immediateR = Math.Max(2, (int)MathF.Round(MathF.Max(arriveDist + 6f, _aoiRadius * 0.45f) / scale));
        StampCoarseDisk(pcx, pcy, immediateR, immediateR * immediateR, _cw, _ch, reachable, swept);

        var losR = Math.Max(immediateR + 1, (int)MathF.Round((_aoiRadius * 0.68f) / scale));
        var losRSq = losR * losR;
        var y0 = Math.Max(0, pcy - losR);
        var y1 = Math.Min(_ch - 1, pcy + losR);
        var x0 = Math.Max(0, pcx - losR);
        var x1 = Math.Min(_cw - 1, pcx + losR);
        for (int cy = y0; cy <= y1; cy++)
        {
            var dy = cy - pcy;
            var dySq = dy * dy;
            var row = cy * _cw;
            for (int cx = x0; cx <= x1; cx++)
            {
                var dx = cx - pcx;
                if (dx * dx + dySq > losRSq) continue;
                var ci = row + cx;
                if (!reachable[ci] || swept[ci]) continue;
                var gx = Math.Clamp(cx * scale + scale / 2, 0, terrain.Width - 1);
                var gy = Math.Clamp(cy * scale + scale / 2, 0, terrain.Height - 1);
                if (AStarPathfinder.HasLineOfSight(terrain.Walkable, terrain.Width, terrain.Height, px, py, gx, gy))
                    swept[ci] = true;
            }
        }
    }

    private void BuildPlanLocked(
        uint areaHash,
        Poe2Live.TerrainData terrain,
        float playerX,
        float playerY,
        DateTime nowUtc,
        IReadOnlyList<Poe2Live.TilePathEntry>? tilePaths,
        IReadOnlyList<Poe2Live.Landmark>? landmarks,
        float? aoiRadiusOverride,
        Func<int, int, bool>? isExplored)
    {
        var w = terrain.Width;
        var h = terrain.Height;
        var walk = terrain.Walkable;
        var scale = Math.Max(w, h) >= 240 ? 4 : 2;
        var cw = (w + scale - 1) / scale;
        var ch = (h + scale - 1) / scale;
        var cTotal = cw * ch;

        // Preserve swept coverage, visited semantic anchors, active commitment, and unexpired blocks
        // across dynamic same-zone TerrainData.Revision bumps (only reset on zone/dimension change).
        var isSameZoneRebuild = _built
            && areaHash != 0
            && areaHash == _areaHash
            && _terrainW == w
            && _terrainH == h
            && _coarseScale == scale
            && _persistentSweptCoarse is not null
            && _persistentSweptCoarse.Length == cTotal;

        (int X, int Y)? prevActiveTarget = isSameZoneRebuild && _activeIndex >= 0 && _activeIndex < _tour.Count && !_tour[_activeIndex].Visited
            ? (_tour[_activeIndex].X, _tour[_activeIndex].Y)
            : null;

        if (!isSameZoneRebuild)
        {
            // Persist outgoing zone's swept progress so Town Portal round-trips (Field -> Town -> Field)
            // never lose already-explored territory and resume right where the player left off!
            if (_built && _areaHash != 0 && _areaHash != areaHash && _persistentSweptCoarse is not null)
            {
                _zoneCache[_areaHash] = new ZoneCoverageCache(
                    _terrainW,
                    _terrainH,
                    _coarseScale,
                    _persistentSweptCoarse,
                    new List<(int X, int Y)>(_visitedAnchors),
                    new List<(int X, int Y, float RadiusSq, DateTime ExpiresUtc)>(_blockedHistory))
                {
                    LastTouchedSeq = ++_zoneCacheSeq,
                };
                while (_zoneCache.Count > MaxCachedZoneCoverages)
                {
                    uint oldestHash = 0;
                    var oldestSeq = long.MaxValue;
                    foreach (var kv in _zoneCache)
                    {
                        if (kv.Key != _areaHash && kv.Value.LastTouchedSeq < oldestSeq)
                        {
                            oldestSeq = kv.Value.LastTouchedSeq;
                            oldestHash = kv.Key;
                        }
                    }
                    if (oldestHash != 0) _zoneCache.Remove(oldestHash);
                    else break;
                }
            }

            if (areaHash != 0
                && _zoneCache.TryGetValue(areaHash, out var cachedZone)
                && cachedZone.Width == w
                && cachedZone.Height == h
                && cachedZone.CoarseScale == scale
                && cachedZone.SweptCoarse.Length == cTotal)
            {
                cachedZone.LastTouchedSeq = ++_zoneCacheSeq;
                _persistentSweptCoarse = cachedZone.SweptCoarse;
                _visitedAnchors.Clear();
                _visitedAnchors.AddRange(cachedZone.VisitedAnchors);
                _blockedHistory.Clear();
                _blockedHistory.AddRange(cachedZone.BlockedHistory);
                PruneBlockedHistoryLocked(nowUtc);
            }
            else
            {
                _persistentSweptCoarse = new bool[cTotal];
                _visitedAnchors.Clear();
                _blockedHistory.Clear();
            }
        }
        else
        {
            PruneBlockedHistoryLocked(nowUtc);
        }

        _areaHash = areaHash;
        _terrainW = w;
        _terrainH = h;
        _terrainRev = terrain.Revision;
        _tour.Clear();
        ClearActiveLocked();
        _built = true;

        // Scale AOI discovery radius safely on tiny synthetic arenas while keeping ~88 cells on live PoE2 maps (400..2000+)
        var minDim = Math.Min(w, h);
        var defaultRadius = minDim < 180
            ? Math.Clamp(minDim * 0.34f, 24f, 56f)
            : DefaultAoiDiscoveryRadius;
        _aoiRadius = Math.Clamp(aoiRadiusOverride ?? defaultRadius, 20f, 130f);

        _coarseScale = scale;
        _cw = cw;
        _ch = ch;

        var cClearance = new byte[cTotal];
        var bestX = new int[cTotal];
        var bestY = new int[cTotal];

        for (int cy = 0; cy < ch; cy++)
        {
            var y0 = cy * scale;
            var y1 = Math.Min(h, y0 + scale);
            var cRow = cy * cw;
            for (int cx = 0; cx < cw; cx++)
            {
                var x0 = cx * scale;
                var x1 = Math.Min(w, x0 + scale);
                byte maxVal = 0;
                int bx = x0, by = y0;
                for (int y = y0; y < y1; y++)
                {
                    var row = y * w;
                    for (int x = x0; x < x1; x++)
                    {
                        var v = walk[row + x];
                        if (v > maxVal)
                        {
                            maxVal = v;
                            bx = x;
                            by = y;
                        }
                    }
                }
                var ci = cRow + cx;
                cClearance[ci] = maxVal;
                bestX[ci] = bx;
                bestY[ci] = by;
            }
        }

        // 1) Connected-component flood fill from player's current walkable coarse cell
        var rawPx = Math.Clamp((int)MathF.Round(playerX), 0, w - 1);
        var rawPy = Math.Clamp((int)MathF.Round(playerY), 0, h - 1);
        var (spx, spy) = walk[rawPy * w + rawPx] != 0
            ? (rawPx, rawPy)
            : AStarPathfinder.NearestWalkable(walk, w, h, rawPx, rawPy, minValue: 1, maxRadius: 24);
        var startCx = Math.Clamp(spx / scale, 0, cw - 1);
        var startCy = Math.Clamp(spy / scale, 0, ch - 1);
        var startCi = startCy * cw + startCx;
        if (cClearance[startCi] == 0)
            return;

        var reachable = new bool[cTotal];
        var bfsQueue = new int[cTotal];
        int qHead = 0, qTail = 0;
        reachable[startCi] = true;
        bfsQueue[qTail++] = startCi;

        ReadOnlySpan<int> dxs = [1, -1, 0, 0, 1, -1, 1, -1];
        ReadOnlySpan<int> dys = [0, 0, 1, -1, 1, 1, -1, -1];
        while (qHead < qTail)
        {
            var cur = bfsQueue[qHead++];
            var cx = cur % cw;
            var cy = cur / cw;
            for (int d = 0; d < 8; d++)
            {
                var nx = cx + dxs[d];
                var ny = cy + dys[d];
                if ((uint)nx >= (uint)cw || (uint)ny >= (uint)ch) continue;
                var ni = ny * cw + nx;
                if (reachable[ni] || cClearance[ni] == 0) continue;
                reachable[ni] = true;
                bfsQueue[qTail++] = ni;
            }
        }

        _reachableCoarse = reachable;
        _reachableCount = qTail;
        if (_reachableCount == 0)
            return;

        // 2) Prepare coverage state on reachable coarse cells:
        //    - carry forward per-zone persistent swept coverage across dynamic TerrainData.Revision rebuilds,
        //    - seed from live ExplorationTracker visibility disc (isExplored),
        //    - mark player's immediate AOI bubble already covered.
        var covered = new bool[cTotal];
        var persistentSwept = _persistentSweptCoarse!;
        var coveredCount = 0;
        for (int ci = 0; ci < cTotal; ci++)
        {
            if (!reachable[ci]) continue;
            if (persistentSwept[ci] || (isExplored is not null && isExplored(bestX[ci], bestY[ci])))
            {
                covered[ci] = true;
                persistentSwept[ci] = true;
                coveredCount++;
            }
        }

        var coarseRadius = Math.Max(4, (int)MathF.Round(_aoiRadius / scale));
        var coarseRadiusSq = coarseRadius * coarseRadius;
        coveredCount += StampCoarseDisk(startCx, startCy, coarseRadius, coarseRadiusSq, cw, ch, reachable, covered);
        var localPersistentR = Math.Max(2, (int)MathF.Round((_aoiRadius * 0.45f) / scale));
        StampCoarseDisk(startCx, startCy, localPersistentR, localPersistentR * localPersistentR, cw, ch, reachable, persistentSwept);

        var nodes = new List<TourNode>(32);

        // 3) Seed Semantic Tile Priors: rare singleton .tdt tiles + landmarks on the reachable component
        var dedupDistSq = MathF.Pow(_aoiRadius * 0.55f, 2f);
        var visitedAnchorSkipSq = MathF.Pow(MathF.Max(28f, _aoiRadius * 0.50f), 2f);
        void TryAddSemanticSeed(float gx, float gy, CoverageWaypointKind kind, string label)
        {
            if (nodes.Count >= 14) return;
            var snapped = FindNearestReachableCoarse(
                Math.Clamp((int)MathF.Round(gx), 0, w - 1),
                Math.Clamp((int)MathF.Round(gy), 0, h - 1),
                scale, cw, ch, reachable, maxCoarseRadius: 10);
            if (snapped < 0) return;

            var tx = bestX[snapped];
            var ty = bestY[snapped];
            // Skip seeds already right on top of spawn or already swept/explored in this zone
            var dSpawnSq = (tx - playerX) * (tx - playerX) + (ty - playerY) * (ty - playerY);
            if (dSpawnSq < 28f * 28f) return;
            if (persistentSwept[snapped]) return;
            if (isExplored is not null && isExplored(tx, ty)) return;
            for (int i = 0; i < _visitedAnchors.Count; i++)
            {
                var adx = _visitedAnchors[i].X - tx;
                var ady = _visitedAnchors[i].Y - ty;
                if (adx * adx + ady * ady <= visitedAnchorSkipSq) return;
            }

            for (int i = 0; i < nodes.Count; i++)
            {
                var dx = nodes[i].X - tx;
                var dy = nodes[i].Y - ty;
                if (dx * dx + dy * dy < dedupDistSq) return;
            }

            var gain = StampCoarseDisk(snapped % cw, snapped / cw, coarseRadius, coarseRadiusSq, cw, ch, reachable, covered);
            coveredCount += gain;
            nodes.Add(new TourNode
            {
                X = tx,
                Y = ty,
                CoarseIdx = snapped,
                Kind = kind,
                Label = label,
                CoveredCells = Math.Max(1, gain),
            });
        }

        if (landmarks is { Count: > 0 })
        {
            for (int i = 0; i < landmarks.Count; i++)
                TryAddSemanticSeed(landmarks[i].Center.X, landmarks[i].Center.Y, CoverageWaypointKind.LandmarkPoi, landmarks[i].Name);
        }

        var rarePois = ExtractRareTilePois(tilePaths, maxTileCount: 4);
        for (int i = 0; i < rarePois.Count; i++)
            TryAddSemanticSeed(rarePois[i].Center.X, rarePois[i].Center.Y, CoverageWaypointKind.RareTilePoi, $"tile:{rarePois[i].Label}");

        // 4) AOI-Radius Greedy Set Cover over remaining uncovered reachable space (preferring medial-axis centers)
        var sampleStride = Math.Max(2, coarseRadius / 3);
        var candidatePool = new List<int>(512);
        for (int cy = 0; cy < ch; cy += sampleStride)
        {
            for (int cx = 0; cx < cw; cx += sampleStride)
            {
                // Pick the highest-clearance reachable cell inside each coarse sample block (medial axis bias)
                var bestCi = -1;
                byte bestVal = 0;
                var yEnd = Math.Min(ch, cy + sampleStride);
                var xEnd = Math.Min(cw, cx + sampleStride);
                for (int yy = cy; yy < yEnd; yy++)
                {
                    var rBase = yy * cw;
                    for (int xx = cx; xx < xEnd; xx++)
                    {
                        var ci = rBase + xx;
                        if (!reachable[ci]) continue;
                        var v = cClearance[ci];
                        if (bestCi < 0 || v > bestVal)
                        {
                            bestVal = v;
                            bestCi = ci;
                        }
                    }
                }
                if (bestCi >= 0)
                    candidatePool.Add(bestCi);
            }
        }

        var targetCovered = (int)(_reachableCount * 0.96f);
        var minUsefulGain = Math.Max(4, coarseRadius);
        while (coveredCount < targetCovered && nodes.Count < MaxCoverageWaypoints && candidatePool.Count > 0)
        {
            int bestCi = -1;
            int bestGain = 0;
            float bestWeighted = -1f;

            for (int i = 0; i < candidatePool.Count; i++)
            {
                var ci = candidatePool[i];
                var cx = ci % cw;
                var cy = ci / cw;
                var gain = CountUncoveredInDisk(cx, cy, coarseRadius, coarseRadiusSq, cw, ch, reachable, covered);
                if (gain <= 0) continue;

                // Medial-axis clearance bonus (native PoE2 nibble 1..5) so waypoints stay centered in corridors
                var weighted = gain * (1f + cClearance[ci] * 0.04f);
                if (weighted > bestWeighted)
                {
                    bestWeighted = weighted;
                    bestGain = gain;
                    bestCi = ci;
                }
            }

            if (bestCi < 0 || bestGain < minUsefulGain)
                break;

            var bcx = bestCi % cw;
            var bcy = bestCi / cw;
            var stamped = StampCoarseDisk(bcx, bcy, coarseRadius, coarseRadiusSq, cw, ch, reachable, covered);
            coveredCount += stamped;
            nodes.Add(new TourNode
            {
                X = bestX[bestCi],
                Y = bestY[bestCi],
                CoarseIdx = bestCi,
                Kind = CoverageWaypointKind.AoiCoverage,
                Label = $"AOI#{nodes.Count + 1}",
                CoveredCells = stamped,
            });
        }

        if (nodes.Count == 0)
            return;

        // 5) Nearest-Neighbor + 2-opt TSP ordering anchored at player's current position
        //    (using true coarse-grid BFS shortest-path distances when tractable so walls are respected!)
        _tour = OrderTourWithTsp(nodes, startCi, cw, ch, reachable);

        // Restore unexpired dynamic blocks across same-zone terrain revision rebuilds
        if (_blockedHistory.Count > 0)
        {
            for (int i = 0; i < _tour.Count; i++)
            {
                var n = _tour[i];
                for (int b = 0; b < _blockedHistory.Count; b++)
                {
                    var blk = _blockedHistory[b];
                    if (blk.ExpiresUtc <= nowUtc) continue;
                    var dx = n.X - blk.X;
                    var dy = n.Y - blk.Y;
                    if (dx * dx + dy * dy <= blk.RadiusSq && blk.ExpiresUtc > n.BlockedUntilUtc)
                        n.BlockedUntilUtc = blk.ExpiresUtc;
                }
            }
        }

        // Maintain active waypoint commitment across minor dynamic terrain revision bumps when still unvisited/unblocked
        if (prevActiveTarget is { } prevAct)
        {
            const float keepDistSq = 24f * 24f;
            var bestIdx = -1;
            var bestDistSq = keepDistSq;
            for (int i = 0; i < _tour.Count; i++)
            {
                var n = _tour[i];
                if (n.Visited || n.BlockedUntilUtc > nowUtc) continue;
                var dx = n.X - prevAct.X;
                var dy = n.Y - prevAct.Y;
                var dSq = dx * dx + dy * dy;
                if (dSq <= bestDistSq)
                {
                    bestDistSq = dSq;
                    bestIdx = i;
                }
            }
            if (bestIdx >= 0)
            {
                _activeIndex = bestIdx;
                _bestDistToActive = Vector2.Distance(new Vector2(playerX, playerY), new Vector2(_tour[bestIdx].X, _tour[bestIdx].Y));
                _lastProgressUtc = nowUtc;
            }
        }
    }

    private static List<TourNode> OrderTourWithTsp(
        List<TourNode> nodes,
        int startCi,
        int cw,
        int ch,
        bool[] reachable)
    {
        var n = nodes.Count;
        if (n <= 1) return nodes;

        // Index 0 = player start, indices 1..n = tour nodes
        var m = n + 1;
        var dist = new float[m, m];
        var indices = new int[m];
        indices[0] = startCi;
        for (int i = 0; i < n; i++)
            indices[i + 1] = nodes[i].CoarseIdx;

        // Compute pairwise distances via fast coarse BFS (for <= 24 nodes on reasonable coarse grids)
        // or Euclidean fallback if grid is huge.
        var useBfs = m <= 26 && (long)cw * ch <= 160_000;
        if (useBfs)
        {
            var bfsDist = new int[cw * ch];
            var queue = new int[cw * ch];
            ReadOnlySpan<int> dxs = [1, -1, 0, 0];
            ReadOnlySpan<int> dys = [0, 0, 1, -1];

            for (int i = 0; i < m; i++)
            {
                Array.Fill(bfsDist, -1);
                var src = indices[i];
                bfsDist[src] = 0;
                int qh = 0, qt = 0;
                queue[qt++] = src;
                while (qh < qt)
                {
                    var cur = queue[qh++];
                    var cd = bfsDist[cur] + 1;
                    var cx = cur % cw;
                    var cy = cur / cw;
                    for (int d = 0; d < 4; d++)
                    {
                        var nx = cx + dxs[d];
                        var ny = cy + dys[d];
                        if ((uint)nx >= (uint)cw || (uint)ny >= (uint)ch) continue;
                        var ni = ny * cw + nx;
                        if (!reachable[ni] || bfsDist[ni] >= 0) continue;
                        bfsDist[ni] = cd;
                        queue[qt++] = ni;
                    }
                }

                for (int j = 0; j < m; j++)
                {
                    var d = bfsDist[indices[j]];
                    dist[i, j] = d >= 0 ? d : 1_000_000f;
                }
            }
        }
        else
        {
            for (int i = 0; i < m; i++)
            {
                var x1 = indices[i] % cw;
                var y1 = indices[i] / cw;
                for (int j = 0; j < m; j++)
                {
                    var x2 = indices[j] % cw;
                    var y2 = indices[j] / cw;
                    dist[i, j] = MathF.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));
                }
            }
        }

        // Open-path Nearest-Neighbor from index 0 (player spawn), with mild semantic-POI preference
        var used = new bool[m];
        used[0] = true;
        var order = new int[n];
        var curIdx = 0;
        for (int step = 0; step < n; step++)
        {
            var bestNext = -1;
            var bestCost = float.MaxValue;
            for (int cand = 1; cand < m; cand++)
            {
                if (used[cand]) continue;
                var raw = dist[curIdx, cand];
                var kindBonus = nodes[cand - 1].Kind != CoverageWaypointKind.AoiCoverage ? 0.88f : 1.0f;
                var cost = raw * kindBonus;
                if (cost < bestCost)
                {
                    bestCost = cost;
                    bestNext = cand;
                }
            }
            if (bestNext < 0) break;
            used[bestNext] = true;
            order[step] = bestNext;
            curIdx = bestNext;
        }

        // 2-opt open-path refinement (anchored at start index 0) to eliminate route crossings
        var improved = true;
        var passes = 0;
        while (improved && passes++ < 20)
        {
            improved = false;
            for (int i = 0; i < n - 1; i++)
            {
                var prevA = i == 0 ? 0 : order[i - 1];
                var a = order[i];
                for (int j = i + 1; j < n; j++)
                {
                    var b = order[j];
                    var afterB = j + 1 < n ? order[j + 1] : -1;

                    var oldCost = dist[prevA, a] + (afterB >= 0 ? dist[b, afterB] : 0f);
                    var newCost = dist[prevA, b] + (afterB >= 0 ? dist[a, afterB] : 0f);
                    if (newCost + 0.5f < oldCost)
                    {
                        Array.Reverse(order, i, j - i + 1);
                        improved = true;
                    }
                }
            }
        }

        var ordered = new List<TourNode>(n);
        for (int i = 0; i < n; i++)
            if (order[i] >= 1) ordered.Add(nodes[order[i] - 1]);
        return ordered;
    }

    private static int FindNearestReachableCoarse(
        int gx, int gy, int scale, int cw, int ch, bool[] reachable, int maxCoarseRadius)
    {
        var cx0 = Math.Clamp(gx / scale, 0, cw - 1);
        var cy0 = Math.Clamp(gy / scale, 0, ch - 1);
        if (reachable[cy0 * cw + cx0]) return cy0 * cw + cx0;

        for (int r = 1; r <= maxCoarseRadius; r++)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                var ny = cy0 + dy;
                if ((uint)ny >= (uint)ch) continue;
                var row = ny * cw;
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Abs(dx) != r && Math.Abs(dy) != r) continue;
                    var nx = cx0 + dx;
                    if ((uint)nx >= (uint)cw) continue;
                    var ci = row + nx;
                    if (reachable[ci]) return ci;
                }
            }
        }
        return -1;
    }

    private static int CountUncoveredInDisk(
        int cx, int cy, int r, int rSq, int cw, int ch, bool[] reachable, bool[] covered)
    {
        var y0 = Math.Max(0, cy - r);
        var y1 = Math.Min(ch - 1, cy + r);
        var x0 = Math.Max(0, cx - r);
        var x1 = Math.Min(cw - 1, cx + r);
        var count = 0;
        for (int y = y0; y <= y1; y++)
        {
            var dy = y - cy;
            var dySq = dy * dy;
            var row = y * cw;
            for (int x = x0; x <= x1; x++)
            {
                var dx = x - cx;
                if (dx * dx + dySq > rSq) continue;
                var ci = row + x;
                if (reachable[ci] && !covered[ci])
                    count++;
            }
        }
        return count;
    }

    private static int StampCoarseDisk(
        int cx, int cy, int r, int rSq, int cw, int ch, bool[] reachable, bool[] covered)
    {
        var y0 = Math.Max(0, cy - r);
        var y1 = Math.Min(ch - 1, cy + r);
        var x0 = Math.Max(0, cx - r);
        var x1 = Math.Min(cw - 1, cx + r);
        var stamped = 0;
        for (int y = y0; y <= y1; y++)
        {
            var dy = y - cy;
            var dySq = dy * dy;
            var row = y * cw;
            for (int x = x0; x <= x1; x++)
            {
                var dx = x - cx;
                if (dx * dx + dySq > rSq) continue;
                var ci = row + x;
                if (reachable[ci] && !covered[ci])
                {
                    covered[ci] = true;
                    stamped++;
                }
            }
        }
        return stamped;
    }
}
