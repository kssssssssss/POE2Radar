using POE2Radar.Core.Combat;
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
    private readonly bool _explicitUserYielding;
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
        _explicitUserYielding = isUserYielding is not null;
        _isUserYielding = isUserYielding
            ?? (backend is NativeScriptInput or ForegroundNativeInput or HybridScriptInput or SwappableScriptInput
                ? SendInputNative.IsUserMouseYielding
                : null);
    }

    public InputCapabilities Capabilities => _backend.Capabilities;

    internal IScriptInput Backend => _backend;

    internal static T? FindBackend<T>(IScriptInput? input) where T : class
    {
        for (int depth = 0; depth < 8 && input is not null; depth++)
        {
            if (input is T match) return match;
            if (input is InputArbiter arb) { input = arb._backend; continue; }
            if (input is ScopedScriptInput scoped) { input = scoped.Owner; continue; }
            break;
        }
        return null;
    }

    public bool IsSurvivalActive =>
        Volatile.Read(ref _activeSurvivalCount) > 0 || Volatile.Read(ref _survivalPending) > 0;

    public bool Execute(InputPriority priority, Action<IScriptInput> action, CancellationToken ct = default, bool requiresMouse = true)
        => ExecuteDetailed(priority, action, ct, decisionActionId: 0, requiresMouse: requiresMouse).Accepted;

    public ActionDispatchResult ExecuteDetailed(
        InputPriority priority,
        Action<IScriptInput> action,
        CancellationToken ct = default,
        int decisionActionId = 0,
        bool requiresMouse = true)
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
                    return new ActionDispatchResult(true, ActionDispatchOutcome.Accepted, "survival_dispatched", decisionActionId);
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

        // Allow HazardDodge to wait briefly on _gate behind a ~35ms Survival flask tap instead of dropping lethal dodges.
        if (priority < InputPriority.HazardDodge && IsSurvivalActive)
        {
            Interlocked.Increment(ref _rejectedByPriority);
            return new ActionDispatchResult(false, ActionDispatchOutcome.RejectedByPriority, "preempted_by_survival", decisionActionId);
        }

        if (_isUserYielding is not null && ShouldCheckUserMouseYield(requiresMouse) && _isUserYielding(_clock.UtcNow))
        {
            Interlocked.Increment(ref _rejectedByPriority);
            return new ActionDispatchResult(false, ActionDispatchOutcome.RejectedByUserYield, "user_mouse_yielding", decisionActionId);
        }

        _gate.Wait(ct);
        try
        {
            if (priority < InputPriority.HazardDodge && IsSurvivalActive)
            {
                Interlocked.Increment(ref _rejectedByPriority);
                return new ActionDispatchResult(false, ActionDispatchOutcome.RejectedByPriority, "preempted_by_survival", decisionActionId);
            }

            if (!TryConsumeRateLimitSlot())
            {
                Interlocked.Increment(ref _rejectedByRateLimit);
                return new ActionDispatchResult(false, ActionDispatchOutcome.RejectedByRateLimit, "rate_limited", decisionActionId);
            }

            DispatchLocked(priority, isSurvival: false, action);
            return new ActionDispatchResult(true, ActionDispatchOutcome.Accepted, "dispatched", decisionActionId);
        }
        finally
        {
            _gate.Release();
        }
    }

    public bool TapWithPriority(ushort vk, int holdMs, InputPriority priority, CancellationToken ct = default)
        => Execute(priority, backend => backend.Tap(vk, holdMs, ct), ct, requiresMouse: false);

    public bool MouseClickWithPriority(
        int screenX,
        int screenY,
        MouseButton button,
        int holdMs,
        InputPriority priority,
        CancellationToken ct = default)
        => Execute(priority, backend => backend.MouseClick(screenX, screenY, button, holdMs, ct), ct, requiresMouse: true);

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

    public void KeyDown(ushort vk) => Execute(_defaultPriority, backend => backend.KeyDown(vk), requiresMouse: false);

    public void KeyUp(ushort vk) => Execute(_defaultPriority, backend => backend.KeyUp(vk), requiresMouse: false);

    public void Tap(ushort vk, int holdMs, CancellationToken ct) => TapWithPriority(vk, holdMs, _defaultPriority, ct);

    public void MouseMove(int screenX, int screenY) => Execute(_defaultPriority, backend => backend.MouseMove(screenX, screenY), requiresMouse: true);

    public void MouseDown(MouseButton button) => Execute(_defaultPriority, backend => backend.MouseDown(button), requiresMouse: true);

    public void MouseUp(MouseButton button) => Execute(_defaultPriority, backend => backend.MouseUp(button), requiresMouse: true);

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

    private bool ShouldCheckUserMouseYield(bool requiresMouse)
    {
        if (!requiresMouse) return false;
        var caps = _backend.Capabilities;
        if (caps.OccupiesPhysicalMouse) return true;
        // Preserve test doubles (e.g. RecordingScriptInput / StrictCombatSimulator) that inherit
        // default InputCapabilities.Virtual while explicitly passing a custom isUserYielding probe.
        return _explicitUserYielding && ReferenceEquals(caps, InputCapabilities.Virtual);
    }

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
        internal InputArbiter Owner => arbiter;

        public InputCapabilities Capabilities => arbiter.Capabilities;

        public void KeyDown(ushort vk) => arbiter.Execute(priority, backend => backend.KeyDown(vk), requiresMouse: false);

        public void KeyUp(ushort vk) => arbiter.Execute(priority, backend => backend.KeyUp(vk), requiresMouse: false);

        public void Tap(ushort vk, int holdMs, CancellationToken ct) => arbiter.TapWithPriority(vk, holdMs, priority, ct);

        public void MouseMove(int screenX, int screenY) => arbiter.Execute(priority, backend => backend.MouseMove(screenX, screenY), requiresMouse: true);

        public void MouseDown(MouseButton button) => arbiter.Execute(priority, backend => backend.MouseDown(button), requiresMouse: true);

        public void MouseUp(MouseButton button) => arbiter.Execute(priority, backend => backend.MouseUp(button), requiresMouse: true);

        public void MouseClick(int screenX, int screenY, MouseButton button, int holdMs, CancellationToken ct)
            => arbiter.MouseClickWithPriority(screenX, screenY, button, holdMs, priority, ct);

        public void ReleaseAll() => arbiter.ReleaseAll(includeSurvival: priority >= InputPriority.Survival);
    }
}
