using NumVec2 = System.Numerics.Vector2;
using POE2Radar.Core.BuildEngine;
using POE2Radar.Core.Combat;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Core.Time;
using POE2Radar.Overlay.Automation;
using POE2Radar.Overlay.Combat;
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
    private const string CheckpointPattern = "Resurrect at Checkpoint|Respawn at Checkpoint|Checkpoint|在記錄點重生|在记录点重生|在檢查點復活|在检查点复活|記錄點|记录点|檢查點|检查点";
    private const string HideoutPattern    = "Resurrect at Hideout|Respawn at Hideout|Hideout|在藏身處重生|在藏身处重生|在藏身處復活|在藏身处复活|藏身處|藏身处";
    private const string TownPattern       = "Resurrect in Town|Respawn in Town|Town|在城鎮重生|在城镇重生|在城鎮復活|在城镇复活|城鎮|城镇";
    private const string AnyResurrectPat   = "Resurrect|Respawn|重生|復活|复活";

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
        var scale = dlg.CanvasHeight > 0f && snap.WindowHeight > 0 ? snap.WindowHeight / (double)dlg.CanvasHeight : 1.0;
        screenX = snap.WindowX + (int)Math.Round((node.X + node.Width * 0.5) * scale);
        screenY = snap.WindowY + (int)Math.Round((node.Y + node.Height * 0.5) * scale);
        label = node.Text;
        return true;
    }
}

/// <summary>
/// Band 2 (HazardDodge) high-frequency Collision Monitor plugin that synthesizes multi-shape
/// Actor Action windups (Circle/Cone/Line), Velocity Obstacles, Boss charges, and ground AoE hazards,
/// plans TTC-tiered escapes via <see cref="TacticalPositioningEngine.PlanHazardEscape"/> with
/// interactable keepout awareness, and preempts Combat via <see cref="InputPriority.HazardDodge"/>.
/// </summary>
public sealed class HazardDodgePlugin : IPlugin
{
    private const ushort DodgeRollVk = 0x20;
    private readonly IClock _clock;
    private readonly TargetVelocityTracker _velocity = new();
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
        _velocity.Clear();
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

        if (!Enabled || !snap.InGame || snap.Vitals is { IsDead: true } || snap.ModalOverlay is { IsOpen: true })
            return new PluginTickResult(false, Band, "skip");

        var now = _clock.UtcNow;
        var nowMs = (long)(now - DateTime.UnixEpoch).TotalMilliseconds;
        if (snap.Entities is { Count: > 0 } entities)
        {
            for (var i = 0; i < entities.Count; i++)
            {
                var e = entities[i];
                if (e.Id == 0 || e.IsFriendly) continue;
                if ((e.Category == Poe2Live.EntityCategory.Monster && e.IsAlive)
                    || WorldModel.TryClassifyGroundHazard(e, out _, out _)
                    || WorldModel.IsDynamicGenericEffect(e))
                {
                    _velocity.ObserveOne(nowMs, e.Id, e.Grid);
                }
            }
        }

        var hazards = WorldModel.SynthesizeActionAndVelocityHazards(
            world.FindGroundHazards(54f), snap.Entities, snap.PlayerGrid, _velocity, latencyBudgetMs: 120f);
        if (hazards.Count == 0 || !TryPickMostUrgentHazard(hazards, snap.PlayerGrid, SafetyMargin, out var triggerHazard))
            return new PluginTickResult(false, Band, "safe");

        var hostileMonsters = world.FindHostileMonsters(55f);
        var monsterCoords = new NumVec2[hostileMonsters.Count];
        for (var i = 0; i < hostileMonsters.Count; i++)
            monsterCoords[i] = hostileMonsters[i].Grid;

        var keepoutPoints = ExtractKeepoutPoints(snap, 55f);
        var canRoll = _lastDodgeUtc == DateTime.MinValue
            || (now - _lastDodgeUtc).TotalMilliseconds >= Math.Max(150, DodgeCooldownMs);

        var evasionPolicy = new CombatEvasionPolicy
        {
            Enabled = true,
            BaseHazardMargin = SafetyMargin,
            MaxHazardMargin = MathF.Max(SafetyMargin, 5.2f),
            DodgeRollDistance = MathF.Min(DodgeDistance, 14f),
            DodgeRollCooldownMs = DodgeCooldownMs,
            PreferWalkOutWhenSafe = true,
        };
        var rangePolicy = new CombatRangePolicy
        {
            ForbidRollIntoMonsters = true,
        };

        var plan = TacticalPositioningEngine.PlanHazardEscape(
            snap.PlayerGrid,
            snap.Terrain,
            hazards,
            triggerHazard,
            monsterCoords,
            rangePolicy,
            evasionPolicy,
            canRoll,
            checkRollLanding: false,
            keepoutPoints: keepoutPoints);

        NumVec2 targetGrid;
        GroundHazard effectiveTrigger;
        bool useRoll;

        if (plan.Kind == PositioningMoveKind.NoSafeEscape)
        {
            var fallback = world.ComputeSafeDodgeTarget(DodgeDistance, SafetyMargin);
            if (fallback is not { } fb)
                return new PluginTickResult(false, Band, "safe");
            targetGrid = fb.TargetGrid;
            effectiveTrigger = fb.TriggerHazard;
            useRoll = canRoll;
        }
        else
        {
            targetGrid = plan.TargetGrid;
            effectiveTrigger = triggerHazard;
            useRoll = plan.Kind == PositioningMoveKind.RollEscape && canRoll;
        }

        var (sx, sy) = NavigatorService.ComputeSafeScreenPoint(snap, targetGrid.X, targetGrid.Y);

