namespace POE2Radar.Overlay.Scripting;

public enum ScriptSessionState
{
    Idle,
    Starting,
    Running,
    Paused,
    Stopping,
    Completed,
    Cancelled,
    Faulted,
}

public sealed record ScriptSessionSummary(
    long SessionId,
    string ScriptName,
    bool DryRun,
    bool DebugMode,
    ScriptSessionState FinalState,
    DateTime StartedAtUtc,
    DateTime? EndedAtUtc,
    double DurationSec,
    string LastStep,
    string? LastError,
    int ErrorLine,
    int DryRunActionCount);

internal enum ScriptDebugCommand
{
    None,
    Continue,
    StepOver,
    StepInto,
    StepOut,
}

internal sealed class ScriptEvalRequest
{
    private readonly TaskCompletionSource<DebugEvalResult> _tcs =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string Expression { get; }

    public ScriptEvalRequest(string expression)
    {
        Expression = expression;
    }

    public bool TryComplete(DebugEvalResult result) => _tcs.TrySetResult(result);

    public DebugEvalResult? WaitResult(int timeoutMs)
    {
        return _tcs.Task.Wait(timeoutMs) ? _tcs.Task.Result : null;
    }
}

internal sealed class ScriptSession : IDisposable
{
    private readonly object _sync = new();
    private ScriptEvalRequest? _pendingEval;
    private bool _disposed;

    private ScriptSessionState _state;
    private DateTime? _endedAtUtc;
    private Thread? _worker;
    private bool _stopConfirmed;
    private bool _pauseRequested;
    private int _currentLine;
    private int _errorLine;
    private int _lastPausedLine = -1;
    private int _lastPausedColumn = -1;
    private int _stepTargetDepth;
    private string _step;
    private string? _lastError;
    private ScriptDebugCommand _nextCommand;
    private IReadOnlyList<DebugVariable> _variables = Array.Empty<DebugVariable>();
    private IReadOnlyList<DebugFrame> _callStack = Array.Empty<DebugFrame>();

    public ScriptSession(
        long sessionId,
        string scriptName,
        bool dryRun,
        bool debugMode,
        bool pauseOnEntry = false,
        Action<string>? dryRunLog = null,
        DateTime? startedAtUtc = null,
        Func<DateTime>? utcNow = null,
        string scriptSha256 = "",
        ScriptTestGuard? testGuard = null)
    {
        SessionId = sessionId;
        ScriptName = scriptName;
        ScriptSha256 = scriptSha256;
        TestGuard = testGuard;
        DryRun = dryRun;
        DebugMode = debugMode;
        StartedAtUtc = startedAtUtc ?? (utcNow?.Invoke() ?? DateTime.UtcNow);
        Cts = new CancellationTokenSource();
        DebugWake = new ManualResetEventSlim(false);
        WorkerExited = new ManualResetEventSlim(false);
        _state = ScriptSessionState.Starting;
        _pauseRequested = debugMode && pauseOnEntry;
        _nextCommand = debugMode && pauseOnEntry ? ScriptDebugCommand.StepInto : ScriptDebugCommand.Continue;
        _step = debugMode ? "调试启动中..." : (dryRun ? "模拟运行中..." : "启动中...");
        DryRunGuard = dryRun ? new DryRunInputGuard(dryRunLog, utcNow) : null;
    }

    public long SessionId { get; }
    public string ScriptName { get; }
    public string ScriptSha256 { get; }
    public ScriptTestGuard? TestGuard { get; }
    public bool DryRun { get; }
    public bool DebugMode { get; }
    public DateTime StartedAtUtc { get; }
    public CancellationTokenSource Cts { get; }
    public ManualResetEventSlim DebugWake { get; }
    public ManualResetEventSlim WorkerExited { get; }
    public DryRunInputGuard? DryRunGuard { get; }

    public bool StopConfirmed
    {
        get { lock (_sync) return _stopConfirmed; }
        set { lock (_sync) _stopConfirmed = value; }
    }

    public bool WorkerAlive
    {
        get { lock (_sync) return _worker is { IsAlive: true }; }
    }

    public DateTime? EndedAtUtc
    {
        get { lock (_sync) return _endedAtUtc; }
        set { lock (_sync) _endedAtUtc = value; }
    }

    public Thread? Worker
    {
        get { lock (_sync) return _worker; }
        set { lock (_sync) _worker = value; }
    }

    public ScriptSessionState State
    {
        get { lock (_sync) return _state; }
        set { lock (_sync) _state = value; }
    }

    public bool PauseRequested
    {
        get { lock (_sync) return _pauseRequested; }
        set { lock (_sync) _pauseRequested = value; }
    }

