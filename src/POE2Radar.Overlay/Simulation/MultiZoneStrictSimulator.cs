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

public sealed record MultiZoneEntitySpec(
    uint Id,
    Poe2Live.EntityCategory Category,
    string Metadata,
    float X,
    float Y,
    int HpMax = 0,
    bool IsBoss = false,
    Poe2Live.Rarity Rarity = Poe2Live.Rarity.NonMonster,
    bool IsTargetable = true,
    string? TargetZoneCode = null,
    float StrafeSpeed = 0f,
    float ChaseSpeed = 0f,
    int ContactDamage = 0,
    int ContactCooldownMs = 900,
    int PhaseInvulnStartZoneMs = -1,
    int PhaseInvulnEndZoneMs = -1,
    int TempMissingStartZoneMs = -1,
    int TempMissingEndZoneMs = -1,
    bool HasQuestMarker = false,
    string[]? DialogOptions = null);

public sealed record MultiZoneHazardSpec(
    uint Id,
    string Metadata,
    float X,
    float Y,
    float Radius,
    int VisibleAtZoneMs,
    int DetonateAtZoneMs,
    int FadeAtZoneMs,
    int Damage,
    bool TrackPlayerOnSpawn = false);

public sealed record MultiZoneLandmarkSpec(
    string Key,
    string Name,
    float X,
    float Y,
    int Priority = 10);

public sealed record MultiZoneSpec(
    string AreaCode,
    int AreaLevel,
    uint AreaHash,
    int GridWidth,
    int GridHeight,
    byte[] Walkable,
    float SpawnX,
    float SpawnY,
    IReadOnlyList<MultiZoneEntitySpec> Entities,
    IReadOnlyList<MultiZoneHazardSpec> Hazards,
    IReadOnlyList<MultiZoneLandmarkSpec> Landmarks);

public sealed record MultiZoneScenarioConfig(
    string Name,
    int Seed,
    string StartAreaCode,
    IReadOnlyList<MultiZoneSpec> Zones,
    int PlayerHpMax = 220,
    int PlayerManaMax = 160,
    bool UseProjectileFlight = true,
    float ProjectileSpeed = 68f,
    float HitRadius = 2.4f,
    int WindowX = 0,
    int WindowY = 0,
    int WindowWidth = 1920,
    int WindowHeight = 1080,
    IReadOnlyList<Poe2Live.QuestEntry>? InitialQuests = null,
    IReadOnlyDictionary<string, SimSkillSlot>? SkillBar = null,
    bool EnableComboPhysics = false,
    bool EnableMinionPhysics = false,
    MinionSimConfig? MinionConfig = null);

public sealed record MultiZoneStrictMetrics(
    string ScenarioName,
    int Seed,
    string FinalAreaCode,
    long ElapsedVirtualMs,
    int FirstDeaths,
    long? FirstDeathMs,
    string FirstFatalEvent,
    int TotalAttackAttempts,
    int HitsDamaged,
    int HitsImmune,
    int Misses,
    int WrongTargetHits,
    int AvoidableHazardsHit,
    int AvoidableHazardsDodged,
    int AvoidableHazardsTotal,
    IReadOnlyList<string> ZonesVisited,
    IReadOnlyList<string> KilledEntityIdentities,
    IReadOnlyList<string> InteractedNpcs,
    IReadOnlyList<string> KeyEvents,
    int PlayerDirectDamageDealt = 0,
    int MinionDamageDealt = 0,
    int MinionAttackCount = 0,
    int MinionDeaths = 0,
    int MinionDowntimeMs = 0,
    int InvalidSkillDispatches = 0,
    int DuplicatePersistentSummonCasts = 0,
    int TargetTemporarilyMissingEvents = 0,
    int SynergySetupCasts = 0,
    int SynergyOpportunities = 0,
    int SynergyTriggersConfirmed = 0,
    int ComboBonusDamage = 0);

/// <summary>
/// Deterministic, lethal, strict-aim multi-zone simulator sharing the exact physics rules
/// of <see cref="StrictCombatSimulator"/> (no HP floor, no nearest-enemy auto-hit, swept
/// linear projectiles, unified VirtualClock, ISkillBarProvider, phase invulnerability,
/// temporary snapshot absence, lethal zone-relative hazards, transitions, and NPC dialogs).
/// </summary>
public sealed class MultiZoneStrictSimulator : IScriptRuntime, ISimActionIntentSink, ISkillBarProvider
{
    private static readonly DateTime SimEpochUtc = new(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);
    private const int FixedTickMs = 25;
    private const float WalkSpeedCellsPerSec = 26f;
    private const float MeleeContactRange = 7.5f;

    private readonly object _lock = new();
    private readonly MultiZoneScenarioConfig _cfg;
    private readonly SimVirtualClock _clock;
    private readonly MultiZoneSimInput _input;
    private readonly Dictionary<string, ZoneRuntime> _zones = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<PendingProj> _projectiles = new();
    private readonly List<StrictAttackTrace> _attackTraces = new();
    private readonly Dictionary<string, long> _slotLastCastMs = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _zonesVisited = new();
    private readonly List<string> _killedIdentities = new();
    private readonly List<string> _interactedNpcs = new();
    private readonly List<string> _keyEvents = new();
    private readonly List<Poe2Live.QuestEntry> _quests = new();

    private ZoneRuntime _curZone;
    private float _px, _py;
    private int _hpCur, _manaCur;
    private long _virtualMs;
    private long _zoneEnteredAtMs;
    private long _lastDodgeMs = -10_000;
    private int _lastMouseX, _lastMouseY;
    private int _actionSeq;
    private bool _playerDied;
    private int _firstDeaths;
    private long? _firstDeathMs;
    private string _firstFatalEvent = "";
    private bool _autoRulesEnabled;
    private StrictActionIntent? _pendingIntent;
    private Poe2Live.NpcDialogInfo _npcDialog = Poe2Live.NpcDialogInfo.Closed;

    // Opt-in minion & Witch combat physics state (strictly inert when EnableMinionPhysics == false && MinionConfig == null)
    private readonly bool _minionPhysicsActive;
    private MinionSimConfig _minionCfg;
    private IReadOnlyDictionary<string, SimSkillSlot>? _skillBarOverride;
    private readonly List<MzMinionGroupRuntime> _persistentGroups = new();
    private readonly List<MzTempMinionRuntime> _tempMinions = new();
    private readonly List<MzComboAnchor> _comboAnchors = new();
    private int _playerHpMax;
    private int _playerManaMax;
    private int _playerLevelOverride;
    private int _minionUnitSeq;
    private int _corpsesNearby;
    private int _minionCleaveAccumMs;
    private float _playerPressureAccum;
    private long _offeringBuffUntilMs = -1;
    private int _lifeFlaskCharges = 6;
    private int _manaFlaskCharges = 6;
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
    private int _synergySetupCasts;
    private int _synergyOpportunities;
    private int _synergyTriggersConfirmed;
    private int _comboBonusDamage;

    public MultiZoneStrictSimulator(MultiZoneScenarioConfig cfg)
    {
        _cfg = cfg;
        _minionPhysicsActive = cfg.EnableMinionPhysics || cfg.MinionConfig is not null;
        _minionCfg = cfg.MinionConfig ?? new MinionSimConfig();
        _playerHpMax = cfg.PlayerHpMax;
        _playerManaMax = cfg.PlayerManaMax;
        _playerLevelOverride = _minionPhysicsActive ? _minionCfg.PlayerLevel : 0;
        _clock = new SimVirtualClock(SimEpochUtc, AdvanceVirtualMs);
        _input = new MultiZoneSimInput(this);
        foreach (var z in cfg.Zones)
            _zones[z.AreaCode] = new ZoneRuntime(z);

        _curZone = _zones[cfg.StartAreaCode];
        _px = _curZone.Spec.SpawnX;
        _py = _curZone.Spec.SpawnY;
        _hpCur = _playerHpMax;
        _manaCur = _playerManaMax;
        _lastMouseX = cfg.WindowX + cfg.WindowWidth / 2;
        _lastMouseY = cfg.WindowY + cfg.WindowHeight / 2;
        _zonesVisited.Add(_curZone.Spec.AreaCode);
        _keyEvents.Add($"ZONE:{_curZone.Spec.AreaCode}");

        if (cfg.InitialQuests is not null)
            _quests.AddRange(cfg.InitialQuests);

        if (_minionPhysicsActive)
        {
            _corpsesNearby = Math.Max(0, _minionCfg.InitialCorpsesNearby);
            InitializePersistentMinionsLocked(_minionCfg.PersistentMinions);
        }

        _curZone.Exploration.Update(_px, _py, new AreaIdentity(_curZone.Spec.AreaCode, _curZone.Spec.AreaHash));
    }

    public IClock Clock => _clock;
    public IScriptInput Input => _input;
    public bool AutoRulesEnabled { get => _autoRulesEnabled; set => _autoRulesEnabled = value; }
    public bool FocusGameWindow() => true;
    public void SetScriptPathHighlight(List<(int X, int Y)>? path, string? label) { }

    public void SetPendingIntent(StrictActionIntent intent) { lock (_lock) _pendingIntent = intent; }
    public void ClearPendingIntent() { lock (_lock) _pendingIntent = null; }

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
                    _keyEvents.Add($"WEAPON_SWAP_LOST_MINION:{g.Spec.SkillId}:{sourceItemId}");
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

