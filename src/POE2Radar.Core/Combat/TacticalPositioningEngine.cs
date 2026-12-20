using System.Numerics;
using Vector2 = System.Numerics.Vector2;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Core.Pathfinding;

namespace POE2Radar.Core.Combat;

public enum PositioningMoveKind
{
    None,
    WalkKite,
    RollEscape,
    OrbitStrafe,
    NoSafeEscape,
}

public sealed record TacticalMovePlan(
    PositioningMoveKind Kind,
    Vector2 TargetGrid,
    bool IsHazardSafe,
    bool IsMonsterSafe,
    float LandingMinMonsterDist,
    int LandingNearbyEnemies,
    float Distance,
    string Reason);

/// <summary>
/// Monster-pack-aware and hazard-aware tactical movement planner.
/// Guarantees ranged archetypes never dodge-roll blindly into enemy clusters or walls,
/// and prefers smooth walk-kiting along open corridors while preserving dodge roll for urgent hazards.
/// </summary>
public static class TacticalPositioningEngine
{
    public static TacticalMovePlan PlanHazardEscape(
        Vector2 playerGrid,
        Poe2Live.TerrainData? terrain,
        IReadOnlyList<GroundHazard> hazards,
        GroundHazard triggerHazard,
        IReadOnlyList<Vector2> monsterPositions,
        CombatRangePolicy rangePolicy,
        CombatEvasionPolicy evasionPolicy,
        bool canDodgeRoll)
    {
        var safetyMargin = Math.Clamp(evasionPolicy.BaseHazardMargin, 1.5f, evasionPolicy.MaxHazardMargin);
        var rollDist = Math.Clamp(evasionPolicy.DodgeRollDistance, 5f, 12f);
        ReadOnlySpan<float> stepDistances = [rollDist, 12f, 16f];

        var awayFromTrigger = playerGrid - triggerHazard.Grid;
        var awayDir = awayFromTrigger.LengthSquared() > 1e-4f
            ? Vector2.Normalize(awayFromTrigger)
            : ComputeAwayFromMonstersDir(playerGrid, monsterPositions);

        var best = EvaluateCandidates(
            playerGrid,
            terrain,
            hazards,
            triggerHazard.EntityId,
            monsterPositions,
            awayDir,
            stepDistances,
            safetyMargin,
            rangePolicy,
            evasionPolicy,
            requireExitHazards: true);

        if (best is null)
            return new TacticalMovePlan(PositioningMoveKind.NoSafeEscape, playerGrid, false, false, MinMonsterDist(playerGrid, monsterPositions), CountMonstersWithin(playerGrid, monsterPositions, rangePolicy.MinLandingMonsterClearance), 0f, "no_safe_hazard_exit");

        // Decide Roll vs Walk:
        // If landing is monster-safe AND roll is ready, roll out unless PreferWalkOutWhenSafe and a short step already clears cleanly.
        var useRoll = canDodgeRoll
            && (!rangePolicy.ForbidRollIntoMonsters || best.Value.IsMonsterSafe)
            && (best.Value.StepDist <= rollDist + 1.5f || !evasionPolicy.PreferWalkOutWhenSafe || triggerHazard.DistanceFromPlayer <= triggerHazard.Radius * 0.75f);

        return new TacticalMovePlan(
            Kind: useRoll ? PositioningMoveKind.RollEscape : PositioningMoveKind.WalkKite,
            TargetGrid: best.Value.Point,
            IsHazardSafe: true,
            IsMonsterSafe: best.Value.IsMonsterSafe,
            LandingMinMonsterDist: best.Value.MinMonsterDist,
            LandingNearbyEnemies: best.Value.NearbyEnemies,
            Distance: best.Value.StepDist,
            Reason: useRoll
                ? $"roll_escape:{triggerHazard.ShortName}(minMob={best.Value.MinMonsterDist:F1})"
                : $"walk_escape:{triggerHazard.ShortName}(minMob={best.Value.MinMonsterDist:F1})");
    }

