using System.Diagnostics;
using NumVec2 = System.Numerics.Vector2;
using POE2Radar.Core.BuildEngine;
using POE2Radar.Core.Combat;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Core.Geometry;
using POE2Radar.Core.Pathfinding;
using POE2Radar.Core.Time;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Scripting;

namespace POE2Radar.Overlay.Simulation;

public enum StrictAttackOutcome
{
    NotCast,
    Missed,
    WrongTarget,
    HitImmune,
    HitDamaged,
    InFlight,
    Unknown,
}

public enum SimSkillDelivery
{
    InstantPoint,
    GroundAoE,
    LinearProjectile,
}

public enum SimStrafePattern
{
    Constant,
    SuddenStop,
    PeriodicReverse,
}

/// <summary>
/// Scenario-owned skill slot definition. Never derived from the strategy under test.
/// </summary>
public sealed record SimSkillSlot(
    string Name,
    int ManaCost,
    int CooldownMs,
    SimSkillDelivery Delivery,
    float ProjectileSpeed = 68f,
    float HitRadius = 2.3f,
    float Range = 46f,
    int Damage = 45,
    bool IsMovementSkill = false,
    bool IsEmpty = false,
    float MovementDistance = 0f,
    string EmptyOrBlockedReason = "",
    string SkillCategory = "",
    string Element = "Physical");

/// <summary>
/// Scenario-owned persistent minion specification for opt-in minion combat simulation.
/// </summary>
public sealed record SimMinionSpec(
    string SkillId,
    string Name,
    string NameZh,
    MinionOriginKind Origin,
    int Count,
    int HpMax = 100,
    int DamagePerHit = 18,
    int AttackIntervalMs = 1000,
    float AttackRange = 28f,
    int ReviveMs = 4000,
    int SpiritPerUnit = 0,
    bool Enabled = true,
    bool Unlocked = true,
    string SourceItemId = "",
    int MaxCap = 0,
    string Element = "Physical");

/// <summary>
/// Opt-in configuration for independent, lethal minion and Witch combo simulation.
/// Default is null and EnableMinionPhysics = false so all legacy scenarios remain untouched.
/// </summary>
public sealed record MinionSimConfig(
    string OwnerCharacterId = "witch_fresh_01",
    bool OwnerVerified = true,
    bool EmitMinionSnapshot = true,
    IReadOnlyList<SimMinionSpec>? PersistentMinions = null,
    int UnverifiedFriendlyCount = 0,
    int EnemyMinionCleaveDamage = 0,
    float EnemyDamageToPlayerPerSec = 0f,
    bool LethalPlayerPressure = false,
    int EnemyMinionCleaveIntervalMs = 1500,
    int InitialCorpsesNearby = 0,
    bool RagingSpiritsActive = false,
    bool UnearthSpawnsWithoutCorpse = true,
    int BoneConstructDamage = 14,
    int BoneConstructAttackIntervalMs = 900,
    int BoneConstructDurationMs = 4000,
    int BoneConstructMaxCap = 4,
    int RagingSpiritDamage = 18,
    int RagingSpiritAttackIntervalMs = 800,
    int RagingSpiritDurationMs = 4000,
    int RagingSpiritMaxCap = 5,
    string PlayerName = "",
    string PlayerMetadata = "",
    int PlayerLevel = 0);

/// <summary>
/// Explicit action metadata passed by the decision layer so the simulator never guesses
/// intended target IDs by proximity to the aim point.
/// </summary>
public sealed record StrictActionIntent(
    int DecisionActionId,
    uint? IntendedTargetId,
    string? SkillName,
    SimSkillDelivery? Delivery,
    string Initiator,
    string Reason = "");

/// <summary>
/// Optional interface implemented by simulation runtimes to receive explicit decision intent
/// and expose scenario-owned confirmed skill bar metadata (without leaking future state).
/// </summary>
public interface ISimActionIntentSink
{
    void SetPendingIntent(StrictActionIntent intent);
    void ClearPendingIntent();
    IReadOnlyDictionary<string, SimSkillSlot>? GetDeclaredSkillBar();
    StrictAttackTrace? GetAttackTraceForDecision(int decisionActionId);
}

public sealed record StrictAttackTrace(
    int ActionId,
    long VirtualMs,
    string InputKey,
    int AimScreenX,
    int AimScreenY,
    float AimGridX,
    float AimGridY,
    NumVec2 PlayerPos,
    uint? HitTargetId,
    StrictAttackOutcome Outcome,
    int DamageDealt,
    double AimErrorGrid,
    uint? IntendedTargetId = null,
    int DecisionActionId = 0,
    SimSkillDelivery Delivery = SimSkillDelivery.InstantPoint,
    string Initiator = "raw_input",
    string Note = "");

public sealed record StrictMoveAttribution(
    long VirtualMs,
    string Initiator,
    float BeforeDist,
    float AfterDist,
    float PlayerDeltaCells,
    bool WasUnexpectedCloseIn);

public sealed record StrictThreatTimeline(
    uint HazardId,
    string Metadata,
    NumVec2 Center,
    float Radius,
    long VisibleAtMs,
    long DetonateAtMs,
    long FadeAtMs,
    int Damage,
    long? FirstDodgeAtMs,
    float PlayerDistAtVisible,
    float PlayerDistAtDetonate,
    bool PlayerHit,
    bool PlayerKilledByThis);

public sealed record StrictWaitSample(
    long StartMs,
    long EndMs,
    int DurationMs,
    string Source,
    bool WasActionableIdle);

public sealed record StrictHazardSpec(
    uint Id,
    string Metadata,
    float X,
    float Y,
    float Radius,
    long VisibleAtMs,
    long DetonateAtMs,
    long FadeAtMs,
    int Damage,
    bool TrackPlayerOnSpawn = false,
    string SkillTag = "",
    string Element = "Physical",
    int TickIntervalMs = 0,
    long TrackUntilMs = -1,
    float CullBelowHpPct = 0f,
    float SlowMultiplier = 1f,
    float? VisualScaleOverride = null,
    bool DodgeIframeAvoidable = false);

public sealed record StrictBossActionSpec(
    long TriggerAtMs,
    string SkillName,
    string ShapeHint,
    float StartupMs,
    float ActiveMs,
    float RecoveryMs,
    float Range,
    float WidthOrRadius,
    float HalfAngleDeg,
    int Damage,
    bool AimAtPlayerOnStart = true,
    float FixedAngleRad = float.NaN,
    bool IsChargeDash = false,
    float ChargeSpeed = 36f,
    string Element = "Physical",
    float CullBelowHpPct = 0f,
    bool ReverseDirection = false,
    bool LeapToDest = false,
    bool UnavoidableByIframe = false);

public sealed record StrictHostileProjectileSpec(
    uint Id,
    string Metadata,
    float SpawnX,
    float SpawnY,
    float Speed,
    float HitRadius,
    long SpawnAtMs,
    int Damage,
    bool AimAtPlayerOnSpawn = true,
    float FixedDirX = 1f,
    float FixedDirY = 0f,
    float MaxRange = 80f,
    string SkillTag = "",
    string Element = "Physical");

public sealed record StrictUnknownVisualSpec(
    uint EntityId,
    string Metadata,
    float X,
    float Y,
    float Scale,
    long SpawnAtMs,
    long ExpireAtMs);

public sealed record StrictEnemySpec(
    uint Id,
    string Metadata,
    float X,
    float Y,
    int HpMax,
    bool IsBoss = false,
    Poe2Live.Rarity Rarity = Poe2Live.Rarity.Normal,
    float MoveSpeed = 0f,
    float MeleeDamage = 18f,
    int MeleeIntervalMs = 900,
    float StrafeSpeed = 0f,
    bool StartsUntargetable = false,
    long BecomeTargetableAtMs = 0,
    long PhaseInvulnStartMs = -1,
    long PhaseInvulnEndMs = -1,
    SimStrafePattern StrafePattern = SimStrafePattern.Constant,
    long StrafeStopAtMs = -1,
    int StrafeReverseIntervalMs = 0,
    long TempMissingStartMs = -1,
    long TempMissingEndMs = -1,
    IReadOnlyList<StrictBossActionSpec>? BossActions = null,
    int FireRes = 0,
    int ColdRes = 0,
    int LightningRes = 0,
    int ChaosRes = 0,
    int PhysicalMitPct = 0,
    string MeleeElement = "Physical",
    float MeleeRange = 7.5f);

public readonly record struct BossArenaEnemyView(
    uint Id,
    string Metadata,
    float X,
    float Y,
    int HpCur,
    int HpMax,
    bool IsBoss,
    bool IsAlive,
    bool IsTargetable,
    bool HasActiveAction);

public interface IBossArenaPhysicsHook
{
    void OnStep(BossArenaSimContext ctx, int dtMs);
    void OnEnemyDamaged(BossArenaSimContext ctx, uint enemyId, int prevHp, ref int newHp);
    void OnEnemyKilled(BossArenaSimContext ctx, uint enemyId, string metadata);
    void OnPlayerDamaged(BossArenaSimContext ctx, string skillId, string element, int rawDmg, int mitigatedDmg, bool wasFatal);
}

public sealed record StrictScenarioConfig(
    string Name,
    string AreaCode,
    uint AreaHash,
    int Seed,
    int GridWidth,
    int GridHeight,
    byte[] Walkable,
    float SpawnX,
    float SpawnY,
    int PlayerHpMax,
    int PlayerManaStart,
    int PlayerManaMax,
    IReadOnlyList<StrictEnemySpec> Enemies,
    IReadOnlyList<StrictHazardSpec> Hazards,
    bool UseProjectileFlight = false,
    float ProjectileSpeed = 68f,
    float HitRadius = 3.2f,
    float AttackRange = 46f,
    int AttackDamage = 45,
    int SkillManaCost = 8,
    float DodgeRollMaxDistance = 8.0f,
    int DodgeRollCooldownMs = 600,
    int WindowX = 100,
    int WindowY = 40,
    int WindowWidth = 1920,
    int WindowHeight = 1080,
    bool RequireFocus = true,
    long UnfocusStartMs = -1,
    long UnfocusEndMs = -1,
    IReadOnlyDictionary<string, SimSkillSlot>? SkillBar = null,
    int SnapshotDelayMs = 0,
    long BudgetMs = 0,
    bool HideSkillBarFromStrategy = false,
    int SkillBarStaleAgeMs = 0,
    bool EnableComboPhysics = false,
    bool EnableMinionPhysics = false,
    MinionSimConfig? MinionConfig = null,
    IReadOnlyList<StrictHostileProjectileSpec>? HostileProjectiles = null,
    IReadOnlyList<StrictUnknownVisualSpec>? UnknownVisuals = null,
    int PlayerFireRes = 0,
    int PlayerColdRes = 0,
    int PlayerLightningRes = 0,
    int PlayerChaosRes = 0,
    int PlayerEsMax = 0,
    IBossArenaPhysicsHook? BossArenaHook = null,
    float PlayerWalkSpeedCellsPerSec = 20f,
    bool RecordReplay = false,
    int ReplaySampleIntervalMs = 50);

public sealed record StrictSimulationMetrics(
    string ScenarioName,
    string AreaCode,
    int Seed,
    bool PlayerDied,
    long? FirstDeathAtMs,
    string FirstFatalEvent,
    bool TargetBossKilled,
    long TotalVirtualMs,
    long RealWallMs,
    int TotalActions,
    int AttackAttempts,
    int HitsDamaged,
    int HitsImmune,
    int Misses,
    int WrongTargetHits,
    int DodgeRolls,
    int LeftClickMoves,
    int UnexpectedCloseInMoves,
    double MinDistToBoss,
    double TimeBelowSafeRangeMs,
    int AvoidableHazardsTotal,
    int AvoidableHazardsHit,
    int WaitP50Ms,
    int WaitP95Ms,
    int WaitMaxMs,
    int ActionableIdleP95Ms,
    int ActionableIdleMaxMs,
    IReadOnlyList<StrictThreatTimeline> Threats,
    IReadOnlyList<StrictAttackTrace> AttackTraces,
    IReadOnlyList<string> PreDeathRingBuffer,
    int NotCastCount = 0,
    int InFlightUnresolved = 0,
    int UnknownOutcomeCount = 0,
    long DeadlineOvershootMs = 0,
    double PlayerMovedCloserCells = 0.0,
    double EnemyChasedCloserCells = 0.0,
    long? FirstCloseInAtMs = null,
    bool TargetsCrossed = false,
    int TargetSwitchCount = 0,
    IReadOnlyList<StrictMoveAttribution>? MoveAttributions = null,
    long? FirstEffectiveDamageMs = null,
    int SynergySetupCasts = 0,
    int SynergyOpportunities = 0,
    int SynergyTriggersConfirmed = 0,
    int ComboBonusDamage = 0,
    int PlayerDirectDamageDealt = 0,
    int MinionDamageDealt = 0,
    int MinionAttackCount = 0,
    int MinionDeaths = 0,
    int MinionDowntimeMs = 0,
    int InvalidSkillDispatches = 0,
    int DuplicatePersistentSummonCasts = 0,
    int TargetTemporarilyMissingEvents = 0,
    int BossActionHazardsTotal = 0,
    int BossActionHazardsHit = 0,
    int HostileProjectilesTotal = 0,
    int HostileProjectilesHit = 0,
    int RollsIntoMonsterPack = 0);

public sealed record SimReplayPoint(float X, float Y);

public sealed record SimReplayFogRing(float CenterX, float CenterY, float Radius);

public sealed record SimReplayMinion(
    int Id,
    string ShortName,
    float X,
    float Y,
    int Hp,
    int HpMax,
    bool IsTemp);

public sealed record SimReplayEnemy(
    uint Id,
    string ShortName,
    float X,
    float Y,
    int Hp,
    int HpMax,
    bool IsBoss,
    bool IsTargetable,
    bool IsAlive,
    string ActionName,
    string ActionPhase,
    float ActionProgress,
    int Phase = 1,
    float Rotation = 0f);

public sealed record SimReplayHazard(
    uint Id,
    string ShortName,
    string Shape,
    float X,
    float Y,
    float Radius,
    float DirX,
    float DirY,
    float Length,
    float HalfAngleDeg,
    float ThreatWeight,
    float Progress,
    bool Detonating,
    string Element = "Physical",
    bool IsDegen = false);

public sealed record SimReplayProjectile(
    float X,
    float Y,
    float Vx,
    float Vy,
    bool IsHostile,
    float Radius,
    string Element = "Physical",
    string ShortName = "");

public sealed record SimReplayEvent(
    string Kind,
    string Text,
    float X,
    float Y,
    int Dmg = 0);

public sealed record SimReplayFrame(
    long TMs,
    float Px,
    float Py,
    int Hp,
    int HpMax,
    int Es,
    int EsMax,
    int Mana,
    int ManaMax,
    bool DodgeIframe,
    string ActionText,
    string DecisionReason,
    SimReplayPoint? MoveTarget,
    IReadOnlyList<SimReplayEnemy> Enemies,
    IReadOnlyList<SimReplayHazard> Hazards,
    IReadOnlyList<SimReplayProjectile> Projectiles,
    SimReplayFogRing? FogRing,
    IReadOnlyList<SimReplayEvent> Events,
    IReadOnlyList<SimReplayMinion>? Minions = null);

public sealed record SimReplayRecording(
    string ScenarioName,
    string AreaCode,
    int Seed,
    int GridWidth,
    int GridHeight,
    int SampleIntervalMs,
    long TotalVirtualMs,
    IReadOnlyList<SimReplayFrame> Frames);

/// <summary>
/// Deterministic, lethal, strict-aim offline combat simulator with a single unified virtual
/// clock, bidirectional/patterned enemy trajectories, swept linear projectile physics,
/// scenario-owned skill bar definitions, explicit decision-intent tracking, and separated
/// player-vs-enemy close-in attribution. Ground-truth schedules and future positions are
/// never exposed to strategy code.
/// </summary>
public sealed class StrictCombatSimulator : IScriptRuntime, ISimActionIntentSink, ISkillBarProvider
{
    private const int FixedTickMs = 25;
    private const float WalkSpeedCellsPerSec = 20f;
    private const float MeleeContactRange = 7.5f;

    private static readonly DateTime SimEpochUtc = new(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);
    private readonly object _lock = new();
    private readonly StrictScenarioConfig _cfg;
    private readonly VirtualClock _clock;
    private readonly StrictSimInput _input;
    private readonly Stopwatch _wallWatch = Stopwatch.StartNew();
    private readonly List<EnemyRuntime> _enemies;
    private readonly List<HazardRuntime> _hazards;
    private readonly List<HostileProjectileRuntime> _hostileProjectiles;
    private readonly List<PendingProjectile> _projectiles = new();
    private readonly List<StrictAttackTrace> _attackTraces = new();
    private readonly List<StrictWaitSample> _waitSamples = new();
    private readonly List<StrictMoveAttribution> _moveAttributions = new();
    private readonly List<PhysicalComboAnchor> _comboAnchors = new();
    private readonly Queue<string> _preDeathBuffer = new();
    private readonly Queue<(long AtMs, ScriptGameSnapshot Snap)> _snapshotHistory = new();
    private readonly Dictionary<string, long> _slotLastCastMs = new(StringComparer.OrdinalIgnoreCase);
    private readonly ExplorationTracker _exploration = new();
    private readonly Poe2Live.TerrainData _terrain;

    private float _px, _py;
    private int _hpCur, _manaCur;
    private long _virtualMs;
    private long _lastDodgeMs = -10_000;
    private long _dodgeIframeUntilMs = -1;
    private int _bossActionHazardsTotal;
    private int _bossActionHazardsHit;
    private int _hostileProjectilesTotal;
    private int _hostileProjectilesHit;
    private int _rollsIntoMonsterPack;
    private long _actionableIdleStreakMs;
    private int _lastMouseX, _lastMouseY;
    private int _actionSeq;
    private int _dodgeRolls, _leftClickMoves, _unexpectedCloseIns;
    private double _minDistToBoss = double.MaxValue;
    private double _timeBelowSafeRangeMs;
    private double _playerMovedCloserCells;
    private double _enemyChasedCloserCells;
    private long? _firstCloseInAtMs;
    private bool _targetsCrossed;
    private float _initialPairDySign;
    private uint? _lastIntendedTargetId;
    private int _targetSwitchCount;
    private StrictActionIntent? _pendingIntent;
    private bool _playerDied;
    private long? _firstDeathMs;
    private string _firstFatalEvent = "";
    private bool _autoRulesEnabled;
    private long? _firstEffectiveDamageMs;
    private int _synergySetupCasts;
    private int _synergyOpportunities;
    private int _synergyTriggersConfirmed;
    private int _comboBonusDamage;

    // Opt-in minion & Witch combat physics state (strictly inert when EnableMinionPhysics == false && MinionConfig == null)
    private readonly bool _minionPhysicsActive;
    private MinionSimConfig _minionCfg;
    private IReadOnlyDictionary<string, SimSkillSlot>? _skillBarOverride;
    private readonly List<MinionGroupRuntime> _persistentGroups = new();
    private readonly List<TempMinionRuntime> _tempMinions = new();
    private int _playerHpMax;
    private int _playerManaMax;
    private int _playerEsMax;
    private int _esCur;
    private long _lastPlayerDamageAtMs = -10_000;
    private float _esRechargeAccum;
    private float _activePlayerSlowMult = 1f;
    private double _minPlayerHpPct = 100.0;
    private int _dynamicBossActionSeq = 5000;
    private readonly BossArenaSimContext? _arenaCtx;
    private int _playerLevelOverride;
    private int _minionUnitSeq;
    private int _corpsesNearby;
    private int _minionCleaveAccumMs;
    private float _playerPressureAccum;
    private long _offeringBuffUntilMs = -1;
    private int _lifeFlaskCharges = 5;
    private int _manaFlaskCharges = 5;
    private long _lastLifeFlaskMs = -10_000;
    private long _lastManaFlaskMs = -10_000;
    private int _playerDirectDamageDealt;
    private int _minionDamageDealt;
    private int _minionAttackCount;
    private int _minionDeaths;
    private int _minionDowntimeMs;
    private int _invalidSkillDispatches;
    private int _duplicatePersistentSummonCasts;
    private int _targetTemporarilyMissingEvents;

    // Opt-in visual replay recording (strictly inert when RecordReplay == false)
    private readonly bool _recordReplay;
    private readonly int _replaySampleIntervalMs;
    private readonly List<SimReplayFrame>? _replayFrames;
    private readonly List<SimReplayEvent>? _pendingReplayEvents;
    private readonly List<SimReplayProjectile>? _transientPlayerVisuals;
    private long _lastReplaySampleMs = long.MinValue;
    private bool _replayMajorEventPending;
    private string _lastReplayActionText = "";
    private string _lastReplayDecisionReason = "";
    private SimReplayPoint? _lastReplayMoveTarget;
    private long _lastReplayMoveTargetUntilMs = -1;
    private SimReplayFogRing? _activeReplayFogRing;
    private int _bossReplayPhase = 1;

