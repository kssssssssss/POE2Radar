using System.Numerics;
using Vector2 = System.Numerics.Vector2;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Core.Pathfinding;

namespace POE2Radar.Core.Combat;

/// <summary>
/// Dynamic Global Memory Safe Action Zone ("可行动安全区域") built directly from PoE2's live
/// TerrainData walkable grid and memory-wide hostile/wild-pack positions.
///
/// Instead of relying solely on short-range local raycasts (which back into dead-end corners or
/// stay trapped inside one chilled-ground-soaked pocket of a huge Boss arena), this map:
/// 1. Flood-fills the true connected walkable Boss room from memory, carving out unpulled wild packs.
/// 2. Runs a 2D Wall-Clearance Distance Transform so every cell knows its true distance to walls/corners.
/// 3. Samples interior open-space Safe Action Zone anchors across the entire arena and scores them
///    every tick against Boss spacing, active hazards, ground-pool clusters, and tangential motion.
/// </summary>
public sealed class BossSafeArenaMap
{
    public readonly record struct SafeZoneNode(Vector2 Grid, float WallClearance);

    public readonly record struct SafeZoneSelection(
        Vector2 AnchorGrid,
        Vector2 MoveDir,
        float AnchorScore,
        float CurrentWallClearance,
        int SafeNodeCount,
        int AnchorNearbyPools,
        int CurrentNearbyPools);

    private readonly int _originX;
    private readonly int _originY;
    private readonly int _winW;
    private readonly int _winH;
    private readonly byte[] _wallDist; // 0 = unwalkable/excluded, 1..255 = Chebyshev distance to wall/exclusion
    private readonly SafeZoneNode[] _nodes;
    private readonly SafeZoneNode[] _ringWaypoints;

    public uint AreaHash { get; }
    public Vector2 BuildSeedGrid { get; }
    public int WildPackCountAtBuild { get; }
    public int CliffHazardCountAtBuild { get; }
    public Vector2 SafeCenter { get; }
    public Vector2 BoundsMin { get; }
    public Vector2 BoundsMax { get; }
    public IReadOnlyList<SafeZoneNode> Nodes => _nodes;
    public IReadOnlyList<SafeZoneNode> RingWaypoints => _ringWaypoints;

    private BossSafeArenaMap(
        uint areaHash,
        Vector2 buildSeedGrid,
        int wildPackCountAtBuild,
        int cliffHazardCountAtBuild,
        int originX,
        int originY,
        int winW,
        int winH,
        byte[] wallDist,
        SafeZoneNode[] nodes,
        SafeZoneNode[] ringWaypoints,
        Vector2 safeCenter,
        Vector2 boundsMin,
        Vector2 boundsMax)
    {
        AreaHash = areaHash;
        BuildSeedGrid = buildSeedGrid;
        WildPackCountAtBuild = wildPackCountAtBuild;
        CliffHazardCountAtBuild = cliffHazardCountAtBuild;
        _originX = originX;
        _originY = originY;
        _winW = winW;
        _winH = winH;
        _wallDist = wallDist;
        _nodes = nodes;
        _ringWaypoints = ringWaypoints;
        SafeCenter = safeCenter;
        BoundsMin = boundsMin;
        BoundsMax = boundsMax;
    }

    public static BossSafeArenaMap? Build(
        uint areaHash,
        Poe2Live.TerrainData? terrain,
        Vector2 seedGrid,
        IReadOnlyList<Vector2>? unpulledWildMobs = null,
        int maxRadiusCells = 128,
        float wildAggroExcludeRadius = 52f,
        int anchorStride = 8,
        IReadOnlyList<Vector2>? gateBlockers = null,
        IReadOnlyList<Vector2>? cliffHazardPoints = null,
        float cliffExcludeRadius = 42f)
    {
        if (terrain is null || terrain.Width <= 0 || terrain.Height <= 0 || terrain.Walkable.Length < terrain.Width * terrain.Height)
            return null;

        var built = BuildCore(areaHash, terrain, seedGrid, unpulledWildMobs, maxRadiusCells, wildAggroExcludeRadius,
            anchorStride, gateBlockers, cliffHazardPoints, cliffExcludeRadius);
        if (built is not null || cliffHazardPoints is not { Count: > 0 } || cliffExcludeRadius <= 0f)
            return built;

        // Boundary fallback: if the seed started right next to a cliff edge and carving left too few cells,
        // keep the walkable room map alive so EvaluateContextSteering's cliff gradient steers the player away.
        return BuildCore(areaHash, terrain, seedGrid, unpulledWildMobs, maxRadiusCells, wildAggroExcludeRadius,
            anchorStride, gateBlockers, cliffHazardPoints, cliffExcludeRadius: 0f);
    }