    public static TacticalMovePlan PlanRangedKite(
        Vector2 playerGrid,
        Poe2Live.TerrainData? terrain,
        IReadOnlyList<GroundHazard> hazards,
        IReadOnlyList<Vector2> monsterPositions,
        Vector2? primaryTargetPos,
        CombatRangePolicy rangePolicy,
        CombatEvasionPolicy evasionPolicy,
        bool emergencyLowHp,
        bool canDodgeRoll)
    {
        if (monsterPositions.Count == 0)
            return new TacticalMovePlan(PositioningMoveKind.None, playerGrid, true, true, 999f, 0, 0f, "no_monsters");

        var currentMinMob = MinMonsterDist(playerGrid, monsterPositions);
        var awayDir = ComputeAwayFromMonstersDir(playerGrid, monsterPositions);
        var rollDist = Math.Clamp(evasionPolicy.DodgeRollDistance, 5f, 12f);
        ReadOnlySpan<float> stepDistances = [rollDist, 12f, 16f];

        var best = EvaluateCandidates(
            playerGrid,
            terrain,
            hazards,
            exitingHazardId: 0,
            monsterPositions,
            awayDir,
            stepDistances,
            safetyMargin: evasionPolicy.BaseHazardMargin,
            rangePolicy,
            evasionPolicy,
            requireExitHazards: true,
            primaryTargetPos: primaryTargetPos,
            currentMinMonsterDist: currentMinMob);

        if (best is null)
            return new TacticalMovePlan(PositioningMoveKind.NoSafeEscape, playerGrid, false, false, currentMinMob, CountMonstersWithin(playerGrid, monsterPositions, rangePolicy.MinLandingMonsterClearance), 0f, "kite_boxed_in");

        // Never kite into a spot that is strictly closer to monsters than where we already stand!
        if (rangePolicy.ForbidRollIntoMonsters && best.Value.MinMonsterDist < currentMinMob - 0.5f && best.Value.MinMonsterDist < rangePolicy.MinLandingMonsterClearance)
            return new TacticalMovePlan(PositioningMoveKind.NoSafeEscape, playerGrid, true, false, best.Value.MinMonsterDist, best.Value.NearbyEnemies, 0f, "refused_kite_into_pack");

        // Ranged builds walk-kite on normal spacing and reserve dodge roll for emergency low HP + safe landing
        var shouldRoll = canDodgeRoll
            && emergencyLowHp
            && (!rangePolicy.RollOnlyOnEmergencyOrHazard || emergencyLowHp)
            && (!rangePolicy.ForbidRollIntoMonsters || best.Value.IsMonsterSafe)
            && best.Value.MinMonsterDist >= currentMinMob;

        return new TacticalMovePlan(
            Kind: shouldRoll ? PositioningMoveKind.RollEscape : PositioningMoveKind.WalkKite,
            TargetGrid: best.Value.Point,
            IsHazardSafe: true,
            IsMonsterSafe: best.Value.IsMonsterSafe,
            LandingMinMonsterDist: best.Value.MinMonsterDist,
            LandingNearbyEnemies: best.Value.NearbyEnemies,
            Distance: best.Value.StepDist,
            Reason: shouldRoll
                ? $"emergency_roll_kite(mob:{currentMinMob:F1}->{best.Value.MinMonsterDist:F1})"
                : $"walk_kite(mob:{currentMinMob:F1}->{best.Value.MinMonsterDist:F1})");
    }

