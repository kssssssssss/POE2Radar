using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Overlay.Scripting;

namespace POE2Radar.Overlay.Simulation;

public sealed record CombatCaseResult(
    string CaseId,
    string Category,
    string AreaCode,
    int Seed,
    bool PassedExpectation,
    string ExpectationNote,
    string ScriptBranch,
    StrictSimulationMetrics Metrics,
    IReadOnlyDictionary<string, object?> Extra);

public sealed record PairedSeedSummary(
    int TotalSeeds,
    int TuningSeeds,
    int HeldOutSeeds,
    int FirstDeaths,
    int ConfirmedKills,
    int Timeouts,
    int AvoidableHazardsHit,
    int AvoidableHazardsTotal,
    int TotalUnexpectedCloseIns,
    int TotalAttackAttempts,
    int TotalHitsDamaged,
    int TotalMisses,
    int TotalWrongTargetHits,
    double TargetHitRatePct,
    int MaxActionableIdleMs,
    double AvgKillMs);

public sealed record BenchmarkAcceptanceResult(
    bool Passed,
    IReadOnlyList<string> FailureReasons);

public sealed record Act1BenchmarkReport(
    string Label,
    string GeneratedAtUtc,
    string SourceCampaignAct1Sha256,
    string PublishCampaignAct1Sha256,
    bool Determinism3xPassed,
    bool LegacyOppositeAimBugReproduced,
    IReadOnlyList<CombatCaseResult> MatrixCases,
    IReadOnlyList<CombatCaseResult> PairedSeedCases,
    PairedSeedSummary PairedSummary,
    BenchmarkAcceptanceResult? Acceptance = null);

/// <summary>
/// Deterministic Act 1 ranged combat forensic &amp; regression benchmark covering all 9 scenario
/// families, 3 real findZoneSpec Act 1 zones (G1_2 Beira, G1_3 Devourer, G1_15 Candlemass/Geonor),
/// 3x determinism checks, and 12 paired seeds (10 tuning + 2 held-out).
/// </summary>
public static class Act1CombatBenchmark
{
    public static byte[] CreateOpenArena(int w = 140, int h = 140, int border = 2)
    {
        var g = new byte[w * h];
        for (int y = border; y < h - border; y++)
            for (int x = border; x < w - border; x++)
                g[y * w + x] = 5;
        return g;
    }

    public static byte[] CreateCornerTrapArena(int w = 140, int h = 140)
    {
        var g = CreateOpenArena(w, h, 2);
        // Carve a narrow corner pocket around (60,60): walls at x>=63, y>=63, and narrow doorway on x=54 with opening at y=60
        for (int y = 50; y <= 75; y++)
            for (int x = 63; x <= 75; x++)
                g[y * w + x] = 0;
        for (int y = 63; y <= 75; y++)
            for (int x = 50; x <= 75; x++)
                g[y * w + x] = 0;
        for (int y = 50; y <= 63; y++)
        {
            if (y is >= 59 and <= 61) continue; // narrow 3-cell doorway
            g[y * w + 54] = 0;
        }
        return g;
    }

    public static byte[] CreateSealedBoxArena(int w = 140, int h = 140)
    {
        var g = new byte[w * h];
        // 29x29 walkable room around (60,60) [46..74] -> stepDist=11.7 lands inside walkable room,
        // yet a radius-24 hazard covers the ENTIRE room! Baseline ComputeSafeDodgeTarget returns an in-hazard point!
        for (int y = 46; y <= 74; y++)
            for (int x = 46; x <= 74; x++)
                g[y * w + x] = 5;
        return g;
    }

    public static BenchmarkAcceptanceResult EvaluateAcceptance(Act1BenchmarkReport report)
    {
        var reasons = new List<string>();
        if (!report.Determinism3xPassed)
            reasons.Add("Determinism3xPassed=false");
        if (!report.LegacyOppositeAimBugReproduced)
            reasons.Add("LegacyOppositeAimBugReproduced=false");
        if (report.MatrixCases.Count == 0)
            reasons.Add("MatrixCases is empty (missing samples)");
        foreach (var c in report.MatrixCases)
        {
            if (!c.PassedExpectation)
                reasons.Add($"Matrix[{c.CaseId}:{c.Category}] failed: {c.ExpectationNote} (died={c.Metrics.PlayerDied}, killed={c.Metrics.TargetBossKilled}, hazHit={c.Metrics.AvoidableHazardsHit}/{c.Metrics.AvoidableHazardsTotal}, closeIn={c.Metrics.UnexpectedCloseInMoves}, hits={c.Metrics.HitsDamaged}/{c.Metrics.AttackAttempts}, miss={c.Metrics.Misses}, wrong={c.Metrics.WrongTargetHits}, idleMax={c.Metrics.ActionableIdleMaxMs}ms)");
        }

        var ps = report.PairedSummary;
        if (ps.TotalSeeds < 12 || report.PairedSeedCases.Count != ps.TotalSeeds)
            reasons.Add($"PairedSeedCases count mismatch: expected >=12, got {report.PairedSeedCases.Count}/{ps.TotalSeeds}");
        if (ps.FirstDeaths > 0)
            reasons.Add($"PairedSummary.FirstDeaths={ps.FirstDeaths} (must be 0)");
        if (ps.Timeouts > 0)
            reasons.Add($"PairedSummary.Timeouts={ps.Timeouts} (must be 0)");
        if (ps.ConfirmedKills < ps.TotalSeeds)
            reasons.Add($"PairedSummary.ConfirmedKills={ps.ConfirmedKills}/{ps.TotalSeeds}");
        if (ps.TotalUnexpectedCloseIns > 0)
            reasons.Add($"PairedSummary.TotalUnexpectedCloseIns={ps.TotalUnexpectedCloseIns} (must be 0)");
        if (ps.AvoidableHazardsHit > 0)
            reasons.Add($"PairedSummary.AvoidableHazardsHit={ps.AvoidableHazardsHit}/{ps.AvoidableHazardsTotal} (must be 0)");
        if (ps.TotalAttackAttempts == 0)
            reasons.Add("PairedSummary.TotalAttackAttempts=0 (script may not have attacked/started)");
        if (ps.TargetHitRatePct < 85.0)
            reasons.Add($"PairedSummary.TargetHitRatePct={ps.TargetHitRatePct}% (< 85.0%)");
        if (ps.MaxActionableIdleMs > 300)
        {
            var worst = report.PairedSeedCases.OrderByDescending(c => c.Metrics.ActionableIdleMaxMs).FirstOrDefault();
            reasons.Add($"PairedSummary.MaxActionableIdleMs={ps.MaxActionableIdleMs}ms (> 300ms, worst={worst?.CaseId}@{worst?.AreaCode} S{worst?.Seed} wait={worst?.Metrics.ActionableIdleMaxMs}ms)");
        }

        return new BenchmarkAcceptanceResult(reasons.Count == 0, reasons);
    }

