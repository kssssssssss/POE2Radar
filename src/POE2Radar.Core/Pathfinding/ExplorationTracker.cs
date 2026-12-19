using POE2Radar.Core.Domain;

namespace POE2Radar.Core.Pathfinding;

public sealed class ExplorationTracker
{
    private readonly object _lock = new();
    private HashSet<long> _visited = new();
    private nint _areaPtr;
    private AreaIdentity _areaId = AreaIdentity.Empty;
    private bool _hasAreaId;
    private const int RevealRadius = 12;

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

    public void Reset()
    {
        lock (_lock)
        {
            _visited = new();
            _areaPtr = 0;
            _areaId = AreaIdentity.Empty;
            _hasAreaId = false;
        }
    }

    public void Update(float playerGridX, float playerGridY, nint areaInstance)
    {
        lock (_lock)
        {
            if (_hasAreaId || areaInstance != _areaPtr)
            {
                _visited = new();
                _areaPtr = areaInstance;
                _areaId = AreaIdentity.Empty;
                _hasAreaId = false;
            }

            RevealAroundLocked(playerGridX, playerGridY);
        }
    }

    public void Update(float playerGridX, float playerGridY, AreaIdentity area)
    {
        lock (_lock)
        {
            if (!_hasAreaId || area != _areaId)
            {
                _visited = new();
                _areaId = area;
                _areaPtr = 0;
                _hasAreaId = true;
            }

            RevealAroundLocked(playerGridX, playerGridY);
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

    private void RevealAroundLocked(float playerGridX, float playerGridY)
    {
        var cx = (int)playerGridX;
        var cy = (int)playerGridY;
        for (var dy = -RevealRadius; dy <= RevealRadius; dy++)
            for (var dx = -RevealRadius; dx <= RevealRadius; dx++)
                if (dx * dx + dy * dy <= RevealRadius * RevealRadius)
                    _visited.Add(Key(cx + dx, cy + dy));
    }

    private static long Key(int x, int y) => ((long)y << 32) | (uint)x;
}