    public static TacticalMovePlan PlanSafeOrbitStrafe(
        Vector2 playerGrid,
        Poe2Live.TerrainData? terrain,
        IReadOnlyList<GroundHazard> hazards,
        IReadOnlyList<Vector2> monsterPositions,
        Vector2 bossPos,
        int orbitSign,
        CombatRangePolicy rangePolicy,
        CombatEvasionPolicy evasionPolicy)
    {
        var toBoss = bossPos - playerGrid;
        var len = toBoss.Length();
        if (len < 0.1f)
            return new TacticalMovePlan(PositioningMoveKind.None, playerGrid, true, true, 0f, monsterPositions.Count, 0f, "zero_dist");

        toBoss /= len;
        var perp = new Vector2(-toBoss.Y * orbitSign, toBoss.X * orbitSign);
        var desiredDir = len < rangePolicy.IdealBandMin
            ? Vector2.Normalize(perp - toBoss * 0.55f)
            : (len > rangePolicy.IdealBandMax ? Vector2.Normalize(perp + toBoss * 0.25f) : perp);

        ReadOnlySpan<float> stepDistances = [10f, 14f, 7f];
        var best = EvaluateCandidates(
            playerGrid,
            terrain,
            hazards,
            exitingHazardId: 0,
            monsterPositions,
            desiredDir,
            stepDistances,
            safetyMargin: evasionPolicy.BaseHazardMargin,
            rangePolicy,
            evasionPolicy,
            requireExitHazards: true,
            primaryTargetPos: bossPos,
            currentMinMonsterDist: MinMonsterDist(playerGrid, monsterPositions));

        if (best is null || (rangePolicy.ForbidRollIntoMonsters && !best.Value.IsMonsterSafe))
            return new TacticalMovePlan(PositioningMoveKind.None, playerGrid, false, false, MinMonsterDist(playerGrid, monsterPositions), 0, 0f, "orbit_blocked_by_pack_or_hazard");

        return new TacticalMovePlan(
            PositioningMoveKind.OrbitStrafe,
            best.Value.Point,
            IsHazardSafe: true,
            IsMonsterSafe: best.Value.IsMonsterSafe,
            LandingMinMonsterDist: best.Value.MinMonsterDist,
            LandingNearbyEnemies: best.Value.NearbyEnemies,
            Distance: best.Value.StepDist,
            Reason: $"safe_orbit(minMob={best.Value.MinMonsterDist:F1})");
    }

    private readonly record struct ScoredCandidate(
        Vector2 Point,
        float StepDist,
        float Score,
        bool IsMonsterSafe,
        float MinMonsterDist,
        int NearbyEnemies);

