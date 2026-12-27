namespace POE2Radar.Core.Agent;

public enum ActionLifecycleState
{
    Idle,
    Active,
    Succeeded,
    Failed,
    Preempted,
    TimedOut,
}

public enum SupervisionDirective
{
    Continue,
    Retry,
    EscalateCloseModal,
    AbortAndReplan,
}

public readonly record struct ActionTickFeedback(
    ActionLifecycleState State,
    SupervisionDirective Directive,
    long ElapsedMs,
    int Attempts,
    string Detail);

public sealed class SupervisedActionRunner
{
    private string _activeGoalKey = "";
    private long _attemptStartedMs;
    private int _attempts;
    private int _maxRetries = 2;
    private long _attemptTimeoutMs = 3500;
    private ActionLifecycleState _state = ActionLifecycleState.Idle;

    public string ActiveGoalKey => _activeGoalKey;
    public ActionLifecycleState State => _state;
    public int Attempts => _attempts;

    public ActionTickFeedback Tick(
        string goalKey,
        long nowMs,
        bool postconditionMet,
        long attemptTimeoutMs = 3500,
        int maxRetries = 2)
    {
        if (!string.Equals(_activeGoalKey, goalKey, StringComparison.Ordinal))
        {
            _activeGoalKey = goalKey;
            _attemptStartedMs = nowMs;
            _attempts = 1;
            _attemptTimeoutMs = Math.Max(200, attemptTimeoutMs);
            _maxRetries = Math.Max(0, maxRetries);
            _state = ActionLifecycleState.Active;
        }

        var elapsed = Math.Max(0L, nowMs - _attemptStartedMs);
        if (postconditionMet)
        {
            _state = ActionLifecycleState.Succeeded;
            var fb = new ActionTickFeedback(_state, SupervisionDirective.Continue, elapsed, _attempts, "postcondition_met");
            ResetInternal();
            return fb;
        }

        if (elapsed < _attemptTimeoutMs)
        {
            _state = ActionLifecycleState.Active;
            return new ActionTickFeedback(_state, SupervisionDirective.Continue, elapsed, _attempts, "awaiting_postcondition");
        }

        if (_attempts <= _maxRetries)
        {
            _attempts++;
            _attemptStartedMs = nowMs;
            _state = ActionLifecycleState.TimedOut;
            var directive = _attempts == _maxRetries + 1
                ? SupervisionDirective.EscalateCloseModal
                : SupervisionDirective.Retry;
            return new ActionTickFeedback(_state, directive, elapsed, _attempts, $"timeout_retry_{_attempts}");
        }

        _state = ActionLifecycleState.Failed;
        var failedFb = new ActionTickFeedback(_state, SupervisionDirective.AbortAndReplan, elapsed, _attempts, "max_retries_exhausted");
        ResetInternal();
        return failedFb;
    }

    public ActionTickFeedback Cancel(string reason)
    {
        var wasActive = _state == ActionLifecycleState.Active;
        var attempts = _attempts;
        ResetInternal();
        _state = wasActive ? ActionLifecycleState.Preempted : ActionLifecycleState.Idle;
        return new ActionTickFeedback(_state, SupervisionDirective.Continue, 0, attempts, reason);
    }

    private void ResetInternal()
    {
        _activeGoalKey = "";
        _attemptStartedMs = 0L;
        _attempts = 0;
    }
}
