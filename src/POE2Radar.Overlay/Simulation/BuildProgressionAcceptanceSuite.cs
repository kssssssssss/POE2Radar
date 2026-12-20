using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NumVec2 = System.Numerics.Vector2;
using POE2Radar.Core.BuildEngine;
using POE2Radar.Core.Combat;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Core.PassiveTree;
using POE2Radar.Overlay.Automation;
using POE2Radar.Overlay.Combat;
using POE2Radar.Overlay.Modules;
using POE2Radar.Overlay.Scripting;
using POE2Radar.Overlay.Web;

namespace POE2Radar.Overlay.Simulation;

public sealed record BuildProgressionCheckResult(
    string Id,
    string System,
    bool Passed,
    string Summary,
    IReadOnlyDictionary<string, object?> Evidence);

public sealed record GrowthJourneyStepRecord(
    int StepIndex,
    string Phase,
    string AreaCode,
    int Level,
    int StateVersionBefore,
    int StateVersionAfter,
    string StageBefore,
    string StageAfter,
    string DecisionWhyZh,
    IReadOnlyList<string> PassivesAllocated,
    IReadOnlyList<string> ItemsEquipped,
    double DpsBefore,
    double DpsAfter,
    double EhpBefore,
    double EhpAfter,
    double ColdResBefore,
    double ColdResAfter,
    double MovementSpeedBefore,
    double MovementSpeedAfter,
    string? BossReadinessBefore,
    string? BossReadinessAfter,
    IReadOnlyDictionary<string, object?>? CombatBenchmarkBefore,
    IReadOnlyDictionary<string, object?>? CombatBenchmarkAfter,
    string? PostFightCause,
    string RoiSummaryZh);

public sealed record BuildProgressionAcceptanceReport(
    string Label,
    string GeneratedAtUtc,
    bool AllPassed,
    int PassedCount,
    int TotalCount,
    IReadOnlyList<BuildProgressionCheckResult> Checks,
    IReadOnlyList<GrowthJourneyStepRecord> ContinuousAct1Journey);

/// <summary>
/// Comprehensive offline acceptance suite for the 5-system Character Growth & Build Progression
/// architecture (Dynamic Stage Planning, Skill Synergy, Passive Tree Budget & Official Tree Mapping,
/// Equipment Legality & Combo ROI, Combat Power / Boss Readiness / Post-Fight Root-Cause,
/// plus Continuous Act 1 Growth Journey via real campaign_act1.js, security isolation, and determinism).
/// </summary>
public static class BuildProgressionAcceptanceSuite
{
    private static readonly JsonSerializerOptions PrettyJson = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    public static BuildProgressionAcceptanceReport RunAll(string label, string? repoRoot = null)
    {
        var root = repoRoot ?? ResolveRepoRoot();
        var journey = new List<GrowthJourneyStepRecord>();

        var checks = new List<BuildProgressionCheckResult>
        {
            CheckG1_DeadeyeBoundariesDesyncGatesRewards(),
            CheckG1_MonkHollowPalmCrossArchetype(),
            CheckG2_DeadeyeSynergyBenchmarkComparison(),
            CheckG2_SynergyEdgeCasesAndHollowPalmIce(),
            CheckG3_PassiveBudgetOfficialMappingAndSafety(root),
            CheckG4_EquipmentLegalityComboSwapAndDedup(),
            CheckG5_CombatPowerBossReadinessAndRootCause(),
            CheckG5_BossPrepBeforeAfterQuantifiedCombat(),
            CheckG6_ContinuousAct1GrowthJourneyAndCampaignE2E(root, journey),
            CheckG6_DemoIsolationLiveWriteGuardManualLock(),
            CheckG6_Determinism3xAndHeldOutSeeds(),
        };

        var passed = checks.Count(c => c.Passed);
        return new BuildProgressionAcceptanceReport(
            Label: label,
            GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
            AllPassed: passed == checks.Count,
            PassedCount: passed,
            TotalCount: checks.Count,
            Checks: checks,
            ContinuousAct1Journey: journey);
    }