    public StrictAttackTrace? GetAttackTraceForDecision(int decisionActionId)
    {
        if (decisionActionId <= 0) return null;
        lock (_lock)
        {
            for (int i = _attackTraces.Count - 1; i >= 0; i--)
                if (_attackTraces[i].DecisionActionId == decisionActionId)
                    return _attackTraces[i];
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

    public IReadOnlyDictionary<string, SimSkillSlot>? GetDeclaredSkillBar()
    {
        if (_skillBarOverride is not null)
            return _skillBarOverride;
        if (_cfg.SkillBar is not null)
            return _cfg.SkillBar;

        var delivery = _cfg.UseProjectileFlight ? SimSkillDelivery.LinearProjectile : SimSkillDelivery.InstantPoint;
        return new Dictionary<string, SimSkillSlot>(StringComparer.OrdinalIgnoreCase)
        {
            ["Q"] = new("LightningRod", 14, 2400, SimSkillDelivery.GroundAoE, 0f, 3.2f, 44f, 45),
            ["W"] = new("FrostBomb", 12, 4000, SimSkillDelivery.GroundAoE, 0f, 3.2f, 44f, 40),
            ["RMB"] = new("LightningArrow", 8, 0, delivery, _cfg.ProjectileSpeed, _cfg.HitRadius, 46f, 40),
            ["T"] = new("BowShot", 0, 0, delivery, _cfg.ProjectileSpeed, _cfg.HitRadius, 44f, 24),
            ["Space"] = new("DodgeRoll", 0, 900, SimSkillDelivery.InstantPoint, 0f, 0f, 10f, 0, IsMovementSkill: true),
        };
    }

    public IReadOnlyDictionary<string, SkillSlotDescriptor>? GetSkillBarDescriptors()
    {
        var raw = GetDeclaredSkillBar();
        if (raw is null) return null;
        var obs = SimEpochUtc.AddMilliseconds(_virtualMs);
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
                ObservedAtUtc: obs,
                IsEmpty: slot.IsEmpty,
                BlockedReason: slot.EmptyOrBlockedReason);
        }
        return map;
    }

    public void AdvanceTime(int ms) => _clock.Sleep(ms);

    public IReadOnlyList<string> GetKeyEvents()
    {
        lock (_lock) return _keyEvents.ToArray();
    }

    public MultiZoneStrictMetrics BuildMetrics()
    {
        lock (_lock)
        {
            var hazHit = 0;
            var hazDodged = 0;
            var hazTotal = 0;
            foreach (var z in _zones.Values)
            {
                foreach (var h in z.Hazards)
                {
                    if (h.VisibleRecorded) hazTotal++;
                    if (h.HitPlayer) hazHit++;
                    else if (h.Detonated) hazDodged++;
                }
            }

            return new MultiZoneStrictMetrics(
                ScenarioName: _cfg.Name,
                Seed: _cfg.Seed,
                FinalAreaCode: _curZone.Spec.AreaCode,
                ElapsedVirtualMs: _virtualMs,
                FirstDeaths: _firstDeaths,
                FirstDeathMs: _firstDeathMs,
                FirstFatalEvent: _firstFatalEvent,
                TotalAttackAttempts: _attackTraces.Count(a => a.Outcome != StrictAttackOutcome.NotCast),
                HitsDamaged: _attackTraces.Count(a => a.Outcome == StrictAttackOutcome.HitDamaged),
                HitsImmune: _attackTraces.Count(a => a.Outcome == StrictAttackOutcome.HitImmune),
                Misses: _attackTraces.Count(a => a.Outcome == StrictAttackOutcome.Missed),
                WrongTargetHits: _attackTraces.Count(a => a.Outcome == StrictAttackOutcome.WrongTarget),
                AvoidableHazardsHit: hazHit,
                AvoidableHazardsDodged: hazDodged,
                AvoidableHazardsTotal: hazTotal,
                ZonesVisited: _zonesVisited.ToArray(),
                KilledEntityIdentities: _killedIdentities.ToArray(),
                InteractedNpcs: _interactedNpcs.ToArray(),
                KeyEvents: _keyEvents.ToArray(),
                PlayerDirectDamageDealt: _playerDirectDamageDealt,
                MinionDamageDealt: _minionDamageDealt,
                MinionAttackCount: _minionAttackCount,
                MinionDeaths: _minionDeaths,
                MinionDowntimeMs: _minionDowntimeMs,
                InvalidSkillDispatches: _invalidSkillDispatches,
                DuplicatePersistentSummonCasts: _duplicatePersistentSummonCasts,
                TargetTemporarilyMissingEvents: _targetTemporarilyMissingEvents,
                SynergySetupCasts: _synergySetupCasts,
                SynergyOpportunities: _synergyOpportunities,
                SynergyTriggersConfirmed: _synergyTriggersConfirmed,
                ComboBonusDamage: _comboBonusDamage);
        }
    }

    public ScriptGameSnapshot GetSnapshot()
    {
        lock (_lock)
        {
            var zoneMs = _virtualMs - _zoneEnteredAtMs;
            var playerMeta = _minionPhysicsActive
                ? (!string.IsNullOrWhiteSpace(_minionCfg.PlayerMetadata) ? _minionCfg.PlayerMetadata : "Metadata/Characters/Int/IntFour")
                : "Metadata/Characters/Dex/DexFour";
            var playerName = _minionPhysicsActive
                ? (!string.IsNullOrWhiteSpace(_minionCfg.PlayerName) ? _minionCfg.PlayerName : (!string.IsNullOrWhiteSpace(_minionCfg.OwnerCharacterId) ? _minionCfg.OwnerCharacterId : "MultiZoneRunner"))
                : "MultiZoneRunner";
            var playerLevel = _playerLevelOverride > 0 ? _playerLevelOverride : Math.Max(4, _curZone.Spec.AreaLevel);

            var dots = new List<Poe2Live.EntityDot>(_curZone.Entities.Count + _curZone.Hazards.Count + 1)
            {
                new(1, 0x100, new NumVec2(_px, _py), ToWorld(_px, _py),
                    Poe2Live.EntityCategory.Player, playerMeta,
                    _hpCur, _playerHpMax, false, 1, Poe2Live.Rarity.NonMonster, false, false, true)
            };

            foreach (var e in _curZone.Entities)
            {
                if (e.Spec.TempMissingStartZoneMs >= 0
                    && e.IsAlive
                    && zoneMs >= e.Spec.TempMissingStartZoneMs
                    && zoneMs <= e.Spec.TempMissingEndZoneMs)
                    continue;

                dots.Add(new Poe2Live.EntityDot(
                    e.Spec.Id, (nint)(0x2000 + e.Spec.Id),
                    new NumVec2(e.X, e.Y), ToWorld(e.X, e.Y),
                    e.Spec.Category, e.Spec.Metadata,
                    e.HpCur, e.Spec.HpMax, e.Spec.IsBoss, 0, e.Spec.Rarity, false,
                    e.Spec.IsBoss, e.IsAlive && e.IsTargetable, e.Spec.HasQuestMarker));
            }

            foreach (var h in _curZone.Hazards)
            {
                if (zoneMs < h.Spec.VisibleAtZoneMs || zoneMs >= h.Spec.FadeAtZoneMs) continue;
                dots.Add(new Poe2Live.EntityDot(
                    h.Spec.Id, (nint)(0x8000 + h.Spec.Id),
                    new NumVec2(h.X, h.Y), ToWorld(h.X, h.Y),
                    Poe2Live.EntityCategory.Other, h.Spec.Metadata,
                    0, 0, false, 0, Poe2Live.Rarity.NonMonster, false,
                    false, false, false, false, Scale: Math.Max(0.5f, h.Spec.Radius / 10f)));
            }

            var lms = _curZone.Spec.Landmarks
                .Select(l => new Poe2Live.Landmark(l.Key, l.Name, new NumVec2(l.X, l.Y), l.Priority))
                .ToArray();

            var resurrect = _playerDied
                ? new Poe2Live.ResurrectDialogInfo(true, [new Poe2Live.UiNode(0x999, "在記錄點重生", 1100, 900, 360, 60, true, 3)], 2560, 1600)
                : Poe2Live.ResurrectDialogInfo.Closed;

            var minionSnap = _minionPhysicsActive && _minionCfg.EmitMinionSnapshot
                ? BuildMinionSnapshotLocked()
                : null;

            return new ScriptGameSnapshot(
                InGame: true,
                IsFocused: true,
                AreaCode: _curZone.Spec.AreaCode,
                AreaLevel: _curZone.Spec.AreaLevel,
                AreaHash: _curZone.Spec.AreaHash,
                MapVisible: false,
                PlayerGrid: new NumVec2(_px, _py),
                PlayerWorld: ToWorld(_px, _py),
                PlayerName: playerName,
                PlayerLevel: playerLevel,
                Vitals: new Poe2Live.Vitals(_hpCur, _playerHpMax, _manaCur, _playerManaMax, 0, 0),
                Entities: dots,
                Landmarks: lms,
                Terrain: _curZone.Terrain,
                ExploredCount: _curZone.Exploration.ExploredCount,
                IsCellExplored: _curZone.Exploration.IsExplored,
                CameraMatrix: BuildCameraMatrix(_px, _py),
                WindowX: _cfg.WindowX,
                WindowY: _cfg.WindowY,
                WindowWidth: _cfg.WindowWidth,
                WindowHeight: _cfg.WindowHeight,
                NpcDialog: _npcDialog,
                Quests: _quests.ToArray(),
                ResurrectDialog: resurrect,
                CapturedAtUtc: SimEpochUtc.AddMilliseconds(_virtualMs),
                Minions: minionSnap);
        }
    }

