using System.Numerics;

namespace POE2Radar.Core.Pathfinding;

/// <summary>
/// Stateful Frontier Target Commitment, Hysteresis, Heading Continuity, Visit-Recency Tabu Heatmap,
/// and Progress-Timeout Blacklisting controller shared by <c>NavigatorService</c> and <c>NavApi</c>.
/// Eliminates left/right frontier thrashing and backtracking to zone spawn.
/// </summary>
public sealed class FrontierCommitmentController
{
    private const float ProgressDeltaCells = 2.5f;
    private const double ProgressTimeoutMs = 3500.0;
    private const float DefaultBlacklistRadius = 18f;
    private const double DefaultBlacklistTtlSec = 45.0;
    private const float HeadingMinStepCells = 3.0f;

    private readonly object _lock = new();
    private readonly Dictionary<long, int> _coarseVisits = new();
    private readonly List<(int X, int Y, float RadiusSq, DateTime ExpiresUtc)> _blacklist = new();

    private uint _areaHash;
    private bool _hasZone;
    private Vector2? _spawnOrigin;
    private Vector2? _lastHeadingSamplePos;
    private Vector2 _headingDir;
    private long _lastSectorKey = long.MinValue;

    private FrontierTarget? _committedTarget;
    private float _bestDistToCommitted = float.MaxValue;
    private DateTime _lastProgressUtc = DateTime.MinValue;

    public FrontierTarget? CurrentCommittedTarget
    {
        get
        {
            lock (_lock)
                return _committedTarget;
        }
    }

    public Vector2 CurrentHeading
    {
        get
        {
            lock (_lock)
                return _headingDir;
        }
    }

    public int ActiveBlacklistCount
    {
        get
        {
            lock (_lock)
                return _blacklist.Count;
        }
    }

    public void Reset()
    {
        lock (_lock)
            ResetLocked(0, hasZone: false);
    }

    /// <summary>
    /// Explicitly blacklists a neighborhood around (<paramref name="x"/>, <paramref name="y"/>)
    /// when A* reports the committed frontier unreachable or progress stalls.
    /// </summary>
    public void BlacklistNear(
        int x,
        int y,
        DateTime nowUtc,
        float radius = DefaultBlacklistRadius,
        double ttlSec = DefaultBlacklistTtlSec)
    {
        lock (_lock)
        {
            PruneBlacklistLocked(nowUtc);
            var r = MathF.Max(4f, radius);
            _blacklist.Add((x, y, r * r, nowUtc.AddSeconds(Math.Max(5.0, ttlSec))));
            if (_committedTarget is { } cur)
            {
                var dx = cur.X - x;
                var dy = cur.Y - y;
                if (dx * dx + dy * dy <= r * r)
                    ClearCommittedLocked();
            }
        }
    }