    private static ScoredCandidate? EvaluateCandidates(
        Vector2 playerGrid,
        Poe2Live.TerrainData? terrain,
        IReadOnlyList<GroundHazard> hazards,
        uint exitingHazardId,
        IReadOnlyList<Vector2> monsters,
        Vector2 preferredDir,
        ReadOnlySpan<float> stepDistances,
        float safetyMargin,
        CombatRangePolicy rangePolicy,
        CombatEvasionPolicy evasionPolicy,
        bool requireExitHazards,
        Vector2? primaryTargetPos = null,
        float currentMinMonsterDist = 999f)
    {
        const int AngleCount = 24;
        const float AngleStep = 2f * MathF.PI / AngleCount;
        ScoredCandidate? best = null;
        var minClearance = MathF.Max(4f, rangePolicy.MinLandingMonsterClearance);

        for (int sIdx = 0; sIdx < stepDistances.Length; sIdx++)
        {
            var stepDist = stepDistances[sIdx];
            if (stepDist <= 0.5f) continue;

            for (int a = 0; a < AngleCount; a++)
            {
                var angle = a * AngleStep;
                var dir = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                var cand = playerGrid + dir * stepDist;

                // Full segment path walkability + intermediate hazard + path-through-monster check
                var samples = Math.Max(4, (int)MathF.Ceiling(stepDist / 2f));
                var blocked = false;
                var pathHazardPenalty = 0f;
                var pathMonsterHits = 0;
                for (int k = 1; k <= samples; k++)
                {
                    var pt = playerGrid + dir * (stepDist * (k / (float)samples));
                    if (terrain is not null)
                    {
                        var gx = (int)MathF.Round(pt.X);
                        var gy = (int)MathF.Round(pt.Y);
                        if (!terrain.IsWalkable(gx, gy))
                        {
                            blocked = true;
                            break;
                        }
                    }

                    if (k < samples)
                    {
                        for (int hIdx = 0; hIdx < hazards.Count; hIdx++)
                        {
                            var h = hazards[hIdx];
                            if (h.EntityId == exitingHazardId) continue;
                            if (Vector2.Distance(pt, h.Grid) <= h.Radius + 1.0f)
                                pathHazardPenalty += 150f * h.ThreatWeight;
                        }

                        for (int mIdx = 0; mIdx < monsters.Count; mIdx++)
                        {
                            if (Vector2.Distance(pt, monsters[mIdx]) <= 5.5f)
                                pathMonsterHits++;
                        }
                    }
                }
                if (blocked) continue;

                // Check all hazards at landing point
                var minRawHazardClear = float.PositiveInfinity;
                var minMarginHazardClear = float.PositiveInfinity;
                var hazardScore = -pathHazardPenalty;
                for (int hIdx = 0; hIdx < hazards.Count; hIdx++)
                {
                    var h = hazards[hIdx];
                    var raw = Vector2.Distance(cand, h.Grid) - h.Radius;
                    var marg = raw - safetyMargin;
                    if (raw < minRawHazardClear) minRawHazardClear = raw;
                    if (marg < minMarginHazardClear) minMarginHazardClear = marg;
                    if (raw <= 0f) hazardScore -= 4000f * h.ThreatWeight;
                    else if (marg <= 0f) hazardScore -= 300f * h.ThreatWeight;
                }
                if (requireExitHazards && minRawHazardClear <= 0f)
                    continue;

                // Check monster cluster density & minimum distance at landing point
                var minMobDist = MinMonsterDist(cand, monsters);
                var nearbyCount = CountMonstersWithin(cand, monsters, minClearance);
                var isMonsterSafe = nearbyCount <= rangePolicy.MaxAcceptableLandingEnemies
                    && minMobDist >= minClearance
                    && pathMonsterHits == 0;

                var score = hazardScore;
                if (float.IsFinite(minMarginHazardClear))
                    score += MathF.Min(minMarginHazardClear, 22f) * 3.5f;

                // Strong monster-pack avoidance: prevent rolling/kiting into enemy clusters!
                if (minMobDist < minClearance)
                {
                    var deficit = minClearance - minMobDist;
                    score -= deficit * (rangePolicy.ForbidRollIntoMonsters ? evasionPolicy.MonsterDensityPenaltyWeight : 25f);
                }
                else
                {
                    score += MathF.Min(minMobDist - minClearance, 20f) * 6f;
                }

                if (nearbyCount > rangePolicy.MaxAcceptableLandingEnemies)
                    score -= (nearbyCount - rangePolicy.MaxAcceptableLandingEnemies) * (rangePolicy.ForbidRollIntoMonsters ? 1200f : 90f);

                if (pathMonsterHits > 0)
                    score -= pathMonsterHits * (rangePolicy.ForbidRollIntoMonsters ? 650f : 50f);

                // Bonus for strictly increasing distance from closest monster when under pressure
                if (currentMinMonsterDist < rangePolicy.PreferredMinRange && minMobDist > currentMinMonsterDist)
                    score += MathF.Min(minMobDist - currentMinMonsterDist, 16f) * 18f;

                // Keep ranged target within ideal shooting band [IdealBandMin..IdealBandMax] and LOS
                if (primaryTargetPos is { } tp)
                {
                    var targetDist = Vector2.Distance(cand, tp);
                    if (targetDist >= rangePolicy.IdealBandMin && targetDist <= rangePolicy.IdealBandMax)
                        score += 45f;
                    else if (targetDist > rangePolicy.PreferredMaxRange)
                        score -= (targetDist - rangePolicy.PreferredMaxRange) * 4f;
                    else if (targetDist < rangePolicy.PreferredMinRange)
                        score -= (rangePolicy.PreferredMinRange - targetDist) * 15f;

                    if (terrain is not null && !AStarPathfinder.HasLineOfSight(
                            terrain.Walkable, terrain.Width, terrain.Height,
                            (int)MathF.Round(cand.X), (int)MathF.Round(cand.Y),
                            (int)MathF.Round(tp.X), (int)MathF.Round(tp.Y)))
                    {
                        score -= 35f;
                    }
                }

                // Wall clearance bonus (avoid getting trapped in tight corners)
                if (terrain is not null)
                {
                    var wallClear = ComputeLocalOpenNeighbors(terrain, (int)MathF.Round(cand.X), (int)MathF.Round(cand.Y));
                    score += wallClear * evasionPolicy.WallClearanceWeight;
                }

                score += Vector2.Dot(dir, preferredDir) * 12f;

                if (best is null || score > best.Value.Score)
                    best = new ScoredCandidate(cand, stepDist, score, isMonsterSafe, minMobDist, nearbyCount);
            }
        }

        return best;
    }

