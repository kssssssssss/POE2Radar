namespace POE2Radar.Core.PassiveTree;

public static class PassiveTreeSimulator
{
    private static readonly string[] DeadeyeNormalNotableOrder =
    [
        "50884", // Primal Sundering
        "12611", // Harness the Elements
        "31433", // Catalysis
        "43082", // Acceleration
        "28044", // Coming Calamity
        "60764", // Feathered Fletching
        "35987", // Blur
        "44566", // Lightning Rod
        "9020"   // Giantslayer
    ];

    private static readonly string[] DeadeyeAscendancyNotableOrder =
    [
        "42416", // Projectile Proximity Specialisation (Variant 1 = Point Blank)
        "12033", // Endless Munitions
        "30"     // Gathering Winds
    ];

    public static TreeBuildSnapshot CreateDefaultBuild(
        PassiveTreeData tree,
        int classIndex = 2,
        string? ascendancyId = null)
    {
        ArgumentNullException.ThrowIfNull(tree);

        var cls = tree.GetClassByIndex(classIndex)
            ?? throw new ArgumentOutOfRangeException(nameof(classIndex), classIndex, $"Class index {classIndex} does not exist in tree '{tree.VersionInfo.Version}'.");

        var build = new TreeBuildSnapshot
        {
            TreeVersion = tree.VersionInfo.Version,
            Name = $"{cls.Name} Build",
            NameZh = $"{cls.NameZh}构筑",
            ClassIndex = cls.Index,
            AscendancyId = null,
            AllocatedNodeIds = [],
            WeaponSet1NodeIds = [],
            WeaponSet2NodeIds = [],
            AttributeChoices = new Dictionary<string, string>(StringComparer.Ordinal),
            VariantChoices = new Dictionary<string, int>(StringComparer.Ordinal)
        };

        if (!string.IsNullOrEmpty(cls.StartNodeId) && tree.GetNode(cls.StartNodeId) is not null)
            build.AllocatedNodeIds.Add(cls.StartNodeId);

        if (!string.IsNullOrWhiteSpace(ascendancyId))
        {
            var asc = tree.GetAscendancy(ascendancyId)
                ?? throw new ArgumentException($"Ascendancy '{ascendancyId}' was not found.", nameof(ascendancyId));

            if (!asc.IsAvailable)
                throw new ArgumentException($"Ascendancy '{asc.Id}' is not available in tree version '{tree.VersionInfo.Version}'.", nameof(ascendancyId));

            if (asc.ClassIndex != cls.Index)
                throw new ArgumentException($"Ascendancy '{asc.Id}' ({asc.Name}) belongs to class '{asc.ClassName}', not '{cls.Name}'.", nameof(ascendancyId));

            build.AscendancyId = asc.Id;
            if (!string.IsNullOrEmpty(asc.StartNodeId) &&
                tree.GetNode(asc.StartNodeId) is not null &&
                !build.AllocatedNodeIds.Contains(asc.StartNodeId, StringComparer.Ordinal))
            {
                build.AllocatedNodeIds.Add(asc.StartNodeId);
            }
        }

        return build;
    }

    public static TreePointUsage ComputePointUsage(PassiveTreeData tree, TreeBuildSnapshot build)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(build);

        int normalMainUsed = 0;
        int ascendancyUsed = 0;
        int weaponSet1Used = 0;
        int weaponSet2Used = 0;
        int grantedNormalBonus = 0;
        int grantedWeaponSetBonus = 0;

