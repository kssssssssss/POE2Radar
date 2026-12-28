using System.Buffers;

namespace POE2Radar.Core.Pathfinding;

public static class AStarPathfinder
{
    public readonly record struct PathResult(List<(int X, int Y)> Points, float GridDistance, int NodesVisited);
    public readonly record struct PartialPathResult(PathResult Path, bool ReachedGoal, bool IsGateBridge = false);

    private const float DiagonalCost = 1.41421356f;

    public static PathResult? FindPath(byte[] walkable, int width, int height,
        int startX, int startY, int endX, int endY, int maxNodes = 100_000)
        => FindPath(walkable, width, height, startX, startY, endX, endY, dangerCost: null, dangerWeight: 0f, maxNodes: maxNodes);

    public static PathResult? FindPath(byte[] walkable, int width, int height,
        int startX, int startY, int goalX, int goalY,
        byte[]? dangerCost, float dangerWeight = 2.0f, int maxNodes = 300_000)
    {
        var res = FindPathInternal(walkable, width, height, startX, startY, goalX, goalY, dangerCost, dangerWeight, maxNodes, allowPartial: false);
        return res is { ReachedGoal: true } r ? r.Path : null;
    }

    /// <summary>
    /// Runs A* and returns either the complete path to goal or, if the goal is unreachable / node budget is hit,
    /// the path to the reachable cell closest to the goal (provided it makes meaningful progress).
    /// </summary>
    public static PartialPathResult? FindPathWithPartial(byte[] walkable, int width, int height,
        int startX, int startY, int goalX, int goalY,
        byte[]? dangerCost = null, float dangerWeight = 2.0f, int maxNodes = 300_000)
        => FindPathInternal(walkable, width, height, startX, startY, goalX, goalY, dangerCost, dangerWeight, maxNodes, allowPartial: true);

