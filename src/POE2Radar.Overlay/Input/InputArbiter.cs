using POE2Radar.Core.Time;
using POE2Radar.Overlay.Scripting;

namespace POE2Radar.Overlay.Input;

public enum InputPriority
{
    Low = 0,
    Explore = 10,
    Navigation = 20,
    Objective = 30,
    Combat = 40,
    Dialog = 50,
    HazardDodge = 80,
    Survival = 100,
}

public sealed record InputArbiterStats(
    long TotalDispatched,
    long SurvivalDispatched,
    long RejectedByPriority,
    long RejectedByRateLimit,
    InputPriority LastPriority);

/// <summary>
/// Thread-safe priority input arbiter that serializes keyboard and mouse actions across
/// Survival (AutoRules/AutoFlask) and script/strategy callers, enforces a per-second
/// sliding-window rate limit for non-survival callers, and isolates script ReleaseAll()
/// from mid-flight survival taps.
/// </summary>
public sealed class InputArbiter : IScriptInput, IDisposable
{
    private static readonly TimeSpan RateWindow = TimeSpan.FromSeconds(1);

    private readonly IScriptInput _backend;
    private readonly IClock _clock;
    private readonly int _maxActionsPerSecond;
    private readonly InputPriority _defaultPriority;
    private readonly Func<DateTime, bool>? _isUserYielding;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Queue<DateTime> _actionTimestamps = new();

    private int _activeSurvivalCount;
    private int _survivalPending;
    private long _totalDispatched;
    private long _survivalDispatched;
    private long _rejectedByPriority;
    private long _rejectedByRateLimit;
    private int _lastPriority;

    public InputArbiter(
        IScriptInput backend,
        IClock? clock = null,
        int maxActionsPerSecond = 60,
        InputPriority defaultPriority = InputPriority.Navigation,
        Func<DateTime, bool>? isUserYielding = null)
    {
        ArgumentNullException.ThrowIfNull(backend);

        _backend = backend;
        _clock = clock ?? SystemClock.Instance;
        _maxActionsPerSecond = Math.Max(1, maxActionsPerSecond);
        _defaultPriority = defaultPriority;
        _isUserYielding = isUserYielding ?? (backend is NativeScriptInput ? SendInputNative.IsUserMouseYielding : null);
    }

    public bool IsSurvivalActive =>
        Volatile.Read(ref _activeSurvivalCount) > 0 || Volatile.Read(ref _survivalPending) > 0;

