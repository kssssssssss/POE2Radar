using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using NumVec2 = System.Numerics.Vector2;
using POE2Radar.Core.Combat;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Overlay.Automation;
using POE2Radar.Overlay.Combat;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Modules;
using POE2Radar.Overlay.Scripting;
using POE2Radar.Overlay.Web;

namespace POE2Radar.Overlay.Simulation;

public sealed record ReauditFixCheckResult(
    string Id,
    string Area,
    bool Passed,
    string Summary,
    IReadOnlyDictionary<string, object?> Evidence);

public sealed record ReauditFixReport(
    string Label,
    string GeneratedAtUtc,
    bool AllPassed,
    int PassedCount,
    int TotalCount,
    IReadOnlyList<ReauditFixCheckResult> Checks);

/// <summary>
/// Incremental verification suite for all five findings in POE2Radar-Combat-Reaudit.md
/// and Gemini-POE2Radar-Combat-Fixes.md.
/// </summary>
public static class CombatReauditFixSuite
{
    public static ReauditFixReport RunAll(string label, string? repoRoot = null)
    {
        var root = repoRoot ?? ResolveRepoRoot();
        var checks = new List<ReauditFixCheckResult>
        {
            CheckFix1_SkillMatrixAndUnknownGuard(),
            CheckFix1_StaleAndConflictSkillBar(),
            CheckFix2_PluginCooldownAndInvalidTarget(),
            CheckFix2_BundledDeadeyePluginContextContract(),
            CheckFix3_ConfigPersistenceRestartAndModes(),
            CheckFix3_LegacyMigrationAndCorruptFileHonesty(),
            CheckFix4_ClosedLoopFeedbackAndWallBlockedDodge(),
            CheckFix4_PerHazardDedupAndCrossZoneIdReuse(),
            CheckMillerForecast("CHARGE", expectedHazard: "BossForecast:charge"),
            CheckMillerForecast("SLAM", stepX: 0f, slamElapsed: 600, expectedHazard: "SwollenMillerSlam:estimated"),
            CheckMillerForecast("EARLY", stepX: 0f, slamElapsed: 40),
            CheckMillerForecast("RECOVERY", stepX: 0f, slamElapsed: 950),
            CheckMillerForecast("PARALLEL", offsetY: 12f),
            CheckMillerForecast("STATIONARY", stepX: 0f),
            CheckMillerForecast("UNFOCUSED", loseFocus: true),
            CheckMillerForecast("DISABLED", dodgeHazards: false),
            CheckMillerForecast("GROUND-FIRST", groundWarning: true, expectedHazard: "IceExplosion#701"),
            CheckBossMoveScriptApi(),
            CheckFix5_LethalStaticControlDies(),
            CheckFix5_Act1LethalMultiZone3ModesAndWeb(root),
            CheckFix5_Candlemass3StatesAndDeterminism3x(root),
            CheckFix5_OtherCampaignScriptsRealCombatSmoke(root),
        };
        checks.AddRange(BossMoveChecks.Run(new StrictCombatSimulator(CreateSimpleBossScenario()).GetSnapshot()));

        var passed = checks.Count(c => c.Passed);
        return new ReauditFixReport(
            Label: label,
            GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
            AllPassed: passed == checks.Count,
            PassedCount: passed,
            TotalCount: checks.Count,
            Checks: checks);
    }

    private static StrictScenarioConfig CreateC8Seed802(bool useFlight, bool hideSkillBar, int staleMs = 0) => new(
        Name: $"C8_S802_{(useFlight ? "Proj" : "Inst")}_{(hideSkillBar ? "Hidden" : "Declared")}",
        AreaCode: "G1_15",
        AreaHash: 0xC802,
        Seed: 802,
        GridWidth: 140,
        GridHeight: 140,
        Walkable: Act1CombatBenchmark.CreateOpenArena(),
        SpawnX: 60f,
        SpawnY: 70f,
        PlayerHpMax: 240,
        PlayerManaStart: 160,
        PlayerManaMax: 160,
        Enemies:
        [
            new StrictEnemySpec(1802, "Metadata/Monsters/Boss/CountGeonor", 88f, 70f, 360, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, StrafeSpeed: 15f),
            new StrictEnemySpec(1803, "Metadata/Monsters/Wolf/Wolf", 88f, 82f, 120, IsBoss: false, Rarity: Poe2Live.Rarity.Normal, StrafeSpeed: -14f),
        ],
        Hazards: Array.Empty<StrictHazardSpec>(),
        UseProjectileFlight: useFlight,
        ProjectileSpeed: 68f,
        HitRadius: 2.3f,
        BudgetMs: 9000,
        HideSkillBarFromStrategy: hideSkillBar,
        SkillBarStaleAgeMs: staleMs);

    private static (StrictSimulationMetrics Metrics, IReadOnlyList<CombatDecisionTrace> Traces) RunC8Case(
        StrictScenarioConfig cfg,
        bool manualDeadeye,
        SkillDeliveryKind? overrideDelivery = null,
        float overrideProjSpeed = 0f)
    {
        var dir = CreateTempDir("f1");
        try
        {
            var hub = CombatConfigHub.CreateIsolated(Path.Combine(dir, "hub"));
            if (manualDeadeye)
            {
                if (overrideDelivery.HasValue)
                {
                    var p = hub.Profiles.Get("deadeye_ranged_kite")!;
                    foreach (var r in p.Rotation)
                    {
                        r.DeliveryKind = overrideDelivery.Value;
                        r.ProjectileSpeed = overrideProjSpeed;
                    }
                    hub.Profiles.Save(p);
                }
                hub.SetManualProfile("deadeye_ranged_kite");
            }

            var sim = new StrictCombatSimulator(cfg);
            var storage = new ScriptStorage(Path.Combine(dir, "scripts"));
            var js = overrideDelivery == SkillDeliveryKind.InstantPoint && !manualDeadeye
                ? """
                  combat.configure({
                    profileName: "trusted_instant_cold",
                    preferredMinRange: 16,
                    preferredMaxRange: 42,
                    rotation: [
                      { name: "Arc", key: "RMB", role: "clear", cooldownMs: 0, minManaPct: 5, maxRange: 44, holdMs: 85, priority: 80, deliveryKind: "InstantPoint" },
                      { name: "Bolt", key: "T", role: "basic", cooldownMs: 0, minManaPct: 0, maxRange: 44, holdMs: 80, priority: 20, deliveryKind: "InstantPoint" }
                    ]
                  });
                  combat.fightBoss("Geonor", { timeoutMs: 9000, autoResurrect: false });
                  """
                : """
                  build.applyRecommendedCombat();
                  combat.fightBoss("Geonor", { timeoutMs: 9000, autoResurrect: false });
                  """;

            storage.Save("f1_c8.js", js);
            using var eng = new ScriptEngine(sim, storage, combatHub: hub);
            eng.RunFile("f1_c8.js", dryRun: false);
            WaitEngine(eng, 10000);
            return (sim.BuildMetrics(), eng.LastCombatTraces);
        }
        finally { SafeDelete(dir); }
    }

