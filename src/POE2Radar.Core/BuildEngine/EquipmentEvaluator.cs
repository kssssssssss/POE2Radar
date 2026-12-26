namespace POE2Radar.Core.BuildEngine;

public static class EquipmentEvaluator
{
    public static EquipmentSwapComparison CompareSwap(
        BuildProfile profile,
        CharacterState character,
        EquipmentItem candidate)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(candidate);

        var currentItem = character.EquippedItems.GetValueOrDefault(candidate.Slot);
        var candidateClone = candidate.Clone();
        var simulated = character.Clone();
        simulated.EquippedItems[candidateClone.Slot] = candidateClone;
        // In PoE2, equipping a non-Bow 2H weapon (e.g. Staff / Quarterstaff / 2H Mace) automatically unequips OffHand
        // (including an OffHand +100 Spirit Sceptre); reflect that in the swap simulation so Spirit/Minion loss is never hidden.
        EquipmentItem? displacedOffHand = null;
        if (candidateClone.Slot == EquipmentSlot.MainHand
            && candidateClone.IsTwoHanded
            && !candidateClone.ItemType.Contains("Bow", StringComparison.OrdinalIgnoreCase))
        {
            simulated.EquippedItems.TryGetValue(EquipmentSlot.OffHand, out displacedOffHand);
            simulated.EquippedItems.Remove(EquipmentSlot.OffHand);
        }

        var (activeStage, _) = StageResolver.Resolve(profile, character);
        var beforeStats = StatCalculator.Compute(profile, character);
        var afterStats = StatCalculator.Compute(profile, simulated);

        var beforeIssues = CollectRequirementIssues(profile, character, beforeStats);
        var afterIssues = CollectRequirementIssues(profile, simulated, afterStats);

        var beforeIssueKeys = new HashSet<string>(beforeIssues.Select(i => RequirementChecker.NormalizeIssueKey(i.En)), StringComparer.OrdinalIgnoreCase);
        var afterIssueKeys = new HashSet<string>(afterIssues.Select(i => RequirementChecker.NormalizeIssueKey(i.En)), StringComparer.OrdinalIgnoreCase);

        var newlyBroken = afterIssues
            .Where(i => !beforeIssueKeys.Contains(RequirementChecker.NormalizeIssueKey(i.En)))
            .DistinctBy(i => RequirementChecker.NormalizeIssueKey(i.En), StringComparer.OrdinalIgnoreCase)
            .ToList();

        var newlySatisfied = beforeIssues
            .Where(i => !afterIssueKeys.Contains(RequirementChecker.NormalizeIssueKey(i.En)))
            .DistinctBy(i => RequirementChecker.NormalizeIssueKey(i.En), StringComparer.OrdinalIgnoreCase)
            .ToList();

        var dpsDelta = afterStats.EstimatedDps - beforeStats.EstimatedDps;
        var dpsDeltaPct = ComputeDeltaPct(beforeStats.EstimatedDps, afterStats.EstimatedDps);
        var ehpDelta = afterStats.EstimatedEhp - beforeStats.EstimatedEhp;
        var ehpDeltaPct = ComputeDeltaPct(beforeStats.EstimatedEhp, afterStats.EstimatedEhp);
        var lifeDelta = afterStats.MaxLife - beforeStats.MaxLife;
        var fireResDelta = afterStats.FireRes - beforeStats.FireRes;
        var coldResDelta = afterStats.ColdRes - beforeStats.ColdRes;
        var lightningResDelta = afterStats.LightningRes - beforeStats.LightningRes;
        var movementSpeedDelta = afterStats.MovementSpeedPct - beforeStats.MovementSpeedPct;

        var isMinionBuild = IsMinionProfile(profile);
        var minionEval = EvaluateMinionSwapImpact(profile, currentItem, candidateClone, beforeStats, afterStats, displacedOffHand);

        var reasons = new List<BilingualText>
        {
            new(
                $"Estimated DPS: {beforeStats.EstimatedDps:F1} -> {afterStats.EstimatedDps:F1} ({FormatSigned(dpsDeltaPct, "F1")}%).",
                $"预估 DPS：{beforeStats.EstimatedDps:F1} → {afterStats.EstimatedDps:F1}（{FormatSigned(dpsDeltaPct, "F1")}%）。"),
            new(
                $"Estimated EHP: {beforeStats.EstimatedEhp:F0} -> {afterStats.EstimatedEhp:F0} ({FormatSigned(ehpDeltaPct, "F1")}%), Life {FormatSigned(lifeDelta, "F0")}.",
                $"预估有效生命：{beforeStats.EstimatedEhp:F0} → {afterStats.EstimatedEhp:F0}（{FormatSigned(ehpDeltaPct, "F1")}%），生命 {FormatSigned(lifeDelta, "F0")}。")
        };