    public bool Execute(InputPriority priority, Action<IScriptInput> action, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        ct.ThrowIfCancellationRequested();

        if (priority >= InputPriority.Survival)
        {
            Interlocked.Increment(ref _survivalPending);
            var gateAcquired = false;
            try
            {
                _gate.Wait(ct);
                gateAcquired = true;
                Interlocked.Increment(ref _activeSurvivalCount);
                try
                {
                    DispatchLocked(priority, isSurvival: true, action);
                    return true;
                }
                finally
                {
                    Interlocked.Decrement(ref _activeSurvivalCount);
                }
            }
            finally
            {
                Interlocked.Decrement(ref _survivalPending);
                if (gateAcquired)
                    _gate.Release();
            }
        }

        if (IsSurvivalActive)
        {
            Interlocked.Increment(ref _rejectedByPriority);
            return false;
        }

        if (_isUserYielding is not null && _isUserYielding(_clock.UtcNow))
        {
            Interlocked.Increment(ref _rejectedByPriority);
            return false;
        }

        _gate.Wait(ct);
        try
        {
            if (IsSurvivalActive)
            {
                Interlocked.Increment(ref _rejectedByPriority);
                return false;
            }

            if (!TryConsumeRateLimitSlot())
            {
                Interlocked.Increment(ref _rejectedByRateLimit);
                return false;
            }

            DispatchLocked(priority, isSurvival: false, action);
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    public bool TapWithPriority(ushort vk, int holdMs, InputPriority priority, CancellationToken ct = default)
        => Execute(priority, backend => backend.Tap(vk, holdMs, ct), ct);

    public bool MouseClickWithPriority(
        int screenX,
        int screenY,
        MouseButton button,
        int holdMs,
        InputPriority priority,
        CancellationToken ct = default)
        => Execute(priority, backend => backend.MouseClick(screenX, screenY, button, holdMs, ct), ct);

    public void ReleaseAll(bool includeSurvival)
    {
        if (!includeSurvival && IsSurvivalActive)
            return;

        _gate.Wait();
        try
        {
            if (!includeSurvival && IsSurvivalActive)
                return;

            _backend.ReleaseAll();
        }
        finally
        {
            _gate.Release();
        }
    }

    public void KeyDown(ushort vk) => Execute(_defaultPriority, backend => backend.KeyDown(vk));

    public void KeyUp(ushort vk) => Execute(_defaultPriority, backend => backend.KeyUp(vk));

    public void Tap(ushort vk, int holdMs, CancellationToken ct) => TapWithPriority(vk, holdMs, _defaultPriority, ct);

    public void MouseMove(int screenX, int screenY) => Execute(_defaultPriority, backend => backend.MouseMove(screenX, screenY));

    public void MouseDown(MouseButton button) => Execute(_defaultPriority, backend => backend.MouseDown(button));

    public void MouseUp(MouseButton button) => Execute(_defaultPriority, backend => backend.MouseUp(button));

    public void MouseClick(int screenX, int screenY, MouseButton button, int holdMs, CancellationToken ct)
        => MouseClickWithPriority(screenX, screenY, button, holdMs, _defaultPriority, ct);

    public void ReleaseAll() => ReleaseAll(includeSurvival: false);

    public InputArbiterStats GetStats() => new(
        TotalDispatched: Interlocked.Read(ref _totalDispatched),
        SurvivalDispatched: Interlocked.Read(ref _survivalDispatched),
        RejectedByPriority: Interlocked.Read(ref _rejectedByPriority),
        RejectedByRateLimit: Interlocked.Read(ref _rejectedByRateLimit),
        LastPriority: (InputPriority)Volatile.Read(ref _lastPriority));

    public IScriptInput CreateScopedInput(InputPriority priority) => new ScopedScriptInput(this, priority);

    public void Dispose() => _gate.Dispose();

    private void DispatchLocked(InputPriority priority, bool isSurvival, Action<IScriptInput> action)
    {
        Interlocked.Increment(ref _totalDispatched);
        if (isSurvival)
            Interlocked.Increment(ref _survivalDispatched);
        Volatile.Write(ref _lastPriority, (int)priority);
        action(_backend);
    }

    private bool TryConsumeRateLimitSlot()
    {
        var now = _clock.UtcNow;
        var cutoff = now - RateWindow;
        while (_actionTimestamps.Count > 0 && _actionTimestamps.Peek() <= cutoff)
            _actionTimestamps.Dequeue();

        if (_actionTimestamps.Count >= _maxActionsPerSecond)
            return false;

        _actionTimestamps.Enqueue(now);
        return true;
    }

    private sealed class ScopedScriptInput(InputArbiter arbiter, InputPriority priority) : IScriptInput
    {
        public void KeyDown(ushort vk) => arbiter.Execute(priority, backend => backend.KeyDown(vk));

        public void KeyUp(ushort vk) => arbiter.Execute(priority, backend => backend.KeyUp(vk));

        public void Tap(ushort vk, int holdMs, CancellationToken ct) => arbiter.TapWithPriority(vk, holdMs, priority, ct);

        public void MouseMove(int screenX, int screenY) => arbiter.Execute(priority, backend => backend.MouseMove(screenX, screenY));

        public void MouseDown(MouseButton button) => arbiter.Execute(priority, backend => backend.MouseDown(button));

        public void MouseUp(MouseButton button) => arbiter.Execute(priority, backend => backend.MouseUp(button));

        public void MouseClick(int screenX, int screenY, MouseButton button, int holdMs, CancellationToken ct)
            => arbiter.MouseClickWithPriority(screenX, screenY, button, holdMs, priority, ct);

        public void ReleaseAll() => arbiter.ReleaseAll(includeSurvival: priority >= InputPriority.Survival);
    }
}
