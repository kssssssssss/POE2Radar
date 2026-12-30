using System.Buffers;
using System.Numerics;

namespace POE2Radar.Core.Pathfinding;

/// <summary>
/// Single vertex along a Medial-Axis-recentered, Funnel-aligned navigation corridor.
/// </summary>
public readonly record struct CorridorNode(
    int X,
    int Y,
    float HalfWidth,
    float ArcLength,
    bool IsNarrow);

/// <summary>
/// Result of projecting the player's current position monotonically onto a <see cref="PathCorridor"/>.
/// </summary>
public readonly record struct CorridorProjection(
    int SegmentIndex,
    Vector2 ClosestPoint,
    float RemainingArcLength,
    float CrossTrackError,
    float LocalHalfWidth,
    bool IsNarrow);

/// <summary>
/// Output of width- and curvature-regulated Pure Pursuit along a <see cref="PathCorridor"/>.
/// </summary>
public readonly record struct RegulatedLookaheadTarget(
    int X,
    int Y,
    float RegulatedLookahead,
    float LocalHalfWidth,
    bool IsNarrow,
    bool HadVisibleLos,
    bool StoppedAtSharpCorner);

/// <summary>
/// Action candidates evaluated by <see cref="NavigationActionFeasibilityFilter"/>.
/// Non-combat navigation recovery never emits <see cref="NavMotionPrimitive.DodgeRoll"/>.
/// </summary>
public enum NavMotionPrimitive
{
    Walk,
    MedialRecenter,
    LateralSidestep,
    BacktrackWalk,
    StampDynamicBlock,
    DodgeRoll,
}

/// <summary>
/// Context passed to <see cref="NavigationActionFeasibilityFilter"/> to verify whether a
/// motion or costmap action is legal at the current location.
/// </summary>
public readonly record struct NavFeasibilityContext(
    bool IsCombatEvasion,
    bool IsTownArea,
    bool IsNarrowCorridor,
    float LocalHalfWidth,
    bool WouldSeverCorridor = false);

/// <summary>
/// Hard structural Action Feasibility Filter:
/// - Forbids fixed-displacement <see cref="NavMotionPrimitive.DodgeRoll"/> in ALL non-combat
///   navigation and in ALL narrow corridors/bridges/doorways/caravan gangplanks.
/// - Forbids stamping dynamic obstacles where doing so would block a narrow choke or sever the sole path.
/// </summary>
public static class NavigationActionFeasibilityFilter
{
    public static bool IsAllowed(NavMotionPrimitive primitive, in NavFeasibilityContext ctx)
    {
        return primitive switch
        {
            NavMotionPrimitive.DodgeRoll => ctx.IsCombatEvasion && !ctx.IsTownArea && !ctx.IsNarrowCorridor,
            NavMotionPrimitive.StampDynamicBlock => !ctx.IsNarrowCorridor && !ctx.WouldSeverCorridor,
            _ => true,
        };
    }
}

/// <summary>
/// Graded recovery actions for non-combat navigation.
/// Deliberately contains NO DodgeRoll variant so fixed-displacement rolling is unrepresentable.
/// </summary>
public enum NavRecoveryActionKind
{
    None = 0,
    MedialRecenter,
    LateralSidestep,
    SoftReplan,
    BacktrackAlongCorridor,
    AbortUnreachable,
}

public readonly record struct NavRecoveryDecision(
    NavRecoveryActionKind Action,
    int Tier,
    int TargetX,
    int TargetY,
    int LatchedSideSign,
    bool CanStampDynamicBlock,
    string Reason);

/// <summary>
/// Narrow-corridor-aware path representation built from a raw grid A* path:
/// 1. Measures orthogonal corridor width at each path sample and shifts interior narrow cells
///    onto the local Medial Axis (midpoint between opposing walls).
/// 2. Runs a 2D Funnel Algorithm over corridor portals to align turn apexes without clipping
///    bridge railings, doorway jambs, or caravan deck edges.
/// 3. Exposes monotonic projection, corridor membership checks (for Hitbox Deflection confinement),
///    and sole-corridor connectivity checks (to prevent _dynamicBlocked from sealing chokes).
/// </summary>
public sealed class PathCorridor
{
    public const float DefaultNarrowHalfWidth = 3.5f;
    private const float MaxProbeHalfWidth = 14f;

    public IReadOnlyList<CorridorNode> Nodes { get; }
    public List<(int X, int Y)> Points { get; }
    public float TotalArcLength { get; }
    public float NarrowHalfWidthThreshold { get; }

    private PathCorridor(
        List<CorridorNode> nodes,
        List<(int X, int Y)> points,
        float totalArcLength,
        float narrowHalfWidthThreshold)
    {
        Nodes = nodes;
        Points = points;
        TotalArcLength = totalArcLength;
        NarrowHalfWidthThreshold = narrowHalfWidthThreshold;
    }

    public static PathCorridor Build(
        byte[] walkable,
        int width,
        int height,
        IReadOnlyList<(int X, int Y)> rawPath,
        float narrowHalfWidthThreshold = DefaultNarrowHalfWidth,
        int maxSegmentGrid = 20)
    {
        if (rawPath is null || rawPath.Count == 0 || walkable is null || width <= 0 || height <= 0)
        {
            return new PathCorridor([], [], 0f, narrowHalfWidthThreshold);
        }

        if (rawPath.Count == 1)
        {
            var p = rawPath[0];
            var hw = MeasureLocalHalfWidth(walkable, width, height, p.X, p.Y, null);
            var n = new CorridorNode(p.X, p.Y, hw, 0f, hw <= narrowHalfWidthThreshold);
            return new PathCorridor([n], [p], 0f, narrowHalfWidthThreshold);
        }

        // Step 1: Recenter interior samples onto the local Medial Axis (midpoint between opposing walls)
        var recentered = RecenterOnMedialAxis(walkable, width, height, rawPath, narrowHalfWidthThreshold);

        // Step 2: 2D Funnel Algorithm over corridor portals to produce clean corner-aligned waypoints
        var funneled = FunnelSmoothCorridor(walkable, width, height, recentered, narrowHalfWidthThreshold, maxSegmentGrid);
        if (funneled.Count < 2)
            funneled = recentered;

        // Step 3: Annotate every retained waypoint with local corridor half-width & cumulative arc-length
        var nodes = new List<CorridorNode>(funneled.Count);
        var pts = new List<(int X, int Y)>(funneled.Count);
        float arc = 0f;
        for (int i = 0; i < funneled.Count; i++)
        {
            var cur = funneled[i];
            if (i > 0)
            {
                var prev = funneled[i - 1];
                arc += MathF.Sqrt((cur.X - prev.X) * (float)(cur.X - prev.X) + (cur.Y - prev.Y) * (float)(cur.Y - prev.Y));
            }
            var tangent = ComputeTangent(funneled, i);
            var hw = MeasureLocalHalfWidth(walkable, width, height, cur.X, cur.Y, tangent);
            nodes.Add(new CorridorNode(cur.X, cur.Y, hw, arc, hw <= narrowHalfWidthThreshold));
            pts.Add(cur);
        }

        return new PathCorridor(nodes, pts, arc, narrowHalfWidthThreshold);
    }

    /// <summary>
    /// Wraps an already-simplified waypoint polyline as a <see cref="PathCorridor"/> by annotating each
    /// vertex with local orthogonal half-width and cumulative arc-length without re-running Funnel smoothing.
    /// </summary>
    public static PathCorridor FromWaypoints(
        byte[] walkable,
        int width,
        int height,
        IReadOnlyList<(int X, int Y)> waypoints,
        float narrowHalfWidthThreshold = DefaultNarrowHalfWidth)
    {
        if (waypoints is null || waypoints.Count == 0 || walkable is null || width <= 0 || height <= 0)
            return new PathCorridor([], [], 0f, narrowHalfWidthThreshold);

        var nodes = new List<CorridorNode>(waypoints.Count);
        var pts = new List<(int X, int Y)>(waypoints.Count);
        float arc = 0f;
        for (int i = 0; i < waypoints.Count; i++)
        {
            var cur = waypoints[i];
            if (i > 0)
            {
                var prev = waypoints[i - 1];
                arc += MathF.Sqrt((cur.X - prev.X) * (float)(cur.X - prev.X) + (cur.Y - prev.Y) * (float)(cur.Y - prev.Y));
            }
            var tangent = ComputeTangent(waypoints, i);
            var hw = MeasureLocalHalfWidth(walkable, width, height, cur.X, cur.Y, tangent);
            nodes.Add(new CorridorNode(cur.X, cur.Y, hw, arc, hw <= narrowHalfWidthThreshold));
            pts.Add(cur);
        }
        return new PathCorridor(nodes, pts, arc, narrowHalfWidthThreshold);
    }

