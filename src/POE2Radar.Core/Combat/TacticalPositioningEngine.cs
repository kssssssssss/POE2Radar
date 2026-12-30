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
/// Context-steering, multi-shape hazard, Velocity Obstacle, and monster-pack-aware tactical movement planner.
/// Guarantees ranged archetypes never dodge-roll blindly into enemy clusters or walls,
/// chooses TTC-tiered walk-out vs i-frame roll escapes, and avoids clicking onto interactable keepout zones.
/// </summary>
public static class TacticalPositioningEngine
{
    private const int ContextSlotCount = 24;
    private const float ContextAngleStep = 2f * MathF.PI / ContextSlotCount;
    private const float KeepoutRadiusCells = 8.5f;
    private const float KeepoutPenaltyWeight = 145f;
    private const float CliffHardRadiusCells = 42f;
    private const float CliffSoftRadiusCells = 50f;

    public static bool IsInsideAnyHazard(Vector2 point, IReadOnlyList<GroundHazard> hazards, float margin = 0f)
    {
        for (int i = 0; i < hazards.Count; i++)
        {
            if (WorldModel.IsPointInsideHazard(point, hazards[i], margin))
                return true;
        }
        return false;
    }

    public static float ComputeSafetyScore(
        Vector2 point,
        Poe2Live.TerrainData? terrain,
        IReadOnlyList<GroundHazard> hazards,
        IReadOnlyList<Vector2> monsterPositions,
        CombatRangePolicy rangePolicy,
        CombatEvasionPolicy evasionPolicy,
        IReadOnlyList<Vector2>? keepoutPoints = null)
    {
        if (terrain is not null && !terrain.IsWalkable((int)MathF.Round(point.X), (int)MathF.Round(point.Y)))
            return -10000f;

        var safetyMargin = Math.Clamp(evasionPolicy.BaseHazardMargin, 1.5f, evasionPolicy.MaxHazardMargin);
        var minClearance = MathF.Max(4f, rangePolicy.MinLandingMonsterClearance);
        var score = 0f;
        var minMarginClear = float.PositiveInfinity;

        for (int i = 0; i < hazards.Count; i++)
        {
            var h = hazards[i];
            var raw = WorldModel.ComputeHazardClearance(point, h);
            var marg = raw - safetyMargin;
            if (marg < minMarginClear) minMarginClear = marg;
            if (raw <= 0f)
                score -= 4000f * h.ThreatWeight;
            else if (marg <= 0f)
                score -= 300f * h.ThreatWeight;
        }

        if (float.IsFinite(minMarginClear))
            score += MathF.Min(minMarginClear, 22f) * 3.5f;

        var minMobDist = MinMonsterDist(point, monsterPositions);
        var nearbyCount = CountMonstersWithin(point, monsterPositions, minClearance);
        if (minMobDist < minClearance)
            score -= (minClearance - minMobDist) * (rangePolicy.ForbidRollIntoMonsters ? evasionPolicy.MonsterDensityPenaltyWeight : 25f);
        else
            score += MathF.Min(minMobDist - minClearance, 20f) * 6f;

        if (rangePolicy.ForbidRollIntoMonsters && minMobDist < 8f)
            score -= (8f - minMobDist) * 260f;

        if (nearbyCount > rangePolicy.MaxAcceptableLandingEnemies)
            score -= (nearbyCount - rangePolicy.MaxAcceptableLandingEnemies) * (rangePolicy.ForbidRollIntoMonsters ? 1200f : 90f);

        if (keepoutPoints is { Count: > 0 })
        {
            for (int k = 0; k < keepoutPoints.Count; k++)
            {
                var kpDist = Vector2.Distance(point, keepoutPoints[k]);
                if (kpDist < KeepoutRadiusCells)
                    score -= (KeepoutRadiusCells - kpDist) * KeepoutPenaltyWeight;
            }
        }

        if (terrain is not null)
        {
            var openness = ComputeOpenSpaceScore(terrain, point);
            score += openness * (evasionPolicy.WallClearanceWeight * 16f);
            if (openness < 0.65f)
                score -= (0.65f - openness) * 420f;
            if (openness < 0.42f)
                score -= (0.42f - openness) * 950f;
        }

        return score;
    }

    public static TacticalMovePlan PlanHazardEscape(
        Vector2 playerGrid,
        Poe2Live.TerrainData? terrain,
        IReadOnlyList<GroundHazard> hazards,
        GroundHazard triggerHazard,
        IReadOnlyList<Vector2> monsterPositions,
        CombatRangePolicy rangePolicy,
        CombatEvasionPolicy evasionPolicy,
        bool canDodgeRoll,
        bool checkRollLanding = false,
        IReadOnlyList<Vector2>? keepoutPoints = null,
        Vector2? bossAnchorPos = null,
        bool forceRollEscalation = false,
        IReadOnlyList<Vector2>? unpulledMobPositions = null,
        Vector2? arenaOriginPos = null,
        int preferredOrbitSign = 1,
        Vector2? safeZoneTarget = null,
        BossSafeArenaMap? safeArenaMap = null,
        IReadOnlyList<Vector2>? cliffHazardPoints = null)
    {
        var safetyMargin = Math.Clamp(evasionPolicy.BaseHazardMargin, 1.5f, evasionPolicy.MaxHazardMargin);
        var rollDist = Math.Clamp(evasionPolicy.DodgeRollDistance, 5f, 12f);
        var currentMinMob = MinMonsterDist(playerGrid, monsterPositions);
        var isStaticGroundTrigger = IsStaticGroundFireHazard(triggerHazard);
        // Never waste Dodge Roll on Azarian's static perimeter wall edges (especially unlit virtual walls):
        // reserve Space roll 100% for incoming Flame Fans, Slam Lines, and Melee Spin!
        if (string.Equals(triggerHazard.ShortName, "ForsakenSonBurningWallEdge", StringComparison.OrdinalIgnoreCase))
            canDodgeRoll = false;
        ReadOnlySpan<float> stepDistances = isStaticGroundTrigger
            ? [rollDist, 12f, 16f, 22f, 28f]
            : [rollDist, 12f, 16f, 22f];

        var isGroundTrail = triggerHazard.ShortName.Contains("FireWake", StringComparison.OrdinalIgnoreCase)
            || triggerHazard.ShortName.Contains("ForsakenSonFlameWall", StringComparison.OrdinalIgnoreCase);
        var isFeetTargetedCircle = !isGroundTrail
            && triggerHazard.Shape == HazardShapeKind.Circle
            && triggerHazard.Radius <= 12.5f
            && Vector2.Distance(playerGrid, triggerHazard.Grid) <= 4.5f
            && arenaOriginPos.HasValue
            && Vector2.Distance(playerGrid, arenaOriginPos.Value) > 24f;
        var isActiveLineThreat = !isStaticGroundTrigger
            && (triggerHazard.Shape == HazardShapeKind.Line
                || (triggerHazard.Shape == HazardShapeKind.Cone && triggerHazard.Length > 45f));
        var awayDir = ComputePreferredEscapeDir(
            playerGrid, triggerHazard, monsterPositions, bossAnchorPos, terrain, arenaOriginPos, preferredOrbitSign, hazards);
        var prefWeight = isActiveLineThreat
            ? 46f
            : (triggerHazard.Shape == HazardShapeKind.Cone
                ? 36f
                : (isGroundTrail ? 42f : (isFeetTargetedCircle ? 38f : 12f)));

        // A roll has fixed travel. A safe walking target 16 cells away can still leave
        // an 8-cell roll inside an incoming attack. Test the actual landing first when requested.
        var best = EvaluateContextSteering(
            playerGrid,
            terrain,
            hazards,
            triggerHazard.EntityId,
            monsterPositions,
            awayDir,
            checkRollLanding && canDodgeRoll ? stepDistances[..1] : stepDistances,
            safetyMargin,
            rangePolicy,
            evasionPolicy,
            requireExitHazards: true,
            currentMinMonsterDist: currentMinMob,
            keepoutPoints: keepoutPoints,
            preferredDirWeight: prefWeight,
            penalizeCollinearRetreat: (isFeetTargetedCircle || isActiveLineThreat) && bossAnchorPos.HasValue,
            primaryTargetPos: (isFeetTargetedCircle || isActiveLineThreat) ? bossAnchorPos : null,
            bossAnchorPos: bossAnchorPos,
            unpulledMobPositions: unpulledMobPositions,
            arenaOriginPos: arenaOriginPos,
            safeZoneTarget: safeZoneTarget,
            safeArenaMap: safeArenaMap,
            cliffHazardPoints: cliffHazardPoints);

        if (checkRollLanding && canDodgeRoll && (best == null || !best.Value.IsMonsterSafe))
        {
            if (!forceRollEscalation)
                canDodgeRoll = false;
            best = EvaluateContextSteering(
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
                requireExitHazards: true,
                currentMinMonsterDist: currentMinMob,
                keepoutPoints: keepoutPoints,
                preferredDirWeight: prefWeight,
                penalizeCollinearRetreat: (isFeetTargetedCircle || isActiveLineThreat) && bossAnchorPos.HasValue,
                primaryTargetPos: (isFeetTargetedCircle || isActiveLineThreat) ? bossAnchorPos : null,
                bossAnchorPos: bossAnchorPos,
                unpulledMobPositions: unpulledMobPositions,
                arenaOriginPos: arenaOriginPos,
                safeZoneTarget: safeZoneTarget,
                safeArenaMap: safeArenaMap,
                cliffHazardPoints: cliffHazardPoints);
        }

        if (best is null)
        {
            // Gradient-descent & corner-alcove escape fallback: when pinned inside a large hazard circle
            // or a 3-sided arena alcove whose only exit passes near the Boss (e.g. Asinia corner trap at
            // (862.5,287.5) under 8 Soul Mortars), relax ForbidRollIntoMonsters and include a shorter 6-cell
            // step so the character breaks out of the alcove instead of freezing motionless until death!
            var curTriggerClearance = WorldModel.ComputeHazardClearance(playerGrid, triggerHazard);
            ReadOnlySpan<float> fallbackSteps = [6f, rollDist, 12f, 16f, 22f];
            var cornerEscapeRange = new CombatRangePolicy
            {
                EngageRadius = rangePolicy.EngageRadius,
                PreferredMinRange = rangePolicy.PreferredMinRange,
                IdealBandMin = rangePolicy.IdealBandMin,
                IdealBandMax = rangePolicy.IdealBandMax,
                PreferredMaxRange = rangePolicy.PreferredMaxRange,
                ForbidRollIntoMonsters = false,
                MinLandingMonsterClearance = MathF.Min(rangePolicy.MinLandingMonsterClearance, 3.5f),
                MaxAcceptableLandingEnemies = Math.Max(rangePolicy.MaxAcceptableLandingEnemies, 2),
                RollOnlyOnEmergencyOrHazard = rangePolicy.RollOnlyOnEmergencyOrHazard,
                KiteHpPct = rangePolicy.KiteHpPct,
                KiteCooldownMs = rangePolicy.KiteCooldownMs,
            };
            var partial = EvaluateContextSteering(
                playerGrid,
                terrain,
                hazards,
                triggerHazard.EntityId,
                monsterPositions,
                awayDir,
                fallbackSteps,
                safetyMargin: 0.5f,
                cornerEscapeRange,
                evasionPolicy,
                requireExitHazards: false,
                currentMinMonsterDist: currentMinMob,
                keepoutPoints: keepoutPoints,
                preferredDirWeight: 28f,
                bossAnchorPos: bossAnchorPos,
                unpulledMobPositions: unpulledMobPositions,
                arenaOriginPos: arenaOriginPos,
                enforceBossSweptKeepout: false,
                safeArenaMap: safeArenaMap,
                cliffHazardPoints: cliffHazardPoints);

            if (partial is { } p
                && Vector2.Distance(p.Point, playerGrid) >= 3.0f
                && WorldModel.ComputeHazardClearance(p.Point, triggerHazard) >= curTriggerClearance + 1.5f)
            {
                best = p;
            }
            else
            {
                return new TacticalMovePlan(PositioningMoveKind.NoSafeEscape, playerGrid, false, false, MinMonsterDist(playerGrid, monsterPositions), CountMonstersWithin(playerGrid, monsterPositions, rangePolicy.MinLandingMonsterClearance), 0f, "no_safe_hazard_exit");
            }
        }

        // TTC-tiered decision:
        // Compute tightest Time-To-Impact and worst walk-exit time across all threatening hazards.
        // Static ground fire / burning borders are walked around calmly; reserve Space roll strictly
        // for fast projectiles, Boss charges, imminent detonations, or genuine stall/body-block breakouts.
        var minTtcMs = float.PositiveInfinity;
        var maxWalkExitMs = 0f;
        var anyThreat = false;
        var anyUrgentNonStaticThreat = false;
        var hasFastLineChargeThreat = false;

        for (int i = 0; i < hazards.Count; i++)
        {
            var h = hazards[i];
            if (WorldModel.ComputeHazardClearance(playerGrid, h) > safetyMargin)
                continue;
            anyThreat = true;
            var isStatic = IsStaticGroundFireHazard(h);
            var ttc = isStatic ? MathF.Max(ResolveEffectiveTtcMs(h), 900f) : ResolveEffectiveTtcMs(h);
            var exitMs = WorldModel.ComputeHazardExitTimeMs(playerGrid, h, moveSpeedCellsPerSec: 26f, safetyMarginCells: 2.5f);
            if (ttc < minTtcMs) minTtcMs = ttc;
            if (exitMs > maxWalkExitMs) maxWalkExitMs = exitMs;
            if (!isStatic)
            {
                anyUrgentNonStaticThreat = true;
                var isUrgentLineOrFast = (h.Velocity.LengthSquared() >= 300f && ttc <= 1050f)
                    || (h.Shape == HazardShapeKind.Line && (h.IsFromActorAction ? ttc <= 480f : ttc <= 380f));
                if (isUrgentLineOrFast)
                    hasFastLineChargeThreat = true;
            }
        }

        if (!anyThreat)
        {
            minTtcMs = isStaticGroundTrigger ? MathF.Max(ResolveEffectiveTtcMs(triggerHazard), 900f) : ResolveEffectiveTtcMs(triggerHazard);
            maxWalkExitMs = WorldModel.ComputeHazardExitTimeMs(playerGrid, triggerHazard, moveSpeedCellsPerSec: 26f, safetyMarginCells: 2.5f);
            anyUrgentNonStaticThreat = !isStaticGroundTrigger;
        }

        var triggerEffTtc = ResolveEffectiveTtcMs(triggerHazard);
        var isFastLineCharge = hasFastLineChargeThreat
            || (!isStaticGroundTrigger
                && ((triggerHazard.Velocity.LengthSquared() >= 300f && triggerEffTtc <= 1050f)
                    || (triggerHazard.Shape == HazardShapeKind.Line && (triggerHazard.IsFromActorAction ? triggerEffTtc <= 480f : triggerEffTtc <= 380f))));

        var curBossDistForRoll = bossAnchorPos is { } bAnchRoll
            ? Vector2.Distance(playerGrid, bAnchRoll)
            : float.PositiveInfinity;
        var isBodyBlockedByNonBossAdds = currentMinMob <= 7.5f
            && (bossAnchorPos is not null
                ? curBossDistForRoll >= 10f
                : CountMonstersWithin(playerGrid, monsterPositions, 7.5f) >= 2);

        var walkOutAmple = !anyUrgentNonStaticThreat
            || (minTtcMs > maxWalkExitMs + 140f && minTtcMs > 430f);
        // Control Effort Cost: never burn a Dodge Roll on static floor fire, a tiny edge graze (exitMs <= 35ms),
        // or a burst with ample walk-out time; roll ONLY on genuine imminent Boss bursts / projectiles.
        var isHighThreatImminent = anyUrgentNonStaticThreat && triggerHazard.ThreatWeight >= 3.2f && minTtcMs <= 260f && maxWalkExitMs > 35f;
        if (!isFastLineCharge && !isHighThreatImminent && maxWalkExitMs <= 80f && minTtcMs > maxWalkExitMs + 45f
            && (triggerHazard.ThreatWeight < 3.2f || maxWalkExitMs <= 35f))
            walkOutAmple = true;
        var ttcUrgent = anyUrgentNonStaticThreat && (minTtcMs <= 430f || maxWalkExitMs + 130f >= minTtcMs || isHighThreatImminent);
        if (isHighThreatImminent)
            walkOutAmple = false;
        if (isFastLineCharge && minTtcMs <= 1050f)
        {
            walkOutAmple = false;
            ttcUrgent = true;
        }
        // Escalate to Space roll when walk_escape stalled (moved < 1.5) or pinned by small body-blocking adds.
        if (forceRollEscalation || (isBodyBlockedByNonBossAdds && (maxWalkExitMs >= minTtcMs || minTtcMs <= 260f)))
        {
            walkOutAmple = false;
            ttcUrgent = true;
        }

        var curTriggerClearanceForRoll = WorldModel.ComputeHazardClearance(playerGrid, triggerHazard);
        var inHazardStalled = forceRollEscalation && curTriggerClearanceForRoll <= 0f;
        var allowAdjacentAddPhasing = isBodyBlockedByNonBossAdds
            || inHazardStalled
            || (forceRollEscalation && currentMinMob <= 10.5f && curBossDistForRoll >= 8.0f);

        // Swept-Segment CCD + Multi-Monster Pack Density Hard Mask on the actual fixed-distance roll path
        // so rolling toward a far safe point never plunges underneath the Boss or into a denser monster pack.
        // When body-blocked by adjacent non-Boss adds (<= 7.5 cells), allow Space roll to phase past those
        // immediate blockers into open ground while STILL strictly enforcing Boss swept CCD & pack-density caps.
        var rollPathClear = true;
        var curPackCount = CountMonstersWithin(playerGrid, monsterPositions, 10f);
        var rollEndPackCount = curPackCount;
        var rollEndMinMob = best.Value.MinMonsterDist;
        if (rangePolicy.ForbidRollIntoMonsters && monsterPositions.Count > 0)
        {
            var moveVec = best.Value.Point - playerGrid;
            var moveLen = moveVec.Length();
            if (moveLen > 0.5f)
            {
                var rollEnd = playerGrid + (moveVec / moveLen) * MathF.Min(rollDist, moveLen);
                rollEndPackCount = CountMonstersWithin(rollEnd, monsterPositions, 10f);
                rollEndMinMob = MinMonsterDist(rollEnd, monsterPositions);

                if (rollEndPackCount >= 2 && rollEndPackCount > curPackCount + (inHazardStalled ? 1 : 0))
                {
                    rollPathClear = false;
                }
                else if (allowAdjacentAddPhasing)
                {
                    // Strictly forbid sweeping through Boss personal body
                    if (bossAnchorPos is { } bossBody)
                    {
                        var bossSwept = ComputeSweptMinMonsterDist(playerGrid, rollEnd, [bossBody]);
                        var bossFloor = inHazardStalled ? 4.5f : MathF.Min(7.5f, MathF.Max(4.5f, curBossDistForRoll - 0.5f));
                        if (bossSwept < bossFloor)
                            rollPathClear = false;
                    }
                    // Strictly forbid sweeping into non-adjacent monsters (> 7.5 cells from start) ahead of us
                    if (rollPathClear)
                    {
                        var sweptFarMob = ComputeSweptMinNonAdjacentMonsterDist(playerGrid, rollEnd, monsterPositions, adjacentRadius: 7.5f);
                        var farMobFloor = inHazardStalled ? 2.5f : (forceRollEscalation ? 4.8f : 6.0f);
                        if (sweptFarMob < farMobFloor)
                            rollPathClear = false;
                    }
                    // Must actually gain meaningful clearance at roll landing (relaxed when pinned inside a hazard and stalled)
                    var minClearReq = inHazardStalled
                        ? 2.5f
                        : (forceRollEscalation
                            ? MathF.Max(6.0f, currentMinMob + 1.0f)
                            : MathF.Max(7.0f, currentMinMob + 1.5f));
                    if (rollPathClear && rollEndMinMob < minClearReq)
                        rollPathClear = false;
                }
                else
                {
                    var sweptMinMob = ComputeSweptMinMonsterDist(playerGrid, rollEnd, monsterPositions);
                    var rollMinFloor = MathF.Min(7.5f, MathF.Max(4.5f, currentMinMob - 0.5f));
                    if (sweptMinMob < rollMinFloor)
                        rollPathClear = false;
                }

                // Hard anti-suicide-roll guard: NEVER let a ranged Space roll close distance into an active Boss's
                // melee/slam envelope (e.g. rolling from d=28 straight down to d=14 under the Boss's feet!).
                if (rollPathClear
                    && bossAnchorPos is { } hardBossPos
                    && rangePolicy.PreferredMinRange >= 20f)
                {
                    var rollEndBossDist = Vector2.Distance(rollEnd, hardBossPos);
                    var bossCloseFloor = MathF.Max(rangePolicy.PreferredMinRange * 0.72f, 20f);
                    if (curBossDistForRoll >= 14f
                        && rollEndBossDist < curBossDistForRoll - 1.5f
                        && rollEndBossDist < bossCloseFloor)
                    {
                        rollPathClear = false;
                    }
                }
            }
        }

        var bodyBlockSafeLanding = allowAdjacentAddPhasing
            && rollPathClear
            && ((inHazardStalled && best.Value.MinMonsterDist >= 2.5f && rollEndPackCount <= curPackCount + 1)
                || (best.Value.MinMonsterDist >= 8f
                    && best.Value.MinMonsterDist >= currentMinMob + 2.0f
                    && rollEndPackCount <= curPackCount));

        var rollMonsterAllowed = !rangePolicy.ForbidRollIntoMonsters
            || ((best.Value.IsMonsterSafe || bodyBlockSafeLanding)
                && best.Value.MinMonsterDist >= (inHazardStalled ? 2.5f : 8f)
                && rollPathClear);

        var useRoll = canDodgeRoll && rollMonsterAllowed && !walkOutAmple && ttcUrgent;

        return new TacticalMovePlan(
            Kind: useRoll ? PositioningMoveKind.RollEscape : PositioningMoveKind.WalkKite,
            TargetGrid: best.Value.Point,
            IsHazardSafe: true,
            IsMonsterSafe: best.Value.IsMonsterSafe,
            LandingMinMonsterDist: best.Value.MinMonsterDist,
            LandingNearbyEnemies: best.Value.NearbyEnemies,
            Distance: best.Value.StepDist,
            Reason: useRoll
                ? $"roll_escape:{triggerHazard.ShortName}(ttc={minTtcMs:F0}ms,exit={maxWalkExitMs:F0}ms,minMob={best.Value.MinMonsterDist:F1},to={best.Value.Point.X:F0},{best.Value.Point.Y:F0})"
                : $"walk_escape:{triggerHazard.ShortName}(ttc={minTtcMs:F0}ms,exit={maxWalkExitMs:F0}ms,minMob={best.Value.MinMonsterDist:F1},to={best.Value.Point.X:F0},{best.Value.Point.Y:F0})");
    }

