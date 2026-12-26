using Vector2 = System.Numerics.Vector2;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;

namespace POE2Radar.Core.Pathfinding;

public sealed class ExplorationTracker
{
    private sealed class ZoneMemory(
        HashSet<long> visited,
        Dictionary<long, int> sectorVisits,
        bool hasSpawnOrigin,
        Vector2 spawnOrigin)
    {
        public HashSet<long> Visited { get; } = visited;
        public Dictionary<long, int> SectorVisits { get; } = sectorVisits;
        public bool HasSpawnOrigin { get; } = hasSpawnOrigin;
        public Vector2 SpawnOrigin { get; } = spawnOrigin;
        public long LastTouchedSeq { get; set; }
    }

    private const int MaxCachedZones = 4;

    private readonly object _lock = new();
    private readonly Dictionary<AreaIdentity, ZoneMemory> _zoneCache = new();
    private long _zoneSeq;
    private HashSet<long> _visited = new();
    private Dictionary<long, int> _sectorVisits = new();
    private nint _areaPtr;
    private AreaIdentity _areaId = AreaIdentity.Empty;
    private bool _hasAreaId;
    private bool _hasSpawnOrigin;
    private Vector2 _spawnOrigin;
    private bool _hasLastReveal;
    private Vector2 _lastRevealPos;
    private bool _lastRevealHadTerrain;
    private long _lastSectorKey = long.MinValue;

    public const int DefaultLosRevealRadius = 36;
    private const int FallbackDiskRevealRadius = 24;
    private const int VisibilityRayCount = 96;
    private const float RevealMoveThresholdSq = 2.0f * 2.0f;

    private static readonly (float Cos, float Sin)[] RayDirs = BuildRayDirs();

    private static (float Cos, float Sin)[] BuildRayDirs()
    {
        var dirs = new (float, float)[VisibilityRayCount];
        var step = MathF.Tau / VisibilityRayCount;
        for (int i = 0; i < VisibilityRayCount; i++)
        {
            var a = i * step;
            dirs[i] = (MathF.Cos(a), MathF.Sin(a));
        }
        return dirs;
    }

    public bool IsExplored(int x, int y)
    {
        lock (_lock)
            return _visited.Contains(Key(x, y));
    }

    public int ExploredCount
    {
        get
        {
            lock (_lock)
                return _visited.Count;
        }
    }

    public Vector2? SpawnOrigin
    {
        get
        {
            lock (_lock)
                return _hasSpawnOrigin ? _spawnOrigin : null;
        }
    }

    /// <summary>
    /// Returns the coarse 8x8-sector visit count at grid coordinate (<paramref name="x"/>, <paramref name="y"/>)
    /// for visit-recency / tabu anti-backtracking penalties.
    /// </summary>
    public int GetSectorVisitCount(int x, int y)
    {
        lock (_lock)
            return _sectorVisits.TryGetValue(SectorKey(x, y), out var c) ? c : 0;
    }

    public void Reset()
    {
        lock (_lock)
        {
            _zoneCache.Clear();
            _zoneSeq = 0;
            _visited = new();
            _sectorVisits = new();
            _areaPtr = 0;
            _areaId = AreaIdentity.Empty;
            _hasAreaId = false;
            _hasSpawnOrigin = false;
            _spawnOrigin = default;
            _hasLastReveal = false;
            _lastRevealPos = default;
            _lastRevealHadTerrain = false;
            _lastSectorKey = long.MinValue;
        }
    }

    public void Update(float playerGridX, float playerGridY, nint areaInstance, Poe2Live.TerrainData? terrain = null)
    {
        lock (_lock)
        {
            if (_hasAreaId || areaInstance != _areaPtr)
            {
                ResetZoneStateLocked();
                _areaPtr = areaInstance;
                _areaId = AreaIdentity.Empty;
                _hasAreaId = false;
            }

            UpdatePositionLocked(playerGridX, playerGridY, terrain);
        }
    }

    public void Update(float playerGridX, float playerGridY, AreaIdentity area, Poe2Live.TerrainData? terrain = null)
    {
        lock (_lock)
        {
            if (!_hasAreaId || area != _areaId)
            {
                if (_hasAreaId && _areaId.Hash != 0 && _visited.Count > 0)
                    SaveCurrentZoneToCacheLocked(_areaId);

                if (area.Hash != 0 && _zoneCache.TryGetValue(area, out var cached))
                {
                    cached.LastTouchedSeq = ++_zoneSeq;
                    _visited = cached.Visited;
                    _sectorVisits = cached.SectorVisits;
                    _hasSpawnOrigin = cached.HasSpawnOrigin;
                    _spawnOrigin = cached.SpawnOrigin;
                    _hasLastReveal = false;
                    _lastRevealPos = default;
                    _lastRevealHadTerrain = false;
                    _lastSectorKey = long.MinValue;
                }
                else
                {
                    ResetZoneStateLocked();
                }

                _areaId = area;
                _areaPtr = 0;
                _hasAreaId = true;
            }

            UpdatePositionLocked(playerGridX, playerGridY, terrain);
        }
    }

    public (int X, int Y)[] SnapshotVisited()
    {
        lock (_lock)
        {
            var result = new (int X, int Y)[_visited.Count];
            var i = 0;
            foreach (var key in _visited)
                result[i++] = (unchecked((int)key), unchecked((int)(key >> 32)));
            return result;
        }
    }

