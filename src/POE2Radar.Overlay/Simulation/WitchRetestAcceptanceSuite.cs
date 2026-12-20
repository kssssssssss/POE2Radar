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

public sealed record WitchRetestCheckResult(
    string Id,
    string Category,
    bool Passed,
    string Summary,
    IReadOnlyDictionary<string, object?> Evidence);

public sealed record BossEncounterSnapshot(
    string PhaseLabel,
    int Level,
    string StageId,
    double ComputedDirectDps,
    double ComputedMinionDps,
    int ActivePersistentMinionCap,
    string ReadinessVerdict,
    bool TargetBossKilled,
    bool PlayerDied,
    long KillTimeMs,
    int PlayerDirectDamageDealt,
    int MinionDamageDealt,
    int MinionAttackCount,
    int MinionDeaths,
    int MinionDowntimeMs,
    int ComboBonusDamage,
    int AvoidableHazardsHit,
    int InvalidSkillDispatches,
    int DuplicatePersistentSummonCasts);

public sealed record BossBeforeAfterComparison(
    string BossId,
    string BossNameZh,
    string AreaCode,
    int Seed,
    BossEncounterSnapshot Before,
    BossEncounterSnapshot After,
    bool Improved,
    IReadOnlyList<string> UnimprovedItems,
    string SummaryZh);

public sealed record WitchJourneyStepRecord(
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
    double DirectDpsBefore,
    double DirectDpsAfter,
    double MinionDpsBefore,
    double MinionDpsAfter,
    int MinionCapBefore,
    int MinionCapAfter,
    double EhpBefore,
    double EhpAfter,
    double ColdResBefore,
    double ColdResAfter,
    string? BossReadinessBefore,
    string? BossReadinessAfter,
    string RoiSummaryZh);

public sealed record WitchRetestAcceptanceReport(
    string Label,
    string GeneratedAtUtc,
    bool AllPassed,
    int PassedCount,
    int TotalCount,
    IReadOnlyList<WitchRetestCheckResult> Checks,
    IReadOnlyList<BossBeforeAfterComparison> BossBeforeAfter,
    IReadOnlyList<WitchJourneyStepRecord> ContinuousWitchJourney);

/// <summary>
/// Full offline acceptance suite for the Witch -> Infernalist -> Demon Magus -> Spark Chaos Zealot
/// retest (W1 Character Isolation &amp; Host Restart, W2 6-Act Progression &amp; Official 1.0.0 Tree,
/// W3 Equipment Legality &amp; Anti-Bait Controls, W4 11 Minion Edge Cases, W5 Lethal Combat Controls &amp;
/// 3 Act 1 Bosses Before/After, W6 Full Unmodified campaign_act1.js via RunFile &amp; Web API +
/// 3x Determinism + Held-Out Seeds + Return to Deadeye A).
/// </summary>
public static class WitchRetestAcceptanceSuite
{
    private static readonly JsonSerializerOptions PrettyJson = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    public static WitchRetestAcceptanceReport RunAll(string label, string? repoRoot = null)
    {
        var root = repoRoot ?? ResolveRepoRoot();
        var bossComparisons = new List<BossBeforeAfterComparison>();
        var journey = new List<WitchJourneyStepRecord>();

        var checks = new List<WitchRetestCheckResult>
        {
            CheckW1_CharacterIsolationAndHostRestart(),
            CheckW2_WitchSixActProgressionSpiritAndOfficialTree(root),
            CheckW3_EquipmentLegalityAndAntiBaitControls(),
            CheckW4_ElevenMinionEdgeCases(),
            CheckW5_LethalControlsAndThreeAct1BossesBeforeAfter(bossComparisons),
            CheckW6_FullCampaignAct1WitchE2eDeterminismAndReturnToA(root, journey),
        };

        var passed = checks.Count(c => c.Passed);
        return new WitchRetestAcceptanceReport(
            Label: label,
            GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
            AllPassed: passed == checks.Count,
            PassedCount: passed,
            TotalCount: checks.Count,
            Checks: checks,
            BossBeforeAfter: bossComparisons,
            ContinuousWitchJourney: journey);
    }