    /// <summary>
    /// Measures orthogonal corridor half-width at (<paramref name="cx"/>, <paramref name="cy"/>) by casting
    /// opposing wall rays along the axis perpendicular to <paramref name="tangentHint"/> (or across 4 cardinal/diagonal
    /// axes and taking the tightest opposing pair when no tangent is provided).
    /// </summary>
    public static float MeasureLocalHalfWidth(
        byte[] walkable,
        int width,
        int height,
        int cx,
        int cy,
        Vector2? tangentHint = null)
    {
        if (walkable is null || width <= 0 || height <= 0 || (long)width * height > walkable.Length)
            return MaxProbeHalfWidth;

        cx = Math.Clamp(cx, 0, width - 1);
        cy = Math.Clamp(cy, 0, height - 1);
        if (walkable[cy * width + cx] == 0)
            return 0f;

        if (tangentHint is { } tan && tan.LengthSquared() > 1e-4f)
        {
            var u = Vector2.Normalize(tan);
            var perp = new Vector2(-u.Y, u.X);
            var left = RayWallDist(walkable, width, height, cx, cy, perp.X, perp.Y, MaxProbeHalfWidth);
            var right = RayWallDist(walkable, width, height, cx, cy, -perp.X, -perp.Y, MaxProbeHalfWidth);
            var orthoHalf = (left + right) * 0.5f;

            // Also verify tightest cardinal/diagonal span so diagonal stair doorways aren't overestimated
            var minAxisHalf = MeasureMinAxisHalfWidth(walkable, width, height, cx, cy);
            return MathF.Min(orthoHalf, minAxisHalf + 0.75f);
        }

        return MeasureMinAxisHalfWidth(walkable, width, height, cx, cy);
    }

    /// <summary>
    /// Single authoritative narrow-choke predicate (replaces scattered 7x7 walkability ratio loops).
    /// Returns true on bridges, catwalks, doorways, and caravan gangplanks whose half-width is
    /// &lt;= <paramref name="maxHalfWidth"/> cells (total corridor width &lt;= 2 * maxHalfWidth).
    /// </summary>
    public static bool IsNarrowChoke(
        byte[] walkable,
        int width,
        int height,
        int cx,
        int cy,
        float maxHalfWidth = DefaultNarrowHalfWidth,
        Vector2? tangentHint = null)
    {
        if (walkable is null || width <= 0 || height <= 0 || (uint)cx >= (uint)width || (uint)cy >= (uint)height)
            return false;
        var hw = MeasureLocalHalfWidth(walkable, width, height, cx, cy, tangentHint);
        return hw <= maxHalfWidth;
    }

    /// <summary>
    /// Returns true if stamping a dynamic obstacle of radius <paramref name="blockRadius"/> at
    /// (<paramref name="cx"/>, <paramref name="cy"/>) lies inside a narrow choke OR severs local
    /// walkability connectivity between the player side and the forward side.
    /// Guarantees <c>_dynamicBlocked</c> / <c>_blockedCells</c> can NEVER seal a sole bridge or doorway.
    /// </summary>
    public static bool WouldBlockSoleCorridor(
        byte[] walkable,
        int width,
        int height,
        int cx,
        int cy,
        int blockRadius,
        int playerX,
        int playerY,
        int forwardX,
        int forwardY,
        float narrowHalfWidth = DefaultNarrowHalfWidth)
    {
        if (walkable is null || width <= 0 || height <= 0 || (long)width * height > walkable.Length)
            return true;

        cx = Math.Clamp(cx, 0, width - 1);
        cy = Math.Clamp(cy, 0, height - 1);
        playerX = Math.Clamp(playerX, 0, width - 1);
        playerY = Math.Clamp(playerY, 0, height - 1);
        forwardX = Math.Clamp(forwardX, 0, width - 1);
        forwardY = Math.Clamp(forwardY, 0, height - 1);

        var dir = new Vector2(forwardX - playerX, forwardY - playerY);
        Vector2? tan = dir.LengthSquared() > 1f ? Vector2.Normalize(dir) : null;

        // Rule 1: Never stamp inside any narrow corridor/bridge/doorway choke
        if (IsNarrowChoke(walkable, width, height, cx, cy, narrowHalfWidth, tan)
            || IsNarrowChoke(walkable, width, height, playerX, playerY, narrowHalfWidth, tan))
        {
            return true;
        }

        // Rule 2: Local bounded BFS bridge test (window = blockRadius + 10 cells around stamp center)
        // If player and forward anchor are currently connected inside the local window, verify they
        // remain connected AFTER applying the candidate block stamp.
        var pad = Math.Clamp(blockRadius + 10, 12, 20);
        var minX = Math.Max(0, Math.Min(Math.Min(cx, playerX), forwardX) - pad);
        var maxX = Math.Min(width - 1, Math.Max(Math.Max(cx, playerX), forwardX) + pad);
        var minY = Math.Max(0, Math.Min(Math.Min(cy, playerY), forwardY) - pad);
        var maxY = Math.Min(height - 1, Math.Max(Math.Max(cy, playerY), forwardY) + pad);
        var lw = maxX - minX + 1;
        var lh = maxY - minY + 1;
        if (lw <= 0 || lh <= 0 || lw * lh > 6400)
            return false;

        var (sx, sy) = AStarPathfinder.NearestWalkable(walkable, width, height, playerX, playerY, minValue: 1, maxRadius: 6);
        var (fx, fy) = AStarPathfinder.NearestWalkable(walkable, width, height, forwardX, forwardY, minValue: 1, maxRadius: 6);
        if (sx < minX || sx > maxX || sy < minY || sy > maxY || fx < minX || fx > maxX || fy < minY || fy > maxY)
            return false;
        if (walkable[sy * width + sx] == 0 || walkable[fy * width + fx] == 0)
            return false;

        bool IsConnectedLocal(bool applyBlock)
        {
            var total = lw * lh;
            var visited = ArrayPool<byte>.Shared.Rent(total);
            var queue = ArrayPool<int>.Shared.Rent(total);
            try
            {
                Array.Clear(visited, 0, total);
                int qh = 0, qt = 0;
                var startIdx = (sy - minY) * lw + (sx - minX);
                var goalIdx = (fy - minY) * lw + (fx - minX);
                visited[startIdx] = 1;
                queue[qt++] = startIdx;

                ReadOnlySpan<int> dxs = [1, -1, 0, 0];
                ReadOnlySpan<int> dys = [0, 0, 1, -1];
                while (qh < qt)
                {
                    var cur = queue[qh++];
                    if (cur == goalIdx) return true;
                    var lx = cur % lw;
                    var ly = cur / lw;
                    var gx = minX + lx;
                    var gy = minY + ly;
                    for (int d = 0; d < 4; d++)
                    {
                        var nx = gx + dxs[d];
                        var ny = gy + dys[d];
                        if (nx < minX || nx > maxX || ny < minY || ny > maxY) continue;
                        if (walkable[ny * width + nx] == 0) continue;
                        if (applyBlock && Math.Abs(nx - cx) <= blockRadius && Math.Abs(ny - cy) <= blockRadius
                            && !(nx == sx && ny == sy) && !(nx == fx && ny == fy))
                            continue;
                        var ni = (ny - minY) * lw + (nx - minX);
                        if (visited[ni] != 0) continue;
                        visited[ni] = 1;
                        queue[qt++] = ni;
                    }
                }
                return false;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(visited);
                ArrayPool<int>.Shared.Return(queue);
            }
        }

        return IsConnectedLocal(applyBlock: false) && !IsConnectedLocal(applyBlock: true);
    }

