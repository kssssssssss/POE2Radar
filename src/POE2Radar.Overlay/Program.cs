using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using POE2Radar.Core;
using POE2Radar.Core.BuildEngine;
using POE2Radar.Core.Modes;
using POE2Radar.Overlay;
using POE2Radar.Overlay.Automation;
using POE2Radar.Overlay.Web;

Console.OutputEncoding = Encoding.UTF8;

if (args.Contains("--selftest-offline"))
    return POE2Radar.Overlay.Scripting.ScriptSelfTest.RunOfflineAll();

if (args.Contains("--selftest"))
    return POE2Radar.Overlay.Scripting.ScriptSelfTest.RunAll();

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

// ── Self-relaunch with random process name ──
if (!args.Contains("--launched"))
{
    var currentExe = Environment.ProcessPath;
    if (currentExe != null)
    {
        var currentDir = Path.GetDirectoryName(currentExe)!;
        var randomName = GenName() + ".exe";
        var targetExe = Path.Combine(currentDir, randomName);

        try
        {
            if (!File.Exists(targetExe))
                CreateHardLink(targetExe, currentExe, IntPtr.Zero);

            var psi = new ProcessStartInfo(targetExe, "--launched")
            {
                UseShellExecute = false,
                WorkingDirectory = currentDir,
            };
            Process.Start(psi);
            return 0;
        }
        catch
        {
            // hardlink failed, just run directly
        }
    }
}

try { SetProcessDpiAwarenessContext(new nint(-4)); } catch { }
Application.EnableVisualStyles();
Application.SetCompatibleTextRenderingDefault(false);
Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

var myName = Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "Radar");
Console.Title = myName;
Console.WriteLine(myName);
Console.WriteLine(new string('=', myName.Length));

CleanupStaleHardlinks();

var exitRequested = false;
RadarApp? activeApp = null;
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    exitRequested = true;
    activeApp?.RequestShutdown();
};

var exeDir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
var sharedConfigDir = Path.Combine(exeDir, "config");
Directory.CreateDirectory(sharedConfigDir);
using var sharedAutoLogin = new AutoLoginService(
    AutoLoginConfig.Load(Path.Combine(sharedConfigDir, "auto_login.json")),
    new LiveAutoLoginHost());

ProcessHandle? process = TryAttachSilently();
if (process is null)
{
    // Standby Launcher Mode: keep Web Dashboard + Auto-Login live on http://localhost:7777
    // so the user can launch PoE2 directly from the UI and auto-attach seamlessly once started.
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
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Standby API server failed: {ex.Message}");
    }

    while (!exitRequested && process is null)
    {
        Thread.Sleep(500);
        process = TryAttachSilently();
    }

    if (exitRequested || process is null)
    {
        CleanupStaleHardlinks();
        return 0;
    }

    // Give freshly started PoE2 a moment to initialize GameState before resolving AOB.
    Console.WriteLine($"Detected {process.ProcessName} (PID {process.ProcessId}), resolving GameState...");
    var readerInit = new MemoryReader(process);
    nint slotInit = 0;
    for (var attempt = 0; attempt < 60 && !exitRequested && slotInit == 0; attempt++)
    {
        slotInit = Bootstrap.ResolveGameStateSlot(process, readerInit);
        if (slotInit == 0) Thread.Sleep(500);
    }
    if (exitRequested || slotInit == 0)
    {
        process.Dispose();
        CleanupStaleHardlinks();
        return exitRequested ? 0 : 2;
    }

    standbyApi.Dispose();
    using var procHandle = process;
    Console.WriteLine($"Attached to {procHandle.ProcessName} (PID {procHandle.ProcessId})");
    Console.WriteLine("Running. F9 = settings. Ctrl+C to exit.");
    using var appFromStandby = new RadarApp(procHandle, readerInit, slotInit, sharedAutoLogin);
    activeApp = appFromStandby;
    appFromStandby.Run();
    CleanupStaleHardlinks();
    return 0;
}

using var processHandle = process;
Console.WriteLine($"Attached to {process.ProcessName} (PID {process.ProcessId})");

var reader = new MemoryReader(process);
var slot = Bootstrap.ResolveGameStateSlot(process, reader);
if (slot == 0) return 2;

Console.WriteLine();
Console.WriteLine("Running. F9 = settings. Ctrl+C to exit.");

using var app = new RadarApp(process, reader, slot, sharedAutoLogin);
activeApp = app;
app.Run();

CleanupStaleHardlinks();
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

[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
static extern bool CreateHardLink(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

[DllImport("user32.dll", SetLastError = true)]
[return: MarshalAs(UnmanagedType.Bool)]
static extern bool SetProcessDpiAwarenessContext(nint value);