    private static ReauditFixCheckResult CheckFix1_SkillMatrixAndUnknownGuard()
    {
        // All 8 reaudit combinations + 2 trusted-instant-hidden controls
        var (coldInstDecl, _) = RunC8Case(CreateC8Seed802(useFlight: false, hideSkillBar: false), manualDeadeye: false);
        var (manInstDecl, _) = RunC8Case(CreateC8Seed802(useFlight: false, hideSkillBar: false), manualDeadeye: true);
        var (coldInstHidden, coldInstHiddenTraces) = RunC8Case(CreateC8Seed802(useFlight: false, hideSkillBar: true), manualDeadeye: false);
        var (manInstHidden, manInstHiddenTraces) = RunC8Case(CreateC8Seed802(useFlight: false, hideSkillBar: true), manualDeadeye: true);

        var (coldProjDecl, _) = RunC8Case(CreateC8Seed802(useFlight: true, hideSkillBar: false), manualDeadeye: false);
        var (manProjDecl, _) = RunC8Case(CreateC8Seed802(useFlight: true, hideSkillBar: false), manualDeadeye: true);
        var (coldProjHidden, _) = RunC8Case(CreateC8Seed802(useFlight: true, hideSkillBar: true), manualDeadeye: false);
        var (manProjHidden, _) = RunC8Case(CreateC8Seed802(useFlight: true, hideSkillBar: true), manualDeadeye: true);

        // Trusted instant config with hidden declared bar (both cold & manual)
        var (coldTrustedInst, coldTrustedTraces) = RunC8Case(CreateC8Seed802(useFlight: false, hideSkillBar: true), manualDeadeye: false, SkillDeliveryKind.InstantPoint, 0f);
        var (manTrustedInst, manTrustedTraces) = RunC8Case(CreateC8Seed802(useFlight: false, hideSkillBar: true), manualDeadeye: true, SkillDeliveryKind.InstantPoint, 0f);

        static bool HasZeroWrongLead(IReadOnlyList<CombatDecisionTrace> tr)
            => tr.Where(t => t.ChosenKind == CombatDecisionKind.Attack).All(t => t.ChosenReason.Contains("lead=0.00s", StringComparison.Ordinal));

        var declaredInstantOk = coldInstDecl.TargetBossKilled && coldInstDecl.Misses == 0
            && manInstDecl.TargetBossKilled && manInstDecl.Misses == 0;
        var hiddenUnknownInstantNoFalseLead = coldInstHidden.TargetBossKilled && coldInstHidden.Misses == 0 && HasZeroWrongLead(coldInstHiddenTraces)
            && manInstHidden.TargetBossKilled && manInstHidden.Misses == 0 && HasZeroWrongLead(manInstHiddenTraces);
        var trustedInstantHiddenOk = coldTrustedInst.TargetBossKilled && coldTrustedInst.Misses == 0 && HasZeroWrongLead(coldTrustedTraces)
            && manTrustedInst.TargetBossKilled && manTrustedInst.Misses == 0 && HasZeroWrongLead(manTrustedTraces);
        var declaredProjOk = coldProjDecl.TargetBossKilled && coldProjDecl.HitsDamaged * 100.0 / Math.Max(1, coldProjDecl.AttackAttempts) >= 65.0
            && manProjDecl.TargetBossKilled && manProjDecl.HitsDamaged * 100.0 / Math.Max(1, manProjDecl.AttackAttempts) >= 65.0;

        var ok = declaredInstantOk && hiddenUnknownInstantNoFalseLead && trustedInstantHiddenOk && declaredProjOk;
        var summary = $"InstDecl=({coldInstDecl.HitsDamaged}/{coldInstDecl.AttackAttempts},{manInstDecl.HitsDamaged}/{manInstDecl.AttackAttempts}) " +
            $"InstHiddenUnknown=({coldInstHidden.HitsDamaged}/{coldInstHidden.AttackAttempts},{manInstHidden.HitsDamaged}/{manInstHidden.AttackAttempts}) " +
            $"InstHiddenTrusted=({coldTrustedInst.HitsDamaged}/{coldTrustedInst.AttackAttempts},{manTrustedInst.HitsDamaged}/{manTrustedInst.AttackAttempts}) " +
            $"ProjDecl=({coldProjDecl.HitsDamaged}/{coldProjDecl.AttackAttempts},{manProjDecl.HitsDamaged}/{manProjDecl.AttackAttempts}) " +
            $"ProjHiddenUnknown=({coldProjHidden.HitsDamaged}/{coldProjHidden.AttackAttempts},{manProjHidden.HitsDamaged}/{manProjHidden.AttackAttempts})";

        return new("F1-SKILL-MATRIX", "Fix1-SkillEvidence", ok, summary, new Dictionary<string, object?>
        {
            ["coldInstDecl"] = $"{coldInstDecl.HitsDamaged}/{coldInstDecl.AttackAttempts} miss={coldInstDecl.Misses} killed={coldInstDecl.TargetBossKilled}",
            ["manInstDecl"] = $"{manInstDecl.HitsDamaged}/{manInstDecl.AttackAttempts} miss={manInstDecl.Misses} killed={manInstDecl.TargetBossKilled}",
            ["coldInstHiddenUnknown"] = $"{coldInstHidden.HitsDamaged}/{coldInstHidden.AttackAttempts} miss={coldInstHidden.Misses} killed={coldInstHidden.TargetBossKilled} inFlight={coldInstHidden.InFlightUnresolved}",
            ["manInstHiddenUnknown"] = $"{manInstHidden.HitsDamaged}/{manInstHidden.AttackAttempts} miss={manInstHidden.Misses} killed={manInstHidden.TargetBossKilled} inFlight={manInstHidden.InFlightUnresolved}",
            ["coldTrustedInstHidden"] = $"{coldTrustedInst.HitsDamaged}/{coldTrustedInst.AttackAttempts} miss={coldTrustedInst.Misses} killed={coldTrustedInst.TargetBossKilled}",
            ["manTrustedInstHidden"] = $"{manTrustedInst.HitsDamaged}/{manTrustedInst.AttackAttempts} miss={manTrustedInst.Misses} killed={manTrustedInst.TargetBossKilled}",
            ["coldProjDecl"] = $"{coldProjDecl.HitsDamaged}/{coldProjDecl.AttackAttempts} miss={coldProjDecl.Misses} inFlight={coldProjDecl.InFlightUnresolved} killed={coldProjDecl.TargetBossKilled}",
            ["manProjDecl"] = $"{manProjDecl.HitsDamaged}/{manProjDecl.AttackAttempts} miss={manProjDecl.Misses} inFlight={manProjDecl.InFlightUnresolved} killed={manProjDecl.TargetBossKilled}",
            ["coldProjHiddenUnknown"] = $"{coldProjHidden.HitsDamaged}/{coldProjHidden.AttackAttempts} miss={coldProjHidden.Misses} inFlight={coldProjHidden.InFlightUnresolved} killed={coldProjHidden.TargetBossKilled}",
            ["manProjHiddenUnknown"] = $"{manProjHidden.HitsDamaged}/{manProjHidden.AttackAttempts} miss={manProjHidden.Misses} inFlight={manProjHidden.InFlightUnresolved} killed={manProjHidden.TargetBossKilled}",
        });
    }

    private static ReauditFixCheckResult CheckFix1_StaleAndConflictSkillBar()
    {
        // 1) Stale skill bar (> 5000ms old) on instant target -> zero wrong lead
        var (staleInstMetrics, staleInstTraces) = RunC8Case(CreateC8Seed802(useFlight: false, hideSkillBar: false, staleMs: 12000), manualDeadeye: true);
        var staleInstOk = staleInstMetrics.TargetBossKilled && staleInstMetrics.Misses == 0
            && staleInstTraces.Where(t => t.ChosenKind == CombatDecisionKind.Attack).All(t => t.ChosenReason.Contains("lead=0.00s", StringComparison.Ordinal));

        // 2) Stale skill bar (> 5000ms old) on projectile target MUST also degrade to Unknown/Stale (lead=0.00s, never silently trust stale 68 speed!)
        var (staleProjMetrics, staleProjTraces) = RunC8Case(CreateC8Seed802(useFlight: true, hideSkillBar: false, staleMs: 12000), manualDeadeye: true);
        var staleProjBadTrace = staleProjTraces.FirstOrDefault(t => t.ChosenKind == CombatDecisionKind.Attack && !t.ChosenReason.Contains("lead=0.00s", StringComparison.Ordinal));
        var staleProjAtkCount = staleProjTraces.Count(t => t.ChosenKind == CombatDecisionKind.Attack);
        var staleProjZeroLead = staleProjAtkCount > 0 && staleProjBadTrace is null;

        var ok = staleInstOk && staleProjZeroLead;
        return new("F1-STALE", "Fix1-StaleSkillBar", ok,
            $"Stale12s instant={staleInstMetrics.HitsDamaged}/{staleInstMetrics.AttackAttempts}(miss={staleInstMetrics.Misses}), staleProjZeroLead={staleProjZeroLead}(hits={staleProjMetrics.HitsDamaged}/{staleProjMetrics.AttackAttempts},atkTr={staleProjAtkCount},bad={staleProjBadTrace?.ChosenReason ?? "none"})",
            new Dictionary<string, object?>
            {
                ["instHits"] = staleInstMetrics.HitsDamaged,
                ["instAttempts"] = staleInstMetrics.AttackAttempts,
                ["instMisses"] = staleInstMetrics.Misses,
                ["staleProjZeroLead"] = staleProjZeroLead,
                ["staleProjHits"] = staleProjMetrics.HitsDamaged,
            });
    }