    /// <summary>
    /// Monotonically projects <paramref name="pos"/> onto the corridor polyline forward from
    /// <paramref name="minSegIdx"/> within <paramref name="maxForwardArc"/> grid cells.
    /// </summary>
    public CorridorProjection Project(
        byte[]? walkable,
        int width,
        int height,
        Vector2 pos,
        int minSegIdx,
        float maxForwardArc = 75f)
    {
        if (Nodes.Count == 0)
            return new CorridorProjection(0, pos, 0f, 0f, MaxProbeHalfWidth, false);
        if (Nodes.Count == 1)
        {
            var n0 = Nodes[0];
            var p0 = new Vector2(n0.X, n0.Y);
            return new CorridorProjection(0, p0, Vector2.Distance(pos, p0), Vector2.Distance(pos, p0), n0.HalfWidth, n0.IsNarrow);
        }

        var startSeg = Math.Clamp(minSegIdx, 0, Nodes.Count - 2);
        var bestSeg = startSeg;
        var bestProj = new Vector2(Nodes[startSeg].X, Nodes[startSeg].Y);
        var bestCte = float.MaxValue;
        var bestSegFrac = 0f;
        var scannedArc = 0f;

        var hasWalk = walkable is not null && width > 0 && height > 0 && (long)width * height <= walkable.Length;
        int px = 0, py = 0;
        if (hasWalk)
        {
            var rawPx = Math.Clamp((int)MathF.Round(pos.X), 0, width - 1);
            var rawPy = Math.Clamp((int)MathF.Round(pos.Y), 0, height - 1);
            (px, py) = AStarPathfinder.NearestWalkable(walkable!, width, height, rawPx, rawPy, minValue: 1, maxRadius: 6);
        }

        for (int i = startSeg; i < Nodes.Count - 1; i++)
        {
            var a = new Vector2(Nodes[i].X, Nodes[i].Y);
            var b = new Vector2(Nodes[i + 1].X, Nodes[i + 1].Y);
            var ab = b - a;
            var segLenSq = ab.LengthSquared();
            var segLen = MathF.Sqrt(segLenSq);
            if (i > startSeg && scannedArc > maxForwardArc)
                break;

            var t = segLenSq > 1e-4f ? Math.Clamp(Vector2.Dot(pos - a, ab) / segLenSq, 0f, 1f) : 0f;
            var proj = a + ab * t;
            var cte = Vector2.Distance(pos, proj);

            var visible = true;
            if (hasWalk && i > startSeg)
            {
                var prx = Math.Clamp((int)MathF.Round(proj.X), 0, width - 1);
                var pry = Math.Clamp((int)MathF.Round(proj.Y), 0, height - 1);
                visible = AStarPathfinder.HasLineOfSight(walkable!, width, height, px, py, prx, pry);
            }

            if (visible && cte < bestCte)
            {
                bestCte = cte;
                bestSeg = i;
                bestProj = proj;
                bestSegFrac = t;
            }

            scannedArc += segLen;
        }

        var nA = Nodes[bestSeg];
        var nB = Nodes[bestSeg + 1];
        var segArc = nB.ArcLength - nA.ArcLength;
        var curArc = nA.ArcLength + segArc * bestSegFrac;
        var remArc = MathF.Max(0f, TotalArcLength - curArc);
        var localHw = MathF.Min(nA.HalfWidth, nB.HalfWidth);
        return new CorridorProjection(
            bestSeg,
            bestProj,
            remArc,
            bestCte == float.MaxValue ? Vector2.Distance(pos, bestProj) : bestCte,
            localHw,
            localHw <= NarrowHalfWidthThreshold);
    }

    /// <summary>
    /// Verifies that a candidate click point (<paramref name="gx"/>, <paramref name="gy"/>) — e.g. from
    /// screen-space Hitbox Deflection — lands on walkable terrain AND stays inside the active Path Corridor.
    /// </summary>
    public bool IsPointInsideCorridor(
        byte[] walkable,
        int width,
        int height,
        int gx,
        int gy,
        int nearSegIdx,
        float extraLateralSlack = 0.75f)
    {
        if (walkable is null || width <= 0 || height <= 0 || (uint)gx >= (uint)width || (uint)gy >= (uint)height)
            return false;
        if (walkable[gy * width + gx] == 0)
            return false;
        if (Nodes.Count < 2)
            return true;

        var pt = new Vector2(gx, gy);
        var lo = Math.Clamp(nearSegIdx - 1, 0, Nodes.Count - 2);
        var hi = Math.Clamp(nearSegIdx + 6, lo, Nodes.Count - 2);
        var bestDist = float.MaxValue;
        var bestAllowed = 0f;

        for (int i = lo; i <= hi; i++)
        {
            var a = new Vector2(Nodes[i].X, Nodes[i].Y);
            var b = new Vector2(Nodes[i + 1].X, Nodes[i + 1].Y);
            var ab = b - a;
            var lenSq = ab.LengthSquared();
            var t = lenSq > 1e-4f ? Math.Clamp(Vector2.Dot(pt - a, ab) / lenSq, 0f, 1f) : 0f;
            var proj = a + ab * t;
            var d = Vector2.Distance(pt, proj);
            if (d < bestDist)
            {
                bestDist = d;
                var segHw = Nodes[i].HalfWidth + (Nodes[i + 1].HalfWidth - Nodes[i].HalfWidth) * t;
                bestAllowed = MathF.Max(1.5f, segHw + extraLateralSlack);
            }
        }

        return bestDist <= bestAllowed;
    }

    /// <summary>
    /// Samples a safe centerline point <paramref name="backCells"/> behind the current projection
    /// along the corridor (used by Tier 4 BacktrackAlongCorridor recovery without ever dodge-rolling).
    /// </summary>
    public (int X, int Y) SampleBacktrackPoint(Vector2 playerGrid, int currentSegIdx, float backCells = 8f)
    {
        if (Nodes.Count == 0)
            return ((int)MathF.Round(playerGrid.X), (int)MathF.Round(playerGrid.Y));

        var idx = Math.Clamp(currentSegIdx, 0, Nodes.Count - 1);
        var cursor = playerGrid;
        float walked = 0f;
        for (int i = idx; i >= 0; i--)
        {
            var p = new Vector2(Nodes[i].X, Nodes[i].Y);
            var seg = p - cursor;
            var len = seg.Length();
            if (walked + len >= backCells && len > 0.01f)
            {
                var frac = (backCells - walked) / len;
                var target = cursor + seg * frac;
                return ((int)MathF.Round(target.X), (int)MathF.Round(target.Y));
            }
            walked += len;
            cursor = p;
        }

        return (Nodes[0].X, Nodes[0].Y);
    }

