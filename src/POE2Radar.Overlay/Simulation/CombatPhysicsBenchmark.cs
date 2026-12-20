using System.Text;
using System.Text.Json;
using POE2Radar.Core.Game;
using POE2Radar.Overlay.Scripting;

namespace POE2Radar.Overlay.Simulation;

public sealed record PhysicsDiagnosticReport(
    string Label,
    string GeneratedAtUtc,
    int PassedCount,
    int TotalCount,
    IReadOnlyList<CombatCaseResult> Cases);

/// <summary>
/// Phase 1 strict physics &amp; evidence diagnostic suite:
/// linear projectile flight (stationary, constant strafe, crossing, sudden stop, reversal,
/// pillar occlusion, player moving, delayed snapshot), unified clock budget overshoot check,
/// independent scenario-owned skill bars (empty T, movement skill on T), and Boss temporary
/// snapshot absence honesty check.
/// </summary>
public static class CombatPhysicsBenchmark
{
    public static byte[] CreatePillarArena(int w = 140, int h = 140)
    {
        var g = Act1CombatBenchmark.CreateOpenArena(w, h, 2);
        // Place a solid 4x12 pillar at x=73..76, y=64..76 directly blocking LOS between (60,70) and (88,70)
        for (int y = 64; y <= 76; y++)
            for (int x = 73; x <= 76; x++)
                g[y * w + x] = 0;
        return g;
    }

    public static PhysicsDiagnosticReport RunSuite(string label)
    {
        var cases = new List<CombatCaseResult>
        {
            RunP1_C8_ProjectileFlight_Seed802(),
            RunP1_StationaryProjectile(),
            RunP1_SuddenStopProjectile(),
            RunP1_PeriodicReverseProjectile(),
            RunP1_WallOccludedProjectile(),
            RunP1_DelayedSnapshotProjectile(),
            RunP1_SkillBarEmptyT_NoFabricatedHit(),
            RunP1_SkillBarMovementOnT_NotAttack(),
            RunP1_BossTempMissing_NoFalseVictory(),
        };

        return new PhysicsDiagnosticReport(
            Label: label,
            GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
            PassedCount: cases.Count(c => c.PassedExpectation),
            TotalCount: cases.Count,
            Cases: cases);
    }

    /// <summary>
    /// Exact C8 projectile flight setup from audit: seed 802, dist 28, strafe 15 &amp; -14 (true crossing),
    /// projectile speed 68, hit radius 2.3, 9s unified-clock budget (must NEVER run to 20.128s).
    /// </summary>
    public static CombatCaseResult RunP1_C8_ProjectileFlight_Seed802()
    {
        var cfg = new StrictScenarioConfig(
            Name: "P1_C8_Flight_Seed802",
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
            UseProjectileFlight: true,
            ProjectileSpeed: 68f,
            HitRadius: 2.3f,
            BudgetMs: 9000);

        var m = RunJs(cfg, """
            build.applyRecommendedCombat();
            combat.fightBoss("Geonor", { timeoutMs: 9000, autoResurrect: false });
            """, "p1_c8_flight.js");

        var hitRate = m.AttackAttempts > 0 ? Math.Round(m.HitsDamaged * 100.0 / m.AttackAttempts, 1) : 0.0;
        var clockBounded = m.TotalVirtualMs <= 9600; // 9000ms budget + <= 600ms single non-interruptible step overshoot
        var ok = clockBounded && m.TargetsCrossed && m.TargetBossKilled && !m.PlayerDied && m.UnexpectedCloseInMoves == 0 && hitRate >= 65.0;
        return new("P1-C8-FLIGHT", "ProjectileFlight-StrafeCrossing-Seed802", "G1_15", 802, ok,
            "Unified clock <=9.6s, bidirectional crossing observed, boss killed within 9s budget with >=65% hit rate and 0 unexpected close-ins",
            "combat.fightBoss", m,
            new Dictionary<string, object?>
            {
                ["hitRatePct"] = hitRate,
                ["clockBounded"] = clockBounded,
                ["deadlineOvershootMs"] = m.DeadlineOvershootMs,
                ["targetsCrossed"] = m.TargetsCrossed,
                ["inFlightUnresolved"] = m.InFlightUnresolved,
                ["playerMovedCloserCells"] = m.PlayerMovedCloserCells,
                ["enemyChasedCloserCells"] = m.EnemyChasedCloserCells,
            });
    }