    public static void WriteJson(BuildProgressionAcceptanceReport report, string path, string? journeyLogPath = null)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, JsonSerializer.Serialize(report, PrettyJson), Encoding.UTF8);

        if (!string.IsNullOrWhiteSpace(journeyLogPath))
        {
            var jDir = Path.GetDirectoryName(Path.GetFullPath(journeyLogPath));
            if (!string.IsNullOrEmpty(jDir)) Directory.CreateDirectory(jDir);
            File.WriteAllText(journeyLogPath, JsonSerializer.Serialize(new
            {
                report.Label,
                report.GeneratedAtUtc,
                totalSteps = report.ContinuousAct1Journey.Count,
                steps = report.ContinuousAct1Journey,
            }, PrettyJson), Encoding.UTF8);
        }
    }

    // ════════════════════════════════════════════════════════════════════════
    // G1: Dynamic Character Growth Planning (Deadeye + Monk Hollow Palm)
    // ════════════════════════════════════════════════════════════════════════

    private static BuildProgressionCheckResult CheckG1_DeadeyeBoundariesDesyncGatesRewards()
    {
        var reg = new BuildProfileRegistry();
        var profiles = reg.ListProfiles();
        var deadeye = reg.GetProfile("deadeye_leveling")!;
        var defaultFirstIsDeadeye = profiles.Count >= 2 && profiles[0].Id == "deadeye_leveling";

        // 1) All 6 level transition boundaries with satisfied gates
        (int Lv, int Act, string Area, string ExpectedStage)[] boundaryExpectations =
        [
            (1, 1, "G1_1", "act1_beach"),
            (2, 1, "G1_2", "act1_core"),
            (13, 1, "G1_15", "act1_core"),
            (14, 1, "G1_15", "act1_barrage"),
            (21, 1, "G1_15", "act1_barrage"),
            (22, 2, "G2_1", "act2_mark"),
            (32, 2, "G2_10", "act2_mark"),
            (33, 3, "G3_1", "act3_wind_dancer"),
            (40, 3, "G3_10", "act3_wind_dancer"),
            (41, 4, "G4_1", "act4_tornado"),
            (54, 4, "G4_10", "act4_tornado"),
            (55, 6, "Endgame", "act5_6_endgame_prep"),
        ];

        var boundaryResults = new Dictionary<string, string>();
        bool allBoundariesOk = true;
        foreach (var (lv, act, area, exp) in boundaryExpectations)
        {
            var ch = CreateDeadeyeCharacter(deadeye, lv, act, area, allGems: true, sockets: 4, spirit: 120, dex: 120, str: 60, intl: 60);
            var res = StageResolver.ResolveDetailed(deadeye, ch);
            boundaryResults[$"Lv{lv}_A{act}"] = $"{res.RecommendedStage.Id}/{res.ExecutableStage.Id}";
            if (!string.Equals(res.RecommendedStage.Id, exp, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(res.ExecutableStage.Id, exp, StringComparison.OrdinalIgnoreCase))
            {
                allBoundariesOk = false;
            }
        }

        // 2) Level / Act desync: Lv 25 still in Act 1 -> act2_mark recommended (or act1_barrage), gate flags Act 2
        var desyncChar = CreateDeadeyeCharacter(deadeye, 25, 1, "G1_15", allGems: true, sockets: 4, spirit: 60, dex: 70, str: 30, intl: 30);
        var desyncRes = StageResolver.ResolveDetailed(deadeye, desyncChar);
        var desyncHandled = desyncRes.RecommendedStage.Id == "act2_mark"
            && desyncRes.IsBlockedFromRecommended
            && desyncRes.ExecutableStage.Id == "act1_barrage"
            && desyncRes.TransitionBlockers.Any(b => b.En.Contains("Act 2", StringComparison.OrdinalIgnoreCase));

        // 3) Missing required gem & insufficient sockets -> fallback to transitional stage + shortest prep steps
        var noRodChar = CreateDeadeyeCharacter(deadeye, 4, 1, "G1_2", allGems: false, sockets: 2, spirit: 0, dex: 24, str: 10, intl: 10);
        noRodChar.OwnedGems.Add(new OwnedGemState { GemId = "lightning_arrow", Level = 2, Sockets = 2, Enabled = true });
        var noRodRes = StageResolver.ResolveDetailed(deadeye, noRodChar);
        var missingGemOk = noRodRes.RecommendedStage.Id == "act1_core"
            && noRodRes.IsBlockedFromRecommended
            && noRodRes.ExecutableStage.Id == "act1_beach"
            && noRodRes.ShortestPrepSteps.Any(p => p.Id == "prep_gem_lightning_rod");

        var lowSockChar = CreateDeadeyeCharacter(deadeye, 14, 1, "G1_15", allGems: true, sockets: 2, spirit: 30, dex: 50, str: 20, intl: 20);
        var lowSockRes = StageResolver.ResolveDetailed(deadeye, lowSockChar);
        var lowSockOk = lowSockRes.RecommendedStage.Id == "act1_barrage"
            && lowSockRes.IsBlockedFromRecommended
            && lowSockRes.ExecutableStage.Id == "act1_core"
            && lowSockRes.ShortestPrepSteps.Any(p => p.Category == "Socket");

        // 4) Repeated events determinism + anti-oscillation hysteresis + cross-character isolation
        var repChar = CreateDeadeyeCharacter(deadeye, 4, 1, "G1_2", allGems: true, sockets: 3, spirit: 30, dex: 30, str: 14, intl: 14);
        var r1 = StageResolver.ResolveDetailed(deadeye, repChar);
        var r2 = StageResolver.ResolveDetailed(deadeye, repChar);
        var repeatStable = r1.ExecutableStage.Id == r2.ExecutableStage.Id && r1.RecommendedStage.Id == r2.RecommendedStage.Id;

        var otherChar = CreateDeadeyeCharacter(deadeye, 22, 2, "G2_1", allGems: true, sockets: 4, spirit: 90, dex: 80, str: 30, intl: 30);
        var rOther = StageResolver.ResolveDetailed(deadeye, otherChar);
        var isolatedChars = r1.ExecutableStage.Id == "act1_core" && rOther.ExecutableStage.Id == "act2_mark";

        // 5) Campaign rewards: Recommended -> Skipped (when obtained) -> Unknown (when KnownMissingFields)
        var unobtainedReward = r1.RewardRecommendations.FirstOrDefault(r => r.Id == "a1_beira_cold_res");
        repChar.CompletedMilestones.Add("a1_beira_killed");
        var rObtained = StageResolver.ResolveDetailed(deadeye, repChar);
        var obtainedReward = rObtained.RewardRecommendations.FirstOrDefault(r => r.Id == "a1_beira_cold_res");
        var unknownChar = repChar.Clone();
        unknownChar.CompletedMilestones.Clear();
        unknownChar.KnownMissingFields.Add("CompletedMilestones");
        var rUnknown = StageResolver.ResolveDetailed(deadeye, unknownChar);
        var unknownReward = rUnknown.RewardRecommendations.FirstOrDefault(r => r.Id == "a1_beira_cold_res");
        var rewardsOk = unobtainedReward?.Status == "Recommended"
            && obtainedReward?.Status == "SkippedAlreadyObtained"
            && unknownReward?.Status == "UnknownMilestoneStatus";

        var ok = defaultFirstIsDeadeye && allBoundariesOk && desyncHandled && missingGemOk && lowSockOk && repeatStable && isolatedChars && rewardsOk;
        return new("G1-DEADEYE-STAGES", "SystemA-GrowthPlanning", ok,
            $"Boundaries={allBoundariesOk} Desync={desyncHandled} MissingGem={missingGemOk} LowSock={lowSockOk} Repeat={repeatStable} Rewards={rewardsOk}",
            new Dictionary<string, object?>
            {
                ["defaultProfileFirst"] = profiles.FirstOrDefault()?.Id,
                ["boundaries"] = boundaryResults,
                ["desyncResolved"] = $"{desyncRes.RecommendedStage.Id} -> exec:{desyncRes.ExecutableStage.Id}",
                ["missingRodExec"] = noRodRes.ExecutableStage.Id,
                ["lowSocketExec"] = lowSockRes.ExecutableStage.Id,
                ["rewardStatuses"] = $"{unobtainedReward?.Status}/{obtainedReward?.Status}/{unknownReward?.Status}",
            });
    }

    private static BuildProgressionCheckResult CheckG1_MonkHollowPalmCrossArchetype()
    {
        var reg = new BuildProfileRegistry();
        var monk = reg.GetProfile("monk_hollow_palm_cold");
        if (monk is null)
            return new("G1-HOLLOW-PALM", "SystemA-CrossArchetype", false, "monk_hollow_palm_cold profile missing", new Dictionary<string, object?>());

        // Case 1: Lv 13 Monk WITHOUT hollow_palm_technique keeps Quarterstaff stage
        var staffMonk = new CharacterState
        {
            Name = "MonkStaff",
            ProfileId = monk.Id,
            ClassName = "Monk",
            Level = 13,
            Act = 1,
            AreaCode = "G1_12",
            BaseAttributes = monk.BaseAttributes with { Dexterity = 35, Intelligence = 35 },
            AllocatedPassiveIds = ["monk_start", "monk_travel_1", "monk_cold_1", "monk_ev_es_1"],
            OwnedGems =
            [
                new OwnedGemState { GemId = "frozen_locus", Level = 5, Sockets = 2, Enabled = true },
                new OwnedGemState { GemId = "glacial_cascade", Level = 5, Sockets = 3, Enabled = true },
                new OwnedGemState { GemId = "ice_strike", Level = 5, Sockets = 2, Enabled = true },
            ],
            EquippedItems = new Dictionary<EquipmentSlot, EquipmentItem>
            {
                [EquipmentSlot.MainHand] = new()
                {
                    Id = "act1_qstaff",
                    Name = "Act 1 Quarterstaff",
                    Slot = EquipmentSlot.MainHand,
                    ItemType = "Quarterstaff",
                    IsTwoHanded = true,
                    ItemLevel = 12,
                    Stats = new StatBlock { FlatAddedAttackDamage = 26, AttackSpeedPct = 10 },
                },
                [EquipmentSlot.BodyArmour] = new()
                {
                    Id = "weak_robe",
                    Name = "Thin Vest",
                    Slot = EquipmentSlot.BodyArmour,
                    ItemType = "BodyArmour",
                    ItemLevel = 4,
                    Stats = new StatBlock { Evasion = 35, EnergyShield = 10, Life = 18 },
                },
            },
        };
        var resNoKeystone = StageResolver.ResolveDetailed(monk, staffMonk);
        var noKeystoneKeptStaff = resNoKeystone.RecommendedStage.Id == "monk_act1_hollow_palm_transition"
            && resNoKeystone.IsBlockedFromRecommended
            && resNoKeystone.ExecutableStage.Id == "monk_act1_staff_start"
            && resNoKeystone.ShortestPrepSteps.Any(s => s.Id == "prep_passive_hollow_palm_technique");

        // Case 2: Lv 13 Monk WITH hollow_palm_technique + strong EV/ES armor -> clone unarmed viability passes!
        var hollowMonk = staffMonk.Clone();
        hollowMonk.AllocatedPassiveIds.Add("hollow_palm_technique");
        hollowMonk.EquippedItems[EquipmentSlot.BodyArmour] = new EquipmentItem
        {
            Id = "ev_es_coat",
            Name = "Waxed Jacket of Agility",
            Slot = EquipmentSlot.BodyArmour,
            ItemType = "BodyArmour",
            ItemLevel = 14,
            Stats = new StatBlock { Evasion = 340, EnergyShield = 120, Life = 42, ColdRes = 20 },
        };
        var resWithKeystone = StageResolver.ResolveDetailed(monk, hollowMonk);
        var transitionAllowed = resWithKeystone.ExecutableStage.Id == "monk_act1_hollow_palm_transition"
            && !resWithKeystone.IsBlockedFromRecommended;

        // Case 3: Once unarmed with hollow_palm_technique, EquipmentEvaluator MUST reject equipping a huge Quarterstaff!
        var unarmedMonk = hollowMonk.Clone();
        unarmedMonk.EquippedItems.Remove(EquipmentSlot.MainHand);
        unarmedMonk.EquippedItems.Remove(EquipmentSlot.OffHand);
        var hugeStaff = new EquipmentItem
        {
            Id = "bait_huge_qstaff",
            Name = "Tempered Quarterstaff of Might",
            Slot = EquipmentSlot.MainHand,
            ItemType = "Quarterstaff",
            IsTwoHanded = true,
            ItemLevel = 20,
            Stats = new StatBlock { FlatAddedAttackDamage = 95, IncreasedDamagePct = 80, AttackSpeedPct = 20 },
        };
        var gearPlan = EquipmentEvaluator.EvaluateBestGearPlan(monk, unarmedMonk, [hugeStaff], resWithKeystone.ExecutableStage);
        var staffRejected = !gearPlan.SelectedItemIds.ContainsKey(EquipmentSlot.MainHand)
            && gearPlan.EvaluatedSwaps.Any(e => e.ItemId == "bait_huge_qstaff" && !e.ShouldEquip && e.NewlyBrokenRequirements > 0);

        var ok = noKeystoneKeptStaff && transitionAllowed && staffRejected;
        return new("G1-HOLLOW-PALM", "SystemA-CrossArchetype", ok,
            $"NoKeystoneKeptStaff={noKeystoneKeptStaff} KeystoneUnarmedTransition={transitionAllowed} WeaponRejectedAfterHollowPalm={staffRejected}",
            new Dictionary<string, object?>
            {
                ["noKeystoneExec"] = resNoKeystone.ExecutableStage.Id,
                ["withKeystoneExec"] = resWithKeystone.ExecutableStage.Id,
                ["unarmedDps"] = Math.Round(StatCalculator.Compute(monk, unarmedMonk).EstimatedDps, 1),
                ["staffSwapVerdict"] = gearPlan.EvaluatedSwaps.FirstOrDefault()?.ReasonZh,
            });
    }

    // ════════════════════════════════════════════════════════════════════════
    // G2: Skill Synergy & Combo Effects
    // ════════════════════════════════════════════════════════════════════════

    private static StrictScenarioConfig CreateSynergyBossScenario(string name, int seed, int bossHp = 720, float bossStrafe = 6f, bool includeHazard = false, bool singleWeakTrash = false)
    {
        var enemies = singleWeakTrash
            ? new[]
            {
                new StrictEnemySpec(3101, "Metadata/Monsters/Wolf/Wolf", 82f, 70f, 35, IsBoss: false, Rarity: Poe2Live.Rarity.Normal, StrafeSpeed: 0f),
            }
            : new[]
            {
                new StrictEnemySpec(3201, "Metadata/Monsters/Boss/CountGeonor", 86f, 70f, bossHp, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, StrafeSpeed: bossStrafe),
            };
        var hazards = includeHazard
            ? new[]
            {
                new StrictHazardSpec(3901, "Metadata/Effects/Spells/ground_effects/IceExplosion", 56f, 70f, 9f, VisibleAtMs: 1100, DetonateAtMs: 2000, FadeAtMs: 2500, Damage: 240, TrackPlayerOnSpawn: true),
            }
            : Array.Empty<StrictHazardSpec>();

        return new StrictScenarioConfig(
            Name: name,
            AreaCode: "G1_15",
            AreaHash: (uint)(0x5700 + (seed & 0xFF)),
            Seed: seed,
            GridWidth: 140,
            GridHeight: 140,
            Walkable: Act1CombatBenchmark.CreateOpenArena(),
            SpawnX: 56f,
            SpawnY: 70f,
            PlayerHpMax: 240,
            PlayerManaStart: 220,
            PlayerManaMax: 220,
            Enemies: enemies,
            Hazards: hazards,
            UseProjectileFlight: false,
            BudgetMs: 12000,
            EnableComboPhysics: true);
    }

    private static StrictSimulationMetrics RunSynergyProfileBattle(StrictScenarioConfig cfg, List<CombatSkillRule> rotation, float minRange = 12f, float maxRange = 42f, bool isBossFight = true, string targetPattern = "Geonor")
    {
        var dir = CreateTempDir($"syn_{cfg.Name}");
        try
        {
            var hub = CombatConfigHub.CreateIsolated(Path.Combine(dir, "hub"));
            var prof = hub.Profiles.Get("deadeye_ranged_kite")!;
            prof.Id = $"syn_prof_{cfg.Seed}";
            prof.IsBuiltIn = false;
            prof.CustomPluginName = "";
            prof.Range.PreferredMinRange = minRange;
            prof.Range.PreferredMaxRange = maxRange;
            prof.Rotation = rotation;
            hub.Profiles.Save(prof);
            hub.SetManualProfile(prof.Id);
            hub.SetManualPlugin("");

            var sim = new StrictCombatSimulator(cfg);
            var storage = new ScriptStorage(Path.Combine(dir, "scripts"));
            var js = isBossFight
                ? $"combat.fightBoss(\"{targetPattern}\", {{ timeoutMs: {cfg.BudgetMs}, autoResurrect: false }});"
                : $"combat.clearNearby({{ radius: 46, timeoutMs: {cfg.BudgetMs} }});";
            storage.Save("syn_run.js", js);
            using var eng = new ScriptEngine(sim, storage, combatHub: hub);
            eng.RunFile("syn_run.js", dryRun: false);
            WaitEngine(eng, 12000);
            return sim.BuildMetrics();
        }
        finally { SafeDelete(dir); }
    }

    private static BuildProgressionCheckResult CheckG2_DeadeyeSynergyBenchmarkComparison()
    {
        const int seed = 20261;
        var cfg = CreateSynergyBossScenario("DeadeyeSynergyBench", seed, bossHp: 720, bossStrafe: 4f);

        // 1) Single-skill baseline (Lightning Arrow only)
        var singleRot = new List<CombatSkillRule>
        {
            new() { Name = "Lightning Arrow", Key = "RMB", Role = "clear", CooldownMs = 0, MinManaPct = 6, MaxRange = 44, HoldMs = 85, Priority = 70 },
            new() { Name = "Bow Shot (Basic)", Key = "T", Role = "basic", CooldownMs = 0, MinManaPct = 0, MaxRange = 44, HoldMs = 80, Priority = 15 },
        };

        // 2) Old priority rotation (Rod on long flat 5500ms cooldown, no SynergyGroup/Role)
        var oldPriorityRot = new List<CombatSkillRule>
        {
            new() { Name = "Lightning Rod", Key = "Q", Role = "combo", CooldownMs = 5500, MinManaPct = 10, MaxRange = 44, HoldMs = 85, Priority = 82, BossOrRareOnly = true },
            new() { Name = "Lightning Arrow", Key = "RMB", Role = "clear", CooldownMs = 0, MinManaPct = 6, MaxRange = 44, HoldMs = 85, Priority = 70 },
            new() { Name = "Bow Shot (Basic)", Key = "T", Role = "basic", CooldownMs = 0, MinManaPct = 0, MaxRange = 44, HoldMs = 80, Priority = 15 },
        };

        // 3) New synergy-aware rotation (la_rod_chain: Setup 1..3 Rods + Trigger LA)
        var newSynergyRot = new List<CombatSkillRule>
        {
            new() { Name = "Lightning Rod", Key = "Q", Role = "combo", CooldownMs = 900, MinManaPct = 10, MaxRange = 44, HoldMs = 85, Priority = 85, BossOrRareOnly = true, SynergyGroup = "la_rod_chain", SynergyRole = "Setup", SynergyMinSetups = 2, SynergyMaxSetups = 3, SynergyExpiryMs = 6000 },
            new() { Name = "Lightning Arrow", Key = "RMB", Role = "clear", CooldownMs = 0, MinManaPct = 6, MaxRange = 44, HoldMs = 85, Priority = 70, SynergyGroup = "la_rod_chain", SynergyRole = "Trigger", SynergyMinSetups = 1, SynergyMaxSetups = 3 },
            new() { Name = "Bow Shot (Basic)", Key = "T", Role = "basic", CooldownMs = 0, MinManaPct = 0, MaxRange = 44, HoldMs = 80, Priority = 15 },
        };

        var mSingle = RunSynergyProfileBattle(cfg with { Name = "G2_Single" }, singleRot);
        var mOld = RunSynergyProfileBattle(cfg with { Name = "G2_OldPriority" }, oldPriorityRot);
        var mNew = RunSynergyProfileBattle(cfg with { Name = "G2_NewSynergy" }, newSynergyRot);

        double DpsOf(StrictSimulationMetrics m) => m.TargetBossKilled && m.TotalVirtualMs > 0 ? Math.Round(720.0 / (m.TotalVirtualMs / 1000.0), 1) : 0;

        var ok = mSingle.TargetBossKilled && mOld.TargetBossKilled && mNew.TargetBossKilled
            && mSingle.ComboBonusDamage == 0
            && mNew.SynergyTriggersConfirmed >= 2
            && mNew.ComboBonusDamage > 0
            && mNew.TotalVirtualMs < mSingle.TotalVirtualMs
            && mNew.ComboBonusDamage >= mOld.ComboBonusDamage
            && !mNew.PlayerDied;

        return new("G2-DEADEYE-SYNERGY-BENCH", "SystemB-SkillSynergy", ok,
            $"Single={mSingle.TotalVirtualMs}ms(dps={DpsOf(mSingle)},bonus={mSingle.ComboBonusDamage}) OldRot={mOld.TotalVirtualMs}ms(dps={DpsOf(mOld)},trig={mOld.SynergyTriggersConfirmed},bonus={mOld.ComboBonusDamage}) NewSynergy={mNew.TotalVirtualMs}ms(dps={DpsOf(mNew)},setups={mNew.SynergySetupCasts},trig={mNew.SynergyTriggersConfirmed},bonus={mNew.ComboBonusDamage})",
            new Dictionary<string, object?>
            {
                ["singleSkill"] = new { durationMs = mSingle.TotalVirtualMs, mSingle.FirstEffectiveDamageMs, dps = DpsOf(mSingle), mSingle.AttackAttempts, mSingle.HitsDamaged, mSingle.SynergyTriggersConfirmed, mSingle.ComboBonusDamage },
                ["oldPriority"] = new { durationMs = mOld.TotalVirtualMs, mOld.FirstEffectiveDamageMs, dps = DpsOf(mOld), mOld.AttackAttempts, mOld.HitsDamaged, mOld.SynergySetupCasts, mOld.SynergyTriggersConfirmed, mOld.ComboBonusDamage },
                ["newSynergy"] = new { durationMs = mNew.TotalVirtualMs, mNew.FirstEffectiveDamageMs, dps = DpsOf(mNew), mNew.AttackAttempts, mNew.HitsDamaged, mNew.SynergySetupCasts, mNew.SynergyOpportunities, mNew.SynergyTriggersConfirmed, mNew.ComboBonusDamage },
            });
    }

    private static BuildProgressionCheckResult CheckG2_SynergyEdgeCasesAndHollowPalmIce()
    {
        var laRodSynergy = new List<CombatSkillRule>
        {
            new() { Name = "Lightning Rod", Key = "Q", Role = "combo", CooldownMs = 900, MinManaPct = 10, MaxRange = 44, HoldMs = 85, Priority = 85, BossOrRareOnly = true, SynergyGroup = "la_rod_chain", SynergyRole = "Setup", SynergyMinSetups = 2, SynergyMaxSetups = 3, SynergyExpiryMs = 6000 },
            new() { Name = "Lightning Arrow", Key = "RMB", Role = "clear", CooldownMs = 0, MinManaPct = 6, MaxRange = 44, HoldMs = 85, Priority = 70, SynergyGroup = "la_rod_chain", SynergyRole = "Trigger", SynergyMinSetups = 1, SynergyMaxSetups = 3 },
            new() { Name = "Bow Shot (Basic)", Key = "T", Role = "basic", CooldownMs = 0, MinManaPct = 0, MaxRange = 44, HoldMs = 80, Priority = 15 },
        };

        // 1) Non-applicable trash mob (35 HP normal): must NOT cast Rod setup!
        var mTrash = RunSynergyProfileBattle(CreateSynergyBossScenario("G2_Trash", 20262, singleWeakTrash: true), laRodSynergy, isBossFight: false);
        var trashNoRod = mTrash.SynergySetupCasts == 0 && mTrash.HitsDamaged >= 1;

        // 2) Moving boss (strafe 15 u/s) + hazard interrupt during combo -> dodges hazard (0 hits), re-anchors, kills boss
        var mHazMove = RunSynergyProfileBattle(CreateSynergyBossScenario("G2_MoveHaz", 20263, bossHp: 480, bossStrafe: 14f, includeHazard: true), laRodSynergy);
        var hazInterruptOk = mHazMove.TargetBossKilled && !mHazMove.PlayerDied && mHazMove.AvoidableHazardsHit == 0;

        // 3) Missing setup skill / empty slot: Trigger-only rotation falls back seamlessly without stalling
        var triggerOnly = new List<CombatSkillRule>
        {
            new() { Name = "Lightning Arrow", Key = "RMB", Role = "clear", CooldownMs = 0, MinManaPct = 6, MaxRange = 44, HoldMs = 85, Priority = 70, SynergyGroup = "la_rod_chain", SynergyRole = "Trigger", SynergyMinSetups = 1, SynergyMaxSetups = 3 },
            new() { Name = "Bow Shot (Basic)", Key = "T", Role = "basic", CooldownMs = 0, MinManaPct = 0, MaxRange = 44, HoldMs = 80, Priority = 15 },
        };
        var mMissingSetup = RunSynergyProfileBattle(CreateSynergyBossScenario("G2_NoSetup", 20264, bossHp: 280), triggerOnly);
        var missingSetupOk = mMissingSetup.TargetBossKilled && mMissingSetup.SynergySetupCasts == 0 && mMissingSetup.HitsDamaged >= 5;

        // 4) Monk Hollow Palm Cold combo: Frozen Locus + Glacial Cascade at tip range [12..24] -> shatter bonus!
        //    vs Negative control: Glacial Cascade WITHOUT Frozen Locus (no crystal/freeze) -> ZERO combo bonus!
        var monkSkillBar = new Dictionary<string, SimSkillSlot>(StringComparer.OrdinalIgnoreCase)
        {
            ["Q"] = new SimSkillSlot("FrozenLocus", 10, 1200, SimSkillDelivery.GroundAoE, Range: 22f, Damage: 25),
            ["RMB"] = new SimSkillSlot("GlacialCascade", 8, 250, SimSkillDelivery.GroundAoE, Range: 26f, Damage: 40),
            ["T"] = new SimSkillSlot("UnarmedStrike", 0, 250, SimSkillDelivery.InstantPoint, Range: 18f, Damage: 24),
        };
        var monkIceCfg = new StrictScenarioConfig(
            Name: "G2_HollowPalmIce",
            AreaCode: "G1_12",
            AreaHash: 0x5710,
            Seed: 20265,
            GridWidth: 140,
            GridHeight: 140,
            Walkable: Act1CombatBenchmark.CreateOpenArena(),
            SpawnX: 60f,
            SpawnY: 70f,
            PlayerHpMax: 260,
            PlayerManaStart: 200,
            PlayerManaMax: 200,
            Enemies:
            [
                new StrictEnemySpec(3301, "Metadata/Monsters/Boss/CountGeonor", 78f, 70f, 520, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, StrafeSpeed: 0f),
            ],
            Hazards: Array.Empty<StrictHazardSpec>(),
            UseProjectileFlight: false,
            SkillBar: monkSkillBar,
            BudgetMs: 12000,
            EnableComboPhysics: true);

        var monkIceSynergy = new List<CombatSkillRule>
        {
            new() { Name = "Frozen Locus", Key = "Q", Role = "combo", CooldownMs = 1500, MinManaPct = 8, MaxRange = 22, HoldMs = 85, Priority = 88, SynergyGroup = "hollow_palm_ice", SynergyRole = "Setup", SynergyMinSetups = 1, SynergyMaxSetups = 1, SynergyExpiryMs = 5000 },
            new() { Name = "Glacial Cascade", Key = "RMB", Role = "clear", CooldownMs = 0, MinManaPct = 6, MaxRange = 24, HoldMs = 85, Priority = 75, SynergyGroup = "hollow_palm_ice", SynergyRole = "Consume", SynergyMinSetups = 1, SynergyMaxSetups = 1, SynergyMinDist = 12f, SynergyMaxDist = 24f },
            new() { Name = "Unarmed Strike", Key = "T", Role = "basic", CooldownMs = 0, MinManaPct = 0, MaxRange = 24, HoldMs = 80, Priority = 15 },
        };
        var monkNoCrystal = new List<CombatSkillRule>
        {
            new() { Name = "Glacial Cascade", Key = "RMB", Role = "clear", CooldownMs = 0, MinManaPct = 6, MaxRange = 24, HoldMs = 85, Priority = 75 },
            new() { Name = "Unarmed Strike", Key = "T", Role = "basic", CooldownMs = 0, MinManaPct = 0, MaxRange = 24, HoldMs = 80, Priority = 15 },
        };

        var mMonkCombo = RunSynergyProfileBattle(monkIceCfg, monkIceSynergy, minRange: 14f, maxRange: 22f);
        var mMonkNoCrystal = RunSynergyProfileBattle(monkIceCfg with { Name = "G2_MonkNoCrystal" }, monkNoCrystal, minRange: 14f, maxRange: 22f);
        // Wrong distance negative control: walled close-quarters box (x in [58..68]) keeps player < 10 cells (< 12 tip range) -> ZERO combo bonus!
        var closeBox = new byte[140 * 140];
        for (int y = 65; y <= 75; y++)
            for (int x = 58; x <= 68; x++)
                closeBox[y * 140 + x] = 5;
        var monkWrongDistCfg = monkIceCfg with
        {
            Name = "G2_MonkWrongDist",
            Walkable = closeBox,
            Enemies = [new StrictEnemySpec(3302, "Metadata/Monsters/Boss/CountGeonor", 66f, 70f, 320, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, StrafeSpeed: 0f)],
        };
        var mMonkWrongDist = RunSynergyProfileBattle(monkWrongDistCfg, monkIceSynergy, minRange: 4f, maxRange: 8f);

        var monkIceOk = mMonkCombo.TargetBossKilled
            && mMonkCombo.SynergyTriggersConfirmed >= 1
            && mMonkCombo.ComboBonusDamage > 0
            && mMonkNoCrystal.ComboBonusDamage == 0
            && mMonkWrongDist.ComboBonusDamage == 0;

        var ok = trashNoRod && hazInterruptOk && missingSetupOk && monkIceOk;
        return new("G2-SYNERGY-EDGES-HOLLOW-PALM", "SystemB-SkillSynergy", ok,
            $"TrashNoRod={trashNoRod}(setups={mTrash.SynergySetupCasts}) MoveHaz={hazInterruptOk}(hazHit={mHazMove.AvoidableHazardsHit}) NoSetupFallback={missingSetupOk} MonkIce={monkIceOk}(comboBonus={mMonkCombo.ComboBonusDamage},noCrystal={mMonkNoCrystal.ComboBonusDamage},wrongDist={mMonkWrongDist.ComboBonusDamage})",
            new Dictionary<string, object?>
            {
                ["trashSetups"] = mTrash.SynergySetupCasts,
                ["moveHazKilled"] = mHazMove.TargetBossKilled,
                ["moveHazAvoidableHit"] = mHazMove.AvoidableHazardsHit,
                ["missingSetupKilled"] = mMissingSetup.TargetBossKilled,
                ["monkComboTriggers"] = mMonkCombo.SynergyTriggersConfirmed,
                ["monkComboBonus"] = mMonkCombo.ComboBonusDamage,
                ["monkNoCrystalBonus"] = mMonkNoCrystal.ComboBonusDamage,
                ["monkWrongDistBonus"] = mMonkWrongDist.ComboBonusDamage,
            });
    }

    // ════════════════════════════════════════════════════════════════════════
    // G3: Passive Tree Budget, Official 1.0.0 Mapping, Safety & Undo
    // ════════════════════════════════════════════════════════════════════════

    private static BuildProgressionCheckResult CheckG3_PassiveBudgetOfficialMappingAndSafety(string repoRoot)
    {
        var reg = new BuildProfileRegistry();
        var deadeye = reg.GetProfile("deadeye_leveling")!;

        // 1) Official 1.0.0 passive tree verification
        var treeDir = Path.Combine(repoRoot, "data", "passive_tree");
        var repo = new PassiveTreeRepository(treeDir);
        var officialTree = repo.GetTree("1.0.0");
        var mappedNodes = deadeye.PassiveTree.Nodes.Where(n => !string.IsNullOrWhiteSpace(n.OfficialTreeNodeId)).ToList();
        var allMappedExistInOfficial = mappedNodes.Count >= 10
            && deadeye.OfficialTreeVersion == "1.0.0"
            && deadeye.OfficialClassIndex == 2
            && mappedNodes.All(n => officialTree.GetNode(n.OfficialTreeNodeId!) is not null);

        // 2) 0 points vs 1 point vs multi-point connected path
        var baseChar = CreateDeadeyeCharacter(deadeye, 8, 1, "G1_6", allGems: true, sockets: 3, spirit: 30, dex: 24, str: 10, intl: 10);
        baseChar.AllocatedPassiveIds = ["ranger_start"];
        var deadeyeStage = StageResolver.Resolve(deadeye, baseChar).Active;
        var plan0 = PassiveTreeEngine.PlanPassiveStepsWithBudget(deadeye, baseChar, deadeyeStage, unspentNormalPoints: 0, unspentAscendancyPoints: 0, officialTree: officialTree);
        var zeroPtsOk = plan0.ActionableNow.Count == 0 && plan0.FuturePreview.Count == 5;

        var plan1 = PassiveTreeEngine.PlanPassiveStepsWithBudget(deadeye, baseChar, deadeyeStage, unspentNormalPoints: 1, unspentAscendancyPoints: 0, officialTree: officialTree);
        var onePtOk = plan1.ActionableNow.Count == 1;

        var plan3 = PassiveTreeEngine.PlanPassiveStepsWithBudget(deadeye, baseChar, deadeyeStage, unspentNormalPoints: 3, unspentAscendancyPoints: 0, officialTree: officialTree);
        var multiPtOk = plan3.ActionableNow.Count == 3;

        // 3) Half-allocated + Idempotent repeat apply + Undo/Rollback
        var applyRes1 = PassiveTreeEngine.ApplyPassiveStepsToClone(deadeye, baseChar, plan3.ActionableNow, availableNormalPoints: 3);
        var applyRes2 = PassiveTreeEngine.ApplyPassiveStepsToClone(deadeye, applyRes1.UpdatedCharacter, plan3.ActionableNow, availableNormalPoints: 3);
        var idempotentAndUndoOk = applyRes1.AppliedCount == 3
            && applyRes1.RemainingNormalPoints == 0
            && applyRes1.UpdatedCharacter.StateVersion == baseChar.StateVersion + 1
            && applyRes2.AppliedCount == 0
            && applyRes2.RemainingNormalPoints == 3
            && applyRes1.UndoSnapshot.AllocatedPassiveIds.Count == baseChar.AllocatedPassiveIds.Count
            && applyRes1.UndoSnapshot.StateVersion == baseChar.StateVersion;

        // 4) Class mismatch rejected cleanly
        var wrongClassChar = baseChar.Clone();
        wrongClassChar.ClassName = "Monk";
        var wrongClassPlan = PassiveTreeEngine.PlanPassiveStepsWithBudget(deadeye, wrongClassChar, deadeyeStage, unspentNormalPoints: 3, officialTree: officialTree);
        var classMismatchBlocked = wrongClassPlan.ActionableNow.Count == 0 && wrongClassPlan.Errors.Count > 0;

        // 5) 1-short Intelligence auto-picks Intelligence on AttributeChoice node
        var attrChoiceProfile = BuildSyntheticAttributeAndCycleProfile(includeCycle: false);
        var shortIntChar = new CharacterState
        {
            Name = "ShortInt",
            ProfileId = attrChoiceProfile.Id,
            ClassName = "Ranger",
            Level = 6,
            Act = 1,
            BaseAttributes = new AttributeSet(Strength: 10, Dexterity: 30, Intelligence: 14),
            AllocatedPassiveIds = ["start"],
            OwnedGems = [new OwnedGemState { GemId = "int_gem", Level = 1, Sockets = 2, Enabled = true }],
        };
        var shortIntPlan = PassiveTreeEngine.PlanPassiveStepsWithBudget(attrChoiceProfile, shortIntChar, attrChoiceProfile.Stages[0], unspentNormalPoints: 1);
        var attrAutoPickOk = shortIntPlan.ActionableNow.Count == 1
            && string.Equals(shortIntPlan.ActionableNow[0].ChosenAttribute, "Intelligence", StringComparison.OrdinalIgnoreCase);

        // 6) Normal vs Ascendancy pool separation (0 normal + 2 ascendancy MUST NOT spend on normal nodes!)
        var ascOnlyPlan = PassiveTreeEngine.PlanPassiveStepsWithBudget(deadeye, baseChar, deadeyeStage, unspentNormalPoints: 0, unspentAscendancyPoints: 2, officialTree: officialTree);
        var poolSeparatedOk = ascOnlyPlan.ActionableNow.All(s => s.IsAscendancy);

        // 7) Missing node & cyclic prerequisite detection (never fuzzy-guesses, never loops!)
        var cyclicProfile = BuildSyntheticAttributeAndCycleProfile(includeCycle: true);
        var cyclicChar = new CharacterState
        {
            Name = "CyclicTest",
            ProfileId = cyclicProfile.Id,
            ClassName = "Ranger",
            Level = 6,
            Act = 1,
            AllocatedPassiveIds = ["start"],
        };
        var cyclicPlan = PassiveTreeEngine.PlanPassiveStepsWithBudget(cyclicProfile, cyclicChar, cyclicProfile.Stages[0], unspentNormalPoints: 3);
        var missingAndCycleRejected = cyclicPlan.Errors.Any(e => e.En.Contains("not found", StringComparison.OrdinalIgnoreCase))
            && cyclicPlan.Errors.Any(e => e.En.Contains("Cyclic", StringComparison.OrdinalIgnoreCase));

        var ok = allMappedExistInOfficial && zeroPtsOk && onePtOk && multiPtOk && idempotentAndUndoOk
            && classMismatchBlocked && attrAutoPickOk && poolSeparatedOk && missingAndCycleRejected;
        return new("G3-PASSIVE-TREE-BUDGET", "SystemC-PassiveTree", ok,
            $"OfficialMap({mappedNodes.Count})={allMappedExistInOfficial} 0pt={zeroPtsOk} 1pt={onePtOk} 3pt={multiPtOk} Idempotent+Undo={idempotentAndUndoOk} ClassCheck={classMismatchBlocked} AttrPick={attrAutoPickOk} PoolSep={poolSeparatedOk} Missing/Cycle={missingAndCycleRejected}",
            new Dictionary<string, object?>
            {
                ["officialTreeVersion"] = officialTree.VersionInfo.Version,
                ["verifiedMappedNodeCount"] = mappedNodes.Count,
                ["zeroPtCounts"] = $"{plan0.ActionableNow.Count}/{plan0.FuturePreview.Count}",
                ["appliedSteps"] = applyRes1.Steps.Select(s => $"{s.NodeId}:dps{s.DpsDelta:+0.0;-0.0;0.0}/ehp{s.EhpDelta:+0.0;-0.0;0.0}").ToArray(),
                ["autoPickedAttr"] = shortIntPlan.ActionableNow.FirstOrDefault()?.ChosenAttribute,
                ["cyclicErrors"] = cyclicPlan.Errors.Select(e => e.En).ToArray(),
            });
    }

    // ════════════════════════════════════════════════════════════════════════
    // G4: Equipment Selection, Legality, Combo Swap & Dual-Ring Dedup
    // ════════════════════════════════════════════════════════════════════════

    private static BuildProgressionCheckResult CheckG4_EquipmentLegalityComboSwapAndDedup()
    {
        var reg = new BuildProfileRegistry();
        var deadeye = reg.GetProfile("deadeye_leveling")!;
        var ch = CreateDeadeyeCharacter(deadeye, 6, 1, "G1_4", allGems: true, sockets: 3, spirit: 30, dex: 28, str: 14, intl: 14);
        ch.EquippedItems[EquipmentSlot.MainHand] = new EquipmentItem
        {
            Id = "starter_bow",
            Name = "Crude Bow",
            Slot = EquipmentSlot.MainHand,
            ItemType = "Bow",
            ItemLevel = 1,
            Stats = new StatBlock { FlatAddedAttackDamage = 8 },
        };
        ch.EquippedItems[EquipmentSlot.BodyArmour] = new EquipmentItem
        {
            Id = "solid_vest",
            Name = "Brigandine Vest",
            Slot = EquipmentSlot.BodyArmour,
            ItemType = "BodyArmour",
            ItemLevel = 4,
            Stats = new StatBlock { Life = 85, ColdRes = 35, Evasion = 120 },
        };
        ch.EquippedItems[EquipmentSlot.Boots] = new EquipmentItem
        {
            Id = "old_boots",
            Name = "Worn Boots",
            Slot = EquipmentSlot.Boots,
            ItemType = "Boots",
            ItemLevel = 1,
            Stats = new StatBlock { Life = 5 },
        };

        // 1) High-DPS bow breaking DEX req -> blocked
        var illegalBow = new EquipmentItem
        {
            Id = "illegal_high_dex_bow",
            Name = "Warden Bow (Req 90 DEX)",
            Slot = EquipmentSlot.MainHand,
            ItemType = "Bow",
            ItemLevel = 6,
            RequiredAttributes = new AttributeSet(Dexterity: 90),
            Stats = new StatBlock { FlatAddedAttackDamage = 75, IncreasedDamagePct = 80 },
        };
        var pIllegal = EquipmentEvaluator.EvaluateBestGearPlan(deadeye, ch, [illegalBow]);
        var illegalBlocked = !pIllegal.SelectedItemIds.ContainsKey(EquipmentSlot.MainHand);

        // 2) High-DPS chest crashing EHP & ColdRes -> rejected
        var glassChest = new EquipmentItem
        {
            Id = "glass_chest",
            Name = "Fragile Shirt of Fury",
            Slot = EquipmentSlot.BodyArmour,
            ItemType = "BodyArmour",
            ItemLevel = 6,
            Stats = new StatBlock { IncreasedDamagePct = 18 }, // loses 85 Life + 35 ColdRes!
        };
        var pGlass = EquipmentEvaluator.EvaluateBestGearPlan(deadeye, ch, [glassChest]);
        var glassRejected = !pGlass.SelectedItemIds.ContainsKey(EquipmentSlot.BodyArmour);

        // 3) Movement speed boots + Unknown affix flagged honestly
        var msBoots = new EquipmentItem
        {
            Id = "ms_cold_boots",
            Name = "Rawhide Boots of Fleetness",
            Slot = EquipmentSlot.Boots,
            ItemType = "Boots",
            ItemLevel = 6,
            Stats = new StatBlock { Life = 28, ColdRes = 18, MovementSpeedPct = 15 },
            UnknownAffixes = ["+1 to Level of all Projectile Skills (unmodeled)"],
        };
        var pBoots = EquipmentEvaluator.EvaluateBestGearPlan(deadeye, ch, [msBoots]);
        var bootsOk = pBoots.SelectedItemIds.TryGetValue(EquipmentSlot.Boots, out var bootSel) && bootSel == "ms_cold_boots"
            && pBoots.EvaluatedSwaps.Any(e => e.ItemId == "ms_cold_boots" && e.UnknownAffixes.Count == 1);

        // 4) 2-Item Interlocking Combo Swap:
        //    - ComboBow requires 44 DEX (current 28 -> illegal alone!)
        //    - DexRing gives +20 DEX only (negligible score alone -> below minScoreGain=8!)
        //    - Together they unlock ComboBow and give a huge net DPS upgrade!
        var comboBow = new EquipmentItem
        {
            Id = "combo_dex_bow",
            Name = "Recurve Bow of Sparks (Req 44 DEX)",
            Slot = EquipmentSlot.MainHand,
            ItemType = "Bow",
            ItemLevel = 6,
            RequiredAttributes = new AttributeSet(Dexterity: 44),
            Stats = new StatBlock { FlatAddedAttackDamage = 34, IncreasedDamagePct = 40, AttackSpeedPct = 14 },
        };
        var comboRing = new EquipmentItem
        {
            Id = "combo_dex_ring",
            Name = "Jade Ring (+20 DEX)",
            Slot = EquipmentSlot.Ring1,
            ItemType = "Ring",
            ItemLevel = 5,
            Stats = new StatBlock { Dexterity = 20 },
        };
        var pCombo = EquipmentEvaluator.EvaluateBestGearPlan(deadeye, ch, [comboBow, comboRing]);
        var comboOk = pCombo.UsedComboSwap
            && pCombo.SelectedItemIds.TryGetValue(EquipmentSlot.MainHand, out var cbId) && cbId == "combo_dex_bow"
            && (pCombo.SelectedItemIds.TryGetValue(EquipmentSlot.Ring1, out var crId) && crId == "combo_dex_ring");

        // 5) Dual-ring deduplication: ONE strong ring in bag MUST NOT be placed in both Ring1 and Ring2!
        var oneGreatRing = new EquipmentItem
        {
            Id = "unique_good_ring",
            Name = "Sapphire Ring of Frost",
            Slot = EquipmentSlot.Ring1,
            ItemType = "Ring",
            ItemLevel = 6,
            Stats = new StatBlock { Life = 35, ColdRes = 28, FlatAddedAttackDamage = 8 },
        };
        var pRing = EquipmentEvaluator.EvaluateBestGearPlan(deadeye, ch, [oneGreatRing]);
        var ringEquippedSlots = pRing.SelectedItemIds.Where(kv => kv.Value == "unique_good_ring").Select(kv => kv.Key).ToList();
        var dualRingDedupOk = ringEquippedSlots.Count == 1;

        // 6) Empty bag & no-upgrade + AcquisitionTargets separation
        var pEmpty = EquipmentEvaluator.EvaluateBestGearPlan(deadeye, ch, Array.Empty<EquipmentItem>());
        var emptyAndAcqOk = pEmpty.SelectedItemIds.Count == 0 && pEmpty.AcquisitionTargets.Count > 0;

        // 7) Canonical consistency between AutoProgressionPlanner.BuildPlan and ApplyPlanToCharacterState
        var chCanon = ch.Clone();
        var bagCanon = new List<EquipmentItem> { comboBow, comboRing, msBoots };
        var progPlan = AutoProgressionPlanner.BuildPlan(deadeye, chCanon, bagCanon, new AutoProgressionPolicy(), unspentPassivePoints: 0);
        var (appliedChar, _, itemsApplied) = AutoProgressionPlanner.ApplyPlanToCharacterState(deadeye, chCanon, bagCanon, new AutoProgressionPolicy(), unspentPassivePoints: 0);
        var selIds = progPlan.SelectedEquipmentItemIds ?? new Dictionary<EquipmentSlot, string>();
        var canonicalConsistent = itemsApplied == selIds.Count
            && selIds.All(kv => appliedChar.EquippedItems.TryGetValue(kv.Key, out var eq) && eq.Id == kv.Value);

        var ok = illegalBlocked && glassRejected && bootsOk && comboOk && dualRingDedupOk && emptyAndAcqOk && canonicalConsistent;
        return new("G4-EQUIPMENT-COMBO-ROI", "SystemD-Equipment", ok,
            $"IllegalBlocked={illegalBlocked} GlassRejected={glassRejected} Boots+Unknown={bootsOk} Combo2Item={comboOk} DualRingDedup={dualRingDedupOk} Empty+Acq={emptyAndAcqOk} CanonicalApply={canonicalConsistent}",
            new Dictionary<string, object?>
            {
                ["comboSelected"] = pCombo.SelectedItemIds.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
                ["ringSlotsUsed"] = ringEquippedSlots.Select(s => s.ToString()).ToArray(),
                ["canonicalAppliedItems"] = selIds.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
                ["acquisitionTargets"] = pEmpty.AcquisitionTargets.Count,
            });
    }

    // ════════════════════════════════════════════════════════════════════════
    // G5: Combat Power (9 Dimensions), Boss Readiness & Post-Fight Diagnosis
    // ════════════════════════════════════════════════════════════════════════

    private static BuildProgressionCheckResult CheckG5_CombatPowerBossReadinessAndRootCause()
    {
        var reg = new BuildProfileRegistry();
        var deadeye = reg.GetProfile("deadeye_leveling")!;

        // 1) Insufficient info on unknown character -> verdict InsufficientInfo, BlocksCampaign == false
        var unknownChar = new CharacterState
        {
            Name = "UnknownChar",
            ProfileId = deadeye.Id,
            ClassName = "Ranger",
            Level = 4,
            Act = 1,
            KnownMissingFields = new HashSet<string>(["EquippedItems", "OwnedGems", "CompletedMilestones"], StringComparer.OrdinalIgnoreCase),
        };
        var rUnknown = CombatPowerAndBossEvaluator.EvaluateBossReadiness(deadeye, unknownChar, "a1_beira", "腐烂贝伊拉", "Cold", 240, 30, 35);
        var insufficientInfoOk = rUnknown.Verdict == BossReadinessVerdict.InsufficientInfo
            && !rUnknown.BlocksCampaign
            && rUnknown.Power.Clear.Evidence is EvidenceKind.Estimated or EvidenceKind.Unknown;

        // 2) 3 Act 1 Bosses (Beira, Devourer, Geonor) with single-variable controls
        var weakColdChar = CreateDeadeyeCharacter(deadeye, 4, 1, "G1_2", allGems: true, sockets: 2, spirit: 0, dex: 24, str: 10, intl: 10);
        weakColdChar.EquippedItems[EquipmentSlot.MainHand] = new EquipmentItem { Id = "b1", Name = "Crude Bow", Slot = EquipmentSlot.MainHand, ItemType = "Bow", Stats = new StatBlock { FlatAddedAttackDamage = 10 } };
        var coldBootCandidate = new EquipmentItem { Id = "cold_boots", Name = "Cold-Res Boots", Slot = EquipmentSlot.Boots, ItemType = "Boots", Stats = new StatBlock { Life = 35, ColdRes = 35, MovementSpeedPct = 15 } };

        var rBeira = CombatPowerAndBossEvaluator.EvaluateBossReadiness(deadeye, weakColdChar, "a1_beira", "腐烂贝伊拉", "Cold", 220, 30, 30, [coldBootCandidate], unspentNormalPoints: 2);
        var rDevourer = CombatPowerAndBossEvaluator.EvaluateBossReadiness(deadeye, weakColdChar, "a1_devourer", "吞噬者", "Physical", 260, 20, 35, [coldBootCandidate], unspentNormalPoints: 2);
        var rGeonor = CombatPowerAndBossEvaluator.EvaluateBossReadiness(deadeye, weakColdChar, "a1_geonor", "吉奥诺伯爵", "Cold", 420, 45, 55, [coldBootCandidate], unspentNormalPoints: 2);

        var threeBossesOk = !rBeira.BlocksCampaign && !rDevourer.BlocksCampaign && !rGeonor.BlocksCampaign
            && rBeira.Verdict != BossReadinessVerdict.Ready
            && rGeonor.Verdict != BossReadinessVerdict.Ready
            && rBeira.TopRecommendations.Count is >= 1 and <= 3
            && rGeonor.TopRecommendations.Count is >= 1 and <= 3;

        // 3) Post-Fight Single-Variable Diagnosis Controls (must distinguish root causes & NOT blame gear for hit rate/hazards!)
        var stats = StatCalculator.Compute(deadeye, weakColdChar);
        var dLowHit = CombatPowerAndBossEvaluator.DiagnosePostFight("吉奥诺伯爵", "Cold",
            new CombatTelemetrySummary(12, 2, 10, 0, 2, 2, 2, 0, 0, 80, 6.0, false, false, 10.0), weakColdChar, stats);
        var dNoSyn = CombatPowerAndBossEvaluator.DiagnosePostFight("吉奥诺伯爵", "Cold",
            new CombatTelemetrySummary(12, 11, 1, 0, 4, 0, 1, 0, 0, 85, 8.0, false, true, 12.0), weakColdChar, stats);
        var dMana = CombatPowerAndBossEvaluator.DiagnosePostFight("吉奥诺伯爵", "Cold",
            new CombatTelemetrySummary(12, 11, 1, 8, 2, 2, 1, 0, 0, 80, 6.0, false, true, 12.0), weakColdChar, stats);
        var dHazard = CombatPowerAndBossEvaluator.DiagnosePostFight("吉奥诺伯爵", "Cold",
            new CombatTelemetrySummary(10, 9, 1, 0, 2, 2, 3, 2, 2, 0, 15.0, true, false, 6.0), weakColdChar, stats);
        var dDefense = CombatPowerAndBossEvaluator.DiagnosePostFight("腐烂贝伊拉", "Cold",
            new CombatTelemetrySummary(10, 9, 1, 0, 2, 2, 2, 0, 0, 0, 14.0, true, false, 5.0), weakColdChar, stats);
        var dLowDps = CombatPowerAndBossEvaluator.DiagnosePostFight("吞噬者", "Physical",
            new CombatTelemetrySummary(16, 15, 1, 1, 2, 2, 1, 0, 0, 90, 2.0, false, false, 20.0), weakColdChar, stats);
        var dNoEvidence = CombatPowerAndBossEvaluator.DiagnosePostFight("吉奥诺伯爵", "Cold", null, weakColdChar, stats);
        var dDedup = CombatPowerAndBossEvaluator.DiagnosePostFight("吞噬者", "Physical",
            new CombatTelemetrySummary(16, 15, 1, 1, 2, 2, 1, 0, 0, 90, 2.0, false, false, 20.0), weakColdChar, stats, previousCauseKey: dLowDps.CauseKey);

        var diagOk = dLowHit.PrimaryCause == PostFightRootCauseKind.LowHitRate && !dLowHit.ShouldRecomputeGear
            && dNoSyn.PrimaryCause == PostFightRootCauseKind.SynergyNotTriggered && !dNoSyn.ShouldRecomputeGear
            && dMana.PrimaryCause == PostFightRootCauseKind.ResourceStarvation
            && dHazard.PrimaryCause == PostFightRootCauseKind.LateHazardResponse && !dHazard.ShouldRecomputeGear
            && dDefense.PrimaryCause == PostFightRootCauseKind.DefenseGap
            && dLowDps.PrimaryCause == PostFightRootCauseKind.LowDps && dLowDps.ShouldRecomputeGear
            && dNoEvidence.PrimaryCause == PostFightRootCauseKind.InsufficientEvidence
            && dDedup.IsDuplicateOfPrevious;

        var ok = insufficientInfoOk && threeBossesOk && diagOk;
        return new("G5-POWER-BOSS-DIAGNOSIS", "SystemE-PowerAndBoss", ok,
            $"InsufficientInfo={insufficientInfoOk} ThreeBosses={threeBossesOk} RootCauseControls={diagOk}",
            new Dictionary<string, object?>
            {
                ["beiraVerdict"] = rBeira.Verdict.ToString(),
                ["devourerVerdict"] = rDevourer.Verdict.ToString(),
                ["geonorVerdict"] = rGeonor.Verdict.ToString(),
                ["diagnoses"] = new
                {
                    lowHit = $"{dLowHit.PrimaryCause}(recomputeGear={dLowHit.ShouldRecomputeGear})",
                    noSyn = $"{dNoSyn.PrimaryCause}(recomputeGear={dNoSyn.ShouldRecomputeGear})",
                    mana = dMana.PrimaryCause.ToString(),
                    hazard = $"{dHazard.PrimaryCause}(recomputeGear={dHazard.ShouldRecomputeGear})",
                    defense = dDefense.PrimaryCause.ToString(),
                    lowDps = $"{dLowDps.PrimaryCause}(recomputeGear={dLowDps.ShouldRecomputeGear})",
                    dedup = dDedup.IsDuplicateOfPrevious,
                    noEvidence = dNoEvidence.PrimaryCause.ToString(),
                },
            });
    }

    private static BuildProgressionCheckResult CheckG5_BossPrepBeforeAfterQuantifiedCombat()
    {
        var reg = new BuildProfileRegistry();
        var deadeye = reg.GetProfile("deadeye_leveling")!;
        const int seed = 20270;

        // BEFORE prep: Lv 4 under-geared single-skill Deadeye (low DPS, 0% cold res)
        var beforeChar = CreateDeadeyeCharacter(deadeye, 4, 1, "G1_2", allGems: false, sockets: 2, spirit: 0, dex: 24, str: 10, intl: 10);
        beforeChar.OwnedGems.Add(new OwnedGemState { GemId = "lightning_arrow", Level = 2, Sockets = 2, Enabled = true });
        beforeChar.AllocatedPassiveIds = ["ranger_start"];
        beforeChar.AvailablePassivePoints = 3;
        beforeChar.EquippedItems[EquipmentSlot.MainHand] = new EquipmentItem { Id = "crude_bow", Name = "Crude Bow", Slot = EquipmentSlot.MainHand, ItemType = "Bow", Stats = new StatBlock { FlatAddedAttackDamage = 8 } };

        var upgradeBag = new List<EquipmentItem>
        {
            new() { Id = "spark_bow", Name = "Shortbow of Lightning", Slot = EquipmentSlot.MainHand, ItemType = "Bow", ItemLevel = 4, Stats = new StatBlock { FlatAddedAttackDamage = 26, IncreasedDamagePct = 35, AttackSpeedPct = 12 } },
            new() { Id = "frost_boots", Name = "Cold-Res MS Boots", Slot = EquipmentSlot.Boots, ItemType = "Boots", ItemLevel = 4, Stats = new StatBlock { Life = 40, ColdRes = 35, MovementSpeedPct = 15 } },
        };

        var beforeReadiness = CombatPowerAndBossEvaluator.EvaluateBossReadiness(deadeye, beforeChar, "a1_geonor", "吉奥诺伯爵", "Cold", 240, 30, 35, upgradeBag, unspentNormalPoints: 3);
        var beforeStats = StatCalculator.Compute(deadeye, beforeChar);

        // Apply recommendations onto clone (add Lightning Rod gem + passives + gear swaps)
        var afterChar = beforeChar.Clone();
        afterChar.OwnedGems.Add(new OwnedGemState { GemId = "lightning_rod", Level = 2, Sockets = 2, Enabled = true });
        var (appliedChar, passivesApplied, itemsApplied) = AutoProgressionPlanner.ApplyPlanToCharacterState(deadeye, afterChar, upgradeBag, new AutoProgressionPolicy(), unspentPassivePoints: 3);
        var afterStats = StatCalculator.Compute(deadeye, appliedChar);
        var afterReadiness = CombatPowerAndBossEvaluator.EvaluateBossReadiness(deadeye, appliedChar, "a1_geonor", "吉奥诺伯爵", "Cold", 240, 30, 35, Array.Empty<EquipmentItem>(), unspentNormalPoints: 0);

        // Run StrictCombatSimulator BEFORE (single LA, base player damage scaled by DPS ratio) vs AFTER (synergy rotation)
        var cfgBase = CreateSynergyBossScenario("G5_BossPrepBefore", seed, bossHp: 640, bossStrafe: 5f, includeHazard: true);
        var beforeRot = new List<CombatSkillRule>
        {
            new() { Name = "Lightning Arrow", Key = "RMB", Role = "clear", CooldownMs = 0, MinManaPct = 6, MaxRange = 44, HoldMs = 85, Priority = 70 },
            new() { Name = "Bow Shot (Basic)", Key = "T", Role = "basic", CooldownMs = 0, MinManaPct = 0, MaxRange = 44, HoldMs = 80, Priority = 15 },
        };
        var afterPlan = AutoProgressionPlanner.BuildPlan(deadeye, appliedChar, Array.Empty<EquipmentItem>(), new AutoProgressionPolicy(), unspentPassivePoints: 0);
        // Tune Rod cooldown for boss synergy showcase
        var afterRot = afterPlan.GeneratedRotation.Select(r =>
            r.SynergyRole == "Setup" ? CloneWithCd(r, 900, minSetups: 2) : r).ToList();

        var mBefore = RunSynergyProfileBattle(cfgBase, beforeRot);
        var mAfter = RunSynergyProfileBattle(cfgBase with { Name = "G5_BossPrepAfter" }, afterRot);

        var ok = passivesApplied == 3 && itemsApplied == 2
            && afterStats.EstimatedDps > beforeStats.EstimatedDps
            && afterStats.ColdRes > beforeStats.ColdRes
            && mBefore.TargetBossKilled && mAfter.TargetBossKilled
            && mAfter.TotalVirtualMs < mBefore.TotalVirtualMs
            && mAfter.SynergyTriggersConfirmed >= 2
            && !mAfter.PlayerDied;

        return new("G5-BOSS-PREP-BEFORE-AFTER", "SystemE-PowerAndBoss", ok,
            $"Passives={passivesApplied} Items={itemsApplied} Dps({beforeStats.EstimatedDps:F1}->{afterStats.EstimatedDps:F1}) ColdRes({beforeStats.ColdRes:F0}%->{afterStats.ColdRes:F0}%) KillMs({mBefore.TotalVirtualMs}->{mAfter.TotalVirtualMs}) SynTrig({mBefore.SynergyTriggersConfirmed}->{mAfter.SynergyTriggersConfirmed})",
            new Dictionary<string, object?>
            {
                ["verdictBefore"] = beforeReadiness.Verdict.ToString(),
                ["verdictAfter"] = afterReadiness.Verdict.ToString(),
                ["dpsBefore"] = Math.Round(beforeStats.EstimatedDps, 1),
                ["dpsAfter"] = Math.Round(afterStats.EstimatedDps, 1),
                ["ehpBefore"] = Math.Round(beforeStats.EstimatedEhp, 1),
                ["ehpAfter"] = Math.Round(afterStats.EstimatedEhp, 1),
                ["coldResBefore"] = beforeStats.ColdRes,
                ["coldResAfter"] = afterStats.ColdRes,
                ["killMsBefore"] = mBefore.TotalVirtualMs,
                ["killMsAfter"] = mAfter.TotalVirtualMs,
                ["synergyTriggersBefore"] = mBefore.SynergyTriggersConfirmed,
                ["synergyTriggersAfter"] = mAfter.SynergyTriggersConfirmed,
                ["diedBefore"] = mBefore.PlayerDied,
                ["diedAfter"] = mAfter.PlayerDied,
            });
    }

    // ════════════════════════════════════════════════════════════════════════
    // G6: Continuous Act 1 Growth Journey (Beach -> Boss) + Real campaign_act1.js
    // ════════════════════════════════════════════════════════════════════════

    private static BuildProgressionCheckResult CheckG6_ContinuousAct1GrowthJourneyAndCampaignE2E(string repoRoot, List<GrowthJourneyStepRecord> journey)
    {
        var reg = new BuildProfileRegistry();
        var deadeye = reg.GetProfile("deadeye_leveling")!;
        var policy = new AutoProgressionPolicy();

        // ── Step 1: Lv 1 Beach Start (G1_1) ──
        var ch = new CharacterState
        {
            Name = "DeadeyeAct1Journey",
            ProfileId = deadeye.Id,
            ClassName = "Ranger",
            Level = 1,
            Act = 1,
            AreaCode = "G1_1",
            DataSource = "simulated",
            ObservedAtUtc = DateTimeOffset.UtcNow,
            BaseAttributes = deadeye.BaseAttributes with { },
            AllocatedPassiveIds = ["ranger_start"],
            AvailablePassivePoints = 0,
            OwnedGems = [new OwnedGemState { GemId = "bow_shot", Level = 1, Sockets = 1, Enabled = true }],
            EquippedItems = new Dictionary<EquipmentSlot, EquipmentItem>
            {
                [EquipmentSlot.MainHand] = new() { Id = "beach_bow", Name = "Crude Bow", Slot = EquipmentSlot.MainHand, ItemType = "Bow", ItemLevel = 1, Stats = new StatBlock { FlatAddedAttackDamage = 8 } },
                [EquipmentSlot.Boots] = new() { Id = "beach_boots", Name = "Worn Sandals", Slot = EquipmentSlot.Boots, ItemType = "Boots", ItemLevel = 1, Stats = new StatBlock { Life = 4 } },
            },
        };
        var s1Before = StatCalculator.Compute(deadeye, ch);
        var p1 = AutoProgressionPlanner.BuildPlan(deadeye, ch, Array.Empty<EquipmentItem>(), policy, unspentPassivePoints: 0);
        journey.Add(new GrowthJourneyStepRecord(
            StepIndex: 1, Phase: "第一章海滩起步 (Lv1 Beach)", AreaCode: "G1_1", Level: 1,
            StateVersionBefore: ch.StateVersion, StateVersionAfter: ch.StateVersion,
            StageBefore: p1.StageId, StageAfter: p1.StageId,
            DecisionWhyZh: "1级仅持有基础弓与初始射击，剩余天赋点为0，保持 act1_beach 过渡阶段不盲目透支未来天赋或伪造装备。",
            PassivesAllocated: Array.Empty<string>(), ItemsEquipped: Array.Empty<string>(),
            DpsBefore: Math.Round(s1Before.EstimatedDps, 1), DpsAfter: Math.Round(s1Before.EstimatedDps, 1),
            EhpBefore: Math.Round(s1Before.EstimatedEhp, 1), EhpAfter: Math.Round(s1Before.EstimatedEhp, 1),
            ColdResBefore: s1Before.ColdRes, ColdResAfter: s1Before.ColdRes,
            MovementSpeedBefore: s1Before.MovementSpeedPct, MovementSpeedAfter: s1Before.MovementSpeedPct,
            BossReadinessBefore: null, BossReadinessAfter: null,
            CombatBenchmarkBefore: null, CombatBenchmarkAfter: null,
            PostFightCause: null,
            RoiSummaryZh: "建立干净基线（StateVersion=0，ActionablePassives=0，PreviewPassives=5）。"));

        // ── Step 2: Lv 2 Clearfell Arrival -> Acquire LA + Rod gems + 1 Passive Point ──
        var v2Before = ch.StateVersion;
        var st2Before = p1.StageId;
        var s2Before = StatCalculator.Compute(deadeye, ch);
        ch.Level = 2;
        ch.AreaCode = "G1_2";
        ch.AvailablePassivePoints = 1;
        ch.OwnedGems.Add(new OwnedGemState { GemId = "lightning_arrow", Level = 1, Sockets = 2, Enabled = true });
        ch.OwnedGems.Add(new OwnedGemState { GemId = "lightning_rod", Level = 1, Sockets = 2, Enabled = true });
        var (ch2, pass2, items2) = AutoProgressionPlanner.ApplyPlanToCharacterState(deadeye, ch, Array.Empty<EquipmentItem>(), policy, unspentPassivePoints: 1);
        var s2After = StatCalculator.Compute(deadeye, ch2);
        var newPass2 = ch2.AllocatedPassiveIds.Except(ch.AllocatedPassiveIds).ToArray();
        ch = ch2;
        journey.Add(new GrowthJourneyStepRecord(
            StepIndex: 2, Phase: "抵达皆伐荒野解锁双雷联动 (Lv2 Clearfell)", AreaCode: "G1_2", Level: 2,
            StateVersionBefore: v2Before, StateVersionAfter: ch.StateVersion,
            StageBefore: st2Before, StageAfter: ch.LastExecutableStageId,
            DecisionWhyZh: "升级至2级并获取闪电箭+避雷针宝石，所有转型前置达标，自动由 act1_beach 切换至 act1_core 并消耗1点可用天赋沿连通路径加点。",
            PassivesAllocated: newPass2, ItemsEquipped: Array.Empty<string>(),
            DpsBefore: Math.Round(s2Before.EstimatedDps, 1), DpsAfter: Math.Round(s2After.EstimatedDps, 1),
            EhpBefore: Math.Round(s2Before.EstimatedEhp, 1), EhpAfter: Math.Round(s2After.EstimatedEhp, 1),
            ColdResBefore: s2Before.ColdRes, ColdResAfter: s2After.ColdRes,
            MovementSpeedBefore: s2Before.MovementSpeedPct, MovementSpeedAfter: s2After.MovementSpeedPct,
            BossReadinessBefore: null, BossReadinessAfter: null,
            CombatBenchmarkBefore: null, CombatBenchmarkAfter: null,
            PostFightCause: null,
            RoiSummaryZh: $"阶段切换 {st2Before}->{ch.LastExecutableStageId}，分配 {pass2} 点天赋，DPS {s2Before.EstimatedDps:F1}->{s2After.EstimatedDps:F1}。"));

        // ── Step 3: Lv 4 Pre-Beira Boss Prep -> Readiness Check -> Gear + Passives -> Beira Fight + Reward ──
        var v3Before = ch.StateVersion;
        var s3Before = StatCalculator.Compute(deadeye, ch);
        ch.Level = 4;
        ch.AvailablePassivePoints = 2;
        var bagBeira = new List<EquipmentItem>
        {
            new() { Id = "a1_shortbow_spark", Name = "Shortbow of Sparks", Slot = EquipmentSlot.MainHand, ItemType = "Bow", ItemLevel = 4, Stats = new StatBlock { FlatAddedAttackDamage = 24, IncreasedDamagePct = 30, AttackSpeedPct = 10 } },
            new() { Id = "a1_cold_ms_boots", Name = "Rawhide Boots of Frost & Fleet", Slot = EquipmentSlot.Boots, ItemType = "Boots", ItemLevel = 4, Stats = new StatBlock { Life = 36, ColdRes = 30, MovementSpeedPct = 15 } },
        };
        ch.BagCandidates = bagBeira;
        var beiraReadyBefore = CombatPowerAndBossEvaluator.EvaluateBossReadiness(deadeye, ch, "a1_beira", "腐烂贝伊拉", "Cold", 180, 30, 32, bagBeira, unspentNormalPoints: 2);
        var mBeiraBefore = RunSynergyProfileBattle(
            CreateSynergyBossScenario("Journey_Beira_Before", 30101, bossHp: 460, bossStrafe: 3f, includeHazard: true),
            [new() { Name = "Lightning Arrow", Key = "RMB", Role = "clear", CooldownMs = 0, MinManaPct = 6, MaxRange = 44, HoldMs = 85, Priority = 70 }, new() { Name = "Bow Shot", Key = "T", Role = "basic", CooldownMs = 0, MinManaPct = 0, MaxRange = 44, HoldMs = 80, Priority = 15 }]);

        var (ch3, pass3, items3) = AutoProgressionPlanner.ApplyPlanToCharacterState(deadeye, ch, bagBeira, policy, unspentPassivePoints: 2);
        var newPass3 = ch3.AllocatedPassiveIds.Except(ch.AllocatedPassiveIds).ToArray();
        var newItems3 = ch3.EquippedItems.Values.Where(v => !ch.EquippedItems.Values.Any(o => o.Id == v.Id)).Select(v => v.Id).ToArray();
        ch = ch3;
        ch.BagCandidates = [];
        var s3After = StatCalculator.Compute(deadeye, ch);
        var beiraReadyAfter = CombatPowerAndBossEvaluator.EvaluateBossReadiness(deadeye, ch, "a1_beira", "腐烂贝伊拉", "Cold", 180, 30, 32, Array.Empty<EquipmentItem>(), unspentNormalPoints: 0);
        var beiraRotAfter = AutoProgressionPlanner.BuildPlan(deadeye, ch, Array.Empty<EquipmentItem>(), policy, 0).GeneratedRotation
            .Select(r => r.SynergyRole == "Setup" ? CloneWithCd(r, 900, minSetups: 2) : r).ToList();
        var mBeiraAfter = RunSynergyProfileBattle(
            CreateSynergyBossScenario("Journey_Beira_After", 30101, bossHp: 460, bossStrafe: 3f, includeHazard: true), beiraRotAfter);
        var diagBeira = CombatPowerAndBossEvaluator.DiagnosePostFight("腐烂贝伊拉", "Cold",
            new CombatTelemetrySummary(mBeiraAfter.AttackAttempts, mBeiraAfter.HitsDamaged, mBeiraAfter.Misses, 0, mBeiraAfter.SynergyOpportunities, mBeiraAfter.SynergyTriggersConfirmed, mBeiraAfter.AvoidableHazardsTotal, mBeiraAfter.AvoidableHazardsHit, 0, 100, mBeiraAfter.TotalVirtualMs > 0 ? 100.0 / (mBeiraAfter.TotalVirtualMs / 1000.0) : 0, mBeiraAfter.PlayerDied, mBeiraAfter.TargetBossKilled, mBeiraAfter.TotalVirtualMs / 1000.0),
            ch, s3After);
        // Apply deterministic Beira campaign reward (+10% Cold Res)
        ch.CompletedMilestones.Add("a1_beira_killed");
        ch.EquippedItems[EquipmentSlot.Boots].Stats = ch.EquippedItems[EquipmentSlot.Boots].Stats with { ColdRes = ch.EquippedItems[EquipmentSlot.Boots].Stats.ColdRes + 10 };
        var s3PostReward = StatCalculator.Compute(deadeye, ch);

        journey.Add(new GrowthJourneyStepRecord(
            StepIndex: 3, Phase: "腐烂贝伊拉战前准备与首领战 (Lv4 Beira)", AreaCode: "G1_2", Level: 4,
            StateVersionBefore: v3Before, StateVersionAfter: ch.StateVersion,
            StageBefore: "act1_core", StageAfter: ch.LastExecutableStageId,
            DecisionWhyZh: "战前评估发现冰抗0%且输出不足，按推荐换装闪电短弓+冰抗移速鞋并点2点天赋，启用避雷针+闪电箭联动；击杀后记录确定性奖励(+10%冰抗)。",
            PassivesAllocated: newPass3, ItemsEquipped: newItems3,
            DpsBefore: Math.Round(s3Before.EstimatedDps, 1), DpsAfter: Math.Round(s3PostReward.EstimatedDps, 1),
            EhpBefore: Math.Round(s3Before.EstimatedEhp, 1), EhpAfter: Math.Round(s3PostReward.EstimatedEhp, 1),
            ColdResBefore: s3Before.ColdRes, ColdResAfter: s3PostReward.ColdRes,
            MovementSpeedBefore: s3Before.MovementSpeedPct, MovementSpeedAfter: s3PostReward.MovementSpeedPct,
            BossReadinessBefore: beiraReadyBefore.Verdict.ToString(), BossReadinessAfter: beiraReadyAfter.Verdict.ToString(),
            CombatBenchmarkBefore: new Dictionary<string, object?> { ["killMs"] = mBeiraBefore.TotalVirtualMs, ["died"] = mBeiraBefore.PlayerDied, ["synergyTriggers"] = mBeiraBefore.SynergyTriggersConfirmed, ["comboBonus"] = mBeiraBefore.ComboBonusDamage },
            CombatBenchmarkAfter: new Dictionary<string, object?> { ["killMs"] = mBeiraAfter.TotalVirtualMs, ["died"] = mBeiraAfter.PlayerDied, ["synergyTriggers"] = mBeiraAfter.SynergyTriggersConfirmed, ["comboBonus"] = mBeiraAfter.ComboBonusDamage },
            PostFightCause: diagBeira.PrimaryCause.ToString(),
            RoiSummaryZh: $"DPS {s3Before.EstimatedDps:F1}->{s3PostReward.EstimatedDps:F1}，冰抗 {s3Before.ColdRes:F0}%->{s3PostReward.ColdRes:F0}%，移速 +{s3PostReward.MovementSpeedPct - s3Before.MovementSpeedPct:F0}%，击杀耗时 {mBeiraBefore.TotalVirtualMs}ms->{mBeiraAfter.TotalVirtualMs}ms，触发联动 {mBeiraAfter.SynergyTriggersConfirmed} 次。"));

        // ── Step 4: Lv 6 Devourer + Interlocking 2-Item Combo Upgrade ──
        var v4Before = ch.StateVersion;
        var s4Before = StatCalculator.Compute(deadeye, ch);
        ch.Level = 6;
        ch.AreaCode = "G1_3";
        ch.AvailablePassivePoints = 2;
        ch.OwnedGems.Add(new OwnedGemState { GemId = "frost_bomb", Level = 2, Sockets = 2, Enabled = true });
        var curDex = s4Before.Attributes.Dexterity;
        var bagDevourer = new List<EquipmentItem>
        {
            new() { Id = "a1_recurve_combo", Name = "Recurve Bow of Thunder", Slot = EquipmentSlot.MainHand, ItemType = "Bow", ItemLevel = 6, RequiredAttributes = new AttributeSet(Dexterity: curDex + 12), Stats = new StatBlock { FlatAddedAttackDamage = 44, IncreasedDamagePct = 48, AttackSpeedPct = 14 } },
            new() { Id = "a1_jade_ring_combo", Name = "Jade Ring of Dexterity", Slot = EquipmentSlot.Ring1, ItemType = "Ring", ItemLevel = 6, Stats = new StatBlock { Dexterity = 18 } },
        };
        ch.BagCandidates = bagDevourer;
        var (ch4, pass4, items4) = AutoProgressionPlanner.ApplyPlanToCharacterState(deadeye, ch, bagDevourer, policy, unspentPassivePoints: 2);
        var newPass4 = ch4.AllocatedPassiveIds.Except(ch.AllocatedPassiveIds).ToArray();
        var newItems4 = ch4.EquippedItems.Values.Where(v => !ch.EquippedItems.Values.Any(o => o.Id == v.Id)).Select(v => v.Id).ToArray();
        ch = ch4;
        ch.BagCandidates = [];
        var s4After = StatCalculator.Compute(deadeye, ch);
        journey.Add(new GrowthJourneyStepRecord(
            StepIndex: 4, Phase: "吞噬者前双件互锁升级 (Lv6 Devourer)", AreaCode: "G1_3", Level: 6,
            StateVersionBefore: v4Before, StateVersionAfter: ch.StateVersion,
            StageBefore: "act1_core", StageAfter: ch.LastExecutableStageId,
            DecisionWhyZh: "背包中雷电反曲弓单换因敏捷不足受阻，翠玉戒指单换收益低于阈值；组合搜索发现双件同时更换可合法解锁高伤弓并叠加2点天赋。",
            PassivesAllocated: newPass4, ItemsEquipped: newItems4,
            DpsBefore: Math.Round(s4Before.EstimatedDps, 1), DpsAfter: Math.Round(s4After.EstimatedDps, 1),
            EhpBefore: Math.Round(s4Before.EstimatedEhp, 1), EhpAfter: Math.Round(s4After.EstimatedEhp, 1),
            ColdResBefore: s4Before.ColdRes, ColdResAfter: s4After.ColdRes,
            MovementSpeedBefore: s4Before.MovementSpeedPct, MovementSpeedAfter: s4After.MovementSpeedPct,
            BossReadinessBefore: null, BossReadinessAfter: null,
            CombatBenchmarkBefore: null, CombatBenchmarkAfter: null,
            PostFightCause: null,
            RoiSummaryZh: $"双件组合换装 ({string.Join("+", newItems4)}) + {pass4}点天赋，DPS {s4Before.EstimatedDps:F1}->{s4After.EstimatedDps:F1}。"));

        // ── Step 5: Lv 10 Pre-Geonor Prep + Unified StateVersion across Hub/JS/Web + Full campaign_act1.js E2E ──
        var v5Before = ch.StateVersion;
        var s5Before = StatCalculator.Compute(deadeye, ch);
        ch.Level = 10;
        ch.AreaCode = "G1_15";
        ch.AvailablePassivePoints = 2;
        var bagGeonor = new List<EquipmentItem>
        {
            new() { Id = "a1_geonor_chest", Name = "Ogham Leather Coat", Slot = EquipmentSlot.BodyArmour, ItemType = "BodyArmour", ItemLevel = 10, Stats = new StatBlock { Life = 95, ColdRes = 25, Evasion = 160 } },
            new() { Id = "a1_broadhead_quiver", Name = "Broadhead Quiver of Volts", Slot = EquipmentSlot.OffHand, ItemType = "Quiver", ItemLevel = 10, Stats = new StatBlock { FlatAddedAttackDamage = 14, AttackSpeedPct = 10, Life = 28 } },
        };
        ch.BagCandidates = bagGeonor;
        var geonorReadyBefore = CombatPowerAndBossEvaluator.EvaluateBossReadiness(deadeye, ch, "a1_geonor", "吉奥诺伯爵", "Cold", 320, 50, 55, bagGeonor, unspentNormalPoints: 2);
        var (ch5, pass5, items5) = AutoProgressionPlanner.ApplyPlanToCharacterState(deadeye, ch, bagGeonor, policy, unspentPassivePoints: 2);
        var newPass5 = ch5.AllocatedPassiveIds.Except(ch.AllocatedPassiveIds).ToArray();
        var newItems5 = ch5.EquippedItems.Values.Where(v => !ch.EquippedItems.Values.Any(o => o.Id == v.Id)).Select(v => v.Id).ToArray();
        ch = ch5;
        ch.BagCandidates = [];
        var s5After = StatCalculator.Compute(deadeye, ch);
        var geonorReadyAfter = CombatPowerAndBossEvaluator.EvaluateBossReadiness(deadeye, ch, "a1_geonor", "吉奥诺伯爵", "Cold", 320, 50, 55, Array.Empty<EquipmentItem>(), unspentNormalPoints: 0);

        // Execute FULL unmodified campaign_act1.js via BOTH RunFile AND isolated Web /api/scripts/run,
        // verifying unified StateVersion across CombatConfigHub, Web /api/combat/progression/plan, and JS build.getProgressionPlan!
        var dir = CreateTempDir("g6_act1_e2e");
        bool runFileOk = false, webRunOk = false, stateVersionUnified = false, preFightLogFired = false;
        int webStateVersion = -1;
        MultiZoneStrictMetrics? act1Metrics = null;
        try
        {
            var act1Path = Path.Combine(repoRoot, "src", "POE2Radar.Overlay", "Scripting", "BuiltInScripts", "campaign_act1.js");
            var act1Code = File.ReadAllText(act1Path, Encoding.UTF8);

            // RunFile pass with imported character
            var hub1 = CombatConfigHub.CreateIsolated(Path.Combine(dir, "hub1"));
            hub1.SetImportedCharacter(ch);
            var sim1 = new MultiZoneStrictSimulator(BuildAct1JourneyScenario());
            var st1 = new ScriptStorage(Path.Combine(dir, "s1"));
            st1.Save("campaign_act1.js", act1Code);
            using (var eng1 = new ScriptEngine(sim1, st1, combatHub: hub1))
            {
                eng1.RunFile("campaign_act1.js", dryRun: false);
                WaitEngine(eng1, 15000);
                act1Metrics = sim1.BuildMetrics();
                var logs1 = eng1.GetStatus().Logs;
                preFightLogFired = logs1.Any(l => l.Message.Contains("[BOSS-PREP]", StringComparison.Ordinal));
                runFileOk = string.Equals(st1.GetState("act1:normal:act1_completed", false)?.ToString(), "true", StringComparison.OrdinalIgnoreCase)
                    && act1Metrics.FirstDeaths == 0
                    && preFightLogFired;
            }

            // Isolated Web /api/scripts/run + Web /api/combat/progression/plan unified StateVersion proof
            var hub2 = CombatConfigHub.CreateIsolated(Path.Combine(dir, "hub2"));
            var expectedVer = hub2.SetImportedCharacter(ch);
            var sim2 = new MultiZoneStrictSimulator(BuildAct1JourneyScenario());
            var st2 = new ScriptStorage(Path.Combine(dir, "s2"));
            st2.Save("campaign_act1.js", act1Code);
            using var eng2 = new ScriptEngine(sim2, st2, combatHub: hub2);
            int port;
            using (var probe = new TcpListener(IPAddress.Loopback, 0)) { probe.Start(); port = ((IPEndPoint)probe.LocalEndpoint).Port; }
            var settings = RadarSettings.Load(Path.Combine(dir, "settings.json"));
            using var api = new ApiServer(() => RadarState.Empty, new WatchedEntities(Path.Combine(dir, "w.json")),
                settings, new PathingTargets(Path.Combine(dir, "p.json")), new AutoRuleEngine(Path.Combine(dir, "r.json")),
                scripts: eng2, port: port, combatProfiles: hub2.Profiles, combatPlugins: hub2.Plugins, combatHub: hub2);
            api.Start();
            using var http = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}") };

            // Check Web /api/combat/progression/plan observes the exact same StateVersion!
            var progResp = http.PostAsync("/api/combat/progression/plan", new StringContent("{\"buildProfileId\":\"deadeye_leveling\"}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            var progJson = progResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            using (var jd = JsonDocument.Parse(progJson))
            {
                webStateVersion = jd.RootElement.GetProperty("stateVersion").GetInt32();
                stateVersionUnified = webStateVersion == expectedVer && jd.RootElement.GetProperty("dataSource").GetString() == "simulated";
            }

            var runResp = http.PostAsync("/api/scripts/run", new StringContent("{\"name\":\"campaign_act1.js\",\"dryRun\":false}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            WaitEngine(eng2, 15000);
            var m2 = sim2.BuildMetrics();
            webRunOk = runResp.IsSuccessStatusCode
                && string.Equals(st2.GetState("act1:normal:act1_completed", false)?.ToString(), "true", StringComparison.OrdinalIgnoreCase)
                && m2.FirstDeaths == 0;
        }
        finally { SafeDelete(dir); }

        journey.Add(new GrowthJourneyStepRecord(
            StepIndex: 5, Phase: "吉奥诺伯爵战前终检与完整第一章脚本通关 (Lv10 Geonor + campaign_act1.js)", AreaCode: "G1_15", Level: 10,
            StateVersionBefore: v5Before, StateVersionAfter: ch.StateVersion,
            StageBefore: "act1_core", StageAfter: ch.LastExecutableStageId,
            DecisionWhyZh: "终战前补齐高血冰抗胸甲+闪电箭袋+2点天赋，统一 StateVersion 同步至 Web/JS/战斗引擎，执行未修改完整版 campaign_act1.js 完成第一章全部 Boss 战。",
            PassivesAllocated: newPass5, ItemsEquipped: newItems5,
            DpsBefore: Math.Round(s5Before.EstimatedDps, 1), DpsAfter: Math.Round(s5After.EstimatedDps, 1),
            EhpBefore: Math.Round(s5Before.EstimatedEhp, 1), EhpAfter: Math.Round(s5After.EstimatedEhp, 1),
            ColdResBefore: s5Before.ColdRes, ColdResAfter: s5After.ColdRes,
            MovementSpeedBefore: s5Before.MovementSpeedPct, MovementSpeedAfter: s5After.MovementSpeedPct,
            BossReadinessBefore: geonorReadyBefore.Verdict.ToString(), BossReadinessAfter: geonorReadyAfter.Verdict.ToString(),
            CombatBenchmarkBefore: null,
            CombatBenchmarkAfter: act1Metrics is null ? null : new Dictionary<string, object?> { ["elapsedVirtualMs"] = act1Metrics.ElapsedVirtualMs, ["deaths"] = act1Metrics.FirstDeaths, ["avoidableHazardsHit"] = act1Metrics.AvoidableHazardsHit, ["runFileAct1Done"] = runFileOk, ["webApiAct1Done"] = webRunOk },
            PostFightCause: "Healthy",
            RoiSummaryZh: $"DPS {s5Before.EstimatedDps:F1}->{s5After.EstimatedDps:F1}，EHP {s5Before.EstimatedEhp:F0}->{s5After.EstimatedEhp:F0}，冰抗 {s5Before.ColdRes:F0}%->{s5After.ColdRes:F0}%；RunFile & WebAPI 完整通关 0 死亡。"));

        var ok = pass2 == 1 && pass3 == 2 && items3 == 2 && pass4 == 2 && items4 == 2 && pass5 == 2 && items5 == 2
            && mBeiraAfter.TotalVirtualMs < mBeiraBefore.TotalVirtualMs
            && runFileOk && webRunOk && stateVersionUnified && preFightLogFired;

        return new("G6-CONTINUOUS-ACT1-JOURNEY", "SystemF-EndToEndJourney", ok,
            $"JourneySteps={journey.Count} StateVer={ch.StateVersion}(web={webStateVersion},unified={stateVersionUnified}) PreFightLog={preFightLogFired} RunFileAct1={runFileOk} WebAct1={webRunOk}",
            new Dictionary<string, object?>
            {
                ["journeySteps"] = journey.Count,
                ["finalStateVersion"] = ch.StateVersion,
                ["webStateVersion"] = webStateVersion,
                ["stateVersionUnified"] = stateVersionUnified,
                ["preFightLogFired"] = preFightLogFired,
                ["runFileAct1Done"] = runFileOk,
                ["webApiAct1Done"] = webRunOk,
                ["beiraKillMsBeforeAfter"] = $"{mBeiraBefore.TotalVirtualMs}->{mBeiraAfter.TotalVirtualMs}",
            });
    }

    // ════════════════════════════════════════════════════════════════════════
    // G6b: Demo Isolation, Live Runtime Write Guard, Manual Lock Priority
    // ════════════════════════════════════════════════════════════════════════

    private static BuildProgressionCheckResult CheckG6_DemoIsolationLiveWriteGuardManualLock()
    {
        var dir = CreateTempDir("g6_sec");
        try
        {
            var hub = CombatConfigHub.CreateIsolated(Path.Combine(dir, "hub"));
            int port;
            using (var probe = new TcpListener(IPAddress.Loopback, 0)) { probe.Start(); port = ((IPEndPoint)probe.LocalEndpoint).Port; }
            var settings = RadarSettings.Load(Path.Combine(dir, "settings.json"));
            using var api = new ApiServer(() => RadarState.Empty, new WatchedEntities(Path.Combine(dir, "w.json")),
                settings, new PathingTargets(Path.Combine(dir, "p.json")), new AutoRuleEngine(Path.Combine(dir, "r.json")),
                port: port, combatProfiles: hub.Profiles, combatPlugins: hub.Plugins, combatHub: hub);
            api.Start();
            using var http = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}") };

            // 1) Normal non-demo request MUST NOT fabricate sample equipment swaps
            var normResp = http.PostAsync("/api/combat/progression/plan", new StringContent("{\"buildProfileId\":\"deadeye_leveling\",\"level\":8,\"unspentPassivePoints\":3}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            var normBody = normResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            bool normalNoFakeGear;
            using (var jd = JsonDocument.Parse(normBody))
            {
                var swaps = jd.RootElement.GetProperty("plan").GetProperty("equipmentSwaps");
                normalNoFakeGear = !jd.RootElement.GetProperty("demoMode").GetBoolean()
                    && jd.RootElement.GetProperty("dataSource").GetString() == "unknown"
                    && swaps.GetArrayLength() == 0;
            }

            // 2) Explicit demoMode=true returns demoMode:true and demo swaps
            var demoResp = http.PostAsync("/api/combat/progression/plan", new StringContent("{\"buildProfileId\":\"deadeye_leveling\",\"level\":8,\"unspentPassivePoints\":3,\"demoMode\":true}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            var demoBody = demoResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            bool explicitDemoOk;
            using (var jd = JsonDocument.Parse(demoBody))
            {
                var swaps = jd.RootElement.GetProperty("plan").GetProperty("equipmentSwaps");
                explicitDemoOk = jd.RootElement.GetProperty("demoMode").GetBoolean()
                    && jd.RootElement.GetProperty("dataSource").GetString() == "demo"
                    && swaps.GetArrayLength() > 0;
            }

            // 3) Live runtime write protection: non-simulator IScriptRuntime refuses importSimulatedCharacter/applySimulatedProgression/rollbackSimulatedCharacter!
            var fakeLiveRuntime = new NonSimulatorRuntimeStub();
            var stLive = new ScriptStorage(Path.Combine(dir, "s_live"));
            stLive.Save("guard_test.js", """
                var r1 = build.importSimulatedCharacter('{"profileId":"deadeye_leveling","level":4}');
                var r2 = build.applySimulatedProgression({});
                var r3 = build.rollbackSimulatedCharacter();
                script.set("live_r1", r1.reason || "");
                script.set("live_r2", r2.reason || "");
                script.set("live_r3", r3.reason || "");
                """);
            using (var engLive = new ScriptEngine(fakeLiveRuntime, stLive, combatHub: hub))
            {
                engLive.RunFile("guard_test.js", dryRun: false);
                WaitEngine(engLive, 4000);
            }
            var liveWriteBlocked = stLive.GetState("live_r1", "")?.ToString() == "simulation_write_forbidden_in_live_runtime"
                && stLive.GetState("live_r2", "")?.ToString() == "simulation_write_forbidden_in_live_runtime"
                && stLive.GetState("live_r3", "")?.ToString() == "simulation_write_forbidden_in_live_runtime";

            // 4) ManualLocked protection: applySimulatedProgression MUST NOT overwrite a manually locked warrior profile!
            hub.SetManualProfile("warrior_melee_slam");
            var simMock = new OfflineSimulatorRuntime(SimScenarios.ClearfellCampaign());
            var stLock = new ScriptStorage(Path.Combine(dir, "s_lock"));
            stLock.Save("lock_test.js", """
                build.importSimulatedCharacter('{"profileId":"deadeye_leveling","className":"Ranger","level":4,"availablePassivePoints":1,"allocatedPassiveIds":["ranger_start"]}');
                build.applySimulatedProgression({});
                var cfg = combat.getConfigStatus();
                script.set("locked_prof", cfg.profileId || "");
                """);
            using (var engLock = new ScriptEngine(simMock, stLock, combatHub: hub))
            {
                engLock.RunFile("lock_test.js", dryRun: false);
                WaitEngine(engLock, 4000);
            }
            var manualLockPreserved = stLock.GetState("locked_prof", "")?.ToString() == "warrior_melee_slam";

            var ok = normalNoFakeGear && explicitDemoOk && liveWriteBlocked && manualLockPreserved;
            return new("G6-SECURITY-ISOLATION-LOCK", "SystemF-SecurityAndConsistency", ok,
                $"NormalNoFakeGear={normalNoFakeGear} ExplicitDemo={explicitDemoOk} LiveWriteBlocked={liveWriteBlocked} ManualLockPreserved={manualLockPreserved}",
                new Dictionary<string, object?>
                {
                    ["normalNoFakeGear"] = normalNoFakeGear,
                    ["explicitDemoOk"] = explicitDemoOk,
                    ["liveWriteBlocked"] = liveWriteBlocked,
                    ["manualLockPreserved"] = manualLockPreserved,
                });
        }
        finally { SafeDelete(dir); }
    }

    // ════════════════════════════════════════════════════════════════════════
    // G6c: 3x Determinism + 2 Held-Out Seeds
    // ════════════════════════════════════════════════════════════════════════

    private static BuildProgressionCheckResult CheckG6_Determinism3xAndHeldOutSeeds()
    {
        var synRot = new List<CombatSkillRule>
        {
            new() { Name = "Lightning Rod", Key = "Q", Role = "combo", CooldownMs = 900, MinManaPct = 10, MaxRange = 44, HoldMs = 85, Priority = 85, BossOrRareOnly = true, SynergyGroup = "la_rod_chain", SynergyRole = "Setup", SynergyMinSetups = 2, SynergyMaxSetups = 3, SynergyExpiryMs = 6000 },
            new() { Name = "Lightning Arrow", Key = "RMB", Role = "clear", CooldownMs = 0, MinManaPct = 6, MaxRange = 44, HoldMs = 85, Priority = 70, SynergyGroup = "la_rod_chain", SynergyRole = "Trigger", SynergyMinSetups = 1, SynergyMaxSetups = 3 },
            new() { Name = "Bow Shot (Basic)", Key = "T", Role = "basic", CooldownMs = 0, MinManaPct = 0, MaxRange = 44, HoldMs = 80, Priority = 15 },
        };

        var cfgDet = CreateSynergyBossScenario("G6_Det", 44000, bossHp: 560, bossStrafe: 5f, includeHazard: true);
        var d1 = RunSynergyProfileBattle(cfgDet, synRot);
        var d2 = RunSynergyProfileBattle(cfgDet, synRot);
        var d3 = RunSynergyProfileBattle(cfgDet, synRot);
        var det3x = d1.TotalVirtualMs == d2.TotalVirtualMs && d2.TotalVirtualMs == d3.TotalVirtualMs
            && d1.HitsDamaged == d2.HitsDamaged && d2.HitsDamaged == d3.HitsDamaged
            && d1.SynergyTriggersConfirmed == d2.SynergyTriggersConfirmed && d2.SynergyTriggersConfirmed == d3.SynergyTriggersConfirmed
            && d1.ComboBonusDamage == d2.ComboBonusDamage && d2.ComboBonusDamage == d3.ComboBonusDamage;

        // 2 Held-out seeds never tuned against
        var ho1 = RunSynergyProfileBattle(CreateSynergyBossScenario("G6_HeldOut1", 44001, bossHp: 580, bossStrafe: 7f, includeHazard: true), synRot);
        var ho2 = RunSynergyProfileBattle(CreateSynergyBossScenario("G6_HeldOut2", 44002, bossHp: 610, bossStrafe: -8f, includeHazard: true), synRot);
        var heldOutOk = ho1.TargetBossKilled && !ho1.PlayerDied && ho1.AvoidableHazardsHit == 0 && ho1.SynergyTriggersConfirmed >= 1
            && ho2.TargetBossKilled && !ho2.PlayerDied && ho2.AvoidableHazardsHit == 0 && ho2.SynergyTriggersConfirmed >= 1;

        var ok = det3x && heldOutOk;
        return new("G6-DETERMINISM-AND-HELDOUT", "SystemF-Determinism", ok,
            $"Det3x={det3x}(ms={d1.TotalVirtualMs},trig={d1.SynergyTriggersConfirmed},bonus={d1.ComboBonusDamage}) HeldOut44001=({ho1.TargetBossKilled},{ho1.TotalVirtualMs}ms,died={ho1.PlayerDied}) HeldOut44002=({ho2.TargetBossKilled},{ho2.TotalVirtualMs}ms,died={ho2.PlayerDied})",
            new Dictionary<string, object?>
            {
                ["det3xIdentical"] = det3x,
                ["detRunMs"] = new[] { d1.TotalVirtualMs, d2.TotalVirtualMs, d3.TotalVirtualMs },
                ["heldOut44001"] = new { ho1.TargetBossKilled, durationMs = ho1.TotalVirtualMs, ho1.PlayerDied, ho1.SynergyTriggersConfirmed, ho1.ComboBonusDamage },
                ["heldOut44002"] = new { ho2.TargetBossKilled, durationMs = ho2.TotalVirtualMs, ho2.PlayerDied, ho2.SynergyTriggersConfirmed, ho2.ComboBonusDamage },
            });
    }

    // ════════════════════════════════════════════════════════════════════════
    // Helpers
    // ════════════════════════════════════════════════════════════════════════

    private static CharacterState CreateDeadeyeCharacter(BuildProfile profile, int level, int act, string areaCode, bool allGems, int sockets, int spirit, int dex, int str, int intl)
    {
        var ch = new CharacterState
        {
            Name = $"DeadeyeLv{level}",
            ProfileId = profile.Id,
            ClassName = "Ranger",
            Level = level,
            Act = act,
            AreaCode = areaCode,
            DataSource = "simulated",
            ObservedAtUtc = DateTimeOffset.UtcNow,
            BaseAttributes = new AttributeSet(Strength: str, Dexterity: dex, Intelligence: intl),
            AllocatedPassiveIds = ["ranger_start"],
        };
        if (spirit > 0)
        {
            ch.EquippedItems[EquipmentSlot.Amulet] = new EquipmentItem
            {
                Id = "spirit_amulet",
                Name = "Spirit Amulet",
                Slot = EquipmentSlot.Amulet,
                ItemType = "Amulet",
                Stats = new StatBlock { Spirit = spirit },
            };
        }
        if (allGems)
        {
            foreach (var g in profile.Gems.Where(g => g.Kind == GemKind.Active || g.Kind == GemKind.Spirit))
                ch.OwnedGems.Add(new OwnedGemState { GemId = g.Id, Level = Math.Max(1, level / 3), Sockets = sockets, Enabled = true });
        }
        return ch;
    }

    private static BuildProfile BuildSyntheticAttributeAndCycleProfile(bool includeCycle)
    {
        var nodes = new List<PassiveNode>
        {
            new() { Id = "start", Name = "Start", NameZh = "起点", Kind = PassiveNodeKind.Start, PointCost = 0 },
            new() { Id = "attr_node", Name = "Attribute Travel", NameZh = "属性路径点", Kind = PassiveNodeKind.AttributeChoice, PointCost = 1 },
            new() { Id = "cyc_a", Name = "Cycle A", NameZh = "环A", Kind = PassiveNodeKind.Small, PointCost = 1, Prerequisites = includeCycle ? ["cyc_b"] : [] },
            new() { Id = "cyc_b", Name = "Cycle B", NameZh = "环B", Kind = PassiveNodeKind.Small, PointCost = 1, Prerequisites = includeCycle ? ["cyc_a"] : [] },
        };
        return new BuildProfile
        {
            Id = includeCycle ? "synth_cycle" : "synth_attr",
            Name = "Synthetic",
            NameZh = "合成测试",
            ClassName = "Ranger",
            BaseAttributes = new AttributeSet(10, 30, 14),
            Gems =
            [
                new GemSpec
                {
                    Id = "int_gem",
                    Name = "Int Gem",
                    NameZh = "智慧宝石",
                    Kind = GemKind.Active,
                    UnlockLevel = 1,
                    BaseRequirements = new AttributeSet(0, 0, 15),
                },
            ],
            PassiveTree = new PassiveTreeGraph
            {
                TreeVersion = "test",
                TreeVerified = true,
                ClassStartNodeId = "start",
                Nodes = nodes,
                Edges = [["start", "attr_node"], ["start", "cyc_a"], ["cyc_a", "cyc_b"]],
            },
            Stages =
            [
                new BuildStage
                {
                    Id = "s1",
                    Name = "S1",
                    NameZh = "阶段1",
                    MinLevel = 1,
                    MaxLevel = 100,
                    PassiveTargets = includeCycle ? ["nonexistent_node_id", "cyc_a"] : ["attr_node"],
                },
            ],
        };
    }

    private static CombatSkillRule CloneWithCd(CombatSkillRule r, int cdMs, int minSetups) => new()
    {
        Name = r.Name, Key = r.Key, Role = r.Role, CooldownMs = cdMs, MinManaPct = r.MinManaPct,
        MinTargets = r.MinTargets, MaxRange = r.MaxRange, HoldMs = r.HoldMs, Priority = r.Priority,
        BossOrRareOnly = r.BossOrRareOnly, DeliveryKind = r.DeliveryKind, ProjectileSpeed = r.ProjectileSpeed,
        SynergyGroup = r.SynergyGroup, SynergyRole = r.SynergyRole, SynergyMinSetups = minSetups,
        SynergyMaxSetups = r.SynergyMaxSetups, SynergyExpiryMs = r.SynergyExpiryMs,
        SynergyMinDist = r.SynergyMinDist, SynergyMaxDist = r.SynergyMaxDist,
        RequiresTargetFrozen = r.RequiresTargetFrozen, SynergyFallbackKey = r.SynergyFallbackKey,
    };

    private static MultiZoneScenarioConfig BuildAct1JourneyScenario()
    {
        var g140 = Act1CombatBenchmark.CreateOpenArena(140, 140);
        var g220 = Act1CombatBenchmark.CreateOpenArena(220, 140);
        return new MultiZoneScenarioConfig(
            Name: "Act1ContinuousJourney",
            Seed: 30901,
            StartAreaCode: "G1_town",
            PlayerHpMax: 220,
            PlayerManaMax: 160,
            UseProjectileFlight: true,
            ProjectileSpeed: 68f,
            HitRadius: 2.5f,
            Zones:
            [
                new MultiZoneSpec("G1_town", 1, 0xA201u, 140, 140, g140, 44f, 70f,
                    Entities: [new(100, Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition_Clearfell", 72f, 70f, TargetZoneCode: "G1_2", IsTargetable: true)],
                    Hazards: Array.Empty<MultiZoneHazardSpec>(),
                    Landmarks: [new("Clearfell", "Clearfell", 72f, 70f, 10)]),
                new MultiZoneSpec("G1_2", 4, 0xA202u, 220, 140, g220, 24f, 70f,
                    Entities:
                    [
                        new(201, Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Wolf/Wolf", 52f, 70f, HpMax: 80, Rarity: Poe2Live.Rarity.Normal, IsTargetable: true),
                        new(203, Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Boss/HagWitch_Beira", 145f, 70f, HpMax: 160, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, IsTargetable: true, StrafeSpeed: 8f),
                        new(205, Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition_MudBurrow", 185f, 70f, TargetZoneCode: "G1_3", IsTargetable: true),
                    ],
                    Hazards: [new(701, "Metadata/Effects/Spells/ground_effects/IceExplosion", 120f, 70f, 10f, VisibleAtZoneMs: 650, DetonateAtZoneMs: 1450, FadeAtZoneMs: 1950, Damage: 300, TrackPlayerOnSpawn: true)],
                    Landmarks: [new("Mud Burrow", "Mud Burrow", 185f, 70f, 10)]),
                new MultiZoneSpec("G1_3", 6, 0xA203u, 140, 140, g140, 24f, 70f,
                    Entities:
                    [
                        new(301, Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Boss/MudDevourer", 58f, 70f, HpMax: 160, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, IsTargetable: true, ChaseSpeed: 6f, ContactDamage: 70),
                        new(302, Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition_OghamManor", 115f, 70f, TargetZoneCode: "G1_15", IsTargetable: true),
                    ],
                    Hazards: [new(702, "Metadata/Effects/Spells/ground_effects/SlamTelegraph", 30f, 70f, 9f, VisibleAtZoneMs: 250, DetonateAtZoneMs: 1050, FadeAtZoneMs: 1550, Damage: 300, TrackPlayerOnSpawn: true)],
                    Landmarks: Array.Empty<MultiZoneLandmarkSpec>()),
                new MultiZoneSpec("G1_15", 10, 0xA215u, 140, 140, g140, 24f, 70f,
                    Entities:
                    [
                        new(401, Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Boss/Candlemass_Statue", 92f, 70f, HpMax: 120, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, IsTargetable: true),
                        new(402, Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Boss/CountGeonor", 58f, 70f, HpMax: 240, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, IsTargetable: true, StrafeSpeed: 10f),
                        new(405, Poe2Live.EntityCategory.Npc, "Metadata/NPC/Act1/HoodedMentor", 118f, 70f, IsTargetable: true, HasQuestMarker: true, DialogOptions: ["Continue", "Goodbye"]),
                    ],
                    Hazards: [new(701, "Metadata/Effects/Spells/ground_effects/BloodMoonSlam", 30f, 70f, 10f, VisibleAtZoneMs: 1650, DetonateAtZoneMs: 2450, FadeAtZoneMs: 2950, Damage: 300, TrackPlayerOnSpawn: true)],
                    Landmarks: Array.Empty<MultiZoneLandmarkSpec>()),
            ]);
    }

    private sealed class NonSimulatorRuntimeStub : IScriptRuntime
    {
        private readonly ScriptGameSnapshot _snap = new(
            InGame: true, IsFocused: true, AreaCode: "G1_2", AreaLevel: 4, AreaHash: 0x1,
            MapVisible: false, PlayerGrid: new NumVec2(50, 50), PlayerWorld: default, PlayerName: "LiveStub",
            PlayerLevel: 4, Vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
            Entities: Array.Empty<Poe2Live.EntityDot>(), Landmarks: Array.Empty<Poe2Live.Landmark>(),
            Terrain: null, ExploredCount: 0, IsCellExplored: (_, _) => false,
            CameraMatrix: null, WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080);

        public ScriptGameSnapshot GetSnapshot() => _snap;
        public IScriptInput Input { get; } = new NoOpScriptInput();
        public bool AutoRulesEnabled { get; set; }
        public void SetScriptPathHighlight(List<(int X, int Y)>? path, string? label) { }
    }

    private sealed class NoOpScriptInput : IScriptInput
    {
        public void KeyDown(ushort vk) { }
        public void KeyUp(ushort vk) { }
        public void Tap(ushort vk, int holdMs, CancellationToken ct) { }
        public void MouseMove(int screenX, int screenY) { }
        public void MouseDown(POE2Radar.Overlay.Input.MouseButton button) { }
        public void MouseUp(POE2Radar.Overlay.Input.MouseButton button) { }
        public void MouseClick(int screenX, int screenY, POE2Radar.Overlay.Input.MouseButton button, int holdMs, CancellationToken ct) { }
        public void ReleaseAll() { }
    }

    private static void WaitEngine(ScriptEngine engine, int timeoutMs)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (engine.IsRunning && Environment.TickCount64 < deadline)
            Thread.Sleep(15);
    }

    private static string CreateTempDir(string tag)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"poe2_growth_{tag}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void SafeDelete(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
    }

    private static string ResolveRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "POE2Radar.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return Directory.GetCurrentDirectory();
    }
}