    public static TacticalMovePlan PlanRangedKite(
        Vector2 playerGrid,
        Poe2Live.TerrainData? terrain,
        IReadOnlyList<GroundHazard> hazards,
        IReadOnlyList<Vector2> monsterPositions,
        Vector2? primaryTargetPos,
        CombatRangePolicy rangePolicy,
        CombatEvasionPolicy evasionPolicy,
        bool emergencyLowHp = false,
        bool canDodgeRoll = false,
        IReadOnlyList<Vector2>? keepoutPoints = null,
        int kiteOrbitSign = 1,
        Vector2? bossAnchorPos = null,
        IReadOnlyList<Vector2>? unpulledMobPositions = null,
        Vector2? arenaOriginPos = null,
        Vector2? safeZoneTarget = null,
        BossSafeArenaMap? safeArenaMap = null,
        IReadOnlyList<Vector2>? cliffHazardPoints = null)
    {
        if (monsterPositions.Count == 0)
            return new TacticalMovePlan(PositioningMoveKind.None, playerGrid, true, true, 999f, 0, 0f, "no_monsters");

        var currentMinMob = MinMonsterDist(playerGrid, monsterPositions);
        var rollDist = Math.Clamp(evasionPolicy.DodgeRollDistance, 5f, 12f);
        ReadOnlySpan<float> stepDistances = [rollDist, 12f, 16f];
        var farFromBossAnchor = bossAnchorPos is { } farAnchor && Vector2.Distance(playerGrid, farAnchor) > 70f;
        var toBossAnchor = farFromBossAnchor && bossAnchorPos is { } bAnch && Vector2.DistanceSquared(bAnch, playerGrid) > 0.25f
            ? Vector2.Normalize(bAnch - playerGrid)
            : Vector2.Zero;
        var hasSafeZone = safeZoneTarget is { } szTarget && Vector2.DistanceSquared(szTarget, playerGrid) > 25f;
        var safeZoneDir = hasSafeZone ? Vector2.Normalize(safeZoneTarget!.Value - playerGrid) : Vector2.Zero;

        ScoredCandidate? best = null;
        if (primaryTargetPos is { } bossPt && rangePolicy.PreferredMinRange >= 18f)
        {
            var toPlayer = playerGrid - bossPt;
            var curBossDist = toPlayer.Length();
            if (curBossDist > 0.5f)
            {
                var awayFromBoss = toPlayer / curBossDist;
                var initialSign = kiteOrbitSign >= 0 ? 1 : -1;
                if (hasSafeZone)
                {
                    var perpPos = new Vector2(-awayFromBoss.Y, awayFromBoss.X);
                    var perpNeg = new Vector2(awayFromBoss.Y, -awayFromBoss.X);
                    initialSign = Vector2.Dot(perpPos, safeZoneDir) >= Vector2.Dot(perpNeg, safeZoneDir) ? 1 : -1;
                }
                else if (farFromBossAnchor)
                {
                    var perpPos = new Vector2(-awayFromBoss.Y, awayFromBoss.X);
                    var perpNeg = new Vector2(awayFromBoss.Y, -awayFromBoss.X);
                    initialSign = Vector2.Dot(perpPos, toBossAnchor) >= Vector2.Dot(perpNeg, toBossAnchor) ? 1 : -1;
                }
                ReadOnlySpan<int> candidateSigns = [initialSign, -initialSign];
                ScoredCandidate? fallbackUnsafe = null;

                for (int i = 0; i < candidateSigns.Length; i++)
                {
                    var sign = candidateSigns[i];
                    var perp = new Vector2(-awayFromBoss.Y * sign, awayFromBoss.X * sign);
                    Vector2 desiredDir;
                    if (hasSafeZone)
                    {
                        // Global Memory Safe Action Zone guidance: flow tangentially into the cleanest, widest-open
                        // part of the Boss arena instead of backing straight radially into a corner or Sunder beam!
                        var blended = safeZoneDir * 0.72f + perp * 0.28f + (curBossDist < rangePolicy.PreferredMinRange * 0.75f ? awayFromBoss * 0.25f : Vector2.Zero);
                        desiredDir = blended.LengthSquared() > 1e-4f ? Vector2.Normalize(blended) : safeZoneDir;
                    }
                    else if (farFromBossAnchor && bossAnchorPos is { } bAnchorPt && Vector2.Distance(bossPt, bAnchorPt) > 8f)
                    {
                        // Kiting a wild add while far (>70 cells) from Boss arena: steer tangentially / back toward Boss arena!
                        var blended = perp * 0.72f + toBossAnchor * 0.65f;
                        desiredDir = blended.LengthSquared() > 1e-4f ? Vector2.Normalize(blended) : perp;
                    }
                    else
                    {
                        desiredDir = curBossDist < rangePolicy.PreferredMinRange * 0.78f
                            ? Vector2.Normalize(perp * 0.78f + awayFromBoss * 0.62f)
                            : Vector2.Normalize(perp * 0.90f + awayFromBoss * 0.44f);
                    }

                    var cand = EvaluateContextSteering(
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
                        primaryTargetPos: primaryTargetPos,
                        currentMinMonsterDist: currentMinMob,
                        keepoutPoints: keepoutPoints,
                        preferRetreatFromMonsters: true,
                        preferredDirWeight: 42f,
                        penalizeCollinearRetreat: true,
                        bossAnchorPos: bossAnchorPos,
                        unpulledMobPositions: unpulledMobPositions,
                        arenaOriginPos: arenaOriginPos,
                        safeZoneTarget: safeZoneTarget,
                        safeArenaMap: safeArenaMap,
                        cliffHazardPoints: cliffHazardPoints);

                    if (cand is not { } c)
                        continue;

                    if (IsKiteCandidateSafe(c, playerGrid, currentMinMob, primaryTargetPos, rangePolicy))
                    {
                        var moveVec = c.Point - playerGrid;
                        var moveLen = moveVec.Length();
                        var nonCollinear = moveLen > 0.1f
                            && MathF.Abs(Vector2.Dot(moveVec / moveLen, awayFromBoss)) < 0.85f;
                        if (best is null || c.Score > best.Value.Score)
                            best = c;
                        if (c.IsMonsterSafe && nonCollinear)
                            break;
                    }
                    else
                    {
                        fallbackUnsafe ??= c;
                    }
                }

                best ??= fallbackUnsafe;
            }
            else
            {
                var awayDir = farFromBossAnchor
                    ? toBossAnchor
                    : ComputeAwayFromMonstersDir(playerGrid, monsterPositions);
                best = EvaluateContextSteering(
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
                    currentMinMonsterDist: currentMinMob,
                    keepoutPoints: keepoutPoints,
                    preferRetreatFromMonsters: true,
                    bossAnchorPos: bossAnchorPos,
                    unpulledMobPositions: unpulledMobPositions,
                    arenaOriginPos: arenaOriginPos,
                    cliffHazardPoints: cliffHazardPoints);
            }
        }
        else
        {
            var awayDir = farFromBossAnchor
                ? ComputeTangentialOrInwardKiteDir(playerGrid, monsterPositions, toBossAnchor)
                : ComputeAwayFromMonstersDir(playerGrid, monsterPositions);
            best = EvaluateContextSteering(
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
                currentMinMonsterDist: currentMinMob,
                keepoutPoints: keepoutPoints,
                preferRetreatFromMonsters: true,
                bossAnchorPos: bossAnchorPos,
                unpulledMobPositions: unpulledMobPositions,
                arenaOriginPos: arenaOriginPos,
                cliffHazardPoints: cliffHazardPoints);
        }

        if (best is null)
            return new TacticalMovePlan(PositioningMoveKind.NoSafeEscape, playerGrid, false, false, currentMinMob, CountMonstersWithin(playerGrid, monsterPositions, rangePolicy.MinLandingMonsterClearance), 0f, "kite_boxed_in");

        // Control Barrier / Hard Safety Filter:
        // 1) Never return a kite destination that moves strictly closer to the nearest hostile monster
        if ((rangePolicy.PreferredMinRange >= 18f && best.Value.MinMonsterDist < currentMinMob - 0.25f)
            || (currentMinMob < rangePolicy.PreferredMaxRange && best.Value.MinMonsterDist < currentMinMob - 0.5f))
        {
            return new TacticalMovePlan(PositioningMoveKind.NoSafeEscape, playerGrid, true, false,
                best.Value.MinMonsterDist, best.Value.NearbyEnemies, 0f, "refused_kite_closer_to_monsters");
        }

        // 2) Never kite inward into a ranged Boss/target safety envelope
        if (primaryTargetPos is { } pt && rangePolicy.PreferredMinRange >= 18f)
        {
            var curPrimaryDist = Vector2.Distance(playerGrid, pt);
            var nextPrimaryDist = Vector2.Distance(best.Value.Point, pt);
            if (nextPrimaryDist < curPrimaryDist - 0.5f && nextPrimaryDist < MathF.Max(rangePolicy.PreferredMinRange, 22f))
            {
                return new TacticalMovePlan(PositioningMoveKind.NoSafeEscape, playerGrid, true, false,
                    best.Value.MinMonsterDist, best.Value.NearbyEnemies, 0f, "refused_kite_into_boss_envelope");
            }
        }

        // Fallback pack-clearance guard for short-range policies
        if (rangePolicy.ForbidRollIntoMonsters && best.Value.MinMonsterDist < currentMinMob - 0.5f && best.Value.MinMonsterDist < rangePolicy.MinLandingMonsterClearance)
            return new TacticalMovePlan(PositioningMoveKind.NoSafeEscape, playerGrid, true, false, best.Value.MinMonsterDist, best.Value.NearbyEnemies, 0f, "refused_kite_into_pack");

        // Ranged builds ALWAYS walk-kite on normal spacing (emergencyLowHp == false) and reserve dodge roll for emergency low HP + safe landing
        var curBossDistKite = bossAnchorPos is { } kAnch ? Vector2.Distance(playerGrid, kAnch) : float.PositiveInfinity;
        var kiteBodyBlockedByAdds = currentMinMob <= 7.5f
            && (bossAnchorPos is not null
                ? curBossDistKite >= 10f
                : CountMonstersWithin(playerGrid, monsterPositions, 7.5f) >= 2);
        var kiteRollSweptSafe = true;
        var kiteCurPack = CountMonstersWithin(playerGrid, monsterPositions, 10f);
        var kiteEndPack = kiteCurPack;
        if (rangePolicy.ForbidRollIntoMonsters && monsterPositions.Count > 0)
        {
            var kv = best.Value.Point - playerGrid;
            var kLen = kv.Length();
            if (kLen > 0.5f)
            {
                var rollEnd = playerGrid + (kv / kLen) * MathF.Min(rollDist, kLen);
                kiteEndPack = CountMonstersWithin(rollEnd, monsterPositions, 10f);
                if (kiteEndPack >= 2 && kiteEndPack > kiteCurPack)
                {
                    kiteRollSweptSafe = false;
                }
                else if (kiteBodyBlockedByAdds)
                {
                    if (bossAnchorPos is { } bossBody && curBossDistKite >= 8.5f)
                    {
                        var bossSwept = ComputeSweptMinMonsterDist(playerGrid, rollEnd, [bossBody]);
                        if (bossSwept < MathF.Min(7.5f, MathF.Max(4.5f, curBossDistKite - 0.5f)))
                            kiteRollSweptSafe = false;
                    }
                    if (kiteRollSweptSafe
                        && ComputeSweptMinNonAdjacentMonsterDist(playerGrid, rollEnd, monsterPositions, adjacentRadius: 7.5f) < 6.0f)
                        kiteRollSweptSafe = false;
                    if (kiteRollSweptSafe && MinMonsterDist(rollEnd, monsterPositions) < MathF.Max(7.0f, currentMinMob + 1.5f))
                        kiteRollSweptSafe = false;
                }
                else
                {
                    var sweptMob = ComputeSweptMinMonsterDist(playerGrid, rollEnd, monsterPositions);
                    if (sweptMob < MathF.Min(7.5f, MathF.Max(4.5f, currentMinMob - 0.5f)))
                        kiteRollSweptSafe = false;
                }
            }
        }

        // Never emergency-roll further AWAY from a distant Boss arena (>70 cells) — prevents AOI drops against wild adds!
        var rollMovesAwayFromFarBoss = bossAnchorPos is { } farRollAnchor
            && Vector2.Distance(playerGrid, farRollAnchor) > 70f
            && Vector2.Distance(best.Value.Point, farRollAnchor) > Vector2.Distance(playerGrid, farRollAnchor) + 2.0f;

        var kiteBodyBlockLandingSafe = kiteBodyBlockedByAdds
            && kiteRollSweptSafe
            && best.Value.MinMonsterDist >= 8f
            && best.Value.MinMonsterDist >= currentMinMob + 2.0f
            && kiteEndPack <= kiteCurPack;

        var shouldRoll = canDodgeRoll
            && emergencyLowHp
            && !rollMovesAwayFromFarBoss
            && (!rangePolicy.ForbidRollIntoMonsters || ((best.Value.IsMonsterSafe || kiteBodyBlockLandingSafe) && best.Value.MinMonsterDist >= 8f && kiteRollSweptSafe))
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
        CombatEvasionPolicy evasionPolicy,
        IReadOnlyList<Vector2>? keepoutPoints = null,
        IReadOnlyList<Vector2>? unpulledMobPositions = null,
        Vector2? arenaOriginPos = null,
        Vector2? safeZoneTarget = null,
        BossSafeArenaMap? safeArenaMap = null,
        bool continuousArenaKite = false,
        IReadOnlyList<Vector2>? cliffHazardPoints = null)
    {
        var toBoss = bossPos - playerGrid;
        var len = toBoss.Length();
        if (len < 0.1f)
            return new TacticalMovePlan(PositioningMoveKind.None, playerGrid, true, true, 0f, monsterPositions.Count, 0f, "zero_dist");

        toBoss /= len;
        var perp = new Vector2(-toBoss.Y * orbitSign, toBoss.X * orbitSign);
        var desiredDir = len < rangePolicy.IdealBandMin
            ? Vector2.Normalize(perp * 0.85f - toBoss * 0.45f)
            : (len > rangePolicy.IdealBandMax + 8f
                ? Vector2.Normalize(perp * 0.78f + toBoss * 0.62f)
                : (len > rangePolicy.IdealBandMax
                    ? Vector2.Normalize(perp * 0.88f + toBoss * 0.35f)
                    : perp));
        if (safeZoneTarget is { } szOrbit && Vector2.DistanceSquared(szOrbit, playerGrid) > 25f)
        {
            var szDir = Vector2.Normalize(szOrbit - playerGrid);
            var blendOrbit = szDir * (continuousArenaKite ? 0.78f : 0.68f) + desiredDir * (continuousArenaKite ? 0.22f : 0.32f);
            if (blendOrbit.LengthSquared() > 1e-4f)
                desiredDir = Vector2.Normalize(blendOrbit);
        }
        else if (arenaOriginPos is { } originPt)
        {
            var toOrigin = originPt - playerGrid;
            var distOrigin = toOrigin.Length();
            if (distOrigin > 28f)
            {
                var inward = toOrigin / distOrigin;
                var inwardW = distOrigin > 34f ? 0.45f : 0.28f;
                var blendIn = desiredDir * (1f - inwardW) + inward * inwardW;
                if (blendIn.LengthSquared() > 1e-4f)
                    desiredDir = Vector2.Normalize(blendIn);
            }
        }

        ReadOnlySpan<float> stepDistances = continuousArenaKite ? [18f, 24f, 12f] : [10f, 14f, 7f];
        var best = EvaluateContextSteering(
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
            currentMinMonsterDist: MinMonsterDist(playerGrid, monsterPositions),
            keepoutPoints: keepoutPoints,
            bossAnchorPos: bossPos,
            unpulledMobPositions: unpulledMobPositions,
            arenaOriginPos: arenaOriginPos,
            safeZoneTarget: safeZoneTarget,
            safeArenaMap: safeArenaMap,
            cliffHazardPoints: cliffHazardPoints);

        if (best is null || (rangePolicy.ForbidRollIntoMonsters && !best.Value.IsMonsterSafe))
            return new TacticalMovePlan(PositioningMoveKind.None, playerGrid, false, false, MinMonsterDist(playerGrid, monsterPositions), 0, 0f, "orbit_blocked_by_pack_or_hazard");

        if (rangePolicy.PreferredMinRange >= 18f)
        {
            var nextBossDist = Vector2.Distance(best.Value.Point, bossPos);
            var safeBossFloor = MathF.Max(rangePolicy.PreferredMinRange - 1f, 22f);
            if (nextBossDist < safeBossFloor || best.Value.MinMonsterDist < 18f)
            {
                return new TacticalMovePlan(PositioningMoveKind.NoSafeEscape, playerGrid, true, false,
                    best.Value.MinMonsterDist, best.Value.NearbyEnemies, 0f, "refused_orbit_into_boss_envelope");
            }
        }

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

    public static TacticalMovePlan PlanPerpendicularStutterStep(
        Vector2 playerGrid,
        Poe2Live.TerrainData? terrain,
        IReadOnlyList<GroundHazard> hazards,
        IReadOnlyList<Vector2> monsterPositions,
        Vector2 bossPos,
        int strafeSign,
        CombatRangePolicy rangePolicy,
        CombatEvasionPolicy evasionPolicy,
        IReadOnlyList<Vector2>? keepoutPoints = null,
        IReadOnlyList<Vector2>? unpulledMobPositions = null,
        Vector2? arenaOriginPos = null,
        IReadOnlyList<Vector2>? cliffHazardPoints = null)
    {
        var toBoss = bossPos - playerGrid;
        var len = toBoss.Length();
        if (len < 0.1f)
            return new TacticalMovePlan(PositioningMoveKind.None, playerGrid, true, true, 0f, monsterPositions.Count, 0f, "zero_dist");

        toBoss /= len;
        var curMinMob = MinMonsterDist(playerGrid, monsterPositions);
        var initialSign = strafeSign >= 0 ? 1 : -1;
        ReadOnlySpan<int> candidateSigns = [initialSign, -initialSign];
        ReadOnlySpan<float> stepDistances = [6.0f, 8.0f, 4.5f];
        var safeBossFloor = MathF.Max(rangePolicy.PreferredMinRange - 1f, 22f);

        for (int i = 0; i < candidateSigns.Length; i++)
        {
            var usedSign = candidateSigns[i];
            var perp = new Vector2(-toBoss.Y * usedSign, toBoss.X * usedSign);
            var desiredDir = len < rangePolicy.PreferredMinRange + 3f
                ? Vector2.Normalize(perp - toBoss * 0.28f)
                : perp;

            var best = EvaluateContextSteering(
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
                currentMinMonsterDist: curMinMob,
                keepoutPoints: keepoutPoints,
                preferRetreatFromMonsters: true,
                preferredDirWeight: 65f,
                unpulledMobPositions: unpulledMobPositions,
                arenaOriginPos: arenaOriginPos,
                cliffHazardPoints: cliffHazardPoints);

            if (best is null)
                continue;

            var nextBossDist = Vector2.Distance(best.Value.Point, bossPos);
            if (rangePolicy.PreferredMinRange >= 18f
                && (nextBossDist < safeBossFloor || best.Value.MinMonsterDist < 14f))
                continue;

            return new TacticalMovePlan(
                PositioningMoveKind.OrbitStrafe,
                best.Value.Point,
                IsHazardSafe: true,
                IsMonsterSafe: best.Value.IsMonsterSafe,
                LandingMinMonsterDist: best.Value.MinMonsterDist,
                LandingNearbyEnemies: best.Value.NearbyEnemies,
                Distance: best.Value.StepDist,
                Reason: $"stutter_strafe(sign={usedSign},d={nextBossDist:F1},minMob={best.Value.MinMonsterDist:F1})");
        }

        return new TacticalMovePlan(
            PositioningMoveKind.NoSafeEscape,
            playerGrid,
            IsHazardSafe: false,
            IsMonsterSafe: false,
            LandingMinMonsterDist: curMinMob,
            LandingNearbyEnemies: CountMonstersWithin(playerGrid, monsterPositions, rangePolicy.MinLandingMonsterClearance),
            Distance: 0f,
            Reason: "no_safe_stutter_strafe");
    }

    /// <summary>
    /// 8-direction dual-ring wall-distance openness score in <c>[0, 1]</c> (0 = walled/deep corner pocket,
    /// 1 = open central arena). Evaluates inner ring (2.5 &amp; 5 cells) and outer ring (8 &amp; 11 cells)
    /// along all 8 compass directions without jumping through walls, and incorporates PoE2's native
    /// 1..5 distance-transform walkability nibble when present.
    /// </summary>
    public static float ComputeOpenSpaceScore(Poe2Live.TerrainData? terrain, Vector2 point)
    {
        if (terrain is null)
            return 1f;

        var cx = (int)MathF.Round(point.X);
        var cy = (int)MathF.Round(point.Y);
        if (!terrain.IsWalkable(cx, cy))
            return 0f;

        const float Diag = 0.70710678f;
        ReadOnlySpan<(float Dx, float Dy)> dirs =
        [
            (1f, 0f), (-1f, 0f), (0f, 1f), (0f, -1f),
            (Diag, Diag), (-Diag, Diag), (Diag, -Diag), (-Diag, -Diag)
        ];

        var centerNibble = terrain.Walkable[cy * terrain.Width + cx];
        int maxObservedNibble = centerNibble;
        int innerClear = 0;
        int outerClear = 0;

        for (int i = 0; i < dirs.Length; i++)
        {
            var (dx, dy) = dirs[i];
            var x1 = (int)MathF.Round(point.X + dx * 2.5f);
            var y1 = (int)MathF.Round(point.Y + dy * 2.5f);
            if (!terrain.IsWalkable(x1, y1))
                continue;
            var n1 = terrain.Walkable[y1 * terrain.Width + x1];
            if (n1 > maxObservedNibble) maxObservedNibble = n1;

            var x2 = (int)MathF.Round(point.X + dx * 5.0f);
            var y2 = (int)MathF.Round(point.Y + dy * 5.0f);
            if (!terrain.IsWalkable(x2, y2))
                continue;
            var n2 = terrain.Walkable[y2 * terrain.Width + x2];
            if (n2 > maxObservedNibble) maxObservedNibble = n2;
            innerClear++;

            var x3 = (int)MathF.Round(point.X + dx * 8.0f);
            var y3 = (int)MathF.Round(point.Y + dy * 8.0f);
            if (!terrain.IsWalkable(x3, y3))
                continue;

            var x4 = (int)MathF.Round(point.X + dx * 11.0f);
            var y4 = (int)MathF.Round(point.Y + dy * 11.0f);
            if (!terrain.IsWalkable(x4, y4))
                continue;
            var n4 = terrain.Walkable[y4 * terrain.Width + x4];
            if (n4 > maxObservedNibble) maxObservedNibble = n4;
            outerClear++;
        }

        var rayOpenness = 0.60f * (innerClear / 8f) + 0.40f * (outerClear / 8f);
        if (maxObservedNibble > 1)
        {
            var nibbleNorm = Math.Clamp((centerNibble - 1f) / 4f, 0f, 1f);
            return Math.Clamp(0.85f * rayOpenness + 0.15f * nibbleNorm, 0f, 1f);
        }

        return Math.Clamp(rayOpenness, 0f, 1f);
    }

    /// <summary>
    /// Computes the unit direction vector pointing from <paramref name="origin"/> out toward
    /// the most open central arena space (using 16-ray openness-weighted sampling).
    /// </summary>
    public static Vector2 ComputeOpenArenaDirection(Poe2Live.TerrainData? terrain, Vector2 origin)
    {
        if (terrain is null)
            return Vector2.Zero;

        const int RayCount = 16;
        const float RayStep = 2f * MathF.PI / RayCount;
        ReadOnlySpan<float> probeDistances = [6f, 10f, 15f];
        var ox = (int)MathF.Round(origin.X);
        var oy = (int)MathF.Round(origin.Y);
        var startWalkable = terrain.IsWalkable(ox, oy);
        var sum = Vector2.Zero;

        for (int i = 0; i < RayCount; i++)
        {
            var ang = i * RayStep;
            var dir = new Vector2(MathF.Cos(ang), MathF.Sin(ang));
            float bestRayWeight = 0f;
            for (int d = 0; d < probeDistances.Length; d++)
            {
                var dist = probeDistances[d];
                var pt = origin + dir * dist;
                var px = (int)MathF.Round(pt.X);
                var py = (int)MathF.Round(pt.Y);
                if (!terrain.IsWalkable(px, py))
                    break;
                if (startWalkable && !AStarPathfinder.HasLineOfSight(
                        terrain.Walkable, terrain.Width, terrain.Height, ox, oy, px, py))
                    break;

                var open = ComputeOpenSpaceScore(terrain, pt);
                var weight = open * (0.5f + dist / 15f);
                if (weight > bestRayWeight)
                    bestRayWeight = weight;
            }

            if (bestRayWeight > 0.01f)
                sum += dir * bestRayWeight;
        }

        return sum.LengthSquared() > 1e-4f ? Vector2.Normalize(sum) : Vector2.Zero;
    }

    /// <summary>
    /// Returns true when the player is trapped in a wall corner / dead-end alcove
    /// (<c>ComputeOpenSpaceScore &lt; 0.46</c>) with a valid breakout vector toward open space.
    /// </summary>
    public static bool IsCornerTrapped(
        Poe2Live.TerrainData? terrain,
        Vector2 playerGrid,
        out float openScore,
        out Vector2 openArenaDir)
    {
        openScore = ComputeOpenSpaceScore(terrain, playerGrid);
        if (terrain is null || openScore >= 0.46f)
        {
            openArenaDir = Vector2.Zero;
            return false;
        }

        openArenaDir = ComputeOpenArenaDirection(terrain, playerGrid);
        return openArenaDir.LengthSquared() > 0.01f;
    }

    /// <summary>
    /// Corner Breakout planner: when the player is already pinned in a wall corner or alcove,
    /// plans an i-frame cross-side dodge roll (or walk breakout if roll is on cooldown) back into
    /// the open arena interior, bypassing the strict "never decrease boss distance" kite filter
    /// while refusing to roll into solid walls, active hazards, or dead-center onto a monster.
    /// </summary>
    public static TacticalMovePlan PlanCornerBreakout(
        Vector2 playerGrid,
        Poe2Live.TerrainData? terrain,
        IReadOnlyList<GroundHazard> hazards,
        IReadOnlyList<Vector2> monsterPositions,
        Vector2? primaryTargetPos,
        CombatRangePolicy rangePolicy,
        CombatEvasionPolicy evasionPolicy,
        bool canDodgeRoll,
        IReadOnlyList<Vector2>? keepoutPoints = null,
        Vector2? bossAnchorPos = null,
        IReadOnlyList<Vector2>? unpulledMobPositions = null,
        Vector2? arenaOriginPos = null,
        IReadOnlyList<Vector2>? cliffHazardPoints = null)
    {
        var curMinMob = MinMonsterDist(playerGrid, monsterPositions);
        if (terrain is null)
            return new TacticalMovePlan(PositioningMoveKind.None, playerGrid, true, true, curMinMob, 0, 0f, "no_terrain");

        var playerOpenness = ComputeOpenSpaceScore(terrain, playerGrid);
        if (playerOpenness >= 0.50f)
            return new TacticalMovePlan(PositioningMoveKind.None, playerGrid, true, true, curMinMob, 0, 0f, "not_corner_trapped");

        var openCenterDir = ComputeOpenArenaDirection(terrain, playerGrid);
        if (openCenterDir.LengthSquared() < 1e-4f)
            return new TacticalMovePlan(PositioningMoveKind.NoSafeEscape, playerGrid, false, false, curMinMob, 0, 0f, "corner_breakout_no_open_dir");

        var safetyMargin = Math.Clamp(evasionPolicy.BaseHazardMargin, 1.5f, evasionPolicy.MaxHazardMargin);
        var rollDist = Math.Clamp(evasionPolicy.DodgeRollDistance, 6f, 12f);
        ReadOnlySpan<float> stepDistances = [rollDist, MathF.Max(rollDist + 3f, 12f), 16f];

        var pGx = (int)MathF.Round(playerGrid.X);
        var pGy = (int)MathF.Round(playerGrid.Y);
        var startWalkable = terrain.IsWalkable(pGx, pGy);

        var hasBoss = primaryTargetPos.HasValue;
        var bossPos = primaryTargetPos ?? Vector2.Zero;
        var toBoss = hasBoss && Vector2.DistanceSquared(bossPos, playerGrid) > 0.25f
            ? Vector2.Normalize(bossPos - playerGrid)
            : Vector2.Zero;

        var hasBest = false;
        var bestScore = float.NegativeInfinity;
        var bestPoint = playerGrid;
        var bestStep = 0f;
        var bestOpenness = playerOpenness;
        var bestMinMob = curMinMob;
        var bestNearby = 0;

        for (int sIdx = 0; sIdx < stepDistances.Length; sIdx++)
        {
            var stepDist = stepDistances[sIdx];
            if (stepDist <= 0.5f) continue;

            for (int a = 0; a < ContextSlotCount; a++)
            {
                var angle = a * ContextAngleStep;
                var dir = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                var cand = playerGrid + dir * stepDist;
                var cGx = (int)MathF.Round(cand.X);
                var cGy = (int)MathF.Round(cand.Y);

                if (!terrain.IsWalkable(cGx, cGy))
                    continue;
                if (startWalkable && !AStarPathfinder.HasLineOfSight(
                        terrain.Walkable, terrain.Width, terrain.Height, pGx, pGy, cGx, cGy))
                    continue;

                var samples = Math.Max(4, (int)MathF.Ceiling(stepDist / 2f));
                var blocked = false;
                var pathHazardPenalty = 0f;
                for (int k = 1; k <= samples; k++)
                {
                    var pt = playerGrid + dir * (stepDist * (k / (float)samples));
                    if (!terrain.IsWalkable((int)MathF.Round(pt.X), (int)MathF.Round(pt.Y)))
                    {
                        blocked = true;
                        break;
                    }
                    if (!canDodgeRoll && k < samples)
                    {
                        for (int hIdx = 0; hIdx < hazards.Count; hIdx++)
                        {
                            var h = hazards[hIdx];
                            if (WorldModel.IsPointInsideHazard(playerGrid, h, 0.5f))
                                continue;
                            if (WorldModel.ComputeHazardClearance(pt, h) <= 0.5f)
                                pathHazardPenalty += 120f * h.ThreatWeight;
                        }
                    }
                }
                if (blocked) continue;

                // Must exit into genuinely open arena space (never down a 5-cell dead-end corridor)
                var candOpenness = ComputeOpenSpaceScore(terrain, cand);
                if (candOpenness < 0.52f || candOpenness < playerOpenness + 0.14f)
                    continue;

                // Must never land inside any lethal hazard
                var minRawHazard = float.PositiveInfinity;
                var minMarginHazard = float.PositiveInfinity;
                var hazardScore = -pathHazardPenalty;
                for (int hIdx = 0; hIdx < hazards.Count; hIdx++)
                {
                    var h = hazards[hIdx];
                    var raw = WorldModel.ComputeHazardClearance(cand, h);
                    var marg = raw - safetyMargin;
                    if (raw < minRawHazard) minRawHazard = raw;
                    if (marg < minMarginHazard) minMarginHazard = marg;
                    if (raw <= 0f)
                        hazardScore -= 4000f * h.ThreatWeight;
                    else if (marg <= 0f)
                        hazardScore -= 250f * h.ThreatWeight;
                }
                if (minRawHazard <= 0f)
                    continue;

                var minMobDist = MinMonsterDist(cand, monsterPositions);
                var sweptMinMob = ComputeSweptMinMonsterDist(playerGrid, cand, monsterPositions);
                var sweptRollMinMob = stepDist > rollDist + 0.5f
                    ? ComputeSweptMinMonsterDist(playerGrid, playerGrid + dir * rollDist, monsterPositions)
                    : sweptMinMob;
                var effectiveSweptMob = MathF.Min(sweptMinMob, sweptRollMinMob);
                var nearbyCount = CountMonstersWithin(cand, monsterPositions, MathF.Max(6f, rangePolicy.MinLandingMonsterClearance * 0.6f));

                // Swept-Segment CCD Hard Danger Mask for corner breakout: never roll directly through the Boss's chest
                if (rangePolicy.ForbidRollIntoMonsters && curMinMob >= 7.0f && effectiveSweptMob < 5.5f)
                    continue;

                var score = hazardScore
                    + candOpenness * 600f
                    + (candOpenness - playerOpenness) * 480f
                    + Vector2.Dot(dir, openCenterDir) * 260f
                    + MathF.Min(minMobDist, 22f) * 22f;

                if (float.IsFinite(minMarginHazard))
                    score += MathF.Min(minMarginHazard, 20f) * 8f;

                // Never land directly on top of a monster; favor cross-side flanking past Boss into open center
                if (minMobDist < 3.5f || effectiveSweptMob < 3.5f)
                    score -= 1600f;
                else if (minMobDist < 6.0f || effectiveSweptMob < 6.0f)
                    score -= (6.0f - MathF.Min(minMobDist, effectiveSweptMob)) * 180f;

                if (hasBoss && toBoss.LengthSquared() > 0.25f)
                {
                    var bossAlign = Vector2.Dot(dir, toBoss);
                    var candBossDist = Vector2.Distance(cand, bossPos);
                    if (bossAlign > 0.88f && candBossDist < 9f)
                        score -= 650f;
                    else if (bossAlign is >= -0.25f and <= 0.78f && Vector2.Dot(dir, openCenterDir) > 0.25f)
                        score += 120f;
                }

                if (bossAnchorPos is { } bAnchorBreakout)
                {
                    var curBD = Vector2.Distance(playerGrid, bAnchorBreakout);
                    var nextBD = Vector2.Distance(cand, bAnchorBreakout);
                    if (curBD > 46f)
                    {
                        var deltaBD = nextBD - curBD;
                        if (deltaBD > 0.5f)
                            score -= deltaBD * (curBD > 60f ? 85f : 38f);
                        else if (nextBD >= MathF.Max(rangePolicy.PreferredMinRange * 0.85f, 18f))
                            score += 140f + MathF.Min(curBD - nextBD, 16f) * 28f;
                    }
                }

                if (keepoutPoints is { Count: > 0 })
                {
                    for (int kIdx = 0; kIdx < keepoutPoints.Count; kIdx++)
                    {
                        var kpDist = Vector2.Distance(cand, keepoutPoints[kIdx]);
                        if (kpDist < KeepoutRadiusCells)
                            score -= (KeepoutRadiusCells - kpDist) * KeepoutPenaltyWeight;
                    }
                }

                if (cliffHazardPoints is { Count: > 0 })
                {
                    var curCliffMin = MinMonsterDist(playerGrid, cliffHazardPoints);
                    var candCliffMin = MinMonsterDist(cand, cliffHazardPoints);
                    if (candCliffMin < CliffHardRadiusCells)
                    {
                        if (curCliffMin < CliffHardRadiusCells && candCliffMin < curCliffMin - 0.25f)
                            score -= 18000f + (curCliffMin - candCliffMin) * 400f;
                        else if (curCliffMin >= CliffHardRadiusCells)
                            score -= 14000f + (CliffHardRadiusCells - candCliffMin) * 300f;
                        else
                            score -= (CliffHardRadiusCells - candCliffMin) * 180f;
                    }
                    if (curCliffMin < CliffSoftRadiusCells && candCliffMin > curCliffMin + 0.5f)
                        score += 1200f + MathF.Min(candCliffMin - curCliffMin, 16f) * 80f;
                }

                if (unpulledMobPositions is { Count: > 0 })
                {
                    var curU = MinMonsterDist(playerGrid, unpulledMobPositions);
                    var candU = MinMonsterDist(cand, unpulledMobPositions);
                    if (candU < 48f && candU < curU - 0.5f)
                        score -= (48f - candU) * 18f + (curU - candU) * 45f;
                }
                if (arenaOriginPos is { } breakoutArena)
                {
                    var curA = Vector2.Distance(playerGrid, breakoutArena);
                    var candA = Vector2.Distance(cand, breakoutArena);
                    if (minMobDist >= MathF.Max(rangePolicy.PreferredMinRange, 20f))
                    {
                        if (candA > 85f && candA > curA + 0.5f)
                            score -= (candA - 85f) * 20f + (candA - curA) * 45f;
                        else if (curA > 85f && candA < curA - 0.5f)
                            score += 110f + MathF.Min(curA - candA, 16f) * 18f;
                    }
                    else if (curA > 75f && candA > curA + 0.5f)
                    {
                        score -= (candA - curA) * 32f;
                    }
                }

                if (canDodgeRoll && stepDist <= rollDist + 0.5f)
                    score += 35f;

                if (!hasBest || score > bestScore)
                {
                    hasBest = true;
                    bestScore = score;
                    bestPoint = cand;
                    bestStep = stepDist;
                    bestOpenness = candOpenness;
                    bestMinMob = minMobDist;
                    bestNearby = nearbyCount;
                }
            }
        }

        if (!hasBest)
        {
            return new TacticalMovePlan(
                PositioningMoveKind.NoSafeEscape,
                playerGrid,
                IsHazardSafe: false,
                IsMonsterSafe: false,
                LandingMinMonsterDist: curMinMob,
                LandingNearbyEnemies: CountMonstersWithin(playerGrid, monsterPositions, rangePolicy.MinLandingMonsterClearance),
                Distance: 0f,
                Reason: "corner_breakout_blocked");
        }

        return new TacticalMovePlan(
            Kind: canDodgeRoll ? PositioningMoveKind.RollEscape : PositioningMoveKind.WalkKite,
            TargetGrid: bestPoint,
            IsHazardSafe: true,
            IsMonsterSafe: bestMinMob >= 6.0f,
            LandingMinMonsterDist: bestMinMob,
            LandingNearbyEnemies: bestNearby,
            Distance: bestStep,
            Reason: canDodgeRoll
                ? $"corner_breakout_roll(open:{playerOpenness:F2}->{bestOpenness:F2},minMob={bestMinMob:F1})"
                : $"corner_breakout_walk(open:{playerOpenness:F2}->{bestOpenness:F2},minMob={bestMinMob:F1})");
    }

    private readonly record struct ScoredCandidate(
        Vector2 Point,
        float StepDist,
        float Score,
        bool IsMonsterSafe,
        float MinMonsterDist,
        int NearbyEnemies);

    private static bool IsKiteCandidateSafe(
        ScoredCandidate cand,
        Vector2 playerGrid,
        float currentMinMob,
        Vector2? primaryTargetPos,
        CombatRangePolicy rangePolicy)
    {
        if ((rangePolicy.PreferredMinRange >= 18f && cand.MinMonsterDist < currentMinMob - 0.25f)
            || (currentMinMob < rangePolicy.PreferredMaxRange && cand.MinMonsterDist < currentMinMob - 0.5f))
            return false;

        if (primaryTargetPos is { } pt && rangePolicy.PreferredMinRange >= 18f)
        {
            var curPrimaryDist = Vector2.Distance(playerGrid, pt);
            var nextPrimaryDist = Vector2.Distance(cand.Point, pt);
            if (nextPrimaryDist < curPrimaryDist - 0.5f && nextPrimaryDist < MathF.Max(rangePolicy.PreferredMinRange, 22f))
                return false;
        }

        if (rangePolicy.ForbidRollIntoMonsters
            && cand.MinMonsterDist < currentMinMob - 0.5f
            && cand.MinMonsterDist < rangePolicy.MinLandingMonsterClearance)
            return false;

        return true;
    }

    private static ScoredCandidate? EvaluateContextSteering(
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
        float currentMinMonsterDist = 999f,
        IReadOnlyList<Vector2>? keepoutPoints = null,
        bool preferRetreatFromMonsters = false,
        float preferredDirWeight = 12f,
        bool penalizeCollinearRetreat = false,
        Vector2? bossAnchorPos = null,
        IReadOnlyList<Vector2>? unpulledMobPositions = null,
        Vector2? arenaOriginPos = null,
        bool enforceBossSweptKeepout = true,
        Vector2? safeZoneTarget = null,
        BossSafeArenaMap? safeArenaMap = null,
        IReadOnlyList<Vector2>? cliffHazardPoints = null)
    {
        ScoredCandidate? best = null;
        var hasCliffs = cliffHazardPoints is { Count: > 0 };
        var curCliffMin = hasCliffs ? MinMonsterDist(playerGrid, cliffHazardPoints!) : float.PositiveInfinity;
        var hasSafeZoneAnchor = safeZoneTarget is { } szAnchorPt && Vector2.DistanceSquared(szAnchorPt, playerGrid) > 25f;
        var safeZoneAnchorDir = hasSafeZoneAnchor ? Vector2.Normalize(safeZoneTarget!.Value - playerGrid) : Vector2.Zero;
        var playerGlobalWallClear = safeArenaMap?.GetWallClearance(playerGrid) ?? 99f;
        var minClearance = MathF.Max(4f, rangePolicy.MinLandingMonsterClearance);
        var curBossAnchorDist = bossAnchorPos is { } bAnchStart
            ? Vector2.Distance(playerGrid, bAnchStart)
            : float.PositiveInfinity;
        var keepoutCap = rangePolicy.PreferredMinRange >= 24f
            ? MathF.Min(21f, rangePolicy.PreferredMinRange * 0.72f)
            : 15f;
        var bossSweptKeepout = enforceBossSweptKeepout
            && bossAnchorPos.HasValue
            && curBossAnchorDist >= 16f
            && rangePolicy.PreferredMinRange >= 16f
            ? MathF.Min(keepoutCap, curBossAnchorDist - 3f)
            : 0f;
        var pGx = (int)MathF.Round(playerGrid.X);
        var pGy = (int)MathF.Round(playerGrid.Y);
        var startWalkable = terrain is not null && terrain.IsWalkable(pGx, pGy);
        var playerOpenness = terrain is not null ? ComputeOpenSpaceScore(terrain, playerGrid) : 1f;

        Span<float> interestMap = stackalloc float[ContextSlotCount];
        Span<float> dangerMap = stackalloc float[ContextSlotCount];
        Span<float> slotScore = stackalloc float[ContextSlotCount];
        Span<float> slotMinMob = stackalloc float[ContextSlotCount];
        Span<int> slotNearby = stackalloc int[ContextSlotCount];
        Span<bool> slotMonsterSafe = stackalloc bool[ContextSlotCount];
        Span<bool> slotValid = stackalloc bool[ContextSlotCount];
        Span<Vector2> slotPoint = stackalloc Vector2[ContextSlotCount];

        for (int sIdx = 0; sIdx < stepDistances.Length; sIdx++)
        {
            var stepDist = stepDistances[sIdx];
            if (stepDist <= 0.5f) continue;

            interestMap.Clear();
            dangerMap.Clear();
            slotValid.Clear();

            for (int a = 0; a < ContextSlotCount; a++)
            {
                var angle = a * ContextAngleStep;
                var dir = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                var cand = playerGrid + dir * stepDist;

                // 1) Terrain wall raycast (IsWalkable + HasLineOfSight clear-path check)
                var cGx = (int)MathF.Round(cand.X);
                var cGy = (int)MathF.Round(cand.Y);
                if (terrain is not null)
                {
                    if (!terrain.IsWalkable(cGx, cGy))
                    {
                        dangerMap[a] = 1.0f;
                        continue;
                    }
                    if (startWalkable && !AStarPathfinder.HasLineOfSight(
                            terrain.Walkable, terrain.Width, terrain.Height, pGx, pGy, cGx, cGy))
                    {
                        dangerMap[a] = 1.0f;
                        continue;
                    }
                }

                // 2) Full segment sampling (covers t = 0.25, 0.5, 0.75, 1.0 and finer for longer steps)
                var samples = Math.Max(4, (int)MathF.Ceiling(stepDist / 2f));
                var blocked = false;
                var sweptBossBlocked = false;
                var pathHazardPenalty = 0f;
                var pathMonsterHits = 0;
                var slotDanger = 0f;
                var slotInterest = 0f;
                var hardSweptMobRadius = rangePolicy.ForbidRollIntoMonsters
                    ? MathF.Min(8.5f, MathF.Max(4.5f, currentMinMonsterDist - 1.0f))
                    : 0f;

                // Exact circle-ray exit-distance check for active Circle hazards we are standing inside (or within safetyMargin rim):
                // when already partway out one side (d >= 3.5 from center), strongly deter reversing/hugging
                // chords that take 2x-4x longer to clear the hazard + margin before detonation.
                for (int hIdx = 0; hIdx < hazards.Count; hIdx++)
                {
                    var h = hazards[hIdx];
                    if (h.Shape != HazardShapeKind.Circle)
                        continue;
                    var relFromCenter = playerGrid - h.Grid;
                    var d = relFromCenter.Length();
                    var effR = h.Radius + safetyMargin;
                    if (d > 0.5f && d < effR)
                    {
                        var b = Vector2.Dot(relFromCenter, dir);
                        var disc = b * b - (d * d - effR * effR);
                        var rayExitDist = -b + MathF.Sqrt(MathF.Max(0f, disc));
                        var minExitDist = effR - d;
                        var extraExitDist = MathF.Max(0f, rayExitDist - minExitDist);
                        if (extraExitDist > 2.2f)
                        {
                            var exitPenaltyWeight = d >= 3.5f ? 140f : 55f;
                            pathHazardPenalty += (extraExitDist - 2.2f) * exitPenaltyWeight * h.ThreatWeight;
                            if (d >= 3.5f && extraExitDist > 4.5f)
                                slotDanger += 0.55f;
                        }
                    }
                }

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

                    // Hard swept Boss keepout across the ENTIRE movement segment (including cand at k == samples):
                    // never roll or walk through/into an active Boss's melee envelope while kiting or escaping hazards!
                    if (bossSweptKeepout > 0f
                        && bossAnchorPos is { } bKeepPos
                        && Vector2.Distance(pt, bKeepPos) < bossSweptKeepout)
                    {
                        sweptBossBlocked = true;
                        break;
                    }

                    if (k < samples)
                    {
                        for (int hIdx = 0; hIdx < hazards.Count; hIdx++)
                        {
                            var h = hazards[hIdx];
                            var segClear = WorldModel.ComputeHazardClearance(pt, h);
                            var isExitingThis = (exitingHazardId != 0 && h.EntityId == exitingHazardId)
                                || WorldModel.IsPointInsideHazard(playerGrid, h, 0.5f);
                            if (isExitingThis)
                            {
                                // Never march deeper into (or back across the center of) a hazard we are escaping!
                                var startClear = WorldModel.ComputeHazardClearance(playerGrid, h);
                                if (requireExitHazards && segClear <= 0f && segClear < startClear - 1.0f)
                                {
                                    blocked = true;
                                    break;
                                }
                                if (segClear < startClear - 0.5f)
                                {
                                    pathHazardPenalty += (startClear - segClear) * 220f * h.ThreatWeight;
                                    slotDanger += 0.45f;
                                }
                                continue;
                            }

                            // Non-emergency movement (OrbitStrafe / Kite, exitingHazardId == 0) must NEVER walk straight
                            // across an active high-threat hazard (e.g. BossEffect / Surge) onto the Boss side,
                            // and should strongly steer around persistent chilled/burning ground pools!
                            if (exitingHazardId == 0 && requireExitHazards && segClear <= 0f && h.ThreatWeight >= 2.0f)
                            {
                                blocked = true;
                                break;
                            }
                            if (exitingHazardId == 0 && requireExitHazards && segClear <= 0f && h.ThreatWeight >= 1.0f)
                            {
                                pathHazardPenalty += 150f * h.ThreatWeight;
                                slotDanger += 0.28f;
                                continue;
                            }

                            if (segClear <= 1.0f)
                            {
                                pathHazardPenalty += (segClear <= 0f ? 180f : 90f) * h.ThreatWeight;
                                slotDanger += segClear <= 0f ? 0.35f : 0.15f;
                            }
                        }
                        if (blocked)
                            break;

                        var adjMobCount = CountMonstersWithin(playerGrid, monsters, 7.5f);
                        for (int mIdx = 0; mIdx < monsters.Count; mIdx++)
                        {
                            var mPos = monsters[mIdx];
                            var startMobDist = Vector2.Distance(playerGrid, mPos);
                            var isBossMob = (bossAnchorPos is { } bAnch && Vector2.DistanceSquared(mPos, bAnch) <= 12.25f)
                                || (bossAnchorPos is null && primaryTargetPos is { } pAnch && Vector2.DistanceSquared(mPos, pAnch) <= 12.25f);
                            var md = Vector2.Distance(pt, mPos);
                            var adjacentNonBoss = !isBossMob && startMobDist <= 7.5f
                                && (bossAnchorPos is not null || adjMobCount >= 2);
                            if (md <= 5.5f && (!adjacentNonBoss || md < startMobDist - 0.5f))
                                pathMonsterHits++;
                            if (hardSweptMobRadius > 0f && md < hardSweptMobRadius && md < currentMinMonsterDist - 0.5f
                                && !adjacentNonBoss)
                            {
                                sweptBossBlocked = true;
                                break;
                            }
                        }
                        if (sweptBossBlocked)
                            break;
                    }
                }
                if (blocked || sweptBossBlocked)
                {
                    dangerMap[a] = 1.0f;
                    continue;
                }

                // 3) Multi-shape hitbox evaluation at destination (Circle / Cone / Line)
                var minRawHazardClear = float.PositiveInfinity;
                var minMarginHazardClear = float.PositiveInfinity;
                var hazardScore = -pathHazardPenalty;
                for (int hIdx = 0; hIdx < hazards.Count; hIdx++)
                {
                    var h = hazards[hIdx];
                    var raw = WorldModel.ComputeHazardClearance(cand, h);
                    var marg = raw - safetyMargin;
                    if (raw < minRawHazardClear) minRawHazardClear = raw;
                    if (marg < minMarginHazardClear) minMarginHazardClear = marg;
                    if (raw <= 0f)
                    {
                        slotDanger = 1.0f;
                        hazardScore -= 4000f * h.ThreatWeight;
                    }
                    else if (marg <= 0f)
                    {
                        slotDanger += 0.35f * (1f - raw / MathF.Max(0.1f, safetyMargin));
                        hazardScore -= 300f * h.ThreatWeight;
                    }
                }
                if (requireExitHazards && minRawHazardClear <= 0f)
                {
                    dangerMap[a] = 1.0f;
                    continue;
                }

                // 4) Velocity Obstacle (VO) & 2D Sector SDF (Cone) axis penalty:
                //    Retreating radially down a Line charge or Cone shockwave keeps you inside the expanding threat;
                //    sidestepping perpendicularly (tangential SDF negative gradient) exits in minimum distance.
                var voScore = 0f;
                for (int hIdx = 0; hIdx < hazards.Count; hIdx++)
                {
                    var h = hazards[hIdx];
                    // Static border walls / floor fire (e.g. Azarian's 4 ForsakenSonBurningWallEdge lines along UnitX/UnitY)
                    // are NOT moving velocity obstacles; penalizing directions collinear with both X and Y walls blocks all
                    // 4 cardinal directions (-5850 score) and forces escapes straight down a 45-deg Boss slam ray!
                    if (IsStaticGroundFireHazard(h))
                        continue;
                    var hasVelocity = h.Velocity.LengthSquared() > 9f;
                    var isDirectionalThreat = hasVelocity || h.Shape is HazardShapeKind.Line or HazardShapeKind.Cone;
                    if (!isDirectionalThreat)
                        continue;

                    Vector2 axis;
                    if (hasVelocity)
                        axis = Vector2.Normalize(h.Velocity);
                    else if (h.Direction.LengthSquared() > 1e-4f)
                        axis = Vector2.Normalize(h.Direction);
                    else
                        continue;

                    var playerClear = WorldModel.ComputeHazardClearance(playerGrid, h);
                    if (playerClear > 18f && Vector2.Distance(playerGrid, h.Grid) > MathF.Max(h.Length, h.Radius) + 20f)
                        continue;

                    var dot = Vector2.Dot(dir, axis);
                    var collinear = MathF.Abs(dot);
                    var threatScale = MathF.Max(1f, h.ThreatWeight);
                    if (dot > 0.65f)
                    {
                        // Retreating straight down the incoming charge/projectile/shockwave cone centerline is lethal
                        slotDanger += 0.65f;
                        voScore -= 550f * threatScale;
                    }
                    else if (collinear > 0.70f)
                    {
                        // Moving directly along the threat axis into the incoming hazard / Boss origin
                        slotDanger += 0.55f;
                        voScore -= 450f * threatScale;
                    }
                    else if (collinear < 0.38f)
                    {
                        // Clean perpendicular lateral / tangential escape
                        slotInterest += 0.45f;
                        voScore += 155f;
                    }
                }

                // 5) Monster cluster density & minimum distance at landing point (DWA pack repulsion)
                var minMobDist = MinMonsterDist(cand, monsters);
                var nearbyCount = CountMonstersWithin(cand, monsters, minClearance);
                var curPack10 = CountMonstersWithin(playerGrid, monsters, 10f);
                var candPack10 = CountMonstersWithin(cand, monsters, 10f);
                var isMonsterSafe = nearbyCount <= rangePolicy.MaxAcceptableLandingEnemies
                    && minMobDist >= minClearance
                    && pathMonsterHits == 0
                    && !(rangePolicy.ForbidRollIntoMonsters && candPack10 >= 2 && candPack10 > curPack10);

                var score = hazardScore + voScore;
                if (float.IsFinite(minMarginHazardClear))
                    score += MathF.Min(minMarginHazardClear, 22f) * 3.5f;

                if (minMobDist < minClearance)
                {
                    var deficit = minClearance - minMobDist;
                    slotDanger += Math.Clamp(deficit / MathF.Max(1f, minClearance), 0f, 0.85f);
                    score -= deficit * (rangePolicy.ForbidRollIntoMonsters ? evasionPolicy.MonsterDensityPenaltyWeight : 25f);
                }
                else
                {
                    score += MathF.Min(minMobDist - minClearance, 20f) * 6f;
                }

                // Strictly deter landing within 8 cells of any monster cluster when ForbidRollIntoMonsters is active
                if (rangePolicy.ForbidRollIntoMonsters && minMobDist < 8f)
                {
                    slotDanger += 0.85f;
                    score -= (8f - minMobDist) * 260f;
                }

                if (nearbyCount > rangePolicy.MaxAcceptableLandingEnemies)
                {
                    slotDanger += 0.80f;
                    score -= (nearbyCount - rangePolicy.MaxAcceptableLandingEnemies) * (rangePolicy.ForbidRollIntoMonsters ? 1200f : 90f);
                }

                if (pathMonsterHits > 0)
                {
                    slotDanger += 0.45f;
                    score -= pathMonsterHits * (rangePolicy.ForbidRollIntoMonsters ? 650f : 50f);
                }

                // Multi-monster pack repulsion: strictly deter escaping into a denser monster pack than where we started
                if (rangePolicy.ForbidRollIntoMonsters && candPack10 >= 2 && candPack10 > curPack10)
                {
                    slotDanger += 0.85f;
                    score -= (candPack10 - curPack10) * 1150f;
                }

                // 6) Interactable Keepout Zones (Checkpoints, Waypoints, Portals)
                if (keepoutPoints is { Count: > 0 })
                {
                    for (int kIdx = 0; kIdx < keepoutPoints.Count; kIdx++)
                    {
                        var kpDist = Vector2.Distance(cand, keepoutPoints[kIdx]);
                        if (kpDist < KeepoutRadiusCells)
                        {
                            var frac = (KeepoutRadiusCells - kpDist) / KeepoutRadiusCells;
                            slotDanger += 0.60f * frac;
                            score -= (KeepoutRadiusCells - kpDist) * KeepoutPenaltyWeight;
                        }
                    }
                }

                // 6.5) Unreachable High-Cliff Ranged Turret Keepout (e.g. Rathbreaker cliffside javelin volley):
                //      Strictly keep the player off the cliff rim and push back into the lower-middle safe bowl.
                if (hasCliffs)
                {
                    var candCliffMin = MinMonsterDist(cand, cliffHazardPoints!);
                    if (candCliffMin < CliffHardRadiusCells)
                    {
                        if (curCliffMin < CliffHardRadiusCells && candCliffMin < curCliffMin - 0.25f)
                        {
                            slotDanger += 0.95f;
                            score -= 18000f + (curCliffMin - candCliffMin) * 400f;
                        }
                        else if (curCliffMin >= CliffHardRadiusCells)
                        {
                            slotDanger += 0.90f;
                            score -= 14000f + (CliffHardRadiusCells - candCliffMin) * 300f;
                        }
                        else
                        {
                            slotDanger += 0.55f;
                            score -= (CliffHardRadiusCells - candCliffMin) * 180f;
                        }
                    }
                    if (curCliffMin < CliffSoftRadiusCells && candCliffMin > curCliffMin + 0.5f)
                    {
                        score += 1200f + MathF.Min(candCliffMin - curCliffMin, 16f) * 80f;
                        slotInterest += 0.55f;
                    }
                }

                // Bonus for strictly increasing distance from closest monster when under pressure
                var radialUnderPressureWeight = penalizeCollinearRetreat ? 6f : 18f;
                var radialRetreatWeight = penalizeCollinearRetreat ? 5f : 14f;
                if (currentMinMonsterDist < rangePolicy.PreferredMinRange && minMobDist > currentMinMonsterDist)
                    score += MathF.Min(minMobDist - currentMinMonsterDist, 16f) * radialUnderPressureWeight;

                if (preferRetreatFromMonsters && requireExitHazards)
                {
                    if (minMobDist >= currentMinMonsterDist)
                    {
                        slotInterest += 0.45f;
                        score += 180f + MathF.Min(minMobDist - currentMinMonsterDist, 16f) * radialRetreatWeight;
                    }
                    else if (minMobDist < currentMinMonsterDist - 0.25f)
                    {
                        slotDanger += 0.65f;
                        score -= 420f + (currentMinMonsterDist - minMobDist) * 120f;
                    }

                    if (primaryTargetPos is { } kitePt && rangePolicy.PreferredMinRange >= 18f)
                    {
                        var curPtDist = Vector2.Distance(playerGrid, kitePt);
                        var nextPtDist = Vector2.Distance(cand, kitePt);
                        if (nextPtDist < curPtDist - 0.5f && nextPtDist < MathF.Max(rangePolicy.PreferredMinRange, 22f))
                        {
                            slotDanger += 0.75f;
                            score -= 1200f;
                        }
                    }
                }

                if (penalizeCollinearRetreat && primaryTargetPos is { } rotPt)
                {
                    var v0 = playerGrid - rotPt;
                    var v1 = cand - rotPt;
                    var len0 = v0.Length();
                    var len1 = v1.Length();
                    if (len0 > 1f && len1 > 1f)
                    {
                        var awayUnit = v0 / len0;
                        var deltaTheta = MathF.Acos(Math.Clamp(Vector2.Dot(awayUnit, v1 / len1), -1f, 1f));
                        score += deltaTheta * 140f;

                        var backAlign = Vector2.Dot(dir, awayUnit);
                        if (backAlign > 0.82f)
                        {
                            var alignFrac = (backAlign - 0.82f) / 0.18f;
                            slotDanger += 0.35f + 0.35f * alignFrac;
                            score -= 140f * (alignFrac + 0.5f);
                        }
                    }
                }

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
                            cGx, cGy,
                            (int)MathF.Round(tp.X), (int)MathF.Round(tp.Y)))
                    {
                        score -= 35f;
                    }
                }