    private void SaveCurrentZoneToCacheLocked(AreaIdentity id)
    {
        _zoneCache[id] = new ZoneMemory(_visited, _sectorVisits, _hasSpawnOrigin, _spawnOrigin)
        {
            LastTouchedSeq = ++_zoneSeq,
        };
        while (_zoneCache.Count > MaxCachedZones)
        {
            AreaIdentity? oldestKey = null;
            var oldestSeq = long.MaxValue;
            foreach (var kv in _zoneCache)
            {
                if (kv.Key != id && kv.Value.LastTouchedSeq < oldestSeq)
                {
                    oldestSeq = kv.Value.LastTouchedSeq;
                    oldestKey = kv.Key;
                }
            }
            if (oldestKey is { } evict)
                _zoneCache.Remove(evict);
            else
                break;
        }
    }

    private void ResetZoneStateLocked()
    {
        _visited = new();
        _sectorVisits = new();
        _hasSpawnOrigin = false;
        _spawnOrigin = default;
        _hasLastReveal = false;
        _lastRevealPos = default;
        _lastRevealHadTerrain = false;
        _lastSectorKey = long.MinValue;
    }

    private void UpdatePositionLocked(float playerGridX, float playerGridY, Poe2Live.TerrainData? terrain)
    {
        var pos = new Vector2(playerGridX, playerGridY);
        if (!_hasSpawnOrigin && pos.LengthSquared() > 1f)
        {
            _spawnOrigin = pos;
            _hasSpawnOrigin = true;
        }

        var sector = SectorKey((int)MathF.Round(playerGridX), (int)MathF.Round(playerGridY));
        if (sector != _lastSectorKey)
        {
            _lastSectorKey = sector;
            _sectorVisits[sector] = _sectorVisits.TryGetValue(sector, out var cur) ? cur + 1 : 1;
        }

        var hasValidTerrain = terrain is { Walkable.Length: > 0, Width: > 0, Height: > 0 }
            && (long)terrain.Width * terrain.Height <= terrain.Walkable.Length;

        // Avoid redundant 50Hz raycasts when stationary; immediately re-sweep when terrain first loads or player moves >= 2 cells.
        if (_hasLastReveal
            && _lastRevealHadTerrain == hasValidTerrain
            && Vector2.DistanceSquared(pos, _lastRevealPos) < RevealMoveThresholdSq)
        {
            return;
        }

        _hasLastReveal = true;
        _lastRevealPos = pos;
        _lastRevealHadTerrain = hasValidTerrain;

        if (hasValidTerrain)
            RevealLosFootprintLocked(playerGridX, playerGridY, terrain!, DefaultLosRevealRadius);
        else
            RevealDiskLocked(playerGridX, playerGridY, FallbackDiskRevealRadius);
    }

    /// <summary>
    /// LOS-clipped Visibility Footprint: casts 96 rays up to <paramref name="radius"/> grid cells,
    /// halting immediately on solid walls (<c>walkable == 0</c>) so open corridors are swept wide
    /// without revealing behind closed walls or leaving unmowed side fringes.
    /// </summary>
    private void RevealLosFootprintLocked(float playerGridX, float playerGridY, Poe2Live.TerrainData terrain, int radius)
    {
        var w = terrain.Width;
        var h = terrain.Height;
        var walk = terrain.Walkable;
        var rawCx = Math.Clamp((int)MathF.Round(playerGridX), 0, w - 1);
        var rawCy = Math.Clamp((int)MathF.Round(playerGridY), 0, h - 1);
        var (cx, cy) = walk[rawCy * w + rawCx] != 0
            ? (rawCx, rawCy)
            : AStarPathfinder.NearestWalkable(walk, w, h, rawCx, rawCy, minValue: 1, maxRadius: 6);

        // Always reveal immediate 5-cell local bubble around player so wall-hugging corners don't stay unrevealed.
        for (int dy = -5; dy <= 5; dy++)
        {
            var ny = cy + dy;
            if ((uint)ny >= (uint)h) continue;
            var row = ny * w;
            for (int dx = -5; dx <= 5; dx++)
            {
                if (dx * dx + dy * dy > 25) continue;
                var nx = cx + dx;
                if ((uint)nx >= (uint)w) continue;
                if (walk[row + nx] != 0)
                    _visited.Add(Key(nx, ny));
            }
        }

        for (int rIdx = 0; rIdx < RayDirs.Length; rIdx++)
        {
            var (dx, dy) = RayDirs[rIdx];
            for (int step = 1; step <= radius; step++)
            {
                var gx = (int)MathF.Round(cx + dx * step);
                var gy = (int)MathF.Round(cy + dy * step);
                if ((uint)gx >= (uint)w || (uint)gy >= (uint)h)
                    break;

                if (walk[gy * w + gx] == 0)
                    break;

                _visited.Add(Key(gx, gy));

                // Stamp immediate walkable 3x3 patch beyond r=10 so adjacent rays (max 2.35-cell chord at r=36) leave zero holes.
                if (step >= 10)
                {
                    for (int oy = -1; oy <= 1; oy++)
                    {
                        var sy = gy + oy;
                        if ((uint)sy >= (uint)h) continue;
                        var sRow = sy * w;
                        for (int ox = -1; ox <= 1; ox++)
                        {
                            var sx = gx + ox;
                            if ((uint)sx >= (uint)w) continue;
                            if (walk[sRow + sx] != 0)
                                _visited.Add(Key(sx, sy));
                        }
                    }
                }
            }
        }
    }

    private void RevealDiskLocked(float playerGridX, float playerGridY, int radius)
    {
        var cx = (int)playerGridX;
        var cy = (int)playerGridY;
        var rSq = radius * radius;
        for (var dy = -radius; dy <= radius; dy++)
            for (var dx = -radius; dx <= radius; dx++)
                if (dx * dx + dy * dy <= rSq)
                    _visited.Add(Key(cx + dx, cy + dy));
    }

    private static long Key(int x, int y) => ((long)y << 32) | (uint)x;
    private static long SectorKey(int x, int y) => ((long)(y >> 3) << 32) | (uint)(x >> 3);
}
