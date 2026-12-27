namespace POE2Radar.Core.BuildEngine;

public sealed class BuildAdvisor
{
    public BuildAdjustmentPlan Evaluate(
        BuildProfile profile,
        CharacterState character,
        BuildAdjustmentPlan? previousPlan = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(character);

        var snapshot = character.Clone();

        var (activeStage, nextStage) = StageResolver.Resolve(profile, snapshot);
        var stats = StatCalculator.Compute(profile, snapshot);
        var (availableNow, nextToAcquire, deferred) = RequirementChecker.EvaluateStageGems(
            profile, activeStage, snapshot, stats);

        var ownedMap = new Dictionary<string, OwnedGemState>(StringComparer.OrdinalIgnoreCase);
        foreach (var owned in snapshot.OwnedGems)
        {
            if (!string.IsNullOrWhiteSpace(owned.GemId))
                ownedMap[owned.GemId] = owned;
        }

        var availableIds = new HashSet<string>(
            availableNow.Where(g => g.MeetsAll).Select(g => g.GemId),
            StringComparer.OrdinalIgnoreCase);

        var activeClearSkills = new List<string>();
        var activeBossSkills = new List<string>();
        var activeSpiritSkills = new List<string>();

        foreach (var setup in activeStage.SkillSetups.OrderBy(s => s.Priority))
        {
            if (!ownedMap.TryGetValue(setup.SkillId, out var owned) || !owned.Enabled)
                continue;
            if (!availableIds.Contains(setup.SkillId))
                continue;

            var isClearSkill = !setup.BossOnly && setup.Purpose != GemRole.Boss;
            if (isClearSkill && !activeClearSkills.Contains(setup.SkillId, StringComparer.OrdinalIgnoreCase))
                activeClearSkills.Add(setup.SkillId);

            var isBossSkill = setup.BossOnly
                || setup.Purpose is GemRole.Clear or GemRole.Boss or GemRole.Offense or GemRole.Utility;
            if (isBossSkill && !activeBossSkills.Contains(setup.SkillId, StringComparer.OrdinalIgnoreCase))
                activeBossSkills.Add(setup.SkillId);
        }

        var spiritOrder = snapshot.Goal == BuildGoal.Survival && activeStage.SpiritOrderSurvival.Count > 0
            ? activeStage.SpiritOrderSurvival
            : activeStage.SpiritOrderDefault;

        foreach (var spiritId in spiritOrder)
        {
            if (!ownedMap.TryGetValue(spiritId, out var ownedSpirit) || !ownedSpirit.Enabled)
                continue;
            if (!availableIds.Contains(spiritId))
                continue;

            if (!activeSpiritSkills.Contains(spiritId, StringComparer.OrdinalIgnoreCase))
                activeSpiritSkills.Add(spiritId);
        }

        foreach (var report in availableNow.Where(g => g.Kind == GemKind.Spirit && g.MeetsAll))
        {
            if (!ownedMap.TryGetValue(report.GemId, out var ownedSpirit) || !ownedSpirit.Enabled)
                continue;
            if (!activeSpiritSkills.Contains(report.GemId, StringComparer.OrdinalIgnoreCase))
                activeSpiritSkills.Add(report.GemId);
        }

        var orderedPassiveTargets = BuildOrderedPassiveTargets(activeStage, snapshot.Goal);
        var stageTargetSet = new HashSet<string>(orderedPassiveTargets, StringComparer.OrdinalIgnoreCase);
        var allocatedNormal = new HashSet<string>(snapshot.AllocatedPassiveIds, StringComparer.OrdinalIgnoreCase);

        var nextPassivePlans = new List<PassivePathPlan>();
        foreach (var targetId in orderedPassiveTargets)
        {
            if (allocatedNormal.Contains(targetId))
                continue;

            nextPassivePlans.Add(PassiveTreeEngine.FindShortestPathToTarget(profile, snapshot, targetId));
        }

        var allocatedAsc = new HashSet<string>(snapshot.AllocatedAscendancyIds, StringComparer.OrdinalIgnoreCase);
        var nextAscendancyPlans = new List<PassivePathPlan>();
        foreach (var targetId in activeStage.AscendancyTargets.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (allocatedAsc.Contains(targetId))
                continue;

            nextAscendancyPlans.Add(PassiveTreeEngine.FindShortestPathToTarget(profile, snapshot, targetId));
        }

        var safeRespecCandidates = PassiveTreeEngine.FindSafeRespecLeafCandidates(profile, snapshot);

        var warnings = new List<BilingualText>();
        var pendingVerification = new List<BilingualText>();

        warnings.AddRange(RequirementChecker.CheckEquippedItems(profile, snapshot, stats));
        warnings.AddRange(RequirementChecker.CheckOwnedGems(profile, snapshot, stats));

        var treeIssues = PassiveTreeEngine.ValidateAllocation(profile, snapshot);
        warnings.AddRange(treeIssues);

        if (stats.SpiritUsed > stats.SpiritMax)
        {
            warnings.Add(new BilingualText(
                $"Enabled Spirit skills reserve {stats.SpiritUsed} Spirit, exceeding maximum {stats.SpiritMax}.",
                $"已启用的精魂技能共占用 {stats.SpiritUsed} 点精魂，超过上限 {stats.SpiritMax}。"));
        }

        foreach (var owned in snapshot.OwnedGems)
        {
            var gemSpec = profile.FindGem(owned.GemId);
            if (gemSpec is null)
            {
                pendingVerification.Add(new BilingualText(
                    $"Owned gem '{owned.GemId}' is not defined in profile '{profile.Id}'; verify requirements manually.",
                    $"已拥有的宝石“{owned.GemId}”未在流派配置“{profile.Id}”中定义，请手动核对其需求。"));
                continue;
            }

            if (gemSpec.MaxRecommendedLevel.HasValue
                && owned.Level >= gemSpec.MaxRecommendedLevel.Value
                && !string.IsNullOrWhiteSpace(gemSpec.StopLevelingNote))
            {
                warnings.Add(new BilingualText(
                    $"{gemSpec.Name} (Lv {owned.Level}): {gemSpec.StopLevelingNote}",
                    $"{gemSpec.NameZh}（{owned.Level} 级）：{(string.IsNullOrWhiteSpace(gemSpec.StopLevelingNoteZh) ? gemSpec.StopLevelingNote : gemSpec.StopLevelingNoteZh)}"));
            }
        }

        if (profile.PrimaryWeaponTypes.Count > 0
            && snapshot.EquippedItems.TryGetValue(EquipmentSlot.MainHand, out var mainHand)
            && !string.IsNullOrWhiteSpace(mainHand.ItemType)
            && !profile.PrimaryWeaponTypes.Any(w => string.Equals(w, mainHand.ItemType, StringComparison.OrdinalIgnoreCase)))
        {
            var expectedWeapons = string.Join(", ", profile.PrimaryWeaponTypes);
            warnings.Add(new BilingualText(
                $"Equipped MainHand '{mainHand.Name}' ({mainHand.ItemType}) does not match profile primary weapon types ({expectedWeapons}).",
                $"当前主手装备“{(string.IsNullOrWhiteSpace(mainHand.NameZh) ? mainHand.Name : mainHand.NameZh)}”（{mainHand.ItemType}）与流派主武器类型（{expectedWeapons}）不匹配。"));
        }

        if (!profile.PassiveTree.TreeVerified)
        {
            pendingVerification.Add(new BilingualText(
                $"Passive tree connectivity for '{profile.Name}' is unverified; verify edges in-game before allocating or respeccing points.",
                $"流派“{(string.IsNullOrWhiteSpace(profile.NameZh) ? profile.Name : profile.NameZh)}”的天赋树连接尚未验证，点亮或洗点前请在游戏内核对路径。"));
        }

        var unverifiedTargets = nextPassivePlans.Concat(nextAscendancyPlans)
            .Where(p => !p.Verified)
            .ToList();
        if (unverifiedTargets.Count > 0)
        {
            var namesEn = string.Join(", ", unverifiedTargets.Select(p => string.IsNullOrWhiteSpace(p.TargetName) ? p.TargetNodeId : p.TargetName));
            var namesZh = string.Join("、", unverifiedTargets.Select(p => string.IsNullOrWhiteSpace(p.TargetNameZh) ? p.TargetName : p.TargetNameZh));
            pendingVerification.Add(new BilingualText(
                $"Unverified passive targets ({namesEn}): check exact in-game pathing and attribute costs.",
                $"待核对的天赋目标（{namesZh}）：请在游戏内确认实际连线与属性需求。"));
        }

        if (snapshot.EquippedItems.Count == 0)
        {
            pendingVerification.Add(new BilingualText(
                "No equipment items are imported yet; DPS, EHP, resistances, and item attribute checks are baseline estimates until gear is added.",
                "尚未导入任何装备数据；在补充装备前，DPS、有效生命、抗性与装备属性校验仅为基础估算。"));
        }

        var statGaps = new List<BilingualText>();
        var gearRecommendations = new List<BilingualText>();
        EvaluateStatGapsAndGearCheckpoints(activeStage, snapshot, stats, statGaps, gearRecommendations);

        var diff = BuildPlanDiff(
            profile,
            activeStage,
            snapshot,
            stats,
            ownedMap,
            spiritOrder,
            stageTargetSet,
            availableNow,
            nextPassivePlans,
            nextAscendancyPlans,
            safeRespecCandidates,
            statGaps,
            previousPlan);

        return new BuildAdjustmentPlan
        {
            PlanVersion = previousPlan is null ? 1 : previousPlan.PlanVersion + 1,
            GeneratedAtUtc = DateTimeOffset.UtcNow,
            ProfileId = profile.Id,
            ProfileName = profile.Name,
            ProfileNameZh = profile.NameZh,
            CharacterName = snapshot.Name,
            Level = snapshot.Level,
            Act = snapshot.Act,
            Goal = snapshot.Goal,
            ActiveStageId = activeStage.Id,
            ActiveStageName = activeStage.Name,
            ActiveStageNameZh = activeStage.NameZh,
            NextStageName = nextStage?.Name ?? "",
            NextStageNameZh = nextStage?.NameZh ?? "",
            Stats = stats,
            AvailableNow = availableNow,
            NextToAcquire = nextToAcquire,
            Deferred = deferred,
            ActiveClearSkills = activeClearSkills,
            ActiveBossSkills = activeBossSkills,
            ActiveSpiritSkills = activeSpiritSkills,
            NextPassivePlans = nextPassivePlans,
            NextAscendancyPlans = nextAscendancyPlans,
            SafeRespecCandidates = safeRespecCandidates,
            GearRecommendations = DeduplicateBilingual(gearRecommendations),
            PlaystyleTips = [.. activeStage.PlaystyleTips],
            PendingVerification = DeduplicateBilingual(pendingVerification),
            Diff = diff,
            Warnings = DeduplicateBilingual(warnings)
        };
    }