    /// <summary>
    /// Hierarchical global-map pathfinder designed for large PoE2 maps (e.g. 2000x2000).
    /// On small grids (&lt; 320px per side or short straight-line distance &lt;= 140), runs exact 1x1 A*.
    /// On large maps, builds/uses a 4x downsampled coarse grid (16x fewer cells, preserving narrow doorways
    /// via max-walkability per 4x4 block), snaps landmark goals up to 120 cells onto real walkable floor,
    /// solves the entire map in ~10-20ms without ever exhausting node budgets, and lifts waypoints back to
    /// exact 1x1 walkable coordinates.
    /// </summary>
    public static PartialPathResult? FindGlobalPath(
        byte[] walkable,
        int width,
        int height,
        int startX,
        int startY,
        int goalX,
        int goalY,
        byte[]? dangerCost = null,
        float dangerWeight = 1.5f,
        int maxNodes = 400_000,
        int goalSnapRadius = 120)
    {
        if (walkable is null || width <= 0 || height <= 0) return null;
        var totalLong = (long)width * height;
        if (totalLong <= 0 || totalLong > walkable.Length || totalLong > int.MaxValue) return null;

        startX = Math.Clamp(startX, 0, width - 1);
        startY = Math.Clamp(startY, 0, height - 1);
        goalX = Math.Clamp(goalX, 0, width - 1);
        goalY = Math.Clamp(goalY, 0, height - 1);

        if (!IsWalkable(walkable, width, startX, startY))
            (startX, startY) = NearestWalkable(walkable, width, height, startX, startY, minValue: 2, maxRadius: 32);
        if (!IsWalkable(walkable, width, goalX, goalY))
            (goalX, goalY) = NearestWalkable(walkable, width, height, goalX, goalY, minValue: 2, maxRadius: goalSnapRadius);

        if (!IsWalkable(walkable, width, startX, startY) || !IsWalkable(walkable, width, goalX, goalY))
            return null;

        var straightDist = MathF.Sqrt((goalX - startX) * (float)(goalX - startX) + (goalY - startY) * (float)(goalY - startY));
        // For small maps or short local paths, exact 1x1 A* is fast and optimal.
        if ((width <= 320 && height <= 320) || straightDist <= 140f)
        {
            var direct = FindPathInternal(walkable, width, height, startX, startY, goalX, goalY, dangerCost, dangerWeight, maxNodes, allowPartial: true, goalSnapRadius: goalSnapRadius);
            if (direct is { ReachedGoal: true })
                return direct;
            if (width <= 320 && height <= 320)
                return direct;
        }

        // Large-map hierarchical 4x coarse global A*
        const int scale = 4;
        var cw = (width + scale - 1) / scale;
        var ch = (height + scale - 1) / scale;
        var cTotal = cw * ch;
        var cWalk = ArrayPool<byte>.Shared.Rent(cTotal);
        var cDanger = ArrayPool<byte>.Shared.Rent(cTotal);
        var bestLocalX = ArrayPool<int>.Shared.Rent(cTotal);
        var bestLocalY = ArrayPool<int>.Shared.Rent(cTotal);

        try
        {
            Array.Clear(cWalk, 0, cTotal);
            Array.Clear(cDanger, 0, cTotal);

            var hasDanger = dangerCost is not null && dangerCost.Length >= (int)totalLong && dangerWeight > 0f;

            for (var cy = 0; cy < ch; cy++)
            {
                var y0 = cy * scale;
                var y1 = Math.Min(height, y0 + scale);
                var cRow = cy * cw;
                for (var cx = 0; cx < cw; cx++)
                {
                    var x0 = cx * scale;
                    var x1 = Math.Min(width, x0 + scale);
                    byte bestVal = 0;
                    byte minDanger = byte.MaxValue;
                    var bx = x0;
                    var by = y0;
                    var walkSumX = 0;
                    var walkSumY = 0;
                    var walkCnt = 0;

                    for (var y = y0; y < y1; y++)
                    {
                        var row = y * width;
                        for (var x = x0; x < x1; x++)
                        {
                            var v = walkable[row + x];
                            if (v == 0) continue;
                            walkSumX += x;
                            walkSumY += y;
                            walkCnt++;
                            var d = hasDanger ? dangerCost![row + x] : (byte)0;
                            // Prefer higher native clearance nibble, breaking ties by lower danger cost
                            if (v > bestVal || (v == bestVal && d < minDanger))
                            {
                                bestVal = v;
                                minDanger = d;
                                bx = x;
                                by = y;
                            }
                        }
                    }

                    // Tie-break equal-quality cells toward the walkable centroid of the coarse block
                    // instead of the first (top-left/-X/-Y) cell, which hugs bridge railings and catwalk edges.
                    if (walkCnt > 1)
                    {
                        var meanX = walkSumX / (float)walkCnt;
                        var meanY = walkSumY / (float)walkCnt;
                        var bestDistSq = float.MaxValue;
                        for (var y = y0; y < y1; y++)
                        {
                            var row = y * width;
                            for (var x = x0; x < x1; x++)
                            {
                                if (walkable[row + x] != bestVal) continue;
                                var d = hasDanger ? dangerCost![row + x] : (byte)0;
                                if (d != minDanger) continue;
                                var dx = x - meanX;
                                var dy = y - meanY;
                                var distSq = dx * dx + dy * dy;
                                if (distSq < bestDistSq)
                                {
                                    bestDistSq = distSq;
                                    bx = x;
                                    by = y;
                                }
                            }
                        }
                    }

                    var ci = cRow + cx;
                    cWalk[ci] = bestVal;
                    cDanger[ci] = bestVal > 0 && hasDanger ? minDanger : (byte)0;
                    bestLocalX[ci] = bx;
                    bestLocalY[ci] = by;
                }
            }

            var csx = Math.Clamp(startX / scale, 0, cw - 1);
            var csy = Math.Clamp(startY / scale, 0, ch - 1);
            var cgx = Math.Clamp(goalX / scale, 0, cw - 1);
            var cgy = Math.Clamp(goalY / scale, 0, ch - 1);

            var coarseRes = FindPathInternal(
                cWalk, cw, ch, csx, csy, cgx, cgy,
                hasDanger ? cDanger : null,
                dangerWeight,
                maxNodes: Math.Max(cTotal, 250_000),
                allowPartial: true,
                goalSnapRadius: Math.Max(32, goalSnapRadius / scale));

            // Gate/Barricade Bridge Discovery: when a closed dynamic door/barricade (e.g. ConquerorsBlocker)
            // disconnects the player's component from the goal's component, Euclidean partial A* either returns
            // null (when already standing at the cliff closest to the goal) or pulls toward a dead-end cliff
            // and oscillates when the blocker streams in/out of AOI.
            // Detect the narrowest thin-wall bridge (<= 32 grid cells) between Comp(start) and Comp(goal) and
            // route straight to the approach side of that gate instead.
            var isGateBridge = false;
            PartialPathResult cr;
            if (coarseRes is { ReachedGoal: true, Path.Points.Count: > 0 } directCoarse)
            {
                cr = directCoarse;
            }
            else if (TryFindComponentBridge(cWalk, cw, ch, csx, csy, cgx, cgy, maxGapCoarseCells: 8, out var bridgeAx, out var bridgeAy)
                && FindPathInternal(
                    cWalk, cw, ch, csx, csy, bridgeAx, bridgeAy,
                    hasDanger ? cDanger : null,
                    dangerWeight,
                    maxNodes: Math.Max(cTotal, 250_000),
                    allowPartial: false,
                    goalSnapRadius: 8) is { ReachedGoal: true, Path.Points.Count: > 0 } br)
            {
                cr = br;
                isGateBridge = true;
            }
            else if (coarseRes is { Path.Points.Count: > 0 } partialCoarse)
            {
                cr = partialCoarse;
            }
            else
            {
                return null;
            }

            // Lift coarse path back to exact 1x1 walkable coordinates
            var lifted = new List<(int X, int Y)>(cr.Path.Points.Count + 2) { (startX, startY) };
            for (var i = 1; i < cr.Path.Points.Count; i++)
            {
                var cp = cr.Path.Points[i];
                var ci = cp.Y * cw + cp.X;
                var lx = bestLocalX[ci];
                var ly = bestLocalY[ci];
                if (lifted[^1] != (lx, ly))
                    lifted.Add((lx, ly));
            }
            if (!isGateBridge && cr.ReachedGoal && lifted[^1] != (goalX, goalY))
                lifted.Add((goalX, goalY));

            // Stitch any local 1x1 gaps between consecutive lifted points (or refine the near segment)
            var refined = RefineNearSegment(walkable, width, height, dangerCost, dangerWeight, lifted, refinePointsCount: 18);

            var gridDist = 0f;
            for (var i = 1; i < refined.Count; i++)
            {
                var dx = refined[i].X - refined[i - 1].X;
                var dy = refined[i].Y - refined[i - 1].Y;
                gridDist += MathF.Sqrt(dx * dx + dy * dy);
            }

            var reachedFinal = cr.ReachedGoal && !isGateBridge;
            return new PartialPathResult(new PathResult(refined, gridDist, cr.Path.NodesVisited), reachedFinal, isGateBridge);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(cWalk);
            ArrayPool<byte>.Shared.Return(cDanger);
            ArrayPool<int>.Shared.Return(bestLocalX);
            ArrayPool<int>.Shared.Return(bestLocalY);
        }
    }