    public StrictCombatSimulator(StrictScenarioConfig cfg)
    {
        _cfg = cfg;
        _recordReplay = cfg.RecordReplay;
        _replaySampleIntervalMs = Math.Max(16, cfg.ReplaySampleIntervalMs);
        _minionPhysicsActive = cfg.EnableMinionPhysics || cfg.MinionConfig is not null;
        _minionCfg = cfg.MinionConfig ?? new MinionSimConfig();
        _playerHpMax = cfg.PlayerHpMax;
        _playerManaMax = cfg.PlayerManaMax;
        _playerEsMax = Math.Max(0, cfg.PlayerEsMax);
        _esCur = _playerEsMax;
        _arenaCtx = cfg.BossArenaHook is not null ? new BossArenaSimContext(this) : null;
        _playerLevelOverride = _minionPhysicsActive ? _minionCfg.PlayerLevel : 0;
        _clock = new VirtualClock(SimEpochUtc, AdvanceVirtualMs);
        _input = new StrictSimInput(this);
        _terrain = new Poe2Live.TerrainData(cfg.Walkable, cfg.GridWidth, cfg.GridHeight);
        _px = cfg.SpawnX;
        _py = cfg.SpawnY;
        _hpCur = _playerHpMax;
        _manaCur = cfg.PlayerManaStart;
        _lastMouseX = cfg.WindowX + cfg.WindowWidth / 2;
        _lastMouseY = cfg.WindowY + cfg.WindowHeight / 2;

        _enemies = cfg.Enemies.Select(e => new EnemyRuntime(e)).ToList();
        _hazards = cfg.Hazards.Select(h => new HazardRuntime(h)).ToList();
        _hostileProjectiles = cfg.HostileProjectiles is { Count: > 0 }
            ? cfg.HostileProjectiles.Select(p => new HostileProjectileRuntime(p)).ToList()
            : new List<HostileProjectileRuntime>();
        if (_enemies.Count >= 2)
            _initialPairDySign = MathF.Sign(_enemies[0].Y - _enemies[1].Y);
        if (_minionPhysicsActive)
        {
            _corpsesNearby = Math.Max(0, _minionCfg.InitialCorpsesNearby);
            InitializePersistentMinionsLocked(_minionCfg.PersistentMinions);
        }
        _exploration.Update(_px, _py, new AreaIdentity(cfg.AreaCode, cfg.AreaHash));
        if (_cfg.SnapshotDelayMs > 0)
            _snapshotHistory.Enqueue((0, BuildSnapshotLocked()));
        if (_recordReplay)
        {
            _replayFrames = new List<SimReplayFrame>(512);
            _pendingReplayEvents = new List<SimReplayEvent>(8);
            _transientPlayerVisuals = new List<SimReplayProjectile>(4);
            CaptureReplayFrameLocked();
        }
    }

    public IScriptInput Input => _input;
    public IClock Clock => _clock;
    public bool AutoRulesEnabled { get => _autoRulesEnabled; set => _autoRulesEnabled = value; }
    public void SetScriptPathHighlight(List<(int X, int Y)>? path, string? label) { }

    public bool IsPlayerDead { get { lock (_lock) return _playerDied; } }
    public int CurrentHp { get { lock (_lock) return _hpCur; } }
    public int CurrentEs { get { lock (_lock) return _esCur; } }
    public double MinPlayerHpPct { get { lock (_lock) return Math.Round(_minPlayerHpPct, 1); } }
    public NumVec2 PlayerPos { get { lock (_lock) return new NumVec2(_px, _py); } }
    public long VirtualElapsedMs { get { lock (_lock) return _virtualMs; } }

    public SimReplayRecording GetReplayRecording()
    {
        lock (_lock)
        {
            if (_recordReplay && _replayFrames is not null)
            {
                if (_replayFrames.Count == 0
                    || _replayFrames[^1].TMs < _virtualMs
                    || (_pendingReplayEvents is { Count: > 0 }))
                {
                    CaptureReplayFrameLocked();
                }

                return new SimReplayRecording(
                    ScenarioName: _cfg.Name,
                    AreaCode: _cfg.AreaCode,
                    Seed: _cfg.Seed,
                    GridWidth: _cfg.GridWidth,
                    GridHeight: _cfg.GridHeight,
                    SampleIntervalMs: _replaySampleIntervalMs,
                    TotalVirtualMs: _virtualMs,
                    Frames: _replayFrames.ToArray());
            }

            return new SimReplayRecording(
                ScenarioName: _cfg.Name,
                AreaCode: _cfg.AreaCode,
                Seed: _cfg.Seed,
                GridWidth: _cfg.GridWidth,
                GridHeight: _cfg.GridHeight,
                SampleIntervalMs: _replaySampleIntervalMs,
                TotalVirtualMs: _virtualMs,
                Frames: Array.Empty<SimReplayFrame>());
        }
    }

    public void SetPendingIntent(StrictActionIntent intent)
    {
        lock (_lock) _pendingIntent = intent;
    }

    public void ClearPendingIntent()
    {
        lock (_lock) _pendingIntent = null;
    }

    public void UpdateSkillBar(IReadOnlyDictionary<string, SimSkillSlot>? skillBar)
    {
        lock (_lock) _skillBarOverride = skillBar;
    }

    public void UpdateMinionSpecs(IReadOnlyList<SimMinionSpec> persistentMinions, bool? ownerVerified = null, bool? emitMinionSnapshot = null)
    {
        lock (_lock)
        {
            _minionCfg = _minionCfg with
            {
                PersistentMinions = persistentMinions,
                OwnerVerified = ownerVerified ?? _minionCfg.OwnerVerified,
                EmitMinionSnapshot = emitMinionSnapshot ?? _minionCfg.EmitMinionSnapshot,
            };
            InitializePersistentMinionsLocked(persistentMinions);
        }
    }

    /// <summary>
    /// Simulates a weapon swap that removes an item granting persistent minions or skills (e.g. swapping off Rattling Sceptre).
    /// </summary>
    public void SimulateWeaponSwapRemoveItem(string sourceItemId)
    {
        if (string.IsNullOrWhiteSpace(sourceItemId)) return;
        lock (_lock)
        {
            for (int i = 0; i < _persistentGroups.Count; i++)
            {
                var g = _persistentGroups[i];
                if (string.Equals(g.Spec.SourceItemId, sourceItemId, StringComparison.OrdinalIgnoreCase))
                {
                    g.Spec = g.Spec with { Enabled = false, Unlocked = false, Count = 0 };
                    g.Units.Clear();
                    RecordPreDeathLocked($"[{_virtualMs}ms] WEAPON_SWAP_LOST_MINION skill={g.Spec.SkillId} item={sourceItemId}");
                }
            }
        }
    }

    public void SetPlayerVitalsAndLevel(int? hpMax = null, int? manaMax = null, int? playerLevel = null)
    {
        lock (_lock)
        {
            if (hpMax is > 0)
            {
                var delta = hpMax.Value - _playerHpMax;
                _playerHpMax = hpMax.Value;
                if (!_playerDied) _hpCur = Math.Clamp(_hpCur + Math.Max(0, delta), 1, _playerHpMax);
            }
            if (manaMax is > 0)
            {
                _playerManaMax = manaMax.Value;
                _manaCur = Math.Clamp(_manaCur, 0, _playerManaMax);
            }
            if (playerLevel is > 0)
                _playerLevelOverride = playerLevel.Value;
        }
    }

    public IReadOnlyDictionary<string, SimSkillSlot>? GetDeclaredSkillBar()
    {
        if (_cfg.HideSkillBarFromStrategy)
            return null;

        if (_skillBarOverride is not null)
            return _skillBarOverride;

        if (_cfg.SkillBar is not null)
            return _cfg.SkillBar;

        var delivery = _cfg.UseProjectileFlight ? SimSkillDelivery.LinearProjectile : SimSkillDelivery.InstantPoint;
        return new Dictionary<string, SimSkillSlot>(StringComparer.OrdinalIgnoreCase)
        {
            ["RMB"] = new("LightningArrow", _cfg.SkillManaCost, 0, delivery, _cfg.ProjectileSpeed, _cfg.HitRadius, _cfg.AttackRange, _cfg.AttackDamage),
            ["Q"] = new("LightningRod", _cfg.SkillManaCost, 0, delivery, _cfg.ProjectileSpeed, _cfg.HitRadius, _cfg.AttackRange, _cfg.AttackDamage),
            ["W"] = new("FrostBomb", _cfg.SkillManaCost, 0, delivery, _cfg.ProjectileSpeed, _cfg.HitRadius, _cfg.AttackRange, _cfg.AttackDamage),
            ["T"] = new("BowShot", 0, 0, delivery, _cfg.ProjectileSpeed, _cfg.HitRadius, _cfg.AttackRange, _cfg.AttackDamage),
        };
    }