        var mainSeen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in build.AllocatedNodeIds)
        {
            if (string.IsNullOrWhiteSpace(id) || !mainSeen.Add(id))
                continue;

            var node = tree.GetNode(id);
            if (node is null)
                continue;

            grantedNormalBonus += node.GrantedPassivePoints;
            grantedWeaponSetBonus += node.WeaponPassivePointsGranted;

            if (IsPointFree(node))
                continue;

            if (node.IsAscendancyNode)
                ascendancyUsed++;
            else
                normalMainUsed++;
        }

        var set1Seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in build.WeaponSet1NodeIds)
        {
            if (string.IsNullOrWhiteSpace(id) || mainSeen.Contains(id) || !set1Seen.Add(id))
                continue;

            var node = tree.GetNode(id);
            if (node is null || node.IsAscendancyNode || IsPointFree(node))
                continue;

            weaponSet1Used++;
        }

        var set2Seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in build.WeaponSet2NodeIds)
        {
            if (string.IsNullOrWhiteSpace(id) || mainSeen.Contains(id) || !set2Seen.Add(id))
                continue;

            var node = tree.GetNode(id);
            if (node is null || node.IsAscendancyNode || IsPointFree(node))
                continue;

            weaponSet2Used++;
        }

        var totalNormalUsed = normalMainUsed + Math.Max(weaponSet1Used, weaponSet2Used);
        var normalMax = build.MaxNormalPoints + grantedNormalBonus;
        var weaponSetMax = build.MaxWeaponSetPoints + grantedWeaponSetBonus;

        return new TreePointUsage(
            NormalMainUsed: normalMainUsed,
            WeaponSet1Used: weaponSet1Used,
            WeaponSet2Used: weaponSet2Used,
            TotalNormalBudgetUsed: totalNormalUsed,
            NormalBudgetMax: normalMax,
            AscendancyUsed: ascendancyUsed,
            AscendancyMax: build.MaxAscendancyPoints,
            WeaponSetBudgetMax: weaponSetMax);
    }

    public static TreePathPreview FindShortestPath(
        PassiveTreeData tree,
        TreeBuildSnapshot build,
        string targetNodeId,
        TreeAllocationLayer layer = TreeAllocationLayer.Main)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(build);

        if (string.IsNullOrWhiteSpace(targetNodeId))
        {
            return Unreachable(targetNodeId ?? string.Empty, layer, false,
                "Target node ID cannot be empty.",
                "目标节点 ID 不能为空。");
        }

        var target = tree.GetNode(targetNodeId);
        if (target is null)
        {
            return Unreachable(targetNodeId, layer, false,
                $"Node '{targetNodeId}' was not found.",
                $"未找到天赋节点“{targetNodeId}”。");
        }

        if (target.Kind == TreeNodeKind.Root)
        {
            return Unreachable(target.Id, layer, false,
                "Root node cannot be allocated.",
                "根节点不可分配。");
        }

        if (IsOtherClassStart(target, build.ClassIndex))
        {
            return Unreachable(target.Id, layer, false,
                "Cannot allocate another class's starting node.",
                "不能分配其他职业的起始节点。");
        }

        var mainSet = new HashSet<string>(build.AllocatedNodeIds, StringComparer.Ordinal);
        var set1Set = new HashSet<string>(build.WeaponSet1NodeIds, StringComparer.Ordinal);
        var set2Set = new HashSet<string>(build.WeaponSet2NodeIds, StringComparer.Ordinal);

        if (target.IsAscendancyNode)
            return FindShortestAscendancyPath(tree, build, target, layer, mainSet);

        return FindShortestNormalPath(tree, build, target, layer, mainSet, set1Set, set2Set);
    }

    public static TreeMutationResult Allocate(
        PassiveTreeData tree,
        TreeBuildSnapshot build,
        string targetNodeId,
        TreeAllocationLayer layer = TreeAllocationLayer.Main,
        string? defaultAttribute = null)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(build);

        var preview = FindShortestPath(tree, build, targetNodeId, layer);
        var currentPoints = ComputePointUsage(tree, build);

        if (!preview.Reachable)
        {
            return new TreeMutationResult(
                Success: false,
                Build: build.Clone(),
                Points: currentPoints,
                AddedNodeIds: [],
                RemovedNodeIds: [],
                DependentOrphanIds: [],
                Error: preview.Reason,
                ErrorZh: preview.ReasonZh);
        }

        if (preview.NodesToAllocate.Count == 0)
        {
            return new TreeMutationResult(
                Success: true,
                Build: build.Clone(),
                Points: currentPoints,
                AddedNodeIds: [],
                RemovedNodeIds: [],
                DependentOrphanIds: [],
                Error: null,
                ErrorZh: null);
        }

        var next = build.Clone();
        var added = new List<string>(preview.NodesToAllocate.Count);
        var fallbackAttr = PassiveTreeStatAggregator.NormalizeAttributeChoice(
            defaultAttribute,
            PassiveTreeStatAggregator.GetDefaultPrimaryAttribute(tree, next.ClassIndex));

        var mainSet = new HashSet<string>(next.AllocatedNodeIds, StringComparer.Ordinal);
        var set1Set = new HashSet<string>(next.WeaponSet1NodeIds, StringComparer.Ordinal);
        var set2Set = new HashSet<string>(next.WeaponSet2NodeIds, StringComparer.Ordinal);

        foreach (var id in preview.NodesToAllocate)
        {
            var node = tree.GetNode(id);
            if (node is null)
                continue;

            if (layer == TreeAllocationLayer.Main || node.IsAscendancyNode)
            {
                if (set1Set.Remove(id))
                    next.WeaponSet1NodeIds.Remove(id);
                if (set2Set.Remove(id))
                    next.WeaponSet2NodeIds.Remove(id);
                if (mainSet.Add(id))
                {
                    next.AllocatedNodeIds.Add(id);
                    added.Add(id);
                }
            }
            else if (layer == TreeAllocationLayer.WeaponSet1)
            {
                if (set2Set.Remove(id))
                {
                    // Node was in Weapon Set II and adjacent to Main: promote cleanly to Main
                    next.WeaponSet2NodeIds.Remove(id);
                    if (mainSet.Add(id))
                    {
                        next.AllocatedNodeIds.Add(id);
                        added.Add(id);
                    }
                }
                else if (!mainSet.Contains(id) && set1Set.Add(id))
                {
                    next.WeaponSet1NodeIds.Add(id);
                    added.Add(id);
                }
            }
            else
            {
                if (set1Set.Remove(id))
                {
                    // Node was in Weapon Set I and adjacent to Main: promote cleanly to Main
                    next.WeaponSet1NodeIds.Remove(id);
                    if (mainSet.Add(id))
                    {
                        next.AllocatedNodeIds.Add(id);
                        added.Add(id);
                    }
                }
                else if (!mainSet.Contains(id) && set2Set.Add(id))
                {
                    next.WeaponSet2NodeIds.Add(id);
                    added.Add(id);
                }
            }

            if (node.IsGenericAttribute && !next.AttributeChoices.ContainsKey(id))
                next.AttributeChoices[id] = fallbackAttr;

            if (node.IsMultipleChoiceVariant && node.VariantEffects.Count > 0 && !next.VariantChoices.ContainsKey(id))
                next.VariantChoices[id] = 0;
        }

        var nextPoints = ComputePointUsage(tree, next);

        if (preview.IsAscendancy && nextPoints.AscendancyUsed > nextPoints.AscendancyMax)
        {
            return new TreeMutationResult(
                Success: false,
                Build: build.Clone(),
                Points: currentPoints,
                AddedNodeIds: [],
                RemovedNodeIds: [],
                DependentOrphanIds: [],
                Error: $"Insufficient ascendancy points ({currentPoints.AscendancyRemaining} remaining, need {preview.PointCost}).",
                ErrorZh: $"升华天赋点不足（剩余 {currentPoints.AscendancyRemaining} 点，需要 {preview.PointCost} 点）。");
        }

        if (nextPoints.WeaponSet1Used > nextPoints.WeaponSetBudgetMax)
        {
            return new TreeMutationResult(
                Success: false,
                Build: build.Clone(),
                Points: currentPoints,
                AddedNodeIds: [],
                RemovedNodeIds: [],
                DependentOrphanIds: [],
                Error: $"Weapon Set I point limit exceeded ({nextPoints.WeaponSet1Used}/{nextPoints.WeaponSetBudgetMax}).",
                ErrorZh: $"武器套 I 天赋点超出上限（{nextPoints.WeaponSet1Used}/{nextPoints.WeaponSetBudgetMax}）。");
        }

        if (nextPoints.WeaponSet2Used > nextPoints.WeaponSetBudgetMax)
        {
            return new TreeMutationResult(
                Success: false,
                Build: build.Clone(),
                Points: currentPoints,
                AddedNodeIds: [],
                RemovedNodeIds: [],
                DependentOrphanIds: [],
                Error: $"Weapon Set II point limit exceeded ({nextPoints.WeaponSet2Used}/{nextPoints.WeaponSetBudgetMax}).",
                ErrorZh: $"武器套 II 天赋点超出上限（{nextPoints.WeaponSet2Used}/{nextPoints.WeaponSetBudgetMax}）。");
        }

        if (nextPoints.TotalNormalBudgetUsed > nextPoints.NormalBudgetMax)
        {
            return new TreeMutationResult(
                Success: false,
                Build: build.Clone(),
                Points: currentPoints,
                AddedNodeIds: [],
                RemovedNodeIds: [],
                DependentOrphanIds: [],
                Error: $"Insufficient passive skill points ({currentPoints.NormalRemaining} remaining, total would be {nextPoints.TotalNormalBudgetUsed}/{nextPoints.NormalBudgetMax}).",
                ErrorZh: $"常规天赋点不足（剩余 {currentPoints.NormalRemaining} 点，分配后将达 {nextPoints.TotalNormalBudgetUsed}/{nextPoints.NormalBudgetMax}）。");
        }

        return new TreeMutationResult(
            Success: true,
            Build: next,
            Points: nextPoints,
            AddedNodeIds: added,
            RemovedNodeIds: [],
            DependentOrphanIds: [],
            Error: null,
            ErrorZh: null);
    }

    public static TreeMutationResult Deallocate(
        PassiveTreeData tree,
        TreeBuildSnapshot build,
        string nodeId,
        bool cascade = false)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(build);

        var currentPoints = ComputePointUsage(tree, build);

        if (string.IsNullOrWhiteSpace(nodeId) || tree.GetNode(nodeId) is not { } node)
        {
            return new TreeMutationResult(
                Success: false,
                Build: build.Clone(),
                Points: currentPoints,
                AddedNodeIds: [],
                RemovedNodeIds: [],
                DependentOrphanIds: [],
                Error: $"Node '{nodeId}' was not found.",
                ErrorZh: $"未找到天赋节点“{nodeId}”。");
        }

        if (node.IsClassStart)
        {
            return new TreeMutationResult(
                Success: false,
                Build: build.Clone(),
                Points: currentPoints,
                AddedNodeIds: [],
                RemovedNodeIds: [],
                DependentOrphanIds: [],
                Error: "Cannot refund the class starting node.",
                ErrorZh: "无法撤回职业起始节点。");
        }

        if (node.IsAscendancyStart)
        {
            return new TreeMutationResult(
                Success: false,
                Build: build.Clone(),
                Points: currentPoints,
                AddedNodeIds: [],
                RemovedNodeIds: [],
                DependentOrphanIds: [],
                Error: "Cannot refund the ascendancy starting node.",
                ErrorZh: "无法撤回升华起始节点。");
        }

        var inMain = build.AllocatedNodeIds.Contains(node.Id, StringComparer.Ordinal);
        var inSet1 = build.WeaponSet1NodeIds.Contains(node.Id, StringComparer.Ordinal);
        var inSet2 = build.WeaponSet2NodeIds.Contains(node.Id, StringComparer.Ordinal);

        if (!inMain && !inSet1 && !inSet2)
        {
            return new TreeMutationResult(
                Success: false,
                Build: build.Clone(),
                Points: currentPoints,
                AddedNodeIds: [],
                RemovedNodeIds: [],
                DependentOrphanIds: [],
                Error: $"Node '{node.Name}' is not currently allocated.",
                ErrorZh: $"节点“{node.NameZh}”当前未分配。");
        }

        var candidate = build.Clone();
        candidate.AllocatedNodeIds.RemoveAll(id => string.Equals(id, node.Id, StringComparison.Ordinal));
        candidate.WeaponSet1NodeIds.RemoveAll(id => string.Equals(id, node.Id, StringComparison.Ordinal));
        candidate.WeaponSet2NodeIds.RemoveAll(id => string.Equals(id, node.Id, StringComparison.Ordinal));

        var validationAfterRemoval = ValidateConnectivity(tree, candidate);
        var orphans = CollectUniqueOrphans(validationAfterRemoval);

        if (orphans.Count > 0 && !cascade)
        {
            return new TreeMutationResult(
                Success: false,
                Build: build.Clone(),
                Points: currentPoints,
                AddedNodeIds: [],
                RemovedNodeIds: [],
                DependentOrphanIds: orphans,
                Error: $"Removing '{node.Name}' would disconnect {orphans.Count} dependent node(s). Enable cascade or refund endpoints first.",
                ErrorZh: $"撤回“{node.NameZh}”将导致 {orphans.Count} 个依赖节点断开连接，请开启级联撤回或先撤回末端节点。");
        }

        var orphanSet = new HashSet<string>(orphans, StringComparer.Ordinal);
        if (orphanSet.Count > 0)
        {
            candidate.AllocatedNodeIds.RemoveAll(id => orphanSet.Contains(id));
            candidate.WeaponSet1NodeIds.RemoveAll(id => orphanSet.Contains(id));
            candidate.WeaponSet2NodeIds.RemoveAll(id => orphanSet.Contains(id));
        }

        var removed = new List<string>(1 + orphans.Count) { node.Id };
        removed.AddRange(orphans);

        foreach (var removedId in removed)
        {
            candidate.AttributeChoices.Remove(removedId);
            candidate.VariantChoices.Remove(removedId);
        }

        var nextPoints = ComputePointUsage(tree, candidate);
        return new TreeMutationResult(
            Success: true,
            Build: candidate,
            Points: nextPoints,
            AddedNodeIds: [],
            RemovedNodeIds: removed,
            DependentOrphanIds: orphans,
            Error: null,
            ErrorZh: null);
    }

    public static TreeMutationResult SetAscendancy(
        PassiveTreeData tree,
        TreeBuildSnapshot build,
        string? ascendancyId)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(build);

        var currentPoints = ComputePointUsage(tree, build);
        var cls = tree.GetClassByIndex(build.ClassIndex);
        if (cls is null)
        {
            return new TreeMutationResult(
                Success: false,
                Build: build.Clone(),
                Points: currentPoints,
                AddedNodeIds: [],
                RemovedNodeIds: [],
                DependentOrphanIds: [],
                Error: $"Class index {build.ClassIndex} is invalid.",
                ErrorZh: $"职业索引 {build.ClassIndex} 无效。");
        }

        TreeAscendancyInfo? targetAsc = null;
        if (!string.IsNullOrWhiteSpace(ascendancyId))
        {
            targetAsc = tree.GetAscendancy(ascendancyId);
            if (targetAsc is null || !targetAsc.IsAvailable)
            {
                return new TreeMutationResult(
                    Success: false,
                    Build: build.Clone(),
                    Points: currentPoints,
                    AddedNodeIds: [],
                    RemovedNodeIds: [],
                    DependentOrphanIds: [],
                    Error: $"Ascendancy '{ascendancyId}' is not available.",
                    ErrorZh: $"升华职业“{ascendancyId}”不可用。");
            }

            if (targetAsc.ClassIndex != cls.Index)
            {
                return new TreeMutationResult(
                    Success: false,
                    Build: build.Clone(),
                    Points: currentPoints,
                    AddedNodeIds: [],
                    RemovedNodeIds: [],
                    DependentOrphanIds: [],
                    Error: $"Ascendancy '{targetAsc.Name}' belongs to {targetAsc.ClassName}, not {cls.Name}.",
                    ErrorZh: $"升华职业“{targetAsc.NameZh}”属于{PassiveTreeLocalization.GetClassNameZh(targetAsc.ClassName)}，不属于{cls.NameZh}。");
            }
        }

        var next = build.Clone();
        var removed = new List<string>();
        var added = new List<string>();

        if (!string.Equals(next.AscendancyId, targetAsc?.Id, StringComparison.OrdinalIgnoreCase))
        {
            for (var i = next.AllocatedNodeIds.Count - 1; i >= 0; i--)
            {
                var id = next.AllocatedNodeIds[i];
                var n = tree.GetNode(id);
                if (n is not null && n.IsAscendancyNode)
                {
                    next.AllocatedNodeIds.RemoveAt(i);
                    next.AttributeChoices.Remove(id);
                    next.VariantChoices.Remove(id);
                    removed.Add(id);
                }
            }

            next.AscendancyId = targetAsc?.Id;
            if (targetAsc is not null && !string.IsNullOrEmpty(targetAsc.StartNodeId) && tree.GetNode(targetAsc.StartNodeId) is not null)
            {
                next.AllocatedNodeIds.Add(targetAsc.StartNodeId);
                added.Add(targetAsc.StartNodeId);
            }
        }

        return new TreeMutationResult(
            Success: true,
            Build: next,
            Points: ComputePointUsage(tree, next),
            AddedNodeIds: added,
            RemovedNodeIds: removed,
            DependentOrphanIds: [],
            Error: null,
            ErrorZh: null);
    }

    public static TreeMutationResult SetAttributeChoice(
        PassiveTreeData tree,
        TreeBuildSnapshot build,
        string nodeId,
        string attribute)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(build);

        var currentPoints = ComputePointUsage(tree, build);
        var node = tree.GetNode(nodeId);
        if (node is null || !node.IsGenericAttribute)
        {
            return new TreeMutationResult(
                Success: false,
                Build: build.Clone(),
                Points: currentPoints,
                AddedNodeIds: [],
                RemovedNodeIds: [],
                DependentOrphanIds: [],
                Error: $"Node '{nodeId}' is not a generic attribute choice node.",
                ErrorZh: $"节点“{nodeId}”不是属性选择节点。");
        }

        var normalized = attribute?.Trim().ToLowerInvariant() switch
        {
            "str" or "strength" or "力量" => "Strength",
            "dex" or "dexterity" or "敏捷" => "Dexterity",
            "int" or "intelligence" or "智慧" => "Intelligence",
            _ => null
        };

        if (normalized is null)
        {
            return new TreeMutationResult(
                Success: false,
                Build: build.Clone(),
                Points: currentPoints,
                AddedNodeIds: [],
                RemovedNodeIds: [],
                DependentOrphanIds: [],
                Error: $"Invalid attribute '{attribute}'. Expected Strength, Dexterity, or Intelligence.",
                ErrorZh: $"无效属性“{attribute}”，仅支持力量(Strength)、敏捷(Dexterity)或智慧(Intelligence)。");
        }

        var next = build.Clone();
        next.AttributeChoices[node.Id] = normalized;
        return new TreeMutationResult(
            Success: true,
            Build: next,
            Points: currentPoints,
            AddedNodeIds: [],
            RemovedNodeIds: [],
            DependentOrphanIds: [],
            Error: null,
            ErrorZh: null);
    }

    public static TreeMutationResult SetVariantChoice(
        PassiveTreeData tree,
        TreeBuildSnapshot build,
        string nodeId,
        int variantIndex)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(build);

        var currentPoints = ComputePointUsage(tree, build);
        var node = tree.GetNode(nodeId);
        if (node is null || !node.IsMultipleChoiceVariant || node.VariantEffects.Count == 0)
        {
            return new TreeMutationResult(
                Success: false,
                Build: build.Clone(),
                Points: currentPoints,
                AddedNodeIds: [],
                RemovedNodeIds: [],
                DependentOrphanIds: [],
                Error: $"Node '{nodeId}' does not have selectable variant effects.",
                ErrorZh: $"节点“{nodeId}”没有可切换的分支效果。");
        }

        if (variantIndex < 0 || variantIndex >= node.VariantEffects.Count)
        {
            return new TreeMutationResult(
                Success: false,
                Build: build.Clone(),
                Points: currentPoints,
                AddedNodeIds: [],
                RemovedNodeIds: [],
                DependentOrphanIds: [],
                Error: $"Variant index {variantIndex} is out of range (0..{node.VariantEffects.Count - 1}).",
                ErrorZh: $"分支索引 {variantIndex} 超出范围（0..{node.VariantEffects.Count - 1}）。");
        }

        var next = build.Clone();
        next.VariantChoices[node.Id] = variantIndex;
        return new TreeMutationResult(
            Success: true,
            Build: next,
            Points: currentPoints,
            AddedNodeIds: [],
            RemovedNodeIds: [],
            DependentOrphanIds: [],
            Error: null,
            ErrorZh: null);
    }

    public static TreeValidationResult ValidateConnectivity(PassiveTreeData tree, TreeBuildSnapshot build)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(build);

        var points = ComputePointUsage(tree, build);
        var disconnectedNormal = new List<string>();
        var disconnectedAscendancy = new List<string>();
        var disconnectedSet1 = new List<string>();
        var disconnectedSet2 = new List<string>();
        var errors = new List<string>();
        var errorsZh = new List<string>();

        var cls = tree.GetClassByIndex(build.ClassIndex);
        if (cls is null)
        {
            errors.Add($"Invalid class index {build.ClassIndex}.");
            errorsZh.Add($"无效职业索引 {build.ClassIndex}。");
        }

        var mainNormalIds = new HashSet<string>(StringComparer.Ordinal);
        var mainAscIds = new HashSet<string>(StringComparer.Ordinal);
        var set1Ids = new HashSet<string>(StringComparer.Ordinal);
        var set2Ids = new HashSet<string>(StringComparer.Ordinal);

        foreach (var id in build.AllocatedNodeIds)
        {
            var node = tree.GetNode(id);
            if (node is null)
            {
                errors.Add($"Unknown allocated node '{id}'.");
                errorsZh.Add($"存在未知的已分配节点“{id}”。");
                continue;
            }

            if (node.Kind == TreeNodeKind.Root)
            {
                errors.Add("Root node cannot be allocated.");
                errorsZh.Add("根节点不能被分配。");
                continue;
            }

            if (node.IsAscendancyNode)
            {
                mainAscIds.Add(id);
                if (string.IsNullOrWhiteSpace(build.AscendancyId) ||
                    !string.Equals(node.AscendancyId, build.AscendancyId, StringComparison.OrdinalIgnoreCase))
                {
                    disconnectedAscendancy.Add(id);
                    errors.Add($"Ascendancy node '{node.Name}' ({id}) does not match selected ascendancy '{build.AscendancyId ?? "none"}'.");
                    errorsZh.Add($"升华节点“{node.NameZh}”({id}) 与当前所选升华不匹配。");
                }
            }
            else
            {
                mainNormalIds.Add(id);
                if (IsOtherClassStart(node, build.ClassIndex))
                {
                    disconnectedNormal.Add(id);
                    errors.Add($"Node '{node.Name}' ({id}) belongs to another class's starting point.");
                    errorsZh.Add($"节点“{node.NameZh}”({id}) 属于其他职业的起始节点。");
                }
            }
        }

        ValidateWeaponSetList(tree, build.WeaponSet1NodeIds, "Weapon Set I", "武器套 I", mainNormalIds, mainAscIds, set1Ids, errors, errorsZh);
        ValidateWeaponSetList(tree, build.WeaponSet2NodeIds, "Weapon Set II", "武器套 II", mainNormalIds, mainAscIds, set2Ids, errors, errorsZh);

        foreach (var overlap in set1Ids.Intersect(set2Ids, StringComparer.Ordinal))
        {
            errors.Add($"Node '{overlap}' cannot be allocated in both Weapon Set I and Weapon Set II simultaneously (promote to Main).");
            errorsZh.Add($"节点“{overlap}”不能同时存在于武器套 I 和武器套 II（请提升为主天赋）。");
        }

        // 1. Validate Main normal connectivity from ClassStart
        var classStartId = cls?.StartNodeId;
        var reachableMainNormal = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(classStartId) && mainNormalIds.Contains(classStartId))
        {
            BfsReachable(tree, classStartId, mainNormalIds, reachableMainNormal, isAscendancy: false, build.ClassIndex);
        }
        else if (mainNormalIds.Count > 0)
        {
            errors.Add("Class starting node is not allocated.");
            errorsZh.Add("未分配职业起始节点。");
        }

        foreach (var id in build.AllocatedNodeIds)
        {
            if (mainNormalIds.Contains(id) &&
                !reachableMainNormal.Contains(id) &&
                !disconnectedNormal.Contains(id, StringComparer.Ordinal))
            {
                disconnectedNormal.Add(id);
            }
        }

        if (disconnectedNormal.Count > 0)
        {
            errors.Add($"{disconnectedNormal.Count} Main passive node(s) are disconnected from the class start.");
            errorsZh.Add($"有 {disconnectedNormal.Count} 个主天赋树节点未与职业起点连通。");
        }

        // 2. Validate Weapon Set I connectivity over (reachableMainNormal ∪ set1Ids)
        if (set1Ids.Count > 0)
        {
            var combinedSet1 = new HashSet<string>(reachableMainNormal, StringComparer.Ordinal);
            combinedSet1.UnionWith(set1Ids);
            var reachableSet1 = new HashSet<string>(StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(classStartId) && combinedSet1.Contains(classStartId))
                BfsReachable(tree, classStartId, combinedSet1, reachableSet1, isAscendancy: false, build.ClassIndex);

            foreach (var id in build.WeaponSet1NodeIds)
            {
                if (set1Ids.Contains(id) && !reachableSet1.Contains(id))
                    disconnectedSet1.Add(id);
            }

            if (disconnectedSet1.Count > 0)
            {
                errors.Add($"{disconnectedSet1.Count} Weapon Set I node(s) are disconnected from the class start.");
                errorsZh.Add($"有 {disconnectedSet1.Count} 个武器套 I 节点未与职业起点连通。");
            }
        }

        // 3. Validate Weapon Set II connectivity over (reachableMainNormal ∪ set2Ids)
        if (set2Ids.Count > 0)
        {
            var combinedSet2 = new HashSet<string>(reachableMainNormal, StringComparer.Ordinal);
            combinedSet2.UnionWith(set2Ids);
            var reachableSet2 = new HashSet<string>(StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(classStartId) && combinedSet2.Contains(classStartId))
                BfsReachable(tree, classStartId, combinedSet2, reachableSet2, isAscendancy: false, build.ClassIndex);

            foreach (var id in build.WeaponSet2NodeIds)
            {
                if (set2Ids.Contains(id) && !reachableSet2.Contains(id))
                    disconnectedSet2.Add(id);
            }

            if (disconnectedSet2.Count > 0)
            {
                errors.Add($"{disconnectedSet2.Count} Weapon Set II node(s) are disconnected from the class start.");
                errorsZh.Add($"有 {disconnectedSet2.Count} 个武器套 II 节点未与职业起点连通。");
            }
        }

        // 4. Validate Ascendancy connectivity from AscendancyStart
        if (mainAscIds.Count > 0)
        {
            var asc = string.IsNullOrWhiteSpace(build.AscendancyId) ? null : tree.GetAscendancy(build.AscendancyId);
            var ascStartId = asc?.StartNodeId;
            var reachableAsc = new HashSet<string>(StringComparer.Ordinal);

            if (!string.IsNullOrEmpty(ascStartId) && mainAscIds.Contains(ascStartId))
            {
                BfsReachable(tree, ascStartId, mainAscIds, reachableAsc, isAscendancy: true, build.ClassIndex, asc?.Id);
            }
            else
            {
                errors.Add("Ascendancy starting node is missing.");
                errorsZh.Add("缺少升华起始节点。");
            }

            foreach (var id in build.AllocatedNodeIds)
            {
                if (mainAscIds.Contains(id) &&
                    !reachableAsc.Contains(id) &&
                    !disconnectedAscendancy.Contains(id, StringComparer.Ordinal))
                {
                    disconnectedAscendancy.Add(id);
                }
            }

            if (disconnectedAscendancy.Count > 0)
            {
                errors.Add($"{disconnectedAscendancy.Count} Ascendancy node(s) are disconnected from the ascendancy start.");
                errorsZh.Add($"有 {disconnectedAscendancy.Count} 个升华节点未与升华起点连通。");
            }
        }

        // 5. Point budgets
        if (points.TotalNormalBudgetUsed > points.NormalBudgetMax)
        {
            errors.Add($"Normal passive points exceed limit ({points.TotalNormalBudgetUsed}/{points.NormalBudgetMax}).");
            errorsZh.Add($"常规天赋点数超出上限（{points.TotalNormalBudgetUsed}/{points.NormalBudgetMax}）。");
        }

        if (points.AscendancyUsed > points.AscendancyMax)
        {
            errors.Add($"Ascendancy points exceed limit ({points.AscendancyUsed}/{points.AscendancyMax}).");
            errorsZh.Add($"升华点数超出上限（{points.AscendancyUsed}/{points.AscendancyMax}）。");
        }

        if (points.WeaponSet1Used > points.WeaponSetBudgetMax)
        {
            errors.Add($"Weapon Set I points exceed limit ({points.WeaponSet1Used}/{points.WeaponSetBudgetMax}).");
            errorsZh.Add($"武器套 I 点数超出上限（{points.WeaponSet1Used}/{points.WeaponSetBudgetMax}）。");
        }

        if (points.WeaponSet2Used > points.WeaponSetBudgetMax)
        {
            errors.Add($"Weapon Set II points exceed limit ({points.WeaponSet2Used}/{points.WeaponSetBudgetMax}).");
            errorsZh.Add($"武器套 II 点数超出上限（{points.WeaponSet2Used}/{points.WeaponSetBudgetMax}）。");
        }

        var valid = errors.Count == 0 &&
                    disconnectedNormal.Count == 0 &&
                    disconnectedAscendancy.Count == 0 &&
                    disconnectedSet1.Count == 0 &&
                    disconnectedSet2.Count == 0;

        return new TreeValidationResult(
            Valid: valid,
            Points: points,
            DisconnectedNormalIds: disconnectedNormal,
            DisconnectedAscendancyIds: disconnectedAscendancy,
            DisconnectedSet1Ids: disconnectedSet1,
            DisconnectedSet2Ids: disconnectedSet2,
            Errors: errors,
            ErrorsZh: errorsZh);
    }

    public static TreeBuildComparison CompareBuilds(
        PassiveTreeData tree,
        TreeBuildSnapshot buildA,
        TreeBuildSnapshot buildB)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(buildA);
        ArgumentNullException.ThrowIfNull(buildB);

        var reportA = PassiveTreeStatAggregator.Evaluate(tree, buildA);
        var reportB = PassiveTreeStatAggregator.Evaluate(tree, buildB);

        var (addedMain, removedMain) = DiffIdLists(buildA.AllocatedNodeIds, buildB.AllocatedNodeIds);
        var (addedSet1, removedSet1) = DiffIdLists(buildA.WeaponSet1NodeIds, buildB.WeaponSet1NodeIds);
        var (addedSet2, removedSet2) = DiffIdLists(buildA.WeaponSet2NodeIds, buildB.WeaponSet2NodeIds);

        var changedAttrs = new Dictionary<string, (string? Before, string? After)>(StringComparer.Ordinal);
        var allAttrKeys = new HashSet<string>(buildA.AttributeChoices.Keys, StringComparer.Ordinal);
        allAttrKeys.UnionWith(buildB.AttributeChoices.Keys);
        foreach (var key in allAttrKeys.OrderBy(k => k, StringComparer.Ordinal))
        {
            buildA.AttributeChoices.TryGetValue(key, out var before);
            buildB.AttributeChoices.TryGetValue(key, out var after);
            if (!string.Equals(before, after, StringComparison.OrdinalIgnoreCase))
                changedAttrs[key] = (before, after);
        }

        return new TreeBuildComparison(
            BuildAName: buildA.Name,
            BuildBName: buildB.Name,
            PointsA: reportA.Points,
            PointsB: reportB.Points,
            AddedMainNodeIds: addedMain,
            RemovedMainNodeIds: removedMain,
            AddedSet1NodeIds: addedSet1,
            RemovedSet1NodeIds: removedSet1,
            AddedSet2NodeIds: addedSet2,
            RemovedSet2NodeIds: removedSet2,
            ChangedAttributeChoices: changedAttrs,
            MainStatDeltas: ComputeStatDeltas(reportA.Main.AggregatedStats, reportB.Main.AggregatedStats),
            Set1StatDeltas: ComputeStatDeltas(reportA.WeaponSet1.AggregatedStats, reportB.WeaponSet1.AggregatedStats),
            Set2StatDeltas: ComputeStatDeltas(reportA.WeaponSet2.AggregatedStats, reportB.WeaponSet2.AggregatedStats));
    }

    public static TreeCandidatePlanReport PlanCandidateNodes(
        PassiveTreeData tree,
        TreeBuildSnapshot build,
        IReadOnlyList<string> candidateNodeIds)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(build);
        ArgumentNullException.ThrowIfNull(candidateNodeIds);

        var uniqueCandidates = new List<string>(candidateNodeIds.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in candidateNodeIds)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            var id = raw.Trim();
            if (seen.Add(id))
                uniqueCandidates.Add(id);
        }

        // 1. Evaluate each candidate individually from the current build
        var individual = new List<CandidateNodePlan>(uniqueCandidates.Count);
        foreach (var id in uniqueCandidates)
        {
            var node = tree.GetNode(id);
            var preview = FindShortestPath(tree, build, id, TreeAllocationLayer.Main);
            var alreadyAllocated = preview.Reachable && preview.NodesToAllocate.Count == 0;

            individual.Add(new CandidateNodePlan(
                NodeId: id,
                Name: node?.Name ?? id,
                NameZh: node?.NameZh ?? id,
                AlreadyAllocated: alreadyAllocated,
                Reachable: preview.Reachable,
                IsAscendancy: node?.IsAscendancyNode ?? preview.IsAscendancy,
                PointCost: preview.PointCost,
                PathNodeIds: preview.NodesToAllocate,
                Reason: preview.Reason,
                ReasonZh: preview.ReasonZh));
        }

        // 2. Greedy incremental planning: repeatedly allocate the cheapest remaining reachable candidate
        var sim = build.Clone();
        sim.MaxNormalPoints = int.MaxValue / 4;
        sim.MaxAscendancyPoints = int.MaxValue / 4;

        var remaining = new List<string>(uniqueCandidates);
        var combinedOrdered = new List<string>();
        var combinedOrderedSeen = new HashSet<string>(StringComparer.Ordinal);
        var combinedTotalCost = 0;
        var unreachable = new List<string>();

        while (remaining.Count > 0)
        {
            string? bestId = null;
            TreePathPreview? bestPreview = null;

            for (var i = remaining.Count - 1; i >= 0; i--)
            {
                var candId = remaining[i];
                var preview = FindShortestPath(tree, sim, candId, TreeAllocationLayer.Main);
                if (preview.Reachable && preview.NodesToAllocate.Count == 0)
                    remaining.RemoveAt(i);
            }

            if (remaining.Count == 0)
                break;

            foreach (var candId in remaining)
            {
                var preview = FindShortestPath(tree, sim, candId, TreeAllocationLayer.Main);
                if (!preview.Reachable)
                    continue;

                if (bestPreview is null ||
                    preview.PointCost < bestPreview.PointCost ||
                    (preview.PointCost == bestPreview.PointCost &&
                     preview.NodesToAllocate.Count < bestPreview.NodesToAllocate.Count))
                {
                    bestId = candId;
                    bestPreview = preview;
                }
            }

            if (bestId is null || bestPreview is null)
            {
                unreachable.AddRange(remaining);
                break;
            }

            var mutation = Allocate(tree, sim, bestId, TreeAllocationLayer.Main);
            if (!mutation.Success)
            {
                unreachable.Add(bestId);
                remaining.Remove(bestId);
                continue;
            }

            sim = mutation.Build;
            combinedTotalCost += bestPreview.PointCost;
            foreach (var addedId in mutation.AddedNodeIds)
            {
                if (combinedOrderedSeen.Add(addedId))
                    combinedOrdered.Add(addedId);
            }

            remaining.Remove(bestId);
        }

        return new TreeCandidatePlanReport(
            IndividualCandidates: individual,
            CombinedOrderedNodesToAllocate: combinedOrdered,
            CombinedTotalPointCost: combinedTotalCost,
            UnreachableCandidateIds: unreachable);
    }

    public static TreeBuildSnapshot CreateDeadeyeLevelingPreset(PassiveTreeData tree)
    {
        ArgumentNullException.ThrowIfNull(tree);

        var build = CreateDefaultBuild(tree, classIndex: 2, ascendancyId: "Ranger1");
        build.Name = "Deadeye Lightning Arrow Leveling (1.0)";
        build.NameZh = "锐眼闪电箭开荒 (1.0)";

        foreach (var nodeId in DeadeyeNormalNotableOrder)
        {
            var result = Allocate(tree, build, nodeId, TreeAllocationLayer.Main, defaultAttribute: "Dexterity");
            if (!result.Success)
            {
                throw new InvalidOperationException(
                    $"Failed to allocate Deadeye preset normal notable '{nodeId}': {result.Error}");
            }

            build = result.Build;
        }

        foreach (var ascNodeId in DeadeyeAscendancyNotableOrder)
        {
            var result = Allocate(tree, build, ascNodeId, TreeAllocationLayer.Main, defaultAttribute: "Dexterity");
            if (!result.Success)
            {
                throw new InvalidOperationException(
                    $"Failed to allocate Deadeye preset ascendancy notable '{ascNodeId}': {result.Error}");
            }

            build = result.Build;
        }

        // Select Point Blank (variant index 1) on Projectile Proximity Specialisation (42416)
        if (tree.GetNode("42416") is { IsMultipleChoiceVariant: true, VariantEffects.Count: > 1 })
        {
            var variantResult = SetVariantChoice(tree, build, "42416", 1);
            if (variantResult.Success)
                build = variantResult.Build;
        }

        var validation = ValidateConnectivity(tree, build);
        if (!validation.Valid)
        {
            throw new InvalidOperationException(
                $"Deadeye leveling preset failed connectivity validation: {string.Join("; ", validation.Errors)}");
        }

        return build;
    }

    private static TreePathPreview FindShortestAscendancyPath(
        PassiveTreeData tree,
        TreeBuildSnapshot build,
        TreeNode target,
        TreeAllocationLayer layer,
        HashSet<string> mainSet)
    {
        if (layer != TreeAllocationLayer.Main)
        {
            return Unreachable(target.Id, layer, true,
                "Ascendancy nodes cannot be allocated to a Weapon Set.",
                "升华天赋节点不能分配到武器套中。");
        }

        if (string.IsNullOrWhiteSpace(build.AscendancyId) ||
            !string.Equals(build.AscendancyId, target.AscendancyId, StringComparison.OrdinalIgnoreCase))
        {
            return Unreachable(target.Id, layer, true,
                $"Select ascendancy '{target.AscendancyName ?? target.AscendancyId}' before allocating this node.",
                $"请先选择对应升华（{PassiveTreeLocalization.GetAscendancyNameZh(target.AscendancyName ?? target.AscendancyId)}）再分配此节点。");
        }

        if (mainSet.Contains(target.Id))
        {
            return new TreePathPreview(true, target.Id, layer, true, [], 0, null, null);
        }

        var frontier = new List<string>();
        foreach (var id in build.AllocatedNodeIds)
        {
            var n = tree.GetNode(id);
            if (n is not null && string.Equals(n.AscendancyId, target.AscendancyId, StringComparison.OrdinalIgnoreCase))
                frontier.Add(id);
        }

        string? autoStartToInclude = null;
        if (frontier.Count == 0)
        {
            var asc = tree.GetAscendancy(build.AscendancyId);
            if (asc is not null && !string.IsNullOrEmpty(asc.StartNodeId) && tree.GetNode(asc.StartNodeId) is not null)
            {
                frontier.Add(asc.StartNodeId);
                autoStartToInclude = asc.StartNodeId;
            }
        }

        if (frontier.Count == 0)
        {
            return Unreachable(target.Id, layer, true,
                "No ascendancy starting node is available.",
                "未找到可用的升华起始节点。");
        }

        var path = RunMultiSourceBfs(
            tree,
            frontier,
            target.Id,
            neighbor =>
                neighbor.Kind != TreeNodeKind.Root &&
                !neighbor.IsClassStart &&
                string.Equals(neighbor.AscendancyId, target.AscendancyId, StringComparison.OrdinalIgnoreCase));

        if (path is null)
        {
            return Unreachable(target.Id, layer, true,
                $"Ascendancy node '{target.Name}' is not reachable from current ascendancy allocations.",
                $"无法从当前已分配升华节点连通至“{target.NameZh}”。");
        }

        if (autoStartToInclude is not null && !path.Contains(autoStartToInclude, StringComparer.Ordinal))
            path.Insert(0, autoStartToInclude);

        var cost = ComputePathPointCost(tree, path);
        return new TreePathPreview(true, target.Id, layer, true, path, cost, null, null);
    }

    private static TreePathPreview FindShortestNormalPath(
        PassiveTreeData tree,
        TreeBuildSnapshot build,
        TreeNode target,
        TreeAllocationLayer layer,
        HashSet<string> mainSet,
        HashSet<string> set1Set,
        HashSet<string> set2Set)
    {
        if (layer != TreeAllocationLayer.Main && (target.IsJewelSocket || target.IsKeystone || target.IsClassStart))
        {
            return Unreachable(target.Id, layer, false,
                "Jewel sockets, keystones, and class starting nodes cannot be allocated to a Weapon Set.",
                "珠宝插槽、核心基石和职业起始节点不能分配到武器套中。");
        }

        if (layer == TreeAllocationLayer.Main)
        {
            if (mainSet.Contains(target.Id))
                return new TreePathPreview(true, target.Id, layer, false, [], 0, null, null);
        }
        else if (layer == TreeAllocationLayer.WeaponSet1)
        {
            if (mainSet.Contains(target.Id) || set1Set.Contains(target.Id))
                return new TreePathPreview(true, target.Id, layer, false, [], 0, null, null);

            if (set2Set.Contains(target.Id))
            {
                if (IsAdjacentToSet(target, mainSet))
                {
                    var promoCost = IsPointFree(target) ? 0 : 1;
                    return new TreePathPreview(true, target.Id, layer, false, [target.Id], promoCost, null, null);
                }

                return Unreachable(target.Id, layer, false,
                    "Node is already allocated in Weapon Set II and is not adjacent to the Main tree; promote its path to Main or refund it first.",
                    "该节点已分配在武器套 II 且未直接连接主天赋树，请先将其路径提升为主天赋或先撤回。");
            }
        }
        else
        {
            if (mainSet.Contains(target.Id) || set2Set.Contains(target.Id))
                return new TreePathPreview(true, target.Id, layer, false, [], 0, null, null);

            if (set1Set.Contains(target.Id))
            {
                if (IsAdjacentToSet(target, mainSet))
                {
                    var promoCost = IsPointFree(target) ? 0 : 1;
                    return new TreePathPreview(true, target.Id, layer, false, [target.Id], promoCost, null, null);
                }

                return Unreachable(target.Id, layer, false,
                    "Node is already allocated in Weapon Set I and is not adjacent to the Main tree; promote its path to Main or refund it first.",
                    "该节点已分配在武器套 I 且未直接连接主天赋树，请先将其路径提升为主天赋或先撤回。");
            }
        }

        // Build deterministic frontier
        var frontier = new List<string>();
        var frontierSeen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in build.AllocatedNodeIds)
        {
            var n = tree.GetNode(id);
            if (n is not null && !n.IsAscendancyNode && n.Kind != TreeNodeKind.Root && frontierSeen.Add(id))
                frontier.Add(id);
        }

        if (layer == TreeAllocationLayer.WeaponSet1)
        {
            foreach (var id in build.WeaponSet1NodeIds)
            {
                var n = tree.GetNode(id);
                if (n is not null && !n.IsAscendancyNode && n.Kind != TreeNodeKind.Root && frontierSeen.Add(id))
                    frontier.Add(id);
            }
        }
        else if (layer == TreeAllocationLayer.WeaponSet2)
        {
            foreach (var id in build.WeaponSet2NodeIds)
            {
                var n = tree.GetNode(id);
                if (n is not null && !n.IsAscendancyNode && n.Kind != TreeNodeKind.Root && frontierSeen.Add(id))
                    frontier.Add(id);
            }
        }

        if (frontier.Count == 0)
        {
            var cls = tree.GetClassByIndex(build.ClassIndex);
            if (cls is not null && !string.IsNullOrEmpty(cls.StartNodeId) && tree.GetNode(cls.StartNodeId) is not null)
                frontier.Add(cls.StartNodeId);
        }

        if (frontier.Count == 0)
        {
            return Unreachable(target.Id, layer, false,
                "No class starting node is allocated.",
                "未分配职业起始节点。");
        }

        var oppositeSet = layer == TreeAllocationLayer.WeaponSet1
            ? set2Set
            : layer == TreeAllocationLayer.WeaponSet2
                ? set1Set
                : null;

        var path = RunMultiSourceBfs(
            tree,
            frontier,
            target.Id,
            neighbor =>
            {
                if (neighbor.Kind == TreeNodeKind.Root || neighbor.IsAscendancyNode)
                    return false;

                if (IsOtherClassStart(neighbor, build.ClassIndex))
                    return false;

                if (layer != TreeAllocationLayer.Main)
                {
                    if (oppositeSet is not null && oppositeSet.Contains(neighbor.Id))
                        return false;

                    if (!frontierSeen.Contains(neighbor.Id) &&
                        (neighbor.IsJewelSocket || neighbor.IsKeystone || neighbor.IsClassStart))
                    {
                        return false;
                    }
                }

                return true;
            });

        if (path is null)
        {
            return Unreachable(target.Id, layer, false,
                $"Node '{target.Name}' is not reachable on layer {layer}.",
                $"无法在当前图层连通至节点“{target.NameZh}”。");
        }

        var cost = ComputePathPointCost(tree, path);
        return new TreePathPreview(true, target.Id, layer, false, path, cost, null, null);
    }

    private static List<string>? RunMultiSourceBfs(
        PassiveTreeData tree,
        IReadOnlyList<string> frontier,
        string targetId,
        Func<TreeNode, bool> canTraverse)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var parent = new Dictionary<string, string?>(StringComparer.Ordinal);
        var queue = new Queue<string>(frontier.Count * 2);

        foreach (var startId in frontier)
        {
            if (visited.Add(startId))
            {
                parent[startId] = null;
                queue.Enqueue(startId);
            }
        }

        if (visited.Contains(targetId))
            return [];

        bool found = false;
        while (queue.Count > 0)
        {
            var currentId = queue.Dequeue();
            var current = tree.GetNode(currentId);
            if (current is null)
                continue;

            foreach (var neighborId in current.NeighborIds)
            {
                if (visited.Contains(neighborId))
                    continue;

                var neighbor = tree.GetNode(neighborId);
                if (neighbor is null || !canTraverse(neighbor))
                    continue;

                visited.Add(neighborId);
                parent[neighborId] = currentId;

                if (string.Equals(neighborId, targetId, StringComparison.Ordinal))
                {
                    found = true;
                    break;
                }

                queue.Enqueue(neighborId);
            }

            if (found)
                break;
        }

        if (!found)
            return null;

        var reversed = new List<string>();
        var cursor = targetId;
        while (cursor is not null && parent.TryGetValue(cursor, out var prev) && prev is not null)
        {
            reversed.Add(cursor);
            cursor = prev;
        }

        reversed.Reverse();
        return reversed;
    }

    private static void BfsReachable(
        PassiveTreeData tree,
        string startId,
        HashSet<string> allowedIds,
        HashSet<string> reachable,
        bool isAscendancy,
        int classIndex,
        string? ascendancyId = null)
    {
        var queue = new Queue<string>();
        if (!allowedIds.Contains(startId))
            return;

        reachable.Add(startId);
        queue.Enqueue(startId);

        while (queue.Count > 0)
        {
            var currentId = queue.Dequeue();
            var current = tree.GetNode(currentId);
            if (current is null)
                continue;

            foreach (var neighborId in current.NeighborIds)
            {
                if (!allowedIds.Contains(neighborId) || reachable.Contains(neighborId))
                    continue;

                var neighbor = tree.GetNode(neighborId);
                if (neighbor is null || neighbor.Kind == TreeNodeKind.Root)
                    continue;

                if (isAscendancy)
                {
                    if (!neighbor.IsAscendancyNode ||
                        !string.Equals(neighbor.AscendancyId, ascendancyId, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                }
                else
                {
                    if (neighbor.IsAscendancyNode || IsOtherClassStart(neighbor, classIndex))
                        continue;
                }

                reachable.Add(neighborId);
                queue.Enqueue(neighborId);
            }
        }
    }

    private static void ValidateWeaponSetList(
        PassiveTreeData tree,
        List<string> weaponSetList,
        string labelEn,
        string labelZh,
        HashSet<string> mainNormalIds,
        HashSet<string> mainAscIds,
        HashSet<string> setIds,
        List<string> errors,
        List<string> errorsZh)
    {
        foreach (var id in weaponSetList)
        {
            var node = tree.GetNode(id);
            if (node is null)
            {
                errors.Add($"Unknown {labelEn} node '{id}'.");
                errorsZh.Add($"{labelZh}存在未知节点“{id}”。");
                continue;
            }

            if (mainNormalIds.Contains(id) || mainAscIds.Contains(id))
            {
                errors.Add($"Node '{node.Name}' ({id}) cannot be allocated in both Main and {labelEn}.");
                errorsZh.Add($"节点“{node.NameZh}”({id}) 不能同时存在于主天赋树和{labelZh}。");
                continue;
            }

            if (node.IsAscendancyNode || node.IsJewelSocket || node.IsKeystone || node.IsClassStart || node.Kind == TreeNodeKind.Root)
            {
                errors.Add($"Node '{node.Name}' ({id}) is not permitted in {labelEn}.");
                errorsZh.Add($"节点“{node.NameZh}”({id}) 不允许分配到{labelZh}。");
                continue;
            }

            setIds.Add(id);
        }
    }

    private static List<string> CollectUniqueOrphans(TreeValidationResult validation)
    {
        var orphans = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void AddRange(IReadOnlyList<string> source)
        {
            foreach (var id in source)
            {
                if (seen.Add(id))
                    orphans.Add(id);
            }
        }

        AddRange(validation.DisconnectedNormalIds);
        AddRange(validation.DisconnectedAscendancyIds);
        AddRange(validation.DisconnectedSet1Ids);
        AddRange(validation.DisconnectedSet2Ids);
        return orphans;
    }

    private static (List<string> Added, List<string> Removed) DiffIdLists(
        IReadOnlyList<string> listA,
        IReadOnlyList<string> listB)
    {
        var setA = new HashSet<string>(listA, StringComparer.Ordinal);
        var setB = new HashSet<string>(listB, StringComparer.Ordinal);

        var added = new List<string>();
        foreach (var id in listB)
        {
            if (!setA.Contains(id))
                added.Add(id);
        }

        var removed = new List<string>();
        foreach (var id in listA)
        {
            if (!setB.Contains(id))
                removed.Add(id);
        }

        return (added, removed);
    }

    private static List<TreeStatDelta> ComputeStatDeltas(
        IReadOnlyList<TreeStatValue> statsA,
        IReadOnlyList<TreeStatValue> statsB)
    {
        var mapA = statsA.ToDictionary(s => s.Key, StringComparer.Ordinal);
        var mapB = statsB.ToDictionary(s => s.Key, StringComparer.Ordinal);

        var orderedKeys = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in statsA)
        {
            if (seen.Add(s.Key))
                orderedKeys.Add(s.Key);
        }

        foreach (var s in statsB)
        {
            if (seen.Add(s.Key))
                orderedKeys.Add(s.Key);
        }

        var deltas = new List<TreeStatDelta>();
        foreach (var key in orderedKeys)
        {
            mapA.TryGetValue(key, out var a);
            mapB.TryGetValue(key, out var b);
            var valA = a?.Value ?? 0.0;
            var valB = b?.Value ?? 0.0;
            var delta = Math.Round(valB - valA, 2);
            if (Math.Abs(delta) <= 1e-9)
                continue;

            var meta = b ?? a!;
            deltas.Add(new TreeStatDelta(
                Key: key,
                LabelEn: meta.LabelEn,
                LabelZh: meta.LabelZh,
                ValueA: valA,
                ValueB: valB,
                Delta: delta,
                Unit: meta.Unit));
        }

        return deltas;
    }

    private static bool IsPointFree(TreeNode node)
    {
        return node.IsFree || node.IsClassStart || node.IsAscendancyStart || node.Kind == TreeNodeKind.Root;
    }

    private static bool IsOtherClassStart(TreeNode node, int classIndex)
    {
        if (!node.IsClassStart)
            return false;

        for (var i = 0; i < node.ClassStartIndices.Count; i++)
        {
            if (node.ClassStartIndices[i] == classIndex)
                return false;
        }

        return true;
    }

    private static bool IsAdjacentToSet(TreeNode node, HashSet<string> set)
    {
        foreach (var neighborId in node.NeighborIds)
        {
            if (set.Contains(neighborId))
                return true;
        }

        return false;
    }

    private static int ComputePathPointCost(PassiveTreeData tree, IReadOnlyList<string> path)
    {
        int cost = 0;
        foreach (var id in path)
        {
            var node = tree.GetNode(id);
            if (node is not null && !IsPointFree(node))
                cost++;
        }

        return cost;
    }

    private static TreePathPreview Unreachable(
        string targetNodeId,
        TreeAllocationLayer layer,
        bool isAscendancy,
        string reasonEn,
        string reasonZh)
    {
        return new TreePathPreview(
            Reachable: false,
            TargetNodeId: targetNodeId,
            Layer: layer,
            IsAscendancy: isAscendancy,
            NodesToAllocate: [],
            PointCost: 0,
            Reason: reasonEn,
            ReasonZh: reasonZh);
    }
}

