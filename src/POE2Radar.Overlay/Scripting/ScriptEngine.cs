using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jint;
using Jint.Native;
using Jint.Runtime;
using Jint.Runtime.Debugger;
using POE2Radar.Core.Combat;
using POE2Radar.Overlay.Combat;
using POE2Radar.Overlay.Input;

namespace POE2Radar.Overlay.Scripting;

public sealed record ScriptLogEntry(string Time, string Message);

public sealed record DebugVariable(string Scope, string Name, string Type, string Value);

public sealed record DebugFrame(string FunctionName, int Line, int Column);

public sealed record DebugEvalResult(bool Ok, string Value, string? Error);

public sealed record ScriptSyntaxCheck(bool Ok, int Line, int Column, string? Error);

public sealed record ScriptStopResult(bool WorkerExited, bool TimedOut, long SessionId, bool WorkerStillAlive);

public sealed record ScriptStatus(
    bool Running,
    string ScriptName,
    string Step,
    bool DryRun,
    bool DebugMode,
    bool Paused,
    int CurrentLine,
    int ErrorLine,
    double ElapsedSec,
    string? LastError,
    IReadOnlyList<int> Breakpoints,
    IReadOnlyList<DebugVariable> Variables,
    IReadOnlyList<DebugFrame> CallStack,
    IReadOnlyList<ScriptLogEntry> Logs,
    long SessionId = 0,
    string State = "Idle",
    int DryRunActionCount = 0,
    string InstanceId = "",
    string ScriptSha256 = "",
    bool WorkerAlive = false,
    bool StopConfirmed = true,
    IReadOnlyList<SideEffectInterception>? BlockedSideEffects = null);

/// <summary>
/// Manages execution &amp; interactive step-debugging of JavaScript campaign/automation scripts
/// on a dedicated cancellable background thread using Jint 4, backed by isolated <see cref="ScriptSession"/>s.
/// Supports line breakpoints, <c>debugger;</c>, Pause/Continue/StepOver/StepInto/StepOut,
/// live local variable + call-stack inspection, syntax validation, and REPL expression evaluation.
/// </summary>
public sealed class ScriptEngine : IDisposable
{
    private const int MaxLogs = 250;
    private const int MaxRecentSessions = 20;

    private readonly IScriptRuntime _runtime;
    private readonly ScriptStorage _storage;
    private readonly object _lock = new();
    private readonly object _lifecycleLock = new();
    private readonly Queue<ScriptLogEntry> _logs = new();
    private readonly HashSet<int> _breakpoints = new();
    private readonly Dictionary<int, string> _conditionalBreakpoints = new();
    private readonly Queue<ScriptSessionSummary> _recentSessions = new();

    private long _nextSessionId;
    private ScriptSession? _activeSession;
    private CombatSessionState? _activeCombatSession;
    private ScriptSessionSummary? _lastSummary;
    private string? _lastPreStartError;
    private string _lastScriptSha256 = "";
    private bool _lastStopConfirmed = true;
    private IReadOnlyList<SideEffectInterception> _lastBlockedSideEffects = Array.Empty<SideEffectInterception>();
    private IReadOnlyList<DryRunAction> _lastDryRunActions = Array.Empty<DryRunAction>();
    private IReadOnlyList<CombatDecisionTrace> _lastCombatTraces = Array.Empty<CombatDecisionTrace>();
    private IReadOnlyList<string> _lastUnknownVisualTelemetry = Array.Empty<string>();
    private readonly QaHostOptions? _qaOptions;
    private readonly CombatConfigHub _combatHub;
    private readonly InputArbiter? _sharedArbiter;
    private readonly Func<bool, (bool Ok, string? Error)>? _triggerAutoLogin;
    private readonly Func<bool>? _isAutoLoginRunning;

    public ScriptStorage Storage => _storage;
    public CombatConfigHub CombatHub => _combatHub;
    public IReadOnlyList<CombatDecisionTrace> LastCombatTraces { get { lock (_lock) return _lastCombatTraces; } }
    public string InstanceId => _qaOptions?.InstanceId ?? "";

    public bool IsRunning
    {
        get { lock (_lock) return _activeSession is { IsActive: true }; }
    }

    public bool IsPaused
    {
        get { lock (_lock) return _activeSession?.State == ScriptSessionState.Paused; }
    }

    public bool IsDryRun
    {
        get { lock (_lock) return _activeSession is { IsActive: true, DryRun: true }; }
    }

    public string CurrentScriptName
    {
        get { lock (_lock) return _activeSession?.ScriptName ?? _lastSummary?.ScriptName ?? ""; }
    }

    public string CurrentStep
    {
        get { lock (_lock) return _activeSession?.Step ?? _lastSummary?.LastStep ?? ""; }
    }