    private static List<string> BuildOrderedPassiveTargets(BuildStage stage, BuildGoal goal)
    {
        var ordered = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (goal == BuildGoal.Survival)
        {
            foreach (var id in stage.SurvivalPriorityPassives)
            {
                if (!string.IsNullOrWhiteSpace(id) && seen.Add(id))
                    ordered.Add(id);
            }
        }

        foreach (var id in stage.PassiveTargets)
        {
            if (!string.IsNullOrWhiteSpace(id) && seen.Add(id))
                ordered.Add(id);
        }

        return ordered;
    }

    private static void EvaluateStatGapsAndGearCheckpoints(
        BuildStage activeStage,
        CharacterState snapshot,
        ComputedCharacterStats stats,
        List<BilingualText> statGaps,
        List<BilingualText> gearRecommendations)
    {
        CheckResistanceGap("Fire", "火焰", stats.FireRes, activeStage.TargetFireRes, statGaps, gearRecommendations);
        CheckResistanceGap("Cold", "冰霜", stats.ColdRes, activeStage.TargetColdRes, statGaps, gearRecommendations);
        CheckResistanceGap("Lightning", "闪电", stats.LightningRes, activeStage.TargetLightningRes, statGaps, gearRecommendations);

        if (activeStage.TargetLife > 0 && stats.MaxLife < activeStage.TargetLife)
        {
            var lifeGap = activeStage.TargetLife - stats.MaxLife;
            var msg = new BilingualText(
                $"Life below stage target: {stats.MaxLife:F0} / {activeStage.TargetLife} (short by {lifeGap:F0}).",
                $"生命低于当前阶段目标：{stats.MaxLife:F0} / {activeStage.TargetLife}（缺少 {lifeGap:F0}）。");
            statGaps.Add(msg);
            gearRecommendations.Add(new BilingualText(
                $"Prioritize flat Maximum Life on armour, rings, and belt until reaching at least {activeStage.TargetLife} Life.",
                $"优先在护甲、戒指与腰带上补充最大生命，尽快达到 {activeStage.TargetLife} 生命目标。"));
        }

        var flaskLevelThreshold = Math.Max(1, snapshot.Level - 8);
        var checkedLifeFlask = false;
        var checkedManaFlask = false;

        foreach (var cp in activeStage.GearCheckpoints)
        {
            if (snapshot.Level < cp.MinLevel)
                continue;

            var noteEn = string.IsNullOrWhiteSpace(cp.Notes) ? $"Check {cp.Slot} upgrade." : cp.Notes;
            var noteZh = string.IsNullOrWhiteSpace(cp.NotesZh) ? noteEn : cp.NotesZh;

            if (cp.Slot == EquipmentSlot.LifeFlask)
            {
                checkedLifeFlask = true;
                if (snapshot.LifeFlaskLevel < flaskLevelThreshold)
                {
                    gearRecommendations.Add(new BilingualText(
                        $"Life Flask is outdated (Lv {snapshot.LifeFlaskLevel} at character Lv {snapshot.Level}). {noteEn}",
                        $"生命药瓶等级偏低（当前 {snapshot.LifeFlaskLevel} 级，角色 {snapshot.Level} 级）。{noteZh}"));
                }
                continue;
            }

            if (cp.Slot == EquipmentSlot.ManaFlask)
            {
                checkedManaFlask = true;
                if (snapshot.ManaFlaskLevel < flaskLevelThreshold)
                {
                    gearRecommendations.Add(new BilingualText(
                        $"Mana Flask is outdated (Lv {snapshot.ManaFlaskLevel} at character Lv {snapshot.Level}). {noteEn}",
                        $"魔力药瓶等级偏低（当前 {snapshot.ManaFlaskLevel} 级，角色 {snapshot.Level} 级）。{noteZh}"));
                }
                continue;
            }

            if (!snapshot.EquippedItems.TryGetValue(cp.Slot, out var equipped))
            {
                gearRecommendations.Add(new BilingualText(
                    $"[{cp.Slot}] Missing equipped item for checkpoint (target iLvl {cp.ItemLevelTarget}): {noteEn}",
                    $"[{LocalizeSlot(cp.Slot)}] 尚未装备该部位（目标物等 {cp.ItemLevelTarget}）：{noteZh}"));
                continue;
            }

            if (cp.ItemLevelTarget > 0 && equipped.ItemLevel < cp.ItemLevelTarget)
            {
                gearRecommendations.Add(new BilingualText(
                    $"[{cp.Slot}] Upgrade checkpoint: current iLvl {equipped.ItemLevel} < target iLvl {cp.ItemLevelTarget}. {noteEn}",
                    $"[{LocalizeSlot(cp.Slot)}] 换装检查点：当前物品等级 {equipped.ItemLevel} 低于目标 {cp.ItemLevelTarget}。{noteZh}"));
            }
            else if (cp.Slot == EquipmentSlot.Boots
                && cp.PriorityStats.Any(s => string.Equals(s, "MovementSpeedPct", StringComparison.OrdinalIgnoreCase))
                && equipped.Stats.MovementSpeedPct <= 0)
            {
                gearRecommendations.Add(new BilingualText(
                    $"[Boots] Current boots have 0% Movement Speed. {noteEn}",
                    $"[鞋子] 当前鞋子没有移动速度词缀。{noteZh}"));
            }
        }

        if (!checkedLifeFlask && snapshot.Level >= 12 && snapshot.LifeFlaskLevel < flaskLevelThreshold)
        {
            gearRecommendations.Add(new BilingualText(
                $"Upgrade Life Flask: currently Lv {snapshot.LifeFlaskLevel} (more than 8 levels behind character Lv {snapshot.Level}).",
                $"建议升级生命药瓶：当前仅 {snapshot.LifeFlaskLevel} 级（落后角色 {snapshot.Level} 级超过 8 级）。"));
        }

        if (!checkedManaFlask && snapshot.Level >= 12 && snapshot.ManaFlaskLevel < flaskLevelThreshold)
        {
            gearRecommendations.Add(new BilingualText(
                $"Upgrade Mana Flask: currently Lv {snapshot.ManaFlaskLevel} (more than 8 levels behind character Lv {snapshot.Level}).",
                $"建议升级魔力药瓶：当前仅 {snapshot.ManaFlaskLevel} 级（落后角色 {snapshot.Level} 级超过 8 级）。"));
        }
    }