    /// <summary>
    /// Plans a safe lateral/walkable sidestep when direct LOS to <paramref name="targetPos"/> is blocked
    /// by a pillar or corner wall, preserving safe ranged distance, monster clearance, and hazard avoidance.
    /// </summary>
    public static TacticalMovePlan PlanLosReposition(
        Vector2 playerGrid,
        Poe2Live.TerrainData? terrain,
        IReadOnlyList<GroundHazard> hazards,
        IReadOnlyList<Vector2> monsters,
        Vector2 targetPos,
        CombatRangePolicy rangePolicy,
        CombatEvasionPolicy evasionPolicy,
        int preferredSign = 1)
    {
        if (terrain is null)
            return new TacticalMovePlan(PositioningMoveKind.NoSafeEscape, playerGrid, false, false, 0f, 0, 0f, "no_terrain_for_los");

        var toTarget = targetPos - playerGrid;
        var dist = toTarget.Length();
        var dir = dist > 0.1f ? toTarget / dist : Vector2.UnitX;
        var perp = new Vector2(-dir.Y, dir.X) * (preferredSign >= 0 ? 1f : -1f);

        // Search progressively wider lateral & angled offsets (6..24 cells) that achieve clean LOS to target
        ReadOnlySpan<float> stepDistances = [8f, 12f, 16f, 20f, 24f];
        const int AngleCount = 24;
        const float AngleStep = 2f * MathF.PI / AngleCount;
        ScoredCandidate? bestLos = null;
        var minClearance = MathF.Max(4f, rangePolicy.MinLandingMonsterClearance);

        for (int sIdx = 0; sIdx < stepDistances.Length; sIdx++)
        {
            var step = stepDistances[sIdx];
            for (int a = 0; a < AngleCount; a++)
            {
                var ang = a * AngleStep;
                var d = new Vector2(MathF.Cos(ang), MathF.Sin(ang));
                var cand = playerGrid + d * step;

                // Full walkability along segment
                var samples = Math.Max(4, (int)MathF.Ceiling(step / 2f));
                var blocked = false;
                for (int k = 1; k <= samples; k++)
                {
                    var pt = playerGrid + d * (step * (k / (float)samples));
                    if (!terrain.IsWalkable((int)MathF.Round(pt.X), (int)MathF.Round(pt.Y)))
                    {
                        blocked = true;
                        break;
                    }
                }
                if (blocked) continue;

                // Must have unobstructed LOS to target from landing point!
                if (!AStarPathfinder.HasLineOfSight(
                        terrain.Walkable, terrain.Width, terrain.Height,
                        (int)MathF.Round(cand.X), (int)MathF.Round(cand.Y),
                        (int)MathF.Round(targetPos.X), (int)MathF.Round(targetPos.Y)))
                    continue;

                // Must NOT land in hazard
                var inHazard = false;
                for (int hIdx = 0; hIdx < hazards.Count; hIdx++)
                {
                    if (Vector2.Distance(cand, hazards[hIdx].Grid) <= hazards[hIdx].Radius + evasionPolicy.BaseHazardMargin)
                    {
                        inHazard = true;
                        break;
                    }
                }
                if (inHazard) continue;

                var minMobDist = MinMonsterDist(cand, monsters);
                var nearbyCount = CountMonstersWithin(cand, monsters, minClearance);
                var isMonsterSafe = nearbyCount <= rangePolicy.MaxAcceptableLandingEnemies && minMobDist >= minClearance;
                var newTargetDist = Vector2.Distance(cand, targetPos);

                var score = 200f - step * 4.5f; // prefer shortest clean sidestep
                if (newTargetDist >= rangePolicy.PreferredMinRange && newTargetDist <= rangePolicy.PreferredMaxRange)
                    score += 80f;
                else if (newTargetDist < rangePolicy.PreferredMinRange)
                    score -= (rangePolicy.PreferredMinRange - newTargetDist) * 20f;
                else
                    score -= (newTargetDist - rangePolicy.PreferredMaxRange) * 8f;

                if (!isMonsterSafe && rangePolicy.ForbidRollIntoMonsters)
                    score -= 600f;
                score += Vector2.Dot(d, perp) * 18f;

                if (bestLos is null || score > bestLos.Value.Score)
                    bestLos = new ScoredCandidate(cand, step, score, isMonsterSafe, minMobDist, nearbyCount);
            }
        }

        if (bestLos is { } b)
        {
            return new TacticalMovePlan(
                PositioningMoveKind.WalkKite, b.Point, true, b.IsMonsterSafe, b.MinMonsterDist, b.NearbyEnemies, b.StepDist,
                $"los_reposition(step={b.StepDist:F0},minMob={b.MinMonsterDist:F1})");
        }

        return new TacticalMovePlan(PositioningMoveKind.NoSafeEscape, playerGrid, false, false, 0f, 0, 0f, "no_los_reposition_found");
    }