    private static List<(int X, int Y)> RecenterOnMedialAxis(
        byte[] walkable,
        int width,
        int height,
        IReadOnlyList<(int X, int Y)> rawPath,
        float narrowHalfWidthThreshold)
    {
        var result = new List<(int X, int Y)>(rawPath.Count) { rawPath[0] };
        var maxCenterableHalfWidth = MathF.Max(narrowHalfWidthThreshold + 2.5f, 6.5f);

        for (int i = 1; i < rawPath.Count - 1; i++)
        {
            var cur = rawPath[i];
            var prev = rawPath[i - 1];
            var next = rawPath[i + 1];
            // Never shift a sharp corner/hairpin apex (chord tangent next-prev points across the inner void!)
            var vIn = new Vector2(cur.X - prev.X, cur.Y - prev.Y);
            var vOut = new Vector2(next.X - cur.X, next.Y - cur.Y);
            var lIn = vIn.Length();
            var lOut = vOut.Length();
            if (lIn >= 2f && lOut >= 2f && Vector2.Dot(vIn, vOut) / (lIn * lOut) < 0.65f)
            {
                if (result[^1] != cur) result.Add(cur);
                continue;
            }
            var tan = new Vector2(next.X - prev.X, next.Y - prev.Y);
            if (tan.LengthSquared() < 1e-4f)
            {
                if (result[^1] != cur) result.Add(cur);
                continue;
            }
            tan = Vector2.Normalize(tan);
            var perp = new Vector2(-tan.Y, tan.X);

            var leftDist = RayWallDist(walkable, width, height, cur.X, cur.Y, perp.X, perp.Y, MaxProbeHalfWidth);
            var rightDist = RayWallDist(walkable, width, height, cur.X, cur.Y, -perp.X, -perp.Y, MaxProbeHalfWidth);
            var halfWidth = (leftDist + rightDist) * 0.5f;

            var chosen = cur;
            // Inside corridors/doorways/bridges (or hugging a wall within 2 cells), shift onto the Medial Axis midpoint
            if (halfWidth <= maxCenterableHalfWidth || MathF.Min(leftDist, rightDist) <= 2.2f)
            {
                var shift = (leftDist - rightDist) * 0.5f;
                var maxShift = MathF.Min(4.0f, MathF.Max(1.0f, halfWidth));
                shift = Math.Clamp(shift, -maxShift, maxShift);
                if (MathF.Abs(shift) >= 0.6f)
                {
                    var mx = Math.Clamp((int)MathF.Round(cur.X + perp.X * shift), 0, width - 1);
                    var my = Math.Clamp((int)MathF.Round(cur.Y + perp.Y * shift), 0, height - 1);
                    if (walkable[my * width + mx] != 0
                        && AStarPathfinder.HasLineOfSight(walkable, width, height, cur.X, cur.Y, mx, my)
                        && AStarPathfinder.HasLineOfSight(walkable, width, height, result[^1].X, result[^1].Y, mx, my))
                    {
                        chosen = (mx, my);
                    }
                }
            }

            if (result[^1] != chosen)
                result.Add(chosen);
        }

        var last = rawPath[^1];
        if (result[^1] != last)
            result.Add(last);
        return result;
    }

    /// <summary>
    /// 2D Simple Stupid Funnel Algorithm over perpendicular corridor portals centered on the Medial Axis.
    /// Emits exact corner apexes whenever left/right funnel rays cross, ensuring narrow turns hug the
    /// safe corridor centerline without corner-clipping railings or door frames.
    /// </summary>
    private static List<(int X, int Y)> FunnelSmoothCorridor(
        byte[] walkable,
        int width,
        int height,
        List<(int X, int Y)> medialPath,
        float narrowHalfWidthThreshold,
        int maxSegmentGrid)
    {
        if (medialPath.Count <= 2)
            return new List<(int X, int Y)>(medialPath);

        // Subsample dense 1-cell A* steps to ~2-cell portal spacing so funnel geometry is well-conditioned
        var sampled = new List<(int X, int Y)>(medialPath.Count / 2 + 2) { medialPath[0] };
        var lastKept = medialPath[0];
        for (int i = 1; i < medialPath.Count - 1; i++)
        {
            var pt = medialPath[i];
            var dSq = (pt.X - lastKept.X) * (pt.X - lastKept.X) + (pt.Y - lastKept.Y) * (pt.Y - lastKept.Y);
            if (dSq >= 4) // >= 2 cells
            {
                sampled.Add(pt);
                lastKept = pt;
            }
        }
        if (sampled[^1] != medialPath[^1])
            sampled.Add(medialPath[^1]);
        if (sampled.Count <= 2)
            return sampled;

        // Build left/right portal endpoints at each sampled Medial-Axis vertex.
        // Narrow corridors keep tight portal widths around the Medial Axis so the funnel stays centered!
        int count = sampled.Count;
        var portalLeft = new Vector2[count];
        var portalRight = new Vector2[count];
        var startVec = new Vector2(sampled[0].X, sampled[0].Y);
        var goalVec = new Vector2(sampled[^1].X, sampled[^1].Y);
        portalLeft[0] = startVec;
        portalRight[0] = startVec;
        portalLeft[count - 1] = goalVec;
        portalRight[count - 1] = goalVec;

        for (int i = 1; i < count - 1; i++)
        {
            var p = sampled[i];
            var center = new Vector2(p.X, p.Y);
            // Pin sharp hairpin/corner apexes tightly to their Medial Axis center so Funnel string-pulling
            // never cuts diagonally into the inner corner void/railing.
            var vIn = new Vector2(p.X - sampled[i - 1].X, p.Y - sampled[i - 1].Y);
            var vOut = new Vector2(sampled[i + 1].X - p.X, sampled[i + 1].Y - p.Y);
            var lIn = vIn.Length();
            var lOut = vOut.Length();
            if (lIn >= 2f && lOut >= 2f && Vector2.Dot(vIn, vOut) / (lIn * lOut) < 0.65f)
            {
                portalLeft[i] = center;
                portalRight[i] = center;
                continue;
            }
            var tan = ComputeTangent(sampled, i);
            var perp = new Vector2(-tan.Y, tan.X);

            var lDist = RayWallDist(walkable, width, height, p.X, p.Y, perp.X, perp.Y, MaxProbeHalfWidth);
            var rDist = RayWallDist(walkable, width, height, p.X, p.Y, -perp.X, -perp.Y, MaxProbeHalfWidth);
            var hw = (lDist + rDist) * 0.5f;

            // Portal inset: keep wide walls safe by 1.5 cells, and in narrow corridors shrink portal radius
            // tightly around the Medial Axis (<= 0.45 * hw) so funnel string-pulling never hugs railings!
            float usableL, usableR;
            if (hw <= narrowHalfWidthThreshold)
            {
                var tight = MathF.Max(0.25f, MathF.Min(lDist, rDist) * 0.35f);
                usableL = MathF.Min(tight, MathF.Max(0f, lDist - 0.5f));
                usableR = MathF.Min(tight, MathF.Max(0f, rDist - 0.5f));
            }
            else
            {
                var margin = MathF.Min(1.6f, hw * 0.35f);
                usableL = MathF.Max(0.25f, lDist - margin);
                usableR = MathF.Max(0.25f, rDist - margin);
            }

            portalLeft[i] = center + perp * usableL;
            portalRight[i] = center - perp * usableR;
        }

        // Standard Simple Stupid Funnel Algorithm (SSFA)
        var rawWaypoints = new List<(int X, int Y)> { sampled[0] };
        var apex = startVec;
        var funnelLeft = portalLeft[1];
        var funnelRight = portalRight[1];
        int apexIdx = 0, leftIdx = 1, rightIdx = 1;

        static float TriArea2(Vector2 a, Vector2 b, Vector2 c)
            => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

        for (int i = 1; i < count; i++)
        {
            var left = portalLeft[i];
            var right = portalRight[i];

            // Tighten right funnel boundary (right is negative cross side relative to forward)
            if (TriArea2(apex, funnelRight, right) >= 0f)
            {
                if (Vector2.DistanceSquared(apex, funnelRight) < 1e-4f || TriArea2(apex, funnelLeft, right) < 0f)
                {
                    funnelRight = right;
                    rightIdx = i;
                }
                else
                {
                    // Right crossed over left -> emit left apex!
                    AddSnappedWalkable(walkable, width, height, rawWaypoints, funnelLeft, sampled[leftIdx]);
                    apex = funnelLeft;
                    apexIdx = leftIdx;
                    funnelLeft = apex;
                    funnelRight = apex;
                    leftIdx = apexIdx;
                    rightIdx = apexIdx;
                    i = apexIdx;
                    continue;
                }
            }

            // Tighten left funnel boundary (left is positive cross side relative to forward)
            if (TriArea2(apex, funnelLeft, left) <= 0f)
            {
                if (Vector2.DistanceSquared(apex, funnelLeft) < 1e-4f || TriArea2(apex, funnelRight, left) > 0f)
                {
                    funnelLeft = left;
                    leftIdx = i;
                }
                else
                {
                    // Left crossed over right -> emit right apex!
                    AddSnappedWalkable(walkable, width, height, rawWaypoints, funnelRight, sampled[rightIdx]);
                    apex = funnelRight;
                    apexIdx = rightIdx;
                    funnelLeft = apex;
                    funnelRight = apex;
                    leftIdx = apexIdx;
                    rightIdx = apexIdx;
                    i = apexIdx;
                    continue;
                }
            }
        }

        if (rawWaypoints[^1] != sampled[^1])
            rawWaypoints.Add(sampled[^1]);

        // Verify LOS between consecutive funnel apexes & cap long segments to maxSegmentGrid
        var verified = new List<(int X, int Y)>(rawWaypoints.Count + 4) { rawWaypoints[0] };
        var maxSeg = Math.Max(6, maxSegmentGrid);
        for (int i = 1; i < rawWaypoints.Count; i++)
        {
            var prev = verified[^1];
            var cur = rawWaypoints[i];
            if (prev == cur) continue;

            if (!AStarPathfinder.HasLineOfSight(walkable, width, height, prev.X, prev.Y, cur.X, cur.Y))
            {
                // Re-insert medial samples between prev and cur if discrete rounding clipped a 1-cell protrusion
                InsertMedialBridge(sampled, prev, cur, verified);
            }
            else
            {
                var dx = cur.X - prev.X;
                var dy = cur.Y - prev.Y;
                var segLen = MathF.Sqrt(dx * dx + dy * dy);
                if (segLen > maxSeg)
                {
                    int parts = (int)MathF.Ceiling(segLen / maxSeg);
                    for (int p = 1; p < parts; p++)
                    {
                        var frac = p / (float)parts;
                        var ix = Math.Clamp((int)MathF.Round(prev.X + dx * frac), 0, width - 1);
                        var iy = Math.Clamp((int)MathF.Round(prev.Y + dy * frac), 0, height - 1);
                        if (walkable[iy * width + ix] == 0)
                            (ix, iy) = AStarPathfinder.NearestWalkable(walkable, width, height, ix, iy, minValue: 1, maxRadius: 4);
                        if (verified[^1] != (ix, iy))
                            verified.Add((ix, iy));
                    }
                }
                if (verified[^1] != cur)
                    verified.Add(cur);
            }
        }

        return verified;
    }