    public static void WriteJson(
        WitchRetestAcceptanceReport report,
        string path,
        string? journeyLogPath = null,
        string? bossComparisonPath = null)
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
                totalSteps = report.ContinuousWitchJourney.Count,
                steps = report.ContinuousWitchJourney,
            }, PrettyJson), Encoding.UTF8);
        }

        if (!string.IsNullOrWhiteSpace(bossComparisonPath))
        {
            var bDir = Path.GetDirectoryName(Path.GetFullPath(bossComparisonPath));
            if (!string.IsNullOrEmpty(bDir)) Directory.CreateDirectory(bDir);
            File.WriteAllText(bossComparisonPath, JsonSerializer.Serialize(new
            {
                report.Label,
                report.GeneratedAtUtc,
                bossCount = report.BossBeforeAfter.Count,
                comparisons = report.BossBeforeAfter,
            }, PrettyJson), Encoding.UTF8);
        }
    }

    // ════════════════════════════════════════════════════════════════════════
    // W1: FIRST FAILING TEST — Character Isolation, Restart & Same-Class Guard
    // ════════════════════════════════════════════════════════════════════════

    private static WitchRetestCheckResult CheckW1_CharacterIsolationAndHostRestart()
    {
        var dir = CreateTempDir("w1_iso");
        try
        {
            var hubDir = Path.Combine(dir, "hub");
            var scriptsDir = Path.Combine(dir, "scripts");

            // 0) Pre-populate legacy unscoped keys in _state.json (must remain untouched!)
            var storage1 = new ScriptStorage(scriptsDir);
            storage1.SetState("act1:normal:a1_beira_killed", true);
            storage1.SetState("act1:normal:a1_geonor_killed", true);
            storage1.SetState("build_active_profile", "deadeye_leveling");
            storage1.SetState("legacy_unscoped_marker", "do_not_delete_or_inherit");

            var hub1 = CombatConfigHub.CreateIsolated(hubDir);

            // 1) Role A: Existing Deadeye with gear, passives, milestones, ManualLocked, deadeye_safe_kite.plugin.js
            var roleA = CreateDeadeyeRoleA();
            var scopeA = roleA.ResolveCharacterScopeKey();
            hub1.SwitchCharacter(roleA, combatProfileId: "deadeye_ranged_kite", buildProfileId: "deadeye_leveling", lockManual: true);
            var (plugOk, _, _) = hub1.SetManualPlugin("deadeye_safe_kite.plugin.js");
            storage1.SetScopedState(scopeA, "act1:normal:a1_beira_killed", true);
            storage1.SetScopedState(scopeA, "act1:normal:a1_devourer_killed", true);
            storage1.SetScopedState(scopeA, "act1:normal:a1_geonor_killed", true);
            storage1.SetScopedState(scopeA, "act1:normal:last_zone", "G1_15");
            storage1.SetScopedState(scopeA, "build_last_synced_level", 18);

            // 2) Create fresh synthetic Witch B (witch_fresh_01, Lv 1, unascended, G1_1)
            var witchB = CreateFreshSyntheticWitch("witch_fresh_01", displayName: "SharedWitchDisplay");
            var scopeB = witchB.ResolveCharacterScopeKey();
            hub1.SwitchCharacter(witchB);

            var profB = hub1.ResolveActiveProfile(out _, out _);
            var witchBStage = StageResolver.ResolveDetailed(hub1.Builds.GetProfile("witch_minion_leveling")!, witchB);

            bool bCleanOnSwitch = plugOk
                && string.Equals(hub1.ActiveCharacterScopeKey, scopeB, StringComparison.OrdinalIgnoreCase)
                && profB.Id == "witch_minion_safe"
                && hub1.ActiveCharacterBuildProfileId == "witch_minion_leveling"
                && hub1.Mode == CombatConfigMode.AutoRecommend
                && string.IsNullOrEmpty(hub1.ActivePluginName)
                && string.IsNullOrEmpty(profB.CustomPluginName)
                && witchBStage.ExecutableStage.Id == "witch_act1_beach"
                && storage1.GetScopedState(scopeB, "act1:normal:a1_beira_killed", false) is false
                && storage1.GetScopedState(scopeB, "act1:normal:a1_geonor_killed", false) is false
                && string.IsNullOrEmpty(storage1.GetScopedState(scopeB, "act1:normal:last_zone", "")?.ToString())
                && Convert.ToInt32(storage1.GetScopedState(scopeB, "build_last_synced_level", 0)) == 0;

            bool legacyUntouched = string.Equals(storage1.GetState("legacy_unscoped_marker", "")?.ToString(), "do_not_delete_or_inherit", StringComparison.Ordinal)
                && storage1.GetState("act1:normal:a1_beira_killed", false) is true
                && string.Equals(storage1.GetState("build_active_profile", "")?.ToString(), "deadeye_leveling", StringComparison.Ordinal);

            // Record some Witch B progress before simulated host restart
            storage1.SetScopedState(scopeB, "act1:normal:last_zone", "G1_1");

            // 3) Simulate Host Restart: brand new CombatConfigHub & ScriptStorage from same disk dirs
            var hubRestarted = CombatConfigHub.CreateIsolated(hubDir);
            var storageRestarted = new ScriptStorage(scriptsDir);
            var profBAfterRestart = hubRestarted.ResolveActiveProfile(out _, out _);
            var snapBAfterRestart = hubRestarted.GetImportedCharacterClone();

            bool bPreservedAfterRestart = string.Equals(hubRestarted.ActiveCharacterScopeKey, scopeB, StringComparison.OrdinalIgnoreCase)
                && profBAfterRestart.Id == "witch_minion_safe"
                && hubRestarted.ActiveCharacterBuildProfileId == "witch_minion_leveling"
                && string.IsNullOrEmpty(hubRestarted.ActivePluginName)
                && snapBAfterRestart is { Level: 1, ClassName: "Witch", Ascendancy: "", IsSynthetic: true }
                && snapBAfterRestart.CompletedMilestones.Count == 0
                && storageRestarted.GetScopedState(scopeB, "act1:normal:a1_geonor_killed", false) is false
                && string.Equals(storageRestarted.GetScopedState(scopeB, "act1:normal:last_zone", "")?.ToString(), "G1_1", StringComparison.Ordinal);

            // 4) Switch back B -> A after host restart: A must restore 100% intact!
            var switchedBackA = hubRestarted.SwitchCharacterByScope(scopeA);
            var profARestored = hubRestarted.ResolveActiveProfile(out _, out _);
            var snapARestored = hubRestarted.GetImportedCharacterClone();
            bool aRestored100 = switchedBackA
                && string.Equals(hubRestarted.ActiveCharacterScopeKey, scopeA, StringComparison.OrdinalIgnoreCase)
                && profARestored.Id == "deadeye_ranged_kite"
                && hubRestarted.Mode == CombatConfigMode.ManualLocked
                && string.Equals(hubRestarted.ActivePluginName, "deadeye_safe_kite.plugin.js", StringComparison.OrdinalIgnoreCase)
                && string.Equals(profARestored.CustomPluginName, "deadeye_safe_kite.plugin.js", StringComparison.OrdinalIgnoreCase)
                && snapARestored is { Level: 18, ClassName: "Ranger", ProfileId: "deadeye_leveling" }
                && snapARestored.EquippedItems.ContainsKey(EquipmentSlot.MainHand)
                && snapARestored.CompletedMilestones.Contains("a1_geonor_killed")
                && snapARestored.AllocatedPassiveIds.Contains("primal_sundering")
                && storageRestarted.GetScopedState(scopeA, "act1:normal:a1_geonor_killed", false) is true;

            // 5) Two same-class Witches with IDENTICAL display name & class ("SharedWitchDisplay" / "Witch")
            //    differing ONLY in CharacterId (witch_fresh_01 vs witch_fresh_02)
            var witch1Progressed = CreateFreshSyntheticWitch("witch_fresh_01", displayName: "SharedWitchDisplay");
            witch1Progressed.Level = 10;
            witch1Progressed.CompletedMilestones.Add("a1_beira_killed");
            hubRestarted.SwitchCharacter(witch1Progressed);
            storageRestarted.SetScopedState(scopeB, "act1:normal:a1_beira_killed", true);

            var witch2Fresh = CreateFreshSyntheticWitch("witch_fresh_02", displayName: "SharedWitchDisplay");
            var scopeB2 = witch2Fresh.ResolveCharacterScopeKey();
            hubRestarted.SwitchCharacter(witch2Fresh);

            var snapB2 = hubRestarted.GetImportedCharacterClone();
            bool twoSameClassWitchesIsolated = !string.Equals(scopeB, scopeB2, StringComparison.OrdinalIgnoreCase)
                && string.Equals(hubRestarted.ActiveCharacterScopeKey, scopeB2, StringComparison.OrdinalIgnoreCase)
                && snapB2 is { Level: 1, CharacterId: "witch_fresh_02" }
                && !snapB2.CompletedMilestones.Contains("a1_beira_killed")
                && storageRestarted.GetScopedState(scopeB2, "act1:normal:a1_beira_killed", false) is false
                && storageRestarted.GetScopedState(scopeB, "act1:normal:a1_beira_killed", false) is true
                && hubRestarted.SwitchCharacterByScope(scopeB)
                && hubRestarted.GetImportedCharacterClone() is { Level: 10, CharacterId: "witch_fresh_01" };

            var ok = bCleanOnSwitch && legacyUntouched && bPreservedAfterRestart && aRestored100 && twoSameClassWitchesIsolated;
            return new("W1-CHARACTER-ISOLATION-RESTART", "W1-Isolation", ok,
                $"BClean={bCleanOnSwitch} LegacyIntact={legacyUntouched} BAfterRestart={bPreservedAfterRestart} ARestored100={aRestored100} TwoWitchesIso={twoSameClassWitchesIsolated}",
                new Dictionary<string, object?>
                {
                    ["scopeA"] = scopeA,
                    ["scopeB1"] = scopeB,
                    ["scopeB2"] = scopeB2,
                    ["bCleanOnSwitch"] = bCleanOnSwitch,
                    ["legacyUntouched"] = legacyUntouched,
                    ["bPreservedAfterRestart"] = bPreservedAfterRestart,
                    ["aRestored100"] = aRestored100,
                    ["twoSameClassWitchesIsolated"] = twoSameClassWitchesIsolated,
                });
        }
        finally { SafeDelete(dir); }
    }

    // ════════════════════════════════════════════════════════════════════════
    // W2: 6-Act Witch Infernalist Progression, Spirit Math & Official 1.0.0 Tree
    // ════════════════════════════════════════════════════════════════════════

    private static WitchRetestCheckResult CheckW2_WitchSixActProgressionSpiritAndOfficialTree(string repoRoot)
    {
        var reg = new BuildProfileRegistry();
        var witch = reg.GetProfile("witch_minion_leveling");
        if (witch is null)
            return new("W2-6ACT-AND-OFFICIAL-TREE", "W2-Progression", false, "witch_minion_leveling profile missing!", new Dictionary<string, object?>());

        var validationErrors = BuildProfileRegistry.ValidateProfile(witch);

        // 1) All 8 stages across Acts 1-6 resolve cleanly when gates are satisfied
        var stageCases = new (string ExpectedId, int Lv, int Act, string Area, int Spirit, int Dex, int Intl, bool Ascended, bool HasBindSpectre)[]
        {
            ("witch_act1_beach", 1, 1, "G1_1", 0, 7, 15, false, false),
            ("witch_act1_ed_contagion", 5, 1, "G1_2", 100, 10, 22, false, false),
            ("witch_act1_sniper_spear", 10, 1, "G1_15", 130, 18, 28, false, false),
            ("witch_act2_infernalist_demon", 20, 2, "G2_5", 130, 24, 42, true, false),
            ("witch_act3_zealot_spectre", 35, 3, "G3_6", 160, 28, 65, true, true),
            ("witch_act4_spectre_scale", 52, 4, "G4_5", 160, 32, 95, true, true),
            ("witch_act5_spirit_100", 57, 5, "G5_7", 200, 34, 110, true, true),
            ("witch_act6_maps", 65, 6, "G6_7", 200, 36, 130, true, true),
        };

        var stageMap = new Dictionary<string, string>();
        bool all8StagesOk = witch.Stages.Count == 8;
        foreach (var sc in stageCases)
        {
            var ch = BuildWitchAtProgression(witch, sc.Lv, sc.Act, sc.Area, sc.Spirit, sc.Dex, sc.Intl, sc.Ascended, sc.HasBindSpectre);
            var res = StageResolver.ResolveDetailed(witch, ch);
            stageMap[sc.ExpectedId] = $"{res.RecommendedStage.Id}/{res.ExecutableStage.Id}";
            if (!string.Equals(res.RecommendedStage.Id, sc.ExpectedId, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(res.ExecutableStage.Id, sc.ExpectedId, StringComparison.OrdinalIgnoreCase))
            {
                all8StagesOk = false;
            }
        }

        // 2) Campaign rewards: 100 permanent Spirit (30+30+40) & 24 weapon-set passive points (no Sceptre weapon spirit counted as permanent!)
        int totalPermSpiritRewards = witch.CampaignRewards.Sum(r => r.GrantedSpirit);
        int totalWeaponSetPassiveRewards = witch.CampaignRewards.Sum(r => r.GrantedPassivePoints);
        bool permSpiritProgressionOk = totalPermSpiritRewards == 100
            && witch.CampaignRewards.Where(r => r.Act <= 1).Sum(r => r.GrantedSpirit) == 30
            && witch.CampaignRewards.Where(r => r.Act <= 3).Sum(r => r.GrantedSpirit) == 60
            && witch.CampaignRewards.Where(r => r.Act <= 5).Sum(r => r.GrantedSpirit) == 100
            && totalWeaponSetPassiveRewards == 24;

        // 3) Spirit budget math (160 total Spirit):
        //    Fixture A: 2x39 + 2x35 = 148 <= 160 (rem 12) -> 2+2 legal
        //    Fixture B: 2x55 + 2x35 = 180 > 160 -> MUST downgrade to 2+1 (145) or 1+2 (125)
        //    Fixture C: Fixture A + 30 extra reserve = 178 > 160 -> MUST reduce by 1 unit (or disable reserve)
        static (bool Legal2Plus2, int MaxLegalPairsCost, int Remaining, int DowngradedZ, int DowngradedS) EvalSpiritBudget(int totalSpirit, int zealotCost, int sniperCost, int otherReserve)
        {
            int avail = Math.Max(0, totalSpirit - otherReserve);
            int cost22 = 2 * zealotCost + 2 * sniperCost;
            if (cost22 <= avail) return (true, cost22, avail - cost22, 2, 2);
            int cost21 = 2 * zealotCost + 1 * sniperCost;
            if (cost21 <= avail) return (false, cost21, avail - cost21, 2, 1);
            int cost12 = 1 * zealotCost + 2 * sniperCost;
            if (cost12 <= avail) return (false, cost12, avail - cost12, 1, 2);
            return (false, zealotCost, Math.Max(0, avail - zealotCost), 1, 0);
        }

        var budget39 = EvalSpiritBudget(160, 39, 35, 0);
        var budget55 = EvalSpiritBudget(160, 55, 35, 0);
        var budgetExtra30 = EvalSpiritBudget(160, 39, 35, 30);
        bool spiritMathOk = budget39 is { Legal2Plus2: true, MaxLegalPairsCost: 148, Remaining: 12 }
            && budget55 is { Legal2Plus2: false, MaxLegalPairsCost: 145, Remaining: 15, DowngradedZ: 2, DowngradedS: 1 }
            && budgetExtra30 is { Legal2Plus2: false, DowngradedZ: 2, DowngradedS: 1 };

        // 4) Missing gem / Spear DEX / Spirit / Unascended fallbacks (NEVER stalls or fakes)
        var missingSpearChar = BuildWitchAtProgression(witch, 10, 1, "G1_11", 130, 18, 28, ascended: false, hasBindSpectre: false);
        missingSpearChar.OwnedGems.RemoveAll(g => g.GemId == "explosive_spear");
        var fbMissingSpear = StageResolver.ResolveDetailed(witch, missingSpearChar);

        var lowDexChar = BuildWitchAtProgression(witch, 10, 1, "G1_11", 130, 10, 28, ascended: false, hasBindSpectre: false);
        var fbLowDex = StageResolver.ResolveDetailed(witch, lowDexChar);

        var lowSpiritChar = BuildWitchAtProgression(witch, 10, 1, "G1_11", 0, 18, 28, ascended: false, hasBindSpectre: false);
        var fbLowSpirit = StageResolver.ResolveDetailed(witch, lowSpiritChar);

        var unascendedAct2 = BuildWitchAtProgression(witch, 20, 2, "G2_5", 130, 24, 42, ascended: false, hasBindSpectre: false);
        var fbUnascended = StageResolver.ResolveDetailed(witch, unascendedAct2);

        bool fallbacksOk = fbMissingSpear.IsBlockedFromRecommended && fbMissingSpear.ExecutableStage.Id == "witch_act1_ed_contagion"
            && fbLowDex.IsBlockedFromRecommended && fbLowDex.ExecutableStage.Id == "witch_act1_ed_contagion"
            && fbLowSpirit.IsBlockedFromRecommended && fbLowSpirit.ExecutableStage.Id == "witch_act1_ed_contagion"
            && fbUnascended.IsBlockedFromRecommended && fbUnascended.ExecutableStage.Id == "witch_act1_sniper_spear";

        // 5) Official 1.0.0 Witch Tree verification (OfficialClassIndex=1, start 54447, 12 verified notables)
        string[] required12Notables = ["5777", "34553", "38972", "33240", "41905", "36507", "14945", "21164", "23078", "17229", "11838", "16204"];
        var profileOfficialIds = witch.PassiveTree.Nodes
            .Where(n => !string.IsNullOrWhiteSpace(n.OfficialTreeNodeId))
            .Select(n => n.OfficialTreeNodeId!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var treeDir = Path.Combine(repoRoot, "data", "passive_tree");
        var officialTree = new PassiveTreeRepository(treeDir).GetTree("1.0.0");
        bool official12Verified = witch.OfficialTreeVersion == "1.0.0"
            && witch.OfficialClassIndex == 1
            && witch.FindNode("witch_start")?.OfficialTreeNodeId == "54447"
            && officialTree.GetNode("54447") is not null
            && required12Notables.All(id => profileOfficialIds.Contains(id) && officialTree.GetNode(id) is not null);

        // 6) Passive tree budget: 0pt / 1pt / multi-pt / idempotent / undo / ascendancy pool separation
        var policy = new AutoProgressionPolicy { Enabled = true, AutoAllocatePassives = true, AutoEquipUpgrades = false };
        var treeChar0 = CreateFreshSyntheticWitch("witch_tree_test");
        treeChar0.Level = 6;
        treeChar0.AvailablePassivePoints = 0;

        var (after0, applied0, _) = AutoProgressionPlanner.ApplyPlanToCharacterState(witch, treeChar0, null, policy, unspentPassivePoints: 0);
        var (after1, applied1, _) = AutoProgressionPlanner.ApplyPlanToCharacterState(witch, treeChar0, null, policy, unspentPassivePoints: 1);
        var (after3, applied3, _) = AutoProgressionPlanner.ApplyPlanToCharacterState(witch, treeChar0, null, policy, unspentPassivePoints: 3);
        var (afterIdem, appliedIdem, _) = AutoProgressionPlanner.ApplyPlanToCharacterState(witch, after3, null, policy, unspentPassivePoints: 0);

        // Ascendancy pool separation: 3 normal points NEVER allocate ascendancy nodes; 2 asc points allocate infernalist branch!
        bool normalNeverAllocatesAsc = after3.AllocatedAscendancyIds.Count == 0
            && !after3.AllocatedPassiveIds.Contains("demon_magus", StringComparer.OrdinalIgnoreCase);
        var ascReadyChar = after3.Clone();
        ascReadyChar.Ascendancy = "Infernalist";
        ascReadyChar.AllocatedAscendancyIds.Add("infernalist_start");
        ascReadyChar.AvailableAscendancyPoints = 2;
        var ascSim = PassiveTreeEngine.Simulate(witch, ascReadyChar, new PassiveSimulationRequest
        {
            AddNodeIds = ["infernalist_minion_dmg_small", "demon_magus"],
        });
        bool ascPoolSeparated = normalNeverAllocatesAsc
            && ascSim.Allowed
            && ascSim.NormalPointsDelta == 0
            && ascSim.AscendancyPointsDelta == 2
            && ascSim.SimulatedCharacter.AllocatedAscendancyIds.Contains("demon_magus");

        // Undo / Rollback via isolated hub
        var tmpDir = CreateTempDir("w2_undo");
        bool undoOk;
        try
        {
            var hub = CombatConfigHub.CreateIsolated(tmpDir);
            var vBefore = hub.SetImportedCharacter(treeChar0);
            var vAfter = hub.SetImportedCharacter(after3);
            var rolled = hub.RollbackImportedCharacter();
            undoOk = vAfter > vBefore
                && rolled is not null
                && rolled.StateVersion == vBefore
                && rolled.AllocatedPassiveIds.Count == treeChar0.AllocatedPassiveIds.Count;
        }
        finally { SafeDelete(tmpDir); }

        bool treeOpsOk = applied0 == 0 && after0.AllocatedPassiveIds.Count == 1
            && applied1 == 1 && after1.AllocatedPassiveIds.Count == 2
            && applied3 == 3 && after3.AllocatedPassiveIds.Count == 4
            && appliedIdem == 0 && afterIdem.AllocatedPassiveIds.Count == 4
            && treeChar0.AllocatedPassiveIds.Count == 1 // original never mutated
            && ascPoolSeparated && undoOk;

        var ok = validationErrors.Count == 0 && all8StagesOk && permSpiritProgressionOk && spiritMathOk
            && fallbacksOk && official12Verified && treeOpsOk;

        return new("W2-6ACT-AND-OFFICIAL-TREE", "W2-Progression", ok,
            $"Valid={validationErrors.Count == 0} Stages8={all8StagesOk} Rewards(100Sp/24Pts)={permSpiritProgressionOk} SpiritMath={spiritMathOk} Fallbacks={fallbacksOk} OfficialTree12={official12Verified} TreeOps={treeOpsOk}",
            new Dictionary<string, object?>
            {
                ["validationErrorCount"] = validationErrors.Count,
                ["stages"] = stageMap,
                ["totalPermanentSpiritRewards"] = totalPermSpiritRewards,
                ["totalWeaponSetPassiveRewards"] = totalWeaponSetPassiveRewards,
                ["spiritBudget160_39x2_35x2"] = budget39.MaxLegalPairsCost,
                ["spiritBudget160_55x2_35x2_downgraded"] = $"{budget55.DowngradedZ}+{budget55.DowngradedS}({budget55.MaxLegalPairsCost})",
                ["spiritBudget160_extra30_downgraded"] = $"{budgetExtra30.DowngradedZ}+{budgetExtra30.DowngradedS}({budgetExtra30.MaxLegalPairsCost})",
                ["fallbacks"] = new { missingSpear = fbMissingSpear.ExecutableStage.Id, lowDex = fbLowDex.ExecutableStage.Id, lowSpirit = fbLowSpirit.ExecutableStage.Id, unascendedAct2 = fbUnascended.ExecutableStage.Id },
                ["official12Verified"] = official12Verified,
                ["treeOps"] = new { applied0, applied1, applied3, appliedIdem, ascPoolSeparated, undoOk },
            });
    }

    // ════════════════════════════════════════════════════════════════════════
    // W3: Equipment Legality & Anti-Bait Negative Controls
    // ════════════════════════════════════════════════════════════════════════

    private static WitchRetestCheckResult CheckW3_EquipmentLegalityAndAntiBaitControls()
    {
        var reg = new BuildProfileRegistry();
        var witch = reg.GetProfile("witch_minion_leveling")!;
        var ch = BuildWitchAtProgression(witch, level: 10, act: 1, areaCode: "G1_12", spiritTotal: 130, dex: 18, intl: 28, ascended: false, hasBindSpectre: false);
        // Equip Rattling Sceptre in OffHand (100 Spirit, 2 free Skeletal Warriors, +1 Minion levels) + Amulet (Life + Cold Res)
        ch.SpiritMax = 30; // Act 1 Freythorn permanent 30 Spirit (so Sceptre gives 100 -> 130 total)
        ch.EquippedItems[EquipmentSlot.OffHand] = new EquipmentItem
        {
            Id = "rattling_sceptre_a1",
            Name = "Rattling Sceptre",
            NameZh = "响骨权杖",
            Slot = EquipmentSlot.OffHand,
            ItemType = "Sceptre",
            ItemLevel = 8,
            RequiredLevel = 4,
            GrantedFreeMinionCount = 2,
            GrantedSkillIds = ["skeletal_warrior"],
            GrantedSkillLevel = 4,
            Stats = new StatBlock { Spirit = 100, MinionSkillLevels = 1, MinionDamagePct = 15 },
        };
        ch.EquippedItems[EquipmentSlot.Amulet] = new EquipmentItem
        {
            Id = "life_cold_amulet",
            Name = "Jade Vitality Amulet",
            NameZh = "生命冰抗项链",
            Slot = EquipmentSlot.Amulet,
            ItemType = "Amulet",
            ItemLevel = 9,
            RequiredLevel = 6,
            Stats = new StatBlock { Life = 45, ColdRes = 25, Intelligence = 8 },
        };
        ch.EquippedItems[EquipmentSlot.Boots] = new EquipmentItem
        {
            Id = "plain_boots",
            Name = "Wrapped Boots",
            NameZh = "布鞋",
            Slot = EquipmentSlot.Boots,
            ItemType = "Boots",
            ItemLevel = 4,
            RequiredLevel = 1,
            Stats = new StatBlock { EnergyShield = 12 },
        };

        var baseStats = StatCalculator.Compute(witch, ch);

        // Anti-Bait 1: High-Spell-DPS Caster Wand replacing Rattling Sceptre (DirectDps rises, drops 2 free Skeletal Warriors & 100 Spirit!)
        var baitSpellWand = new EquipmentItem
        {
            Id = "bait_spell_wand",
            Name = "High Spell DPS Caster Focus/Wand",
            NameZh = "高法伤陷阱法杖（无精魂无骷髅）",
            Slot = EquipmentSlot.OffHand,
            ItemType = "Wand",
            ItemLevel = 12,
            RequiredLevel = 8,
            Stats = new StatBlock { SpellDamagePct = 65, FlatAddedSpellDamage = 28, SpellSkillLevels = 2, CastSpeedPct = 18 },
        };
        var baitWandCmp = EquipmentEvaluator.CompareSwap(witch, ch, baitSpellWand);
        bool baitWandRejected = baitWandCmp.Verdict == SwapVerdict.Downgrade
            && baitWandCmp.AfterStats.DirectDps > baitWandCmp.BeforeStats.DirectDps
            && baitWandCmp.AfterStats.ActivePersistentMinionCap < baitWandCmp.BeforeStats.ActivePersistentMinionCap
            && baitWandCmp.AfterStats.ItemGrantedFreeMinions == 0;

        // Anti-Bait 2: +15 Spirit Amulet unable to add +1 Skeletal Sniper (needs 30 Spirit -> cap unchanged!) while losing Life & Cold Res
        var baitSpiritAmulet = new EquipmentItem
        {
            Id = "bait_plus15_spirit_amulet",
            Name = "Solar Amulet (+15 Spirit, -Life/-ColdRes)",
            NameZh = "虚假 +15 精魂项链（无法多招1只且掉血抗）",
            Slot = EquipmentSlot.Amulet,
            ItemType = "Amulet",
            ItemLevel = 10,
            RequiredLevel = 8,
            Stats = new StatBlock { Spirit = 15, Intelligence = 8 },
        };
        var baitSpiritCmp = EquipmentEvaluator.CompareSwap(witch, ch, baitSpiritAmulet);
        bool baitSpiritRejected = baitSpiritCmp.Verdict != SwapVerdict.Upgrade
            && baitSpiritCmp.AfterStats.ActivePersistentMinionCap == baitSpiritCmp.BeforeStats.ActivePersistentMinionCap
            && baitSpiritCmp.AfterStats.SpiritMax == baitSpiritCmp.BeforeStats.SpiritMax + 15
            && baitSpiritCmp.EhpDelta < 0;

        // Positive Control: Real upgraded Minion Sceptre (+30 more Spirit -> +1 Sniper, +2 Minion levels, +MinionDmg) & MS/ColdRes/Life Boots
        var realUpgradeSceptre = new EquipmentItem
        {
            Id = "upgrade_rattling_sceptre",
            Name = "Commander's Rattling Sceptre (+2 Minion, 130 Spirit)",
            NameZh = "指挥官响骨权杖（+2召唤等级，130精魂）",
            Slot = EquipmentSlot.OffHand,
            ItemType = "Sceptre",
            ItemLevel = 12,
            RequiredLevel = 8,
            GrantedFreeMinionCount = 2,
            GrantedSkillIds = ["skeletal_warrior"],
            GrantedSkillLevel = 5,
            Stats = new StatBlock { Spirit = 130, MinionSkillLevels = 2, MinionDamagePct = 32, Life = 20 },
        };
        var realUpgradeBoots = new EquipmentItem
        {
            Id = "upgrade_ms_cold_boots",
            Name = "Froststep Scholar Boots (+15% MS, ColdRes, Life)",
            NameZh = "冰抗移速学者靴",
            Slot = EquipmentSlot.Boots,
            ItemType = "Boots",
            ItemLevel = 10,
            RequiredLevel = 6,
            Stats = new StatBlock { MovementSpeedPct = 15, Life = 38, EnergyShield = 28, ColdRes = 22 },
        };

        var upSceptreCmp = EquipmentEvaluator.CompareSwap(witch, ch, realUpgradeSceptre);
        var upBootsCmp = EquipmentEvaluator.CompareSwap(witch, ch, realUpgradeBoots);
        bool realUpgradesAccepted = upSceptreCmp.Verdict == SwapVerdict.Upgrade
            && upSceptreCmp.AfterStats.MinionDps > upSceptreCmp.BeforeStats.MinionDps
            && upSceptreCmp.AfterStats.ActivePersistentMinionCap > upSceptreCmp.BeforeStats.ActivePersistentMinionCap
            && upBootsCmp.Verdict == SwapVerdict.Upgrade
            && upBootsCmp.MovementSpeedDelta > 0
            && upBootsCmp.ColdResDelta > 0;

        // Verify AutoProgressionPlanner selects ONLY real upgrades and rejects BOTH baits
        var bag = new List<EquipmentItem> { baitSpellWand, baitSpiritAmulet, realUpgradeSceptre, realUpgradeBoots };
        var plan = AutoProgressionPlanner.BuildPlan(witch, ch, bag, new AutoProgressionPolicy { Enabled = true }, unspentPassivePoints: 0);
        bool plannerApprovedOnlyReal = !plan.EquipmentSwaps.First(s => s.ItemId == baitSpellWand.Id).ShouldEquip
            && !plan.EquipmentSwaps.First(s => s.ItemId == baitSpiritAmulet.Id).ShouldEquip
            && plan.EquipmentSwaps.First(s => s.ItemId == realUpgradeSceptre.Id).ShouldEquip
            && plan.EquipmentSwaps.First(s => s.ItemId == realUpgradeBoots.Id).ShouldEquip;

        var ok = baseStats.ActivePersistentMinionCap == 6 // 2 free warriors + floor(130/30)=4 snipers
            && baitWandRejected && baitSpiritRejected && realUpgradesAccepted && plannerApprovedOnlyReal;

        return new("W3-EQUIPMENT-LEGALITY-ANTIBAIT", "W3-Equipment", ok,
            $"BaseCap={baseStats.ActivePersistentMinionCap} BaitWandRejected={baitWandRejected} BaitSpirit15Rejected={baitSpiritRejected} RealUpgradesAccepted={realUpgradesAccepted} PlannerFilterOk={plannerApprovedOnlyReal}",
            new Dictionary<string, object?>
            {
                ["baseMinionDps"] = Math.Round(baseStats.MinionDps, 1),
                ["baseDirectDps"] = Math.Round(baseStats.DirectDps, 1),
                ["baseCap"] = baseStats.ActivePersistentMinionCap,
                ["baitWandVerdict"] = baitWandCmp.Verdict.ToString(),
                ["baitWandDirectDpsDelta"] = Math.Round(baitWandCmp.AfterStats.DirectDps - baitWandCmp.BeforeStats.DirectDps, 1),
                ["baitWandCapBeforeAfter"] = $"{baitWandCmp.BeforeStats.ActivePersistentMinionCap}->{baitWandCmp.AfterStats.ActivePersistentMinionCap}",
                ["baitSpirit15Verdict"] = baitSpiritCmp.Verdict.ToString(),
                ["baitSpirit15CapBeforeAfter"] = $"{baitSpiritCmp.BeforeStats.ActivePersistentMinionCap}->{baitSpiritCmp.AfterStats.ActivePersistentMinionCap}",
                ["upgradeSceptreVerdict"] = upSceptreCmp.Verdict.ToString(),
                ["upgradeSceptreCapBeforeAfter"] = $"{upSceptreCmp.BeforeStats.ActivePersistentMinionCap}->{upSceptreCmp.AfterStats.ActivePersistentMinionCap}",
                ["upgradeBootsVerdict"] = upBootsCmp.Verdict.ToString(),
                ["plannerSelectedIds"] = plan.SelectedEquipmentItemIds,
            });
    }

    // ════════════════════════════════════════════════════════════════════════
    // W4: All 11 Minion Edge Cases (0 Duplicate Persistent Casts, 0 Invalid Dispatches)
    // ════════════════════════════════════════════════════════════════════════

    private static WitchRetestCheckResult CheckW4_ElevenMinionEdgeCases()
    {
        var arena = Act1CombatBenchmark.CreateOpenArena(140, 140);

        // Edge 1: No minions (Lv 1 Beach -> falls back to Unearth + Contagion, spawns temp BoneConstruct)
        var e1Bar = new Dictionary<string, SimSkillSlot>(StringComparer.OrdinalIgnoreCase)
        {
            ["Q"] = new("Contagion", ManaCost: 8, CooldownMs: 1200, Delivery: SimSkillDelivery.InstantPoint, Damage: 24, SkillCategory: "DirectDamage"),
            ["RMB"] = new("Unearth", ManaCost: 8, CooldownMs: 500, Delivery: SimSkillDelivery.InstantPoint, Damage: 32, SkillCategory: "TemporarySummon"),
            ["T"] = new("Wand Basic", ManaCost: 0, CooldownMs: 0, Delivery: SimSkillDelivery.InstantPoint, Damage: 14, SkillCategory: "DirectDamage"),
        };
        var e1Rot = new List<CombatSkillRule>
        {
            new() { Name = "Contagion", Key = "Q", Role = "combo", CooldownMs = 1200, MinManaPct = 6, MaxRange = 44, Priority = 80, SkillCategory = "DirectDamage" },
            new() { Name = "Unearth", Key = "RMB", Role = "clear", CooldownMs = 500, MinManaPct = 6, MaxRange = 44, Priority = 70, SkillCategory = "TemporarySummon" },
            new() { Name = "Wand Basic", Key = "T", Role = "basic", CooldownMs = 0, MinManaPct = 0, MaxRange = 44, Priority = 15, SkillCategory = "DirectDamage" },
        };
        var m1 = RunWitchStrictBattle(new StrictScenarioConfig(
            "W4_NoMinions_Unearth", "G1_1", 0xE101u, 51001, 140, 140, arena, 40f, 70f, 140, 100, 100,
            Enemies: [new(1, "Metadata/Monsters/Zombie/ZombieBoss", 74f, 70f, HpMax: 160, IsBoss: true, Rarity: Poe2Live.Rarity.Unique)],
            Hazards: Array.Empty<StrictHazardSpec>(),
            SkillBar: e1Bar, BudgetMs: 10000, EnableMinionPhysics: true,
            MinionConfig: new MinionSimConfig("witch_fresh_01", OwnerVerified: true, PersistentMinions: Array.Empty<SimMinionSpec>(), UnearthSpawnsWithoutCorpse: true)),
            e1Rot);
        bool edge1NoMinions = m1.TargetBossKilled && !m1.PlayerDied && m1.InvalidSkillDispatches == 0 && m1.DuplicatePersistentSummonCasts == 0;

        // Edge 2: Insufficient Spirit (0 persistent minions allowed, tries persistent summon skill -> 0 duplicate/invalid dispatches, falls back to direct spell)
        var e2Bar = new Dictionary<string, SimSkillSlot>(StringComparer.OrdinalIgnoreCase)
        {
            ["W"] = new("Skeletal Sniper", ManaCost: 0, CooldownMs: 1000, Delivery: SimSkillDelivery.InstantPoint, Damage: 0, SkillCategory: "PersistentSummon"),
            ["RMB"] = new("Essence Drain", ManaCost: 8, CooldownMs: 300, Delivery: SimSkillDelivery.LinearProjectile, ProjectileSpeed: 68f, Damage: 36, SkillCategory: "DirectDamage"),
            ["T"] = new("Wand Basic", ManaCost: 0, CooldownMs: 0, Delivery: SimSkillDelivery.InstantPoint, Damage: 16, SkillCategory: "DirectDamage"),
        };
        var e2Rot = new List<CombatSkillRule>
        {
            new() { Name = "Skeletal Sniper", Key = "W", Role = "buff", CooldownMs = 1000, MinManaPct = 0, MaxRange = 44, Priority = 92, SkillCategory = "PersistentSummon", DoNotRecastWhilePersistentActive = true },
            new() { Name = "Essence Drain", Key = "RMB", Role = "clear", CooldownMs = 300, MinManaPct = 6, MaxRange = 44, Priority = 70, SkillCategory = "DirectDamage" },
            new() { Name = "Wand Basic", Key = "T", Role = "basic", CooldownMs = 0, MinManaPct = 0, MaxRange = 44, Priority = 15, SkillCategory = "DirectDamage" },
        };
        var m2 = RunWitchStrictBattle(new StrictScenarioConfig(
            "W4_InsufficientSpirit", "G1_2", 0xE102u, 51002, 140, 140, arena, 40f, 70f, 160, 120, 120,
            Enemies: [new(2, "Metadata/Monsters/Boss/HagWitch_Beira", 74f, 70f, HpMax: 150, IsBoss: true, Rarity: Poe2Live.Rarity.Unique)],
            Hazards: Array.Empty<StrictHazardSpec>(),
            UseProjectileFlight: true, SkillBar: e2Bar, BudgetMs: 10000, EnableMinionPhysics: true,
            MinionConfig: new MinionSimConfig("witch_fresh_01", OwnerVerified: true, PersistentMinions:
                [new("skeletal_sniper", "Skeletal Sniper", "魔侍神射手", MinionOriginKind.PersistentSpirit, Count: 0, SpiritPerUnit: 30, Enabled: false, Unlocked: true)])),
            e2Rot);
        bool edge2InsufficientSpirit = m2.TargetBossKilled && m2.MinionDamageDealt == 0 && m2.InvalidSkillDispatches == 0 && m2.DuplicatePersistentSummonCasts == 0;

        // Edge 3: Unlocked-but-disabled minion deals 0 damage and reports ActivePersistentCount == 0
        var sim3 = new StrictCombatSimulator(new StrictScenarioConfig(
            "W4_UnlockedDisabled", "G1_2", 0xE103u, 51003, 140, 140, arena, 40f, 70f, 180, 120, 120,
            Enemies: [new(3, "Metadata/Monsters/Wolf/Wolf", 55f, 70f, HpMax: 200, IsBoss: true, Rarity: Poe2Live.Rarity.Unique)],
            Hazards: Array.Empty<StrictHazardSpec>(),
            BudgetMs: 4000, EnableMinionPhysics: true,
            MinionConfig: new MinionSimConfig("witch_fresh_01", OwnerVerified: true, PersistentMinions:
                [new("skeletal_warrior", "Skeletal Warrior", "骷髅战士", MinionOriginKind.ItemGranted, Count: 2, DamagePerHit: 25, AttackIntervalMs: 500, Enabled: false, Unlocked: true, SourceItemId: "sceptre_1")])));
        var snap3Init = sim3.GetSnapshot();
        sim3.AdvanceTime(2500);
        var m3 = sim3.BuildMetrics();
        bool edge3UnlockedDisabled = snap3Init.Minions is { ActivePersistentCount: 0 } && m3.MinionDamageDealt == 0 && m3.MinionAttackCount == 0;

        // Edge 4: Unverified friendly NPCs NOT misidentified as owned minions & never deal minion damage & Offering refused
        var e4Bar = new Dictionary<string, SimSkillSlot>(StringComparer.OrdinalIgnoreCase)
        {
            ["R"] = new("Pain Offering", ManaCost: 10, CooldownMs: 3000, Delivery: SimSkillDelivery.InstantPoint, Damage: 0, SkillCategory: "Offering"),
            ["RMB"] = new("Essence Drain", ManaCost: 8, CooldownMs: 300, Delivery: SimSkillDelivery.InstantPoint, Damage: 36, SkillCategory: "DirectDamage"),
            ["T"] = new("Wand Basic", ManaCost: 0, CooldownMs: 0, Delivery: SimSkillDelivery.InstantPoint, Damage: 16, SkillCategory: "DirectDamage"),
        };
        var e4Rot = new List<CombatSkillRule>
        {
            new() { Name = "Pain Offering", Key = "R", Role = "buff", CooldownMs = 3000, MinManaPct = 10, MaxRange = 44, Priority = 92, SkillCategory = "Offering", RequiresMinionSacrifice = true, MinAliveMinions = 1 },
            new() { Name = "Essence Drain", Key = "RMB", Role = "clear", CooldownMs = 300, MinManaPct = 6, MaxRange = 44, Priority = 70, SkillCategory = "DirectDamage" },
            new() { Name = "Wand Basic", Key = "T", Role = "basic", CooldownMs = 0, MinManaPct = 0, MaxRange = 44, Priority = 15, SkillCategory = "DirectDamage" },
        };
        var cfg4 = new StrictScenarioConfig(
            "W4_UnverifiedFriendlies", "G1_2", 0xE104u, 51004, 140, 140, arena, 40f, 70f, 180, 120, 120,
            Enemies: [new(4, "Metadata/Monsters/Boss/HagWitch_Beira", 72f, 70f, HpMax: 140, IsBoss: true, Rarity: Poe2Live.Rarity.Unique)],
            Hazards: Array.Empty<StrictHazardSpec>(),
            SkillBar: e4Bar, BudgetMs: 8000, EnableMinionPhysics: true,
            MinionConfig: new MinionSimConfig("witch_fresh_01", OwnerVerified: false, PersistentMinions: Array.Empty<SimMinionSpec>(), UnverifiedFriendlyCount: 4));
        var sim4Probe = new StrictCombatSimulator(cfg4);
        var snap4 = sim4Probe.GetSnapshot();
        var m4 = RunWitchStrictBattle(cfg4, e4Rot);
        bool edge4UnverifiedNpc = snap4.Minions is { ActivePersistentCount: 0, UnverifiedFriendlyCount: 4, OwnerVerified: false }
            && m4.MinionDamageDealt == 0 && m4.InvalidSkillDispatches == 0 && m4.TargetBossKilled;

        // Edge 5: Unknown minion snapshot (EmitMinionSnapshot=false -> Snapshot.Minions == null) NOT treated as all-dead; 0 duplicate casts & 0 invalid dispatches!
        var e5Bar = new Dictionary<string, SimSkillSlot>(StringComparer.OrdinalIgnoreCase)
        {
            ["W"] = new("Skeletal Sniper", ManaCost: 0, CooldownMs: 1000, Delivery: SimSkillDelivery.InstantPoint, Damage: 0, SkillCategory: "PersistentSummon"),
            ["R"] = new("Pain Offering", ManaCost: 10, CooldownMs: 3000, Delivery: SimSkillDelivery.InstantPoint, Damage: 0, SkillCategory: "Offering"),
            ["RMB"] = new("Essence Drain", ManaCost: 8, CooldownMs: 300, Delivery: SimSkillDelivery.InstantPoint, Damage: 36, SkillCategory: "DirectDamage"),
            ["T"] = new("Wand Basic", ManaCost: 0, CooldownMs: 0, Delivery: SimSkillDelivery.InstantPoint, Damage: 16, SkillCategory: "DirectDamage"),
        };
        var e5Rot = new List<CombatSkillRule>
        {
            new() { Name = "Skeletal Sniper", Key = "W", Role = "buff", CooldownMs = 1000, MinManaPct = 0, MaxRange = 44, Priority = 95, SkillCategory = "PersistentSummon", DoNotRecastWhilePersistentActive = true },
            new() { Name = "Pain Offering", Key = "R", Role = "buff", CooldownMs = 3000, MinManaPct = 10, MaxRange = 44, Priority = 92, SkillCategory = "Offering", RequiresMinionSacrifice = true, MinAliveMinions = 1 },
            new() { Name = "Essence Drain", Key = "RMB", Role = "clear", CooldownMs = 300, MinManaPct = 6, MaxRange = 44, Priority = 70, SkillCategory = "DirectDamage" },
            new() { Name = "Wand Basic", Key = "T", Role = "basic", CooldownMs = 0, MinManaPct = 0, MaxRange = 44, Priority = 15, SkillCategory = "DirectDamage" },
        };
        var cfg5 = new StrictScenarioConfig(
            "W4_UnknownMinionSnapshot", "G1_2", 0xE105u, 51005, 140, 140, arena, 40f, 70f, 180, 120, 120,
            Enemies: [new(5, "Metadata/Monsters/Boss/HagWitch_Beira", 72f, 70f, HpMax: 140, IsBoss: true, Rarity: Poe2Live.Rarity.Unique)],
            Hazards: Array.Empty<StrictHazardSpec>(),
            SkillBar: e5Bar, BudgetMs: 8000, EnableMinionPhysics: true,
            MinionConfig: new MinionSimConfig("witch_fresh_01", OwnerVerified: true, EmitMinionSnapshot: false,
                PersistentMinions: [new("skeletal_sniper", "Skeletal Sniper", "魔侍神射手", MinionOriginKind.PersistentSpirit, Count: 2, DamagePerHit: 20, AttackIntervalMs: 900)]));
        var sim5Probe = new StrictCombatSimulator(cfg5);
        var snap5 = sim5Probe.GetSnapshot();
        var m5 = RunWitchStrictBattle(cfg5, e5Rot);
        bool edge5UnknownSnapshot = snap5.Minions is null && m5.DuplicatePersistentSummonCasts == 0 && m5.InvalidSkillDispatches == 0 && m5.TargetBossKilled;

        // Edge 6: Minion death + respawn (minion death != player death, real ReviveMs downtime, then resumes attacking!)
        var sim6 = new StrictCombatSimulator(new StrictScenarioConfig(
            "W4_MinionDeathRespawn", "G1_3", 0xE106u, 51006, 140, 140, arena, 40f, 70f, 240, 140, 140,
            Enemies: [new(6, "Metadata/Monsters/Boss/MudDevourer", 60f, 70f, HpMax: 900, IsBoss: true, Rarity: Poe2Live.Rarity.Unique)],
            Hazards: Array.Empty<StrictHazardSpec>(),
            BudgetMs: 9000, EnableMinionPhysics: true,
            MinionConfig: new MinionSimConfig("witch_fresh_01", OwnerVerified: true,
                PersistentMinions: [new("skeletal_warrior", "Skeletal Warrior", "骷髅战士", MinionOriginKind.ItemGranted, Count: 2, HpMax: 60, DamagePerHit: 22, AttackIntervalMs: 700, AttackRange: 30f, ReviveMs: 1600)],
                EnemyMinionCleaveDamage: 120, EnemyMinionCleaveIntervalMs: 1200)));
        sim6.AdvanceTime(5500);
        var m6 = sim6.BuildMetrics();
        bool edge6MinionDeathRespawn = m6.MinionDeaths >= 1 && m6.MinionDowntimeMs > 0 && !m6.PlayerDied && m6.MinionDamageDealt > 0;

        // Edge 7: Temporary Bone Construct (Unearth) & Raging Spirit (Flame Wall + RagingSpiritsActive) spawn + clean expiry
        var e7Bar = new Dictionary<string, SimSkillSlot>(StringComparer.OrdinalIgnoreCase)
        {
            ["Q"] = new("Unearth", ManaCost: 6, CooldownMs: 400, Delivery: SimSkillDelivery.InstantPoint, Damage: 15, SkillCategory: "TemporarySummon"),
            ["W"] = new("Flame Wall", ManaCost: 6, CooldownMs: 400, Delivery: SimSkillDelivery.GroundAoE, Damage: 10, SkillCategory: "TemporarySummon"),
        };
        var sim7 = new StrictCombatSimulator(new StrictScenarioConfig(
            "W4_TempExpiry", "G1_2", 0xE107u, 51007, 140, 140, arena, 40f, 70f, 200, 140, 140,
            Enemies: [new(7, "Metadata/Monsters/Zombie/Zombie", 65f, 70f, HpMax: 1500, IsBoss: true, Rarity: Poe2Live.Rarity.Unique)],
            Hazards: Array.Empty<StrictHazardSpec>(),
            SkillBar: e7Bar, BudgetMs: 12000, EnableMinionPhysics: true,
            MinionConfig: new MinionSimConfig("witch_fresh_01", OwnerVerified: true, PersistentMinions: Array.Empty<SimMinionSpec>(),
                InitialCorpsesNearby: 2, RagingSpiritsActive: true, BoneConstructDurationMs: 1500, RagingSpiritDurationMs: 1500)));
        var snap7 = sim7.GetSnapshot();
        var proj7 = POE2Radar.Core.Geometry.CameraProjection.GridToScreen(
            65.0, 70.0, 0.0, snap7.CameraMatrix, snap7.WindowX, snap7.WindowY, snap7.WindowWidth, snap7.WindowHeight);
        var aimPt = proj7.OnScreen
            ? (X: proj7.ScreenX, Y: proj7.ScreenY)
            : (X: snap7.WindowX + snap7.WindowWidth / 2 + 120, Y: snap7.WindowY + snap7.WindowHeight / 2);
        sim7.Input.MouseMove(aimPt.X, aimPt.Y);
        sim7.Input.Tap(0x51, 50, CancellationToken.None); // Q = Unearth
        sim7.AdvanceTime(200);
        int tempAfterUnearth = sim7.GetSnapshot().Minions?.ActiveTemporaryCount ?? 0;
        sim7.Input.Tap(0x57, 50, CancellationToken.None); // W = Flame Wall -> Raging Spirit
        sim7.AdvanceTime(200);
        int tempAfterFlameWall = sim7.GetSnapshot().Minions?.ActiveTemporaryCount ?? 0;
        sim7.AdvanceTime(2200); // expire both (1500ms duration)
        int tempAfterExpiry = sim7.GetSnapshot().Minions?.ActiveTemporaryCount ?? -1;
        bool edge7TempExpiry = tempAfterUnearth >= 1 && tempAfterFlameWall > tempAfterUnearth && tempAfterExpiry == 0;

        // Edge 8: Boss temporarily missing (NOT falsely killed!) -> returns -> real confirmed kill!
        var m8 = RunWitchStrictBattle(new StrictScenarioConfig(
            "W4_BossTempMissing", "G1_3", 0xE108u, 51008, 140, 140, arena, 40f, 70f, 220, 140, 140,
            Enemies: [new(8, "Metadata/Monsters/Boss/MudDevourer", 70f, 70f, HpMax: 240, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, TempMissingStartMs: 900, TempMissingEndMs: 2100)],
            Hazards: Array.Empty<StrictHazardSpec>(),
            SkillBar: e2Bar, BudgetMs: 12000, EnableMinionPhysics: true,
            MinionConfig: new MinionSimConfig("witch_fresh_01", OwnerVerified: true,
                PersistentMinions: [new("skeletal_warrior", "Skeletal Warrior", "骷髅战士", MinionOriginKind.ItemGranted, Count: 2, DamagePerHit: 22, AttackIntervalMs: 800, AttackRange: 34f)])),
            e2Rot);
        bool edge8BossTempMissing = m8.TargetTemporarilyMissingEvents >= 1 && m8.TargetBossKilled && m8.TotalVirtualMs >= 2100 && !m8.PlayerDied;

        // Edge 9: Weapon swap losing item-granted skill removes Rattling Sceptre warriors immediately!
        var sim9 = new StrictCombatSimulator(new StrictScenarioConfig(
            "W4_WeaponSwapLoseItemSkill", "G1_2", 0xE109u, 51009, 140, 140, arena, 40f, 70f, 200, 120, 120,
            Enemies: [new(9, "Metadata/Monsters/Wolf/Wolf", 65f, 70f, HpMax: 500, IsBoss: true, Rarity: Poe2Live.Rarity.Unique)],
            Hazards: Array.Empty<StrictHazardSpec>(),
            BudgetMs: 6000, EnableMinionPhysics: true,
            MinionConfig: new MinionSimConfig("witch_fresh_01", OwnerVerified: true,
                PersistentMinions: [new("skeletal_warrior", "Skeletal Warrior", "骷髅战士", MinionOriginKind.ItemGranted, Count: 2, DamagePerHit: 20, AttackIntervalMs: 800, SourceItemId: "rattling_sceptre_01")])));
        int beforeSwapAlive = sim9.GetSnapshot().Minions?.ActivePersistentCount ?? -1;
        sim9.SimulateWeaponSwapRemoveItem("rattling_sceptre_01");
        int afterSwapAlive = sim9.GetSnapshot().Minions?.ActivePersistentCount ?? -1;
        bool edge9WeaponSwap = beforeSwapAlive == 2 && afterSwapAlive == 0;

        // Edge 10: Zone transition rebuilds persistent minions cleanly & clears temp minions in MultiZoneStrictSimulator
        var mz10 = new MultiZoneStrictSimulator(new MultiZoneScenarioConfig(
            Name: "W4_ZoneRebuild", Seed: 51010, StartAreaCode: "G1_2", PlayerHpMax: 220, PlayerManaMax: 140,
            Zones:
            [
                new MultiZoneSpec("G1_2", 4, 0xE201u, 140, 140, arena, 30f, 70f,
                    Entities:
                    [
                        new(101, Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Wolf/Wolf", 52f, 70f, HpMax: 80, Rarity: Poe2Live.Rarity.Normal, IsTargetable: true),
                        new(102, Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition_MudBurrow", 74f, 70f, TargetZoneCode: "G1_3", IsTargetable: true),
                    ],
                    Hazards: Array.Empty<MultiZoneHazardSpec>(), Landmarks: Array.Empty<MultiZoneLandmarkSpec>()),
                new MultiZoneSpec("G1_3", 6, 0xE202u, 140, 140, arena, 30f, 70f,
                    Entities: [new(201, Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Boss/MudDevourer", 58f, 70f, HpMax: 120, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, IsTargetable: true)],
                    Hazards: Array.Empty<MultiZoneHazardSpec>(), Landmarks: Array.Empty<MultiZoneLandmarkSpec>()),
            ],
            SkillBar: e1Bar, EnableMinionPhysics: true,
            MinionConfig: new MinionSimConfig("witch_fresh_01", OwnerVerified: true,
                PersistentMinions: [new("skeletal_warrior", "Skeletal Warrior", "骷髅战士", MinionOriginKind.ItemGranted, Count: 2, DamagePerHit: 24, AttackIntervalMs: 700, AttackRange: 32f)])));
        var dir10 = CreateTempDir("w4_zone10");
        bool edge10ZoneRebuild;
        try
        {
            var hub10 = CombatConfigHub.CreateIsolated(Path.Combine(dir10, "hub"));
            hub10.SwitchCharacter(CreateFreshSyntheticWitch("witch_fresh_01"), combatProfileId: "witch_minion_safe", buildProfileId: "witch_minion_leveling");
            var st10 = new ScriptStorage(Path.Combine(dir10, "s"));
            st10.Save("z10.js", """
                combat.clearNearby({ radius: 44 });
                nav.interact({ id: 102 }, { arriveDist: 18, expectZoneChange: true, timeoutMs: 12000 });
                var bosses = world.findBosses(120);
                if (bosses && bosses.length > 0) combat.fightBoss(bosses[0], { timeoutMs: 10000 });
                """);
            using (var eng10 = new ScriptEngine(mz10, st10, combatHub: hub10))
            {
                eng10.RunFile("z10.js", dryRun: false);
                WaitEngine(eng10, 10000);
            }
            var m10 = mz10.BuildMetrics();
            var snap10Final = mz10.GetSnapshot();
            edge10ZoneRebuild = m10.FinalAreaCode == "G1_3"
                && m10.MinionDamageDealt > 0
                && snap10Final.Minions is { OwnerCharacterId: "witch_fresh_01", OwnerVerified: true, ActivePersistentCount: 2 }
                && m10.InvalidSkillDispatches == 0;
        }
        finally { SafeDelete(dir10); }

        // Edge 11: Pain Offering with 0 legal sacrifice targets + empty/mismatched skill bar + already-active PersistentSummon -> 0 invalid dispatches, 0 duplicate casts!
        var e11Bar = new Dictionary<string, SimSkillSlot>(StringComparer.OrdinalIgnoreCase)
        {
            ["W"] = new("Skeletal Sniper", ManaCost: 0, CooldownMs: 1000, Delivery: SimSkillDelivery.InstantPoint, Damage: 0, SkillCategory: "PersistentSummon"),
            ["R"] = new("Pain Offering", ManaCost: 10, CooldownMs: 3000, Delivery: SimSkillDelivery.InstantPoint, Damage: 0, SkillCategory: "Offering"),
            ["E"] = new("", ManaCost: 0, CooldownMs: 0, Delivery: SimSkillDelivery.InstantPoint, Damage: 0, IsEmpty: true, EmptyOrBlockedReason: "unowned_empty_slot", SkillCategory: "Curse"),
            ["RMB"] = new("Essence Drain", ManaCost: 8, CooldownMs: 300, Delivery: SimSkillDelivery.InstantPoint, Damage: 36, SkillCategory: "DirectDamage"),
            ["T"] = new("Wand Basic", ManaCost: 0, CooldownMs: 0, Delivery: SimSkillDelivery.InstantPoint, Damage: 16, SkillCategory: "DirectDamage"),
        };
        var e11Rot = new List<CombatSkillRule>
        {
            new() { Name = "Skeletal Sniper", Key = "W", Role = "buff", CooldownMs = 1000, MinManaPct = 0, MaxRange = 44, Priority = 96, SkillCategory = "PersistentSummon", DoNotRecastWhilePersistentActive = true },
            new() { Name = "Pain Offering", Key = "R", Role = "buff", CooldownMs = 3000, MinManaPct = 10, MaxRange = 44, Priority = 94, SkillCategory = "Offering", RequiresMinionSacrifice = true, MinAliveMinions = 1 },
            new() { Name = "Elemental Weakness", Key = "E", Role = "combo", CooldownMs = 2000, MinManaPct = 10, MaxRange = 44, Priority = 90, SkillCategory = "Curse" },
            new() { Name = "Essence Drain", Key = "RMB", Role = "clear", CooldownMs = 300, MinManaPct = 6, MaxRange = 44, Priority = 70, SkillCategory = "DirectDamage" },
            new() { Name = "Wand Basic", Key = "T", Role = "basic", CooldownMs = 0, MinManaPct = 0, MaxRange = 44, Priority = 15, SkillCategory = "DirectDamage" },
        };
        // Case 11a: 0 minions -> Offering refused, empty E slot refused -> 0 invalid dispatches!
        var m11a = RunWitchStrictBattle(new StrictScenarioConfig(
            "W4_Offering0Minions_EmptyBar", "G1_2", 0xE111u, 51011, 140, 140, arena, 40f, 70f, 180, 120, 120,
            Enemies: [new(11, "Metadata/Monsters/Boss/HagWitch_Beira", 72f, 70f, HpMax: 150, IsBoss: true, Rarity: Poe2Live.Rarity.Unique)],
            Hazards: Array.Empty<StrictHazardSpec>(),
            SkillBar: e11Bar, BudgetMs: 8000, EnableMinionPhysics: true,
            MinionConfig: new MinionSimConfig("witch_fresh_01", OwnerVerified: true, PersistentMinions: Array.Empty<SimMinionSpec>())),
            e11Rot);
        // Case 11b: Persistent minions already alive at cap -> 0 duplicate persistent summon casts!
        var m11b = RunWitchStrictBattle(new StrictScenarioConfig(
            "W4_PersistentAtCap_NoDup", "G1_2", 0xE112u, 51012, 140, 140, arena, 40f, 70f, 180, 120, 120,
            Enemies: [new(12, "Metadata/Monsters/Boss/HagWitch_Beira", 72f, 70f, HpMax: 180, IsBoss: true, Rarity: Poe2Live.Rarity.Unique)],
            Hazards: Array.Empty<StrictHazardSpec>(),
            SkillBar: e11Bar, BudgetMs: 8000, EnableMinionPhysics: true,
            MinionConfig: new MinionSimConfig("witch_fresh_01", OwnerVerified: true,
                PersistentMinions: [new("skeletal_sniper", "Skeletal Sniper", "魔侍神射手", MinionOriginKind.PersistentSpirit, Count: 2, DamagePerHit: 22, AttackIntervalMs: 800, AttackRange: 36f)])),
            e11Rot);

        bool edge11OfferingAndEmptyBar = m11a.TargetBossKilled && m11a.InvalidSkillDispatches == 0 && m11a.DuplicatePersistentSummonCasts == 0
            && m11b.TargetBossKilled && m11b.InvalidSkillDispatches == 0 && m11b.DuplicatePersistentSummonCasts == 0 && m11b.MinionDamageDealt > 0;

        var ok = edge1NoMinions && edge2InsufficientSpirit && edge3UnlockedDisabled && edge4UnverifiedNpc
            && edge5UnknownSnapshot && edge6MinionDeathRespawn && edge7TempExpiry && edge8BossTempMissing
            && edge9WeaponSwap && edge10ZoneRebuild && edge11OfferingAndEmptyBar;

        return new("W4-ELEVEN-MINION-EDGE-CASES", "W4-MinionEdgeCases", ok,
            $"1_NoMinion={edge1NoMinions} 2_LowSpirit={edge2InsufficientSpirit} 3_Disabled={edge3UnlockedDisabled} 4_UnverifiedNpc={edge4UnverifiedNpc} 5_UnknownSnap={edge5UnknownSnapshot} 6_DeathRespawn={edge6MinionDeathRespawn} 7_TempExpire={edge7TempExpiry} 8_BossMissing={edge8BossTempMissing} 9_SwapLose={edge9WeaponSwap} 10_ZoneRebuild={edge10ZoneRebuild} 11_OfferingEmptyBar={edge11OfferingAndEmptyBar}",
            new Dictionary<string, object?>
            {
                ["edge1_noMinions_unearth"] = edge1NoMinions,
                ["edge2_insufficientSpirit"] = edge2InsufficientSpirit,
                ["edge3_unlockedDisabled"] = edge3UnlockedDisabled,
                ["edge4_unverifiedFriendlyNpc"] = edge4UnverifiedNpc,
                ["edge5_unknownMinionSnapshot"] = edge5UnknownSnapshot,
                ["edge6_minionDeathRespawn"] = new { ok = edge6MinionDeathRespawn, m6.MinionDeaths, m6.MinionDowntimeMs, m6.PlayerDied, m6.MinionDamageDealt },
                ["edge7_tempConstructAndRagingSpiritExpiry"] = new { ok = edge7TempExpiry, tempAfterUnearth, tempAfterFlameWall, tempAfterExpiry },
                ["edge8_bossTempMissing"] = new { ok = edge8BossTempMissing, m8.TargetTemporarilyMissingEvents, m8.TargetBossKilled, m8.TotalVirtualMs },
                ["edge9_weaponSwapLoseItemSkill"] = new { ok = edge9WeaponSwap, beforeSwapAlive, afterSwapAlive },
                ["edge10_zoneTransitionRebuild"] = edge10ZoneRebuild,
                ["edge11_painOffering0TargetsAndEmptyBar"] = new { ok = edge11OfferingAndEmptyBar, invA = m11a.InvalidSkillDispatches, dupA = m11a.DuplicatePersistentSummonCasts, invB = m11b.InvalidSkillDispatches, dupB = m11b.DuplicatePersistentSummonCasts },
            });
    }

    // ════════════════════════════════════════════════════════════════════════
    // W5: Lethal Combat Controls & 3 Act 1 Bosses Before/After
    // ════════════════════════════════════════════════════════════════════════

    private static WitchRetestCheckResult CheckW5_LethalControlsAndThreeAct1BossesBeforeAfter(
        List<BossBeforeAfterComparison> outComparisons)
    {
        var reg = new BuildProfileRegistry();
        var witch = reg.GetProfile("witch_minion_leveling")!;
        var arena = Act1CombatBenchmark.CreateOpenArena(160, 160);

        // Control 1: Static unassisted Witch MUST DIE (zero HP floor, zero immunity!)
        var staticCfg = new StrictScenarioConfig(
            "W5_StaticUnassistedWitchDies", "G1_2", 0xF501u, 52001, 160, 160, arena, 50f, 80f, 180, 100, 100,
            Enemies: [new(1, "Metadata/Monsters/Boss/HagWitch_Beira", 62f, 80f, HpMax: 400, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, MoveSpeed: 6f, MeleeDamage: 65f, MeleeIntervalMs: 700)],
            Hazards: [new(901, "Metadata/Effects/Spells/ground_effects/IceExplosion", 50f, 80f, 10f, VisibleAtMs: 500, DetonateAtMs: 1300, FadeAtMs: 1800, Damage: 220)],
            BudgetMs: 6000, EnableMinionPhysics: true,
            MinionConfig: new MinionSimConfig("witch_fresh_01", OwnerVerified: true, PersistentMinions: Array.Empty<SimMinionSpec>(), EnemyDamageToPlayerPerSec: 45f, LethalPlayerPressure: true));
        var simStatic = new StrictCombatSimulator(staticCfg);
        simStatic.AdvanceTime(3000);
        var mStatic = simStatic.BuildMetrics();
        bool staticWitchDied = mStatic.PlayerDied && (simStatic.GetSnapshot().Vitals?.HpCur ?? -1) == 0;

        // Control 2: Unsolvable impossible fight fails honestly with root cause
        var impBar = CreateWitchSniperSpearSkillBar();
        var impRot = CreateWitchSniperSpearRotation();
        var mImpossible = RunWitchStrictBattle(new StrictScenarioConfig(
            "W5_UnsolvableImpossibleBoss", "G1_15", 0xF502u, 52002, 160, 160, arena, 46f, 80f, 200, 140, 140,
            Enemies: [new(2, "Metadata/Monsters/Boss/CountGeonor", 80f, 80f, HpMax: 25000, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, StrafeSpeed: 6f)],
            Hazards: Array.Empty<StrictHazardSpec>(),
            UseProjectileFlight: true, SkillBar: impBar, BudgetMs: 4000, EnableComboPhysics: true, EnableMinionPhysics: true,
            MinionConfig: new MinionSimConfig("witch_fresh_01", OwnerVerified: true,
                PersistentMinions: [new("skeletal_warrior", "Skeletal Warrior", "骷髅战士", MinionOriginKind.ItemGranted, Count: 2, DamagePerHit: 18, AttackIntervalMs: 900, AttackRange: 38f)])),
            impRot);
        var impDiag = CombatPowerAndBossEvaluator.DiagnosePostFight("狼王杰诺尔", "Cold",
            new CombatTelemetrySummary(mImpossible.AttackAttempts, mImpossible.HitsDamaged, mImpossible.Misses, 0, 0, 0, 0, 0, 0, 100f, 30f, mImpossible.PlayerDied, mImpossible.TargetBossKilled, mImpossible.TotalVirtualMs / 1000.0),
            CreateFreshSyntheticWitch("witch_fresh_01"), StatCalculator.Compute(witch, CreateFreshSyntheticWitch("witch_fresh_01")));
        bool impossibleFailedHonestly = !mImpossible.TargetBossKilled && impDiag.DiagnosisZh.Count > 0;

        // Quantified Before vs After on ALL 3 Act 1 Bosses (same seed, same map, same starting budget!)
        var beiraCmp = RunBossBeforeAfter_Beira(witch, arena);
        var devourerCmp = RunBossBeforeAfter_Devourer(witch, arena);
        var geonorCmp = RunBossBeforeAfter_Geonor(witch, arena);
        outComparisons.Add(beiraCmp);
        outComparisons.Add(devourerCmp);
        outComparisons.Add(geonorCmp);

        bool all3BossesOk = beiraCmp.Improved && devourerCmp.Improved && geonorCmp.Improved
            && beiraCmp.After.TargetBossKilled && !beiraCmp.After.PlayerDied && beiraCmp.After.MinionDamageDealt > 0 && beiraCmp.After.InvalidSkillDispatches == 0
            && devourerCmp.After.TargetBossKilled && !devourerCmp.After.PlayerDied && devourerCmp.After.MinionDamageDealt > 0 && devourerCmp.After.InvalidSkillDispatches == 0
            && geonorCmp.After.TargetBossKilled && !geonorCmp.After.PlayerDied && geonorCmp.After.MinionDamageDealt > 0 && geonorCmp.After.InvalidSkillDispatches == 0;

        var ok = staticWitchDied && impossibleFailedHonestly && all3BossesOk;
        return new("W5-LETHAL-CONTROLS-AND-3-BOSSES", "W5-LethalCombat", ok,
            $"StaticDied={staticWitchDied} ImpossibleHonest={impossibleFailedHonestly} Beira({beiraCmp.Before.KillTimeMs}ms->{beiraCmp.After.KillTimeMs}ms,mDmg={beiraCmp.After.MinionDamageDealt}) Devourer({devourerCmp.Before.KillTimeMs}ms->{devourerCmp.After.KillTimeMs}ms,mDmg={devourerCmp.After.MinionDamageDealt}) Geonor({geonorCmp.Before.KillTimeMs}ms->{geonorCmp.After.KillTimeMs}ms,mDmg={geonorCmp.After.MinionDamageDealt})",
            new Dictionary<string, object?>
            {
                ["staticUnassistedWitchDied"] = staticWitchDied,
                ["impossibleBossFailedHonestly"] = impossibleFailedHonestly,
                ["impossibleRootCause"] = impDiag.PrimaryCause.ToString(),
                ["beira"] = beiraCmp,
                ["devourer"] = devourerCmp,
                ["geonor"] = geonorCmp,
            });
    }

    private static BossBeforeAfterComparison RunBossBeforeAfter_Beira(BuildProfile witch, byte[] arena)
    {
        const int seed = 53101;
        // Before: Lv 3 Witch, Wand only (0 permanent minions, Unearth only)
        var chBefore = CreateFreshSyntheticWitch("witch_fresh_01");
        chBefore.Level = 3;
        chBefore.AreaCode = "G1_2";
        var sBefore = StatCalculator.Compute(witch, chBefore);
        var rBefore = CombatPowerAndBossEvaluator.EvaluateBossReadiness(witch, chBefore, "a1_beira", "腐烂贝拉", "Cold", 190, 35, 35);

        var barBefore = new Dictionary<string, SimSkillSlot>(StringComparer.OrdinalIgnoreCase)
        {
            ["RMB"] = new("Unearth", ManaCost: 9, CooldownMs: 700, Delivery: SimSkillDelivery.InstantPoint, Damage: 22, SkillCategory: "TemporarySummon"),
            ["T"] = new("Wand Basic", ManaCost: 0, CooldownMs: 0, Delivery: SimSkillDelivery.InstantPoint, Damage: 12, SkillCategory: "DirectDamage"),
        };
        var rotBefore = new List<CombatSkillRule>
        {
            new() { Name = "Unearth", Key = "RMB", Role = "clear", CooldownMs = 700, MinManaPct = 8, MaxRange = 44, Priority = 70, SkillCategory = "TemporarySummon" },
            new() { Name = "Wand Basic", Key = "T", Role = "basic", CooldownMs = 0, MinManaPct = 0, MaxRange = 44, Priority = 15, SkillCategory = "DirectDamage" },
        };
        var mBefore = RunWitchStrictBattle(new StrictScenarioConfig(
            "Beira_Before", "G1_2", 0xB101u, seed, 160, 160, arena, 46f, 80f, 180, 120, 120,
            Enemies: [new(101, "Metadata/Monsters/Boss/HagWitch_Beira", 80f, 80f, HpMax: 420, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, StrafeSpeed: 6f)],
            Hazards: [new(801, "Metadata/Effects/Spells/ground_effects/IceExplosion", 46f, 80f, 9f, VisibleAtMs: 1200, DetonateAtMs: 2100, FadeAtMs: 2600, Damage: 220, TrackPlayerOnSpawn: true)],
            UseProjectileFlight: true, SkillBar: barBefore, BudgetMs: 16000, EnableComboPhysics: true, EnableMinionPhysics: true,
            MinionConfig: new MinionSimConfig("witch_fresh_01", OwnerVerified: true, PersistentMinions: Array.Empty<SimMinionSpec>(), UnearthSpawnsWithoutCorpse: false)),
            rotBefore);

        // After: Lv 5 Witch, Rattling Sceptre (2 free Skeletal Warriors) + Contagion + Essence Drain combo + passives + Cold Res
        var chAfter = BuildWitchAtProgression(witch, 5, 1, "G1_2", spiritTotal: 100, dex: 10, intl: 22, ascended: false, hasBindSpectre: false);
        chAfter.AllocatedPassiveIds = ["witch_start", "witch_minion_small_1", "deadly_swarm"];
        chAfter.EquippedItems[EquipmentSlot.Boots] = new EquipmentItem
        {
            Id = "beira_cold_boots", Name = "Cold Res Boots", Slot = EquipmentSlot.Boots, ItemType = "Boots",
            Stats = new StatBlock { MovementSpeedPct = 10, ColdRes = 35, Life = 35 },
        };
        var sAfter = StatCalculator.Compute(witch, chAfter);
        var rAfter = CombatPowerAndBossEvaluator.EvaluateBossReadiness(witch, chAfter, "a1_beira", "腐烂贝拉", "Cold", 190, 35, 35);

        var barAfter = CreateWitchEdContagionSkillBar();
        var rotAfter = CreateWitchEdContagionRotation();
        var mAfter = RunWitchStrictBattle(new StrictScenarioConfig(
            "Beira_After", "G1_2", 0xB101u, seed, 160, 160, arena, 46f, 80f, 220, 140, 140,
            Enemies: [new(101, "Metadata/Monsters/Boss/HagWitch_Beira", 80f, 80f, HpMax: 420, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, StrafeSpeed: 6f)],
            Hazards: [new(801, "Metadata/Effects/Spells/ground_effects/IceExplosion", 46f, 80f, 9f, VisibleAtMs: 1200, DetonateAtMs: 2100, FadeAtMs: 2600, Damage: 220, TrackPlayerOnSpawn: true)],
            UseProjectileFlight: true, SkillBar: barAfter, BudgetMs: 16000, EnableComboPhysics: true, EnableMinionPhysics: true,
            MinionConfig: new MinionSimConfig("witch_fresh_01", OwnerVerified: true,
                PersistentMinions: [new("skeletal_warrior", "Skeletal Warrior", "骷髅战士", MinionOriginKind.ItemGranted, Count: 2, HpMax: 120, DamagePerHit: 24, AttackIntervalMs: 850, AttackRange: 40f, SourceItemId: "rattling_sceptre")],
                EnemyMinionCleaveDamage: 35, EnemyMinionCleaveIntervalMs: 2200)),
            rotAfter);

        return BuildComparison("a1_beira", "腐烂贝拉", "G1_2", seed,
            ToBossSnap("Before (Lv3 Beach Wand)", 3, "witch_act1_beach", sBefore, rBefore.Verdict.ToString(), mBefore),
            ToBossSnap("After (Lv5 Rattling Sceptre + ED/Contagion)", 5, "witch_act1_ed_contagion", sAfter, rAfter.Verdict.ToString(), mAfter));
    }

    private static BossBeforeAfterComparison RunBossBeforeAfter_Devourer(BuildProfile witch, byte[] arena)
    {
        const int seed = 53102;
        var chBefore = BuildWitchAtProgression(witch, 6, 1, "G1_3", spiritTotal: 100, dex: 10, intl: 22, ascended: false, hasBindSpectre: false);
        var sBefore = StatCalculator.Compute(witch, chBefore);
        var rBefore = CombatPowerAndBossEvaluator.EvaluateBossReadiness(witch, chBefore, "a1_devourer", "吞噬兽", "Physical", 220, 20, 42);

        var mBefore = RunWitchStrictBattle(new StrictScenarioConfig(
            "Devourer_Before", "G1_3", 0xB201u, seed, 160, 160, arena, 46f, 80f, 210, 130, 130,
            Enemies: [new(201, "Metadata/Monsters/Boss/MudDevourer", 80f, 80f, HpMax: 520, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, MoveSpeed: 4f, MeleeDamage: 40f, TempMissingStartMs: 1400, TempMissingEndMs: 2200)],
            Hazards: [new(802, "Metadata/Effects/Spells/ground_effects/SlamTelegraph", 46f, 80f, 9f, VisibleAtMs: 900, DetonateAtMs: 1700, FadeAtMs: 2200, Damage: 240, TrackPlayerOnSpawn: true)],
            UseProjectileFlight: true, SkillBar: CreateWitchEdContagionSkillBar(), BudgetMs: 18000, EnableComboPhysics: true, EnableMinionPhysics: true,
            MinionConfig: new MinionSimConfig("witch_fresh_01", OwnerVerified: true,
                PersistentMinions: [new("skeletal_warrior", "Skeletal Warrior", "骷髅战士", MinionOriginKind.ItemGranted, Count: 2, HpMax: 100, DamagePerHit: 18, AttackIntervalMs: 1000, AttackRange: 40f)],
                EnemyMinionCleaveDamage: 55, EnemyMinionCleaveIntervalMs: 1800)),
            CreateWitchEdContagionRotation());

        var chAfter = BuildWitchAtProgression(witch, 8, 1, "G1_3", spiritTotal: 100, dex: 18, intl: 26, ascended: false, hasBindSpectre: false);
        chAfter.AllocatedPassiveIds = ["witch_start", "witch_minion_small_1", "deadly_swarm", "witch_attr_1", "emboldening_lead"];
        var sAfter = StatCalculator.Compute(witch, chAfter);
        var rAfter = CombatPowerAndBossEvaluator.EvaluateBossReadiness(witch, chAfter, "a1_devourer", "吞噬兽", "Physical", 220, 20, 42);

        var mAfter = RunWitchStrictBattle(new StrictScenarioConfig(
            "Devourer_After", "G1_3", 0xB201u, seed, 160, 160, arena, 46f, 80f, 250, 150, 150,
            Enemies: [new(201, "Metadata/Monsters/Boss/MudDevourer", 80f, 80f, HpMax: 520, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, MoveSpeed: 4f, MeleeDamage: 40f, TempMissingStartMs: 1400, TempMissingEndMs: 2200)],
            Hazards: [new(802, "Metadata/Effects/Spells/ground_effects/SlamTelegraph", 46f, 80f, 9f, VisibleAtMs: 900, DetonateAtMs: 1700, FadeAtMs: 2200, Damage: 240, TrackPlayerOnSpawn: true)],
            UseProjectileFlight: true, SkillBar: CreateWitchSniperSpearSkillBar(), BudgetMs: 18000, EnableComboPhysics: true, EnableMinionPhysics: true,
            MinionConfig: new MinionSimConfig("witch_fresh_01", OwnerVerified: true,
                PersistentMinions:
                [
                    new("skeletal_warrior", "Skeletal Warrior", "骷髅战士", MinionOriginKind.ItemGranted, Count: 2, HpMax: 140, DamagePerHit: 24, AttackIntervalMs: 900, AttackRange: 40f),
                    new("skeletal_sniper", "Skeletal Sniper", "魔侍神射手", MinionOriginKind.PersistentSpirit, Count: 2, HpMax: 110, DamagePerHit: 32, AttackIntervalMs: 800, AttackRange: 46f, SpiritPerUnit: 30),
                ],
                EnemyMinionCleaveDamage: 55, EnemyMinionCleaveIntervalMs: 1800)),
            CreateWitchSniperSpearRotation());

        return BuildComparison("a1_devourer", "吞噬兽", "G1_3", seed,
            ToBossSnap("Before (Lv6 ED+2 Warriors)", 6, "witch_act1_ed_contagion", sBefore, rBefore.Verdict.ToString(), mBefore),
            ToBossSnap("After (Lv8 Sniper+Spear+Passives)", 8, "witch_act1_sniper_spear", sAfter, rAfter.Verdict.ToString(), mAfter));
    }

    private static BossBeforeAfterComparison RunBossBeforeAfter_Geonor(BuildProfile witch, byte[] arena)
    {
        const int seed = 53103;
        var chBefore = BuildWitchAtProgression(witch, 10, 1, "G1_15", spiritTotal: 100, dex: 16, intl: 26, ascended: false, hasBindSpectre: false);
        var sBefore = StatCalculator.Compute(witch, chBefore);
        var rBefore = CombatPowerAndBossEvaluator.EvaluateBossReadiness(witch, chBefore, "a1_geonor", "狼王杰诺尔", "Cold", 340, 50, 60);

        var mBefore = RunWitchStrictBattle(new StrictScenarioConfig(
            "Geonor_Before", "G1_15", 0xB301u, seed, 160, 160, arena, 46f, 80f, 240, 140, 140,
            Enemies: [new(301, "Metadata/Monsters/Boss/CountGeonor", 80f, 80f, HpMax: 780, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, StrafeSpeed: 7f, PhaseInvulnStartMs: 2600, PhaseInvulnEndMs: 3200)],
            Hazards: [new(803, "Metadata/Effects/Spells/ground_effects/BloodMoonSlam", 46f, 80f, 10f, VisibleAtMs: 1100, DetonateAtMs: 2000, FadeAtMs: 2500, Damage: 280, TrackPlayerOnSpawn: true)],
            UseProjectileFlight: true, SkillBar: CreateWitchEdContagionSkillBar(), BudgetMs: 20000, EnableComboPhysics: true, EnableMinionPhysics: true,
            MinionConfig: new MinionSimConfig("witch_fresh_01", OwnerVerified: true,
                PersistentMinions:
                [
                    new("skeletal_warrior", "Skeletal Warrior", "骷髅战士", MinionOriginKind.ItemGranted, Count: 2, HpMax: 120, DamagePerHit: 20, AttackIntervalMs: 950, AttackRange: 40f),
                    new("skeletal_sniper", "Skeletal Sniper", "魔侍神射手", MinionOriginKind.PersistentSpirit, Count: 1, HpMax: 90, DamagePerHit: 26, AttackIntervalMs: 900, AttackRange: 46f, SpiritPerUnit: 30),
                ],
                EnemyMinionCleaveDamage: 65, EnemyMinionCleaveIntervalMs: 2000)),
            CreateWitchEdContagionRotation());

        var chAfter = BuildWitchAtProgression(witch, 14, 1, "G1_15", spiritTotal: 130, dex: 22, intl: 34, ascended: false, hasBindSpectre: false);
        chAfter.AllocatedPassiveIds = ["witch_start", "witch_minion_small_1", "deadly_swarm", "witch_attr_1", "emboldening_lead", "witch_minion_small_2", "restless_dead"];
        chAfter.EquippedItems[EquipmentSlot.BodyArmour] = new EquipmentItem
        {
            Id = "geonor_cold_chest", Name = "Frostward Vestment", Slot = EquipmentSlot.BodyArmour, ItemType = "BodyArmour",
            Stats = new StatBlock { Life = 110, EnergyShield = 70, ColdRes = 55 },
        };
        var sAfter = StatCalculator.Compute(witch, chAfter);
        var rAfter = CombatPowerAndBossEvaluator.EvaluateBossReadiness(witch, chAfter, "a1_geonor", "狼王杰诺尔", "Cold", 340, 50, 60);

        var mAfter = RunWitchStrictBattle(new StrictScenarioConfig(
            "Geonor_After", "G1_15", 0xB301u, seed, 160, 160, arena, 46f, 80f, 340, 180, 180,
            Enemies: [new(301, "Metadata/Monsters/Boss/CountGeonor", 80f, 80f, HpMax: 780, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, StrafeSpeed: 7f, PhaseInvulnStartMs: 2600, PhaseInvulnEndMs: 3200)],
            Hazards: [new(803, "Metadata/Effects/Spells/ground_effects/BloodMoonSlam", 46f, 80f, 10f, VisibleAtMs: 1100, DetonateAtMs: 2000, FadeAtMs: 2500, Damage: 280, TrackPlayerOnSpawn: true)],
            UseProjectileFlight: true, SkillBar: CreateWitchSniperSpearSkillBar(), BudgetMs: 20000, EnableComboPhysics: true, EnableMinionPhysics: true,
            MinionConfig: new MinionSimConfig("witch_fresh_01", OwnerVerified: true,
                PersistentMinions:
                [
                    new("skeletal_warrior", "Skeletal Warrior", "骷髅战士", MinionOriginKind.ItemGranted, Count: 2, HpMax: 180, DamagePerHit: 30, AttackIntervalMs: 850, AttackRange: 40f),
                    new("skeletal_sniper", "Skeletal Sniper", "魔侍神射手", MinionOriginKind.PersistentSpirit, Count: 3, HpMax: 150, DamagePerHit: 40, AttackIntervalMs: 750, AttackRange: 46f, SpiritPerUnit: 30),
                ],
                EnemyMinionCleaveDamage: 65, EnemyMinionCleaveIntervalMs: 2000)),
            CreateWitchSniperSpearRotation());

        return BuildComparison("a1_geonor", "狼王杰诺尔", "G1_15", seed,
            ToBossSnap("Before (Lv10 Mid Gear, 2W+1S)", 10, "witch_act1_sniper_spear", sBefore, rBefore.Verdict.ToString(), mBefore),
            ToBossSnap("After (Lv14 Geonor Prep, 2W+3S + Spear/Gas + ColdRes)", 14, "witch_act1_sniper_spear", sAfter, rAfter.Verdict.ToString(), mAfter));
    }

    // ════════════════════════════════════════════════════════════════════════
    // W6: Full Unmodified campaign_act1.js (RunFile & Web API) + Dual Mud Burrow +
    //     3x Determinism + Held-Out Seeds + Return to Deadeye Role A
    // ════════════════════════════════════════════════════════════════════════

    private static WitchRetestCheckResult CheckW6_FullCampaignAct1WitchE2eDeterminismAndReturnToA(
        string repoRoot,
        List<WitchJourneyStepRecord> journey)
    {
        var reg = new BuildProfileRegistry();
        var witch = reg.GetProfile("witch_minion_leveling")!;
        var policy = new AutoProgressionPolicy { Enabled = true, AutoAllocatePassives = true, AutoEquipUpgrades = true };

        // 1) Continuous Lv 1 Beach -> Lv 14 Geonor progression steps (ZERO pre-written milestones!)
        var ch = CreateFreshSyntheticWitch("witch_fresh_01");
        ch.DataSource = "simulated";
        ch.ObservedAtUtc = DateTimeOffset.UtcNow;

        // Step 1: Lv 1 Beach -> equip Rattling Sceptre (grants 2 free Skeletal Warriors + 100 Spirit)
        var s1Before = StatCalculator.Compute(witch, ch);
        var stg1Before = StageResolver.ResolveDetailed(witch, ch).ExecutableStage.Id;
        int v1Before = ch.StateVersion;
        var sceptre1 = new EquipmentItem
        {
            Id = "beach_rattling_sceptre", Name = "Rattling Sceptre", NameZh = "响骨权杖",
            Slot = EquipmentSlot.OffHand, ItemType = "Sceptre", ItemLevel = 2, RequiredLevel = 1,
            GrantedFreeMinionCount = 2, GrantedSkillIds = ["skeletal_warrior"], GrantedSkillLevel = 1,
            Stats = new StatBlock { Spirit = 100, MinionDamagePct = 12 },
        };
        var (ch1, p1, i1) = AutoProgressionPlanner.ApplyPlanToCharacterState(witch, ch, [sceptre1], policy, unspentPassivePoints: 0);
        ch = ch1;
        var s1After = StatCalculator.Compute(witch, ch);
        journey.Add(new(1, "Lv1 海滩起步 -> 装备响骨权杖获得 2 免费骷髅战士", "G1_1", 1, v1Before, ch.StateVersion, stg1Before, ch.LastExecutableStageId,
            "1级未升华无高阶装备，先用开掘起步，捡取响骨权杖后立即获得 100 精魂与 2 名免费骷髅战士。",
            [], i1 > 0 ? [sceptre1.Id] : [], Math.Round(s1Before.DirectDps, 1), Math.Round(s1After.DirectDps, 1),
            Math.Round(s1Before.MinionDps, 1), Math.Round(s1After.MinionDps, 1), s1Before.ActivePersistentMinionCap, s1After.ActivePersistentMinionCap,
            Math.Round(s1Before.EstimatedEhp, 1), Math.Round(s1After.EstimatedEhp, 1), s1Before.ColdRes, s1After.ColdRes, null, null,
            $"召唤上限 {s1Before.ActivePersistentMinionCap}->{s1After.ActivePersistentMinionCap}，召唤 DPS {s1Before.MinionDps:F1}->{s1After.MinionDps:F1}"));

        // Step 2: Lv 5 Clearfell -> acquire Contagion + Essence Drain + 2 passive points + Cold Res boots -> Beira prep
        ch.Level = 5; ch.AreaCode = "G1_2"; ch.AvailablePassivePoints = 2;
        ch.OwnedGems.Add(new OwnedGemState { GemId = "contagion", Level = 2, Sockets = 2, Enabled = true });
        ch.OwnedGems.Add(new OwnedGemState { GemId = "essence_drain", Level = 2, Sockets = 2, Enabled = true });
        var s2Before = StatCalculator.Compute(witch, ch);
        var stg2Before = StageResolver.ResolveDetailed(witch, ch).ExecutableStage.Id;
        var beiraBefore = CombatPowerAndBossEvaluator.EvaluateBossReadiness(witch, ch, "a1_beira", "腐烂贝拉", "Cold", 190, 35, 35);
        int v2Before = ch.StateVersion;
        var boots2 = new EquipmentItem
        {
            Id = "a1_beira_boots", Name = "Cold Res Striders", NameZh = "冰抗移速鞋",
            Slot = EquipmentSlot.Boots, ItemType = "Boots", ItemLevel = 5, RequiredLevel = 4,
            Stats = new StatBlock { MovementSpeedPct = 12, ColdRes = 35, Life = 35 },
        };
        var passBefore2 = ch.AllocatedPassiveIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var (ch2, p2, i2) = AutoProgressionPlanner.ApplyPlanToCharacterState(witch, ch, [boots2], policy, unspentPassivePoints: 2);
        ch = ch2;
        var newPass2 = ch.AllocatedPassiveIds.Where(id => !passBefore2.Contains(id)).ToList();
        var s2After = StatCalculator.Compute(witch, ch);
        var beiraAfter = CombatPowerAndBossEvaluator.EvaluateBossReadiness(witch, ch, "a1_beira", "腐烂贝拉", "Cold", 190, 35, 35);
        journey.Add(new(2, "Lv5 克里费尔 -> 瘟疫+精华吸取转型与贝拉备战", "G1_2", 5, v2Before, ch.StateVersion, stg2Before, ch.LastExecutableStageId,
            "取得瘟疫与精华吸取后自动切换至 witch_act1_ed_contagion，按 2 点预算分配女巫起点连通召唤天赋并穿戴冰抗鞋。",
            newPass2, i2 > 0 ? [boots2.Id] : [], Math.Round(s2Before.DirectDps, 1), Math.Round(s2After.DirectDps, 1),
            Math.Round(s2Before.MinionDps, 1), Math.Round(s2After.MinionDps, 1), s2Before.ActivePersistentMinionCap, s2After.ActivePersistentMinionCap,
            Math.Round(s2Before.EstimatedEhp, 1), Math.Round(s2After.EstimatedEhp, 1), s2Before.ColdRes, s2After.ColdRes,
            beiraBefore.Verdict.ToString(), beiraAfter.Verdict.ToString(),
            $"冰抗 {s2Before.ColdRes:F0}%->{s2After.ColdRes:F0}%，召唤 DPS {s2Before.MinionDps:F1}->{s2After.MinionDps:F1}"));

        // Step 3: Lv 8 Mud Burrow / Hunting Grounds -> Skeletal Sniper + Explosive Spear + DEX/Spirit gear
        ch.Level = 8; ch.AreaCode = "G1_3"; ch.AvailablePassivePoints = 2;
        ch.BaseAttributes = new AttributeSet(10, 18, 28);
        ch.OwnedGems.Add(new OwnedGemState { GemId = "skeletal_sniper", Level = 3, Sockets = 2, Enabled = true });
        ch.OwnedGems.Add(new OwnedGemState { GemId = "explosive_spear", Level = 3, Sockets = 2, Enabled = true });
        var s3Before = StatCalculator.Compute(witch, ch);
        var stg3Before = StageResolver.ResolveDetailed(witch, ch).ExecutableStage.Id;
        int v3Before = ch.StateVersion;
        var passBefore3 = ch.AllocatedPassiveIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var (ch3, p3, _) = AutoProgressionPlanner.ApplyPlanToCharacterState(witch, ch, Array.Empty<EquipmentItem>(), policy, unspentPassivePoints: 2);
        ch = ch3;
        var newPass3 = ch.AllocatedPassiveIds.Where(id => !passBefore3.Contains(id)).ToList();
        var s3After = StatCalculator.Compute(witch, ch);
        journey.Add(new(3, "Lv8 泥沼陋居/猎场 -> 魔侍神射手+爆破战矛组合解锁", "G1_3", 8, v3Before, ch.StateVersion, stg3Before, ch.LastExecutableStageId,
            "满足敏捷 18、精魂 100 及神射手+爆破战矛前置后自动切换至 witch_act1_sniper_spear。",
            newPass3, [], Math.Round(s3Before.DirectDps, 1), Math.Round(s3After.DirectDps, 1),
            Math.Round(s3Before.MinionDps, 1), Math.Round(s3After.MinionDps, 1), s3Before.ActivePersistentMinionCap, s3After.ActivePersistentMinionCap,
            Math.Round(s3Before.EstimatedEhp, 1), Math.Round(s3After.EstimatedEhp, 1), s3Before.ColdRes, s3After.ColdRes, null, null,
            $"召唤上限 {s3Before.ActivePersistentMinionCap}->{s3After.ActivePersistentMinionCap}，召唤 DPS {s3Before.MinionDps:F1}->{s3After.MinionDps:F1}"));

        // Step 4: Lv 14 Ogham Manor -> +30 Freythorn Spirit + Upgraded Rattling Sceptre + Cold Res Chest + 2 passives -> Count Geonor
        ch.Level = 14; ch.AreaCode = "G1_15"; ch.SpiritMax = 30; ch.AvailablePassivePoints = 2;
        var s4Before = StatCalculator.Compute(witch, ch);
        var stg4Before = StageResolver.ResolveDetailed(witch, ch).ExecutableStage.Id;
        var geonorBefore = CombatPowerAndBossEvaluator.EvaluateBossReadiness(witch, ch, "a1_geonor", "狼王杰诺尔", "Cold", 340, 50, 60);
        int v4Before = ch.StateVersion;
        var sceptre4 = new EquipmentItem
        {
            Id = "a1_geonor_sceptre", Name = "Commander's Rattling Sceptre", NameZh = "狼王战前响骨权杖",
            Slot = EquipmentSlot.OffHand, ItemType = "Sceptre", ItemLevel = 14, RequiredLevel = 10,
            GrantedFreeMinionCount = 2, GrantedSkillIds = ["skeletal_warrior"], GrantedSkillLevel = 5,
            Stats = new StatBlock { Spirit = 100, MinionSkillLevels = 2, MinionDamagePct = 30, Life = 25 },
        };
        var chest4 = new EquipmentItem
        {
            Id = "a1_geonor_chest", Name = "Frostward Vestment", NameZh = "冰抗血盾胸甲",
            Slot = EquipmentSlot.BodyArmour, ItemType = "BodyArmour", ItemLevel = 14, RequiredLevel = 10,
            Stats = new StatBlock { Life = 110, EnergyShield = 70, ColdRes = 30 },
        };
        var passBefore4 = ch.AllocatedPassiveIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var (ch4, p4, i4) = AutoProgressionPlanner.ApplyPlanToCharacterState(witch, ch, [sceptre4, chest4], policy, unspentPassivePoints: 2);
        ch = ch4;
        var newPass4 = ch.AllocatedPassiveIds.Where(id => !passBefore4.Contains(id)).ToList();
        var s4After = StatCalculator.Compute(witch, ch);
        var geonorAfter = CombatPowerAndBossEvaluator.EvaluateBossReadiness(witch, ch, "a1_geonor", "狼王杰诺尔", "Cold", 340, 50, 60);
        journey.Add(new(4, "Lv14 奥格姆庄园 -> 狼王杰诺尔战前配装与完整 campaign_act1.js 通关", "G1_15", 14, v4Before, ch.StateVersion, stg4Before, ch.LastExecutableStageId,
            "迷雾之王 +30 永久精魂 + +2 召唤等级响骨权杖 + 冰抗胸甲，所有成长/Web/JS/战斗使用同一 StateVersion。",
            newPass4, [sceptre4.Id, chest4.Id], Math.Round(s4Before.DirectDps, 1), Math.Round(s4After.DirectDps, 1),
            Math.Round(s4Before.MinionDps, 1), Math.Round(s4After.MinionDps, 1), s4Before.ActivePersistentMinionCap, s4After.ActivePersistentMinionCap,
            Math.Round(s4Before.EstimatedEhp, 1), Math.Round(s4After.EstimatedEhp, 1), s4Before.ColdRes, s4After.ColdRes,
            geonorBefore.Verdict.ToString(), geonorAfter.Verdict.ToString(),
            $"EHP {s4Before.EstimatedEhp:F0}->{s4After.EstimatedEhp:F0}，召唤 DPS {s4Before.MinionDps:F1}->{s4After.MinionDps:F1}，冰抗 {s4Before.ColdRes:F0}%->{s4After.ColdRes:F0}%"));

        // 2) Execute FULL UNMODIFIED campaign_act1.js via BOTH RunFile AND isolated Web /api/scripts/run
        //    Also test Mud Burrow Skip Route B & Return to Role A (Deadeye)!
        var dir = CreateTempDir("w6_e2e");
        bool runFileOk = false, webRunOk = false, webUnifiedOk = false, mudSkipRouteOk = false, returnToRoleAOk = false;
        MultiZoneStrictMetrics? mRunFile = null;
        MultiZoneStrictMetrics? mWebRun = null;
        string startupLogLine = "";

        try
        {
            var act1Path = Path.Combine(repoRoot, "src", "POE2Radar.Overlay", "Scripting", "BuiltInScripts", "campaign_act1.js");
            var act1Code = File.ReadAllText(act1Path, Encoding.UTF8);
            var scopeWitch = ch.ResolveCharacterScopeKey();

            // 2a) RunFile path (G1_1 -> G1_town -> G1_2 Beira -> G1_3 Devourer -> G1_15 Candlemass + Geonor + Turn-in, 0 pre-written milestones!)
            var hub1 = CombatConfigHub.CreateIsolated(Path.Combine(dir, "hub1"));
            var roleA = CreateDeadeyeRoleA();
            var scopeA = roleA.ResolveCharacterScopeKey();
            hub1.SwitchCharacter(roleA, combatProfileId: "deadeye_ranged_kite", buildProfileId: "deadeye_leveling", lockManual: true);
            hub1.SetManualPlugin("deadeye_safe_kite.plugin.js");
            hub1.SwitchCharacter(ch, combatProfileId: "witch_minion_safe", buildProfileId: "witch_minion_leveling");

            var sim1 = new MultiZoneStrictSimulator(BuildWitchAct1FullScenario(55101));
            var st1 = new ScriptStorage(Path.Combine(dir, "s1"));
            st1.Save("campaign_act1.js", act1Code);
            using (var eng1 = new ScriptEngine(sim1, st1, combatHub: hub1))
            {
                eng1.RunFile("campaign_act1.js", dryRun: false);
                WaitEngine(eng1, 18000);
                mRunFile = sim1.BuildMetrics();
                var logs1 = eng1.GetStatus().Logs;
                startupLogLine = logs1.FirstOrDefault(l => l.Message.Contains("buildProfileId=", StringComparison.Ordinal))?.Message ?? "";
                bool startupOk = startupLogLine.Contains("class=Witch", StringComparison.Ordinal)
                    && startupLogLine.Contains("buildProfileId=witch_minion_leveling", StringComparison.Ordinal)
                    && startupLogLine.Contains("combatProfileId=witch_minion_safe", StringComparison.Ordinal);
                bool bossPrepOk = logs1.Any(l => l.Message.Contains("[BOSS-PREP]", StringComparison.Ordinal));
                runFileOk = startupOk && bossPrepOk
                    && st1.GetScopedState(scopeWitch, "act1:normal:act1_completed", false) is true
                    && st1.GetScopedState(scopeWitch, "act1:normal:a1_beira_killed", false) is true
                    && st1.GetScopedState(scopeWitch, "act1:normal:a1_devourer_killed", false) is true
                    && st1.GetScopedState(scopeWitch, "act1:normal:a1_geonor_killed", false) is true
                    && mRunFile.FirstDeaths == 0
                    && mRunFile.MinionDamageDealt > 0
                    && mRunFile.MinionAttackCount > 0
                    && mRunFile.InvalidSkillDispatches == 0
                    && mRunFile.DuplicatePersistentSummonCasts == 0;
            }

            // 2b) Isolated Web /api/scripts/run + Web API unified StateVersion + Return to Role A via /api/build/switch-character
            var hub2 = CombatConfigHub.CreateIsolated(Path.Combine(dir, "hub2"));
            hub2.SwitchCharacter(roleA, combatProfileId: "deadeye_ranged_kite", buildProfileId: "deadeye_leveling", lockManual: true);
            hub2.SetManualPlugin("deadeye_safe_kite.plugin.js");
            var expectedVer = hub2.SwitchCharacter(ch, combatProfileId: "witch_minion_safe", buildProfileId: "witch_minion_leveling");

            var sim2 = new MultiZoneStrictSimulator(BuildWitchAct1FullScenario(55101));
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

            // Verify unified Web /api/build/progression/plan & /api/build/boss-readiness match StateVersion & Witch profile
            var bpResp = http.PostAsync("/api/build/progression/plan", new StringContent("{}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            var bpBody = bpResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            using (var jd = JsonDocument.Parse(bpBody))
            {
                var r = jd.RootElement;
                webUnifiedOk = bpResp.IsSuccessStatusCode
                    && r.GetProperty("stateVersion").GetInt32() == expectedVer
                    && r.GetProperty("buildProfileId").GetString() == "witch_minion_leveling"
                    && r.GetProperty("combatProfileId").GetString() == "witch_minion_safe"
                    && string.Equals(r.GetProperty("characterScopeKey").GetString(), scopeWitch, StringComparison.OrdinalIgnoreCase)
                    && !r.GetProperty("demoMode").GetBoolean()
                    && r.GetProperty("minionDps").GetDouble() > 0;
            }

            var runResp = http.PostAsync("/api/scripts/run", new StringContent("{\"name\":\"campaign_act1.js\",\"dryRun\":false}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            WaitEngine(eng2, 18000);
            mWebRun = sim2.BuildMetrics();
            webRunOk = runResp.IsSuccessStatusCode
                && st2.GetScopedState(scopeWitch, "act1:normal:act1_completed", false) is true
                && mWebRun.FirstDeaths == 0
                && mWebRun.MinionDamageDealt > 0
                && mWebRun.InvalidSkillDispatches == 0
                && mWebRun.DuplicatePersistentSummonCasts == 0;

            // Return to Deadeye Role A via POST /api/build/switch-character -> Role A 100% intact!
            var swResp = http.PostAsync("/api/build/switch-character",
                new StringContent(JsonSerializer.Serialize(new { scopeKey = scopeA }), Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            var swBody = swResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            var restoredA = hub2.GetImportedCharacterClone();
            var profA = hub2.ResolveActiveProfile(out _, out _);
            returnToRoleAOk = swResp.IsSuccessStatusCode
                && swBody.Contains("deadeye_ranged_kite", StringComparison.Ordinal)
                && string.Equals(hub2.ActiveCharacterScopeKey, scopeA, StringComparison.OrdinalIgnoreCase)
                && profA.Id == "deadeye_ranged_kite"
                && hub2.Mode == CombatConfigMode.ManualLocked
                && string.Equals(hub2.ActivePluginName, "deadeye_safe_kite.plugin.js", StringComparison.OrdinalIgnoreCase)
                && restoredA is { Level: 18, ClassName: "Ranger", ProfileId: "deadeye_leveling" }
                && restoredA.CompletedMilestones.Contains("a1_geonor_killed");

            // 2c) Mud Burrow Skip Route B (skip_mud_burrow=true -> skips G1_3, sets a1_mud_burrow_skipped, leaves a1_devourer_killed=false, routes directly to G1_4!)
            var hubSkip = CombatConfigHub.CreateIsolated(Path.Combine(dir, "hub_skip"));
            hubSkip.SwitchCharacter(ch, combatProfileId: "witch_minion_safe", buildProfileId: "witch_minion_leveling");
            var stSkip = new ScriptStorage(Path.Combine(dir, "s_skip"));
            stSkip.Save("campaign_act1.js", act1Code);
            stSkip.SetScopedState(scopeWitch, "skip_mud_burrow", true);
            stSkip.SetScopedState(scopeWitch, "max_ticks", 25);
            var simSkip = new MultiZoneStrictSimulator(BuildMudBurrowSkipScenario());
            using (var engSkip = new ScriptEngine(simSkip, stSkip, combatHub: hubSkip))
            {
                engSkip.RunFile("campaign_act1.js", dryRun: false);
                WaitEngine(engSkip, 10000);
            }
            var mSkip = simSkip.BuildMetrics();
            mudSkipRouteOk = stSkip.GetScopedState(scopeWitch, "act1:normal:a1_mud_burrow_skipped", false) is true
                && stSkip.GetScopedState(scopeWitch, "act1:normal:a1_devourer_killed", false) is false
                && !mSkip.ZonesVisited.Contains("G1_3", StringComparer.OrdinalIgnoreCase)
                && mSkip.ZonesVisited.Contains("G1_4", StringComparer.OrdinalIgnoreCase);
        }
        finally { SafeDelete(dir); }

        // 3) 3x Identical Determinism + 2 Held-Out Seeds
        var arena = Act1CombatBenchmark.CreateOpenArena(160, 160);
        var detCfg = BuildWitchDetBossConfig("W6_Det", 55000, arena, bossHp: 480, bossStrafe: 6f);
        var detRot = CreateWitchSniperSpearRotation();
        var d1 = RunWitchStrictBattle(detCfg, detRot);
        var d2 = RunWitchStrictBattle(detCfg, detRot);
        var d3 = RunWitchStrictBattle(detCfg, detRot);
        bool det3x = d1.TargetBossKilled && !d1.PlayerDied && d1.MinionDamageDealt > 0
            && d1.TotalVirtualMs == d2.TotalVirtualMs && d2.TotalVirtualMs == d3.TotalVirtualMs
            && d1.MinionDamageDealt == d2.MinionDamageDealt && d2.MinionDamageDealt == d3.MinionDamageDealt
            && d1.MinionAttackCount == d2.MinionAttackCount && d2.MinionAttackCount == d3.MinionAttackCount
            && d1.PlayerDirectDamageDealt == d2.PlayerDirectDamageDealt && d2.PlayerDirectDamageDealt == d3.PlayerDirectDamageDealt
            && d1.HitsDamaged == d2.HitsDamaged && d2.HitsDamaged == d3.HitsDamaged;

        var ho1 = RunWitchStrictBattle(BuildWitchDetBossConfig("W6_HeldOut1", 55001, arena, bossHp: 500, bossStrafe: 7f), detRot);
        var ho2 = RunWitchStrictBattle(BuildWitchDetBossConfig("W6_HeldOut2", 55002, arena, bossHp: 520, bossStrafe: -7.5f), detRot);
        bool heldOutOk = ho1.TargetBossKilled && !ho1.PlayerDied && ho1.MinionDamageDealt > 0 && ho1.AvoidableHazardsHit == 0 && ho1.InvalidSkillDispatches == 0
            && ho2.TargetBossKilled && !ho2.PlayerDied && ho2.MinionDamageDealt > 0 && ho2.AvoidableHazardsHit == 0 && ho2.InvalidSkillDispatches == 0;

        var ok = p2 == 2 && p3 == 2 && p4 == 2 && i1 == 1 && i2 == 1 && i4 == 2
            && runFileOk && webRunOk && webUnifiedOk && mudSkipRouteOk && returnToRoleAOk && det3x && heldOutOk;

        return new("W6-FULL-CAMPAIGN-WITCH-E2E-DET-RETURN-A", "W6-EndToEnd", ok,
            $"Journey={journey.Count} RunFile={runFileOk}(mDmg={mRunFile?.MinionDamageDealt ?? 0}) WebRun={webRunOk}(unified={webUnifiedOk}) MudSkip={mudSkipRouteOk} Det3x={det3x} HeldOut={heldOutOk} ReturnToA={returnToRoleAOk}",
            new Dictionary<string, object?>
            {
                ["journeySteps"] = journey.Count,
                ["startupLog"] = startupLogLine,
                ["runFileOk"] = runFileOk,
                ["runFileMinionDamage"] = mRunFile?.MinionDamageDealt ?? 0,
                ["runFileDirectDamage"] = mRunFile?.PlayerDirectDamageDealt ?? 0,
                ["runFileDeaths"] = mRunFile?.FirstDeaths ?? -1,
                ["runFileZones"] = mRunFile?.ZonesVisited ?? Array.Empty<string>(),
                ["webRunOk"] = webRunOk,
                ["webUnifiedStateVersion"] = webUnifiedOk,
                ["webRunMinionDamage"] = mWebRun?.MinionDamageDealt ?? 0,
                ["mudBurrowSkipRouteOk"] = mudSkipRouteOk,
                ["det3xIdentical"] = det3x,
                ["det3xVirtualMs"] = new[] { d1.TotalVirtualMs, d2.TotalVirtualMs, d3.TotalVirtualMs },
                ["det3xMinionDmg"] = new[] { d1.MinionDamageDealt, d2.MinionDamageDealt, d3.MinionDamageDealt },
                ["heldOut55001"] = new { ho1.TargetBossKilled, ho1.PlayerDied, ho1.TotalVirtualMs, ho1.MinionDamageDealt, ho1.AvoidableHazardsHit },
                ["heldOut55002"] = new { ho2.TargetBossKilled, ho2.PlayerDied, ho2.TotalVirtualMs, ho2.MinionDamageDealt, ho2.AvoidableHazardsHit },
                ["returnToDeadeyeRoleAOk"] = returnToRoleAOk,
            });
    }

    // ════════════════════════════════════════════════════════════════════════
    // Helpers
    // ════════════════════════════════════════════════════════════════════════

    private static CharacterState CreateDeadeyeRoleA() => new()
    {
        CharacterId = "deadeye_legacy_01",
        League = "Standard",
        Mode = "Softcore",
        Name = "LegacyDeadeye",
        ProfileId = "deadeye_leveling",
        ClassName = "Ranger",
        Ascendancy = "Deadeye",
        Level = 18,
        Act = 1,
        AreaCode = "G1_15",
        DataSource = "simulated",
        ObservedAtUtc = DateTimeOffset.UtcNow,
        BaseAttributes = new AttributeSet(22, 65, 22),
        AllocatedPassiveIds = ["ranger_start", "start_proj_1", "attr_choice_1", "primal_small_1", "primal_sundering"],
        CompletedMilestones = new HashSet<string>(["a1_beira_killed", "a1_devourer_killed", "a1_geonor_killed"], StringComparer.OrdinalIgnoreCase),
        EquippedItems = new Dictionary<EquipmentSlot, EquipmentItem>
        {
            [EquipmentSlot.MainHand] = new EquipmentItem
            {
                Id = "deadeye_bow_a", Name = "Legacy Shortbow", Slot = EquipmentSlot.MainHand, ItemType = "Bow",
                Weapon = new WeaponDamageProfile(24, 48, 8, 18, 1.4, 6.0),
                Stats = new StatBlock { Dexterity = 14, LightningDamagePct = 25 },
            },
        },
    };

    private static CharacterState CreateFreshSyntheticWitch(string charId, string displayName = "FreshWitch") => new()
    {
        CharacterId = charId,
        League = "Standard",
        Mode = "Softcore",
        IsSynthetic = true,
        Name = displayName,
        ProfileId = "witch_minion_leveling",
        ClassName = "Witch",
        Ascendancy = "",
        Level = 1,
        Act = 1,
        AreaCode = "G1_1",
        DataSource = "simulated",
        ObservedAtUtc = DateTimeOffset.UtcNow,
        BaseAttributes = new AttributeSet(7, 7, 15),
        AllocatedPassiveIds = ["witch_start"],
        OwnedGems = [new OwnedGemState { GemId = "unearth", Level = 1, Sockets = 1, Enabled = true }],
        EquippedItems = new Dictionary<EquipmentSlot, EquipmentItem>
        {
            [EquipmentSlot.MainHand] = new EquipmentItem
            {
                Id = "beach_wand", Name = "Driftwood Wand", NameZh = "朽木法杖",
                Slot = EquipmentSlot.MainHand, ItemType = "Wand", ItemLevel = 1, RequiredLevel = 1,
                Stats = new StatBlock { SpellDamagePct = 8 },
            },
        },
        MinionObservationState = "Simulated",
    };

    private static CharacterState BuildWitchAtProgression(
        BuildProfile witch,
        int level,
        int act,
        string areaCode,
        int spiritTotal,
        int dex,
        int intl,
        bool ascended,
        bool hasBindSpectre)
    {
        var ch = new CharacterState
        {
            CharacterId = "witch_prog_test",
            League = "Standard",
            Mode = "Softcore",
            IsSynthetic = true,
            Name = $"WitchLv{level}",
            ProfileId = witch.Id,
            ClassName = "Witch",
            Ascendancy = ascended ? "Infernalist" : "",
            Level = level,
            Act = act,
            AreaCode = areaCode,
            DataSource = "simulated",
            ObservedAtUtc = DateTimeOffset.UtcNow,
            BaseAttributes = new AttributeSet(Strength: 10, Dexterity: dex, Intelligence: intl),
            AllocatedPassiveIds = ["witch_start"],
            MinionObservationState = "Simulated",
        };
        if (ascended)
        {
            ch.AllocatedAscendancyIds.Add("infernalist_start");
            ch.AllocatedAscendancyIds.Add("infernalist_minion_dmg_small");
            ch.AllocatedAscendancyIds.Add("demon_magus");
        }
        if (spiritTotal >= 100)
        {
            ch.SpiritMax = spiritTotal - 100;
            ch.EquippedItems[EquipmentSlot.OffHand] = new EquipmentItem
            {
                Id = "rattling_sceptre_prog", Name = "Rattling Sceptre", Slot = EquipmentSlot.OffHand, ItemType = "Sceptre",
                GrantedFreeMinionCount = 2, GrantedSkillIds = ["skeletal_warrior"], GrantedSkillLevel = Math.Max(1, level / 3),
                Stats = new StatBlock { Spirit = 100, MinionSkillLevels = level >= 12 ? 2 : 1, MinionDamagePct = 20 },
            };
        }
        else
        {
            ch.SpiritMax = spiritTotal;
        }

        int sockets = level >= 45 ? 4 : level >= 15 ? 2 : 2;
        ch.OwnedGems.Add(new OwnedGemState { GemId = "unearth", Level = 1, Sockets = sockets, Enabled = true });
        if (level >= 3)
        {
            ch.OwnedGems.Add(new OwnedGemState { GemId = "contagion", Level = Math.Max(1, level / 3), Sockets = sockets, Enabled = true });
            ch.OwnedGems.Add(new OwnedGemState { GemId = "essence_drain", Level = Math.Max(1, level / 3), Sockets = sockets, Enabled = true });
        }
        if (level >= 7)
        {
            ch.OwnedGems.Add(new OwnedGemState { GemId = "skeletal_sniper", Level = Math.Max(1, level / 3), Sockets = sockets, Enabled = true });
            ch.OwnedGems.Add(new OwnedGemState { GemId = "explosive_spear", Level = Math.Max(1, level / 3), Sockets = sockets, Enabled = true });
        }
        if (level >= 15)
        {
            ch.OwnedGems.Add(new OwnedGemState { GemId = "elemental_weakness", Level = Math.Max(1, level / 4), Sockets = 2, Enabled = true });
            ch.OwnedGems.Add(new OwnedGemState { GemId = "frost_bomb", Level = Math.Max(1, level / 4), Sockets = 2, Enabled = true });
        }
        if (hasBindSpectre)
        {
            ch.OwnedGems.Add(new OwnedGemState { GemId = "bind_spectre", Level = Math.Max(7, level / 4), Sockets = Math.Max(3, sockets), Enabled = true });
        }
        return ch;
    }

    private static Dictionary<string, SimSkillSlot> CreateWitchEdContagionSkillBar() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["Q"] = new("Contagion", ManaCost: 8, CooldownMs: 1400, Delivery: SimSkillDelivery.InstantPoint, Damage: 22, SkillCategory: "DirectDamage"),
        ["RMB"] = new("Essence Drain", ManaCost: 8, CooldownMs: 350, Delivery: SimSkillDelivery.LinearProjectile, ProjectileSpeed: 68f, Damage: 34, SkillCategory: "DirectDamage"),
        ["T"] = new("Wand Basic", ManaCost: 0, CooldownMs: 0, Delivery: SimSkillDelivery.InstantPoint, Damage: 14, SkillCategory: "DirectDamage"),
    };

    private static List<CombatSkillRule> CreateWitchEdContagionRotation() =>
    [
        new() { Name = "Contagion", Key = "Q", Role = "combo", CooldownMs = 1400, MinManaPct = 8, MaxRange = 44, HoldMs = 80, Priority = 86, SynergyGroup = "witch_ed_contagion", SynergyRole = "Setup", SynergyMinSetups = 1, SynergyMaxSetups = 1, SynergyExpiryMs = 5000, SkillCategory = "DirectDamage" },
        new() { Name = "Essence Drain", Key = "RMB", Role = "clear", CooldownMs = 350, MinManaPct = 6, MaxRange = 44, HoldMs = 80, Priority = 72, SynergyGroup = "witch_ed_contagion", SynergyRole = "Trigger", SynergyMinSetups = 1, SynergyMaxSetups = 1, SkillCategory = "DirectDamage" },
        new() { Name = "Wand Basic", Key = "T", Role = "basic", CooldownMs = 0, MinManaPct = 0, MaxRange = 44, HoldMs = 75, Priority = 15, SkillCategory = "DirectDamage" },
    ];

    private static Dictionary<string, SimSkillSlot> CreateWitchSniperSpearSkillBar() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["Q"] = new("Explosive Spear", ManaCost: 10, CooldownMs: 1600, Delivery: SimSkillDelivery.InstantPoint, Damage: 34, SkillCategory: "DirectDamage"),
        ["W"] = new("Gas Arrow Command", ManaCost: 10, CooldownMs: 1600, Delivery: SimSkillDelivery.GroundAoE, Damage: 36, SkillCategory: "MinionCommand"),
        ["RMB"] = new("Essence Drain", ManaCost: 8, CooldownMs: 350, Delivery: SimSkillDelivery.LinearProjectile, ProjectileSpeed: 68f, Damage: 32, SkillCategory: "DirectDamage"),
        ["T"] = new("Sceptre / Bolt (Basic)", ManaCost: 0, CooldownMs: 0, Delivery: SimSkillDelivery.InstantPoint, Damage: 15, SkillCategory: "DirectDamage"),
    };

    private static List<CombatSkillRule> CreateWitchSniperSpearRotation() =>
    [
        new() { Name = "Explosive Spear", Key = "Q", Role = "combo", CooldownMs = 1600, MinManaPct = 10, MaxRange = 44, HoldMs = 80, Priority = 88, BossOrRareOnly = true, SynergyGroup = "witch_spear_gas", SynergyRole = "Setup", SynergyMinSetups = 1, SynergyMaxSetups = 1, SynergyExpiryMs = 5000, SkillCategory = "DirectDamage" },
        new() { Name = "Gas Arrow Command", Key = "W", Role = "burst", CooldownMs = 1600, MinManaPct = 10, MaxRange = 44, HoldMs = 80, Priority = 86, BossOrRareOnly = true, SynergyGroup = "witch_spear_gas", SynergyRole = "Trigger", SynergyMinSetups = 1, SynergyMaxSetups = 1, SkillCategory = "MinionCommand" },
        new() { Name = "Essence Drain", Key = "RMB", Role = "clear", CooldownMs = 350, MinManaPct = 6, MaxRange = 44, HoldMs = 80, Priority = 70, SkillCategory = "DirectDamage" },
        new() { Name = "Sceptre / Bolt (Basic)", Key = "T", Role = "basic", CooldownMs = 0, MinManaPct = 0, MaxRange = 44, HoldMs = 75, Priority = 15, SkillCategory = "DirectDamage" },
    ];

    private static StrictSimulationMetrics RunWitchStrictBattle(StrictScenarioConfig cfg, List<CombatSkillRule> rotation)
    {
        var dir = CreateTempDir("w_battle");
        try
        {
            var hub = CombatConfigHub.CreateIsolated(Path.Combine(dir, "hub"));
            var prof = hub.Profiles.Get("witch_minion_safe")!;
            prof.Rotation = rotation;
            hub.Profiles.Save(prof);
            hub.SetManualProfile("witch_minion_safe");
            hub.SetManualPlugin(null);

            var sim = new StrictCombatSimulator(cfg);
            var st = new ScriptStorage(Path.Combine(dir, "s"));
            st.Save("fight.js", """
                var bosses = world.findBosses(200);
                if (bosses && bosses.length > 0) combat.fightBoss(bosses[0], { timeoutMs: 22000 });
                """);
            using var eng = new ScriptEngine(sim, st, combatHub: hub);
            eng.RunFile("fight.js", dryRun: false);
            WaitEngine(eng, 15000);
            return sim.BuildMetrics();
        }
        finally { SafeDelete(dir); }
    }

    private static BossEncounterSnapshot ToBossSnap(
        string phaseLabel,
        int level,
        string stageId,
        ComputedCharacterStats stats,
        string readinessVerdict,
        StrictSimulationMetrics m) => new(
            PhaseLabel: phaseLabel,
            Level: level,
            StageId: stageId,
            ComputedDirectDps: Math.Round(stats.DirectDps, 1),
            ComputedMinionDps: Math.Round(stats.MinionDps, 1),
            ActivePersistentMinionCap: stats.ActivePersistentMinionCap,
            ReadinessVerdict: readinessVerdict,
            TargetBossKilled: m.TargetBossKilled,
            PlayerDied: m.PlayerDied,
            KillTimeMs: m.TotalVirtualMs,
            PlayerDirectDamageDealt: m.PlayerDirectDamageDealt,
            MinionDamageDealt: m.MinionDamageDealt,
            MinionAttackCount: m.MinionAttackCount,
            MinionDeaths: m.MinionDeaths,
            MinionDowntimeMs: m.MinionDowntimeMs,
            ComboBonusDamage: m.ComboBonusDamage,
            AvoidableHazardsHit: m.AvoidableHazardsHit,
            InvalidSkillDispatches: m.InvalidSkillDispatches,
            DuplicatePersistentSummonCasts: m.DuplicatePersistentSummonCasts);

    private static BossBeforeAfterComparison BuildComparison(
        string bossId,
        string bossNameZh,
        string areaCode,
        int seed,
        BossEncounterSnapshot before,
        BossEncounterSnapshot after)
    {
        var unimproved = new List<string>();
        if (after.KillTimeMs >= before.KillTimeMs && before.TargetBossKilled) unimproved.Add($"KillTimeMs ({before.KillTimeMs}->{after.KillTimeMs})");
        if (after.MinionDeaths > before.MinionDeaths) unimproved.Add($"MinionDeaths ({before.MinionDeaths}->{after.MinionDeaths})");
        if (after.MinionDowntimeMs > before.MinionDowntimeMs) unimproved.Add($"MinionDowntimeMs ({before.MinionDowntimeMs}->{after.MinionDowntimeMs})");
        if (after.AvoidableHazardsHit > before.AvoidableHazardsHit) unimproved.Add($"AvoidableHazardsHit ({before.AvoidableHazardsHit}->{after.AvoidableHazardsHit})");
        if (after.ComputedDirectDps < before.ComputedDirectDps) unimproved.Add($"DirectDps ({before.ComputedDirectDps}->{after.ComputedDirectDps})");
        if (unimproved.Count == 0) unimproved.Add("无（全部关键指标均改善或保持零失误）");

        bool improved = after.TargetBossKilled && !after.PlayerDied
            && after.MinionDamageDealt > before.MinionDamageDealt
            && (!before.TargetBossKilled || before.PlayerDied || after.KillTimeMs < before.KillTimeMs);

        return new BossBeforeAfterComparison(
            BossId: bossId,
            BossNameZh: bossNameZh,
            AreaCode: areaCode,
            Seed: seed,
            Before: before,
            After: after,
            Improved: improved,
            UnimprovedItems: unimproved,
            SummaryZh: $"{bossNameZh} ({areaCode}): 击杀耗时 {before.KillTimeMs}ms->{after.KillTimeMs}ms，召唤伤害 {before.MinionDamageDealt}->{after.MinionDamageDealt}，角色死亡 {before.PlayerDied}->{after.PlayerDied}，无效派发 {after.InvalidSkillDispatches}");
    }

    private static StrictScenarioConfig BuildWitchDetBossConfig(string name, int seed, byte[] arena, int bossHp, float bossStrafe) => new(
        Name: name, AreaCode: "G1_15", AreaHash: 0xD550u, Seed: seed,
        GridWidth: 160, GridHeight: 160, Walkable: arena, SpawnX: 46f, SpawnY: 80f,
        PlayerHpMax: 280, PlayerManaStart: 160, PlayerManaMax: 160,
        Enemies: [new(501, "Metadata/Monsters/Boss/CountGeonor", 80f, 80f, HpMax: bossHp, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, StrafeSpeed: bossStrafe)],
        Hazards: [new(951, "Metadata/Effects/Spells/ground_effects/BloodMoonSlam", 46f, 80f, 9f, VisibleAtMs: 1100, DetonateAtMs: 2000, FadeAtMs: 2500, Damage: 260, TrackPlayerOnSpawn: true)],
        UseProjectileFlight: true, SkillBar: CreateWitchSniperSpearSkillBar(), BudgetMs: 18000,
        EnableComboPhysics: true, EnableMinionPhysics: true,
        MinionConfig: new MinionSimConfig("witch_fresh_01", OwnerVerified: true,
            PersistentMinions:
            [
                new("skeletal_warrior", "Skeletal Warrior", "骷髅战士", MinionOriginKind.ItemGranted, Count: 2, HpMax: 150, DamagePerHit: 26, AttackIntervalMs: 850, AttackRange: 42f),
                new("skeletal_sniper", "Skeletal Sniper", "魔侍神射手", MinionOriginKind.PersistentSpirit, Count: 2, HpMax: 130, DamagePerHit: 36, AttackIntervalMs: 800, AttackRange: 46f, SpiritPerUnit: 30),
            ]));

    private static MultiZoneScenarioConfig BuildWitchAct1FullScenario(int seed)
    {
        var g140 = Act1CombatBenchmark.CreateOpenArena(140, 140);
        var g220 = Act1CombatBenchmark.CreateOpenArena(220, 140);
        var skillBar = new Dictionary<string, SimSkillSlot>(StringComparer.OrdinalIgnoreCase)
        {
            ["Q"] = new("Explosive Spear", ManaCost: 10, CooldownMs: 1400, Delivery: SimSkillDelivery.InstantPoint, Damage: 36, SkillCategory: "DirectDamage"),
            ["W"] = new("Contagion", ManaCost: 8, CooldownMs: 1200, Delivery: SimSkillDelivery.InstantPoint, Damage: 24, SkillCategory: "DirectDamage"),
            ["E"] = new("Frost Bomb", ManaCost: 10, CooldownMs: 2400, Delivery: SimSkillDelivery.GroundAoE, Damage: 28, SkillCategory: "DirectDamage"),
            ["RMB"] = new("Essence Drain", ManaCost: 8, CooldownMs: 300, Delivery: SimSkillDelivery.LinearProjectile, ProjectileSpeed: 68f, Damage: 36, SkillCategory: "DirectDamage"),
            ["T"] = new("Sceptre / Bolt (Basic)", ManaCost: 0, CooldownMs: 0, Delivery: SimSkillDelivery.InstantPoint, Damage: 18, SkillCategory: "DirectDamage"),
        };
        var minionCfg = new MinionSimConfig(
            OwnerCharacterId: "witch_fresh_01",
            OwnerVerified: true,
            EmitMinionSnapshot: true,
            PersistentMinions:
            [
                new("skeletal_warrior", "Skeletal Warrior", "骷髅战士", MinionOriginKind.ItemGranted, Count: 2, HpMax: 160, DamagePerHit: 28, AttackIntervalMs: 850, AttackRange: 42f, SourceItemId: "a1_geonor_sceptre"),
                new("skeletal_sniper", "Skeletal Sniper", "魔侍神射手", MinionOriginKind.PersistentSpirit, Count: 2, HpMax: 140, DamagePerHit: 34, AttackIntervalMs: 800, AttackRange: 46f, SpiritPerUnit: 30),
            ],
            EnemyMinionCleaveDamage: 40,
            EnemyMinionCleaveIntervalMs: 2200,
            PlayerName: "FreshWitch",
            PlayerLevel: 14);

        return new MultiZoneScenarioConfig(
            Name: "WitchAct1FullJourney",
            Seed: seed,
            StartAreaCode: "G1_1",
            PlayerHpMax: 280,
            PlayerManaMax: 180,
            UseProjectileFlight: true,
            ProjectileSpeed: 68f,
            HitRadius: 2.5f,
            SkillBar: skillBar,
            EnableComboPhysics: true,
            EnableMinionPhysics: true,
            MinionConfig: minionCfg,
            Zones:
            [
                new MultiZoneSpec("G1_1", 1, 0xC101u, 140, 140, g140, 26f, 70f,
                    Entities:
                    [
                        new(101, Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Boss/BloatedMiller", 62f, 70f, HpMax: 120, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, IsTargetable: true),
                        new(102, Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition_ClearfellEncampment", 104f, 70f, TargetZoneCode: "G1_town", IsTargetable: true),
                    ],
                    Hazards: Array.Empty<MultiZoneHazardSpec>(),
                    Landmarks: [new("Clearfell Encampment", "Clearfell Encampment", 104f, 70f, 10)]),
                new MultiZoneSpec("G1_town", 1, 0xC102u, 140, 140, g140, 44f, 70f,
                    Entities: [new(110, Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition_Clearfell", 72f, 70f, TargetZoneCode: "G1_2", IsTargetable: true)],
                    Hazards: Array.Empty<MultiZoneHazardSpec>(),
                    Landmarks: [new("Clearfell", "Clearfell", 72f, 70f, 10)]),
                new MultiZoneSpec("G1_2", 5, 0xC103u, 220, 140, g220, 24f, 70f,
                    Entities:
                    [
                        new(201, Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Wolf/Wolf", 52f, 70f, HpMax: 80, Rarity: Poe2Live.Rarity.Normal, IsTargetable: true),
                        new(203, Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Boss/HagWitch_Beira", 96f, 70f, HpMax: 460, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, IsTargetable: true, StrafeSpeed: 6f),
                        new(205, Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition_MudBurrow", 155f, 70f, TargetZoneCode: "G1_3", IsTargetable: true),
                    ],
                    Hazards: [new(701, "Metadata/Effects/Spells/ground_effects/IceExplosion", 96f, 70f, 9f, VisibleAtZoneMs: 650, DetonateAtZoneMs: 1450, FadeAtZoneMs: 1950, Damage: 260, TrackPlayerOnSpawn: true)],
                    Landmarks: [new("Mud Burrow", "Mud Burrow", 155f, 70f, 10)]),
                new MultiZoneSpec("G1_3", 8, 0xC104u, 140, 140, g140, 24f, 70f,
                    Entities:
                    [
                        new(301, Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Boss/MudDevourer", 60f, 70f, HpMax: 360, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, IsTargetable: true, ChaseSpeed: 5f, ContactDamage: 55),
                        new(302, Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition_OghamManor", 115f, 70f, TargetZoneCode: "G1_15", IsTargetable: true),
                    ],
                    Hazards: [new(702, "Metadata/Effects/Spells/ground_effects/SlamTelegraph", 30f, 70f, 9f, VisibleAtZoneMs: 300, DetonateAtZoneMs: 1100, FadeAtZoneMs: 1600, Damage: 260, TrackPlayerOnSpawn: true)],
                    Landmarks: Array.Empty<MultiZoneLandmarkSpec>()),
                new MultiZoneSpec("G1_15", 14, 0xC115u, 140, 140, g140, 24f, 70f,
                    Entities:
                    [
                        new(401, Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Boss/Candlemass_Statue", 92f, 70f, HpMax: 360, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, IsTargetable: true),
                        new(402, Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Boss/CountGeonor", 60f, 70f, HpMax: 420, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, IsTargetable: true, StrafeSpeed: 7f),
                        new(405, Poe2Live.EntityCategory.Npc, "Metadata/NPC/Act1/HoodedMentor", 118f, 70f, IsTargetable: true, HasQuestMarker: true, DialogOptions: ["Continue", "Goodbye"]),
                    ],
                    Hazards: [new(703, "Metadata/Effects/Spells/ground_effects/BloodMoonSlam", 30f, 70f, 10f, VisibleAtZoneMs: 1600, DetonateAtZoneMs: 2400, FadeAtZoneMs: 2900, Damage: 280, TrackPlayerOnSpawn: true)],
                    Landmarks: Array.Empty<MultiZoneLandmarkSpec>()),
            ]);
    }

    private static MultiZoneScenarioConfig BuildMudBurrowSkipScenario()
    {
        var g140 = Act1CombatBenchmark.CreateOpenArena(140, 140);
        return new MultiZoneScenarioConfig(
            Name: "WitchMudBurrowSkipRouteB",
            Seed: 55201,
            StartAreaCode: "G1_2",
            PlayerHpMax: 240,
            PlayerManaMax: 140,
            EnableMinionPhysics: true,
            MinionConfig: new MinionSimConfig("witch_fresh_01", OwnerVerified: true,
                PersistentMinions: [new("skeletal_warrior", "Skeletal Warrior", "骷髅战士", MinionOriginKind.ItemGranted, Count: 2, DamagePerHit: 26, AttackIntervalMs: 800, AttackRange: 40f)]),
            Zones:
            [
                new MultiZoneSpec("G1_2", 6, 0xC201u, 140, 140, g140, 24f, 70f,
                    Entities:
                    [
                        new(201, Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition_MudBurrow", 108f, 44f, TargetZoneCode: "G1_3", IsTargetable: true),
                        new(202, Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition_Grelwood", 108f, 96f, TargetZoneCode: "G1_4", IsTargetable: true),
                    ],
                    Hazards: Array.Empty<MultiZoneHazardSpec>(),
                    Landmarks:
                    [
                        new("Mud Burrow", "Mud Burrow", 108f, 44f, 10),
                        new("The Grelwood", "The Grelwood", 108f, 96f, 10),
                    ]),
                new MultiZoneSpec("G1_3", 6, 0xC202u, 140, 140, g140, 24f, 70f,
                    Entities: Array.Empty<MultiZoneEntitySpec>(), Hazards: Array.Empty<MultiZoneHazardSpec>(), Landmarks: Array.Empty<MultiZoneLandmarkSpec>()),
                new MultiZoneSpec("G1_4", 7, 0xC203u, 140, 140, g140, 24f, 70f,
                    Entities: [new(301, Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition_Act2", 96f, 70f, TargetZoneCode: "G2_1", IsTargetable: true)],
                    Hazards: Array.Empty<MultiZoneHazardSpec>(), Landmarks: Array.Empty<MultiZoneLandmarkSpec>()),
                new MultiZoneSpec("G2_1", 15, 0xC204u, 140, 140, g140, 24f, 70f,
                    Entities: Array.Empty<MultiZoneEntitySpec>(), Hazards: Array.Empty<MultiZoneHazardSpec>(), Landmarks: Array.Empty<MultiZoneLandmarkSpec>()),
            ]);
    }

    private static void WaitEngine(ScriptEngine engine, int timeoutMs)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (engine.IsRunning && Environment.TickCount64 < deadline)
            Thread.Sleep(15);
    }

    private static string CreateTempDir(string tag)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"poe2_witch_{tag}_{Guid.NewGuid():N}");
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
