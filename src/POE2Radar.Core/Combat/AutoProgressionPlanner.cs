using POE2Radar.Core.BuildEngine;

namespace POE2Radar.Core.Combat;

public sealed record PlannedPassiveStep(
    string NodeId,
    string Name,
    string NameZh,
    string Kind,
    int PointCost,
    string ReasonZh,
    bool ActionableNow = false,
    string OfficialTreeNodeId = "",
    string ChosenAttribute = "");

public sealed record PlannedEquipmentSwap(
    EquipmentSlot Slot,
    string CandidateName,
    string CurrentName,
    bool ShouldEquip,
    double ScoreDelta,
    double DpsDeltaPct,
    double EhpDeltaPct,
    int NewlyBrokenRequirements,
    bool ResistanceCapBreached,
    string ReasonZh,
    string ItemId = "",
    bool IsComboSwap = false,
    string ComboPartnerItemId = "",
    string TradeoffZh = "");

public sealed record PlannedSkillLink(
    string SkillId,
    string Name,
    string NameZh,
    string BoundKey,
    string Role,
    bool Unlocked,
    IReadOnlyList<string> SupportsZh,
    string SynergyGroup = "",
    string SynergyRole = "None");

public sealed record AutoProgressionPlan(
    string BuildProfileId,
    string BuildNameZh,
    string StageId,
    string StageNameZh,
    int CharacterLevel,
    int UnspentPassivePoints,
    IReadOnlyList<PlannedSkillLink> SkillPlan,
    IReadOnlyList<PlannedPassiveStep> PassivePlan,
    IReadOnlyList<PlannedEquipmentSwap> EquipmentSwaps,
    IReadOnlyList<CombatSkillRule> GeneratedRotation,
    string PlanId = "",
    int InputStateVersion = 1,
    string DataSource = "unknown",
    string RecommendedStageId = "",
    string RecommendedStageNameZh = "",
    bool IsStageTransitionBlocked = false,
    IReadOnlyList<string>? TransitionBlockersZh = null,
    IReadOnlyList<GrowthActionRecommendation>? PrepSteps = null,
    IReadOnlyList<GrowthActionRecommendation>? RewardRecommendations = null,
    IReadOnlyList<PlannedPassiveStep>? ActionablePassiveSteps = null,
    IReadOnlyList<PlannedPassiveStep>? PreviewPassiveSteps = null,
    IReadOnlyDictionary<EquipmentSlot, string>? SelectedEquipmentItemIds = null,
    IReadOnlyList<GearAcquisitionTarget>? GearAcquisitionTargets = null,
    CombatPowerAssessment? CombatPower = null,
    IReadOnlyList<string>? MissingFields = null,
    IReadOnlyList<string>? InvalidationTriggers = null,
    IReadOnlyList<string>? WarningsZh = null);

/// <summary>
/// Single unified auto-progression planner bridging BuildEngine presets, PassiveTreeEngine,
/// EquipmentEvaluator, StageResolver, CombatPowerAndBossEvaluator, and UnifiedCombatService.
/// Eliminates duplicate keybinding/passive/gear scoring across BuildApi, Web API, and scripts.
/// </summary>
public static class AutoProgressionPlanner
{
    private static readonly string[] DefaultInvalidationTriggers =
    [
        "level_up", "area_or_quest_change", "reward_obtained",
        "skill_bar_changed", "equipment_changed", "passive_points_changed",
        "manual_config_changed", "encounter_finished"
    ];