    private static void InsertMedialBridge(
        List<(int X, int Y)> sampled,
        (int X, int Y) from,
        (int X, int Y) to,
        List<(int X, int Y)> output)
    {
        int iFrom = FindNearestIndex(sampled, from);
        int iTo = FindNearestIndex(sampled, to);
        if (iFrom < iTo)
        {
            for (int k = iFrom + 1; k <= iTo; k++)
            {
                if (output[^1] != sampled[k])
                    output.Add(sampled[k]);
            }
        }
        else if (output[^1] != to)
        {
            output.Add(to);
        }
    }

    private static int FindNearestIndex(List<(int X, int Y)> pts, (int X, int Y) target)
    {
        int bestIdx = 0;
        int bestDistSq = int.MaxValue;
        for (int i = 0; i < pts.Count; i++)
        {
            var dx = pts[i].X - target.X;
            var dy = pts[i].Y - target.Y;
            var dSq = dx * dx + dy * dy;
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                bestIdx = i;
            }
        }
        return bestIdx;
    }

    private static void AddSnappedWalkable(
        byte[] walkable,
        int width,
        int height,
        List<(int X, int Y)> list,
        Vector2 cand,
        (int X, int Y) fallbackCenter)
    {
        var gx = Math.Clamp((int)MathF.Round(cand.X), 0, width - 1);
        var gy = Math.Clamp((int)MathF.Round(cand.Y), 0, height - 1);
        if (walkable[gy * width + gx] == 0)
        {
            gx = fallbackCenter.X;
            gy = fallbackCenter.Y;
        }
        if (list.Count == 0 || list[^1] != (gx, gy))
            list.Add((gx, gy));
    }

    private static Vector2 ComputeTangent(IReadOnlyList<(int X, int Y)> pts, int idx)
    {
        var prev = pts[Math.Max(0, idx - 1)];
        var next = pts[Math.Min(pts.Count - 1, idx + 1)];
        var v = new Vector2(next.X - prev.X, next.Y - prev.Y);
        return v.LengthSquared() > 1e-4f ? Vector2.Normalize(v) : Vector2.UnitX;
    }

    private static float MeasureMinAxisHalfWidth(byte[] walkable, int width, int height, int cx, int cy)
    {
        ReadOnlySpan<(float dx, float dy)> axes =
        [
            (1f, 0f),
            (0f, 1f),
            (0.70710678f, 0.70710678f),
            (0.70710678f, -0.70710678f),
        ];

        var minHalf = MaxProbeHalfWidth;
        for (int i = 0; i < axes.Length; i++)
        {
            var (dx, dy) = axes[i];
            var a = RayWallDist(walkable, width, height, cx, cy, dx, dy, MaxProbeHalfWidth);
            var b = RayWallDist(walkable, width, height, cx, cy, -dx, -dy, MaxProbeHalfWidth);
            var half = (a + b) * 0.5f;
            if (half < minHalf)
                minHalf = half;
        }
        return minHalf;
    }

    private static float RayWallDist(
        byte[] walkable,
        int width,
        int height,
        int sx,
        int sy,
        float dx,
        float dy,
        float maxDist)
    {
        float d = 0.5f;
        while (d <= maxDist)
        {
            var nx = (int)MathF.Round(sx + dx * d);
            var ny = (int)MathF.Round(sy + dy * d);
            if ((uint)nx >= (uint)width || (uint)ny >= (uint)height || walkable[ny * width + nx] == 0)
                return MathF.Max(0f, d - 0.5f);
            d += 0.5f;
        }
        return maxDist;
    }
}

