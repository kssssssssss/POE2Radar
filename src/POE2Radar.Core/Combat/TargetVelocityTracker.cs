using NumVec2 = System.Numerics.Vector2;
using POE2Radar.Core.Game;

namespace POE2Radar.Core.Combat;

/// <summary>
/// Causal, snapshot-only entity velocity estimator and analytical projectile lead solver.
/// Uses ONLY past observed snapshots (never reads simulator ground-truth velocity or future state).
/// Detects sudden stops rapidly and clamps lead points inside walkable arena bounds.
/// </summary>
public sealed class TargetVelocityTracker
{
    private const int MaxSamplesPerEntity = 8;
    private readonly Dictionary<uint, Queue<(long TimeMs, NumVec2 Pos)>> _history = new();
    private readonly Dictionary<uint, long> _firstSeenMs = new();
    private readonly Dictionary<uint, NumVec2> _lastPos = new();
    private readonly Dictionary<uint, float> _cumulativeMoved = new();
    private readonly Dictionary<uint, long> _lastReversalMs = new();
    private readonly Dictionary<uint, (float MinX, float MaxX, float MinY, float MaxY)> _oscBounds = new();
    private readonly HashSet<uint> _bossTargetedFeetEffects = new();
    private readonly Dictionary<uint, (NumVec2 Dir, long LatchedMs)> _latchedHazardDirs = new();
    private (float MinX, float MaxX, float MinY, float MaxY)? _cachedAzarianCenserBounds;
    private byte _azarianLitBrazierMask;
    private long _latestObservedMs;
    private bool _hasObserved;

    public void Observe(long nowMs, IEnumerable<(uint Id, NumVec2 Pos)> entities)
    {
        foreach (var (id, pos) in entities)
            ObserveOne(nowMs, id, pos);
    }

    public void ObserveOne(long nowMs, uint id, NumVec2 pos)
    {
        // Live-verified on Count Geonor Phase 2 (<25% Red Moonbeams, inc_20261227_223640):
        // newly spawned Metadata/Effects/Effect entities appear at (0,0) for 1 frame before jumping to their
        // real arena grid position (~1863,283). Recording (0,0) poisons GetVelocity with ~27,000 cells/s,
        // turning lethal static ground telegraphs into an off-angle BossEffectLine (haz=clear(0))!
        if (!float.IsFinite(pos.X) || !float.IsFinite(pos.Y) || pos.LengthSquared() < 1f)
            return;

        if (!_hasObserved || nowMs > _latestObservedMs)
        {
            _latestObservedMs = nowMs;
            _hasObserved = true;
        }

        if (_lastPos.TryGetValue(id, out var existingPrev) && NumVec2.Distance(existingPrev, pos) > 80f)
        {
            // Entity teleported / reused ID slot: reset history so velocity never spikes into a false projectile!
            _history.Remove(id);
            _firstSeenMs[id] = nowMs;
            _lastPos[id] = pos;
            _cumulativeMoved[id] = 0f;
            _oscBounds.Remove(id);
            _bossTargetedFeetEffects.Remove(id);
            _latchedHazardDirs.Remove(id);
        }

        if (!_firstSeenMs.ContainsKey(id))
        {
            _firstSeenMs[id] = nowMs;
            _lastPos[id] = pos;
            _cumulativeMoved[id] = 0f;
        }

        if (!_history.TryGetValue(id, out var q))
        {
            q = new Queue<(long, NumVec2)>(MaxSamplesPerEntity + 1);
            _history[id] = q;
        }

        // Ignore duplicate-timestamp frames without position delta
        if (q.Count > 0)
        {
            var last = q.Last();
            if (nowMs <= last.TimeMs)
                return;
        }

        if (_lastPos.TryGetValue(id, out var prevPos))
        {
            var step = NumVec2.Distance(prevPos, pos);
            if (float.IsFinite(step))
                _cumulativeMoved[id] = (_cumulativeMoved.TryGetValue(id, out var acc) ? acc : 0f) + step;
        }
        _lastPos[id] = pos;

        q.Enqueue((nowMs, pos));
        while (q.Count > MaxSamplesPerEntity)
            q.Dequeue();

        if (_oscBounds.TryGetValue(id, out var b))
            _oscBounds[id] = (MathF.Min(b.MinX, pos.X), MathF.Max(b.MaxX, pos.X), MathF.Min(b.MinY, pos.Y), MathF.Max(b.MaxY, pos.Y));
        else
            _oscBounds[id] = (pos.X, pos.X, pos.Y, pos.Y);
    }