    private static BossSafeArenaMap? BuildCore(
        uint areaHash,
        Poe2Live.TerrainData terrain,
        Vector2 seedGrid,
        IReadOnlyList<Vector2>? unpulledWildMobs,
        int maxRadiusCells,
        float wildAggroExcludeRadius,
        int anchorStride,
        IReadOnlyList<Vector2>? gateBlockers,
        IReadOnlyList<Vector2>? cliffHazardPoints,
        float cliffExcludeRadius)
    {
        var sx = Math.Clamp((int)MathF.Round(seedGrid.X), 0, terrain.Width - 1);
        var sy = Math.Clamp((int)MathF.Round(seedGrid.Y), 0, terrain.Height - 1);
        if (!terrain.IsWalkable(sx, sy))
        {
            if (!TryFindNearestWalkable(terrain, sx, sy, 14, out sx, out sy))
                return null;
        }

        var radius = Math.Clamp(maxRadiusCells, 36, 145);
        var minX = Math.Max(0, sx - radius);
        var minY = Math.Max(0, sy - radius);
        var maxX = Math.Min(terrain.Width - 1, sx + radius);
        var maxY = Math.Min(terrain.Height - 1, sy + radius);
        var winW = maxX - minX + 1;
        var winH = maxY - minY + 1;
        var total = winW * winH;

        var reachable = new byte[total]; // 0=blocked/unvisited, 1=reachable
        var wildExclSq = wildAggroExcludeRadius * wildAggroExcludeRadius;
        var cliffExclSq = cliffExcludeRadius * cliffExcludeRadius;
        var hasWild = unpulledWildMobs is { Count: > 0 };
        var hasGates = gateBlockers is { Count: > 0 };
        var hasCliffs = cliffExcludeRadius > 0f && cliffHazardPoints is { Count: > 0 };
        const float GateSealRadiusSq = 20f * 20f;

        // Optional wild-pack, closed Boss-room gate, and unreachable high-cliff archer exclusion mask
        bool IsExcludedByMask(int gx, int gy)
        {
            if (hasGates)
            {
                var gates = gateBlockers!;
                for (int i = 0; i < gates.Count; i++)
                {
                    var dx = gx - gates[i].X;
                    var dy = gy - gates[i].Y;
                    if (dx * dx + dy * dy <= GateSealRadiusSq)
                        return true;
                }
            }
            if (hasCliffs)
            {
                var cliffs = cliffHazardPoints!;
                for (int i = 0; i < cliffs.Count; i++)
                {
                    var dx = gx - cliffs[i].X;
                    var dy = gy - cliffs[i].Y;
                    if (dx * dx + dy * dy <= cliffExclSq)
                        return true;
                }
            }
            if (!hasWild) return false;
            var mobs = unpulledWildMobs!;
            for (int i = 0; i < mobs.Count; i++)
            {
                var dx = gx - mobs[i].X;
                var dy = gy - mobs[i].Y;
                if (dx * dx + dy * dy <= wildExclSq)
                    return true;
            }
            return false;
        }

        var queue = new int[total];
        int qHead = 0, qTail = 0;
        var seedLocal = (sy - minY) * winW + (sx - minX);
        reachable[seedLocal] = 1;
        queue[qTail++] = seedLocal;

        var maxRadSq = radius * radius;
        int bMinX = sx, bMaxX = sx, bMinY = sy, bMaxY = sy;

        ReadOnlySpan<int> dx4 = [1, -1, 0, 0];
        ReadOnlySpan<int> dy4 = [0, 0, 1, -1];

        while (qHead < qTail)
        {
            var cur = queue[qHead++];
            var lx = cur % winW;
            var ly = cur / winW;
            var gx = minX + lx;
            var gy = minY + ly;

            if (gx < bMinX) bMinX = gx;
            if (gx > bMaxX) bMaxX = gx;
            if (gy < bMinY) bMinY = gy;
            if (gy > bMaxY) bMaxY = gy;

            for (int d = 0; d < 4; d++)
            {
                var nlx = lx + dx4[d];
                var nly = ly + dy4[d];
                if ((uint)nlx >= (uint)winW || (uint)nly >= (uint)winH)
                    continue;
                var nIdx = nly * winW + nlx;
                if (reachable[nIdx] != 0)
                    continue;
                var ngx = minX + nlx;
                var ngy = minY + nly;
                var rdx = ngx - sx;
                var rdy = ngy - sy;
                if (rdx * rdx + rdy * rdy > maxRadSq)
                    continue;
                if (!terrain.IsWalkable(ngx, ngy))
                    continue;
                if (IsExcludedByMask(ngx, ngy))
                    continue;
                reachable[nIdx] = 1;
                queue[qTail++] = nIdx;
            }
        }

        if (qTail < 40)
            return null;

        // Multi-source BFS Distance Transform from all non-reachable (wall/obstacle/wild-border) cells
        var wallDist = new byte[total];
        qHead = 0;
        qTail = 0;
        for (int ly = 0; ly < winH; ly++)
        {
            var row = ly * winW;
            for (int lx = 0; lx < winW; lx++)
            {
                var idx = row + lx;
                if (reachable[idx] == 0)
                    continue;

                bool touchesBoundary = lx == 0 || ly == 0 || lx == winW - 1 || ly == winH - 1
                    || reachable[idx - 1] == 0 || reachable[idx + 1] == 0
                    || reachable[idx - winW] == 0 || reachable[idx + winW] == 0;
                if (touchesBoundary)
                {
                    wallDist[idx] = 1;
                    queue[qTail++] = idx;
                }
            }
        }

        const byte MaxTrackedClearance = 28;
        while (qHead < qTail)
        {
            var cur = queue[qHead++];
            var curDist = wallDist[cur];
            if (curDist >= MaxTrackedClearance)
                continue;
            var lx = cur % winW;
            var ly = cur / winW;
            var nextDist = (byte)(curDist + 1);

            for (int d = 0; d < 4; d++)
            {
                var nlx = lx + dx4[d];
                var nly = ly + dy4[d];
                if ((uint)nlx >= (uint)winW || (uint)nly >= (uint)winH)
                    continue;
                var nIdx = nly * winW + nlx;
                if (reachable[nIdx] == 0 || wallDist[nIdx] != 0)
                    continue;
                wallDist[nIdx] = nextDist;
                queue[qTail++] = nIdx;
            }
        }

        // Fill deep interior cells (> MaxTrackedClearance) with MaxTrackedClearance
        for (int i = 0; i < total; i++)
        {
            if (reachable[i] != 0 && wallDist[i] == 0)
                wallDist[i] = MaxTrackedClearance;
        }

        // Sample interior Safe Action Zone anchors (preferring high wall-clearance peaks inside each stride tile)
        var stride = Math.Clamp(anchorStride, 5, 14);
        var nodes = new List<SafeZoneNode>(192);
        double sumX = 0, sumY = 0, sumW = 0;

        for (int ly = 0; ly < winH; ly += stride)
        {
            var lyEnd = Math.Min(winH, ly + stride);
            for (int lx = 0; lx < winW; lx += stride)
            {
                var lxEnd = Math.Min(winW, lx + stride);
                int bestX = -1, bestY = -1;
                byte bestD = 0;
                for (int y = ly; y < lyEnd; y++)
                {
                    var row = y * winW;
                    for (int x = lx; x < lxEnd; x++)
                    {
                        var wd = wallDist[row + x];
                        if (wd > bestD)
                        {
                            bestD = wd;
                            bestX = x;
                            bestY = y;
                        }
                    }
                }

                if (bestD >= 3 && bestX >= 0)
                {
                    var gx = minX + bestX + 0.5f;
                    var gy = minY + bestY + 0.5f;
                    nodes.Add(new SafeZoneNode(new Vector2(gx, gy), bestD));
                    var w = bestD * bestD;
                    sumX += gx * w;
                    sumY += gy * w;
                    sumW += w;
                }
            }
        }

        if (nodes.Count == 0)
            return null;

        var center = sumW > 0
            ? new Vector2((float)(sumX / sumW), (float)(sumY / sumW))
            : seedGrid;

        // Build a 12-sector (30 deg each) full-arena perimeter racetrack around SafeCenter:
        // picks the widest-clearance highway waypoint in each angular sector so kiting naturally
        // laps 360 deg around central pillars/monuments (e.g. Lachlann's 52x50 central monument)
        // across all 4 quadrants (E -> NE -> N -> NW -> W -> SW -> S -> SE) without wall-hugging!
        const int SectorCount = 12;
        var ringList = new List<SafeZoneNode>(SectorCount);
        for (int s = 0; s < SectorCount; s++)
        {
            var sectorCenterAng = -MathF.PI + (s + 0.5f) * (2f * MathF.PI / SectorCount);
            var sectorHalfWidth = MathF.PI / SectorCount;
            SafeZoneNode? bestSectorNode = null;
            float bestSectorScore = float.NegativeInfinity;

            for (int i = 0; i < nodes.Count; i++)
            {
                var n = nodes[i];
                if (n.WallClearance < 5f)
                    continue;
                var rel = n.Grid - center;
                var rDist = rel.Length();
                if (rDist < 18f)
                    continue;
                var ang = MathF.Atan2(rel.Y, rel.X);
                var diff = MathF.Abs(MathF.Atan2(MathF.Sin(ang - sectorCenterAng), MathF.Cos(ang - sectorCenterAng)));
                if (diff > sectorHalfWidth * 1.15f)
                    continue;

                // Sweet-spot highway ring: high wall clearance + generous radius from center (around pillars)
                // without clinging to the far outer wall corners.
                var score = MathF.Min(n.WallClearance, 22f) * 14f
                    + MathF.Min(rDist, 68f) * 1.35f
                    - MathF.Max(0f, rDist - 72f) * 1.5f
                    - diff * 18f;
                if (n.WallClearance >= 9f)
                    score += 80f;

                if (score > bestSectorScore)
                {
                    bestSectorScore = score;
                    bestSectorNode = n;
                }
            }

            if (bestSectorNode is { } chosenSector)
                ringList.Add(chosenSector);
        }

        return new BossSafeArenaMap(
            areaHash,
            seedGrid,
            unpulledWildMobs?.Count ?? 0,
            cliffHazardPoints?.Count ?? 0,
            minX,
            minY,
            winW,
            winH,
            wallDist,
            nodes.ToArray(),
            ringList.ToArray(),
            center,
            new Vector2(bMinX, bMinY),
            new Vector2(bMaxX, bMaxY));
    }