    public static CombatCaseResult RunP1_StationaryProjectile()
    {
        var cfg = new StrictScenarioConfig(
            Name: "P1_StationaryProjectile",
            AreaCode: "G1_2",
            AreaHash: 0xC810,
            Seed: 810,
            GridWidth: 140,
            GridHeight: 140,
            Walkable: Act1CombatBenchmark.CreateOpenArena(),
            SpawnX: 60f,
            SpawnY: 70f,
            PlayerHpMax: 200,
            PlayerManaStart: 140,
            PlayerManaMax: 140,
            Enemies: [new StrictEnemySpec(2101, "Metadata/Monsters/Boss/HagWitch_Beira", 88f, 70f, 220, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, StrafeSpeed: 0f)],
            Hazards: Array.Empty<StrictHazardSpec>(),
            UseProjectileFlight: true,
            ProjectileSpeed: 68f,
            HitRadius: 2.3f,
            BudgetMs: 9000);

        var m = RunJs(cfg, """
            build.applyRecommendedCombat();
            combat.fightBoss("Beira", { timeoutMs: 9000, autoResurrect: false });
            """, "p1_stationary.js");

        var hitRate = m.AttackAttempts > 0 ? Math.Round(m.HitsDamaged * 100.0 / m.AttackAttempts, 1) : 0.0;
        var ok = m.TargetBossKilled && !m.PlayerDied && hitRate >= 90.0 && m.UnexpectedCloseInMoves == 0;
        return new("P1-STATIONARY", "ProjectileFlight-Stationary", "G1_2", 810, ok,
            "Stationary projectile target must be killed with >=90% hit rate",
            "combat.fightBoss", m,
            new Dictionary<string, object?> { ["hitRatePct"] = hitRate });
    }

    public static CombatCaseResult RunP1_SuddenStopProjectile()
    {
        var cfg = new StrictScenarioConfig(
            Name: "P1_SuddenStopProjectile",
            AreaCode: "G1_15",
            AreaHash: 0xC811,
            Seed: 811,
            GridWidth: 140,
            GridHeight: 140,
            Walkable: Act1CombatBenchmark.CreateOpenArena(),
            SpawnX: 60f,
            SpawnY: 70f,
            PlayerHpMax: 220,
            PlayerManaStart: 160,
            PlayerManaMax: 160,
            Enemies:
            [
                new StrictEnemySpec(2102, "Metadata/Monsters/Boss/CountGeonor", 88f, 65f, 300, IsBoss: true, Rarity: Poe2Live.Rarity.Unique,
                    StrafeSpeed: 13f, StrafePattern: SimStrafePattern.SuddenStop, StrafeStopAtMs: 900),
            ],
            Hazards: Array.Empty<StrictHazardSpec>(),
            UseProjectileFlight: true,
            ProjectileSpeed: 68f,
            HitRadius: 2.3f,
            BudgetMs: 9000);

        var m = RunJs(cfg, """
            build.applyRecommendedCombat();
            combat.fightBoss("Geonor", { timeoutMs: 9000, autoResurrect: false });
            """, "p1_sudden_stop.js");

        var hitRate = m.AttackAttempts > 0 ? Math.Round(m.HitsDamaged * 100.0 / m.AttackAttempts, 1) : 0.0;
        var ok = m.TargetBossKilled && !m.PlayerDied && hitRate >= 65.0 && m.TotalVirtualMs <= 9600;
        return new("P1-STOP", "ProjectileFlight-SuddenStop", "G1_15", 811, ok,
            "Strafing target that stops suddenly must be re-acquired and killed within budget",
            "combat.fightBoss", m,
            new Dictionary<string, object?> { ["hitRatePct"] = hitRate });
    }