    public IReadOnlyDictionary<string, SkillSlotDescriptor>? GetSkillBarDescriptors()
    {
        var raw = GetDeclaredSkillBar();
        if (raw is null) return null;
        var observedAt = _clock.UtcNow.AddMilliseconds(-Math.Max(0, _cfg.SkillBarStaleAgeMs));
        var map = new Dictionary<string, SkillSlotDescriptor>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, slot) in raw)
        {
            var kind = slot.IsMovementSkill ? SkillDeliveryKind.Movement
                : slot.Delivery switch
                {
                    SimSkillDelivery.InstantPoint => SkillDeliveryKind.InstantPoint,
                    SimSkillDelivery.LinearProjectile => SkillDeliveryKind.LinearProjectile,
                    SimSkillDelivery.GroundAoE => SkillDeliveryKind.GroundAoE,
                    _ => SkillDeliveryKind.Unknown,
                };
            map[key] = new SkillSlotDescriptor(
                SkillId: slot.Name,
                SlotKey: key,
                Equipped: !slot.IsEmpty,
                BindingSource: SkillBindingSource.ObservedOrSimulatedBar,
                ConfirmationState: SkillConfirmationState.Confirmed,
                DeliveryKind: kind,
                ManaCost: slot.ManaCost,
                CooldownMs: slot.CooldownMs,
                Range: slot.Range,
                ProjectileSpeed: slot.ProjectileSpeed,
                ObservedAtUtc: observedAt,
                IsEmpty: slot.IsEmpty,
                BlockedReason: slot.EmptyOrBlockedReason);
        }
        return map;
    }

    public StrictAttackTrace? GetAttackTraceForDecision(int decisionActionId)
    {
        if (decisionActionId <= 0) return null;
        lock (_lock)
        {
            for (int i = _attackTraces.Count - 1; i >= 0; i--)
            {
                if (_attackTraces[i].DecisionActionId == decisionActionId)
                    return _attackTraces[i];
            }
            for (int i = 0; i < _projectiles.Count; i++)
            {
                if (_projectiles[i].DecisionActionId == decisionActionId)
                {
                    var p = _projectiles[i];
                    return new StrictAttackTrace(p.ActionId, _virtualMs, p.Key, p.AimSx, p.AimSy, p.AimGx, p.AimGy,
                        new NumVec2(_px, _py), null, StrictAttackOutcome.InFlight, 0, 0, p.IntendedTargetId, p.DecisionActionId, p.Delivery, p.Initiator, "in_flight");
                }
            }
            return null;
        }
    }

    public ScriptGameSnapshot GetSnapshot()
    {
        lock (_lock)
        {
            if (_cfg.SnapshotDelayMs > 0 && _snapshotHistory.Count > 0)
            {
                var targetTime = Math.Max(0, _virtualMs - _cfg.SnapshotDelayMs);
                ScriptGameSnapshot chosen = _snapshotHistory.Peek().Snap;
                foreach (var entry in _snapshotHistory)
                {
                    if (entry.AtMs <= targetTime) chosen = entry.Snap;
                    else break;
                }
                return chosen;
            }
            return BuildSnapshotLocked();
        }
    }

    private ScriptGameSnapshot BuildSnapshotLocked()
    {
        var focused = !_cfg.RequireFocus
            || _cfg.UnfocusStartMs < 0
            || _virtualMs < _cfg.UnfocusStartMs
            || _virtualMs > _cfg.UnfocusEndMs;

        var playerMeta = _minionPhysicsActive
            ? (!string.IsNullOrWhiteSpace(_minionCfg.PlayerMetadata) ? _minionCfg.PlayerMetadata : "Metadata/Characters/Int/IntFour")
            : "Metadata/Characters/Dex/DexFour";
        var playerName = _minionPhysicsActive
            ? (!string.IsNullOrWhiteSpace(_minionCfg.PlayerName) ? _minionCfg.PlayerName : (!string.IsNullOrWhiteSpace(_minionCfg.OwnerCharacterId) ? _minionCfg.OwnerCharacterId : "SynthRanged"))
            : "SynthRanged";
        var playerLevel = _playerLevelOverride > 0 ? _playerLevelOverride : 4;

        var dots = new List<Poe2Live.EntityDot>(_enemies.Count + _hazards.Count + _hostileProjectiles.Count + 1)
        {
            new(1, 0x100, new NumVec2(_px, _py), ToWorld(_px, _py),
                Poe2Live.EntityCategory.Player, playerMeta,
                _hpCur, _playerHpMax, false, 1, Poe2Live.Rarity.NonMonster, false, false, true)
        };

        for (int i = 0; i < _enemies.Count; i++)
        {
            var e = _enemies[i];
            if (e.Spec.TempMissingStartMs >= 0
                && _virtualMs >= e.Spec.TempMissingStartMs
                && _virtualMs <= e.Spec.TempMissingEndMs)
                continue; // Temporarily absent from snapshot while still alive!

            dots.Add(new Poe2Live.EntityDot(
                e.Spec.Id, (nint)(0x2000 + e.Spec.Id),
                new NumVec2(e.X, e.Y), ToWorld(e.X, e.Y),
                Poe2Live.EntityCategory.Monster, e.CurrentMetadata,
                e.HpCur, e.Spec.HpMax, e.Spec.IsBoss, 0, e.Spec.Rarity, false,
                e.Spec.IsBoss, e.IsTargetable,
                Rotation: e.Rotation, Action: e.CurrentAction));
        }

        // Strategy code ONLY sees hazards whose VisibleAtMs <= _virtualMs < FadeAtMs (no future peeking!)
        for (int i = 0; i < _hazards.Count; i++)
        {
            var h = _hazards[i];
            if (!h.IsVisibleAt(_virtualMs)) continue;
            dots.Add(new Poe2Live.EntityDot(
                h.Spec.Id, (nint)(0x8000 + h.Spec.Id),
                new NumVec2(h.X, h.Y), ToWorld(h.X, h.Y),
                Poe2Live.EntityCategory.Other, h.Spec.Metadata,
                0, 0, false, 0, Poe2Live.Rarity.NonMonster, false,
                false, false, false, false, Scale: h.Spec.VisualScaleOverride ?? Math.Max(0.5f, h.Spec.Radius / 10f)));
        }

        for (int i = 0; i < _hostileProjectiles.Count; i++)
        {
            var p = _hostileProjectiles[i];
            if (!p.Active) continue;
            dots.Add(new Poe2Live.EntityDot(
                p.Spec.Id, (nint)(0x9000 + p.Spec.Id),
                new NumVec2(p.X, p.Y), ToWorld(p.X, p.Y),
                Poe2Live.EntityCategory.Other, p.Spec.Metadata,
                0, 0, false, 0, Poe2Live.Rarity.NonMonster, false,
                false, false, false, false, Scale: Math.Max(0.7f, p.Spec.HitRadius / 7.5f)));
        }

        IReadOnlyList<Poe2Live.UnknownVisualSample>? recentUnknownVisuals = null;
        if (_cfg.UnknownVisuals is { Count: > 0 } uvs)
        {
            var snapUtc = SimEpochUtc.AddMilliseconds(_virtualMs);
            List<Poe2Live.UnknownVisualSample>? activeUvs = null;
            for (int i = 0; i < uvs.Count; i++)
            {
                var uv = uvs[i];
                if (_virtualMs >= uv.SpawnAtMs && _virtualMs <= uv.ExpireAtMs)
                {
                    activeUvs ??= new List<Poe2Live.UnknownVisualSample>();
                    activeUvs.Add(new Poe2Live.UnknownVisualSample(
                        EntityId: uv.EntityId,
                        Metadata: uv.Metadata,
                        Grid: new NumVec2(uv.X, uv.Y),
                        Scale: uv.Scale,
                        ObservedAtUtc: snapUtc - TimeSpan.FromMilliseconds(Math.Max(0, _virtualMs - uv.SpawnAtMs))));
                }
            }
            recentUnknownVisuals = activeUvs;
        }

        var cam = BuildCameraMatrix(_px, _py);
        var resurrect = _playerDied
            ? new Poe2Live.ResurrectDialogInfo(true, [new Poe2Live.UiNode(0x999, "在記錄點重生", 1100, 900, 360, 60, true, 3)], 2560, 1600)
            : Poe2Live.ResurrectDialogInfo.Closed;

        var minionSnap = _minionPhysicsActive && _minionCfg.EmitMinionSnapshot
            ? BuildMinionSnapshotLocked()
            : null;

        return new ScriptGameSnapshot(
            InGame: true,
            IsFocused: focused,
            AreaCode: _cfg.AreaCode,
            AreaLevel: 4,
            AreaHash: _cfg.AreaHash,
            MapVisible: false,
            PlayerGrid: new NumVec2(_px, _py),
            PlayerWorld: ToWorld(_px, _py),
            PlayerName: playerName,
            PlayerLevel: playerLevel,
            Vitals: new Poe2Live.Vitals(_hpCur, _playerHpMax, _manaCur, _playerManaMax, _esCur, _playerEsMax),
            Entities: dots,
            Landmarks: Array.Empty<Poe2Live.Landmark>(),
            Terrain: _terrain,
            ExploredCount: _exploration.ExploredCount,
            IsCellExplored: _exploration.IsExplored,
            CameraMatrix: cam,
            WindowX: _cfg.WindowX,
            WindowY: _cfg.WindowY,
            WindowWidth: _cfg.WindowWidth,
            WindowHeight: _cfg.WindowHeight,
            NpcDialog: Poe2Live.NpcDialogInfo.Closed,
            Quests: Array.Empty<Poe2Live.QuestEntry>(),
            ResurrectDialog: resurrect,
            CapturedAtUtc: SimEpochUtc.AddMilliseconds(_virtualMs),
            Minions: minionSnap,
            RecentUnknownVisuals: recentUnknownVisuals);
    }

    public StrictSimulationMetrics BuildMetrics()
    {
        lock (_lock)
        {
            var boss = _enemies.FirstOrDefault(e => e.Spec.IsBoss);
            var bossKilled = boss is not null && !boss.IsAlive;
            var threats = _hazards.Select(h => new StrictThreatTimeline(
                h.Spec.Id, h.Spec.Metadata, new NumVec2(h.X, h.Y), h.Spec.Radius,
                h.Spec.VisibleAtMs, h.Spec.DetonateAtMs, h.Spec.FadeAtMs, h.Spec.Damage,
                h.FirstDodgeAtMs, h.PlayerDistAtVisible, h.PlayerDistAtDetonate,
                h.HitPlayer, h.KilledPlayer)).ToList();

            if (_actionableIdleStreakMs > 0)
            {
                _waitSamples.Add(new StrictWaitSample(_virtualMs - _actionableIdleStreakMs, _virtualMs, (int)_actionableIdleStreakMs, "actionable_gap_tail", true));
                _actionableIdleStreakMs = 0;
            }
            var allWaits = _waitSamples.Where(w => !w.WasActionableIdle).Select(w => w.DurationMs).OrderBy(x => x).ToList();
            var idleWaits = _waitSamples.Where(w => w.WasActionableIdle).Select(w => w.DurationMs).OrderBy(x => x).ToList();
            static int Pct(List<int> sorted, double p) => sorted.Count == 0 ? 0 : sorted[Math.Clamp((int)Math.Floor((sorted.Count - 1) * p), 0, sorted.Count - 1)];

            var resolvedAttempts = _attackTraces.Count(a => a.Outcome != StrictAttackOutcome.NotCast);
            var overshoot = _cfg.BudgetMs > 0 ? Math.Max(0, _virtualMs - _cfg.BudgetMs) : 0;

            return new StrictSimulationMetrics(
                ScenarioName: _cfg.Name,
                AreaCode: _cfg.AreaCode,
                Seed: _cfg.Seed,
                PlayerDied: _playerDied,
                FirstDeathAtMs: _firstDeathMs,
                FirstFatalEvent: _firstFatalEvent,
                TargetBossKilled: bossKilled,
                TotalVirtualMs: _virtualMs,
                RealWallMs: _wallWatch.ElapsedMilliseconds,
                TotalActions: _actionSeq,
                AttackAttempts: resolvedAttempts,
                HitsDamaged: _attackTraces.Count(a => a.Outcome == StrictAttackOutcome.HitDamaged),
                HitsImmune: _attackTraces.Count(a => a.Outcome == StrictAttackOutcome.HitImmune),
                Misses: _attackTraces.Count(a => a.Outcome == StrictAttackOutcome.Missed),
                WrongTargetHits: _attackTraces.Count(a => a.Outcome == StrictAttackOutcome.WrongTarget),
                DodgeRolls: _dodgeRolls,
                LeftClickMoves: _leftClickMoves,
                UnexpectedCloseInMoves: _unexpectedCloseIns,
                MinDistToBoss: _minDistToBoss == double.MaxValue ? 0.0 : Math.Round(_minDistToBoss, 1),
                TimeBelowSafeRangeMs: Math.Round(_timeBelowSafeRangeMs, 1),
                AvoidableHazardsTotal: _hazards.Count,
                AvoidableHazardsHit: _hazards.Count(h => h.HitPlayer),
                WaitP50Ms: Pct(allWaits, 0.50),
                WaitP95Ms: Pct(allWaits, 0.95),
                WaitMaxMs: allWaits.Count > 0 ? allWaits[^1] : 0,
                ActionableIdleP95Ms: Pct(idleWaits, 0.95),
                ActionableIdleMaxMs: idleWaits.Count > 0 ? idleWaits[^1] : 0,
                Threats: threats,
                AttackTraces: _attackTraces.ToArray(),
                PreDeathRingBuffer: _preDeathBuffer.ToArray(),
                NotCastCount: _attackTraces.Count(a => a.Outcome == StrictAttackOutcome.NotCast),
                InFlightUnresolved: _projectiles.Count,
                UnknownOutcomeCount: _attackTraces.Count(a => a.Outcome == StrictAttackOutcome.Unknown),
                DeadlineOvershootMs: overshoot,
                PlayerMovedCloserCells: Math.Round(_playerMovedCloserCells, 2),
                EnemyChasedCloserCells: Math.Round(_enemyChasedCloserCells, 2),
                FirstCloseInAtMs: _firstCloseInAtMs,
                TargetsCrossed: _targetsCrossed,
                TargetSwitchCount: _targetSwitchCount,
                MoveAttributions: _moveAttributions.ToArray(),
                FirstEffectiveDamageMs: _firstEffectiveDamageMs,
                SynergySetupCasts: _synergySetupCasts,
                SynergyOpportunities: _synergyOpportunities,
                SynergyTriggersConfirmed: _synergyTriggersConfirmed,
                ComboBonusDamage: _comboBonusDamage,
                PlayerDirectDamageDealt: _playerDirectDamageDealt,
                MinionDamageDealt: _minionDamageDealt,
                MinionAttackCount: _minionAttackCount,
                MinionDeaths: _minionDeaths,
                MinionDowntimeMs: _minionDowntimeMs,
                InvalidSkillDispatches: _invalidSkillDispatches,
                DuplicatePersistentSummonCasts: _duplicatePersistentSummonCasts,
                TargetTemporarilyMissingEvents: _targetTemporarilyMissingEvents,
                BossActionHazardsTotal: _bossActionHazardsTotal,
                BossActionHazardsHit: _bossActionHazardsHit,
                HostileProjectilesTotal: _hostileProjectilesTotal,
                HostileProjectilesHit: _hostileProjectilesHit,
                RollsIntoMonsterPack: _rollsIntoMonsterPack);
        }
    }

    /// <summary>
    /// Advances the single unified virtual clock and scene physics once (never splits clock vs physics).
    /// </summary>
    public void AdvanceTime(int ms) => _clock.Sleep(ms, CancellationToken.None);

    internal void AdvanceUnifiedHold(int holdMs, CancellationToken ct)
    {
        if (holdMs > 0)
            _clock.Sleep(holdMs, ct);
    }

    private void AdvanceVirtualMs(int ms)
    {
        if (ms <= 0) return;
        lock (_lock)
        {
            var startMs = _virtualMs;
            int rem = ms;
            while (rem > 0)
            {
                int dt = Math.Min(FixedTickMs, rem);
                StepPhysicsLocked(dt);
                var hasAliveEnemy = _enemies.Any(e => e.IsAlive && e.IsTargetable);
                var focused = !_cfg.RequireFocus || _cfg.UnfocusStartMs < 0 || _virtualMs < _cfg.UnfocusStartMs || _virtualMs > _cfg.UnfocusEndMs;
                var minionsActiveNow = _minionPhysicsActive && _minionCfg.OwnerVerified && HasMinionsActivelyAttackingLocked();
                if (!_playerDied && hasAliveEnemy && focused && !minionsActiveNow)
                {
                    _actionableIdleStreakMs += dt;
                }
                else
                {
                    if (_actionableIdleStreakMs > 0)
                    {
                        _waitSamples.Add(new StrictWaitSample(_virtualMs - _actionableIdleStreakMs, _virtualMs, (int)_actionableIdleStreakMs, "actionable_gap", true));
                        _actionableIdleStreakMs = 0;
                    }
                }
                rem -= dt;
            }
            _waitSamples.Add(new StrictWaitSample(startMs, _virtualMs, ms, "clock_sleep", false));
        }
    }

    private void MarkEffectiveActionLocked()
    {
        if (_actionableIdleStreakMs > 0)
        {
            _waitSamples.Add(new StrictWaitSample(_virtualMs - _actionableIdleStreakMs, _virtualMs, (int)_actionableIdleStreakMs, "actionable_gap", true));
            _actionableIdleStreakMs = 0;
        }
    }

    private void StepPhysicsLocked(int dtMs)
    {
        _virtualMs += dtMs;
        if (_playerDied) return;

        var dtSec = dtMs / 1000f;
        if (_manaCur < _playerManaMax && _virtualMs % 500 < dtMs)
            _manaCur = Math.Min(_playerManaMax, _manaCur + 2);

        if (_playerEsMax > 0 && _esCur < _playerEsMax && (_virtualMs - _lastPlayerDamageAtMs) >= 3500)
        {
            _esRechargeAccum += _playerEsMax * 0.18f * dtSec;
            if (_esRechargeAccum >= 1f)
            {
                var gain = (int)MathF.Floor(_esRechargeAccum);
                _esRechargeAccum -= gain;
                _esCur = Math.Min(_playerEsMax, _esCur + gain);
            }
        }

        if (_cfg.BossArenaHook is not null && _arenaCtx is not null)
        {
            _cfg.BossArenaHook.OnStep(_arenaCtx, dtMs);
            if (_playerDied) return;
        }

        // Update enemies (bidirectional strafing, stop/reverse patterns, chase attribution, lethal melee, boss actions)
        for (int i = 0; i < _enemies.Count; i++)
        {
            var e = _enemies[i];
            if (!e.IsAlive)
            {
                e.CurrentAction = null;
                continue;
            }

            bool isTempMissing = e.Spec.TempMissingStartMs >= 0
                && _virtualMs >= e.Spec.TempMissingStartMs
                && _virtualMs <= e.Spec.TempMissingEndMs;
            if (isTempMissing && !e.TempMissingRecorded)
            {
                e.TempMissingRecorded = true;
                _targetTemporarilyMissingEvents++;
                RecordPreDeathLocked($"[{_virtualMs}ms] TARGET_TEMP_MISSING id={e.Spec.Id} meta={e.Spec.Metadata}");
            }

            if (e.Spec.StartsUntargetable && !e.HasWoken && _virtualMs >= e.Spec.BecomeTargetableAtMs)
            {
                e.HasWoken = true;
                e.IsTargetable = true;
            }
            if (e.Spec.PhaseInvulnStartMs >= 0)
            {
                var inInvuln = _virtualMs >= e.Spec.PhaseInvulnStartMs && _virtualMs <= e.Spec.PhaseInvulnEndMs;
                if (e.HasWoken || !e.Spec.StartsUntargetable)
                    e.IsTargetable = !inInvuln;
            }

            var dx = _px - e.X;
            var dy = _py - e.Y;
            var distBefore = MathF.Sqrt(dx * dx + dy * dy);
            if (e.Spec.IsBoss || !_enemies.Any(x => x.Spec.IsBoss))
            {
                if (distBefore < _minDistToBoss) _minDistToBoss = distBefore;
                if (distBefore < 14f)
                {
                    _timeBelowSafeRangeMs += dtMs;
                    _firstCloseInAtMs ??= _virtualMs;
                }
            }

            if (MathF.Abs(e.Spec.StrafeSpeed) > 0f && e.IsTargetable)
            {
                bool stopped = e.Spec.StrafePattern == SimStrafePattern.SuddenStop
                    && e.Spec.StrafeStopAtMs >= 0
                    && _virtualMs >= e.Spec.StrafeStopAtMs;

                if (!stopped)
                {
                    if (e.Spec.StrafePattern == SimStrafePattern.PeriodicReverse && e.Spec.StrafeReverseIntervalMs > 0)
                    {
                        e.ReverseAccumMs += dtMs;
                        if (e.ReverseAccumMs >= e.Spec.StrafeReverseIntervalMs)
                        {
                            e.ReverseAccumMs -= e.Spec.StrafeReverseIntervalMs;
                            e.StrafeSign = -e.StrafeSign;
                        }
                    }

                    var signedVel = e.Spec.StrafeSpeed * e.StrafeSign;
                    var ny = e.Y + signedVel * dtSec;
                    if (IsWalkable(e.X, ny)) e.Y = ny;
                    else e.StrafeSign = -e.StrafeSign;
                }
            }

            if (e.Actions.Count > 0)
            {
                StepBossActionsLocked(e, dtSec);
                if (_playerDied) return;
            }

            bool inBossActionMovementLock = e.CurrentAction is { Phase: Poe2Live.ActorActionPhase.Startup or Poe2Live.ActorActionPhase.Active };

            var effMoveSpeed = e.Spec.MoveSpeed * e.MoveSpeedMultiplier;
            var effMeleeRange = e.Spec.MeleeRange > 0.5f ? e.Spec.MeleeRange : MeleeContactRange;
            if (!inBossActionMovementLock && effMoveSpeed > 0f && e.IsTargetable)
            {
                if (distBefore > effMeleeRange && distBefore < 80f)
                {
                    var step = MathF.Min(distBefore - effMeleeRange, effMoveSpeed * dtSec);
                    var nx = e.X + (dx / distBefore) * step;
                    var ny = e.Y + (dy / distBefore) * step;
                    if (IsWalkable(nx, ny))
                    {
                        e.X = nx;
                        e.Y = ny;
                        var distAfter = MathF.Sqrt((_px - e.X) * (_px - e.X) + (_py - e.Y) * (_py - e.Y));
                        if (distAfter < distBefore)
                            _enemyChasedCloserCells += (distBefore - distAfter);
                    }
                }
                else if (distBefore <= effMeleeRange)
                {
                    e.MeleeAccumMs += dtMs;
                    if (e.MeleeAccumMs >= e.Spec.MeleeIntervalMs)
                    {
                        e.MeleeAccumMs -= e.Spec.MeleeIntervalMs;
                        var meleeTag = e.Spec.IsBoss ? "BossMelee" : $"AddMelee:{ExtractShortMeta(e.CurrentMetadata)}";
                        ApplyElementalDamageToPlayerLocked((int)e.Spec.MeleeDamage, e.Spec.MeleeElement, $"melee:{e.CurrentMetadata}@{_virtualMs}ms", meleeTag);
                    }
                }
            }
        }

        // Check genuine crossing between enemy[0] and enemy[1]
        if (!_targetsCrossed && _enemies.Count >= 2 && _initialPairDySign != 0f)
        {
            var curSign = MathF.Sign(_enemies[0].Y - _enemies[1].Y);
            if (curSign != 0f && curSign != _initialPairDySign)
                _targetsCrossed = true;
        }

        // Advance flying projectiles with real swept-segment collision & wall blocking
        StepProjectilesLocked(dtSec);

        // Advance hostile projectiles aimed at the player
        if (_hostileProjectiles.Count > 0 && !_playerDied)
            StepHostileProjectilesLocked(dtSec);

        // Update hazards (visible telegraph -> tracking/detonation/degen ticks -> fade)
        float slowestMult = 1f;
        for (int i = 0; i < _hazards.Count; i++)
        {
            var h = _hazards[i];
            if (!h.VisibleRecorded && _virtualMs >= h.Spec.VisibleAtMs)
            {
                h.VisibleRecorded = true;
                if (h.Spec.TrackPlayerOnSpawn) { h.X = _px; h.Y = _py; }
                h.PlayerDistAtVisible = MathF.Sqrt((_px - h.X) * (_px - h.X) + (_py - h.Y) * (_py - h.Y));
                RecordPreDeathLocked($"[{_virtualMs}ms] HAZARD_VISIBLE id={h.Spec.Id} ({h.X:F1},{h.Y:F1}) r={h.Spec.Radius} playerDist={h.PlayerDistAtVisible:F1}");
                if (_recordReplay)
                {
                    var visTag = !string.IsNullOrEmpty(h.Spec.SkillTag) ? h.Spec.SkillTag : ExtractShortMeta(h.Spec.Metadata);
                    RecordReplayEventLocked("skill", $"预警 {visTag}", h.X, h.Y);
                }
            }

            if (h.VisibleRecorded && !h.Detonated && h.Spec.TrackUntilMs > h.Spec.VisibleAtMs && _virtualMs <= h.Spec.TrackUntilMs)
            {
                var tdx = _px - h.X;
                var tdy = _py - h.Y;
                var tDist = MathF.Sqrt(tdx * tdx + tdy * tdy);
                if (tDist > 0.1f)
                {
                    var followStep = MathF.Min(tDist, 18f * dtSec);
                    var nx = h.X + (tdx / tDist) * followStep;
                    var ny = h.Y + (tdy / tDist) * followStep;
                    if (IsWalkable(nx, ny)) { h.X = nx; h.Y = ny; }
                }
            }

            if (h.Spec.SlowMultiplier < 1f && h.IsVisibleAt(_virtualMs) && _virtualMs >= h.Spec.DetonateAtMs)
            {
                var ds = MathF.Sqrt((_px - h.X) * (_px - h.X) + (_py - h.Y) * (_py - h.Y));
                if (ds <= h.Spec.Radius && h.Spec.SlowMultiplier < slowestMult)
                    slowestMult = h.Spec.SlowMultiplier;
            }

            if (h.Spec.TickIntervalMs > 0)
            {
                if (_virtualMs >= h.Spec.DetonateAtMs && _virtualMs < h.Spec.FadeAtMs)
                {
                    h.DegenTickAccumMs += dtMs;
                    if (h.DegenTickAccumMs >= h.Spec.TickIntervalMs)
                    {
                        h.DegenTickAccumMs -= h.Spec.TickIntervalMs;
                        var d = MathF.Sqrt((_px - h.X) * (_px - h.X) + (_py - h.Y) * (_py - h.Y));
                        if (d <= h.Spec.Radius)
                        {
                            h.HitPlayer = true;
                            var tag = !string.IsNullOrEmpty(h.Spec.SkillTag) ? h.Spec.SkillTag : ExtractShortMeta(h.Spec.Metadata);
                            ApplyElementalDamageToPlayerLocked(h.Spec.Damage, h.Spec.Element, $"hazard_degen:{tag}#{h.Spec.Id}@{_virtualMs}ms", tag, h.Spec.CullBelowHpPct);
                            if (_playerDied) { h.KilledPlayer = true; break; }
                        }
                    }
                }
                continue;
            }

            if (!h.Detonated && _virtualMs >= h.Spec.DetonateAtMs)
            {
                h.Detonated = true;
                var d = MathF.Sqrt((_px - h.X) * (_px - h.X) + (_py - h.Y) * (_py - h.Y));
                h.PlayerDistAtDetonate = d;
                var iframeDodged = h.Spec.DodgeIframeAvoidable && _virtualMs <= _dodgeIframeUntilMs;
                if (d <= h.Spec.Radius && !iframeDodged)
                {
                    h.HitPlayer = true;
                    var tag = !string.IsNullOrEmpty(h.Spec.SkillTag) ? h.Spec.SkillTag : ExtractShortMeta(h.Spec.Metadata);
                    RecordPreDeathLocked($"[{_virtualMs}ms] HAZARD_HIT id={h.Spec.Id} dist={d:F1}<=r={h.Spec.Radius} dmg={h.Spec.Damage}");
                    ApplyElementalDamageToPlayerLocked(h.Spec.Damage, h.Spec.Element, $"hazard:{tag}#{h.Spec.Id}@{_virtualMs}ms", tag, h.Spec.CullBelowHpPct);
                    if (_playerDied) h.KilledPlayer = true;
                }
                else
                {
                    RecordPreDeathLocked($"[{_virtualMs}ms] HAZARD_DODGED id={h.Spec.Id} dist={d:F1}>r={h.Spec.Radius}");
                    if (_recordReplay)
                    {
                        var tag = !string.IsNullOrEmpty(h.Spec.SkillTag) ? h.Spec.SkillTag : ExtractShortMeta(h.Spec.Metadata);
                        if (iframeDodged && d <= h.Spec.Radius)
                            RecordReplayEventLocked("dodge", $"无敌帧闪避 {tag}", _px, _py);
                        else
                            _replayMajorEventPending = true;
                    }
                }

                if (_minionPhysicsActive && _minionCfg.OwnerVerified && (_minionCfg.EnemyMinionCleaveDamage > 0 || h.Spec.Damage > 0))
                {
                    ApplyHazardDamageToMinionsLocked(h.X, h.Y, h.Spec.Radius, Math.Max(_minionCfg.EnemyMinionCleaveDamage, h.Spec.Damage));
                }
            }
        }
        _activePlayerSlowMult = slowestMult;

        if (_minionPhysicsActive && !_playerDied)
        {
            StepMinionsAndPressureLocked(dtMs, dtSec);
        }

        if (_cfg.SnapshotDelayMs > 0)
        {
            _snapshotHistory.Enqueue((_virtualMs, BuildSnapshotLocked()));
            while (_snapshotHistory.Count > 2 && _snapshotHistory.Peek().AtMs < _virtualMs - _cfg.SnapshotDelayMs - 200)
                _snapshotHistory.Dequeue();
        }

        if (_recordReplay && (_replayMajorEventPending || (_virtualMs - _lastReplaySampleMs) >= _replaySampleIntervalMs))
        {
            CaptureReplayFrameLocked();
        }
    }

    private void StepBossActionsLocked(EnemyRuntime e, float dtSec)
    {
        e.CurrentAction = null;
        for (int i = 0; i < e.Actions.Count; i++)
        {
            var actRt = e.Actions[i];
            var act = actRt.Spec;
            var totalDur = MathF.Max(1f, act.StartupMs + act.ActiveMs + act.RecoveryMs);

            if (!actRt.Started && _virtualMs >= act.TriggerAtMs)
            {
                actRt.Started = true;
                _bossActionHazardsTotal++;

                NumVec2 dir;
                if (act.AimAtPlayerOnStart)
                {
                    var toPlayer = new NumVec2(_px - e.X, _py - e.Y);
                    var len = toPlayer.Length();
                    dir = len > 1e-4f ? toPlayer / len : new NumVec2(1f, 0f);
                }
                else
                {
                    var ang = float.IsFinite(act.FixedAngleRad) ? act.FixedAngleRad : 0f;
                    dir = new NumVec2(MathF.Cos(ang), MathF.Sin(ang));
                }

                if (act.ReverseDirection)
                    dir = -dir;

                actRt.LockedDir = dir;
                actRt.LockedAngle = MathF.Atan2(dir.Y, dir.X);
                e.Rotation = actRt.LockedAngle;
                actRt.LockedOrigin = new NumVec2(e.X, e.Y);

                var startShape = ResolveBossActionShape(act.ShapeHint);
                if (startShape == HazardShapeKind.Circle)
                {
                    if (act.ReverseDirection)
                    {
                        var offset = act.Range > 0.5f ? MathF.Min(act.Range, 12f) : 8f;
                        actRt.LockedDest = actRt.LockedOrigin + dir * offset;
                    }
                    else
                    {
                        actRt.LockedDest = new NumVec2(_px, _py);
                    }
                }
                else
                {
                    var range = act.Range > 0.5f ? act.Range : 24f;
                    actRt.LockedDest = actRt.LockedOrigin + dir * range;
                }

                RecordPreDeathLocked($"[{_virtualMs}ms] BOSS_ACTION_START skill={act.SkillName} shape={act.ShapeHint} origin=({actRt.LockedOrigin.X:F1},{actRt.LockedOrigin.Y:F1}) dest=({actRt.LockedDest.X:F1},{actRt.LockedDest.Y:F1})");
                if (_recordReplay)
                    RecordReplayEventLocked("skill", $"施放 {act.SkillName}", e.X, e.Y);
            }

            if (!actRt.Started) continue;

            var elapsed = (float)(_virtualMs - act.TriggerAtMs);
            if (elapsed >= 0f && elapsed < totalDur)
            {
                var phase = elapsed < act.StartupMs
                    ? Poe2Live.ActorActionPhase.Startup
                    : elapsed < act.StartupMs + act.ActiveMs
                        ? Poe2Live.ActorActionPhase.Active
                        : Poe2Live.ActorActionPhase.Recovery;

                e.Rotation = actRt.LockedAngle;
                e.CurrentAction = new Poe2Live.EntityActionState(
                    SkillName: act.SkillName,
                    SkillId: actRt.SkillId,
                    Phase: phase,
                    ElapsedMs: elapsed,
                    StartupMs: act.StartupMs,
                    ActiveMs: act.ActiveMs,
                    RecoveryMs: act.RecoveryMs,
                    DestinationGrid: actRt.LockedDest,
                    ShapeHint: act.ShapeHint,
                    Range: act.Range,
                    WidthOrRadius: act.WidthOrRadius,
                    HalfAngleDeg: act.HalfAngleDeg);

                if (phase == Poe2Live.ActorActionPhase.Active)
                {
                    if (_recordReplay && !actRt.ActiveLogged)
                    {
                        actRt.ActiveLogged = true;
                        var detShape = ResolveBossActionShape(act.ShapeHint);
                        var detPt = detShape == HazardShapeKind.Circle ? actRt.LockedDest : actRt.LockedOrigin;
                        RecordReplayEventLocked("skill", $"判定 {act.SkillName}", detPt.X, detPt.Y);
                    }
                    if (act.LeapToDest && !actRt.Leaped)
                    {
                        actRt.Leaped = true;
                        if (TryFindWalkableNearLocked(actRt.LockedDest.X, actRt.LockedDest.Y, 6f, out var landPt))
                        {
                            e.X = landPt.X;
                            e.Y = landPt.Y;
                        }
                    }
                    if (act.IsChargeDash)
                    {
                        var maxRange = act.Range > 0.5f ? act.Range : 36f;
                        var step = MathF.Min(act.ChargeSpeed * dtSec, MathF.Max(0f, maxRange - actRt.ChargeTraveled));
                        if (step > 0f)
                        {
                            var nx = e.X + actRt.LockedDir.X * step;
                            var ny = e.Y + actRt.LockedDir.Y * step;
                            if (IsWalkable(nx, ny))
                            {
                                e.X = nx;
                                e.Y = ny;
                                actRt.ChargeTraveled += step;
                            }
                        }
                    }

                    if (!actRt.HitResolved)
                    {
                        var shape = ResolveBossActionShape(act.ShapeHint);
                        var hitboxGrid = shape == HazardShapeKind.Circle ? actRt.LockedDest : actRt.LockedOrigin;
                        var hitboxRadius = shape == HazardShapeKind.Cone
                            ? (act.Range > 0.5f ? act.Range : 22f)
                            : (act.WidthOrRadius > 0.5f ? act.WidthOrRadius : 8f);
                        var hitboxLength = act.Range > 0.5f ? act.Range : hitboxRadius;
                        var halfAngleRad = (act.HalfAngleDeg > 0.5f ? act.HalfAngleDeg : 42f) * MathF.PI / 180f;

                        var hitbox = new GroundHazard(
                            EntityId: e.Spec.Id,
                            Metadata: e.CurrentMetadata,
                            ShortName: act.SkillName,
                            Grid: hitboxGrid,
                            Radius: hitboxRadius,
                            ThreatWeight: e.Spec.IsBoss ? 4.2f : 2.6f,
                            DistanceFromPlayer: NumVec2.Distance(new NumVec2(_px, _py), hitboxGrid),
                            Shape: shape,
                            Direction: actRt.LockedDir,
                            Length: hitboxLength,
                            HalfAngleRad: halfAngleRad,
                            TimeToImpactMs: 0f,
                            Velocity: default,
                            IsFromActorAction: true);

                        var iframeAllowed = !act.UnavoidableByIframe && _virtualMs <= _dodgeIframeUntilMs;
                        var insideHitbox = WorldModel.IsPointInsideHazard(new NumVec2(_px, _py), hitbox);
                        if (insideHitbox && !iframeAllowed)
                        {
                            actRt.HitResolved = true;
                            _bossActionHazardsHit++;
                            RecordPreDeathLocked($"[{_virtualMs}ms] BOSS_ACTION_HIT skill={act.SkillName} shape={shape} dmg={act.Damage}");
                            ApplyElementalDamageToPlayerLocked(act.Damage, act.Element, $"boss_action:{act.SkillName}@{_virtualMs}ms", act.SkillName, act.CullBelowHpPct);
                            if (_playerDied) return;
                        }
                        else if (_recordReplay && insideHitbox && iframeAllowed && !actRt.IframeDodgeLogged)
                        {
                            actRt.IframeDodgeLogged = true;
                            RecordReplayEventLocked("dodge", $"无敌帧闪避 {act.SkillName}", _px, _py);
                        }
                        else if (!act.IsChargeDash && elapsed >= act.StartupMs + act.ActiveMs * 0.5f)
                        {
                            actRt.HitResolved = true;
                            RecordPreDeathLocked($"[{_virtualMs}ms] BOSS_ACTION_DODGED skill={act.SkillName} shape={shape}");
                        }
                    }
                }
                else if (phase == Poe2Live.ActorActionPhase.Recovery && !actRt.HitResolved)
                {
                    actRt.HitResolved = true;
                    RecordPreDeathLocked($"[{_virtualMs}ms] BOSS_ACTION_DODGED skill={act.SkillName}");
                }
            }
            else if (elapsed >= totalDur && !actRt.HitResolved)
            {
                actRt.HitResolved = true;
                RecordPreDeathLocked($"[{_virtualMs}ms] BOSS_ACTION_DODGED skill={act.SkillName}");
            }
        }
    }

    private static HazardShapeKind ResolveBossActionShape(string? shapeHint)
    {
        if (!string.IsNullOrWhiteSpace(shapeHint))
        {
            if (shapeHint.Equals("Cone", StringComparison.OrdinalIgnoreCase)) return HazardShapeKind.Cone;
            if (shapeHint.Equals("Line", StringComparison.OrdinalIgnoreCase)) return HazardShapeKind.Line;
            if (shapeHint.Equals("Circle", StringComparison.OrdinalIgnoreCase)) return HazardShapeKind.Circle;
        }
        return HazardShapeKind.Circle;
    }

    private void StepHostileProjectilesLocked(float dtSec)
    {
        for (int i = 0; i < _hostileProjectiles.Count; i++)
        {
            var p = _hostileProjectiles[i];
            if (!p.Spawned)
            {
                if (_virtualMs < p.Spec.SpawnAtMs) continue;
                p.Spawned = true;
                p.Active = true;
                p.X = p.Spec.SpawnX;
                p.Y = p.Spec.SpawnY;
                p.Traveled = 0f;
                _hostileProjectilesTotal++;

                if (p.Spec.AimAtPlayerOnSpawn)
                {
                    var dx = _px - p.X;
                    var dy = _py - p.Y;
                    var len = MathF.Sqrt(dx * dx + dy * dy);
                    if (len > 1e-4f) { p.DirX = dx / len; p.DirY = dy / len; }
                    else { p.DirX = 1f; p.DirY = 0f; }
                }
                else
                {
                    var len = MathF.Sqrt(p.Spec.FixedDirX * p.Spec.FixedDirX + p.Spec.FixedDirY * p.Spec.FixedDirY);
                    if (len > 1e-4f) { p.DirX = p.Spec.FixedDirX / len; p.DirY = p.Spec.FixedDirY / len; }
                    else { p.DirX = 1f; p.DirY = 0f; }
                }

                RecordPreDeathLocked($"[{_virtualMs}ms] HOSTILE_PROJ_SPAWN id={p.Spec.Id} meta={p.Spec.Metadata} ({p.X:F1},{p.Y:F1}) dir=({p.DirX:F2},{p.DirY:F2})");
                continue;
            }

            if (!p.Active) continue;

            var step = p.Spec.Speed * dtSec;
            var prevX = p.X;
            var prevY = p.Y;
            var nextX = prevX + p.DirX * step;
            var nextY = prevY + p.DirY * step;

            if (!IsSegmentWalkableLocked(prevX, prevY, nextX, nextY))
            {
                p.Active = false;
                continue;
            }

            var segDist = DistancePointToSegment(_px, _py, prevX, prevY, nextX, nextY);
            if (segDist <= p.Spec.HitRadius && _virtualMs > _dodgeIframeUntilMs)
            {
                p.Active = false;
                _hostileProjectilesHit++;
                var projTag = !string.IsNullOrEmpty(p.Spec.SkillTag) ? p.Spec.SkillTag : ExtractShortMeta(p.Spec.Metadata);
                RecordPreDeathLocked($"[{_virtualMs}ms] HOSTILE_PROJ_HIT id={p.Spec.Id} dist={segDist:F2}<=r={p.Spec.HitRadius:F1} dmg={p.Spec.Damage}");
                ApplyElementalDamageToPlayerLocked(p.Spec.Damage, p.Spec.Element, $"hostile_proj:{projTag}#{p.Spec.Id}@{_virtualMs}ms", projTag);
                if (_playerDied) return;
                continue;
            }

            p.X = nextX;
            p.Y = nextY;
            p.Traveled += step;
            if (p.Traveled >= p.Spec.MaxRange)
                p.Active = false;
        }
    }

    private void StepProjectilesLocked(float dtSec)
    {
        for (int i = _projectiles.Count - 1; i >= 0; i--)
        {
            var p = _projectiles[i];
            if (p.Delivery == SimSkillDelivery.GroundAoE)
            {
                if (_virtualMs < p.ArriveAtMs) continue;
                _projectiles.RemoveAt(i);
                ResolveGroundAoEImpactLocked(p);
                continue;
            }

            // LinearProjectile: step along ray, stop on wall, check swept segment collision against enemies
            var step = p.Speed * dtSec;
            var prevX = p.CurX;
            var prevY = p.CurY;
            var nextX = prevX + p.DirX * step;
            var nextY = prevY + p.DirY * step;

            // Check wall collision along segment
            if (!IsSegmentWalkableLocked(prevX, prevY, nextX, nextY))
            {
                _projectiles.RemoveAt(i);
                _attackTraces.Add(new StrictAttackTrace(
                    p.ActionId, _virtualMs, p.Key, p.AimSx, p.AimSy, p.AimGx, p.AimGy,
                    new NumVec2(_px, _py), null, StrictAttackOutcome.Missed, 0, 99.0,
                    p.IntendedTargetId, p.DecisionActionId, p.Delivery, p.Initiator, "blocked_by_wall"));
                continue;
            }

            // Check swept distance from segment (prev -> next) to every alive enemy (NO auto-snap, NO enlarged radius)
            EnemyRuntime? hit = null;
            double bestErr = double.MaxValue;
            for (int eIdx = 0; eIdx < _enemies.Count; eIdx++)
            {
                var e = _enemies[eIdx];
                if (!e.IsAlive) continue;
                var segDist = DistancePointToSegment(e.X, e.Y, prevX, prevY, nextX, nextY);
                if (segDist <= p.HitRadius && segDist < bestErr)
                {
                    hit = e;
                    bestErr = segDist;
                }
            }

            if (hit is not null)
            {
                _projectiles.RemoveAt(i);
                RecordImpactOnEnemyLocked(p.ActionId, p.Key, p.AimSx, p.AimSy, p.AimGx, p.AimGy,
                    p.IntendedTargetId, p.DecisionActionId, p.Delivery, p.Initiator, p.Damage, hit, bestErr, p.Element);
                continue;
            }

            p.CurX = nextX;
            p.CurY = nextY;
            p.Traveled += step;
            if (p.Traveled >= p.MaxRange)
            {
                _projectiles.RemoveAt(i);
                _attackTraces.Add(new StrictAttackTrace(
                    p.ActionId, _virtualMs, p.Key, p.AimSx, p.AimSy, p.AimGx, p.AimGy,
                    new NumVec2(_px, _py), null, StrictAttackOutcome.Missed, 0, 99.0,
                    p.IntendedTargetId, p.DecisionActionId, p.Delivery, p.Initiator, "range_expired"));
            }
        }
    }

    private void ResolveGroundAoEImpactLocked(PendingProjectile p)
    {
        EnemyRuntime? hit = null;
        double hitErr = double.MaxValue;
        for (int i = 0; i < _enemies.Count; i++)
        {
            var e = _enemies[i];
            if (!e.IsAlive) continue;
            var err = Math.Sqrt((e.X - p.AimGx) * (e.X - p.AimGx) + (e.Y - p.AimGy) * (e.Y - p.AimGy));
            if (err <= p.HitRadius && err < hitErr)
            {
                hit = e;
                hitErr = err;
            }
        }

        if (hit is null)
        {
            // Even when no enemy stands directly inside HitRadius, physical gas-cloud + ExplosiveSpear overlap within 10 cells can still detonate nearby enemies!
            if ((_cfg.EnableComboPhysics || _minionPhysicsActive) && TryResolveGroundWitchComboLocked(p.ActionId, p.DecisionActionId, p.Key, p.AimSx, p.AimSy, p.AimGx, p.AimGy, p.IntendedTargetId, p.Delivery, p.Initiator))
                return;

            _attackTraces.Add(new StrictAttackTrace(
                p.ActionId, _virtualMs, p.Key, p.AimSx, p.AimSy, p.AimGx, p.AimGy,
                new NumVec2(_px, _py), null, StrictAttackOutcome.Missed, 0, 99.0,
                p.IntendedTargetId, p.DecisionActionId, p.Delivery, p.Initiator, "ground_aoe_miss"));
            return;
        }

        RecordImpactOnEnemyLocked(p.ActionId, p.Key, p.AimSx, p.AimSy, p.AimGx, p.AimGy,
            p.IntendedTargetId, p.DecisionActionId, p.Delivery, p.Initiator, p.Damage, hit, hitErr, p.Element);
    }

    private void RecordImpactOnEnemyLocked(
        int actionId, string key, int sx, int sy, float aimGx, float aimGy,
        uint? intendedId, int decisionActionId, SimSkillDelivery delivery, string initiator, int damage,
        EnemyRuntime hit, double hitErr, string element = "Physical")
    {
        if (!hit.IsTargetable)
        {
            _attackTraces.Add(new StrictAttackTrace(
                actionId, _virtualMs, key, sx, sy, aimGx, aimGy, new NumVec2(_px, _py),
                hit.Spec.Id, StrictAttackOutcome.HitImmune, 0, hitErr,
                intendedId, decisionActionId, delivery, initiator, "target_immune"));
            return;
        }

        var dealtBase = ApplyDamageToEnemyLocked(hit, damage, element);
        var bonusDmg = 0;
        var extraNote = "";
        if (_cfg.EnableComboPhysics || _minionPhysicsActive)
        {
            var slotName = ResolveEffectiveSkillNameLocked(key);
            _comboAnchors.RemoveAll(a => a.Consumed || a.ExpiresAtMs <= _virtualMs || a.RemainingChains <= 0);

            if (slotName.Contains("LightningRod", StringComparison.OrdinalIgnoreCase)
                || slotName.Contains("Lightning Rod", StringComparison.OrdinalIgnoreCase))
            {
                _synergySetupCasts++;
                _comboAnchors.Add(new PhysicalComboAnchor("la_rod_chain", aimGx, aimGy, _virtualMs + 6000, remainingChains: 3));
                while (_comboAnchors.Count(a => a.Group == "la_rod_chain") > 4)
                    _comboAnchors.Remove(_comboAnchors.First(a => a.Group == "la_rod_chain"));
                extraNote = "+rod_placed";
            }
            else if (slotName.Contains("LightningArrow", StringComparison.OrdinalIgnoreCase)
                || slotName.Contains("Lightning Arrow", StringComparison.OrdinalIgnoreCase))
            {
                var nearRods = _comboAnchors.Where(a => a.Group == "la_rod_chain" && !a.Consumed && a.RemainingChains > 0
                    && MathF.Sqrt((a.X - hit.X) * (a.X - hit.X) + (a.Y - hit.Y) * (a.Y - hit.Y)) <= 12f).ToList();
                if (nearRods.Count > 0)
                {
                    _synergyOpportunities++;
                    _synergyTriggersConfirmed++;
                    foreach (var r in nearRods)
                    {
                        r.RemainingChains--;
                        bonusDmg += ApplyDamageToEnemyLocked(hit, 22, "Lightning");
                    }
                    _comboBonusDamage += bonusDmg;
                    extraNote = $"+rod_chain({nearRods.Count},+{bonusDmg})";
                }
            }
            else if (slotName.Contains("FrozenLocus", StringComparison.OrdinalIgnoreCase)
                || slotName.Contains("Frozen Locus", StringComparison.OrdinalIgnoreCase))
            {
                _synergySetupCasts++;
                _comboAnchors.Add(new PhysicalComboAnchor("hollow_palm_ice", aimGx, aimGy, _virtualMs + 5000, remainingChains: 1));
                hit.FreezeBuildup += 60;
                if (hit.FreezeBuildup >= 100) { hit.FrozenUntilMs = _virtualMs + 3000; hit.FreezeBuildup = 0; }
                extraNote = "+ice_crystal";
            }
            else if (slotName.Contains("GlacialCascade", StringComparison.OrdinalIgnoreCase)
                || slotName.Contains("Glacial Cascade", StringComparison.OrdinalIgnoreCase))
            {
                var playerToHit = MathF.Sqrt((hit.X - _px) * (hit.X - _px) + (hit.Y - _py) * (hit.Y - _py));
                var nearCrystal = _comboAnchors.FirstOrDefault(a => a.Group == "hollow_palm_ice" && !a.Consumed
                    && MathF.Sqrt((a.X - hit.X) * (a.X - hit.X) + (a.Y - hit.Y) * (a.Y - hit.Y)) <= 9f);
                var isFrozen = hit.FrozenUntilMs > _virtualMs;
                if (nearCrystal is not null || isFrozen)
                {
                    _synergyOpportunities++;
                    // Tip burst requires sweet-spot distance [12..24] cells!
                    if (playerToHit is >= 12f and <= 24f)
                    {
                        _synergyTriggersConfirmed++;
                        if (nearCrystal is not null) nearCrystal.Consumed = true;
                        if (isFrozen) hit.FrozenUntilMs = 0;
                        bonusDmg = ApplyDamageToEnemyLocked(hit, 55, "Cold");
                        _comboBonusDamage += bonusDmg;
                        extraNote = $"+crystal_shatter(dist={playerToHit:F1},+{bonusDmg})";
                    }
                    else
                    {
                        extraNote = $"tip_dist_miss({playerToHit:F1})";
                    }
                }
            }
            else if (slotName.Contains("IceStrike", StringComparison.OrdinalIgnoreCase)
                || slotName.Contains("Ice Strike", StringComparison.OrdinalIgnoreCase))
            {
                hit.FreezeBuildup += 55;
                if (hit.FreezeBuildup >= 100) { hit.FrozenUntilMs = _virtualMs + 3000; hit.FreezeBuildup = 0; extraNote = "+frozen"; }
            }
            else if (IsContagionSkill(slotName))
            {
                _synergySetupCasts++;
                hit.ContagionUntilMs = _virtualMs + 5000;
                if (hit.EssenceDrainUntilMs > _virtualMs)
                {
                    _synergyOpportunities++;
                    _synergyTriggersConfirmed++;
                    var spreadBonus = ApplyDamageToEnemyLocked(hit, 45, "Chaos");
                    bonusDmg += spreadBonus;
                    _comboBonusDamage += spreadBonus;
                    hit.EssenceDrainUntilMs = 0;
                    SpreadContagionDotLocked(hit);
                    extraNote = $"+contagion_ed_spread(+{spreadBonus})";
                }
                else
                {
                    extraNote = "+contagion_applied";
                }
            }
            else if (IsEssenceDrainSkill(slotName))
            {
                if (hit.ContagionUntilMs > _virtualMs)
                {
                    _synergyOpportunities++;
                    _synergyTriggersConfirmed++;
                    var spreadBonus = ApplyDamageToEnemyLocked(hit, 45, "Chaos");
                    bonusDmg += spreadBonus;
                    _comboBonusDamage += spreadBonus;
                    hit.ContagionUntilMs = 0;
                    SpreadContagionDotLocked(hit);
                    extraNote = $"+contagion_ed_spread(+{spreadBonus})";
                }
                else
                {
                    _synergySetupCasts++;
                    hit.EssenceDrainUntilMs = _virtualMs + 5000;
                    extraNote = "+essence_drain_applied";
                }
            }
            else if (IsGasArrowSkill(slotName))
            {
                var nearSpear = _comboAnchors.FirstOrDefault(a => a.Group == "witch_explosive_spear" && !a.Consumed
                    && MathF.Sqrt((a.X - hit.X) * (a.X - hit.X) + (a.Y - hit.Y) * (a.Y - hit.Y)) <= 10f);
                if (nearSpear is not null)
                {
                    _synergyOpportunities++;
                    _synergyTriggersConfirmed++;
                    nearSpear.Consumed = true;
                    var det = ApplyDamageToEnemyLocked(hit, 65, "Fire");
                    bonusDmg += det;
                    _comboBonusDamage += det;
                    extraNote = $"+gas_spear_detonation(+{det})";
                }
                else
                {
                    _synergySetupCasts++;
                    _comboAnchors.Add(new PhysicalComboAnchor("witch_gas_cloud", hit.X, hit.Y, _virtualMs + 5000, remainingChains: 1));
                    extraNote = "+gas_cloud_placed";
                }
            }
            else if (IsExplosiveSpearSkill(slotName) || IsFlameWallSkill(slotName))
            {
                var nearGas = _comboAnchors.FirstOrDefault(a => a.Group == "witch_gas_cloud" && !a.Consumed
                    && MathF.Sqrt((a.X - hit.X) * (a.X - hit.X) + (a.Y - hit.Y) * (a.Y - hit.Y)) <= 10f);
                if (nearGas is not null)
                {
                    _synergyOpportunities++;
                    _synergyTriggersConfirmed++;
                    nearGas.Consumed = true;
                    var det = ApplyDamageToEnemyLocked(hit, 65, "Fire");
                    bonusDmg += det;
                    _comboBonusDamage += det;
                    extraNote = $"+gas_fire_detonation(+{det})";
                }
                else if (IsExplosiveSpearSkill(slotName))
                {
                    _synergySetupCasts++;
                    _comboAnchors.Add(new PhysicalComboAnchor("witch_explosive_spear", hit.X, hit.Y, _virtualMs + 3000, remainingChains: 1));
                    extraNote = "+explosive_spear_lodged";
                }
            }
        }

        var totalDmg = dealtBase + bonusDmg;
        _playerDirectDamageDealt += totalDmg;
        var outcome = intendedId.HasValue && hit.Spec.Id != intendedId.Value
            ? StrictAttackOutcome.WrongTarget
            : StrictAttackOutcome.HitDamaged;
        if (outcome == StrictAttackOutcome.HitDamaged && !_firstEffectiveDamageMs.HasValue)
            _firstEffectiveDamageMs = _virtualMs;
        _attackTraces.Add(new StrictAttackTrace(
            actionId, _virtualMs, key, sx, sy, aimGx, aimGy, new NumVec2(_px, _py),
            hit.Spec.Id, outcome, totalDmg, hitErr,
            intendedId, decisionActionId, delivery, initiator,
            outcome == StrictAttackOutcome.WrongTarget ? $"intended={intendedId} hit={hit.Spec.Id}" : $"hit{extraNote}"));
    }

    private int ApplyDamageToEnemyLocked(EnemyRuntime target, int rawDamage, string element)
    {
        if (!target.IsAlive || rawDamage <= 0) return 0;
        var resPct = element.ToLowerInvariant() switch
        {
            "fire" => target.Spec.FireRes,
            "cold" => target.Spec.ColdRes,
            "lightning" => target.Spec.LightningRes,
            "chaos" => target.Spec.ChaosRes,
            _ => target.Spec.PhysicalMitPct,
        };
        var effDmg = resPct == 0
            ? rawDamage
            : Math.Max(1, (int)MathF.Round(rawDamage * (100f - Math.Clamp(resPct, -50, 85)) / 100f));

        int prevHp = target.HpCur;
        int nextHp = Math.Max(0, prevHp - effDmg);
        if (_cfg.BossArenaHook is not null && _arenaCtx is not null)
            _cfg.BossArenaHook.OnEnemyDamaged(_arenaCtx, target.Spec.Id, prevHp, ref nextHp);

        target.HpCur = Math.Clamp(nextHp, 0, target.Spec.HpMax);
        int actualDealt = Math.Max(0, prevHp - target.HpCur);
        if (prevHp > 0 && !target.IsAlive)
        {
            _corpsesNearby++;
            if (_cfg.BossArenaHook is not null && _arenaCtx is not null)
                _cfg.BossArenaHook.OnEnemyKilled(_arenaCtx, target.Spec.Id, target.CurrentMetadata);
            if (_recordReplay)
            {
                var shortMeta = ExtractShortMeta(target.CurrentMetadata);
                RecordReplayEventLocked("kill", target.Spec.IsBoss ? $"击杀首领: {shortMeta}" : $"击杀召唤物: {shortMeta}", target.X, target.Y);
                if (target.Spec.IsBoss)
                    CaptureReplayFrameLocked();
            }
        }
        return actualDealt;
    }

    private void ApplyElementalDamageToPlayerLocked(int rawDmg, string element, string source, string skillId, float cullBelowHpPct = 0f)
    {
        if (_playerDied || rawDmg <= 0) return;
        var resPct = element.ToLowerInvariant() switch
        {
            "fire" => _cfg.PlayerFireRes,
            "cold" => _cfg.PlayerColdRes,
            "lightning" => _cfg.PlayerLightningRes,
            "chaos" => _cfg.PlayerChaosRes,
            _ => 0,
        };
        var mitigated = resPct == 0
            ? rawDmg
            : Math.Max(1, (int)MathF.Round(rawDmg * (100f - Math.Clamp(resPct, -60, 75)) / 100f));

        _lastPlayerDamageAtMs = _virtualMs;
        int rem = mitigated;
        if (_esCur > 0)
        {
            var isChaos = element.Equals("chaos", StringComparison.OrdinalIgnoreCase);
            var esCost = isChaos ? rem * 2 : rem;
            if (_esCur >= esCost)
            {
                _esCur -= esCost;
                rem = 0;
            }
            else
            {
                var absorbed = isChaos ? _esCur / 2 : _esCur;
                _esCur = 0;
                rem = Math.Max(0, rem - absorbed);
            }
        }

        if (rem > 0)
            _hpCur = Math.Max(0, _hpCur - rem);

        if (cullBelowHpPct > 0f && _hpCur > 0 && (_hpCur * 100f / Math.Max(1, _playerHpMax)) <= cullBelowHpPct)
        {
            _hpCur = 0;
            source += ":CULLED";
        }

        var hpPct = _hpCur * 100.0 / Math.Max(1, _playerHpMax);
        if (hpPct < _minPlayerHpPct) _minPlayerHpPct = hpPct;

        RecordPreDeathLocked($"[{_virtualMs}ms] DAMAGE -{mitigated}({element},raw={rawDmg}) src={source} hp={_hpCur}/{_playerHpMax} es={_esCur}/{_playerEsMax} pos=({_px:F1},{_py:F1})");
        if (_recordReplay)
        {
            var label = string.IsNullOrWhiteSpace(skillId) ? ExtractShortMeta(source) : skillId;
            RecordReplayEventLocked("hit", $"{label} -{mitigated} ({element})", _px, _py, mitigated);
        }
        if (_hpCur == 0)
        {
            _playerDied = true;
            _firstDeathMs = _virtualMs;
            _firstFatalEvent = source;
            RecordPreDeathLocked($"[{_virtualMs}ms] PLAYER_DIED fatal={source}");
            if (_recordReplay)
            {
                var label = string.IsNullOrWhiteSpace(skillId) ? ExtractShortMeta(source) : skillId;
                RecordReplayEventLocked("death", $"角色阵亡: {label}", _px, _py, mitigated);
                CaptureReplayFrameLocked();
            }
        }
        if (_cfg.BossArenaHook is not null && _arenaCtx is not null)
            _cfg.BossArenaHook.OnPlayerDamaged(_arenaCtx, skillId, element, rawDmg, mitigated, _playerDied);
    }

    private void ApplyLethalDamageLocked(int dmg, string source)
        => ApplyElementalDamageToPlayerLocked(dmg, "Physical", source, ExtractShortMeta(source));

    private void RecordPreDeathLocked(string line)
    {
        _preDeathBuffer.Enqueue(line);
        while (_preDeathBuffer.Count > 100) _preDeathBuffer.Dequeue();
    }

    internal void OnMouseMove(int sx, int sy)
    {
        lock (_lock) { _lastMouseX = sx; _lastMouseY = sy; }
    }

    internal void OnMouseClick(int sx, int sy, MouseButton btn, int holdMs)
    {
        lock (_lock)
        {
            if (_playerDied) return;
            _lastMouseX = sx;
            _lastMouseY = sy;
            _actionSeq++;
            var intent = ConsumePendingIntentLocked();
            if (btn == MouseButton.Left)
            {
                _leftClickMoves++;
                HandleLeftMoveLocked(sx, sy, holdMs, intent?.Initiator ?? "lmb_click", intent?.Reason);
            }
            else if (btn == MouseButton.Right)
            {
                HandleSkillKeyLocked("RMB", sx, sy, intent);
            }
        }
    }

    internal void OnKeyTap(ushort vk, int holdMs)
    {
        lock (_lock)
        {
            if (_playerDied) return;
            _actionSeq++;
            var intent = ConsumePendingIntentLocked();
            if (vk == 0x20) // Space dodge roll
            {
                if (_virtualMs - _lastDodgeMs < _cfg.DodgeRollCooldownMs)
                {
                    RecordPreDeathLocked($"[{_virtualMs}ms] DODGE_ON_CD");
                    return;
                }
                _lastDodgeMs = _virtualMs;
                _dodgeIframeUntilMs = _virtualMs + 260;
                _dodgeRolls++;
                MarkEffectiveActionLocked();
                foreach (var h in _hazards)
                    if (h.IsVisibleAt(_virtualMs) && !h.Detonated && h.FirstDodgeAtMs is null)
                        h.FirstDodgeAtMs = _virtualMs;

                var cam = BuildCameraMatrix(_px, _py);
                var pt = CameraProjection.ScreenToGridApprox(_lastMouseX, _lastMouseY, _px, _py, 0, cam, _cfg.WindowX, _cfg.WindowY, _cfg.WindowWidth, _cfg.WindowHeight);
                if (pt is { } p)
                    MovePlayerAndAttributeLocked((float)p.GridX, (float)p.GridY, _cfg.DodgeRollMaxDistance, intent?.Initiator ?? "dodge_roll", checkUnexpectedCloseIn: false);

                for (int i = 0; i < _enemies.Count; i++)
                {
                    var mob = _enemies[i];
                    if (!mob.IsAlive || mob.Spec.IsBoss) continue;
                    var dxM = _px - mob.X;
                    var dyM = _py - mob.Y;
                    if (dxM * dxM + dyM * dyM <= 7.5f * 7.5f)
                    {
                        _rollsIntoMonsterPack++;
                        RecordPreDeathLocked($"[{_virtualMs}ms] ROLL_INTO_MONSTER_PACK mob={mob.Spec.Id} dist={MathF.Sqrt(dxM * dxM + dyM * dyM):F1}");
                        break;
                    }
                }
                RecordPreDeathLocked($"[{_virtualMs}ms] DODGE_ROLL -> ({_px:F1},{_py:F1})");
                if (_recordReplay)
                {
                    _lastReplayActionText = "翻滚闪避 [Space]";
                    _lastReplayDecisionReason = !string.IsNullOrWhiteSpace(intent?.Reason)
                        ? intent.Reason
                        : (intent?.Initiator ?? "dodge_roll");
                    _lastReplayMoveTarget = new SimReplayPoint(Round2(_px), Round2(_py));
                    _lastReplayMoveTargetUntilMs = _virtualMs + 320;
                    RecordReplayEventLocked("dodge", "翻滚闪避 (iFrame)", _px, _py);
                    CaptureReplayFrameLocked();
                }
                return;
            }

            if (vk is >= 0x31 and <= 0x35) // Flask keys 1-5
            {
                if (_minionPhysicsActive)
                {
                    if (vk == 0x31 && _lifeFlaskCharges > 0 && (_virtualMs - _lastLifeFlaskMs) >= 1200)
                    {
                        _lifeFlaskCharges--;
                        _lastLifeFlaskMs = _virtualMs;
                        _hpCur = Math.Min(_playerHpMax, _hpCur + (int)MathF.Round(_playerHpMax * 0.42f));
                    }
                    else if (vk == 0x32 && _manaFlaskCharges > 0 && (_virtualMs - _lastManaFlaskMs) >= 1200)
                    {
                        _manaFlaskCharges--;
                        _lastManaFlaskMs = _virtualMs;
                        _manaCur = Math.Min(_playerManaMax, _manaCur + (int)MathF.Round(_playerManaMax * 0.50f));
                    }
                }
                if (_recordReplay)
                {
                    _lastReplayActionText = vk == 0x31 ? "生命药剂 [1]" : vk == 0x32 ? "魔力药剂 [2]" : $"药剂 [{(char)vk}]";
                    _lastReplayDecisionReason = !string.IsNullOrWhiteSpace(intent?.Reason) ? intent.Reason : "smart_flask";
                }
                RecordPreDeathLocked($"[{_virtualMs}ms] FLASK_KEY {(char)vk}");
                return;
            }

            if (vk is 0x51 or 0x57 or 0x45 or 0x52 or 0x54) // Q, W, E, R, T
            {
                var keyName = ((char)vk).ToString();
                HandleSkillKeyLocked(keyName, _lastMouseX, _lastMouseY, intent);
            }
        }
    }

    private StrictActionIntent? ConsumePendingIntentLocked()
    {
        var i = _pendingIntent;
        _pendingIntent = null;
        if (i?.IntendedTargetId is { } tid)
        {
            if (_lastIntendedTargetId.HasValue && _lastIntendedTargetId.Value != tid)
                _targetSwitchCount++;
            _lastIntendedTargetId = tid;
        }
        return i;
    }

    private SimSkillSlot ResolveScenarioSlotLocked(string key)
    {
        var activeBar = _skillBarOverride ?? _cfg.SkillBar;
        if (activeBar is not null)
        {
            if (activeBar.TryGetValue(key, out var declared))
                return declared;
            return new SimSkillSlot(
                Name: "Empty",
                ManaCost: 0,
                CooldownMs: 0,
                Delivery: SimSkillDelivery.InstantPoint,
                IsEmpty: true,
                EmptyOrBlockedReason: $"unmapped_slot:{key}");
        }

        // Legacy default skill bar ONLY when scenario did not provide an explicit SkillBar
        var delivery = _cfg.UseProjectileFlight ? SimSkillDelivery.LinearProjectile : SimSkillDelivery.InstantPoint;
        var manaCost = key.Equals("T", StringComparison.OrdinalIgnoreCase) ? 0 : _cfg.SkillManaCost;
        return new SimSkillSlot(
            Name: key.Equals("T", StringComparison.OrdinalIgnoreCase) ? "BowShot" : $"Skill_{key}",
            ManaCost: manaCost,
            CooldownMs: 0,
            Delivery: delivery,
            ProjectileSpeed: _cfg.ProjectileSpeed,
            HitRadius: _cfg.HitRadius,
            Range: _cfg.AttackRange,
            Damage: _cfg.AttackDamage);
    }

    private void HandleLeftMoveLocked(int sx, int sy, int holdMs, string initiator, string? decisionReason = null)
    {
        var cam = BuildCameraMatrix(_px, _py);
        var pt = CameraProjection.ScreenToGridApprox(sx, sy, _px, _py, 0, cam, _cfg.WindowX, _cfg.WindowY, _cfg.WindowWidth, _cfg.WindowHeight);
        if (pt is not { } p) return;

        var walkSpeed = _cfg.PlayerWalkSpeedCellsPerSec > 0.5f ? _cfg.PlayerWalkSpeedCellsPerSec : WalkSpeedCellsPerSec;
        var maxDist = walkSpeed * _activePlayerSlowMult * Math.Clamp(holdMs, 40, 600) / 1000f;
        var (movedDist, wasUnexpectedCloseIn) = MovePlayerAndAttributeLocked((float)p.GridX, (float)p.GridY, maxDist, initiator, checkUnexpectedCloseIn: true);
        if (movedDist >= 0.5f && !wasUnexpectedCloseIn)
            MarkEffectiveActionLocked();
        if (_recordReplay)
        {
            _lastReplayActionText = $"走位 ({initiator})";
            _lastReplayDecisionReason = !string.IsNullOrWhiteSpace(decisionReason) ? decisionReason : initiator;
            _lastReplayMoveTarget = new SimReplayPoint(Round2((float)p.GridX), Round2((float)p.GridY));
            _lastReplayMoveTargetUntilMs = _virtualMs + 350;
        }
    }

    private (float MovedDist, bool WasUnexpectedCloseIn) MovePlayerAndAttributeLocked(
        float tx, float ty, float maxDist, string initiator, bool checkUnexpectedCloseIn)
    {
        var focusTarget = _enemies.FirstOrDefault(e => e.Spec.IsBoss && e.IsAlive)
            ?? _enemies.Where(e => e.IsAlive)
                .OrderBy(e => (e.X - _px) * (e.X - _px) + (e.Y - _py) * (e.Y - _py))
                .FirstOrDefault();
        var beforeDist = focusTarget is not null ? MathF.Sqrt((focusTarget.X - _px) * (focusTarget.X - _px) + (focusTarget.Y - _py) * (focusTarget.Y - _py)) : 999f;
        var prevX = _px;
        var prevY = _py;
        MoveAlongRayLocked(tx, ty, maxDist);
        var movedDist = MathF.Sqrt((_px - prevX) * (_px - prevX) + (_py - prevY) * (_py - prevY));
        bool wasUnexpectedCloseIn = false;

        if (focusTarget is not null && movedDist > 0.05f)
        {
            var afterDist = MathF.Sqrt((focusTarget.X - _px) * (focusTarget.X - _px) + (focusTarget.Y - _py) * (focusTarget.Y - _py));
            var deltaCloser = beforeDist - afterDist;
            if (deltaCloser > 0f)
                _playerMovedCloserCells += deltaCloser;

            if (checkUnexpectedCloseIn && beforeDist <= _cfg.AttackRange && afterDist < beforeDist - 1.5f && afterDist < 22f)
            {
                _unexpectedCloseIns++;
                wasUnexpectedCloseIn = true;
                _firstCloseInAtMs ??= _virtualMs;
            }

            _moveAttributions.Add(new StrictMoveAttribution(_virtualMs, initiator, MathF.Round(beforeDist, 2), MathF.Round(afterDist, 2), MathF.Round(deltaCloser, 2), wasUnexpectedCloseIn));
        }
        return (movedDist, wasUnexpectedCloseIn);
    }

    private void HandleSkillKeyLocked(string key, int sx, int sy, StrictActionIntent? intent)
    {
        var slot = ResolveScenarioSlotLocked(key);
        var decisionId = intent?.DecisionActionId ?? 0;
        var initiator = intent?.Initiator ?? "raw_input";

        if (slot.IsEmpty)
        {
            _invalidSkillDispatches++;
            _attackTraces.Add(new StrictAttackTrace(
                _actionSeq, _virtualMs, key, sx, sy, _px, _py, new NumVec2(_px, _py),
                null, StrictAttackOutcome.NotCast, 0, 0,
                intent?.IntendedTargetId, decisionId, slot.Delivery, initiator,
                string.IsNullOrEmpty(slot.EmptyOrBlockedReason) ? "empty_slot" : slot.EmptyOrBlockedReason));
            return;
        }

        if (_minionPhysicsActive && IsOfferingSlot(slot))
        {
            var aliveOwned = _minionCfg.OwnerVerified ? CountAliveOwnedMinionsLocked() : 0;
            if (aliveOwned <= 0)
            {
                _invalidSkillDispatches++;
                _attackTraces.Add(new StrictAttackTrace(
                    _actionSeq, _virtualMs, key, sx, sy, _px, _py, new NumVec2(_px, _py),
                    null, StrictAttackOutcome.NotCast, 0, 0,
                    intent?.IntendedTargetId, decisionId, slot.Delivery, initiator, "no_legal_sacrifice_target"));
                return;
            }
        }

        if (_minionPhysicsActive && IsPersistentSummonSlot(slot))
        {
            var plannedCap = _minionCfg.OwnerVerified ? GetPlannedPersistentCapLocked() : 0;
            var alivePersistent = _minionCfg.OwnerVerified ? CountAlivePersistentMinionsLocked() : 0;
            if (plannedCap <= 0)
            {
                _invalidSkillDispatches++;
                _attackTraces.Add(new StrictAttackTrace(
                    _actionSeq, _virtualMs, key, sx, sy, _px, _py, new NumVec2(_px, _py),
                    null, StrictAttackOutcome.NotCast, 0, 0,
                    intent?.IntendedTargetId, decisionId, slot.Delivery, initiator, "persistent_summon_unavailable"));
                return;
            }
            if (alivePersistent >= plannedCap)
            {
                _duplicatePersistentSummonCasts++;
                _attackTraces.Add(new StrictAttackTrace(
                    _actionSeq, _virtualMs, key, sx, sy, _px, _py, new NumVec2(_px, _py),
                    null, StrictAttackOutcome.NotCast, 0, 0,
                    intent?.IntendedTargetId, decisionId, slot.Delivery, initiator, "duplicate_persistent_summon_at_cap"));
                return;
            }
        }

        if (slot.CooldownMs > 0 && _slotLastCastMs.TryGetValue(key, out var lastMs) && (_virtualMs - lastMs) < slot.CooldownMs)
        {
            _attackTraces.Add(new StrictAttackTrace(
                _actionSeq, _virtualMs, key, sx, sy, _px, _py, new NumVec2(_px, _py),
                null, StrictAttackOutcome.NotCast, 0, 0,
                intent?.IntendedTargetId, decisionId, slot.Delivery, initiator, "slot_on_cooldown"));
            return;
        }

        if (slot.ManaCost > 0 && _manaCur < slot.ManaCost)
        {
            _attackTraces.Add(new StrictAttackTrace(
                _actionSeq, _virtualMs, key, sx, sy, _px, _py, new NumVec2(_px, _py),
                null, StrictAttackOutcome.NotCast, 0, 0,
                intent?.IntendedTargetId, decisionId, slot.Delivery, initiator, "insufficient_mana"));
            return;
        }

        _manaCur = Math.Max(0, _manaCur - slot.ManaCost);
        _slotLastCastMs[key] = _virtualMs;
        MarkEffectiveActionLocked();
        if (_recordReplay)
        {
            _lastReplayActionText = $"{slot.Name} [{key}]";
            _lastReplayDecisionReason = !string.IsNullOrWhiteSpace(intent?.Reason) ? intent.Reason : initiator;
        }

        if (_minionPhysicsActive)
        {
            if (IsOfferingSlot(slot))
            {
                ExecuteOfferingSacrificeLocked();
                _attackTraces.Add(new StrictAttackTrace(
                    _actionSeq, _virtualMs, key, sx, sy, _px, _py, new NumVec2(_px, _py),
                    null, StrictAttackOutcome.NotCast, 0, 0,
                    intent?.IntendedTargetId, decisionId, slot.Delivery, initiator, "offering_cast_ok"));
                return;
            }

            if (IsPersistentSummonSlot(slot))
            {
                _attackTraces.Add(new StrictAttackTrace(
                    _actionSeq, _virtualMs, key, sx, sy, _px, _py, new NumVec2(_px, _py),
                    null, StrictAttackOutcome.NotCast, 0, 0,
                    intent?.IntendedTargetId, decisionId, slot.Delivery, initiator, "persistent_summon_ok"));
                return;
            }

            if (_minionCfg.OwnerVerified)
            {
                TrySpawnTemporaryMinionsOnCastLocked(slot.Name);
            }
        }

        var cam = BuildCameraMatrix(_px, _py);
        var pt = CameraProjection.ScreenToGridApprox(sx, sy, _px, _py, 0, cam, _cfg.WindowX, _cfg.WindowY, _cfg.WindowWidth, _cfg.WindowHeight);
        var aimGx = (float)(pt?.GridX ?? _px);
        var aimGy = (float)(pt?.GridY ?? _py);

        if (slot.IsMovementSkill)
        {
            MovePlayerAndAttributeLocked(aimGx, aimGy, slot.MovementDistance > 0 ? slot.MovementDistance : 10f, $"{initiator}:move_skill:{key}", checkUnexpectedCloseIn: true);
            _attackTraces.Add(new StrictAttackTrace(
                _actionSeq, _virtualMs, key, sx, sy, aimGx, aimGy, new NumVec2(_px, _py),
                null, StrictAttackOutcome.NotCast, 0, 0,
                intent?.IntendedTargetId, decisionId, slot.Delivery, initiator, "movement_skill_not_attack"));
            return;
        }

        // Intended target comes ONLY from explicit decision intent (never inferred backwards from aim proximity!).
        uint? intended = intent?.IntendedTargetId;

        if (slot.Delivery == SimSkillDelivery.LinearProjectile)
        {
            var dx = aimGx - _px;
            var dy = aimGy - _py;
            var len = MathF.Sqrt(dx * dx + dy * dy);
            if (len < 0.05f)
            {
                _attackTraces.Add(new StrictAttackTrace(
                    _actionSeq, _virtualMs, key, sx, sy, aimGx, aimGy, new NumVec2(_px, _py),
                    null, StrictAttackOutcome.Missed, 0, 99.0, intended, decisionId, slot.Delivery, initiator, "zero_aim_vector"));
                return;
            }
            var dirX = dx / len;
            var dirY = dy / len;
            _projectiles.Add(new PendingProjectile(
                _actionSeq, decisionId, key, sx, sy, aimGx, aimGy, intended, slot.Delivery, initiator,
                _px, _py, dirX, dirY, MathF.Max(10f, slot.ProjectileSpeed), slot.HitRadius, slot.Range, slot.Damage, 0, slot.Element));
            return;
        }

        if (slot.Delivery == SimSkillDelivery.GroundAoE)
        {
            var dist = MathF.Sqrt((aimGx - _px) * (aimGx - _px) + (aimGy - _py) * (aimGy - _py));
            if (dist > slot.Range)
            {
                _attackTraces.Add(new StrictAttackTrace(
                    _actionSeq, _virtualMs, key, sx, sy, aimGx, aimGy, new NumVec2(_px, _py),
                    null, StrictAttackOutcome.Missed, 0, dist, intended, decisionId, slot.Delivery, initiator, "out_of_range"));
                return;
            }
            var delayMs = slot.ProjectileSpeed > 0 ? (long)Math.Clamp(dist / slot.ProjectileSpeed * 1000f, 30, 800) : 0;
            if (delayMs > 0)
            {
                _projectiles.Add(new PendingProjectile(
                    _actionSeq, decisionId, key, sx, sy, aimGx, aimGy, intended, slot.Delivery, initiator,
                    aimGx, aimGy, 0, 0, slot.ProjectileSpeed, slot.HitRadius, slot.Range, slot.Damage, _virtualMs + delayMs, slot.Element));
            }
            else
            {
                ResolveInstantPointImpactLocked(_actionSeq, decisionId, key, sx, sy, aimGx, aimGy, intended, slot, initiator);
            }
            return;
        }

        if (_recordReplay && _transientPlayerVisuals is not null)
        {
            var vdx = aimGx - _px;
            var vdy = aimGy - _py;
            var vlen = MathF.Sqrt(vdx * vdx + vdy * vdy);
            var vx = vlen > 0.1f ? (vdx / vlen) * 40f : 0f;
            var vy = vlen > 0.1f ? (vdy / vlen) * 40f : 0f;
            _transientPlayerVisuals.Add(new SimReplayProjectile(
                Round2(aimGx), Round2(aimGy), Round2(vx), Round2(vy),
                IsHostile: false, Radius: Round2(slot.HitRadius), Element: slot.Element, ShortName: slot.Name));
        }

        ResolveInstantPointImpactLocked(_actionSeq, decisionId, key, sx, sy, aimGx, aimGy, intended, slot, initiator);
    }

    private void ResolveInstantPointImpactLocked(
        int actionId, int decisionActionId, string key, int sx, int sy, float aimGx, float aimGy,
        uint? intendedId, SimSkillSlot slot, string initiator)
    {
        EnemyRuntime? hit = null;
        double hitErr = double.MaxValue;
        for (int i = 0; i < _enemies.Count; i++)
        {
            var e = _enemies[i];
            if (!e.IsAlive) continue;
            var pDist = MathF.Sqrt((e.X - _px) * (e.X - _px) + (e.Y - _py) * (e.Y - _py));
            if (pDist > slot.Range) continue;
            var err = Math.Sqrt((e.X - aimGx) * (e.X - aimGx) + (e.Y - aimGy) * (e.Y - aimGy));
            if (err <= slot.HitRadius && err < hitErr)
            {
                if (AStarPathfinder.HasLineOfSight(_cfg.Walkable, _cfg.GridWidth, _cfg.GridHeight, (int)MathF.Round(_px), (int)MathF.Round(_py), (int)MathF.Round(e.X), (int)MathF.Round(e.Y)))
                {
                    hit = e;
                    hitErr = err;
                }
            }
        }

        if (hit is null)
        {
            _attackTraces.Add(new StrictAttackTrace(
                actionId, _virtualMs, key, sx, sy, aimGx, aimGy, new NumVec2(_px, _py),
                null, StrictAttackOutcome.Missed, 0, hitErr == double.MaxValue ? 99.0 : hitErr,
                intendedId, decisionActionId, slot.Delivery, initiator, "instant_miss"));
            return;
        }

        RecordImpactOnEnemyLocked(actionId, key, sx, sy, aimGx, aimGy, intendedId, decisionActionId, slot.Delivery, initiator, slot.Damage, hit, hitErr, slot.Element);
    }

    private bool IsSegmentWalkableLocked(float x0, float y0, float x1, float y1)
    {
        var dx = x1 - x0;
        var dy = y1 - y0;
        var dist = MathF.Sqrt(dx * dx + dy * dy);
        var steps = Math.Max(1, (int)MathF.Ceiling(dist * 2f));
        for (int s = 1; s <= steps; s++)
        {
            var t = s / (float)steps;
            if (!IsWalkable(x0 + dx * t, y0 + dy * t))
                return false;
        }
        return true;
    }

    private static double DistancePointToSegment(float px, float py, float ax, float ay, float bx, float by)
    {
        var abx = bx - ax;
        var aby = by - ay;
        var apx = px - ax;
        var apy = py - ay;
        var abLen2 = abx * abx + aby * aby;
        var t = abLen2 <= 1e-6f ? 0f : Math.Clamp((apx * abx + apy * aby) / abLen2, 0f, 1f);
        var cx = ax + abx * t;
        var cy = ay + aby * t;
        return Math.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy));
    }

    private void MoveAlongRayLocked(float tx, float ty, float maxDist)
    {
        var dx = tx - _px;
        var dy = ty - _py;
        var dist = MathF.Sqrt(dx * dx + dy * dy);
        if (dist < 0.05f || maxDist <= 0f) return;

        var travel = MathF.Min(dist, maxDist);
        var dirX = dx / dist;
        var dirY = dy / dist;
        var moved = 0f;
        while (moved < travel)
        {
            var step = MathF.Min(0.5f, travel - moved);
            var nx = _px + dirX * step;
            var ny = _py + dirY * step;
            if (IsWalkable(nx, ny))
            {
                _px = nx; _py = ny; moved += step;
            }
            else if (MathF.Abs(dirX) >= 0.15f && IsWalkable(nx, _py))
            {
                _px = nx; moved += step;
            }
            else if (MathF.Abs(dirY) >= 0.15f && IsWalkable(_px, ny))
            {
                _py = ny; moved += step;
            }
            else break;
        }
        if (moved > 0f) _exploration.Update(_px, _py, new AreaIdentity(_cfg.AreaCode, _cfg.AreaHash));
    }

    private bool IsWalkable(float gx, float gy)
    {
        var x = (int)MathF.Round(gx);
        var y = (int)MathF.Round(gy);
        return (uint)x < (uint)_cfg.GridWidth && (uint)y < (uint)_cfg.GridHeight && _cfg.Walkable[y * _cfg.GridWidth + x] != 0;
    }

    private static Vector3 ToWorld(float gx, float gy)
        => new() { X = gx * Poe2.WorldToGridRatio, Y = gy * Poe2.WorldToGridRatio, Z = 0f };

    private static float[] BuildCameraMatrix(float px, float py)
    {
        const float Scale = 1f / (65f * Poe2.WorldToGridRatio);
        float tx = -px * Poe2.WorldToGridRatio * Scale;
        float ty = -py * Poe2.WorldToGridRatio * Scale;
        var m = new float[16];
        m[0] = Scale;
        m[5] = Scale;
        m[10] = 1f;
        m[12] = tx;
        m[13] = ty;
        m[15] = 1f;
        return m;
    }

    private void InitializePersistentMinionsLocked(IReadOnlyList<SimMinionSpec>? specs)
    {
        _persistentGroups.Clear();
        if (specs is null) return;
        for (int gIdx = 0; gIdx < specs.Count; gIdx++)
        {
            var spec = specs[gIdx];
            var group = new MinionGroupRuntime(spec);
            if (spec.Unlocked && spec.Enabled && spec.Count > 0)
            {
                for (int i = 0; i < spec.Count; i++)
                {
                    var angle = (gIdx * 1.1f) + (i * 0.85f);
                    var ox = MathF.Cos(angle) * 5.0f;
                    var oy = MathF.Sin(angle) * 5.0f;
                    var mx = IsWalkable(_px + ox, _py + oy) ? _px + ox : _px;
                    var my = IsWalkable(_px + ox, _py + oy) ? _py + oy : _py;
                    group.Units.Add(new MinionUnitRuntime(++_minionUnitSeq, spec, mx, my, ox, oy));
                }
            }
            _persistentGroups.Add(group);
        }
    }

    private MinionSnapshotInfo BuildMinionSnapshotLocked()
    {
        int activePersistent = 0;
        int plannedCap = 0;
        int deadRespawning = 0;
        var units = new List<MinionUnitStatus>(_persistentGroups.Count + 2);

        foreach (var g in _persistentGroups)
        {
            var spec = g.Spec;
            int maxCap = spec.MaxCap > 0 ? spec.MaxCap : Math.Max(0, spec.Count);
            int alive = 0;
            int respawning = 0;
            int minReviveMs = int.MaxValue;

            if (_minionCfg.OwnerVerified && spec.Unlocked && spec.Enabled)
            {
                plannedCap += Math.Max(0, spec.Count);
                foreach (var u in g.Units)
                {
                    if (u.IsAlive) alive++;
                    else if (u.ReviveRemainingMs > 0)
                    {
                        respawning++;
                        if (u.ReviveRemainingMs < minReviveMs) minReviveMs = u.ReviveRemainingMs;
                    }
                }
                activePersistent += alive;
                deadRespawning += respawning;
            }

            var state = !_minionCfg.OwnerVerified ? MinionAvailabilityState.Unknown
                : !spec.Unlocked ? MinionAvailabilityState.NotUnlocked
                : !spec.Enabled ? MinionAvailabilityState.UnlockedDisabled
                : alive > 0 ? MinionAvailabilityState.Active
                : respawning > 0 ? MinionAvailabilityState.AllDeadRespawning
                : MinionAvailabilityState.ZeroConfirmed;

            units.Add(new MinionUnitStatus
            {
                SkillId = spec.SkillId,
                Name = spec.Name,
                NameZh = spec.NameZh,
                OwnerCharacterId = _minionCfg.OwnerCharacterId,
                Origin = spec.Origin,
                IsPersistent = true,
                State = state,
                MaxCap = maxCap,
                PlannedCount = Math.Max(0, spec.Count),
                AliveCount = alive,
                SpiritPerUnit = spec.SpiritPerUnit,
                TotalSpiritReserved = (spec.Unlocked && spec.Enabled) ? spec.SpiritPerUnit * Math.Max(0, spec.Count) : 0,
                DurationSec = null,
                ReviveRemainingSec = respawning > 0 ? Math.Round(minReviveMs / 1000.0, 2) : null,
                SourceItemId = spec.SourceItemId,
                EstimatedUnitDps = spec.AttackIntervalMs > 0 ? Math.Round(spec.DamagePerHit * 1000.0 / spec.AttackIntervalMs, 1) : 0,
            });
        }

        int activeTemp = 0;
        if (_minionCfg.OwnerVerified)
        {
            foreach (var grp in _tempMinions.Where(t => t.IsAlive && t.RemainingDurationMs > 0).GroupBy(t => t.SkillId, StringComparer.OrdinalIgnoreCase))
            {
                var list = grp.ToList();
                var sample = list[0];
                activeTemp += list.Count;
                units.Add(new MinionUnitStatus
                {
                    SkillId = sample.SkillId,
                    Name = sample.Name,
                    NameZh = sample.NameZh,
                    OwnerCharacterId = _minionCfg.OwnerCharacterId,
                    Origin = MinionOriginKind.TemporaryTrigger,
                    IsPersistent = false,
                    State = MinionAvailabilityState.Active,
                    MaxCap = sample.SkillId.Equals("bone_construct", StringComparison.OrdinalIgnoreCase)
                        ? _minionCfg.BoneConstructMaxCap
                        : _minionCfg.RagingSpiritMaxCap,
                    PlannedCount = list.Count,
                    AliveCount = list.Count,
                    SpiritPerUnit = 0,
                    TotalSpiritReserved = 0,
                    DurationSec = Math.Round(list.Max(x => x.RemainingDurationMs) / 1000.0, 2),
                    ReviveRemainingSec = null,
                    SourceItemId = "",
                    EstimatedUnitDps = sample.AttackIntervalMs > 0 ? Math.Round(sample.DamagePerHit * 1000.0 / sample.AttackIntervalMs, 1) : 0,
                });
            }
        }

        return new MinionSnapshotInfo(
            OwnerCharacterId: _minionCfg.OwnerCharacterId,
            OwnerVerified: _minionCfg.OwnerVerified,
            ObservationState: _minionCfg.OwnerVerified ? "Simulated" : "Unknown",
            ActivePersistentCount: activePersistent,
            ActiveTemporaryCount: activeTemp,
            PlannedPersistentCap: plannedCap,
            DeadRespawningCount: deadRespawning,
            UnverifiedFriendlyCount: _minionCfg.UnverifiedFriendlyCount,
            TotalMinionDamageDealt: _minionDamageDealt,
            MinionAttackTicks: _minionAttackCount,
            MinionsActivelyAttacking: _minionCfg.OwnerVerified && HasMinionsActivelyAttackingLocked(),
            CorpsesNearby: _corpsesNearby,
            Units: units);
    }

    private void StepMinionsAndPressureLocked(int dtMs, float dtSec)
    {
        // 1. Advance persistent minion respawn timers & track downtime honestly
        bool anyPersistentRespawning = false;
        foreach (var g in _persistentGroups)
        {
            if (!g.Spec.Unlocked || !g.Spec.Enabled) continue;
            foreach (var u in g.Units)
            {
                if (!u.IsAlive && u.ReviveRemainingMs > 0)
                {
                    anyPersistentRespawning = true;
                    u.ReviveRemainingMs = Math.Max(0, u.ReviveRemainingMs - dtMs);
                    if (u.ReviveRemainingMs == 0)
                    {
                        u.HpCur = Math.Max(1, g.Spec.HpMax);
                        u.AttackAccumMs = 0;
                        u.X = IsWalkable(_px + u.OffsetX, _py + u.OffsetY) ? _px + u.OffsetX : _px;
                        u.Y = IsWalkable(_px + u.OffsetX, _py + u.OffsetY) ? _py + u.OffsetY : _py;
                        RecordPreDeathLocked($"[{_virtualMs}ms] MINION_REVIVED skill={g.Spec.SkillId}#{u.UnitId}");
                    }
                }
            }
        }
        if (anyPersistentRespawning)
            _minionDowntimeMs += dtMs;

        // 2. Advance temporary minion timers and expire cleanly when timer hits 0
        for (int i = _tempMinions.Count - 1; i >= 0; i--)
        {
            var t = _tempMinions[i];
            t.RemainingDurationMs -= dtMs;
            if (t.RemainingDurationMs <= 0 || !t.IsAlive)
            {
                if (t.RemainingDurationMs <= 0)
                    RecordPreDeathLocked($"[{_virtualMs}ms] TEMP_MINION_EXPIRED skill={t.SkillId}#{t.UnitId}");
                _tempMinions.RemoveAt(i);
            }
        }

        // 3. Independent owned minion movement & attacks (ONLY when OwnerVerified && Enabled && Unlocked && Alive)
        bool hasEngageableEnemy = false;
        if (_minionCfg.OwnerVerified)
        {
            var dmgMult = _offeringBuffUntilMs > _virtualMs ? 1.35f : 1.0f;

            foreach (var g in _persistentGroups)
            {
                if (!g.Spec.Unlocked || !g.Spec.Enabled) continue;
                foreach (var u in g.Units)
                {
                    if (!u.IsAlive) { u.Engaged = false; continue; }
                    var target = FindNearestMinionTargetLocked(u.X, u.Y);
                    if (target is null)
                    {
                        u.Engaged = false;
                        MoveMinionTowardLocked(u, _px + u.OffsetX, _py + u.OffsetY, 22f * dtSec);
                        continue;
                    }
                    hasEngageableEnemy = true;
                    StepSingleMinionAttackLocked(u, target, g.Spec.AttackRange, g.Spec.AttackIntervalMs,
                        (int)MathF.Round(g.Spec.DamagePerHit * dmgMult), g.Spec.SkillId, g.Spec.Element, dtMs, dtSec);
                }
            }

            foreach (var t in _tempMinions)
            {
                if (!t.IsAlive || t.RemainingDurationMs <= 0) { t.Engaged = false; continue; }
                var target = FindNearestMinionTargetLocked(t.X, t.Y);
                if (target is null)
                {
                    t.Engaged = false;
                    MoveMinionTowardLocked(t, _px, _py, 24f * dtSec);
                    continue;
                }
                hasEngageableEnemy = true;
                var tElem = t.SkillId.Contains("raging", StringComparison.OrdinalIgnoreCase) ? "Fire" : "Physical";
                StepSingleMinionAttackLocked(t, target, t.AttackRange, t.AttackIntervalMs,
                    (int)MathF.Round(t.DamagePerHit * dmgMult), t.SkillId, tElem, dtMs, dtSec);
            }

            // 4. Enemy cleave attacks that can kill player minions (minion death != player death!)
            if (_minionCfg.EnemyMinionCleaveDamage > 0 && hasEngageableEnemy)
            {
                _minionCleaveAccumMs += dtMs;
                var cleaveInterval = Math.Max(200, _minionCfg.EnemyMinionCleaveIntervalMs);
                if (_minionCleaveAccumMs >= cleaveInterval)
                {
                    _minionCleaveAccumMs -= cleaveInterval;
                    ApplyEnemyCleaveToMinionsLocked(_minionCfg.EnemyMinionCleaveDamage);
                }
            }
        }
        else
        {
            hasEngageableEnemy = _enemies.Any(e => IsEnemyTargetableAndPresentLocked(e));
        }

        // 5. Lethal ambient/ranged enemy pressure against player (ZERO HP floor, ZERO immunity!)
        var pressureDps = _minionCfg.EnemyDamageToPlayerPerSec > 0f
            ? _minionCfg.EnemyDamageToPlayerPerSec
            : (_minionCfg.LethalPlayerPressure ? 28f : 0f);
        if (pressureDps > 0f && !_playerDied)
        {
            bool enemyPressuring = _enemies.Any(e => IsEnemyTargetableAndPresentLocked(e)
                && MathF.Sqrt((e.X - _px) * (e.X - _px) + (e.Y - _py) * (e.Y - _py)) <= 65f);
            if (enemyPressuring)
            {
                _playerPressureAccum += pressureDps * dtSec;
                if (_playerPressureAccum >= 1f)
                {
                    var dmg = (int)MathF.Floor(_playerPressureAccum);
                    _playerPressureAccum -= dmg;
                    ApplyLethalDamageLocked(dmg, $"enemy_pressure@{_virtualMs}ms");
                }
            }
        }
    }

    private bool IsEnemyTargetableAndPresentLocked(EnemyRuntime e)
    {
        if (!e.IsAlive || !e.IsTargetable) return false;
        if (e.Spec.TempMissingStartMs >= 0 && _virtualMs >= e.Spec.TempMissingStartMs && _virtualMs <= e.Spec.TempMissingEndMs)
            return false;
        return true;
    }

    private EnemyRuntime? FindNearestMinionTargetLocked(float mx, float my)
    {
        EnemyRuntime? best = null;
        float bestD2 = float.MaxValue;
        for (int i = 0; i < _enemies.Count; i++)
        {
            var e = _enemies[i];
            if (!IsEnemyTargetableAndPresentLocked(e)) continue;
            var d2 = (e.X - mx) * (e.X - mx) + (e.Y - my) * (e.Y - my);
            if (d2 < bestD2)
            {
                bestD2 = d2;
                best = e;
            }
        }
        return best;
    }

    private void MoveMinionTowardLocked(IMinionPos u, float tx, float ty, float maxStep)
    {
        var dx = tx - u.X;
        var dy = ty - u.Y;
        var dist = MathF.Sqrt(dx * dx + dy * dy);
        if (dist < 0.2f || maxStep <= 0f) return;
        var step = MathF.Min(dist, maxStep);
        var nx = u.X + (dx / dist) * step;
        var ny = u.Y + (dy / dist) * step;
        if (IsWalkable(nx, ny)) { u.X = nx; u.Y = ny; }
    }

    private void StepSingleMinionAttackLocked(
        IMinionCombatUnit u, EnemyRuntime target, float range, int intervalMs, int damage, string skillId, string element, int dtMs, float dtSec)
    {
        var dx = target.X - u.X;
        var dy = target.Y - u.Y;
        var dist = MathF.Sqrt(dx * dx + dy * dy);
        if (dist > range)
        {
            MoveMinionTowardLocked(u, target.X, target.Y, 22f * dtSec);
            dist = MathF.Sqrt((target.X - u.X) * (target.X - u.X) + (target.Y - u.Y) * (target.Y - u.Y));
        }

        if (dist <= range)
        {
            u.Engaged = true;
            u.AttackAccumMs += dtMs;
            var safeInterval = Math.Max(100, intervalMs);
            if (u.AttackAccumMs >= safeInterval)
            {
                u.AttackAccumMs -= safeInterval;
                bool wasAlive = target.IsAlive;
                var dealt = ApplyDamageToEnemyLocked(target, damage, element);
                _minionDamageDealt += dealt;
                _minionAttackCount++;
                u.LastAttackAtMs = _virtualMs;
                if (!_firstEffectiveDamageMs.HasValue && dealt > 0)
                    _firstEffectiveDamageMs = _virtualMs;
                if (wasAlive && !target.IsAlive)
                {
                    RecordPreDeathLocked($"[{_virtualMs}ms] MINION_KILL skill={skillId} target={target.Spec.Id}");
                }
            }
        }
        else
        {
            u.Engaged = false;
        }
    }

    private void ApplyEnemyCleaveToMinionsLocked(int dmg)
    {
        if (dmg <= 0) return;
        // Prefer hitting an alive persistent minion closest to an alive targetable enemy, else temporary minion
        MinionUnitRuntime? targetPersistent = null;
        MinionGroupRuntime? targetGroup = null;
        float bestD2 = float.MaxValue;
        var leadEnemy = _enemies.FirstOrDefault(e => IsEnemyTargetableAndPresentLocked(e));
        float ex = leadEnemy?.X ?? _px;
        float ey = leadEnemy?.Y ?? _py;

        foreach (var g in _persistentGroups)
        {
            if (!g.Spec.Unlocked || !g.Spec.Enabled) continue;
            foreach (var u in g.Units)
            {
                if (!u.IsAlive) continue;
                var d2 = (u.X - ex) * (u.X - ex) + (u.Y - ey) * (u.Y - ey);
                if (d2 < bestD2)
                {
                    bestD2 = d2;
                    targetPersistent = u;
                    targetGroup = g;
                }
            }
        }

        if (targetPersistent is not null && targetGroup is not null)
        {
            targetPersistent.HpCur = Math.Max(0, targetPersistent.HpCur - dmg);
            if (!targetPersistent.IsAlive)
            {
                _minionDeaths++;
                targetPersistent.ReviveRemainingMs = Math.Max(0, targetGroup.Spec.ReviveMs);
                targetPersistent.Engaged = false;
                RecordPreDeathLocked($"[{_virtualMs}ms] MINION_DIED skill={targetGroup.Spec.SkillId}#{targetPersistent.UnitId} reviveMs={targetPersistent.ReviveRemainingMs}");
            }
            return;
        }

        var temp = _tempMinions.FirstOrDefault(t => t.IsAlive && t.RemainingDurationMs > 0);
        if (temp is not null)
        {
            temp.HpCur = Math.Max(0, temp.HpCur - dmg);
            if (!temp.IsAlive)
            {
                _minionDeaths++;
                temp.Engaged = false;
                RecordPreDeathLocked($"[{_virtualMs}ms] TEMP_MINION_DIED skill={temp.SkillId}#{temp.UnitId}");
            }
        }
    }

    private void ApplyHazardDamageToMinionsLocked(float hx, float hy, float radius, int dmg)
    {
        if (dmg <= 0) return;
        foreach (var g in _persistentGroups)
        {
            if (!g.Spec.Unlocked || !g.Spec.Enabled) continue;
            foreach (var u in g.Units)
            {
                if (!u.IsAlive) continue;
                var d = MathF.Sqrt((u.X - hx) * (u.X - hx) + (u.Y - hy) * (u.Y - hy));
                if (d <= radius)
                {
                    u.HpCur = Math.Max(0, u.HpCur - dmg);
                    if (!u.IsAlive)
                    {
                        _minionDeaths++;
                        u.ReviveRemainingMs = Math.Max(0, g.Spec.ReviveMs);
                        u.Engaged = false;
                        RecordPreDeathLocked($"[{_virtualMs}ms] MINION_HAZARD_DIED skill={g.Spec.SkillId}#{u.UnitId} reviveMs={u.ReviveRemainingMs}");
                    }
                }
            }
        }
        foreach (var t in _tempMinions)
        {
            if (!t.IsAlive || t.RemainingDurationMs <= 0) continue;
            var d = MathF.Sqrt((t.X - hx) * (t.X - hx) + (t.Y - hy) * (t.Y - hy));
            if (d <= radius)
            {
                t.HpCur = Math.Max(0, t.HpCur - dmg);
                if (!t.IsAlive)
                {
                    _minionDeaths++;
                    t.Engaged = false;
                }
            }
        }
    }

    private bool HasMinionsActivelyAttackingLocked()
    {
        if (!_enemies.Any(e => IsEnemyTargetableAndPresentLocked(e))) return false;
        foreach (var g in _persistentGroups)
        {
            if (!g.Spec.Unlocked || !g.Spec.Enabled) continue;
            foreach (var u in g.Units)
            {
                if (u.IsAlive && (u.Engaged || (u.LastAttackAtMs >= 0 && (_virtualMs - u.LastAttackAtMs) <= Math.Max(1500, g.Spec.AttackIntervalMs + 250))))
                    return true;
            }
        }
        foreach (var t in _tempMinions)
        {
            if (t.IsAlive && t.RemainingDurationMs > 0 && (t.Engaged || (t.LastAttackAtMs >= 0 && (_virtualMs - t.LastAttackAtMs) <= Math.Max(1500, t.AttackIntervalMs + 250))))
                return true;
        }
        return false;
    }

    private int CountAlivePersistentMinionsLocked()
    {
        int count = 0;
        foreach (var g in _persistentGroups)
        {
            if (!g.Spec.Unlocked || !g.Spec.Enabled) continue;
            foreach (var u in g.Units)
                if (u.IsAlive) count++;
        }
        return count;
    }

    private int GetPlannedPersistentCapLocked()
    {
        int cap = 0;
        foreach (var g in _persistentGroups)
            if (g.Spec.Unlocked && g.Spec.Enabled)
                cap += Math.Max(0, g.Spec.Count);
        return cap;
    }

    private int CountAliveOwnedMinionsLocked()
        => CountAlivePersistentMinionsLocked() + _tempMinions.Count(t => t.IsAlive && t.RemainingDurationMs > 0);

    private void ExecuteOfferingSacrificeLocked()
    {
        _offeringBuffUntilMs = _virtualMs + 5000;
        var temp = _tempMinions.FirstOrDefault(t => t.IsAlive && t.RemainingDurationMs > 0);
        if (temp is not null)
        {
            temp.HpCur = 0;
            _minionDeaths++;
            _tempMinions.Remove(temp);
            RecordPreDeathLocked($"[{_virtualMs}ms] OFFERING_SACRIFICE temp={temp.SkillId}#{temp.UnitId}");
            return;
        }
        foreach (var g in _persistentGroups)
        {
            if (!g.Spec.Unlocked || !g.Spec.Enabled) continue;
            var alive = g.Units.FirstOrDefault(u => u.IsAlive);
            if (alive is not null)
            {
                alive.HpCur = 0;
                alive.Engaged = false;
                alive.ReviveRemainingMs = Math.Max(0, g.Spec.ReviveMs);
                _minionDeaths++;
                RecordPreDeathLocked($"[{_virtualMs}ms] OFFERING_SACRIFICE persistent={g.Spec.SkillId}#{alive.UnitId}");
                return;
            }
        }
    }

    private void TrySpawnTemporaryMinionsOnCastLocked(string skillName)
    {
        var norm = NormalizeSkillToken(skillName);
        if (norm.Contains("unearth", StringComparison.Ordinal))
        {
            int curBones = _tempMinions.Count(t => t.IsAlive && t.SkillId.Equals("bone_construct", StringComparison.OrdinalIgnoreCase));
            int toSpawn = 0;
            if (_corpsesNearby > 0)
            {
                _corpsesNearby--;
                toSpawn = Math.Min(2, Math.Max(0, _minionCfg.BoneConstructMaxCap - curBones));
            }
            else if (_minionCfg.UnearthSpawnsWithoutCorpse)
            {
                toSpawn = Math.Min(1, Math.Max(0, _minionCfg.BoneConstructMaxCap - curBones));
            }
            for (int i = 0; i < toSpawn; i++)
            {
                _tempMinions.Add(new TempMinionRuntime(
                    ++_minionUnitSeq, "bone_construct", "Bone Construct", "骸骨构造体",
                    _px + 3f + i * 1.5f, _py, 60, _minionCfg.BoneConstructDamage,
                    _minionCfg.BoneConstructAttackIntervalMs, 22f, _minionCfg.BoneConstructDurationMs));
            }
        }
        else if (norm.Contains("flamewall", StringComparison.Ordinal))
        {
            bool srsActive = _minionCfg.RagingSpiritsActive || _persistentGroups.Any(g =>
                g.Spec.Unlocked && g.Spec.Enabled && NormalizeSkillToken(g.Spec.SkillId).Contains("ragingspirit", StringComparison.Ordinal));
            if (srsActive)
            {
                int curSrs = _tempMinions.Count(t => t.IsAlive && t.SkillId.Equals("raging_spirit", StringComparison.OrdinalIgnoreCase));
                int toSpawn = Math.Min(2, Math.Max(0, _minionCfg.RagingSpiritMaxCap - curSrs));
                for (int i = 0; i < toSpawn; i++)
                {
                    _tempMinions.Add(new TempMinionRuntime(
                        ++_minionUnitSeq, "raging_spirit", "Raging Spirit", "狂怒灵",
                        _px + 2f + i * 1.5f, _py, 45, _minionCfg.RagingSpiritDamage,
                        _minionCfg.RagingSpiritAttackIntervalMs, 24f, _minionCfg.RagingSpiritDurationMs));
                }
            }
        }
    }

    private void SpreadContagionDotLocked(EnemyRuntime source)
    {
        for (int i = 0; i < _enemies.Count; i++)
        {
            var other = _enemies[i];
            if (ReferenceEquals(other, source) || !IsEnemyTargetableAndPresentLocked(other)) continue;
            var d = MathF.Sqrt((other.X - source.X) * (other.X - source.X) + (other.Y - source.Y) * (other.Y - source.Y));
            if (d <= 16f)
            {
                other.ContagionUntilMs = _virtualMs + 5000;
                other.EssenceDrainUntilMs = _virtualMs + 5000;
                bool wasAlive = other.IsAlive;
                other.HpCur = Math.Max(0, other.HpCur - 15);
                _playerDirectDamageDealt += 15;
                if (wasAlive && !other.IsAlive)
                {
                    _corpsesNearby++;
                    if (_recordReplay)
                    {
                        var sm = ExtractShortMeta(other.CurrentMetadata);
                        RecordReplayEventLocked("kill", other.Spec.IsBoss ? $"击杀首领: {sm}" : $"击杀召唤物: {sm}", other.X, other.Y);
                    }
                }
            }
        }
    }

    private string ResolveEffectiveSkillNameLocked(string key)
    {
        var activeBar = _skillBarOverride ?? _cfg.SkillBar;
        if (activeBar is not null && activeBar.TryGetValue(key, out var explicitSlot))
            return explicitSlot.Name;
        if (GetDeclaredSkillBar()?.TryGetValue(key, out var declaredSlot) == true)
            return declaredSlot.Name;
        return ResolveScenarioSlotLocked(key).Name;
    }

    private bool TryResolveGroundWitchComboLocked(
        int actionId, int decisionActionId, string key, int sx, int sy, float aimGx, float aimGy,
        uint? intendedId, SimSkillDelivery delivery, string initiator)
    {
        var slotName = ResolveEffectiveSkillNameLocked(key);
        _comboAnchors.RemoveAll(a => a.Consumed || a.ExpiresAtMs <= _virtualMs || a.RemainingChains <= 0);

        if (IsGasArrowSkill(slotName))
        {
            var nearSpear = _comboAnchors.FirstOrDefault(a => a.Group == "witch_explosive_spear" && !a.Consumed
                && MathF.Sqrt((a.X - aimGx) * (a.X - aimGx) + (a.Y - aimGy) * (a.Y - aimGy)) <= 10f);
            if (nearSpear is not null)
            {
                nearSpear.Consumed = true;
                return TriggerGasSpearDetonationAreaLocked(actionId, decisionActionId, key, sx, sy, aimGx, aimGy, intendedId, delivery, initiator);
            }
            _synergySetupCasts++;
            _comboAnchors.Add(new PhysicalComboAnchor("witch_gas_cloud", aimGx, aimGy, _virtualMs + 5000, remainingChains: 1));
            return false;
        }

        if (IsExplosiveSpearSkill(slotName) || IsFlameWallSkill(slotName))
        {
            var nearGas = _comboAnchors.FirstOrDefault(a => a.Group == "witch_gas_cloud" && !a.Consumed
                && MathF.Sqrt((a.X - aimGx) * (a.X - aimGx) + (a.Y - aimGy) * (a.Y - aimGy)) <= 10f);
            if (nearGas is not null)
            {
                nearGas.Consumed = true;
                return TriggerGasSpearDetonationAreaLocked(actionId, decisionActionId, key, sx, sy, aimGx, aimGy, intendedId, delivery, initiator);
            }
            if (IsExplosiveSpearSkill(slotName))
            {
                _synergySetupCasts++;
                _comboAnchors.Add(new PhysicalComboAnchor("witch_explosive_spear", aimGx, aimGy, _virtualMs + 3000, remainingChains: 1));
            }
            return false;
        }

        return false;
    }

    private bool TriggerGasSpearDetonationAreaLocked(
        int actionId, int decisionActionId, string key, int sx, int sy, float aimGx, float aimGy,
        uint? intendedId, SimSkillDelivery delivery, string initiator)
    {
        EnemyRuntime? victim = null;
        double bestErr = double.MaxValue;
        for (int i = 0; i < _enemies.Count; i++)
        {
            var e = _enemies[i];
            if (!IsEnemyTargetableAndPresentLocked(e)) continue;
            var d = Math.Sqrt((e.X - aimGx) * (e.X - aimGx) + (e.Y - aimGy) * (e.Y - aimGy));
            if (d <= 10.0 && d < bestErr) { victim = e; bestErr = d; }
        }
        if (victim is null) return false;

        _synergyOpportunities++;
        _synergyTriggersConfirmed++;
        bool wasAlive = victim.IsAlive;
        victim.HpCur = Math.Max(0, victim.HpCur - 65);
        _comboBonusDamage += 65;
        _playerDirectDamageDealt += 65;
        if (wasAlive && !victim.IsAlive)
        {
            _corpsesNearby++;
            if (_recordReplay)
            {
                var sm = ExtractShortMeta(victim.CurrentMetadata);
                RecordReplayEventLocked("kill", victim.Spec.IsBoss ? $"击杀首领: {sm}" : $"击杀召唤物: {sm}", victim.X, victim.Y);
            }
        }
        if (!_firstEffectiveDamageMs.HasValue) _firstEffectiveDamageMs = _virtualMs;
        var outcome = intendedId.HasValue && victim.Spec.Id != intendedId.Value
            ? StrictAttackOutcome.WrongTarget
            : StrictAttackOutcome.HitDamaged;
        _attackTraces.Add(new StrictAttackTrace(
            actionId, _virtualMs, key, sx, sy, aimGx, aimGy, new NumVec2(_px, _py),
            victim.Spec.Id, outcome, 65, bestErr, intendedId, decisionActionId, delivery, initiator, "hit+gas_spear_detonation(+65)"));
        return true;
    }

    internal static string NormalizeSkillToken(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var chars = new char[raw.Length];
        int n = 0;
        for (int i = 0; i < raw.Length; i++)
        {
            var c = raw[i];
            if (char.IsLetterOrDigit(c)) chars[n++] = char.ToLowerInvariant(c);
        }
        return new string(chars, 0, n);
    }

    internal static bool IsOfferingSlot(SimSkillSlot slot)
    {
        if (slot.SkillCategory.Equals("Offering", StringComparison.OrdinalIgnoreCase)) return true;
        var norm = NormalizeSkillToken(slot.Name);
        return norm.Contains("painoffering", StringComparison.Ordinal) || norm.Contains("offering", StringComparison.Ordinal);
    }

    internal static bool IsPersistentSummonSlot(SimSkillSlot slot)
    {
        if (slot.SkillCategory.Equals("PersistentSummon", StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.IsNullOrEmpty(slot.SkillCategory)) return false;
        var norm = NormalizeSkillToken(slot.Name);
        if (norm.Contains("gasarrow", StringComparison.Ordinal) || norm.Contains("command", StringComparison.Ordinal)) return false;
        return norm.Contains("persistentsummon", StringComparison.Ordinal)
            || norm.Contains("raiseskeleton", StringComparison.Ordinal)
            || norm.Contains("skeletalwarrior", StringComparison.Ordinal)
            || norm.Contains("skeletalarsonist", StringComparison.Ordinal)
            || norm.Contains("skeletalcleric", StringComparison.Ordinal)
            || norm.Contains("summonskeleton", StringComparison.Ordinal);
    }

    internal static bool IsContagionSkill(string name) => NormalizeSkillToken(name).Contains("contagion", StringComparison.Ordinal);
    internal static bool IsEssenceDrainSkill(string name) => NormalizeSkillToken(name).Contains("essencedrain", StringComparison.Ordinal);
    internal static bool IsExplosiveSpearSkill(string name) => NormalizeSkillToken(name).Contains("explosivespear", StringComparison.Ordinal);
    internal static bool IsFlameWallSkill(string name) => NormalizeSkillToken(name).Contains("flamewall", StringComparison.Ordinal);
    internal static bool IsGasArrowSkill(string name)
    {
        var norm = NormalizeSkillToken(name);
        return norm.Contains("gasarrow", StringComparison.Ordinal)
            || norm.Contains("skeletalsniper", StringComparison.Ordinal)
            || norm.Contains("snipercommand", StringComparison.Ordinal);
    }

    private interface IMinionPos
    {
        float X { get; set; }
        float Y { get; set; }
    }

    private interface IMinionCombatUnit : IMinionPos
    {
        int AttackAccumMs { get; set; }
        long LastAttackAtMs { get; set; }
        bool Engaged { get; set; }
    }

    private sealed class MinionGroupRuntime(SimMinionSpec spec)
    {
        public SimMinionSpec Spec { get; set; } = spec;
        public List<MinionUnitRuntime> Units { get; } = new();
    }

    private sealed class MinionUnitRuntime(int unitId, SimMinionSpec spec, float x, float y, float offsetX, float offsetY) : IMinionCombatUnit
    {
        public int UnitId { get; } = unitId;
        public float X { get; set; } = x;
        public float Y { get; set; } = y;
        public float OffsetX { get; } = offsetX;
        public float OffsetY { get; } = offsetY;
        public int HpCur { get; set; } = Math.Max(1, spec.HpMax);
        public bool IsAlive => HpCur > 0;
        public int ReviveRemainingMs { get; set; }
        public int AttackAccumMs { get; set; }
        public long LastAttackAtMs { get; set; } = -10_000;
        public bool Engaged { get; set; }
    }

    private sealed class TempMinionRuntime(
        int unitId, string skillId, string name, string nameZh,
        float x, float y, int hpMax, int damagePerHit, int attackIntervalMs, float attackRange, int durationMs) : IMinionCombatUnit
    {
        public int UnitId { get; } = unitId;
        public string SkillId { get; } = skillId;
        public string Name { get; } = name;
        public string NameZh { get; } = nameZh;
        public float X { get; set; } = x;
        public float Y { get; set; } = y;
        public int HpCur { get; set; } = Math.Max(1, hpMax);
        public bool IsAlive => HpCur > 0;
        public int DamagePerHit { get; } = damagePerHit;
        public int AttackIntervalMs { get; } = attackIntervalMs;
        public float AttackRange { get; } = attackRange;
        public int RemainingDurationMs { get; set; } = durationMs;
        public int AttackAccumMs { get; set; }
        public long LastAttackAtMs { get; set; } = -10_000;
        public bool Engaged { get; set; }
    }

    private static string ExtractShortMeta(string? meta)
    {
        if (string.IsNullOrEmpty(meta)) return "unknown";
        var slash = meta.LastIndexOf('/');
        var name = slash >= 0 ? meta[(slash + 1)..] : meta;
        var at = name.IndexOf('@');
        return at >= 0 ? name[..at] : name;
    }

    internal bool TryFindWalkableNearLocked(float x, float y, float maxRadius, out NumVec2 found)
    {
        if (IsWalkable(x, y))
        {
            found = new NumVec2(x, y);
            return true;
        }
        for (float r = 1.5f; r <= maxRadius; r += 1.5f)
        {
            for (int a = 0; a < 16; a++)
            {
                var ang = a * (MathF.PI * 2f / 16f);
                var nx = x + MathF.Cos(ang) * r;
                var ny = y + MathF.Sin(ang) * r;
                if (IsWalkable(nx, ny))
                {
                    found = new NumVec2(nx, ny);
                    return true;
                }
            }
        }
        found = new NumVec2(_px, _py);
        return false;
    }

    internal BossArenaEnemyView[] GetEnemiesLocked()
    {
        var arr = new BossArenaEnemyView[_enemies.Count];
        for (int i = 0; i < _enemies.Count; i++)
        {
            var e = _enemies[i];
            arr[i] = new BossArenaEnemyView(
                e.Spec.Id, e.CurrentMetadata, e.X, e.Y, e.HpCur, e.Spec.HpMax,
                e.Spec.IsBoss, e.IsAlive, e.IsTargetable,
                e.CurrentAction is { Phase: Poe2Live.ActorActionPhase.Startup or Poe2Live.ActorActionPhase.Active });
        }
        return arr;
    }

    internal BossArenaEnemyView? GetEnemyLocked(uint id)
    {
        for (int i = 0; i < _enemies.Count; i++)
        {
            var e = _enemies[i];
            if (e.Spec.Id != id) continue;
            return new BossArenaEnemyView(
                e.Spec.Id, e.CurrentMetadata, e.X, e.Y, e.HpCur, e.Spec.HpMax,
                e.Spec.IsBoss, e.IsAlive, e.IsTargetable,
                e.CurrentAction is { Phase: Poe2Live.ActorActionPhase.Startup or Poe2Live.ActorActionPhase.Active });
        }
        return null;
    }

    internal void EnqueueBossActionLocked(uint enemyId, StrictBossActionSpec action)
    {
        var e = _enemies.FirstOrDefault(x => x.Spec.Id == enemyId);
        if (e is null || !e.IsAlive) return;
        e.Actions.Add(new BossActionRuntime(action, ++_dynamicBossActionSeq));
    }

    internal void SpawnHazardLocked(StrictHazardSpec hazard) => _hazards.Add(new HazardRuntime(hazard));

    internal void SpawnHostileProjectileLocked(StrictHostileProjectileSpec proj) => _hostileProjectiles.Add(new HostileProjectileRuntime(proj));

    internal void SpawnEnemyLocked(StrictEnemySpec enemy) => _enemies.Add(new EnemyRuntime(enemy));

    internal void TeleportEnemyLocked(uint enemyId, float x, float y)
    {
        var e = _enemies.FirstOrDefault(x0 => x0.Spec.Id == enemyId);
        if (e is null || !e.IsAlive) return;
        if (TryFindWalkableNearLocked(x, y, 8f, out var pt))
        {
            e.X = pt.X;
            e.Y = pt.Y;
        }
    }

    internal void SetEnemyPhaseStateLocked(uint enemyId, string? newMetadata, int? healToHp, bool? isTargetable, float? moveSpeedMultiplier)
    {
        var e = _enemies.FirstOrDefault(x0 => x0.Spec.Id == enemyId);
        if (e is null) return;
        if (!string.IsNullOrWhiteSpace(newMetadata)) e.CurrentMetadata = newMetadata;
        if (healToHp.HasValue) e.HpCur = Math.Clamp(healToHp.Value, 1, e.Spec.HpMax);
        if (isTargetable.HasValue) e.IsTargetable = isTargetable.Value;
        if (moveSpeedMultiplier.HasValue) e.MoveSpeedMultiplier = MathF.Max(0f, moveSpeedMultiplier.Value);
    }

    internal void KillEnemySilentlyLocked(uint enemyId)
    {
        var e = _enemies.FirstOrDefault(x0 => x0.Spec.Id == enemyId);
        if (e is null) return;
        e.HpCur = 0;
        e.IsTargetable = false;
        e.CurrentAction = null;
    }

    internal void ApplyHookSkillDamageLocked(int rawDamage, string element, string skillId, float cullBelowHpPct, bool unavoidableByIframe)
    {
        if (!unavoidableByIframe && _virtualMs <= _dodgeIframeUntilMs) return;
        ApplyElementalDamageToPlayerLocked(rawDamage, element, $"boss_skill:{skillId}@{_virtualMs}ms", skillId, cullBelowHpPct);
    }

    internal void GrantLifeFlaskChargeLocked(int delta)
        => _lifeFlaskCharges = Math.Clamp(_lifeFlaskCharges + delta, 0, 8);

    internal void SetReplayPhaseLocked(int phaseIndex, string phaseName, float x, float y)
    {
        if (!_recordReplay) return;
        _bossReplayPhase = Math.Max(1, phaseIndex);
        RecordReplayEventLocked("phase", $"阶段 P{phaseIndex}: {phaseName}", x, y);
        CaptureReplayFrameLocked();
    }

    internal void SetReplayFogRingLocked(float centerX, float centerY, float radius)
    {
        if (!_recordReplay) return;
        _activeReplayFogRing = new SimReplayFogRing(Round2(centerX), Round2(centerY), Round2(radius));
    }

    internal void ClearReplayFogRingLocked()
    {
        if (!_recordReplay) return;
        _activeReplayFogRing = null;
    }

    internal void RecordReplayEventLocked(string kind, string text, float x, float y, int dmg = 0)
    {
        if (!_recordReplay || _pendingReplayEvents is null) return;
        _pendingReplayEvents.Add(new SimReplayEvent(kind, text, Round2(x), Round2(y), dmg));
        _replayMajorEventPending = true;
    }

    private static float Round2(float v) => float.IsFinite(v) ? MathF.Round(v, 2) : 0f;

    private void CaptureReplayFrameLocked()
    {
        if (!_recordReplay || _replayFrames is null || _pendingReplayEvents is null) return;

        var enemies = new List<SimReplayEnemy>(_enemies.Count);
        var hazards = new List<SimReplayHazard>(_hazards.Count + 4);

        for (int i = 0; i < _enemies.Count; i++)
        {
            var e = _enemies[i];
            if (!e.IsAlive && !e.Spec.IsBoss) continue;

            string actName = "";
            string actPhase = "";
            float actProg = 0f;
            if (e.CurrentAction is { } ca)
            {
                actName = ca.SkillName;
                actPhase = ca.Phase switch
                {
                    Poe2Live.ActorActionPhase.Startup => "Windup",
                    Poe2Live.ActorActionPhase.Active => "Active",
                    Poe2Live.ActorActionPhase.Recovery => "Recovery",
                    _ => "",
                };
                actProg = ca.Phase switch
                {
                    Poe2Live.ActorActionPhase.Startup => Math.Clamp(ca.ElapsedMs / MathF.Max(1f, ca.StartupMs), 0f, 1f),
                    Poe2Live.ActorActionPhase.Active => Math.Clamp((ca.ElapsedMs - ca.StartupMs) / MathF.Max(1f, ca.ActiveMs), 0f, 1f),
                    Poe2Live.ActorActionPhase.Recovery => Math.Clamp((ca.ElapsedMs - ca.StartupMs - ca.ActiveMs) / MathF.Max(1f, ca.RecoveryMs), 0f, 1f),
                    _ => 0f,
                };
            }

            enemies.Add(new SimReplayEnemy(
                Id: e.Spec.Id,
                ShortName: ExtractShortMeta(e.CurrentMetadata),
                X: Round2(e.X),
                Y: Round2(e.Y),
                Hp: e.HpCur,
                HpMax: e.Spec.HpMax,
                IsBoss: e.Spec.IsBoss,
                IsTargetable: e.IsTargetable,
                IsAlive: e.IsAlive,
                ActionName: actName,
                ActionPhase: actPhase,
                ActionProgress: Round2(actProg),
                Phase: e.Spec.IsBoss ? _bossReplayPhase : 1,
                Rotation: Round2(e.Rotation)));

            if (e.IsAlive && e.Actions.Count > 0)
            {
                for (int a = 0; a < e.Actions.Count; a++)
                {
                    var actRt = e.Actions[a];
                    if (!actRt.Started) continue;
                    var act = actRt.Spec;
                    var elapsed = (float)(_virtualMs - act.TriggerAtMs);
                    if (elapsed < 0f || elapsed >= act.StartupMs + act.ActiveMs) continue;

                    var shapeKind = ResolveBossActionShape(act.ShapeHint);
                    var shapeStr = shapeKind switch
                    {
                        HazardShapeKind.Cone => "Cone",
                        HazardShapeKind.Line => "Line",
                        _ => "Circle",
                    };
                    var hx = shapeKind == HazardShapeKind.Circle ? actRt.LockedDest.X : actRt.LockedOrigin.X;
                    var hy = shapeKind == HazardShapeKind.Circle ? actRt.LockedDest.Y : actRt.LockedOrigin.Y;
                    var hRadius = shapeKind == HazardShapeKind.Cone
                        ? (act.Range > 0.5f ? act.Range : 22f)
                        : (act.WidthOrRadius > 0.5f ? act.WidthOrRadius : 8f);
                    var hLen = act.Range > 0.5f ? act.Range : hRadius;
                    var halfAng = act.HalfAngleDeg > 0.5f ? act.HalfAngleDeg : 42f;
                    bool isDet = elapsed >= act.StartupMs;
                    float prog = isDet ? 1f : Math.Clamp(elapsed / MathF.Max(1f, act.StartupMs), 0f, 1f);

                    hazards.Add(new SimReplayHazard(
                        Id: (uint)(900_000 + actRt.SkillId),
                        ShortName: act.SkillName,
                        Shape: shapeStr,
                        X: Round2(hx),
                        Y: Round2(hy),
                        Radius: Round2(hRadius),
                        DirX: Round2(actRt.LockedDir.X),
                        DirY: Round2(actRt.LockedDir.Y),
                        Length: Round2(hLen),
                        HalfAngleDeg: Round2(halfAng),
                        ThreatWeight: e.Spec.IsBoss ? 4.2f : 2.6f,
                        Progress: Round2(prog),
                        Detonating: isDet,
                        Element: act.Element,
                        IsDegen: false));
                }
            }
        }

        for (int i = 0; i < _hazards.Count; i++)
        {
            var h = _hazards[i];
            if (!h.IsVisibleAt(_virtualMs)) continue;
            bool isDegen = h.Spec.TickIntervalMs > 0;
            var windupDur = MathF.Max(1f, h.Spec.DetonateAtMs - h.Spec.VisibleAtMs);
            float prog = Math.Clamp((_virtualMs - h.Spec.VisibleAtMs) / windupDur, 0f, 1f);
            bool detonating = isDegen
                ? (_virtualMs >= h.Spec.DetonateAtMs && h.DegenTickAccumMs < 110)
                : (_virtualMs >= h.Spec.DetonateAtMs && _virtualMs <= h.Spec.DetonateAtMs + 220);
            var hTag = !string.IsNullOrEmpty(h.Spec.SkillTag) ? h.Spec.SkillTag : ExtractShortMeta(h.Spec.Metadata);

            hazards.Add(new SimReplayHazard(
                Id: h.Spec.Id,
                ShortName: hTag,
                Shape: "Circle",
                X: Round2(h.X),
                Y: Round2(h.Y),
                Radius: Round2(h.Spec.Radius),
                DirX: 0f,
                DirY: 0f,
                Length: 0f,
                HalfAngleDeg: 0f,
                ThreatWeight: isDegen ? 2.5f : 4.0f,
                Progress: Round2(prog),
                Detonating: detonating,
                Element: h.Spec.Element,
                IsDegen: isDegen));
        }

        var projectiles = new List<SimReplayProjectile>(_hostileProjectiles.Count + _projectiles.Count + (_transientPlayerVisuals?.Count ?? 0));
        for (int i = 0; i < _hostileProjectiles.Count; i++)
        {
            var p = _hostileProjectiles[i];
            if (!p.Active) continue;
            projectiles.Add(new SimReplayProjectile(
                X: Round2(p.X),
                Y: Round2(p.Y),
                Vx: Round2(p.DirX * p.Spec.Speed),
                Vy: Round2(p.DirY * p.Spec.Speed),
                IsHostile: true,
                Radius: Round2(p.Spec.HitRadius),
                Element: p.Spec.Element,
                ShortName: !string.IsNullOrEmpty(p.Spec.SkillTag) ? p.Spec.SkillTag : ExtractShortMeta(p.Spec.Metadata)));
        }

        for (int i = 0; i < _projectiles.Count; i++)
        {
            var p = _projectiles[i];
            projectiles.Add(new SimReplayProjectile(
                X: Round2(p.CurX),
                Y: Round2(p.CurY),
                Vx: Round2(p.DirX * p.Speed),
                Vy: Round2(p.DirY * p.Speed),
                IsHostile: false,
                Radius: Round2(p.HitRadius),
                Element: p.Element,
                ShortName: p.Key));
        }

        if (_transientPlayerVisuals is { Count: > 0 })
        {
            projectiles.AddRange(_transientPlayerVisuals);
            _transientPlayerVisuals.Clear();
        }

        List<SimReplayMinion>? minions = null;
        if (_minionPhysicsActive && _minionCfg.OwnerVerified)
        {
            for (int gIdx = 0; gIdx < _persistentGroups.Count; gIdx++)
            {
                var g = _persistentGroups[gIdx];
                if (!g.Spec.Unlocked || !g.Spec.Enabled) continue;
                for (int uIdx = 0; uIdx < g.Units.Count; uIdx++)
                {
                    var u = g.Units[uIdx];
                    if (!u.IsAlive) continue;
                    minions ??= new List<SimReplayMinion>(8);
                    minions.Add(new SimReplayMinion(u.UnitId, g.Spec.NameZh, Round2(u.X), Round2(u.Y), u.HpCur, g.Spec.HpMax, false));
                }
            }
            for (int tIdx = 0; tIdx < _tempMinions.Count; tIdx++)
            {
                var t = _tempMinions[tIdx];
                if (!t.IsAlive || t.RemainingDurationMs <= 0) continue;
                minions ??= new List<SimReplayMinion>(8);
                minions.Add(new SimReplayMinion(t.UnitId, t.NameZh, Round2(t.X), Round2(t.Y), t.HpCur, 60, true));
            }
        }

        var moveTarget = _virtualMs <= _lastReplayMoveTargetUntilMs ? _lastReplayMoveTarget : null;
        List<SimReplayEvent> frameEvents;
        if (_replayFrames.Count > 0 && _replayFrames[^1].TMs == _virtualMs)
        {
            frameEvents = new List<SimReplayEvent>(_replayFrames[^1].Events.Count + _pendingReplayEvents.Count);
            frameEvents.AddRange(_replayFrames[^1].Events);
            frameEvents.AddRange(_pendingReplayEvents);
            _replayFrames.RemoveAt(_replayFrames.Count - 1);
        }
        else
        {
            frameEvents = _pendingReplayEvents.Count > 0 ? new List<SimReplayEvent>(_pendingReplayEvents) : new List<SimReplayEvent>(0);
        }
        _pendingReplayEvents.Clear();
        _replayMajorEventPending = false;
        _lastReplaySampleMs = _virtualMs;

        _replayFrames.Add(new SimReplayFrame(
            TMs: _virtualMs,
            Px: Round2(_px),
            Py: Round2(_py),
            Hp: _hpCur,
            HpMax: _playerHpMax,
            Es: _esCur,
            EsMax: _playerEsMax,
            Mana: _manaCur,
            ManaMax: _playerManaMax,
            DodgeIframe: _virtualMs <= _dodgeIframeUntilMs,
            ActionText: _lastReplayActionText,
            DecisionReason: _lastReplayDecisionReason,
            MoveTarget: moveTarget,
            Enemies: enemies,
            Hazards: hazards,
            Projectiles: projectiles,
            FogRing: _activeReplayFogRing,
            Events: frameEvents,
            Minions: minions));
    }

    internal long VirtualMsLocked => _virtualMs;
    internal NumVec2 PlayerPosLocked => new(_px, _py);
    internal int PlayerHpCurLocked => _hpCur;
    internal int PlayerHpMaxLocked => _playerHpMax;
    internal int PlayerEsCurLocked => _esCur;
    internal int PlayerEsMaxLocked => _playerEsMax;
    internal bool PlayerDeadLocked => _playerDied;
    internal bool InDodgeIframeLocked => _virtualMs <= _dodgeIframeUntilMs;
    internal int GridWidthLocked => _cfg.GridWidth;
    internal int GridHeightLocked => _cfg.GridHeight;
    internal bool IsWalkableLocked(float x, float y) => IsWalkable(x, y);

    private sealed class BossActionRuntime(StrictBossActionSpec spec, int skillId)
    {
        public StrictBossActionSpec Spec { get; } = spec;
        public int SkillId { get; } = skillId;
        public bool Started { get; set; }
        public bool ActiveLogged { get; set; }
        public bool IframeDodgeLogged { get; set; }
        public bool HitResolved { get; set; }
        public bool Leaped { get; set; }
        public NumVec2 LockedOrigin { get; set; }
        public NumVec2 LockedDir { get; set; }
        public float LockedAngle { get; set; } = float.NaN;
        public NumVec2 LockedDest { get; set; }
        public float ChargeTraveled { get; set; }
    }

    private sealed class HostileProjectileRuntime(StrictHostileProjectileSpec spec)
    {
        public StrictHostileProjectileSpec Spec { get; } = spec;
        public bool Spawned { get; set; }
        public bool Active { get; set; }
        public float X { get; set; } = spec.SpawnX;
        public float Y { get; set; } = spec.SpawnY;
        public float DirX { get; set; } = spec.FixedDirX;
        public float DirY { get; set; } = spec.FixedDirY;
        public float Traveled { get; set; }
    }

    private sealed class EnemyRuntime(StrictEnemySpec spec)
    {
        public StrictEnemySpec Spec { get; } = spec;
        public string CurrentMetadata { get; set; } = spec.Metadata;
        public float MoveSpeedMultiplier { get; set; } = 1f;
        public float X { get; set; } = spec.X;
        public float Y { get; set; } = spec.Y;
        public int HpCur { get; set; } = spec.HpMax;
        public bool IsAlive => HpCur > 0;
        public bool IsTargetable { get; set; } = !spec.StartsUntargetable;
        public bool HasWoken { get; set; } = !spec.StartsUntargetable;
        public int MeleeAccumMs { get; set; }
        public int ReverseAccumMs { get; set; }
        public float StrafeSign { get; set; } = 1f;
        public int FreezeBuildup { get; set; }
        public long FrozenUntilMs { get; set; }
        public bool TempMissingRecorded { get; set; }
        public long ContagionUntilMs { get; set; }
        public long EssenceDrainUntilMs { get; set; }
        public float Rotation { get; set; } = float.NaN;
        public Poe2Live.EntityActionState? CurrentAction { get; set; }
        public List<BossActionRuntime> Actions { get; } = spec.BossActions is { Count: > 0 } list
            ? list.Select((a, idx) => new BossActionRuntime(a, 1000 + idx)).ToList()
            : new List<BossActionRuntime>();
    }

    private sealed class PhysicalComboAnchor(string group, float x, float y, long expiresAtMs, int remainingChains)
    {
        public string Group { get; } = group;
        public float X { get; } = x;
        public float Y { get; } = y;
        public long ExpiresAtMs { get; } = expiresAtMs;
        public int RemainingChains { get; set; } = remainingChains;
        public bool Consumed { get; set; }
    }

    private sealed class HazardRuntime(StrictHazardSpec spec)
    {
        public StrictHazardSpec Spec { get; } = spec;
        public float X { get; set; } = spec.X;
        public float Y { get; set; } = spec.Y;
        public bool VisibleRecorded { get; set; }
        public bool Detonated { get; set; }
        public bool HitPlayer { get; set; }
        public bool KilledPlayer { get; set; }
        public int DegenTickAccumMs { get; set; }
        public long? FirstDodgeAtMs { get; set; }
        public float PlayerDistAtVisible { get; set; }
        public float PlayerDistAtDetonate { get; set; }
        public bool IsVisibleAt(long ms) => ms >= Spec.VisibleAtMs && ms < Spec.FadeAtMs;
    }

    private sealed class PendingProjectile(
        int actionId, int decisionActionId, string key, int aimSx, int aimSy, float aimGx, float aimGy,
        uint? intendedTargetId, SimSkillDelivery delivery, string initiator,
        float curX, float curY, float dirX, float dirY, float speed, float hitRadius, float maxRange, int damage, long arriveAtMs, string element = "Physical")
    {
        public int ActionId { get; } = actionId;
        public int DecisionActionId { get; } = decisionActionId;
        public string Key { get; } = key;
        public int AimSx { get; } = aimSx;
        public int AimSy { get; } = aimSy;
        public float AimGx { get; } = aimGx;
        public float AimGy { get; } = aimGy;
        public uint? IntendedTargetId { get; } = intendedTargetId;
        public SimSkillDelivery Delivery { get; } = delivery;
        public string Initiator { get; } = initiator;
        public float CurX { get; set; } = curX;
        public float CurY { get; set; } = curY;
        public float DirX { get; } = dirX;
        public float DirY { get; } = dirY;
        public float Speed { get; } = speed;
        public float HitRadius { get; } = hitRadius;
        public float MaxRange { get; } = maxRange;
        public int Damage { get; } = damage;
        public long ArriveAtMs { get; } = arriveAtMs;
        public string Element { get; } = element;
        public float Traveled { get; set; }
    }

    private sealed class VirtualClock(DateTime start, Action<int> advance) : IClock
    {
        private DateTime _now = start;
        public DateTime UtcNow => _now;
        public void Sleep(int ms, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            if (ms <= 0) return;
            _now = _now.AddMilliseconds(ms);
            advance(ms);
        }
    }

    private sealed class StrictSimInput(StrictCombatSimulator sim) : IScriptInput
    {
        public void KeyDown(ushort vk) { }
        public void KeyUp(ushort vk) { }
        public void Tap(ushort vk, int holdMs, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            sim.OnKeyTap(vk, holdMs);
            if (holdMs > 0) sim.AdvanceUnifiedHold(holdMs, ct);
        }
        public void MouseMove(int screenX, int screenY) => sim.OnMouseMove(screenX, screenY);
        public void MouseDown(MouseButton button) { }
        public void MouseUp(MouseButton button) { }
        public void MouseClick(int screenX, int screenY, MouseButton button, int holdMs, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            sim.OnMouseClick(screenX, screenY, button, holdMs);
            if (holdMs > 0) sim.AdvanceUnifiedHold(holdMs, ct);
        }
        public void ReleaseAll() { }
    }
}