        if (isMinionBuild)
        {
            reasons.Add(new BilingualText(
                $"Minion DPS: {beforeStats.MinionDps:F1} -> {afterStats.MinionDps:F1} ({FormatSigned(minionEval.MinionDpsDeltaPct, "F1")}%), Direct DPS: {beforeStats.DirectDps:F1} -> {afterStats.DirectDps:F1}; Persistent Minion Cap: {beforeStats.ActivePersistentMinionCap} -> {afterStats.ActivePersistentMinionCap} (Item-Granted Free: {beforeStats.ItemGrantedFreeMinions} -> {afterStats.ItemGrantedFreeMinions}), Spirit: {beforeStats.SpiritMax} -> {afterStats.SpiritMax}.",
                $"召唤 DPS：{beforeStats.MinionDps:F1} → {afterStats.MinionDps:F1}（{FormatSigned(minionEval.MinionDpsDeltaPct, "F1")}%），人物直伤 DPS：{beforeStats.DirectDps:F1} → {afterStats.DirectDps:F1}；常驻召唤上限：{beforeStats.ActivePersistentMinionCap} → {afterStats.ActivePersistentMinionCap}（装备免费授予：{beforeStats.ItemGrantedFreeMinions} → {afterStats.ItemGrantedFreeMinions}），精魂上限：{beforeStats.SpiritMax} → {afterStats.SpiritMax}。"));

            if (minionEval.CapabilityLost)
            {
                reasons.Add(new BilingualText(
                    $"Rejected for Minion build: swap drops item-granted persistent minions or reduces ActivePersistentMinionCap ({beforeStats.ActivePersistentMinionCap} -> {afterStats.ActivePersistentMinionCap}, Free: {beforeStats.ItemGrantedFreeMinions} -> {afterStats.ItemGrantedFreeMinions}); player Direct/Spell DPS increases cannot compensate for losing minion capacity.",
                    $"召唤流派拒绝替换：会丢失装备授予的常驻召唤物或降低常驻召唤上限（{beforeStats.ActivePersistentMinionCap} → {afterStats.ActivePersistentMinionCap}，装备免费授予：{beforeStats.ItemGrantedFreeMinions} → {afterStats.ItemGrantedFreeMinions}），人物面板直伤/法伤提升不可抵消召唤能力损失。"));
            }
            else if (minionEval.MinionCapDelta > 0)
            {
                reasons.Add(new BilingualText(
                    $"Minion/Spirit threshold crossed: ActivePersistentMinionCap increases by +{minionEval.MinionCapDelta} ({beforeStats.ActivePersistentMinionCap} -> {afterStats.ActivePersistentMinionCap}).",
                    $"突破召唤/精魂阈值：常驻召唤上限提升 +{minionEval.MinionCapDelta} 只（{beforeStats.ActivePersistentMinionCap} → {afterStats.ActivePersistentMinionCap}）。"));
            }
            else if (minionEval.SpareSpiritNoCapGain)
            {
                reasons.Add(new BilingualText(
                    $"Spirit +{minionEval.SpiritDelta} ({beforeStats.SpiritMax} -> {afterStats.SpiritMax}) does not reach the next persistent minion reservation threshold (cap remains {afterStats.ActivePersistentMinionCap}); spare Spirit grants +0 minions and is not rewarded.",
                    $"精魂 +{minionEval.SpiritDelta}（{beforeStats.SpiritMax} → {afterStats.SpiritMax}）未突破下一只常驻召唤物的保留阈值（上限仍为 {afterStats.ActivePersistentMinionCap} 只），多余精魂无法增加召唤数量，不计为有效提升。"));
            }
        }

        if (Math.Abs(fireResDelta) >= 0.01 || Math.Abs(coldResDelta) >= 0.01 || Math.Abs(lightningResDelta) >= 0.01)
        {
            reasons.Add(new BilingualText(
                $"Resistances: Fire {FormatSigned(fireResDelta, "F0")}% (to {afterStats.FireRes:F0}%), Cold {FormatSigned(coldResDelta, "F0")}% (to {afterStats.ColdRes:F0}%), Lightning {FormatSigned(lightningResDelta, "F0")}% (to {afterStats.LightningRes:F0}%).",
                $"抗性变化：火抗 {FormatSigned(fireResDelta, "F0")}%（至 {afterStats.FireRes:F0}%）、冰抗 {FormatSigned(coldResDelta, "F0")}%（至 {afterStats.ColdRes:F0}%）、电抗 {FormatSigned(lightningResDelta, "F0")}%（至 {afterStats.LightningRes:F0}%）。"));
        }

        if (Math.Abs(movementSpeedDelta) >= 0.01)
        {
            reasons.Add(new BilingualText(
                $"Movement Speed: {FormatSigned(movementSpeedDelta, "F0")}% (to {afterStats.MovementSpeedPct:F0}%).",
                $"移动速度：{FormatSigned(movementSpeedDelta, "F0")}%（至 {afterStats.MovementSpeedPct:F0}%）。"));
        }

        if (currentItem is not null && currentItem.Runes.Count > 0 && candidateClone.Runes.Count == 0)
        {
            reasons.Add(new BilingualText(
                "Rune parity reminder: the currently equipped item has runes socketed while the candidate has none. Compare both items under identical gems, buffs, and runes before deciding.",
                "符文条件提醒：当前装备镶嵌了符文而候选装备没有。请在同一套宝石、增益和符文条件下重新比较后再决定是否替换。"));
        }
        else if ((currentItem is null || currentItem.Runes.Count == 0) && candidateClone.Runes.Count > 0)
        {
            reasons.Add(new BilingualText(
                "Rune parity note: the candidate item includes socketed runes that the current item lacks; verify the comparison under identical rune conditions.",
                "符文条件说明：候选装备包含当前装备没有的符文，建议在相同符文条件下核对收益。"));
        }

        var (dpsWeight, ehpWeight, msWeight, resPenaltyScale) = character.Goal switch
        {
            BuildGoal.Survival => (0.40, 1.40, 0.30, 1.60),
            BuildGoal.Boss => (1.15, 0.65, 0.25, 1.00),
            _ => (1.00, 0.55, 0.60, 0.90)
        };

        var resScore = 0.0;
        var resCapBreached = false;

        EvaluateResistanceImpact(
            "Fire",
            "火焰",
            beforeStats.FireRes,
            afterStats.FireRes,
            activeStage.TargetFireRes,
            profile.Scaling.TargetFireRes,
            character.Goal,
            resPenaltyScale,
            ref resScore,
            ref resCapBreached,
            reasons);

        EvaluateResistanceImpact(
            "Cold",
            "冰霜",
            beforeStats.ColdRes,
            afterStats.ColdRes,
            activeStage.TargetColdRes,
            profile.Scaling.TargetColdRes,
            character.Goal,
            resPenaltyScale,
            ref resScore,
            ref resCapBreached,
            reasons);

        EvaluateResistanceImpact(
            "Lightning",
            "闪电",
            beforeStats.LightningRes,
            afterStats.LightningRes,
            activeStage.TargetLightningRes,
            profile.Scaling.TargetLightningRes,
            character.Goal,
            resPenaltyScale,
            ref resScore,
            ref resCapBreached,
            reasons);