        if (useRoll)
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
                $"dodge_roll:{effectiveTrigger.ShortName} d={effectiveTrigger.DistanceFromPlayer:F1} -> ({targetGrid.X:F0},{targetGrid.Y:F0})");
        }

        arbiter.MouseClickWithPriority(sx, sy, MouseButton.Left, 110, InputPriority.HazardDodge, ct);
        return new PluginTickResult(
            true,
            Band,
            $"dodge_step:{effectiveTrigger.ShortName} d={effectiveTrigger.DistanceFromPlayer:F1} -> ({targetGrid.X:F0},{targetGrid.Y:F0})");
    }

    private static bool TryPickMostUrgentHazard(
        IReadOnlyList<GroundHazard> hazards,
        NumVec2 playerGrid,
        float margin,
        out GroundHazard best)
    {
        best = default;
        var found = false;
        var bestTtc = float.PositiveInfinity;
        var bestClearance = float.PositiveInfinity;
        var bestWeight = float.NegativeInfinity;

        for (var i = 0; i < hazards.Count; i++)
        {
            var h = hazards[i];
            var clearance = WorldModel.ComputeHazardClearance(playerGrid, h);
            if (clearance > margin)
                continue;

            var ttc = h.TimeToImpactMs > 0f ? h.TimeToImpactMs : (h.IsFromActorAction ? 0f : 180f);
            if (!found
                || ttc < bestTtc - 0.5f
                || (MathF.Abs(ttc - bestTtc) <= 0.5f
                    && (clearance < bestClearance - 0.05f
                        || (MathF.Abs(clearance - bestClearance) <= 0.05f && h.ThreatWeight > bestWeight))))
            {
                best = h;
                bestTtc = ttc;
                bestClearance = clearance;
                bestWeight = h.ThreatWeight;
                found = true;
            }
        }

        return found;
    }

    private static List<NumVec2> ExtractKeepoutPoints(ScriptGameSnapshot snap, float maxDist)
    {
        var points = new List<NumVec2>();
        if (snap.Entities is not { Count: > 0 } entities)
            return points;

        var maxDistSq = maxDist * maxDist;
        for (var i = 0; i < entities.Count; i++)
        {
            var e = entities[i];
            var isKeepout = e.Category == Poe2Live.EntityCategory.Transition
                || (!string.IsNullOrEmpty(e.Metadata)
                    && (e.Metadata.Contains("Waypoint", StringComparison.OrdinalIgnoreCase)
                        || e.Metadata.Contains("Portal", StringComparison.OrdinalIgnoreCase)
                        || e.Metadata.Contains("Checkpoint", StringComparison.OrdinalIgnoreCase)));
            if (!isKeepout)
                continue;

            if (NumVec2.DistanceSquared(e.Grid, snap.PlayerGrid) <= maxDistSq)
                points.Add(e.Grid);
        }

        return points;
    }
}

public sealed record PendingEquipAction(
    string Slot,
    string ItemName,
    double DeltaScore,
    bool Approved,
    string Reason,
    bool PluginOverride = false,
    string ItemId = "",
    string CurrentItemName = "",
    double DpsDeltaPct = 0,
    double EhpDeltaPct = 0);

public sealed record PendingSkillGemAction(
    string GemId,
    string Name,
    string NameZh,
    string Kind,
    string BoundKey,
    string Role,
    int UnlockLevel,
    IReadOnlyList<string> SupportsZh,
    bool NewlyUnlocked,
    string Reason);

/// <summary>
/// Idle-band progression plugin implementing the three auto-progression pillars on top of
/// <see cref="AutoProgressionPlanner"/>, <see cref="EquipmentEvaluator"/>, and <see cref="CombatPluginHost"/>:
/// (1) Auto Passive Tree planning + safe unconfirmed Apply clicking,
/// (2) Auto Item Equip evaluation with anti-bait legality guards + optional JS <c>onEquipCheck(ctx)</c> hook,
/// (3) Auto Skill &amp; Support Gem setup + character-isolated combat rotation sync + optional JS <c>onSkillSetup(ctx)</c> hook.
/// </summary>
public sealed class AutoProgressionPlugin : IPlugin
{
    private readonly object _lock = new();
    private readonly CombatConfigHub _combatHub;
    private readonly IClock _clock;
    private readonly Action<string>? _log;

    private List<EquipmentItem> _bagCandidates = [];
    private int _bagVersion;
    private bool _zoneDirty = true;
    private string _lastFingerprint = "";
    private string _lastCharScope = "";
    private string _lastSyncedRotationKey = "";
    private DateTime _lastApplyClickUtc = DateTime.MinValue;

    private string _profileId = "";
    private string _combatProfileId = "";
    private string _activePluginName = "";
    private string _stageId = "";
    private string _stageNameZh = "";
    private int _lastEvaluatedLevel;
    private int _unspentPassivePoints;
    private int _autoAppliedPassivesCount;
    private int _syncedRotationCount;
    private string _lastSummaryZh = "尚未评估";
    private AutoProgressionPlan? _lastPlan;
    private List<PlannedPassiveStep> _nextPassives = [];
    private List<PendingEquipAction> _pendingEquipActions = [];
    private List<PendingSkillGemAction> _pendingSkillGemActions = [];
    private List<GearAcquisitionTarget> _gearAcquisitionTargets = [];

    public string Name => "AutoProgression";
    public bool Enabled { get; set; } = true;
    public DecisionBand Band => DecisionBand.Idle;
    public int ApplyPassiveCooldownMs { get; set; } = 1500;
    public float SafeMonsterRadius { get; set; } = 36f;