    public float GetWallClearance(Vector2 grid)
    {
        var lx = (int)MathF.Round(grid.X) - _originX;
        var ly = (int)MathF.Round(grid.Y) - _originY;
        if ((uint)lx >= (uint)_winW || (uint)ly >= (uint)_winH)
            return 0f;
        return _wallDist[ly * _winW + lx];
    }

    public bool IsInSafeZone(Vector2 grid, float minWallClearance = 3f) =>
        GetWallClearance(grid) >= minWallClearance;

    /// <summary>
    /// Dynamically selects the best open, ice-free, corner-free anchor inside the global Safe Action Zone
    /// for the current tick, steering tangentially around the Boss across the ENTIRE Boss room.
    /// </summary>
    public SafeZoneSelection? SelectBestSafeZoneTarget(
        Poe2Live.TerrainData? terrain,
        Vector2 playerGrid,
        Vector2 bossPos,
        IReadOnlyList<GroundHazard> hazards,
        IReadOnlyList<Vector2> activeMonsters,
        CombatRangePolicy rangePolicy,
        int preferredOrbitSign = 1,
        float safetyMargin = 3.0f)
    {
        if (_nodes.Length == 0)
            return null;

        var curWallClear = GetWallClearance(playerGrid);
        var toPlayerFromBoss = playerGrid - bossPos;
        var curBossDist = toPlayerFromBoss.Length();
        var radialOut = curBossDist > 0.5f ? toPlayerFromBoss / curBossDist : Vector2.UnitX;
        var tangPref = new Vector2(-radialOut.Y * (preferredOrbitSign >= 0 ? 1f : -1f),
                                   radialOut.X * (preferredOrbitSign >= 0 ? 1f : -1f));

        var minSafeBossDist = MathF.Max(rangePolicy.PreferredMinRange * 0.85f, 22f);
        var idealMin = MathF.Max(rangePolicy.IdealBandMin, rangePolicy.PreferredMinRange);
        var idealMax = MathF.Max(idealMin + 8f, MathF.Min(rangePolicy.PreferredMaxRange, MathF.Max(rangePolicy.IdealBandMax, idealMin + 14f)));
        var sweptBossBlockDist = MathF.Min(19f, MathF.Max(13f, curBossDist - 3f));
        var pGx = (int)MathF.Round(playerGrid.X);
        var pGy = (int)MathF.Round(playerGrid.Y);

        int curPools = CountPersistentPoolsNear(playerGrid, hazards, 18f);

        SafeZoneNode? bestNode = null;
        float bestScore = float.NegativeInfinity;
        int bestPools = 0;
        int safeCount = 0;

        for (int i = 0; i < _nodes.Length; i++)
        {
            var node = _nodes[i];
            if (node.WallClearance < 7f)
                continue;
            var p = node.Grid;
            var bossDist = Vector2.Distance(p, bossPos);
            if (bossDist < minSafeBossDist || bossDist > rangePolicy.PreferredMaxRange + 14f)
                continue;

            var deltaFromPlayer = p - playerGrid;
            var distFromPlayer = deltaFromPlayer.Length();
            if (distFromPlayer < 10f || distFromPlayer > 78f)
                continue;

            // CRITICAL: Anchor MUST be directly walkable (unobstructed LOS from playerGrid -> anchor)!
            // Prevents ever targeting an open spot on the far side of a solid Boss room wall or pillar!
            if (terrain is not null && !AStarPathfinder.HasLineOfSight(
                    terrain.Walkable, terrain.Width, terrain.Height,
                    pGx, pGy, (int)MathF.Round(p.X), (int)MathF.Round(p.Y)))
                continue;

            // Never select a Safe Zone anchor whose direct travel line cuts straight through the Boss's face!
            if (curBossDist >= 16f && PointToSegmentDistance(bossPos, playerGrid, p) < sweptBossBlockDist)
                continue;

            // Reject anchors inside, right next to, or whose straight walking line cuts through active hazards / floor fire!
            var hazardBlocked = false;
            var nearbyPools = 0;
            for (int hIdx = 0; hIdx < hazards.Count; hIdx++)
            {
                var h = hazards[hIdx];
                if (h.ThreatWeight >= 1.5f)
                {
                    if (WorldModel.ComputeHazardClearance(p, h) <= safetyMargin
                        || SegmentCrossesHazard(playerGrid, p, h, 1.0f))
                    {
                        hazardBlocked = true;
                        break;
                    }
                }
                else if (h.Shape == HazardShapeKind.Circle && !IsProjectileHazard(h))
                {
                    if (Vector2.DistanceSquared(p, h.Grid) <= 324f) // 18 cells
                        nearbyPools++;
                }
            }
            if (hazardBlocked)
                continue;

            // Check clearance from active hostile monsters (adds / ghosts)
            var minMob = float.PositiveInfinity;
            for (int m = 0; m < activeMonsters.Count; m++)
            {
                var md = Vector2.Distance(p, activeMonsters[m]);
                if (md < minMob) minMob = md;
            }
            if (minMob < MathF.Max(10f, rangePolicy.MinLandingMonsterClearance * 0.85f))
                continue;

            safeCount++;

            var moveDir = deltaFromPlayer / distFromPlayer;
            var score = 0f;

            // 1) Global Wall Clearance: strongly prefer wide-open arena interior, NEVER dead-end corners!
            score += MathF.Min(node.WallClearance, 16f) * 18f;
            if (node.WallClearance < 6f)
                score -= (6f - node.WallClearance) * 55f;

            // 2) Boss Ideal Shooting Band
            if (bossDist >= idealMin && bossDist <= idealMax)
                score += 135f;
            else if (bossDist < idealMin)
                score -= (idealMin - bossDist) * 16f;
            else
                score -= (bossDist - idealMax) * 9f;

            // 3) Clean Dry Ground (Chilled-Ground / Ground-Pool Cluster Avoidance):
            //    Massive incentive to leave chilled-ground pockets and pull Boss into fresh clean arena space!
            score -= nearbyPools * 48f;
            if (nearbyPools == 0)
                score += curPools > 0 ? 180f : 65f;
            else if (nearbyPools < curPools)
                score += (curPools - nearbyPools) * 30f;

            // 4) Continuous Single-Direction Racetrack Around Boss & Arena Center:
            //    Flow smoothly clockwise or counter-clockwise around the entire Boss room (e.g. circling Lachlann's
            //    52x50 central monument: South -> West -> North -> East -> South) instead of ping-ponging in one pocket!
            var radialAlign = Vector2.Dot(moveDir, radialOut);
            var tangAlign = Vector2.Dot(moveDir, tangPref);
            if (curBossDist >= rangePolicy.PreferredMinRange - 5f && radialAlign > 0.72f)
                score -= (radialAlign - 0.72f) * 340f;
            score += tangAlign * 145f;
            var fromCenter = playerGrid - SafeCenter;
            var centerLen = fromCenter.Length();
            if (centerLen > 8f)
            {
                var cRad = fromCenter / centerLen;
                var cTang = new Vector2(-cRad.Y * (preferredOrbitSign >= 0 ? 1f : -1f),
                                         cRad.X * (preferredOrbitSign >= 0 ? 1f : -1f));
                score += Vector2.Dot(moveDir, cTang) * 125f;
            }
            score += (1f - MathF.Abs(radialAlign)) * 45f;

            // 5) Smooth step distance preference (16..46 cells ahead -> fluid full-arena rotation)
            if (distFromPlayer >= 16f && distFromPlayer <= 48f)
                score += 40f;
            else if (distFromPlayer > 48f)
                score -= (distFromPlayer - 48f) * 1.8f;

            if (score > bestScore)
            {
                bestScore = score;
                bestNode = node;
                bestPools = nearbyPools;
            }
        }

        if (bestNode is not { } chosen)
            return null;

        var vec = chosen.Grid - playerGrid;
        var vLen = vec.Length();
        var dir = vLen > 0.1f ? vec / vLen : tangPref;

        return new SafeZoneSelection(
            chosen.Grid,
            dir,
            bestScore,
            curWallClear,
            safeCount,
            bestPools,
            curPools);
    }