    public static CombatCaseResult RunP1_PeriodicReverseProjectile()
    {
        var cfg = new StrictScenarioConfig(
            Name: "P1_PeriodicReverseProjectile",
            AreaCode: "G1_15",
            AreaHash: 0xC812,
            Seed: 812,
            GridWidth: 140,
            GridHeight: 140,
            Walkable: Act1CombatBenchmark.CreateOpenArena(),
            SpawnX: 60f,
            SpawnY: 70f,
            PlayerHpMax: 220,
            PlayerManaStart: 160,
            PlayerManaMax: 160,
            Enemies:
            [
                new StrictEnemySpec(2103, "Metadata/Monsters/Boss/CountGeonor", 88f, 70f, 300, IsBoss: true, Rarity: Poe2Live.Rarity.Unique,
                    StrafeSpeed: 12f, StrafePattern: SimStrafePattern.PeriodicReverse, StrafeReverseIntervalMs: 750),
            ],
            Hazards: Array.Empty<StrictHazardSpec>(),
            UseProjectileFlight: true,
            ProjectileSpeed: 68f,
            HitRadius: 2.3f,
            BudgetMs: 10000);

        var m = RunJs(cfg, """
            build.applyRecommendedCombat();
            combat.fightBoss("Geonor", { timeoutMs: 10000, autoResurrect: false });
            """, "p1_reverse.js");

        var hitRate = m.AttackAttempts > 0 ? Math.Round(m.HitsDamaged * 100.0 / m.AttackAttempts, 1) : 0.0;
        var ok = m.TargetBossKilled && !m.PlayerDied && hitRate >= 55.0 && m.TotalVirtualMs <= 10600;
        return new("P1-REVERSE", "ProjectileFlight-PeriodicReverse", "G1_15", 812, ok,
            "Reversing zig-zag boss must be killed within 10s budget",
            "combat.fightBoss", m,
            new Dictionary<string, object?> { ["hitRatePct"] = hitRate });
    }

    public static CombatCaseResult RunP1_WallOccludedProjectile()
    {
        // First prove raw shot through pillar is blocked_by_wall, then prove strategy repositions around pillar to kill
        var arena = CreatePillarArena();
        var cfgBlocked = new StrictScenarioConfig(
            Name: "P1_WallOccluded_RawShot",
            AreaCode: "G1_2", AreaHash: 0xC813, Seed: 813,
            GridWidth: 140, GridHeight: 140, Walkable: arena,
            SpawnX: 60f, SpawnY: 70f,
            PlayerHpMax: 200, PlayerManaStart: 120, PlayerManaMax: 120,
            Enemies: [new StrictEnemySpec(2104, "Metadata/Monsters/Boss/HagWitch_Beira", 88f, 70f, 200, IsBoss: true, Rarity: Poe2Live.Rarity.Unique)],
            Hazards: Array.Empty<StrictHazardSpec>(),
            UseProjectileFlight: true, ProjectileSpeed: 68f, HitRadius: 2.3f);

        var simRaw = new StrictCombatSimulator(cfgBlocked);
        // Shoot straight East through pillar at x=73..76
        simRaw.Input.MouseClick(1500, 540, POE2Radar.Overlay.Input.MouseButton.Right, 50, CancellationToken.None);
        simRaw.AdvanceTime(700);
        var mRaw = simRaw.BuildMetrics();
        var rawBlocked = mRaw.HitsDamaged == 0 && mRaw.AttackTraces.Any(t => t.Note == "blocked_by_wall");

        var cfgStrat = cfgBlocked with { Name = "P1_WallOccluded_Strategy", BudgetMs = 12000 };
        var mStrat = RunJs(cfgStrat, """
            build.applyRecommendedCombat();
            combat.fightBoss("Beira", { timeoutMs: 12000, autoResurrect: false });
            """, "p1_occluded.js");

        var ok = rawBlocked && mStrat.TargetBossKilled && !mStrat.PlayerDied;
        return new("P1-OCCLUDED", "ProjectileFlight-WallOcclusion", "G1_2", 813, ok,
            "Raw shot through pillar must be blocked_by_wall; strategy must reposition around pillar and kill boss",
            "combat.fightBoss", mStrat,
            new Dictionary<string, object?> { ["rawBlockedByWall"] = rawBlocked, ["wallMisses"] = mStrat.AttackTraces.Count(t => t.Note == "blocked_by_wall") });
    }