    public static AutoProgressionPlan BuildPlan(
        BuildProfile profile,
        CharacterState character,
        IReadOnlyList<EquipmentItem>? bagCandidates,
        AutoProgressionPolicy policy,
        int unspentPassivePoints = 0,
        int unspentAscendancyPoints = 0,
        POE2Radar.Core.PassiveTree.PassiveTreeData? officialTree = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(policy);

        // Compute strictly on an immutable clone!
        var snap = character.Clone();
        var effectiveUnspent = Math.Max(0, unspentPassivePoints > 0 ? unspentPassivePoints : snap.AvailablePassivePoints);
        var effectiveAscUnspent = Math.Max(0, unspentAscendancyPoints > 0 ? unspentAscendancyPoints : snap.AvailableAscendancyPoints);
        var effectiveBag = bagCandidates ?? snap.BagCandidates;

        // 1) Dynamic stage resolution (Recommended vs Executable + Transition gates + Rewards)
        var stageRes = StageResolver.ResolveDetailed(profile, snap);
        var execStage = stageRes.ExecutableStage;
        var recStage = stageRes.RecommendedStage;

        // 2) Synergy-aware skill plan & combat rotation from executable stage
        var (skillLinks, rotation) = PlanSkillsAndRotation(profile, execStage, snap);

        // 3) Budget-separated passive plan (ActionableNow strictly <= effectiveUnspent; FuturePreview separate!)
        var passiveBudget = PassiveTreeEngine.PlanPassiveStepsWithBudget(
            profile, snap, execStage, effectiveUnspent, effectiveAscUnspent, previewCount: 5, officialTree: officialTree);

        var actionableSteps = passiveBudget.ActionableNow
            .Select(s => new PlannedPassiveStep(s.NodeId, s.Name, s.NameZh, s.Kind, s.PointCost, s.ReasonZh, ActionableNow: true, s.OfficialTreeNodeId, s.ChosenAttribute))
            .ToList();
        var previewSteps = passiveBudget.FuturePreview
            .Select(s => new PlannedPassiveStep(s.NodeId, s.Name, s.NameZh, s.Kind, s.PointCost, s.ReasonZh, ActionableNow: false, s.OfficialTreeNodeId, s.ChosenAttribute))
            .ToList();
        // Keep legacy PassivePlan populated with actionable + preview so existing callers keep working cleanly!
        var combinedPassives = actionableSteps.Concat(previewSteps).ToList();

        // 4) Unified gear optimizer (single + dual-ring dedup + bounded 2-item combo + unarmed guards)
        var gearPlan = EquipmentEvaluator.EvaluateBestGearPlan(
            profile, snap, effectiveBag, execStage,
            minScoreGain: policy.MinEquipmentScoreGain,
            requireZeroBrokenRequirements: policy.RequireZeroBrokenRequirements,
            requireResistanceSafe: policy.RequireResistanceSafe);

        var swaps = gearPlan.EvaluatedSwaps.Select(e => new PlannedEquipmentSwap(
            Slot: e.Slot,
            CandidateName: e.CandidateName,
            CurrentName: e.CurrentName,
            ShouldEquip: policy.AutoEquipUpgrades && e.ShouldEquip,
            ScoreDelta: e.ScoreDelta,
            DpsDeltaPct: e.DpsDeltaPct,
            EhpDeltaPct: e.EhpDeltaPct,
            NewlyBrokenRequirements: e.NewlyBrokenRequirements,
            ResistanceCapBreached: e.ResistanceCapBreached,
            ReasonZh: e.ReasonZh,
            ItemId: e.ItemId,
            IsComboSwap: e.IsComboSwap,
            ComboPartnerItemId: e.ComboPartnerItemId,
            TradeoffZh: e.TradeoffZh)).ToList();

        // 5) Decomposed combat power assessment
        var power = CombatPowerAndBossEvaluator.EvaluateCombatPower(profile, snap, stageRes);

        var warningsZh = passiveBudget.Errors.Select(e => e.Zh)
            .Concat(passiveBudget.Warnings.Select(w => w.Zh))
            .ToList();

        var planId = $"{profile.Id}:{execStage.Id}:v{snap.StateVersion}:lv{snap.Level}:p{effectiveUnspent}";

        return new AutoProgressionPlan(
            BuildProfileId: profile.Id,
            BuildNameZh: string.IsNullOrWhiteSpace(profile.NameZh) ? profile.Name : profile.NameZh,
            StageId: execStage.Id,
            StageNameZh: string.IsNullOrWhiteSpace(execStage.NameZh) ? execStage.Name : execStage.NameZh,
            CharacterLevel: snap.Level,
            UnspentPassivePoints: effectiveUnspent,
            SkillPlan: skillLinks,
            PassivePlan: combinedPassives,
            EquipmentSwaps: swaps,
            GeneratedRotation: rotation,
            PlanId: planId,
            InputStateVersion: snap.StateVersion,
            DataSource: snap.DataSource,
            RecommendedStageId: recStage.Id,
            RecommendedStageNameZh: string.IsNullOrWhiteSpace(recStage.NameZh) ? recStage.Name : recStage.NameZh,
            IsStageTransitionBlocked: stageRes.IsBlockedFromRecommended,
            TransitionBlockersZh: stageRes.TransitionBlockers.Select(b => b.Zh).ToArray(),
            PrepSteps: stageRes.ShortestPrepSteps,
            RewardRecommendations: stageRes.RewardRecommendations,
            ActionablePassiveSteps: actionableSteps,
            PreviewPassiveSteps: previewSteps,
            SelectedEquipmentItemIds: gearPlan.SelectedItemIds,
            GearAcquisitionTargets: gearPlan.AcquisitionTargets,
            CombatPower: power,
            MissingFields: power.MissingInputs,
            InvalidationTriggers: DefaultInvalidationTriggers,
            WarningsZh: warningsZh);
    }