                // Boss Arena Tether / Tangential-Inward Bias:
                // When distToBoss > 46 (and strongly when > 60 or approaching the ~120-cell AOI envelope),
                // heavily penalize landing points that drift further away from the Boss/arena anchor and
                // reward safe tangential or inward escapes that keep distToBoss <= 55.
                if (bossAnchorPos is { } bossAnchor)
                {
                    var curBossDist = Vector2.Distance(playerGrid, bossAnchor);
                    var candBossDist = Vector2.Distance(cand, bossAnchor);
                    var deltaBossDist = candBossDist - curBossDist;
                    var tetherSoftMax = hasCliffs
                        ? MathF.Min(MathF.Max(55f, rangePolicy.PreferredMaxRange + 6f), 48f)
                        : MathF.Max(55f, rangePolicy.PreferredMaxRange + 6f);
                    var tetherStartDist = hasCliffs
                        ? MathF.Min(MathF.Max(46f, rangePolicy.PreferredMaxRange - 2f), 40f)
                        : MathF.Max(46f, rangePolicy.PreferredMaxRange - 2f);
                    var safeInwardFloor = MathF.Max(rangePolicy.PreferredMinRange * 0.90f, 20f);

                    // Live-verified on Draven (d=31 -> d=11 -> -129 HP), Lachlann V9 (d=40.1 -> d=16.4 -> -191 HP),
                    // and Lachlann V12 (d=37.7 -> d=24.2 -> d=8 -> lethal): never let a hazard escape aim directly
                    // toward an active Boss when already within/near the Boss's shooting envelope!
                    if (requireExitHazards && rangePolicy.PreferredMinRange >= 16f && candBossDist < safeInwardFloor)
                    {
                        var deficit = safeInwardFloor - candBossDist;
                        slotDanger += Math.Clamp(0.45f + deficit * 0.05f, 0.45f, 0.95f);
                        score -= 260f + deficit * 55f;
                        if (candBossDist < curBossDist - 2.0f)
                            score -= 900f;
                    }
                    if (requireExitHazards && rangePolicy.PreferredMinRange >= 24f
                        && curBossDist > 1f && curBossDist <= rangePolicy.PreferredMinRange + 14f)
                    {
                        var towardBossAlign = Vector2.Dot(dir, (bossAnchor - playerGrid) / curBossDist);
                        if (enforceBossSweptKeepout
                            && towardBossAlign > 0.45f
                            && candBossDist < MathF.Max(rangePolicy.PreferredMinRange * 0.85f, 26f))
                        {
                            dangerMap[a] = 1.0f;
                            continue;
                        }
                        if (towardBossAlign > 0.50f)
                        {
                            score -= 1100f * towardBossAlign;
                            slotDanger += 0.85f;
                        }
                    }

                    if (curBossDist > tetherStartDist)
                    {
                        if (deltaBossDist > 0.5f)
                        {
                            var outwardRate = curBossDist > 90f ? 185f : (curBossDist > 60f ? 95f : 28f);
                            score -= deltaBossDist * outwardRate;
                            if (candBossDist > tetherSoftMax)
                            {
                                var excess = candBossDist - tetherSoftMax;
                                score -= excess * (curBossDist > 60f ? 32f : 14f);
                            }
                            if (candBossDist > 110f)
                                score -= (candBossDist - 110f) * 140f;

                            slotDanger += curBossDist > 90f
                                ? 0.85f
                                : (curBossDist > 60f
                                    ? Math.Clamp(0.30f + deltaBossDist * 0.04f, 0.30f, 0.80f)
                                    : Math.Clamp(deltaBossDist * 0.02f, 0f, 0.35f));
                        }
                        else if (candBossDist >= safeInwardFloor && (!float.IsFinite(minMarginHazardClear) || minMarginHazardClear >= 0f))
                        {
                            var inwardGain = MathF.Max(0f, curBossDist - candBossDist);
                            if (curBossDist > 60f)
                            {
                                score += 220f + MathF.Min(inwardGain, 20f) * 38f;
                                slotInterest += 0.55f;
                            }
                            else
                            {
                                score += 75f + MathF.Min(inwardGain, 14f) * 14f;
                                slotInterest += 0.25f;
                            }
                            if (candBossDist <= tetherSoftMax)
                                score += curBossDist > 60f ? 95f : 45f;
                        }
                        else if (candBossDist > tetherSoftMax)
                        {
                            score -= (candBossDist - tetherSoftMax) * 12f;
                        }
                    }
                }