    private static List<(int X, int Y)> RefineNearSegment(
        byte[] walkable,
        int width,
        int height,
        byte[]? dangerCost,
        float dangerWeight,
        List<(int X, int Y)> coarseLifted,
        int refinePointsCount)
    {
        if (coarseLifted.Count <= 2) return coarseLifted;
        var anchorIdx = Math.Min(refinePointsCount, coarseLifted.Count - 1);
        var start = coarseLifted[0];
        var anchor = coarseLifted[anchorIdx];

        var local = FindPathInternal(
            walkable, width, height,
            start.X, start.Y, anchor.X, anchor.Y,
            dangerCost, dangerWeight,
            maxNodes: 25_000,
            allowPartial: false,
            goalSnapRadius: 16);

        if (local is not { ReachedGoal: true, Path.Points.Count: > 1 } lp)
            return coarseLifted;

        var combined = new List<(int X, int Y)>(lp.Path.Points.Count + coarseLifted.Count - anchorIdx);
        combined.AddRange(lp.Path.Points);
        for (var i = anchorIdx + 1; i < coarseLifted.Count; i++)
            combined.Add(coarseLifted[i]);
        return combined;
    }

    /// <summary>
    /// Finds the narrowest thin-wall bridge (closed door, caravan barricade, boss gate) separating the
    /// start connected component from the goal connected component on the 4x coarse grid.
    /// Returns the coarse cell on the player's side of that bridge so the agent approaches the real
    /// chokepoint rather than walking into a Euclidean dead-end cliff facing the goal.
    /// </summary>
    private static bool TryFindComponentBridge(
        byte[] cWalk,
        int cw,
        int ch,
        int csx,
        int csy,
        int cgx,
        int cgy,
        int maxGapCoarseCells,
        out int bridgeAx,
        out int bridgeAy)
    {
        bridgeAx = csx;
        bridgeAy = csy;
        var total = cw * ch;
        if (total <= 0) return false;

        if (cWalk[csy * cw + csx] == 0)
            (csx, csy) = NearestWalkable(cWalk, cw, ch, csx, csy, minValue: 1, maxRadius: 8);
        if (cWalk[cgy * cw + cgx] == 0)
            (cgx, cgy) = NearestWalkable(cWalk, cw, ch, cgx, cgy, minValue: 1, maxRadius: 32);
        if (cWalk[csy * cw + csx] == 0 || cWalk[cgy * cw + cgx] == 0)
            return false;

        var comp = ArrayPool<byte>.Shared.Rent(total);
        var queue = ArrayPool<int>.Shared.Rent(total);
        try
        {
            Array.Clear(comp, 0, total);

            void Flood(int sx, int sy, byte tag)
            {
                ReadOnlySpan<int> dxs = [1, -1, 0, 0];
                ReadOnlySpan<int> dys = [0, 0, 1, -1];
                var sIdx = sy * cw + sx;
                if (comp[sIdx] != 0) return;
                int qh = 0, qt = 0;
                comp[sIdx] = tag;
                queue[qt++] = sIdx;
                while (qh < qt)
                {
                    var cur = queue[qh++];
                    var x = cur % cw;
                    var y = cur / cw;
                    for (int d = 0; d < 4; d++)
                    {
                        var nx = x + dxs[d];
                        var ny = y + dys[d];
                        if ((uint)nx >= (uint)cw || (uint)ny >= (uint)ch) continue;
                        var ni = ny * cw + nx;
                        if (comp[ni] != 0 || cWalk[ni] == 0) continue;
                        comp[ni] = tag;
                        queue[qt++] = ni;
                    }
                }
            }

            Flood(csx, csy, 1);
            if (comp[cgy * cw + cgx] == 1)
                return false; // Already connected on 4-conn coarse grid
            Flood(cgx, cgy, 2);

            var maxGap = Math.Clamp(maxGapCoarseCells, 2, 12);
            var maxGapSq = maxGap * maxGap;
            var bestGapSq = int.MaxValue;
            var bestTieDist = float.MaxValue;
            var found = false;

            for (int y = 0; y < ch; y++)
            {
                var row = y * cw;
                for (int x = 0; x < cw; x++)
                {
                    var idx = row + x;
                    if (comp[idx] != 1) continue;

                    // Only inspect boundary cells of Comp 1 adjacent to a wall
                    var isBoundary = (x > 0 && cWalk[idx - 1] == 0)
                        || (x + 1 < cw && cWalk[idx + 1] == 0)
                        || (y > 0 && cWalk[idx - cw] == 0)
                        || (y + 1 < ch && cWalk[idx + cw] == 0);
                    if (!isBoundary) continue;

                    var y0 = Math.Max(0, y - maxGap);
                    var y1 = Math.Min(ch - 1, y + maxGap);
                    var x0 = Math.Max(0, x - maxGap);
                    var x1 = Math.Min(cw - 1, x + maxGap);
                    for (int ny = y0; ny <= y1; ny++)
                    {
                        var dy = ny - y;
                        var dySq = dy * dy;
                        if (dySq > bestGapSq) continue;
                        var nRow = ny * cw;
                        for (int nx = x0; nx <= x1; nx++)
                        {
                            if (comp[nRow + nx] != 2) continue;
                            var dx = nx - x;
                            var dSq = dx * dx + dySq;
                            if (dSq > maxGapSq || dSq > bestGapSq) continue;

                            var tieDist = MathF.Sqrt((x - csx) * (float)(x - csx) + (y - csy) * (float)(y - csy))
                                + MathF.Sqrt((nx - cgx) * (float)(nx - cgx) + (ny - cgy) * (float)(ny - cgy));
                            if (dSq < bestGapSq || (dSq == bestGapSq && tieDist < bestTieDist))
                            {
                                bestGapSq = dSq;
                                bestTieDist = tieDist;
                                bridgeAx = x;
                                bridgeAy = y;
                                found = true;
                            }
                        }
                    }
                }
            }

            return found;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(comp);
            ArrayPool<int>.Shared.Return(queue);
        }
    }