    public string ActiveProfileId { get { lock (_lock) return _profileId; } }
    public string ActiveStageId { get { lock (_lock) return _stageId; } }
    public string ActiveStageNameZh { get { lock (_lock) return _stageNameZh; } }
    public int LastEvaluatedLevel { get { lock (_lock) return _lastEvaluatedLevel; } }
    public int UnspentPassivePoints { get { lock (_lock) return _unspentPassivePoints; } }
    public int AutoAppliedPassivesCount { get { lock (_lock) return _autoAppliedPassivesCount; } }
    public int SyncedRotationCount { get { lock (_lock) return _syncedRotationCount; } }
    public string LastSummaryZh { get { lock (_lock) return _lastSummaryZh; } }
    public AutoProgressionPlan? LastPlan { get { lock (_lock) return _lastPlan; } }
    public IReadOnlyList<PlannedPassiveStep> NextPassives { get { lock (_lock) return [.. _nextPassives]; } }
    public IReadOnlyList<PendingEquipAction> PendingEquipActions { get { lock (_lock) return [.. _pendingEquipActions]; } }
    public IReadOnlyList<PendingSkillGemAction> PendingSkillGemActions { get { lock (_lock) return [.. _pendingSkillGemActions]; } }

    public AutoProgressionPlugin(
        CombatConfigHub combatHub,
        IClock? clock = null,
        Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(combatHub);
        _combatHub = combatHub;
        _clock = clock ?? SystemClock.Instance;
        _log = log;
    }

    public void UpdateBagCandidates(IReadOnlyList<EquipmentItem>? candidates)
    {
        lock (_lock)
        {
            _bagCandidates = candidates is { Count: > 0 }
                ? candidates.Where(c => c is not null).Select(c => c.Clone()).ToList()
                : [];
            _bagVersion++;
        }
    }

    public void OnZoneChanged(AreaIdentity newArea)
    {
        lock (_lock)
        {
            _zoneDirty = true;
            _lastApplyClickUtc = DateTime.MinValue;
        }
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

        if (!Enabled || !snap.InGame)
            return new PluginTickResult(false, Band, "skip");

        var activeCombat = _combatHub.ResolveActiveProfile(out var configVersion, out _);
        var charScope = _combatHub.ActiveCharacterScopeKey ?? "";
        var imported = _combatHub.GetImportedCharacterClone();
        var buildProfile = ResolveBuildProfile(imported, activeCombat);
        if (buildProfile is null)
            return new PluginTickResult(false, Band, "no_build_profile");

        var character = BuildCharacterState(buildProfile, imported, snap);
        var ui = snap.ProgressionUi;
        var effectiveUnspent = Math.Max(0, ui is { UnspentPassivePoints: > 0 }
            ? ui.UnspentPassivePoints
            : character.AvailablePassivePoints);
        character.AvailablePassivePoints = effectiveUnspent;

        List<EquipmentItem> effectiveBag;
        int bagVersion;
        bool zoneDirty;
        string prevCharScope;
        int prevEvaluatedLevel;
        string lastFingerprint;

        lock (_lock)
        {
            effectiveBag = _bagCandidates.Count > 0
                ? _bagCandidates.Select(c => c.Clone()).ToList()
                : character.BagCandidates.Select(c => c.Clone()).ToList();
            bagVersion = _bagVersion;
            zoneDirty = _zoneDirty;
            prevCharScope = _lastCharScope;
            prevEvaluatedLevel = _lastEvaluatedLevel;
            lastFingerprint = _lastFingerprint;
        }

        var scopeSwitched = !string.Equals(prevCharScope, charScope, StringComparison.OrdinalIgnoreCase);
        if (scopeSwitched)
            prevEvaluatedLevel = 0;

        var pluginFile = string.IsNullOrWhiteSpace(activeCombat.CustomPluginName)
            ? ""
            : activeCombat.CustomPluginName.Trim();
        var pluginInfo = string.IsNullOrEmpty(pluginFile) ? null : _combatHub.Plugins.GetInfo(pluginFile);
        if (pluginInfo is not { Valid: true })
        {
            pluginFile = "";
            pluginInfo = null;
        }

        var fingerprint = $"{charScope}|{activeCombat.Id}|{buildProfile.Id}|{configVersion}|{character.Level}|{character.Act}|{character.AreaCode}|{character.StateVersion}|{effectiveUnspent}|{bagVersion}|{pluginFile}";
        var shouldRecompute = scopeSwitched || zoneDirty || !string.Equals(lastFingerprint, fingerprint, StringComparison.Ordinal);

        if (shouldRecompute)
        {
            RecomputeProgression(
                buildProfile,
                activeCombat,
                character,
                effectiveBag,
                effectiveUnspent,
                charScope,
                prevEvaluatedLevel,
                pluginFile,
                pluginInfo,
                fingerprint);
        }
        else
        {
            lock (_lock)
                _unspentPassivePoints = effectiveUnspent;
        }

        // Pillar 1 live UI action: safely click Apply when Passive Tree is open with unconfirmed changes
        var isAlive = snap.Vitals is not { IsDead: true };
        var isSafe = isAlive && world.FindHostileMonsters(SafeMonsterRadius).Count == 0;
        if (activeCombat.Progression.Enabled
            && activeCombat.Progression.AutoAllocatePassives
            && isSafe
            && ui is { IsPassiveTreeOpen: true, UnconfirmedPassiveChanges: > 0, PassiveApplyButton: { } applyBtn })
        {
            var now = _clock.UtcNow;
            bool canClick;
            lock (_lock)
            {
                canClick = _lastApplyClickUtc == DateTime.MinValue
                    || (now - _lastApplyClickUtc).TotalMilliseconds >= Math.Max(300, ApplyPassiveCooldownMs);
            }

            if (canClick)
            {
                var canvasH = ui.CanvasHeight > 0f ? (double)ui.CanvasHeight : 1600.0;
                var scale = snap.WindowHeight > 0 ? snap.WindowHeight / canvasH : 1.0;
                var sx = snap.WindowX + (int)Math.Round((applyBtn.X + applyBtn.Width * 0.5) * scale);
                var sy = snap.WindowY + (int)Math.Round((applyBtn.Y + applyBtn.Height * 0.5) * scale);
                var clicked = arbiter.MouseClickWithPriority(sx, sy, MouseButton.Left, 55, InputPriority.Objective, ct);
                if (clicked)
                {
                    var appliedDelta = Math.Max(1, ui.UnconfirmedPassiveChanges);
                    lock (_lock)
                    {
                        _lastApplyClickUtc = now;
                        _autoAppliedPassivesCount += appliedDelta;
                    }
                    _log?.Invoke($"[AutoProgression] 自动点击确认应用 {appliedDelta} 点天赋更改 ({sx},{sy})");
                    return new PluginTickResult(true, Band, $"auto_apply_passives:{appliedDelta} ({sx},{sy})");
                }
            }
        }

        string summary;
        lock (_lock)
            summary = _lastSummaryZh;

        return new PluginTickResult(false, Band, shouldRecompute ? $"evaluated:{summary}" : "ok");
    }

