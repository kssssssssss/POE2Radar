using System.Buffers;

namespace POE2Radar.Core.Pathfinding;

public static class AStarPathfinder
{
    public readonly record struct PathResult(List<(int X, int Y)> Points, float GridDistance, int NodesVisited);

    private const float DiagonalCost = 1.41421356f;

    public static PathResult? FindPath(byte[] walkable, int width, int height,
        int startX, int startY, int endX, int endY, int maxNodes = 100_000)
        => FindPath(walkable, width, height, startX, startY, endX, endY, dangerCost: null, dangerWeight: 0f, maxNodes: maxNodes);

    public static PathResult? FindPath(byte[] walkable, int width, int height,
        int startX, int startY, int goalX, int goalY,
        byte[]? dangerCost, float dangerWeight = 2.0f, int maxNodes = 300_000)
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
            (goalX, goalY) = NearestWalkable(walkable, width, height, goalX, goalY);

        if (!IsWalkable(walkable, width, startX, startY) || !IsWalkable(walkable, width, goalX, goalY))
            return null;

        if (startX == goalX && startY == goalY)
            return new PathResult([(startX, startY)], 0f, 1);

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
            open.Enqueue(startKey, Heuristic(startX, startY, goalX, goalY));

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
                    return new PathResult(ReconstructPath(cameFrom, cur, startKey, width), gScore[cur], visited);

                var cx = cur % width;
                var cy = cur / width;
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

    public static List<(int X, int Y)> SimplifyLos(byte[] walkable, int width, int height,
        List<(int X, int Y)> points, int maxSegmentGrid = 28)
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

                if (HasLineOfSight(walkable, width, height, cur.X, cur.Y, cand.X, cand.Y))
                {
                    next = j;
                    break;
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

    internal static (int x, int y) NearestWalkable(byte[] grid, int width, int height, int x, int y, int maxRadius = 20)
    {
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
                    if (grid[row + nx] != 0) return (nx, topY);
            }

            if ((uint)botY < (uint)height)
            {
                var row = botY * width;
                var xStart = Math.Max(0, leftX);
                var xEnd = Math.Min(width - 1, rightX);
                for (var nx = xStart; nx <= xEnd; nx++)
                    if (grid[row + nx] != 0) return (nx, botY);
            }

            var yStart = Math.Max(0, topY + 1);
            var yEnd = Math.Min(height - 1, botY - 1);

            if ((uint)leftX < (uint)width)
            {
                for (var ny = yStart; ny <= yEnd; ny++)
                    if (grid[ny * width + leftX] != 0) return (leftX, ny);
            }

            if ((uint)rightX < (uint)width)
            {
                for (var ny = yStart; ny <= yEnd; ny++)
                    if (grid[ny * width + rightX] != 0) return (rightX, ny);
            }
        }
        return (x, y);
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
