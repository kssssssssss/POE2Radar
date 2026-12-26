using POE2Radar.Core.Game;

namespace POE2Radar.Core.PassiveTree;

public readonly record struct PassiveViewportCalibration(
    bool HasOverride,
    double ScaleX,
    double ScaleY,
    double OffsetX,
    double OffsetY)
{
    public static readonly PassiveViewportCalibration None = new(false, 0.0, 0.0, 0.0, 0.0);
}

public readonly record struct PassiveNodeProjection(
    int ClientX,
    int ClientY,
    double VirtualX,
    double VirtualY,
    bool OnScreen,
    bool InSafeZone);

public readonly record struct PassivePanDrag(
    bool NeedsPan,
    int StartClientX,
    int StartClientY,
    int EndClientX,
    int EndClientY);

public sealed record PassiveFrontierPlan(
    TreeNode NextNode,
    TreeNode? TargetNode,
    int HopsRemaining,
    bool IsAttributeChoice);

/// <summary>
/// Pure 2D camera viewport projection, Fiducial 2-point affine registration, Pan-to-Center
/// drag planning, and BFS Frontier node selection over PoE2's official <see cref="PassiveTreeData"/>.
///
/// <para>Eliminates hardcoded screen coordinates on PoE2's draggable, zoomable Immediate-Mode Canvas
/// (<c>UiRoot[25].2</c>): every node's screen coordinate is derived from its fixed World-Space
/// <c>(X, Y)</c> plus live <c>(CanvasPosX, CanvasPosY, CanvasScale)</c>.</para>
/// </summary>
public static class PassiveTreeViewportController
{
    private const double SafeMinXFrac = 0.16;
    private const double SafeMaxXFrac = 0.80; // clear of right-hand top_points_layout (x=2475..2845)
    private const double SafeMinYFrac = 0.16; // clear of top title bar (y=0..83)
    private const double SafeMaxYFrac = 0.76; // clear of bottom Apply/Cancel bar (y=1264..1450)

    /// <summary>
    /// Projects a passive tree node's fixed World-Space coordinate into client-area screen pixels
    /// using live <c>UiRoot[25].2</c> pan/zoom state (or an explicit 2-point Fiducial calibration).
    /// </summary>
    public static PassiveNodeProjection ProjectNodeToClient(
        TreeNode node,
        TreeConstants constants,
        Poe2Live.PassiveTreeViewportInfo viewport,
        int clientWidth,
        int clientHeight,
        float uiCanvasHeight = 1600f,
        PassiveViewportCalibration? calibration = null)
    {
        var w = Math.Max(1, clientWidth);
        var h = Math.Max(1, clientHeight);
        var ch = uiCanvasHeight > 100f ? uiCanvasHeight : 1600f;
        var uiToClient = h / (double)ch;

        double vx, vy;
        int cx, cy;
        if (calibration is { HasOverride: true } cal)
        {
            vx = node.X * cal.ScaleX + cal.OffsetX;
            vy = node.Y * cal.ScaleY + cal.OffsetY;
            cx = (int)Math.Round(vx * uiToClient);
            cy = (int)Math.Round(vy * uiToClient);
        }
        else
        {
            // Live-validated (<1px error on PoE2 UiRoot[25].2):
            // world origin (0,0) aligns with the canvas Pivot (+0x108/+0x10C == CanvasWidth/2, CanvasHeight/2),
            // NOT -constants.MinX (which includes distant Ascendancy islands and shifts X by +436px!).
            var originX = viewport.PivotX > 1000f
                ? (double)viewport.PivotX
                : (viewport.CanvasWidth > 1000f ? viewport.CanvasWidth * 0.5 : -constants.MinX);
            var originY = viewport.PivotY > 1000f
                ? (double)viewport.PivotY
                : (viewport.CanvasHeight > 1000f ? viewport.CanvasHeight * 0.5 : -constants.MinY);

            var localX = viewport.CanvasPosX + originX + node.X;
            var localY = viewport.CanvasPosY + originY + node.Y;
            vx = localX * viewport.CanvasScale;
            vy = localY * viewport.CanvasScale;

            var expectedEff = uiToClient * viewport.CanvasScale;
            var effScale = viewport.EffectiveScale > 0.005f
                && Math.Abs(viewport.EffectiveScale - expectedEff) <= Math.Max(0.015, expectedEff * 0.15)
                ? (double)viewport.EffectiveScale
                : expectedEff;
            cx = (int)Math.Round(localX * effScale);
            cy = (int)Math.Round(localY * effScale);
        }

        var onScreen = cx >= 8 && cx <= w - 8 && cy >= 8 && cy <= h - 8;
        var inSafe = cx >= w * SafeMinXFrac && cx <= w * SafeMaxXFrac
                  && cy >= h * SafeMinYFrac && cy <= h * SafeMaxYFrac;

        return new PassiveNodeProjection(cx, cy, vx, vy, onScreen, inSafe);
    }

