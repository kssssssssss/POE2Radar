using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using NumVec2 = System.Numerics.Vector2;
using POE2Radar.Core;
using POE2Radar.Core.BuildEngine;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Core.Modes;
using POE2Radar.Core.PassiveTree;
using POE2Radar.Core.Pathfinding;
using POE2Radar.Core.Time;
using POE2Radar.Overlay.Automation;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Modules;
using POE2Radar.Overlay.Postmortem;
using POE2Radar.Overlay.Runtime;
using POE2Radar.Overlay.Simulation;
using POE2Radar.Overlay.Web;

namespace POE2Radar.Overlay.Scripting;

/// <summary>
/// Built-in automated test suite (<c>Overlay.exe --selftest</c>):
/// verifies AutoRuleEngine, ScriptStorage, ScriptEngine (Jint), ApiServer script endpoints,
/// and (when PoE2 is running) executes live dry-run campaign &amp; self-test scripts against real memory.
/// </summary>
internal static class ScriptSelfTest
{
    public static int RunAll()
    {
        return RunSuite(offlineOnly: false);
    }

    public static int RunOfflineAll()
    {
        return RunSuite(offlineOnly: true);
    }

    private static int RunSuite(bool offlineOnly)
    {
        Console.WriteLine("==========================================");
        Console.WriteLine(offlineOnly
            ? "  POE2Radar 纯离线自动化测试套件 (--selftest-offline)"
            : "  POE2Radar 自动化测试套件 (--selftest)");
        Console.WriteLine("==========================================\n");

        var passed = 0;
        var failed = 0;
        var skipped = 0;

        void RunTest(string name, Action body)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                body();
                sw.Stop();
                passed++;
                Console.WriteLine($"  [PASS] {name} ({sw.ElapsedMilliseconds}ms)");
            }
            catch (Exception ex)
            {
                sw.Stop();
                failed++;
                Console.Error.WriteLine($"  [FAIL] {name} ({sw.ElapsedMilliseconds}ms): {ex.Message}");
            }
        }

        void SkipTest(string message)
        {
            skipped++;
            Console.WriteLine($"  [SKIP] {message}");
        }

        RunTest("01. AutoRuleEngine: HP/Mana/ES/Cooldown/Enabled", TestAutoRuleBasic);
        RunTest("02. AutoRuleEngine: EnemiesRadius/Boss/WaitSec/KeyHeld/Moving", TestAutoRuleAdvanced);
        RunTest("03. ScriptStorage: Built-ins, CRUD, State & Path-Traversal Guard", TestScriptStorage);
        RunTest("04. ScriptEngine: Campaign Flow (World, A* Nav, Combat, Interact, ZoneChange)", TestCampaignScriptFlow);
        RunTest("05. ScriptEngine: Dry-Run Safety (Zero Real OS Input)", TestDryRunSafety);
        RunTest("06. ScriptEngine: Infinite Loop Forced Cancellation & ReleaseAll", TestInfiniteLoopCancel);
        RunTest("07. ScriptEngine: JS Error Capture & Line Reporting", TestJsErrorCapture);
        RunTest("08. ScriptEngine: waitUntil & sleep", TestWaitUntilAndSleep);
        RunTest("09. ApiServer: Script & Rules HTTP Endpoints E2E", TestApiServerE2E);
        RunTest("10. SendInputNative: Key Parsing (Keyboard + Mouse + VK)", TestKeyParsing);
        RunTest("11. ScriptEngine: Multi-Zone Explore -> Boss -> Quest Campaign", TestMultiZoneCampaignWithExplore);
        RunTest("12. ScriptEngine: Step Debugger (Breakpoints, StepOver, Vars, Paused REPL)", TestStepDebugger);
        RunTest("13. ScriptEngine: Syntax Validation & Live REPL Eval", TestSyntaxAndLiveRepl);
        if (offlineOnly)
        {
            SkipTest("14. Live PoE2 Process (excluded in --selftest-offline — zero process/Win32 access)");
        }
        else
        {
            RunTest("14. Live PoE2 Process: Real Memory + Self-Test + Campaign Dry-Run", TestLivePoE2Process);
        }
        RunTest("15. ScriptEngine: Quest NPC Marker, Dormant Boss, UI Dialog & Quest API E2E", TestQuestNpcBossDialogQuestApi);
        RunTest("16. ScriptEngine: High-DPI UI Canvas Scaling, Targetable NPC Filter & Verify Script", TestHighDpiUiScalingAndVerifyScript);
        RunTest("17. ScriptSession: Lifecycle, Monotonic IDs & Rapid Restart Isolation", TestScriptSessionLifecycleAndRapidRestart);
        RunTest("18. Debugger: Loop Breakpoints & Paused-Eval Stop Deadlock Guard", TestDebuggerLoopBreakpointsAndEvalStopGuard);
        RunTest("19. DryRun: Structural DryRunInputGuard Isolation", TestDryRunInputGuardIsolation);
        RunTest("20. Thread-Safety: Concurrent Stress on Config, Exploration & Landmarks", TestConcurrentStressConfigExplorationLandmarks);
        RunTest("21. OfflineSimulator: Deterministic 2D Physics, Maze Wall Avoidance & VirtualClock", TestOfflineSimulatorMazeAndDeterminism);
        RunTest("22. OfflineSimulator: High-DPI Dialog Hit-Testing & MultiPhaseBoss", TestOfflineSimulatorHighDpiAndMultiPhaseBoss);
        RunTest("23. SnapshotReplay: JSONL + RLE Recording & Offline Replay E2E", TestSnapshotReplayE2E);
        RunTest("24. ApiServer: Concurrent Non-Blocking Dispatch, /api/settings/reset & /api/scripts/sessions", TestApiServerConcurrencyResetAndSessions);
        RunTest("25. WorldModel: Velocity, Lifecycle Events, Boss Wakeup & TTL Blacklist", TestWorldModelLifecycleVelocityAndBlacklist);
        RunTest("26. Navigation: Flat-Array A*, Danger-Cost Avoidance, LOS Corner Guard & FrontierExplorer", TestNavigationAStarDangerLosAndFrontier);
        RunTest("27. InputArbiter: Priority Serialization, Survival Preemption & Rate Limiting", TestInputArbiterPriorityAndRateLimit);
        RunTest("28. StrategyRunner: 6-Band Preemption (AutoFlask Survival > Combat > CampaignProfileMode)", TestStrategyRunnerPreemptionAndCampaign);
        RunTest("29. StrategyRunner + SessionRecorderPlugin -> SessionReplayRuntime E2E", TestStrategyRunnerRecorderReplayE2E);
        RunTest("30. ApiServer: /api/strategy/status, /api/strategy/traces & /api/sim/run E2E", TestApiServerStrategyAndSimEndpointsE2E);
        RunTest("31. Bilingual: Pipe-Alias Matching (EN/ZH-TW/ZH-CN) & ZH Dialog/Quest Profile", TestBilingualAliasesLocalizationAndDashboard);
        RunTest("32. BuildEngine: JSON Profile Registry, Schema Validation & Stage Progression (Act 1 -> Act 5/6)", TestBuildEngineRegistryValidationAndStages);
        RunTest("33. BuildEngine: Skill, Support & Spirit Requirement Checking (AvailableNow / NextToAcquire / Deferred)", TestBuildEngineSkillSupportSpiritRequirements);
        RunTest("34. BuildEngine: Passive Tree Pathfinding, Connectivity, Virtual Allocate/Respec & Requirement Protection", TestBuildEnginePassiveTreeAndSimulation);
        RunTest("35. BuildEngine: Equipment Swap Comparison (DPS/EHP/Res Cap & Requirement Guards)", TestBuildEngineEquipmentSwapComparison);
        RunTest("36. BuildEngine: Current-vs-Target Build Diff, Legacy 配点助手.html Import & Plan Export Roundtrip", TestBuildEngineDiffLegacyImportAndRoundtrip);
        RunTest("37. BuildEngine: Class-Agnostic Multi-Class Extensibility (Witch JSON + Dynamic Custom Class JSON)", TestBuildEngineMultiClassExtensibility);
        RunTest("38. BuildEngine: ApiServer /api/build/* Local HTTP Endpoints E2E", TestBuildEngineApiServerEndpointsE2E);
        RunTest("39. PassiveTree: Official 1.0.0 data.json Parse, Orbit Coordinate Accuracy (< 0.15px) & Versioned Cache", TestPassiveTreeParseCoordsAndVersionCache);
        RunTest("40. PassiveTree: Connectivity, Shortest Path, Allocate/Deallocate, Attribute Choice, Weapon Sets I/II & Undo/Redo", TestPassiveTreeSimulatorWeaponSetsAndUndoRedo);
        RunTest("41. PassiveTree: Stat Aggregation, Deadeye Preset, Build Comparison, Candidate Planner & No-Fake-DPS Policy", TestPassiveTreeStatsDeadeyePresetCompareAndPlan);
        RunTest("42. PassiveTree: Performance Benchmark & ApiServer /passive-tree + /api/tree/* HTTP E2E", TestPassiveTreeBenchmarkAndApiServerE2E);
        RunTest("43. Campaign Scripts: All 8 Built-in Campaign Scripts Deployment, Jint Syntax Validation & Bilingual Coverage", TestCampaignScriptsDeploymentSyntaxAndBilingual);
        RunTest("44. Campaign Scripts: Offline Simulator Dry-Run E2E across Acts 1-6, Interludes & Full Runner", TestCampaignScriptsOfflineSimulatorDryRunE2E);
        RunTest("45. Modes: All 4 Modes (Campaign, Endgame, Ascendancy, Boss) Completable & Non-Completable Paths", TestModesAllFourCompletableAndNonCompletablePaths);
        RunTest("46. Mechanics: All 8 Mechanics Independent Success, Hazard/Setting-Filtered Skip, Expire & Failure Paths", TestMechanicsAllEightSuccessSkipExpireAndSettingFlips);
        RunTest("47. Arbitration: Disabled, Incompatible, Duplicate Events, Priority Swap & Deterministic Tie-Break", TestArbitrationDisabledIncompatibleDuplicatesPriorityAndTieBreak);
        RunTest("48. Determinism: 3x Identical Replay Produces Byte-Identical NormalizedDigest & Decision Sequence", TestDeterminismThreeIdenticalReplays);
        RunTest("49. RunProfileStore: 4 Deadeye Presets, CRUD, Duplicate, Restart Recovery, Import/Export, Corrupt File & Atomic Guard", TestRunProfileStorePresetsCrudRecoveryImportExportAndValidation);
        RunTest("50. Session Isolation, Mid-Run Edit Copy, Cancellation, Exception Cleanup & Zero Real-Backend Guard", TestSessionIsolationCancellationMidRunEditAndOfflineGuard);
        RunTest("51. ApiServer: /modes Page & All 13 /api/modes/* Offline HTTP Endpoints E2E", TestModesApiServerOfflineEndpointsE2E);
        RunTest("52. Existing Core Regressions Sanity Check (BuildEngine, SnapshotReplay, PassiveTree under Zero-Real-Backend Isolation)", TestCoreRegressionsCoexistenceUnderOfflineIsolation);
        RunTest("53. Combat Safety: Ground-Hazard Dodge, Death Respawn, Wall-Corner Clearance & User Mouse Yield", TestCombatHazardDodgeDeathRespawnCornerNavAndMouseYield);
        RunTest("54. AutoLogin: DPAPI Encryption, Zero Plaintext Leak, State-Machine Flow, CAPTCHA Pause & /api/autologin/* E2E", TestAutoLoginDpapiStateMachineAndApiE2E);
        RunTest("55. Navigation Clearance/Edge-Unstuck, Smart Multi-Skill Combat Rotation & BuildApi Auto-Progression", TestNavClearanceSmartCombatAndBuildProgression);
        RunTest("56. Boss Tactical Profiles, Combat/Gear Analysis & Priority Ground Auto-Loot (Currency/Gold/Equipment)", TestBossTacticsCombatGearAnalysisAndAutoLoot);
        RunTest("57. LiveQA Guards, Verified Stop & Act 1 Strict Lethal Combat Matrix (Close-In/Miss/Stall/Boss-Death)", TestLiveQaGuardsAndAct1StrictCombat);
        RunTest("58. CombatModule: Anti-Pack Roll, Smart Flasks, Auto-Progression, JS Combat Plugins & /combat API E2E", TestCombatModuleAntiPackRollSmartFlaskProgressionAndPlugins);
        RunTest("59. CombatRefactor: Unified Decision Service, Linear Projectile Lead, Real Act1 Chain & Feedback Honesty", TestCombatRefactorUnifiedArchitectureAndPhysicsSuite);
        RunTest("60. CombatReauditFixes: Skill Evidence, Plugin Guards, Config Restart/Modes, Closed-Loop Feedback & Lethal Multi-Zone Act1", TestCombatReauditFiveFixesSuite);
        RunTest("61. BuildProgression: 5-System Growth Engine, Skill Synergy, Official Passive Tree, Combo Gear, Boss Readiness & Act1 Journey", TestBuildProgressionFiveSystemsSuite);
        RunTest("62. WitchRetest: Character Isolation, 6-Act Infernalist Progression, Anti-Bait Gear, 11 Minion Edge Cases, 3 Bosses & Full Act1", TestWitchRetestAcceptanceSuite);
        RunTest("63. NonOccupyingInput: PostMessage, Hybrid, RemoteWorker HTTP E2E & Swappable Unfocused Execution", TestNonOccupyingInputBackendsAndUnfocusedExecution);
        RunTest("64. AutoProgressionPlugin & CombatPluginHost: 3-Pillar Witch Progression + Custom JS Hooks", TestAutoProgressionPluginAndCustomProgressionHooks);
        RunTest("65. Act1Campaign: Riverbank GallowsTutorialChest1, TutorialBlocker2 & Uncut Skill Gem Drop", TestAct1RiverbankSkillGemChestAndTutorialBlocker2);
        RunTest("66. NavigatorService: Combat & Move Clicks Avoid Checkpoints & Interactable Labels", TestCombatMoveAvoidsCheckpointAndInteractableLabels);
        RunTest("67. ProactiveBossThreat: Non-Entity Cleave/Charge/DoubleSlam, Projectile VO, Whiff Punish & Unknown Visual Telemetry", Test67_ProactiveBossThreatPerceptionAndEvasion);
        RunTest("68. Postmortem: FlightRecorder, Blame Assignment, Counterfactual Replay, Conditional Breakpoint & APR Patch Gate", Test68_PostmortemFlightRecorderBlameCounterfactualAndAprLoop);
        RunTest("69. SimToReal SwollenMillerBoss: Clock Rebase, Hindsight Efficiency, Hard Safety Filter & Live Masking/Flask Breaker", Test69_LiveDerivedSwollenMillerSimToRealFixes);
        RunTest("70. Observability & POMDP: ProjectileLOS, Miller Add-Priority, Unobserved Lock-On Stutter-Strafe & ExternalHazard Fusion", Test70_ObservabilityLosCleanupAndPomdpStutterStrafe);
        RunTest("71. Angular Evasion, Perpendicular BossCharge Roll, Fast-Chasing Miller Kill & BossSysId Differential Probe", Test71_AngularEvasionPerpendicularChargeRollAndBossSysId);
        RunTest("72. Live-Verified Actor State Machine (+0x2B0..+0x2D4), Generic Effect Instancing & Open-Space Corner Breakout", Test72_LiveActorStateMachineGenericEffectAndCornerBreakout);
        RunTest("73. Checkpoint Keepout, Supervisory Modal Guard/Watchdog, Preemptive Move, Roll-In-Flight Dedup & Visual Servoing", Test73_ModalGuardPreemptiveEvasionAndServoedBossLock);
        RunTest("74. Cone Shockwave 2D Sector SDF, Swept-Segment CCD, BossEffect IFF & Minimum-Intervention DPS Uptime", Test74_ConeShockwaveSdfSweptCcdAndMinimumInterventionDps);
        RunTest("75. LOS Visibility Footprint, Frontier Commitment Hysteresis, Blacklisting & Anti-Backtracking Corridor Sweep", Test75_LosVisibilityFootprintFrontierCommitmentAndAntiOscillation);
        RunTest("76. Known-Map AOI Coverage/Rare-Tile Prior, Global Modal Guard, Pack-Safe Dodge & Declarative Mission DSL", Test76_KnownMapCoverageGlobalModalPackSafeRollAndDeclarativeMissionDsl);
        RunTest("77. Passive Tree 2D Viewport Projection, Pan-to-Center, BFS Frontier & Closed-Loop Draft/Apply Transaction", Test77_PassiveTreeViewportPanBfsAndClosedLoopTransaction);
        RunTest("78. Combat Prep: Uncut Gem Engraving, Cut Skill Equip, Support Socketing, Spirit Minions & Skill Bar Binding", Test78_CombatPrepGemsSupportsSpiritAndSkillBarBinding);

        Console.WriteLine(offlineOnly
            ? $"\n离线测试汇总: {passed} 通过, {failed} 失败, {skipped} 跳过"
            : $"\n测试汇总: {passed} 通过, {failed} 失败");
        return failed == 0 ? 0 : 1;
    }

    private static void Assert(bool cond, string msg)
    {
        if (!cond) throw new InvalidOperationException(msg);
    }

    private static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "poe2radar_test_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TestAutoRuleBasic()
    {
        var dir = CreateTempDir();
        try
        {
            var engine = new AutoRuleEngine(Path.Combine(dir, "rules.json"));
            Assert(engine.Rules.Count >= 3, "Default rules should seed");
            Assert(engine.Enabled, "Engine should default enabled");

            var now = new DateTime(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);
            var rule = new AutoRule { Name = "ES Shield", Key = 0x51, Enabled = true, CooldownSec = 3f, EsBelow = 40f };

            // Character with no ES should NOT trigger EsBelow
            var noEsCtx = new AutoRuleContext(100, 100, 0, HasEs: false, false, _ => 0, _ => false, _ => false);
            Assert(!engine.Evaluate(rule, in noEsCtx, now), "Should not trigger EsBelow when HasEs=false");

            // Character with ES at 30% SHOULD trigger
            var lowEsCtx = new AutoRuleContext(100, 100, 30, HasEs: true, false, _ => 0, _ => false, _ => false);
            Assert(engine.Evaluate(rule, in lowEsCtx, now), "Should trigger EsBelow when ES=30%");
            engine.MarkFired(rule, now);

            // Cooldown blocks within 3s, allows after 3.1s
            Assert(!engine.Evaluate(rule, in lowEsCtx, now.AddSeconds(1.5)), "Cooldown must block");
            Assert(engine.Evaluate(rule, in lowEsCtx, now.AddSeconds(3.1)), "Should trigger after cooldown");

            // Master switch off blocks
            engine.Enabled = false;
            Assert(!engine.Evaluate(rule, in lowEsCtx, now.AddSeconds(5)), "Disabled engine must block");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestAutoRuleAdvanced()
    {
        var dir = CreateTempDir();
        try
        {
            var engine = new AutoRuleEngine(Path.Combine(dir, "rules.json"));
            var t0 = new DateTime(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);

            var rule = new AutoRule
            {
                Name = "Boss Burst",
                Key = 0x52,
                Enabled = true,
                CooldownSec = 2f,
                EnemiesNearby = 2,
                EnemiesNearbyRadius = 35,
                BossNearby = true,
                PlayerMoving = false,
                RequireKeyHeld = 0x51,
                WaitSec = 0.5f,
            };

            float seenRadius = 0;
            var ctx = new AutoRuleContext(
                HpPct: 80, ManaPct: 80, EsPct: 100, HasEs: true, PlayerMoving: false,
                CountHostileMonsters: r => { seenRadius = r; return r >= 35 ? 3 : 0; },
                HasBossWithin: r => r >= 35,
                IsKeyHeld: vk => vk == 0x51);

            // First evaluation starts WaitSec timer, does not fire yet
            Assert(!engine.Evaluate(rule, in ctx, t0), "WaitSec must hold on first tick");
            Assert(Math.Abs(seenRadius - 35f) < 0.01f, "Should pass custom EnemiesNearbyRadius");
            Assert(!engine.Evaluate(rule, in ctx, t0.AddMilliseconds(300)), "WaitSec must hold at 0.3s");
            Assert(engine.Evaluate(rule, in ctx, t0.AddMilliseconds(550)), "WaitSec should fire at 0.55s");

            // Moving=true breaks condition and resets WaitSec
            var movingCtx = ctx with { PlayerMoving = true };
            Assert(!engine.Evaluate(rule, in movingCtx, t0.AddMilliseconds(600)), "PlayerMoving mismatch must block");
            Assert(rule.ConditionMetSince == null, "WaitSec timer should reset when condition fails");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestScriptStorage()
    {
        var dir = CreateTempDir();
        try
        {
            var storage = new ScriptStorage(dir);
            var list = storage.List();
            Assert(list.Count >= 3, "Built-in scripts should be seeded");
            Assert(list.Any(s => s.Name == "01_campaign_auto.js"), "01_campaign_auto.js missing");
            Assert(list.Any(s => s.Name == "03_self_test.js"), "03_self_test.js missing");

            // CRUD
            var saved = storage.Save("test_quest", "// Test quest\nlog('hi');");
            Assert(saved == "test_quest.js", "Auto-append .js failed");
            Assert(storage.Read("test_quest.js")!.Contains("log('hi')"), "Read back failed");

            // Path traversal blocked
            bool threw = false;
            try { storage.Save("../escape.js", "bad"); } catch (ArgumentException) { threw = true; }
            Assert(threw, "Path traversal must throw");
            Assert(storage.Read("../escape.js") == null, "Path traversal read must return null");

            // Persistent state
            storage.SetState("act1_done", true);
            storage.SetState("runs", 42);
            var storage2 = new ScriptStorage(dir);
            Assert((bool)storage2.GetState("act1_done")!, "Bool state not persisted");
            Assert(Convert.ToInt32(storage2.GetState("runs")) == 42, "Int state not persisted");

            Assert(storage.Delete("test_quest.js"), "Delete failed");
            Assert(storage.Read("test_quest.js") == null, "Deleted file still readable");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestCampaignScriptFlow()
    {
        var dir = CreateTempDir();
        try
        {
            var storage = new ScriptStorage(dir);
            var mock = new MockScriptRuntime();
            using var engine = new ScriptEngine(mock, storage);

            var campaignJs = """
                script.setStep("阶段1: 清怪");
                const monsters = world.findMonsters(80);
                if (monsters.length !== 2) throw new Error("expected 2 hostile monsters, got " + monsters.length);
                const cRes = combat.clearNearby({ radius: 80, skills: ["Q", "RMB"], timeoutMs: 3000 });
                if (!cRes.cleared) throw new Error("combat should clear monsters");

                script.setStep("阶段2: A* 寻路绕墙至传送门");
                const trans = world.findNearest("AreaTransition");
                if (!trans) throw new Error("transition missing");
                const path = nav.findPath(trans.x, trans.y);
                if (!path.found || path.points.length < 3) throw new Error("A* path failed");

                script.setStep("阶段3: 交互过图");
                const iRes = nav.interact("AreaTransition", { arriveDist: 25, expectZoneChange: true, timeoutMs: 4000 });
                if (!iRes.ok || !iRes.zoneChanged) throw new Error("zone change expected, got " + JSON.stringify(iRes));
                script.set("campaign_passed", true);
                log("CAMPAIGN_FLOW_OK area=" + game.areaCode());
                """;

            Assert(engine.RunCode(campaignJs, "mock_campaign.js", dryRun: false), "RunCode failed");
            Assert(engine.WaitForExit(8000), "Script timed out");

            var status = engine.GetStatus();
            Assert(status.LastError == null, $"Script error: {status.LastError}");
            Assert(status.Logs.Any(l => l.Message.Contains("CAMPAIGN_FLOW_OK area=G1_2")), "Expected zone transition to G1_2");
            Assert((bool)storage.GetState("campaign_passed", false)!, "campaign_passed state not set");
            Assert(mock.MockInput.Actions.Count > 0, "Expected recorded input actions");
            Assert(mock.MockInput.ReleaseAllCalls > 0, "Expected ReleaseAll on exit");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestDryRunSafety()
    {
        var dir = CreateTempDir();
        try
        {
            var storage = new ScriptStorage(dir);
            var mock = new MockScriptRuntime();
            using var engine = new ScriptEngine(mock, storage);

            var js = """
                input.tap("Q");
                input.click(500, 400, "LMB");
                nav.stepToward(80, 50);
                combat.clearNearby({ radius: 80 });
                """;
            engine.RunCode(js, "dry_test.js", dryRun: true);
            Assert(engine.WaitForExit(5000), "Dry-run timed out");

            var st = engine.GetStatus();
            Assert(st.LastError == null, $"Dry-run error: {st.LastError}");
            Assert(mock.MockInput.Actions.Count == 0, $"Dry-run must send ZERO input, sent {mock.MockInput.Actions.Count}");
            Assert(st.Logs.Any(l => l.Message.Contains("[DRY-RUN]")), "Expected [DRY-RUN] log entries");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestInfiniteLoopCancel()
    {
        var dir = CreateTempDir();
        try
        {
            var storage = new ScriptStorage(dir);
            var mock = new MockScriptRuntime();
            using var engine = new ScriptEngine(mock, storage);

            engine.RunCode("while (true) { var x = 1 + 1; }", "infinite.js", dryRun: false);
            Thread.Sleep(80);
            Assert(engine.IsRunning, "Infinite script should be running");

            var sw = Stopwatch.StartNew();
            engine.Stop();
            sw.Stop();

            Assert(!engine.IsRunning, "Script should be stopped");
            Assert(sw.ElapsedMilliseconds < 1000, $"Stop took too long: {sw.ElapsedMilliseconds}ms");
            Assert(mock.MockInput.ReleaseAllCalls > 0, "ReleaseAll must be called on Stop()");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestJsErrorCapture()
    {
        var dir = CreateTempDir();
        try
        {
            var storage = new ScriptStorage(dir);
            var mock = new MockScriptRuntime();
            using var engine = new ScriptEngine(mock, storage);

            engine.RunCode("const a = 1;\nthrow new Error('boom_test');", "err.js", dryRun: true);
            Assert(engine.WaitForExit(3000), "Error script timed out");
            var st = engine.GetStatus();
            Assert(st.LastError != null && st.LastError.Contains("boom_test"), $"Expected boom_test error, got: {st.LastError}");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestWaitUntilAndSleep()
    {
        var dir = CreateTempDir();
        try
        {
            var storage = new ScriptStorage(dir);
            var mock = new MockScriptRuntime();
            using var engine = new ScriptEngine(mock, storage);

            var js = """
                let n = 0;
                const ok1 = waitUntil(() => ++n >= 3, 2000, 30);
                const ok2 = waitUntil(() => false, 120, 30);
                if (!ok1 || ok2) throw new Error("waitUntil wrong: " + ok1 + "," + ok2);
                sleep(30);
                log("WAIT_OK n=" + n);
                """;
            engine.RunCode(js, "wait.js", dryRun: true);
            Assert(engine.WaitForExit(4000), "wait script timed out");
            var st = engine.GetStatus();
            Assert(st.LastError == null, $"Error: {st.LastError}");
            Assert(st.Logs.Any(l => l.Message.Contains("WAIT_OK")), "Missing WAIT_OK");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestApiServerE2E()
    {
        var dir = CreateTempDir();
        const int testPort = 17777;
        try
        {
            var settings = RadarSettings.Load(Path.Combine(dir, "radar_settings.json"));
            var watched = new WatchedEntities(Path.Combine(dir, "watched.json"));
            var pathing = new PathingTargets(Path.Combine(dir, "pathing.json"));
            var rules = new AutoRuleEngine(Path.Combine(dir, "rules.json"));
            var storage = new ScriptStorage(Path.Combine(dir, "scripts"));
            var mock = new MockScriptRuntime();
            using var scriptEngine = new ScriptEngine(mock, storage);
            using var api = new ApiServer(() => RadarState.Empty, watched, settings, pathing, rules, scriptEngine, testPort);
            api.Start();

            using var http = new HttpClient { BaseAddress = new Uri($"http://localhost:{testPort}") };

            // 1) List scripts
            var listJson = http.GetStringAsync("/api/scripts").GetAwaiter().GetResult();
            Assert(listJson.Contains("01_campaign_auto.js"), "GET /api/scripts missing built-ins");

            // 2) Create custom test script
            var saveBody = JsonSerializer.Serialize(new { name = "api_e2e_task.js", code = "script.setStep('API测试'); log('API_E2E_OK');" });
            var saveRes = http.PostAsync("/api/scripts/file", new StringContent(saveBody, Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Assert(saveRes.IsSuccessStatusCode, "POST /api/scripts/file failed");

            // 3) Run script via HTTP
            var runBody = JsonSerializer.Serialize(new { name = "api_e2e_task.js", dryRun = true });
            var runRes = http.PostAsync("/api/scripts/run", new StringContent(runBody, Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Assert(runRes.IsSuccessStatusCode, "POST /api/scripts/run failed");
            Assert(scriptEngine.WaitForExit(4000), "API-started script timed out");

            // 4) Check status & logs
            var stJson = http.GetStringAsync("/api/scripts/status").GetAwaiter().GetResult();
            Assert(stJson.Contains("API_E2E_OK"), "GET /api/scripts/status missing log");

            // 5) Toggle rules via HTTP
            var tog1 = http.GetStringAsync("/api/rules/toggle").GetAwaiter().GetResult();
            Assert(tog1.Contains("false"), "Toggle should disable rules");

            // 6) Delete test script
            var delRes = http.DeleteAsync("/api/scripts/file?name=api_e2e_task.js").GetAwaiter().GetResult();
            Assert(delRes.IsSuccessStatusCode, "DELETE /api/scripts/file failed");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestKeyParsing()
    {
        Assert(SendInputNative.TryParseKey("LMB", out _, out var b1) && b1 == MouseButton.Left, "LMB failed");
        Assert(SendInputNative.TryParseKey("RMB", out _, out var b2) && b2 == MouseButton.Right, "RMB failed");
        Assert(SendInputNative.TryParseKey("MMB", out _, out var b3) && b3 == MouseButton.Middle, "MMB failed");
        Assert(SendInputNative.TryParseKey("Q", out var vkQ, out _) && vkQ == 0x51, "Q failed");
        Assert(SendInputNative.TryParseKey("1", out var vk1, out _) && vk1 == 0x31, "1 failed");
        Assert(SendInputNative.TryParseKey("Space", out var vkSp, out _) && vkSp == 0x20, "Space failed");
        Assert(SendInputNative.TryParseKey("Esc", out var vkEsc, out _) && vkEsc == 0x1B, "Esc failed");
        Assert(SendInputNative.TryParseKey("F6", out var vkF6, out _) && vkF6 == 0x75, "F6 failed");
        Assert(SendInputNative.TryParseKey("0x52", out var vkR, out _) && vkR == 0x52, "0x52 failed");
        Assert(!SendInputNative.TryParseKey("NotAKeyXYZ", out _, out _), "Invalid key should fail");
    }

    private static void TestMultiZoneCampaignWithExplore()
    {
        var dir = CreateTempDir();
        try
        {
            var storage = new ScriptStorage(dir);
            var mock = new MultiZoneCampaignMockRuntime();
            using var engine = new ScriptEngine(mock, storage);

            var js = """
                // 模拟 2 个区域的完整自动过剧情流程：
                // 区域1 (G1_wilds): 出口起初在视野外 -> 探索未知区 -> 发现出口 -> 交互切图
                // 区域2 (G1_boss):  清 Boss -> 交互任务 NPC -> 标记剧情完成
                let guard = 0;
                while (isRunning() && guard++ < 40) {
                  const area = game.areaCode();
                  if (area === "G1_wilds") {
                    script.setStep("区域1: 探索并寻找出口");
                    const exit = world.findNearest("AreaTransition");
                    if (exit) {
                      const res = nav.interact("AreaTransition", { arriveDist: 22, expectZoneChange: true, timeoutMs: 4000 });
                      if (res.zoneChanged) { log("ENTERED_ZONE_2"); continue; }
                    } else {
                      const exp = nav.exploreNext({ moveKey: "LMB", label: "探索区域1" });
                      if (!exp.moved) throw new Error("exploreNext returned moved=false");
                    }
                  } else if (area === "G1_boss") {
                    script.setStep("区域2: 击杀Boss并交付任务");
                    const boss = world.findNearest({ category: "Monster", isBoss: true, alive: true });
                    if (boss) {
                      combat.clearNearby({ radius: 100, skills: ["Q", "RMB"], timeoutMs: 3000 });
                    } else {
                      const npc = world.findNearest("QuestNpc");
                      if (!npc) throw new Error("QuestNpc missing");
                      const r = nav.interact("QuestNpc", { arriveDist: 22, expectZoneChange: false, timeoutMs: 3000 });
                      if (!r.ok) throw new Error("Failed to talk to QuestNpc");
                      script.set("act1_quest_complete", true);
                      log("MULTI_ZONE_CAMPAIGN_COMPLETE");
                      break;
                    }
                  }
                  sleep(20);
                }
                """;

            Assert(engine.RunCode(js, "multi_zone_campaign.js", dryRun: false), "RunCode failed");
            Assert(engine.WaitForExit(8000), "Multi-zone campaign script timed out");

            var st = engine.GetStatus();
            Assert(st.LastError == null, $"Error: {st.LastError}");
            Assert(st.Logs.Any(l => l.Message.Contains("ENTERED_ZONE_2")), "Did not enter zone 2");
            Assert(st.Logs.Any(l => l.Message.Contains("MULTI_ZONE_CAMPAIGN_COMPLETE")), "Did not complete zone 2 quest");
            Assert((bool)storage.GetState("act1_quest_complete", false)!, "act1_quest_complete not saved");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestStepDebugger()
    {
        var dir = CreateTempDir();
        try
        {
            var storage = new ScriptStorage(dir);
            var mock = new MockScriptRuntime();
            using var engine = new ScriptEngine(mock, storage);

            var js =
                "function compute() {\n" +           // line 1
                "  let x = 10;\n" +                  // line 2
                "  let y = 5;\n" +                   // line 3
                "  let total = x + y;\n" +           // line 4 (breakpoint)
                "  log('DBG_TOTAL=' + total);\n" +   // line 5
                "}\n" +                              // line 6
                "compute();\n";                      // line 7

            Assert(engine.RunCode(js, "dbg_test.js", dryRun: true, debugMode: true, breakpoints: [4]), "RunCode debug failed");
            Assert(engine.WaitUntilPaused(4000), "Debugger did not pause at breakpoint line 4");

            var st1 = engine.GetStatus();
            Assert(st1.Paused && st1.CurrentLine == 4, $"Expected pause at line 4, got paused={st1.Paused} line={st1.CurrentLine}");
            Assert(st1.Variables.Any(v => v.Name == "x" && v.Value == "10"), "Missing local var x=10");
            Assert(st1.Variables.Any(v => v.Name == "y" && v.Value == "5"), "Missing local var y=5");
            Assert(st1.CallStack.Any(f => f.FunctionName == "compute"), "CallStack missing compute()");

            // Evaluate expression inside paused frame!
            var evalRes = engine.Evaluate("x * 10 + y");
            Assert(evalRes.Ok && evalRes.Value == "105", $"Paused REPL expected 105, got ok={evalRes.Ok} val={evalRes.Value} err={evalRes.Error}");

            // Step over line 4 -> should pause on line 5 with total=15
            engine.StepOver();
            Thread.Sleep(50);
            Assert(engine.WaitUntilPaused(4000), "StepOver did not pause at line 5");
            var st2 = engine.GetStatus();
            Assert(st2.CurrentLine == 5, $"Expected line 5 after StepOver, got {st2.CurrentLine}");
            Assert(st2.Variables.Any(v => v.Name == "total" && v.Value == "15"), "Missing total=15 after StepOver");

            // Continue to completion
            engine.Continue();
            Assert(engine.WaitForExit(4000), "Script did not finish after Continue");
            var st3 = engine.GetStatus();
            Assert(st3.LastError == null, $"Unexpected error: {st3.LastError}");
            Assert(st3.Logs.Any(l => l.Message.Contains("DBG_TOTAL=15")), "Missing DBG_TOTAL=15 log");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestSyntaxAndLiveRepl()
    {
        var ok = ScriptEngine.ValidateSyntax("const a = 1; log(a);");
        Assert(ok.Ok, "Valid JS should pass syntax check");

        var bad = ScriptEngine.ValidateSyntax("const a = 1;\nconst b = ;");
        Assert(!bad.Ok && bad.Line == 2, $"Invalid JS should fail on line 2, got ok={bad.Ok} line={bad.Line}");

        var dir = CreateTempDir();
        try
        {
            var storage = new ScriptStorage(dir);
            var mock = new MockScriptRuntime();
            using var engine = new ScriptEngine(mock, storage);

            var res = engine.Evaluate("game.areaCode() + ':' + world.findMonsters(80).length");
            Assert(res.Ok && res.Value == "\"G1_1:2\"", $"Live REPL expected \"G1_1:2\", got ok={res.Ok} val={res.Value} err={res.Error}");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestLivePoE2Process()
    {
        using var proc = ProcessHandle.AttachToPoE();
        if (proc == null)
        {
            Console.WriteLine("    (跳过实时进程测试：当前未检测到 PathOfExile 进程)");
            return;
        }

        var reader = new MemoryReader(proc);
        var slot = Bootstrap.ResolveGameStateSlot(proc, reader);
        Assert(slot != 0, "Failed to resolve GameState slot on live PoE2 process");

        var live = new Poe2Live(reader, slot);
        if (!live.TryResolve(out var igs, out var ai, out var lp))
        {
            Console.WriteLine($"    (GameState 槽位 0x{slot:X16} 已锁定；游戏当前处于登录/选人/加载界面，跳过进图态校验)");
            return;
        }

        var dir = CreateTempDir();
        try
        {
            var storage = new ScriptStorage(dir);
            var liveRuntime = new LiveReadOnlyScriptRuntime(proc, live, igs, ai, lp);
            using var engine = new ScriptEngine(liveRuntime, storage);

            // 1) Run built-in 03_self_test.js against REAL live PoE2 memory
            Assert(engine.RunFile("03_self_test.js", dryRun: true), "Failed to run 03_self_test.js");
            Assert(engine.WaitForExit(10000), "03_self_test.js timed out");
            var st1 = engine.GetStatus();
            foreach (var l in st1.Logs) Console.WriteLine($"    [live-selftest] {l.Message}");
            Assert(st1.LastError == null, $"03_self_test.js error: {st1.LastError}");
            Assert(st1.Logs.Any(l => l.Message.Contains("ALL_SELF_TESTS_PASSED")), "03_self_test.js did not pass");

            // 2) Run built-in 01_campaign_auto.js in dry-run mode against REAL live zone
            engine.ClearLogs();
            Assert(engine.RunFile("01_campaign_auto.js", dryRun: true), "Failed to run 01_campaign_auto.js");
            Assert(engine.WaitForExit(10000), "01_campaign_auto.js timed out");
            var st2 = engine.GetStatus();
            foreach (var l in st2.Logs) Console.WriteLine($"    [live-campaign] {l.Message}");
            Assert(st2.LastError == null, $"01_campaign_auto.js error: {st2.LastError}");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestQuestNpcBossDialogQuestApi()
    {
        var dir = CreateTempDir();
        try
        {
            var storage = new ScriptStorage(dir);
            var mock = new CampaignAutomationMockRuntime();
            using var engine = new ScriptEngine(mock, storage);

            var js = """
                // 1) Quest NPC marker & POI filters
                const questNpcs = world.findQuestNpcs();
                if (questNpcs.length !== 2) throw new Error("expected 2 quest NPCs, got " + questNpcs.length);
                if (questNpcs[0].shortName !== "Una" || !questNpcs[0].hasQuestMarker)
                  throw new Error("expected Una (hasQuestMarker=true) ordered first, got " + JSON.stringify(questNpcs[0]));
                if (questNpcs[1].shortName !== "Renly" || questNpcs[1].hasQuestMarker)
                  throw new Error("expected Renly (poi=true, iconComplete=false) second, got " + JSON.stringify(questNpcs[1]));

                const markedOnly = world.entities({ hasQuestMarker: true });
                if (markedOnly.length !== 1 || markedOnly[0].shortName !== "Una")
                  throw new Error("hasQuestMarker filter failed: " + JSON.stringify(markedOnly));

                const activePois = world.entities({ poi: true, iconComplete: false });
                if (activePois.length !== 2)
                  throw new Error("poi+iconComplete filter expected 2, got " + activePois.length);

                // 2) UI Dialog detection, option click coordinates, and Escape close
                if (!ui.isDialogOpen() || ui.dialogTitle() !== "Una")
                  throw new Error("expected open dialog titled Una");
                const opts = ui.dialogOptions();
                if (opts.length !== 3) throw new Error("expected 3 dialog options, got " + opts.length);
                const sel = ui.selectDialog("Accept", 10);
                if (!sel.ok || sel.option.text !== "Accept Quest")
                  throw new Error("selectDialog('Accept') failed: " + JSON.stringify(sel));
                if (sel.option.screenX !== 390 || sel.option.screenY !== 225)
                  throw new Error("wrong screen coords: " + sel.option.screenX + "," + sel.option.screenY);

                const selIdx = ui.selectDialog(0, 10);
                if (!selIdx.ok || selIdx.option.text !== "Introduce")
                  throw new Error("selectDialog(0) failed: " + JSON.stringify(selIdx));

                const closed = ui.closeDialog(false, 10);
                if (!closed || ui.isDialogOpen())
                  throw new Error("closeDialog did not close dialog");
                if (ui.closeDialog(false, 10))
                  throw new Error("closeDialog should return false when already closed");

                // 3) Quest API before boss kill
                if (!quest.isAvailable()) throw new Error("quest.isAvailable() should be true");
                if (quest.list().length !== 2) throw new Error("expected 2 quests");
                if (quest.active().length !== 1) throw new Error("expected 1 active quest");
                const q1 = quest.find("Treacherous");
                if (!q1 || q1.completed) throw new Error("expected incomplete Treacherous quest");
                if (!quest.has("Clearfell") || !quest.isCompleted("Clearfell"))
                  throw new Error("expected Clearfell quest completed");
                if (quest.isCompleted("Treacherous"))
                  throw new Error("Treacherous should not be completed yet");

                // 4) Dormant boss visibility -> approach -> wake transition -> kill -> quest completion
                const bossesBefore = world.findBosses(250);
                if (bossesBefore.length !== 1 || bossesBefore[0].targetable)
                  throw new Error("findBosses should see dormant boss (targetable=false): " + JSON.stringify(bossesBefore));
                if (world.findMonsters(250).length !== 0)
                  throw new Error("findMonsters should skip untargetable dormant boss");

                nav.stepToward(bossesBefore[0].x, bossesBefore[0].y, { arriveDist: 5, holdMs: 20 });
                const woke = waitUntil(() => {
                  const b = world.findBosses(250);
                  return b.length > 0 && b[0].targetable;
                }, 2000, 25);
                if (!woke) throw new Error("dormant boss never became targetable");

                const cRes = combat.clearNearby({ radius: 100, skills: ["Q", "RMB"], timeoutMs: 3000 });
                if (!cRes.cleared) throw new Error("failed to kill awakened boss: " + JSON.stringify(cRes));
                if (world.findBosses(250).length !== 0) throw new Error("dead boss should not remain in findBosses");

                if (!quest.isCompleted("Treacherous") || quest.active().length !== 0)
                  throw new Error("Treacherous quest should be completed after boss kill");

                log("QUEST_BOSS_DIALOG_E2E_OK");
                """;

            Assert(engine.RunCode(js, "quest_boss_dialog_e2e.js", dryRun: false), "RunCode failed");
            Assert(engine.WaitForExit(8000), "Test 15 script timed out");

            var st = engine.GetStatus();
            Assert(st.LastError == null, $"Test 15 error: {st.LastError}");
            Assert(st.Logs.Any(l => l.Message.Contains("QUEST_BOSS_DIALOG_E2E_OK")), "Missing QUEST_BOSS_DIALOG_E2E_OK log");
            Assert(mock.MockInput.Actions.Contains("Click:Left@390,225"),
                $"Expected exact dialog click Click:Left@390,225, got: {string.Join(", ", mock.MockInput.Actions)}");
            Assert(mock.MockInput.Actions.Contains("Click:Left@390,185"),
                $"Expected index-0 dialog click Click:Left@390,185, got: {string.Join(", ", mock.MockInput.Actions)}");
            Assert(mock.MockInput.Actions.Contains("Tap:0x1B"),
                $"Expected Escape tap Tap:0x1B from closeDialog, got: {string.Join(", ", mock.MockInput.Actions)}");
        }
        finally { Directory.Delete(dir, true); }
    }

    // ── Test doubles ─────────────────────────────────────────────────────────

    private sealed class RecordingScriptInput : IScriptInput
    {
        public List<string> Actions { get; } = new();
        public int ReleaseAllCalls { get; private set; }
        public Action<string>? OnAction { get; set; }

        private void Record(string a) { Actions.Add(a); OnAction?.Invoke(a); }
        public void KeyDown(ushort vk) => Record($"KeyDown:0x{vk:X}");
        public void KeyUp(ushort vk) => Record($"KeyUp:0x{vk:X}");
        public void Tap(ushort vk, int holdMs, CancellationToken ct) => Record($"Tap:0x{vk:X}");
        public void MouseMove(int x, int y) => Record($"Move:{x},{y}");
        public void MouseDown(MouseButton b) => Record($"MouseDown:{b}");
        public void MouseUp(MouseButton b) => Record($"MouseUp:{b}");
        public void MouseClick(int x, int y, MouseButton b, int holdMs, CancellationToken ct) => Record($"Click:{b}@{x},{y}");
        public void ReleaseAll() => ReleaseAllCalls++;
    }

    private sealed class MockScriptRuntime : IScriptRuntime
    {
        public RecordingScriptInput MockInput { get; } = new();
        public IScriptInput Input => MockInput;
        public bool AutoRulesEnabled { get; set; } = true;

        private string _areaCode = "G1_1";
        private uint _areaHash = 0x11111111;
        private NumVec2 _player = new(20, 50);
        private int _m1Hp = 100, _m2Hp = 100;
        private readonly Poe2Live.TerrainData _terrain;
        private readonly float[] _camMatrix;

        public MockScriptRuntime()
        {
            // Build 120x100 walkable grid with a vertical wall at x=50 (gap at y=10..20)
            const int W = 120, H = 100;
            var walk = new byte[W * H];
            Array.Fill(walk, (byte)1);
            for (int y = 25; y < 90; y++) walk[y * W + 50] = 0;
            _terrain = new Poe2Live.TerrainData(walk, W, H);

            // Simple orthographic-like projection matrix placing world coords inside 1920x1080
            _camMatrix = new float[16];
            _camMatrix[0] = 0.0005f;
            _camMatrix[5] = 0.0005f;
            _camMatrix[15] = 1f;

            MockInput.OnAction = action =>
            {
                if (action.StartsWith("Tap:0x51") || action.StartsWith("Click:Right"))
                {
                    if (_m1Hp > 0) _m1Hp = 0;
                    else if (_m2Hp > 0) _m2Hp = 0;
                }
                else if (action.StartsWith("Click:Left"))
                {
                    // Simulate stepping toward transition (90, 50) and triggering zone change once close
                    if ((_player - new NumVec2(90, 50)).Length() <= 28f)
                    {
                        _areaCode = "G1_2";
                        _areaHash = 0x22222222;
                    }
                    else
                    {
                        var dir = NumVec2.Normalize(new NumVec2(90, 50) - _player);
                        _player += dir * 20f;
                    }
                }
            };
        }

        public void SetScriptPathHighlight(List<(int X, int Y)>? path, string? label) { }

        public ScriptGameSnapshot GetSnapshot()
        {
            var ratio = Poe2.WorldToGridRatio;
            var ents = new List<Poe2Live.EntityDot>
            {
                new(1, 0x1001, new NumVec2(32, 50), new Vector3 { X = 32 * ratio, Y = 50 * ratio }, Poe2Live.EntityCategory.Monster,
                    "Metadata/Monsters/Zombie/Zombie1", _m1Hp, 100, false, 0, Poe2Live.Rarity.Normal, false, IsTargetable: true),
                new(2, 0x1002, new NumVec2(36, 52), new Vector3 { X = 36 * ratio, Y = 52 * ratio }, Poe2Live.EntityCategory.Monster,
                    "Metadata/Monsters/Boss/Act1Boss", _m2Hp, 100, false, 0, Poe2Live.Rarity.Unique, false, IsBoss: true, IsTargetable: true),
                // Friendly minion — must NOT be counted as hostile monster!
                new(3, 0x1003, new NumVec2(22, 50), new Vector3 { X = 22 * ratio, Y = 50 * ratio }, Poe2Live.EntityCategory.Monster,
                    "Metadata/Monsters/Minion/Skeleton", 100, 100, false, 1, Poe2Live.Rarity.Normal, false, IsTargetable: true),
                new(4, 0x1004, new NumVec2(90, 50), new Vector3 { X = 90 * ratio, Y = 50 * ratio }, Poe2Live.EntityCategory.Transition,
                    "Metadata/MiscellaneousObjects/AreaTransition", 0, 0, true, 0, Poe2Live.Rarity.NonMonster, false),
            };
            var lms = new List<Poe2Live.Landmark>
            {
                new("BossArena", "Metadata/Terrain/BossArena.tdt", new NumVec2(85, 45), 6),
            };
            return new ScriptGameSnapshot(
                InGame: true, IsFocused: true, AreaCode: _areaCode, AreaLevel: 5, AreaHash: _areaHash,
                MapVisible: false, PlayerGrid: _player,
                PlayerWorld: new Vector3 { X = _player.X * ratio, Y = _player.Y * ratio },
                PlayerName: "TestExile", PlayerLevel: 12,
                Vitals: new Poe2Live.Vitals(450, 500, 180, 200, 100, 100),
                Entities: ents, Landmarks: lms, Terrain: _terrain,
                ExploredCount: 50, IsCellExplored: (x, y) => Math.Abs(x - 20) < 12 && Math.Abs(y - 50) < 12,
                CameraMatrix: _camMatrix, WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080);
        }
    }

    private sealed class MultiZoneCampaignMockRuntime : IScriptRuntime
    {
        public RecordingScriptInput MockInput { get; } = new();
        public IScriptInput Input => MockInput;
        public bool AutoRulesEnabled { get; set; } = true;

        private string _areaCode = "G1_wilds";
        private uint _areaHash = 0xAA000001;
        private NumVec2 _player = new(20, 20);
        private int _bossHp = 200;
        private readonly ExplorationTracker _exp = new();
        private readonly Poe2Live.TerrainData _terrain;
        private readonly float[] _camMatrix;

        public MultiZoneCampaignMockRuntime()
        {
            const int W = 120, H = 120;
            var walk = new byte[W * H];
            Array.Fill(walk, (byte)1);
            _terrain = new Poe2Live.TerrainData(walk, W, H);
            _camMatrix = new float[16];
            _camMatrix[0] = 0.0005f;
            _camMatrix[5] = 0.0005f;
            _camMatrix[15] = 1f;
            _exp.Update(_player.X, _player.Y, 1);

            MockInput.OnAction = action =>
            {
                if (action.StartsWith("Tap:0x51") || action.StartsWith("Click:Right"))
                {
                    if (_areaCode == "G1_boss" && _bossHp > 0) _bossHp = 0;
                }
                else if (action.StartsWith("Click:Left"))
                {
                    if (_areaCode == "G1_wilds")
                    {
                        var exitPos = new NumVec2(75, 20);
                        if ((_player - exitPos).Length() <= 24f)
                        {
                            _areaCode = "G1_boss";
                            _areaHash = 0xAA000002;
                            _player = new NumVec2(20, 20);
                            _exp.Update(_player.X, _player.Y, 2);
                        }
                        else
                        {
                            _player += NumVec2.Normalize(exitPos - _player) * 18f;
                            _exp.Update(_player.X, _player.Y, 1);
                        }
                    }
                    else if (_areaCode == "G1_boss")
                    {
                        var npcPos = new NumVec2(45, 25);
                        if ((_player - npcPos).Length() > 18f)
                        {
                            _player += NumVec2.Normalize(npcPos - _player) * 18f;
                            _exp.Update(_player.X, _player.Y, 2);
                        }
                    }
                }
            };
        }

        public void SetScriptPathHighlight(List<(int X, int Y)>? path, string? label) { }

        public ScriptGameSnapshot GetSnapshot()
        {
            var ratio = Poe2.WorldToGridRatio;
            var ents = new List<Poe2Live.EntityDot>();
            if (_areaCode == "G1_wilds")
            {
                // Exit only appears once player has explored within 40 cells!
                if ((_player - new NumVec2(75, 20)).Length() <= 40f)
                {
                    ents.Add(new(10, 0x2001, new NumVec2(75, 20), new Vector3 { X = 75 * ratio, Y = 20 * ratio },
                        Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition",
                        0, 0, true, 0, Poe2Live.Rarity.NonMonster, false));
                }
            }
            else
            {
                ents.Add(new(20, 0x2002, new NumVec2(32, 22), new Vector3 { X = 32 * ratio, Y = 22 * ratio },
                    Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Boss/CampaignBoss",
                    _bossHp, 200, false, 0, Poe2Live.Rarity.Unique, false, IsBoss: true, IsTargetable: true));
                ents.Add(new(21, 0x2003, new NumVec2(45, 25), new Vector3 { X = 45 * ratio, Y = 25 * ratio },
                    Poe2Live.EntityCategory.Npc, "Metadata/NPC/Act1/QuestNpc",
                    0, 0, true, 1, Poe2Live.Rarity.NonMonster, false));
            }
            return new ScriptGameSnapshot(
                InGame: true, IsFocused: true, AreaCode: _areaCode, AreaLevel: 10, AreaHash: _areaHash,
                MapVisible: false, PlayerGrid: _player,
                PlayerWorld: new Vector3 { X = _player.X * ratio, Y = _player.Y * ratio },
                PlayerName: "CampaignTester", PlayerLevel: 15,
                Vitals: new Poe2Live.Vitals(500, 500, 200, 200, 100, 100),
                Entities: ents, Landmarks: Array.Empty<Poe2Live.Landmark>(), Terrain: _terrain,
                ExploredCount: _exp.ExploredCount, IsCellExplored: (x, y) => _exp.IsExplored(x, y),
                CameraMatrix: _camMatrix, WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080);
        }
    }

    private sealed class LiveReadOnlyScriptRuntime : IScriptRuntime
    {
        private readonly ProcessHandle _proc;
        private readonly Poe2Live _live;
        private readonly nint _igs, _ai, _lp;
        private readonly Poe2Live.TerrainData? _terrain;
        private readonly IReadOnlyList<Poe2Live.Landmark> _landmarks;
        private readonly ExplorationTracker _exp = new();
        private readonly RecordingScriptInput _input = new();

        public IScriptInput Input => _input;
        public bool AutoRulesEnabled { get; set; } = true;
        public void SetScriptPathHighlight(List<(int X, int Y)>? path, string? label) { }

        public LiveReadOnlyScriptRuntime(ProcessHandle proc, Poe2Live live, nint igs, nint ai, nint lp)
        {
            _proc = proc;
            _live = live;
            _igs = igs;
            _ai = ai;
            _lp = lp;
            _terrain = live.Terrain(ai);
            _landmarks = live.Landmarks(ai);
        }

        public ScriptGameSnapshot GetSnapshot()
        {
            var grid = _live.PlayerGrid(_lp) ?? NumVec2.Zero;
            var world = _live.PlayerWorld(_lp) ?? default;
            _exp.Update(grid.X, grid.Y, _ai);
            var hwnd = POE2Radar.Overlay.Native.OverlayNative.FindWindowForProcess(_proc.ProcessId);
            SendInputNative.TryGetClientScreenRect(hwnd, out var wx, out var wy, out var ww, out var wh);
            return new ScriptGameSnapshot(
                InGame: true, IsFocused: false,
                AreaCode: _live.AreaCode(_ai),
                AreaLevel: _live.AreaLevel(_ai),
                AreaHash: _live.AreaHash(_ai),
                MapVisible: _live.ReadMap(_igs, _ai).IsVisible,
                PlayerGrid: grid, PlayerWorld: world,
                PlayerName: _live.PlayerName(_lp),
                PlayerLevel: _live.PlayerLevel(_lp),
                Vitals: _live.PlayerVitals(_lp),
                Entities: _live.Entities(_ai),
                Landmarks: _landmarks,
                Terrain: _terrain,
                ExploredCount: _exp.ExploredCount,
                IsCellExplored: (gx, gy) => _exp.IsExplored(gx, gy),
                CameraMatrix: _live.CameraMatrix(_igs),
                WindowX: wx, WindowY: wy,
                WindowWidth: ww > 0 ? ww : 1920,
                WindowHeight: wh > 0 ? wh : 1080,
                NpcDialog: _live.ReadNpcDialog(_igs),
                Quests: _live.ReadQuests(_igs, _ai));
        }
    }

    private sealed class CampaignAutomationMockRuntime : IScriptRuntime
    {
        public RecordingScriptInput MockInput { get; } = new();
        public IScriptInput Input => MockInput;
        public bool AutoRulesEnabled { get; set; } = true;

        private const int WinX = 100;
        private const int WinY = 50;
        private readonly NumVec2 _player = new(20, 50);
        private readonly Poe2Live.TerrainData _terrain;
        private readonly float[] _camMatrix;
        private bool _dialogOpen = true;
        private bool _bossApproached;
        private bool _bossTargetable;
        private int _bossPollCount;
        private int _bossHp = 300;

        public CampaignAutomationMockRuntime()
        {
            const int W = 120, H = 100;
            var walk = new byte[W * H];
            Array.Fill(walk, (byte)1);
            _terrain = new Poe2Live.TerrainData(walk, W, H);

            _camMatrix = new float[16];
            _camMatrix[0] = 0.0005f;
            _camMatrix[5] = 0.0005f;
            _camMatrix[15] = 1f;

            MockInput.OnAction = action =>
            {
                if (action == "Tap:0x1B")
                    _dialogOpen = false;
                else if (!_dialogOpen && action.StartsWith("Click:Left"))
                    _bossApproached = true;
                else if (_bossTargetable && (action.StartsWith("Tap:0x51") || action.StartsWith("Click:Right")))
                    _bossHp = 0;
            };
        }

        public void SetScriptPathHighlight(List<(int X, int Y)>? path, string? label) { }

        public ScriptGameSnapshot GetSnapshot()
        {
            if (_bossApproached && !_bossTargetable && ++_bossPollCount >= 2)
                _bossTargetable = true;

            var ratio = Poe2.WorldToGridRatio;
            var ents = new List<Poe2Live.EntityDot>
            {
                // Farther NPC with active quest marker (must sort first in findQuestNpcs)
                new(101, 0x3001, new NumVec2(60, 50), new Vector3 { X = 60 * ratio, Y = 50 * ratio },
                    Poe2Live.EntityCategory.Npc, "Metadata/NPC/Act1/Una",
                    0, 0, Poi: true, Reaction: 1, Poe2Live.Rarity.NonMonster, Opened: false,
                    IconComplete: false, HasQuestMarker: true),
                // Closer NPC without marker, but with incomplete POI
                new(102, 0x3002, new NumVec2(35, 50), new Vector3 { X = 35 * ratio, Y = 50 * ratio },
                    Poe2Live.EntityCategory.Npc, "Metadata/NPC/Act1/Renly",
                    0, 0, Poi: true, Reaction: 1, Poe2Live.Rarity.NonMonster, Opened: false,
                    IconComplete: false, HasQuestMarker: false),
                // Completed POI NPC (must be excluded from findQuestNpcs and iconComplete=false filter)
                new(103, 0x3003, new NumVec2(30, 50), new Vector3 { X = 30 * ratio, Y = 50 * ratio },
                    Poe2Live.EntityCategory.Npc, "Metadata/NPC/Act1/DoneNpc",
                    0, 0, Poi: true, Reaction: 1, Poe2Live.Rarity.NonMonster, Opened: false,
                    IconComplete: true, HasQuestMarker: false),
                // Dormant boss that transitions to targetable=true
                new(104, 0x3004, new NumVec2(40, 50), new Vector3 { X = 40 * ratio, Y = 50 * ratio },
                    Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Boss/DormantBoss",
                    _bossHp, 300, Poi: false, Reaction: 0, Poe2Live.Rarity.Unique, Opened: false,
                    IsBoss: true, IsTargetable: _bossTargetable),
            };

            var dialog = _dialogOpen
                ? new Poe2Live.NpcDialogInfo(true, "Una",
                [
                    new Poe2Live.UiNode(0x5001, "Introduce", 200f, 120f, 180f, 30f, true, 2),
                    new Poe2Live.UiNode(0x5002, "Accept Quest", 200f, 160f, 180f, 30f, true, 2),
                    new Poe2Live.UiNode(0x5003, "Goodbye", 200f, 200f, 180f, 30f, true, 2),
                ])
                : Poe2Live.NpcDialogInfo.Closed;

            var quests = new Poe2Live.QuestEntry[]
            {
                new("a1q1", "Treacherous Ground", "Slay the Dormant Boss", _bossHp <= 0 ? 0 : 1, _bossHp <= 0),
                new("a1q0", "Reaching Clearfell", "Speak to Una", 0, true),
            };

            return new ScriptGameSnapshot(
                InGame: true, IsFocused: true, AreaCode: "G1_1", AreaLevel: 5, AreaHash: 0x33333333,
                MapVisible: false, PlayerGrid: _player,
                PlayerWorld: new Vector3 { X = _player.X * ratio, Y = _player.Y * ratio },
                PlayerName: "QuestTester", PlayerLevel: 10,
                Vitals: new Poe2Live.Vitals(500, 500, 200, 200, 50, 50),
                Entities: ents, Landmarks: Array.Empty<Poe2Live.Landmark>(), Terrain: _terrain,
                ExploredCount: 25, IsCellExplored: static (_, _) => false,
                CameraMatrix: _camMatrix, WindowX: WinX, WindowY: WinY, WindowWidth: 1920, WindowHeight: 1080,
                NpcDialog: dialog, Quests: quests);
        }
    }

    private static void TestHighDpiUiScalingAndVerifyScript()
    {
        var dir = CreateTempDir();
        try
        {
            var rt = new HighDpiDialogAndTownMockRuntime();
            var storage = new ScriptStorage(dir);
            using var engine = new ScriptEngine(rt, storage);

            // 1) Verify built-in 04_verify_underlying_apis.js runs cleanly in Dry-Run with zero failures
            Assert(storage.Read("04_verify_underlying_apis.js") != null, "04_verify_underlying_apis.js should be seeded");
            Assert(engine.RunFile("04_verify_underlying_apis.js", dryRun: true), "RunFile failed");
            Assert(engine.WaitForExit(5000), "04_verify_underlying_apis.js timed out");
            var st = engine.GetStatus();
            Assert(st.LastError == null, $"Unexpected script error: {st.LastError}");
            Assert(st.Logs.Any(l => l.Message.Contains("UNDERLYING_API_VERIFY_PASS")),
                "04_verify_underlying_apis.js did not report UNDERLYING_API_VERIFY_PASS");
            Assert(rt.MockInput.Actions.Count == 0, "Dry-run must send zero real OS inputs");

            // 2) Verify High-DPI scaling (2560x1600 canvas -> 1706x897@(0,23) window) & targetable NPC filtering
            const string js = """
                const npcs = world.findQuestNpcs();
                if (npcs.length !== 1 || npcs[0].shortName !== "Una") {
                  throw new Error("Expected only targetable Una, got: " + npcs.map(n => n.shortName).join(","));
                }
                const opts = ui.dialogOptions();
                if (opts.length !== 2) throw new Error("Expected 2 dialog options, got " + opts.length);
                const buy = opts[0];
                // Raw (1965.8, 871, 214x33) on 1600p uniform height-scaled canvas -> 1706x897@(0,23):
                // uniform scale = 897 / 1600 = 0.560625
                // centerX = (1965.8 + 107) * (897 / 1600) = 1162.1 -> 1162
                // centerY = 23 + (871 + 16.5) * (897 / 1600) = 23 + 497.6 = 520.6 -> 521
                if (buy.screenX < 1159 || buy.screenX > 1165 || buy.screenY < 518 || buy.screenY > 524) {
                  throw new Error(`Unexpected scaled click point (${buy.screenX},${buy.screenY})`);
                }
                const res = ui.selectDialog("Buy or Sell");
                if (!res.ok) throw new Error("selectDialog failed: " + res.reason);
                log("HIGHDPI_VERIFY_OK");
                """;
            Assert(engine.RunCode(js, "highdpi_check.js", dryRun: false), "RunCode failed");
            Assert(engine.WaitForExit(5000), "highdpi_check.js timed out");
            var st2 = engine.GetStatus();
            Assert(st2.LastError == null, $"highdpi_check error: {st2.LastError}");
            Assert(st2.Logs.Any(l => l.Message.Contains("HIGHDPI_VERIFY_OK")), "Missing HIGHDPI_VERIFY_OK");
            Assert(rt.MockInput.Actions.Any(a => a is "Click:Left@1162,520" or "Click:Left@1162,521"),
                "Expected uniform-height scaled click near (1162,521), got: " + string.Join(", ", rt.MockInput.Actions));
        }
        finally { Directory.Delete(dir, true); }
    }

    private sealed class HighDpiDialogAndTownMockRuntime : IScriptRuntime
    {
        public RecordingScriptInput MockInput { get; } = new();
        public IScriptInput Input => MockInput;
        public bool AutoRulesEnabled { get; set; }
        private readonly Poe2Live.TerrainData _terrain;
        private readonly float[] _camMatrix;

        public HighDpiDialogAndTownMockRuntime()
        {
            const int W = 100, H = 100;
            var walk = new byte[W * H];
            Array.Fill(walk, (byte)1);
            _terrain = new Poe2Live.TerrainData(walk, W, H);
            _camMatrix = new float[16];
            _camMatrix[0] = 0.0005f;
            _camMatrix[5] = 0.0005f;
            _camMatrix[15] = 1f;
        }

        public void SetScriptPathHighlight(List<(int X, int Y)>? path, string? label) { }

        public ScriptGameSnapshot GetSnapshot()
        {
            var ratio = Poe2.WorldToGridRatio;
            var ents = new List<Poe2Live.EntityDot>
            {
                // Active targetable town NPC
                new(201, 0x4001, new NumVec2(40, 40), new Vector3 { X = 40 * ratio, Y = 40 * ratio },
                    Poe2Live.EntityCategory.Npc, "Metadata/NPC/Act1/Una",
                    0, 0, Poi: true, Reaction: 1, Poe2Live.Rarity.NonMonster, Opened: false,
                    IsTargetable: true, IconComplete: false, HasQuestMarker: true),
                // Hidden quest-phase copy (must be excluded by findQuestNpcs)
                new(202, 0x4002, new NumVec2(40, 40), new Vector3 { X = 40 * ratio, Y = 40 * ratio },
                    Poe2Live.EntityCategory.Npc, "Metadata/NPC/Act1/UnaVisitedAct2",
                    0, 0, Poi: true, Reaction: 1, Poe2Live.Rarity.NonMonster, Opened: false,
                    IsTargetable: false, IconComplete: false, HasQuestMarker: true),
                // Area transition for nav.findPath check
                new(203, 0x4003, new NumVec2(70, 40), new Vector3 { X = 70 * ratio, Y = 40 * ratio },
                    Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition",
                    0, 0, Poi: true, Reaction: 1, Poe2Live.Rarity.NonMonster, Opened: false),
            };

            var dialog = new Poe2Live.NpcDialogInfo(
                IsOpen: true,
                Title: "Una",
                Options:
                [
                    new Poe2Live.UiNode(0x6001, "Buy or Sell items", 1965.8f, 871f, 214f, 33f, true, 4),
                    new Poe2Live.UiNode(0x6002, "Goodbye", 2067.8f, 971f, 111f, 33f, true, 4),
                ],
                CanvasWidth: 2560f,
                CanvasHeight: 1600f);

            var quests = new Poe2Live.QuestEntry[]
            {
                new("ui_quest_0", "Treacherous Ground", "", 1, false),
                new("ui_quest_1", "Search Clearfell to find the Mud Burrow entrance", "", 1, false),
            };

            return new ScriptGameSnapshot(
                InGame: true, IsFocused: true, AreaCode: "G1_town", AreaLevel: 15, AreaHash: 0x44444444,
                MapVisible: false, PlayerGrid: new NumVec2(30, 40),
                PlayerWorld: new Vector3 { X = 30 * ratio, Y = 40 * ratio },
                PlayerName: "COARROW", PlayerLevel: 3,
                Vitals: new Poe2Live.Vitals(56, 66, 56, 56, 0, 0),
                Entities: ents, Landmarks: Array.Empty<Poe2Live.Landmark>(), Terrain: _terrain,
                ExploredCount: 50, IsCellExplored: static (_, _) => false,
                CameraMatrix: _camMatrix, WindowX: 0, WindowY: 23, WindowWidth: 1706, WindowHeight: 897,
                NpcDialog: dialog, Quests: quests);
        }
    }

    private static int GetFreeLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static bool WaitForCondition(Func<bool> predicate, int timeoutMs = 4000, int pollMs = 15)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds <= timeoutMs)
        {
            if (predicate()) return true;
            Thread.Sleep(pollMs);
        }
        return predicate();
    }

    private static void TestScriptSessionLifecycleAndRapidRestart()
    {
        var dir = CreateTempDir();
        try
        {
            var storage = new ScriptStorage(dir);
            var mock = new MockScriptRuntime();
            using var engine = new ScriptEngine(mock, storage);

            Assert(engine.RunCode("while (isRunning()) { sleep(20); }", "session1_long.js", dryRun: true),
                "Failed to start session1");
            Assert(WaitForCondition(() => engine.IsRunning && engine.GetStatus().SessionId > 0, 2000),
                "session1 did not become active");
            var s1 = engine.GetStatus().SessionId;

            Assert(engine.RunCode("script.setStep('done_s2'); log('SESSION2_OK');", "session2_short.js", dryRun: true),
                "Failed to rapidly restart with session2");
            Assert(engine.WaitForExit(5000), "session2 timed out");

            var finalStatus = engine.GetStatus();
            var s2 = finalStatus.SessionId;
            Assert(s1 > 0 && s2 > s1, $"Expected monotonic SessionId s2 > s1, got s1={s1}, s2={s2}");
            Assert(finalStatus.ScriptName == "session2_short.js",
                $"Expected final ScriptName=session2_short.js, got {finalStatus.ScriptName}");
            Assert(finalStatus.State == "Completed",
                $"Expected final State=Completed, got {finalStatus.State}");
            Assert(!finalStatus.Running, "Expected final Running=false");
            Assert(finalStatus.LastError == null, $"Unexpected session2 error: {finalStatus.LastError}");
            Assert(finalStatus.Logs.Any(l => l.Message.Contains("SESSION2_OK")), "Missing SESSION2_OK log");

            var recent = engine.GetRecentSessions();
            var rec1 = recent.FirstOrDefault(r => r.SessionId == s1 && r.ScriptName == "session1_long.js");
            var rec2 = recent.FirstOrDefault(r => r.SessionId == s2 && r.ScriptName == "session2_short.js");
            Assert(rec1 != null, "GetRecentSessions() missing replaced session1");
            Assert(rec2 != null, "GetRecentSessions() missing completed session2");
            Assert(rec1!.FinalState == ScriptSessionState.Cancelled,
                $"Expected session1 FinalState=Cancelled, got {rec1.FinalState}");
            Assert(rec2!.FinalState == ScriptSessionState.Completed,
                $"Expected session2 FinalState=Completed, got {rec2.FinalState}");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestDebuggerLoopBreakpointsAndEvalStopGuard()
    {
        var dir = CreateTempDir();
        try
        {
            var storage = new ScriptStorage(dir);
            var mock = new MockScriptRuntime();
            using var engine = new ScriptEngine(mock, storage);

            var loopJs =
                "let sum = 0;\n" +                     // line 1
                "for (let i = 0; i < 3; i++) {\n" +    // line 2
                "  sum += i;\n" +                      // line 3 (breakpoint)
                "  log('ITER_DONE=' + i);\n" +         // line 4
                "}\n" +                                // line 5
                "log('LOOP_SUM=' + sum);\n";           // line 6

            Assert(engine.RunCode(loopJs, "loop_bp.js", dryRun: true, debugMode: true, breakpoints: [3]),
                "Failed to start loop breakpoint script");

            var seenIterations = new List<string>();
            for (int iter = 0; iter < 3; iter++)
            {
                Assert(engine.WaitUntilPaused(4000), $"Debugger did not pause on loop iteration {iter}");
                var st = engine.GetStatus();
                Assert(st.Paused && st.CurrentLine == 3,
                    $"Iteration {iter}: expected pause on line 3, got paused={st.Paused} line={st.CurrentLine}");

                var iVar = st.Variables.FirstOrDefault(v => v.Name == "i");
                Assert(iVar != null && iVar.Value == iter.ToString(),
                    $"Iteration {iter}: expected local var i={iter}, got {iVar?.Value ?? "<missing>"}");

                var evalI = engine.Evaluate("i");
                Assert(evalI.Ok && evalI.Value == iter.ToString(),
                    $"Iteration {iter}: paused Evaluate('i') expected {iter}, got ok={evalI.Ok} val={evalI.Value} err={evalI.Error}");

                seenIterations.Add(iVar!.Value);
                engine.Continue();

                var expectedLog = $"ITER_DONE={iter}";
                Assert(WaitForCondition(() => engine.GetStatus().Logs.Any(l => l.Message.Contains(expectedLog)), 4000),
                    $"Loop iteration {iter} did not resume and log {expectedLog}");
            }

            Assert(engine.WaitForExit(4000), "Loop breakpoint script did not finish after 3 iterations");
            var loopFinal = engine.GetStatus();
            Assert(loopFinal.LastError == null, $"Unexpected loop error: {loopFinal.LastError}");
            Assert(seenIterations.SequenceEqual(["0", "1", "2"]),
                $"Expected loop pauses [0,1,2], got [{string.Join(",", seenIterations)}]");
            Assert(loopFinal.Logs.Any(l => l.Message.Contains("LOOP_SUM=3")), "Missing LOOP_SUM=3 log");

            var pauseJs =
                "const baseVal = 10;\n" +              // line 1
                "let res = baseVal + 5;\n" +           // line 2 (breakpoint)
                "while (isRunning()) { sleep(20); }\n";// line 3

            Assert(engine.RunCode(pauseJs, "eval_stop_guard.js", dryRun: true, debugMode: true, breakpoints: [2]),
                "Failed to start paused-eval guard script");
            Assert(engine.WaitUntilPaused(4000), "Did not pause at line 2 for eval-stop guard");

            var quickEval = engine.Evaluate("1 + 2");
            Assert(quickEval.Ok && quickEval.Value == "3",
                $"Paused Evaluate('1 + 2') expected 3, got ok={quickEval.Ok} val={quickEval.Value} err={quickEval.Error}");

            var bgEvalTask = Task.Run(() => engine.Evaluate("sleep(2000); 1 + 2"));
            Thread.Sleep(40);

            var stopSw = Stopwatch.StartNew();
            engine.Stop();
            stopSw.Stop();

            Assert(stopSw.ElapsedMilliseconds < 1500,
                $"Stop() while paused eval was active took too long ({stopSw.ElapsedMilliseconds}ms)");
            Assert(bgEvalTask.Wait(2000), "Background paused Evaluate() did not unblock after Stop()");
            Assert(!engine.IsRunning && !engine.IsPaused, "Engine should be fully stopped and unpaused");
            Assert(engine.GetStatus().State == "Cancelled",
                $"Expected State=Cancelled after Stop(), got {engine.GetStatus().State}");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestDryRunInputGuardIsolation()
    {
        var dir = CreateTempDir();
        try
        {
            var storage = new ScriptStorage(dir);
            var mock = new CampaignAutomationMockRuntime();
            using var engine = new ScriptEngine(mock, storage);

            const string js = """
                input.tap("Q");
                input.keyDown("W");
                input.keyUp("W");
                input.moveMouse(320, 240);
                input.click(500, 400, "LMB");
                nav.stepToward(80, 50);
                const bosses = world.findBosses(250);
                if (bosses.length === 0) throw new Error("boss missing");
                if (!combat.attack(bosses[0], "RMB")) throw new Error("combat.attack returned false");
                const sel = ui.selectDialog("Accept");
                if (!sel.ok) throw new Error("ui.selectDialog failed: " + sel.reason);
                log("DRY_GUARD_ISO_OK");
                """;

            Assert(engine.RunCode(js, "dry_guard_iso.js", dryRun: true), "RunCode failed");
            Assert(engine.WaitForExit(5000), "Dry-run isolation script timed out");

            var status = engine.GetStatus();
            var actions = engine.GetLastDryRunActions();

            Assert(status.LastError == null, $"Unexpected dry-run error: {status.LastError}");
            Assert(status.Logs.Any(l => l.Message.Contains("DRY_GUARD_ISO_OK")), "Missing DRY_GUARD_ISO_OK log");
            Assert(mock.MockInput.Actions.Count == 0,
                $"Real RecordingScriptInput leaked {mock.MockInput.Actions.Count} actions: {string.Join(", ", mock.MockInput.Actions)}");
            Assert(mock.MockInput.ReleaseAllCalls == 0,
                $"Dry-run must not call ReleaseAll on real input, got {mock.MockInput.ReleaseAllCalls}");
            Assert(actions.Count >= 6, $"Expected >= 6 recorded DryRunActions, got {actions.Count}");
            Assert(status.DryRunActionCount == actions.Count,
                $"status.DryRunActionCount ({status.DryRunActionCount}) != GetLastDryRunActions().Count ({actions.Count})");
            Assert(actions.All(a => !string.IsNullOrWhiteSpace(a.Kind) && !string.IsNullOrWhiteSpace(a.Detail)),
                "Every DryRunAction must have non-empty Kind and Detail");
            Assert(actions.Any(a => a.Kind == "Tap"), "Expected Tap DryRunAction");
            Assert(actions.Any(a => a.Kind == "KeyDown"), "Expected KeyDown DryRunAction");
            Assert(actions.Any(a => a.Kind == "KeyUp"), "Expected KeyUp DryRunAction");
            Assert(actions.Any(a => a.Kind == "MouseMove"), "Expected MouseMove DryRunAction");
            Assert(actions.Count(a => a.Kind == "MouseClick") >= 4,
                $"Expected >= 4 MouseClick DryRunActions (click, stepToward, attack, selectDialog), got {actions.Count(a => a.Kind == "MouseClick")}");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestConcurrentStressConfigExplorationLandmarks()
    {
        var dir = CreateTempDir();
        try
        {
            var watched = new WatchedEntities(Path.Combine(dir, "watched.json"));
            var pathing = new PathingTargets(Path.Combine(dir, "pathing.json"));
            var settings = RadarSettings.Load(Path.Combine(dir, "settings.json"));
            var exploration = new ExplorationTracker();
            var exceptions = new ConcurrentBag<Exception>();

            const int workers = 8;
            const int iterations = 160;
            var tasks = new Task[workers];

            for (int w = 0; w < workers; w++)
            {
                int workerId = w;
                tasks[w] = Task.Run(() =>
                {
                    try
                    {
                        var area = new AreaIdentity("G1_stress", 0x9999u);
                        for (int i = 0; i < iterations; i++)
                        {
                            var pat = $"Stress/W{workerId}/Item{i % 5}";
                            watched.Add(pat, $"Label{i}", "#ffaa00", 6f + (i % 3));
                            watched.Update(pat, label: $"Upd{i}", enabled: (i % 2) == 0);
                            _ = watched.All.Count;
                            _ = watched.IsWatched($"Metadata/{pat}/Sub");
                            if (i % 3 == 0) watched.Remove(pat);

                            var pPat = $"PathTarget_W{workerId}_{i % 4}";
                            pathing.Add(pPat, $"PT{i}");
                            _ = pathing.CycleNext();
                            _ = pathing.All.Count;
                            if (i % 3 == 0) pathing.Remove(pPat);

                            settings.WithLock(s =>
                            {
                                s.FpsCap = 60 + (i % 60);
                                s.MonsterDotSize = 2.5f + (i % 4) * 0.25f;
                            });
                            var json = settings.ToJsonSnapshot();
                            Assert(json.Contains("fpsCap"), "ToJsonSnapshot missing fpsCap");
                            if (i % 8 == 0) settings.Save();

                            float px = 20 + ((workerId * 7 + i) % 80);
                            float py = 20 + ((workerId * 11 + i) % 80);
                            exploration.Update(px, py, area);
                            _ = exploration.IsExplored((int)px, (int)py);
                            _ = exploration.ExploredCount;
                            if (i % 10 == 0) _ = exploration.SnapshotVisited();

                            var lever = CustomLandmarkData.TryMatch(
                                "Sanctum_1",
                                "Metadata/Terrain/Gallows/Leagues/Sanctum/Objects/SanctumGenericLever");
                            Assert(lever == "Lever", $"Expected 'Lever' for Sanctum_1 prefix match, got '{lever}'");
                        }
                    }
                    catch (Exception ex)
                    {
                        exceptions.Add(ex);
                    }
                });
            }

            Task.WaitAll(tasks);
            Assert(exceptions.IsEmpty,
                $"Concurrent stress threw {exceptions.Count} exception(s), first: {exceptions.FirstOrDefault()}");

            var crystal = CustomLandmarkData.TryMatch(
                "Sanctum_1",
                "Metadata/Monsters/MarakethSanctumTrial/Hazards/HourglassLethal");
            Assert(crystal == "Crystal", $"Expected 'Crystal' for Sanctum* wildcard match, got '{crystal}'");
            Assert(exploration.ExploredCount > 0, "Expected ExploredCount > 0 after concurrent updates");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestOfflineSimulatorMazeAndDeterminism()
    {
        var dir = CreateTempDir();
        try
        {
            var fixedUtc = new DateTime(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc);

            var mazeSim = new OfflineSimulatorRuntime(SimScenarios.NarrowCorridorMaze(), fixedUtc);
            var mazeStorage = new ScriptStorage(Path.Combine(dir, "maze"));
            using (var engine = new ScriptEngine(mazeSim, mazeStorage))
            {
                const string mazeJs = """
                    const blockedPt = world.gridToScreen(60, 75);
                    if (!blockedPt.onScreen) throw new Error("blockedPt off-screen");
                    input.click(blockedPt.screenX, blockedPt.screenY, "LMB", 300);

                    const navRes = nav.moveTo(100, 75, { arriveDist: 14, stepGrid: 8, holdMs: 90, timeoutMs: 30000 });
                    if (!navRes.arrived) throw new Error("nav.moveTo did not arrive: " + JSON.stringify(navRes));
                    const dist = player.distanceTo(100, 75);
                    if (dist > 16) throw new Error("Final distance too far: " + dist);
                    log("MAZE_ARRIVED dist=" + dist);
                    """;

                var wallSw = Stopwatch.StartNew();
                Assert(engine.RunCode(mazeJs, "maze_nav.js", dryRun: false), "Failed to start maze script");
                Assert(engine.WaitForExit(5000), "Maze navigation script timed out");
                wallSw.Stop();

                var st = engine.GetStatus();
                var metrics = mazeSim.GetMetrics();
                Assert(st.LastError == null, $"Maze script error: {st.LastError}");
                Assert(metrics.WallCollisions > 0, $"Expected WallCollisions > 0 from direct wall click, got {metrics.WallCollisions}");
                var finalDist = (mazeSim.PlayerGrid - new NumVec2(100f, 75f)).Length();
                Assert(finalDist <= 16f, $"Expected final distance <= 16, got {finalDist:F2}");
                Assert(wallSw.ElapsedMilliseconds < 1500,
                    $"Maze VirtualClock run exceeded 1500ms wall-clock: {wallSw.ElapsedMilliseconds}ms");
            }

            const string clearfellJs = """
                const unaTalk = nav.interact("Una", { arriveDist: 18, timeoutMs: 10000 });
                if (!unaTalk.ok) throw new Error("Failed to interact with Una: " + JSON.stringify(unaTalk));
                if (!waitUntil(() => ui.isDialogOpen(), 2000, 50)) throw new Error("Una dialog did not open");
                const dlgRes = ui.selectDialog("Secrets in the Dark", 100);
                if (!dlgRes.ok) throw new Error("selectDialog failed: " + JSON.stringify(dlgRes));

                // Step south first so movement clicks toward Clearfell exit stay clear of Una's interaction radius
                const clearUna = nav.moveTo(30, 56, { arriveDist: 8, stepGrid: 10, holdMs: 100, timeoutMs: 10000 });
                if (!clearUna.arrived) throw new Error("Failed to step around Una: " + JSON.stringify(clearUna));

                const exitRes = nav.interact("Clearfell", { arriveDist: 18, expectZoneChange: true, timeoutMs: 15000 });
                if (!exitRes.ok || !exitRes.zoneChanged) throw new Error("Failed to enter G1_2: " + JSON.stringify(exitRes));
                if (game.areaCode() !== "G1_2") throw new Error("Expected G1_2, got " + game.areaCode());

                const bosses = world.findBosses(250);
                if (bosses.length === 0) throw new Error("Boss missing in G1_2");
                const moveBoss = nav.moveTo(bosses[0].x, bosses[0].y, { arriveDist: 20, combatRadius: 45, timeoutMs: 25000 });
                if (!moveBoss.arrived) throw new Error("Did not reach boss: " + JSON.stringify(moveBoss));

                const woke = waitUntil(() => {
                  const b = world.findBosses(250);
                  return b.length > 0 && b[0].targetable;
                }, 4000, 50);
                if (!woke) throw new Error("Boss never woke up");

                const clearRes = combat.clearNearby({ radius: 80, skills: ["Q", "RMB"], timeoutMs: 15000 });
                if (!clearRes.cleared) throw new Error("Failed to clear boss: " + JSON.stringify(clearRes));
                if (!quest.isCompleted("a1q1_clearfell")) throw new Error("Clearfell quest not completed");
                log("CLEARFELL_DONE");
                """;

            SimMetrics RunClearfellOnce(string subDir)
            {
                var sim = new OfflineSimulatorRuntime(SimScenarios.ClearfellCampaign(), fixedUtc);
                var storage = new ScriptStorage(Path.Combine(dir, subDir));
                using var engine = new ScriptEngine(sim, storage);
                Assert(engine.RunCode(clearfellJs, "clearfell_campaign.js", dryRun: false), $"Failed to start {subDir}");
                Assert(engine.WaitForExit(8000), $"{subDir} timed out");
                var st = engine.GetStatus();
                Assert(st.LastError == null, $"{subDir} error: {st.LastError}");
                Assert(st.Logs.Any(l => l.Message.Contains("CLEARFELL_DONE")), $"{subDir} missing CLEARFELL_DONE");
                return sim.GetMetrics();
            }

            var m1 = RunClearfellOnce("cf1");
            var m2 = RunClearfellOnce("cf2");

            Assert(m1.FinalAreaCode == "G1_2", $"Expected FinalAreaCode=G1_2, got {m1.FinalAreaCode}");
            Assert(m1.Kills >= 1, $"Expected Kills >= 1, got {m1.Kills}");
            Assert(m1.QuestsCompleted >= 1, $"Expected QuestsCompleted >= 1, got {m1.QuestsCompleted}");
            Assert(m1.ZonesVisited.SequenceEqual(["G1_town", "G1_2"]),
                $"Unexpected ZonesVisited: [{string.Join(",", m1.ZonesVisited)}]");

            Assert(m1.Kills == m2.Kills, $"Non-deterministic Kills: {m1.Kills} vs {m2.Kills}");
            Assert(m1.ZonesVisited.SequenceEqual(m2.ZonesVisited), "Non-deterministic ZonesVisited");
            Assert(m1.FinalAreaCode == m2.FinalAreaCode, $"Non-deterministic FinalAreaCode: {m1.FinalAreaCode} vs {m2.FinalAreaCode}");
            Assert(m1.QuestsCompleted == m2.QuestsCompleted, $"Non-deterministic QuestsCompleted: {m1.QuestsCompleted} vs {m2.QuestsCompleted}");
            Assert(m1.VirtualElapsedMs == m2.VirtualElapsedMs,
                $"Non-deterministic VirtualElapsedMs: {m1.VirtualElapsedMs} vs {m2.VirtualElapsedMs}");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestOfflineSimulatorHighDpiAndMultiPhaseBoss()
    {
        var dir = CreateTempDir();
        try
        {
            var fixedUtc = new DateTime(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc);

            var dpiSim = new OfflineSimulatorRuntime(SimScenarios.HighDpiTownDialog(), fixedUtc);
            var dpiStorage = new ScriptStorage(Path.Combine(dir, "highdpi"));
            using (var engine = new ScriptEngine(dpiSim, dpiStorage))
            {
                const string dpiJs = """
                    const allNpcs = world.findNpcs();
                    if (allNpcs.length !== 2) throw new Error("Expected 2 raw NPCs (Una + UnaVisitedAct2), got " + allNpcs.length);
                    const questNpcs = world.findQuestNpcs();
                    if (questNpcs.length !== 1 || questNpcs[0].shortName !== "Una") {
                      throw new Error("findQuestNpcs must filter out hidden UnaVisitedAct2, got: " + JSON.stringify(questNpcs));
                    }

                    const talk = nav.interact({ category: "Npc", hasQuestMarker: true, targetable: true }, { arriveDist: 18, timeoutMs: 8000 });
                    if (!talk.ok) throw new Error("Failed to interact with Una: " + JSON.stringify(talk));
                    if (!waitUntil(() => ui.isDialogOpen(), 2000, 50)) throw new Error("Una dialog never opened");

                    const sel = ui.selectDialog("Secrets in the Dark", 100);
                    if (!sel.ok) throw new Error("selectDialog failed: " + JSON.stringify(sel));
                    if (ui.isDialogOpen()) throw new Error("Dialog should close after selecting Secrets in the Dark");
                    if (!quest.isCompleted("secrets_in_the_dark")) throw new Error("Quest should be completed");
                    log("SIM_HIGHDPI_DIALOG_OK");
                    """;

                Assert(engine.RunCode(dpiJs, "sim_highdpi.js", dryRun: false), "Failed to start HighDpiTownDialog script");
                Assert(engine.WaitForExit(5000), "HighDpiTownDialog script timed out");

                var st = engine.GetStatus();
                var metrics = dpiSim.GetMetrics();
                Assert(st.LastError == null, $"HighDpiTownDialog error: {st.LastError}");
                Assert(st.Logs.Any(l => l.Message.Contains("SIM_HIGHDPI_DIALOG_OK")), "Missing SIM_HIGHDPI_DIALOG_OK log");
                Assert(metrics.DialogOptionsSelected >= 1,
                    $"Expected DialogOptionsSelected >= 1, got {metrics.DialogOptionsSelected}");
                Assert(metrics.QuestsCompleted >= 1,
                    $"Expected QuestsCompleted >= 1, got {metrics.QuestsCompleted}");
            }

            var bossSim = new OfflineSimulatorRuntime(SimScenarios.MultiPhaseBoss(), fixedUtc);
            var bossStorage = new ScriptStorage(Path.Combine(dir, "boss"));
            using (var engine = new ScriptEngine(bossSim, bossStorage))
            {
                const string bossJs = """
                    const bosses = world.findBosses(250);
                    if (bosses.length !== 1 || bosses[0].targetable) {
                      throw new Error("Expected 1 dormant boss (targetable=false), got: " + JSON.stringify(bosses));
                    }
                    if (world.findMonsters(250).length !== 0) {
                      throw new Error("Dormant boss should not appear in findMonsters()");
                    }

                    const approach = nav.moveTo(bosses[0].x, bosses[0].y, { arriveDist: 20, timeoutMs: 15000 });
                    if (!approach.arrived) throw new Error("Failed to approach dormant boss: " + JSON.stringify(approach));

                    const woke = waitUntil(() => {
                      const b = world.findBosses(250);
                      return b.length > 0 && b[0].targetable;
                    }, 3000, 50);
                    if (!woke) throw new Error("Dormant boss did not wake up");

                    const clearRes = combat.clearNearby({ radius: 80, skills: ["Q", "RMB"], timeoutMs: 10000 });
                    if (!clearRes.cleared) throw new Error("Failed to kill awakened boss: " + JSON.stringify(clearRes));
                    if (world.findBosses(250).length !== 0) throw new Error("Killed boss still returned by findBosses()");
                    if (!quest.isCompleted("boss_hunt")) throw new Error("boss_hunt quest not completed");
                    log("SIM_MULTIPHASE_BOSS_OK");
                    """;

                var sw = Stopwatch.StartNew();
                Assert(engine.RunCode(bossJs, "sim_boss.js", dryRun: false), "Failed to start MultiPhaseBoss script");
                Assert(engine.WaitForExit(5000), "MultiPhaseBoss script timed out");
                sw.Stop();

                var st = engine.GetStatus();
                var metrics = bossSim.GetMetrics();
                Assert(st.LastError == null, $"MultiPhaseBoss error: {st.LastError}");
                Assert(st.Logs.Any(l => l.Message.Contains("SIM_MULTIPHASE_BOSS_OK")), "Missing SIM_MULTIPHASE_BOSS_OK log");
                Assert(metrics.Kills >= 1, $"Expected Kills >= 1, got {metrics.Kills}");
                Assert(metrics.QuestsCompleted >= 1, $"Expected QuestsCompleted >= 1, got {metrics.QuestsCompleted}");
                Assert(sw.ElapsedMilliseconds < 1500, $"MultiPhaseBoss VirtualClock took too long: {sw.ElapsedMilliseconds}ms");
            }
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestSnapshotReplayE2E()
    {
        var dir = CreateTempDir();
        try
        {
            var jsonlPath = Path.Combine(dir, "clearfell_recording.jsonl");
            var fixedUtc = new DateTime(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc);

            var sim = new OfflineSimulatorRuntime(SimScenarios.ClearfellCampaign(), fixedUtc);
            var recStorage = new ScriptStorage(Path.Combine(dir, "rec"));
            using (var recorder = new SnapshotRecorder(jsonlPath, "clearfell_replay_test"))
            {
                recorder.Record(sim.GetSnapshot(), 0);
                sim.StepTime(200);
                recorder.Record(sim.GetSnapshot(), 200);
                sim.StepTime(200);
                recorder.Record(sim.GetSnapshot(), 400);

                using (var navEngine = new ScriptEngine(sim, recStorage))
                {
                    const string transitionJs = """
                        const bypassUna = nav.moveTo(30, 56, { arriveDist: 8, stepGrid: 10, holdMs: 100, timeoutMs: 10000 });
                        if (!bypassUna.arrived) throw new Error("Failed to step around Una: " + JSON.stringify(bypassUna));
                        const res = nav.interact("Clearfell", { arriveDist: 18, expectZoneChange: true, timeoutMs: 15000 });
                        if (!res.ok || !res.zoneChanged) throw new Error("Failed to transition to G1_2: " + JSON.stringify(res));
                        """;
                    Assert(navEngine.RunCode(transitionJs, "enter_g1_2.js", dryRun: false), "Failed to start transition script");
                    Assert(navEngine.WaitForExit(5000), "Transition script timed out");
                    Assert(navEngine.GetStatus().LastError == null, $"Transition script error: {navEngine.GetStatus().LastError}");
                }

                Assert(sim.CurrentZoneCode == "G1_2", $"Expected G1_2 after transition, got {sim.CurrentZoneCode}");
                recorder.Record(sim.GetSnapshot(), 600);
                sim.StepTime(200);
                recorder.Record(sim.GetSnapshot(), 800);
                sim.StepTime(200);
                recorder.Record(sim.GetSnapshot(), 1000);
                Assert(recorder.FrameCount == 6, $"Expected 6 recorded frames, got {recorder.FrameCount}");
            }

            var lines = File.ReadAllLines(jsonlPath);
            Assert(lines.Length == 7, $"Expected 1 header + 6 frame lines, got {lines.Length}");
            var rleByAreaHash = new Dictionary<uint, int>();
            int totalRleFrames = 0;
            for (int i = 1; i < lines.Length; i++)
            {
                using var doc = JsonDocument.Parse(lines[i]);
                var root = doc.RootElement;
                var hash = root.GetProperty("areaHash").GetUInt32();
                if (root.TryGetProperty("terrainRle", out var rleEl) && rleEl.ValueKind == JsonValueKind.String)
                {
                    var rle = rleEl.GetString()!;
                    var tw = root.GetProperty("terrainWidth").GetInt32();
                    var th = root.GetProperty("terrainHeight").GetInt32();
                    var rawCells = tw * th;
                    Assert(rle.Length > 0 && rle.Length < rawCells / 10,
                        $"Expected compact RLE terrain (<10% of {rawCells} cells), got length {rle.Length}");
                    totalRleFrames++;
                    rleByAreaHash[hash] = rleByAreaHash.GetValueOrDefault(hash) + 1;
                }
            }
            Assert(totalRleFrames == 2, $"Expected terrainRle emitted exactly twice (once per zone), got {totalRleFrames}");
            Assert(rleByAreaHash.Count == 2 && rleByAreaHash.Values.All(c => c == 1),
                "Each AreaHash must emit terrainRle exactly once");

            const string replayJs = """
                const seen = [];
                for (let step = 0; step < 6; step++) {
                  const tInfo = world.terrainInfo();
                  if (!tInfo.ready || tInfo.width <= 0 || tInfo.height <= 0) {
                    throw new Error("Terrain missing on replay step " + step + ": " + JSON.stringify(tInfo));
                  }
                  const area = game.areaCode();
                  if (seen.indexOf(area) < 0) seen.push(area);
                  input.tap("Q");
                  nav.stepToward(60, 60);
                  sleep(200);
                }
                log("REPLAY_AREAS=" + seen.join(","));
                """;

            var replay = SessionReplayRuntime.LoadFromFile(jsonlPath, initialUtc: fixedUtc);
            var replayStorage = new ScriptStorage(Path.Combine(dir, "replay"));
            using (var engine = new ScriptEngine(replay, replayStorage))
            {
                Assert(engine.RunCode(replayJs, "replay_dry.js", dryRun: true), "Failed to start replay dry-run script");
                Assert(engine.WaitForExit(5000), "Replay dry-run script timed out");

                var st = engine.GetStatus();
                Assert(st.LastError == null, $"Replay dry-run error: {st.LastError}");
                Assert(st.Logs.Any(l => l.Message.Contains("REPLAY_AREAS=G1_town,G1_2")),
                    "Replay script did not observe both G1_town and G1_2");

                var dryActions = engine.GetLastDryRunActions();
                Assert(dryActions.Count >= 6, $"Expected >= 6 captured DryRunActions, got {dryActions.Count}");
                Assert(st.DryRunActionCount == dryActions.Count,
                    $"DryRunActionCount ({st.DryRunActionCount}) mismatch with GetLastDryRunActions().Count ({dryActions.Count})");

                var summary = replay.GetSummary();
                Assert(summary.TotalFrames == 6, $"Expected TotalFrames=6, got {summary.TotalFrames}");
                Assert(summary.FramesPlayed == 6, $"Expected FramesPlayed=6, got {summary.FramesPlayed}");
                Assert(summary.AreasSeen.Contains("G1_town") && summary.AreasSeen.Contains("G1_2"),
                    $"Expected AreasSeen to include G1_town & G1_2, got [{string.Join(",", summary.AreasSeen)}]");
            }

            var replayBuiltIn = SessionReplayRuntime.LoadFromFile(jsonlPath, initialUtc: fixedUtc);
            using (var engine2 = new ScriptEngine(replayBuiltIn, replayStorage))
            {
                Assert(engine2.RunCode(replayJs, "replay_builtin_guard.js", dryRun: false), "Failed to start built-in guard replay");
                Assert(engine2.WaitForExit(5000), "Built-in guard replay timed out");
                Assert(engine2.GetStatus().LastError == null, $"Built-in guard replay error: {engine2.GetStatus().LastError}");
                var summary2 = replayBuiltIn.GetSummary();
                Assert(summary2.TotalFrames == 6 && summary2.FramesPlayed == 6, "Built-in guard replay frame counts mismatch");
                Assert(summary2.AttemptedActions.Count >= 6,
                    $"Expected ReplaySummary.AttemptedActions >= 6, got {summary2.AttemptedActions.Count}");
            }
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestApiServerConcurrencyResetAndSessions()
    {
        var dir = CreateTempDir();
        var port = GetFreeLoopbackPort();
        try
        {
            var settings = RadarSettings.Load(Path.Combine(dir, "radar_settings.json"));
            var watched = new WatchedEntities(Path.Combine(dir, "watched.json"));
            var pathing = new PathingTargets(Path.Combine(dir, "pathing.json"));
            var rules = new AutoRuleEngine(Path.Combine(dir, "rules.json"));
            var storage = new ScriptStorage(Path.Combine(dir, "scripts"));
            var mock = new MockScriptRuntime();
            using var scriptEngine = new ScriptEngine(mock, storage);

            var enrichedState = new RadarState(
                InGame: true,
                AreaHash: 0x55667788u,
                AreaLevel: 12,
                MapVisible: true,
                Zoom: 1.25f,
                Player: new NumVec2(42, 64),
                Entities: Array.Empty<Poe2Live.EntityDot>(),
                Landmarks: Array.Empty<Poe2Live.Landmark>(),
                HpPct: 88.5f,
                ManaPct: 64.0f,
                AutoFlask: true,
                FlaskNote: "ready",
                AreaCode: "G1_2",
                CharName: "ApiTester",
                CharLevel: 14,
                EsPct: 72.5f,
                ExploredCount: 1234,
                NpcDialog: new Poe2Live.NpcDialogInfo(
                    IsOpen: true,
                    Title: "Una",
                    Options: [new Poe2Live.UiNode(0x9001, "Secrets in the Dark", 100f, 200f, 300f, 40f, true, 1)],
                    CanvasWidth: 2560f,
                    CanvasHeight: 1600f),
                Quests:
                [
                    new Poe2Live.QuestEntry("a1q1", "Secrets in the Dark", "Speak with Una", 1, false),
                    new Poe2Live.QuestEntry("a1q0", "Reaching Clearfell", "Enter Clearfell", 0, true),
                ]);

            using var api = new ApiServer(() => enrichedState, watched, settings, pathing, rules, scriptEngine, port);
            api.Start();

            using var http = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}") };

            Assert(scriptEngine.RunCode("input.tap('Q'); log('API_SESSION_HIST_OK');", "api_session_hist.js", dryRun: true),
                "Failed to run history script");
            Assert(scriptEngine.WaitForExit(4000), "History script timed out");

            var sessionsJson = http.GetStringAsync("/api/scripts/sessions").GetAwaiter().GetResult();
            using (var sDoc = JsonDocument.Parse(sessionsJson))
            {
                var sessionsEl = sDoc.RootElement.GetProperty("sessions");
                Assert(sessionsEl.GetArrayLength() >= 1, "GET /api/scripts/sessions returned empty sessions array");
                Assert(sessionsEl.EnumerateArray().Any(e => e.GetProperty("scriptName").GetString() == "api_session_hist.js"),
                    "GET /api/scripts/sessions missing api_session_hist.js");
                var dryEl = sDoc.RootElement.GetProperty("dryRunActions");
                Assert(dryEl.GetArrayLength() >= 1, "GET /api/scripts/sessions missing dryRunActions");
            }

            var stateResp = http.GetAsync("/state").GetAwaiter().GetResult();
            var stateJson = stateResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            Assert(stateResp.IsSuccessStatusCode, $"GET /state failed ({(int)stateResp.StatusCode}): {stateJson}");
            using (var stDoc = JsonDocument.Parse(stateJson))
            {
                var root = stDoc.RootElement;
                Assert(Math.Abs(root.GetProperty("esPct").GetDouble() - 72.5) < 0.01, "GET /state esPct mismatch");
                Assert(root.GetProperty("exploredCount").GetInt32() == 1234, "GET /state exploredCount mismatch");
                var dlg = root.GetProperty("npcDialog");
                Assert(dlg.GetProperty("isOpen").GetBoolean() && dlg.GetProperty("title").GetString() == "Una",
                    "GET /state npcDialog mismatch");
                var quests = root.GetProperty("quests");
                Assert(quests.GetArrayLength() == 2, $"GET /state expected 2 quests, got {quests.GetArrayLength()}");
            }

            var mutateBody = JsonSerializer.Serialize(new { fpsCap = 144, language = "en" });
            var mutateRes = http.PostAsync("/api/settings", new StringContent(mutateBody, Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Assert(mutateRes.IsSuccessStatusCode, "POST /api/settings mutation failed");
            Assert(settings.FpsCap == 144 && settings.Language == "en", "Settings mutation did not apply");

            var resetRes = http.PostAsync("/api/settings/reset", new StringContent("", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Assert(resetRes.IsSuccessStatusCode, "POST /api/settings/reset failed");
            var resetJson = resetRes.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            using (var rDoc = JsonDocument.Parse(resetJson))
            {
                Assert(rDoc.RootElement.GetProperty("fpsCap").GetInt32() == 60, "Reset fpsCap should be default 60");
                Assert(rDoc.RootElement.GetProperty("language").GetString() == "zh", "Reset language should be default 'zh'");
            }
            Assert(settings.FpsCap == 60 && settings.Language == "zh", "In-memory RadarSettings did not reset to defaults");

            var evalBody = JsonSerializer.Serialize(new { expression = "sleep(350); 42" });
            var evalTask = http.PostAsync("/api/scripts/eval", new StringContent(evalBody, Encoding.UTF8, "application/json"));
            Thread.Sleep(40);

            var stateSw = Stopwatch.StartNew();
            var concurrentState = http.GetStringAsync("/state").GetAwaiter().GetResult();
            stateSw.Stop();

            Assert(concurrentState.Contains("1234"),
                "Concurrent GET /state returned unexpected payload");
            Assert(stateSw.ElapsedMilliseconds < 220,
                $"GET /state appears blocked by concurrent eval ({stateSw.ElapsedMilliseconds}ms)");

            var evalResp = evalTask.GetAwaiter().GetResult();
            Assert(evalResp.IsSuccessStatusCode, "POST /api/scripts/eval failed");
            var evalJson = evalResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            using (var eDoc = JsonDocument.Parse(evalJson))
            {
                Assert(eDoc.RootElement.GetProperty("ok").GetBoolean(), $"Eval failed: {evalJson}");
                Assert(eDoc.RootElement.GetProperty("value").GetString() == "42", $"Expected eval value 42, got: {evalJson}");
            }
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestWorldModelLifecycleVelocityAndBlacklist()
    {
        var clock = new VirtualClock(new DateTime(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc));
        var world = new WorldModel(clock);
        var area1 = new AreaIdentity("G1_1", 0x1001u);

        static Poe2Live.EntityDot MakeEnt(
            uint id,
            float x,
            float y,
            Poe2Live.EntityCategory cat,
            string meta,
            int hpCur = 0,
            int hpMax = 0,
            bool isBoss = false,
            bool isTargetable = true,
            Poe2Live.Rarity rarity = Poe2Live.Rarity.NonMonster,
            bool hasQuestMarker = false)
            => new(
                Id: id,
                Address: (nint)(0x10000 + id * 0x100),
                Grid: new NumVec2(x, y),
                World: new Vector3 { X = x * Poe2.WorldToGridRatio, Y = y * Poe2.WorldToGridRatio },
                Category: cat,
                Metadata: meta,
                HpCur: hpCur,
                HpMax: hpMax,
                Poi: isBoss || hasQuestMarker,
                Reaction: cat == Poe2Live.EntityCategory.Npc ? (byte)1 : (byte)0,
                Rarity: rarity,
                Opened: false,
                IsBoss: isBoss,
                IsTargetable: isTargetable,
                HasQuestMarker: hasQuestMarker);

        var npc = MakeEnt(10, 24, 50, Poe2Live.EntityCategory.Npc, "Metadata/NPC/Act1/Una", hasQuestMarker: true);
        var portal = MakeEnt(11, 80, 50, Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition/Clearfell");
        var zombie1 = MakeEnt(20, 30, 50, Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Undead/Zombie", 100, 100, rarity: Poe2Live.Rarity.Normal);
        var dormantBoss = MakeEnt(30, 50, 50, Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Bosses/Beira", 300, 300, isBoss: true, isTargetable: false, rarity: Poe2Live.Rarity.Unique);
        var questActive = new Poe2Live.QuestEntry("a1q1", "Secrets in the Dark", "Defeat Beira", 1, false);

        var ev1 = world.Update(new WorldFrameInput(
            InGame: true,
            Area: area1,
            AreaLevel: 2,
            PlayerGrid: new NumVec2(20, 50),
            Vitals: new Poe2Live.Vitals(400, 400, 200, 200, 0, 0),
            Entities: [npc, portal, zombie1, dormantBoss],
            Landmarks: Array.Empty<Poe2Live.Landmark>(),
            Terrain: null,
            NpcDialog: Poe2Live.NpcDialogInfo.Closed,
            Quests: [questActive]));

        Assert(ev1.Any(e => e.Kind == WorldEventKind.ZoneChanged && e.Subject == "G1_1"), "Expected ZoneChanged for G1_1");
        Assert(ev1.Any(e => e.Kind == WorldEventKind.EntitySpawned && e.EntityId == 10), "Expected EntitySpawned for NPC");
        Assert(ev1.Any(e => e.Kind == WorldEventKind.EntitySpawned && e.EntityId == 11), "Expected EntitySpawned for Transition");
        Assert(ev1.Any(e => e.Kind == WorldEventKind.EntitySpawned && e.EntityId == 30), "Expected EntitySpawned for Boss");
        Assert(world.FindBosses(250, includeDormant: true).Count == 1, "Expected 1 boss including dormant");
        Assert(world.FindBosses(250, includeDormant: false).Count == 0, "Expected 0 targetable bosses while dormant");
        Assert(world.FindHostileMonsters(80).Count == 1, "Expected 1 hostile monster (skipping dormant boss)");
        Assert(world.FindQuestNpcs().Count == 1, "Expected 1 quest NPC");

        // Frame 2 (+500ms): zombie moves +5 in X (velocity 10/s), boss wakes up, dialog opens
        clock.AdvanceMs(500);
        var zombie2 = zombie1 with { Grid = new NumVec2(35, 50) };
        var awakeBoss = dormantBoss with { IsTargetable = true };
        var openDialog = new Poe2Live.NpcDialogInfo(
            IsOpen: true,
            Title: "Una",
            Options: [new Poe2Live.UiNode(0x5001, "Secrets in the Dark", 100, 200, 300, 40, true, 1)],
            CanvasWidth: 1920,
            CanvasHeight: 1080);

        var ev2 = world.Update(new WorldFrameInput(
            InGame: true,
            Area: area1,
            AreaLevel: 2,
            PlayerGrid: new NumVec2(20, 50),
            Vitals: new Poe2Live.Vitals(400, 400, 200, 200, 0, 0),
            Entities: [npc, portal, zombie2, awakeBoss],
            Landmarks: Array.Empty<Poe2Live.Landmark>(),
            Terrain: null,
            NpcDialog: openDialog,
            Quests: [questActive]));

        Assert(ev2.Any(e => e.Kind == WorldEventKind.BossWokeUp && e.EntityId == 30), "Expected BossWokeUp event for id 30");
        Assert(ev2.Any(e => e.Kind == WorldEventKind.DialogOpened && e.Subject == "Una"), "Expected DialogOpened for Una");
        var zTrack = world.GetTrack(20);
        Assert(zTrack != null && MathF.Abs(zTrack.Velocity.X - 10f) < 0.1f && MathF.Abs(zTrack.Velocity.Y) < 0.1f,
            $"Expected zombie velocity (10,0), got {zTrack?.Velocity}");

        var centroid = world.ComputeMonsterCentroid(100f);
        Assert(centroid is { } c && MathF.Abs(c.X - 42.5f) < 0.1f, $"Expected centroid X~42.5, got {centroid}");
        var kite = world.ComputeKiteDirection(60f);
        Assert(kite is { } k && k.X < -0.9f, $"Expected kite direction away from east monsters (X < -0.9), got {kite}");

        // Frame 3 (+500ms): zombie dies, dialog closes, quest completes
        clock.AdvanceMs(500);
        var deadZombie = zombie2 with { HpCur = 0 };
        var questDone = questActive with { Completed = true };
        var ev3 = world.Update(new WorldFrameInput(
            InGame: true,
            Area: area1,
            AreaLevel: 2,
            PlayerGrid: new NumVec2(20, 50),
            Vitals: new Poe2Live.Vitals(400, 400, 200, 200, 0, 0),
            Entities: [npc, portal, deadZombie, awakeBoss],
            Landmarks: Array.Empty<Poe2Live.Landmark>(),
            Terrain: null,
            NpcDialog: Poe2Live.NpcDialogInfo.Closed,
            Quests: [questDone]));

        Assert(ev3.Any(e => e.Kind == WorldEventKind.EntityDied && e.EntityId == 20), "Expected EntityDied for zombie");
        Assert(ev3.Any(e => e.Kind == WorldEventKind.DialogClosed && e.Subject == "Una"), "Expected DialogClosed for Una");
        Assert(ev3.Any(e => e.Kind == WorldEventKind.QuestCompleted && e.Subject == "Secrets in the Dark"), "Expected QuestCompleted");

        // TTL Blacklist expiry
        world.Blacklist(30, TimeSpan.FromSeconds(5), "nav_stuck");
        Assert(world.IsBlacklisted(30), "Boss 30 should be blacklisted");
        Assert(world.FindHostileMonsters(100, excludeBlacklisted: true).Count == 0, "Blacklisted boss should be excluded");
        Assert(world.FindHostileMonsters(100, excludeBlacklisted: false).Count == 1, "Blacklisted boss should appear when excludeBlacklisted=false");

        clock.Advance(TimeSpan.FromSeconds(3));
        Assert(world.IsBlacklisted(30), "Boss 30 should still be blacklisted at 3s");
        clock.Advance(TimeSpan.FromSeconds(3));
        Assert(!world.IsBlacklisted(30), "Boss 30 blacklist should expire after 6s (> 5s TTL)");
        Assert(world.FindHostileMonsters(100, excludeBlacklisted: true).Count == 1, "Expired boss should reappear in hostile query");

        // Zone change clears tracks & blacklist
        world.Blacklist(30, TimeSpan.FromSeconds(30), "temp");
        var ev4 = world.Update(new WorldFrameInput(
            InGame: true,
            Area: new AreaIdentity("G1_2", 0x1002u),
            AreaLevel: 3,
            PlayerGrid: new NumVec2(10, 10),
            Vitals: new Poe2Live.Vitals(400, 400, 200, 200, 0, 0),
            Entities: Array.Empty<Poe2Live.EntityDot>(),
            Landmarks: Array.Empty<Poe2Live.Landmark>(),
            Terrain: null,
            NpcDialog: Poe2Live.NpcDialogInfo.Closed,
            Quests: [questDone]));

        Assert(ev4.Any(e => e.Kind == WorldEventKind.ZoneChanged && e.Subject == "G1_2"), "Expected ZoneChanged to G1_2");
        Assert(!world.IsBlacklisted(30), "Zone change must clear blacklist");
        Assert(world.GetTrack(30) == null, "Zone change must clear entity tracks");
    }

    private static void TestNavigationAStarDangerLosAndFrontier()
    {
        // 1) Flat-array A* danger-cost avoidance
        const int w = 60, h = 40;
        var walk = new byte[w * h];
        Array.Fill(walk, (byte)1);
        var danger = new byte[w * h];
        for (int y = 15; y <= 25; y++)
            for (int x = 20; x <= 40; x++)
                danger[y * w + x] = 250;

        var directPath = AStarPathfinder.FindPath(walk, w, h, 5, 20, 55, 20);
        Assert(directPath is { } dp && dp.Points.Any(p => p.X >= 22 && p.X <= 38 && p.Y >= 17 && p.Y <= 23),
            "Direct A* without danger cost should cut through center");

        var safePath = AStarPathfinder.FindPath(walk, w, h, 5, 20, 55, 20, danger, dangerWeight: 2.0f);
        Assert(safePath.HasValue && safePath.Value.Points.Count > 10, "Danger-weighted A* failed to find safe path");
        var sp = safePath!.Value;
        var enteredCoreHazard = sp.Points.Any(p => p.X >= 21 && p.X <= 39 && p.Y >= 16 && p.Y <= 24);
        Assert(!enteredCoreHazard, "Danger-weighted A* entered high-danger zone instead of routing around it");

        // 2) Strict LOS corner guard (no diagonal squeezing through pinched corners)
        var pinch = new byte[20 * 20];
        Array.Fill(pinch, (byte)1);
        pinch[9 * 20 + 10] = 0;
        pinch[10 * 20 + 9] = 0;
        Assert(!AStarPathfinder.HasLineOfSight(pinch, 20, 20, 9, 9, 10, 10),
            "HasLineOfSight must reject diagonal squeeze between touching wall corners");
        Assert(AStarPathfinder.HasLineOfSight(pinch, 20, 20, 2, 2, 7, 7),
            "HasLineOfSight should pass across open diagonal");

        // SimplifyLos on L-shaped wall corridor preserves corner and keeps every segment wall-free
        var wallGrid = new byte[w * h];
        Array.Fill(wallGrid, (byte)1);
        for (int y = 12; y < h; y++)
            for (int x = 25; x <= 32; x++)
                wallGrid[y * w + x] = 0;
        var raw = AStarPathfinder.FindPath(wallGrid, w, h, 10, 30, 48, 30);
        Assert(raw.HasValue && raw.Value.Points.Count > 20, "Wall corridor A* failed");
        var rawRes = raw!.Value;
        var simp = AStarPathfinder.SimplifyLos(wallGrid, w, h, rawRes.Points, maxSegmentGrid: 28);
        Assert(simp.Count >= 3 && simp.Count < rawRes.Points.Count,
            $"Expected SimplifyLos to compress path while preserving corners (raw={rawRes.Points.Count}, simp={simp.Count})");
        for (int i = 0; i < simp.Count - 1; i++)
        {
            Assert(AStarPathfinder.HasLineOfSight(wallGrid, w, h, simp[i].X, simp[i].Y, simp[i + 1].X, simp[i + 1].Y),
                $"SimplifyLos segment {simp[i]} -> {simp[i + 1]} lost line of sight");
        }

        // 3) FrontierExplorer across doorway
        const int fw = 80, fh = 80;
        var fWalk = new byte[fw * fh];
        Array.Fill(fWalk, (byte)1);
        for (int y = 0; y < fh; y++)
            if (y < 35 || y > 45) fWalk[y * fw + 40] = 0;

        bool IsExplored(int x, int y) => x < 38;
        var frontier = FrontierExplorer.FindBestFrontier(fWalk, fw, fh, 20, 40, IsExplored);
        Assert(frontier.HasValue, "FrontierExplorer should find unexplored frontier beyond doorway");
        var ft = frontier!.Value;
        Assert(fWalk[ft.Y * fw + ft.X] != 0, "Frontier target must be walkable");
        Assert(!IsExplored(ft.X, ft.Y) && ft.X >= 38, $"Expected unexplored frontier with X >= 38, got ({ft.X},{ft.Y})");
        Assert(ft.ClusterSize > 0, $"Expected positive ClusterSize, got {ft.ClusterSize}");
        Assert(FrontierExplorer.FindBestFrontier(fWalk, fw, fh, 20, 40, (_, _) => true) == null,
            "Fully explored map should yield null frontier");

        // 4) NavigatorService 4-tier stuck escalation -> blacklist
        var clock = new VirtualClock(new DateTime(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc));
        var world = new WorldModel(clock);
        var rec = new RecordingScriptInput();
        using var arbiter = new InputArbiter(rec, clock);
        var nav = new NavigatorService(clock, stuckThresholdMs: 500.0);
        var terrain = new Poe2Live.TerrainData(walk, w, h);
        var snap = new ScriptGameSnapshot(
            InGame: true, IsFocused: true, AreaCode: "G1_nav", AreaLevel: 1, AreaHash: 0x9001u,
            MapVisible: false, PlayerGrid: new NumVec2(10, 20), PlayerWorld: default,
            PlayerName: "NavTest", PlayerLevel: 1, Vitals: null,
            Entities: Array.Empty<Poe2Live.EntityDot>(), Landmarks: Array.Empty<Poe2Live.Landmark>(),
            Terrain: terrain, ExploredCount: 1, IsCellExplored: (_, _) => false,
            CameraMatrix: null, WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080);

        var r0 = nav.StepToward(snap, world, arbiter, 50, 20, targetEntityId: 99);
        Assert(r0.Status == NavStepStatus.Moving, $"Expected initial Moving, got {r0.Status}");

        clock.AdvanceMs(600);
        var r1 = nav.StepToward(snap, world, arbiter, 50, 20, targetEntityId: 99);
        Assert(r1.Status == NavStepStatus.StuckRecovering && r1.Note == "stuck_tier1_sidestep",
            $"Expected tier1 sidestep, got {r1.Status}/{r1.Note}");

        clock.AdvanceMs(600);
        var r2 = nav.StepToward(snap, world, arbiter, 50, 20, targetEntityId: 99);
        Assert(r2.Status == NavStepStatus.StuckRecovering && r2.Note == "stuck_tier2_replan",
            $"Expected tier2 replan, got {r2.Status}/{r2.Note}");

        clock.AdvanceMs(600);
        var r3 = nav.StepToward(snap, world, arbiter, 50, 20, targetEntityId: 99);
        Assert(r3.Status == NavStepStatus.StuckRecovering && r3.Note == "stuck_tier3_dodge_roll",
            $"Expected tier3 dodge roll, got {r3.Status}/{r3.Note}");

        clock.AdvanceMs(600);
        var r4 = nav.StepToward(snap, world, arbiter, 50, 20, targetEntityId: 99);
        Assert(r4.Status == NavStepStatus.Unreachable && r4.Note == "stuck_tier4_blacklisted",
            $"Expected tier4 blacklist, got {r4.Status}/{r4.Note}");
        Assert(world.IsBlacklisted(99), "Entity 99 must be blacklisted after tier4 stuck escalation");
    }

    private static void TestInputArbiterPriorityAndRateLimit()
    {
        var clock = new VirtualClock(new DateTime(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc));
        var rec = new RecordingScriptInput();
        using var arbiter = new InputArbiter(rec, clock, maxActionsPerSecond: 3);

        // 1) Non-survival rate limit (3/sec) + survival bypass
        Assert(arbiter.TapWithPriority(0x51, 20, InputPriority.Combat), "1st combat action should pass");
        Assert(arbiter.TapWithPriority(0x51, 20, InputPriority.Combat), "2nd combat action should pass");
        Assert(arbiter.TapWithPriority(0x51, 20, InputPriority.Combat), "3rd combat action should pass");
        Assert(!arbiter.TapWithPriority(0x51, 20, InputPriority.Combat), "4th combat action in 1s must be rate-limited");
        Assert(arbiter.GetStats().RejectedByRateLimit == 1, "RejectedByRateLimit should be 1");

        Assert(arbiter.TapWithPriority(0x31, 20, InputPriority.Survival), "Survival must bypass rate limit");
        Assert(arbiter.GetStats().SurvivalDispatched == 1, "SurvivalDispatched should be 1");

        clock.AdvanceMs(1100);
        Assert(arbiter.TapWithPriority(0x51, 20, InputPriority.Navigation), "Navigation should pass after rate window rolls");

        // 2) Survival preemption & ReleaseAll isolation
        using var survivalEntered = new ManualResetEventSlim(false);
        using var releaseSurvival = new ManualResetEventSlim(false);
        var survivalTask = Task.Run(() =>
            arbiter.Execute(InputPriority.Survival, inp =>
            {
                survivalEntered.Set();
                releaseSurvival.Wait(3000);
                inp.Tap(0x31, 20, CancellationToken.None);
            }));

        Assert(survivalEntered.Wait(2000), "Survival task did not enter gate");
        Assert(arbiter.IsSurvivalActive, "IsSurvivalActive must be true while survival executes");
        Assert(!arbiter.TapWithPriority(0x57, 20, InputPriority.Combat), "Combat must be preempted while survival is active");
        Assert(arbiter.GetStats().RejectedByPriority >= 1, "RejectedByPriority should increment");

        arbiter.ReleaseAll();
        Assert(rec.ReleaseAllCalls == 0, "Non-survival ReleaseAll must not interrupt active survival action");

        releaseSurvival.Set();
        Assert(survivalTask.Wait(2000), "Survival task did not complete");
        Assert(!arbiter.IsSurvivalActive, "IsSurvivalActive must clear after survival completes");

        arbiter.ReleaseAll();
        Assert(rec.ReleaseAllCalls == 1, "ReleaseAll should reach backend when no survival is active");

        // 3) Strict concurrency serialization across threads (same-priority + mixed survival/combat)
        var serialProbe = new ConcurrencyProbingInput();
        using var serialArbiter = new InputArbiter(serialProbe, clock, maxActionsPerSecond: 100);
        var scopedCombat = serialArbiter.CreateScopedInput(InputPriority.Combat);
        var combatWorkers = new Task[8];
        for (int i = 0; i < combatWorkers.Length; i++)
            combatWorkers[i] = Task.Run(() => scopedCombat.Tap(0x51, 10, CancellationToken.None));
        Task.WaitAll(combatWorkers);
        Assert(serialProbe.MaxConcurrent == 1, $"InputArbiter allowed {serialProbe.MaxConcurrent} concurrent backend calls");
        Assert(serialProbe.TotalCalls == 8, $"Expected all 8 combat calls serialized, got {serialProbe.TotalCalls}");

        var mixedWorkers = new Task[12];
        for (int i = 0; i < mixedWorkers.Length; i++)
        {
            var isSurv = (i % 4) == 0;
            mixedWorkers[i] = Task.Run(() =>
            {
                if (isSurv) serialArbiter.TapWithPriority(0x31, 10, InputPriority.Survival);
                else scopedCombat.Tap(0x51, 10, CancellationToken.None);
            });
        }
        Task.WaitAll(mixedWorkers);
        var serialStats = serialArbiter.GetStats();
        Assert(serialProbe.MaxConcurrent == 1, $"InputArbiter allowed {serialProbe.MaxConcurrent} concurrent calls under mixed priority");
        Assert(serialStats.SurvivalDispatched == 3, $"Expected 3 survival calls dispatched, got {serialStats.SurvivalDispatched}");
        Assert(serialStats.TotalDispatched + serialStats.RejectedByPriority == 20,
            $"Expected 20 accounted calls (dispatched={serialStats.TotalDispatched}, rejectedByPriority={serialStats.RejectedByPriority})");
    }

    private static void TestStrategyRunnerPreemptionAndCampaign()
    {
        var dir = CreateTempDir();
        try
        {
            var fixedUtc = new DateTime(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc);
            var sim = new OfflineSimulatorRuntime(SimScenarios.ClearfellCampaign(), fixedUtc);
            var storage = new ScriptStorage(Path.Combine(dir, "scripts"));
            var rules = new AutoRuleEngine(Path.Combine(dir, "rules.json"));
            using var arbiter = new InputArbiter(sim.Input, sim.Clock);
            var runtime = new LowHpTriggerRuntime(sim, () => sim.CurrentZoneCode == "G1_2" && arbiter.GetStats().SurvivalDispatched == 0);
            var autoFlask = new AutoFlaskPlugin(rules, clock: sim.Clock, isKeyHeld: _ => false);

            using var runner = new StrategyRunner(
                runtime,
                storage,
                new CampaignProfileMode(CampaignProfile.CreateDefaultClearfell()),
                new DefaultArpgCombatRoutine(),
                plugins: [autoFlask],
                arbiter: arbiter);

            var sw = Stopwatch.StartNew();
            runner.RunTicks(
                maxTicks: 220,
                tickIntervalMs: 100,
                stopWhen: _ => sim.GetMetrics().QuestsCompleted >= 1 && sim.CurrentZoneCode == "G1_2");
            sw.Stop();

            var metrics = sim.GetMetrics();
            var status = runner.GetStatus();
            var traces = runner.Traces.GetRecent(300);

            Assert(metrics.ZonesVisited.Contains("G1_town") && metrics.ZonesVisited.Contains("G1_2"),
                $"Expected G1_town -> G1_2, got [{string.Join(",", metrics.ZonesVisited)}]");
            Assert(metrics.DialogOptionsSelected >= 1, $"Expected Una dialog selected, got {metrics.DialogOptionsSelected}");
            Assert(metrics.Kills >= 1, $"Expected boss/monsters killed, got {metrics.Kills}");
            Assert(metrics.QuestsCompleted >= 1, $"Expected Clearfell quest completed, got {metrics.QuestsCompleted}");
            Assert(status.InputStats.SurvivalDispatched >= 1,
                $"Expected SurvivalDispatched >= 1, got {status.InputStats.SurvivalDispatched}");

            Assert(traces.Any(t => t.Band == DecisionBand.Survival && t.Actor == "AutoFlask" && t.AreaCode == "G1_2"),
                "Expected Survival trace from AutoFlask preempting Combat in G1_2");
            Assert(traces.Any(t => t.Band == DecisionBand.Combat), "Expected Combat trace entries");
            Assert(traces.Any(t => t.Band == DecisionBand.Objective), "Expected Objective trace entries");
            Assert(traces.Any(t => t.Band == DecisionBand.Navigation), "Expected Navigation trace entries");
            Assert(sw.ElapsedMilliseconds < 2500, $"StrategyRunner VirtualClock run took too long: {sw.ElapsedMilliseconds}ms");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestStrategyRunnerRecorderReplayE2E()
    {
        var dir = CreateTempDir();
        try
        {
            var fixedUtc = new DateTime(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc);
            var jsonlPath = Path.Combine(dir, "strategy_recording.jsonl");
            var sim = new OfflineSimulatorRuntime(SimScenarios.ClearfellCampaign(), fixedUtc);
            var storage = new ScriptStorage(Path.Combine(dir, "scripts"));

            int recordedFrames;
            IReadOnlyList<string> expectedZones;
            using (var recorder = new SessionRecorderPlugin(clock: sim.Clock))
            using (var runner = new StrategyRunner(
                sim,
                storage,
                new CampaignProfileMode(CampaignProfile.CreateDefaultClearfell()),
                new DefaultArpgCombatRoutine(),
                plugins: [recorder]))
            {
                recorder.StartRecording(jsonlPath, "strategy_e2e");
                Assert(recorder.IsRecording, "SessionRecorderPlugin should report IsRecording=true");

                runner.RunTicks(
                    maxTicks: 220,
                    tickIntervalMs: 100,
                    stopWhen: _ => sim.GetMetrics().QuestsCompleted >= 1);

                recordedFrames = recorder.RecordedFrames;
                expectedZones = sim.GetMetrics().ZonesVisited;
                recorder.StopRecording();
                Assert(!recorder.IsRecording, "SessionRecorderPlugin should stop cleanly");
            }

            Assert(recordedFrames >= 10, $"Expected >= 10 recorded strategy frames, got {recordedFrames}");
            Assert(File.Exists(jsonlPath), "Recorded JSONL file missing");

            var replay = SessionReplayRuntime.LoadFromFile(jsonlPath, initialUtc: fixedUtc);
            Assert(replay.FrameCount == recordedFrames,
                $"Replay FrameCount ({replay.FrameCount}) mismatch with RecordedFrames ({recordedFrames})");

            while (replay.AdvanceFrame()) { }
            var summary = replay.GetSummary();
            Assert(summary.TotalFrames == recordedFrames && summary.FramesPlayed == recordedFrames,
                $"Replay summary frame count mismatch: total={summary.TotalFrames} played={summary.FramesPlayed} expected={recordedFrames}");
            foreach (var z in expectedZones)
            {
                Assert(summary.AreasSeen.Contains(z),
                    $"Replay AreasSeen [{string.Join(",", summary.AreasSeen)}] missing zone {z}");
            }
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestApiServerStrategyAndSimEndpointsE2E()
    {
        var dir = CreateTempDir();
        var port = GetFreeLoopbackPort();
        try
        {
            var settings = RadarSettings.Load(Path.Combine(dir, "radar_settings.json"));
            var watched = new WatchedEntities(Path.Combine(dir, "watched.json"));
            var pathing = new PathingTargets(Path.Combine(dir, "pathing.json"));
            var rules = new AutoRuleEngine(Path.Combine(dir, "rules.json"));
            var storage = new ScriptStorage(Path.Combine(dir, "scripts"));
            var sim = new OfflineSimulatorRuntime(SimScenarios.ClearfellCampaign());
            using var scriptEngine = new ScriptEngine(sim, storage);
            using var strategy = new StrategyRunner(
                sim,
                storage,
                new CampaignProfileMode(CampaignProfile.CreateDefaultClearfell()),
                new DefaultArpgCombatRoutine(),
                plugins: [new AutoFlaskPlugin(rules, clock: sim.Clock, isKeyHeld: _ => false)]);

            strategy.RunTicks(5, tickIntervalMs: 100);

            using var api = new ApiServer(() => RadarState.Empty, watched, settings, pathing, rules, scriptEngine, port, strategy);
            api.Start();

            using var http = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}") };

            // 1) GET /api/strategy/status
            var statusJson = http.GetStringAsync("/api/strategy/status").GetAwaiter().GetResult();
            using (var stDoc = JsonDocument.Parse(statusJson))
            {
                var root = stDoc.RootElement;
                Assert(root.GetProperty("modeName").GetString() == "Act1-Clearfell", $"Unexpected modeName: {statusJson}");
                Assert(root.GetProperty("combatName").GetString() == "DefaultArpgCombat", $"Unexpected combatName: {statusJson}");
                Assert(root.GetProperty("ticks").GetInt64() >= 5, $"Expected ticks >= 5: {statusJson}");
                Assert(root.GetProperty("traceCount").GetInt32() >= 5, $"Expected traceCount >= 5: {statusJson}");
            }

            // 2) GET /api/strategy/traces?limit=3
            var tracesJson = http.GetStringAsync("/api/strategy/traces?limit=3").GetAwaiter().GetResult();
            using (var trDoc = JsonDocument.Parse(tracesJson))
            {
                var arr = trDoc.RootElement.GetProperty("traces");
                Assert(arr.GetArrayLength() == 3, $"Expected 3 traces, got {arr.GetArrayLength()}");
            }

            // 3) POST /api/strategy/start & /api/strategy/stop
            var startRes = http.PostAsync("/api/strategy/start",
                new StringContent(JsonSerializer.Serialize(new { tickIntervalMs = 50 }), Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Assert(startRes.IsSuccessStatusCode, "POST /api/strategy/start failed");
            Thread.Sleep(60);
            var stopRes = http.PostAsync("/api/strategy/stop",
                new StringContent("{}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Assert(stopRes.IsSuccessStatusCode, "POST /api/strategy/stop failed");
            var stopJson = stopRes.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            using (var spDoc = JsonDocument.Parse(stopJson))
            {
                Assert(spDoc.RootElement.GetProperty("ok").GetBoolean(), $"stop ok=false: {stopJson}");
                Assert(!spDoc.RootElement.GetProperty("status").GetProperty("running").GetBoolean(), $"expected running=false after stop: {stopJson}");
            }

            // 4) POST /api/sim/run (strategy mode)
            var simStratBody = JsonSerializer.Serialize(new { scenario = "ClearfellCampaign", maxTicks = 220 });
            var simStratRes = http.PostAsync("/api/sim/run",
                new StringContent(simStratBody, Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Assert(simStratRes.IsSuccessStatusCode, "POST /api/sim/run (strategy) failed");
            var simStratJson = simStratRes.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            using (var ssDoc = JsonDocument.Parse(simStratJson))
            {
                var root = ssDoc.RootElement;
                Assert(root.GetProperty("ok").GetBoolean(), $"sim strategy ok=false: {simStratJson}");
                Assert(root.GetProperty("mode").GetString() == "strategy", $"expected mode=strategy: {simStratJson}");
                Assert(root.GetProperty("scenario").GetString() == "ClearfellCampaign", $"unexpected scenario: {simStratJson}");
                var m = root.GetProperty("metrics");
                Assert(m.GetProperty("kills").GetInt32() >= 1, $"expected kills >= 1: {simStratJson}");
                Assert(m.GetProperty("questsCompleted").GetInt32() >= 1, $"expected questsCompleted >= 1: {simStratJson}");
                Assert(root.GetProperty("traces").GetArrayLength() > 0, "expected non-empty traces from sim strategy run");
            }

            // 5) POST /api/sim/run (script mode)
            var simScriptBody = JsonSerializer.Serialize(new
            {
                scenario = "MultiPhaseBoss",
                code = "const b = world.findBosses(250); if (b.length !== 1) throw new Error('boss missing'); log('SIM_API_SCRIPT_OK');"
            });
            var simScriptRes = http.PostAsync("/api/sim/run",
                new StringContent(simScriptBody, Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Assert(simScriptRes.IsSuccessStatusCode, "POST /api/sim/run (script) failed");
            var simScriptJson = simScriptRes.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            using (var scDoc = JsonDocument.Parse(simScriptJson))
            {
                var root = scDoc.RootElement;
                Assert(root.GetProperty("ok").GetBoolean(), $"sim script ok=false: {simScriptJson}");
                Assert(root.GetProperty("mode").GetString() == "script", $"expected mode=script: {simScriptJson}");
                Assert(root.GetProperty("scenario").GetString() == "MultiPhaseBoss", $"unexpected scenario: {simScriptJson}");
                var logs = root.GetProperty("status").GetProperty("logs").EnumerateArray();
                Assert(logs.Any(l => (l.GetProperty("message").GetString() ?? "").Contains("SIM_API_SCRIPT_OK")),
                    $"expected SIM_API_SCRIPT_OK in logs: {simScriptJson}");
            }
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestBilingualAliasesLocalizationAndDashboard()
    {
        // 1) Pipe-separated bilingual alias matching (EN / ZH-TW / ZH-CN + wildcards)
        Assert(ScriptHostContext.MatchesPattern("Secrets in the Dark", "Secrets in the Dark|黑暗中的秘密"),
            "MatchesPattern failed EN side of Secrets in the Dark alias");
        Assert(ScriptHostContext.MatchesPattern("黑暗中的秘密", "Secrets in the Dark|黑暗中的秘密"),
            "MatchesPattern failed ZH-TW side of Secrets in the Dark alias");
        Assert(!ScriptHostContext.MatchesPattern("Ogham Manor", "Secrets in the Dark|黑暗中的秘密"),
            "MatchesPattern falsely matched unrelated text");

        Assert(ScriptHostContext.MatchesPattern("Goodbye", "Goodbye|再會|再见"),
            "MatchesPattern failed EN Goodbye");
        Assert(ScriptHostContext.MatchesPattern("goodbye", "Goodbye|再會|再见"),
            "MatchesPattern failed case-insensitive EN goodbye");
        Assert(ScriptHostContext.MatchesPattern("再會", "Goodbye|再會|再见"),
            "MatchesPattern failed ZH-TW 再會");
        Assert(ScriptHostContext.MatchesPattern("再见", "Goodbye|再會|再见"),
            "MatchesPattern failed ZH-CN 再见");
        Assert(!ScriptHostContext.MatchesPattern("購買或販售物品", "Goodbye|再會|再见"),
            "MatchesPattern falsely matched Trade option");
        Assert(ScriptHostContext.MatchesPattern("再會", "|Goodbye||再會|"),
            "MatchesPattern failed with empty pipe segments");

        Assert(ScriptHostContext.MatchesPattern("Clearfell Encampment", "*Clearfell*|*皆伐*"),
            "MatchesPattern failed EN wildcard alias");
        Assert(ScriptHostContext.MatchesPattern("皆伐營地", "*Clearfell*|*皆伐*"),
            "MatchesPattern failed ZH wildcard alias");
        Assert(!ScriptHostContext.MatchesPattern("Ogham Manor", "*Clearfell*|*皆伐*"),
            "MatchesPattern wildcard falsely matched unrelated area");

        var dir = CreateTempDir();
        try
        {
            const uint areaHash = 0x778899AAu;
            var zhDialog = new Poe2Live.NpcDialogInfo(
                IsOpen: true,
                Title: "烏娜",
                Options:
                [
                    new Poe2Live.UiNode(0x6001, "購買或販售物品", 120f, 100f, 260f, 36f, true, 2),
                    new Poe2Live.UiNode(0x6002, "黑暗中的秘密", 120f, 148f, 260f, 36f, true, 2),
                    new Poe2Live.UiNode(0x6003, "再會", 120f, 196f, 260f, 36f, true, 2),
                ],
                CanvasWidth: 1920f,
                CanvasHeight: 1080f);

            var zhQuests = new Poe2Live.QuestEntry[]
            {
                new("a1q1", "黑暗中的秘密", "與烏娜交談", 1, false),
            };

            var zhSnap = new ScriptGameSnapshot(
                InGame: true,
                IsFocused: true,
                AreaCode: "G1_town",
                AreaLevel: 1,
                AreaHash: areaHash,
                MapVisible: false,
                PlayerGrid: new NumVec2(30, 30),
                PlayerWorld: default,
                PlayerName: "雙語測試員",
                PlayerLevel: 3,
                Vitals: new Poe2Live.Vitals(300, 300, 120, 120, 0, 0),
                Entities: Array.Empty<Poe2Live.EntityDot>(),
                Landmarks: Array.Empty<Poe2Live.Landmark>(),
                Terrain: null,
                ExploredCount: 10,
                IsCellExplored: static (_, _) => false,
                CameraMatrix: null,
                WindowX: 0,
                WindowY: 0,
                WindowWidth: 1920,
                WindowHeight: 1080,
                NpcDialog: zhDialog,
                Quests: zhQuests);

            // 2) JS script against Traditional Chinese snapshot using pipe-separated bilingual aliases
            var zhRt = new StaticSnapshotRuntime(zhSnap);
            var storage = new ScriptStorage(Path.Combine(dir, "scripts"));
            using (var engine = new ScriptEngine(zhRt, storage))
            {
                const string js = """
                    if (ui.dialogTitle() !== "烏娜") throw new Error("unexpected dialog title: " + ui.dialogTitle());
                    if (!quest.has("Secrets in the Dark|黑暗中的秘密")) throw new Error("bilingual quest.has failed");
                    const sel = ui.selectDialog("Goodbye|再會|再见", 0);
                    if (!sel.ok || sel.option.text !== "再會") throw new Error("bilingual selectDialog failed: " + JSON.stringify(sel));
                    log("BILINGUAL_JS_OK:" + sel.option.text);
                    """;

                Assert(engine.RunCode(js, "bilingual_zh_tw.js", dryRun: false), "Failed to launch bilingual JS test");
                Assert(engine.WaitForExit(5000), "Bilingual JS test timed out");
                var st = engine.GetStatus();
                Assert(st.LastError == null, $"Bilingual JS test error: {st.LastError}");
                Assert(st.Logs.Any(l => l.Message.Contains("BILINGUAL_JS_OK:再會")),
                    "Bilingual JS script did not log BILINGUAL_JS_OK:再會");
                Assert(zhRt.MockInput.Actions.Any(a => a == "Click:Left@250,214"),
                    $"Expected click on 再會 option at 250,214, got [{string.Join(", ", zhRt.MockInput.Actions)}]");
            }

            // 3) CampaignProfileMode(CreateDefaultClearfell) against Traditional Chinese dialog option
            var clock = new VirtualClock(new DateTime(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc));
            var world = new WorldModel(clock);
            var recInput = new RecordingScriptInput();
            using var arbiter = new InputArbiter(recInput, clock);
            var nav = new NavigatorService(clock);
            var modeStorage = new ScriptStorage(Path.Combine(dir, "profile_scripts"));
            var mode = new CampaignProfileMode(CampaignProfile.CreateDefaultClearfell());

            var res = mode.EvaluateTick(zhSnap, world, arbiter, nav, modeStorage, CancellationToken.None);
            Assert(res.Handled && res.Band == "Objective",
                $"Expected CampaignProfileMode to handle ZH dialog in Objective band, got Handled={res.Handled} Band={res.Band} Summary={res.Summary}");
            Assert(res.Summary.Contains("clicked:黑暗中的秘密"),
                $"Expected clicked:黑暗中的秘密 in summary, got: {res.Summary}");
            Assert(modeStorage.GetState($"profile:{areaHash}:talk_una") is true,
                "Expected talk_una goal to be marked done after selecting ZH dialog option");
            Assert(recInput.Actions.Any(a => a == "Click:Left@250,166"),
                $"Expected click on 黑暗中的秘密 at 250,166, got [{string.Join(", ", recInput.Actions)}]");
            Assert(recInput.Actions.Contains("Tap:0x1B"),
                $"Expected Escape tap to close dialog, got [{string.Join(", ", recInput.Actions)}]");
        }
        finally { Directory.Delete(dir, true); }

        // 4) L10n.SessionState & L10n.DecisionBandName ZH/EN localization
        string[] sessionStates = ["Idle", "Starting", "Running", "Paused", "Stopping", "Completed", "Cancelled", "Faulted"];
        foreach (var s in sessionStates)
        {
            var zh = L10n.SessionState(s, zh: true);
            var en = L10n.SessionState(s, zh: false);
            Assert(!string.IsNullOrWhiteSpace(zh) && !string.IsNullOrWhiteSpace(en),
                $"L10n.SessionState returned empty for {s}: zh='{zh}' en='{en}'");
            Assert(zh != en, $"L10n.SessionState did not localize {s} into distinct ZH/EN strings ('{zh}')");
        }

        string[] bands = ["Idle", "Survival", "HazardDodge", "Interrupt", "Combat", "Objective", "Navigation"];
        foreach (var b in bands)
        {
            var zh = L10n.DecisionBandName(b, zh: true);
            var en = L10n.DecisionBandName(b, zh: false);
            Assert(!string.IsNullOrWhiteSpace(zh) && !string.IsNullOrWhiteSpace(en),
                $"L10n.DecisionBandName returned empty for {b}: zh='{zh}' en='{en}'");
            Assert(zh != en, $"L10n.DecisionBandName did not localize {b} into distinct ZH/EN strings ('{zh}')");
        }

        // 5) DashboardHtml I18N.zh and I18N.en coverage for new bilingual controls
        var html = DashboardHtml.Page;
        var zhStart = html.IndexOf("zh:{", StringComparison.Ordinal);
        var enStart = html.IndexOf("en:{", zhStart > 0 ? zhStart : 0, StringComparison.Ordinal);
        var i18nEnd = html.IndexOf("const ZH_MAP=", enStart > 0 ? enStart : 0, StringComparison.Ordinal);
        Assert(zhStart > 0 && enStart > zhStart && i18nEnd > enStart,
            "Failed to locate I18N.zh and I18N.en blocks in DashboardHtml.Page");
        var zhBlock = html[zhStart..enStart];
        var enBlock = html[enStart..i18nEnd];

        string[] requiredKeys = ["snip_plan:", "btn_eval:", "strat_title:", "sim_run_btn:", "bp_count:", "strat_start:", "strat_stop:"];
        foreach (var key in requiredKeys)
        {
            Assert(zhBlock.Contains(key, StringComparison.Ordinal), $"DashboardHtml I18N.zh missing key {key}");
            Assert(enBlock.Contains(key, StringComparison.Ordinal), $"DashboardHtml I18N.en missing key {key}");
        }

        // 6) L10n AreaName, EntityDisplayName, LandmarkDisplayName, DbCategoryName & DatabaseEntryName
        Assert(L10n.AreaName("G1_town", zh: true) == "皆伐营地", $"AreaName(G1_town, zh) mismatch: {L10n.AreaName("G1_town", true)}");
        Assert(L10n.AreaName("G1_town", zh: false) == "Clearfell Encampment", $"AreaName(G1_town, en) mismatch: {L10n.AreaName("G1_town", false)}");
        Assert(L10n.AreaName("G2_town", zh: true) == "阿杜拉商队", $"AreaName(G2_town, zh) mismatch");
        Assert(L10n.AreaName("G3_town", zh: true) == "神塔营地", $"AreaName(G3_town, zh) mismatch");
        Assert(L10n.AreaName("G4_town", zh: true) == "金斯马奇港", $"AreaName(G4_town, zh) mismatch");
        Assert(L10n.AreaName("G_Endgame_Town", zh: true).Contains("终局"), $"AreaName(G_Endgame_Town, zh) mismatch");
        Assert(L10n.AreaName("HideoutLimestone", zh: true).Contains("藏身处"), $"AreaName(HideoutLimestone, zh) mismatch");

        var unaZh = L10n.EntityDisplayName("Metadata/NPC/Four_Act1/Una", Poe2Live.EntityCategory.Npc, zh: true);
        Assert(unaZh.Contains("乌娜"), $"Expected 乌娜 for Una, got '{unaZh}'");
        var unaPhaseZh = L10n.EntityDisplayName("Metadata/NPC/Four_Act1/UnaVisitedAct2", Poe2Live.EntityCategory.Npc, zh: true);
        Assert(unaPhaseZh.Contains("乌娜") && unaPhaseZh.Contains("第二章后"), $"Expected 乌娜 + 第二章后, got '{unaPhaseZh}'");
        var wpZh = L10n.EntityDisplayName("Metadata/MiscellaneousObjects/Waypoint", Poe2Live.EntityCategory.Object, zh: true);
        Assert(wpZh.Contains("传送点"), $"Expected 传送点 for Waypoint, got '{wpZh}'");
        var trEn = L10n.EntityDisplayName("Metadata/MiscellaneousObjects/AreaTransition_Animate", Poe2Live.EntityCategory.Transition, zh: false);
        Assert(trEn == "Area Transition", $"Expected 'Area Transition', got '{trEn}'");

        var lmMud = L10n.LandmarkDisplayName("Mud Burrow", zh: true);
        Assert(lmMud.Contains("泥沼陋居"), $"Expected 泥沼陋居 for Mud Burrow, got '{lmMud}'");
        var lmBeira = L10n.LandmarkDisplayName("Beira of the Rotten (10% Cold Res)", zh: true);
        Assert(lmBeira.Contains("腐烂贝拉") && lmBeira.Contains("冰抗"), $"Expected 腐烂贝拉 + 冰抗, got '{lmBeira}'");

        Assert(L10n.DbCategoryName("monsters", zh: true) == "怪物", "DbCategoryName(monsters, zh) mismatch");
        Assert(L10n.DbCategoryName("chests", zh: true) == "宝箱", "DbCategoryName(chests, zh) mismatch");
        Assert(L10n.DbCategoryName("miscellaneousobjects", zh: true) == "场景物件", "DbCategoryName(miscellaneousobjects, zh) mismatch");
        Assert(L10n.DbCategoryName("questobjects", zh: true) == "任务物件", "DbCategoryName(questobjects, zh) mismatch");

        // 7) ApiServer localized /state, /entities, /landmarks, /api/database & /api/database?rich=1
        var apiDir = CreateTempDir();
        var port = GetFreeLoopbackPort();
        try
        {
            var settings = RadarSettings.Load(Path.Combine(apiDir, "radar_settings.json"));
            var watched = new WatchedEntities(Path.Combine(apiDir, "watched.json"));
            var pathing = new PathingTargets(Path.Combine(apiDir, "pathing.json"));
            var rules = new AutoRuleEngine(Path.Combine(apiDir, "rules.json"));

            var locState = new RadarState(
                InGame: true,
                AreaHash: 0x11223344u,
                AreaLevel: 1,
                MapVisible: false,
                Zoom: 1f,
                Player: new NumVec2(20, 20),
                Entities:
                [
                    new Poe2Live.EntityDot(10, 0x1234, new NumVec2(25, 20), default, Poe2Live.EntityCategory.Npc,
                        "Metadata/NPC/Four_Act1/Una", 0, 0, true, 1, Poe2Live.Rarity.NonMonster, false,
                        IsTargetable: true, HasQuestMarker: true),
                    new Poe2Live.EntityDot(11, 0x5678, new NumVec2(30, 20), default, Poe2Live.EntityCategory.Object,
                        "Metadata/MiscellaneousObjects/Waypoint", 0, 0, true, 0, Poe2Live.Rarity.NonMonster, false),
                ],
                Landmarks:
                [
                    new Poe2Live.Landmark("Mud Burrow", "Metadata/Terrain/Woods/AreaTransitions/FallenTreeSlash_in.tdt", new NumVec2(50, 50), 4),
                ],
                HpPct: 100f,
                ManaPct: 100f,
                AutoFlask: true,
                FlaskNote: "armed",
                AreaCode: "G1_town",
                CharName: "BilingualHero",
                CharLevel: 5);

            using var api = new ApiServer(() => locState, watched, settings, pathing, rules, scripts: null, port: port);
            api.Start();
            using var http = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}") };

            var stateJson = http.GetStringAsync("/state").GetAwaiter().GetResult();
            using (var stDoc = JsonDocument.Parse(stateJson))
            {
                var r = stDoc.RootElement;
                Assert(r.GetProperty("areaName").GetString() == "Clearfell Encampment", $"GET /state areaName mismatch: {stateJson}");
                Assert(r.GetProperty("areaNameZh").GetString() == "皆伐营地", $"GET /state areaNameZh mismatch: {stateJson}");
                Assert(r.GetProperty("flaskZh").GetString() == "就绪", $"GET /state flaskZh mismatch: {stateJson}");
            }

            var entJson = http.GetStringAsync("/entities").GetAwaiter().GetResult();
            using (var entDoc = JsonDocument.Parse(entJson))
            {
                var arr = entDoc.RootElement;
                Assert(arr.GetArrayLength() == 2, $"Expected 2 entities, got {arr.GetArrayLength()}");
                var unaEnt = arr.EnumerateArray().First(e => (e.GetProperty("metadata").GetString() ?? "").EndsWith("/Una"));
                Assert((unaEnt.GetProperty("nameZh").GetString() ?? "").Contains("乌娜"), $"GET /entities Una nameZh mismatch: {entJson}");
                Assert(unaEnt.GetProperty("addr").GetString() == "0x1234", "GET /entities addr mismatch");
                Assert(unaEnt.GetProperty("hasQuestMarker").GetBoolean(), "GET /entities hasQuestMarker mismatch");
                var wpEnt = arr.EnumerateArray().First(e => (e.GetProperty("metadata").GetString() ?? "").EndsWith("/Waypoint"));
                Assert((wpEnt.GetProperty("nameZh").GetString() ?? "").Contains("传送点"), $"GET /entities Waypoint nameZh mismatch: {entJson}");
            }

            var lmJson = http.GetStringAsync("/landmarks").GetAwaiter().GetResult();
            using (var lmDoc = JsonDocument.Parse(lmJson))
            {
                var first = lmDoc.RootElement[0];
                Assert((first.GetProperty("nameZh").GetString() ?? "").Contains("泥沼陋居"), $"GET /landmarks nameZh mismatch: {lmJson}");
            }

            // Backward-compatible string[] /api/database
            var rawDbJson = http.GetStringAsync("/api/database").GetAwaiter().GetResult();
            using (var rawDbDoc = JsonDocument.Parse(rawDbJson))
            {
                Assert(rawDbDoc.RootElement.ValueKind == JsonValueKind.Array && rawDbDoc.RootElement.GetArrayLength() > 6000,
                    $"GET /api/database expected >6000 string entries, got {rawDbDoc.RootElement.GetArrayLength()}");
                Assert(rawDbDoc.RootElement[0].ValueKind == JsonValueKind.String,
                    "GET /api/database without rich must return string[]");
            }

            // Rich localized /api/database?rich=1
            var richDbJson = http.GetStringAsync("/api/database?rich=1").GetAwaiter().GetResult();
            using (var richDbDoc = JsonDocument.Parse(richDbJson))
            {
                var arr = richDbDoc.RootElement;
                Assert(arr.GetArrayLength() > 6000, $"GET /api/database?rich=1 expected >6000 entries, got {arr.GetArrayLength()}");

                string[] junkPatterns = ["/attachments","monstermods","microtransactions","/timelines/","stashskins","/fx/","/mat/","/ao/","/epk/","/graph/","/audio/","/pet/","/clone/","playersummoned","essencemoddaemons","tormentedspirits","/daemon/","bossroomminimapicon","/environment/","hairstyles","/outfits/","/runemarked"];
                int nonJunkTotal = 0;
                int nonJunkCjk = 0;
                int nonJunkDirectTranslated = 0;
                bool sawHooded = false, sawBlightChest = false, sawAtlasBoss = false;

                foreach (var item in arr.EnumerateArray())
                {
                    var p = item.GetProperty("path").GetString() ?? "";
                    var catZh = item.GetProperty("catZh").GetString() ?? "";
                    var nameZh = item.GetProperty("nameZh").GetString() ?? "";
                    var lowerP = p.ToLowerInvariant();

                    if (lowerP == "metadata/npc/four_act1/hoodedmentor")
                    {
                        Assert(nameZh.Contains("兜帽人"), $"hoodedmentor nameZh mismatch: '{nameZh}'");
                        sawHooded = true;
                    }
                    else if (lowerP == "metadata/chests/blightchests")
                    {
                        Assert(catZh == "宝箱" && nameZh.Contains("枯疫") && nameZh.Contains("宝箱"),
                            $"blightchests mismatch: catZh='{catZh}' nameZh='{nameZh}'");
                        sawBlightChest = true;
                    }
                    else if (lowerP == "metadata/monsters/atlasbosses")
                    {
                        Assert(catZh == "怪物" && nameZh.Contains("异界首领"),
                            $"atlasbosses mismatch: catZh='{catZh}' nameZh='{nameZh}'");
                        sawAtlasBoss = true;
                    }

                    if (!junkPatterns.Any(j => lowerP.Contains(j)))
                    {
                        nonJunkTotal++;
                        if (L10n.ContainsCjk(nameZh)) nonJunkCjk++;
                        // Direct translation = not merely "<catZh> · <rawLeaf>" fallback
                        var leaf = p.Split('/').Last();
                        if (!nameZh.Equals($"{catZh} · {leaf}", StringComparison.Ordinal))
                            nonJunkDirectTranslated++;
                    }
                }

                Assert(sawHooded && sawBlightChest && sawAtlasBoss,
                    $"Missing key DB samples: hooded={sawHooded} blight={sawBlightChest} atlas={sawAtlasBoss}");
                Assert(L10n.DbCategoryName("characters", true) == "玩家角色",
                    $"characters category label mismatch: {L10n.DbCategoryName("characters", true)}");
                Assert(L10n.DatabaseEntryName("Metadata/characters/dex", true).Contains("游侠"),
                    $"dex character label mismatch: {L10n.DatabaseEntryName("Metadata/characters/dex", true)}");
                Assert(L10n.DatabaseEntryName("Metadata/characters/int/forms/demonform", true).Contains("恶魔形态"),
                    $"demonform label mismatch: {L10n.DatabaseEntryName("Metadata/characters/int/forms/demonform", true)}");
                var dashTr = L10n.DatabaseEntryName("Metadata/characters/timelines/staff_channelled_dash/unqiues", true);
                Assert(!dashTr.Contains("灰烬"), $"False substring match 'ash' inside 'dash': {dashTr}");
                var rangedTr = L10n.DatabaseEntryName("Metadata/characters/timelines/staff_ranged_attack/microtransactions", true);
                Assert(!rangedTr.Contains("安格"), $"False substring match 'ange' inside 'ranged': {rangedTr}");
                double cjkPct = nonJunkTotal > 0 ? 100.0 * nonJunkCjk / nonJunkTotal : 0;
                double directPct = nonJunkTotal > 0 ? 100.0 * nonJunkDirectTranslated / nonJunkTotal : 0;
                Console.WriteLine($"    [DB i18n] total={arr.GetArrayLength()}, nonJunk={nonJunkTotal}, hasCJK={nonJunkCjk} ({cjkPct:F1}%), directTranslated={nonJunkDirectTranslated} ({directPct:F1}%)");
                Assert(cjkPct >= 95.0, $"Expected >=95% non-junk DB entries with CJK, got {cjkPct:F1}%");
                Assert(directPct >= 85.0, $"Expected >=85% non-junk DB entries directly translated (non-fallback), got {directPct:F1}%");
            }
        }
        finally { Directory.Delete(apiDir, true); }
    }

    private static string BuildWarriorTitanProfileJson(string profileId) => $$"""
    {
      "Id": "{{profileId}}",
      "Name": "Warrior Titan Crushing Mace",
      "NameZh": "战士泰坦碎击重锤",
      "GameVersion": "POE2 1.0",
      "ClassName": "Warrior",
      "ClassNameZh": "战士",
      "Ascendancy": "Titan",
      "AscendancyZh": "泰坦",
      "ArchetypeTags": ["Mace", "Physical", "Melee", "Slam"],
      "PrimaryWeaponTypes": ["Mace"],
      "BaseAttributes": { "Strength": 15, "Dexterity": 7, "Intelligence": 7 },
      "Scaling": {
        "PrimaryOffenseMode": "Attack",
        "PrimaryElement": "Physical",
        "UseProjectileScaling": false,
        "ProjectileSpeedToDamageFactor": 0.0,
        "ConditionalScalingBonuses": {},
        "BaseOffensePower": 26.0,
        "SkillLevelDpsMultiplierPct": 12.0,
        "ExtraProjectileDpsMultiplierPct": 0.0,
        "LifePerStrength": 2.0,
        "ManaPerIntelligence": 2.0,
        "BaseLifePerLevel": 12.0,
        "BaseManaPerLevel": 4.0,
        "TargetFireRes": 75,
        "TargetColdRes": 75,
        "TargetLightningRes": 75,
        "TargetChaosRes": 0,
        "RespecGoldBasePerPoint": 150,
        "RespecGoldPerLevel": 60
      },
      "Gems": [
        {
          "Id": "rolling_slam",
          "Name": "Rolling Slam",
          "NameZh": "翻滚重击",
          "Kind": "Active",
          "Role": "Clear",
          "UnlockLevel": 1,
          "SpiritCost": 0,
          "BaseRequirements": { "Strength": 14, "Dexterity": 0, "Intelligence": 0 },
          "PerFiveLevelsRequirements": { "Strength": 8, "Dexterity": 0, "Intelligence": 0 },
          "RequiredWeaponTypes": ["Mace"],
          "Tags": ["Attack", "Melee", "Slam", "Physical"],
          "SupportedTags": [],
          "UpgradePriority": 1,
          "Notes": "Primary physical mace slam.",
          "NotesZh": "主力物理重锤重击。"
        },
        {
          "Id": "brutality_1",
          "Name": "Brutality I",
          "NameZh": "残暴 I",
          "Kind": "Support",
          "Role": "Offense",
          "UnlockLevel": 2,
          "SpiritCost": 0,
          "BaseRequirements": { "Strength": 15, "Dexterity": 0, "Intelligence": 0 },
          "PerFiveLevelsRequirements": { "Strength": 0, "Dexterity": 0, "Intelligence": 0 },
          "RequiredWeaponTypes": [],
          "Tags": ["Support", "Physical"],
          "SupportedTags": ["Physical"],
          "UpgradePriority": 10,
          "Notes": "Boosts pure physical damage.",
          "NotesZh": "提高纯物理伤害。"
        },
        {
          "Id": "herald_of_ash",
          "Name": "Herald of Ash",
          "NameZh": "灰烬之捷",
          "Kind": "Spirit",
          "Role": "Offense",
          "UnlockLevel": 10,
          "SpiritCost": 30,
          "BaseRequirements": { "Strength": 22, "Dexterity": 0, "Intelligence": 0 },
          "PerFiveLevelsRequirements": { "Strength": 6, "Dexterity": 0, "Intelligence": 0 },
          "RequiredWeaponTypes": [],
          "Tags": ["Buff", "Fire", "Spirit"],
          "SupportedTags": [],
          "UpgradePriority": 2,
          "Notes": "Overkill burn aura for slam clear.",
          "NotesZh": "重击清图溢出点燃光环。"
        }
      ],
      "Stages": [
        {
          "Id": "warrior_act1_slam",
          "Name": "Act 1 Rolling Slam Core",
          "NameZh": "第一章 · 翻滚重击起步",
          "MinLevel": 1,
          "MaxLevel": 40,
          "Acts": [1, 2],
          "AreaPrefixes": ["G1_", "G2_"],
          "SkillSetups": [
            {
              "SkillId": "rolling_slam",
              "Purpose": "Clear",
              "Priority": 1,
              "Required": true,
              "BossOnly": false,
              "SupportOrder": ["brutality_1"],
              "MinSockets": 2,
              "JewellerPriority": 1
            }
          ],
          "SpiritOrderDefault": ["herald_of_ash"],
          "SpiritOrderSurvival": ["herald_of_ash"],
          "PassiveTargets": ["crushing_blows"],
          "SurvivalPriorityPassives": ["crushing_blows"],
          "AscendancyTargets": ["crushing_impacts"],
          "TargetFireRes": 30,
          "TargetColdRes": 30,
          "TargetLightningRes": 30,
          "TargetLife": 300,
          "GearCheckpoints": [],
          "PlaystyleTips": [
            { "En": "Upgrade physical Mace base frequently.", "Zh": "频繁更换高物理点伤重锤。" }
          ],
          "SkipRules": []
        }
      ],
      "PassiveTree": {
        "TreeVersion": "POE2 1.0 (Dynamic Warrior Titan Test)",
        "TreeVerified": true,
        "ClassStartNodeId": "warrior_start",
        "AscendancyStartNodeId": "titan_start",
        "Nodes": [
          {
            "Id": "warrior_start",
            "Name": "Warrior Start",
            "NameZh": "战士起点",
            "Kind": "Start",
            "IsAscendancy": false,
            "PointCost": 0,
            "Stats": {}
          },
          {
            "Id": "warrior_str_1",
            "Name": "Strength Highway",
            "NameZh": "力量通路",
            "Kind": "AttributeChoice",
            "IsAscendancy": false,
            "PointCost": 1,
            "Stats": {},
            "DefaultAttributeChoice": "Strength",
            "AttributeChoiceAmount": 5
          },
          {
            "Id": "crushing_blows",
            "Name": "Crushing Blows",
            "NameZh": "粉碎重击",
            "Kind": "Notable",
            "IsAscendancy": false,
            "PointCost": 1,
            "Stats": {
              "PhysicalDamagePct": 35,
              "AttackSpeedPct": 8,
              "ArmourPct": 20,
              "Life": 30
            }
          },
          {
            "Id": "titan_start",
            "Name": "Titan Start",
            "NameZh": "泰坦起点",
            "Kind": "AscendancyStart",
            "IsAscendancy": true,
            "PointCost": 0,
            "Stats": {}
          },
          {
            "Id": "titan_small_1",
            "Name": "Titan Might",
            "NameZh": "泰坦之力",
            "Kind": "AscendancySmall",
            "IsAscendancy": true,
            "PointCost": 1,
            "Stats": { "PhysicalDamagePct": 12 }
          },
          {
            "Id": "crushing_impacts",
            "Name": "Crushing Impacts",
            "NameZh": "碾压冲击",
            "Kind": "AscendancyNotable",
            "IsAscendancy": true,
            "PointCost": 1,
            "Stats": { "MoreDamagePct": 20, "Life": 40 }
          }
        ],
        "Edges": [
          ["warrior_start", "warrior_str_1"],
          ["warrior_str_1", "crushing_blows"],
          ["titan_start", "titan_small_1"],
          ["titan_small_1", "crushing_impacts"]
        ]
      },
      "Sources": ["Dynamic runtime extensibility test profile"]
    }
    """;

    private static void TestBuildEngineRegistryValidationAndStages()
    {
        var dir = CreateTempDir();
        try
        {
            var registry = new BuildProfileRegistry(dir);
            var profiles = registry.ListProfiles();
            Assert(profiles.Count >= 2, $"Expected at least 2 embedded profiles, got {profiles.Count}");

            var deadeye = registry.GetProfile("deadeye_leveling");
            var witch = registry.GetProfile("witch_infernalist_sample");
            Assert(deadeye is not null, "Embedded deadeye_leveling profile must load");
            Assert(witch is not null, "Embedded witch_infernalist_sample profile must load");

            var deadeyeErrors = BuildProfileRegistry.ValidateProfile(deadeye!);
            Assert(deadeyeErrors.Count == 0, $"deadeye_leveling validation failed: {string.Join("; ", deadeyeErrors)}");
            var witchErrors = BuildProfileRegistry.ValidateProfile(witch!);
            Assert(witchErrors.Count == 0, $"witch_infernalist_sample validation failed: {string.Join("; ", witchErrors)}");

            // Stage progression across Acts 1 -> 5/6
            (int Level, int Act, string ExpectedStageId)[] stageCases =
            [
                (1, 1, "act1_beach"),
                (5, 1, "act1_core"),
                (16, 1, "act1_barrage"),
                (24, 2, "act2_mark"),
                (35, 3, "act3_wind_dancer"),
                (43, 4, "act4_tornado"),
                (56, 5, "act5_6_endgame_prep")
            ];

            for (int i = 0; i < stageCases.Length; i++)
            {
                var (level, act, expectedStageId) = stageCases[i];
                var c = new CharacterState { ProfileId = deadeye!.Id, Level = level, Act = act };
                var (active, next) = StageResolver.Resolve(deadeye, c);
                Assert(active.Id == expectedStageId,
                    $"Lv{level} Act{act}: expected stage '{expectedStageId}', got '{active.Id}'");

                if (i + 1 < stageCases.Length)
                    Assert(next is not null && next.Id == stageCases[i + 1].ExpectedStageId,
                        $"Lv{level} Act{act}: expected next stage '{stageCases[i + 1].ExpectedStageId}', got '{next?.Id}'");
                else
                    Assert(next is null, $"Final stage '{active.Id}' should have null Next stage");
            }

            // Invalid profile JSON with broken edge referencing unknown node must be rejected
            var invalidJson = """
            {
              "Id": "broken_profile",
              "Name": "Broken Profile",
              "ClassName": "Ranger",
              "Gems": [],
              "Stages": [],
              "PassiveTree": {
                "TreeVerified": true,
                "ClassStartNodeId": "start_node",
                "Nodes": [
                  { "Id": "start_node", "Name": "Start", "Kind": "Start", "IsAscendancy": false, "PointCost": 0 }
                ],
                "Edges": [
                  ["start_node", "ghost_missing_node"]
                ]
              }
            }
            """;

            var parsedInvalid = JsonSerializer.Deserialize<BuildProfile>(invalidJson, BuildProfileRegistry.JsonOptions)!;
            var invalidErrors = BuildProfileRegistry.ValidateProfile(parsedInvalid);
            Assert(invalidErrors.Count > 0, "Invalid profile with broken edge should fail ValidateProfile");
            Assert(invalidErrors.Any(e => e.Contains("ghost_missing_node", StringComparison.OrdinalIgnoreCase)),
                $"Expected error mentioning 'ghost_missing_node', got: {string.Join("; ", invalidErrors)}");

            bool threw = false;
            try { registry.RegisterFromJson(invalidJson, persistToDisk: false); }
            catch (InvalidOperationException) { threw = true; }
            Assert(threw, "RegisterFromJson must throw InvalidOperationException for invalid profile");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestBuildEngineSkillSupportSpiritRequirements()
    {
        var dir = CreateTempDir();
        try
        {
            var registry = new BuildProfileRegistry(dir);
            var deadeye = registry.GetProfile("deadeye_leveling")!;
            var advisor = new BuildAdvisor();

            // 1) Low-Str Deadeye trying to use Str-requiring support elemental_armament_1 (requires Str 15, Ranger base Str 7 -> short by 8)
            var lowStrChar = SimulatedCharacterFactory.CreateDeadeyeScenario(deadeye, "act1_starter");
            var planLowStr = advisor.Evaluate(deadeye, lowStrChar);
            var rodReport = planLowStr.AvailableNow.FirstOrDefault(r => r.GemId == "lightning_rod");
            Assert(rodReport is not null, "lightning_rod should be in AvailableNow for act1_starter");
            var blockedElemArm = rodReport!.BlockedSupports.FirstOrDefault(s => s.GemId == "elemental_armament_1");
            Assert(blockedElemArm is not null, "elemental_armament_1 should be in lightning_rod.BlockedSupports when Str is low");
            Assert(blockedElemArm!.Status == RequirementStatus.Deferred,
                $"Blocked support should have Status=Deferred, got {blockedElemArm.Status}");
            Assert(blockedElemArm.AttributeShortfall.Strength == 8,
                $"Expected exact Strength shortfall 8 (15 - 7), got {blockedElemArm.AttributeShortfall.Strength}");
            Assert(rodReport.UsableSupports.Contains("multishot_1"),
                "Dex-only support multishot_1 should still remain usable");

            // Also verify NextToAcquire bucket (herald_of_thunder unlocks at Lv10 so Deferred at Lv5; check Lv14 unowned barrage -> NextToAcquire)
            var nextAcqChar = SimulatedCharacterFactory.CreateDeadeyeScenario(deadeye, "act1_starter");
            nextAcqChar.Level = 14;
            nextAcqChar.EquippedItems[EquipmentSlot.MainHand].Stats = new StatBlock { Dexterity = 25 };
            var planNextAcq = advisor.Evaluate(deadeye, nextAcqChar);
            Assert(planNextAcq.NextToAcquire.Any(r => r.GemId == "barrage"),
                "Unowned barrage meeting Lv14/Dex/Bow requirements should appear in NextToAcquire");

            // 2) Low-Int character leveling Frost Bomb beyond MaxRecommendedLevel (3) -> emits bilingual warning
            var frostChar = SimulatedCharacterFactory.CreateDeadeyeScenario(deadeye, "act1_starter");
            frostChar.OwnedGems.Add(new OwnedGemState { GemId = "frost_bomb", Level = 5, Sockets = 1, Enabled = true });
            var frostPlan = advisor.Evaluate(deadeye, frostChar);
            var frostWarn = frostPlan.Warnings.FirstOrDefault(w =>
                w.En.Contains("Frost Bomb", StringComparison.OrdinalIgnoreCase)
                && w.En.Contains("recommended max Lv 3", StringComparison.OrdinalIgnoreCase));
            Assert(frostWarn is not null, $"Expected Frost Bomb max-level warning, got: {string.Join(" | ", frostPlan.Warnings.Select(w => w.En))}");
            Assert(frostWarn!.Zh.Contains("冰霜炸弹", StringComparison.Ordinal) && frostWarn.Zh.Contains("3", StringComparison.Ordinal),
                $"Expected Chinese Frost Bomb warning, got: '{frostWarn.Zh}'");

            // 3) Spirit budget test: 30 Spirit at Lv35 Act3 (Herald of Thunder = 30, Wind Dancer = 30)
            var spiritChar = SimulatedCharacterFactory.CreateDeadeyeScenario(deadeye, "act2_midgame");
            spiritChar.Level = 35;
            spiritChar.Act = 3;
            spiritChar.AreaCode = "G3_1";
            spiritChar.SpiritMax = 30;
            spiritChar.Goal = BuildGoal.Clear;
            spiritChar.EquippedItems[EquipmentSlot.MainHand].Stats = new StatBlock { Dexterity = 40, Intelligence = 20 };
            spiritChar.OwnedGems.Add(new OwnedGemState { GemId = "wind_dancer", Level = 5, Sockets = 2, Enabled = true });

            var clearPlan = advisor.Evaluate(deadeye, spiritChar);
            Assert(clearPlan.ActiveStageId == "act3_wind_dancer", $"Expected act3_wind_dancer, got {clearPlan.ActiveStageId}");
            Assert(clearPlan.AvailableNow.Any(g => g.GemId == "herald_of_thunder"),
                "Clear mode with 30 Spirit must prioritize herald_of_thunder into AvailableNow");
            var deferredWind = clearPlan.Deferred.FirstOrDefault(g => g.GemId == "wind_dancer");
            Assert(deferredWind is not null && deferredWind.SpiritShortfall == 30,
                $"Clear mode with 30 Spirit must defer wind_dancer with SpiritShortfall=30, got {deferredWind?.SpiritShortfall}");

            spiritChar.Goal = BuildGoal.Survival;
            var survivalPlan = advisor.Evaluate(deadeye, spiritChar);
            Assert(survivalPlan.AvailableNow.Any(g => g.GemId == "wind_dancer"),
                "Survival mode with 30 Spirit must flip priority to wind_dancer in AvailableNow");
            var deferredHerald = survivalPlan.Deferred.FirstOrDefault(g => g.GemId == "herald_of_thunder");
            Assert(deferredHerald is not null && deferredHerald.SpiritShortfall == 30,
                $"Survival mode with 30 Spirit must defer herald_of_thunder with SpiritShortfall=30, got {deferredHerald?.SpiritShortfall}");

            // 4) Wrong weapon type (Staff instead of Bow) -> flags weapon-type mismatch on Bow skills
            var staffChar = SimulatedCharacterFactory.CreateDeadeyeScenario(deadeye, "act1_starter");
            staffChar.EquippedItems[EquipmentSlot.MainHand] = new EquipmentItem
            {
                Id = "wrong_staff",
                Name = "Gnarled Staff",
                NameZh = "粗糙长杖",
                Slot = EquipmentSlot.MainHand,
                ItemType = "Staff",
                ItemLevel = 5,
                RequiredLevel = 2,
                Stats = new StatBlock { Dexterity = 10 }
            };
            var staffPlan = advisor.Evaluate(deadeye, staffChar);
            var deferredLa = staffPlan.Deferred.FirstOrDefault(g => g.GemId == "lightning_arrow");
            Assert(deferredLa is not null, "Equipping Staff must defer Bow skill lightning_arrow");
            Assert(deferredLa!.MissingReasons.Any(r => r.En.Contains("weapon type Bow", StringComparison.OrdinalIgnoreCase)),
                $"Expected Bow weapon mismatch reason, got: {string.Join("; ", deferredLa.MissingReasons.Select(r => r.En))}");
            Assert(staffPlan.Warnings.Any(w => w.En.Contains("Staff", StringComparison.OrdinalIgnoreCase)
                && w.En.Contains("Bow", StringComparison.OrdinalIgnoreCase)),
                "Equipping Staff on Deadeye must emit weapon-type mismatch warning");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestBuildEnginePassiveTreeAndSimulation()
    {
        var dir = CreateTempDir();
        try
        {
            var registry = new BuildProfileRegistry(dir);
            var deadeye = registry.GetProfile("deadeye_leveling")!;

            // 1) Shortest path BFS from fresh ranger_start
            var fresh = new CharacterState
            {
                ProfileId = deadeye.Id,
                ClassName = deadeye.ClassName,
                Level = 30,
                Act = 3,
                BaseAttributes = deadeye.BaseAttributes with { },
                AvailablePassivePoints = 15,
                AvailableAscendancyPoints = 4,
                Gold = 10000,
                AllocatedPassiveIds = ["ranger_start"],
                AllocatedAscendancyIds = ["deadeye_start"]
            };

            var pathPrimal = PassiveTreeEngine.FindShortestPathToTarget(deadeye, fresh, "primal_sundering");
            Assert(pathPrimal.Verified && pathPrimal.Reachable && !pathPrimal.IsAscendancy,
                "primal_sundering path should be verified, reachable, normal passive");
            string[] expectedPrimal = ["start_proj_1", "attr_choice_1", "primal_small_1", "primal_sundering"];
            Assert(pathPrimal.NodesToAllocate.SequenceEqual(expectedPrimal),
                $"Expected primal_sundering path [{string.Join(",", expectedPrimal)}], got [{string.Join(",", pathPrimal.NodesToAllocate)}]");
            Assert(pathPrimal.PointCost == 4, $"Expected primal_sundering cost 4, got {pathPrimal.PointCost}");

            var pathFletching = PassiveTreeEngine.FindShortestPathToTarget(deadeye, fresh, "feathered_fletching");
            string[] expectedFletching =
            [
                "start_proj_1", "attr_choice_1", "attr_choice_2", "attr_choice_3",
                "attr_choice_4", "fletching_small_1", "feathered_fletching"
            ];
            Assert(pathFletching.Verified && pathFletching.Reachable && pathFletching.PointCost == 7,
                $"Expected feathered_fletching cost 7, got {pathFletching.PointCost}");
            Assert(pathFletching.NodesToAllocate.SequenceEqual(expectedFletching),
                $"Unexpected feathered_fletching path: [{string.Join(",", pathFletching.NodesToAllocate)}]");

            var pathPointBlank = PassiveTreeEngine.FindShortestPathToTarget(deadeye, fresh, "point_blank");
            string[] expectedPb = ["asc_small_proj_1", "point_blank"];
            Assert(pathPointBlank.Verified && pathPointBlank.Reachable && pathPointBlank.IsAscendancy && pathPointBlank.PointCost == 2,
                $"Expected point_blank ascendancy path cost 2, got cost={pathPointBlank.PointCost}, isAsc={pathPointBlank.IsAscendancy}");
            Assert(pathPointBlank.NodesToAllocate.SequenceEqual(expectedPb),
                $"Unexpected point_blank path: [{string.Join(",", pathPointBlank.NodesToAllocate)}]");

            // Verify normal and ascendancy points are counted separately in Simulate
            var mixedAlloc = PassiveTreeEngine.Simulate(deadeye, fresh, new PassiveSimulationRequest
            {
                AddNodeIds = ["start_proj_1", "attr_choice_1", "asc_small_proj_1", "point_blank"]
            });
            Assert(mixedAlloc.Allowed, $"Mixed normal+ascendancy allocation should be allowed: {string.Join("; ", mixedAlloc.Errors.Select(e => e.En))}");
            Assert(mixedAlloc.NormalPointsDelta == 2 && mixedAlloc.AscendancyPointsDelta == 2,
                $"Expected NormalPointsDelta=2 and AscendancyPointsDelta=2, got {mixedAlloc.NormalPointsDelta}/{mixedAlloc.AscendancyPointsDelta}");
            Assert(mixedAlloc.AfterStats.NormalPassivesSpent == 2 && mixedAlloc.AfterStats.AscendancyPassivesSpent == 2,
                $"Expected NormalPassivesSpent=2 and AscendancyPassivesSpent=2, got {mixedAlloc.AfterStats.NormalPassivesSpent}/{mixedAlloc.AfterStats.AscendancyPassivesSpent}");

            // 2) Virtual Allocate connected path -> Allowed=true, stats strictly increase, original NOT mutated
            var starter = SimulatedCharacterFactory.CreateDeadeyeScenario(deadeye, "act1_starter");
            int origNodeCount = starter.AllocatedPassiveIds.Count;
            int origAvailPts = starter.AvailablePassivePoints;
            int origGold = starter.Gold;

            var allocRes = PassiveTreeEngine.Simulate(deadeye, starter, new PassiveSimulationRequest
            {
                AddNodeIds = ["attr_choice_2", "harness_small_1", "harness_the_elements"]
            });
            Assert(allocRes.Allowed, $"Connected 3-pt allocate should be allowed: {string.Join("; ", allocRes.Errors.Select(e => e.En))}");
            Assert(allocRes.NormalPointsDelta == 3 && allocRes.AscendancyPointsDelta == 0, "Expected 3 normal points spent");
            Assert(allocRes.AfterStats.Attributes.Dexterity > allocRes.BeforeStats.Attributes.Dexterity,
                $"Dexterity should strictly increase ({allocRes.BeforeStats.Attributes.Dexterity} -> {allocRes.AfterStats.Attributes.Dexterity})");
            Assert(allocRes.AfterStats.TotalStats.ElementalDamagePct > allocRes.BeforeStats.TotalStats.ElementalDamagePct,
                "ElementalDamagePct should strictly increase");
            Assert(allocRes.AfterStats.EstimatedDps > allocRes.BeforeStats.EstimatedDps,
                $"EstimatedDps should strictly increase ({allocRes.BeforeStats.EstimatedDps} -> {allocRes.AfterStats.EstimatedDps})");
            Assert(starter.AllocatedPassiveIds.Count == origNodeCount
                && starter.AvailablePassivePoints == origAvailPts
                && starter.Gold == origGold,
                "Original CharacterState must NOT be mutated by PassiveTreeEngine.Simulate");

            // 3) ExclusiveGroup conflict: point_blank + far_shot -> Allowed=false with conflict error
            var midgame = SimulatedCharacterFactory.CreateDeadeyeScenario(deadeye, "act2_midgame");
            midgame.AvailableAscendancyPoints = 2;
            var conflictRes = PassiveTreeEngine.Simulate(deadeye, midgame, new PassiveSimulationRequest
            {
                AddNodeIds = ["far_shot"]
            });
            Assert(!conflictRes.Allowed, "Allocating both point_blank and far_shot must be rejected");
            Assert(conflictRes.Errors.Any(e => e.En.Contains("Mutually exclusive", StringComparison.OrdinalIgnoreCase)
                && e.En.Contains("proj_proximity", StringComparison.OrdinalIgnoreCase)),
                $"Expected ExclusiveGroup conflict error, got: {string.Join("; ", conflictRes.Errors.Select(e => e.En))}");

            // 4) Virtual Respec of safe leaf (early_proj_leaf) with enough gold -> Allowed=true, no orphans, gold deducted on clone
            int expectedRespecGold = PassiveTreeEngine.EstimateRespecGoldCost(deadeye, starter.Level, 1);
            Assert(expectedRespecGold == 450, $"Expected Lv5 1-pt respec gold 450, got {expectedRespecGold}");
            var safeRespec = PassiveTreeEngine.Simulate(deadeye, starter, new PassiveSimulationRequest
            {
                RemoveNodeIds = ["early_proj_leaf"]
            });
            Assert(safeRespec.Allowed, $"Respeccing safe leaf early_proj_leaf should be allowed: {string.Join("; ", safeRespec.Errors.Select(e => e.En))}");
            Assert(safeRespec.OrphanedNodeIds.Count == 0, "Safe leaf respec must leave 0 orphaned nodes");
            Assert(safeRespec.GoldCost == expectedRespecGold, $"Expected GoldCost {expectedRespecGold}, got {safeRespec.GoldCost}");
            Assert(safeRespec.SimulatedCharacter.Gold == starter.Gold - expectedRespecGold,
                $"Simulated clone gold should be deducted to {starter.Gold - expectedRespecGold}, got {safeRespec.SimulatedCharacter.Gold}");
            Assert(starter.Gold == origGold, "Original character gold must remain unchanged");

            // 5) Virtual Respec of articulation/bridge node (start_proj_1) -> Allowed=false, OrphanedNodeIds non-empty
            var bridgeRespec = PassiveTreeEngine.Simulate(deadeye, starter, new PassiveSimulationRequest
            {
                RemoveNodeIds = ["start_proj_1"]
            });
            Assert(!bridgeRespec.Allowed, "Respeccing bridge node start_proj_1 must be rejected");
            Assert(bridgeRespec.OrphanedNodeIds.Contains("primal_sundering", StringComparer.OrdinalIgnoreCase),
                $"Expected primal_sundering in OrphanedNodeIds, got [{string.Join(",", bridgeRespec.OrphanedNodeIds)}]");

            // 6) Virtual Respec with insufficient gold -> Allowed=false
            var brokeChar = starter.Clone();
            brokeChar.Gold = 100;
            var lowGoldRespec = PassiveTreeEngine.Simulate(deadeye, brokeChar, new PassiveSimulationRequest
            {
                RemoveNodeIds = ["early_proj_leaf"]
            });
            Assert(!lowGoldRespec.Allowed, "Respec with insufficient gold must be rejected");
            Assert(lowGoldRespec.Errors.Any(e => e.En.Contains("gold", StringComparison.OrdinalIgnoreCase)),
                $"Expected insufficient gold error, got: {string.Join("; ", lowGoldRespec.Errors.Select(e => e.En))}");

            // 7) Virtual Respec of AttributeChoice node dropping Dex below equipped Bow requirement -> Allowed=false, BrokenRequirements non-empty
            var attrGuardChar = new CharacterState
            {
                ProfileId = deadeye.Id,
                ClassName = deadeye.ClassName,
                Level = 5,
                Act = 1,
                BaseAttributes = deadeye.BaseAttributes with { }, // Dex 15
                Gold = 5000,
                AllocatedPassiveIds = ["ranger_start", "start_proj_1", "attr_choice_1"],
                AttributeChoices = new Dictionary<string, AttributeKind>(StringComparer.OrdinalIgnoreCase)
                {
                    ["attr_choice_1"] = AttributeKind.Dexterity // +5 Dex -> total 20
                },
                EquippedItems = new Dictionary<EquipmentSlot, EquipmentItem>
                {
                    [EquipmentSlot.MainHand] = new EquipmentItem
                    {
                        Id = "dex18_bow",
                        Name = "Dex-18 Recurve Bow",
                        NameZh = "18敏捷反曲弓",
                        Slot = EquipmentSlot.MainHand,
                        ItemType = "Bow",
                        ItemLevel = 5,
                        RequiredLevel = 4,
                        RequiredAttributes = new AttributeSet(0, 18, 0),
                        Weapon = new WeaponDamageProfile(12, 22, 2, 5, 1.3, 5.5)
                    }
                }
            };
            var attrRespec = PassiveTreeEngine.Simulate(deadeye, attrGuardChar, new PassiveSimulationRequest
            {
                RemoveNodeIds = ["attr_choice_1"]
            });
            Assert(attrRespec.OrphanedNodeIds.Count == 0, "attr_choice_1 is a leaf in this test character");
            Assert(!attrRespec.Allowed, "Respeccing attr_choice_1 when it breaks Bow Dex requirement must be rejected");
            Assert(attrRespec.BrokenRequirements.Count > 0
                && attrRespec.BrokenRequirements.Any(b => b.En.Contains("Dex +3", StringComparison.OrdinalIgnoreCase)),
                $"Expected BrokenRequirements mentioning 'Dex +3', got: {string.Join("; ", attrRespec.BrokenRequirements.Select(b => b.En))}");

            // 8) Unverified tree (TreeVerified = false) -> Verified == false without fabricating node IDs
            var unverifiedJson = JsonSerializer.Serialize(deadeye, BuildProfileRegistry.JsonOptions);
            var unverifiedProfile = JsonSerializer.Deserialize<BuildProfile>(unverifiedJson, BuildProfileRegistry.JsonOptions)!;
            unverifiedProfile.PassiveTree.TreeVerified = false;
            var unverifiedPath = PassiveTreeEngine.FindShortestPathToTarget(unverifiedProfile, fresh, "primal_sundering");
            Assert(!unverifiedPath.Verified && !unverifiedPath.Reachable && unverifiedPath.NodesToAllocate.Count == 0,
                $"Unverified tree must return Verified=false with 0 fabricated nodes, got Verified={unverifiedPath.Verified}, Count={unverifiedPath.NodesToAllocate.Count}");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestBuildEngineEquipmentSwapComparison()
    {
        var dir = CreateTempDir();
        try
        {
            var registry = new BuildProfileRegistry(dir);
            var deadeye = registry.GetProfile("deadeye_leveling")!;
            var midgame = SimulatedCharacterFactory.CreateDeadeyeScenario(deadeye, "act2_midgame");

            // 1) Upgrade Bow -> Upgrade, DpsDelta > 0, DpsDeltaPct > 0
            var upgradeBow = new EquipmentItem
            {
                Id = "act2_upgrade_bow",
                Name = "Stormcaller Recurve Bow",
                NameZh = "唤雷反曲弓",
                Slot = EquipmentSlot.MainHand,
                ItemType = "Bow",
                ItemLevel = 24,
                RequiredLevel = 22,
                RequiredAttributes = new AttributeSet(0, 48, 0),
                Weapon = new WeaponDamageProfile(48, 92, 22, 46, 1.48, 6.5),
                Stats = new StatBlock
                {
                    Dexterity = 18,
                    FlatAddedAttackDamage = 20,
                    AttackSpeedPct = 16,
                    LightningDamagePct = 32
                }
            };
            var upCmp = EquipmentEvaluator.CompareSwap(deadeye, midgame, upgradeBow);
            Assert(upCmp.Verdict == SwapVerdict.Upgrade, $"Expected Upgrade verdict, got {upCmp.Verdict}");
            Assert(upCmp.DpsDelta > 0 && upCmp.DpsDeltaPct > 0,
                $"Upgrade bow must increase DPS: delta={upCmp.DpsDelta:F1}, pct={upCmp.DpsDeltaPct:F1}%");

            // 2) Downgrade Bow -> Downgrade, DpsDelta < 0
            var downgradeBow = new EquipmentItem
            {
                Id = "act1_crude_bow",
                Name = "Worn Shortbow",
                NameZh = "破旧短弓",
                Slot = EquipmentSlot.MainHand,
                ItemType = "Bow",
                ItemLevel = 4,
                RequiredLevel = 2,
                RequiredAttributes = new AttributeSet(0, 12, 0),
                Weapon = new WeaponDamageProfile(9, 17, 0, 0, 1.15, 5.0),
                Stats = new StatBlock { Dexterity = 14 }
            };
            var downCmp = EquipmentEvaluator.CompareSwap(deadeye, midgame, downgradeBow);
            Assert(downCmp.Verdict == SwapVerdict.Downgrade, $"Expected Downgrade verdict, got {downCmp.Verdict}");
            Assert(downCmp.DpsDelta < 0, $"Downgrade bow must decrease DPS, got delta={downCmp.DpsDelta:F1}");

            // 3a) Ring swap breaking Str/Int requirement of owned gems (act2_midgame relies on Ring1's +10 Str for elemental_armament_1!)
            var glassRingNoAttr = new EquipmentItem
            {
                Id = "glass_dps_ring",
                Name = "Glass Lightning Ring",
                NameZh = "纯输出闪电戒指",
                Slot = EquipmentSlot.Ring1,
                ItemType = "Ring",
                ItemLevel = 22,
                RequiredLevel = 16,
                Stats = new StatBlock { FlatAddedAttackDamage = 18, LightningDamagePct = 20 }
            };
            var blockedRingCmp = EquipmentEvaluator.CompareSwap(deadeye, midgame, glassRingNoAttr);
            Assert(blockedRingCmp.Verdict == SwapVerdict.BlockedByRequirements,
                $"Swapping out required Str/Int ring must yield BlockedByRequirements, got {blockedRingCmp.Verdict}");
            Assert(blockedRingCmp.NewlyBrokenRequirements.Count > 0,
                "Blocked ring swap must report NewlyBrokenRequirements");

            // 3b) Ring swap dropping Cold Res below stage target (45%) without breaking attributes -> emits Cold Res drop warning
            var resChar = midgame.Clone();
            resChar.EquippedItems[EquipmentSlot.Boots].Stats = resChar.EquippedItems[EquipmentSlot.Boots].Stats with
            {
                ColdRes = 15, // 15 + 32 (Ring1) + 8 (Harness the Elements) = 55% >= 45% target
                Strength = 12,
                Intelligence = 15
            };
            var noColdResRing = new EquipmentItem
            {
                Id = "dps_no_cold_ring",
                Name = "Offensive Ring (No Cold Res)",
                NameZh = "无冰抗输出戒",
                Slot = EquipmentSlot.Ring1,
                ItemType = "Ring",
                ItemLevel = 22,
                RequiredLevel = 16,
                Stats = new StatBlock { FlatAddedAttackDamage = 10, Life = 30, FireRes = 15, LightningRes = 15 }
            };
            var resWarnCmp = EquipmentEvaluator.CompareSwap(deadeye, resChar, noColdResRing);
            Assert(resWarnCmp.ColdResDelta < -25, $"Expected ColdResDelta < -25, got {resWarnCmp.ColdResDelta}");
            Assert(resWarnCmp.Reasons.Any(r => r.En.Contains("Cold Resistance drops below", StringComparison.OrdinalIgnoreCase)),
                $"Expected Cold Resistance stage target warning, got: {string.Join(" | ", resWarnCmp.Reasons.Select(r => r.En))}");

            // 4) Data-driven ConditionalScalingBonuses: feathered_fletching + Quiver with +25% ProjectileSpeedPct
            var baseChar = midgame.Clone();
            baseChar.AllocatedPassiveIds =
            [
                "ranger_start", "start_proj_1", "attr_choice_1", "attr_choice_2",
                "attr_choice_3", "attr_choice_4", "fletching_small_1"
            ];
            var plainQuiver = new EquipmentItem
            {
                Id = "plain_quiver",
                Name = "Plain Quiver",
                NameZh = "普通箭袋",
                Slot = EquipmentSlot.OffHand,
                ItemType = "Quiver",
                ItemLevel = 24,
                RequiredLevel = 20,
                Stats = new StatBlock { FlatAddedAttackDamage = 10, Dexterity = 12 }
            };
            var fastQuiver = new EquipmentItem
            {
                Id = "fast_quiver",
                Name = "Velocity Quiver (+25% Proj Speed)",
                NameZh = "疾速箭袋（+25% 投射物速度）",
                Slot = EquipmentSlot.OffHand,
                ItemType = "Quiver",
                ItemLevel = 24,
                RequiredLevel = 20,
                Stats = new StatBlock { FlatAddedAttackDamage = 10, Dexterity = 12, ProjectileSpeedPct = 25 }
            };
            baseChar.EquippedItems[EquipmentSlot.OffHand] = plainQuiver;

            var withoutFletching = EquipmentEvaluator.CompareSwap(deadeye, baseChar, fastQuiver);
            Assert(Math.Abs(withoutFletching.DpsDelta) < 0.01,
                $"Without feathered_fletching, +25% ProjectileSpeedPct alone should not change DPS (delta={withoutFletching.DpsDelta:F2})");

            var withFletchingChar = baseChar.Clone();
            withFletchingChar.AllocatedPassiveIds.Add("feathered_fletching");
            var withFletching = EquipmentEvaluator.CompareSwap(deadeye, withFletchingChar, fastQuiver);
            Assert(withFletching.DpsDelta > 0 && withFletching.AfterStats.EstimatedDps > withFletching.BeforeStats.EstimatedDps,
                $"With feathered_fletching allocated, +25% ProjectileSpeedPct quiver must strictly increase EstimatedDps (delta={withFletching.DpsDelta:F2})");

            // 5) Rune parity reminder when current weapon has runes and candidate has none
            var runedChar = midgame.Clone();
            runedChar.EquippedItems[EquipmentSlot.MainHand].Runes.Add("Iron Rune (+20% Phys)");
            var runeCmp = EquipmentEvaluator.CompareSwap(deadeye, runedChar, upgradeBow);
            Assert(runeCmp.Reasons.Any(r => r.En.Contains("Rune parity reminder", StringComparison.OrdinalIgnoreCase)
                && r.Zh.Contains("符文条件提醒", StringComparison.Ordinal)),
                $"Expected bilingual rune parity reminder, got: {string.Join(" | ", runeCmp.Reasons.Select(r => r.En))}");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestBuildEngineDiffLegacyImportAndRoundtrip()
    {
        var dir = CreateTempDir();
        try
        {
            var registry = new BuildProfileRegistry(dir);
            var deadeye = registry.GetProfile("deadeye_leveling")!;
            var advisor = new BuildAdvisor();

            // 1) Legacy 配点助手.html export JSON import
            var legacyJson = """
            {
              "version": "POE2 1.0",
              "build": "Ranger Deadeye Lightning Arrow",
              "state": {
                "level": 24,
                "points": 3,
                "spirit": 1,
                "goal": "首领",
                "skills": ["闪电箭矢","引雷针","弹幕","闪电之捷"],
                "tree": ["Primal Sundering","Harness the Elements"],
                "asc": ["Projectile Proximity Specialisation · Point Blank"]
              }
            }
            """;

            var char1 = BuildSerialization.ImportCharacterJson(legacyJson, deadeye);
            Assert(char1.Level == 24, $"Expected Level 24, got {char1.Level}");
            Assert(char1.Goal == BuildGoal.Boss, $"Expected Goal Boss, got {char1.Goal}");
            Assert(char1.AvailablePassivePoints == 3, $"Expected AvailablePassivePoints 3, got {char1.AvailablePassivePoints}");
            Assert(char1.SpiritMax == 30, $"Expected SpiritMax 30 for legacy spirit=1, got {char1.SpiritMax}");

            var gemIds = char1.OwnedGems.Select(g => g.GemId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var expectedGem in new[] { "lightning_arrow", "lightning_rod", "barrage", "herald_of_thunder" })
                Assert(gemIds.Contains(expectedGem), $"Legacy import missing matched gem '{expectedGem}'");

            Assert(char1.AllocatedPassiveIds.Contains("primal_sundering", StringComparer.OrdinalIgnoreCase)
                && char1.AllocatedPassiveIds.Contains("harness_the_elements", StringComparer.OrdinalIgnoreCase),
                $"Legacy import failed to match English notables: [{string.Join(",", char1.AllocatedPassiveIds)}]");
            Assert(char1.AllocatedAscendancyIds.Contains("point_blank", StringComparer.OrdinalIgnoreCase),
                $"Legacy import failed to match ascendancy 'point_blank': [{string.Join(",", char1.AllocatedAscendancyIds)}]");

            // 2) Evaluate plan1, then level up + add voltaic_mark -> Evaluate plan2 with previousPlan=plan1
            char1.EquippedItems[EquipmentSlot.MainHand] = new EquipmentItem
            {
                Id = "test_bow",
                Name = "Test Bow",
                NameZh = "测试弓",
                Slot = EquipmentSlot.MainHand,
                ItemType = "Bow",
                ItemLevel = 22,
                RequiredLevel = 16,
                Weapon = new WeaponDamageProfile(30, 56, 10, 22, 1.35, 6.0),
                Stats = new StatBlock { Dexterity = 45, Intelligence = 20, Strength = 12 }
            };

            var plan1 = advisor.Evaluate(deadeye, char1);
            Assert(plan1.ActiveStageId == "act2_mark", $"Expected act2_mark at Lv24, got {plan1.ActiveStageId}");
            Assert(plan1.Diff.MissingSupportsBySkill.ContainsKey("lightning_arrow"),
                "plan1.Diff.MissingSupportsBySkill should report missing supports for lightning_arrow");
            Assert(plan1.Diff.PassiveNodesToAdd.Count > 0, "plan1.Diff.PassiveNodesToAdd should be populated");

            var char2 = char1.Clone();
            char2.Level = 34;
            char2.Act = 3;
            char2.AreaCode = "G3_1";
            char2.OwnedGems.Add(new OwnedGemState { GemId = "voltaic_mark", Level = 6, Sockets = 2, Enabled = true });

            var plan2 = advisor.Evaluate(deadeye, char2, plan1);
            Assert(plan2.PlanVersion == 2, $"Expected PlanVersion 2, got {plan2.PlanVersion}");
            Assert(plan2.ActiveStageId == "act3_wind_dancer", $"Expected stage switch to act3_wind_dancer, got {plan2.ActiveStageId}");
            Assert(plan2.Diff.MissingSkills.Contains("wind_dancer", StringComparer.OrdinalIgnoreCase),
                $"plan2.Diff.MissingSkills should include unowned wind_dancer, got [{string.Join(",", plan2.Diff.MissingSkills)}]");
            Assert(plan2.Diff.MissingSupportsBySkill.ContainsKey("lightning_rod"),
                "plan2.Diff.MissingSupportsBySkill should report missing supports for lightning_rod");
            Assert(plan2.Diff.PassiveNodesToAdd.Count > 0, "plan2.Diff.PassiveNodesToAdd should be populated");
            Assert(plan2.Diff.ChangesSincePreviousPlan.Any(c => c.En.Contains("Stage changed", StringComparison.OrdinalIgnoreCase)),
                "ChangesSincePreviousPlan should report stage change");
            Assert(plan2.Diff.ChangesSincePreviousPlan.Any(c => c.En.Contains("Character level", StringComparison.OrdinalIgnoreCase)),
                "ChangesSincePreviousPlan should report level change");
            Assert(plan2.Diff.ChangesSincePreviousPlan.Any(c => c.En.Contains("Voltaic Mark", StringComparison.OrdinalIgnoreCase)),
                $"ChangesSincePreviousPlan should report newly available Voltaic Mark, got: {string.Join(" | ", plan2.Diff.ChangesSincePreviousPlan.Select(c => c.En))}");

            // 3) ExportPlanJson -> ImportPlanJson and ExportCharacterJson -> ImportCharacterJson roundtrip
            var planJson = BuildSerialization.ExportPlanJson(plan2);
            var importedPlan = BuildSerialization.ImportPlanJson(planJson);
            Assert(importedPlan is not null, "ImportPlanJson returned null");
            Assert(importedPlan!.ProfileId == plan2.ProfileId
                && importedPlan.ActiveStageId == plan2.ActiveStageId
                && importedPlan.Level == plan2.Level
                && importedPlan.PlanVersion == plan2.PlanVersion
                && Math.Abs(importedPlan.Stats.EstimatedDps - plan2.Stats.EstimatedDps) < 0.01
                && importedPlan.Diff.ChangesSincePreviousPlan.Count == plan2.Diff.ChangesSincePreviousPlan.Count,
                "Plan JSON roundtrip mismatch");

            var charJson = BuildSerialization.ExportCharacterJson(char2);
            var importedChar = BuildSerialization.ImportCharacterJson(charJson, deadeye);
            Assert(importedChar.Level == char2.Level
                && importedChar.Goal == char2.Goal
                && importedChar.SpiritMax == char2.SpiritMax
                && importedChar.OwnedGems.Count == char2.OwnedGems.Count
                && importedChar.AllocatedPassiveIds.Count == char2.AllocatedPassiveIds.Count
                && importedChar.AllocatedAscendancyIds.Count == char2.AllocatedAscendancyIds.Count,
                "Character JSON roundtrip mismatch");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestBuildEngineMultiClassExtensibility()
    {
        var dir = CreateTempDir();
        try
        {
            var registry = new BuildProfileRegistry(dir);
            var advisor = new BuildAdvisor();

            // 1) Embedded Witch Infernalist profile evaluation
            var witch = registry.GetProfile("witch_infernalist_sample")!;
            var witchChar = SimulatedCharacterFactory.CreateForProfile(witch, level: 12, goal: BuildGoal.Clear);
            var witchPlan = advisor.Evaluate(witch, witchChar);

            Assert(witchPlan.ProfileId == "witch_infernalist_sample", "Witch profileId mismatch");
            Assert(witchPlan.ActiveStageId == "witch_act1_starter", $"Expected witch_act1_starter, got {witchPlan.ActiveStageId}");
            Assert(witchPlan.Stats.EstimatedDps > 0, $"Witch Spell/Fire DPS should be > 0, got {witchPlan.Stats.EstimatedDps}");

            var allWitchGems = witchPlan.AvailableNow.Concat(witchPlan.NextToAcquire).Concat(witchPlan.Deferred)
                .Select(g => g.GemId)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            Assert(allWitchGems.Contains("flame_wall") && allWitchGems.Contains("spark") && allWitchGems.Contains("raging_spirits"),
                $"Witch stage recommendations missing expected gems: [{string.Join(",", allWitchGems)}]");

            // Verify Staff/Wand/Sceptre accepted vs Bow rejected on Witch
            foreach (var validWeapon in new[] { "Staff", "Wand", "Sceptre" })
            {
                var c = witchChar.Clone();
                c.EquippedItems[EquipmentSlot.MainHand].ItemType = validWeapon;
                var stats = StatCalculator.Compute(witch, c);
                var issues = RequirementChecker.CheckEquippedItems(witch, c, stats);
                Assert(!issues.Any(i => i.En.Contains("weapon type", StringComparison.OrdinalIgnoreCase)),
                    $"Witch should accept {validWeapon}, got: {string.Join("; ", issues.Select(i => i.En))}");
            }

            var wrongBowWitch = witchChar.Clone();
            wrongBowWitch.EquippedItems[EquipmentSlot.MainHand].ItemType = "Bow";
            var bowIssues = RequirementChecker.CheckEquippedItems(witch, wrongBowWitch, StatCalculator.Compute(witch, wrongBowWitch));
            Assert(bowIssues.Any(i => i.En.Contains("Bow", StringComparison.OrdinalIgnoreCase)
                && i.En.Contains("Staff/Wand/Sceptre", StringComparison.OrdinalIgnoreCase)),
                $"Witch should reject Bow main hand, got: {string.Join("; ", bowIssues.Select(i => i.En))}");

            // Verify witch_start -> raw_destruction pathing
            var rawDestPath = PassiveTreeEngine.FindShortestPathToTarget(witch, witchChar, "raw_destruction");
            string[] expectedWitchPath = ["witch_int_1", "witch_spell_1", "raw_destruction"];
            Assert(rawDestPath.Verified && rawDestPath.Reachable && rawDestPath.PointCost == 3,
                $"Expected witch raw_destruction path cost 3, got cost={rawDestPath.PointCost}");
            Assert(rawDestPath.NodesToAllocate.SequenceEqual(expectedWitchPath),
                $"Unexpected witch path: [{string.Join(",", rawDestPath.NodesToAllocate)}]");

            // 2) Register brand-new 3rd class JSON profile at runtime and persist to temp dir
            var warriorJson = BuildWarriorTitanProfileJson("warrior_titan_dynamic");
            var registered = registry.RegisterFromJson(warriorJson, persistToDisk: true);
            Assert(registered.Id == "warrior_titan_dynamic", "Failed to register dynamic Warrior profile");
            Assert(File.Exists(Path.Combine(dir, "warrior_titan_dynamic.json")),
                "Dynamic profile JSON must be persisted to disk");

            // Reload fresh registry from tempDir -> loads, validates, evaluates, simulates passives, compares Mace swap
            var reloadedRegistry = new BuildProfileRegistry(dir);
            var warrior = reloadedRegistry.GetProfile("warrior_titan_dynamic");
            Assert(warrior is not null, "Fresh BuildProfileRegistry must reload warrior_titan_dynamic from disk");
            Assert(BuildProfileRegistry.ValidateProfile(warrior!).Count == 0,
                "Reloaded warrior_titan_dynamic must pass ValidateProfile with 0 errors");

            var warriorChar = SimulatedCharacterFactory.CreateForProfile(warrior!, level: 10, goal: BuildGoal.Clear);
            var warriorPlan = advisor.Evaluate(warrior!, warriorChar);
            Assert(warriorPlan.ActiveStageId == "warrior_act1_slam", $"Expected warrior_act1_slam, got {warriorPlan.ActiveStageId}");
            Assert(warriorPlan.Stats.EstimatedDps > 0, "Warrior DPS should be > 0");
            Assert(warriorPlan.AvailableNow.Any(g => g.GemId == "rolling_slam"), "rolling_slam should be available for Warrior");

            var warriorPath = PassiveTreeEngine.FindShortestPathToTarget(warrior!, warriorChar, "crushing_blows");
            Assert(warriorPath.Verified && warriorPath.Reachable
                && warriorPath.NodesToAllocate.SequenceEqual(["warrior_str_1", "crushing_blows"]),
                $"Unexpected warrior path: [{string.Join(",", warriorPath.NodesToAllocate)}]");

            var warriorSim = PassiveTreeEngine.Simulate(warrior!, warriorChar, new PassiveSimulationRequest
            {
                AddNodeIds = ["warrior_str_1", "crushing_blows"]
            });
            Assert(warriorSim.Allowed && warriorSim.AfterStats.EstimatedDps > warriorSim.BeforeStats.EstimatedDps,
                $"Warrior passive sim should succeed and raise DPS ({warriorSim.BeforeStats.EstimatedDps} -> {warriorSim.AfterStats.EstimatedDps})");

            var upgradeMace = new EquipmentItem
            {
                Id = "heavy_titan_mace",
                Name = "Heavy Titan Mace",
                NameZh = "重型泰坦战锤",
                Slot = EquipmentSlot.MainHand,
                ItemType = "Mace",
                ItemLevel = 12,
                RequiredLevel = 8,
                RequiredAttributes = new AttributeSet(15, 0, 0),
                Weapon = new WeaponDamageProfile(42, 78, 0, 0, 1.25, 5.5),
                Stats = new StatBlock { Strength = 12, PhysicalDamagePct = 35, FlatAddedAttackDamage = 14 }
            };
            var maceCmp = EquipmentEvaluator.CompareSwap(warrior!, warriorChar, upgradeMace);
            Assert(maceCmp.Verdict == SwapVerdict.Upgrade && maceCmp.DpsDelta > 0,
                $"Upgrade Mace swap should yield Upgrade with positive DpsDelta, got {maceCmp.Verdict} (delta={maceCmp.DpsDelta:F1})");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestBuildEngineApiServerEndpointsE2E()
    {
        var apiDir = CreateTempDir();
        var buildsDir = Path.Combine(apiDir, "config", "builds");
        Directory.CreateDirectory(buildsDir);
        var port = GetFreeLoopbackPort();
        try
        {
            var settings = RadarSettings.Load(Path.Combine(apiDir, "radar_settings.json"));
            var watched = new WatchedEntities(Path.Combine(apiDir, "watched.json"));
            var pathing = new PathingTargets(Path.Combine(apiDir, "pathing.json"));
            var rules = new AutoRuleEngine(Path.Combine(apiDir, "rules.json"));
            var buildRegistry = new BuildProfileRegistry(buildsDir);

            using var api = new ApiServer(() => RadarState.Empty, watched, settings, pathing, rules,
                scripts: null, port: port, strategy: null, buildRegistry: buildRegistry);
            api.Start();
            using var http = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}") };

            // 1) GET /api/build/profiles
            var profilesJson = http.GetStringAsync("/api/build/profiles").GetAwaiter().GetResult();
            using (var doc = JsonDocument.Parse(profilesJson))
            {
                var ids = doc.RootElement.EnumerateArray()
                    .Select(e => e.GetProperty("id").GetString() ?? "")
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                Assert(ids.Contains("deadeye_leveling") && ids.Contains("witch_infernalist_sample"),
                    $"GET /api/build/profiles missing embedded profiles: {profilesJson}");
            }

            // 2) GET /api/build/profile?id=deadeye_leveling
            var profileJson = http.GetStringAsync("/api/build/profile?id=deadeye_leveling").GetAwaiter().GetResult();
            using (var doc = JsonDocument.Parse(profileJson))
            {
                var r = doc.RootElement;
                Assert(r.GetProperty("id").GetString() == "deadeye_leveling", "GET /api/build/profile id mismatch");
                Assert(r.GetProperty("gems").GetArrayLength() == 15,
                    $"Expected 15 gems in deadeye_leveling, got {r.GetProperty("gems").GetArrayLength()}");
                Assert(r.GetProperty("stages").GetArrayLength() == 7,
                    $"Expected 7 stages in deadeye_leveling, got {r.GetProperty("stages").GetArrayLength()}");
            }

            // 3) GET /api/build/demo-character?profileId=deadeye_leveling&scenario=act1_starter
            var demoCharJson = http.GetStringAsync("/api/build/demo-character?profileId=deadeye_leveling&scenario=act1_starter")
                .GetAwaiter().GetResult();
            using (var doc = JsonDocument.Parse(demoCharJson))
            {
                var r = doc.RootElement;
                Assert(r.GetProperty("level").GetInt32() == 5, "Demo act1_starter expected level 5");
                Assert(r.GetProperty("profileId").GetString() == "deadeye_leveling", "Demo act1_starter profileId mismatch");
            }

            // 4) POST /api/build/evaluate
            var evalPayload = "{\"profileId\":\"deadeye_leveling\",\"character\":" + demoCharJson + "}";
            var evalResp = http.PostAsync("/api/build/evaluate",
                new StringContent(evalPayload, Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Assert(evalResp.IsSuccessStatusCode, $"POST /api/build/evaluate failed: {(int)evalResp.StatusCode}");
            var evalBody = evalResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            using (var doc = JsonDocument.Parse(evalBody))
            {
                var r = doc.RootElement;
                Assert(r.GetProperty("activeStageId").GetString() == "act1_core",
                    $"Expected activeStageId=act1_core, got {r.GetProperty("activeStageId").GetString()}");
                Assert(r.GetProperty("availableNow").GetArrayLength() > 0, "availableNow should be non-empty");
                Assert(r.TryGetProperty("nextToAcquire", out var nta) && nta.ValueKind == JsonValueKind.Array,
                    "nextToAcquire array missing");
                Assert(r.TryGetProperty("diff", out var diffEl) && diffEl.ValueKind == JsonValueKind.Object,
                    "diff object missing");
                Assert(r.GetProperty("stats").GetProperty("estimatedDps").GetDouble() > 0,
                    "stats.estimatedDps should be > 0");
            }

            // 5) POST /api/build/passive/simulate (safe leaf allowed=true, bridge node allowed=false)
            var safeSimPayload = "{\"profileId\":\"deadeye_leveling\",\"character\":" + demoCharJson + ",\"request\":{\"removeNodeIds\":[\"early_proj_leaf\"]}}";
            var safeSimResp = http.PostAsync("/api/build/passive/simulate",
                new StringContent(safeSimPayload, Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Assert(safeSimResp.IsSuccessStatusCode, $"POST /api/build/passive/simulate (safe) failed: {(int)safeSimResp.StatusCode}");
            using (var doc = JsonDocument.Parse(safeSimResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()))
            {
                var r = doc.RootElement;
                Assert(r.GetProperty("allowed").GetBoolean(), "Safe leaf respec via HTTP should return allowed=true");
                Assert(r.GetProperty("orphanedNodeIds").GetArrayLength() == 0, "Safe leaf respec should have 0 orphans");
            }

            var bridgeSimPayload = "{\"profileId\":\"deadeye_leveling\",\"character\":" + demoCharJson + ",\"request\":{\"removeNodeIds\":[\"start_proj_1\"]}}";
            var bridgeSimResp = http.PostAsync("/api/build/passive/simulate",
                new StringContent(bridgeSimPayload, Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Assert(bridgeSimResp.IsSuccessStatusCode, $"POST /api/build/passive/simulate (bridge) failed: {(int)bridgeSimResp.StatusCode}");
            using (var doc = JsonDocument.Parse(bridgeSimResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()))
            {
                var r = doc.RootElement;
                Assert(!r.GetProperty("allowed").GetBoolean(), "Bridge node respec via HTTP should return allowed=false");
                Assert(r.GetProperty("orphanedNodeIds").GetArrayLength() > 0, "Bridge node respec should report orphanedNodeIds");
            }

            // 6) POST /api/build/equipment/compare (bow upgrade -> verdict="Upgrade", dpsDelta > 0)
            var candidateBowJson = """
            {
              "id": "http_upgrade_bow",
              "name": "Act 1 Storm Shortbow",
              "nameZh": "第一章风暴短弓",
              "slot": "MainHand",
              "itemType": "Bow",
              "itemLevel": 6,
              "requiredLevel": 4,
              "requiredAttributes": { "strength": 0, "dexterity": 14, "intelligence": 0 },
              "weapon": { "physMin": 22, "physMax": 42, "elemMin": 10, "elemMax": 20, "attacksPerSecond": 1.4, "critChancePct": 6.0 },
              "stats": { "dexterity": 8, "flatAddedAttackDamage": 8, "attackSpeedPct": 12, "lightningDamagePct": 20 }
            }
            """;
            var cmpPayload = "{\"profileId\":\"deadeye_leveling\",\"character\":" + demoCharJson + ",\"candidate\":" + candidateBowJson + "}";
            var cmpResp = http.PostAsync("/api/build/equipment/compare",
                new StringContent(cmpPayload, Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Assert(cmpResp.IsSuccessStatusCode, $"POST /api/build/equipment/compare failed: {(int)cmpResp.StatusCode}");
            using (var doc = JsonDocument.Parse(cmpResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()))
            {
                var r = doc.RootElement;
                Assert(r.GetProperty("verdict").GetString() == "Upgrade",
                    $"Expected verdict='Upgrade', got '{r.GetProperty("verdict").GetString()}'");
                Assert(r.GetProperty("dpsDelta").GetDouble() > 0, "Expected dpsDelta > 0");
            }

            // 7) POST /api/build/import with legacy deadeye-plan.json
            var legacyImportJson = """
            {
              "version": "POE2 1.0",
              "build": "Ranger Deadeye Lightning Arrow",
              "state": {
                "level": 24,
                "points": 3,
                "spirit": 1,
                "goal": "首领",
                "skills": ["闪电箭矢","引雷针","弹幕","闪电之捷"],
                "tree": ["Primal Sundering","Harness the Elements"],
                "asc": ["Projectile Proximity Specialisation · Point Blank"]
              }
            }
            """;
            var importResp = http.PostAsync("/api/build/import?profileId=deadeye_leveling",
                new StringContent(legacyImportJson, Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Assert(importResp.IsSuccessStatusCode, $"POST /api/build/import failed: {(int)importResp.StatusCode}");
            using (var doc = JsonDocument.Parse(importResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()))
            {
                var r = doc.RootElement;
                Assert(r.GetProperty("ok").GetBoolean(), "POST /api/build/import expected ok=true");
                Assert(r.GetProperty("character").GetProperty("level").GetInt32() == 24, "Imported character level mismatch");
                Assert(r.GetProperty("character").GetProperty("goal").GetString() == "Boss", "Imported character goal mismatch");
                Assert(r.GetProperty("plan").GetProperty("activeStageId").GetString() == "act2_mark", "Imported plan stage mismatch");
            }

            // 8) POST /api/build/profile?persist=true -> register custom JSON build profile & verify in GET /api/build/profiles
            var customProfileJson = BuildWarriorTitanProfileJson("warrior_titan_http");
            var regResp = http.PostAsync("/api/build/profile?persist=true",
                new StringContent(customProfileJson, Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Assert(regResp.IsSuccessStatusCode, $"POST /api/build/profile failed: {(int)regResp.StatusCode}");
            using (var doc = JsonDocument.Parse(regResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()))
            {
                var r = doc.RootElement;
                Assert(r.GetProperty("ok").GetBoolean(), "POST /api/build/profile expected ok=true");
                Assert(r.GetProperty("id").GetString() == "warrior_titan_http", "POST /api/build/profile id mismatch");
            }
            Assert(File.Exists(Path.Combine(buildsDir, "warrior_titan_http.json")),
                "POST /api/build/profile?persist=true must persist profile JSON to disk");

            var profilesAfterJson = http.GetStringAsync("/api/build/profiles").GetAwaiter().GetResult();
            using (var doc = JsonDocument.Parse(profilesAfterJson))
            {
                var idsAfter = doc.RootElement.EnumerateArray()
                    .Select(e => e.GetProperty("id").GetString() ?? "")
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                Assert(idsAfter.Contains("warrior_titan_http"),
                    $"Newly registered warrior_titan_http not returned by GET /api/build/profiles: {profilesAfterJson}");
            }
        }
        finally { Directory.Delete(apiDir, true); }
    }

    private static void TestPassiveTreeParseCoordsAndVersionCache()
    {
        var dir = CreateTempDir();
        try
        {
            var repo = new PassiveTreeRepository(dir);
            var versions = repo.ListVersions();
            Assert(versions.Any(v => v.Version == "1.0.0"), "Embedded PassiveTree version 1.0.0 missing");

            var tree = repo.GetTree("1.0.0");
            Assert(tree.VersionInfo.Version == "1.0.0", $"Expected version 1.0.0, got {tree.VersionInfo.Version}");
            Assert(tree.Nodes.Count == 5593, $"Expected 5593 nodes in 1.0.0 tree, got {tree.Nodes.Count}");
            Assert(tree.Groups.Count == 2046, $"Expected 2046 groups in 1.0.0 tree, got {tree.Groups.Count}");
            Assert(tree.Connections.Count == 6585, $"Expected 6585 connections in 1.0.0 tree, got {tree.Connections.Count}");
            Assert(tree.MaxCoordDeltaPx < 0.15, $"MaxCoordDeltaPx must be < 0.15px, got {tree.MaxCoordDeltaPx:F4}px");

            var curvedConnections = tree.Connections.Where(c => c.IsCurved).ToList();
            Assert(curvedConnections.Count > 0, "Expected curved orbit connections > 0");
            Assert(curvedConnections.All(c => c.ArcRadius > 0 && double.IsFinite(c.ArcCenterX) && double.IsFinite(c.ArcCenterY)),
                "Curved connections must have valid finite arc geometry");

            // Verify all 12 Deadeye leveling notables (9 normal + 3 ascendancy)
            string[] deadeyeNotableIds =
            [
                "50884", "12611", "31433", "43082", "28044", "60764", "35987", "44566", "9020",
                "42416", "12033", "30"
            ];
            foreach (var id in deadeyeNotableIds)
            {
                var node = tree.GetNode(id);
                Assert(node is not null, $"Deadeye notable '{id}' missing from 1.0.0 tree");
                Assert(double.IsFinite(node!.X) && double.IsFinite(node.Y), $"Node '{id}' has non-finite coordinates");
            }

            // Bilingual search (English & Chinese)
            Assert(tree.FindNodesByName("Feathered Fletching").Any(n => n.Id == "60764"), "EN search 'Feathered Fletching' failed");
            Assert(tree.FindNodesByName("羽箭制羽").Any(n => n.Id == "60764"), "ZH search '羽箭制羽' failed");
            Assert(tree.FindNodesByName("Lightning Rod").Any(n => n.Id == "44566"), "EN search 'Lightning Rod' failed");
            Assert(tree.FindNodesByName("引雷针").Any(n => n.Id == "44566"), "ZH search '引雷针' failed");
            Assert(tree.FindNodesByName("聚风").Any(n => n.Id == "30"), "ZH search '聚风' failed");

            // External versioned cache registration + disk persistence + fresh repository reload
            const string minimalExternalJson = """
            {
              "tree": "TestCustom",
              "min_x": -500,
              "max_x": 500,
              "min_y": -500,
              "max_y": 500,
              "classes": [
                {
                  "name": "Ranger",
                  "base_str": 7,
                  "base_dex": 15,
                  "base_int": 7,
                  "ascendancies": []
                }
              ],
              "groups": {
                "1": { "x": 0, "y": 0, "orbits": [0, 1], "nodes": ["10", "11"] }
              },
              "nodes": {
                "root": { "name": "Root", "out": ["10"], "in": [] },
                "10": { "skill": 10, "name": "RANGER", "classStartIndex": 0, "group": 1, "orbit": 0, "orbitIndex": 0, "out": ["11"], "in": ["root"] },
                "11": { "skill": 11, "name": "Test Notable", "isNotable": true, "stats": ["+15 to Dexterity"], "group": 1, "orbit": 1, "orbitIndex": 0, "out": [], "in": ["10"] }
              }
            }
            """;
            var extTree = repo.RegisterExternalVersion("1.0.1-test", minimalExternalJson, persistToDisk: true);
            Assert(extTree.VersionInfo.Version == "1.0.1-test" && extTree.VersionInfo.IsExternal,
                "External version metadata mismatch");
            Assert(File.Exists(Path.Combine(dir, "1.0.1-test", "data.json.gz")), "External data.json.gz not persisted");
            Assert(File.Exists(Path.Combine(dir, "1.0.1-test", "manifest.json")), "External manifest.json not persisted");

            var reloadedRepo = new PassiveTreeRepository(dir);
            var reloadedVersions = reloadedRepo.ListVersions();
            Assert(reloadedVersions.Any(v => v.Version == "1.0.0" && !v.IsExternal), "Reloaded repo missing embedded 1.0.0");
            Assert(reloadedVersions.Any(v => v.Version == "1.0.1-test" && v.IsExternal), "Reloaded repo missing external 1.0.1-test");
            var reloadedExt = reloadedRepo.GetTree("1.0.1-test");
            Assert(reloadedExt.GetNode("11")?.Name == "Test Notable", "Reloaded external tree node lookup failed");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestPassiveTreeSimulatorWeaponSetsAndUndoRedo()
    {
        var dir = CreateTempDir();
        try
        {
            var repo = new PassiveTreeRepository(dir);
            var tree = repo.GetTree("1.0.0");

            // 1. Default Ranger build + BFS shortest path + Allocate
            var baseBuild = PassiveTreeSimulator.CreateDefaultBuild(tree, classIndex: 2, ascendancyId: "Ranger1");
            Assert(PassiveTreeSimulator.ValidateConnectivity(tree, baseBuild).Valid, "Default build must be valid");

            var pathPreview = PassiveTreeSimulator.FindShortestPath(tree, baseBuild, "60764", TreeAllocationLayer.Main);
            Assert(pathPreview.Reachable && pathPreview.NodesToAllocate.Count >= 3 && pathPreview.PointCost >= 3,
                $"Expected reachable path >= 3 nodes to Feathered Fletching (60764), got count={pathPreview.NodesToAllocate.Count}");
            Assert(pathPreview.NodesToAllocate[^1] == "60764", "Shortest path must end at target node 60764");

            var allocRes = PassiveTreeSimulator.Allocate(tree, baseBuild, "60764", TreeAllocationLayer.Main, "Dexterity");
            Assert(allocRes.Success && allocRes.AddedNodeIds.Count == pathPreview.NodesToAllocate.Count,
                $"Allocate 60764 failed: {allocRes.Error}");
            var allocatedBuild = allocRes.Build;
            Assert(PassiveTreeSimulator.ValidateConnectivity(tree, allocatedBuild).Valid, "Allocated build must be valid");

            // 2. Articulation-point refuse (cascade=false) vs cascade refund (cascade=true)
            var midNodeId = pathPreview.NodesToAllocate[pathPreview.NodesToAllocate.Count / 2];
            var refuseRes = PassiveTreeSimulator.Deallocate(tree, allocatedBuild, midNodeId, cascade: false);
            Assert(!refuseRes.Success && refuseRes.DependentOrphanIds.Count > 0,
                $"Removing articulation point '{midNodeId}' without cascade must be refused with orphans");

            var cascadeRes = PassiveTreeSimulator.Deallocate(tree, allocatedBuild, midNodeId, cascade: true);
            Assert(cascadeRes.Success && cascadeRes.RemovedNodeIds.Contains(midNodeId) && cascadeRes.DependentOrphanIds.Count > 0,
                $"Cascade deallocate of '{midNodeId}' failed: {cascadeRes.Error}");
            Assert(PassiveTreeSimulator.ValidateConnectivity(tree, cascadeRes.Build).Valid,
                "Build after cascade deallocate must remain connected and valid");

            // 3. Attribute choice switching
            var attrNodeId = allocatedBuild.AllocatedNodeIds.FirstOrDefault(id => tree.GetNode(id)?.IsGenericAttribute == true);
            Assert(attrNodeId is not null, "Expected at least one generic attribute node along path to 60764");
            var attrInt = PassiveTreeSimulator.SetAttributeChoice(tree, allocatedBuild, attrNodeId!, "Intelligence");
            Assert(attrInt.Success && attrInt.Build.AttributeChoices[attrNodeId!] == "Intelligence", "SetAttributeChoice Intelligence failed");
            var attrStrZh = PassiveTreeSimulator.SetAttributeChoice(tree, attrInt.Build, attrNodeId!, "力量");
            Assert(attrStrZh.Success && attrStrZh.Build.AttributeChoices[attrNodeId!] == "Strength", "SetAttributeChoice 力量 failed");
            var attrBad = PassiveTreeSimulator.SetAttributeChoice(tree, attrStrZh.Build, attrNodeId!, "Luck");
            Assert(!attrBad.Success, "Invalid attribute name must fail");

            // 4. Weapon Sets I & II disjoint rules, promotion to Main, and Keystone/JewelSocket rejection
            var mainSet = new HashSet<string>(allocatedBuild.AllocatedNodeIds, StringComparer.Ordinal);
            var eligibleAdjacent = allocatedBuild.AllocatedNodeIds
                .SelectMany(id => tree.GetNode(id)?.NeighborIds ?? [])
                .Distinct(StringComparer.Ordinal)
                .Where(nid =>
                {
                    if (mainSet.Contains(nid)) return false;
                    var n = tree.GetNode(nid);
                    return n is not null && !n.IsAscendancyNode && !n.IsKeystone && !n.IsJewelSocket && !n.IsClassStart && n.Kind != TreeNodeKind.Root;
                })
                .ToList();
            Assert(eligibleAdjacent.Count >= 2, $"Need >= 2 eligible adjacent normal nodes for Weapon Set test, found {eligibleAdjacent.Count}");

            var ws1NodeA = eligibleAdjacent[0];
            var ws2NodeB = eligibleAdjacent[1];

            var ws1Res = PassiveTreeSimulator.Allocate(tree, allocatedBuild, ws1NodeA, TreeAllocationLayer.WeaponSet1);
            Assert(ws1Res.Success && ws1Res.Build.WeaponSet1NodeIds.Contains(ws1NodeA), $"WeaponSet1 allocate failed: {ws1Res.Error}");

            // Allocate a second hop in WeaponSet1 (not adjacent to Main) to test disjoint rejection when targeting Set2
            var ws1Hop2 = tree.GetNode(ws1NodeA)!.NeighborIds
                .FirstOrDefault(nid =>
                {
                    if (mainSet.Contains(nid) || nid == ws1NodeA || nid == ws2NodeB) return false;
                    var n = tree.GetNode(nid);
                    if (n is null || n.IsAscendancyNode || n.IsKeystone || n.IsJewelSocket || n.IsClassStart || n.Kind == TreeNodeKind.Root)
                        return false;
                    return !n.NeighborIds.Any(nb => mainSet.Contains(nb));
                });

            var wsBuild = ws1Res.Build;
            if (ws1Hop2 is not null)
            {
                var ws1Hop2Res = PassiveTreeSimulator.Allocate(tree, wsBuild, ws1Hop2, TreeAllocationLayer.WeaponSet1);
                Assert(ws1Hop2Res.Success && ws1Hop2Res.Build.WeaponSet1NodeIds.Contains(ws1Hop2), "WS1 hop2 allocate failed");
                wsBuild = ws1Hop2Res.Build;

                // Non-adjacent WS1 node cannot be directly allocated in WS2
                var disjointReject = PassiveTreeSimulator.Allocate(tree, wsBuild, ws1Hop2, TreeAllocationLayer.WeaponSet2);
                Assert(!disjointReject.Success, "Non-adjacent WS1 node must be rejected when allocated directly in WS2");
            }

            var ws2Res = PassiveTreeSimulator.Allocate(tree, wsBuild, ws2NodeB, TreeAllocationLayer.WeaponSet2);
            Assert(ws2Res.Success && ws2Res.Build.WeaponSet2NodeIds.Contains(ws2NodeB), $"WeaponSet2 allocate failed: {ws2Res.Error}");
            wsBuild = ws2Res.Build;

            var wsPts = PassiveTreeSimulator.ComputePointUsage(tree, wsBuild);
            Assert(wsPts.WeaponSet1Used >= 1 && wsPts.WeaponSet2Used >= 1, "Both Weapon Sets should show used points");
            Assert(wsPts.TotalNormalBudgetUsed == wsPts.NormalMainUsed + Math.Max(wsPts.WeaponSet1Used, wsPts.WeaponSet2Used),
                "Normal budget must count Main + max(Set1, Set2)");
            Assert(PassiveTreeSimulator.ValidateConnectivity(tree, wsBuild).Valid, "Weapon set build must pass connectivity validation");

            // Promotion: ws1NodeA is in WeaponSet1 AND adjacent to Main -> allocating it in WeaponSet2 promotes it to Main
            var promoRes = PassiveTreeSimulator.Allocate(tree, wsBuild, ws1NodeA, TreeAllocationLayer.WeaponSet2);
            Assert(promoRes.Success, $"WeaponSet promotion failed: {promoRes.Error}");
            Assert(promoRes.Build.AllocatedNodeIds.Contains(ws1NodeA)
                && !promoRes.Build.WeaponSet1NodeIds.Contains(ws1NodeA)
                && !promoRes.Build.WeaponSet2NodeIds.Contains(ws1NodeA),
                "Promoted node must move cleanly from WeaponSet1 to Main");
            Assert(PassiveTreeSimulator.ValidateConnectivity(tree, promoRes.Build).Valid, "Promoted build must remain valid");

            // Keystone & JewelSocket rejection in Weapon Sets
            var keystone = tree.Nodes.Values.First(n => n.IsKeystone);
            var jewel = tree.Nodes.Values.First(n => n.IsJewelSocket);
            Assert(!PassiveTreeSimulator.Allocate(tree, wsBuild, keystone.Id, TreeAllocationLayer.WeaponSet1).Success,
                "Keystone must be rejected in WeaponSet1");
            Assert(!PassiveTreeSimulator.Allocate(tree, wsBuild, jewel.Id, TreeAllocationLayer.WeaponSet2).Success,
                "JewelSocket must be rejected in WeaponSet2");

            // 5. PassiveTreeHistorySession Undo / Redo
            var session = new PassiveTreeHistorySession(tree, baseBuild);
            Assert(!session.CanUndo && !session.CanRedo, "Fresh history session must have empty undo/redo");
            Assert(session.Allocate("60764", TreeAllocationLayer.Main, "Dexterity").Success, "Session allocate 60764 failed");
            Assert(session.SetAttributeChoice(attrNodeId!, "Intelligence").Success, "Session set attribute failed");
            Assert(session.CanUndo && session.UndoCount == 2 && !session.CanRedo, "Expected 2 undo entries");

            var afterUndo1 = session.Undo();
            Assert(afterUndo1 is not null && afterUndo1.AttributeChoices[attrNodeId!] == "Dexterity", "First undo should revert attribute choice");
            var afterUndo2 = session.Undo();
            Assert(afterUndo2 is not null && afterUndo2.AllocatedNodeIds.Count == baseBuild.AllocatedNodeIds.Count,
                "Second undo should restore base build");
            Assert(!session.CanUndo && session.CanRedo && session.RedoCount == 2, "Expected 2 redo entries after full undo");

            var afterRedo1 = session.Redo();
            Assert(afterRedo1 is not null && afterRedo1.AllocatedNodeIds.Contains("60764"), "First redo should restore 60764");
            Assert(session.SetAttributeChoice(attrNodeId!, "Strength").Success, "New mutation should succeed");
            Assert(!session.CanRedo, "New mutation must clear redo stack");

            // 6. POE2TREE1: Share Code + JSON roundtrip
            var shareCode = PassiveTreeSerializer.ExportShareCode(wsBuild);
            Assert(shareCode.StartsWith(PassiveTreeSerializer.ShareCodePrefix, StringComparison.Ordinal),
                "Share code must start with POE2TREE1:");
            var fromCode = PassiveTreeSerializer.ImportShareCode(shareCode);
            Assert(fromCode.ClassIndex == wsBuild.ClassIndex
                && fromCode.AscendancyId == wsBuild.AscendancyId
                && fromCode.AllocatedNodeIds.SequenceEqual(wsBuild.AllocatedNodeIds)
                && fromCode.WeaponSet1NodeIds.SequenceEqual(wsBuild.WeaponSet1NodeIds)
                && fromCode.WeaponSet2NodeIds.SequenceEqual(wsBuild.WeaponSet2NodeIds)
                && fromCode.AttributeChoices.Count == wsBuild.AttributeChoices.Count,
                "Share code roundtrip mismatch");

            var json = PassiveTreeSerializer.ExportJson(wsBuild);
            var fromJson = PassiveTreeSerializer.ImportJson(json);
            Assert(fromJson.AllocatedNodeIds.SequenceEqual(wsBuild.AllocatedNodeIds)
                && fromJson.WeaponSet1NodeIds.SequenceEqual(wsBuild.WeaponSet1NodeIds)
                && fromJson.WeaponSet2NodeIds.SequenceEqual(wsBuild.WeaponSet2NodeIds),
                "JSON roundtrip mismatch");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestPassiveTreeStatsDeadeyePresetCompareAndPlan()
    {
        var dir = CreateTempDir();
        try
        {
            var repo = new PassiveTreeRepository(dir);
            var tree = repo.GetTree("1.0.0");

            var preset = PassiveTreeSimulator.CreateDeadeyeLevelingPreset(tree);
            var validation = PassiveTreeSimulator.ValidateConnectivity(tree, preset);
            Assert(validation.Valid, $"Deadeye preset validation failed: {string.Join("; ", validation.Errors)}");

            string[] deadeyeNotableIds =
            [
                "50884", "12611", "31433", "43082", "28044", "60764", "35987", "44566", "9020",
                "42416", "12033", "30"
            ];
            foreach (var id in deadeyeNotableIds)
                Assert(preset.AllocatedNodeIds.Contains(id, StringComparer.Ordinal), $"Deadeye preset missing notable '{id}'");

            Assert(preset.VariantChoices.TryGetValue("42416", out var variant) && variant == 1,
                "Deadeye preset must select VariantChoices['42416'] == 1 (Point Blank)");

            var report = PassiveTreeStatAggregator.Evaluate(tree, preset);
            Assert(report.Validation.Valid, "Preset stat report validation must be true");
            Assert(report.Points.NormalMainUsed > 0 && report.Points.AscendancyUsed == 6,
                $"Expected Deadeye preset ascendancyUsed=6 and normalMainUsed>0, got normal={report.Points.NormalMainUsed}, asc={report.Points.AscendancyUsed}");
            Assert(report.Main.AggregatedStats.Count >= 5 && report.Main.TotalDexterity > 0,
                "Deadeye preset should aggregate multiple stats and positive Dexterity");
            Assert(report.UnimplementedMechanics.Count > 0,
                "Deadeye preset must report non-empty UnimplementedMechanics for conditional/distance/Tailwind effects");
            Assert(!string.IsNullOrWhiteSpace(report.DpsPolicyEn)
                && report.DpsPolicyEn.Contains("DPS", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(report.DpsPolicyZh)
                && report.DpsPolicyZh.Contains("DPS", StringComparison.OrdinalIgnoreCase),
                "Explicit No-Fake-DPS policy (EN & ZH) must be present");

            // CompareBuilds: base Ranger vs Deadeye preset
            var baseBuild = PassiveTreeSimulator.CreateDefaultBuild(tree, classIndex: 2, ascendancyId: "Ranger1");
            var comparison = PassiveTreeSimulator.CompareBuilds(tree, baseBuild, preset);
            Assert(comparison.AddedMainNodeIds.Count >= 40 && comparison.RemovedMainNodeIds.Count == 0,
                $"Unexpected CompareBuilds diff: +{comparison.AddedMainNodeIds.Count}/-{comparison.RemovedMainNodeIds.Count}");
            Assert(comparison.MainStatDeltas.Count >= 5,
                $"Expected >= 5 stat deltas in CompareBuilds, got {comparison.MainStatDeltas.Count}");

            // PlanCandidateNodes: greedy multi-target planner
            string[] candidates = ["50884", "60764", "44566", "42416"];
            var plan = PassiveTreeSimulator.PlanCandidateNodes(tree, baseBuild, candidates);
            Assert(plan.IndividualCandidates.Count == 4, "Expected 4 individual candidate plans");
            Assert(plan.IndividualCandidates.All(c => c.Reachable), "All 4 Deadeye candidates must be reachable");
            Assert(plan.UnreachableCandidateIds.Count == 0, "Expected 0 unreachable candidates");
            Assert(plan.CombinedOrderedNodesToAllocate.Count > 0 && plan.CombinedTotalPointCost > 0,
                "Combined plan must allocate nodes with positive cost");
            var sumIndividual = plan.IndividualCandidates.Sum(c => c.PointCost);
            Assert(plan.CombinedTotalPointCost <= sumIndividual,
                $"Greedy combined cost ({plan.CombinedTotalPointCost}) should be <= sum of individual costs ({sumIndividual})");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestPassiveTreeBenchmarkAndApiServerE2E()
    {
        var apiDir = CreateTempDir();
        var treeDir = Path.Combine(apiDir, "config", "passive-tree");
        Directory.CreateDirectory(treeDir);
        var port = GetFreeLoopbackPort();
        try
        {
            // 1. Performance benchmarks: cold parse, warm cache hit, 100x BFS
            var coldRepo = new PassiveTreeRepository(treeDir);
            var coldSw = Stopwatch.StartNew();
            var tree = coldRepo.GetTree("1.0.0");
            coldSw.Stop();

            var warmSw = Stopwatch.StartNew();
            var warmTree = coldRepo.GetTree("1.0.0");
            warmSw.Stop();
            Assert(ReferenceEquals(tree, warmTree), "Warm GetTree should return cached instance");

            var baseBuild = PassiveTreeSimulator.CreateDefaultBuild(tree, classIndex: 2, ascendancyId: "Ranger1");
            var bfsTargets = tree.Nodes.Values
                .Where(n => n.IsNotable && !n.IsAscendancyNode && !n.IsBlighted && n.NeighborIds.Count > 0)
                .Take(100)
                .Select(n => n.Id)
                .ToList();
            Assert(bfsTargets.Count == 100, $"Expected 100 notable targets for BFS benchmark, got {bfsTargets.Count}");

            var bfsSw = Stopwatch.StartNew();
            int reachableCount = 0;
            foreach (var targetId in bfsTargets)
            {
                if (PassiveTreeSimulator.FindShortestPath(tree, baseBuild, targetId).Reachable)
                    reachableCount++;
            }
            bfsSw.Stop();
            Assert(reachableCount == 100, $"All 100 normal notables should be reachable, got {reachableCount}");
            Assert(coldSw.ElapsedMilliseconds < 5000, $"Cold parse too slow: {coldSw.ElapsedMilliseconds}ms");
            Assert(warmSw.ElapsedMilliseconds < 50, $"Warm cache lookup too slow: {warmSw.ElapsedMilliseconds}ms");
            Assert(bfsSw.ElapsedMilliseconds < 3000, $"100x BFS too slow: {bfsSw.ElapsedMilliseconds}ms");
            Console.WriteLine($"    [Bench] PassiveTree cold={coldSw.ElapsedMilliseconds}ms, warm={warmSw.ElapsedMilliseconds}ms, 100xBFS={bfsSw.ElapsedMilliseconds}ms ({bfsSw.Elapsed.TotalMilliseconds / 100.0:F2}ms/op)");

            // 2. ApiServer /passive-tree + /assets/pixi.min.js + /api/tree/* HTTP E2E
            var settings = RadarSettings.Load(Path.Combine(apiDir, "radar_settings.json"));
            var watched = new WatchedEntities(Path.Combine(apiDir, "watched.json"));
            var pathing = new PathingTargets(Path.Combine(apiDir, "pathing.json"));
            var rules = new AutoRuleEngine(Path.Combine(apiDir, "rules.json"));
            var buildRegistry = new BuildProfileRegistry(Path.Combine(apiDir, "config", "builds"));

            using var api = new ApiServer(() => RadarState.Empty, watched, settings, pathing, rules,
                scripts: null, port: port, strategy: null, buildRegistry: buildRegistry, treeRepository: coldRepo);
            api.Start();

            using var rawHandler = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.None };
            using var http = new HttpClient(rawHandler) { BaseAddress = new Uri($"http://localhost:{port}") };

            // GET /passive-tree
            var htmlResp = http.GetAsync("/passive-tree").GetAwaiter().GetResult();
            Assert(htmlResp.IsSuccessStatusCode, $"GET /passive-tree failed: {(int)htmlResp.StatusCode}");
            var html = htmlResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            Assert(html.Contains("/assets/pixi.min.js", StringComparison.OrdinalIgnoreCase)
                && html.Contains("/api/tree/data", StringComparison.OrdinalIgnoreCase),
                "GET /passive-tree HTML missing expected PixiJS or API hooks");

            // GET /assets/pixi.min.js
            var pixiResp = http.GetAsync("/assets/pixi.min.js").GetAwaiter().GetResult();
            Assert(pixiResp.IsSuccessStatusCode, $"GET /assets/pixi.min.js failed: {(int)pixiResp.StatusCode}");
            var pixiBytes = pixiResp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
            Assert(pixiBytes.Length > 50_000, $"pixi.min.js unexpectedly small: {pixiBytes.Length} bytes");

            // GET /api/tree/versions
            var verJson = http.GetStringAsync("/api/tree/versions").GetAwaiter().GetResult();
            using (var doc = JsonDocument.Parse(verJson))
            {
                Assert(doc.RootElement.GetProperty("defaultVersion").GetString() == "1.0.0", "defaultVersion mismatch");
                Assert(doc.RootElement.GetProperty("versions").GetArrayLength() >= 1, "versions array empty");
            }

            // GET /api/tree/data with gzip
            using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/tree/data?version=1.0.0"))
            {
                req.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));
                var dataResp = http.SendAsync(req).GetAwaiter().GetResult();
                Assert(dataResp.IsSuccessStatusCode, $"GET /api/tree/data failed: {(int)dataResp.StatusCode}");
                Assert(dataResp.Content.Headers.ContentEncoding.Contains("gzip", StringComparer.OrdinalIgnoreCase),
                    "GET /api/tree/data must honor Accept-Encoding: gzip");
                var gzBytes = dataResp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                using var ms = new MemoryStream(gzBytes);
                using var gz = new GZipStream(ms, CompressionMode.Decompress);
                using var doc = JsonDocument.Parse(gz);
                Assert(doc.RootElement.GetProperty("nodes").GetArrayLength() == 5592,
                    $"Expected 5592 non-root nodes from /api/tree/data, got {doc.RootElement.GetProperty("nodes").GetArrayLength()}");
                Assert(doc.RootElement.GetProperty("connections").GetArrayLength() == 6585,
                    $"Expected 6585 connections from /api/tree/data, got {doc.RootElement.GetProperty("connections").GetArrayLength()}");
            }

            // GET /api/tree/preset
            var presetJson = http.GetStringAsync("/api/tree/preset?id=deadeye_leveling").GetAwaiter().GetResult();
            string presetBuildJson;
            int presetAllocCount;
            using (var doc = JsonDocument.Parse(presetJson))
            {
                var r = doc.RootElement;
                Assert(r.GetProperty("ok").GetBoolean(), "GET /api/tree/preset ok must be true");
                Assert(r.GetProperty("report").GetProperty("validation").GetProperty("valid").GetBoolean(),
                    "GET /api/tree/preset validation must be true");
                presetBuildJson = r.GetProperty("build").GetRawText();
                presetAllocCount = r.GetProperty("build").GetProperty("allocatedNodeIds").GetArrayLength();
            }

            var baseBuildJson = PassiveTreeSerializer.ExportJson(baseBuild, indented: false);

            // POST /api/tree/path
            var pathResp = http.PostAsync("/api/tree/path",
                new StringContent($"{{\"version\":\"1.0.0\",\"build\":{baseBuildJson},\"targetNodeId\":\"60764\",\"layer\":\"Main\"}}",
                    Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Assert(pathResp.IsSuccessStatusCode, $"POST /api/tree/path failed: {(int)pathResp.StatusCode}");
            using (var doc = JsonDocument.Parse(pathResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()))
            {
                Assert(doc.RootElement.GetProperty("reachable").GetBoolean(), "POST /api/tree/path reachable must be true");
                Assert(doc.RootElement.GetProperty("pointCost").GetInt32() > 0, "POST /api/tree/path pointCost must be > 0");
            }

            // POST /api/tree/allocate
            var allocResp = http.PostAsync("/api/tree/allocate",
                new StringContent($"{{\"version\":\"1.0.0\",\"build\":{baseBuildJson},\"targetNodeId\":\"60764\",\"layer\":\"Main\",\"defaultAttribute\":\"Dexterity\"}}",
                    Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Assert(allocResp.IsSuccessStatusCode, $"POST /api/tree/allocate failed: {(int)allocResp.StatusCode}");
            string allocatedBuildJson;
            using (var doc = JsonDocument.Parse(allocResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()))
            {
                Assert(doc.RootElement.GetProperty("result").GetProperty("success").GetBoolean(), "POST /api/tree/allocate failed");
                allocatedBuildJson = doc.RootElement.GetProperty("result").GetProperty("build").GetRawText();
            }

            // POST /api/tree/deallocate
            var deallocResp = http.PostAsync("/api/tree/deallocate",
                new StringContent($"{{\"version\":\"1.0.0\",\"build\":{allocatedBuildJson},\"nodeId\":\"60764\",\"cascade\":true}}",
                    Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Assert(deallocResp.IsSuccessStatusCode, $"POST /api/tree/deallocate failed: {(int)deallocResp.StatusCode}");
            using (var doc = JsonDocument.Parse(deallocResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()))
            {
                Assert(doc.RootElement.GetProperty("result").GetProperty("success").GetBoolean(), "POST /api/tree/deallocate failed");
            }

            // POST /api/tree/evaluate
            var evalResp = http.PostAsync("/api/tree/evaluate",
                new StringContent($"{{\"version\":\"1.0.0\",\"build\":{presetBuildJson}}}",
                    Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Assert(evalResp.IsSuccessStatusCode, $"POST /api/tree/evaluate failed: {(int)evalResp.StatusCode}");
            using (var doc = JsonDocument.Parse(evalResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()))
            {
                Assert(doc.RootElement.GetProperty("validation").GetProperty("valid").GetBoolean(), "POST /api/tree/evaluate valid must be true");
                Assert(doc.RootElement.GetProperty("unimplementedMechanics").GetArrayLength() > 0, "unimplementedMechanics must be non-empty");
                Assert(!string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("dpsPolicyEn").GetString()), "dpsPolicyEn missing");
            }

            // POST /api/tree/compare
            var cmpResp = http.PostAsync("/api/tree/compare",
                new StringContent($"{{\"version\":\"1.0.0\",\"buildA\":{baseBuildJson},\"buildB\":{presetBuildJson}}}",
                    Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Assert(cmpResp.IsSuccessStatusCode, $"POST /api/tree/compare failed: {(int)cmpResp.StatusCode}");
            using (var doc = JsonDocument.Parse(cmpResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()))
            {
                Assert(doc.RootElement.GetProperty("addedMainNodeIds").GetArrayLength() > 0, "compare addedMainNodeIds empty");
                Assert(doc.RootElement.GetProperty("mainStatDeltas").GetArrayLength() > 0, "compare mainStatDeltas empty");
            }

            // POST /api/tree/plan
            var planResp = http.PostAsync("/api/tree/plan",
                new StringContent($"{{\"version\":\"1.0.0\",\"build\":{baseBuildJson},\"candidateNodeIds\":[\"50884\",\"60764\",\"44566\"]}}",
                    Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Assert(planResp.IsSuccessStatusCode, $"POST /api/tree/plan failed: {(int)planResp.StatusCode}");
            using (var doc = JsonDocument.Parse(planResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()))
            {
                Assert(doc.RootElement.GetProperty("combinedTotalPointCost").GetInt32() > 0, "plan combinedTotalPointCost must be > 0");
                Assert(doc.RootElement.GetProperty("combinedOrderedNodesToAllocate").GetArrayLength() > 0, "plan nodes empty");
            }

            // POST /api/tree/export -> POST /api/tree/import
            var exportResp = http.PostAsync("/api/tree/export",
                new StringContent($"{{\"build\":{presetBuildJson}}}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Assert(exportResp.IsSuccessStatusCode, $"POST /api/tree/export failed: {(int)exportResp.StatusCode}");
            string shareCode;
            using (var doc = JsonDocument.Parse(exportResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()))
            {
                Assert(doc.RootElement.GetProperty("ok").GetBoolean(), "export ok must be true");
                shareCode = doc.RootElement.GetProperty("shareCode").GetString() ?? "";
                Assert(shareCode.StartsWith("POE2TREE1:", StringComparison.Ordinal), "export shareCode prefix invalid");
            }

            var importResp = http.PostAsync("/api/tree/import",
                new StringContent(JsonSerializer.Serialize(new { version = "1.0.0", data = shareCode }),
                    Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Assert(importResp.IsSuccessStatusCode, $"POST /api/tree/import failed: {(int)importResp.StatusCode}");
            using (var doc = JsonDocument.Parse(importResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()))
            {
                Assert(doc.RootElement.GetProperty("ok").GetBoolean(), "import ok must be true");
                var importedCount = doc.RootElement.GetProperty("build").GetProperty("allocatedNodeIds").GetArrayLength();
                Assert(importedCount == presetAllocCount, $"import allocatedNodeIds count mismatch: {importedCount} vs {presetAllocCount}");
            }
        }
        finally { Directory.Delete(apiDir, true); }
    }

    private static readonly string[] ExpectedCampaignScripts =
    [
        "campaign_act1.js",
        "campaign_act2.js",
        "campaign_act3.js",
        "campaign_act4.js",
        "campaign_act5.js",
        "campaign_act6.js",
        "campaign_interludes.js",
        "campaign_full_runner.js",
    ];

    private static void TestCampaignScriptsDeploymentSyntaxAndBilingual()
    {
        var dir = CreateTempDir();
        try
        {
            var storage = new ScriptStorage(dir);
            var listed = storage.List();
            var byName = listed.ToDictionary(s => s.Name, StringComparer.OrdinalIgnoreCase);

            // 1. Existing 01_..04_ scripts preserved
            foreach (var legacy in new[] { "01_campaign_auto.js", "02_combat_farm.js", "03_self_test.js", "04_verify_underlying_apis.js" })
                Assert(byName.ContainsKey(legacy), $"Legacy built-in script '{legacy}' missing after deployment");

            // 2. All 8 campaign scripts deployed with non-empty bilingual descriptions, valid Jint syntax, and valid APIs
            var bilingualPipeRegex = new System.Text.RegularExpressions.Regex(
                "[\"'][^\"']*[A-Za-z][^\"']*\\|[^\"']*[\\u4e00-\\u9fff][^\"']*[\"']",
                System.Text.RegularExpressions.RegexOptions.Compiled);
            var invalidStateApiRegex = new System.Text.RegularExpressions.Regex(
                @"(?<![A-Za-z0-9_$.])state\.(get|set)\s*\(",
                System.Text.RegularExpressions.RegexOptions.Compiled);

            foreach (var scriptName in ExpectedCampaignScripts)
            {
                Assert(byName.TryGetValue(scriptName, out var info), $"Embedded campaign script '{scriptName}' not deployed");
                Assert(info!.Size > 5_000, $"Campaign script '{scriptName}' unexpectedly small: {info.Size} bytes");
                Assert(!string.IsNullOrWhiteSpace(info.Description), $"Campaign script '{scriptName}' missing Line 1 description");
                Assert(info.Description.Any(ch => ch >= 0x4E00 && ch <= 0x9FFF),
                    $"Campaign script '{scriptName}' Line 1 description should include Chinese: '{info.Description}'");

                var code = storage.Read(scriptName);
                Assert(!string.IsNullOrWhiteSpace(code), $"Failed to read deployed '{scriptName}'");

                var syntax = ScriptEngine.ValidateSyntax(code!);
                Assert(syntax.Ok, $"Jint syntax check failed for '{scriptName}' at {syntax.Line}:{syntax.Column}: {syntax.Error}");

                Assert(bilingualPipeRegex.IsMatch(code!),
                    $"Campaign script '{scriptName}' missing pipe-separated bilingual \"EN|中文\" patterns");
                Assert(!code!.Contains("Array.isArray(", StringComparison.Ordinal),
                    $"Campaign script '{scriptName}' must not use Array.isArray() (unsafe on Jint 4 CLR arrays)");
                Assert(!invalidStateApiRegex.IsMatch(code),
                    $"Campaign script '{scriptName}' calls invalid global state.get/set() instead of script.get/set()");
            }

            // 3. Do not overwrite user-modified built-in script on re-initialization
            const string userCustomMarker = "// USER_CUSTOM_MODIFIED_ACT1\nlog('custom');\n";
            storage.Save("campaign_act1.js", userCustomMarker);
            var reloaded = new ScriptStorage(dir);
            Assert(reloaded.Read("campaign_act1.js") == userCustomMarker,
                "EnsureBuiltInScripts must NOT overwrite user-modified campaign scripts");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static SimScenario BuildSyntheticCampaignScenario(
        string name,
        string startZoneCode,
        string fieldZoneCode,
        string npcMeta,
        string dialogOption,
        string bossMeta,
        string exitMeta,
        string questId,
        string questTitle)
    {
        var townGrid = SimScenarios.CreateOpenRoom(120, 120, border: 2);
        var fieldGrid = SimScenarios.CreateOpenRoom(160, 160, border: 2);

        var npcDialog = new SimDialogSpec(
            Title: ScriptHostContext.ShortName(npcMeta),
            Options:
            [
                new SimDialogOptionSpec(dialogOption, 1020f, 620f, 520f, 56f, ClosesDialog: true, AdvancesQuestId: questId),
                new SimDialogOptionSpec("Goodbye", 1020f, 700f, 520f, 56f, ClosesDialog: true),
            ]);

        var townZone = new SimZoneSpec(
            AreaCode: startZoneCode,
            AreaLevel: 10,
            AreaHash: (uint)(startZoneCode.GetHashCode(StringComparison.Ordinal) & 0x7FFFFFFF) + 100u,
            Width: 120,
            Height: 120,
            Walkable: townGrid,
            SpawnX: 30f,
            SpawnY: 30f,
            Entities:
            [
                new SimEntitySpec(101, Poe2Live.EntityCategory.Npc, npcMeta, 46f, 32f,
                    IsFriendly: true, IsTargetable: true, Poi: true, HasQuestMarker: true, Dialog: npcDialog),
                new SimEntitySpec(102, Poe2Live.EntityCategory.Object, "Metadata/MiscellaneousObjects/Waypoint", 56f, 28f,
                    IsTargetable: true, Poi: true),
                new SimEntitySpec(103, Poe2Live.EntityCategory.Transition, exitMeta, 76f, 36f,
                    IsTargetable: true, Poi: true, TargetZoneCode: fieldZoneCode),
            ],
            Landmarks:
            [
                new SimLandmarkSpec(ScriptHostContext.ShortName(exitMeta), "Art/Models/Terrain/Transition.tdt", 76f, 36f, 4),
            ]);

        var fieldZone = new SimZoneSpec(
            AreaCode: fieldZoneCode,
            AreaLevel: 12,
            AreaHash: (uint)(fieldZoneCode.GetHashCode(StringComparison.Ordinal) & 0x7FFFFFFF) + 200u,
            Width: 160,
            Height: 160,
            Walkable: fieldGrid,
            SpawnX: 24f,
            SpawnY: 80f,
            Entities:
            [
                new SimEntitySpec(201, Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Cultist/CultistSoldier", 48f, 80f,
                    HpMax: 120, Rarity: Poe2Live.Rarity.Normal),
                new SimEntitySpec(202, Poe2Live.EntityCategory.Monster, bossMeta, 96f, 80f,
                    HpMax: 300, Rarity: Poe2Live.Rarity.Unique, IsBoss: true, IsTargetable: false, Poi: true,
                    WakeupDistance: 35f, WakeupDelayMs: 300, CompletesQuestId: questId),
                new SimEntitySpec(203, Poe2Live.EntityCategory.Transition, exitMeta, 134f, 80f,
                    IsTargetable: true, Poi: true, TargetZoneCode: startZoneCode),
            ],
            Landmarks:
            [
                new SimLandmarkSpec(ScriptHostContext.ShortName(bossMeta), "Art/Models/Terrain/BossArena.tdt", 96f, 80f, 8),
            ]);

        return new SimScenario(
            Name: name,
            Seed: 5000 + Math.Abs(name.GetHashCode(StringComparison.Ordinal) % 1000),
            StartZoneCode: startZoneCode,
            WindowX: 0,
            WindowY: 0,
            WindowWidth: 1920,
            WindowHeight: 1080,
            UiCanvasWidth: 2560f,
            UiCanvasHeight: 1600f,
            Zones: [townZone, fieldZone],
            InitialQuests: [new SimQuestSpec(questId, questTitle, "Advance campaign objective", State: 1, Completed: false)]);
    }

    private static void TestCampaignScriptsOfflineSimulatorDryRunE2E()
    {
        var dir = CreateTempDir();
        try
        {
            var fixedUtc = new DateTime(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc);

            void RunCampaignDryRun(string scriptName, SimScenario scenario, int maxTicks = 2, bool dryRun = true)
            {
                var subDir = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(scriptName)}_{scenario.Name}_{(dryRun ? "dry" : "sim")}");
                var storage = new ScriptStorage(subDir);
                storage.SetState("max_ticks", maxTicks);
                var sim = new OfflineSimulatorRuntime(scenario, fixedUtc);
                using var engine = new ScriptEngine(sim, storage);

                Assert(engine.RunFile(scriptName, dryRun: dryRun), $"Failed to start {scriptName} on {scenario.Name}");
                Assert(engine.WaitForExit(12000), $"{scriptName} on {scenario.Name} timed out (>12s)");

                var st = engine.GetStatus();
                Assert(st.LastError == null, $"{scriptName} on {scenario.Name} failed with JS error: {st.LastError}");
                Assert(st.Logs.Count >= 2, $"{scriptName} on {scenario.Name} produced insufficient progress logs ({st.Logs.Count})");
            }

            // 1. Act 1 (DryRun + bounded live-clock offline simulation)
            RunCampaignDryRun("campaign_act1.js", SimScenarios.ClearfellCampaign(), maxTicks: 2, dryRun: true);
            RunCampaignDryRun("campaign_act1.js", SimScenarios.ClearfellCampaign(), maxTicks: 2, dryRun: false);

            // 2. Act 2
            RunCampaignDryRun("campaign_act2.js", BuildSyntheticCampaignScenario(
                "Act2", "G2_town", "G2_10_1", "Metadata/NPC/Act2/Asala", "Mawdun Quarry",
                "Metadata/Monsters/Bosses/RudjaTheDreadEngineer",
                "Metadata/MiscellaneousObjects/AreaTransition/MawdunQuarry",
                "a2q1_mawdun", "Trail of Corruption"));

            // 3. Act 3
            RunCampaignDryRun("campaign_act3.js", BuildSyntheticCampaignScenario(
                "Act3", "G3_town", "G3_2_1", "Metadata/NPC/Act3/Alva", "Jungle Ruins",
                "Metadata/Monsters/Bosses/MightySilverfist",
                "Metadata/MiscellaneousObjects/AreaTransition/JungleRuins",
                "a3q1_jungle", "Legacy of the Vaal"));

            // 4. Act 4
            RunCampaignDryRun("campaign_act4.js", BuildSyntheticCampaignScenario(
                "Act4", "G4_town", "G4_1_1", "Metadata/NPC/Act4/Tujen", "Isle of Kin",
                "Metadata/Monsters/Bosses/TheBlindBeast",
                "Metadata/MiscellaneousObjects/AreaTransition/IsleOfKin",
                "a4q1_kin", "The Search"));

            // 5. Act 5
            RunCampaignDryRun("campaign_act5.js", BuildSyntheticCampaignScenario(
                "Act5", "G5_town", "G5_1", "Metadata/NPC/Act5/Sin", "Oriath Harbour",
                "Metadata/Monsters/Bosses/Lumerius",
                "Metadata/MiscellaneousObjects/AreaTransition/OriathHarbour",
                "a5q1_oriath", "Shadows of Oriath"));

            // 6. Act 6
            RunCampaignDryRun("campaign_act6.js", BuildSyntheticCampaignScenario(
                "Act6", "G6_town", "G6_1", "Metadata/NPC/Act6/Doryani", "Corrupted Expanse",
                "Metadata/Monsters/Bosses/TheBeast",
                "Metadata/MiscellaneousObjects/AreaTransition/CorruptedExpanse",
                "a6q1_beast", "Heart of the Beast"));

            // 7. Interludes 1-3
            RunCampaignDryRun("campaign_interludes.js", BuildSyntheticCampaignScenario(
                "Interlude1", "P1_town", "P1_1", "Metadata/NPC/Interlude/Renly", "Scorched Farmlands",
                "Metadata/Monsters/Bosses/Isolde",
                "Metadata/MiscellaneousObjects/AreaTransition/ScorchedFarmlands",
                "p1q1_farmlands", "The Curse of Holten"));

            // 8. Full Runner across Act 1, Cruel Act 5, Interlude 2 & Endgame Town
            RunCampaignDryRun("campaign_full_runner.js", SimScenarios.ClearfellCampaign(), maxTicks: 2, dryRun: true);
            RunCampaignDryRun("campaign_full_runner.js", BuildSyntheticCampaignScenario(
                "FullRunner_CruelA5", "C_G5_1", "C_G5_town", "Metadata/NPC/Act5/Sin", "Oriath",
                "Metadata/Monsters/Bosses/Lumerius",
                "Metadata/MiscellaneousObjects/AreaTransition/Hideaway",
                "a5q1_cruel", "Cruel Oriath"), maxTicks: 2, dryRun: true);
            RunCampaignDryRun("campaign_full_runner.js", BuildSyntheticCampaignScenario(
                "FullRunner_Interlude2", "P2_1", "P2_town", "Metadata/NPC/Interlude/Risu", "Khari Crossing",
                "Metadata/Monsters/Bosses/Akthi",
                "Metadata/MiscellaneousObjects/AreaTransition/KhariBazaar",
                "p2q1_khari", "The Stolen Barya"), maxTicks: 2, dryRun: true);
            RunCampaignDryRun("campaign_full_runner.js", BuildSyntheticCampaignScenario(
                "FullRunner_Endgame", "G_Endgame_Town", "G6_town", "Metadata/NPC/Endgame/Doryani", "Atlas",
                "Metadata/Monsters/Bosses/Arbiter",
                "Metadata/MiscellaneousObjects/AreaTransition/MapDevice",
                "endgame_atlas", "The Atlas of Worlds"), maxTicks: 2, dryRun: true);
        }
        finally { Directory.Delete(dir, true); }
    }

    private static MechanicRunOutcome RequireMechanicOutcome(ModeRunResult result, string mechanicId)
    {
        var found = result.MechanicOutcomes.FirstOrDefault(
            m => string.Equals(m.MechanicId, mechanicId, StringComparison.OrdinalIgnoreCase));
        Assert(found is not null, $"Missing mechanic outcome '{mechanicId}' in run '{result.ScenarioId}'");
        return found!;
    }

    private static RunMechanicConfig BuildMechanicConfig(
        string id,
        bool enabled,
        int priority,
        params (string Key, JsonElement Value)[] overrides)
    {
        var settings = MechanicRegistry.GetDefaultSettings(id);
        foreach (var (key, value) in overrides)
            settings[key] = value.Clone();

        return new RunMechanicConfig
        {
            Id = id,
            Enabled = enabled,
            Priority = priority,
            Settings = settings
        };
    }

    private static RunProfile BuildEndgameAllMechanicsProfile(
        string id = "test_endgame_all8",
        string name = "Test Endgame All 8",
        bool requireAllEnabled = false,
        params RunMechanicConfig[] overrides)
    {
        var overrideMap = overrides.ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);
        var mechanics = new List<RunMechanicConfig>();
        foreach (var def in MechanicRegistry.All)
        {
            if (overrideMap.TryGetValue(def.Id, out var custom))
                mechanics.Add(custom.Clone());
            else
                mechanics.Add(BuildMechanicConfig(def.Id, enabled: true, priority: def.DefaultPriority));
        }

        var modeSettings = ModeRegistry.GetDefaultSettings("endgame");
        modeSettings["requireAllEnabledMechanics"] = ModeJson.Bool(requireAllEnabled);

        return new RunProfile
        {
            SchemaVersion = RunProfile.CurrentSchemaVersion,
            Id = id,
            Name = name,
            ModeId = "endgame",
            BuildProfileId = "deadeye_leveling",
            CampaignProfileId = null,
            ModeSettings = modeSettings,
            Mechanics = mechanics
        };
    }

    private static void TestModesAllFourCompletableAndNonCompletablePaths()
    {
        var dir = CreateTempDir();
        try
        {
            var buildRegistry = new BuildProfileRegistry(Path.Combine(dir, "builds"));
            var guard = new StrictOfflineGuard();

            Assert(ModeRegistry.All.Count == 4, $"Expected 4 registered modes, got {ModeRegistry.All.Count}");
            Assert(OfflineScenarioCatalog.All.Count == 10, $"Expected 10 offline scenarios, got {OfflineScenarioCatalog.All.Count}");

            // 1. Campaign covered route -> Completed, campaign goals preserved across G1_town -> G1_2, duplicate ignored
            var campaignProfile = new RunProfile
            {
                Id = "test_campaign_clearfell",
                Name = "Test Campaign Clearfell",
                ModeId = "campaign",
                BuildProfileId = "deadeye_leveling",
                CampaignProfileId = "act1_clearfell",
                ModeSettings = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase)
                {
                    ["campaignProfileId"] = ModeJson.String("act1_clearfell"),
                    ["allowOptionalMechanics"] = ModeJson.Bool(false),
                    ["stopOnUnknownZone"] = ModeJson.Bool(true),
                    ["maxZoneTicks"] = ModeJson.Int(40)
                }
            };

            var campCovered = OfflineModeRunner.Run(
                campaignProfile,
                OfflineScenarioCatalog.Get("campaign_clearfell_covered")!,
                buildRegistry: buildRegistry,
                guard: guard);
            Assert(campCovered.Status == ModeRunStatus.Completed,
                $"Campaign covered route expected Completed, got {campCovered.Status} ({campCovered.EndReasonEn})");
            Assert(campCovered.ZoneTransitions == 1,
                $"Campaign covered route expected 1 zone transition (G1_town -> G1_2), got {campCovered.ZoneTransitions}");
            Assert(campCovered.PreservedCampaignGoals.Count == 3
                && campCovered.PreservedCampaignGoals.Any(g => g.Contains("Una", StringComparison.OrdinalIgnoreCase)),
                $"PreservedCampaignGoals should persist across G1_town -> G1_2 (count={campCovered.PreservedCampaignGoals.Count})");
            Assert(campCovered.DuplicateEventsIgnored >= 1,
                $"Expected DuplicateEventsIgnored >= 1, got {campCovered.DuplicateEventsIgnored}");
            Assert(campCovered.RealBackendAccessCount == 0, "Campaign covered run must have zero real backend access");

            // 2. Campaign unknown zone -> BlockedUnknownZone (honest unknown-zone stop, never fakes 6-act completion)
            var campUnknown = OfflineModeRunner.Run(
                campaignProfile,
                OfflineScenarioCatalog.Get("campaign_unknown_zone_blocked")!,
                buildRegistry: buildRegistry,
                guard: guard);
            Assert(campUnknown.Status == ModeRunStatus.BlockedUnknownZone,
                $"Campaign unknown zone expected BlockedUnknownZone, got {campUnknown.Status}");
            Assert(campUnknown.EndReasonCode == "unknown_zone_blocked",
                $"Expected unknown_zone_blocked reason code, got '{campUnknown.EndReasonCode}'");
            Assert(campUnknown.PreservedCampaignGoals.Count == 1,
                $"Unreachable objective in unknown zone must not execute (goals={campUnknown.PreservedCampaignGoals.Count})");
            Assert(campUnknown.RealBackendAccessCount == 0, "Campaign unknown-zone run must have zero real backend access");

            // 3. Endgame clean map with Expedition & Breach enabled, requireAllEnabledMechanics=false -> Completed
            var endgameOptional = new RunProfile
            {
                Id = "test_endgame_opt_false",
                Name = "Test Endgame Optional False",
                ModeId = "endgame",
                BuildProfileId = "deadeye_leveling",
                ModeSettings = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase)
                {
                    ["minMapClearPct"] = ModeJson.Int(80),
                    ["bossRequired"] = ModeJson.Bool(true),
                    ["requireAllEnabledMechanics"] = ModeJson.Bool(false),
                    ["maxMapTicks"] = ModeJson.Int(60)
                },
                Mechanics =
                [
                    BuildMechanicConfig("expedition", enabled: true, priority: 90),
                    BuildMechanicConfig("breach", enabled: true, priority: 70)
                ]
            };

            var cleanScenario = OfflineScenarioCatalog.Get("endgame_map_no_optional_events")!;
            var egPass = OfflineModeRunner.Run(endgameOptional, cleanScenario, buildRegistry: buildRegistry, guard: guard);
            Assert(egPass.Status == ModeRunStatus.Completed,
                $"Endgame without optional events expected Completed when requireAllEnabledMechanics=false, got {egPass.Status}");
            Assert(RequireMechanicOutcome(egPass, "expedition").Status == MechanicOutcomeStatus.NotEncountered,
                "Absent Expedition must report NotEncountered");
            Assert(RequireMechanicOutcome(egPass, "breach").Status == MechanicOutcomeStatus.NotEncountered,
                "Absent Breach must report NotEncountered");
            Assert(egPass.RealBackendAccessCount == 0, "Endgame optional run must have zero real backend access");

            // 4. Endgame clean map with requireAllEnabledMechanics=true and Expedition enabled -> does NOT complete
            var endgameStrict = endgameOptional.Clone();
            endgameStrict.Id = "test_endgame_opt_true";
            endgameStrict.ModeSettings["requireAllEnabledMechanics"] = ModeJson.Bool(true);
            var egFail = OfflineModeRunner.Run(endgameStrict, cleanScenario, buildRegistry: buildRegistry, guard: guard);
            Assert(egFail.Status is ModeRunStatus.Failed or ModeRunStatus.Timeout,
                $"Endgame with requireAllEnabledMechanics=true must not complete on absent mechanics, got {egFail.Status}");
            Assert(egFail.UnmetModeObjectives.Count > 0
                && egFail.UnmetModeObjectives.Any(u => u.Contains("expedition", StringComparison.OrdinalIgnoreCase)),
                "UnmetModeObjectives must identify unmet Expedition mechanic");
            Assert(egFail.RealBackendAccessCount == 0, "Endgame strict run must have zero real backend access");

            // 5. Ascendancy Sekhemas pass & honour-budget fail
            var ascProfile = new RunProfile
            {
                Id = "test_ascendancy_sekhemas",
                Name = "Test Ascendancy Sekhemas",
                ModeId = "ascendancy",
                BuildProfileId = "deadeye_leveling",
                ModeSettings = ModeRegistry.GetDefaultSettings("ascendancy")
            };

            var ascPass = OfflineModeRunner.Run(
                ascProfile,
                OfflineScenarioCatalog.Get("ascendancy_sekhemas_pass")!,
                buildRegistry: buildRegistry,
                guard: guard);
            Assert(ascPass.Status == ModeRunStatus.Completed && ascPass.ModeProgressPct >= 100.0,
                $"Ascendancy pass expected Completed 100%, got {ascPass.Status} ({ascPass.ModeProgressPct}%)");

            var ascFail = OfflineModeRunner.Run(
                ascProfile,
                OfflineScenarioCatalog.Get("ascendancy_sekhemas_honour_fail")!,
                buildRegistry: buildRegistry,
                guard: guard);
            Assert(ascFail.Status == ModeRunStatus.Failed && ascFail.EndReasonCode == "honour_budget_exceeded",
                $"Ascendancy honour fail expected Failed/honour_budget_exceeded, got {ascFail.Status}/{ascFail.EndReasonCode}");

            // 6. Boss Geonor pass & maxDeaths fail
            var bossProfile = new RunProfile
            {
                Id = "test_boss_geonor",
                Name = "Test Boss Geonor",
                ModeId = "boss",
                BuildProfileId = "deadeye_leveling",
                ModeSettings = ModeRegistry.GetDefaultSettings("boss")
            };

            var bossPass = OfflineModeRunner.Run(
                bossProfile,
                OfflineScenarioCatalog.Get("boss_geonor_pass")!,
                buildRegistry: buildRegistry,
                guard: guard);
            Assert(bossPass.Status == ModeRunStatus.Completed && bossPass.ModeProgressPct >= 100.0,
                $"Boss pass expected Completed 100%, got {bossPass.Status} ({bossPass.ModeProgressPct}%)");

            var bossFail = OfflineModeRunner.Run(
                bossProfile,
                OfflineScenarioCatalog.Get("boss_geonor_fail_deaths")!,
                buildRegistry: buildRegistry,
                guard: guard);
            Assert(bossFail.Status == ModeRunStatus.Failed && bossFail.EndReasonCode == "max_deaths_exceeded",
                $"Boss deaths fail expected Failed/max_deaths_exceeded, got {bossFail.Status}/{bossFail.EndReasonCode}");

            Assert(guard.RealBackendAccessCount == 0, "StrictOfflineGuard must remain at 0 across all 4 modes");
            guard.AssertZeroRealBackendAccess();
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestMechanicsAllEightSuccessSkipExpireAndSettingFlips()
    {
        var dir = CreateTempDir();
        try
        {
            var buildRegistry = new BuildProfileRegistry(Path.Combine(dir, "builds"));
            var guard = new StrictOfflineGuard();

            // 1. Verify registry metadata for all 8 mechanics
            Assert(MechanicRegistry.All.Count == 8, $"Expected 8 mechanics, got {MechanicRegistry.All.Count}");
            (string Id, Poe2Live.LeagueMechanic ExpectedEnum)[] mappedMechanics =
            [
                ("expedition", Poe2Live.LeagueMechanic.Expedition),
                ("breach", Poe2Live.LeagueMechanic.Breach),
                ("ritual", Poe2Live.LeagueMechanic.Ritual),
                ("delirium", Poe2Live.LeagueMechanic.Delirium),
                ("abyss", Poe2Live.LeagueMechanic.Abyss)
            ];
            foreach (var (id, expectedEnum) in mappedMechanics)
            {
                var def = MechanicRegistry.Get(id);
                Assert(def is not null, $"Missing mechanic '{id}'");
                Assert(def!.MappedLeagueMechanic == expectedEnum && !def.IsSimulatedLocalRule,
                    $"Mechanic '{id}' should map to {expectedEnum} with IsSimulatedLocalRule=false");
            }

            foreach (var localId in new[] { "essence", "strongbox", "vaal" })
            {
                var def = MechanicRegistry.Get(localId);
                Assert(def is not null, $"Missing local-rule mechanic '{localId}'");
                Assert(def!.MappedLeagueMechanic is null && def.IsSimulatedLocalRule,
                    $"Mechanic '{localId}' must have MappedLeagueMechanic==null && IsSimulatedLocalRule==true");
            }

            Assert(MechanicRegistry.FindByAlias("炸坟")?.Id == "expedition", "Alias '炸坟' must resolve to expedition");
            Assert(MechanicRegistry.FindByAlias("保险箱")?.Id == "strongbox", "Alias '保险箱' must resolve to strongbox");

            // 2. Verify all 8 mechanics reach Completed with real metrics across the two pass scenarios
            var allPassProfile = BuildEndgameAllMechanicsProfile(
                "test_all8_pass",
                "Test All 8 Pass",
                requireAllEnabled: false,
                BuildMechanicConfig("essence", enabled: true, priority: 50,
                    ("useVaalCorruption", ModeJson.Bool(true))));

            var hybridRes = OfflineModeRunner.Run(
                allPassProfile,
                OfflineScenarioCatalog.Get("endgame_expedition_breach_hybrid")!,
                buildRegistry: buildRegistry,
                guard: guard);
            Assert(hybridRes.Status == ModeRunStatus.Completed, $"Hybrid pass scenario failed: {hybridRes.Status}");
            var expOut = RequireMechanicOutcome(hybridRes, "expedition");
            Assert(expOut.Status == MechanicOutcomeStatus.Completed && expOut.Metrics.GetValueOrDefault("logbooksSecured") >= 1,
                $"Expedition expected Completed with logbooksSecured>=1, got {expOut.Status}");
            var breachOut = RequireMechanicOutcome(hybridRes, "breach");
            Assert(breachOut.Status == MechanicOutcomeStatus.Completed && breachOut.Metrics.GetValueOrDefault("splintersCollected") >= 10,
                $"Breach expected Completed with splintersCollected>=10, got {breachOut.Status}");

            var sixPassRes = OfflineModeRunner.Run(
                allPassProfile,
                OfflineScenarioCatalog.Get("endgame_all_six_remaining_mechanics_pass")!,
                buildRegistry: buildRegistry,
                guard: guard);
            Assert(sixPassRes.Status == ModeRunStatus.Completed, $"Six-remaining pass scenario failed: {sixPassRes.Status}");

            var ritualOut = RequireMechanicOutcome(sixPassRes, "ritual");
            Assert(ritualOut.Status == MechanicOutcomeStatus.Completed && ritualOut.Metrics.GetValueOrDefault("deferredReward") == 1,
                $"Ritual expected Completed with deferredReward=1, got {ritualOut.Status}");

            var deliOut = RequireMechanicOutcome(sixPassRes, "delirium");
            Assert(deliOut.Status == MechanicOutcomeStatus.Completed && deliOut.Metrics.GetValueOrDefault("rewardStage") >= 4,
                $"Delirium expected Completed with rewardStage>=4, got {deliOut.Status}");

            var abyssOut = RequireMechanicOutcome(sixPassRes, "abyss");
            Assert(abyssOut.Status == MechanicOutcomeStatus.Completed && abyssOut.Metrics.GetValueOrDefault("depthsCleared") == 1,
                $"Abyss expected Completed with depthsCleared=1, got {abyssOut.Status}");

            var essOut = RequireMechanicOutcome(sixPassRes, "essence");
            Assert(essOut.Status == MechanicOutcomeStatus.Completed
                && essOut.Metrics.GetValueOrDefault("corrupted") == 1
                && essOut.Metrics.GetValueOrDefault("essenceTier") == 4,
                $"Essence expected Completed with corrupted=1 & tier=4, got {essOut.Status}");

            var boxOut = RequireMechanicOutcome(sixPassRes, "strongbox");
            Assert(boxOut.Status == MechanicOutcomeStatus.Completed && boxOut.Metrics.GetValueOrDefault("ambushCleared") == 1,
                $"Strongbox expected Completed with ambushCleared=1, got {boxOut.Status}");

            var vaalOut = RequireMechanicOutcome(sixPassRes, "vaal");
            Assert(vaalOut.Status == MechanicOutcomeStatus.Completed && vaalOut.Metrics.GetValueOrDefault("vesselsCleared") == 2,
                $"Vaal expected Completed with vesselsCleared=2, got {vaalOut.Status}");

            // 3. Hazard & expire scenario with default conservative settings -> all 8 filtered/skipped while map still completes
            var hazardScenario = OfflineScenarioCatalog.Get("endgame_mechanics_hazard_and_expire")!;
            var defaultProfile = BuildEndgameAllMechanicsProfile(
                "test_hazard_defaults",
                "Test Hazard Defaults",
                requireAllEnabled: false,
                BuildMechanicConfig("expedition", enabled: true, priority: 80,
                    ("maxRemnantRisk", ModeJson.Int(5))));

            var hazardDefaultRes = OfflineModeRunner.Run(defaultProfile, hazardScenario, buildRegistry: buildRegistry, guard: guard);
            Assert(hazardDefaultRes.Status == ModeRunStatus.Completed,
                $"Hazard scenario should still complete Endgame main objective, got {hazardDefaultRes.Status}");
            foreach (var mechDef in MechanicRegistry.All)
            {
                var outcome = RequireMechanicOutcome(hazardDefaultRes, mechDef.Id);
                Assert(outcome.Status is MechanicOutcomeStatus.Skipped or MechanicOutcomeStatus.Expired,
                    $"Mechanic '{mechDef.Id}' expected Skipped/Expired on hazard gauntlet, got {outcome.Status}");
            }

            // 4. Flip settings across all 8 mechanics and prove each setting flip genuinely changes the outcome
            // 4a. Expedition (maxRemnantRisk 5 -> 10), Ritual (skipChaosHazard=false), Delirium (maxFogDepthRisk=10, target=1, endEarly=true),
            //     Abyss (maxChaseDistance=200), Essence (minEssenceTier=1), Strongbox (minRarity=Normal), Vaal (abortOnCurseHazard=false),
            //     Breach (minTimeRemainingSec=5, targetSplinterThreshold=25 -> enters and hits Expired!)
            var flippedHazardProfile = BuildEndgameAllMechanicsProfile(
                "test_hazard_flipped",
                "Test Hazard Flipped",
                requireAllEnabled: false,
                BuildMechanicConfig("expedition", enabled: true, priority: 80,
                    ("maxRemnantRisk", ModeJson.Int(10))),
                BuildMechanicConfig("breach", enabled: true, priority: 95,
                    ("minTimeRemainingSec", ModeJson.Int(5)),
                    ("targetSplinterThreshold", ModeJson.Int(25))),
                BuildMechanicConfig("ritual", enabled: true, priority: 65,
                    ("skipChaosHazard", ModeJson.Bool(false))),
                BuildMechanicConfig("delirium", enabled: true, priority: 60,
                    ("maxFogDepthRisk", ModeJson.Int(10)),
                    ("targetRewardStage", ModeJson.Int(1)),
                    ("endEarlyAtTarget", ModeJson.Bool(true))),
                BuildMechanicConfig("abyss", enabled: true, priority: 55,
                    ("maxChaseDistance", ModeJson.Int(200))),
                BuildMechanicConfig("essence", enabled: true, priority: 50,
                    ("minEssenceTier", ModeJson.Int(1))),
                BuildMechanicConfig("strongbox", enabled: true, priority: 45,
                    ("minRarity", ModeJson.String("Normal")),
                    ("skipCorrupted", ModeJson.Bool(false))),
                BuildMechanicConfig("vaal", enabled: true, priority: 40,
                    ("abortOnCurseHazard", ModeJson.Bool(false))));

            var hazardFlippedRes = OfflineModeRunner.Run(flippedHazardProfile, hazardScenario, buildRegistry: buildRegistry, guard: guard);
            Assert(RequireMechanicOutcome(hazardFlippedRes, "expedition").Status == MechanicOutcomeStatus.Completed,
                "Raising maxRemnantRisk to 10 must flip Expedition from Skipped to Completed");
            Assert(RequireMechanicOutcome(hazardFlippedRes, "breach").Status == MechanicOutcomeStatus.Expired,
                "Lowering minTimeRemainingSec to 5 with high splinter target must let Breach enter and expire (Expired)");
            Assert(RequireMechanicOutcome(hazardFlippedRes, "ritual").Status == MechanicOutcomeStatus.Completed,
                "Setting skipChaosHazard=false must flip Ritual from Skipped to Completed");
            Assert(RequireMechanicOutcome(hazardFlippedRes, "delirium").Status == MechanicOutcomeStatus.Completed,
                "Raising maxFogDepthRisk to 10 with target=1 & endEarly=true must flip Delirium to Completed");
            Assert(RequireMechanicOutcome(hazardFlippedRes, "abyss").Status == MechanicOutcomeStatus.Completed,
                "Raising maxChaseDistance to 200 must flip Abyss from Skipped to Completed");
            Assert(RequireMechanicOutcome(hazardFlippedRes, "essence").Status == MechanicOutcomeStatus.Completed,
                "Lowering minEssenceTier to 1 must flip Essence from Skipped to Completed");
            Assert(RequireMechanicOutcome(hazardFlippedRes, "strongbox").Status == MechanicOutcomeStatus.Completed,
                "Lowering minRarity to Normal must flip Strongbox from Skipped to Completed");
            Assert(RequireMechanicOutcome(hazardFlippedRes, "vaal").Status == MechanicOutcomeStatus.Completed,
                "Setting abortOnCurseHazard=false must flip Vaal from Skipped to Completed");

            // 4b. Additional setting flips: Delirium endEarlyAtTarget=true, Abyss enterAbyssalDepths=false, Vaal enterSideArea=false
            var sixFlipProfile = BuildEndgameAllMechanicsProfile(
                "test_six_flips",
                "Test Six Setting Flips",
                requireAllEnabled: false,
                BuildMechanicConfig("delirium", enabled: true, priority: 60,
                    ("targetRewardStage", ModeJson.Int(4)),
                    ("endEarlyAtTarget", ModeJson.Bool(true))),
                BuildMechanicConfig("abyss", enabled: true, priority: 55,
                    ("enterAbyssalDepths", ModeJson.Bool(false))),
                BuildMechanicConfig("vaal", enabled: true, priority: 40,
                    ("enterSideArea", ModeJson.Bool(false))));

            var sixFlipRes = OfflineModeRunner.Run(
                sixFlipProfile,
                OfflineScenarioCatalog.Get("endgame_all_six_remaining_mechanics_pass")!,
                buildRegistry: buildRegistry,
                guard: guard);
            var deliEarly = RequireMechanicOutcome(sixFlipRes, "delirium");
            Assert(deliEarly.Status == MechanicOutcomeStatus.Completed
                && deliEarly.Metrics.GetValueOrDefault("endedEarly") == 1
                && deliEarly.Metrics.GetValueOrDefault("rewardStage") == 4,
                "Delirium endEarlyAtTarget=true must end early at stage 4");
            var abyssTrove = RequireMechanicOutcome(sixFlipRes, "abyss");
            Assert(abyssTrove.Status == MechanicOutcomeStatus.Completed
                && abyssTrove.Metrics.GetValueOrDefault("depthsCleared") == 0
                && abyssTrove.Metrics.GetValueOrDefault("depthsSkipped") == 1,
                "Abyss enterAbyssalDepths=false must finish at Trove and skip Depths");
            Assert(RequireMechanicOutcome(sixFlipRes, "vaal").Status == MechanicOutcomeStatus.Skipped,
                "Vaal enterSideArea=false must skip Vaal side area");

            // 4c. Strongbox rollCurrency=true vs false on Normal uncorrupted box + Breach abortOnLowStability=true vs false
            var customBoxAndBreachScenario = new OfflineScenario
            {
                Id = "custom_roll_and_stability",
                NameEn = "Custom Strongbox Roll & Breach Stability",
                NameZh = "自定义保险箱洗词缀与裂隙稳定度测试",
                RecommendedModeId = "endgame",
                InitialZoneCode = "Map_Custom_T5",
                DefaultSeed = 777,
                MaxTicks = 15,
                TickStepMs = 1000,
                Events =
                [
                    new ScenarioEvent
                    {
                        EventId = "ev_custom_box",
                        Tick = 1,
                        ZoneCode = "Map_Custom_T5",
                        Kind = "mechanic_discover",
                        MechanicId = "strongbox",
                        Data = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["rarity"] = ModeJson.String("Normal"),
                            ["isCorrupted"] = ModeJson.Bool(false)
                        }
                    },
                    new ScenarioEvent
                    {
                        EventId = "ev_custom_low_stab_breach",
                        Tick = 1,
                        ZoneCode = "Map_Custom_T5",
                        Kind = "mechanic_discover",
                        MechanicId = "breach",
                        Data = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["timeRemainingSec"] = ModeJson.Double(30),
                            ["stabilityPct"] = ModeJson.Double(20),
                            ["stabilityDecayPerWave"] = ModeJson.Double(25),
                            ["splintersPerWave"] = ModeJson.Int(2)
                        }
                    },
                    new ScenarioEvent
                    {
                        EventId = "ev_custom_clear",
                        Tick = 3,
                        ZoneCode = "Map_Custom_T5",
                        Kind = "mode_objective",
                        Data = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["clearPct"] = ModeJson.Int(90)
                        }
                    },
                    new ScenarioEvent
                    {
                        EventId = "ev_custom_boss",
                        Tick = 4,
                        ZoneCode = "Map_Custom_T5",
                        Kind = "mode_boss"
                    }
                ]
            };

            var profileSafe = BuildEndgameAllMechanicsProfile(
                "test_box_noroll_breach_abort",
                "Box NoRoll Breach Abort",
                requireAllEnabled: false,
                BuildMechanicConfig("strongbox", enabled: true, priority: 60,
                    ("minRarity", ModeJson.String("Rare")),
                    ("rollCurrency", ModeJson.Bool(false))),
                BuildMechanicConfig("breach", enabled: true, priority: 80,
                    ("targetSplinterThreshold", ModeJson.Int(20)),
                    ("abortOnLowStability", ModeJson.Bool(true))));
            var resSafe = OfflineModeRunner.Run(profileSafe, customBoxAndBreachScenario, buildRegistry: buildRegistry, guard: guard);
            Assert(RequireMechanicOutcome(resSafe, "strongbox").Status == MechanicOutcomeStatus.Skipped,
                "Normal Strongbox with minRarity=Rare and rollCurrency=false must be Skipped");
            Assert(RequireMechanicOutcome(resSafe, "breach").Status == MechanicOutcomeStatus.Skipped,
                "Low-stability Breach with abortOnLowStability=true must abort safely (Skipped)");

            var profileRisky = BuildEndgameAllMechanicsProfile(
                "test_box_roll_breach_noabort",
                "Box Roll Breach Collapse",
                requireAllEnabled: false,
                BuildMechanicConfig("strongbox", enabled: true, priority: 60,
                    ("minRarity", ModeJson.String("Rare")),
                    ("rollCurrency", ModeJson.Bool(true))),
                BuildMechanicConfig("breach", enabled: true, priority: 80,
                    ("targetSplinterThreshold", ModeJson.Int(20)),
                    ("abortOnLowStability", ModeJson.Bool(false))));
            var resRisky = OfflineModeRunner.Run(profileRisky, customBoxAndBreachScenario, buildRegistry: buildRegistry, guard: guard);
            var rolledBox = RequireMechanicOutcome(resRisky, "strongbox");
            Assert(rolledBox.Status == MechanicOutcomeStatus.Completed && rolledBox.Metrics.GetValueOrDefault("rolledCurrency") == 1,
                "Normal Strongbox with rollCurrency=true must upgrade and complete with rolledCurrency=1");
            Assert(RequireMechanicOutcome(resRisky, "breach").Status == MechanicOutcomeStatus.Failed,
                "Low-stability Breach with abortOnLowStability=false hitting 0% stability must result in Failed");

            Assert(guard.RealBackendAccessCount == 0, "Zero real backend access expected across all mechanic tests");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestArbitrationDisabledIncompatibleDuplicatesPriorityAndTieBreak()
    {
        var dir = CreateTempDir();
        try
        {
            var buildRegistry = new BuildProfileRegistry(Path.Combine(dir, "builds"));
            var store = new RunProfileStore(Path.Combine(dir, "profiles"), buildRegistry);
            var guard = new StrictOfflineGuard();
            var hybridScenario = OfflineScenarioCatalog.Get("endgame_expedition_breach_hybrid")!;

            // 1. Disabled mechanic -> MechanicOutcomeStatus.Disabled & skipped with reasonCode="disabled"
            var disabledBreachProfile = new RunProfile
            {
                Id = "test_disabled_breach",
                Name = "Disabled Breach",
                ModeId = "endgame",
                BuildProfileId = "deadeye_leveling",
                ModeSettings = ModeRegistry.GetDefaultSettings("endgame"),
                Mechanics =
                [
                    BuildMechanicConfig("expedition", enabled: true, priority: 90),
                    BuildMechanicConfig("breach", enabled: false, priority: 40)
                ]
            };
            var disabledRes = OfflineModeRunner.Run(disabledBreachProfile, hybridScenario, seedOverride: 202601, buildRegistry: buildRegistry, guard: guard);
            Assert(RequireMechanicOutcome(disabledRes, "breach").Status == MechanicOutcomeStatus.Disabled,
                "Disabled Breach must report Status=Disabled");
            Assert(disabledRes.Timeline.Any(r => r.Skipped.Any(s => s.Id == "breach" && s.ReasonCode == "disabled")),
                "Disabled Breach must appear in timeline Skipped with reasonCode='disabled'");

            // 2. Incompatible combinations rejected by RunProfileStore.Validate with field-level Chinese error
            var incompatCampaignDelirium = new RunProfile
            {
                Id = "test_incompat_camp_deli",
                Name = "Incompatible Campaign Delirium",
                ModeId = "campaign",
                BuildProfileId = "deadeye_leveling",
                CampaignProfileId = "act1_clearfell",
                ModeSettings = ModeRegistry.GetDefaultSettings("campaign"),
                Mechanics = [BuildMechanicConfig("delirium", enabled: true, priority: 60)]
            };
            var v1 = store.Validate(incompatCampaignDelirium);
            Assert(!v1.Valid && v1.Errors.Any(e => e.Field == "mechanics[delirium].enabled" && e.Code == "incompatible_mode" && !string.IsNullOrWhiteSpace(e.MessageZh)),
                "Campaign + Delirium must be rejected with mechanics[delirium].enabled Chinese validation error");

            var incompatAscExp = new RunProfile
            {
                Id = "test_incompat_asc_exp",
                Name = "Incompatible Ascendancy Expedition",
                ModeId = "ascendancy",
                BuildProfileId = "deadeye_leveling",
                ModeSettings = ModeRegistry.GetDefaultSettings("ascendancy"),
                Mechanics = [BuildMechanicConfig("expedition", enabled: true, priority: 80)]
            };
            var v2 = store.Validate(incompatAscExp);
            Assert(!v2.Valid && v2.Errors.Any(e => e.Field == "mechanics[expedition].enabled" && e.Code == "incompatible_mode" && !string.IsNullOrWhiteSpace(e.MessageZh)),
                "Ascendancy + Expedition must be rejected with mechanics[expedition].enabled Chinese validation error");

            // 3. Priority swap: Run A (expedition 90 > breach 40) vs Run B (breach 90 > expedition 40)
            var profileA = new RunProfile
            {
                Id = "test_prio_a",
                Name = "Exp 90 > Breach 40",
                ModeId = "endgame",
                BuildProfileId = "deadeye_leveling",
                ModeSettings = ModeRegistry.GetDefaultSettings("endgame"),
                Mechanics =
                [
                    BuildMechanicConfig("expedition", enabled: true, priority: 90),
                    BuildMechanicConfig("breach", enabled: true, priority: 40)
                ]
            };
            var profileB = profileA.Clone();
            profileB.Id = "test_prio_b";
            profileB.Name = "Breach 90 > Exp 40";
            profileB.Mechanics.First(m => m.Id == "expedition").Priority = 40;
            profileB.Mechanics.First(m => m.Id == "breach").Priority = 90;

            var runA = OfflineModeRunner.Run(profileA, hybridScenario, seedOverride: 202601, buildRegistry: buildRegistry, guard: guard);
            var runB = OfflineModeRunner.Run(profileB, hybridScenario, seedOverride: 202601, buildRegistry: buildRegistry, guard: guard);
            var cmp = OfflineModeRunner.CompareRuns(runA, runB, "RunA", "RunB");

            Assert(cmp.MechanicOrderA.Count >= 2 && cmp.MechanicOrderA[0] == "expedition",
                $"Expected MechanicOrderA[0]=='expedition', got [{string.Join(",", cmp.MechanicOrderA)}]");
            Assert(cmp.MechanicOrderB.Count >= 2 && cmp.MechanicOrderB[0] == "breach",
                $"Expected MechanicOrderB[0]=='breach', got [{string.Join(",", cmp.MechanicOrderB)}]");
            Assert(cmp.FirstDivergentTick >= 0, $"Expected FirstDivergentTick >= 0, got {cmp.FirstDivergentTick}");
            Assert(cmp.DifferencesZh.Count > 0 && cmp.DifferencesEn.Count > 0, "CompareRuns must report non-empty bilingual differences");

            var firstRecA = runA.Timeline.First(r => r.SelectedKind == DecisionCandidateKind.Mechanic);
            Assert(firstRecA.SelectedId == "expedition"
                && firstRecA.Skipped.Any(s => s.Id == "breach" && s.ReasonCode == "lower_priority"),
                "Run A must log breach as lower_priority when expedition wins");
            var firstRecB = runB.Timeline.First(r => r.SelectedKind == DecisionCandidateKind.Mechanic);
            Assert(firstRecB.SelectedId == "breach"
                && firstRecB.Skipped.Any(s => s.Id == "expedition" && s.ReasonCode == "lower_priority"),
                "Run B must log expedition as lower_priority when breach wins");

            // 4. Equal-priority tie-break (70 == 70): "breach" < "expedition" alphabetically
            var profileTie = profileA.Clone();
            profileTie.Id = "test_prio_tie";
            profileTie.Name = "Equal Priority 70";
            profileTie.Mechanics.First(m => m.Id == "expedition").Priority = 70;
            profileTie.Mechanics.First(m => m.Id == "breach").Priority = 70;

            var runTie = OfflineModeRunner.Run(profileTie, hybridScenario, seedOverride: 202601, buildRegistry: buildRegistry, guard: guard);
            var firstTie = runTie.Timeline.First(r => r.SelectedKind == DecisionCandidateKind.Mechanic);
            Assert(firstTie.SelectedId == "breach",
                $"Equal-priority tie-break must pick 'breach' before 'expedition', got '{firstTie.SelectedId}'");
            Assert(firstTie.Skipped.Any(s => s.Id == "expedition" && s.ReasonCode == "tie_broken_by_id"),
                "Equal-priority loser 'expedition' must be logged with reasonCode='tie_broken_by_id'");

            // 5. Duplicate EventId deduplication
            var dupScenario = OfflineScenarioCatalog.Get("endgame_expedition_breach_hybrid")!;
            var origExpEv = dupScenario.Events.First(e => e.EventId == "ev_hybrid_exp_discover");
            dupScenario.Events.Add(new ScenarioEvent
            {
                EventId = origExpEv.EventId,
                Tick = origExpEv.Tick,
                ZoneCode = origExpEv.ZoneCode,
                Kind = origExpEv.Kind,
                MechanicId = origExpEv.MechanicId,
                LabelEn = "Duplicate expedition discover",
                LabelZh = "重复发现先祖秘藏",
                Data = origExpEv.Data
            });
            var dupRes = OfflineModeRunner.Run(profileA, dupScenario, seedOverride: 202601, buildRegistry: buildRegistry, guard: guard);
            Assert(dupRes.DuplicateEventsIgnored == 1, $"Expected DuplicateEventsIgnored == 1, got {dupRes.DuplicateEventsIgnored}");
            Assert(RequireMechanicOutcome(dupRes, "expedition").EventsProcessed == 1,
                "Duplicate mechanic discover EventId must not be double-counted");
            Assert(guard.RealBackendAccessCount == 0, "Zero real backend access expected");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestDeterminismThreeIdenticalReplays()
    {
        var dir = CreateTempDir();
        try
        {
            var buildRegistry = new BuildProfileRegistry(Path.Combine(dir, "builds"));
            var guard = new StrictOfflineGuard();
            var profile = new RunProfile
            {
                Id = "test_determinism_profile",
                Name = "Determinism Replay Profile",
                ModeId = "endgame",
                BuildProfileId = "deadeye_leveling",
                ModeSettings = ModeRegistry.GetDefaultSettings("endgame"),
                Mechanics =
                [
                    BuildMechanicConfig("expedition", enabled: true, priority: 85),
                    BuildMechanicConfig("breach", enabled: true, priority: 75)
                ]
            };

            var r1 = OfflineModeRunner.Run(profile, OfflineScenarioCatalog.Get("endgame_expedition_breach_hybrid")!, seedOverride: 1337, buildRegistry: buildRegistry, guard: guard);
            var r2 = OfflineModeRunner.Run(profile, OfflineScenarioCatalog.Get("endgame_expedition_breach_hybrid")!, seedOverride: 1337, buildRegistry: buildRegistry, guard: guard);
            var r3 = OfflineModeRunner.Run(profile, OfflineScenarioCatalog.Get("endgame_expedition_breach_hybrid")!, seedOverride: 1337, buildRegistry: buildRegistry, guard: guard);

            Assert(!string.IsNullOrWhiteSpace(r1.NormalizedDigest), "NormalizedDigest must be non-empty");
            Assert(r1.NormalizedDigest == r2.NormalizedDigest && r2.NormalizedDigest == r3.NormalizedDigest,
                $"NormalizedDigest mismatch across 3 identical replays: {r1.NormalizedDigest} / {r2.NormalizedDigest} / {r3.NormalizedDigest}");
            Assert(r1.Status == r2.Status && r2.Status == r3.Status && r1.Status == ModeRunStatus.Completed,
                "Status must be identically Completed across all 3 replays");
            Assert(r1.EndReasonCode == r2.EndReasonCode && r2.EndReasonCode == r3.EndReasonCode,
                "EndReasonCode must be identical across all 3 replays");
            Assert(r1.Timeline.Count == r2.Timeline.Count && r2.Timeline.Count == r3.Timeline.Count && r1.Timeline.Count > 0,
                "Timeline counts must match across all 3 replays");

            for (int i = 0; i < r1.Timeline.Count; i++)
            {
                var a = r1.Timeline[i];
                var b = r2.Timeline[i];
                var c = r3.Timeline[i];
                Assert(a.Tick == b.Tick && b.Tick == c.Tick
                    && a.ZoneCode == b.ZoneCode && b.ZoneCode == c.ZoneCode
                    && a.SelectedKind == b.SelectedKind && b.SelectedKind == c.SelectedKind
                    && a.SelectedId == b.SelectedId && b.SelectedId == c.SelectedId
                    && a.Action == b.Action && b.Action == c.Action
                    && a.Outcome == b.Outcome && b.Outcome == c.Outcome,
                    $"Timeline decision divergence at index {i}");
            }

            Assert(r1.MechanicOutcomes.Count == r2.MechanicOutcomes.Count && r2.MechanicOutcomes.Count == r3.MechanicOutcomes.Count,
                "MechanicOutcomes count mismatch across replays");
            for (int i = 0; i < r1.MechanicOutcomes.Count; i++)
            {
                var m1 = r1.MechanicOutcomes[i];
                var m2 = r2.MechanicOutcomes[i];
                var m3 = r3.MechanicOutcomes[i];
                Assert(m1.MechanicId == m2.MechanicId && m2.MechanicId == m3.MechanicId
                    && m1.Status == m2.Status && m2.Status == m3.Status
                    && m1.EventsProcessed == m2.EventsProcessed && m2.EventsProcessed == m3.EventsProcessed
                    && m1.ProgressCurrent == m2.ProgressCurrent && m2.ProgressCurrent == m3.ProgressCurrent
                    && m1.ProgressTarget == m2.ProgressTarget && m2.ProgressTarget == m3.ProgressTarget
                    && m1.Metrics.Count == m2.Metrics.Count && m2.Metrics.Count == m3.Metrics.Count,
                    $"MechanicOutcome mismatch for '{m1.MechanicId}'");
                foreach (var kv in m1.Metrics)
                {
                    Assert(m2.Metrics.TryGetValue(kv.Key, out var v2) && Math.Abs(kv.Value - v2) < 1e-6
                        && m3.Metrics.TryGetValue(kv.Key, out var v3) && Math.Abs(kv.Value - v3) < 1e-6,
                        $"Metric '{kv.Key}' mismatch for '{m1.MechanicId}'");
                }
            }

            Assert(guard.RealBackendAccessCount == 0, "Determinism replay must have zero real backend access");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestRunProfileStorePresetsCrudRecoveryImportExportAndValidation()
    {
        var dir = CreateTempDir();
        try
        {
            var buildRegistry = new BuildProfileRegistry(Path.Combine(dir, "builds"));
            var profilesDir = Path.Combine(dir, "run-profiles");
            var store = new RunProfileStore(profilesDir, buildRegistry);

            // 1. Verify all 4 Deadeye presets exist and reference verified deadeye_leveling
            string[] expectedPresets =
            [
                RunProfileStore.PresetCampaignId,
                RunProfileStore.PresetEndgameExpeditionId,
                RunProfileStore.PresetEndgameBreachId,
                RunProfileStore.PresetEndgameHybridId
            ];
            var listed = store.List();
            Assert(listed.Count == 4, $"Expected 4 seeded presets, got {listed.Count}");
            foreach (var presetId in expectedPresets)
            {
                var p = store.Get(presetId);
                Assert(p is not null && p.IsPreset && p.BuildProfileId == "deadeye_leveling",
                    $"Preset '{presetId}' missing or invalid BuildProfileId");
            }
            Assert(buildRegistry.GetProfile("deadeye_leveling") is not null, "deadeye_leveling build profile must exist");

            // 2. Duplicate -> edit -> save -> set active -> simulate restart with fresh RunProfileStore
            var (dupVal, dup) = store.Duplicate(RunProfileStore.PresetCampaignId, "锐眼终局方案");
            Assert(dupVal.Valid && dup is not null && !dup.IsPreset && dup.Id != RunProfileStore.PresetCampaignId,
                "Duplicate must create a non-preset deep copy with a unique ID");

            dup!.ModeId = "endgame";
            dup.CampaignProfileId = null;
            dup.ModeSettings = ModeRegistry.GetDefaultSettings("endgame");
            dup.Mechanics =
            [
                BuildMechanicConfig("expedition", enabled: true, priority: 92),
                BuildMechanicConfig("breach", enabled: true, priority: 48)
            ];
            var (saveVal, saved) = store.CreateOrUpdate(dup);
            Assert(saveVal.Valid && saved is not null, "Saving edited duplicated profile must succeed");
            Assert(store.SetActiveProfileId(saved!.Id).Valid, "SetActiveProfileId must succeed");

            var reloaded = new RunProfileStore(profilesDir, buildRegistry);
            Assert(reloaded.GetActiveProfileId() == saved.Id,
                $"Restart recovery active profile mismatch: expected '{saved.Id}', got '{reloaded.GetActiveProfileId()}'");
            var recovered = reloaded.Get(saved.Id);
            Assert(recovered is not null && recovered.ModeId == "endgame" && recovered.Name == "锐眼终局方案",
                "Restart recovery lost saved profile fields");
            Assert(recovered!.Mechanics.Any(m => m.Id == "expedition" && m.Enabled && m.Priority == 92)
                && recovered.Mechanics.Any(m => m.Id == "breach" && m.Enabled && m.Priority == 48),
                "Restart recovery lost mechanic enablement or priorities");

            // 3. Rename & Delete (normal profile + built-in preset deletion persists across restart)
            var (renVal, renamed) = reloaded.Rename(saved.Id, "锐眼终局已重命名");
            Assert(renVal.Valid && renamed is not null && renamed.Name == "锐眼终局已重命名", "Rename must succeed");
            Assert(reloaded.Delete(saved.Id), "Deleting custom profile must return true");
            Assert(reloaded.Get(saved.Id) is null && reloaded.List().Count == 4,
                "Deleting custom profile must not affect other profiles");

            Assert(reloaded.Delete(RunProfileStore.PresetEndgameBreachId), "Deleting a built-in preset must succeed");
            var afterPresetDel = new RunProfileStore(profilesDir, buildRegistry);
            Assert(afterPresetDel.Get(RunProfileStore.PresetEndgameBreachId) is null && afterPresetDel.List().Count == 3,
                "Deleted preset must stay deleted across store restart while other presets remain intact");

            // 4. Export -> Import roundtrip (existing ID saved as copy, original preserved)
            var exportedJson = afterPresetDel.ExportJson(RunProfileStore.PresetEndgameExpeditionId);
            Assert(!string.IsNullOrWhiteSpace(exportedJson), "ExportJson must return valid JSON");
            var importRes = afterPresetDel.ImportJson(exportedJson!);
            Assert(importRes.Ok && importRes.SavedAsCopy
                && importRes.OriginalId == RunProfileStore.PresetEndgameExpeditionId
                && importRes.Profile is not null
                && importRes.Profile.Id != RunProfileStore.PresetEndgameExpeditionId
                && !importRes.Profile.IsPreset,
                "Importing an existing profile ID must save as a non-preset copy with a new unique ID");
            Assert(afterPresetDel.Get(RunProfileStore.PresetEndgameExpeditionId) is not null,
                "Original profile must be preserved after conflict import");

            // 5. Validation rejections with field-level Chinese errors
            RunProfile MakeValidCustom(string id = "valid_check_profile") => new()
            {
                SchemaVersion = RunProfile.CurrentSchemaVersion,
                Id = id,
                Name = "Valid Check Profile",
                ModeId = "endgame",
                BuildProfileId = "deadeye_leveling",
                ModeSettings = ModeRegistry.GetDefaultSettings("endgame"),
                Mechanics = [BuildMechanicConfig("expedition", enabled: true, priority: 80)]
            };

            void AssertValidationError(RunProfile bad, string expectedField, string expectedCode, string desc)
            {
                var res = afterPresetDel.Validate(bad);
                Assert(!res.Valid, $"Expected validation failure for {desc}");
                var match = res.Errors.FirstOrDefault(e =>
                    string.Equals(e.Field, expectedField, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(e.Code, expectedCode, StringComparison.OrdinalIgnoreCase));
                Assert(match is not null && !string.IsNullOrWhiteSpace(match.MessageZh),
                    $"Expected field '{expectedField}' code '{expectedCode}' with Chinese message for {desc}; got [{string.Join("; ", res.Errors.Select(e => $"{e.Field}:{e.Code}"))}]");
            }

            var badSchema = MakeValidCustom(); badSchema.SchemaVersion = 99;
            AssertValidationError(badSchema, "schemaVersion", "unsupported_schema_version", "future schemaVersion");

            var badBuild = MakeValidCustom(); badBuild.BuildProfileId = "unknown_build_xyz";
            AssertValidationError(badBuild, "buildProfileId", "unknown_build_profile", "unknown buildProfileId");

            var badMode = MakeValidCustom(); badMode.ModeId = "unknown_mode_xyz";
            AssertValidationError(badMode, "modeId", "unknown_mode", "unknown modeId");

            var badMech = MakeValidCustom(); badMech.Mechanics = [new RunMechanicConfig { Id = "fake_mechanic", Enabled = true, Priority = 50 }];
            AssertValidationError(badMech, "mechanics[fake_mechanic].id", "unknown_mechanic", "unknown mechanicId");

            var badPrio = MakeValidCustom(); badPrio.Mechanics = [BuildMechanicConfig("expedition", enabled: true, priority: 9999)];
            AssertValidationError(badPrio, "mechanics[expedition].priority", "out_of_range", "out-of-range priority");

            var badSetting = MakeValidCustom(); badSetting.Mechanics = [BuildMechanicConfig("expedition", enabled: true, priority: 80, ("maxRemnantRisk", ModeJson.Int(99)))];
            AssertValidationError(badSetting, "mechanics[expedition].settings.maxRemnantRisk", "out_of_range", "out-of-range mechanic setting");

            var badCompat = MakeValidCustom();
            badCompat.ModeId = "campaign";
            badCompat.CampaignProfileId = "act1_clearfell";
            badCompat.ModeSettings = ModeRegistry.GetDefaultSettings("campaign");
            badCompat.Mechanics = [BuildMechanicConfig("delirium", enabled: true, priority: 60)];
            AssertValidationError(badCompat, "mechanics[delirium].enabled", "incompatible_mode", "incompatible mode+mechanic");

            var badPathId = MakeValidCustom("../evil");
            AssertValidationError(badPathId, "id", "invalid_id", "path-traversal ID");

            var badScript = MakeValidCustom(); badScript.Name = "<script>alert(1)</script>";
            AssertValidationError(badScript, "name", "forbidden_code_pattern", "executable code string");

            // 6. Failed save must NOT overwrite previous valid file on disk
            var atomicValid = MakeValidCustom("atomic_guard_sample");
            atomicValid.Name = "Atomic Original Valid";
            var (atomicOk, _) = afterPresetDel.CreateOrUpdate(atomicValid);
            Assert(atomicOk.Valid, "Initial atomic guard profile save must succeed");
            var atomicPath = Path.Combine(profilesDir, "atomic_guard_sample.json");
            var beforeBytes = File.ReadAllText(atomicPath, Encoding.UTF8);

            var atomicBad = atomicValid.Clone();
            atomicBad.Name = "<script>alert(1)</script>";
            var (atomicFailVal, atomicFailProfile) = afterPresetDel.CreateOrUpdate(atomicBad);
            Assert(!atomicFailVal.Valid && atomicFailProfile is null, "Invalid update must be rejected");
            var afterBytes = File.ReadAllText(atomicPath, Encoding.UTF8);
            Assert(beforeBytes == afterBytes, "Failed save must not overwrite existing valid file on disk");

            // 7. Corrupt JSON file preserved untouched & reported while valid profiles still load cleanly
            var corruptPath = Path.Combine(profilesDir, "corrupt_sample.json");
            const string corruptContent = "{ broken json";
            File.WriteAllText(corruptPath, corruptContent, Encoding.UTF8);

            var storeWithCorrupt = new RunProfileStore(profilesDir, buildRegistry);
            Assert(File.Exists(corruptPath) && File.ReadAllText(corruptPath, Encoding.UTF8) == corruptContent,
                "Corrupt JSON file must be preserved untouched on disk");
            var corrupted = storeWithCorrupt.GetCorruptedFiles();
            Assert(corrupted.Any(c => c.FileName == "corrupt_sample.json"
                && !string.IsNullOrWhiteSpace(c.ErrorZh)
                && !string.IsNullOrWhiteSpace(c.ErrorEn)),
                "GetCorruptedFiles() must report corrupt_sample.json with recoverable bilingual error");
            Assert(storeWithCorrupt.Get("atomic_guard_sample") is not null
                && storeWithCorrupt.Get(RunProfileStore.PresetCampaignId) is not null,
                "Valid profiles must still load cleanly alongside corrupt file");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestSessionIsolationCancellationMidRunEditAndOfflineGuard()
    {
        var dir = CreateTempDir();
        try
        {
            var buildRegistry = new BuildProfileRegistry(Path.Combine(dir, "builds"));
            var store = new RunProfileStore(Path.Combine(dir, "profiles"), buildRegistry);
            var hybridScenario = OfflineScenarioCatalog.Get("endgame_expedition_breach_hybrid")!;
            var cleanScenario = OfflineScenarioCatalog.Get("endgame_map_no_optional_events")!;

            // 1. StrictOfflineGuard: 0 during valid run, throws & increments immediately on forbidden attempt
            var probeGuard = new StrictOfflineGuard();
            var profileA = store.Get(RunProfileStore.PresetEndgameExpeditionId)!;
            var profileB = store.Get(RunProfileStore.PresetEndgameBreachId)!;

            var baseline = OfflineModeRunner.Run(profileA, cleanScenario, buildRegistry: buildRegistry, guard: probeGuard);
            Assert(baseline.RealBackendAccessCount == 0 && probeGuard.RealBackendAccessCount == 0,
                "Valid offline run must report RealBackendAccessCount == 0");

            var threwForbidden = false;
            try
            {
                probeGuard.RecordForbiddenRealBackendAttempt("test_probe");
            }
            catch (InvalidOperationException)
            {
                threwForbidden = true;
            }
            Assert(threwForbidden && probeGuard.RealBackendAccessCount == 1,
                "RecordForbiddenRealBackendAttempt must throw InvalidOperationException and increment counter");

            var threwAssert = false;
            try
            {
                probeGuard.AssertZeroRealBackendAccess();
            }
            catch (InvalidOperationException)
            {
                threwAssert = true;
            }
            Assert(threwAssert, "AssertZeroRealBackendAccess must throw once counter > 0");

            // 2. ModeSessionManager async cancellation via Stop()
            var guard = new StrictOfflineGuard();
            using var mgr = new ModeSessionManager(buildRegistry, guard);

            var task1 = mgr.StartAsync(profileA, hybridScenario, seed: 100, stepDelayMs: 40);
            Thread.Sleep(35);
            var stopInfo = mgr.Stop("manual_stop_test");
            var res1 = task1.GetAwaiter().GetResult();
            Assert(res1.Status == ModeRunStatus.Cancelled,
                $"Stopped Session 1 expected Cancelled, got {res1.Status}");
            Assert(!stopInfo.Running && !mgr.GetSessionInfo().Running,
                "Session manager must mark Running=false and release resources after Stop()");

            // 3. Active profile switch cancels Session 2 and NEVER overwrites Session 3
            var task2 = mgr.StartAsync(profileA, hybridScenario, seed: 101, stepDelayMs: 40);
            Thread.Sleep(35);
            var switched = mgr.OnActiveProfileSwitched(profileB.Id);
            Assert(switched, "OnActiveProfileSwitched should stop running session for different profile");
            var res3 = mgr.RunSynchronously(profileB, cleanScenario, seed: 102, stepDelayMs: 0);
            var res2 = task2.GetAwaiter().GetResult();

            Assert(res2.Status == ModeRunStatus.Cancelled,
                $"Preempted Session 2 expected Cancelled, got {res2.Status}");
            Assert(res3.Status == ModeRunStatus.Completed && res3.RunProfileId == profileB.Id,
                $"Session 3 for Profile B expected Completed, got {res3.Status}");
            var postSwitchInfo = mgr.GetSessionInfo();
            Assert(postSwitchInfo.LastResult is not null
                && postSwitchInfo.LastResult.SessionId == res3.SessionId
                && postSwitchInfo.LastResult.RunProfileId == profileB.Id,
                "Cancelled Session 2 must never overwrite Session 3's result");

            // 4. Mid-run profile mutation isolation: clone snapshot protects in-flight run; edits apply on next run
            var editable = new RunProfile
            {
                Id = "mid_run_edit_profile",
                Name = "Mid-Run Edit Profile",
                ModeId = "endgame",
                BuildProfileId = "deadeye_leveling",
                ModeSettings = ModeRegistry.GetDefaultSettings("endgame"),
                Mechanics =
                [
                    BuildMechanicConfig("expedition", enabled: true, priority: 90),
                    BuildMechanicConfig("breach", enabled: true, priority: 40)
                ]
            };
            Assert(store.CreateOrUpdate(editable).Validation.Valid, "Saving mid_run_edit_profile must succeed");

            var liveRef = store.Get("mid_run_edit_profile")!;
            var task4 = mgr.StartAsync(liveRef, hybridScenario, seed: 202601, stepDelayMs: 25);

            // Mutate BOTH the in-memory object passed in AND the persisted profile in store while Session 4 is running
            liveRef.Mechanics.First(m => m.Id == "expedition").Priority = 20;
            liveRef.Mechanics.First(m => m.Id == "breach").Priority = 95;
            Assert(store.CreateOrUpdate(liveRef).Validation.Valid, "Updating profile in store mid-run must succeed");

            var res4 = task4.GetAwaiter().GetResult();
            Assert(res4.Status == ModeRunStatus.Completed, $"Mid-run Session 4 expected Completed, got {res4.Status}");
            var firstMech4 = res4.Timeline.First(r => r.SelectedKind == DecisionCandidateKind.Mechanic).SelectedId;
            Assert(firstMech4 == "expedition",
                $"In-flight Session 4 must use original cloned snapshot (expedition first), got '{firstMech4}'");

            var res5 = mgr.RunSynchronously(store.Get("mid_run_edit_profile")!, hybridScenario, seed: 202601);
            Assert(res5.Status == ModeRunStatus.Completed, $"Next-run Session 5 expected Completed, got {res5.Status}");
            var firstMech5 = res5.Timeline.First(r => r.SelectedKind == DecisionCandidateKind.Mechanic).SelectedId;
            Assert(firstMech5 == "breach",
                $"Next run after edit must apply new priorities (breach first), got '{firstMech5}'");

            // 5. Exception cleanup: invalid run fails cleanly without leaving Running=true stuck
            var invalidProfile = profileA.Clone();
            invalidProfile.ModeId = "invalid_mode_crash";
            var threwInvalid = false;
            try
            {
                mgr.RunSynchronously(invalidProfile, cleanScenario);
            }
            catch (ArgumentException)
            {
                threwInvalid = true;
            }
            Assert(threwInvalid, "Invalid profile run must throw ArgumentException");
            var errInfo = mgr.GetSessionInfo();
            Assert(!errInfo.Running && !string.IsNullOrWhiteSpace(errInfo.Error),
                "Exception cleanup must reset Running=false and record error");
            var recoveryRun = mgr.RunSynchronously(profileB, cleanScenario, seed: 103);
            Assert(recoveryRun.Status == ModeRunStatus.Completed, "Session manager must recover cleanly after exception");

            // 6. Zone transition clears zone-scoped mechanic state while preserving campaign goals
            var campOptProfile = new RunProfile
            {
                Id = "test_zone_clear_camp",
                Name = "Campaign Zone Cleanup",
                ModeId = "campaign",
                BuildProfileId = "deadeye_leveling",
                CampaignProfileId = "act1_clearfell",
                ModeSettings = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase)
                {
                    ["campaignProfileId"] = ModeJson.String("act1_clearfell"),
                    ["allowOptionalMechanics"] = ModeJson.Bool(true),
                    ["stopOnUnknownZone"] = ModeJson.Bool(true),
                    ["maxZoneTicks"] = ModeJson.Int(40)
                },
                Mechanics = [BuildMechanicConfig("expedition", enabled: true, priority: 80)]
            };
            var zoneCleanupScenario = new OfflineScenario
            {
                Id = "custom_zone_cleanup_campaign",
                NameEn = "Zone Cleanup Campaign",
                NameZh = "区域切换状态清理剧情",
                RecommendedModeId = "campaign",
                InitialZoneCode = "G1_town",
                DefaultSeed = 505,
                MaxTicks = 15,
                TickStepMs = 1000,
                Events =
                [
                    new ScenarioEvent { EventId = "zc_1", Tick = 1, ZoneCode = "G1_town", Kind = "mode_objective", TargetId = "town_goal", LabelEn = "Town Goal 1", LabelZh = "营地目标 1" },
                    new ScenarioEvent
                    {
                        EventId = "zc_2",
                        Tick = 2,
                        ZoneCode = "G1_town",
                        Kind = "mechanic_discover",
                        MechanicId = "expedition",
                        Data = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["explosivesAvailable"] = ModeJson.Int(3),
                            ["blastStages"] = ModeJson.Int(3),
                            ["remnantRisk"] = ModeJson.Int(3),
                            ["hasLogbook"] = ModeJson.Bool(true)
                        }
                    },
                    new ScenarioEvent { EventId = "zc_3", Tick = 3, ZoneCode = "G1_2", Kind = "zone_enter", LabelEn = "Entered G1_2", LabelZh = "进入 G1_2" },
                    new ScenarioEvent { EventId = "zc_4", Tick = 4, ZoneCode = "G1_2", Kind = "mode_objective", TargetId = "g1_2_goal", LabelEn = "Clearfell Goal 2", LabelZh = "清林目标 2" }
                ]
            };
            var zoneRes = mgr.RunSynchronously(campOptProfile, zoneCleanupScenario, seed: 505);
            Assert(zoneRes.Status == ModeRunStatus.Completed && zoneRes.ZoneTransitions == 1,
                $"Zone cleanup campaign expected Completed with 1 transition, got {zoneRes.Status} ({zoneRes.ZoneTransitions})");
            Assert(zoneRes.PreservedCampaignGoals.Count == 2 && zoneRes.PreservedCampaignGoals.Contains("Town Goal 1"),
                "Campaign goals from previous zone must be preserved across zone transition");
            var abortedExp = RequireMechanicOutcome(zoneRes, "expedition");
            Assert(abortedExp.Status == MechanicOutcomeStatus.Skipped && abortedExp.Metrics.GetValueOrDefault("zoneAbortedCount") == 1,
                $"In-progress Expedition must be cleared on zone exit (status={abortedExp.Status})");
            Assert(guard.RealBackendAccessCount == 0, "Zero real backend access expected");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void TestModesApiServerOfflineEndpointsE2E()
    {
        var apiDir = CreateTempDir();
        var port = GetFreeLoopbackPort();
        try
        {
            var settings = RadarSettings.Load(Path.Combine(apiDir, "radar_settings.json"));
            var watched = new WatchedEntities(Path.Combine(apiDir, "watched.json"));
            var pathing = new PathingTargets(Path.Combine(apiDir, "pathing.json"));
            var rules = new AutoRuleEngine(Path.Combine(apiDir, "rules.json"));
            var buildRegistry = new BuildProfileRegistry(Path.Combine(apiDir, "config", "builds"));
            var treeRepo = new PassiveTreeRepository(Path.Combine(apiDir, "config", "passive-tree"));
            var runProfileStore = new RunProfileStore(Path.Combine(apiDir, "config", "run-profiles"), buildRegistry);

            using var api = new ApiServer(
                () => RadarState.Empty,
                watched,
                settings,
                pathing,
                rules,
                scripts: null,
                port: port,
                strategy: null,
                buildRegistry: buildRegistry,
                treeRepository: treeRepo,
                runProfileStore: runProfileStore);
            api.Start();

            using var http = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}") };

            // 1. GET /modes HTML
            var modesHtmlResp = http.GetAsync("/modes").GetAwaiter().GetResult();
            Assert(modesHtmlResp.IsSuccessStatusCode, $"GET /modes failed: {(int)modesHtmlResp.StatusCode}");
            var modesHtml = modesHtmlResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            Assert(modesHtml.Contains("离线模拟", StringComparison.Ordinal)
                && modesHtml.Contains("/api/modes/catalog", StringComparison.Ordinal),
                "GET /modes HTML must contain '离线模拟' and '/api/modes/catalog'");

            // 2. GET /api/modes/catalog
            var catJson = http.GetStringAsync("/api/modes/catalog").GetAwaiter().GetResult();
            using (var doc = JsonDocument.Parse(catJson))
            {
                var r = doc.RootElement;
                Assert(r.GetProperty("modes").GetArrayLength() == 4, "Catalog must return 4 modes");
                Assert(r.GetProperty("mechanics").GetArrayLength() == 8, "Catalog must return 8 mechanics");
                Assert(r.GetProperty("scenarios").GetArrayLength() == 10, "Catalog must return 10 scenarios");
                Assert(r.GetProperty("offlineOnly").GetBoolean(), "Catalog must assert offlineOnly=true");
                var hasDeadeye = r.GetProperty("buildProfiles").EnumerateArray()
                    .Any(b => string.Equals(b.GetProperty("id").GetString(), "deadeye_leveling", StringComparison.OrdinalIgnoreCase));
                Assert(hasDeadeye, "Catalog buildProfiles must include deadeye_leveling");
            }

            // 3. GET /api/modes/profiles -> 4 presets
            var profsJson = http.GetStringAsync("/api/modes/profiles").GetAwaiter().GetResult();
            using (var doc = JsonDocument.Parse(profsJson))
            {
                Assert(doc.RootElement.GetProperty("profiles").GetArrayLength() == 4,
                    "GET /api/modes/profiles must return 4 Deadeye presets");
            }

            // 4. Full First Acceptance Path via HTTP API:
            //    Step 1: POST /api/modes/profile/duplicate
            var dupResp = http.PostAsync("/api/modes/profile/duplicate",
                new StringContent("{\"id\":\"preset_deadeye_campaign\",\"newName\":\"锐眼终局\"}", Encoding.UTF8, "application/json"))
                .GetAwaiter().GetResult();
            Assert(dupResp.IsSuccessStatusCode, $"POST /api/modes/profile/duplicate failed: {(int)dupResp.StatusCode}");
            string dupId;
            using (var doc = JsonDocument.Parse(dupResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()))
            {
                var r = doc.RootElement;
                Assert(r.GetProperty("ok").GetBoolean(), "Duplicate response ok must be true");
                var p = r.GetProperty("profile");
                dupId = p.GetProperty("id").GetString()!;
                Assert(!string.IsNullOrWhiteSpace(dupId) && p.GetProperty("name").GetString() == "锐眼终局" && !p.GetProperty("isPreset").GetBoolean(),
                    "Duplicated profile metadata mismatch");
            }

            string BuildEndgameProfilePayload(string id, string name, int expPrio, int breachPrio) =>
                JsonSerializer.Serialize(new
                {
                    schemaVersion = 1,
                    id,
                    name,
                    modeId = "endgame",
                    buildProfileId = "deadeye_leveling",
                    campaignProfileId = (string?)null,
                    modeSettings = new
                    {
                        minMapClearPct = 80,
                        bossRequired = true,
                        requireAllEnabledMechanics = false,
                        maxMapTicks = 60
                    },
                    mechanics = new object[]
                    {
                        new
                        {
                            id = "expedition",
                            enabled = true,
                            priority = expPrio,
                            settings = new { maxRemnantRisk = 6, prioritizeLogbooks = true, minExplosivesToCommit = 2 }
                        },
                        new
                        {
                            id = "breach",
                            enabled = true,
                            priority = breachPrio,
                            settings = new { minTimeRemainingSec = 15, targetSplinterThreshold = 10, abortOnLowStability = true }
                        }
                    }
                });

            //    Step 2: POST /api/modes/profile (endgame, expedition 90 > breach 40)
            var saveAResp = http.PostAsync("/api/modes/profile",
                new StringContent(BuildEndgameProfilePayload(dupId, "锐眼终局", 90, 40), Encoding.UTF8, "application/json"))
                .GetAwaiter().GetResult();
            Assert(saveAResp.IsSuccessStatusCode, $"POST /api/modes/profile (A) failed: {(int)saveAResp.StatusCode}");
            using (var doc = JsonDocument.Parse(saveAResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()))
            {
                Assert(doc.RootElement.GetProperty("ok").GetBoolean()
                    && doc.RootElement.GetProperty("profile").GetProperty("modeId").GetString() == "endgame",
                    "POST /api/modes/profile (A) did not persist endgame mode");
            }

            //    Step 3: POST /api/modes/active
            var actResp = http.PostAsync("/api/modes/active",
                new StringContent($"{{\"id\":\"{dupId}\"}}", Encoding.UTF8, "application/json"))
                .GetAwaiter().GetResult();
            Assert(actResp.IsSuccessStatusCode, $"POST /api/modes/active failed: {(int)actResp.StatusCode}");
            using (var doc = JsonDocument.Parse(actResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()))
            {
                Assert(doc.RootElement.GetProperty("ok").GetBoolean()
                    && doc.RootElement.GetProperty("activeProfileId").GetString() == dupId,
                    "POST /api/modes/active did not set activeProfileId");
            }

            //    Step 4: POST /api/modes/run -> Run A (expedition first, realBackendAccessCount == 0)
            var runReqJson = $"{{\"profileId\":\"{dupId}\",\"scenarioId\":\"endgame_expedition_breach_hybrid\",\"seed\":202601}}";
            var runAResp = http.PostAsync("/api/modes/run",
                new StringContent(runReqJson, Encoding.UTF8, "application/json"))
                .GetAwaiter().GetResult();
            Assert(runAResp.IsSuccessStatusCode, $"POST /api/modes/run (A) failed: {(int)runAResp.StatusCode}");
            string runAJson;
            using (var doc = JsonDocument.Parse(runAResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()))
            {
                var r = doc.RootElement;
                Assert(r.GetProperty("ok").GetBoolean(), "Run A ok must be true");
                var res = r.GetProperty("result");
                Assert(res.GetProperty("status").GetString() == "Completed", $"Run A status mismatch: {res.GetProperty("status")}");
                Assert(res.GetProperty("realBackendAccessCount").GetInt32() == 0, "Run A realBackendAccessCount must be 0");
                var firstMechA = res.GetProperty("timeline").EnumerateArray()
                    .First(t => string.Equals(t.GetProperty("selectedKind").GetString(), "Mechanic", StringComparison.OrdinalIgnoreCase))
                    .GetProperty("selectedId").GetString();
                Assert(firstMechA == "expedition", $"Run A expected expedition first, got '{firstMechA}'");
                runAJson = res.GetRawText();
            }

            //    Step 5: POST /api/modes/profile swapping priority (breach 90 > expedition 40)
            var saveBResp = http.PostAsync("/api/modes/profile",
                new StringContent(BuildEndgameProfilePayload(dupId, "锐眼终局", 40, 90), Encoding.UTF8, "application/json"))
                .GetAwaiter().GetResult();
            Assert(saveBResp.IsSuccessStatusCode, $"POST /api/modes/profile (B) failed: {(int)saveBResp.StatusCode}");

            //    Step 6: POST /api/modes/run -> Run B (breach first, realBackendAccessCount == 0)
            var runBResp = http.PostAsync("/api/modes/run",
                new StringContent(runReqJson, Encoding.UTF8, "application/json"))
                .GetAwaiter().GetResult();
            Assert(runBResp.IsSuccessStatusCode, $"POST /api/modes/run (B) failed: {(int)runBResp.StatusCode}");
            string runBJson;
            using (var doc = JsonDocument.Parse(runBResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()))
            {
                var r = doc.RootElement;
                Assert(r.GetProperty("ok").GetBoolean(), "Run B ok must be true");
                var res = r.GetProperty("result");
                Assert(res.GetProperty("status").GetString() == "Completed", $"Run B status mismatch: {res.GetProperty("status")}");
                Assert(res.GetProperty("realBackendAccessCount").GetInt32() == 0, "Run B realBackendAccessCount must be 0");
                var firstMechB = res.GetProperty("timeline").EnumerateArray()
                    .First(t => string.Equals(t.GetProperty("selectedKind").GetString(), "Mechanic", StringComparison.OrdinalIgnoreCase))
                    .GetProperty("selectedId").GetString();
                Assert(firstMechB == "breach", $"Run B expected breach first, got '{firstMechB}'");
                runBJson = res.GetRawText();
            }

            //    Step 7: POST /api/modes/compare comparing Run A vs Run B
            var compareBody = $"{{\"runA\":{runAJson},\"runB\":{runBJson},\"labelA\":\"Exp>Breach\",\"labelB\":\"Breach>Exp\"}}";
            var cmpResp = http.PostAsync("/api/modes/compare",
                new StringContent(compareBody, Encoding.UTF8, "application/json"))
                .GetAwaiter().GetResult();
            Assert(cmpResp.IsSuccessStatusCode, $"POST /api/modes/compare failed: {(int)cmpResp.StatusCode}");
            using (var doc = JsonDocument.Parse(cmpResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()))
            {
                var c = doc.RootElement.TryGetProperty("comparison", out var wrapped) ? wrapped : doc.RootElement;
                Assert(c.GetProperty("firstDivergentTick").GetInt32() >= 0, "Compare must detect firstDivergentTick >= 0");
                var orderA = c.GetProperty("mechanicOrderA").EnumerateArray().Select(e => e.GetString()!).ToList();
                var orderB = c.GetProperty("mechanicOrderB").EnumerateArray().Select(e => e.GetString()!).ToList();
                Assert(orderA.Count >= 2 && orderB.Count >= 2 && orderA[0] == "expedition" && orderB[0] == "breach" && !orderA.SequenceEqual(orderB),
                    $"Compare mechanic orders must diverge: [{string.Join(",", orderA)}] vs [{string.Join(",", orderB)}]");
                Assert(c.GetProperty("differencesZh").GetArrayLength() > 0, "Compare differencesZh must be non-empty");
            }

            // 5. Rename, Export, Import (conflict saves as copy), Stop, Session, Delete & 400 validation errors
            var renResp = http.PostAsync("/api/modes/profile/rename",
                new StringContent($"{{\"id\":\"{dupId}\",\"name\":\"锐眼终局改名\"}}", Encoding.UTF8, "application/json"))
                .GetAwaiter().GetResult();
            Assert(renResp.IsSuccessStatusCode, $"POST /api/modes/profile/rename failed: {(int)renResp.StatusCode}");
            using (var doc = JsonDocument.Parse(renResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()))
            {
                Assert(doc.RootElement.GetProperty("ok").GetBoolean()
                    && doc.RootElement.GetProperty("profile").GetProperty("name").GetString() == "锐眼终局改名",
                    "Rename response mismatch");
            }

            var exportResp = http.GetAsync($"/api/modes/profile/export?id={Uri.EscapeDataString(dupId)}").GetAwaiter().GetResult();
            Assert(exportResp.IsSuccessStatusCode, $"GET /api/modes/profile/export failed: {(int)exportResp.StatusCode}");
            var exportedRaw = exportResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            Assert(exportedRaw.Contains(dupId, StringComparison.Ordinal), "Exported JSON must contain profile id");

            var importResp = http.PostAsync("/api/modes/profile/import",
                new StringContent(exportedRaw, Encoding.UTF8, "application/json"))
                .GetAwaiter().GetResult();
            Assert(importResp.IsSuccessStatusCode, $"POST /api/modes/profile/import failed: {(int)importResp.StatusCode}");
            string importedCopyId;
            using (var doc = JsonDocument.Parse(importResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()))
            {
                var r = doc.RootElement;
                Assert(r.GetProperty("ok").GetBoolean() && r.GetProperty("savedAsCopy").GetBoolean(),
                    "Conflict import must return ok=true & savedAsCopy=true");
                importedCopyId = r.GetProperty("profile").GetProperty("id").GetString()!;
                Assert(importedCopyId != dupId, "Conflict import must assign a new unique id");
            }

            var stopResp = http.PostAsync("/api/modes/stop", new StringContent("{}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Assert(stopResp.IsSuccessStatusCode, $"POST /api/modes/stop failed: {(int)stopResp.StatusCode}");

            var sessJson = http.GetStringAsync("/api/modes/session").GetAwaiter().GetResult();
            using (var doc = JsonDocument.Parse(sessJson))
            {
                var r = doc.RootElement;
                Assert(!r.GetProperty("session").GetProperty("running").GetBoolean(), "Session should not be running");
                Assert(r.GetProperty("history").GetArrayLength() >= 2, "Session history should contain at least 2 runs");
            }

            var delCopyResp = http.DeleteAsync($"/api/modes/profile?id={Uri.EscapeDataString(importedCopyId)}").GetAwaiter().GetResult();
            Assert(delCopyResp.IsSuccessStatusCode, $"DELETE imported copy failed: {(int)delCopyResp.StatusCode}");
            var delDupResp = http.DeleteAsync($"/api/modes/profile?id={Uri.EscapeDataString(dupId)}").GetAwaiter().GetResult();
            Assert(delDupResp.IsSuccessStatusCode, $"DELETE duplicated profile failed: {(int)delDupResp.StatusCode}");

            // 400 validation errors: unsupported schemaVersion & incompatible mechanic
            var badSchemaResp = http.PostAsync("/api/modes/profile",
                new StringContent("{\"schemaVersion\":99,\"id\":\"bad_schema_http\",\"name\":\"Bad Schema\",\"modeId\":\"endgame\",\"buildProfileId\":\"deadeye_leveling\"}", Encoding.UTF8, "application/json"))
                .GetAwaiter().GetResult();
            Assert(badSchemaResp.StatusCode == HttpStatusCode.BadRequest,
                $"Expected 400 on schemaVersion=99, got {(int)badSchemaResp.StatusCode}");
            using (var doc = JsonDocument.Parse(badSchemaResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()))
            {
                var r = doc.RootElement;
                Assert(!r.GetProperty("ok").GetBoolean()
                    && r.GetProperty("errors").EnumerateArray().Any(e => e.GetProperty("field").GetString() == "schemaVersion" && !string.IsNullOrWhiteSpace(e.GetProperty("messageZh").GetString())),
                    "400 response must include field-level schemaVersion Chinese error");
            }

            var badCompatResp = http.PostAsync("/api/modes/profile",
                new StringContent("{\"schemaVersion\":1,\"id\":\"bad_compat_http\",\"name\":\"Bad Compat\",\"modeId\":\"campaign\",\"buildProfileId\":\"deadeye_leveling\",\"campaignProfileId\":\"act1_clearfell\",\"mechanics\":[{\"id\":\"delirium\",\"enabled\":true,\"priority\":60}]}", Encoding.UTF8, "application/json"))
                .GetAwaiter().GetResult();
            Assert(badCompatResp.StatusCode == HttpStatusCode.BadRequest,
                $"Expected 400 on incompatible campaign+delirium, got {(int)badCompatResp.StatusCode}");
            using (var doc = JsonDocument.Parse(badCompatResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()))
            {
                var r = doc.RootElement;
                Assert(!r.GetProperty("ok").GetBoolean()
                    && r.GetProperty("errors").EnumerateArray().Any(e => e.GetProperty("field").GetString() == "mechanics[delirium].enabled" && !string.IsNullOrWhiteSpace(e.GetProperty("messageZh").GetString())),
                    "400 response must include field-level mechanics[delirium].enabled Chinese error");
            }
        }
        finally { Directory.Delete(apiDir, true); }
    }

    private static void TestCoreRegressionsCoexistenceUnderOfflineIsolation()
    {
        var dir = CreateTempDir();
        var port = GetFreeLoopbackPort();
        try
        {
            var guard = new StrictOfflineGuard();
            var buildsDir = Path.Combine(dir, "config", "builds");
            var treeDir = Path.Combine(dir, "config", "passive-tree");
            var runProfilesDir = Path.Combine(dir, "config", "run-profiles");

            // 1. BuildEngine: deadeye_leveling evaluation
            var buildRegistry = new BuildProfileRegistry(buildsDir);
            var deadeye = buildRegistry.GetProfile("deadeye_leveling");
            Assert(deadeye is not null && BuildProfileRegistry.ValidateProfile(deadeye).Count == 0,
                "deadeye_leveling build profile must load and validate cleanly");
            var advisor = new BuildAdvisor();
            var starter = SimulatedCharacterFactory.CreateDeadeyeScenario(deadeye!, "act1_starter");
            var plan = advisor.Evaluate(deadeye!, starter);
            Assert(plan.AvailableNow.Any(r => r.GemId == "lightning_rod"),
                "BuildAdvisor must recommend lightning_rod for deadeye act1_starter");

            // 2. RunProfileStore + OfflineModeRunner coexistence under StrictOfflineGuard
            var runProfileStore = new RunProfileStore(runProfilesDir, buildRegistry);
            var expPreset = runProfileStore.Get(RunProfileStore.PresetEndgameExpeditionId)!;
            var modeRun = OfflineModeRunner.Run(
                expPreset,
                OfflineScenarioCatalog.Get("endgame_expedition_breach_hybrid")!,
                buildRegistry: buildRegistry,
                guard: guard);
            Assert(modeRun.Status == ModeRunStatus.Completed && modeRun.RealBackendAccessCount == 0,
                "OfflineModeRunner must complete preset run with zero real backend access");

            // 3. OfflineSimulatorRuntime + SnapshotRecorder + SessionReplayRuntime roundtrip
            var fixedUtc = new DateTime(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc);
            var jsonlPath = Path.Combine(dir, "coexist_replay.jsonl");
            var sim = new OfflineSimulatorRuntime(SimScenarios.ClearfellCampaign(), fixedUtc);
            using (var recorder = new SnapshotRecorder(jsonlPath, "coexist_sanity"))
            {
                recorder.Record(sim.GetSnapshot(), 0);
                sim.StepTime(200);
                recorder.Record(sim.GetSnapshot(), 200);
            }
            var replay = SessionReplayRuntime.LoadFromFile(jsonlPath, initialUtc: fixedUtc);
            Assert(replay.GetSnapshot().AreaCode == "G1_town" && replay.GetSummary().TotalFrames == 2,
                "SnapshotReplay roundtrip must restore G1_town with 2 recorded frames");

            // 4. PassiveTree 1.0.0 + Deadeye preset + ApiServer coexistence (/passive-tree, /modes, /api/build/profiles)
            var treeRepo = new PassiveTreeRepository(treeDir);
            var tree = treeRepo.GetTree("1.0.0");
            Assert(tree.Nodes.Count == 5593, $"Expected 5593 PassiveTree 1.0.0 nodes, got {tree.Nodes.Count}");
            var treePreset = PassiveTreeSimulator.CreateDeadeyeLevelingPreset(tree);
            var treeReport = PassiveTreeStatAggregator.Evaluate(tree, treePreset);
            Assert(treeReport.Validation.Valid && treeReport.Points.AscendancyUsed == 6,
                "Deadeye PassiveTree preset must validate cleanly with 6 ascendancy points");

            var settings = RadarSettings.Load(Path.Combine(dir, "radar_settings.json"));
            var watched = new WatchedEntities(Path.Combine(dir, "watched.json"));
            var pathing = new PathingTargets(Path.Combine(dir, "pathing.json"));
            var rules = new AutoRuleEngine(Path.Combine(dir, "rules.json"));
            using var api = new ApiServer(
                () => RadarState.Empty,
                watched,
                settings,
                pathing,
                rules,
                scripts: null,
                port: port,
                strategy: null,
                buildRegistry: buildRegistry,
                treeRepository: treeRepo,
                runProfileStore: runProfileStore);
            api.Start();

            using var http = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}") };
            var treeHtml = http.GetStringAsync("/passive-tree").GetAwaiter().GetResult();
            Assert(treeHtml.Contains("/api/tree/data", StringComparison.OrdinalIgnoreCase),
                "/passive-tree HTML must remain intact");
            var modesHtml = http.GetStringAsync("/modes").GetAwaiter().GetResult();
            Assert(modesHtml.Contains("/api/modes/catalog", StringComparison.OrdinalIgnoreCase),
                "/modes HTML must coexist with /passive-tree");
            var buildProfilesJson = http.GetStringAsync("/api/build/profiles").GetAwaiter().GetResult();
            Assert(buildProfilesJson.Contains("deadeye_leveling", StringComparison.OrdinalIgnoreCase),
                "/api/build/profiles must coexist cleanly");

            Assert(guard.RealBackendAccessCount == 0, "Zero real backend access expected in coexistence sanity check");
            guard.AssertZeroRealBackendAccess();
        }
        finally { Directory.Delete(dir, true); }
    }

    private sealed class StaticSnapshotRuntime(ScriptGameSnapshot snapshot, IClock? clock = null) : IScriptRuntime
    {
        public RecordingScriptInput MockInput { get; } = new();
        public IScriptInput Input => MockInput;
        public IClock Clock => clock ?? SystemClock.Instance;
        public bool AutoRulesEnabled { get; set; } = true;
        public ScriptGameSnapshot GetSnapshot() => snapshot;
        public void SetScriptPathHighlight(List<(int X, int Y)>? path, string? label) { }
    }

    private sealed class ConcurrencyProbingInput : IScriptInput
    {
        private int _inFlight;
        private int _maxConcurrent;
        private int _totalCalls;

        public int MaxConcurrent => Volatile.Read(ref _maxConcurrent);
        public int TotalCalls => Volatile.Read(ref _totalCalls);

        private void Probe()
        {
            Interlocked.Increment(ref _totalCalls);
            var cur = Interlocked.Increment(ref _inFlight);
            while (true)
            {
                var prev = Volatile.Read(ref _maxConcurrent);
                if (cur <= prev || Interlocked.CompareExchange(ref _maxConcurrent, cur, prev) == prev)
                    break;
            }
            Thread.Sleep(2);
            Interlocked.Decrement(ref _inFlight);
        }

        public void KeyDown(ushort vk) => Probe();
        public void KeyUp(ushort vk) => Probe();
        public void Tap(ushort vk, int holdMs, CancellationToken ct) => Probe();
        public void MouseMove(int screenX, int screenY) => Probe();
        public void MouseDown(MouseButton button) => Probe();
        public void MouseUp(MouseButton button) => Probe();
        public void MouseClick(int screenX, int screenY, MouseButton button, int holdMs, CancellationToken ct) => Probe();
        public void ReleaseAll() => Probe();
    }

    private sealed class LowHpTriggerRuntime(OfflineSimulatorRuntime inner, Func<bool> injectLowHp) : IScriptRuntime
    {
        public IClock Clock => inner.Clock;
        public IScriptInput Input => inner.Input;
        public bool AutoRulesEnabled
        {
            get => inner.AutoRulesEnabled;
            set => inner.AutoRulesEnabled = value;
        }

        public ScriptGameSnapshot GetSnapshot()
        {
            var snap = inner.GetSnapshot();
            if (injectLowHp() && snap.Vitals is { } v)
            {
                return snap with
                {
                    Vitals = new Poe2Live.Vitals(
                        HpCur: Math.Max(1, v.HpUnreserved / 4),
                        HpUnreserved: v.HpUnreserved,
                        ManaCur: v.ManaCur,
                        ManaUnreserved: v.ManaUnreserved,
                        EsCur: v.EsCur,
                        EsUnreserved: v.EsUnreserved),
                };
            }
            return snap;
        }

        public void SetScriptPathHighlight(List<(int X, int Y)>? path, string? label)
            => inner.SetScriptPathHighlight(path, label);
    }

    private static void TestCombatHazardDodgeDeathRespawnCornerNavAndMouseYield()
    {
        var clock = new VirtualClock(new DateTime(2026, 12, 19, 10, 0, 0, DateTimeKind.Utc));

        // ── 1. Ground Hazard Classification & Safe Walkable Dodge Target ──
        var w = 80;
        var h = 80;
        var walkable = new byte[w * h];
        Array.Fill(walkable, (byte)1);
        // Put a solid wall right behind the player on the west (x <= 18) so dodge MUST pick walkable open ground
        for (int y = 0; y < h; y++)
            for (int x = 0; x <= 18; x++)
                walkable[y * w + x] = 0;
        var terrain = new Poe2Live.TerrainData(walkable, w, h);

        var hazardDot = new Poe2Live.EntityDot(
            Id: 9001, Address: 0x1001, Grid: new NumVec2(24f, 40f), World: default,
            Category: Poe2Live.EntityCategory.Other, Metadata: "Metadata/Effects/Monsters/BossMeteorSlam",
            HpCur: 0, HpMax: 0, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.NonMonster, Opened: false,
            Scale: 1.2f);
        var friendlyDot = new Poe2Live.EntityDot(
            Id: 9002, Address: 0x1002, Grid: new NumVec2(22f, 40f), World: default,
            Category: Poe2Live.EntityCategory.Other, Metadata: "Metadata/Effects/Spells/LightningArrow",
            HpCur: 0, HpMax: 0, Poi: false, Reaction: 1, Rarity: Poe2Live.Rarity.NonMonster, Opened: false);
        var benignDot = new Poe2Live.EntityDot(
            Id: 9003, Address: 0x1003, Grid: new NumVec2(22f, 40f), World: default,
            Category: Poe2Live.EntityCategory.Other, Metadata: "Metadata/MiscellaneousObjects/Waypoint",
            HpCur: 0, HpMax: 0, Poi: true, Reaction: 0, Rarity: Poe2Live.Rarity.NonMonster, Opened: false);
        var monsterDot = new Poe2Live.EntityDot(
            Id: 9004, Address: 0x1004, Grid: new NumVec2(32f, 40f), World: default,
            Category: Poe2Live.EntityCategory.Monster, Metadata: "Metadata/Monsters/Bosses/CountGeonor",
            HpCur: 1000, HpMax: 1000, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.Unique, Opened: false,
            IsBoss: true, IsTargetable: true);

        Assert(WorldModel.TryClassifyGroundHazard(hazardDot, out var hRad, out var hWeight) && hRad >= 10f && hWeight >= 2.5f,
            "BossMeteorSlam should be classified as a high-threat ground hazard");
        Assert(!WorldModel.TryClassifyGroundHazard(friendlyDot, out _, out _),
            "Friendly player effect must NOT be classified as a ground hazard");
        Assert(!WorldModel.TryClassifyGroundHazard(benignDot, out _, out _),
            "Waypoint must NOT be classified as a ground hazard");

        // Regression: High-ID (0x40000001) ground explosion hazard vs benign ReviveIcon / Rain
        var highIdExplosion = new Poe2Live.EntityDot(
            Id: 0x40000001u, Address: 0x4001, Grid: new NumVec2(24f, 40f), World: default,
            Category: Poe2Live.EntityCategory.Other, Metadata: "Metadata/Effects/Monsters/Hag/WaterExplosionBall",
            HpCur: 0, HpMax: 0, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.NonMonster, Opened: false);
        var reviveIconDot = new Poe2Live.EntityDot(
            Id: 0x40000002u, Address: 0x4002, Grid: new NumVec2(22f, 40f), World: default,
            Category: Poe2Live.EntityCategory.Other, Metadata: "Metadata/MiscellaneousObjects/ReviveIcon",
            HpCur: 0, HpMax: 0, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.NonMonster, Opened: false);
        var rainDot = new Poe2Live.EntityDot(
            Id: 0x40000003u, Address: 0x4003, Grid: new NumVec2(22f, 40f), World: default,
            Category: Poe2Live.EntityCategory.Other, Metadata: "Metadata/Effects/Environment/Rain",
            HpCur: 0, HpMax: 0, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.NonMonster, Opened: false);
        Assert(WorldModel.TryClassifyGroundHazard(highIdExplosion, out var expRad, out var expWeight) && expRad >= 10f && expWeight >= 2.5f,
            $"High-ID (0x40000001) WaterExplosionBall must be classified as a high-threat ground hazard (rad={expRad}, weight={expWeight})");
        Assert(!WorldModel.TryClassifyGroundHazard(reviveIconDot, out _, out _),
            "Metadata/MiscellaneousObjects/ReviveIcon must NOT be classified as a ground hazard");
        Assert(!WorldModel.TryClassifyGroundHazard(rainDot, out _, out _),
            "Metadata/Effects/Environment/Rain must NOT be classified as a ground hazard");

        var world = new WorldModel(clock);
        var liveSnap = new ScriptGameSnapshot(
            InGame: true, IsFocused: true, AreaCode: "G1_15", AreaLevel: 16, AreaHash: 0xA115,
            MapVisible: false, PlayerGrid: new NumVec2(22f, 40f), PlayerWorld: default,
            PlayerName: "DeadeyeTest", PlayerLevel: 16,
            Vitals: new Poe2Live.Vitals(500, 500, 200, 200, 0, 0),
            Entities: [hazardDot, friendlyDot, benignDot, monsterDot],
            Landmarks: Array.Empty<Poe2Live.Landmark>(),
            Terrain: terrain, ExploredCount: 100, IsCellExplored: (_, _) => true,
            CameraMatrix: null, WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080);

        world.Update(new WorldFrameInput(
            true, new AreaIdentity("G1_15", 0xA115), 16, liveSnap.PlayerGrid, liveSnap.Vitals,
            liveSnap.Entities, liveSnap.Landmarks, liveSnap.Terrain, null, null));

        Assert(world.IsStandingInHazard(3.5f, out var worst) && worst.EntityId == 9001,
            "Player standing 2 units from BossMeteorSlam must be flagged in hazard");
        var dodgePlan = world.ComputeSafeDodgeTarget(18f, 3.5f);
        Assert(dodgePlan is not null, "ComputeSafeDodgeTarget must find a safe escape point");
        var tx = (int)MathF.Round(dodgePlan!.Value.TargetGrid.X);
        var ty = (int)MathF.Round(dodgePlan.Value.TargetGrid.Y);
        Assert(tx > 18 && terrain.IsWalkable(tx, ty),
            $"Dodge target ({tx},{ty}) must be walkable and not roll into the west wall");
        Assert((dodgePlan.Value.TargetGrid - hazardDot.Grid).Length() > hRad + 3.0f,
            "Dodge target must escape outside the hazard radius");

        // Verify HazardDodgePlugin preempts Combat in StrategyRunner (Band 2 > Band 4)
        var mockInput = new RecordingScriptInput();
        var arbiter = new InputArbiter(mockInput, clock);
        var hazardPlugin = new HazardDodgePlugin(clock);
        var dodgeRes = hazardPlugin.OnTick(liveSnap, world, arbiter, CancellationToken.None);
        Assert(dodgeRes.Handled && dodgeRes.Band == DecisionBand.HazardDodge && hazardPlugin.DodgeCount == 1,
            $"HazardDodgePlugin should dodge roll out of BossMeteorSlam: {dodgeRes.Summary}");
        Assert(mockInput.Actions.Any(e => e.Contains("Tap:0x20")),
            "HazardDodgePlugin should press Space (0x20) dodge roll");

        // ── 2. Death Detection & Resurrect Button Clicking (High-DPI Bilingual) ──
        var deadVitals = new Poe2Live.Vitals(0, 500, 200, 200, 0, 0);
        Assert(deadVitals.IsDead, "HpCur=0 with HpUnreserved=500 must report IsDead=true");
        Assert(!(new Poe2Live.Vitals(0, 0, 0, 0, 0, 0).IsDead), "Loading screen HpUnreserved=0 must NOT report IsDead");

        var resurrectDlg = new Poe2Live.ResurrectDialogInfo(
            IsOpen: true,
            Buttons:
            [
                new Poe2Live.UiNode(0x2001, "在城鎮復活", 980f, 1180f, 300f, 60f, true, 2),
                new Poe2Live.UiNode(0x2002, "在檢查點復活", 1280f, 1180f, 300f, 60f, true, 2),
            ],
            CanvasWidth: 2560f,
            CanvasHeight: 1600f);

        var deadSnap = liveSnap with { Vitals = deadVitals, ResurrectDialog = resurrectDlg };
        var deadEvents = world.Update(new WorldFrameInput(
            true, new AreaIdentity("G1_15", 0xA115), 16, deadSnap.PlayerGrid, deadSnap.Vitals,
            deadSnap.Entities, deadSnap.Landmarks, deadSnap.Terrain, null, null, resurrectDlg));
        Assert(deadEvents.Any(e => e.Kind == WorldEventKind.PlayerDied), "WorldModel must emit PlayerDied event");
        Assert(world.IsPlayerDead, "WorldModel.IsPlayerDead must be true");

        // AutoFlaskPlugin & DefaultArpgCombatRoutine must NOT fire while dead
        var flaskRules = new AutoRuleEngine(Path.Combine(CreateTempDir(), "rules_dead.json"));
        flaskRules.Enabled = true;
        var flaskPlugin = new AutoFlaskPlugin(flaskRules, clock);
        var flaskWhileDead = flaskPlugin.OnTick(deadSnap, world, arbiter, CancellationToken.None);
        Assert(!flaskWhileDead.Handled, "AutoFlaskPlugin must NOT drink flasks while dead");

        var combatRoutine = new DefaultArpgCombatRoutine();
        var navSvc = new NavigatorService(clock);
        var combatWhileDead = combatRoutine.EvaluateTick(deadSnap, world, arbiter, navSvc, CancellationToken.None);
        Assert(!combatWhileDead.Handled && combatWhileDead.Summary == "player_dead",
            $"CombatRoutine must abort while dead, got: {combatWhileDead.Summary}");

        // DeathRecoveryPlugin clicks Checkpoint button with exact High-DPI scaling (2560x1600 -> 1920x1080)
        var deathInput = new RecordingScriptInput();
        var deathArbiter = new InputArbiter(deathInput, clock);
        var deathPlugin = new DeathRecoveryPlugin(clock) { PreferCheckpoint = true };
        var resTick = deathPlugin.OnTick(deadSnap, world, deathArbiter, CancellationToken.None);
        Assert(resTick.Handled && resTick.Summary.Contains("在檢查點復活") && deathPlugin.ResurrectAttempts == 1,
            $"DeathRecoveryPlugin must click Checkpoint button: {resTick.Summary}");
        // Expected 16:9 uniform height-scaled center (1080 / 1600 = 0.675):
        // (1280 + 150) * 0.675 = 965.25 -> 965; (1180 + 30) * 0.675 = 816.75 -> 817
        Assert(deathInput.Actions.Any(e => e.Contains("Click:Left@965,817")),
            $"Expected uniform height-scaled checkpoint click at (965,817), got: {string.Join(" | ", deathInput.Actions)}");

        // Regression: PoE2 1.0.0c Traditional Chinese Resurrect ("在記錄點重生") + 16:9 uniform height scaling (1080 / 1600 = 0.675)
        var resurrectDlg100c = new Poe2Live.ResurrectDialogInfo(
            IsOpen: true,
            Buttons:
            [
                new Poe2Live.UiNode(0x901, "在記錄點重生", 1337f, 1170f, 169f, 40f, true, 3),
            ],
            CanvasWidth: 2560f,
            CanvasHeight: 1600f);
        var deadSnap100c = liveSnap with { Vitals = deadVitals, ResurrectDialog = resurrectDlg100c };
        var deathInput100c = new RecordingScriptInput();
        using var deathArbiter100c = new InputArbiter(deathInput100c, clock);
        var deathPlugin100c = new DeathRecoveryPlugin(clock) { PreferCheckpoint = true };
        var resTick100c = deathPlugin100c.OnTick(deadSnap100c, world, deathArbiter100c, CancellationToken.None);
        Assert(resTick100c.Handled && resTick100c.Summary.Contains("在記錄點重生") && deathPlugin100c.ResurrectAttempts == 1,
            $"DeathRecoveryPlugin must click PoE2 1.0.0c '在記錄點重生': {resTick100c.Summary}");
        var expectedX100c = (int)Math.Round((1337 + 84.5) * 0.675); // 960
        var expectedY100c = (int)Math.Round((1170 + 20.0) * 0.675); // 803
        Assert(expectedX100c == 960 && expectedY100c == 803, "Sanity check 16:9 uniform height scaling expected coords (960,803)");
        Assert(deathInput100c.Actions.Any(e => e.Contains($"Click:Left@{expectedX100c},{expectedY100c}")),
            $"Expected 16:9 uniform height-scaled click at (960,803), got: {string.Join(" | ", deathInput100c.Actions)}");
        Assert(!deathInput100c.Actions.Any(e => e.Contains("Click:Left@1066,")),
            $"Must NOT use broken 2560-width X=1066 scaling: {string.Join(" | ", deathInput100c.Actions)}");

        // Also verify "在記錄點重生" explicitly matches CheckpointPattern ahead of Town button
        var resurrectDlg100cBoth = new Poe2Live.ResurrectDialogInfo(
            IsOpen: true,
            Buttons:
            [
                new Poe2Live.UiNode(0x900, "在城鎮重生", 980f, 1170f, 169f, 40f, true, 3),
                new Poe2Live.UiNode(0x901, "在記錄點重生", 1337f, 1170f, 169f, 40f, true, 3),
            ],
            CanvasWidth: 2560f,
            CanvasHeight: 1600f);
        var deathInput100cBoth = new RecordingScriptInput();
        using var deathArbiter100cBoth = new InputArbiter(deathInput100cBoth, clock);
        var deathPlugin100cBoth = new DeathRecoveryPlugin(clock) { PreferCheckpoint = true };
        var resTick100cBoth = deathPlugin100cBoth.OnTick(liveSnap with { Vitals = deadVitals, ResurrectDialog = resurrectDlg100cBoth }, world, deathArbiter100cBoth, CancellationToken.None);
        Assert(resTick100cBoth.Handled && resTick100cBoth.Summary.Contains("在記錄點重生")
            && deathInput100cBoth.Actions.Any(e => e.Contains("Click:Left@960,803")),
            $"CheckpointPattern must prefer '在記錄點重生' (960,803) over '在城鎮重生': {resTick100cBoth.Summary}");

        // Cooldown prevents click spam on immediate next tick
        var resCooldown = deathPlugin.OnTick(deadSnap, world, deathArbiter, CancellationToken.None);
        Assert(resCooldown.Handled && resCooldown.Summary == "waiting_resurrect_cooldown" && deathPlugin.ResurrectAttempts == 1,
            "DeathRecoveryPlugin must honor click cooldown while preempting lower bands");

        // Fallback click after 2.5s when Resurrect UI text is unavailable
        var fallbackInput = new RecordingScriptInput();
        var fallbackArbiter = new InputArbiter(fallbackInput, clock);
        var fallbackPlugin = new DeathRecoveryPlugin(clock);
        var deadNoUiSnap = liveSnap with { Vitals = deadVitals, ResurrectDialog = Poe2Live.ResurrectDialogInfo.Closed };
        var waitUi = fallbackPlugin.OnTick(deadNoUiSnap, world, fallbackArbiter, CancellationToken.None);
        Assert(waitUi.Handled && waitUi.Summary == "waiting_resurrect_ui" && fallbackPlugin.ResurrectAttempts == 0,
            "Should wait before fallback click");
        clock.Advance(TimeSpan.FromMilliseconds(2600));
        var fbClick = fallbackPlugin.OnTick(deadNoUiSnap, world, fallbackArbiter, CancellationToken.None);
        Assert(fbClick.Handled && fbClick.Summary.StartsWith("resurrect_fallback_click") && fallbackPlugin.ResurrectAttempts == 1,
            $"Should perform fallback center click after delay: {fbClick.Summary}");

        // ── 3. Wall-Corner Clearance in A* & Corner-Safe Lookahead ──
        // Build an L-shaped corridor with a protruding 90° wall corner at (20..40, 20..40)
        var cw = 60;
        var ch = 60;
        var cornerMap = new byte[cw * ch];
        Array.Fill(cornerMap, (byte)1);
        for (int y = 20; y <= 45; y++)
            for (int x = 20; x <= 45; x++)
                cornerMap[y * cw + x] = 0;

        var clearance = AStarPathfinder.ComputeWallClearanceCost(cornerMap, cw, ch);
        Assert(clearance[19 * cw + 20] == 10, "Ring 1 wall-adjacent cell should have clearance cost 10");
        Assert(clearance[18 * cw + 20] == 4, "Ring 2 cell should have clearance cost 4");
        Assert(clearance[17 * cw + 20] == 1, "Ring 3 cell should have clearance cost 1");
        Assert(clearance[10 * cw + 10] == 0, "Open cell >=4 away from wall should have clearance cost 0");

        var clearedPath = AStarPathfinder.FindPath(cornerMap, cw, ch, 12, 30, 30, 12, clearance, dangerWeight: 1.5f);
        Assert(clearedPath is not null && clearedPath.Value.Points.Count > 5, "Wall-clearance A* must find path around L-corner");
        // Verify path does NOT hug the exact tight corner cell (19,19)
        Assert(!clearedPath!.Value.Points.Any(p => p.X == 19 && p.Y == 19),
            "Wall-clearance A* should route clear of the tight 90° wall corner (19,19)");
        Assert(!AStarPathfinder.HasClearLineOfSight(cornerMap, cw, ch, 15, 25, 25, 15, clearanceRadius: 1),
            "HasClearLineOfSight must reject diagonal line clipping the 90° wall corner");

        // Verify narrow 1-cell doorway is STILL traversable (soft penalty never blocks narrow passages!)
        var doorMap = new byte[30 * 30];
        Array.Fill(doorMap, (byte)1);
        for (int y = 0; y < 30; y++)
            if (y != 15) doorMap[y * 30 + 15] = 0;
        var doorClearance = AStarPathfinder.ComputeWallClearanceCost(doorMap, 30, 30);
        var doorPath = AStarPathfinder.FindPath(doorMap, 30, 30, 5, 15, 25, 15, doorClearance, dangerWeight: 1.5f);
        Assert(doorPath is not null && doorPath.Value.Points.Any(p => p.X == 15 && p.Y == 15),
            "Wall clearance must be a soft penalty and still pass through a 1-cell doorway");

        // ── 4. User Mouse Auto-Yield Tracker & InputArbiter Integration ──
        var tracker = new UserInputYieldTracker { Enabled = true, YieldDurationMs = 1500, MoveThresholdPx = 28 };
        var t0 = clock.UtcNow;
        tracker.RecordBotCursorMove(500, 500, t0);
        Assert(!tracker.Evaluate(505, 505, false, false, false, t0, out _, out _),
            "Tiny 5px jitter should NOT trigger manual yield");

        // User moves cursor 60px away -> immediate yield
        Assert(tracker.Evaluate(560, 500, false, false, false, t0.AddMilliseconds(50), out var newly, out var rem) && newly && rem >= 1400,
            "User moving mouse >= 28px must trigger immediate yield");

        // InputArbiter hooked to tracker yields non-survival actions while allowing Survival through
        var yieldClock = new VirtualClock(t0.AddMilliseconds(100));
        var yieldInput = new RecordingScriptInput();
        var yieldArbiter = new InputArbiter(
            yieldInput,
            yieldClock,
            isUserYielding: now => tracker.Evaluate(560, 500, false, false, false, now, out _, out _));

        Assert(!yieldArbiter.MouseClickWithPriority(800, 400, MouseButton.Left, 40, InputPriority.Navigation),
            "Navigation mouse click must yield while user controls mouse");
        Assert(!yieldArbiter.MouseClickWithPriority(800, 400, MouseButton.Right, 40, InputPriority.Combat),
            "Combat mouse click must yield while user controls mouse");
        Assert(yieldArbiter.TapWithPriority(0x31, 35, InputPriority.Survival),
            "Emergency Survival (flask/respawn) must still work during user mouse yield");

        // After 1600ms of user stillness, bot smoothly resumes
        yieldClock.Advance(TimeSpan.FromMilliseconds(1600));
        Assert(yieldArbiter.MouseClickWithPriority(800, 400, MouseButton.Left, 40, InputPriority.Navigation),
            "Navigation must automatically resume once user mouse yield cooldown expires");

        // Holding Alt immediately yields again even without mouse movement
        Assert(tracker.Evaluate(560, 500, false, false, altHeld: true, yieldClock.UtcNow, out var altNew, out _) && altNew,
            "Holding Alt must trigger instant manual override yield");

        // ── 5. No Jint MemoryLimitExceededException under heavy cumulative transient allocations (~90MB) ──
        var regDir = CreateTempDir();
        try
        {
            var memStorage = new ScriptStorage(Path.Combine(regDir, "mem"));
            var memMock = new MockScriptRuntime();
            using (var memEngine = new ScriptEngine(memMock, memStorage))
            {
                const string memStressJs = """
                    let checksum = 0;
                    for (let i = 0; i < 360; i++) {
                      const buf = new Uint8Array(262144);
                      buf[0] = i & 0xff;
                      buf[262143] = (i * 3) & 0xff;
                      checksum += buf[0] + buf[262143];
                    }
                    log("MEM_STRESS_OK:" + checksum);
                    """;
                Assert(memEngine.RunCode(memStressJs, "mem_limit_regression.js", dryRun: true),
                    "Failed to start heavy transient allocation script");
                Assert(memEngine.WaitForExit(15000), "Heavy transient allocation script timed out");
                var memStatus = memEngine.GetStatus();
                Assert(memStatus.LastError == null,
                    $"Heavy transient allocations (~90MB) must NOT throw MemoryLimitExceededException: {memStatus.LastError}");
                Assert(memStatus.Logs.Any(l => l.Message.Contains("MEM_STRESS_OK:")),
                    "Heavy transient allocation script should complete and emit MEM_STRESS_OK");
            }

            // ── 6. Unfocused NavApi.moveTo must NOT trigger false corner unstuck ──
            var openWalk = new byte[100 * 100];
            Array.Fill(openWalk, (byte)1);
            var openTerrain = new Poe2Live.TerrainData(openWalk, 100, 100);
            var unfocusedSnap = liveSnap with
            {
                IsFocused = false,
                Entities = Array.Empty<Poe2Live.EntityDot>(),
                Terrain = openTerrain,
            };
            var unfocusedClock = new VirtualClock(new DateTime(2026, 12, 19, 11, 0, 0, DateTimeKind.Utc));
            var unfocusedRuntime = new StaticSnapshotRuntime(unfocusedSnap, unfocusedClock);
            var navStorage = new ScriptStorage(Path.Combine(regDir, "unfocused_nav"));
            using (var navEngine = new ScriptEngine(unfocusedRuntime, navStorage))
            {
                const string unfocusedNavJs = """
                    const r1 = nav.moveTo(80, 80, { stuckTimeoutMs: 50, timeoutMs: 250 });
                    const r2 = nav.moveTo(80, 80, { stuckTimeoutMs: 50, timeoutMs: 10000 });
                    log("UNFOCUSED_NAV_DONE:" + r1.reason + "," + r2.reason);
                    """;
                Assert(navEngine.RunCode(unfocusedNavJs, "unfocused_nav_regression.js", dryRun: false),
                    "Failed to start unfocused nav.moveTo regression script");
                Assert(navEngine.WaitForExit(10000), "Unfocused nav.moveTo regression script timed out");
                var navStatus = navEngine.GetStatus();
                Assert(navStatus.LastError == null,
                    $"Unfocused nav.moveTo script error: {navStatus.LastError}");
                Assert(navStatus.Logs.Any(l => l.Message.Contains("UNFOCUSED_NAV_DONE:")),
                    "Expected UNFOCUSED_NAV_DONE log entry");
                Assert(!navStatus.Logs.Any(l => l.Message.Contains("检测到墙角卡位")),
                    $"Unfocused NavApi.moveTo must NOT trigger false corner unstuck: {string.Join(" | ", navStatus.Logs.Select(l => l.Message))}");
                Assert(unfocusedRuntime.MockInput.Actions.Count == 0,
                    $"Unfocused NavApi.moveTo must send ZERO OS inputs, sent: {unfocusedRuntime.MockInput.Actions.Count}");
            }
        }
        finally
        {
            Directory.Delete(regDir, true);
        }

        arbiter.Dispose();
        deathArbiter.Dispose();
        fallbackArbiter.Dispose();
        yieldArbiter.Dispose();
    }

    private sealed class MockAutoLoginHost : IAutoLoginHost
    {
        private readonly object _lock = new();
        private bool _processRunning;
        private bool _charSelected;
        private bool _inGame;

        public bool SimulateCaptcha { get; set; }
        public Func<Poe2Live.LoginUiSnapshot?>? LoginUiProvider { get; set; }
        public int WindowX { get; set; } = 100;
        public int WindowY { get; set; } = 50;
        public int WindowWidth { get; set; } = 1920;
        public int WindowHeight { get; set; } = 1080;
        public int ResizeCalls { get; private set; }
        public int MoveCalls { get; private set; }
        public int LastMovedX { get; private set; }
        public int LastMovedY { get; private set; }
        public bool LaunchCalled { get; private set; }
        public string? LaunchedExePath { get; private set; }
        public string? LaunchedArgs { get; private set; }
        public int FocusCount { get; private set; }
        public int ClearCount { get; private set; }
        public int EnterCount { get; private set; }
        public List<(int X, int Y)> Clicks { get; } = [];
        public List<string> TypedTexts { get; } = [];

        public bool IsGameProcessRunning()
        {
            lock (_lock) return _processRunning;
        }

        public bool FileExists(string path) => !string.IsNullOrWhiteSpace(path);

        public void LaunchGame(string exePath, string args)
        {
            lock (_lock)
            {
                LaunchCalled = true;
                LaunchedExePath = exePath;
                LaunchedArgs = args;
                _processRunning = true;
            }
        }

        public bool TryGetGameWindowRect(out nint hwnd, out int x, out int y, out int w, out int h)
        {
            lock (_lock)
            {
                if (!_processRunning)
                {
                    hwnd = 0;
                    x = y = w = h = 0;
                    return false;
                }

                hwnd = (nint)0x12345;
                x = WindowX;
                y = WindowY;
                w = WindowWidth;
                h = WindowHeight;
                return true;
            }
        }

        public bool ResizeWindow(nint hwnd, int clientWidth, int clientHeight)
        {
            lock (_lock)
            {
                if (hwnd == 0)
                    return false;
                ResizeCalls++;
                WindowWidth = clientWidth;
                WindowHeight = clientHeight;
                return true;
            }
        }

        public bool FocusWindow(nint hwnd)
        {
            lock (_lock)
            {
                FocusCount++;
                return hwnd != 0;
            }
        }

        public bool IsInGame()
        {
            lock (_lock) return _inGame;
        }

        public bool HasCaptchaOrTwoFactorPrompt() => SimulateCaptcha;

        public Poe2Live.LoginUiSnapshot? ReadLoginUi() => LoginUiProvider?.Invoke();

        public void MoveMouse(int screenX, int screenY)
        {
            lock (_lock)
            {
                MoveCalls++;
                LastMovedX = screenX;
                LastMovedY = screenY;
            }
        }

        public void Click(int screenX, int screenY)
        {
            lock (_lock)
            {
                Clicks.Add((screenX, screenY));
                var localX = screenX - WindowX;
                var localY = screenY - WindowY;
                if (localX >= 1200 && localY < 750)
                    _charSelected = true;
                if (_charSelected && localY >= 880)
                    _inGame = true;
            }
        }

        public void SelectAllAndClear(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            lock (_lock) ClearCount++;
        }

        public void TypeText(string text, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            lock (_lock) TypedTexts.Add(text);
        }

        public void PressEnter(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            lock (_lock)
            {
                EnterCount++;
                if (_charSelected || Clicks.Count >= 4)
                    _inGame = true;
            }
        }

        public void Sleep(int ms, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
        }
    }

    private static void AssertNoSecretInAutoLoginStatus(AutoLoginStatusSnapshot status, string secret, string context)
    {
        Assert(!(status.MessageEn ?? string.Empty).Contains(secret, StringComparison.Ordinal),
            $"{context}: MessageEn leaked plaintext secret");
        Assert(!(status.MessageZh ?? string.Empty).Contains(secret, StringComparison.Ordinal),
            $"{context}: MessageZh leaked plaintext secret");
        Assert(!(status.LastError ?? string.Empty).Contains(secret, StringComparison.Ordinal),
            $"{context}: LastError leaked plaintext secret");

        foreach (var entry in status.Logs)
        {
            Assert(!(entry ?? string.Empty).Contains(secret, StringComparison.Ordinal),
                $"{context}: Logs entry leaked plaintext secret");
        }

        var serialized = JsonSerializer.Serialize(status);
        Assert(!serialized.Contains(secret, StringComparison.Ordinal),
            $"{context}: serialized AutoLoginStatusSnapshot leaked plaintext secret");
    }

    private static void TestAutoLoginDpapiStateMachineAndApiE2E()
    {
        const string secret = "SuperSecret!Poe2#2026_TestOnly";
        const string testEmail = "deadeye.test@example.com";
        const string fakeExePath = @"C:\FakeGames\Path of Exile 2\PathOfExile.exe";

        var dir = CreateTempDir();
        try
        {
            // ── 1. DPAPI Encryption & On-Disk Zero Plaintext Leak ──
            var protectedSecret = DpapiSecretBox.Protect(secret);
            Assert(protectedSecret.StartsWith("DPAPI:", StringComparison.Ordinal),
                "DpapiSecretBox.Protect output must start with 'DPAPI:'");
            Assert(!protectedSecret.Contains(secret, StringComparison.Ordinal),
                "DpapiSecretBox.Protect output must not contain plaintext secret");
            var roundtripped = DpapiSecretBox.Unprotect(protectedSecret);
            Assert(roundtripped == secret, "DpapiSecretBox.Unprotect must roundtrip exact plaintext");

            var tempConfigPath = Path.Combine(dir, "auto_login.json");
            var cfg = AutoLoginConfig.Load(tempConfigPath);
            cfg.GameExePath = fakeExePath;
            cfg.AccountEmail = testEmail;
            cfg.CharacterName = "TestDeadeye";
            cfg.CharacterSlotIndex = 1;
            cfg.AutoLaunchIfNotRunning = true;
            cfg.AutoSelectCharacter = true;
            cfg.SetPassword(secret);
            cfg.Save();

            var rawJson = File.ReadAllText(tempConfigPath, Encoding.UTF8);
            Assert(!rawJson.Contains(secret, StringComparison.Ordinal),
                "Persisted auto_login.json must NEVER contain plaintext password");
            Assert(rawJson.Contains("DPAPI:", StringComparison.Ordinal),
                "Persisted auto_login.json must contain DPAPI-encrypted password");

            var reloaded = AutoLoginConfig.Load(tempConfigPath);
            Assert(reloaded.HasPassword, "Reloaded AutoLoginConfig must report HasPassword=true");
            Assert(reloaded.TryGetDecryptedPassword(out var decoded) && decoded == secret,
                "Reloaded AutoLoginConfig must decrypt back to exact plaintext secret");
            var safeDto = reloaded.ToSafeDto();
            Assert(safeDto.HasPassword && !string.IsNullOrWhiteSpace(safeDto.PasswordMask),
                "ToSafeDto must expose HasPassword=true and non-empty PasswordMask");
            Assert(!JsonSerializer.Serialize(safeDto).Contains(secret, StringComparison.Ordinal),
                "Serialized AutoLoginConfigDto must never contain plaintext secret");

            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

            // ── 2. Full State Machine with Mock IAutoLoginHost ──
            var mockHost = new MockAutoLoginHost();
            using (var svc = new AutoLoginService(reloaded, mockHost))
            {
                var flowSw = Stopwatch.StartNew();
                var (started, startErr, _) = svc.Start(dryRun: false);
                Assert(started, $"AutoLoginService.Start(dryRun: false) failed: {startErr}");

                svc.WaitForCompletionAsync(timeoutCts.Token).GetAwaiter().GetResult();
                flowSw.Stop();
                Assert(flowSw.ElapsedMilliseconds < 1500,
                    $"Full mocked AutoLoginService flow must complete under 1500ms, took {flowSw.ElapsedMilliseconds}ms");
                var status = svc.GetStatus();

                Assert(status.State == nameof(AutoLoginState.InGame),
                    $"Expected final state InGame, got '{status.State}' (err='{status.LastError}')");
                Assert(status.ProgressPct == 100,
                    $"Expected ProgressPct=100, got {status.ProgressPct}");
                Assert(!status.Running, "Completed auto-login must report Running=false");

                Assert(mockHost.LaunchCalled && mockHost.LaunchedExePath == fakeExePath,
                    "Mock host must have observed LaunchGame with configured exe path");
                Assert(mockHost.FocusCount >= 1, "Mock host must have observed FocusWindow");
                Assert(mockHost.TypedTexts.Contains(testEmail),
                    "Mock host must have typed account email");
                Assert(mockHost.TypedTexts.Contains(secret),
                    "Mock host must have typed decrypted password");
                Assert(mockHost.Clicks.Any(c => c.X >= 800 && c.X <= 1120 && c.Y >= 680 && c.Y <= 780),
                    $"Mock host must have clicked Login button; clicks: {string.Join(", ", mockHost.Clicks)}");
                Assert(mockHost.Clicks.Any(c => c.X >= 1300 && c.Y >= 150 && c.Y <= 800),
                    $"Mock host must have clicked Character slot; clicks: {string.Join(", ", mockHost.Clicks)}");
                Assert(mockHost.Clicks.Any(c => c.X >= 1300 && c.Y >= 850) || mockHost.EnterCount > 0,
                    "Mock host must have clicked Play button or pressed Enter");

                AssertNoSecretInAutoLoginStatus(status, secret, "FullMockFlow");
            }

            // ── 3. CAPTCHA / 2FA Safety Pause ──
            var captchaHost = new MockAutoLoginHost { SimulateCaptcha = true };
            using (var captchaSvc = new AutoLoginService(reloaded, captchaHost))
            {
                var (started, startErr, _) = captchaSvc.Start(dryRun: false);
                Assert(started, $"CAPTCHA AutoLoginService.Start failed: {startErr}");

                captchaSvc.WaitForCompletionAsync(timeoutCts.Token).GetAwaiter().GetResult();
                var captchaStatus = captchaSvc.GetStatus();

                Assert(captchaStatus.State == nameof(AutoLoginState.PausedForCaptchaOr2FA),
                    $"Expected PausedForCaptchaOr2FA, got '{captchaStatus.State}' (err='{captchaStatus.LastError}')");
                Assert(!captchaStatus.Running, "CAPTCHA pause must leave Running=false");
                Assert(!captchaHost.IsInGame(), "CAPTCHA pause must stop without entering the game");
                AssertNoSecretInAutoLoginStatus(captchaStatus, secret, "CaptchaPause");
            }

            // ── 4. Dry-Run Isolation ──
            var dryGuardHost = new MockAutoLoginHost();
            using (var drySvc = new AutoLoginService(reloaded, dryGuardHost))
            {
                var (started, startErr, _) = drySvc.Start(dryRun: true);
                Assert(started, $"Dry-run AutoLoginService.Start failed: {startErr}");

                drySvc.WaitForCompletionAsync(timeoutCts.Token).GetAwaiter().GetResult();
                var dryStatus = drySvc.GetStatus();

                Assert(dryStatus.DryRun, "Dry-run status must report DryRun=true");
                Assert(dryStatus.State == nameof(AutoLoginState.InGame),
                    $"Expected dry-run final state InGame, got '{dryStatus.State}' (err='{dryStatus.LastError}')");
                Assert(!dryGuardHost.LaunchCalled && dryGuardHost.Clicks.Count == 0 && dryGuardHost.TypedTexts.Count == 0,
                    "Dry-run must remain isolated and never invoke live host actions");
                AssertNoSecretInAutoLoginStatus(dryStatus, secret, "DryRun");
            }

            // ── 4b. Window Size Mismatch Guard ──
            var guardConfigPath = Path.Combine(dir, "window_guard_auto_login.json");
            var guardCfg = AutoLoginConfig.Load(guardConfigPath);
            Assert(guardCfg.RequiredWindowWidth == 1920 && guardCfg.RequiredWindowHeight == 1080
                && guardCfg.WindowSizeTolerancePx == 8 && guardCfg.EnforceWindowSize && !guardCfg.AutoResizeWindow,
                "AutoLoginConfig default window size guard settings mismatch");
            guardCfg.GameExePath = fakeExePath;
            guardCfg.AccountEmail = testEmail;
            guardCfg.CharacterName = "TestDeadeye";
            guardCfg.CharacterSlotIndex = 1;
            guardCfg.AutoLaunchIfNotRunning = true;
            guardCfg.AutoSelectCharacter = true;
            guardCfg.RequiredWindowWidth = 1920;
            guardCfg.RequiredWindowHeight = 1080;
            guardCfg.EnforceWindowSize = true;
            guardCfg.AutoResizeWindow = false;
            guardCfg.SetPassword(secret);
            guardCfg.Save();

            var mismatchHost = new MockAutoLoginHost { WindowWidth = 1280, WindowHeight = 800 };
            using (var guardSvc = new AutoLoginService(guardCfg, mismatchHost))
            {
                var (started, startErr, _) = guardSvc.Start(dryRun: false);
                Assert(started, $"Window size guard AutoLoginService.Start failed: {startErr}");

                guardSvc.WaitForCompletionAsync(timeoutCts.Token).GetAwaiter().GetResult();
                var guardStatus = guardSvc.GetStatus();

                Assert(guardStatus.State == nameof(AutoLoginState.Failed),
                    $"Expected window size mismatch final state Failed, got '{guardStatus.State}' (err='{guardStatus.LastError}')");
                Assert(!guardStatus.Running, "Window size mismatch failure must leave Running=false");
                Assert(mismatchHost.Clicks.Count == 0,
                    $"Window size mismatch guard must perform zero clicks; clicks={mismatchHost.Clicks.Count}");
                Assert(mismatchHost.TypedTexts.Count == 0,
                    $"Window size mismatch guard must perform zero TypeText calls; typed={mismatchHost.TypedTexts.Count}");
                Assert(mismatchHost.ResizeCalls == 0,
                    $"Window size mismatch guard with AutoResizeWindow=false must not resize; resizeCalls={mismatchHost.ResizeCalls}");

                var msgEn = guardStatus.MessageEn ?? string.Empty;
                var msgZh = guardStatus.MessageZh ?? string.Empty;
                Assert(msgEn.Contains("1280x800", StringComparison.Ordinal) && msgEn.Contains("1920x1080", StringComparison.Ordinal),
                    $"Window size mismatch MessageEn must mention '1280x800' and '1920x1080', got: '{msgEn}'");
                Assert(msgZh.Contains("1280×800", StringComparison.Ordinal) && msgZh.Contains("1920×1080", StringComparison.Ordinal),
                    $"Window size mismatch MessageZh must mention '1280×800' and '1920×1080', got: '{msgZh}'");
                AssertNoSecretInAutoLoginStatus(guardStatus, secret, "WindowSizeMismatchGuard");
            }

            // ── 4c. Auto-Resize Window Recovery ──
            guardCfg.AutoResizeWindow = true;
            using (var resizeSvc = new AutoLoginService(guardCfg, mismatchHost))
            {
                var (started, startErr, _) = resizeSvc.Start(dryRun: false);
                Assert(started, $"Auto-resize AutoLoginService.Start failed: {startErr}");

                resizeSvc.WaitForCompletionAsync(timeoutCts.Token).GetAwaiter().GetResult();
                var resizeStatus = resizeSvc.GetStatus();

                Assert(mismatchHost.ResizeCalls >= 1,
                    $"Expected ResizeWindow to be invoked at least once, got {mismatchHost.ResizeCalls}");
                Assert(mismatchHost.WindowWidth == 1920 && mismatchHost.WindowHeight == 1080,
                    $"Expected mock window to be resized to 1920x1080, got {mismatchHost.WindowWidth}x{mismatchHost.WindowHeight}");
                Assert(resizeStatus.State == nameof(AutoLoginState.InGame),
                    $"Expected auto-resize recovery final state InGame, got '{resizeStatus.State}' (err='{resizeStatus.LastError}')");
                Assert(resizeStatus.ProgressPct == 100,
                    $"Expected auto-resize recovery ProgressPct=100, got {resizeStatus.ProgressPct}");
                Assert(!resizeStatus.Running, "Auto-resize recovery must leave Running=false");
                Assert(mismatchHost.IsInGame(), "Auto-resize recovery must enter the game");
                AssertNoSecretInAutoLoginStatus(resizeStatus, secret, "AutoResizeRecovery");
            }

            // ── 4d. Interactive Calibration & Visual Cursor Test ──
            var calibConfigPath = Path.Combine(dir, "calib_auto_login.json");
            var calibCfg = AutoLoginConfig.Load(calibConfigPath);
            var calibHost = new MockAutoLoginHost
            {
                WindowX = 100,
                WindowY = 50,
                WindowWidth = 1920,
                WindowHeight = 1080,
            };
            calibHost.LaunchGame(fakeExePath, string.Empty);

            using (var calibSvc = new AutoLoginService(calibCfg, calibHost))
            {
                var emailPick = calibSvc.CaptureCursorForTarget("email", 100 + 960, 50 + 702);
                Assert(emailPick.Ok, $"CaptureCursorForTarget('email') failed: {emailPick.Error}");
                Assert(emailPick.PixelX == 960 && emailPick.PixelY == 702,
                    $"CaptureCursorForTarget('email') expected Pixel=(960, 702), got ({emailPick.PixelX}, {emailPick.PixelY})");
                Assert(Math.Abs(emailPick.RatioX - 0.50) < 0.001 && Math.Abs(emailPick.RatioY - 0.65) < 0.001,
                    $"CaptureCursorForTarget('email') expected Ratio=(0.50, 0.65), got ({emailPick.RatioX:F4}, {emailPick.RatioY:F4})");

                var char1Pick = calibSvc.CaptureCursorForTarget("char1", 100 + 1536, 50 + 270);
                Assert(char1Pick.Ok, $"CaptureCursorForTarget('char1') failed: {char1Pick.Error}");
                var char2Pick = calibSvc.CaptureCursorForTarget("char2", 100 + 1536, 50 + 378);
                Assert(char2Pick.Ok, $"CaptureCursorForTarget('char2') failed: {char2Pick.Error}");
                Assert(Math.Abs(calibCfg.CharRowStepY - 0.10) < 0.001,
                    $"CaptureCursorForTarget('char1'/'char2') expected CharRowStepY ~0.10, got {calibCfg.CharRowStepY:F4}");
                if (char2Pick.Config is not null)
                {
                    Assert(Math.Abs(char2Pick.Config.CharRowStepY - 0.10) < 0.001,
                        $"CaptureCursorForTarget('char2') DTO expected CharRowStepY ~0.10, got {char2Pick.Config.CharRowStepY:F4}");
                }

                var outsidePick = calibSvc.CaptureCursorForTarget("email", 5, 5);
                Assert(!outsidePick.Ok,
                    "CaptureCursorForTarget('email', 5, 5) outside window must return Ok=false");

                var clicksBeforeTest = calibHost.Clicks.Count;
                var testPoint = calibSvc.TestPoint("email");
                Assert(testPoint.Ok, $"TestPoint('email') failed: {testPoint.Error}");
                Assert(testPoint.ScreenX == 1060 && testPoint.ScreenY == 752,
                    $"TestPoint('email') expected Screen=(1060, 752), got ({testPoint.ScreenX}, {testPoint.ScreenY})");
                Assert(testPoint.LocalX == 960 && testPoint.LocalY == 702,
                    $"TestPoint('email') expected Local=(960, 702), got ({testPoint.LocalX}, {testPoint.LocalY})");
                Assert(calibHost.MoveCalls >= 1 && calibHost.LastMovedX == 1060 && calibHost.LastMovedY == 752,
                    $"TestPoint('email') expected MoveMouse(1060, 752), calls={calibHost.MoveCalls}, last=({calibHost.LastMovedX}, {calibHost.LastMovedY})");
                Assert(calibHost.Clicks.Count == clicksBeforeTest,
                    $"TestPoint('email') must not click; before={clicksBeforeTest}, after={calibHost.Clicks.Count}");
            }

            // ── 4e. Live Memory UI Coordinate Resolution, Legacy Migration, Error Fast-Fail & Unlock 2FA Pause ──
            var liveEmailNode = new Poe2Live.UiNode(0x1001, "username_textbox", 1151f, 1019f, 542f, 62f, true, 2);
            var livePassNode = new Poe2Live.UiNode(0x1002, "password_textbox", 1151f, 1109f, 542f, 62f, true, 2);
            var liveLoginNode = new Poe2Live.UiNode(0x1003, "login_button", 1078f, 1280f, 689f, 145f, true, 2);
            var (pxEmail, pyEmail) = Poe2Live.UiNodeToClientPixel(liveEmailNode, 1920, 1080, 1600f);
            var (pxPass, pyPass) = Poe2Live.UiNodeToClientPixel(livePassNode, 1920, 1080, 1600f);
            var (pxLogin, pyLogin) = Poe2Live.UiNodeToClientPixel(liveLoginNode, 1920, 1080, 1600f);
            Assert(pxEmail == 960 && pyEmail == 709, $"UiNodeToClientPixel email expected (960,709), got ({pxEmail},{pyEmail})");
            Assert(pxPass == 960 && pyPass == 770, $"UiNodeToClientPixel password expected (960,770), got ({pxPass},{pyPass})");
            Assert(pxLogin == 960 && pyLogin == 913, $"UiNodeToClientPixel login expected (960,913), got ({pxLogin},{pyLogin})");

            // Legacy uncalibrated (0.53 / 0.60 / 0.67) file migrates automatically to live-measured PoE2 ratios
            var legacyCfgPath = Path.Combine(dir, "legacy_auto_login.json");
            File.WriteAllText(legacyCfgPath,
                "{\"emailFieldX\":0.5,\"emailFieldY\":0.53,\"passwordFieldX\":0.5,\"passwordFieldY\":0.6,\"loginButtonX\":0.5,\"loginButtonY\":0.67}");
            var migratedCfg = AutoLoginConfig.Load(legacyCfgPath);
            Assert(Math.Abs(migratedCfg.EmailFieldY - 0.6563) < 0.001 &&
                   Math.Abs(migratedCfg.PasswordFieldY - 0.7125) < 0.001 &&
                   Math.Abs(migratedCfg.LoginButtonY - 0.8453) < 0.001,
                $"Legacy guessed defaults must auto-migrate to measured PoE2 ratios; got ({migratedCfg.EmailFieldY},{migratedCfg.PasswordFieldY},{migratedCfg.LoginButtonY})");

            // Memory UI overrides ratios on arbitrary window sizes AND fast-fails on PoE2 error dialog
            var memErrCfg = AutoLoginConfig.Load(Path.Combine(dir, "mem_err_login.json"));
            memErrCfg.GameExePath = fakeExePath;
            memErrCfg.AccountEmail = testEmail;
            memErrCfg.SetPassword(secret);
            memErrCfg.EnforceWindowSize = true;
            memErrCfg.AutoResizeWindow = false;
            var memErrHost = new MockAutoLoginHost
            {
                WindowX = 100,
                WindowY = 50,
                WindowWidth = 2560, // Non-1920x1080 ultrawide — allowed because live memory UI is present!
                WindowHeight = 1080,
            };
            memErrHost.LoginUiProvider = () =>
            {
                if (memErrHost.Clicks.Count < 3)
                    return new Poe2Live.LoginUiSnapshot(true, false, liveEmailNode, livePassNode, liveLoginNode, false, false, null, null, null, null, Array.Empty<Poe2Live.UiNode>());
                return new Poe2Live.LoginUiSnapshot(true, false, liveEmailNode, livePassNode, liveLoginNode, false, false, "登入錯誤", "該帳號不存在。", null, null, Array.Empty<Poe2Live.UiNode>());
            };
            using (var memErrSvc = new AutoLoginService(memErrCfg, memErrHost))
            {
                var errSw = Stopwatch.StartNew();
                var res = memErrSvc.Start(dryRun: false);
                Assert(res.Ok, $"Memory-UI error-dialog test Start failed: {res.Error}");
                memErrSvc.WaitForCompletionAsync().GetAwaiter().GetResult();
                errSw.Stop();
                var st = memErrSvc.GetStatus();
                Assert(st.State == nameof(AutoLoginState.Failed), $"Expected Failed on PoE2 login error modal, got {st.State}");
                Assert(st.MessageZh.Contains("該帳號不存在") && st.MessageEn.Contains("登入錯誤"),
                    $"Expected PoE2 modal error text in status; got en='{st.MessageEn}' zh='{st.MessageZh}'");
                Assert(memErrHost.Clicks.Count == 3, $"Should stop immediately after login click without clicking character select; clicks={memErrHost.Clicks.Count}");
                Assert(memErrHost.Clicks[0] == (100 + 960, 50 + 709) &&
                       memErrHost.Clicks[1] == (100 + 960, 50 + 770) &&
                       memErrHost.Clicks[2] == (100 + 960, 50 + 913),
                    $"Memory UI must click exact PoE2 login controls; got {string.Join(", ", memErrHost.Clicks)}");
                Assert(errSw.ElapsedMilliseconds < 2000, $"Error modal must fast-fail (<2s), took {errSw.ElapsedMilliseconds}ms");
                AssertNoSecretInAutoLoginStatus(st, secret, "memory-ui error modal");
            }

            // PoE2 unlock_interface triggers immediate PausedForCaptchaOr2FA
            var unlockHost = new MockAutoLoginHost
            {
                LoginUiProvider = () => new Poe2Live.LoginUiSnapshot(true, false, liveEmailNode, livePassNode, liveLoginNode, false, true, null, null, null, null, Array.Empty<Poe2Live.UiNode>())
            };
            using (var unlockSvc = new AutoLoginService(memErrCfg, unlockHost))
            {
                var res = unlockSvc.Start(dryRun: false);
                Assert(res.Ok, $"Unlock-2FA test Start failed: {res.Error}");
                unlockSvc.WaitForCompletionAsync().GetAwaiter().GetResult();
                var st = unlockSvc.GetStatus();
                Assert(st.State == nameof(AutoLoginState.PausedForCaptchaOr2FA),
                    $"unlock_interface must pause immediately in PausedForCaptchaOr2FA, got {st.State}");
                Assert(unlockHost.Clicks.Count == 0, $"unlock_interface must pause before clicking; clicks={unlockHost.Clicks.Count}");
            }

            // Window dragged / offset anywhere on desktop (e.g. second monitor X=2150, Y=310) + stale modal dismissal
            var confirmBtn = new Poe2Live.UiNode(0x1004, "action_button", 1322f, 820f, 200f, 58f, true, 4);
            var offsetHost = new MockAutoLoginHost
            {
                WindowX = 2150,
                WindowY = 310,
                WindowWidth = 1920,
                WindowHeight = 1080,
            };
            offsetHost.LoginUiProvider = () =>
            {
                // First read shows stale modal; once clicked (Clicks >= 1) modal clears; after login click (Clicks >= 4) left login screen
                if (offsetHost.Clicks.Count == 0)
                    return new Poe2Live.LoginUiSnapshot(true, false, liveEmailNode, livePassNode, liveLoginNode, false, false, "登入錯誤", "舊錯誤", confirmBtn, null, Array.Empty<Poe2Live.UiNode>());
                if (offsetHost.Clicks.Count < 4)
                    return new Poe2Live.LoginUiSnapshot(true, false, liveEmailNode, livePassNode, liveLoginNode, false, false, null, null, null, null, Array.Empty<Poe2Live.UiNode>());
                return new Poe2Live.LoginUiSnapshot(false, true, null, null, null, false, false, null, null, null, null, Array.Empty<Poe2Live.UiNode>());
            };
            using (var offsetSvc = new AutoLoginService(memErrCfg, offsetHost))
            {
                var res = offsetSvc.Start(dryRun: false);
                Assert(res.Ok, $"Window-offset + modal-dismissal test Start failed: {res.Error}");
                offsetSvc.WaitForCompletionAsync().GetAwaiter().GetResult();
                var st = offsetSvc.GetStatus();
                Assert(st.State == nameof(AutoLoginState.InGame), $"Expected InGame after modal dismissal on offset window, got {st.State} ({st.MessageEn})");
                Assert(offsetHost.Clicks.Count >= 4, $"Expected confirm click + email/pass/login clicks, got {offsetHost.Clicks.Count}");
                Assert(offsetHost.Clicks[1] == (2150 + 960, 310 + 709) &&
                       offsetHost.Clicks[2] == (2150 + 960, 310 + 770) &&
                       offsetHost.Clicks[3] == (2150 + 960, 310 + 913),
                    $"Offset window (2150,310) must shift every click cleanly by (wx,wy); got {string.Join(", ", offsetHost.Clicks)}");
            }

            // ── 4f. State-Driven Reconciler: Mid-State Entry & Zero Redundant Credential Typing ──
            // 4f-1: Already on CharacterSelectScreen (with NO email/password configured!) -> skips login completely!
            var playBtnNode = new Poe2Live.UiNode(0x2001, "play_button", 2050f, 1380f, 340f, 88f, true, 2);
            var charEntryNode = new Poe2Live.UiNode(0x2002, "character_entry", 2050f, 340f, 420f, 96f, true, 2);
            var charOnlyCfg = AutoLoginConfig.Load(Path.Combine(dir, "char_only_login.json"));
            charOnlyCfg.AccountEmail = ""; // intentionally blank — already logged in!
            charOnlyCfg.SetPassword(null);
            charOnlyCfg.AutoSelectCharacter = true;
            var charOnlyHost = new MockAutoLoginHost
            {
                WindowX = 100,
                WindowY = 50,
                WindowWidth = 1920,
                WindowHeight = 1080,
                LoginUiProvider = () => new Poe2Live.LoginUiSnapshot(
                    IsLoginScreen: false,
                    IsCharacterSelectScreen: true,
                    UsernameBox: null,
                    PasswordBox: null,
                    LoginButton: null,
                    IsConnectingOrQueue: false,
                    HasUnlockOrVerificationPrompt: false,
                    DialogTitle: null,
                    DialogMessage: null,
                    DialogConfirmButton: null,
                    PlayButton: playBtnNode,
                    CharacterEntries: new[] { charEntryNode }),
            };
            charOnlyHost.LaunchGame(fakeExePath, string.Empty);
            using (var charOnlySvc = new AutoLoginService(charOnlyCfg, charOnlyHost))
            {
                var idleObs = charOnlySvc.GetStatus().Observation;
                Assert(idleObs is not null && idleObs.Screen == nameof(ObservedGameScreen.CharacterSelectScreen),
                    $"Idle observation must detect CharacterSelectScreen, got {idleObs?.Screen}");
                var res = charOnlySvc.Start(dryRun: false);
                Assert(res.Ok, $"Start on CharacterSelectScreen must succeed without credentials: {res.Error}");
                charOnlySvc.WaitForCompletionAsync().GetAwaiter().GetResult();
                var st = charOnlySvc.GetStatus();
                Assert(st.State == nameof(AutoLoginState.InGame), $"Expected InGame from CharacterSelectScreen, got {st.State} ({st.MessageEn})");
                Assert(charOnlyHost.TypedTexts.Count == 0,
                    $"Must NOT type email/password when already on CharacterSelectScreen; typed={charOnlyHost.TypedTexts.Count}");
                Assert(charOnlyHost.Clicks.Count == 2,
                    $"Expected only 2 clicks (character + Play), got {charOnlyHost.Clicks.Count}");
            }

            // 4f-2: Already ConnectingOrQueue -> waits calmly with 0 clicks, then selects character once ready!
            var queuePolls = 0;
            var queueHost = new MockAutoLoginHost
            {
                WindowX = 100,
                WindowY = 50,
                WindowWidth = 1920,
                WindowHeight = 1080,
                LoginUiProvider = () =>
                {
                    queuePolls++;
                    if (queuePolls <= 2)
                        return new Poe2Live.LoginUiSnapshot(true, false, null, null, null, true, false, null, null, null, null, Array.Empty<Poe2Live.UiNode>());
                    return new Poe2Live.LoginUiSnapshot(false, true, null, null, null, false, false, null, null, null, playBtnNode, new[] { charEntryNode });
                },
            };
            queueHost.LaunchGame(fakeExePath, string.Empty);
            using (var queueSvc = new AutoLoginService(charOnlyCfg, queueHost))
            {
                var res = queueSvc.Start(dryRun: false);
                Assert(res.Ok, $"Start during ConnectingOrQueue failed: {res.Error}");
                queueSvc.WaitForCompletionAsync().GetAwaiter().GetResult();
                var st = queueSvc.GetStatus();
                Assert(st.State == nameof(AutoLoginState.InGame), $"Expected InGame after queue->charSelect, got {st.State}");
                Assert(queueHost.TypedTexts.Count == 0, $"Queue->CharSelect must NOT type credentials; typed={queueHost.TypedTexts.Count}");
            }

            // 4f-3: Live-verified PoE2 1.0.0c Character Select scaling (1080p/1440p/720p) + selection by CharacterName
            var realPlayNode = new Poe2Live.UiNode(0x2100, "開始遊戲", 1028f, 1419f, 125f, 46f, true, 2);
            var realChar0 = new Poe2Live.UiNode(0x2101, "MockRanger", 2262f, 356f, 166f, 46f, true, 10);
            var realChar1 = new Poe2Live.UiNode(0x2102, "MockStormweaver", 2262f, 516f, 119f, 46f, true, 10);
            var realChar2 = new Poe2Live.UiNode(0x2103, "MockWarrior", 2262f, 676f, 131f, 46f, true, 10);
            Assert(Poe2Live.UiNodeToClientPixel(realPlayNode, 1920, 1080, 1600f) == (736, 973),
                "Live-verified 開始遊戲 button must map to (736, 973) at 1920x1080");
            Assert(Poe2Live.UiNodeToClientPixel(realPlayNode, 2560, 1440, 1600f) == (981, 1298),
                "Live-verified 開始遊戲 button must scale proportionally to (981, 1298) at 2560x1440");
            Assert(Poe2Live.UiNodeToClientPixel(realPlayNode, 1280, 720, 1600f) == (491, 649),
                "Live-verified 開始遊戲 button must scale proportionally to (491, 649) at 1280x720");
            Assert(Poe2Live.UiNodeToClientPixel(realChar1, 1920, 1080, 1600f) == (1567, 364),
                "Live-verified depth-10 character name_label must map to (1567, 364) at 1920x1080");

            var namedCharCfg = AutoLoginConfig.Load(Path.Combine(dir, "named_char_login.json"));
            namedCharCfg.AccountEmail = "";
            namedCharCfg.SetPassword(null);
            namedCharCfg.CharacterName = "MockStormweaver";
            namedCharCfg.CharacterSlotIndex = 0; // CharacterName must override slot index 0 -> pick Char[1]!
            namedCharCfg.AutoSelectCharacter = true;
            var namedCharHost = new MockAutoLoginHost
            {
                WindowX = 827,
                WindowY = 180,
                WindowWidth = 1920,
                WindowHeight = 1080,
                LoginUiProvider = () => new Poe2Live.LoginUiSnapshot(
                    IsLoginScreen: false,
                    IsCharacterSelectScreen: true,
                    UsernameBox: null,
                    PasswordBox: null,
                    LoginButton: null,
                    IsConnectingOrQueue: false,
                    HasUnlockOrVerificationPrompt: false,
                    DialogTitle: null,
                    DialogMessage: null,
                    DialogConfirmButton: null,
                    PlayButton: realPlayNode,
                    CharacterEntries: new[] { realChar0, realChar1, realChar2 }),
            };
            namedCharHost.LaunchGame(fakeExePath, string.Empty);
            using (var namedCharSvc = new AutoLoginService(namedCharCfg, namedCharHost))
            {
                var res = namedCharSvc.Start(dryRun: false);
                Assert(res.Ok, $"Start with CharacterName='MockStormweaver' on CharacterSelectScreen failed: {res.Error}");
                namedCharSvc.WaitForCompletionAsync().GetAwaiter().GetResult();
                var st = namedCharSvc.GetStatus();
                Assert(st.State == nameof(AutoLoginState.InGame), $"Expected InGame selecting 'MockStormweaver', got {st.State}");
                Assert(namedCharHost.TypedTexts.Count == 0, "CharacterName select must not type credentials");
                Assert(namedCharHost.Clicks.Count == 2 &&
                       namedCharHost.Clicks[0] == (827 + 1567, 180 + 364) &&
                       namedCharHost.Clicks[1] == (827 + 736, 180 + 973),
                    $"Expected clicks on MockStormweaver (2394,544) then 開始遊戲 (1563,1153), got {string.Join(", ", namedCharHost.Clicks)}");
            }

            // Legacy character-select guessed defaults (0.80/0.24/0.085 + Play 0.80/0.89) auto-migrate
            var legacyCharCfgPath = Path.Combine(dir, "legacy_char_login.json");
            File.WriteAllText(legacyCharCfgPath,
                "{\"charListX\":0.8,\"charFirstRowY\":0.24,\"charRowStepY\":0.085,\"playButtonX\":0.8,\"playButtonY\":0.89}");
            var migratedCharCfg = AutoLoginConfig.Load(legacyCharCfgPath);
            Assert(Math.Abs(migratedCharCfg.PlayButtonX - 0.383) < 0.001 &&
                   Math.Abs(migratedCharCfg.PlayButtonY - 0.901) < 0.001 &&
                   Math.Abs(migratedCharCfg.CharRowStepY - 0.100) < 0.001,
                $"Legacy character-select defaults must auto-migrate; got play=({migratedCharCfg.PlayButtonX},{migratedCharCfg.PlayButtonY}) step={migratedCharCfg.CharRowStepY}");

            // ── 5. Loopback HTTP /api/autologin/* E2E ──
            var apiConfigPath = Path.Combine(dir, "api_auto_login.json");
            var apiAutoLoginConfig = AutoLoginConfig.Load(apiConfigPath);
            var apiMockHost = new MockAutoLoginHost();
            using var apiAutoLoginSvc = new AutoLoginService(apiAutoLoginConfig, apiMockHost);

            var port = GetFreeLoopbackPort();
            var settings = RadarSettings.Load(Path.Combine(dir, "radar_settings.json"));
            var watched = new WatchedEntities(Path.Combine(dir, "watched.json"));
            var pathing = new PathingTargets(Path.Combine(dir, "pathing.json"));
            var rules = new AutoRuleEngine(Path.Combine(dir, "rules.json"));
            var buildRegistry = new BuildProfileRegistry(Path.Combine(dir, "config", "builds"));
            var treeRepo = new PassiveTreeRepository(Path.Combine(dir, "config", "passive-tree"));
            var runProfileStore = new RunProfileStore(Path.Combine(dir, "config", "run-profiles"), buildRegistry);

            using var api = new ApiServer(
                () => RadarState.Empty,
                watched,
                settings,
                pathing,
                rules,
                scripts: null,
                port: port,
                strategy: null,
                buildRegistry: buildRegistry,
                treeRepository: treeRepo,
                runProfileStore: runProfileStore,
                autoLogin: apiAutoLoginSvc);
            api.Start();

            using var http = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}") };

            // 5a. POST /api/autologin/config
            var postCfgPayload = JsonSerializer.Serialize(new
            {
                gameExePath = fakeExePath,
                accountEmail = testEmail,
                password = secret,
                characterName = "TestDeadeye",
                characterSlotIndex = 1,
                autoLaunchIfNotRunning = true,
                autoSelectCharacter = true,
            });
            var postCfgResp = http.PostAsync("/api/autologin/config",
                new StringContent(postCfgPayload, Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Assert(postCfgResp.StatusCode == HttpStatusCode.OK,
                $"POST /api/autologin/config failed: {(int)postCfgResp.StatusCode}");
            var postCfgBody = postCfgResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            Assert(!postCfgBody.Contains(secret, StringComparison.Ordinal),
                "POST /api/autologin/config response leaked plaintext secret");
            using (var doc = JsonDocument.Parse(postCfgBody))
            {
                var r = doc.RootElement;
                Assert(r.GetProperty("ok").GetBoolean(), "POST /api/autologin/config expected ok=true");
                var c = r.GetProperty("config");
                Assert(c.GetProperty("hasPassword").GetBoolean(),
                    "POST /api/autologin/config expected config.hasPassword=true");
                Assert(!string.IsNullOrWhiteSpace(c.GetProperty("passwordMask").GetString()),
                    "POST /api/autologin/config expected non-empty config.passwordMask");
                Assert(c.GetProperty("accountEmail").GetString() == testEmail,
                    "POST /api/autologin/config accountEmail mismatch");
                Assert(c.GetProperty("characterName").GetString() == "TestDeadeye",
                    "POST /api/autologin/config characterName mismatch");
                Assert(c.GetProperty("characterSlotIndex").GetInt32() == 1,
                    "POST /api/autologin/config characterSlotIndex mismatch");
            }

            var apiRawDiskJson = File.ReadAllText(apiConfigPath, Encoding.UTF8);
            Assert(!apiRawDiskJson.Contains(secret, StringComparison.Ordinal)
                && apiRawDiskJson.Contains("DPAPI:", StringComparison.Ordinal),
                "HTTP-saved api_auto_login.json must store DPAPI ciphertext and zero plaintext");

            // 5b. GET /api/autologin/config
            var getCfgResp = http.GetAsync("/api/autologin/config").GetAwaiter().GetResult();
            Assert(getCfgResp.StatusCode == HttpStatusCode.OK,
                $"GET /api/autologin/config failed: {(int)getCfgResp.StatusCode}");
            var getCfgBody = getCfgResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            Assert(!getCfgBody.Contains(secret, StringComparison.Ordinal),
                "GET /api/autologin/config response leaked plaintext secret");
            using (var doc = JsonDocument.Parse(getCfgBody))
            {
                var r = doc.RootElement;
                Assert(r.GetProperty("hasPassword").GetBoolean(),
                    "GET /api/autologin/config expected hasPassword=true");
                Assert(r.GetProperty("accountEmail").GetString() == testEmail,
                    "GET /api/autologin/config accountEmail mismatch");
                Assert(r.GetProperty("characterName").GetString() == "TestDeadeye",
                    "GET /api/autologin/config characterName mismatch");
                Assert(r.GetProperty("characterSlotIndex").GetInt32() == 1,
                    "GET /api/autologin/config characterSlotIndex mismatch");
            }

            // 5c. GET /api/autologin/detect-exe
            var detectResp = http.GetAsync("/api/autologin/detect-exe").GetAwaiter().GetResult();
            Assert(detectResp.StatusCode == HttpStatusCode.OK,
                $"GET /api/autologin/detect-exe failed: {(int)detectResp.StatusCode}");
            var detectBody = detectResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            using (var doc = JsonDocument.Parse(detectBody))
            {
                Assert(doc.RootElement.TryGetProperty("found", out var foundEl)
                    && (foundEl.ValueKind == JsonValueKind.True || foundEl.ValueKind == JsonValueKind.False),
                    $"GET /api/autologin/detect-exe expected boolean 'found', got: {detectBody}");
            }

            // 5d. POST /api/autologin/start (dryRun: true) -> poll GET /api/autologin/status -> POST /api/autologin/stop
            var startResp = http.PostAsync("/api/autologin/start",
                new StringContent("{\"dryRun\":true}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Assert(startResp.StatusCode == HttpStatusCode.OK,
                $"POST /api/autologin/start failed: {(int)startResp.StatusCode}");
            var startBody = startResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            Assert(!startBody.Contains(secret, StringComparison.Ordinal),
                "POST /api/autologin/start response leaked plaintext secret");
            using (var doc = JsonDocument.Parse(startBody))
            {
                Assert(doc.RootElement.GetProperty("ok").GetBoolean(),
                    "POST /api/autologin/start expected ok=true");
            }

            var statusBody = string.Empty;
            var pollSw = Stopwatch.StartNew();
            while (pollSw.ElapsedMilliseconds < 8000)
            {
                var stResp = http.GetAsync("/api/autologin/status").GetAwaiter().GetResult();
                Assert(stResp.StatusCode == HttpStatusCode.OK,
                    $"GET /api/autologin/status failed: {(int)stResp.StatusCode}");
                statusBody = stResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                Assert(!statusBody.Contains(secret, StringComparison.Ordinal),
                    "GET /api/autologin/status response leaked plaintext secret");

                using var doc = JsonDocument.Parse(statusBody);
                if (!doc.RootElement.GetProperty("running").GetBoolean())
                {
                    Assert(doc.RootElement.GetProperty("dryRun").GetBoolean(),
                        "HTTP dry-run status must report dryRun=true");
                    Assert(doc.RootElement.GetProperty("state").GetString() == nameof(AutoLoginState.InGame),
                        $"HTTP dry-run expected state=InGame, got '{doc.RootElement.GetProperty("state").GetString()}'");
                    break;
                }

                Thread.Sleep(25);
            }

            Assert(!string.IsNullOrEmpty(statusBody), "GET /api/autologin/status must return status payload");

            var stopResp = http.PostAsync("/api/autologin/stop",
                new StringContent("{}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Assert(stopResp.StatusCode == HttpStatusCode.OK,
                $"POST /api/autologin/stop failed: {(int)stopResp.StatusCode}");
            var stopBody = stopResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            Assert(!stopBody.Contains(secret, StringComparison.Ordinal),
                "POST /api/autologin/stop response leaked plaintext secret");

            // 5e. GET /api/autologin/window-check, POST /api/autologin/resize-window & POST /api/autologin/test-point
            using (var winCheckResp = http.GetAsync("/api/autologin/window-check").GetAwaiter().GetResult())
            {
                Assert(winCheckResp.StatusCode == HttpStatusCode.OK,
                    $"GET /api/autologin/window-check failed: {(int)winCheckResp.StatusCode}");
                var winCheckBody = winCheckResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                Assert(!winCheckBody.Contains(secret, StringComparison.Ordinal),
                    "GET /api/autologin/window-check response leaked plaintext secret");
                using var doc = JsonDocument.Parse(winCheckBody);
                var r = doc.RootElement;
                Assert(r.GetProperty("requiredWidth").GetInt32() == 1920,
                    $"GET /api/autologin/window-check expected requiredWidth=1920, got: {winCheckBody}");
                Assert(r.GetProperty("requiredHeight").GetInt32() == 1080,
                    $"GET /api/autologin/window-check expected requiredHeight=1080, got: {winCheckBody}");
                Assert(!string.IsNullOrWhiteSpace(r.GetProperty("messageEn").GetString()),
                    $"GET /api/autologin/window-check expected non-empty messageEn, got: {winCheckBody}");
                Assert(!string.IsNullOrWhiteSpace(r.GetProperty("messageZh").GetString()),
                    $"GET /api/autologin/window-check expected non-empty messageZh, got: {winCheckBody}");
            }

            using (var resizeResp = http.PostAsync("/api/autologin/resize-window",
                new StringContent("{}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult())
            {
                Assert((int)resizeResp.StatusCode >= 200 && (int)resizeResp.StatusCode < 500,
                    $"POST /api/autologin/resize-window returned server error: {(int)resizeResp.StatusCode}");
                var resizeBody = resizeResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                Assert(!resizeBody.Contains(secret, StringComparison.Ordinal),
                    "POST /api/autologin/resize-window response leaked plaintext secret");
                using var doc = JsonDocument.Parse(resizeBody);
                var r = doc.RootElement;
                Assert(r.TryGetProperty("windowCheck", out var wc) && wc.ValueKind == JsonValueKind.Object,
                    $"POST /api/autologin/resize-window expected 'windowCheck' object, got: {resizeBody}");
                Assert(wc.GetProperty("requiredWidth").GetInt32() == 1920
                    && wc.GetProperty("requiredHeight").GetInt32() == 1080,
                    $"POST /api/autologin/resize-window windowCheck required size mismatch: {resizeBody}");
            }

            apiMockHost.WindowWidth = 1280;
            apiMockHost.WindowHeight = 800;
            apiMockHost.LaunchGame(fakeExePath, string.Empty);

            using (var winCheckMismatchResp = http.GetAsync("/api/autologin/window-check").GetAwaiter().GetResult())
            {
                Assert(winCheckMismatchResp.StatusCode == HttpStatusCode.OK,
                    $"GET /api/autologin/window-check (running 1280x800) failed: {(int)winCheckMismatchResp.StatusCode}");
                var winCheckMismatchBody = winCheckMismatchResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                using var doc = JsonDocument.Parse(winCheckMismatchBody);
                var r = doc.RootElement;
                Assert(r.GetProperty("windowFound").GetBoolean(),
                    $"GET /api/autologin/window-check expected windowFound=true, got: {winCheckMismatchBody}");
                Assert(r.GetProperty("currentWidth").GetInt32() == 1280
                    && r.GetProperty("currentHeight").GetInt32() == 800,
                    $"GET /api/autologin/window-check expected 1280x800, got: {winCheckMismatchBody}");
                Assert(!r.GetProperty("sizeMatched").GetBoolean(),
                    $"GET /api/autologin/window-check expected sizeMatched=false for 1280x800, got: {winCheckMismatchBody}");
            }

            using (var resizeOkResp = http.PostAsync("/api/autologin/resize-window",
                new StringContent("{}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult())
            {
                Assert(resizeOkResp.StatusCode == HttpStatusCode.OK,
                    $"POST /api/autologin/resize-window (running 1280x800) failed: {(int)resizeOkResp.StatusCode}");
                var resizeOkBody = resizeOkResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                Assert(!resizeOkBody.Contains(secret, StringComparison.Ordinal),
                    "POST /api/autologin/resize-window (ok) response leaked plaintext secret");
                using var doc = JsonDocument.Parse(resizeOkBody);
                var r = doc.RootElement;
                Assert(r.GetProperty("ok").GetBoolean(),
                    $"POST /api/autologin/resize-window expected ok=true, got: {resizeOkBody}");
                Assert(r.TryGetProperty("windowCheck", out var wc) && wc.ValueKind == JsonValueKind.Object,
                    $"POST /api/autologin/resize-window expected 'windowCheck' object, got: {resizeOkBody}");
                Assert(wc.GetProperty("sizeMatched").GetBoolean()
                    && wc.GetProperty("currentWidth").GetInt32() == 1920
                    && wc.GetProperty("currentHeight").GetInt32() == 1080,
                    $"POST /api/autologin/resize-window expected resized 1920x1080 sizeMatched=true, got: {resizeOkBody}");
            }
            Assert(apiMockHost.ResizeCalls >= 1 && apiMockHost.WindowWidth == 1920 && apiMockHost.WindowHeight == 1080,
                $"Expected apiMockHost to be resized to 1920x1080 via HTTP, calls={apiMockHost.ResizeCalls}, size={apiMockHost.WindowWidth}x{apiMockHost.WindowHeight}");

            var apiClicksBeforeTestPoint = apiMockHost.Clicks.Count;
            using (var testPointResp = http.PostAsync("/api/autologin/test-point",
                new StringContent("{\"target\":\"email\"}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult())
            {
                Assert(testPointResp.StatusCode == HttpStatusCode.OK,
                    $"POST /api/autologin/test-point failed: {(int)testPointResp.StatusCode}");
                var testPointBody = testPointResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                Assert(!testPointBody.Contains(secret, StringComparison.Ordinal),
                    "POST /api/autologin/test-point response leaked plaintext secret");
                using var doc = JsonDocument.Parse(testPointBody);
                var r = doc.RootElement;
                Assert(r.GetProperty("ok").GetBoolean(),
                    $"POST /api/autologin/test-point expected ok=true, got: {testPointBody}");
                var sx = r.GetProperty("screenX").GetInt32();
                var sy = r.GetProperty("screenY").GetInt32();
                Assert(sx > 0 && sy > 0,
                    $"POST /api/autologin/test-point expected screenX>0 && screenY>0, got: {testPointBody}");
            }
            Assert(apiMockHost.MoveCalls >= 1,
                $"POST /api/autologin/test-point expected apiMockHost.MoveCalls>=1, got {apiMockHost.MoveCalls}");
            Assert(apiMockHost.Clicks.Count == apiClicksBeforeTestPoint,
                $"POST /api/autologin/test-point must not click; before={apiClicksBeforeTestPoint}, after={apiMockHost.Clicks.Count}");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private static void TestNavClearanceSmartCombatAndBuildProgression()
    {
        // 1. Native PoE2 0..5 terrain nibble clearance & [0]-edge snap (Clearfell wall repro)
        const int w = 40, h = 40;
        var grid = new byte[w * h];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                // Right half (x >= 20) is a solid vertical wall (0), left side has PoE2 5..1 clearance gradient
                if (x >= 20) grid[y * w + x] = 0;
                else grid[y * w + x] = (byte)Math.Min(5, 20 - x);
            }
        }
        var clearance = AStarPathfinder.ComputeWallClearanceCost(grid, w, h);
        Assert(clearance[10 * w + 19] == 14, $"Expected nibble 1 clearance cost 14, got {clearance[10 * w + 19]}");
        Assert(clearance[10 * w + 18] == 6, $"Expected nibble 2 clearance cost 6, got {clearance[10 * w + 18]}");
        Assert(clearance[10 * w + 17] == 2, $"Expected nibble 3 clearance cost 2, got {clearance[10 * w + 17]}");
        Assert(clearance[10 * w + 15] == 0, $"Expected nibble 5 clearance cost 0, got {clearance[10 * w + 15]}");

        // Player pressed onto x=20 ([0] cell) must snap cleanly to walkable nibble >= 2 (x <= 18)
        var (sx, sy) = AStarPathfinder.NearestWalkable(grid, w, h, 20, 20, minValue: 2, maxRadius: 8);
        Assert(grid[sy * w + sx] >= 2, $"NearestWalkable(minValue=2) failed to snap out of [0] edge: ({sx},{sy}) val={grid[sy * w + sx]}");

        // Disconnected walkable pocket behind solid vertical wall at x=20: FindPathWithPartial must return
        // partial progress up to x=19 with ReachedGoal=false (instead of null).
        for (int y = 15; y <= 25; y++)
            for (int x = 28; x <= 36; x++)
                grid[y * w + x] = 5;
        var partial = AStarPathfinder.FindPathWithPartial(grid, w, h, 5, 20, 32, 20, clearance, 1.5f, 50_000);
        Assert(partial.HasValue && !partial.Value.ReachedGoal && partial.Value.Path.Points.Count > 2,
            "FindPathWithPartial should return partial path to closest reachable edge when goal is in disconnected pocket behind solid wall");

        // 2. NavigationApi must NEVER blindly click into a solid wall when completely enclosed
        var dir = CreateTempDir();
        try
        {
            var storage = new ScriptStorage(dir);
            var sealedGrid = new byte[40 * 40];
            for (int y = 8; y <= 14; y++)
                for (int x = 8; x <= 14; x++)
                    sealedGrid[y * 40 + x] = 5;
            // Goal pocket at (30,30) completely disconnected
            for (int y = 28; y <= 34; y++)
                for (int x = 28; x <= 34; x++)
                    sealedGrid[y * 40 + x] = 5;

            var testCam = new float[16];
            testCam[0] = 0.0005f;
            testCam[5] = 0.0005f;
            testCam[15] = 1f;

            ScriptGameSnapshot BuildSnap(
                string areaCode,
                NumVec2 playerGrid,
                Poe2Live.TerrainData terrain,
                IReadOnlyList<Poe2Live.EntityDot>? entities = null,
                Poe2Live.Vitals? vitals = null,
                int playerLevel = 3,
                Poe2Live.ProgressionUiInfo? progressionUi = null)
            {
                return new ScriptGameSnapshot(
                    InGame: true,
                    IsFocused: true,
                    AreaCode: areaCode,
                    AreaLevel: playerLevel,
                    AreaHash: 0x55AA1234,
                    MapVisible: false,
                    PlayerGrid: playerGrid,
                    PlayerWorld: new Vector3 { X = playerGrid.X * Poe2.WorldToGridRatio, Y = playerGrid.Y * Poe2.WorldToGridRatio, Z = 0 },
                    PlayerName: "TestDeadeye",
                    PlayerLevel: playerLevel,
                    Vitals: vitals ?? new Poe2Live.Vitals(100, 100, 100, 100, 0, 0),
                    Entities: entities ?? Array.Empty<Poe2Live.EntityDot>(),
                    Landmarks: Array.Empty<Poe2Live.Landmark>(),
                    Terrain: terrain,
                    ExploredCount: 100,
                    IsCellExplored: static (_, _) => false,
                    CameraMatrix: testCam,
                    WindowX: 0,
                    WindowY: 0,
                    WindowWidth: 1920,
                    WindowHeight: 1080,
                    NpcDialog: Poe2Live.NpcDialogInfo.Closed,
                    Quests: Array.Empty<Poe2Live.QuestEntry>(),
                    ResurrectDialog: Poe2Live.ResurrectDialogInfo.Closed,
                    ProgressionUi: progressionUi ?? Poe2Live.ProgressionUiInfo.Empty);
            }

            var sealedSnap = BuildSnap(
                areaCode: "G1_2",
                playerGrid: new NumVec2(14, 14),
                terrain: new Poe2Live.TerrainData(sealedGrid, 40, 40));
            var sealedRt = new StaticSnapshotRuntime(sealedSnap);
            using var engine = new ScriptEngine(sealedRt, storage);
            Assert(engine.RunCode("""
                const r = nav.stepToward(30, 30, { arriveDist: 4 });
                script.set("sealed_unreachable", !!r.unreachable);
                script.set("sealed_moved", !!r.moved);
                """, "test_sealed.js", dryRun: true), "Start sealed nav test failed");
            Assert(WaitForCondition(() => !engine.IsRunning, 4000), "Sealed nav test timeout");
            Assert(Equals(storage.GetState("sealed_unreachable"), true), "Completely unreachable target should report unreachable=true");
            Assert(Equals(storage.GetState("sealed_moved"), false), "Completely unreachable target should not blindly click through wall");

            // 3. Smart Multi-Skill Combat Rotation (burst/combo/clear + low-mana basic fallback) + BuildApi progression
            var openGrid = new byte[80 * 80];
            Array.Fill(openGrid, (byte)5);
            var boss = new Poe2Live.EntityDot(
                Id: 901, Address: 0x901, Grid: new NumVec2(45, 40), World: new Vector3 { X = 450, Y = 400, Z = 0 },
                Category: Poe2Live.EntityCategory.Monster, Metadata: "Metadata/Monsters/Boss/Beira",
                HpCur: 500, HpMax: 500, Poi: true, Reaction: 0, Rarity: Poe2Live.Rarity.Unique, Opened: false,
                IsBoss: true, IsTargetable: true);
            var mob = new Poe2Live.EntityDot(
                Id: 902, Address: 0x902, Grid: new NumVec2(48, 42), World: new Vector3 { X = 480, Y = 420, Z = 0 },
                Category: Poe2Live.EntityCategory.Monster, Metadata: "Metadata/Monsters/Wolf/Wolf1",
                HpCur: 100, HpMax: 100, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.Normal, Opened: false,
                IsBoss: false, IsTargetable: true);

            var lowManaSnap = BuildSnap(
                areaCode: "G1_2",
                playerGrid: new NumVec2(25, 40),
                terrain: new Poe2Live.TerrainData(openGrid, 80, 80),
                entities: [boss, mob],
                vitals: new Poe2Live.Vitals(100, 100, 2, 100, 0, 0),
                playerLevel: 6,
                progressionUi: new Poe2Live.ProgressionUiInfo(
                    HasUnspentPassiveIndicator: true,
                    IsPassiveTreeOpen: false,
                    UnspentPassivePoints: 2,
                    UnconfirmedPassiveChanges: 0,
                    IsSkillsPanelOpen: false,
                    IsGemCutPanelOpen: false));

            var combatRt = new StaticSnapshotRuntime(lowManaSnap);
            using var combatEngine = new ScriptEngine(combatRt, storage);
            Assert(combatEngine.RunCode("""
                const profiles = build.listProfiles();
                const stage = build.getStage(6, "G1_2");
                const skillPlan = build.getSkillPlan(6, "G1_2");
                const applied = build.applyRecommendedCombat();
                const nextPassives = build.getNextPassives(4, 6, "G1_2");
                const unspent = build.hasUnspentPassives();
                const blockedAssist = build.assistPassiveAllocation({ safeRadius: 55 });
                // Low mana (2%) must automatically select the 0-mana basic fallback skill
                const cr = combat.clearNearby({ radius: 45, combatTimeoutMs: 2000 });
                script.set("profile_count", profiles.length);
                script.set("stage_id", stage ? stage.id : "");
                script.set("skill_plan_ok", !!(skillPlan && skillPlan.ok && skillPlan.skills.length >= 2));
                script.set("applied_range", applied.preferredMaxRange);
                script.set("passive_count", nextPassives.length);
                script.set("has_unspent", unspent);
                script.set("blocked_reason", blockedAssist.reason);
                script.set("low_mana_skill", cr.lastSkill || "");
                """, "test_build_combat.js", dryRun: true), "Start build+combat test failed");
            Assert(WaitForCondition(() => !combatEngine.IsRunning, 5000), "Build+combat test timeout");
            Assert(Convert.ToInt32(storage.GetState("profile_count")) >= 1, "Expected >= 1 BuildProfile");
            Assert(!string.IsNullOrWhiteSpace(storage.GetState("stage_id")?.ToString()), "Expected resolved BuildStage id");
            Assert(Equals(storage.GetState("skill_plan_ok"), true), "Expected valid BuildApi skill plan");
            Assert(Convert.ToDouble(storage.GetState("applied_range")) >= 30, "Expected ranged Deadeye combat maxRange >= 30");
            Assert(Convert.ToInt32(storage.GetState("passive_count")) >= 1, "Expected >= 1 recommended passive node");
            Assert(Equals(storage.GetState("has_unspent"), true), "Expected hasUnspentPassives=true from ProgressionUiInfo");
            Assert(Equals(storage.GetState("blocked_reason")?.ToString(), "monsters_nearby"),
                $"assistPassiveAllocation must block when monsters nearby, got {storage.GetState("blocked_reason")}");
            var lowManaSkill = storage.GetState("low_mana_skill")?.ToString() ?? "";
            Assert(lowManaSkill.Contains("Basic", StringComparison.OrdinalIgnoreCase),
                $"Expected 0-mana basic fallback at 2% mana, got '{lowManaSkill}'");

            // 4. Safe town/clear area DryRun assistPassiveAllocation + checkLevelUpProgression
            var safeSnap = BuildSnap(
                areaCode: "G1_town",
                playerGrid: new NumVec2(25, 40),
                terrain: new Poe2Live.TerrainData(openGrid, 80, 80),
                entities: Array.Empty<Poe2Live.EntityDot>(),
                vitals: new Poe2Live.Vitals(100, 100, 100, 100, 0, 0),
                playerLevel: 7,
                progressionUi: new Poe2Live.ProgressionUiInfo(
                    HasUnspentPassiveIndicator: true,
                    IsPassiveTreeOpen: false,
                    UnspentPassivePoints: 3,
                    UnconfirmedPassiveChanges: 0,
                    IsSkillsPanelOpen: false,
                    IsGemCutPanelOpen: false));
            var safeRt = new StaticSnapshotRuntime(safeSnap);
            using var safeEngine = new ScriptEngine(safeRt, storage);
            Assert(safeEngine.RunCode("""
                const prog = build.checkLevelUpProgression({ autoAssistInTown: true });
                const assist = build.assistPassiveAllocation({ safeRadius: 55 });
                script.set("prog_synced", !!prog.synced);
                script.set("prog_unspent", !!prog.hasUnspentPassives);
                script.set("assist_ok", !!assist.ok);
                script.set("assist_reason", assist.reason);
                """, "test_safe_passive.js", dryRun: true), "Start safe passive test failed");
            Assert(WaitForCondition(() => !safeEngine.IsRunning, 4000), "Safe passive test timeout");
            Assert(Equals(storage.GetState("prog_synced"), true), "checkLevelUpProgression must sync");
            Assert(Equals(storage.GetState("prog_unspent"), true), "checkLevelUpProgression must report unspent passives");
            Assert(Equals(storage.GetState("assist_ok"), true), "Safe DryRun assistPassiveAllocation must succeed");
            Assert(Equals(storage.GetState("assist_reason")?.ToString(), "dry_run_planned"),
                $"Expected dry_run_planned, got {storage.GetState("assist_reason")}");

            // 5. Normal (non-debugMode) Run must still expose live CurrentLine while blocked inside host call
            using var lineEngine = new ScriptEngine(safeRt, storage);
            Assert(lineEngine.RunCode("const a = 1;\nconst b = 2;\nsleep(180);\nconst c = a + b;", "test_live_line.js", dryRun: true, debugMode: false),
                "Start live line tracking test failed");
            var sawLiveLine = WaitForCondition(() => lineEngine.GetStatus().CurrentLine == 3, 1500, 10);
            Assert(WaitForCondition(() => !lineEngine.IsRunning, 3000), "Live line test timeout");
            Assert(sawLiveLine, "Expected non-debug Run to report live CurrentLine == 3 while inside sleep(180)");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private static void TestBossTacticsCombatGearAnalysisAndAutoLoot()
    {
        // 1. BossStrategyRegistry matching across Acts 1-3 + Cruel fallback
        var beira = BossStrategyRegistry.Match("Metadata/Monsters/Boss/HagWitch_Beira", "G1_2");
        Assert(beira.Id == "a1_beira" && beira.PrimaryElement == "Cold" && beira.PrioritizeAdds && beira.HazardMarginBonus >= 5.5f,
            $"Beira profile mismatch: {beira.Id}");
        var geonor = BossStrategyRegistry.Match("Metadata/Monsters/Boss/CountGeonor", "G1_12");
        Assert(geonor.Id == "a1_geonor" && geonor.OrbitStrafe && geonor.KiteHpPct >= 50f,
            $"Geonor profile mismatch: {geonor.Id}");
        var doryani = BossStrategyRegistry.Match("Metadata/Monsters/Boss/Doryani", "G3_15");
        Assert(doryani.Id == "a3_doryani" && doryani.PrimaryElement == "Lightning",
            $"Doryani profile mismatch: {doryani.Id}");
        var cruelFallback = BossStrategyRegistry.Match("Metadata/Monsters/UnknownBoss", "C_G2_5");
        Assert(cruelFallback.Id == "cruel_generic_boss", $"Cruel fallback mismatch: {cruelFallback.Id}");

        // 2. LootClassifier priority & non-loot exclusion (ZH + EN)
        var quest = LootClassifier.Classify("Metadata/Items/QuestItems/UnasLute", "烏娜的魯特琴");
        var exalted = LootClassifier.Classify("Metadata/Items/Currency/CurrencyAddModToRare", "崇高石");
        var gem = LootClassifier.Classify("Metadata/Items/Gems/UncutSkillGem", "未切割技能寶石");
        var bow = LootClassifier.Classify("Metadata/Items/Weapons/TwoHandWeapons/Bows/Bow1", "短弓", preferredWeaponTypes: ["Bow"]);
        var gold = LootClassifier.Classify("Metadata/Items/Currency/Gold", "54 金幣");
        var chest = LootClassifier.Classify("Metadata/Terrain/Gallows/Act1/1_2/Objects/CampsiteChest", "廢棄儲物箱");

        Assert(quest.Kind == LootKind.QuestItem && quest.ShouldPickup && quest.Priority == 100, "QuestItem classification failed");
        Assert(exalted.Kind == LootKind.Currency && exalted.ShouldPickup && exalted.Priority > gem.Priority, "Exalted must outrank gem");
        Assert(gem.Kind == LootKind.SkillGem && gem.ShouldPickup && gem.Priority > bow.Priority, "SkillGem must outrank weapon");
        Assert(bow.Kind == LootKind.Equipment && bow.ShouldPickup && bow.Priority > gold.Priority, "Preferred weapon must outrank gold");
        Assert(gold.Kind == LootKind.Gold && gold.ShouldPickup, "Gold must be pickupable");
        Assert(!chest.ShouldPickup && chest.Kind == LootKind.Other, "CampsiteChest must be excluded from ground loot");

        // 3. End-to-end JS script test: loot.findGroundItems, loot.pickupNearby (safe vs danger), combat.fightBoss & build.analyzeCombatAndGear
        var dir = CreateTempDir();
        try
        {
            var storage = new ScriptStorage(dir);
            var openGrid = new byte[80 * 80];
            Array.Fill(openGrid, (byte)5);
            var testCam = new float[16];
            testCam[0] = 0.0005f;
            testCam[5] = 0.0005f;
            testCam[15] = 1f;

            var labels = new List<Poe2Live.GroundLabelInfo>
            {
                new(0x1001, "Metadata/Terrain/Gallows/Act1/1_2/Objects/CampsiteChest", "廢棄儲物箱", 400, 500, 160, 40, 1600),
                new(0x1002, "Metadata/Items/Currency/Gold", "88 金幣", 600, 600, 120, 36, 1600),
                new(0x1003, "Metadata/Items/Currency/CurrencyAddModToRare", "崇高石", 800, 550, 130, 38, 1600),
                new(0x1004, "Metadata/Items/Weapons/TwoHandWeapons/Bows/Bow1", "獵人短弓", 950, 620, 140, 38, 1600),
            };

            var beiraEnt = new Poe2Live.EntityDot(
                Id: 777, Address: 0x777, Grid: new NumVec2(48, 40), World: new Vector3 { X = 480, Y = 400, Z = 0 },
                Category: Poe2Live.EntityCategory.Monster, Metadata: "Metadata/Monsters/Boss/HagWitch_Beira",
                HpCur: 500, HpMax: 500, Poi: true, Reaction: 0, Rarity: Poe2Live.Rarity.Unique, Opened: false,
                IsBoss: true, IsTargetable: true);

            var bossSnap = new ScriptGameSnapshot(
                InGame: true, IsFocused: true, AreaCode: "G1_2", AreaLevel: 3, AreaHash: 0xB055,
                MapVisible: false, PlayerGrid: new NumVec2(25, 40),
                PlayerWorld: new Vector3 { X = 250, Y = 400, Z = 0 }, PlayerName: "DeadeyeTest", PlayerLevel: 3,
                Vitals: new Poe2Live.Vitals(60, 66, 40, 50, 0, 0),
                Entities: [beiraEnt], Landmarks: Array.Empty<Poe2Live.Landmark>(),
                Terrain: new Poe2Live.TerrainData(openGrid, 80, 80), ExploredCount: 200,
                IsCellExplored: static (_, _) => false, CameraMatrix: testCam,
                WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080,
                NpcDialog: Poe2Live.NpcDialogInfo.Closed, Quests: Array.Empty<Poe2Live.QuestEntry>(),
                ResurrectDialog: Poe2Live.ResurrectDialogInfo.Closed,
                ProgressionUi: Poe2Live.ProgressionUiInfo.Empty,
                GroundLabels: labels);

            var bossRt = new StaticSnapshotRuntime(bossSnap);
            using var bossEngine = new ScriptEngine(bossRt, storage);
            Assert(bossEngine.RunCode("""
                const strat = combat.getBossStrategy(world.findBosses(100)[0]);
                const fr = combat.fightBoss(world.findBosses(100)[0], { timeoutMs: 3000 });
                const analysis = combat.getLastAnalysis();
                const gear = build.analyzeCombatAndGear("HagWitch_Beira");
                const blockedLoot = loot.pickupNearby({ maxDist: 50, dangerRadius: 35 });
                script.set("strat_id", strat.id);
                script.set("fight_has_report", !!(fr && fr.report && analysis && analysis.bossProfileId === "a1_beira"));
                script.set("gear_recs", gear.recommendationsZh.length);
                script.set("blocked_loot_reason", blockedLoot.reason);
                """, "test_boss_and_gear.js", dryRun: true), "Start boss+gear test failed");
            Assert(WaitForCondition(() => !bossEngine.IsRunning, 5000), "Boss+gear test timeout");
            Assert(Equals(storage.GetState("strat_id")?.ToString(), "a1_beira"), "Expected Beira strategy match");
            Assert(Equals(storage.GetState("fight_has_report"), true), "Expected structured fightBoss encounter report");
            Assert(Convert.ToInt32(storage.GetState("gear_recs")) >= 1, "Expected >= 1 gear recommendation");
            Assert(Equals(storage.GetState("blocked_loot_reason")?.ToString(), "monsters_nearby"),
                $"Loot must pause while Boss within dangerRadius, got {storage.GetState("blocked_loot_reason")}");

            // Safe area auto-loot test: must exclude chest and pick highest priority (崇高石) first
            var safeLootSnap = bossSnap with { Entities = Array.Empty<Poe2Live.EntityDot>() };
            var lootRt = new StaticSnapshotRuntime(safeLootSnap);
            using var lootEngine = new ScriptEngine(lootRt, storage);
            Assert(lootEngine.RunCode("""
                const found = loot.findGroundItems({ maxDist: 50 });
                const pr = loot.pickupNearby({ maxDist: 50, maxItems: 5, dangerRadius: 28 });
                script.set("loot_count", found.length);
                script.set("loot_top_name", found.length > 0 ? found[0].name : "");
                script.set("loot_picked", pr.picked);
                script.set("loot_first_picked", pr.items.length > 0 ? pr.items[0] : "");
                """, "test_auto_loot.js", dryRun: true), "Start auto-loot test failed");
            Assert(WaitForCondition(() => !lootEngine.IsRunning, 4000), "Auto-loot test timeout");
            Assert(Convert.ToInt32(storage.GetState("loot_count")) == 3, $"Expected 3 pickupable items (chest excluded), got {storage.GetState("loot_count")}");
            Assert(Equals(storage.GetState("loot_top_name")?.ToString(), "崇高石"), $"Expected top loot 崇高石, got {storage.GetState("loot_top_name")}");
            Assert(Convert.ToInt32(storage.GetState("loot_picked")) == 1 && Equals(storage.GetState("loot_first_picked")?.ToString(), "崇高石"),
                "Expected DryRun pickupNearby to pick highest-priority 崇高石");

            // Town portal recognition + UiRoot[8] portal label targeting + town phase-ghost NPC dedup + uniform-height dialogOptions scaling (1920x1080)
            var portalWorld = new POE2Radar.Core.Game.Vector3 { X = 110f * Poe2.WorldToGridRatio, Y = 100f * Poe2.WorldToGridRatio, Z = 0f };
            var townEntities = new List<Poe2Live.EntityDot>
            {
                new(10, 0x10, new NumVec2(374.5f, 289.5f), default, Poe2Live.EntityCategory.Npc, "Metadata/NPC/Four_Act1/Una", 0, 0, true, 1, Poe2Live.Rarity.NonMonster, false, false, true, false, false, 1f, -1, Poe2Live.LeagueMechanic.None, false, true),
                new(87, 0x87, new NumVec2(374.5f, 289.5f), default, Poe2Live.EntityCategory.Npc, "Metadata/NPC/Four_Act1/UnaVisitedAct2", 0, 0, true, 1, Poe2Live.Rarity.NonMonster, false, false, true, false, false, 1f, -1, Poe2Live.LeagueMechanic.None, false, true),
                new(46, 0x46, new NumVec2(321.5f, 284.5f), default, Poe2Live.EntityCategory.Npc, "Metadata/NPC/Four_Act1/RenlyAfterIronCount", 0, 0, true, 1, Poe2Live.Rarity.NonMonster, false, false, true, false, false, 1f, -1, Poe2Live.LeagueMechanic.None, false, true),
                new(36891, 0x9001, new NumVec2(110f, 100f), portalWorld, Poe2Live.EntityCategory.Other, "Metadata/MiscellaneousObjects/MultiplexPortal", 0, 0, false, 0, Poe2Live.Rarity.NonMonster, false, false, true),
            };
            // Portal anchor projects to (1534, 247); floating UiRoot[8] label "皆伐" sits ~65px above at virtual (2220..2320, 250..290) -> screen ~(1532, 182)
            var portalLabels = new List<Poe2Live.GroundLabelInfo>
            {
                new(0x9002, "PortalLabel", "皆伐", 2220f, 250f, 100f, 40f, 1600f),
            };
            var townDialog = new Poe2Live.NpcDialogInfo(
                true, "瓦雷克",
                [new Poe2Live.UiNode(0x555, "再會", 1478.67f, 863.70f, 51f, 38f, true, 5)],
                CanvasWidth: 2560f, CanvasHeight: 1600f);
            var townSnap = bossSnap with { AreaCode = "G1_town", Entities = townEntities, GroundLabels = portalLabels, NpcDialog = townDialog };
            var townRt = new StaticSnapshotRuntime(townSnap);
            using var townEngine = new ScriptEngine(townRt, storage);
            Assert(townEngine.RunCode("""
                const portals = world.findPortals();
                const npcs = world.findQuestNpcs();
                const opts = ui.dialogOptions();
                const ir = nav.interact("MultiplexPortal", { arriveDist: 16, expectZoneChange: true });
                script.set("town_portals", portals.length);
                script.set("town_npcs_dedup", npcs.length);
                script.set("town_npc0", npcs.length > 0 ? npcs[0].shortName : "");
                script.set("town_bye_sx", opts.length > 0 ? opts[0].screenX : 0);
                script.set("portal_interact_ok", ir && ir.ok === true);
                """, "test_town_fixes.js", dryRun: true), "Start town fixes test failed");
            Assert(WaitForCondition(() => !townEngine.IsRunning, 4000), "Town fixes test timeout");
            Assert(Convert.ToInt32(storage.GetState("town_portals")) == 1, "Expected world.findPortals() to find MultiplexPortal (even when category=Other)");
            Assert(string.Equals(storage.GetState("portal_interact_ok")?.ToString(), "true", StringComparison.OrdinalIgnoreCase), "Expected nav.interact on MultiplexPortal to succeed");
            var townLogs = string.Join("\n", townEngine.GetStatus().Logs.Select(l => l.Message));
            Assert(townLogs.Contains("ui_label:皆伐", StringComparison.Ordinal), $"Expected nav.interact to prioritize UiRoot[8] portal label '皆伐', logs:\n{townLogs}");
            Assert(Convert.ToInt32(storage.GetState("town_npcs_dedup")) == 1 && Equals(storage.GetState("town_npc0")?.ToString(), "Una"),
                $"Expected phase-ghost NPCs filtered leaving only base Una, got count={storage.GetState("town_npcs_dedup")} name={storage.GetState("town_npc0")}");
            var byeSx = Convert.ToInt32(storage.GetState("town_bye_sx"));
            // Uniform scale 1080/1600 = 0.675 -> (1478.67 + 25.5) * 0.675 = 1015px (NOT 1920/2560 -> 1128px!)
            Assert(byeSx >= 1005 && byeSx <= 1025, $"Expected uniform-height scaled dialog button screenX ~1015, got {byeSx}");

            // Broken / expired Town Portal (other end unavailable, AreaHash never changes): must fail-fast & report portalUnavailable=true
            var nearPortalEntities = new List<Poe2Live.EntityDot>
            {
                new(35482, 0x9005, new NumVec2(45f, 36f), new POE2Radar.Core.Game.Vector3 { X = 45f * Poe2.WorldToGridRatio, Y = 36f * Poe2.WorldToGridRatio, Z = 0f },
                    Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/MultiplexPortal", 0, 0, false, 0, Poe2Live.Rarity.NonMonster, false, false, true),
            };
            var brokenPortalSnap = townSnap with { Entities = nearPortalEntities, GroundLabels = Array.Empty<Poe2Live.GroundLabelInfo>() };
            var brokenPortalRt = new StaticSnapshotRuntime(brokenPortalSnap);
            using var brokenPortalEngine = new ScriptEngine(brokenPortalRt, storage);
            Assert(brokenPortalEngine.RunCode("""
                const pr = nav.interact("MultiplexPortal|TownPortal", { arriveDist: 22, expectZoneChange: true, retries: 2, zoneChangeWaitMs: 120 });
                script.set("broken_portal_ok", pr && pr.ok === true);
                script.set("broken_portal_unavail", pr && pr.portalUnavailable === true);
                script.set("broken_portal_reason", pr ? pr.reason : "");
                """, "test_broken_portal.js", dryRun: false), "Start broken portal test failed");
            Assert(WaitForCondition(() => !brokenPortalEngine.IsRunning, 5000), "Broken portal fail-fast test timed out");
            Assert(string.Equals(storage.GetState("broken_portal_ok")?.ToString(), "false", StringComparison.OrdinalIgnoreCase), "Broken portal must return ok=false");
            Assert(string.Equals(storage.GetState("broken_portal_unavail")?.ToString(), "true", StringComparison.OrdinalIgnoreCase), "Broken portal must report portalUnavailable=true");
            Assert(Equals(storage.GetState("broken_portal_reason")?.ToString(), "portal_destination_unavailable"),
                $"Expected reason=portal_destination_unavailable, got '{storage.GetState("broken_portal_reason")}'");

            // Entry-gate backtrack guard: 01_campaign_auto.js in G1_2 with spawn gate AreaTransition_Animate (dist=32) must NOT click back into town!
            var entryGateEntities = new List<Poe2Live.EntityDot>
            {
                new(15, 0x9015, new NumVec2(55f, 42f), new POE2Radar.Core.Game.Vector3 { X = 55f * Poe2.WorldToGridRatio, Y = 42f * Poe2.WorldToGridRatio, Z = 0f },
                    Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition_Animate", 0, 0, false, 0, Poe2Live.Rarity.NonMonster, false, false, true),
            };
            var g12Snap = townSnap with { AreaCode = "G1_2", AreaHash = 0x55551234, Entities = entryGateEntities, GroundLabels = Array.Empty<Poe2Live.GroundLabelInfo>() };
            var g12Rt = new StaticSnapshotRuntime(g12Snap);
            var g12Dir = CreateTempDir();
            try
            {
                var g12Storage = new ScriptStorage(g12Dir);
                using var g12Engine = new ScriptEngine(g12Rt, g12Storage);
                Assert(g12Engine.RunFile("01_campaign_auto.js", dryRun: true), "Start 01_campaign_auto entry-gate guard test failed");
                Assert(WaitForCondition(() => !g12Engine.IsRunning, 4000), "01_campaign_auto entry-gate guard test timed out");
                var g12Logs = string.Join("\n", g12Engine.GetStatus().Logs.Select(l => l.Message));
                Assert(!g12Logs.Contains("[NAV-INTERACT] 点击 AreaTransition_Animate", StringComparison.Ordinal),
                    $"01_campaign_auto.js must NOT click the spawn entry gate back to town! Logs:\n{g12Logs}");
            }
            finally
            {
                try { Directory.Delete(g12Dir, true); } catch { }
            }
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private static void TestLiveQaGuardsAndAct1StrictCombat()
    {
        var dir = CreateTempDir();
        try
        {
            var storage = new ScriptStorage(dir);
            var scenario = SimScenarios.ClearfellCampaign();

            // 1) Side-effect interception at host capability boundary in QA test mode
            var qaOpts = new QaHostOptions
            {
                QaTestMode = true,
                InstanceId = "selftest-57-guard",
                TerminateOnSideEffect = true,
                ScriptWhitelist = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "side_effect_probe.js", "stuck_probe.js" },
            };
            var sim1 = new OfflineSimulatorRuntime(scenario) { AutoRulesEnabled = false };
            using (var engine1 = new ScriptEngine(sim1, storage, qaOpts))
            {
                storage.Save("side_effect_probe.js", """
                    combat.setAutoRules(true);
                    loot.pickupNearby({ maxDist: 40 });
                    """);
                Assert(engine1.RunFile("side_effect_probe.js", dryRun: false), "Expected whitelisted script start");
                Assert(WaitForCondition(() => !engine1.IsRunning, 3000), "Expected side-effect violation to terminate session");
                var st = engine1.GetStatus();
                Assert((st.BlockedSideEffects?.Count ?? 0) >= 1, $"Expected >=1 blocked side effect, got {st.BlockedSideEffects?.Count ?? 0}");
                Assert(!sim1.AutoRulesEnabled, "AutoRulesEnabled must remain false when intercepted");
            }

            // 2) Honest StopVerified reporting on simulated stuck worker thread (never lies!)
            var stuckOpts = new QaHostOptions
            {
                QaTestMode = true,
                InstanceId = "selftest-57-stuck",
                SimulateStuckStopMs = 800,
                ScriptWhitelist = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "stuck_probe.js" },
            };
            var sim2 = new OfflineSimulatorRuntime(scenario);
            using (var engine2 = new ScriptEngine(sim2, storage, stuckOpts))
            {
                storage.Save("stuck_probe.js", "while (isRunning()) { sleep(20); }");
                Assert(engine2.RunFile("stuck_probe.js", dryRun: false), "Expected stuck probe start");
                Thread.Sleep(80);
                var stopRes = engine2.StopVerified(joinTimeoutMs: 120);
                Assert(!stopRes.WorkerExited, "StopVerified(120ms) MUST honestly report WorkerExited=false while worker is still stuck for 800ms");
                var finalStop = engine2.StopVerified(joinTimeoutMs: 1500);
                Assert(finalStop.WorkerExited, "StopVerified(1500ms) must confirm real worker exit once stuck delay finishes");
            }

            // 3) Full Act 1 strict lethal combat benchmark (unified acceptance gate shared with Program.cs)
            var report = Act1CombatBenchmark.RunFullSuite("selftest_57");
            var acceptance = report.Acceptance ?? Act1CombatBenchmark.EvaluateAcceptance(report);
            Assert(acceptance.Passed, $"Act 1 combat benchmark acceptance failed: {string.Join(" | ", acceptance.FailureReasons)}");
            Assert(report.PairedSummary.TargetHitRatePct >= 85.0, $"Expected target hit rate >= 85%, got {report.PairedSummary.TargetHitRatePct}%");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private static void TestCombatModuleAntiPackRollSmartFlaskProgressionAndPlugins()
    {
        var dir = CreateTempDir();
        try
        {
            // 1) Anti-monster-pack roll & ranged walk-kite proof
            var arena = Act1CombatBenchmark.CreateOpenArena(120, 120);
            var terrain = new Poe2Live.TerrainData(arena, 120, 120);
            var deadeye = POE2Radar.Core.Combat.CombatStrategyProfile.CreateBuiltInPresets()
                .First(p => p.Id == "deadeye_ranged_kite");
            var playerPos = new NumVec2(60f, 60f);
            // Hazard centered just West (57,60) -> naive away vector points straight East (+X) into monster pack (69..72, 58..62)!
            var packEast = new NumVec2[] { new(69f, 60f), new(71f, 62f), new(71f, 58f), new(72f, 60f) };
            var haz = new GroundHazard(9001, "Metadata/Effects/Spells/ground_effects/IceExplosion", "IceExplosion", new NumVec2(57f, 60f), 8f, 1.5f, 3f);

            var esc = POE2Radar.Core.Combat.TacticalPositioningEngine.PlanHazardEscape(
                playerPos, terrain, [haz], haz, packEast, deadeye.Range, deadeye.Evasion, canDodgeRoll: true);
            Assert(esc.IsHazardSafe, $"Expected hazard-safe escape, got {esc}");
            Assert(esc.IsMonsterSafe && esc.LandingNearbyEnemies == 0 && esc.LandingMinMonsterDist >= 11.5f,
                $"Ranged escape MUST NOT roll into East monster pack! Got target=({esc.TargetGrid.X:F1},{esc.TargetGrid.Y:F1}) minMob={esc.LandingMinMonsterDist:F1} nearby={esc.LandingNearbyEnemies}");

            // Normal spacing kite should walk-kite (not waste roll) and move strictly further from monsters
            var kite = POE2Radar.Core.Combat.TacticalPositioningEngine.PlanRangedKite(
                playerPos, terrain, Array.Empty<GroundHazard>(), packEast, packEast[0], deadeye.Range, deadeye.Evasion,
                emergencyLowHp: false, canDodgeRoll: true);
            Assert(kite.Kind == POE2Radar.Core.Combat.PositioningMoveKind.WalkKite && kite.LandingMinMonsterDist > 14f,
                $"Expected WalkKite moving safely away from pack, got {kite}");

            // 2) Smart Flask manager: zero town/OOC waste, burst reaction, recovery-window anti-double-chug, emergency trigger
            var vClock = new VirtualClock();
            var fm = new POE2Radar.Core.Combat.SmartFlaskManager(vClock);
            var townDec = fm.Evaluate(deadeye.Flasks, new POE2Radar.Core.Combat.SmartFlaskTelemetry(35f, 50f, 0f, false, IsTown: true, NearbyEnemies: 0, BossNearby: false, InHazard: false));
            Assert(!townDec.ShouldUse, "Must never drink flasks in town");

            var oocDec = fm.Evaluate(deadeye.Flasks, new POE2Radar.Core.Combat.SmartFlaskTelemetry(52f, 50f, 0f, false, IsTown: false, NearbyEnemies: 0, BossNearby: false, InHazard: false));
            Assert(!oocDec.ShouldUse, "CombatOnly smart flask must save charges out of combat at 52% HP");

            // Sudden burst hit 100 -> 74 (26% drop >= 15%) triggers life_burst immediately
            fm.Evaluate(deadeye.Flasks, new POE2Radar.Core.Combat.SmartFlaskTelemetry(100f, 80f, 0f, false, false, 3, false, false));
            vClock.AdvanceMs(200);
            var burstDec = fm.Evaluate(deadeye.Flasks, new POE2Radar.Core.Combat.SmartFlaskTelemetry(74f, 80f, 0f, false, false, 3, false, false));
            Assert(burstDec.ShouldUse && burstDec.Kind == "life_burst", $"Expected life_burst on 26% burst drop, got {burstDec}");

            // Recovery window suppresses double-chug while HP is rising (54 -> 58 -> 62)
            fm.Reset();
            int drinks = 0;
            float[] recoveryTrace = [100f, 52f, 56f, 60f, 64f];
            for (int i = 0; i < recoveryTrace.Length; i++)
            {
                if (i > 0) vClock.AdvanceMs(500);
                var d = fm.Evaluate(deadeye.Flasks, new POE2Radar.Core.Combat.SmartFlaskTelemetry(recoveryTrace[i], 80f, 0f, false, false, 3, false, false));
                if (d.ShouldUse && d.Kind.StartsWith("life", StringComparison.Ordinal)) drinks++;
            }
            Assert(drinks == 1, $"Expected exactly 1 smart life flask during recovery window, got {drinks}");

            // 3) Auto-Progression Planner: skills (non-LMB basic), connected passive tree path, requirement-safe gear upgrades
            var registry = new BuildProfileRegistry(Path.Combine(dir, "builds"), loadEmbedded: true);
            var bp = registry.GetProfile("deadeye_leveling");
            Assert(bp is not null, "Expected embedded deadeye_leveling BuildProfile");
            var ch = new CharacterState { ProfileId = bp!.Id, ClassName = bp.ClassName, Level = 8, Act = 1, AreaCode = "G1_2", BaseAttributes = new AttributeSet(24, 42, 22) };
            if (!string.IsNullOrWhiteSpace(bp.PassiveTree.ClassStartNodeId)) ch.AllocatedPassiveIds.Add(bp.PassiveTree.ClassStartNodeId);
            var bag = new List<EquipmentItem>
            {
                new()
                {
                    Id = "good_bow", Name = "Lightning Shortbow", Slot = EquipmentSlot.MainHand, ItemType = "Bow",
                    RequiredLevel = 6, RequiredAttributes = new AttributeSet(Dexterity: 20),
                    Stats = new StatBlock { FlatAddedAttackDamage = 30, IncreasedDamagePct = 35, AttackSpeedPct = 12 },
                },
                new()
                {
                    Id = "bad_helm", Name = "Impossible Int Helm", Slot = EquipmentSlot.Helm, ItemType = "Helm",
                    RequiredLevel = 6, RequiredAttributes = new AttributeSet(Intelligence: 220),
                    Stats = new StatBlock { Life = 60 },
                },
            };
            var plan = POE2Radar.Core.Combat.AutoProgressionPlanner.BuildPlan(bp, ch, bag, deadeye.Progression, unspentPassivePoints: 3);
            Assert(plan.GeneratedRotation.All(r => !r.Key.Equals("LMB", StringComparison.OrdinalIgnoreCase)), "Generated rotation must NEVER bind LMB");
            Assert(plan.PassivePlan.Count >= 3, $"Expected >=3 ordered passive steps, got {plan.PassivePlan.Count}");
            Assert(plan.EquipmentSwaps.First(s => s.CandidateName == "Lightning Shortbow").ShouldEquip, "Expected Lightning Shortbow upgrade approved");
            Assert(!plan.EquipmentSwaps.First(s => s.CandidateName == "Impossible Int Helm").ShouldEquip, "Expected Impossible Int Helm rejected for broken Int requirement");
            var (updatedCh, passivesApplied, itemsApplied) = POE2Radar.Core.Combat.AutoProgressionPlanner.ApplyPlanToCharacterState(bp, ch, bag, deadeye.Progression, unspentPassivePoints: 3);
            Assert(passivesApplied == 3 && itemsApplied == 1 && updatedCh.EquippedItems.ContainsKey(EquipmentSlot.MainHand),
                $"Expected 3 passives + 1 item applied, got passives={passivesApplied} items={itemsApplied}");

            // 4) CombatProfileStore + Sandboxed JS CombatPluginHost + ModularCombatRoutine
            var profStore = new POE2Radar.Overlay.Combat.CombatProfileStore(Path.Combine(dir, "combat_profiles"));
            var plugHost = new POE2Radar.Overlay.Combat.CombatPluginHost(Path.Combine(dir, "combat_plugins"));
            Assert(profStore.List().Count >= 5, "Expected >=5 built-in class combat presets");
            Assert(plugHost.List().Count >= 2, "Expected >=2 seeded combat plugins");

            var (okSave, errSave, infoSave) = plugHost.Save("user_test.plugin.js", """
                const PLUGIN_META = { name: "User Test", nameZh: "用户测试插件", author: "QA", archetype: "RangedKite" };
                function onDecide(ctx) {
                  if (ctx.primaryTarget) return { action: "attack", key: "Q", targetId: ctx.primaryTarget.id, reason: "user_plugin_q" };
                  return null;
                }
                function onFlask(ctx) { return null; }
                """);
            Assert(okSave && errSave is null && infoSave is { Valid: true }, $"Custom plugin save failed: {errSave}");

            // Verify infinite-loop plugin is safely bounded by Jint timeout without crashing
            plugHost.Save("hang_test.plugin.js", "function onDecide(ctx) { while (true) {} }");
            var (hangDec, hangErr) = plugHost.InvokeOnDecide("hang_test.plugin.js", new { });
            Assert(hangDec is null && !string.IsNullOrEmpty(hangErr), "Infinite-loop plugin must be terminated safely by sandbox timeout");

            // Verify ModularCombatRoutine executes user plugin override
            var customProfile = profStore.Get("deadeye_ranged_kite")!;
            customProfile.Id = "qa_custom_ranger";
            customProfile.IsBuiltIn = false;
            customProfile.CustomPluginName = "user_test.plugin.js";
            profStore.Save(customProfile);
            Assert(profStore.SetActive("qa_custom_ranger"), "Expected activating custom profile");

            var routine = new POE2Radar.Overlay.Combat.ModularCombatRoutine(profStore, plugHost, vClock);
            var mockRt = new OfflineSimulatorRuntime(SimScenarios.ClearfellCampaign());
            var snap = mockRt.GetSnapshot() with
            {
                AreaCode = "G1_2",
                PlayerGrid = new NumVec2(30f, 30f),
                Entities =
                [
                    new Poe2Live.EntityDot(701, 0x701, new NumVec2(55f, 30f), new POE2Radar.Core.Game.Vector3 { X = 55f * Poe2.WorldToGridRatio, Y = 30f * Poe2.WorldToGridRatio, Z = 0 },
                        Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Wolf/Wolf", 120, 120, Poi: false, Reaction: 0, Poe2Live.Rarity.Rare, Opened: false, IsBoss: false, IsTargetable: true),
                ],
            };
            var wm = new WorldModel(vClock);
            wm.Update(new WorldFrameInput(true, new AreaIdentity("G1_2", snap.AreaHash), 2, snap.PlayerGrid, snap.Vitals, snap.Entities, snap.Landmarks, snap.Terrain, snap.NpcDialog, snap.Quests, snap.ResurrectDialog));
            var recInput = new RecordingScriptInput();
            var arbiter = new InputArbiter(recInput);
            var navSvc = new NavigatorService(vClock);
            var tickRes = routine.EvaluateTick(snap, wm, arbiter, navSvc, CancellationToken.None);
            Assert(tickRes.Handled && tickRes.Summary.Contains("plugin_attack:Q(user_plugin_q)", StringComparison.Ordinal),
                $"Expected user plugin override 'plugin_attack:Q(user_plugin_q)', got '{tickRes.Summary}'");

            // 5) /combat page & /api/combat/* HTTP E2E
            int port;
            using (var portProbe = new TcpListener(IPAddress.Loopback, 0))
            {
                portProbe.Start();
                port = ((IPEndPoint)portProbe.LocalEndpoint).Port;
            }
            var settings = RadarSettings.Load(Path.Combine(dir, "radar_settings.json"));
            var watched = new WatchedEntities(Path.Combine(dir, "watched.json"));
            var pathing = new PathingTargets(Path.Combine(dir, "pathing.json"));
            var autoRules = new AutoRuleEngine(Path.Combine(dir, "auto_rules.json"));
            using var api = new ApiServer(() => RadarState.Empty, watched, settings, pathing, autoRules, port: port,
                buildRegistry: registry, combatProfiles: profStore, combatPlugins: plugHost);
            api.Start();
            using var http = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}") };

            var pageHtml = http.GetStringAsync("/combat").GetAwaiter().GetResult();
            Assert(pageHtml.Contains("战斗模块", StringComparison.Ordinal) && pageHtml.Contains("/api/combat/profiles", StringComparison.Ordinal), "Expected /combat bilingual UI HTML");

            var profJson = http.GetStringAsync("/api/combat/profiles").GetAwaiter().GetResult();
            Assert(profJson.Contains("deadeye_ranged_kite", StringComparison.Ordinal) && profJson.Contains("warrior_melee_slam", StringComparison.Ordinal), "Expected presets in /api/combat/profiles");

            var simResp = http.PostAsync("/api/combat/simulate", new StringContent("{}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            var simBody = simResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            Assert(simResp.IsSuccessStatusCode && simBody.Contains("\"isMonsterSafe\":true", StringComparison.Ordinal) && simBody.Contains("\"chargesSaved\":2", StringComparison.Ordinal),
                $"Expected /api/combat/simulate monster-safe & flask-saving proof, got: {simBody}");

            var progResp = http.PostAsync("/api/combat/progression/plan", new StringContent("{\"buildProfileId\":\"deadeye_leveling\",\"level\":8,\"unspentPassivePoints\":3}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            var progBody = progResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            Assert(progResp.IsSuccessStatusCode && progBody.Contains("\"passivePlan\"", StringComparison.Ordinal) && progBody.Contains("\"equipmentSwaps\"", StringComparison.Ordinal),
                $"Expected /api/combat/progression/plan response, got: {progBody}");

            var testPlugResp = http.PostAsync("/api/combat/plugins/test", new StringContent("{\"fileName\":\"deadeye_safe_kite.plugin.js\"}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            var testPlugBody = testPlugResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            Assert(testPlugResp.IsSuccessStatusCode && testPlugBody.Contains("\"ok\":true", StringComparison.Ordinal) && testPlugBody.Contains("plugin_boss_rod", StringComparison.Ordinal),
                $"Expected /api/combat/plugins/test response, got: {testPlugBody}");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private static void TestCombatRefactorUnifiedArchitectureAndPhysicsSuite()
    {
        // Live-discovered regressions: real PoE2 Beira metadata "UrchinHagBoss@2" must match a1_beira
        var beiraLiveStrat = BossStrategyRegistry.Match("Metadata/Monsters/Hags/UrchinHagBoss@2", "G1_2");
        Assert(beiraLiveStrat.Id == "a1_beira", $"Expected UrchinHagBoss@2 to match a1_beira, got {beiraLiveStrat.Id}");

        var p1 = CombatPhysicsBenchmark.RunSuite("selftest_59_p1");
        foreach (var c in p1.Cases)
            Assert(c.PassedExpectation, $"Phase 1 physics case {c.CaseId} ({c.Category}) failed: {c.ExpectationNote} [killed={c.Metrics.TargetBossKilled} hits={c.Metrics.HitsDamaged}/{c.Metrics.AttackAttempts} miss={c.Metrics.Misses} closeIn={c.Metrics.UnexpectedCloseInMoves}]");

        var acc = CombatRefactorAcceptanceSuite.RunAll("selftest_59_acc");
        foreach (var c in acc.Checks)
            Assert(c.Passed, $"Phase 4 acceptance check {c.Id} ({c.Category}) failed: {c.Summary}");
    }

    private static void TestCombatReauditFiveFixesSuite()
    {
        var rep = CombatReauditFixSuite.RunAll("selftest_60_reaudit");
        foreach (var c in rep.Checks)
            Assert(c.Passed, $"Reaudit fix check {c.Id} ({c.Area}) failed: {c.Summary}");
    }

    private static void TestBuildProgressionFiveSystemsSuite()
    {
        var rep = BuildProgressionAcceptanceSuite.RunAll("selftest_61_growth");
        foreach (var c in rep.Checks)
            Assert(c.Passed, $"Build progression check {c.Id} ({c.System}) failed: {c.Summary}");
        Assert(rep.ContinuousAct1Journey.Count >= 5, $"Expected continuous Act 1 growth log >= 5 steps, got {rep.ContinuousAct1Journey.Count}");
    }

    private static void TestWitchRetestAcceptanceSuite()
    {
        var rep = WitchRetestAcceptanceSuite.RunAll("selftest_62_witch");
        foreach (var c in rep.Checks)
            Assert(c.Passed, $"Witch retest check {c.Id} ({c.Category}) failed: {c.Summary}");
        Assert(rep.BossBeforeAfter.Count == 3, $"Expected 3 Act 1 boss before/after comparisons, got {rep.BossBeforeAfter.Count}");
        Assert(rep.ContinuousWitchJourney.Count >= 4, $"Expected continuous Witch Act 1 journey >= 4 steps, got {rep.ContinuousWitchJourney.Count}");
    }

    private sealed class CustomInputSnapshotRuntime(ScriptGameSnapshot snapshot, IScriptInput input, IClock? clock = null) : IScriptRuntime
    {
        public IScriptInput Input => input;
        public IClock Clock => clock ?? SystemClock.Instance;
        public bool AutoRulesEnabled { get; set; } = true;
        public ScriptGameSnapshot GetSnapshot() => snapshot;
        public void SetScriptPathHighlight(List<(int X, int Y)>? path, string? label) { }
    }

    private static void TestNonOccupyingInputBackendsAndUnfocusedExecution()
    {
        const uint WM_KEYDOWN = 0x0100;
        const uint WM_KEYUP = 0x0101;
        const uint WM_MOUSEMOVE = 0x0200;
        const uint WM_LBUTTONDOWN = 0x0201;
        const uint WM_LBUTTONUP = 0x0202;
        const uint WM_RBUTTONDOWN = 0x0204;
        const uint WM_RBUTTONUP = 0x0205;
        const nint fakeHwnd = 0x123456;

        // 1) WindowMessageScriptInput: mock postMessage & screenToClient, exact Win32 messages & capabilities
        var posted = new List<(nint Hwnd, uint Msg, nint WParam, nint LParam)>();
        var bgInput = new WindowMessageScriptInput(
            getHwnd: () => fakeHwnd,
            postMessage: (h, m, w, l) => { posted.Add((h, m, w, l)); return true; },
            screenToClient: (_, sx, sy) => (sx - 100, sy - 50));

        var bgCaps = bgInput.Capabilities;
        Assert(bgCaps.Mode == InputExecutionMode.BackgroundMessage, $"Expected BackgroundMessage mode, got {bgCaps.Mode}");
        Assert(!bgCaps.RequiresForegroundFocus, "WindowMessageScriptInput must have RequiresForegroundFocus == false");
        Assert(!bgCaps.RequiresMouseForegroundFocus, "WindowMessageScriptInput must have RequiresMouseForegroundFocus == false");
        Assert(!bgCaps.OccupiesPhysicalMouse, "WindowMessageScriptInput must have OccupiesPhysicalMouse == false");
        Assert(!bgCaps.OccupiesPhysicalKeyboard, "WindowMessageScriptInput must have OccupiesPhysicalKeyboard == false");
        Assert(bgCaps.SupportsBackgroundKeyboard, "WindowMessageScriptInput must support background keyboard");

        bgInput.KeyDown(0x51); // Q
        bgInput.KeyUp(0x51);
        bgInput.Tap(0x52, 5, CancellationToken.None); // R
        bgInput.MouseMove(500, 400); // client (400, 350)
        bgInput.MouseDown(MouseButton.Left);
        bgInput.MouseUp(MouseButton.Left);
        bgInput.MouseClick(620, 480, MouseButton.Left, 5, CancellationToken.None); // client (520, 430)
        bgInput.KeyDown(0x31); // held '1'
        bgInput.MouseDown(MouseButton.Right); // held RMB
        bgInput.ReleaseAll();

        Assert(posted.All(p => p.Hwnd == fakeHwnd), "All posted messages must target fakeHwnd");
        var expectedDownQ = WindowMessageScriptInput.BuildKeyLParam(0x51, isKeyUp: false);
        var expectedUpQ = WindowMessageScriptInput.BuildKeyLParam(0x51, isKeyUp: true);
        Assert(((uint)unchecked((int)expectedDownQ) & 0xFFFFu) == 1u && ((uint)unchecked((int)expectedDownQ) & 0xC0000000u) == 0u,
            $"WM_KEYDOWN lParam repeat/transition bits wrong: 0x{(uint)unchecked((int)expectedDownQ):X8}");
        Assert(((uint)unchecked((int)expectedUpQ) & 0xC0000000u) == 0xC0000000u,
            $"WM_KEYUP lParam transition/previous bits must be set: 0x{(uint)unchecked((int)expectedUpQ):X8}");

        Assert(posted[0] == (fakeHwnd, WM_KEYDOWN, (nint)0x51, expectedDownQ), $"KeyDown(Q) mismatch: {posted[0]}");
        Assert(posted[1] == (fakeHwnd, WM_KEYUP, (nint)0x51, expectedUpQ), $"KeyUp(Q) mismatch: {posted[1]}");
        Assert(posted[2].Msg == WM_KEYDOWN && posted[2].WParam == (nint)0x52
            && posted[3].Msg == WM_KEYUP && posted[3].WParam == (nint)0x52,
            "Tap(R) must emit WM_KEYDOWN then WM_KEYUP for 0x52");

        var pos400x350 = WindowMessageScriptInput.MakePosLParam(400, 350);
        Assert(posted[4] == (fakeHwnd, WM_MOUSEMOVE, (nint)0, pos400x350), $"MouseMove mismatch: {posted[4]}");
        Assert(posted[5] == (fakeHwnd, WM_LBUTTONDOWN, (nint)0x0001, pos400x350), $"MouseDown(LMB) mismatch: {posted[5]}");
        Assert(posted[6] == (fakeHwnd, WM_LBUTTONUP, (nint)0, pos400x350), $"MouseUp(LMB) mismatch: {posted[6]}");

        var pos520x430 = WindowMessageScriptInput.MakePosLParam(520, 430);
        Assert(posted[7] == (fakeHwnd, WM_MOUSEMOVE, (nint)0, pos520x430)
            && posted[8] == (fakeHwnd, WM_LBUTTONDOWN, (nint)0x0001, pos520x430)
            && posted[9] == (fakeHwnd, WM_LBUTTONUP, (nint)0, pos520x430),
            "MouseClick must emit WM_MOUSEMOVE -> WM_LBUTTONDOWN -> WM_LBUTTONUP with client coords (520, 430)");

        Assert(posted[10].Msg == WM_KEYDOWN && posted[10].WParam == (nint)0x31, "Expected held KeyDown(1)");
        Assert(posted[11].Msg == WM_RBUTTONDOWN && posted[11].WParam == (nint)0x0002, "Expected held MouseDown(RMB)");
        var releaseSlice = posted.Skip(12).ToList();
        Assert(releaseSlice.Any(p => p.Msg == WM_KEYUP && p.WParam == (nint)0x31), "ReleaseAll must emit WM_KEYUP for held '1'");
        Assert(releaseSlice.Any(p => p.Msg == WM_RBUTTONUP && p.WParam == (nint)0), "ReleaseAll must emit WM_RBUTTONUP for held RMB");

        // 2) HybridScriptInput: keyboard routes to WindowMessageScriptInput (RequiresFocusFor(false)==false), mouse requires foreground focus
        var hybridPosted = new List<(nint Hwnd, uint Msg, nint WParam, nint LParam)>();
        var hybridBg = new WindowMessageScriptInput(
            getHwnd: () => fakeHwnd,
            postMessage: (h, m, w, l) => { hybridPosted.Add((h, m, w, l)); return true; },
            screenToClient: (_, sx, sy) => (sx, sy));
        var fgStub = new ForegroundNativeInput { RestoreCursorAfterClick = true };
        var hybrid = new HybridScriptInput(hybridBg, fgStub);

        Assert(hybrid.Capabilities.Mode == InputExecutionMode.HybridBackgroundKeys, "Hybrid mode mismatch");
        Assert(!hybrid.Capabilities.RequiresFocusFor(needsMouse: false), "Hybrid keyboard ops must have RequiresFocusFor(false) == false");
        Assert(hybrid.Capabilities.RequiresFocusFor(needsMouse: true), "Hybrid mouse ops must have RequiresFocusFor(true) == true");
        Assert(!hybrid.Capabilities.OccupiesPhysicalKeyboard && hybrid.Capabilities.OccupiesPhysicalMouse,
            "Hybrid must not occupy physical keyboard while marking physical mouse occupied");
        Assert(hybrid.Capabilities.SupportsCursorRestore, "Hybrid must reflect RestoreCursorAfterClick=true");

        hybrid.KeyDown(0x51);
        hybrid.KeyUp(0x51);
        hybrid.Tap(0x31, 5, CancellationToken.None);
        Assert(hybridPosted.Count == 4
            && hybridPosted[0].Msg == WM_KEYDOWN && hybridPosted[0].WParam == (nint)0x51
            && hybridPosted[1].Msg == WM_KEYUP && hybridPosted[1].WParam == (nint)0x51
            && hybridPosted[2].Msg == WM_KEYDOWN && hybridPosted[2].WParam == (nint)0x31
            && hybridPosted[3].Msg == WM_KEYUP && hybridPosted[3].WParam == (nint)0x31,
            $"Hybrid keyboard ops must route directly to WindowMessageScriptInput, got {hybridPosted.Count} msgs");

        // 3) RemoteWorkerScriptInput + RemoteInputWorkerServer Loopback HTTP E2E (zero real OS input)
        int workerPort;
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            workerPort = ((IPEndPoint)probe.LocalEndpoint).Port;
        }
        var workerUrl = $"http://127.0.0.1:{workerPort}";
        const string sharedToken = "qa_remote_worker_token_63";
        var remoteExecutor = new RecordingScriptInput();

        using var workerServer = new RemoteInputWorkerServer(workerUrl + "/", remoteExecutor, token: sharedToken);
        using var badRemote = new RemoteWorkerScriptInput(workerUrl, token: "wrong_token");
        using var goodRemote = new RemoteWorkerScriptInput(workerUrl, token: sharedToken);

        Assert(!badRemote.CheckHealth(out var badHealth) && badHealth.Contains("401", StringComparison.Ordinal),
            $"Unauthorized CheckHealth must return 401, got: {badHealth}");
        badRemote.Tap(0x51, 10, CancellationToken.None);
        Assert(badRemote.ErrorCount >= 1 && badRemote.LastError.Contains("401", StringComparison.Ordinal),
            $"Unauthorized action must record 401 error, got count={badRemote.ErrorCount} err='{badRemote.LastError}'");
        Assert(remoteExecutor.Actions.Count == 0, "Unauthorized request must NOT execute any action");

        Assert(goodRemote.Capabilities.Mode == InputExecutionMode.RemoteWorker
            && !goodRemote.Capabilities.RequiresForegroundFocus
            && !goodRemote.Capabilities.RequiresMouseForegroundFocus
            && !goodRemote.Capabilities.OccupiesPhysicalMouse
            && !goodRemote.Capabilities.OccupiesPhysicalKeyboard
            && goodRemote.Capabilities.SupportsBackgroundMouse,
            "RemoteWorker capabilities mismatch");
        Assert(goodRemote.CheckHealth(out var okHealth) && okHealth.Contains("\"ok\":true", StringComparison.Ordinal),
            $"Authorized CheckHealth failed: {okHealth}");

        goodRemote.Tap(0x51, 12, CancellationToken.None);
        goodRemote.MouseClick(640, 360, MouseButton.Right, 12, CancellationToken.None);
        goodRemote.ReleaseAll();

        Assert(remoteExecutor.Actions.Contains("Tap:0x51"), "Remote Tap(Q) did not reach executor");
        Assert(remoteExecutor.Actions.Contains("Click:Right@640,360"), "Remote MouseClick did not reach executor");
        Assert(remoteExecutor.ReleaseAllCalls == 1, $"Expected ReleaseAllCalls=1 on remote executor, got {remoteExecutor.ReleaseAllCalls}");
        Assert(workerServer.HandledCount == 3 && goodRemote.SentCount == 3 && goodRemote.ErrorCount == 0,
            $"Expected handled=3 sent=3 errors=0, got handled={workerServer.HandledCount} sent={goodRemote.SentCount} errors={goodRemote.ErrorCount}");

        // 4) SwappableScriptInput live hot-swap + ScriptHostContext.EnsureInputReady & unfocused script execution
        using var swappable = new SwappableScriptInput(
            getHwnd: () => 0,
            initialOptions: new InputExecutionOptions(Mode: InputExecutionMode.ForegroundShared, RestoreCursorAfterClick: true));

        Assert(swappable.Capabilities.Mode == InputExecutionMode.ForegroundShared
            && swappable.Capabilities.RequiresForegroundFocus
            && swappable.Capabilities.OccupiesPhysicalMouse
            && swappable.Capabilities.OccupiesPhysicalKeyboard,
            "Swappable ForegroundShared capabilities mismatch");

        swappable.Configure(new InputExecutionOptions(Mode: InputExecutionMode.BackgroundMessage));
        Assert(swappable.Capabilities.Mode == InputExecutionMode.BackgroundMessage
            && !swappable.Capabilities.RequiresForegroundFocus
            && !swappable.Capabilities.OccupiesPhysicalMouse
            && !swappable.Capabilities.OccupiesPhysicalKeyboard,
            "Swappable BackgroundMessage capabilities mismatch");

        swappable.Configure(new InputExecutionOptions(Mode: InputExecutionMode.HybridBackgroundKeys, RestoreCursorAfterClick: true));
        Assert(swappable.Capabilities.Mode == InputExecutionMode.HybridBackgroundKeys
            && !swappable.Capabilities.RequiresFocusFor(false)
            && swappable.Capabilities.RequiresFocusFor(true)
            && !swappable.Capabilities.OccupiesPhysicalKeyboard
            && swappable.Capabilities.OccupiesPhysicalMouse,
            "Swappable HybridBackgroundKeys capabilities mismatch");

        swappable.Configure(new InputExecutionOptions(
            Mode: InputExecutionMode.RemoteWorker,
            RemoteEndpoint: workerUrl,
            RemoteToken: sharedToken));
        Assert(swappable.Capabilities.Mode == InputExecutionMode.RemoteWorker
            && !swappable.Capabilities.RequiresForegroundFocus
            && !swappable.Capabilities.OccupiesPhysicalMouse
            && !swappable.Capabilities.OccupiesPhysicalKeyboard
            && swappable.Capabilities.SupportsBackgroundMouse,
            "Swappable RemoteWorker capabilities mismatch");
        var swapStatusJson = JsonSerializer.Serialize(swappable.GetStatusSnapshot());
        Assert(swapStatusJson.Contains("\"remoteHealthy\":true", StringComparison.Ordinal),
            $"Expected Swappable RemoteWorker status remoteHealthy=true, got: {swapStatusJson}");

        var dir = CreateTempDir();
        try
        {
            var storage = new ScriptStorage(dir);
            var openGrid = new byte[40 * 40];
            Array.Fill(openGrid, (byte)5);
            var unfocusedSnap = new ScriptGameSnapshot(
                InGame: true,
                IsFocused: false,
                AreaCode: "G1_2",
                AreaLevel: 3,
                AreaHash: 0x6363,
                MapVisible: false,
                PlayerGrid: new NumVec2(20, 20),
                PlayerWorld: new Vector3 { X = 200, Y = 200, Z = 0 },
                PlayerName: "UnfocusedTester",
                PlayerLevel: 5,
                Vitals: new Poe2Live.Vitals(100, 100, 100, 100, 0, 0),
                Entities: Array.Empty<Poe2Live.EntityDot>(),
                Landmarks: Array.Empty<Poe2Live.Landmark>(),
                Terrain: new Poe2Live.TerrainData(openGrid, 40, 40),
                ExploredCount: 100,
                IsCellExplored: static (_, _) => true,
                CameraMatrix: null,
                WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080);

            // 4a) BackgroundMessage unfocused script execution: input.tap("Q") & input.mode() run without focus wait
            var bgScriptPosted = new List<(nint Hwnd, uint Msg, nint WParam, nint LParam)>();
            var bgScriptInput = new WindowMessageScriptInput(
                getHwnd: () => fakeHwnd,
                postMessage: (h, m, w, l) => { bgScriptPosted.Add((h, m, w, l)); return true; },
                screenToClient: (_, sx, sy) => (sx, sy));
            var bgRt = new CustomInputSnapshotRuntime(unfocusedSnap, bgScriptInput, new VirtualClock());
            using (var bgEngine = new ScriptEngine(bgRt, storage))
            {
                var sw = Stopwatch.StartNew();
                Assert(bgEngine.RunCode("""
                    const m = input.mode();
                    const caps = input.capabilities();
                    input.tap("Q", 10);
                    script.set("bg_mode", m);
                    script.set("bg_req_focus", caps.requiresForegroundFocus);
                    script.set("bg_occ_kb", caps.occupiesPhysicalKeyboard);
                    """, "unfocused_bg.js", dryRun: false), "Failed to run unfocused BackgroundMessage script");
                Assert(bgEngine.WaitForExit(3000), "Unfocused BackgroundMessage script timed out");
                sw.Stop();

                var st = bgEngine.GetStatus();
                Assert(st.LastError == null, $"Unfocused BackgroundMessage error: {st.LastError}");
                Assert(st.Logs.All(l => !l.Message.Contains("[WAIT]", StringComparison.Ordinal)),
                    "BackgroundMessage must NOT wait for foreground focus");
                Assert(Equals(storage.GetState("bg_mode")?.ToString(), "BackgroundMessage"),
                    $"Expected bg_mode=BackgroundMessage, got {storage.GetState("bg_mode")}");
                Assert(Equals(storage.GetState("bg_req_focus"), false), "Expected requiresForegroundFocus=false");
                Assert(Equals(storage.GetState("bg_occ_kb"), false), "Expected occupiesPhysicalKeyboard=false");
                Assert(bgScriptPosted.Any(p => p.Msg == WM_KEYDOWN && p.WParam == (nint)0x51)
                    && bgScriptPosted.Any(p => p.Msg == WM_KEYUP && p.WParam == (nint)0x51),
                    "Unfocused script input.tap('Q') must post WM_KEYDOWN/WM_KEYUP for Q");
                Assert(sw.ElapsedMilliseconds < 1500, $"Unfocused BackgroundMessage took too long: {sw.ElapsedMilliseconds}ms");
            }

            // 4b) RemoteWorker unfocused script execution: input.tap("Q") & input.mode() round-trip via HTTP without focus wait
            var actionsBefore = remoteExecutor.Actions.Count;
            var remRt = new CustomInputSnapshotRuntime(unfocusedSnap, goodRemote, new VirtualClock());
            using (var remEngine = new ScriptEngine(remRt, storage))
            {
                var sw = Stopwatch.StartNew();
                Assert(remEngine.RunCode("""
                    const m = input.mode();
                    const caps = input.capabilities();
                    input.tap("Q", 10);
                    input.click(320, 240, "LMB", 10);
                    script.set("rem_mode", m);
                    script.set("rem_bg_mouse", caps.supportsBackgroundMouse);
                    """, "unfocused_remote.js", dryRun: false), "Failed to run unfocused RemoteWorker script");
                Assert(remEngine.WaitForExit(4000), "Unfocused RemoteWorker script timed out");
                sw.Stop();

                var st = remEngine.GetStatus();
                Assert(st.LastError == null, $"Unfocused RemoteWorker error: {st.LastError}");
                Assert(st.Logs.All(l => !l.Message.Contains("[WAIT]", StringComparison.Ordinal)),
                    "RemoteWorker must NOT wait for foreground focus");
                Assert(Equals(storage.GetState("rem_mode")?.ToString(), "RemoteWorker"),
                    $"Expected rem_mode=RemoteWorker, got {storage.GetState("rem_mode")}");
                Assert(Equals(storage.GetState("rem_bg_mouse"), true), "Expected supportsBackgroundMouse=true");
                var newActions = remoteExecutor.Actions.Skip(actionsBefore).ToList();
                Assert(newActions.Contains("Tap:0x51") && newActions.Contains("Click:Left@320,240"),
                    $"Unfocused RemoteWorker script actions missing: [{string.Join(", ", newActions)}]");
                Assert(sw.ElapsedMilliseconds < 2000, $"Unfocused RemoteWorker took too long: {sw.ElapsedMilliseconds}ms");
            }

            // 4c) Direct ScriptHostContext.EnsureInputReady check on HybridScriptInput (unfocused keyboard allowed, unfocused mouse blocked)
            var hybridLogs = new List<string>();
            var hybridRt = new CustomInputSnapshotRuntime(unfocusedSnap, hybrid, new VirtualClock());
            var hybridHostCtx = new ScriptHostContext(
                hybridRt,
                storage,
                msg => hybridLogs.Add(msg),
                _ => { },
                dryRun: false,
                CancellationToken.None);
            Assert(hybridHostCtx.EnsureInputReady("tap Q", needsMouse: false),
                "HybridScriptInput EnsureInputReady(needsMouse: false) must return true when unfocused");
            Assert(!hybridHostCtx.EnsureInputReady("click", needsMouse: true),
                "HybridScriptInput EnsureInputReady(needsMouse: true) must return false when unfocused");
            Assert(hybridLogs.Any(l => l.Contains("[WAIT]", StringComparison.Ordinal)),
                "HybridScriptInput unfocused mouse check should log [WAIT]");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private static void TestAutoProgressionPluginAndCustomProgressionHooks()
    {
        var dir = CreateTempDir();
        try
        {
            var hub = POE2Radar.Overlay.Combat.CombatConfigHub.CreateIsolated(Path.Combine(dir, "hub"));
            var witchProfile = hub.Builds.GetProfile("witch_minion_leveling");
            Assert(witchProfile is not null, "Expected embedded witch_minion_leveling BuildProfile");

            var witchChar = new CharacterState
            {
                CharacterId = "selftest_64_witch_01",
                Name = "WitchProgQA",
                ProfileId = witchProfile!.Id,
                ClassName = "Witch",
                Level = 3,
                Act = 1,
                AreaCode = "G1_2",
                SpiritMax = 30,
                BaseAttributes = new AttributeSet(14, 18, 28),
                AvailablePassivePoints = 3,
                IsSynthetic = true,
            };
            if (!string.IsNullOrWhiteSpace(witchProfile.PassiveTree.ClassStartNodeId))
                witchChar.AllocatedPassiveIds.Add(witchProfile.PassiveTree.ClassStartNodeId);
            witchChar.EquippedItems[EquipmentSlot.OffHand] = new EquipmentItem
            {
                Id = "rattling_sceptre_base",
                Name = "Rattling Sceptre",
                NameZh = "响骨权杖",
                Slot = EquipmentSlot.OffHand,
                ItemType = "Sceptre",
                ItemLevel = 6,
                RequiredLevel = 1,
                GrantedFreeMinionCount = 2,
                GrantedSkillIds = ["skeletal_warrior"],
                GrantedSkillLevel = 3,
                Stats = new StatBlock { Spirit = 100, MinionSkillLevels = 1, MinionDamagePct = 15 },
            };
            witchChar.EquippedItems[EquipmentSlot.Boots] = new EquipmentItem
            {
                Id = "plain_boots_base",
                Name = "Wrapped Boots",
                NameZh = "布鞋",
                Slot = EquipmentSlot.Boots,
                ItemType = "Boots",
                ItemLevel = 2,
                RequiredLevel = 1,
                Stats = new StatBlock { EnergyShield = 12 },
            };

            hub.SwitchCharacter(witchChar, combatProfileId: "witch_minion_safe", buildProfileId: witchProfile.Id);

            // Bag gear candidates: anti-bait high-spell-DPS wand (drops 100 Spirit & 2 free warriors) + legal upgrades
            var baitSpellWand = new EquipmentItem
            {
                Id = "bait_spell_wand",
                Name = "High Spell DPS Caster Wand",
                NameZh = "高法伤陷阱法杖",
                Slot = EquipmentSlot.OffHand,
                ItemType = "Wand",
                ItemLevel = 12,
                RequiredLevel = 2,
                Stats = new StatBlock { SpellDamagePct = 65, FlatAddedSpellDamage = 28, SpellSkillLevels = 2, CastSpeedPct = 18 },
            };
            var legalUpgradeSceptre = new EquipmentItem
            {
                Id = "upgrade_rattling_sceptre",
                Name = "Commander's Rattling Sceptre",
                NameZh = "指挥官响骨权杖",
                Slot = EquipmentSlot.OffHand,
                ItemType = "Sceptre",
                ItemLevel = 12,
                RequiredLevel = 2,
                GrantedFreeMinionCount = 2,
                GrantedSkillIds = ["skeletal_warrior"],
                GrantedSkillLevel = 5,
                Stats = new StatBlock { Spirit = 130, MinionSkillLevels = 2, MinionDamagePct = 32, Life = 20 },
            };
            var legalUpgradeBoots = new EquipmentItem
            {
                Id = "upgrade_ms_cold_boots",
                Name = "Froststep Scholar Boots",
                NameZh = "冰抗移速学者靴",
                Slot = EquipmentSlot.Boots,
                ItemType = "Boots",
                ItemLevel = 10,
                RequiredLevel = 2,
                Stats = new StatBlock { MovementSpeedPct = 15, Life = 38, EnergyShield = 28, ColdRes = 22 },
            };

            var vClock = new VirtualClock();
            var logs = new List<string>();
            var plugin = new AutoProgressionPlugin(hub, vClock, msg => logs.Add(msg));
            plugin.UpdateBagCandidates([baitSpellWand, legalUpgradeSceptre, legalUpgradeBoots]);

            var openGrid = new byte[60 * 60];
            Array.Fill(openGrid, (byte)5);
            var terrain = new Poe2Live.TerrainData(openGrid, 60, 60);
            var wm = new WorldModel(vClock);
            var recInput = new RecordingScriptInput();
            var arbiter = new InputArbiter(recInput, vClock);

            ScriptGameSnapshot MakeWitchSnap(string area, uint hash, int level, int unspent, int unconfirmed) => new(
                InGame: true,
                IsFocused: true,
                AreaCode: area,
                AreaLevel: level,
                AreaHash: hash,
                MapVisible: false,
                PlayerGrid: new NumVec2(30, 30),
                PlayerWorld: new Vector3 { X = 300, Y = 300, Z = 0 },
                PlayerName: "WitchProgQA",
                PlayerLevel: level,
                Vitals: new Poe2Live.Vitals(120, 120, 90, 90, 40, 40),
                Entities: Array.Empty<Poe2Live.EntityDot>(),
                Landmarks: Array.Empty<Poe2Live.Landmark>(),
                Terrain: terrain,
                ExploredCount: 150,
                IsCellExplored: static (_, _) => true,
                CameraMatrix: null,
                WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080,
                ProgressionUi: new Poe2Live.ProgressionUiInfo(
                    HasUnspentPassiveIndicator: unspent > 0,
                    IsPassiveTreeOpen: unconfirmed > 0,
                    UnspentPassivePoints: unspent,
                    UnconfirmedPassiveChanges: unconfirmed,
                    IsSkillsPanelOpen: false,
                    IsGemCutPanelOpen: false,
                    PassiveApplyButton: unconfirmed > 0 ? new Poe2Live.UiNode(0x901, "Apply", 1200, 1450, 160, 48, true, 1) : null,
                    CanvasHeight: 1600f));

            // Tick 1: Lv 3 on G1_2 with 3 unspent passives + 2 unconfirmed Apply changes
            var snapLv3 = MakeWitchSnap("G1_2", 0x6401, level: 3, unspent: 3, unconfirmed: 2);
            wm.Update(new WorldFrameInput(true, new AreaIdentity("G1_2", snapLv3.AreaHash), 3, snapLv3.PlayerGrid, snapLv3.Vitals, snapLv3.Entities, snapLv3.Landmarks, snapLv3.Terrain, snapLv3.NpcDialog, snapLv3.Quests, snapLv3.ResurrectDialog));
            var tick1 = plugin.OnTick(snapLv3, wm, arbiter, CancellationToken.None);

            Assert(tick1.Handled && tick1.Summary.StartsWith("auto_apply_passives:2", StringComparison.Ordinal),
                $"Expected safe passive Apply click on Tick 1, got handled={tick1.Handled} summary='{tick1.Summary}'");
            Assert(plugin.AutoAppliedPassivesCount == 2, $"Expected AutoAppliedPassivesCount=2, got {plugin.AutoAppliedPassivesCount}");
            Assert(recInput.Actions.Any(a => a.StartsWith("Click:Left@", StringComparison.Ordinal)),
                "Expected arbiter MouseClick on PassiveApplyButton");

            Assert(plugin.NextPassives.Count >= 3, $"Expected >= 3 planned passive steps, got {plugin.NextPassives.Count}");
            Assert(plugin.UnspentPassivePoints == 3, $"Expected UnspentPassivePoints=3, got {plugin.UnspentPassivePoints}");

            var baitEval = plugin.PendingEquipActions.FirstOrDefault(e => e.ItemId == "bait_spell_wand");
            var sceptreEval = plugin.PendingEquipActions.FirstOrDefault(e => e.ItemId == "upgrade_rattling_sceptre");
            var bootsEval = plugin.PendingEquipActions.FirstOrDefault(e => e.ItemId == "upgrade_ms_cold_boots");
            Assert(baitEval is not null && !baitEval.Approved, $"Bait spell wand MUST be rejected, got: {baitEval}");
            Assert(sceptreEval is not null && sceptreEval.Approved, $"Legal sceptre upgrade MUST be recommended, got: {sceptreEval}");
            Assert(bootsEval is not null && bootsEval.Approved, $"Legal boots upgrade MUST be recommended, got: {bootsEval}");

            Assert(plugin.SyncedRotationCount >= 1, $"Expected rotation synced on Tick 1, got {plugin.SyncedRotationCount}");
            var syncedProfile = hub.Profiles.Get("witch_minion_safe")!;
            Assert(syncedProfile.Rotation.Count >= 1 && syncedProfile.Rotation.All(r => !r.Key.Equals("LMB", StringComparison.OrdinalIgnoreCase)),
                "Synced Witch combat rotation must be non-empty and never bind LMB");

            // Tick 2: Level-up transition Lv 3 -> Lv 10 on G1_12 (unlocks new skills/supports)
            vClock.AdvanceMs(2000);
            var snapLv10 = MakeWitchSnap("G1_12", 0x6402, level: 10, unspent: 5, unconfirmed: 0);
            wm.Update(new WorldFrameInput(true, new AreaIdentity("G1_12", snapLv10.AreaHash), 10, snapLv10.PlayerGrid, snapLv10.Vitals, snapLv10.Entities, snapLv10.Landmarks, snapLv10.Terrain, snapLv10.NpcDialog, snapLv10.Quests, snapLv10.ResurrectDialog));
            plugin.OnZoneChanged(new AreaIdentity("G1_12", snapLv10.AreaHash));
            plugin.OnTick(snapLv10, wm, arbiter, CancellationToken.None);

            Assert(plugin.LastEvaluatedLevel == 10, $"Expected LastEvaluatedLevel=10 after level-up, got {plugin.LastEvaluatedLevel}");
            Assert(plugin.PendingSkillGemActions.Count >= 2, $"Expected >= 2 skill gem actions at Lv10, got {plugin.PendingSkillGemActions.Count}");
            Assert(plugin.PendingSkillGemActions.Any(g => g.NewlyUnlocked),
                "Expected at least one NewlyUnlocked skill/support gem on Lv 3 -> Lv 10 transition");

            // Verify GetStatusSnapshot() JSON exposes all 3 pillars cleanly
            var statusJson = JsonSerializer.Serialize(plugin.GetStatusSnapshot());
            using (var doc = JsonDocument.Parse(statusJson))
            {
                var root = doc.RootElement;
                Assert(root.GetProperty("enabled").GetBoolean(), "status.enabled must be true");
                Assert(root.GetProperty("profileId").GetString() == "witch_minion_leveling", "status.profileId mismatch");
                Assert(root.GetProperty("combatProfileId").GetString() == "witch_minion_safe", "status.combatProfileId mismatch");
                Assert(root.GetProperty("lastEvaluatedLevel").GetInt32() == 10, "status.lastEvaluatedLevel mismatch");
                Assert(root.GetProperty("unspentPassivePoints").GetInt32() == 5, "status.unspentPassivePoints mismatch");
                Assert(root.GetProperty("nextPassives").GetArrayLength() >= 3, "status.nextPassives missing");
                Assert(root.GetProperty("pendingEquipActions").GetArrayLength() == 3, "status.pendingEquipActions missing");
                Assert(root.GetProperty("pendingSkillGemActions").GetArrayLength() >= 2, "status.pendingSkillGemActions missing");
                Assert(!string.IsNullOrWhiteSpace(root.GetProperty("lastSummaryZh").GetString()), "status.lastSummaryZh missing");
            }

            // 2) CombatPluginHost: save custom .plugin.js with onPassivePlan, onEquipCheck, onSkillSetup
            var plugHost = hub.Plugins;
            var preferredPassiveId = plugin.NextPassives.Count > 1 ? plugin.NextPassives[1].NodeId : plugin.NextPassives[0].NodeId;
            var customPluginCode = $$"""
                const PLUGIN_META = {
                  name: "QA Progression Hooks",
                  nameZh: "测试自动配装钩子插件",
                  author: "QA",
                  archetype: "Minion"
                };

                function onPassivePlan(ctx) {
                  return { preferredNodeIds: ["{{preferredPassiveId}}"], reason: "qa_passive_priority" };
                }

                function onEquipCheck(ctx) {
                  if (ctx.itemId === "upgrade_ms_cold_boots") {
                    return { approve: false, prioritySlot: "OffHand", reason: "qa_veto_boots" };
                  }
                  if (ctx.itemId === "bait_spell_wand") {
                    // Attempt to force-approve illegal bait wand; core legality guard must block!
                    return { approve: true, prioritySlot: "OffHand", reason: "qa_try_force_bait" };
                  }
                  return { approve: true, prioritySlot: "OffHand", reason: "qa_prefer_sceptre" };
                }

                function onSkillSetup(ctx) {
                  return { preferredSkills: ["skeletal_sniper", "essence_drain"], spiritReserveCap: 60, reason: "qa_spirit_cap" };
                }
                """;

            var (savedOk, savedErr, savedInfo) = plugHost.Save("qa_progression_hooks.plugin.js", customPluginCode);
            Assert(savedOk && savedErr is null && savedInfo is not null, $"Custom progression plugin save failed: {savedErr}");
            Assert(savedInfo!.Valid && savedInfo.HasPassiveHook && savedInfo.HasEquipHook && savedInfo.HasSkillHook,
                $"CombatPluginInfo must detect all 3 hooks: valid={savedInfo.Valid} passive={savedInfo.HasPassiveHook} equip={savedInfo.HasEquipHook} skill={savedInfo.HasSkillHook}");

            var lookedUp = plugHost.GetInfo("qa_progression_hooks.plugin.js");
            Assert(lookedUp is { Valid: true, HasPassiveHook: true, HasEquipHook: true, HasSkillHook: true },
                "GetInfo must return cached CombatPluginInfo with all 3 progression hooks");

            var (pNodes, pReason, pErr) = plugHost.InvokeOnPassivePlan("qa_progression_hooks.plugin.js", new { level = 10 });
            Assert(pErr is null && pNodes is { Count: 1 } && pNodes[0] == preferredPassiveId && pReason == "qa_passive_priority",
                $"InvokeOnPassivePlan mismatch: err={pErr} nodes={string.Join(",", pNodes ?? [])} reason={pReason}");

            var (eApprove, eSlot, eReason, eErr) = plugHost.InvokeOnEquipCheck("qa_progression_hooks.plugin.js", new { itemId = "upgrade_ms_cold_boots", slot = "Boots" });
            Assert(eErr is null && eApprove == false && eSlot == "OffHand" && eReason == "qa_veto_boots",
                $"InvokeOnEquipCheck mismatch: err={eErr} approve={eApprove} slot={eSlot} reason={eReason}");

            var (sSkills, sCap, sReason, sErr) = plugHost.InvokeOnSkillSetup("qa_progression_hooks.plugin.js", new { level = 10, spiritMax = 130 });
            Assert(sErr is null && sSkills is { Count: 2 } && sSkills[0] == "skeletal_sniper" && sCap == 60 && sReason == "qa_spirit_cap",
                $"InvokeOnSkillSetup mismatch: err={sErr} cap={sCap} reason={sReason}");

            // Verify sandbox timeout enforcement on progression hook
            plugHost.Save("qa_progression_hang.plugin.js", "function onPassivePlan(ctx) { while (true) {} }");
            var (hangNodes, _, hangErr) = plugHost.InvokeOnPassivePlan("qa_progression_hang.plugin.js", new { });
            Assert(hangNodes is null && !string.IsNullOrEmpty(hangErr),
                "Infinite-loop onPassivePlan must be terminated safely by Jint sandbox");

            // Integrate custom progression hooks live into AutoProgressionPlugin:
            // - plugin veto on legal boots takes effect (PluginOverride=true)
            // - plugin attempt to force-approve illegal bait wand is BLOCKED by anti-bait legality protection!
            var (setPlugOk, _, _) = hub.SetManualPlugin("qa_progression_hooks.plugin.js");
            Assert(setPlugOk, "SetManualPlugin(qa_progression_hooks.plugin.js) failed");
            plugin.OnTick(snapLv10, wm, arbiter, CancellationToken.None);

            Assert(plugin.NextPassives[0].NodeId == preferredPassiveId && plugin.NextPassives[0].ReasonZh.Contains("qa_passive_priority", StringComparison.Ordinal),
                $"Expected onPassivePlan to prioritize {preferredPassiveId}, got {plugin.NextPassives[0]}");
            var bootsAfterPlug = plugin.PendingEquipActions.First(e => e.ItemId == "upgrade_ms_cold_boots");
            Assert(!bootsAfterPlug.Approved && bootsAfterPlug.PluginOverride,
                $"Expected onEquipCheck veto on boots, got {bootsAfterPlug}");
            var baitAfterPlug = plugin.PendingEquipActions.First(e => e.ItemId == "bait_spell_wand");
            Assert(!baitAfterPlug.Approved && !baitAfterPlug.PluginOverride,
                $"Anti-bait legality guard MUST block plugin force-approving bait_spell_wand, got {baitAfterPlug}");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private sealed class RiverbankSkillGemChestMockRuntime : IScriptRuntime
    {
        private readonly object _lock = new();
        private readonly Poe2Live.TerrainData _terrain;
        private readonly float[] _camMatrix;
        private readonly NumVec2 _chestGrid = new(42f, 50f);
        private readonly NumVec2 _blocker2Grid = new(75f, 50f);
        private readonly int _chestScreenX;
        private readonly int _chestScreenY;
        private readonly int _gemScreenX;
        private readonly int _gemScreenY;
        private NumVec2 _playerGrid = new(30f, 50f);

        public VirtualClock VirtualClock { get; } = new(new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc));
        public IClock Clock => VirtualClock;
        public RecordingScriptInput MockInput { get; } = new();
        public IScriptInput Input => MockInput;
        public bool AutoRulesEnabled { get; set; } = true;

        public bool ChestOpened { get; private set; }
        public int ChestClickCount { get; private set; }
        public bool SkillGemDropped { get; private set; }
        public bool SkillGemPickedUp { get; private set; }
        public int GemClickCount { get; private set; }

        public RiverbankSkillGemChestMockRuntime()
        {
            const int W = 120, H = 100;
            var walk = new byte[W * H];
            Array.Fill(walk, (byte)5);
            _terrain = new Poe2Live.TerrainData(walk, W, H);

            _camMatrix = new float[16];
            _camMatrix[0] = 0.0005f;
            _camMatrix[5] = 0.0005f;
            _camMatrix[15] = 1f;

            // Compute exact screen coordinates matching WorldApi.gridToScreen / LootApi ground label scaling (1920x1080, canvas 1600)
            var chestWorldX = _chestGrid.X * Poe2.WorldToGridRatio;
            var chestWorldY = _chestGrid.Y * Poe2.WorldToGridRatio;
            _chestScreenX = (int)Math.Round((1.0 + chestWorldX * 0.0005) * 0.5 * 1920.0);
            _chestScreenY = (int)Math.Round((1.0 - chestWorldY * 0.0005) * 0.5 * 1080.0);

            // Ground label virtual rect: (1280, 760, 160, 42) on CanvasHeight=1600 -> scale 1080/1600 = 0.675 -> (918, 527)
            _gemScreenX = (int)Math.Round((1280.0 + 80.0) * (1080.0 / 1600.0));
            _gemScreenY = (int)Math.Round((760.0 + 21.0) * (1080.0 / 1600.0));

            MockInput.OnAction = OnInputAction;
        }

        private void OnInputAction(string action)
        {
            if (!action.StartsWith("Click:Left@", StringComparison.Ordinal)) return;
            var coords = action["Click:Left@".Length..].Split(',');
            if (coords.Length != 2 || !int.TryParse(coords[0], out var sx) || !int.TryParse(coords[1], out var sy))
                return;

            lock (_lock)
            {
                if (!ChestOpened && Math.Abs(sx - _chestScreenX) <= 45 && Math.Abs(sy - _chestScreenY) <= 45)
                {
                    ChestClickCount++;
                    ChestOpened = true;
                    SkillGemDropped = true;
                    return;
                }

                if (SkillGemDropped && !SkillGemPickedUp && Math.Abs(sx - _gemScreenX) <= 45 && Math.Abs(sy - _gemScreenY) <= 45)
                {
                    GemClickCount++;
                    SkillGemPickedUp = true;
                }
            }
        }

        public ScriptGameSnapshot GetSnapshot()
        {
            lock (_lock)
            {
                var entities = new List<Poe2Live.EntityDot>
                {
                    new(
                        Id: 48,
                        Address: 0x4800,
                        Grid: _chestGrid,
                        World: new Vector3 { X = _chestGrid.X * Poe2.WorldToGridRatio, Y = _chestGrid.Y * Poe2.WorldToGridRatio, Z = 0 },
                        Category: Poe2Live.EntityCategory.Chest,
                        Metadata: "Metadata/Chests/GallowsTutorialChest1",
                        HpCur: 0, HpMax: 0, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.NonMonster,
                        Opened: ChestOpened, IsBoss: false, IsTargetable: !ChestOpened, IsLocked: true, IsLarge: true),
                    new(
                        Id: 6,
                        Address: 0x0600,
                        Grid: _blocker2Grid,
                        World: new Vector3 { X = _blocker2Grid.X * Poe2.WorldToGridRatio, Y = _blocker2Grid.Y * Poe2.WorldToGridRatio, Z = 0 },
                        Category: Poe2Live.EntityCategory.Object,
                        Metadata: "Metadata/Terrain/Gallows/Act1/1_1/Objects/TutorialBlocker2",
                        HpCur: 0, HpMax: 0, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.NonMonster,
                        Opened: false, IsBoss: false, IsTargetable: true),
                };

                var groundLabels = new List<Poe2Live.GroundLabelInfo>();
                if (SkillGemDropped && !SkillGemPickedUp)
                {
                    groundLabels.Add(new Poe2Live.GroundLabelInfo(
                        Address: 0x7701,
                        Metadata: "Metadata/Items/Gems/UncutSkillGem",
                        Text: "未切割技能寶石",
                        X: 1280f, Y: 760f, Width: 160f, Height: 42f, CanvasHeight: 1600f));
                    entities.Add(new Poe2Live.EntityDot(
                        Id: 49,
                        Address: 0x4900,
                        Grid: new NumVec2(43f, 51f),
                        World: new Vector3 { X = 43f * Poe2.WorldToGridRatio, Y = 51f * Poe2.WorldToGridRatio, Z = 0 },
                        Category: Poe2Live.EntityCategory.Loot,
                        Metadata: "Metadata/Items/Gems/UncutSkillGem",
                        HpCur: 0, HpMax: 0, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.NonMonster,
                        Opened: false, IsBoss: false, IsTargetable: true));
                }

                return new ScriptGameSnapshot(
                    InGame: true,
                    IsFocused: true,
                    AreaCode: "G1_1",
                    AreaLevel: 1,
                    AreaHash: 0xA1C5E571,
                    MapVisible: false,
                    PlayerGrid: _playerGrid,
                    PlayerWorld: new Vector3 { X = _playerGrid.X * Poe2.WorldToGridRatio, Y = _playerGrid.Y * Poe2.WorldToGridRatio, Z = 0 },
                    PlayerName: "RiverbankQA",
                    PlayerLevel: 1,
                    Vitals: new Poe2Live.Vitals(60, 60, 40, 40, 0, 0),
                    Entities: entities,
                    Landmarks: Array.Empty<Poe2Live.Landmark>(),
                    Terrain: _terrain,
                    ExploredCount: 120,
                    IsCellExplored: static (_, _) => true,
                    CameraMatrix: _camMatrix,
                    WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080,
                    NpcDialog: Poe2Live.NpcDialogInfo.Closed,
                    Quests: Array.Empty<Poe2Live.QuestEntry>(),
                    ResurrectDialog: Poe2Live.ResurrectDialogInfo.Closed,
                    ProgressionUi: Poe2Live.ProgressionUiInfo.Empty,
                    GroundLabels: groundLabels);
            }
        }

        public void SetScriptPathHighlight(List<(int X, int Y)>? path, string? label) { }
    }

    private static void TestAct1RiverbankSkillGemChestAndTutorialBlocker2()
    {
        var dir = CreateTempDir();
        try
        {
            var storage = new ScriptStorage(dir);

            // 1) Verify WorldQueryApi.findChests(onlyClosed=true vs false) on live-observed GallowsTutorialChest1 flags
            var openGrid = new byte[80 * 80];
            Array.Fill(openGrid, (byte)5);
            var chestSnap = new ScriptGameSnapshot(
                InGame: true, IsFocused: true, AreaCode: "G1_1", AreaLevel: 1, AreaHash: 0x1111,
                MapVisible: false, PlayerGrid: new NumVec2(30, 50), PlayerWorld: new Vector3 { X = 300, Y = 500, Z = 0 },
                PlayerName: "ChestFlagQA", PlayerLevel: 1, Vitals: new Poe2Live.Vitals(60, 60, 40, 40, 0, 0),
                Entities:
                [
                    new Poe2Live.EntityDot(48, 0x4800, new NumVec2(39, 50), new Vector3 { X = 390, Y = 500, Z = 0 },
                        Poe2Live.EntityCategory.Chest, "Metadata/Chests/GallowsTutorialChest1", 0, 0, false, 0,
                        Poe2Live.Rarity.NonMonster, Opened: true, IsBoss: false, IsTargetable: true, IsLocked: true, IsLarge: true),
                    new Poe2Live.EntityDot(49, 0x4900, new NumVec2(45, 50), new Vector3 { X = 450, Y = 500, Z = 0 },
                        Poe2Live.EntityCategory.Chest, "Metadata/Chests/NormalChest1", 0, 0, false, 0,
                        Poe2Live.Rarity.NonMonster, Opened: false, IsBoss: false, IsTargetable: true, IsLocked: false, IsLarge: false),
                ],
                Landmarks: Array.Empty<Poe2Live.Landmark>(),
                Terrain: new Poe2Live.TerrainData(openGrid, 80, 80),
                ExploredCount: 50, IsCellExplored: static (_, _) => true, CameraMatrix: null,
                WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080);
            var flagRt = new StaticSnapshotRuntime(chestSnap, new VirtualClock());
            using (var flagEngine = new ScriptEngine(flagRt, storage))
            {
                Assert(flagEngine.RunCode("""
                    const closedOnly = world.findChests(true);
                    const allTargetable = world.findChests(false);
                    script.set("closed_count", closedOnly.length);
                    script.set("all_targetable_count", allTargetable.length);
                    script.set("has_gallows_chest", allTargetable.some(c => c.id === 48));
                    """, "test_find_chests.js", dryRun: true), "Failed to run findChests test");
                Assert(flagEngine.WaitForExit(3000), "findChests test timed out");
                Assert(Convert.ToInt32(storage.GetState("closed_count")) == 1,
                    $"findChests(true) must remain backward compatible (only !Opened), got {storage.GetState("closed_count")}");
                Assert(Convert.ToInt32(storage.GetState("all_targetable_count")) == 2 && Equals(storage.GetState("has_gallows_chest"), true),
                    "findChests(false) must return all targetable chests including GallowsTutorialChest1");
            }

            // 2) Full G1_1 offline simulation of campaign_act1.js with GallowsTutorialChest1 + TutorialBlocker2 + Uncut Skill Gem drop
            var act1Dir = CreateTempDir();
            try
            {
                var act1Storage = new ScriptStorage(act1Dir);
                act1Storage.SetState("max_ticks", 4);
                var rt = new RiverbankSkillGemChestMockRuntime();
                using var engine = new ScriptEngine(rt, act1Storage);

                Assert(engine.RunFile("campaign_act1.js", dryRun: false), "Failed to start campaign_act1.js");
                Assert(engine.WaitForExit(8000), "campaign_act1.js Riverbank skill gem chest test timed out");

                var st = engine.GetStatus();
                var allLogs = string.Join("\n", st.Logs.Select(l => l.Message));
                Assert(st.LastError == null, $"campaign_act1.js error: {st.LastError}\nLogs:\n{allLogs}");

                Assert(rt.ChestClickCount >= 1 && rt.ChestOpened,
                    $"Expected campaign_act1.js to click & open GallowsTutorialChest1 (#48), clicks={rt.ChestClickCount} opened={rt.ChestOpened}\nLogs:\n{allLogs}");
                Assert(rt.SkillGemDropped && rt.SkillGemPickedUp && rt.GemClickCount >= 1,
                    $"Expected campaign_act1.js to pick up dropped Uncut Skill Gem, dropped={rt.SkillGemDropped} picked={rt.SkillGemPickedUp} clicks={rt.GemClickCount}\nLogs:\n{allLogs}");
                Assert(!rt.MockInput.Actions.Contains("Tap:0x49"),
                    $"TutorialBlocker2 must NOT trigger Stage 1 inventory-open ('I') loop! Actions: [{string.Join(", ", rt.MockInput.Actions)}]");
                Assert(allLogs.Contains("[A1-CHEST]", StringComparison.Ordinal) && allLogs.Contains("#48", StringComparison.Ordinal),
                    $"Expected [A1-CHEST] log for GallowsTutorialChest1 #48.\nLogs:\n{allLogs}");
                Assert(allLogs.Contains("TutorialBlocker2", StringComparison.Ordinal),
                    $"Expected TutorialBlocker2 handling log after opening skill gem chest.\nLogs:\n{allLogs}");
            }
            finally
            {
                try { Directory.Delete(act1Dir, true); } catch { }
            }
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private static void TestCombatMoveAvoidsCheckpointAndInteractableLabels()
    {
        // Build a synthetic snapshot with no camera matrix (isometric fallback) where a Checkpoint
        // UiRoot[8] floating label sits directly on the raw fallback click point.
        var baseSnap = new ScriptGameSnapshot(
            InGame: true,
            IsFocused: true,
            AreaCode: "G1_1",
            AreaLevel: 1,
            AreaHash: 0xCAFE1234,
            MapVisible: false,
            PlayerGrid: new NumVec2(100, 100),
            PlayerWorld: default,
            PlayerName: "Witch",
            PlayerLevel: 2,
            Vitals: null,
            Entities: Array.Empty<Poe2Live.EntityDot>(),
            Landmarks: Array.Empty<Poe2Live.Landmark>(),
            Terrain: null,
            ExploredCount: 100,
            IsCellExplored: (_, _) => true,
            CameraMatrix: null,
            WindowX: 0,
            WindowY: 0,
            WindowWidth: 1920,
            WindowHeight: 1080,
            GroundLabels: Array.Empty<Poe2Live.GroundLabelInfo>());

        var (rawX, rawY) = Modules.NavigatorService.ComputeSafeScreenPoint(baseSnap, 118, 100);

        // Place a Checkpoint UiRoot[8] label (1600p virtual coords) centered directly on (rawX, rawY)
        var invScale = 1600.0f / 1080.0f;
        var labelW = 220f;
        var labelH = 56f;
        var cpLabel = new Poe2Live.GroundLabelInfo(
            Address: 0x123456,
            Metadata: "Metadata/Terrain/Gallows/Objects/Checkpoint",
            Text: "檢查點",
            X: rawX * invScale - labelW * 0.5f,
            Y: rawY * invScale - labelH * 0.5f,
            Width: labelW,
            Height: labelH,
            CanvasHeight: 1600f);

        var snapWithLabel = baseSnap with { GroundLabels = [cpLabel] };
        var (safeX, safeY) = Modules.NavigatorService.ComputeSafeScreenPoint(snapWithLabel, 118, 100);

        var scale = 1080.0 / 1600.0;
        var lLeft = (int)Math.Round(cpLabel.X * scale) - 16;
        var lTop = (int)Math.Round(cpLabel.Y * scale) - 16;
        var lRight = (int)Math.Round((cpLabel.X + cpLabel.Width) * scale) + 16;
        var lBottom = (int)Math.Round((cpLabel.Y + cpLabel.Height) * scale) + 16;

        var hitLabel = safeX >= lLeft && safeX <= lRight && safeY >= lTop && safeY <= lBottom;
        Assert(!hitLabel,
            $"ComputeSafeScreenPoint must deflect off Checkpoint label [{lLeft},{lTop}..{lRight},{lBottom}], got ({safeX},{safeY}) from raw ({rawX},{rawY})");
        Assert(safeX >= (int)(1920 * 0.14f) && safeX <= (int)(1920 * 0.86f)
            && safeY >= (int)(1080 * 0.14f) && safeY <= (int)(1080 * 0.78f),
            $"Deflected point ({safeX},{safeY}) must remain inside playable viewport bounds");
    }

    private static void Test67_ProactiveBossThreatPerceptionAndEvasion()
    {
        var dir = CreateTempDir();
        try
        {
            var hub = POE2Radar.Overlay.Combat.CombatConfigHub.CreateIsolated(Path.Combine(dir, "hub"));
            hub.SetManualProfile("deadeye_ranged_kite");
            var openArena = Act1CombatBenchmark.CreateOpenArena(120, 120);

            (POE2Radar.Overlay.Combat.CombatEncounterResult Enc, StrictSimulationMetrics Metrics, POE2Radar.Overlay.Combat.CombatSessionState Session) RunBossScenario(
                StrictScenarioConfig cfg,
                long sessionId,
                int timeoutMs,
                bool disableAutoFlask = false)
            {
                var sim = new StrictCombatSimulator(cfg);
                var svc = new POE2Radar.Overlay.Combat.UnifiedCombatService(hub, sim.Clock);
                var session = new POE2Radar.Overlay.Combat.CombatSessionState(sessionId, sim.Clock);
                var arbiter = new InputArbiter(sim.Input, sim.Clock);
                var spec = new POE2Radar.Core.Combat.CombatEngagementSpec(
                    Caller: cfg.Name,
                    IsBossEncounter: true,
                    EngageRadius: 52f,
                    AllowChase: true,
                    DodgeHazards: true,
                    AutoResurrect: false,
                    TimeoutMs: timeoutMs);
                var enc = svc.RunEncounterLoop(sim, arbiter, spec, session, dryRun: false, disableAutoFlask: disableAutoFlask, ct: CancellationToken.None);
                return (enc, sim.BuildMetrics(), session);
            }

            // 1. Non-Entity Boss Cleave Cone + Whiff Punish
            var s1Cfg = new StrictScenarioConfig(
                Name: "T67_S1_BossConeCleaveAndWhiffPunish",
                AreaCode: "G1_test",
                AreaHash: 0x6701,
                Seed: 6701,
                GridWidth: 120,
                GridHeight: 120,
                Walkable: openArena,
                SpawnX: 60f,
                SpawnY: 60f,
                PlayerHpMax: 240,
                PlayerManaStart: 180,
                PlayerManaMax: 180,
                Enemies:
                [
                    new StrictEnemySpec(
                        Id: 6710,
                        Metadata: "Metadata/Monsters/Boss/TestApexBoss",
                        X: 79f,
                        Y: 60f,
                        HpMax: 2400,
                        IsBoss: true,
                        Rarity: Poe2Live.Rarity.Unique,
                        MoveSpeed: 0f,
                        BossActions:
                        [
                            new StrictBossActionSpec(300, "boss_heavy_cleave", "Cone", 560f, 240f, 950f, 26f, 0f, 42f, 180),
                            new StrictBossActionSpec(2200, "boss_heavy_cleave", "Cone", 560f, 240f, 950f, 26f, 0f, 42f, 180),
                        ]),
                ],
                Hazards: Array.Empty<StrictHazardSpec>(),
                BudgetMs: 4200);

            var (e1, m1, s1) = RunBossScenario(s1Cfg, sessionId: 6701, timeoutMs: 4200);
            Assert(!m1.PlayerDied, $"Scenario 1 player died: fatal='{m1.FirstFatalEvent}' at {m1.FirstDeathAtMs}ms");
            Assert(m1.BossActionHazardsTotal >= 2, $"Scenario 1 expected >=2 boss action hazards, got {m1.BossActionHazardsTotal}");
            Assert(m1.BossActionHazardsHit == 0, $"Scenario 1 expected 0 boss cleave hits, got {m1.BossActionHazardsHit} ({string.Join(" | ", m1.PreDeathRingBuffer.TakeLast(6))})");
            Assert(e1.HazardsDodgedConfirmed >= 1, $"Scenario 1 expected >=1 confirmed hazard dodge, got {e1.HazardsDodgedConfirmed}");
            Assert(s1.WhiffPunishAttacks >= 1, $"Scenario 1 expected >=1 whiff punish attack during boss recovery, got {s1.WhiffPunishAttacks}");

            // 2. High-Speed Linear Boss Charge + Monster Pack Avoidance
            var s2Cfg = new StrictScenarioConfig(
                Name: "T67_S2_BossLinearChargeAndPackAvoid",
                AreaCode: "G1_test",
                AreaHash: 0x6702,
                Seed: 6702,
                GridWidth: 120,
                GridHeight: 120,
                Walkable: openArena,
                SpawnX: 60f,
                SpawnY: 60f,
                PlayerHpMax: 240,
                PlayerManaStart: 180,
                PlayerManaMax: 180,
                Enemies:
                [
                    new StrictEnemySpec(
                        Id: 6720,
                        Metadata: "Metadata/Monsters/Boss/TestApexBoss",
                        X: 84f,
                        Y: 60f,
                        HpMax: 2400,
                        IsBoss: true,
                        Rarity: Poe2Live.Rarity.Unique,
                        MoveSpeed: 0f,
                        BossActions:
                        [
                            new StrictBossActionSpec(50, "boss_linear_charge", "Line", 360f, 650f, 600f, 38f, 5.5f, 0f, 180,
                                AimAtPlayerOnStart: true, IsChargeDash: true, ChargeSpeed: 38f),
                        ]),
                    new StrictEnemySpec(6721, "Metadata/Monsters/Wolf/WolfPack1", 60f, 68f, 400, IsBoss: false, Rarity: Poe2Live.Rarity.Normal, MoveSpeed: 0f),
                    new StrictEnemySpec(6722, "Metadata/Monsters/Wolf/WolfPack2", 63f, 69f, 400, IsBoss: false, Rarity: Poe2Live.Rarity.Normal, MoveSpeed: 0f),
                    new StrictEnemySpec(6723, "Metadata/Monsters/Wolf/WolfPack3", 57f, 69f, 400, IsBoss: false, Rarity: Poe2Live.Rarity.Normal, MoveSpeed: 0f),
                ],
                Hazards: Array.Empty<StrictHazardSpec>(),
                BudgetMs: 2400);

            var (_, m2, _) = RunBossScenario(s2Cfg, sessionId: 6702, timeoutMs: 2400);
            Assert(!m2.PlayerDied, $"Scenario 2 player died: fatal='{m2.FirstFatalEvent}' at {m2.FirstDeathAtMs}ms");
            Assert(m2.BossActionHazardsTotal >= 1, $"Scenario 2 expected >=1 boss charge hazard, got {m2.BossActionHazardsTotal}");
            Assert(m2.BossActionHazardsHit == 0, $"Scenario 2 expected 0 boss charge hits, got {m2.BossActionHazardsHit} ({string.Join(" | ", m2.PreDeathRingBuffer.TakeLast(6))})");
            Assert(m2.RollsIntoMonsterPack == 0, $"Scenario 2 must NEVER roll into +Y monster pack, got RollsIntoMonsterPack={m2.RollsIntoMonsterPack}");

            // 3. Two-Hit Double Slam (TTC Tiered Walk-Out + Roll Preservation)
            var s3Cfg = new StrictScenarioConfig(
                Name: "T67_S3_DoubleSlamTtcTiering",
                AreaCode: "G1_test",
                AreaHash: 0x6703,
                Seed: 6703,
                GridWidth: 120,
                GridHeight: 120,
                Walkable: openArena,
                SpawnX: 60f,
                SpawnY: 60f,
                PlayerHpMax: 240,
                PlayerManaStart: 180,
                PlayerManaMax: 180,
                Enemies:
                [
                    new StrictEnemySpec(
                        Id: 6730,
                        Metadata: "Metadata/Monsters/Boss/TestApexBoss",
                        X: 86f,
                        Y: 60f,
                        HpMax: 2400,
                        IsBoss: true,
                        Rarity: Poe2Live.Rarity.Unique,
                        MoveSpeed: 0f,
                        BossActions:
                        [
                            new StrictBossActionSpec(500, "boss_slam_1", "Circle", 780f, 200f, 200f, 24f, 12f, 0f, 160),
                            new StrictBossActionSpec(1500, "boss_slam_2", "Circle", 300f, 220f, 700f, 24f, 12f, 0f, 160),
                        ]),
                ],
                Hazards: Array.Empty<StrictHazardSpec>(),
                DodgeRollMaxDistance: 10.5f,
                DodgeRollCooldownMs: 600,
                BudgetMs: 3200);

            var (e3, m3, _) = RunBossScenario(s3Cfg, sessionId: 6703, timeoutMs: 3200);
            Assert(!m3.PlayerDied, $"Scenario 3 player died: fatal='{m3.FirstFatalEvent}' at {m3.FirstDeathAtMs}ms");
            Assert(m3.BossActionHazardsTotal >= 2, $"Scenario 3 expected >=2 double-slam hazards, got {m3.BossActionHazardsTotal}");
            Assert(m3.BossActionHazardsHit == 0, $"Scenario 3 expected 0 double-slam hits, got {m3.BossActionHazardsHit} ({string.Join(" | ", m3.PreDeathRingBuffer.TakeLast(6))})");
            Assert(e3.HazardsDodgedConfirmed >= 1, $"Scenario 3 expected >=1 confirmed hazard dodge, got {e3.HazardsDodgedConfirmed}");

            // 4. Long-Range Projectile Barrage (Velocity Obstacle + Dead Reckoning)
            var s4Cfg = new StrictScenarioConfig(
                Name: "T67_S4_LongRangeProjectileBarrage",
                AreaCode: "G1_test",
                AreaHash: 0x6704,
                Seed: 6704,
                GridWidth: 120,
                GridHeight: 120,
                Walkable: openArena,
                SpawnX: 48f,
                SpawnY: 60f,
                PlayerHpMax: 240,
                PlayerManaStart: 180,
                PlayerManaMax: 180,
                Enemies:
                [
                    new StrictEnemySpec(
                        Id: 6740,
                        Metadata: "Metadata/Monsters/Boss/TestApexBoss",
                        X: 80f,
                        Y: 60f,
                        HpMax: 2800,
                        IsBoss: true,
                        Rarity: Poe2Live.Rarity.Unique,
                        MoveSpeed: 0f),
                ],
                Hazards: Array.Empty<StrictHazardSpec>(),
                BudgetMs: 4200,
                HostileProjectiles:
                [
                    new StrictHostileProjectileSpec(6741, "Metadata/Projectiles/BossBarrageOrb", 80f, 60f, 32f, 4.0f, 400, 140, AimAtPlayerOnSpawn: true),
                    new StrictHostileProjectileSpec(6742, "Metadata/Projectiles/BossBarrageOrb", 80f, 60f, 32f, 4.0f, 1300, 140, AimAtPlayerOnSpawn: true),
                    new StrictHostileProjectileSpec(6743, "Metadata/Projectiles/BossBarrageOrb", 80f, 60f, 32f, 4.0f, 2200, 140, AimAtPlayerOnSpawn: true),
                ]);

            var (_, m4, _) = RunBossScenario(s4Cfg, sessionId: 6704, timeoutMs: 4200);
            Assert(!m4.PlayerDied, $"Scenario 4 player died: fatal='{m4.FirstFatalEvent}' at {m4.FirstDeathAtMs}ms");
            Assert(m4.HostileProjectilesTotal >= 3, $"Scenario 4 expected >=3 hostile projectiles, got {m4.HostileProjectilesTotal}");
            Assert(m4.HostileProjectilesHit == 0, $"Scenario 4 expected 0 hostile projectile hits, got {m4.HostileProjectilesHit} ({string.Join(" | ", m4.PreDeathRingBuffer.TakeLast(6))})");

            // 5a. Unknown Visual Entity Telemetry on Boss HP Drop
            var s5Cfg = new StrictScenarioConfig(
                Name: "T67_S5_UnknownVisualTelemetry",
                AreaCode: "G1_test",
                AreaHash: 0x6705,
                Seed: 6705,
                GridWidth: 120,
                GridHeight: 120,
                Walkable: openArena,
                SpawnX: 50f,
                SpawnY: 60f,
                PlayerHpMax: 240,
                PlayerManaStart: 140,
                PlayerManaMax: 140,
                Enemies:
                [
                    new StrictEnemySpec(
                        Id: 6750,
                        Metadata: "Metadata/Monsters/Boss/TestApexBoss",
                        X: 75f,
                        Y: 60f,
                        HpMax: 2000,
                        IsBoss: true,
                        Rarity: Poe2Live.Rarity.Unique,
                        MoveSpeed: 0f,
                        BossActions:
                        [
                            new StrictBossActionSpec(300, "boss_void_pulse", "Circle", 0f, 120f, 300f, 45f, 45f, 0f, 60),
                        ]),
                ],
                Hazards: Array.Empty<StrictHazardSpec>(),
                BudgetMs: 900,
                UnknownVisuals:
                [
                    new StrictUnknownVisualSpec(99001, "Metadata/Effects/Spells/boss_unknown_void_glyph", 52f, 60f, 2.35f, SpawnAtMs: 100, ExpireAtMs: 1200),
                ]);

            var (_, m5, s5) = RunBossScenario(s5Cfg, sessionId: 6705, timeoutMs: 900, disableAutoFlask: true);
            Assert(!m5.PlayerDied, $"Check 5a player died unexpectedly: {m5.FirstFatalEvent}");
            Assert(s5.UnknownVisualTelemetryCount >= 1,
                $"Check 5a expected UnknownVisualTelemetryCount >= 1 on Boss HP drop, got {s5.UnknownVisualTelemetryCount}");
            Assert(s5.UnknownVisualTelemetryEvents.Any(ev =>
                    ev.Contains("boss_unknown_void_glyph", StringComparison.Ordinal)
                    && ev.Contains("2.35", StringComparison.Ordinal)),
                $"Check 5a telemetry must include 'boss_unknown_void_glyph' and scale '2.35', got: [{string.Join(" | ", s5.UnknownVisualTelemetryEvents)}]");

            // 5b. HazardDodgePlugin direct tick on non-entity Boss Cone cleave Startup
            var vClock = new VirtualClock(new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc));
            var wm = new WorldModel(vClock);
            var terrain = new Poe2Live.TerrainData(openArena, 120, 120);
            var coneBoss = new Poe2Live.EntityDot(
                Id: 6751,
                Address: 0x6751,
                Grid: new NumVec2(68f, 60f),
                World: new Vector3 { X = 68f * Poe2.WorldToGridRatio, Y = 60f * Poe2.WorldToGridRatio, Z = 0f },
                Category: Poe2Live.EntityCategory.Monster,
                Metadata: "Metadata/Monsters/Boss/TestApexBoss",
                HpCur: 800,
                HpMax: 800,
                Poi: true,
                Reaction: 0,
                Rarity: Poe2Live.Rarity.Unique,
                Opened: false,
                IsBoss: true,
                IsTargetable: true,
                Rotation: MathF.PI,
                Action: new Poe2Live.EntityActionState(
                    SkillName: "boss_heavy_cleave",
                    SkillId: 1001,
                    Phase: Poe2Live.ActorActionPhase.Startup,
                    ElapsedMs: 300f,
                    StartupMs: 560f,
                    ActiveMs: 240f,
                    RecoveryMs: 950f,
                    DestinationGrid: new NumVec2(42f, 60f),
                    ShapeHint: "Cone",
                    Range: 26f,
                    WidthOrRadius: 0f,
                    HalfAngleDeg: 42f));

            var coneSnap = new ScriptGameSnapshot(
                InGame: true,
                IsFocused: true,
                AreaCode: "G1_test",
                AreaLevel: 4,
                AreaHash: 0x6751,
                MapVisible: false,
                PlayerGrid: new NumVec2(50f, 60f),
                PlayerWorld: new Vector3 { X = 50f * Poe2.WorldToGridRatio, Y = 60f * Poe2.WorldToGridRatio, Z = 0f },
                PlayerName: "DeadeyeTest",
                PlayerLevel: 4,
                Vitals: new Poe2Live.Vitals(240, 240, 160, 160, 0, 0),
                Entities: [coneBoss],
                Landmarks: Array.Empty<Poe2Live.Landmark>(),
                Terrain: terrain,
                ExploredCount: 200,
                IsCellExplored: static (_, _) => true,
                CameraMatrix: null,
                WindowX: 0,
                WindowY: 0,
                WindowWidth: 1920,
                WindowHeight: 1080,
                CapturedAtUtc: vClock.UtcNow);

            wm.Update(new WorldFrameInput(
                true, new AreaIdentity("G1_test", coneSnap.AreaHash), 4,
                coneSnap.PlayerGrid, coneSnap.Vitals, coneSnap.Entities,
                coneSnap.Landmarks, coneSnap.Terrain, coneSnap.NpcDialog,
                coneSnap.Quests, coneSnap.ResurrectDialog));

            var recInput = new RecordingScriptInput();
            var pluginArbiter = new InputArbiter(recInput, vClock);
            var hazardPlugin = new HazardDodgePlugin(vClock);
            var pluginTick = hazardPlugin.OnTick(coneSnap, wm, pluginArbiter, CancellationToken.None);
            Assert(pluginTick.Handled && pluginTick.Band == DecisionBand.HazardDodge,
                $"Check 5b HazardDodgePlugin must handle non-entity Boss Cone startup, got Handled={pluginTick.Handled} Band={pluginTick.Band} Summary='{pluginTick.Summary}'");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private static void Test68_PostmortemFlightRecorderBlameCounterfactualAndAprLoop()
    {
        var rootDir = Path.Combine(Path.GetTempPath(), $"poe2_postmortem_t68_{Guid.NewGuid():N}");
        Directory.CreateDirectory(rootDir);
        try
        {
            var t0 = new DateTime(2026, 12, 20, 15, 0, 0, DateTimeKind.Utc);
            var clock = new VirtualClock(t0);

            // =========================================================================
            // Pillar 1: Ring-Buffer Flight Recorder (15s cap) + Auto-Dump + Watchdog
            // =========================================================================
            var incidentsDir = Path.Combine(rootDir, "incidents");
            var flightRecorder = new FlightRecorderService(incidentsDir, clock: clock)
            {
                WindowMs = 15_000,
                SampleIntervalMs = 50,
            };

            var walkable60 = new byte[60 * 60];
            Array.Fill(walkable60, (byte)1);
            var terrain60 = new Poe2Live.TerrainData(walkable60, 60, 60);

            ScriptGameSnapshot MakeRecorderSnap(int hpCur, int hpUnreserved, float px, float py)
            {
                var ratio = Poe2.WorldToGridRatio;
                return new ScriptGameSnapshot(
                    InGame: true,
                    IsFocused: true,
                    AreaCode: "G1_1",
                    AreaLevel: 4,
                    AreaHash: 0x6801,
                    MapVisible: false,
                    PlayerGrid: new NumVec2(px, py),
                    PlayerWorld: new Vector3 { X = px * ratio, Y = py * ratio, Z = 0f },
                    PlayerName: "PostmortemExile",
                    PlayerLevel: 8,
                    Vitals: new Poe2Live.Vitals(hpCur, hpUnreserved, 100, 100, 0, 0),
                    Entities:
                    [
                        new Poe2Live.EntityDot(
                            Id: 6801,
                            Address: 0x6801,
                            Grid: new NumVec2(42f, 30f),
                            World: new Vector3 { X = 42f * ratio, Y = 30f * ratio, Z = 0f },
                            Category: Poe2Live.EntityCategory.Monster,
                            Metadata: "Metadata/Monsters/Zombie/Zombie1",
                            HpCur: 120,
                            HpMax: 120,
                            Poi: false,
                            Reaction: 0,
                            Rarity: Poe2Live.Rarity.Normal,
                            Opened: false,
                            IsBoss: false,
                            IsTargetable: true),
                    ],
                    Landmarks: Array.Empty<Poe2Live.Landmark>(),
                    Terrain: terrain60,
                    ExploredCount: 80,
                    IsCellExplored: static (_, _) => true,
                    CameraMatrix: null,
                    WindowX: 0,
                    WindowY: 0,
                    WindowWidth: 1920,
                    WindowHeight: 1080,
                    CapturedAtUtc: clock.UtcNow);
            }

            // Feed 20 frames across 18_000ms (every 900ms) -> frames older than 15_000ms must be pruned
            for (int i = 0; i < 20; i++)
            {
                clock.Advance(TimeSpan.FromMilliseconds(900));
                var tickDump = flightRecorder.ObserveTick(MakeRecorderSnap(200, 200, 20f + i * 0.6f, 30f));
                Assert(tickDump is null, $"Pillar 1: alive tick {i} must not trigger auto-dump");
            }
            Assert(flightRecorder.BufferedFrameCount > 0 && flightRecorder.BufferedFrameCount <= 18,
                $"Pillar 1: ring buffer must drop frames older than 15s cap (<= 18), got {flightRecorder.BufferedFrameCount}");

            // Feed player death frame -> must auto-dump IncidentBundle with cached terrain to IncidentStore
            clock.Advance(TimeSpan.FromMilliseconds(100));
            var dumped = flightRecorder.ObserveTick(MakeRecorderSnap(hpCur: 0, hpUnreserved: 200, px: 32f, py: 30f));
            Assert(dumped is not null, "Pillar 1: player death frame must auto-dump IncidentBundle");
            Assert(dumped!.TriggerKind == IncidentTriggerKind.PlayerDeath,
                $"Pillar 1: expected PlayerDeath trigger, got {dumped.TriggerKind}");
            Assert(dumped.Terrain is not null && dumped.Terrain.Width == 60 && dumped.Terrain.Height == 60,
                "Pillar 1: dumped IncidentBundle must retain 60x60 terrain");
            Assert(flightRecorder.Store.Load(dumped.IncidentId) is not null,
                $"Pillar 1: IncidentStore.Load('{dumped.IncidentId}') returned null");

            // Watchdog pattern (a): Progress Stall (< 1 cell movement over 9000ms at line 42 step "wait_portal")
            var stallWatchdog = new ProgressLivelockWatchdog();
            WatchdogEvidence? stallEv = null;
            for (int step = 0; step <= 9; step++)
            {
                var ev = stallWatchdog.Observe(
                    virtualMs: step * 1000L,
                    areaCode: "G1_1",
                    playerGrid: new NumVec2(30f + (step % 2) * 0.25f, 30f),
                    scriptRunning: true,
                    scriptPaused: false,
                    scriptName: "act1_campaign.js",
                    scriptStep: "wait_portal",
                    scriptLine: 42,
                    activeQuestCount: 1);
                if (ev is { Triggered: true })
                    stallEv ??= ev;
            }
            Assert(stallEv is not null && stallEv.Triggered
                && stallEv.Kind == IncidentTriggerKind.ProgressStall
                && stallEv.ScriptLine == 42,
                $"Pillar 1a: expected ProgressStall at line 42, got Kind={stallEv?.Kind} Line={stallEv?.ScriptLine}");

            // Watchdog pattern (b): State Oscillation Livelock (3 full cycles of G1_town/enter_portal <-> G1_1/return_town)
            var livelockWatchdog = new ProgressLivelockWatchdog();
            WatchdogEvidence? livelockEv = null;
            for (int cycle = 0; cycle < 3; cycle++)
            {
                var evA = livelockWatchdog.Observe(
                    virtualMs: (cycle * 2 + 1) * 1000L,
                    areaCode: "G1_town",
                    playerGrid: new NumVec2(20f, 20f),
                    scriptRunning: true,
                    scriptPaused: false,
                    scriptName: "act1_campaign.js",
                    scriptStep: "enter_portal",
                    scriptLine: 77,
                    activeQuestCount: 1);
                if (evA is { Triggered: true })
                    livelockEv ??= evA;

                var evB = livelockWatchdog.Observe(
                    virtualMs: (cycle * 2 + 2) * 1000L,
                    areaCode: "G1_1",
                    playerGrid: new NumVec2(45f, 45f),
                    scriptRunning: true,
                    scriptPaused: false,
                    scriptName: "act1_campaign.js",
                    scriptStep: "return_town",
                    scriptLine: 88,
                    activeQuestCount: 1);
                if (evB is { Triggered: true })
                    livelockEv ??= evB;
            }
            Assert(livelockEv is not null && livelockEv.Triggered && livelockEv.Kind == IncidentTriggerKind.ScriptLivelock,
                $"Pillar 1b: expected ScriptLivelock after 3 full oscillation cycles, got Kind={livelockEv?.Kind}");
            Assert(livelockEv!.LivelockCycle.Count >= 2
                && livelockEv.LivelockCycle.Contains("G1_town|enter_portal")
                && livelockEv.LivelockCycle.Contains("G1_1|return_town")
                && livelockEv.Summary.Contains("3x", StringComparison.Ordinal),
                $"Pillar 1b: expected 3x oscillation cycle between G1_town|enter_portal and G1_1|return_town, got [{string.Join(", ", livelockEv.LivelockCycle)}] summary='{livelockEv.Summary}'");

            // =========================================================================
            // Pillar 2: Automated Blame Assignment + Reverse Time-Travel Inspection
            // =========================================================================
            FlightRecorderFrame MakeFrame(
                long vMs,
                int hpCur,
                int hpMax,
                bool isDead,
                float px = 60f,
                float py = 60f,
                string areaCode = "G1_1",
                IReadOnlyList<RecordedEntityState>? entities = null,
                IReadOnlyList<RecordedUnknownVisual>? unknownVisuals = null,
                string scriptName = "act1_campaign.js",
                string scriptStep = "combat",
                int scriptLine = 10)
            {
                return new FlightRecorderFrame(
                    TimestampUtc: t0.AddMilliseconds(vMs),
                    VirtualMs: vMs,
                    AreaCode: areaCode,
                    AreaHash: 0x6802,
                    InGame: true,
                    IsFocused: true,
                    PlayerX: px,
                    PlayerY: py,
                    HpCur: hpCur,
                    HpMax: hpMax,
                    HpPct: hpMax > 0 ? hpCur * 100f / hpMax : 0f,
                    ManaCur: 120f,
                    ManaMax: 120f,
                    ManaPct: 100f,
                    EsPct: 0f,
                    IsDead: isDead,
                    ActiveQuestCount: 1,
                    Entities: entities ?? Array.Empty<RecordedEntityState>(),
                    UnknownVisuals: unknownVisuals ?? Array.Empty<RecordedUnknownVisual>(),
                    ScriptRunning: true,
                    ScriptName: scriptName,
                    ScriptStep: scriptStep,
                    ScriptLine: scriptLine,
                    ScriptPaused: false,
                    CallStack: Array.Empty<DebugFrame>(),
                    Variables: Array.Empty<DebugVariable>());
            }

            POE2Radar.Core.Combat.CombatDecisionTrace MakeCombatTrace(
                int seq,
                long vMs,
                POE2Radar.Core.Combat.CombatDecisionKind kind,
                string key,
                string reason,
                string hazardState,
                IReadOnlyList<POE2Radar.Core.Combat.CombatCandidateRecord>? candidates = null,
                POE2Radar.Core.Combat.ActionDispatchResult? dispatch = null)
            {
                return new POE2Radar.Core.Combat.CombatDecisionTrace(
                    TickSeq: seq,
                    VirtualMs: vMs,
                    SessionId: 68,
                    Caller: "t68",
                    ProfileId: "deadeye_ranged_kite",
                    ConfigVersion: 1,
                    RoutineName: "UnifiedCombat",
                    PluginName: "",
                    BindingSource: POE2Radar.Core.Combat.CombatConfigSource.ManualOverride,
                    SnapshotAgeMs: 10,
                    PrimaryTargetId: 6810,
                    PrimaryTargetName: "TestApexBoss",
                    PrimaryTargetDist: 18f,
                    ChosenKind: kind,
                    ChosenKey: key,
                    ChosenReason: reason,
                    MovementInitiator: "none",
                    Candidates: candidates ?? Array.Empty<POE2Radar.Core.Combat.CombatCandidateRecord>(),
                    Dispatch: dispatch,
                    HazardState: hazardState);
            }

            IncidentBundle MakeBundle(
                string id,
                IncidentTriggerKind trigger,
                IReadOnlyList<FlightRecorderFrame> frames,
                IReadOnlyList<POE2Radar.Core.Combat.CombatDecisionTrace>? combatTraces = null,
                WatchdogEvidence? watchdog = null,
                FlightRecorderTerrain? terrain = null,
                string scriptName = "act1_campaign.js",
                int scriptLine = 10,
                string scriptStep = "combat")
            {
                return new IncidentBundle(
                    IncidentId: id,
                    CreatedAtUtc: t0.AddSeconds(20),
                    TriggerKind: trigger,
                    TriggerSummary: id,
                    AreaCode: "G1_1",
                    AreaHash: 0x6802,
                    ScriptName: scriptName,
                    ScriptLine: scriptLine,
                    ScriptStep: scriptStep,
                    WindowX: 0,
                    WindowY: 0,
                    WindowWidth: 1920,
                    WindowHeight: 1080,
                    Terrain: terrain,
                    Frames: frames,
                    CombatTraces: combatTraces ?? Array.Empty<POE2Radar.Core.Combat.CombatDecisionTrace>(),
                    DecisionTraces: Array.Empty<DecisionTrace>(),
                    UnknownVisualTelemetry: Array.Empty<string>(),
                    Watchdog: watchdog,
                    ScriptLogs: Array.Empty<ScriptLogEntry>());
            }

            // 2a. PerceptionGap: unseen RecordedUnknownVisual within 400ms & 15 cells while HazardState == "clear(0)"
            var bundlePerception = MakeBundle(
                id: "inc_t68_perception_gap",
                trigger: IncidentTriggerKind.PlayerDeath,
                frames:
                [
                    MakeFrame(4400, 240, 240, isDead: false),
                    MakeFrame(4700, 240, 240, isDead: false,
                        unknownVisuals: [new RecordedUnknownVisual(99101, "Metadata/Effects/Spells/unknown_void_rune", 68f, 60f, 2.1f, t0.AddMilliseconds(4700))]),
                    MakeFrame(5000, 0, 240, isDead: true),
                ],
                combatTraces:
                [
                    MakeCombatTrace(1, 4750, POE2Radar.Core.Combat.CombatDecisionKind.Attack, "RMB", "attack_primary", "clear(0)",
                        dispatch: new POE2Radar.Core.Combat.ActionDispatchResult(true, POE2Radar.Core.Combat.ActionDispatchOutcome.Accepted, "ok")),
                ]);
            var repPerception = PostmortemBlameAnalyzer.Analyze(bundlePerception);
            Assert(repPerception.PrimaryCategory == BlameCategory.PerceptionGap && repPerception.UnseenVisualsNearDeath.Count >= 1,
                $"Pillar 2a: expected PerceptionGap with >=1 unseen visual, got {repPerception.PrimaryCategory} count={repPerception.UnseenVisualsNearDeath.Count}");

            // 2b. ThreatModelGap: Boss with Startup/Active Cone Action within 22 cells near death, zero HazardEscape dispatches
            var bossStartup = new RecordedEntityState(
                Id: 6810, Category: "Monster", Metadata: "Metadata/Monsters/Boss/TestApexBoss",
                X: 78f, Y: 60f, HpCur: 2400, HpMax: 2400, IsBoss: true, IsFriendly: false, IsTargetable: true,
                Rarity: "Unique", Scale: 1.2f, Rotation: MathF.PI,
                Action: new RecordedEntityAction("boss_heavy_cleave", 1001, "Startup", 280f, 540f, 240f, 800f, 60f, 60f, "Cone", 26f, 0f, 42f));
            var bossActive = bossStartup with
            {
                Action = bossStartup.Action! with { Phase = "Active", ElapsedMs = 580f },
            };
            var bundleThreat = MakeBundle(
                id: "inc_t68_threat_model_gap",
                trigger: IncidentTriggerKind.PlayerDeath,
                frames:
                [
                    MakeFrame(4200, 240, 240, isDead: false, entities: [bossStartup]),
                    MakeFrame(4600, 240, 240, isDead: false, entities: [bossActive]),
                    MakeFrame(5000, 0, 240, isDead: true, entities: [bossActive]),
                ],
                combatTraces:
                [
                    MakeCombatTrace(1, 4500, POE2Radar.Core.Combat.CombatDecisionKind.Attack, "RMB", "attack_primary", "clear(0)",
                        dispatch: new POE2Radar.Core.Combat.ActionDispatchResult(true, POE2Radar.Core.Combat.ActionDispatchOutcome.Accepted, "ok")),
                ]);
            var repThreat = PostmortemBlameAnalyzer.Analyze(bundleThreat);
            Assert(repThreat.PrimaryCategory == BlameCategory.ThreatModelGap,
                $"Pillar 2b: expected ThreatModelGap, got {repThreat.PrimaryCategory}");

            // 2c. PlannerBlocked: CombatDecisionTrace near death has no_safe_escape in Candidates
            var bundlePlanner = MakeBundle(
                id: "inc_t68_planner_blocked",
                trigger: IncidentTriggerKind.PlayerDeath,
                frames:
                [
                    MakeFrame(4500, 240, 240, isDead: false),
                    MakeFrame(5000, 0, 240, isDead: true),
                ],
                combatTraces:
                [
                    MakeCombatTrace(1, 4650, POE2Radar.Core.Combat.CombatDecisionKind.None, "", "no_safe_escape", "hazard(2)",
                        candidates:
                        [
                            new POE2Radar.Core.Combat.CombatCandidateRecord("HazardEscape", POE2Radar.Core.Combat.CombatDecisionKind.HazardEscape, "Space", "hazard", "no_safe_escape", false, "no_safe_escape"),
                        ]),
                ]);
            var repPlanner = PostmortemBlameAnalyzer.Analyze(bundlePlanner);
            Assert(repPlanner.PrimaryCategory == BlameCategory.PlannerBlocked && repPlanner.NoSafeEscapeCount >= 1,
                $"Pillar 2c: expected PlannerBlocked with NoSafeEscapeCount>=1, got {repPlanner.PrimaryCategory} count={repPlanner.NoSafeEscapeCount}");

            // 2d. InputRejected: HazardEscape with Dispatch.Accepted == false, Reason == "window_unfocused"
            var bundleInputRej = MakeBundle(
                id: "inc_t68_input_rejected",
                trigger: IncidentTriggerKind.PlayerDeath,
                frames:
                [
                    MakeFrame(4500, 240, 240, isDead: false),
                    MakeFrame(5000, 0, 240, isDead: true),
                ],
                combatTraces:
                [
                    MakeCombatTrace(1, 4700, POE2Radar.Core.Combat.CombatDecisionKind.HazardEscape, "Space", "dodge_hazard", "hazard(1)",
                        dispatch: new POE2Radar.Core.Combat.ActionDispatchResult(false, POE2Radar.Core.Combat.ActionDispatchOutcome.RejectedNotFocused, "window_unfocused")),
                ]);
            var repInputRej = PostmortemBlameAnalyzer.Analyze(bundleInputRej);
            Assert(repInputRej.PrimaryCategory == BlameCategory.InputRejected && repInputRej.RejectedInputsNearDeath.Count >= 1,
                $"Pillar 2d: expected InputRejected with >=1 rejected input, got {repInputRej.PrimaryCategory} count={repInputRej.RejectedInputsNearDeath.Count}");

            // 2e. ScriptLivelock: Watchdog ScriptLivelock at line 77 + reverse time-travel inspection
            var livelockBundleWd = new WatchdogEvidence(
                Triggered: true,
                Kind: IncidentTriggerKind.ScriptLivelock,
                Summary: "Script livelock oscillating between town and field",
                WindowMs: 6000,
                MaxDisplacementCells: 2.0f,
                AreaCode: "G1_town",
                ScriptName: "act1_town.js",
                ScriptStep: "enter_portal",
                ScriptLine: 77,
                LivelockCycle: ["G1_town|enter_portal", "G1_1|return_town", "G1_town|enter_portal", "G1_1|return_town"]);
            var bundleLivelock = MakeBundle(
                id: "inc_t68_script_livelock",
                trigger: IncidentTriggerKind.ScriptLivelock,
                frames:
                [
                    MakeFrame(4000, 240, 240, isDead: false, areaCode: "G1_town", scriptName: "act1_town.js", scriptStep: "enter_portal", scriptLine: 77),
                    MakeFrame(5000, 240, 240, isDead: false, areaCode: "G1_1", scriptName: "act1_town.js", scriptStep: "return_town", scriptLine: 77),
                ],
                watchdog: livelockBundleWd,
                scriptName: "act1_town.js",
                scriptLine: 77,
                scriptStep: "enter_portal");
            var repLivelock = PostmortemBlameAnalyzer.Analyze(bundleLivelock);
            Assert(repLivelock.PrimaryCategory == BlameCategory.ScriptLivelock
                && repLivelock.SuspectScriptLine == 77
                && repLivelock.LivelockCycle.Count >= 4
                && repLivelock.TimeTravelTimeline.Count >= 1
                && repLivelock.TimeTravelTimeline.All(e => e.RelativeToIncidentMs <= 0),
                $"Pillar 2e: expected ScriptLivelock line=77 cycle>=4 timeline>=1 all<=0, got Cat={repLivelock.PrimaryCategory} Line={repLivelock.SuspectScriptLine} Cycle={repLivelock.LivelockCycle.Count} Timeline={repLivelock.TimeTravelTimeline.Count}");

            // =========================================================================
            // Pillar 3: 5s Delta-Minimized Replay + Counterfactual Replay + Regression
            // =========================================================================
            var openArena120 = Act1CombatBenchmark.CreateOpenArena(120, 120);
            var arenaTerrain = new FlightRecorderTerrain(120, 120, TerrainRle.Encode(openArena120));

            var farEntities = new List<RecordedEntityState>(8);
            for (int k = 0; k < 8; k++)
            {
                farEntities.Add(new RecordedEntityState(
                    Id: (uint)(8001 + k),
                    Category: "Monster",
                    Metadata: $"Metadata/Monsters/Zombie/FarIrrelevant_{k}",
                    X: 150f + k, // dist >= 90 (> 85 cells) from player at (60, 60)
                    Y: 60f,
                    HpCur: 150,
                    HpMax: 150,
                    IsBoss: false,
                    IsFriendly: false,
                    IsTargetable: true,
                    Rarity: "Normal",
                    Scale: 1f,
                    Rotation: 0f));
            }

            var bossIdle = new RecordedEntityState(
                Id: 6850,
                Category: "Monster",
                Metadata: "Metadata/Monsters/Boss/TestApexBoss",
                X: 78f,
                Y: 60f,
                HpCur: 2400,
                HpMax: 2400,
                IsBoss: true,
                IsFriendly: false,
                IsTargetable: true,
                Rarity: "Unique",
                Scale: 1.2f,
                Rotation: MathF.PI,
                Action: null);
            var bossCastStart = bossIdle with
            {
                Action = new RecordedEntityAction(
                    SkillName: "boss_heavy_cleave",
                    SkillId: 1001,
                    Phase: "Startup",
                    ElapsedMs: 0f,
                    StartupMs: 540f,
                    ActiveMs: 240f,
                    RecoveryMs: 800f,
                    DestX: 60f,
                    DestY: 60f,
                    ShapeHint: "Cone",
                    Range: 26f,
                    WidthOrRadius: 0f,
                    HalfAngleDeg: 42f),
            };
            var bossCastMid = bossCastStart with
            {
                Action = bossCastStart.Action! with { ElapsedMs = 300f },
            };
            var bossCastActive = bossCastStart with
            {
                Action = bossCastStart.Action! with { Phase = "Active", ElapsedMs = 600f },
            };

            IReadOnlyList<RecordedEntityState> WithFar(RecordedEntityState boss)
            {
                var list = new List<RecordedEntityState>(9) { boss };
                list.AddRange(farEntities);
                return list;
            }

            var p3Frames = new List<FlightRecorderFrame>();
            // 11 pre-window frames spanning 0..10_000ms (must be pruned by 5s minimization)
            for (int sec = 0; sec <= 10; sec++)
                p3Frames.Add(MakeFrame(sec * 1000L, 240, 240, isDead: false, px: 60f, py: 60f, entities: WithFar(bossIdle)));
            // Last 5s window frames: cast at 14_800ms -> player dies at 15_500ms, bundle spans 16_000ms
            p3Frames.Add(MakeFrame(14_500, 240, 240, isDead: false, px: 60f, py: 60f, entities: WithFar(bossIdle)));
            p3Frames.Add(MakeFrame(14_800, 240, 240, isDead: false, px: 60f, py: 60f, entities: WithFar(bossCastStart)));
            p3Frames.Add(MakeFrame(15_100, 240, 240, isDead: false, px: 60f, py: 60f, entities: WithFar(bossCastMid)));
            p3Frames.Add(MakeFrame(15_400, 240, 240, isDead: false, px: 60f, py: 60f, entities: WithFar(bossCastActive)));
            p3Frames.Add(MakeFrame(15_500, 0, 240, isDead: true, px: 60f, py: 60f, entities: WithFar(bossCastActive)));
            p3Frames.Add(MakeFrame(16_000, 0, 240, isDead: true, px: 60f, py: 60f, entities: WithFar(bossIdle)));

            var p3Bundle = MakeBundle(
                id: "inc_t68_boss_cone_replay",
                trigger: IncidentTriggerKind.PlayerDeath,
                frames: p3Frames,
                terrain: arenaTerrain);

            var fixture = IncidentMinimizerAndReplay.MinimizeToFixture(p3Bundle, maxWindowMs: 5000);
            Assert(fixture.WindowDurationMs <= 5000,
                $"Pillar 3: minimized WindowDurationMs must be <= 5000, got {fixture.WindowDurationMs}");
            Assert(fixture.MinimizedFrameCount < fixture.OriginalFrameCount,
                $"Pillar 3: MinimizedFrameCount ({fixture.MinimizedFrameCount}) must be < OriginalFrameCount ({fixture.OriginalFrameCount})");
            Assert(fixture.MinimizedEntityCount < fixture.OriginalEntityCount,
                $"Pillar 3: MinimizedEntityCount ({fixture.MinimizedEntityCount}) must be < OriginalEntityCount ({fixture.OriginalEntityCount})");
            Assert(fixture.Enemies.Any(e => e.IsBoss && e.BossActions is { Count: >= 1 }),
                "Pillar 3: minimized fixture must retain Boss with >= 1 extracted BossAction");

            var baselineProfile = POE2Radar.Core.Combat.CombatStrategyProfile
                .CreateBuiltInPresets()
                .First(p => p.Id == "deadeye_ranged_kite");
            baselineProfile.Id = "deadeye_t68_baseline_no_evasion";
            baselineProfile.Evasion.Enabled = false;

            var candidateProfile = POE2Radar.Core.Combat.CombatStrategyProfile
                .CreateBuiltInPresets()
                .First(p => p.Id == "deadeye_ranged_kite");
            candidateProfile.Id = "deadeye_t68_candidate_evasion_on";
            candidateProfile.Evasion.Enabled = true;

            var cf = IncidentMinimizerAndReplay.RunCounterfactualReplay(
                fixture,
                baselineProfile,
                candidateProfile,
                tempWorkDir: Path.Combine(rootDir, "cf_work"));
            Assert(cf.BaselineDied || cf.BaselineBossActionHits >= 1,
                $"Pillar 3: baseline (Evasion=false) must die or be hit by Boss cone: {cf.DeltaSummary}");
            Assert(cf.CandidateSurvived && cf.CandidateBossActionHits == 0 && cf.ImprovedOverBaseline,
                $"Pillar 3: candidate (Evasion=true) must survive with 0 Boss hits and improve over baseline: {cf.DeltaSummary}");

            // Promote incident to permanent regression store and run regression suite
            flightRecorder.Store.Save(p3Bundle);
            var combatHub = POE2Radar.Overlay.Combat.CombatConfigHub.CreateIsolated(Path.Combine(rootDir, "combat_hub"));
            combatHub.SetManualProfile("deadeye_ranged_kite", POE2Radar.Core.Combat.CombatConfigMode.ManualLocked);
            var storage = new ScriptStorage(Path.Combine(rootDir, "scripts"));
            var mockRuntime = new MockScriptRuntime();
            using var scriptEngine = new ScriptEngine(mockRuntime, storage, combatHub: combatHub);
            var repairService = new AgentDebugRepairService(
                flightRecorder,
                scriptEngine,
                combatHub,
                Path.Combine(rootDir, "postmortem"),
                clock);

            var promotedFixture = repairService.PromoteIncidentToRegression(p3Bundle.IncidentId);
            Assert(promotedFixture is not null, "Pillar 3: PromoteIncidentToRegression returned null");
            var regResult = repairService.Regressions.RunAll(candidateProfile);
            Assert(regResult.Total >= 1 && regResult.AllPassed,
                $"Pillar 3: expected Regressions.RunAll to pass >=1 fixture, got total={regResult.Total} passed={regResult.Passed} failed={regResult.Failed}");

            // =========================================================================
            // Pillar 4: DAP Conditional Breakpoint + ACI Debug State + APR Patch Gate + HTTP API E2E
            // =========================================================================
            const string loopScript =
                "function runLoop() {\n" +             // line 1
                "  var total = 0;\n" +                 // line 2
                "  for (var i = 0; i < 6; i++) {\n" +  // line 3
                "    var doubled = i * 2;\n" +         // line 4 (conditional breakpoint: i === 3)
                "    total += doubled;\n" +            // line 5
                "  }\n" +                              // line 6
                "  log('T68_LOOP_DONE=' + total);\n" + // line 7
                "}\n" +                                // line 8
                "runLoop();\n";                        // line 9
            const int loopBodyLine = 4;
            storage.Save("t68_loop.js", loopScript);

            repairService.SetBreakpoint(loopBodyLine, "i === 3");
            Assert(scriptEngine.RunFile("t68_loop.js", dryRun: true, debugMode: true),
                "Pillar 4: RunFile('t68_loop.js', dryRun: true, debugMode: true) failed to start");

            var pausedInTime = scriptEngine.WaitUntilPaused(2500);
            Assert(pausedInTime && scriptEngine.IsPaused,
                "Pillar 4: ScriptEngine did not pause at conditional breakpoint within 2500ms");

            var debugState = repairService.CaptureAciDebugState();
            Assert(debugState.Paused && debugState.CurrentLine == loopBodyLine,
                $"Pillar 4: expected pause on line {loopBodyLine}, got Paused={debugState.Paused} Line={debugState.CurrentLine}");
            Assert(debugState.ConditionalBreakpoints.TryGetValue(loopBodyLine, out var cond) && cond == "i === 3",
                $"Pillar 4: ConditionalBreakpoints missing line {loopBodyLine} -> 'i === 3'");
            var varI = debugState.Variables.FirstOrDefault(v => v.Name == "i");
            Assert(varI is not null && varI.Value == "3",
                $"Pillar 4: expected paused variable i == '3' (proving i=0,1,2 did not pause), got '{varI?.Value ?? "<missing>"}'");

            var evalRes = repairService.Eval("i * 10");
            Assert(evalRes.Ok && evalRes.Value == "30",
                $"Pillar 4: Eval('i * 10') expected Ok=true Value='30', got Ok={evalRes.Ok} Value='{evalRes.Value}' Error='{evalRes.Error}'");

            repairService.Continue();
            Assert(scriptEngine.WaitForExit(3000), "Pillar 4: t68_loop.js did not finish cleanly after Continue()");
            var completedSt = scriptEngine.GetStatus();
            Assert(completedSt.LastError is null, $"Pillar 4: t68_loop.js failed with error: {completedSt.LastError}");
            Assert(completedSt.Logs.Any(l => l.Message.Contains("T68_LOOP_DONE=30", StringComparison.Ordinal)),
                "Pillar 4: t68_loop.js missing T68_LOOP_DONE=30 log");
            Assert(repairService.RemoveBreakpoint(loopBodyLine), "Pillar 4: RemoveBreakpoint must return true");
            Assert(!scriptEngine.GetConditionalBreakpoints().ContainsKey(loopBodyLine),
                "Pillar 4: GetConditionalBreakpoints must no longer contain removed line");

            // Sandboxed APR Patch Gate on "t68_loop.js"
            var originalLoopCode = storage.Read("t68_loop.js")!;

            // Case A: Invalid JS syntax -> GateFailed, ApproveAndApplyPatch rejected, file unchanged
            var badSyntaxProposal = repairService.ProposeAndVerifyScriptPatch(
                incidentId: dumped.IncidentId,
                scriptName: "t68_loop.js",
                patchedCode: "for (;; {",
                description: "Broken syntax candidate",
                descriptionZh: "语法错误候选补丁");
            Assert(badSyntaxProposal.Status == RepairPatchStatus.GateFailed && !badSyntaxProposal.SyntaxValid,
                $"Pillar 4 Case A: expected GateFailed & SyntaxValid=false, got Status={badSyntaxProposal.Status} SyntaxValid={badSyntaxProposal.SyntaxValid}");
            var applyBadSyntax = repairService.ApproveAndApplyPatch(badSyntaxProposal.PatchId);
            Assert(!applyBadSyntax.Ok, "Pillar 4 Case A: ApproveAndApplyPatch must reject GateFailed syntax patch");
            Assert(string.Equals(storage.Read("t68_loop.js"), originalLoopCode, StringComparison.Ordinal),
                "Pillar 4 Case A: t68_loop.js must remain unchanged after syntax gate failure");

            // Case B: Valid JS but failing regression gate -> GateFailed, ApproveAndApplyPatch rejected, file unchanged
            var fixedLoopCode = loopScript.Replace("T68_LOOP_DONE=", "T68_LOOP_FIXED=", StringComparison.Ordinal);
            var regFailProposal = repairService.ProposeAndVerifyScriptPatch(
                incidentId: dumped.IncidentId,
                scriptName: "t68_loop.js",
                patchedCode: fixedLoopCode,
                description: "Overfitted patch failing regression gate",
                descriptionZh: "回归测试失败补丁",
                sandboxVerifier: static _ => (true, "sandbox_ok"),
                regressionGateRunner: static () => (false, "overfitted_regression_fail"));
            Assert(regFailProposal.Status == RepairPatchStatus.GateFailed && regFailProposal.SyntaxValid && !regFailProposal.RegressionGatePassed,
                $"Pillar 4 Case B: expected GateFailed on failing regression gate, got Status={regFailProposal.Status}");
            var applyRegFail = repairService.ApproveAndApplyPatch(regFailProposal.PatchId);
            Assert(!applyRegFail.Ok, "Pillar 4 Case B: ApproveAndApplyPatch must reject regression-failed patch");
            Assert(string.Equals(storage.Read("t68_loop.js"), originalLoopCode, StringComparison.Ordinal),
                "Pillar 4 Case B: t68_loop.js must remain unchanged after regression gate failure");

            // Case C: Verified patch + explicit approval + backup creation
            var verifiedProposal = repairService.ProposeAndVerifyScriptPatch(
                incidentId: dumped.IncidentId,
                scriptName: "t68_loop.js",
                patchedCode: fixedLoopCode,
                description: "Verified loop fix",
                descriptionZh: "已验证循环修复补丁",
                sandboxVerifier: static code => (code.Contains("T68_LOOP_FIXED=", StringComparison.Ordinal), "repro_resolved"),
                regressionGateRunner: static () => (true, "all_regressions_green"));
            Assert(verifiedProposal.Status == RepairPatchStatus.GatePassed
                && verifiedProposal.SyntaxValid
                && verifiedProposal.IncidentReproResolved
                && verifiedProposal.RegressionGatePassed,
                $"Pillar 4 Case C: expected GatePassed, got Status={verifiedProposal.Status} Summary='{verifiedProposal.VerificationSummary}'");
            Assert(string.Equals(storage.Read("t68_loop.js"), originalLoopCode, StringComparison.Ordinal),
                "Pillar 4 Case C: t68_loop.js must NOT be mutated before explicit approval");

            var applyVerified = repairService.ApproveAndApplyPatch(verifiedProposal.PatchId);
            Assert(applyVerified.Ok && applyVerified.Patch is not null && applyVerified.Patch.Status == RepairPatchStatus.Applied,
                $"Pillar 4 Case C: ApproveAndApplyPatch failed: {applyVerified.Message}");
            Assert(!string.IsNullOrEmpty(applyVerified.Patch!.BackupPath) && File.Exists(applyVerified.Patch.BackupPath),
                $"Pillar 4 Case C: expected backup file at '{applyVerified.Patch.BackupPath}'");
            Assert(string.Equals(storage.Read("t68_loop.js"), fixedLoopCode, StringComparison.Ordinal),
                "Pillar 4 Case C: t68_loop.js must equal patched code after approval");

            // HTTP ACI / Postmortem API E2E on ephemeral free localhost port
            var port = GetFreeLoopbackPort();
            var settings = RadarSettings.Load(Path.Combine(rootDir, "radar_settings.json"));
            var watched = new WatchedEntities(Path.Combine(rootDir, "watched.json"));
            var pathing = new PathingTargets(Path.Combine(rootDir, "pathing.json"));
            var rules = new AutoRuleEngine(Path.Combine(rootDir, "rules.json"));
            var treeRepo = new PassiveTreeRepository(Path.Combine(rootDir, "passive_tree"));
            var runProfileStore = new RunProfileStore(Path.Combine(rootDir, "run_profiles"), combatHub.Builds);

            ApiServer? api = null;
            try
            {
                api = new ApiServer(
                    state: () => RadarState.Empty,
                    watched: watched,
                    settings: settings,
                    pathing: pathing,
                    autoRules: rules,
                    scripts: scriptEngine,
                    port: port,
                    buildRegistry: combatHub.Builds,
                    treeRepository: treeRepo,
                    runProfileStore: runProfileStore,
                    combatHub: combatHub,
                    postmortemRepair: repairService);
                api.Start();

                using var http = new HttpClient
                {
                    BaseAddress = new Uri($"http://localhost:{port}"),
                    Timeout = TimeSpan.FromSeconds(5),
                };

                string AssertGetValidJson200(string path)
                {
                    var resp = http.GetAsync(path).GetAwaiter().GetResult();
                    var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    Assert(resp.StatusCode == HttpStatusCode.OK,
                        $"Pillar 4 HTTP: GET {path} expected 200 OK, got {(int)resp.StatusCode}: {body}");
                    using var doc = JsonDocument.Parse(body);
                    Assert(doc.RootElement.ValueKind is JsonValueKind.Object or JsonValueKind.Array,
                        $"Pillar 4 HTTP: GET {path} returned unexpected JSON root kind {doc.RootElement.ValueKind}");
                    return body;
                }

                var statusJson = AssertGetValidJson200("/api/postmortem/status");
                Assert(statusJson.Length > 2, "Pillar 4 HTTP: /api/postmortem/status returned empty JSON");

                var incidentsJson = AssertGetValidJson200("/api/postmortem/incidents");
                Assert(incidentsJson.Contains(dumped.IncidentId, StringComparison.Ordinal),
                    $"Pillar 4 HTTP: /api/postmortem/incidents missing dumped incident '{dumped.IncidentId}'");

                var inspectJson = AssertGetValidJson200($"/api/postmortem/inspect?id={Uri.EscapeDataString(dumped.IncidentId)}");
                Assert(inspectJson.Contains(dumped.IncidentId, StringComparison.Ordinal)
                    && inspectJson.Contains("blame", StringComparison.OrdinalIgnoreCase),
                    $"Pillar 4 HTTP: /api/postmortem/inspect missing blame report for '{dumped.IncidentId}'");

                var aciDebugJson = AssertGetValidJson200("/api/aci/debug/state");
                Assert(aciDebugJson.Contains("breakpoints", StringComparison.OrdinalIgnoreCase)
                    && aciDebugJson.Contains("variables", StringComparison.OrdinalIgnoreCase),
                    "Pillar 4 HTTP: /api/aci/debug/state missing breakpoints/variables fields");
            }
            finally
            {
                api?.Dispose();
            }
        }
        finally
        {
            try { if (Directory.Exists(rootDir)) Directory.Delete(rootDir, recursive: true); } catch { }
        }
    }

    private static void Test69_LiveDerivedSwollenMillerSimToRealFixes()
    {
        var rootDir = Path.Combine(Path.GetTempPath(), $"poe2_sim2real_t69_{Guid.NewGuid():N}");
        Directory.CreateDirectory(rootDir);
        try
        {
            // =========================================================================
            // Part 1: Clock-Domain Rebase + Benign Prop Filter + Hindsight Efficiency
            // =========================================================================
            var t0 = new DateTime(2026, 12, 20, 15, 45, 0, DateTimeKind.Utc);
            var clock = new VirtualClock(t0);
            var acceptedDispatch = new POE2Radar.Core.Combat.ActionDispatchResult(
                true, POE2Radar.Core.Combat.ActionDispatchOutcome.Accepted, "ok");

            POE2Radar.Core.Combat.CombatDecisionTrace MakeEncounterTrace(
                int seq,
                long encounterMs,
                POE2Radar.Core.Combat.CombatDecisionKind kind,
                string key,
                string reason,
                POE2Radar.Core.Combat.ActionDispatchResult? dispatch,
                IReadOnlyList<POE2Radar.Core.Combat.CombatCandidateRecord>? candidates = null)
            {
                return new POE2Radar.Core.Combat.CombatDecisionTrace(
                    TickSeq: seq,
                    VirtualMs: encounterMs,
                    SessionId: 69,
                    Caller: "t69_miller",
                    ProfileId: "witch_minion_safe",
                    ConfigVersion: 1,
                    RoutineName: "UnifiedCombat",
                    PluginName: "",
                    BindingSource: POE2Radar.Core.Combat.CombatConfigSource.ManualOverride,
                    SnapshotAgeMs: 12,
                    PrimaryTargetId: 6901,
                    PrimaryTargetName: "SwollenMillerBoss",
                    PrimaryTargetDist: 27f,
                    ChosenKind: kind,
                    ChosenKey: key,
                    ChosenReason: reason,
                    MovementInitiator: kind is POE2Radar.Core.Combat.CombatDecisionKind.Kite or POE2Radar.Core.Combat.CombatDecisionKind.OrbitStrafe ? "kite_walk" : "none",
                    Candidates: candidates ?? Array.Empty<POE2Radar.Core.Combat.CombatCandidateRecord>(),
                    Dispatch: dispatch,
                    HazardState: "clear(0)");
            }

            // Encounter-relative combat traces spanning 9_000..11_000ms (mismatched vs ~175_000ms recorder frames!)
            // 12 traces total: 3 accepted Attack (dutyCycle=0.25), 4 wasted casts, 3 empty flasks (1 consecutive zero-HP + 2 suppressed).
            var encounterTraces = new List<POE2Radar.Core.Combat.CombatDecisionTrace>
            {
                MakeEncounterTrace(1, 9_000, POE2Radar.Core.Combat.CombatDecisionKind.Attack, "RMB", "attack:Wand Shot(RMB)", acceptedDispatch),
                MakeEncounterTrace(2, 9_200, POE2Radar.Core.Combat.CombatDecisionKind.Buff, "R", "buff:Offering(R) zero_effect", acceptedDispatch),
                MakeEncounterTrace(3, 9_400, POE2Radar.Core.Combat.CombatDecisionKind.SmartFlask, "1", "life_combat", acceptedDispatch),
                MakeEncounterTrace(4, 9_600, POE2Radar.Core.Combat.CombatDecisionKind.Attack, "RMB", "attack:Wand Shot(RMB)", acceptedDispatch,
                    candidates: [new POE2Radar.Core.Combat.CombatCandidateRecord("combo", POE2Radar.Core.Combat.CombatDecisionKind.Attack, "Q", "SwollenMillerBoss", "Curse", false, "masked_zero_effect_slot")]),
                MakeEncounterTrace(5, 9_800, POE2Radar.Core.Combat.CombatDecisionKind.Kite, "LMB", "walk_kite(mob:31.6->26.0)", acceptedDispatch,
                    candidates: [new POE2Radar.Core.Combat.CombatCandidateRecord("buff", POE2Radar.Core.Combat.CombatDecisionKind.Buff, "R", "SwollenMillerBoss", "Offering", false, "masked_zero_effect_slot")]),
                MakeEncounterTrace(6, 10_000, POE2Radar.Core.Combat.CombatDecisionKind.SmartFlask, "1", "life_combat", acceptedDispatch),
                MakeEncounterTrace(7, 10_200, POE2Radar.Core.Combat.CombatDecisionKind.Attack, "RMB", "attack:Wand Shot(RMB)", acceptedDispatch,
                    candidates: [new POE2Radar.Core.Combat.CombatCandidateRecord("Survival", POE2Radar.Core.Combat.CombatDecisionKind.SmartFlask, "1", "", "life_flask", false, "suppressed_empty_life_flask")]),
                MakeEncounterTrace(8, 10_400, POE2Radar.Core.Combat.CombatDecisionKind.Kite, "LMB", "walk_kite", acceptedDispatch,
                    candidates: [new POE2Radar.Core.Combat.CombatCandidateRecord("Survival", POE2Radar.Core.Combat.CombatDecisionKind.SmartFlask, "1", "", "life_flask", false, "empty_flask_cooldown")]),
                MakeEncounterTrace(9, 10_600, POE2Radar.Core.Combat.CombatDecisionKind.WaitCooldownOrMana, "", "cooldown", null,
                    candidates: [new POE2Radar.Core.Combat.CombatCandidateRecord("combo", POE2Radar.Core.Combat.CombatDecisionKind.Attack, "Q", "SwollenMillerBoss", "Curse", false, "masked_zero_effect_slot")]),
                MakeEncounterTrace(10, 10_750, POE2Radar.Core.Combat.CombatDecisionKind.Kite, "LMB", "walk_kite", acceptedDispatch),
                MakeEncounterTrace(11, 10_900, POE2Radar.Core.Combat.CombatDecisionKind.OrbitStrafe, "LMB", "safe_orbit", acceptedDispatch),
                MakeEncounterTrace(12, 11_000, POE2Radar.Core.Combat.CombatDecisionKind.WaitCooldownOrMana, "", "cooldown", null),
            };

            var incidentsDir = Path.Combine(rootDir, "incidents");
            var recorder = new FlightRecorderService(
                incidentsDir,
                clock: clock,
                getCombatTraces: () => encounterTraces)
            {
                WindowMs = 15_000,
                SampleIntervalMs = 50,
            };

            var walkable160 = Act1CombatBenchmark.CreateOpenArena(160, 160);
            var terrain160 = new Poe2Live.TerrainData(walkable160, 160, 160);

            ScriptGameSnapshot MakeMillerSnap(float px, float py, int hpCur)
            {
                var ratio = Poe2.WorldToGridRatio;
                return new ScriptGameSnapshot(
                    InGame: true,
                    IsFocused: true,
                    AreaCode: "G1_1",
                    AreaLevel: 1,
                    AreaHash: 0x6901,
                    MapVisible: false,
                    PlayerGrid: new NumVec2(px, py),
                    PlayerWorld: new Vector3 { X = px * ratio, Y = py * ratio, Z = 0f },
                    PlayerName: "Lv1Witch",
                    PlayerLevel: 1,
                    Vitals: new Poe2Live.Vitals(hpCur, 54, 60, 60, 0, 0),
                    Entities:
                    [
                        new Poe2Live.EntityDot(
                            Id: 6901,
                            Address: 0x6901,
                            Grid: new NumVec2(131.6f, 60f),
                            World: new Vector3 { X = 131.6f * ratio, Y = 60f * ratio, Z = 0f },
                            Category: Poe2Live.EntityCategory.Monster,
                            Metadata: "Metadata/Monsters/Boss/SwollenMillerBoss",
                            HpCur: 435,
                            HpMax: 435,
                            Poi: true,
                            Reaction: 0,
                            Rarity: Poe2Live.Rarity.Unique,
                            Opened: false,
                            IsBoss: false,
                            IsTargetable: true),
                    ],
                    Landmarks: Array.Empty<Poe2Live.Landmark>(),
                    Terrain: terrain160,
                    ExploredCount: 120,
                    IsCellExplored: static (_, _) => true,
                    CameraMatrix: null,
                    WindowX: 0,
                    WindowY: 0,
                    WindowWidth: 1920,
                    WindowHeight: 1080,
                    CapturedAtUtc: clock.UtcNow,
                    RecentUnknownVisuals:
                    [
                        new Poe2Live.UnknownVisualSample(
                            EntityId: 69901,
                            Metadata: "Metadata/MiscellaneousObjects/Doodad",
                            Grid: new NumVec2(104f, 60f),
                            Scale: 1.0f,
                            ObservedAtUtc: clock.UtcNow),
                    ]);
            }

            // Advance recorder virtual clock to 173_000ms -> 175_000ms while player walks inward d=31.6 -> d=16.1 and dies
            clock.Advance(TimeSpan.FromMilliseconds(173_000));
            Assert(recorder.ObserveTick(MakeMillerSnap(100.0f, 60f, hpCur: 25)) is null, "Part 1: alive frame 1 must not dump");
            clock.Advance(TimeSpan.FromMilliseconds(500));
            Assert(recorder.ObserveTick(MakeMillerSnap(103.0f, 60f, hpCur: 25)) is null, "Part 1: alive frame 2 must not dump");
            clock.Advance(TimeSpan.FromMilliseconds(500));
            Assert(recorder.ObserveTick(MakeMillerSnap(107.0f, 60f, hpCur: 25)) is null, "Part 1: alive frame 3 must not dump");
            clock.Advance(TimeSpan.FromMilliseconds(500));
            Assert(recorder.ObserveTick(MakeMillerSnap(115.5f, 60f, hpCur: 25)) is null, "Part 1: alive frame 4 must not dump");
            clock.Advance(TimeSpan.FromMilliseconds(500));
            var dumped = recorder.ObserveTick(MakeMillerSnap(115.5f, 60f, hpCur: 0));
            Assert(dumped is not null && dumped.TriggerKind == IncidentTriggerKind.PlayerDeath,
                "Part 1: death tick must auto-dump IncidentBundle");

            // Verify clock rebase aligned combat traces from 9_000..11_000ms onto 173_000..175_000ms preserving intervals
            Assert(dumped!.CombatTraces.Count == 12,
                $"Part 1: expected 12 rebased combat traces, got {dumped.CombatTraces.Count}");
            Assert(Math.Abs(dumped.CombatTraces[^1].VirtualMs - 175_000L) <= 50L
                && dumped.CombatTraces[^1].VirtualMs - dumped.CombatTraces[0].VirtualMs == 2_000L,
                $"Part 1: combat traces not rebased onto 175_000ms (first={dumped.CombatTraces[0].VirtualMs}, last={dumped.CombatTraces[^1].VirtualMs})");
            Assert(dumped.Frames.All(f => f.UnknownVisuals.Count == 0),
                "Part 1: FlightRecorder must filter benign Metadata/MiscellaneousObjects/Doodad out of frame UnknownVisuals");

            var report = PostmortemBlameAnalyzer.Analyze(dumped);
            Assert(report.TimeTravelTimeline.Any(e => e.Channel == "combat"),
                "Part 1: PostmortemBlameAnalyzer TimeTravelTimeline must include rebased 'combat' events");
            Assert(report.UnseenVisualsNearDeath.Count == 0,
                $"Part 1: benign Doodad must not appear in UnseenVisualsNearDeath, got {report.UnseenVisualsNearDeath.Count}");
            Assert(report.SafetyEnvelopeViolations >= 1,
                $"Part 1: expected SafetyEnvelopeViolations >= 1 for d=31.6->16.1 inward walk, got {report.SafetyEnvelopeViolations}");
            Assert(Math.Abs(report.AttackDutyCycle - 0.25) < 0.001,
                $"Part 1: expected AttackDutyCycle == 0.25, got {report.AttackDutyCycle}");
            Assert(report.WastedCastCount == 4,
                $"Part 1: expected WastedCastCount == 4, got {report.WastedCastCount}");
            Assert(report.EmptyFlaskCount == 3,
                $"Part 1: expected EmptyFlaskCount == 3, got {report.EmptyFlaskCount}");
            Assert(report.RecommendedActions.Any(a => a.Contains("safety envelope", StringComparison.OrdinalIgnoreCase)),
                "Part 1: expected safety envelope recommendation");
            Assert(report.RecommendedActions.Any(a => a.Contains("attack duty cycle", StringComparison.OrdinalIgnoreCase)),
                "Part 1: expected low attack duty cycle recommendation");

            // Also verify PostmortemBlameAnalyzer filters benign Doodad on pre-existing/legacy bundles that still contain it
            var legacyFramesWithDoodad = dumped.Frames
                .Select(f => f with
                {
                    UnknownVisuals = [new RecordedUnknownVisual(69901, "Metadata/MiscellaneousObjects/Doodad", 104f, 60f, 1.0f, f.TimestampUtc)],
                })
                .ToArray();
            var legacyReport = PostmortemBlameAnalyzer.Analyze(dumped with { Frames = legacyFramesWithDoodad });
            Assert(legacyReport.UnseenVisualsNearDeath.Count == 0
                && !legacyReport.TimeTravelTimeline.Any(e => e.Channel == "visual")
                && legacyReport.PrimaryCategory != BlameCategory.PerceptionGap,
                $"Part 1 legacy filter: benign Doodad caused false visual/PerceptionGap (unseen={legacyReport.UnseenVisualsNearDeath.Count}, cat={legacyReport.PrimaryCategory})");

            // =========================================================================
            // Part 2: Hard Safety Filter (PlanRangedKite & PlanSafeOrbitStrafe)
            // =========================================================================
            var rangedRangePolicy = new POE2Radar.Core.Combat.CombatRangePolicy
            {
                EngageRadius = 56f,
                PreferredMinRange = 26f,
                IdealBandMin = 30f,
                IdealBandMax = 48f,
                PreferredMaxRange = 52f,
                ForbidRollIntoMonsters = true,
                MinLandingMonsterClearance = 15f,
                MaxAcceptableLandingEnemies = 0,
                RollOnlyOnEmergencyOrHazard = true,
                KiteHpPct = 52f,
                KiteCooldownMs = 480,
            };
            var rangedEvasionPolicy = new POE2Radar.Core.Combat.CombatEvasionPolicy
            {
                Enabled = true,
                BaseHazardMargin = 4.5f,
                MaxHazardMargin = 7.0f,
                PreferWalkOutWhenSafe = true,
                DodgeRollCooldownMs = 550,
                DodgeRollDistance = 9f,
                OrbitStrafeEnabled = true,
                OrbitIntervalMs = 3400,
                MonsterDensityPenaltyWeight = 180f,
                WallClearanceWeight = 12f,
            };

            static Poe2Live.TerrainData BuildCorridorTerrain(int w, int h, int xMin, int xMax, int yMin, int yMax)
            {
                var grid = new byte[w * h];
                for (var y = yMin; y <= yMax; y++)
                {
                    for (var x = xMin; x <= xMax; x++)
                        grid[y * w + x] = 1;
                }
                return new Poe2Live.TerrainData(grid, w, h);
            }

            var playerAt100 = new NumVec2(100f, 60f);
            var bossAt127 = new NumVec2(127f, 60f); // d = 27.0f
            IReadOnlyList<GroundHazard> noHazards = Array.Empty<GroundHazard>();
            IReadOnlyList<NumVec2> singleBoss = [bossAt127];

            // 2a. Narrow corridor open behind (x in [50..150], y in [57..63]) -> must retreat west (> 27f), never step east (< 26.5f)
            var openBehindCorridor = BuildCorridorTerrain(160, 120, 50, 150, 57, 63);
            var kiteOpen = POE2Radar.Core.Combat.TacticalPositioningEngine.PlanRangedKite(
                playerAt100, openBehindCorridor, noHazards, singleBoss, bossAt127,
                rangedRangePolicy, rangedEvasionPolicy, emergencyLowHp: true, canDodgeRoll: true);
            Assert(kiteOpen.Kind == POE2Radar.Core.Combat.PositioningMoveKind.NoSafeEscape
                || (kiteOpen.LandingMinMonsterDist >= 26.5f && kiteOpen.TargetGrid.X < playerAt100.X),
                $"Part 2a: PlanRangedKite in open corridor must retreat west (>=26.5f), got Kind={kiteOpen.Kind} Target=({kiteOpen.TargetGrid.X:F1},{kiteOpen.TargetGrid.Y:F1}) LandingDist={kiteOpen.LandingMinMonsterDist:F1} Reason={kiteOpen.Reason}");

            // 2b. Dead-end behind player (x in [99..145], y in [58..62]) -> only east toward Boss is walkable; must NEVER walk inward to ~19.4!
            var blockedBehindCorridor = BuildCorridorTerrain(160, 120, 99, 145, 58, 62);
            var kiteBlocked = POE2Radar.Core.Combat.TacticalPositioningEngine.PlanRangedKite(
                playerAt100, blockedBehindCorridor, noHazards, singleBoss, bossAt127,
                rangedRangePolicy, rangedEvasionPolicy, emergencyLowHp: true, canDodgeRoll: true);
            Assert(kiteBlocked.Kind == POE2Radar.Core.Combat.PositioningMoveKind.NoSafeEscape
                || kiteBlocked.LandingMinMonsterDist >= 26.5f,
                $"Part 2b: PlanRangedKite when blocked behind MUST return NoSafeEscape or LandingMinMonsterDist>=26.5f (never walk inward to ~19.4), got Kind={kiteBlocked.Kind} LandingDist={kiteBlocked.LandingMinMonsterDist:F1} Reason={kiteBlocked.Reason}");

            // 2c. PlanSafeOrbitStrafe on ranged profile (PreferredMinRange=26f) must NEVER orbit closer than 22f to Boss
            foreach (var orbitTerrain in new[] { terrain160, openBehindCorridor, blockedBehindCorridor })
            {
                foreach (var sign in new[] { 1, -1 })
                {
                    var orb = POE2Radar.Core.Combat.TacticalPositioningEngine.PlanSafeOrbitStrafe(
                        playerAt100, orbitTerrain, noHazards, singleBoss, bossAt127,
                        sign, rangedRangePolicy, rangedEvasionPolicy);
                    if (orb.Kind == POE2Radar.Core.Combat.PositioningMoveKind.OrbitStrafe)
                    {
                        var actualDist = NumVec2.Distance(orb.TargetGrid, bossAt127);
                        Assert(orb.LandingMinMonsterDist >= 22f && actualDist >= 22f,
                            $"Part 2c: PlanSafeOrbitStrafe (sign={sign}) must never land <22f from Boss, got LandingDist={orb.LandingMinMonsterDist:F1} actual={actualDist:F1} Target=({orb.TargetGrid.X:F1},{orb.TargetGrid.Y:F1})");
                    }
                }
            }

            // =========================================================================
            // Part 3: Live-Mode Invalid Action Masking + Empty Flask Breaker + Boss Kill
            // =========================================================================
            var hub = POE2Radar.Overlay.Combat.CombatConfigHub.CreateIsolated(Path.Combine(rootDir, "combat_hub"));

            var lv1WitchProfile = POE2Radar.Core.Combat.CombatStrategyProfile
                .CreateBuiltInPresets()
                .First(p => p.Id == "witch_minion_safe");
            lv1WitchProfile.Id = "witch_lv1_swollen_miller_sim";
            lv1WitchProfile.Range.PreferredMinRange = 26f;
            lv1WitchProfile.Range.IdealBandMin = 30f;
            lv1WitchProfile.Range.IdealBandMax = 46f;
            lv1WitchProfile.Range.PreferredMaxRange = 50f;
            lv1WitchProfile.Range.KiteHpPct = 52f;
            lv1WitchProfile.Range.KiteCooldownMs = 480;
            lv1WitchProfile.Flasks.Enabled = true;
            lv1WitchProfile.Flasks.LifeFlaskKey = "1";
            lv1WitchProfile.Flasks.LifeCombatHpPct = 62f;
            lv1WitchProfile.Flasks.LifeEmergencyHpPct = 35f;
            lv1WitchProfile.Flasks.LifeMinCooldownMs = 900;
            lv1WitchProfile.Rotation =
            [
                new POE2Radar.Core.Combat.CombatSkillRule { Name = "Offering", Key = "R", Role = "buff", CooldownMs = 1000, MinManaPct = 0f, MaxRange = 54f, HoldMs = 70, Priority = 92 },
                new POE2Radar.Core.Combat.CombatSkillRule { Name = "Curse", Key = "Q", Role = "combo", CooldownMs = 800, MinManaPct = 0f, MaxRange = 54f, HoldMs = 80, Priority = 84 },
                new POE2Radar.Core.Combat.CombatSkillRule { Name = "Wand Shot", Key = "RMB", Role = "clear", CooldownMs = 420, MinManaPct = 0f, MaxRange = 48f, HoldMs = 85, Priority = 66 },
                new POE2Radar.Core.Combat.CombatSkillRule { Name = "Wand Basic", Key = "T", Role = "basic", CooldownMs = 420, MinManaPct = 0f, MaxRange = 46f, HoldMs = 80, Priority = 15 },
            ];
            hub.Profiles.Save(lv1WitchProfile);
            hub.SetManualProfile(lv1WitchProfile.Id, POE2Radar.Core.Combat.CombatConfigMode.ManualLocked);

            var arena140 = Act1CombatBenchmark.CreateOpenArena(140, 140);
            var millerCfg = new StrictScenarioConfig(
                Name: "T69_SwollenMillerBoss_LiveMaskingAndEmptyFlask",
                AreaCode: "G1_1",
                AreaHash: 0x6903,
                Seed: 6903,
                GridWidth: 140,
                GridHeight: 140,
                Walkable: arena140,
                SpawnX: 70f,
                SpawnY: 70f,
                PlayerHpMax: 54,
                PlayerManaStart: 60,
                PlayerManaMax: 60,
                Enemies:
                [
                    new StrictEnemySpec(
                        Id: 6901,
                        Metadata: "Metadata/Monsters/Boss/SwollenMillerBoss",
                        X: 102f,
                        Y: 70f,
                        HpMax: 435,
                        IsBoss: false,
                        Rarity: Poe2Live.Rarity.Unique,
                        MoveSpeed: 10f,
                        MeleeDamage: 21f,
                        MeleeIntervalMs: 900,
                        BossActions: null),
                ],
                Hazards:
                [
                    // Immediate chip hazard at spawn (detonates at t=1ms, fades at t=25ms) to start encounter at 25/54 HP (46.3%)
                    new StrictHazardSpec(
                        Id: 6999,
                        Metadata: "Metadata/Effects/Spells/initial_chip_damage",
                        X: 70f,
                        Y: 70f,
                        Radius: 4f,
                        VisibleAtMs: 0,
                        DetonateAtMs: 1,
                        FadeAtMs: 25,
                        Damage: 29),
                ],
                UseProjectileFlight: true,
                HideSkillBarFromStrategy: true,
                SkillBar: new Dictionary<string, SimSkillSlot>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Q"] = new SimSkillSlot("Curse", ManaCost: 0, CooldownMs: 0, Delivery: SimSkillDelivery.InstantPoint, Damage: 0, IsEmpty: true, EmptyOrBlockedReason: "unequipped_slot"),
                    ["R"] = new SimSkillSlot("Offering", ManaCost: 0, CooldownMs: 0, Delivery: SimSkillDelivery.InstantPoint, Damage: 0, IsEmpty: true, EmptyOrBlockedReason: "unequipped_slot"),
                    ["RMB"] = new SimSkillSlot("Wand Shot", ManaCost: 0, CooldownMs: 0, Delivery: SimSkillDelivery.LinearProjectile, ProjectileSpeed: 68f, HitRadius: 2.8f, Range: 48f, Damage: 35),
                    ["T"] = new SimSkillSlot("Wand Basic", ManaCost: 0, CooldownMs: 0, Delivery: SimSkillDelivery.LinearProjectile, ProjectileSpeed: 68f, HitRadius: 2.8f, Range: 46f, Damage: 25),
                },
                BudgetMs: 30_000);

            var sim = new StrictCombatSimulator(millerCfg);
            sim.AdvanceTime(25);
            Assert(sim.CurrentHp == 25, $"Part 3 setup: expected starting HP=25/54 (46.3%), got {sim.CurrentHp}/54");

            var svc = new POE2Radar.Overlay.Combat.UnifiedCombatService(hub, sim.Clock);
            var session = new POE2Radar.Overlay.Combat.CombatSessionState(6903, sim.Clock)
            {
                SessionOverrideProfile = lv1WitchProfile,
                SessionOverrideSource = POE2Radar.Core.Combat.CombatConfigSource.ManualOverride,
            };
            var arbiter = new InputArbiter(sim.Input, sim.Clock);
            var spec = new POE2Radar.Core.Combat.CombatEngagementSpec(
                Caller: millerCfg.Name,
                IsBossEncounter: true,
                EngageRadius: 52f,
                AllowChase: true,
                DodgeHazards: true,
                AutoResurrect: false,
                TimeoutMs: 30_000);

            var enc = svc.RunEncounterLoop(sim, arbiter, spec, session, dryRun: false, disableAutoFlask: false, ct: CancellationToken.None);
            var metrics = sim.BuildMetrics();
            var millerAlive = sim.GetSnapshot().Entities.Any(e => e.Id == 6901 && e.IsAlive);

            Assert(session.SkillMaskedUntilUtc.ContainsKey("Q") || session.SkillMaskedUntilUtc.ContainsKey("R"),
                $"Part 3: expected empty slot Q or R to be auto-masked in live mode (HideSkillBarFromStrategy=true), masked=[{string.Join(",", session.SkillMaskedUntilUtc.Keys)}]");
            Assert(session.MaskedSkillSkipCount >= 1,
                $"Part 3: expected MaskedSkillSkipCount >= 1, got {session.MaskedSkillSkipCount}");
            Assert(session.EmptyFlaskSuppressCount >= 1,
                $"Part 3: expected EmptyFlaskSuppressCount >= 1 on empty life flask at 25/54 HP, got {session.EmptyFlaskSuppressCount}");
            Assert(!metrics.PlayerDied,
                $"Part 3: player must survive SwollenMillerBoss, died at {metrics.FirstDeathAtMs}ms fatal='{metrics.FirstFatalEvent}'");
            Assert(metrics.MinDistToBoss >= 16.0,
                $"Part 3: player must stay outside SwollenMillerBoss melee envelope (>=16.0), got MinDistToBoss={metrics.MinDistToBoss:F1}");
            Assert((metrics.TargetBossKilled || (enc.ConfirmedKilled && enc.Defeated)) && !millerAlive,
                $"Part 3: SwollenMillerBoss must be killed (TargetBossKilled={metrics.TargetBossKilled}, ConfirmedKilled={enc.ConfirmedKilled}, Defeated={enc.Defeated}, Outcome={enc.Outcome}, Alive={millerAlive}, Hits={metrics.HitsDamaged})");
        }
        finally
        {
            try { if (Directory.Exists(rootDir)) Directory.Delete(rootDir, recursive: true); } catch { }
        }
    }

    private static void Test70_ObservabilityLosCleanupAndPomdpStutterStrafe()
    {
        var rootDir = Path.Combine(Path.GetTempPath(), $"poe2_pomdp_t70_{Guid.NewGuid():N}");
        Directory.CreateDirectory(rootDir);
        try
        {
            // =========================================================================
            // Part 1: HasProjectileLineOfSight vs legacy HasLineOfSight
            // =========================================================================
            var losGrid = Act1CombatBenchmark.CreateOpenArena(120, 120);
            losGrid[60 * 120 + 80] = 0; // Boss stands on unwalkable cell (80, 60)
            losGrid[60 * 120 + 70] = 0; // 2-cell shallow puddle (70..71, 60)
            losGrid[60 * 120 + 71] = 0;

            Assert(!AStarPathfinder.HasLineOfSight(losGrid, 120, 120, 55, 60, 80, 60),
                "Part 1: legacy HasLineOfSight must return false across 2-cell puddle and unwalkable endpoint");
            Assert(AStarPathfinder.HasProjectileLineOfSight(losGrid, 120, 120, 55, 60, 80, 60),
                "Part 1: HasProjectileLineOfSight must return true across 2-cell shallow puddle onto unwalkable Boss cell");

            for (int wx = 68; wx <= 72; wx++)
                losGrid[60 * 120 + wx] = 0; // Thick 5-cell solid wall (68..72, 60)
            Assert(!AStarPathfinder.HasProjectileLineOfSight(losGrid, 120, 120, 55, 60, 80, 60),
                "Part 1: HasProjectileLineOfSight must return false across a 5-cell solid wall");

            // =========================================================================
            // Part 2: a1_miller PrioritizeAdds == true
            // =========================================================================
            var millerStrat = POE2Radar.Core.Domain.BossStrategyRegistry.Match(
                "Metadata/Monsters/SwollenMiller/SwollenMillerBoss", "G1_1");
            Assert(millerStrat is { PrioritizeAdds: true },
                $"Part 2: SwollenMillerBoss strategy must have PrioritizeAdds=true, got id={millerStrat?.Id ?? "<null>"} prioritizeAdds={millerStrat?.PrioritizeAdds}");

            // =========================================================================
            // Part 3: POMDP Shoot-and-Strafe avoids Unobservable Lock-On Boss Slams
            // =========================================================================
            const string unobservedLockOnMeta = "Metadata/ServerSkill/UnobservedLockOn";
            var probeDot = new Poe2Live.EntityDot(
                Id: 7099,
                Address: 0x7099,
                Grid: new NumVec2(70f, 70f),
                World: new Vector3 { X = 70f * Poe2.WorldToGridRatio, Y = 70f * Poe2.WorldToGridRatio, Z = 0f },
                Category: Poe2Live.EntityCategory.Other,
                Metadata: unobservedLockOnMeta,
                HpCur: 0,
                HpMax: 0,
                Poi: false,
                Reaction: 0,
                Rarity: Poe2Live.Rarity.NonMonster,
                Opened: false,
                IsBoss: false,
                IsTargetable: false);
            Assert(!WorldModel.TryClassifyGroundHazard(probeDot, out _, out _),
                $"Part 3 setup: '{unobservedLockOnMeta}' must NOT be classified by WorldModel.TryClassifyGroundHazard");

            var hub = POE2Radar.Overlay.Combat.CombatConfigHub.CreateIsolated(Path.Combine(rootDir, "combat_hub"));
            var rangedProfile = POE2Radar.Core.Combat.CombatStrategyProfile
                .CreateBuiltInPresets()
                .First(p => p.Id == "deadeye_ranged_kite");
            rangedProfile.Id = "ranged_t70_pomdp_stutter";
            rangedProfile.Range.PreferredMinRange = 26f;
            rangedProfile.Range.IdealBandMin = 28f;
            rangedProfile.Range.IdealBandMax = 44f;
            rangedProfile.Range.PreferredMaxRange = 48f;
            rangedProfile.Range.KiteHpPct = 40f;
            rangedProfile.Range.KiteCooldownMs = 480;
            rangedProfile.Rotation =
            [
                new POE2Radar.Core.Combat.CombatSkillRule
                {
                    Name = "Wand Shot",
                    Key = "RMB",
                    Role = "clear",
                    CooldownMs = 300,
                    MinManaPct = 0f,
                    MaxRange = 48f,
                    HoldMs = 80,
                    Priority = 70,
                },
                new POE2Radar.Core.Combat.CombatSkillRule
                {
                    Name = "Wand Basic",
                    Key = "T",
                    Role = "basic",
                    CooldownMs = 300,
                    MinManaPct = 0f,
                    MaxRange = 46f,
                    HoldMs = 80,
                    Priority = 15,
                },
            ];
            hub.Profiles.Save(rangedProfile);
            hub.SetManualProfile(rangedProfile.Id, POE2Radar.Core.Combat.CombatConfigMode.ManualLocked);

            var arena140 = Act1CombatBenchmark.CreateOpenArena(140, 140);
            var pomdpCfg = new StrictScenarioConfig(
                Name: "T70_POMDP_UnobservedLockOnSlams",
                AreaCode: "G1_1",
                AreaHash: 0x7003,
                Seed: 7003,
                GridWidth: 140,
                GridHeight: 140,
                Walkable: arena140,
                SpawnX: 70f,
                SpawnY: 70f,
                PlayerHpMax: 60,
                PlayerManaStart: 80,
                PlayerManaMax: 80,
                Enemies:
                [
                    new StrictEnemySpec(
                        Id: 7001,
                        Metadata: "Metadata/Monsters/SwollenMiller/SwollenMillerBoss",
                        X: 106f,
                        Y: 70f,
                        HpMax: 435,
                        IsBoss: false,
                        Rarity: Poe2Live.Rarity.Unique,
                        MoveSpeed: 6f,
                        MeleeDamage: 21f,
                        MeleeIntervalMs: 900,
                        BossActions: null),
                ],
                Hazards:
                [
                    new StrictHazardSpec(7011, unobservedLockOnMeta, 70f, 70f, 4.5f, VisibleAtMs: 900, DetonateAtMs: 1500, FadeAtMs: 1600, Damage: 18, TrackPlayerOnSpawn: true),
                    new StrictHazardSpec(7012, unobservedLockOnMeta, 70f, 70f, 4.5f, VisibleAtMs: 2300, DetonateAtMs: 2900, FadeAtMs: 3000, Damage: 18, TrackPlayerOnSpawn: true),
                    new StrictHazardSpec(7013, unobservedLockOnMeta, 70f, 70f, 4.5f, VisibleAtMs: 3700, DetonateAtMs: 4300, FadeAtMs: 4400, Damage: 18, TrackPlayerOnSpawn: true),
                ],
                UseProjectileFlight: true,
                SkillBar: new Dictionary<string, SimSkillSlot>(StringComparer.OrdinalIgnoreCase)
                {
                    ["RMB"] = new SimSkillSlot("Wand Shot", ManaCost: 0, CooldownMs: 300, Delivery: SimSkillDelivery.LinearProjectile, ProjectileSpeed: 68f, HitRadius: 2.8f, Range: 48f, Damage: 35),
                    ["T"] = new SimSkillSlot("Wand Basic", ManaCost: 0, CooldownMs: 300, Delivery: SimSkillDelivery.LinearProjectile, ProjectileSpeed: 68f, HitRadius: 2.8f, Range: 46f, Damage: 25),
                },
                BudgetMs: 25_000);

            var sim = new StrictCombatSimulator(pomdpCfg);
            var svc = new POE2Radar.Overlay.Combat.UnifiedCombatService(hub, sim.Clock);
            var session = new POE2Radar.Overlay.Combat.CombatSessionState(7003, sim.Clock)
            {
                SessionOverrideProfile = rangedProfile,
                SessionOverrideSource = POE2Radar.Core.Combat.CombatConfigSource.ManualOverride,
            };
            var arbiter = new InputArbiter(sim.Input, sim.Clock);
            var spec = new POE2Radar.Core.Combat.CombatEngagementSpec(
                Caller: pomdpCfg.Name,
                IsBossEncounter: true,
                EngageRadius: 52f,
                AllowChase: true,
                DodgeHazards: true,
                AutoResurrect: false,
                TimeoutMs: 25_000);

            var enc = svc.RunEncounterLoop(sim, arbiter, spec, session, dryRun: false, disableAutoFlask: true, ct: CancellationToken.None);
            var metrics = sim.BuildMetrics();
            var millerAlive = sim.GetSnapshot().Entities.Any(e => e.Id == 7001 && e.IsAlive);

            Assert(enc.HazardsDodgeRequested == 0,
                $"Part 3: unobserved lock-on slams must yield 0 entity hazard dodges (proving haz=clear(0)), got HazardsDodgeRequested={enc.HazardsDodgeRequested}");
            Assert(session.StutterStepsExecuted >= 2 && enc.StutterStepsExecuted == session.StutterStepsExecuted,
                $"Part 3: expected StutterStepsExecuted >= 2, got session={session.StutterStepsExecuted} enc={enc.StutterStepsExecuted}");
            Assert(metrics.AvoidableHazardsHit <= 1,
                $"Part 3: POMDP stutter-strafe must avoid at least 2 of 3 invisible lock-on slams (AvoidableHazardsHit <= 1), got {metrics.AvoidableHazardsHit}/{metrics.AvoidableHazardsTotal}");
            Assert(!metrics.PlayerDied,
                $"Part 3: player must survive SwollenMillerBoss, died at {metrics.FirstDeathAtMs}ms fatal='{metrics.FirstFatalEvent}'");
            Assert(metrics.MinDistToBoss >= 18.0,
                $"Part 3: player must stay >= 18.0 from Boss, got MinDistToBoss={metrics.MinDistToBoss:F1}");
            Assert((metrics.TargetBossKilled || (enc.ConfirmedKilled && enc.Defeated)) && !millerAlive,
                $"Part 3: SwollenMillerBoss must be killed (ConfirmedKilled={enc.ConfirmedKilled}, Defeated={enc.Defeated}, Outcome={enc.Outcome}, Alive={millerAlive})");

            // =========================================================================
            // Part 4: Dual-Channel ExternalHazards Sensor Fusion
            // =========================================================================
            var extClock = new VirtualClock(new DateTime(2026, 12, 20, 16, 20, 0, DateTimeKind.Utc));
            var extWorld = new WorldModel(extClock);
            var terrain140 = new Poe2Live.TerrainData(arena140, 140, 140);
            var ratio = Poe2.WorldToGridRatio;
            var bossOnlyDot = new Poe2Live.EntityDot(
                Id: 7041,
                Address: 0x7041,
                Grid: new NumVec2(104f, 70f),
                World: new Vector3 { X = 104f * ratio, Y = 70f * ratio, Z = 0f },
                Category: Poe2Live.EntityCategory.Monster,
                Metadata: "Metadata/Monsters/SwollenMiller/SwollenMillerBoss",
                HpCur: 435,
                HpMax: 435,
                Poi: true,
                Reaction: 0,
                Rarity: Poe2Live.Rarity.Unique,
                Opened: false,
                IsBoss: true,
                IsTargetable: true);

            var extHazard = new GroundHazard(
                EntityId: 70901,
                Metadata: "ExternalVisual/OpticalFlowRedZone",
                ShortName: "OpticalFlowRedZone",
                Grid: new NumVec2(70f, 70f),
                Radius: 10f,
                ThreatWeight: 3.5f,
                DistanceFromPlayer: 0f,
                Shape: HazardShapeKind.Circle,
                TimeToImpactMs: 200f);

            var extSnap = new ScriptGameSnapshot(
                InGame: true,
                IsFocused: true,
                AreaCode: "G1_1",
                AreaLevel: 1,
                AreaHash: 0x7004,
                MapVisible: false,
                PlayerGrid: new NumVec2(70f, 70f),
                PlayerWorld: new Vector3 { X = 70f * ratio, Y = 70f * ratio, Z = 0f },
                PlayerName: "SensorFusionRanged",
                PlayerLevel: 4,
                Vitals: new Poe2Live.Vitals(120, 120, 80, 80, 0, 0),
                Entities: [bossOnlyDot],
                Landmarks: Array.Empty<Poe2Live.Landmark>(),
                Terrain: terrain140,
                ExploredCount: 150,
                IsCellExplored: static (_, _) => true,
                CameraMatrix: null,
                WindowX: 0,
                WindowY: 0,
                WindowWidth: 1920,
                WindowHeight: 1080,
                CapturedAtUtc: extClock.UtcNow,
                ExternalHazards: [extHazard]);

            extWorld.Update(new WorldFrameInput(
                InGame: true,
                Area: new AreaIdentity("G1_1", extSnap.AreaHash),
                AreaLevel: 1,
                PlayerGrid: extSnap.PlayerGrid,
                Vitals: extSnap.Vitals,
                Entities: extSnap.Entities,
                Landmarks: extSnap.Landmarks,
                Terrain: extSnap.Terrain,
                NpcDialog: extSnap.NpcDialog,
                Quests: extSnap.Quests,
                ResurrectDialog: extSnap.ResurrectDialog));
            Assert(extWorld.FindGroundHazards(54f).Count == 0,
                "Part 4 setup: snapshot must have ZERO entity hazards in WorldModel");

            var extInput = new RecordingScriptInput();
            var extArbiter = new InputArbiter(extInput, extClock);
            var extSvc = new POE2Radar.Overlay.Combat.UnifiedCombatService(hub, extClock);
            var extSession = new POE2Radar.Overlay.Combat.CombatSessionState(7004, extClock)
            {
                SessionOverrideProfile = rangedProfile,
                SessionOverrideSource = POE2Radar.Core.Combat.CombatConfigSource.ManualOverride,
            };
            var extRuntime = new MockScriptRuntime();
            var extSpec = new POE2Radar.Core.Combat.CombatEngagementSpec(
                Caller: "T70_ExternalHazardFusion",
                IsBossEncounter: true,
                EngageRadius: 52f,
                AllowChase: true,
                DodgeHazards: true,
                AutoResurrect: false,
                TimeoutMs: 5000);

            var outcome = extSvc.EvaluateSingleTick(
                extSnap, extWorld, extArbiter, extSpec, extSession, extRuntime,
                dryRun: false, disableAutoFlask: true, ct: CancellationToken.None);
            Assert(outcome.Kind == POE2Radar.Core.Combat.CombatDecisionKind.HazardEscape && outcome.DodgedHazard,
                $"Part 4: ExternalHazards must trigger HazardEscape with DodgedHazard=true, got Kind={outcome.Kind} DodgedHazard={outcome.DodgedHazard} Summary='{outcome.Summary}'");
        }
        finally
        {
            try { if (Directory.Exists(rootDir)) Directory.Delete(rootDir, recursive: true); } catch { }
        }
    }

    private static void Test71_AngularEvasionPerpendicularChargeRollAndBossSysId()
    {
        var rootDir = Path.Combine(Path.GetTempPath(), $"poe2_angular_sysid_t71_{Guid.NewGuid():N}");
        Directory.CreateDirectory(rootDir);
        try
        {
            // =========================================================================
            // Part 1: Angular Evasion vs Collinear Retreat (PlanRangedKite)
            // =========================================================================
            var arena160 = Act1CombatBenchmark.CreateOpenArena(160, 160);
            var terrain160 = new Poe2Live.TerrainData(arena160, 160, 160);
            var player = new NumVec2(100f, 60f);
            var bossNorth = new NumVec2(100f, 36f); // d = 24 directly north
            IReadOnlyList<GroundHazard> noHazards = Array.Empty<GroundHazard>();

            var rangedPolicy = new POE2Radar.Core.Combat.CombatRangePolicy
            {
                EngageRadius = 56f,
                PreferredMinRange = 26f,
                IdealBandMin = 28f,
                IdealBandMax = 44f,
                PreferredMaxRange = 48f,
                ForbidRollIntoMonsters = true,
                MinLandingMonsterClearance = 15f,
                MaxAcceptableLandingEnemies = 0,
                RollOnlyOnEmergencyOrHazard = true,
                KiteHpPct = 52f,
                KiteCooldownMs = 450,
            };
            var evasionPolicy = new POE2Radar.Core.Combat.CombatEvasionPolicy
            {
                Enabled = true,
                BaseHazardMargin = 4.5f,
                MaxHazardMargin = 7.0f,
                PreferWalkOutWhenSafe = true,
                DodgeRollCooldownMs = 550,
                DodgeRollDistance = 9.5f,
                OrbitStrafeEnabled = true,
                OrbitIntervalMs = 3000,
                MonsterDensityPenaltyWeight = 180f,
                WallClearanceWeight = 12f,
            };

            var kitePlan = POE2Radar.Core.Combat.TacticalPositioningEngine.PlanRangedKite(
                player,
                terrain160,
                noHazards,
                [bossNorth],
                bossNorth,
                rangedPolicy,
                evasionPolicy,
                emergencyLowHp: false,
                canDodgeRoll: true);

            Assert(kitePlan.Kind == POE2Radar.Core.Combat.PositioningMoveKind.WalkKite,
                $"Part 1: PlanRangedKite must return WalkKite (preserving Test #59 invariant), got Kind={kitePlan.Kind} Reason='{kitePlan.Reason}'");

            var kiteDelta = kitePlan.TargetGrid - player;
            Assert(kiteDelta.Length() > 1e-3f,
                $"Part 1: PlanRangedKite returned degenerate zero delta Target=({kitePlan.TargetGrid.X:F2},{kitePlan.TargetGrid.Y:F2})");
            var kiteMoveDir = NumVec2.Normalize(kiteDelta);
            var straightSouth = new NumVec2(0f, 1f);
            var kiteDot = NumVec2.Dot(kiteMoveDir, straightSouth);
            Assert(MathF.Abs(kiteDot) < 0.85f && MathF.Abs(kitePlan.TargetGrid.X - 100f) >= 4.0f,
                $"Part 1: PlanRangedKite must rotate angularly instead of collinear south retreat (|dot|<0.85 & |dx|>=4.0), got dot={kiteDot:F3} Target=({kitePlan.TargetGrid.X:F2},{kitePlan.TargetGrid.Y:F2}) Reason='{kitePlan.Reason}'");

            // =========================================================================
            // Part 2: Immediate Perpendicular RollEscape on BossCharge (Line, TTC=850ms)
            // =========================================================================
            var chargeOrigin = new NumVec2(100f, 40f);
            var chargeHazard = new GroundHazard(
                EntityId: 7102,
                Metadata: "ActorAction/BossCharge:SwollenMillerBoss",
                ShortName: "BossCharge:SwollenMillerBoss",
                Grid: chargeOrigin,
                Radius: 6.5f,
                ThreatWeight: 4.0f,
                DistanceFromPlayer: 20f,
                Shape: HazardShapeKind.Line,
                Direction: new NumVec2(0f, 1f),
                Length: 36f,
                HalfAngleRad: 0f,
                TimeToImpactMs: 850f,
                Velocity: new NumVec2(0f, 35f),
                IsFromActorAction: true);

            var chargePlan = POE2Radar.Core.Combat.TacticalPositioningEngine.PlanHazardEscape(
                player,
                terrain160,
                [chargeHazard],
                chargeHazard,
                [chargeOrigin],
                rangedPolicy,
                evasionPolicy,
                canDodgeRoll: true);

            Assert(chargePlan.Kind == POE2Radar.Core.Combat.PositioningMoveKind.RollEscape,
                $"Part 2: BossCharge Line (TTC=850ms) must trigger immediate RollEscape (not WalkKite), got Kind={chargePlan.Kind} Reason='{chargePlan.Reason}'");
            var chargeDelta = chargePlan.TargetGrid - player;
            Assert(chargeDelta.Length() > 1e-3f,
                $"Part 2: BossCharge RollEscape returned zero delta Target=({chargePlan.TargetGrid.X:F2},{chargePlan.TargetGrid.Y:F2})");
            var chargeAxisDot = NumVec2.Dot(NumVec2.Normalize(chargeDelta), new NumVec2(0f, 1f));
            Assert(MathF.Abs(chargeAxisDot) < 0.45f,
                $"Part 2: BossCharge RollEscape must be strictly perpendicular to charge axis (|dot|<0.45), got dot={chargeAxisDot:F3} Target=({chargePlan.TargetGrid.X:F2},{chargePlan.TargetGrid.Y:F2}) Reason='{chargePlan.Reason}'");

            // =========================================================================
            // Part 3: Fast Chasing SwollenMillerBoss (30 cells/s vs 20 cells/s Lv1 Player)
            // =========================================================================
            var hub = POE2Radar.Overlay.Combat.CombatConfigHub.CreateIsolated(Path.Combine(rootDir, "combat_hub"));
            var fastMillerProfile = POE2Radar.Core.Combat.CombatStrategyProfile
                .CreateBuiltInPresets()
                .First(p => p.Id == "deadeye_ranged_kite");
            fastMillerProfile.Id = "ranged_t71_fast_miller";
            fastMillerProfile.Range.PreferredMinRange = 22f;
            fastMillerProfile.Range.IdealBandMin = 24f;
            fastMillerProfile.Range.IdealBandMax = 38f;
            fastMillerProfile.Range.PreferredMaxRange = 40f;
            fastMillerProfile.Range.KiteHpPct = 55f;
            fastMillerProfile.Range.KiteCooldownMs = 450;
            fastMillerProfile.Evasion.Enabled = true;
            fastMillerProfile.Evasion.DodgeRollDistance = 9.5f;
            fastMillerProfile.Evasion.DodgeRollCooldownMs = 550;
            fastMillerProfile.Rotation =
            [
                new POE2Radar.Core.Combat.CombatSkillRule
                {
                    Name = "Wand Shot",
                    Key = "RMB",
                    Role = "clear",
                    CooldownMs = 300,
                    MinManaPct = 0f,
                    MaxRange = 44f,
                    HoldMs = 80,
                    Priority = 70,
                },
                new POE2Radar.Core.Combat.CombatSkillRule
                {
                    Name = "Wand Basic",
                    Key = "T",
                    Role = "basic",
                    CooldownMs = 300,
                    MinManaPct = 0f,
                    MaxRange = 42f,
                    HoldMs = 80,
                    Priority = 15,
                },
            ];
            hub.Profiles.Save(fastMillerProfile);
            hub.SetManualProfile(fastMillerProfile.Id, POE2Radar.Core.Combat.CombatConfigMode.ManualLocked);

            var arena140 = Act1CombatBenchmark.CreateOpenArena(140, 140);
            var fastMillerCfg = new StrictScenarioConfig(
                Name: "T71_FastChasingSwollenMillerBoss",
                AreaCode: "G1_1",
                AreaHash: 0x7103,
                Seed: 7103,
                GridWidth: 140,
                GridHeight: 140,
                Walkable: arena140,
                SpawnX: 70f,
                SpawnY: 70f,
                PlayerHpMax: 60,
                PlayerManaStart: 80,
                PlayerManaMax: 80,
                Enemies:
                [
                    new StrictEnemySpec(
                        Id: 7101,
                        Metadata: "Metadata/Monsters/SwollenMiller/SwollenMillerBoss",
                        X: 104f,
                        Y: 70f,
                        HpMax: 435,
                        IsBoss: false,
                        Rarity: Poe2Live.Rarity.Unique,
                        MoveSpeed: 30f,
                        MeleeDamage: 20f,
                        MeleeIntervalMs: 900,
                        BossActions: null),
                ],
                Hazards: Array.Empty<StrictHazardSpec>(),
                UseProjectileFlight: true,
                DodgeRollMaxDistance: 9.5f,
                DodgeRollCooldownMs: 550,
                SkillBar: new Dictionary<string, SimSkillSlot>(StringComparer.OrdinalIgnoreCase)
                {
                    ["RMB"] = new SimSkillSlot("Wand Shot", ManaCost: 0, CooldownMs: 300, Delivery: SimSkillDelivery.LinearProjectile, ProjectileSpeed: 68f, HitRadius: 2.8f, Range: 44f, Damage: 38),
                    ["T"] = new SimSkillSlot("Wand Basic", ManaCost: 0, CooldownMs: 300, Delivery: SimSkillDelivery.LinearProjectile, ProjectileSpeed: 68f, HitRadius: 2.8f, Range: 42f, Damage: 30),
                },
                BudgetMs: 30_000);

            var sim = new StrictCombatSimulator(fastMillerCfg);
            var svc = new POE2Radar.Overlay.Combat.UnifiedCombatService(hub, sim.Clock);
            var session = new POE2Radar.Overlay.Combat.CombatSessionState(7103, sim.Clock)
            {
                SessionOverrideProfile = fastMillerProfile,
                SessionOverrideSource = POE2Radar.Core.Combat.CombatConfigSource.ManualOverride,
            };
            var arbiter = new InputArbiter(sim.Input, sim.Clock);
            var spec = new POE2Radar.Core.Combat.CombatEngagementSpec(
                Caller: fastMillerCfg.Name,
                IsBossEncounter: true,
                EngageRadius: 52f,
                AllowChase: true,
                DodgeHazards: true,
                AutoResurrect: false,
                TimeoutMs: 30_000);

            var enc = svc.RunEncounterLoop(sim, arbiter, spec, session, dryRun: false, disableAutoFlask: true, ct: CancellationToken.None);
            var metrics = sim.BuildMetrics();
            var millerAlive = sim.GetSnapshot().Entities.Any(e => e.Id == 7101 && e.IsAlive);

            Assert(!metrics.PlayerDied,
                $"Part 3: Lv1 ranged player must survive 30 cells/s SwollenMillerBoss, died at {metrics.FirstDeathAtMs}ms fatal='{metrics.FirstFatalEvent}' (DodgeRolls={metrics.DodgeRolls}, MinDist={metrics.MinDistToBoss:F1})");
            Assert(metrics.DodgeRolls >= 1,
                $"Part 3: expected DodgeRolls >= 1 against fast-closing 30 cells/s SwollenMillerBoss, got DodgeRolls={metrics.DodgeRolls}");
            Assert((metrics.TargetBossKilled || (enc.ConfirmedKilled && enc.Defeated)) && !millerAlive,
                $"Part 3: fast-chasing SwollenMillerBoss must be killed (TargetBossKilled={metrics.TargetBossKilled}, ConfirmedKilled={enc.ConfirmedKilled}, Defeated={enc.Defeated}, Outcome={enc.Outcome}, Alive={millerAlive}, Hits={metrics.HitsDamaged})");

            // =========================================================================
            // Part 4: LiveBossSystemIdProbe.AnalyzeDifferentialBuffers Offline Unit Test
            // =========================================================================
            const long mockActionPtr = 0x0000032E56201000L;
            var posSamples = new List<byte[]>(20);
            var actorSamples = new List<byte[]>(20);

            for (var i = 0; i < 20; i++)
            {
                var posBuf = new byte[LiveBossSystemIdProbe.PositionedBufferLength];
                var smoothAngle = 0.1f + (1.8f * i / 19f); // 0.1 -> 1.9 rad smoothly
                BitConverter.TryWriteBytes(posBuf.AsSpan(0x234, 4), smoothAngle);
                BitConverter.TryWriteBytes(posBuf.AsSpan(0x1E8, 4), 3.5e11f + i * 1e9f); // garbage float
                posSamples.Add(posBuf);

                var actorBuf = new byte[LiveBossSystemIdProbe.ActorBufferLength];
                var actionInt = i < 5 ? 0 : (i < 10 ? 42 : (i < 15 ? 0 : 57)); // 0 -> 42 -> 0 -> 57
                BitConverter.TryWriteBytes(actorBuf.AsSpan(0x104, 4), actionInt);
                var actionPtr = i < 8 ? 0L : mockActionPtr; // 0 -> 0x0000032E56201000
                BitConverter.TryWriteBytes(actorBuf.AsSpan(0x110, 8), actionPtr);
                actorSamples.Add(actorBuf);
            }

            byte[]? ReadMockHeapSnippet(nint ptr)
            {
                if (ptr.ToInt64() != mockActionPtr)
                    return null;
                var snippet = new byte[LiveBossSystemIdProbe.HeapSnippetLength];
                BitConverter.TryWriteBytes(snippet.AsSpan(0x18, 4), 100);
                BitConverter.TryWriteBytes(snippet.AsSpan(0x1C, 4), 60);
                BitConverter.TryWriteBytes(snippet.AsSpan(0x24, 4), 0.45f);
                BitConverter.TryWriteBytes(snippet.AsSpan(0x28, 4), 1.20f);
                return snippet;
            }

            var diff = LiveBossSystemIdProbe.AnalyzeDifferentialBuffers(posSamples, actorSamples, ReadMockHeapSnippet);

            Assert(diff.PositionedSampleCount == 20 && diff.ActorSampleCount == 20,
                $"Part 4: expected 20/20 sample counts, got pos={diff.PositionedSampleCount} actor={diff.ActorSampleCount}");
            Assert(diff.PositionedFloatCandidates.Any(c => c.Offset == 0x234 && c.ChangeCount == 19),
                $"Part 4: PositionedFloatCandidates must isolate +0x234 (chg=19), got [{string.Join(",", diff.PositionedFloatCandidates.Select(c => $"{c.OffsetHex}:{c.ChangeCount}"))}]");
            Assert(!diff.PositionedFloatCandidates.Any(c => c.Offset == 0x1E8),
                "Part 4: PositionedFloatCandidates must reject garbage 3.5e11f at +0x1E8");
            Assert(diff.ActorIntCandidates.Any(c => c.Offset == 0x104 && c.ChangeCount == 3 && c.FlipsZeroNonZero),
                $"Part 4: ActorIntCandidates must isolate +0x104 (chg=3, flipsZeroNonZero=true), got [{string.Join(",", diff.ActorIntCandidates.Select(c => $"{c.OffsetHex}:{c.ChangeCount}"))}]");

            var ptrCand = diff.ActorPtrCandidates.FirstOrDefault(c => c.Offset == 0x110);
            Assert(ptrCand is not null && ptrCand.SawZero && ptrCand.DistinctValidPtrCount == 1 && ptrCand.Derefs.Count == 1,
                $"Part 4: ActorPtrCandidates must isolate +0x110 with 1 deref, got count={diff.ActorPtrCandidates.Count} cand={ptrCand?.OffsetHex ?? "<null>"} derefs={ptrCand?.Derefs.Count ?? 0}");
            var derefFloats = ptrCand!.Derefs[0].FloatsIn0To30;
            Assert(derefFloats.Any(f => MathF.Abs(f.Value - 0.45f) < 0.001f)
                && derefFloats.Any(f => MathF.Abs(f.Value - 1.20f) < 0.001f),
                $"Part 4: dereferenced +0x110 heap snippet must extract 0.45f & 1.20f, got [{string.Join(",", derefFloats.Select(f => $"{f.OffsetHex}={f.Value}"))}]");
            var derefInts = ptrCand.Derefs[0].NearbyInts;
            Assert(derefInts.Any(v => v.Value == 100) && derefInts.Any(v => v.Value == 60),
                $"Part 4: dereferenced +0x110 heap snippet must extract nearby ints 100 & 60, got [{string.Join(",", derefInts.Select(v => $"{v.OffsetHex}={v.Value}"))}]");
        }
        finally
        {
            try { if (Directory.Exists(rootDir)) Directory.Delete(rootDir, recursive: true); } catch { }
        }
    }

    /// <summary>
    /// Test 72: Live-derived perception &amp; anti-corner-trap regression suite from
    /// boss_probe_20261220_165355_SwollenMillerBoss.json and inc_20261220_165504_671_playerdeath.json:
    /// 1) Real-device ActorComponent (+0x2B0 ActionFlags 0x0080 casting bit, +0x2CC ActionSeq,
    ///    +0x2D0 30Hz float ElapsedSec, +0x2D4 SkillId) Startup -> Active -> Recovery state machine + Whiff Punish.
    /// 2) Generic Effect Instancing (Metadata/Effects/Effect, id >= 0xC0000000, react == 0, excluding PermanentEffect)
    ///    multi-shape hazard synthesis during Boss fights (Circle / Cone / Line) with zero non-boss false positives.
    /// 3) 8-direction dual-ring ComputeOpenSpaceScore wall-clearance scoring &amp; Corner Breakout i-frame roll
    ///    escaping a pinned SE corner alcove back to open arena center and surviving SwollenMillerBoss.
    /// </summary>
    private static void Test72_LiveActorStateMachineGenericEffectAndCornerBreakout()
    {
        var rootDir = Path.Combine(Path.GetTempPath(), $"poe2_live_perception_t72_{Guid.NewGuid():N}");
        Directory.CreateDirectory(rootDir);
        try
        {
            // =========================================================================
            // Part 1: Real-Device ActorComponent State Machine (+0x2B0..+0x2D4)
            // =========================================================================
            Assert(Poe2.ActorComponent.ActionFlags == 0x2B0
                && Poe2.ActorComponent.ActionFlagCastingBit == 0x0080u
                && Poe2.ActorComponent.ActionSeq == 0x2CC
                && Poe2.ActorComponent.ElapsedSec == 0x2D0
                && Poe2.ActorComponent.SkillId == 0x2D4
                && Poe2.EntityList.DynamicEffectIdThreshold == 0xC0000000u,
                $"Part 1: Poe2Offsets live constants mismatch (Flags=0x{Poe2.ActorComponent.ActionFlags:X}, Seq=0x{Poe2.ActorComponent.ActionSeq:X}, Elapsed=0x{Poe2.ActorComponent.ElapsedSec:X}, Skill=0x{Poe2.ActorComponent.SkillId:X})");

            static byte[] BuildActorBuf(uint flags, uint seq, float elapsedSec, ushort skillId)
            {
                var buf = new byte[Poe2.ActorComponent.StateReadLength];
                BitConverter.TryWriteBytes(buf.AsSpan(0, 4), flags);
                BitConverter.TryWriteBytes(buf.AsSpan(Poe2.ActorComponent.ActionSeq - Poe2.ActorComponent.StateReadStart, 4), seq);
                BitConverter.TryWriteBytes(buf.AsSpan(Poe2.ActorComponent.ElapsedSec - Poe2.ActorComponent.StateReadStart, 4), elapsedSec);
                BitConverter.TryWriteBytes(buf.AsSpan(Poe2.ActorComponent.SkillId - Poe2.ActorComponent.StateReadStart, 2), skillId);
                return buf;
            }

            var track = default(Poe2Live.ActorActionTrack);
            var t0 = new DateTime(2026, 12, 20, 16, 53, 55, DateTimeKind.Utc);

            // 1a. Walking / combat-ready (0x00400002 / 0x00401002) with running stopwatch MUST NOT false-trigger cast
            var idleWalk1 = Poe2Live.DecodeActorActionState(BuildActorBuf(0x00400002u, 0u, 0.297f, 0), ref track, t0, isBossOrUnique: true);
            var idleWalk2 = Poe2Live.DecodeActorActionState(BuildActorBuf(0x00401002u, 0u, 0.363f, 0), ref track, t0.AddMilliseconds(50), isBossOrUnique: true);
            Assert(idleWalk1 is null && idleWalk2 is null,
                $"Part 1a: non-casting ActionFlags (0x00400002/0x00401002) must decode to null, got {idleWalk1?.Phase} / {idleWalk2?.Phase}");

            // 1b. Boss raises weapon: 0x00401080, ActionSeq=0x40000001, ElapsedSec=0.066 (2 frames @ 30Hz), SkillId=32825
            var startup = Poe2Live.DecodeActorActionState(BuildActorBuf(0x00401080u, 0x40000001u, 0.066f, 32825), ref track, t0.AddMilliseconds(100), isBossOrUnique: true);
            Assert(startup is not null
                && startup.Phase == Poe2Live.ActorActionPhase.Startup
                && startup.SkillId == 32825
                && startup.SkillName == "skill_32825"
                && MathF.Abs(startup.ElapsedMs - 66f) < 1.5f
                && startup.ShapeHint == "Cone",
                $"Part 1b: expected Startup skill_32825 @ ~66ms Cone, got {startup}");

            // Verify Startup immediately triggers SynthesizeActionAndVelocityHazards predictive Cone evasion
            var bossPos = new NumVec2(100f, 60f);
            var playerNearBoss = new NumVec2(100f, 75f); // 15 cells away, inside 22-cell cone
            var castingBoss = new Poe2Live.EntityDot(
                Id: 50, Address: 0, Grid: bossPos, World: default, Category: Poe2Live.EntityCategory.Monster,
                Metadata: "Metadata/Monsters/SwollenMiller/SwollenMillerBoss@1",
                HpCur: 400, HpMax: 500, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.Unique, Opened: false,
                IsBoss: true, IsTargetable: true, Action: startup);
            var startupHazards = WorldModel.SynthesizeActionAndVelocityHazards(
                Array.Empty<GroundHazard>(), [castingBoss], playerNearBoss, velocityTracker: null, latencyBudgetMs: 120f);
            Assert(startupHazards.Count == 1
                && startupHazards[0].Shape == HazardShapeKind.Cone
                && startupHazards[0].IsFromActorAction
                && startupHazards[0].TimeToImpactMs > 0f
                && WorldModel.IsPointInsideHazard(playerNearBoss, startupHazards[0], 0f),
                $"Part 1b: Boss Startup must synthesize predictive Cone hazard covering player, got count={startupHazards.Count} h0={(startupHazards.Count > 0 ? startupHazards[0].ToString() : "<none>")}");

            // 1c. Mid-swing Active phase (0.528s @ 30Hz)
            var active = Poe2Live.DecodeActorActionState(BuildActorBuf(0x00401080u, 0x40000001u, 0.528f, 32825), ref track, t0.AddMilliseconds(560), isBossOrUnique: true);
            Assert(active is not null
                && active.Phase == Poe2Live.ActorActionPhase.Active
                && MathF.Abs(active.ElapsedMs - 528f) < 1.5f,
                $"Part 1c: expected Active @ ~528ms, got {active}");

            // 1d. Late-cast Recovery while 0x0080 high (0.858s) -> NO hazard synthesized, Whiff Punish window open!
            var recoveryInCast = Poe2Live.DecodeActorActionState(BuildActorBuf(0x00401080u, 0x40000001u, 0.858f, 32825), ref track, t0.AddMilliseconds(890), isBossOrUnique: true);
            Assert(recoveryInCast is not null
                && recoveryInCast.Phase == Poe2Live.ActorActionPhase.Recovery
                && MathF.Abs(recoveryInCast.ElapsedMs - 858f) < 1.5f,
                $"Part 1d: expected Recovery @ ~858ms, got {recoveryInCast}");

            var recoveryBoss = castingBoss with { Action = recoveryInCast };
            var recoveryHazards = WorldModel.SynthesizeActionAndVelocityHazards(
                Array.Empty<GroundHazard>(), [recoveryBoss], playerNearBoss, velocityTracker: null, latencyBudgetMs: 120f);
            Assert(recoveryHazards.Count == 0,
                $"Part 1d: Boss Recovery must NOT emit hazard (must allow Whiff Punish), got {recoveryHazards.Count}");

            // 1e. Casting bit clears (0x00401080 -> 0x00401002): brief post-cast Recovery grace then clean Idle
            var postRecovery = Poe2Live.DecodeActorActionState(BuildActorBuf(0x00401002u, 0x40000001u, 0.033f, 32825), ref track, t0.AddMilliseconds(940), isBossOrUnique: true);
            Assert(postRecovery is not null && postRecovery.Phase == Poe2Live.ActorActionPhase.Recovery,
                $"Part 1e: expected post-cast Recovery grace right after 0x0080 clears, got {postRecovery}");
            var postIdle = Poe2Live.DecodeActorActionState(BuildActorBuf(0x00401002u, 0x40000001u, 0.450f, 32825), ref track, t0.AddMilliseconds(1450), isBossOrUnique: true);
            Assert(postIdle is null,
                $"Part 1e: expected Idle (null) after Recovery grace expires, got {postIdle}");

            // 1f. Consecutive cast with new ActionSeq=0x40000007, SkillId=32965 resets immediately to Startup
            var nextCast = Poe2Live.DecodeActorActionState(BuildActorBuf(0x00401080u, 0x40000007u, 0.033f, 32965), ref track, t0.AddMilliseconds(1500), isBossOrUnique: true);
            Assert(nextCast is not null
                && nextCast.Phase == Poe2Live.ActorActionPhase.Startup
                && nextCast.SkillId == 32965
                && MathF.Abs(nextCast.ElapsedMs - 33f) < 1.5f,
                $"Part 1f: consecutive cast must immediately reset to Startup skill_32965 @ 33ms, got {nextCast}");

            // =========================================================================
            // Part 2: Generic Effect Instancing (Metadata/Effects/Effect vs PermanentEffect)
            // =========================================================================
            Assert(Poe2Live.IsDynamicGenericEffectMetadata("Metadata/Effects/Effect"),
                "Part 2: Metadata/Effects/Effect must match IsDynamicGenericEffectMetadata");
            Assert(!Poe2Live.IsDynamicGenericEffectMetadata("Metadata/Effects/PermanentEffect"),
                "Part 2: Metadata/Effects/PermanentEffect must be excluded");

            var permEffect = new Poe2Live.EntityDot(
                Id: 0xC000007Cu, Address: 0, Grid: playerNearBoss, World: default, Category: Poe2Live.EntityCategory.Other,
                Metadata: "Metadata/Effects/PermanentEffect", HpCur: 0, HpMax: 0, Poi: false, Reaction: 0,
                Rarity: Poe2Live.Rarity.NonMonster, Opened: false);
            var closeDynamicEffect = new Poe2Live.EntityDot(
                Id: 0xC0000081u, Address: 0, Grid: playerNearBoss + new NumVec2(3.5f, 1.5f), World: default,
                Category: Poe2Live.EntityCategory.Other, Metadata: "Metadata/Effects/Effect",
                HpCur: 0, HpMax: 0, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.NonMonster, Opened: false);
            var friendlyDynamicEffect = closeDynamicEffect with { Id = 0xC0000090u, Reaction = 1 };

            Assert(!WorldModel.TryClassifyGroundHazard(permEffect, out _, out _),
                "Part 2: PermanentEffect must NEVER classify as GroundHazard");
            Assert(!WorldModel.TryClassifyGroundHazard(closeDynamicEffect, out _, out _),
                "Part 2: standalone Metadata/Effects/Effect must not unconditionally trigger outside Boss context");

            // Outside Boss fight (no Boss entity present): no generic effect hazards synthesized
            var nonBossHazards = WorldModel.SynthesizeActionAndVelocityHazards(
                Array.Empty<GroundHazard>(), [permEffect, closeDynamicEffect, friendlyDynamicEffect], playerNearBoss, velocityTracker: null);
            Assert(nonBossHazards.Count == 0,
                $"Part 2: non-boss fight must not trigger on generic Metadata/Effects/Effect, got {nonBossHazards.Count}");

            // During Boss fight (idle Boss + close-range 0xC0000081 + PermanentEffect + friendly): ONLY 0xC0000081 triggers!
            var idleBoss = castingBoss with { Action = null };
            var bossCloseEffHazards = WorldModel.SynthesizeActionAndVelocityHazards(
                Array.Empty<GroundHazard>(), [idleBoss, permEffect, closeDynamicEffect, friendlyDynamicEffect], playerNearBoss, velocityTracker: null);
            Assert(bossCloseEffHazards.Count == 1
                && bossCloseEffHazards[0].EntityId == 0xC0000081u
                && bossCloseEffHazards[0].Shape == HazardShapeKind.Circle
                && !bossCloseEffHazards[0].IsFromActorAction
                && WorldModel.IsPointInsideHazard(playerNearBoss, bossCloseEffHazards[0], 0f),
                $"Part 2: close-range Metadata/Effects/Effect (0xC0000081) during Boss fight must synthesize Circle hazard excluding PermanentEffect/friendly, got count={bossCloseEffHazards.Count}");

            // Concurrent with Boss cast: effect spawned along Boss->Player ray at 18 cells triggers Cone hazard
            var playerFarther = new NumVec2(100f, 82f); // 22 cells south of boss
            var midRayEffect = new Poe2Live.EntityDot(
                Id: 0xC0000085u, Address: 0, Grid: new NumVec2(100f, 70f), World: default,
                Category: Poe2Live.EntityCategory.Other, Metadata: "Metadata/Effects/Effect",
                HpCur: 0, HpMax: 0, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.NonMonster, Opened: false);
            var bossCastEffHazards = WorldModel.SynthesizeActionAndVelocityHazards(
                Array.Empty<GroundHazard>(), [castingBoss, midRayEffect], playerFarther, velocityTracker: null);
            Assert(bossCastEffHazards.Any(h => h.EntityId == 0xC0000085u && h.Shape == HazardShapeKind.Cone),
                $"Part 2: generic Metadata/Effects/Effect concurrent with Boss cast along Boss->Player ray must synthesize Cone hazard, got [{string.Join(", ", bossCastEffHazards.Select(h => $"{h.EntityId:X}:{h.Shape}"))}]");

            // Fast-moving generic effect via velocityTracker triggers Line hazard
            var velTracker = new POE2Radar.Core.Combat.TargetVelocityTracker();
            velTracker.ObserveOne(0, 0xC0000088u, new NumVec2(100f, 64f));
            velTracker.ObserveOne(100, 0xC0000088u, new NumVec2(100f, 67f)); // 30 cells/s south
            var fastEffect = new Poe2Live.EntityDot(
                Id: 0xC0000088u, Address: 0, Grid: new NumVec2(100f, 67f), World: default,
                Category: Poe2Live.EntityCategory.Other, Metadata: "Metadata/Effects/Effect",
                HpCur: 0, HpMax: 0, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.NonMonster, Opened: false);
            var bossFastEffHazards = WorldModel.SynthesizeActionAndVelocityHazards(
                Array.Empty<GroundHazard>(), [idleBoss, fastEffect], playerNearBoss, velTracker, latencyBudgetMs: 100f);
            Assert(bossFastEffHazards.Any(h => h.EntityId == 0xC0000088u && h.Shape == HazardShapeKind.Line),
                $"Part 2: fast-moving Metadata/Effects/Effect during Boss fight must synthesize Line hazard, got [{string.Join(", ", bossFastEffHazards.Select(h => $"{h.EntityId:X}:{h.Shape}"))}]");

            // =========================================================================
            // Part 3: 8-Direction Dual-Ring Openness Score + SE Corner Alcove Breakout
            // =========================================================================
            // Build a 120x120 arena with walkable interior [16..100] x [16..100], plus a tight SE corner alcove
            // mimicking inc_20261220_165504_671_playerdeath.json (solid walls E & S, narrow pocket at (97, 97)).
            const int mapW = 120, mapH = 120;
            var cornerArena = new byte[mapW * mapH];
            for (int y = 16; y <= 100; y++)
            {
                for (int x = 16; x <= 100; x++)
                    cornerArena[y * mapW + x] = 1;
            }
            var cornerTerrain = new Poe2Live.TerrainData(cornerArena, mapW, mapH);

            var centerPt = new NumVec2(58f, 58f);
            var flatWallPt = new NumVec2(98f, 58f);
            var seCornerPt = new NumVec2(98f, 98f);

            var openCenter = POE2Radar.Core.Combat.TacticalPositioningEngine.ComputeOpenSpaceScore(cornerTerrain, centerPt);
            var openFlatWall = POE2Radar.Core.Combat.TacticalPositioningEngine.ComputeOpenSpaceScore(cornerTerrain, flatWallPt);
            var openSeCorner = POE2Radar.Core.Combat.TacticalPositioningEngine.ComputeOpenSpaceScore(cornerTerrain, seCornerPt);

            Assert(openCenter >= 0.95f && openFlatWall < 0.70f && openSeCorner < 0.42f && openCenter > openFlatWall && openFlatWall > openSeCorner,
                $"Part 3a: ComputeOpenSpaceScore hierarchy violated (center={openCenter:F2}, flatWall={openFlatWall:F2}, seCorner={openSeCorner:F2})");

            var trapped = POE2Radar.Core.Combat.TacticalPositioningEngine.IsCornerTrapped(cornerTerrain, seCornerPt, out var trappedOpen, out var openDir);
            Assert(trapped && trappedOpen < 0.42f && openDir.X < -0.45f && openDir.Y < -0.45f,
                $"Part 3a: SE corner (98,98) must report IsCornerTrapped=true with NW breakout dir, got trapped={trapped} open={trappedOpen:F2} dir=({openDir.X:F2},{openDir.Y:F2})");

            var rangedPolicy = new POE2Radar.Core.Combat.CombatRangePolicy
            {
                EngageRadius = 56f,
                PreferredMinRange = 26f,
                IdealBandMin = 28f,
                IdealBandMax = 44f,
                PreferredMaxRange = 48f,
                ForbidRollIntoMonsters = true,
                MinLandingMonsterClearance = 15f,
                MaxAcceptableLandingEnemies = 0,
                RollOnlyOnEmergencyOrHazard = true,
                KiteHpPct = 52f,
                KiteCooldownMs = 450,
            };
            var evasionPolicy = new POE2Radar.Core.Combat.CombatEvasionPolicy
            {
                Enabled = true,
                BaseHazardMargin = 4.5f,
                MaxHazardMargin = 7.0f,
                PreferWalkOutWhenSafe = true,
                DodgeRollCooldownMs = 550,
                DodgeRollDistance = 9.5f,
                OrbitStrafeEnabled = true,
                OrbitIntervalMs = 3000,
                MonsterDensityPenaltyWeight = 180f,
                WallClearanceWeight = 12f,
            };

            // 3b. When pinned in SE corner (98,98) with Boss blocking WNW at (84, 88),
            // PlanCornerBreakout must trigger an i-frame RollEscape into genuinely open arena space!
            var blockingBoss = new NumVec2(84f, 88f);
            var breakoutPlan = POE2Radar.Core.Combat.TacticalPositioningEngine.PlanCornerBreakout(
                seCornerPt, cornerTerrain, Array.Empty<GroundHazard>(), [blockingBoss], blockingBoss,
                rangedPolicy, evasionPolicy, canDodgeRoll: true);
            var landingOpen = POE2Radar.Core.Combat.TacticalPositioningEngine.ComputeOpenSpaceScore(cornerTerrain, breakoutPlan.TargetGrid);
            Assert(breakoutPlan.Kind == POE2Radar.Core.Combat.PositioningMoveKind.RollEscape
                && breakoutPlan.Reason.StartsWith("corner_breakout_roll", StringComparison.Ordinal)
                && landingOpen >= 0.55f
                && NumVec2.Distance(breakoutPlan.TargetGrid, blockingBoss) >= 5.5f,
                $"Part 3b: PlanCornerBreakout must i-frame roll out of SE corner to open arena (open>=0.55, mobDist>=5.5), got Kind={breakoutPlan.Kind} Target=({breakoutPlan.TargetGrid.X:F1},{breakoutPlan.TargetGrid.Y:F1}) landingOpen={landingOpen:F2} mobDist={NumVec2.Distance(breakoutPlan.TargetGrid, blockingBoss):F1} Reason='{breakoutPlan.Reason}'");

            // 3c. End-to-end StrictCombatSimulator: start pinned in SE corner (97, 97) with SwollenMillerBoss at (80, 84)
            // Player MUST execute Corner Breakout, escape the corner, survive, and kill SwollenMillerBoss!
            var hub = POE2Radar.Overlay.Combat.CombatConfigHub.CreateIsolated(Path.Combine(rootDir, "combat_hub"));
            var profile = POE2Radar.Core.Combat.CombatStrategyProfile
                .CreateBuiltInPresets()
                .First(p => p.Id == "deadeye_ranged_kite");
            profile.Id = "ranged_t72_corner_breakout";
            profile.Range.PreferredMinRange = 22f;
            profile.Range.IdealBandMin = 24f;
            profile.Range.IdealBandMax = 38f;
            profile.Range.PreferredMaxRange = 42f;
            profile.Range.KiteHpPct = 55f;
            profile.Range.KiteCooldownMs = 450;
            profile.Evasion.Enabled = true;
            profile.Evasion.DodgeRollDistance = 9.5f;
            profile.Evasion.DodgeRollCooldownMs = 550;
            profile.Rotation =
            [
                new POE2Radar.Core.Combat.CombatSkillRule
                {
                    Name = "Wand Shot",
                    Key = "RMB",
                    Role = "clear",
                    CooldownMs = 300,
                    MinManaPct = 0f,
                    MaxRange = 44f,
                    HoldMs = 80,
                    Priority = 70,
                },
                new POE2Radar.Core.Combat.CombatSkillRule
                {
                    Name = "Wand Basic",
                    Key = "T",
                    Role = "basic",
                    CooldownMs = 300,
                    MinManaPct = 0f,
                    MaxRange = 42f,
                    HoldMs = 80,
                    Priority = 15,
                },
            ];
            hub.Profiles.Save(profile);
            hub.SetManualProfile(profile.Id, POE2Radar.Core.Combat.CombatConfigMode.ManualLocked);

            var cornerSimCfg = new StrictScenarioConfig(
                Name: "T72_CornerPinnedSwollenMillerBreakout",
                AreaCode: "G1_1",
                AreaHash: 0x7201,
                Seed: 7201,
                GridWidth: mapW,
                GridHeight: mapH,
                Walkable: cornerArena,
                SpawnX: 97f,
                SpawnY: 97f,
                PlayerHpMax: 60,
                PlayerManaStart: 80,
                PlayerManaMax: 80,
                Enemies:
                [
                    new StrictEnemySpec(
                        Id: 7201,
                        Metadata: "Metadata/Monsters/SwollenMiller/SwollenMillerBoss",
                        X: 80f,
                        Y: 84f,
                        HpMax: 420,
                        IsBoss: true,
                        Rarity: Poe2Live.Rarity.Unique,
                        MoveSpeed: 24f,
                        MeleeDamage: 20f,
                        MeleeIntervalMs: 950,
                        BossActions:
                        [
                            new StrictBossActionSpec(
                                TriggerAtMs: 900,
                                SkillName: "skill_32825",
                                ShapeHint: "Cone",
                                StartupMs: 450f,
                                ActiveMs: 300f,
                                RecoveryMs: 450f,
                                Range: 22f,
                                WidthOrRadius: 14f,
                                HalfAngleDeg: 45f,
                                Damage: 27),
                        ]),
                ],
                Hazards: Array.Empty<StrictHazardSpec>(),
                UseProjectileFlight: true,
                DodgeRollMaxDistance: 9.5f,
                DodgeRollCooldownMs: 550,
                SkillBar: new Dictionary<string, SimSkillSlot>(StringComparer.OrdinalIgnoreCase)
                {
                    ["RMB"] = new SimSkillSlot("Wand Shot", ManaCost: 0, CooldownMs: 300, Delivery: SimSkillDelivery.LinearProjectile, ProjectileSpeed: 68f, HitRadius: 2.8f, Range: 44f, Damage: 38),
                    ["T"] = new SimSkillSlot("Wand Basic", ManaCost: 0, CooldownMs: 300, Delivery: SimSkillDelivery.LinearProjectile, ProjectileSpeed: 68f, HitRadius: 2.8f, Range: 42f, Damage: 30),
                },
                BudgetMs: 30_000);

            var sim = new StrictCombatSimulator(cornerSimCfg);
            var svc = new POE2Radar.Overlay.Combat.UnifiedCombatService(hub, sim.Clock);
            var session = new POE2Radar.Overlay.Combat.CombatSessionState(7201, sim.Clock)
            {
                SessionOverrideProfile = profile,
                SessionOverrideSource = POE2Radar.Core.Combat.CombatConfigSource.ManualOverride,
            };
            var arbiter = new InputArbiter(sim.Input, sim.Clock);
            var spec = new POE2Radar.Core.Combat.CombatEngagementSpec(
                Caller: cornerSimCfg.Name,
                IsBossEncounter: true,
                EngageRadius: 54f,
                AllowChase: true,
                DodgeHazards: true,
                AutoResurrect: false,
                TimeoutMs: 30_000);

            var enc = svc.RunEncounterLoop(sim, arbiter, spec, session, dryRun: false, disableAutoFlask: true, ct: CancellationToken.None);
            var metrics = sim.BuildMetrics();
            var finalPlayer = sim.GetSnapshot().PlayerGrid;
            var finalOpenness = POE2Radar.Core.Combat.TacticalPositioningEngine.ComputeOpenSpaceScore(cornerTerrain, finalPlayer);
            var traces = session.SnapshotTraces();
            var usedCornerBreakout = traces.Any(t =>
                t.MovementInitiator is "corner_breakout_roll" or "corner_breakout_walk");

            Assert(usedCornerBreakout,
                $"Part 3c: expected corner_breakout_roll/walk when starting pinned in SE corner (97,97), traces={traces.Count}");
            Assert(!metrics.PlayerDied,
                $"Part 3c: player pinned in SE corner must break out and survive SwollenMillerBoss, died at {metrics.FirstDeathAtMs}ms fatal='{metrics.FirstFatalEvent}' (finalPos=({finalPlayer.X:F1},{finalPlayer.Y:F1}) open={finalOpenness:F2})");
            Assert(metrics.TargetBossKilled || (enc.ConfirmedKilled && enc.Defeated),
                $"Part 3c: SwollenMillerBoss must be killed after Corner Breakout (Outcome={enc.Outcome}, Hits={metrics.HitsDamaged})");
            Assert(finalOpenness >= 0.55f,
                $"Part 3c: player must finish in open arena interior (open>=0.55), got finalPos=({finalPlayer.X:F1},{finalPlayer.Y:F1}) open={finalOpenness:F2}");
        }
        finally
        {
            try { if (Directory.Exists(rootDir)) Directory.Delete(rootDir, recursive: true); } catch { }
        }
    }

    private sealed class T73MockInput : IScriptInput
    {
        public readonly List<(int X, int Y)> MouseMoves = new();
        public readonly List<ushort> TappedKeys = new();
        public readonly List<MouseButton> MouseDowns = new();
        public readonly List<MouseButton> MouseUps = new();
        public readonly List<ushort> KeyDowns = new();
        public readonly List<ushort> KeyUps = new();
        public InputCapabilities Capabilities => InputCapabilities.Foreground(restoreCursor: false);
        public void KeyDown(ushort vk) => KeyDowns.Add(vk);
        public void KeyUp(ushort vk) => KeyUps.Add(vk);
        public void Tap(ushort vk, int holdMs, CancellationToken ct) => TappedKeys.Add(vk);
        public void MouseMove(int screenX, int screenY) => MouseMoves.Add((screenX, screenY));
        public void MouseDown(MouseButton button) => MouseDowns.Add(button);
        public void MouseUp(MouseButton button) => MouseUps.Add(button);
        public void MouseClick(int screenX, int screenY, MouseButton button, int holdMs, CancellationToken ct)
        {
            MouseMoves.Add((screenX, screenY));
            MouseDowns.Add(button);
            MouseUps.Add(button);
        }
        public void ReleaseAll() { }
    }

    private sealed class T73DynamicRuntime : IScriptRuntime
    {
        private readonly Func<ScriptGameSnapshot> _snapshotFactory;
        public T73DynamicRuntime(Func<ScriptGameSnapshot> snapshotFactory, IScriptInput input, IClock clock)
        {
            _snapshotFactory = snapshotFactory;
            Input = input;
            Clock = clock;
        }
        public ScriptGameSnapshot GetSnapshot() => _snapshotFactory();
        public IScriptInput Input { get; }
        public IClock Clock { get; }
        public bool AutoRulesEnabled { get; set; }
        public List<(int X, int Y)>? LastHighlightPath { get; private set; }
        public (int X, int Y)? LastLookahead { get; private set; }
        public int TerrainRefreshRequests { get; private set; }
        public Action? OnTerrainRefreshRequested { get; set; }
        public void SetScriptPathHighlight(List<(int X, int Y)>? path, string? label) => LastHighlightPath = path;
        public void SetScriptLookahead((int X, int Y)? lookahead) => LastLookahead = lookahead;
        public string? ClipboardText { get; set; }
        public void ClearClipboard() => ClipboardText = null;
        public string? ReadClipboardText() => ClipboardText;
        public void SetClipboardText(string text) => ClipboardText = text;
        public void RequestTerrainRefresh()
        {
            TerrainRefreshRequests++;
            OnTerrainRefreshRequested?.Invoke();
        }
    }

    /// <summary>
    /// Test 73: Live-derived behavioral tests for:
    /// 1) Checkpoint EntityCategory.Other Keepout Filter &amp; inflated screen hitbox deflection.
    /// 2) Supervisory Modal Guard (explicit UiRoot Checkpoint/Waypoint/Pause detection excluding death screen,
    ///    closed-loop Esc dismissal, zero blind Esc) + Zero-Displacement Watchdog near interactables.
    /// 3) Per-SkillId Frame Data (4415/5095/37510 + EMA), tightened Dead-Time TTC RollEscape threshold,
    ///    Roll-In-Flight duplicate hazard_walk suppression, and 20ms-sliced preemptible movement holds.
    /// 4) 3D Centroid Torso Projection (ModelBounds + fallback), AimMode classification (HoverEntityLock /
    ///    BallisticLead / GroundAoE), stationary-Boss zero-lead attenuation, and Closed-Loop Visual Servoing.
    /// </summary>
    private static void Test73_ModalGuardPreemptiveEvasionAndServoedBossLock()
    {
        var rootDir = Path.Combine(Path.GetTempPath(), $"poe2_modal_servo_t73_{Guid.NewGuid():N}");
        Directory.CreateDirectory(rootDir);
        try
        {
            // =========================================================================
            // Part 1: Checkpoint EntityCategory.Other Keepout Filter & Screen Deflection
            // =========================================================================
            var liveCheckpoint = new Poe2Live.EntityDot(
                Id: 14, Address: 0x1001, Grid: new NumVec2(100f, 60f), World: new Vector3 { X = 100f * Poe2.WorldToGridRatio, Y = 60f * Poe2.WorldToGridRatio, Z = 0f },
                Category: Poe2Live.EntityCategory.Other, Metadata: "Metadata/MiscellaneousObjects/Checkpoint",
                HpCur: 0, HpMax: 0, Poi: true, Reaction: 0, Rarity: Poe2Live.Rarity.NonMonster, Opened: false,
                IsBoss: false, IsTargetable: true);
            Assert(POE2Radar.Overlay.Modules.NavigatorService.IsAccidentalInteractRisk(liveCheckpoint),
                "Part 1: EntityCategory.Other Metadata/MiscellaneousObjects/Checkpoint must be flagged by IsAccidentalInteractRisk");

            // Build a simple orthographic-like camera matrix projecting player (90,60) -> center (960,540) and checkpoint (100,60) -> (1152,540)
            static float[] BuildTestCamera(float centerGridX, float centerGridY)
            {
                float wx = centerGridX * Poe2.WorldToGridRatio;
                float wy = centerGridY * Poe2.WorldToGridRatio;
                const float scale = 0.0018f;
                return
                [
                    scale, 0f, 0f, 0f,
                    0f, scale, 0f, 0f,
                    0f, -scale * 0.65f, 0f, 0f,
                    -wx * scale, -wy * scale, 0f, 1f,
                ];
            }

            var cam = BuildTestCamera(90f, 60f);
            var cpProj = POE2Radar.Core.Geometry.CameraProjection.GridToScreen(100f, 60f, 0f, cam, 0, 0, 1920, 1080);
            var cpSnap = new ScriptGameSnapshot(
                InGame: true, IsFocused: true, AreaCode: "G1_1", AreaLevel: 2, AreaHash: 0x7301, MapVisible: false,
                PlayerGrid: new NumVec2(90f, 60f), PlayerWorld: new Vector3 { X = 90f * Poe2.WorldToGridRatio, Y = 60f * Poe2.WorldToGridRatio, Z = 0f },
                PlayerName: "TestWitch", PlayerLevel: 2, Vitals: new Poe2Live.Vitals(54, 54, 68, 68, 0, 0),
                Entities: [liveCheckpoint], Landmarks: Array.Empty<Poe2Live.Landmark>(),
                Terrain: new Poe2Live.TerrainData(Act1CombatBenchmark.CreateOpenArena(160, 160), 160, 160),
                ExploredCount: 100, IsCellExplored: static (_, _) => true,
                CameraMatrix: cam, WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080);
            var (safeX, safeY) = POE2Radar.Overlay.Modules.NavigatorService.ComputeSafeScreenPoint(cpSnap, 100f, 60f);
            var deflectDistPx = MathF.Sqrt((safeX - cpProj.ScreenX) * (safeX - cpProj.ScreenX) + (safeY - cpProj.ScreenY) * (safeY - cpProj.ScreenY));
            Assert(deflectDistPx >= 75f,
                $"Part 1: ComputeSafeScreenPoint must deflect LMB click away from Category.Other Checkpoint inflated hitbox (>=75px), got deflect={deflectDistPx:F1}px safe=({safeX},{safeY}) cp=({cpProj.ScreenX},{cpProj.ScreenY})");

            // =========================================================================
            // Part 2: Modal Classifier (Excluding Death Screen) + Supervisory Modal Guard + Watchdog
            // =========================================================================
            var cpModal = Poe2Live.ClassifyModalOverlayCandidate("checkpoint_travel_panel", ["傳送到記憶點", "選擇目的地"], 31);
            Assert(cpModal.IsOpen && cpModal.Kind == "Checkpoint",
                $"Part 2a: Checkpoint modal must classify as Open/Checkpoint, got {cpModal}");

            var deathScreen = Poe2Live.ClassifyModalOverlayCandidate("death_screen", ["You have died", "Resurrect at Checkpoint"], 42);
            var deathZh = Poe2Live.ClassifyModalOverlayCandidate("", ["你已死亡", "在記錄點重生"], 42);
            var hud = Poe2Live.ClassifyModalOverlayCandidate("HUD", ["Checkpoint"], 103);
            Assert(!deathScreen.IsOpen && !deathZh.IsOpen && !hud.IsOpen,
                $"Part 2a: Death screen and HUD must NEVER misclassify as blocking modals (death={deathScreen.IsOpen}, deathZh={deathZh.IsOpen}, hud={hud.IsOpen})");

            var hub = POE2Radar.Overlay.Combat.CombatConfigHub.CreateIsolated(Path.Combine(rootDir, "hub"));
            var profile = POE2Radar.Core.Combat.CombatStrategyProfile.CreateBuiltInPresets().First(p => p.Id == "witch_minion_safe");
            profile.Id = "t73_witch";
            profile.Rotation =
            [
                new POE2Radar.Core.Combat.CombatSkillRule
                {
                    Name = "Minion Command / Dot",
                    Key = "RMB",
                    Role = "clear",
                    SkillCategory = "MinionCommand",
                    CooldownMs = 250,
                    MinManaPct = 0f,
                    MaxRange = 46f,
                    HoldMs = 75,
                    Priority = 70,
                },
            ];
            hub.Profiles.Save(profile);
            hub.SetManualProfile(profile.Id, POE2Radar.Core.Combat.CombatConfigMode.ManualLocked);

            var vClock = new VirtualClock();
            var mockInput = new T73MockInput();
            var world = new WorldModel(vClock);
            var svc = new POE2Radar.Overlay.Combat.UnifiedCombatService(hub, vClock);
            var session = new POE2Radar.Overlay.Combat.CombatSessionState(7301, vClock)
            {
                SessionOverrideProfile = profile,
                SessionOverrideSource = POE2Radar.Core.Combat.CombatConfigSource.ManualOverride,
            };
            var arbiter = new InputArbiter(mockInput, vClock);
            var boss = new Poe2Live.EntityDot(
                Id: 50, Address: 0x5050, Grid: new NumVec2(124f, 60f),
                World: new Vector3 { X = 124f * Poe2.WorldToGridRatio, Y = 60f * Poe2.WorldToGridRatio, Z = 0f },
                Category: Poe2Live.EntityCategory.Monster,
                Metadata: "Metadata/Monsters/SwollenMiller/SwollenMillerBoss@1",
                HpCur: 400, HpMax: 500, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.Unique, Opened: false,
                IsBoss: true, IsTargetable: true, ModelHeightWorld: 120f);

            var modalOpenSnap = cpSnap with
            {
                Entities = [liveCheckpoint, boss],
                ModalOverlay = cpModal,
                CapturedAtUtc = vClock.UtcNow,
            };
            var runtime = new T73DynamicRuntime(() => modalOpenSnap, mockInput, vClock);
            var spec = new POE2Radar.Core.Combat.CombatEngagementSpec(
                Caller: "T73_ModalGuard", IsBossEncounter: true, EngageRadius: 56f, AllowChase: true, DodgeHazards: true);

            world.Update(new WorldFrameInput(true, new AreaIdentity("G1_1", 0x7301), 2, modalOpenSnap.PlayerGrid, modalOpenSnap.Vitals, modalOpenSnap.Entities, modalOpenSnap.Landmarks, modalOpenSnap.Terrain, null, null, null));
            var tModal = svc.EvaluateSingleTick(modalOpenSnap, world, arbiter, spec, session, runtime, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(tModal.Trace.ChosenKey == "Esc"
                && tModal.Trace.MovementInitiator == "modal_dismiss"
                && mockInput.TappedKeys.Contains((ushort)0x1B)
                && session.ModalDismissCount == 1,
                $"Part 2b: Open Checkpoint modal must dispatch Esc via Bucket 0 modal_dismiss, got key={tModal.Trace.ChosenKey} init={tModal.Trace.MovementInitiator} count={session.ModalDismissCount}");

            // Once modal closes, MUST NOT send blind Esc — must resume normal combat!
            vClock.Advance(TimeSpan.FromMilliseconds(300));
            mockInput.TappedKeys.Clear();
            var modalClosedSnap = modalOpenSnap with { ModalOverlay = Poe2Live.ModalOverlayInfo.Closed, CapturedAtUtc = vClock.UtcNow };
            var runtimeClosed = new T73DynamicRuntime(() => modalClosedSnap, mockInput, vClock);
            var tResumed = svc.EvaluateSingleTick(modalClosedSnap, world, arbiter, spec, session, runtimeClosed, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(tResumed.Trace.ChosenKey != "Esc" && !mockInput.TappedKeys.Contains((ushort)0x1B),
                $"Part 2b: Closed modal must NEVER fire blind Esc, got key={tResumed.Trace.ChosenKey} reason={tResumed.Trace.ChosenReason}");

            // Zero-Displacement Watchdog: 2 unobstructed moves near Checkpoint with 0 displacement over >=280ms -> fires 1 Esc
            var wdSession = new POE2Radar.Overlay.Combat.CombatSessionState(7302, vClock)
            {
                SessionOverrideProfile = profile,
                SessionOverrideSource = POE2Radar.Core.Combat.CombatConfigSource.ManualOverride,
            };
            var closeBoss = boss with { Grid = new NumVec2(106f, 60f), World = new Vector3 { X = 106f * Poe2.WorldToGridRatio, Y = 60f * Poe2.WorldToGridRatio, Z = 0f } };
            var wdSnap = modalClosedSnap with { Entities = [liveCheckpoint, closeBoss], CapturedAtUtc = vClock.UtcNow };
            var wdRuntime = new T73DynamicRuntime(() => wdSnap, mockInput, vClock);
            world.Update(new WorldFrameInput(true, new AreaIdentity("G1_1", 0x7301), 2, wdSnap.PlayerGrid, wdSnap.Vitals, wdSnap.Entities, wdSnap.Landmarks, wdSnap.Terrain, null, null, null));
            mockInput.TappedKeys.Clear();
            svc.EvaluateSingleTick(wdSnap, world, arbiter, spec, wdSession, wdRuntime, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            vClock.Advance(TimeSpan.FromMilliseconds(500));
            wdSnap = wdSnap with { CapturedAtUtc = vClock.UtcNow };
            svc.EvaluateSingleTick(wdSnap, world, arbiter, spec, wdSession, wdRuntime, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            vClock.Advance(TimeSpan.FromMilliseconds(320));
            wdSnap = wdSnap with { CapturedAtUtc = vClock.UtcNow };
            var tWatchdog = svc.EvaluateSingleTick(wdSnap, world, arbiter, spec, wdSession, wdRuntime, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(tWatchdog.Trace.ChosenKey == "Esc" && tWatchdog.Trace.MovementInitiator == "modal_watchdog" && wdSession.ModalWatchdogTriggers == 1,
                $"Part 2c: Zero-displacement watchdog near Checkpoint must fire bounded Esc, got key={tWatchdog.Trace.ChosenKey} init={tWatchdog.Trace.MovementInitiator} triggers={wdSession.ModalWatchdogTriggers}");

            // =========================================================================
            // Part 3: Per-SkillId Frame Data, Dead-Time TTC, Roll-In-Flight Dedup & Preemptible Move
            // =========================================================================
            var fp4415 = Poe2Live.ResolveSkillFrameProfile(4415);
            var fp37510 = Poe2Live.ResolveSkillFrameProfile(37510);
            var fpLearned = Poe2Live.ResolveSkillFrameProfile(99999, learnedTotalMs: 1600f);
            Assert(fp4415.StartupMs == 320f && fp37510.StartupMs == 400f && fp37510.ActiveMs == 460f
                && fpLearned.StartupMs >= 450f && fpLearned.ActiveMs >= 350f,
                $"Part 3a: SkillFrameProfile mismatch (4415={fp4415}, 37510={fp37510}, learned={fpLearned})");

            // Dead-Time TTC: 420ms TTC with 180ms walk exit must now choose RollEscape (was WalkKite under old 360ms threshold)
            var ttcHaz = new GroundHazard(8801, "Metadata/Effects/Effect", "BossEffect", new NumVec2(90f, 60f), 9.5f, 3.8f, 0f, TimeToImpactMs: 420f);
            var ttcPlan = POE2Radar.Core.Combat.TacticalPositioningEngine.PlanHazardEscape(
                new NumVec2(90f, 60f), cpSnap.Terrain, [ttcHaz], ttcHaz, [boss.Grid],
                profile.Range, profile.Evasion, canDodgeRoll: true);
            Assert(ttcPlan.Kind == POE2Radar.Core.Combat.PositioningMoveKind.RollEscape,
                $"Part 3b: Tightened Dead-Time TTC (420ms) must trigger RollEscape, got {ttcPlan.Kind} ({ttcPlan.Reason})");

            // Roll-In-Flight Dedup: follow-up tick 100ms after hazard_roll on SAME hazard must NOT dispatch hazard_walk!
            var dedupSession = new POE2Radar.Overlay.Combat.CombatSessionState(7303, vClock)
            {
                SessionOverrideProfile = profile,
                SessionOverrideSource = POE2Radar.Core.Combat.CombatConfigSource.ManualOverride,
            };
            var bossEff = new Poe2Live.EntityDot(
                Id: 0xC0000088u, Address: 0x8888, Grid: new NumVec2(92f, 60f), World: default,
                Category: Poe2Live.EntityCategory.Other, Metadata: "Metadata/Effects/Effect",
                HpCur: 0, HpMax: 0, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.NonMonster, Opened: false);
            var closeBossForEff = boss with { Grid = new NumVec2(108f, 60f), World = new Vector3 { X = 108f * Poe2.WorldToGridRatio, Y = 60f * Poe2.WorldToGridRatio, Z = 0f } };
            var hazSnap = modalClosedSnap with { Entities = [closeBossForEff, bossEff], CapturedAtUtc = vClock.UtcNow };
            var hazRuntime = new T73DynamicRuntime(() => hazSnap, mockInput, vClock);
            world.Update(new WorldFrameInput(true, new AreaIdentity("G1_1", 0x7301), 2, hazSnap.PlayerGrid, hazSnap.Vitals, hazSnap.Entities, hazSnap.Landmarks, hazSnap.Terrain, null, null, null));
            var tRoll = svc.EvaluateSingleTick(hazSnap, world, arbiter, spec, dedupSession, hazRuntime, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(tRoll.Trace.MovementInitiator == "hazard_roll",
                $"Part 3c: First tick on close BossEffect must fire hazard_roll, got {tRoll.Trace.MovementInitiator}");
            vClock.Advance(TimeSpan.FromMilliseconds(100));
            hazSnap = hazSnap with { CapturedAtUtc = vClock.UtcNow };
            var tDedup = svc.EvaluateSingleTick(hazSnap, world, arbiter, spec, dedupSession, hazRuntime, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(tDedup.Trace.MovementInitiator != "hazard_walk" && dedupSession.RollInFlightDedupSkips >= 1,
                $"Part 3c: 100ms post-roll tick on same hazard must suppress duplicate hazard_walk, got init={tDedup.Trace.MovementInitiator} skips={dedupSession.RollInFlightDedupSkips}");

            // Preemptible Live Move Hold: inject urgent Boss Startup hazard during a 185ms kite_walk -> must preempt early!
            var preemptSession = new POE2Radar.Overlay.Combat.CombatSessionState(7304, vClock)
            {
                SessionOverrideProfile = profile,
                SessionOverrideSource = POE2Radar.Core.Combat.CombatConfigSource.ManualOverride,
            };
            var preemptInput = new T73MockInput();
            var preemptArbiter = new InputArbiter(preemptInput, vClock);
            int pollCount = 0;
            var kiteBoss = boss with { Grid = new NumVec2(109f, 60f), World = new Vector3 { X = 109f * Poe2.WorldToGridRatio, Y = 60f * Poe2.WorldToGridRatio, Z = 0f } };
            var castingBossAction = new Poe2Live.EntityActionState("skill_4415", 4415, Poe2Live.ActorActionPhase.Startup, 33f, 320f, 260f, 510f, ShapeHint: "Cone", Range: 24f, WidthOrRadius: 14f, HalfAngleDeg: 45f);
            var preemptSnapBase = modalClosedSnap with { Entities = [kiteBoss], CapturedAtUtc = vClock.UtcNow };
            var preemptRuntime = new T73DynamicRuntime(() =>
            {
                pollCount++;
                return pollCount >= 2
                    ? preemptSnapBase with { Entities = [kiteBoss with { Action = castingBossAction }], CapturedAtUtc = vClock.UtcNow }
                    : preemptSnapBase;
            }, preemptInput, vClock);
            world.Update(new WorldFrameInput(true, new AreaIdentity("G1_1", 0x7301), 2, preemptSnapBase.PlayerGrid, preemptSnapBase.Vitals, preemptSnapBase.Entities, preemptSnapBase.Landmarks, preemptSnapBase.Terrain, null, null, null));
            var tPreempt = svc.EvaluateSingleTick(preemptSnapBase, world, preemptArbiter, spec, preemptSession, preemptRuntime, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(preemptSession.PreemptedMovesCount >= 1
                && preemptInput.MouseDowns.Contains(MouseButton.Left)
                && preemptInput.MouseUps.Contains(MouseButton.Left)
                && tPreempt.SuggestedSleepMs <= 20,
                $"Part 3d: Preemptible move hold must abort on Boss Startup and release LMB cleanly (preempted={preemptSession.PreemptedMovesCount}, sleep={tPreempt.SuggestedSleepMs}, init={tPreempt.Trace.MovementInitiator}, polls={pollCount}, reason={tPreempt.Trace.ChosenReason})");

            // =========================================================================
            // Part 4: 3D Centroid Projection, AimMode Split, Stationary Zero-Lead & Visual Servoing
            // =========================================================================
            Assert(MathF.Abs(boss.TorsoZOffsetWorld - 120f * 0.52f) < 0.1f,
                $"Part 4a: EntityDot.TorsoZOffsetWorld must use ModelHeightWorld * 0.52 (62.4), got {boss.TorsoZOffsetWorld:F2}");
            var zHover = POE2Radar.Overlay.Combat.UnifiedCombatService.ComputeAimWorldZ(boss, POE2Radar.Core.Combat.SkillAimMode.HoverEntityLock, 0f);
            var zBallistic = POE2Radar.Overlay.Combat.UnifiedCombatService.ComputeAimWorldZ(boss, POE2Radar.Core.Combat.SkillAimMode.BallisticLead, 0f);
            var zAoE = POE2Radar.Overlay.Combat.UnifiedCombatService.ComputeAimWorldZ(boss, POE2Radar.Core.Combat.SkillAimMode.GroundAoE, 0f);
            Assert(zHover > zBallistic && zBallistic > zAoE && zAoE == 0f,
                $"Part 4a: AimWorldZ ordering violated (hover={zHover:F1}, ballistic={zBallistic:F1}, aoe={zAoE:F1})");

            var hoverSlot = new POE2Radar.Core.Combat.VerifiedSkillSlot(profile.Rotation[0], POE2Radar.Core.Combat.SkillBindingState.Confirmed, "ok", 46f, 0f, false, false, false, POE2Radar.Core.Combat.SkillDeliveryKind.InstantPoint);
            var projSlot = new POE2Radar.Core.Combat.VerifiedSkillSlot(new POE2Radar.Core.Combat.CombatSkillRule { Name = "Lightning Arrow", Key = "RMB", Role = "clear" }, POE2Radar.Core.Combat.SkillBindingState.Confirmed, "ok", 46f, 70f, true, false, false, POE2Radar.Core.Combat.SkillDeliveryKind.LinearProjectile);
            var aoeSlot = new POE2Radar.Core.Combat.VerifiedSkillSlot(new POE2Radar.Core.Combat.CombatSkillRule { Name = "Frost Bomb", Key = "W", Role = "combo" }, POE2Radar.Core.Combat.SkillBindingState.Confirmed, "ok", 46f, 0f, false, true, false, POE2Radar.Core.Combat.SkillDeliveryKind.GroundAoE);
            Assert(POE2Radar.Overlay.Combat.UnifiedCombatService.ResolveSkillAimMode(hoverSlot) == POE2Radar.Core.Combat.SkillAimMode.HoverEntityLock
                && POE2Radar.Overlay.Combat.UnifiedCombatService.ResolveSkillAimMode(projSlot) == POE2Radar.Core.Combat.SkillAimMode.BallisticLead
                && POE2Radar.Overlay.Combat.UnifiedCombatService.ResolveSkillAimMode(aoeSlot) == POE2Radar.Core.Combat.SkillAimMode.GroundAoE,
                "Part 4b: ResolveSkillAimMode must classify MinionCommand->HoverEntityLock, LinearProjectile->BallisticLead, GroundAoE->GroundAoE");

            var vel = new POE2Radar.Core.Combat.TargetVelocityTracker();
            vel.ObserveOne(0, boss.Id, new NumVec2(120f, 60f));
            vel.ObserveOne(100, boss.Id, new NumVec2(120f, 63f)); // 30 cells/s south
            var (aimHover, leadHover, _) = vel.ComputeModeAwareAimPoint(POE2Radar.Core.Combat.SkillAimMode.HoverEntityLock, new NumVec2(90f, 60f), boss.Id, new NumVec2(120f, 63f), 70f, 100, cpSnap.Terrain, isTargetStationaryAction: false, snapshotAgeSec: 0f);
            var (aimBallistic, leadBallistic, _) = vel.ComputeModeAwareAimPoint(POE2Radar.Core.Combat.SkillAimMode.BallisticLead, new NumVec2(90f, 60f), boss.Id, new NumVec2(120f, 63f), 70f, 100, cpSnap.Terrain, isTargetStationaryAction: false, snapshotAgeSec: 0f);
            var (aimStationary, leadStationary, _) = vel.ComputeModeAwareAimPoint(POE2Radar.Core.Combat.SkillAimMode.BallisticLead, new NumVec2(90f, 60f), boss.Id, new NumVec2(120f, 63f), 70f, 100, cpSnap.Terrain, isTargetStationaryAction: true, snapshotAgeSec: 0f);
            Assert(leadHover == 0f && NumVec2.Distance(aimHover, new NumVec2(120f, 63f)) < 0.01f
                && leadBallistic > 0.25f && aimBallistic.Y > 70f
                && leadStationary == 0f && NumVec2.Distance(aimStationary, new NumVec2(120f, 63f)) < 0.01f,
                $"Part 4c: Mode-aware aiming failed (hover={aimHover}, leadH={leadHover:F2}; ballistic={aimBallistic}, leadB={leadBallistic:F2}; stationary={aimStationary}, leadS={leadStationary:F2})");

            // Closed-Loop Visual Servoing: moving Boss during an 80ms cast hold must trigger continuous MouseMove servo updates!
            var servoSession = new POE2Radar.Overlay.Combat.CombatSessionState(7305, vClock)
            {
                SessionOverrideProfile = profile,
                SessionOverrideSource = POE2Radar.Core.Combat.CombatConfigSource.ManualOverride,
            };
            var servoInput = new T73MockInput();
            var servoArbiter = new InputArbiter(servoInput, vClock);
            int servoPolls = 0;
            var servoSnapBase = modalClosedSnap with { Entities = [boss], CapturedAtUtc = vClock.UtcNow };
            var servoRuntime = new T73DynamicRuntime(() =>
            {
                var step = ++servoPolls;
                var movedBoss = boss with
                {
                    Grid = new NumVec2(124f, 60f + step * 3.5f),
                    World = new Vector3 { X = 124f * Poe2.WorldToGridRatio, Y = (60f + step * 3.5f) * Poe2.WorldToGridRatio, Z = 0f },
                };
                return servoSnapBase with { Entities = [movedBoss], CapturedAtUtc = DateTime.UtcNow };
            }, servoInput, vClock);
            world.Update(new WorldFrameInput(true, new AreaIdentity("G1_1", 0x7301), 2, servoSnapBase.PlayerGrid, servoSnapBase.Vitals, servoSnapBase.Entities, servoSnapBase.Landmarks, servoSnapBase.Terrain, null, null, null));
            var tServo = svc.EvaluateSingleTick(servoSnapBase, world, servoArbiter, spec, servoSession, servoRuntime, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(tServo.CastAccepted
                && servoSession.ServoAimAdjustments >= 2
                && servoInput.MouseMoves.Count >= 3
                && servoInput.MouseDowns.Contains(MouseButton.Right)
                && servoInput.MouseUps.Contains(MouseButton.Right),
                $"Part 4d: Closed-loop visual servoing must track moving Boss during cast hold (accepted={tServo.CastAccepted}, servoAdj={servoSession.ServoAimAdjustments}, moves={servoInput.MouseMoves.Count})");
        }
        finally
        {
            try { if (Directory.Exists(rootDir)) Directory.Delete(rootDir, recursive: true); } catch { }
        }
    }

    /// <summary>
    /// Test 74: Live-derived behavioral tests from inc_20261221_001351_460_playerdeath.json:
    /// 1) Long-range fan shockwave (skill_36057/3559/35554) 2D Sector SDF Cone detection + tangential sidestep escape.
    /// 2) Swept-Segment CCD + Hard Danger Mask forbidding rolls that pass underneath/through the Boss exclusion zone.
    /// 3) BossEffect IFF false-alarm suppression (idle Boss distant ambient effect ignored) + Control Effort (exitMs<=80ms -> WalkKite).
    /// 4) Minimum-Intervention roll budgeting & Deadband/Hysteresis (no emergency_roll_kite at dist=25, no corner_breakout_roll at dist=47).
    /// </summary>
    private static void Test74_ConeShockwaveSdfSweptCcdAndMinimumInterventionDps()
    {
        var rootDir = Path.Combine(Path.GetTempPath(), $"poe2_min_interv_t74_{Guid.NewGuid():N}");
        Directory.CreateDirectory(rootDir);
        try
        {
            var openTerrain = new Poe2Live.TerrainData(Act1CombatBenchmark.CreateOpenArena(160, 160), 160, 160);
            var profile = POE2Radar.Core.Combat.CombatStrategyProfile.CreateBuiltInPresets().First(p => p.Id == "witch_minion_safe");

            // =========================================================================
            // Part 1: Fan Shockwave 2D Sector SDF (Cone) & Tangential Sidestep Escape
            // =========================================================================
            var p36057 = Poe2Live.ResolveSkillFrameProfile(36057);
            var p3559 = Poe2Live.ResolveSkillFrameProfile(3559);
            var p35554 = Poe2Live.ResolveSkillFrameProfile(35554);
            Assert(p36057.ShapeHint == "Cone" && p36057.Range >= 36f && p36057.HalfAngleDeg >= 45f
                && p3559.ShapeHint == "Cone" && p3559.Range >= 36f
                && p35554.ShapeHint == "Cone" && p35554.Range >= 36f,
                $"Part 1a: Live shockwave SkillIds must map to long-range Cone profiles (36057={p36057}, 3559={p3559}, 35554={p35554})");

            var shockwaveAct = new Poe2Live.EntityActionState(
                "skill_36057", 36057, Poe2Live.ActorActionPhase.Startup,
                ElapsedMs: 66f, StartupMs: p36057.StartupMs, ActiveMs: p36057.ActiveMs, RecoveryMs: p36057.RecoveryMs,
                DestinationGrid: null, ShapeHint: p36057.ShapeHint, Range: p36057.Range,
                WidthOrRadius: p36057.WidthOrRadius, HalfAngleDeg: p36057.HalfAngleDeg);
            var bossAt100 = new Poe2Live.EntityDot(
                Id: 50, Address: 0x5050, Grid: new NumVec2(100f, 60f), World: default,
                Category: Poe2Live.EntityCategory.Monster,
                Metadata: "Metadata/Monsters/SwollenMiller/SwollenMillerBoss@1",
                HpCur: 400, HpMax: 500, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.Unique, Opened: false,
                IsBoss: true, IsTargetable: true, Rotation: float.NaN, Action: shockwaveAct);
            var playerAt26 = new NumVec2(126f, 60f); // 26 cells east of Boss: outside old 22-cell cone, inside 38-cell shockwave!

            var coneHazards = WorldModel.SynthesizeActionAndVelocityHazards(
                Array.Empty<GroundHazard>(), [bossAt100], playerAt26, velocityTracker: null, latencyBudgetMs: 120f);
            Assert(coneHazards.Count == 1
                && coneHazards[0].Shape == HazardShapeKind.Cone
                && coneHazards[0].Direction.X > 0.95f
                && WorldModel.IsPointInsideHazard(playerAt26, coneHazards[0], 0f),
                $"Part 1b: skill_36057 at 26 cells must synthesize player-aimed Cone covering player, got count={coneHazards.Count}");

            var conePlan = POE2Radar.Core.Combat.TacticalPositioningEngine.PlanHazardEscape(
                playerAt26, openTerrain, coneHazards, coneHazards[0], [bossAt100.Grid],
                profile.Range, profile.Evasion, canDodgeRoll: true);
            var coneEscapeDir = NumVec2.Normalize(conePlan.TargetGrid - playerAt26);
            var radialAlign = MathF.Abs(NumVec2.Dot(coneEscapeDir, coneHazards[0].Direction));
            Assert(conePlan.Kind == POE2Radar.Core.Combat.PositioningMoveKind.RollEscape
                && radialAlign < 0.45f,
                $"Part 1c: Cone shockwave escape must sidestep tangentially (|dot|<0.45), NOT retreat radially (kind={conePlan.Kind}, align={radialAlign:F2}, target={conePlan.TargetGrid})");

            // =========================================================================
            // Part 2: Swept-Segment CCD + Hard Danger Mask (Never Roll Under Boss!)
            // =========================================================================
            // Build arena where West is walled off behind player at (90,60), Boss stands East at (100,60),
            // and a hazard sits behind/on player at (86,60): a naive 22-cell endpoint planner would pick (112,60)
            // directly PAST the Boss, making an 8-cell roll plunge straight into Boss feet at (98,60)!
            var ccdCells = Act1CombatBenchmark.CreateOpenArena(160, 160);
            for (int y = 0; y < 160; y++)
                for (int x = 0; x <= 84; x++)
                    ccdCells[y * 160 + x] = 0;
            var ccdTerrain = new Poe2Live.TerrainData(ccdCells, 160, 160);
            var playerAt90 = new NumVec2(90f, 60f);
            var bossEast = new NumVec2(100f, 60f);
            var westHazard = new GroundHazard(7401, "Metadata/Effects/Slam", "Slam", new NumVec2(86f, 60f), 8.5f, 4.0f, 4f, TimeToImpactMs: 250f);

            var ccdPlan = POE2Radar.Core.Combat.TacticalPositioningEngine.PlanHazardEscape(
                playerAt90, ccdTerrain, [westHazard], westHazard, [bossEast],
                profile.Range, profile.Evasion, canDodgeRoll: true);
            var ccdDir = NumVec2.Normalize(ccdPlan.TargetGrid - playerAt90);
            var rollEnd = playerAt90 + ccdDir * MathF.Min(profile.Evasion.DodgeRollDistance, NumVec2.Distance(playerAt90, ccdPlan.TargetGrid));
            var sweptBossClear = POE2Radar.Core.Combat.TacticalPositioningEngine.ComputeSweptMinMonsterDist(playerAt90, rollEnd, [bossEast]);
            Assert(ccdPlan.Kind is POE2Radar.Core.Combat.PositioningMoveKind.RollEscape or POE2Radar.Core.Combat.PositioningMoveKind.WalkKite
                && sweptBossClear >= 7.5f
                && NumVec2.Dot(ccdDir, new NumVec2(1f, 0f)) < 0.55f,
                $"Part 2: Swept-Segment CCD must forbid rolling through Boss at (100,60) (kind={ccdPlan.Kind}, sweptMinMob={sweptBossClear:F1}, dir={ccdDir}, target={ccdPlan.TargetGrid})");

            // =========================================================================
            // Part 3: BossEffect IFF False-Alarm Suppression + Control Effort (exitMs<=80ms)
            // =========================================================================
            var idleBossFar = bossAt100 with { Action = null, Grid = new NumVec2(138f, 60f) }; // 38 cells from player at (100,60)
            var playerAt100 = new NumVec2(100f, 60f);
            var phantomEffect = new Poe2Live.EntityDot(
                Id: 0xC00000A1u, Address: 0, Grid: new NumVec2(110f, 60f), World: default, // dp=10, db=28, idle Boss -> friendly/ambient noise!
                Category: Poe2Live.EntityCategory.Other, Metadata: "Metadata/Effects/Effect",
                HpCur: 0, HpMax: 0, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.NonMonster, Opened: false);
            var iffHazards = WorldModel.SynthesizeActionAndVelocityHazards(
                Array.Empty<GroundHazard>(), [idleBossFar, phantomEffect], playerAt100, velocityTracker: null);
            Assert(iffHazards.Count == 0,
                $"Part 3a: Idle Boss distant Metadata/Effects/Effect (dp=10, db=28) must be rejected by IFF gate, got {iffHazards.Count}");

            // Edge-graze hazard: radius=9.5, center at (109.5, 60) -> player at (100, 60) has clearance=0, exitDist=2.5 cells -> exitMs=96ms?
            // Put center at (111.3, 60): clearance=+1.8 (inside margin 3.2), exitDist=2.5-1.8=0.7 cells -> exitMs=27ms, ttc=160ms -> MUST WalkKite, NOT RollEscape!
            var grazeHaz = new GroundHazard(7402, "Metadata/Effects/Effect", "BossEffect", new NumVec2(111.3f, 60f), 9.5f, 3.8f, 11.3f, TimeToImpactMs: 160f);
            var grazePlan = POE2Radar.Core.Combat.TacticalPositioningEngine.PlanHazardEscape(
                playerAt100, openTerrain, [grazeHaz], grazeHaz, [idleBossFar.Grid],
                profile.Range, profile.Evasion, canDodgeRoll: true);
            Assert(grazePlan.Kind == POE2Radar.Core.Combat.PositioningMoveKind.WalkKite,
                $"Part 3b: Control Effort Cost must choose WalkKite (not Space roll) for tiny edge graze (exit=27ms, ttc=160ms), got {grazePlan.Kind} ({grazePlan.Reason})");

            // =========================================================================
            // Part 4: Minimum-Intervention Roll Budgeting & Deadband / Hysteresis
            // =========================================================================
            var hub = POE2Radar.Overlay.Combat.CombatConfigHub.CreateIsolated(Path.Combine(rootDir, "hub"));
            profile.Id = "t74_witch";
            profile.Rotation =
            [
                new POE2Radar.Core.Combat.CombatSkillRule
                {
                    Name = "Minion Command / Dot",
                    Key = "RMB",
                    Role = "clear",
                    SkillCategory = "MinionCommand",
                    CooldownMs = 200,
                    MinManaPct = 0f,
                    MaxRange = 46f,
                    HoldMs = 60,
                    Priority = 70,
                },
            ];
            hub.Profiles.Save(profile);
            hub.SetManualProfile(profile.Id, POE2Radar.Core.Combat.CombatConfigMode.ManualLocked);

            var vClock = new VirtualClock();
            var mockInput = new T73MockInput();
            var arbiter = new InputArbiter(mockInput, vClock);
            var world = new WorldModel(vClock);
            var svc = new POE2Radar.Overlay.Combat.UnifiedCombatService(hub, vClock);
            var spec = new POE2Radar.Core.Combat.CombatEngagementSpec(
                Caller: "T74_MinIntervention", IsBossEncounter: true, EngageRadius: 56f, AllowChase: true, DodgeHazards: true);

            static float[] BuildT74Cam(float cx, float cy)
            {
                float wx = cx * Poe2.WorldToGridRatio, wy = cy * Poe2.WorldToGridRatio;
                const float s = 0.0018f;
                return [s, 0f, 0f, 0f, 0f, s, 0f, 0f, 0f, -s * 0.65f, 0f, 0f, -wx * s, -wy * s, 0f, 1f];
            }

            // 4a: Low HP (40% < 52%) at safe mid-range (dist = 25 cells) -> MUST Attack in Deadband, NEVER kite_roll!
            var session4a = new POE2Radar.Overlay.Combat.CombatSessionState(7401, vClock)
            {
                SessionOverrideProfile = profile,
                SessionOverrideSource = POE2Radar.Core.Combat.CombatConfigSource.ManualOverride,
            };
            var midBoss = bossAt100 with { Action = null, Grid = new NumVec2(125f, 60f), World = new Vector3 { X = 125f * Poe2.WorldToGridRatio, Y = 60f * Poe2.WorldToGridRatio, Z = 0f } };
            var snap4a = new ScriptGameSnapshot(
                InGame: true, IsFocused: true, AreaCode: "G1_1", AreaLevel: 2, AreaHash: 0x7401, MapVisible: false,
                PlayerGrid: playerAt100, PlayerWorld: new Vector3 { X = 100f * Poe2.WorldToGridRatio, Y = 60f * Poe2.WorldToGridRatio, Z = 0f },
                PlayerName: "TestWitch", PlayerLevel: 2, Vitals: new Poe2Live.Vitals(22, 54, 68, 68, 0, 0),
                Entities: [midBoss], Landmarks: Array.Empty<Poe2Live.Landmark>(),
                Terrain: openTerrain, ExploredCount: 100, IsCellExplored: static (_, _) => true,
                CameraMatrix: BuildT74Cam(100f, 60f), WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080,
                CapturedAtUtc: vClock.UtcNow);
            var rt4a = new T73DynamicRuntime(() => snap4a, mockInput, vClock);
            world.Update(new WorldFrameInput(true, new AreaIdentity("G1_1", 0x7401), 2, snap4a.PlayerGrid, snap4a.Vitals, snap4a.Entities, snap4a.Landmarks, snap4a.Terrain, null, null, null));
            var tick4a = svc.EvaluateSingleTick(snap4a, world, arbiter, spec, session4a, rt4a, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(tick4a.Trace.ChosenKind == POE2Radar.Core.Combat.CombatDecisionKind.Attack
                && tick4a.Trace.MovementInitiator != "kite_roll",
                $"Part 4a: Low HP (40%) at safe dist=25 must Attack in Deadband instead of kite_roll, got kind={tick4a.Trace.ChosenKind} init={tick4a.Trace.MovementInitiator} reason={tick4a.Trace.ChosenReason}");

            // 4b: Corner-trapped at safe distance (dist = 47 cells, mimicking 758792ms live trace) -> MUST NOT fire corner_breakout_roll!
            var cornerCells = new byte[120 * 120];
            for (int y = 16; y <= 100; y++)
                for (int x = 16; x <= 100; x++)
                    cornerCells[y * 120 + x] = 1;
            var cornerTerrain = new Poe2Live.TerrainData(cornerCells, 120, 120);
            var playerCorner = new NumVec2(97f, 97f);
            var farBoss = bossAt100 with { Action = null, Grid = new NumVec2(64f, 64f), World = new Vector3 { X = 64f * Poe2.WorldToGridRatio, Y = 64f * Poe2.WorldToGridRatio, Z = 0f } }; // dist = 46.7 cells
            var session4b = new POE2Radar.Overlay.Combat.CombatSessionState(7402, vClock)
            {
                SessionOverrideProfile = profile,
                SessionOverrideSource = POE2Radar.Core.Combat.CombatConfigSource.ManualOverride,
            };
            var snap4b = snap4a with
            {
                PlayerGrid = playerCorner,
                PlayerWorld = new Vector3 { X = 97f * Poe2.WorldToGridRatio, Y = 97f * Poe2.WorldToGridRatio, Z = 0f },
                Vitals = new Poe2Live.Vitals(54, 54, 68, 68, 0, 0),
                Entities = [farBoss],
                Terrain = cornerTerrain,
                CameraMatrix = BuildT74Cam(97f, 97f),
            };
            var rt4b = new T73DynamicRuntime(() => snap4b, mockInput, vClock);
            world.Update(new WorldFrameInput(true, new AreaIdentity("G1_1", 0x7401), 2, snap4b.PlayerGrid, snap4b.Vitals, snap4b.Entities, snap4b.Landmarks, snap4b.Terrain, null, null, null));
            var tick4b = svc.EvaluateSingleTick(snap4b, world, arbiter, spec, session4b, rt4b, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(tick4b.Trace.MovementInitiator != "corner_breakout_roll",
                $"Part 4b: Corner-trapped at safe dist=46.7 must NEVER fire corner_breakout_roll, got kind={tick4b.Trace.ChosenKind} init={tick4b.Trace.MovementInitiator}");

            // =========================================================================
            // Part 5: Live Beira Blackbox Regressions (inc_20261225_152555_173_playerdeath.json)
            // 5a: Player self-effect Metadata/Effects/Effect at dp=2.7 while Boss is idle at db=48 -> 0 hazards & Attack (no Space roll!)
            // 5b: Static circle hazard (MDCarrionCroneWave / ServerEffect) 3.2 cells outside radius -> no exit=0ms walk_escape!
            // 5c: Zero-effect RMB (role=clear) masks after 4 casts -> falls back to T (role=basic); working WandProjectileChaosbolt resets streak!
            // 5d: approach_to_range A* obstacle detour around solid Clearfell wall (no 18-tick straight-line freeze)!
            // 5e: Hostile Boss-summoned wolves (RottenWolfHagSummonedDead) remain combat-visible while PlayerSummoned stays excluded!
            // 5f: BackgroundMessage live mode keeps 3D torso aiming & single-step minimal-weave (no double stutter-strafe)!
            // =========================================================================
            var beiraIdle = new Poe2Live.EntityDot(
                Id: 184, Address: 0xB800, Grid: new NumVec2(142f, 60f),
                World: new Vector3 { X = 142f * Poe2.WorldToGridRatio, Y = 60f * Poe2.WorldToGridRatio, Z = 0f },
                Category: Poe2Live.EntityCategory.Monster,
                Metadata: "Metadata/Monsters/Hags/UrchinHagBoss@2",
                HpCur: 180, HpMax: 464, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.Unique, Opened: false,
                IsBoss: true, IsTargetable: true, ModelHeightWorld: 100f);
            var selfParticleAtFeet = new Poe2Live.EntityDot(
                Id: 0xC00002A3u, Address: 0, Grid: new NumVec2(102.7f, 60f), World: default, // dp=2.7, db=39.3, Boss idle
                Category: Poe2Live.EntityCategory.Other, Metadata: "Metadata/Effects/Effect",
                HpCur: 0, HpMax: 0, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.NonMonster, Opened: false);
            var selfEffSynth = WorldModel.SynthesizeActionAndVelocityHazards(
                Array.Empty<GroundHazard>(), [beiraIdle, selfParticleAtFeet], playerAt100, velocityTracker: null);
            Assert(selfEffSynth.Count == 0,
                $"Part 5a1: Player/ambient Effect at dp=2.7 while Boss is idle 42 cells away must NOT synthesize BossEffect, got {selfEffSynth.Count}");

            var beiraCasting = beiraIdle with { Action = shockwaveAct };
            var castEffSynth = WorldModel.SynthesizeActionAndVelocityHazards(
                Array.Empty<GroundHazard>(), [beiraCasting, selfParticleAtFeet], playerAt100, velocityTracker: null);
            Assert(castEffSynth.Any(h => h.ShortName == "BossEffect"),
                "Part 5a2: Same Effect at dp=2.7 while Boss IS casting must still synthesize BossEffect");

            // 5b: Static MDCarrionCroneWave at d=12.0 (r=8.5, clearance=+3.5 > 2.2 static cap, inside old 4.9 margin) -> must Attack, NOT walk_escape(exit=0ms)!
            var staticWave = new Poe2Live.EntityDot(
                Id: 446, Address: 0, Grid: new NumVec2(112.0f, 60f), World: default,
                Category: Poe2Live.EntityCategory.Other, Metadata: "Metadata/Monsters/InvisibleFire/MDCarrionCroneWave@2",
                HpCur: 0, HpMax: 0, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.NonMonster, Opened: false);
            var farServerEff = new Poe2Live.EntityDot(
                Id: 453, Address: 0, Grid: new NumVec2(109.0f, 60f), World: default, // ServerEffect r=6.0 -> clearance=+3.0 > 2.2
                Category: Poe2Live.EntityCategory.Other, Metadata: "Metadata/Effects/ServerEffect",
                HpCur: 0, HpMax: 0, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.NonMonster, Opened: false);
            var closeServerEff = farServerEff with { Id = 456, Grid = new NumVec2(102.1f, 60f) }; // d=2.1 -> inside r=6.0!
            Assert(WorldModel.TryClassifyGroundHazard(farServerEff, out var srvRad, out _) && MathF.Abs(srvRad - 6.0f) < 0.1f,
                $"Part 5b0: ServerEffect radius must be tightened to 6.0, got {srvRad:F1}");

            var session5b = new POE2Radar.Overlay.Combat.CombatSessionState(7405, vClock)
            {
                SessionOverrideProfile = profile,
                SessionOverrideSource = POE2Radar.Core.Combat.CombatConfigSource.ManualOverride,
            };
            var snap5b = snap4a with
            {
                Vitals = new Poe2Live.Vitals(78, 78, 86, 86, 0, 0),
                Entities = [beiraIdle, selfParticleAtFeet, staticWave, farServerEff],
                CapturedAtUtc = vClock.UtcNow,
            };
            var rt5b = new T73DynamicRuntime(() => snap5b, mockInput, vClock);
            var specBeiraMargin = spec with { OverrideHazardMargin = 4.9f };
            world.Update(new WorldFrameInput(true, new AreaIdentity("G1_2", 0x7405), 2, snap5b.PlayerGrid, snap5b.Vitals, snap5b.Entities, snap5b.Landmarks, snap5b.Terrain, null, null, null));
            var tick5b = svc.EvaluateSingleTick(snap5b, world, arbiter, specBeiraMargin, session5b, rt5b, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(tick5b.Trace.ChosenKind == POE2Radar.Core.Combat.CombatDecisionKind.Attack,
                $"Part 5b1: Self particle + static wave(clear=+3.5) + ServerEffect(clear=+3.0) must NOT fire exit=0ms dodge, must Attack; got {tick5b.Trace.ChosenKind} ({tick5b.Trace.ChosenReason})");

            var snap5bClose = snap5b with { Entities = [beiraIdle, closeServerEff], CapturedAtUtc = vClock.UtcNow };
            var rt5bClose = new T73DynamicRuntime(() => snap5bClose, mockInput, vClock);
            world.Update(new WorldFrameInput(true, new AreaIdentity("G1_2", 0x7405), 2, snap5bClose.PlayerGrid, snap5bClose.Vitals, snap5bClose.Entities, snap5bClose.Landmarks, snap5bClose.Terrain, null, null, null));
            var tick5bClose = svc.EvaluateSingleTick(snap5bClose, world, arbiter, specBeiraMargin, session5b, rt5bClose, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(tick5bClose.Trace.ChosenKind == POE2Radar.Core.Combat.CombatDecisionKind.HazardEscape,
                $"Part 5b2: Close ServerEffect at d=2.1 must still trigger HazardEscape, got {tick5bClose.Trace.ChosenKind}");

            // 5c: Dead/unbound RMB (role=clear, priority=66) masks after 4 zero-effect casts and falls back to T (role=basic, priority=15),
            // while a working 0-mana WandProjectileChaosbolt on RMB resets streak and stays unmasked!
            var rotProfile = POE2Radar.Core.Combat.CombatStrategyProfile.CreateBuiltInPresets().First(p => p.Id == "witch_minion_safe");
            rotProfile.Id = "t74_rot_mask";
            rotProfile.Rotation =
            [
                new POE2Radar.Core.Combat.CombatSkillRule { Name = "Minion Command / Dot", Key = "RMB", Role = "clear", CooldownMs = 0, MinManaPct = 0f, MaxRange = 54f, HoldMs = 40, Priority = 66 },
                new POE2Radar.Core.Combat.CombatSkillRule { Name = "Wand Basic", Key = "T", Role = "basic", CooldownMs = 0, MinManaPct = 0f, MaxRange = 54f, HoldMs = 40, Priority = 15 },
            ];
            var rotHub = POE2Radar.Overlay.Combat.CombatConfigHub.CreateIsolated(Path.Combine(rootDir, "hub_rot"));
            rotHub.Profiles.Save(rotProfile);
            rotHub.SetManualProfile(rotProfile.Id, POE2Radar.Core.Combat.CombatConfigMode.ManualLocked);
            var rotSvc = new POE2Radar.Overlay.Combat.UnifiedCombatService(rotHub, vClock);
            var session5c = new POE2Radar.Overlay.Combat.CombatSessionState(7406, vClock);
            var snap5c = snap4a with
            {
                Vitals = new Poe2Live.Vitals(78, 78, 86, 86, 0, 0),
                Entities = [beiraIdle],
                CapturedAtUtc = vClock.UtcNow,
            };
            var rt5c = new T73DynamicRuntime(() => snap5c, mockInput, vClock);
            world.Update(new WorldFrameInput(true, new AreaIdentity("G1_2", 0x7406), 2, snap5c.PlayerGrid, snap5c.Vitals, snap5c.Entities, snap5c.Landmarks, snap5c.Terrain, null, null, null));
            vClock.Advance(TimeSpan.FromMilliseconds(500));
            string? keyAfterDeadRmb = null;
            for (int iter = 0; iter < 10; iter++)
            {
                snap5c = snap5c with { CapturedAtUtc = vClock.UtcNow };
                var tk = rotSvc.EvaluateSingleTick(snap5c, world, arbiter, spec, session5c, rt5c, dryRun: false, disableAutoFlask: true, CancellationToken.None);
                if (tk.Trace.ChosenKind == POE2Radar.Core.Combat.CombatDecisionKind.Attack && tk.Trace.ChosenKey == "T")
                {
                    keyAfterDeadRmb = "T";
                    break;
                }
                vClock.Advance(TimeSpan.FromMilliseconds(350));
            }
            Assert(keyAfterDeadRmb == "T" && session5c.CurrentlyMaskedSkillKeys.Contains("RMB"),
                $"Part 5c1: Dead RMB (0 HP drop, 0 mana, 0 projectiles for 4 casts) must mask RMB and rotate to T, got key={keyAfterDeadRmb ?? "none"} streak={session5c.SkillZeroEffectStreak.GetValueOrDefault("RMB")} masked=[{string.Join(",", session5c.CurrentlyMaskedSkillKeys)}]");

            // Working 0-mana WandProjectileChaosbolt on RMB must NEVER be masked!
            var session5c2 = new POE2Radar.Overlay.Combat.CombatSessionState(7407, vClock);
            uint boltId = 50000;
            for (int iter = 0; iter < 6; iter++)
            {
                var bolt = new Poe2Live.EntityDot(
                    Id: ++boltId, Address: 0, Grid: new NumVec2(115f, 60f), World: default,
                    Category: Poe2Live.EntityCategory.Other, Metadata: "Metadata/Projectiles/WandProjectileChaosbolt",
                    HpCur: 0, HpMax: 0, Poi: false, Reaction: 1, Rarity: Poe2Live.Rarity.NonMonster, Opened: false);
                var snapBolt = snap5c with { Entities = [beiraIdle, bolt], CapturedAtUtc = vClock.UtcNow };
                var rtBolt = new T73DynamicRuntime(() => snapBolt, mockInput, vClock);
                world.Update(new WorldFrameInput(true, new AreaIdentity("G1_2", 0x7407), 2, snapBolt.PlayerGrid, snapBolt.Vitals, snapBolt.Entities, snapBolt.Landmarks, snapBolt.Terrain, null, null, null));
                rotSvc.EvaluateSingleTick(snapBolt, world, arbiter, spec, session5c2, rtBolt, dryRun: false, disableAutoFlask: true, CancellationToken.None);
                vClock.Advance(TimeSpan.FromMilliseconds(350));
            }
            Assert(!session5c2.CurrentlyMaskedSkillKeys.Contains("RMB"),
                $"Part 5c2: Working 0-mana WandProjectileChaosbolt on RMB must NOT be masked, masked=[{string.Join(",", session5c2.CurrentlyMaskedSkillKeys)}]");

            // 5c3: Non-monotonic random visual projectile IDs (e.g. 2999157219 -> 2589850849 -> 2512817133) MUST still register as new spawns,
            // AND once RMB is proven working it must NEVER be falsely masked during subsequent misses/in-flight frames!
            var session5c3 = new POE2Radar.Overlay.Combat.CombatSessionState(7412, vClock);
            uint[] nonMonotonicIds = [2999157219u, 2589850849u, 2512817133u];
            for (int iter = 0; iter < nonMonotonicIds.Length; iter++)
            {
                var bolt = new Poe2Live.EntityDot(
                    Id: nonMonotonicIds[iter], Address: 0, Grid: new NumVec2(115f, 60f), World: default,
                    Category: Poe2Live.EntityCategory.Other, Metadata: "Metadata/Projectiles/WandProjectileChaosbolt",
                    HpCur: 0, HpMax: 0, Poi: false, Reaction: 1, Rarity: Poe2Live.Rarity.NonMonster, Opened: false);
                var snapBolt = snap5c with { Entities = [beiraIdle, bolt], CapturedAtUtc = vClock.UtcNow };
                var rtBolt = new T73DynamicRuntime(() => snapBolt, mockInput, vClock);
                world.Update(new WorldFrameInput(true, new AreaIdentity("G1_2", 0x7412), 2, snapBolt.PlayerGrid, snapBolt.Vitals, snapBolt.Entities, snapBolt.Landmarks, snapBolt.Terrain, null, null, null));
                rotSvc.EvaluateSingleTick(snapBolt, world, arbiter, spec, session5c3, rtBolt, dryRun: false, disableAutoFlask: true, CancellationToken.None);
                vClock.Advance(TimeSpan.FromMilliseconds(350));
            }
            Assert(session5c3.ConfirmedWorkingSkillKeys.Contains("RMB")
                && session5c3.SkillZeroEffectStreak.GetValueOrDefault("RMB") == 0
                && !session5c3.CurrentlyMaskedSkillKeys.Contains("RMB"),
                $"Part 5c3a: Non-monotonic WandProjectileChaosbolt IDs must be detected as new spawns and confirm RMB, confirmed=[{string.Join(",", session5c3.ConfirmedWorkingSkillKeys)}] streak={session5c3.SkillZeroEffectStreak.GetValueOrDefault("RMB")}");

            // Follow with 6 consecutive missed/no-impact ticks (0 HP drop, 0 mana, 0 new projectiles): proven RMB must stay unmasked!
            for (int iter = 0; iter < 6; iter++)
            {
                var snapMiss = snap5c with { Entities = [beiraIdle], CapturedAtUtc = vClock.UtcNow };
                var rtMiss = new T73DynamicRuntime(() => snapMiss, mockInput, vClock);
                world.Update(new WorldFrameInput(true, new AreaIdentity("G1_2", 0x7412), 2, snapMiss.PlayerGrid, snapMiss.Vitals, snapMiss.Entities, snapMiss.Landmarks, snapMiss.Terrain, null, null, null));
                var tkMiss = rotSvc.EvaluateSingleTick(snapMiss, world, arbiter, spec, session5c3, rtMiss, dryRun: false, disableAutoFlask: true, CancellationToken.None);
                Assert(!(tkMiss.Trace.ChosenKind == POE2Radar.Core.Combat.CombatDecisionKind.Attack && tkMiss.Trace.ChosenKey == "T"),
                    $"Part 5c3b: Proven-working RMB must never mask and fall back to empty T (iter={iter})");
                vClock.Advance(TimeSpan.FromMilliseconds(350));
            }
            Assert(!session5c3.CurrentlyMaskedSkillKeys.Contains("RMB"),
                $"Part 5c3b: Proven-working RMB must remain unmasked after misses, masked=[{string.Join(",", session5c3.CurrentlyMaskedSkillKeys)}]");

            // 5c4: 44-54 cell dead-zone regression — when 54-range W (Skeletal Sniper, 8s CD) is OnCooldown and
            //      44-range RMB (Chaos Bolt, 0 CD) is OutOfRange at dist=46, UnifiedCombatService MUST Approach instead of WaitCooldownOrMana!
            var dzBase = rotHub.Profiles.Get("witch_minion_safe")!;
            var dzProfile = new POE2Radar.Core.Combat.CombatStrategyProfile
            {
                Id = "t73_deadzone_range",
                NameZh = "死区回归测试",
                Archetype = dzBase.Archetype,
                Range = dzBase.Range,
                Evasion = dzBase.Evasion,
                Rotation =
                [
                    new POE2Radar.Core.Combat.CombatSkillRule { Name = "Skeletal Sniper", Key = "W", Role = "burst", CooldownMs = 8000, MinManaPct = 0f, MaxRange = 54f, HoldMs = 40, Priority = 90 },
                    new POE2Radar.Core.Combat.CombatSkillRule { Name = "Chaos Bolt", Key = "RMB", Role = "clear", CooldownMs = 0, MinManaPct = 0f, MaxRange = 44f, HoldMs = 40, Priority = 60 },
                ],
            };
            rotHub.Profiles.Save(dzProfile);
            rotHub.SetManualProfile(dzProfile.Id, POE2Radar.Core.Combat.CombatConfigMode.ManualLocked);
            var session5c4 = new POE2Radar.Overlay.Combat.CombatSessionState(7415, vClock);
            var bossAt46 = beiraIdle with { Grid = new NumVec2(snap5c.PlayerGrid.X + 46f, snap5c.PlayerGrid.Y) };
            var snapDz = snap5c with { Entities = [bossAt46], CapturedAtUtc = vClock.UtcNow };
            var rtDz = new T73DynamicRuntime(() => snapDz, mockInput, vClock);
            world.Update(new WorldFrameInput(true, new AreaIdentity("G1_5", 0x7415), 2, snapDz.PlayerGrid, snapDz.Vitals, snapDz.Entities, snapDz.Landmarks, snapDz.Terrain, null, null, null));
            // Tick 1 casts W (54 range) and puts W on 8000ms cooldown; Tick 2 at dist=46 must Approach into 44-range RMB!
            rotSvc.EvaluateSingleTick(snapDz, world, arbiter, spec, session5c4, rtDz, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            vClock.Advance(TimeSpan.FromMilliseconds(250));
            snapDz = snapDz with { CapturedAtUtc = vClock.UtcNow };
            var tkDz = rotSvc.EvaluateSingleTick(snapDz, world, arbiter, spec, session5c4, rtDz, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(tkDz.Trace.ChosenKind == POE2Radar.Core.Combat.CombatDecisionKind.Approach,
                $"Part 5c4: Must Approach into 44-range Chaos Bolt when 54-range W is OnCooldown at dist=46, got {tkDz.Trace.ChosenKind}: {tkDz.Trace.ChosenReason}");

            // 5c5: Memory-wide Anti-Aggro + Boss Arena Leash regression — when an unpulled wild pack sits to the North (+Y)
            //      at dist=40 in memory while South (-Y) is clear inside the Boss Arena, PlanRangedKite MUST steer South away from the pack!
            var arenaOrigin5c5 = new NumVec2(80f, 80f);
            var player5c5 = new NumVec2(80f, 80f);
            var boss5c5 = new NumVec2(92f, 80f); // Boss to the East at d=12 -> perpendicular choices are North (+Y) vs South (-Y)
            NumVec2[] unpulledNorthPack = [new(80f, 118f), new(84f, 116f), new(76f, 117f)];
            var antiAggroPlan = POE2Radar.Core.Combat.TacticalPositioningEngine.PlanRangedKite(
                player5c5, snap5c.Terrain, Array.Empty<GroundHazard>(), [boss5c5], boss5c5,
                dzProfile.Range, dzProfile.Evasion, emergencyLowHp: false, canDodgeRoll: false,
                kiteOrbitSign: 1, bossAnchorPos: boss5c5,
                unpulledMobPositions: unpulledNorthPack, arenaOriginPos: arenaOrigin5c5);
            Assert(antiAggroPlan.Kind == POE2Radar.Core.Combat.PositioningMoveKind.WalkKite && antiAggroPlan.TargetGrid.Y < player5c5.Y,
                $"Part 5c5: Must kite South away from memory-visible unpulled North pack, got {antiAggroPlan.Kind} target=({antiAggroPlan.TargetGrid.X:F1},{antiAggroPlan.TargetGrid.Y:F1})");
            rotHub.SetManualProfile(rotProfile.Id, POE2Radar.Core.Combat.CombatConfigMode.ManualLocked);

            // 5d: approach_to_range A* obstacle detour around solid wall at x=112..116, y=48..72
            var wallCells = Act1CombatBenchmark.CreateOpenArena(180, 140);
            for (int y = 48; y <= 72; y++)
                for (int x = 110; x <= 116; x++)
                    wallCells[y * 180 + x] = 0;
            var wallTerrain = new Poe2Live.TerrainData(wallCells, 180, 140);
            var wallSnap = snap5c with
            {
                PlayerGrid = new NumVec2(100f, 60f),
                Terrain = wallTerrain,
            };
            var approachWp = POE2Radar.Overlay.Combat.UnifiedCombatService.ComputeApproachWaypoint(
                wallSnap, new NumVec2(160f, 60f), stopDist: 44f, maxStep: 16f, Array.Empty<GroundHazard>(), 3f, session5c2);
            var wpGx = (int)MathF.Round(approachWp.X);
            var wpGy = (int)MathF.Round(approachWp.Y);
            Assert(wallTerrain.IsWalkable(wpGx, wpGy) && MathF.Abs(approachWp.Y - 60f) >= 2.0f,
                $"Part 5d: approach_to_range must route around blocking wall via A* instead of straight into unwalkable wall, got wp={approachWp}");

            // 5e: Hostile Boss-summoned wolves visible, player minions still non-combat
            Assert(!Poe2Live.IsNonCombatMonsterMetadata("Metadata/Monsters/Wolves/RottenWolfHagSummonedDead@2")
                && Poe2Live.IsNonCombatMonsterMetadata("Metadata/Monsters/Skeletons/PlayerSummoned/SkeletonWarriorPlayerSummoned@2"),
                "Part 5e: Hostile Boss-summoned wolves must NOT be classified non-combat while PlayerSummoned stays excluded");

            // 5f: BackgroundMessage live mode keeps minimal-weave (no double stutter-strafe after 2 attacks)
            var bgInput = new T74BgMessageMockInput();
            var bgArbiter = new InputArbiter(bgInput, vClock);
            var session5f = new POE2Radar.Overlay.Combat.CombatSessionState(7408, vClock)
            {
                SessionOverrideProfile = profile,
                SessionOverrideSource = POE2Radar.Core.Combat.CombatConfigSource.ManualOverride,
            };
            var bgBoss = beiraIdle with { Grid = new NumVec2(134f, 60f), World = new Vector3 { X = 134f * Poe2.WorldToGridRatio, Y = 60f * Poe2.WorldToGridRatio, Z = 0f } };
            var bgSnap = snap5c with { Entities = [bgBoss], CapturedAtUtc = vClock.UtcNow };
            var bgRt = new T73DynamicRuntime(() => bgSnap, bgInput, vClock);
            world.Update(new WorldFrameInput(true, new AreaIdentity("G1_2", 0x7408), 2, bgSnap.PlayerGrid, bgSnap.Vitals, bgSnap.Entities, bgSnap.Landmarks, bgSnap.Terrain, null, null, null));
            session5f.AttacksSinceLastStrafe = 2; // Under old bug (minAttacksBeforeStrafe=2), this fired double stutter_strafe!
            session5f.LastStutterStrafeUtc = vClock.UtcNow.AddSeconds(-2);
            var tick5f = svc.EvaluateSingleTick(bgSnap, world, bgArbiter, spec, session5f, bgRt, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(tick5f.Trace.ChosenKind == POE2Radar.Core.Combat.CombatDecisionKind.Attack && session5f.PendingStutterSubSteps == 0,
                $"Part 5f: BackgroundMessage live mode must use minimal-weave (4 attacks before strafe, 0 pending substeps), got kind={tick5f.Trace.ChosenKind} pending={session5f.PendingStutterSubSteps}");

            // 5g: Far Boss (dist=110 > effMaxRange) behind a wide forest wall -> MUST dispatch A* approach_to_range, NEVER freeze in los_blocked_no_reposition!
            var wideWall = Act1CombatBenchmark.CreateOpenArena(240, 160);
            for (int y = 20; y <= 140; y++)
                for (int x = 135; x <= 142; x++)
                    wideWall[y * 240 + x] = 0; // wide wall with open bypasses at y < 20 and y > 140
            var wideTerrain = new Poe2Live.TerrainData(wideWall, 240, 160);
            var farWallBoss = beiraIdle with
            {
                Grid = new NumVec2(210f, 80f),
                World = new Vector3 { X = 210f * Poe2.WorldToGridRatio, Y = 80f * Poe2.WorldToGridRatio, Z = 0f },
            };
            var snap5g = snap5c with
            {
                PlayerGrid = new NumVec2(100f, 80f),
                PlayerWorld = new Vector3 { X = 100f * Poe2.WorldToGridRatio, Y = 80f * Poe2.WorldToGridRatio, Z = 0f },
                Entities = [farWallBoss],
                Terrain = wideTerrain,
                CameraMatrix = BuildT74Cam(100f, 80f),
                CapturedAtUtc = vClock.UtcNow,
            };
            var session5g = new POE2Radar.Overlay.Combat.CombatSessionState(7409, vClock);
            var rt5g = new T73DynamicRuntime(() => snap5g, mockInput, vClock);
            world.Update(new WorldFrameInput(true, new AreaIdentity("G1_2", 0x7409), 2, snap5g.PlayerGrid, snap5g.Vitals, snap5g.Entities, snap5g.Landmarks, snap5g.Terrain, null, null, null));
            vClock.Advance(TimeSpan.FromMilliseconds(500));
            var tick5g = svc.EvaluateSingleTick(snap5g, world, arbiter, spec with { SearchRadius = 220f }, session5g, rt5g, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(tick5g.Trace.ChosenKind == POE2Radar.Core.Combat.CombatDecisionKind.Approach
                && tick5g.Trace.MovementInitiator == "approach_to_range",
                $"Part 5g: Far Boss (d=110) behind wide wall must use A* approach_to_range instead of freezing in los_blocked_no_reposition, got kind={tick5g.Trace.ChosenKind} reason={tick5g.Trace.ChosenReason}");

            // 5h1: PoE2 PauseMenu containing "在記錄點重生" ("Respawn at Checkpoint") must classify as PauseMenu (not blinded by death exclusions),
            // while actual DeathScreen containing "你已死亡" still returns Closed.
            var pauseMenuZh = Poe2Live.ClassifyModalOverlayCandidate("", ["繼續遊戲", "選項", "在記錄點重生", "返回角色選擇", "返回登入畫面"], 44);
            var deathOnlyZh = Poe2Live.ClassifyModalOverlayCandidate("", ["你已死亡", "在記錄點重生"], 94);
            var hudPauseZh = Poe2Live.ClassifyHudPauseOverlay(["精魂", "35/100", "遊戲已暫停", "繼續遊戲", "離開遊戲"], 103);
            var hudNormal = Poe2Live.ClassifyHudPauseOverlay(["精魂", "35/100", "Checkpoint", "記錄點"], 103);
            var hudDeath = Poe2Live.ClassifyHudPauseOverlay(["你已死亡", "繼續遊戲"], 103);
            Assert(pauseMenuZh.IsOpen && pauseMenuZh.Kind == "PauseMenu" && !deathOnlyZh.IsOpen
                && hudPauseZh.IsOpen && hudPauseZh.Kind == "PauseMenu" && hudPauseZh.RootChildIndex == 103
                && !hudNormal.IsOpen && !hudDeath.IsOpen,
                $"Part 5h1: PauseMenu (top-level & UiRoot[103] HUD-embedded) must classify Open/PauseMenu while normal HUD & death stay Closed, got pause={pauseMenuZh} hudPause={hudPauseZh} hudNormal={hudNormal} death={deathOnlyZh}");

            // 5h2: No double-Esc when outer focus/modal guard already dismissed the modal!
            var escTaps5h = 0;
            var modalStillOpen5h = true;
            var escInput5h = new T77PassiveCanvasMockInput(
                onTap: vk => { if (vk == 0x1B) { escTaps5h++; modalStillOpen5h = false; } },
                onMouseMove: (_, _) => { }, onMouseDown: _ => { }, onMouseUp: _ => { }, onMouseClick: (_, _, _) => { });
            var escArbiter5h = new InputArbiter(escInput5h, vClock);
            ScriptGameSnapshot Make5h2Snap() => snap5c with
            {
                ModalOverlay = modalStillOpen5h ? new Poe2Live.ModalOverlayInfo(true, "記錄點", "Checkpoint", 31) : Poe2Live.ModalOverlayInfo.Closed,
                CapturedAtUtc = vClock.UtcNow,
            };
            var rt5h2 = new T73DynamicRuntime(Make5h2Snap, escInput5h, vClock);
            var session5h2 = new POE2Radar.Overlay.Combat.CombatSessionState(7410, vClock);
            // Simulate an outer guard inside ensureFocused that already pressed Esc #1 and closed the modal:
            bool OuterFocusClosesModal(string desc) { escTaps5h++; modalStillOpen5h = false; return true; }
            var tick5h2 = svc.EvaluateSingleTick(Make5h2Snap(), world, escArbiter5h, spec, session5h2, rt5h2,
                dryRun: false, disableAutoFlask: true, CancellationToken.None, ensureFocused: OuterFocusClosesModal);
            Assert(escTaps5h == 1 && tick5h2.Trace.ChosenReason.Contains("modal_dismiss_already_closed", StringComparison.Ordinal),
                $"Part 5h2: Bucket 0 must re-check snapshot after ensureFocused and NEVER double-tap Esc into PauseMenu (taps={escTaps5h}, reason={tick5h2.Trace.ChosenReason})");

            // 5h2b: Bucket 0 must enforce >= 450ms cooldown between retries and reset ConsecutiveModalDismissAttempts once closed
            var escTaps5h2b = 0;
            var modalOpen5h2b = true;
            var escInput5h2b = new T77PassiveCanvasMockInput(
                onTap: vk => { if (vk == 0x1B) escTaps5h2b++; },
                onMouseMove: (_, _) => { }, onMouseDown: _ => { }, onMouseUp: _ => { }, onMouseClick: (_, _, _) => { });
            var escArbiter5h2b = new InputArbiter(escInput5h2b, vClock);
            ScriptGameSnapshot Make5h2bSnap() => snap5c with
            {
                ModalOverlay = modalOpen5h2b ? new Poe2Live.ModalOverlayInfo(true, "遊戲已暫停", "PauseMenu", 103) : Poe2Live.ModalOverlayInfo.Closed,
                CapturedAtUtc = vClock.UtcNow,
            };
            var rt5h2b = new T73DynamicRuntime(Make5h2bSnap, escInput5h2b, vClock);
            var session5h2b = new POE2Radar.Overlay.Combat.CombatSessionState(7411, vClock);
            vClock.Advance(TimeSpan.FromMilliseconds(600));
            var t5h2b1 = svc.EvaluateSingleTick(Make5h2bSnap(), world, escArbiter5h2b, spec, session5h2b, rt5h2b, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            vClock.Advance(TimeSpan.FromMilliseconds(250)); // < 450ms poll window -> MUST wait, NOT re-press Esc!
            var t5h2bWait = svc.EvaluateSingleTick(Make5h2bSnap(), world, escArbiter5h2b, spec, session5h2b, rt5h2b, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            vClock.Advance(TimeSpan.FromMilliseconds(250)); // >= 500ms total -> allowed 1 retry Esc
            var t5h2b2 = svc.EvaluateSingleTick(Make5h2bSnap(), world, escArbiter5h2b, spec, session5h2b, rt5h2b, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            modalOpen5h2b = false;
            vClock.Advance(TimeSpan.FromMilliseconds(100));
            svc.EvaluateSingleTick(Make5h2bSnap(), world, escArbiter5h2b, spec, session5h2b, rt5h2b, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(escTaps5h2b == 2
                && t5h2b1.Trace.ChosenKey == "Esc"
                && t5h2bWait.Trace.ChosenKey == ""
                && t5h2b2.Trace.ChosenKey == "Esc"
                && session5h2b.ConsecutiveModalDismissAttempts == 0,
                $"Part 5h2b: Bucket 0 must wait >=450ms between single Esc taps and reset consecutive counter on close (taps={escTaps5h2b}, waitKey='{t5h2bWait.Trace.ChosenKey}', consec={session5h2b.ConsecutiveModalDismissAttempts})");

            // 5h3a: Anti-16-cell oscillation + Checkpoint keepout avoidance in ComputeApproachWaypoint:
            // Also verify EnRouteExcludeKeywords skips non-interactive TheRustKingInert while selecting QuestChestBase!
            var inertSnap = snap5c with
            {
                Entities =
                [
                    new Poe2Live.EntityDot(901, 0x901, new NumVec2(105f, 60f), default, Poe2Live.EntityCategory.Object, "Metadata/Terrain/Gallows/Act1/1_5/Objects/TheRustKingInert", 0, 0, true, 1, Poe2Live.Rarity.NonMonster, false, IsTargetable: true),
                    new Poe2Live.EntityDot(902, 0x902, new NumVec2(120f, 60f), default, Poe2Live.EntityCategory.Object, "Metadata/Terrain/Gallows/Act1/1_5/Objects/QuestChestBase", 0, 0, true, 1, Poe2Live.Rarity.NonMonster, false, IsTargetable: true),
                ],
            };
            var pickedPoi = MissionApi.FindNearbyQuestInteractable(inertSnap, new HashSet<uint>(), 180.0);
            Assert(pickedPoi is { Id: 902 },
                $"Part 5h3_inert: FindNearbyQuestInteractable must skip TheRustKingInert and select QuestChestBase #902, got {pickedPoi?.Metadata}");
            // Wall sits 24 cells ahead (> maxStep=16), so 16-cell directGoal has clear LOS, while full target at x=170 is wall-blocked -> MUST still route around wall via A*!
            var midWallCells = Act1CombatBenchmark.CreateOpenArena(200, 140);
            for (int y = 42; y <= 78; y++)
                for (int x = 124; x <= 128; x++)
                    midWallCells[y * 200 + x] = 0;
            var midWallTerrain = new Poe2Live.TerrainData(midWallCells, 200, 140);
            var midWallSnap = snap5c with { PlayerGrid = new NumVec2(100f, 60f), Terrain = midWallTerrain };
            var wpNoOsc = POE2Radar.Overlay.Combat.UnifiedCombatService.ComputeApproachWaypoint(
                midWallSnap, new NumVec2(170f, 60f), stopDist: 44f, maxStep: 16f, Array.Empty<GroundHazard>(), 3f, session5h2);
            Assert(MathF.Abs(wpNoOsc.Y - 60f) >= 2.0f,
                $"Part 5h3a: Wall 24 cells ahead (>16 step) must still trigger A* detour (not greedy 16-cell walk into wall), got wp={wpNoOsc}");
            var openSnap5h = snap5c with { PlayerGrid = new NumVec2(100f, 60f), Terrain = new Poe2Live.TerrainData(Act1CombatBenchmark.CreateOpenArena(180, 140), 180, 140) };
            var cpKeepout = new NumVec2(110f, 60f);
            var wpAvoidCp = POE2Radar.Overlay.Combat.UnifiedCombatService.ComputeApproachWaypoint(
                openSnap5h, new NumVec2(160f, 60f), stopDist: 44f, maxStep: 16f, Array.Empty<GroundHazard>(), 3f, session5h2, keepoutPoints: [cpKeepout]);
            Assert(NumVec2.Distance(wpAvoidCp, cpKeepout) >= 8.0f,
                $"Part 5h3b: Approach waypoint must steer around Checkpoint keepout (>=8 cells clearance), got wp={wpAvoidCp} dist={NumVec2.Distance(wpAvoidCp, cpKeepout):F1}");

            // 5h4: Incoming Boss projectile (CarrionCroneIceSpear) must have ThreatWeight >= 2.5 so frame-1 spawn retains full effHazardMargin!
            var iceSpearDot = new Poe2Live.EntityDot(
                Id: 9090, Address: 0, Grid: new NumVec2(110f, 60f), World: default,
                Category: Poe2Live.EntityCategory.Other, Metadata: "Metadata/Projectiles/CarrionCroneIceSpear",
                HpCur: 0, HpMax: 0, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.NonMonster, Opened: false);
            var isHaz = WorldModel.TryClassifyGroundHazard(iceSpearDot, out var spearRad, out var spearWeight);
            Assert(isHaz && spearWeight >= 2.5f,
                $"Part 5h4: CarrionCroneIceSpear must classify with ThreatWeight >= 2.5 for full frame-1 hazard margin, got ok={isHaz} rad={spearRad:F1} weight={spearWeight:F2}");

            // 5i: Non-Boss summoned wolf add at dist=18.5 during Boss fight must be attacked (effMinRange capped at 15, NOT kited endlessly at 28 -> AOI drift!)
            var closeWolf = new Poe2Live.EntityDot(
                Id: 359, Address: 0x3590, Grid: new NumVec2(118.5f, 60f),
                World: new Vector3 { X = 118.5f * Poe2.WorldToGridRatio, Y = 60f * Poe2.WorldToGridRatio, Z = 0f },
                Category: Poe2Live.EntityCategory.Monster,
                Metadata: "Metadata/Monsters/Wolves/RottenWolfHagSummonedDead@2",
                HpCur: 20, HpMax: 20, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.Normal, Opened: false,
                IsBoss: false, IsTargetable: true, ModelHeightWorld: 50f);
            var farBeira5i = beiraIdle with
            {
                Grid = new NumVec2(142f, 60f),
                World = new Vector3 { X = 142f * Poe2.WorldToGridRatio, Y = 60f * Poe2.WorldToGridRatio, Z = 0f },
            };
            var snap5i = snap5c with { PlayerGrid = new NumVec2(100f, 60f), Entities = [farBeira5i, closeWolf], CapturedAtUtc = vClock.UtcNow };
            var rt5i = new T73DynamicRuntime(() => snap5i, mockInput, vClock);
            var session5i = new POE2Radar.Overlay.Combat.CombatSessionState(7411, vClock)
            {
                SessionOverrideProfile = profile,
                SessionOverrideSource = POE2Radar.Core.Combat.CombatConfigSource.ManualOverride,
            };
            world.Update(new WorldFrameInput(true, new AreaIdentity("G1_2", 0x7411), 2, snap5i.PlayerGrid, snap5i.Vitals, snap5i.Entities, snap5i.Landmarks, snap5i.Terrain, null, null, null));
            var tick5i = svc.EvaluateSingleTick(snap5i, world, arbiter, spec, session5i, rt5i, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(tick5i.Trace.ChosenKind == POE2Radar.Core.Combat.CombatDecisionKind.Attack
                && tick5i.Trace.PrimaryTargetId == closeWolf.Id,
                $"Part 5i: Summoned wolf at dist=18.5 during Boss fight must be attacked (not kited endlessly at minRange=28), got kind={tick5i.Trace.ChosenKind} target={tick5i.Trace.PrimaryTargetId} reason={tick5i.Trace.ChosenReason}");

            // 5j: Beira's shotgun ice shard volley (HagBossIceShard) must classify as ProjectileHazard (weight=2.5 > 2.2 for full margin, radius=7.5 <= 8.5 so 13-shard volleys don't paint the whole arena no_safe_hazard_exit!)
            var iceShardDot = new Poe2Live.EntityDot(
                Id: 9091, Address: 0, Grid: new NumVec2(110f, 60f), World: default,
                Category: Poe2Live.EntityCategory.Other, Metadata: "Metadata/Projectiles/HagBossIceShard",
                HpCur: 0, HpMax: 0, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.NonMonster, Opened: false);
            var isShardHaz = WorldModel.TryClassifyGroundHazard(iceShardDot, out var shardRad, out var shardWeight);
            Assert(isShardHaz && shardWeight >= 2.5f && shardRad <= 8.5f,
                $"Part 5j: HagBossIceShard must keep full margin (weight>=2.5) with tight projectile radius (<=8.5) to prevent no_safe_hazard_exit, got ok={isShardHaz} rad={shardRad:F1} weight={shardWeight:F2}");

            // 5k1: Live regression from inc_20261226_005240_205_playerdeath.json (out_of_range / Approach Dead Zone):
            //      Target at dist=58.2 (with wolf at d=23.2 like F[30]) AND dist=145 (like F[180]) when R is masked
            //      and Q/RMB have MaxRange=56 MUST dispatch Approach (approach_to_range), NEVER freeze in WaitCooldownOrMana!
            var arena5k = new Poe2Live.TerrainData(Act1CombatBenchmark.CreateOpenArena(300, 160), 300, 160);
            var profile5k = POE2Radar.Core.Combat.CombatStrategyProfile.CreateBuiltInPresets().First(p => p.Id == "witch_minion_safe");
            var session5k1 = new POE2Radar.Overlay.Combat.CombatSessionState(7412, vClock)
            {
                SessionOverrideProfile = profile5k,
                SessionOverrideSource = POE2Radar.Core.Combat.CombatConfigSource.ManualOverride,
            };
            session5k1.SkillMaskedUntilUtc["R"] = vClock.UtcNow.AddSeconds(30);
            var beira5k1a = beiraIdle with
            {
                Grid = new NumVec2(158.2f, 60f),
                World = new Vector3 { X = 158.2f * Poe2.WorldToGridRatio, Y = 60f * Poe2.WorldToGridRatio, Z = 0f },
            };
            var sideWolf5k1 = closeWolf with
            {
                Id = 400,
                Grid = new NumVec2(118f, 74.5f), // ~23.1 cells SE of player (100,60), close enough to block naive straight approach
                World = new Vector3 { X = 118f * Poe2.WorldToGridRatio, Y = 74.5f * Poe2.WorldToGridRatio, Z = 0f },
            };
            var snap5k1a = snap5c with
            {
                PlayerGrid = new NumVec2(100f, 60f),
                PlayerWorld = new Vector3 { X = 100f * Poe2.WorldToGridRatio, Y = 60f * Poe2.WorldToGridRatio, Z = 0f },
                Entities = [beira5k1a, sideWolf5k1],
                Terrain = arena5k,
                CameraMatrix = BuildT74Cam(100f, 60f),
                CapturedAtUtc = vClock.UtcNow,
            };
            var rt5k1a = new T73DynamicRuntime(() => snap5k1a, mockInput, vClock);
            world.Update(new WorldFrameInput(true, new AreaIdentity("G1_2", 0x7412), 2, snap5k1a.PlayerGrid, snap5k1a.Vitals, snap5k1a.Entities, snap5k1a.Landmarks, snap5k1a.Terrain, null, null, null));
            var tick5k1a = svc.EvaluateSingleTick(snap5k1a, world, arbiter, spec with { SearchRadius = 220f }, session5k1, rt5k1a, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(tick5k1a.Trace.ChosenKind == POE2Radar.Core.Combat.CombatDecisionKind.Approach
                && tick5k1a.Trace.MovementInitiator == "approach_to_range",
                $"Part 5k1a: Target at dist=58.2 with masked R & side wolf must dispatch Approach (approach_to_range), NEVER WaitCooldownOrMana, got kind={tick5k1a.Trace.ChosenKind} init={tick5k1a.Trace.MovementInitiator} reason={tick5k1a.Trace.ChosenReason}");

            // 5k1b: Far target at dist=145 with masked R -> MUST dispatch Approach (approach_to_range)!
            var beira5k1b = beiraIdle with
            {
                Grid = new NumVec2(245f, 60f),
                World = new Vector3 { X = 245f * Poe2.WorldToGridRatio, Y = 60f * Poe2.WorldToGridRatio, Z = 0f },
            };
            var snap5k1b = snap5k1a with { Entities = [beira5k1b, sideWolf5k1], CapturedAtUtc = vClock.UtcNow };
            var rt5k1b = new T73DynamicRuntime(() => snap5k1b, mockInput, vClock);
            world.Update(new WorldFrameInput(true, new AreaIdentity("G1_2", 0x7412), 2, snap5k1b.PlayerGrid, snap5k1b.Vitals, snap5k1b.Entities, snap5k1b.Landmarks, snap5k1b.Terrain, null, null, null));
            var tick5k1b = svc.EvaluateSingleTick(snap5k1b, world, arbiter, spec with { SearchRadius = 220f }, session5k1, rt5k1b, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(tick5k1b.Trace.ChosenKind == POE2Radar.Core.Combat.CombatDecisionKind.Approach
                && tick5k1b.Trace.MovementInitiator == "approach_to_range",
                $"Part 5k1b: Target at dist=145 with masked R must dispatch Approach (approach_to_range), got kind={tick5k1b.Trace.ChosenKind} init={tick5k1b.Trace.MovementInitiator} reason={tick5k1b.Trace.ChosenReason}");

            // 5k1c: Even with OverrideMaxRange=65 > usable skill MaxRange=56, dist=58.2 MUST still dispatch Approach (never WaitCooldownOrMana)!
            var tick5k1c = svc.EvaluateSingleTick(snap5k1a, world, arbiter, spec with { SearchRadius = 220f, OverrideMaxRange = 65f }, session5k1, rt5k1a, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(tick5k1c.Trace.ChosenKind == POE2Radar.Core.Combat.CombatDecisionKind.Approach
                && tick5k1c.Trace.MovementInitiator == "approach_to_range",
                $"Part 5k1c: Target at dist=58.2 with OverrideMaxRange=65 > skill MaxRange=56 must dispatch Approach, got kind={tick5k1c.Trace.ChosenKind} reason={tick5k1c.Trace.ChosenReason}");

            // 5k2: Boss Arena Tether / Tangential-Inward Bias:
            //      5k2a: Hazard escape during Boss fight when player is already at dist=65 from Boss MUST pick a safe
            //            tangential/inward exit rather than retreating radially outward to dist=80+!
            var bossPos5k2 = new NumVec2(100f, 60f);
            var player5k2 = new NumVec2(165f, 60f);
            var spike5k2 = new GroundHazard(
                EntityId: 9501, Metadata: "Metadata/Effects/Spells/monsters_effects/Act1_FOUR/CarrionCrone/IceSpike",
                ShortName: "IceSpike", Grid: new NumVec2(163f, 60f), Radius: 10f, DistanceFromPlayer: 2f, ThreatWeight: 3.2f,
                Shape: HazardShapeKind.Circle, TimeToImpactMs: 180f);
            var esc5k2 = POE2Radar.Core.Combat.TacticalPositioningEngine.PlanHazardEscape(
                player5k2, arena5k, [spike5k2], spike5k2, [bossPos5k2],
                profile5k.Range, profile5k.Evasion, canDodgeRoll: true, bossAnchorPos: bossPos5k2);
            var escBossDist5k2 = NumVec2.Distance(esc5k2.TargetGrid, bossPos5k2);
            Assert(esc5k2.Kind is POE2Radar.Core.Combat.PositioningMoveKind.WalkKite or POE2Radar.Core.Combat.PositioningMoveKind.RollEscape
                && esc5k2.IsHazardSafe
                && escBossDist5k2 <= 65.5f,
                $"Part 5k2a: Hazard escape at dist=65 from Boss must pick safe tangential/inward exit (<=65.5), NOT retreat radially outward to 80+, got kind={esc5k2.Kind} target={esc5k2.TargetGrid} bossDist={escBossDist5k2:F1}");

            //      5k2b: Emergency kite/roll vs wild add while far (>70 cells) from Boss arena must NEVER roll radially away from Boss!
            var farPlayer5k2 = new NumVec2(238f, 60f); // dist=138 from bossPos5k2=(100,60)
            var closeWild5k2 = new NumVec2(233f, 62f); // dist=5.4 SW of player
            var kite5k2 = POE2Radar.Core.Combat.TacticalPositioningEngine.PlanRangedKite(
                farPlayer5k2, arena5k, Array.Empty<GroundHazard>(), [closeWild5k2], closeWild5k2,
                profile5k.Range, profile5k.Evasion, emergencyLowHp: true, canDodgeRoll: true, bossAnchorPos: bossPos5k2);
            var kiteBossDist5k2 = NumVec2.Distance(kite5k2.TargetGrid, bossPos5k2);
            Assert(kite5k2.Kind is POE2Radar.Core.Combat.PositioningMoveKind.WalkKite or POE2Radar.Core.Combat.PositioningMoveKind.RollEscape
                && kiteBossDist5k2 <= NumVec2.Distance(farPlayer5k2, bossPos5k2) + 2.0f,
                $"Part 5k2b: Emergency kite vs wild add at dist=138 from Boss must move tangentially/inward (not roll outward away from Boss), got kind={kite5k2.Kind} target={kite5k2.TargetGrid} bossDist={kiteBossDist5k2:F1}");

            // 5k3: boss_temp_missing_wait Motionless Freeze Under Fire:
            //      When tracked Boss temporarily disappears from AOI (<1200ms) while a hostile mob is at dist=6,
            //      OR drifted >70 cells from LastKnownBossGrid, OR standing in hazard, EvaluateSingleTick MUST NOT freeze in WaitMissing!
            var session5k3 = new POE2Radar.Overlay.Combat.CombatSessionState(7413, vClock)
            {
                SessionOverrideProfile = profile5k,
                SessionOverrideSource = POE2Radar.Core.Combat.CombatConfigSource.ManualOverride,
                TrackedTargetId = beiraIdle.Id,
                TrackedTargetName = "UrchinHagBoss",
                TrackedTargetMissingSinceUtc = vClock.UtcNow.AddMilliseconds(-150),
                LastKnownBossGrid = new NumVec2(100f, 60f),
            };
            session5k3.SeenAliveEnemyIds.Add(beiraIdle.Id);
            session5k3.LastSeenEnemyHp[beiraIdle.Id] = 388;

            var wildUrchin5k3 = new Poe2Live.EntityDot(
                Id: 321, Address: 0x3210, Grid: new NumVec2(126f, 60f),
                World: new Vector3 { X = 126f * Poe2.WorldToGridRatio, Y = 60f * Poe2.WorldToGridRatio, Z = 0f },
                Category: Poe2Live.EntityCategory.Monster,
                Metadata: "Metadata/Monsters/Urchins/MeleeUrchin1@2",
                HpCur: 13, HpMax: 13, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.Normal, Opened: false,
                IsBoss: false, IsTargetable: true, ModelHeightWorld: 50f);
            var snap5k3a = snap5k1a with
            {
                PlayerGrid = new NumVec2(120f, 60f),
                PlayerWorld = new Vector3 { X = 120f * Poe2.WorldToGridRatio, Y = 60f * Poe2.WorldToGridRatio, Z = 0f },
                Entities = [wildUrchin5k3], // Tracked Boss absent (TemporarilyMissing), hostile mob at dist=6!
                CameraMatrix = BuildT74Cam(120f, 60f),
                CapturedAtUtc = vClock.UtcNow,
            };
            var rt5k3a = new T73DynamicRuntime(() => snap5k3a, mockInput, vClock);
            world.Update(new WorldFrameInput(true, new AreaIdentity("G1_2", 0x7413), 2, snap5k3a.PlayerGrid, snap5k3a.Vitals, snap5k3a.Entities, snap5k3a.Landmarks, snap5k3a.Terrain, null, null, null));
            var tick5k3a = svc.EvaluateSingleTick(snap5k3a, world, arbiter, spec with { SearchRadius = 220f }, session5k3, rt5k3a, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(tick5k3a.Trace.ChosenKind != POE2Radar.Core.Combat.CombatDecisionKind.WaitMissing
                && tick5k3a.Trace.ChosenKind is POE2Radar.Core.Combat.CombatDecisionKind.Kite or POE2Radar.Core.Combat.CombatDecisionKind.Attack or POE2Radar.Core.Combat.CombatDecisionKind.HazardEscape,
                $"Part 5k3a: TemporarilyMissing Boss with hostile mob at dist=6 must NOT freeze in WaitMissing (must kite/attack), got kind={tick5k3a.Trace.ChosenKind} reason={tick5k3a.Trace.ChosenReason}");

            // 5k3b: TemporarilyMissing Boss after drifting >70 cells (dist=120) with no close adds -> MUST approach LastKnownBossGrid!
            var snap5k3b = snap5k3a with
            {
                PlayerGrid = new NumVec2(220f, 60f),
                PlayerWorld = new Vector3 { X = 220f * Poe2.WorldToGridRatio, Y = 60f * Poe2.WorldToGridRatio, Z = 0f },
                Entities = Array.Empty<Poe2Live.EntityDot>(),
                CameraMatrix = BuildT74Cam(220f, 60f),
                CapturedAtUtc = vClock.UtcNow,
            };
            var rt5k3b = new T73DynamicRuntime(() => snap5k3b, mockInput, vClock);
            world.Update(new WorldFrameInput(true, new AreaIdentity("G1_2", 0x7413), 2, snap5k3b.PlayerGrid, snap5k3b.Vitals, snap5k3b.Entities, snap5k3b.Landmarks, snap5k3b.Terrain, null, null, null));
            var tick5k3b = svc.EvaluateSingleTick(snap5k3b, world, arbiter, spec with { SearchRadius = 220f }, session5k3, rt5k3b, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(tick5k3b.Trace.ChosenKind == POE2Radar.Core.Combat.CombatDecisionKind.Approach
                && tick5k3b.Trace.MovementInitiator == "reengage_missing_boss",
                $"Part 5k3b: TemporarilyMissing Boss after >70-cell drift must move back to LastKnownBossGrid (not WaitMissing), got kind={tick5k3b.Trace.ChosenKind} init={tick5k3b.Trace.MovementInitiator} reason={tick5k3b.Trace.ChosenReason}");

            // 5k3c: TemporarilyMissing Boss while standing inside a ground hazard -> MUST dodge (HazardEscape), NEVER WaitMissing!
            var hazEnt5k3c = new Poe2Live.EntityDot(
                Id: 9601, Address: 0, Grid: new NumVec2(120f, 60f), World: default,
                Category: Poe2Live.EntityCategory.Other, Metadata: "Metadata/Effects/Spells/monsters_effects/Act1_FOUR/CarrionCrone/IceSpike",
                HpCur: 0, HpMax: 0, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.NonMonster, Opened: false);
            var snap5k3c = snap5k3a with { Entities = [hazEnt5k3c], CapturedAtUtc = vClock.UtcNow };
            var rt5k3c = new T73DynamicRuntime(() => snap5k3c, mockInput, vClock);
            world.Update(new WorldFrameInput(true, new AreaIdentity("G1_2", 0x7413), 2, snap5k3c.PlayerGrid, snap5k3c.Vitals, snap5k3c.Entities, snap5k3c.Landmarks, snap5k3c.Terrain, null, null, null));
            var tick5k3c = svc.EvaluateSingleTick(snap5k3c, world, arbiter, spec with { SearchRadius = 220f }, session5k3, rt5k3c, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(tick5k3c.Trace.ChosenKind == POE2Radar.Core.Combat.CombatDecisionKind.HazardEscape,
                $"Part 5k3c: TemporarilyMissing Boss while standing in IceSpike hazard must dispatch HazardEscape (not WaitMissing), got kind={tick5k3c.Trace.ChosenKind} reason={tick5k3c.Trace.ChosenReason}");

            // 5l1: Live R8 regression from inc_20261226_013518_810_playerdeath.json (traces[105..118]):
            //      5l1a: Surrounded by 3 non-Boss wolves at dist 3.5..6.8 inside MDCarrionCroneWave (exit > ttc)
            //            with open safe ground outside -> MUST escalate to RollEscape (Space), NOT stuck walk_escape!
            var p5l1 = new NumVec2(125.5f, 100.1f);
            var boss5l1 = new NumVec2(107.5f, 86.1f); // dist=22.8 (exact R8 Beira geometry)
            var wolves5l1 = new[]
            {
                new NumVec2(126.2f, 103.5f), // d=3.5 S
                new NumVec2(122.0f, 95.8f),  // d=5.5 NW
                new NumVec2(130.0f, 98.8f),  // d=4.7 ENE
            };
            var mobs5l1 = new[] { boss5l1, wolves5l1[0], wolves5l1[1], wolves5l1[2] };
            var wave5l1 = new GroundHazard(
                EntityId: 441, Metadata: "Metadata/Monsters/InvisibleFire/MDCarrionCroneWave@2",
                ShortName: "MDCarrionCroneWave", Grid: new NumVec2(125.5f, 100.1f), Radius: 8.5f, DistanceFromPlayer: 0f,
                ThreatWeight: 2.0f, Shape: HazardShapeKind.Circle, TimeToImpactMs: 180f);
            var esc5l1a = POE2Radar.Core.Combat.TacticalPositioningEngine.PlanHazardEscape(
                p5l1, arena5k, [wave5l1], wave5l1, mobs5l1,
                profile5k.Range, profile5k.Evasion, canDodgeRoll: true, bossAnchorPos: boss5l1);
            Assert(esc5l1a.Kind == POE2Radar.Core.Combat.PositioningMoveKind.RollEscape
                && esc5l1a.IsHazardSafe
                && esc5l1a.LandingMinMonsterDist >= 8f,
                $"Part 5l1a: Surrounded by 3 non-Boss wolves inside MDCarrionCroneWave (exit>ttc) must choose RollEscape (Space) into open ground, got kind={esc5l1a.Kind} minMob={esc5l1a.LandingMinMonsterDist:F1} reason={esc5l1a.Reason}");

            //      5l1b: Stalled walk_escape inside BossEffect while surrounded by 3 wolves MUST escalate to Space roll via EvaluateSingleTick!
            var session5l1b = new POE2Radar.Overlay.Combat.CombatSessionState(7414, vClock)
            {
                SessionOverrideProfile = profile5k,
                SessionOverrideSource = POE2Radar.Core.Combat.CombatConfigSource.ManualOverride,
                LastWalkEscapeOriginGrid = p5l1,
                LastWalkEscapeUtc = vClock.UtcNow.AddMilliseconds(-180),
            };
            var beira5l1b = beiraIdle with
            {
                Grid = boss5l1,
                World = new Vector3 { X = boss5l1.X * Poe2.WorldToGridRatio, Y = boss5l1.Y * Poe2.WorldToGridRatio, Z = 0f },
            };
            var wolfEnts5l1 = wolves5l1.Select((wp, idx) => closeWolf with
            {
                Id = (uint)(429 + idx),
                Grid = wp,
                World = new Vector3 { X = wp.X * Poe2.WorldToGridRatio, Y = wp.Y * Poe2.WorldToGridRatio, Z = 0f },
            }).ToArray();
            var waveEnt5l1 = new Poe2Live.EntityDot(
                Id: 441, Address: 0, Grid: p5l1, World: default,
                Category: Poe2Live.EntityCategory.Other, Metadata: "Metadata/Monsters/InvisibleFire/MDCarrionCroneWave@2",
                HpCur: 0, HpMax: 0, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.NonMonster, Opened: false);
            var snap5l1b = snap5k1a with
            {
                PlayerGrid = p5l1,
                PlayerWorld = new Vector3 { X = p5l1.X * Poe2.WorldToGridRatio, Y = p5l1.Y * Poe2.WorldToGridRatio, Z = 0f },
                Entities = [beira5l1b, wolfEnts5l1[0], wolfEnts5l1[1], wolfEnts5l1[2], waveEnt5l1],
                CameraMatrix = BuildT74Cam(p5l1.X, p5l1.Y),
                CapturedAtUtc = vClock.UtcNow,
            };
            var rt5l1b = new T73DynamicRuntime(() => snap5l1b, mockInput, vClock);
            world.Update(new WorldFrameInput(true, new AreaIdentity("G1_2", 0x7414), 2, snap5l1b.PlayerGrid, snap5l1b.Vitals, snap5l1b.Entities, snap5l1b.Landmarks, snap5l1b.Terrain, null, null, null));
            var tick5l1b = svc.EvaluateSingleTick(snap5l1b, world, arbiter, spec with { SearchRadius = 220f }, session5l1b, rt5l1b, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(tick5l1b.Trace.ChosenKind == POE2Radar.Core.Combat.CombatDecisionKind.HazardEscape
                && tick5l1b.Trace.ChosenKey == "Space",
                $"Part 5l1b: Stalled walk_escape while surrounded by 3 wolves inside wave hazard must escalate to Space roll, got kind={tick5l1b.Trace.ChosenKind} key={tick5l1b.Trace.ChosenKey} reason={tick5l1b.Trace.ChosenReason}");

            //      5l1c: Swept CCD invariant preserved — must NEVER roll through a Boss positioned directly in the escape corridor!
            var corrCells5l1 = new byte[160 * 120];
            for (int y = 55; y <= 65; y++)
                for (int x = 98; x <= 140; x++)
                    corrCells5l1[y * 160 + x] = 1; // horizontal corridor dead-ended at x=98 (only exit is East past Boss!)
            var corrTerr5l1 = new Poe2Live.TerrainData(corrCells5l1, 160, 120);
            var bossBlocking5l1 = new NumVec2(107f, 60f); // Boss 7 cells East of player at (100,60)
            var slam5l1c = new GroundHazard(
                EntityId: 9511, Metadata: "Metadata/Effects/Spells/ground_effects/IceExplosion",
                ShortName: "IceExplosion", Grid: new NumVec2(100f, 60f), Radius: 8f, DistanceFromPlayer: 0f,
                ThreatWeight: 3.5f, Shape: HazardShapeKind.Circle, TimeToImpactMs: 180f);
            var esc5l1c = POE2Radar.Core.Combat.TacticalPositioningEngine.PlanHazardEscape(
                new NumVec2(100f, 60f), corrTerr5l1, [slam5l1c], slam5l1c, [bossBlocking5l1],
                profile5k.Range, profile5k.Evasion, canDodgeRoll: true, bossAnchorPos: bossBlocking5l1,
                forceRollEscalation: true);
            Assert(esc5l1c.Kind != POE2Radar.Core.Combat.PositioningMoveKind.RollEscape,
                $"Part 5l1c: Must NEVER Space-roll through Boss personal body (CCD invariant, even with forceRollEscalation), got kind={esc5l1c.Kind} target={esc5l1c.TargetGrid}");

            // 5l2: Live R8 regression (traces[73..84] approach_to_range widening 57.4->105.9):
            //      When stalled on a tree/rock snag directly ahead of Boss (dist=80), ComputeApproachWaypoint must pick
            //      an open flanking detour that strictly REDUCES distance to Boss (never retreating outward > 80)!
            var snagCells5l2 = Act1CombatBenchmark.CreateOpenArena(220, 140);
            for (int y = 56; y <= 64; y++)
                for (int x = 104; x <= 108; x++)
                    snagCells5l2[y * 220 + x] = 0; // tree/rock snag 4 cells East of player (100,60)
            var snagTerr5l2 = new Poe2Live.TerrainData(snagCells5l2, 220, 140);
            var snagSnap5l2 = snap5k1a with { PlayerGrid = new NumVec2(100f, 60f), Terrain = snagTerr5l2 };
            var boss5l2 = new NumVec2(180f, 60f); // dist=80 East
            var session5l2 = new POE2Radar.Overlay.Combat.CombatSessionState(7415, vClock)
            {
                LastApproachOriginGrid = new NumVec2(100f, 60f),
                LastApproachTargetDist = 80f,
                ConsecutiveStalledApproaches = 1,
            };
            var wp5l2 = POE2Radar.Overlay.Combat.UnifiedCombatService.ComputeApproachWaypoint(
                snagSnap5l2, boss5l2, stopDist: 46f, maxStep: 16f, Array.Empty<GroundHazard>(), 3f, session5l2);
            var wpDist5l2 = NumVec2.Distance(wp5l2, boss5l2);
            var wpOpen5l2 = POE2Radar.Core.Combat.TacticalPositioningEngine.ComputeOpenSpaceScore(snagTerr5l2, wp5l2);
            Assert(snagTerr5l2.IsWalkable((int)MathF.Round(wp5l2.X), (int)MathF.Round(wp5l2.Y))
                && wpDist5l2 < 78f
                && wpOpen5l2 >= 0.45f,
                $"Part 5l2: Stalled approach_to_range on a snag must pick an open forward detour reducing Boss distance (<78, open>=0.45), NEVER retreat outward, got wp={wp5l2} dist={wpDist5l2:F1} open={wpOpen5l2:F2}");
        }
        finally
        {
            try { if (Directory.Exists(rootDir)) Directory.Delete(rootDir, recursive: true); } catch { }
        }
    }

    private sealed class T74BgMessageMockInput : IScriptInput
    {
        public InputCapabilities Capabilities => InputCapabilities.BackgroundMsg;
        public void KeyDown(ushort vk) { }
        public void KeyUp(ushort vk) { }
        public void Tap(ushort vk, int holdMs, CancellationToken ct) { }
        public void MouseMove(int screenX, int screenY) { }
        public void MouseDown(MouseButton button) { }
        public void MouseUp(MouseButton button) { }
        public void MouseClick(int screenX, int screenY, MouseButton button, int holdMs, CancellationToken ct) { }
        public void ReleaseAll() { }
    }

    /// <summary>
    /// Test 75: Live-derived behavioral tests from inc_20261221_051707_138_scriptlivelock.json:
    /// 1) LOS-clipped Visibility Footprint (radius 36 covers full wide corridor without revealing through solid walls).
    /// 2) Connected Frontier Clustering + tiny-sliver filtering + Heading Continuity + Spawn anti-backtracking.
    /// 3) FrontierCommitmentController persistence across brief combat kite detours + progress-timeout blacklisting.
    /// 4) End-to-end 220x60 wide-corridor exploration sweep with zero backtracking toward spawn.
    /// </summary>
    private static void Test75_LosVisibilityFootprintFrontierCommitmentAndAntiOscillation()
    {
        // =========================================================================
        // Part 1: LOS-Clipped Visibility Footprint & Wall Occlusion
        // =========================================================================
        const int w1 = 120, h1 = 120;
        var walk1 = new byte[w1 * h1];
        for (int y = 10; y <= 109; y++)
            for (int x = 10; x <= 109; x++)
                walk1[y * w1 + x] = 1;
        // Solid wall at x = 70 separating eastern room (x > 70) from player at (60, 60)
        for (int y = 10; y <= 109; y++)
            walk1[y * w1 + 70] = 0;

        var terrain1 = new Poe2Live.TerrainData(walk1, w1, h1);
        var tracker = new ExplorationTracker();
        tracker.Update(60f, 60f, new AreaIdentity("G1_1", 0x7501), terrain1);

        Assert(tracker.IsExplored(60, 34) && tracker.IsExplored(60, 86) && tracker.IsExplored(30, 60),
            "Part 1a: LOS Visibility Footprint (r=36) must reveal open corridor >= 26 cells away (eliminating 12-cell side fringes)");
        Assert(!tracker.IsExplored(78, 60) && !tracker.IsExplored(82, 60),
            "Part 1b: LOS Visibility Footprint must NEVER reveal cells behind a solid wall (x=70)");
        Assert(tracker.SpawnOrigin is { } sp && NumVec2.Distance(sp, new NumVec2(60f, 60f)) < 0.5f,
            "Part 1c: ExplorationTracker must record SpawnOrigin on zone entry");
        Assert(tracker.GetSectorVisitCount(60, 60) >= 1,
            "Part 1c: ExplorationTracker must increment coarse visit heatmap");

        // =========================================================================
        // Part 2: Connected Frontier Clustering, Sliver Filtering & Heading Continuity
        // =========================================================================
        const int w2 = 160, h2 = 100;
        var walk2 = new byte[w2 * h2];
        for (int y = 10; y < 90; y++)
            for (int x = 10; x < 150; x++)
                walk2[y * w2 + x] = 1;

        // Player at (80, 50), heading East (+1, 0), spawn at (20, 50).
        // Everything explored EXCEPT:
        // - Tiny 2-cell wall sliver behind player at (60, 50) (dist=20)
        // - Large macro unexplored wing ahead East at x >= 112 (dist=32)
        bool IsExp2(int gx, int gy)
        {
            if (gx >= 112) return false;
            if (gx is >= 59 and <= 61 && gy is >= 49 and <= 51) return false; // tiny sliver behind player
            return true;
        }
        var ctx2 = new FrontierSearchContext(
            HeadingX: 1f, HeadingY: 0f,
            SpawnX: 20f, SpawnY: 50f,
            MinClusterCells: 6);
        var ft2 = FrontierExplorer.FindBestFrontier(walk2, w2, h2, 80, 50, IsExp2, minDist: 18, maxDist: 260, context: ctx2);
        Assert(ft2 is { } f2 && f2.X >= 110 && f2.ClusterSize >= 20,
            $"Part 2a: Connected Frontier Clustering must ignore nearby tiny sliver behind player and pick East macro wing, got {ft2}");

        // Symmetric West (x <= 40) vs East (x >= 120) wings with East heading -> must pick East, not oscillate West!
        bool IsExpSym(int gx, int gy) => gx > 40 && gx < 120;
        var ftSym = FrontierExplorer.FindBestFrontier(walk2, w2, h2, 80, 50, IsExpSym, minDist: 18, maxDist: 260,
            context: new FrontierSearchContext(HeadingX: 1f, HeadingY: 0f));
        Assert(ftSym is { } fSym && fSym.X >= 118,
            $"Part 2b: Heading Continuity must choose East wing over symmetric West wing, got {ftSym}");

        // =========================================================================
        // Part 3: FrontierCommitmentController Persistence Across Kite Detour & Blacklisting
        // =========================================================================
        var ctrl = new FrontierCommitmentController();
        var t0 = new DateTime(2026, 12, 21, 13, 0, 0, DateTimeKind.Utc);
        // Move player East from (70,50) -> (80,50) so East heading is established and East wing is committed
        ctrl.SelectOrMaintainTarget(0x7502, walk2, w2, h2, 70f, 50f, IsExpSym, t0, minDist: 18, maxDist: 260);
        var committedEast = ctrl.SelectOrMaintainTarget(0x7502, walk2, w2, h2, 80f, 50f, IsExpSym, t0.AddMilliseconds(400), minDist: 18, maxDist: 260);
        Assert(committedEast is { } ce && ce.X >= 118,
            $"Part 3a: Controller must commit to East wing after moving East, got {committedEast}");

        // Combat kite pulls player 14 cells West to (66,50) (closer to West wing at x=40 than East wing at x=120!):
        // Commitment hysteresis + heading EMA must still resist flipping West on the very next tick!
        var afterDetour = ctrl.SelectOrMaintainTarget(0x7502, walk2, w2, h2, 66f, 50f, IsExpSym, t0.AddMilliseconds(900), minDist: 18, maxDist: 260);
        Assert(afterDetour is { } ad && ad.X >= 118,
            $"Part 3b: Committed East frontier must survive a brief 14-cell combat kite detour without flipping West, got {afterDetour}");

        // Progress timeout (4.0s stalled at (66,50)): must blacklist East neighborhood and reroute cleanly to West wing!
        var afterTimeout = ctrl.SelectOrMaintainTarget(0x7502, walk2, w2, h2, 66f, 50f, IsExpSym, t0.AddMilliseconds(5000), minDist: 18, maxDist: 260);
        Assert(ctrl.ActiveBlacklistCount >= 1 && afterTimeout is { } at && at.X <= 42,
            $"Part 3c: Stalled committed frontier must be blacklisted after progress timeout and reroute to West wing (bl={ctrl.ActiveBlacklistCount}, target={afterTimeout})");

        // =========================================================================
        // Part 4: End-to-End 220x56 Wide-Corridor Sweep With Zero Backtracking to Spawn
        // =========================================================================
        const int w4 = 220, h4 = 56;
        var walk4 = new byte[w4 * h4];
        for (int y = 6; y < h4 - 6; y++)
            for (int x = 6; x < w4 - 6; x++)
                walk4[y * w4 + x] = 1;
        var terrain4 = new Poe2Live.TerrainData(walk4, w4, h4);
        var exp4 = new ExplorationTracker();
        var ctrl4 = new FrontierCommitmentController();
        var pos = new NumVec2(18f, 28f);
        var now4 = t0;
        var maxX = pos.X;
        var backtrackCount = 0;

        for (int step = 0; step < 30; step++)
        {
            exp4.Update(pos.X, pos.Y, new AreaIdentity("G1_1", 0x7504), terrain4);
            var target = ctrl4.SelectOrMaintainTarget(0x7504, walk4, w4, h4, pos.X, pos.Y, exp4.IsExplored, now4, minDist: 18, maxDist: 260);
            if (target is null) break;
            var dir = new NumVec2(target.Value.X - pos.X, target.Value.Y - pos.Y);
            var len = dir.Length();
            if (len < 1f) break;
            var prevX = pos.X;
            pos += (dir / len) * MathF.Min(12f, len);
            if (pos.X > maxX) maxX = pos.X;
            if (prevX >= 50f && pos.X < prevX - 3f)
                backtrackCount++;
            now4 = now4.AddMilliseconds(350);
            if (pos.X >= 185f) break;
        }

        Assert(maxX >= 185f && backtrackCount == 0,
            $"Part 4: Wide 44-cell corridor sweep must advance monotonically to East end (maxX={maxX:F1} >= 185) with ZERO backtracking to spawn (backtracks={backtrackCount})");
    }

    /// <summary>
    /// Test 76: Unified verification of:
    /// 1) KnownMapCoveragePlanner (AOI-radius Set Cover + 2-opt TSP + Rare .tdt Semantic Tile Prior + connected component filter).
    /// 2) Global Supervisory Modal Guard inside ScriptHostContext.EnsureInputReady (closes Checkpoint UI outside combat, never blind-Escs).
    /// 3) Multi-monster pack density Hard Mask in TacticalPositioningEngine (never rolls into a denser monster pack).
    /// 4) Declarative Honorbuddy-style Mission DSL (KillBoss/NavTo/TalkTo/EnterZone/RunMission) &amp; concise 00_act1_mission.js.
    /// </summary>
    private static void Test76_KnownMapCoverageGlobalModalPackSafeRollAndDeclarativeMissionDsl()
    {
        var t0 = new DateTime(2026, 12, 21, 14, 0, 0, DateTimeKind.Utc);

        // =========================================================================
        // Part 1: Known-Map Global Coverage (AOI Set Cover + TSP + Rare .tdt Prior)
        // =========================================================================
        const int w = 520, h = 220;
        var walk = new byte[w * h];
        // Main connected corridor (x=20..480, y=40..160) with native clearance nibbles 1..5
        for (int y = 40; y < 160; y++)
        {
            for (int x = 20; x < 480; x++)
            {
                var wallDist = Math.Min(Math.Min(x - 20, 479 - x), Math.Min(y - 40, 159 - y));
                walk[y * w + x] = (byte)Math.Clamp(wallDist + 1, 1, 5);
            }
        }
        // Disconnected unreachable island (x=20..80, y=180..210) separated by solid wall y=160..179
        for (int y = 180; y < 210; y++)
            for (int x = 20; x < 80; x++)
                walk[y * w + x] = 3;

        var terrain = new Poe2Live.TerrainData(walk, w, h);
        var tilePaths = new List<Poe2Live.TilePathEntry>
        {
            new("Art/Models/Terrain/Road_Straight_01.tdt", new NumVec2(240f, 100f), 85),        // boring + frequent
            new("Art/Models/Terrain/Act1/SwollenBossChamber.tdt", new NumVec2(430f, 100f), 1), // rare singleton POI!
            new("Art/Models/Terrain/Act1/IslandDecoration.tdt", new NumVec2(50f, 195f), 1),    // unreachable island
        };

        var rarePois = KnownMapCoveragePlanner.ExtractRareTilePois(tilePaths);
        Assert(rarePois.Count == 2 && rarePois.Any(r => r.Label == "SwollenBossChamber"),
            $"Part 1a: Rare tile prior must extract singleton .tdt POIs and exclude boring Road tiles, got count={rarePois.Count}");

        var planner = new KnownMapCoveragePlanner();
        var wp1 = planner.SelectNextWaypoint(0x7601, terrain, 40f, 100f, t0, tilePaths: tilePaths);
        var allWps = planner.SnapshotRemainingWaypoints(40f, 100f);
        Assert(wp1.HasValue && allWps.Count is >= 2 and <= 12,
            $"Part 1b: 520x220 known map must compress into compact AOI Watchman Route (2..12 waypoints), got {allWps.Count}");
        Assert(allWps.All(wp => wp.Y < 165),
            "Part 1c: Connected-component filter must exclude waypoints on unreachable map islands");
        Assert(allWps.Any(wp => wp.Kind == CoverageWaypointKind.RareTilePoi && wp.Label.Contains("SwollenBossChamber")),
            "Part 1d: Known-map tour must include reachable rare .tdt Boss chamber POI");

        // Dynamic obstacle blacklist: blocking wp1 must immediately advance to a different waypoint
        planner.MarkBlockedNear(wp1!.Value.X, wp1.Value.Y, t0.AddMilliseconds(200));
        var wpAfterBlock = planner.SelectNextWaypoint(0x7601, terrain, 40f, 100f, t0.AddMilliseconds(300), tilePaths: tilePaths);
        Assert(wpAfterBlock.HasValue && (wpAfterBlock.Value.X != wp1.Value.X || wpAfterBlock.Value.Y != wp1.Value.Y),
            $"Part 1e: Blocking active waypoint must immediately advance to next tour waypoint (prev=({wp1.Value.X},{wp1.Value.Y}), next={wpAfterBlock})");

        // =========================================================================
        // Part 2: Global Supervisory Modal Guard outside combat
        // =========================================================================
        var modalOpen = true;
        var escTaps = 0;
        var modalInput = new T73MockInput();
        var vClock = new VirtualClock(t0);
        var modalSnap = () => new ScriptGameSnapshot(
            InGame: true, IsFocused: true, AreaCode: "G1_1", AreaLevel: 2, AreaHash: 0x7602, MapVisible: false,
            PlayerGrid: new NumVec2(60f, 60f), PlayerWorld: default, PlayerName: "ModalTest", PlayerLevel: 2,
            Vitals: new Poe2Live.Vitals(100, 100, 50, 50, 0, 0),
            Entities: Array.Empty<Poe2Live.EntityDot>(), Landmarks: Array.Empty<Poe2Live.Landmark>(),
            Terrain: terrain, ExploredCount: 10, IsCellExplored: static (_, _) => true,
            CameraMatrix: null, WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080,
            ModalOverlay: modalOpen
                ? new Poe2Live.ModalOverlayInfo(true, "checkpoint_travel_panel", "CheckpointTravel", 41)
                : Poe2Live.ModalOverlayInfo.Closed);

        var modalRuntime = new T73DynamicRuntime(() =>
        {
            if (modalInput.TappedKeys.Count > escTaps && modalInput.TappedKeys[^1] == 0x1B)
            {
                escTaps = modalInput.TappedKeys.Count;
                modalOpen = false;
            }
            return modalSnap();
        }, modalInput, vClock);

        var tmpDir = CreateTempDir();
        try
        {
            var storage = new ScriptStorage(tmpDir);
            var ctx = new ScriptHostContext(modalRuntime, storage, _ => { }, _ => { }, dryRun: false, CancellationToken.None);
            Assert(ctx.EnsureInputReady("nav:stepToward", needsMouse: true), "Part 2a: EnsureInputReady must succeed while focused");
            Assert(ctx.GlobalModalDismissCount == 1 && !modalOpen,
                $"Part 2b: Global Modal Guard must send Esc to close Checkpoint modal (dismisses={ctx.GlobalModalDismissCount}, stillOpen={modalOpen})");

            // Calling EnsureInputReady again with modal closed must NEVER blind-press Esc
            var tapsBefore = modalInput.TappedKeys.Count;
            vClock.Advance(TimeSpan.FromSeconds(1));
            Assert(ctx.EnsureInputReady("nav:stepToward2", needsMouse: true), "Part 2c: EnsureInputReady must succeed when modal is closed");
            Assert(modalInput.TappedKeys.Count == tapsBefore,
                "Part 2d: Global Modal Guard must NEVER blind-press Esc when no modal panel is open");

            // =========================================================================
            // Part 3: Multi-Monster Pack Repulsion (never roll into dense monster pack)
            // =========================================================================
            var arenaWalk = new byte[120 * 120];
            for (int y = 10; y < 110; y++)
                for (int x = 10; x < 110; x++)
                    arenaWalk[y * 120 + x] = 5;
            var arenaTerrain = new Poe2Live.TerrainData(arenaWalk, 120, 120);
            var playerPos = new NumVec2(60f, 60f);
            // Urgent Circle slam centered slightly West of player so East looks slightly shorter to exit,
            // BUT East (+X) has a dense 5-monster pack at (70..75, 58..62) while West/South is open!
            var slamHazard = new GroundHazard(
                EntityId: 7601,
                Metadata: "Metadata/Effects/BossSlam",
                ShortName: "BossSlam",
                Grid: new NumVec2(58f, 60f),
                Radius: 9.5f,
                DistanceFromPlayer: 2.0f,
                ThreatWeight: 3.0f,
                Shape: HazardShapeKind.Circle,
                TimeToImpactMs: 260f);
            var denseEastPack = new NumVec2[]
            {
                new(70f, 60f), new(72f, 58f), new(72f, 62f), new(74f, 60f), new(71f, 60f),
            };
            var rangedPolicy = new POE2Radar.Core.Combat.CombatRangePolicy
            {
                PreferredMinRange = 20f,
                PreferredMaxRange = 42f,
                ForbidRollIntoMonsters = true,
                MinLandingMonsterClearance = 10f,
                MaxAcceptableLandingEnemies = 0,
            };
            var evasionPolicy = new POE2Radar.Core.Combat.CombatEvasionPolicy
            {
                Enabled = true,
                BaseHazardMargin = 2.5f,
                DodgeRollDistance = 8f,
                MonsterDensityPenaltyWeight = 80f,
            };

            var escapePlan = POE2Radar.Core.Combat.TacticalPositioningEngine.PlanHazardEscape(
                playerPos, arenaTerrain, [slamHazard], slamHazard, denseEastPack,
                rangedPolicy, evasionPolicy, canDodgeRoll: true);
            Assert(escapePlan.Kind is POE2Radar.Core.Combat.PositioningMoveKind.RollEscape or POE2Radar.Core.Combat.PositioningMoveKind.WalkKite,
                $"Part 3a: Must find valid hazard escape, got {escapePlan.Kind} ({escapePlan.Reason})");
            Assert(escapePlan.LandingNearbyEnemies == 0 && escapePlan.TargetGrid.X <= 65f,
                $"Part 3b: Pack-safe evasion must NEVER escape into the dense East monster pack (target=({escapePlan.TargetGrid.X:F1},{escapePlan.TargetGrid.Y:F1}), nearby={escapePlan.LandingNearbyEnemies})");

            // =========================================================================
            // Part 4: Declarative Honorbuddy-style Mission DSL & 00_act1_mission.js
            // =========================================================================
            var missionCode = storage.Read("00_act1_mission.js");
            Assert(!string.IsNullOrWhiteSpace(missionCode) && missionCode!.Split('\n').Length <= 50,
                $"Part 4a: Built-in 00_act1_mission.js must be concise (<= 50 lines), got {missionCode?.Split('\n').Length ?? 0}");
            var syn = ScriptEngine.ValidateSyntax(missionCode!);
            Assert(syn.Ok, $"Part 4b: 00_act1_mission.js syntax error: {syn.Error}");

            var simScenario = SimScenarios.ClearfellCampaign();
            var simRt = new OfflineSimulatorRuntime(simScenario, t0);
            using var engine = new ScriptEngine(simRt, storage);
            const string dslTestScript = """
                const r1 = NavTo("Una|乌娜|烏娜", { timeoutMs: 3000 });
                const r2 = LootNearby({ maxDist: 30 });
                const r3 = AllocatePassives({});
                const r4 = RunMission([
                  { zone: "G1_town", action: "TalkTo", target: "Una|乌娜|烏娜", milestone: "t76_una" }
                ], { maxPasses: 1 });
                script.set("t76_ok", !!(r1 && r2 && r3 && r4 && r4.ok));
                """;
            Assert(engine.RunCode(dslTestScript, "t76_dsl.js", dryRun: true), "Part 4c: Failed to run Mission DSL script");
            Assert(engine.WaitForExit(10_000), "Part 4d: Mission DSL script timed out");
            var status = engine.GetStatus();
            Assert(status.LastError == null, $"Part 4e: Mission DSL script threw error: {status.LastError}");
            Assert(storage.GetState("t76_ok", false) is true, "Part 4f: All Mission DSL top-level verbs (NavTo/LootNearby/AllocatePassives/RunMission) must execute cleanly");

            // Part 4g: Every standalone per-action live test script (test_01..test_09) must pass Jint syntax & Dry-Run E2E
            Assert(ActionTestScripts.All.Length == 9, $"Part 4g: Expected 9 standalone action test scripts, got {ActionTestScripts.All.Length}");
            foreach (var (sName, _) in ActionTestScripts.All)
            {
                var sCode = storage.Read(sName);
                Assert(!string.IsNullOrWhiteSpace(sCode), $"Part 4g: Built-in action test script '{sName}' was not seeded");
                Assert(!sCode!.Contains("Array.isArray(", StringComparison.Ordinal), $"Part 4g: '{sName}' must not call Array.isArray()");
                var sSyn = ScriptEngine.ValidateSyntax(sCode);
                Assert(sSyn.Ok, $"Part 4g: Syntax error in '{sName}' at {sSyn.Line}:{sSyn.Column}: {sSyn.Error}");
                Assert(engine.RunFile(sName, dryRun: true), $"Part 4g: Failed to start '{sName}'");
                Assert(engine.WaitForExit(8000), $"Part 4g: '{sName}' timed out in dry-run");
                var sSt = engine.GetStatus();
                Assert(sSt.LastError == null, $"Part 4g: '{sName}' threw JS error: {sSt.LastError}");
            }

            // Part 4h: Regression test for live G1_town EnterZone bug:
            // Nearby NPC "ClearfellPosting1" must NOT hijack EnterZone("Clearfell|G1_2|皆伐荒野|皆伐"),
            // Transition entity enriched with "@G1_2|皆伐" must be selected, and repeated step failures must fail fast (ok=false).
            var townWalk = new byte[100 * 100];
            Array.Fill(townWalk, (byte)1);
            var townTerrain = new Poe2Live.TerrainData(townWalk, 100, 100);
            var curAreaCode = "G1_town";
            uint curAreaHash = 0x7601;
            var townLogs = new List<string>();
            var t76Input = new T77PassiveCanvasMockInput(
                onTap: _ => { },
                onMouseMove: (_, _) => { },
                onMouseDown: _ => { },
                onMouseUp: _ => { },
                onMouseClick: (_, _, _) => { curAreaCode = "G1_2"; curAreaHash = 0x7602; });
            var t76Clock = new VirtualClock(t0);
            var t76Rt = new T73DynamicRuntime(() => new ScriptGameSnapshot(
                InGame: true, IsFocused: true, AreaCode: curAreaCode, AreaLevel: 2, AreaHash: curAreaHash, MapVisible: false,
                PlayerGrid: new NumVec2(50f, 50f), PlayerWorld: new Vector3 { X = 50f * Poe2.WorldToGridRatio, Y = 50f * Poe2.WorldToGridRatio },
                PlayerName: "WitchT76", PlayerLevel: 2,
                Vitals: new Poe2Live.Vitals(100, 100, 60, 60, 0, 0),
                Entities:
                [
                    // Decoy town NPC closer to player whose name contains "Clearfell" (exact live G1_town entity #103!)
                    new Poe2Live.EntityDot(103, 0x103, new NumVec2(52f, 50f), new Vector3 { X = 52f * Poe2.WorldToGridRatio, Y = 50f * Poe2.WorldToGridRatio },
                        Poe2Live.EntityCategory.Npc, "Metadata/NPC/Act1/ClearfellPosting1", 0, 0, true, 1, Poe2Live.Rarity.NonMonster, false, IsTargetable: true),
                    // Decoy CLOSED/untargetable gate closer to player (exact live G1_town entity #16, Targetable+0x69==0!)
                    new Poe2Live.EntityDot(16, 0x16, new NumVec2(56f, 50f), new Vector3 { X = 56f * Poe2.WorldToGridRatio, Y = 50f * Poe2.WorldToGridRatio },
                        Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition_Animate@G1_2|皆伐", 0, 0, true, 0, Poe2Live.Rarity.NonMonster, false, IsTargetable: false),
                    // Real OPEN AreaTransition enriched via AreaTransition+0x48 -> WorldAreaRow ("G1_2|皆伐") (exact live G1_town #18!)
                    new Poe2Live.EntityDot(18, 0x18, new NumVec2(64f, 50f), new Vector3 { X = 64f * Poe2.WorldToGridRatio, Y = 50f * Poe2.WorldToGridRatio },
                        Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition_Animate@G1_2|皆伐", 0, 0, true, 0, Poe2Live.Rarity.NonMonster, false, IsTargetable: true),
                ],
                Landmarks: Array.Empty<Poe2Live.Landmark>(),
                Terrain: townTerrain,
                ExploredCount: 100,
                IsCellExplored: static (_, _) => true,
                CameraMatrix: null, WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080), t76Input, t76Clock);
            var t76Api = new ScriptHostApi(t76Rt, storage, msg => townLogs.Add(msg), _ => { }, dryRun: false, CancellationToken.None);
            Assert(ScriptHostContext.ShortName("Metadata/MiscellaneousObjects/AreaTransition_Animate@G1_2|皆伐") == "AreaTransition_Animate",
                "Part 4h1: ShortName must keep stripping @destination suffix so nameplate matching stays intact");
            var matchedTrans = t76Api.World.findTransitions("Clearfell|G1_2|皆伐荒野|皆伐");
            Assert(matchedTrans.Length == 1 && matchedTrans[0].id == 18,
                $"Part 4h2: findTransitions must skip closed #16 and match open targetable Transition #18 (@G1_2|皆伐), got count={matchedTrans.Length} firstId={(matchedTrans.Length > 0 ? matchedTrans[0].id : 0)}");
            var ezRes = t76Api.Mission.enterZone("Clearfell|G1_2|皆伐荒野|皆伐");
            Assert(ezRes?.GetType().GetProperty("ok")?.GetValue(ezRes) is true && curAreaCode == "G1_2",
                $"Part 4h3: EnterZone must bypass ClearfellPosting1 NPC and closed #16, entering open Transition #18 into G1_2 (area={curAreaCode}, logs={string.Join(" | ", townLogs)})");

            // Failing step in RunMission must stop fast (<=3 attempts) with ok=false instead of silently spinning 40 passes
            curAreaCode = "G1_2";
            var failRun = t76Api.Mission.run(new object[]
            {
                new Dictionary<string, object?> { ["zone"] = "G1_2", ["action"] = "UnknownBrokenVerb", ["target"] = "X" },
            }, new Dictionary<string, object?> { ["maxPasses"] = 40 });
            var failOk = failRun?.GetType().GetProperty("ok")?.GetValue(failRun) is true;
            var failExec = Convert.ToInt32(failRun?.GetType().GetProperty("executed")?.GetValue(failRun) ?? 99);
            var failReason = failRun?.GetType().GetProperty("reason")?.GetValue(failRun)?.ToString() ?? "";
            Assert(!failOk && failExec == 3 && failReason.StartsWith("step_failed:", StringComparison.Ordinal),
                $"Part 4h4: RunMission must fail fast on 3 identical failures (ok={failOk}, exec={failExec}, reason={failReason})");

            // Part 4i: En-route Loot ("變形魔符"), Quest POI Interaction ("PrisonerCartDoor" caravan door),
            // and Pre-Planned Global Landmark Route persistence (never abandoning Landmark to roam randomly).
            var charmLoot = LootClassifier.Classify("Metadata/MiscellaneousObjects/WorldItem", "變形魔符");
            Assert(charmLoot.ShouldPickup && charmLoot.Kind == LootKind.Flask,
                $"Part 4i1: Traditional Chinese charm/talisman '變形魔符' must be pickupable, got kind={charmLoot.Kind} pickup={charmLoot.ShouldPickup}");

            var g12Walk = new byte[220 * 120];
            Array.Fill(g12Walk, (byte)1);
            var g12Terrain = new Poe2Live.TerrainData(g12Walk, 220, 120);
            var g12Player = new NumVec2(30f, 60f);
            var caravanOpened = false;
            var varekTargetable = false;
            var lootPicked = false;
            var g12Logs = new List<string>();
            var g12Snap = () =>
            {
                var ents = new List<Poe2Live.EntityDot>
                {
                    // Exact live G1_2 non-interactive decoys that must be ignored
                    new(45, 0x45, new NumVec2(26f, 60f), new Vector3 { X = 26f * Poe2.WorldToGridRatio, Y = 60f * Poe2.WorldToGridRatio },
                        Poe2Live.EntityCategory.Object, "Metadata/Terrain/Gallows/Act1/1_2/Objects/ConquerorsBlocker", 0, 0, false, 0, Poe2Live.Rarity.NonMonster, false, IsTargetable: true),
                    new(39, 0x39, new NumVec2(36f, 60f), new Vector3 { X = 36f * Poe2.WorldToGridRatio, Y = 60f * Poe2.WorldToGridRatio },
                        Poe2Live.EntityCategory.Object, "Metadata/Terrain/Gallows/Act1/1_2/Objects/ConquerorZombieCorpse", 0, 0, false, 0, Poe2Live.Rarity.NonMonster, false, IsTargetable: true),
                    new(25, 0x25, new NumVec2(38f, 60f), new Vector3 { X = 38f * Poe2.WorldToGridRatio, Y = 60f * Poe2.WorldToGridRatio },
                        Poe2Live.EntityCategory.Other, "Metadata/MiscellaneousObjects/CheckpointRadius60", 0, 0, true, 0, Poe2Live.Rarity.NonMonster, false, IsTargetable: true),
                    // Exact live G1_2 Caravan Door (篷车门) + VarekTutorial NPC
                    new(42, 0x42, new NumVec2(46f, 60f), new Vector3 { X = 46f * Poe2.WorldToGridRatio, Y = 60f * Poe2.WorldToGridRatio },
                        Poe2Live.EntityCategory.Object, "Metadata/Terrain/Leagues/Conquerors/Encounters/PrisonerCartDoor", 0, 0, true, 0, Poe2Live.Rarity.NonMonster, Opened: caravanOpened, IsTargetable: !caravanOpened),
                    new(26, 0x26, new NumVec2(47f, 60f), new Vector3 { X = 47f * Poe2.WorldToGridRatio, Y = 60f * Poe2.WorldToGridRatio },
                        Poe2Live.EntityCategory.Npc, "Metadata/NPC/League/Conquerors/VarekTutorial", 0, 0, true, 1, Poe2Live.Rarity.NonMonster, false, IsTargetable: varekTargetable),
                };
                var labels = lootPicked
                    ? Array.Empty<Poe2Live.GroundLabelInfo>()
                    : new[] { new Poe2Live.GroundLabelInfo(0x8001, "Metadata/MiscellaneousObjects/WorldItem", "變形魔符", 1200f, 600f, 125f, 52f, 1600f) };
                return new ScriptGameSnapshot(
                    InGame: true, IsFocused: true, AreaCode: "G1_2", AreaLevel: 2, AreaHash: 0x7612, MapVisible: false,
                    PlayerGrid: g12Player, PlayerWorld: new Vector3 { X = g12Player.X * Poe2.WorldToGridRatio, Y = g12Player.Y * Poe2.WorldToGridRatio },
                    PlayerName: "WitchG12", PlayerLevel: 2,
                    Vitals: new Poe2Live.Vitals(100, 100, 60, 60, 0, 0),
                    Entities: ents,
                    Landmarks: [new Poe2Live.Landmark("Beira of the Rotten (10% Cold Res)", "Boss", new NumVec2(170f, 60f), 108)],
                    Terrain: g12Terrain,
                    ExploredCount: 100,
                    IsCellExplored: static (_, _) => true,
                    CameraMatrix: null, WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080,
                    GroundLabels: labels);
            };
            var attemptedSet = new HashSet<uint>();
            var pickedPoi1 = MissionApi.FindNearbyQuestInteractable(g12Snap(), attemptedSet, maxDist: 48.0);
            Assert(pickedPoi1 is { Id: 42 },
                $"Part 4i2: FindNearbyQuestInteractable must select PrisonerCartDoor #42 over Blockers/Corpses/Checkpoints, got {pickedPoi1?.Id} ({pickedPoi1?.Metadata})");

            // Simulate opening caravan door #42 -> VarekTutorial #26 becomes targetable -> must select #26 next, then null
            attemptedSet.Add(42);
            caravanOpened = true;
            varekTargetable = true;
            var pickedPoi2 = MissionApi.FindNearbyQuestInteractable(g12Snap(), attemptedSet, maxDist: 48.0);
            Assert(pickedPoi2 is { Id: 26 },
                $"Part 4i3: After opening PrisonerCartDoor, FindNearbyQuestInteractable must detect newly targetable VarekTutorial #26, got {pickedPoi2?.Id}");
            attemptedSet.Add(26);
            var pickedPoi3 = MissionApi.FindNearbyQuestInteractable(g12Snap(), attemptedSet, maxDist: 48.0);
            Assert(pickedPoi3 is null,
                $"Part 4i4: After interacting #42 and #26, no decoy object may trigger en-route loop, got {pickedPoi3?.Id} ({pickedPoi3?.Metadata})");

            // Reset & run TryEnRouteLootAndInteract end-to-end: must pick up "變形魔符" AND interact with PrisonerCartDoor #42!
            caravanOpened = false;
            varekTargetable = false;
            var g12Clock = new VirtualClock(t0);
            var g12Clicks = 0;
            var g12Input = new T77PassiveCanvasMockInput(
                onTap: _ => { },
                onMouseMove: (_, _) => { },
                onMouseDown: _ => { },
                onMouseUp: _ => { },
                onMouseClick: (sx, sy, _) =>
                {
                    g12Clicks++;
                    // Label "變形魔符" at 1600p (1200+62.5, 600+26)*0.675 = (852, 423)
                    if (Math.Abs(sx - 852) <= 45 && Math.Abs(sy - 423) <= 35)
                        lootPicked = true;
                    else
                    {
                        g12Player = new NumVec2(44f, 60f);
                        caravanOpened = true;
                    }
                });
            var g12Rt = new T73DynamicRuntime(g12Snap, g12Input, g12Clock);
            var g12Api = new ScriptHostApi(g12Rt, storage, msg => g12Logs.Add(msg), _ => { }, dryRun: false, CancellationToken.None);
            var enRouteActed = g12Api.Mission.TryEnRouteLootAndInteract("T76", autoLoot: true, autoInteractPoi: true, combatRadius: 36.0, forceLoot: true);
            Assert(enRouteActed && lootPicked && caravanOpened && g12Clicks >= 2,
                $"Part 4i5: TryEnRouteLootAndInteract must pick up '變形魔符' AND open PrisonerCartDoor #42 (acted={enRouteActed}, loot={lootPicked}, caravan={caravanOpened}, clicks={g12Clicks}, logs={string.Join(" | ", g12Logs)})");

            // Part 4j: Dynamic Terrain Revision Hot-Refresh + Event-Driven Replan + Pure Pursuit Lookahead
            // + Independent ProgressChecker (idle 900ms onEnRouteTick must NEVER mask stuck detection)
            // + CampsiteChest ("廢棄儲物箱") POI recognition.
            var dynW = 160;
            var dynH = 80;
            var closedWalk = new byte[dynW * dynH];
            Array.Fill(closedWalk, (byte)5);
            // Vertical gate wall at x=80..83 sealing off the east half (like G1_2 unopened caravan gate)
            for (int y = 0; y < dynH; y++)
                for (int x = 80; x <= 83; x++)
                    closedWalk[y * dynW + x] = 0;
            var openWalk = (byte[])closedWalk.Clone();
            for (int y = 34; y <= 46; y++)
                for (int x = 80; x <= 83; x++)
                    openWalk[y * dynW + x] = 5;

            var activeDynTerrain = new Poe2Live.TerrainData(closedWalk, dynW, dynH, Revision: 1);
            var dynAreaHash = 0x4C14B377u;
            var dynPlayer = new NumVec2(30f, 40f);
            var dynClock = new VirtualClock(t0);
            var dynSnap = () => new ScriptGameSnapshot(
                InGame: true, IsFocused: true, AreaCode: "G1_2", AreaLevel: 2, AreaHash: dynAreaHash,
                MapVisible: false, PlayerGrid: dynPlayer,
                PlayerWorld: new Vector3 { X = dynPlayer.X * Poe2.WorldToGridRatio, Y = dynPlayer.Y * Poe2.WorldToGridRatio },
                PlayerName: "Hero", PlayerLevel: 2,
                Vitals: new Poe2Live.Vitals(100, 100, 60, 60, 0, 0),
                Entities: new List<Poe2Live.EntityDot>
                {
                    new(150, 0x150, new NumVec2(48f, 40f), new Vector3 { X = 48f * Poe2.WorldToGridRatio, Y = 40f * Poe2.WorldToGridRatio },
                        Poe2Live.EntityCategory.Object, "Metadata/Terrain/Gallows/Act1/1_2/Objects/CampsiteChest",
                        0, 0, true, 0, Poe2Live.Rarity.NonMonster, Opened: false, IsTargetable: true),
                },
                Landmarks: Array.Empty<Poe2Live.Landmark>(),
                Terrain: activeDynTerrain, ExploredCount: 0, IsCellExplored: (_, _) => false,
                CameraMatrix: null,
                WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080);

            var campsitePoi = MissionApi.FindNearbyQuestInteractable(dynSnap(), new HashSet<uint>(), maxDist: 48.0);
            Assert(campsitePoi is { Id: 150 },
                $"Part 4j1: FindNearbyQuestInteractable must match G1_2 CampsiteChest (#150), got {campsitePoi?.Id}");

            var dynRt = new T73DynamicRuntime(dynSnap, new T77PassiveCanvasMockInput(_ => { }, (_, _) => { }, _ => { }, _ => { }, (_, _, _) => { }), dynClock);
            var dynApi = new ScriptHostApi(dynRt, storage, _ => { }, _ => { }, dryRun: false, CancellationToken.None);

            // 1) Sealed gate (rev=1): destination (135, 40) cannot reach goal
            var sealedPath = dynApi.Nav.findPath(135, 40);
            var sealedReached = sealedPath.GetType().GetProperty("reachedGoal")?.GetValue(sealedPath) is true;
            Assert(!sealedReached, "Part 4j2: Sealed gate (rev=1) must not report reachedGoal=true across wall");

            // 2) KnownMapCoveragePlanner on rev=1 stays trapped west of x=80, then expands east on rev=2!
            var dynCov = new KnownMapCoveragePlanner();
            _ = dynCov.SelectNextWaypoint(0x4C14B377, activeDynTerrain, dynPlayer.X, dynPlayer.Y, dynClock.UtcNow);
            var westOnly = dynCov.SnapshotRemainingWaypoints(dynPlayer.X, dynPlayer.Y);
            Assert(westOnly.All(w => w.X < 80), "Part 4j3: Before gate opens (rev=1), coverage waypoints must stay west of gate");

            // 3) Simulate dynamic gate opening in memory (rev=2) triggered by RequestTerrainRefresh
            dynRt.OnTerrainRefreshRequested = () => activeDynTerrain = new Poe2Live.TerrainData(openWalk, dynW, dynH, Revision: 2);
            activeDynTerrain = new Poe2Live.TerrainData(openWalk, dynW, dynH, Revision: 2);
            var openPath = dynApi.Nav.findPath(135, 40);
            var openFound = openPath.GetType().GetProperty("found")?.GetValue(openPath) is true;
            var openReached = openPath.GetType().GetProperty("reachedGoal")?.GetValue(openPath) is true;
            Assert(openFound && openReached,
                $"Part 4j4: After TerrainData.Revision bumps (1->2) on gate open, NavApi must invalidate caches and find full path (found={openFound}, reached={openReached})");

            _ = dynCov.SelectNextWaypoint(0x4C14B377, activeDynTerrain, dynPlayer.X, dynPlayer.Y, dynClock.UtcNow);
            var expandedWps = dynCov.SnapshotRemainingWaypoints(dynPlayer.X, dynPlayer.Y);
            Assert(expandedWps.Any(w => w.X > 85),
                "Part 4j5: KnownMapCoveragePlanner must rebuild on TerrainData.Revision bump and include newly opened east zone");

            // 3b) Same-zone dynamic TerrainData.Revision churn (rev 2->3) must PRESERVE visited landmarks/waypoints
            //     and already-explored cells instead of resetting the tour and ping-ponging back to visited POIs!
            var westLandmark = new List<Poe2Live.Landmark>
            {
                new("T2_WeaponDrop_West", "Metadata/Terrain/Gallows/Act1/1_5/Objects/T2_WeaponDrop_08.tdt", new NumVec2(55, 40), 1),
                new("T2_WeaponDrop_East", "Metadata/Terrain/Gallows/Act1/1_5/Objects/T2_WeaponDrop_09.tdt", new NumVec2(140, 40), 1),
            };
            var churnCov = new KnownMapCoveragePlanner();
            var rev2Terrain = new Poe2Live.TerrainData(openWalk, dynW, dynH, Revision: 2);
            _ = churnCov.SelectNextWaypoint(0x4C14B378, rev2Terrain, 20f, 40f, dynClock.UtcNow, landmarks: westLandmark);
            // Walk onto westLandmark (55, 40) so it is visited & persistently swept
            _ = churnCov.SelectNextWaypoint(0x4C14B378, rev2Terrain, 55f, 40f, dynClock.UtcNow.AddSeconds(1), landmarks: westLandmark);
            var rev3Terrain = new Poe2Live.TerrainData(openWalk, dynW, dynH, Revision: 3);
            var afterChurnWp = churnCov.SelectNextWaypoint(
                0x4C14B378, rev3Terrain, 65f, 40f, dynClock.UtcNow.AddSeconds(2),
                landmarks: westLandmark,
                isExplored: (gx, gy) => gx <= 75);
            var afterChurnRem = churnCov.SnapshotRemainingWaypoints(65f, 40f);
            Assert(afterChurnWp.HasValue && afterChurnWp.Value.X > 85 && afterChurnRem.All(w => w.X > 75),
                $"Part 4j5b: Same-zone TerrainData.Revision churn (2->3) must preserve visited coverage/landmarks and never backtrack into explored west wing (next={afterChurnWp}, rem={afterChurnRem.Count})");

            // 4) Pure Pursuit Lookahead + Single-Source Overlay Telemetry (never clicks player's own feet)
            var stepRes = dynApi.Nav.stepToward(135, 40);
            var stepMoved = stepRes.GetType().GetProperty("moved")?.GetValue(stepRes) is true;
            Assert(stepMoved && dynRt.LastHighlightPath is { Count: >= 2 } && dynRt.LastLookahead is { } la,
                "Part 4j6: stepToward must publish single-source remaining navigation line and Pure Pursuit lookahead carrot");
            var laDist = MathF.Sqrt((dynRt.LastLookahead!.Value.X - dynPlayer.X) * (dynRt.LastLookahead!.Value.X - dynPlayer.X)
                + (dynRt.LastLookahead!.Value.Y - dynPlayer.Y) * (dynRt.LastLookahead!.Value.Y - dynPlayer.Y));
            Assert(laDist >= 6.0f && laDist <= 30.0f,
                $"Part 4j7: Pure Pursuit lookahead carrot must stay in [6..30] cells ahead (never click own feet), got {laDist:F1}");

            // 5) Independent ProgressChecker: idle onEnRouteTick returning false every 900ms must NOT mask stuck detection!
            var idleTickCalls = 0;
            var stuckRes = dynApi.Nav.MoveToAlongPlannedRoute(
                135, 40,
                new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["timeoutMs"] = 12000,
                    ["stuckTimeoutMs"] = 1800,
                    ["maxStuckRecoveries"] = 2,
                    ["stepDelayMs"] = 120,
                },
                shouldAbortEarly: null,
                onAfterCombat: null,
                onEnRouteTick: () => { idleTickCalls++; return false; });
            var stuckReason = stuckRes.GetType().GetProperty("reason")?.GetValue(stuckRes)?.ToString() ?? "";
            Assert(stuckReason == "stuck_aborted" && idleTickCalls >= 2,
                $"Part 4j8: Idle 900ms onEnRouteTick returning false must NOT mask stuck detection (expected stuck_aborted, got reason='{stuckReason}', idleTicks={idleTickCalls})");

            // 6) Cross-zone cache isolation: calling findPath on a new zone (Revision=1) must NEVER poison
            // _cachedAreaHash and cause stepToward to reuse a stale route from the previous zone.
            activeDynTerrain = new Poe2Live.TerrainData(openWalk, dynW, dynH, Revision: 1);
            dynAreaHash = 0x4C14B377u;
            _ = dynApi.Nav.stepToward(135, 40);
            Assert(dynRt.LastHighlightPath is { Count: >= 2 } openHp && openHp[^1].X >= 130,
                "Part 4j9a: Setup expected open route to (135,40) to be cached in Zone A");

            dynAreaHash = 0x4C14B999u; // New zone with sealed wall at x=80..83 and Revision=1
            activeDynTerrain = new Poe2Live.TerrainData(closedWalk, dynW, dynH, Revision: 1);
            _ = dynApi.Nav.findPath(35, 40); // Triggers GetOrBuildWallClearance on new zone
            _ = dynApi.Nav.stepToward(135, 40);
            Assert(dynRt.LastHighlightPath is { Count: >= 2 } sealedHp && sealedHp[^1].X < 80,
                $"Part 4j9b: Zone change + findPath must invalidate route cache (expected sealed endpoint X<80, got X={dynRt.LastHighlightPath?[^1].X})");

            // 7) NavigatorService _blockedCells must clear on TerrainData.Revision bump (e.g. dynamic gate opens)
            var nsW = 60;
            var nsH = 40;
            var nsWalk1 = new byte[nsW * nsH];
            Array.Fill(nsWalk1, (byte)5);
            for (int y = 0; y < nsH; y++)
                nsWalk1[y * nsW + 30] = 0;
            nsWalk1[20 * nsW + 30] = 5; // Single-cell doorway at (30, 20)
            var nsClock = new VirtualClock(t0);
            var nsInput = new RecordingScriptInput();
            using var nsArbiter = new InputArbiter(nsInput, nsClock);
            var nsWorld = new WorldModel(nsClock);
            List<(int X, int Y)>? nsLastPath = null;
            var nsNav = new NavigatorService(nsClock, setPathHighlight: (pts, _) => nsLastPath = pts, stuckThresholdMs: 500.0);
            ScriptGameSnapshot MakeNsSnap(Poe2Live.TerrainData td, NumVec2 pos) => new(
                InGame: true, IsFocused: true, AreaCode: "G1_gate", AreaLevel: 2, AreaHash: 0x55AA1122u,
                MapVisible: false, PlayerGrid: pos, PlayerWorld: default,
                PlayerName: "GateHero", PlayerLevel: 2, Vitals: null,
                Entities: Array.Empty<Poe2Live.EntityDot>(), Landmarks: Array.Empty<Poe2Live.Landmark>(),
                Terrain: td, ExploredCount: 0, IsCellExplored: static (_, _) => false,
                CameraMatrix: null, WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080);

            var nsT1 = new Poe2Live.TerrainData(nsWalk1, nsW, nsH, Revision: 1);
            var nsPos = new NumVec2(28f, 20f);
            _ = nsNav.StepToward(MakeNsSnap(nsT1, nsPos), nsWorld, nsArbiter, 45f, 20f); // baseline sample
            nsClock.Advance(TimeSpan.FromMilliseconds(600));
            _ = nsNav.StepToward(MakeNsSnap(nsT1, nsPos), nsWorld, nsArbiter, 45f, 20f); // Tier 1 sidestep
            nsClock.Advance(TimeSpan.FromMilliseconds(600));
            var tier2Res = nsNav.StepToward(MakeNsSnap(nsT1, nsPos), nsWorld, nsArbiter, 45f, 20f); // Tier 2 marks (30,20) blocked!
            Assert(tier2Res.Note == "stuck_tier2_no_alt_path",
                $"Part 4j10a: Tier 2 at sole doorway (30,20) must block cell and report stuck_tier2_no_alt_path, got '{tier2Res.Note}'");

            // Now gate refreshes in memory (Revision 1 -> 2): _blockedCells must clear so global path reaches (45,20) across x=30!
            nsLastPath = null;
            var nsT2 = new Poe2Live.TerrainData(nsWalk1, nsW, nsH, Revision: 2);
            var afterRevRes = nsNav.StepToward(MakeNsSnap(nsT2, new NumVec2(25f, 20f)), nsWorld, nsArbiter, 45f, 20f);
            Assert(afterRevRes.Status == NavStepStatus.Moving && nsLastPath is { Count: >= 2 } && nsLastPath[^1].X >= 44,
                $"Part 4j10b: After TerrainData.Revision bumps (1->2), NavigatorService must clear _blockedCells and route through doorway to (45,20) (status={afterRevRes.Status}, endX={nsLastPath?[^1].X}, next=({afterRevRes.NextX},{afterRevRes.NextY}), note={afterRevRes.Note})");

            // 8) MoveToInternal must refresh snapshot 's' after onEnRouteTick() == true so lastPos is not overwritten by stale pre-tick pos
            dynAreaHash = 0x4C14B377u;
            activeDynTerrain = new Poe2Live.TerrainData(openWalk, dynW, dynH, Revision: 3);
            dynPlayer = new NumVec2(30f, 40f);
            var enRouteMovedOnce = false;
            var stalePosRes = dynApi.Nav.MoveToAlongPlannedRoute(
                135, 40,
                new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["timeoutMs"] = 650,
                    ["stuckTimeoutMs"] = 550,
                    ["maxStuckRecoveries"] = 0,
                    ["stepDelayMs"] = 200,
                },
                shouldAbortEarly: null,
                onAfterCombat: null,
                onEnRouteTick: () =>
                {
                    if (!enRouteMovedOnce)
                    {
                        enRouteMovedOnce = true;
                        dynPlayer = new NumVec2(42f, 40f);
                        return true;
                    }
                    return false;
                });
            var stalePosReason = stalePosRes.GetType().GetProperty("reason")?.GetValue(stalePosRes)?.ToString() ?? "";
            Assert(stalePosReason == "stuck_aborted",
                $"Part 4j11: MoveToInternal must refresh snapshot after onEnRouteTick()==true instead of overwriting lastPos with stale pos (expected stuck_aborted, got '{stalePosReason}')");

            // 9) Gate-Bridge Discovery (exact G1_2 ConquerorsBlocker AOI ping-pong repro):
            // Player is inside Comp 1 (x=120..240, y=40..160) at (180,100). Goal is east at (350,100) across a wide
            // 60-cell cliff (x=241..300), connected ONLY via a thin 12-cell gate on the WEST (x=109..120, y=94..106)
            // looping north around to (350,100). Both gate-CLOSED (IsGateBridge=true) and gate-OPEN (ReachedGoal=true)
            // MUST route WEST toward the gate (never 180-deg flipping EAST into the dead-end cliff at x=240!).
            const int gbW = 400, gbH = 200;
            var gbClosed = new byte[gbW * gbH];
            // Comp 1: player pocket (x=120..240, y=74..160), separated from north highway by 44-cell cliff and east arena by 65-cell cliff
            for (int y = 74; y <= 160; y++)
                for (int x = 120; x <= 240; x++)
                    gbClosed[y * gbW + x] = 5;
            // Comp 2: outer west corridor (x=40..107, y=16..160) + north highway (x=40..380, y=16..30) + east arena (x=305..380, y=16..160)
            for (int y = 16; y <= 160; y++)
                for (int x = 40; x <= 107; x++)
                    gbClosed[y * gbW + x] = 5;
            for (int y = 16; y <= 30; y++)
                for (int x = 40; x <= 380; x++)
                    gbClosed[y * gbW + x] = 5;
            for (int y = 16; y <= 160; y++)
                for (int x = 305; x <= 380; x++)
                    gbClosed[y * gbW + x] = 5;

            var gbClosedRes = AStarPathfinder.FindGlobalPath(gbClosed, gbW, gbH, 180, 100, 350, 100);
            Assert(gbClosedRes is { IsGateBridge: true, ReachedGoal: false }
                && gbClosedRes.Value.Path.Points[^1].X <= 128,
                $"Part 4j12: Closed thin west gate must trigger Gate-Bridge WEST to x<=128 (never dead-end cliff x=240), got has={gbClosedRes.HasValue} bridge={gbClosedRes?.IsGateBridge} reached={gbClosedRes?.ReachedGoal} end={gbClosedRes?.Path.Points[^1]}");

            // Even when standing right against the Euclidean-closest dead-end cliff (238,100) where coarse partial A* returns null:
            var gbCliffRes = AStarPathfinder.FindGlobalPath(gbClosed, gbW, gbH, 238, 100, 350, 100);
            Assert(gbCliffRes is { IsGateBridge: true, ReachedGoal: false }
                && gbCliffRes.Value.Path.Points[^1].X <= 128,
                $"Part 4j12b: Standing at Euclidean-closest cliff (238,100) must still trigger Gate-Bridge WEST to x<=128, got has={gbCliffRes.HasValue} bridge={gbCliffRes?.IsGateBridge} end={gbCliffRes?.Path.Points[^1]}");

            var gbOpen = (byte[])gbClosed.Clone();
            for (int y = 94; y <= 106; y++)
                for (int x = 108; x <= 119; x++)
                    gbOpen[y * gbW + x] = 5;
            var gbOpenRes = AStarPathfinder.FindGlobalPath(gbOpen, gbW, gbH, 180, 100, 350, 100);
            Assert(gbOpenRes is { ReachedGoal: true, IsGateBridge: false }
                && gbOpenRes.Value.Path.Points.Take(20).Any(pt => pt.X < 165),
                $"Part 4j13: Open west gate must also head WEST in the same direction (zero AOI ping-pong), got reached={gbOpenRes?.ReachedGoal} bridge={gbOpenRes?.IsGateBridge}");

            // 10) Lore signboards like ClearfellPosting3 ("犯罪通知") must NEVER trigger en-route POI detour
            var loreSnap = new ScriptGameSnapshot(
                InGame: true, IsFocused: true, AreaCode: "G1_2", AreaLevel: 2, AreaHash: 0x4C14B377u,
                MapVisible: false, PlayerGrid: new NumVec2(780f, 1030f), PlayerWorld: default,
                PlayerName: "Hero", PlayerLevel: 2, Vitals: null,
                Entities: new List<Poe2Live.EntityDot>
                {
                    new(85, 0x85, new NumVec2(783.5f, 1048.5f), default,
                        Poe2Live.EntityCategory.Npc, "Metadata/NPC/Four_Act1/ClearfellPosting3",
                        0, 0, true, 1, Poe2Live.Rarity.NonMonster, false, IsTargetable: true, HasQuestMarker: true),
                },
                Landmarks: Array.Empty<Poe2Live.Landmark>(),
                Terrain: activeDynTerrain, ExploredCount: 0, IsCellExplored: static (_, _) => false,
                CameraMatrix: null, WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080);
            var lorePoi = MissionApi.FindNearbyQuestInteractable(loreSnap, new HashSet<uint>(), maxDist: 48.0);
            Assert(lorePoi is null,
                $"Part 4j14: Lore noticeboard ClearfellPosting3 must be excluded from en-route POI interaction, got {lorePoi?.Metadata}");

            // Part 4k: Boss-only matching (prevent G1_2 trash mob UrchinHag1 from hijacking Beira KillBoss),
            // BossStrategyRegistry tight UrchinHagBoss match, G1_4 OldForestGlyph1 exclusion, and TalkTo landmark routing.
            var trashStrat = POE2Radar.Core.Domain.BossStrategyRegistry.Match("Metadata/Monsters/Hags/UrchinHag1@2", "G1_2");
            Assert(trashStrat.Id != "a1_beira",
                $"Part 4k1: Normal trash mob UrchinHag1 must NOT match a1_beira strategy, got {trashStrat.Id}");
            var realBeiraStrat = POE2Radar.Core.Domain.BossStrategyRegistry.Match("Metadata/Monsters/Hags/UrchinHagBoss@2", "G1_2");
            Assert(realBeiraStrat.Id == "a1_beira",
                $"Part 4k2: Real Beira metadata UrchinHagBoss@2 must match a1_beira strategy, got {realBeiraStrat.Id}");

            var hagSnapEntities = new List<Poe2Live.EntityDot>
            {
                new(501, 0x501, new NumVec2(40f, 40f), default,
                    Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Hags/UrchinHag1@2",
                    100, 100, false, 0, Poe2Live.Rarity.Normal, false, IsBoss: false, IsTargetable: true),
                new(502, 0x502, new NumVec2(45f, 40f), default,
                    Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Hags/UrchinHag1@2",
                    150, 150, false, 0, Poe2Live.Rarity.Rare, false, IsBoss: false, IsTargetable: true),
            };
            var hagSnap = () => new ScriptGameSnapshot(
                InGame: true, IsFocused: true, AreaCode: "G1_2", AreaLevel: 2, AreaHash: 0x4C14B377u,
                MapVisible: false, PlayerGrid: new NumVec2(30f, 40f), PlayerWorld: default,
                PlayerName: "Hero", PlayerLevel: 3, Vitals: new Poe2Live.Vitals(100, 100, 60, 60, 0, 0),
                Entities: hagSnapEntities,
                Landmarks: [new Poe2Live.Landmark("The Corpse Tree (waypoint)", "CorpseTree", new NumVec2(90f, 40f), 12)],
                Terrain: activeDynTerrain, ExploredCount: 0, IsCellExplored: static (_, _) => false,
                CameraMatrix: null, WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080);
            var hagRt = new T73DynamicRuntime(hagSnap, new T77PassiveCanvasMockInput(_ => { }, (_, _) => { }, _ => { }, _ => { }, (_, _, _) => { }), dynClock);
            var hagApi = new ScriptHostApi(hagRt, storage, _ => { }, _ => { }, dryRun: true, CancellationToken.None);

            // Even with legacy broad pattern "Beira|UrchinHag", FindMatchingBoss MUST ignore Normal/Rare trash mobs
            var trashBossMatch = hagApi.Mission.FindMatchingBoss("Beira|UrchinHag|UrchinHagBoss", 240.0);
            Assert(trashBossMatch is null,
                $"Part 4k3: FindMatchingBoss must reject Normal/Rare trash UrchinHag1 even under broad pattern, got id={trashBossMatch?.id} ({trashBossMatch?.metadata})");

            // Adding real Unique Boss UrchinHagBoss@2 must match cleanly
            hagSnapEntities.Add(new(503, 0x503, new NumVec2(60f, 40f), default,
                Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Hags/UrchinHagBoss@2",
                450, 450, true, 0, Poe2Live.Rarity.Unique, false, IsBoss: true, IsTargetable: true));
            var realBossMatch = hagApi.Mission.FindMatchingBoss("Beira|UrchinHagBoss|HagWitch", 240.0);
            Assert(realBossMatch is { id: 503 },
                $"Part 4k4: FindMatchingBoss must match real Unique Boss UrchinHagBoss@2 (#503), got {realBossMatch?.id}");

            // G1_4 OldForestGlyph1 lore glyph must be excluded from en-route POI interaction
            var glyphSnap = new ScriptGameSnapshot(
                InGame: true, IsFocused: true, AreaCode: "G1_4", AreaLevel: 4, AreaHash: 0x7DE9917Bu,
                MapVisible: false, PlayerGrid: new NumVec2(615f, 1160f), PlayerWorld: default,
                PlayerName: "Hero", PlayerLevel: 3, Vitals: null,
                Entities: new List<Poe2Live.EntityDot>
                {
                    new(204, 0x204, new NumVec2(622.5f, 1173.5f), default,
                        Poe2Live.EntityCategory.Npc, "Metadata/NPC/Four_Act1/OldForestGlyph1",
                        0, 0, true, 1, Poe2Live.Rarity.NonMonster, false, IsTargetable: true, HasQuestMarker: true),
                },
                Landmarks: Array.Empty<Poe2Live.Landmark>(),
                Terrain: activeDynTerrain, ExploredCount: 0, IsCellExplored: static (_, _) => false,
                CameraMatrix: null, WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080);
            Assert(MissionApi.FindNearbyQuestInteractable(glyphSnap, new HashSet<uint>(), maxDist: 48.0) is null,
                "Part 4k5: G1_4 lore glyph OldForestGlyph1 must be excluded from en-route POI interaction");

            // TalkTo with separate landmark ("Corpse Tree") must navigate via landmark in dry-run even when NPC is not yet in AOI
            var talkLmRes = hagApi.Mission.talkTo(
                "HoodedMentorOldForestInTree|HoodedMentor|UnaTreeSummon",
                new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["landmark"] = "Corpse Tree" });
            Assert(talkLmRes.GetType().GetProperty("ok")?.GetValue(talkLmRes) is true,
                $"Part 4k6: TalkTo with landmark='Corpse Tree' must route via landmark in dry-run, got {talkLmRes}");

            // =========================================================================
            // Part 4l: Full-Bag Honest Detection + Closed-Loop SellInTown + Auto Checkpoint/Waypoint
            //          Activation + Complete Monster Clearing + Strict Prerequisite Mission Guard
            // =========================================================================

            // Part 4l1: Full-bag ground loot click where label stays & reallocates address/jiggles must NEVER
            // inflate 'picked', must blacklist, and must latch isInventoryFull() after 3 rejects (stopping spam!).
            var l1Clock = new VirtualClock(t0);
            var l1Clicks = 0;
            var l1Labels = new List<Poe2Live.GroundLabelInfo>();
            var l1Input = new T77PassiveCanvasMockInput(
                onTap: _ => { },
                onMouseMove: (_, _) => { },
                onMouseDown: _ => { },
                onMouseUp: _ => { },
                onMouseClick: (_, _, _) => l1Clicks++);
            ScriptGameSnapshot MakeL1Snap()
            {
                // Simulate PoE2 reallocating ground label address & jiggling 6px on every full-bag reject
                var jitter = (l1Clicks % 2) * 6f;
                var addr = (nint)(0x5000 + l1Clicks * 0x10);
                var labels = new List<Poe2Live.GroundLabelInfo>
                {
                    new(addr, "Metadata/Items/Quivers/QuiverNew1", "寬頭箭袋", 900f + jitter, 520f + jitter, 140f, 32f, 1600f),
                    new(addr + 0x100, "Metadata/Items/Weapons/Bow1", "短弓", 1120f + jitter, 520f + jitter, 110f, 32f, 1600f),
                };
                return new ScriptGameSnapshot(
                    InGame: true, IsFocused: true, AreaCode: "G1_5", AreaLevel: 5, AreaHash: 0xB93C8223u,
                    MapVisible: false, PlayerGrid: new NumVec2(50f, 40f), PlayerWorld: default,
                    PlayerName: "Hero", PlayerLevel: 5, Vitals: new Poe2Live.Vitals(100, 100, 60, 60, 0, 0),
                    Entities: Array.Empty<Poe2Live.EntityDot>(), Landmarks: Array.Empty<Poe2Live.Landmark>(),
                    Terrain: activeDynTerrain, ExploredCount: 0, IsCellExplored: static (_, _) => false,
                    CameraMatrix: null, WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080,
                    GroundLabels: labels);
            }
            var l1Rt = new T73DynamicRuntime(MakeL1Snap, l1Input, l1Clock);
            var l1Api = new ScriptHostApi(l1Rt, storage, _ => { }, _ => { }, dryRun: false, CancellationToken.None);
            var l1Res = l1Api.Loot.pickupNearby(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["maxDist"] = 50.0,
                ["maxItems"] = 12,
                ["timeoutMs"] = 6000,
            });
            var l1Picked = Convert.ToInt32(l1Res.GetType().GetProperty("picked")?.GetValue(l1Res) ?? -1);
            var l1Full = l1Res.GetType().GetProperty("inventoryFull")?.GetValue(l1Res) is true;
            Assert(l1Picked == 0 && l1Full && l1Api.Loot.isInventoryFull() && l1Clicks <= 4,
                $"Part 4l1a: Full-bag clicks where labels stay/reallocate must report picked=0, latch isInventoryFull=true, and stop within <=4 clicks (picked={l1Picked}, full={l1Full}, clicks={l1Clicks})");

            var l1ClicksBeforeSecond = l1Clicks;
            var l1Res2 = l1Api.Loot.pickupNearby(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["maxItems"] = 6 });
            var l1Reason2 = l1Res2.GetType().GetProperty("reason")?.GetValue(l1Res2)?.ToString() ?? "";
            Assert(l1Clicks == l1ClicksBeforeSecond && l1Reason2 == "inventory_full",
                $"Part 4l1b: Subsequent pickupNearby while full must suppress equipment clicks completely (clicksDelta={l1Clicks - l1ClicksBeforeSecond}, reason={l1Reason2})");

            // Part 4l2: Closed-loop SellInTown using PoE2's built-in HUD create_portal_button
            // (click HUD portal button -> Portal -> Town -> Vendor -> Ctrl+Click bulky gear only -> Esc -> Return Portal)
            var l2Clock = new VirtualClock(t0);
            var l2Area = "G1_5";
            var l2Hash = 0x2020u;
            var l2Player = new NumVec2(40f, 40f);
            var l2PortalSpawned = false;
            var l2TappedFallbackT = false;
            var l2ClickedPortalBtn = false;
            var l2DlgOpen = false;
            var l2VendorOpen = false;
            var l2InvOpen = false;
            var l2Gold = 155;
            var l2CtrlHeld = false;
            var l2ProtectedClicked = false;
            var l2CursorX = 0;
            var l2CursorY = 0;
            var l2PortalHudBtn = new Poe2Live.UiNode(0xF01, "create_portal_button", 2155f, 1429f, 73f, 43f, true, 2);
            const string l2ScrollRaw = """
                Item Class: Stackable Currency
                Rarity: Currency
                Scroll of Wisdom
                --------
                Stack Size: 14/40
                """;
            const string l2OrbRaw = """
                Item Class: Stackable Currency
                Rarity: Currency
                Orb of Transmutation
                --------
                Stack Size: 3/40
                """;
            const string l2QuiverRaw = """
                Item Class: Quivers
                Rarity: Normal
                Broadhead Quiver
                --------
                Adds 1 to 3 Physical Damage to Attacks
                """;
            const string l2HelmRaw = """
                Item Class: Helmets
                Rarity: Normal
                Twig Circlet
                --------
                Energy Shield: 12
                """;
            var l2InvItems = new List<(Poe2Live.InventorySlotItem Slot, string Raw)>
            {
                // Protected 1x1 stackables in cols 0..1 (scale at 1920x1080 = 0.675 -> abs (1884, 886) = screen (1272, 598))
                (new(0xA1, Col: 0, Row: 0, CellsW: 1, CellsH: 1, AbsX: 1884f, AbsY: 886f, Width: 78f, Height: 78f, Text: "14"), l2ScrollRaw),
                (new(0xA2, Col: 1, Row: 0, CellsW: 1, CellsH: 1, AbsX: 1962f, AbsY: 886f, Width: 78f, Height: 78f, Text: "3"), l2OrbRaw),
                // Sellable bulky gear (2x3 quiver + 2x2 helm)
                (new(0xB1, Col: 2, Row: 0, CellsW: 2, CellsH: 3, AbsX: 2040f, AbsY: 886f, Width: 156f, Height: 234f, Text: ""), l2QuiverRaw),
                (new(0xB2, Col: 4, Row: 0, CellsW: 2, CellsH: 2, AbsX: 2196f, AbsY: 886f, Width: 156f, Height: 156f, Text: ""), l2HelmRaw),
            };
            var l2Cam = new float[16];
            l2Cam[0] = 0.0005f;
            l2Cam[5] = 0.0005f;
            l2Cam[15] = 1f;
            T73DynamicRuntime? l2Rt = null;
            var l2Input = new T77PassiveCanvasMockInput(
                onTap: vk =>
                {
                    if (vk == 0x54 && l2Area == "G1_5")
                        l2TappedFallbackT = true; // Must NOT tap unbound 'T' when HUD create_portal_button is visible!
                    else if (vk == 0x49 && l2Area == "G1_town") // 'I' toggles Inventory for Ctrl+C scan
                        l2InvOpen = !l2InvOpen;
                    else if (vk == 0x43 && l2CtrlHeld && l2InvOpen && l2Rt is not null) // Ctrl+C copies hovered item text
                    {
                        var invScale = 1080.0 / 1600.0;
                        foreach (var (it, raw) in l2InvItems)
                        {
                            if (l2CursorX >= it.AbsX * invScale - 2 && l2CursorX <= (it.AbsX + it.Width) * invScale + 2
                                && l2CursorY >= it.AbsY * invScale - 2 && l2CursorY <= (it.AbsY + it.Height) * invScale + 2)
                            {
                                l2Rt.ClipboardText = raw;
                                break;
                            }
                        }
                    }
                    else if (vk == 0x1B) // 'Esc' closes vendor/inventory/dialog
                    {
                        l2VendorOpen = false;
                        l2InvOpen = false;
                        l2DlgOpen = false;
                    }
                },
                onMouseMove: (sx, sy) => { l2CursorX = sx; l2CursorY = sy; },
                onMouseDown: _ => { },
                onMouseUp: _ => { },
                onMouseClick: (sx, sy, btn) =>
                {
                    if (btn != MouseButton.Left) return;
                    // Check click on HUD create_portal_button ((2155..2228, 1429..1472) * 0.675 = (1454..1504, 964..994))
                    if (l2Area == "G1_5" && !l2PortalSpawned && sx >= 1454 && sx <= 1504 && sy >= 964 && sy <= 994)
                    {
                        l2ClickedPortalBtn = true;
                        l2PortalSpawned = true;
                        return;
                    }
                    if (l2CtrlHeld && l2VendorOpen)
                    {
                        var invScale = 1080.0 / 1600.0;
                        for (int idx = l2InvItems.Count - 1; idx >= 0; idx--)
                        {
                            var it = l2InvItems[idx].Slot;
                            var x0 = it.AbsX * invScale;
                            var y0 = it.AbsY * invScale;
                            var x1 = (it.AbsX + it.Width) * invScale;
                            var y1 = (it.AbsY + it.Height) * invScale;
                            if (sx >= x0 && sx <= x1 && sy >= y0 && sy <= y1)
                            {
                                if (it.CellsW == 1 && it.CellsH == 1)
                                    l2ProtectedClicked = true;
                                l2InvItems.RemoveAt(idx);
                                l2Gold += 80;
                                break;
                            }
                        }
                        return;
                    }
                    if (l2DlgOpen)
                    {
                        l2DlgOpen = false;
                        l2VendorOpen = true;
                        l2InvOpen = true;
                        return;
                    }
                    if (l2Area == "G1_5" && l2PortalSpawned)
                    {
                        l2Area = "G1_town";
                        l2Hash = 0x1010u;
                        l2Player = new NumVec2(40f, 40f);
                        return;
                    }
                    if (l2Area == "G1_town" && !l2VendorOpen && l2InvItems.Count == 4)
                    {
                        l2DlgOpen = true; // Clicked Renly vendor
                        return;
                    }
                    if (l2Area == "G1_town" && !l2VendorOpen && l2InvItems.Count < 4)
                    {
                        l2Area = "G1_5";
                        l2Hash = 0x2020u;
                        l2Player = new NumVec2(40f, 40f);
                    }
                },
                onKeyDown: vk => { if (vk == 0xA2) l2CtrlHeld = true; },
                onKeyUp: vk => { if (vk == 0xA2) l2CtrlHeld = false; });

            ScriptGameSnapshot MakeL2Snap()
            {
                var ents = new List<Poe2Live.EntityDot>();
                if (l2Area == "G1_5" && l2PortalSpawned)
                {
                    ents.Add(new(701, 0x701, new NumVec2(42f, 40f),
                        new Vector3 { X = 42f * Poe2.WorldToGridRatio, Y = 40f * Poe2.WorldToGridRatio, Z = 0f },
                        Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/MultiplexPortal",
                        0, 0, true, 1, Poe2Live.Rarity.NonMonster, false, IsTargetable: true));
                }
                else if (l2Area == "G1_town")
                {
                    ents.Add(new(702, 0x702, new NumVec2(44f, 40f),
                        new Vector3 { X = 44f * Poe2.WorldToGridRatio, Y = 40f * Poe2.WorldToGridRatio, Z = 0f },
                        Poe2Live.EntityCategory.Npc, "Metadata/NPC/Act1/Renly",
                        0, 0, true, 1, Poe2Live.Rarity.NonMonster, false, IsTargetable: true));
                    ents.Add(new(703, 0x703, new NumVec2(38f, 40f),
                        new Vector3 { X = 38f * Poe2.WorldToGridRatio, Y = 40f * Poe2.WorldToGridRatio, Z = 0f },
                        Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/MultiplexPortal",
                        0, 0, true, 1, Poe2Live.Rarity.NonMonster, false, IsTargetable: true));
                }

                var dlg = l2DlgOpen
                    ? new Poe2Live.NpcDialogInfo(true, "倫利", [new Poe2Live.UiNode(0xD1, "購買或出售", 400f, 500f, 240f, 42f, true, 2)], 2844f, 1600f)
                    : Poe2Live.NpcDialogInfo.Closed;
                var occ = l2InvItems.Sum(x => x.Slot.CellArea);
                var invUi = new Poe2Live.InventoryUiInfo(
                    IsInventoryOpen: l2InvOpen, IsVendorWindowOpen: l2VendorOpen, Gold: l2Gold,
                    GridAbsX: 1884f, GridAbsY: 886f, GridWidth: 936f, GridHeight: 390f,
                    Items: l2InvItems.Select(x => x.Slot).ToArray(), OccupiedCells: occ, TotalCells: 60, CanvasHeight: 1600f,
                    PortalHudButton: l2PortalHudBtn);

                return new ScriptGameSnapshot(
                    InGame: true, IsFocused: true, AreaCode: l2Area, AreaLevel: 5, AreaHash: l2Hash,
                    MapVisible: false, PlayerGrid: l2Player,
                    PlayerWorld: new Vector3 { X = l2Player.X * Poe2.WorldToGridRatio, Y = l2Player.Y * Poe2.WorldToGridRatio, Z = 0f },
                    PlayerName: "Hero", PlayerLevel: 5, Vitals: new Poe2Live.Vitals(100, 100, 60, 60, 0, 0),
                    Entities: ents, Landmarks: Array.Empty<Poe2Live.Landmark>(),
                    Terrain: activeDynTerrain, ExploredCount: 0, IsCellExplored: static (_, _) => false,
                    CameraMatrix: l2Cam, WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080,
                    NpcDialog: dlg, InventoryUi: invUi);
            }

            l2Rt = new T73DynamicRuntime(MakeL2Snap, l2Input, l2Clock);
            var l2Api = new ScriptHostApi(l2Rt, storage, _ => { }, _ => { }, dryRun: false, CancellationToken.None);
            l2Api.Loot.markInventoryFull();
            var sellRes = l2Api.Mission.sellInTown();
            var sellOk = sellRes.GetType().GetProperty("ok")?.GetValue(sellRes) is true;
            var soldCnt = Convert.ToInt32(sellRes.GetType().GetProperty("sold")?.GetValue(sellRes) ?? 0);
            var sellReturned = sellRes.GetType().GetProperty("returned")?.GetValue(sellRes) is true;
            Assert(sellOk && l2ClickedPortalBtn && !l2TappedFallbackT && soldCnt == 2 && sellReturned && l2Area == "G1_5" && !l2CtrlHeld
                && !l2ProtectedClicked && l2InvItems.Count == 2 && l2Gold == 315 && !l2Api.Loot.isInventoryFull(),
                $"Part 4l2: SellInTown must click built-in HUD create_portal_button (NOT unbound T) -> sell 2 bulky items (protecting 1x1) -> release Ctrl -> return to G1_5 -> reset full-bag (ok={sellOk}, clickedBtn={l2ClickedPortalBtn}, tapT={l2TappedFallbackT}, sold={soldCnt}, ret={sellReturned}, area={l2Area}, ctrl={l2CtrlHeld}, protClick={l2ProtectedClicked}, rem={l2InvItems.Count}, gold={l2Gold}, full={l2Api.Loot.isInventoryFull()})");

            // Part 4l3: En-route Checkpoint activation (walk within <=13 cells, NEVER click) & Waypoint click + modal dismiss
            var l3Clock = new VirtualClock(t0);
            var l3Player = new NumVec2(30f, 40f);
            var l3WpOpened = false;
            var l3ModalOpen = false;
            var l3EscCount = 0;
            var l3WpActive = false;
            var l3Input = new T77PassiveCanvasMockInput(
                onTap: vk =>
                {
                    if (vk == 0x1B) { l3EscCount++; l3ModalOpen = false; }
                },
                onMouseMove: (_, _) => { },
                onMouseDown: btn =>
                {
                    if (btn == MouseButton.Left && !l3WpActive)
                        l3Player = new NumVec2(MathF.Min(65f, l3Player.X + 10f), 40f);
                },
                onMouseUp: _ => { },
                onMouseClick: (_, _, btn) =>
                {
                    if (btn != MouseButton.Left) return;
                    if (!l3WpActive)
                        l3Player = new NumVec2(MathF.Min(65f, l3Player.X + 10f), 40f);
                    else
                    {
                        l3WpOpened = true;
                        l3ModalOpen = true;
                    }
                });
            ScriptGameSnapshot MakeL3Snap()
            {
                var ents = new List<Poe2Live.EntityDot>();
                if (!l3WpActive)
                {
                    ents.Add(new(801, 0x801, new NumVec2(65f, 40f),
                        new Vector3 { X = 65f * Poe2.WorldToGridRatio, Y = 40f * Poe2.WorldToGridRatio, Z = 0f },
                        Poe2Live.EntityCategory.Other, "Metadata/MiscellaneousObjects/CheckpointBoss_Rustking",
                        0, 0, true, 1, Poe2Live.Rarity.NonMonster, false, IsTargetable: true));
                }
                else
                {
                    ents.Add(new(802, 0x802, new NumVec2(42f, 40f),
                        new Vector3 { X = 42f * Poe2.WorldToGridRatio, Y = 40f * Poe2.WorldToGridRatio, Z = 0f },
                        Poe2Live.EntityCategory.Object, "Metadata/MiscellaneousObjects/Waypoint_LongActivationRadius",
                        0, 0, true, 1, Poe2Live.Rarity.NonMonster, l3WpOpened, IsTargetable: true));
                }
                return new ScriptGameSnapshot(
                    InGame: true, IsFocused: true, AreaCode: "G1_5", AreaLevel: 5, AreaHash: 0x3030u,
                    MapVisible: false, PlayerGrid: l3Player,
                    PlayerWorld: new Vector3 { X = l3Player.X * Poe2.WorldToGridRatio, Y = l3Player.Y * Poe2.WorldToGridRatio, Z = 0f },
                    PlayerName: "Hero", PlayerLevel: 5, Vitals: new Poe2Live.Vitals(100, 100, 60, 60, 0, 0),
                    Entities: ents, Landmarks: Array.Empty<Poe2Live.Landmark>(),
                    Terrain: activeDynTerrain, ExploredCount: 0, IsCellExplored: static (_, _) => false,
                    CameraMatrix: l2Cam, WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080,
                    ModalOverlay: l3ModalOpen ? new Poe2Live.ModalOverlayInfo(true, "world_map", "Waypoint", 30) : Poe2Live.ModalOverlayInfo.Closed);
            }
            var l3Rt = new T73DynamicRuntime(MakeL3Snap, l3Input, l3Clock);
            var l3Api = new ScriptHostApi(l3Rt, storage, _ => { }, _ => { }, dryRun: false, CancellationToken.None);
            var cpDid = l3Api.Mission.TryActivateNearbyCheckpointsAndWaypoints(MakeL3Snap(), 36.0);
            var cpDistAfter = (new NumVec2(65f, 40f) - l3Player).Length();
            var cpRepeat = l3Api.Mission.TryActivateNearbyCheckpointsAndWaypoints(MakeL3Snap(), 36.0);
            Assert(cpDid && cpDistAfter <= 15f && !cpRepeat,
                $"Part 4l3a: Passed Checkpoint must be activated by walking within <=15 cells and never looped (did={cpDid}, distAfter={cpDistAfter:F1}, repeat={cpRepeat})");

            l3WpActive = true;
            l3Player = new NumVec2(40f, 40f);
            var wpDid = l3Api.Mission.TryActivateNearbyCheckpointsAndWaypoints(MakeL3Snap(), 36.0);
            var wpRepeat = l3Api.Mission.TryActivateNearbyCheckpointsAndWaypoints(MakeL3Snap(), 36.0);
            Assert(wpDid && l3WpOpened && !l3ModalOpen && l3EscCount >= 1 && !wpRepeat,
                $"Part 4l3b: Passed Waypoint must be clicked once, dismiss WorldMap modal via Esc, and never repeat (did={wpDid}, opened={l3WpOpened}, modal={l3ModalOpen}, esc={l3EscCount}, repeat={wpRepeat})");

            // Part 4l4: Complete monster clearing (MoveToInternal re-loops until monsters dead + UnifiedCombatService widens kiting scan)
            var l4Clock = new VirtualClock(t0);
            var l4MobHp = 100;
            var l4ClearCalls = 0;
            var l4StepClicks = 0;
            var l4Input = new T77PassiveCanvasMockInput(
                onTap: _ => { }, onMouseMove: (_, _) => { },
                onMouseDown: _ => { l4StepClicks++; }, onMouseUp: _ => { },
                onMouseClick: (_, _, _) => { l4StepClicks++; });
            ScriptGameSnapshot MakeL4Snap()
            {
                var ents = l4MobHp > 0
                    ? new List<Poe2Live.EntityDot>
                    {
                        new(901, 0x901, new NumVec2(45f, 40f), default,
                            Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Zombie/Zombie1",
                            l4MobHp, 100, false, 0, Poe2Live.Rarity.Normal, false, IsTargetable: true),
                    }
                    : new List<Poe2Live.EntityDot>();
                return new ScriptGameSnapshot(
                    InGame: true, IsFocused: true, AreaCode: "G1_4", AreaLevel: 4, AreaHash: 0x4040u,
                    MapVisible: false, PlayerGrid: new NumVec2(30f, 40f), PlayerWorld: default,
                    PlayerName: "Hero", PlayerLevel: 4, Vitals: new Poe2Live.Vitals(100, 100, 60, 60, 0, 0),
                    Entities: ents, Landmarks: Array.Empty<Poe2Live.Landmark>(),
                    Terrain: activeDynTerrain, ExploredCount: 0, IsCellExplored: static (_, _) => false,
                    CameraMatrix: l2Cam, WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080);
            }
            var l4Rt = new T73DynamicRuntime(MakeL4Snap, l4Input, l4Clock);
            var l4Ctx = new ScriptHostContext(l4Rt, storage, _ => { }, _ => { }, dryRun: false, CancellationToken.None);
            var l4Game = new GameApi(l4Ctx);
            var l4PlayerApi = new PlayerApi(l4Ctx);
            var l4WorldApi = new WorldApi(l4Ctx);
            var l4InputApi = new InputApi(l4Ctx);
            var l4UiApi = new UiApi(l4Ctx, l4InputApi);
            var l4StepClicksBeforeKill = 0;
            var l4Nav = new NavApi(l4Ctx, l4Game, l4PlayerApi, l4WorldApi, l4InputApi, l4UiApi,
                clearNearby: _ =>
                {
                    l4ClearCalls++;
                    if (l4ClearCalls == 1) l4MobHp = 40; // Still alive after pass 1!
                    else { l4StepClicksBeforeKill = l4StepClicks; l4MobHp = 0; }
                    return new { cleared = l4MobHp == 0 };
                },
                dodgeHazard: () => new { dodged = false });
            _ = l4Nav.MoveToAlongPlannedRoute(100, 40, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["combatRadius"] = 42.0,
                ["timeoutMs"] = 600,
                ["stepDelayMs"] = 120,
            }, shouldAbortEarly: () => l4MobHp == 0, onAfterCombat: null, onEnRouteTick: null);
            Assert(l4ClearCalls >= 2 && l4MobHp == 0 && l4StepClicksBeforeKill == 0,
                $"Part 4l4a: MoveToInternal must re-engage clearNearby when monsters survive pass 1 instead of rushing past (clearCalls={l4ClearCalls}, hp={l4MobHp}, clicksBeforeKill={l4StepClicksBeforeKill})");

            // Part 4l4b: UnifiedCombatService must keep tracking a kited non-boss monster at EngageRadius + 16 (58 cells)
            var l4bClock = new VirtualClock(t0);
            var l4bSnap = new ScriptGameSnapshot(
                InGame: true, IsFocused: true, AreaCode: "G1_4", AreaLevel: 4, AreaHash: 0x4041u,
                MapVisible: false, PlayerGrid: new NumVec2(30f, 40f), PlayerWorld: default,
                PlayerName: "Hero", PlayerLevel: 4, Vitals: new Poe2Live.Vitals(100, 100, 60, 60, 0, 0),
                Entities: new List<Poe2Live.EntityDot>
                {
                    new(902, 0x902, new NumVec2(88f, 40f), default, // dist=58 (kited 16 cells beyond EngageRadius=42!)
                        Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Zombie/Zombie1",
                        80, 100, false, 0, Poe2Live.Rarity.Normal, false, IsTargetable: true),
                },
                Landmarks: Array.Empty<Poe2Live.Landmark>(),
                Terrain: activeDynTerrain, ExploredCount: 0, IsCellExplored: static (_, _) => false,
                CameraMatrix: l2Cam, WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080);
            var l4bRt = new T73DynamicRuntime(() => l4bSnap, l4Input, l4bClock);
            var l4bApi = new ScriptHostApi(l4bRt, storage, _ => { }, _ => { }, dryRun: true, CancellationToken.None);
            var l4bRes = l4bApi.Combat.clearNearby(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["radius"] = 42.0,
                ["timeoutMs"] = 400,
            });
            var l4bOutcome = l4bRes.GetType().GetProperty("outcome")?.GetValue(l4bRes)?.ToString() ?? "";
            Assert(l4bOutcome != "AreaCleared",
                $"Part 4l4b: Kited monster at dist=58 (EngageRadius=42 + 16) must NOT trigger premature AreaCleared (outcome={l4bOutcome})");

            // Part 4l5: Strict Prerequisite Mission Guard (never skip unfinished G1_2 a1_beira when starting in G1_4/G1_5!)
            var l5Storage = new ScriptStorage(Path.Combine(storage.ScriptsDirectory, "prereq_test"));
            l5Storage.SetState("mission:a1_talk_una", true);
            l5Storage.SetState("mission:a1_talk_renly", true);
            l5Storage.SetState("mission:a1_beira", false);
            l5Storage.SetState("mission:a1_corpse_tree", true);

            var l5Steps = new object[]
            {
                new Dictionary<string, object?> { ["zone"] = "G1_1", ["action"] = "KillBoss", ["target"] = "Miller", ["milestone"] = "a1_miller", ["oneWay"] = true },
                new Dictionary<string, object?> { ["zone"] = "G1_1", ["action"] = "EnterZone", ["target"] = "G1_town|Encampment" },
                new Dictionary<string, object?> { ["zone"] = "G1_town", ["action"] = "TalkTo", ["target"] = "Una", ["milestone"] = "a1_talk_una" },
                new Dictionary<string, object?> { ["zone"] = "G1_town", ["action"] = "EnterZone", ["target"] = "Clearfell|G1_2" },
                new Dictionary<string, object?> { ["zone"] = "G1_2", ["action"] = "KillBoss", ["target"] = "UrchinHagBoss", ["milestone"] = "a1_beira" },
                new Dictionary<string, object?> { ["zone"] = "G1_2", ["action"] = "EnterZone", ["target"] = "Grelwood|G1_4" },
                new Dictionary<string, object?> { ["zone"] = "G1_4", ["action"] = "TalkTo", ["target"] = "HoodedMentor", ["milestone"] = "a1_corpse_tree" },
                new Dictionary<string, object?> { ["zone"] = "G1_4", ["action"] = "EnterZone", ["target"] = "RedVale|G1_5" },
                new Dictionary<string, object?> { ["zone"] = "G1_5", ["action"] = "KillBoss", ["target"] = "RustKing", ["milestone"] = "a1_rust_king" },
                new Dictionary<string, object?> { ["zone"] = "G1_5", ["action"] = "EnterZone", ["target"] = "Grelwood|G1_4" },
            };

            // 4l5a: In G1_4 with no Clearfell exit visible -> must halt with missing_prerequisite:G1_2:a1_beira (NOT skip to G1_5!)
            var l5Area = "G1_4";
            var l5Hash = 0x5040u;
            var l5HasBackTransitions = false;
            var l5Input = new T77PassiveCanvasMockInput(
                onTap: _ => { }, onMouseMove: (_, _) => { }, onMouseDown: _ => { }, onMouseUp: _ => { },
                onMouseClick: (_, _, btn) =>
                {
                    if (btn != MouseButton.Left || !l5HasBackTransitions) return;
                    if (l5Area == "G1_5") { l5Area = "G1_4"; l5Hash = 0x5040u; }
                    else if (l5Area == "G1_4") { l5Area = "G1_2"; l5Hash = 0x5020u; }
                });
            ScriptGameSnapshot MakeL5Snap()
            {
                var ents = new List<Poe2Live.EntityDot>();
                if (l5HasBackTransitions)
                {
                    if (l5Area == "G1_5")
                    {
                        ents.Add(new(951, 0x951, new NumVec2(42f, 40f),
                            new Vector3 { X = 42f * Poe2.WorldToGridRatio, Y = 40f * Poe2.WorldToGridRatio, Z = 0f },
                            Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition/G1_4|Grelwood",
                            0, 0, true, 1, Poe2Live.Rarity.NonMonster, false, IsTargetable: true));
                    }
                    else if (l5Area == "G1_4")
                    {
                        ents.Add(new(952, 0x952, new NumVec2(42f, 40f),
                            new Vector3 { X = 42f * Poe2.WorldToGridRatio, Y = 40f * Poe2.WorldToGridRatio, Z = 0f },
                            Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition/G1_2|Clearfell",
                            0, 0, true, 1, Poe2Live.Rarity.NonMonster, false, IsTargetable: true));
                    }
                }
                return new ScriptGameSnapshot(
                    InGame: true, IsFocused: true, AreaCode: l5Area, AreaLevel: 4, AreaHash: l5Hash,
                    MapVisible: false, PlayerGrid: new NumVec2(40f, 40f),
                    PlayerWorld: new Vector3 { X = 40f * Poe2.WorldToGridRatio, Y = 40f * Poe2.WorldToGridRatio, Z = 0f },
                    PlayerName: "Hero", PlayerLevel: 4, Vitals: new Poe2Live.Vitals(100, 100, 60, 60, 0, 0),
                    Entities: ents, Landmarks: Array.Empty<Poe2Live.Landmark>(),
                    Terrain: activeDynTerrain, ExploredCount: 0, IsCellExplored: static (_, _) => false,
                    CameraMatrix: l2Cam, WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080);
            }
            var l5Rt = new T73DynamicRuntime(MakeL5Snap, l5Input, new VirtualClock(t0));
            var l5Api = new ScriptHostApi(l5Rt, l5Storage, _ => { }, _ => { }, dryRun: false, CancellationToken.None);
            var l5HaltRes = l5Api.Mission.run(l5Steps, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["maxPasses"] = 4 });
            var l5HaltOk = l5HaltRes.GetType().GetProperty("ok")?.GetValue(l5HaltRes) is true;
            var l5HaltReason = l5HaltRes.GetType().GetProperty("reason")?.GetValue(l5HaltRes)?.ToString() ?? "";
            Assert(!l5HaltOk && l5HaltReason == "missing_prerequisite:G1_2:a1_beira",
                $"Part 4l5a: Starting in G1_4 with unfinished G1_2 a1_beira must halt (not skip to G1_5), got ok={l5HaltOk}, reason='{l5HaltReason}'");

            // 4l5b: Starting in G1_5 with return transitions present -> RunMission automatically backtracks G1_5 -> G1_4 -> G1_2!
            l5Area = "G1_5";
            l5Hash = 0x5050u;
            l5HasBackTransitions = true;
            _ = l5Api.Mission.run(l5Steps, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["maxPasses"] = 2 });
            Assert(l5Area == "G1_2",
                $"Part 4l5b: Starting in G1_5 with unfinished G1_2 a1_beira must auto-backtrack G1_5 -> G1_4 -> G1_2, ended in '{l5Area}'");

            // 4l5c: Live G1_4 entrance_tile2.tdt maps to "Clearfell" in CustomLandmarkData AND unmapped entrance_tile*
            // landmarks still support automatic prerequisite backtracking via EnterZone landmark override.
            var g14Mapped = CustomLandmarkData.TryMatch("G1_4", "Metadata/Terrain/Gallows/Act1/1_4/Rooms/entrance_tile2.tdt");
            Assert(string.Equals(g14Mapped, "Clearfell", StringComparison.Ordinal),
                $"Part 4l5c1: CustomLandmarkData must map G1_4 entrance_tile2.tdt to 'Clearfell', got '{g14Mapped}'");

            var l5cArea = "G1_4";
            var l5cHash = 0x5041u;
            var l5cPlayer = new NumVec2(30f, 40f);
            var l5cInput = new T77PassiveCanvasMockInput(
                onTap: _ => { }, onMouseMove: (_, _) => { },
                onMouseDown: btn =>
                {
                    if (btn == MouseButton.Left && l5cArea == "G1_4")
                        l5cPlayer = new NumVec2(MathF.Min(75f, l5cPlayer.X + 18f), 40f);
                },
                onMouseUp: _ => { },
                onMouseClick: (_, _, btn) =>
                {
                    if (btn != MouseButton.Left || l5cArea != "G1_4") return;
                    if (l5cPlayer.X >= 60f) { l5cArea = "G1_2"; l5cHash = 0x5021u; }
                    else l5cPlayer = new NumVec2(MathF.Min(75f, l5cPlayer.X + 18f), 40f);
                });
            ScriptGameSnapshot MakeL5cSnap()
            {
                var ents = new List<Poe2Live.EntityDot>();
                if (l5cArea == "G1_4" && l5cPlayer.X >= 60f)
                {
                    ents.Add(new(953, 0x953, new NumVec2(75f, 40f),
                        new Vector3 { X = 75f * Poe2.WorldToGridRatio, Y = 40f * Poe2.WorldToGridRatio, Z = 0f },
                        Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition_Animate@G1_2|皆伐",
                        0, 0, true, 1, Poe2Live.Rarity.NonMonster, false, IsTargetable: true));
                }
                return new ScriptGameSnapshot(
                    InGame: true, IsFocused: true, AreaCode: l5cArea, AreaLevel: 4, AreaHash: l5cHash,
                    MapVisible: false, PlayerGrid: l5cPlayer,
                    PlayerWorld: new Vector3 { X = l5cPlayer.X * Poe2.WorldToGridRatio, Y = l5cPlayer.Y * Poe2.WorldToGridRatio, Z = 0f },
                    PlayerName: "Hero", PlayerLevel: 4, Vitals: new Poe2Live.Vitals(100, 100, 60, 60, 0, 0),
                    Entities: ents,
                    Landmarks: l5cArea == "G1_4"
                        ? [new Poe2Live.Landmark("entrance_tile9", "Metadata/Terrain/Gallows/Act1/1_4/Rooms/entrance_tile9.tdt", new NumVec2(75f, 40f), 4)]
                        : Array.Empty<Poe2Live.Landmark>(),
                    Terrain: activeDynTerrain, ExploredCount: 0, IsCellExplored: static (_, _) => false,
                    CameraMatrix: l2Cam, WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080);
            }
            var l5cRt = new T73DynamicRuntime(MakeL5cSnap, l5cInput, new VirtualClock(t0));
            var l5cApi = new ScriptHostApi(l5cRt, l5Storage, _ => { }, _ => { }, dryRun: false, CancellationToken.None);
            _ = l5cApi.Mission.run(l5Steps, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["maxPasses"] = 1 });
            Assert(l5cArea == "G1_2",
                $"Part 4l5c2: Unmapped entrance_tile* landmark must still backtrack G1_4 -> G1_2 via EnterZone landmark override, ended in '{l5cArea}' (playerX={l5cPlayer.X:F1})");

            // Part 4l6: InventoryPanel (UiRoot[36]) and NPCBuyWindow (UiRoot[86]) must NEVER be classified as blocking modals
            Assert(!Poe2Live.ClassifyModalOverlayCandidate("InventoryPanel", ["背包"], 36).IsOpen
                && !Poe2Live.ClassifyModalOverlayCandidate("NPCBuyWindow", ["購買或出售"], 86).IsOpen,
                "Part 4l6: InventoryPanel and NPCBuyWindow must never be treated as blocking modals");

            // =========================================================================
            // Part 4l7: Full Town Identify -> Build-Aware Equip Upgrade -> Sell Trash -> Return Portal
            // =========================================================================

            // 4l7a: Pure bilingual PoE2 Ctrl+C parser & build upgrade comparator
            const string starterBowRaw = """
                物品種類: 弓
                稀有度: 普通
                粗製弓
                --------
                物理傷害: 6-12
                暴擊率: 5.00%
                每秒攻擊次數: 1.20
                --------
                需求:
                等級: 1
                敏捷: 8
                --------
                物品等級: 1
                """;
            const string unidRareBowRaw = """
                物品種類: 弓
                稀有度: 稀有
                短弓
                --------
                物理傷害: 12-24
                暴擊率: 5.00%
                每秒攻擊次數: 1.25
                --------
                需求:
                等級: 4
                敏捷: 12
                --------
                未鑑定
                """;
            const string idRareBowRaw = """
                物品種類: 弓
                稀有度: 稀有
                痛楚 弓弦
                短弓
                --------
                物理傷害: 28-54
                暴擊率: 5.50%
                每秒攻擊次數: 1.35
                --------
                需求:
                等級: 4
                敏捷: 12
                --------
                物品等級: 5
                --------
                增加 45% 物理傷害
                附加 5 至 10 閃電傷害
                +32 最大生命
                +16% 冰冷抗性
                """;
            const string offClassMaceRaw = """
                物品種類: 雙手錘
                稀有度: 稀有
                毀滅 巨錘
                橡木巨錘
                --------
                物理傷害: 45-80
                每秒攻擊次數: 1.05
                --------
                需求:
                等級: 4
                力量: 16
                --------
                +25 最大生命
                """;
            const string highLevelBowRaw = """
                物品種類: 弓
                稀有度: 稀有
                天雷 獵弓
                長弓
                --------
                物理傷害: 60-110
                每秒攻擊次數: 1.40
                --------
                需求:
                等級: 18
                敏捷: 48
                """;
            const string scrollOfWisdomRaw = """
                物品種類: 堆疊通貨
                稀有度: 通貨
                知識卷軸
                --------
                堆疊數量: 14/40
                --------
                鑑定一件物品
                """;
            const string exaltedOrbRaw = """
                物品種類: 堆疊通貨
                稀有度: 通貨
                崇高石
                --------
                堆疊數量: 2/20
                """;
            const string unidRareRingRaw = """
                物品種類: 戒指
                稀有度: 稀有
                鐵戒
                --------
                未鑑定
                """;
            const string idRareRingRaw = """
                物品種類: 戒指
                稀有度: 稀有
                火焰 戒環
                鐵戒
                --------
                需求:
                等級: 3
                --------
                +25 最大生命
                +15% 火焰抗性
                """;
            const string strongRing2Raw = """
                物品種類: 戒指
                稀有度: 稀有
                寒霜 戒環
                藍寶石戒指
                --------
                需求:
                等級: 3
                --------
                +35 最大生命
                +22% 冰冷抗性
                +18% 閃電抗性
                """;
            const string trash1x1RingRaw = """
                物品種類: 戒指
                稀有度: 魔法
                敏捷之鐵戒
                --------
                需求:
                等級: 1
                --------
                +2 力量
                """;
            const string rattlingSceptreRaw = """
                物品種類: 權杖
                稀有度: 稀有
                亡靈 權杖
                震顫權杖
                --------
                精魂: 100
                賦予技能: 等級 2 骷髏戰士
                --------
                需求:
                等級: 2
                --------
                召喚物造成 22% 增加傷害
                """;
            const string spellWandRaw = """
                物品種類: 法杖
                稀有度: 稀有
                秘術 法杖
                枯木法杖
                --------
                需求:
                等級: 2
                --------
                增加 35% 法術傷害
                """;

            var pUnidBow = POE2Radar.Core.BuildEngine.Poe2ItemTextParser.Parse(unidRareBowRaw);
            var pIdBow = POE2Radar.Core.BuildEngine.Poe2ItemTextParser.Parse(idRareBowRaw);
            var pStarterBow = POE2Radar.Core.BuildEngine.Poe2ItemTextParser.Parse(starterBowRaw);
            var pMace = POE2Radar.Core.BuildEngine.Poe2ItemTextParser.Parse(offClassMaceRaw);
            var pHighBow = POE2Radar.Core.BuildEngine.Poe2ItemTextParser.Parse(highLevelBowRaw);
            var pScroll = POE2Radar.Core.BuildEngine.Poe2ItemTextParser.Parse(scrollOfWisdomRaw);
            var pExalt = POE2Radar.Core.BuildEngine.Poe2ItemTextParser.Parse(exaltedOrbRaw);
            var pSceptre = POE2Radar.Core.BuildEngine.Poe2ItemTextParser.Parse(rattlingSceptreRaw);
            var pWand = POE2Radar.Core.BuildEngine.Poe2ItemTextParser.Parse(spellWandRaw);

            Assert(pUnidBow is { IsUnidentified: true, Category: POE2Radar.Core.BuildEngine.Poe2ItemCategory.Equipment, Slot: POE2Radar.Core.BuildEngine.EquipmentSlot.MainHand },
                "Part 4l7a1: Unidentified ZH-TW Rare Bow must parse as Unidentified MainHand Equipment");
            Assert(pScroll is { IsScrollOfWisdom: true, IsProtectedFromSale: true, IsSellableGear: false }
                && pExalt is { IsProtectedFromSale: true, IsSellableGear: false },
                "Part 4l7a2: Scroll of Wisdom and Exalted Orb must be protected from auto-sale");

            var deadeyeProfile = new POE2Radar.Core.BuildEngine.BuildProfileRegistry(Path.Combine(storage.ScriptsDirectory, "builds_4l7"), loadEmbedded: true).GetProfile("deadeye_leveling")!;
            var witchProfile = new POE2Radar.Core.BuildEngine.BuildProfileRegistry(Path.Combine(storage.ScriptsDirectory, "builds_4l7"), loadEmbedded: true).GetProfile("witch_minion_leveling")!;
            var lv5Char = new POE2Radar.Core.BuildEngine.CharacterState
            {
                Level = 5,
                ProfileId = deadeyeProfile.Id,
                ClassName = deadeyeProfile.ClassName,
                BaseAttributes = deadeyeProfile.BaseAttributes with { },
                KnownMissingFields = new HashSet<string>(["EquippedItems"], StringComparer.OrdinalIgnoreCase),
            };

            var bowUpgradeDec = POE2Radar.Core.BuildEngine.Poe2ItemTextParser.DecideUpgrade(deadeyeProfile, lv5Char, pIdBow!, pStarterBow);
            var maceRejectDec = POE2Radar.Core.BuildEngine.Poe2ItemTextParser.DecideUpgrade(deadeyeProfile, lv5Char, pMace!, pStarterBow);
            var highLvRejectDec = POE2Radar.Core.BuildEngine.Poe2ItemTextParser.DecideUpgrade(deadeyeProfile, lv5Char, pHighBow!, pStarterBow);
            var minionProtectDec = POE2Radar.Core.BuildEngine.Poe2ItemTextParser.DecideUpgrade(
                witchProfile,
                new POE2Radar.Core.BuildEngine.CharacterState
                {
                    Level = 5,
                    ProfileId = witchProfile.Id,
                    ClassName = witchProfile.ClassName,
                    BaseAttributes = witchProfile.BaseAttributes with { },
                    KnownMissingFields = new HashSet<string>(["EquippedItems"], StringComparer.OrdinalIgnoreCase),
                },
                pWand!, pSceptre);

            Assert(bowUpgradeDec.ShouldEquip && bowUpgradeDec.TargetSlot == POE2Radar.Core.BuildEngine.EquipmentSlot.MainHand,
                $"Part 4l7a3: Stronger Rare Bow must be Upgrade over Starter Bow ({bowUpgradeDec.ReasonZh})");
            Assert(!maceRejectDec.ShouldEquip && !highLvRejectDec.ShouldEquip && !minionProtectDec.ShouldEquip,
                $"Part 4l7a4: Off-class Mace, over-level Bow, and spell Wand replacing Rattling Sceptre must all be rejected (mace={maceRejectDec.ShouldEquip}, hiLv={highLvRejectDec.ShouldEquip}, wand={minionProtectDec.ShouldEquip})");

            // 4l7b: Full E2E Town Trip: built-in HUD create_portal_button -> Town -> Open Bag -> Scroll of Wisdom ID ->
            //       Equip Bow Upgrade + Empty Ring1 Upgrade -> Sell Old Bow + Trash Mace + Trash 1x1 Ring (protect Scroll & Exalt) -> Return Portal!
            var l7Clock = new VirtualClock(t0);
            var l7Area = "G1_2";
            var l7Hash = 0x7020u;
            var l7PortalSpawned = false;
            var l7InvOpen = false;
            var l7VendorOpen = false;
            var l7DlgOpen = false;
            var l7Gold = 200;
            var l7CtrlHeld = false;
            var l7ShiftHeld = false;
            var l7ScrollArmed = false;
            var l7CursorX = 0;
            var l7CursorY = 0;
            string? l7CursorItemRaw = null;
            var l7ProtectedSold = false;
            var l7SoldRaws = new List<string>();

            var l7EquipSlots = new Dictionary<string, Poe2Live.EquipmentSlotRect>(StringComparer.OrdinalIgnoreCase)
            {
                ["MainHand"] = new("MainHand", 1968f, 182f, 156f, 312f),
                ["OffHand"]  = new("OffHand",  2580f, 182f, 156f, 312f),
                ["Ring1"]    = new("Ring1",    2155f, 464f, 88f,  88f),
                ["Ring2"]    = new("Ring2",    2457f, 464f, 88f,  88f),
            };
            var l7EquippedRaw = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["MainHand"] = starterBowRaw,
                ["OffHand"]  = null,
                ["Ring1"]    = null,
                ["Ring2"]    = strongRing2Raw,
            };
            var l7BagEntries = new List<(Poe2Live.InventorySlotItem Slot, string? Raw)>
            {
                (new(0x101, 0, 0, 1, 1, 1884f, 886f, 78f,  78f,  "14"), scrollOfWisdomRaw),
                (new(0x102, 1, 0, 1, 1, 1962f, 886f, 78f,  78f,  "2"),  exaltedOrbRaw),
                (new(0x103, 2, 0, 2, 3, 2040f, 886f, 156f, 234f, ""),   unidRareBowRaw),
                (new(0x104, 4, 0, 1, 1, 2196f, 886f, 78f,  78f,  ""),   unidRareRingRaw),
                (new(0x105, 5, 0, 2, 3, 2274f, 886f, 156f, 234f, ""),   offClassMaceRaw),
                (new(0x106, 7, 0, 1, 1, 2430f, 886f, 78f,  78f,  ""),   trash1x1RingRaw),
            };

            T73DynamicRuntime? l7Rt = null;
            bool HitRect(int sx, int sy, float ax, float ay, float aw, float ah)
            {
                var sc = 1080.0 / 1600.0;
                return sx >= ax * sc - 2 && sx <= (ax + aw) * sc + 2 && sy >= ay * sc - 2 && sy <= (ay + ah) * sc + 2;
            }
            string? FindHoveredItemRaw(int sx, int sy)
            {
                foreach (var (sl, raw) in l7BagEntries)
                    if (raw is not null && HitRect(sx, sy, sl.AbsX, sl.AbsY, sl.Width, sl.Height))
                        return raw;
                foreach (var (slotName, rect) in l7EquipSlots)
                    if (HitRect(sx, sy, rect.AbsX, rect.AbsY, rect.Width, rect.Height))
                        return l7EquippedRaw.TryGetValue(slotName, out var er) ? er : null;
                return null;
            }

            var l7Input = new T77PassiveCanvasMockInput(
                onTap: vk =>
                {
                    if (vk == 0x49 && l7Area == "G1_town") // 'I' toggles Inventory
                        l7InvOpen = !l7InvOpen;
                    else if (vk == 0x43 && l7CtrlHeld && l7InvOpen && l7Rt is not null) // Ctrl+C copies hovered item text
                        l7Rt.ClipboardText = FindHoveredItemRaw(l7CursorX, l7CursorY);
                    else if (vk == 0x1B) // Esc closes panels
                    {
                        l7InvOpen = false;
                        l7VendorOpen = false;
                        l7DlgOpen = false;
                        l7ScrollArmed = false;
                    }
                },
                onMouseMove: (sx, sy) => { l7CursorX = sx; l7CursorY = sy; },
                onMouseDown: _ => { },
                onMouseUp: _ => { },
                onMouseClick: (sx, sy, btn) =>
                {
                    l7CursorX = sx; l7CursorY = sy;
                    if (btn == MouseButton.Right && l7InvOpen)
                    {
                        // Right-click Scroll of Wisdom arms identify mode; right-click elsewhere disarms
                        if (HitRect(sx, sy, 1884f, 886f, 78f, 78f))
                            l7ScrollArmed = true;
                        else
                            l7ScrollArmed = false;
                        return;
                    }
                    if (btn != MouseButton.Left) return;

                    // HUD create_portal_button in field
                    if (l7Area == "G1_2" && !l7PortalSpawned && sx >= 1454 && sx <= 1504 && sy >= 964 && sy <= 994)
                    {
                        l7PortalSpawned = true;
                        return;
                    }
                    // Click portal in G1_2 -> enter G1_town
                    if (l7Area == "G1_2" && l7PortalSpawned)
                    {
                        l7Area = "G1_town";
                        l7Hash = 0x7010u;
                        return;
                    }
                    // Vendor sell Ctrl+Click
                    if (l7CtrlHeld && l7VendorOpen)
                    {
                        for (int idx = 0; idx < l7BagEntries.Count; idx++)
                        {
                            var (sl, raw) = l7BagEntries[idx];
                            if (raw is not null && HitRect(sx, sy, sl.AbsX, sl.AbsY, sl.Width, sl.Height))
                            {
                                if (raw == scrollOfWisdomRaw || raw == exaltedOrbRaw)
                                    l7ProtectedSold = true;
                                l7SoldRaws.Add(raw);
                                l7BagEntries[idx] = (sl, null);
                                l7Gold += 65;
                                break;
                            }
                        }
                        return;
                    }
                    // Scroll of Wisdom identify click while armed
                    if (l7InvOpen && !l7VendorOpen && l7ScrollArmed)
                    {
                        for (int idx = 0; idx < l7BagEntries.Count; idx++)
                        {
                            var (sl, raw) = l7BagEntries[idx];
                            if (raw is not null && HitRect(sx, sy, sl.AbsX, sl.AbsY, sl.Width, sl.Height))
                            {
                                if (raw == unidRareBowRaw) l7BagEntries[idx] = (sl, idRareBowRaw);
                                else if (raw == unidRareRingRaw) l7BagEntries[idx] = (sl, idRareRingRaw);
                                if (!l7ShiftHeld) l7ScrollArmed = false;
                                break;
                            }
                        }
                        return;
                    }
                    // 3-click equip swap in Inventory
                    if (l7InvOpen && !l7VendorOpen)
                    {
                        for (int idx = 0; idx < l7BagEntries.Count; idx++)
                        {
                            var (sl, raw) = l7BagEntries[idx];
                            if (HitRect(sx, sy, sl.AbsX, sl.AbsY, sl.Width, sl.Height))
                            {
                                (l7BagEntries[idx], l7CursorItemRaw) = ((sl, l7CursorItemRaw), raw);
                                return;
                            }
                        }
                        foreach (var (slotName, rect) in l7EquipSlots)
                        {
                            if (HitRect(sx, sy, rect.AbsX, rect.AbsY, rect.Width, rect.Height))
                            {
                                var prev = l7EquippedRaw[slotName];
                                l7EquippedRaw[slotName] = l7CursorItemRaw;
                                l7CursorItemRaw = prev;
                                return;
                            }
                        }
                        return;
                    }
                    // Vendor dialog option click
                    if (l7DlgOpen)
                    {
                        l7DlgOpen = false;
                        l7VendorOpen = true;
                        l7InvOpen = true;
                        return;
                    }
                    // Click Renly in town before selling, then click return Portal after selling
                    if (l7Area == "G1_town" && l7SoldRaws.Count == 0)
                    {
                        l7DlgOpen = true;
                        return;
                    }
                    if (l7Area == "G1_town" && l7SoldRaws.Count > 0)
                    {
                        l7Area = "G1_2";
                        l7Hash = 0x7020u;
                    }
                },
                onKeyDown: vk => { if (vk == 0xA2) l7CtrlHeld = true; if (vk == 0xA0) l7ShiftHeld = true; },
                onKeyUp: vk => { if (vk == 0xA2) l7CtrlHeld = false; if (vk == 0xA0) l7ShiftHeld = false; });

            ScriptGameSnapshot MakeL7Snap()
            {
                var ents = new List<Poe2Live.EntityDot>();
                if (l7Area == "G1_2" && l7PortalSpawned)
                {
                    ents.Add(new(7701, 0x7701, new NumVec2(42f, 40f),
                        new Vector3 { X = 42f * Poe2.WorldToGridRatio, Y = 40f * Poe2.WorldToGridRatio, Z = 0f },
                        Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/MultiplexPortal",
                        0, 0, true, 1, Poe2Live.Rarity.NonMonster, false, IsTargetable: true));
                }
                else if (l7Area == "G1_town")
                {
                    ents.Add(new(7702, 0x7702, new NumVec2(44f, 40f),
                        new Vector3 { X = 44f * Poe2.WorldToGridRatio, Y = 40f * Poe2.WorldToGridRatio, Z = 0f },
                        Poe2Live.EntityCategory.Npc, "Metadata/NPC/Act1/Renly",
                        0, 0, true, 1, Poe2Live.Rarity.NonMonster, false, IsTargetable: true));
                    ents.Add(new(7703, 0x7703, new NumVec2(38f, 40f),
                        new Vector3 { X = 38f * Poe2.WorldToGridRatio, Y = 40f * Poe2.WorldToGridRatio, Z = 0f },
                        Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/MultiplexPortal",
                        0, 0, true, 1, Poe2Live.Rarity.NonMonster, false, IsTargetable: true));
                }
                var liveItems = l7BagEntries.Where(x => x.Raw is not null).Select(x => x.Slot).ToArray();
                var dlg = l7DlgOpen
                    ? new Poe2Live.NpcDialogInfo(true, "倫利", [new Poe2Live.UiNode(0xD7, "購買或出售", 400f, 500f, 240f, 42f, true, 2)], 2844f, 1600f)
                    : Poe2Live.NpcDialogInfo.Closed;
                var invUi = new Poe2Live.InventoryUiInfo(
                    IsInventoryOpen: l7InvOpen, IsVendorWindowOpen: l7VendorOpen, Gold: l7Gold,
                    GridAbsX: 1884f, GridAbsY: 886f, GridWidth: 936f, GridHeight: 390f,
                    Items: liveItems, OccupiedCells: liveItems.Sum(x => x.CellArea), TotalCells: 60, CanvasHeight: 1600f,
                    PortalHudButton: l2PortalHudBtn, EquipmentSlots: l7EquipSlots);
                return new ScriptGameSnapshot(
                    InGame: true, IsFocused: true, AreaCode: l7Area, AreaLevel: 5, AreaHash: l7Hash,
                    MapVisible: false, PlayerGrid: new NumVec2(40f, 40f),
                    PlayerWorld: new Vector3 { X = 40f * Poe2.WorldToGridRatio, Y = 40f * Poe2.WorldToGridRatio, Z = 0f },
                    PlayerName: "RangerHero", PlayerLevel: 5, Vitals: new Poe2Live.Vitals(120, 120, 60, 60, 0, 0),
                    Entities: ents, Landmarks: Array.Empty<Poe2Live.Landmark>(),
                    Terrain: activeDynTerrain, ExploredCount: 0, IsCellExplored: static (_, _) => false,
                    CameraMatrix: l2Cam, WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080,
                    NpcDialog: dlg, InventoryUi: invUi);
            }

            l7Rt = new T73DynamicRuntime(MakeL7Snap, l7Input, l7Clock);
            var l7Api = new ScriptHostApi(l7Rt, storage, _ => { }, _ => { }, dryRun: false, CancellationToken.None);
            l7Api.Build.setProfile("deadeye_leveling");
            l7Api.Loot.markInventoryFull();

            var l7Res = l7Api.Mission.sellInTown();
            var l7Ok = l7Res.GetType().GetProperty("ok")?.GetValue(l7Res) is true;
            var l7Identified = Convert.ToInt32(l7Res.GetType().GetProperty("identified")?.GetValue(l7Res) ?? 0);
            var l7Equipped = Convert.ToInt32(l7Res.GetType().GetProperty("equipped")?.GetValue(l7Res) ?? 0);
            var l7Sold = Convert.ToInt32(l7Res.GetType().GetProperty("sold")?.GetValue(l7Res) ?? 0);
            var l7Returned = l7Res.GetType().GetProperty("returned")?.GetValue(l7Res) is true;

            Assert(l7Ok && l7Identified == 2 && l7Equipped == 2 && l7Sold == 3 && l7Returned && l7Area == "G1_2"
                && !l7ProtectedSold && l7CursorItemRaw is null && !l7CtrlHeld && !l7ShiftHeld
                && l7EquippedRaw["MainHand"] == idRareBowRaw
                && l7EquippedRaw["Ring1"] == idRareRingRaw
                && l7SoldRaws.Contains(starterBowRaw)
                && l7SoldRaws.Contains(offClassMaceRaw)
                && l7SoldRaws.Contains(trash1x1RingRaw)
                && !l7Api.Loot.isInventoryFull(),
                $"Part 4l7b: Full town loop must ID 2 items via Scroll -> equip Rare Bow & Ring1 -> sell old Starter Bow + Mace + 1x1 Trash Ring (protecting Scroll & Exalt) -> return to G1_2 (ok={l7Ok}, id={l7Identified}, eq={l7Equipped}, sold={l7Sold}, ret={l7Returned}, area={l7Area}, protSold={l7ProtectedSold}, cursor={l7CursorItemRaw != null}, mhOk={l7EquippedRaw["MainHand"] == idRareBowRaw}, r1Ok={l7EquippedRaw["Ring1"] == idRareRingRaw})");

            // 4l7d: Permanent stat quest consumables (Head of the Winter Wolf / Book of Specialisation),
            //       strictly protected high-tier currencies vs safe low-tier crafting orbs, vendor auto-buy scoring,
            //       and UiRoot[135] Destroy-Item ConfirmDialog modal guard!
            const string winterWolfHeadRaw = """
                物品種類: 任務物品
                稀有度: 普通
                凜冬狼的頭顱
                --------
                右鍵點擊以永久獲得 +10% 冰冷抗性。
                """;
            const string bookOfSpecRaw = """
                物品種類: 任務物品
                稀有度: 普通
                專精之書
                --------
                右鍵點擊以獲得 2 點武器組天賦點。
                """;
            const string divineOrbRaw = """
                物品種類: 堆疊通貨
                稀有度: 通貨
                神聖石
                --------
                堆疊數量: 1/20
                """;
            const string chaosOrbRaw = """
                物品種類: 堆疊通貨
                稀有度: 通貨
                混沌石
                """;
            const string mirrorRaw = """
                物品種類: 堆疊通貨
                稀有度: 通貨
                卡蘭德的魔鏡
                """;
            const string transmuteOrbRaw = """
                物品種類: 堆疊通貨
                稀有度: 通貨
                蛻變石
                """;
            const string augmentOrbRaw = """
                物品種類: 堆疊通貨
                稀有度: 通貨
                增幅石
                """;
            const string regalOrbRaw = """
                物品種類: 堆疊通貨
                稀有度: 通貨
                富豪石
                """;
            const string shopPlusSkillWandRaw = """
                物品種類: 法杖
                稀有度: 魔法
                召喚之枯木法杖
                枯木法杖
                --------
                需求:
                等級: 3
                智慧: 12
                --------
                所有召喚物技能等級 +1
                增加 18% 法術傷害
                """;
            const string shopMsBootsRaw = """
                物品種類: 鞋子
                稀有度: 魔法
                迅捷之乾草便鞋
                乾草便鞋
                --------
                能量護盾: 14
                --------
                需求:
                等級: 2
                --------
                增加 15% 移動速度
                +14 最大生命
                """;
            const string starterBootsRaw = """
                物品種類: 鞋子
                稀有度: 普通
                乾草便鞋
                --------
                能量護盾: 8
                """;

            var pWolfHead = Poe2ItemTextParser.Parse(winterWolfHeadRaw);
            var pBook = Poe2ItemTextParser.Parse(bookOfSpecRaw);
            Assert(pWolfHead is { IsPermanentStatConsumable: true, IsProtectedFromSale: true, IsSellableGear: false }
                && pBook is { IsPermanentStatConsumable: true, IsProtectedFromSale: true, IsSellableGear: false },
                "Part 4l7d1: Permanent stat quest items (凜冬狼的頭顱 / 專精之書) must parse as IsPermanentStatConsumable & protected from sale");

            var pDiv = Poe2ItemTextParser.Parse(divineOrbRaw);
            var pChaos = Poe2ItemTextParser.Parse(chaosOrbRaw);
            var pMir = Poe2ItemTextParser.Parse(mirrorRaw);
            var pEx = Poe2ItemTextParser.Parse(exaltedOrbRaw);
            var pTrans = Poe2ItemTextParser.Parse(transmuteOrbRaw);
            var pAug = Poe2ItemTextParser.Parse(augmentOrbRaw);
            var pReg = Poe2ItemTextParser.Parse(regalOrbRaw);
            Assert(pDiv is { IsHighValueProtectedCurrency: true, CraftOrbKind: SafeCraftOrbKind.None }
                && pChaos is { IsHighValueProtectedCurrency: true, CraftOrbKind: SafeCraftOrbKind.None }
                && pMir is { IsHighValueProtectedCurrency: true, CraftOrbKind: SafeCraftOrbKind.None }
                && pEx is { IsHighValueProtectedCurrency: true, CraftOrbKind: SafeCraftOrbKind.None }
                && pTrans is { IsHighValueProtectedCurrency: false, CraftOrbKind: SafeCraftOrbKind.Transmutation }
                && pAug is { IsHighValueProtectedCurrency: false, CraftOrbKind: SafeCraftOrbKind.Augmentation }
                && pReg is { IsHighValueProtectedCurrency: false, CraftOrbKind: SafeCraftOrbKind.Regal },
                "Part 4l7d2: Divine/Chaos/Mirror/Exalted must be strictly protected while Transmutation/Augmentation/Regal classify as safe low-tier crafting orbs");

            var witchBuild = witchProfile;
            var witchChar = new CharacterState { ProfileId = witchBuild.Id, ClassName = "Witch", Level = 4, BaseAttributes = new AttributeSet(12, 12, 24) };
            witchChar.KnownMissingFields.Add("EquippedItems");
            var pShopWand = Poe2ItemTextParser.Parse(shopPlusSkillWandRaw)!;
            var pShopBoots = Poe2ItemTextParser.Parse(shopMsBootsRaw)!;
            var pCurBoots = Poe2ItemTextParser.Parse(starterBootsRaw)!;
            var pOffMace = Poe2ItemTextParser.Parse(offClassMaceRaw)!;
            var buyWandDec = Poe2ItemTextParser.DecideVendorPurchase(witchBuild, witchChar, pShopWand, null, null, null, null, playerGold: 280);
            var buyBootsDec = Poe2ItemTextParser.DecideVendorPurchase(witchBuild, witchChar, pShopBoots, pCurBoots, null, null, null, playerGold: 280);
            var buyMaceDec = Poe2ItemTextParser.DecideVendorPurchase(witchBuild, witchChar, pOffMace, null, null, null, null, playerGold: 280);
            Assert(buyWandDec.ShouldBuy && buyWandDec.HasPremiumAffix
                && buyBootsDec.ShouldBuy && buyBootsDec.HasPremiumAffix
                && !buyMaceDec.ShouldBuy,
                $"Part 4l7d3: Vendor buyer must approve +1 Minion Skills Wand & +15% MS Boots and reject off-class 2H Mace (wand={buyWandDec.ShouldBuy}, boots={buyBootsDec.ShouldBuy}, mace={buyMaceDec.ShouldBuy})");

            var destroyModal = Poe2Live.ClassifyModalOverlayCandidate("", ["你無法將此道具丟置於此。請問要摧毀它嗎？", "摧毀"], 135);
            Assert(destroyModal.IsOpen && destroyModal.Kind == "ConfirmDialog",
                $"Part 4l7d4: UiRoot[135] destroy-item confirmation popup must classify as Open/ConfirmDialog, got {destroyModal}");

            // 4l7d4b: InventoryUiInfo.TryFindEmptySlotCenter + IsCellOccupied + ConfirmDialog cursor-item auto-park!
            var fragBag = new Poe2Live.InventoryUiInfo(
                IsInventoryOpen: true, IsVendorWindowOpen: false, Gold: 500,
                GridAbsX: 1600f, GridAbsY: 800f, GridWidth: 600f, GridHeight: 250f,
                Items: [new Poe2Live.InventorySlotItem(1, 0, 0, 10, 5, 1600f, 800f, 500f, 250f)],
                OccupiedCells: 50, TotalCells: 60, CanvasHeight: 1600f);
            var hole2x3 = fragBag.TryFindEmptySlotCenter(2, 3);
            Assert(fragBag.IsCellOccupied(0, 0) && !fragBag.IsCellOccupied(10, 0)
                && hole2x3 is { Col: 10, Row: 0 }
                && fragBag.TryFindEmptySlotCenter(3, 3) is null,
                $"Part 4l7d4b: TryFindEmptySlotCenter must find exact (10,0) 2x3 hole and reject 3x3, got hole={hole2x3}");

            // Fragmented bag with 2x2 hole at (10,0) + single 1x1 scroll at (10,2) + free cells at (11,2..4):
            // no contiguous 2x3 free hole, so TryFindSingleOverlapSwapWindow(2,3) MUST locate the 1x1 victim at (10,2)!
            var swapFragBag = new Poe2Live.InventoryUiInfo(
                IsInventoryOpen: true, IsVendorWindowOpen: false, Gold: 500,
                GridAbsX: 1600f, GridAbsY: 800f, GridWidth: 600f, GridHeight: 250f,
                Items:
                [
                    new Poe2Live.InventorySlotItem(1, 0, 0, 10, 5, 1600f, 800f, 500f, 250f),
                    new Poe2Live.InventorySlotItem(2, 10, 2, 1, 1, 2100f, 900f, 50f, 50f),
                ],
                OccupiedCells: 51, TotalCells: 60, CanvasHeight: 1600f);
            var swapWin = swapFragBag.TryFindSingleOverlapSwapWindow(2, 3);
            Assert(swapFragBag.TryFindEmptySlotCenter(2, 3) is null
                && swapWin is { Col: 10, Row: 0, Victim.Col: 10, Victim.Row: 2 },
                $"Part 4l7d4b2: Fragmented bag swap-park must find single 1x1 victim at (10,2) for 2x3 cursor item, got {swapWin}");

            var parkClock = new VirtualClock(t0);
            var parkModalOpen = true;
            var parkInvOpen = false;
            var parkParked = false;
            var parkClicks = new List<(int X, int Y)>();
            var parkInput = new T77PassiveCanvasMockInput(
                onTap: vk =>
                {
                    if (vk == 0x1B) parkModalOpen = false;
                    if (vk == 0x49) parkInvOpen = !parkInvOpen;
                },
                onMouseMove: (_, _) => { },
                onMouseDown: _ => { },
                onMouseUp: _ => { },
                onMouseClick: (x, y, btn) =>
                {
                    if (btn == MouseButton.Left && parkInvOpen)
                    {
                        parkClicks.Add((x, y));
                        parkParked = true;
                    }
                });
            ScriptGameSnapshot MakeParkSnap() => new(
                InGame: true, IsFocused: true, AreaCode: "G1_town", AreaLevel: 1, AreaHash: 0x4701u,
                MapVisible: false, PlayerGrid: new NumVec2(300f, 250f), PlayerWorld: default,
                PlayerName: "TestWitch", PlayerLevel: 7,
                Vitals: new Poe2Live.Vitals(135, 135, 128, 128, 10, 10),
                Entities: Array.Empty<Poe2Live.EntityDot>(), Landmarks: Array.Empty<Poe2Live.Landmark>(), Terrain: null,
                ExploredCount: 0, IsCellExplored: static (_, _) => false,
                CameraMatrix: null, WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080,
                ModalOverlay: parkModalOpen ? destroyModal : Poe2Live.ModalOverlayInfo.Closed,
                InventoryUi: new Poe2Live.InventoryUiInfo(
                    IsInventoryOpen: parkInvOpen, IsVendorWindowOpen: false, Gold: 500,
                    GridAbsX: 1600f, GridAbsY: 800f, GridWidth: 600f, GridHeight: 250f,
                    Items: parkParked
                        ? [new Poe2Live.InventorySlotItem(1, 0, 0, 10, 5, 1600f, 800f, 500f, 250f),
                           new Poe2Live.InventorySlotItem(2, 10, 0, 2, 4, 2100f, 800f, 100f, 200f)]
                        : [new Poe2Live.InventorySlotItem(1, 0, 0, 10, 5, 1600f, 800f, 500f, 250f)],
                    OccupiedCells: parkParked ? 58 : 50, TotalCells: 60, CanvasHeight: 1600f),
                CapturedAtUtc: parkClock.UtcNow);
            var parkRt = new T73DynamicRuntime(MakeParkSnap, parkInput, parkClock);
            var parkCtx = new ScriptHostContext(parkRt, storage, _ => { }, _ => { }, dryRun: false, CancellationToken.None);
            parkClock.Advance(TimeSpan.FromSeconds(1));
            var parkDismissed = parkCtx.DismissBlockingModalIfOpen("test_confirm_park");
            Assert(parkDismissed && !parkModalOpen && parkParked && parkClicks.Count == 1 && !parkInvOpen,
                $"Part 4l7d4b: ConfirmDialog guard must Esc, open bag, click free 2x4/2x3 slot, verify occ grew, and close bag (dismissed={parkDismissed}, parked={parkParked}, clicks={parkClicks.Count}, invOpen={parkInvOpen})");

            // 4l7d4c: Empty OffHand ranking for Witch Sceptre profile must rank Sceptre far above white 2x4 Tower Shield
            const string whiteTowerShieldRaw = """
                物品種類: 盾
                稀有度: 普通
                朽木塔盾
                --------
                護甲: 18
                格擋機率: 25%
                """;
            const string magicSceptreRaw = """
                物品種類: 權杖
                稀有度: 魔法
                監督者的雜響權杖
                --------
                精魂: 100
                需求: 等級 4
                --------
                召喚物造成 20% 更多傷害
                """;
            const string equippedWandRaw = """
                物品種類: 法杖
                稀有度: 魔法
                凋零法杖
                --------
                需求: 等級 2
                """;
            var pTowerShield4c = Poe2ItemTextParser.Parse(whiteTowerShieldRaw)!;
            var pSceptre4c = Poe2ItemTextParser.Parse(magicSceptreRaw)!;
            var pWand4c = Poe2ItemTextParser.Parse(equippedWandRaw)!;
            var shieldDec = Poe2ItemTextParser.DecideUpgrade(witchBuild, witchChar, pTowerShield4c, null, null, pWand4c, null);
            var sceptreDec = Poe2ItemTextParser.DecideUpgrade(witchBuild, witchChar, pSceptre4c, pWand4c, null, pWand4c, null);
            Assert(sceptreDec.ShouldEquip && sceptreDec.TargetSlot == EquipmentSlot.OffHand
                && sceptreDec.ScoreDelta > shieldDec.ScoreDelta + 150.0,
                $"Part 4l7d4c: Empty OffHand for Witch must rank Sceptre ({sceptreDec.ScoreDelta:F1}) far above Tower Shield ({shieldDec.ScoreDelta:F1})");

            // 4l7d4d: Sceptre/Minion Witch must REJECT 2H Staff (would strip +100 Spirit Sceptre) in BOTH DecideUpgrade
            //         and DecideVendorPurchase, CompareSwap must drop OffHand on 2H MainHand, and Sceptre must route to
            //         OffHand even when MainHand is empty (leaving MainHand open for a Wand)!
            const string twoHandStaffRaw = """
                物品種類: 長杖
                稀有度: 魔法
                火花的電流長杖
                --------
                需求: 等級 4
                --------
                所有閃電法術技能等級 +1
                增加 24% 法術傷害
                """;
            var pTwoHandStaff = Poe2ItemTextParser.Parse(twoHandStaffRaw)!;
            var staffUpWithOh = Poe2ItemTextParser.DecideUpgrade(witchBuild, witchChar, pTwoHandStaff, pWand4c, null, pWand4c, pSceptre4c);
            var staffUpEmptyOh = Poe2ItemTextParser.DecideUpgrade(witchBuild, witchChar, pTwoHandStaff, pWand4c, null, pWand4c, null);
            var staffBuyDec = Poe2ItemTextParser.DecideVendorPurchase(witchBuild, witchChar, pTwoHandStaff, pWand4c, null, pWand4c, pSceptre4c, playerGold: 300);
            var sceptreEmptyMhDec = Poe2ItemTextParser.DecideUpgrade(witchBuild, witchChar, pSceptre4c, null, null, null, null);
            var staffSimChar = witchChar.Clone();
            staffSimChar.EquippedItems[EquipmentSlot.MainHand] = pWand4c.Equipment!.Clone();
            staffSimChar.EquippedItems[EquipmentSlot.OffHand] = pSceptre4c.Equipment!.Clone();
            staffSimChar.EquippedItems[EquipmentSlot.OffHand].Slot = EquipmentSlot.OffHand;
            var staffCmp = EquipmentEvaluator.CompareSwap(witchBuild, staffSimChar, pTwoHandStaff.Equipment!);
            Assert(pTwoHandStaff.Equipment!.IsTwoHanded
                && !staffUpWithOh.ShouldEquip && !staffUpEmptyOh.ShouldEquip && !staffBuyDec.ShouldBuy
                && staffCmp.AfterStats.SpiritMax < staffCmp.BeforeStats.SpiritMax
                && staffCmp.Verdict == SwapVerdict.Downgrade
                && sceptreEmptyMhDec.ShouldEquip && sceptreEmptyMhDec.TargetSlot == EquipmentSlot.OffHand,
                $"Part 4l7d4d: Minion/Sceptre Witch must reject 2H Staff (upOh={staffUpWithOh.ShouldEquip}, upEmpty={staffUpEmptyOh.ShouldEquip}, buy={staffBuyDec.ShouldBuy}, spirit={staffCmp.BeforeStats.SpiritMax}->{staffCmp.AfterStats.SpiritMax}, verdict={staffCmp.Verdict}) and route Sceptre to OffHand when MainHand empty (slot={sceptreEmptyMhDec.TargetSlot})");

            // 4l7d4e: Empty MainHand may buy a Normal matching Wand from Vendor, and SkillAliasCatalog recognizes BoneBlast/PowerSiphon/LightningBolt
            const string normalWandRaw = """
                物品種類: 法杖
                稀有度: 普通
                凋零法杖
                --------
                需求: 等級 2
                """;
            var pNormWand = Poe2ItemTextParser.Parse(normalWandRaw)!;
            var buyEmptyMhWand = Poe2ItemTextParser.DecideVendorPurchase(witchBuild, witchChar, pNormWand, null, null, null, pSceptre4c, playerGold: 120);
            var boneMatch = SkillAliasCatalog.FindByIconPath("Art/2DArt/SkillIcons/BoneBlastWeaponSkill.dds");
            var siphonMatch = SkillAliasCatalog.FindByIconPath("Art/2DArt/SkillIcons/PowerSiphonWeaponSkill.dds");
            Assert(buyEmptyMhWand.ShouldBuy && buyEmptyMhWand.TargetSlot == EquipmentSlot.MainHand
                && boneMatch?.SkillId == "bone_blast" && siphonMatch?.SkillId == "power_siphon",
                $"Part 4l7d4e: Empty MainHand must allow buying Normal Wand ({buyEmptyMhWand.ShouldBuy}/{buyEmptyMhWand.TargetSlot}) and SkillAliasCatalog must recognize BoneBlast/PowerSiphon");

            // 4l7d4f: Ranged/Spell Witch rotation must exclude UnarmedDefaultSkill when real spells are bound
            var unarmedBar = new Poe2Live.SkillBarUiInfo(
            [
                new(2, "RMB", new(0, 0, 40, 40), "Art/2DArt/SkillIcons/UnarmedDefaultSkill.dds", true),
                new(3, "Q", new(50, 0, 40, 40), "Art/2DArt/SkillIcons/WitchUnearth.dds", true),
                new(5, "E", new(100, 0, 40, 40), "Art/2DArt/SkillIcons/WitchContagion.dds", true),
            ], IsPickerOpen: false, PickerTiles: Array.Empty<Poe2Live.SkillPickerTileInfo>(), CanvasHeight: 1600f);
            var filteredRot = CombatPrepPlanner.BuildLiveSyncedCombatRotation(witchBuild, null, 8, unarmedBar);
            Assert(filteredRot.Count == 2 && !filteredRot.Any(r => r.Key == "RMB"),
                $"Part 4l7d4f: Ranged Witch rotation must exclude UnarmedDefaultSkill when spells exist, got [{string.Join(",", filteredRot.Select(r => r.Key + "=" + r.Name))}]");

            // 4l7d4g: Class-aware gear comparison (Witch vs Huntress Spear / Warrior Armour / ES Robe; Ranger vs Wand / Int Robe)
            const string huntressSpearRaw = """
                物品種類: 長矛
                稀有度: 魔法
                硬木長矛
                --------
                物理傷害: 12-22
                需求: 等級 4
                """;
            const string highStrPlateRaw = """
                物品種類: 身體護甲
                稀有度: 稀有
                戰士重鎧
                --------
                護甲: 85
                需求: 等級 6, 力量 26
                --------
                +24 最大生命
                """;
            const string witchEsRobeRaw = """
                物品種類: 身體護甲
                稀有度: 魔法
                學徒長袍
                --------
                能量護盾: 38
                需求: 等級 4, 智慧 16
                --------
                +18 最大生命
                """;
            const string lowStrArmourRaw = """
                物品種類: 身體護甲
                稀有度: 魔法
                輕型胸甲
                --------
                護甲: 38
                需求: 等級 4
                --------
                +18 最大生命
                """;
            var pSpear4g = Poe2ItemTextParser.Parse(huntressSpearRaw)!;
            var pHighStrPlate4g = Poe2ItemTextParser.Parse(highStrPlateRaw)!;
            var pEsRobe4g = Poe2ItemTextParser.Parse(witchEsRobeRaw)!;
            var pLowArmour4g = Poe2ItemTextParser.Parse(lowStrArmourRaw)!;
            var witchLv8Char = new CharacterState { ProfileId = witchBuild.Id, ClassName = "Witch", Level = 8, BaseAttributes = new AttributeSet(7, 7, 15) };
            witchLv8Char.KnownMissingFields.Add("EquippedItems");
            var witchSpearReject = Poe2ItemTextParser.DecideUpgrade(witchBuild, witchLv8Char, pSpear4g, null, null, null, pSceptre4c);
            var witchShieldReject = Poe2ItemTextParser.DecideUpgrade(witchBuild, witchLv8Char, pTowerShield4c, null, null, pWand4c, null);
            var witchStrPlateReject = Poe2ItemTextParser.DecideUpgrade(witchBuild, witchLv8Char, pHighStrPlate4g, null, null, null, null);
            var witchWandReplacesSpear = Poe2ItemTextParser.DecideUpgrade(witchBuild, witchLv8Char, pWand4c, pSpear4g, null, pSpear4g, pSceptre4c);
            var witchEsOverArmour = Poe2ItemTextParser.DecideUpgrade(witchBuild, witchLv8Char, pEsRobe4g, pLowArmour4g, null, null, null);
            var deadeyeWandReject = Poe2ItemTextParser.DecideUpgrade(deadeyeProfile, lv5Char, pWand4c, null, null, null, null);
            Assert(!witchSpearReject.ShouldEquip && !witchShieldReject.ShouldEquip && !witchStrPlateReject.ShouldEquip
                && witchWandReplacesSpear.ShouldEquip && witchWandReplacesSpear.TargetSlot == EquipmentSlot.MainHand
                && witchEsOverArmour.ShouldEquip
                && !deadeyeWandReject.ShouldEquip,
                $"Part 4l7d4g: Class-aware gear rules failed (witchSpear={witchSpearReject.ShouldEquip}, witchShield={witchShieldReject.ShouldEquip}, witchStrPlate={witchStrPlateReject.ShouldEquip}, wandOverSpear={witchWandReplacesSpear.ShouldEquip}, esOverArmour={witchEsOverArmour.ShouldEquip}, deadeyeWand={deadeyeWandReject.ShouldEquip})");

            // 4l7d5 (Audit Finding #1): Runes / Essences / Soul Cores / Charms must NEVER trigger IsPermanentStatConsumable!
            const string glacialRuneRaw = """
                Item Class: Socketable
                Rarity: Currency
                Glacial Rune
                --------
                Armour: +12% to Cold Resistance
                --------
                Right click this item then left click a socketed item to apply it.
                """;
            const string essenceBodyRaw = """
                Item Class: Stackable Currency
                Rarity: Currency
                Essence of the Body
                --------
                Upgrades a normal item to magic with one guaranteed Life modifier (+15 to maximum Life)
                --------
                Right click this item then left click a normal item to apply it.
                """;
            var pRune = Poe2ItemTextParser.Parse(glacialRuneRaw);
            var pEssence = Poe2ItemTextParser.Parse(essenceBodyRaw);
            Assert(pRune is { IsPermanentStatConsumable: false } && pEssence is { IsPermanentStatConsumable: false },
                $"Part 4l7d5: Runes & Essences must NEVER flag as IsPermanentStatConsumable (rune={pRune?.IsPermanentStatConsumable}, essence={pEssence?.IsPermanentStatConsumable})");

            // 4l7d6 (Audit Finding #2): Never blind-sweep cols 2..11 or 4..11 when Ctrl+C scan fails!
            var blindEmptyInv = new Poe2Live.InventoryUiInfo(
                IsInventoryOpen: true, IsVendorWindowOpen: true, Gold: 500,
                GridAbsX: 1884f, GridAbsY: 886f, GridWidth: 936f, GridHeight: 390f,
                Items: Array.Empty<Poe2Live.InventorySlotItem>(), OccupiedCells: 0, TotalCells: 60, CanvasHeight: 1600f);
            var blindFull1x1Inv = blindEmptyInv with
            {
                Items = [new(0xD1, Col: 6, Row: 0, CellsW: 1, CellsH: 1, AbsX: 2352f, AbsY: 886f, Width: 78f, Height: 78f, Text: "")],
                OccupiedCells = 58,
            };
            var blindSnap = MakeL2Snap() with { InventoryUi = blindEmptyInv };
            Assert(MissionApi.BuildSellClickTargets(blindSnap, blindEmptyInv).Count == 0
                && MissionApi.BuildSellClickTargets(blindSnap, blindFull1x1Inv).Count == 0,
                "Part 4l7d6: BuildSellClickTargets must return 0 targets (never blind-sweep cols 2..11 or 4..11) when Ctrl+C scan fails");

            // 4l7d7 (Audit Finding #4): Greater/Perfect PoE2 orbs excluded from crafting & ZH Annulment (無效石/无效石) protected!
            const string greaterTransRaw = """
                Item Class: Stackable Currency
                Rarity: Currency
                Greater Orb of Transmutation
                --------
                Stack Size: 1/40
                """;
            const string perfectRegalZhRaw = """
                物品種類: 可堆疊通貨
                稀有度: 通貨
                完美富豪石
                --------
                堆疊數量: 1/20
                """;
            const string annulZhRaw = """
                物品種類: 可堆疊通貨
                稀有度: 通貨
                無效石
                --------
                堆疊數量: 1/20
                """;
            var pGreaterTrans = Poe2ItemTextParser.Parse(greaterTransRaw);
            var pPerfectRegal = Poe2ItemTextParser.Parse(perfectRegalZhRaw);
            var pAnnulZh = Poe2ItemTextParser.Parse(annulZhRaw);
            Assert(pGreaterTrans is { IsHighValueProtectedCurrency: true, CraftOrbKind: SafeCraftOrbKind.None }
                && pPerfectRegal is { IsHighValueProtectedCurrency: true, CraftOrbKind: SafeCraftOrbKind.None }
                && pAnnulZh is { IsHighValueProtectedCurrency: true, CraftOrbKind: SafeCraftOrbKind.None },
                $"Part 4l7d7: Greater/Perfect crafting orbs and ZH Orb of Annulment (無效石) must be high-value protected with CraftOrbKind=None");

            // 4l7d8 (Audit Finding #6 & #27): Loading-frame AreaHash=0 must preserve LastObservedAreaHash for zone-change clearing,
            //       IceSpike must classify tight (<=7.5f / weight>=3.0f), and BossMoveCatalog.Find must strip @level suffixes!
            var sess4l7d8 = new POE2Radar.Overlay.Combat.CombatSessionState(7488, new VirtualClock(t0)) { LastObservedAreaHash = 0x1111u };
            sess4l7d8.ConfirmedWorkingSkillKeys.Add("RMB");
            sess4l7d8.OnZoneChangedOrDeath(0u); // loading frame
            Assert(sess4l7d8.LastObservedAreaHash == 0x1111u && sess4l7d8.ConfirmedWorkingSkillKeys.Contains("RMB"),
                "Part 4l7d8a: Loading frame AreaHash=0 must preserve LastObservedAreaHash");
            sess4l7d8.OnZoneChangedOrDeath(0x2222u); // new zone
            Assert(sess4l7d8.LastObservedAreaHash == 0x2222u && !sess4l7d8.ConfirmedWorkingSkillKeys.Contains("RMB"),
                "Part 4l7d8b: Zone change after loading frame must clear ConfirmedWorkingSkillKeys");
            var iceSpikeDot8 = new Poe2Live.EntityDot(
                Id: 9910, Address: 0, Grid: new NumVec2(10f, 10f), World: default,
                Category: Poe2Live.EntityCategory.Other, Metadata: "Metadata/Effects/Spells/monsters_effects/Act1_FOUR/CarrionCrone/IceSpike",
                HpCur: 0, HpMax: 0, Poi: false, Reaction: 0, Rarity: Poe2Live.Rarity.NonMonster, Opened: false);
            var spikeOk8 = WorldModel.TryClassifyGroundHazard(iceSpikeDot8, out var spikeR8, out var spikeW8);
            var beiraCat8 = POE2Radar.Overlay.Combat.BossMoveCatalog.Find("G1_2", "Metadata/Monsters/Hags/UrchinHagBoss@2");
            Assert(spikeOk8 && spikeR8 <= 7.5f && spikeW8 >= 3.0f && beiraCat8 is not null,
                $"Part 4l7d8c: IceSpike must classify tight (r={spikeR8:F1}<=7.5, w={spikeW8:F1}>=3.0) and BossMoveCatalog.Find must strip @2 (found={beiraCat8 != null})");

            // 4l7c: Hooded One free mass-identification path in town (identifies everything in 1 click without Scroll of Wisdom!)
            var l7cDlgOpen = false;
            var l7cHoodedClicked = false;
            var l7cInput = new T77PassiveCanvasMockInput(
                onTap: vk => { if (vk == 0x1B) l7cDlgOpen = false; },
                onMouseMove: (_, _) => { }, onMouseDown: _ => { }, onMouseUp: _ => { },
                onMouseClick: (_, _, btn) =>
                {
                    if (btn != MouseButton.Left) return;
                    if (!l7cDlgOpen) l7cDlgOpen = true;
                    else { l7cHoodedClicked = true; l7cDlgOpen = false; }
                });
            ScriptGameSnapshot MakeL7cSnap() => new(
                InGame: true, IsFocused: true, AreaCode: "G1_town", AreaLevel: 5, AreaHash: 0x7011u,
                MapVisible: false, PlayerGrid: new NumVec2(40f, 40f),
                PlayerWorld: new Vector3 { X = 40f * Poe2.WorldToGridRatio, Y = 40f * Poe2.WorldToGridRatio, Z = 0f },
                PlayerName: "RangerHero", PlayerLevel: 5, Vitals: new Poe2Live.Vitals(120, 120, 60, 60, 0, 0),
                Entities:
                [
                    new(7710, 0x7710, new NumVec2(43f, 40f),
                        new Vector3 { X = 43f * Poe2.WorldToGridRatio, Y = 40f * Poe2.WorldToGridRatio, Z = 0f },
                        Poe2Live.EntityCategory.Npc, "Metadata/NPC/Act1/HoodedMentor",
                        0, 0, true, 1, Poe2Live.Rarity.NonMonster, false, IsTargetable: true),
                ],
                Landmarks: Array.Empty<Poe2Live.Landmark>(),
                Terrain: activeDynTerrain, ExploredCount: 0, IsCellExplored: static (_, _) => false,
                CameraMatrix: l2Cam, WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080,
                NpcDialog: l7cDlgOpen
                    ? new Poe2Live.NpcDialogInfo(true, "兜帽人", [new Poe2Live.UiNode(0xD8, "鑑定物品", 400f, 500f, 220f, 42f, true, 2)], 2844f, 1600f)
                    : Poe2Live.NpcDialogInfo.Closed,
                InventoryUi: Poe2Live.InventoryUiInfo.Empty);
            var l7cRt = new T73DynamicRuntime(MakeL7cSnap, l7cInput, new VirtualClock(t0));
            var l7cApi = new ScriptHostApi(l7cRt, storage, _ => { }, _ => { }, dryRun: false, CancellationToken.None);
            _ = l7cApi.Mission.sellInTown(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["returnToField"] = false });
            Assert(l7cHoodedClicked,
                "Part 4l7c: When Hooded One (HoodedMentor) is present in town, sellInTown must select '鑑定物品' for free mass identification");

            // 4l7d9: GameApi.ensureLoggedIn() & EnsureLoggedIn() auto-triggers AutoLogin when !InGame and recovers seamlessly!
            var loggedIn4l7d9 = false;
            var autoLoginCalls4l7d9 = 0;
            var rt4l7d9 = new T73DynamicRuntime(
                () => MakeL7cSnap() with { InGame = loggedIn4l7d9 },
                l7cInput,
                new VirtualClock(t0));
            var api4l7d9 = new ScriptHostApi(
                rt4l7d9, storage, _ => { }, _ => { }, dryRun: false, CancellationToken.None,
                triggerAutoLogin: _ => { autoLoginCalls4l7d9++; loggedIn4l7d9 = true; return (true, null); },
                isAutoLoginRunning: () => false);
            var alRes1 = api4l7d9.Game.ensureLoggedIn(10_000);
            var alOk1 = (bool)(alRes1.GetType().GetProperty("ok")?.GetValue(alRes1) ?? false);
            var alTrig1 = (bool)(alRes1.GetType().GetProperty("triggered")?.GetValue(alRes1) ?? false);
            var alRes2 = api4l7d9.Game.ensureLoggedIn(10_000);
            var alAlready2 = (bool)(alRes2.GetType().GetProperty("alreadyInGame")?.GetValue(alRes2) ?? false);
            Assert(alOk1 && alTrig1 && autoLoginCalls4l7d9 == 1 && alAlready2,
                $"Part 4l7d9: game.ensureLoggedIn must trigger AutoLogin once when disconnected and skip when already InGame (ok={alOk1}, trig={alTrig1}, calls={autoLoginCalls4l7d9}, already={alAlready2})");

            // 4l7d10: When Phase B 'I' key fails to open Inventory, Phase C's open Vendor window MUST trigger
            //         in-vendor Ctrl+C fallback scan and sell unwanted gear (while still protecting Divine Orb)!
            var d10VendorOpen = false;
            var d10DlgOpen = false;
            var d10CtrlDown = false;
            var d10SoldPts = new List<(int X, int Y)>();
            var d10HoverX = 0;
            T73DynamicRuntime? d10Rt = null;
            var d10Items = new Poe2Live.InventorySlotItem[]
            {
                new(0xE1, Col: 0, Row: 0, CellsW: 1, CellsH: 1, AbsX: 1884f, AbsY: 886f, Width: 78f, Height: 78f, Text: "1"),
                new(0xE2, Col: 3, Row: 0, CellsW: 2, CellsH: 3, AbsX: 2118f, AbsY: 886f, Width: 156f, Height: 234f, Text: ""),
            };
            var d10Input = new T77PassiveCanvasMockInput(
                onTap: vk =>
                {
                    if (vk == 0x43 && d10CtrlDown && d10Rt is not null) // Ctrl+C
                        d10Rt.ClipboardText = d10HoverX < 1350 ? divineOrbRaw : offClassMaceRaw;
                    else if (vk == 0x1B) { d10VendorOpen = false; d10DlgOpen = false; }
                    // Note: intentionally ignore 0x49 ('I') to simulate Phase B inventory hotkey miss!
                },
                onMouseMove: (x, _) => { d10HoverX = x; },
                onMouseDown: _ => { }, onMouseUp: _ => { },
                onMouseClick: (x, y, btn) =>
                {
                    if (btn != MouseButton.Left) return;
                    if (!d10DlgOpen && !d10VendorOpen) { d10DlgOpen = true; return; }
                    if (d10DlgOpen && !d10VendorOpen) { d10DlgOpen = false; d10VendorOpen = true; return; }
                    if (d10VendorOpen && d10CtrlDown) d10SoldPts.Add((x, y));
                },
                onKeyDown: vk => { if (vk == 0xA2) d10CtrlDown = true; },
                onKeyUp: vk => { if (vk == 0xA2) d10CtrlDown = false; });
            ScriptGameSnapshot MakeD10Snap() => MakeL7cSnap() with
            {
                Entities =
                [
                    new(7720, 0x7720, new NumVec2(43f, 40f),
                        new Vector3 { X = 43f * Poe2.WorldToGridRatio, Y = 40f * Poe2.WorldToGridRatio, Z = 0f },
                        Poe2Live.EntityCategory.Npc, "Metadata/NPC/Act1/Una",
                        0, 0, true, 1, Poe2Live.Rarity.NonMonster, false, IsTargetable: true),
                ],
                NpcDialog = d10DlgOpen
                    ? new Poe2Live.NpcDialogInfo(true, "烏娜", [new Poe2Live.UiNode(0xD9, "購買或出售物品", 400f, 500f, 220f, 42f, true, 2)], 2844f, 1600f)
                    : Poe2Live.NpcDialogInfo.Closed,
                InventoryUi = new Poe2Live.InventoryUiInfo(
                    IsInventoryOpen: d10VendorOpen, IsVendorWindowOpen: d10VendorOpen, Gold: 120,
                    GridAbsX: 1884f, GridAbsY: 886f, GridWidth: 936f, GridHeight: 390f,
                    Items: d10VendorOpen ? d10Items : Array.Empty<Poe2Live.InventorySlotItem>(),
                    OccupiedCells: 58, TotalCells: 60, CanvasHeight: 1600f),
            };
            d10Rt = new T73DynamicRuntime(MakeD10Snap, d10Input, new VirtualClock(t0));
            var d10Api = new ScriptHostApi(d10Rt, storage, _ => { }, _ => { }, dryRun: false, CancellationToken.None);
            var d10Res = d10Api.Mission.sellInTown(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["returnToField"] = false,
                ["buyUpgrades"] = false,
            });
            var d10Sold = (int)(d10Res.GetType().GetProperty("sold")?.GetValue(d10Res) ?? 0);
            Assert(d10Sold == 1 && d10SoldPts.Count == 1 && d10SoldPts[0].X >= 1350,
                $"Part 4l7d10: Phase C in-vendor fallback Ctrl+C scan must sell the 1 unwanted mace and protect Divine Orb when Phase B 'I' missed (sold={d10Sold}, pts={d10SoldPts.Count})");

            // 4l7d11: Full-bag Scroll-of-Wisdom auto-buy -> identify -> equip upgrade -> sell junk -> reset full-bag flag -> clean portal return!
            const string unidWandRaw11 = """
                物品種類: 法杖
                稀有度: 魔法
                調和法杖
                --------
                未鑑定
                """;
            const string unidMaceRaw11 = """
                物品種類: 雙手錘
                稀有度: 魔法
                橡木巨錘
                --------
                未鑑定
                """;
            const string scrollRaw11 = """
                物品種類: 可堆疊通貨
                稀有度: 通貨
                知識卷軸
                --------
                堆疊數量: 1/40
                """;
            var d11InvOpen = false;
            var d11VendorOpen = false;
            var d11DlgOpen = false;
            var d11CtrlDown = false;
            var d11ShiftDown = false;
            var d11ScrollArmed = false;
            var d11BoughtScroll = false;
            var d11WandId = false;
            var d11MaceId = false;
            var d11EquippedWand = false;
            var d11HoldingWand = false;
            var d11SoldCount = 0;
            var d11Gold = 200;
            var d11HoverX = 0;
            var d11HoverY = 0;
            T73DynamicRuntime? d11Rt = null;
            var d11EquipSlots = new Dictionary<string, Poe2Live.EquipmentSlotRect>(StringComparer.OrdinalIgnoreCase)
            {
                ["MainHand"] = new("MainHand", 1940f, 320f, 156f, 234f),
            };
            var d11ShopSlots = new Poe2Live.InventorySlotItem[]
            {
                new(0xF0, Col: 0, Row: 0, CellsW: 1, CellsH: 1, AbsX: 300f, AbsY: 400f, Width: 78f, Height: 78f, Text: "1"),
            };
            List<Poe2Live.InventorySlotItem> BuildD11Bag()
            {
                var list = new List<Poe2Live.InventorySlotItem>();
                if (!d11EquippedWand)
                    list.Add(new(0xF1, Col: 0, Row: 0, CellsW: 1, CellsH: 3, AbsX: 1884f, AbsY: 886f, Width: 78f, Height: 234f, Text: ""));
                if (d11SoldCount == 0)
                    list.Add(new(0xF2, Col: 3, Row: 0, CellsW: 2, CellsH: 3, AbsX: 2118f, AbsY: 886f, Width: 156f, Height: 234f, Text: ""));
                if (d11BoughtScroll)
                    list.Add(new(0xF3, Col: 6, Row: 0, CellsW: 1, CellsH: 1, AbsX: 2352f, AbsY: 886f, Width: 78f, Height: 78f, Text: "2"));
                return list;
            }
            var d11Input = new T77PassiveCanvasMockInput(
                onTap: vk =>
                {
                    if (vk == 0x49) d11InvOpen = !d11InvOpen;
                    else if (vk == 0x1B) { d11InvOpen = false; d11VendorOpen = false; d11DlgOpen = false; }
                    else if (vk == 0x43 && d11CtrlDown && d11Rt is not null)
                    {
                        if (d11VendorOpen && d11HoverX < 500)
                            d11Rt.ClipboardText = scrollRaw11;
                        else if (d11HoverY < 450 && d11HoverX >= 1250)
                            d11Rt.ClipboardText = d11EquippedWand ? shopPlusSkillWandRaw : null;
                        else if (d11HoverX >= 1250 && d11HoverX < 1380)
                            d11Rt.ClipboardText = d11EquippedWand ? null : (d11WandId ? shopPlusSkillWandRaw : unidWandRaw11);
                        else if (d11HoverX >= 1380 && d11HoverX < 1560)
                            d11Rt.ClipboardText = d11SoldCount > 0 ? null : (d11MaceId ? offClassMaceRaw : unidMaceRaw11);
                        else if (d11HoverX >= 1560 && d11BoughtScroll)
                            d11Rt.ClipboardText = scrollRaw11;
                        else
                            d11Rt.ClipboardText = null;
                    }
                },
                onMouseMove: (x, y) => { d11HoverX = x; d11HoverY = y; },
                onMouseDown: _ => { }, onMouseUp: _ => { },
                onMouseClick: (x, y, btn) =>
                {
                    if (btn == MouseButton.Right)
                    {
                        if (x >= 1560 && y >= 598 && d11BoughtScroll) d11ScrollArmed = true;
                        else d11ScrollArmed = false;
                        return;
                    }
                    if (btn != MouseButton.Left) return;
                    if (!d11DlgOpen && !d11VendorOpen && !d11InvOpen) { d11DlgOpen = true; return; }
                    if (d11DlgOpen && !d11VendorOpen) { d11DlgOpen = false; d11VendorOpen = true; d11InvOpen = true; return; }
                    if (d11VendorOpen && d11CtrlDown && x < 500)
                    {
                        d11BoughtScroll = true;
                        d11Gold = Math.Max(0, d11Gold - 25);
                        return;
                    }
                    if (d11ScrollArmed && y >= 550)
                    {
                        if (x >= 1250 && x < 1380) d11WandId = true;
                        else if (x >= 1380 && x < 1560) d11MaceId = true;
                        if (!d11ShiftDown) d11ScrollArmed = false;
                        return;
                    }
                    if (d11InvOpen && !d11CtrlDown && !d11ScrollArmed)
                    {
                        if (y >= 550 && x >= 1250 && x < 1380 && d11WandId && !d11EquippedWand) d11HoldingWand = true;
                        else if (y < 450 && x >= 1250 && d11HoldingWand) { d11EquippedWand = true; d11HoldingWand = false; }
                        return;
                    }
                    if (d11VendorOpen && d11CtrlDown && y >= 550 && x >= 1380 && x < 1560 && d11SoldCount == 0)
                    {
                        d11SoldCount++;
                        d11Gold += 32;
                    }
                },
                onKeyDown: vk => { if (vk == 0xA2) d11CtrlDown = true; else if (vk == 0xA0) d11ShiftDown = true; },
                onKeyUp: vk => { if (vk == 0xA2) d11CtrlDown = false; else if (vk == 0xA0) d11ShiftDown = false; });
            ScriptGameSnapshot MakeD11Snap() => MakeD10Snap() with
            {
                PlayerName = "WitchHero", PlayerLevel = 5,
                NpcDialog = d11DlgOpen
                    ? new Poe2Live.NpcDialogInfo(true, "烏娜", [new Poe2Live.UiNode(0xDA, "購買或出售物品", 400f, 500f, 220f, 42f, true, 2)], 2844f, 1600f)
                    : Poe2Live.NpcDialogInfo.Closed,
                InventoryUi = new Poe2Live.InventoryUiInfo(
                    IsInventoryOpen: d11InvOpen, IsVendorWindowOpen: d11VendorOpen, Gold: d11Gold,
                    GridAbsX: 1884f, GridAbsY: 886f, GridWidth: 936f, GridHeight: 390f,
                    Items: (d11InvOpen || d11VendorOpen) ? BuildD11Bag() : Array.Empty<Poe2Live.InventorySlotItem>(),
                    OccupiedCells: d11SoldCount > 0 ? 1 : 10, TotalCells: 60, CanvasHeight: 1600f,
                    EquipmentSlots: d11EquipSlots,
                    VendorShopItems: d11VendorOpen ? d11ShopSlots : null),
            };
            d11Rt = new T73DynamicRuntime(MakeD11Snap, d11Input, new VirtualClock(t0));
            var d11Api = new ScriptHostApi(d11Rt, storage, _ => { }, _ => { }, dryRun: false, CancellationToken.None);
            d11Api.Build.setProfile(witchProfile.Id);
            d11Api.Loot.markInventoryFull(); // simulate latched full bag
            var d11Res = d11Api.Mission.sellInTown(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["returnToField"] = false,
                ["buyUpgrades"] = false,
            });
            var d11IdCnt = (int)(d11Res.GetType().GetProperty("identified")?.GetValue(d11Res) ?? 0);
            var d11EqCnt = (int)(d11Res.GetType().GetProperty("equipped")?.GetValue(d11Res) ?? 0);
            var d11SoldCnt = (int)(d11Res.GetType().GetProperty("sold")?.GetValue(d11Res) ?? 0);
            Assert(d11BoughtScroll && d11IdCnt >= 2 && d11EqCnt >= 1 && d11SoldCnt == 1 && !d11Api.Loot.isInventoryFull(),
                $"Part 4l7d11: 0-scroll town trip must auto-buy Wisdom Scrolls, identify both items ({d11IdCnt}), equip upgrade wand ({d11EqCnt}), sell only junk mace ({d11SoldCnt}), and clear full-bag flag (full={d11Api.Loot.isInventoryFull()})");

            // 4l7d12: Unique gear (傳奇) + Divine Orb must NEVER be sold and MUST be auto-stashed into town Stash (倉庫)!
            const string uniqueArmorZhRaw = """
                物品種類: 胸甲
                稀有度: 傳奇
                白袍
                簡易之袍
                --------
                +20 最大生命
                """;
            var pUniq12 = Poe2ItemTextParser.Parse(uniqueArmorZhRaw);
            Assert(pUniq12 is { Rarity: "Unique", IsProtectedFromSale: true, IsSellableGear: false, IsStashCandidate: true },
                $"Part 4l7d12a: Traditional ZH Unique (稀有度: 傳奇) must parse as protected & stashable, never sellable");

            var d12InvOpen = false;
            var d12StashOpen = false;
            var d12CtrlDown = false;
            var d12StashedUnique = false;
            var d12StashedDivine = false;
            var d12HoverX = 0;
            T73DynamicRuntime? d12Rt = null;
            List<Poe2Live.InventorySlotItem> BuildD12Bag()
            {
                var list = new List<Poe2Live.InventorySlotItem>();
                if (!d12StashedUnique)
                    list.Add(new(0x120, Col: 0, Row: 0, CellsW: 2, CellsH: 3, AbsX: 1884f, AbsY: 886f, Width: 156f, Height: 234f, Text: ""));
                if (!d12StashedDivine)
                    list.Add(new(0x121, Col: 3, Row: 0, CellsW: 1, CellsH: 1, AbsX: 2118f, AbsY: 886f, Width: 78f, Height: 78f, Text: "1"));
                return list;
            }
            var d12Input = new T77PassiveCanvasMockInput(
                onTap: vk =>
                {
                    if (vk == 0x49) d12InvOpen = !d12InvOpen;
                    else if (vk == 0x1B) { d12InvOpen = false; d12StashOpen = false; }
                    else if (vk == 0x43 && d12CtrlDown && d12Rt is not null)
                        d12Rt.ClipboardText = d12HoverX < 1400 ? uniqueArmorZhRaw : divineOrbRaw;
                },
                onMouseMove: (x, _) => { d12HoverX = x; },
                onMouseDown: _ => { }, onMouseUp: _ => { },
                onMouseClick: (x, _, btn) =>
                {
                    if (btn != MouseButton.Left) return;
                    if (!d12StashOpen && !d12InvOpen) { d12StashOpen = true; d12InvOpen = true; return; }
                    if (d12StashOpen && d12CtrlDown)
                    {
                        if (x < 1400) d12StashedUnique = true;
                        else d12StashedDivine = true;
                    }
                },
                onKeyDown: vk => { if (vk == 0xA2) d12CtrlDown = true; },
                onKeyUp: vk => { if (vk == 0xA2) d12CtrlDown = false; });
            ScriptGameSnapshot MakeD12Snap() => MakeD10Snap() with
            {
                Entities =
                [
                    new(7730, 0x7730, new NumVec2(43f, 40f),
                        new Vector3 { X = 43f * Poe2.WorldToGridRatio, Y = 40f * Poe2.WorldToGridRatio, Z = 0f },
                        Poe2Live.EntityCategory.Object, "Metadata/MiscellaneousObjects/Stash",
                        0, 0, true, 1, Poe2Live.Rarity.NonMonster, false, IsTargetable: true),
                ],
                InventoryUi = new Poe2Live.InventoryUiInfo(
                    IsInventoryOpen: d12InvOpen, IsVendorWindowOpen: false, Gold: 50,
                    GridAbsX: 1884f, GridAbsY: 886f, GridWidth: 936f, GridHeight: 390f,
                    Items: d12InvOpen ? BuildD12Bag() : Array.Empty<Poe2Live.InventorySlotItem>(),
                    OccupiedCells: (d12StashedUnique ? 0 : 6) + (d12StashedDivine ? 0 : 1), TotalCells: 60, CanvasHeight: 1600f),
            };
            d12Rt = new T73DynamicRuntime(MakeD12Snap, d12Input, new VirtualClock(t0));
            var d12Api = new ScriptHostApi(d12Rt, storage, _ => { }, _ => { }, dryRun: false, CancellationToken.None);
            var d12Res = d12Api.Mission.sellInTown(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["returnToField"] = false,
                ["buyUpgrades"] = false,
            });
            var d12Stashed = (int)(d12Res.GetType().GetProperty("stashed")?.GetValue(d12Res) ?? 0);
            var d12Sold = (int)(d12Res.GetType().GetProperty("sold")?.GetValue(d12Res) ?? 0);
            Assert(d12Stashed == 2 && d12Sold == 0 && d12StashedUnique && d12StashedDivine,
                $"Part 4l7d12b: Unique + Divine Orb must be auto-stashed into town Stash (stashed={d12Stashed}) and NEVER sold (sold={d12Sold})");
        }
        finally
        {
            try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, recursive: true); } catch { }
        }
    }

    /// <summary>
    /// Test 77: Verifies the live-grounded Passive Tree 2D Viewport &amp; Closed-Loop Allocator:
    /// 1) 2D Viewport affine projection + Pan-to-Center bounded drag + 2-point Fiducial registration + AttributeChoice offsets.
    /// 2) Graph-native BFS Frontier planning over official embedded PoE2 PassiveTreeData (strictly adjacent hop from ClassStart).
    /// 3) Closed-loop happy path: pan off-screen node to safe center -> hover tooltip verify -> click -> unconfirmed +1 -> Apply -> commit.
    /// 4) Safety rollback path: tooltip mismatch aborts without clicking Apply and discards draft via Esc; MissionApi never loops infinitely.
    /// </summary>
    private static void Test77_PassiveTreeViewportPanBfsAndClosedLoopTransaction()
    {
        var treeRepo = new POE2Radar.Core.PassiveTree.PassiveTreeRepository(loadEmbedded: true);
        var tree = treeRepo.GetTree();
        var witch = tree.Classes.First(c => c.Name.Equals("Witch", StringComparison.OrdinalIgnoreCase));
        Assert(!string.IsNullOrWhiteSpace(witch.StartNodeId), "Part 1a: Official tree must have Witch start node");

        // =========================================================================
        // Part 1: BFS Frontier Planning + 2D Viewport Projection + Pan-to-Center + Fiducial
        // =========================================================================
        var plan = POE2Radar.Core.PassiveTree.PassiveTreeViewportController.PlanNextFrontierNode(
            tree, "Witch", Array.Empty<string>(), ["Deadly Swarm", "致命蜂群"]);
        Assert(plan is not null && plan.HopsRemaining >= 2,
            $"Part 1b: BFS Frontier from Witch start to Deadly Swarm must plan a multi-hop connected path, got {plan}");
        var startNode = tree.Nodes[witch.StartNodeId!];
        Assert(startNode.NeighborIds.Contains(plan!.NextNode.Id),
            $"Part 1c: First planned frontier node ({plan.NextNode.Id} {plan.NextNode.Name}) must be strictly adjacent to Witch ClassStart ({startNode.Id})");

        // Live-measured PoE2 1920x1080 ground-truth calibration regression check (2026-12-21):
        // UiRoot[25].2 Pos=(-10073.617,-13541.457), Pivot=(18557.875,18575.045), Zoom=0.160, EffScale=0.108
        // -> Spell Damage (id=4739, world=(-138.1,-1694.0)) landed dead-center at client (901, 361) on live client!
        var liveCalVp = new Poe2Live.PassiveTreeViewportInfo(
            true, -10073.617f, -13541.457f, 0.160f, 37115.75f, 37150.09f, "",
            PivotX: 18557.875f, PivotY: 18575.045f, EffectiveScale: 0.108f);
        var spellDmgNode = tree.Nodes["4739"];
        var liveProj = POE2Radar.Core.PassiveTree.PassiveTreeViewportController.ProjectNodeToClient(
            spellDmgNode, tree.Constants, liveCalVp, 1920, 1080);
        Assert(Math.Abs(liveProj.ClientX - 901) <= 1 && Math.Abs(liveProj.ClientY - 361) <= 1 && liveProj.InSafeZone,
            $"Part 1c2: Live-measured Pivot projection for Spell Damage must hit (901,361) +/-1px, got ({liveProj.ClientX},{liveProj.ClientY}) safe={liveProj.InSafeZone}");

        // Live-measured UiRoot[25].2 viewport state: off-center pan so hop node starts outside safe zone
        var offCenterVp = new Poe2Live.PassiveTreeViewportInfo(
            true, -14712.506f, -18171.086f, 0.160f, 37115.75f, 37150.09f, "",
            PivotX: 18557.875f, PivotY: 18575.045f, EffectiveScale: 0.108f);
        var projOff = POE2Radar.Core.PassiveTree.PassiveTreeViewportController.ProjectNodeToClient(
            plan.NextNode, tree.Constants, offCenterVp, 1920, 1080);
        Assert(!projOff.InSafeZone, $"Part 1d: Heavily panned node must be outside safe zone, got ({projOff.ClientX},{projOff.ClientY})");
        var drag = POE2Radar.Core.PassiveTree.PassiveTreeViewportController.ComputePanDragStep(projOff, 1920, 1080);
        Assert(drag.NeedsPan && drag.EndClientX > drag.StartClientX && drag.EndClientY > drag.StartClientY,
            $"Part 1e: Off-top-left node must pan canvas down-right (start=({drag.StartClientX},{drag.StartClientY}), end=({drag.EndClientX},{drag.EndClientY}))");

        // Two-point Fiducial Registration exact affine recovery
        var cal = POE2Radar.Core.PassiveTree.PassiveTreeViewportController.SolveTwoPointFiducial(
            0.0, -1490.6, 1422.0, 800.0,
            -3114.6, -2353.2, 923.664, 661.984);
        Assert(cal.HasOverride && Math.Abs(cal.ScaleX - 0.16) < 0.002 && Math.Abs(cal.ScaleY - 0.16) < 0.002,
            $"Part 1f: Two-point Fiducial registration must recover exact zoom scale 0.16, got ({cal.ScaleX:F4},{cal.ScaleY:F4})");

        var (strOx, strOy) = POE2Radar.Core.PassiveTree.PassiveTreeViewportController.ComputeAttributeChoiceOffset("Strength", 0.16f, 1080);
        var (dexOx, dexOy) = POE2Radar.Core.PassiveTree.PassiveTreeViewportController.ComputeAttributeChoiceOffset("Dexterity", 0.16f, 1080);
        var (intOx, intOy) = POE2Radar.Core.PassiveTree.PassiveTreeViewportController.ComputeAttributeChoiceOffset("Intelligence", 0.16f, 1080);
        Assert(strOx < 0 && dexOx > 0 && intOy < 0,
            $"Part 1g: AttributeChoice radial offsets must separate Str({strOx},{strOy}), Dex({dexOx},{dexOy}), Int({intOx},{intOy})");

        // =========================================================================
        // Part 2: Closed-Loop Happy Path (Pan -> Tooltip Match -> Click -> Unconfirmed +1 -> Apply -> Close)
        // =========================================================================
        var tmpDir = CreateTempDir();
        try
        {
            var storage = new ScriptStorage(tmpDir);
            var vClock = new VirtualClock(new DateTime(2026, 12, 21, 22, 30, 0, DateTimeKind.Utc));
            var treeOpen = false;
            var unspent = 2; // Test 2-point live-PoE2-faithful decrement (2->1->0 as unconfirmed 0->1->2)
            var unconfirmed = 0;
            var panX = -14712.506f; // intentionally off-top-left (actual live PoE2 pan!) so Pan-to-Center runs!
            var panY = -18171.086f;
            var mouseDownAt = (-1, -1);
            var lastMouse = (0, 0);
            var applyClicked = false;
            var tooltipOverride = (string?)null;
            var simAllocated = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { startNode.Id };

            var pendingAttrNode = (POE2Radar.Core.PassiveTree.TreeNode?)null;
            var pendingAttrClickPos = (0, 0);

            POE2Radar.Core.PassiveTree.TreeNode? FindAllocatableNodeAtClientPos(int x, int y)
            {
                var vpNow = new Poe2Live.PassiveTreeViewportInfo(
                    true, panX, panY, 0.16f, 37115.75f, 37150.09f, "",
                    PivotX: 18557.875f, PivotY: 18575.045f, EffectiveScale: 0.108f);
                POE2Radar.Core.PassiveTree.TreeNode? best = null;
                double bestDistSq = 18.0 * 18.0;
                foreach (var aid in simAllocated)
                {
                    if (!tree.Nodes.TryGetValue(aid, out var an)) continue;
                    foreach (var nid in an.NeighborIds)
                    {
                        if (simAllocated.Contains(nid) || !tree.Nodes.TryGetValue(nid, out var fn)) continue;
                        if (fn.IsAscendancyNode || fn.IsClassStart) continue;
                        var p = POE2Radar.Core.PassiveTree.PassiveTreeViewportController.ProjectNodeToClient(
                            fn, tree.Constants, vpNow, 1920, 1080);
                        var dx = x - p.ClientX;
                        var dy = y - p.ClientY;
                        var dSq = dx * dx + dy * dy;
                        if (dSq <= bestDistSq)
                        {
                            bestDistSq = dSq;
                            best = fn;
                        }
                    }
                }
                return best;
            }

            var applyBtnNode = new Poe2Live.UiNode(0x9999, "確認", 1235f, 1373f, 57f, 40f, true, 3);
            var mockInput = new T77PassiveCanvasMockInput(
                onTap: vk =>
                {
                    if (vk == 0x50) treeOpen = !treeOpen; // 'P'
                    else if (vk == 0x1B)
                    {
                        treeOpen = false;
                        pendingAttrNode = null;
                        unspent += unconfirmed;
                        unconfirmed = 0;
                    }
                },
                onMouseMove: (x, y) => lastMouse = (x, y),
                onMouseDown: btn => { if (btn == MouseButton.Left) mouseDownAt = lastMouse; },
                onMouseUp: btn =>
                {
                    if (btn == MouseButton.Left && mouseDownAt.Item1 >= 0)
                    {
                        var dxPx = lastMouse.Item1 - mouseDownAt.Item1;
                        var dyPx = lastMouse.Item2 - mouseDownAt.Item2;
                        if (Math.Abs(dxPx) + Math.Abs(dyPx) > 10)
                        {
                            // Convert client pixel drag delta back into unscaled tree pan units (effScale = 0.108)
                            panX += dxPx / 0.108f;
                            panY += dyPx / 0.108f;
                        }
                        mouseDownAt = (-1, -1);
                    }
                },
                onMouseClick: (x, y, btn) =>
                {
                    lastMouse = (x, y);
                    if (!treeOpen || btn != MouseButton.Left) return;
                    // Handle PoE2 radial AttributeChoice secondary click when popup is open
                    if (pendingAttrNode is not null)
                    {
                        var adx = x - pendingAttrClickPos.Item1;
                        var ady = y - pendingAttrClickPos.Item2;
                        var dAttr = Math.Sqrt(adx * adx + ady * ady);
                        if (dAttr >= 14.0 && dAttr <= 64.0 && unspent > 0)
                        {
                            simAllocated.Add(pendingAttrNode.Id);
                            unspent--;
                            unconfirmed++;
                        }
                        pendingAttrNode = null;
                        return;
                    }
                    // Check Retained-Mode Apply button rect ("確認" @ 1235,1373 -> client 853,940)
                    var applyX = (int)Math.Round((applyBtnNode.X + applyBtnNode.Width * 0.5) * 0.675);
                    var applyY = (int)Math.Round((applyBtnNode.Y + applyBtnNode.Height * 0.5) * 0.675);
                    if (Math.Abs(x - applyX) <= 80 && Math.Abs(y - applyY) <= 30 && unconfirmed > 0)
                    {
                        applyClicked = true;
                        unconfirmed = 0;
                        return;
                    }
                    // Live PoE2 immediately decrements UnspentPassivePoints as each draft node is clicked!
                    if (unspent > 0 && FindAllocatableNodeAtClientPos(x, y) is { } hitNode)
                    {
                        if (hitNode.IsGenericAttribute || hitNode.Kind == POE2Radar.Core.PassiveTree.TreeNodeKind.AttributeChoice)
                        {
                            pendingAttrNode = hitNode;
                            pendingAttrClickPos = (x, y);
                        }
                        else
                        {
                            simAllocated.Add(hitNode.Id);
                            unspent--;
                            unconfirmed++;
                        }
                    }
                });

            ScriptGameSnapshot MakeSnap()
            {
                var vpRaw = new Poe2Live.PassiveTreeViewportInfo(
                    true, panX, panY, 0.16f, 37115.75f, 37150.09f, "",
                    PivotX: 18557.875f, PivotY: 18575.045f, EffectiveScale: 0.108f);
                var hoveredNode = treeOpen ? FindAllocatableNodeAtClientPos(lastMouse.Item1, lastMouse.Item2) : null;
                var hoverTitle = tooltipOverride ?? (hoveredNode is not null
                    ? (string.IsNullOrWhiteSpace(hoveredNode.NameZh) ? hoveredNode.Name : hoveredNode.NameZh)
                    : "");
                var vp = vpRaw with { HoveredTooltipTitle = hoverTitle };
                return new ScriptGameSnapshot(
                    InGame: true, IsFocused: true, AreaCode: "G1_town", AreaLevel: 2, AreaHash: 0x7701, MapVisible: false,
                    PlayerGrid: new NumVec2(50f, 50f), PlayerWorld: default, PlayerName: "WitchT77", PlayerLevel: 2,
                    Vitals: new Poe2Live.Vitals(100, 100, 60, 60, 0, 0),
                    Entities: Array.Empty<Poe2Live.EntityDot>(), Landmarks: Array.Empty<Poe2Live.Landmark>(),
                    Terrain: null, ExploredCount: 10, IsCellExplored: static (_, _) => true,
                    CameraMatrix: null, WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080,
                    ProgressionUi: new Poe2Live.ProgressionUiInfo(
                        HasUnspentPassiveIndicator: unspent > 0 || unconfirmed > 0,
                        IsPassiveTreeOpen: treeOpen,
                        UnspentPassivePoints: unspent,
                        UnconfirmedPassiveChanges: unconfirmed,
                        IsSkillsPanelOpen: false,
                        IsGemCutPanelOpen: false,
                        PassiveApplyButton: treeOpen && unconfirmed > 0 ? applyBtnNode : null,
                        PassiveHudButton: null,
                        CanvasHeight: 1600f,
                        PassiveViewport: vp));
            }

            var t77Logs = new List<string>();
            var rt = new T73DynamicRuntime(MakeSnap, mockInput, vClock);
            var api = new ScriptHostApi(rt, storage, msg => t77Logs.Add(msg), _ => { }, dryRun: false, CancellationToken.None);
            api.Build.setProfile("witch_minion_leveling");

            var allocRes = api.Mission.checkAndAllocatePassives();
            var reason = allocRes?.GetType().GetProperty("reason")?.GetValue(allocRes)?.ToString();
            var hadUnspent = allocRes?.GetType().GetProperty("hadUnspent")?.GetValue(allocRes) is true;
            var allocCnt = Convert.ToInt32(allocRes?.GetType().GetProperty("allocatedCount")?.GetValue(allocRes) ?? 0);
            Assert(reason == "allocated_and_applied" && hadUnspent && allocCnt == 2 && applyClicked && unspent == 0 && unconfirmed == 0 && !treeOpen,
                $"Part 2: CheckAndAllocatePassives must allocate ALL 2 points with live Unspent decrement, Apply, and close tree (reason={reason}, hadUnspent={hadUnspent}, cnt={allocCnt}, apply={applyClicked}, unspent={unspent}, unconf={unconfirmed}, open={treeOpen}, logs={string.Join(" | ", t77Logs)})");

            // Part 2b: When 0 unspent points exist, CheckAndAllocatePassives must succeed cleanly without opening tree
            var zeroRes = api.Mission.checkAndAllocatePassives();
            var zeroOk = zeroRes?.GetType().GetProperty("ok")?.GetValue(zeroRes) is true;
            var zeroHad = zeroRes?.GetType().GetProperty("hadUnspent")?.GetValue(zeroRes) is true;
            var zeroReason = zeroRes?.GetType().GetProperty("reason")?.GetValue(zeroRes)?.ToString();
            Assert(zeroOk && !zeroHad && zeroReason == "no_unspent_points" && !treeOpen,
                $"Part 2b: CheckAndAllocatePassives with 0 points must return ok=true, hadUnspent=false without opening tree (ok={zeroOk}, had={zeroHad}, reason={zeroReason}, open={treeOpen})");

            // =========================================================================
            // Part 3: Safety Rollback Path (wrong hovered tooltip must NEVER click Apply; MissionApi must not infinite-loop)
            // =========================================================================
            unspent = 1;
            unconfirmed = 0;
            applyClicked = false;
            tooltipOverride = "Wrong Unrelated Keystone";
            var rollbackRes = api.Build.autoAllocatePassives();
            var rbReason = rollbackRes?.GetType().GetProperty("reason")?.GetValue(rollbackRes)?.ToString();
            Assert(!applyClicked && unspent == 1 && !treeOpen && rbReason == "closed_loop_rolled_back",
                $"Part 3a: Tooltip mismatch must abort & close without clicking Apply (reason={rbReason}, apply={applyClicked}, unspent={unspent}, open={treeOpen})");

            // MissionApi.run with Passives step must NOT infinite-loop when unspent points remain unresolved
            var mRes = api.Mission.run(new object[]
            {
                new Dictionary<string, object?> { ["zone"] = "G1_town", ["action"] = "Passives" },
            }, new Dictionary<string, object?> { ["maxPasses"] = 10, ["autoPassivesInTown"] = true });
            var executed = Convert.ToInt32(mRes?.GetType().GetProperty("executed")?.GetValue(mRes) ?? 99);
            Assert(executed <= 1,
                $"Part 3b: MissionApi Passives step must run at most once per (zone,level,unspent) state, executed={executed}");
        }
        finally
        {
            try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, recursive: true); } catch { }
        }
    }

    /// <summary>
    /// Test 78: Verifies the full combat-preparation pipeline end-to-end:
    /// 1) Bilingual gem classification (EN / Traditional ZH / Simplified ZH) for Uncut &amp; Cut Skill/Support/Spirit gems.
    /// 2) Pure CombatPrepPlanner rules: duplicate skill guard, support Str/Dex/Int capacity guard, Spirit >= 20 guard, never touching LMB.
    /// 3) Full closed-loop mocked MissionApi.prepareCombat(): uncut gem engraving -> cut skill equip -> support socketing
    ///    -> unused Spirit '+' minion allocation -> skill bar binding (Q/W/E) -> live combat rotation sync -> idempotent 2nd pass!
    /// </summary>
    private static void Test78_CombatPrepGemsSupportsSpiritAndSkillBarBinding()
    {
        // =========================================================================
        // Part 1: Bilingual Gem Parsing (EN / Traditional ZH / Simplified ZH)
        // =========================================================================
        const string uncutSkillZhTw = """
            物品種類: 未切割技能寶石
            稀有度: 通貨
            未切割技能寶石
            --------
            等級: 3
            """;
        const string uncutSupportZhCn = """
            物品类别: 未铭刻辅助宝石
            稀有度: 宝石
            未铭刻辅助宝石
            --------
            等级: 1
            """;
        const string uncutSpiritEn = """
            Item Class: Uncut Spirit Gems
            Rarity: Currency
            Uncut Spirit Gem
            --------
            Level: 4
            """;
        const string cutUnearthZhTw = """
            物品種類: 技能寶石
            稀有度: 寶石
            屍術矢
            --------
            等級: 1
            插槽: G G
            """;
        const string cutContagionZhTw = """
            物品種類: 技能寶石
            稀有度: 寶石
            瘟疫
            --------
            等級: 1
            插槽: G G
            """;
        const string cutSwiftAfflictionZhTw = """
            物品種類: 輔助寶石
            稀有度: 寶石
            極速苦痛 I
            --------
            智慧輔助
            """;
        const string cutMeatShieldZhTw = """
            物品種類: 輔助寶石
            稀有度: 寶石
            肉盾
            --------
            力量輔助
            """;

        var pUncutSkill = Poe2ItemTextParser.Parse(uncutSkillZhTw);
        var pUncutSup = Poe2ItemTextParser.Parse(uncutSupportZhCn);
        var pUncutSpirit = Poe2ItemTextParser.Parse(uncutSpiritEn);
        var pCutUnearth = Poe2ItemTextParser.Parse(cutUnearthZhTw);
        var pCutSwift = Poe2ItemTextParser.Parse(cutSwiftAfflictionZhTw);
        var pCutMeat = Poe2ItemTextParser.Parse(cutMeatShieldZhTw);

        Assert(pUncutSkill is { Category: Poe2ItemCategory.Gem, GemKind: Poe2GemKind.UncutSkill, GemLevel: 3, IsUncutGem: true, IsProtectedFromSale: true },
            $"Part 1a: Traditional ZH Uncut Skill Gem parse failed: {pUncutSkill}");
        Assert(pUncutSup is { Category: Poe2ItemCategory.Gem, GemKind: Poe2GemKind.UncutSupport, IsUncutGem: true },
            $"Part 1b: Simplified ZH Uncut Support Gem parse failed: {pUncutSup}");
        Assert(pUncutSpirit is { Category: Poe2ItemCategory.Gem, GemKind: Poe2GemKind.UncutSpirit, GemLevel: 4, IsUncutGem: true },
            $"Part 1c: EN Uncut Spirit Gem parse failed: {pUncutSpirit}");
        Assert(pCutUnearth is { Category: Poe2ItemCategory.Gem, GemKind: Poe2GemKind.CutSkill, IsCutGem: true, Name: "屍術矢" },
            $"Part 1d: Live-format Traditional ZH Cut Skill Gem parse failed: {pCutUnearth}");
        Assert(pCutSwift is { Category: Poe2ItemCategory.Gem, GemKind: Poe2GemKind.CutSupport, GemRequiredInt: > 0 },
            $"Part 1e: Cut Int Support Gem parse failed: {pCutSwift}");
        Assert(pCutMeat is { Category: Poe2ItemCategory.Gem, GemKind: Poe2GemKind.CutSupport, GemRequiredStr: > 0 },
            $"Part 1f: Cut Str Support Gem parse failed: {pCutMeat}");

        // =========================================================================
        // Part 2: Pure CombatPrepPlanner Guards (duplicate, support cap, Spirit, LMB)
        // =========================================================================
        var reg = new BuildProfileRegistry(Path.Combine(Path.GetTempPath(), $"poe2_t78_reg_{Guid.NewGuid():N}"), loadEmbedded: true);
        var witchProfile = reg.GetProfile("witch_minion_leveling")!;
        var stageEd = witchProfile.Stages.First(s => s.Id == "witch_act1_ed_contagion");

        var baseSkillsPanel = new Poe2Live.SkillsPanelUiInfo(
            IsOpen: true, SpiritAvailable: 10, SpiritMax: 100,
            SupportCapStrUsed: 1, SupportCapStrMax: 1,
            SupportCapDexUsed: 0, SupportCapDexMax: 1,
            SupportCapIntUsed: 0, SupportCapIntMax: 7,
            Rows:
            [
                new(9, "混沌弩箭", 1, "", true, false, 0, null, null, new(122, 111, 98, 98),
                    [new(0, new(273, 124, 72, 72), false)]),
                new(73, "骷髏戰士", 2, "", true, true, 2, new(754, 273, 24, 24), new(692, 273, 24, 24), new(122, 331, 98, 98),
                    [new(0, new(273, 344, 72, 72), false)]),
                new(137, "骷髏狙擊手", 1, "號令：毒氣箭矢", false, true, 1, new(754, 493, 24, 24), new(692, 493, 24, 24), new(122, 619, 98, 98),
                    [new(0, new(273, 632, 72, 72), false)]),
                new(138, "屍術矢", 1, "", false, false, 0, null, null, new(122, 839, 98, 98),
                    [new(0, new(273, 852, 72, 72), false)]),
            ],
            EmptySkillGemSlots: [new(122, 1059, 98, 98)],
            CanvasHeight: 1600f);

        // Duplicate 屍術矢 in bag MUST NOT be re-equipped!
        var dupEquipPlan = CombatPrepPlanner.PlanCutSkillEquipping(witchProfile, stageEd, baseSkillsPanel,
            [new(0, 1200, 600, pCutUnearth!)]);
        Assert(dupEquipPlan.Count == 0,
            $"Part 2a: Duplicate CutSkill 屍術矢 must NOT be planned for equipping when already present in G (count={dupEquipPlan.Count})");

        // Str support capacity is full (1/1) -> Meat Shield skipped; Int support (0/7) -> Swift Affliction planned!
        var capSupPlan = CombatPrepPlanner.PlanSupportSocketing(witchProfile, stageEd, baseSkillsPanel,
            [new(0, 1200, 600, pCutMeat!), new(1, 1260, 600, pCutSwift!)]);
        Assert(capSupPlan.Count == 1 && capSupPlan[0].BagIndex == 1,
            $"Part 2b: Str cap full (1/1) must skip Meat Shield and socket Int Swift Affliction (count={capSupPlan.Count})");

        // Spirit 10/100 (<20) -> 0 spirit clicks; Spirit 60/100 -> plans 骷髏戰士 first then 骷髏狙擊手!
        Assert(CombatPrepPlanner.PlanSpiritAllocation(witchProfile, stageEd, baseSkillsPanel).Count == 0,
            "Part 2c: SpiritAvailable=10 (<20) must NOT plan any minion '+' clicks");
        var spiritPlan60 = CombatPrepPlanner.PlanSpiritAllocation(witchProfile, stageEd, baseSkillsPanel with { SpiritAvailable = 60 });
        Assert(spiritPlan60.Count == 2 && spiritPlan60[0].SkillTitle == "骷髏戰士" && spiritPlan60[1].SkillTitle == "骷髏狙擊手",
            $"Part 2d: SpiritAvailable=60 must order 骷髏戰士 -> 骷髏狙擊手 per stage SpiritOrderDefault (got {string.Join(",", spiritPlan60.Select(x => x.SkillTitle))})");

        // =========================================================================
        // Part 3: Full Closed-Loop Mocked MissionApi.prepareCombat() + Idempotency
        // =========================================================================
        var tmpDir = Path.Combine(Path.GetTempPath(), $"poe2_t78_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            var storage = new ScriptStorage(tmpDir);
            var vClock = new VirtualClock(new DateTime(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc));

            var invOpen = false;
            var skillsOpen = false;
            var gemCutOpen = false;
            var gemCardSelected = false;
            var pickerOpen = false;
            string pickerTargetKey = "";
            var ctrlDown = false;
            var hoverX = 0;
            var hoverY = 0;
            int? cursorHeldBag = null;

            // Mutable game state mutated ONLY by valid mock UI interactions
            string? bag0Text = uncutSkillZhTw;
            string? bag1Text = cutSwiftAfflictionZhTw;
            var contagionEquipped = false;
            var contagionSupportOccupied = false;
            var warriorCount = 2;
            var spiritAvail = 60;
            var barIcons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["LMB"] = "Art/2DArt/SkillIcons/MoveOnly.dds",
                ["MMB"] = "",
                ["RMB"] = "Art/2DArt/SkillIcons/ChaosBoltWeaponSkill.dds",
                ["Q"] = "",
                ["W"] = "",
                ["E"] = "",
                ["R"] = "",
                ["T"] = "",
            };

            // Window 1600x1600 virtual 1:1 scale (WindowWidth=2844, WindowHeight=1600, WindowX=0, WindowY=0)
            var slotRects = new Dictionary<string, Poe2Live.UiRect>(StringComparer.OrdinalIgnoreCase)
            {
                ["LMB"] = new(2123, 1414, 64, 64),
                ["MMB"] = new(2195, 1414, 64, 64),
                ["RMB"] = new(2267, 1414, 64, 64),
                ["Q"] = new(2123, 1490, 64, 64),
                ["W"] = new(2195, 1490, 64, 64),
                ["E"] = new(2267, 1490, 64, 64),
                ["R"] = new(2339, 1490, 64, 64),
                ["T"] = new(2411, 1490, 64, 64),
            };
            var pickerTilesDef = new (string Sec, Poe2Live.UiRect Rect, string Icon)[]
            {
                ("寶石技能", new(2100, 1200, 80, 80), "Art/2DArt/SkillIcons/Contagion.dds"),
                ("寶石技能", new(2190, 1200, 80, 80), "Art/2DArt/SkillIcons/WitchUnearth.dds"),
                ("寶石技能", new(2280, 1200, 80, 80), "Art/2DArt/SkillIcons/WitchArcherSkeleton.dds"),
            };
            var contagionCardRect = new Poe2Live.UiRect(980, 300, 236, 156);
            var engraveBtnRect = new Poe2Live.UiRect(1300, 1360, 180, 64);
            var emptySkillSlotRect = new Poe2Live.UiRect(122, 1059, 98, 98);
            var contagionSupSockRect = new Poe2Live.UiRect(273, 1072, 72, 72);
            var warriorPlusRect = new Poe2Live.UiRect(754, 273, 24, 24);

            static bool Hit(Poe2Live.UiRect r, int x, int y) =>
                x >= r.AbsX - 6 && x <= r.AbsX + r.Width + 6 && y >= r.AbsY - 6 && y <= r.AbsY + r.Height + 6;

            T73DynamicRuntime? rt = null;
            var mockInput = new T77PassiveCanvasMockInput(
                onTap: vk =>
                {
                    if (vk == 0x49) invOpen = !invOpen;
                    else if (vk == 0x47) skillsOpen = !skillsOpen;
                    else if (vk == 0x1B) { invOpen = false; skillsOpen = false; gemCutOpen = false; pickerOpen = false; }
                    else if (vk == 0x43 && ctrlDown && rt is not null)
                    {
                        if (invOpen && hoverX >= 1880 && hoverX <= 1965 && hoverY >= 880 && hoverY <= 970)
                            rt.ClipboardText = bag0Text;
                        else if (invOpen && hoverX >= 1970 && hoverX <= 2055 && hoverY >= 880 && hoverY <= 970)
                            rt.ClipboardText = bag1Text;
                        else
                            rt.ClipboardText = null;
                    }
                },
                onMouseMove: (x, y) => { hoverX = x; hoverY = y; },
                onMouseDown: _ => { }, onMouseUp: _ => { },
                onMouseClick: (x, y, btn) =>
                {
                    if (btn == MouseButton.Right && invOpen && x >= 1880 && x <= 1965 && y >= 880 && y <= 970 && bag0Text == uncutSkillZhTw)
                    {
                        gemCutOpen = true;
                        gemCardSelected = false;
                        return;
                    }
                    if (btn != MouseButton.Left) return;

                    if (gemCutOpen)
                    {
                        if (Hit(contagionCardRect, x, y)) { gemCardSelected = true; return; }
                        if (gemCardSelected && Hit(engraveBtnRect, x, y))
                        {
                            gemCutOpen = false;
                            bag0Text = cutContagionZhTw;
                            return;
                        }
                    }

                    if (invOpen && skillsOpen)
                    {
                        // Bag cell pick up / return
                        if (x >= 1880 && x <= 1965 && y >= 880 && y <= 970 && bag0Text is not null)
                        {
                            cursorHeldBag = cursorHeldBag == 0 ? null : 0;
                            return;
                        }
                        if (x >= 1970 && x <= 2055 && y >= 880 && y <= 970 && bag1Text is not null)
                        {
                            cursorHeldBag = cursorHeldBag == 1 ? null : 1;
                            return;
                        }
                        if (cursorHeldBag == 0 && Hit(emptySkillSlotRect, x, y))
                        {
                            contagionEquipped = true;
                            bag0Text = null;
                            cursorHeldBag = null;
                            return;
                        }
                        if (cursorHeldBag == 1 && contagionEquipped && Hit(contagionSupSockRect, x, y))
                        {
                            contagionSupportOccupied = true;
                            bag1Text = null;
                            cursorHeldBag = null;
                            return;
                        }
                    }

                    if (skillsOpen && Hit(warriorPlusRect, x, y))
                    {
                        if (spiritAvail >= 30)
                        {
                            spiritAvail -= 30;
                            warriorCount++;
                        }
                        return;
                    }

                    if (pickerOpen)
                    {
                        foreach (var tile in pickerTilesDef)
                        {
                            if (Hit(tile.Rect, x, y))
                            {
                                barIcons[pickerTargetKey] = tile.Icon;
                                pickerOpen = false;
                                return;
                            }
                        }
                    }

                    foreach (var (k, r) in slotRects)
                    {
                        if (Hit(r, x, y))
                        {
                            pickerOpen = true;
                            pickerTargetKey = k;
                            return;
                        }
                    }
                },
                onKeyDown: vk => { if (vk == 0xA2) ctrlDown = true; },
                onKeyUp: vk => { if (vk == 0xA2) ctrlDown = false; });

            ScriptGameSnapshot MakePrepSnap()
            {
                var bagItems = new List<Poe2Live.InventorySlotItem>();
                if (bag0Text is not null)
                    bagItems.Add(new(0x7801, 0, 0, 1, 1, 1884f, 886f, 78f, 78f, ""));
                if (bag1Text is not null)
                    bagItems.Add(new(0x7802, 1, 0, 1, 1, 1972f, 886f, 78f, 78f, ""));

                var rows = new List<Poe2Live.SkillPanelRowInfo>
                {
                    new(9, "混沌弩箭", 1, "", true, false, 0, null, null, new(122, 111, 98, 98),
                        [new(0, new(273, 124, 72, 72), false)]),
                    new(73, "骷髏戰士", 2, "", true, true, warriorCount, warriorPlusRect, new(692, 273, 24, 24), new(122, 331, 98, 98),
                        [new(0, new(273, 344, 72, 72), false)]),
                    new(137, "骷髏狙擊手", 1, "號令：毒氣箭矢", false, true, 1, new(754, 493, 24, 24), new(692, 493, 24, 24), new(122, 619, 98, 98),
                        [new(0, new(273, 632, 72, 72), false)]),
                    new(138, "屍術矢", 1, "", false, false, 0, null, null, new(122, 839, 98, 98),
                        [new(0, new(273, 852, 72, 72), false)]),
                };
                if (contagionEquipped)
                {
                    rows.Add(new(139, "瘟疫", 1, "", false, false, 0, null, null, emptySkillSlotRect,
                        [new(0, contagionSupSockRect, contagionSupportOccupied)]));
                }

                var skPanel = new Poe2Live.SkillsPanelUiInfo(
                    IsOpen: skillsOpen, SpiritAvailable: spiritAvail, SpiritMax: 100,
                    SupportCapStrUsed: 0, SupportCapStrMax: 1,
                    SupportCapDexUsed: 0, SupportCapDexMax: 1,
                    SupportCapIntUsed: contagionSupportOccupied ? 1 : 0, SupportCapIntMax: 7,
                    Rows: rows,
                    EmptySkillGemSlots: contagionEquipped ? Array.Empty<Poe2Live.UiRect>() : [emptySkillSlotRect],
                    CanvasHeight: 1600f);

                var slots = slotRects.Select((kv, idx) =>
                    new Poe2Live.SkillBarSlotInfo(idx, kv.Key, kv.Value, barIcons[kv.Key], !string.IsNullOrEmpty(barIcons[kv.Key]))).ToList();
                var pTiles = pickerOpen
                    ? pickerTilesDef.Select(t => new Poe2Live.SkillPickerTileInfo(t.Sec, t.Rect, t.Icon,
                        barIcons.Values.Any(v => v.Equals(t.Icon, StringComparison.OrdinalIgnoreCase)))).ToList()
                    : new List<Poe2Live.SkillPickerTileInfo>();
                var skillBar = new Poe2Live.SkillBarUiInfo(slots, pickerOpen, pTiles, 1600f);

                var gemCut = gemCutOpen
                    ? new Poe2Live.GemCuttingUiInfo(
                        IsOpen: true, PanelIndex: 57, PanelKind: "Skill",
                        SearchBoxRect: new(1270, 1379, 328, 49),
                        AllGemsTabRect: new(1025, 1188, 120, 40),
                        AllValidTabRect: null,
                        EngraveButtonRect: gemCardSelected ? engraveBtnRect : null,
                        Cards: [new(1, "瘟疫", contagionCardRect, gemCardSelected, false)],
                        CanvasHeight: 1600f)
                    : Poe2Live.GemCuttingUiInfo.Empty;

                return new ScriptGameSnapshot(
                    InGame: true, IsFocused: true, AreaCode: "G1_town", AreaLevel: 1, AreaHash: 7801,
                    MapVisible: false, PlayerGrid: new NumVec2(40f, 40f), PlayerWorld: default,
                    PlayerName: "WitchPrepTest", PlayerLevel: 5,
                    Vitals: new Poe2Live.Vitals(100, 100, 100, 100, 20, 20),
                    Entities: Array.Empty<Poe2Live.EntityDot>(),
                    Landmarks: Array.Empty<Poe2Live.Landmark>(),
                    Terrain: null, ExploredCount: 0, IsCellExplored: (_, _) => false,
                    CameraMatrix: null, WindowX: 0, WindowY: 0, WindowWidth: 2844, WindowHeight: 1600,
                    ProgressionUi: new Poe2Live.ProgressionUiInfo(
                        false, false, 0, 0, skillsOpen, gemCutOpen, null, null, 1600f, null, skPanel, skillBar, gemCut),
                    InventoryUi: new Poe2Live.InventoryUiInfo(
                        invOpen, false, 500, 1884f, 886f, 936f, 390f,
                        invOpen ? bagItems : Array.Empty<Poe2Live.InventorySlotItem>(),
                        bagItems.Count, 60, 1600f));
            }

            rt = new T73DynamicRuntime(MakePrepSnap, mockInput, vClock);
            var api = new ScriptHostApi(rt, storage, _ => { }, _ => { }, dryRun: false, CancellationToken.None);
            api.Build.setProfile("witch_minion_leveling");
            // Simulate a ManualOverride strategy profile (like witch_minion_safe in live config) to verify
            // live skill bar sync updates active Rotation keys while preserving manual safe positioning range!
            api.Combat.useStrategy("witch_minion_safe");

            var prepRes = api.Mission.prepareCombat(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["allocatePassives"] = false,
            });
            var ok1 = prepRes.GetType().GetProperty("ok")?.GetValue(prepRes) is true;
            var engraved1 = Convert.ToInt32(prepRes.GetType().GetProperty("gemsEngraved")?.GetValue(prepRes) ?? 0);
            var equipped1 = Convert.ToInt32(prepRes.GetType().GetProperty("skillsEquipped")?.GetValue(prepRes) ?? 0);
            var supported1 = Convert.ToInt32(prepRes.GetType().GetProperty("supportsSocketed")?.GetValue(prepRes) ?? 0);
            var spirit1 = Convert.ToInt32(prepRes.GetType().GetProperty("spiritAllocated")?.GetValue(prepRes) ?? 0);
            var bound1 = Convert.ToInt32(prepRes.GetType().GetProperty("skillsBound")?.GetValue(prepRes) ?? 0);

            Assert(ok1 && engraved1 == 1 && equipped1 == 1 && supported1 == 1 && spirit1 == 2 && bound1 == 3,
                $"Part 3a: prepareCombat must engrave 1 uncut gem ({engraved1}), equip 1 cut skill ({equipped1}), socket 1 support ({supported1}), allocate 2 spirit minions ({spirit1}), and bind 3 bar skills ({bound1})");
            Assert(contagionEquipped && contagionSupportOccupied && warriorCount == 4 && spiritAvail == 0,
                $"Part 3b: Real state must reflect Contagion equipped+supported, Warriors=4 ({warriorCount}), Spirit=0 ({spiritAvail})");
            Assert(barIcons["LMB"].Contains("MoveOnly") && barIcons["RMB"].Contains("ChaosBolt")
                   && !string.IsNullOrEmpty(barIcons["Q"]) && !string.IsNullOrEmpty(barIcons["W"]) && !string.IsNullOrEmpty(barIcons["E"]),
                $"Part 3c: LMB MoveOnly and RMB ChaosBolt must stay intact while Q/W/E are bound (Q={barIcons["Q"]}, W={barIcons["W"]}, E={barIcons["E"]})");
            Assert(!invOpen && !skillsOpen && !gemCutOpen && !pickerOpen,
                "Part 3d: All UI panels (I, G, GemCut, skills_list) must be cleanly closed after prepareCombat");

            // Verify combat.getProfile() now has live bound keys RMB/Q/W/E while preserving witch_minion_safe positioning range!
            var liveCombatProf = api.Combat.getProfile();
            var liveMinRange = Convert.ToSingle(liveCombatProf.GetType().GetProperty("preferredMinRange")?.GetValue(liveCombatProf) ?? 0f);
            var liveRotObj = liveCombatProf.GetType().GetProperty("rotation")?.GetValue(liveCombatProf) as IEnumerable<object>;
            var liveKeys = liveRotObj?.Select(r => r.GetType().GetProperty("key")?.GetValue(r)?.ToString() ?? "").ToArray() ?? Array.Empty<string>();
            Assert(liveMinRange >= 25f && liveKeys.Contains("RMB") && liveKeys.Contains("Q") && liveKeys.Contains("W") && liveKeys.Contains("E") && !liveKeys.Contains("R"),
                $"Part 3d2: ManualOverride witch_minion_safe must keep safe minRange ({liveMinRange}) while syncing Rotation to live bound keys (got {string.Join(",", liveKeys)})");

            // Verify newly bound skill added to bar later (e.g. FlameWall on R) is auto-synced into combat rotation on next RunMission / Sync!
            barIcons["R"] = "Art/2DArt/SkillIcons/FlameWall.dds";
            var syncedNew = api.Build.SyncLiveSkillBarRotationIfChanged();
            var profAfterNew = api.Combat.getProfile();
            var rotAfterNew = profAfterNew.GetType().GetProperty("rotation")?.GetValue(profAfterNew) as IEnumerable<object>;
            var keysAfterNew = rotAfterNew?.Select(r => r.GetType().GetProperty("key")?.GetValue(r)?.ToString() ?? "").ToArray() ?? Array.Empty<string>();
            Assert(syncedNew && keysAfterNew.Contains("R") && keysAfterNew.Contains("Q") && keysAfterNew.Contains("W") && keysAfterNew.Contains("E"),
                $"Part 3d3: Newly bound skill FlameWall on R must auto-sync into live combat rotation (synced={syncedNew}, keys={string.Join(",", keysAfterNew)})");
            barIcons["R"] = "";

            // Idempotency check: second call converges with zero extra actions!
            var prepRes2 = api.Mission.prepareCombat(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["allocatePassives"] = false,
            });
            var engraved2 = Convert.ToInt32(prepRes2.GetType().GetProperty("gemsEngraved")?.GetValue(prepRes2) ?? 99);
            var equipped2 = Convert.ToInt32(prepRes2.GetType().GetProperty("skillsEquipped")?.GetValue(prepRes2) ?? 99);
            var supported2 = Convert.ToInt32(prepRes2.GetType().GetProperty("supportsSocketed")?.GetValue(prepRes2) ?? 99);
            var spirit2 = Convert.ToInt32(prepRes2.GetType().GetProperty("spiritAllocated")?.GetValue(prepRes2) ?? 99);
            var bound2 = Convert.ToInt32(prepRes2.GetType().GetProperty("skillsBound")?.GetValue(prepRes2) ?? 99);
            Assert(engraved2 == 0 && equipped2 == 0 && supported2 == 0 && spirit2 == 0 && bound2 == 0,
                $"Part 3e: Second prepareCombat call must be idempotent (got cut={engraved2}, eq={equipped2}, sup={supported2}, sp={spirit2}, bind={bound2})");

            // Part 3f: WorldScreen (UiRoot[23]) must classify as blocking Waypoint modal even when visible text only lists zone names;
            //          PlanSkillBarBindings must NOT emit blind discovery clicks on E when Q/W are already bound and SkillsPanel is unloaded!
            var worldScreenModal = Poe2Live.ClassifyModalOverlayCandidate("WorldScreen", ["第一章", "赤谷", "葛瑞爾林"], 23);
            Assert(worldScreenModal.IsOpen && worldScreenModal.Kind == "Waypoint" && worldScreenModal.RootChildIndex == 23,
                $"Part 3f1: UiRoot[23] WorldScreen must classify as Open/Waypoint, got {worldScreenModal}");

            var alreadyBoundBar = new Poe2Live.SkillBarUiInfo(
                slotRects.Select((kv, idx) => new Poe2Live.SkillBarSlotInfo(idx, kv.Key, kv.Value, barIcons[kv.Key], !string.IsNullOrEmpty(barIcons[kv.Key]))).ToList(),
                false, Array.Empty<Poe2Live.SkillPickerTileInfo>(), 1600f);
            var noFlickerPlan = CombatPrepPlanner.PlanSkillBarBindings(witchProfile, stageEd, 5, Poe2Live.SkillsPanelUiInfo.Empty, alreadyBoundBar);
            Assert(noFlickerPlan.Count == 0,
                $"Part 3f2: PlanSkillBarBindings must return 0 steps when Q/W/E are bound and SkillsPanel is empty (got {noFlickerPlan.Count})");

            var freshBar = new Poe2Live.SkillBarUiInfo(
                slotRects.Select((kv, idx) =>
                {
                    var ic = kv.Key == "LMB" ? "Art/2DArt/SkillIcons/MoveOnly.dds"
                           : kv.Key == "RMB" ? "Art/2DArt/SkillIcons/ChaosBolt.dds" : "";
                    return new Poe2Live.SkillBarSlotInfo(idx, kv.Key, kv.Value, ic, !string.IsNullOrEmpty(ic));
                }).ToList(),
                false, Array.Empty<Poe2Live.SkillPickerTileInfo>(), 1600f);
            var freshDiscoverPlan = CombatPrepPlanner.PlanSkillBarBindings(witchProfile, stageEd, 5, Poe2Live.SkillsPanelUiInfo.Empty, freshBar);
            Assert(freshDiscoverPlan.Count == 1 && freshDiscoverPlan[0].TargetKey == "Q",
                $"Part 3f3: Fresh bar with zero keyboard skills must still allow 1 discovery pass on Q (got {freshDiscoverPlan.Count})");

            // Part 3g: MissionApi.run() skipIf/require hub-zone guards (e.g. G1_4 skips G1_5 once a1_rust_king is done!)
            storage.SetState("mission:a1_rust_king", true);
            var hubSteps = new List<Dictionary<string, object?>>
            {
                new(StringComparer.OrdinalIgnoreCase) { ["zone"] = "G1_4", ["action"] = "EnterZone", ["target"] = "RedVale|G1_5", ["skipIf"] = "a1_rust_king" },
                new(StringComparer.OrdinalIgnoreCase) { ["zone"] = "G1_4", ["action"] = "EnterZone", ["target"] = "GrimTangle|G1_6", ["require"] = "a1_rust_king" },
            };
            var hubLogs = new List<string>();
            var hubSnap = MakePrepSnap() with { AreaCode = "G1_4" };
            var hubRt = new T73DynamicRuntime(() => hubSnap, mockInput, vClock);
            var hubApi = new ScriptHostApi(hubRt, storage, m => hubLogs.Add(m), _ => { }, dryRun: true, CancellationToken.None);
            _ = hubApi.Mission.run(hubSteps);
            Assert(hubLogs.Any(m => m.Contains("GrimTangle|G1_6")) && !hubLogs.Any(m => m.Contains("RedVale|G1_5")),
                $"Part 3g: MissionApi.run() must skip G1_5 (skipIf=a1_rust_king) and select G1_6 (require=a1_rust_king), logs={string.Join(" | ", hubLogs)}");

            // Part 3h: sellInTown MUST fall back to native hotkey 'T' (0x54) on attempt 2 if create_portal_button click fails!
            var tpHudClicks = 0;
            var tpKeyTaps = 0;
            var tpPortalSpawned = false;
            var tpInTown = false;
            var tpMockInput = new T77PassiveCanvasMockInput(
                onTap: vk =>
                {
                    if (vk == 0x54) { tpKeyTaps++; tpPortalSpawned = true; }
                },
                onMouseMove: (_, _) => { },
                onMouseDown: _ => { },
                onMouseUp: _ => { },
                onMouseClick: (x, y, btn) =>
                {
                    if (btn != MouseButton.Left) return;
                    if (!tpPortalSpawned) tpHudClicks++;
                    else tpInTown = true;
                });
            ScriptGameSnapshot MakeTpSnap() => MakePrepSnap() with
            {
                AreaCode = tpInTown ? "G1_town" : "G1_5",
                AreaHash = tpInTown ? 7899u : 7898u,
                WindowWidth = 1920,
                WindowHeight = 1080,
                Entities = tpPortalSpawned && !tpInTown
                    ? [new(9901, 0x9901, new NumVec2(42f, 40f),
                        new Vector3 { X = 42f * Poe2.WorldToGridRatio, Y = 40f * Poe2.WorldToGridRatio, Z = 0f },
                        Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/MultiplexPortal",
                        0, 0, true, 1, Poe2Live.Rarity.NonMonster, false, IsTargetable: true)]
                    : Array.Empty<Poe2Live.EntityDot>(),
                CameraMatrix = [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f],
                InventoryUi = new Poe2Live.InventoryUiInfo(
                    false, false, 100, 1884f, 886f, 936f, 390f,
                    Array.Empty<Poe2Live.InventorySlotItem>(), 0, 60, 1600f,
                    PortalHudButton: new Poe2Live.UiNode(0x9900, "create_portal_button", 2155f, 1429f, 73f, 43f, true, 3)),
            };
            var tpRt = new T73DynamicRuntime(MakeTpSnap, tpMockInput, vClock);
            var tpApi = new ScriptHostApi(tpRt, storage, _ => { }, _ => { }, dryRun: false, CancellationToken.None);
            _ = tpApi.Mission.sellInTown(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["identifyAndEquip"] = false,
                ["buyUpgrades"] = false,
                ["returnToField"] = false,
            });
            Assert(tpHudClicks == 1 && tpKeyTaps >= 1 && tpPortalSpawned,
                $"Part 3h: sellInTown must try create_portal_button once ({tpHudClicks}) and fall back to hotkey T ({tpKeyTaps}) when portal fails to spawn");

            // Part 3i: High-priority quest triggers like G1_5 Rust Obelisk (QuestChestBase, Poi=true) must be detected across live AOI (d=146 > 48)!
            var obeliskSnap = MakePrepSnap() with
            {
                AreaCode = "G1_5",
                PlayerGrid = new NumVec2(941f, 771f),
                Entities =
                [
                    new(18, 0x18, new NumVec2(941f, 625f), default,
                        Poe2Live.EntityCategory.Object, "Metadata/Chests/QuestChests/QuestChestBase",
                        0, 0, Poi: true, Reaction: 1, Rarity: Poe2Live.Rarity.NonMonster, Opened: false, IsTargetable: true),
                ],
            };
            var foundObelisk = MissionApi.FindNearbyQuestInteractable(obeliskSnap, new HashSet<uint>(), maxDist: 48.0);
            Assert(foundObelisk is { Id: 18 },
                $"Part 3i: FindNearbyQuestInteractable must detect G1_5 QuestChestBase Obelisk at d=146 (got {foundObelisk?.Id})");

            // Part 3j: LootApi must catch PoE2 full-bag WorldItem ID churn (clicking ent:1588 drops/respawns ent:1589 at same tile)
            //          instead of looping indefinitely thinking every click was a successful pickup!
            uint churnId = 1588;
            int churnClicks = 0;
            var churnInput = new T77PassiveCanvasMockInput(
                onTap: _ => { }, onMouseMove: (_, _) => { }, onMouseDown: _ => { }, onMouseUp: _ => { },
                onMouseClick: (_, _, btn) => { if (btn == MouseButton.Left) { churnClicks++; churnId++; } });
            ScriptGameSnapshot MakeChurnSnap() => MakePrepSnap() with
            {
                AreaCode = "G1_5",
                AreaHash = 7855u,
                PlayerGrid = new NumVec2(914f, 869f),
                WindowWidth = 1920,
                WindowHeight = 1080,
                CameraMatrix = [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f],
                Entities =
                [
                    new(churnId, (nint)churnId, new NumVec2(908f, 863f),
                        new Vector3 { X = 908f * Poe2.WorldToGridRatio, Y = 863f * Poe2.WorldToGridRatio, Z = 0f },
                        Poe2Live.EntityCategory.Loot, "Metadata/MiscellaneousObjects/WorldItem",
                        0, 0, false, 1, Poe2Live.Rarity.NonMonster, false, IsTargetable: true),
                ],
            };
            var churnRt = new T73DynamicRuntime(MakeChurnSnap, churnInput, vClock);
            var churnApi = new ScriptHostApi(churnRt, storage, _ => { }, _ => { }, dryRun: false, CancellationToken.None);
            _ = churnApi.Loot.pickupNearby(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["maxDist"] = 48.0,
                ["maxItems"] = 10,
                ["dangerRadius"] = 0.0,
                ["timeoutMs"] = 5000,
            });
            Assert(churnClicks <= 2,
                $"Part 3j: WorldItem ID-churn at same spot must blacklist in <=2 clicks instead of looping (clicks={churnClicks})");

            // Part 3k: NavigationApi.findUnexploredPoint must exclude waypoints within 65 cells of AreaTransition
            //          so spawning beside a zone entrance never ping-pongs back through the doorway!
            var doorGrid = new byte[220 * 220];
            Array.Fill(doorGrid, (byte)1);
            var doorTerrain = new Poe2Live.TerrainData(doorGrid, 220, 220, Revision: 1);
            var doorSnap = MakePrepSnap() with
            {
                AreaCode = "G1_5",
                AreaHash = 7856u,
                PlayerGrid = new NumVec2(45f, 110f),
                Terrain = doorTerrain,
                Entities =
                [
                    new(3, 0x3, new NumVec2(30f, 110f), default,
                        Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition_Animate",
                        0, 0, true, 1, Poe2Live.Rarity.NonMonster, false, IsTargetable: true),
                ],
            };
            var doorRt = new T73DynamicRuntime(() => doorSnap, churnInput, vClock);
            var doorApi = new ScriptHostApi(doorRt, storage, _ => { }, _ => { }, dryRun: true, CancellationToken.None);
            var safeWp = doorApi.Nav.findUnexploredPoint(25, 220);
            var safeWpDist = safeWp is null ? 0.0 : Math.Sqrt((safeWp.x - 30.0) * (safeWp.x - 30.0) + (safeWp.y - 110.0) * (safeWp.y - 110.0));
            Assert(safeWp is not null && safeWpDist > 64.0,
                $"Part 3k: findUnexploredPoint must keep >65 cells away from AreaTransition doorway (got {safeWp?.x},{safeWp?.y} d={safeWpDist:F1})");

            // Part 3l: VerifyBackpackActuallyFullBeforePortal cancels false town trips when real OccupiedCells < 48 (e.g. 36/60)
            //          and approves town trips when real OccupiedCells >= 48 (e.g. 52/60)!
            var vBagOpen = false;
            var vBagOccupied = 36;
            var vBagInput = new T77PassiveCanvasMockInput(
                onTap: vk => { if (vk == 0x49) vBagOpen = !vBagOpen; else if (vk == 0x1B) vBagOpen = false; },
                onMouseMove: (_, _) => { }, onMouseDown: _ => { }, onMouseUp: _ => { }, onMouseClick: (_, _, _) => { });
            ScriptGameSnapshot MakeVBagSnap() => MakePrepSnap() with
            {
                AreaCode = "G1_5",
                AreaHash = 7857u,
                InventoryUi = new Poe2Live.InventoryUiInfo(
                    vBagOpen, false, 900, 1884f, 886f, 936f, 390f,
                    vBagOpen ? [new(0x1, 0, 0, 2, 3, 1884f, 886f, 156f, 234f, "")] : Array.Empty<Poe2Live.InventorySlotItem>(),
                    vBagOpen ? vBagOccupied : 0, 60, 1600f),
            };
            var vBagRt = new T73DynamicRuntime(MakeVBagSnap, vBagInput, vClock);
            var vBagApi = new ScriptHostApi(vBagRt, storage, _ => { }, _ => { }, dryRun: false, CancellationToken.None);
            var cancelFalseTrip = !vBagApi.Mission.VerifyBackpackActuallyFullBeforePortal("test_36_of_60");
            vBagOccupied = 52;
            var approveRealFull = vBagApi.Mission.VerifyBackpackActuallyFullBeforePortal("test_52_of_60");
            Assert(cancelFalseTrip && approveRealFull && !vBagOpen,
                $"Part 3l: Real bag verification must cancel 36/60 ({cancelFalseTrip}), approve 52/60 ({approveRealFull}), and close I (open={vBagOpen})");

            // Part 3m: Live-captured PoE2 TW Item Classes (頭部, 陷阱, 魔力藥劑 with 稀有度: 中) must classify as sellable gear,
            //          and fragmented 40/60 12x5 inventory with zero 2x3 space must report CanFitRect(2,3) == false!
            var twHelm = Poe2ItemTextParser.Parse("物品種類: 頭部\n稀有度: 中\n破舊兜帽\n--------\n能量護盾: 12\n--------\n物品等級: 5");
            var twTrap = Poe2ItemTextParser.Parse("物品種類: 陷阱\n稀有度: 中\n陶泥陷阱\n--------\n物品等級: 5");
            var twFlask = Poe2ItemTextParser.Parse("物品種類: 魔力藥劑\n稀有度: 中\n中型魔力藥劑\n--------\n物品等級: 5");
            Assert(twHelm is { IsSellableGear: true, Slot: EquipmentSlot.Helm }
                && twTrap is { IsSellableGear: true }
                && twFlask is { IsSellableGear: true, Category: Poe2ItemCategory.Flask },
                $"Part 3m1: PoE2 TW 頭部/陷阱/魔力藥劑 must be sellable (helm={twHelm?.IsSellableGear}, trap={twTrap?.IsSellableGear}, flask={twFlask?.IsSellableGear})");

            var fragInv = new Poe2Live.InventoryUiInfo(
                true, false, 956, 1884f, 875f, 936f, 390f,
                [
                    new(1, 7, 0, 2, 2, 0, 0, 0, 0, ""), new(2, 0, 3, 1, 1, 0, 0, 0, 0, "2"),
                    new(3, 2, 0, 2, 2, 0, 0, 0, 0, ""), new(4, 9, 0, 2, 2, 0, 0, 0, 0, ""),
                    new(5, 6, 2, 2, 2, 0, 0, 0, 0, ""), new(6, 0, 0, 1, 1, 0, 0, 0, 0, "1"),
                    new(7, 10, 2, 2, 2, 0, 0, 0, 0, ""), new(8, 1, 3, 2, 2, 0, 0, 0, 0, ""),
                    new(9, 8, 3, 2, 2, 0, 0, 0, 0, ""), new(10, 0, 1, 2, 2, 0, 0, 0, 0, ""),
                    new(11, 4, 0, 2, 1, 0, 0, 0, 0, ""), new(12, 3, 2, 2, 2, 0, 0, 0, 0, ""),
                ],
                40, 60, 1600f);
            Assert(!fragInv.CanFitRect(2, 2) && !fragInv.CanFitRect(2, 3) && fragInv.CanFitRect(1, 2),
                "Part 3m2: Fragmented 40/60 12x5 bag must detect zero 2x2/2x3 rectangles while still fitting 1x2");

            // Part 3n: PoE2 TW Uncut Skill Gem ("未切割的技能寶石（等級 2）" with Currency rarity) must parse as UncutSkill Lv2,
            //          and The Rust King strategy must keep PrioritizeAdds=false so endless skeletons don't starve Boss DPS!
            var twUncut = Poe2ItemTextParser.Parse("物品種類: 可堆疊通貨\n稀有度: 通貨\n未切割的技能寶石（等級 2）\n--------\n右鍵點擊以銘刻技能寶石");
            Assert(twUncut is { Category: Poe2ItemCategory.Gem, GemKind: Poe2GemKind.UncutSkill, IsUncutGem: true, GemLevel: 2 },
                $"Part 3n1: TW Uncut Skill Gem Lv2 must parse as UncutSkill Lv2, got cat={twUncut?.Category}, kind={twUncut?.GemKind}, lv={twUncut?.GemLevel}");
            var rustStrat = POE2Radar.Core.Domain.BossStrategyRegistry.Match("Metadata/Monsters/RustKing/TheRustKingBoss@5", "G1_5");
            Assert(rustStrat is { Id: "a1_rust_king", PrioritizeAdds: false },
                $"Part 3n2: a1_rust_king must disable PrioritizeAdds to focus DPS on Boss, got id={rustStrat?.Id}, prioAdds={rustStrat?.PrioritizeAdds}");
            var wandSkillBar = new Poe2Live.SkillBarUiInfo(
                [new Poe2Live.SkillBarSlotInfo(2, "RMB", new Poe2Live.UiRect(100, 100, 60, 60), "Art/2DArt/SkillIcons/ChaosBoltWeaponSkill.dds", true)],
                false, Array.Empty<Poe2Live.SkillPickerTileInfo>(), 1600f);
            var sniperStage = witchProfile.Stages.First(s => s.Id == "witch_act1_sniper_spear");
            var wandCutPlan = CombatPrepPlanner.PlanUncutGemEngraving(
                witchProfile, sniperStage, 7, null,
                [new BagGemCandidate(0, 100, 100, twUncut!)], wandSkillBar);
            Assert(wandCutPlan.Count == 1 && wandCutPlan[0].TargetGemId == "contagion",
                $"Part 3n3: Wand-equipped Lv7 Witch must engrave contagion instead of explosive_spear, got {wandCutPlan.FirstOrDefault()?.TargetGemId}");

            // Part 4: Top-level JS verb PrepareCombat() registered in ScriptEngine
            using var eng = new ScriptEngine(rt, storage);
            eng.RunCode("var r = PrepareCombat({ allocatePassives: false }); if (!r || !r.ok) throw new Error('prep failed');", "t78_prep.js", dryRun: true);
            Assert(eng.WaitForExit(5000) && eng.GetStatus().LastError is null,
                $"Part 4: Top-level JS verb PrepareCombat() must execute cleanly (err={eng.GetStatus().LastError})");
        }
        finally
        {
            try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, recursive: true); } catch { }
        }
    }

    private sealed class T77PassiveCanvasMockInput : IScriptInput
    {
        private readonly Action<ushort> _onTap;
        private readonly Action<int, int> _onMove;
        private readonly Action<MouseButton> _onDown;
        private readonly Action<MouseButton> _onUp;
        private readonly Action<int, int, MouseButton> _onClick;
        private readonly Action<ushort>? _onKeyDown;
        private readonly Action<ushort>? _onKeyUp;

        public T77PassiveCanvasMockInput(
            Action<ushort> onTap,
            Action<int, int> onMouseMove,
            Action<MouseButton> onMouseDown,
            Action<MouseButton> onMouseUp,
            Action<int, int, MouseButton> onMouseClick,
            Action<ushort>? onKeyDown = null,
            Action<ushort>? onKeyUp = null)
        {
            _onTap = onTap;
            _onMove = onMouseMove;
            _onDown = onMouseDown;
            _onUp = onMouseUp;
            _onClick = onMouseClick;
            _onKeyDown = onKeyDown;
            _onKeyUp = onKeyUp;
        }

        public InputCapabilities Capabilities => InputCapabilities.Foreground(restoreCursor: false);
        public void KeyDown(ushort vk) => _onKeyDown?.Invoke(vk);
        public void KeyUp(ushort vk) => _onKeyUp?.Invoke(vk);
        public void Tap(ushort vk, int holdMs, CancellationToken ct) => _onTap(vk);
        public void MouseMove(int screenX, int screenY) => _onMove(screenX, screenY);
        public void MouseDown(MouseButton button) => _onDown(button);
        public void MouseUp(MouseButton button) => _onUp(button);
        public void MouseClick(int screenX, int screenY, MouseButton button, int holdMs, CancellationToken ct) => _onClick(screenX, screenY, button);
        public void ReleaseAll() { }
    }
}