    /// <summary>
    /// Applies ONLY legal, budget-bounded actionable passive allocations and the EXACT canonical
    /// selected equipment IDs from <see cref="BuildPlan"/> onto a cloned <see cref="CharacterState"/>.
    /// Idempotent (never double-deducts points) and preserves original state for rollback.
    /// </summary>
    public static (CharacterState Updated, int PassivesAllocated, int ItemsEquipped) ApplyPlanToCharacterState(
        BuildProfile profile,
        CharacterState current,
        IReadOnlyList<EquipmentItem>? bagCandidates,
        AutoProgressionPolicy policy,
        int unspentPassivePoints,
        int unspentAscendancyPoints = 0)
    {
        var working = current.Clone();
        var effectiveBag = bagCandidates ?? working.BagCandidates;
        var plan = BuildPlan(profile, working, effectiveBag, policy, unspentPassivePoints, unspentAscendancyPoints);
        int passivesApplied = 0;
        int itemsApplied = 0;

        // 1) Apply ONLY ActionableNow passive steps within exact legal budget (never preview steps!)
        if (policy.AutoAllocatePassives && unspentPassivePoints > 0 && plan.ActionablePassiveSteps is { Count: > 0 })
        {
            var budgetSteps = plan.ActionablePassiveSteps
                .Select(s => new PlannedPassiveBudgetStep(
                    s.NodeId, s.OfficialTreeNodeId, !string.IsNullOrEmpty(s.OfficialTreeNodeId),
                    s.Name, s.NameZh, s.Kind, IsAscendancy: s.Kind.StartsWith("Ascendancy", StringComparison.OrdinalIgnoreCase),
                    s.PointCost, s.NodeId, s.PointCost, s.ChosenAttribute, s.ReasonZh))
                .ToList();
            var applied = PassiveTreeEngine.ApplyPassiveStepsToClone(profile, working, budgetSteps, unspentPassivePoints, unspentAscendancyPoints);
            working = applied.UpdatedCharacter;
            passivesApplied = applied.AppliedCount;
        }

        // 2) Apply the EXACT canonical SelectedEquipmentItemIds computed by GearOptimizationPlan!
        if (policy.AutoEquipUpgrades && effectiveBag is { Count: > 0 } && plan.SelectedEquipmentItemIds is { Count: > 0 })
        {
            var bagById = new Dictionary<string, EquipmentItem>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < effectiveBag.Count; i++)
            {
                var item = effectiveBag[i];
                if (item is null) continue;
                var id = string.IsNullOrWhiteSpace(item.Id) ? $"bag_{item.Slot}_{i}" : item.Id;
                bagById.TryAdd(id, item);
            }

            foreach (var (slot, itemId) in plan.SelectedEquipmentItemIds)
            {
                if (!bagById.TryGetValue(itemId, out var cand)) continue;
                var cloned = cand.Clone();
                cloned.Slot = slot;
                working.EquippedItems[slot] = cloned;
                itemsApplied++;
            }
        }

        // If unarmed stage became executable and unarmed keystone is allocated, empty hands cleanly
        var afterStage = StageResolver.ResolveDetailed(profile, working);
        working.LastExecutableStageId = afterStage.ExecutableStage.Id;
        if (afterStage.ExecutableStage.RequireUnarmed
            && !string.IsNullOrWhiteSpace(profile.Scaling.UnarmedKeystoneNodeId)
            && working.AllocatedPassiveIds.Contains(profile.Scaling.UnarmedKeystoneNodeId, StringComparer.OrdinalIgnoreCase))
        {
            working.EquippedItems.Remove(EquipmentSlot.MainHand);
            working.EquippedItems.Remove(EquipmentSlot.OffHand);
        }

        if (passivesApplied > 0 || itemsApplied > 0)
            working.StateVersion = Math.Max(working.StateVersion, current.StateVersion + 1);