    /// <summary>
    /// Computes a bounded mouse-drag gesture inside the safe canvas center to pan an off-center
    /// passive node smoothly into the clickable center zone without colliding with UI chrome.
    /// </summary>
    public static PassivePanDrag ComputePanDragStep(PassiveNodeProjection proj, int clientWidth, int clientHeight)
    {
        if (proj.InSafeZone)
            return new PassivePanDrag(false, 0, 0, 0, 0);

        var centerX = clientWidth * 0.50;
        var centerY = clientHeight * 0.48;
        // Dragging canvas right (+dx) moves content right; to pull a node at proj.ClientX -> centerX,
        // drag vector is (centerX - proj.ClientX, centerY - proj.ClientY), clamped per drag stroke.
        var rawDx = centerX - proj.ClientX;
        var rawDy = centerY - proj.ClientY;
        var maxStepX = clientWidth * 0.28;
        var maxStepY = clientHeight * 0.28;
        var scale = 1.0;
        if (Math.Abs(rawDx) > maxStepX) scale = Math.Min(scale, maxStepX / Math.Abs(rawDx));
        if (Math.Abs(rawDy) > maxStepY) scale = Math.Min(scale, maxStepY / Math.Abs(rawDy));

        var dx = rawDx * scale;
        var dy = rawDy * scale;

        var startX = (int)Math.Clamp(Math.Round(centerX - dx * 0.45), clientWidth * 0.22, clientWidth * 0.74);
        var startY = (int)Math.Clamp(Math.Round(centerY - dy * 0.45), clientHeight * 0.22, clientHeight * 0.70);
        var endX = (int)Math.Clamp(Math.Round(startX + dx), clientWidth * 0.18, clientWidth * 0.78);
        var endY = (int)Math.Clamp(Math.Round(startY + dy), clientHeight * 0.18, clientHeight * 0.74);

        return new PassivePanDrag(true, startX, startY, endX, endY);
    }

    /// <summary>
    /// Two-point Fiducial Marker affine registration: solves <c>(scale, offsetX, offsetY)</c>
    /// analytically from two matched <c>(world, virtualCanvas)</c> anchor pairs so projection works
    /// even if a future patch moves the canvas zoom offset.
    /// </summary>
    public static PassiveViewportCalibration SolveTwoPointFiducial(
        double worldAx, double worldAy, double virtualAx, double virtualAy,
        double worldBx, double worldBy, double virtualBx, double virtualBy)
    {
        var dwx = worldBx - worldAx;
        var dwy = worldBy - worldAy;
        var dvx = virtualBx - virtualAx;
        var dvy = virtualBy - virtualAy;
        var worldDist = Math.Sqrt(dwx * dwx + dwy * dwy);
        var virtDist = Math.Sqrt(dvx * dvx + dvy * dvy);
        if (worldDist < 1e-3 || virtDist < 1e-3)
            return PassiveViewportCalibration.None;

        var uniformScale = virtDist / worldDist;
        var sx = Math.Abs(dwx) >= 50.0 ? dvx / dwx : uniformScale;
        var sy = Math.Abs(dwy) >= 50.0 ? dvy / dwy : uniformScale;
        if (!double.IsFinite(sx) || sx <= 0.01 || sx > 5.0) sx = uniformScale;
        if (!double.IsFinite(sy) || sy <= 0.01 || sy > 5.0) sy = uniformScale;

        var ox = virtualAx - worldAx * sx;
        var oy = virtualAy - worldAy * sy;
        return new PassiveViewportCalibration(true, sx, sy, ox, oy);
    }

