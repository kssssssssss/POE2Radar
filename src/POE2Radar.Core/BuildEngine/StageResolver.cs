namespace POE2Radar.Core.BuildEngine;

public static class StageResolver
{
    public static (BuildStage Active, BuildStage? Next) Resolve(BuildProfile profile, CharacterState character)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(character);

        if (profile.Stages.Count == 0)
            throw new InvalidOperationException($"Build profile '{profile.Id}' does not define any stages.");

        int bestExactIndex = -1;
        int bestExactScore = int.MinValue;
        int bestExactSpan = int.MaxValue;

        for (int i = 0; i < profile.Stages.Count; i++)
        {
            var stage = profile.Stages[i];
            if (character.Level < stage.MinLevel || character.Level > stage.MaxLevel)
                continue;

            int score = ScoreActAndArea(stage, character);
            int span = Math.Max(0, stage.MaxLevel - stage.MinLevel);

            if (bestExactIndex < 0
                || score > bestExactScore
                || (score == bestExactScore && span < bestExactSpan))
            {
                bestExactIndex = i;
                bestExactScore = score;
                bestExactSpan = span;
            }
        }

        if (bestExactIndex >= 0)
            return BuildResult(profile.Stages, bestExactIndex);

        int bestFallbackIndex = -1;
        int bestDistance = int.MaxValue;
        int bestFallbackScore = int.MinValue;
        int bestMinLevel = int.MinValue;

        for (int i = 0; i < profile.Stages.Count; i++)
        {
            var stage = profile.Stages[i];
            if (stage.MinLevel > character.Level)
                continue;

            int distance = Math.Max(0, character.Level - stage.MaxLevel);
            int score = ScoreActAndArea(stage, character);

            if (bestFallbackIndex < 0
                || distance < bestDistance
                || (distance == bestDistance && score > bestFallbackScore)
                || (distance == bestDistance && score == bestFallbackScore && stage.MinLevel > bestMinLevel))
            {
                bestFallbackIndex = i;
                bestDistance = distance;
                bestFallbackScore = score;
                bestMinLevel = stage.MinLevel;
            }
        }