    private static ReauditFixCheckResult CheckFix2_PluginCooldownAndInvalidTarget()
    {
        var dir = CreateTempDir("f2");
        try
        {
            var hub = CombatConfigHub.CreateIsolated(Path.Combine(dir, "hub"));
            var prof = hub.Profiles.Get("deadeye_ranged_kite")!;
            // Ensure W has 4000ms cooldown
            var wRule = prof.Rotation.FirstOrDefault(r => r.Key.Equals("W", StringComparison.OrdinalIgnoreCase));
            if (wRule is null)
                prof.Rotation.Add(new CombatSkillRule { Name = "FrostBomb", Key = "W", Role = "combo", CooldownMs = 4000, MinManaPct = 8, MaxRange = 44, Priority = 85 });
            else
                wRule.CooldownMs = 4000;
            hub.Profiles.Save(prof);
            hub.SetManualProfile("deadeye_ranged_kite");

            const string cdPlugin = "f2_cd_probe.plugin.js";
            hub.Plugins.Save(cdPlugin, """
                const PLUGIN_META = { name: "CD Probe", nameZh: "冷却探针", author: "QA", archetype: "RangedKite" };
                function onDecide(ctx) {
                  if (ctx.primaryTarget) return { action: "attack", key: "W", targetId: ctx.primaryTarget.id, reason: "probe_w_cd" };
                  return null;
                }
                """);
            hub.SetManualPlugin(cdPlugin);

            var cfg = new StrictScenarioConfig(
                Name: "F2_PluginCD", AreaCode: "G1_2", AreaHash: 0xF201, Seed: 201,
                GridWidth: 120, GridHeight: 120, Walkable: Act1CombatBenchmark.CreateOpenArena(120, 120),
                SpawnX: 50f, SpawnY: 50f, PlayerHpMax: 200, PlayerManaStart: 120, PlayerManaMax: 120,
                Enemies: [new StrictEnemySpec(501, "Metadata/Monsters/Boss/HagWitch_Beira", 76f, 50f, 9999, IsBoss: true, Rarity: Poe2Live.Rarity.Unique)],
                Hazards: Array.Empty<StrictHazardSpec>());

            var sim = new StrictCombatSimulator(cfg);
            using var arbiter = new InputArbiter(sim.Input, sim.Clock, maxActionsPerSecond: 100);
            var svc = new UnifiedCombatService(hub, sim.Clock);
            var session = new CombatSessionState(1, sim.Clock);
            var wm = new WorldModel(sim.Clock);
            var spec = new CombatEngagementSpec("f2_test", true, TargetPattern: "Beira", DodgeHazards: false);

            // 1) Propose W at t=0, 135, 270 -> ONLY t=0 may dispatch W! At t=4100 W may dispatch again!
            CombatTickOutcome TickAt(int advanceMs)
            {
                if (advanceMs > 0) sim.AdvanceTime(advanceMs);
                var s = sim.GetSnapshot();
                wm.Update(new WorldFrameInput(true, new AreaIdentity("G1_2", 0xF201), 4, s.PlayerGrid, s.Vitals, s.Entities, s.Landmarks, s.Terrain, s.NpcDialog, s.Quests, s.ResurrectDialog));
                return svc.EvaluateSingleTick(s, wm, arbiter, spec, session, sim, false, true, CancellationToken.None);
            }

            var t0 = TickAt(0);
            var t135 = TickAt(55); // total ~135ms including 80ms hold
            var t270 = TickAt(55); // total ~270ms
            var t4200 = TickAt(4050);

            var wAt0 = t0.CastAccepted && t0.Trace.ChosenKey == "W" && t0.Trace.ChosenReason.Contains("probe_w_cd", StringComparison.Ordinal);
            var wBlockedAt135 = !(t135.Trace.ChosenKey == "W" && t135.Trace.ChosenReason.Contains("probe_w_cd", StringComparison.Ordinal));
            var wBlockedAt270 = !(t270.Trace.ChosenKey == "W" && t270.Trace.ChosenReason.Contains("probe_w_cd", StringComparison.Ordinal));
            var wAllowedAfterCd = t4200.CastAccepted && t4200.Trace.ChosenKey == "W" && t4200.Trace.ChosenReason.Contains("probe_w_cd", StringComparison.Ordinal);

            // 2) First dispatch rejected by InputArbiter must NOT burn 4000ms cooldown!
            var sessionRej = new CombatSessionState(2, sim.Clock);
            using var rejArbiter = new InputArbiter(sim.Input, sim.Clock, isUserYielding: _ => true);
            var snapNow = sim.GetSnapshot();
            wm.Update(new WorldFrameInput(true, new AreaIdentity("G1_2", 0xF201), 4, snapNow.PlayerGrid, snapNow.Vitals, snapNow.Entities, snapNow.Landmarks, snapNow.Terrain, snapNow.NpcDialog, snapNow.Quests, snapNow.ResurrectDialog));
            var tRej = svc.EvaluateSingleTick(snapNow, wm, rejArbiter, spec, sessionRej, sim, false, true, CancellationToken.None);
            var noCdBurnOnReject = !sessionRej.SkillLastUsedUtc.ContainsKey("W");

            // 3) Explicit nonexistent targetId 982141 MUST be rejected and NEVER hit 501 as a plugin action!
            const string badTargetPlug = "f2_bad_target.plugin.js";
            hub.Plugins.Save(badTargetPlug, """
                const PLUGIN_META = { name: "Bad Target", nameZh: "非法目标探针", author: "QA", archetype: "RangedKite" };
                function onDecide(ctx) {
                  return { action: "attack", key: "W", targetId: 982141, reason: "bad_target_982141" };
                }
                """);
            hub.SetManualPlugin(badTargetPlug);
            var sessionBad = new CombatSessionState(3, sim.Clock);
            var tBad = svc.EvaluateSingleTick(snapNow, wm, arbiter, spec, sessionBad, sim, false, true, CancellationToken.None);
            var pluginRejectedBadTarget = !tBad.Trace.ChosenReason.Contains("bad_target_982141", StringComparison.Ordinal)
                && tBad.Trace.Candidates.Any(c => c.Bucket == "Plugin" && !c.Selected && c.RejectReason.Contains("982141", StringComparison.Ordinal));

            var ok = wAt0 && wBlockedAt135 && wBlockedAt270 && wAllowedAfterCd && noCdBurnOnReject && pluginRejectedBadTarget;
            return new("F2-PLUGIN-GUARD", "Fix2-PluginValidation", ok,
                $"W@0={wAt0} Block@135={wBlockedAt135} Block@270={wBlockedAt270} W@4200={wAllowedAfterCd} NoCdOnReject={noCdBurnOnReject} Reject982141={pluginRejectedBadTarget}",
                new Dictionary<string, object?>
                {
                    ["t0Reason"] = t0.Trace.ChosenReason,
                    ["t135Reason"] = t135.Trace.ChosenReason,
                    ["t270Reason"] = t270.Trace.ChosenReason,
                    ["t4200Reason"] = t4200.Trace.ChosenReason,
                    ["tBadReason"] = tBad.Trace.ChosenReason,
                    ["tBadPluginCandidate"] = tBad.Trace.Candidates.FirstOrDefault(c => c.Bucket == "Plugin")?.RejectReason ?? "none",
                });
        }
        finally { SafeDelete(dir); }
    }

    private static ReauditFixCheckResult CheckFix2_BundledDeadeyePluginContextContract()
    {
        var dir = CreateTempDir("f2_bundled");
        try
        {
            var hub = CombatConfigHub.CreateIsolated(Path.Combine(dir, "hub"));
            hub.SetManualProfile("deadeye_ranged_kite");
            hub.SetManualPlugin("deadeye_safe_kite.plugin.js");

            var cfg = new StrictScenarioConfig(
                Name: "F2_BundledDeadeye", AreaCode: "G1_2", AreaHash: 0xF202, Seed: 202,
                GridWidth: 120, GridHeight: 120, Walkable: Act1CombatBenchmark.CreateOpenArena(120, 120),
                SpawnX: 50f, SpawnY: 50f, PlayerHpMax: 200, PlayerManaStart: 120, PlayerManaMax: 120,
                Enemies: [new StrictEnemySpec(502, "Metadata/Monsters/Boss/HagWitch_Beira", 78f, 50f, 500, IsBoss: true, Rarity: Poe2Live.Rarity.Unique)],
                Hazards: Array.Empty<StrictHazardSpec>());

            var sim = new StrictCombatSimulator(cfg);
            using var arbiter = new InputArbiter(sim.Input, sim.Clock, maxActionsPerSecond: 100);
            var svc = new UnifiedCombatService(hub, sim.Clock);
            var session = new CombatSessionState(10, sim.Clock);
            var wm = new WorldModel(sim.Clock);
            var spec = new CombatEngagementSpec("f2_bundled", true, TargetPattern: "Beira", DodgeHazards: false);

            var s1 = sim.GetSnapshot();
            wm.Update(new WorldFrameInput(true, new AreaIdentity("G1_2", 0xF202), 4, s1.PlayerGrid, s1.Vitals, s1.Entities, s1.Landmarks, s1.Terrain, s1.NpcDialog, s1.Quests, s1.ResurrectDialog));
            var tick1 = svc.EvaluateSingleTick(s1, wm, arbiter, spec, session, sim, false, true, CancellationToken.None);

            // Second tick immediately while Q is on cooldown (2400ms): deadeye_safe_kite.plugin.js must see canCastQ=false and choose RMB (plugin_ranged_la)!
            sim.AdvanceTime(50);
            var s2 = sim.GetSnapshot();
            wm.Update(new WorldFrameInput(true, new AreaIdentity("G1_2", 0xF202), 4, s2.PlayerGrid, s2.Vitals, s2.Entities, s2.Landmarks, s2.Terrain, s2.NpcDialog, s2.Quests, s2.ResurrectDialog));
            var tick2 = svc.EvaluateSingleTick(s2, wm, arbiter, spec, session, sim, false, true, CancellationToken.None);

            var qFirst = tick1.CastAccepted && tick1.Trace.ChosenKey == "Q" && tick1.Trace.ChosenReason.Contains("plugin_boss_rod", StringComparison.Ordinal);
            var rmbSecond = tick2.CastAccepted && tick2.Trace.ChosenKey == "RMB" && tick2.Trace.ChosenReason.Contains("plugin_ranged_la", StringComparison.Ordinal);
            var ok = qFirst && rmbSecond;
            return new("F2-BUNDLED-CTX", "Fix2-DeadeyePluginContract", ok,
                $"Tick1(canCastQ=true)={tick1.Trace.ChosenKey}:{tick1.Trace.ChosenReason} | Tick2(canCastQ=false)={tick2.Trace.ChosenKey}:{tick2.Trace.ChosenReason}",
                new Dictionary<string, object?> { ["tick1"] = tick1.Trace.ChosenReason, ["tick2"] = tick2.Trace.ChosenReason });
        }
        finally { SafeDelete(dir); }
    }