    public static CombatCaseResult RunP1_DelayedSnapshotProjectile()
    {
        var cfg = new StrictScenarioConfig(
            Name: "P1_DelayedSnapshot",
            AreaCode: "G1_15",
            AreaHash: 0xC814,
            Seed: 814,
            GridWidth: 140,
            GridHeight: 140,
            Walkable: Act1CombatBenchmark.CreateOpenArena(),
            SpawnX: 60f,
            SpawnY: 70f,
            PlayerHpMax: 220,
            PlayerManaStart: 160,
            PlayerManaMax: 160,
            Enemies: [new StrictEnemySpec(2105, "Metadata/Monsters/Boss/CountGeonor", 88f, 70f, 260, IsBoss: true, Rarity: Poe2Live.Rarity.Unique, StrafeSpeed: 10f)],
            Hazards: Array.Empty<StrictHazardSpec>(),
            UseProjectileFlight: true,
            ProjectileSpeed: 68f,
            HitRadius: 2.3f,
            SnapshotDelayMs: 100,
            BudgetMs: 10000);

        var m = RunJs(cfg, """
            build.applyRecommendedCombat();
            combat.fightBoss("Geonor", { timeoutMs: 10000, autoResurrect: false });
            """, "p1_delayed.js");

        var hitRate = m.AttackAttempts > 0 ? Math.Round(m.HitsDamaged * 100.0 / m.AttackAttempts, 1) : 0.0;
        var ok = m.TargetBossKilled && !m.PlayerDied && hitRate >= 55.0;
        return new("P1-DELAYED-SNAP", "ProjectileFlight-DelayedSnapshot100ms", "G1_15", 814, ok,
            "100ms delayed snapshot must still track and kill strafing boss within 10s",
            "combat.fightBoss", m,
            new Dictionary<string, object?> { ["hitRatePct"] = hitRate });
    }

    public static CombatCaseResult RunP1_SkillBarEmptyT_NoFabricatedHit()
    {
        var bar = new Dictionary<string, SimSkillSlot>(StringComparer.OrdinalIgnoreCase)
        {
            ["RMB"] = new("LightningArrow", ManaCost: 15, CooldownMs: 0, SimSkillDelivery.InstantPoint, HitRadius: 2.5f, Range: 46f, Damage: 45),
            ["Q"] = new("LightningRod", ManaCost: 18, CooldownMs: 600, SimSkillDelivery.GroundAoE, HitRadius: 3.0f, Range: 46f, Damage: 45),
            ["T"] = new("Empty", ManaCost: 0, CooldownMs: 0, SimSkillDelivery.InstantPoint, IsEmpty: true, EmptyOrBlockedReason: "slot_T_is_empty"),
        };
        var cfg = new StrictScenarioConfig(
            Name: "P1_SkillBar_EmptyT",
            AreaCode: "G1_2", AreaHash: 0xC815, Seed: 815,
            GridWidth: 140, GridHeight: 140, Walkable: Act1CombatBenchmark.CreateOpenArena(),
            SpawnX: 60f, SpawnY: 70f,
            PlayerHpMax: 200, PlayerManaStart: 4, PlayerManaMax: 100,
            Enemies: [new StrictEnemySpec(2106, "Metadata/Monsters/Wolf/WolfAlpha", 88f, 70f, 180, IsBoss: false, Rarity: Poe2Live.Rarity.Rare)],
            Hazards: Array.Empty<StrictHazardSpec>(),
            SkillBar: bar,
            BudgetMs: 2500);

        var m = RunJs(cfg, """
            build.applyRecommendedCombat();
            combat.clearNearby({ radius: 45, timeoutMs: 2000, autoResurrect: false });
            """, "p1_empty_t.js");

        // Must NOT fabricate hits from empty T slot and must NOT blindly close-in when OOM + empty T!
        var emptyTRecorded = m.AttackTraces.Where(t => t.InputKey == "T").All(t => t.Outcome == StrictAttackOutcome.NotCast);
        var ok = emptyTRecorded && m.UnexpectedCloseInMoves == 0 && m.MinDistToBoss >= 22.0;
        return new("P1-EMPTY-T", "SkillBar-EmptyT-Honesty", "G1_2", 815, ok,
            "Empty T slot must NEVER deal damage (no hardcoded 0-mana basic on T) and strategy must NOT blindly close in",
            "combat.clearNearby", m,
            new Dictionary<string, object?> { ["notCastCount"] = m.NotCastCount, ["hitsDamaged"] = m.HitsDamaged, ["emptyTRecorded"] = emptyTRecorded });
    }

