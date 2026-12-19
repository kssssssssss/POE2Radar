using NumVec2 = System.Numerics.Vector2;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Core.Time;
using POE2Radar.Overlay.Automation;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Modules;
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

        if (!Enabled || !_engine.Enabled || !snap.InGame || snap.Vitals is not { } vitals || vitals.IsDead)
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

/// <summary>
/// High-priority Survival plugin that detects player death (<c>HpUnreserved &gt; 0 &amp;&amp; HpCur &lt;= 0</c>)
/// or an open Resurrect overlay, preempts all combat/navigation/flask actions while dead, and clicks
/// the preferred bilingual Respawn button (Checkpoint &gt; Hideout &gt; Town) with High-DPI canvas scaling
/// plus a safe delayed fallback click if UI text offsets drift.
/// </summary>
public sealed class DeathRecoveryPlugin : IPlugin
{
    private const string CheckpointPattern = "Resurrect at Checkpoint|Respawn at Checkpoint|在檢查點復活|在检查点复活|檢查點|检查点";
    private const string HideoutPattern    = "Resurrect at Hideout|Respawn at Hideout|在藏身處復活|在藏身处复活|藏身處|藏身处";
    private const string TownPattern       = "Resurrect in Town|Respawn in Town|在城鎮復活|在城镇复活|城鎮|城镇";
    private const string AnyResurrectPat   = "Resurrect|Respawn|復活|复活";

    private readonly IClock _clock;
    private DateTime _deadSinceUtc = DateTime.MinValue;
    private DateTime _lastClickUtc = DateTime.MinValue;

    public string Name => "DeathRecovery";
    public bool Enabled { get; set; } = true;
    public DecisionBand Band => DecisionBand.Survival;
    public bool PreferCheckpoint { get; set; } = true;
    public int ClickCooldownMs { get; set; } = 1500;
    public int FallbackCenterDelayMs { get; set; } = 2500;
    public bool EnableFallbackCenterClick { get; set; } = true;
    public int ResurrectAttempts { get; private set; }

    public DeathRecoveryPlugin(IClock? clock = null)
    {
        _clock = clock ?? SystemClock.Instance;
    }

    public void OnZoneChanged(AreaIdentity newArea)
    {
        _deadSinceUtc = DateTime.MinValue;
        _lastClickUtc = DateTime.MinValue;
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

        var isDead = snap.Vitals is { IsDead: true };
        var resOpen = snap.ResurrectDialog is { IsOpen: true };
        if (!snap.InGame || (!isDead && !resOpen))
        {
            _deadSinceUtc = DateTime.MinValue;
            return new PluginTickResult(false, Band, "alive");
        }

        if (!Enabled)
            return new PluginTickResult(true, Band, "dead_auto_resurrect_disabled");

        var now = _clock.UtcNow;
        if (_deadSinceUtc == DateTime.MinValue)
            _deadSinceUtc = now;

        if (_lastClickUtc != DateTime.MinValue && (now - _lastClickUtc).TotalMilliseconds < Math.Max(300, ClickCooldownMs))
            return new PluginTickResult(true, Band, "waiting_resurrect_cooldown");

        if (TryPickButton(snap, PreferCheckpoint, out var btnText, out var sx, out var sy))
        {
            arbiter.MouseClickWithPriority(sx, sy, MouseButton.Left, 50, InputPriority.Survival, ct);
            _lastClickUtc = now;
            ResurrectAttempts++;
            return new PluginTickResult(true, Band, $"resurrect_click:{btnText} ({sx},{sy})");
        }

        if (EnableFallbackCenterClick
            && (now - _deadSinceUtc).TotalMilliseconds >= Math.Max(500, FallbackCenterDelayMs)
            && snap.WindowWidth > 0 && snap.WindowHeight > 0)
        {
            var fx = snap.WindowX + (int)Math.Round(snap.WindowWidth * 0.50);
            var fy = snap.WindowY + (int)Math.Round(snap.WindowHeight * 0.72);
            arbiter.MouseClickWithPriority(fx, fy, MouseButton.Left, 50, InputPriority.Survival, ct);
            _lastClickUtc = now;
            ResurrectAttempts++;
            return new PluginTickResult(true, Band, $"resurrect_fallback_click ({fx},{fy})");
        }

        return new PluginTickResult(true, Band, "waiting_resurrect_ui");
    }

