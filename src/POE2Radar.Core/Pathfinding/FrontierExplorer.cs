using System.Buffers;

namespace POE2Radar.Core.Pathfinding;

public readonly record struct FrontierTarget(int X, int Y, float Distance, int ClusterSize);

public static class FrontierExplorer
{
    private const int Stride = 2;
    private const int ClusterRadiusCoarse = 4;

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
        Func<int, int, bool>? isBlocked = null)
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
            queueCell[qTail] = startCi;
            queueDist[qTail] = 0;
            qTail++;

            var minCx = startCx;
            var maxCx = startCx;
            var minCy = startCy;
            var maxCy = startCy;

            var candidates = new List<(int Cx, int Cy, int X, int Y, int Dist)>();
            ReadOnlySpan<(int dcx, int dcy)> dirs = [(-1, 0), (1, 0), (0, -1), (0, 1)];

            while (qHead < qTail)
            {
                var ci = queueCell[qHead];
                var dist = queueDist[qHead];
                qHead++;

                var cx = ci % cw;
                var cy = ci / cw;
                var gx = originX + (cx << 1);
                var gy = originY + (cy << 1);

                if (cx < minCx) minCx = cx;
                if (cx > maxCx) maxCx = cx;
                if (cy < minCy) minCy = cy;
                if (cy > maxCy) maxCy = cy;

                if (!isExplored(gx, gy))
                {
                    var blocked = isBlocked is not null && isBlocked(gx, gy);
                    if (!blocked)
                    {
                        unexploredMask[ci] = 1;
                        if (dist >= minDist && dist <= maxDist)
                            candidates.Add((cx, cy, gx, gy, dist));
                    }
                }

                var nextDist = dist + Stride;
                if (nextDist > maxDist || qTail >= qCap)
                    continue;

                for (var i = 0; i < dirs.Length; i++)
                {
                    var (dcx, dcy) = dirs[i];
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
                    queueCell[qTail] = nci;
                    queueDist[qTail] = nextDist;
                    qTail++;
                    if (qTail >= qCap)
                        break;
                }
            }

            if (candidates.Count == 0)
                return null;

            var boxW = maxCx - minCx + 1;
            var boxH = maxCy - minCy + 1;
            var pStride = boxW + 1;
            var prefixLen = pStride * (boxH + 1);
            var prefix = ArrayPool<int>.Shared.Rent(prefixLen);

            try
            {
                Array.Clear(prefix, 0, pStride);
                for (var by = 0; by < boxH; by++)
                {
                    var rowSum = 0;
                    var srcRow = (minCy + by) * cw + minCx;
                    var dstRow = (by + 1) * pStride;
                    var prevRow = by * pStride;
                    prefix[dstRow] = 0;
                    for (var bx = 0; bx < boxW; bx++)
                    {
                        rowSum += unexploredMask[srcRow + bx];
                        prefix[dstRow + bx + 1] = prefix[prevRow + bx + 1] + rowSum;
                    }
                }

                var bestScore = float.NegativeInfinity;
                var bestDist = int.MaxValue;
                FrontierTarget? best = null;

                for (var i = 0; i < candidates.Count; i++)
                {
                    var (cx, cy, gx, gy, dist) = candidates[i];
                    var lx = cx - minCx;
                    var ly = cy - minCy;

                    var x0 = Math.Max(0, lx - ClusterRadiusCoarse);
                    var y0 = Math.Max(0, ly - ClusterRadiusCoarse);
                    var x1 = Math.Min(boxW - 1, lx + ClusterRadiusCoarse);
                    var y1 = Math.Min(boxH - 1, ly + ClusterRadiusCoarse);

                    var cluster = prefix[(y1 + 1) * pStride + (x1 + 1)]
                                - prefix[y0 * pStride + (x1 + 1)]
                                - prefix[(y1 + 1) * pStride + x0]
                                + prefix[y0 * pStride + x0];

                    var score = (cluster + 4f) / (dist + 12f);
                    if (score > bestScore + 1e-4f || (MathF.Abs(score - bestScore) <= 1e-4f && dist < bestDist))
                    {
                        bestScore = score;
                        bestDist = dist;
                        best = new FrontierTarget(gx, gy, dist, cluster);
                    }
                }

                return best;
            }
            finally
            {
                ArrayPool<int>.Shared.Return(prefix);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(visited);
            ArrayPool<byte>.Shared.Return(unexploredMask);
            ArrayPool<int>.Shared.Return(queueCell);
            ArrayPool<int>.Shared.Return(queueDist);
        }
    }
}