    private static PartialPathResult? FindPathInternal(byte[] walkable, int width, int height,
        int startX, int startY, int goalX, int goalY,
        byte[]? dangerCost, float dangerWeight, int maxNodes, bool allowPartial, int goalSnapRadius = 20)
    {
        if (walkable is null || width <= 0 || height <= 0 || maxNodes <= 0) return null;
        var totalLong = (long)width * height;
        if (totalLong <= 0 || totalLong > walkable.Length || totalLong > int.MaxValue) return null;
        var total = (int)totalLong;

        startX = Math.Clamp(startX, 0, width - 1);
        startY = Math.Clamp(startY, 0, height - 1);
        goalX = Math.Clamp(goalX, 0, width - 1);
        goalY = Math.Clamp(goalY, 0, height - 1);

        if (!IsWalkable(walkable, width, startX, startY))
            (startX, startY) = NearestWalkable(walkable, width, height, startX, startY);
        if (!IsWalkable(walkable, width, goalX, goalY))
            (goalX, goalY) = NearestWalkable(walkable, width, height, goalX, goalY, minValue: 1, maxRadius: goalSnapRadius);

        if (!IsWalkable(walkable, width, startX, startY) || !IsWalkable(walkable, width, goalX, goalY))
            return null;

        if (startX == goalX && startY == goalY)
            return new PartialPathResult(new PathResult([(startX, startY)], 0f, 1), true);

        var useDanger = dangerCost is not null && dangerCost.Length >= total && dangerWeight > 0f;
        var gScore = ArrayPool<float>.Shared.Rent(total);
        var cameFrom = ArrayPool<int>.Shared.Rent(total);
        var closed = ArrayPool<byte>.Shared.Rent(total);

        try
        {
            Array.Fill(gScore, float.PositiveInfinity, 0, total);
            Array.Fill(cameFrom, -1, 0, total);
            Array.Clear(closed, 0, total);

            var open = new PriorityQueue<int, float>();
            var startKey = startY * width + startX;
            var goalKey = goalY * width + goalX;
            gScore[startKey] = 0f;
            var startH = Heuristic(startX, startY, goalX, goalY);
            open.Enqueue(startKey, startH);

            var bestPartialKey = startKey;
            var bestPartialH = startH;

            var visited = 0;
            ReadOnlySpan<(int dx, int dy, float cost)> neighbors =
            [
                (-1, 0, 1f), (1, 0, 1f), (0, -1, 1f), (0, 1, 1f),
                (-1, -1, DiagonalCost), (1, -1, DiagonalCost), (-1, 1, DiagonalCost), (1, 1, DiagonalCost),
            ];

            while (open.Count > 0 && visited < maxNodes)
            {
                var cur = open.Dequeue();
                if (closed[cur] != 0) continue;
                closed[cur] = 1;
                visited++;

                if (cur == goalKey)
                    return new PartialPathResult(new PathResult(ReconstructPath(cameFrom, cur, startKey, width), gScore[cur], visited), true);

                var cx = cur % width;
                var cy = cur / width;
                var curH = Heuristic(cx, cy, goalX, goalY);
                if (curH < bestPartialH)
                {
                    bestPartialH = curH;
                    bestPartialKey = cur;
                }

                var curG = gScore[cur];

                for (var i = 0; i < neighbors.Length; i++)
                {
                    var (dx, dy, cost) = neighbors[i];
                    var nx = cx + dx;
                    var ny = cy + dy;
                    if ((uint)nx >= (uint)width || (uint)ny >= (uint)height) continue;

                    var ni = ny * width + nx;
                    if (closed[ni] != 0 || walkable[ni] == 0) continue;

                    if (dx != 0 && dy != 0)
                    {
                        if (walkable[cy * width + nx] == 0 || walkable[ny * width + cx] == 0)
                            continue;
                    }

                    var stepCost = useDanger ? cost + dangerCost![ni] * dangerWeight : cost;
                    var tentG = curG + stepCost;
                    if (tentG >= gScore[ni]) continue;

                    cameFrom[ni] = cur;
                    gScore[ni] = tentG;
                    open.Enqueue(ni, tentG + Heuristic(nx, ny, goalX, goalY));
                }
            }

            if (allowPartial && bestPartialKey != startKey && bestPartialH < startH - 2f)
            {
                return new PartialPathResult(
                    new PathResult(ReconstructPath(cameFrom, bestPartialKey, startKey, width), gScore[bestPartialKey], visited),
                    false);
            }

            return null;
        }
        finally
        {
            ArrayPool<float>.Shared.Return(gScore);
            ArrayPool<int>.Shared.Return(cameFrom);
            ArrayPool<byte>.Shared.Return(closed);
        }
    }