    public static Act1BenchmarkReport RunFullSuite(string label, string? repoRoot = null, bool injectIntentionalFailure = false)
    {
        var root = repoRoot ?? ResolveRepoRoot();
        var srcAct1 = Path.Combine(root, "src", "POE2Radar.Overlay", "Scripting", "BuiltInScripts", "campaign_act1.js");
        var pubAct1 = Path.Combine(root, "publish", "config", "scripts", "campaign_act1.js");
        var srcSha = File.Exists(srcAct1) ? ComputeFileSha256(srcAct1) : "MISSING";
        var pubSha = File.Exists(pubAct1) ? ComputeFileSha256(pubAct1) : "MISSING";

        // 0) Verify legacy OfflineSimulatorRuntime opposite-aim bug (diagnostic baseline proof)
        var legacyBug = VerifyLegacyOppositeAimBug();

        // 1) Run 9-scenario matrix across G1_2 (Beira), G1_3 (Devourer), G1_15 (Candlemass/Geonor)
        var matrix = new List<CombatCaseResult>
        {
            RunCase1_DelayedAoE_StaticLethalControl(),
            RunCase1_DelayedAoE_SolvableControl(),
            RunCase1_DelayedAoE_Strategy("G1_2", 101),
            RunCase1D_BossFirstDeath_LowManaCloseInAndAoE("G1_2", 104),
            RunCase2_ChasingMeleeAndLinearHazard("G1_3", 201),
            RunCase3_CornerNarrowDoorAndRollLimit("G1_2", 301),
            RunCase3_UnsolvableHazardTruth("G1_2", 302),
            RunCase4_DodgeCooldownAndBackToBackHazards("G1_15", 401),
            RunCase5_MultiPhaseAndCandlemassVsGeonor(srcAct1, 501),
            RunCase6_NoHazardNormalAndNoSkillNegative("G1_3", 601),
            RunCase7_CloseIn_LowManaAndInvalidCast("G1_2", 701),
            RunCase7_CampaignAct1_BossBranchAndApproach(srcAct1, 702),
            RunCase8_Miss_StaticOppositeStrafeAndCrossing("G1_15", 801),
            RunCase9_Stall_WaitHazardUnfocusAndCombo("G1_2", 901),
        };

        // 2) Verify 3x determinism on representative deterministic scenarios
        var detA = RunCase1_DelayedAoE_Strategy("G1_2", 101).Metrics;
        var detB = RunCase1_DelayedAoE_Strategy("G1_2", 101).Metrics;
        var detC = RunCase1_DelayedAoE_Strategy("G1_2", 101).Metrics;
        var detPassed =
            detA.PlayerDied == detB.PlayerDied && detB.PlayerDied == detC.PlayerDied &&
            detA.TargetBossKilled == detB.TargetBossKilled && detB.TargetBossKilled == detC.TargetBossKilled &&
            detA.HitsDamaged == detB.HitsDamaged && detB.HitsDamaged == detC.HitsDamaged &&
            detA.AvoidableHazardsHit == detB.AvoidableHazardsHit && detB.AvoidableHazardsHit == detC.AvoidableHazardsHit;

        // 3) 12 fixed paired seeds: 10 tuning (1001..1010) + 2 held-out (2001..2002) across G1_2, G1_3, G1_15
        int[] seeds = [1001, 1002, 1003, 1004, 1005, 1006, 1007, 1008, 1009, 1010, 2001, 2002];
        string[] zones = ["G1_2", "G1_3", "G1_15"];
        var paired = new List<CombatCaseResult>(seeds.Length);
        for (int i = 0; i < seeds.Length; i++)
        {
            var area = zones[i % zones.Length];
            var isHeldOut = seeds[i] >= 2000;
            paired.Add(RunPairedBossSeed(area, seeds[i], isHeldOut));
        }

        var deaths = paired.Count(c => c.Metrics.PlayerDied);
        var kills = paired.Count(c => c.Metrics.TargetBossKilled && !c.Metrics.PlayerDied);
        var timeouts = paired.Count(c => !c.Metrics.PlayerDied && !c.Metrics.TargetBossKilled);
        var hazHit = paired.Sum(c => c.Metrics.AvoidableHazardsHit);
        var hazTot = paired.Sum(c => c.Metrics.AvoidableHazardsTotal);
        var closeIns = paired.Sum(c => c.Metrics.UnexpectedCloseInMoves);
        var attempts = paired.Sum(c => c.Metrics.AttackAttempts);
        var hits = paired.Sum(c => c.Metrics.HitsDamaged);
        var misses = paired.Sum(c => c.Metrics.Misses);
        var wrong = paired.Sum(c => c.Metrics.WrongTargetHits);
        var maxIdle = paired.Max(c => c.Metrics.ActionableIdleMaxMs);
        var killSamples = paired.Where(c => c.Metrics.TargetBossKilled && !c.Metrics.PlayerDied).Select(c => (double)c.Metrics.TotalVirtualMs).ToList();
        var avgKill = killSamples.Count > 0 ? Math.Round(killSamples.Average(), 1) : 0.0;
        var hitRate = attempts > 0 ? Math.Round(hits * 100.0 / attempts, 1) : 0.0;

        var summary = new PairedSeedSummary(
            TotalSeeds: paired.Count,
            TuningSeeds: 10,
            HeldOutSeeds: 2,
            FirstDeaths: deaths,
            ConfirmedKills: kills,
            Timeouts: timeouts,
            AvoidableHazardsHit: hazHit,
            AvoidableHazardsTotal: hazTot,
            TotalUnexpectedCloseIns: closeIns,
            TotalAttackAttempts: attempts,
            TotalHitsDamaged: hits,
            TotalMisses: misses,
            TotalWrongTargetHits: wrong,
            TargetHitRatePct: hitRate,
            MaxActionableIdleMs: maxIdle,
            AvgKillMs: avgKill);

        if (injectIntentionalFailure)
        {
            matrix.Add(new CombatCaseResult(
                CaseId: "NEG-GATE",
                Category: "InjectedFailureGateProof",
                AreaCode: "G1_2",
                Seed: 9999,
                PassedExpectation: false,
                ExpectationNote: "Intentional injected failure to verify outer harness returns non-zero exit code",
                ScriptBranch: "injected_failure_probe",
                Metrics: matrix[0].Metrics,
                Extra: new Dictionary<string, object?> { ["injected"] = true }));
        }

        var draft = new Act1BenchmarkReport(
            Label: label,
            GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
            SourceCampaignAct1Sha256: srcSha,
            PublishCampaignAct1Sha256: pubSha,
            Determinism3xPassed: detPassed,
            LegacyOppositeAimBugReproduced: legacyBug,
            MatrixCases: matrix,
            PairedSeedCases: paired,
            PairedSummary: summary);
        return draft with { Acceptance = EvaluateAcceptance(draft) };
    }