    public ScriptEngine(
        IScriptRuntime runtime,
        ScriptStorage storage,
        QaHostOptions? qaOptions = null,
        CombatConfigHub? combatHub = null,
        InputArbiter? sharedArbiter = null,
        Func<bool, (bool Ok, string? Error)>? triggerAutoLogin = null,
        Func<bool>? isAutoLoginRunning = null)
    {
        _runtime = runtime;
        _storage = storage;
        _qaOptions = qaOptions;
        _combatHub = combatHub ?? CombatConfigHub.CreateIsolated(Path.Combine(storage.ScriptsDirectory, "_combat_hub"));
        _sharedArbiter = sharedArbiter;
        _triggerAutoLogin = triggerAutoLogin;
        _isAutoLoginRunning = isAutoLoginRunning;
    }

    public string? GetRunningNonDryRunScriptFileName()
    {
        lock (_lock)
        {
            if (_activeSession is { IsActive: true, DryRun: false } s
                && !string.IsNullOrWhiteSpace(s.ScriptName)
                && !s.ScriptName.StartsWith("<", StringComparison.Ordinal))
                return s.ScriptName;
            return null;
        }
    }

    public void SetBreakpoints(IEnumerable<int> lines)
    {
        lock (_lock)
        {
            _breakpoints.Clear();
            foreach (var l in lines)
                if (l > 0) _breakpoints.Add(l);
            if (_conditionalBreakpoints.Count > 0)
            {
                var stale = _conditionalBreakpoints.Keys.Where(k => !_breakpoints.Contains(k)).ToArray();
                foreach (var k in stale)
                    _conditionalBreakpoints.Remove(k);
            }
        }
    }

    public void SetConditionalBreakpoint(int line, string? condition = null)
    {
        if (line <= 0) return;
        lock (_lock)
        {
            _breakpoints.Add(line);
            if (!string.IsNullOrWhiteSpace(condition))
                _conditionalBreakpoints[line] = condition.Trim();
            else
                _conditionalBreakpoints.Remove(line);
        }
    }

    public bool RemoveConditionalBreakpoint(int line)
    {
        lock (_lock)
        {
            var removed = _breakpoints.Remove(line);
            removed |= _conditionalBreakpoints.Remove(line);
            return removed;
        }
    }

    public IReadOnlyDictionary<int, string> GetConditionalBreakpoints()
    {
        lock (_lock)
            return new Dictionary<int, string>(_conditionalBreakpoints);
    }