    /// <summary>
    /// Selects the next forward 360-degree racetrack waypoint around the entire Boss arena
    /// (circling central monuments/pillars smoothly across all 4 quadrants) while strictly
    /// avoiding cutting across the Boss's face or stepping into active high-threat hazards.
    /// </summary>
    public SafeZoneSelection? SelectFullArenaRacetrackWaypoint(
        Poe2Live.TerrainData? terrain,
        Vector2 playerGrid,
        Vector2 bossPos,
        IReadOnlyList<GroundHazard> hazards,
        IReadOnlyList<Vector2> activeMonsters,
        CombatRangePolicy rangePolicy,
        int preferredOrbitSign,
        out int resolvedOrbitSign,
        float safetyMargin = 3.0f)
    {
        resolvedOrbitSign = preferredOrbitSign >= 0 ? 1 : -1;
        if (_ringWaypoints.Length < 4)
            return null;

        var curWallClear = GetWallClearance(playerGrid);
        var curBossDist = Vector2.Distance(playerGrid, bossPos);
        var curPools = CountPersistentPoolsNear(playerGrid, hazards, 18f);
        var pGx = (int)MathF.Round(playerGrid.X);
        var pGy = (int)MathF.Round(playerGrid.Y);

        // Find the ring waypoint closest to the player's current polar angle around SafeCenter
        var playerAngle = MathF.Atan2(playerGrid.Y - SafeCenter.Y, playerGrid.X - SafeCenter.X);
        int nearestIdx = 0;
        float bestAngDiff = float.PositiveInfinity;
        for (int i = 0; i < _ringWaypoints.Length; i++)
        {
            var wp = _ringWaypoints[i].Grid;
            var wpAng = MathF.Atan2(wp.Y - SafeCenter.Y, wp.X - SafeCenter.X);
            var diff = MathF.Abs(MathF.Atan2(MathF.Sin(wpAng - playerAngle), MathF.Cos(wpAng - playerAngle)));
            if (diff < bestAngDiff)
            {
                bestAngDiff = diff;
                nearestIdx = i;
            }
        }

        var minBossDist = MathF.Max(rangePolicy.PreferredMinRange * 0.78f, 24f);
        var maxBossDist = MathF.Max(rangePolicy.PreferredMaxRange + 32f, 86f);
        var sweptBossBlockDist = MathF.Min(22f, MathF.Max(14f, curBossDist - 3f));

        SafeZoneNode? EvaluateDirection(int sign, out float bestSc, out int bestPools)
        {
            SafeZoneNode? chosen = null;
            bestSc = float.NegativeInfinity;
            bestPools = 0;
            int n = _ringWaypoints.Length;

            // Scan 1..4 sectors ahead along the chosen loop direction (corner-to-corner around pillars)
            for (int step = 1; step <= Math.Min(4, n - 1); step++)
            {
                var idx = ((nearestIdx + sign * step) % n + n) % n;
                var wp = _ringWaypoints[idx];
                var p = wp.Grid;
                var distFromPlayer = Vector2.Distance(playerGrid, p);
                if (distFromPlayer < 14f || distFromPlayer > 95f)
                    continue;

                var bossDist = Vector2.Distance(p, bossPos);
                if (bossDist < minBossDist || bossDist > maxBossDist)
                    continue;

                // Must have unobstructed direct walkability from current player position so we turn
                // cleanly around monument corners instead of clicking into a wall!
                if (terrain is not null && !AStarPathfinder.HasLineOfSight(
                        terrain.Walkable, terrain.Width, terrain.Height,
                        pGx, pGy, (int)MathF.Round(p.X), (int)MathF.Round(p.Y)))
                    continue;

                // Never cut straight across the Boss's body on the way to the next highway sector
                if (curBossDist >= 16f && PointToSegmentDistance(bossPos, playerGrid, p) < sweptBossBlockDist)
                    continue;

                bool hazardBlocked = false;
                int nearbyPools = 0;
                for (int hIdx = 0; hIdx < hazards.Count; hIdx++)
                {
                    var h = hazards[hIdx];
                    if (h.ThreatWeight >= 1.5f)
                    {
                        if (WorldModel.ComputeHazardClearance(p, h) <= safetyMargin
                            || SegmentCrossesHazard(playerGrid, p, h, 1.0f))
                        {
                            hazardBlocked = true;
                            break;
                        }
                    }
                    else if (h.Shape == HazardShapeKind.Circle && !IsProjectileHazard(h) && Vector2.DistanceSquared(p, h.Grid) <= 324f)
                    {
                        nearbyPools++;
                    }
                }
                if (hazardBlocked)
                    continue;

                var minMob = float.PositiveInfinity;
                for (int m = 0; m < activeMonsters.Count; m++)
                {
                    var md = Vector2.Distance(p, activeMonsters[m]);
                    if (md < minMob) minMob = md;
                }
                if (minMob < 12f)
                    continue;

                // Prefer smooth 1-2 sector forward progression with clean dry ground & open clearance
                var score = 220f
                    - MathF.Abs(step - 2) * 35f
                    + MathF.Min(wp.WallClearance, 20f) * 12f
                    - nearbyPools * 42f;
                if (nearbyPools == 0)
                    score += 85f;
                if (bossDist >= rangePolicy.PreferredMinRange && bossDist <= rangePolicy.PreferredMaxRange + 10f)
                    score += 75f;
                else if (bossDist > rangePolicy.PreferredMaxRange + 10f)
                    score -= (bossDist - (rangePolicy.PreferredMaxRange + 10f)) * 3.5f;

                if (score > bestSc)
                {
                    bestSc = score;
                    chosen = wp;
                    bestPools = nearbyPools;
                }
            }

            return chosen;
        }

        var prefSign = preferredOrbitSign >= 0 ? 1 : -1;
        var fwd = EvaluateDirection(prefSign, out var fwdScore, out var fwdPools);
        if (fwd is { } chosenFwd)
        {
            resolvedOrbitSign = prefSign;
            var v = chosenFwd.Grid - playerGrid;
            var dir = v.LengthSquared() > 0.01f ? Vector2.Normalize(v) : Vector2.UnitX;
            return new SafeZoneSelection(chosenFwd.Grid, dir, fwdScore, curWallClear, _ringWaypoints.Length, fwdPools, curPools);
        }

        // Only reverse racetrack direction if the forward highway is physically blocked by Boss/hazards!
        var rev = EvaluateDirection(-prefSign, out var revScore, out var revPools);
        if (rev is { } chosenRev)
        {
            resolvedOrbitSign = -prefSign;
            var v = chosenRev.Grid - playerGrid;
            var dir = v.LengthSquared() > 0.01f ? Vector2.Normalize(v) : Vector2.UnitX;
            return new SafeZoneSelection(chosenRev.Grid, dir, revScore, curWallClear, _ringWaypoints.Length, revPools, curPools);
        }

        return null;
    }

