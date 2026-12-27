using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using POE2Radar.Core;
using POE2Radar.Core.BuildEngine;
using POE2Radar.Core.Modes;
using POE2Radar.Overlay;
using POE2Radar.Overlay.Automation;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Scripting;
using POE2Radar.Overlay.Simulation;
using POE2Radar.Overlay.Web;

Console.OutputEncoding = Encoding.UTF8;
DisableConsoleQuickEdit();

static (string? Filter, bool ListOnly) ParseSelfTestArgs(string[] cliArgs)
{
    string? filter = null;
    var listOnly = false;
    for (int i = 0; i < cliArgs.Length; i++)
    {
        var a = cliArgs[i];
        if (string.Equals(a, "--list", StringComparison.OrdinalIgnoreCase)
            || string.Equals(a, "--list-tests", StringComparison.OrdinalIgnoreCase))
        {
            listOnly = true;
        }
        else if (string.Equals(a, "--filter", StringComparison.OrdinalIgnoreCase) && i + 1 < cliArgs.Length)
        {
            filter = string.IsNullOrEmpty(filter) ? cliArgs[++i] : $"{filter},{cliArgs[++i]}";
        }
        else if (a.StartsWith("--filter=", StringComparison.OrdinalIgnoreCase))
        {
            var val = a["--filter=".Length..];
            filter = string.IsNullOrEmpty(filter) ? val : $"{filter},{val}";
        }
    }
    return (filter, listOnly);
}

if (args.Contains("--selftest-offline"))
{
    var (filter, listOnly) = ParseSelfTestArgs(args);
    return POE2Radar.Overlay.Scripting.ScriptSelfTest.RunOfflineAll(filter, listOnly);
}

var replayBlackboxPath = ExtractOptionValue(args, "--replay-blackbox");
if (replayBlackboxPath is not null)
{
    if (string.IsNullOrWhiteSpace(replayBlackboxPath))
    {
        Console.Error.WriteLine("[BLACKBOX-REPLAY] Missing incident JSON path after --replay-blackbox.");
        return 1;
    }
    try
    {
        var report = POE2Radar.Overlay.Postmortem.DeterministicReplayHarness.ReplayFile(replayBlackboxPath);
        Console.Write(POE2Radar.Overlay.Postmortem.DeterministicReplayHarness.FormatReport(report));
        return 0;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"[BLACKBOX-REPLAY] Failed: {ex.Message}");
        return 1;
    }
}