    public void Clear()
    {
        _history.Clear();
        _firstSeenMs.Clear();
        _lastPos.Clear();
        _cumulativeMoved.Clear();
        _lastReversalMs.Clear();
        _oscBounds.Clear();
        _bossTargetedFeetEffects.Clear();
        _latchedHazardDirs.Clear();
        _cachedAzarianCenserBounds = null;
        _azarianLitBrazierMask = 0;
        _latestObservedMs = 0;
        _hasObserved = false;
    }

    public void UpdateAzarianCenserBounds(float minX, float maxX, float minY, float maxY)
        => _cachedAzarianCenserBounds = (minX, maxX, minY, maxY);

    public (float MinX, float MaxX, float MinY, float MaxY)? GetAzarianCenserBounds()
        => _cachedAzarianCenserBounds;

    /// <summary>
    /// Monotonically latches lit Azarian corner braziers (bit0=NW, bit1=NE, bit2=SW, bit3=SE) across the
    /// encounter so a lit corner's burning ground never falsely resets to unlit when its FillGroundFire
    /// entity temporarily leaves the ~85-cell memory AOI (live-verified on V52 Att 1 t=3s -> t=9s).
    /// Cleared on zone change / player death via <see cref="Clear"/>.
    /// </summary>
    public byte UpdateAndGetAzarianLitBrazierMask(bool nw, bool ne, bool sw, bool se)
    {
        if (nw) _azarianLitBrazierMask |= 1;
        if (ne) _azarianLitBrazierMask |= 2;
        if (sw) _azarianLitBrazierMask |= 4;
        if (se) _azarianLitBrazierMask |= 8;
        return _azarianLitBrazierMask;
    }