/// <summary>
/// Width-regulated + curvature-regulated Pure Pursuit selector over a <see cref="PathCorridor"/>.
/// Automatically tightens lookahead inside narrow bridges, doorways, and caravan gangplanks
/// proportionally to corridor width, and stops at sharp Funnel apexes before curving around corners.
/// </summary>
public static class CorridorPurePursuit
{
    public static RegulatedLookaheadTarget SelectLookahead(
        byte[] walkable,
        int width,
        int height,
        PathCorridor corridor,
        int startIdx,
        Vector2 projectedPos,
        Vector2 playerGrid,
        float requestedStepGrid)
    {
        if (corridor.Nodes.Count == 0)
        {
            return new RegulatedLookaheadTarget(
                (int)MathF.Round(playerGrid.X),
                (int)MathF.Round(playerGrid.Y),
                0f, 0f, false, false, false);
        }

        if (corridor.Nodes.Count == 1)
        {
            var only = corridor.Nodes[0];
            return new RegulatedLookaheadTarget(only.X, only.Y, 0f, only.HalfWidth, only.IsNarrow, true, false);
        }

        var rawPx = Math.Clamp((int)MathF.Round(playerGrid.X), 0, width - 1);
        var rawPy = Math.Clamp((int)MathF.Round(playerGrid.Y), 0, height - 1);
        var (px, py) = AStarPathfinder.NearestWalkable(walkable, width, height, rawPx, rawPy, minValue: 1, maxRadius: 8);

        var start = Math.Clamp(startIdx, 0, Math.Max(0, corridor.Nodes.Count - 2));
        var goalNode = corridor.Nodes[^1];
        var distToGoal = Vector2.Distance(new Vector2(goalNode.X, goalNode.Y), playerGrid);

        // Step 1: Compute minimum corridor half-width across player & upcoming lookahead window
        var curTan = new Vector2(
            corridor.Nodes[start + 1].X - corridor.Nodes[start].X,
            corridor.Nodes[start + 1].Y - corridor.Nodes[start].Y);
        var playerHw = PathCorridor.MeasureLocalHalfWidth(
            walkable, width, height, px, py,
            curTan.LengthSquared() > 1e-4f ? curTan : null);
        var minWindowHw = MathF.Min(playerHw, corridor.Nodes[start].HalfWidth);

        var baseLookahead = Math.Clamp(requestedStepGrid, 12f, 26f);
        float scanArc = 0f;
        var scanCursor = projectedPos;
        for (int i = start + 1; i < corridor.Nodes.Count && scanArc <= baseLookahead; i++)
        {
            var n = corridor.Nodes[i];
            minWindowHw = MathF.Min(minWindowHw, n.HalfWidth);
            var nPos = new Vector2(n.X, n.Y);
            scanArc += Vector2.Distance(scanCursor, nPos);
            scanCursor = nPos;
        }

        var isNarrow = minWindowHw <= corridor.NarrowHalfWidthThreshold;

        // Width-regulated lookahead:
        // - halfWidth=1.5..2.0 (3-4 cell caravan gangplank): L ~= 5.5..6.5 cells
        // - halfWidth=3.0 (6 cell bridge):                   L ~= 9.0 cells
        // - halfWidth>=7.0 (open field):                     L = baseLookahead (18..26 cells)
        var widthRegulated = isNarrow
            ? Math.Clamp(minWindowHw * 3.0f, 5.5f, MathF.Min(baseLookahead, 12.0f))
            : Math.Clamp(minWindowHw * 3.2f, 10.0f, baseLookahead);
        var desiredLookahead = MathF.Min(baseLookahead, widthRegulated);
        var minLookahead = distToGoal <= 9f ? 2.0f : (isNarrow ? 3.5f : 6.0f);

        // Step 2: Curvature regulation — stop at the first sharp Funnel turn (> ~49 deg) inside lookahead
        var hasSharpCornerStop = false;
        var cornerStopIdx = corridor.Nodes.Count - 1;
        var accumForCorner = 0f;
        var cornerCursor = projectedPos;
        var cornerScanLimit = MathF.Max(desiredLookahead + 6f, MathF.Min(baseLookahead, 14f));
        for (int i = start + 1; i < corridor.Nodes.Count - 1 && accumForCorner <= cornerScanLimit; i++)
        {
            var pCur = new Vector2(corridor.Nodes[i].X, corridor.Nodes[i].Y);
            var segLen = Vector2.Distance(pCur, cornerCursor);
            accumForCorner += segLen;
            cornerCursor = pCur;

            if (Vector2.Distance(pCur, playerGrid) < (isNarrow ? 4.0f : 7.0f))
                continue;

            var v1 = pCur - new Vector2(corridor.Nodes[i - 1].X, corridor.Nodes[i - 1].Y);
            var v2 = new Vector2(corridor.Nodes[i + 1].X, corridor.Nodes[i + 1].Y) - pCur;
            var l1 = v1.Length();
            var l2 = v2.Length();
            if (l1 >= (isNarrow ? 4f : 8f) && l2 >= (isNarrow ? 4f : 8f))
            {
                var cos = Math.Clamp(Vector2.Dot(v1, v2) / (l1 * l2), -1f, 1f);
                if (cos < 0.65f)
                {
                    hasSharpCornerStop = true;
                    cornerStopIdx = i;
                    var cornerNode = corridor.Nodes[i];
                    if (accumForCorner <= 14f
                        && AStarPathfinder.HasLineOfSight(walkable, width, height, px, py, cornerNode.X, cornerNode.Y))
                    {
                        return new RegulatedLookaheadTarget(
                            cornerNode.X, cornerNode.Y, accumForCorner, minWindowHw, isNarrow, true, true);
                    }
                    desiredLookahead = MathF.Min(desiredLookahead, MathF.Max(minLookahead, accumForCorner));
                    break;
                }
            }
        }

        // Step 3: Sample candidate lookahead targets along the corridor polyline
        var candidates = new List<(int X, int Y, float Dist)>(16);
        var curPos = projectedPos;
        var accumArc = 0f;
        var maxSegIdx = hasSharpCornerStop ? cornerStopIdx : corridor.Nodes.Count - 1;
        var sampleSpacing = isNarrow ? 2.0f : 3.5f;

        for (int i = start + 1; i <= maxSegIdx && accumArc <= desiredLookahead + 4f; i++)
        {
            var nextPos = new Vector2(corridor.Nodes[i].X, corridor.Nodes[i].Y);
            var seg = nextPos - curPos;
            var segLen = seg.Length();
            if (segLen < 0.25f) continue;

            var subSteps = Math.Max(1, (int)MathF.Ceiling(segLen / sampleSpacing));
            for (int s = 1; s <= subSteps; s++)
            {
                var frac = s / (float)subSteps;
                var pt = curPos + seg * frac;
                var stepArc = accumArc + segLen * frac;
                if (stepArc > desiredLookahead && accumArc < desiredLookahead)
                {
                    frac = (desiredLookahead - accumArc) / segLen;
                    pt = curPos + seg * frac;
                    stepArc = desiredLookahead;
                }
                var gx = Math.Clamp((int)MathF.Round(pt.X), 0, width - 1);
                var gy = Math.Clamp((int)MathF.Round(pt.Y), 0, height - 1);
                if (walkable[gy * width + gx] == 0)
                    (gx, gy) = AStarPathfinder.NearestWalkable(walkable, width, height, gx, gy, minValue: 1, maxRadius: 3);

                var dPlayer = Vector2.Distance(new Vector2(gx, gy), playerGrid);
                if (dPlayer >= minLookahead || (i == maxSegIdx && s == subSteps))
                    candidates.Add((gx, gy, dPlayer));
                if (stepArc >= desiredLookahead)
                    break;
            }

            accumArc += segLen;
            curPos = nextPos;
            if (hasSharpCornerStop && i == cornerStopIdx)
                break;
        }

        var maxAcceptDist = isNarrow ? desiredLookahead + 1.5f : desiredLookahead + 5.0f;

        // Priority 1: Clear LOS (clearanceRadius=1) when corridor is wide enough (>= 2.5f half-width)
        if (minWindowHw >= 2.5f)
        {
            for (int i = candidates.Count - 1; i >= 0; i--)
            {
                var c = candidates[i];
                if (c.Dist > maxAcceptDist) continue;
                if (AStarPathfinder.HasClearLineOfSight(walkable, width, height, px, py, c.X, c.Y, clearanceRadius: 1))
                {
                    return new RegulatedLookaheadTarget(c.X, c.Y, desiredLookahead, minWindowHw, isNarrow, true, hasSharpCornerStop);
                }
            }
        }

        // Priority 2: Standard walkable LOS along the Medial-Axis centerline (essential inside 3-5 cell corridors)
        for (int i = candidates.Count - 1; i >= 0; i--)
        {
            var c = candidates[i];
            if (c.Dist > maxAcceptDist) continue;
            if (AStarPathfinder.HasLineOfSight(walkable, width, height, px, py, c.X, c.Y))
            {
                return new RegulatedLookaheadTarget(c.X, c.Y, desiredLookahead, minWindowHw, isNarrow, true, hasSharpCornerStop);
            }
        }

        // Priority 3: Corner apex or regulated centerline fallback (never clicks self-feet!)
        if (hasSharpCornerStop)
        {
            var cn = corridor.Nodes[cornerStopIdx];
            return new RegulatedLookaheadTarget(cn.X, cn.Y, desiredLookahead, minWindowHw, isNarrow, false, true);
        }

        for (int i = candidates.Count - 1; i >= 0; i--)
        {
            var c = candidates[i];
            if (c.Dist >= minLookahead && c.Dist <= maxAcceptDist)
                return new RegulatedLookaheadTarget(c.X, c.Y, desiredLookahead, minWindowHw, isNarrow, false, false);
        }

        var fallback = corridor.Nodes[Math.Min(start + 1, corridor.Nodes.Count - 1)];
        return new RegulatedLookaheadTarget(fallback.X, fallback.Y, desiredLookahead, minWindowHw, isNarrow, false, false);
    }
}

