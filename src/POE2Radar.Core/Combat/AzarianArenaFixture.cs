using System.Numerics;
using Vector2 = System.Numerics.Vector2;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Core.Pathfinding;

namespace POE2Radar.Core.Combat;

/// <summary>
/// Dedicated geometric safety filter and central-axis Virtual Fixture controller for Azarian, the Forsaken Son
/// (Act 2 Buried Shrines, G2_4_3). Built from the 4 corner <c>ForsakenSonCenser</c> brazier coordinates:
/// <list type="bullet">
///   <item>Forbidden-Region Virtual Fixture: outer wall inset + 4 corner Keep-Out Zones around the braziers.</item>
///   <item>Guidance Virtual Fixture + Invariant Evasion Tube: nominal horizontal central rail through arena center
///         (sits in the 45-deg dead zone between all 4 corner braziers) with bounded transverse sidestep width.</item>
///   <item>Line-of-Fire Keep-Out Safety Filter: rejects positions where <c>Boss -&gt; Player</c> extends through any
///         unlit <c>ForsakenSonCenser</c> within Azarian's Flame Fan cone.</item>
///   <item>Honest 46-cell Ballistic Roll Feasibility Filter: live PoE2 Space dodge rolls travel ~46-49 grid cells
///         over ~800ms un-cancellably; rolls are only approved if the entire 46-cell trajectory lands inside the
///         safe arena clear of corners and fire, otherwise fast walk-sidestep (~45-50 cells/s, 0ms lock) is used.</item>
///   <item>Adversarial Herding &amp; Turnaround Hysteresis: pulls an off-center Azarian back toward the arena center
///         and swaps sides across the central tube before hitting either rail endpoint.</item>
/// </list>
/// </summary>
public readonly record struct AzarianArenaFixture(
    float MinX,
    float MaxX,
    float MinY,
    float MaxY,
    bool NwLit,
    bool NeLit,
    bool SwLit,
    bool SeLit)
{
    public const float RealDodgeRollCells = 46f;
    public const float RollCursorAimCells = 26f;
    public const float InnerWallInsetUnlit = 15.0f;
    public const float InnerWallInsetLit = 24.5f;
    public const float CornerKeepoutRadiusUnlit = 30f;
    public const float CornerKeepoutRadiusLit = 36f;
    public const float BrazierLineOfFireHalfAngleRad = 0.30f; // ~17.2 deg half-angle: protects all 4 corner braziers while keeping central rail corridor wide open for casts
    public const float EvasionTubeHalfWidth = 18.5f;
    public const float IdealRailDistMin = 26f;
    public const float IdealRailDistMax = 35f;

    public Vector2 Center => new((MinX + MaxX) * 0.5f, (MinY + MaxY) * 0.5f);
    public float HalfWidth => (MaxX - MinX) * 0.5f;
    public float HalfHeight => (MaxY - MinY) * 0.5f;

    public Vector2 CornerNW => new(MinX, MinY);
    public Vector2 CornerNE => new(MaxX, MinY);
    public Vector2 CornerSW => new(MinX, MaxY);
    public Vector2 CornerSE => new(MaxX, MaxY);

    public bool WestLit => NwLit || SwLit;
    public bool EastLit => NeLit || SeLit;
    public bool NorthLit => NwLit || NeLit;
    public bool SouthLit => SwLit || SeLit;

    public float SafeMinX => MinX + (WestLit ? InnerWallInsetLit : InnerWallInsetUnlit);
    public float SafeMaxX => MaxX - (EastLit ? InnerWallInsetLit : InnerWallInsetUnlit);
    public float SafeMinY => MinY + (NorthLit ? InnerWallInsetLit : InnerWallInsetUnlit);
    public float SafeMaxY => MaxY - (SouthLit ? InnerWallInsetLit : InnerWallInsetUnlit);

    public static AzarianArenaFixture? TryCreate(
        IReadOnlyList<Poe2Live.EntityDot> entities,
        TargetVelocityTracker? velocityTracker,
        Vector2? bossGrid)
    {
        float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
        float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
        int censerCount = 0;
        List<Vector2>? litBraziers = null;

        for (int i = 0; i < entities.Count; i++)
        {
            var e = entities[i];
            if (e.Metadata is null) continue;
            if (e.Metadata.Contains("ForsakenSonCenser", StringComparison.OrdinalIgnoreCase))
            {
                if (e.Grid.X < minX) minX = e.Grid.X;
                if (e.Grid.X > maxX) maxX = e.Grid.X;
                if (e.Grid.Y < minY) minY = e.Grid.Y;
                if (e.Grid.Y > maxY) maxY = e.Grid.Y;
                censerCount++;
            }
            else if (e.Metadata.Contains("ForsakenSonFillGroundFire", StringComparison.OrdinalIgnoreCase))
            {
                litBraziers ??= new List<Vector2>(4);
                litBraziers.Add(e.Grid);
            }
        }

        bool valid = censerCount >= 4 && (maxX - minX) >= 55f && (maxY - minY) >= 55f;
        if (valid)
        {
            velocityTracker?.UpdateAzarianCenserBounds(minX, maxX, minY, maxY);
        }
        else if (velocityTracker?.GetAzarianCenserBounds() is { } cached)
        {
            var cx = (cached.MinX + cached.MaxX) * 0.5f;
            var cy = (cached.MinY + cached.MaxY) * 0.5f;
            if (!bossGrid.HasValue || (MathF.Abs(bossGrid.Value.X - cx) <= 140f && MathF.Abs(bossGrid.Value.Y - cy) <= 140f))
            {
                minX = cached.MinX;
                maxX = cached.MaxX;
                minY = cached.MinY;
                maxY = cached.MaxY;
                valid = true;
            }
        }

        if (!valid)
            return null;

        bool nwLit = false, neLit = false, swLit = false, seLit = false;
        if (litBraziers is not null)
        {
            var cx = (minX + maxX) * 0.5f;
            var cy = (minY + maxY) * 0.5f;
            for (int i = 0; i < litBraziers.Count; i++)
            {
                var lb = litBraziers[i];
                if (lb.X <= cx && lb.Y <= cy) nwLit = true;
                else if (lb.X > cx && lb.Y <= cy) neLit = true;
                else if (lb.X <= cx && lb.Y > cy) swLit = true;
                else seLit = true;
            }
        }
        if (velocityTracker is not null)
        {
            var latched = velocityTracker.UpdateAndGetAzarianLitBrazierMask(nwLit, neLit, swLit, seLit);
            nwLit = (latched & 1) != 0;
            neLit = (latched & 2) != 0;
            swLit = (latched & 4) != 0;
            seLit = (latched & 8) != 0;
        }

        return new AzarianArenaFixture(minX, maxX, minY, maxY, nwLit, neLit, swLit, seLit);
    }

    /// <summary>
    /// Forbidden-Region Virtual Fixture: true iff <paramref name="pt"/> stays inside the fire-free central
    /// bounding box AND outside all 4 corner Keep-Out Zones around the <c>ForsakenSonCenser</c> braziers.
    /// </summary>
    public bool IsInsideSafeArena(Vector2 pt, float extraMargin = 0f)
    {
        if (pt.X < SafeMinX + extraMargin || pt.X > SafeMaxX - extraMargin
            || pt.Y < SafeMinY + extraMargin || pt.Y > SafeMaxY - extraMargin)
            return false;

        if (Vector2.Distance(pt, CornerNW) < (NwLit ? CornerKeepoutRadiusLit : CornerKeepoutRadiusUnlit) + extraMargin)
            return false;
        if (Vector2.Distance(pt, CornerNE) < (NeLit ? CornerKeepoutRadiusLit : CornerKeepoutRadiusUnlit) + extraMargin)
            return false;
        if (Vector2.Distance(pt, CornerSW) < (SwLit ? CornerKeepoutRadiusLit : CornerKeepoutRadiusUnlit) + extraMargin)
            return false;
        if (Vector2.Distance(pt, CornerSE) < (SeLit ? CornerKeepoutRadiusLit : CornerKeepoutRadiusUnlit) + extraMargin)
            return false;

        return true;
    }

    /// <summary>
    /// Roll-safe arena check: grants up to 4.5 cells of extra flexibility on UNLIT walls/corners, but enforces
    /// STRICT 0-margin clearance on every LIT wall/corner so i-frame rolls never land inside burning ground
    /// and re-ignite the player for -19 HP/s (V52 Att 1 t=9s @(1047,2130))!
    /// </summary>
    public bool IsInsideSafeArenaForRoll(Vector2 pt)
    {
        float unlitSlack = -4.5f;
        if (pt.X < SafeMinX + (WestLit ? 0f : unlitSlack) || pt.X > SafeMaxX - (EastLit ? 0f : unlitSlack)
            || pt.Y < SafeMinY + (NorthLit ? 0f : unlitSlack) || pt.Y > SafeMaxY - (SouthLit ? 0f : unlitSlack))
            return false;

        if (Vector2.Distance(pt, CornerNW) < (NwLit ? CornerKeepoutRadiusLit : CornerKeepoutRadiusUnlit + unlitSlack))
            return false;
        if (Vector2.Distance(pt, CornerNE) < (NeLit ? CornerKeepoutRadiusLit : CornerKeepoutRadiusUnlit + unlitSlack))
            return false;
        if (Vector2.Distance(pt, CornerSW) < (SwLit ? CornerKeepoutRadiusLit : CornerKeepoutRadiusUnlit + unlitSlack))
            return false;
        if (Vector2.Distance(pt, CornerSE) < (SeLit ? CornerKeepoutRadiusLit : CornerKeepoutRadiusUnlit + unlitSlack))
            return false;

        return true;
    }

    /// <summary>
    /// Minimum signed clearance (in grid cells) to the nearest Forbidden-Region boundary (wall inset or corner KOZ).
    /// Positive = safely inside; negative = violated.
    /// </summary>
    public float ComputeSafeArenaClearance(Vector2 pt)
    {
        float clear = MathF.Min(
            MathF.Min(pt.X - SafeMinX, SafeMaxX - pt.X),
            MathF.Min(pt.Y - SafeMinY, SafeMaxY - pt.Y));

        clear = MathF.Min(clear, Vector2.Distance(pt, CornerNW) - (NwLit ? CornerKeepoutRadiusLit : CornerKeepoutRadiusUnlit));
        clear = MathF.Min(clear, Vector2.Distance(pt, CornerNE) - (NeLit ? CornerKeepoutRadiusLit : CornerKeepoutRadiusUnlit));
        clear = MathF.Min(clear, Vector2.Distance(pt, CornerSW) - (SwLit ? CornerKeepoutRadiusLit : CornerKeepoutRadiusUnlit));
        clear = MathF.Min(clear, Vector2.Distance(pt, CornerSE) - (SeLit ? CornerKeepoutRadiusLit : CornerKeepoutRadiusUnlit));
        return clear;
    }

    /// <summary>
    /// Line-of-Fire Keep-Out Safety Filter: returns true when the ray <c>bossPos -&gt; candidatePos</c> aims into
    /// Azarian's Flame Fan envelope over any still-unlit corner brazier (<c>ForsakenSonCenser</c>), meaning Boss
    /// attacks aimed at the player could shatter that brazier and flood that quadrant with permanent fire.
    /// </summary>
    public bool ViolatesBrazierLineOfFire(Vector2 bossPos, Vector2 candidatePos, float halfAngleRad = BrazierLineOfFireHalfAngleRad)
    {
        var toCand = candidatePos - bossPos;
        var candDist = toCand.Length();
        if (candDist < 1f)
            return false;
        var aimDir = toCand / candDist;
        var cosThresh = MathF.Cos(halfAngleRad);

        bool CheckCorner(Vector2 corner, bool isLit)
        {
            if (isLit)
                return false;
            var toCorner = corner - bossPos;
            var cornerDist = toCorner.Length();
            if (cornerDist < 2f || cornerDist > 105f)
                return false;
            var dot = Vector2.Dot(aimDir, toCorner / cornerDist);
            // Only dangerous when the brazier lies along/behind the player's line of fire (or player stands next to it)
            return dot >= cosThresh && candDist <= cornerDist + 10f;
        }

        return CheckCorner(CornerNW, NwLit)
            || CheckCorner(CornerNE, NeLit)
            || CheckCorner(CornerSW, SwLit)
            || CheckCorner(CornerSE, SeLit);
    }

    /// <summary>
    /// Honest ballistic verification for a real PoE2 <c>Space</c> Dodge Roll (~46 grid cells, ~800ms lock).
    /// Approves a roll ONLY if the entire 46-cell trajectory stays on walkable terrain, avoids Boss body-collision,
    /// and lands cleanly inside the safe arena clear of all 4 corner braziers and burning fire walls.
    /// </summary>
    public bool IsBallisticRollSafe(
        Vector2 playerPos,
        Vector2 unitDir,
        Poe2Live.TerrainData? terrain,
        IReadOnlyList<GroundHazard> hazards,
        Vector2? bossPos,
        float rollCells = RealDodgeRollCells)
    {
        if (unitDir.LengthSquared() < 0.5f)
            return false;
        var dir = Vector2.Normalize(unitDir);
        var pGx = (int)MathF.Round(playerPos.X);
        var pGy = (int)MathF.Round(playerPos.Y);

        ReadOnlySpan<float> sampleDists = [10f, 20f, 30f, 38f, rollCells];
        for (int i = 0; i < sampleDists.Length; i++)
        {
            var pt = playerPos + dir * sampleDists[i];
            if (terrain is not null)
            {
                var gx = (int)MathF.Round(pt.X);
                var gy = (int)MathF.Round(pt.Y);
                if (!terrain.IsWalkable(gx, gy))
                    return false;
                if (i == sampleDists.Length - 1
                    && terrain.IsWalkable(pGx, pGy)
                    && !AStarPathfinder.HasLineOfSight(terrain.Walkable, terrain.Width, terrain.Height, pGx, pGy, gx, gy))
                    return false;
            }

            // Never roll through the Boss's core hitbox
            if (bossPos is { } bPos && Vector2.Distance(pt, bPos) < 11.5f)
                return false;

            // Final half of roll (30..46 cells) MUST stay strictly clear of lit burning ground & corners
            if (sampleDists[i] >= 30f && !IsInsideSafeArenaForRoll(pt))
                return false;
        }

        // Check actual landing point against persistent burning ground / flame walls (NEVER reject an i-frame roll
        // because landing lies inside the instantaneous 60ms FlameFan/BossEffectWave that will have ALREADY passed
        // harmlessly through PoE2's 350ms dodge-roll i-frames before the roll finishes at t=800ms!).
        var landing = playerPos + dir * rollCells;
        if (!IsInsideSafeArenaForRoll(landing))
            return false;
        if (bossPos is { } bEnd && Vector2.Distance(landing, bEnd) < 16f)
            return false;

        for (int hIdx = 0; hIdx < hazards.Count; hIdx++)
        {
            var h = hazards[hIdx];
            var isInstantWave = h.ShortName.Contains("ForsakenSonFlameFan", StringComparison.OrdinalIgnoreCase)
                || h.ShortName.Contains("BossEffectWave", StringComparison.OrdinalIgnoreCase)
                || h.ShortName.Contains("ForsakenSonSlamLine", StringComparison.OrdinalIgnoreCase);
            if (isInstantWave)
                continue;
            var clear = WorldModel.ComputeHazardClearance(landing, h);
            if (clear <= 1.0f)
                return false;
        }

        return true;
    }

    /// <summary>
    /// Plans a continuous high-angular-velocity (~85 deg/s) walk step strictly inside Azarian's safe brazier-free
    /// central octagon (<see cref="IsInsideSafeArena"/>). Rather than parking stationary on a single point (where
    /// angular velocity drops to ~12 deg/s and zero-telegraph Flame Fans hit dead-center), maintains smooth one-way
    /// tangential motion at 27..35 cells around Azarian, pulls an off-center Azarian back toward arena center
    /// (Adversarial Herding), avoids all 4 corner Keep-Out Zones, and only flips orbit direction when the forward
    /// tangent hits a corner KOZ or active fire hazard. Always walks (NEVER fires a 46-cell Dodge Roll).
    /// </summary>
    public TacticalMovePlan PlanCentralRailMove(
        Vector2 playerGrid,
        Poe2Live.TerrainData? terrain,
        IReadOnlyList<GroundHazard> hazards,
        IReadOnlyList<Vector2> monsterPositions,
        Vector2 bossPos,
        bool bossWindingUp,
        float safetyMargin,
        ref int railSide,
        ref int tubeSidestepSign,
        IReadOnlyList<Vector2>? chargeEffectDirs = null)
    {
        var center = Center;
        if (railSide == 0)
            railSide = playerGrid.X <= bossPos.X ? -1 : 1;
        if (tubeSidestepSign == 0)
            tubeSidestepSign = 1; // serves as latched one-way tangential orbit sign (+1 CCW, -1 CW)

        var railMinX = SafeMinX + 4f;
        var railMaxX = SafeMaxX - 4f;

        // Adversarial Herding railSide update: keep tracking which cardinal half pulls an off-center Boss back to Center
        if (bossPos.X > center.X + 12f)
            railSide = -1;
        else if (bossPos.X < center.X - 12f)
            railSide = 1;
        else if (railSide < 0 && bossPos.X - IdealRailDistMin < railMinX + 2f)
            railSide = 1;
        else if (railSide > 0 && bossPos.X + IdealRailDistMin > railMaxX - 2f)
            railSide = -1;

        var fromBoss = playerGrid - bossPos;
        var bossDist = fromBoss.Length();
        var radUnit = bossDist > 0.5f ? fromBoss / bossDist : new Vector2(railSide, 0f);

        // Compute latched one-way tangential direction around Boss, flipping ONLY when the forward arc
        // would push outside the safe brazier-free central octagon!
        var tanPrimary = tubeSidestepSign >= 0
            ? new Vector2(-radUnit.Y, radUnit.X)
            : new Vector2(radUnit.Y, -radUnit.X);
        var tanAlt = -tanPrimary;

        var fwdProbe = playerGrid + tanPrimary * 18f;
        var altProbe = playerGrid + tanAlt * 18f;
        var fwdClear = ComputeSafeArenaClearance(fwdProbe);
        var altClear = ComputeSafeArenaClearance(altProbe);
        if (fwdClear < 2f && altClear > fwdClear + 4f)
        {
            tubeSidestepSign = -tubeSidestepSign;
            tanPrimary = tanAlt;
        }
        else if (chargeEffectDirs is { Count: > 0 } && altClear >= 1.5f)
        {
            // Live-verified on V47 Att 1 (inc_20261229_134151 -276HP & -403HP): Azarian's 1st glowing flail charge
            // Effect (db=9..14) appears ~1.1s BEFORE the 3-wave Flame Fan erupts! Never walk TOWARD a glowing
            // charge sector — immediately steer around the opposite flank away from it!
            var chargeSum = Vector2.Zero;
            for (int ci = 0; ci < chargeEffectDirs.Count; ci++)
                chargeSum += chargeEffectDirs[ci];
            if (chargeSum.LengthSquared() > 0.04f)
            {
                var chargeAvg = Vector2.Normalize(chargeSum);
                var fwdAnglePt = playerGrid + tanPrimary * 18f - bossPos;
                var altAnglePt = playerGrid + tanAlt * 18f - bossPos;
                var fwdChargeDot = fwdAnglePt.LengthSquared() > 1f ? Vector2.Dot(Vector2.Normalize(fwdAnglePt), chargeAvg) : 0f;
                var altChargeDot = altAnglePt.LengthSquared() > 1f ? Vector2.Dot(Vector2.Normalize(altAnglePt), chargeAvg) : 0f;
                if (fwdChargeDot > 0.40f && altChargeDot < fwdChargeDot - 0.25f)
                {
                    tubeSidestepSign = -tubeSidestepSign;
                    tanPrimary = tanAlt;
                }
            }
        }

        // Compose continuous high-angular-velocity desired direction (omega = v_perp / d):
        // Live-verified on V46 Att 1 (inc_20261229_133704 -216HP@d=66.8, -252HP@d=86.1): Azarian's 3-wave Flame Fan
        // reaches 95+ cells across the entire arena! Retreating far (d=60..86) collapses angular velocity to 16 deg/s
        // and guarantees getting bullseyed. Always keep tight high-omega tangential sweeping at d=26..38 inside the
        // safe central octagon; when Boss is wall-pinned, sweep purely PERPENDICULAR (sideways across midfield at
        // d=36..48) rather than backing straight away along his cone ray!
        var bossDistFromCenter = Vector2.Distance(bossPos, center);
        var bossPinnedAtWall = bossDistFromCenter > 32f;
        float radialWeight = bossDist < IdealRailDistMin
            ? 0.42f
            : (bossPinnedAtWall
                ? (bossDist < 34f ? 0.25f : (bossDist > 52f ? -0.22f : 0f))
                : (bossDist > IdealRailDistMax + 6f ? -0.34f : (bossDist > IdealRailDistMax ? -0.18f : 0f)));
        var desiredDir = tanPrimary * (1f - MathF.Abs(radialWeight) * 0.45f) + radUnit * radialWeight;

        var toCenter = center - playerGrid;
        var distToCenter = toCenter.Length();
        var centerTriggerR = bossPinnedAtWall ? 24f : 26f;
        if (distToCenter > centerTriggerR)
        {
            var centerW = distToCenter > 34f ? 0.50f : 0.25f;
            desiredDir = Vector2.Normalize(desiredDir) * (1f - centerW) + (toCenter / distToCenter) * centerW;
        }
        if (desiredDir.LengthSquared() < 1e-4f)
            desiredDir = tanPrimary;
        else
            desiredDir = Vector2.Normalize(desiredDir);

        // Evaluate 24 walk angles x 3 step radii inside the Forbidden-Region Virtual Fixture
        var bestPt = Vector2.Zero;
        var bestScore = float.NegativeInfinity;
        var bestMinMob = 0f;
        var found = false;

        var pGx = (int)MathF.Round(playerGrid.X);
        var pGy = (int)MathF.Round(playerGrid.Y);
        var startWalkable = terrain is not null && terrain.IsWalkable(pGx, pGy);
        var curSafeClear = ComputeSafeArenaClearance(playerGrid);
        ReadOnlySpan<float> stepDists = [18f, 24f, 12f];
        const int angleCount = 24;
        const float angleStep = MathF.PI * 2f / angleCount;

        for (int s = 0; s < stepDists.Length; s++)
        {
            var step = stepDists[s];
            for (int a = 0; a < angleCount; a++)
            {
                var ang = a * angleStep;
                var dir = new Vector2(MathF.Cos(ang), MathF.Sin(ang));
                var cand = playerGrid + dir * step;

                if (!IsSegmentWalkable(terrain, playerGrid, pGx, pGy, startWalkable, cand))
                    continue;

                var candSafeClear = ComputeSafeArenaClearance(cand);
                if (curSafeClear >= 0f && candSafeClear < 0f)
                    continue;
                if (curSafeClear < 0f && candSafeClear <= curSafeClear + 1.5f)
                    continue;

                // Hard Boss melee clearance along movement segment (never walk into 25-cell flail spin!)
                var bossMidDist = DistancePointToSegment(bossPos, playerGrid, cand);
                if (bossMidDist < 20f && bossDist >= 20f)
                    continue;

                var hazPenalty = EvaluateSegmentHazards(playerGrid, cand, hazards, safetyMargin, exitingHazardId: 0, out var hardBlocked);
                if (hardBlocked)
                    continue;

                var dBoss = Vector2.Distance(cand, bossPos);
                var dCenter = Vector2.Distance(cand, center);
                var perpMag = MathF.Abs(radUnit.X * dir.Y - radUnit.Y * dir.X);
                var dotTan = Vector2.Dot(dir, tanPrimary);
                var dotRad = Vector2.Dot(dir, radUnit);

                float score = Vector2.Dot(dir, desiredDir) * 85f
                    + dotTan * 42f
                    + perpMag * (bossWindingUp ? 65f : 32f)
                    - hazPenalty;

                // Strongly forbid collinear retreat or walking straight toward Boss on windup
                if (bossWindingUp && MathF.Abs(dotRad) > 0.55f)
                    score -= MathF.Abs(dotRad) * 90f;

                // Sweet-spot band: 26..35 cells in midfield; when Boss is wall-pinned, stay at 34..48 in central
                // midfield sweeping laterally (high angular velocity!) instead of retreating to d=65..86!
                if (bossPinnedAtWall)
                {
                    if (dBoss < 34f)
                        score -= (34f - dBoss) * 10f;
                    else if (dBoss > 50f)
                        score -= (dBoss - 50f) * 6.5f;
                    else
                        score += 24f;
                    if (dCenter > 28f)
                        score -= (dCenter - 28f) * 10f;
                }
                else
                {
                    if (dBoss < IdealRailDistMin)
                        score -= (IdealRailDistMin - dBoss) * 16f;
                    else if (dBoss > IdealRailDistMax)
                        score -= (dBoss - IdealRailDistMax) * 7.5f;
                    else
                        score += 24f;
                    if (dCenter > 34f)
                        score -= (dCenter - 34f) * 10f;
                }

                // Keep LOF preference strong during continuous sweep so Boss flames stay off unlit corner braziers
                if (ViolatesBrazierLineOfFire(bossPos, cand))
                    score -= 55f;

                // Glowing Charge-Effect Sector Avoidance (V47 -276HP & -403HP fix): never walk into +/-63 deg of
                // Azarian's active db=9..14 flail charge Effect!
                if (chargeEffectDirs is { Count: > 0 } && dBoss > 2f)
                {
                    var candBossDir = (cand - bossPos) / dBoss;
                    for (int ci = 0; ci < chargeEffectDirs.Count; ci++)
                    {
                        var cDot = Vector2.Dot(candBossDir, chargeEffectDirs[ci]);
                        if (cDot > 0.45f)
                            score -= (cDot - 0.45f) * 340f;
                    }
                }

                score += MathF.Min(candSafeClear, 14f) * 1.6f;

                if (score > bestScore)
                {
                    bestScore = score;
                    bestPt = cand;
                    bestMinMob = ComputeMinDist(cand, monsterPositions, bossPos);
                    found = true;
                }
            }
        }

        if (!found)
        {
            var fallbackPt = distToCenter > 4f
                ? playerGrid + (toCenter / distToCenter) * MathF.Min(16f, distToCenter)
                : center;
            return new TacticalMovePlan(
                PositioningMoveKind.OrbitStrafe,
                fallbackPt,
                true,
                true,
                ComputeMinDist(fallbackPt, monsterPositions, bossPos),
                0,
                0f,
                $"azarian_rail_recenter(side={railSide})");
        }

        var tag = bossWindingUp
            ? $"azarian_sweep_windup(sign={tubeSidestepSign},d={Vector2.Distance(bestPt, bossPos):F0})"
            : $"azarian_safe_sweep(sign={tubeSidestepSign},d={Vector2.Distance(bestPt, bossPos):F0})";

        return new TacticalMovePlan(
            PositioningMoveKind.OrbitStrafe,
            bestPt,
            true,
            true,
            bestMinMob,
            0,
            bestScore,
            tag);
    }

    /// <summary>
    /// Plans a constrained hazard escape inside Azarian's arena:
    /// <list type="number">
    ///   <item>Walk-first perpendicular sidestep inside the safe brazier-free arena (zero 46-cell overshoot, 0ms lock).</item>
    ///   <item>Approves <see cref="PositioningMoveKind.RollEscape"/> ONLY for imminent lethal cones/waves
    ///         (<c>ForsakenSonFlameFan</c>, <c>ForsakenSonSlamLine</c>, <c>BossEffectWave</c> with <c>ttc &lt;= 220ms</c>
    ///         and high walk-exit time) AND ONLY when <see cref="IsBallisticRollSafe"/> verifies the entire 46-cell
    ///         trajectory lands inside the safe arena! Aim cursor is placed 26 cells away for exact aim fidelity.</item>
    /// </list>
    /// </summary>
    public TacticalMovePlan PlanSafeEscape(
        Vector2 playerGrid,
        Poe2Live.TerrainData? terrain,
        IReadOnlyList<GroundHazard> hazards,
        GroundHazard triggerHazard,
        IReadOnlyList<Vector2> monsterPositions,
        Vector2? bossPos,
        float safetyMargin,
        bool canRoll,
        ref int tubeSidestepSign,
        bool allowBallisticRoll = false,
        IReadOnlyList<Vector2>? chargeEffectDirs = null)
    {
        var center = Center;
        var pGx = (int)MathF.Round(playerGrid.X);
        var pGy = (int)MathF.Round(playerGrid.Y);
        var startWalkable = terrain is not null && terrain.IsWalkable(pGx, pGy);
        var curSafeClear = ComputeSafeArenaClearance(playerGrid);
        var curTrigClear = WorldModel.ComputeHazardClearance(playerGrid, triggerHazard);

        var isFlameFan = triggerHazard.ShortName.Contains("ForsakenSonFlameFan", StringComparison.OrdinalIgnoreCase);
        var isSlamLine = triggerHazard.ShortName.Contains("ForsakenSonSlamLine", StringComparison.OrdinalIgnoreCase);
        var isBossWave = triggerHazard.ShortName.Contains("BossEffectWave", StringComparison.OrdinalIgnoreCase)
            || triggerHazard.ShortName.Contains("BossEffect", StringComparison.OrdinalIgnoreCase);
        var isMeleeSpin = triggerHazard.ShortName.Contains("ForsakenSonMeleeSpin", StringComparison.OrdinalIgnoreCase);
        var isWallOrGroundFire = triggerHazard.ShortName.Contains("BurningWallEdge", StringComparison.OrdinalIgnoreCase)
            || triggerHazard.ShortName.Contains("FlameWall", StringComparison.OrdinalIgnoreCase)
            || triggerHazard.ShortName.Contains("FillGroundFire", StringComparison.OrdinalIgnoreCase);

        // Compute ideal perpendicular escape axis for Cone / Line hazards (Homicidal Chauffeur sidestep)
        // Latch to tubeSidestepSign continuity AND check curved-inward arc before ever flipping sign so we NEVER
        // execute a 180-deg suicide U-turn back across the cone centerline (V44 Tick 139 inc_132057)!
        var bossPinnedEscape = bossPos is { } bPinEsc && Vector2.Distance(bPinEsc, center) > 30f;
        var curPlayerConeCross = 0f;
        Vector2 preferredDir;
        if (triggerHazard.Shape is HazardShapeKind.Cone or HazardShapeKind.Line
            && triggerHazard.Direction.LengthSquared() > 1e-4f
            && !isWallOrGroundFire)
        {
            var axis = Vector2.Normalize(triggerHazard.Direction);
            var rel = playerGrid - triggerHazard.Grid;
            var cross = axis.X * rel.Y - axis.Y * rel.X;
            curPlayerConeCross = cross;
            var perpA = new Vector2(-axis.Y, axis.X);
            var perpB = new Vector2(axis.Y, -axis.X);
            var latchedPerp = tubeSidestepSign >= 0 ? perpA : perpB;
            var otherPerp = -latchedPerp;

            var toCenDir = Vector2.DistanceSquared(center, playerGrid) > 4f
                ? Vector2.Normalize(center - playerGrid)
                : Vector2.Zero;
            var latchedCurved = toCenDir != Vector2.Zero
                ? Vector2.Normalize(latchedPerp * 0.78f + toCenDir * 0.62f)
                : latchedPerp;
            var clearLatched = MathF.Max(
                ComputeSafeArenaClearance(playerGrid + latchedPerp * 18f),
                ComputeSafeArenaClearance(playerGrid + latchedCurved * 18f));
            var clearOther = ComputeSafeArenaClearance(playerGrid + otherPerp * 18f);
            var stronglyOnOtherSide = MathF.Abs(cross) > 7.5f
                && Vector2.Dot(cross > 0f ? perpA : perpB, otherPerp) > 0f
                && clearOther >= 1f;
            // Never flip across the centerline if we are already on the latchedPerp side of the cone!
            var alreadyOnLatchedSide = MathF.Abs(cross) >= 2.5f
                && Vector2.Dot(cross > 0f ? perpA : perpB, latchedPerp) > 0f;
            if ((!alreadyOnLatchedSide && clearLatched < 1f && clearOther > clearLatched + 4f) || stronglyOnOtherSide)
            {
                tubeSidestepSign = -tubeSidestepSign;
                preferredDir = otherPerp;
            }
            else if (isFlameFan)
            {
                // Pure high-omega tangential flank sidestep (NEVER back straight away down the 105-cell cone ray!):
                // When d > 32, angle slightly inward (-0.22 * axis) toward Boss's flank to boost angular velocity >100 deg/s!
                var flankDir = rel.Length() > 32f && !bossPinnedEscape
                    ? Vector2.Normalize(latchedPerp * 0.96f - axis * 0.28f)
                    : latchedPerp;
                preferredDir = ComputeSafeArenaClearance(playerGrid + flankDir * 18f) < 1f
                    ? latchedCurved
                    : flankDir;
            }
            else
            {
                preferredDir = ComputeSafeArenaClearance(playerGrid + latchedPerp * 18f) < 1f
                    ? latchedCurved
                    : latchedPerp;
            }
        }
        else if (isWallOrGroundFire)
        {
            var toCenter = center - playerGrid;
            preferredDir = toCenter.LengthSquared() > 1f ? Vector2.Normalize(toCenter) : Vector2.UnitX;
        }
        else if (isMeleeSpin && bossPos is { } bSpin)
        {
            // Latched one-way tangential + outward separation (zero left-right ping-pong!)
            var away = playerGrid - bSpin;
            var awayDir = away.LengthSquared() > 1f ? Vector2.Normalize(away) : new Vector2(-1f, 0f);
            var perpLatched = tubeSidestepSign >= 0 ? new Vector2(-awayDir.Y, awayDir.X) : new Vector2(awayDir.Y, -awayDir.X);
            var perpOther = -perpLatched;
            var candLatched = Vector2.Normalize(perpLatched * 0.68f + awayDir * 0.73f);
            var candOther = Vector2.Normalize(perpOther * 0.68f + awayDir * 0.73f);
            if (ComputeSafeArenaClearance(playerGrid + candLatched * 18f) < 1f
                && ComputeSafeArenaClearance(playerGrid + candOther * 18f) > ComputeSafeArenaClearance(playerGrid + candLatched * 18f) + 4f)
            {
                tubeSidestepSign = -tubeSidestepSign;
                preferredDir = candOther;
            }
            else
            {
                preferredDir = candLatched;
            }
        }
        else
        {
            var away = playerGrid - triggerHazard.Grid;
            preferredDir = away.LengthSquared() > 1f ? Vector2.Normalize(away) : Vector2.Normalize(center - playerGrid);
        }

        // Measure honest walk exit time (live walk speed ~45 cells/s)
        var walkExitMs = WorldModel.ComputeHazardExitTimeMs(playerGrid, triggerHazard, moveSpeedCellsPerSec: 42f, safetyMarginCells: 2.0f);
        var effTtcMs = triggerHazard.TimeToImpactMs > 0f ? triggerHazard.TimeToImpactMs : 300f;

        // 1) Precision I-Frame Sideways/Flank Roll for erupted imminent lethal waves (ttc <= 200ms — live V50/V51
        //    proved 10/10 Space rolls took 0 damage while BossEffectWave(ttc=150ms,exit=32ms) and SlamLine(ttc=60ms)
        //    killed walk escapes!) AND imminent high-speed BossCharge (ttc <= 260ms).
        //    Strictly gated by IsBallisticRollSafe (46-cell trajectory stays clear of Boss body, all 4 corner
        //    braziers, and persistent burning ground) and Dot in [-0.82, 0.45] (never backward or head-on!).
        //    BurningWallEdge, FlameWall, MeleeSpin, and early 520ms charge nodes remain 100% walk-only!
        var isBossCharge = triggerHazard.ShortName.Contains("BossCharge", StringComparison.OrdinalIgnoreCase);
        var rollJustified = allowBallisticRoll
            && canRoll
            && !isWallOrGroundFire
            && !isMeleeSpin
            && (((isFlameFan || isSlamLine || isBossWave) && effTtcMs <= 200f)
                || (isBossCharge && effTtcMs <= 260f && walkExitMs > effTtcMs + 30f));

        if (rollJustified)
        {
            Vector2? bestRollDir = null;
            float bestRollScore = float.NegativeInfinity;
            const int rollAngles = 24;
            const float rollStep = MathF.PI * 2f / rollAngles;
            var coneAxis = triggerHazard.Direction.LengthSquared() > 1e-4f
                ? Vector2.Normalize(triggerHazard.Direction)
                : Vector2.Zero;

            for (int a = 0; a < rollAngles; a++)
            {
                var ang = a * rollStep;
                var dir = new Vector2(MathF.Cos(ang), MathF.Sin(ang));

                // Never roll straight backward down the cone (dot > 0.45) or straight head-on into Boss (dot < -0.82);
                // allow diagonal sideways-inward flank rolls (dot in [-0.82, 0.45]) verified clear of Boss & braziers!
                if (coneAxis != Vector2.Zero)
                {
                    var coneDot = Vector2.Dot(dir, coneAxis);
                    if (coneDot > 0.45f || coneDot < -0.82f)
                        continue;
                }

                if (!IsBallisticRollSafe(playerGrid, dir, terrain, hazards, bossPos, RealDodgeRollCells))
                    continue;

                var midPt = playerGrid + dir * 20f;
                var endPt = playerGrid + dir * RealDodgeRollCells;
                var midClear = WorldModel.ComputeHazardClearance(midPt, triggerHazard);
                var endClear = WorldModel.ComputeHazardClearance(endPt, triggerHazard);

                // Prefer clean perpendicular i-frame roll landing squarely back in the central midfield clear of corners!
                float rScore = Vector2.Dot(dir, preferredDir) * 55f
                    + MathF.Min(midClear, 18f) * 3.0f
                    + MathF.Min(endClear, 24f) * 2.5f
                    + MathF.Min(ComputeSafeArenaClearance(endPt), 16f) * 4.0f
                    - Vector2.Distance(endPt, center) * 1.8f;

                if (bossPos is { } bRoll)
                {
                    var dEndBoss = Vector2.Distance(endPt, bRoll);
                    if (dEndBoss < 22f)
                        rScore -= (22f - dEndBoss) * 12f;
                    if (ViolatesBrazierLineOfFire(bRoll, endPt))
                        rScore -= 90f;
                }

                if (rScore > bestRollScore)
                {
                    bestRollScore = rScore;
                    bestRollDir = dir;
                }
            }

            if (bestRollDir is { } chosenRollDir)
            {
                // Place aim cursor 26 cells out so PoE2 never applies near-character aim deflection
                var aimPt = playerGrid + chosenRollDir * RollCursorAimCells;
                var landingPt = playerGrid + chosenRollDir * RealDodgeRollCells;
                return new TacticalMovePlan(
                    PositioningMoveKind.RollEscape,
                    aimPt,
                    true,
                    true,
                    ComputeMinDist(landingPt, monsterPositions, bossPos),
                    0,
                    bestRollScore,
                    $"azarian_ballistic_roll:{triggerHazard.ShortName}(ttc={effTtcMs:F0}ms,exit={walkExitMs:F0}ms,land={landingPt.X:F0},{landingPt.Y:F0},to={aimPt.X:F0},{aimPt.Y:F0})");
            }
        }

        // 2) Walk-first precision escape inside the safe brazier-free arena (45-50 cells/sec, instant steering, 0 overshoot!)
        Vector2 bestWalk = Vector2.Zero;
        float bestWalkScore = float.NegativeInfinity;
        bool foundWalk = false;
        ReadOnlySpan<float> walkDists = [18f, 24f, 12f];
        const int walkAngles = 24;
        const float walkStep = MathF.PI * 2f / walkAngles;
        var hazAxis = triggerHazard.Shape is HazardShapeKind.Cone or HazardShapeKind.Line && triggerHazard.Direction.LengthSquared() > 1e-4f
            ? Vector2.Normalize(triggerHazard.Direction)
            : Vector2.Zero;

        for (int s = 0; s < walkDists.Length; s++)
        {
            var step = walkDists[s];
            for (int a = 0; a < walkAngles; a++)
            {
                var ang = a * walkStep;
                var dir = new Vector2(MathF.Cos(ang), MathF.Sin(ang));
                var cand = playerGrid + dir * step;

                if (!IsSegmentWalkable(terrain, playerGrid, pGx, pGy, startWalkable, cand))
                    continue;

                var candSafeClear = ComputeSafeArenaClearance(cand);
                // Hard Forbidden-Region CBF: never escape a hazard by walking into a corner brazier or burning wall!
                if (curSafeClear >= 0f && candSafeClear < -1.5f)
                    continue;
                if (curSafeClear < 0f && candSafeClear <= curSafeClear + 1.5f)
                    continue;

                if (bossPos is { } bWalk)
                {
                    var pToBossNow = Vector2.Distance(playerGrid, bWalk);
                    // Prevent FlameWall / BurningWallEdge escapes from diving into Azarian's 23-cell melee spin
                    // (V47 tick 510->512 walked from d=36 into d=15.1)!
                    var minSegBossDist = (!isMeleeSpin && pToBossNow >= 22.0f) ? 20.5f : 11.5f;
                    if (pToBossNow >= minSegBossDist + 1.5f
                        && DistancePointToSegment(bWalk, playerGrid, cand) < minSegBossDist)
                        continue;
                }

                var trigClear = WorldModel.ComputeHazardClearance(cand, triggerHazard);
                if (trigClear <= curTrigClear + 1.0f && trigClear <= 0f)
                    continue;

                var hazPen = EvaluateSegmentHazards(playerGrid, cand, hazards, safetyMargin * 0.65f, triggerHazard.EntityId, out var segBlocked);
                if (segBlocked && trigClear <= 1f)
                    continue;

                float score = Vector2.Dot(dir, preferredDir) * 95f
                    + MathF.Min(trigClear, 22f) * 11f
                    + MathF.Min(candSafeClear, 14f) * 3.5f
                    - MathF.Max(0f, Vector2.Distance(cand, center) - 34f) * 2.5f
                    - hazPen * 0.65f;

                if (trigClear >= 1.5f)
                    score += 95f;

                // Strongly forbid collinear retreat down Flame Fan, Slam Line, or BossCharge: live V46 Att 1 proved
                // Azarian's Flame Fan reaches d=86+ cells, so backing straight away NEVER escapes — ALWAYS move
                // perpendicularly around the flank!
                if (!isWallOrGroundFire && hazAxis != Vector2.Zero)
                {
                    var candFromHaz = cand - triggerHazard.Grid;
                    var dotAxis = Vector2.Dot(dir, hazAxis);
                    if (dotAxis > 0.25f)
                        score -= dotAxis * 280f;

                    // Hard Anti-U-Turn Invariant (V44 Tick 139 inc_132057): NEVER cross back THROUGH a Cone
                    // centerline from one side to the other!
                    if (isFlameFan && MathF.Abs(curPlayerConeCross) >= 2.0f)
                    {
                        var candCross = hazAxis.X * candFromHaz.Y - hazAxis.Y * candFromHaz.X;
                        if (candCross * curPlayerConeCross < 0f)
                            score -= 450f;
                    }
                }

                // Soft tie-breaker only during active lethal escape (never override escaping a -340HP Flame Fan!)
                if (bossPos is { } bLof && ViolatesBrazierLineOfFire(bLof, cand))
                    score -= 20f;

                // During MeleeSpin / FlameWall escapes, never walk directly into Azarian's glowing db=9..14 charge sector
                // (prevents V47 HIT_403 where MeleeSpin walked player West into #485@+149 deg 1s before detonation!)
                if ((isMeleeSpin || isWallOrGroundFire) && chargeEffectDirs is { Count: > 0 } && bossPos is { } bChg)
                {
                    var candFromBoss = cand - bChg;
                    var candBossDist = candFromBoss.Length();
                    if (candBossDist > 2f)
                    {
                        var cUnit = candFromBoss / candBossDist;
                        for (int ci = 0; ci < chargeEffectDirs.Count; ci++)
                        {
                            var cDot = Vector2.Dot(cUnit, chargeEffectDirs[ci]);
                            if (cDot > 0.45f)
                                score -= (cDot - 0.45f) * 300f;
                        }
                    }
                }

                if (score > bestWalkScore)
                {
                    bestWalkScore = score;
                    bestWalk = cand;
                    foundWalk = true;
                }
            }
        }

        if (!foundWalk)
        {
            var toCenter = center - playerGrid;
            bestWalk = toCenter.LengthSquared() > 4f
                ? playerGrid + Vector2.Normalize(toCenter) * MathF.Min(18f, toCenter.Length())
                : center;
        }

        // Preserve consistent CCW/CW orbit sign (do NOT overwrite orbit sign with raw Y-delta, which caused
        // 180-deg flip-flop on V40 Att 1 t=103142 -> t=103281 when CCW moved -Y!)
        return new TacticalMovePlan(
            PositioningMoveKind.WalkKite,
            bestWalk,
            WorldModel.ComputeHazardClearance(bestWalk, triggerHazard) > 0f,
            true,
            ComputeMinDist(bestWalk, monsterPositions, bossPos),
            0,
            bestWalkScore,
            $"azarian_walk_escape:{triggerHazard.ShortName}(ttc={effTtcMs:F0}ms,exit={walkExitMs:F0}ms,to={bestWalk.X:F0},{bestWalk.Y:F0})");
    }

    private static bool IsSegmentWalkable(
        Poe2Live.TerrainData? terrain,
        Vector2 start,
        int pGx,
        int pGy,
        bool startWalkable,
        Vector2 end)
    {
        if (terrain is null)
            return true;
        var cGx = (int)MathF.Round(end.X);
        var cGy = (int)MathF.Round(end.Y);
        if (!terrain.IsWalkable(cGx, cGy))
            return false;
        if (startWalkable && !AStarPathfinder.HasLineOfSight(terrain.Walkable, terrain.Width, terrain.Height, pGx, pGy, cGx, cGy))
            return false;
        const int samples = 4;
        for (int k = 1; k < samples; k++)
        {
            var pt = Vector2.Lerp(start, end, k / (float)samples);
            if (!terrain.IsWalkable((int)MathF.Round(pt.X), (int)MathF.Round(pt.Y)))
                return false;
        }
        return true;
    }

    private static float EvaluateSegmentHazards(
        Vector2 start,
        Vector2 end,
        IReadOnlyList<GroundHazard> hazards,
        float margin,
        uint exitingHazardId,
        out bool hardBlocked)
    {
        hardBlocked = false;
        float penalty = 0f;
        const int samples = 4;
        for (int hIdx = 0; hIdx < hazards.Count; hIdx++)
        {
            var h = hazards[hIdx];
            var isExiting = (exitingHazardId != 0 && h.EntityId == exitingHazardId)
                || WorldModel.IsPointInsideHazard(start, h, 0.5f);
            var endClear = WorldModel.ComputeHazardClearance(end, h);
            if (!isExiting && endClear <= margin)
            {
                if (endClear <= 0f && h.ThreatWeight >= 2.0f)
                {
                    hardBlocked = true;
                    return 9999f;
                }
                penalty += (margin - endClear + 1f) * 35f * h.ThreatWeight;
            }
            for (int k = 1; k < samples; k++)
            {
                var pt = Vector2.Lerp(start, end, k / (float)samples);
                var sc = WorldModel.ComputeHazardClearance(pt, h);
                if (!isExiting && sc <= 0f)
                {
                    if (h.ThreatWeight >= 2.5f)
                    {
                        hardBlocked = true;
                        return 9999f;
                    }
                    penalty += 60f * h.ThreatWeight;
                }
            }
        }
        return penalty;
    }

    private static bool HasHazardNear(Vector2 pt, IReadOnlyList<GroundHazard> hazards, float margin)
    {
        for (int i = 0; i < hazards.Count; i++)
        {
            if (WorldModel.ComputeHazardClearance(pt, hazards[i]) <= margin)
                return true;
        }
        return false;
    }

    private static float DistancePointToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        var abLenSq = ab.LengthSquared();
        if (abLenSq < 1e-4f)
            return Vector2.Distance(p, a);
        var t = Math.Clamp(Vector2.Dot(p - a, ab) / abLenSq, 0f, 1f);
        return Vector2.Distance(p, a + ab * t);
    }

    private static float ComputeMinDist(Vector2 pt, IReadOnlyList<Vector2> monsters, Vector2? bossPos)
    {
        float min = bossPos is { } b ? Vector2.Distance(pt, b) : float.PositiveInfinity;
        for (int i = 0; i < monsters.Count; i++)
        {
            var d = Vector2.Distance(pt, monsters[i]);
            if (d < min) min = d;
        }
        return float.IsPositiveInfinity(min) ? 999f : min;
    }
}