                // 7) Memory-Wide Anti-Aggro Repulsion (never kite a Boss into unpulled wild map packs visible in memory!)
                if (unpulledMobPositions is { Count: > 0 })
                {
                    const float aggroGuardRadius = 68f;
                    const float hardAggroRadius = 54f;
                    var curUnpulledMin = MinMonsterDist(playerGrid, unpulledMobPositions);
                    var candUnpulledMin = MinMonsterDist(cand, unpulledMobPositions);
                    var curInAggro = CountMonstersWithin(playerGrid, unpulledMobPositions, hardAggroRadius);
                    var candInAggro = CountMonstersWithin(cand, unpulledMobPositions, hardAggroRadius);
                    if (candUnpulledMin < aggroGuardRadius && candUnpulledMin < curUnpulledMin - 0.5f)
                    {
                        var deficit = aggroGuardRadius - candUnpulledMin;
                        var approachDelta = curUnpulledMin - candUnpulledMin;
                        score -= deficit * 20f + approachDelta * 55f;
                        slotDanger += Math.Clamp((deficit / aggroGuardRadius) * 0.80f, 0f, 0.80f);
                    }
                    else if (curUnpulledMin < aggroGuardRadius && candUnpulledMin > curUnpulledMin + 1.0f)
                    {
                        score += MathF.Min(candUnpulledMin - curUnpulledMin, 14f) * 16f;
                    }
                    if (candInAggro > curInAggro)
                    {
                        score -= (candInAggro - curInAggro) * 480f;
                        slotDanger += 0.65f;
                    }
                }

