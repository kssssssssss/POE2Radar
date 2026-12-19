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

        var (activeStage, _) = StageResolver.Resolve(profile, character);
        var beforeStats = StatCalculator.Compute(profile, character);
        var afterStats = StatCalculator.Compute(profile, simulated);

        var beforeIssues = CollectRequirementIssues(profile, character, beforeStats);
        var afterIssues = CollectRequirementIssues(profile, simulated, afterStats);

        var beforeIssueKeys = new HashSet<string>(beforeIssues.Select(i => i.En), StringComparer.OrdinalIgnoreCase);
        var afterIssueKeys = new HashSet<string>(afterIssues.Select(i => i.En), StringComparer.OrdinalIgnoreCase);

        var newlyBroken = afterIssues
            .Where(i => !beforeIssueKeys.Contains(i.En))
            .DistinctBy(i => i.En, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var newlySatisfied = beforeIssues
            .Where(i => !afterIssueKeys.Contains(i.En))
            .DistinctBy(i => i.En, StringComparer.OrdinalIgnoreCase)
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

        var reasons = new List<BilingualText>
        {
            new(
                $"Estimated DPS: {beforeStats.EstimatedDps:F1} -> {afterStats.EstimatedDps:F1} ({FormatSigned(dpsDeltaPct, "F1")}%).",
                $"预估 DPS：{beforeStats.EstimatedDps:F1} → {afterStats.EstimatedDps:F1}（{FormatSigned(dpsDeltaPct, "F1")}%）。"),
            new(
                $"Estimated EHP: {beforeStats.EstimatedEhp:F0} -> {afterStats.EstimatedEhp:F0} ({FormatSigned(ehpDeltaPct, "F1")}%), Life {FormatSigned(lifeDelta, "F0")}.",
                $"预估有效生命：{beforeStats.EstimatedEhp:F0} → {afterStats.EstimatedEhp:F0}（{FormatSigned(ehpDeltaPct, "F1")}%），生命 {FormatSigned(lifeDelta, "F0")}。")
        };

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

        var compositeScore = (dpsDeltaPct * dpsWeight)
            + (ehpDeltaPct * ehpWeight)
            + (movementSpeedDelta * msWeight)
            + resScore
            + (newlySatisfied.Count * 15.0);

        SwapVerdict verdict;
        if (newlyBroken.Count > 0)
        {
            verdict = SwapVerdict.BlockedByRequirements;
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
}
