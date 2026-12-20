using System.Text.Json.Serialization;
using POE2Radar.Core.Combat;

namespace POE2Radar.Core.BuildEngine;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EvidenceKind
{
    Measured,
    Simulated,
    Estimated,
    Unknown,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BossReadinessVerdict
{
    Ready,
    Risky,
    MissingPrerequisites,
    InsufficientInfo,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PostFightRootCauseKind
{
    Healthy,
    LowHitRate,
    SynergyNotTriggered,
    ResourceStarvation,
    LowDps,
    DefenseGap,
    LateHazardResponse,
    NoEffectiveAction,
    MinionLoss,
    TargetTemporarilyMissing,
    InsufficientEvidence,
}

public sealed record CombatPowerMetric(
    string Name,
    string NameZh,
    double? Score,
    string RangeOrNote,
    EvidenceKind Evidence);

public sealed record CombatPowerAssessment(
    string ProfileId,
    string StageId,
    int CharacterLevel,
    int StateVersion,
    CombatPowerMetric Clear,
    CombatPowerMetric SingleTarget,
    CombatPowerMetric ShortBurst,
    CombatPowerMetric SustainedDps,
    CombatPowerMetric Survivability,
    CombatPowerMetric Recovery,
    CombatPowerMetric ResourceSustain,
    CombatPowerMetric Mobility,
    CombatPowerMetric KeySynergyReadiness,
    IReadOnlyList<string> MissingInputs,
    string SummaryZh);

public sealed record BossReadinessAction(
    int Priority,
    string Kind, // Gem | Passive | Gear | Reward | Flask
    string TitleZh,
    string ReasonZh,
    double SimulatedDpsGainPct,
    double SimulatedEhpGainPct,
    bool SolvesBottleneck);

public sealed record BossReadinessReport(
    string BossId,
    string BossNameZh,
    string PrimaryElement,
    BossReadinessVerdict Verdict,
    bool BlocksCampaign,
    int StateVersion,
    CombatPowerAssessment Power,
    IReadOnlyList<string> EvidenceSummary,
    IReadOnlyList<string> MissingDataFields,
    IReadOnlyList<BossReadinessAction> TopRecommendations);

public sealed record CombatTelemetrySummary(
    int AttacksDispatched,
    int HitsDamaged,
    int Misses,
    int BasicFallbackSwings,
    int SynergyOpportunities,
    int SynergyTriggersConfirmed,
    int HazardsTotal,
    int HazardsHit,
    int HazardsDodgeFailedHit,
    double MinPlayerHpPct,
    double BossHpPerSec,
    bool PlayerDied,
    bool BossDefeated,
    double DurationSec,
    int MaxActionableIdleMs = 0,
    int MinionDamageDealt = 0,
    int PlayerDirectDamageDealt = 0,
    int MinionDeaths = 0,
    int MinionDowntimeMs = 0,
    int TargetTemporarilyMissingEvents = 0);

public sealed record PostFightDiagnosis(
    string BossNameZh,
    PostFightRootCauseKind PrimaryCause,
    string CauseKey,
    bool IsDuplicateOfPrevious,
    IReadOnlyList<PostFightRootCauseKind> ContributingCauses,
    IReadOnlyList<string> DiagnosisZh,
    IReadOnlyList<string> ActionableFixesZh,
    bool ShouldRecomputeGear);

/// <summary>
/// Decomposed combat power evaluator, what-if Boss pre-fight readiness assessor, and
/// telemetry-driven post-fight root-cause diagnostician. Never fabricates exact TTK
/// when target HP/mitigation is unknown and never double-counts skill levels or chains.
/// </summary>
public static class CombatPowerAndBossEvaluator
{
    public static CombatPowerAssessment EvaluateCombatPower(
        BuildProfile profile,
        CharacterState character,
        StageResolutionResult? stageRes = null,
        CombatTelemetrySummary? telemetry = null,
        IReadOnlyDictionary<string, SkillSlotDescriptor>? observedSkillBar = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(character);

        var resolved = stageRes ?? StageResolver.ResolveDetailed(profile, character);
        var stage = resolved.ExecutableStage;
        var stats = StatCalculator.Compute(profile, character);
        var missing = new List<string>(character.KnownMissingFields);

        if (character.EquippedItems.Count == 0 && !missing.Contains("EquippedItems", StringComparer.OrdinalIgnoreCase))
            missing.Add("EquippedItems");
        if (character.OwnedGems.Count == 0 && !missing.Contains("OwnedGems", StringComparer.OrdinalIgnoreCase))
            missing.Add("OwnedGems");

        var baseEv = telemetry is not null ? EvidenceKind.Measured
            : character.DataSource is "simulated" or "imported" ? EvidenceKind.Simulated
            : character.EquippedItems.Count > 0 ? EvidenceKind.Estimated
            : EvidenceKind.Unknown;

        var ownedIds = new HashSet<string>(character.OwnedGems.Where(g => g.Enabled).Select(g => g.GemId), StringComparer.OrdinalIgnoreCase);

        // Key synergy availability (no double counting of extra projectiles/levels already in stats.EstimatedDps!)
        bool hasDeadeyeCombo = ownedIds.Contains("lightning_arrow") && ownedIds.Contains("lightning_rod");
        bool hasHollowPalmCombo = ownedIds.Contains("frozen_locus") && ownedIds.Contains("glacial_cascade");
        bool isMinionBuild = string.Equals(profile.Scaling.PrimaryOffenseMode, "Minion", StringComparison.OrdinalIgnoreCase);
        bool hasMinionSynergy = isMinionBuild && stats.ActivePersistentMinionCap >= 2
            && (ownedIds.Contains("pain_offering") || ownedIds.Contains("flammability") || ownedIds.Contains("unearth") || ownedIds.Contains("flame_wall"));
        bool synergyAvailable = hasDeadeyeCombo || hasHollowPalmCombo || hasMinionSynergy;
        bool hasClearSkill = stage.SkillSetups.Any(s => s.Purpose == GemRole.Clear && ownedIds.Contains(s.SkillId));
        bool hasBossSkill = stage.SkillSetups.Any(s => s.Purpose == GemRole.Boss && ownedIds.Contains(s.SkillId));

        double? clearScore = baseEv == EvidenceKind.Unknown
            ? null
            : Math.Round(stats.EstimatedDps * (hasClearSkill ? 1.15 : 0.75), 1);

        double? singleScore = baseEv == EvidenceKind.Unknown
            ? null
            : Math.Round(stats.EstimatedDps * (hasBossSkill ? 1.10 : 0.80), 1);

        double? burstScore = baseEv == EvidenceKind.Unknown
            ? null
            : Math.Round(stats.EstimatedDps * (synergyAvailable ? 1.45 : 1.0), 1);

        double sustainFactor = stats.MaxMana >= 90 ? 1.0 : Math.Clamp(stats.MaxMana / 90.0, 0.5, 1.0);
        double? sustainedScore = singleScore.HasValue ? Math.Round(singleScore.Value * sustainFactor, 1) : null;

        double? survScore = baseEv == EvidenceKind.Unknown ? null : Math.Round(stats.EstimatedEhp, 1);
        double recoveryVal = Math.Round(stats.TotalStats.LifeRegenPerSec * 10.0 + character.LifeFlaskLevel * 12.0, 1);
        double resourceVal = Math.Round(stats.MaxMana + character.ManaFlaskLevel * 15.0 + stats.TotalStats.ManaRegenPct, 1);
        double mobilityVal = Math.Round(100.0 + stats.MovementSpeedPct, 1);

        double synergyScore = synergyAvailable ? 100.0 : (hasClearSkill ? 40.0 : 0.0);
        var synergyEv = observedSkillBar is not null ? EvidenceKind.Measured
            : telemetry is { SynergyOpportunities: > 0 } ? EvidenceKind.Measured
            : ownedIds.Count > 0 ? EvidenceKind.Estimated
            : EvidenceKind.Unknown;

        var summaryZh = baseEv == EvidenceKind.Unknown
            ? $"信息不足（缺 {string.Join("、", missing)}），仅提供基础推算"
            : $"清怪={clearScore:F1} 单体={singleScore:F1} 爆发={burstScore:F1} 承伤EHP={survScore:F0} 联动={(synergyAvailable ? "就绪" : "未成型")}";

        return new CombatPowerAssessment(
            ProfileId: profile.Id,
            StageId: stage.Id,
            CharacterLevel: character.Level,
            StateVersion: character.StateVersion,
            Clear: new("Clear", "清怪能力", clearScore, clearScore.HasValue ? $"rel:{clearScore:F1}" : "unknown_no_gear", baseEv),
            SingleTarget: new("SingleTarget", "单体输出", singleScore, singleScore.HasValue ? $"rel:{singleScore:F1} (无目标血量真值，不伪造精确TTK)" : "unknown", baseEv),
            ShortBurst: new("ShortBurst", "短时爆发", burstScore, synergyAvailable ? "含核心技能联动窗口" : "无联动爆发", baseEv),
            SustainedDps: new("SustainedDps", "持续输出", sustainedScore, $"续航系数 {sustainFactor:F2}", baseEv),
            Survivability: new("Survivability", "承伤能力", survScore, $"HP={stats.MaxLife:F0} 火/冰/电={stats.FireRes:F0}/{stats.ColdRes:F0}/{stats.LightningRes:F0}%", baseEv),
            Recovery: new("Recovery", "回复能力", recoveryVal, $"红瓶Lv{character.LifeFlaskLevel} 秒回{stats.TotalStats.LifeRegenPerSec:F1}", EvidenceKind.Estimated),
            ResourceSustain: new("ResourceSustain", "资源续航", resourceVal, $"蓝上限{stats.MaxMana:F0} 蓝瓶Lv{character.ManaFlaskLevel}", EvidenceKind.Estimated),
            Mobility: new("Mobility", "机动性", mobilityVal, $"移速 +{stats.MovementSpeedPct:F0}%", baseEv == EvidenceKind.Unknown ? EvidenceKind.Unknown : EvidenceKind.Estimated),
            KeySynergyReadiness: new("KeySynergy", "关键联动可用性", synergyEv == EvidenceKind.Unknown ? null : synergyScore,
                synergyAvailable ? "核心前置+触发技能齐全" : "缺少联动前置或触发宝石", synergyEv),
            MissingInputs: missing,
            SummaryZh: summaryZh);
    }

    public static BossReadinessReport EvaluateBossReadiness(
        BuildProfile profile,
        CharacterState character,
        string bossId,
        string bossNameZh,
        string primaryElement,
        int targetMinLife,
        int targetElementalRes,
        double targetMinSingleDps,
        IReadOnlyList<EquipmentItem>? bagCandidates = null,
        int unspentNormalPoints = 0,
        CombatTelemetrySummary? telemetry = null,
        IReadOnlyDictionary<string, SkillSlotDescriptor>? observedSkillBar = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(character);

        var stageRes = StageResolver.ResolveDetailed(profile, character);
        var stage = stageRes.ExecutableStage;
        var stats = StatCalculator.Compute(profile, character);
        var power = EvaluateCombatPower(profile, character, stageRes, telemetry, observedSkillBar);
        var evidence = new List<string>();
        var missing = new List<string>(power.MissingInputs);
        var recommendations = new List<BossReadinessAction>();

        if (character.DataSource == "unknown" && character.EquippedItems.Count == 0 && character.OwnedGems.Count == 0)
        {
            evidence.Add("缺少已导入装备与宝石快照，无法确认对首领的真实输出与抗性。");
            return new BossReadinessReport(
                BossId: bossId,
                BossNameZh: bossNameZh,
                PrimaryElement: primaryElement,
                Verdict: BossReadinessVerdict.InsufficientInfo,
                BlocksCampaign: false,
                StateVersion: character.StateVersion,
                Power: power,
                EvidenceSummary: evidence,
                MissingDataFields: missing,
                TopRecommendations: recommendations);
        }

        var brokenIssues = RequirementChecker.CheckEquippedItems(profile, character, stats)
            .Concat(RequirementChecker.CheckOwnedGems(profile, character, stats))
            .ToList();

        double curElementRes = primaryElement.ToLowerInvariant() switch
        {
            "cold" => stats.ColdRes,
            "fire" => stats.FireRes,
            "lightning" => stats.LightningRes,
            _ => Math.Min(stats.FireRes, Math.Min(stats.ColdRes, stats.LightningRes)),
        };

        bool missingCoreSkill = stage.SkillSetups.Any(s => s.Required && !character.OwnedGems.Any(g => g.Enabled && g.GemId.Equals(s.SkillId, StringComparison.OrdinalIgnoreCase)));
        bool resGap = targetElementalRes > 0 && curElementRes < targetElementalRes;
        bool lifeGap = targetMinLife > 0 && stats.MaxLife < targetMinLife;
        bool dpsGap = targetMinSingleDps > 0 && (power.SingleTarget.Score ?? 0) < targetMinSingleDps;
        bool resourceGap = stats.MaxMana < 70 || character.ManaFlaskLevel < Math.Max(1, character.Level - 6);
        bool synergyGap = (power.KeySynergyReadiness.Score ?? 0) < 80;

        evidence.Add($"生命 {stats.MaxLife:F0}/{targetMinLife}，{primaryElement}抗 {curElementRes:F0}%/{targetElementalRes}%，单体相对分 {power.SingleTarget.Score ?? 0:F1}/{targetMinSingleDps:F1}，联动={power.KeySynergyReadiness.RangeOrNote}");

        // What-if simulations on cloned CharacterState to find which concrete action solves the bottleneck!
        // 1) What-if gear swap from bag
        var effectiveBag = bagCandidates ?? character.BagCandidates;
        if (effectiveBag is { Count: > 0 })
        {
            var gearPlan = EquipmentEvaluator.EvaluateBestGearPlan(profile, character, effectiveBag, stage, minScoreGain: 3.0);
            if (gearPlan.SelectedItemIds.Count > 0)
            {
                var dpsGain = stats.EstimatedDps > 0 ? (gearPlan.AfterStats.EstimatedDps - stats.EstimatedDps) * 100.0 / stats.EstimatedDps : 0;
                var ehpGain = stats.EstimatedEhp > 0 ? (gearPlan.AfterStats.EstimatedEhp - stats.EstimatedEhp) * 100.0 / stats.EstimatedEhp : 0;
                double afterRes = primaryElement.ToLowerInvariant() switch
                {
                    "cold" => gearPlan.AfterStats.ColdRes,
                    "fire" => gearPlan.AfterStats.FireRes,
                    "lightning" => gearPlan.AfterStats.LightningRes,
                    _ => gearPlan.AfterStats.ColdRes,
                };
                bool solves = (resGap && afterRes >= targetElementalRes) || (dpsGap && dpsGain >= 10) || (lifeGap && ehpGain >= 10);
                var names = string.Join(" + ", gearPlan.EvaluatedSwaps.Where(s => s.ShouldEquip).Select(s => s.CandidateName));
                recommendations.Add(new BossReadinessAction(
                    Priority: solves ? 1 : 2,
                    Kind: "Gear",
                    TitleZh: $"换上背包升级装备：{names}",
                    ReasonZh: $"模拟换装后 DPS {dpsGain:+0.0;-0.0;0.0}%，EHP {ehpGain:+0.0;-0.0;0.0}%，{primaryElement}抗 {curElementRes:F0}%->{afterRes:F0}%",
                    SimulatedDpsGainPct: Math.Round(dpsGain, 1),
                    SimulatedEhpGainPct: Math.Round(ehpGain, 1),
                    SolvesBottleneck: solves));
            }
        }

        // 2) What-if allocate unspent passive point(s)
        var effectiveUnspent = Math.Max(unspentNormalPoints, character.AvailablePassivePoints);
        if (effectiveUnspent > 0)
        {
            var pPlan = PassiveTreeEngine.PlanPassiveStepsWithBudget(profile, character, stage, effectiveUnspent);
            if (pPlan.ActionableNow.Count > 0)
            {
                var applied = PassiveTreeEngine.ApplyPassiveStepsToClone(profile, character, pPlan.ActionableNow, effectiveUnspent);
                var afterP = StatCalculator.Compute(profile, applied.UpdatedCharacter);
                var dpsGain = stats.EstimatedDps > 0 ? (afterP.EstimatedDps - stats.EstimatedDps) * 100.0 / stats.EstimatedDps : 0;
                var ehpGain = stats.EstimatedEhp > 0 ? (afterP.EstimatedEhp - stats.EstimatedEhp) * 100.0 / stats.EstimatedEhp : 0;
                var nodes = string.Join(" -> ", applied.Steps.Where(s => s.Applied).Select(s => s.NameZh));
                if (!string.IsNullOrEmpty(nodes))
                {
                    recommendations.Add(new BossReadinessAction(
                        Priority: (dpsGap || lifeGap) ? 1 : 2,
                        Kind: "Passive",
                        TitleZh: $"分配 {applied.AppliedCount} 点天赋：{nodes}",
                        ReasonZh: $"模拟加点后 DPS {dpsGain:+0.0;-0.0;0.0}%，EHP {ehpGain:+0.0;-0.0;0.0}%",
                        SimulatedDpsGainPct: Math.Round(dpsGain, 1),
                        SimulatedEhpGainPct: Math.Round(ehpGain, 1),
                        SolvesBottleneck: dpsGain >= 5 || ehpGain >= 5));
                }
            }
        }

        // 3) What-if missing core gem / synergy
        if (missingCoreSkill || synergyGap)
        {
            var missingSetup = stage.SkillSetups.FirstOrDefault(s => !character.OwnedGems.Any(g => g.Enabled && g.GemId.Equals(s.SkillId, StringComparison.OrdinalIgnoreCase)));
            if (missingSetup is not null)
            {
                var spec = profile.FindGem(missingSetup.SkillId);
                var gemZh = spec is not null && !string.IsNullOrWhiteSpace(spec.NameZh) ? spec.NameZh : missingSetup.SkillId;
                recommendations.Add(new BossReadinessAction(
                    Priority: 1,
                    Kind: "Gem",
                    TitleZh: $"补齐核心技能宝石：{gemZh}",
                    ReasonZh: "缺少阶段核心输出/联动技能，补齐后可激活完整单体爆发循环",
                    SimulatedDpsGainPct: 30.0,
                    SimulatedEhpGainPct: 0.0,
                    SolvesBottleneck: true));
            }
        }

        // 4) What-if deterministic campaign reward (e.g. Beira +10% Cold Res before Geonor!)
        if (resGap || lifeGap)
        {
            var matchReward = stageRes.RewardRecommendations.FirstOrDefault(r =>
                r.Status == "Recommended"
                && ((resGap && r.BenefitZh.Contains("抗", StringComparison.Ordinal))
                    || (lifeGap && r.BenefitZh.Contains("生命", StringComparison.Ordinal))));
            if (matchReward is not null)
            {
                recommendations.Add(new BossReadinessAction(
                    Priority: 2,
                    Kind: "Reward",
                    TitleZh: $"先获取确定性章节奖励：{matchReward.TitleZh}",
                    ReasonZh: $"{matchReward.BenefitZh}（{matchReward.PrerequisiteZh}）",
                    SimulatedDpsGainPct: 0.0,
                    SimulatedEhpGainPct: 12.0,
                    SolvesBottleneck: true));
            }
        }

        if (resourceGap)
        {
            recommendations.Add(new BossReadinessAction(
                Priority: 2,
                Kind: "Flask",
                TitleZh: "升级魔力药瓶并检查蓝耗",
                ReasonZh: $"当前魔力上限 {stats.MaxMana:F0}，蓝瓶 Lv{character.ManaFlaskLevel}，长战线易缺蓝退化为普攻",
                SimulatedDpsGainPct: 10.0,
                SimulatedEhpGainPct: 0.0,
                SolvesBottleneck: true));
        }

        BossReadinessVerdict verdict;
        if (missingCoreSkill || brokenIssues.Count > 0)
            verdict = BossReadinessVerdict.MissingPrerequisites;
        else if (resGap || lifeGap || dpsGap || synergyGap || resourceGap)
            verdict = BossReadinessVerdict.Risky;
        else
            verdict = BossReadinessVerdict.Ready;

        var top3 = recommendations
            .OrderBy(r => r.Priority)
            .ThenByDescending(r => r.SolvesBottleneck)
            .ThenByDescending(r => r.SimulatedDpsGainPct + r.SimulatedEhpGainPct)
            .Take(3)
            .ToList();

        return new BossReadinessReport(
            BossId: bossId,
            BossNameZh: bossNameZh,
            PrimaryElement: primaryElement,
            Verdict: verdict,
            BlocksCampaign: false, // Advisory-only: never permanently blocks campaign!
            StateVersion: character.StateVersion,
            Power: power,
            EvidenceSummary: evidence,
            MissingDataFields: missing,
            TopRecommendations: top3);
    }

    public static PostFightDiagnosis DiagnosePostFight(
        string bossNameZh,
        string primaryElement,
        CombatTelemetrySummary? telemetry,
        CharacterState character,
        ComputedCharacterStats stats,
        string? previousCauseKey = null)
    {
        var causes = new List<PostFightRootCauseKind>();
        var diag = new List<string>();
        var fixes = new List<string>();

        if (telemetry is null || (telemetry.AttacksDispatched == 0 && telemetry.HazardsTotal == 0 && !telemetry.PlayerDied && !telemetry.BossDefeated))
        {
            var key = $"{bossNameZh}:InsufficientEvidence";
            return new PostFightDiagnosis(
                bossNameZh, PostFightRootCauseKind.InsufficientEvidence, key,
                string.Equals(key, previousCauseKey, StringComparison.Ordinal),
                [PostFightRootCauseKind.InsufficientEvidence],
                ["缺少有效战斗遥测数据，无法归因失败原因"],
                ["先采集包含攻击命中、危险响应和血蓝轨迹的战斗记录"],
                ShouldRecomputeGear: false);
        }

        if (telemetry.AttacksDispatched == 0 && telemetry.MinionDamageDealt == 0 && !telemetry.BossDefeated)
        {
            if (telemetry.TargetTemporarilyMissingEvents > 0)
            {
                causes.Add(PostFightRootCauseKind.TargetTemporarilyMissing);
                diag.Add($"目标期间暂时不可见/消失 {telemetry.TargetTemporarilyMissingEvents} 次，未将其误判为击杀或装备问题");
                fixes.Add("保持安全等待/巡航直到目标重新出现，切勿把目标暂失记为击杀");
            }
            else
            {
                causes.Add(PostFightRootCauseKind.NoEffectiveAction);
                diag.Add("整场未派发有效攻击动作且无召唤物伤害（可能缺可用技能槽、焦点丢失或目标持续不可选中）");
                fixes.Add("检查技能栏绑定与焦点权限，确认至少有一个非 LMB 可用输出技能或有效召唤物");
            }
        }

        if (!telemetry.PlayerDied && telemetry.MinionDeaths >= 2 && (telemetry.MinionDowntimeMs >= 1500 || !telemetry.BossDefeated))
        {
            causes.Add(PostFightRootCauseKind.MinionLoss);
            diag.Add($"角色存活但召唤物损失严重（阵亡 {telemetry.MinionDeaths} 次，输出空窗 {telemetry.MinionDowntimeMs}ms），主因为召唤物生存/抗性不足而非角色死亡");
            fixes.Add("优先补充召唤物生命/元素抗性天赋（邪恶修补/静默守护）或肉盾辅助，并保持安全风筝等待复活");
        }

        if (!telemetry.BossDefeated && telemetry.TargetTemporarilyMissingEvents >= 2 && causes.Count == 0)
        {
            causes.Add(PostFightRootCauseKind.TargetTemporarilyMissing);
            diag.Add($"首领期间多次暂失/转阶段（{telemetry.TargetTemporarilyMissingEvents} 次），不能误报击杀");
            fixes.Add("维持安全走位等待目标重现后再继续输出");
        }

        if (telemetry.AttacksDispatched >= 4 && telemetry.HitsDamaged * 100.0 / telemetry.AttacksDispatched < 55.0)
        {
            var hitPct = telemetry.HitsDamaged * 100.0 / telemetry.AttacksDispatched;
            causes.Add(PostFightRootCauseKind.LowHitRate);
            diag.Add($"有效命中率偏低（仅 {hitPct:F0}%，{telemetry.HitsDamaged}/{telemetry.AttacksDispatched}），并非装备数值不足");
            fixes.Add("检查弹道类型配置、提前量与视线遮挡，先修正瞄准再评估换装");
        }

        if (telemetry.SynergyOpportunities >= 2 && telemetry.SynergyTriggersConfirmed == 0)
        {
            causes.Add(PostFightRootCauseKind.SynergyNotTriggered);
            diag.Add($"存在 {telemetry.SynergyOpportunities} 次技能联动窗口但实际触发 0 次（前置与触发技能未形成配合）");
            fixes.Add("检查引雷针/冰晶前置位置与触发技能站位距离，确认目标未移出作用范围");
        }

        if (telemetry.AttacksDispatched >= 4 && telemetry.BasicFallbackSwings * 100.0 / telemetry.AttacksDispatched >= 35.0)
        {
            causes.Add(PostFightRootCauseKind.ResourceStarvation);
            diag.Add($"持续缺蓝（{telemetry.BasicFallbackSwings}/{telemetry.AttacksDispatched} 次被迫降级为普攻兜底）");
            fixes.Add("优先升级魔力药瓶、降低辅助蓝耗或补充击杀回蓝/回蓝词缀");
        }

        if (telemetry.HazardsHit > 0 || telemetry.HazardsDodgeFailedHit > 0)
        {
            causes.Add(PostFightRootCauseKind.LateHazardResponse);
            diag.Add($"地面危险技能吃伤 {telemetry.HazardsHit} 次（其中派发躲避仍被命中 {telemetry.HazardsDodgeFailedHit} 次），主因是危险响应晚或落点受地形限制");
            fixes.Add("保持高移速鞋并提前留出开阔风筝空间，避免贴墙战斗");
        }

        if ((telemetry.PlayerDied || telemetry.MinPlayerHpPct < 30.0) && telemetry.HazardsHit == 0)
        {
            causes.Add(PostFightRootCauseKind.DefenseGap);
            diag.Add($"非地面技能失误下生存承压（最低血线 {telemetry.MinPlayerHpPct:F0}%），主要元素为 {primaryElement}");
            fixes.Add($"针对性补足 {primaryElement} 抗性与最大生命（当前 HP={stats.MaxLife:F0}）");
        }

        if (!telemetry.BossDefeated && telemetry.DurationSec >= 6.0 && telemetry.BossHpPerSec <= 2.5
            && !causes.Contains(PostFightRootCauseKind.LowHitRate)
            && !causes.Contains(PostFightRootCauseKind.NoEffectiveAction)
            && !causes.Contains(PostFightRootCauseKind.ResourceStarvation))
        {
            causes.Add(PostFightRootCauseKind.LowDps);
            diag.Add($"命中与资源正常但输出不足（{telemetry.BossHpPerSec:F2}% 血量/秒），存在构筑或武器等级缺口");
            fixes.Add("优先升级主武器/核心宝石等级，并核对当前阶段天赋大点");
        }

        var primary = causes.Count > 0 ? causes[0] : PostFightRootCauseKind.Healthy;
        if (primary == PostFightRootCauseKind.Healthy)
            diag.Add($"战斗健康（耗时 {telemetry.DurationSec:F1}s，最低血线 {telemetry.MinPlayerHpPct:F0}%）");

        var causeKey = $"{bossNameZh}:{primary}:{string.Join(",", causes)}";
        var isDup = !string.IsNullOrEmpty(previousCauseKey) && string.Equals(causeKey, previousCauseKey, StringComparison.Ordinal);
        bool shouldRecomputeGear = !isDup && primary is PostFightRootCauseKind.DefenseGap or PostFightRootCauseKind.LowDps or PostFightRootCauseKind.ResourceStarvation;

        return new PostFightDiagnosis(
            BossNameZh: bossNameZh,
            PrimaryCause: primary,
            CauseKey: causeKey,
            IsDuplicateOfPrevious: isDup,
            ContributingCauses: causes.Count > 0 ? causes : [PostFightRootCauseKind.Healthy],
            DiagnosisZh: diag,
            ActionableFixesZh: fixes,
            ShouldRecomputeGear: shouldRecomputeGear);
    }
}
