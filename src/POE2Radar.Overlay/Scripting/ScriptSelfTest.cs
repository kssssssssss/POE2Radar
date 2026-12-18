using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using NumVec2 = System.Numerics.Vector2;
using POE2Radar.Core;
using POE2Radar.Core.Game;
using POE2Radar.Core.Pathfinding;
using POE2Radar.Overlay.Automation;
using POE2Radar.Overlay.Input;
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
        RunTest("12. Live PoE2 Process: Real Memory + Self-Test + Campaign Dry-Run", TestLivePoE2Process);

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
                WindowHeight: wh > 0 ? wh : 1080);
        }
    }
}
