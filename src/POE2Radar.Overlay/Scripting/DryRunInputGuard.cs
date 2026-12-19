using POE2Radar.Overlay.Input;

namespace POE2Radar.Overlay.Scripting;

public sealed record DryRunAction(DateTime TimestampUtc, string Kind, string Detail);

public sealed class DryRunInputGuard : IScriptInput
{
    public const int MaxRecorded = 500;

    private readonly Action<string>? _log;
    private readonly Func<DateTime> _utcNow;
    private readonly object _lock = new();
    private readonly Queue<DryRunAction> _actions = new();
    private int _actionCount;

    public DryRunInputGuard(Action<string>? log = null, Func<DateTime>? utcNow = null)
    {
        _log = log;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    public IReadOnlyList<DryRunAction> RecordedActions
    {
        get
        {
            lock (_lock) return _actions.ToArray();
        }
    }

    public int ActionCount
    {
        get
        {
            lock (_lock) return _actionCount;
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _actions.Clear();
            _actionCount = 0;
        }
    }

    public void KeyDown(ushort vk) => Record("KeyDown", $"vk=0x{vk:X2}");

    public void KeyUp(ushort vk) => Record("KeyUp", $"vk=0x{vk:X2}");

    public void Tap(ushort vk, int holdMs, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Record("Tap", $"vk=0x{vk:X2} holdMs={holdMs}");
    }

    public void MouseMove(int screenX, int screenY) => Record("MouseMove", $"({screenX}, {screenY})");

    public void MouseDown(MouseButton button) => Record("MouseDown", button.ToString());

    public void MouseUp(MouseButton button) => Record("MouseUp", button.ToString());

    public void MouseClick(int screenX, int screenY, MouseButton button, int holdMs, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Record("MouseClick", $"{button} ({screenX}, {screenY}) holdMs={holdMs}");
    }

    public void ReleaseAll() => Record("ReleaseAll", "");

    private void Record(string kind, string detail)
    {
        var action = new DryRunAction(_utcNow(), kind, detail);
        lock (_lock)
        {
            _actionCount++;
            _actions.Enqueue(action);
            while (_actions.Count > MaxRecorded) _actions.Dequeue();
        }

        if (_log != null)
        {
            var message = string.IsNullOrEmpty(detail)
                ? $"[DRY-RUN] {kind}"
                : $"[DRY-RUN] {kind} {detail}";
            _log(message);
        }
    }
}