    private static Vector2 ComputeAwayFromMonstersDir(Vector2 player, IReadOnlyList<Vector2> monsters)
    {
        var away = Vector2.Zero;
        for (int i = 0; i < monsters.Count; i++)
        {
            var delta = player - monsters[i];
            var len = delta.Length();
            if (len > 0.05f)
                away += (delta / len) * (1f / MathF.Max(3f, len));
        }
        return away.LengthSquared() > 1e-4f ? Vector2.Normalize(away) : Vector2.UnitX;
    }

    private static float MinMonsterDist(Vector2 point, IReadOnlyList<Vector2> monsters)
    {
        var min = float.PositiveInfinity;
        for (int i = 0; i < monsters.Count; i++)
        {
            var d = Vector2.Distance(point, monsters[i]);
            if (d < min) min = d;
        }
        return float.IsFinite(min) ? min : 999f;
    }

    private static int CountMonstersWithin(Vector2 point, IReadOnlyList<Vector2> monsters, float radius)
    {
        var rSq = radius * radius;
        var count = 0;
        for (int i = 0; i < monsters.Count; i++)
        {
            if (Vector2.DistanceSquared(point, monsters[i]) <= rSq)
                count++;
        }
        return count;
    }

    private static int ComputeLocalOpenNeighbors(Poe2Live.TerrainData t, int x, int y)
    {
        int open = 0;
        ReadOnlySpan<(int Dx, int Dy)> dirs = [(3, 0), (-3, 0), (0, 3), (0, -3), (3, 3), (-3, 3), (3, -3), (-3, -3)];
        for (int i = 0; i < dirs.Length; i++)
        {
            if (t.IsWalkable(x + dirs[i].Dx, y + dirs[i].Dy)) open++;
        }
        return open;
    }
}