    private static ReauditFixCheckResult CheckFix3_ConfigPersistenceRestartAndModes()
    {
        var dir = CreateTempDir("f3_restart");
        try
        {
            var hubDir = Path.Combine(dir, "hub");
            string beforeProfile, beforePlugin, beforeFirstReason;
            // Host #1: Lock ManualLocked profile + plugin, run encounter
            {
                var hub1 = CombatConfigHub.CreateIsolated(hubDir);
                hub1.SetManualProfile("deadeye_ranged_kite");
                hub1.SetManualPlugin("deadeye_safe_kite.plugin.js");
                var p1 = hub1.ResolveActiveProfile(out _, out var src1);
                beforeProfile = p1.Id;
                beforePlugin = p1.CustomPluginName;

                var sim1 = new StrictCombatSimulator(CreateSimpleBossScenario());
                var st1 = new ScriptStorage(Path.Combine(dir, "s1"));
                st1.Save("r1.js", "build.applyRecommendedCombat(); combat.fightBoss('Beira', { timeoutMs: 2500, autoResurrect: false });");
                using var eng1 = new ScriptEngine(sim1, st1, combatHub: hub1);
                eng1.RunFile("r1.js", dryRun: false);
                WaitEngine(eng1, 4000);
                beforeFirstReason = eng1.LastCombatTraces.FirstOrDefault(t => t.ChosenKind == CombatDecisionKind.Attack)?.ChosenReason ?? "none";
            }

            // Host #2 (BRAND NEW INSTANCE after host restart!): MUST preserve ManualLocked profile, plugin, AND identical first decision even after build.applyRecommendedCombat()!
            var hub2 = CombatConfigHub.CreateIsolated(hubDir);
            var p2 = hub2.ResolveActiveProfile(out _, out var src2);
            var sim2 = new StrictCombatSimulator(CreateSimpleBossScenario());
            var st2 = new ScriptStorage(Path.Combine(dir, "s2"));
            st2.Save("r2.js", "build.applyRecommendedCombat(); combat.fightBoss('Beira', { timeoutMs: 2500, autoResurrect: false });");
            using var eng2 = new ScriptEngine(sim2, st2, combatHub: hub2);
            eng2.RunFile("r2.js", dryRun: false);
            WaitEngine(eng2, 4000);
            var afterFirstReason = eng2.LastCombatTraces.FirstOrDefault(t => t.ChosenKind == CombatDecisionKind.Attack)?.ChosenReason ?? "none";
            var afterSource = eng2.LastCombatTraces.FirstOrDefault()?.BindingSource ?? CombatConfigSource.DefaultFallback;

            // Cancel plugin -> restart Host #3 -> plugin MUST remain cleared (never auto-enabled!)
            hub2.SetManualPlugin("");
            var hub3 = CombatConfigHub.CreateIsolated(hubDir);
            var p3 = hub3.ResolveActiveProfile(out _, out _);
            var pluginClearedPersisted = string.IsNullOrEmpty(p3.CustomPluginName);

            // Web API save (switch class to warrior_melee_slam + AutoRecommend toggle) -> destroy host -> recreate new host & verify persisted!
            bool webRestartOk;
            {
                int port;
                using (var probe = new TcpListener(IPAddress.Loopback, 0)) { probe.Start(); port = ((IPEndPoint)probe.LocalEndpoint).Port; }
                var settings = RadarSettings.Load(Path.Combine(dir, "w_settings.json"));
                using (var api1 = new ApiServer(() => RadarState.Empty, new WatchedEntities(Path.Combine(dir, "w_w.json")),
                    settings, new PathingTargets(Path.Combine(dir, "w_p.json")), new AutoRuleEngine(Path.Combine(dir, "w_r.json")),
                    port: port, combatProfiles: hub3.Profiles, combatPlugins: hub3.Plugins, combatHub: hub3))
                {
                    api1.Start();
                    using var http = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}") };
                    var rAct = http.PostAsync("/api/combat/profiles/active", new StringContent("{\"id\":\"warrior_melee_slam\"}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
                    var rMode = http.PostAsync("/api/combat/mode", new StringContent("{\"mode\":\"AutoRecommend\"}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
                    webRestartOk = rAct.IsSuccessStatusCode && rMode.IsSuccessStatusCode;
                }
                // Recreate brand new hub & ApiServer after destruction!
                var hub4 = CombatConfigHub.CreateIsolated(hubDir);
                webRestartOk = webRestartOk
                    && hub4.Profiles.ActiveId == "warrior_melee_slam"
                    && hub4.Mode == CombatConfigMode.AutoRecommend
                    && string.IsNullOrEmpty(hub4.ActivePluginName);
            }

            var ok = src2 == CombatConfigSource.ManualOverride
                && afterSource == CombatConfigSource.ManualOverride
                && p2.Id == beforeProfile
                && p2.CustomPluginName == beforePlugin
                && beforeFirstReason == afterFirstReason
                && pluginClearedPersisted
                && webRestartOk;

            return new("F3-RESTART", "Fix3-RestartConsistency", ok,
                $"Before=({beforeProfile},{beforePlugin},{beforeFirstReason}) AfterRestart=({p2.Id},{p2.CustomPluginName},{afterFirstReason},src={src2}) ClearedPlugPersisted={pluginClearedPersisted} WebRestartClassAndMode={webRestartOk}",
                new Dictionary<string, object?>
                {
                    ["beforeFirst"] = beforeFirstReason,
                    ["afterFirst"] = afterFirstReason,
                    ["afterSource"] = src2.ToString(),
                    ["pluginClearedPersisted"] = pluginClearedPersisted,
                    ["webRestartClassAndModeOk"] = webRestartOk,
                });
        }
        finally { SafeDelete(dir); }
    }

    private static ReauditFixCheckResult CheckFix3_LegacyMigrationAndCorruptFileHonesty()
    {
        var dir = CreateTempDir("f3_mig");
        try
        {
            // 1) Legacy _active.json with only {"activeId":"sorceress_spell_kite"}
            var legDir = Path.Combine(dir, "legacy");
            Directory.CreateDirectory(Path.Combine(legDir, "combat_profiles"));
            File.WriteAllText(Path.Combine(legDir, "combat_profiles", "_active.json"), "{\"activeId\":\"sorceress_spell_kite\"}", Encoding.UTF8);
            var hubLeg = CombatConfigHub.CreateIsolated(legDir);
            var legProf = hubLeg.ResolveActiveProfile(out _, out var legSrc);
            var legacyOk = legProf.Id == "sorceress_spell_kite" && string.IsNullOrEmpty(legProf.CustomPluginName);

            // 2) Corrupt _active.json must NOT overwrite original corrupt file and must report fallback reason
            var corDir = Path.Combine(dir, "corrupt");
            Directory.CreateDirectory(Path.Combine(corDir, "combat_profiles"));
            var corFile = Path.Combine(corDir, "combat_profiles", "_active.json");
            const string brokenRaw = "{ broken_json_never_overwrite !!!";
            File.WriteAllText(corFile, brokenRaw, Encoding.UTF8);
            var hubCor = CombatConfigHub.CreateIsolated(corDir);
            var rawStillIntact = File.ReadAllText(corFile, Encoding.UTF8) == brokenRaw;
            var hasFallbackNote = !string.IsNullOrWhiteSpace(hubCor.Profiles.LastLoadDiagnostic);

            var ok = legacyOk && rawStillIntact && hasFallbackNote;
            return new("F3-LEGACY-CORRUPT", "Fix3-LegacyAndCorruptConfig", ok,
                $"LegacyId={legProf.Id}(src={legSrc}), CorruptIntact={rawStillIntact}, FallbackDiag='{hubCor.Profiles.LastLoadDiagnostic}'",
                new Dictionary<string, object?> { ["legacyId"] = legProf.Id, ["corruptIntact"] = rawStillIntact, ["diag"] = hubCor.Profiles.LastLoadDiagnostic });
        }
        finally { SafeDelete(dir); }
    }

    private static ReauditFixCheckResult CheckFix4_ClosedLoopFeedbackAndWallBlockedDodge()
    {
        var dir = CreateTempDir("f4_feedback");
        try
        {
            var hub = CombatConfigHub.CreateIsolated(Path.Combine(dir, "hub"));

            // 1) Closed-loop SubsequentEvidence + real SnapshotAgeMs on normal fight
            var sim1 = new StrictCombatSimulator(CreateSimpleBossScenario());
            var st1 = new ScriptStorage(Path.Combine(dir, "s1"));
            st1.Save("f4_ev.js", "build.applyRecommendedCombat(); combat.fightBoss('Beira', { timeoutMs: 5000, autoResurrect: false });");
            using var eng1 = new ScriptEngine(sim1, st1, combatHub: hub);
            eng1.RunFile("f4_ev.js", dryRun: false);
            WaitEngine(eng1, 6000);
            var traces = eng1.LastCombatTraces;
            var hasEvidence = traces.Any(t => !string.IsNullOrWhiteSpace(t.SubsequentEvidence));

            // 2) Delayed snapshot age must reflect real SnapshotAgeMs (>= 100ms, NOT hardcoded 0!)
            var delayedCfg = CreateSimpleBossScenario() with { SnapshotDelayMs = 120 };
            var simDelay = new StrictCombatSimulator(delayedCfg);
            simDelay.AdvanceTime(250);
            var dSnap = simDelay.GetSnapshot();
            var wm = new WorldModel(simDelay.Clock);
            wm.Update(new WorldFrameInput(true, new AreaIdentity("G1_2", 0xF301), 4, dSnap.PlayerGrid, dSnap.Vitals, dSnap.Entities, dSnap.Landmarks, dSnap.Terrain, dSnap.NpcDialog, dSnap.Quests, dSnap.ResurrectDialog));
            using var arb = new InputArbiter(simDelay.Input, simDelay.Clock);
            var svc = new UnifiedCombatService(hub, simDelay.Clock);
            var tickDelay = svc.EvaluateSingleTick(dSnap, wm, arb, new CombatEngagementSpec("f4_age", true, TargetPattern: "Beira"), new CombatSessionState(5, simDelay.Clock), simDelay, false, true, CancellationToken.None);
            var ageAccurate = tickDelay.Trace.SnapshotAgeMs >= 100;

            // 3) Dispatched dodge where player moves yet STILL gets hit by hazard -> MUST count Dispatched>=1, FailedHit>=1, Confirmed==0, and NEVER print "成功躲避"!
            // Open arena with radius 14 hazard detonating at 150ms: PlanHazardEscape dispatches a ~10-cell dodge roll, player displaces, yet still lands inside radius 14 when it detonates!
            var hitCfg = new StrictScenarioConfig(
                Name: "F4_DispatchedDodgeStillHit", AreaCode: "G1_2", AreaHash: 0xF402, Seed: 402,
                GridWidth: 120, GridHeight: 120, Walkable: Act1CombatBenchmark.CreateOpenArena(120, 120),
                SpawnX: 60f, SpawnY: 60f, PlayerHpMax: 250, PlayerManaStart: 120, PlayerManaMax: 120,
                Enemies: [new StrictEnemySpec(601, "Metadata/Monsters/Boss/HagWitch_Beira", 84f, 60f, 300, IsBoss: true, Rarity: Poe2Live.Rarity.Unique)],
                Hazards: [new StrictHazardSpec(701, "Metadata/Effects/Spells/ground_effects/IceExplosion", 60f, 60f, 14f, VisibleAtMs: 0, DetonateAtMs: 150, FadeAtMs: 400, Damage: 120)]);
            var simHit = new StrictCombatSimulator(hitCfg);
            var stHit = new ScriptStorage(Path.Combine(dir, "s_hit"));
            stHit.Save("f4_hit.js", """
                const fr = combat.fightBoss('Beira', { timeoutMs: 700, autoResurrect: false });
                script.set('dodged', fr && fr.report ? fr.report.hazardsDodged : -1);
                script.set('dispatched', fr ? fr.hazardsDodgeDispatched : -1);
                script.set('displaced', fr ? fr.hazardsDodgeDisplaced : -1);
                script.set('failedHit', fr ? fr.hazardsDodgeFailedHit : -1);
                script.set('diag', fr && fr.report ? fr.report.diagnosisZh.join('|') : '');
                """);
            using var engHit = new ScriptEngine(simHit, stHit, combatHub: hub);
            engHit.RunFile("f4_hit.js", dryRun: false);
            WaitEngine(engHit, 3000);
            var hitMetrics = simHit.BuildMetrics();
            var reportedDodged = Convert.ToInt32(stHit.GetState("dodged", -1));
            var reportedDispatched = Convert.ToInt32(stHit.GetState("dispatched", -1));
            var reportedDisplaced = Convert.ToInt32(stHit.GetState("displaced", -1));
            var reportedFailedHit = Convert.ToInt32(stHit.GetState("failedHit", -1));
            var diagText = stHit.GetState("diag", "")?.ToString() ?? "";
            var noFalseDodgeOnHit = hitMetrics.AvoidableHazardsHit == 1
                && reportedDispatched >= 1
                && reportedFailedHit >= 1
                && reportedDodged == 0
                && !diagText.Contains("成功躲避", StringComparison.Ordinal);

            var ok = hasEvidence && ageAccurate && noFalseDodgeOnHit;
            return new("F4-FEEDBACK-CLOSED", "Fix4-ClosedLoopFeedback", ok,
                $"SubsequentEvidencePopulated={hasEvidence}, SnapshotAgeMs={tickDelay.Trace.SnapshotAgeMs}(>=100:{ageAccurate}), DispatchedStillHitHonest={noFalseDodgeOnHit}(disp={reportedDispatched},displ={reportedDisplaced},failHit={reportedFailedHit},conf={reportedDodged})",
                new Dictionary<string, object?>
                {
                    ["tracesWithEvidence"] = traces.Count(t => !string.IsNullOrWhiteSpace(t.SubsequentEvidence)),
                    ["snapshotAgeMs"] = tickDelay.Trace.SnapshotAgeMs,
                    ["reportedDodgedWhenHit"] = reportedDodged,
                    ["reportedDodgeDispatched"] = reportedDispatched,
                    ["reportedDodgeDisplaced"] = reportedDisplaced,
                    ["reportedDodgeFailedHit"] = reportedFailedHit,
                });
        }
        finally { SafeDelete(dir); }
    }

    private static ReauditFixCheckResult CheckFix4_PerHazardDedupAndCrossZoneIdReuse()
    {
        var dir = CreateTempDir("f4_dedup");
        try
        {
            var hub = CombatConfigHub.CreateIsolated(Path.Combine(dir, "hub"));
            var now = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
            const uint area1 = 0x1111u;
            const uint area2 = 0x2222u;

            // Mark hazard 2001 in area1 as handled by combat service
            hub.MarkCombatHazardHandled(area1, 2001, now);

            // 1) Same hazard 2001 in area1 at +100ms MUST be deduplicated (true)
            var sameDedup = hub.WasHazardHandledRecently(area1, 2001, now.AddMilliseconds(100));
            // 2) DIFFERENT hazard 2002 in area1 at +100ms MUST NOT be swallowed (false!)
            var distinctNotSwallowed = !hub.WasHazardHandledRecently(area1, 2002, now.AddMilliseconds(100));
            // 3) Reused ID 2001 in NEW zone area2 at +100ms MUST NOT collide (false!)
            var crossZoneNotCollided = !hub.WasHazardHandledRecently(area2, 2001, now.AddMilliseconds(100));

            var ok = sameDedup && distinctNotSwallowed && crossZoneNotCollided;
            return new("F4-HAZARD-DEDUP", "Fix4-PerHazardDedup+CrossZone", ok,
                $"SameHazardDedup={sameDedup}, DistinctHazard2002NotSwallowed={distinctNotSwallowed}, CrossZoneReusedIdClean={crossZoneNotCollided}",
                new Dictionary<string, object?>
                {
                    ["sameDedup"] = sameDedup,
                    ["distinctNotSwallowed"] = distinctNotSwallowed,
                    ["crossZoneNotCollided"] = crossZoneNotCollided,
                });
        }
        finally { SafeDelete(dir); }
    }

    private static ReauditFixCheckResult CheckBossMoveScriptApi()
    {
        var dir = CreateTempDir("boss_catalog");
        try
        {
            var sim = new StrictCombatSimulator(CreateSimpleBossScenario());
            var storage = new ScriptStorage(Path.Combine(dir, "scripts"));
            storage.Save("moves.js", """
                const hag = "Metadata/Monsters/Hags/UrchinHagBoss";
                const miller = "Metadata/Monsters/SwollenMiller/SwollenMillerBoss";
                const skills = combat.getBossMoves(miller, "G1_1");
                let slam = null;
                for (let i = 0; i < skills.length; i++)
                    if (skills[i].id === "SwollenMillerSlam") slam = skills[i];
                script.set("verified", skills.length === 19 && slam && slam.cooldownMs === 9000 &&
                    slam.estimatedShape === "Line" && combat.getBossMoves(miller).length === 0 &&
                    combat.getBossMoves(hag).length === 21 ? 1 : 0);
                """);
            using var engine = new ScriptEngine(sim, storage, combatHub: CombatConfigHub.CreateIsolated(dir));
            engine.RunFile("moves.js", dryRun: false);
            WaitEngine(engine, 5000);
            bool ok = Convert.ToInt32(storage.GetState("verified", 0)) == 1;
            return new("BOSS-JS-API", "BossForecast", ok, $"Jint catalog, area filter and cooldown verified={ok}",
                new Dictionary<string, object?>());
        }
        finally { SafeDelete(dir); }
    }

    // Replay observed Miller positions only. No future position, skill ID, or damage event
    // is supplied to the combat service. Only the simulator can receive an input.
    private static ReauditFixCheckResult CheckMillerForecast(
        string id, float offsetY = 0f, float stepX = 3f, bool loseFocus = false,
        bool dodgeHazards = true, bool groundWarning = false, string? expectedHazard = null, int? slamElapsed = null)
    {
        var dir = CreateTempDir("boss_forecast");
        try
        {
            const string miller = "Metadata/Monsters/SwollenMiller/SwollenMillerBoss";
            var cfg = new StrictScenarioConfig(
                Name: "Miller_" + id, AreaCode: "G1_1", AreaHash: 0xA101, Seed: 101,
                GridWidth: 120, GridHeight: 120, Walkable: Act1CombatBenchmark.CreateOpenArena(120, 120),
                SpawnX: 60f, SpawnY: 60f, PlayerHpMax: 250, PlayerManaStart: 120, PlayerManaMax: 120,
                Enemies: [new StrictEnemySpec(601, miller, 82f, 60f + offsetY, 1000,
                    IsBoss: true, Rarity: Poe2Live.Rarity.Unique)],
                Hazards: groundWarning
                    ? [new StrictHazardSpec(701, "Metadata/Effects/Spells/ground_effects/IceExplosion",
                        60f, 60f, 8f, VisibleAtMs: 200, DetonateAtMs: 900, FadeAtMs: 1200, Damage: 120)]
                    : Array.Empty<StrictHazardSpec>(),
                UnfocusStartMs: loseFocus ? 200 : -1, UnfocusEndMs: 1000);
            var sim = new StrictCombatSimulator(cfg);
            var svc = new UnifiedCombatService(CombatConfigHub.CreateIsolated(dir), sim.Clock);
            var session = new CombatSessionState(1, sim.Clock);
            var world = new WorldModel(sim.Clock);
            var spec = new CombatEngagementSpec("miller_forecast", true, TargetPattern: "Miller",
                DodgeHazards: dodgeHazards);
            // Hold movement during the two observation frames to keep the player stationary.
            using var arbiter = new InputArbiter(sim.Input, sim.Clock, isUserYielding: _ => sim.VirtualElapsedMs < 200);
            CombatTickOutcome Tick(int frame)
            {
                if (frame > 0) sim.AdvanceTime(100);
                var snap = sim.GetSnapshot();
                var dots = snap.Entities.ToArray();
                var idx = Array.FindIndex(dots, e => e.Id == 601);
                var pos = new NumVec2(82f - frame * stepX, 60f + offsetY);
                dots[idx] = dots[idx] with
                {
                    Grid = pos,
                    Action = frame == 2 && slamElapsed is { } elapsed
                        ? new Poe2Live.EntityActionState("SwollenMillerSlam", 0,
                            elapsed >= 900 ? Poe2Live.ActorActionPhase.Recovery : Poe2Live.ActorActionPhase.Startup,
                            elapsed, 800, 100, 300, DestinationGrid: snap.PlayerGrid)
                        : null,
                    World = new() { X = pos.X * Poe2.WorldToGridRatio, Y = pos.Y * Poe2.WorldToGridRatio },
                };
                snap = snap with { Entities = dots };
                world.Update(new WorldFrameInput(snap.InGame, new AreaIdentity(snap.AreaCode, snap.AreaHash),
                    snap.AreaLevel, snap.PlayerGrid, snap.Vitals, snap.Entities, snap.Landmarks,
                    snap.Terrain, snap.NpcDialog, snap.Quests, snap.ResurrectDialog));
                return svc.EvaluateSingleTick(snap, world, arbiter, spec, session, sim, false, true,
                    CancellationToken.None, ensureFocused: _ => snap.IsFocused);
            }

            var first = Tick(0);
            var second = Tick(1);
            var last = Tick(2);
            var hazard = last.Trace.HazardState;
            var dispatched = last.Kind == CombatDecisionKind.HazardEscape && last.Dispatch is { Accepted: true };
            var ok = first.Trace.VirtualMs == 0 && second.Trace.VirtualMs == 100 && last.Trace.VirtualMs == 200
                && first.Kind != CombatDecisionKind.HazardEscape
                && second.Kind != CombatDecisionKind.HazardEscape
                && (expectedHazard is null
                    ? last.Kind != CombatDecisionKind.HazardEscape && !hazard.Contains("BossForecast:", StringComparison.Ordinal)
                    : dispatched && hazard.Contains(expectedHazard, StringComparison.Ordinal));
            return new("BOSS-MILLER-" + id, "BossForecast", ok,
                $"expected={expectedHazard ?? "clear"}, observed={hazard}, decision={last.Kind}, dispatched={dispatched}",
                new Dictionary<string, object?>
                {
                    ["framesMs"] = new[] { first.Trace.VirtualMs, second.Trace.VirtualMs, last.Trace.VirtualMs },
                    ["hazards"] = new[] { first.Trace.HazardState, second.Trace.HazardState, hazard },
                    ["chosenReason"] = last.Trace.ChosenReason,
                    ["dispatch"] = last.Dispatch,
                });
        }
        finally { SafeDelete(dir); }
    }

    private enum CandlemassStateMode { Present, SkippedAbsent, AlreadyDonePreseeded }

    private static readonly string[] AllDeclaredAct1Zones =
    [
        "G1_1", "G1_town", "G1_2", "G1_3", "G1_4", "G1_5", "G1_6", "G1_7",
        "G1_8", "G1_9", "G1_10", "G1_11", "G1_12", "G1_13_1", "G1_13_2", "G1_14", "G1_15",
    ];
    private static readonly string[] CoveredAct1Zones = ["G1_town", "G1_2", "G1_3", "G1_15"];
    private static readonly string[] UncoveredAct1Zones = AllDeclaredAct1Zones.Except(CoveredAct1Zones).ToArray();

    private static MultiZoneScenarioConfig BuildAct1LethalScenario(
        CandlemassStateMode cmMode,
        string startZone = "G1_town",
        int seed = 505)
    {
        var g140 = Act1CombatBenchmark.CreateOpenArena(140, 140);
        var g220 = Act1CombatBenchmark.CreateOpenArena(220, 140);

        var g15Entities = new List<MultiZoneEntitySpec>
        {
            // Cross-zone entity ID reuse: ID 201 was a Wolf in G1_2, now reused as a fresh Wolf in G1_15!
            new(201, Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Wolf/Wolf", 90f, 94f, HpMax: 80, Rarity: Poe2Live.Rarity.Normal, IsTargetable: true),
            new(402, Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Boss/CountGeonor", 58f, 70f, HpMax: 240, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, IsTargetable: true,
                StrafeSpeed: 10f, PhaseInvulnStartZoneMs: 600, PhaseInvulnEndZoneMs: 1050, TempMissingStartZoneMs: 1150, TempMissingEndZoneMs: 1500),
            new(405, Poe2Live.EntityCategory.Npc, "Metadata/NPC/Act1/HoodedMentor", 118f, 70f, IsTargetable: true, HasQuestMarker: true, DialogOptions: ["Continue", "Goodbye"]),
        };
        if (cmMode == CandlemassStateMode.Present)
        {
            g15Entities.Add(new(401, Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Boss/Candlemass_Statue", 92f, 70f, HpMax: 120, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, IsTargetable: true));
        }

        return new MultiZoneScenarioConfig(
            Name: $"Act1Lethal_{cmMode}_{startZone}",
            Seed: seed,
            StartAreaCode: startZone,
            PlayerHpMax: 220,
            PlayerManaMax: 160,
            UseProjectileFlight: true,
            ProjectileSpeed: 68f,
            HitRadius: 2.5f,
            Zones:
            [
                new MultiZoneSpec("G1_town", 1, 0xA101u, 140, 140, g140, 44f, 70f,
                    Entities:
                    [
                        new(100, Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition_Clearfell", 72f, 70f, TargetZoneCode: "G1_2", IsTargetable: true),
                    ],
                    Hazards: Array.Empty<MultiZoneHazardSpec>(),
                    Landmarks: [new("Clearfell", "Clearfell", 72f, 70f, 10)]),

                new MultiZoneSpec("G1_2", 2, 0xA102u, 220, 140, g220, 24f, 70f,
                    Entities:
                    [
                        // Placed right on the walk path from (24,70) toward Beira (145,70) -> forces nav.moveTo encounter!
                        new(201, Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Wolf/Wolf", 52f, 70f, HpMax: 80, Rarity: Poe2Live.Rarity.Normal, IsTargetable: true),
                        new(203, Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Boss/HagWitch_Beira", 145f, 70f, HpMax: 160, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, IsTargetable: true, StrafeSpeed: 8f),
                        // Positioned 30 cells South of Beira -> after Beira dies, campaign_act1.js calls clearNearbyIfNeeded -> combat.clearNearby!
                        new(204, Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Wolf/Wolf", 136f, 100f, HpMax: 80, Rarity: Poe2Live.Rarity.Normal, IsTargetable: true),
                        new(205, Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition_MudBurrow", 185f, 70f, TargetZoneCode: "G1_3", IsTargetable: true),
                    ],
                    Hazards:
                    [
                        new(701, "Metadata/Effects/Spells/ground_effects/IceExplosion", 120f, 70f, 10f, VisibleAtZoneMs: 650, DetonateAtZoneMs: 1450, FadeAtZoneMs: 1950, Damage: 300, TrackPlayerOnSpawn: true),
                    ],
                    Landmarks: [new("Mud Burrow", "Mud Burrow", 185f, 70f, 10)]),

                new MultiZoneSpec("G1_3", 3, 0xA103u, 140, 140, g140, 24f, 70f,
                    Entities:
                    [
                        new(301, Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Boss/MudDevourer", 58f, 70f, HpMax: 160, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, IsTargetable: true, ChaseSpeed: 6f, ContactDamage: 70),
                        new(302, Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition_OghamManor", 115f, 70f, TargetZoneCode: "G1_15", IsTargetable: true),
                    ],
                    Hazards:
                    [
                        new(702, "Metadata/Effects/Spells/ground_effects/SlamTelegraph", 30f, 70f, 9f, VisibleAtZoneMs: 250, DetonateAtZoneMs: 1050, FadeAtZoneMs: 1550, Damage: 300, TrackPlayerOnSpawn: true),
                    ],
                    Landmarks: Array.Empty<MultiZoneLandmarkSpec>()),

                new MultiZoneSpec("G1_15", 10, 0xA115u, 140, 140, g140, 24f, 70f,
                    Entities: g15Entities,
                    Hazards:
                    [
                        // Cross-zone hazard ID reuse: ID 701 reused in G1_15!
                        new(701, "Metadata/Effects/Spells/ground_effects/BloodMoonSlam", 30f, 70f, 10f, VisibleAtZoneMs: 1650, DetonateAtZoneMs: 2450, FadeAtZoneMs: 2950, Damage: 300, TrackPlayerOnSpawn: true),
                    ],
                    Landmarks: Array.Empty<MultiZoneLandmarkSpec>()),
            ]);
    }

    private sealed record Act1LethalRunResult(
        MultiZoneStrictMetrics Metrics,
        IReadOnlyList<CombatDecisionTrace> Traces,
        bool BeiraDone,
        bool DevourerDone,
        bool CandlemassDone,
        bool GeonorDone,
        bool TurninDone,
        bool Act1Completed,
        bool StopConfirmed,
        string? LastError);

    private static Act1LethalRunResult RunFullAct1OnLethalSim(
        string repoRoot,
        string? pluginFileName,
        string? customPluginCode,
        CandlemassStateMode cmMode,
        bool viaWebApi = false,
        string startZone = "G1_town",
        Action<ScriptStorage>? preseedState = null)
    {
        var dir = CreateTempDir($"f5_{pluginFileName ?? "noplug"}_{(viaWebApi ? "web" : "rf")}");
        try
        {
            var act1Path = Path.Combine(repoRoot, "src", "POE2Radar.Overlay", "Scripting", "BuiltInScripts", "campaign_act1.js");
            var fullCode = File.ReadAllText(act1Path, Encoding.UTF8);

            var hub = CombatConfigHub.CreateIsolated(Path.Combine(dir, "hub"));
            hub.SetManualProfile("deadeye_ranged_kite");
            if (!string.IsNullOrWhiteSpace(pluginFileName))
            {
                if (!string.IsNullOrWhiteSpace(customPluginCode))
                    hub.Plugins.Save(pluginFileName, customPluginCode);
                hub.SetManualPlugin(pluginFileName);
            }
            else
            {
                hub.SetManualPlugin("");
            }

            var sim = new MultiZoneStrictSimulator(BuildAct1LethalScenario(cmMode, startZone: startZone));
            var storage = new ScriptStorage(Path.Combine(dir, "scripts"));
            storage.Save("campaign_act1.js", fullCode);
            preseedState?.Invoke(storage);

            using var engine = new ScriptEngine(sim, storage, combatHub: hub);
            if (viaWebApi)
            {
                int port;
                using (var probe = new TcpListener(IPAddress.Loopback, 0)) { probe.Start(); port = ((IPEndPoint)probe.LocalEndpoint).Port; }
                var settings = RadarSettings.Load(Path.Combine(dir, "settings.json"));
                using var api = new ApiServer(() => RadarState.Empty, new WatchedEntities(Path.Combine(dir, "w.json")),
                    settings, new PathingTargets(Path.Combine(dir, "p.json")), new AutoRuleEngine(Path.Combine(dir, "r.json")),
                    scripts: engine, port: port, combatProfiles: hub.Profiles, combatPlugins: hub.Plugins, combatHub: hub);
                api.Start();
                using var http = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}") };
                var resp = http.PostAsync("/api/scripts/run",
                    new StringContent("{\"name\":\"campaign_act1.js\",\"dryRun\":false}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
                if (!resp.IsSuccessStatusCode)
                    throw new InvalidOperationException($"Web /api/scripts/run failed: {(int)resp.StatusCode}");

                WaitEngine(engine, 15000);
            }
            else
            {
                engine.RunFile("campaign_act1.js", dryRun: false);
                WaitEngine(engine, 15000);
            }

            var stopOk = !engine.IsRunning || engine.StopVerified(2000).WorkerExited;
            static bool StateBool(ScriptStorage st, string key)
                => string.Equals(st.GetState(key, false)?.ToString(), "true", StringComparison.OrdinalIgnoreCase);

            return new Act1LethalRunResult(
                Metrics: sim.BuildMetrics(),
                Traces: engine.LastCombatTraces,
                BeiraDone: StateBool(storage, "act1:normal:a1_beira_killed"),
                DevourerDone: StateBool(storage, "act1:normal:a1_devourer_killed"),
                CandlemassDone: StateBool(storage, "act1:normal:a1_candlemass_killed"),
                GeonorDone: StateBool(storage, "act1:normal:a1_geonor_killed"),
                TurninDone: StateBool(storage, "act1:normal:a1_geonor_turnin"),
                Act1Completed: StateBool(storage, "act1:normal:act1_completed"),
                StopConfirmed: stopOk,
                LastError: engine.GetStatus().LastError);
        }
        finally { SafeDelete(dir); }
    }

    private static ReauditFixCheckResult CheckFix5_LethalStaticControlDies()
    {
        // Prove the multi-zone simulator has ZERO HP floor and lethal hazards actually kill a static player in G1_2 & G1_15!
        var simG12 = new MultiZoneStrictSimulator(BuildAct1LethalScenario(CandlemassStateMode.Present, startZone: "G1_2"));
        simG12.AdvanceTime(2000);
        var mG12 = simG12.BuildMetrics();

        var simG15 = new MultiZoneStrictSimulator(BuildAct1LethalScenario(CandlemassStateMode.Present, startZone: "G1_15"));
        simG15.AdvanceTime(3000);
        var mG15 = simG15.BuildMetrics();

        var ok = mG12.FirstDeaths == 1 && mG12.FirstDeathMs.HasValue && mG12.AvoidableHazardsHit == 1
            && mG15.FirstDeaths == 1 && mG15.FirstDeathMs.HasValue && mG15.AvoidableHazardsHit == 1;
        return new("F5-ACT1-LETHAL-STATIC", "Fix5-LethalStaticControl", ok,
            $"StaticG1_2(died={mG12.FirstDeaths}@{mG12.FirstDeathMs}ms,{mG12.FirstFatalEvent}) StaticG1_15(died={mG15.FirstDeaths}@{mG15.FirstDeathMs}ms,{mG15.FirstFatalEvent})",
            new Dictionary<string, object?>
            {
                ["g12FirstDeaths"] = mG12.FirstDeaths,
                ["g12FirstDeathMs"] = mG12.FirstDeathMs,
                ["g12FatalEvent"] = mG12.FirstFatalEvent,
                ["g15FirstDeaths"] = mG15.FirstDeaths,
                ["g15FirstDeathMs"] = mG15.FirstDeathMs,
                ["g15FatalEvent"] = mG15.FirstFatalEvent,
            });
    }

    private static ReauditFixCheckResult CheckFix5_Act1LethalMultiZone3ModesAndWeb(string repoRoot)
    {
        // 1) No plugin (built-in deadeye_ranged_kite) via RunFile
        var noPlug = RunFullAct1OnLethalSim(repoRoot, pluginFileName: null, customPluginCode: null, CandlemassStateMode.Present, viaWebApi: false);

        // 2) Bundled deadeye_safe_kite.plugin.js via RunFile
        var bundled = RunFullAct1OnLethalSim(repoRoot, pluginFileName: "deadeye_safe_kite.plugin.js", customPluginCode: null, CandlemassStateMode.Present, viaWebApi: false);

        // 3) Constrained probe plugin (obeying real canCastQ cooldown!) via ISOLATED WEB POST /api/scripts/run
        const string probeName = "f5_constrained_probe.plugin.js";
        const string probeCode = """
            const PLUGIN_META = { name: "F5 Constrained Probe", nameZh: "受约束全链路探针", author: "QA", archetype: "RangedKite" };
            function onDecide(ctx) {
              if (ctx.inHazard) return null;
              if (!ctx.primaryTarget) return null;
              if (ctx.canCastQ && ctx.manaPct >= 14) {
                return { action: "attack", key: "Q", targetId: ctx.primaryTarget.id, reason: "f5_probe_q" };
              }
              return { action: "attack", key: "RMB", targetId: ctx.primaryTarget.id, reason: "f5_probe_rmb" };
            }
            function onFlask(ctx) { return null; }
            """;
        var webProbe = RunFullAct1OnLethalSim(repoRoot, pluginFileName: probeName, customPluginCode: probeCode, CandlemassStateMode.Present, viaWebApi: true);

        // 4) Zone Resume test: start fresh ScriptEngine in G1_15 with prior milestones already persisted
        var resume = RunFullAct1OnLethalSim(repoRoot, pluginFileName: null, customPluginCode: null, CandlemassStateMode.Present, viaWebApi: false,
            startZone: "G1_15",
            preseedState: st =>
            {
                st.SetState("act1:normal:a1_beira_killed", true);
                st.SetState("act1:normal:a1_devourer_killed", true);
            });

        static bool CoreRunHealthy(Act1LethalRunResult r) =>
            r.Metrics.FirstDeaths == 0
            && r.Metrics.AvoidableHazardsHit == 0
            && r.Metrics.WrongTargetHits == 0
            && r.BeiraDone && r.DevourerDone && r.CandlemassDone && r.GeonorDone && r.TurninDone && r.Act1Completed
            && r.Metrics.KilledEntityIdentities.Any(k => k.Contains("HagWitch_Beira#203", StringComparison.Ordinal))
            && r.Metrics.KilledEntityIdentities.Any(k => k.Contains("MudDevourer#301", StringComparison.Ordinal))
            && r.Metrics.KilledEntityIdentities.Any(k => k.Contains("Candlemass_Statue#401", StringComparison.Ordinal))
            && r.Metrics.KilledEntityIdentities.Any(k => k.Contains("CountGeonor#402", StringComparison.Ordinal))
            && r.Metrics.KilledEntityIdentities.Any(k => k.Contains("G1_2:Wolf#201", StringComparison.Ordinal))
            && r.Metrics.KilledEntityIdentities.Any(k => k.Contains("G1_15:Wolf#201", StringComparison.Ordinal))
            && r.Metrics.KeyEvents.Any(e => e.StartsWith("BOSS_PHASE_INVULN:G1_15:CountGeonor", StringComparison.Ordinal))
            && r.Metrics.KeyEvents.Any(e => e.StartsWith("BOSS_TEMP_MISSING:G1_15:CountGeonor", StringComparison.Ordinal))
            && r.StopConfirmed
            && string.IsNullOrEmpty(r.LastError);

        var noPlugOk = CoreRunHealthy(noPlug) && noPlug.Traces.All(t => string.IsNullOrEmpty(t.PluginName));
        var bundledOk = CoreRunHealthy(bundled)
            && bundled.Traces.Any(t => t.ChosenReason.Contains("plugin_boss_rod", StringComparison.Ordinal) || t.ChosenReason.Contains("plugin_ranged_la", StringComparison.Ordinal));
        var probeNavFired = webProbe.Traces.Any(t => t.Caller.Contains("nav.moveTo", StringComparison.OrdinalIgnoreCase) && t.ChosenReason.Contains("f5_probe_", StringComparison.Ordinal));
        var probeClearFired = webProbe.Traces.Any(t => t.Caller.Contains("clearNearby", StringComparison.OrdinalIgnoreCase) && t.ChosenReason.Contains("f5_probe_", StringComparison.Ordinal));
        var probeBossFired = webProbe.Traces.Any(t => t.Caller.Contains("fightBoss", StringComparison.OrdinalIgnoreCase) && t.ChosenReason.Contains("f5_probe_", StringComparison.Ordinal));
        var webProbeOk = CoreRunHealthy(webProbe) && probeNavFired && probeClearFired && probeBossFired;
        var resumeOk = resume.Metrics.FirstDeaths == 0 && resume.GeonorDone && resume.CandlemassDone && resume.Act1Completed
            && resume.Metrics.ZonesVisited.SequenceEqual(["G1_15"]);

        var ok = noPlugOk && bundledOk && webProbeOk && resumeOk;
        return new("F5-ACT1-LETHAL-3MODES", "Fix5-Act1LethalMultiZone+Web+Resume", ok,
            $"NoPlug={noPlugOk}(d={noPlug.Metrics.FirstDeaths},haz={noPlug.Metrics.AvoidableHazardsDodged}/{noPlug.Metrics.AvoidableHazardsTotal}) " +
            $"Bundled={bundledOk}(d={bundled.Metrics.FirstDeaths}) " +
            $"WebProbe={webProbeOk}(nav={probeNavFired},clear={probeClearFired},boss={probeBossFired},d={webProbe.Metrics.FirstDeaths}) " +
            $"Resume={resumeOk} SampledZones={CoveredAct1Zones.Length}/{AllDeclaredAct1Zones.Length}",
            new Dictionary<string, object?>
            {
                ["coveredZones"] = CoveredAct1Zones,
                ["uncoveredZones"] = UncoveredAct1Zones,
                ["zoneCoverageDenominator"] = $"{CoveredAct1Zones.Length}/{AllDeclaredAct1Zones.Length}",
                ["noPluginOk"] = noPlugOk,
                ["noPluginKeyEvents"] = noPlug.Metrics.KeyEvents,
                ["bundledPluginOk"] = bundledOk,
                ["webProbeOk"] = webProbeOk,
                ["webProbeNavEncounter"] = probeNavFired,
                ["webProbeClearBranch"] = probeClearFired,
                ["webProbeBossBranch"] = probeBossFired,
                ["resumeOk"] = resumeOk,
                ["webProbeKeyEvents"] = webProbe.Metrics.KeyEvents,
            });
    }

    private static ReauditFixCheckResult CheckFix5_Candlemass3StatesAndDeterminism3x(string repoRoot)
    {
        // 3x determinism on PresentAndKilled
        var r1 = RunFullAct1OnLethalSim(repoRoot, null, null, CandlemassStateMode.Present, viaWebApi: false);
        var r2 = RunFullAct1OnLethalSim(repoRoot, null, null, CandlemassStateMode.Present, viaWebApi: false);
        var r3 = RunFullAct1OnLethalSim(repoRoot, null, null, CandlemassStateMode.Present, viaWebApi: false);
        var seq1 = string.Join(" -> ", r1.Metrics.KeyEvents);
        var seq2 = string.Join(" -> ", r2.Metrics.KeyEvents);
        var seq3 = string.Join(" -> ", r3.Metrics.KeyEvents);
        var det3x = seq1 == seq2 && seq2 == seq3
            && r1.CandlemassDone && r1.Metrics.KilledEntityIdentities.Any(k => k.Contains("Candlemass_Statue#401", StringComparison.Ordinal));

        // SkippedAbsent
        var skipped = RunFullAct1OnLethalSim(repoRoot, null, null, CandlemassStateMode.SkippedAbsent, viaWebApi: false);
        var skippedOk = skipped.Metrics.FirstDeaths == 0 && skipped.GeonorDone && skipped.Act1Completed && !skipped.CandlemassDone
            && !skipped.Metrics.KilledEntityIdentities.Any(k => k.Contains("Candlemass", StringComparison.Ordinal));

        // AlreadyDonePreseeded
        var preDone = RunFullAct1OnLethalSim(repoRoot, null, null, CandlemassStateMode.AlreadyDonePreseeded, viaWebApi: false,
            preseedState: st => st.SetState("act1:normal:a1_candlemass_killed", true));
        var preDoneOk = preDone.Metrics.FirstDeaths == 0 && preDone.GeonorDone && preDone.Act1Completed && preDone.CandlemassDone
            && !preDone.Metrics.KilledEntityIdentities.Any(k => k.Contains("Candlemass", StringComparison.Ordinal));

        var ok = det3x && skippedOk && preDoneOk;
        return new("F5-CANDLEMASS-3STATES", "Fix5-Candlemass3States+Det3x", ok,
            $"PresentDet3x={det3x}(events={r1.Metrics.KeyEvents.Count}) SkippedAbsent={skippedOk} AlreadyDonePreseeded={preDoneOk}",
            new Dictionary<string, object?>
            {
                ["presentDet3x"] = det3x,
                ["skippedAbsentOk"] = skippedOk,
                ["alreadyDonePreseededOk"] = preDoneOk,
                ["canonicalKeyEvents"] = r1.Metrics.KeyEvents,
            });
    }

    private static ReauditFixCheckResult CheckFix5_OtherCampaignScriptsRealCombatSmoke(string repoRoot)
    {
        var targets = new (string FileName, string AreaCode, string BossMeta)[]
        {
            ("campaign_act2.js", "G2_1", "Metadata/Monsters/Boss/Rathbreaker"),
            ("campaign_act3.js", "G3_1", "Metadata/Monsters/Boss/Rootdredge"),
            ("campaign_act4.js", "G4_1_1", "Metadata/Monsters/Wolf/WolfAlpha"),
            ("campaign_act5.js", "G5_1", "Metadata/Monsters/Boss/Odyg_WatchSergeant"),
            ("campaign_act6.js", "G6_2", "Metadata/Monsters/Boss/DreamBoss"),
            ("campaign_interludes.js", "P1_1", "Metadata/Monsters/Boss/Isolde"),
            ("campaign_full_runner.js", "G1_2", "Metadata/Monsters/Boss/HagWitch_Beira"),
        };

        var syntaxMap = new Dictionary<string, bool>();
        var smokeMap = new Dictionary<string, string>();
        var allOk = true;
        var grid = Act1CombatBenchmark.CreateOpenArena(140, 140);

        foreach (var (fileName, areaCode, bossMeta) in targets)
        {
            var dir = CreateTempDir($"f5_smoke_{Path.GetFileNameWithoutExtension(fileName)}");
            try
            {
                var path = Path.Combine(repoRoot, "src", "POE2Radar.Overlay", "Scripting", "BuiltInScripts", fileName);
                if (!File.Exists(path))
                {
                    syntaxMap[fileName] = false;
                    smokeMap[fileName] = "missing_file";
                    allOk = false;
                    continue;
                }

                var code = File.ReadAllText(path, Encoding.UTF8);
                var syn = ScriptEngine.ValidateSyntax(code);
                syntaxMap[fileName] = syn.Ok;
                if (!syn.Ok)
                {
                    smokeMap[fileName] = $"syntax_error:{syn.Error}";
                    allOk = false;
                    continue;
                }

                var hub = CombatConfigHub.CreateIsolated(Path.Combine(dir, "hub"));
                hub.SetManualProfile("deadeye_ranged_kite");
                var storage = new ScriptStorage(Path.Combine(dir, "scripts"));
                storage.Save(fileName, code);

                var sim = new MultiZoneStrictSimulator(new MultiZoneScenarioConfig(
                    Name: $"Smoke_{fileName}", Seed: 600, StartAreaCode: areaCode, PlayerHpMax: 240, PlayerManaMax: 160,
                    Zones:
                    [
                        new MultiZoneSpec(areaCode, 10, 0x6001u, 140, 140, grid, 40f, 70f,
                            Entities:
                            [
                                new(901, Poe2Live.EntityCategory.Monster, bossMeta, 64f, 70f, HpMax: 180, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, IsTargetable: true),
                                new(902, Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Wolf/Wolf", 60f, 76f, HpMax: 80, Rarity: Poe2Live.Rarity.Normal, IsTargetable: true),
                            ],
                            Hazards: Array.Empty<MultiZoneHazardSpec>(),
                            Landmarks: Array.Empty<MultiZoneLandmarkSpec>()),
                    ]));

                using var eng = new ScriptEngine(sim, storage, combatHub: hub);
                var started = eng.RunFile(fileName, dryRun: false);
                var sw = Stopwatch.StartNew();
                while (eng.IsRunning && sw.ElapsedMilliseconds < 4000)
                {
                    if (eng.LastCombatTraces.Count >= 1 && sim.BuildMetrics().TotalAttackAttempts >= 1)
                        break;
                    Thread.Sleep(15);
                }

                var workerExited = !eng.IsRunning || eng.StopVerified(2000).WorkerExited;
                var traces = eng.LastCombatTraces;
                var m = sim.BuildMetrics();
                var scriptOk = started && traces.Count >= 1 && m.TotalAttackAttempts >= 1 && workerExited;
                if (!scriptOk) allOk = false;
                smokeMap[fileName] = $"ok={scriptOk} area={areaCode} traces={traces.Count} attacks={m.TotalAttackAttempts} stop={workerExited} err={eng.GetStatus().LastError ?? "none"}";
            }
            finally { SafeDelete(dir); }
        }

        var passedScripts = smokeMap.Values.Count(v => v.StartsWith("ok=True", StringComparison.Ordinal));
        return new("F5-ACTS2-6-SMOKE", "Fix5-OtherCampaignsRealCombatSmoke", allOk,
            $"Syntax={syntaxMap.Values.Count(v => v)}/{targets.Length}, RealCombatSmoke={passedScripts}/{targets.Length}",
            new Dictionary<string, object?>
            {
                ["syntaxChecks"] = syntaxMap,
                ["realCombatSmokes"] = smokeMap,
            });
    }

    private static StrictScenarioConfig CreateSimpleBossScenario() => new(
        Name: "SimpleBoss", AreaCode: "G1_2", AreaHash: 0xF301, Seed: 301,
        GridWidth: 120, GridHeight: 120, Walkable: Act1CombatBenchmark.CreateOpenArena(120, 120),
        SpawnX: 50f, SpawnY: 50f, PlayerHpMax: 220, PlayerManaStart: 140, PlayerManaMax: 140,
        Enemies: [new StrictEnemySpec(501, "Metadata/Monsters/Boss/HagWitch_Beira", 78f, 50f, 180, IsBoss: true, Rarity: Poe2Live.Rarity.Unique)],
        Hazards: Array.Empty<StrictHazardSpec>());

    private static void WaitEngine(ScriptEngine engine, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (engine.IsRunning && sw.ElapsedMilliseconds < timeoutMs) Thread.Sleep(10);
        if (engine.IsRunning) engine.StopVerified(1500);
    }

    private static string CreateTempDir(string tag)
    {
        var d = Path.Combine(Path.GetTempPath(), $"poe2_reaudit_{tag}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(d);
        return d;
    }

    private static void SafeDelete(string dir) { try { Directory.Delete(dir, true); } catch { } }

    private static string ResolveRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "POE2Radar.slnx"))) return dir.FullName;
            dir = dir.Parent;
        }
        return Directory.GetCurrentDirectory();
    }

    public static void WriteJson(ReauditFixReport report, string outputPath)
    {
        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(outputPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
    }
}