/// <summary>
/// Stateful Recovery Hierarchy with Arc-Length Progress Checker and Hysteresis:
/// - Tracks monotonic remaining arc-length alongside Euclidean displacement.
/// - Requires sustained progress (<c>ExitArcGain</c> or <c>ExitDisp</c>) to clear recovery state (Hysteresis).
/// - Latches lateral recovery direction (<c>LatchedSideSign</c>) instead of oscillating <c>attempt % 2</c>.
/// - Escalates cleanly: Tier 1 MedialRecenter -> Tier 2 LateralSidestep -> Tier 3 SoftReplan ->
///   Tier 4 BacktrackAlongCorridor -> Tier 5 AbortUnreachable.
/// - Never requests <c>DodgeRoll</c> (structurally filtered out by <see cref="NavRecoveryActionKind"/>
///   and <see cref="NavigationActionFeasibilityFilter"/>).
/// </summary>
public sealed class NavRecoveryController
{
    public const float EnterProgressDisp = 2.0f;
    public const float EnterArcGain = 2.5f;
    public const float ExitProgressDisp = 5.0f;
    public const float ExitArcGain = 4.5f;

    private bool _hasSample;
    private Vector2 _anchorPos;
    private float _bestRemArc = float.PositiveInfinity;
    private DateTime _lastProgressUtc = DateTime.MinValue;
    private int _tier;
    private int _latchedSideSign = 1;
    private int _consecutiveSameSideFailures;
    private readonly double _stallThresholdMs;

    public int CurrentTier => _tier;
    public int LatchedSideSign => _latchedSideSign;
    public float BestRemainingArc => _bestRemArc;

    public NavRecoveryController(double stallThresholdMs = 1800.0)
    {
        _stallThresholdMs = Math.Max(100.0, stallThresholdMs);
    }

    public void Reset()
    {
        _hasSample = false;
        _anchorPos = default;
        _bestRemArc = float.PositiveInfinity;
        _lastProgressUtc = DateTime.MinValue;
        _tier = 0;
        _consecutiveSameSideFailures = 0;
    }

    public void TouchProgressTimer(DateTime now)
    {
        _lastProgressUtc = now;
    }

    /// <summary>
    /// Updates the Arc-Length Progress Checker and evaluates whether a Recovery Hierarchy tier
    /// should fire on this tick. Returns <see cref="NavRecoveryActionKind.None"/> while healthy.
    /// </summary>
    public NavRecoveryDecision UpdateAndEvaluate(
        DateTime now,
        Vector2 playerGrid,
        float remainingArcLength,
        byte[] walkable,
        int width,
        int height,
        PathCorridor? corridor,
        int corridorSegIdx,
        Vector2 destVec,
        bool isTownArea,
        int maxTierBeforeAbort = 4)
    {
        var hasFiniteArc = float.IsFinite(remainingArcLength);

        if (!_hasSample)
        {
            _hasSample = true;
            _anchorPos = playerGrid;
            _bestRemArc = hasFiniteArc ? remainingArcLength : float.PositiveInfinity;
            _lastProgressUtc = now;
            _tier = 0;
            return new NavRecoveryDecision(NavRecoveryActionKind.None, 0, 0, 0, _latchedSideSign, false, "init");
        }

        var disp = Vector2.Distance(playerGrid, _anchorPos);
        var arcGain = hasFiniteArc && float.IsFinite(_bestRemArc)
            ? _bestRemArc - remainingArcLength
            : 0f;

        if (hasFiniteArc && !float.IsFinite(_bestRemArc))
            _bestRemArc = remainingArcLength;

        // Hysteresis: higher exit threshold once already in recovery prevents tier 0 <-> 1 thrashing
        var requiredDisp = _tier > 0 ? ExitProgressDisp : EnterProgressDisp;
        var requiredArc = _tier > 0 ? ExitArcGain : EnterArcGain;

        if ((hasFiniteArc && arcGain >= requiredArc) || (!hasFiniteArc && disp >= requiredDisp) || disp >= ExitProgressDisp + 2f)
        {
            _anchorPos = playerGrid;
            if (hasFiniteArc)
                _bestRemArc = MathF.Min(_bestRemArc, remainingArcLength);
            _lastProgressUtc = now;
            _tier = 0;
            _consecutiveSameSideFailures = 0;
            return new NavRecoveryDecision(NavRecoveryActionKind.None, 0, 0, 0, _latchedSideSign, false, "progress_ok");
        }

        if ((now - _lastProgressUtc).TotalMilliseconds < _stallThresholdMs)
        {
            return new NavRecoveryDecision(NavRecoveryActionKind.None, _tier, 0, 0, _latchedSideSign, false, "within_stall_window");
        }

        // Stall confirmed — escalate one tier in Recovery Hierarchy
        _lastProgressUtc = now;
        _tier++;

        var px = Math.Clamp((int)MathF.Round(playerGrid.X), 0, width - 1);
        var py = Math.Clamp((int)MathF.Round(playerGrid.Y), 0, height - 1);
        var forwardDir = ComputeForwardDir(playerGrid, corridor, corridorSegIdx, destVec);
        var localHw = PathCorridor.MeasureLocalHalfWidth(walkable, width, height, px, py, forwardDir);
        var isNarrow = localHw <= PathCorridor.DefaultNarrowHalfWidth;

        var probeFx = Math.Clamp((int)MathF.Round(playerGrid.X + forwardDir.X * 6f), 0, width - 1);
        var probeFy = Math.Clamp((int)MathF.Round(playerGrid.Y + forwardDir.Y * 6f), 0, height - 1);
        var wouldSever = PathCorridor.WouldBlockSoleCorridor(
            walkable, width, height, probeFx, probeFy, blockRadius: 3, px, py,
            Math.Clamp((int)MathF.Round(playerGrid.X + forwardDir.X * 14f), 0, width - 1),
            Math.Clamp((int)MathF.Round(playerGrid.Y + forwardDir.Y * 14f), 0, height - 1));

        var feasibility = new NavFeasibilityContext(
            IsCombatEvasion: false,
            IsTownArea: isTownArea,
            IsNarrowCorridor: isNarrow,
            LocalHalfWidth: localHw,
            WouldSeverCorridor: wouldSever);
        var canStampBlock = NavigationActionFeasibilityFilter.IsAllowed(NavMotionPrimitive.StampDynamicBlock, feasibility);

        if (_tier > maxTierBeforeAbort)
        {
            return new NavRecoveryDecision(
                NavRecoveryActionKind.AbortUnreachable,
                _tier,
                (int)MathF.Round(destVec.X),
                (int)MathF.Round(destVec.Y),
                _latchedSideSign,
                canStampBlock,
                "recovery_exhausted_abort");
        }

        switch (_tier)
        {
            case 1:
            {
                // Tier 1: Pull cleanly onto the corridor Medial Axis centerline + modest forward step
                var (tx, ty) = ComputeMedialRecenterTarget(walkable, width, height, playerGrid, corridor, corridorSegIdx, forwardDir);
                return new NavRecoveryDecision(
                    NavRecoveryActionKind.MedialRecenter,
                    _tier, tx, ty, _latchedSideSign, false,
                    isNarrow ? "tier1_narrow_medial_recenter" : "tier1_medial_recenter");
            }
            case 2:
            {
                // Tier 2: Hysteresis-latched lateral sidestep (holds chosen clearance side instead of alternating attempt%2)
                var (tx, ty) = ComputeHysteresisSidestep(walkable, width, height, playerGrid, forwardDir, isNarrow);
                return new NavRecoveryDecision(
                    NavRecoveryActionKind.LateralSidestep,
                    _tier, tx, ty, _latchedSideSign, false,
                    $"tier2_latched_sidestep(side={_latchedSideSign})");
            }
            case 3:
            {
                // Tier 3: Soft replan (and only stamps dynamic obstacle when Action Feasibility Filter allows it!)
                var (tx, ty) = ComputeMedialRecenterTarget(walkable, width, height, playerGrid, corridor, corridorSegIdx, forwardDir);
                return new NavRecoveryDecision(
                    NavRecoveryActionKind.SoftReplan,
                    _tier, tx, ty, _latchedSideSign, canStampBlock,
                    canStampBlock ? "tier3_replan_with_block" : "tier3_replan_choke_protected");
            }
            default:
            {
                // Tier 4: Walk back along corridor centerline to unpin from railings/door jambs — NEVER DodgeRoll!
                var backPt = corridor is { Nodes.Count: > 0 }
                    ? corridor.SampleBacktrackPoint(playerGrid, corridorSegIdx, isNarrow ? 7f : 10f)
                    : ComputeOppositeWalkPoint(walkable, width, height, playerGrid, forwardDir, isNarrow ? 7f : 10f);
                return new NavRecoveryDecision(
                    NavRecoveryActionKind.BacktrackAlongCorridor,
                    _tier, backPt.X, backPt.Y, _latchedSideSign, canStampBlock,
                    isNarrow ? "tier4_narrow_corridor_backtrack" : "tier4_corridor_backtrack");
            }
        }
    }