                // 8) Fixed Boss Arena Leash: on open-world maps with unpulled wild packs, keep a tight 64/88-cell leash
                //    so we never drag Bosses 365 cells into map packs. Inside clean enclosed Boss arenas (no unpulled wild packs),
                //    widen the leash to 125/155 cells so the character uses the ENTIRE Boss room (e.g. Lachlann's 210x130 graveyard)
                //    instead of getting boxed into one chilled-ground-soaked corner!
                if (arenaOriginPos is { } arenaCenter)
                {
                    var hasWildPacks = unpulledMobPositions is { Count: > 0 } || hasCliffs;
                    var arenaSoftRadius = hasWildPacks ? 64f : 125f;
                    var arenaHardRadius = hasWildPacks ? 88f : 155f;
                    var compactSafeZone = false;
                    if (safeArenaMap is not null)
                    {
                        var mapHalfExtent = 0.5f * MathF.Max(
                            safeArenaMap.BoundsMax.X - safeArenaMap.BoundsMin.X,
                            safeArenaMap.BoundsMax.Y - safeArenaMap.BoundsMin.Y);
                        if (mapHalfExtent >= 18f && mapHalfExtent < 44f)
                        {
                            arenaSoftRadius = MathF.Min(arenaSoftRadius, MathF.Max(24f, mapHalfExtent - 2f));
                            arenaHardRadius = MathF.Min(arenaHardRadius, mapHalfExtent + 6f);
                            compactSafeZone = true;
                        }
                    }
                    var curArenaDist = Vector2.Distance(playerGrid, arenaCenter);
                    var candArenaDist = Vector2.Distance(cand, arenaCenter);
                    if (compactSafeZone && requireExitHazards && candArenaDist > arenaHardRadius && candArenaDist > curArenaDist + 0.5f)
                    {
                        dangerMap[a] = 1.0f;
                        continue;
                    }
                    if (candArenaDist > arenaSoftRadius && candArenaDist > curArenaDist + 0.5f)
                    {
                        var outwardDelta = candArenaDist - curArenaDist;
                        var outwardWeight = candArenaDist > arenaHardRadius
                            ? (compactSafeZone ? 380f : 260f)
                            : (compactSafeZone ? 165f : 115f);
                        score -= (candArenaDist - arenaSoftRadius) * (compactSafeZone ? 42f : 28f) + outwardDelta * outwardWeight;
                        slotDanger += candArenaDist > arenaHardRadius ? 0.85f : 0.45f;
                    }
                    else if (curArenaDist > arenaSoftRadius
                        && candArenaDist < curArenaDist - 0.5f
                        && minMobDist >= MathF.Max(rangePolicy.PreferredMinRange * 0.65f, 15f))
                    {
                        score += (compactSafeZone ? 240f : 155f) + MathF.Min(curArenaDist - candArenaDist, 16f) * (compactSafeZone ? 30f : 22f);
                        slotInterest += 0.45f;
                    }
                }