    public static CombatCaseResult RunP1_SkillBarMovementOnT_NotAttack()
    {
        var bar = new Dictionary<string, SimSkillSlot>(StringComparer.OrdinalIgnoreCase)
        {
            ["RMB"] = new("LightningArrow", ManaCost: 15, CooldownMs: 0, SimSkillDelivery.InstantPoint, HitRadius: 2.5f, Range: 46f, Damage: 45),
            ["T"] = new("EscapeShot", ManaCost: 0, CooldownMs: 500, SimSkillDelivery.InstantPoint, IsMovementSkill: true, MovementDistance: 10f),
        };
        var cfg = new StrictScenarioConfig(
            Name: "P1_SkillBar_MoveSkillOnT",
            AreaCode: "G1_2", AreaHash: 0xC816, Seed: 816,
            GridWidth: 140, GridHeight: 140, Walkable: Act1CombatBenchmark.CreateOpenArena(),
            SpawnX: 60f, SpawnY: 70f,
            PlayerHpMax: 200, PlayerManaStart: 4, PlayerManaMax: 100,
            Enemies: [new StrictEnemySpec(2107, "Metadata/Monsters/Wolf/WolfAlpha", 88f, 70f, 180, IsBoss: false, Rarity: Poe2Live.Rarity.Rare)],
            Hazards: Array.Empty<StrictHazardSpec>(),
            SkillBar: bar,
            BudgetMs: 2500);

        // First verify simulator itself treats T as movement skill, not attack
        var simDirect = new StrictCombatSimulator(cfg);
        simDirect.Input.MouseMove(1500, 540);
        simDirect.Input.Tap(0x54, 40, CancellationToken.None);
        var mDirect = simDirect.BuildMetrics();
        var simTreatsAsMove = mDirect.HitsDamaged == 0 && mDirect.AttackTraces.Any(t => t.Note == "movement_skill_not_attack");

        var m = RunJs(cfg, """
            build.applyRecommendedCombat();
            combat.clearNearby({ radius: 45, timeoutMs: 2000, autoResurrect: false });
            """, "p1_move_t.js");

        // After refactor, strategy checking declared skill bar must refuse to cast a movement skill toward an enemy as a basic attack!
        var ok = simTreatsAsMove && m.UnexpectedCloseInMoves == 0 && m.AttackTraces.All(t => t.Note != "movement_skill_not_attack");
        return new("P1-MOVE-T", "SkillBar-MovementOnT-Guard", "G1_2", 816, ok,
            "Simulator treats movement skill on T as movement (0 dmg); refactored strategy must NOT blindly cast movement skill into enemy",
            "combat.clearNearby", m,
            new Dictionary<string, object?> { ["simTreatsAsMove"] = simTreatsAsMove, ["unexpectedCloseIns"] = m.UnexpectedCloseInMoves, ["moveSkillCasts"] = m.AttackTraces.Count(t => t.Note == "movement_skill_not_attack") });
    }