    public int CurrentLine
    {
        get { lock (_sync) return _currentLine; }
        set { lock (_sync) _currentLine = value; }
    }

    public int ErrorLine
    {
        get { lock (_sync) return _errorLine; }
        set { lock (_sync) _errorLine = value; }
    }

    public int LastPausedLine
    {
        get { lock (_sync) return _lastPausedLine; }
        set { lock (_sync) _lastPausedLine = value; }
    }

    public int LastPausedColumn
    {
        get { lock (_sync) return _lastPausedColumn; }
        set { lock (_sync) _lastPausedColumn = value; }
    }

    public int StepTargetDepth
    {
        get { lock (_sync) return _stepTargetDepth; }
        set { lock (_sync) _stepTargetDepth = value; }
    }

    public string Step
    {
        get { lock (_sync) return _step; }
        set { lock (_sync) _step = value; }
    }

    public string? LastError
    {
        get { lock (_sync) return _lastError; }
        set { lock (_sync) _lastError = value; }
    }

    public ScriptDebugCommand NextCommand
    {
        get { lock (_sync) return _nextCommand; }
        set { lock (_sync) _nextCommand = value; }
    }

    public IReadOnlyList<DebugVariable> Variables
    {
        get { lock (_sync) return _variables; }
        set { lock (_sync) _variables = value; }
    }

    public IReadOnlyList<DebugFrame> CallStack
    {
        get { lock (_sync) return _callStack; }
        set { lock (_sync) _callStack = value; }
    }

    public bool IsActive
    {
        get
        {
            lock (_sync)
            {
                return _state is ScriptSessionState.Starting
                    or ScriptSessionState.Running
                    or ScriptSessionState.Paused
                    or ScriptSessionState.Stopping;
            }
        }
    }

    public ScriptEvalRequest? TryEnqueueEval(string expression)
    {
        ScriptEvalRequest? previous;
        ScriptEvalRequest request;
        lock (_sync)
        {
            if (_disposed || _state != ScriptSessionState.Paused)
                return null;

            previous = _pendingEval;
            request = new ScriptEvalRequest(expression);
            _pendingEval = request;
            try { DebugWake.Set(); }
            catch (ObjectDisposedException)
            {
                _pendingEval = null;
                return null;
            }
        }

        previous?.TryComplete(new DebugEvalResult(false, "", "Superseded by a newer evaluation request"));
        return request;
    }

    public ScriptEvalRequest? TryDequeueEval()
    {
        lock (_sync)
        {
            var req = _pendingEval;
            _pendingEval = null;
            return req;
        }
    }

    public void WakeDebugger()
    {
        lock (_sync)
        {
            if (_disposed) return;
            try { DebugWake.Set(); } catch (ObjectDisposedException) { }
        }
    }

    public void CancelAndWakePendingEval(string reason = "Script stopped before evaluation completed")
    {
        ScriptEvalRequest? pending;
        bool disposed;
        lock (_sync)
        {
            disposed = _disposed;
            pending = _pendingEval;
            _pendingEval = null;
        }

        if (!disposed)
        {
            try { Cts.Cancel(); } catch (ObjectDisposedException) { }
            try { DebugWake.Set(); } catch (ObjectDisposedException) { }
        }

        pending?.TryComplete(new DebugEvalResult(false, "", reason));
    }

    public void MarkEnded(ScriptSessionState finalState, DateTime endedAtUtc)
    {
        lock (_sync)
        {
            _state = finalState;
            _endedAtUtc ??= endedAtUtc;
            _pauseRequested = false;
        }
    }

    public ScriptSessionSummary ToSummary(DateTime nowUtc)
    {
        lock (_sync)
        {
            var end = _endedAtUtc ?? nowUtc;
            var durationSec = Math.Max(0.0, Math.Round((end - StartedAtUtc).TotalSeconds, 3));
            return new ScriptSessionSummary(
                SessionId: SessionId,
                ScriptName: ScriptName,
                DryRun: DryRun,
                DebugMode: DebugMode,
                FinalState: _state,
                StartedAtUtc: StartedAtUtc,
                EndedAtUtc: _endedAtUtc,
                DurationSec: durationSec,
                LastStep: _step,
                LastError: _lastError,
                ErrorLine: _errorLine,
                DryRunActionCount: DryRunGuard?.ActionCount ?? 0);
        }
    }

    public void Dispose()
    {
        ScriptEvalRequest? pending;
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            pending = _pendingEval;
            _pendingEval = null;
        }

        try { Cts.Cancel(); } catch (ObjectDisposedException) { }
        try { DebugWake.Set(); } catch (ObjectDisposedException) { }
        pending?.TryComplete(new DebugEvalResult(false, "", "Script session disposed"));

        Cts.Dispose();
        DebugWake.Dispose();
    }
}