    /// <summary>
    /// Computes the client-pixel offset for PoE2's radial 3-way Attribute Choice popup
    /// (Strength = bottom-left, Dexterity = bottom-right, Intelligence = top) relative to the node center.
    /// </summary>
    public static (int OffsetX, int OffsetY) ComputeAttributeChoiceOffset(
        string? attributeChoice,
        float canvasScale,
        int clientHeight,
        float uiCanvasHeight = 1600f)
    {
        var ch = uiCanvasHeight > 100f ? uiCanvasHeight : 1600f;
        var uiToClient = Math.Max(1, clientHeight) / (double)ch;
        var effScale = canvasScale is >= 0.05f and <= 2.0f ? canvasScale : 0.16f;
        var radiusPx = Math.Clamp(220.0 * effScale * uiToClient, 18.0, 56.0);

        return (attributeChoice ?? "").Trim().ToLowerInvariant() switch
        {
            "strength" or "str" or "力量" => (-(int)Math.Round(radiusPx * 0.86), (int)Math.Round(radiusPx * 0.50)),
            "dexterity" or "dex" or "敏捷" => ((int)Math.Round(radiusPx * 0.86), (int)Math.Round(radiusPx * 0.50)),
            _ => (0, -(int)Math.Round(radiusPx)), // Intelligence / default top
        };
    }

    /// <summary>
    /// Graph-native BFS Frontier planner: starting from the character's currently allocated connected
    /// component (seeded at <paramref name="className"/>'s <c>ClassStart</c>), finds the shortest path
    /// to the first unallocated target in <paramref name="desiredTargets"/> and returns the immediate
    /// adjacent frontier node to allocate next.
    /// </summary>
    public static PassiveFrontierPlan? PlanNextFrontierNode(
        PassiveTreeData tree,
        string className,
        IReadOnlyCollection<string> allocatedNodeIds,
        IReadOnlyList<string> desiredTargets)
    {
        if (tree is null || tree.Nodes.Count == 0)
            return null;

        var allocated = new HashSet<string>(allocatedNodeIds ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);

        // Ensure the character's class start node is seeded in the allocated frontier root
        var cls = tree.Classes.FirstOrDefault(c =>
            c.Name.Equals(className, StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(c.NameZh) && c.NameZh.Equals(className, StringComparison.OrdinalIgnoreCase)));
        if (cls?.StartNodeId is { } startId && tree.Nodes.ContainsKey(startId))
            allocated.Add(startId);

        if (allocated.Count == 0)
            return null;

        // Resolve target nodes in priority order
        TreeNode? chosenTarget = null;
        if (desiredTargets is { Count: > 0 })
        {
            for (int i = 0; i < desiredTargets.Count; i++)
            {
                var t = ResolveNode(tree, desiredTargets[i], allocated);
                if (t is not null && !allocated.Contains(t.Id))
                {
                    chosenTarget = t;
                    break;
                }
            }
        }

        // BFS from the entire allocated set to find the shortest valid connected path to chosenTarget
        var parent = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var dist = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>();

        foreach (var id in allocated)
        {
            if (!tree.Nodes.ContainsKey(id)) continue;
            dist[id] = 0;
            queue.Enqueue(id);
        }

        TreeNode? fallbackFrontier = null;
        while (queue.Count > 0)
        {
            var curId = queue.Dequeue();
            var curNode = tree.Nodes[curId];
            var curD = dist[curId];

            if (chosenTarget is not null && string.Equals(curId, chosenTarget.Id, StringComparison.OrdinalIgnoreCase))
                break;

            for (int i = 0; i < curNode.NeighborIds.Count; i++)
            {
                var nid = curNode.NeighborIds[i];
                if (dist.ContainsKey(nid)) continue;
                if (!tree.Nodes.TryGetValue(nid, out var nextNode)) continue;
                // Skip ascendancy jump bridges when searching main passive tree targets
                if (nextNode.IsAscendancyNode && (chosenTarget is null || !chosenTarget.IsAscendancyNode))
                    continue;
                if (nextNode.IsClassStart || nextNode.Kind == TreeNodeKind.Root)
                    continue;

                dist[nid] = curD + 1;
                parent[nid] = curId;
                if (curD == 0 && fallbackFrontier is null)
                    fallbackFrontier = nextNode;
                queue.Enqueue(nid);
            }
        }

        if (chosenTarget is not null && dist.TryGetValue(chosenTarget.Id, out var totalHops) && totalHops >= 1)
        {
            // Backtrack from chosenTarget to the hop at distance 1 (immediate allocatable frontier!)
            var stepId = chosenTarget.Id;
            while (dist.TryGetValue(stepId, out var d) && d > 1 && parent.TryGetValue(stepId, out var prev))
                stepId = prev;

            if (tree.Nodes.TryGetValue(stepId, out var hopNode))
                return new PassiveFrontierPlan(hopNode, chosenTarget, totalHops, hopNode.IsGenericAttribute || hopNode.Kind == TreeNodeKind.AttributeChoice);
        }

        return fallbackFrontier is not null
            ? new PassiveFrontierPlan(fallbackFrontier, chosenTarget, 1, fallbackFrontier.IsGenericAttribute || fallbackFrontier.Kind == TreeNodeKind.AttributeChoice)
            : null;
    }