    public IReadOnlyList<CombatDecisionTrace> GetCurrentOrLastCombatTraces()
    {
        CombatSessionState? active;
        IReadOnlyList<CombatDecisionTrace> fallback;
        lock (_lock)
        {
            active = _activeCombatSession;
            fallback = _lastCombatTraces;
        }
        if (active is null) return fallback;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            try { return active.SnapshotTraces(); }
            catch { }
        }
        return fallback;
    }

    public IReadOnlyList<string> GetCurrentOrLastUnknownVisualTelemetry()
    {
        CombatSessionState? active;
        IReadOnlyList<string> fallback;
        lock (_lock)
        {
            active = _activeCombatSession;
            fallback = _lastUnknownVisualTelemetry;
        }
        if (active is null) return fallback;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            try { return active.UnknownVisualTelemetryEvents.ToArray(); }
            catch { }
        }
        return fallback;
    }

    public bool RunFile(string name, bool dryRun = false, bool debugMode = false, IEnumerable<int>? breakpoints = null, bool pauseOnEntry = false)
    {
        var code = _storage.Read(name);
        if (code == null)
        {
            AppendLog($"[ERROR] 未找到脚本文件: {name}");
            lock (_lock) _lastPreStartError = $"Script not found: {name}";
            return false;
        }
        return RunCode(code, name, dryRun, debugMode, breakpoints, pauseOnEntry);
    }

    public bool RunCode(
        string code,
        string name = "<inline>",
        bool dryRun = false,
        bool debugMode = false,
        IEnumerable<int>? breakpoints = null,
        bool pauseOnEntry = false)
    {
        lock (_lifecycleLock)
        {
            Stop();

            if (!dryRun && !_combatHub.TryAcquireDriver("ScriptEngine", out var owner))
            {
                var err = $"Cannot start ScriptEngine while {owner} is actively driving the character";
                AppendLog($"[ERROR] {err}");
                lock (_lock) _lastPreStartError = err;
                return false;
            }

            if (breakpoints != null) SetBreakpoints(breakpoints);

            var safeCode = code ?? "";
            var staticCheck = ValidateSyntax(safeCode);
            if (!staticCheck.Ok)
            {
                var err = $"脚本预检失败 (行 {staticCheck.Line}, 列 {staticCheck.Column}): {staticCheck.Error}";
                AppendLog($"[ERROR] {err}");
                lock (_lock) _lastPreStartError = err;
                return false;
            }
            var sha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(safeCode)));
            var testGuard = _qaOptions is { QaTestMode: true }
                ? new ScriptTestGuard(enabled: true, terminateOnFirstViolation: _qaOptions.TerminateOnSideEffect)
                : null;
            var sessionId = Interlocked.Increment(ref _nextSessionId);
            var session = new ScriptSession(
                sessionId: sessionId,
                scriptName: name,
                dryRun: dryRun,
                debugMode: debugMode,
                pauseOnEntry: pauseOnEntry,
                dryRunLog: AppendLog,
                startedAtUtc: _runtime.Clock.UtcNow,
                utcNow: () => _runtime.Clock.UtcNow,
                scriptSha256: sha,
                testGuard: testGuard);

            var worker = new Thread(() => ExecuteWorker(session, safeCode))
            {
                IsBackground = true,
                Name = $"ScriptWorker:{name}#{sessionId}",
            };
            session.Worker = worker;

            lock (_lock)
            {
                _lastPreStartError = null;
                _activeSession = session;
            }

            var modeTag = (debugMode, dryRun) switch
            {
                (true, true)   => " (DEBUG + DRY-RUN 模拟调试)",
                (true, false)  => " (DEBUG 实时调试)",
                (false, true)  => " (DRY-RUN 模拟模式)",
                (false, false) => "",
            };
            AppendLog($"=== 启动脚本 [{name}]{modeTag} ===");

            worker.Start();
            return true;
        }
    }

    public void Pause()
    {
        lock (_lock)
        {
            if (_activeSession is { IsActive: true, DebugMode: true } session)
                session.PauseRequested = true;
        }
    }

    public void Continue() => SignalDebugCommand(ScriptDebugCommand.Continue);
    public void StepOver() => SignalDebugCommand(ScriptDebugCommand.StepOver);
    public void StepInto() => SignalDebugCommand(ScriptDebugCommand.StepInto);
    public void StepOut()  => SignalDebugCommand(ScriptDebugCommand.StepOut);

    private void SignalDebugCommand(ScriptDebugCommand cmd)
    {
        ScriptSession? session;
        lock (_lock)
        {
            session = _activeSession;
            if (session == null || !session.IsActive || !session.DebugMode) return;
            session.PauseRequested = false;
            session.NextCommand = cmd;
            if (cmd == ScriptDebugCommand.Continue)
            {
                session.LastPausedLine = -1;
                session.LastPausedColumn = -1;
            }
        }
        session.WakeDebugger();
    }

    /// <summary>
    /// Evaluate a JavaScript expression. When the debugger is paused, evaluates inside the paused
    /// call frame (seeing all local/closure variables). Otherwise evaluates against live game APIs
    /// in a safe short-lived sandbox (dry-run by default).
    /// </summary>
    public DebugEvalResult Evaluate(string expression, bool allowInput = false)
    {
        if (string.IsNullOrWhiteSpace(expression))
            return new DebugEvalResult(false, "", "Empty expression");

        // 1) If paused in debugger, dispatch evaluation onto the paused worker thread
        ScriptEvalRequest? req = null;
        lock (_lock)
        {
            if (_activeSession is { State: ScriptSessionState.Paused } session)
                req = session.TryEnqueueEval(expression);
        }
        if (req != null)
        {
            return req.WaitResult(3000)
                ?? new DebugEvalResult(false, "", "Evaluation timed out while paused");
        }

        // 2) Otherwise run a one-shot REPL evaluation against live game state
        try
        {
            using var cts = new CancellationTokenSource(3000);
            var logs = new List<string>();
            var api = new ScriptHostApi(
                _runtime, _storage,
                m => logs.Add(m),
                _ => { },
                dryRun: !allowInput,
                cts.Token,
                combatHub: _combatHub,
                sharedArbiter: _sharedArbiter);

            var engine = new Engine(opts =>
            {
                opts.CancellationToken(cts.Token);
                opts.LimitRecursion(32);
                // Jint checks LimitMemory against process-wide CLR heap (GC.GetTotalMemory), which exceeds 128 MB
                // during long Overlay sessions; raise headroom to 1 GB so eval never false-trips on normal runtime heap.
                opts.LimitMemory(1_024_000_000);
            });
            BindHostApi(engine, api);

            var val = engine.Evaluate(expression);
            var formatted = FormatJsValue(engine, val);
            if (logs.Count > 0)
                formatted = string.Join("\n", logs) + (formatted == "undefined" ? "" : "\n=> " + formatted);
            return new DebugEvalResult(true, formatted, null);
        }
        catch (JavaScriptException jsEx)
        {
            return new DebugEvalResult(false, "", $"JS 错误 (行 {jsEx.Location.Start.Line}): {jsEx.Message}");
        }
        catch (Exception ex)
        {
            return new DebugEvalResult(false, "", $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>Validate JavaScript syntax without executing the script.</summary>
    public static ScriptSyntaxCheck ValidateSyntax(string code)
    {
        try
        {
            var prepared = Engine.PrepareScript(code ?? "");
            if (prepared.Program is not null)
            {
                var apiError = ScriptApiValidator.ValidateHostApiCalls(prepared.Program);
                if (apiError is not null)
                    return apiError;
            }
            return new ScriptSyntaxCheck(true, 0, 0, null);
        }
        catch (Acornima.ParseErrorException parseEx)
        {
            return new ScriptSyntaxCheck(false, parseEx.LineNumber, parseEx.Column, parseEx.Description ?? parseEx.Message);
        }
        catch (JavaScriptException jsEx)
        {
            return new ScriptSyntaxCheck(false, jsEx.Location.Start.Line, jsEx.Location.Start.Column, jsEx.Message);
        }
        catch (Exception ex)
        {
            if (ex.InnerException is Acornima.ParseErrorException innerParse)
                return new ScriptSyntaxCheck(false, innerParse.LineNumber, innerParse.Column, innerParse.Description ?? innerParse.Message);
            var m = System.Text.RegularExpressions.Regex.Match(ex.Message, @"\((\d+):(\d+)\)");
            var ln = m.Success && int.TryParse(m.Groups[1].Value, out var l) ? l : 1;
            var col = m.Success && int.TryParse(m.Groups[2].Value, out var c) ? c : 1;
            return new ScriptSyntaxCheck(false, ln, col, ex.Message);
        }
    }

    public void Stop() => StopVerified(1500);

    /// <summary>
    /// Cancels the active script and waits for real worker-thread completion.
    /// Never clears the active session or reports stop confirmed while the worker thread is still alive.
    /// </summary>
    public ScriptStopResult StopVerified(int joinTimeoutMs = 1500)
    {
        ScriptSession? session;
        Thread? workerToJoin;
        lock (_lock)
        {
            session = _activeSession;
            if (session == null)
                return new ScriptStopResult(WorkerExited: true, TimedOut: false, SessionId: 0, WorkerStillAlive: false);
            if (session.IsActive)
                session.State = ScriptSessionState.Stopping;
            workerToJoin = session.Worker;
        }

        session.CancelAndWakePendingEval();

        var exited = true;
        if (workerToJoin != null && workerToJoin != Thread.CurrentThread)
        {
            exited = session.WorkerExited.Wait(Math.Max(50, joinTimeoutMs));
            if (exited && workerToJoin.IsAlive)
                exited = workerToJoin.Join(250);
        }

        if (!session.DryRun)
            _runtime.Input.ReleaseAll();
        _runtime.SetScriptPathHighlight(null, null);

        var stillAlive = workerToJoin != null && workerToJoin != Thread.CurrentThread && workerToJoin.IsAlive;
        if (!exited || stillAlive)
        {
            lock (_lock)
            {
                if (ReferenceEquals(_activeSession, session))
                {
                    session.StopConfirmed = false;
                    session.Step = "停止超时（工作线程仍在运行）";
                    _lastStopConfirmed = false;
                }
            }
            AppendLog($"[STOP-TIMEOUT] 会话 #{session.SessionId} 工作线程在 {joinTimeoutMs}ms 内未退出，拒绝谎报已停止");
            return new ScriptStopResult(WorkerExited: false, TimedOut: true, SessionId: session.SessionId, WorkerStillAlive: true);
        }

        lock (_lock)
        {
            session.StopConfirmed = true;
            _lastStopConfirmed = true;
            if (ReferenceEquals(_activeSession, session))
            {
                session.Step = "已停止";
                session.MarkEnded(ScriptSessionState.Cancelled, _runtime.Clock.UtcNow);
                RecordFinishedSessionLocked(session);
                _activeSession = null;
            }
        }
        return new ScriptStopResult(WorkerExited: true, TimedOut: false, SessionId: session.SessionId, WorkerStillAlive: false);
    }

    /// <summary>Wait for the currently running script to complete (primarily for tests).</summary>
    public bool WaitForExit(int timeoutMs = 10000)
    {
        Thread? w;
        lock (_lock) w = _activeSession?.Worker;
        return w == null || w.Join(timeoutMs);
    }

    /// <summary>Wait until the debugger pauses on a breakpoint or step (for tests).</summary>
    public bool WaitUntilPaused(int timeoutMs = 5000)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds <= timeoutMs)
        {
            if (IsPaused) return true;
            if (!IsRunning) return false;
            Thread.Sleep(15);
        }
        return IsPaused;
    }

    public ScriptStatus GetStatus()
    {
        lock (_lock)
        {
            var bps = _breakpoints.OrderBy(x => x).ToArray();
            var logs = _logs.ToArray();

            if (_activeSession is { } active)
            {
                var elapsed = Math.Max(0.0, (_runtime.Clock.UtcNow - active.StartedAtUtc).TotalSeconds);
                return new ScriptStatus(
                    Running: active.IsActive,
                    ScriptName: active.ScriptName,
                    Step: active.Step,
                    DryRun: active.DryRun,
                    DebugMode: active.DebugMode,
                    Paused: active.State == ScriptSessionState.Paused,
                    CurrentLine: active.CurrentLine,
                    ErrorLine: active.ErrorLine,
                    ElapsedSec: Math.Round(elapsed, 1),
                    LastError: active.LastError,
                    Breakpoints: bps,
                    Variables: active.Variables,
                    CallStack: active.CallStack,
                    Logs: logs,
                    SessionId: active.SessionId,
                    State: active.State.ToString(),
                    DryRunActionCount: active.DryRunGuard?.ActionCount ?? 0,
                    InstanceId: InstanceId,
                    ScriptSha256: active.ScriptSha256,
                    WorkerAlive: active.WorkerAlive,
                    StopConfirmed: active.StopConfirmed,
                    BlockedSideEffects: active.TestGuard?.Snapshot());
            }

            if (_lastSummary is { } last)
            {
                return new ScriptStatus(
                    Running: false,
                    ScriptName: last.ScriptName,
                    Step: last.LastStep,
                    DryRun: last.DryRun,
                    DebugMode: last.DebugMode,
                    Paused: false,
                    CurrentLine: 0,
                    ErrorLine: last.ErrorLine,
                    ElapsedSec: 0.0,
                    LastError: _lastPreStartError ?? last.LastError,
                    Breakpoints: bps,
                    Variables: Array.Empty<DebugVariable>(),
                    CallStack: Array.Empty<DebugFrame>(),
                    Logs: logs,
                    SessionId: last.SessionId,
                    State: last.FinalState.ToString(),
                    DryRunActionCount: last.DryRunActionCount,
                    InstanceId: InstanceId,
                    ScriptSha256: _lastScriptSha256,
                    WorkerAlive: false,
                    StopConfirmed: _lastStopConfirmed,
                    BlockedSideEffects: _lastBlockedSideEffects);
            }

            return new ScriptStatus(
                Running: false,
                ScriptName: "",
                Step: "",
                DryRun: false,
                DebugMode: false,
                Paused: false,
                CurrentLine: 0,
                ErrorLine: 0,
                ElapsedSec: 0.0,
                LastError: _lastPreStartError,
                Breakpoints: bps,
                Variables: Array.Empty<DebugVariable>(),
                CallStack: Array.Empty<DebugFrame>(),
                Logs: logs,
                SessionId: 0,
                State: ScriptSessionState.Idle.ToString(),
                DryRunActionCount: 0,
                InstanceId: InstanceId,
                ScriptSha256: "",
                WorkerAlive: false,
                StopConfirmed: _lastStopConfirmed,
                BlockedSideEffects: _lastBlockedSideEffects);
        }
    }

    public IReadOnlyList<ScriptSessionSummary> GetRecentSessions()
    {
        lock (_lock)
            return _recentSessions.ToArray();
    }

    public IReadOnlyList<DryRunAction> GetLastDryRunActions()
    {
        lock (_lock)
        {
            if (_activeSession?.DryRunGuard is { } activeGuard)
                return activeGuard.RecordedActions;
            return _lastDryRunActions;
        }
    }

    public void ClearLogs()
    {
        lock (_lock) _logs.Clear();
    }

    private void RecordFinishedSessionLocked(ScriptSession session)
    {
        var summary = session.ToSummary(_runtime.Clock.UtcNow);
        _lastSummary = summary;
        _recentSessions.Enqueue(summary);
        while (_recentSessions.Count > MaxRecentSessions)
            _recentSessions.Dequeue();
        _lastScriptSha256 = session.ScriptSha256;
        if (session.TestGuard != null)
            _lastBlockedSideEffects = session.TestGuard.Snapshot();
        if (session.DryRunGuard != null)
            _lastDryRunActions = session.DryRunGuard.RecordedActions;
    }

    private void ExecuteWorker(ScriptSession session, string code)
    {
        var ct = session.Cts.Token;
        var finalState = ScriptSessionState.Completed;
        ScriptHostApi? api = null;
        try
        {
            session.State = ScriptSessionState.Running;

            api = new ScriptHostApi(
                _runtime,
                _storage,
                AppendLog,
                step => session.Step = step,
                session.DryRun,
                ct,
                session.DryRunGuard,
                session.TestGuard,
                session.Cts,
                _combatHub,
                _sharedArbiter,
                session.SessionId,
                _triggerAutoLogin,
                _isAutoLoginRunning);

            lock (_lock)
            {
                if (ReferenceEquals(_activeSession, session))
                    _activeCombatSession = api.CombatSession;
            }

            var engine = new Engine(opts =>
            {
                opts.CancellationToken(ct);
                opts.LimitRecursion(64);
                // Always enable lightweight Jint step tracking so the Web IDE highlights
                // the live executing line & call stack even during normal Run (e.g. while inside nav.moveTo).
                opts.DebugMode(true);
                opts.DebuggerStatementHandling(session.DebugMode ? DebuggerStatementHandling.Script : DebuggerStatementHandling.Ignore);
                opts.InitialStepMode(StepMode.Into);
            });
            BindHostApi(engine, api);

            if (session.DebugMode)
            {
                engine.Debugger.Step += (_, info) => OnDebugHook(session, engine, info, isExplicitBreak: false);
                engine.Debugger.Break += (_, info) => OnDebugHook(session, engine, info, isExplicitBreak: true);
            }
            else
            {
                var lastStackAt = DateTime.MinValue;
                engine.Debugger.Step += (_, info) =>
                {
                    ct.ThrowIfCancellationRequested();
                    var line = info.Location.Start.Line;
                    session.CurrentLine = line;
                    var now = DateTime.UtcNow;
                    if ((now - lastStackAt).TotalMilliseconds >= 150)
                    {
                        lastStackAt = now;
                        session.CallStack = SnapshotCallStack(info);
                    }
                    return StepMode.Into;
                };
            }

            engine.Execute(code, session.ScriptName);
            AppendLog($"=== 脚本 [{session.ScriptName}] 正常结束 ===");
            session.Step = "已完成";
            session.CurrentLine = 0;
            finalState = ScriptSessionState.Completed;
        }
        catch (OperationCanceledException)
        {
            AppendLog($"=== 脚本 [{session.ScriptName}] 已中止 ===");
            session.Step = "已中止";
            finalState = ScriptSessionState.Cancelled;
        }
        catch (ExecutionCanceledException)
        {
            AppendLog($"=== 脚本 [{session.ScriptName}] 已强制中止 ===");
            session.Step = "已中止";
            finalState = ScriptSessionState.Cancelled;
        }
        catch (Acornima.ParseErrorException synEx)
        {
            var msg = $"语法错误 (行 {synEx.LineNumber}, 列 {synEx.Column}): {synEx.Description ?? synEx.Message}";
            AppendLog($"[ERROR] {msg}");
            session.LastError = msg;
            session.ErrorLine = synEx.LineNumber;
            session.Step = "语法错误";
            finalState = ScriptSessionState.Faulted;
        }
        catch (JavaScriptException jsEx)
        {
            var line = jsEx.Location.Start.Line;
            var msg = $"JS 错误 (行 {line}): {jsEx.Message}";
            AppendLog($"[ERROR] {msg}");
            session.LastError = msg;
            session.ErrorLine = line;
            session.Step = "异常终止";
            finalState = ScriptSessionState.Faulted;
        }
        catch (Exception ex)
        {
            var msg = $"{ex.GetType().Name}: {ex.Message}";
            AppendLog($"[ERROR] {msg}");
            session.LastError = msg;
            session.Step = "异常终止";
            finalState = ScriptSessionState.Faulted;
        }
        finally
        {
            if (_qaOptions is { SimulateStuckStopMs: > 0 } && ct.IsCancellationRequested)
            {
                Thread.Sleep(_qaOptions.SimulateStuckStopMs);
            }

            session.MarkEnded(finalState, _runtime.Clock.UtcNow);
            session.CancelAndWakePendingEval();

            bool isCurrent;
            lock (_lock)
            {
                isCurrent = ReferenceEquals(_activeSession, session);
                session.StopConfirmed = true;
                _lastStopConfirmed = true;
                if (api is not null)
                {
                    _lastCombatTraces = api.CombatSession.SnapshotTraces();
                    _lastUnknownVisualTelemetry = api.CombatSession.UnknownVisualTelemetryEvents.ToArray();
                    if (ReferenceEquals(_activeCombatSession, api.CombatSession))
                        _activeCombatSession = null;
                }
                if (isCurrent)
                {
                    RecordFinishedSessionLocked(session);
                    _activeSession = null;
                }
            }

            if (isCurrent)
            {
                if (!session.DryRun) _combatHub.ReleaseDriver("ScriptEngine");
                if (!session.DryRun) _runtime.Input.ReleaseAll();
                _runtime.SetScriptPathHighlight(null, null);
            }

            try { session.WorkerExited.Set(); } catch (ObjectDisposedException) { }
            session.Dispose();
        }
    }

    private StepMode OnDebugHook(ScriptSession session, Engine engine, DebugInformation info, bool isExplicitBreak)
    {
        var ct = session.Cts.Token;
        ct.ThrowIfCancellationRequested();

        var line = info.Location.Start.Line;
        var col = info.Location.Start.Column;
        var depth = info.CallStack.Count;
        session.CurrentLine = line;

        bool hitBp;
        bool nonBpPause;
        string? bpCondition;
        lock (_lock)
        {
            var samePoint = line == session.LastPausedLine && col == session.LastPausedColumn;
            hitBp = _breakpoints.Contains(line) && !samePoint;
            bpCondition = hitBp && _conditionalBreakpoints.TryGetValue(line, out var c) ? c : null;
            var stepMatched = (session.NextCommand == ScriptDebugCommand.StepInto && line != session.LastPausedLine)
                || (session.NextCommand == ScriptDebugCommand.StepOver && depth <= session.StepTargetDepth && line != session.LastPausedLine)
                || (session.NextCommand == ScriptDebugCommand.StepOut && depth < session.StepTargetDepth);
            nonBpPause = isExplicitBreak || session.PauseRequested || stepMatched;
        }

        if (!nonBpPause && !hitBp)
            return StepMode.Into;

        if (!nonBpPause && hitBp && !string.IsNullOrWhiteSpace(bpCondition))
        {
            bool condMatched;
            try
            {
                var condVal = engine.Debugger.Evaluate(bpCondition);
                condMatched = TypeConverter.ToBoolean(condVal);
            }
            catch
            {
                condMatched = false;
            }

            if (!condMatched)
                return StepMode.Into;
        }

        if (!session.DryRun) _runtime.Input.ReleaseAll();

        var vars = SnapshotVariables(engine, info);
        var stack = SnapshotCallStack(info);

        lock (_lock)
        {
            session.PauseRequested = false;
            session.NextCommand = ScriptDebugCommand.None;
            session.LastPausedLine = line;
            session.LastPausedColumn = col;
            session.StepTargetDepth = depth;
            session.Variables = vars;
            session.CallStack = stack;
            session.Step = $"已暂停于第 {line} 行";
            session.State = ScriptSessionState.Paused;
            session.DebugWake.Reset();
        }
        AppendLog($"[DEBUG] 暂停于第 {line} 行 ({stack.FirstOrDefault()?.FunctionName ?? "<top>"})");

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            session.DebugWake.Wait(100, ct);
            session.DebugWake.Reset();

            while (session.TryDequeueEval() is { } evalReq)
            {
                try
                {
                    var val = engine.Debugger.Evaluate(evalReq.Expression);
                    evalReq.TryComplete(new DebugEvalResult(true, FormatJsValue(engine, val), null));
                }
                catch (Exception ex)
                {
                    evalReq.TryComplete(new DebugEvalResult(false, "", ex.Message));
                }
            }

            bool resume;
            lock (_lock)
            {
                resume = session.NextCommand != ScriptDebugCommand.None;
                if (resume)
                {
                    session.State = ScriptSessionState.Running;
                    session.Step = "调试运行中...";
                }
            }

            if (resume)
                return StepMode.Into;
        }
    }

    private static IReadOnlyList<DebugFrame> SnapshotCallStack(DebugInformation info)
    {
        var list = new List<DebugFrame>();
        foreach (var f in info.CallStack)
        {
            var fn = string.IsNullOrEmpty(f.FunctionName) ? "<global>" : f.FunctionName;
            list.Add(new DebugFrame(fn, f.Location.Start.Line, f.Location.Start.Column));
        }
        return list;
    }

    private static IReadOnlyList<DebugVariable> SnapshotVariables(Engine engine, DebugInformation info)
    {
        var list = new List<DebugVariable>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var skipHosts = new HashSet<string>(StringComparer.Ordinal)
        {
            "log", "sleep", "waitUntil", "isRunning", "game", "player", "world", "nav", "combat", "input", "ui", "quest", "build", "loot", "mission", "script",
            "KillBoss", "NavTo", "TalkTo", "Interact", "EnterZone", "LootNearby", "SellInTown", "RefreshShopOnLevelUp", "PrepareCombat", "RespawnAtCheckpoint", "AllocatePassives", "CheckAndAllocatePassives", "RunMission",
        };

        foreach (var scope in info.CurrentScopeChain)
        {
            if (scope.ScopeType == DebugScopeType.Global) continue;
            var scopeName = scope.ScopeType.ToString();
            foreach (var name in scope.BindingNames)
            {
                if (skipHosts.Contains(name) || !seen.Add($"{scopeName}:{name}")) continue;
                try
                {
                    var v = scope.GetBindingValue(name);
                    if (v is null)
                        list.Add(new DebugVariable(scopeName, name, "TDZ", "<uninitialized>"));
                    else
                        list.Add(new DebugVariable(scopeName, name, v.Type.ToString(), FormatJsValue(engine, v)));
                }
                catch { }
                if (list.Count >= 60) return list;
            }
        }
        return list;
    }

    private static string FormatJsValue(Engine engine, JsValue val)
    {
        if (val.IsUndefined()) return "undefined";
        if (val.IsNull()) return "null";
        if (val.IsBoolean() || val.IsNumber()) return val.ToString();
        if (val.IsString()) return JsonSerializer.Serialize(val.AsString());
        if (val.IsObject())
        {
            try
            {
                var obj = val.ToObject();
                var json = JsonSerializer.Serialize(obj);
                return json.Length > 400 ? json[..400] + "…" : json;
            }
            catch
            {
                return val.ToString();
            }
        }
        return val.ToString();
    }

    private static void BindHostApi(Engine engine, ScriptHostApi api)
    {
        api.BindEngine(engine);
        engine.SetValue("log", new Action<object?>(api.Log));
        engine.SetValue("sleep", new Action<int>(api.Sleep));
        engine.SetValue("waitUntil", new Func<JsValue, int, int, bool>(api.WaitUntil));
        engine.SetValue("isRunning", new Func<bool>(api.IsRunning));

        engine.SetValue("game", api.Game);
        engine.SetValue("player", api.Player);
        engine.SetValue("world", api.World);
        engine.SetValue("nav", api.Nav);
        engine.SetValue("combat", api.Combat);
        engine.SetValue("input", api.Input);
        engine.SetValue("ui", api.Ui);
        engine.SetValue("quest", api.Quest);
        engine.SetValue("build", api.Build);
        engine.SetValue("loot", api.Loot);
        engine.SetValue("mission", api.Mission);
        engine.SetValue("script", api.Script);

        // Honorbuddy-style declarative top-level verbs
        engine.SetValue("KillBoss", new Func<string, IDictionary<string, object?>?, object>((p, o) => api.Mission.killBoss(p, o)));
        engine.SetValue("NavTo", new Func<object, IDictionary<string, object?>?, object>((t, o) => api.Mission.navTo(t, o)));
        engine.SetValue("TalkTo", new Func<string, IDictionary<string, object?>?, object>((p, o) => api.Mission.talkTo(p, o)));
        engine.SetValue("Interact", new Func<string, IDictionary<string, object?>?, object>((p, o) => api.Mission.interact(p, o)));
        engine.SetValue("EnterZone", new Func<string, IDictionary<string, object?>?, object>((p, o) => api.Mission.enterZone(p, o)));
        engine.SetValue("LootNearby", new Func<IDictionary<string, object?>?, object>(o => api.Mission.lootNearby(o)));
        engine.SetValue("SellInTown", new Func<IDictionary<string, object?>?, object>(o => api.Mission.sellInTown(o)));
        engine.SetValue("RefreshShopOnLevelUp", new Func<IDictionary<string, object?>?, object>(o => api.Mission.refreshShopOnLevelUp(o)));
        engine.SetValue("PrepareCombat", new Func<IDictionary<string, object?>?, object>(o => api.Mission.prepareCombat(o)));
        engine.SetValue("RespawnAtCheckpoint", new Func<IDictionary<string, object?>?, object>(o => api.Mission.respawnAtCheckpoint(o)));
        engine.SetValue("AllocatePassives", new Func<IDictionary<string, object?>?, object>(o => api.Mission.allocatePassives(o)));
        engine.SetValue("CheckAndAllocatePassives", new Func<IDictionary<string, object?>?, object>(o => api.Mission.checkAndAllocatePassives(o)));
        engine.SetValue("EnsureLoggedIn", new Func<int, object>(ms => api.Game.ensureLoggedIn(ms <= 0 ? 150_000 : ms)));
        engine.SetValue("RunMission", new Func<object, IDictionary<string, object?>?, object>((s, o) => api.Mission.run(s, o)));
    }

    private void AppendLog(string message)
    {
        var ts = _runtime.Clock.UtcNow.ToLocalTime().ToString("HH:mm:ss");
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