/// <summary>
/// Locked physics bridge exposed to <see cref="IBossArenaPhysicsHook"/> during
/// <see cref="StrictCombatSimulator"/> fixed-step updates.
/// </summary>
public sealed class BossArenaSimContext
{
    private readonly StrictCombatSimulator _sim;

    internal BossArenaSimContext(StrictCombatSimulator sim) => _sim = sim;

    public long VirtualMs => _sim.VirtualMsLocked;
    public NumVec2 PlayerPos => _sim.PlayerPosLocked;
    public int PlayerHpCur => _sim.PlayerHpCurLocked;
    public int PlayerHpMax => _sim.PlayerHpMaxLocked;
    public int PlayerEsCur => _sim.PlayerEsCurLocked;
    public int PlayerEsMax => _sim.PlayerEsMaxLocked;
    public bool PlayerDead => _sim.PlayerDeadLocked;
    public bool InDodgeIframe => _sim.InDodgeIframeLocked;
    public int GridWidth => _sim.GridWidthLocked;
    public int GridHeight => _sim.GridHeightLocked;
    public bool IsWalkable(float x, float y) => _sim.IsWalkableLocked(x, y);
    public bool TryFindWalkableNear(float x, float y, float maxRadius, out NumVec2 found)
        => _sim.TryFindWalkableNearLocked(x, y, maxRadius, out found);
    public IReadOnlyList<BossArenaEnemyView> GetEnemies() => _sim.GetEnemiesLocked();
    public BossArenaEnemyView? GetEnemy(uint id) => _sim.GetEnemyLocked(id);
    public void EnqueueBossAction(uint enemyId, StrictBossActionSpec action) => _sim.EnqueueBossActionLocked(enemyId, action);
    public void SpawnHazard(StrictHazardSpec hazard) => _sim.SpawnHazardLocked(hazard);
    public void SpawnHostileProjectile(StrictHostileProjectileSpec proj) => _sim.SpawnHostileProjectileLocked(proj);
    public void SpawnEnemy(StrictEnemySpec enemy) => _sim.SpawnEnemyLocked(enemy);
    public void TeleportEnemy(uint enemyId, float x, float y) => _sim.TeleportEnemyLocked(enemyId, x, y);
    public void SetEnemyPhaseState(uint enemyId, string? newMetadata = null, int? healToHp = null, bool? isTargetable = null, float? moveSpeedMultiplier = null)
        => _sim.SetEnemyPhaseStateLocked(enemyId, newMetadata, healToHp, isTargetable, moveSpeedMultiplier);
    public void KillEnemySilently(uint enemyId) => _sim.KillEnemySilentlyLocked(enemyId);
    public void ApplySkillDamageToPlayer(int rawDamage, string element, string skillId, float cullBelowHpPct = 0f, bool unavoidableByIframe = false)
        => _sim.ApplyHookSkillDamageLocked(rawDamage, element, skillId, cullBelowHpPct, unavoidableByIframe);
    public void GrantLifeFlaskCharge(int delta = 1) => _sim.GrantLifeFlaskChargeLocked(delta);
    public void SetReplayPhase(int phaseIndex, string phaseName, float x, float y) => _sim.SetReplayPhaseLocked(phaseIndex, phaseName, x, y);
    public void SetReplayFogRing(float centerX, float centerY, float radius) => _sim.SetReplayFogRingLocked(centerX, centerY, radius);
    public void ClearReplayFogRing() => _sim.ClearReplayFogRingLocked();
    public void RecordReplayEvent(string kind, string text, float x, float y, int dmg = 0) => _sim.RecordReplayEventLocked(kind, text, x, y, dmg);
}