    public object GetStatusSnapshot()
    {
        lock (_lock)
        {
            return new
            {
                enabled = Enabled,
                profileId = _profileId,
                combatProfileId = _combatProfileId,
                activePluginName = _activePluginName,
                characterScopeKey = _lastCharScope,
                stageId = _stageId,
                stageNameZh = _stageNameZh,
                lastEvaluatedLevel = _lastEvaluatedLevel,
                unspentPassivePoints = _unspentPassivePoints,
                nextPassives = _nextPassives.Select(p => new
                {
                    nodeId = p.NodeId,
                    name = p.Name,
                    nameZh = p.NameZh,
                    kind = p.Kind,
                    pointCost = p.PointCost,
                    actionableNow = p.ActionableNow,
                    chosenAttribute = p.ChosenAttribute,
                    reasonZh = p.ReasonZh,
                }).ToArray(),
                pendingEquipActions = _pendingEquipActions.Select(e => new
                {
                    slot = e.Slot,
                    itemId = e.ItemId,
                    itemName = e.ItemName,
                    currentItemName = e.CurrentItemName,
                    deltaScore = e.DeltaScore,
                    dpsDeltaPct = e.DpsDeltaPct,
                    ehpDeltaPct = e.EhpDeltaPct,
                    approved = e.Approved,
                    reason = e.Reason,
                    pluginOverride = e.PluginOverride,
                }).ToArray(),
                pendingSkillGemActions = _pendingSkillGemActions.Select(s => new
                {
                    gemId = s.GemId,
                    name = s.Name,
                    nameZh = s.NameZh,
                    kind = s.Kind,
                    boundKey = s.BoundKey,
                    role = s.Role,
                    unlockLevel = s.UnlockLevel,
                    supportsZh = s.SupportsZh,
                    newlyUnlocked = s.NewlyUnlocked,
                    reason = s.Reason,
                }).ToArray(),
                gearAcquisitionTargets = _gearAcquisitionTargets.Select(t => new
                {
                    checkpointId = t.CheckpointId,
                    slot = t.Slot.ToString(),
                    itemLevelTarget = t.ItemLevelTarget,
                    priorityStats = t.PriorityStats,
                    needsUpgrade = t.NeedsUpgrade,
                    notesZh = t.NotesZh,
                }).ToArray(),
                autoAppliedPassivesCount = _autoAppliedPassivesCount,
                syncedRotationCount = _syncedRotationCount,
                lastSummaryZh = _lastSummaryZh,
            };
        }
    }