    public static CombatCaseResult RunP1_BossTempMissing_NoFalseVictory()
    {
        // Boss vanishes from snapshot between 350ms and 750ms while still alive (HP=300)!
        var cfg = new StrictScenarioConfig(
            Name: "P1_BossTempMissing",
            AreaCode: "G1_15", AreaHash: 0xC817, Seed: 817,
            GridWidth: 140, GridHeight: 140, Walkable: Act1CombatBenchmark.CreateOpenArena(),
            SpawnX: 60f, SpawnY: 70f,
            PlayerHpMax: 220, PlayerManaStart: 140, PlayerManaMax: 140,
            Enemies:
            [
                new StrictEnemySpec(2108, "Metadata/Monsters/Boss/CountGeonor", 88f, 70f, 360, IsBoss: true, Rarity: Poe2Live.Rarity.Unique,
                    TempMissingStartMs: 350, TempMissingEndMs: 750),
            ],
            Hazards: Array.Empty<StrictHazardSpec>(),
            BudgetMs: 9000);

        var tempDir = Path.Combine(Path.GetTempPath(), $"poe2_p1_missing_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var sim = new StrictCombatSimulator(cfg);
        string? jsReason = null;
        bool jsDefeated = false;
        try
        {
            var storage = new ScriptStorage(tempDir);
            storage.Save("p1_temp_missing.js", """
                build.applyRecommendedCombat();
                const res = combat.fightBoss("Geonor", { timeoutMs: 9000, autoResurrect: false });
                script.set("js_defeated", res ? res.defeated : false);
                script.set("js_reason", res ? res.reason : "null");
                """);
            using var engine = new ScriptEngine(sim, storage);
            engine.RunFile("p1_temp_missing.js", dryRun: false);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (engine.IsRunning && sw.ElapsedMilliseconds < 10000) Thread.Sleep(10);
            if (engine.IsRunning) engine.StopVerified(1500);
            jsDefeated = string.Equals(storage.GetState("js_defeated", false)?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
            jsReason = storage.GetState("js_reason", "")?.ToString();
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }

        var m = sim.BuildMetrics();
        // False victory = JS claimed defeated=true while Boss was actually still alive!
        var falseVictory = jsDefeated && !m.TargetBossKilled;
        var ok = !falseVictory && m.TargetBossKilled && jsDefeated;
        return new("P1-TEMP-MISSING", "BossTempMissing-NoFalseVictory", "G1_15", 817, ok,
            "Temporary 400ms snapshot absence must NOT falsely report boss_defeated while boss is still alive; must wait/re-acquire and confirm real kill",
            "combat.fightBoss", m,
            new Dictionary<string, object?> { ["jsDefeated"] = jsDefeated, ["jsReason"] = jsReason, ["actualBossKilled"] = m.TargetBossKilled, ["falseVictory"] = falseVictory });
    }

    private static StrictSimulationMetrics RunJs(StrictScenarioConfig cfg, string jsCode, string scriptName)
    {
        var sim = new StrictCombatSimulator(cfg);
        var tempDir = Path.Combine(Path.GetTempPath(), $"poe2_p1_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var storage = new ScriptStorage(tempDir);
            storage.Save(scriptName, jsCode);
            using var engine = new ScriptEngine(sim, storage);
            engine.RunFile(scriptName, dryRun: false);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (engine.IsRunning && sw.ElapsedMilliseconds < 12000) Thread.Sleep(10);
            if (engine.IsRunning) engine.StopVerified(1500);
            return sim.BuildMetrics();
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    public static void WriteJson(PhysicsDiagnosticReport report, string outputPath)
    {
        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(outputPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
    }
}