    private static void CheckResistanceGap(
        string elementEn,
        string elementZh,
        double currentRes,
        int targetRes,
        List<BilingualText> statGaps,
        List<BilingualText> gearRecommendations)
    {
        if (targetRes <= 0 || currentRes >= targetRes)
            return;

        var gap = targetRes - currentRes;
        statGaps.Add(new BilingualText(
            $"{elementEn} Resistance below stage target: {currentRes:F0}% / {targetRes}% (short by {gap:F0}%).",
            $"{elementZh}抗性低于阶段目标：{currentRes:F0}% / {targetRes}%（缺少 {gap:F0}%）。"));

        gearRecommendations.Add(new BilingualText(
            $"Add +{gap:F0}% {elementEn} Resistance via rings, belt, boots, or runes to reach {targetRes}%.",
            $"通过戒指、腰带、鞋子或符文补足 +{gap:F0}% {elementZh}抗性，达到 {targetRes}% 目标。"));
    }

    private static BuildDiff BuildPlanDiff(
        BuildProfile profile,
        BuildStage activeStage,
        CharacterState snapshot,
        ComputedCharacterStats stats,
        Dictionary<string, OwnedGemState> ownedMap,
        List<string> spiritOrder,
        HashSet<string> stageTargetSet,
        List<GemRequirementReport> availableNow,
        List<PassivePathPlan> nextPassivePlans,
        List<PassivePathPlan> nextAscendancyPlans,
        List<string> safeRespecCandidates,
        List<BilingualText> statGaps,
        BuildAdjustmentPlan? previousPlan)
    {
        var missingSkills = new List<string>();
        foreach (var setup in activeStage.SkillSetups.OrderBy(s => s.Priority))
        {
            if (setup.Required && !ownedMap.ContainsKey(setup.SkillId))
                missingSkills.Add(setup.SkillId);
        }

        foreach (var spiritId in spiritOrder)
        {
            if (ownedMap.ContainsKey(spiritId) || missingSkills.Contains(spiritId, StringComparer.OrdinalIgnoreCase))
                continue;

            var spec = profile.FindGem(spiritId);
            if (spec is not null && spec.UnlockLevel <= snapshot.Level)
                missingSkills.Add(spiritId);
        }

        var stageSkillIds = new HashSet<string>(
            activeStage.SkillSetups.Select(s => s.SkillId)
                .Concat(activeStage.SpiritOrderDefault)
                .Concat(activeStage.SpiritOrderSurvival),
            StringComparer.OrdinalIgnoreCase);

        var extraSkills = new List<string>();
        foreach (var owned in snapshot.OwnedGems)
        {
            if (string.IsNullOrWhiteSpace(owned.GemId))
                continue;

            var spec = profile.FindGem(owned.GemId);
            if (spec is not null && spec.Kind == GemKind.Support)
                continue;

            if (!stageSkillIds.Contains(owned.GemId)
                && !extraSkills.Contains(owned.GemId, StringComparer.OrdinalIgnoreCase))
            {
                extraSkills.Add(owned.GemId);
            }
        }

        var missingSupportsBySkill = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var setup in activeStage.SkillSetups)
        {
            if (!ownedMap.TryGetValue(setup.SkillId, out var owned))
                continue;

            var linked = new HashSet<string>(owned.LinkedSupportIds, StringComparer.OrdinalIgnoreCase);
            var missing = setup.SupportOrder
                .Where(supportId => !linked.Contains(supportId))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (missing.Count > 0)
                missingSupportsBySkill[setup.SkillId] = missing;
        }