public sealed class PassiveTreeHistorySession
{
    private readonly PassiveTreeData _tree;
    private readonly int _maxHistory;
    private readonly LinkedList<TreeBuildSnapshot> _undoStack = new();
    private readonly Stack<TreeBuildSnapshot> _redoStack = new();
    private TreeBuildSnapshot _current;

    public PassiveTreeHistorySession(PassiveTreeData tree, TreeBuildSnapshot initialBuild, int maxHistory = 100)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(initialBuild);

        _tree = tree;
        _maxHistory = Math.Max(1, maxHistory);
        _current = initialBuild.Clone();
    }

    public TreeBuildSnapshot Current => _current.Clone();
    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;
    public int UndoCount => _undoStack.Count;
    public int RedoCount => _redoStack.Count;

    public TreeMutationResult Allocate(
        string targetNodeId,
        TreeAllocationLayer layer = TreeAllocationLayer.Main,
        string? defaultAttribute = null)
    {
        var result = PassiveTreeSimulator.Allocate(_tree, _current, targetNodeId, layer, defaultAttribute);
        if (result.Success && result.AddedNodeIds.Count > 0)
            Commit(result.Build);
        return result;
    }

    public TreeMutationResult Deallocate(string nodeId, bool cascade = false)
    {
        var result = PassiveTreeSimulator.Deallocate(_tree, _current, nodeId, cascade);
        if (result.Success && result.RemovedNodeIds.Count > 0)
            Commit(result.Build);
        return result;
    }

    public TreeMutationResult SetAscendancy(string? ascendancyId)
    {
        var result = PassiveTreeSimulator.SetAscendancy(_tree, _current, ascendancyId);
        if (result.Success && (result.AddedNodeIds.Count > 0 || result.RemovedNodeIds.Count > 0 ||
                               !string.Equals(_current.AscendancyId, result.Build.AscendancyId, StringComparison.OrdinalIgnoreCase)))
        {
            Commit(result.Build);
        }

        return result;
    }

    public TreeMutationResult SetAttributeChoice(string nodeId, string attribute)
    {
        var result = PassiveTreeSimulator.SetAttributeChoice(_tree, _current, nodeId, attribute);
        if (result.Success)
            Commit(result.Build);
        return result;
    }

    public TreeMutationResult SetVariantChoice(string nodeId, int variantIndex)
    {
        var result = PassiveTreeSimulator.SetVariantChoice(_tree, _current, nodeId, variantIndex);
        if (result.Success)
            Commit(result.Build);
        return result;
    }

    public void Replace(TreeBuildSnapshot nextBuild)
    {
        ArgumentNullException.ThrowIfNull(nextBuild);
        Commit(nextBuild);
    }

    public TreeBuildSnapshot? Undo()
    {
        if (_undoStack.Count == 0)
            return null;

        _redoStack.Push(_current.Clone());
        _current = _undoStack.Last!.Value;
        _undoStack.RemoveLast();
        return _current.Clone();
    }

    public TreeBuildSnapshot? Redo()
    {
        if (_redoStack.Count == 0)
            return null;

        PushUndo(_current.Clone());
        _current = _redoStack.Pop();
        return _current.Clone();
    }

    public TreeStatReport Evaluate()
    {
        return PassiveTreeStatAggregator.Evaluate(_tree, _current);
    }

    private void Commit(TreeBuildSnapshot nextBuild)
    {
        PushUndo(_current.Clone());
        _redoStack.Clear();
        _current = nextBuild.Clone();
    }

    private void PushUndo(TreeBuildSnapshot snapshot)
    {
        _undoStack.AddLast(snapshot);
        while (_undoStack.Count > _maxHistory)
            _undoStack.RemoveFirst();
    }
}