    private (int X, int Y) ComputeMedialRecenterTarget(
        byte[] walkable,
        int width,
        int height,
        Vector2 playerGrid,
        PathCorridor? corridor,
        int segIdx,
        Vector2 forwardDir)
    {
        if (corridor is { Nodes.Count: >= 2 })
        {
            var proj = corridor.Project(walkable, width, height, playerGrid, segIdx, maxForwardArc: 24f);
            var step = proj.IsNarrow ? 5.5f : 9.0f;
            var target = proj.ClosestPoint + forwardDir * step;
            var gx = Math.Clamp((int)MathF.Round(target.X), 0, width - 1);
            var gy = Math.Clamp((int)MathF.Round(target.Y), 0, height - 1);
            if (walkable[gy * width + gx] == 0)
                (gx, gy) = AStarPathfinder.NearestWalkable(walkable, width, height, gx, gy, minValue: 1, maxRadius: 4);
            return (gx, gy);
        }

        var perp = new Vector2(-forwardDir.Y, forwardDir.X);
        var px = Math.Clamp((int)MathF.Round(playerGrid.X), 0, width - 1);
        var py = Math.Clamp((int)MathF.Round(playerGrid.Y), 0, height - 1);
        var candA = ClampWalkable(walkable, width, height, playerGrid + (forwardDir * 5f + perp * 3f));
        var candB = ClampWalkable(walkable, width, height, playerGrid + (forwardDir * 5f - perp * 3f));
        var hwA = PathCorridor.MeasureLocalHalfWidth(walkable, width, height, candA.X, candA.Y, forwardDir);
        var hwB = PathCorridor.MeasureLocalHalfWidth(walkable, width, height, candB.X, candB.Y, forwardDir);
        if (hwA == 0f && hwB == 0f)
            return AStarPathfinder.NearestWalkable(walkable, width, height, px, py, minValue: 2, maxRadius: 10);
        return hwA >= hwB ? candA : candB;
    }

    private (int X, int Y) ComputeHysteresisSidestep(
        byte[] walkable,
        int width,
        int height,
        Vector2 playerGrid,
        Vector2 forwardDir,
        bool isNarrow)
    {
        var perpPos = new Vector2(-forwardDir.Y, forwardDir.X);
        var perpNeg = -perpPos;
        var fwdBias = isNarrow ? 0.55f : 0.0f;

        var dirPos = Vector2.Normalize(perpPos + forwardDir * fwdBias);
        var dirNeg = Vector2.Normalize(perpNeg + forwardDir * fwdBias);
        ReadOnlySpan<float> stepDists = isNarrow ? [5.0f, 3.5f] : [15.0f, 11.0f, 7.0f];

        var px = Math.Clamp((int)MathF.Round(playerGrid.X), 0, width - 1);
        var py = Math.Clamp((int)MathF.Round(playerGrid.Y), 0, height - 1);
        var (spx, spy) = AStarPathfinder.NearestWalkable(walkable, width, height, px, py, minValue: 1, maxRadius: 6);

        bool TryPickAlong(Vector2 dir, ReadOnlySpan<float> dists, out (int X, int Y) picked)
        {
            for (int i = 0; i < dists.Length; i++)
            {
                var cand = ClampWalkable(walkable, width, height, playerGrid + dir * dists[i]);
                if (walkable[cand.Y * width + cand.X] != 0
                    && AStarPathfinder.HasLineOfSight(walkable, width, height, spx, spy, cand.X, cand.Y))
                {
                    picked = cand;
                    return true;
                }
            }
            picked = (spx, spy);
            return false;
        }

        var okPos = TryPickAlong(dirPos, stepDists, out var candPos);
        var okNeg = TryPickAlong(dirNeg, stepDists, out var candNeg);

        var scorePos = okPos ? PathCorridor.MeasureLocalHalfWidth(walkable, width, height, candPos.X, candPos.Y, forwardDir) + 1f : -1f;
        var scoreNeg = okNeg ? PathCorridor.MeasureLocalHalfWidth(walkable, width, height, candNeg.X, candNeg.Y, forwardDir) + 1f : -1f;

        // Hysteresis bonus (+1.5f) keeps the latched side unless it is blocked or failed twice consecutively
        if (_consecutiveSameSideFailures < 2)
        {
            if (_latchedSideSign > 0 && okPos) scorePos += 1.5f;
            else if (_latchedSideSign < 0 && okNeg) scoreNeg += 1.5f;
        }

        if (scorePos >= scoreNeg && okPos)
        {
            if (_latchedSideSign > 0) _consecutiveSameSideFailures++;
            else { _latchedSideSign = 1; _consecutiveSameSideFailures = 1; }
            return candPos;
        }
        if (okNeg)
        {
            if (_latchedSideSign < 0) _consecutiveSameSideFailures++;
            else { _latchedSideSign = -1; _consecutiveSameSideFailures = 1; }
            return candNeg;
        }

        // Neither lateral ray is open (tight tube): step gently backward along open corridor
        return ComputeOppositeWalkPoint(walkable, width, height, playerGrid, forwardDir, isNarrow ? 6f : 10f);
    }

    private static (int X, int Y) ComputeOppositeWalkPoint(
        byte[] walkable,
        int width,
        int height,
        Vector2 playerGrid,
        Vector2 forwardDir,
        float step)
    {
        var back = ClampWalkable(walkable, width, height, playerGrid - forwardDir * step);
        if (walkable[back.Y * width + back.X] != 0)
            return back;
        return AStarPathfinder.NearestWalkable(walkable, width, height, back.X, back.Y, minValue: 1, maxRadius: 8);
    }

    private static Vector2 ComputeForwardDir(
        Vector2 playerGrid,
        PathCorridor? corridor,
        int segIdx,
        Vector2 destVec)
    {
        if (corridor is { Nodes.Count: >= 2 })
        {
            var i0 = Math.Clamp(segIdx, 0, corridor.Nodes.Count - 2);
            var i1 = Math.Min(corridor.Nodes.Count - 1, i0 + 1);
            var v = new Vector2(corridor.Nodes[i1].X - corridor.Nodes[i0].X, corridor.Nodes[i1].Y - corridor.Nodes[i0].Y);
            if (v.LengthSquared() > 1e-4f)
                return Vector2.Normalize(v);
        }
        var d = destVec - playerGrid;
        return d.LengthSquared() > 1e-4f ? Vector2.Normalize(d) : Vector2.UnitX;
    }

    private static (int X, int Y) ClampWalkable(byte[] walkable, int width, int height, Vector2 pt)
    {
        var gx = Math.Clamp((int)MathF.Round(pt.X), 0, width - 1);
        var gy = Math.Clamp((int)MathF.Round(pt.Y), 0, height - 1);
        if (walkable[gy * width + gx] == 0)
            (gx, gy) = AStarPathfinder.NearestWalkable(walkable, width, height, gx, gy, minValue: 1, maxRadius: 4);
        return (gx, gy);
    }
}