    /// <summary>
    /// Pre-click closed-loop hover verifier: confirms the hovered passive tooltip title matches
    /// the expected node before sending a mouse click.
    /// </summary>
    public static bool DoesTooltipMatchNode(string? tooltipTitle, TreeNode node)
    {
        if (string.IsNullOrWhiteSpace(tooltipTitle))
            return false;

        var tip = tooltipTitle.Trim();
        if (!string.IsNullOrWhiteSpace(node.Name)
            && tip.Contains(node.Name, StringComparison.OrdinalIgnoreCase))
            return true;

        if (!string.IsNullOrWhiteSpace(node.NameZh)
            && tip.Contains(node.NameZh, StringComparison.OrdinalIgnoreCase))
            return true;

        if (node.Name.Contains("Spell Damage", StringComparison.OrdinalIgnoreCase)
            && (tip.Contains("法術", StringComparison.Ordinal) || tip.Contains("法术", StringComparison.Ordinal)))
            return true;

        if (node.Name.Contains("Energy Shield", StringComparison.OrdinalIgnoreCase)
            && (tip.Contains("能量護盾", StringComparison.Ordinal) || tip.Contains("能量护盾", StringComparison.Ordinal)))
            return true;

        if (node.IsGenericAttribute || node.Kind == TreeNodeKind.AttributeChoice)
        {
            return tip.Contains("Attribute", StringComparison.OrdinalIgnoreCase)
                || tip.Contains("屬性", StringComparison.Ordinal)
                || tip.Contains("属性", StringComparison.Ordinal)
                || tip.Contains("力量", StringComparison.Ordinal)
                || tip.Contains("敏捷", StringComparison.Ordinal)
                || tip.Contains("智慧", StringComparison.Ordinal)
                || tip.Contains("智力", StringComparison.Ordinal);
        }

        return false;
    }

    private static TreeNode? ResolveNode(PassiveTreeData tree, string idOrName, HashSet<string> allocated)
    {
        if (string.IsNullOrWhiteSpace(idOrName)) return null;
        var key = idOrName.Trim();
        if (tree.Nodes.TryGetValue(key, out var exactId))
            return exactId;

        // Disambiguate identically named nodes (e.g. multiple "Energy Shield" or "Attribute" small nodes)
        // by picking the unallocated candidate closest in World-Space to the current allocated frontier!
        double refX = 0, refY = 0;
        int refCount = 0;
        foreach (var aid in allocated)
        {
            if (tree.Nodes.TryGetValue(aid, out var an))
            {
                refX += an.X;
                refY += an.Y;
                refCount++;
            }
        }
        if (refCount > 0) { refX /= refCount; refY /= refCount; }

        TreeNode? best = null;
        double bestDistSq = double.MaxValue;
        foreach (var n in tree.Nodes.Values)
        {
            if (n.IsAscendancyNode || allocated.Contains(n.Id)) continue;
            var match = n.Name.Equals(key, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(n.NameZh) && n.NameZh.Equals(key, StringComparison.OrdinalIgnoreCase))
                || n.Name.Contains(key, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(n.NameZh) && n.NameZh.Contains(key, StringComparison.OrdinalIgnoreCase));
            if (!match) continue;

            var dx = n.X - refX;
            var dy = n.Y - refY;
            var dSq = dx * dx + dy * dy;
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                best = n;
            }
        }
        return best;
    }
}