        if (newlySatisfied.Count > 0)
        {
            reasons.Add(new BilingualText(
                $"Resolves {newlySatisfied.Count} existing requirement issue(s).",
                $"解决了 {newlySatisfied.Count} 项现有装备/宝石需求问题。"));
        }

        if (newlyBroken.Count > 0)
        {
            reasons.Add(new BilingualText(
                $"Blocked: introduces {newlyBroken.Count} new requirement issue(s) across equipped gear or owned gems.",
                $"无法直接替换：会引发 {newlyBroken.Count} 项新的装备或宝石需求冲突。"));
        }

        var effectiveDpsDeltaPct = isMinionBuild
            ? ComputeMinionEffectiveDpsDeltaPct(dpsDeltaPct, beforeStats, afterStats, minionEval)
            : dpsDeltaPct;

        var compositeScore = (effectiveDpsDeltaPct * dpsWeight)
            + (ehpDeltaPct * ehpWeight)
            + (movementSpeedDelta * msWeight)
            + resScore
            + (newlySatisfied.Count * 15.0)
            - (minionEval.CapabilityLost ? 45.0 : 0.0);

        if (minionEval.CapabilityLost && compositeScore > -30.0)
            compositeScore = -30.0;

        bool spareSpiritNoNetGain = isMinionBuild
            && minionEval.SpareSpiritNoCapGain
            && afterStats.MinionDps <= beforeStats.MinionDps + 0.01
            && (ehpDeltaPct < -0.5 || resScore < -0.5);

        SwapVerdict verdict;
        if (newlyBroken.Count > 0)
        {
            verdict = SwapVerdict.BlockedByRequirements;
        }
        else if (minionEval.CapabilityLost)
        {
            verdict = SwapVerdict.Downgrade;
        }
        else if (spareSpiritNoNetGain)
        {
            verdict = (compositeScore <= -3.0 || resCapBreached) ? SwapVerdict.Downgrade : SwapVerdict.Sidegrade;
        }
        else if (resCapBreached && character.Goal == BuildGoal.Survival)
        {
            verdict = compositeScore <= -3.0 ? SwapVerdict.Downgrade : SwapVerdict.Sidegrade;
        }
        else if (compositeScore >= 3.0)
        {
            if (resCapBreached && (ehpDeltaPct < -5.0 || compositeScore < 15.0))
                verdict = SwapVerdict.Sidegrade;
            else
                verdict = SwapVerdict.Upgrade;
        }
        else if (compositeScore <= -3.0)
        {
            verdict = SwapVerdict.Downgrade;
        }
        else
        {
            verdict = SwapVerdict.Sidegrade;
        }

        reasons.Add(verdict switch
        {
            SwapVerdict.BlockedByRequirements => new BilingualText(
                "Verdict: Blocked by requirements — fix attribute, level, weapon, or Spirit gaps before equipping.",
                "结论：需求受阻——请先补齐属性、等级、武器类型或精魂缺口后再替换。"),
            SwapVerdict.Upgrade => new BilingualText(
                $"Verdict: Upgrade for {character.Goal} goal (composite score {FormatSigned(compositeScore, "F1")}).",
                $"结论：符合当前目标（{LocalizeGoal(character.Goal)}）的净提升（综合评分 {FormatSigned(compositeScore, "F1")}）。"),
            SwapVerdict.Downgrade => new BilingualText(
                $"Verdict: Downgrade for {character.Goal} goal (composite score {FormatSigned(compositeScore, "F1")}).",
                $"结论：当前目标（{LocalizeGoal(character.Goal)}）下的净下降（综合评分 {FormatSigned(compositeScore, "F1")}）。"),
            _ => new BilingualText(
                $"Verdict: Sidegrade / mixed tradeoff for {character.Goal} goal (composite score {FormatSigned(compositeScore, "F1")}).",
                $"结论：平替或有明显取舍（目标：{LocalizeGoal(character.Goal)}，综合评分 {FormatSigned(compositeScore, "F1")}）。")
        });

