using Jint;
using Jint.Runtime;

namespace POE2Radar.Overlay.Scripting;

public sealed record ScriptLogEntry(string Time, string Message);

public sealed record ScriptStatus(
    bool Running,
    string ScriptName,
    string Step,
    bool DryRun,
    double ElapsedSec,
    string? LastError,
    IReadOnlyList<ScriptLogEntry> Logs);

/// <summary>
/// Manages execution of JavaScript campaign/automation scripts on a dedicated cancellable
/// background thread using Jint. Guarantees immediate cancellation (even for infinite loops)
/// and full key/mouse release on stop or failure.
/// </summary>
public sealed class ScriptEngine : IDisposable
{
    private const int MaxLogs = 250;

    private readonly IScriptRuntime _runtime;
    private readonly ScriptStorage _storage;
    private readonly object _lock = new();
    private readonly Queue<ScriptLogEntry> _logs = new();

    private CancellationTokenSource? _cts;
    private Thread? _worker;
    private volatile bool _running;
    private string _scriptName = "";
    private string _step = "";
    private bool _dryRun;
    private DateTime _startedAt;
    private string? _lastError;

    public ScriptStorage Storage => _storage;
    public bool IsRunning => _running;
    public string CurrentScriptName => _scriptName;
    public string CurrentStep => _step;

    public ScriptEngine(IScriptRuntime runtime, ScriptStorage storage)
    {
        _runtime = runtime;
        _storage = storage;
    }

    public bool RunFile(string name, bool dryRun = false)
    {
        var code = _storage.Read(name);
        if (code == null)
        {
            AppendLog($"[ERROR] 未找到脚本文件: {name}");
            _lastError = $"Script not found: {name}";
            return false;
        }
        return RunCode(code, name, dryRun);
    }

    public bool RunCode(string code, string name = "<inline>", bool dryRun = false)
    {
        Stop();

        lock (_lock)
        {
            _cts = new CancellationTokenSource();
            _running = true;
            _scriptName = name;
            _step = dryRun ? "模拟运行中..." : "启动中...";
            _dryRun = dryRun;
            _startedAt = DateTime.UtcNow;
            _lastError = null;
        }

        AppendLog($"=== 启动脚本 [{name}]{(dryRun ? " (DRY-RUN 模拟模式)" : "")} ===");

        var ct = _cts.Token;
        _worker = new Thread(() => ExecuteWorker(code, name, dryRun, ct))
        {
            IsBackground = true,
            Name = $"ScriptWorker:{name}",
        };
        _worker.Start();
        return true;
    }

    public void Stop()
    {
        Thread? workerToJoin;
        lock (_lock)
        {
            if (_cts == null) return;
            try { _cts.Cancel(); } catch { }
            workerToJoin = _worker;
        }

        if (workerToJoin != null && workerToJoin != Thread.CurrentThread && workerToJoin.IsAlive)
            workerToJoin.Join(1500);

        _runtime.Input.ReleaseAll();
        _runtime.SetScriptPathHighlight(null, null);

        lock (_lock)
        {
            _cts?.Dispose();
            _cts = null;
            _worker = null;
            if (_running)
            {
                _running = false;
                _step = "已停止";
            }
        }
    }

    /// <summary>Wait for the currently running script to complete (primarily for tests).</summary>
    public bool WaitForExit(int timeoutMs = 10000)
    {
        Thread? w;
        lock (_lock) w = _worker;
        return w == null || w.Join(timeoutMs);
    }

    public ScriptStatus GetStatus()
    {
        lock (_lock)
        {
            var elapsed = _running ? (DateTime.UtcNow - _startedAt).TotalSeconds : 0.0;
            return new ScriptStatus(
                Running: _running,
                ScriptName: _scriptName,
                Step: _step,
                DryRun: _dryRun,
                ElapsedSec: Math.Round(elapsed, 1),
                LastError: _lastError,
                Logs: _logs.ToArray());
        }
    }

    public void ClearLogs()
    {
        lock (_lock) _logs.Clear();
    }

    private void ExecuteWorker(string code, string name, bool dryRun, CancellationToken ct)
    {
        try
        {
            var api = new ScriptHostApi(
                _runtime,
                _storage,
                AppendLog,
                step => { lock (_lock) _step = step; },
                dryRun,
                ct);

            var engine = new Engine(opts =>
            {
                opts.CancellationToken(ct);
                opts.LimitRecursion(64);
                opts.LimitMemory(64_000_000);
            });
            api.BindEngine(engine);

            engine.SetValue("log", new Action<object?>(api.Log));
            engine.SetValue("sleep", new Action<int>(api.Sleep));
            engine.SetValue("waitUntil", new Func<Jint.Native.JsValue, int, int, bool>(api.WaitUntil));
            engine.SetValue("isRunning", new Func<bool>(api.IsRunning));

            engine.SetValue("game", api.Game);
            engine.SetValue("player", api.Player);
            engine.SetValue("world", api.World);
            engine.SetValue("nav", api.Nav);
            engine.SetValue("combat", api.Combat);
            engine.SetValue("input", api.Input);
            engine.SetValue("script", api.Script);

            engine.Execute(code);
            AppendLog($"=== 脚本 [{name}] 正常结束 ===");
            lock (_lock) _step = "已完成";
        }
        catch (OperationCanceledException)
        {
            AppendLog($"=== 脚本 [{name}] 已中止 ===");
            lock (_lock) _step = "已中止";
        }
        catch (ExecutionCanceledException)
        {
            AppendLog($"=== 脚本 [{name}] 已强制中止 ===");
            lock (_lock) _step = "已中止";
        }
        catch (JavaScriptException jsEx)
        {
            var msg = $"JS 错误 (行 {jsEx.Location.Start.Line}): {jsEx.Message}";
            AppendLog($"[ERROR] {msg}");
            lock (_lock) { _lastError = msg; _step = "异常终止"; }
        }
        catch (Exception ex)
        {
            var msg = $"{ex.GetType().Name}: {ex.Message}";
            AppendLog($"[ERROR] {msg}");
            lock (_lock) { _lastError = msg; _step = "异常终止"; }
        }
        finally
        {
            if (!dryRun) _runtime.Input.ReleaseAll();
            _runtime.SetScriptPathHighlight(null, null);
            lock (_lock) _running = false;
        }
    }

    private void AppendLog(string message)
    {
        var ts = DateTime.Now.ToString("HH:mm:ss");
        Console.WriteLine($"[Script {ts}] {message}");
        lock (_lock)
        {
            _logs.Enqueue(new ScriptLogEntry(ts, message));
            while (_logs.Count > MaxLogs) _logs.Dequeue();
        }
    }

    public void Dispose()
    {
        Stop();
    }
}