    private void AdvanceVirtualMs(int deltaMs)
    {
        if (deltaMs <= 0) return;
        lock (_lock)
        {
            int rem = deltaMs;
            while (rem > 0)
            {
                int step = Math.Min(FixedTickMs, rem);
                StepPhysicsLocked(step);
                rem -= step;
            }
        }
    }

    private void StepPhysicsLocked(int dtMs)
    {
        _virtualMs += dtMs;
        float dtSec = dtMs / 1000f;
        var zoneMs = _virtualMs - _zoneEnteredAtMs;

        if (!_playerDied)
            _manaCur = Math.Min(_playerManaMax, _manaCur + (int)MathF.Round(10f * dtSec));

        // Update enemies in current zone
        foreach (var e in _curZone.Entities)
        {
            if (e.Spec.Category != Poe2Live.EntityCategory.Monster || !e.IsAlive) continue;

            if (e.Spec.PhaseInvulnStartZoneMs >= 0)
            {
                var inPhase = zoneMs >= e.Spec.PhaseInvulnStartZoneMs && zoneMs <= e.Spec.PhaseInvulnEndZoneMs;
                if (inPhase && !e.PhaseInvulnRecorded)
                {
                    e.PhaseInvulnRecorded = true;
                    _keyEvents.Add($"BOSS_PHASE_INVULN:{_curZone.Spec.AreaCode}:{ShortName(e.Spec.Metadata)}#{e.Spec.Id}");
                }
                e.IsTargetable = !inPhase;
            }

            if (e.Spec.TempMissingStartZoneMs >= 0 && !e.TempMissingRecorded
                && zoneMs >= e.Spec.TempMissingStartZoneMs && zoneMs <= e.Spec.TempMissingEndZoneMs)
            {
                e.TempMissingRecorded = true;
                _targetTemporarilyMissingEvents++;
                _keyEvents.Add($"BOSS_TEMP_MISSING:{_curZone.Spec.AreaCode}:{ShortName(e.Spec.Metadata)}#{e.Spec.Id}");
            }

            if (MathF.Abs(e.Spec.StrafeSpeed) > 0.01f)
            {
                var ny = e.Y + e.Spec.StrafeSpeed * e.StrafeSign * dtSec;
                if (ny < e.Spec.Y - 12f || ny > e.Spec.Y + 12f || !IsWalkableLocked(e.X, ny))
                    e.StrafeSign = -e.StrafeSign;
                else
                    e.Y = ny;
            }

            if (e.Spec.ChaseSpeed > 0.01f && !_playerDied)
            {
                var dx = _px - e.X;
                var dy = _py - e.Y;
                var d = MathF.Sqrt(dx * dx + dy * dy);
                if (d > 4.5f && d <= 60f)
                {
                    var step = MathF.Min(e.Spec.ChaseSpeed * dtSec, d - 4.5f);
                    var nx = e.X + dx / d * step;
                    var ny = e.Y + dy / d * step;
                    if (IsWalkableLocked(nx, ny)) { e.X = nx; e.Y = ny; }
                }
            }

            if (e.Spec.ContactDamage > 0 && !_playerDied)
            {
                var d = MathF.Sqrt((_px - e.X) * (_px - e.X) + (_py - e.Y) * (_py - e.Y));
                if (d <= MeleeContactRange && _virtualMs - e.LastContactMs >= e.Spec.ContactCooldownMs)
                {
                    e.LastContactMs = _virtualMs;
                    ApplyLethalDamageLocked(e.Spec.ContactDamage, $"contact:{_curZone.Spec.AreaCode}:{ShortName(e.Spec.Metadata)}#{e.Spec.Id}");
                }
            }
        }

        StepProjectilesLocked(dtSec);

        // Zone-relative lethal hazards
        foreach (var h in _curZone.Hazards)
        {
            if (!h.VisibleRecorded && zoneMs >= h.Spec.VisibleAtZoneMs)
            {
                h.VisibleRecorded = true;
                if (h.Spec.TrackPlayerOnSpawn) { h.X = _px; h.Y = _py; }
            }
            if (!h.Detonated && zoneMs >= h.Spec.DetonateAtZoneMs)
            {
                h.Detonated = true;
                var d = MathF.Sqrt((_px - h.X) * (_px - h.X) + (_py - h.Y) * (_py - h.Y));
                if (d <= h.Spec.Radius)
                {
                    h.HitPlayer = true;
                    _keyEvents.Add($"HAZARD_HIT:{_curZone.Spec.AreaCode}#{h.Spec.Id}");
                    ApplyLethalDamageLocked(h.Spec.Damage, $"hazard:{_curZone.Spec.AreaCode}:{ShortName(h.Spec.Metadata)}#{h.Spec.Id}");
                }
                else
                {
                    _keyEvents.Add($"HAZARD_DODGED:{_curZone.Spec.AreaCode}#{h.Spec.Id}");
                }

                if (_minionPhysicsActive && _minionCfg.OwnerVerified && (_minionCfg.EnemyMinionCleaveDamage > 0 || h.Spec.Damage > 0))
                {
                    ApplyHazardDamageToMinionsLocked(h.X, h.Y, h.Spec.Radius, Math.Max(_minionCfg.EnemyMinionCleaveDamage, h.Spec.Damage));
                }
            }
        }

        if (_minionPhysicsActive && !_playerDied)
        {
            StepMinionsAndPressureLocked(dtMs, dtSec, zoneMs);
        }
    }

    private void StepProjectilesLocked(float dtSec)
    {
        for (int i = _projectiles.Count - 1; i >= 0; i--)
        {
            var p = _projectiles[i];
            if (!string.Equals(p.AreaCode, _curZone.Spec.AreaCode, StringComparison.OrdinalIgnoreCase))
            {
                _projectiles.RemoveAt(i);
                continue;
            }

            if (p.Delivery == SimSkillDelivery.GroundAoE)
            {
                if (_virtualMs < p.ArriveAtMs) continue;
                _projectiles.RemoveAt(i);
                ResolvePointHitLocked(p.ActionId, p.DecisionActionId, p.Key, p.SlotName, p.AimSx, p.AimSy, p.AimGx, p.AimGy, p.Damage, p.HitRadius > 0 ? p.HitRadius : 3.2f, p.IntendedTargetId, p.Delivery, p.Initiator);
                continue;
            }

            var step = p.Speed * dtSec;
            var prevX = p.CurX;
            var prevY = p.CurY;
            var nextX = prevX + p.DirX * step;
            var nextY = prevY + p.DirY * step;

            if (!IsSegmentWalkableLocked(prevX, prevY, nextX, nextY))
            {
                _projectiles.RemoveAt(i);
                _attackTraces.Add(new StrictAttackTrace(p.ActionId, _virtualMs, p.Key, p.AimSx, p.AimSy, p.AimGx, p.AimGy,
                    new NumVec2(_px, _py), null, StrictAttackOutcome.Missed, 0, 99.0, p.IntendedTargetId, p.DecisionActionId, p.Delivery, p.Initiator, "wall"));
                continue;
            }

            EntityRuntime? hit = null;
            float bestT = float.MaxValue;
            float bestDist = float.MaxValue;
            var projHitRadius = p.HitRadius > 0 ? p.HitRadius : _cfg.HitRadius;
            foreach (var e in _curZone.Entities)
            {
                if (e.Spec.Category != Poe2Live.EntityCategory.Monster || !e.IsAlive) continue;
                var (segDist, t) = DistPointToSegment(e.X, e.Y, prevX, prevY, nextX, nextY);
                if (segDist <= projHitRadius && (t < bestT || (MathF.Abs(t - bestT) < 0.01f && segDist < bestDist)))
                {
                    bestT = t;
                    bestDist = segDist;
                    hit = e;
                }
            }

            if (hit is not null)
            {
                _projectiles.RemoveAt(i);
                RecordHitLocked(p.ActionId, p.DecisionActionId, p.Key, p.SlotName, p.AimSx, p.AimSy, p.AimGx, p.AimGy, p.Damage, hit, bestDist, p.IntendedTargetId, p.Delivery, p.Initiator);
                continue;
            }

            p.CurX = nextX;
            p.CurY = nextY;
            p.Traveled += step;
            if (p.Traveled >= p.MaxRange)
            {
                _projectiles.RemoveAt(i);
                _attackTraces.Add(new StrictAttackTrace(p.ActionId, _virtualMs, p.Key, p.AimSx, p.AimSy, p.AimGx, p.AimGy,
                    new NumVec2(_px, _py), null, StrictAttackOutcome.Missed, 0, 99.0, p.IntendedTargetId, p.DecisionActionId, p.Delivery, p.Initiator, "max_range"));
            }
        }
    }