        var passiveNodesToAdd = ComputePassiveNodesToAdd(profile, nextPassivePlans, snapshot.AvailablePassivePoints);
        var passiveNodesToRemove = ComputePassiveNodesToRemove(
            profile, snapshot, nextPassivePlans, safeRespecCandidates, stageTargetSet);

        var ascendancyNodesToAdd = nextAscendancyPlans
            .FirstOrDefault(p => p.Reachable && p.NodesToAllocate.Count > 0)?
            .NodesToAllocate
            .ToList() ?? [];

        var changesSincePrevious = previousPlan is null
            ? new List<BilingualText>()
            : ComputeChangesSincePreviousPlan(previousPlan, activeStage, snapshot, stats, availableNow, missingSkills);

        return new BuildDiff
        {
            MissingSkills = missingSkills,
            ExtraSkills = extraSkills,
            MissingSupportsBySkill = missingSupportsBySkill,
            PassiveNodesToAdd = passiveNodesToAdd,
            PassiveNodesToRemove = passiveNodesToRemove,
            AscendancyNodesToAdd = ascendancyNodesToAdd,
            StatGaps = statGaps,
            ChangesSincePreviousPlan = changesSincePrevious
        };
    }

    private static List<string> ComputePassiveNodesToAdd(
        BuildProfile profile,
        List<PassivePathPlan> nextPassivePlans,
        int availablePoints)
    {
        var reachablePlans = nextPassivePlans
            .Where(p => p.Reachable && p.NodesToAllocate.Count > 0)
            .ToList();

        if (reachablePlans.Count == 0)
            return [];

        if (availablePoints <= 0)
            return [.. reachablePlans[0].NodesToAllocate];

        var selected = new List<string>();
        var selectedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var spent = 0;

        foreach (var plan in reachablePlans)
        {
            foreach (var nodeId in plan.NodesToAllocate)
            {
                if (selectedSet.Contains(nodeId))
                    continue;

                var cost = Math.Max(0, profile.FindNode(nodeId)?.PointCost ?? 1);
                if (spent + cost > availablePoints)
                    return selected;

                selectedSet.Add(nodeId);
                selected.Add(nodeId);
                spent += cost;
            }
        }

        return selected;
    }

    private static List<string> ComputePassiveNodesToRemove(
        BuildProfile profile,
        CharacterState snapshot,
        List<PassivePathPlan> nextPassivePlans,
        List<string> safeRespecCandidates,
        HashSet<string> stageTargetSet)
    {
        if (snapshot.AvailablePassivePoints > 0 || safeRespecCandidates.Count == 0)
            return [];

        var topPlan = nextPassivePlans.FirstOrDefault(p => p.Reachable && p.NodesToAllocate.Count > 0);
        if (topPlan is null || topPlan.PointCost <= 0)
            return [];

        var nonTargetLeaves = safeRespecCandidates
            .Where(id => !stageTargetSet.Contains(id))
            .ToList();

        if (nonTargetLeaves.Count == 0)
            return [];

        var toRemove = new List<string>();
        var pointsNeeded = topPlan.PointCost;
        var reclaimed = 0;

        foreach (var leafId in nonTargetLeaves)
        {
            var nextCount = toRemove.Count + 1;
            var goldNeeded = PassiveTreeEngine.EstimateRespecGoldCost(profile, snapshot.Level, nextCount);
            if (goldNeeded > snapshot.Gold)
                break;

            toRemove.Add(leafId);
            reclaimed += Math.Max(1, profile.FindNode(leafId)?.PointCost ?? 1);
            if (reclaimed >= pointsNeeded)
                break;
        }

        return toRemove;
    }

    private static List<BilingualText> ComputeChangesSincePreviousPlan(
        BuildAdjustmentPlan previousPlan,
        BuildStage activeStage,
        CharacterState snapshot,
        ComputedCharacterStats stats,
        List<GemRequirementReport> availableNow,
        List<string> currentMissingSkills)
    {
        var changes = new List<BilingualText>();

        if (!string.Equals(previousPlan.ActiveStageId, activeStage.Id, StringComparison.OrdinalIgnoreCase))
        {
            changes.Add(new BilingualText(
                $"Stage changed: {previousPlan.ActiveStageName} -> {activeStage.Name}.",
                $"阶段切换：{previousPlan.ActiveStageNameZh} → {activeStage.NameZh}。"));
        }

        if (previousPlan.Level != snapshot.Level)
        {
            var delta = snapshot.Level - previousPlan.Level;
            var sign = delta > 0 ? "+" : "";
            changes.Add(new BilingualText(
                $"Character level: Lv {previousPlan.Level} -> Lv {snapshot.Level} ({sign}{delta}).",
                $"角色等级：{previousPlan.Level} 级 → {snapshot.Level} 级（{sign}{delta}）。"));
        }

        if (previousPlan.Goal != snapshot.Goal)
        {
            changes.Add(new BilingualText(
                $"Goal changed: {previousPlan.Goal} -> {snapshot.Goal}.",
                $"目标切换：{LocalizeGoal(previousPlan.Goal)} → {LocalizeGoal(snapshot.Goal)}。"));
        }

        var prevAvailable = new HashSet<string>(
            previousPlan.AvailableNow.Select(g => g.GemId),
            StringComparer.OrdinalIgnoreCase);
        var newlyAvailable = availableNow
            .Where(g => !prevAvailable.Contains(g.GemId))
            .ToList();
        if (newlyAvailable.Count > 0)
        {
            var enList = string.Join(", ", newlyAvailable.Select(g => g.Name));
            var zhList = string.Join("、", newlyAvailable.Select(g => string.IsNullOrWhiteSpace(g.NameZh) ? g.Name : g.NameZh));
            changes.Add(new BilingualText(
                $"Newly available gems: {enList}.",
                $"新可用宝石：{zhList}。"));
        }

        var currentMissingSet = new HashSet<string>(currentMissingSkills, StringComparer.OrdinalIgnoreCase);
        var acquiredFromMissing = previousPlan.Diff.MissingSkills
            .Where(id => !currentMissingSet.Contains(id))
            .ToList();
        if (acquiredFromMissing.Count > 0)
        {
            var list = string.Join(", ", acquiredFromMissing);
            changes.Add(new BilingualText(
                $"Acquired previously missing core skill(s): {list}.",
                $"已补齐此前缺失的核心技能：{list}。"));
        }

        var allocatedSet = new HashSet<string>(
            snapshot.AllocatedPassiveIds.Concat(snapshot.AllocatedAscendancyIds),
            StringComparer.OrdinalIgnoreCase);
        var newlyAllocatedTargets = previousPlan.NextPassivePlans
            .Concat(previousPlan.NextAscendancyPlans)
            .Where(p => allocatedSet.Contains(p.TargetNodeId))
            .ToList();
        if (newlyAllocatedTargets.Count > 0)
        {
            var enList = string.Join(", ", newlyAllocatedTargets.Select(t => t.TargetName));
            var zhList = string.Join("、", newlyAllocatedTargets.Select(t => string.IsNullOrWhiteSpace(t.TargetNameZh) ? t.TargetName : t.TargetNameZh));
            changes.Add(new BilingualText(
                $"Completed passive target(s): {enList}.",
                $"已完成天赋目标：{zhList}。"));
        }

        var dpsDelta = stats.EstimatedDps - previousPlan.Stats.EstimatedDps;
        var ehpDelta = stats.EstimatedEhp - previousPlan.Stats.EstimatedEhp;
        if (Math.Abs(dpsDelta) >= 0.1 || Math.Abs(ehpDelta) >= 0.5)
        {
            var dpsSign = dpsDelta > 0 ? "+" : "";
            var ehpSign = ehpDelta > 0 ? "+" : "";
            changes.Add(new BilingualText(
                $"Power delta: DPS {dpsSign}{dpsDelta:F1} ({previousPlan.Stats.EstimatedDps:F1} -> {stats.EstimatedDps:F1}), EHP {ehpSign}{ehpDelta:F0} ({previousPlan.Stats.EstimatedEhp:F0} -> {stats.EstimatedEhp:F0}).",
                $"战力变化：DPS {dpsSign}{dpsDelta:F1}（{previousPlan.Stats.EstimatedDps:F1} → {stats.EstimatedDps:F1}），有效生命 {ehpSign}{ehpDelta:F0}（{previousPlan.Stats.EstimatedEhp:F0} → {stats.EstimatedEhp:F0}）。"));
        }

        return changes;
    }

    private static List<BilingualText> DeduplicateBilingual(List<BilingualText> items) =>
        items.DistinctBy(i => i.En, StringComparer.OrdinalIgnoreCase).ToList();

    private static string LocalizeSlot(EquipmentSlot slot) => slot switch
    {
        EquipmentSlot.MainHand => "主手武器",
        EquipmentSlot.OffHand => "副手",
        EquipmentSlot.Helm => "头盔",
        EquipmentSlot.BodyArmour => "胸甲",
        EquipmentSlot.Gloves => "手套",
        EquipmentSlot.Boots => "鞋子",
        EquipmentSlot.Amulet => "项链",
        EquipmentSlot.Ring1 => "戒指 1",
        EquipmentSlot.Ring2 => "戒指 2",
        EquipmentSlot.Belt => "腰带",
        EquipmentSlot.LifeFlask => "生命药瓶",
        EquipmentSlot.ManaFlask => "魔力药瓶",
        EquipmentSlot.Charm1 => "护符 1",
        _ => slot.ToString()
    };

    private static string LocalizeGoal(BuildGoal goal) => goal switch
    {
        BuildGoal.Clear => "清图",
        BuildGoal.Boss => "首领",
        BuildGoal.Survival => "生存",
        _ => goal.ToString()
    };
}