        return new EquipmentSwapComparison
        {
            Slot = candidateClone.Slot,
            CurrentItem = currentItem?.Clone(),
            CandidateItem = candidateClone,
            Verdict = verdict,
            BeforeStats = beforeStats,
            AfterStats = afterStats,
            DpsDelta = dpsDelta,
            DpsDeltaPct = dpsDeltaPct,
            EhpDelta = ehpDelta,
            EhpDeltaPct = ehpDeltaPct,
            LifeDelta = lifeDelta,
            FireResDelta = fireResDelta,
            ColdResDelta = coldResDelta,
            LightningResDelta = lightningResDelta,
            MovementSpeedDelta = movementSpeedDelta,
            NewlyBrokenRequirements = newlyBroken,
            NewlySatisfiedRequirements = newlySatisfied,
            Reasons = reasons
        };
    }

    private static List<BilingualText> CollectRequirementIssues(
        BuildProfile profile,
        CharacterState character,
        ComputedCharacterStats stats)
    {
        var issues = new List<BilingualText>();
        issues.AddRange(RequirementChecker.CheckEquippedItems(profile, character, stats));
        issues.AddRange(RequirementChecker.CheckOwnedGems(profile, character, stats));
        return issues;
    }

    private static void EvaluateResistanceImpact(
        string elementEn,
        string elementZh,
        double beforeRes,
        double afterRes,
        int stageTarget,
        int scalingCap,
        BuildGoal goal,
        double resPenaltyScale,
        ref double resScore,
        ref bool resCapBreached,
        List<BilingualText> reasons)
    {
        var effectiveCap = Math.Max(scalingCap, stageTarget);
        if (effectiveCap <= 0)
            effectiveCap = 75;

        var cappedBefore = Math.Min(beforeRes, effectiveCap);
        var cappedAfter = Math.Min(afterRes, effectiveCap);
        var effectiveDelta = cappedAfter - cappedBefore;

        var resWeight = goal == BuildGoal.Survival ? 0.40 : 0.25;
        resScore += effectiveDelta * resWeight;

        var rawDrop = beforeRes - afterRes;
        if (stageTarget > 0 && afterRes < stageTarget && rawDrop > 0.01)
        {
            var deficitIncrease = Math.Min(beforeRes, stageTarget) - afterRes;
            if (deficitIncrease > 0)
                resScore -= Math.Min(30.0, deficitIncrease * 0.85) * resPenaltyScale;

            if (beforeRes >= stageTarget)
            {
                resCapBreached = true;
                resScore -= 8.0 * resPenaltyScale;
                reasons.Add(new BilingualText(
                    $"Warning: {elementEn} Resistance drops below this stage's target ({beforeRes:F0}% -> {afterRes:F0}%, target {stageTarget}%).",
                    $"警告：{elementZh}抗性跌破当前阶段目标（{beforeRes:F0}% → {afterRes:F0}%，目标 {stageTarget}%）。"));
            }
            else if (rawDrop > 15.0)
            {
                resCapBreached = true;
                resScore -= (rawDrop - 15.0) * 0.5 * resPenaltyScale;
                reasons.Add(new BilingualText(
                    $"Warning: {elementEn} Resistance drops by {rawDrop:F0}% while already below the stage target ({afterRes:F0}% / {stageTarget}%).",
                    $"警告：{elementZh}抗性在未达阶段目标的情况下大幅下降 {rawDrop:F0}%（当前 {afterRes:F0}% / 目标 {stageTarget}%）。"));
            }
        }
        else if (afterRes < effectiveCap && rawDrop > 15.0)
        {
            resScore -= (rawDrop - 15.0) * 0.5 * resPenaltyScale;
            reasons.Add(new BilingualText(
                $"Caution: {elementEn} Resistance drops by {rawDrop:F0}% while below cap ({afterRes:F0}% / {effectiveCap}%).",
                $"注意：{elementZh}抗性在未满抗时下降 {rawDrop:F0}%（至 {afterRes:F0}% / 上限 {effectiveCap}%）。"));
        }
    }

    private static double ComputeDeltaPct(double before, double after)
    {
        if (Math.Abs(before) > 0.0001)
            return ((after - before) / before) * 100.0;
        if (Math.Abs(after) > 0.0001)
            return 100.0;
        return 0.0;
    }

    private static string FormatSigned(double value, string format)
    {
        var rounded = Math.Abs(value) < 0.0005 ? 0.0 : value;
        var sign = rounded > 0 ? "+" : "";
        return sign + rounded.ToString(format);
    }

    private static string LocalizeGoal(BuildGoal goal) => goal switch
    {
        BuildGoal.Clear => "清图",
        BuildGoal.Boss => "首领",
        BuildGoal.Survival => "生存",
        _ => goal.ToString()
    };

    /// <summary>
    /// Evaluates single-slot swaps, dual-ring non-duplicate assignment, and bounded 2-item combo swaps
    /// (finding cases where neither single swap is legal/profitable alone, yet swapping two items
    /// simultaneously resolves interlocking attributes/requirements and improves net score).
    /// Returns canonical selected item IDs shared by both planning display and simulation application.
    /// </summary>
    public static GearOptimizationPlan EvaluateBestGearPlan(
        BuildProfile profile,
        CharacterState character,
        IReadOnlyList<EquipmentItem>? bagCandidates,
        BuildStage? stageOverride = null,
        double minScoreGain = 8.0,
        bool requireZeroBrokenRequirements = true,
        bool requireResistanceSafe = true)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(character);

        var stage = stageOverride ?? StageResolver.Resolve(profile, character).Active;
        var baselineStats = StatCalculator.Compute(profile, character);
        var entries = new List<GearSwapEntry>();
        var selectedItemIds = new Dictionary<EquipmentSlot, string>();
        var usedBagIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var notes = new List<BilingualText>();

        var acquisitions = stage.GearCheckpoints
            .Where(cp => cp.MinLevel <= character.Level + 4)
            .Select(cp =>
            {
                character.EquippedItems.TryGetValue(cp.Slot, out var eq);
                var needsUpgrade = eq is null || (cp.ItemLevelTarget > 0 && eq.ItemLevel < cp.ItemLevelTarget);
                return new GearAcquisitionTarget(
                    cp.Id, cp.Slot, cp.ItemLevelTarget, cp.PriorityStats.ToArray(),
                    needsUpgrade, string.IsNullOrWhiteSpace(cp.NotesZh) ? cp.Notes : cp.NotesZh);
            })
            .Where(t => t.NeedsUpgrade)
            .ToList();

        if (bagCandidates is not { Count: > 0 })
        {
            return new GearOptimizationPlan(
                ProfileId: profile.Id,
                StageId: stage.Id,
                BeforeStats: baselineStats,
                AfterStats: baselineStats,
                SelectedItemIds: selectedItemIds,
                EvaluatedSwaps: entries,
                AcquisitionTargets: acquisitions,
                UsedComboSwap: false,
                Notes: notes);
        }

        var bag = bagCandidates
            .Where(b => b is not null)
            .Select((b, idx) =>
            {
                var c = b.Clone();
                if (string.IsNullOrWhiteSpace(c.Id)) c.Id = $"bag_{c.Slot}_{idx}";
                return c;
            })
            .ToList();

        var working = character.Clone();

        bool unarmedLocked = !string.IsNullOrWhiteSpace(profile.Scaling.UnarmedKeystoneNodeId)
            && working.AllocatedPassiveIds.Contains(profile.Scaling.UnarmedKeystoneNodeId, StringComparer.OrdinalIgnoreCase);

        // Phase 1: Bounded 2-item combo search for interlocking attribute/requirement upgrades
        var isMinionBuild = IsMinionProfile(profile);
        var comboUsed = false;
        var singleComps = new Dictionary<string, (EquipmentSwapComparison Cmp, double Score, bool ResBreached)>(StringComparer.OrdinalIgnoreCase);
        foreach (var cand in bag)
        {
            var cmp = CompareSwap(profile, working, cand);
            var (sc, rb) = ScoreSwapForStage(profile, cmp, stage, character.Goal);
            singleComps[cand.Id] = (cmp, sc, rb);
        }

        (EquipmentItem A, EquipmentItem B, double Score, double DpsPct, double EhpPct, ComputedCharacterStats After)? bestCombo = null;
        var comboPool = bag.Take(12).ToList();
        for (int i = 0; i < comboPool.Count; i++)
        {
            for (int j = i + 1; j < comboPool.Count; j++)
            {
                var a = comboPool[i];
                var b = comboPool[j];
                if (string.Equals(a.Id, b.Id, StringComparison.OrdinalIgnoreCase)) continue;
                var slotA = a.Slot;
                var slotB = b.Slot;
                if (slotA == slotB)
                {
                    if (slotA is EquipmentSlot.Ring1 or EquipmentSlot.Ring2)
                    {
                        slotA = EquipmentSlot.Ring1;
                        slotB = EquipmentSlot.Ring2;
                    }
                    else continue;
                }

                if (unarmedLocked && (slotA is EquipmentSlot.MainHand or EquipmentSlot.OffHand || slotB is EquipmentSlot.MainHand or EquipmentSlot.OffHand))
                    continue;

                var singleA = singleComps[a.Id];
                var singleB = singleComps[b.Id];
                bool eitherBlockedOrSubthreshold =
                    singleA.Cmp.NewlyBrokenRequirements.Count > 0 || singleA.Score < minScoreGain
                    || singleB.Cmp.NewlyBrokenRequirements.Count > 0 || singleB.Score < minScoreGain;
                if (!eitherBlockedOrSubthreshold) continue;

                var testChar = working.Clone();
                var beforeStats = StatCalculator.Compute(profile, testChar);
                var beforeIssues = CollectRequirementIssues(profile, testChar, beforeStats)
                    .Select(x => RequirementChecker.NormalizeIssueKey(x.En))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                var cloneA = a.Clone(); cloneA.Slot = slotA;
                var cloneB = b.Clone(); cloneB.Slot = slotB;
                testChar.EquippedItems[slotA] = cloneA;
                testChar.EquippedItems[slotB] = cloneB;

                var afterStats = StatCalculator.Compute(profile, testChar);
                var afterIssues = CollectRequirementIssues(profile, testChar, afterStats);
                var newlyBroken = afterIssues.Count(x => !beforeIssues.Contains(RequirementChecker.NormalizeIssueKey(x.En)));
                if (requireZeroBrokenRequirements && newlyBroken > 0) continue;

                var dpsPct = ComputeDeltaPct(beforeStats.EstimatedDps, afterStats.EstimatedDps);
                var ehpPct = ComputeDeltaPct(beforeStats.EstimatedEhp, afterStats.EstimatedEhp);
                var msDelta = afterStats.MovementSpeedPct - beforeStats.MovementSpeedPct;
                if (isMinionBuild)
                {
                    var comboMinionEval = EvaluateMinionSwapImpact(profile, currentItem: null, candidateItem: null, beforeStats, afterStats);
                    if (comboMinionEval.CapabilityLost) continue;
                    dpsPct = ComputeMinionEffectiveDpsDeltaPct(dpsPct, beforeStats, afterStats, comboMinionEval);
                }
                var resBreached =
                    (afterStats.FireRes < beforeStats.FireRes - 0.5 && afterStats.FireRes < stage.TargetFireRes)
                    || (afterStats.ColdRes < beforeStats.ColdRes - 0.5 && afterStats.ColdRes < stage.TargetColdRes)
                    || (afterStats.LightningRes < beforeStats.LightningRes - 0.5 && afterStats.LightningRes < stage.TargetLightningRes);
                if (requireResistanceSafe && resBreached) continue;

                var comboScore = ComputeCompositeScore(dpsPct, ehpPct, msDelta, character.Goal);
                var bestSingleScore = Math.Max(
                    singleA.Cmp.NewlyBrokenRequirements.Count == 0 && (!requireResistanceSafe || !singleA.ResBreached) ? singleA.Score : 0.0,
                    singleB.Cmp.NewlyBrokenRequirements.Count == 0 && (!requireResistanceSafe || !singleB.ResBreached) ? singleB.Score : 0.0);

                if (comboScore >= minScoreGain && comboScore > bestSingleScore + 1.0
                    && (bestCombo is null || comboScore > bestCombo.Value.Score))
                {
                    bestCombo = (cloneA, cloneB, comboScore, dpsPct, ehpPct, afterStats);
                }
            }
        }

        if (bestCombo is { } combo)
        {
            comboUsed = true;
            working.EquippedItems[combo.A.Slot] = combo.A.Clone();
            working.EquippedItems[combo.B.Slot] = combo.B.Clone();
            selectedItemIds[combo.A.Slot] = combo.A.Id;
            selectedItemIds[combo.B.Slot] = combo.B.Id;
            usedBagIds.Add(combo.A.Id);
            usedBagIds.Add(combo.B.Id);

            entries.Add(new GearSwapEntry(
                ItemId: combo.A.Id,
                Slot: combo.A.Slot,
                CandidateName: combo.A.Name,
                CurrentName: character.EquippedItems.GetValueOrDefault(combo.A.Slot)?.Name ?? "(空槽位)",
                ShouldEquip: true,
                IsComboSwap: true,
                ComboPartnerItemId: combo.B.Id,
                ScoreDelta: Math.Round(combo.Score, 1),
                DpsDeltaPct: Math.Round(combo.DpsPct, 1),
                EhpDeltaPct: Math.Round(combo.EhpPct, 1),
                NewlyBrokenRequirements: 0,
                ResistanceCapBreached: false,
                UnknownAffixes: combo.A.UnknownAffixes.ToArray(),
                ReasonZh: $"组合换装推荐：与「{combo.B.Name}」同时更换后属性互锁满足，综合提升 +{combo.Score:F1}（DPS {combo.DpsPct:+0.0;-0.0;0.0}%，EHP {combo.EhpPct:+0.0;-0.0;0.0}%）",
                TradeoffZh: combo.EhpPct < 0 ? $"有效生命略降 {combo.EhpPct:F1}%" : "无明显负面代价"));

            entries.Add(new GearSwapEntry(
                ItemId: combo.B.Id,
                Slot: combo.B.Slot,
                CandidateName: combo.B.Name,
                CurrentName: character.EquippedItems.GetValueOrDefault(combo.B.Slot)?.Name ?? "(空槽位)",
                ShouldEquip: true,
                IsComboSwap: true,
                ComboPartnerItemId: combo.A.Id,
                ScoreDelta: Math.Round(combo.Score, 1),
                DpsDeltaPct: Math.Round(combo.DpsPct, 1),
                EhpDeltaPct: Math.Round(combo.EhpPct, 1),
                NewlyBrokenRequirements: 0,
                ResistanceCapBreached: false,
                UnknownAffixes: combo.B.UnknownAffixes.ToArray(),
                ReasonZh: $"组合换装推荐：与「{combo.A.Name}」成对装备解锁属性需求，综合提升 +{combo.Score:F1}",
                TradeoffZh: combo.DpsPct < 0 ? $"面板输出略降 {combo.DpsPct:F1}%" : "无明显负面代价"));

            notes.Add(new(
                $"Paired combo swap found: '{combo.A.Name}' + '{combo.B.Name}' (+{combo.Score:F1} score).",
                $"发现组合升级方案：「{combo.A.Name}」+「{combo.B.Name}」（综合 +{combo.Score:F1}）。"));
        }

        // Phase 2: Greedy best per remaining slot (strictly deduplicating Ring1 & Ring2 item IDs!)
        var slotsToCheck = bag
            .SelectMany(b => b.Slot is EquipmentSlot.Ring1 or EquipmentSlot.Ring2
                ? new[] { EquipmentSlot.Ring1, EquipmentSlot.Ring2 }
                : new[] { b.Slot })
            .Distinct()
            .Where(s => !selectedItemIds.ContainsKey(s))
            .OrderBy(s => s)
            .ToList();

        foreach (var slot in slotsToCheck)
        {
            var slotCandidates = bag
                .Where(b => !usedBagIds.Contains(b.Id)
                    && (b.Slot == slot || (slot is EquipmentSlot.Ring1 or EquipmentSlot.Ring2 && b.Slot is EquipmentSlot.Ring1 or EquipmentSlot.Ring2)))
                .ToList();

            EquipmentItem? bestItem = null;
            GearSwapEntry? bestEntry = null;
            double bestScore = minScoreGain;

            foreach (var rawCand in slotCandidates)
            {
                var cand = rawCand.Clone();
                cand.Slot = slot;
                var cmp = CompareSwap(profile, working, cand);
                var (scoreDelta, resBreached) = ScoreSwapForStage(profile, cmp, stage, character.Goal);
                var minionEval = isMinionBuild
                    ? EvaluateMinionSwapImpact(profile, cmp.CurrentItem, cmp.CandidateItem, cmp.BeforeStats, cmp.AfterStats)
                    : default;
                var brokenOk = !requireZeroBrokenRequirements || cmp.NewlyBrokenRequirements.Count == 0;
                var resOk = !requireResistanceSafe || !resBreached;
                var severeEhpDrop = cmp.EhpDeltaPct < -18.0 && character.Goal != BuildGoal.Boss;
                var canEquip = brokenOk && resOk && !severeEhpDrop && !minionEval.CapabilityLost && cmp.Verdict == SwapVerdict.Upgrade && scoreDelta >= minScoreGain;

                var reasonZh = canEquip
                    ? (isMinionBuild
                        ? $"推荐更换（综合 +{scoreDelta:F1}，召唤DPS {minionEval.MinionDpsDeltaPct:+0.0;-0.0;0.0}%，常驻上限 {cmp.BeforeStats.ActivePersistentMinionCap}→{cmp.AfterStats.ActivePersistentMinionCap}，精魂 {cmp.BeforeStats.SpiritMax}→{cmp.AfterStats.SpiritMax}，EHP {cmp.EhpDeltaPct:+0.0;-0.0;0.0}%，移速 {cmp.MovementSpeedDelta:+0;-0;0}%）"
                        : $"推荐更换（综合 +{scoreDelta:F1}，DPS {cmp.DpsDeltaPct:+0.0;-0.0;0.0}%，EHP {cmp.EhpDeltaPct:+0.0;-0.0;0.0}%，移速 {cmp.MovementSpeedDelta:+0;-0;0}%）")
                    : !brokenOk
                        ? $"拒绝：会破坏 {cmp.NewlyBrokenRequirements.Count} 项需求（{cmp.NewlyBrokenRequirements[0].Zh}）"
                        : minionEval.CapabilityLost
                            ? $"拒绝：会丢失装备授予常驻召唤物或降低常驻召唤上限（{cmp.BeforeStats.ActivePersistentMinionCap} → {cmp.AfterStats.ActivePersistentMinionCap}，免费授予 {cmp.BeforeStats.ItemGrantedFreeMinions} → {cmp.AfterStats.ItemGrantedFreeMinions}），人物法伤/直伤提升不可抵消召唤损失"
                            : !resOk
                                ? "拒绝：会导致元素抗性跌破阶段安全阈值"
                                : severeEhpDrop
                                    ? $"拒绝：伤害虽增但有效生命大幅下降 {cmp.EhpDeltaPct:F1}%"
                                    : (isMinionBuild && minionEval.SpareSpiritNoCapGain && cmp.AfterStats.MinionDps <= cmp.BeforeStats.MinionDps + 0.01)
                                        ? $"拒绝：精魂 +{minionEval.SpiritDelta} 未突破下一只常驻召唤物阈值（上限仍为 {cmp.AfterStats.ActivePersistentMinionCap} 只），多余精魂不计入收益（综合 {scoreDelta:+0.0;-0.0;0.0}）"
                                        : $"保留当前装备（综合收益 {scoreDelta:+0.0;-0.0;0.0} 低于阈值 {minScoreGain:F1}）";

                var tradeoffParts = new List<string>();
                if (isMinionBuild && minionEval.MinionCapDelta < 0) tradeoffParts.Add($"常驻召唤上限 {minionEval.MinionCapDelta}");
                if (isMinionBuild && minionEval.FreeMinionDelta < 0) tradeoffParts.Add($"装备免费召唤 {minionEval.FreeMinionDelta}");
                if (isMinionBuild && minionEval.SpareSpiritNoCapGain) tradeoffParts.Add($"精魂 +{minionEval.SpiritDelta} 未增召唤上限");
                if (cmp.DpsDeltaPct < -0.5) tradeoffParts.Add($"DPS {cmp.DpsDeltaPct:F1}%");
                if (cmp.EhpDeltaPct < -0.5) tradeoffParts.Add($"EHP {cmp.EhpDeltaPct:F1}%");
                if (cmp.ColdResDelta < -0.5) tradeoffParts.Add($"冰抗 {cmp.ColdResDelta:F0}%");
                if (cand.UnknownAffixes.Count > 0) tradeoffParts.Add($"含 {cand.UnknownAffixes.Count} 条未知词缀未计入");

                var entry = new GearSwapEntry(
                    ItemId: cand.Id,
                    Slot: slot,
                    CandidateName: cand.Name,
                    CurrentName: working.EquippedItems.GetValueOrDefault(slot)?.Name ?? "(空槽位)",
                    ShouldEquip: false,
                    IsComboSwap: false,
                    ComboPartnerItemId: "",
                    ScoreDelta: Math.Round(scoreDelta, 1),
                    DpsDeltaPct: Math.Round(cmp.DpsDeltaPct, 1),
                    EhpDeltaPct: Math.Round(cmp.EhpDeltaPct, 1),
                    NewlyBrokenRequirements: cmp.NewlyBrokenRequirements.Count,
                    ResistanceCapBreached: resBreached,
                    UnknownAffixes: cand.UnknownAffixes.ToArray(),
                    ReasonZh: reasonZh,
                    TradeoffZh: tradeoffParts.Count > 0 ? string.Join("，", tradeoffParts) : "无明显负面代价");

                if (canEquip && scoreDelta >= bestScore)
                {
                    bestScore = scoreDelta;
                    bestItem = cand;
                    bestEntry = entry with { ShouldEquip = true };
                }
                else if (!entries.Any(e => e.ItemId == cand.Id && e.Slot == slot))
                {
                    entries.Add(entry);
                }
            }

            if (bestItem is not null && bestEntry is not null)
            {
                working.EquippedItems[slot] = bestItem.Clone();
                selectedItemIds[slot] = bestItem.Id;
                usedBagIds.Add(bestItem.Id);
                entries.RemoveAll(e => e.ItemId == bestItem.Id && e.Slot == slot);
                entries.Add(bestEntry);
            }
        }

        var finalStats = StatCalculator.Compute(profile, working);
        return new GearOptimizationPlan(
            ProfileId: profile.Id,
            StageId: stage.Id,
            BeforeStats: baselineStats,
            AfterStats: finalStats,
            SelectedItemIds: selectedItemIds,
            EvaluatedSwaps: entries.OrderByDescending(e => e.ShouldEquip).ThenByDescending(e => e.ScoreDelta).ToList(),
            AcquisitionTargets: acquisitions,
            UsedComboSwap: comboUsed,
            Notes: notes);
    }

    private static (double ScoreDelta, bool ResCapBreached) ScoreSwapForStage(BuildProfile profile, EquipmentSwapComparison cmp, BuildStage stage, BuildGoal goal)
    {
        var effectiveDpsPct = cmp.DpsDeltaPct;
        var penalty = 0.0;
        if (IsMinionProfile(profile))
        {
            var minionEval = EvaluateMinionSwapImpact(profile, cmp.CurrentItem, cmp.CandidateItem, cmp.BeforeStats, cmp.AfterStats);
            effectiveDpsPct = ComputeMinionEffectiveDpsDeltaPct(cmp.DpsDeltaPct, cmp.BeforeStats, cmp.AfterStats, minionEval);
            if (minionEval.CapabilityLost)
                penalty = 45.0;
        }

        var score = ComputeCompositeScore(effectiveDpsPct, cmp.EhpDeltaPct, cmp.MovementSpeedDelta, goal) - penalty;
        var resBreached =
            (cmp.FireResDelta < -0.5 && cmp.AfterStats.FireRes < stage.TargetFireRes)
            || (cmp.ColdResDelta < -0.5 && cmp.AfterStats.ColdRes < stage.TargetColdRes)
            || (cmp.LightningResDelta < -0.5 && cmp.AfterStats.LightningRes < stage.TargetLightningRes);
        return (score, resBreached);
    }

    private readonly record struct MinionSwapImpact(
        int MinionCapDelta,
        int FreeMinionDelta,
        int SpiritDelta,
        double MinionDpsDeltaPct,
        bool CapabilityLost,
        bool SpareSpiritNoCapGain);

    private static bool IsMinionProfile(BuildProfile profile) =>
        string.Equals(profile.Scaling.PrimaryOffenseMode, "Minion", StringComparison.OrdinalIgnoreCase);

    private static MinionSwapImpact EvaluateMinionSwapImpact(
        BuildProfile profile,
        EquipmentItem? currentItem,
        EquipmentItem? candidateItem,
        ComputedCharacterStats beforeStats,
        ComputedCharacterStats afterStats,
        EquipmentItem? displacedOffHand = null)
    {
        if (!IsMinionProfile(profile))
            return default;

        var minionCapDelta = afterStats.ActivePersistentMinionCap - beforeStats.ActivePersistentMinionCap;
        var freeMinionDelta = afterStats.ItemGrantedFreeMinions - beforeStats.ItemGrantedFreeMinions;
        var spiritDelta = afterStats.SpiritMax - beforeStats.SpiritMax;
        var minionDpsDeltaPct = ComputeDeltaPct(beforeStats.MinionDps, afterStats.MinionDps);

        bool lostFreeMinions = beforeStats.ItemGrantedFreeMinions > 0
            && afterStats.ItemGrantedFreeMinions < beforeStats.ItemGrantedFreeMinions;

        bool HasLostMinionSkill(EquipmentItem? item) =>
            item is not null
            && item.GrantedSkillIds.Any(gs =>
                (candidateItem is null || !candidateItem.GrantedSkillIds.Contains(gs, StringComparer.OrdinalIgnoreCase))
                && IsMinionSkillId(profile, gs));

        bool lostGrantedMinionSkill = HasLostMinionSkill(currentItem) || HasLostMinionSkill(displacedOffHand);

        bool capDropped = beforeStats.ActivePersistentMinionCap > 0
            && afterStats.ActivePersistentMinionCap < beforeStats.ActivePersistentMinionCap;

        // Even when OwnedGems is omitted (e.g. live clipboard-only town evaluation), losing >= 50 Spirit
        // (such as unequipping a 100-Spirit Sceptre) on a Minion profile is a severe minion capability loss.
        bool majorSpiritLost = beforeStats.SpiritMax >= 50
            && afterStats.SpiritMax <= beforeStats.SpiritMax - 50
            && minionCapDelta <= 0;

        bool capabilityLost = lostFreeMinions
            || lostGrantedMinionSkill
            || majorSpiritLost
            || (capDropped && (afterStats.ActivePersistentMinionCap == 0 || afterStats.MinionDps <= beforeStats.MinionDps + 0.01));

        bool spareSpiritNoCapGain = spiritDelta > 0 && minionCapDelta <= 0;

        return new MinionSwapImpact(
            MinionCapDelta: minionCapDelta,
            FreeMinionDelta: freeMinionDelta,
            SpiritDelta: spiritDelta,
            MinionDpsDeltaPct: minionDpsDeltaPct,
            CapabilityLost: capabilityLost,
            SpareSpiritNoCapGain: spareSpiritNoCapGain);
    }

    private static double ComputeMinionEffectiveDpsDeltaPct(
        double rawDpsDeltaPct,
        ComputedCharacterStats beforeStats,
        ComputedCharacterStats afterStats,
        MinionSwapImpact minionEval)
    {
        if (minionEval.CapabilityLost)
            return Math.Min(-50.0, minionEval.MinionDpsDeltaPct);

        if (beforeStats.ActivePersistentMinionCap > 0)
        {
            if (afterStats.MinionDps > beforeStats.MinionDps + 0.01)
                return minionEval.MinionDpsDeltaPct;
            return Math.Min(0.0, minionEval.MinionDpsDeltaPct);
        }

        if (afterStats.ActivePersistentMinionCap > 0)
            return Math.Max(rawDpsDeltaPct, 35.0);

        return rawDpsDeltaPct;
    }

    private static bool IsMinionSkillId(BuildProfile profile, string skillId)
    {
        if (string.IsNullOrWhiteSpace(skillId))
            return false;
        var gem = profile.FindGem(skillId);
        if (gem is not null)
            return gem.Tags.Any(t => string.Equals(t, "Minion", StringComparison.OrdinalIgnoreCase)
                || string.Equals(t, "Persistent", StringComparison.OrdinalIgnoreCase));
        return skillId.Contains("skeletal", StringComparison.OrdinalIgnoreCase)
            || skillId.Contains("minion", StringComparison.OrdinalIgnoreCase)
            || skillId.Contains("spectre", StringComparison.OrdinalIgnoreCase)
            || skillId.Contains("zombie", StringComparison.OrdinalIgnoreCase);
    }

    private static double ComputeCompositeScore(double dpsPct, double ehpPct, double msDelta, BuildGoal goal)
    {
        return goal switch
        {
            BuildGoal.Survival => dpsPct * 0.45 + ehpPct * 1.25 + msDelta * 0.45,
            BuildGoal.Boss => dpsPct * 1.15 + ehpPct * 0.65 + msDelta * 0.35,
            _ => dpsPct * 1.0 + ehpPct * 0.65 + msDelta * 0.65,
        };
    }
}

public sealed record GearSwapEntry(
    string ItemId,
    EquipmentSlot Slot,
    string CandidateName,
    string CurrentName,
    bool ShouldEquip,
    bool IsComboSwap,
    string ComboPartnerItemId,
    double ScoreDelta,
    double DpsDeltaPct,
    double EhpDeltaPct,
    int NewlyBrokenRequirements,
    bool ResistanceCapBreached,
    IReadOnlyList<string> UnknownAffixes,
    string ReasonZh,
    string TradeoffZh);

public sealed record GearAcquisitionTarget(
    string CheckpointId,
    EquipmentSlot Slot,
    int ItemLevelTarget,
    IReadOnlyList<string> PriorityStats,
    bool NeedsUpgrade,
    string NotesZh);

public sealed record GearOptimizationPlan(
    string ProfileId,
    string StageId,
    ComputedCharacterStats BeforeStats,
    ComputedCharacterStats AfterStats,
    IReadOnlyDictionary<EquipmentSlot, string> SelectedItemIds,
    IReadOnlyList<GearSwapEntry> EvaluatedSwaps,
    IReadOnlyList<GearAcquisitionTarget> AcquisitionTargets,
    bool UsedComboSwap,
    IReadOnlyList<BilingualText> Notes);