static string? ExtractOptionValue(string[] cliArgs, string flag)
{
    var prefix = flag + "=";
    for (int i = 0; i < cliArgs.Length; i++)
    {
        if (string.Equals(cliArgs[i], flag, StringComparison.OrdinalIgnoreCase))
            return i + 1 < cliArgs.Length ? cliArgs[i + 1] : "";
        if (cliArgs[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return cliArgs[i][prefix.Length..];
    }
    return null;
}

var bossTrainIdx = Array.FindIndex(args, a => string.Equals(a, "--boss-train", StringComparison.OrdinalIgnoreCase));
if (bossTrainIdx >= 0)
{
    string bossSelector = "all";
    if (bossTrainIdx + 1 < args.Length && !args[bossTrainIdx + 1].StartsWith("--", StringComparison.Ordinal))
        bossSelector = args[bossTrainIdx + 1];

    string className = "witch";
    int level = 0;
    int runs = 10;
    bool learn = false;
    int baseSeed = 42001;
    string? outPath = null;
    string? modulesPath = null;
    string? replayHtmlPath = null;

    for (int i = 0; i < args.Length; i++)
    {
        var arg = args[i];
        if (string.Equals(arg, "--class", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            className = args[++i];
        else if (arg.StartsWith("--class=", StringComparison.OrdinalIgnoreCase))
            className = arg["--class=".Length..];
        else if (string.Equals(arg, "--level", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length && int.TryParse(args[i + 1], out var lv1))
        {
            level = lv1;
            i++;
        }
        else if (arg.StartsWith("--level=", StringComparison.OrdinalIgnoreCase) && int.TryParse(arg["--level=".Length..], out var lv2))
            level = lv2;
        else if (string.Equals(arg, "--runs", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length && int.TryParse(args[i + 1], out var r1))
        {
            runs = r1;
            i++;
        }
        else if (arg.StartsWith("--runs=", StringComparison.OrdinalIgnoreCase) && int.TryParse(arg["--runs=".Length..], out var r2))
            runs = r2;
        else if (string.Equals(arg, "--learn", StringComparison.OrdinalIgnoreCase))
            learn = true;
        else if (string.Equals(arg, "--seed", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length && int.TryParse(args[i + 1], out var s1))
        {
            baseSeed = s1;
            i++;
        }
        else if (arg.StartsWith("--seed=", StringComparison.OrdinalIgnoreCase) && int.TryParse(arg["--seed=".Length..], out var s2))
            baseSeed = s2;
        else if (string.Equals(arg, "--out", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            outPath = args[++i];
        else if (arg.StartsWith("--out=", StringComparison.OrdinalIgnoreCase))
            outPath = arg["--out=".Length..];
        else if (string.Equals(arg, "--modules", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            modulesPath = args[++i];
        else if (arg.StartsWith("--modules=", StringComparison.OrdinalIgnoreCase))
            modulesPath = arg["--modules=".Length..];
        else if (string.Equals(arg, "--replay-html", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            replayHtmlPath = args[++i];
        else if (arg.StartsWith("--replay-html=", StringComparison.OrdinalIgnoreCase))
            replayHtmlPath = arg["--replay-html=".Length..];
    }

    try
    {
        var opts = new BossTrainOptions(
            BossSelector: bossSelector,
            ClassName: className,
            Level: level,
            Runs: runs,
            Learn: learn,
            BaseSeed: baseSeed,
            OutJsonPath: outPath,
            CustomModulesPath: modulesPath,
            ReplayHtmlPath: replayHtmlPath);
        var report = BossArenaTrainingLab.Run(opts, msg => Console.WriteLine(msg));
        Console.WriteLine();
        Console.Write(BossArenaTrainingLab.FormatSummaryTable(report));
        if (!string.IsNullOrWhiteSpace(outPath))
            Console.WriteLine($"[BOSS-LAB] Report written to: {Path.GetFullPath(outPath)}");

        if (!string.IsNullOrWhiteSpace(replayHtmlPath) && report.Bosses.Count > 0)
        {
            var targetSummary = report.Bosses[0];
            var chosenParams = targetSummary.LearnedBest?.Params ?? targetSummary.Baseline.Params;
            var replayReq = new BossVisualReplayRequest(
                BossId: targetSummary.BossId,
                ClassName: className,
                Level: level,
                Seed: baseSeed,
                SampleIntervalMs: 50,
                StrategyOverrides: new BossStrategyOverrides(
                    PreferredMinRange: chosenParams.PreferredMinRange,
                    PreferredMaxRange: chosenParams.PreferredMaxRange,
                    HazardMarginBonus: chosenParams.HazardMarginBonus,
                    OrbitIntervalMs: chosenParams.OrbitIntervalMs,
                    KiteHpPct: chosenParams.KiteHpPct,
                    PrioritizeAdds: chosenParams.PrioritizeAdds),
                CustomModulesPath: modulesPath);
            var replayData = BossArenaTrainingLab.RunVisualReplay(replayReq);
            var replayHtml = BossArenaTrainingLab.RenderStandaloneReplayHtml(replayData);
            var fullReplayPath = Path.GetFullPath(replayHtmlPath);
            var replayDir = Path.GetDirectoryName(fullReplayPath);
            if (!string.IsNullOrEmpty(replayDir)) Directory.CreateDirectory(replayDir);
            File.WriteAllText(fullReplayPath, replayHtml, Encoding.UTF8);
            Console.WriteLine($"[BOSS-LAB] Visual replay HTML written to: {fullReplayPath} (boss={replayData.Boss.Id}, frames={replayData.Frames.Count}, duration={replayData.Summary.TotalVirtualMs / 1000.0:F2}s, wall={replayData.Summary.RealWallMs}ms, won={replayData.Summary.Won})");
        }
        return 0;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"[BOSS-LAB] ERROR: {ex.Message}");
        return 2;
    }
}

var benchIdx = Array.FindIndex(args, a => string.Equals(a, "--qa-combat-bench", StringComparison.OrdinalIgnoreCase));
if (benchIdx >= 0)
{
    var outPath = benchIdx + 1 < args.Length && !args[benchIdx + 1].StartsWith("--", StringComparison.Ordinal)
        ? args[benchIdx + 1]
        : Path.Combine("docs", "qa_reports", "act1_combat_bench.json");
    var label = benchIdx + 2 < args.Length && !args[benchIdx + 2].StartsWith("--", StringComparison.Ordinal)
        ? args[benchIdx + 2]
        : "run";
    var injectFailure = args.Any(a => string.Equals(a, "--inject-failure", StringComparison.OrdinalIgnoreCase));
    try
    {
        var report = Act1CombatBenchmark.RunFullSuite(label, injectIntentionalFailure: injectFailure);
        var acceptance = report.Acceptance ?? Act1CombatBenchmark.EvaluateAcceptance(report);
        report = report with { Acceptance = acceptance };
        Act1CombatBenchmark.WriteJson(report, outPath);
        Console.WriteLine($"[QA-BENCH] Label={report.Label} Det3x={report.Determinism3xPassed} LegacyOppositeAimBug={report.LegacyOppositeAimBugReproduced}");
        foreach (var c in report.MatrixCases)
            Console.WriteLine($"  [{(c.PassedExpectation ? "PASS" : "FAIL")}] {c.CaseId} ({c.Category}, {c.AreaCode}): died={c.Metrics.PlayerDied} bossKilled={c.Metrics.TargetBossKilled} hazHit={c.Metrics.AvoidableHazardsHit}/{c.Metrics.AvoidableHazardsTotal} closeIn={c.Metrics.UnexpectedCloseInMoves} minDist={c.Metrics.MinDistToBoss} hits={c.Metrics.HitsDamaged}/{c.Metrics.AttackAttempts} miss={c.Metrics.Misses} wrong={c.Metrics.WrongTargetHits} idleMax={c.Metrics.ActionableIdleMaxMs}ms branch={c.ScriptBranch}");
        var ps = report.PairedSummary;
        Console.WriteLine($"[QA-PAIRED] seeds={ps.TotalSeeds} (tuning={ps.TuningSeeds}, heldOut={ps.HeldOutSeeds}) deaths={ps.FirstDeaths} kills={ps.ConfirmedKills} timeouts={ps.Timeouts} hazHit={ps.AvoidableHazardsHit}/{ps.AvoidableHazardsTotal} closeIns={ps.TotalUnexpectedCloseIns} hitRate={ps.TargetHitRatePct}% ({ps.TotalHitsDamaged}/{ps.TotalAttackAttempts}, miss={ps.TotalMisses}, wrong={ps.TotalWrongTargetHits}) maxIdle={ps.MaxActionableIdleMs}ms avgKill={ps.AvgKillMs}ms");
        if (!acceptance.Passed)
        {
            Console.Error.WriteLine($"[QA-ACCEPTANCE] FAILED ({acceptance.FailureReasons.Count} reason(s)):");
            foreach (var r in acceptance.FailureReasons)
                Console.Error.WriteLine($"  - {r}");
            return 1;
        }
        Console.WriteLine("[QA-ACCEPTANCE] PASSED");
        return 0;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"[QA-BENCH] FATAL EXCEPTION: {ex}");
        return 2;
    }
}

var p1Idx = Array.FindIndex(args, a => string.Equals(a, "--qa-phase1-diagnostic", StringComparison.OrdinalIgnoreCase));
if (p1Idx >= 0)
{
    var outPath = p1Idx + 1 < args.Length && !args[p1Idx + 1].StartsWith("--", StringComparison.Ordinal)
        ? args[p1Idx + 1]
        : Path.Combine("docs", "qa_reports", "combat-refactor", "phase1_diagnostic.json");
    var label = p1Idx + 2 < args.Length && !args[p1Idx + 2].StartsWith("--", StringComparison.Ordinal)
        ? args[p1Idx + 2]
        : "phase1";
    var report = CombatPhysicsBenchmark.RunSuite(label);
    CombatPhysicsBenchmark.WriteJson(report, outPath);
    Console.WriteLine($"[QA-P1] Label={report.Label} Passed={report.PassedCount}/{report.TotalCount}");
    foreach (var c in report.Cases)
        Console.WriteLine($"  [{(c.PassedExpectation ? "PASS" : "FAIL")}] {c.CaseId} ({c.Category}): killed={c.Metrics.TargetBossKilled} died={c.Metrics.PlayerDied} vMs={c.Metrics.TotalVirtualMs}ms overshoot={c.Metrics.DeadlineOvershootMs}ms hits={c.Metrics.HitsDamaged}/{c.Metrics.AttackAttempts} miss={c.Metrics.Misses} wrong={c.Metrics.WrongTargetHits} notCast={c.Metrics.NotCastCount} inFlight={c.Metrics.InFlightUnresolved} closeIn={c.Metrics.UnexpectedCloseInMoves} crossed={c.Metrics.TargetsCrossed}");
    return report.PassedCount == report.TotalCount ? 0 : 1;
}

var accIdx = Array.FindIndex(args, a => string.Equals(a, "--qa-combat-refactor-acceptance", StringComparison.OrdinalIgnoreCase));
if (accIdx >= 0)
{
    var outPath = accIdx + 1 < args.Length && !args[accIdx + 1].StartsWith("--", StringComparison.Ordinal)
        ? args[accIdx + 1]
        : Path.Combine("docs", "qa_reports", "combat-refactor", "phase4_acceptance_report.json");
    var label = accIdx + 2 < args.Length && !args[accIdx + 2].StartsWith("--", StringComparison.Ordinal)
        ? args[accIdx + 2]
        : "phase4_acceptance";
    var report = CombatRefactorAcceptanceSuite.RunAll(label);
    CombatRefactorAcceptanceSuite.WriteJson(report, outPath);
    Console.WriteLine($"[QA-REFACTOR-ACC] Label={report.Label} Passed={report.PassedChecks}/{report.TotalChecks}");
    foreach (var c in report.Checks)
        Console.WriteLine($"  [{(c.Passed ? "PASS" : "FAIL")}] {c.Id} ({c.Category}): {c.Summary}");
    var bs = report.BlindProjectileSeeds;
    Console.WriteLine($"[QA-BLIND] seeds={bs.TotalSeeds} deaths={bs.FirstDeaths} kills={bs.ConfirmedKills} timeouts={bs.Timeouts} hazHit={bs.AvoidableHazardsHit}/{bs.AvoidableHazardsTotal} closeIns={bs.TotalUnexpectedCloseIns} hitRate={bs.HitRatePct}% ({bs.TotalHitsDamaged}/{bs.TotalAttackAttempts}) maxIdle={bs.MaxActionableIdleMs}ms");
    var pm = report.PerfAndIsolation;
    Console.WriteLine($"[QA-PERF] tickP50={pm.DecisionTickP50Ms}ms tickP95={pm.DecisionTickP95Ms}ms pluginP95={pm.PluginHookP95Ms}ms memDelta1000={pm.MemoryDeltaMb1000Ticks}MB cancel={pm.CancelStopMs}ms cleanExit={pm.ZeroLingeringThreads}");
    return report.AllPassed ? 0 : 1;
}

var reauditIdx = Array.FindIndex(args, a => string.Equals(a, "--qa-combat-reaudit-fixes", StringComparison.OrdinalIgnoreCase));
if (reauditIdx >= 0)
{
    var outPath = reauditIdx + 1 < args.Length && !args[reauditIdx + 1].StartsWith("--", StringComparison.Ordinal)
        ? args[reauditIdx + 1]
        : Path.Combine("docs", "qa_reports", "combat-fixes", "reaudit_fixes_report.json");
    var label = reauditIdx + 2 < args.Length && !args[reauditIdx + 2].StartsWith("--", StringComparison.Ordinal)
        ? args[reauditIdx + 2]
        : "reaudit_fixes";
    var report = CombatReauditFixSuite.RunAll(label);
    CombatReauditFixSuite.WriteJson(report, outPath);
    Console.WriteLine($"[QA-REAUDIT-FIXES] Label={report.Label} Passed={report.PassedCount}/{report.TotalCount}");
    foreach (var c in report.Checks)
        Console.WriteLine($"  [{(c.Passed ? "PASS" : "FAIL")}] {c.Id} ({c.Area}): {c.Summary}");
    return report.AllPassed ? 0 : 1;
}

var growthIdx = Array.FindIndex(args, a => string.Equals(a, "--qa-build-progression", StringComparison.OrdinalIgnoreCase));
if (growthIdx >= 0)
{
    var outPath = growthIdx + 1 < args.Length && !args[growthIdx + 1].StartsWith("--", StringComparison.Ordinal)
        ? args[growthIdx + 1]
        : Path.Combine("docs", "qa_reports", "build-progression", "final_build_progression.json");
    var label = growthIdx + 2 < args.Length && !args[growthIdx + 2].StartsWith("--", StringComparison.Ordinal)
        ? args[growthIdx + 2]
        : "build_progression";
    var journeyPath = growthIdx + 3 < args.Length && !args[growthIdx + 3].StartsWith("--", StringComparison.Ordinal)
        ? args[growthIdx + 3]
        : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(outPath)) ?? ".", "continuous_act1_growth_log.json");
    var report = BuildProgressionAcceptanceSuite.RunAll(label);
    BuildProgressionAcceptanceSuite.WriteJson(report, outPath, journeyPath);
    Console.WriteLine($"[QA-BUILD-PROGRESSION] Label={report.Label} Passed={report.PassedCount}/{report.TotalCount} JourneySteps={report.ContinuousAct1Journey.Count}");
    foreach (var c in report.Checks)
        Console.WriteLine($"  [{(c.Passed ? "PASS" : "FAIL")}] {c.Id} ({c.System}): {c.Summary}");
    return report.AllPassed ? 0 : 1;
}

var witchIdx = Array.FindIndex(args, a => string.Equals(a, "--qa-witch-retest", StringComparison.OrdinalIgnoreCase));
if (witchIdx >= 0)
{
    var outPath = witchIdx + 1 < args.Length && !args[witchIdx + 1].StartsWith("--", StringComparison.Ordinal)
        ? args[witchIdx + 1]
        : Path.Combine("docs", "qa_reports", "witch-retest", "final_witch_retest.json");
    var label = witchIdx + 2 < args.Length && !args[witchIdx + 2].StartsWith("--", StringComparison.Ordinal)
        ? args[witchIdx + 2]
        : "witch_retest";
    var outDir = Path.GetDirectoryName(Path.GetFullPath(outPath)) ?? ".";
    var journeyPath = witchIdx + 3 < args.Length && !args[witchIdx + 3].StartsWith("--", StringComparison.Ordinal)
        ? args[witchIdx + 3]
        : Path.Combine(outDir, "continuous_witch_act1_journey.json");
    var bossPath = witchIdx + 4 < args.Length && !args[witchIdx + 4].StartsWith("--", StringComparison.Ordinal)
        ? args[witchIdx + 4]
        : Path.Combine(outDir, "witch_act1_boss_before_after.json");
    var report = WitchRetestAcceptanceSuite.RunAll(label);
    WitchRetestAcceptanceSuite.WriteJson(report, outPath, journeyPath, bossPath);
    Console.WriteLine($"[QA-WITCH-RETEST] Label={report.Label} Passed={report.PassedCount}/{report.TotalCount} Bosses={report.BossBeforeAfter.Count} JourneySteps={report.ContinuousWitchJourney.Count}");
    foreach (var c in report.Checks)
        Console.WriteLine($"  [{(c.Passed ? "PASS" : "FAIL")}] {c.Id} ({c.Category}): {c.Summary}");
    foreach (var b in report.BossBeforeAfter)
        Console.WriteLine($"  [BOSS-BA] {b.SummaryZh} | Unimproved=[{string.Join(", ", b.UnimprovedItems)}]");
    return report.AllPassed ? 0 : 1;
}

if (args.Contains("--selftest"))
{
    var (filter, listOnly) = ParseSelfTestArgs(args);
    return POE2Radar.Overlay.Scripting.ScriptSelfTest.RunAll(filter, listOnly);
}

var treeServerIdx = Array.FindIndex(args, a => string.Equals(a, "--tree-server", StringComparison.OrdinalIgnoreCase));
if (treeServerIdx >= 0)
{
    var port = 7777;
    if (treeServerIdx + 1 < args.Length
        && int.TryParse(args[treeServerIdx + 1], out var parsedPort)
        && parsedPort is >= 1 and <= 65535)
    {
        port = parsedPort;
    }

    return RunOfflineTreeServer(port);
}

var modesServerIdx = Array.FindIndex(args, a => string.Equals(a, "--modes-server", StringComparison.OrdinalIgnoreCase));
if (modesServerIdx >= 0)
{
    var port = 7777;
    if (modesServerIdx + 1 < args.Length
        && int.TryParse(args[modesServerIdx + 1], out var parsedPort)
        && parsedPort is >= 1 and <= 65535)
    {
        port = parsedPort;
    }

    string? dataDir = null;
    for (var i = 0; i < args.Length; i++)
    {
        if (string.Equals(args[i], "--data-dir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
        {
            dataDir = args[i + 1];
            break;
        }
        if (args[i].StartsWith("--data-dir=", StringComparison.OrdinalIgnoreCase))
        {
            dataDir = args[i]["--data-dir=".Length..];
            break;
        }
    }

    return RunOfflineModesServer(port, dataDir);
}

var inputWorkerIdx = Array.FindIndex(args, a => string.Equals(a, "--input-worker", StringComparison.OrdinalIgnoreCase));
if (inputWorkerIdx >= 0)
{
    var port = 7788;
    var bind = "127.0.0.1";
    var token = "";
    var restoreCursor = false;

    for (var i = 0; i < args.Length; i++)
    {
        var arg = args[i];
        if (string.Equals(arg, "--port", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length
            && int.TryParse(args[i + 1], out var p1) && p1 is >= 1 and <= 65535)
        {
            port = p1;
            i++;
        }
        else if (arg.StartsWith("--port=", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(arg["--port=".Length..], out var p2) && p2 is >= 1 and <= 65535)
        {
            port = p2;
        }
        else if (string.Equals(arg, "--bind", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
        {
            bind = args[++i].Trim();
        }
        else if (arg.StartsWith("--bind=", StringComparison.OrdinalIgnoreCase))
        {
            bind = arg["--bind=".Length..].Trim();
        }
        else if (string.Equals(arg, "--token", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
        {
            token = args[++i];
        }
        else if (arg.StartsWith("--token=", StringComparison.OrdinalIgnoreCase))
        {
            token = arg["--token=".Length..];
        }
        else if (string.Equals(arg, "--restore-cursor", StringComparison.OrdinalIgnoreCase))
        {
            restoreCursor = true;
        }
        else if (string.Equals(arg, "--no-restore-cursor", StringComparison.OrdinalIgnoreCase))
        {
            restoreCursor = false;
        }
    }

    return RunRemoteInputWorker(bind, port, token, restoreCursor);
}

var qaOptions = ParseQaHostOptions(args);
if (qaOptions.OfflineTestHost)
{
    return RunOfflineQaTestHost(qaOptions);
}

var procPath0 = Environment.ProcessPath ?? "";
var safeExeDir = (!string.IsNullOrWhiteSpace(procPath0)
    && !string.Equals(Path.GetFileNameWithoutExtension(procPath0), "dotnet", StringComparison.OrdinalIgnoreCase))
    ? Path.GetDirectoryName(procPath0)!
    : AppContext.BaseDirectory;
var startupLogPath = Path.Combine(safeExeDir, "startup.log");

AppDomain.CurrentDomain.UnhandledException += (_, e) =>
{
    WriteStartupLog(startupLogPath, $"[FATAL] UnhandledException (terminating={e.IsTerminating}): {e.ExceptionObject}");
};

// ── Self-relaunch with random process name (strictly disabled in --qa-test-mode / --no-relaunch) ──
if (!qaOptions.QaTestMode && !args.Contains("--launched") && !args.Contains("--no-relaunch"))
{
    var currentExe = Environment.ProcessPath;
    if (currentExe != null)
    {
        var currentDir = Path.GetDirectoryName(currentExe)!;
        ResetStartupLog(startupLogPath);
        CleanupStaleHardlinks();
        var randomName = GenName() + ".exe";
        var targetExe = Path.Combine(currentDir, randomName);

        try
        {
            Console.WriteLine("Starting POE2Radar / 正在启动 POE2Radar...");
            Console.Out.Flush();
            WriteStartupLog(startupLogPath, $"[BOOT] Creating hardlink and relaunching as {randomName}...");
            if (!File.Exists(targetExe))
                CreateHardLink(targetExe, currentExe, IntPtr.Zero);

            var psi = new ProcessStartInfo(targetExe, "--launched")
            {
                UseShellExecute = false,
                WorkingDirectory = currentDir,
            };
            var child = Process.Start(psi);
            WriteStartupLog(startupLogPath, $"[BOOT] Child process started (PID {child?.Id ?? 0}), parent exiting.");
            return 0;
        }
        catch (Exception ex)
        {
            WriteStartupLog(startupLogPath, $"[BOOT] Hardlink relaunch failed ({ex.Message}); running directly.");
            // hardlink failed, just run directly
        }
    }
}
else if (!qaOptions.QaTestMode && args.Contains("--no-relaunch"))
{
    ResetStartupLog(startupLogPath);
}

WriteStartupLog(startupLogPath, $"[BOOT] Entering main process (PID {Environment.ProcessId}, args={string.Join(' ', args)})");

try { SetProcessDpiAwarenessContext(new nint(-4)); } catch { }
Application.EnableVisualStyles();
Application.SetCompatibleTextRenderingDefault(false);
Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
WriteStartupLog(startupLogPath, "[BOOT] DPI & WinForms initialized.");

var myName = Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "Radar");
Console.Title = myName;
Console.WriteLine(myName);
Console.WriteLine(new string('=', myName.Length));
Console.Out.Flush();

if (!qaOptions.QaTestMode)
{
    CleanupStaleHardlinks();
    SendInputNative.ReleaseOrphanedMouseButtonsOnStartup();
    AppDomain.CurrentDomain.ProcessExit += (_, _) => SendInputNative.ReleaseAll();
}

var exitRequested = false;
RadarApp? activeApp = null;
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    exitRequested = true;
    activeApp?.RequestShutdown();
};

using var qaShutdownWatcher = StartQaShutdownAndHeartbeatWatcher(qaOptions, () =>
{
    exitRequested = true;
    activeApp?.RequestShutdown();
});

var sharedConfigDir = !string.IsNullOrWhiteSpace(qaOptions.ScriptsDir)
    ? (Path.GetDirectoryName(qaOptions.ScriptsDir.TrimEnd('\\', '/')) ?? Path.Combine(safeExeDir, "config"))
    : Path.Combine(safeExeDir, "config");
Directory.CreateDirectory(sharedConfigDir);
WriteStartupLog(startupLogPath, $"[BOOT] Loading AutoLogin config from {sharedConfigDir}");
using var sharedAutoLogin = new AutoLoginService(
    AutoLoginConfig.Load(Path.Combine(sharedConfigDir, "auto_login.json")),
    new LiveAutoLoginHost());
string? pendingResumeScript = null;

while (!exitRequested)
{
    WriteStartupLog(startupLogPath, "[BOOT] Checking for running PoE2 process...");
    ProcessHandle? process = TryAttachSilently();
    if (process is null)
    {
        if (qaOptions.QaTestMode)
        {
            Console.Error.WriteLine("[QA] PoE2 not running — standby launcher disabled in --qa-test-mode; exiting with code 3.");
            return 3;
        }
        // Standby Launcher Mode: keep Web Dashboard + Auto-Login live on http://localhost:7777
        // so the user can launch or restart PoE2 seamlessly and auto-attach once started.
        var standbySettings = RadarSettings.Load(Path.Combine(sharedConfigDir, "radar_settings.json"));
        var standbyWatched = new WatchedEntities(Path.Combine(sharedConfigDir, "watched_entities.json"));
        var standbyPathing = new PathingTargets(Path.Combine(sharedConfigDir, "pathing_targets.json"));
        var standbyRules = new AutoRuleEngine(Path.Combine(sharedConfigDir, "auto_rules.json"));
        using var standbyApi = new ApiServer(
            () => RadarState.Empty,
            standbyWatched,
            standbySettings,
            standbyPathing,
            standbyRules,
            scripts: null,
            port: 7777,
            autoLogin: sharedAutoLogin);
        try
        {
            standbyApi.Start();
            Console.WriteLine("PoE2 not running yet — Standby Launcher active at http://localhost:7777");
            Console.WriteLine("未检测到运行中的流放之路 2 — 待机启动器已就绪：http://localhost:7777（可在“自动登录”页一键启动并登录，启动后将自动附加）");
            Console.Out.Flush();
            WriteStartupLog(startupLogPath, "[BOOT] Standby Launcher active at http://localhost:7777");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Standby API server failed: {ex.Message}");
            WriteStartupLog(startupLogPath, $"[BOOT] Standby API server failed: {ex.Message}");
        }

        while (!exitRequested && process is null)
        {
            Thread.Sleep(500);
            process = TryAttachSilently();
        }

        if (exitRequested || process is null)
            break;
    }

    using var processHandle = process;
    Console.WriteLine($"Attached to {processHandle.ProcessName} (PID {processHandle.ProcessId})");
    WriteStartupLog(startupLogPath, $"[BOOT] Attached to {processHandle.ProcessName} (PID {processHandle.ProcessId}), resolving GameState...");

    var reader = new MemoryReader(processHandle);
    nint slot = 0;
    for (var attempt = 0; attempt < 60 && !exitRequested && slot == 0; attempt++)
    {
        slot = Bootstrap.ResolveGameStateSlot(processHandle, reader);
        if (slot == 0)
        {
            if (attempt == 0 || attempt % 10 == 0)
                WriteStartupLog(startupLogPath, $"[BOOT] GameState not ready yet (attempt {attempt + 1}/60), retrying...");
            Thread.Sleep(500);
        }
    }
    if (exitRequested)
        break;
    if (slot == 0)
    {
        WriteStartupLog(startupLogPath, "[BOOT] Failed to resolve GameState slot; retrying attach loop...");
        if (qaOptions.QaTestMode) return 2;
        Thread.Sleep(1000);
        continue;
    }
    WriteStartupLog(startupLogPath, $"[BOOT] GameState slot resolved: 0x{slot:X16}");

    Console.WriteLine();
    Console.WriteLine("Running. F9 = settings. Ctrl+C to exit.");
    Console.Out.Flush();

    WriteStartupLog(startupLogPath, "[BOOT] Creating RadarApp (OverlayWindow + Direct2D + ApiServer)...");
    bool processExited;
    string? scriptBeforeExit;
    using (var app = new RadarApp(processHandle, reader, slot, sharedAutoLogin, qaOptions.QaTestMode ? qaOptions : null))
    {
        activeApp = app;
        if (!string.IsNullOrWhiteSpace(pendingResumeScript))
        {
            app.ScheduleAutoResumeScript(pendingResumeScript);
            pendingResumeScript = null;
        }
        WriteStartupLog(startupLogPath, "[BOOT] RadarApp ready; entering main loop.");
        app.Run();
        processExited = app.ProcessExited;
        scriptBeforeExit = app.ScriptNameBeforeProcessExit;
        activeApp = null;
    }
    sharedAutoLogin.DetachLiveProviders();

    if (processExited && !exitRequested && !qaOptions.QaTestMode)
    {
        if (!string.IsNullOrWhiteSpace(scriptBeforeExit))
            pendingResumeScript = scriptBeforeExit;
        WriteStartupLog(startupLogPath, $"[BOOT] Attached PoE2 (PID {processHandle.ProcessId}) exited; auto-reattaching when PoE2 restarts...");
        Console.WriteLine($"PoE2 (PID {processHandle.ProcessId}) exited — returning to Standby Launcher to auto-reattach...");
        var autoCfg = sharedAutoLogin.GetSafeConfig();
        if (autoCfg.HasPassword && !sharedAutoLogin.GetStatus().Running)
        {
            var (alOk, alErr, _) = sharedAutoLogin.Start(dryRun: false);
            WriteStartupLog(startupLogPath, $"[BOOT] Auto-triggered AutoLogin after PoE2 exit (ok={alOk}, err={alErr}, resumeScript={pendingResumeScript ?? "none"})");
            Console.WriteLine($"[AUTO-LOGIN] 检测到游戏退出，已自动启动重连登录 (ok={alOk}, resume={pendingResumeScript ?? "none"})");
        }
        Thread.Sleep(500);
        continue;
    }
    break;
}

if (!qaOptions.QaTestMode)
{
    CleanupStaleHardlinks();
    SendInputNative.ReleaseOrphanedMouseButtonsOnStartup();
    AppDomain.CurrentDomain.ProcessExit += (_, _) => SendInputNative.ReleaseAll();
}
return 0;

static ProcessHandle? TryAttachSilently()
{
    try { return ProcessHandle.AttachToPoE(); }
    catch { return null; }
}

static void CleanupStaleHardlinks()
{
    try
    {
        var self = Environment.ProcessPath;
        var dir = Path.GetDirectoryName(self);
        if (self != null && dir != null)
        {
            foreach (var f in Directory.GetFiles(dir, "*.exe"))
            {
                var name = Path.GetFileNameWithoutExtension(f);
                if (!string.Equals(name, "Overlay", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(f, self, StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(f); } catch { }
                }
            }
        }
    }
    catch { }
}

static int RunOfflineTreeServer(int port)
{
    var configDir = Path.Combine(AppContext.BaseDirectory, "config");
    Directory.CreateDirectory(configDir);

    var settings = RadarSettings.Load(Path.Combine(configDir, "radar_settings.json"));
    var watched = new WatchedEntities(Path.Combine(configDir, "watched_entities.json"));
    var pathing = new PathingTargets(Path.Combine(configDir, "pathing_targets.json"));
    var autoRules = new AutoRuleEngine(Path.Combine(configDir, "auto_rules.json"));

    using var api = new ApiServer(
        state: () => RadarState.Empty,
        watched: watched,
        settings: settings,
        pathing: pathing,
        autoRules: autoRules,
        scripts: null,
        port: port);

    api.Start();
    Console.WriteLine($"PassiveTree offline server listening at http://localhost:{port}/passive-tree");

    using var stopEvent = new ManualResetEventSlim(false);
    void SignalStop()
    {
        try { stopEvent.Set(); } catch (ObjectDisposedException) { }
    }

    ConsoleCancelEventHandler onCancel = (_, e) =>
    {
        e.Cancel = true;
        SignalStop();
    };
    EventHandler onProcessExit = (_, _) => SignalStop();

    Console.CancelKeyPress += onCancel;
    AppDomain.CurrentDomain.ProcessExit += onProcessExit;
    try
    {
        stopEvent.Wait();
    }
    finally
    {
        Console.CancelKeyPress -= onCancel;
        AppDomain.CurrentDomain.ProcessExit -= onProcessExit;
    }

    return 0;
}

static int RunOfflineModesServer(int port, string? dataDir)
{
    string profilesDir;
    string settingsDir;
    if (!string.IsNullOrWhiteSpace(dataDir))
    {
        profilesDir = Path.GetFullPath(dataDir.Trim());
        settingsDir = Path.Combine(profilesDir, "_server_config");
    }
    else
    {
        var configDir = Path.Combine(AppContext.BaseDirectory, "config");
        profilesDir = Path.Combine(configDir, "run-profiles");
        settingsDir = configDir;
    }

    Directory.CreateDirectory(profilesDir);
    Directory.CreateDirectory(settingsDir);

    var settings = RadarSettings.Load(Path.Combine(settingsDir, "radar_settings.json"));
    var watched = new WatchedEntities(Path.Combine(settingsDir, "watched_entities.json"));
    var pathing = new PathingTargets(Path.Combine(settingsDir, "pathing_targets.json"));
    var autoRules = new AutoRuleEngine(Path.Combine(settingsDir, "auto_rules.json"));
    var buildRegistry = new BuildProfileRegistry(Path.Combine(AppContext.BaseDirectory, "config", "builds"));
    var runProfileStore = new RunProfileStore(profilesDir, buildRegistry);

    using var api = new ApiServer(
        state: () => RadarState.Empty,
        watched: watched,
        settings: settings,
        pathing: pathing,
        autoRules: autoRules,
        scripts: null,
        port: port,
        buildRegistry: buildRegistry,
        runProfileStore: runProfileStore);

    api.Start();
    Console.WriteLine($"Modes offline server listening at http://localhost:{port}/modes (dataDir: {profilesDir})");

    using var stopEvent = new ManualResetEventSlim(false);
    void SignalStop()
    {
        try { stopEvent.Set(); } catch (ObjectDisposedException) { }
    }

    ConsoleCancelEventHandler onCancel = (_, e) =>
    {
        e.Cancel = true;
        SignalStop();
    };
    EventHandler onProcessExit = (_, _) => SignalStop();

    Console.CancelKeyPress += onCancel;
    AppDomain.CurrentDomain.ProcessExit += onProcessExit;
    try
    {
        stopEvent.Wait();
    }
    finally
    {
        Console.CancelKeyPress -= onCancel;
        AppDomain.CurrentDomain.ProcessExit -= onProcessExit;
    }

    return 0;
}

static int RunRemoteInputWorker(string bind, int port, string token, bool restoreCursor)
{
    var normalizedBind = string.IsNullOrWhiteSpace(bind) ? "127.0.0.1" : bind.Trim();
    var listenerHost = normalizedBind is "0.0.0.0" or "*" ? "+" : normalizedBind;
    var prefix = $"http://{listenerHost}:{port}/";
    var connectHintHost = listenerHost == "+" ? "<VM_OR_SESSION_IP>" : normalizedBind;

    try { SetProcessDpiAwarenessContext(new nint(-4)); } catch { }

    var executor = new ForegroundNativeInput { RestoreCursorAfterClick = restoreCursor };
    RemoteInputWorkerServer server;
    try
    {
        server = new RemoteInputWorkerServer(prefix, executor, token);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"[INPUT-WORKER] Failed to start listener on {prefix}: {ex.Message}");
        if (listenerHost == "+")
            Console.Error.WriteLine("[INPUT-WORKER] Tip: binding to 0.0.0.0/* requires Administrator privileges or a netsh http add urlacl rule. For local loopback use --bind 127.0.0.1.");
        return 4;
    }

    using (server)
    {
        Console.WriteLine("============================================================");
        Console.WriteLine("POE2Radar Remote Input Worker / 远程隔离会话输入执行器");
        Console.WriteLine($"  Listening : {server.Prefix}");
        Console.WriteLine($"  Endpoint  : http://{connectHintHost}:{port}");
        Console.WriteLine($"  Health    : http://{connectHintHost}:{port}/input/health");
        Console.WriteLine($"  Mode      : {executor.Capabilities.Mode} (RestoreCursor={restoreCursor})");
        Console.WriteLine($"  AuthToken : {(string.IsNullOrWhiteSpace(token) ? "NONE (loopback/trusted LAN only)" : "ENABLED (X-Worker-Token)")}");
        Console.WriteLine("  Note      : Run inside VM (Hyper-V/VMware) or secondary RDP session for 0% host mouse/keyboard occupation.");
        Console.WriteLine("  Press Ctrl+C to stop / 按 Ctrl+C 停止");
        Console.WriteLine("============================================================");
        Console.Out.Flush();

        using var stopEvent = new ManualResetEventSlim(false);
        void SignalStop()
        {
            try { stopEvent.Set(); } catch (ObjectDisposedException) { }
        }

        ConsoleCancelEventHandler onCancel = (_, e) =>
        {
            e.Cancel = true;
            SignalStop();
        };
        EventHandler onProcessExit = (_, _) => SignalStop();

        Console.CancelKeyPress += onCancel;
        AppDomain.CurrentDomain.ProcessExit += onProcessExit;
        try
        {
            stopEvent.Wait();
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
            AppDomain.CurrentDomain.ProcessExit -= onProcessExit;
            try { executor.ReleaseAll(); } catch { }
            Console.WriteLine($"[INPUT-WORKER] Stopped cleanly (handled={server.HandledCount}).");
            Console.Out.Flush();
        }
    }

    return 0;
}

static string GenName()
{
    var rng = Random.Shared;
    var v = "eioau";
    var c = "bcdfghjklmnpqrstvwxyz";
    var parts = new List<string>();
    for (var w = 0; w < rng.Next(1, 3); w++)
    {
        var len = rng.Next(5, 9);
        var ch = new char[len];
        for (var i = 0; i < len; i++)
            ch[i] = (i % 2 == 0) ? c[rng.Next(c.Length)] : v[rng.Next(v.Length)];
        ch[0] = char.ToUpper(ch[0]);
        parts.Add(new string(ch));
    }
    return string.Join("", parts);
}

static QaHostOptions ParseQaHostOptions(string[] args)
{
    string? GetArg(string flag)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                return args[i + 1];
            if (args[i].StartsWith(flag + "=", StringComparison.OrdinalIgnoreCase))
                return args[i][(flag.Length + 1)..];
        }
        return null;
    }

    var qaTestMode = args.Any(a => string.Equals(a, "--qa-test-mode", StringComparison.OrdinalIgnoreCase));
    var offlineTestHost = args.Any(a => string.Equals(a, "--offline-test-host", StringComparison.OrdinalIgnoreCase));
    if (offlineTestHost) qaTestMode = true;

    var port = int.TryParse(GetArg("--port"), out var p) && p is >= 1 and <= 65535 ? p : 7777;
    var hbSec = int.TryParse(GetArg("--heartbeat-timeout-sec"), out var hb) && hb > 0 ? hb : 0;
    var stuckMs = int.TryParse(GetArg("--simulate-stuck-stop-ms"), out var st) && st > 0 ? st : 0;
    var termSideEffect = !string.Equals(GetArg("--terminate-on-side-effect"), "false", StringComparison.OrdinalIgnoreCase);

    var wl = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var wlRaw = GetArg("--whitelist-scripts");
    if (!string.IsNullOrWhiteSpace(wlRaw))
    {
        foreach (var item in wlRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            wl.Add(item);
    }

    return new QaHostOptions
    {
        QaTestMode = qaTestMode,
        OfflineTestHost = offlineTestHost,
        TerminateOnSideEffect = termSideEffect,
        Port = port,
        InstanceId = GetArg("--instance-id") ?? Guid.NewGuid().ToString("N")[..12],
        ShutdownEventName = GetArg("--shutdown-event") ?? "",
        AbortFlagPath = GetArg("--abort-flag") ?? "",
        HeartbeatFilePath = GetArg("--heartbeat-file") ?? "",
        HeartbeatTimeoutSec = hbSec,
        ScriptsDir = GetArg("--scripts-dir") ?? "",
        ScriptWhitelist = wl,
        OfflineScenarioName = GetArg("--scenario") ?? "act1_beira",
        SimulateStuckStopMs = stuckMs,
    };
}

static IDisposable? StartQaShutdownAndHeartbeatWatcher(QaHostOptions qa, Action onShutdown, Action? onAbortDetected = null)
{
    if (string.IsNullOrWhiteSpace(qa.ShutdownEventName)
        && string.IsNullOrWhiteSpace(qa.HeartbeatFilePath)
        && string.IsNullOrWhiteSpace(qa.AbortFlagPath))
        return null;

    var cts = new CancellationTokenSource();
    EventWaitHandle? shutdownEvent = null;
    if (!string.IsNullOrWhiteSpace(qa.ShutdownEventName))
    {
        // Local\ namespace restricts visibility to the current Windows user session.
        var evName = qa.ShutdownEventName.StartsWith("Local\\", StringComparison.OrdinalIgnoreCase)
            ? qa.ShutdownEventName
            : "Local\\" + qa.ShutdownEventName;
        shutdownEvent = new EventWaitHandle(false, EventResetMode.ManualReset, evName);
    }

    var watcher = new Thread(() =>
    {
        var abortTriggered = false;
        while (!cts.IsCancellationRequested)
        {
            if (shutdownEvent is not null && shutdownEvent.WaitOne(100))
            {
                Console.WriteLine($"[QA] Received local user shutdown signal ({qa.ShutdownEventName}).");
                Console.Out.Flush();
                onShutdown();
                return;
            }

            if (!abortTriggered && !string.IsNullOrWhiteSpace(qa.AbortFlagPath) && File.Exists(qa.AbortFlagPath))
            {
                abortTriggered = true;
                Console.WriteLine($"[QA] Persistent abort flag detected: {qa.AbortFlagPath}");
                Console.Out.Flush();
                onAbortDetected?.Invoke();
            }

            if (qa.HeartbeatTimeoutSec > 0 && !string.IsNullOrWhiteSpace(qa.HeartbeatFilePath))
            {
                try
                {
                    var stale = !File.Exists(qa.HeartbeatFilePath)
                        || (DateTime.UtcNow - File.GetLastWriteTimeUtc(qa.HeartbeatFilePath)).TotalSeconds > qa.HeartbeatTimeoutSec;
                    if (stale)
                    {
                        Console.WriteLine($"[QA] Controller heartbeat timeout ({qa.HeartbeatTimeoutSec}s) — triggering safe shutdown.");
                        Console.Out.Flush();
                        onAbortDetected?.Invoke();
                        onShutdown();
                        return;
                    }
                }
                catch { }
            }

            if (shutdownEvent is null)
                Thread.Sleep(100);
        }
    })
    { IsBackground = true, Name = "QaShutdownWatcher" };
    watcher.Start();

    return new QaWatcherDisposable(cts, shutdownEvent);
}

static int RunOfflineQaTestHost(QaHostOptions qa)
{
    var baseDir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
    var tempConfigDir = Path.Combine(baseDir, "_qa_runtime_config");
    Directory.CreateDirectory(tempConfigDir);
    var scriptsDir = !string.IsNullOrWhiteSpace(qa.ScriptsDir)
        ? qa.ScriptsDir
        : Path.Combine(tempConfigDir, "scripts");
    Directory.CreateDirectory(scriptsDir);

    var scenario = SimScenarios.ClearfellCampaign();
    var simRuntime = new OfflineSimulatorRuntime(scenario) { AutoRulesEnabled = false };
    var scriptStorage = new ScriptStorage(scriptsDir);
    using var scriptEngine = new ScriptEngine(simRuntime, scriptStorage, qa);

    var settings = RadarSettings.Load(Path.Combine(tempConfigDir, "radar_settings.json"));
    var watched = new WatchedEntities(Path.Combine(tempConfigDir, "watched_entities.json"));
    var pathing = new PathingTargets(Path.Combine(tempConfigDir, "pathing_targets.json"));
    var autoRules = new AutoRuleEngine(Path.Combine(tempConfigDir, "auto_rules.json")) { Enabled = false };

    RadarState BuildSimRadarState()
    {
        var snap = simRuntime.GetSnapshot();
        return new RadarState(
            InGame: snap.InGame,
            AreaHash: snap.AreaHash,
            AreaLevel: snap.AreaLevel,
            MapVisible: snap.MapVisible,
            Zoom: 1f,
            Player: snap.PlayerGrid,
            Entities: snap.Entities,
            Landmarks: snap.Landmarks,
            HpPct: snap.Vitals?.HpPct ?? 100f,
            ManaPct: snap.Vitals?.ManaPct ?? 100f,
            AutoFlask: autoRules.Enabled,
            FlaskNote: "qa-offline",
            AreaCode: snap.AreaCode,
            CharName: snap.PlayerName,
            CharLevel: snap.PlayerLevel,
            EsPct: snap.Vitals?.EsPct ?? 0f,
            ExploredCount: snap.ExploredCount,
            NpcDialog: snap.NpcDialog,
            Quests: snap.Quests);
    }

    using var api = new ApiServer(
        state: BuildSimRadarState,
        watched: watched,
        settings: settings,
        pathing: pathing,
        autoRules: autoRules,
        scripts: scriptEngine,
        port: qa.Port,
        qaOptions: qa);

    try
    {
        api.Start();
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"[QA-OFFLINE-HOST] Failed to bind port {qa.Port}: {ex.Message}");
        return 4;
    }

    Console.WriteLine($"[QA-OFFLINE-HOST] Ready instance={qa.InstanceId} pid={Environment.ProcessId} port={qa.Port} scripts={scriptsDir}");
    Console.Out.Flush();

    using var stopEvent = new ManualResetEventSlim(false);
    void SignalStop()
    {
        try { stopEvent.Set(); } catch (ObjectDisposedException) { }
    }

    ConsoleCancelEventHandler onCancel = (_, e) => { e.Cancel = true; SignalStop(); };
    Console.CancelKeyPress += onCancel;

    using var watcher = StartQaShutdownAndHeartbeatWatcher(
        qa,
        onShutdown: SignalStop,
        onAbortDetected: () => { try { scriptEngine.StopVerified(1500); } catch { } });

    try
    {
        stopEvent.Wait();
    }
    finally
    {
        Console.CancelKeyPress -= onCancel;
        var stopRes = scriptEngine.StopVerified(1500);
        Console.WriteLine($"[QA-OFFLINE-HOST] Shutting down instance={qa.InstanceId} workerExited={stopRes.WorkerExited}");
        Console.Out.Flush();
    }

    return 0;
}

static void DisableConsoleQuickEdit()
{
    try
    {
        var stdin = GetStdHandle(-10); // STD_INPUT_HANDLE
        if (stdin == 0 || stdin == -1) return;
        if (!GetConsoleMode(stdin, out var mode)) return;
        // Disable ENABLE_QUICK_EDIT_MODE (0x0040) so clicking the console window never freezes stdout.
        mode &= ~0x0040u;
        mode |= 0x0080u; // ENABLE_EXTENDED_FLAGS
        SetConsoleMode(stdin, mode);
    }
    catch { }
}

static void ResetStartupLog(string path)
{
    try { File.WriteAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [PID {Environment.ProcessId}] === Startup ==={Environment.NewLine}"); }
    catch { }
}

static void WriteStartupLog(string path, string message)
{
    try { File.AppendAllText(path, $"[{DateTime.Now:HH:mm:ss.fff}] [PID {Environment.ProcessId}] {message}{Environment.NewLine}"); }
    catch { }
}

[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
static extern bool CreateHardLink(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

[DllImport("kernel32.dll", SetLastError = true)]
static extern nint GetStdHandle(int nStdHandle);

[DllImport("kernel32.dll", SetLastError = true)]
[return: MarshalAs(UnmanagedType.Bool)]
static extern bool GetConsoleMode(nint hConsoleHandle, out uint lpMode);

[DllImport("kernel32.dll", SetLastError = true)]
[return: MarshalAs(UnmanagedType.Bool)]
static extern bool SetConsoleMode(nint hConsoleHandle, uint dwMode);

[DllImport("user32.dll", SetLastError = true)]
[return: MarshalAs(UnmanagedType.Bool)]
static extern bool SetProcessDpiAwarenessContext(nint value);

sealed class QaWatcherDisposable(CancellationTokenSource cts, EventWaitHandle? ev) : IDisposable
{
    public void Dispose()
    {
        try { cts.Cancel(); } catch { }
        try { cts.Dispose(); } catch { }
        try { ev?.Dispose(); } catch { }
    }
}
