using System.Buffers;
using System.Numerics;

namespace POE2Radar.Core.Pathfinding;

public readonly record struct FrontierTarget(int X, int Y, float Distance, int ClusterSize);

/// <summary>
/// Stateful guidance context for <see cref="FrontierExplorer.FindBestFrontier"/>:
/// heading continuity, spawn anti-backtracking bias, target commitment hysteresis,
/// visit-recency tabu penalties, and frontier neighborhood blacklisting.
/// </summary>
public readonly record struct FrontierSearchContext(
    float HeadingX = 0f,
    float HeadingY = 0f,
    float SpawnX = float.NaN,
    float SpawnY = float.NaN,
    int CommittedX = int.MinValue,
    int CommittedY = int.MinValue,
    float HysteresisBonus = 1.35f,
    int MinClusterCells = 6,
    Func<int, int, int>? GetVisitCount = null,
    Func<int, int, bool>? IsBlacklisted = null);

public static class FrontierExplorer
{
    private const int Stride = 2;

    public static FrontierTarget? FindBestFrontier(
        byte[] walkable,
        int width,
        int height,
        int startX,
        int startY,
        Func<int, int, bool> isExplored,
        int minDist = 18,
        int maxDist = 260,
        int maxVisited = 60_000,
        Func<int, int, bool>? isBlocked = null,
        FrontierSearchContext? context = null)
    {
        if (walkable is null || isExplored is null || width <= 0 || height <= 0 || maxVisited <= 0)
            return null;
        var totalLong = (long)width * height;
        if (totalLong <= 0 || totalLong > walkable.Length)
            return null;

        minDist = Math.Max(0, minDist);
        if (maxDist < minDist)
            return null;

        startX = Math.Clamp(startX, 0, width - 1);
        startY = Math.Clamp(startY, 0, height - 1);
        if (walkable[startY * width + startX] == 0)
            (startX, startY) = AStarPathfinder.NearestWalkable(walkable, width, height, startX, startY);
        if (walkable[startY * width + startX] == 0)
            return null;

        var originX = startX & 1;
        var originY = startY & 1;
        var cw = (width - originX + 1) >> 1;
        var ch = (height - originY + 1) >> 1;
        var cTotal = cw * ch;
        if (cTotal <= 0)
            return null;

        var visited = ArrayPool<byte>.Shared.Rent(cTotal);
        var unexploredMask = ArrayPool<byte>.Shared.Rent(cTotal);
        var distMap = ArrayPool<int>.Shared.Rent(cTotal);
        var queueCell = ArrayPool<int>.Shared.Rent(Math.Min(cTotal, maxVisited));
        var queueDist = ArrayPool<int>.Shared.Rent(Math.Min(cTotal, maxVisited));

        try
        {
            Array.Clear(visited, 0, cTotal);
            Array.Clear(unexploredMask, 0, cTotal);

            var startCx = (startX - originX) >> 1;
            var startCy = (startY - originY) >> 1;
            var startCi = startCy * cw + startCx;

            var qCap = Math.Min(cTotal, maxVisited);
            var qHead = 0;
            var qTail = 0;

            visited[startCi] = 1;
            distMap[startCi] = 0;
            queueCell[qTail] = startCi;
            queueDist[qTail] = 0;
            qTail++;

            var frontierSeeds = new List<int>(256);
            var blacklistCheck = context?.IsBlacklisted;
            ReadOnlySpan<(int dcx, int dcy)> dirs4 = [(-1, 0), (1, 0), (0, -1), (0, 1)];

            while (qHead < qTail)
            {
                var ci = queueCell[qHead];
                var dist = queueDist[qHead];
                qHead++;

                var cx = ci % cw;
                var cy = ci / cw;
                var gx = originX + (cx << 1);
                var gy = originY + (cy << 1);

                if (!isExplored(gx, gy))
                {
                    var blocked = (isBlocked is not null && isBlocked(gx, gy))
                        || (blacklistCheck is not null && blacklistCheck(gx, gy));
                    if (!blocked)
                    {
                        unexploredMask[ci] = 1;
                        if (dist >= minDist && dist <= maxDist)
                            frontierSeeds.Add(ci);
                    }
                }

                var nextDist = dist + Stride;
                if (nextDist > maxDist || qTail >= qCap)
                    continue;

                for (var i = 0; i < dirs4.Length; i++)
                {
                    var (dcx, dcy) = dirs4[i];
                    var ncx = cx + dcx;
                    var ncy = cy + dcy;
                    if ((uint)ncx >= (uint)cw || (uint)ncy >= (uint)ch)
                        continue;

                    var nci = ncy * cw + ncx;
                    if (visited[nci] != 0)
                        continue;

                    var midX = gx + dcx;
                    var midY = gy + dcy;
                    var ngx = gx + (dcx << 1);
                    var ngy = gy + (dcy << 1);
                    if (walkable[midY * width + midX] == 0 || walkable[ngy * width + ngx] == 0)
                        continue;

                    visited[nci] = 1;
                    distMap[nci] = nextDist;
                    queueCell[qTail] = nci;
                    queueDist[qTail] = nextDist;
                    qTail++;
                    if (qTail >= qCap)
                        break;
                }
            }

            if (frontierSeeds.Count == 0)
                return null;

            // Connected Frontier Clustering (8-connected flood-fill over unexploredMask):
            // Groups contiguous unexplored cells into macro clusters so tiny wall-edge slivers
            // are cleanly distinguished from real unexplored corridors and open wings.
            var clusterVisited = ArrayPool<byte>.Shared.Rent(cTotal);
            var floodQueue = ArrayPool<int>.Shared.Rent(Math.Max(64, frontierSeeds.Count * 2));
            try
            {
                Array.Clear(clusterVisited, 0, cTotal);
                var clusters = new List<(int EntryX, int EntryY, int EntryDist, float CentroidX, float CentroidY, int Size)>(32);
                ReadOnlySpan<(int dcx, int dcy)> dirs8 =
                [
                    (-1, 0), (1, 0), (0, -1), (0, 1),
                    (-1, -1), (1, -1), (-1, 1), (1, 1),
                ];

                for (var sIdx = 0; sIdx < frontierSeeds.Count; sIdx++)
                {
                    var seedCi = frontierSeeds[sIdx];
                    if (clusterVisited[seedCi] != 0 || unexploredMask[seedCi] == 0)
                        continue;

                    var fHead = 0;
                    var fTail = 0;
                    clusterVisited[seedCi] = 1;
                    floodQueue[fTail++] = seedCi;

                    var size = 0;
                    var sumX = 0L;
                    var sumY = 0L;
                    var bestEntryDist = int.MaxValue;
                    var entryX = originX + ((seedCi % cw) << 1);
                    var entryY = originY + ((seedCi / cw) << 1);

                    while (fHead < fTail)
                    {
                        var cur = floodQueue[fHead++];
                        var cx = cur % cw;
                        var cy = cur / cw;
                        var gx = originX + (cx << 1);
                        var gy = originY + (cy << 1);
                        var d = distMap[cur];

                        size++;
                        sumX += gx;
                        sumY += gy;

                        if (d >= minDist && d < bestEntryDist)
                        {
                            bestEntryDist = d;
                            entryX = gx;
                            entryY = gy;
                        }

                        for (var i = 0; i < dirs8.Length; i++)
                        {
                            var ncx = cx + dirs8[i].dcx;
                            var ncy = cy + dirs8[i].dcy;
                            if ((uint)ncx >= (uint)cw || (uint)ncy >= (uint)ch)
                                continue;
                            var nci = ncy * cw + ncx;
                            if (clusterVisited[nci] != 0 || unexploredMask[nci] == 0)
                                continue;

                            clusterVisited[nci] = 1;
                            if (fTail < floodQueue.Length)
                                floodQueue[fTail++] = nci;
                        }
                    }

                    if (bestEntryDist < int.MaxValue && size > 0)
                    {
                        clusters.Add((entryX, entryY, bestEntryDist, (float)sumX / size, (float)sumY / size, size));
                    }
                }

                if (clusters.Count == 0)
                    return null;

                var ctx = context ?? default;
                var minClusterCells = ctx.MinClusterCells > 0 ? ctx.MinClusterCells : 6;
                var hasMacroCluster = false;
                for (var i = 0; i < clusters.Count; i++)
                {
                    if (clusters[i].Size >= minClusterCells)
                    {
                        hasMacroCluster = true;
                        break;
                    }
                }

                var playerPos = new Vector2(startX, startY);
                var heading = new Vector2(ctx.HeadingX, ctx.HeadingY);
                var hasHeading = heading.LengthSquared() > 0.25f;
                if (hasHeading)
                    heading = Vector2.Normalize(heading);

                var hasSpawn = float.IsFinite(ctx.SpawnX) && float.IsFinite(ctx.SpawnY);
                var spawnPos = hasSpawn ? new Vector2(ctx.SpawnX, ctx.SpawnY) : Vector2.Zero;
                var playerDistFromSpawn = hasSpawn ? Vector2.Distance(playerPos, spawnPos) : 0f;

                var hasCommitted = ctx.CommittedX != int.MinValue && ctx.CommittedY != int.MinValue;
                var committedPos = hasCommitted ? new Vector2(ctx.CommittedX, ctx.CommittedY) : Vector2.Zero;
                var hysteresisBonus = ctx.HysteresisBonus > 1.0f ? ctx.HysteresisBonus : 1.35f;

                var bestScore = float.NegativeInfinity;
                var bestDist = int.MaxValue;
                FrontierTarget? best = null;

                for (var i = 0; i < clusters.Count; i++)
                {
                    var c = clusters[i];
                    if (hasMacroCluster && c.Size < minClusterCells)
                        continue;

                    // Sublinear information-gain vs travel-cost (eliminates the old +4 tiny-sliver bias)
                    var score = MathF.Sqrt(c.Size) / (c.EntryDist + 18f);

                    var centroidPos = new Vector2(c.CentroidX, c.CentroidY);
                    var entryPos = new Vector2(c.EntryX, c.EntryY);
                    var toCluster = centroidPos - playerPos;
                    var toLen = toCluster.Length();
                    if (toLen < 1f)
                    {
                        toCluster = entryPos - playerPos;
                        toLen = toCluster.Length();
                    }

                    // 1) Heading Continuity: reward forward exploration along current travel direction, penalize 180-deg flip-flops
                    if (hasHeading && toLen > 1f)
                    {
                        var dot = Vector2.Dot(toCluster / toLen, heading);
                        if (dot >= 0f)
                            score *= 1.0f + 0.55f * dot;
                        else if (dot < -0.25f)
                            score *= 0.42f;
                        else
                            score *= 0.85f;
                    }

                    // 2) Macro Anti-Backtracking Bias relative to zone SpawnOrigin
                    if (hasSpawn && playerDistFromSpawn >= 25f)
                    {
                        var clusterDistFromSpawn = Vector2.Distance(centroidPos, spawnPos);
                        if (clusterDistFromSpawn > playerDistFromSpawn + 10f)
                            score *= 1.18f;
                        else if (clusterDistFromSpawn < playerDistFromSpawn - 12f)
                            score *= 0.68f;
                    }

                    // 3) Visit-Recency Tabu Penalty (discourage re-entering heavily traversed sectors)
                    if (ctx.GetVisitCount is not null)
                    {
                        var visits = Math.Max(
                            ctx.GetVisitCount(c.EntryX, c.EntryY),
                            ctx.GetVisitCount((int)MathF.Round(c.CentroidX), (int)MathF.Round(c.CentroidY)));
                        if (visits > 0)
                            score /= 1.0f + 0.35f * MathF.Min(visits, 8);
                    }

                    // 4) Target Commitment Hysteresis: retain committed frontier unless a rival beats it cleanly
                    if (hasCommitted)
                    {
                        var distToCommitted = MathF.Min(
                            Vector2.Distance(entryPos, committedPos),
                            Vector2.Distance(centroidPos, committedPos));
                        if (distToCommitted <= 24f)
                            score *= hysteresisBonus;
                    }

                    if (score > bestScore + 1e-5f || (MathF.Abs(score - bestScore) <= 1e-5f && c.EntryDist < bestDist))
                    {
                        bestScore = score;
                        bestDist = c.EntryDist;
                        best = new FrontierTarget(c.EntryX, c.EntryY, c.EntryDist, c.Size);
                    }
                }

                return best;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(clusterVisited);
                ArrayPool<int>.Shared.Return(floodQueue);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(visited);
            ArrayPool<byte>.Shared.Return(unexploredMask);
            ArrayPool<int>.Shared.Return(distMap);
            ArrayPool<int>.Shared.Return(queueCell);
            ArrayPool<int>.Shared.Return(queueDist);
        }
    }
}