    private void ResolvePointHitLocked(
        int actionId, int decisionId, string key, string slotName, int sx, int sy, float aimGx, float aimGy,
        int damage, float hitRadius, uint? intendedTargetId, SimSkillDelivery delivery, string initiator)
    {
        EntityRuntime? hit = null;
        float bestD = float.MaxValue;
        foreach (var e in _curZone.Entities)
        {
            if (e.Spec.Category != Poe2Live.EntityCategory.Monster || !e.IsAlive) continue;
            var d = MathF.Sqrt((e.X - aimGx) * (e.X - aimGx) + (e.Y - aimGy) * (e.Y - aimGy));
            if (d <= hitRadius && d < bestD) { bestD = d; hit = e; }
        }

        if (hit is null)
        {
            if ((_cfg.EnableComboPhysics || _minionPhysicsActive)
                && TryResolveGroundWitchComboLocked(actionId, decisionId, key, slotName, sx, sy, aimGx, aimGy, intendedTargetId, delivery, initiator))
                return;

            _attackTraces.Add(new StrictAttackTrace(actionId, _virtualMs, key, sx, sy, aimGx, aimGy,
                new NumVec2(_px, _py), null, StrictAttackOutcome.Missed, 0, 99.0, intendedTargetId, decisionId, delivery, initiator, "miss"));
            return;
        }

        RecordHitLocked(actionId, decisionId, key, slotName, sx, sy, aimGx, aimGy, damage, hit, bestD, intendedTargetId, delivery, initiator);
    }

    private void RecordHitLocked(
        int actionId, int decisionId, string key, string slotName, int sx, int sy, float aimGx, float aimGy,
        int damage, EntityRuntime hit, float hitDist, uint? intendedTargetId, SimSkillDelivery delivery, string initiator)
    {
        if (!hit.IsTargetable)
        {
            _attackTraces.Add(new StrictAttackTrace(actionId, _virtualMs, key, sx, sy, aimGx, aimGy,
                new NumVec2(_px, _py), hit.Spec.Id, StrictAttackOutcome.HitImmune, 0, hitDist, intendedTargetId, decisionId, delivery, initiator, "immune"));
            return;
        }

        bool wasAlive = hit.IsAlive;
        hit.HpCur = Math.Max(0, hit.HpCur - damage);
        int bonusDmg = 0;
        string extraNote = "";

        if (_cfg.EnableComboPhysics || _minionPhysicsActive)
        {
            _comboAnchors.RemoveAll(a => a.Consumed || a.ExpiresAtMs <= _virtualMs);
            if (StrictCombatSimulator.IsContagionSkill(slotName))
            {
                _synergySetupCasts++;
                hit.ContagionUntilMs = _virtualMs + 5000;
                if (hit.EssenceDrainUntilMs > _virtualMs)
                {
                    _synergyOpportunities++;
                    _synergyTriggersConfirmed++;
                    bonusDmg += 45;
                    hit.HpCur = Math.Max(0, hit.HpCur - 45);
                    _comboBonusDamage += 45;
                    hit.EssenceDrainUntilMs = 0;
                    SpreadContagionDotLocked(hit);
                    extraNote = "+contagion_ed_spread(+45)";
                }
                else
                {
                    extraNote = "+contagion_applied";
                }
            }
            else if (StrictCombatSimulator.IsEssenceDrainSkill(slotName))
            {
                if (hit.ContagionUntilMs > _virtualMs)
                {
                    _synergyOpportunities++;
                    _synergyTriggersConfirmed++;
                    bonusDmg += 45;
                    hit.HpCur = Math.Max(0, hit.HpCur - 45);
                    _comboBonusDamage += 45;
                    hit.ContagionUntilMs = 0;
                    SpreadContagionDotLocked(hit);
                    extraNote = "+contagion_ed_spread(+45)";
                }
                else
                {
                    _synergySetupCasts++;
                    hit.EssenceDrainUntilMs = _virtualMs + 5000;
                    extraNote = "+essence_drain_applied";
                }
            }
            else if (StrictCombatSimulator.IsGasArrowSkill(slotName))
            {
                var nearSpear = _comboAnchors.FirstOrDefault(a => a.Group == "witch_explosive_spear" && !a.Consumed
                    && MathF.Sqrt((a.X - hit.X) * (a.X - hit.X) + (a.Y - hit.Y) * (a.Y - hit.Y)) <= 10f);
                if (nearSpear is not null)
                {
                    _synergyOpportunities++;
                    _synergyTriggersConfirmed++;
                    nearSpear.Consumed = true;
                    bonusDmg += 65;
                    hit.HpCur = Math.Max(0, hit.HpCur - 65);
                    _comboBonusDamage += 65;
                    extraNote = "+gas_spear_detonation(+65)";
                }
                else
                {
                    _synergySetupCasts++;
                    _comboAnchors.Add(new MzComboAnchor("witch_gas_cloud", hit.X, hit.Y, _virtualMs + 5000));
                    extraNote = "+gas_cloud_placed";
                }
            }
            else if (StrictCombatSimulator.IsExplosiveSpearSkill(slotName))
            {
                var nearGas = _comboAnchors.FirstOrDefault(a => a.Group == "witch_gas_cloud" && !a.Consumed
                    && MathF.Sqrt((a.X - hit.X) * (a.X - hit.X) + (a.Y - hit.Y) * (a.Y - hit.Y)) <= 10f);
                if (nearGas is not null)
                {
                    _synergyOpportunities++;
                    _synergyTriggersConfirmed++;
                    nearGas.Consumed = true;
                    bonusDmg += 65;
                    hit.HpCur = Math.Max(0, hit.HpCur - 65);
                    _comboBonusDamage += 65;
                    extraNote = "+gas_spear_detonation(+65)";
                }
                else
                {
                    _synergySetupCasts++;
                    _comboAnchors.Add(new MzComboAnchor("witch_explosive_spear", hit.X, hit.Y, _virtualMs + 3000));
                    extraNote = "+explosive_spear_lodged";
                }
            }
        }

        var totalDmg = damage + bonusDmg;
        _playerDirectDamageDealt += totalDmg;
        var isWrong = intendedTargetId is > 0 && intendedTargetId.Value != hit.Spec.Id;
        var outcome = isWrong ? StrictAttackOutcome.WrongTarget : StrictAttackOutcome.HitDamaged;
        _attackTraces.Add(new StrictAttackTrace(actionId, _virtualMs, key, sx, sy, aimGx, aimGy,
            new NumVec2(_px, _py), hit.Spec.Id, outcome, totalDmg, hitDist, intendedTargetId, decisionId, delivery, initiator, isWrong ? "wrong_target" : $"hit{extraNote}"));

        if (wasAlive && hit.HpCur == 0)
            RecordEnemyDeathLocked(hit);
    }

    private void RecordEnemyDeathLocked(EntityRuntime hit)
    {
        if (hit.DeathRecorded) return;
        hit.DeathRecorded = true;
        _corpsesNearby++;
        var ident = $"{_curZone.Spec.AreaCode}:{ShortName(hit.Spec.Metadata)}#{hit.Spec.Id}";
        _killedIdentities.Add(ident);
        _keyEvents.Add($"{(hit.Spec.IsBoss ? "BOSS_KILLED" : "MOB_KILLED")}:{ident}");
    }

    private void ApplyLethalDamageLocked(int damage, string source)
    {
        if (_playerDied || damage <= 0) return;
        _hpCur = Math.Max(0, _hpCur - damage);
        if (_hpCur == 0)
        {
            _playerDied = true;
            _firstDeaths++;
            _firstDeathMs ??= _virtualMs;
            if (string.IsNullOrEmpty(_firstFatalEvent)) _firstFatalEvent = source;
            _keyEvents.Add($"PLAYER_DIED:{source}");
        }
    }

    private void HandleMouseMove(int sx, int sy)
    {
        lock (_lock) { _lastMouseX = sx; _lastMouseY = sy; }
    }

