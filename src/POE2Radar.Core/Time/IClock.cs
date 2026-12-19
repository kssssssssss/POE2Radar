namespace POE2Radar.Core.Time;

public interface IClock
{
    DateTime UtcNow { get; }
    void Sleep(int ms, CancellationToken ct = default);
}

public sealed class SystemClock : IClock
{
    public static readonly SystemClock Instance = new();

    private SystemClock() { }

    public DateTime UtcNow => DateTime.UtcNow;

    public void Sleep(int ms, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (ms <= 0)
            return;

        if (!ct.CanBeCanceled)
        {
            Thread.Sleep(ms);
            return;
        }

        if (ct.WaitHandle.WaitOne(ms))
            ct.ThrowIfCancellationRequested();
    }
}

public sealed class VirtualClock : IClock
{
    private static readonly DateTime DefaultInitialUtc = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly object _lock = new();
    private DateTime _now;
    private long _totalSleepMs;
    private int _sleepCalls;
    private Action<int>? _onSleep;

    public VirtualClock(DateTime? initialUtc = null)
    {
        if (initialUtc is not { } dt)
        {
            _now = DefaultInitialUtc;
            return;
        }

        _now = dt.Kind switch
        {
            DateTimeKind.Utc => dt,
            DateTimeKind.Local => dt.ToUniversalTime(),
            _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc),
        };
    }

    public DateTime UtcNow
    {
        get
        {
            lock (_lock)
                return _now;
        }
    }

    public long TotalSleepMs
    {
        get
        {
            lock (_lock)
                return _totalSleepMs;
        }
    }

    public int SleepCalls
    {
        get
        {
            lock (_lock)
                return _sleepCalls;
        }
    }

    public Action<int>? OnSleep
    {
        get
        {
            lock (_lock)
                return _onSleep;
        }
        set
        {
            lock (_lock)
                _onSleep = value;
        }
    }

    public void Advance(TimeSpan delta)
    {
        if (delta < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(delta), "Virtual clock cannot move backwards.");

        if (delta == TimeSpan.Zero)
            return;

        lock (_lock)
            _now += delta;
    }

    public void AdvanceMs(int ms)
    {
        if (ms <= 0)
            return;

        lock (_lock)
            _now = _now.AddMilliseconds(ms);
    }

    public void Sleep(int ms, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var stepMs = Math.Max(0, ms);
        Action<int>? onSleep;
        lock (_lock)
        {
            _now = _now.AddMilliseconds(stepMs);
            _totalSleepMs += stepMs;
            _sleepCalls++;
            onSleep = _onSleep;
        }

        onSleep?.Invoke(stepMs);
    }
}