    private static bool IsProjectileHazard(in GroundHazard h) =>
        !string.IsNullOrEmpty(h.Metadata)
        && h.Metadata.Contains("/Projectiles/", StringComparison.OrdinalIgnoreCase);

    private static int CountPersistentPoolsNear(Vector2 pt, IReadOnlyList<GroundHazard> hazards, float radius)
    {
        var rSq = radius * radius;
        int count = 0;
        for (int i = 0; i < hazards.Count; i++)
        {
            var h = hazards[i];
            if (h.Shape == HazardShapeKind.Circle && h.ThreatWeight <= 1.35f && !IsProjectileHazard(h)
                && Vector2.DistanceSquared(pt, h.Grid) <= rSq)
                count++;
        }
        return count;
    }

    private static bool SegmentCrossesHazard(Vector2 from, Vector2 to, GroundHazard h, float clearanceFloor)
    {
        if (WorldModel.ComputeHazardClearance(from, h) <= clearanceFloor)
            return false; // Already inside this hazard; let escape logic move out rather than blocking all anchors
        var ab = to - from;
        if (ab.LengthSquared() < 16f)
            return false;
        return WorldModel.ComputeHazardClearance(from + ab * 0.25f, h) <= clearanceFloor
            || WorldModel.ComputeHazardClearance(from + ab * 0.50f, h) <= clearanceFloor
            || WorldModel.ComputeHazardClearance(from + ab * 0.75f, h) <= clearanceFloor;
    }

    private static float PointToSegmentDistance(Vector2 pt, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        var abLenSq = ab.LengthSquared();
        if (abLenSq < 1e-4f)
            return Vector2.Distance(pt, a);
        var t = Math.Clamp(Vector2.Dot(pt - a, ab) / abLenSq, 0f, 1f);
        var proj = a + ab * t;
        return Vector2.Distance(pt, proj);
    }

    private static bool TryFindNearestWalkable(Poe2Live.TerrainData terrain, int sx, int sy, int maxR, out int outX, out int outY)
    {
        for (int r = 1; r <= maxR; r++)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Abs(dx) != r && Math.Abs(dy) != r) continue;
                    var nx = sx + dx;
                    var ny = sy + dy;
                    if (terrain.IsWalkable(nx, ny))
                    {
                        outX = nx;
                        outY = ny;
                        return true;
                    }
                }
            }
        }
        outX = sx;
        outY = sy;
        return false;
    }
}
