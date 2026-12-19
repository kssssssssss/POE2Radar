namespace POE2Radar.Core.BuildEngine;

public static class PassiveTreeEngine
{
    public static int EstimateRespecGoldCost(BuildProfile profile, int characterLevel, int nodesToRemove)
    {
        ArgumentNullException.ThrowIfNull(profile);

        if (nodesToRemove <= 0)
            return 0;

        int safeLevel = Math.Max(1, characterLevel);
        int perPoint = Math.Max(0, profile.Scaling.RespecGoldBasePerPoint + safeLevel * profile.Scaling.RespecGoldPerLevel);
        return perPoint * nodesToRemove;
    }

    public static List<BilingualText> ValidateAllocation(BuildProfile profile, CharacterState character)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(character);

        var issues = new List<BilingualText>();
        var tree = profile.PassiveTree;
        var (nodeMap, adjacency) = BuildGraph(tree);

        if (!tree.TreeVerified)
        {
            issues.Add(new BilingualText(
                $"Passive tree for '{profile.Name}' is not fully verified; connectivity checks may be incomplete.",
                $"「{GetProfileZhName(profile)}」的天赋树尚未完全核验，连通性校验可能不完整。"));
        }

        var normalAllocated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ascAllocated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawId in character.AllocatedPassiveIds)
        {
            if (string.IsNullOrWhiteSpace(rawId))
                continue;

            if (!nodeMap.TryGetValue(rawId, out var node))
            {
                issues.Add(new BilingualText(
                    $"Unknown normal passive node '{rawId}'.",
                    $"未知的普通天赋节点「{rawId}」。"));
                continue;
            }

            if (node.IsAscendancy)
            {
                var (en, zh) = GetNodeNames(node);
                issues.Add(new BilingualText(
                    $"Ascendancy node '{en}' is listed in normal passives.",
                    $"升华节点「{zh}」被错误放入了普通天赋列表中。"));
                continue;
            }

            normalAllocated.Add(node.Id);
        }

        foreach (var rawId in character.AllocatedAscendancyIds)
        {
            if (string.IsNullOrWhiteSpace(rawId))
                continue;

            if (!nodeMap.TryGetValue(rawId, out var node))
            {
                issues.Add(new BilingualText(
                    $"Unknown ascendancy passive node '{rawId}'.",
                    $"未知的升华天赋节点「{rawId}」。"));
                continue;
            }

            if (!node.IsAscendancy)
            {
                var (en, zh) = GetNodeNames(node);
                issues.Add(new BilingualText(
                    $"Normal passive node '{en}' is listed in ascendancy passives.",
                    $"普通天赋节点「{zh}」被错误放入了升华天赋列表中。"));
                continue;
            }

            ascAllocated.Add(node.Id);
        }

        var allAllocated = new HashSet<string>(normalAllocated, StringComparer.OrdinalIgnoreCase);
        allAllocated.UnionWith(ascAllocated);

        CheckExclusiveGroups(normalAllocated, nodeMap, issues);
        CheckExclusiveGroups(ascAllocated, nodeMap, issues);
        CheckPrerequisites(allAllocated, nodeMap, issues);

        var normalOrphans = FindDisconnectedNodes(normalAllocated, tree.ClassStartNodeId, nodeMap, adjacency);
        foreach (var orphanId in normalOrphans)
        {
            var (en, zh) = GetNodeNames(nodeMap[orphanId]);
            issues.Add(new BilingualText(
                $"Normal passive node '{en}' is disconnected from the class start node.",
                $"普通天赋节点「{zh}」与职业起点不连通。"));
        }

        var ascOrphans = FindDisconnectedNodes(ascAllocated, tree.AscendancyStartNodeId, nodeMap, adjacency);
        foreach (var orphanId in ascOrphans)
        {
            var (en, zh) = GetNodeNames(nodeMap[orphanId]);
            issues.Add(new BilingualText(
                $"Ascendancy node '{en}' is disconnected from the ascendancy start node.",
                $"升华节点「{zh}」与升华起点不连通。"));
        }

        return issues;
    }

    public static PassivePathPlan FindShortestPathToTarget(
        BuildProfile profile,
        CharacterState character,
        string targetNodeId)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(character);

        var tree = profile.PassiveTree;
        var (nodeMap, adjacency) = BuildGraph(tree);

        if (string.IsNullOrWhiteSpace(targetNodeId) || !nodeMap.TryGetValue(targetNodeId, out var targetNode))
        {
            return new PassivePathPlan
            {
                TargetNodeId = targetNodeId ?? string.Empty,
                Verified = false,
                Reachable = false,
                Notes = $"Target passive node '{targetNodeId}' was not found in the profile tree (pending verification).",
                NotesZh = $"天赋树中未找到目标节点「{targetNodeId}」（待核验）。"
            };
        }

        var (targetEn, targetZh) = GetNodeNames(targetNode);

        if (!tree.TreeVerified)
        {
            return new PassivePathPlan
            {
                TargetNodeId = targetNode.Id,
                TargetName = targetEn,
                TargetNameZh = targetZh,
                IsAscendancy = targetNode.IsAscendancy,
                Verified = false,
                Reachable = false,
                Notes = $"Passive tree for '{profile.Name}' is pending verification; path to '{targetEn}' cannot be confirmed.",
                NotesZh = $"「{GetProfileZhName(profile)}」的天赋树尚待核验，无法确认通往「{targetZh}」的路径。"
            };
        }

        bool isAsc = targetNode.IsAscendancy;
        string startId = isAsc ? tree.AscendancyStartNodeId : tree.ClassStartNodeId;
        var allocatedSource = isAsc ? character.AllocatedAscendancyIds : character.AllocatedPassiveIds;

        var allocatedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawId in allocatedSource)
        {
            if (nodeMap.TryGetValue(rawId, out var node) && node.IsAscendancy == isAsc)
                allocatedSet.Add(node.Id);
        }

        var allAllocated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawId in character.AllocatedPassiveIds.Concat(character.AllocatedAscendancyIds))
        {
            if (nodeMap.TryGetValue(rawId, out var node))
                allAllocated.Add(node.Id);
        }

        if (allocatedSet.Contains(targetNode.Id)
            || (!string.IsNullOrWhiteSpace(startId) && string.Equals(targetNode.Id, startId, StringComparison.OrdinalIgnoreCase)))
        {
            return new PassivePathPlan
            {
                TargetNodeId = targetNode.Id,
                TargetName = targetEn,
                TargetNameZh = targetZh,
                IsAscendancy = isAsc,
                Verified = true,
                Reachable = true,
                NodesToAllocate = [],
                PointCost = 0,
                Notes = $"'{targetEn}' is already allocated.",
                NotesZh = $"「{targetZh}」已点亮。"
            };
        }

        var usedExclusiveGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var allocatedId in allocatedSet)
        {
            var group = nodeMap[allocatedId].ExclusiveGroup;
            if (!string.IsNullOrWhiteSpace(group))
                usedExclusiveGroups.Add(group);
        }

        if (!string.IsNullOrWhiteSpace(targetNode.ExclusiveGroup)
            && usedExclusiveGroups.Contains(targetNode.ExclusiveGroup))
        {
            return new PassivePathPlan
            {
                TargetNodeId = targetNode.Id,
                TargetName = targetEn,
                TargetNameZh = targetZh,
                IsAscendancy = isAsc,
                Verified = true,
                Reachable = false,
                NodesToAllocate = [],
                PointCost = 0,
                Notes = $"'{targetEn}' conflicts with an already allocated node in exclusive group '{targetNode.ExclusiveGroup}'.",
                NotesZh = $"「{targetZh}」与已点亮的互斥分支「{targetNode.ExclusiveGroup}」冲突，无法同时分配。"
            };
        }

        var seedIds = new HashSet<string>(allocatedSet, StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(startId) && nodeMap.TryGetValue(startId, out var startNode) && startNode.IsAscendancy == isAsc)
            seedIds.Add(startNode.Id);

        if (seedIds.Count == 0)
        {
            return new PassivePathPlan
            {
                TargetNodeId = targetNode.Id,
                TargetName = targetEn,
                TargetNameZh = targetZh,
                IsAscendancy = isAsc,
                Verified = true,
                Reachable = false,
                NodesToAllocate = [],
                PointCost = 0,
                Notes = $"No valid starting node exists to reach '{targetEn}'.",
                NotesZh = $"缺少有效起点，无法规划通往「{targetZh}」的路径。"
            };
        }

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parent = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>();

        foreach (var seed in seedIds)
        {
            if (visited.Add(seed))
            {
                parent[seed] = null;
                queue.Enqueue(seed);
            }
        }

        bool found = false;
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!adjacency.TryGetValue(current, out var neighbors))
                continue;

            foreach (var nextId in neighbors)
            {
                if (visited.Contains(nextId) || !nodeMap.TryGetValue(nextId, out var nextNode))
                    continue;

                if (nextNode.IsAscendancy != isAsc)
                    continue;

                if (!allocatedSet.Contains(nextNode.Id)
                    && !string.IsNullOrWhiteSpace(nextNode.ExclusiveGroup)
                    && (usedExclusiveGroups.Contains(nextNode.ExclusiveGroup)
                        || ExclusiveGroupUsedAlongPath(nextNode.ExclusiveGroup, current, parent, nodeMap)))
                {
                    continue;
                }

                if (nextNode.Prerequisites.Count > 0
                    && !PrerequisitesSatisfiedAlongPath(nextNode, current, parent, allAllocated))
                {
                    continue;
                }

                visited.Add(nextNode.Id);
                parent[nextNode.Id] = current;

                if (string.Equals(nextNode.Id, targetNode.Id, StringComparison.OrdinalIgnoreCase))
                {
                    found = true;
                    break;
                }

                queue.Enqueue(nextNode.Id);
            }

            if (found)
                break;
        }

        if (!found)
        {
            return new PassivePathPlan
            {
                TargetNodeId = targetNode.Id,
                TargetName = targetEn,
                TargetNameZh = targetZh,
                IsAscendancy = isAsc,
                Verified = true,
                Reachable = false,
                NodesToAllocate = [],
                PointCost = 0,
                Notes = $"Target '{targetEn}' is not reachable from current allocation.",
                NotesZh = $"从当前天赋分布无法连通至目标「{targetZh}」。"
            };
        }

        var fullPath = new List<string>();
        string? cursor = targetNode.Id;
        while (cursor is not null)
        {
            fullPath.Add(cursor);
            cursor = parent.TryGetValue(cursor, out var prev) ? prev : null;
        }

        fullPath.Reverse();

        var nodesToAllocate = new List<string>();
        int pointCost = 0;

        foreach (var nodeId in fullPath)
        {
            if (allocatedSet.Contains(nodeId))
                continue;

            var node = nodeMap[nodeId];
            if (IsStartNode(node, tree))
                continue;

            nodesToAllocate.Add(node.Id);
            pointCost += Math.Max(0, node.PointCost);
        }

        return new PassivePathPlan
        {
            TargetNodeId = targetNode.Id,
            TargetName = targetEn,
            TargetNameZh = targetZh,
            IsAscendancy = isAsc,
            Verified = true,
            Reachable = true,
            NodesToAllocate = nodesToAllocate,
            PointCost = pointCost,
            Notes = $"Shortest path to '{targetEn}' costs {pointCost} point(s) across {nodesToAllocate.Count} node(s).",
            NotesZh = $"前往「{targetZh}」的最短路径需消耗 {pointCost} 点天赋（共 {nodesToAllocate.Count} 个节点）。"
        };
    }

    public static List<string> FindSafeRespecLeafCandidates(BuildProfile profile, CharacterState character)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(character);

        var tree = profile.PassiveTree;
        if (!tree.TreeVerified)
            return [];

        var (nodeMap, adjacency) = BuildGraph(tree);
        if (string.IsNullOrWhiteSpace(tree.ClassStartNodeId) || !nodeMap.ContainsKey(tree.ClassStartNodeId))
            return [];

        var allocatedNormalOrdered = new List<string>();
        var allocatedNormalSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawId in character.AllocatedPassiveIds)
        {
            if (nodeMap.TryGetValue(rawId, out var node)
                && !node.IsAscendancy
                && allocatedNormalSet.Add(node.Id))
            {
                allocatedNormalOrdered.Add(node.Id);
            }
        }

        var allAllocated = new HashSet<string>(allocatedNormalSet, StringComparer.OrdinalIgnoreCase);
        foreach (var rawId in character.AllocatedAscendancyIds)
        {
            if (nodeMap.TryGetValue(rawId, out var node))
                allAllocated.Add(node.Id);
        }

        var safeLeaves = new List<string>();

        foreach (var candidateId in allocatedNormalOrdered)
        {
            var candidateNode = nodeMap[candidateId];
            if (IsStartNode(candidateNode, tree) || candidateNode.PointCost <= 0)
                continue;

            bool requiredByOther = false;
            foreach (var otherId in allAllocated)
            {
                if (string.Equals(otherId, candidateId, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (nodeMap[otherId].Prerequisites.Contains(candidateId, StringComparer.OrdinalIgnoreCase))
                {
                    requiredByOther = true;
                    break;
                }
            }

            if (requiredByOther)
                continue;

            var remaining = new HashSet<string>(allocatedNormalSet, StringComparer.OrdinalIgnoreCase);
            remaining.Remove(candidateId);

            var orphans = FindDisconnectedNodes(remaining, tree.ClassStartNodeId, nodeMap, adjacency);
            if (orphans.Count == 0)
                safeLeaves.Add(candidateId);
        }

        return safeLeaves;
    }

    public static PassiveSimulationResult Simulate(
        BuildProfile profile,
        CharacterState character,
        PassiveSimulationRequest request)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(request);

        var simulated = character.Clone();
        var beforeStats = StatCalculator.Compute(profile, character);

        var beforeIssues = new HashSet<string>(StringComparer.Ordinal);
        foreach (var issue in RequirementChecker.CheckEquippedItems(profile, character, beforeStats))
            beforeIssues.Add(issue.En);
        foreach (var issue in RequirementChecker.CheckOwnedGems(profile, character, beforeStats))
            beforeIssues.Add(issue.En);

        var errors = new List<BilingualText>();
        var warnings = new List<BilingualText>();
        var orphanedNodeIds = new List<string>();

        var tree = profile.PassiveTree;
        var (nodeMap, adjacency) = BuildGraph(tree);

        if (!tree.TreeVerified)
        {
            warnings.Add(new BilingualText(
                $"Passive tree for '{profile.Name}' is not fully verified; connectivity checks are provisional.",
                $"「{GetProfileZhName(profile)}」的天赋树尚未完全核验，连通性结果仅供参考。"));
        }

        foreach (var (rawNodeId, attrKind) in request.AttributeChoiceOverrides)
        {
            if (!nodeMap.TryGetValue(rawNodeId, out var attrNode))
            {
                errors.Add(new BilingualText(
                    $"Cannot override attribute choice for unknown passive node '{rawNodeId}'.",
                    $"无法为未知天赋节点「{rawNodeId}」设置属性选择。"));
                continue;
            }

            if (attrNode.Kind != PassiveNodeKind.AttributeChoice)
            {
                var (en, zh) = GetNodeNames(attrNode);
                errors.Add(new BilingualText(
                    $"Passive node '{en}' is not an attribute choice node.",
                    $"天赋节点「{zh}」不是属性选择节点。"));
                continue;
            }

            simulated.AttributeChoices[attrNode.Id] = attrKind;
        }

        var normalList = new List<string>();
        var normalSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawId in simulated.AllocatedPassiveIds)
        {
            if (string.IsNullOrWhiteSpace(rawId))
                continue;

            string canonical = nodeMap.TryGetValue(rawId, out var n) ? n.Id : rawId;
            if (normalSet.Add(canonical))
                normalList.Add(canonical);
        }

        var ascList = new List<string>();
        var ascSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawId in simulated.AllocatedAscendancyIds)
        {
            if (string.IsNullOrWhiteSpace(rawId))
                continue;

            string canonical = nodeMap.TryGetValue(rawId, out var n) ? n.Id : rawId;
            if (ascSet.Add(canonical))
                ascList.Add(canonical);
        }

        int removedCount = 0;
        int normalPointsRemoved = 0;
        int ascPointsRemoved = 0;

        foreach (var rawId in request.RemoveNodeIds.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(rawId))
                continue;

            if (!nodeMap.TryGetValue(rawId, out var node))
            {
                errors.Add(new BilingualText(
                    $"Cannot remove unknown passive node '{rawId}'.",
                    $"无法移除未知天赋节点「{rawId}」。"));
                continue;
            }

            var (en, zh) = GetNodeNames(node);

            if (IsStartNode(node, tree))
            {
                errors.Add(new BilingualText(
                    $"Cannot remove starting node '{en}'.",
                    $"无法洗掉起始节点「{zh}」。"));
                continue;
            }

            var targetSet = node.IsAscendancy ? ascSet : normalSet;
            var targetList = node.IsAscendancy ? ascList : normalList;

            if (!targetSet.Remove(node.Id))
            {
                warnings.Add(new BilingualText(
                    $"Node '{en}' is not currently allocated and was skipped.",
                    $"节点「{zh}」当前未点亮，已跳过移除。"));
                continue;
            }

            targetList.RemoveAll(id => string.Equals(id, node.Id, StringComparison.OrdinalIgnoreCase));
            removedCount++;

            int cost = Math.Max(0, node.PointCost);
            if (node.IsAscendancy)
                ascPointsRemoved += cost;
            else
                normalPointsRemoved += cost;
        }

        int normalPointsAdded = 0;
        int ascPointsAdded = 0;

        foreach (var rawId in request.AddNodeIds.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(rawId))
                continue;

            if (!nodeMap.TryGetValue(rawId, out var node))
            {
                errors.Add(new BilingualText(
                    $"Cannot add unknown passive node '{rawId}'.",
                    $"无法添加未知天赋节点「{rawId}」。"));
                continue;
            }

            var (en, zh) = GetNodeNames(node);
            var targetSet = node.IsAscendancy ? ascSet : normalSet;
            var targetList = node.IsAscendancy ? ascList : normalList;

            if (!targetSet.Add(node.Id))
            {
                warnings.Add(new BilingualText(
                    $"Node '{en}' is already allocated and was skipped.",
                    $"节点「{zh}」已点亮，已跳过重复添加。"));
                continue;
            }

            targetList.Add(node.Id);

            int cost = Math.Max(0, node.PointCost);
            if (node.IsAscendancy)
                ascPointsAdded += cost;
            else
                normalPointsAdded += cost;
        }

        simulated.AllocatedPassiveIds = normalList;
        simulated.AllocatedAscendancyIds = ascList;

        var knownNormalSet = new HashSet<string>(
            normalSet.Where(id => nodeMap.TryGetValue(id, out var n) && !n.IsAscendancy),
            StringComparer.OrdinalIgnoreCase);
        var knownAscSet = new HashSet<string>(
            ascSet.Where(id => nodeMap.TryGetValue(id, out var n) && n.IsAscendancy),
            StringComparer.OrdinalIgnoreCase);

        var allKnownAllocated = new HashSet<string>(knownNormalSet, StringComparer.OrdinalIgnoreCase);
        allKnownAllocated.UnionWith(knownAscSet);

        CheckExclusiveGroups(knownNormalSet, nodeMap, errors);
        CheckExclusiveGroups(knownAscSet, nodeMap, errors);
        CheckPrerequisites(allKnownAllocated, nodeMap, errors);

        orphanedNodeIds.AddRange(FindDisconnectedNodes(knownNormalSet, tree.ClassStartNodeId, nodeMap, adjacency));
        orphanedNodeIds.AddRange(FindDisconnectedNodes(knownAscSet, tree.AscendancyStartNodeId, nodeMap, adjacency));

        if (orphanedNodeIds.Count > 0)
        {
            string listEn = string.Join(", ", orphanedNodeIds.Select(id => GetNodeNames(nodeMap[id]).En));
            string listZh = string.Join("、", orphanedNodeIds.Select(id => GetNodeNames(nodeMap[id]).Zh));
            errors.Add(new BilingualText(
                $"Passive change would leave {orphanedNodeIds.Count} disconnected/orphaned node(s): {listEn}.",
                $"此次洗点/改点会导致 {orphanedNodeIds.Count} 个节点断链孤立：{listZh}。"));
        }

        int normalPointsDelta = normalPointsAdded - normalPointsRemoved;
        int ascPointsDelta = ascPointsAdded - ascPointsRemoved;
        int goldCost = EstimateRespecGoldCost(profile, character.Level, removedCount);

        if (character.AvailablePassivePoints - normalPointsDelta < 0)
        {
            int deficit = normalPointsDelta - character.AvailablePassivePoints;
            errors.Add(new BilingualText(
                $"Not enough normal passive points: net cost is {normalPointsDelta}, available {character.AvailablePassivePoints} (short by {deficit}).",
                $"普通天赋点不足：净需 {normalPointsDelta} 点，当前可用 {character.AvailablePassivePoints} 点（差 {deficit} 点）。"));
        }

        if (character.AvailableAscendancyPoints - ascPointsDelta < 0)
        {
            int deficit = ascPointsDelta - character.AvailableAscendancyPoints;
            errors.Add(new BilingualText(
                $"Not enough ascendancy points: net cost is {ascPointsDelta}, available {character.AvailableAscendancyPoints} (short by {deficit}).",
                $"升华天赋点不足：净需 {ascPointsDelta} 点，当前可用 {character.AvailableAscendancyPoints} 点（差 {deficit} 点）。"));
        }

        if (!request.IgnoreGoldCost && goldCost > 0 && character.Gold < goldCost)
        {
            int deficit = goldCost - character.Gold;
            errors.Add(new BilingualText(
                $"Not enough gold for respec: requires {goldCost} gold, available {character.Gold} (short by {deficit}).",
                $"洗点金币不足：需要 {goldCost} 金币，当前仅 {character.Gold} 金币（差 {deficit}）。"));
        }

        simulated.AvailablePassivePoints = Math.Max(0, character.AvailablePassivePoints - normalPointsDelta);
        simulated.AvailableAscendancyPoints = Math.Max(0, character.AvailableAscendancyPoints - ascPointsDelta);
        if (!request.IgnoreGoldCost && goldCost > 0)
            simulated.Gold = Math.Max(0, character.Gold - goldCost);

        var afterStats = StatCalculator.Compute(profile, simulated);

        var brokenRequirements = new List<BilingualText>();
        foreach (var issue in RequirementChecker.CheckEquippedItems(profile, simulated, afterStats))
        {
            if (!beforeIssues.Contains(issue.En))
                brokenRequirements.Add(issue);
        }

        foreach (var issue in RequirementChecker.CheckOwnedGems(profile, simulated, afterStats))
        {
            if (!beforeIssues.Contains(issue.En))
                brokenRequirements.Add(issue);
        }

        bool allowed = errors.Count == 0 && orphanedNodeIds.Count == 0 && brokenRequirements.Count == 0;

        return new PassiveSimulationResult
        {
            Allowed = allowed,
            Verified = tree.TreeVerified,
            Errors = errors,
            Warnings = warnings,
            NormalPointsDelta = normalPointsDelta,
            AscendancyPointsDelta = ascPointsDelta,
            GoldCost = goldCost,
            OrphanedNodeIds = orphanedNodeIds,
            BrokenRequirements = brokenRequirements,
            BeforeStats = beforeStats,
            AfterStats = afterStats,
            SimulatedCharacter = simulated
        };
    }

    private static (Dictionary<string, PassiveNode> NodeMap, Dictionary<string, List<string>> Adjacency) BuildGraph(PassiveTreeGraph tree)
    {
        var nodeMap = new Dictionary<string, PassiveNode>(StringComparer.OrdinalIgnoreCase);
        var adjacency = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var node in tree.Nodes)
        {
            if (string.IsNullOrWhiteSpace(node.Id))
                continue;

            if (nodeMap.TryAdd(node.Id, node))
                adjacency[node.Id] = [];
        }

        foreach (var edge in tree.Edges)
        {
            if (edge is null || edge.Length != 2)
                continue;

            if (!nodeMap.TryGetValue(edge[0], out var fromNode) || !nodeMap.TryGetValue(edge[1], out var toNode))
                continue;

            if (fromNode.IsAscendancy != toNode.IsAscendancy)
                continue;

            if (string.Equals(fromNode.Id, toNode.Id, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!adjacency[fromNode.Id].Contains(toNode.Id, StringComparer.OrdinalIgnoreCase))
                adjacency[fromNode.Id].Add(toNode.Id);

            if (!adjacency[toNode.Id].Contains(fromNode.Id, StringComparer.OrdinalIgnoreCase))
                adjacency[toNode.Id].Add(fromNode.Id);
        }

        return (nodeMap, adjacency);
    }

    private static List<string> FindDisconnectedNodes(
        HashSet<string> allocatedSet,
        string startNodeId,
        Dictionary<string, PassiveNode> nodeMap,
        Dictionary<string, List<string>> adjacency)
    {
        if (allocatedSet.Count == 0)
            return [];

        if (string.IsNullOrWhiteSpace(startNodeId) || !nodeMap.TryGetValue(startNodeId, out var startNode))
            return [.. allocatedSet];

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { startNode.Id };
        var queue = new Queue<string>();
        queue.Enqueue(startNode.Id);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!adjacency.TryGetValue(current, out var neighbors))
                continue;

            foreach (var nextId in neighbors)
            {
                if (!allocatedSet.Contains(nextId))
                    continue;

                if (visited.Add(nextId))
                    queue.Enqueue(nextId);
            }
        }

        var disconnected = new List<string>();
        foreach (var id in allocatedSet)
        {
            if (!visited.Contains(id))
                disconnected.Add(id);
        }

        return disconnected;
    }

    private static void CheckExclusiveGroups(
        HashSet<string> allocatedSet,
        Dictionary<string, PassiveNode> nodeMap,
        List<BilingualText> issues)
    {
        var groups = new Dictionary<string, List<PassiveNode>>(StringComparer.OrdinalIgnoreCase);

        foreach (var id in allocatedSet)
        {
            if (!nodeMap.TryGetValue(id, out var node) || string.IsNullOrWhiteSpace(node.ExclusiveGroup))
                continue;

            if (!groups.TryGetValue(node.ExclusiveGroup, out var members))
            {
                members = [];
                groups[node.ExclusiveGroup] = members;
            }

            members.Add(node);
        }

        foreach (var (groupName, members) in groups)
        {
            if (members.Count <= 1)
                continue;

            string enList = string.Join(", ", members.Select(n => GetNodeNames(n).En));
            string zhList = string.Join("、", members.Select(n => GetNodeNames(n).Zh));
            issues.Add(new BilingualText(
                $"Mutually exclusive passive nodes cannot be allocated together ({groupName}): {enList}.",
                $"互斥天赋分支（{groupName}）不能同时分配：{zhList}。"));
        }
    }

    private static void CheckPrerequisites(
        HashSet<string> allAllocated,
        Dictionary<string, PassiveNode> nodeMap,
        List<BilingualText> issues)
    {
        foreach (var id in allAllocated)
        {
            if (!nodeMap.TryGetValue(id, out var node) || node.Prerequisites.Count == 0)
                continue;

            var (nodeEn, nodeZh) = GetNodeNames(node);
            foreach (var prereqId in node.Prerequisites)
            {
                if (string.IsNullOrWhiteSpace(prereqId) || allAllocated.Contains(prereqId))
                    continue;

                string preEn = nodeMap.TryGetValue(prereqId, out var preNode) ? GetNodeNames(preNode).En : prereqId;
                string preZh = preNode is not null ? GetNodeNames(preNode).Zh : prereqId;
                issues.Add(new BilingualText(
                    $"Passive node '{nodeEn}' requires prerequisite '{preEn}'.",
                    $"天赋节点「{nodeZh}」缺少前置节点「{preZh}」。"));
            }
        }
    }

    private static bool PrerequisitesSatisfiedAlongPath(
        PassiveNode candidate,
        string parentId,
        Dictionary<string, string?> parentMap,
        HashSet<string> allAllocated)
    {
        var ancestors = new HashSet<string>(allAllocated, StringComparer.OrdinalIgnoreCase);
        string? cursor = parentId;
        while (cursor is not null)
        {
            ancestors.Add(cursor);
            cursor = parentMap.TryGetValue(cursor, out var prev) ? prev : null;
        }

        foreach (var prereq in candidate.Prerequisites)
        {
            if (!string.IsNullOrWhiteSpace(prereq) && !ancestors.Contains(prereq))
                return false;
        }

        return true;
    }

    private static bool ExclusiveGroupUsedAlongPath(
        string exclusiveGroup,
        string parentId,
        Dictionary<string, string?> parentMap,
        Dictionary<string, PassiveNode> nodeMap)
    {
        string? cursor = parentId;
        while (cursor is not null)
        {
            if (nodeMap.TryGetValue(cursor, out var node)
                && string.Equals(node.ExclusiveGroup, exclusiveGroup, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            cursor = parentMap.TryGetValue(cursor, out var prev) ? prev : null;
        }

        return false;
    }

    private static bool IsStartNode(PassiveNode node, PassiveTreeGraph tree) =>
        node.Kind == PassiveNodeKind.Start
        || node.Kind == PassiveNodeKind.AscendancyStart
        || string.Equals(node.Id, tree.ClassStartNodeId, StringComparison.OrdinalIgnoreCase)
        || (!string.IsNullOrWhiteSpace(tree.AscendancyStartNodeId)
            && string.Equals(node.Id, tree.AscendancyStartNodeId, StringComparison.OrdinalIgnoreCase));

    private static (string En, string Zh) GetNodeNames(PassiveNode node)
    {
        string en = string.IsNullOrWhiteSpace(node.Name) ? node.Id : node.Name;
        string zh = string.IsNullOrWhiteSpace(node.NameZh) ? en : node.NameZh;
        return (en, zh);
    }

    private static string GetProfileZhName(BuildProfile profile) =>
        string.IsNullOrWhiteSpace(profile.NameZh) ? profile.Name : profile.NameZh;
}