    public static bool HasLineOfSight(byte[] walkable, int width, int height, int x0, int y0, int x1, int y1)
    {
        if (walkable is null || width <= 0 || height <= 0 || (long)width * height > walkable.Length)
            return false;
        if ((uint)x0 >= (uint)width || (uint)y0 >= (uint)height ||
            (uint)x1 >= (uint)width || (uint)y1 >= (uint)height)
            return false;
        if (walkable[y0 * width + x0] == 0 || walkable[y1 * width + x1] == 0)
            return false;

        var dx = Math.Abs(x1 - x0);
        var dy = Math.Abs(y1 - y0);
        var sx = x0 < x1 ? 1 : -1;
        var sy = y0 < y1 ? 1 : -1;
        var err = dx - dy;

        var x = x0;
        var y = y0;
        while (x != x1 || y != y1)
        {
            var e2 = err * 2;
            var moveX = e2 > -dy;
            var moveY = e2 < dx;

            if (moveX && moveY)
            {
                if (walkable[y * width + (x + sx)] == 0 || walkable[(y + sy) * width + x] == 0)
                    return false;
                err -= dy;
                x += sx;
                err += dx;
                y += sy;
            }
            else if (moveX)
            {
                err -= dy;
                x += sx;
            }
            else if (moveY)
            {
                err += dx;
                y += sy;
            }

            if (walkable[y * width + x] == 0)
                return false;
        }

        return true;
    }