    /// <summary>
    /// Tracks dynamic Boss-fight ground effects that spawn directly on top of the player's feet
    /// (e.g. Asinia's 1.95s Triple Ritual Circle, Lachlann/Geonor delayed ground telegraphs) so
    /// evasion keeps pushing the player past the full blast radius even as dist increases past 5.5 cells.
    /// Rejects stale static arena props (> <paramref name="maxSpawnAgeMs"/> old when first stepped on, or > 4500ms total age).
    /// </summary>
    public bool MarkOrCheckBossTargetedFeetEffect(
        uint entityId,
        float distToPlayer,
        float spawnDistThreshold = 5.5f,
        long maxSpawnAgeMs = 650)
    {
        if (entityId == 0)
            return distToPlayer <= spawnDistThreshold;

        var ageMs = GetTrackedAgeMs(entityId);
        if (_bossTargetedFeetEffects.Contains(entityId))
        {
            if (ageMs > 4500)
            {
                _bossTargetedFeetEffects.Remove(entityId);
                return false;
            }
            return true;
        }

        if (distToPlayer <= spawnDistThreshold && ageMs <= maxSpawnAgeMs)
        {
            _bossTargetedFeetEffects.Add(entityId);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Returns a fixed directional axis for a fresh wave hazard (e.g. Lachlann Surge / Azarian Slam), latching
    /// <paramref name="candidateDir"/> on first observation so subsequent ticks do not rotate the corridor
    /// to chase the player after a clean perpendicular sidestep. When <paramref name="maxLatchMs"/> &gt; 0,
    /// the latch expires after that duration so repeated attacks on a reused entity ID re-aim cleanly.
    /// </summary>
    public NumVec2 GetOrLatchHazardDirection(uint entityId, NumVec2 candidateDir, long maxLatchMs = 0)
    {
        if (entityId == 0)
            return candidateDir;
        if (_latchedHazardDirs.TryGetValue(entityId, out var latched))
        {
            if (maxLatchMs <= 0 || !_hasObserved || (_latestObservedMs - latched.LatchedMs) <= maxLatchMs)
                return latched.Dir;
        }
        if (candidateDir.LengthSquared() > 1e-4f)
        {
            var norm = NumVec2.Normalize(candidateDir);
            _latchedHazardDirs[entityId] = (norm, _latestObservedMs);
            return norm;
        }
        return candidateDir;
    }

    /// <summary>
    /// Returns true elapsed milliseconds since <paramref name="entityId"/> was first observed
    /// (never truncated by the 8-sample velocity sliding window).
    /// </summary>
    public long GetTrackedAgeMs(uint entityId)
    {
        if (!_hasObserved || !_firstSeenMs.TryGetValue(entityId, out var firstMs))
            return 0;
        return Math.Max(0, _latestObservedMs - firstMs);
    }

    /// <summary>
    /// Returns cumulative grid cells moved since <paramref name="entityId"/> was first observed.
    /// </summary>
    public float GetMovedCells(uint entityId)
        => _cumulativeMoved.TryGetValue(entityId, out var moved) ? moved : 0f;

    /// <summary>
    /// Returns the tracked causal velocity (cells/sec) for <paramref name="entityId"/> at the latest observed timestamp,
    /// or <see cref="NumVec2.Zero"/> if untracked, stopped, or stale.
    /// </summary>
    public NumVec2 GetVelocity(uint entityId)
    {
        if (!_hasObserved)
            return NumVec2.Zero;
        return EstimateVelocity(entityId, _latestObservedMs);
    }

    /// <summary>
    /// Dead Reckoning with Latency Budget: extrapolates an entity's grid position forward
    /// by <paramref name="latencyBudgetMs"/> using its tracked velocity, clamping displacement
    /// magnitude to <paramref name="maxExtrapolationCells"/>.
    /// </summary>
    public NumVec2 EstimatePositionWithLatency(
        uint entityId,
        NumVec2 currentGrid,
        float latencyBudgetMs,
        float maxExtrapolationCells = 28f)
    {
        if (!float.IsFinite(latencyBudgetMs) || latencyBudgetMs <= 0f
            || !float.IsFinite(maxExtrapolationCells) || maxExtrapolationCells <= 0f)
            return currentGrid;

        var vel = GetVelocity(entityId);
        if (vel.LengthSquared() < 1e-6f)
            return currentGrid;

        var disp = vel * (latencyBudgetMs / 1000f);
        var dispLen = disp.Length();
        if (dispLen > maxExtrapolationCells)
            disp *= maxExtrapolationCells / dispLen;

        return currentGrid + disp;
    }

    /// <summary>
    /// Estimates causal instantaneous velocity (cells/sec) from recent observations.
    /// Returns zero if the target stopped between the two most recent observations or
    /// if observations are stale (> 450ms).
    /// </summary>
    public NumVec2 EstimateVelocity(uint entityId, long nowMs)
    {
        if (!_history.TryGetValue(entityId, out var q) || q.Count < 2)
            return NumVec2.Zero;

        var samples = q.ToArray();
        var latest = samples[^1];
        if (nowMs - latest.TimeMs > 450)
            return NumVec2.Zero;

        // Instant sudden-stop detection: if the most recent interval (>=35ms) had near-zero displacement, target stopped!
        var prev = samples[^2];
        var recentDtMs = latest.TimeMs - prev.TimeMs;
        var recentDisp = latest.Pos - prev.Pos;
        if (recentDtMs >= 35 && recentDisp.Length() < 0.08f)
            return NumVec2.Zero;

        // Also detect rapid reversal: if the last step opposes the previous step, record reversal timestamp
        if (samples.Length >= 3)
        {
            var prev2 = samples[^3];
            var olderDisp = prev.Pos - prev2.Pos;
            if (olderDisp.LengthSquared() > 0.04f && recentDisp.LengthSquared() > 0.04f
                && NumVec2.Dot(olderDisp, recentDisp) < 0f)
            {
                _lastReversalMs[entityId] = latest.TimeMs;
                if (recentDtMs >= 15)
                {
                    var vRev = recentDisp / (recentDtMs / 1000f);
                    return ClampSpeed(vRev, 35f);
                }
            }
        }

        // Otherwise pick the best causal anchor 50..260ms before latest for low-noise velocity estimate
        (long TimeMs, NumVec2 Pos) anchor = prev;
        for (int i = samples.Length - 2; i >= 0; i--)
        {
            var dt = latest.TimeMs - samples[i].TimeMs;
            if (dt >= 50 && dt <= 260)
            {
                anchor = samples[i];
                break;
            }
        }

        var dtMs = latest.TimeMs - anchor.TimeMs;
        if (dtMs < 15) return NumVec2.Zero;

        var vel = (latest.Pos - anchor.Pos) / (dtMs / 1000f);
        if (vel.Length() < 0.9f)
            return NumVec2.Zero;

        return ClampSpeed(vel, 35f);
    }

    /// <summary>
    /// Mode-aware aim point computation supporting HoverEntityLock (entity soft-lock with zero ballistic lead),
    /// BallisticLead (deflection intercept with stationary-action zero-lead attenuation), and GroundAoE.
    /// </summary>
    public (NumVec2 AimGrid, float LeadTimeSec, NumVec2 EstimatedVelocity) ComputeModeAwareAimPoint(
        SkillAimMode aimMode,
        NumVec2 shooterPos,
        uint targetId,
        NumVec2 currentTargetPos,
        float projectileSpeed,
        long nowMs,
        Poe2Live.TerrainData? terrain,
        bool isTargetStationaryAction = false,
        float snapshotAgeSec = 0f,
        float maxLeadSec = 0.65f)
    {
        var effAgeSec = float.IsFinite(snapshotAgeSec) && snapshotAgeSec > 0f
            ? Math.Clamp(snapshotAgeSec, 0f, 0.12f)
            : 0f;

        // When Boss is animation-locked in Startup/Active swing, attenuate lead velocity to zero so we never overshoot a stationary caster.
        if (isTargetStationaryAction)
            return (currentTargetPos, 0f, NumVec2.Zero);

        switch (aimMode)
        {
            case SkillAimMode.HoverEntityLock:
            {
                // Keep cursor glued inside the target's 3D picking box: zero ballistic lead,
                // only micro dead-reckoning for snapshot age (capped at 1.25 cells).
                var vel = EstimateVelocity(targetId, nowMs);
                if (effAgeSec <= 0.005f || vel.LengthSquared() < 1.5f)
                    return (currentTargetPos, 0f, vel);
                var shift = vel * effAgeSec;
                var len = shift.Length();
                if (len > 1.25f) shift *= 1.25f / len;
                var aim = currentTargetPos + shift;
                if (terrain is not null && !IsWalkable(terrain, aim.X, aim.Y))
                    aim = currentTargetPos;
                return (aim, effAgeSec, vel);
            }

            case SkillAimMode.GroundAoE:
            {
                var vel = EstimateVelocity(targetId, nowMs);
                if (vel.LengthSquared() < 1.0f)
                    return (currentTargetPos, 0f, vel);
                var leadSec = Math.Clamp(effAgeSec + 0.14f, 0f, 0.32f);
                var shift = vel * leadSec;
                var len = shift.Length();
                if (len > 6.0f) shift *= 6.0f / len;
                var aim = currentTargetPos + shift;
                if (terrain is not null && !IsWalkable(terrain, aim.X, aim.Y))
                    aim = currentTargetPos;
                return (aim, leadSec, vel);
            }

            default:
                return ComputeLeadAimPoint(
                    shooterPos, targetId, currentTargetPos, projectileSpeed, nowMs, terrain,
                    extraLatencySec: effAgeSec, maxLeadSec: maxLeadSec);
        }
    }

    /// <summary>
    /// Computes an analytical projectile intercept aim point using causal velocity only.
    /// For non-projectile skills or stationary targets, returns <paramref name="currentTargetPos"/>.
    /// </summary>
    public (NumVec2 AimGrid, float LeadTimeSec, NumVec2 EstimatedVelocity) ComputeLeadAimPoint(
        NumVec2 shooterPos,
        uint targetId,
        NumVec2 currentTargetPos,
        float projectileSpeed,
        long nowMs,
        Poe2Live.TerrainData? terrain,
        float extraLatencySec = 0f,
        float maxLeadSec = 0.65f)
    {
        var vel = EstimateVelocity(targetId, nowMs);
        if (projectileSpeed <= 1f || vel.LengthSquared() < 0.8f)
            return (currentTargetPos, 0f, vel);

        var rel = currentTargetPos - shooterPos;
        // Solve |rel + vel * t|^2 = (s * t)^2 -> (v.v - s^2) t^2 + 2(rel.v) t + rel.rel = 0
        var a = NumVec2.Dot(vel, vel) - projectileSpeed * projectileSpeed;
        var b = 2f * NumVec2.Dot(rel, vel);
        var c = NumVec2.Dot(rel, rel);

        float tHit;
        if (MathF.Abs(a) < 1e-4f)
        {
            tHit = b < -1e-4f ? -c / b : rel.Length() / projectileSpeed;
        }
        else
        {
            var disc = b * b - 4f * a * c;
            if (disc < 0f)
            {
                tHit = rel.Length() / projectileSpeed;
            }
            else
            {
                var sqrtD = MathF.Sqrt(disc);
                var t1 = (-b - sqrtD) / (2f * a);
                var t2 = (-b + sqrtD) / (2f * a);
                if (t1 > 0f && t2 > 0f) tHit = MathF.Min(t1, t2);
                else if (t1 > 0f) tHit = t1;
                else if (t2 > 0f) tHit = t2;
                else tHit = rel.Length() / projectileSpeed;
            }
        }

        var leadSec = Math.Clamp(tHit + MathF.Max(0f, extraLatencySec), 0f, maxLeadSec);
        var aim = currentTargetPos + vel * leadSec;

        // For causally observed oscillating/reversing targets, reflect excess lead back inside observed envelope
        if (_lastReversalMs.TryGetValue(targetId, out var revAt) && (nowMs - revAt) <= 2500
            && _oscBounds.TryGetValue(targetId, out var bounds))
        {
            static float ReflectBound(float v, float min, float max)
            {
                if (max - min < 1.5f) return Math.Clamp(v, min, max);
                if (v > max) return Math.Clamp(max - (v - max), min, max);
                if (v < min) return Math.Clamp(min + (min - v), min, max);
                return v;
            }
            aim = new NumVec2(
                ReflectBound(aim.X, bounds.MinX, bounds.MaxX),
                ReflectBound(aim.Y, bounds.MinY, bounds.MaxY));
        }

        // If the predicted intercept extends into a wall, walk back toward currentTargetPos
        if (terrain is not null && !IsWalkable(terrain, aim.X, aim.Y))
        {
            for (float frac = 0.8f; frac >= 0f; frac -= 0.2f)
            {
                var cand = currentTargetPos + vel * (leadSec * frac);
                if (IsWalkable(terrain, cand.X, cand.Y))
                {
                    aim = cand;
                    leadSec *= frac;
                    break;
                }
            }
        }

        return (aim, leadSec, vel);
    }

    private static NumVec2 ClampSpeed(NumVec2 v, float maxSpeed)
    {
        var len = v.Length();
        return len > maxSpeed ? v * (maxSpeed / len) : v;
    }

    private static bool IsWalkable(Poe2Live.TerrainData t, float gx, float gy)
    {
        var x = (int)MathF.Round(gx);
        var y = (int)MathF.Round(gy);
        return (uint)x < (uint)t.Width && (uint)y < (uint)t.Height && t.Walkable[y * t.Width + x] != 0;
    }
}
