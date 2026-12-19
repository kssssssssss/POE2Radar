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
using POE2Radar.Core.PassiveTree;
using POE2Radar.Core.Pathfinding;
using POE2Radar.Core.Time;
using POE2Radar.Overlay.Automation;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Modules;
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
        Console.WriteLine("==========================================");
        Console.WriteLine("  POE2Radar 自动化测试套件 (--selftest)");
        Console.WriteLine("==========================================\n");

        var passed = 0;
        var failed = 0;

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
        RunTest("14. Live PoE2 Process: Real Memory + Self-Test + Campaign Dry-Run", TestLivePoE2Process);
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

        Console.WriteLine($"\n测试汇总: {passed} 通过, {failed} 失败");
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
                // Raw (1965.8, 871, 214x33) on 2560x1600 -> scaled to 1706x897@(0,23):
                // centerX = (1965.8 + 107) * (1706 / 2560) = 1381.3 -> 1381
                // centerY = 23 + (871 + 16.5) * (897 / 1600) = 23 + 497.6 = 520.6 -> 521
                if (buy.screenX < 1378 || buy.screenX > 1384 || buy.screenY < 518 || buy.screenY > 524) {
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
            Assert(rt.MockInput.Actions.Any(a => a is "Click:Left@1381,520" or "Click:Left@1381,521"),
                "Expected scaled click near (1381,521), got: " + string.Join(", ", rt.MockInput.Actions));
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

    private sealed class StaticSnapshotRuntime(ScriptGameSnapshot snapshot) : IScriptRuntime
    {
        public RecordingScriptInput MockInput { get; } = new();
        public IScriptInput Input => MockInput;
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
}