    /// <summary>
    /// Projectile line-of-sight check that permits endpoints on non-walkable cells (e.g. bosses or
    /// monsters standing on river/prop/cliff edges) and thin props/fences up to
    /// <paramref name="maxThinObstacleCells"/> consecutive blocked interior cells, while rejecting solid walls.
    /// </summary>
    public static bool HasProjectileLineOfSight(
        byte[] walkable,
        int width,
        int height,
        int x0,
        int y0,
        int x1,
        int y1,
        int maxThinObstacleCells = 2,
        int endpointGraceCells = 2)
    {
        if (walkable is null || width <= 0 || height <= 0 || (long)width * height > walkable.Length)
            return false;
        if ((uint)x0 >= (uint)width || (uint)y0 >= (uint)height ||
            (uint)x1 >= (uint)width || (uint)y1 >= (uint)height)
            return false;

        var maxThin = Math.Max(0, maxThinObstacleCells);
        var grace = Math.Max(0, endpointGraceCells);

        var dx = Math.Abs(x1 - x0);
        var dy = Math.Abs(y1 - y0);
        var totalSteps = Math.Max(dx, dy);
        if (totalSteps <= grace * 2)
            return true;

        var sx = x0 < x1 ? 1 : -1;
        var sy = y0 < y1 ? 1 : -1;
        var err = dx - dy;

        var x = x0;
        var y = y0;
        var step = 0;
        var blockedRun = 0;

        while (x != x1 || y != y1)
        {
            var e2 = err * 2;
            if (e2 > -dy)
            {
                err -= dy;
                x += sx;
            }
            if (e2 < dx)
            {
                err += dx;
                y += sy;
            }

            step++;
            if (step > grace && step < totalSteps - grace)
            {
                if (walkable[y * width + x] == 0)
                {
                    blockedRun++;
                    if (blockedRun > maxThin)
                        return false;
                }
                else
                {
                    blockedRun = 0;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Computes a soft per-cell wall-proximity penalty (ring 1 = 10, ring 2 = 4, ring 3 = 1, else 0).
    /// Passing this into <see cref="FindPath(byte[], int, int, int, int, int, int, byte[]?, float, int)"/>
    /// keeps paths centered away from wall corners and pillars without ever blocking narrow doorways.
    /// </summary>
    public static byte[] ComputeWallClearanceCost(byte[] walkable, int width, int height)
    {
        if (walkable is null || width <= 0 || height <= 0)
            return Array.Empty<byte>();
        var totalLong = (long)width * height;
        if (totalLong <= 0 || totalLong > walkable.Length || totalLong > int.MaxValue)
            return Array.Empty<byte>();

        var total = (int)totalLong;
        var cost = new byte[total];

        // Fast path: live PoE2 GridWalkableData already encodes a 0..5 distance-to-wall field.
        // Using the native nibble avoids a 3-pass full-map BFS and gives accurate wall clearance.
        var hasNativeClearance = false;
        for (var i = 0; i < total; i += 17)
        {
            if (walkable[i] >= 3)
            {
                hasNativeClearance = true;
                break;
            }
        }
        if (hasNativeClearance)
        {
            for (var i = 0; i < total; i++)
            {
                cost[i] = walkable[i] switch
                {
                    1 => 18,
                    2 => 8,
                    3 => 3,
                    4 => 1,
                    _ => 0,
                };
            }
            return cost;
        }

        var dist = ArrayPool<byte>.Shared.Rent(total);
        try
        {
            // dist: 0 = wall, 1 = ring 1, 2 = ring 2, 3 = ring 3, 4 = open
            for (var i = 0; i < total; i++)
                dist[i] = walkable[i] == 0 ? (byte)0 : (byte)4;

            for (var ring = 1; ring <= 3; ring++)
            {
                var prev = (byte)(ring - 1);
                var cur = (byte)ring;
                for (var y = 0; y < height; y++)
                {
                    var row = y * width;
                    var yMin = Math.Max(0, y - 1);
                    var yMax = Math.Min(height - 1, y + 1);
                    for (var x = 0; x < width; x++)
                    {
                        var idx = row + x;
                        if (dist[idx] != 4) continue;

                        var xMin = Math.Max(0, x - 1);
                        var xMax = Math.Min(width - 1, x + 1);
                        var nearPrev = false;
                        for (var ny = yMin; ny <= yMax && !nearPrev; ny++)
                        {
                            var nRow = ny * width;
                            for (var nx = xMin; nx <= xMax; nx++)
                            {
                                if (dist[nRow + nx] == prev)
                                {
                                    nearPrev = true;
                                    break;
                                }
                            }
                        }

                        if (nearPrev)
                            dist[idx] = cur;
                    }
                }
            }

            for (var i = 0; i < total; i++)
            {
                cost[i] = dist[i] switch
                {
                    1 => 10,
                    2 => 4,
                    3 => 1,
                    _ => 0,
                };
            }

            return cost;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(dist);
        }
    }

    /// <summary>
    /// Line-of-sight check that also verifies intermediate cells keep at least <paramref name="clearanceRadius"/>
    /// walkable cells of margin from walls so clicking a lookahead point does not clip wall corners.
    /// </summary>
    public static bool HasClearLineOfSight(
        byte[] walkable,
        int width,
        int height,
        int x0,
        int y0,
        int x1,
        int y1,
        int clearanceRadius = 1)
    {
        if (!HasLineOfSight(walkable, width, height, x0, y0, x1, y1))
            return false;
        if (clearanceRadius <= 0)
            return true;

        var dx = Math.Abs(x1 - x0);
        var dy = Math.Abs(y1 - y0);
        var sx = x0 < x1 ? 1 : -1;
        var sy = y0 < y1 ? 1 : -1;
        var err = dx - dy;

        var x = x0;
        var y = y0;
        while (x != x1 || y != y1)
        {
            var e2 = err * 2;
            var moveX = e2 > -dy;
            var moveY = e2 < dx;

            if (moveX && moveY)
            {
                err -= dy;
                x += sx;
                err += dx;
                y += sy;
            }
            else if (moveX)
            {
                err -= dy;
                x += sx;
            }
            else if (moveY)
            {
                err += dx;
                y += sy;
            }

            // Skip start/end points so starting near a wall doesn't reject every ray
            if ((x == x1 && y == y1) || (Math.Abs(x - x0) <= 1 && Math.Abs(y - y0) <= 1))
                continue;

            var yMin = Math.Max(0, y - clearanceRadius);
            var yMax = Math.Min(height - 1, y + clearanceRadius);
            var xMin = Math.Max(0, x - clearanceRadius);
            var xMax = Math.Min(width - 1, x + clearanceRadius);
            for (var ny = yMin; ny <= yMax; ny++)
            {
                var nRow = ny * width;
                for (var nx = xMin; nx <= xMax; nx++)
                {
                    if (walkable[nRow + nx] == 0)
                        return false;
                }
            }
        }

        return true;
    }

    public static List<(int X, int Y)> SimplifyLos(byte[] walkable, int width, int height,
        List<(int X, int Y)> points, int maxSegmentGrid = 28, int clearanceRadius = 0)
    {
        if (points is null || points.Count == 0) return [];
        if (points.Count <= 2) return new List<(int X, int Y)>(points);

        var maxSeg = Math.Max(1, maxSegmentGrid);
        var maxDistSq = (long)maxSeg * maxSeg;
        var result = new List<(int X, int Y)> { points[0] };
        var idx = 0;

        while (idx < points.Count - 1)
        {
            var cur = points[idx];
            var next = idx + 1;

            for (var j = points.Count - 1; j > idx + 1; j--)
            {
                var cand = points[j];
                var dx = cand.X - cur.X;
                var dy = cand.Y - cur.Y;
                if ((long)dx * dx + (long)dy * dy > maxDistSq) continue;

                var ok = clearanceRadius > 0
                    ? HasClearLineOfSight(walkable, width, height, cur.X, cur.Y, cand.X, cand.Y, clearanceRadius)
                    : HasLineOfSight(walkable, width, height, cur.X, cur.Y, cand.X, cand.Y);
                if (ok)
                {
                    next = j;
                    break;
                }
            }

            // Narrow doorway fallback when clearanceRadius > 0 rejected every skip
            if (clearanceRadius > 0 && next == idx + 1)
            {
                for (var j = points.Count - 1; j > idx + 1; j--)
                {
                    var cand = points[j];
                    var dx = cand.X - cur.X;
                    var dy = cand.Y - cur.Y;
                    if ((long)dx * dx + (long)dy * dy > maxDistSq) continue;

                    if (HasLineOfSight(walkable, width, height, cur.X, cur.Y, cand.X, cand.Y))
                    {
                        next = j;
                        break;
                    }
                }
            }

            result.Add(points[next]);
            idx = next;
        }

        return result;
    }

    public static List<(int X, int Y)> Simplify(List<(int X, int Y)> path, int every = 4)
    {
        if (path.Count <= 2) return path;
        var result = new List<(int, int)> { path[0] };
        for (var i = every; i < path.Count - 1; i += every)
            result.Add(path[i]);
        result.Add(path[^1]);
        return result;
    }

    private static float Heuristic(int ax, int ay, int bx, int by)
    {
        var dx = Math.Abs(ax - bx);
        var dy = Math.Abs(ay - by);
        return dx + dy + (DiagonalCost - 2f) * Math.Min(dx, dy);
    }

    private static bool IsWalkable(byte[] grid, int width, int x, int y)
        => grid[y * width + x] != 0;

    public static (int x, int y) NearestWalkable(byte[] grid, int width, int height, int x, int y, int maxRadius = 20)
        => NearestWalkable(grid, width, height, x, y, minValue: 1, maxRadius: maxRadius);

    public static (int x, int y) NearestWalkable(byte[] grid, int width, int height, int x, int y, byte minValue, int maxRadius = 20)
    {
        if (grid is null || width <= 0 || height <= 0) return (x, y);
        x = Math.Clamp(x, 0, width - 1);
        y = Math.Clamp(y, 0, height - 1);
        if (grid[y * width + x] >= minValue) return (x, y);

        for (var r = 1; r < maxRadius; r++)
        {
            var topY = y - r;
            var botY = y + r;
            var leftX = x - r;
            var rightX = x + r;

            if ((uint)topY < (uint)height)
            {
                var row = topY * width;
                var xStart = Math.Max(0, leftX);
                var xEnd = Math.Min(width - 1, rightX);
                for (var nx = xStart; nx <= xEnd; nx++)
                    if (grid[row + nx] >= minValue) return (nx, topY);
            }

            if ((uint)botY < (uint)height)
            {
                var row = botY * width;
                var xStart = Math.Max(0, leftX);
                var xEnd = Math.Min(width - 1, rightX);
                for (var nx = xStart; nx <= xEnd; nx++)
                    if (grid[row + nx] >= minValue) return (nx, botY);
            }

            var yStart = Math.Max(0, topY + 1);
            var yEnd = Math.Min(height - 1, botY - 1);

            if ((uint)leftX < (uint)width)
            {
                for (var ny = yStart; ny <= yEnd; ny++)
                    if (grid[ny * width + leftX] >= minValue) return (leftX, ny);
            }

            if ((uint)rightX < (uint)width)
            {
                for (var ny = yStart; ny <= yEnd; ny++)
                    if (grid[ny * width + rightX] >= minValue) return (rightX, ny);
            }
        }
        return minValue > 1 ? NearestWalkable(grid, width, height, x, y, minValue: 1, maxRadius: maxRadius) : (x, y);
    }

    private static List<(int X, int Y)> ReconstructPath(int[] cameFrom, int current, int startKey, int width)
    {
        var path = new List<(int, int)>();
        while (current >= 0)
        {
            path.Add((current % width, current / width));
            if (current == startKey) break;
            current = cameFrom[current];
        }
        path.Reverse();
        return path;
    }
}