    internal static bool TryPickButton(
        ScriptGameSnapshot snap,
        bool preferCheckpoint,
        out string label,
        out int screenX,
        out int screenY)
    {
        label = "";
        screenX = screenY = 0;
        var dlg = snap.ResurrectDialog;
        if (dlg is null || !dlg.IsOpen || dlg.Buttons.Count == 0)
            return false;

        string[] order = preferCheckpoint
            ? [CheckpointPattern, HideoutPattern, TownPattern, AnyResurrectPat]
            : [TownPattern, HideoutPattern, CheckpointPattern, AnyResurrectPat];

        Poe2Live.UiNode? chosen = null;
        foreach (var pattern in order)
        {
            foreach (var b in dlg.Buttons)
            {
                if (b.Visible && ScriptHostContext.MatchesPattern(b.Text, pattern))
                {
                    chosen = b;
                    break;
                }
            }
            if (chosen is not null) break;
        }
        chosen ??= dlg.Buttons[0];

        var node = chosen.Value;
        var scaleX = dlg.CanvasWidth > 0f && snap.WindowWidth > 0 ? snap.WindowWidth / (double)dlg.CanvasWidth : 1.0;
        var scaleY = dlg.CanvasHeight > 0f && snap.WindowHeight > 0 ? snap.WindowHeight / (double)dlg.CanvasHeight : 1.0;
        screenX = snap.WindowX + (int)Math.Round((node.X + node.Width * 0.5) * scaleX);
        screenY = snap.WindowY + (int)Math.Round((node.Y + node.Height * 0.5) * scaleY);
        label = node.Text;
        return true;
    }
}

/// <summary>
/// Band 2 (HazardDodge) plugin that monitors ground AoE skills, boss telegraphs, daemons,
/// and enemy projectiles via <see cref="WorldModel.ComputeSafeDodgeTarget"/> and executes
/// a walkable dodge-roll (Space) or quick step out of the danger zone before Combat runs.
/// </summary>
public sealed class HazardDodgePlugin : IPlugin
{
    private const ushort DodgeRollVk = 0x20;
    private readonly IClock _clock;
    private DateTime _lastDodgeUtc = DateTime.MinValue;

    public string Name => "HazardDodge";
    public bool Enabled { get; set; } = true;
    public DecisionBand Band => DecisionBand.HazardDodge;
    public int DodgeCooldownMs { get; set; } = 450;
    public float DodgeDistance { get; set; } = 18f;
    public float SafetyMargin { get; set; } = 3.5f;
    public int DodgeCount { get; private set; }

    public HazardDodgePlugin(IClock? clock = null)
    {
        _clock = clock ?? SystemClock.Instance;
    }

    public void OnZoneChanged(AreaIdentity newArea)
    {
        _lastDodgeUtc = DateTime.MinValue;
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

        if (!Enabled || !snap.InGame || snap.Vitals is { IsDead: true })
            return new PluginTickResult(false, Band, "skip");

        var dodge = world.ComputeSafeDodgeTarget(DodgeDistance, SafetyMargin);
        if (dodge is not { } plan)
            return new PluginTickResult(false, Band, "safe");

        var now = _clock.UtcNow;
        var (sx, sy) = NavigatorService.ComputeSafeScreenPoint(snap, plan.TargetGrid.X, plan.TargetGrid.Y);
        var canRoll = _lastDodgeUtc == DateTime.MinValue
            || (now - _lastDodgeUtc).TotalMilliseconds >= Math.Max(150, DodgeCooldownMs);

        if (canRoll)
        {
            arbiter.Execute(InputPriority.HazardDodge, inp =>
            {
                inp.MouseMove(sx, sy);
                inp.Tap(DodgeRollVk, 40, ct);
            }, ct);
            _lastDodgeUtc = now;
            DodgeCount++;
            return new PluginTickResult(
                true,
                Band,
                $"dodge_roll:{plan.TriggerHazard.ShortName} d={plan.TriggerHazard.DistanceFromPlayer:F1} -> ({plan.TargetGrid.X:F0},{plan.TargetGrid.Y:F0})");
        }

        arbiter.MouseClickWithPriority(sx, sy, MouseButton.Left, 90, InputPriority.HazardDodge, ct);
        return new PluginTickResult(
            true,
            Band,
            $"dodge_step:{plan.TriggerHazard.ShortName} d={plan.TriggerHazard.DistanceFromPlayer:F1} -> ({plan.TargetGrid.X:F0},{plan.TargetGrid.Y:F0})");
    }
}