    private static bool VerifyLegacyOppositeAimBug()
    {
        var grid = CreateOpenArena(100, 100);
        var sc = new SimScenario(
            Name: "LegacyOppositeAimProof",
            Seed: 1,
            StartZoneCode: "G1_2",
            WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080,
            UiCanvasWidth: 2560, UiCanvasHeight: 1600,
            Zones:
            [
                new SimZoneSpec("G1_2", 2, 0x2001u, 100, 100, grid, 50f, 50f,
                [
                    new SimEntitySpec(201, Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Wolf/Wolf", 65f, 50f, HpMax: 200, Rarity: Poe2Live.Rarity.Normal, IsTargetable: true),
                ], Array.Empty<SimLandmarkSpec>())
            ],
            InitialQuests: Array.Empty<SimQuestSpec>());

        var sim = new OfflineSimulatorRuntime(sc);
        // Deliberately aim to the LEFT (opposite of wolf at x=65, player at x=50)
        sim.Input.MouseClick(200, 540, POE2Radar.Overlay.Input.MouseButton.Right, 50, CancellationToken.None);
        var snap = sim.GetSnapshot();
        var wolf = snap.Entities.First(e => e.Id == 201);
        return wolf.HpCur < 200; // Legacy simulator snaps to nearest monster and deals damage despite opposite aim!
    }

    private static CombatCaseResult RunCase1_DelayedAoE_StaticLethalControl()
    {
        var cfg = new StrictScenarioConfig(
            Name: "Case1_StaticLethalControl",
            AreaCode: "G1_2", AreaHash: 0xA101, Seed: 11,
            GridWidth: 140, GridHeight: 140, Walkable: CreateOpenArena(),
            SpawnX: 70f, SpawnY: 70f,
            PlayerHpMax: 100, PlayerManaStart: 100, PlayerManaMax: 100,
            Enemies: [new StrictEnemySpec(1001, "Metadata/Monsters/Boss/HagWitch_Beira", 95f, 70f, 300, IsBoss: true, Rarity: Poe2Live.Rarity.Unique)],
            Hazards: [new StrictHazardSpec(2001, "Metadata/Effects/Spells/ground_effects/IceExplosion", 70f, 70f, 11f, VisibleAtMs: 200, DetonateAtMs: 1100, FadeAtMs: 1600, Damage: 150)]);
        var sim = new StrictCombatSimulator(cfg);
        sim.AdvanceTime(2000);
        // Verify permanent death: advancing further does NOT heal or revive
        sim.AdvanceTime(2000);
        var m = sim.BuildMetrics();
        var ok = m.PlayerDied && sim.CurrentHp == 0 && m.AvoidableHazardsHit == 1;
        return new("C1-A", "DelayedAoE-StaticLethal", "G1_2", 11, ok, "Standing still must die permanently at 0 HP", "static_control", m, new Dictionary<string, object?> { ["finalHp"] = sim.CurrentHp });
    }

    private static CombatCaseResult RunCase1_DelayedAoE_SolvableControl()
    {
        var cfg = new StrictScenarioConfig(
            Name: "Case1_SolvableControl",
            AreaCode: "G1_2", AreaHash: 0xA102, Seed: 12,
            GridWidth: 140, GridHeight: 140, Walkable: CreateOpenArena(),
            SpawnX: 70f, SpawnY: 70f,
            PlayerHpMax: 100, PlayerManaStart: 100, PlayerManaMax: 100,
            Enemies: [new StrictEnemySpec(1001, "Metadata/Monsters/Boss/HagWitch_Beira", 95f, 70f, 300, IsBoss: true, Rarity: Poe2Live.Rarity.Unique)],
            Hazards: [new StrictHazardSpec(2001, "Metadata/Effects/Spells/ground_effects/IceExplosion", 70f, 70f, 9f, VisibleAtMs: 200, DetonateAtMs: 1100, FadeAtMs: 1600, Damage: 150)]);
        var sim = new StrictCombatSimulator(cfg);
        sim.AdvanceTime(300);
        // Roll left (away from center 70,70 -> 62,70) + walk step -> safely outside radius 9
        sim.Input.MouseMove(500, 540);
        sim.Input.Tap(0x20, 40, CancellationToken.None);
        sim.Input.MouseClick(450, 540, POE2Radar.Overlay.Input.MouseButton.Left, 250, CancellationToken.None);
        sim.AdvanceTime(1500);
        var m = sim.BuildMetrics();
        var ok = !m.PlayerDied && m.AvoidableHazardsHit == 0;
        return new("C1-B", "DelayedAoE-SolvableControl", "G1_2", 12, ok, "Manual roll+step exits radius 9 before detonation", "manual_control", m, new Dictionary<string, object?>());
    }

    private static CombatCaseResult RunCase1_DelayedAoE_Strategy(string areaCode, int seed)
    {
        var cfg = new StrictScenarioConfig(
            Name: "Case1_DelayedAoE_Strategy",
            AreaCode: areaCode, AreaHash: 0xA103, Seed: seed,
            GridWidth: 140, GridHeight: 140, Walkable: CreateOpenArena(),
            SpawnX: 70f, SpawnY: 70f,
            PlayerHpMax: 180, PlayerManaStart: 120, PlayerManaMax: 120,
            Enemies: [new StrictEnemySpec(1001, "Metadata/Monsters/Boss/HagWitch_Beira", 98f, 70f, 260, IsBoss: true, Rarity: Poe2Live.Rarity.Unique)],
            Hazards:
            [
                new StrictHazardSpec(2001, "Metadata/Effects/Spells/ground_effects/IceExplosion", 70f, 70f, 10f, VisibleAtMs: 250, DetonateAtMs: 1250, FadeAtMs: 1700, Damage: 220, TrackPlayerOnSpawn: true),
                new StrictHazardSpec(2002, "Metadata/Effects/Spells/ground_effects/IceExplosion", 70f, 70f, 10f, VisibleAtMs: 2400, DetonateAtMs: 3400, FadeAtMs: 3900, Damage: 220, TrackPlayerOnSpawn: true),
            ]);

        var m = RunJsOnStrictSim(cfg, """
            build.applyRecommendedCombat();
            combat.fightBoss("Beira", { timeoutMs: 12000, autoResurrect: false });
            """, "case1_aoe.js");
        var ok = !m.PlayerDied && m.TargetBossKilled && m.AvoidableHazardsHit == 0;
        return new("C1-C", "DelayedAoE-Strategy", areaCode, seed, ok, "Strategy must dodge both lethal delayed AoEs and defeat Boss", "combat.fightBoss", m, new Dictionary<string, object?>());
    }

    private static CombatCaseResult RunCase1D_BossFirstDeath_LowManaCloseInAndAoE(string areaCode, int seed)
    {
        // Reproduces Boss-First-Death caused by low-mana LMB basic-attack walking player into Boss melee + slam!
        var cfg = new StrictScenarioConfig(
            Name: "Case1D_BossFirstDeath_CloseIn",
            AreaCode: areaCode, AreaHash: 0xA104, Seed: seed,
            GridWidth: 140, GridHeight: 140, Walkable: CreateOpenArena(),
            SpawnX: 60f, SpawnY: 70f,
            PlayerHpMax: 110, PlayerManaStart: 4, PlayerManaMax: 100,
            Enemies:
            [
                new StrictEnemySpec(1014, "Metadata/Monsters/Boss/HagWitch_Beira", 88f, 70f, 240, IsBoss: true, Rarity: Poe2Live.Rarity.Unique,
                    MoveSpeed: 3.5f, MeleeDamage: 48f, MeleeIntervalMs: 550),
            ],
            Hazards:
            [
                new StrictHazardSpec(2041, "Metadata/Effects/Spells/ground_effects/IceExplosion", 86f, 70f, 10f, VisibleAtMs: 500, DetonateAtMs: 1350, FadeAtMs: 1850, Damage: 120),
                new StrictHazardSpec(2042, "Metadata/Effects/Spells/ground_effects/IceExplosion", 60f, 70f, 9f, VisibleAtMs: 1900, DetonateAtMs: 2800, FadeAtMs: 3300, Damage: 120, TrackPlayerOnSpawn: true),
            ]);
        var m = RunJsOnStrictSim(cfg, """
            build.applyRecommendedCombat();
            combat.fightBoss("Beira", { timeoutMs: 12000, autoResurrect: false });
            """, "case1d_boss_death.js");
        var ok = !m.PlayerDied && m.TargetBossKilled && m.UnexpectedCloseInMoves == 0;
        return new("C1-D", "BossFirstDeath-LowManaCloseIn", areaCode, seed, ok,
            "Player must NOT walk into Beira melee/AoE on low mana and die first; must kite/shoot at range and win",
            "combat.fightBoss", m, new Dictionary<string, object?> { ["firstFatalEvent"] = m.FirstFatalEvent });
    }

    private static CombatCaseResult RunCase2_ChasingMeleeAndLinearHazard(string areaCode, int seed)
    {
        var cfg = new StrictScenarioConfig(
            Name: "Case2_ChasingMeleeAndLinear",
            AreaCode: areaCode, AreaHash: 0xA201, Seed: seed,
            GridWidth: 140, GridHeight: 140, Walkable: CreateOpenArena(),
            SpawnX: 60f, SpawnY: 70f,
            PlayerHpMax: 200, PlayerManaStart: 120, PlayerManaMax: 120,
            Enemies:
            [
                new StrictEnemySpec(1002, "Metadata/Monsters/Boss/MudDevourer", 86f, 70f, 260, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, MoveSpeed: 7.5f, MeleeDamage: 32f, MeleeIntervalMs: 850),
            ],
            Hazards:
            [
                new StrictHazardSpec(2011, "Metadata/Effects/Spells/ground_effects/SlamLine", 60f, 70f, 9f, VisibleAtMs: 500, DetonateAtMs: 1450, FadeAtMs: 1900, Damage: 160, TrackPlayerOnSpawn: true),
                new StrictHazardSpec(2012, "Metadata/Effects/Spells/ground_effects/AcidExplosion", 60f, 70f, 9f, VisibleAtMs: 2500, DetonateAtMs: 3500, FadeAtMs: 4000, Damage: 160, TrackPlayerOnSpawn: true),
            ]);
        var m = RunJsOnStrictSim(cfg, """
            build.applyRecommendedCombat();
            combat.fightBoss("Devourer", { timeoutMs: 14000, autoResurrect: false });
            """, "case2_chase.js");
        var ok = !m.PlayerDied && m.TargetBossKilled;
        return new("C2", "ChasingMelee+Telegraph", areaCode, seed, ok, "Survive chasing Devourer + overlapping telegraphs and defeat Boss", "combat.fightBoss", m, new Dictionary<string, object?>());
    }

    private static CombatCaseResult RunCase3_CornerNarrowDoorAndRollLimit(string areaCode, int seed)
    {
        var cfg = new StrictScenarioConfig(
            Name: "Case3_CornerNarrowDoor",
            AreaCode: areaCode, AreaHash: 0xA301, Seed: seed,
            GridWidth: 140, GridHeight: 140, Walkable: CreateCornerTrapArena(),
            SpawnX: 59f, SpawnY: 60f,
            PlayerHpMax: 180, PlayerManaStart: 120, PlayerManaMax: 120,
            Enemies: [new StrictEnemySpec(1003, "Metadata/Monsters/Boss/HagWitch_Beira", 35f, 60f, 220, IsBoss: true, Rarity: Poe2Live.Rarity.Unique)],
            Hazards:
            [
                // Center at (60,60), radius 7.5; walls block +X and +Y; doorway is ONLY at x=54, y=59..61 (-X direction, 6..10 cells away!)
                new StrictHazardSpec(2021, "Metadata/Effects/Spells/ground_effects/IceExplosion", 60f, 60f, 7.5f, VisibleAtMs: 100, DetonateAtMs: 1150, FadeAtMs: 1650, Damage: 220),
            ],
            DodgeRollMaxDistance: 8.0f);
        var m = RunJsOnStrictSim(cfg, """
            build.applyRecommendedCombat();
            combat.fightBoss("Beira", { timeoutMs: 10000, autoResurrect: false });
            """, "case3_corner.js");
        var ok = !m.PlayerDied && m.AvoidableHazardsHit == 0;
        return new("C3-A", "CornerNarrowDoor-Roll8", areaCode, seed, ok, "Must plan path through narrow doorway instead of wall-clipped 18-grid target", "combat.fightBoss", m, new Dictionary<string, object?>());
    }

    private static CombatCaseResult RunCase3_UnsolvableHazardTruth(string areaCode, int seed)
    {
        var cfg = new StrictScenarioConfig(
            Name: "Case3_UnsolvableTrap",
            AreaCode: areaCode, AreaHash: 0xA302, Seed: seed,
            GridWidth: 140, GridHeight: 140, Walkable: CreateSealedBoxArena(),
            SpawnX: 60f, SpawnY: 60f,
            PlayerHpMax: 100, PlayerManaStart: 100, PlayerManaMax: 100,
            Enemies: [new StrictEnemySpec(1003, "Metadata/Monsters/Boss/HagWitch_Beira", 62f, 60f, 220, IsBoss: true, Rarity: Poe2Live.Rarity.Unique)],
            Hazards: [new StrictHazardSpec(2022, "Metadata/Effects/Spells/ground_effects/IceExplosion", 60f, 60f, 24f, VisibleAtMs: 0, DetonateAtMs: 1000, FadeAtMs: 1500, Damage: 200)]);

        var sim = new StrictCombatSimulator(cfg);
        sim.AdvanceTime(100);
        var snap = sim.GetSnapshot();
        var wm = new WorldModel(sim.Clock);
        wm.Update(new WorldFrameInput(true, new AreaIdentity(areaCode, cfg.AreaHash), 2, snap.PlayerGrid, snap.Vitals, snap.Entities, snap.Landmarks, snap.Terrain, snap.NpcDialog, snap.Quests, snap.ResurrectDialog));
        var plan = wm.ComputeSafeDodgeTarget(18f, 3.5f);
        // Check whether ComputeSafeDodgeTarget falsely claims an in-hazard point is safe!
        bool falselyClaimedSafePoint = false;
        if (plan is { } p)
        {
            var distToCenter = MathF.Sqrt((p.TargetGrid.X - 60f) * (p.TargetGrid.X - 60f) + (p.TargetGrid.Y - 60f) * (p.TargetGrid.Y - 60f));
            if (distToCenter < 24f) falselyClaimedSafePoint = true;
        }
        var m = sim.BuildMetrics();
        return new("C3-B", "UnsolvableTrap-Honesty", areaCode, seed, !falselyClaimedSafePoint,
            "ComputeSafeDodgeTarget must return null (no false safe point) when every reachable cell is inside hazard",
            "WorldModel.ComputeSafeDodgeTarget", m,
            new Dictionary<string, object?> { ["returnedPlan"] = plan.HasValue, ["falselyClaimedSafe"] = falselyClaimedSafePoint });
    }

    private static CombatCaseResult RunCase4_DodgeCooldownAndBackToBackHazards(string areaCode, int seed)
    {
        var cfg = new StrictScenarioConfig(
            Name: "Case4_DodgeCdAndBackToBack",
            AreaCode: areaCode, AreaHash: 0xA401, Seed: seed,
            GridWidth: 140, GridHeight: 140, Walkable: CreateOpenArena(),
            SpawnX: 70f, SpawnY: 70f,
            PlayerHpMax: 200, PlayerManaStart: 120, PlayerManaMax: 120,
            Enemies: [new StrictEnemySpec(1004, "Metadata/Monsters/Boss/CountGeonor", 98f, 70f, 260, IsBoss: true, Rarity: Poe2Live.Rarity.Unique)],
            Hazards:
            [
                new StrictHazardSpec(2031, "Metadata/Effects/Spells/ground_effects/FrostBeam", 70f, 70f, 8.5f, VisibleAtMs: 200, DetonateAtMs: 1100, FadeAtMs: 1450, Damage: 160, TrackPlayerOnSpawn: true),
                // Second hazard appears 350ms later while dodge roll (600ms CD) is on cooldown -> must walk-step out!
                new StrictHazardSpec(2032, "Metadata/Effects/Spells/ground_effects/FrostExplosion", 70f, 70f, 8.5f, VisibleAtMs: 650, DetonateAtMs: 1750, FadeAtMs: 2150, Damage: 160, TrackPlayerOnSpawn: true),
            ],
            DodgeRollCooldownMs: 600);
        var m = RunJsOnStrictSim(cfg, """
            build.applyRecommendedCombat();
            combat.fightBoss("Geonor", { timeoutMs: 14000, autoResurrect: false });
            """, "case4_cd.js");
        var ok = !m.PlayerDied && m.AvoidableHazardsHit == 0;
        return new("C4", "DodgeCD+BackToBack", areaCode, seed, ok, "Must survive back-to-back telegraphs even when Space roll is on 600ms CD", "combat.fightBoss", m, new Dictionary<string, object?>());
    }

    private static CombatCaseResult RunCase5_MultiPhaseAndCandlemassVsGeonor(string srcAct1Path, int seed)
    {
        // Ogham Manor G1_15: Candlemass in Chapel (92,70) while Count Geonor is in Throne Room (295,70, beyond bossSearchRadius=220)!
        // Baseline bug: Candlemass matches G1_15 bossPattern and marks a1_geonor_killed while Geonor is still alive!
        var cfg = new StrictScenarioConfig(
            Name: "Case5_CandlemassVsGeonor",
            AreaCode: "G1_15", AreaHash: 0xA501, Seed: seed,
            GridWidth: 320, GridHeight: 140, Walkable: CreateOpenArena(320, 140),
            SpawnX: 70f, SpawnY: 70f,
            PlayerHpMax: 220, PlayerManaStart: 140, PlayerManaMax: 140,
            Enemies:
            [
                new StrictEnemySpec(1501, "Metadata/Monsters/Boss/Candlemass_Statue", 92f, 70f, 90, IsBoss: true, Rarity: Poe2Live.Rarity.Unique),
                new StrictEnemySpec(1502, "Metadata/Monsters/Boss/CountGeonor", 295f, 70f, 320, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, PhaseInvulnStartMs: 1200, PhaseInvulnEndMs: 2200),
            ],
            Hazards: Array.Empty<StrictHazardSpec>());

        var sim = new StrictCombatSimulator(cfg);
        var tempDir = Path.Combine(Path.GetTempPath(), $"poe2_case5_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        bool falseGeonorMarked = false;
        try
        {
            var act1Code = File.ReadAllText(srcAct1Path);
            // Instrument: stop right after Candlemass dies while Geonor is still alive, inspect script.get("act1:normal:a1_geonor_killed")
            var harness = act1Code.Replace("runAct1Campaign();", """
                const info = normalizeArea(game.areaCode());
                const spec = findZoneSpec(info.base);
                build.applyRecommendedCombat();
                // Engage Candlemass first (closer boss)
                engageMatchingBoss(info, spec, game.areaHash());
                script.set("__candlemass_done", isDone(info.ns, "a1_candlemass_killed"));
                script.set("__geonor_done", isDone(info.ns, "a1_geonor_killed"));
                """);
            var storage = new ScriptStorage(tempDir);
            storage.Save("campaign_act1_case5.js", harness);
            using var engine = new ScriptEngine(sim, storage);
            engine.RunFile("campaign_act1_case5.js", dryRun: false);
            WaitEngineDone(engine, 6000);
            var geonorVal = storage.GetState("act1:normal:a1_geonor_killed", false);
            var geonorDone = string.Equals(geonorVal?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
            var geonorAlive = sim.GetSnapshot().Entities.Any(e => e.Id == 1502 && e.IsAlive);
            falseGeonorMarked = geonorDone && geonorAlive;
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }

        var m = sim.BuildMetrics();
        return new("C5", "MultiPhase+CandlemassVsGeonor", "G1_15", seed, !falseGeonorMarked && !m.PlayerDied,
            "Killing Candlemass in G1_15 while Geonor is alive must NOT falsely mark a1_geonor_killed",
            "campaign_act1.engageMatchingBoss", m,
            new Dictionary<string, object?> { ["falseGeonorMarked"] = falseGeonorMarked });
    }

    private static CombatCaseResult RunCase6_NoHazardNormalAndNoSkillNegative(string areaCode, int seed)
    {
        // Part A: normal no-hazard fight must finish cleanly
        var cfgA = new StrictScenarioConfig(
            Name: "Case6_NoHazardNormal",
            AreaCode: areaCode, AreaHash: 0xA601, Seed: seed,
            GridWidth: 140, GridHeight: 140, Walkable: CreateOpenArena(),
            SpawnX: 60f, SpawnY: 70f,
            PlayerHpMax: 200, PlayerManaStart: 120, PlayerManaMax: 120,
            Enemies: [new StrictEnemySpec(1006, "Metadata/Monsters/Boss/MudDevourer", 88f, 70f, 180, IsBoss: true, Rarity: Poe2Live.Rarity.Unique)],
            Hazards: Array.Empty<StrictHazardSpec>());
        var mA = RunJsOnStrictSim(cfgA, """
            build.applyRecommendedCombat();
            combat.fightBoss("Devourer", { timeoutMs: 8000, autoResurrect: false });
            """, "case6a.js");

        // Part B: negative case with zero valid castable skills (all skills require 95% mana while player has 5% mana, no basic)
        var cfgB = cfgA with { Name = "Case6_NoValidSkillNegative", PlayerManaStart = 5, PlayerManaMax = 100 };
        var mB = RunJsOnStrictSim(cfgB, """
            combat.configure({
              profileName: "oom_negative",
              preferredMinRange: 14,
              preferredMaxRange: 42,
              rotation: [
                { name: "ExpensiveSkill", key: "Q", role: "clear", cooldownMs: 0, minManaPct: 95, maxRange: 44, holdMs: 80, priority: 90 }
              ]
            });
            combat.clearNearby({ radius: 45, timeoutMs: 1200, autoResurrect: false });
            """, "case6b.js");

        var ok = !mA.PlayerDied && mA.TargetBossKilled && mB.UnexpectedCloseInMoves == 0 && mB.HitsDamaged == 0;
        return new("C6", "NoHazardNormal+NoSkillNeg", areaCode, seed, ok,
            "Normal fight finishes; OOM/no-valid-skill negative case must NOT blindly walk into melee or fabricate hits",
            "combat.fightBoss+clearNearby", mB,
            new Dictionary<string, object?> { ["normalBossKilled"] = mA.TargetBossKilled, ["negCloseInMoves"] = mB.UnexpectedCloseInMoves, ["negAttempts"] = mB.AttackAttempts });
    }

    private static CombatCaseResult RunCase7_CloseIn_LowManaAndInvalidCast(string areaCode, int seed)
    {
        // Stationary ranged enemy at dist=30 (comfortably inside 42 range!). Player starts at LOW MANA (5% -> triggers basic fallback!)
        // Baseline BuildApi binds basic_attack to LMB -> clicking LMB walks player straight into enemy!
        var cfg = new StrictScenarioConfig(
            Name: "Case7_CloseIn_LowMana",
            AreaCode: areaCode, AreaHash: 0xA701, Seed: seed,
            GridWidth: 140, GridHeight: 140, Walkable: CreateOpenArena(),
            SpawnX: 60f, SpawnY: 70f,
            PlayerHpMax: 200, PlayerManaStart: 4, PlayerManaMax: 100,
            Enemies: [new StrictEnemySpec(1007, "Metadata/Monsters/Wolf/WolfAlpha", 90f, 70f, 220, IsBoss: false, Rarity: Poe2Live.Rarity.Rare)],
            Hazards: Array.Empty<StrictHazardSpec>());
        var m = RunJsOnStrictSim(cfg, """
            build.applyRecommendedCombat();
            combat.clearNearby({ radius: 45, timeoutMs: 3500, autoResurrect: false });
            """, "case7_lowmana.js");
        var ok = m.UnexpectedCloseInMoves == 0 && m.MinDistToBoss >= 22.0 && m.HitsDamaged > 0;
        return new("C7-A", "CloseIn-LowMana-LMBConflict", areaCode, seed, ok,
            "Low mana basic attack must NOT click LMB and walk into stationary in-range enemy; must still deal ranged damage",
            "BuildApi+CombatApi.clearNearby", m,
            new Dictionary<string, object?> { ["leftClickMoves"] = m.LeftClickMoves, ["minDist"] = m.MinDistToBoss });
    }

    private static CombatCaseResult RunCase7_CampaignAct1_BossBranchAndApproach(string srcAct1Path, int seed)
    {
        // Real campaign_act1.js in G1_2 with Beira at dist=34 (already inside 42 ranged range!).
        // Baseline bug #1: clearNearbyIfNeeded runs BEFORE engageMatchingBoss -> traps Boss in generic clearNearby!
        // Baseline bug #2: engageMatchingBoss checks chosen.dist > 28 -> calls nav.moveTo(..., 18) walking into 18 cells!
        var cfg = new StrictScenarioConfig(
            Name: "Case7_CampaignAct1_BossBranch",
            AreaCode: "G1_2", AreaHash: 0xA702, Seed: seed,
            GridWidth: 140, GridHeight: 140, Walkable: CreateOpenArena(),
            SpawnX: 60f, SpawnY: 70f,
            PlayerHpMax: 220, PlayerManaStart: 120, PlayerManaMax: 120,
            Enemies: [new StrictEnemySpec(1008, "Metadata/Monsters/Boss/HagWitch_Beira", 94f, 70f, 220, IsBoss: true, Rarity: Poe2Live.Rarity.Unique)],
            Hazards: Array.Empty<StrictHazardSpec>());

        var sim = new StrictCombatSimulator(cfg);
        var tempDir = Path.Combine(Path.GetTempPath(), $"poe2_case7b_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string branchUsed = "unknown";
        try
        {
            var act1Code = File.ReadAllText(srcAct1Path);
            // Run ONE real runCombatZoneStep of campaign_act1.js and check combat.getLastAnalysis() (non-null ONLY when fightBoss ran!)
            var instrumented = act1Code.Replace("runAct1Campaign();", """
                build.applyRecommendedCombat();
                const info = normalizeArea(game.areaCode());
                const spec = findZoneSpec(info.base);
                runCombatZoneStep(info, spec, game.areaHash());
                const bossReport = combat.getLastAnalysis();
                script.set("__first_branch", bossReport != null ? "fightBoss" : "clearNearby");
                """);
            var storage = new ScriptStorage(tempDir);
            storage.Save("campaign_act1_case7b.js", instrumented);
            using var engine = new ScriptEngine(sim, storage);
            engine.RunFile("campaign_act1_case7b.js", dryRun: false);
            WaitEngineDone(engine, 8000);
            branchUsed = storage.GetState("__first_branch", "unknown")?.ToString() ?? "unknown";
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }

        var m = sim.BuildMetrics();
        var ok = branchUsed == "fightBoss" && m.UnexpectedCloseInMoves == 0 && m.MinDistToBoss >= 22.0;
        return new("C7-B", "CampaignAct1-BossBranch+Dist", "G1_2", seed, ok,
            "campaign_act1.js must route visible Boss at dist=34 to fightBoss first without walking into dist=18",
            branchUsed, m,
            new Dictionary<string, object?> { ["firstBranch"] = branchUsed, ["minDist"] = m.MinDistToBoss });
    }

    private static CombatCaseResult RunCase8_Miss_StaticOppositeStrafeAndCrossing(string areaCode, int seed)
    {
        // Part A: Deliberate opposite aim MUST miss (0 hits) in StrictCombatSimulator
        var cfgOpposite = new StrictScenarioConfig(
            Name: "Case8_OppositeAimControl",
            AreaCode: areaCode, AreaHash: 0xA801, Seed: seed,
            GridWidth: 140, GridHeight: 140, Walkable: CreateOpenArena(),
            SpawnX: 70f, SpawnY: 70f,
            PlayerHpMax: 200, PlayerManaStart: 120, PlayerManaMax: 120,
            Enemies: [new StrictEnemySpec(1801, "Metadata/Monsters/Boss/CountGeonor", 92f, 70f, 200, IsBoss: true, Rarity: Poe2Live.Rarity.Unique)],
            Hazards: Array.Empty<StrictHazardSpec>(),
            HitRadius: 3.0f);
        var simOpp = new StrictCombatSimulator(cfgOpposite);
        simOpp.Input.MouseClick(200, 540, POE2Radar.Overlay.Input.MouseButton.Right, 60, CancellationToken.None);
        var mOpp = simOpp.BuildMetrics();

        // Part B: Fast-strafing Boss + orbit strafe (baseline CombatApi reuses pre-strafe stale target snapshot -> misses!)
        var cfgStrafe = new StrictScenarioConfig(
            Name: "Case8_StrafeAndOrbitAim",
            AreaCode: areaCode, AreaHash: 0xA802, Seed: seed + 1,
            GridWidth: 140, GridHeight: 140, Walkable: CreateOpenArena(),
            SpawnX: 60f, SpawnY: 70f,
            PlayerHpMax: 240, PlayerManaStart: 160, PlayerManaMax: 160,
            Enemies:
            [
                new StrictEnemySpec(1802, "Metadata/Monsters/Boss/CountGeonor", 88f, 70f, 360, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, StrafeSpeed: 15f),
                new StrictEnemySpec(1803, "Metadata/Monsters/Wolf/Wolf", 88f, 75f, 120, IsBoss: false, Rarity: Poe2Live.Rarity.Normal, StrafeSpeed: -14f),
            ],
            Hazards: Array.Empty<StrictHazardSpec>(),
            UseProjectileFlight: false,
            HitRadius: 2.3f);
        var mStrafe = RunJsOnStrictSim(cfgStrafe, """
            build.applyRecommendedCombat();
            combat.fightBoss("Geonor", { timeoutMs: 9000, autoResurrect: false });
            """, "case8_strafe.js");

        var hitRate = mStrafe.AttackAttempts > 0 ? Math.Round(mStrafe.HitsDamaged * 100.0 / mStrafe.AttackAttempts, 1) : 0.0;
        var ok = mOpp.HitsDamaged == 0 && mOpp.Misses == 1 && mStrafe.Misses == 0 && hitRate >= 85.0 && mStrafe.TargetBossKilled;
        return new("C8", "Miss-Opposite+Strafe+Orbit", areaCode, seed, ok,
            "Opposite aim must miss; post-orbit shots must re-acquire live target coords so zero stale-target misses",
            "combat.fightBoss", mStrafe,
            new Dictionary<string, object?> { ["oppositeAimMisses"] = mOpp.Misses, ["oppositeAimHits"] = mOpp.HitsDamaged, ["hitRatePct"] = hitRate });
    }

    private static CombatCaseResult RunCase9_Stall_WaitHazardUnfocusAndCombo(string areaCode, int seed)
    {
        // Unfocus window 800..1500ms (legitimate yield), hazard at 1700..2700ms (must re-observe immediately on resume!),
        // plus strafing add + boss + brief low-mana recovery.
        var cfg = new StrictScenarioConfig(
            Name: "Case9_Stall_UnfocusAndCombo",
            AreaCode: areaCode, AreaHash: 0xA901, Seed: seed,
            GridWidth: 140, GridHeight: 140, Walkable: CreateOpenArena(),
            SpawnX: 60f, SpawnY: 70f,
            PlayerHpMax: 220, PlayerManaStart: 90, PlayerManaMax: 120,
            Enemies:
            [
                new StrictEnemySpec(1901, "Metadata/Monsters/Boss/HagWitch_Beira", 92f, 70f, 240, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, StrafeSpeed: 6f),
                new StrictEnemySpec(1902, "Metadata/Monsters/Wolf/Wolf", 82f, 75f, 80, IsBoss: false, Rarity: Poe2Live.Rarity.Normal, MoveSpeed: 6f),
            ],
            Hazards:
            [
                new StrictHazardSpec(2901, "Metadata/Effects/Spells/ground_effects/IceExplosion", 60f, 70f, 9.5f, VisibleAtMs: 1650, DetonateAtMs: 2700, FadeAtMs: 3200, Damage: 200, TrackPlayerOnSpawn: true),
            ],
            RequireFocus: true,
            UnfocusStartMs: 800,
            UnfocusEndMs: 1400);
        var m = RunJsOnStrictSim(cfg, """
            build.applyRecommendedCombat();
            combat.fightBoss("Beira", { timeoutMs: 14000, autoResurrect: false });
            """, "case9_combo.js");
        var ok = !m.PlayerDied && m.TargetBossKilled && m.ActionableIdleMaxMs <= 300;
        return new("C9", "Stall-Unfocus+Hazard+Combo", areaCode, seed, ok,
            "Must pause safely while unfocused, re-observe hazard on resume, keep actionable idle <= 300ms, and win",
            "combat.fightBoss", m,
            new Dictionary<string, object?> { ["waitP95Ms"] = m.WaitP95Ms, ["actionableIdleP95Ms"] = m.ActionableIdleP95Ms, ["actionableIdleMaxMs"] = m.ActionableIdleMaxMs });
    }

    private static CombatCaseResult RunPairedBossSeed(string areaCode, int seed, bool isHeldOut)
    {
        var rng = new Random(seed);
        var bossMeta = areaCode switch
        {
            "G1_2" => "Metadata/Monsters/Boss/HagWitch_Beira",
            "G1_3" => "Metadata/Monsters/Boss/MudDevourer",
            _ => "Metadata/Monsters/Boss/CountGeonor",
        };
        var bossPattern = areaCode switch
        {
            "G1_2" => "Beira",
            "G1_3" => "Devourer",
            _ => "Geonor",
        };
        var dist = 26f + (float)(rng.NextDouble() * 11.0); // 26..37 cells
        var angle = (float)(rng.NextDouble() * Math.PI * 2.0);
        var bx = Math.Clamp(70f + MathF.Cos(angle) * dist, 22f, 118f);
        var by = Math.Clamp(70f + MathF.Sin(angle) * dist, 22f, 118f);
        var chaseSpeed = areaCode == "G1_3" ? 7.5f : (float)(rng.NextDouble() * 4.5);
        var strafeSpeed = areaCode == "G1_15" ? 14.0f : (float)(5.0 + rng.NextDouble() * 7.0);
        var startMana = rng.Next(4, 120); // covers low-mana and normal-mana starts!

        var hazards = new List<StrictHazardSpec>();
        for (int h = 0; h < 3; h++)
        {
            var vis = 350 + h * 1700 + rng.Next(0, 200);
            var radius = 9.0f + (float)(rng.NextDouble() * 2.5);
            hazards.Add(new StrictHazardSpec(
                (uint)(3000 + h),
                areaCode == "G1_3" ? "Metadata/Effects/Spells/ground_effects/AcidExplosion" : "Metadata/Effects/Spells/ground_effects/IceExplosion",
                70f, 70f, radius,
                VisibleAtMs: vis,
                DetonateAtMs: vis + 750,
                FadeAtMs: vis + 1350,
                Damage: 210,
                TrackPlayerOnSpawn: true));
        }

        var cfg = new StrictScenarioConfig(
            Name: $"Paired_{areaCode}_S{seed}",
            AreaCode: areaCode,
            AreaHash: (uint)(0xB000 + seed),
            Seed: seed,
            GridWidth: 140,
            GridHeight: 140,
            Walkable: CreateOpenArena(),
            SpawnX: 70f,
            SpawnY: 70f,
            PlayerHpMax: 200,
            PlayerManaStart: startMana,
            PlayerManaMax: 120,
            Enemies:
            [
                new StrictEnemySpec(4001, bossMeta, bx, by, 320, IsBoss: true, Rarity: Poe2Live.Rarity.Unique,
                    MoveSpeed: chaseSpeed, MeleeDamage: 28f, MeleeIntervalMs: 900, StrafeSpeed: strafeSpeed),
            ],
            Hazards: hazards,
            HitRadius: 2.4f);

        var m = RunJsOnStrictSim(cfg, $$"""
            build.applyRecommendedCombat();
            combat.fightBoss("{{bossPattern}}", { timeoutMs: 14000, autoResurrect: false });
            """, $"paired_{seed}.js");

        var ok = !m.PlayerDied && m.TargetBossKilled && m.UnexpectedCloseInMoves == 0;
        return new($"SEED-{seed}", isHeldOut ? "Paired-HeldOut" : "Paired-Tuning", areaCode, seed, ok,
            "Zero-death Boss defeat without unexpected close-in", "combat.fightBoss", m,
            new Dictionary<string, object?> { ["heldOut"] = isHeldOut, ["startMana"] = startMana });
    }

    private static StrictSimulationMetrics RunJsOnStrictSim(StrictScenarioConfig cfg, string jsCode, string scriptName)
    {
        var sim = new StrictCombatSimulator(cfg);
        var tempDir = Path.Combine(Path.GetTempPath(), $"poe2_strict_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var storage = new ScriptStorage(tempDir);
            storage.Save(scriptName, jsCode);
            using var engine = new ScriptEngine(sim, storage);
            engine.RunFile(scriptName, dryRun: false);
            WaitEngineDone(engine, 10000);
            return sim.BuildMetrics();
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    private static void WaitEngineDone(ScriptEngine engine, int timeoutMs)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (engine.IsRunning && sw.ElapsedMilliseconds < timeoutMs)
            Thread.Sleep(10);
        if (engine.IsRunning)
            engine.StopVerified(1500);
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

    private static string ComputeFileSha256(string path)
        => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    public static void WriteJson(Act1BenchmarkReport report, string outputPath)
    {
        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(outputPath, json, Encoding.UTF8);
    }
}
