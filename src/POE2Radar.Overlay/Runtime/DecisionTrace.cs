namespace POE2Radar.Overlay.Runtime;

public enum DecisionBand
{
    Idle,
    Survival,
    HazardDodge,
    Interrupt,
    Combat,
    Objective,
    Navigation,
}

public sealed record DecisionTrace(
    long Tick,
    DateTime TimestampUtc,
    string AreaCode,
    DecisionBand Band,
    string Actor,
    string Action,
    string Outcome,
    double DurationMs);

public sealed class DecisionTraceLog
{
    public const int MaxEntries = 300;

    private readonly object _lock = new();
    private readonly Queue<DecisionTrace> _entries = new(MaxEntries);

    public int Count
    {
        get
        {
            lock (_lock)
                return _entries.Count;
        }
    }

    public void Record(DecisionTrace trace)
    {
        ArgumentNullException.ThrowIfNull(trace);

        lock (_lock)
        {
            while (_entries.Count >= MaxEntries)
                _entries.Dequeue();
            _entries.Enqueue(trace);
        }
    }

    public IReadOnlyList<DecisionTrace> GetRecent(int limit = 100)
    {
        if (limit <= 0)
            return Array.Empty<DecisionTrace>();

        lock (_lock)
        {
            if (_entries.Count == 0)
                return Array.Empty<DecisionTrace>();

            var all = _entries.ToArray();
            if (limit >= all.Length)
                return all;

            var start = all.Length - limit;
            var slice = new DecisionTrace[limit];
            Array.Copy(all, start, slice, 0, limit);
            return slice;
        }
    }

    public void Clear()
    {
        lock (_lock)
            _entries.Clear();
    }
}