        return (working, passivesApplied, itemsApplied);
    }

    public static (List<PlannedSkillLink> Links, List<CombatSkillRule> Rotation) PlanSkillsAndRotation(
        BuildProfile profile,
        BuildStage stage,
        CharacterState character)
    {
        var links = new List<PlannedSkillLink>();
        var rotation = new List<CombatSkillRule>();
        var usedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var isRanged = IsRangedProfile(profile);
        var maxRange = isRanged ? 44f : 22f;
        string[] fallbackKeys = ["Q", "W", "E", "R", "T"];
        int fbIdx = 0;
        var hasOwnedList = character.OwnedGems.Count > 0;
        var ownedEnabled = new HashSet<string>(
            character.OwnedGems.Where(g => g.Enabled).Select(g => g.GemId),
            StringComparer.OrdinalIgnoreCase);

        string TakeKey(string pref)
        {
            if (usedKeys.Add(pref)) return pref;
            while (fbIdx < fallbackKeys.Length)
            {
                var c = fallbackKeys[fbIdx++];
                if (usedKeys.Add(c)) return c;
            }
            return pref;
        }

        foreach (var setup in stage.SkillSetups.OrderBy(s => s.Priority))
        {
            var gem = profile.FindGem(setup.SkillId);
            if (gem is null || gem.Kind == GemKind.Support || gem.Kind == GemKind.Spirit)
                continue;

            var role = setup.Purpose switch
            {
                GemRole.Clear when !usedKeys.Contains("RMB") => "clear",
                GemRole.Boss when !usedKeys.Contains("Q") => "combo",
                GemRole.Boss or GemRole.Offense => "burst",
                GemRole.Defense => "buff",
                _ => "combo",
            };
            var key = role switch
            {
                "clear" => TakeKey("RMB"),
                "combo" => TakeKey("Q"),
                "burst" => TakeKey("W"),
                "buff" => TakeKey("R"),
                _ => TakeKey("E"),
            };
            var supports = setup.SupportOrder
                .Select(id => profile.FindGem(id))
                .Where(g => g is not null)
                .Select(g => string.IsNullOrWhiteSpace(g!.NameZh) ? g.Name : g.NameZh)
                .ToArray();

            var unlocked = gem.UnlockLevel <= character.Level && (!hasOwnedList || ownedEnabled.Contains(gem.Id));
            var (synGroup, synRole, synMin, synMax, synMinD, synMaxD, reqFrozen) = ResolveSkillSynergyMetadata(gem);
            var (skillCategory, reqSac, reqCorpse, minAliveMinions, noRecastPersist) = ResolveMinionSkillMetadata(gem);

            links.Add(new PlannedSkillLink(
                gem.Id,
                gem.Name,
                string.IsNullOrWhiteSpace(gem.NameZh) ? gem.Name : gem.NameZh,
                key,
                role,
                unlocked,
                supports,
                synGroup,
                synRole));

            if (unlocked)
            {
                rotation.Add(new CombatSkillRule
                {
                    Name = gem.Name,
                    Key = key,
                    Role = role,
                    CooldownMs = skillCategory switch
                    {
                        "Offering" => 5500,
                        "Curse" => 5000,
                        _ => role switch { "buff" => 6000, "burst" => 4200, "combo" => 2400, _ => 0 }
                    },
                    MinManaPct = role == "clear" ? 8f : 12f,
                    MaxRange = synMaxD > 0 ? Math.Max(maxRange, synMaxD) : maxRange,
                    HoldMs = 85,
                    Priority = skillCategory switch
                    {
                        "Offering" => 90,
                        "Curse" => 84,
                        _ => role switch { "buff" => 92, "burst" => 88, "combo" => 82, _ => 68 }
                    },
                    BossOrRareOnly = setup.BossOnly || role == "burst" || skillCategory is "Offering" or "Curse",
                    // Never speculate projectile speed on recommended rules; live/sim delivery comes strictly from observed skill-bar evidence.
                    DeliveryKind = SkillDeliveryKind.Unknown,
                    ProjectileSpeed = 0f,
                    SynergyGroup = synGroup,
                    SynergyRole = synRole,
                    SynergyMinSetups = synMin,
                    SynergyMaxSetups = synMax,
                    SynergyExpiryMs = 6000,
                    SynergyMinDist = synMinD,
                    SynergyMaxDist = synMaxD,
                    RequiresTargetFrozen = reqFrozen,
                    SkillCategory = skillCategory,
                    RequiresMinionSacrifice = reqSac,
                    RequiresCorpse = reqCorpse,
                    MinAliveMinions = minAliveMinions,
                    DoNotRecastWhilePersistentActive = noRecastPersist,
                });
            }
        }

        // Always append a 0-mana non-LMB basic fallback so low-mana never walks into monsters
        var isMinionProfile = string.Equals(profile.Scaling.PrimaryOffenseMode, "Minion", StringComparison.OrdinalIgnoreCase);
        var basicKey = TakeKey("T");
        rotation.Add(new CombatSkillRule
        {
            Name = isMinionProfile ? "Sceptre / Bolt (Basic)" : isRanged ? "Bow Shot (Basic)" : "Unarmed / Basic Strike",
            Key = basicKey,
            Role = "basic",
            CooldownMs = 0,
            MinManaPct = 0f,
            MaxRange = isRanged || isMinionProfile ? 44f : 14f,
            HoldMs = 80,
            Priority = 15,
            DeliveryKind = SkillDeliveryKind.Unknown,
            ProjectileSpeed = 0f,
            SkillCategory = "DirectDamage",
        });

        return (links, rotation);
    }

    private static (string Category, bool ReqSacrifice, bool ReqCorpse, int MinAliveMinions, bool NoRecastPersistent)
        ResolveMinionSkillMetadata(GemSpec gem)
    {
        return gem.Id.ToLowerInvariant() switch
        {
            "pain_offering" => ("Offering", true, false, 2, false),
            "flammability" or "vulnerability" or "enfeeble" => ("Curse", false, false, 0, false),
            "unearth" => ("TemporarySummon", false, false, 0, false),
            "skeletal_warrior" or "skeletal_sniper" or "skeletal_arsonist" => ("PersistentSummon", false, false, 0, true),
            _ when gem.Tags.Any(t => string.Equals(t, "Offering", StringComparison.OrdinalIgnoreCase)) => ("Offering", true, false, 1, false),
            _ when gem.Tags.Any(t => string.Equals(t, "Curse", StringComparison.OrdinalIgnoreCase)) => ("Curse", false, false, 0, false),
            _ when gem.Tags.Any(t => string.Equals(t, "Persistent", StringComparison.OrdinalIgnoreCase)) => ("PersistentSummon", false, false, 0, true),
            _ => ("DirectDamage", false, false, 0, false),
        };
    }

    private static (string Group, string Role, int MinSetups, int MaxSetups, float MinDist, float MaxDist, bool ReqFrozen)
        ResolveSkillSynergyMetadata(GemSpec gem)
    {
        return gem.Id.ToLowerInvariant() switch
        {
            "lightning_rod" => ("la_rod_chain", "Setup", 1, 3, 0f, 44f, false),
            "lightning_arrow" => ("la_rod_chain", "Trigger", 1, 3, 0f, 46f, false),
            "frost_bomb" => ("la_rod_chain", "Maintain", 0, 1, 0f, 42f, false),
            "frozen_locus" => ("hollow_palm_ice", "Setup", 1, 1, 0f, 20f, false),
            "glacial_cascade" => ("hollow_palm_ice", "Consume", 1, 1, 12f, 24f, false),
            "ice_strike" => ("hollow_palm_ice", "Maintain", 0, 0, 0f, 12f, false),
            "shattering_palm" => ("hollow_palm_ice", "Payoff", 0, 0, 0f, 18f, true),
            _ => ("", "None", 0, 0, 0f, 0f, false),
        };
    }

    public static bool IsRangedProfile(BuildProfile profile)
        => profile.PrimaryWeaponTypes.Any(w =>
               w.Contains("Bow", StringComparison.OrdinalIgnoreCase)
               || w.Contains("Crossbow", StringComparison.OrdinalIgnoreCase)
               || w.Contains("Wand", StringComparison.OrdinalIgnoreCase)
               || w.Contains("Staff", StringComparison.OrdinalIgnoreCase)
               || w.Contains("Sceptre", StringComparison.OrdinalIgnoreCase))
           || profile.ArchetypeTags.Any(t =>
               t.Contains("Ranged", StringComparison.OrdinalIgnoreCase)
               || t.Contains("Bow", StringComparison.OrdinalIgnoreCase)
               || t.Contains("Projectile", StringComparison.OrdinalIgnoreCase)
               || t.Contains("Spell", StringComparison.OrdinalIgnoreCase)
               || t.Contains("Minion", StringComparison.OrdinalIgnoreCase));
}