    private void HandleMouseClick(int sx, int sy, MouseButton btn, int holdMs)
    {
        bool shouldAdvance = false;
        lock (_lock)
        {
            _lastMouseX = sx;
            _lastMouseY = sy;

            if (btn == MouseButton.Left)
            {
                if (_npcDialog.IsOpen)
                {
                    var scale = _npcDialog.CanvasHeight > 0f && _cfg.WindowHeight > 0
                        ? _cfg.WindowHeight / (double)_npcDialog.CanvasHeight
                        : 1.0;
                    foreach (var opt in _npcDialog.Options)
                    {
                        var ox = _cfg.WindowX + (int)Math.Round(opt.X * scale);
                        var oy = _cfg.WindowY + (int)Math.Round(opt.Y * scale);
                        var ow = (int)Math.Round(opt.Width * scale);
                        var oh = (int)Math.Round(opt.Height * scale);
                        if (sx >= ox - 20 && sx <= ox + ow + 20 && sy >= oy - 20 && sy <= oy + oh + 20)
                        {
                            _npcDialog = Poe2Live.NpcDialogInfo.Closed;
                            _keyEvents.Add($"DIALOG_SELECT:{opt.Text}");
                            shouldAdvance = true;
                            break;
                        }
                    }
                    if (shouldAdvance) goto DoneLock;
                }

                if (_playerDied) goto DoneLock;

                var (aimGx, aimGy) = ScreenToGridLocked(sx, sy);

                // Check interaction with Transition or NPC near clicked point and near player
                EntityRuntime? bestInteract = null;
                float bestClickDist = 14f;
                foreach (var e in _curZone.Entities)
                {
                    if (e.Spec.Category is not (Poe2Live.EntityCategory.Transition or Poe2Live.EntityCategory.Npc or Poe2Live.EntityCategory.Chest))
                        continue;
                    var clickD = MathF.Sqrt((e.X - aimGx) * (e.X - aimGx) + (e.Y - aimGy) * (e.Y - aimGy));
                    var playerD = MathF.Sqrt((e.X - _px) * (e.X - _px) + (e.Y - _py) * (e.Y - _py));
                    if (clickD <= bestClickDist && playerD <= 32f)
                    {
                        bestClickDist = clickD;
                        bestInteract = e;
                    }
                }

                if (bestInteract is not null)
                {
                    if (bestInteract.Spec.Category == Poe2Live.EntityCategory.Transition
                        && !string.IsNullOrWhiteSpace(bestInteract.Spec.TargetZoneCode)
                        && _zones.TryGetValue(bestInteract.Spec.TargetZoneCode, out var nextZone))
                    {
                        _curZone = nextZone;
                        _px = nextZone.Spec.SpawnX;
                        _py = nextZone.Spec.SpawnY;
                        _zoneEnteredAtMs = _virtualMs;
                        _npcDialog = Poe2Live.NpcDialogInfo.Closed;
                        _projectiles.Clear();
                        _comboAnchors.Clear();
                        _zonesVisited.Add(nextZone.Spec.AreaCode);
                        _keyEvents.Add($"ZONE:{nextZone.Spec.AreaCode}");
                        if (_minionPhysicsActive)
                            RebuildMinionsForZoneTransitionLocked(nextZone.Spec.AreaCode);
                        _curZone.Exploration.Update(_px, _py, new AreaIdentity(_curZone.Spec.AreaCode, _curZone.Spec.AreaHash));
                        shouldAdvance = true;
                        goto DoneLock;
                    }

                    if (bestInteract.Spec.Category == Poe2Live.EntityCategory.Npc)
                    {
                        var npcIdent = $"{_curZone.Spec.AreaCode}:{ShortName(bestInteract.Spec.Metadata)}#{bestInteract.Spec.Id}";
                        _interactedNpcs.Add(npcIdent);
                        _keyEvents.Add($"NPC_INTERACT:{npcIdent}");
                        var opts = bestInteract.Spec.DialogOptions ?? ["Continue", "Goodbye"];
                        var uiNodes = opts.Select((t, idx) => new Poe2Live.UiNode((nint)(0x500 + idx), t, 1000, 600 + idx * 80, 420, 60, true, 3)).ToArray();
                        _npcDialog = new Poe2Live.NpcDialogInfo(true, ShortName(bestInteract.Spec.Metadata), uiNodes, 2560, 1600);
                        shouldAdvance = true;
                        goto DoneLock;
                    }

                    _keyEvents.Add($"INTERACT:{_curZone.Spec.AreaCode}:{ShortName(bestInteract.Spec.Metadata)}#{bestInteract.Spec.Id}");
                    shouldAdvance = true;
                    goto DoneLock;
                }

                // Walk movement toward clicked grid point
                var dx = aimGx - _px;
                var dy = aimGy - _py;
                var dist = MathF.Sqrt(dx * dx + dy * dy);
                if (dist > 0.5f)
                {
                    var moveDist = MathF.Min(dist, WalkSpeedCellsPerSec * Math.Max(holdMs, 60) / 1000f);
                    MovePlayerLocked(_px + dx / dist * moveDist, _py + dy / dist * moveDist);
                }
                shouldAdvance = true;
            }
            else if (btn == MouseButton.Right)
            {
                DispatchSkillLocked("RMB", sx, sy);
                shouldAdvance = true;
            }

            DoneLock:;
        }

        if (shouldAdvance)
            _clock.Sleep(Math.Clamp(holdMs, 25, 250));
    }

    private void HandleTap(ushort vk, int holdMs)
    {
        lock (_lock)
        {
            if (vk == 0x1B) // Escape
            {
                _npcDialog = Poe2Live.NpcDialogInfo.Closed;
            }
            else if (!_playerDied)
            {
                if (vk == 0x20) // Space dodge roll
                {
                    if (_virtualMs - _lastDodgeMs >= 900)
                    {
                        _lastDodgeMs = _virtualMs;
                        var (aimGx, aimGy) = ScreenToGridLocked(_lastMouseX, _lastMouseY);
                        var dx = aimGx - _px;
                        var dy = aimGy - _py;
                        var len = MathF.Sqrt(dx * dx + dy * dy);
                        if (len > 0.1f)
                            MovePlayerLocked(_px + dx / len * 10f, _py + dy / len * 10f);
                    }
                }
                else if (vk == 0x31) // Flask 1
                {
                    if (!_minionPhysicsActive)
                    {
                        _hpCur = Math.Min(_playerHpMax, _hpCur + (int)(_playerHpMax * 0.45f));
                    }
                    else if (_lifeFlaskCharges > 0 && (_virtualMs - _lastLifeFlaskMs) >= 1200)
                    {
                        _lifeFlaskCharges--;
                        _lastLifeFlaskMs = _virtualMs;
                        _hpCur = Math.Min(_playerHpMax, _hpCur + (int)(_playerHpMax * 0.45f));
                    }
                }
                else if (vk == 0x32) // Flask 2
                {
                    if (!_minionPhysicsActive)
                    {
                        _manaCur = Math.Min(_playerManaMax, _manaCur + (int)(_playerManaMax * 0.55f));
                    }
                    else if (_manaFlaskCharges > 0 && (_virtualMs - _lastManaFlaskMs) >= 1200)
                    {
                        _manaFlaskCharges--;
                        _lastManaFlaskMs = _virtualMs;
                        _manaCur = Math.Min(_playerManaMax, _manaCur + (int)(_playerManaMax * 0.55f));
                    }
                }
                else
                {
                    var key = vk switch
                    {
                        0x51 => "Q",
                        0x57 => "W",
                        0x45 => "E",
                        0x52 => "R",
                        0x54 => "T",
                        _ => "",
                    };
                    if (!string.IsNullOrEmpty(key))
                        DispatchSkillLocked(key, _lastMouseX, _lastMouseY);
                }
            }
        }
        _clock.Sleep(Math.Clamp(holdMs, 25, 220));
    }

    private void DispatchSkillLocked(string key, int sx, int sy)
    {
        if (_playerDied) return;
        var bar = GetDeclaredSkillBar();
        var intent = _pendingIntent;
        var decisionId = intent?.DecisionActionId ?? 0;
        var initiator = intent?.Initiator ?? "unknown";

        SimSkillSlot? slot = null;
        if (bar is null || !bar.TryGetValue(key, out slot) || slot.IsEmpty)
        {
            if (_minionPhysicsActive)
            {
                _invalidSkillDispatches++;
                _attackTraces.Add(new StrictAttackTrace(
                    ++_actionSeq, _virtualMs, key, sx, sy, _px, _py, new NumVec2(_px, _py),
                    null, StrictAttackOutcome.NotCast, 0, 0,
                    intent?.IntendedTargetId, decisionId, SimSkillDelivery.InstantPoint, initiator,
                    slot is not null && !string.IsNullOrEmpty(slot.EmptyOrBlockedReason) ? slot.EmptyOrBlockedReason : "empty_slot"));
            }
            return;
        }
        if (slot.IsMovementSkill) return;

        if (_minionPhysicsActive && StrictCombatSimulator.IsOfferingSlot(slot))
        {
            var aliveOwned = _minionCfg.OwnerVerified ? CountAliveOwnedMinionsLocked() : 0;
            if (aliveOwned <= 0)
            {
                _invalidSkillDispatches++;
                _attackTraces.Add(new StrictAttackTrace(
                    ++_actionSeq, _virtualMs, key, sx, sy, _px, _py, new NumVec2(_px, _py),
                    null, StrictAttackOutcome.NotCast, 0, 0,
                    intent?.IntendedTargetId, decisionId, slot.Delivery, initiator, "no_legal_sacrifice_target"));
                return;
            }
        }

        if (_minionPhysicsActive && StrictCombatSimulator.IsPersistentSummonSlot(slot))
        {
            var plannedCap = _minionCfg.OwnerVerified ? GetPlannedPersistentCapLocked() : 0;
            var alivePersistent = _minionCfg.OwnerVerified ? CountAlivePersistentMinionsLocked() : 0;
            if (plannedCap <= 0)
            {
                _invalidSkillDispatches++;
                _attackTraces.Add(new StrictAttackTrace(
                    ++_actionSeq, _virtualMs, key, sx, sy, _px, _py, new NumVec2(_px, _py),
                    null, StrictAttackOutcome.NotCast, 0, 0,
                    intent?.IntendedTargetId, decisionId, slot.Delivery, initiator, "persistent_summon_unavailable"));
                return;
            }
            if (alivePersistent >= plannedCap)
            {
                _duplicatePersistentSummonCasts++;
                _attackTraces.Add(new StrictAttackTrace(
                    ++_actionSeq, _virtualMs, key, sx, sy, _px, _py, new NumVec2(_px, _py),
                    null, StrictAttackOutcome.NotCast, 0, 0,
                    intent?.IntendedTargetId, decisionId, slot.Delivery, initiator, "duplicate_persistent_summon_at_cap"));
                return;
            }
        }

        if (_manaCur < slot.ManaCost) return;
        if (slot.CooldownMs > 0 && _slotLastCastMs.TryGetValue(key, out var lastMs) && _virtualMs - lastMs < slot.CooldownMs) return;

        _manaCur -= slot.ManaCost;
        _slotLastCastMs[key] = _virtualMs;
        var actionId = ++_actionSeq;
        var (aimGx, aimGy) = ScreenToGridLocked(sx, sy);

        if (_minionPhysicsActive)
        {
            if (StrictCombatSimulator.IsOfferingSlot(slot))
            {
                ExecuteOfferingSacrificeLocked();
                _attackTraces.Add(new StrictAttackTrace(
                    actionId, _virtualMs, key, sx, sy, _px, _py, new NumVec2(_px, _py),
                    null, StrictAttackOutcome.NotCast, 0, 0,
                    intent?.IntendedTargetId, decisionId, slot.Delivery, initiator, "offering_cast_ok"));
                return;
            }
            if (StrictCombatSimulator.IsPersistentSummonSlot(slot))
            {
                _attackTraces.Add(new StrictAttackTrace(
                    actionId, _virtualMs, key, sx, sy, _px, _py, new NumVec2(_px, _py),
                    null, StrictAttackOutcome.NotCast, 0, 0,
                    intent?.IntendedTargetId, decisionId, slot.Delivery, initiator, "persistent_summon_ok"));
                return;
            }
            if (_minionCfg.OwnerVerified)
            {
                TrySpawnTemporaryMinionsOnCastLocked(slot.Name);
            }
        }

        if (slot.Delivery == SimSkillDelivery.GroundAoE)
        {
            _projectiles.Add(new PendingProj(actionId, decisionId, _curZone.Spec.AreaCode, key, slot.Name, sx, sy, aimGx, aimGy,
                _px, _py, 0f, 0f, 0f, slot.Range, slot.HitRadius, slot.Damage, _virtualMs + 75, intent?.IntendedTargetId, SimSkillDelivery.GroundAoE, initiator));
        }
        else if (slot.Delivery == SimSkillDelivery.LinearProjectile)
        {
            var dx = aimGx - _px;
            var dy = aimGy - _py;
            var len = MathF.Sqrt(dx * dx + dy * dy);
            if (len < 0.01f) { dx = 1f; dy = 0f; len = 1f; }
            _projectiles.Add(new PendingProj(actionId, decisionId, _curZone.Spec.AreaCode, key, slot.Name, sx, sy, aimGx, aimGy,
                _px, _py, dx / len, dy / len, slot.ProjectileSpeed, slot.Range, slot.HitRadius, slot.Damage, _virtualMs, intent?.IntendedTargetId, SimSkillDelivery.LinearProjectile, initiator));
        }
        else
        {
            ResolvePointHitLocked(actionId, decisionId, key, slot.Name, sx, sy, aimGx, aimGy, slot.Damage, slot.HitRadius > 0 ? slot.HitRadius : _cfg.HitRadius, intent?.IntendedTargetId, SimSkillDelivery.InstantPoint, initiator);
        }
    }