    public FrontierTarget? SelectOrMaintainTarget(
        uint areaHash,
        byte[] walkable,
        int width,
        int height,
        float playerX,
        float playerY,
        Func<int, int, bool> isExplored,
        DateTime nowUtc,
        int minDist = 18,
        int maxDist = 260,
        Func<int, int, bool>? isBlocked = null,
        float arriveDist = 14f)
    {
        var playerPos = new Vector2(playerX, playerY);
        var px = (int)MathF.Round(playerX);
        var py = (int)MathF.Round(playerY);

        FrontierSearchContext ctx;
        FrontierTarget? preservedCommitted = null;

        lock (_lock)
        {
            if (!_hasZone || (areaHash != 0 && areaHash != _areaHash))
                ResetLocked(areaHash, hasZone: true);

            PruneBlacklistLocked(nowUtc);
            ObservePlayerMotionLocked(playerPos, px, py);

            if (_committedTarget is { } committed)
            {
                var distToCommitted = Vector2.Distance(playerPos, new Vector2(committed.X, committed.Y));
                var revealed = isExplored(committed.X, committed.Y);
                var blacklisted = IsBlacklistedLocked(committed.X, committed.Y)
                    || (isBlocked is not null && isBlocked(committed.X, committed.Y));

                if (distToCommitted <= arriveDist || revealed)
                {
                    ClearCommittedLocked();
                }
                else if (blacklisted)
                {
                    ClearCommittedLocked();
                }
                else
                {
                    if (distToCommitted <= _bestDistToCommitted - ProgressDeltaCells)
                    {
                        _bestDistToCommitted = distToCommitted;
                        _lastProgressUtc = nowUtc;
                    }
                    else if (_lastProgressUtc != DateTime.MinValue
                        && (nowUtc - _lastProgressUtc).TotalMilliseconds >= ProgressTimeoutMs)
                    {
                        // Progress timeout: blacklist the stalled frontier wing (generous cluster radius)
                        // and reset heading away from the blocked wing so search pivots cleanly to another branch.
                        var r = MathF.Max(DefaultBlacklistRadius * 2.5f, 44f);
                        _blacklist.Add((committed.X, committed.Y, r * r, nowUtc.AddSeconds(DefaultBlacklistTtlSec)));
                        var toStalled = new Vector2(committed.X - playerPos.X, committed.Y - playerPos.Y);
                        if (toStalled.LengthSquared() > 1f)
                            _headingDir = -Vector2.Normalize(toStalled) * 0.5f;
                        else
                            _headingDir = Vector2.Zero;
                        ClearCommittedLocked();
                    }
                }

                preservedCommitted = _committedTarget;
            }

            // Snapshot visit counts and blacklist for thread-safe read during FrontierExplorer BFS
            var visitsCopy = _coarseVisits.Count > 0 ? new Dictionary<long, int>(_coarseVisits) : null;
            var blacklistCopy = _blacklist.Count > 0 ? _blacklist.ToArray() : null;

            ctx = new FrontierSearchContext(
                HeadingX: _headingDir.X,
                HeadingY: _headingDir.Y,
                SpawnX: _spawnOrigin?.X ?? float.NaN,
                SpawnY: _spawnOrigin?.Y ?? float.NaN,
                CommittedX: preservedCommitted?.X ?? int.MinValue,
                CommittedY: preservedCommitted?.Y ?? int.MinValue,
                HysteresisBonus: 1.35f,
                MinClusterCells: 6,
                GetVisitCount: visitsCopy is not null
                    ? (gx, gy) => visitsCopy.TryGetValue(SectorKey(gx, gy), out var v) ? v : 0
                    : null,
                IsBlacklisted: blacklistCopy is not null
                    ? (gx, gy) =>
                    {
                        for (int i = 0; i < blacklistCopy.Length; i++)
                        {
                            var b = blacklistCopy[i];
                            var dx = gx - b.X;
                            var dy = gy - b.Y;
                            if (dx * dx + dy * dy <= b.RadiusSq)
                                return true;
                        }
                        return false;
                    }
                    : null);
        }

        var candidate = FrontierExplorer.FindBestFrontier(
            walkable,
            width,
            height,
            px,
            py,
            isExplored,
            minDist: minDist,
            maxDist: maxDist,
            isBlocked: isBlocked,
            context: ctx);

        lock (_lock)
        {
            if (candidate is not { } chosen)
            {
                // If committed target still exists and is unrevealed/unblacklisted, keep marching to it
                if (_committedTarget is { } fallback && !isExplored(fallback.X, fallback.Y))
                {
                    var d = Vector2.Distance(playerPos, new Vector2(fallback.X, fallback.Y));
                    if (d > arriveDist)
                        return fallback with { Distance = d };
                }

                ClearCommittedLocked();
                return null;
            }

            // Stabilization lock: if the winning cluster is the same neighborhood as our active commitment,
            // keep exact committed coordinates steady so A* path & heading don't jitter every tick.
            if (_committedTarget is { } active)
            {
                var shift = Vector2.Distance(new Vector2(active.X, active.Y), new Vector2(chosen.X, chosen.Y));
                if (shift <= 22f && !isExplored(active.X, active.Y))
                {
                    var d = Vector2.Distance(playerPos, new Vector2(active.X, active.Y));
                    return active with { Distance = d, ClusterSize = chosen.ClusterSize };
                }
            }

            // Commit to new frontier target
            _committedTarget = chosen;
            _bestDistToCommitted = Vector2.Distance(playerPos, new Vector2(chosen.X, chosen.Y));
            _lastProgressUtc = nowUtc;
            return chosen;
        }
    }

    private void ObservePlayerMotionLocked(Vector2 playerPos, int px, int py)
    {
        if (!_spawnOrigin.HasValue && playerPos.LengthSquared() > 1f)
            _spawnOrigin = playerPos;

        var sector = SectorKey(px, py);
        if (sector != _lastSectorKey)
        {
            _lastSectorKey = sector;
            _coarseVisits[sector] = _coarseVisits.TryGetValue(sector, out var cur) ? cur + 1 : 1;
        }

        if (!_lastHeadingSamplePos.HasValue)
        {
            _lastHeadingSamplePos = playerPos;
            return;
        }

        var delta = playerPos - _lastHeadingSamplePos.Value;
        var len = delta.Length();
        if (len >= HeadingMinStepCells)
        {
            var stepDir = delta / len;
            if (_headingDir.LengthSquared() < 0.01f)
            {
                _headingDir = stepDir;
            }
            else
            {
                // Smooth EMA heading so brief combat-kite detours don't flip the macro exploration heading 180 degrees
                var blended = _headingDir * 0.65f + stepDir * 0.35f;
                var bLen = blended.Length();
                _headingDir = bLen > 0.05f ? blended / bLen : stepDir;
            }
            _lastHeadingSamplePos = playerPos;
        }
    }

    private bool IsBlacklistedLocked(int x, int y)
    {
        for (int i = 0; i < _blacklist.Count; i++)
        {
            var b = _blacklist[i];
            var dx = x - b.X;
            var dy = y - b.Y;
            if (dx * dx + dy * dy <= b.RadiusSq)
                return true;
        }
        return false;
    }

    private void PruneBlacklistLocked(DateTime nowUtc)
    {
        for (int i = _blacklist.Count - 1; i >= 0; i--)
        {
            if (_blacklist[i].ExpiresUtc <= nowUtc)
                _blacklist.RemoveAt(i);
        }
    }

    private void ClearCommittedLocked()
    {
        _committedTarget = null;
        _bestDistToCommitted = float.MaxValue;
        _lastProgressUtc = DateTime.MinValue;
    }

    private void ResetLocked(uint areaHash, bool hasZone)
    {
        _areaHash = areaHash;
        _hasZone = hasZone;
        _coarseVisits.Clear();
        _blacklist.Clear();
        _spawnOrigin = null;
        _lastHeadingSamplePos = null;
        _headingDir = Vector2.Zero;
        _lastSectorKey = long.MinValue;
        ClearCommittedLocked();
    }

    private static long SectorKey(int x, int y) => ((long)(y >> 3) << 32) | (uint)(x >> 3);
}