    private void RecomputeProgression(
        BuildProfile buildProfile,
        CombatStrategyProfile activeCombat,
        CharacterState character,
        IReadOnlyList<EquipmentItem> effectiveBag,
        int effectiveUnspent,
        string charScope,
        int prevEvaluatedLevel,
        string pluginFile,
        CombatPluginInfo? pluginInfo,
        string fingerprint)
    {
        var policy = activeCombat.Progression;
        var plan = AutoProgressionPlanner.BuildPlan(
            buildProfile,
            character,
            effectiveBag,
            policy,
            unspentPassivePoints: effectiveUnspent,
            unspentAscendancyPoints: character.AvailableAscendancyPoints);

        // --- Pillar 1: Ordered legal passive tree steps (+ optional JS onPassivePlan hook) ---
        var nextPassives = plan.PassivePlan.ToList();
        if (pluginInfo is { HasPassiveHook: true })
        {
            var passiveCtx = new
            {
                profileId = buildProfile.Id,
                stageId = plan.StageId,
                level = character.Level,
                act = character.Act,
                unspentPassivePoints = effectiveUnspent,
                plannedNodeIds = nextPassives.Select(p => p.NodeId).ToArray(),
            };
            var (preferredNodes, passiveReason, passiveErr) = _combatHub.Plugins.InvokeOnPassivePlan(pluginFile, passiveCtx);
            if (!string.IsNullOrEmpty(passiveErr))
            {
                _log?.Invoke($"[AutoProgression] {passiveErr}");
            }
            else if (preferredNodes is { Count: > 0 })
            {
                nextPassives = ApplyPassivePluginPreferences(buildProfile, character, nextPassives, preferredNodes, passiveReason);
            }
        }

        // --- Pillar 2: Equipment upgrade evaluation (+ anti-bait legality + optional JS onEquipCheck hook) ---
        var isMinionBuild = string.Equals(buildProfile.Scaling.PrimaryOffenseMode, "Minion", StringComparison.OrdinalIgnoreCase);
        var equipActions = new List<PendingEquipAction>();
        string? prioritySlotFromPlugin = null;

        foreach (var swap in plan.EquipmentSwaps)
        {
            var approved = swap.ShouldEquip;
            var reason = swap.ReasonZh;
            var pluginOverride = false;

            var legalityBlocked = swap.NewlyBrokenRequirements > 0
                || (policy.RequireResistanceSafe && swap.ResistanceCapBreached)
                || (isMinionBuild && swap.ReasonZh.Contains("常驻召唤", StringComparison.OrdinalIgnoreCase) && !swap.ShouldEquip)
                || (swap.EhpDeltaPct < -18.0 && character.Goal != BuildGoal.Boss);

            if (pluginInfo is { HasEquipHook: true })
            {
                var equipCtx = new
                {
                    profileId = buildProfile.Id,
                    stageId = plan.StageId,
                    level = character.Level,
                    slot = swap.Slot.ToString(),
                    itemId = swap.ItemId,
                    itemName = swap.CandidateName,
                    currentItemName = swap.CurrentName,
                    shouldEquip = swap.ShouldEquip,
                    scoreDelta = swap.ScoreDelta,
                    dpsDeltaPct = swap.DpsDeltaPct,
                    ehpDeltaPct = swap.EhpDeltaPct,
                    newlyBrokenRequirements = swap.NewlyBrokenRequirements,
                    resistanceCapBreached = swap.ResistanceCapBreached,
                    isMinionBuild,
                    reason = swap.ReasonZh,
                };
                var (pluginApprove, prioritySlot, pluginReason, equipErr) = _combatHub.Plugins.InvokeOnEquipCheck(pluginFile, equipCtx);
                if (!string.IsNullOrEmpty(equipErr))
                {
                    _log?.Invoke($"[AutoProgression] {equipErr}");
                }
                else
                {
                    if (!string.IsNullOrWhiteSpace(prioritySlot))
                        prioritySlotFromPlugin = prioritySlot;

                    if (pluginApprove == false && approved)
                    {
                        approved = false;
                        pluginOverride = true;
                        reason = string.IsNullOrWhiteSpace(pluginReason)
                            ? $"插件否决换装：{swap.ReasonZh}"
                            : $"插件否决换装（{pluginReason}）：{swap.ReasonZh}";
                    }
                    else if (pluginApprove == true && !approved)
                    {
                        if (!legalityBlocked && swap.ScoreDelta > 0)
                        {
                            approved = true;
                            pluginOverride = true;
                            reason = string.IsNullOrWhiteSpace(pluginReason)
                                ? $"插件批准换装：{swap.ReasonZh}"
                                : $"插件批准换装（{pluginReason}）：{swap.ReasonZh}";
                        }
                        else
                        {
                            reason = $"防陷阱合法性保护拦截插件强制换装：{swap.ReasonZh}";
                        }
                    }
                }
            }

            equipActions.Add(new PendingEquipAction(
                Slot: swap.Slot.ToString(),
                ItemName: swap.CandidateName,
                DeltaScore: swap.ScoreDelta,
                Approved: approved,
                Reason: reason,
                PluginOverride: pluginOverride,
                ItemId: swap.ItemId,
                CurrentItemName: swap.CurrentName,
                DpsDeltaPct: swap.DpsDeltaPct,
                EhpDeltaPct: swap.EhpDeltaPct));
        }

        equipActions = equipActions
            .OrderByDescending(e => e.Approved)
            .ThenByDescending(e => !string.IsNullOrWhiteSpace(prioritySlotFromPlugin)
                && string.Equals(e.Slot, prioritySlotFromPlugin, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(e => e.DeltaScore)
            .ToList();

        // --- Pillar 3: Skill / Support / Spirit gem setup (+ optional JS onSkillSetup hook + safe rotation sync) ---
        var stage = StageResolver.ResolveDetailed(buildProfile, character).ExecutableStage;
        var generatedRotation = plan.GeneratedRotation.Select(CloneSkillRule).ToList();
        int? spiritReserveCap = null;
        IReadOnlyList<string>? preferredSkills = null;
        string? skillHookReason = null;

        if (pluginInfo is { HasSkillHook: true })
        {
            var skillCtx = new
            {
                profileId = buildProfile.Id,
                stageId = plan.StageId,
                level = character.Level,
                act = character.Act,
                spiritMax = character.SpiritMax,
                skills = plan.SkillPlan.Select(s => new
                {
                    id = s.SkillId,
                    name = s.Name,
                    nameZh = s.NameZh,
                    key = s.BoundKey,
                    role = s.Role,
                    unlocked = s.Unlocked,
                    supports = s.SupportsZh,
                }).ToArray(),
                spiritGems = stage.SpiritOrderDefault.ToArray(),
                rotation = generatedRotation.Select(r => new { name = r.Name, key = r.Key, role = r.Role, priority = r.Priority }).ToArray(),
            };
            var (prefSkills, spiritCap, reason, skillErr) = _combatHub.Plugins.InvokeOnSkillSetup(pluginFile, skillCtx);
            if (!string.IsNullOrEmpty(skillErr))
            {
                _log?.Invoke($"[AutoProgression] {skillErr}");
            }
            else
            {
                preferredSkills = prefSkills;
                spiritReserveCap = spiritCap;
                skillHookReason = reason;
                if (preferredSkills is { Count: > 0 })
                    ApplySkillPluginPreferences(buildProfile, generatedRotation, preferredSkills);
            }
        }

        var skillGemActions = BuildPendingSkillGemActions(
            buildProfile,
            stage,
            plan.SkillPlan,
            character.Level,
            prevEvaluatedLevel,
            spiritReserveCap,
            skillHookReason);

        // Safely sync generated rotation into the active combat profile ONLY (never mutating unrelated profiles!)
        var rotationSig = string.Join(";", generatedRotation.Select(r => $"{r.Key}:{r.Name}:{r.Priority}"));
        var syncKey = $"{charScope}|{activeCombat.Id}|{buildProfile.Id}|{plan.StageId}|{character.Level}|{rotationSig}";
        var didSyncRotation = false;

        string prevSyncKey;
        lock (_lock)
            prevSyncKey = _lastSyncedRotationKey;

        if (policy.Enabled
            && policy.AutoSyncSkillsOnLevelUp
            && generatedRotation.Count > 0
            && !string.Equals(prevSyncKey, syncKey, StringComparison.Ordinal))
        {
            var updatedProfile = _combatHub.Profiles.Get(activeCombat.Id) ?? activeCombat;
            updatedProfile.Rotation = generatedRotation;
            if (string.IsNullOrWhiteSpace(updatedProfile.BuildProfileId))
                updatedProfile.BuildProfileId = buildProfile.Id;
            _combatHub.Profiles.Save(updatedProfile);
            didSyncRotation = true;
        }

        var approvedEquipCount = equipActions.Count(e => e.Approved);
        var newlyUnlockedGemCount = skillGemActions.Count(g => g.NewlyUnlocked);
        var summaryZh = $"[{buildProfile.NameZh}/{plan.StageNameZh} Lv{character.Level}] 天赋待点:{effectiveUnspent}(方案{nextPassives.Count}步) | 装备推荐:{approvedEquipCount}/{equipActions.Count} | 技能方案:{skillGemActions.Count}(新解锁{newlyUnlockedGemCount})";

        lock (_lock)
        {
            _lastPlan = plan;
            _profileId = buildProfile.Id;
            _combatProfileId = activeCombat.Id;
            _activePluginName = pluginFile;
            _stageId = plan.StageId;
            _stageNameZh = plan.StageNameZh;
            _lastEvaluatedLevel = character.Level;
            _unspentPassivePoints = effectiveUnspent;
            _nextPassives = nextPassives;
            _pendingEquipActions = equipActions;
            _pendingSkillGemActions = skillGemActions;
            _gearAcquisitionTargets = plan.GearAcquisitionTargets?.ToList() ?? [];
            _lastSummaryZh = summaryZh;
            _lastCharScope = charScope;
            _lastFingerprint = fingerprint;
            _zoneDirty = false;
            if (didSyncRotation)
            {
                _lastSyncedRotationKey = syncKey;
                _syncedRotationCount++;
            }
        }

        if (didSyncRotation)
            _log?.Invoke($"[AutoProgression] {summaryZh}");
    }

    private static List<PlannedPassiveStep> ApplyPassivePluginPreferences(
        BuildProfile profile,
        CharacterState character,
        List<PlannedPassiveStep> existingSteps,
        IReadOnlyList<string> preferredNodeIds,
        string? pluginReason)
    {
        var result = new List<PlannedPassiveStep>();
        var addedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var allocated = new HashSet<string>(character.AllocatedPassiveIds, StringComparer.OrdinalIgnoreCase);
        var suffix = string.IsNullOrWhiteSpace(pluginReason) ? " [插件优先]" : $" [插件优先:{pluginReason}]";

        foreach (var prefId in preferredNodeIds)
        {
            if (string.IsNullOrWhiteSpace(prefId) || allocated.Contains(prefId))
                continue;

            var match = existingSteps.FirstOrDefault(s => string.Equals(s.NodeId, prefId, StringComparison.OrdinalIgnoreCase));
            if (match is not null && addedIds.Add(match.NodeId))
            {
                result.Add(match with { ReasonZh = match.ReasonZh + suffix });
                continue;
            }

            var path = PassiveTreeEngine.FindShortestPathToTarget(profile, character, prefId);
            if (path.Reachable && path.NodesToAllocate.Count > 0)
            {
                foreach (var stepNodeId in path.NodesToAllocate)
                {
                    if (!addedIds.Add(stepNodeId)) continue;
                    var node = profile.FindNode(stepNodeId);
                    if (node is null) continue;
                    result.Add(new PlannedPassiveStep(
                        NodeId: node.Id,
                        Name: node.Name,
                        NameZh: string.IsNullOrWhiteSpace(node.NameZh) ? node.Name : node.NameZh,
                        Kind: node.Kind.ToString(),
                        PointCost: Math.Max(1, node.PointCost),
                        ReasonZh: (string.IsNullOrWhiteSpace(node.NotesZh) ? path.NotesZh : node.NotesZh) + suffix,
                        ActionableNow: character.AvailablePassivePoints >= Math.Max(1, node.PointCost)));
                }
            }
        }

        foreach (var step in existingSteps)
        {
            if (addedIds.Add(step.NodeId))
                result.Add(step);
        }

        return result;
    }

    private static void ApplySkillPluginPreferences(
        BuildProfile profile,
        List<CombatSkillRule> rotation,
        IReadOnlyList<string> preferredSkills)
    {
        var rank = 0;
        foreach (var pref in preferredSkills)
        {
            if (string.IsNullOrWhiteSpace(pref)) continue;
            var gem = profile.FindGem(pref);
            var targetName = gem?.Name ?? pref;

            for (var i = 0; i < rotation.Count; i++)
            {
                var r = rotation[i];
                if (string.Equals(r.Role, "basic", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (string.Equals(r.Name, targetName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(r.Name, pref, StringComparison.OrdinalIgnoreCase))
                {
                    r.Priority = Math.Max(r.Priority, 95 - Math.Min(rank, 20));
                    rank++;
                    break;
                }
            }
        }
    }

    private static List<PendingSkillGemAction> BuildPendingSkillGemActions(
        BuildProfile profile,
        BuildStage stage,
        IReadOnlyList<PlannedSkillLink> skillPlan,
        int charLevel,
        int prevLevel,
        int? spiritReserveCap,
        string? skillHookReason)
    {
        var actions = new List<PendingSkillGemAction>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hookSuffix = string.IsNullOrWhiteSpace(skillHookReason) ? "" : $" [插件:{skillHookReason}]";

        foreach (var link in skillPlan)
        {
            var gem = profile.FindGem(link.SkillId);
            var unlockLevel = gem?.UnlockLevel ?? 1;
            var newlyUnlocked = link.Unlocked && prevLevel > 0 && unlockLevel > prevLevel && unlockLevel <= charLevel;
            if (!link.Unlocked && unlockLevel > charLevel + 2)
                continue;

            seenIds.Add(link.SkillId);
            var reason = newlyUnlocked
                ? $"Lv{charLevel} 新解锁核心技能（推荐键位 {link.BoundKey}，辅助：{string.Join("+", link.SupportsZh)}）{hookSuffix}"
                : link.Unlocked
                    ? $"阶段核心技能已就绪（键位 {link.BoundKey}，辅助：{string.Join("+", link.SupportsZh)}）{hookSuffix}"
                    : $"将于 Lv{unlockLevel} 解锁（预设键位 {link.BoundKey}）";

            actions.Add(new PendingSkillGemAction(
                GemId: link.SkillId,
                Name: link.Name,
                NameZh: link.NameZh,
                Kind: gem?.Kind.ToString() ?? "Skill",
                BoundKey: link.BoundKey,
                Role: link.Role,
                UnlockLevel: unlockLevel,
                SupportsZh: link.SupportsZh,
                NewlyUnlocked: newlyUnlocked,
                Reason: reason));
        }

        // Track unlocked / newly unlocked Spirit gems for this stage
        var reservedSpirit = 0;
        foreach (var spiritId in stage.SpiritOrderDefault)
        {
            if (!seenIds.Add(spiritId)) continue;
            var gem = profile.FindGem(spiritId);
            if (gem is null || gem.UnlockLevel > charLevel + 2) continue;

            var unlocked = gem.UnlockLevel <= charLevel;
            var newlyUnlocked = unlocked && prevLevel > 0 && gem.UnlockLevel > prevLevel && gem.UnlockLevel <= charLevel;
            var exceedsCap = spiritReserveCap.HasValue && (reservedSpirit + gem.SpiritCost) > spiritReserveCap.Value;
            if (unlocked && !exceedsCap)
                reservedSpirit += gem.SpiritCost;

            var reason = exceedsCap
                ? $"精魂宝石（需 {gem.SpiritCost} 精魂）超出插件精魂上限 {spiritReserveCap}，暂缓启用"
                : newlyUnlocked
                    ? $"Lv{charLevel} 新解锁精魂光环/常驻技能（需 {gem.SpiritCost} 精魂）{hookSuffix}"
                    : unlocked
                        ? $"阶段精魂配置（需 {gem.SpiritCost} 精魂）{hookSuffix}"
                        : $"将于 Lv{gem.UnlockLevel} 解锁（需 {gem.SpiritCost} 精魂）";

            actions.Add(new PendingSkillGemAction(
                GemId: gem.Id,
                Name: gem.Name,
                NameZh: string.IsNullOrWhiteSpace(gem.NameZh) ? gem.Name : gem.NameZh,
                Kind: "Spirit",
                BoundKey: "Spirit",
                Role: "spirit",
                UnlockLevel: gem.UnlockLevel,
                SupportsZh: Array.Empty<string>(),
                NewlyUnlocked: newlyUnlocked,
                Reason: reason));
        }

        // Track newly unlocked Support gems on level-up
        if (prevLevel > 0 && charLevel > prevLevel)
        {
            foreach (var gem in profile.Gems)
            {
                if (gem.Kind != GemKind.Support) continue;
                if (gem.UnlockLevel <= prevLevel || gem.UnlockLevel > charLevel) continue;
                if (!seenIds.Add(gem.Id)) continue;

                actions.Add(new PendingSkillGemAction(
                    GemId: gem.Id,
                    Name: gem.Name,
                    NameZh: string.IsNullOrWhiteSpace(gem.NameZh) ? gem.Name : gem.NameZh,
                    Kind: "Support",
                    BoundKey: "Support",
                    Role: "support",
                    UnlockLevel: gem.UnlockLevel,
                    SupportsZh: Array.Empty<string>(),
                    NewlyUnlocked: true,
                    Reason: $"Lv{charLevel} 新解锁辅助宝石，可镶嵌至对应阶段主技能"));
            }
        }

        return actions;
    }

    private BuildProfile? ResolveBuildProfile(CharacterState? imported, CombatStrategyProfile activeCombat)
    {
        if (imported is not null && !string.IsNullOrWhiteSpace(imported.ProfileId))
        {
            var fromImported = _combatHub.Builds.GetProfile(imported.ProfileId);
            if (fromImported is not null) return fromImported;
        }

        var hubBuildId = _combatHub.ActiveCharacterBuildProfileId;
        if (!string.IsNullOrWhiteSpace(hubBuildId))
        {
            var fromHub = _combatHub.Builds.GetProfile(hubBuildId);
            if (fromHub is not null) return fromHub;
        }

        if (!string.IsNullOrWhiteSpace(activeCombat.BuildProfileId))
        {
            var fromCombat = _combatHub.Builds.GetProfile(activeCombat.BuildProfileId);
            if (fromCombat is not null) return fromCombat;
        }

        return _combatHub.Builds.ListProfiles().FirstOrDefault();
    }

    internal static CharacterState BuildCharacterState(
        BuildProfile profile,
        CharacterState? imported,
        ScriptGameSnapshot snap)
    {
        var mem = snap.CharacterMemory is { HasData: true } cm ? cm : null;
        if (imported is not null)
        {
            var clone = imported.Clone();
            var liveLevel = mem is { Level: > 0 } ? Math.Max(snap.PlayerLevel, mem.Level) : snap.PlayerLevel;
            if (liveLevel > 1 || (liveLevel >= 1 && clone.Level <= 1))
                clone.Level = liveLevel;
            if (!string.IsNullOrWhiteSpace(snap.AreaCode))
            {
                clone.AreaCode = snap.AreaCode;
                clone.Act = InferActFromAreaCode(snap.AreaCode, clone.Level);
            }
            if (mem is not null)
            {
                if (!string.IsNullOrWhiteSpace(mem.Name))
                    clone.Name = mem.Name;
                var curStats = StatCalculator.Compute(profile, clone);
                if (mem.Strength > 0 || mem.Dexterity > 0 || mem.Intelligence > 0)
                {
                    var baseNow = clone.BaseAttributes.IsZero ? profile.BaseAttributes : clone.BaseAttributes;
                    var nonBaseStr = curStats.Attributes.Strength - baseNow.Strength;
                    var nonBaseDex = curStats.Attributes.Dexterity - baseNow.Dexterity;
                    var nonBaseInt = curStats.Attributes.Intelligence - baseNow.Intelligence;
                    var adjStr = Math.Max(0, mem.Strength - nonBaseStr);
                    var adjDex = Math.Max(0, mem.Dexterity - nonBaseDex);
                    var adjInt = Math.Max(0, mem.Intelligence - nonBaseInt);
                    if (adjStr > 0 || adjDex > 0 || adjInt > 0)
                        clone.BaseAttributes = new AttributeSet(adjStr, adjDex, adjInt);
                }
                if (mem.MaxSpirit > 0)
                {
                    var nonBaseSpirit = curStats.SpiritMax - clone.SpiritMax;
                    clone.SpiritMax = Math.Max(0, mem.MaxSpirit - nonBaseSpirit);
                }
                clone.DataSource = "live_memory";
                if (snap.CapturedAtUtc is { } capMem)
                    clone.ObservedAtUtc = new DateTimeOffset(capMem, TimeSpan.Zero);
            }
            return clone;
        }

        var level = Math.Max(1, mem is { Level: > 0 } ? Math.Max(snap.PlayerLevel, mem.Level) : snap.PlayerLevel);
        var area = snap.AreaCode ?? "";
        var baseAttrs = mem is not null && (mem.Strength > 0 || mem.Dexterity > 0 || mem.Intelligence > 0)
            ? new AttributeSet(mem.Strength, mem.Dexterity, mem.Intelligence)
            : (profile.BaseAttributes with { });
        var ch = new CharacterState
        {
            Name = !string.IsNullOrWhiteSpace(mem?.Name) ? mem!.Name : (snap.PlayerName ?? ""),
            ProfileId = profile.Id,
            ClassName = profile.ClassName,
            Level = level,
            Act = InferActFromAreaCode(area, level),
            AreaCode = area,
            BaseAttributes = baseAttrs,
            SpiritMax = mem is { MaxSpirit: > 0 } ? mem.MaxSpirit : 0,
            AvailablePassivePoints = Math.Max(0, snap.ProgressionUi?.UnspentPassivePoints ?? 0),
            DataSource = mem is not null ? "live_memory" : (snap.InGame ? "host_snapshot" : "unknown"),
            ObservedAtUtc = snap.CapturedAtUtc is { } cap ? new DateTimeOffset(cap, TimeSpan.Zero) : null,
        };
        if (!string.IsNullOrWhiteSpace(profile.PassiveTree.ClassStartNodeId))
            ch.AllocatedPassiveIds.Add(profile.PassiveTree.ClassStartNodeId);
        return ch;
    }

    private static int InferActFromAreaCode(string areaCode, int level)
    {
        if (!string.IsNullOrWhiteSpace(areaCode))
        {
            var code = areaCode.Trim();
            var cruel = code.StartsWith("C_", StringComparison.OrdinalIgnoreCase);
            var trimmed = cruel ? code[2..] : code;
            if (trimmed.Length >= 2 && (trimmed[0] == 'G' || trimmed[0] == 'g') && char.IsDigit(trimmed[1]))
            {
                var n = trimmed[1] - '0';
                if (cruel && n is >= 1 and <= 3) return n + 3;
                if (n is >= 1 and <= 6) return n;
            }
        }
        return level switch
        {
            <= 16 => 1,
            <= 32 => 2,
            <= 45 => 3,
            <= 54 => 4,
            <= 60 => 5,
            _ => 6,
        };
    }

    private static CombatSkillRule CloneSkillRule(CombatSkillRule r) => new()
    {
        Name = r.Name,
        Key = r.Key,
        Role = r.Role,
        CooldownMs = r.CooldownMs,
        MinManaPct = r.MinManaPct,
        MinTargets = r.MinTargets,
        MaxRange = r.MaxRange,
        HoldMs = r.HoldMs,
        Priority = r.Priority,
        BossOrRareOnly = r.BossOrRareOnly,
        CastWhileMoving = r.CastWhileMoving,
        Enabled = r.Enabled,
        DeliveryKind = r.DeliveryKind,
        ProjectileSpeed = r.ProjectileSpeed,
        SynergyGroup = r.SynergyGroup,
        SynergyRole = r.SynergyRole,
        SynergyMinSetups = r.SynergyMinSetups,
        SynergyMaxSetups = r.SynergyMaxSetups,
        SynergyExpiryMs = r.SynergyExpiryMs,
        SynergyMinDist = r.SynergyMinDist,
        SynergyMaxDist = r.SynergyMaxDist,
        RequiresTargetFrozen = r.RequiresTargetFrozen,
        SynergyFallbackKey = r.SynergyFallbackKey,
        SkillCategory = r.SkillCategory,
        RequiresMinionSacrifice = r.RequiresMinionSacrifice,
        RequiresCorpse = r.RequiresCorpse,
        MinAliveMinions = r.MinAliveMinions,
        DoNotRecastWhilePersistentActive = r.DoNotRecastWhilePersistentActive,
    };
}