                // 8.5) Persistent Ground-Pool Cluster Repulsion (e.g. Lachlann's 30s chilled-ground pools):
                //      Strongly steer kiting/orbiting/escapes away from puddle-dense zones toward the clean,
                //      ice-free half of the Boss arena so old pools expire harmlessly behind us.
                if (hazards.Count >= 3)
                {
                    int curPools = 0;
                    int candPools = 0;
                    for (int hIdx = 0; hIdx < hazards.Count; hIdx++)
                    {
                        var hh = hazards[hIdx];
                        if (hh.Shape != HazardShapeKind.Circle || hh.ThreatWeight > 1.35f)
                            continue;
                        if (!string.IsNullOrEmpty(hh.Metadata)
                            && hh.Metadata.Contains("/Projectiles/", StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (Vector2.DistanceSquared(playerGrid, hh.Grid) <= 324f) curPools++; // 18 cells
                        if (Vector2.DistanceSquared(cand, hh.Grid) <= 324f) candPools++;
                    }
                    if (curPools > 0 || candPools > 0)
                    {
                        score += (curPools - candPools) * 32f - candPools * 18f;
                        if (candPools == 0 && curPools > 0)
                            slotInterest += 0.35f;
                    }
                }

                // 8-direction dual-ring Obstacle Clearance openness score + soft lookahead tie-breaker
                // (never add slotDanger from lookahead so valid escapes/LOS steps near pillars or small arenas aren't masked!)
                if (terrain is not null)
                {
                    var openness = ComputeOpenSpaceScore(terrain, cand);
                    score += openness * (evasionPolicy.WallClearanceWeight * 16f);
                    if (requireExitHazards && arenaOriginPos.HasValue)
                    {
                        var aheadOpenness = ComputeOpenSpaceScore(terrain, cand + dir * 10f);
                        if (aheadOpenness < 0.55f)
                            score -= (0.55f - aheadOpenness) * 90f;
                    }
                    if (openness < 0.68f)
                    {
                        var wallDeficit = 0.68f - openness;
                        score -= wallDeficit * 480f;
                        slotDanger += wallDeficit * 0.60f;
                    }
                    if (openness < 0.45f)
                    {
                        var cornerDeficit = 0.45f - openness;
                        score -= cornerDeficit * 1050f;
                        slotDanger += Math.Clamp(cornerDeficit * 1.4f, 0f, 0.70f);
                    }
                    if (playerOpenness < 0.65f)
                    {
                        var openGain = openness - playerOpenness;
                        if (openGain > 0.06f)
                        {
                            score += openGain * 280f;
                            slotInterest += MathF.Min(0.45f, openGain * 0.9f);
                        }
                        else if (openGain < -0.04f)
                        {
                            score += openGain * 520f;
                            slotDanger += Math.Clamp(-openGain * 1.2f, 0f, 0.45f);
                        }
                    }
                }

                var prefDot = Vector2.Dot(dir, preferredDir);
                slotInterest += MathF.Max(0f, prefDot) * 0.5f;
                score += prefDot * preferredDirWeight;

                if (hasSafeZoneAnchor)
                {
                    var szDot = Vector2.Dot(dir, safeZoneAnchorDir);
                    score += szDot * 95f;
                    if (szDot > 0.35f)
                        slotInterest += 0.30f * szDot;
                }

                // Global 2D Wall-Clearance Forcefield (from BossSafeArenaMap distance transform):
                // Hard-deter walking into outer walls & dead-end corners (e.g. Lachlann SE corner wallClear=1)
                // and reward moving strictly into the wide-open interior Safe Action Zone (wallClear >= 8)!
                if (safeArenaMap is not null)
                {
                    var candGlobalWall = safeArenaMap.GetWallClearance(cand);
                    if (candGlobalWall < 8f)
                    {
                        var wdDeficit = 8f - candGlobalWall;
                        score -= wdDeficit * 145f;
                        slotDanger += Math.Clamp(wdDeficit * 0.11f, 0f, 0.85f);
                        if (candGlobalWall < 4f)
                        {
                            score -= 750f;
                            slotDanger = MathF.Min(1f, slotDanger + 0.35f);
                        }
                    }
                    else
                    {
                        score += MathF.Min(candGlobalWall - 8f, 12f) * 14f;
                    }
                    if (playerGlobalWallClear < 8f && candGlobalWall > playerGlobalWallClear + 1.5f)
                    {
                        score += (candGlobalWall - playerGlobalWallClear) * 95f;
                        slotInterest += 0.40f;
                    }
                }

                interestMap[a] = slotInterest;
                dangerMap[a] = Math.Clamp(slotDanger, 0f, 1f);
                slotScore[a] = score;
                slotPoint[a] = cand;
                slotMonsterSafe[a] = isMonsterSafe;
                slotMinMob[a] = minMobDist;
                slotNearby[a] = nearbyCount;
                slotValid[a] = true;
            }

            // Pass 2: Combine InterestMap[24] and adjacent DangerMap[24] angular clearance to select best open direction
            for (int a = 0; a < ContextSlotCount; a++)
            {
                if (!slotValid[a]) continue;
                var prevDanger = dangerMap[(a + ContextSlotCount - 1) % ContextSlotCount];
                var nextDanger = dangerMap[(a + 1) % ContextSlotCount];
                var angularDanger = 0.5f * (prevDanger + nextDanger);
                var combinedScore = slotScore[a] + interestMap[a] * 24f - angularDanger * 28f;

                if (best is null || combinedScore > best.Value.Score)
                {
                    best = new ScoredCandidate(
                        slotPoint[a],
                        stepDist,
                        combinedScore,
                        slotMonsterSafe[a],
                        slotMinMob[a],
                        slotNearby[a]);
                }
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
        int preferredSign = 1,
        IReadOnlyList<Vector2>? keepoutPoints = null,
        IReadOnlyList<Vector2>? unpulledMobPositions = null,
        Vector2? arenaOriginPos = null,
        IReadOnlyList<Vector2>? cliffHazardPoints = null)
    {
        if (terrain is null)
            return new TacticalMovePlan(PositioningMoveKind.NoSafeEscape, playerGrid, false, false, 0f, 0, 0f, "no_terrain_for_los");

        var toTarget = targetPos - playerGrid;
        var dist = toTarget.Length();
        var dir = dist > 0.1f ? toTarget / dist : Vector2.UnitX;
        var perp = new Vector2(-dir.Y, dir.X) * (preferredSign >= 0 ? 1f : -1f);

        // Search progressively wider lateral & angled offsets (6..24 cells) that achieve clean LOS to target
        ReadOnlySpan<float> stepDistances = [8f, 12f, 16f, 20f, 24f];
        ScoredCandidate? bestLos = null;
        var minClearance = MathF.Max(4f, rangePolicy.MinLandingMonsterClearance);

        for (int sIdx = 0; sIdx < stepDistances.Length; sIdx++)
        {
            var step = stepDistances[sIdx];
            for (int a = 0; a < ContextSlotCount; a++)
            {
                var ang = a * ContextAngleStep;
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

                // Must have unobstructed projectile LOS to target from landing point!
                if (!AStarPathfinder.HasProjectileLineOfSight(
                        terrain.Walkable, terrain.Width, terrain.Height,
                        (int)MathF.Round(cand.X), (int)MathF.Round(cand.Y),
                        (int)MathF.Round(targetPos.X), (int)MathF.Round(targetPos.Y)))
                    continue;

                // Must NOT land in any multi-shape hazard
                if (IsInsideAnyHazard(cand, hazards, evasionPolicy.BaseHazardMargin))
                    continue;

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

                if (rangePolicy.PreferredMinRange >= 18f
                    && dist >= 20f
                    && newTargetDist < MathF.Min(rangePolicy.PreferredMinRange - 2f, 20f))
                    score -= 900f;

                if (!isMonsterSafe && rangePolicy.ForbidRollIntoMonsters)
                    score -= 600f;

                if (keepoutPoints is { Count: > 0 })
                {
                    for (int kIdx = 0; kIdx < keepoutPoints.Count; kIdx++)
                    {
                        var kpDist = Vector2.Distance(cand, keepoutPoints[kIdx]);
                        if (kpDist < KeepoutRadiusCells)
                            score -= (KeepoutRadiusCells - kpDist) * KeepoutPenaltyWeight;
                    }
                }

                if (cliffHazardPoints is { Count: > 0 })
                {
                    var curCliffMin = MinMonsterDist(playerGrid, cliffHazardPoints);
                    var candCliffMin = MinMonsterDist(cand, cliffHazardPoints);
                    if (candCliffMin < CliffHardRadiusCells)
                    {
                        if (curCliffMin < CliffHardRadiusCells && candCliffMin < curCliffMin - 0.25f)
                            score -= 18000f + (curCliffMin - candCliffMin) * 400f;
                        else if (curCliffMin >= CliffHardRadiusCells)
                            score -= 14000f + (CliffHardRadiusCells - candCliffMin) * 300f;
                        else
                            score -= (CliffHardRadiusCells - candCliffMin) * 180f;
                    }
                    if (curCliffMin < CliffSoftRadiusCells && candCliffMin > curCliffMin + 0.5f)
                        score += 1200f + MathF.Min(candCliffMin - curCliffMin, 16f) * 80f;
                }

                if (unpulledMobPositions is { Count: > 0 })
                {
                    var curU = MinMonsterDist(playerGrid, unpulledMobPositions);
                    var candU = MinMonsterDist(cand, unpulledMobPositions);
                    if (candU < 48f && candU < curU - 0.5f)
                        score -= (48f - candU) * 18f + (curU - candU) * 45f;
                }
                if (arenaOriginPos is { } breakoutArena)
                {
                    var curA = Vector2.Distance(playerGrid, breakoutArena);
                    var candA = Vector2.Distance(cand, breakoutArena);
                    if (minMobDist >= MathF.Max(rangePolicy.PreferredMinRange, 20f))
                    {
                        if (candA > 85f && candA > curA + 0.5f)
                            score -= (candA - 85f) * 20f + (candA - curA) * 45f;
                        else if (curA > 85f && candA < curA - 0.5f)
                            score += 110f + MathF.Min(curA - candA, 16f) * 18f;
                    }
                    else if (curA > 75f && candA > curA + 0.5f)
                    {
                        score -= (candA - curA) * 32f;
                    }
                }

                score += Vector2.Dot(d, perp) * 18f;
                var losOpenness = ComputeOpenSpaceScore(terrain, cand);
                score += losOpenness * (evasionPolicy.WallClearanceWeight * 10f);
                if (losOpenness < 0.45f)
                    score -= (0.45f - losOpenness) * 350f;

                if (bestLos is null || score > bestLos.Value.Score)
                    bestLos = new ScoredCandidate(cand, step, score, isMonsterSafe, minMobDist, nearbyCount);
            }
        }

        if (bestLos is { } b)
        {
            if (rangePolicy.PreferredMinRange >= 18f)
            {
                var curDist = Vector2.Distance(playerGrid, targetPos);
                var nextDist = Vector2.Distance(b.Point, targetPos);
                if (curDist >= 20f && nextDist < MathF.Min(rangePolicy.PreferredMinRange - 2f, 20f))
                {
                    return new TacticalMovePlan(PositioningMoveKind.NoSafeEscape, playerGrid, true, false,
                        b.MinMonsterDist, b.NearbyEnemies, 0f, "refused_los_close_in");
                }
            }

            return new TacticalMovePlan(
                PositioningMoveKind.WalkKite, b.Point, true, b.IsMonsterSafe, b.MinMonsterDist, b.NearbyEnemies, b.StepDist,
                $"los_reposition(step={b.StepDist:F0},minMob={b.MinMonsterDist:F1})");
        }

        return new TacticalMovePlan(PositioningMoveKind.NoSafeEscape, playerGrid, false, false, 0f, 0, 0f, "no_los_reposition_found");
    }

    private static bool IsStaticGroundFireHazard(GroundHazard h)
    {
        if (h.IsFromActorAction || h.Velocity.LengthSquared() >= 16f)
            return false;
        var name = h.ShortName ?? "";
        return name.Contains("BurningWallEdge", StringComparison.OrdinalIgnoreCase)
            || name.Contains("LitBrazierOuter", StringComparison.OrdinalIgnoreCase)
            || name.Contains("FillGroundFire", StringComparison.OrdinalIgnoreCase)
            || name.Contains("ForsakenSonFlameWall", StringComparison.OrdinalIgnoreCase)
            || name.Contains("GroundDegen:VSGE", StringComparison.OrdinalIgnoreCase)
            || name.Contains("BloodPool:VSGE", StringComparison.OrdinalIgnoreCase)
            || name.Contains("TitanBossFlameWalk", StringComparison.OrdinalIgnoreCase)
            || name.Contains("FireWake", StringComparison.OrdinalIgnoreCase);
    }

    private static float ResolveEffectiveTtcMs(GroundHazard hazard)
    {
        if (hazard.TimeToImpactMs > 0f)
            return hazard.TimeToImpactMs;
        if (hazard.IsFromActorAction)
            return 0f; // Active actor action hitbox
        return 180f; // Legacy static ground explosion without explicit TTC -> treat as urgent
    }

    private static Vector2 ComputePreferredEscapeDir(
        Vector2 playerGrid,
        GroundHazard triggerHazard,
        IReadOnlyList<Vector2> monsterPositions,
        Vector2? bossAnchorPos = null,
        Poe2Live.TerrainData? terrain = null,
        Vector2? arenaOriginPos = null,
        int preferredOrbitSign = 1,
        IReadOnlyList<GroundHazard>? allHazards = null)
    {
        var hasFarBoss = bossAnchorPos is { } anchorPt && Vector2.Distance(playerGrid, anchorPt) > 46f;
        var toBossAnchor = hasFarBoss && bossAnchorPos is { } bPt && Vector2.DistanceSquared(bPt, playerGrid) > 0.25f
            ? Vector2.Normalize(bPt - playerGrid)
            : Vector2.Zero;

        // Multi-segment ground burn trail rule (e.g. Draven's FireWake line of 5-8 consecutive circles):
        // Live blackbox proved tangential arena orbit can run PARALLEL down the entire 50-cell FireWake trail (-63 HP)!
        // Fit the trail axis across nearby same-name circles and step PERPENDICULAR to clear all segments in 1 step.
        var isGroundTrail = triggerHazard.ShortName.Contains("FireWake", StringComparison.OrdinalIgnoreCase)
            || triggerHazard.ShortName.Contains("ForsakenSonFlameWall", StringComparison.OrdinalIgnoreCase);
        if (isGroundTrail && allHazards is { Count: > 1 })
        {
            var axisSum = Vector2.Zero;
            Vector2? refDir = null;
            for (var i = 0; i < allHazards.Count; i++)
            {
                var h = allHazards[i];
                if (h.EntityId == triggerHazard.EntityId
                    || !string.Equals(h.ShortName, triggerHazard.ShortName, StringComparison.OrdinalIgnoreCase))
                    continue;
                var delta = h.Grid - triggerHazard.Grid;
                var lenSq = delta.LengthSquared();
                if (lenSq < 4f || lenSq > 784f) // 2..28 cells
                    continue;
                var u = delta / MathF.Sqrt(lenSq);
                if (refDir is null)
                    refDir = u;
                else if (Vector2.Dot(u, refDir.Value) < 0f)
                    u = -u;
                axisSum += u;
            }
            if (axisSum.LengthSquared() > 0.04f)
            {
                var axis = Vector2.Normalize(axisSum);
                var perpA = new Vector2(-axis.Y, axis.X);
                var perpB = new Vector2(axis.Y, -axis.X);
                var scoreA = 0f;
                var scoreB = 0f;
                if (terrain is not null)
                {
                    scoreA += ComputeOpenSpaceScore(terrain, playerGrid + perpA * 10f)
                        + 0.5f * ComputeOpenSpaceScore(terrain, playerGrid + perpA * 18f);
                    scoreB += ComputeOpenSpaceScore(terrain, playerGrid + perpB * 10f)
                        + 0.5f * ComputeOpenSpaceScore(terrain, playerGrid + perpB * 18f);
                }
                if (bossAnchorPos is { } bPosTrail)
                {
                    if (Vector2.Distance(playerGrid + perpA * 10f, bPosTrail) < 15f) scoreA -= 0.8f;
                    if (Vector2.Distance(playerGrid + perpB * 10f, bPosTrail) < 15f) scoreB -= 0.8f;
                }
                if (arenaOriginPos is { } aOrig)
                {
                    scoreA -= Vector2.Distance(playerGrid + perpA * 10f, aOrig) * 0.01f;
                    scoreB -= Vector2.Distance(playerGrid + perpB * 10f, aOrig) * 0.01f;
                }
                return scoreA >= scoreB ? perpA : perpB;
            }
        }

        // Chained feet-targeted ground explosion rule (Asinia Triple Ritual / Draven Ground Slams / Geonor Beams):
        // Never retreat radially away from the Boss into walls/corners where wave #2/#3 pins you dead!
        // Instead orbit tangentially around the open arena center, picking the tangent with highest forward wall-openness
        // and biasing slightly inward whenever outside the open central arena ring.
        if (!isGroundTrail
            && triggerHazard.Shape == HazardShapeKind.Circle
            && triggerHazard.Radius <= 12.5f
            && Vector2.Distance(playerGrid, triggerHazard.Grid) <= 4.5f
            && arenaOriginPos.HasValue
            && Vector2.Distance(playerGrid, arenaOriginPos.Value) > 24f)
        {
            var center = arenaOriginPos ?? bossAnchorPos!.Value;
            var radial = playerGrid - center;
            var radialLen = radial.Length();
            if (radialLen > 2.5f)
            {
                var radUnit = radial / radialLen;
                var towardCenter = -radUnit;
                var tanPos = new Vector2(-radUnit.Y, radUnit.X);
                var tanNeg = new Vector2(radUnit.Y, -radUnit.X);
                var prefTan = preferredOrbitSign >= 0 ? tanPos : tanNeg;
                var altTan = preferredOrbitSign >= 0 ? tanNeg : tanPos;

                var prefScore = 0.12f; // slight continuity bonus so chained waves keep orbiting in one clean arc
                var altScore = 0f;
                if (terrain is not null)
                {
                    prefScore += ComputeOpenSpaceScore(terrain, playerGrid + prefTan * 14f)
                        + 0.6f * ComputeOpenSpaceScore(terrain, playerGrid + prefTan * 24f);
                    altScore += ComputeOpenSpaceScore(terrain, playerGrid + altTan * 14f)
                        + 0.6f * ComputeOpenSpaceScore(terrain, playerGrid + altTan * 24f);
                }
                if (bossAnchorPos is { } bPos)
                {
                    // Prefer the tangent that doesn't walk straight into melee range of the Boss
                    var dPref = Vector2.Distance(playerGrid + prefTan * 12f, bPos);
                    var dAlt = Vector2.Distance(playerGrid + altTan * 12f, bPos);
                    if (dPref < 14f) prefScore -= 0.45f;
                    if (dAlt < 14f) altScore -= 0.45f;
                }
                var chosenTan = prefScore >= altScore ? prefTan : altTan;
                var inwardBias = radialLen > 34f ? 0.30f : (radialLen > 22f ? 0.14f : 0f);
                return Vector2.Normalize(chosenTan * (1f - inwardBias) + towardCenter * inwardBias);
            }
        }

        if (triggerHazard.Shape == HazardShapeKind.Line && triggerHazard.Direction.LengthSquared() > 1e-4f)
        {
            var dir = Vector2.Normalize(triggerHazard.Direction);
            var rel = playerGrid - triggerHazard.Grid;
            var cross = dir.X * rel.Y - dir.Y * rel.X;
            var perpA = new Vector2(-dir.Y, dir.X);
            var perpB = new Vector2(dir.Y, -dir.X);
            // When player is near the centerline (|cross| <= 5.0), keep consistent one-way orbit continuity
            // (preferredOrbitSign) instead of flipping back and forth on sub-cell sign noise, only overriding
            // inward when the preferred side would push past the safe central ring around arenaOriginPos.
            if (MathF.Abs(cross) <= 1.2f)
            {
                var orbitPerp = preferredOrbitSign >= 0 ? perpA : perpB;
                var otherPerp = preferredOrbitSign >= 0 ? perpB : perpA;
                if (arenaOriginPos is { } aCenter)
                {
                    var dOrbit = Vector2.Distance(playerGrid + orbitPerp * 14f, aCenter);
                    var dOther = Vector2.Distance(playerGrid + otherPerp * 14f, aCenter);
                    if (dOrbit > 34f && dOther + 4f < dOrbit)
                        return otherPerp;
                }
                return orbitPerp;
            }
            if (MathF.Abs(cross) > 0.25f)
            {
                var wallNormal = cross > 0f ? perpA : perpB;
                // Azarian perimeter border glide: never walk straight radially toward Azarian when grazing a border
                // (V34 Att3 inc_120054 -393HP: pure +X wall escape locked ang=133->129.5 deg straight into Flame Fan!).
                // Blend 55% inward wall normal + 45% one-way tangential glide around Azarian!
                if (string.Equals(triggerHazard.ShortName, "ForsakenSonBurningWallEdge", StringComparison.OrdinalIgnoreCase)
                    && bossAnchorPos is { } bWall)
                {
                    var fromBoss = playerGrid - bWall;
                    if (fromBoss.LengthSquared() > 1f)
                    {
                        var rad = Vector2.Normalize(fromBoss);
                        var tan = preferredOrbitSign >= 0 ? new Vector2(-rad.Y, rad.X) : new Vector2(rad.Y, -rad.X);
                        var glide = wallNormal * 0.55f + tan * 0.45f;
                        if (glide.LengthSquared() > 0.04f)
                            return Vector2.Normalize(glide);
                    }
                }
                return wallNormal;
            }
            if (hasFarBoss)
                return Vector2.Dot(perpA, toBossAnchor) >= Vector2.Dot(perpB, toBossAnchor) ? perpA : perpB;
            var awayMobs = ComputeAwayFromMonstersDir(playerGrid, monsterPositions);
            return Vector2.Dot(perpA, awayMobs) >= Vector2.Dot(perpB, awayMobs) ? perpA : perpB;
        }

        if (triggerHazard.Shape == HazardShapeKind.Cone && triggerHazard.Direction.LengthSquared() > 1e-4f)
        {
            var dir = Vector2.Normalize(triggerHazard.Direction);
            var rel = playerGrid - triggerHazard.Grid;
            var len = triggerHazard.Length > 0.5f ? triggerHazard.Length : MathF.Max(triggerHazard.Radius, 12f);
            // 2D Sector SDF negative gradient: across the cone interior (up to 90% of cone length),
            // exit tangentially (perpendicular to the cone axis) instead of retreating radially down the cone centerline.
            if (rel.Length() < len * 0.90f)
            {
                var cross = dir.X * rel.Y - dir.Y * rel.X;
                var perpA = new Vector2(-dir.Y, dir.X);
                var perpB = new Vector2(dir.Y, -dir.X);
                // Match Line centerline tie-breaking: commit to preferredOrbitSign inside the middle band
                // (|cross| <= 5.0) while respecting compact arena bounds so cone escapes roll cleanly 90-deg sideways.
                if (preferredOrbitSign != 0 && MathF.Abs(cross) <= 1.2f)
                {
                    var orbitPerp = preferredOrbitSign > 0 ? perpA : perpB;
                    var otherPerp = preferredOrbitSign > 0 ? perpB : perpA;
                    if (arenaOriginPos is { } aCenter)
                    {
                        var dOrbit = Vector2.Distance(playerGrid + orbitPerp * 14f, aCenter);
                        var dOther = Vector2.Distance(playerGrid + otherPerp * 14f, aCenter);
                        if (dOrbit > 34f && dOther + 4f < dOrbit)
                            return otherPerp;
                    }
                    return orbitPerp;
                }
                if (MathF.Abs(cross) > 0.35f)
                    return cross > 0f ? perpA : perpB;
                if (hasFarBoss)
                    return Vector2.Dot(perpA, toBossAnchor) >= Vector2.Dot(perpB, toBossAnchor) ? perpA : perpB;
                var awayMobs = ComputeAwayFromMonstersDir(playerGrid, monsterPositions);
                return Vector2.Dot(perpA, awayMobs) >= Vector2.Dot(perpB, awayMobs) ? perpA : perpB;
            }
        }

        var awayFromTrigger = playerGrid - triggerHazard.Grid;
        if (awayFromTrigger.LengthSquared() > 1e-4f)
        {
            var rawAway = Vector2.Normalize(awayFromTrigger);
            // Azarian close-range spin bubble: NEVER retreat purely radially along the Boss's aim line
            // (inc_20261229_111833 -297HP: angular velocity stayed ~0 deg/s for 963ms while backing straight out,
            // eating a 0ms-spawn Flame Fan dead-center!). Combine 72% one-way tangential orbit + 28% radial separation.
            if (string.Equals(triggerHazard.ShortName, "ForsakenSonMeleeSpin", StringComparison.OrdinalIgnoreCase))
            {
                var perpA = new Vector2(-rawAway.Y, rawAway.X);
                var perpB = new Vector2(rawAway.Y, -rawAway.X);
                var orbitPerp = preferredOrbitSign >= 0 ? perpA : perpB;
                var otherPerp = preferredOrbitSign >= 0 ? perpB : perpA;
                if (arenaOriginPos is { } aCenterSpin)
                {
                    var dOrbit = Vector2.Distance(playerGrid + orbitPerp * 14f, aCenterSpin);
                    var dOther = Vector2.Distance(playerGrid + otherPerp * 14f, aCenterSpin);
                    if (dOrbit > 36f && dOther + 4f < dOrbit)
                        orbitPerp = otherPerp;
                }
                return Vector2.Normalize(orbitPerp * 0.72f + rawAway * 0.28f);
            }
            if (hasFarBoss && Vector2.Dot(rawAway, toBossAnchor) < -0.35f)
            {
                var perpA = new Vector2(-toBossAnchor.Y, toBossAnchor.X);
                var perpB = new Vector2(toBossAnchor.Y, -toBossAnchor.X);
                var chosenPerp = Vector2.Dot(perpA, rawAway) >= Vector2.Dot(perpB, rawAway) ? perpA : perpB;
                return Vector2.Normalize(chosenPerp * 0.72f + toBossAnchor * 0.69f);
            }
            return rawAway;
        }
        return hasFarBoss ? toBossAnchor : ComputeAwayFromMonstersDir(playerGrid, monsterPositions);
    }

    private static Vector2 ComputeTangentialOrInwardKiteDir(
        Vector2 player,
        IReadOnlyList<Vector2> monsters,
        Vector2 toBossAnchor)
    {
        var awayMobs = ComputeAwayFromMonstersDir(player, monsters);
        if (Vector2.Dot(awayMobs, toBossAnchor) >= -0.15f)
            return Vector2.Normalize(awayMobs * 0.65f + toBossAnchor * 0.55f);
        var perpA = new Vector2(-toBossAnchor.Y, toBossAnchor.X);
        var perpB = new Vector2(toBossAnchor.Y, -toBossAnchor.X);
        var chosenPerp = Vector2.Dot(perpA, awayMobs) >= Vector2.Dot(perpB, awayMobs) ? perpA : perpB;
        return Vector2.Normalize(chosenPerp * 0.75f + toBossAnchor * 0.55f);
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

    public static float ComputeSweptMinMonsterDist(
        Vector2 origin,
        Vector2 target,
        IReadOnlyList<Vector2> monsters)
    {
        if (monsters.Count == 0)
            return 999f;

        var delta = target - origin;
        var len = delta.Length();
        if (len < 0.25f)
            return MinMonsterDist(target, monsters);

        var samples = Math.Max(4, (int)MathF.Ceiling(len / 2f));
        var minDist = float.PositiveInfinity;
        for (int k = 1; k <= samples; k++)
        {
            var pt = origin + delta * (k / (float)samples);
            var d = MinMonsterDist(pt, monsters);
            if (d < minDist)
                minDist = d;
        }
        return float.IsFinite(minDist) ? minDist : 999f;
    }

    private static float ComputeSweptMinNonAdjacentMonsterDist(
        Vector2 origin,
        Vector2 target,
        IReadOnlyList<Vector2> monsters,
        float adjacentRadius)
    {
        if (monsters.Count == 0)
            return 999f;

        var adjSq = adjacentRadius * adjacentRadius;
        var delta = target - origin;
        var len = delta.Length();
        var samples = len < 0.25f ? 1 : Math.Max(4, (int)MathF.Ceiling(len / 2f));
        var minDist = float.PositiveInfinity;
        for (int i = 0; i < monsters.Count; i++)
        {
            var m = monsters[i];
            if (Vector2.DistanceSquared(origin, m) <= adjSq)
                continue;
            for (int k = 1; k <= samples; k++)
            {
                var pt = origin + delta * (k / (float)samples);
                var d = Vector2.Distance(pt, m);
                if (d < minDist)
                    minDist = d;
            }
        }
        return float.IsFinite(minDist) ? minDist : 999f;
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
}