    private void MovePlayerLocked(float tx, float ty)
    {
        var dx = tx - _px;
        var dy = ty - _py;
        var dist = MathF.Sqrt(dx * dx + dy * dy);
        if (dist < 0.05f) return;
        int steps = Math.Max(1, (int)MathF.Ceiling(dist / 0.5f));
        float curX = _px, curY = _py;
        for (int i = 1; i <= steps; i++)
        {
            float nx = _px + dx * i / steps;
            float ny = _py + dy * i / steps;
            if (!IsWalkableLocked(nx, ny)) break;
            curX = nx; curY = ny;
        }
        _px = curX;
        _py = curY;
        _curZone.Exploration.Update(_px, _py, new AreaIdentity(_curZone.Spec.AreaCode, _curZone.Spec.AreaHash));
    }

    private bool IsWalkableLocked(float gx, float gy)
    {
        int x = (int)MathF.Round(gx);
        int y = (int)MathF.Round(gy);
        if (x < 0 || y < 0 || x >= _curZone.Spec.GridWidth || y >= _curZone.Spec.GridHeight) return false;
        return _curZone.Spec.Walkable[y * _curZone.Spec.GridWidth + x] > 0;
    }

    private bool IsSegmentWalkableLocked(float x0, float y0, float x1, float y1)
    {
        float dist = MathF.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
        int steps = Math.Max(1, (int)MathF.Ceiling(dist * 2f));
        for (int i = 1; i <= steps; i++)
            if (!IsWalkableLocked(x0 + (x1 - x0) * i / steps, y0 + (y1 - y0) * i / steps))
                return false;
        return true;
    }

