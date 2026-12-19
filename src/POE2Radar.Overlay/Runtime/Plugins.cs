using NumVec2 = System.Numerics.Vector2;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Time;
using POE2Radar.Overlay.Automation;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Scripting;
using POE2Radar.Overlay.Simulation;

namespace POE2Radar.Overlay.Runtime;

public sealed record PluginTickResult(bool Handled, DecisionBand Band, string Summary);

public interface IPlugin
{
    string Name { get; }
    bool Enabled { get; set; }
    DecisionBand Band { get; }
    void OnZoneChanged(AreaIdentity newArea);
    PluginTickResult OnTick(
        ScriptGameSnapshot snap,
        WorldModel world,
        InputArbiter arbiter,
        CancellationToken ct);
}

public sealed class AutoFlaskPlugin : IPlugin
{
    private readonly AutoRuleEngine _engine;
    private readonly IClock _clock;
    private readonly Func<int, bool> _isKeyHeld;
    private readonly int _holdMs;

    private bool _hasLastPos;
    private NumVec2 _lastPlayerGrid;

    public string Name => "AutoFlask";
    public bool Enabled { get; set; } = true;
    public DecisionBand Band => DecisionBand.Survival;
    public AutoRuleEngine Engine => _engine;

    public AutoFlaskPlugin(
        AutoRuleEngine engine,
        IClock? clock = null,
        Func<int, bool>? isKeyHeld = null,
        int holdMs = 35)
    {
        ArgumentNullException.ThrowIfNull(engine);
        _engine = engine;
        _clock = clock ?? SystemClock.Instance;
        _isKeyHeld = isKeyHeld ?? SendInputNative.IsKeyDown;
        _holdMs = Math.Clamp(holdMs, 10, 250);
    }

    public void OnZoneChanged(AreaIdentity newArea)
    {
        _hasLastPos = false;
    }

    public PluginTickResult OnTick(
        ScriptGameSnapshot snap,
        WorldModel world,
        InputArbiter arbiter,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(snap);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(arbiter);
        ct.ThrowIfCancellationRequested();

        if (!Enabled || !_engine.Enabled || !snap.InGame || snap.Vitals is not { } vitals)
            return new PluginTickResult(false, Band, "skip");

        var moving = _hasLastPos && (snap.PlayerGrid - _lastPlayerGrid).LengthSquared() > 0.0625f;
        _lastPlayerGrid = snap.PlayerGrid;
        _hasLastPos = true;

        var ctx = new AutoRuleContext(
            HpPct: vitals.HpPct,
            ManaPct: vitals.ManaPct,
            EsPct: vitals.EsPct,
            HasEs: vitals.EsUnreserved > 0,
            PlayerMoving: moving,
            CountHostileMonsters: radius => world.FindHostileMonsters(radius).Count,
            HasBossWithin: radius => world.FindBosses(radius, includeDormant: false).Count > 0,
            IsKeyHeld: _isKeyHeld);

        var now = _clock.UtcNow;
        var rules = _engine.Rules;
        for (var i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            if (!_engine.Evaluate(rule, in ctx, now))
                continue;

            arbiter.TapWithPriority((ushort)rule.Key, _holdMs, InputPriority.Survival, ct);
            _engine.MarkFired(rule, now);
            return new PluginTickResult(
                true,
                DecisionBand.Survival,
                $"rule:{rule.Name} vk=0x{rule.Key:X2} hp={vitals.HpPct:F0}% mana={vitals.ManaPct:F0}%");
        }

        return new PluginTickResult(false, DecisionBand.Survival, "ok");
    }
}

public sealed class SessionRecorderPlugin : IPlugin, IDisposable
{
    private readonly object _lock = new();
    private readonly IClock _clock;

    private SnapshotRecorder? _recorder;
    private DateTime _startedAtUtc;
    private string? _outputPath;
    private volatile bool _enabled;

    public string Name => "SessionRecorder";

    public bool Enabled
    {
        get => _enabled;
        set => _enabled = value;
    }

    public DecisionBand Band => DecisionBand.Idle;

    public bool IsRecording
    {
        get
        {
            lock (_lock)
                return _recorder is not null;
        }
    }

    public string? OutputPath
    {
        get
        {
            lock (_lock)
                return _outputPath;
        }
    }

    public int RecordedFrames
    {
        get
        {
            lock (_lock)
                return _recorder?.FrameCount ?? 0;
        }
    }

    public SessionRecorderPlugin(IClock? clock = null)
    {
        _clock = clock ?? SystemClock.Instance;
    }

    public void StartRecording(string path, string? sessionName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        lock (_lock)
        {
            _recorder?.Dispose();
            _recorder = new SnapshotRecorder(path, sessionName);
            _startedAtUtc = _clock.UtcNow;
            _outputPath = path;
            _enabled = true;
        }
    }

    public void StopRecording()
    {
        lock (_lock)
        {
            _enabled = false;
            _recorder?.Dispose();
            _recorder = null;
        }
    }

    public void OnZoneChanged(AreaIdentity newArea) { }

    public PluginTickResult OnTick(
        ScriptGameSnapshot snap,
        WorldModel world,
        InputArbiter arbiter,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(snap);
        ct.ThrowIfCancellationRequested();

        lock (_lock)
        {
            if (!_enabled || _recorder is null)
                return new PluginTickResult(false, DecisionBand.Idle, "inactive");

            var virtualTimeMs = Math.Max(0L, (long)(_clock.UtcNow - _startedAtUtc).TotalMilliseconds);
            _recorder.Record(snap, virtualTimeMs);
            return new PluginTickResult(false, DecisionBand.Idle, $"recorded_frame:{_recorder.FrameCount}");
        }
    }

    public void Dispose() => StopRecording();
}