        int resolvedIndex = bestFallbackIndex >= 0 ? bestFallbackIndex : 0;
        return BuildResult(profile.Stages, resolvedIndex);
    }

    private static (BuildStage Active, BuildStage? Next) BuildResult(List<BuildStage> stages, int activeIndex)
    {
        var active = stages[activeIndex];
        var next = activeIndex + 1 < stages.Count ? stages[activeIndex + 1] : null;
        return (active, next);
    }

    private static int ScoreActAndArea(BuildStage stage, CharacterState character)
    {
        int score = 0;

        if (stage.Acts.Count > 0 && stage.Acts.Contains(character.Act))
            score += 40;

        if (!string.IsNullOrWhiteSpace(character.AreaCode) && stage.AreaPrefixes.Count > 0)
        {
            int longestPrefix = 0;
            foreach (var prefix in stage.AreaPrefixes)
            {
                if (string.IsNullOrWhiteSpace(prefix))
                    continue;

                if (character.AreaCode.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    && prefix.Length > longestPrefix)
                {
                    longestPrefix = prefix.Length;
                }
            }

            if (longestPrefix > 0)
                score += 25 + Math.Min(longestPrefix, 15);
        }

        return score;
    }

    /// <summary>
    /// Resolves recommended stage, actually executable stage (validating transition gates for
    /// level, acts, milestones, gems, sockets, attributes, spirit, key passives, and unarmed/weapon
    /// constraints with anti-oscillation fallback), next stage, shortest prep steps, and campaign rewards.
    /// </summary>
    public static StageResolutionResult ResolveDetailed(BuildProfile profile, CharacterState character)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(character);

        var (recommended, nextAfterRec) = Resolve(profile, character);
        var stats = StatCalculator.Compute(profile, character);

        var blockers = EvaluateTransitionBlockers(profile, recommended, character, stats, out var prepSteps);
        BuildStage executable = recommended;
        bool isBlocked = blockers.Count > 0;

        if (isBlocked)
        {
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { recommended.Id };
            var cursor = recommended;
            while (cursor.TransitionGate is { } gate)
            {
                BuildStage? fallback = !string.IsNullOrWhiteSpace(gate.FallbackStageId)
                    ? profile.Stages.FirstOrDefault(s => string.Equals(s.Id, gate.FallbackStageId, StringComparison.OrdinalIgnoreCase))
                    : null;
                if (fallback is null)
                {
                    var idx = profile.Stages.FindIndex(s => string.Equals(s.Id, cursor.Id, StringComparison.OrdinalIgnoreCase));
                    if (idx > 0) fallback = profile.Stages[idx - 1];
                }
                if (fallback is null || !visited.Add(fallback.Id))
                    break;

                executable = fallback;
                var fbBlockers = EvaluateTransitionBlockers(profile, fallback, character, stats, out _);
                if (fbBlockers.Count == 0)
                    break;
                cursor = fallback;
            }
        }
        else if (!string.IsNullOrWhiteSpace(character.LastExecutableStageId)
            && !string.Equals(character.LastExecutableStageId, executable.Id, StringComparison.OrdinalIgnoreCase))
        {
            // Hysteresis: if already executing a valid stage whose level range still covers current level
            // and the candidate switch is only marginal (same act & overlapping level), stay stable unless
            // recommended strictly advances forward.
            var prevStage = profile.Stages.FirstOrDefault(s => string.Equals(s.Id, character.LastExecutableStageId, StringComparison.OrdinalIgnoreCase));
            var prevIdx = prevStage is not null ? profile.Stages.IndexOf(prevStage) : -1;
            var curIdx = profile.Stages.IndexOf(executable);
            if (prevStage is not null && curIdx < prevIdx && character.Level >= prevStage.MinLevel)
            {
                var prevBlockers = EvaluateTransitionBlockers(profile, prevStage, character, stats, out _);
                if (prevBlockers.Count == 0)
                    executable = prevStage;
            }
        }

        var execIdx = profile.Stages.FindIndex(s => string.Equals(s.Id, executable.Id, StringComparison.OrdinalIgnoreCase));
        var nextStage = execIdx >= 0 && execIdx + 1 < profile.Stages.Count
            ? profile.Stages[execIdx + 1]
            : nextAfterRec;

        var rewards = EvaluateCampaignRewards(profile, executable, character, stats);

        return new StageResolutionResult(
            RecommendedStage: recommended,
            ExecutableStage: executable,
            NextStage: nextStage,
            IsBlockedFromRecommended: isBlocked,
            TransitionBlockers: blockers,
            ShortestPrepSteps: prepSteps,
            RewardRecommendations: rewards);
    }

    public static List<BilingualText> EvaluateTransitionBlockers(
        BuildProfile profile,
        BuildStage stage,
        CharacterState character,
        ComputedCharacterStats stats,
        out List<GrowthActionRecommendation> prepSteps)
    {
        var blockers = new List<BilingualText>();
        prepSteps = [];
        var gate = stage.TransitionGate;
        if (gate is null) return blockers;

        if (gate.MinLevel > 0 && character.Level < gate.MinLevel)
        {
            var diff = gate.MinLevel - character.Level;
            blockers.Add(new(
                $"Stage '{stage.Name}' requires Level {gate.MinLevel} (current Lv {character.Level}, short by {diff}).",
                $"阶段「{stage.NameZh}」需要等级 {gate.MinLevel}（当前 {character.Level} 级，差 {diff} 级）。"));
            prepSteps.Add(new GrowthActionRecommendation(
                Id: $"prep_level_{stage.Id}",
                Category: "Level",
                TitleEn: $"Reach Level {gate.MinLevel}",
                TitleZh: $"升至 {gate.MinLevel} 级",
                PrerequisiteZh: $"当前 {character.Level} 级",
                ReasonZh: $"满足「{stage.NameZh}」转型等级门槛",
                BenefitZh: $"解锁阶段核心技能与装备检查点",
                CostZh: $"需补 {diff} 级经验",
                AlternativeZh: "先维持当前过渡阶段推图升级",
                CompletionEvidenceZh: $"角色等级 >= {gate.MinLevel}",
                SkipConditionZh: "等级已达标时跳过",
                Status: "Recommended"));
        }

        if (gate.RequiredActs.Count > 0 && !gate.RequiredActs.Contains(character.Act))
        {
            blockers.Add(new(
                $"Stage '{stage.Name}' expects Act {string.Join("/", gate.RequiredActs)} (currently Act {character.Act}).",
                $"阶段「{stage.NameZh}」需进入第 {string.Join("/", gate.RequiredActs)} 章（当前第 {character.Act} 章）。"));
        }

        foreach (var ms in gate.RequiredMilestones)
        {
            if (string.IsNullOrWhiteSpace(ms)) continue;
            if (!character.CompletedMilestones.Contains(ms))
            {
                blockers.Add(new(
                    $"Missing quest milestone '{ms}' required for '{stage.Name}'.",
                    $"缺少进入「{stage.NameZh}」所需的任务里程碑「{ms}」。"));
                prepSteps.Add(new GrowthActionRecommendation(
                    Id: $"prep_milestone_{ms}",
                    Category: "Quest",
                    TitleEn: $"Complete milestone {ms}",
                    TitleZh: $"完成任务节点 {ms}",
                    PrerequisiteZh: $"位于对应章节区域",
                    ReasonZh: $"解锁「{stage.NameZh}」必需条件",
                    BenefitZh: "满足阶段转型前置",
                    CostZh: "一次主线或支线遭遇",
                    AlternativeZh: "继续使用当前过渡方案推进主线",
                    CompletionEvidenceZh: $"CompletedMilestones 包含 {ms}",
                    SkipConditionZh: "已完成该里程碑时跳过",
                    Status: "Recommended"));
            }
        }

        var ownedGemsUnknown = character.KnownMissingFields.Contains("OwnedGems");
        var ownedMap = character.OwnedGems
            .Where(g => g.Enabled && !string.IsNullOrWhiteSpace(g.GemId))
            .GroupBy(g => g.GemId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var itemGrantedSkillSet = new HashSet<string>(
            character.EquippedItems.Values.SelectMany(i => i.GrantedSkillIds).Where(id => !string.IsNullOrWhiteSpace(id)),
            StringComparer.OrdinalIgnoreCase);

        if (!ownedGemsUnknown)
        {
            foreach (var gemId in gate.RequiredGemIds)
            {
                if (string.IsNullOrWhiteSpace(gemId)) continue;
                var spec = profile.FindGem(gemId);
                var zh = spec is not null && !string.IsNullOrWhiteSpace(spec.NameZh) ? spec.NameZh : gemId;
                var hasItemGrant = itemGrantedSkillSet.Contains(gemId);
                if (!ownedMap.TryGetValue(gemId, out var owned) && !hasItemGrant)
                {
                    blockers.Add(new(
                        $"Missing required gem '{spec?.Name ?? gemId}' for stage '{stage.Name}'.",
                        $"缺少进入「{stage.NameZh}」所需核心宝石「{zh}」。"));
                    prepSteps.Add(new GrowthActionRecommendation(
                        Id: $"prep_gem_{gemId}",
                        Category: "Gem",
                        TitleEn: $"Acquire gem {spec?.Name ?? gemId}",
                        TitleZh: $"获取并切割宝石「{zh}」",
                        PrerequisiteZh: $"等级 >= {spec?.UnlockLevel ?? 1}",
                        ReasonZh: $"「{stage.NameZh}」核心输出/联动组件缺失",
                        BenefitZh: "解锁阶段核心循环与技能联动",
                        CostZh: "1 颗对应等级未切割技能石",
                        AlternativeZh: "保留上一阶段过渡技能",
                        CompletionEvidenceZh: $"OwnedGems 包含启用的 {gemId}",
                        SkipConditionZh: "已拥有并启用时跳过",
                        Status: "Recommended"));
                }
                else if (owned is not null && gate.RequiredMinSockets > 0 && owned.Sockets < gate.RequiredMinSockets)
                {
                    blockers.Add(new(
                        $"Gem '{spec?.Name ?? gemId}' has {owned.Sockets} socket(s), below required {gate.RequiredMinSockets}.",
                        $"宝石「{zh}」当前仅 {owned.Sockets} 孔，低于阶段所需 {gate.RequiredMinSockets} 孔。"));
                    prepSteps.Add(new GrowthActionRecommendation(
                        Id: $"prep_socket_{gemId}",
                        Category: "Socket",
                        TitleEn: $"Add sockets to {spec?.Name ?? gemId}",
                        TitleZh: $"为「{zh}」扩孔至 {gate.RequiredMinSockets} 孔",
                        PrerequisiteZh: "拥有低阶工匠石",
                        ReasonZh: $"当前辅助孔位不足（{owned.Sockets}/{gate.RequiredMinSockets}）",
                        BenefitZh: "补齐关键辅助宝石连接",
                        CostZh: "1 颗低阶工匠石",
                        AlternativeZh: "先用现有孔位保留高优先辅助",
                        CompletionEvidenceZh: $"{gemId}.Sockets >= {gate.RequiredMinSockets}",
                        SkipConditionZh: "孔位已达标时跳过",
                        Status: "Recommended"));
                }
            }
        }

        var itemsUnknown = character.KnownMissingFields.Contains("EquippedItems");
        var attrSf = stats.Attributes.Shortfall(gate.RequiredAttributes);
        if (!itemsUnknown && !attrSf.IsZero)
        {
            blockers.Add(new(
                $"Attributes below gate for '{stage.Name}' (short STR:{attrSf.Strength} DEX:{attrSf.Dexterity} INT:{attrSf.Intelligence}).",
                $"属性未达「{stage.NameZh}」要求（缺 力:{attrSf.Strength} 敏:{attrSf.Dexterity} 智:{attrSf.Intelligence}）。"));
            prepSteps.Add(new GrowthActionRecommendation(
                Id: $"prep_attr_{stage.Id}",
                Category: "Attribute",
                TitleEn: "Fill attribute shortfall via passive choices or jewelry",
                TitleZh: "通过属性天赋点或饰品补足属性缺口",
                PrerequisiteZh: "剩余天赋点或带属性词缀的戒指/项链",
                ReasonZh: $"当前缺 力:{attrSf.Strength} 敏:{attrSf.Dexterity} 智:{attrSf.Intelligence}",
                BenefitZh: "解锁阶段宝石与装备需求",
                CostZh: "1~2 点属性点或更换饰品",
                AlternativeZh: "暂缓升级高需求辅助宝石",
                CompletionEvidenceZh: "属性需求全部满足",
                SkipConditionZh: "属性已满足时跳过",
                Status: "Recommended"));
        }

        if (!itemsUnknown && gate.RequiredSpirit > 0 && stats.SpiritMax < gate.RequiredSpirit)
        {
            blockers.Add(new(
                $"Max Spirit {stats.SpiritMax} is below required {gate.RequiredSpirit} for '{stage.Name}'.",
                $"精魂上限 {stats.SpiritMax} 低于「{stage.NameZh}」所需 {gate.RequiredSpirit}。"));
            prepSteps.Add(new GrowthActionRecommendation(
                Id: $"prep_spirit_{stage.Id}",
                Category: "Spirit",
                TitleEn: $"Increase Spirit to {gate.RequiredSpirit} (Sceptre or Freythorn boss)",
                TitleZh: $"将精魂上限提升至 {gate.RequiredSpirit}（装备短杖或击杀迷雾之王 +30 精魂）",
                PrerequisiteZh: $"当前精魂上限 {stats.SpiritMax}",
                ReasonZh: $"精魂不足 {gate.RequiredSpirit} 无法启用阶段所需常驻光环/召唤物",
                BenefitZh: "解锁或扩容常驻召唤物数量",
                CostZh: "装备带精魂短杖/胸甲/项链，或完成迷雾之王支线",
                AlternativeZh: "暂留上一过渡阶段使用直伤或少量召唤物",
                CompletionEvidenceZh: $"SpiritMax >= {gate.RequiredSpirit}",
                SkipConditionZh: "精魂已达标时跳过",
                Status: "Recommended"));
        }

        var allocatedSet = new HashSet<string>(character.AllocatedPassiveIds.Concat(character.AllocatedAscendancyIds), StringComparer.OrdinalIgnoreCase);
        foreach (var pid in gate.RequiredPassiveIds)
        {
            if (string.IsNullOrWhiteSpace(pid) || allocatedSet.Contains(pid)) continue;
            var node = profile.FindNode(pid);
            var pZh = node is not null && !string.IsNullOrWhiteSpace(node.NameZh) ? node.NameZh : pid;
            blockers.Add(new(
                $"Key passive '{node?.Name ?? pid}' must be allocated before transitioning to '{stage.Name}'.",
                $"必须先点亮关键天赋「{pZh}」才能转型至「{stage.NameZh}」。"));
            prepSteps.Add(new GrowthActionRecommendation(
                Id: $"prep_passive_{pid}",
                Category: "Passive",
                TitleEn: $"Allocate passive {node?.Name ?? pid}",
                TitleZh: $"沿连通路径点亮关键天赋「{pZh}」",
                PrerequisiteZh: "满足连通路径所需天赋点数",
                ReasonZh: $"未点亮「{pZh}」时必须保留上一阶段武器过渡方案",
                BenefitZh: $"激活「{stage.NameZh}」核心流派机制",
                CostZh: "连通路径所需普通天赋点",
                AlternativeZh: "点亮前继续使用有武器过渡阶段",
                CompletionEvidenceZh: $"AllocatedPassiveIds 包含 {pid}",
                SkipConditionZh: "该天赋已点亮时跳过",
                Status: "Recommended"));
        }

        if (gate.RequireUnarmed && gate.RequireUnarmedViabilityCheck && blockers.Count == 0)
        {
            // Verify on a cloned CharacterState with empty hands that unarmed stats are viable and legal!
            var unarmedClone = character.Clone();
            unarmedClone.EquippedItems.Remove(EquipmentSlot.MainHand);
            unarmedClone.EquippedItems.Remove(EquipmentSlot.OffHand);
            var unarmedStats = StatCalculator.Compute(profile, unarmedClone);
            var unarmedIssues = RequirementChecker.CheckEquippedItems(profile, unarmedClone, unarmedStats);
            if (unarmedIssues.Count > 0)
            {
                blockers.Add(new(
                    $"Unarmed transition breaks {unarmedIssues.Count} equipment requirement(s) after removing weapons.",
                    $"卸下武器进入空手状态会破坏 {unarmedIssues.Count} 项装备需求，请先补足属性。"));
            }
            else if (unarmedStats.EstimatedDps < stats.EstimatedDps * 0.75)
            {
                blockers.Add(new(
                    $"Unarmed DPS ({unarmedStats.EstimatedDps:F1}) is still >25% below current armed setup ({stats.EstimatedDps:F1}); add armor Evasion/ES first.",
                    $"克隆测算空手输出（{unarmedStats.EstimatedDps:F1}）仍显著低于当前持武（{stats.EstimatedDps:F1}），建议先补护甲闪避/护盾再转型。"));
            }
        }

        return blockers;
    }

    private static List<GrowthActionRecommendation> EvaluateCampaignRewards(
        BuildProfile profile,
        BuildStage stage,
        CharacterState character,
        ComputedCharacterStats stats)
    {
        var list = new List<GrowthActionRecommendation>();
        bool milestonesUnknown = character.KnownMissingFields.Contains("CompletedMilestones");

        foreach (var r in profile.CampaignRewards)
        {
            if (r.Act > character.Act + 1) continue;

            if (!string.IsNullOrWhiteSpace(r.MilestoneKey) && character.CompletedMilestones.Contains(r.MilestoneKey))
            {
                list.Add(new GrowthActionRecommendation(
                    Id: r.Id, Category: "Reward", TitleEn: r.Title, TitleZh: r.TitleZh,
                    PrerequisiteZh: $"第 {r.Act} 章 ({r.AreaCode})",
                    ReasonZh: "已获得该确定性奖励",
                    BenefitZh: FormatRewardBenefit(r),
                    CostZh: "无",
                    AlternativeZh: "无需重复获取",
                    CompletionEvidenceZh: $"里程碑 {r.MilestoneKey} 已完成",
                    SkipConditionZh: "已获得，自动跳过",
                    Status: "SkippedAlreadyObtained"));
                continue;
            }

            bool fillsGap = r.Category switch
            {
                "ColdRes" => stats.ColdRes < stage.TargetColdRes,
                "Spirit" => stats.SpiritMax < 30 || stats.SpiritRemaining < 30,
                "PassivePoints" => true,
                "MaxLife" => stats.MaxLife < stage.TargetLife,
                _ => r.Act <= character.Act,
            };

            var status = milestonesUnknown
                ? "UnknownMilestoneStatus"
                : fillsGap ? "Recommended" : "OptionalSkip";

            list.Add(new GrowthActionRecommendation(
                Id: r.Id,
                Category: "Reward",
                TitleEn: r.Title,
                TitleZh: r.TitleZh,
                PrerequisiteZh: $"第 {r.Act} 章区域 {r.AreaCode}",
                ReasonZh: milestonesUnknown
                    ? "缺少任务完成记录（未知状态，不得假定已完成）"
                    : fillsGap ? $"补足当前阶段缺口（{r.Category}）" : "当前指标已满足阶段目标，可按需跳过",
                BenefitZh: FormatRewardBenefit(r),
                CostZh: $"前往 {r.AreaCode} 完成确定性事件/首领",
                AlternativeZh: "通过商店或掉落装备弥补同等属性",
                CompletionEvidenceZh: $"里程碑 {r.MilestoneKey} 标记完成",
                SkipConditionZh: string.IsNullOrWhiteSpace(r.SkipWhenZh) ? "已获得或同类属性已溢出时可跳过" : r.SkipWhenZh,
                Status: status));
        }

        return list;
    }

    private static string FormatRewardBenefit(CampaignRewardSpec r)
    {
        var parts = new List<string>();
        if (r.RewardStats.ColdRes > 0) parts.Add($"+{r.RewardStats.ColdRes:F0}% 永久冰抗");
        if (r.RewardStats.FireRes > 0) parts.Add($"+{r.RewardStats.FireRes:F0}% 永久火抗");
        if (r.RewardStats.LightningRes > 0) parts.Add($"+{r.RewardStats.LightningRes:F0}% 永久电抗");
        if (r.RewardStats.Life > 0) parts.Add($"+{r.RewardStats.Life:F0} 永久最大生命");
        if (r.GrantedSpirit > 0) parts.Add($"+{r.GrantedSpirit} 永久精魂");
        if (r.GrantedPassivePoints > 0) parts.Add($"+{r.GrantedPassivePoints} 天赋点");
        return parts.Count > 0 ? string.Join("，", parts) : r.TitleZh;
    }
}

public sealed record GrowthActionRecommendation(
    string Id,
    string Category,
    string TitleEn,
    string TitleZh,
    string PrerequisiteZh,
    string ReasonZh,
    string BenefitZh,
    string CostZh,
    string AlternativeZh,
    string CompletionEvidenceZh,
    string SkipConditionZh,
    string Status);

public sealed record StageResolutionResult(
    BuildStage RecommendedStage,
    BuildStage ExecutableStage,
    BuildStage? NextStage,
    bool IsBlockedFromRecommended,
    IReadOnlyList<BilingualText> TransitionBlockers,
    IReadOnlyList<GrowthActionRecommendation> ShortestPrepSteps,
    IReadOnlyList<GrowthActionRecommendation> RewardRecommendations);