    private static (float Dist, float T) DistPointToSegment(float px, float py, float ax, float ay, float bx, float by)
    {
        float abx = bx - ax, aby = by - ay;
        float ab2 = abx * abx + aby * aby;
        if (ab2 < 1e-6f) return (MathF.Sqrt((px - ax) * (px - ax) + (py - ay) * (py - ay)), 0f);
        float t = Math.Clamp(((px - ax) * abx + (py - ay) * aby) / ab2, 0f, 1f);
        float cx = ax + abx * t, cy = ay + aby * t;
        return (MathF.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy)), t);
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

    private (float Gx, float Gy) ScreenToGridLocked(int sx, int sy)
    {
        var cam = BuildCameraMatrix(_px, _py);
        var pt = CameraProjection.ScreenToGridApprox(sx, sy, _px, _py, 0, cam, _cfg.WindowX, _cfg.WindowY, _cfg.WindowWidth, _cfg.WindowHeight);
        return ((float)(pt?.GridX ?? _px), (float)(pt?.GridY ?? _py));
    }

    private sealed class SimVirtualClock(DateTime start, Action<int> advance) : IClock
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

    private static string ShortName(string metadata)
    {
        if (string.IsNullOrEmpty(metadata)) return "";
        var slash = metadata.LastIndexOf('/');
        var name = slash >= 0 ? metadata[(slash + 1)..] : metadata;
        var at = name.IndexOf('@');
        return at >= 0 ? name[..at] : name;
    }

    private sealed class ZoneRuntime
    {
        public MultiZoneSpec Spec { get; }
        public Poe2Live.TerrainData Terrain { get; }
        public ExplorationTracker Exploration { get; } = new();
        public List<EntityRuntime> Entities { get; }
        public List<HazardRuntime> Hazards { get; }
        public ZoneRuntime(MultiZoneSpec spec)
        {
            Spec = spec;
            Terrain = new Poe2Live.TerrainData(spec.Walkable, spec.GridWidth, spec.GridHeight);
            Entities = spec.Entities.Select(e => new EntityRuntime(e)).ToList();
            Hazards = spec.Hazards.Select(h => new HazardRuntime(h)).ToList();
        }
    }

    private void InitializePersistentMinionsLocked(IReadOnlyList<SimMinionSpec>? specs)
    {
        _persistentGroups.Clear();
        if (specs is null) return;
        for (int gIdx = 0; gIdx < specs.Count; gIdx++)
        {
            var spec = specs[gIdx];
            var group = new MzMinionGroupRuntime(spec);
            if (spec.Unlocked && spec.Enabled && spec.Count > 0)
            {
                for (int i = 0; i < spec.Count; i++)
                {
                    var angle = (gIdx * 1.1f) + (i * 0.85f);
                    var ox = MathF.Cos(angle) * 5.0f;
                    var oy = MathF.Sin(angle) * 5.0f;
                    var mx = IsWalkableLocked(_px + ox, _py + oy) ? _px + ox : _px;
                    var my = IsWalkableLocked(_px + ox, _py + oy) ? _py + oy : _py;
                    group.Units.Add(new MzMinionUnitRuntime(++_minionUnitSeq, spec, mx, my, ox, oy));
                }
            }
            _persistentGroups.Add(group);
        }
    }

    private void RebuildMinionsForZoneTransitionLocked(string newAreaCode)
    {
        // Clear expired temporary minions cleanly on zone transition
        _tempMinions.RemoveAll(t => !t.IsAlive || t.RemainingDurationMs <= 0);
        foreach (var t in _tempMinions)
        {
            t.X = _px;
            t.Y = _py;
            t.Engaged = false;
            t.AttackAccumMs = 0;
        }

        // Re-verify owner identity & rebuild alive persistent minions cleanly around new zone spawn
        bool ownerValid = _minionCfg.OwnerVerified && !string.IsNullOrWhiteSpace(_minionCfg.OwnerCharacterId);
        if (!ownerValid && _minionCfg.OwnerVerified)
            _minionCfg = _minionCfg with { OwnerVerified = false };

        for (int gIdx = 0; gIdx < _persistentGroups.Count; gIdx++)
        {
            var g = _persistentGroups[gIdx];
            if (!g.Spec.Unlocked || !g.Spec.Enabled)
            {
                g.Units.Clear();
                continue;
            }
            for (int i = 0; i < g.Units.Count; i++)
            {
                var u = g.Units[i];
                if (!u.IsAlive) continue;
                var mx = IsWalkableLocked(_px + u.OffsetX, _py + u.OffsetY) ? _px + u.OffsetX : _px;
                var my = IsWalkableLocked(_px + u.OffsetX, _py + u.OffsetY) ? _py + u.OffsetY : _py;
                u.X = mx;
                u.Y = my;
                u.HpCur = Math.Max(1, g.Spec.HpMax);
                u.AttackAccumMs = 0;
                u.Engaged = false;
            }
        }

        _corpsesNearby = 0;
        _lifeFlaskCharges = 6;
        _manaFlaskCharges = 6;
        _keyEvents.Add($"MINIONS_REBUILT:{newAreaCode}:owner={_minionCfg.OwnerCharacterId}:verified={_minionCfg.OwnerVerified}:alive={CountAlivePersistentMinionsLocked()}");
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

        var zoneMs = _virtualMs - _zoneEnteredAtMs;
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
            MinionsActivelyAttacking: _minionCfg.OwnerVerified && HasMinionsActivelyAttackingLocked(zoneMs),
            CorpsesNearby: _corpsesNearby,
            Units: units);
    }

    private void StepMinionsAndPressureLocked(int dtMs, float dtSec, long zoneMs)
    {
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
                        u.X = IsWalkableLocked(_px + u.OffsetX, _py + u.OffsetY) ? _px + u.OffsetX : _px;
                        u.Y = IsWalkableLocked(_px + u.OffsetX, _py + u.OffsetY) ? _py + u.OffsetY : _py;
                        _keyEvents.Add($"MINION_REVIVED:{_curZone.Spec.AreaCode}:{g.Spec.SkillId}#{u.UnitId}");
                    }
                }
            }
        }
        if (anyPersistentRespawning)
            _minionDowntimeMs += dtMs;

        for (int i = _tempMinions.Count - 1; i >= 0; i--)
        {
            var t = _tempMinions[i];
            t.RemainingDurationMs -= dtMs;
            if (t.RemainingDurationMs <= 0 || !t.IsAlive)
            {
                if (t.RemainingDurationMs <= 0)
                    _keyEvents.Add($"TEMP_MINION_EXPIRED:{_curZone.Spec.AreaCode}:{t.SkillId}#{t.UnitId}");
                _tempMinions.RemoveAt(i);
            }
        }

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
                    var target = FindNearestMinionTargetLocked(u.X, u.Y, zoneMs);
                    if (target is null)
                    {
                        u.Engaged = false;
                        MoveMinionTowardLocked(u, _px + u.OffsetX, _py + u.OffsetY, 24f * dtSec);
                        continue;
                    }
                    hasEngageableEnemy = true;
                    StepSingleMinionAttackLocked(u, target, g.Spec.AttackRange, g.Spec.AttackIntervalMs,
                        (int)MathF.Round(g.Spec.DamagePerHit * dmgMult), dtMs, dtSec);
                }
            }

            foreach (var t in _tempMinions)
            {
                if (!t.IsAlive || t.RemainingDurationMs <= 0) { t.Engaged = false; continue; }
                var target = FindNearestMinionTargetLocked(t.X, t.Y, zoneMs);
                if (target is null)
                {
                    t.Engaged = false;
                    MoveMinionTowardLocked(t, _px, _py, 26f * dtSec);
                    continue;
                }
                hasEngageableEnemy = true;
                StepSingleMinionAttackLocked(t, target, t.AttackRange, t.AttackIntervalMs,
                    (int)MathF.Round(t.DamagePerHit * dmgMult), dtMs, dtSec);
            }

            if (_minionCfg.EnemyMinionCleaveDamage > 0 && hasEngageableEnemy)
            {
                _minionCleaveAccumMs += dtMs;
                var cleaveInterval = Math.Max(200, _minionCfg.EnemyMinionCleaveIntervalMs);
                if (_minionCleaveAccumMs >= cleaveInterval)
                {
                    _minionCleaveAccumMs -= cleaveInterval;
                    ApplyEnemyCleaveToMinionsLocked(_minionCfg.EnemyMinionCleaveDamage, zoneMs);
                }
            }
        }
        else
        {
            hasEngageableEnemy = _curZone.Entities.Any(e => IsEnemyTargetableAndPresentLocked(e, zoneMs));
        }

        var pressureDps = _minionCfg.EnemyDamageToPlayerPerSec > 0f
            ? _minionCfg.EnemyDamageToPlayerPerSec
            : (_minionCfg.LethalPlayerPressure ? 28f : 0f);
        if (pressureDps > 0f && !_playerDied)
        {
            bool enemyPressuring = _curZone.Entities.Any(e => IsEnemyTargetableAndPresentLocked(e, zoneMs)
                && MathF.Sqrt((e.X - _px) * (e.X - _px) + (e.Y - _py) * (e.Y - _py)) <= 65f);
            if (enemyPressuring)
            {
                _playerPressureAccum += pressureDps * dtSec;
                if (_playerPressureAccum >= 1f)
                {
                    var dmg = (int)MathF.Floor(_playerPressureAccum);
                    _playerPressureAccum -= dmg;
                    ApplyLethalDamageLocked(dmg, $"enemy_pressure:{_curZone.Spec.AreaCode}@{_virtualMs}ms");
                }
            }
        }
    }

    private bool IsEnemyTargetableAndPresentLocked(EntityRuntime e, long zoneMs)
    {
        if (e.Spec.Category != Poe2Live.EntityCategory.Monster || !e.IsAlive || !e.IsTargetable) return false;
        if (e.Spec.TempMissingStartZoneMs >= 0 && zoneMs >= e.Spec.TempMissingStartZoneMs && zoneMs <= e.Spec.TempMissingEndZoneMs)
            return false;
        return true;
    }

    private EntityRuntime? FindNearestMinionTargetLocked(float mx, float my, long zoneMs)
    {
        EntityRuntime? best = null;
        float bestD2 = float.MaxValue;
        foreach (var e in _curZone.Entities)
        {
            if (!IsEnemyTargetableAndPresentLocked(e, zoneMs)) continue;
            var d2 = (e.X - mx) * (e.X - mx) + (e.Y - my) * (e.Y - my);
            if (d2 < bestD2) { bestD2 = d2; best = e; }
        }
        return best;
    }

    private void MoveMinionTowardLocked(IMzMinionUnit u, float tx, float ty, float maxStep)
    {
        var dx = tx - u.X;
        var dy = ty - u.Y;
        var dist = MathF.Sqrt(dx * dx + dy * dy);
        if (dist < 0.2f || maxStep <= 0f) return;
        var step = MathF.Min(dist, maxStep);
        var nx = u.X + (dx / dist) * step;
        var ny = u.Y + (dy / dist) * step;
        if (IsWalkableLocked(nx, ny)) { u.X = nx; u.Y = ny; }
    }

    private void StepSingleMinionAttackLocked(
        IMzMinionUnit u, EntityRuntime target, float range, int intervalMs, int damage, int dtMs, float dtSec)
    {
        var dx = target.X - u.X;
        var dy = target.Y - u.Y;
        var dist = MathF.Sqrt(dx * dx + dy * dy);
        if (dist > range)
        {
            MoveMinionTowardLocked(u, target.X, target.Y, 24f * dtSec);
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
                target.HpCur = Math.Max(0, target.HpCur - damage);
                _minionDamageDealt += damage;
                _minionAttackCount++;
                u.LastAttackAtMs = _virtualMs;
                if (wasAlive && target.HpCur == 0)
                    RecordEnemyDeathLocked(target);
            }
        }
        else
        {
            u.Engaged = false;
        }
    }

    private void ApplyEnemyCleaveToMinionsLocked(int dmg, long zoneMs)
    {
        if (dmg <= 0) return;
        MzMinionUnitRuntime? targetPersistent = null;
        MzMinionGroupRuntime? targetGroup = null;
        float bestD2 = float.MaxValue;
        var leadEnemy = _curZone.Entities.FirstOrDefault(e => IsEnemyTargetableAndPresentLocked(e, zoneMs));
        float ex = leadEnemy?.X ?? _px;
        float ey = leadEnemy?.Y ?? _py;

        foreach (var g in _persistentGroups)
        {
            if (!g.Spec.Unlocked || !g.Spec.Enabled) continue;
            foreach (var u in g.Units)
            {
                if (!u.IsAlive) continue;
                var d2 = (u.X - ex) * (u.X - ex) + (u.Y - ey) * (u.Y - ey);
                if (d2 < bestD2) { bestD2 = d2; targetPersistent = u; targetGroup = g; }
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
                _keyEvents.Add($"MINION_DIED:{_curZone.Spec.AreaCode}:{targetGroup.Spec.SkillId}#{targetPersistent.UnitId}");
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
                        _keyEvents.Add($"MINION_HAZARD_DIED:{_curZone.Spec.AreaCode}:{g.Spec.SkillId}#{u.UnitId}");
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
                if (!t.IsAlive) { _minionDeaths++; t.Engaged = false; }
            }
        }
    }

    private bool HasMinionsActivelyAttackingLocked(long zoneMs)
    {
        if (!_curZone.Entities.Any(e => IsEnemyTargetableAndPresentLocked(e, zoneMs))) return false;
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
                return;
            }
        }
    }

    private void TrySpawnTemporaryMinionsOnCastLocked(string skillName)
    {
        var norm = StrictCombatSimulator.NormalizeSkillToken(skillName);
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
                _tempMinions.Add(new MzTempMinionRuntime(
                    ++_minionUnitSeq, "bone_construct", "Bone Construct", "骸骨构造体",
                    _px + 3f + i * 1.5f, _py, 60, _minionCfg.BoneConstructDamage,
                    _minionCfg.BoneConstructAttackIntervalMs, 22f, _minionCfg.BoneConstructDurationMs));
            }
        }
        else if (norm.Contains("flamewall", StringComparison.Ordinal))
        {
            bool srsActive = _minionCfg.RagingSpiritsActive || _persistentGroups.Any(g =>
                g.Spec.Unlocked && g.Spec.Enabled && StrictCombatSimulator.NormalizeSkillToken(g.Spec.SkillId).Contains("ragingspirit", StringComparison.Ordinal));
            if (srsActive)
            {
                int curSrs = _tempMinions.Count(t => t.IsAlive && t.SkillId.Equals("raging_spirit", StringComparison.OrdinalIgnoreCase));
                int toSpawn = Math.Min(2, Math.Max(0, _minionCfg.RagingSpiritMaxCap - curSrs));
                for (int i = 0; i < toSpawn; i++)
                {
                    _tempMinions.Add(new MzTempMinionRuntime(
                        ++_minionUnitSeq, "raging_spirit", "Raging Spirit", "狂怒灵",
                        _px + 2f + i * 1.5f, _py, 45, _minionCfg.RagingSpiritDamage,
                        _minionCfg.RagingSpiritAttackIntervalMs, 24f, _minionCfg.RagingSpiritDurationMs));
                }
            }
        }
    }

    private void SpreadContagionDotLocked(EntityRuntime source)
    {
        var zoneMs = _virtualMs - _zoneEnteredAtMs;
        foreach (var other in _curZone.Entities)
        {
            if (ReferenceEquals(other, source) || !IsEnemyTargetableAndPresentLocked(other, zoneMs)) continue;
            var d = MathF.Sqrt((other.X - source.X) * (other.X - source.X) + (other.Y - source.Y) * (other.Y - source.Y));
            if (d <= 16f)
            {
                other.ContagionUntilMs = _virtualMs + 5000;
                other.EssenceDrainUntilMs = _virtualMs + 5000;
                bool wasAlive = other.IsAlive;
                other.HpCur = Math.Max(0, other.HpCur - 15);
                _playerDirectDamageDealt += 15;
                if (wasAlive && other.HpCur == 0)
                    RecordEnemyDeathLocked(other);
            }
        }
    }

    private bool TryResolveGroundWitchComboLocked(
        int actionId, int decisionId, string key, string slotName, int sx, int sy, float aimGx, float aimGy,
        uint? intendedTargetId, SimSkillDelivery delivery, string initiator)
    {
        _comboAnchors.RemoveAll(a => a.Consumed || a.ExpiresAtMs <= _virtualMs);
        if (StrictCombatSimulator.IsGasArrowSkill(slotName))
        {
            var nearSpear = _comboAnchors.FirstOrDefault(a => a.Group == "witch_explosive_spear" && !a.Consumed
                && MathF.Sqrt((a.X - aimGx) * (a.X - aimGx) + (a.Y - aimGy) * (a.Y - aimGy)) <= 10f);
            if (nearSpear is not null)
            {
                nearSpear.Consumed = true;
                return TriggerGasSpearDetonationAreaLocked(actionId, decisionId, key, sx, sy, aimGx, aimGy, intendedTargetId, delivery, initiator);
            }
            _synergySetupCasts++;
            _comboAnchors.Add(new MzComboAnchor("witch_gas_cloud", aimGx, aimGy, _virtualMs + 5000));
            return false;
        }
        if (StrictCombatSimulator.IsExplosiveSpearSkill(slotName))
        {
            var nearGas = _comboAnchors.FirstOrDefault(a => a.Group == "witch_gas_cloud" && !a.Consumed
                && MathF.Sqrt((a.X - aimGx) * (a.X - aimGx) + (a.Y - aimGy) * (a.Y - aimGy)) <= 10f);
            if (nearGas is not null)
            {
                nearGas.Consumed = true;
                return TriggerGasSpearDetonationAreaLocked(actionId, decisionId, key, sx, sy, aimGx, aimGy, intendedTargetId, delivery, initiator);
            }
            _synergySetupCasts++;
            _comboAnchors.Add(new MzComboAnchor("witch_explosive_spear", aimGx, aimGy, _virtualMs + 3000));
            return false;
        }
        return false;
    }

    private bool TriggerGasSpearDetonationAreaLocked(
        int actionId, int decisionId, string key, int sx, int sy, float aimGx, float aimGy,
        uint? intendedTargetId, SimSkillDelivery delivery, string initiator)
    {
        var zoneMs = _virtualMs - _zoneEnteredAtMs;
        EntityRuntime? victim = null;
        float bestD = float.MaxValue;
        foreach (var e in _curZone.Entities)
        {
            if (!IsEnemyTargetableAndPresentLocked(e, zoneMs)) continue;
            var d = MathF.Sqrt((e.X - aimGx) * (e.X - aimGx) + (e.Y - aimGy) * (e.Y - aimGy));
            if (d <= 10f && d < bestD) { bestD = d; victim = e; }
        }
        if (victim is null) return false;

        _synergyOpportunities++;
        _synergyTriggersConfirmed++;
        bool wasAlive = victim.IsAlive;
        victim.HpCur = Math.Max(0, victim.HpCur - 65);
        _comboBonusDamage += 65;
        _playerDirectDamageDealt += 65;
        var isWrong = intendedTargetId is > 0 && intendedTargetId.Value != victim.Spec.Id;
        var outcome = isWrong ? StrictAttackOutcome.WrongTarget : StrictAttackOutcome.HitDamaged;
        _attackTraces.Add(new StrictAttackTrace(actionId, _virtualMs, key, sx, sy, aimGx, aimGy,
            new NumVec2(_px, _py), victim.Spec.Id, outcome, 65, bestD, intendedTargetId, decisionId, delivery, initiator, "hit+gas_spear_detonation(+65)"));
        if (wasAlive && victim.HpCur == 0)
            RecordEnemyDeathLocked(victim);
        return true;
    }

    private interface IMzMinionUnit
    {
        float X { get; set; }
        float Y { get; set; }
        int AttackAccumMs { get; set; }
        long LastAttackAtMs { get; set; }
        bool Engaged { get; set; }
    }

    private sealed class MzMinionGroupRuntime(SimMinionSpec spec)
    {
        public SimMinionSpec Spec { get; set; } = spec;
        public List<MzMinionUnitRuntime> Units { get; } = new();
    }

    private sealed class MzMinionUnitRuntime(int unitId, SimMinionSpec spec, float x, float y, float offsetX, float offsetY) : IMzMinionUnit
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

    private sealed class MzTempMinionRuntime(
        int unitId, string skillId, string name, string nameZh,
        float x, float y, int hpMax, int damagePerHit, int attackIntervalMs, float attackRange, int durationMs) : IMzMinionUnit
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

    private sealed class MzComboAnchor(string group, float x, float y, long expiresAtMs)
    {
        public string Group { get; } = group;
        public float X { get; } = x;
        public float Y { get; } = y;
        public long ExpiresAtMs { get; } = expiresAtMs;
        public bool Consumed { get; set; }
    }

    private sealed class EntityRuntime(MultiZoneEntitySpec spec)
    {
        public MultiZoneEntitySpec Spec { get; } = spec;
        public float X { get; set; } = spec.X;
        public float Y { get; set; } = spec.Y;
        public int HpCur { get; set; } = spec.HpMax;
        public bool IsAlive => Spec.Category != Poe2Live.EntityCategory.Monster || HpCur > 0;
        public bool IsTargetable { get; set; } = spec.IsTargetable;
        public float StrafeSign { get; set; } = 1f;
        public long LastContactMs { get; set; } = -10_000;
        public bool DeathRecorded { get; set; }
        public bool PhaseInvulnRecorded { get; set; }
        public bool TempMissingRecorded { get; set; }
        public long ContagionUntilMs { get; set; }
        public long EssenceDrainUntilMs { get; set; }
    }

    private sealed class HazardRuntime(MultiZoneHazardSpec spec)
    {
        public MultiZoneHazardSpec Spec { get; } = spec;
        public float X { get; set; } = spec.X;
        public float Y { get; set; } = spec.Y;
        public bool VisibleRecorded { get; set; }
        public bool Detonated { get; set; }
        public bool HitPlayer { get; set; }
    }

    private sealed class PendingProj(
        int actionId, int decisionId, string areaCode, string key, string slotName, int aimSx, int aimSy, float aimGx, float aimGy,
        float curX, float curY, float dirX, float dirY, float speed, float maxRange, float hitRadius, int damage, long arriveAtMs,
        uint? intendedTargetId, SimSkillDelivery delivery, string initiator)
    {
        public int ActionId { get; } = actionId;
        public int DecisionActionId { get; } = decisionId;
        public string AreaCode { get; } = areaCode;
        public string Key { get; } = key;
        public string SlotName { get; } = slotName;
        public int AimSx { get; } = aimSx;
        public int AimSy { get; } = aimSy;
        public float AimGx { get; } = aimGx;
        public float AimGy { get; } = aimGy;
        public float CurX { get; set; } = curX;
        public float CurY { get; set; } = curY;
        public float DirX { get; } = dirX;
        public float DirY { get; } = dirY;
        public float Speed { get; } = speed;
        public float MaxRange { get; } = maxRange;
        public float HitRadius { get; } = hitRadius;
        public int Damage { get; } = damage;
        public long ArriveAtMs { get; } = arriveAtMs;
        public uint? IntendedTargetId { get; } = intendedTargetId;
        public SimSkillDelivery Delivery { get; } = delivery;
        public string Initiator { get; } = initiator;
        public float Traveled { get; set; }
    }

    private sealed class MultiZoneSimInput(MultiZoneStrictSimulator owner) : IScriptInput
    {
        public void KeyDown(ushort vk) { }
        public void KeyUp(ushort vk) { }
        public void Tap(ushort vk, int holdMs, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            owner.HandleTap(vk, holdMs);
        }
        public void MouseMove(int screenX, int screenY) => owner.HandleMouseMove(screenX, screenY);
        public void MouseDown(MouseButton button) { }
        public void MouseUp(MouseButton button) { }
        public void MouseClick(int screenX, int screenY, MouseButton button, int holdMs, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            owner.HandleMouseClick(screenX, screenY, button, holdMs);
        }
        public void ReleaseAll() { }
    }
}
