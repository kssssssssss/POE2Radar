using NumVec2 = System.Numerics.Vector2;
using POE2Radar.Core.Agent;
using POE2Radar.Core.Combat;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Core.Pathfinding;
using POE2Radar.Core.Time;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Modules;
using POE2Radar.Overlay.Scripting;
using POE2Radar.Overlay.Simulation;

namespace POE2Radar.Overlay.Combat;

public sealed record CombatTickOutcome(
    bool Handled,
    CombatDecisionKind Kind,
    CombatEncounterOutcome EncounterOutcome,
    string Summary,
    CombatDecisionTrace Trace,
    ActionDispatchResult? Dispatch = null,
    int SuggestedSleepMs = 65,
    bool MovedSignificantly = false,
    bool CastAccepted = false,
    bool UsedBasicFallback = false,
    bool DodgedHazard = false);

public sealed record CombatEncounterResult(
    CombatEncounterOutcome Outcome,
    bool Defeated,
    bool ConfirmedKilled,
    string Reason,
    int ConfirmedKills,
    int AttacksDispatched,
    int AttacksRejected,
    int BasicFallbackSwings,
    int HazardsDodged,
    int KitesExecuted,
    int OrbitMovesExecuted,
    int BurstHitsTaken,
    double MinPlayerHpPct,
    double StartBossHpPct,
    double EndBossHpPct,
    double ElapsedSec,
    BossTacticalProfile? BossProfile,
    string BossShortName,
    IReadOnlyList<CombatDecisionTrace> RecentTraces,
    string? LastNoSkillReason = null,
    string LastSkillUsed = "",
    int HazardsDodgeRequested = 0,
    int HazardsDodgeDispatched = 0,
    int HazardsDodgeDisplaced = 0,
    int HazardsDodgedConfirmed = 0,
    int HazardsDodgeFailedHit = 0,
    int HazardsDodgeUnconfirmed = 0,
    int WhiffPunishAttacks = 0,
    int StutterStepsExecuted = 0,
    int TotalUndodgedHits = 0,
    int TotalDamageTaken = 0,
    int LifeFlasksUsed = 0,
    double? FirstEmptyLifeFlaskSec = null,
    string UndodgedHitsSummary = "");

internal sealed class PendingActionEvidence
{
    public int TraceIndex { get; init; }
    public int DecisionActionId { get; init; }
    public uint AreaHash { get; init; }
    public CombatDecisionKind Kind { get; init; }
    public uint? TargetId { get; init; }
    public int TargetHpBefore { get; init; }
    public uint HazardId { get; init; }
    public BossForecast? Forecast { get; init; }
    public GroundHazard? TriggerHazard { get; init; }
    public NumVec2 HazardCenter { get; init; }
    public float HazardRadius { get; init; }
    public NumVec2 PlayerPosBefore { get; init; }
    public int PlayerHpBefore { get; init; }
    public string SkillKey { get; init; } = "";
    public string SkillRole { get; init; } = "";
    public int PlayerManaBefore { get; init; }
    public uint[]? FriendlyProjectileIdsBefore { get; init; }
    public bool HasAlternativeOffensiveSkill { get; init; }
    public bool HadObservedSkillBar { get; init; }
    public long DispatchedAtMs { get; init; }
    public bool DisplacedRecorded { get; set; }
    public bool ZeroEffectEvaluated { get; set; }
    public bool Settled { get; set; }
}

internal sealed class ActiveComboAnchor
{
    public string SynergyGroup { get; init; } = "";
    public uint TargetId { get; init; }
    public NumVec2 WorldGrid { get; init; }
    public long PlacedAtMs { get; init; }
    public long ExpiresAtMs { get; init; }
    public bool Consumed { get; set; }
}

/// <summary>
/// Per-session isolated combat state with bounded trace history and closed-loop evidence tracking.
/// Cleared cleanly on zone change, player death, or session reset to prevent entity ID reuse collisions.
/// </summary>
public sealed class CombatSessionState
{
    private const int MaxTraces = 200;
    private const int MaxPendingEvidence = 32;
    private const int MaxComboAnchors = 16;
    private const int MaxUnknownVisualTelemetry = 128;
    private readonly List<CombatDecisionTrace> _traces = new();
    private readonly List<string> _unknownVisualTelemetry = new();
    private readonly Dictionary<uint, long> _unknownVisualTelemetryLastMs = new();
    private readonly IClock _clock;
    internal readonly List<PendingActionEvidence> PendingEvidence = new();
    internal readonly List<ActiveComboAnchor> ComboAnchors = new();

    public long SessionId { get; }
    public TargetVelocityTracker Velocity { get; } = new();
    internal BossMovePredictor BossMoves { get; } = new();
    public SmartFlaskManager Flasks { get; }
    public Dictionary<string, DateTime> SkillLastUsedUtc { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, DateTime> SkillRetryAfterUtc { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> SkillZeroEffectStreak { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, DateTime> SkillMaskedUntilUtc { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> ConfirmedWorkingSkillKeys { get; } = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyCollection<string> CurrentlyMaskedSkillKeys =>
        SkillMaskedUntilUtc.Where(kv => _clock.UtcNow < kv.Value).Select(kv => kv.Key).ToArray();
    public int MaskedSkillSkipCount { get; set; }
    public int EmptyFlaskSuppressCount { get; set; }
    internal DateTime LastLifeFlaskCheckUtc { get; set; } = DateTime.MinValue;
    internal int LastLifeFlaskHpBefore { get; set; }
    internal int ConsecutiveEmptyLifeFlaskUses { get; set; }
    internal DateTime EmptyLifeFlaskUntilUtc { get; set; } = DateTime.MinValue;
    public HashSet<uint> SeenAliveEnemyIds { get; } = new();
    public HashSet<uint> ConfirmedDeadEnemyIds { get; } = new();
    public Dictionary<uint, int> LastSeenEnemyHp { get; } = new();

    public uint LastObservedAreaHash { get; set; }
    public string LastObservedOwnerCharacterId { get; set; } = "";
    public DateTime LastHazardDodgeUtc { get; set; } = DateTime.MinValue;
    public DateTime LastKiteUtc { get; set; } = DateTime.MinValue;
    internal DateTime CastLockUntilUtc { get; set; } = DateTime.MinValue;
    internal DateTime LastReactiveBurstEvadeUtc { get; set; } = DateTime.MinValue;
    internal List<(DateTime Utc, int Hp)> RecentHpWindow { get; } = new(16);
    internal int ConsecutiveKitesWithoutCast { get; set; }
    public DateTime LastOrbitUtc { get; set; } = DateTime.MinValue;
    public DateTime LastStutterStrafeUtc { get; set; } = DateTime.MinValue;
    public int OrbitSign { get; set; } = 1;
    public int LosSideSign { get; set; } = 1;
    public int ConsecutiveLosRepositions { get; set; }
    internal DateTime LosRepositionCooldownUntilUtc { get; set; } = DateTime.MinValue;
    public int AttacksSinceLastStrafe { get; set; }
    public int StutterStepsExecuted { get; set; }
    internal int PendingStutterSubSteps { get; set; }
    public int TickSeq { get; set; }
    public int ActionSeq { get; set; }
    public DateTime? TrackedTargetMissingSinceUtc { get; set; }
    public uint? TrackedTargetId { get; set; }
    public string TrackedTargetName { get; set; } = "";
    public NumVec2? LastKnownBossGrid { get; set; }
    public NumVec2? BossArenaOriginGrid { get; set; }
    public uint BossArenaOriginBossId { get; set; }
    public CombatStrategyProfile? SessionOverrideProfile { get; set; }
    public CombatConfigSource SessionOverrideSource { get; set; } = CombatConfigSource.DefaultFallback;
    public IReadOnlyList<CombatSkillRule>? LiveSkillBarRotation { get; set; }
    public string SessionPluginOverride { get; set; } = "";
    public bool SessionPluginExplicitlyCleared { get; set; }

    // Separated honest hazard dodge counters (reset per encounter)
    public int HazardsDodgeRequested { get; set; }
    public int HazardsDodgeDispatched { get; set; }
    public int HazardsDodgeDisplaced { get; set; }
    public int HazardsDodgedConfirmed { get; set; }
    public int HazardsDodgeFailedHit { get; set; }
    public int HazardsDodgeUnconfirmed { get; set; }
    public int WhiffPunishAttacks { get; set; }
    public int LastBossFightPlayerHp { get; set; } = -1;
    public DateTime LastModalDismissUtc { get; set; } = DateTime.MinValue;
    public int ModalDismissCount { get; set; }
    internal int ConsecutiveModalDismissAttempts { get; set; }
    internal DateTime LastWatchdogEscUtc { get; set; } = DateTime.MinValue;
    internal int ConsecutiveZeroMoveNearInteractable { get; set; }
    internal DateTime ZeroMoveStreakStartUtc { get; set; } = DateTime.MinValue;
    internal NumVec2? LastMoveCommandOriginGrid { get; set; }
    internal long LastTickVMs { get; set; }
    public int ModalWatchdogTriggers { get; set; }
    internal uint LastRollEscapeHazardId { get; set; }
    internal DateTime LastRollEscapeUtc { get; set; } = DateTime.MinValue;
    internal NumVec2? LastRollEscapeOriginGrid { get; set; }
    internal DateTime LastKiteRollUtc { get; set; } = DateTime.MinValue;
    internal NumVec2? LastKiteRollOriginGrid { get; set; }
    internal NumVec2? LastWalkEscapeOriginGrid { get; set; }
    internal DateTime LastWalkEscapeUtc { get; set; } = DateTime.MinValue;
    internal DateTime LastChilledGroundStepOffUtc { get; set; } = DateTime.MinValue;
    internal NumVec2? LastWolfFogMoveOriginGrid { get; set; }
    internal DateTime LastWolfFogMoveUtc { get; set; } = DateTime.MinValue;
    internal HashSet<uint> SeenWolfFogLungeIds { get; } = new();
    internal HashSet<uint> RolledWolfFogLungeIds { get; } = new();
    internal List<(uint Id, NumVec2 Origin, NumVec2 Direction, DateTime SpawnUtc)> ActiveWolfFogLunges { get; } = new();
    internal DateTime LastWolfFogLungeSpawnUtc { get; set; } = DateTime.MinValue;
    internal BossSafeArenaMap? SafeArenaMap { get; set; }
    internal int AzarianRailSide { get; set; } = -1;
    internal int AzarianTubeSidestepSign { get; set; } = 1;
    internal int ConsecutiveStalledWalkEscapes { get; set; }
    public int RollInFlightDedupSkips { get; set; }
    public int PreemptedMovesCount { get; set; }
    public int ServoAimAdjustments { get; set; }
    internal bool KiteHysteresisActive { get; set; }
    internal NumVec2? LastApproachOriginGrid { get; set; }
    internal float LastApproachTargetDist { get; set; } = float.PositiveInfinity;
    internal int ConsecutiveStalledApproaches { get; set; }
    internal uint ZeroDamageTargetId { get; set; }
    internal int ZeroDamageStartHp { get; set; }
    internal int ZeroDamageAttacks { get; set; }
    internal DateTime ZeroDamageFirstUtc { get; set; } = DateTime.MinValue;
    private readonly Dictionary<uint, DateTime> _sessionBlacklistedTargets = new();
    private readonly Dictionary<string, (int Hits, int TotalDamage)> _undodgedSkillHits = new(StringComparer.OrdinalIgnoreCase);
    internal DateTime EncounterStartUtc { get; set; } = DateTime.MinValue;
    internal int LastHitTrackingPlayerHp { get; set; } = -1;
    internal int EncounterTotalUndodgedHits { get; set; }
    internal int EncounterTotalDamageTaken { get; set; }
    internal int EncounterLifeFlasksUsed { get; set; }
    internal double? EncounterFirstEmptyLifeFlaskSec { get; set; }

    public void ResetEncounterHitTelemetry(int initialHp, DateTime startedUtc)
    {
        lock (_undodgedSkillHits)
            _undodgedSkillHits.Clear();
        EncounterStartUtc = startedUtc;
        LastHitTrackingPlayerHp = initialHp;
        EncounterTotalUndodgedHits = 0;
        EncounterTotalDamageTaken = 0;
        EncounterLifeFlasksUsed = 0;
        EncounterFirstEmptyLifeFlaskSec = null;
    }

    public void RecordUndodgedHit(string sourceLabel, int damageHp)
    {
        if (damageHp <= 0) return;
        var key = string.IsNullOrWhiteSpace(sourceLabel) ? "Unknown" : sourceLabel;
        EncounterTotalUndodgedHits++;
        EncounterTotalDamageTaken += damageHp;
        lock (_undodgedSkillHits)
        {
            _undodgedSkillHits.TryGetValue(key, out var cur);
            _undodgedSkillHits[key] = (cur.Hits + 1, cur.TotalDamage + damageHp);
        }
    }

    public string FormatUndodgedHitsSummary(int topN = 6)
    {
        lock (_undodgedSkillHits)
        {
            if (_undodgedSkillHits.Count == 0)
                return "无受击 (完美无伤)";
            return string.Join(" | ", _undodgedSkillHits
                .OrderByDescending(kv => kv.Value.TotalDamage)
                .ThenByDescending(kv => kv.Value.Hits)
                .Take(Math.Max(1, topN))
                .Select(kv => $"{kv.Key} x{kv.Value.Hits} (-{kv.Value.TotalDamage}HP)"));
        }
    }

    public void BlacklistTarget(uint entityId, DateTime untilUtc)
    {
        if (entityId == 0) return;
        lock (_sessionBlacklistedTargets)
            _sessionBlacklistedTargets[entityId] = untilUtc;
    }

    public bool IsTargetBlacklisted(uint entityId, DateTime nowUtc)
    {
        if (entityId == 0) return false;
        lock (_sessionBlacklistedTargets)
        {
            if (!_sessionBlacklistedTargets.TryGetValue(entityId, out var until))
                return false;
            if (nowUtc >= until)
            {
                _sessionBlacklistedTargets.Remove(entityId);
                return false;
            }
            return true;
        }
    }
    public IReadOnlyList<string> UnknownVisualTelemetryEvents => _unknownVisualTelemetry;
    public int UnknownVisualTelemetryCount => _unknownVisualTelemetry.Count;

    public CombatSessionState(long sessionId, IClock clock)
    {
        SessionId = sessionId;
        _clock = clock;
        Flasks = new SmartFlaskManager(clock);
    }

    public int AddTrace(CombatDecisionTrace trace)
    {
        _traces.Add(trace);
        if (_traces.Count > MaxTraces)
        {
            _traces.RemoveAt(0);
            for (int i = 0; i < PendingEvidence.Count; i++)
                PendingEvidence[i] = new PendingActionEvidence
                {
                    TraceIndex = PendingEvidence[i].TraceIndex - 1,
                    DecisionActionId = PendingEvidence[i].DecisionActionId,
                    AreaHash = PendingEvidence[i].AreaHash,
                    Kind = PendingEvidence[i].Kind,
                    TargetId = PendingEvidence[i].TargetId,
                    TargetHpBefore = PendingEvidence[i].TargetHpBefore,
                    HazardId = PendingEvidence[i].HazardId,
                    Forecast = PendingEvidence[i].Forecast,
                    TriggerHazard = PendingEvidence[i].TriggerHazard,
                    HazardCenter = PendingEvidence[i].HazardCenter,
                    HazardRadius = PendingEvidence[i].HazardRadius,
                    PlayerPosBefore = PendingEvidence[i].PlayerPosBefore,
                    PlayerHpBefore = PendingEvidence[i].PlayerHpBefore,
                    SkillKey = PendingEvidence[i].SkillKey,
                    SkillRole = PendingEvidence[i].SkillRole,
                    PlayerManaBefore = PendingEvidence[i].PlayerManaBefore,
                    FriendlyProjectileIdsBefore = PendingEvidence[i].FriendlyProjectileIdsBefore,
                    HasAlternativeOffensiveSkill = PendingEvidence[i].HasAlternativeOffensiveSkill,
                    HadObservedSkillBar = PendingEvidence[i].HadObservedSkillBar,
                    DispatchedAtMs = PendingEvidence[i].DispatchedAtMs,
                    DisplacedRecorded = PendingEvidence[i].DisplacedRecorded,
                    ZeroEffectEvaluated = PendingEvidence[i].ZeroEffectEvaluated,
                    Settled = PendingEvidence[i].Settled,
                };
            PendingEvidence.RemoveAll(p => p.TraceIndex < 0);
        }
        return _traces.Count - 1;
    }

    internal void UpdateTraceEvidence(int traceIndex, string evidence)
    {
        if (traceIndex >= 0 && traceIndex < _traces.Count)
            _traces[traceIndex] = _traces[traceIndex] with { SubsequentEvidence = evidence };
    }

    internal void EnqueuePendingEvidence(PendingActionEvidence item)
    {
        PendingEvidence.Add(item);
        while (PendingEvidence.Count > MaxPendingEvidence)
            PendingEvidence.RemoveAt(0);
    }

    public IReadOnlyList<CombatDecisionTrace> SnapshotTraces() => _traces.ToArray();

    internal void RecordComboAnchor(string group, uint targetId, NumVec2 grid, long nowMs, int expiryMs)
    {
        ComboAnchors.RemoveAll(a => a.Consumed || a.ExpiresAtMs <= nowMs);
        ComboAnchors.Add(new ActiveComboAnchor
        {
            SynergyGroup = group,
            TargetId = targetId,
            WorldGrid = grid,
            PlacedAtMs = nowMs,
            ExpiresAtMs = nowMs + Math.Max(500, expiryMs),
        });
        while (ComboAnchors.Count > MaxComboAnchors)
            ComboAnchors.RemoveAt(0);
    }

    internal int CountActiveComboAnchorsNear(string group, NumVec2 targetGrid, float radius, long nowMs)
    {
        ComboAnchors.RemoveAll(a => a.Consumed || a.ExpiresAtMs <= nowMs);
        int count = 0;
        for (int i = 0; i < ComboAnchors.Count; i++)
        {
            var a = ComboAnchors[i];
            if (string.Equals(a.SynergyGroup, group, StringComparison.OrdinalIgnoreCase)
                && (a.WorldGrid - targetGrid).Length() <= radius)
                count++;
        }
        return count;
    }

    internal int CountActiveComboAnchorsForTarget(string group, uint targetId, long nowMs)
    {
        ComboAnchors.RemoveAll(a => a.Consumed || a.ExpiresAtMs <= nowMs);
        int count = 0;
        for (int i = 0; i < ComboAnchors.Count; i++)
        {
            var a = ComboAnchors[i];
            if (string.Equals(a.SynergyGroup, group, StringComparison.OrdinalIgnoreCase)
                && a.TargetId == targetId)
                count++;
        }
        return count;
    }

    internal void ConsumeComboAnchorsForTarget(string group, uint targetId, long nowMs)
    {
        for (int i = 0; i < ComboAnchors.Count; i++)
        {
            var a = ComboAnchors[i];
            if (!a.Consumed && a.ExpiresAtMs > nowMs
                && string.Equals(a.SynergyGroup, group, StringComparison.OrdinalIgnoreCase)
                && a.TargetId == targetId)
                a.Consumed = true;
        }
        ComboAnchors.RemoveAll(a => a.Consumed || a.ExpiresAtMs <= nowMs);
    }

    internal bool TryGetLatestActiveComboAnchorNear(string group, NumVec2 targetGrid, float radius, long nowMs, out ActiveComboAnchor? anchor)
    {
        ComboAnchors.RemoveAll(a => a.Consumed || a.ExpiresAtMs <= nowMs);
        for (int i = ComboAnchors.Count - 1; i >= 0; i--)
        {
            var a = ComboAnchors[i];
            if (string.Equals(a.SynergyGroup, group, StringComparison.OrdinalIgnoreCase)
                && (a.WorldGrid - targetGrid).Length() <= radius)
            {
                anchor = a;
                return true;
            }
        }
        anchor = null;
        return false;
    }

    internal void ConsumeComboAnchorsNear(string group, NumVec2 targetGrid, float radius, long nowMs)
    {
        for (int i = 0; i < ComboAnchors.Count; i++)
        {
            var a = ComboAnchors[i];
            if (!a.Consumed && a.ExpiresAtMs > nowMs
                && string.Equals(a.SynergyGroup, group, StringComparison.OrdinalIgnoreCase)
                && (a.WorldGrid - targetGrid).Length() <= radius)
                a.Consumed = true;
        }
        ComboAnchors.RemoveAll(a => a.Consumed || a.ExpiresAtMs <= nowMs);
    }

    internal bool ShouldLogUnknownVisualTelemetry(uint entityId, long vMs)
        => !_unknownVisualTelemetryLastMs.TryGetValue(entityId, out var lastMs)
            || vMs < lastMs
            || (vMs - lastMs) >= 2000;

    public void RecordUnknownVisualTelemetry(uint entityId, long vMs, string entry)
    {
        _unknownVisualTelemetryLastMs[entityId] = vMs;
        _unknownVisualTelemetry.Add(entry);
        while (_unknownVisualTelemetry.Count > MaxUnknownVisualTelemetry)
            _unknownVisualTelemetry.RemoveAt(0);
    }

    public void ResetTransientEncounterState()
    {
        BossMoves.Reset();
        TrackedTargetMissingSinceUtc = null;
        TrackedTargetId = null;
        TrackedTargetName = "";
        LastKnownBossGrid = null;
        SafeArenaMap = null;
        PendingEvidence.Clear();
        ComboAnchors.Clear();
        HazardsDodgeRequested = 0;
        HazardsDodgeDispatched = 0;
        HazardsDodgeDisplaced = 0;
        HazardsDodgedConfirmed = 0;
        HazardsDodgeFailedHit = 0;
        HazardsDodgeUnconfirmed = 0;
        WhiffPunishAttacks = 0;
        ConsecutiveLosRepositions = 0;
        LosRepositionCooldownUntilUtc = DateTime.MinValue;
        AttacksSinceLastStrafe = 0;
        LastStutterStrafeUtc = DateTime.MinValue;
        StutterStepsExecuted = 0;
        PendingStutterSubSteps = 0;
        LastBossFightPlayerHp = -1;
        LastModalDismissUtc = DateTime.MinValue;
        CastLockUntilUtc = DateTime.MinValue;
        LastReactiveBurstEvadeUtc = DateTime.MinValue;
        RecentHpWindow.Clear();
        ConsecutiveKitesWithoutCast = 0;
        ModalDismissCount = 0;
        ConsecutiveModalDismissAttempts = 0;
        LastWatchdogEscUtc = DateTime.MinValue;
        ConsecutiveZeroMoveNearInteractable = 0;
        ZeroMoveStreakStartUtc = DateTime.MinValue;
        LastMoveCommandOriginGrid = null;
        ModalWatchdogTriggers = 0;
        LastRollEscapeHazardId = 0;
        LastRollEscapeUtc = DateTime.MinValue;
        LastRollEscapeOriginGrid = null;
        LastWalkEscapeOriginGrid = null;
        LastWalkEscapeUtc = DateTime.MinValue;
        LastChilledGroundStepOffUtc = DateTime.MinValue;
        LastWolfFogMoveOriginGrid = null;
        LastWolfFogMoveUtc = DateTime.MinValue;
        SeenWolfFogLungeIds.Clear();
        RolledWolfFogLungeIds.Clear();
        ActiveWolfFogLunges.Clear();
        LastWolfFogLungeSpawnUtc = DateTime.MinValue;
        SafeArenaMap = null;
        AzarianRailSide = -1;
        AzarianTubeSidestepSign = 1;
        ConsecutiveStalledWalkEscapes = 0;
        RollInFlightDedupSkips = 0;
        PreemptedMovesCount = 0;
        ServoAimAdjustments = 0;
        KiteHysteresisActive = false;
        LastApproachOriginGrid = null;
        LastApproachTargetDist = float.PositiveInfinity;
        ConsecutiveStalledApproaches = 0;
        ZeroDamageTargetId = 0;
        ZeroDamageStartHp = 0;
        ZeroDamageAttacks = 0;
        ZeroDamageFirstUtc = DateTime.MinValue;
        // Keep _sessionBlacklistedTargets across encounters within the same zone so
        // WorldQueryApi.findMonsters and RunEncounterLoop stop re-engaging unawakened targets.
        _unknownVisualTelemetry.Clear();
        _unknownVisualTelemetryLastMs.Clear();
    }

    public void OnZoneChangedOrDeath(uint newAreaHash)
    {
        if (newAreaHash != 0 && LastObservedAreaHash != 0 && newAreaHash != LastObservedAreaHash)
            ConfirmedWorkingSkillKeys.Clear();
        if (newAreaHash != 0)
            LastObservedAreaHash = newAreaHash;
        BossMoves.Reset();
        Velocity.Clear();
        SeenAliveEnemyIds.Clear();
        ConfirmedDeadEnemyIds.Clear();
        LastSeenEnemyHp.Clear();
        TrackedTargetMissingSinceUtc = null;
        TrackedTargetId = null;
        TrackedTargetName = "";
        LastKnownBossGrid = null;
        SafeArenaMap = null;
        PendingEvidence.Clear();
        ComboAnchors.Clear();
        LastBossFightPlayerHp = -1;
        _unknownVisualTelemetryLastMs.Clear();
        SkillZeroEffectStreak.Clear();
        SkillMaskedUntilUtc.Clear();
        MaskedSkillSkipCount = 0;
        EmptyFlaskSuppressCount = 0;
        LastLifeFlaskCheckUtc = DateTime.MinValue;
        LastLifeFlaskHpBefore = 0;
        ConsecutiveEmptyLifeFlaskUses = 0;
        EmptyLifeFlaskUntilUtc = DateTime.MinValue;
        ConsecutiveLosRepositions = 0;
        LosRepositionCooldownUntilUtc = DateTime.MinValue;
        AttacksSinceLastStrafe = 0;
        LastStutterStrafeUtc = DateTime.MinValue;
        StutterStepsExecuted = 0;
        PendingStutterSubSteps = 0;
        LastApproachOriginGrid = null;
        LastApproachTargetDist = float.PositiveInfinity;
        ConsecutiveStalledApproaches = 0;
        LastModalDismissUtc = DateTime.MinValue;
        CastLockUntilUtc = DateTime.MinValue;
        LastReactiveBurstEvadeUtc = DateTime.MinValue;
        RecentHpWindow.Clear();
        ConsecutiveKitesWithoutCast = 0;
        LastWatchdogEscUtc = DateTime.MinValue;
        ConsecutiveZeroMoveNearInteractable = 0;
        ZeroMoveStreakStartUtc = DateTime.MinValue;
        LastMoveCommandOriginGrid = null;
        LastRollEscapeHazardId = 0;
        LastRollEscapeUtc = DateTime.MinValue;
        LastRollEscapeOriginGrid = null;
        LastWalkEscapeOriginGrid = null;
        LastWalkEscapeUtc = DateTime.MinValue;
        LastChilledGroundStepOffUtc = DateTime.MinValue;
        LastWolfFogMoveOriginGrid = null;
        LastWolfFogMoveUtc = DateTime.MinValue;
        SeenWolfFogLungeIds.Clear();
        RolledWolfFogLungeIds.Clear();
        ActiveWolfFogLunges.Clear();
        LastWolfFogLungeSpawnUtc = DateTime.MinValue;
        SafeArenaMap = null;
        AzarianRailSide = -1;
        AzarianTubeSidestepSign = 1;
        ConsecutiveStalledWalkEscapes = 0;
        KiteHysteresisActive = false;
        lock (_sessionBlacklistedTargets)
            _sessionBlacklistedTargets.Clear();
    }
}

/// <summary>
/// Single unified Trinity-inspired combat decision, routine, plugin, skill-bar verification,
/// execution-feedback, and closed-loop evidence engine shared by campaign scripts (<c>CombatApi</c>),
/// navigation encounters (<c>NavApi</c>), <c>StrategyRunner</c> (<c>ModularCombatRoutine</c>),
/// and Web endpoints.
/// </summary>
public sealed class UnifiedCombatService
{
    private const ushort DodgeRollVk = 0x20;
    private const ushort EscapeVk = 0x1B; // VK_ESCAPE: closed-loop modal overlay dismissal
    private const ushort ShiftAttackInPlaceVk = 0xA0; // VK_LSHIFT: forces PoE2 Attack-In-Place for ranged casts
    private const int MissingBossGraceMs = 1200;
    private const int MaxSkillBarAgeMs = 5000;

    /// <summary>
    /// Data-driven table of bosses that enter a low-HP scripted execution lock requiring
    /// an ally/finisher NPC interaction (e.g. Act 2 Jamanra P2 at 1% HP with Sekhema Asala).
    /// </summary>
    public static readonly IReadOnlyList<ScriptedBossExecutionSpec> ScriptedBossExecutions =
    [
        new ScriptedBossExecutionSpec(
            AreaPattern: "G2_12|G2_12_2",
            BossMetadataToken: "PerennialKing",
            MaxHpFraction: 0.015f,
            FinisherNpcPattern: "MarakethMatriarchDreadnought",
            MaxFinisherDistance: 240f),
    ];

    internal static bool TryMatchScriptedBossExecution(
        ScriptGameSnapshot snap,
        in Poe2Live.EntityDot boss,
        out ScriptedBossExecutionSpec matchedSpec,
        out Poe2Live.EntityDot finisherNpc)
    {
        matchedSpec = default!;
        finisherNpc = default;
        if (boss.HpMax <= 0 || boss.HpCur <= 0 || string.IsNullOrEmpty(boss.Metadata))
            return false;

        var areaCode = (snap.AreaCode ?? "").Trim();
        if (areaCode.StartsWith("C_", StringComparison.OrdinalIgnoreCase))
            areaCode = areaCode[2..];
        var hpFraction = (float)boss.HpCur / boss.HpMax;

        for (int i = 0; i < ScriptedBossExecutions.Count; i++)
        {
            var entry = ScriptedBossExecutions[i];
            if (!HtnMissionPlanner.ZoneMatches(areaCode, entry.AreaPattern))
                continue;
            if (!boss.Metadata.Contains(entry.BossMetadataToken, StringComparison.OrdinalIgnoreCase))
                continue;
            if (hpFraction > entry.MaxHpFraction)
                continue;

            Poe2Live.EntityDot? nearestFinisher = null;
            float bestDist = float.MaxValue;
            for (int e = 0; e < snap.Entities.Count; e++)
            {
                var ent = snap.Entities[e];
                if (ent.Id == boss.Id || !ent.IsTargetable || string.IsNullOrEmpty(ent.Metadata))
                    continue;
                if (!HtnMissionPlanner.PatternMatches(ent.Metadata, entry.FinisherNpcPattern))
                    continue;
                var d = (ent.Grid - snap.PlayerGrid).Length();
                if (d <= entry.MaxFinisherDistance && d < bestDist)
                {
                    bestDist = d;
                    nearestFinisher = ent;
                }
            }

            if (nearestFinisher is { } foundFinisher)
            {
                matchedSpec = entry;
                finisherNpc = foundFinisher;
                return true;
            }
        }

        return false;
    }

    private readonly CombatConfigHub _hub;
    private readonly IClock _clock;

    public CombatConfigHub Hub => _hub;

    public UnifiedCombatService(CombatConfigHub hub, IClock? clock = null)
    {
        _hub = hub;
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>
    /// Resolves the effective combat profile honoring explicit persisted mode and priority:
    /// Hub ManualLocked &gt; Session ManualOverride &gt; Session BuildRecommendation (AutoRecommend) &gt; Hub Active/Default.
    /// </summary>
    public CombatStrategyProfile ResolveEffectiveProfile(
        CombatSessionState session,
        out int configVersion,
        out CombatConfigSource source,
        out string activePlugin)
    {
        var hubProfile = _hub.ResolveActiveProfile(out configVersion, out var hubSource);
        CombatStrategyProfile resolved;

        if (_hub.Mode == CombatConfigMode.ManualLocked || hubSource == CombatConfigSource.ManualOverride)
        {
            resolved = hubProfile;
            source = CombatConfigSource.ManualOverride;
        }
        else if (session.SessionOverrideProfile is not null)
        {
            resolved = session.SessionOverrideProfile;
            source = session.SessionOverrideSource;
        }
        else
        {
            resolved = hubProfile;
            source = hubSource;
        }

        if (session.SessionPluginExplicitlyCleared)
            activePlugin = "";
        else if (!string.IsNullOrWhiteSpace(session.SessionPluginOverride))
            activePlugin = session.SessionPluginOverride;
        else if (_hub.PluginDisabled)
            activePlugin = "";
        else
            activePlugin = resolved.CustomPluginName ?? "";

        if (session.LiveSkillBarRotation is { Count: > 0 } liveRot)
        {
            resolved = new CombatStrategyProfile
            {
                Id = resolved.Id,
                Name = resolved.Name,
                NameZh = resolved.NameZh,
                Archetype = resolved.Archetype,
                ClassName = resolved.ClassName,
                BuildProfileId = resolved.BuildProfileId,
                CustomPluginName = activePlugin,
                Range = resolved.Range,
                Evasion = resolved.Evasion,
                Flasks = resolved.Flasks,
                Progression = resolved.Progression,
                Rotation = liveRot.ToList(),
            };
        }

        return resolved;
    }

    /// <summary>
    /// Evaluates every rule in <paramref name="profile"/> against runtime-agnostic
    /// <see cref="SkillSlotDescriptor"/> observations (when provided by <see cref="ISkillBarProvider"/>),
    /// explicit trusted profile config, cooldowns, resources, and range.
    /// Never assumes unknown skills are linear projectiles with hardcoded speed 68, and never treats
    /// empty or movement slots as basic attacks.
    /// </summary>
    public static IReadOnlyList<VerifiedSkillSlot> EvaluateSkillBar(
        CombatStrategyProfile profile,
        IReadOnlyDictionary<string, SkillSlotDescriptor>? observedBar,
        CombatSessionState session,
        float manaPct,
        int enemyCount,
        float targetDist,
        bool targetIsBossOrRare,
        DateTime now,
        MinionSnapshotInfo? minions = null)
    {
        var list = new List<VerifiedSkillSlot>(profile.Rotation.Count);
        foreach (var r in profile.Rotation)
        {
            list.Add(EvaluateSingleSkillRule(r, observedBar, session, manaPct, enemyCount, targetDist, targetIsBossOrRare, now, minions));
        }
        return list;
    }

    private static VerifiedSkillSlot EvaluateSingleSkillRule(
        CombatSkillRule r,
        IReadOnlyDictionary<string, SkillSlotDescriptor>? observedBar,
        CombatSessionState session,
        float manaPct,
        int enemyCount,
        float targetDist,
        bool targetIsBossOrRare,
        DateTime now,
        MinionSnapshotInfo? minions = null)
    {
        if (!r.Enabled)
        {
            return new VerifiedSkillSlot(r, SkillBindingState.Empty, "rule_disabled", r.MaxRange, 0f, false, false, false,
                SkillDeliveryKind.Unknown, SkillBindingSource.ProfileConfig, SkillConfirmationState.Configured, r.Name);
        }

        var cat = (r.SkillCategory ?? "").Trim();
        var isCurseOrCommand = cat.Equals("Curse", StringComparison.OrdinalIgnoreCase)
            || cat.Equals("MinionCommand", StringComparison.OrdinalIgnoreCase);
        var isOffering = cat.Equals("Offering", StringComparison.OrdinalIgnoreCase) || r.RequiresMinionSacrifice;

        if (observedBar is not null)
        {
            if (!observedBar.TryGetValue(r.Key, out var slot) || slot.IsEmpty || !slot.Equipped || !string.IsNullOrEmpty(slot.BlockedReason))
            {
                var emptyReason = isCurseOrCommand
                    ? "empty_or_unowned_skill_slot"
                    : isOffering
                        ? "no_legal_sacrifice_target"
                        : (!string.IsNullOrEmpty(slot?.BlockedReason) ? slot.BlockedReason : $"slot_empty:{r.Key}");
                return new VerifiedSkillSlot(r, SkillBindingState.Empty,
                    emptyReason,
                    r.MaxRange, 0f, false, false, false,
                    SkillDeliveryKind.Unknown, SkillBindingSource.ObservedOrSimulatedBar, SkillConfirmationState.Conflict, slot?.SkillId ?? "");
            }

            if (slot.DeliveryKind == SkillDeliveryKind.Movement)
            {
                return new VerifiedSkillSlot(r, SkillBindingState.MovementSkill, $"movement_skill_on_{r.Key}:{slot.SkillId}",
                    slot.Range, 0f, false, false, true,
                    SkillDeliveryKind.Movement, slot.BindingSource, SkillConfirmationState.Conflict, slot.SkillId);
            }

            // Check staleness of observed bar
            var isStale = slot.ObservedAtUtc is { } obsAt && (now - obsAt).TotalMilliseconds > MaxSkillBarAgeMs;
            var effDelivery = isStale ? SkillDeliveryKind.Unknown : slot.DeliveryKind;
            var effProjSpeed = (!isStale && effDelivery == SkillDeliveryKind.LinearProjectile) ? slot.ProjectileSpeed : 0f;
            var effConf = isStale ? SkillConfirmationState.Stale : slot.ConfirmationState;
            var effRange = slot.Range > 0f ? slot.Range : r.MaxRange;

            if (!CheckMinionCategoryGuards(r, minions, out var minionBlockReason))
            {
                return new VerifiedSkillSlot(
                    r, SkillBindingState.Unknown, minionBlockReason, effRange, effProjSpeed,
                    IsProjectile: effDelivery == SkillDeliveryKind.LinearProjectile && effProjSpeed > 1f,
                    IsGroundAoE: effDelivery == SkillDeliveryKind.GroundAoE,
                    IsMovementSkill: false,
                    DeliveryKind: effDelivery,
                    BindingSource: slot.BindingSource,
                    ConfirmationState: effConf,
                    SkillId: slot.SkillId);
            }

            var state = CheckCommonSkillGuards(r, session, manaPct, enemyCount, targetDist, targetIsBossOrRare, now, effRange, out var reason);
            var finalState = state == SkillBindingState.RecommendedUnverified
                ? (isStale ? SkillBindingState.RecommendedUnverified : SkillBindingState.Confirmed)
                : state;

            return new VerifiedSkillSlot(
                r, finalState, reason, effRange, effProjSpeed,
                IsProjectile: effDelivery == SkillDeliveryKind.LinearProjectile && effProjSpeed > 1f,
                IsGroundAoE: effDelivery == SkillDeliveryKind.GroundAoE,
                IsMovementSkill: false,
                DeliveryKind: effDelivery,
                BindingSource: slot.BindingSource,
                ConfirmationState: effConf,
                SkillId: slot.SkillId);
        }

        // No runtime skill bar provider available:
        // 1) Respect explicit Movement delivery -> never cast as attack
        if (r.DeliveryKind == SkillDeliveryKind.Movement || r.Role.Equals("movement", StringComparison.OrdinalIgnoreCase))
        {
            return new VerifiedSkillSlot(r, SkillBindingState.MovementSkill, $"movement_rule_on_{r.Key}:{r.Name}",
                r.MaxRange, 0f, false, false, true,
                SkillDeliveryKind.Movement, SkillBindingSource.ProfileConfig, SkillConfirmationState.Configured, r.Name);
        }

        // 1b) Invalid Action Masking for unverified live skill slots that repeatedly produced zero effect
        if (session.SkillMaskedUntilUtc.TryGetValue(r.Key, out var maskUntil))
        {
            if (now < maskUntil)
            {
                session.MaskedSkillSkipCount++;
                return new VerifiedSkillSlot(
                    r,
                    SkillBindingState.OnCooldown,
                    "masked_zero_effect_slot",
                    r.MaxRange,
                    0f,
                    IsProjectile: false,
                    IsGroundAoE: false,
                    IsMovementSkill: false,
                    DeliveryKind: r.DeliveryKind,
                    BindingSource: SkillBindingSource.Unknown,
                    ConfirmationState: SkillConfirmationState.Unknown,
                    SkillId: r.Name);
            }
            session.SkillMaskedUntilUtc.Remove(r.Key);
            session.SkillZeroEffectStreak[r.Key] = 0;
        }

        // 2) If profile explicitly declares trusted DeliveryKind != Unknown, use it;
        //    if Unknown, DO NOT invent projectile lead (IsProjectile = false, ProjectileSpeed = 0)!
        var configuredDelivery = r.DeliveryKind;
        var hasTrustedDelivery = configuredDelivery != SkillDeliveryKind.Unknown;
        var projSpeed = (configuredDelivery == SkillDeliveryKind.LinearProjectile && r.ProjectileSpeed > 1f) ? r.ProjectileSpeed : 0f;

        if (!CheckMinionCategoryGuards(r, minions, out var unobsMinionBlockReason))
        {
            return new VerifiedSkillSlot(
                r,
                SkillBindingState.Unknown,
                unobsMinionBlockReason,
                r.MaxRange,
                projSpeed,
                IsProjectile: configuredDelivery == SkillDeliveryKind.LinearProjectile && projSpeed > 1f,
                IsGroundAoE: configuredDelivery == SkillDeliveryKind.GroundAoE,
                IsMovementSkill: false,
                DeliveryKind: configuredDelivery,
                BindingSource: hasTrustedDelivery ? SkillBindingSource.ProfileConfig : SkillBindingSource.Unknown,
                ConfirmationState: hasTrustedDelivery ? SkillConfirmationState.Configured : SkillConfirmationState.Unknown,
                SkillId: r.Name);
        }

        var guardState = CheckCommonSkillGuards(r, session, manaPct, enemyCount, targetDist, targetIsBossOrRare, now, r.MaxRange, out var guardReason);

        return new VerifiedSkillSlot(
            r,
            guardState,
            guardReason,
            r.MaxRange,
            projSpeed,
            IsProjectile: configuredDelivery == SkillDeliveryKind.LinearProjectile && projSpeed > 1f,
            IsGroundAoE: configuredDelivery == SkillDeliveryKind.GroundAoE,
            IsMovementSkill: false,
            DeliveryKind: configuredDelivery,
            BindingSource: hasTrustedDelivery ? SkillBindingSource.ProfileConfig : SkillBindingSource.Unknown,
            ConfirmationState: hasTrustedDelivery ? SkillConfirmationState.Configured : SkillConfirmationState.Unknown,
            SkillId: r.Name);
    }

    private static bool CheckMinionCategoryGuards(CombatSkillRule r, MinionSnapshotInfo? minions, out string blockReason)
    {
        var cat = (r.SkillCategory ?? "").Trim();
        var isPersistentSummon = cat.Equals("PersistentSummon", StringComparison.OrdinalIgnoreCase);
        var isOffering = cat.Equals("Offering", StringComparison.OrdinalIgnoreCase) || r.RequiresMinionSacrifice;
        var isMinionCommand = cat.Equals("MinionCommand", StringComparison.OrdinalIgnoreCase);

        if (isPersistentSummon && r.DoNotRecastWhilePersistentActive)
        {
            if (minions is null || string.Equals(minions.ObservationState, "Unknown", StringComparison.OrdinalIgnoreCase))
            {
                blockReason = "minion_state_unknown_no_recast";
                return false;
            }
            if (minions.ActivePersistentCount > 0
                && (minions.PlannedPersistentCap <= 0
                    || minions.ActivePersistentCount >= minions.PlannedPersistentCap
                    || (minions.ActivePersistentCount + minions.DeadRespawningCount) >= minions.PlannedPersistentCap))
            {
                blockReason = "persistent_minions_already_active";
                return false;
            }
            if (minions.ActivePersistentCount == 0 && minions.DeadRespawningCount > 0)
            {
                blockReason = "persistent_minions_respawning";
                return false;
            }
            if (minions.PlannedPersistentCap <= 0)
            {
                blockReason = "no_persistent_minion_cap";
                return false;
            }
        }
        else if (r.DoNotRecastWhilePersistentActive
                 && minions is { ActivePersistentCount: > 0 }
                 && (minions.PlannedPersistentCap <= 0 || minions.ActivePersistentCount >= minions.PlannedPersistentCap))
        {
            blockReason = "persistent_minions_already_active";
            return false;
        }

        if (isOffering)
        {
            var requiredAlive = Math.Max(1, r.MinAliveMinions);
            var hasLegalSacrifice = minions is { OwnerVerified: true }
                && !string.Equals(minions.ObservationState, "Unknown", StringComparison.OrdinalIgnoreCase)
                && (minions.ActivePersistentCount + minions.ActiveTemporaryCount) >= requiredAlive;
            if (!hasLegalSacrifice)
            {
                blockReason = "no_legal_sacrifice_target";
                return false;
            }
        }

        if (isMinionCommand)
        {
            var minNeeded = Math.Max(0, r.MinAliveMinions);
            if (minions is not null && !string.Equals(minions.ObservationState, "Unknown", StringComparison.OrdinalIgnoreCase))
            {
                var aliveOwned = minions.OwnerVerified
                    ? (minions.ActivePersistentCount + minions.ActiveTemporaryCount)
                    : 0;
                if (aliveOwned < Math.Max(1, minNeeded))
                {
                    blockReason = "no_alive_minion_for_command";
                    return false;
                }
            }
            else if (minNeeded > 0)
            {
                blockReason = "no_alive_minion_for_command";
                return false;
            }
        }

        if (r.RequiresCorpse)
        {
            if (minions is null || minions.CorpsesNearby <= 0)
            {
                blockReason = "no_corpse_nearby";
                return false;
            }
        }

        if (!isOffering && !isMinionCommand && r.MinAliveMinions > 0)
        {
            var enoughAlive = minions is { OwnerVerified: true }
                && !string.Equals(minions.ObservationState, "Unknown", StringComparison.OrdinalIgnoreCase)
                && (minions.ActivePersistentCount + minions.ActiveTemporaryCount) >= r.MinAliveMinions;
            if (!enoughAlive)
            {
                blockReason = "insufficient_alive_minions";
                return false;
            }
        }

        blockReason = "";
        return true;
    }

    private static bool IsTargetDebuffAlreadyActive(in Poe2Live.EntityDot target, VerifiedSkillSlot skill)
    {
        if (target.Buffs is not { Count: > 0 })
            return false;
        if (MatchesSkillToken(skill, "contagion"))
            return target.HasActiveBuffWithMinRemaining("contagion", 1.2f);
        if (MatchesSkillToken(skill, "curse", "despair", "flammability", "conductivity", "hypothermia", "enfeeble", "temporal_chains", "vulnerability"))
            return target.HasActiveBuffWithMinRemaining("curse", 1.2f);
        return false;
    }

    private readonly record struct EffectiveSynergyInfo(
        string Group,
        string Role,
        int MinSetups,
        int MaxSetups,
        int ExpiryMs,
        float MinDist,
        float MaxDist,
        bool SameTargetOnly,
        float AnchorRadius);

    private static bool MatchesSkillToken(VerifiedSkillSlot vs, params string[] tokens)
    {
        for (int i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i];
            if ((!string.IsNullOrEmpty(vs.Rule.Name) && vs.Rule.Name.Contains(token, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrEmpty(vs.SkillId) && vs.SkillId.Contains(token, StringComparison.OrdinalIgnoreCase)))
                return true;
        }
        return false;
    }

    private static bool IsFlameWallSkill(VerifiedSkillSlot vs)
        => MatchesSkillToken(vs, "flame_wall", "flame wall", "烈焰之牆", "烈焰之墙", "烈炎之牆", "火焰之牆", "火焰之墙");

    private static bool IsSniperGasCommandSkill(VerifiedSkillSlot vs)
        => !string.Equals(vs.Rule.SkillCategory, "PersistentSummon", StringComparison.OrdinalIgnoreCase)
           && !vs.Rule.DoNotRecastWhilePersistentActive
           && (MatchesSkillToken(vs, "gas_arrow", "gas arrow", "skeletal_sniper", "skeletal sniper",
                   "骷髏狙擊手", "骷髅狙击手", "魔侍神射手", "毒氣箭矢", "毒气箭矢")
               || (string.Equals(vs.Rule.SkillCategory, "MinionCommand", StringComparison.OrdinalIgnoreCase)
                   && MatchesSkillToken(vs, "sniper", "gas")));

    private static EffectiveSynergyInfo ResolveEffectiveSynergy(
        VerifiedSkillSlot vs,
        bool hasContagionPair,
        bool hasSpearGasPair,
        bool hasFlameGasPair = false)
    {
        if (!string.IsNullOrWhiteSpace(vs.Rule.SynergyGroup)
            && !string.Equals(vs.Rule.SynergyRole, "None", StringComparison.OrdinalIgnoreCase))
        {
            var grp = vs.Rule.SynergyGroup;
            var sameTarget = grp.Contains("contagion", StringComparison.OrdinalIgnoreCase)
                || grp.Contains("ed_", StringComparison.OrdinalIgnoreCase);
            var radius = grp.Contains("flame", StringComparison.OrdinalIgnoreCase)
                && grp.Contains("gas", StringComparison.OrdinalIgnoreCase)
                ? 8.0f
                : (grp.Contains("spear", StringComparison.OrdinalIgnoreCase)
                    || grp.Contains("gas", StringComparison.OrdinalIgnoreCase)
                    ? 9.5f
                    : 11.5f);
            return new EffectiveSynergyInfo(
                Group: grp,
                Role: vs.Rule.SynergyRole,
                MinSetups: vs.Rule.SynergyMinSetups,
                MaxSetups: vs.Rule.SynergyMaxSetups > 0 ? vs.Rule.SynergyMaxSetups : 1,
                ExpiryMs: vs.Rule.SynergyExpiryMs > 0 ? vs.Rule.SynergyExpiryMs : 6000,
                MinDist: vs.Rule.SynergyMinDist,
                MaxDist: vs.Rule.SynergyMaxDist,
                SameTargetOnly: sameTarget,
                AnchorRadius: radius);
        }

        if (hasContagionPair)
        {
            if (MatchesSkillToken(vs, "contagion"))
                return new EffectiveSynergyInfo("witch_ed_contagion", "Setup", 1, 1, 5000, 0f, vs.EffectiveRange, SameTargetOnly: true, AnchorRadius: 11.5f);
            if (MatchesSkillToken(vs, "essence_drain", "essence drain"))
                return new EffectiveSynergyInfo("witch_ed_contagion", "Consume", 1, 1, 5000, 0f, vs.EffectiveRange, SameTargetOnly: true, AnchorRadius: 11.5f);
        }

        if (hasFlameGasPair)
        {
            if (IsFlameWallSkill(vs))
                return new EffectiveSynergyInfo("witch_flame_gas", "Setup", 1, 1, 4500, 0f, vs.EffectiveRange, SameTargetOnly: false, AnchorRadius: 8.0f);
            if (IsSniperGasCommandSkill(vs))
                return new EffectiveSynergyInfo("witch_flame_gas", "Trigger", 1, 1, 4500, 0f, vs.EffectiveRange, SameTargetOnly: false, AnchorRadius: 8.0f);
        }

        if (hasSpearGasPair)
        {
            if (MatchesSkillToken(vs, "explosive_spear", "explosive spear"))
                return new EffectiveSynergyInfo("witch_spear_gas", "Setup", 1, 1, 2500, 0f, vs.EffectiveRange, SameTargetOnly: false, AnchorRadius: 9.5f);
            if (MatchesSkillToken(vs, "gas_arrow", "gas arrow")
                || (string.Equals(vs.Rule.SkillCategory, "MinionCommand", StringComparison.OrdinalIgnoreCase) && MatchesSkillToken(vs, "sniper", "gas")))
                return new EffectiveSynergyInfo("witch_spear_gas", "Consume", 1, 1, 2500, 0f, vs.EffectiveRange, SameTargetOnly: false, AnchorRadius: 9.5f);
        }

        return default;
    }

    private static SkillBindingState CheckCommonSkillGuards(
        CombatSkillRule r,
        CombatSessionState session,
        float manaPct,
        int enemyCount,
        float targetDist,
        bool targetIsBossOrRare,
        DateTime now,
        float effectiveRange,
        out string reason,
        bool ignoreTargetFilters = false)
    {
        if (!ignoreTargetFilters && r.BossOrRareOnly && !targetIsBossOrRare)
        {
            reason = "boss_or_rare_only";
            return SkillBindingState.Unknown;
        }
        if (!ignoreTargetFilters && r.MinTargets > 1 && enemyCount < r.MinTargets)
        {
            reason = $"min_targets:{enemyCount}<{r.MinTargets}";
            return SkillBindingState.Unknown;
        }
        if (r.MinManaPct > 0 && manaPct < r.MinManaPct)
        {
            reason = $"insufficient_mana:{manaPct:F0}%<{r.MinManaPct:F0}%";
            return SkillBindingState.InsufficientMana;
        }
        var isTargetlessBuff = r.Role.Equals("buff", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(r.SkillCategory, "Curse", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(r.SkillCategory, "MinionCommand", StringComparison.OrdinalIgnoreCase);
        if (!isTargetlessBuff && targetDist > effectiveRange)
        {
            reason = $"out_of_range:{targetDist:F1}>{effectiveRange:F1}";
            return SkillBindingState.OutOfRange;
        }
        if (session.SkillRetryAfterUtc.TryGetValue(r.Key, out var retryAt) && now < retryAt)
        {
            reason = "dispatch_retry_backoff";
            return SkillBindingState.OnCooldown;
        }
        if (r.CooldownMs > 0 && session.SkillLastUsedUtc.TryGetValue(r.Key, out var last)
            && (now - last).TotalMilliseconds < r.CooldownMs)
        {
            reason = "on_cooldown";
            return SkillBindingState.OnCooldown;
        }
        reason = "ready";
        return SkillBindingState.RecommendedUnverified;
    }

    /// <summary>
    /// Executes ONE unified decision tick using one frozen snapshot, one virtual clock timestamp,
    /// and one resolved config version. Settles closed-loop evidence from previous actions before deciding.
    /// </summary>
    public CombatTickOutcome EvaluateSingleTick(
        ScriptGameSnapshot snap,
        WorldModel world,
        InputArbiter arbiter,
        CombatEngagementSpec spec,
        CombatSessionState session,
        IScriptRuntime runtime,
        bool dryRun,
        bool disableAutoFlask,
        CancellationToken ct,
        Func<string, bool>? ensureFocused = null,
        Action<string>? log = null,
        long sessionStartEpochMs = 0)
    {
        ct.ThrowIfCancellationRequested();
        var now = _clock.UtcNow;
        var vMs = runtime is StrictCombatSimulator scs ? scs.VirtualElapsedMs : (long)(now - DateTime.UnixEpoch).TotalMilliseconds - sessionStartEpochMs;
        var snapshotAgeMs = snap.CapturedAtUtc.HasValue
            ? Math.Max(0, (int)Math.Round((now - snap.CapturedAtUtc.Value).TotalMilliseconds))
            : -1; // Explicitly unknown when runtime does not stamp capture time

        // Zone change detection: clear transient entity/hazard state to prevent ID reuse collisions
        if (session.LastObservedAreaHash != 0 && snap.AreaHash != 0 && snap.AreaHash != session.LastObservedAreaHash)
        {
            _hub.ClearTransientSafetyState(session.LastObservedAreaHash);
            session.OnZoneChangedOrDeath(snap.AreaHash);
        }
        else if (snap.AreaHash != 0)
        {
            session.LastObservedAreaHash = snap.AreaHash;
        }

        // Character owner switch detection: clear transient combo/cooldown state to guarantee cross-character isolation
        if (snap.Minions is { OwnerCharacterId.Length: > 0 } minInfo)
        {
            if (!string.IsNullOrEmpty(session.LastObservedOwnerCharacterId)
                && !string.Equals(session.LastObservedOwnerCharacterId, minInfo.OwnerCharacterId, StringComparison.OrdinalIgnoreCase))
            {
                session.ComboAnchors.Clear();
                session.SkillLastUsedUtc.Clear();
                session.SkillRetryAfterUtc.Clear();
                session.SkillZeroEffectStreak.Clear();
                session.SkillMaskedUntilUtc.Clear();
                session.ConfirmedWorkingSkillKeys.Clear();
            }
            session.LastObservedOwnerCharacterId = minInfo.OwnerCharacterId;
        }

        // Settle closed-loop evidence for previously dispatched actions
        var intentSink = runtime as ISimActionIntentSink;
        SettlePendingEvidence(snap, world, session, intentSink, vMs, now);

        session.TickSeq++;

        var profile = ResolveEffectiveProfile(session, out var cfgVer, out var cfgSource, out var activePlugin);
        var routineName = $"TrinityUnified:{profile.Archetype}:{profile.Id}";
        var candidates = new List<CombatCandidateRecord>(10);
        var observedBar = (runtime as ISkillBarProvider)?.GetSkillBarDescriptors();

        CombatTickOutcome Finish(
            bool handled,
            CombatDecisionKind kind,
            CombatEncounterOutcome encOutcome,
            string chosenKey,
            string chosenReason,
            string moveInitiator,
            uint? targetId,
            string targetName,
            float targetDist,
            ActionDispatchResult? dispatch,
            string hazardState,
            int sleepMs = 65,
            bool moved = false,
            bool castAccepted = false,
            bool usedBasic = false,
            bool dodged = false,
            PendingActionEvidence? pending = null)
        {
            var trace = new CombatDecisionTrace(
                TickSeq: session.TickSeq,
                VirtualMs: vMs,
                SessionId: session.SessionId,
                Caller: spec.Caller,
                ProfileId: profile.Id,
                ConfigVersion: cfgVer,
                RoutineName: routineName,
                PluginName: activePlugin,
                BindingSource: cfgSource,
                SnapshotAgeMs: snapshotAgeMs,
                PrimaryTargetId: targetId,
                PrimaryTargetName: targetName,
                PrimaryTargetDist: MathF.Round(targetDist, 2),
                ChosenKind: kind,
                ChosenKey: chosenKey,
                ChosenReason: chosenReason,
                MovementInitiator: moveInitiator,
                Candidates: candidates,
                Dispatch: dispatch,
                HazardState: hazardState);
            var idx = session.AddTrace(trace);
            if (pending is not null)
            {
                session.EnqueuePendingEvidence(new PendingActionEvidence
                {
                    TraceIndex = idx,
                    DecisionActionId = pending.DecisionActionId,
                    AreaHash = snap.AreaHash,
                    Kind = pending.Kind,
                    TargetId = pending.TargetId,
                    TargetHpBefore = pending.TargetHpBefore,
                    HazardId = pending.HazardId,
                    Forecast = pending.Forecast,
                    TriggerHazard = pending.TriggerHazard,
                    HazardCenter = pending.HazardCenter,
                    HazardRadius = pending.HazardRadius,
                    PlayerPosBefore = pending.PlayerPosBefore,
                    PlayerHpBefore = pending.PlayerHpBefore,
                    SkillKey = pending.SkillKey,
                    SkillRole = pending.SkillRole,
                    PlayerManaBefore = pending.PlayerManaBefore,
                    FriendlyProjectileIdsBefore = pending.FriendlyProjectileIdsBefore,
                    HasAlternativeOffensiveSkill = pending.HasAlternativeOffensiveSkill,
                    HadObservedSkillBar = pending.HadObservedSkillBar,
                    DispatchedAtMs = vMs,
                });
            }
            return new CombatTickOutcome(handled, kind, encOutcome, chosenReason, trace, dispatch, sleepMs, moved, castAccepted, usedBasic, dodged);
        }

        if (!snap.InGame || snap.Vitals is { IsDead: true })
        {
            if (snap.InGame && (spec.IsBossEncounter || HasBossInEntities(snap.Entities)))
                ObserveBossHpDropUnknownVisuals(snap, session, now, vMs, snap.Vitals?.HpCur ?? 0, log);
            _hub.ClearTransientSafetyState();
            session.OnZoneChangedOrDeath(snap.AreaHash);
            return Finish(false, CombatDecisionKind.None, CombatEncounterOutcome.PlayerDied, "", "not_alive", "none", null, "", 0f, null, "none", 50);
        }

        session.LastTickVMs = vMs;
        ObserveEntities(snap, vMs, session);

        var isTown = (snap.AreaCode ?? "").Contains("_town", StringComparison.OrdinalIgnoreCase);

        // ── BUCKET 0: SUPERVISORY MODAL GUARD & ZERO-DISPLACEMENT WATCHDOG (ReactiveFallback priority 0) ──
        // Never send blind Esc during normal combat: only fire Esc when a blocking non-combat modal is
        // explicitly observed via UiRoot, or when the bounded zero-displacement watchdog fires near an interactable.
        if (!isTown && ResolveActiveBlockingModal(snap, out var modalKind, out var modalName))
        {
            session.ConsecutiveZeroMoveNearInteractable = 0;
            session.LastMoveCommandOriginGrid = null;
            // Use >= 450ms cooldown so RadarApp's slow UI poll always refreshes ModalOverlay=Closed
            // before considering a second Esc (preventing PauseMenu close+reopen toggle loops).
            if (!dryRun && (now - session.LastModalDismissUtc).TotalMilliseconds >= 450)
            {
                var escActId = ++session.ActionSeq;
                var escDesc = $"modal_dismiss:{modalKind}";
                if (ensureFocused is not null && !ensureFocused(escDesc))
                {
                    var rej = new ActionDispatchResult(false, ActionDispatchOutcome.RejectedNotFocused, "not_focused", escActId);
                    candidates.Add(new CombatCandidateRecord("ModalGuard", CombatDecisionKind.None, "Esc", modalName, escDesc, false, rej.Reason));
                    return Finish(false, CombatDecisionKind.None, CombatEncounterOutcome.InProgress, "Esc",
                        $"modal_dismiss_rejected:{modalKind}({modalName})", "modal_dismiss", null, modalName, 0f, rej, "modal_open", sleepMs: 25);
                }

                // Re-check live snapshot after ensureFocused so an outer GlobalModalGuard dismissal NEVER triggers a double-Esc into PauseMenu!
                var postFocusSnap = runtime.GetSnapshot();
                if (!ResolveActiveBlockingModal(postFocusSnap, out _, out _))
                {
                    session.LastModalDismissUtc = now;
                    session.ModalDismissCount++;
                    session.ConsecutiveModalDismissAttempts = 0;
                    candidates.Add(new CombatCandidateRecord("ModalGuard", CombatDecisionKind.None, "", modalName, $"modal_already_closed:{modalKind}", true));
                    return Finish(true, CombatDecisionKind.None, CombatEncounterOutcome.InProgress, "",
                        $"modal_dismiss_already_closed:{modalKind}({modalName})", "modal_dismiss", null, modalName, 0f, null, "modal_closed", sleepMs: 25);
                }

                var escIntent = new StrictActionIntent(escActId, null, "modal_dismiss", null, "modal_dismiss", $"{modalKind}:{modalName}");
                // NEVER dispatch BOTH PostMessage(Esc) and SendInput(Esc) in the same tick!
                // On attempt 0 send arbiter Esc (PostMessage in Hybrid); ONLY if the SAME modal remains open
                // after the 450ms poll window (attempt >= 1), send a single foreground SendInput Esc INSTEAD.
                var useNativeFallbackOnly = !dryRun
                    && !IsOfflineSimulator(runtime)
                    && session.ConsecutiveModalDismissAttempts >= 1
                    && arbiter.Capabilities.Mode == InputExecutionMode.HybridBackgroundKeys
                    && postFocusSnap.IsFocused;
                ActionDispatchResult dRes;
                if (useNativeFallbackOnly)
                {
                    SendInputNative.Tap(EscapeVk, 40, ct);
                    dRes = new ActionDispatchResult(true, ActionDispatchOutcome.Accepted, "", escActId);
                }
                else
                {
                    dRes = DispatchKeyAtomic(arbiter, InputPriority.Survival, EscapeVk, 35, escIntent, intentSink, ensureFocused: null, dryRun, escDesc, ct, escActId);
                }
                candidates.Add(new CombatCandidateRecord("ModalGuard", CombatDecisionKind.None, "Esc", modalName, escDesc, dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
                if (dRes.Accepted)
                {
                    session.LastModalDismissUtc = now;
                    session.ModalDismissCount++;
                    session.ConsecutiveModalDismissAttempts++;
                }
                return Finish(dRes.Accepted, CombatDecisionKind.None, CombatEncounterOutcome.InProgress, "Esc",
                    $"modal_dismiss:{modalKind}({modalName})", "modal_dismiss", null, modalName, 0f, dRes, "modal_open", sleepMs: 22);
            }
            candidates.Add(new CombatCandidateRecord("ModalGuard", CombatDecisionKind.None, "", modalName, $"modal_dismiss_wait:{modalKind}", true));
            return Finish(true, CombatDecisionKind.None, CombatEncounterOutcome.InProgress, "",
                $"modal_dismiss_wait:{modalKind}({modalName})", "modal_dismiss", null, modalName, 0f, null, "modal_open", sleepMs: 20);
        }
        else
        {
            session.ConsecutiveModalDismissAttempts = 0;
        }

        if (session.LastMoveCommandOriginGrid is { } prevMoveOrigin)
        {
            if (NumVec2.Distance(snap.PlayerGrid, prevMoveOrigin) >= 0.6f)
            {
                session.ConsecutiveZeroMoveNearInteractable = 0;
                session.LastMoveCommandOriginGrid = null;
            }
            else if (!isTown
                && !dryRun
                && snap.IsFocused
                && session.ConsecutiveZeroMoveNearInteractable >= 2
                && (now - session.ZeroMoveStreakStartUtc).TotalMilliseconds >= 280
                && (now - session.LastWatchdogEscUtc).TotalMilliseconds >= 2500
                && HasInteractableWithin(snap, 26f, spec.IsBossEncounter))
            {
                var wdActId = ++session.ActionSeq;
                var wdIntent = new StrictActionIntent(wdActId, null, "modal_watchdog", null, "modal_watchdog", "zero_displacement_near_interactable");
                var wdRes = DispatchKeyAtomic(arbiter, InputPriority.Survival, EscapeVk, 35, wdIntent, intentSink, ensureFocused, dryRun, "modal_watchdog_esc", ct, wdActId);
                candidates.Add(new CombatCandidateRecord("ModalGuard", CombatDecisionKind.None, "Esc", "Watchdog", "zero_displacement_near_interactable", wdRes.Accepted, wdRes.Accepted ? "" : wdRes.Reason));
                session.ConsecutiveZeroMoveNearInteractable = 0;
                session.LastMoveCommandOriginGrid = null;
                if (wdRes.Accepted)
                {
                    session.LastWatchdogEscUtc = now;
                    session.ModalWatchdogTriggers++;
                }
                return Finish(wdRes.Accepted, CombatDecisionKind.None, CombatEncounterOutcome.InProgress, "Esc",
                    "modal_watchdog_dismiss:zero_displacement_near_interactable", "modal_watchdog", null, "", 0f, wdRes, "modal_watchdog", sleepMs: 25);
            }
        }
        var hpPct = snap.Vitals?.HpPct ?? 100f;
        var manaPct = snap.Vitals?.ManaPct ?? 100f;
        var esPct = snap.Vitals?.EsPct ?? 0f;
        var playerHpCur = snap.Vitals?.HpCur ?? 0;

        // Live-verified on Count Geonor Phase 2 (inc_20261227_203429_984 & 214055_558):
        // 1) BaronBossCorruptedWolfFogDaemon marks the center of the safe clearing (~28 cells radius).
        // 2) Once BaronBossCorruptedWolfForm is alive, Phase 1 BaronBossHumanForm stays alive & targetable
        //    as an invulnerable shell on the rim — strip it from hostileMonsters so PrioritizeAdds never shoots it!
        NumVec2? wolfFogCenter = null;
        var hasActiveBaronWolfPhase = false;
        if (spec.IsBossEncounter && snap.Entities is { Count: > 0 })
        {
            for (var fi = 0; fi < snap.Entities.Count; fi++)
            {
                var fe = snap.Entities[fi];
                if (!fe.IsAlive || string.IsNullOrEmpty(fe.Metadata))
                    continue;
                if (wolfFogCenter is null
                    && fe.Metadata.Contains("BaronBossCorruptedWolfFogDaemon", StringComparison.OrdinalIgnoreCase))
                {
                    wolfFogCenter = fe.Grid;
                }
                else if (!hasActiveBaronWolfPhase
                    && fe.Metadata.Contains("BaronBossCorruptedWolfForm", StringComparison.OrdinalIgnoreCase))
                {
                    hasActiveBaronWolfPhase = true;
                }
            }
        }

        var hostileScanRadius = spec.IsBossEncounter
            ? MathF.Max(spec.EngageRadius, 52f)
            : MathF.Max(spec.EngageRadius + 16f, 64f);
        var hostileMonsters = world.FindHostileMonsters(hostileScanRadius)
            .Where(m => !session.IsTargetBlacklisted(m.Id, now)
                && !IsUnwalkableCliffMonster(snap.Terrain, m)
                && (!hasActiveBaronWolfPhase || !(m.Metadata ?? "").Contains("BaronBossHumanForm", StringComparison.OrdinalIgnoreCase)))
            .ToList();
        var monsterCoords = hostileMonsters.Select(m => m.Grid).ToArray();
        var wideHostiles = spec.IsBossEncounter ? world.FindHostileMonsters(135f) : Array.Empty<Poe2Live.EntityDot>();
        var keepoutPoints = ExtractKeepoutPoints(snap, 55f);
        var cliffTurrets = ExtractCliffTurretKeepoutZones(snap, 210f);
        var hasBossNearby = hostileMonsters.Any(m => m.IsBoss || m.Rarity == Poe2Live.Rarity.Unique);
        var nearestMobDist = hostileMonsters.Count > 0 ? hostileMonsters.Min(m => (m.Grid - snap.PlayerGrid).Length()) : 999f;

        if (hasBossNearby || spec.IsBossEncounter)
            ObserveBossHpDropUnknownVisuals(snap, session, now, vMs, playerHpCur, log);
        else
            session.LastBossFightPlayerHp = -1;

        var effHazardMargin = spec.OverrideHazardMargin ?? profile.Evasion.BaseHazardMargin;
        var baseHazards = world.FindGroundHazards(54f);
        if (snap.ExternalHazards is { Count: > 0 } extHaz)
        {
            var merged = new List<GroundHazard>(baseHazards.Count + extHaz.Count);
            merged.AddRange(baseHazards);
            merged.AddRange(extHaz);
            baseHazards = merged;
        }
        var latencyBudgetMs = IsOfflineSimulator(runtime) ? 0f : 120f;
        var synthesized = WorldModel.SynthesizeActionAndVelocityHazards(
            baseHazards, snap.Entities, snap.PlayerGrid, session.Velocity, latencyBudgetMs);
        var hazards = FilterCatalogOwnedSynthesizedHazards(synthesized, snap);
        NumVec2? urgentWolfFogLungeRollTarget = null;
        uint urgentWolfFogLungeId = 0;
        if (wolfFogCenter is { } fcLunge)
        {
            hazards = TrackAndSynthesizeWolfFogLunges(
                snap, fcLunge, monsterCoords, hazards, effHazardMargin, session, now,
                out urgentWolfFogLungeRollTarget, out urgentWolfFogLungeId);
        }
        else if (session.ActiveWolfFogLunges.Count > 0)
        {
            session.ActiveWolfFogLunges.Clear();
        }

        GroundHazard triggerHazard = default;
        var canStepOffChilledGround = session.LastChilledGroundStepOffUtc == DateTime.MinValue
            || (now - session.LastChilledGroundStepOffUtc).TotalMilliseconds >= 900;
        var inHazard = spec.DodgeHazards
            && hazards.Count > 0
            && TryPickMostUrgentHazard(hazards, snap.PlayerGrid, effHazardMargin, out triggerHazard, allowMatureChilledPools: canStepOffChilledGround);

        // Keep observed ground effects first. Forecasts share the normal planner, cooldown,
        // focus gate and arbiter. Never dispatch input from the move database itself.
        var prediction = session.BossMoves.Observe(snap, vMs, snapshotAgeMs,
            spec.DodgeHazards && profile.Evasion.Enabled && !isTown, hazards);
        bool checkForecastLanding = prediction != null;
        if (inHazard) prediction = null;
        if (prediction != null)
        {
            triggerHazard = prediction.Trigger;
            inHazard = true;
        }

        var hazardState = inHazard ? $"in_hazard:{triggerHazard.ShortName}#{triggerHazard.EntityId}" : $"clear({hazards.Count})";
        if (prediction != null) hazardState += $":eta={prediction.EtaMs}ms";

        // ── TELEMETRY: Per-skill Undodged Hit Attribution (diagnose exact skills draining flasks!) ──
        var nearbyBoneWalls = hostileMonsters
            .Where(m => m.IsTargetable && WorldModel.IsDestructibleWallMonster(m) && (m.Grid - snap.PlayerGrid).Length() <= 20f)
            .ToList();
        var enclosedByBoneCage = IsEnclosedByDestructibleWalls(snap.PlayerGrid, nearbyBoneWalls, out _);
        if (!isTown && playerHpCur > 0)
        {
            if (session.LastHitTrackingPlayerHp > 0 && playerHpCur <= session.LastHitTrackingPlayerHp - 3)
            {
                var dmg = session.LastHitTrackingPlayerHp - playerHpCur;
                var hitSource = AttributeUndodgedHitSource(snap.PlayerGrid, hazards, hostileMonsters, enclosedByBoneCage, damageTaken: dmg, allEntities: snap.Entities);
                session.RecordUndodgedHit(hitSource, dmg);
            }
            session.LastHitTrackingPlayerHp = playerHpCur;
        }

        // ── BUCKET 1: SURVIVAL / SMART FLASK ──
        if (!dryRun && !disableAutoFlask && !isTown)
        {
            if (session.LastLifeFlaskCheckUtc != DateTime.MinValue)
            {
                if (playerHpCur > session.LastLifeFlaskHpBefore + 2)
                {
                    session.ConsecutiveEmptyLifeFlaskUses = 0;
                    session.EmptyLifeFlaskUntilUtc = DateTime.MinValue;
                    session.LastLifeFlaskCheckUtc = DateTime.MinValue;
                }
                else if ((now - session.LastLifeFlaskCheckUtc).TotalMilliseconds >= 650)
                {
                    session.ConsecutiveEmptyLifeFlaskUses++;
                    if (session.ConsecutiveEmptyLifeFlaskUses >= 2)
                    {
                        session.EmptyLifeFlaskUntilUtc = now.AddSeconds(6);
                        if (session.EncounterFirstEmptyLifeFlaskSec is null && session.EncounterStartUtc != DateTime.MinValue)
                            session.EncounterFirstEmptyLifeFlaskSec = Math.Round((now - session.EncounterStartUtc).TotalSeconds, 1);
                    }
                    session.LastLifeFlaskCheckUtc = DateTime.MinValue;
                }
            }

            var memInv = snap.PersistentInventory;
            var memChar = snap.CharacterMemory;
            if (!string.IsNullOrWhiteSpace(activePlugin))
            {
                var flaskCtx = new
                {
                    hpPct, manaPct, esPct, isTown, inHazard,
                    monsterCount = hostileMonsters.Count,
                    hasBoss = hasBossNearby,
                    nearestMonsterDist = Math.Round(nearestMobDist, 1),
                    lifeFlaskUses = memInv is { HasData: true } ? memInv.LifeFlaskUsesRemaining : -1,
                    manaFlaskUses = memInv is { HasData: true } ? memInv.ManaFlaskUsesRemaining : -1,
                    isLifeFlaskActive = memChar is { HasData: true, IsLifeFlaskActive: true },
                    isManaFlaskActive = memChar is { HasData: true, IsManaFlaskActive: true },
                    hasDangerousAilment = memChar is { HasData: true, HasDangerousAilment: true },
                    deployedObjects = memChar is { HasData: true } ? memChar.DeployedObjectCount : -1,
                };
                var (pFlask, pFlaskErr) = _hub.Plugins.InvokeOnFlask(activePlugin, flaskCtx);
                if (pFlask is { Action: "flask" } && !string.IsNullOrWhiteSpace(pFlask.Key) && SendInputNative.TryParseKey(pFlask.Key, out var pfvk, out _))
                {
                    var dRes = DispatchKeyAtomic(arbiter, InputPriority.Survival, pfvk, 35, null, intentSink, ensureFocused, dryRun, $"plugin_flask:{pFlask.Key}", ct, ++session.ActionSeq);
                    candidates.Add(new CombatCandidateRecord("Survival", CombatDecisionKind.SmartFlask, pFlask.Key, "", pFlask.Reason, dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
                    if (dRes.Accepted)
                        return Finish(true, CombatDecisionKind.SmartFlask, CombatEncounterOutcome.InProgress, pFlask.Key, $"plugin_flask:{pFlask.Key}({pFlask.Reason})", "none", null, "", 0f, dRes, hazardState, 40);
                }
                else if (!string.IsNullOrEmpty(pFlaskErr))
                {
                    candidates.Add(new CombatCandidateRecord("Survival", CombatDecisionKind.None, "", "", "plugin_flask_error", false, pFlaskErr));
                }
            }

            var isAntiOverhealBoss = spec.IsBossEncounter
                && (string.Equals(spec.OverrideBossProfile?.Id, "a2_azarian", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(spec.OverrideBossProfile?.Id, "a2_tor_gul", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(spec.OverrideBossProfile?.Id, "a2_jamanra", StringComparison.OrdinalIgnoreCase)
                    || session.TrackedTargetName.Contains("ForsakenSon", StringComparison.OrdinalIgnoreCase)
                    || session.TrackedTargetName.Contains("GiantSkeletonSnakeBoss", StringComparison.OrdinalIgnoreCase)
                    || session.TrackedTargetName.Contains("PerennialKing", StringComparison.OrdinalIgnoreCase)
                    || snap.Entities.Any(e =>
                    {
                        var em = e.Metadata ?? "";
                        return em.Contains("ForsakenSon", StringComparison.OrdinalIgnoreCase)
                            || em.Contains("GiantSkeletonSnakeBoss", StringComparison.OrdinalIgnoreCase)
                            || em.Contains("PerennialKing", StringComparison.OrdinalIgnoreCase);
                    }));
            // V54 (live-verified V53 Att 1: 1,032 HP total dmg burned 7 x 400 HP Giant Life Flasks = 1,768 HP wasted on overheals):
            // Never drink a 400 HP flask on a -98 HP graze at 76% HP! Drink at <=56% HP (plus ES buffer) or >=35% sharp burst,
            // extending 7 charges from ~1,032 HP to ~2,500+ HP on multi-minute Act 2 bosses (Azarian, Tor Gul, Jamanra).
            var effectiveFlaskPolicy = isAntiOverhealBoss
                ? new SmartFlaskPolicy
                {
                    Enabled = profile.Flasks.Enabled,
                    CombatOnly = profile.Flasks.CombatOnly,
                    LifeFlaskKey = profile.Flasks.LifeFlaskKey,
                    LifeEmergencyHpPct = 40f,
                    LifeCombatHpPct = 56f,
                    LifeOutOfCombatHpPct = profile.Flasks.LifeOutOfCombatHpPct,
                    LifeBurstDropPct = 35f,
                    LifeRecoveryWindowMs = profile.Flasks.LifeRecoveryWindowMs,
                    LifeMinCooldownMs = profile.Flasks.LifeMinCooldownMs,
                    ManaFlaskKey = profile.Flasks.ManaFlaskKey,
                    ManaCombatPct = profile.Flasks.ManaCombatPct,
                    ManaEmergencyPct = profile.Flasks.ManaEmergencyPct,
                    ManaRecoveryWindowMs = profile.Flasks.ManaRecoveryWindowMs,
                    ManaMinCooldownMs = profile.Flasks.ManaMinCooldownMs,
                    GuardSkillKey = profile.Flasks.GuardSkillKey,
                    GuardTriggerHpPct = profile.Flasks.GuardTriggerHpPct,
                    GuardCooldownMs = profile.Flasks.GuardCooldownMs,
                    UtilityFlasks = profile.Flasks.UtilityFlasks,
                }
                : profile.Flasks;

            // Never delay Bucket 2 HazardEscape inside an active lethal AoE to drink a Mana flask;
            // keep Guard, Life, and hazard-triggered Utility flasks active, and drink Mana once clear.
            var bucket1FlaskPolicy = inHazard && !string.IsNullOrWhiteSpace(effectiveFlaskPolicy.ManaFlaskKey)
                ? new SmartFlaskPolicy
                {
                    Enabled = effectiveFlaskPolicy.Enabled,
                    CombatOnly = effectiveFlaskPolicy.CombatOnly,
                    LifeFlaskKey = effectiveFlaskPolicy.LifeFlaskKey,
                    LifeEmergencyHpPct = effectiveFlaskPolicy.LifeEmergencyHpPct,
                    LifeCombatHpPct = effectiveFlaskPolicy.LifeCombatHpPct,
                    LifeOutOfCombatHpPct = effectiveFlaskPolicy.LifeOutOfCombatHpPct,
                    LifeBurstDropPct = effectiveFlaskPolicy.LifeBurstDropPct,
                    LifeRecoveryWindowMs = effectiveFlaskPolicy.LifeRecoveryWindowMs,
                    LifeMinCooldownMs = effectiveFlaskPolicy.LifeMinCooldownMs,
                    ManaFlaskKey = "",
                    ManaCombatPct = effectiveFlaskPolicy.ManaCombatPct,
                    ManaEmergencyPct = effectiveFlaskPolicy.ManaEmergencyPct,
                    ManaRecoveryWindowMs = effectiveFlaskPolicy.ManaRecoveryWindowMs,
                    ManaMinCooldownMs = effectiveFlaskPolicy.ManaMinCooldownMs,
                    GuardSkillKey = effectiveFlaskPolicy.GuardSkillKey,
                    GuardTriggerHpPct = effectiveFlaskPolicy.GuardTriggerHpPct,
                    GuardCooldownMs = effectiveFlaskPolicy.GuardCooldownMs,
                    UtilityFlasks = effectiveFlaskPolicy.UtilityFlasks,
                }
                : effectiveFlaskPolicy;

            var flaskDec = session.Flasks.Evaluate(bucket1FlaskPolicy, new SmartFlaskTelemetry(
                hpPct, manaPct, esPct, IsDead: false, IsTown: isTown,
                NearbyEnemies: hostileMonsters.Count, BossNearby: hasBossNearby, InHazard: inHazard));
            if (flaskDec.ShouldUse && SendInputNative.TryParseKey(flaskDec.Key, out var fvk, out _))
            {
                var isLifeFlask = flaskDec.Kind.Contains("life", StringComparison.OrdinalIgnoreCase);
                var isManaFlask = flaskDec.Kind.Contains("mana", StringComparison.OrdinalIgnoreCase);
                var hasClassifiedLifeFlask = memInv is { HasData: true } && memInv.FlaskItems.Any(f => f.IsLifeFlask);
                var hasClassifiedManaFlask = memInv is { HasData: true } && memInv.FlaskItems.Any(f => f.IsManaFlask);
                var memConfirmedUsableLife = hasClassifiedLifeFlask && memInv!.HasUsableLifeFlask;
                if (memConfirmedUsableLife)
                {
                    session.EmptyLifeFlaskUntilUtc = DateTime.MinValue;
                    session.ConsecutiveEmptyLifeFlaskUses = 0;
                }
                var memEmptyLife = isLifeFlask && hasClassifiedLifeFlask && !memInv!.HasUsableLifeFlask;
                var memActiveLife = isLifeFlask && memChar is { HasData: true, IsLifeFlaskActive: true } && hpPct > 35f;
                var memEmptyMana = isManaFlask && hasClassifiedManaFlask && !memInv!.HasUsableManaFlask;
                var memActiveMana = isManaFlask && memChar is { HasData: true, IsManaFlaskActive: true } && manaPct > 20f;
                if (memEmptyLife || (isLifeFlask && !memConfirmedUsableLife && now < session.EmptyLifeFlaskUntilUtc))
                {
                    session.EmptyFlaskSuppressCount++;
                    candidates.Add(new CombatCandidateRecord("Survival", CombatDecisionKind.SmartFlask, flaskDec.Key, "", memEmptyLife ? "memory_empty_life_flask" : "empty_flask_cooldown", false, "suppressed_empty_life_flask"));
                }
                else if (memActiveLife || memEmptyMana || memActiveMana)
                {
                    var why = memActiveLife ? "memory_life_flask_active" : (memEmptyMana ? "memory_empty_mana_flask" : "memory_mana_flask_active");
                    candidates.Add(new CombatCandidateRecord("Survival", CombatDecisionKind.SmartFlask, flaskDec.Key, "", why, false, why));
                }
                else
                {
                    var dRes = DispatchKeyAtomic(arbiter, InputPriority.Survival, fvk, 35, null, intentSink, ensureFocused, dryRun, $"smart_flask:{flaskDec.Kind}({flaskDec.Key})", ct, ++session.ActionSeq);
                    candidates.Add(new CombatCandidateRecord("Survival", CombatDecisionKind.SmartFlask, flaskDec.Key, "", flaskDec.Reason, dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
                    if (dRes.Accepted)
                    {
                        if (isLifeFlask)
                        {
                            session.EncounterLifeFlasksUsed++;
                            session.LastLifeFlaskCheckUtc = now;
                            session.LastLifeFlaskHpBefore = playerHpCur;
                        }
                        return Finish(true, CombatDecisionKind.SmartFlask, CombatEncounterOutcome.InProgress, flaskDec.Key, $"smart_flask:{flaskDec.Kind}({flaskDec.Key})", "none", null, "", 0f, dRes, hazardState, 40);
                    }
                }
            }
        }

        // Resolve live/saved Boss arena anchor BEFORE Bucket 2 so hazard escapes & kites keep a Boss Arena Tether
        // and never march the player monotonically out of the ~120-cell safe AOI envelope.
        NumVec2? bossAnchorGrid = null;
        if (spec.IsBossEncounter)
        {
            var preBossLookup = ResolveBossEntity(snap, world, spec, session);
            if (preBossLookup.State == BossLookupState.Alive && preBossLookup.Entity is { } preBoss)
            {
                bossAnchorGrid = preBoss.Grid;
                session.LastKnownBossGrid = preBoss.Grid;
                if (session.BossArenaOriginBossId != preBoss.Id || session.BossArenaOriginGrid is null)
                {
                    session.BossArenaOriginBossId = preBoss.Id;
                    session.BossArenaOriginGrid = preBoss.Grid;
                }
            }
            else if (preBossLookup.State != BossLookupState.ConfirmedDead && session.LastKnownBossGrid is { } savedAnchor)
            {
                bossAnchorGrid = savedAnchor;
            }
        }
        else if (hasBossNearby)
        {
            var nearBoss = hostileMonsters
                .Where(m => m.IsBoss || m.Rarity == Poe2Live.Rarity.Unique)
                .OrderBy(m => (m.Grid - snap.PlayerGrid).Length())
                .FirstOrDefault();
            if (nearBoss.Id != 0)
                bossAnchorGrid = nearBoss.Grid;
        }
        var bossFallbackRadius = spec.IsBossEncounter ? 90f : hostileScanRadius;
        if (bossAnchorGrid is null && snap.Entities is { Count: > 0 })
        {
            var bestBossDistSq = bossFallbackRadius * bossFallbackRadius;
            for (int i = 0; i < snap.Entities.Count; i++)
            {
                var ent = snap.Entities[i];
                if (ent.Category != Poe2Live.EntityCategory.Monster || !ent.IsAlive || ent.IsFriendly)
                    continue;
                if (!ent.IsBoss && ent.Rarity != Poe2Live.Rarity.Unique)
                    continue;
                var dSq = NumVec2.DistanceSquared(ent.Grid, snap.PlayerGrid);
                if (dSq <= bestBossDistSq)
                {
                    bestBossDistSq = dSq;
                    bossAnchorGrid = ent.Grid;
                }
            }
        }

        // Always include active Boss anchor & any alive Boss/Unique within engagement range in monsterCoords
        // even if the Boss temporarily drops IsTargetable or moves outside hostileScanRadius during a Boss fight,
        // so PlanHazardEscape never sees a fake minMob=52.9 and rolls straight through the Boss!
        if (bossAnchorGrid is not null || (spec.IsBossEncounter && snap.Entities is { Count: > 0 }))
        {
            List<NumVec2>? extraBossCoords = null;
            void TryAddBossCoord(NumVec2 pos)
            {
                for (int i = 0; i < monsterCoords.Length; i++)
                {
                    if (NumVec2.DistanceSquared(monsterCoords[i], pos) <= 2.25f)
                        return;
                }
                if (extraBossCoords is not null)
                {
                    for (int i = 0; i < extraBossCoords.Count; i++)
                    {
                        if (NumVec2.DistanceSquared(extraBossCoords[i], pos) <= 2.25f)
                            return;
                    }
                }
                (extraBossCoords ??= new List<NumVec2>(2)).Add(pos);
            }

            if (bossAnchorGrid is { } activeBossAnchor)
                TryAddBossCoord(activeBossAnchor);
            if (snap.Entities is { Count: > 0 })
            {
                var maxCoordDistSq = bossFallbackRadius * bossFallbackRadius;
                for (int i = 0; i < snap.Entities.Count; i++)
                {
                    var ent = snap.Entities[i];
                    if (ent.Category != Poe2Live.EntityCategory.Monster || !ent.IsAlive || ent.IsFriendly)
                        continue;
                    if (!ent.IsBoss && ent.Rarity != Poe2Live.Rarity.Unique)
                        continue;
                    if (NumVec2.DistanceSquared(ent.Grid, snap.PlayerGrid) <= maxCoordDistSq)
                        TryAddBossCoord(ent.Grid);
                }
            }

            if (extraBossCoords is { Count: > 0 })
            {
                var expanded = new NumVec2[monsterCoords.Length + extraBossCoords.Count];
                Array.Copy(monsterCoords, expanded, monsterCoords.Length);
                for (int i = 0; i < extraBossCoords.Count; i++)
                    expanded[monsterCoords.Length + i] = extraBossCoords[i];
                monsterCoords = expanded;
            }
        }
        var arenaOriginGrid = spec.IsBossEncounter ? session.BossArenaOriginGrid : null;
        // Memory-wide unpulled wild map pack scan (36..160 cells from player, >45 cells from Boss, >52 cells from arena center):
        // excludes Boss's own active adds while preventing outward kiting from pulling wild map packs!
        var unpulledMapMobs = spec.IsBossEncounter && wideHostiles.Count > 0
            ? wideHostiles
                .Where(m => !m.IsBoss
                    && m.Rarity != Poe2Live.Rarity.Unique
                    && !(m.Metadata ?? "").Contains("Boss", StringComparison.OrdinalIgnoreCase)
                    && (m.Grid - snap.PlayerGrid).Length() > 36f
                    && (!bossAnchorGrid.HasValue || (m.Grid - bossAnchorGrid.Value).Length() > 45f)
                    && (!arenaOriginGrid.HasValue || (m.Grid - arenaOriginGrid.Value).Length() > 52f))
                .Select(m => m.Grid)
                .ToArray()
            : Array.Empty<NumVec2>();

        // Global Memory Safe Action Zone ("可行动安全区域"): flood-fill the REAL walkable Boss room from memory,
        // carve out unpulled wild map packs, compute 2D wall clearance, and continuously pick the cleanest open anchor!
        BossSafeArenaMap.SafeZoneSelection? safeZoneSelection = null;
        if (spec.IsBossEncounter && snap.Terrain is not null && bossAnchorGrid is { } szBossAnchor)
        {
            var preSafeStratEarly = spec.OverrideBossProfile ?? BossStrategyRegistry.Match(session.TrackedTargetName, snap.AreaCode);
            var isAzarianBossEarly = string.Equals(preSafeStratEarly?.Id, "a2_azarian", StringComparison.OrdinalIgnoreCase)
                || session.TrackedTargetName.Contains("ForsakenSon", StringComparison.OrdinalIgnoreCase);
            var censerSum = NumVec2.Zero;
            var censerCnt = 0;
            for (int ci = 0; ci < snap.Entities.Count; ci++)
            {
                var ce = snap.Entities[ci];
                if (ce.Metadata is not null
                    && ce.Metadata.Contains("ForsakenSonCenser", StringComparison.OrdinalIgnoreCase))
                {
                    censerSum += ce.Grid;
                    censerCnt++;
                }
            }
            var isAzarianCenserRoom = censerCnt >= 4;
            NumVec2? azarianCenserCenter = isAzarianCenserRoom ? (censerSum / censerCnt) : null;
            if (azarianCenserCenter is { } azCen)
            {
                session.BossArenaOriginGrid = azCen;
                arenaOriginGrid = azCen;
            }
            else if (isAzarianBossEarly && session.Velocity.GetAzarianCenserBounds() is { } cachedAzBox)
            {
                var cachedCen = new NumVec2((cachedAzBox.MinX + cachedAzBox.MaxX) * 0.5f, (cachedAzBox.MinY + cachedAzBox.MaxY) * 0.5f);
                session.BossArenaOriginGrid = cachedCen;
                arenaOriginGrid = cachedCen;
                azarianCenserCenter = cachedCen;
            }
            var existingAzarianTooWide = isAzarianBossEarly
                && session.SafeArenaMap is { } curAzMap
                && ((curAzMap.BoundsMax.X - curAzMap.BoundsMin.X) > 96f
                    || (azarianCenserCenter is { } azCenChk && NumVec2.Distance(curAzMap.BuildSeedGrid, azCenChk) > 8f));
            var needRebuildSafeMap = session.SafeArenaMap is null
                || session.SafeArenaMap.AreaHash != snap.AreaHash
                || existingAzarianTooWide
                || Math.Abs(session.SafeArenaMap.WildPackCountAtBuild - unpulledMapMobs.Length) >= 4
                || cliffTurrets.Count > session.SafeArenaMap.CliffHazardCountAtBuild
                || NumVec2.Distance(snap.PlayerGrid, session.SafeArenaMap.BuildSeedGrid) > 85f;
            if (needRebuildSafeMap)
            {
                var useCompactAzarianMap = isAzarianCenserRoom || isAzarianBossEarly;
                var seed = azarianCenserCenter ?? (arenaOriginGrid ?? snap.PlayerGrid);
                var gateBlockers = snap.Entities
                    .Where(e => (e.Category == Poe2Live.EntityCategory.Transition
                            || (e.Metadata ?? "").Contains("Gate", StringComparison.OrdinalIgnoreCase)
                            || (e.Metadata ?? "").Contains("Door", StringComparison.OrdinalIgnoreCase)
                            || (e.Metadata ?? "").Contains("ForceField", StringComparison.OrdinalIgnoreCase)
                            || (e.Metadata ?? "").Contains("BossEntrance", StringComparison.OrdinalIgnoreCase))
                        && NumVec2.Distance(e.Grid, seed) >= 18f
                        && NumVec2.Distance(e.Grid, seed) <= 145f)
                    .Select(e => e.Grid)
                    .ToArray();
                session.SafeArenaMap = BossSafeArenaMap.Build(snap.AreaHash, snap.Terrain, seed, unpulledMapMobs,
                    maxRadiusCells: useCompactAzarianMap ? 45 : 128,
                    wildAggroExcludeRadius: 52f,
                    anchorStride: useCompactAzarianMap ? 5 : 8,
                    gateBlockers: gateBlockers,
                    cliffHazardPoints: cliffTurrets,
                    cliffExcludeRadius: useCompactAzarianMap ? 28f : 42f);
            }
            if (session.SafeArenaMap is { } activeSafeMap)
            {
                var preSafeStrat = spec.OverrideBossProfile ?? BossStrategyRegistry.Match(session.TrackedTargetName, snap.AreaCode);
                var isAzarianPreSafe = string.Equals(preSafeStrat?.Id, "a2_azarian", StringComparison.OrdinalIgnoreCase);
                var preSafeTight = preSafeStrat is { PreferredMaxRange: <= 36f };
                var preSafeMinRange = preSafeStrat is not null && profile.Archetype is CombatArchetype.RangedKite or CombatArchetype.MinionSummoner
                    ? (preSafeTight ? preSafeStrat.PreferredMinRange : MathF.Max(profile.Range.PreferredMinRange, preSafeStrat.PreferredMinRange))
                    : profile.Range.PreferredMinRange;
                var preSafeMaxRange = preSafeStrat is not null && profile.Archetype is CombatArchetype.RangedKite or CombatArchetype.MinionSummoner
                    ? (preSafeTight ? preSafeStrat.PreferredMaxRange : MathF.Max(profile.Range.PreferredMaxRange, preSafeStrat.PreferredMaxRange))
                    : profile.Range.PreferredMaxRange;
                var safeQueryPolicy = new CombatRangePolicy
                {
                    EngageRadius = profile.Range.EngageRadius,
                    PreferredMinRange = preSafeMinRange,
                    PreferredMaxRange = preSafeMaxRange,
                    IdealBandMin = preSafeTight ? preSafeMinRange + 1f : MathF.Max(preSafeMinRange, profile.Range.IdealBandMin),
                    IdealBandMax = preSafeTight ? MathF.Max(preSafeMinRange + 4f, preSafeMaxRange - 2f) : MathF.Min(preSafeMaxRange, MathF.Max(profile.Range.IdealBandMax, preSafeMinRange + 12f)),
                    MinLandingMonsterClearance = profile.Range.MinLandingMonsterClearance,
                };
                safeZoneSelection = activeSafeMap.SelectBestSafeZoneTarget(
                    snap.Terrain, snap.PlayerGrid, szBossAnchor, hazards, monsterCoords, safeQueryPolicy, session.OrbitSign, effHazardMargin);
                // Azarian rule: oscillate strictly inside the central 64x64 midfield (never lap outer walls/braziers!)
                if (!isAzarianPreSafe)
                {
                    var preRacetrack = activeSafeMap.SelectFullArenaRacetrackWaypoint(
                        snap.Terrain, snap.PlayerGrid, szBossAnchor, hazards, monsterCoords,
                        safeQueryPolicy, session.OrbitSign, out var preRaceSign, effHazardMargin);
                    if (preRacetrack is { } pr)
                    {
                        session.OrbitSign = preRaceSign;
                        safeZoneSelection = safeZoneSelection is { } baseSz
                            ? baseSz with { AnchorGrid = pr.AnchorGrid, MoveDir = pr.MoveDir, AnchorNearbyPools = pr.AnchorNearbyPools }
                            : pr;
                    }
                }
            }
        }
        NumVec2? safeZoneGoal = safeZoneSelection?.AnchorGrid;

        // ── BUCKET 1.5: DESTRUCTIBLE CAGE / BONE PRISON BREAKOUT (MUST run before Bucket 2!) ──
        // Live-verified on Asinia (G1_9): 28 WifeMonsterBoneWall (29 HP) segments physically enclose the player.
        // Rolling/walking into an unbroken solid wall stalls for 3.7s and eats Draven Apparition CleaveBalls (-56HP)
        // + Ritual Meteor (-36HP)! Pop ONE wall segment away from Boss/Hazard (~0.4s) to punch a >=52deg doorway,
        // then Bucket 2 immediately rolls cleanly out through the gap on the very next tick!
        if (enclosedByBoneCage && nearbyBoneWalls.Count >= 5 && !isTown)
        {
            var threatOrigin = inHazard
                ? triggerHazard.Grid
                : (bossAnchorGrid ?? snap.PlayerGrid);
            var desiredOutDir = snap.PlayerGrid - threatOrigin;
            if (desiredOutDir.LengthSquared() < 1e-4f)
                desiredOutDir = new NumVec2(1f, 0f);
            else
                desiredOutDir = NumVec2.Normalize(desiredOutDir);

            var breakWall = nearbyBoneWalls
                .OrderByDescending(w =>
                {
                    var d = w.Grid - snap.PlayerGrid;
                    var len = MathF.Max(0.5f, d.Length());
                    var align = NumVec2.Dot(d / len, desiredOutDir);
                    return align * 10f - len * 0.35f;
                })
                .First();

            var (wx, wy) = NavigatorService.ComputeSafeScreenPoint(snap, breakWall.Grid.X, breakWall.Grid.Y);
            var breakActId = ++session.ActionSeq;
            var breakIntent = new StrictActionIntent(breakActId, breakWall.Id, "RMB", null, "bone_cage_breakout", "break_destructible_cage");
            var breakRes = DispatchClickAtomic(arbiter, InputPriority.HazardDodge, wx, wy, MouseButton.Right, 75,
                breakIntent, intentSink, ensureFocused, dryRun, $"bone_cage_breakout:{ExtractShortName(breakWall.Metadata)}", ct, breakActId);
            candidates.Add(new CombatCandidateRecord("CageBreakout", CombatDecisionKind.Attack, "RMB", ExtractShortName(breakWall.Metadata), "bone_cage_breakout", breakRes.Accepted, breakRes.Accepted ? "" : breakRes.Reason));
            if (breakRes.Accepted)
            {
                return Finish(true, CombatDecisionKind.Attack, CombatEncounterOutcome.InProgress, "RMB",
                    $"bone_cage_breakout:{ExtractShortName(breakWall.Metadata)}#{breakWall.Id}", "bone_cage_breakout",
                    breakWall.Id, ExtractShortName(breakWall.Metadata), (breakWall.Grid - snap.PlayerGrid).Length(),
                    breakRes, hazardState, sleepMs: 65, castAccepted: true);
            }
        }

        // ── BUCKET 2: HAZARD EVASION (per-hazard dedup + roll-in-flight guard + closed-loop confirmation!) ──
        var effRollCooldownMs = IsOfflineSimulator(runtime)
            ? Math.Max(600, profile.Evasion.DodgeRollCooldownMs)
            : Math.Clamp(profile.Evasion.DodgeRollCooldownMs, 200, 420);
        var canRoll = session.LastHazardDodgeUtc == DateTime.MinValue
            || (now - session.LastHazardDodgeUtc).TotalMilliseconds >= effRollCooldownMs;

        var rollDispSinceOrigin = session.LastRollEscapeOriginGrid is { } rOrigin
            ? NumVec2.Distance(snap.PlayerGrid, rOrigin)
            : float.MaxValue;
        var rollStillInFlight = rollDispSinceOrigin < 5.0f;
        var postRollElapsedMs = session.LastRollEscapeUtc != DateTime.MinValue
            ? (now - session.LastRollEscapeUtc).TotalMilliseconds
            : double.MaxValue;
        var azarianFixture = spec.IsBossEncounter
            && (string.Equals(spec.OverrideBossProfile?.Id, "a2_azarian", StringComparison.OrdinalIgnoreCase)
                || string.Equals(BossStrategyRegistry.Match(session.TrackedTargetName, snap.AreaCode)?.Id, "a2_azarian", StringComparison.OrdinalIgnoreCase)
                || snap.Entities.Any(e => (e.Metadata ?? "").Contains("ForsakenSon", StringComparison.OrdinalIgnoreCase)))
            ? AzarianArenaFixture.TryCreate(snap.Entities, session.Velocity, bossAnchorGrid)
            : null;
        // Extract Azarian's active db=9..14 glowing flail charge Effect unit directions (~1.1s advance Flame Fan cue!)
        List<NumVec2>? azarianChargeDirs = null;
        if (azarianFixture.HasValue && bossAnchorGrid is { } azChgBossPos && snap.Entities is { Count: > 0 })
        {
            for (int ci = 0; ci < snap.Entities.Count; ci++)
            {
                var ce = snap.Entities[ci];
                if (ce.Metadata is null
                    || !ce.Metadata.Contains("Effect", StringComparison.OrdinalIgnoreCase)
                    || ce.Metadata.Contains("FillGroundFire", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (ce.Grid.X == 0f && ce.Grid.Y == 0f)
                    continue;
                var delta = ce.Grid - azChgBossPos;
                var db = delta.Length();
                if (db >= 9.0f && db <= 14.0f)
                {
                    azarianChargeDirs ??= new List<NumVec2>(4);
                    azarianChargeDirs.Add(delta / db);
                }
            }
        }
        var suppressPostRollWalk = !IsOfflineSimulator(runtime)
            && ((wolfFogCenter.HasValue && postRollElapsedMs < 330.0)
                || (azarianFixture.HasValue && postRollElapsedMs < 380.0 && rollDispSinceOrigin < 28.0f)
                || (inHazard
                    && !canRoll
                    && rollStillInFlight
                    && triggerHazard.EntityId != 0
                    && triggerHazard.EntityId == session.LastRollEscapeHazardId
                    && postRollElapsedMs < 280.0));

        if (urgentWolfFogLungeRollTarget is { } lungeRollGoal && canRoll)
        {
            session.HazardsDodgeRequested++;
            var (lx, ly) = NavigatorService.ComputeSafeScreenPoint(snap, lungeRollGoal.X, lungeRollGoal.Y);
            var actId = ++session.ActionSeq;
            var lungeIntent = new StrictActionIntent(actId, null, "wolf_fog_lunge_roll", null, "wolf_fog_lunge_roll", $"lunge#{urgentWolfFogLungeId}");
            var dRes = DispatchAimAndTapAtomic(arbiter, InputPriority.HazardDodge, lx, ly, DodgeRollVk, 40, lungeIntent, intentSink, ensureFocused, dryRun, $"wolf_fog_lunge_roll:{urgentWolfFogLungeId}", ct, actId);
            candidates.Add(new CombatCandidateRecord("Hazard", CombatDecisionKind.HazardEscape, "Space", "WolfFogLunge", $"perp_roll_lunge#{urgentWolfFogLungeId}", dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
            if (dRes.Accepted)
            {
                session.HazardsDodgeDispatched++;
                session.RolledWolfFogLungeIds.Add(urgentWolfFogLungeId);
                session.LastHazardDodgeUtc = now;
                session.LastRollEscapeHazardId = urgentWolfFogLungeId;
                session.LastRollEscapeUtc = now;
                session.LastRollEscapeOriginGrid = snap.PlayerGrid;
                session.LastOrbitUtc = now;
                session.LastStutterStrafeUtc = now;
                session.AttacksSinceLastStrafe = 0;
                TrackMoveCommandForWatchdog(session, snap, now, lungeRollGoal);
                return Finish(true, CombatDecisionKind.HazardEscape, CombatEncounterOutcome.InProgress, "Space",
                    $"wolf_fog_lunge_perp_roll(#{urgentWolfFogLungeId},to={lungeRollGoal.X:F0},{lungeRollGoal.Y:F0})", "wolf_fog_lunge_roll", null, "WolfFogLunge", 0f, dRes,
                    $"in_hazard:WolfFogLunge#{urgentWolfFogLungeId}", sleepMs: 30, moved: true, dodged: true);
            }
        }

        if (suppressPostRollWalk)
        {
            session.RollInFlightDedupSkips++;
            candidates.Add(new CombatCandidateRecord("Hazard", CombatDecisionKind.HazardEscape, "", triggerHazard.ShortName, "roll_in_flight_dedup", false, "roll_already_in_flight"));
            return Finish(true, CombatDecisionKind.HazardEscape, CombatEncounterOutcome.InProgress, "",
                "roll_in_flight_dedup_wait", "roll_in_flight_dedup", null, triggerHazard.ShortName, 0f, null, hazardState, sleepMs: 22);
        }
        else if (profile.Evasion.Enabled && inHazard)
        {
            session.HazardsDodgeRequested++;
            var evasionPolicy = new CombatEvasionPolicy
            {
                Enabled = true,
                BaseHazardMargin = effHazardMargin,
                MaxHazardMargin = MathF.Max(effHazardMargin, profile.Evasion.MaxHazardMargin),
                DodgeRollDistance = profile.Evasion.DodgeRollDistance,
                DodgeRollCooldownMs = profile.Evasion.DodgeRollCooldownMs,
                PreferWalkOutWhenSafe = profile.Evasion.PreferWalkOutWhenSafe,
                MonsterDensityPenaltyWeight = profile.Evasion.MonsterDensityPenaltyWeight,
            };

            var isChilledGroundStepOff = IsMatureStaticChilledPool(triggerHazard);
            var walkEscapeStalled = !isChilledGroundStepOff
                && session.LastWalkEscapeOriginGrid is { } prevWalkOrigin
                && (now - session.LastWalkEscapeUtc).TotalMilliseconds <= 900
                && NumVec2.Distance(snap.PlayerGrid, prevWalkOrigin) < 1.5f;
            if (walkEscapeStalled)
                session.ConsecutiveStalledWalkEscapes++;
            else if (session.LastWalkEscapeOriginGrid is { } prevWalkMoved && NumVec2.Distance(snap.PlayerGrid, prevWalkMoved) >= 1.5f)
                session.ConsecutiveStalledWalkEscapes = 0;

            var escapeCanRoll = canRoll && !isChilledGroundStepOff;
            var preBossStratForEscape = spec.IsBossEncounter
                ? (spec.OverrideBossProfile ?? BossStrategyRegistry.Match(session.TrackedTargetName, snap.AreaCode))
                : null;
            var preBossTightForEscape = preBossStratForEscape is { PreferredMaxRange: <= 36f };
            var hazardRangePolicy = preBossStratForEscape is not null
                && profile.Archetype is CombatArchetype.RangedKite or CombatArchetype.MinionSummoner
                && (preBossTightForEscape || preBossStratForEscape.PreferredMinRange > profile.Range.PreferredMinRange)
                ? new CombatRangePolicy
                {
                    EngageRadius = profile.Range.EngageRadius,
                    PreferredMinRange = preBossStratForEscape.PreferredMinRange,
                    PreferredMaxRange = preBossTightForEscape
                        ? preBossStratForEscape.PreferredMaxRange
                        : MathF.Max(profile.Range.PreferredMaxRange, preBossStratForEscape.PreferredMaxRange),
                    IdealBandMin = preBossTightForEscape
                        ? preBossStratForEscape.PreferredMinRange + 1f
                        : MathF.Max(profile.Range.IdealBandMin, preBossStratForEscape.PreferredMinRange),
                    IdealBandMax = preBossTightForEscape
                        ? MathF.Max(preBossStratForEscape.PreferredMinRange + 4f, preBossStratForEscape.PreferredMaxRange - 2f)
                        : MathF.Max(profile.Range.IdealBandMax, preBossStratForEscape.PreferredMaxRange - 4f),
                    KiteHpPct = profile.Range.KiteHpPct,
                    KiteCooldownMs = profile.Range.KiteCooldownMs,
                    ForbidRollIntoMonsters = profile.Range.ForbidRollIntoMonsters,
                    MinLandingMonsterClearance = profile.Range.MinLandingMonsterClearance,
                    MaxAcceptableLandingEnemies = profile.Range.MaxAcceptableLandingEnemies,
                }
                : profile.Range;
            TacticalMovePlan escape;
            if (azarianFixture is { } azEscapeFix)
            {
                var azTubeSign = session.AzarianTubeSidestepSign;
                // Enforce >= 620ms roll cooldown on Azarian (> 380ms post-roll recovery & > 550ms in-flight dedup,
                // while covering back-to-back ~650-750ms Flame Fan waves & follow-up BossCharge cleanly),
                // approving Space i-frame roll ONLY for erupted ttc<=200ms waves & ttc<=260ms BossCharge!
                var azCanIFrameRoll = escapeCanRoll
                    && (session.LastRollEscapeUtc == DateTime.MinValue
                        || (now - session.LastRollEscapeUtc).TotalMilliseconds >= 620.0);
                escape = azEscapeFix.PlanSafeEscape(
                    snap.PlayerGrid, snap.Terrain, hazards, triggerHazard, monsterCoords,
                    bossAnchorGrid, effHazardMargin, azCanIFrameRoll, ref azTubeSign,
                    allowBallisticRoll: true, chargeEffectDirs: azarianChargeDirs);
                session.AzarianTubeSidestepSign = azTubeSign;
            }
            else
            {
                escape = TacticalPositioningEngine.PlanHazardEscape(
                    snap.PlayerGrid, snap.Terrain, hazards, triggerHazard, monsterCoords,
                    hazardRangePolicy, evasionPolicy, escapeCanRoll, checkRollLanding: !isChilledGroundStepOff && checkForecastLanding,
                    keepoutPoints: keepoutPoints, bossAnchorPos: bossAnchorGrid,
                    forceRollEscalation: !isChilledGroundStepOff && session.ConsecutiveStalledWalkEscapes >= 1,
                    unpulledMobPositions: unpulledMapMobs, arenaOriginPos: arenaOriginGrid,
                    preferredOrbitSign: session.OrbitSign,
                    safeZoneTarget: safeZoneGoal,
                    safeArenaMap: session.SafeArenaMap,
                    cliffHazardPoints: cliffTurrets);

                if (!isChilledGroundStepOff
                    && (escape.Kind == PositioningMoveKind.NoSafeEscape
                        || (session.ConsecutiveStalledWalkEscapes >= 2 && escape.Kind == PositioningMoveKind.WalkKite))
                    && snap.Terrain is not null
                    && (session.ConsecutiveStalledWalkEscapes >= 2
                        || TacticalPositioningEngine.IsCornerTrapped(snap.Terrain, snap.PlayerGrid, out _, out _)))
                {
                    var cornerEscape = TacticalPositioningEngine.PlanCornerBreakout(
                        snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, triggerHazard.Grid,
                        profile.Range, evasionPolicy, escapeCanRoll, keepoutPoints, bossAnchorPos: bossAnchorGrid,
                        unpulledMobPositions: unpulledMapMobs, arenaOriginPos: arenaOriginGrid,
                        cliffHazardPoints: cliffTurrets);
                    if (cornerEscape.Kind == PositioningMoveKind.RollEscape
                        || (escape.Kind == PositioningMoveKind.NoSafeEscape && cornerEscape.Kind == PositioningMoveKind.WalkKite))
                        escape = cornerEscape;
                }
            }

            var insideSevereHazard = triggerHazard.ThreatWeight >= 1.5f
                && WorldModel.ComputeHazardClearance(snap.PlayerGrid, triggerHazard) <= 0f;

            // Anti-livelock breaker (live blackbox inc_20261226_091905): if walk_escape stalled 4+ times in a row
            // with <1.5 cells moved and no safe roll exists (e.g. boxed in by adds against a cliff), fall through
            // to Bucket 3 to attack/clear blockers instead of burning 90 consecutive ticks clicking a wall.
            // EXCEPTION (live blackbox inc_20261228_200928_334): NEVER yield to standing casts while actively
            // sitting inside a lethal moving hazard/Boss AoE (e.g. ObsidianStorm at clear=-13.4)! Force a Space
            // roll escape (or tangential walk step if roll is on CD) so we break out of wall+add traps alive.
            var yieldToAttack = !azarianFixture.HasValue
                && escape.Kind == PositioningMoveKind.WalkKite
                && session.ConsecutiveStalledWalkEscapes >= 4
                && !insideSevereHazard;
            if (!azarianFixture.HasValue
                && escape.Kind == PositioningMoveKind.WalkKite
                && session.ConsecutiveStalledWalkEscapes >= 4
                && insideSevereHazard)
            {
                var awayVec = snap.PlayerGrid - triggerHazard.Grid;
                if (awayVec.LengthSquared() < 0.25f)
                    awayVec = escape.TargetGrid - snap.PlayerGrid;
                if (awayVec.LengthSquared() < 0.25f)
                    awayVec = new NumVec2(1f, 0f);
                var awayUnit = NumVec2.Normalize(awayVec);
                var tangentA = new NumVec2(-awayUnit.Y, awayUnit.X) * session.OrbitSign;
                var tangentB = -tangentA;
                var chosenPt = escape.TargetGrid;
                ReadOnlySpan<NumVec2> emergencyDirs =
                [
                    tangentA,
                    tangentB,
                    NumVec2.Normalize(awayUnit * 0.7f + tangentA * 0.7f),
                    NumVec2.Normalize(awayUnit * 0.7f + tangentB * 0.7f),
                    awayUnit,
                ];
                var bestScore = float.NegativeInfinity;
                for (int ed = 0; ed < emergencyDirs.Length; ed++)
                {
                    var cand = snap.PlayerGrid + emergencyDirs[ed] * 10f;
                    var gx = (int)MathF.Round(cand.X);
                    var gy = (int)MathF.Round(cand.Y);
                    if (snap.Terrain is not null && !snap.Terrain.IsWalkable(gx, gy))
                        continue;
                    var clearScore = WorldModel.ComputeHazardClearance(cand, triggerHazard);
                    if (bossAnchorGrid is { } ba && NumVec2.Distance(cand, ba) < 5.5f)
                        clearScore -= 25f;
                    if (clearScore > bestScore)
                    {
                        bestScore = clearScore;
                        chosenPt = cand;
                    }
                }
                escape = escape with
                {
                    Kind = escapeCanRoll ? PositioningMoveKind.RollEscape : PositioningMoveKind.WalkKite,
                    TargetGrid = chosenPt,
                    Reason = $"forced_stall_breakout:{triggerHazard.ShortName}(stalls={session.ConsecutiveStalledWalkEscapes},to={chosenPt.X:F0},{chosenPt.Y:F0})",
                };
                session.ConsecutiveStalledWalkEscapes = 0;
                session.LastWalkEscapeOriginGrid = null;
            }

            if (yieldToAttack)
            {
                session.ConsecutiveStalledWalkEscapes = 0;
                session.LastWalkEscapeOriginGrid = null;
                candidates.Add(new CombatCandidateRecord("Hazard", CombatDecisionKind.HazardEscape, "", triggerHazard.ShortName, "walk_escape_stall_yield_to_attack", false, "stalled_walk_4x"));
            }
            else if (escape.Kind == PositioningMoveKind.NoSafeEscape)
            {
                if (isChilledGroundStepOff)
                    session.LastChilledGroundStepOffUtc = now;
                candidates.Add(new CombatCandidateRecord("Hazard", CombatDecisionKind.HazardEscape, "", triggerHazard.ShortName, "no_safe_escape", false, escape.Reason));
            }
            else
            {
                var escapeGoal = escape.TargetGrid;
                var forceRollIceBreath = false;
                // Live-verified on Geonor Phase 2 (inc_20261227_214055): BaronBossIceBreath sprays a dense cone of
                // 30+ projectiles; NEVER let walk_escape dive into minMob=4 in front of the wolf and get frozen solid!
                // Instead, roll/step perpendicularly away from the wolf out of the breath cone.
                if (!wolfFogCenter.HasValue
                    && !string.IsNullOrEmpty(triggerHazard.ShortName)
                    && triggerHazard.ShortName.Contains("BaronBossIceBreath", StringComparison.OrdinalIgnoreCase)
                    && bossAnchorGrid is { } iceWolfPos
                    && NumVec2.Distance(escapeGoal, iceWolfPos) < 18f)
                {
                    var away = snap.PlayerGrid - iceWolfPos;
                    var awayLen = away.Length();
                    var awayDir = awayLen > 0.5f ? away / awayLen : new NumVec2(-1f, 0f);
                    var perpA = new NumVec2(-awayDir.Y, awayDir.X);
                    var perpB = new NumVec2(awayDir.Y, -awayDir.X);
                    var candA = snap.PlayerGrid + NumVec2.Normalize(perpA * 0.85f + awayDir * 0.52f) * 18f;
                    var candB = snap.PlayerGrid + NumVec2.Normalize(perpB * 0.85f + awayDir * 0.52f) * 18f;
                    var walkA = snap.Terrain is null || snap.Terrain.IsWalkable((int)MathF.Round(candA.X), (int)MathF.Round(candA.Y));
                    var walkB = snap.Terrain is null || snap.Terrain.IsWalkable((int)MathF.Round(candB.X), (int)MathF.Round(candB.Y));
                    escapeGoal = (walkA && (!walkB || session.OrbitSign >= 0)) ? candA : (walkB ? candB : snap.PlayerGrid + awayDir * 16f);
                    forceRollIceBreath = escapeCanRoll;
                }
                var forceRollFogCharge = false;
                if (wolfFogCenter is { } fcHaz)
                {
                    escapeGoal = ResolveWolfFogSafePoint(
                        snap.PlayerGrid, escapeGoal, fcHaz,
                        maxSafeRadius: WolfFogPerimeterMaxSafeRadius,
                        orbitRadius: WolfFogPerimeterTargetRadius,
                        snap.Terrain, hazards, monsterCoords, session.OrbitSign, effHazardMargin);
                    var isFogBurstCharge = !isChilledGroundStepOff
                        && (triggerHazard.ThreatWeight >= 1.5f
                            || triggerHazard.TimeToImpactMs is > 0f and <= 450f
                            || triggerHazard.ShortName.Contains("Boss", StringComparison.OrdinalIgnoreCase)
                            || triggerHazard.ShortName.Contains("Effect", StringComparison.OrdinalIgnoreCase)
                            || triggerHazard.ShortName.Contains("Wolf", StringComparison.OrdinalIgnoreCase)
                            || triggerHazard.ShortName.Contains("Dash", StringComparison.OrdinalIgnoreCase)
                            || triggerHazard.ShortName.Contains("Slam", StringComparison.OrdinalIgnoreCase)
                            || triggerHazard.ShortName.Contains("Wave", StringComparison.OrdinalIgnoreCase));
                    if (isFogBurstCharge && escapeCanRoll)
                        forceRollFogCharge = true;
                }
                var (hx, hy) = NavigatorService.ComputeSafeScreenPoint(snap, escapeGoal.X, escapeGoal.Y);
                var actionId = ++session.ActionSeq;
                var isRollEscape = (escape.Kind == PositioningMoveKind.RollEscape || forceRollIceBreath || forceRollFogCharge) && !isChilledGroundStepOff;
                var moveInit = isRollEscape ? "hazard_roll" : (isChilledGroundStepOff ? "chilled_ground_step_off" : "hazard_walk");
                var intent = new StrictActionIntent(actionId, null, moveInit, null, moveInit, escape.Reason);

                var preemptedMove = false;
                var walkEscapeHoldMs = isChilledGroundStepOff ? 160 : (azarianFixture.HasValue ? 190 : 135);
                ActionDispatchResult dRes = isRollEscape
                    ? DispatchAimAndTapAtomic(arbiter, InputPriority.HazardDodge, hx, hy, DodgeRollVk, 40, intent, intentSink, ensureFocused, dryRun, $"dodge_roll:{triggerHazard.ShortName}", ct, actionId)
                    : DispatchPreemptibleMoveClick(arbiter, InputPriority.HazardDodge, hx, hy, walkEscapeHoldMs, intent, intentSink, ensureFocused, dryRun, $"dodge_walk:{triggerHazard.ShortName}", ct, actionId,
                        runtime, world, session, effHazardMargin, playerHpCur, triggerHazard.EntityId, out preemptedMove);

                candidates.Add(new CombatCandidateRecord("Hazard", CombatDecisionKind.HazardEscape, isRollEscape ? "Space" : "LMB", triggerHazard.ShortName, escape.Reason, dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));

                if (dRes.Accepted)
                {
                    session.HazardsDodgeDispatched++;
                    TrackMoveCommandForWatchdog(session, snap, now, escapeGoal);
                    if (isRollEscape)
                    {
                        session.LastHazardDodgeUtc = now;
                        session.LastRollEscapeHazardId = triggerHazard.EntityId;
                        session.LastRollEscapeUtc = now;
                        session.LastRollEscapeOriginGrid = snap.PlayerGrid;
                        session.ConsecutiveStalledWalkEscapes = 0;
                        session.LastWalkEscapeOriginGrid = null;
                    }
                    else if (isChilledGroundStepOff)
                    {
                        session.LastChilledGroundStepOffUtc = now;
                    }
                    else
                    {
                        session.LastWalkEscapeOriginGrid = snap.PlayerGrid;
                        session.LastWalkEscapeUtc = now;
                    }
                    if (prediction != null) session.BossMoves.Dispatched(prediction, vMs);
                    else _hub.MarkCombatHazardHandled(snap.AreaHash, triggerHazard.EntityId, now);
                    var pendingHaz = new PendingActionEvidence
                    {
                        DecisionActionId = actionId,
                        Kind = CombatDecisionKind.HazardEscape,
                        HazardId = triggerHazard.EntityId,
                        Forecast = prediction,
                        TriggerHazard = triggerHazard,
                        HazardCenter = triggerHazard.Grid,
                        HazardRadius = triggerHazard.Radius,
                        PlayerPosBefore = snap.PlayerGrid,
                        PlayerHpBefore = playerHpCur,
                    };
                    return Finish(true, CombatDecisionKind.HazardEscape, CombatEncounterOutcome.InProgress,
                        isRollEscape ? "Space" : "LMB",
                        isChilledGroundStepOff ? $"chilled_ground_step_off:{escape.Reason}" : escape.Reason, moveInit, null, triggerHazard.ShortName, 0f, dRes, hazardState,
                        sleepMs: preemptedMove ? 8 : (IsOfflineSimulator(runtime) ? 55 : (azarianFixture.HasValue ? 8 : 30)), moved: true, dodged: true, pending: pendingHaz);
                }
                return Finish(false, CombatDecisionKind.HazardEscape, CombatEncounterOutcome.InProgress, "",
                    $"hazard_dodge_rejected:{dRes.Reason}", "none", null, triggerHazard.ShortName, 0f, dRes, hazardState, sleepMs: IsOfflineSimulator(runtime) ? 60 : 35);
            }
        }

        if (wolfFogCenter is { } activeFogCenter
            && TryPlanWolfFogPerimeterOrbit(
                snap, activeFogCenter, hostileMonsters, hazards, monsterCoords,
                nearestMobDist, effHazardMargin, session, now, out var fogPlan))
        {
            session.OrbitSign = fogPlan.OrbitSign;
            var (rx, ry) = NavigatorService.ComputeSafeScreenPoint(snap, fogPlan.TargetGrid.X, fogPlan.TargetGrid.Y);
            var actId = ++session.ActionSeq;
            var preemptedFog = false;
            var fogIntent = new StrictActionIntent(actId, null, fogPlan.Tag, null, fogPlan.Tag);
            var doFogRoll = fogPlan.UseRoll && canRoll;
            var dRes = doFogRoll
                ? DispatchAimAndTapAtomic(arbiter, InputPriority.Survival, rx, ry, DodgeRollVk, 40, fogIntent, intentSink, ensureFocused, dryRun, $"{fogPlan.Tag}_roll", ct, actId)
                : DispatchPreemptibleMoveClick(arbiter, InputPriority.Survival, rx, ry, WolfFogOrbitClickHoldMs, fogIntent, intentSink, ensureFocused, dryRun, fogPlan.Tag, ct, actId,
                    runtime, world, session, effHazardMargin, playerHpCur, 0, out preemptedFog);
            var fogKey = doFogRoll ? "Space" : "LMB";
            candidates.Add(new CombatCandidateRecord("Survival", CombatDecisionKind.OrbitStrafe, fogKey, "WolfFogRing",
                $"{fogPlan.Tag}(d={fogPlan.DistFromCenter:F1},blk={fogPlan.BlockerOnRing})", dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
            if (dRes.Accepted)
            {
                if (doFogRoll)
                {
                    session.LastHazardDodgeUtc = now;
                    session.LastRollEscapeUtc = now;
                    session.LastRollEscapeOriginGrid = snap.PlayerGrid;
                }
                session.LastOrbitUtc = now;
                session.LastStutterStrafeUtc = now;
                session.LastWolfFogMoveOriginGrid = snap.PlayerGrid;
                session.LastWolfFogMoveUtc = now;
                session.AttacksSinceLastStrafe = 0;
                TrackMoveCommandForWatchdog(session, snap, now, fogPlan.TargetGrid);
                return Finish(true, CombatDecisionKind.OrbitStrafe, CombatEncounterOutcome.InProgress, fogKey,
                    $"{fogPlan.Tag}(d={fogPlan.DistFromCenter:F1}->{WolfFogPerimeterTargetRadius:F1})", fogPlan.Tag, null, "WolfFogRing", fogPlan.DistFromCenter,
                    dRes, hazardState, preemptedFog ? 16 : 25, moved: true, dodged: doFogRoll);
            }
        }

        // ── BUCKET 3: TARGET RESOLUTION & HONEST MISSING/DEATH DETECTION ──
        Poe2Live.EntityDot? bossEntity = null;
        Poe2Live.EntityDot? missingBossDefendTarget = null;
        BossTacticalProfile? bossStrat = null;
        if (spec.IsBossEncounter)
        {
            var bossLookup = ResolveBossEntity(snap, world, spec, session);
            if (bossLookup.State == BossLookupState.ConfirmedDead)
            {
                return Finish(false, CombatDecisionKind.None, CombatEncounterOutcome.ConfirmedKilled, "",
                    "boss_confirmed_killed", "none", session.TrackedTargetId, session.TrackedTargetName, 0f, null, hazardState, 20);
            }
            if (bossLookup.State == BossLookupState.TemporarilyMissing)
            {
                session.TrackedTargetMissingSinceUtc ??= now;
                var missingMs = (now - session.TrackedTargetMissingSinceUtc.Value).TotalMilliseconds;
                if (missingMs < MissingBossGraceMs)
                {
                    var bossLastSeenAlive = session.TrackedTargetId is { } tidAlive
                        && (!session.LastSeenEnemyHp.TryGetValue(tidAlive, out var lastBossHp) || lastBossHp > 0);
                    var distToLastBoss = session.LastKnownBossGrid is { } lastBossPt
                        ? (lastBossPt - snap.PlayerGrid).Length()
                        : 0f;
                    var driftedFarFromBoss = bossLastSeenAlive
                        && session.LastKnownBossGrid.HasValue
                        && distToLastBoss > 70f;
                    var closeHostile = hostileMonsters
                        .Where(m => m.IsAlive && m.IsTargetable && (m.Grid - snap.PlayerGrid).Length() <= 24f)
                        .OrderBy(m => (m.Grid - snap.PlayerGrid).Length())
                        .FirstOrDefault();
                    if (closeHostile.Id == 0)
                    {
                        closeHostile = hostileMonsters
                            .Where(m => m.IsAlive && (m.Grid - snap.PlayerGrid).Length() <= 24f)
                            .OrderBy(m => (m.Grid - snap.PlayerGrid).Length())
                            .FirstOrDefault();
                    }
                    var hasCloseHostile = closeHostile.Id != 0;
                    var closeHostileDist = hasCloseHostile ? (closeHostile.Grid - snap.PlayerGrid).Length() : 999f;

                    // NEVER stand frozen in WaitMissing under fire, in hazard, or after drifting >70 cells out of Boss AOI!
                    if (hasCloseHostile && (closeHostileDist <= 20f || !driftedFarFromBoss))
                    {
                        missingBossDefendTarget = closeHostile;
                    }
                    else if (driftedFarFromBoss && spec.AllowChase && session.LastKnownBossGrid is { } returnBossGrid)
                    {
                        var stepBack = MathF.Min(16f, MathF.Max(6f, distToLastBoss - 36f));
                        var backGoal = ComputeApproachWaypoint(snap, returnBossGrid, 36f, stepBack, hazards, effHazardMargin, session, keepoutPoints);
                        var (bx, by) = NavigatorService.ComputeSafeScreenPoint(snap, backGoal.X, backGoal.Y);
                        var actId = ++session.ActionSeq;
                        var dRes = DispatchPreemptibleMoveClick(arbiter, InputPriority.Combat, bx, by, 140,
                            new StrictActionIntent(actId, session.TrackedTargetId, "reengage_missing_boss", null, "reengage_missing_boss"),
                            intentSink, ensureFocused, dryRun, "reengage_missing_boss", ct, actId,
                            runtime, world, session, effHazardMargin, playerHpCur, 0, out var preemptedBack);
                        candidates.Add(new CombatCandidateRecord("Positioning", CombatDecisionKind.Approach, "LMB", session.TrackedTargetName,
                            $"reengage_missing_boss({distToLastBoss:F1})", dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
                        if (dRes.Accepted)
                        {
                            TrackMoveCommandForWatchdog(session, snap, now, backGoal);
                            return Finish(true, CombatDecisionKind.Approach, CombatEncounterOutcome.InProgress, "LMB",
                                $"reengage_missing_boss({distToLastBoss:F1})", "reengage_missing_boss",
                                session.TrackedTargetId, session.TrackedTargetName, distToLastBoss, dRes, hazardState,
                                preemptedBack ? 16 : 45, moved: true);
                        }
                        if (hasCloseHostile)
                            missingBossDefendTarget = closeHostile;
                    }
                    else if (inHazard)
                    {
                        var emergGoal = ComputeEmergencyHazardStep(snap, triggerHazard, hazards, bossAnchorGrid, keepoutPoints);
                        if (emergGoal is { } eg)
                        {
                            var (ex, ey) = NavigatorService.ComputeSafeScreenPoint(snap, eg.X, eg.Y);
                            var actId = ++session.ActionSeq;
                            var dRes = DispatchPreemptibleMoveClick(arbiter, InputPriority.HazardDodge, ex, ey, 120,
                                new StrictActionIntent(actId, null, "missing_boss_hazard_step", null, "missing_boss_hazard_step"),
                                intentSink, ensureFocused, dryRun, "missing_boss_hazard_step", ct, actId,
                                runtime, world, session, effHazardMargin, playerHpCur, triggerHazard.EntityId, out var preemptedEmerg);
                            candidates.Add(new CombatCandidateRecord("Hazard", CombatDecisionKind.HazardEscape, "LMB", triggerHazard.ShortName,
                                "missing_boss_hazard_step", dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
                            if (dRes.Accepted)
                            {
                                TrackMoveCommandForWatchdog(session, snap, now, eg);
                                return Finish(true, CombatDecisionKind.HazardEscape, CombatEncounterOutcome.InProgress, "LMB",
                                    $"missing_boss_hazard_step:{triggerHazard.ShortName}", "missing_boss_hazard_step",
                                    session.TrackedTargetId, session.TrackedTargetName, distToLastBoss, dRes, hazardState,
                                    preemptedEmerg ? 16 : 30, moved: true, dodged: true);
                            }
                        }
                    }

                    if (missingBossDefendTarget is null)
                    {
                        candidates.Add(new CombatCandidateRecord("Perception", CombatDecisionKind.WaitMissing, "", session.TrackedTargetName, $"boss_temp_missing({missingMs:F0}ms)", true));
                        return Finish(true, CombatDecisionKind.WaitMissing, CombatEncounterOutcome.InProgress, "",
                            $"boss_temp_missing_wait({missingMs:F0}ms)", "none", session.TrackedTargetId, session.TrackedTargetName, 0f, null, hazardState, 65);
                    }
                }
                else
                {
                    return Finish(false, CombatDecisionKind.None, CombatEncounterOutcome.TemporarilyMissing, "",
                        "boss_missing_unconfirmed", "none", session.TrackedTargetId, session.TrackedTargetName, 0f, null, hazardState, 20);
                }
            }
            else if (bossLookup.State == BossLookupState.NeverFound)
            {
                return Finish(false, CombatDecisionKind.None, CombatEncounterOutcome.OutOfRange, "",
                    "boss_not_found", "none", null, "", 0f, null, hazardState, 20);
            }
            else
            {
                session.TrackedTargetMissingSinceUtc = null;
                if (bossLookup.Entity is not { } foundBoss)
                    return Finish(false, CombatDecisionKind.None, CombatEncounterOutcome.OutOfRange, "", "boss_not_found", "none", null, "", 0f, null, hazardState, 20);
                bossEntity = foundBoss;
                session.TrackedTargetId = foundBoss.Id;
                session.TrackedTargetName = ExtractShortName(foundBoss.Metadata);
                session.LastKnownBossGrid = foundBoss.Grid;
                bossAnchorGrid = foundBoss.Grid;
                bossStrat = spec.OverrideBossProfile ?? BossStrategyRegistry.Match(foundBoss.Metadata, snap.AreaCode);

                if (TryMatchScriptedBossExecution(snap, foundBoss, out var execSpec, out var finisherNpc))
                {
                    var finisherName = ExtractShortName(finisherNpc.Metadata).TrimEnd('_');
                    if (string.IsNullOrEmpty(finisherName))
                        finisherName = execSpec.FinisherNpcPattern;
                    var finisherDist = (finisherNpc.Grid - snap.PlayerGrid).Length();
                    var execReason = $"boss_execution_ready:{finisherName}";
                    candidates.Add(new CombatCandidateRecord("ScriptedExecution", CombatDecisionKind.WaitPhase, "",
                        finisherName, execReason, true));
                    return Finish(true, CombatDecisionKind.WaitPhase, CombatEncounterOutcome.ScriptedExecutionReady, "",
                        execReason, "none", foundBoss.Id, session.TrackedTargetName, finisherDist, null, hazardState, 20);
                }
            }
        }

        Poe2Live.EntityDot? primaryOpt = null;
        if (missingBossDefendTarget is { } defendAdd)
        {
            primaryOpt = defendAdd;
        }
        else if (bossEntity is { } be)
        {
            primaryOpt = be;
            if (bossStrat is { PrioritizeAdds: true })
            {
                var bossDistNow = (be.Grid - snap.PlayerGrid).Length();
                var bossHpRatio = be.HpMax > 0 ? (float)be.HpCur / be.HpMax : 1f;
                var nearbyAddCount = hostileMonsters.Count(m =>
                    m.Id != be.Id
                    && !WorldModel.IsDestructibleWallMonster(m)
                    && m.IsTargetable
                    && (m.Grid - snap.PlayerGrid).Length() <= 26f);
                // Execute phase (Boss <= 22% HP): keep clearing adds up to 26 cells if >= 3 adds swarm us,
                // otherwise only switch to melee body-blockers (<= 12 cells).
                // During Count Geonor Phase 2 Wolf Fog, prioritize werewolf adds inside the safe clearing up to 42 cells
                // while the Boss stands on the mist rim so we never starve add clear or wait until melee contact.
                var isOfflineAddPriority = IsOfflineSimulator(runtime) || runtime.Clock is POE2Radar.Core.Time.VirtualClock;
                var maxAddPriorityRadius = wolfFogCenter.HasValue
                    ? 42f
                    : (isOfflineAddPriority
                        ? (bossHpRatio <= 0.22f ? 9f : (bossDistNow <= 60f ? 20f : 12f))
                        : (bossHpRatio <= 0.22f
                            ? (nearbyAddCount >= 3 ? 26f : 12f)
                            : (bossDistNow <= 60f ? 32f : 18f)));
                var closeAdd = hostileMonsters
                    .Where(m => m.Id != be.Id
                        && !WorldModel.IsDestructibleWallMonster(m)
                        && (!wolfFogCenter.HasValue || !(m.Metadata ?? "").Contains("BaronBoss", StringComparison.OrdinalIgnoreCase))
                        && (m.Grid - snap.PlayerGrid).Length() <= maxAddPriorityRadius
                        && m.IsTargetable)
                    .OrderBy(m => (m.Grid - snap.PlayerGrid).Length())
                    .FirstOrDefault();
                if (closeAdd.Id != 0)
                    primaryOpt = closeAdd;
            }
            else
            {
                // Even when Boss ignores endless summoned melee adds (e.g. Rust King skeletons), quickly clear nearby
                // wild ranged/caster map intruders (e.g. SnakeFlowerMan / RisenArbalest) shooting us in the back!
                var bossHpRatio = be.HpMax > 0 ? (float)be.HpCur / be.HpMax : 1f;
                if (bossHpRatio > 0.20f)
                {
                    var wildRangedIntruder = hostileMonsters
                        .Where(m => m.Id != be.Id
                            && m.IsTargetable
                            && (m.Grid - snap.PlayerGrid).Length() <= 32f
                            && !(m.Metadata ?? "").Contains("Boss", StringComparison.OrdinalIgnoreCase)
                            && ((m.Metadata ?? "").Contains("SnakeFlower", StringComparison.OrdinalIgnoreCase)
                                || (m.Metadata ?? "").Contains("Arbalest", StringComparison.OrdinalIgnoreCase)
                                || (m.Metadata ?? "").Contains("Bow", StringComparison.OrdinalIgnoreCase)
                                || (m.Metadata ?? "").Contains("Crossbow", StringComparison.OrdinalIgnoreCase)
                                || (m.Metadata ?? "").Contains("Shaman", StringComparison.OrdinalIgnoreCase)
                                || (m.Metadata ?? "").Contains("Caster", StringComparison.OrdinalIgnoreCase)))
                        .OrderBy(m => (m.Grid - snap.PlayerGrid).Length())
                        .FirstOrDefault();
                    if (wildRangedIntruder.Id != 0)
                        primaryOpt = wildRangedIntruder;
                }
            }
        }
        else if (hostileMonsters.Count > 0)
        {
            var hasRevivingMinions = snap.Entities.Any(e =>
                (e.Metadata ?? "").Contains("RevivingMinions", StringComparison.OrdinalIgnoreCase));
            primaryOpt = PickPriorityTarget(hostileMonsters, snap.PlayerGrid, hasRevivingMinions);
        }
        else
        {
            var dormant = world.FindBosses(spec.EngageRadius + 20f, includeDormant: true)
                .FirstOrDefault(b => b.IsAlive && !b.IsTargetable && !world.IsBlacklisted(b.Id));
            if (dormant.Id != 0)
                primaryOpt = dormant;
        }

        if (primaryOpt is not { } primary)
        {
            return Finish(false, CombatDecisionKind.None, CombatEncounterOutcome.AreaCleared, "",
                "no_target", "none", null, "", 0f, null, hazardState, 40);
        }

        var isMinionSummoner = profile.Archetype == CombatArchetype.MinionSummoner;
        var isRangedArchetype = profile.Archetype is CombatArchetype.RangedKite or CombatArchetype.MinionSummoner;
        var primaryIsAzarian = !string.IsNullOrEmpty(primary.Metadata)
            && primary.Metadata.Contains("ForsakenSon", StringComparison.OrdinalIgnoreCase);
        var bossInRecovery = !primaryIsAzarian
            && session.Velocity.GetVelocity(primary.Id).Length() < 4.0f
            && ((bossEntity?.Action is { Phase: Poe2Live.ActorActionPhase.Recovery })
                || (primary.Action is { Phase: Poe2Live.ActorActionPhase.Recovery }));
        var primaryDist = (primary.Grid - snap.PlayerGrid).Length();
        var primaryName = ExtractShortName(primary.Metadata);
        var maxUsableSkillRange = ResolveMaxUsableOffensiveSkillRange(profile, observedBar, session, now);
        var primaryIsBossLike = primary.IsBoss || primary.Rarity == Poe2Live.Rarity.Unique;
        var isOfflineSim = IsOfflineSimulator(runtime);
        // Respect Boss strategies that explicitly request LONGER spacing (>= 32f, e.g. Lachlann's chilled ground
        // at 36..54f) instead of clamping them down to the profile's shorter default 26f floor!
        var baseMinRange = !isOfflineSim && bossStrat is not null && isRangedArchetype && bossStrat.PreferredMinRange >= 20f
            ? (bossStrat.PreferredMinRange >= 30f
                ? MathF.Max(profile.Range.PreferredMinRange, bossStrat.PreferredMinRange)
                : MathF.Min(profile.Range.PreferredMinRange, bossStrat.PreferredMinRange))
            : MathF.Max(profile.Range.PreferredMinRange, isRangedArchetype ? (bossStrat?.PreferredMinRange ?? 0f) : 0f);
        var effMinRange = spec.OverrideMinRange ?? baseMinRange;
        if (isMinionSummoner && !spec.OverrideMinRange.HasValue)
            effMinRange = MathF.Max(effMinRange, primaryIsBossLike ? (isOfflineSim ? 26f : 20f) : 14f);
        if (spec.IsBossEncounter && !primaryIsBossLike && !spec.OverrideMinRange.HasValue)
            effMinRange = MathF.Min(effMinRange, 14f);
        if (isRangedArchetype
            && primaryIsBossLike
            && primary.Action is null
            && !spec.OverrideMinRange.HasValue
            && maxUsableSkillRange >= 34f)
        {
            effMinRange = MathF.Max(effMinRange, isOfflineSim
                ? (bossStrat is { PreferredMaxRange: <= 42f } ? bossStrat.PreferredMinRange : 26f)
                : (bossStrat is { PreferredMaxRange: <= 44f } ? bossStrat.PreferredMinRange : 22f));
        }
        var profileMax = profile.Range.PreferredMaxRange > 0 ? profile.Range.PreferredMaxRange : 46f;
        var bossMax = bossStrat?.PreferredMaxRange ?? 48f;
        var tightBossStrat = bossStrat is { PreferredMaxRange: <= 36f } && !spec.OverrideMaxRange.HasValue;
        var isLiveMinionBossKite = IsLiveGameRuntime(runtime, arbiter)
            && isMinionSummoner
            && spec.IsBossEncounter
            && primaryIsBossLike
            && !tightBossStrat;
        var effectiveRangeCap = isLiveMinionBossKite
            ? MathF.Max(maxUsableSkillRange, MathF.Max(profileMax, bossMax))
            : maxUsableSkillRange;
        var effMaxRange = spec.OverrideMaxRange.HasValue
            ? MathF.Min(effectiveRangeCap, spec.OverrideMaxRange.Value)
            : tightBossStrat
                ? MathF.Min(effectiveRangeCap, bossMax)
                : MathF.Min(effectiveRangeCap, isRangedArchetype ? MathF.Max(profileMax, bossMax) : MathF.Min(profileMax, bossMax));
        if (tightBossStrat && !spec.OverrideMinRange.HasValue)
            effMinRange = MathF.Min(effMinRange, bossStrat!.PreferredMinRange);
        if (isMinionSummoner && !spec.OverrideMaxRange.HasValue && !tightBossStrat)
            effMaxRange = MathF.Min(effectiveRangeCap, MathF.Max(effMaxRange, effMinRange + 14f));
        if (!spec.OverrideMinRange.HasValue && effMaxRange > 0f && effMinRange > effMaxRange - 4f)
            effMinRange = MathF.Max(MathF.Min(profile.Range.PreferredMinRange, effMaxRange - 4f), MathF.Min(6f, effMaxRange * 0.5f));
        var effKiteHp = spec.OverrideKiteHpPct ?? MathF.Max(profile.Range.KiteHpPct, bossStrat?.KiteHpPct ?? 0f);

        var effRangePolicy = new CombatRangePolicy
        {
            EngageRadius = profile.Range.EngageRadius,
            PreferredMinRange = effMinRange,
            PreferredMaxRange = effMaxRange,
            IdealBandMin = tightBossStrat ? effMinRange + 1f : MathF.Max(effMinRange, profile.Range.IdealBandMin),
            IdealBandMax = tightBossStrat ? MathF.Max(effMinRange + 4f, effMaxRange - 2f) : MathF.Min(effMaxRange, profile.Range.IdealBandMax),
            KiteHpPct = effKiteHp,
            KiteCooldownMs = profile.Range.KiteCooldownMs,
            ForbidRollIntoMonsters = isMinionSummoner || profile.Range.ForbidRollIntoMonsters,
            MinLandingMonsterClearance = isMinionSummoner ? MathF.Max(12f, profile.Range.MinLandingMonsterClearance) : profile.Range.MinLandingMonsterClearance,
            MaxAcceptableLandingEnemies = isMinionSummoner ? 0 : profile.Range.MaxAcceptableLandingEnemies,
        };

        // Minimum-Intervention Roll Budgeting: reserve Space roll for genuine close-range emergencies (< 15.5 cells)
        // or a Boss actively sprinting into melee range (< 16.8 cells with closing speed >= 4 cells/s),
        // never burn emergency_roll_kite when safely at mid/long range (e.g. dist = 25.7).
        var bossVelForCloseIn = session.Velocity.GetVelocity(primary.Id);
        var bossClosingSpeed = primaryDist > 0.5f
            ? NumVec2.Dot(bossVelForCloseIn, (snap.PlayerGrid - primary.Grid) / primaryDist)
            : 0f;
        var bossCloseInRoll = isRangedArchetype
            && (primary.IsBoss || primary.Rarity == Poe2Live.Rarity.Unique)
            && canRoll
            && (primaryDist < 15.0f || (primaryDist < 19.0f && bossClosingSpeed >= 3.5f));
        var emergencyKiteRollAllowed = (hpPct < effKiteHp && primaryDist < 15.5f) || bossCloseInRoll;

        var kitePlan = TacticalPositioningEngine.PlanRangedKite(
            snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
            effRangePolicy, profile.Evasion,
            emergencyLowHp: emergencyKiteRollAllowed,
            canDodgeRoll: canRoll,
            keepoutPoints: keepoutPoints,
            kiteOrbitSign: session.OrbitSign,
            bossAnchorPos: bossAnchorGrid,
            unpulledMobPositions: unpulledMapMobs,
            arenaOriginPos: arenaOriginGrid,
            safeZoneTarget: safeZoneGoal,
            safeArenaMap: session.SafeArenaMap,
            cliffHazardPoints: cliffTurrets);

        var isBossOrRare = primary.IsBoss || primary.Rarity is Poe2Live.Rarity.Rare or Poe2Live.Rarity.Unique;
        // Live-verified on G2_7 Zalmarath (inc_20261229_033748) & G2_9_2 Tor Gul (inc_20261229_163653):
        // TitanBoss hovers over the unwalkable cliff edge of Dais of Reckoning and GiantSkeletonSnakeBoss_ sits
        // inside the unwalkable central pit (WALK_AT_BOSS==0) of PillarArena, causing Walkable-grid LOS to falsely
        // report blocked (16-25 wasted los_blocked_sidestep ticks & 0 Chaos Bolt / Essence Drain casts).
        var isOpenLedgeBoss = !string.IsNullOrEmpty(primary.Metadata)
            && (primary.Metadata.Contains("TitanBoss", StringComparison.OrdinalIgnoreCase)
                || primary.Metadata.Contains("GiantSkeletonSnakeBoss", StringComparison.OrdinalIgnoreCase)
                || primary.Metadata.Contains("GiantSnakeSkeletonBoss", StringComparison.OrdinalIgnoreCase));
        var hasLos = isOpenLedgeBoss || snap.Terrain is null || AStarPathfinder.HasProjectileLineOfSight(
            snap.Terrain.Walkable, snap.Terrain.Width, snap.Terrain.Height,
            (int)MathF.Round(snap.PlayerGrid.X), (int)MathF.Round(snap.PlayerGrid.Y),
            (int)MathF.Round(primary.Grid.X), (int)MathF.Round(primary.Grid.Y));

        // Evaluate skill bar ONCE and share across BOTH plugin context/validation AND built-in rotation!
        var evaluatedSkills = EvaluateSkillBar(profile, observedBar, session, manaPct, Math.Max(1, hostileMonsters.Count), primaryDist, isBossOrRare, now, snap.Minions);

        bool CanCastKey(string key) => evaluatedSkills.Any(s =>
            s.Rule.Key.Equals(key, StringComparison.OrdinalIgnoreCase)
            && s.State is SkillBindingState.Confirmed or SkillBindingState.RecommendedUnverified);

        // ── BUCKET 4: USER CUSTOM JS PLUGIN HOOK (shared validation + full context contract!) ──
        if (!string.IsNullOrWhiteSpace(activePlugin) && primary.IsTargetable)
        {
            var kiteValid = kitePlan.Kind is PositioningMoveKind.WalkKite or PositioningMoveKind.RollEscape;
            var decideCtx = new
            {
                caller = spec.Caller,
                hpPct,
                manaPct,
                esPct,
                isTown,
                inHazard,
                nearestMonsterDist = Math.Round(nearestMobDist, 1),
                monsterCount = hostileMonsters.Count,
                playerX = Math.Round(snap.PlayerGrid.X, 1),
                playerY = Math.Round(snap.PlayerGrid.Y, 1),
                canCastQ = CanCastKey("Q"),
                canCastW = CanCastKey("W"),
                canCastE = CanCastKey("E"),
                canCastR = CanCastKey("R"),
                canCastRMB = CanCastKey("RMB"),
                canCastT = CanCastKey("T"),
                skillStates = evaluatedSkills.ToDictionary(s => s.Rule.Key, s => new { state = s.State.ToString(), reason = s.Reason, delivery = s.DeliveryKind.ToString() }),
                primaryTarget = new
                {
                    id = primary.Id,
                    shortName = primaryName,
                    x = Math.Round(primary.Grid.X, 1),
                    y = Math.Round(primary.Grid.Y, 1),
                    dist = Math.Round(primaryDist, 1),
                    hpPct = Math.Round(primary.HpFraction * 100f, 1),
                    isBoss = primary.IsBoss || primary.Rarity == Poe2Live.Rarity.Unique,
                    rarity = primary.Rarity.ToString(),
                },
                safeKitePoint = new
                {
                    valid = kiteValid,
                    x = Math.Round(kitePlan.TargetGrid.X, 1),
                    y = Math.Round(kitePlan.TargetGrid.Y, 1),
                    kind = kitePlan.Kind.ToString(),
                    isMonsterSafe = kitePlan.IsMonsterSafe,
                },
                suggestedKite = kiteValid
                    ? new { x = Math.Round(kitePlan.TargetGrid.X, 1), y = Math.Round(kitePlan.TargetGrid.Y, 1), kind = kitePlan.Kind.ToString(), isMonsterSafe = kitePlan.IsMonsterSafe }
                    : null,
            };

            var (pDec, pErr) = _hub.Plugins.InvokeOnDecide(activePlugin, decideCtx);
            if (!string.IsNullOrEmpty(pErr))
            {
                candidates.Add(new CombatCandidateRecord("Plugin", CombatDecisionKind.None, "", primaryName, $"plugin_error:{activePlugin}", false, pErr));
                log?.Invoke($"[COMBAT-PLUGIN] {activePlugin} 异常回退: {pErr}");
            }
            else if (pDec is not null && !string.IsNullOrWhiteSpace(pDec.Action))
            {
                var pOutcome = TryExecutePluginProposal(
                    pDec, activePlugin, snap, primary, hostileMonsters, effRangePolicy, profile,
                    evaluatedSkills, observedBar, hasLos, canRoll, manaPct, now,
                    arbiter, session, intentSink, ensureFocused, dryRun, vMs, hazardState,
                    candidates, Finish, ct);
                if (pOutcome is not null)
                    return pOutcome;
            }
        }

        // ── BUCKET 5: UNTARGETABLE / DORMANT PHASE HANDLING ──
        if (!primary.IsTargetable)
        {
            var wakeThreshold = isMinionSummoner ? MathF.Max(26f, effMinRange + 2f) : 22f;
            var wakeStopDist = isMinionSummoner ? MathF.Max(24f, effMinRange) : 18f;
            if (primaryDist > wakeThreshold && spec.AllowChase)
            {
                var goal = ComputeApproachWaypoint(snap, primary.Grid, wakeStopDist, 16f, hazards, effHazardMargin, session, keepoutPoints);
                var (wx, wy) = NavigatorService.ComputeSafeScreenPoint(snap, goal.X, goal.Y);
                var actId = ++session.ActionSeq;
                var dRes = DispatchClickAtomic(arbiter, InputPriority.Combat, wx, wy, MouseButton.Left, 150,
                    new StrictActionIntent(actId, primary.Id, "wake_dormant_boss", null, "wake_dormant_boss"),
                    intentSink, ensureFocused, dryRun, "wake_dormant_boss", ct, actId);
                candidates.Add(new CombatCandidateRecord("Phase", CombatDecisionKind.Approach, "LMB", primaryName, $"wake_dormant({primaryDist:F1}->22)", dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
                if (dRes.Accepted)
                {
                    TrackApproachProgress(session, snap.PlayerGrid);
                    return Finish(true, CombatDecisionKind.Approach, CombatEncounterOutcome.InProgress, "LMB",
                        $"wake_dormant_boss({primaryDist:F1})", "wake_dormant_boss", primary.Id, primaryName, primaryDist, dRes, hazardState, 80, moved: true);
                }
            }
            if (bossStrat is { OrbitStrafe: true } && (now - session.LastOrbitUtc).TotalMilliseconds >= bossStrat.OrbitIntervalMs)
            {
                var orb = TacticalPositioningEngine.PlanSafeOrbitStrafe(
                    snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                    session.OrbitSign, effRangePolicy, profile.Evasion, keepoutPoints,
                    unpulledMobPositions: unpulledMapMobs, arenaOriginPos: arenaOriginGrid,
                    safeZoneTarget: safeZoneGoal, safeArenaMap: session.SafeArenaMap, cliffHazardPoints: cliffTurrets);
                if (orb.Kind != PositioningMoveKind.OrbitStrafe)
                {
                    session.OrbitSign = -session.OrbitSign;
                    orb = TacticalPositioningEngine.PlanSafeOrbitStrafe(
                        snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                        session.OrbitSign, effRangePolicy, profile.Evasion, keepoutPoints,
                        unpulledMobPositions: unpulledMapMobs, arenaOriginPos: arenaOriginGrid,
                        safeZoneTarget: safeZoneGoal, safeArenaMap: session.SafeArenaMap, cliffHazardPoints: cliffTurrets);
                }
                if (orb.Kind == PositioningMoveKind.OrbitStrafe)
                {
                    var (ox, oy) = NavigatorService.ComputeSafeScreenPoint(snap, orb.TargetGrid.X, orb.TargetGrid.Y);
                    var actId = ++session.ActionSeq;
                    var dRes = DispatchClickAtomic(arbiter, InputPriority.Combat, ox, oy, MouseButton.Left, 110,
                        new StrictActionIntent(actId, primary.Id, "orbit_phase", null, "orbit_phase"), intentSink, ensureFocused, dryRun, "orbit_phase", ct, actId);
                    if (dRes.Accepted)
                    {
                        session.LastOrbitUtc = now;
                        return Finish(true, CombatDecisionKind.OrbitStrafe, CombatEncounterOutcome.InProgress, "LMB",
                            "phase_orbit_strafe", "orbit_phase", primary.Id, primaryName, primaryDist, dRes, hazardState, 90, moved: true);
                    }
                }
            }
            candidates.Add(new CombatCandidateRecord("Phase", CombatDecisionKind.WaitPhase, "", primaryName, "target_untargetable_phase", true));
            return Finish(true, CombatDecisionKind.WaitPhase, CombatEncounterOutcome.InProgress, "",
                "target_untargetable_wait", "none", primary.Id, primaryName, primaryDist, null, hazardState, 80);
        }

        // ── BUCKET 6: CORNER BREAKOUT & SPACING / KITING (Deadband + Hysteresis + Minimum Intervention) ──
        // Never fire corner_breakout_roll when safely far from the Boss (e.g. dist >= 22); walk out at 15..22 and reserve Space roll for < 15.
        if (snap.Terrain is not null
            && !azarianFixture.HasValue
            && !bossInRecovery
            && (primaryDist <= 42f || nearestMobDist < 12f)
            && TacticalPositioningEngine.IsCornerTrapped(snap.Terrain, snap.PlayerGrid, out _, out _)
            && (nearestMobDist < 22f
                || (kitePlan.Kind == PositioningMoveKind.NoSafeEscape && nearestMobDist < MathF.Max(effMinRange + 6f, 28f)))
            && (now - session.LastKiteUtc).TotalMilliseconds >= 250)
        {
            var allowBreakoutRoll = canRoll && (nearestMobDist < 15f || hpPct < 35f || kitePlan.Kind == PositioningMoveKind.NoSafeEscape);
            var breakout = TacticalPositioningEngine.PlanCornerBreakout(
                snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                effRangePolicy, profile.Evasion, allowBreakoutRoll, keepoutPoints, bossAnchorPos: bossAnchorGrid,
                unpulledMobPositions: unpulledMapMobs, arenaOriginPos: arenaOriginGrid,
                cliffHazardPoints: cliffTurrets);
            if (breakout.Kind is PositioningMoveKind.RollEscape or PositioningMoveKind.WalkKite)
            {
                var (bx, by) = NavigatorService.ComputeSafeScreenPoint(snap, breakout.TargetGrid.X, breakout.TargetGrid.Y);
                var actId = ++session.ActionSeq;
                var isRoll = breakout.Kind == PositioningMoveKind.RollEscape;
                var initName = isRoll ? "corner_breakout_roll" : "corner_breakout_walk";
                var intent = new StrictActionIntent(actId, primary.Id, initName, null, initName, breakout.Reason);
                var preemptedBreakout = false;
                ActionDispatchResult dRes = isRoll
                    ? DispatchAimAndTapAtomic(arbiter, InputPriority.HazardDodge, bx, by, DodgeRollVk, 40, intent, intentSink, ensureFocused, dryRun, initName, ct, actId)
                    : DispatchPreemptibleMoveClick(arbiter, InputPriority.Combat, bx, by, 180, intent, intentSink, ensureFocused, dryRun, initName, ct, actId,
                        runtime, world, session, effHazardMargin, playerHpCur, 0, out preemptedBreakout);

                candidates.Add(new CombatCandidateRecord("Positioning", CombatDecisionKind.Kite, isRoll ? "Space" : "LMB", primaryName, breakout.Reason, dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
                if (dRes.Accepted)
                {
                    session.LastKiteUtc = now;
                    TrackMoveCommandForWatchdog(session, snap, now, breakout.TargetGrid);
                    if (isRoll)
                    {
                        session.LastHazardDodgeUtc = now;
                        session.LastKiteRollUtc = now;
                        session.LastKiteRollOriginGrid = snap.PlayerGrid;
                    }
                    return Finish(true, CombatDecisionKind.Kite, CombatEncounterOutcome.InProgress,
                        isRoll ? "Space" : "LMB",
                        breakout.Reason, initName, primary.Id, primaryName, primaryDist, dRes, hazardState, preemptedBreakout ? 16 : 35, moved: true, dodged: isRoll);
                }
            }
        }

        // Never cancel an in-flight kite_roll / corner_breakout_roll at 90ms to stand still casting in Boss melee range!
        var meleeDangerDist = isRangedArchetype && spec.IsBossEncounter ? MathF.Min(effMinRange * 0.72f, 18.5f) : 0f;
        var kiteRollInFlight = !IsOfflineSimulator(runtime)
            && meleeDangerDist > 0f
            && primaryDist < meleeDangerDist
            && session.LastKiteRollUtc != DateTime.MinValue
            && (now - session.LastKiteRollUtc).TotalMilliseconds < 240
            && session.LastKiteRollOriginGrid is { } krOrig
            && NumVec2.Distance(snap.PlayerGrid, krOrig) < 5.0f;
        if (kiteRollInFlight)
        {
            candidates.Add(new CombatCandidateRecord("Positioning", CombatDecisionKind.Kite, "", primaryName, "kite_roll_in_flight_wait", false, "roll_in_flight"));
            return Finish(true, CombatDecisionKind.Kite, CombatEncounterOutcome.InProgress, "",
                "kite_roll_in_flight_wait", "kite_roll_in_flight", primary.Id, primaryName, primaryDist, null, hazardState, sleepMs: 25);
        }

        var criticallyCloseRanged = isRangedArchetype && spec.IsBossEncounter && primaryDist < effMinRange * 0.72f;
        var inBossMeleeDanger = meleeDangerDist > 0f && primaryDist < meleeDangerDist;
        var pointBlankBossDanger = !isOfflineSim && inBossMeleeDanger && primaryDist < 14.5f && hpPct < effKiteHp
            && (primaryIsBossLike || !wolfFogCenter.HasValue || primaryDist < 6.5f);
        var effKiteCooldownMs = pointBlankBossDanger
            ? 55
            : (wolfFogCenter.HasValue && !primaryIsBossLike
                ? Math.Max(480, effRangePolicy.KiteCooldownMs)
                : (inBossMeleeDanger
                    ? (isOfflineSim ? 120 : 75)
                    : (criticallyCloseRanged
                        ? Math.Min(isOfflineSim ? 320 : 260, Math.Max(isOfflineSim ? 200 : 160, effRangePolicy.KiteCooldownMs))
                        : Math.Max(400, effRangePolicy.KiteCooldownMs))));
        var kiteWalkHoldMs = criticallyCloseRanged ? 240 : (isMinionSummoner ? 185 : 130);
        var whiffPunishSafeFloor = isRangedArchetype && primaryIsBossLike
            ? (effMinRange >= 26f ? MathF.Max(effMinRange - 2f, 26f) : MathF.Min(effMinRange * 0.85f, 20f))
            : MathF.Min(effMinRange * 0.72f, 14f);
        var suppressKiteForWhiffPunish = bossInRecovery
            && hpPct >= effKiteHp
            && primaryDist >= whiffPunishSafeFloor;
        // Deadband + Hysteresis: enter kite when primaryDist < effMinRange (or low HP & close < effMinRange + 2.5),
        // exit back to stable DPS Deadband once primaryDist >= effMinRange + 3.5 so the character holds ground and casts.
        var kiteEnterDist = hpPct < effKiteHp
            ? MathF.Max(effMinRange, MathF.Min(effMinRange + 2.5f, MathF.Max(effMinRange, effMaxRange - 4f)))
            : effMinRange;
        var kiteExitDist = effMinRange + 3.5f;
        if (primaryDist < kiteEnterDist)
            session.KiteHysteresisActive = true;
        else if (primaryDist >= kiteExitDist)
            session.KiteHysteresisActive = false;

        var compactSafeMapReloc = session.SafeArenaMap is { } smReloc
            && (smReloc.BoundsMax.X - smReloc.BoundsMin.X) <= 76f;
        var safeZoneWallClearThresh = compactSafeMapReloc ? 3f : 7f;
        var needsSafeZoneRelocate = !IsOfflineSimulator(runtime)
            && !wolfFogCenter.HasValue
            && !primaryIsAzarian
            && spec.IsBossEncounter
            && isRangedArchetype
            && !bossInRecovery
            && safeZoneSelection is { } szSel
            && (szSel.CurrentWallClearance <= safeZoneWallClearThresh || (szSel.CurrentNearbyPools >= 3 && szSel.AnchorNearbyPools == 0))
            && (now - session.LastKiteUtc).TotalMilliseconds >= 650;
        if (needsSafeZoneRelocate && safeZoneSelection is { } szReloc)
        {
            var szMove = TacticalPositioningEngine.PlanSafeOrbitStrafe(
                snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                session.OrbitSign, effRangePolicy, profile.Evasion, keepoutPoints,
                unpulledMobPositions: unpulledMapMobs, arenaOriginPos: arenaOriginGrid,
                safeZoneTarget: szReloc.AnchorGrid,
                safeArenaMap: session.SafeArenaMap,
                cliffHazardPoints: cliffTurrets);
            if (szMove.Kind == PositioningMoveKind.OrbitStrafe)
            {
                var (szx, szy) = NavigatorService.ComputeSafeScreenPoint(snap, szMove.TargetGrid.X, szMove.TargetGrid.Y);
                var actId = ++session.ActionSeq;
                var dRes = DispatchPreemptibleMoveClick(arbiter, InputPriority.Combat, szx, szy, 145,
                    new StrictActionIntent(actId, primary.Id, "safe_zone_relocate", null, "safe_zone_relocate",
                        $"safe_zone(wc={szReloc.CurrentWallClearance:F0},pools={szReloc.CurrentNearbyPools}->{szReloc.AnchorNearbyPools})"),
                    intentSink, ensureFocused, dryRun, "safe_zone_relocate", ct, actId,
                    runtime, world, session, effHazardMargin, playerHpCur, 0, out var preemptedSz);
                if (dRes.Accepted)
                {
                    session.LastKiteUtc = now;
                    session.LastOrbitUtc = now;
                    session.AttacksSinceLastStrafe = 0;
                    TrackMoveCommandForWatchdog(session, snap, now, szMove.TargetGrid);
                    return Finish(true, CombatDecisionKind.OrbitStrafe, CombatEncounterOutcome.InProgress, "LMB",
                        $"safe_zone_relocate(wc={szReloc.CurrentWallClearance:F0},pools={szReloc.CurrentNearbyPools}->{szReloc.AnchorNearbyPools})",
                        "safe_zone_relocate", primary.Id, primaryName, primaryDist, dRes, hazardState, preemptedSz ? 16 : 35, moved: true);
                }
            }
        }

        var farOutsideBossArena = bossEntity is { } aliveBoss
            && (aliveBoss.Grid - snap.PlayerGrid).Length() > effMaxRange + 6f
            && !primaryIsBossLike
            && hpPct >= effKiteHp
            && nearestMobDist >= 10f;
        var bossDistForAddClear = bossEntity is { } beAdd
            ? (beAdd.Grid - snap.PlayerGrid).Length()
            : 999f;
        var hasReadyAntiAddSkill = isMinionSummoner
            && !primaryIsBossLike
            && !inHazard
            && evaluatedSkills.Any(s =>
                s.State is SkillBindingState.Confirmed or SkillBindingState.RecommendedUnverified
                && (IsFlameWallSkill(s)
                    || string.Equals(s.Rule.SkillCategory, "MinionCommand", StringComparison.OrdinalIgnoreCase)
                    || MatchesSkillToken(s, "arsonist", "sniper")));
        // Prevent endless spacing kites from starving Flame Wall / Skeletal Arsonist casts while melee hyenas chase us.
        var yieldKiteForAddClear = hasReadyAntiAddSkill
            && spec.IsBossEncounter
            && bossDistForAddClear >= 22f
            && (hpPct >= 45f || session.ConsecutiveKitesWithoutCast >= 3)
            && session.ConsecutiveKitesWithoutCast >= 2;
        var needsSpacingKite = session.KiteHysteresisActive
            && (primaryDist < kiteExitDist)
            && !farOutsideBossArena
            && !yieldKiteForAddClear;

        if (!suppressKiteForWhiffPunish
            && needsSpacingKite
            && (azarianFixture.HasValue || kitePlan.Kind is PositioningMoveKind.WalkKite or PositioningMoveKind.RollEscape)
            && (now - session.LastKiteUtc).TotalMilliseconds >= effKiteCooldownMs)
        {
            var effectiveKitePlan = kitePlan;
            if (azarianFixture is { } azKiteFix)
            {
                var kRailSide = session.AzarianRailSide;
                var kTubeSign = session.AzarianTubeSidestepSign;
                var kWindingUp = primary.Action is { Phase: Poe2Live.ActorActionPhase.Startup or Poe2Live.ActorActionPhase.Active };
                effectiveKitePlan = azKiteFix.PlanCentralRailMove(
                    snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                    kWindingUp, effHazardMargin, ref kRailSide, ref kTubeSign, azarianChargeDirs);
                session.AzarianRailSide = kRailSide;
                session.AzarianTubeSidestepSign = kTubeSign;
            }
            var kiteTarget = effectiveKitePlan.TargetGrid;
            if (wolfFogCenter is { } fcKite)
            {
                kiteTarget = ResolveWolfFogSafePoint(
                    snap.PlayerGrid, kiteTarget, fcKite, maxSafeRadius: WolfFogPerimeterMaxSafeRadius, orbitRadius: WolfFogPerimeterTargetRadius,
                    snap.Terrain, hazards, monsterCoords, session.OrbitSign, effHazardMargin);
            }
            var (kx, ky) = NavigatorService.ComputeSafeScreenPoint(snap, kiteTarget.X, kiteTarget.Y);
            var actId = ++session.ActionSeq;
            var useKiteRoll = !azarianFixture.HasValue && effectiveKitePlan.Kind == PositioningMoveKind.RollEscape && !wolfFogCenter.HasValue;
            var initName = useKiteRoll ? "kite_roll" : "kite_walk";
            var intent = new StrictActionIntent(actId, primary.Id, initName, null, initName, effectiveKitePlan.Reason);
            var preemptedKite = false;
            var effKiteHoldMs = azarianFixture.HasValue ? 190 : kiteWalkHoldMs;
            ActionDispatchResult dRes = useKiteRoll
                ? DispatchAimAndTapAtomic(arbiter, InputPriority.Combat, kx, ky, DodgeRollVk, 40, intent, intentSink, ensureFocused, dryRun, "kite_roll", ct, actId)
                : DispatchPreemptibleMoveClick(arbiter, InputPriority.Combat, kx, ky, effKiteHoldMs, intent, intentSink, ensureFocused, dryRun, "kite_walk", ct, actId,
                    runtime, world, session, effHazardMargin, playerHpCur, 0, out preemptedKite);

            candidates.Add(new CombatCandidateRecord("Positioning", CombatDecisionKind.Kite, useKiteRoll ? "Space" : "LMB", primaryName, effectiveKitePlan.Reason, dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
            if (dRes.Accepted)
            {
                session.LastKiteUtc = now;
                session.ConsecutiveKitesWithoutCast++;
                TrackMoveCommandForWatchdog(session, snap, now, kiteTarget);
                if (useKiteRoll)
                {
                    session.LastHazardDodgeUtc = now;
                    session.LastKiteRollUtc = now;
                    session.LastKiteRollOriginGrid = snap.PlayerGrid;
                }
                if (IsNearTerrainWall(snap.Terrain, kiteTarget)
                    && (session.SafeArenaMap is null || session.SafeArenaMap.GetWallClearance(kiteTarget) < 5f))
                    session.OrbitSign = -session.OrbitSign;
                return Finish(true, CombatDecisionKind.Kite, CombatEncounterOutcome.InProgress,
                    useKiteRoll ? "Space" : "LMB",
                    effectiveKitePlan.Reason, initName, primary.Id, primaryName, primaryDist, dRes, hazardState,
                    preemptedKite ? 8 : (azarianFixture.HasValue ? 8 : 45), moved: true);
            }
        }

        // ── BUCKET 7: LINE-OF-SIGHT UNBLOCK & RANGE APPROACH ──
        var minionsActivelyEngaging = snap.Minions is { OwnerVerified: true, MinionsActivelyAttacking: true }
            && !string.Equals(snap.Minions.ObservationState, "Unknown", StringComparison.OrdinalIgnoreCase)
            && snap.Minions.ActivePersistentCount > 0;
        var preferPillarSafeOrbitForLos = isMinionSummoner
            && spec.IsBossEncounter
            && (minionsActivelyEngaging || primaryDist < effMinRange + 6f);
        var hasReadyNonProjectileSkill = evaluatedSkills.Any(s =>
            s.State is SkillBindingState.Confirmed or SkillBindingState.RecommendedUnverified
            && !s.IsProjectile
            && ResolveSkillAimMode(s) == SkillAimMode.GroundAoE);

        var losUnblockNeedsApproach = false;
        if (!hasLos && primaryDist <= effMaxRange && now >= session.LosRepositionCooldownUntilUtc)
        {
            if (preferPillarSafeOrbitForLos)
            {
                // Minion Summoner Boss Pillar Rule: when a central pillar/gravestone blocks direct RMB projectile LOS
                // while minions are engaging OR player is near/below safe band, NEVER face-dive straight into Boss
                // melee range (`losUnblockNeedsApproach`). Cast ready GroundAoE (R Flame Wall / W Gas Arrow) right away,
                // and otherwise orbit smoothly around the pillar at safe range >= effMinRange!
                if (hasReadyNonProjectileSkill && primaryDist >= effMinRange)
                {
                    candidates.Add(new CombatCandidateRecord("Positioning", CombatDecisionKind.RepositionForLos, "", primaryName,
                        "pillar_los_yield_to_ground_aoe", false, "ready_ground_aoe_or_command"));
                }
                else
                {
                    var pillarOrbit = TacticalPositioningEngine.PlanSafeOrbitStrafe(
                        snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                        session.OrbitSign, effRangePolicy, profile.Evasion, keepoutPoints,
                        unpulledMobPositions: unpulledMapMobs, arenaOriginPos: arenaOriginGrid, cliffHazardPoints: cliffTurrets);
                    if (pillarOrbit.Kind != PositioningMoveKind.OrbitStrafe)
                    {
                        session.OrbitSign = -session.OrbitSign;
                        pillarOrbit = TacticalPositioningEngine.PlanSafeOrbitStrafe(
                            snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                            session.OrbitSign, effRangePolicy, profile.Evasion, keepoutPoints,
                            unpulledMobPositions: unpulledMapMobs, arenaOriginPos: arenaOriginGrid, cliffHazardPoints: cliffTurrets);
                    }

                    if (pillarOrbit.Kind == PositioningMoveKind.OrbitStrafe)
                    {
                        var (ox, oy) = NavigatorService.ComputeSafeScreenPoint(snap, pillarOrbit.TargetGrid.X, pillarOrbit.TargetGrid.Y);
                        var actId = ++session.ActionSeq;
                        var dRes = DispatchPreemptibleMoveClick(arbiter, InputPriority.Combat, ox, oy, 155,
                            new StrictActionIntent(actId, primary.Id, "pillar_orbit_strafe", null, "pillar_orbit_strafe", pillarOrbit.Reason),
                            intentSink, ensureFocused, dryRun, "pillar_orbit_strafe", ct, actId,
                            runtime, world, session, effHazardMargin, playerHpCur, 0, out var preemptedPillarOrb);
                        candidates.Add(new CombatCandidateRecord("Positioning", CombatDecisionKind.OrbitStrafe, "LMB", primaryName,
                            pillarOrbit.Reason, dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
                        if (dRes.Accepted)
                        {
                            session.LastOrbitUtc = now;
                            TrackMoveCommandForWatchdog(session, snap, now, pillarOrbit.TargetGrid);
                            session.ConsecutiveLosRepositions++;
                            if (session.ConsecutiveLosRepositions >= 2)
                                session.LosRepositionCooldownUntilUtc = now.AddMilliseconds(1600);
                            return Finish(true, CombatDecisionKind.OrbitStrafe, CombatEncounterOutcome.InProgress, "LMB",
                                $"pillar_safe_orbit:{pillarOrbit.Reason}", "pillar_orbit_strafe", primary.Id, primaryName, primaryDist,
                                dRes, hazardState, preemptedPillarOrb ? 16 : 40, moved: true);
                        }
                    }

                    // Secondary fallback: accept PlanLosReposition ONLY if it strictly preserves safe range >= effMinRange
                    var safeLosPlan = TacticalPositioningEngine.PlanLosReposition(
                        snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                        effRangePolicy, profile.Evasion, session.LosSideSign, keepoutPoints,
                        unpulledMobPositions: unpulledMapMobs, arenaOriginPos: arenaOriginGrid, cliffHazardPoints: cliffTurrets);
                    if (safeLosPlan.Kind == PositioningMoveKind.WalkKite
                        && NumVec2.Distance(safeLosPlan.TargetGrid, primary.Grid) >= effMinRange)
                    {
                        var (lx, ly) = NavigatorService.ComputeSafeScreenPoint(snap, safeLosPlan.TargetGrid.X, safeLosPlan.TargetGrid.Y);
                        var actId = ++session.ActionSeq;
                        var dRes = DispatchPreemptibleMoveClick(arbiter, InputPriority.Combat, lx, ly, 165,
                            new StrictActionIntent(actId, primary.Id, "los_reposition", null, "los_reposition", safeLosPlan.Reason),
                            intentSink, ensureFocused, dryRun, "los_reposition", ct, actId,
                            runtime, world, session, effHazardMargin, playerHpCur, 0, out var preemptedLos);
                        candidates.Add(new CombatCandidateRecord("Positioning", CombatDecisionKind.RepositionForLos, "LMB", primaryName,
                            safeLosPlan.Reason, dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
                        if (dRes.Accepted)
                        {
                            TrackMoveCommandForWatchdog(session, snap, now, safeLosPlan.TargetGrid);
                            session.ConsecutiveLosRepositions++;
                            if (session.ConsecutiveLosRepositions >= 2)
                                session.LosRepositionCooldownUntilUtc = now.AddMilliseconds(2200);
                            return Finish(true, CombatDecisionKind.RepositionForLos, CombatEncounterOutcome.InProgress, "LMB",
                                safeLosPlan.Reason, "los_reposition", primary.Id, primaryName, primaryDist, dRes, hazardState, preemptedLos ? 16 : 45, moved: true);
                        }
                    }

                    // Never face-dive into Boss melee range when pillar-blocked; pause LOS reposition briefly and let W/R + minions work
                    session.LosSideSign = -session.LosSideSign;
                    session.LosRepositionCooldownUntilUtc = now.AddMilliseconds(1000);
                    candidates.Add(new CombatCandidateRecord("Positioning", CombatDecisionKind.RepositionForLos, "", primaryName,
                        "pillar_los_hold_safe_range", false, "avoid_boss_face_dive"));
                }
            }
            else
            {
                var losPlan = TacticalPositioningEngine.PlanLosReposition(
                    snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                    effRangePolicy, profile.Evasion, session.LosSideSign, keepoutPoints,
                    unpulledMobPositions: unpulledMapMobs, arenaOriginPos: arenaOriginGrid, cliffHazardPoints: cliffTurrets);
                if (losPlan.Kind == PositioningMoveKind.WalkKite)
                {
                    var (lx, ly) = NavigatorService.ComputeSafeScreenPoint(snap, losPlan.TargetGrid.X, losPlan.TargetGrid.Y);
                    var actId = ++session.ActionSeq;
                    var dRes = DispatchPreemptibleMoveClick(arbiter, InputPriority.Combat, lx, ly, 175,
                        new StrictActionIntent(actId, primary.Id, "los_reposition", null, "los_reposition", losPlan.Reason),
                        intentSink, ensureFocused, dryRun, "los_reposition", ct, actId,
                        runtime, world, session, effHazardMargin, playerHpCur, 0, out var preemptedLos);
                    candidates.Add(new CombatCandidateRecord("Positioning", CombatDecisionKind.RepositionForLos, "LMB", primaryName, losPlan.Reason, dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
                    if (dRes.Accepted)
                    {
                        TrackMoveCommandForWatchdog(session, snap, now, losPlan.TargetGrid);
                        session.ConsecutiveLosRepositions++;
                        if (session.ConsecutiveLosRepositions >= 2)
                            session.LosRepositionCooldownUntilUtc = now.AddMilliseconds(2500);
                        return Finish(true, CombatDecisionKind.RepositionForLos, CombatEncounterOutcome.InProgress, "LMB",
                            losPlan.Reason, "los_reposition", primary.Id, primaryName, primaryDist, dRes, hazardState, preemptedLos ? 16 : 45, moved: true);
                    }
                }
                else
                {
                    session.LosSideSign = -session.LosSideSign;
                    candidates.Add(new CombatCandidateRecord("Positioning", CombatDecisionKind.RepositionForLos, "", primaryName, "no_los_reposition", false, losPlan.Reason));
                    if (spec.AllowChase && session.ConsecutiveStalledApproaches < 2)
                    {
                        losUnblockNeedsApproach = true;
                    }
                    else if (spec.AllowChase && !isOfflineSim && session.ConsecutiveStalledApproaches >= 2)
                    {
                        // Pillar/tombstone stall breaker (live blackbox inc_20261226_214129): never freeze clicking
                        // a blocked pillar for 1.1s during Boss fights! Pause LOS chase for 1.6s and orbit tangentially.
                        session.LosRepositionCooldownUntilUtc = now.AddMilliseconds(1600);
                        session.ConsecutiveStalledApproaches = 0;
                        var orbStall = TacticalPositioningEngine.PlanSafeOrbitStrafe(
                            snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                            session.OrbitSign, effRangePolicy, profile.Evasion, keepoutPoints,
                            unpulledMobPositions: unpulledMapMobs, arenaOriginPos: arenaOriginGrid,
                            safeZoneTarget: safeZoneGoal, safeArenaMap: session.SafeArenaMap, cliffHazardPoints: cliffTurrets);
                        if (orbStall.Kind != PositioningMoveKind.OrbitStrafe)
                        {
                            session.OrbitSign = -session.OrbitSign;
                            orbStall = TacticalPositioningEngine.PlanSafeOrbitStrafe(
                                snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                                session.OrbitSign, effRangePolicy, profile.Evasion, keepoutPoints,
                                unpulledMobPositions: unpulledMapMobs, arenaOriginPos: arenaOriginGrid,
                                safeZoneTarget: safeZoneGoal, safeArenaMap: session.SafeArenaMap, cliffHazardPoints: cliffTurrets);
                        }
                        if (orbStall.Kind == PositioningMoveKind.OrbitStrafe)
                        {
                            var (ox, oy) = NavigatorService.ComputeSafeScreenPoint(snap, orbStall.TargetGrid.X, orbStall.TargetGrid.Y);
                            var actId = ++session.ActionSeq;
                            var dRes = DispatchPreemptibleMoveClick(arbiter, InputPriority.Combat, ox, oy, 160,
                                new StrictActionIntent(actId, primary.Id, "los_stall_orbit", null, "los_stall_orbit", orbStall.Reason),
                                intentSink, ensureFocused, dryRun, "los_stall_orbit", ct, actId,
                                runtime, world, session, effHazardMargin, playerHpCur, 0, out var preemptedOrb);
                            if (dRes.Accepted)
                            {
                                session.LastOrbitUtc = now;
                                TrackMoveCommandForWatchdog(session, snap, now, orbStall.TargetGrid);
                                return Finish(true, CombatDecisionKind.OrbitStrafe, CombatEncounterOutcome.InProgress, "LMB",
                                    "los_stall_orbit_escape", "los_stall_orbit", primary.Id, primaryName, primaryDist, dRes, hazardState, preemptedOrb ? 16 : 40, moved: true);
                            }
                        }
                    }
                    else
                    {
                        return Finish(false, CombatDecisionKind.RepositionForLos, CombatEncounterOutcome.InProgress, "",
                            "los_blocked_no_reposition", "none", primary.Id, primaryName, primaryDist, null, hazardState, 80);
                    }
                }
            }
        }

        // Reactive Burst-Hit Animation-Cancel Evade (live-verified G2_9_2 Tor Gul inc_20261229_164327):
        // Tor Gul's untracked sweeping fire breath dealt 4x -120 HP ticks over 480ms while cast_in_progress_wait
        // kept the player rooted for 550ms! On any sharp >=12% max-HP drop within 350ms during a boss fight,
        // immediately cancel cast lock and tangential-roll/strafe perpendicular to the boss so hits #2-#4 whiff.
        var playerHpMax = snap.Vitals?.HpUnreserved ?? 0;
        if (playerHpMax > 0 && playerHpCur > 0)
        {
            session.RecentHpWindow.Add((now, playerHpCur));
            while (session.RecentHpWindow.Count > 1 && (now - session.RecentHpWindow[0].Utc).TotalMilliseconds > 400.0)
                session.RecentHpWindow.RemoveAt(0);
        }
        var recentBurstDrop = 0;
        for (int hi = 0; hi < session.RecentHpWindow.Count; hi++)
        {
            if ((now - session.RecentHpWindow[hi].Utc).TotalMilliseconds <= 360.0)
                recentBurstDrop = Math.Max(recentBurstDrop, session.RecentHpWindow[hi].Hp - playerHpCur);
        }
        var burstEvadeThreshold = Math.Max(50, (int)MathF.Ceiling(playerHpMax * 0.12f));
        if (spec.IsBossEncounter && primaryIsBossLike && !azarianFixture.HasValue
            && !dryRun && playerHpMax > 0 && recentBurstDrop >= burstEvadeThreshold
            && (now - session.LastReactiveBurstEvadeUtc).TotalMilliseconds >= 850.0)
        {
            session.CastLockUntilUtc = DateTime.MinValue;
            var burstEvade = TacticalPositioningEngine.PlanSafeOrbitStrafe(
                snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                session.OrbitSign, effRangePolicy, profile.Evasion, keepoutPoints,
                unpulledMobPositions: unpulledMapMobs, arenaOriginPos: arenaOriginGrid,
                safeZoneTarget: safeZoneGoal, safeArenaMap: session.SafeArenaMap, cliffHazardPoints: cliffTurrets);
            if (burstEvade.Kind != PositioningMoveKind.OrbitStrafe)
            {
                session.OrbitSign = -session.OrbitSign;
                burstEvade = TacticalPositioningEngine.PlanSafeOrbitStrafe(
                    snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                    session.OrbitSign, effRangePolicy, profile.Evasion, keepoutPoints,
                    unpulledMobPositions: unpulledMapMobs, arenaOriginPos: arenaOriginGrid,
                    safeZoneTarget: safeZoneGoal, safeArenaMap: session.SafeArenaMap, cliffHazardPoints: cliffTurrets);
            }
            if (burstEvade.Kind != PositioningMoveKind.None)
            {
                var (bx, by) = NavigatorService.ComputeSafeScreenPoint(snap, burstEvade.TargetGrid.X, burstEvade.TargetGrid.Y);
                var actId = ++session.ActionSeq;
                var bIntent = new StrictActionIntent(actId, primary.Id, "burst_hit_cancel_evade", null, "burst_hit_cancel_evade");
                var useBurstRoll = canRoll;
                var dRes = useBurstRoll
                    ? DispatchAimAndTapAtomic(arbiter, InputPriority.HazardDodge, bx, by, DodgeRollVk, 40, bIntent, intentSink, ensureFocused, dryRun, "burst_hit_cancel_roll", ct, actId)
                    : DispatchPreemptibleMoveClick(arbiter, InputPriority.HazardDodge, bx, by, 180, bIntent, intentSink, ensureFocused, dryRun, "burst_hit_cancel_walk", ct, actId,
                        runtime, world, session, effHazardMargin, playerHpCur, 0, out _);
                candidates.Add(new CombatCandidateRecord("Survival", CombatDecisionKind.HazardEscape, useBurstRoll ? "Space" : "LMB", primaryName, $"burst_hit_cancel(-{recentBurstDrop}HP)", dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
                if (dRes.Accepted)
                {
                    session.LastReactiveBurstEvadeUtc = now;
                    session.LastHazardDodgeUtc = now;
                    session.LastOrbitUtc = now;
                    session.LastStutterStrafeUtc = now;
                    session.AttacksSinceLastStrafe = 0;
                    if (useBurstRoll)
                    {
                        session.LastRollEscapeUtc = now;
                        session.LastRollEscapeOriginGrid = snap.PlayerGrid;
                    }
                    session.RecentHpWindow.Clear();
                    TrackMoveCommandForWatchdog(session, snap, now, burstEvade.TargetGrid);
                    return Finish(true, CombatDecisionKind.HazardEscape, CombatEncounterOutcome.InProgress, useBurstRoll ? "Space" : "LMB",
                        $"burst_hit_cancel_evade(-{recentBurstDrop}HP)", "burst_hit_cancel_evade", primary.Id, primaryName, primaryDist, dRes, hazardState,
                        useBurstRoll ? 30 : 40, moved: true, dodged: true);
                }
            }
        }

        // Protect in-progress non-hazard spell casts (Flame Wall / Essence Drain / Contagion ~500ms cast time)
        // from being self-cancelled 50ms later by non-emergency approach / continuous_arena_kite / orbit LMB clicks!
        // Bucket 2 HazardEscape already ran above, so real incoming hazards STILL preempt casts with 0ms delay.
        var useLiveCastLock = IsLiveGameRuntime(runtime, arbiter)
            && arbiter.Capabilities.OccupiesPhysicalMouse
            && runtime.Clock is not POE2Radar.Core.Time.VirtualClock;
        if (useLiveCastLock && !dryRun && !hazardState.StartsWith("in_hazard", StringComparison.Ordinal)
            && now < session.CastLockUntilUtc
            && !(primaryIsBossLike && primaryDist < MathF.Max(20f, effMinRange - 1f))
            && !(azarianFixture.HasValue && primary.Action is { Phase: Poe2Live.ActorActionPhase.Startup or Poe2Live.ActorActionPhase.Active }))
        {
            var waitMs = Math.Clamp((int)(session.CastLockUntilUtc - now).TotalMilliseconds, 16, 65);
            return Finish(true, CombatDecisionKind.WaitCooldownOrMana, CombatEncounterOutcome.InProgress, "",
                $"cast_in_progress_wait({waitMs}ms)", "none", primary.Id, primaryName, primaryDist, null, hazardState, waitMs);
        }

        // Never walk inward in Bucket 7 when a higher-range offensive skill (e.g. 54-range W Gas Arrow / R Flame Wall)
        // is ALREADY ready within the profile's max kite band even though effMaxRange was clamped to a shorter clear
        // filler (e.g. 44-range Chaos Bolt). Only approach once those ready long-range skills are on cooldown.
        var effLongSkillCap = spec.OverrideMaxRange ?? (isRangedArchetype ? MathF.Max(MathF.Max(profileMax, bossMax), 54f) : MathF.Min(profileMax, bossMax));
        var hasReadyInRangeOffensiveSkill = evaluatedSkills.Any(s =>
            s.State is SkillBindingState.Confirmed or SkillBindingState.RecommendedUnverified
            && !s.Rule.Role.Equals("buff", StringComparison.OrdinalIgnoreCase)
            && !s.Rule.Role.Equals("movement", StringComparison.OrdinalIgnoreCase)
            && s.EffectiveRange > effMaxRange
            && primaryDist <= MathF.Min(s.EffectiveRange, MathF.Min(s.Rule.MaxRange, effLongSkillCap)));
        var hasReadyHighValueBurstSkill = evaluatedSkills.Any(s =>
            s.State is SkillBindingState.Confirmed or SkillBindingState.RecommendedUnverified
            && !s.Rule.Key.Equals("RMB", StringComparison.OrdinalIgnoreCase)
            && !s.Rule.Role.Equals("movement", StringComparison.OrdinalIgnoreCase)
            && (IsSniperGasCommandSkill(s)
                || s.Rule.Priority >= 70
                || string.Equals(s.Rule.SkillCategory, "MinionCommand", StringComparison.OrdinalIgnoreCase)));
        // During live Minion Summoner full-arena Boss kiting, NEVER yank the player straight back toward
        // the Boss at d=45..72 while W/R/E are on cooldown just to fire weak RMB Chaos Bolt! Keep lapping
        // the full arena racetrack and let the chasing Boss naturally enter 35..54 range as W comes ready.
        var suppressApproachForFullArenaKite = isLiveMinionBossKite
            && !losUnblockNeedsApproach
            && primaryDist <= 74f
            && (!hasReadyHighValueBurstSkill || primaryDist <= effMaxRange + 2f);

        var suppressApproachForWolfFog = wolfFogCenter is { } fcApp
            && NumVec2.Distance(primary.Grid, fcApp) > 34f;
        // Azarian midfield rule: NEVER chase Azarian out of the central r<=32 safe zone into corner braziers!
        // Stay centered casting Flame Wall (spawns Raging Spirits up to 85f) + E/T until Azarian walks back to center.
        var isAzarianBossFight = spec.IsBossEncounter
            && (string.Equals(bossStrat?.Id, "a2_azarian", StringComparison.OrdinalIgnoreCase)
                || (primary.Metadata ?? "").Contains("ForsakenSon", StringComparison.OrdinalIgnoreCase));
        var suppressApproachForAzarianMidfield = isAzarianBossFight
            && (azarianFixture.HasValue
                || (arenaOriginGrid is { } azAppCenter
                    && NumVec2.Distance(snap.PlayerGrid, azAppCenter) <= 32f
                    && (NumVec2.Distance(primary.Grid, azAppCenter) > 30f || primaryDist <= 64f)));
        var maxReadyOffensiveRange = evaluatedSkills
            .Where(s => s.State is SkillBindingState.Confirmed or SkillBindingState.RecommendedUnverified
                && !s.Rule.Role.Equals("buff", StringComparison.OrdinalIgnoreCase)
                && !s.Rule.Role.Equals("movement", StringComparison.OrdinalIgnoreCase))
            .Select(s => MathF.Min(s.EffectiveRange, s.Rule.MaxRange > 0f ? s.Rule.MaxRange : effMaxRange))
            .DefaultIfEmpty(effMaxRange)
            .Max();
        var approachTriggerDist = isRangedArchetype && primaryIsBossLike
            ? MathF.Min(MathF.Max(effMaxRange, MathF.Min(maxUsableSkillRange, 52f)), MathF.Max(effMaxRange, maxReadyOffensiveRange))
            : effMaxRange;
        if ((primaryDist > approachTriggerDist
                && !hasReadyInRangeOffensiveSkill
                && !suppressApproachForFullArenaKite
                && !suppressApproachForWolfFog
                && !suppressApproachForAzarianMidfield
                && !(isMinionSummoner && minionsActivelyEngaging && primaryDist <= MathF.Max(effMaxRange + 10f, 54f)))
            || (losUnblockNeedsApproach && !suppressApproachForWolfFog && !suppressApproachForAzarianMidfield))
        {
            if (!spec.AllowChase)
            {
                candidates.Add(new CombatCandidateRecord("Positioning", CombatDecisionKind.Approach, "", primaryName, "chase_disabled", false, "out_of_range"));
                return Finish(false, CombatDecisionKind.None, CombatEncounterOutcome.OutOfRange, "",
                    "target_out_of_range_no_chase", "none", primary.Id, primaryName, primaryDist, null, hazardState, 60);
            }

            var rawStopDist = isLiveMinionBossKite
                ? MathF.Max(effMinRange + 8f, effMaxRange - 4f)
                : (isRangedArchetype
                    ? MathF.Max(effMinRange + 4f, effMaxRange * 0.86f)
                    : MathF.Max(effMinRange, effMaxRange * 0.78f));
            var stopDist = MathF.Min(rawStopDist, MathF.Max(6f, effMaxRange - 2.5f));
            var step = losUnblockNeedsApproach
                ? MathF.Min(16f, MathF.Max(8f, primaryDist - effMinRange))
                : MathF.Min(16f, MathF.Max(4f, primaryDist - stopDist));
            if (step > 1.5f)
            {
                var safeGoal = TryComputeSafeApproachGoal(
                    snap, primary.Grid, stopDist, step, hazards, effHazardMargin, session, keepoutPoints,
                    isMinionSummoner, effMinRange, hostileMonsters, nearestMobDist, primaryDist,
                    allowSoftFallback: primaryDist > maxUsableSkillRange);
                if (safeGoal is { } goal)
                {
                    var (ax, ay) = NavigatorService.ComputeSafeScreenPoint(snap, goal.X, goal.Y);
                    var actId = ++session.ActionSeq;
                    var dRes = DispatchPreemptibleMoveClick(arbiter, InputPriority.Combat, ax, ay, 140,
                        new StrictActionIntent(actId, primary.Id, "approach_to_range", null, "approach_to_range"),
                        intentSink, ensureFocused, dryRun, "approach_to_range", ct, actId,
                        runtime, world, session, effHazardMargin, playerHpCur, 0, out var preemptedApproach);
                    candidates.Add(new CombatCandidateRecord("Positioning", CombatDecisionKind.Approach, "LMB", primaryName, $"approach({primaryDist:F1}->{stopDist:F1})", dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
                    if (dRes.Accepted)
                    {
                        TrackApproachProgress(session, snap.PlayerGrid, primaryDist);
                        TrackMoveCommandForWatchdog(session, snap, now, goal);
                        return Finish(true, CombatDecisionKind.Approach, CombatEncounterOutcome.InProgress, "LMB",
                            $"approach_to_range({primaryDist:F1})", "approach_to_range", primary.Id, primaryName, primaryDist, dRes, hazardState, preemptedApproach ? 16 : 45, moved: true);
                    }
                }
            }
        }

        // ── BUCKET 8: PERIODIC SAFE BOSS ORBIT STRAFE ──
        // Never stand rooted for 5+ seconds during Boss / Endgame fights: weave a crisp sidestep every 2-3 casts
        // (respecting bossStrat.OrbitIntervalMs instead of clamping live Boss fights to 5200ms) so delayed ground
        // telegraphs and boss projectiles naturally miss while maintaining DPS uptime.
        var liveMinimalWeave = IsLiveGameRuntime(runtime, arbiter);
        var effOrbitIntervalMs = spec.OverrideBossProfile is not null && bossStrat is { OrbitStrafe: true }
            ? Math.Clamp(bossStrat.OrbitIntervalMs, 700, 5000)
            : isRangedArchetype
                ? (liveMinimalWeave && bossStrat is { OrbitStrafe: true }
                    ? Math.Clamp(bossStrat.OrbitIntervalMs, 750, 2600)
                    : Math.Max(bossStrat?.OrbitIntervalMs ?? 3200, liveMinimalWeave ? 3600 : 3200))
                : (bossStrat?.OrbitIntervalMs ?? 1800);
        var minAttacksBeforeLiveStrafe = bossStrat is { OrbitStrafe: true, OrbitIntervalMs: <= 1000 } ? 1
            : (bossStrat is { OrbitStrafe: true } ? 2 : 4);
        var minStutterStrafeMs = liveMinimalWeave
            ? (bossStrat is { OrbitStrafe: true } ? Math.Clamp(bossStrat.OrbitIntervalMs, 700, 1300) : 2400)
            : 1500;
        var hasReadyFlameGasDetonation = session.CountActiveComboAnchorsNear("witch_flame_gas", primary.Grid, 8.0f, vMs) > 0
            && evaluatedSkills.Any(s => IsSniperGasCommandSkill(s)
                && s.State is SkillBindingState.Confirmed or SkillBindingState.RecommendedUnverified);

        // User-mandated Continuous Full-Arena Minion Kite ("整个场地风筝Boss，有2技能就输出"):
        // For live Minion Summoner Boss fights, NEVER stand rooted in place spamming weak RMB filler!
        // Snap-cast whenever any high-value burst/command/combo skill (W Skill-2 Gas Arrow, R Flame Wall,
        // E Contagion/Essence Drain, or Priority >= 70) is READY; between cooldowns, run continuously
        // around the entire Boss Safe Action Zone racetrack so 90%+ of Boss slams/chilled ground whiff behind us!
        var hasRagingSpiritsBuff = snap.CharacterMemory?.ActiveBuffs.Any(b =>
            b.Name.Contains("raging_spirits", StringComparison.OrdinalIgnoreCase)) == true;
        var activeRagingSpirits = 0;
        if (hasRagingSpiritsBuff)
        {
            for (int ri = 0; ri < snap.Entities.Count; ri++)
            {
                var re = snap.Entities[ri];
                if (re.IsFriendly && (re.Metadata ?? "").Contains("RagingSpirit", StringComparison.OrdinalIgnoreCase))
                    activeRagingSpirits++;
            }
        }
        var hasFireMinionLoopInRotation = isMinionSummoner
            && evaluatedSkills.Any(s =>
                s.State is not (SkillBindingState.Empty or SkillBindingState.MovementSkill)
                && (IsFlameWallSkill(s)
                    || string.Equals(s.Rule.SkillCategory, "MinionCommand", StringComparison.OrdinalIgnoreCase)
                    || MatchesSkillToken(s, "arsonist")));
        var needsRagingSpiritRefill = isMinionSummoner
            && hasRagingSpiritsBuff
            && activeRagingSpirits < 8
            && evaluatedSkills.Any(s => IsFlameWallSkill(s)
                && s.State is SkillBindingState.Confirmed or SkillBindingState.RecommendedUnverified);
        // Live-verified player strategy (Act 2 Halani Jamanra): keep Flame Wall (spawns Raging Spirits +
        // ignites arrows) and Arsonist commands prioritized over Contagion/ED setup, and skip only the low-value
        // RMB Chaos Bolt filler cast (keep high-DPS Contagion + Essence Drain DoT synergy intact!).
        var preferPureFireMinionKite = isMinionSummoner
            && primaryIsBossLike
            && minionsActivelyEngaging
            && hasRagingSpiritsBuff
            && hasFireMinionLoopInRotation;
        var hasAnyHighValueBurstInRotation = evaluatedSkills.Any(s =>
            !s.Rule.Key.Equals("RMB", StringComparison.OrdinalIgnoreCase)
            && !s.Rule.Role.Equals("movement", StringComparison.OrdinalIgnoreCase)
            && (IsSniperGasCommandSkill(s)
                || s.Rule.Priority >= 70
                || string.Equals(s.Rule.SkillCategory, "MinionCommand", StringComparison.OrdinalIgnoreCase)));
        var hasReadyHighValueSkill = evaluatedSkills.Any(s =>
            s.State is SkillBindingState.Confirmed or SkillBindingState.RecommendedUnverified
            && !s.Rule.Key.Equals("RMB", StringComparison.OrdinalIgnoreCase)
            && !s.Rule.Role.Equals("movement", StringComparison.OrdinalIgnoreCase)
            && (IsSniperGasCommandSkill(s)
                || s.Rule.Priority >= 70
                || string.Equals(s.Rule.SkillCategory, "MinionCommand", StringComparison.OrdinalIgnoreCase))
            && primaryDist <= MathF.Min(s.EffectiveRange, s.Rule.MaxRange > 0f ? s.Rule.MaxRange : effMaxRange) + 1.5f);
        var bossIsFireResistant = primaryIsBossLike
            && string.Equals(bossStrat?.PrimaryElement, "Fire", StringComparison.OrdinalIgnoreCase);
        var azarianOffCenter = isAzarianBossFight
            && (azarianFixture is { } azFixCheck
                ? (!azFixCheck.IsInsideSafeArena(snap.PlayerGrid)
                    || azFixCheck.ViolatesBrazierLineOfFire(primary.Grid, snap.PlayerGrid))
                : (arenaOriginGrid is { } azCenter && NumVec2.Distance(snap.PlayerGrid, azCenter) > 38f));
        var azarianBossWindingUp = isAzarianBossFight
            && primary.Action is { Phase: Poe2Live.ActorActionPhase.Startup or Poe2Live.ActorActionPhase.Active };
        var azarianClosePressure = isAzarianBossFight && primaryDist < 24.5f;
        var azarianTooFarFromRail = isAzarianBossFight && azarianFixture.HasValue && primaryDist > AzarianArenaFixture.IdealRailDistMax + 4f;
        // Live-verified across V47-V51: ZERO Flame Wall (R) casts have caused a death, while sustaining 6-10
        // Lv-9 Raging Spirits (2 SRS per R cast) + 2 Lv-10 Arsonists cuts kill time from ~250s to ~140-165s!
        var azarianBossSpeedNow = isAzarianBossFight ? session.Velocity.GetVelocity(primary.Id).Length() : 0f;
        var azarianSafeCastPos = !isAzarianBossFight
            || azarianFixture is not { } azCastPosFix
            || azCastPosFix.ComputeSafeArenaClearance(snap.PlayerGrid) >= -4.0f;
        var azarianSafeFlameWallWindow = isAzarianBossFight
            && azarianSafeCastPos
            && !azarianBossWindingUp
            && !azarianClosePressure
            && !hazardState.StartsWith("in_hazard", StringComparison.Ordinal)
            && primaryDist >= 25.0f
            && primaryDist <= 82.0f
            && azarianBossSpeedNow < 16.0f;
        // PoE2 Flame Wall spawns 2 Lv-9 Raging Spirits per cast (~7s lifetime): rebuild rapidly (450ms glide, 950ms CD)
        // when SRS < 6, then glide comfortably (1100ms) once 6-10 SRS are already chewing Azarian!
        var azarianFlameWallCadenceMs = activeRagingSpirits < 6 ? 950.0 : 1400.0;
        var azarianFlameWallOnThrottle = isAzarianBossFight
            && evaluatedSkills.Any(s =>
                IsFlameWallSkill(s)
                && session.SkillLastUsedUtc.TryGetValue(s.Rule.Key, out var lastFwUtc)
                && (now - lastFwUtc).TotalMilliseconds < azarianFlameWallCadenceMs);
        var azarianSweepHoldMs = activeRagingSpirits < 6 ? 450.0 : 1100.0;
        var azarianHasReadySafeCast = azarianSafeFlameWallWindow
            && !session.SkillLastUsedUtc.Values.Any(ts => (now - ts).TotalMilliseconds < azarianSweepHoldMs)
            && evaluatedSkills.Any(s =>
                s.State is SkillBindingState.Confirmed or SkillBindingState.RecommendedUnverified
                && IsFlameWallSkill(s)
                && activeRagingSpirits < 10
                && !azarianFlameWallOnThrottle);
        var azarianRecentCastOrbit = isAzarianBossFight && !azarianHasReadySafeCast;
        var playerInHazard = hazardState.StartsWith("in_hazard", StringComparison.Ordinal);
        var safeToWeaveFiller = (!preferPureFireMinionKite || (bossIsFireResistant && !isAzarianBossFight))
            && !playerInHazard
            && !azarianOffCenter
            && !azarianBossWindingUp
            && !azarianClosePressure
            && primaryDist >= effMinRange + 2f
            && primaryDist <= maxUsableSkillRange
            && (!isMinionSummoner || !spec.IsBossEncounter || nearestMobDist >= effMinRange)
            && session.AttacksSinceLastStrafe <= (isAzarianBossFight ? 0 : (bossIsFireResistant ? 3 : (isMinionSummoner && spec.IsBossEncounter ? 0 : (primaryDist >= effMinRange + 5f ? 2 : 1))));
        var continuousKiteIntervalMs = isAzarianBossFight
            ? 70
            : (playerInHazard || primaryDist < effMinRange + 3f
                ? 155
                : (isMinionSummoner && spec.IsBossEncounter ? 550 : 950));
        var azarianPostCastSidestep = isAzarianBossFight && azarianFixture.HasValue && session.AttacksSinceLastStrafe >= 1;
        var azarianPostCastOrbit = isAzarianBossFight
            && !azarianHasReadySafeCast
            && (azarianBossWindingUp || azarianClosePressure || azarianTooFarFromRail || azarianPostCastSidestep || azarianRecentCastOrbit)
            && primaryDist <= 74f;
        var continuousArenaKiteActive = ((azarianOffCenter && !azarianHasReadySafeCast)
                || azarianPostCastOrbit
                || (!azarianFixture.HasValue
                    && liveMinimalWeave
                    && isMinionSummoner
                    && spec.IsBossEncounter
                    && primaryIsBossLike
                    && hasAnyHighValueBurstInRotation
                    && !hasReadyHighValueSkill
                    && !safeToWeaveFiller
                    && (primaryDist <= maxUsableSkillRange || hasReadyInRangeOffensiveSkill)))
            && !bossInRecovery
            && primaryDist <= 78f
            && (now - session.LastOrbitUtc).TotalMilliseconds >= continuousKiteIntervalMs;

        if (continuousArenaKiteActive)
        {
            TacticalMovePlan contOrb;
            if (azarianFixture is { } azRailFix)
            {
                var rSide = session.AzarianRailSide;
                var tSign = session.AzarianTubeSidestepSign;
                contOrb = azRailFix.PlanCentralRailMove(
                    snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                    azarianBossWindingUp || azarianPostCastSidestep, effHazardMargin, ref rSide, ref tSign, azarianChargeDirs);
                session.AzarianRailSide = rSide;
                session.AzarianTubeSidestepSign = tSign;
            }
            else
            {
                // Prefer the 12-sector 360-degree arena racetrack waypoint so the character smoothly laps
                // around central monuments/pillars across ALL 4 quadrants (E -> NE -> N -> NW -> W -> SW -> S -> SE)
                // instead of bouncing inside one corner!
                NumVec2? racetrackGoal = isAzarianBossFight ? null : safeZoneGoal;
                if (!isAzarianBossFight && !azarianOffCenter && session.SafeArenaMap is { } raceMap)
                {
                    var raceSel = raceMap.SelectFullArenaRacetrackWaypoint(
                        snap.Terrain, snap.PlayerGrid, primary.Grid, hazards, monsterCoords,
                        effRangePolicy, session.OrbitSign, out var resolvedSign, effHazardMargin);
                    if (raceSel is { } rs)
                    {
                        racetrackGoal = rs.AnchorGrid;
                        session.OrbitSign = resolvedSign;
                    }
                }

                contOrb = TacticalPositioningEngine.PlanSafeOrbitStrafe(
                    snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                    session.OrbitSign, effRangePolicy, profile.Evasion, keepoutPoints,
                    unpulledMobPositions: unpulledMapMobs, arenaOriginPos: arenaOriginGrid,
                    safeZoneTarget: racetrackGoal,
                    safeArenaMap: session.SafeArenaMap,
                    continuousArenaKite: true,
                    cliffHazardPoints: cliffTurrets);
                if (contOrb.Kind != PositioningMoveKind.OrbitStrafe)
                {
                    session.OrbitSign = -session.OrbitSign;
                    contOrb = TacticalPositioningEngine.PlanSafeOrbitStrafe(
                        snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                        session.OrbitSign, effRangePolicy, profile.Evasion, keepoutPoints,
                        unpulledMobPositions: unpulledMapMobs, arenaOriginPos: arenaOriginGrid,
                        safeZoneTarget: racetrackGoal,
                        safeArenaMap: session.SafeArenaMap,
                        continuousArenaKite: true,
                        cliffHazardPoints: cliffTurrets);
                }
            }
            if (contOrb.Kind == PositioningMoveKind.OrbitStrafe)
            {
                var orbitTarget = contOrb.TargetGrid;
                if (wolfFogCenter is { } fcOrb)
                {
                    orbitTarget = ResolveWolfFogSafePoint(
                        snap.PlayerGrid, orbitTarget, fcOrb, maxSafeRadius: 20f, orbitRadius: 15f,
                        snap.Terrain, hazards, monsterCoords, session.OrbitSign, effHazardMargin);
                }
                var (cx, cy) = NavigatorService.ComputeSafeScreenPoint(snap, orbitTarget.X, orbitTarget.Y);
                var actId = ++session.ActionSeq;
                // DispatchPreemptibleMoveClick polls urgent threats every 20ms, so 220ms hold with 8ms sleep
                // achieves ~85% walk duty cycle (45+ cells/s continuous gliding) with <=20ms hazard preemption!
                var contHoldMs = isAzarianBossFight ? 220 : 185;
                var dRes = DispatchPreemptibleMoveClick(arbiter, InputPriority.Combat, cx, cy, contHoldMs,
                    new StrictActionIntent(actId, primary.Id, "continuous_arena_kite", null, "continuous_arena_kite", contOrb.Reason),
                    intentSink, ensureFocused, dryRun, "continuous_arena_kite", ct, actId,
                    runtime, world, session, effHazardMargin, playerHpCur, 0, out var preemptedCont);
                candidates.Add(new CombatCandidateRecord("Positioning", CombatDecisionKind.OrbitStrafe, "LMB", primaryName,
                    $"continuous_arena_kite({contOrb.Reason})", dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
                if (dRes.Accepted)
                {
                    TrackMoveCommandForWatchdog(session, snap, now, orbitTarget);
                    session.LastOrbitUtc = now;
                    session.LastStutterStrafeUtc = now;
                    session.AttacksSinceLastStrafe = 0;
                    return Finish(true, CombatDecisionKind.OrbitStrafe, CombatEncounterOutcome.InProgress, "LMB",
                        $"continuous_arena_kite({contOrb.Reason},to={orbitTarget.X:F0},{orbitTarget.Y:F0})", "continuous_arena_kite", primary.Id, primaryName, primaryDist,
                        dRes, hazardState, preemptedCont ? 8 : (isAzarianBossFight ? 8 : 30), moved: true);
                }
            }
        }

        if (bossInRecovery)
        {
            candidates.Add(new CombatCandidateRecord(
                "Positioning",
                CombatDecisionKind.OrbitStrafe,
                "",
                primaryName,
                "whiff_punish_recovery_window",
                false,
                "suppressed_for_whiff_punish"));
        }
        else if (bossStrat is { OrbitStrafe: true }
            && !hasReadyFlameGasDetonation
            && session.TickSeq > 1
            && (!isRangedArchetype || primaryDist >= effMinRange + 2f)
            && (!liveMinimalWeave || !isRangedArchetype || (session.AttacksSinceLastStrafe >= minAttacksBeforeLiveStrafe && primaryDist <= effRangePolicy.PreferredMaxRange))
            && (now - session.LastStutterStrafeUtc).TotalMilliseconds >= minStutterStrafeMs
            && (now - session.LastOrbitUtc).TotalMilliseconds >= effOrbitIntervalMs)
        {
            TacticalMovePlan orb;
            if (azarianFixture is { } azBossOrbFix)
            {
                var rSide = session.AzarianRailSide;
                var tSign = session.AzarianTubeSidestepSign;
                orb = azBossOrbFix.PlanCentralRailMove(
                    snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                    azarianBossWindingUp, effHazardMargin, ref rSide, ref tSign, azarianChargeDirs);
                session.AzarianRailSide = rSide;
                session.AzarianTubeSidestepSign = tSign;
            }
            else
            {
                orb = TacticalPositioningEngine.PlanSafeOrbitStrafe(
                    snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                    session.OrbitSign, effRangePolicy, profile.Evasion, keepoutPoints,
                    unpulledMobPositions: unpulledMapMobs, arenaOriginPos: arenaOriginGrid,
                    safeZoneTarget: safeZoneGoal,
                    safeArenaMap: session.SafeArenaMap,
                    cliffHazardPoints: cliffTurrets);
                if (orb.Kind != PositioningMoveKind.OrbitStrafe)
                {
                    session.OrbitSign = -session.OrbitSign;
                    orb = TacticalPositioningEngine.PlanSafeOrbitStrafe(
                        snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                        session.OrbitSign, effRangePolicy, profile.Evasion, keepoutPoints,
                        unpulledMobPositions: unpulledMapMobs, arenaOriginPos: arenaOriginGrid,
                        safeZoneTarget: safeZoneGoal,
                        safeArenaMap: session.SafeArenaMap,
                        cliffHazardPoints: cliffTurrets);
                }
            }
            if (orb.Kind == PositioningMoveKind.OrbitStrafe)
            {
                var bossOrbTarget = orb.TargetGrid;
                if (wolfFogCenter is { } fcBossOrb)
                {
                    bossOrbTarget = ResolveWolfFogSafePoint(
                        snap.PlayerGrid, bossOrbTarget, fcBossOrb, maxSafeRadius: 20f, orbitRadius: 15f,
                        snap.Terrain, hazards, monsterCoords, session.OrbitSign, effHazardMargin);
                }
                var (ox, oy) = NavigatorService.ComputeSafeScreenPoint(snap, bossOrbTarget.X, bossOrbTarget.Y);
                var actId = ++session.ActionSeq;
                var dRes = DispatchPreemptibleMoveClick(arbiter, InputPriority.Combat, ox, oy, 95,
                    new StrictActionIntent(actId, primary.Id, "boss_orbit", null, "boss_orbit", orb.Reason),
                    intentSink, ensureFocused, dryRun, "boss_orbit", ct, actId,
                    runtime, world, session, effHazardMargin, playerHpCur, 0, out var preemptedOrbit);
                candidates.Add(new CombatCandidateRecord("Positioning", CombatDecisionKind.OrbitStrafe, "LMB", primaryName, orb.Reason, dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
                if (dRes.Accepted)
                {
                    TrackMoveCommandForWatchdog(session, snap, now, bossOrbTarget);
                    session.LastOrbitUtc = now;
                    if (liveMinimalWeave)
                    {
                        session.LastStutterStrafeUtc = now;
                        session.AttacksSinceLastStrafe = 0;
                    }
                    return Finish(true, CombatDecisionKind.OrbitStrafe, CombatEncounterOutcome.InProgress, "LMB",
                        orb.Reason, "boss_orbit", primary.Id, primaryName, primaryDist, dRes, hazardState, preemptedOrbit ? 16 : 35, moved: true);
                }
            }
        }

        // ── BUCKET 8.5: POMDP PERPENDICULAR STUTTER-STRAFE UNDER PARTIAL OBSERVABILITY ──
        var bossSpeedNow = session.Velocity.GetVelocity(primary.Id).Length();
        var effStutterCooldownMs = liveMinimalWeave
            ? (bossSpeedNow < 8f ? 2600 : 3200)
            : (bossSpeedNow < 8f ? 750 : 1300);
        var minAttacksBeforeStrafe = liveMinimalWeave ? 5 : 2;
        var continueStutterWeave = session.PendingStutterSubSteps > 0;
        var startStutterWeave = !continueStutterWeave
            && session.AttacksSinceLastStrafe >= minAttacksBeforeStrafe
            && (now - session.LastStutterStrafeUtc).TotalMilliseconds >= effStutterCooldownMs;
        if (spec.IsBossEncounter
            && isRangedArchetype
            && (primary.IsBoss || primary.Rarity == Poe2Live.Rarity.Unique)
            && primary.Action is null
            && !bossInRecovery
            && hasLos
            && primaryDist >= MathF.Max(18f, effMinRange - 2f)
            && primaryDist <= effMaxRange - 3f
            && (continueStutterWeave || startStutterWeave))
        {
            var stutter = TacticalPositioningEngine.PlanPerpendicularStutterStep(
                snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                session.OrbitSign, effRangePolicy, profile.Evasion, keepoutPoints,
                unpulledMobPositions: unpulledMapMobs, arenaOriginPos: arenaOriginGrid,
                cliffHazardPoints: cliffTurrets);
            if (stutter.Kind == PositioningMoveKind.OrbitStrafe)
            {
                var (sx, sy) = NavigatorService.ComputeSafeScreenPoint(snap, stutter.TargetGrid.X, stutter.TargetGrid.Y);
                var actId = ++session.ActionSeq;
                var dRes = DispatchPreemptibleMoveClick(arbiter, InputPriority.Combat, sx, sy, 125,
                    new StrictActionIntent(actId, primary.Id, "stutter_strafe", null, "stutter_strafe", stutter.Reason),
                    intentSink, ensureFocused, dryRun, "stutter_strafe", ct, actId,
                    runtime, world, session, effHazardMargin, playerHpCur, 0, out var preemptedStutter);
                candidates.Add(new CombatCandidateRecord("Positioning", CombatDecisionKind.OrbitStrafe, "LMB", primaryName, stutter.Reason, dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
                if (dRes.Accepted)
                {
                    TrackMoveCommandForWatchdog(session, snap, now, stutter.TargetGrid);
                    if (startStutterWeave)
                    {
                        session.AttacksSinceLastStrafe = 0;
                        session.PendingStutterSubSteps = liveMinimalWeave ? 0 : 1;
                    }
                    else
                    {
                        session.PendingStutterSubSteps = Math.Max(0, session.PendingStutterSubSteps - 1);
                    }
                    session.LastStutterStrafeUtc = now;
                    session.StutterStepsExecuted++;
                    var expectedSignTag = $"sign={(session.OrbitSign >= 0 ? 1 : -1)}";
                    if (session.PendingStutterSubSteps == 0
                        && (session.StutterStepsExecuted % 4 == 0 || !stutter.Reason.Contains(expectedSignTag, StringComparison.Ordinal)))
                        session.OrbitSign = -session.OrbitSign;
                    return Finish(true, CombatDecisionKind.OrbitStrafe, CombatEncounterOutcome.InProgress, "LMB",
                        stutter.Reason, "stutter_strafe", primary.Id, primaryName, primaryDist, dRes, hazardState, preemptedStutter ? 16 : 20, moved: true);
                }
            }
            session.PendingStutterSubSteps = 0;
        }
        else if (session.PendingStutterSubSteps > 0)
        {
            session.PendingStutterSubSteps = 0;
        }

        // Never throw a spell cast into the void while a Dodge Roll is still mid-animation (~380ms in PoE2):
        // live trace V26 t=112846 proved pressing R 139ms after Space dropped the cast completely (0 mana spent, 0 spirits)
        // and then locked us in cast_in_progress_wait for 430ms! Wait cleanly until roll finishes, then cast.
        if (IsLiveGameRuntime(runtime, arbiter) && !dryRun
            && session.LastRollEscapeUtc != DateTime.MinValue
            && (now - session.LastRollEscapeUtc).TotalMilliseconds < 360)
        {
            var remRollMs = Math.Clamp(360 - (int)(now - session.LastRollEscapeUtc).TotalMilliseconds, 16, 45);
            return Finish(true, CombatDecisionKind.WaitCooldownOrMana, CombatEncounterOutcome.InProgress, "",
                $"roll_recovery_before_cast_wait({remRollMs}ms)", "none", primary.Id, primaryName, primaryDist, null, hazardState, remRollMs);
        }

        // ── BUCKET 9: VERIFIED SKILL SELECTION (SYNERGY-AWARE) & ATOMIC LEAD-AIM CAST ──
        VerifiedSkillSlot? chosenSkill = null;
        EffectiveSynergyInfo chosenSynergy = default;
        ActiveComboAnchor? chosenOverlapAnchor = null;
        string? firstBlockReason = null;
        string synergyTag = "";

        var hasContagionPair = evaluatedSkills.Any(s => MatchesSkillToken(s, "contagion"))
            && evaluatedSkills.Any(s => MatchesSkillToken(s, "essence_drain", "essence drain"));
        var hasFlameGasPair = evaluatedSkills.Any(IsFlameWallSkill)
            && evaluatedSkills.Any(IsSniperGasCommandSkill);
        var hasSpearGasPair = evaluatedSkills.Any(s => MatchesSkillToken(s, "explosive_spear", "explosive spear"))
            && evaluatedSkills.Any(s => MatchesSkillToken(s, "gas_arrow", "gas arrow")
                || (string.Equals(s.Rule.SkillCategory, "MinionCommand", StringComparison.OrdinalIgnoreCase) && MatchesSkillToken(s, "sniper", "gas")));

        var usableSkills = evaluatedSkills
            .Where(s => s.State is SkillBindingState.Confirmed or SkillBindingState.RecommendedUnverified)
            .OrderByDescending(s => s.Rule.Priority)
            .ToList();

        var usableSynergies = new Dictionary<VerifiedSkillSlot, EffectiveSynergyInfo>(usableSkills.Count);
        foreach (var s in usableSkills)
            usableSynergies[s] = ResolveEffectiveSynergy(s, hasContagionPair, hasSpearGasPair, hasFlameGasPair);

        // Check active synergy groups among usable skills (re-verifies anchor position/target, expiry, distance, and resource every tick!)
        var synergyGroups = usableSkills
            .Select(s => usableSynergies[s].Group)
            .Where(g => !string.IsNullOrWhiteSpace(g))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var preferAntiAddAoeOverContagion = isMinionSummoner
            && (!bossIsFireResistant || isAzarianBossFight || needsRagingSpiritRefill)
            && (!primaryIsBossLike || preferPureFireMinionKite || (hasRagingSpiritsBuff && hasFireMinionLoopInRotation))
            && usableSkills.Any(s =>
                IsFlameWallSkill(s)
                || string.Equals(s.Rule.SkillCategory, "MinionCommand", StringComparison.OrdinalIgnoreCase)
                || MatchesSkillToken(s, "arsonist"));

        foreach (var grp in synergyGroups)
        {
            // Azarian uses dedicated central-ring orbit + throttled Flame Wall + Chaos DoT cadence below;
            // never let witch_flame_gas synergy bypass the windup/close-pressure/cadence gate!
            if (isAzarianBossFight)
                continue;
            if (preferAntiAddAoeOverContagion && string.Equals(grp, "witch_ed_contagion", StringComparison.OrdinalIgnoreCase))
                continue;
            var setupSkill = usableSkills.FirstOrDefault(s =>
                string.Equals(usableSynergies[s].Group, grp, StringComparison.OrdinalIgnoreCase)
                && string.Equals(usableSynergies[s].Role, "Setup", StringComparison.OrdinalIgnoreCase));
            var triggerOrConsume = usableSkills.FirstOrDefault(s =>
                string.Equals(usableSynergies[s].Group, grp, StringComparison.OrdinalIgnoreCase)
                && (string.Equals(usableSynergies[s].Role, "Trigger", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(usableSynergies[s].Role, "Consume", StringComparison.OrdinalIgnoreCase)
                    || (string.Equals(usableSynergies[s].Role, "Payoff", StringComparison.OrdinalIgnoreCase)
                        && (!s.Rule.RequiresTargetFrozen || primary.IsFrozen))));

            var refSyn = setupSkill is not null
                ? usableSynergies[setupSkill]
                : (triggerOrConsume is not null ? usableSynergies[triggerOrConsume] : default);

            int activeNear = refSyn.SameTargetOnly
                ? session.CountActiveComboAnchorsForTarget(grp, primary.Id, vMs)
                : session.CountActiveComboAnchorsNear(grp, primary.Grid, refSyn.AnchorRadius > 0f ? refSyn.AnchorRadius : 11.5f, vMs);
            int maxSetups = refSyn.MaxSetups > 0 ? refSyn.MaxSetups : 1;
            if (setupSkill is not null && IsTargetDebuffAlreadyActive(in primary, setupSkill))
                activeNear = Math.Max(activeNear, maxSetups);

            if (setupSkill is not null && activeNear < maxSetups)
            {
                var setupMaxR = setupSkill.Rule.MaxRange > 0f ? setupSkill.Rule.MaxRange : effMaxRange;
                var allowSetupOnTarget = primaryDist <= setupMaxR + 1.5f
                    && ((!setupSkill.Rule.BossOrRareOnly && !string.Equals(grp, "la_rod_chain", StringComparison.OrdinalIgnoreCase))
                        || spec.IsBossEncounter
                        || primary.IsBoss
                        || primary.Rarity >= Poe2Live.Rarity.Rare);
                if (allowSetupOnTarget)
                {
                    chosenSkill = setupSkill;
                    chosenSynergy = usableSynergies[setupSkill];
                    synergyTag = $"synergy_setup:{grp}(active={activeNear}/{maxSetups})";
                    break;
                }
            }

            if (triggerOrConsume is not null
                && (activeNear > 0 || (triggerOrConsume.Rule.RequiresTargetFrozen && primary.IsFrozen)))
            {
                var trigSyn = usableSynergies[triggerOrConsume];
                var trigMaxR = triggerOrConsume.Rule.MaxRange > 0f ? triggerOrConsume.Rule.MaxRange : effMaxRange;
                bool distOk = primaryDist <= trigMaxR + 1.5f
                    && (trigSyn.MinDist <= 0f || primaryDist >= trigSyn.MinDist)
                    && (trigSyn.MaxDist <= 0f || primaryDist <= trigSyn.MaxDist);
                if (distOk)
                {
                    chosenSkill = triggerOrConsume;
                    chosenSynergy = trigSyn;
                    if (!trigSyn.SameTargetOnly
                        && (grp.Contains("spear", StringComparison.OrdinalIgnoreCase) || grp.Contains("gas", StringComparison.OrdinalIgnoreCase)))
                    {
                        session.TryGetLatestActiveComboAnchorNear(grp, primary.Grid, trigSyn.AnchorRadius > 0f ? trigSyn.AnchorRadius : 9.5f, vMs, out chosenOverlapAnchor);
                    }
                    synergyTag = $"synergy_{trigSyn.Role.ToLowerInvariant()}:{grp}(active={activeNear})";
                    break;
                }
            }
        }

        foreach (var vs in evaluatedSkills.OrderByDescending(s =>
            preferAntiAddAoeOverContagion && (IsFlameWallSkill(s)
                || string.Equals(s.Rule.SkillCategory, "MinionCommand", StringComparison.OrdinalIgnoreCase)
                || MatchesSkillToken(s, "arsonist"))
                ? s.Rule.Priority + 100
                : s.Rule.Priority))
        {
            if (vs.State is SkillBindingState.Confirmed or SkillBindingState.RecommendedUnverified)
            {
                if (isAzarianBossFight)
                {
                    // Pure Arsonist + Raging Spirits minion kiting: ONLY cast fast 500ms Flame Wall (R -> 6-10 Lv-9
                    // Raging Spirits + Arsonist bomb ignition); skip slow E/T/Q/RMB casts that self-rooted into -827HP!
                    var hasDeployedSnipers = snap.CharacterMemory?.DeployedObjects?.Any(d =>
                        d.SkillName.Contains("Sniper", StringComparison.OrdinalIgnoreCase)) == true;
                    var isAllowedAzarianCast = IsFlameWallSkill(vs)
                        || (IsSniperGasCommandSkill(vs) && hasDeployedSnipers);
                    if (!isAllowedAzarianCast)
                    {
                        candidates.Add(new CombatCandidateRecord(vs.Rule.Role, CombatDecisionKind.Attack, vs.Rule.Key, primaryName, vs.Rule.Name, false, "azarian_pure_minion_kite_skip"));
                        continue;
                    }
                    if (!azarianSafeFlameWallWindow)
                    {
                        candidates.Add(new CombatCandidateRecord(vs.Rule.Role, CombatDecisionKind.Attack, vs.Rule.Key, primaryName, vs.Rule.Name, false, "azarian_wait_safe_cast_window"));
                        continue;
                    }
                    if (IsFlameWallSkill(vs) && (azarianFlameWallOnThrottle || activeRagingSpirits >= 10))
                    {
                        candidates.Add(new CombatCandidateRecord(vs.Rule.Role, CombatDecisionKind.Attack, vs.Rule.Key, primaryName, vs.Rule.Name, false, "azarian_flame_wall_cadence_orbit"));
                        continue;
                    }
                }

                if (preferPureFireMinionKite
                    && (MatchesSkillToken(vs, "chaos_bolt", "chaos bolt")
                        || (isAzarianBossFight && MatchesSkillToken(vs, "frost_bomb", "frost bomb"))))
                {
                    candidates.Add(new CombatCandidateRecord(vs.Rule.Role, CombatDecisionKind.Attack, vs.Rule.Key, primaryName, vs.Rule.Name, false, "minion_kite_skip_slow_filler"));
                    continue;
                }

                if (vs.Rule.RequiresTargetFrozen && !primary.IsFrozen)
                {
                    candidates.Add(new CombatCandidateRecord(vs.Rule.Role, CombatDecisionKind.Attack, vs.Rule.Key, primaryName, vs.Rule.Name, false, "target_not_frozen"));
                    continue;
                }

                if (chosenSkill is null && IsTargetDebuffAlreadyActive(in primary, vs))
                {
                    candidates.Add(new CombatCandidateRecord(vs.Rule.Role, CombatDecisionKind.Attack, vs.Rule.Key, primaryName, vs.Rule.Name, false, "target_debuff_already_active"));
                    continue;
                }

                var effSyn = usableSynergies.TryGetValue(vs, out var cachedSyn)
                    ? cachedSyn
                    : ResolveEffectiveSynergy(vs, hasContagionPair, hasSpearGasPair, hasFlameGasPair);

                // Suppress redundant Setup casts when active anchors near/on target already satisfy MaxSetups
                // Exception: Flame Wall on Raging Spirits summoners generates 2 SRS per cast up to 10 active skulls!
                if (chosenSkill is null
                    && string.Equals(effSyn.Role, "Setup", StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(effSyn.Group)
                    && !(IsFlameWallSkill(vs) && hasRagingSpiritsBuff && activeRagingSpirits < 8))
                {
                    int maxS = effSyn.MaxSetups > 0 ? effSyn.MaxSetups : 1;
                    int actNear = effSyn.SameTargetOnly
                        ? session.CountActiveComboAnchorsForTarget(effSyn.Group, primary.Id, vMs)
                        : session.CountActiveComboAnchorsNear(effSyn.Group, primary.Grid, effSyn.AnchorRadius > 0f ? effSyn.AnchorRadius : 11.5f, vMs);
                    if (actNear >= maxS)
                    {
                        candidates.Add(new CombatCandidateRecord(vs.Rule.Role, CombatDecisionKind.Attack, vs.Rule.Key, primaryName, vs.Rule.Name, false, $"synergy_setup_saturated({actNear}/{maxS})"));
                        continue;
                    }
                }

                if (chosenSkill is null)
                {
                    chosenSkill = vs;
                    chosenSynergy = effSyn;
                }
                candidates.Add(new CombatCandidateRecord(vs.Rule.Role,
                    vs.Rule.Role.Equals("buff", StringComparison.OrdinalIgnoreCase) ? CombatDecisionKind.Buff : CombatDecisionKind.Attack,
                    vs.Rule.Key, primaryName, $"{vs.Rule.Name}({vs.State})", chosenSkill == vs));
            }
            else
            {
                firstBlockReason ??= $"{vs.Rule.Key}:{vs.Reason}";
                candidates.Add(new CombatCandidateRecord(vs.Rule.Role, CombatDecisionKind.Attack, vs.Rule.Key, primaryName, vs.Rule.Name, false, vs.Reason));
            }
        }

        if (chosenSkill is null)
        {
            var applicableOffensive = evaluatedSkills
                .Where(s => s.Rule.Enabled
                    && !s.Rule.Role.Equals("buff", StringComparison.OrdinalIgnoreCase)
                    && !s.Rule.Role.Equals("movement", StringComparison.OrdinalIgnoreCase)
                    && s.State is not (SkillBindingState.Empty or SkillBindingState.MovementSkill or SkillBindingState.Unknown)
                    && !string.Equals(s.Reason, "masked_zero_effect_slot", StringComparison.Ordinal))
                .ToList();
            var readyOutOfRangeRange = applicableOffensive
                .Where(s => s.State == SkillBindingState.OutOfRange)
                .Select(s => s.EffectiveRange)
                .DefaultIfEmpty(0f)
                .Max();
            var needApproachForReadySkill = readyOutOfRangeRange > 0f && primaryDist > readyOutOfRangeRange;
            var holdMinionBackline = isMinionSummoner
                && minionsActivelyEngaging
                && (hpPct < effKiteHp || nearestMobDist < 14f)
                && primaryDist <= MathF.Max(readyOutOfRangeRange + 6f, 52f);

            if (needApproachForReadySkill && !holdMinionBackline && !suppressApproachForWolfFog && !suppressApproachForAzarianMidfield)
            {
                if (!spec.AllowChase)
                {
                    candidates.Add(new CombatCandidateRecord("Positioning", CombatDecisionKind.Approach, "", primaryName, "chase_disabled_all_out_of_range", false, "out_of_range"));
                    return Finish(false, CombatDecisionKind.None, CombatEncounterOutcome.OutOfRange, "",
                        "target_out_of_range_no_chase", "none", primary.Id, primaryName, primaryDist, null, hazardState, 60);
                }

                var reachStop = MathF.Min(
                    MathF.Max(effMinRange + 2f, readyOutOfRangeRange * 0.82f),
                    MathF.Max(6f, readyOutOfRangeRange - 4f));
                var reachStep = MathF.Min(16f, MathF.Max(4f, primaryDist - reachStop));
                var reachGoal = TryComputeSafeApproachGoal(
                    snap, primary.Grid, reachStop, reachStep, hazards, effHazardMargin, session, keepoutPoints,
                    isMinionSummoner, effMinRange, hostileMonsters, nearestMobDist, primaryDist, allowSoftFallback: true)
                    ?? ComputeApproachWaypoint(snap, primary.Grid, reachStop, reachStep, hazards, effHazardMargin, session, keepoutPoints);
                var (rx, ry) = NavigatorService.ComputeSafeScreenPoint(snap, reachGoal.X, reachGoal.Y);
                var actId = ++session.ActionSeq;
                var dRes = DispatchPreemptibleMoveClick(arbiter, InputPriority.Combat, rx, ry, 140,
                    new StrictActionIntent(actId, primary.Id, "approach_to_range", null, "approach_to_range"),
                    intentSink, ensureFocused, dryRun, "approach_to_range", ct, actId,
                    runtime, world, session, effHazardMargin, playerHpCur, 0, out var preemptedReach);
                candidates.Add(new CombatCandidateRecord("Positioning", CombatDecisionKind.Approach, "LMB", primaryName,
                    $"approach_out_of_range({primaryDist:F1}->{reachStop:F1})", dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
                if (dRes.Accepted)
                {
                    TrackApproachProgress(session, snap.PlayerGrid, primaryDist);
                    TrackMoveCommandForWatchdog(session, snap, now, reachGoal);
                    return Finish(true, CombatDecisionKind.Approach, CombatEncounterOutcome.InProgress, "LMB",
                        $"approach_to_range({primaryDist:F1})", "approach_to_range", primary.Id, primaryName, primaryDist, dRes, hazardState,
                        preemptedReach ? 16 : 45, moved: true);
                }
            }

            if (wolfFogCenter is { } idleFogCenter)
            {
                var (idleRingGoal, _, idleSign) = ResolveSafeRingPerimeterStep(
                    snap.PlayerGrid, idleFogCenter, targetRadius: WolfFogPerimeterTargetRadius, maxSafeRadius: WolfFogPerimeterMaxSafeRadius,
                    snap.Terrain, hazards, monsterCoords, session.OrbitSign, effHazardMargin);
                session.OrbitSign = idleSign;
                var (ix, iy) = NavigatorService.ComputeSafeScreenPoint(snap, idleRingGoal.X, idleRingGoal.Y);
                var actId = ++session.ActionSeq;
                var idleIntent = new StrictActionIntent(actId, primary.Id, "fog_idle_perimeter_orbit", null, "fog_idle_perimeter_orbit");
                var dRes = DispatchPreemptibleMoveClick(arbiter, InputPriority.Combat, ix, iy, WolfFogOrbitClickHoldMs, idleIntent,
                    intentSink, ensureFocused, dryRun, "fog_idle_perimeter_orbit", ct, actId,
                    runtime, world, session, effHazardMargin, playerHpCur, 0, out var preemptedIdle);
                if (dRes.Accepted)
                {
                    session.LastOrbitUtc = now;
                    session.LastStutterStrafeUtc = now;
                    session.AttacksSinceLastStrafe = 0;
                    TrackMoveCommandForWatchdog(session, snap, now, idleRingGoal);
                    return Finish(true, CombatDecisionKind.OrbitStrafe, CombatEncounterOutcome.InProgress, "LMB",
                        "fog_idle_perimeter_orbit", "fog_idle_perimeter_orbit", primary.Id, primaryName, primaryDist,
                        dRes, hazardState, preemptedIdle ? 16 : 30, moved: true);
                }
            }

            // NEVER freeze in WaitCooldownOrMana|no_castable_skill during Azarian (V39 Att 3 froze 57/120 ticks!):
            // Whenever all skills are on cadence/cooldown, immediately keep sweeping at ~85 deg/s inside the safe octagon!
            if (azarianFixture is { } azNoSkillFix)
            {
                var rSide = session.AzarianRailSide;
                var tSign = session.AzarianTubeSidestepSign;
                var idleSweep = azNoSkillFix.PlanCentralRailMove(
                    snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                    azarianBossWindingUp, effHazardMargin, ref rSide, ref tSign, azarianChargeDirs);
                session.AzarianRailSide = rSide;
                session.AzarianTubeSidestepSign = tSign;
                var (ax, ay) = NavigatorService.ComputeSafeScreenPoint(snap, idleSweep.TargetGrid.X, idleSweep.TargetGrid.Y);
                var actId = ++session.ActionSeq;
                var dRes = DispatchPreemptibleMoveClick(arbiter, InputPriority.Combat, ax, ay, 200,
                    new StrictActionIntent(actId, primary.Id, "azarian_idle_sweep", null, "azarian_idle_sweep", idleSweep.Reason),
                    intentSink, ensureFocused, dryRun, "azarian_idle_sweep", ct, actId,
                    runtime, world, session, effHazardMargin, playerHpCur, 0, out var preemptedAzIdle);
                if (dRes.Accepted)
                {
                    session.LastOrbitUtc = now;
                    session.LastStutterStrafeUtc = now;
                    session.AttacksSinceLastStrafe = 0;
                    TrackMoveCommandForWatchdog(session, snap, now, idleSweep.TargetGrid);
                    return Finish(true, CombatDecisionKind.OrbitStrafe, CombatEncounterOutcome.InProgress, "LMB",
                        $"azarian_idle_sweep({idleSweep.Reason},to={idleSweep.TargetGrid.X:F0},{idleSweep.TargetGrid.Y:F0})",
                        "azarian_idle_sweep", primary.Id, primaryName, primaryDist, dRes, hazardState, preemptedAzIdle ? 8 : 8, moved: true);
                }
            }

            if (minionsActivelyEngaging)
            {
                if (preferPureFireMinionKite)
                {
                    TacticalMovePlan holdOrb;
                    if (azarianFixture is { } azHoldFix)
                    {
                        var rSide = session.AzarianRailSide;
                        var tSign = session.AzarianTubeSidestepSign;
                        holdOrb = azHoldFix.PlanCentralRailMove(
                            snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                            azarianBossWindingUp, effHazardMargin, ref rSide, ref tSign, azarianChargeDirs);
                        session.AzarianRailSide = rSide;
                        session.AzarianTubeSidestepSign = tSign;
                    }
                    else
                    {
                        var holdSafeTarget = isAzarianBossFight ? null : safeZoneGoal;
                        holdOrb = TacticalPositioningEngine.PlanSafeOrbitStrafe(
                            snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                            session.OrbitSign, effRangePolicy, profile.Evasion, keepoutPoints,
                            unpulledMobPositions: unpulledMapMobs, arenaOriginPos: arenaOriginGrid,
                            safeZoneTarget: holdSafeTarget,
                            safeArenaMap: session.SafeArenaMap,
                            continuousArenaKite: true,
                            cliffHazardPoints: cliffTurrets);
                        if (holdOrb.Kind != PositioningMoveKind.OrbitStrafe)
                        {
                            session.OrbitSign = -session.OrbitSign;
                            holdOrb = TacticalPositioningEngine.PlanSafeOrbitStrafe(
                                snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                                session.OrbitSign, effRangePolicy, profile.Evasion, keepoutPoints,
                                unpulledMobPositions: unpulledMapMobs, arenaOriginPos: arenaOriginGrid,
                                safeZoneTarget: holdSafeTarget,
                                safeArenaMap: session.SafeArenaMap,
                                continuousArenaKite: true,
                                cliffHazardPoints: cliffTurrets);
                        }
                    }
                    if (holdOrb.Kind == PositioningMoveKind.OrbitStrafe)
                    {
                        var (hx, hy) = NavigatorService.ComputeSafeScreenPoint(snap, holdOrb.TargetGrid.X, holdOrb.TargetGrid.Y);
                        var actId = ++session.ActionSeq;
                        var holdMoveMs = isAzarianBossFight ? 200 : 175;
                        var dRes = DispatchPreemptibleMoveClick(arbiter, InputPriority.Combat, hx, hy, holdMoveMs,
                            new StrictActionIntent(actId, primary.Id, "minion_pure_kite_orbit", null, "minion_pure_kite_orbit", holdOrb.Reason),
                            intentSink, ensureFocused, dryRun, "minion_pure_kite_orbit", ct, actId,
                            runtime, world, session, effHazardMargin, playerHpCur, 0, out var preemptedHold);
                        if (dRes.Accepted)
                        {
                            session.LastOrbitUtc = now;
                            session.LastStutterStrafeUtc = now;
                            session.AttacksSinceLastStrafe = 0;
                            TrackMoveCommandForWatchdog(session, snap, now, holdOrb.TargetGrid);
                            return Finish(true, CombatDecisionKind.OrbitStrafe, CombatEncounterOutcome.InProgress, "LMB",
                                $"minion_pure_kite_orbit({holdOrb.Reason})", "minion_pure_kite_orbit", primary.Id, primaryName, primaryDist,
                                dRes, hazardState, preemptedHold ? 8 : (isAzarianBossFight ? 8 : 35), moved: true);
                        }
                    }
                }
                candidates.Add(new CombatCandidateRecord("MinionHold", CombatDecisionKind.WaitCooldownOrMana, "", primaryName,
                    "minion_army_engaging_backline_hold", Selected: true));
                return Finish(true, CombatDecisionKind.WaitCooldownOrMana,
                    CombatEncounterOutcome.InProgress, "", "minion_army_engaging_backline_hold",
                    "none", primary.Id, primaryName, primaryDist, null, hazardState, 65);
            }

            var reason = $"no_castable_skill({firstBlockReason ?? "none"})";
            var isPermanentNoSkill = evaluatedSkills.All(e => e.State is SkillBindingState.Empty or SkillBindingState.MovementSkill or SkillBindingState.InsufficientMana);
            return Finish(false, isPermanentNoSkill ? CombatDecisionKind.NoCastableSkill : CombatDecisionKind.WaitCooldownOrMana,
                CombatEncounterOutcome.InProgress, "", reason, "none", primary.Id, primaryName, primaryDist, null, hazardState, 55);
        }

        var rule = chosenSkill.Rule;
        var holdMs = spec.OverrideHoldMs ?? (rule.HoldMs > 0 ? rule.HoldMs : 80);

        if (useLiveCastLock && !dryRun && now < session.CastLockUntilUtc
            && !(primaryIsBossLike && primaryDist < 26f))
        {
            var waitMs = Math.Clamp((int)(session.CastLockUntilUtc - now).TotalMilliseconds, 16, 65);
            return Finish(true, CombatDecisionKind.WaitCooldownOrMana, CombatEncounterOutcome.InProgress, "",
                $"cast_in_progress_wait({waitMs}ms)", "none", primary.Id, primaryName, primaryDist, null, hazardState, waitMs);
        }

        var isTargetlessBuffDispatch = rule.Role.Equals("buff", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(rule.SkillCategory, "Curse", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(rule.SkillCategory, "MinionCommand", StringComparison.OrdinalIgnoreCase);

        if (isTargetlessBuffDispatch)
        {
            if (!SendInputNative.TryParseKey(rule.Key, out var bvk, out var bmb))
                return Finish(false, CombatDecisionKind.Buff, CombatEncounterOutcome.InProgress, rule.Key, "invalid_buff_key", "none", primary.Id, primaryName, primaryDist,
                    new ActionDispatchResult(false, ActionDispatchOutcome.RejectedInvalidKey, "invalid_key"), hazardState, 50);

            var actId = ++session.ActionSeq;
            var intent = new StrictActionIntent(actId, null, rule.Name, SimSkillDelivery.InstantPoint, spec.Caller);
            ActionDispatchResult dRes = bmb is { } mb
                ? DispatchClickAtomic(arbiter, InputPriority.Combat, snap.WindowX + snap.WindowWidth / 2, snap.WindowY + snap.WindowHeight / 2, mb, holdMs, intent, intentSink, ensureFocused, dryRun, $"buff:{rule.Name}", ct, actId)
                : DispatchKeyAtomic(arbiter, InputPriority.Combat, bvk, holdMs, intent, intentSink, ensureFocused, dryRun, $"buff:{rule.Name}", ct, actId);

            PendingActionEvidence? pendingBuff = null;
            if (dRes.Accepted)
            {
                session.SkillLastUsedUtc[rule.Key] = now;
                pendingBuff = new PendingActionEvidence
                {
                    DecisionActionId = actId,
                    Kind = CombatDecisionKind.Buff,
                    TargetId = primary.Id,
                    TargetHpBefore = primary.HpCur,
                    PlayerPosBefore = snap.PlayerGrid,
                    PlayerHpBefore = playerHpCur,
                    SkillKey = rule.Key,
                    SkillRole = rule.Role,
                    PlayerManaBefore = snap.Vitals?.ManaCur ?? 0,
                    FriendlyProjectileIdsBefore = CaptureFriendlyProjectileIds(snap.Entities),
                    HasAlternativeOffensiveSkill = HasAlternativeEnabledOffensiveSkill(profile, rule.Key),
                    HadObservedSkillBar = observedBar is not null,
                };
            }
            else
            {
                session.SkillRetryAfterUtc[rule.Key] = now.AddMilliseconds(120);
            }

            return Finish(dRes.Accepted, CombatDecisionKind.Buff, CombatEncounterOutcome.InProgress, rule.Key,
                dRes.Accepted ? $"buff:{rule.Name}({rule.Key})" : $"buff_rejected:{dRes.Reason}", "none", primary.Id, primaryName, primaryDist, dRes, hazardState, 55, castAccepted: dRes.Accepted, pending: pendingBuff);
        }

        // Mode-aware target acquisition + 3D torso centroid projection + closed-loop visual servoing
        var aimMode = ResolveSkillAimMode(chosenSkill);
        var isLiveRuntime = IsLiveGameRuntime(runtime, arbiter);

        // Pre-cast Target Acquisition Gate: never LShift-whiff into pillars or out-of-range air
        var ruleMaxRange = rule.MaxRange > 0f ? rule.MaxRange : effMaxRange;
        if (primaryDist > ruleMaxRange + 1.5f)
        {
            if (spec.AllowChase && !suppressApproachForFullArenaKite && !suppressApproachForWolfFog && !suppressApproachForAzarianMidfield)
            {
                var stepTo = snap.PlayerGrid + NumVec2.Normalize(primary.Grid - snap.PlayerGrid) * MathF.Min(12f, primaryDist - ruleMaxRange + 3f);
                var (ax, ay) = NavigatorService.ComputeSafeScreenPoint(snap, stepTo.X, stepTo.Y);
                var actIdRange = ++session.ActionSeq;
                var appRes = DispatchPreemptibleMoveClick(arbiter, InputPriority.Combat, ax, ay, 110,
                    new StrictActionIntent(actIdRange, primary.Id, "approach_for_skill_range", null, "approach_for_skill_range",
                        $"range_close({primaryDist:F1}>{ruleMaxRange:F1})"),
                    intentSink, ensureFocused, dryRun, "approach_for_skill_range", ct, actIdRange,
                    runtime, world, session, effHazardMargin, playerHpCur, 0, out var preemptedRng);
                if (appRes.Accepted)
                {
                    TrackMoveCommandForWatchdog(session, snap, now, stepTo);
                    return Finish(true, CombatDecisionKind.Approach, CombatEncounterOutcome.InProgress, "LMB",
                        $"approach_for_skill_range({primaryDist:F1}>{ruleMaxRange:F1})", "approach_for_skill_range",
                        primary.Id, primaryName, primaryDist, appRes, hazardState, preemptedRng ? 16 : 35, moved: true);
                }
            }
            var rangeRes = new ActionDispatchResult(false, ActionDispatchOutcome.RejectedOffScreen, "acquisition_out_of_range");
            return Finish(false, CombatDecisionKind.Attack, CombatEncounterOutcome.InProgress, rule.Key,
                $"acquisition_out_of_range({primaryDist:F1}>{ruleMaxRange:F1})", "none", primary.Id, primaryName, primaryDist, rangeRes, hazardState, 35);
        }

        // Hold LShift (Attack-In-Place) on live ranged casts so PoE2 never auto-walks ranged characters into melee range!
        var holdShiftInPlace = isRangedArchetype && !dryRun
            && (arbiter.Capabilities.OccupiesPhysicalMouse || arbiter.Capabilities.Mode == InputExecutionMode.RemoteWorker);

        if (holdShiftInPlace && !hasLos && (aimMode == SkillAimMode.BallisticLead || chosenSkill.IsProjectile))
        {
            // Never freeze motionless for 2.5s spamming acquisition_los_blocked behind a tombstone when
            // LosRepositionCooldownUntilUtc skipped Bucket 7! Sidestep immediately around the obstacle.
            var sidestep = TacticalPositioningEngine.PlanSafeOrbitStrafe(
                snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                session.OrbitSign, effRangePolicy, profile.Evasion, keepoutPoints,
                unpulledMobPositions: unpulledMapMobs, arenaOriginPos: arenaOriginGrid,
                safeZoneTarget: safeZoneGoal, safeArenaMap: session.SafeArenaMap, cliffHazardPoints: cliffTurrets);
            if (sidestep.Kind != PositioningMoveKind.OrbitStrafe)
            {
                session.OrbitSign = -session.OrbitSign;
                sidestep = TacticalPositioningEngine.PlanSafeOrbitStrafe(
                    snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                    session.OrbitSign, effRangePolicy, profile.Evasion, keepoutPoints,
                    unpulledMobPositions: unpulledMapMobs, arenaOriginPos: arenaOriginGrid,
                    safeZoneTarget: safeZoneGoal, safeArenaMap: session.SafeArenaMap, cliffHazardPoints: cliffTurrets);
            }
            if (sidestep.Kind == PositioningMoveKind.OrbitStrafe)
            {
                var (sx, sy) = NavigatorService.ComputeSafeScreenPoint(snap, sidestep.TargetGrid.X, sidestep.TargetGrid.Y);
                var sideActId = ++session.ActionSeq;
                var sideRes = DispatchPreemptibleMoveClick(arbiter, InputPriority.Combat, sx, sy, 140,
                    new StrictActionIntent(sideActId, primary.Id, "los_sidestep", null, "los_sidestep", sidestep.Reason),
                    intentSink, ensureFocused, dryRun, "los_sidestep", ct, sideActId,
                    runtime, world, session, effHazardMargin, playerHpCur, 0, out var preemptedSide);
                if (sideRes.Accepted)
                {
                    session.LastOrbitUtc = now;
                    TrackMoveCommandForWatchdog(session, snap, now, sidestep.TargetGrid);
                    return Finish(true, CombatDecisionKind.RepositionForLos, CombatEncounterOutcome.InProgress, "LMB",
                        "los_blocked_sidestep", "los_sidestep", primary.Id, primaryName, primaryDist, sideRes, hazardState,
                        preemptedSide ? 16 : 35, moved: true);
                }
            }
            var losRes = new ActionDispatchResult(false, ActionDispatchOutcome.RejectedOffScreen, "acquisition_los_blocked");
            return Finish(false, CombatDecisionKind.Attack, CombatEncounterOutcome.InProgress, rule.Key,
                "acquisition_los_blocked", "none", primary.Id, primaryName, primaryDist, losRes, hazardState, 35);
        }

        var targetStationaryAction = primary.Action is
            { Phase: Poe2Live.ActorActionPhase.Startup or Poe2Live.ActorActionPhase.Active };
        var isFlameWallPlacement = IsFlameWallSkill(chosenSkill);
        var isFlameGasTrigger = string.Equals(chosenSynergy.Group, "witch_flame_gas", StringComparison.OrdinalIgnoreCase)
            && string.Equals(chosenSynergy.Role, "Trigger", StringComparison.OrdinalIgnoreCase);
        var baseAimGrid = chosenOverlapAnchor is not null
            ? (isFlameGasTrigger
                ? NumVec2.Lerp(primary.Grid, chosenOverlapAnchor.WorldGrid, 0.35f)
                : chosenOverlapAnchor.WorldGrid)
            : primary.Grid;
        if (chosenOverlapAnchor is null && isFlameWallPlacement && primaryDist >= 10f)
        {
            var dirToTarget = NumVec2.Normalize(primary.Grid - snap.PlayerGrid);
            if (hasRagingSpiritsBuff && !hasFlameGasPair)
            {
                // Live-verified on G2_4_3 Azarian (inc_20261229_064248): placing Flame Wall 12 cells in front of
                // the player at bd=45..60 spawns Raging Spirits 40+ cells away (wasting half their lifespan flying
                // -> 8 DPS when rag=0 vs 338 DPS when rag=4 on the Boss!). Without Sniper Gas Arrow synergy,
                // drop Flame Wall directly on the Boss's front edge (within 42 cells) so all 5 Raging Spirits
                // spawn right in the Boss's face and burn immediately!
                var dropDist = MathF.Min(MathF.Max(6f, primaryDist - 3.5f), 34f);
                baseAimGrid = snap.PlayerGrid + dirToTarget * dropDist;
            }
            else if (primaryDist > 26f)
            {
                // Place Flame Wall 12..14 cells directly in front of the player along the Boss vector so Sniper
                // Gas Arrows & Chaos Bolts pass right through the wall and ignite/detonate at 36..54 cells without
                // ever walking closer into Boss chilled ground!
                var wallDistFromPlayer = Math.Clamp(primaryDist * 0.32f, 12f, 14f);
                baseAimGrid = snap.PlayerGrid + dirToTarget * wallDistFromPlayer;
            }
            else
            {
                var frontOffset = hasFlameGasPair
                    ? Math.Clamp(primaryDist * 0.10f, 1.8f, 3.5f)
                    : Math.Clamp(primaryDist * 0.25f, 4.0f, 8.0f);
                baseAimGrid = primary.Grid - dirToTarget * frontOffset;
            }
        }
        var liveSnapAgeSec = isLiveRuntime ? Math.Clamp(snapshotAgeMs / 1000f, 0f, 0.10f) : 0f;

        NumVec2 aimGrid;
        float leadSec;
        NumVec2 estVel;
        if (chosenOverlapAnchor is not null || isFlameWallPlacement)
        {
            (aimGrid, leadSec, estVel) = (baseAimGrid, 0f, NumVec2.Zero);
        }
        else if (isLiveRuntime || aimMode == SkillAimMode.BallisticLead)
        {
            var projSpeed = chosenSkill.IsProjectile ? chosenSkill.ProjectileSpeed : 0f;
            (aimGrid, leadSec, estVel) = session.Velocity.ComputeModeAwareAimPoint(
                aimMode,
                snap.PlayerGrid,
                primary.Id,
                primary.Grid,
                projSpeed,
                vMs,
                snap.Terrain,
                isTargetStationaryAction: targetStationaryAction,
                snapshotAgeSec: liveSnapAgeSec);
        }
        else
        {
            (aimGrid, leadSec, estVel) = (baseAimGrid, 0f, NumVec2.Zero);
        }

        var aimWorldZ = isLiveRuntime
            ? ComputeAimWorldZ(primary, aimMode, snap.PlayerWorld.Z)
            : primary.World.Z;
        var (aimSx, aimSy, onScreen) = ProjectGridToScreen(snap, aimGrid, aimWorldZ);
        if (!onScreen)
            (aimSx, aimSy, onScreen) = ProjectGridToScreen(snap, primary.Grid, aimWorldZ);
        if (!onScreen)
        {
            if (spec.AllowChase && primaryDist > effMinRange + 2f && !suppressApproachForWolfFog)
            {
                var scrStop = MathF.Max(effMinRange + 2f, primaryDist - 8f);
                var scrStep = MathF.Min(12f, MathF.Max(4f, primaryDist - scrStop));
                var scrGoal = TryComputeSafeApproachGoal(
                    snap, primary.Grid, scrStop, scrStep, hazards, effHazardMargin, session, keepoutPoints,
                    isMinionSummoner, effMinRange, hostileMonsters, nearestMobDist, primaryDist, allowSoftFallback: true)
                    ?? ComputeApproachWaypoint(snap, primary.Grid, scrStop, scrStep, hazards, effHazardMargin, session, keepoutPoints);
                var (ax, ay) = NavigatorService.ComputeSafeScreenPoint(snap, scrGoal.X, scrGoal.Y);
                var actId = ++session.ActionSeq;
                var dRes = DispatchPreemptibleMoveClick(arbiter, InputPriority.Combat, ax, ay, 140,
                    new StrictActionIntent(actId, primary.Id, "approach_to_range", null, "approach_offscreen_target"),
                    intentSink, ensureFocused, dryRun, "approach_offscreen_target", ct, actId,
                    runtime, world, session, effHazardMargin, playerHpCur, 0, out var preemptedOff);
                candidates.Add(new CombatCandidateRecord("Positioning", CombatDecisionKind.Approach, "LMB", primaryName,
                    $"approach_offscreen({primaryDist:F1})", dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
                if (dRes.Accepted)
                {
                    TrackApproachProgress(session, snap.PlayerGrid, primaryDist);
                    TrackMoveCommandForWatchdog(session, snap, now, scrGoal);
                    return Finish(true, CombatDecisionKind.Approach, CombatEncounterOutcome.InProgress, "LMB",
                        $"approach_offscreen_target({primaryDist:F1})", "approach_to_range", primary.Id, primaryName, primaryDist, dRes, hazardState,
                        preemptedOff ? 16 : 45, moved: true);
                }
            }
            var offRes = new ActionDispatchResult(false, ActionDispatchOutcome.RejectedOffScreen, "target_off_screen");
            return Finish(false, CombatDecisionKind.Attack, CombatEncounterOutcome.InProgress, rule.Key, "target_off_screen", "none", primary.Id, primaryName, primaryDist, offRes, hazardState, 40);
        }

        if (!SendInputNative.TryParseKey(rule.Key, out var svk, out var smb))
            return Finish(false, CombatDecisionKind.Attack, CombatEncounterOutcome.InProgress, rule.Key, "invalid_skill_key", "none", primary.Id, primaryName, primaryDist,
                new ActionDispatchResult(false, ActionDispatchOutcome.RejectedInvalidKey, "invalid_key"), hazardState, 40);

        var castActionId = ++session.ActionSeq;
        var delivery = chosenSkill.IsProjectile ? SimSkillDelivery.LinearProjectile
            : chosenSkill.IsGroundAoE ? SimSkillDelivery.GroundAoE
            : SimSkillDelivery.InstantPoint;
        var castIntent = new StrictActionIntent(castActionId, primary.Id, rule.Name, delivery, spec.Caller,
            leadSec > 0.01f ? $"mode={aimMode},lead={leadSec:F2}s,v=({estVel.X:F1},{estVel.Y:F1})" : $"mode={aimMode},direct");

        var hoverTag = "";
        if (snap.HoveredEntityAddress != 0 && aimMode == SkillAimMode.HoverEntityLock)
            hoverTag = snap.HoveredEntityAddress == primary.Address ? " [hover=ok]" : " [hover=miss]";

        var castPreempted = false;
        ActionDispatchResult castDispatch = DispatchServoedCastAtomic(
            arbiter, InputPriority.Combat, aimSx, aimSy, smb, svk, holdMs,
            castIntent, intentSink, ensureFocused, dryRun, $"attack:{rule.Name}({rule.Key})",
            ct, castActionId, holdShiftInPlace,
            runtime, world, session, primary.Id, aimMode,
            chosenSkill.IsProjectile ? chosenSkill.ProjectileSpeed : 0f,
            chosenOverlapAnchor is not null, effHazardMargin, playerHpCur, sessionStartEpochMs,
            out castPreempted);

        if (castDispatch.Accepted)
        {
            if (isLiveRuntime && !spec.IsBossEncounter
                && !primary.IsBoss && primary.Rarity != Poe2Live.Rarity.Unique
                && primary.HpCur > 0)
            {
                if (primary.Id != session.ZeroDamageTargetId || primary.HpCur < session.ZeroDamageStartHp)
                {
                    session.ZeroDamageTargetId = primary.Id;
                    session.ZeroDamageStartHp = primary.HpCur;
                    session.ZeroDamageAttacks = 1;
                    session.ZeroDamageFirstUtc = now;
                }
                else
                {
                    session.ZeroDamageAttacks++;
                    var isDormantLandmark = (primary.Metadata ?? "").Contains("LANDMARK", StringComparison.OrdinalIgnoreCase);
                    var minZeroHits = isDormantLandmark ? 3 : 6;
                    var minZeroSec = isDormantLandmark ? 1.0 : 2.2;
                    if (session.ZeroDamageAttacks >= minZeroHits
                        && (now - session.ZeroDamageFirstUtc).TotalSeconds >= minZeroSec)
                    {
                        session.BlacklistTarget(primary.Id, now.AddSeconds(120));
                        world.Blacklist(primary.Id, TimeSpan.FromSeconds(120), "zero_damage_unawakened_or_obstructed");
                        log?.Invoke($"[COMBAT][BLACKLIST] 非首领目标 {primaryName} (#{primary.Id}, HP={primary.HpCur}/{primary.HpMax}, d={primaryDist:F1}) 连续 {session.ZeroDamageAttacks} 次攻击 0 掉血（未唤醒/隔墙/潜地），拉黑 120s 避免空打空气");
                        session.ZeroDamageTargetId = 0;
                        session.ZeroDamageAttacks = 0;
                    }
                }
            }
            if (bossInRecovery)
                session.WhiffPunishAttacks++;
            session.ConsecutiveLosRepositions = 0;
            session.ConsecutiveKitesWithoutCast = 0;
            session.AttacksSinceLastStrafe++;
            session.SkillLastUsedUtc[rule.Key] = now;
            if (useLiveCastLock)
            {
                var castLockMs = ResolveCastLockMs(snap.CharacterMemory, chosenSkill, isFlameWallPlacement);
                if (castLockMs > 0)
                    session.CastLockUntilUtc = now.AddMilliseconds(castLockMs);
            }
            if (!string.IsNullOrWhiteSpace(chosenSynergy.Group))
            {
                if (string.Equals(chosenSynergy.Role, "Setup", StringComparison.OrdinalIgnoreCase))
                {
                    var anchorGrid = (chosenSynergy.SameTargetOnly || (isFlameWallPlacement && primaryDist > 26f))
                        ? primary.Grid
                        : aimGrid;
                    session.RecordComboAnchor(chosenSynergy.Group, primary.Id, anchorGrid, vMs, chosenSynergy.ExpiryMs);
                }
                else if (string.Equals(chosenSynergy.Role, "Consume", StringComparison.OrdinalIgnoreCase))
                {
                    if (chosenSynergy.SameTargetOnly)
                        session.ConsumeComboAnchorsForTarget(chosenSynergy.Group, primary.Id, vMs);
                    else
                        session.ConsumeComboAnchorsNear(chosenSynergy.Group, primary.Grid, chosenSynergy.AnchorRadius > 0f ? chosenSynergy.AnchorRadius : 11.5f, vMs);
                }
            }
            var isBasic = rule.Role.Equals("basic", StringComparison.OrdinalIgnoreCase);
            var pendingAtk = new PendingActionEvidence
            {
                DecisionActionId = castActionId,
                Kind = CombatDecisionKind.Attack,
                TargetId = primary.Id,
                TargetHpBefore = primary.HpCur,
                PlayerPosBefore = snap.PlayerGrid,
                PlayerHpBefore = playerHpCur,
                SkillKey = rule.Key,
                SkillRole = rule.Role,
                PlayerManaBefore = snap.Vitals?.ManaCur ?? 0,
                FriendlyProjectileIdsBefore = CaptureFriendlyProjectileIds(snap.Entities),
                HasAlternativeOffensiveSkill = HasAlternativeEnabledOffensiveSkill(profile, rule.Key),
                HadObservedSkillBar = observedBar is not null,
            };
            var baseReason = string.IsNullOrEmpty(synergyTag)
                ? $"attack:{rule.Name}({rule.Key}) mode={aimMode} lead={leadSec:F2}s{hoverTag}"
                : $"attack:{rule.Name}({rule.Key}) {synergyTag} mode={aimMode} lead={leadSec:F2}s{hoverTag}";
            var reasonStr = bossInRecovery ? $"{baseReason} [whiff_punish]" : baseReason;
            return Finish(true, CombatDecisionKind.Attack, CombatEncounterOutcome.InProgress, rule.Key,
                reasonStr, "none", primary.Id, primaryName, primaryDist, castDispatch, hazardState,
                sleepMs: castPreempted ? 16 : (isLiveRuntime ? 20 : 55), castAccepted: true, usedBasic: isBasic, pending: pendingAtk);
        }

        session.SkillRetryAfterUtc[rule.Key] = now.AddMilliseconds(120);
        return Finish(false, CombatDecisionKind.Attack, CombatEncounterOutcome.InProgress, rule.Key,
            $"attack_rejected:{castDispatch.Reason}", "none", primary.Id, primaryName, primaryDist, castDispatch, hazardState, 60);
    }

    public CombatEncounterResult RunEncounterLoop(
        IScriptRuntime runtime,
        InputArbiter arbiter,
        CombatEngagementSpec spec,
        CombatSessionState session,
        bool dryRun,
        bool disableAutoFlask,
        CancellationToken ct,
        Func<string, bool>? ensureFocused = null,
        Action<string>? log = null,
        Action? onAutoResurrect = null)
    {
        session.ResetTransientEncounterState();
        var s0 = runtime.GetSnapshot();
        var startAreaHash = s0.AreaHash;
        var startedAt = _clock.UtcNow;
        var deadline = startedAt.AddMilliseconds(Math.Max(100, spec.TimeoutMs));
        var startEpochMs = runtime is StrictCombatSimulator ? 0L : (long)(startedAt - DateTime.UnixEpoch).TotalMilliseconds;

        var world = new WorldModel(_clock);
        UpdateWorld(world, s0);

        BossTacticalProfile? bossStrat = null;
        string bossShortName = "";
        double startBossHpPct = 100.0;
        double lastBossHpPct = 100.0;
        var initialDeadCount = session.ConfirmedDeadEnemyIds.Count;

        if (spec.IsBossEncounter)
        {
            var initialLookup = ResolveBossEntity(s0, world, spec, session);
            if (initialLookup.State != BossLookupState.Alive || initialLookup.Entity is not { } b0)
            {
                return new CombatEncounterResult(
                    CombatEncounterOutcome.OutOfRange, false, false, "boss_not_found",
                    0, 0, 0, 0, 0, 0, 0, 0, s0.Vitals?.HpPct ?? 100.0, 0, 0, 0, null, "", session.SnapshotTraces());
            }
            session.TrackedTargetId = b0.Id;
            bossShortName = ExtractShortName(b0.Metadata);
            session.TrackedTargetName = bossShortName;
            session.LastKnownBossGrid = b0.Grid;
            bossStrat = spec.OverrideBossProfile ?? BossStrategyRegistry.Match(b0.Metadata, s0.AreaCode);
            startBossHpPct = b0.HpMax > 0 ? Math.Round(b0.HpCur * 100.0 / b0.HpMax, 1) : 100.0;
            lastBossHpPct = startBossHpPct;
            var activeProf = ResolveEffectiveProfile(session, out _, out _, out _);
            var hm = IsOfflineSimulator(runtime) || spec.OverrideBossProfile is not null
                ? Math.Clamp(2.5f + bossStrat.HazardMarginBonus * 0.4f, 2.5f, 5.0f)
                : Math.Clamp(1.8f + bossStrat.HazardMarginBonus * 0.18f, 1.8f, 3.4f);
            if (activeProf.Archetype == CombatArchetype.MinionSummoner)
            {
                // Cap live Boss hazard margin at 3.0f: 4.5f caused V5 Rathbreaker to panic-escape 34x in 17.6s into cliffside archers.
                // Guard low <= high because bosses with HazardMarginBonus >= 7 (e.g. Rudja = 7.0 -> 3.06f) exceed 3.0f.
                var maxHm = activeProf.Evasion.MaxHazardMargin > 0f ? activeProf.Evasion.MaxHazardMargin : 7.0f;
                var hi = MathF.Min(maxHm, 3.0f);
                hm = activeProf.Evasion.BaseHazardMargin > hm
                    ? Math.Clamp(activeProf.Evasion.BaseHazardMargin, MathF.Min(hm, hi), hi)
                    : MathF.Min(hm, hi);
            }
            spec = spec with { OverrideHazardMargin = spec.OverrideHazardMargin ?? hm };
            var isRangedLog = activeProf.Archetype is CombatArchetype.RangedKite or CombatArchetype.MinionSummoner;
            var logMinR = bossStrat.PreferredMaxRange <= 36f
                ? bossStrat.PreferredMinRange
                : isRangedLog && bossStrat.PreferredMinRange >= 20f
                    ? (activeProf.Archetype == CombatArchetype.MinionSummoner
                        ? MathF.Max(activeProf.Range.PreferredMinRange, bossStrat.PreferredMinRange)
                        : MathF.Min(activeProf.Range.PreferredMinRange, bossStrat.PreferredMinRange))
                    : MathF.Max(activeProf.Range.PreferredMinRange, isRangedLog ? bossStrat.PreferredMinRange : 0f);
            if (activeProf.Archetype == CombatArchetype.MinionSummoner && bossStrat.PreferredMaxRange > 36f)
                logMinR = MathF.Max(logMinR, 20f);
            var profMax = activeProf.Range.PreferredMaxRange > 0 ? activeProf.Range.PreferredMaxRange : 46f;
            var logMaxR = bossStrat.PreferredMaxRange <= 36f
                ? bossStrat.PreferredMaxRange
                : isRangedLog
                    ? MathF.Max(MathF.Max(profMax, bossStrat.PreferredMaxRange), activeProf.Archetype == CombatArchetype.MinionSummoner ? 54f : 48f)
                    : MathF.Min(profMax, bossStrat.PreferredMaxRange);
            log?.Invoke($"[BOSS] 启动统一战斗策略 [{bossStrat.NameZh}] ({bossShortName}): 射程={logMinR:F0}-{logMaxR:F0} (远程原地施法={isRangedLog}), 危险躲避余量={hm:F1}, 环绕走位={bossStrat.OrbitStrafe}, 优先清小怪={bossStrat.PrioritizeAdds}");
        }

        double minPlayerHpPct = s0.Vitals?.HpPct ?? 100.0;
        double prevPlayerHpPct = minPlayerHpPct;
        session.ResetEncounterHitTelemetry(s0.Vitals?.HpCur ?? -1, startedAt);
        int attacksDispatched = 0, attacksRejected = 0, basicSwings = 0, kites = 0, orbits = 0, burstHits = 0, dryRunTicks = 0;
        string? lastNoSkillReason = null;
        string lastSkillUsed = "";
        var finalOutcome = CombatEncounterOutcome.Timeout;
        string finalReason = "timeout";

        while (_clock.UtcNow <= deadline)
        {
            ct.ThrowIfCancellationRequested();
            var snap = runtime.GetSnapshot();
            if (!snap.InGame || snap.AreaHash != startAreaHash)
            {
                _hub.ClearTransientSafetyState(startAreaHash);
                session.OnZoneChangedOrDeath(snap.AreaHash);
                finalOutcome = CombatEncounterOutcome.ZoneChanged;
                finalReason = "zone_changed";
                break;
            }

            if (snap.Vitals is { IsDead: true } || snap.ResurrectDialog is { IsOpen: true })
            {
                if (spec.IsBossEncounter || HasBossInEntities(snap.Entities))
                {
                    var deathNow = _clock.UtcNow;
                    var deathVMs = runtime is StrictCombatSimulator scsDeath
                        ? scsDeath.VirtualElapsedMs
                        : (long)(deathNow - DateTime.UnixEpoch).TotalMilliseconds - startEpochMs;
                    ObserveBossHpDropUnknownVisuals(snap, session, deathNow, deathVMs, snap.Vitals?.HpCur ?? 0, log);
                }
                _hub.ClearTransientSafetyState();
                session.OnZoneChangedOrDeath(snap.AreaHash);
                finalOutcome = CombatEncounterOutcome.PlayerDied;
                finalReason = "player_died";
                if (spec.AutoResurrect && onAutoResurrect is not null)
                    onAutoResurrect();
                break;
            }

            var curHp = snap.Vitals?.HpPct ?? 100.0;
            if (curHp < minPlayerHpPct) minPlayerHpPct = curHp;
            if (prevPlayerHpPct - curHp >= 18.0) burstHits++;
            prevPlayerHpPct = curHp;

            UpdateWorld(world, snap);
            if (spec.IsBossEncounter && session.TrackedTargetId is { } btid)
            {
                var curBoss = snap.Entities.FirstOrDefault(e => e.Id == btid);
                if (curBoss.Id != 0 && curBoss.HpMax > 0)
                    lastBossHpPct = Math.Round(curBoss.HpCur * 100.0 / curBoss.HpMax, 1);
            }

            var tick = EvaluateSingleTick(snap, world, arbiter, spec, session, runtime, dryRun, disableAutoFlask, ct, ensureFocused, log, startEpochMs);

            if (tick.Kind == CombatDecisionKind.Kite && tick.MovedSignificantly) kites++;
            if (tick.Kind == CombatDecisionKind.OrbitStrafe && tick.MovedSignificantly) orbits++;
            if (tick.CastAccepted)
            {
                attacksDispatched++;
                if (tick.UsedBasicFallback) basicSwings++;
                var chosenCand = tick.Trace.Candidates.FirstOrDefault(c => c.Selected && c.Kind is CombatDecisionKind.Attack or CombatDecisionKind.Buff);
                if (chosenCand is not null)
                {
                    var paren = chosenCand.Reason.LastIndexOf('(');
                    lastSkillUsed = paren > 0 ? chosenCand.Reason[..paren] : chosenCand.Reason;
                }
                else if (!string.IsNullOrEmpty(tick.Trace.ChosenKey))
                {
                    lastSkillUsed = tick.Trace.ChosenKey;
                }
            }
            else if (tick.Dispatch is { Accepted: false })
            {
                attacksRejected++;
            }
            if (tick.Kind == CombatDecisionKind.NoCastableSkill)
                lastNoSkillReason = tick.Summary;

            if (tick.EncounterOutcome is CombatEncounterOutcome.ConfirmedKilled)
            {
                finalOutcome = CombatEncounterOutcome.ConfirmedKilled;
                finalReason = "boss_defeated";
                lastBossHpPct = 0.0;
                break;
            }
            if (tick.EncounterOutcome is CombatEncounterOutcome.ScriptedExecutionReady)
            {
                finalOutcome = CombatEncounterOutcome.ScriptedExecutionReady;
                finalReason = tick.Trace.ChosenReason;
                break;
            }
            if (tick.EncounterOutcome is CombatEncounterOutcome.AreaCleared)
            {
                finalOutcome = CombatEncounterOutcome.AreaCleared;
                finalReason = "cleared";
                break;
            }
            if (tick.EncounterOutcome is CombatEncounterOutcome.TemporarilyMissing)
            {
                finalOutcome = CombatEncounterOutcome.TemporarilyMissing;
                finalReason = "boss_missing_unconfirmed";
                break;
            }
            if (tick.EncounterOutcome is CombatEncounterOutcome.OutOfRange)
            {
                finalOutcome = CombatEncounterOutcome.OutOfRange;
                finalReason = "out_of_range";
                break;
            }

            if (dryRun && ++dryRunTicks >= 2)
            {
                finalOutcome = CombatEncounterOutcome.DryRunPreview;
                finalReason = "dry_run_preview";
                break;
            }

            var remMs = (int)(deadline - _clock.UtcNow).TotalMilliseconds;
            if (remMs <= 0) break;
            var isSim = IsOfflineSimulator(runtime);
            var minSleep = isSim ? 25 : 16;
            var maxSleep = isSim ? 110 : (spec.IsBossEncounter ? 40 : 65);
            var sleep = Math.Min(Math.Clamp(tick.SuggestedSleepMs, minSleep, maxSleep), remMs);
            _clock.Sleep(sleep, ct);
        }

        // Final closed-loop settlement pass before generating report
        var endSnap = runtime.GetSnapshot();
        var endVMs = runtime is StrictCombatSimulator s2 ? s2.VirtualElapsedMs : (long)(_clock.UtcNow - DateTime.UnixEpoch).TotalMilliseconds - startEpochMs;
        UpdateWorld(world, endSnap);
        SettlePendingEvidence(endSnap, world, session, runtime as ISimActionIntentSink, endVMs, _clock.UtcNow, finalPass: true);

        if (spec.IsBossEncounter && finalOutcome == CombatEncounterOutcome.Timeout && session.TrackedTargetId is { } tidFinal)
        {
            ObserveEntities(endSnap, endVMs, session);
            if (session.ConfirmedDeadEnemyIds.Contains(tidFinal))
            {
                finalOutcome = CombatEncounterOutcome.ConfirmedKilled;
                finalReason = "boss_defeated";
                lastBossHpPct = 0.0;
            }
        }

        var elapsedSec = Math.Round((_clock.UtcNow - startedAt).TotalSeconds, 2);
        var confirmedKills = Math.Max(0, session.ConfirmedDeadEnemyIds.Count - initialDeadCount);
        var confirmedBossKill = finalOutcome == CombatEncounterOutcome.ConfirmedKilled;

        return new CombatEncounterResult(
            Outcome: finalOutcome,
            Defeated: confirmedBossKill,
            ConfirmedKilled: confirmedBossKill,
            Reason: finalReason,
            ConfirmedKills: confirmedKills,
            AttacksDispatched: attacksDispatched,
            AttacksRejected: attacksRejected,
            BasicFallbackSwings: basicSwings,
            HazardsDodged: session.HazardsDodgedConfirmed, // Honest confirmed dodges ONLY!
            KitesExecuted: kites,
            OrbitMovesExecuted: orbits,
            BurstHitsTaken: burstHits,
            MinPlayerHpPct: Math.Round(minPlayerHpPct, 1),
            StartBossHpPct: startBossHpPct,
            EndBossHpPct: lastBossHpPct,
            ElapsedSec: elapsedSec,
            BossProfile: bossStrat,
            BossShortName: bossShortName,
            RecentTraces: session.SnapshotTraces(),
            LastNoSkillReason: lastNoSkillReason,
            LastSkillUsed: lastSkillUsed,
            HazardsDodgeRequested: session.HazardsDodgeRequested,
            HazardsDodgeDispatched: session.HazardsDodgeDispatched,
            HazardsDodgeDisplaced: session.HazardsDodgeDisplaced,
            HazardsDodgedConfirmed: session.HazardsDodgedConfirmed,
            HazardsDodgeFailedHit: session.HazardsDodgeFailedHit,
            HazardsDodgeUnconfirmed: session.HazardsDodgeUnconfirmed,
            WhiffPunishAttacks: session.WhiffPunishAttacks,
            StutterStepsExecuted: session.StutterStepsExecuted,
            TotalUndodgedHits: session.EncounterTotalUndodgedHits,
            TotalDamageTaken: session.EncounterTotalDamageTaken,
            LifeFlasksUsed: session.EncounterLifeFlasksUsed,
            FirstEmptyLifeFlaskSec: session.EncounterFirstEmptyLifeFlaskSec,
            UndodgedHitsSummary: session.FormatUndodgedHitsSummary());
    }

    private static bool IsEnclosedByDestructibleWalls(NumVec2 playerGrid, List<Poe2Live.EntityDot> walls, out float maxAngularGapRad)
    {
        maxAngularGapRad = MathF.PI * 2f;
        if (walls.Count < 5)
            return false;

        var angles = new float[walls.Count];
        for (int i = 0; i < walls.Count; i++)
        {
            var d = walls[i].Grid - playerGrid;
            angles[i] = MathF.Atan2(d.Y, d.X);
        }
        Array.Sort(angles);

        var maxGap = 0f;
        for (int i = 0; i < angles.Length; i++)
        {
            var next = i + 1 < angles.Length ? angles[i + 1] : angles[0] + MathF.PI * 2f;
            var gap = next - angles[i];
            if (gap > maxGap) maxGap = gap;
        }
        maxAngularGapRad = maxGap;
        // Enclosed if no gap >= ~52 degrees exists around the player!
        return maxGap < 0.90f;
    }

    internal static string AttributeUndodgedHitSource(
        NumVec2 playerGrid,
        IReadOnlyList<GroundHazard> hazards,
        IReadOnlyList<Poe2Live.EntityDot> hostileMonsters,
        bool insideBoneCage,
        int damageTaken = 0,
        IReadOnlyList<Poe2Live.EntityDot>? allEntities = null)
    {
        string? best = null;
        var bestScore = float.NegativeInfinity;
        string? bestLowThreatPool = null;
        var bestLowThreatScore = float.NegativeInfinity;
        var isBurstHit = damageTaken >= 15;

        for (int i = 0; i < hazards.Count; i++)
        {
            var h = hazards[i];
            var clr = WorldModel.ComputeHazardClearance(playerGrid, h);
            var isVsge = !string.IsNullOrEmpty(h.Metadata)
                && h.Metadata.Contains("VisibleServerGroundEffect", StringComparison.OrdinalIgnoreCase);
            var isHighThreatBossHazard = h.IsFromActorAction
                || h.ThreatWeight >= 3.4f
                || WorldModel.IsSurgeHazardMetadata(h.Metadata)
                || WorldModel.IsChasingHazardMetadata(h.Metadata);
            var maxClr = isHighThreatBossHazard ? 8.5f : 6.5f;
            if (clr > maxClr) continue;

            var label = string.IsNullOrWhiteSpace(h.ShortName) ? ExtractShortName(h.Metadata) : h.ShortName;
            // Static chilled-ground VSGE pools (ThreatWeight < 2.5) only tick -1..-4 HP; penalize them strongly
            // against active Surges / ChasingDaemons / Boss Slams / BossEffects so burst damage isn't misattributed.
            // Large BloodPool:VSGE pools (ThreatWeight >= 2.5) attribute degen ticks cleanly while still yielding to
            // heavy burst sources (SporePod / VoodooKing3SpellProj) when damageTaken >= 15.
            if ((isVsge && h.ThreatWeight < 2.5f) || h.ThreatWeight <= 1.2f)
            {
                var poolScore = (6.5f - clr) * 1.4f + h.ThreatWeight * 2.0f - (isBurstHit ? 18.0f : 6.0f);
                if (poolScore > bestLowThreatScore)
                {
                    bestLowThreatScore = poolScore;
                    bestLowThreatPool = label;
                }
                if (!isBurstHit && poolScore > bestScore)
                {
                    bestScore = poolScore;
                    best = label;
                }
                continue;
            }

            var score = (maxClr - clr) * 2.5f + h.ThreatWeight * 5.0f;
            if (isVsge && isBurstHit)
                score -= 10.0f;
            if (WorldModel.IsSurgeHazardMetadata(h.Metadata) || WorldModel.IsChasingHazardMetadata(h.Metadata))
                score += 6.0f;
            if (h.IsFromActorAction)
                score += 4.0f;

            if (score > bestScore)
            {
                bestScore = score;
                best = label;
            }
        }

        // Check nearby Boss-hazard monsters (Surges/Ghosts/ChasingDaemons) directly if not already matched
        if (best is null && allEntities is { Count: > 0 })
        {
            var bestHazMobDist = float.PositiveInfinity;
            string? bestHazMob = null;
            for (int i = 0; i < allEntities.Count; i++)
            {
                var e = allEntities[i];
                if (!WorldModel.IsBossHazardMonster(e, out _, out _))
                    continue;
                var d = (e.Grid - playerGrid).Length();
                if (d <= 16f && d < bestHazMobDist)
                {
                    bestHazMobDist = d;
                    bestHazMob = ExtractShortName(e.Metadata);
                }
            }
            if (bestHazMob is not null)
                best = bestHazMob;
        }

        if (best is null)
        {
            var mobScanDist = isBurstHit ? 26f : 18f;
            var nearestMob = hostileMonsters
                .Where(m => !WorldModel.IsDestructibleWallMonster(m) && (m.Grid - playerGrid).Length() <= mobScanDist)
                .OrderByDescending(m => (m.IsBoss || m.Rarity == Poe2Live.Rarity.Unique) ? 1 : 0)
                .ThenBy(m => (m.Grid - playerGrid).Length())
                .FirstOrDefault();
            if (nearestMob.Id != 0)
            {
                var actSkill = nearestMob.Action?.SkillName;
                var mobName = ExtractShortName(nearestMob.Metadata);
                best = !string.IsNullOrWhiteSpace(actSkill) ? $"{mobName}:{actSkill}" : $"{mobName}(近战/未追踪投射物)";
            }
        }

        best ??= bestLowThreatPool ?? "UntrackedEffect";
        return insideBoneCage ? $"{best}[骨牢内]" : best;
    }

    private static bool IsUnmaskableBasicKey(string skillKey, string skillRole, bool hasAlternativeOffensiveSkill = true) =>
        skillRole.Equals("basic", StringComparison.OrdinalIgnoreCase)
        || skillKey.Equals("T", StringComparison.OrdinalIgnoreCase)
        || !hasAlternativeOffensiveSkill;

    private static bool HasAlternativeEnabledOffensiveSkill(CombatStrategyProfile profile, string currentKey)
    {
        for (int i = 0; i < profile.Rotation.Count; i++)
        {
            var r = profile.Rotation[i];
            if (!r.Enabled) continue;
            if (r.Role.Equals("buff", StringComparison.OrdinalIgnoreCase)
                || r.Role.Equals("movement", StringComparison.OrdinalIgnoreCase)
                || r.DeliveryKind == SkillDeliveryKind.Movement)
                continue;
            if (!r.Key.Equals(currentKey, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static bool IsFriendlyProjectileEntity(Poe2Live.EntityDot e)
    {
        if (!e.IsFriendly || e.Id == 0)
            return false;
        var meta = e.Metadata;
        if (string.IsNullOrEmpty(meta))
            return false;
        return meta.Contains("Projectile", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("Bolt", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("Arrow", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("Spear", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("Spell", StringComparison.OrdinalIgnoreCase);
    }

    private static uint[]? CaptureFriendlyProjectileIds(IReadOnlyList<Poe2Live.EntityDot>? entities)
    {
        if (entities is not { Count: > 0 })
            return null;
        List<uint>? ids = null;
        for (int i = 0; i < entities.Count; i++)
        {
            var e = entities[i];
            if (!IsFriendlyProjectileEntity(e))
                continue;
            ids ??= new List<uint>(4);
            ids.Add(e.Id);
        }
        return ids is { Count: > 0 } ? ids.ToArray() : null;
    }

    private static bool HasNewFriendlyProjectile(IReadOnlyList<Poe2Live.EntityDot>? entities, uint[]? idsBefore)
    {
        if (entities is not { Count: > 0 })
            return false;
        for (int i = 0; i < entities.Count; i++)
        {
            var e = entities[i];
            if (!IsFriendlyProjectileEntity(e))
                continue;
            if (idsBefore is null || Array.IndexOf(idsBefore, e.Id) < 0)
                return true;
        }
        return false;
    }

    private static void SettlePendingEvidence(
        ScriptGameSnapshot snap,
        WorldModel world,
        CombatSessionState session,
        ISimActionIntentSink? intentSink,
        long vMs,
        DateTime nowUtc,
        bool finalPass = false)
    {
        var curHp = snap.Vitals?.HpCur ?? 0;
        var activeHazards = world.FindGroundHazards(60f);

        for (int i = 0; i < session.PendingEvidence.Count; i++)
        {
            var p = session.PendingEvidence[i];
            if (p.Settled) continue;

            if (p.AreaHash != 0 && snap.AreaHash != 0 && p.AreaHash != snap.AreaHash)
            {
                p.Settled = true;
                session.UpdateTraceEvidence(p.TraceIndex, "cancelled_zone_changed");
                continue;
            }

            if (p.Kind == CombatDecisionKind.Attack)
            {
                var simTrace = intentSink?.GetAttackTraceForDecision(p.DecisionActionId);
                if (simTrace is not null)
                {
                    if (simTrace.Outcome == StrictAttackOutcome.InFlight && !finalPass && (vMs - p.DispatchedAtMs) < 900)
                    {
                        session.UpdateTraceEvidence(p.TraceIndex, "InFlight");
                        continue;
                    }
                    p.Settled = true;
                    if (!p.HadObservedSkillBar && !string.IsNullOrEmpty(p.SkillKey) && !IsUnmaskableBasicKey(p.SkillKey, p.SkillRole, p.HasAlternativeOffensiveSkill))
                    {
                        if (simTrace.DamageDealt > 0)
                        {
                            session.ConfirmedWorkingSkillKeys.Add(p.SkillKey);
                            session.SkillZeroEffectStreak[p.SkillKey] = 0;
                            session.SkillMaskedUntilUtc.Remove(p.SkillKey);
                        }
                        else if (simTrace.Outcome == StrictAttackOutcome.NotCast && !session.ConfirmedWorkingSkillKeys.Contains(p.SkillKey))
                        {
                            var streak = session.SkillZeroEffectStreak.GetValueOrDefault(p.SkillKey) + 1;
                            session.SkillZeroEffectStreak[p.SkillKey] = streak;
                            var maskThreshold = p.SkillKey.Equals("RMB", StringComparison.OrdinalIgnoreCase) ? 4 : 2;
                            if (streak >= maskThreshold)
                                session.SkillMaskedUntilUtc[p.SkillKey] = nowUtc.AddSeconds(30);
                        }
                    }
                    var ev = simTrace.Outcome switch
                    {
                        StrictAttackOutcome.HitDamaged => $"HitDamaged(-{simTrace.DamageDealt},target={simTrace.HitTargetId})",
                        StrictAttackOutcome.WrongTarget => $"WrongTarget(intended={simTrace.IntendedTargetId},hit={simTrace.HitTargetId})",
                        StrictAttackOutcome.HitImmune => $"HitImmune(target={simTrace.HitTargetId})",
                        StrictAttackOutcome.Missed => $"Missed({simTrace.Note})",
                        StrictAttackOutcome.InFlight => "InFlightUnresolved",
                        StrictAttackOutcome.NotCast => $"NotCast({simTrace.Note})",
                        _ => "Unknown",
                    };
                    session.UpdateTraceEvidence(p.TraceIndex, ev);
                    continue;
                }

                // Live/non-sim fallback: inspect observed HP & mana delta
                var elapsedMs = vMs - p.DispatchedAtMs;
                var curMana = snap.Vitals?.ManaCur ?? p.PlayerManaBefore;
                var manaDrop = p.PlayerManaBefore - curMana;
                var targetHpDrop = 0;
                var curTargetHp = p.TargetHpBefore;
                if (p.TargetId is { } tid)
                {
                    var ent = snap.Entities.FirstOrDefault(e => e.Id == tid);
                    if (ent.Id != 0)
                    {
                        curTargetHp = ent.HpCur;
                        targetHpDrop = p.TargetHpBefore - ent.HpCur;
                    }
                    else if (session.ConfirmedDeadEnemyIds.Contains(tid) && p.TargetHpBefore > 0)
                    {
                        curTargetHp = 0;
                        targetHpDrop = p.TargetHpBefore;
                    }
                }

                var trackMasking = !p.HadObservedSkillBar
                    && !string.IsNullOrEmpty(p.SkillKey)
                    && !IsUnmaskableBasicKey(p.SkillKey, p.SkillRole, p.HasAlternativeOffensiveSkill);
                var spawnedFriendlyProjectile = HasNewFriendlyProjectile(snap.Entities, p.FriendlyProjectileIdsBefore);

                if (targetHpDrop > 0)
                {
                    if (!string.IsNullOrEmpty(p.SkillKey))
                        session.ConfirmedWorkingSkillKeys.Add(p.SkillKey);
                    if (trackMasking)
                    {
                        session.SkillZeroEffectStreak[p.SkillKey] = 0;
                        session.SkillMaskedUntilUtc.Remove(p.SkillKey);
                    }
                    p.Settled = true;
                    session.UpdateTraceEvidence(p.TraceIndex, $"ObservedHpDrop({p.TargetHpBefore}->{curTargetHp})");
                    continue;
                }

                if (manaDrop > 0 || spawnedFriendlyProjectile)
                {
                    if (!string.IsNullOrEmpty(p.SkillKey))
                        session.ConfirmedWorkingSkillKeys.Add(p.SkillKey);
                    if (trackMasking)
                    {
                        session.SkillZeroEffectStreak[p.SkillKey] = 0;
                        session.SkillMaskedUntilUtc.Remove(p.SkillKey);
                        p.ZeroEffectEvaluated = true;
                    }
                }
                else if (trackMasking && !p.ZeroEffectEvaluated && elapsedMs >= 300)
                {
                    p.ZeroEffectEvaluated = true;
                    if (!session.ConfirmedWorkingSkillKeys.Contains(p.SkillKey))
                    {
                        var streak = session.SkillZeroEffectStreak.GetValueOrDefault(p.SkillKey) + 1;
                        session.SkillZeroEffectStreak[p.SkillKey] = streak;
                        var maskThreshold = p.SkillKey.Equals("RMB", StringComparison.OrdinalIgnoreCase) ? 4 : 2;
                        if (streak >= maskThreshold)
                            session.SkillMaskedUntilUtc[p.SkillKey] = nowUtc.AddSeconds(30);
                    }
                }

                if (finalPass || elapsedMs >= 450)
                {
                    p.Settled = true;
                    session.UpdateTraceEvidence(p.TraceIndex, "Unknown(no_impact_observation)");
                }
            }
            else if (p.Kind == CombatDecisionKind.Buff)
            {
                var elapsedMs = vMs - p.DispatchedAtMs;
                var curMana = snap.Vitals?.ManaCur ?? p.PlayerManaBefore;
                var manaDrop = p.PlayerManaBefore - curMana;
                var trackMasking = !p.HadObservedSkillBar
                    && !string.IsNullOrEmpty(p.SkillKey)
                    && !IsUnmaskableBasicKey(p.SkillKey, p.SkillRole, hasAlternativeOffensiveSkill: true);

                if (trackMasking)
                {
                    if (manaDrop > 0)
                    {
                        session.ConfirmedWorkingSkillKeys.Add(p.SkillKey);
                        session.SkillZeroEffectStreak[p.SkillKey] = 0;
                        session.SkillMaskedUntilUtc.Remove(p.SkillKey);
                        p.Settled = true;
                        session.UpdateTraceEvidence(p.TraceIndex, $"ObservedManaDrop({p.PlayerManaBefore}->{curMana})");
                        continue;
                    }
                    if (!p.ZeroEffectEvaluated && elapsedMs >= 300)
                    {
                        p.ZeroEffectEvaluated = true;
                        if (!session.ConfirmedWorkingSkillKeys.Contains(p.SkillKey))
                        {
                            var streak = session.SkillZeroEffectStreak.GetValueOrDefault(p.SkillKey) + 1;
                            session.SkillZeroEffectStreak[p.SkillKey] = streak;
                            if (streak >= 2)
                                session.SkillMaskedUntilUtc[p.SkillKey] = nowUtc.AddSeconds(30);
                        }
                    }
                }

                if (finalPass || elapsedMs >= 450)
                {
                    p.Settled = true;
                    session.UpdateTraceEvidence(p.TraceIndex, p.ZeroEffectEvaluated ? "ZeroEffectBuff" : "SettledBuff");
                }
            }
            else if (p.Kind == CombatDecisionKind.HazardEscape)
            {
                var movedDist = (snap.PlayerGrid - p.PlayerPosBefore).Length();
                if (!p.DisplacedRecorded && movedDist >= 1.5f)
                {
                    p.DisplacedRecorded = true;
                    session.HazardsDodgeDisplaced++;
                }

                var tookDamage = p.PlayerHpBefore > 0 && curHp < p.PlayerHpBefore;
                if (p.Forecast is { } forecast)
                {
                    // A predicted lane never enters world.FindGroundHazards. Its absence is
                    // not proof of a successful dodge, nor is every HP drop attributable to it.
                    bool elapsed = vMs - p.DispatchedAtMs >= forecast.EtaMs + 150;
                    if (!finalPass && !elapsed && !tookDamage) continue;
                    p.Settled = true;
                    session.HazardsDodgeUnconfirmed++;
                    string outcome = tookDamage ? "hp_drop" :
                        elapsed && p.DisplacedRecorded && !WorldModel.IsPointInsideHazard(snap.PlayerGrid, forecast.Trigger, 0.5f) ? "left_path" : "unknown";
                    session.UpdateTraceEvidence(p.TraceIndex, $"ForecastUnconfirmed({outcome},moved={movedDist:F1})");
                    continue;
                }
                var distFromHazard = (snap.PlayerGrid - p.HazardCenter).Length();
                var hazardStillActive = activeHazards.Any(h => h.EntityId == p.HazardId);

                if (p.TriggerHazard is { Shape: not HazardShapeKind.Circle } multiShape)
                {
                    var clearance = WorldModel.ComputeHazardClearance(snap.PlayerGrid, multiShape);
                    var multiStillActive = multiShape.IsFromActorAction
                        ? snap.Entities.Any(e => e.Id == p.HazardId && e.IsAlive
                            && e.Action is { Phase: Poe2Live.ActorActionPhase.Startup or Poe2Live.ActorActionPhase.Active })
                        : hazardStillActive;

                    if (tookDamage && clearance <= 1.5f)
                    {
                        p.Settled = true;
                        session.HazardsDodgeFailedHit++;
                        session.UpdateTraceEvidence(p.TraceIndex, $"DodgeFailedStillHit(shape={multiShape.Shape},moved={movedDist:F1},clear={clearance:F1},hp={p.PlayerHpBefore}->{curHp})");
                        continue;
                    }

                    if (!tookDamage && clearance > 1.0f && (!multiStillActive || movedDist >= 1.5f))
                    {
                        p.Settled = true;
                        session.HazardsDodgedConfirmed++;
                        session.UpdateTraceEvidence(p.TraceIndex, $"DodgeConfirmed(shape={multiShape.Shape},moved={movedDist:F1},clear={clearance:F1})");
                        continue;
                    }

                    if (finalPass || (vMs - p.DispatchedAtMs) >= 1200)
                    {
                        p.Settled = true;
                        if (tookDamage)
                        {
                            session.HazardsDodgeFailedHit++;
                            session.UpdateTraceEvidence(p.TraceIndex, $"DodgeFailedHit(shape={multiShape.Shape},hp={p.PlayerHpBefore}->{curHp})");
                        }
                        else
                        {
                            session.HazardsDodgeUnconfirmed++;
                            session.UpdateTraceEvidence(p.TraceIndex, $"DodgeUnconfirmed(shape={multiShape.Shape},moved={movedDist:F1},clear={clearance:F1})");
                        }
                    }
                    continue;
                }

                if (tookDamage && distFromHazard <= p.HazardRadius + 1.5f)
                {
                    p.Settled = true;
                    session.HazardsDodgeFailedHit++;
                    session.UpdateTraceEvidence(p.TraceIndex, $"DodgeFailedStillHit(moved={movedDist:F1},hp={p.PlayerHpBefore}->{curHp})");
                    continue;
                }

                if (!tookDamage && distFromHazard > p.HazardRadius + 0.5f && (!hazardStillActive || movedDist >= 1.5f))
                {
                    p.Settled = true;
                    session.HazardsDodgedConfirmed++;
                    session.UpdateTraceEvidence(p.TraceIndex, $"DodgeConfirmed(moved={movedDist:F1},dist={distFromHazard:F1}>r={p.HazardRadius:F1})");
                    continue;
                }

                if (finalPass || (vMs - p.DispatchedAtMs) >= 1200)
                {
                    p.Settled = true;
                    if (tookDamage)
                    {
                        session.HazardsDodgeFailedHit++;
                        session.UpdateTraceEvidence(p.TraceIndex, $"DodgeFailedHit(hp={p.PlayerHpBefore}->{curHp})");
                    }
                    else
                    {
                        session.HazardsDodgeUnconfirmed++;
                        session.UpdateTraceEvidence(p.TraceIndex, $"DodgeUnconfirmed(moved={movedDist:F1},dist={distFromHazard:F1})");
                    }
                }
            }
        }

        session.PendingEvidence.RemoveAll(p => p.Settled);
    }

    private delegate CombatTickOutcome FinishTickDelegate(
        bool handled,
        CombatDecisionKind kind,
        CombatEncounterOutcome encOut,
        string key,
        string reason,
        string movInit,
        uint? tId,
        string tName,
        float tDist,
        ActionDispatchResult? disp,
        string hazSt,
        int sleepMs,
        bool moved,
        bool castAcc,
        bool basicFb,
        bool dodged,
        PendingActionEvidence? pendingEv);

    private CombatTickOutcome? TryExecutePluginProposal(
        CombatPluginDecision pDec,
        string pluginName,
        ScriptGameSnapshot snap,
        Poe2Live.EntityDot primary,
        IReadOnlyList<Poe2Live.EntityDot> hostileMonsters,
        CombatRangePolicy rangePolicy,
        CombatStrategyProfile profile,
        IReadOnlyList<VerifiedSkillSlot> evaluatedSkills,
        IReadOnlyDictionary<string, SkillSlotDescriptor>? observedBar,
        bool primaryHasLos,
        bool canRoll,
        float manaPct,
        DateTime now,
        InputArbiter arbiter,
        CombatSessionState session,
        ISimActionIntentSink? intentSink,
        Func<string, bool>? ensureFocused,
        bool dryRun,
        long vMs,
        string hazardState,
        List<CombatCandidateRecord> candidates,
        FinishTickDelegate finish,
        CancellationToken ct)
    {
        var act = pDec.Action.Trim().ToLowerInvariant();
        if (act == "attack" && !string.IsNullOrWhiteSpace(pDec.Key))
        {
            if (!SendInputNative.TryParseKey(pDec.Key, out var pvk, out var pmb))
            {
                candidates.Add(new CombatCandidateRecord("Plugin", CombatDecisionKind.Attack, pDec.Key, "", pDec.Reason, false, "invalid_plugin_key"));
                return null;
            }

            // Explicit target validation: NEVER silently substitute primary if plugin named an invalid/dead/missing targetId!
            Poe2Live.EntityDot target;
            if (pDec.TargetId > 0)
            {
                var found = hostileMonsters.FirstOrDefault(m => m.Id == pDec.TargetId && m.IsAlive && m.IsTargetable);
                if (found.Id == 0)
                {
                    candidates.Add(new CombatCandidateRecord("Plugin", CombatDecisionKind.Attack, pDec.Key, $"id={pDec.TargetId}", pDec.Reason, false, $"invalid_plugin_target:{pDec.TargetId}"));
                    return null;
                }
                target = found;
            }
            else
            {
                target = primary;
            }

            var targetDist = (target.Grid - snap.PlayerGrid).Length();
            var targetHasLos = target.Id == primary.Id ? primaryHasLos : (snap.Terrain is null || AStarPathfinder.HasProjectileLineOfSight(
                snap.Terrain.Walkable, snap.Terrain.Width, snap.Terrain.Height,
                (int)MathF.Round(snap.PlayerGrid.X), (int)MathF.Round(snap.PlayerGrid.Y),
                (int)MathF.Round(target.Grid.X), (int)MathF.Round(target.Grid.Y)));

            if (!targetHasLos)
            {
                candidates.Add(new CombatCandidateRecord("Plugin", CombatDecisionKind.Attack, pDec.Key, ExtractShortName(target.Metadata), pDec.Reason, false, "plugin_target_no_los"));
                return null;
            }

            // SHARED skill-bar, cooldown, mana, range, empty/movement validation with built-in rotation!
            var matchedSlot = evaluatedSkills.FirstOrDefault(s => s.Rule.Key.Equals(pDec.Key, StringComparison.OrdinalIgnoreCase));
            VerifiedSkillSlot validated;
            if (matchedSlot is not null)
            {
                // Re-check range & guards against plugin's chosen target (ignoring bossOrRare/minTargets since plugin intentionally chose it)
                var rule = matchedSlot.Rule;
                if (matchedSlot.State is SkillBindingState.Empty or SkillBindingState.MovementSkill
                    || string.Equals(matchedSlot.Reason, "masked_zero_effect_slot", StringComparison.Ordinal))
                {
                    validated = matchedSlot;
                }
                else if (!CheckMinionCategoryGuards(rule, snap.Minions, out var minionBlockReason))
                {
                    validated = matchedSlot with
                    {
                        State = SkillBindingState.Unknown,
                        Reason = minionBlockReason,
                    };
                }
                else
                {
                    var st = CheckCommonSkillGuards(rule, session, manaPct, hostileMonsters.Count, targetDist, true, now, matchedSlot.EffectiveRange, out var rsn, ignoreTargetFilters: true);
                    validated = matchedSlot with
                    {
                        State = st == SkillBindingState.RecommendedUnverified
                            ? (matchedSlot.ConfirmationState == SkillConfirmationState.Confirmed ? SkillBindingState.Confirmed : SkillBindingState.RecommendedUnverified)
                            : st,
                        Reason = rsn,
                    };
                }
            }
            else
            {
                var syntheticRule = new CombatSkillRule { Name = $"Plugin_{pDec.Key}", Key = pDec.Key, Role = "single", MaxRange = rangePolicy.PreferredMaxRange, HoldMs = pDec.HoldMs > 0 ? pDec.HoldMs : 80 };
                validated = EvaluateSingleSkillRule(syntheticRule, observedBar, session, manaPct, hostileMonsters.Count, targetDist, true, now, snap.Minions);
            }

            if (validated.State is not (SkillBindingState.Confirmed or SkillBindingState.RecommendedUnverified))
            {
                candidates.Add(new CombatCandidateRecord("Plugin", CombatDecisionKind.Attack, pDec.Key, ExtractShortName(target.Metadata), pDec.Reason, false, $"plugin_skill_blocked:{validated.Reason}"));
                return null;
            }

            var (aimGrid, leadSec, _) = validated.IsProjectile
                ? session.Velocity.ComputeLeadAimPoint(snap.PlayerGrid, target.Id, target.Grid, validated.ProjectileSpeed, vMs, snap.Terrain)
                : (target.Grid, 0f, NumVec2.Zero);

            var (sx, sy, onScreen) = ProjectGridToScreen(snap, aimGrid, target.World.Z);
            if (!onScreen) (sx, sy, onScreen) = ProjectGridToScreen(snap, target.Grid, target.World.Z);
            if (!onScreen)
            {
                candidates.Add(new CombatCandidateRecord("Plugin", CombatDecisionKind.Attack, pDec.Key, ExtractShortName(target.Metadata), pDec.Reason, false, "target_off_screen"));
                return null;
            }

            var actId = ++session.ActionSeq;
            var holdMs = pDec.HoldMs > 0 ? pDec.HoldMs : (validated.Rule.HoldMs > 0 ? validated.Rule.HoldMs : 80);
            var delivery = validated.IsProjectile ? SimSkillDelivery.LinearProjectile
                : validated.IsGroundAoE ? SimSkillDelivery.GroundAoE
                : SimSkillDelivery.InstantPoint;
            var intent = new StrictActionIntent(actId, target.Id, $"plugin:{pluginName}", delivery, $"plugin:{pluginName}", pDec.Reason);

            ActionDispatchResult dRes = pmb is { } btn
                ? DispatchClickAtomic(arbiter, InputPriority.Combat, sx, sy, btn, holdMs, intent, intentSink, ensureFocused, dryRun, $"plugin_attack:{pDec.Key}", ct, actId)
                : DispatchAimAndTapAtomic(arbiter, InputPriority.Combat, sx, sy, pvk, holdMs, intent, intentSink, ensureFocused, dryRun, $"plugin_attack:{pDec.Key}", ct, actId);

            candidates.Add(new CombatCandidateRecord("Plugin", CombatDecisionKind.Attack, pDec.Key, ExtractShortName(target.Metadata), $"plugin:{pluginName}:{pDec.Reason}", dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
            if (dRes.Accepted)
            {
                if (target.Action is { Phase: Poe2Live.ActorActionPhase.Recovery })
                    session.WhiffPunishAttacks++;
                session.ConsecutiveLosRepositions = 0;
                session.AttacksSinceLastStrafe++;
                session.SkillLastUsedUtc[pDec.Key] = now;
                var pending = new PendingActionEvidence
                {
                    DecisionActionId = actId,
                    Kind = CombatDecisionKind.Attack,
                    TargetId = target.Id,
                    TargetHpBefore = target.HpCur,
                    PlayerPosBefore = snap.PlayerGrid,
                    PlayerHpBefore = snap.Vitals?.HpCur ?? 0,
                    SkillKey = pDec.Key,
                    SkillRole = validated.Rule.Role,
                    PlayerManaBefore = snap.Vitals?.ManaCur ?? 0,
                    FriendlyProjectileIdsBefore = CaptureFriendlyProjectileIds(snap.Entities),
                    HasAlternativeOffensiveSkill = HasAlternativeEnabledOffensiveSkill(profile, pDec.Key),
                    HadObservedSkillBar = observedBar is not null,
                };
                return finish(true, CombatDecisionKind.Attack, CombatEncounterOutcome.InProgress, pDec.Key,
                    $"plugin_attack:{pDec.Key}({pDec.Reason}) lead={leadSec:F2}s", "none", target.Id, ExtractShortName(target.Metadata),
                    targetDist, dRes, hazardState, 55, false, true, false, false, pending);
            }

            // Rejected dispatch NEVER burns skill cooldown!
            session.SkillRetryAfterUtc[pDec.Key] = now.AddMilliseconds(120);
            return finish(false, CombatDecisionKind.Attack, CombatEncounterOutcome.InProgress, pDec.Key,
                $"plugin_attack_rejected:{dRes.Reason}", "none", target.Id, ExtractShortName(target.Metadata),
                targetDist, dRes, hazardState, 60, false, false, false, false, null);
        }

        if (act is "move" or "kite" or "roll" or "dodge" && (!double.IsNaN(pDec.TargetX) && (pDec.TargetX != 0 || pDec.TargetY != 0)))
        {
            var goal = new NumVec2((float)pDec.TargetX, (float)pDec.TargetY);
            if (snap.Terrain is not null && !snap.Terrain.IsWalkable((int)MathF.Round(goal.X), (int)MathF.Round(goal.Y)))
            {
                candidates.Add(new CombatCandidateRecord("Plugin", CombatDecisionKind.Kite, "", ExtractShortName(primary.Metadata), pDec.Reason, false, "plugin_move_unwalkable"));
                return null;
            }
            if ((act == "roll" || act == "dodge") && !canRoll)
            {
                candidates.Add(new CombatCandidateRecord("Plugin", CombatDecisionKind.Kite, "Space", ExtractShortName(primary.Metadata), pDec.Reason, false, "plugin_roll_on_cooldown"));
                return null;
            }
            if ((act == "roll" || act == "dodge") && rangePolicy.ForbidRollIntoMonsters
                && hostileMonsters.Any(m => (m.Grid - goal).Length() < rangePolicy.MinLandingMonsterClearance))
            {
                candidates.Add(new CombatCandidateRecord("Plugin", CombatDecisionKind.Kite, "Space", ExtractShortName(primary.Metadata), pDec.Reason, false, "plugin_roll_into_monsters_blocked"));
                return null;
            }

            var (sx, sy) = NavigatorService.ComputeSafeScreenPoint(snap, goal.X, goal.Y);
            var actId = ++session.ActionSeq;
            var isRoll = act is "roll" or "dodge";
            var initName = isRoll ? $"plugin_roll:{pluginName}" : $"plugin_move:{pluginName}";
            var intent = new StrictActionIntent(actId, primary.Id, initName, null, initName, pDec.Reason);
            ActionDispatchResult dRes = isRoll
                ? DispatchAimAndTapAtomic(arbiter, InputPriority.Combat, sx, sy, DodgeRollVk, 40, intent, intentSink, ensureFocused, dryRun, initName, ct, actId)
                : DispatchClickAtomic(arbiter, InputPriority.Combat, sx, sy, MouseButton.Left, 125, intent, intentSink, ensureFocused, dryRun, initName, ct, actId);

            candidates.Add(new CombatCandidateRecord("Plugin", CombatDecisionKind.Kite, isRoll ? "Space" : "LMB", ExtractShortName(primary.Metadata), $"plugin:{pluginName}:{pDec.Reason}", dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
            if (dRes.Accepted)
            {
                if (isRoll) session.LastHazardDodgeUtc = now;
                return finish(true, CombatDecisionKind.Kite, CombatEncounterOutcome.InProgress, isRoll ? "Space" : "LMB",
                    $"plugin_{act}({pDec.Reason})", initName, primary.Id, ExtractShortName(primary.Metadata),
                    (primary.Grid - snap.PlayerGrid).Length(), dRes, hazardState, 65, true, false, false, false, null);
            }
        }

        return null;
    }

    private enum BossLookupState { NeverFound, Alive, ConfirmedDead, TemporarilyMissing }

    private const float WolfFogInnerDeadzoneRadius = 5.0f;
    private const float WolfFogPerimeterTargetRadius = 14.5f;
    private const float WolfFogPerimeterMaxSafeRadius = 18.0f;
    private const float WolfFogPerimeterOuterBandRadius = 22.5f;
    private const float WolfFogWeaveAddMaxRange = 34.0f;
    private const double WolfFogOrbitStepIntervalMs = 300.0;
    private const double WolfFogBriefWeaveWindowMs = 300.0;
    private const int WolfFogOrbitClickHoldMs = 110;

    internal readonly record struct WolfFogOrbitPlan(
        NumVec2 TargetGrid,
        bool BlockerOnRing,
        int OrbitSign,
        bool UseRoll,
        string Tag,
        float DistFromCenter);

    private static NumVec2? TryFindActiveWolfFogCenter(ScriptGameSnapshot snap)
    {
        if (snap.Entities is not { Count: > 0 })
            return null;
        for (var i = 0; i < snap.Entities.Count; i++)
        {
            var e = snap.Entities[i];
            if (e.IsAlive
                && !string.IsNullOrEmpty(e.Metadata)
                && e.Metadata.Contains("BaronBossCorruptedWolfFogDaemon", StringComparison.OrdinalIgnoreCase))
            {
                return e.Grid;
            }
        }
        return null;
    }

    internal static List<GroundHazard> TrackAndSynthesizeWolfFogLunges(
        ScriptGameSnapshot snap,
        NumVec2 fogCenter,
        ReadOnlySpan<NumVec2> monsterCoords,
        IReadOnlyList<GroundHazard> existingHazards,
        float hazardMargin,
        CombatSessionState session,
        DateTime now,
        out NumVec2? urgentRollTarget,
        out uint urgentLungeId)
    {
        urgentRollTarget = null;
        urgentLungeId = 0;

        for (var i = 0; i < snap.Entities.Count; i++)
        {
            var e = snap.Entities[i];
            if (string.IsNullOrEmpty(e.Metadata)
                || !e.Metadata.Contains("SleepableServerEffect", StringComparison.OrdinalIgnoreCase))
                continue;
            var distFromCenter = NumVec2.Distance(e.Grid, fogCenter);
            if (distFromCenter < 35f || distFromCenter > 68f)
                continue;
            if (!session.SeenWolfFogLungeIds.Add(e.Id))
                continue;

            var toPlayer = snap.PlayerGrid - e.Grid;
            var dir = toPlayer.LengthSquared() > 1f
                ? NumVec2.Normalize(toPlayer)
                : NumVec2.Normalize(fogCenter - e.Grid);
            session.ActiveWolfFogLunges.Add((e.Id, e.Grid, dir, now));
            session.LastWolfFogLungeSpawnUtc = now;
        }

        for (var i = session.ActiveWolfFogLunges.Count - 1; i >= 0; i--)
        {
            if ((now - session.ActiveWolfFogLunges[i].SpawnUtc).TotalMilliseconds > 650.0)
                session.ActiveWolfFogLunges.RemoveAt(i);
        }

        if (session.ActiveWolfFogLunges.Count == 0)
            return existingHazards as List<GroundHazard> ?? [.. existingHazards];

        var merged = new List<GroundHazard>(existingHazards.Count + session.ActiveWolfFogLunges.Count);
        merged.AddRange(existingHazards);

        for (var i = 0; i < session.ActiveWolfFogLunges.Count; i++)
        {
            var lunge = session.ActiveWolfFogLunges[i];
            if (session.RolledWolfFogLungeIds.Contains(lunge.Id))
                continue;

            var ageMs = (float)(now - lunge.SpawnUtc).TotalMilliseconds;
            var distOrigin = NumVec2.Distance(snap.PlayerGrid, lunge.Origin);
            merged.Add(new GroundHazard(
                EntityId: lunge.Id,
                Metadata: "Metadata/Effects/SleepableServerEffect",
                ShortName: "WolfFogLunge",
                Grid: lunge.Origin,
                Radius: 8.0f,
                ThreatWeight: 4.5f,
                DistanceFromPlayer: distOrigin,
                Shape: HazardShapeKind.Line,
                Direction: lunge.Direction,
                Length: 115f,
                TimeToImpactMs: MathF.Max(80f, 350f - ageMs)));

            if (urgentRollTarget is not null)
                continue;

            var relPlayer = snap.PlayerGrid - lunge.Origin;
            var along = NumVec2.Dot(relPlayer, lunge.Direction);
            var perpDist = MathF.Abs(relPlayer.X * lunge.Direction.Y - relPlayer.Y * lunge.Direction.X);
            if (along < -2f || along > 110f || perpDist > 11.5f)
                continue;

            var perpL = new NumVec2(-lunge.Direction.Y, lunge.Direction.X);
            var perpR = new NumVec2(lunge.Direction.Y, -lunge.Direction.X);
            var toCenter = fogCenter - snap.PlayerGrid;
            var inwardDir = toCenter.LengthSquared() > 1f ? NumVec2.Normalize(toCenter) : NumVec2.Zero;
            var bestScore = float.NegativeInfinity;
            var bestPt = fogCenter;
            ReadOnlySpan<NumVec2> dirs = [
                perpL,
                perpR,
                NumVec2.Normalize(perpL + inwardDir * 0.60f),
                NumVec2.Normalize(perpR + inwardDir * 0.60f),
                NumVec2.Normalize(perpL + inwardDir * 1.00f),
                NumVec2.Normalize(perpR + inwardDir * 1.00f),
            ];
            ReadOnlySpan<float> dists = [14.5f, 12.0f, 17.0f];

            for (var dIdx = 0; dIdx < dirs.Length; dIdx++)
            {
                for (var rIdx = 0; rIdx < dists.Length; rIdx++)
                {
                    var cand = snap.PlayerGrid + dirs[dIdx] * dists[rIdx];
                    var candFogDist = NumVec2.Distance(cand, fogCenter);
                    if (candFogDist > WolfFogPerimeterMaxSafeRadius + 0.5f)
                    {
                        var inward = fogCenter - cand;
                        if (inward.LengthSquared() > 0.01f)
                            cand = fogCenter - NumVec2.Normalize(inward) * (WolfFogPerimeterTargetRadius + 0.5f);
                    }
                    if (snap.Terrain is not null && !snap.Terrain.IsWalkable((int)MathF.Round(cand.X), (int)MathF.Round(cand.Y)))
                        continue;

                    var relCand = cand - lunge.Origin;
                    var candPerp = MathF.Abs(relCand.X * lunge.Direction.Y - relCand.Y * lunge.Direction.X);
                    var minMob = 30f;
                    for (var m = 0; m < monsterCoords.Length; m++)
                    {
                        var md = NumVec2.Distance(cand, monsterCoords[m]);
                        if (md < minMob) minMob = md;
                    }
                    var otherHazCl = ComputeSegmentHazardClearance(snap.PlayerGrid, cand, existingHazards, hazardMargin);
                    var score = candPerp * 12f
                        + MathF.Min(18f, minMob) * 2.0f
                        + (otherHazCl < 2.0f ? -200f : 0f)
                        - MathF.Max(0f, NumVec2.Distance(cand, fogCenter) - WolfFogPerimeterMaxSafeRadius) * 40f;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestPt = cand;
                    }
                }
            }

            urgentRollTarget = bestPt;
            urgentLungeId = lunge.Id;
        }

        return merged;
    }

    internal static bool TryPlanWolfFogPerimeterOrbit(
        ScriptGameSnapshot snap,
        NumVec2 fogCenter,
        List<Poe2Live.EntityDot> hostileMonsters,
        IReadOnlyList<GroundHazard> hazards,
        ReadOnlySpan<NumVec2> monsterCoords,
        float nearestMobDist,
        float hazardMargin,
        CombatSessionState session,
        DateTime now,
        out WolfFogOrbitPlan plan)
    {
        plan = default;
        var distFromCenter = NumVec2.Distance(snap.PlayerGrid, fogCenter);
        var elapsedSinceOrbitMs = (now - session.LastOrbitUtc).TotalMilliseconds;
        var hasActiveLunge = session.ActiveWolfFogLunges.Count > 0;
        var lungeImminent = session.LastWolfFogLungeSpawnUtc != DateTime.MinValue
            && (now - session.LastWolfFogLungeSpawnUtc).TotalMilliseconds is >= 3350.0 and <= 4450.0;
        var hasNearbyAddToWeave = !hasActiveLunge && !lungeImminent && hostileMonsters.Any(m =>
            !(m.Metadata ?? "").Contains("BaronBoss", StringComparison.OrdinalIgnoreCase)
            && (m.Grid - snap.PlayerGrid).Length() <= WolfFogWeaveAddMaxRange);

        if (distFromCenter > WolfFogPerimeterOuterBandRadius)
        {
            var toCenter = fogCenter - snap.PlayerGrid;
            var inwardDir = toCenter.LengthSquared() > 0.01f ? NumVec2.Normalize(toCenter) : new NumVec2(1f, 0f);
            var perpIn = new NumVec2(-inwardDir.Y, inwardDir.X);
            var stepDist = MathF.Min(distFromCenter, 15.0f);
            var bestReturn = snap.PlayerGrid + inwardDir * stepDist;
            var bestReturnScore = float.NegativeInfinity;
            ReadOnlySpan<float> lateralWeights = [0.0f, 0.35f, -0.35f];
            for (var li = 0; li < lateralWeights.Length; li++)
            {
                var dir = NumVec2.Normalize(inwardDir + perpIn * lateralWeights[li]);
                var cand = snap.PlayerGrid + dir * stepDist;
                if (snap.Terrain is not null && !snap.Terrain.IsWalkable((int)MathF.Round(cand.X), (int)MathF.Round(cand.Y)))
                    continue;
                var newFogDist = NumVec2.Distance(cand, fogCenter);
                if (newFogDist >= distFromCenter - 4.0f)
                    continue;
                var minMob = 24f;
                for (var m = 0; m < monsterCoords.Length; m++)
                {
                    var md = NumVec2.Distance(cand, monsterCoords[m]);
                    if (md < minMob) minMob = md;
                }
                var hazCl = ComputeSegmentHazardClearance(snap.PlayerGrid, cand, hazards, hazardMargin);
                var score = (distFromCenter - newFogDist) * 10f
                    + MathF.Min(16f, minMob) * 1.8f
                    + (hazCl < 2.0f ? -260f + hazCl * 18f : 0f)
                    - MathF.Abs(lateralWeights[li]) * 12f;
                if (score > bestReturnScore)
                {
                    bestReturnScore = score;
                    bestReturn = cand;
                }
            }
            if (snap.Terrain is not null && !snap.Terrain.IsWalkable((int)MathF.Round(bestReturn.X), (int)MathF.Round(bestReturn.Y)))
                bestReturn = fogCenter;
            var recentFogStall = session.LastWolfFogMoveOriginGrid is { } prevFogOut
                && (now - session.LastWolfFogMoveUtc).TotalMilliseconds <= 1500.0
                && NumVec2.Distance(snap.PlayerGrid, prevFogOut) < 1.8f;
            var closeMobs14 = 0;
            for (var m = 0; m < monsterCoords.Length; m++)
            {
                if (NumVec2.Distance(snap.PlayerGrid, monsterCoords[m]) <= 14.0f)
                    closeMobs14++;
            }
            var surroundedOutside = nearestMobDist < 10.5f && closeMobs14 >= 2;
            var bodyBlockedOut = recentFogStall
                || (session.LastMoveCommandOriginGrid is { } prevOutOrig
                    && NumVec2.Distance(snap.PlayerGrid, prevOutOrig) < 1.5f)
                || surroundedOutside
                || distFromCenter > 31.0f;
            plan = new WolfFogOrbitPlan(bestReturn, bodyBlockedOut, session.OrbitSign >= 0 ? 1 : -1, UseRoll: bodyBlockedOut, "fog_safe_circle_return", distFromCenter);
            return true;
        }

        var allowCastWindow = hasNearbyAddToWeave
            && session.AttacksSinceLastStrafe == 0
            && nearestMobDist >= 8.5f;
        if (allowCastWindow
            || (!lungeImminent
                && distFromCenter >= WolfFogInnerDeadzoneRadius
                && elapsedSinceOrbitMs < WolfFogOrbitStepIntervalMs
                && nearestMobDist >= 8.5f))
        {
            return false;
        }

        var preferredSign = session.OrbitSign >= 0 ? 1 : -1;
        var fogStalled = (session.LastWolfFogMoveOriginGrid is { } prevFogMove
                && (now - session.LastWolfFogMoveUtc).TotalMilliseconds <= 1500.0
                && NumVec2.Distance(snap.PlayerGrid, prevFogMove) < 1.8f)
            || (session.LastMoveCommandOriginGrid is { } prevMoveOrig
                && NumVec2.Distance(snap.PlayerGrid, prevMoveOrig) < 1.5f);
        if (fogStalled)
            preferredSign = -preferredSign;

        var (targetGrid, blockerOnRing, newOrbitSign) = ResolveSafeRingPerimeterStep(
            snap.PlayerGrid, fogCenter, WolfFogPerimeterTargetRadius, WolfFogPerimeterMaxSafeRadius,
            snap.Terrain, hazards, monsterCoords, preferredSign, hazardMargin);
        var closeRingMobs14 = 0;
        for (var m = 0; m < monsterCoords.Length; m++)
        {
            if (NumVec2.Distance(snap.PlayerGrid, monsterCoords[m]) <= 14.0f)
                closeRingMobs14++;
        }
        var rollOutOfSurround = fogStalled && nearestMobDist < 10.0f && closeRingMobs14 >= 2;
        var shouldYieldToKillBlocker = !rollOutOfSurround
            && (blockerOnRing || fogStalled)
            && hasNearbyAddToWeave
            && session.AttacksSinceLastStrafe == 0;
        if (shouldYieldToKillBlocker)
            return false;

        plan = new WolfFogOrbitPlan(targetGrid, blockerOnRing || rollOutOfSurround, newOrbitSign, UseRoll: rollOutOfSurround, "fog_perimeter_orbit", distFromCenter);
        return true;
    }

    private static float ComputeSegmentHazardClearance(
        NumVec2 start,
        NumVec2 end,
        IReadOnlyList<GroundHazard> hazards,
        float hazardMargin)
    {
        var minClearance = 12f;
        if (hazards.Count == 0)
            return minClearance;
        ReadOnlySpan<float> fracs = [0.35f, 0.65f, 1.0f];
        for (var h = 0; h < hazards.Count; h++)
        {
            var haz = hazards[h];
            for (var fi = 0; fi < fracs.Length; fi++)
            {
                var sample = start + (end - start) * fracs[fi];
                var cl = WorldModel.ComputeHazardClearance(sample, haz) - hazardMargin;
                if (cl < minClearance)
                    minClearance = cl;
            }
        }
        return minClearance;
    }

    internal static (NumVec2 TargetGrid, bool BlockerOnPath, int ChosenOrbitSign) ResolveSafeRingPerimeterStep(
        NumVec2 playerGrid,
        NumVec2 ringCenter,
        float targetRadius,
        float maxSafeRadius,
        Poe2Live.TerrainData? terrain,
        IReadOnlyList<GroundHazard> hazards,
        ReadOnlySpan<NumVec2> monsterCoords,
        int orbitSign,
        float hazardMargin)
    {
        var fromCenter = playerGrid - ringCenter;
        var curDist = fromCenter.Length();
        var baseAngle = curDist > 1f ? MathF.Atan2(fromCenter.Y, fromCenter.X) : 0f;
        var prefSign = orbitSign >= 0 ? 1 : -1;
        var recoveringFromOutside = curDist > maxSafeRadius;

        var bestPoint = recoveringFromOutside
            ? ringCenter + (curDist > 1f ? (fromCenter / curDist) * MathF.Min(targetRadius, maxSafeRadius - 2f) : NumVec2.Zero)
            : ringCenter + new NumVec2(MathF.Cos(baseAngle + prefSign * 0.55f) * targetRadius, MathF.Sin(baseAngle + prefSign * 0.55f) * targetRadius);
        var bestScore = float.NegativeInfinity;
        var bestBlocker = false;
        var bestSign = prefSign;

        ReadOnlySpan<int> signs = [prefSign, -prefSign];
        ReadOnlySpan<float> arcStepsRad = recoveringFromOutside
            ? [0.0f, 0.35f, 0.65f]
            : [0.45f, 0.68f, 0.90f];
        ReadOnlySpan<float> radii = recoveringFromOutside
            ? [MathF.Max(11.5f, targetRadius - 2.0f), targetRadius, MathF.Max(9.5f, targetRadius - 4.5f)]
            : [targetRadius, MathF.Min(maxSafeRadius, targetRadius + 1.8f), MathF.Max(12.0f, targetRadius - 2.2f)];
        var maxStepDist = recoveringFromOutside ? 42f : 22f;

        for (var sIdx = 0; sIdx < signs.Length; sIdx++)
        {
            var sgn = signs[sIdx];
            for (var aIdx = 0; aIdx < arcStepsRad.Length; aIdx++)
            {
                if (sIdx > 0 && arcStepsRad[aIdx] == 0f)
                    continue;
                for (var rIdx = 0; rIdx < radii.Length; rIdx++)
                {
                    var ang = baseAngle + sgn * arcStepsRad[aIdx];
                    var rad = radii[rIdx];
                    var pt = ringCenter + new NumVec2(MathF.Cos(ang) * rad, MathF.Sin(ang) * rad);
                    if (terrain is not null && !terrain.IsWalkable((int)MathF.Round(pt.X), (int)MathF.Round(pt.Y)))
                        continue;

                    var moveVec = pt - playerGrid;
                    var moveDist = moveVec.Length();
                    if (moveDist < 6.5f || moveDist > maxStepDist)
                        continue;

                    var moveDir = moveVec / moveDist;
                    var midPt = (playerGrid + pt) * 0.5f;
                    var minMobDist = 30f;
                    var minPathMobDist = 30f;
                    var blocker = false;
                    for (var m = 0; m < monsterCoords.Length; m++)
                    {
                        var md = NumVec2.Distance(pt, monsterCoords[m]);
                        if (md < minMobDist) minMobDist = md;
                        var pmd = NumVec2.Distance(midPt, monsterCoords[m]);
                        if (pmd < minPathMobDist) minPathMobDist = pmd;
                        var relM = monsterCoords[m] - playerGrid;
                        var mLen = relM.Length();
                        if (mLen <= 10.5f && mLen > 0.1f && NumVec2.Dot(relM / mLen, moveDir) >= 0.45f)
                            blocker = true;
                    }

                    var minHazClearance = ComputeSegmentHazardClearance(playerGrid, pt, hazards, hazardMargin);
                    var midDistFromCenter = NumVec2.Distance(midPt, ringCenter);
                    var centerCutPenalty = !recoveringFromOutside && midDistFromCenter < 10.0f ? (10.0f - midDistFromCenter) * 4.5f : 0f;
                    var outerOvershootPenalty = midDistFromCenter > maxSafeRadius ? (midDistFromCenter - maxSafeRadius) * 24f : 0f;
                    var ringBandBonus = MathF.Abs(rad - targetRadius) <= 1.0f ? 4.0f : 0f;
                    var continuityBonus = sgn == prefSign ? 6.5f : 0f;
                    var hazardTerm = minHazClearance < 2.5f
                        ? -260f + minHazClearance * 18f
                        : MathF.Min(8f, minHazClearance) * 1.5f;
                    var score = MathF.Min(20f, minMobDist) * 2.2f
                        + (minPathMobDist < 6.5f ? (minPathMobDist - 6.5f) * 14f : MathF.Min(10f, minPathMobDist) * 0.9f)
                        + hazardTerm
                        + ringBandBonus
                        + continuityBonus
                        - centerCutPenalty
                        - outerOvershootPenalty;

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestPoint = pt;
                        bestBlocker = blocker;
                        bestSign = sgn;
                    }
                }
            }
        }

        return (bestPoint, bestBlocker, bestSign);
    }

    internal static NumVec2 ResolveWolfFogSafePoint(
        NumVec2 playerGrid,
        NumVec2 desiredTarget,
        NumVec2 fogCenter,
        float maxSafeRadius,
        float orbitRadius,
        Poe2Live.TerrainData? terrain,
        IReadOnlyList<GroundHazard> hazards,
        ReadOnlySpan<NumVec2> monsterCoords,
        int orbitSign,
        float hazardMargin)
    {
        var desiredDistFromFog = NumVec2.Distance(desiredTarget, fogCenter);
        var desiredStepDist = NumVec2.Distance(desiredTarget, playerGrid);
        var desiredSegClearance = ComputeSegmentHazardClearance(playerGrid, desiredTarget, hazards, hazardMargin);
        if (desiredDistFromFog <= maxSafeRadius && desiredStepDist >= 5f && desiredSegClearance >= 2.0f)
            return desiredTarget;

        var fromCenter = playerGrid - fogCenter;
        var baseAngle = fromCenter.LengthSquared() > 1f ? MathF.Atan2(fromCenter.Y, fromCenter.X) : 0f;
        var intentVec = desiredTarget - playerGrid;
        var intentLen = intentVec.Length();
        var intentDir = intentLen > 0.5f ? intentVec / intentLen : NumVec2.Zero;
        var sign = orbitSign >= 0 ? 1f : -1f;

        Span<NumVec2> cands = stackalloc NumVec2[11];
        for (var i = 0; i < 8; i++)
        {
            var ang = baseAngle + sign * ((i + 1) * (MathF.PI * 0.25f));
            cands[i] = fogCenter + new NumVec2(MathF.Cos(ang) * orbitRadius, MathF.Sin(ang) * orbitRadius);
        }
        cands[8] = fogCenter + new NumVec2(MathF.Cos(baseAngle + sign * 1.05f) * (orbitRadius * 0.72f), MathF.Sin(baseAngle + sign * 1.05f) * (orbitRadius * 0.72f));
        cands[9] = fogCenter + new NumVec2(MathF.Cos(baseAngle - sign * 1.05f) * (orbitRadius * 0.72f), MathF.Sin(baseAngle - sign * 1.05f) * (orbitRadius * 0.72f));
        cands[10] = fogCenter;

        var bestPoint = fogCenter;
        var bestScore = float.NegativeInfinity;
        for (var i = 0; i < cands.Length; i++)
        {
            var pt = cands[i];
            if (terrain is not null && !terrain.IsWalkable((int)MathF.Round(pt.X), (int)MathF.Round(pt.Y)))
                continue;
            var moveDist = NumVec2.Distance(pt, playerGrid);
            if (moveDist < 6.5f)
                continue;

            var midPt = (playerGrid + pt) * 0.5f;
            var minMobDist = 30f;
            var minPathMobDist = 30f;
            for (var m = 0; m < monsterCoords.Length; m++)
            {
                var md = NumVec2.Distance(pt, monsterCoords[m]);
                if (md < minMobDist) minMobDist = md;
                var pmd = NumVec2.Distance(midPt, monsterCoords[m]);
                if (pmd < minPathMobDist) minPathMobDist = pmd;
            }

            var minHazClearance = ComputeSegmentHazardClearance(playerGrid, pt, hazards, hazardMargin);
            var hazardTerm = minHazClearance < 2.0f
                ? -260f + minHazClearance * 18f
                : MathF.Min(8f, minHazClearance) * 1.5f;

            var score = MathF.Min(22f, minMobDist) * 2.6f
                + (minPathMobDist < 6.0f ? (minPathMobDist - 6.0f) * 14.0f : MathF.Min(10f, minPathMobDist) * 0.8f)
                + hazardTerm;
            if (intentDir.LengthSquared() > 0.1f)
            {
                var stepDir = (pt - playerGrid) / moveDist;
                score += NumVec2.Dot(stepDir, intentDir) * 6.0f;
            }
            if (i <= 2) score += 2.5f;
            if (moveDist > 26f) score -= (moveDist - 26f) * 0.4f;

            if (score > bestScore)
            {
                bestScore = score;
                bestPoint = pt;
            }
        }
        return bestPoint;
    }

    private static Poe2Live.EntityDot? FindActiveBaronWolfPhaseBoss(ScriptGameSnapshot snap, NumVec2? preferNear)
    {
        Poe2Live.EntityDot? best = null;
        var bestScore = float.PositiveInfinity;
        var anchor = preferNear ?? snap.PlayerGrid;
        for (int i = 0; i < snap.Entities.Count; i++)
        {
            var e = snap.Entities[i];
            if (e.Category != Poe2Live.EntityCategory.Monster || e.IsFriendly || !e.IsAlive)
                continue;
            if (string.IsNullOrEmpty(e.Metadata)
                || !e.Metadata.Contains("BaronBossCorruptedWolfForm", StringComparison.OrdinalIgnoreCase))
                continue;
            var d = NumVec2.Distance(e.Grid, anchor) + (e.IsTargetable ? 0f : 40f);
            if (d < bestScore)
            {
                bestScore = d;
                best = e;
            }
        }
        return best;
    }

    private static (BossLookupState State, Poe2Live.EntityDot? Entity) ResolveBossEntity(
        ScriptGameSnapshot snap, WorldModel world, CombatEngagementSpec spec, CombatSessionState session)
    {
        // Live-verified on Count Geonor (G1_15): Phase 1 BaronBossHumanForm stays Alive & Targetable at ~48% HP
        // frozen on the arena rim after transforming into Phase 2 BaronBossCorruptedWolfForm (11832 HP)!
        // Always hand off to the active Phase 2 Wolf Form as soon as it is alive, and keep tracking any alive clone.
        var activeWolfBoss = FindActiveBaronWolfPhaseBoss(snap, snap.PlayerGrid);

        // Live-verified in G2_5_2 (Blackrib Pit): prioritize the squishy caster BoneCultist_NecromancerBoss (Iktab, 15,921 HP)
        // over MastodonBoss (Ekbab, 21,228 HP) when both are alive and MastodonBoss is not yet in execute range (<=15% HP),
        // because Iktab drives MastodonNecroBossBall / MeteorMarker / StormcallArenaMarker barrage pressure.
        var preferredCasterBoss = FindAliveBonePitsNecromancerPriorityBoss(snap, spec);

        var trackedId = session.TrackedTargetId ?? spec.LockedTargetId;
        if (trackedId is { } tid)
        {
            for (int i = 0; i < snap.Entities.Count; i++)
            {
                var e = snap.Entities[i];
                if (e.Id == tid && e.Category == Poe2Live.EntityCategory.Monster && !e.IsFriendly)
                {
                    if (activeWolfBoss is { } wolfPhase
                        && (e.Metadata ?? "").Contains("BaronBossHumanForm", StringComparison.OrdinalIgnoreCase))
                    {
                        session.TrackedTargetId = wolfPhase.Id;
                        session.TrackedTargetName = ExtractShortName(wolfPhase.Metadata);
                        return (BossLookupState.Alive, wolfPhase);
                    }
                    if (preferredCasterBoss is { } necroPhase
                        && e.IsAlive
                        && (e.Metadata ?? "").Contains("MastodonBoss", StringComparison.OrdinalIgnoreCase)
                        && (e.HpMax <= 0 || e.HpCur > e.HpMax * 0.15f))
                    {
                        session.TrackedTargetId = necroPhase.Id;
                        session.TrackedTargetName = ExtractShortName(necroPhase.Metadata);
                        return (BossLookupState.Alive, necroPhase);
                    }
                    if (!e.IsAlive)
                    {
                        if (activeWolfBoss is { } otherAliveWolf
                            && (e.Metadata ?? "").Contains("BaronBossCorruptedWolfForm", StringComparison.OrdinalIgnoreCase))
                        {
                            session.TrackedTargetId = otherAliveWolf.Id;
                            session.TrackedTargetName = ExtractShortName(otherAliveWolf.Metadata);
                            return (BossLookupState.Alive, otherAliveWolf);
                        }
                        if (session.ConfirmedDeadEnemyIds.Add(tid))
                        {
                            session.ConsecutiveEmptyLifeFlaskUses = 0;
                            session.EmptyLifeFlaskUntilUtc = DateTime.MinValue;
                        }
                        return (BossLookupState.ConfirmedDead, null);
                    }
                    return (BossLookupState.Alive, e);
                }
            }
            if (activeWolfBoss is { } fallbackWolf)
            {
                session.TrackedTargetId = fallbackWolf.Id;
                session.TrackedTargetName = ExtractShortName(fallbackWolf.Metadata);
                return (BossLookupState.Alive, fallbackWolf);
            }
            if (session.ConfirmedDeadEnemyIds.Contains(tid))
                return (BossLookupState.ConfirmedDead, null);
            return (BossLookupState.TemporarilyMissing, null);
        }

        if (activeWolfBoss is { } freshWolf
            && (string.IsNullOrWhiteSpace(spec.TargetPattern)
                || ScriptHostContext.MatchesPattern(freshWolf.Metadata, spec.TargetPattern)
                || ScriptHostContext.MatchesPattern(ExtractShortName(freshWolf.Metadata), spec.TargetPattern)))
        {
            return (BossLookupState.Alive, freshWolf);
        }

        if (preferredCasterBoss is { } freshNecro)
            return (BossLookupState.Alive, freshNecro);

        var bosses = world.FindBosses(spec.SearchRadius, includeDormant: true);
        if (!string.IsNullOrWhiteSpace(spec.TargetPattern))
        {
            var matched = bosses.FirstOrDefault(b =>
                ScriptHostContext.MatchesPattern(b.Metadata, spec.TargetPattern)
                || ScriptHostContext.MatchesPattern(ExtractShortName(b.Metadata), spec.TargetPattern));
            if (matched.Id != 0) return (BossLookupState.Alive, matched);
        }
        else if (bosses.Count > 0)
        {
            return (BossLookupState.Alive, bosses[0]);
        }

        return (BossLookupState.NeverFound, null);
    }

    private static Poe2Live.EntityDot? FindAliveBonePitsNecromancerPriorityBoss(
        ScriptGameSnapshot snap, CombatEngagementSpec spec)
    {
        if (!string.IsNullOrWhiteSpace(spec.TargetPattern)
            && !ScriptHostContext.MatchesPattern("BoneCultist_NecromancerBoss", spec.TargetPattern)
            && !ScriptHostContext.MatchesPattern("Iktab", spec.TargetPattern)
            && !ScriptHostContext.MatchesPattern("Mastodon", spec.TargetPattern))
            return null;

        Poe2Live.EntityDot? necro = null;
        for (int i = 0; i < snap.Entities.Count; i++)
        {
            var e = snap.Entities[i];
            if (e.Category != Poe2Live.EntityCategory.Monster || e.IsFriendly || !e.IsAlive)
                continue;
            // Must be the Unique Boss (Iktab) itself, NEVER its Normal summon BoneCultist_NecromancerBossSoulOrb!
            if (!e.IsBoss && e.Rarity != Poe2Live.Rarity.Unique)
                continue;
            var meta = e.Metadata ?? "";
            if (meta.Contains("SoulOrb", StringComparison.OrdinalIgnoreCase))
                continue;
            if (meta.Contains("BoneCultist_NecromancerBoss", StringComparison.OrdinalIgnoreCase)
                && (e.Grid - snap.PlayerGrid).Length() <= MathF.Max(spec.SearchRadius, 120f))
            {
                necro = e;
                break;
            }
        }
        return necro;
    }

    private static void ObserveEntities(ScriptGameSnapshot snap, long vMs, CombatSessionState session)
    {
        for (int i = 0; i < snap.Entities.Count; i++)
        {
            var e = snap.Entities[i];
            if (e.IsFriendly) continue;
            if (e.Category == Poe2Live.EntityCategory.Monster)
            {
                if (e.IsAlive)
                {
                    session.SeenAliveEnemyIds.Add(e.Id);
                    session.LastSeenEnemyHp[e.Id] = e.HpCur;
                    session.Velocity.ObserveOne(vMs, e.Id, e.Grid);
                }
                else if (session.SeenAliveEnemyIds.Contains(e.Id) || (e.HpMax > 0 && e.HpCur == 0))
                {
                    if (session.ConfirmedDeadEnemyIds.Add(e.Id))
                    {
                        session.ConsecutiveEmptyLifeFlaskUses = 0;
                        session.EmptyLifeFlaskUntilUtc = DateTime.MinValue;
                    }
                    session.LastSeenEnemyHp[e.Id] = 0;
                }
            }
            else if (e.Id != 0 && (WorldModel.TryClassifyGroundHazard(e, out _, out _) || WorldModel.IsDynamicGenericEffect(e)))
            {
                session.Velocity.ObserveOne(vMs, e.Id, e.Grid);
            }
        }
    }

    private static bool IsMatureStaticChilledPool(GroundHazard h)
        => !h.IsFromActorAction
        && h.Shape == HazardShapeKind.Circle
        && h.Velocity.LengthSquared() < 9f
        && h.ThreatWeight <= 1.2f;

    private static float ResolveEffectiveTriggerMargin(GroundHazard h, float margin)
    {
        var isStaticCircle = !h.IsFromActorAction
            && h.Shape == HazardShapeKind.Circle
            && h.Velocity.LengthSquared() < 9f;
        // Mature low-threat chilled/degen ground pools (ThreatWeight <= 1.2): trigger ONLY when standing
        // directly INSIDE the pool (rawClearance <= 0f, getting -30% chilled), never outside its 4.2f radius!
        // Moderate static circles (ThreatWeight <= 2.2): cap margin at 2.0f.
        // FireWake trails keep their calibrated 2.8f cap (4.2 + 2.8 = 7.0f total radius on Draven).
        // High-threat lethal Boss slams / Surges / ChasingDaemons / BossEffects (ThreatWeight >= 3.2) get full margin!
        if (IsMatureStaticChilledPool(h))
            return 0f;
        if (isStaticCircle && h.ThreatWeight <= 2.2f)
            return MathF.Min(margin, 2.0f);
        if (isStaticCircle && !string.IsNullOrEmpty(h.ShortName) && h.ShortName.Contains("FireWake", StringComparison.OrdinalIgnoreCase))
            return MathF.Min(margin, 2.8f);
        // Azarian virtual perimeter border already encodes its exact inner safety offset in WorldModel.cs;
        // adding full +7.5f Boss hazard margin inflated it 21.5 cells into safe floor (66/120 ticks in V34!).
        if (!string.IsNullOrEmpty(h.ShortName) && h.ShortName.Equals("ForsakenSonBurningWallEdge", StringComparison.OrdinalIgnoreCase))
            return 0.5f;
        return margin;
    }

    internal static bool TryPickMostUrgentHazard(
        IReadOnlyList<GroundHazard> hazards,
        NumVec2 playerGrid,
        float margin,
        out GroundHazard best,
        bool allowMatureChilledPools = true)
    {
        best = default;
        var found = false;
        var bestTtc = float.PositiveInfinity;
        var bestClearance = float.PositiveInfinity;
        var bestWeight = float.NegativeInfinity;

        for (int i = 0; i < hazards.Count; i++)
        {
            var h = hazards[i];
            // Mature low-threat static chilled pools (ThreatWeight <= 1.2f) only trigger a calm walk-only
            // step-off when standing directly inside (rawClearance <= 0f) and outside the 900ms cooldown.
            if (!allowMatureChilledPools && IsMatureStaticChilledPool(h))
                continue;
            var clearance = WorldModel.ComputeHazardClearance(playerGrid, h);
            var effMargin = ResolveEffectiveTriggerMargin(h, margin);
            if (clearance > effMargin)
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

    private static List<GroundHazard> FilterCatalogOwnedSynthesizedHazards(
        IReadOnlyList<GroundHazard> synthesized,
        ScriptGameSnapshot snap)
    {
        var result = new List<GroundHazard>(synthesized.Count);
        for (int i = 0; i < synthesized.Count; i++)
        {
            var h = synthesized[i];
            if (!h.IsFromActorAction)
            {
                result.Add(h);
                continue;
            }

            var isVelocityCharge = h.ShortName.StartsWith("BossCharge:", StringComparison.Ordinal);
            if (isVelocityCharge && !snap.IsFocused)
                continue;

            var ownedByCatalog = false;
            var known = BossMoveCatalog.Find(snap.AreaCode, h.Metadata);
            if (known is not null)
            {
                if (isVelocityCharge)
                {
                    if (known.Motion != null)
                    {
                        ownedByCatalog = true;
                    }
                    else
                    {
                        for (int j = 0; j < snap.Entities.Count; j++)
                        {
                            if (snap.Entities[j].Id == h.EntityId && snap.Entities[j].Action != null)
                            {
                                ownedByCatalog = true;
                                break;
                            }
                        }
                    }
                }
                else
                {
                    for (int j = 0; j < snap.Entities.Count; j++)
                    {
                        var e = snap.Entities[j];
                        if (e.Id == h.EntityId && e.Action is { } act && known.FindSkill(act.SkillName) != null)
                        {
                            ownedByCatalog = true;
                            break;
                        }
                    }
                }
            }

            if (!ownedByCatalog)
                result.Add(h);
        }

        return result;
    }

    private static List<NumVec2> ExtractKeepoutPoints(ScriptGameSnapshot snap, float maxDist = 55f)
    {
        var points = new List<NumVec2>();
        if (snap.Entities is not { Count: > 0 } entities)
            return points;

        var maxDistSq = maxDist * maxDist;
        for (int i = 0; i < entities.Count; i++)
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

    internal static bool IsUnwalkableCliffMonster(Poe2Live.TerrainData? terrain, in Poe2Live.EntityDot entity)
    {
        if (terrain is null || entity.Category != Poe2Live.EntityCategory.Monster)
            return false;
        if (!entity.IsAlive || entity.IsFriendly || entity.IsBoss || entity.Rarity == Poe2Live.Rarity.Unique)
            return false;
        if (WorldModel.IsDestructibleWallMonster(entity))
            return false;
        return !terrain.IsWalkable((int)MathF.Round(entity.Grid.X), (int)MathF.Round(entity.Grid.Y));
    }

    internal static List<NumVec2> ExtractCliffTurretKeepoutZones(ScriptGameSnapshot snap, float maxDist = 140f)
    {
        var points = new List<NumVec2>();
        if (snap.Terrain is null || snap.Entities is not { Count: > 0 } entities)
            return points;

        var maxDistSq = maxDist * maxDist;
        const float DedupSq = 16f; // 4 cells: collapse PoE2 shared-HP duplicate IDs per archer
        for (int i = 0; i < entities.Count; i++)
        {
            var e = entities[i];
            var isAzarianCenser = e.Metadata is not null
                && e.Metadata.Contains("ForsakenSonCenser", StringComparison.OrdinalIgnoreCase);
            if (!isAzarianCenser && !IsUnwalkableCliffMonster(snap.Terrain, e))
                continue;
            if (NumVec2.DistanceSquared(e.Grid, snap.PlayerGrid) > maxDistSq)
                continue;

            bool dup = false;
            for (int j = 0; j < points.Count; j++)
            {
                if (NumVec2.DistanceSquared(e.Grid, points[j]) <= DedupSq)
                {
                    dup = true;
                    break;
                }
            }
            if (!dup)
                points.Add(e.Grid);
        }

        return points;
    }

    private static int ResolveCastLockMs(CharacterMemorySnapshot? charMem, VerifiedSkillSlot skill, bool isFlameWallPlacement)
    {
        var isKeyDotOrSummonCast = isFlameWallPlacement
            || MatchesSkillToken(skill, "contagion", "essence_drain", "essence drain");
        if (charMem is not null)
        {
            var compactName = skill.Rule.Name.Replace(" ", "", StringComparison.Ordinal);
            var memSkill = charMem.FindSkillByName(compactName)
                ?? (MatchesSkillToken(skill, "arsonist") ? charMem.FindSkillByName("Arsonist") : null)
                ?? (MatchesSkillToken(skill, "sniper") ? charMem.FindSkillByName("Sniper") : null);
            if (memSkill is { CastTimeMs: > 0 })
            {
                if (isFlameWallPlacement)
                    return Math.Clamp((int)MathF.Round(memSkill.CastTimeMs * 1.04f), 460, 560);
                return isKeyDotOrSummonCast
                    ? Math.Clamp((int)MathF.Round(memSkill.CastTimeMs * 0.94f), 420, 640)
                    : Math.Clamp((int)MathF.Round(memSkill.CastTimeMs * 0.80f), 220, 540);
            }
        }

        if (isFlameWallPlacement)
            return 520;
        if (isKeyDotOrSummonCast)
            return 490;
        if (MatchesSkillToken(skill, "chaos_bolt", "chaos bolt", "arsonist"))
            return 400;
        return 260;
    }

    private static bool HasBossInEntities(IReadOnlyList<Poe2Live.EntityDot>? entities)
    {
        if (entities is not { Count: > 0 })
            return false;

        for (int i = 0; i < entities.Count; i++)
        {
            var e = entities[i];
            if (e.Category == Poe2Live.EntityCategory.Monster
                && !e.IsFriendly
                && (e.IsBoss || e.Rarity == Poe2Live.Rarity.Unique))
                return true;
        }

        return false;
    }

    private static void ObserveBossHpDropUnknownVisuals(
        ScriptGameSnapshot snap,
        CombatSessionState session,
        DateTime now,
        long vMs,
        int playerHpCur,
        Action<string>? log)
    {
        if (session.LastBossFightPlayerHp > 0
            && playerHpCur < session.LastBossFightPlayerHp
            && snap.RecentUnknownVisuals is { Count: > 0 } visuals)
        {
            var hpDrop = session.LastBossFightPlayerHp - playerHpCur;
            for (int i = 0; i < visuals.Count; i++)
            {
                var s = visuals[i];
                var ageMs = (now - s.ObservedAtUtc).TotalMilliseconds;
                if (Math.Abs(ageMs) > 60_000)
                    ageMs = (DateTime.UtcNow - s.ObservedAtUtc).TotalMilliseconds;
                if (ageMs < -100 || ageMs > 550)
                    continue;

                var dist = (s.Grid - snap.PlayerGrid).Length();
                if (dist > 45f)
                    continue;

                if (!session.ShouldLogUnknownVisualTelemetry(s.EntityId, vMs))
                    continue;

                var entry = $"[BOSS-HAZARD-TELEMETRY] hpDrop={hpDrop} area={snap.AreaCode} id={s.EntityId} meta={s.Metadata} scale={s.Scale:F2} grid=({s.Grid.X:F1},{s.Grid.Y:F1}) dist={dist:F1} ageMs={Math.Max(0, ageMs):F0}";
                session.RecordUnknownVisualTelemetry(s.EntityId, vMs, entry);
                log?.Invoke(entry);
            }
        }

        session.LastBossFightPlayerHp = playerHpCur;
    }

    /// <summary>
    /// Classifies a skill slot's aiming strategy into HoverEntityLock (entity soft-lock on 3D torso centroid,
    /// zero ballistic lead), BallisticLead (deflection intercept for projectiles), or GroundAoE.
    /// </summary>
    public static SkillAimMode ResolveSkillAimMode(VerifiedSkillSlot slot)
    {
        if (slot.Rule.AimMode != SkillAimMode.Auto)
            return slot.Rule.AimMode;

        var cat = slot.Rule.SkillCategory ?? "";
        var role = slot.Rule.Role ?? "";
        var name = slot.Rule.Name ?? "";

        if (cat.Equals("Curse", StringComparison.OrdinalIgnoreCase)
            || cat.Equals("MinionCommand", StringComparison.OrdinalIgnoreCase)
            || cat.Equals("Offering", StringComparison.OrdinalIgnoreCase)
            || role.Equals("buff", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Minion Command", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Curse", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Hex", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Mark", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Contagion", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Detonate", StringComparison.OrdinalIgnoreCase))
        {
            return SkillAimMode.HoverEntityLock;
        }

        if (slot.IsGroundAoE)
            return SkillAimMode.GroundAoE;

        if (slot.IsProjectile)
            return SkillAimMode.BallisticLead;

        return SkillAimMode.HoverEntityLock;
    }

    /// <summary>
    /// Computes the 3D world Z projection height for <paramref name="aimMode"/>:
    /// HoverEntityLock aims at 3D torso centroid to hit PoE2's picking box; BallisticLead aims at
    /// mid-low projectile flight height; GroundAoE projects onto the ground plane.
    /// </summary>
    public static float ComputeAimWorldZ(Poe2Live.EntityDot target, SkillAimMode aimMode, float fallbackPlayerWorldZ)
    {
        var baseZ = target.World.Z != 0f ? target.World.Z : fallbackPlayerWorldZ;
        return aimMode switch
        {
            SkillAimMode.HoverEntityLock => baseZ + target.TorsoZOffsetWorld,
            SkillAimMode.BallisticLead => baseZ + MathF.Min(target.TorsoZOffsetWorld * 0.50f, 30f),
            _ => baseZ,
        };
    }

    internal static bool ResolveActiveBlockingModal(ScriptGameSnapshot snap, out string kind, out string name)
    {
        if (snap.ModalOverlay is { IsOpen: true } m)
        {
            // Never treat passive PoE2 HUD buff/debuff/tooltip containers (e.g. bottom_icons_layout) as blocking modals.
            if (!UiOverlayKnowledgeBase.IsExcludedHudElementName(m.PanelName))
            {
                var isIgnoredLearned = string.Equals(m.Kind, "LearnedModal", StringComparison.OrdinalIgnoreCase)
                    && m.LearnedAction == UiOverlayActionKind.Ignore;
                // Never fire blind Esc in combat on unverified UnknownModal HUD strips that lack any safe dismiss button!
                var isUnverifiedUnknownHud = string.Equals(m.Kind, "UnknownModal", StringComparison.OrdinalIgnoreCase)
                    && UiOverlayKnowledgeBase.PickSafestDismissButton(m.DetectedButtons) is null;
                if (!isIgnoredLearned && !isUnverifiedUnknownHud)
                {
                    kind = string.IsNullOrEmpty(m.Kind) ? "Modal" : m.Kind;
                    name = string.IsNullOrEmpty(m.PanelName) ? kind : m.PanelName;
                    return true;
                }
            }
        }
        if (snap.ProgressionUi is { IsPassiveTreeOpen: true })
        {
            kind = "Progression";
            name = "PassiveTree";
            return true;
        }
        if (snap.ProgressionUi is { IsSkillsPanelOpen: true })
        {
            kind = "Progression";
            name = "SkillsPanel";
            return true;
        }
        if (snap.ProgressionUi is { IsGemCutPanelOpen: true })
        {
            kind = "Progression";
            name = "GemCutPanel";
            return true;
        }
        kind = "";
        name = "";
        return false;
    }

    private static bool HasInteractableWithin(ScriptGameSnapshot snap, float maxDist, bool bossEncounterStrictModalOnly = false)
    {
        if (snap.Entities is not { Count: > 0 } entities)
            return false;
        var maxSq = maxDist * maxDist;
        for (var i = 0; i < entities.Count; i++)
        {
            var e = entities[i];
            if (!NavigatorService.IsAccidentalInteractRisk(e))
                continue;
            // Live-verified on Count Geonor (inc_20261227_194312_645): story NPCs/arena elevators
            // (TheCountess, ExecutionerFemaleNPC, BossElevatorTransitionUp) inside boss arenas never
            // trap movement via modal; only allow blind Esc watchdog near true modal-opening fixtures
            // (Checkpoint/Waypoint/Stash/Portal) during active boss encounters!
            if (bossEncounterStrictModalOnly)
            {
                var meta = e.Metadata ?? "";
                var isTrueModalFixture = meta.Contains("Checkpoint", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("Waypoint", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("Stash", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("MultiplexPortal", StringComparison.OrdinalIgnoreCase);
                if (!isTrueModalFixture)
                    continue;
            }
            if (NumVec2.DistanceSquared(e.Grid, snap.PlayerGrid) <= maxSq)
                return true;
        }
        return false;
    }

    private static void TrackMoveCommandForWatchdog(
        CombatSessionState session,
        ScriptGameSnapshot snap,
        DateTime now,
        NumVec2 targetGrid)
    {
        if (snap.Terrain is not null && !snap.Terrain.IsWalkable((int)MathF.Round(targetGrid.X), (int)MathF.Round(targetGrid.Y)))
            return;
        if (!HasInteractableWithin(snap, 26f))
        {
            session.ConsecutiveZeroMoveNearInteractable = 0;
            session.LastMoveCommandOriginGrid = null;
            return;
        }

        if (session.LastMoveCommandOriginGrid is { } prev && NumVec2.Distance(snap.PlayerGrid, prev) < 0.6f)
        {
            session.ConsecutiveZeroMoveNearInteractable++;
        }
        else
        {
            session.LastMoveCommandOriginGrid = snap.PlayerGrid;
            session.ZeroMoveStreakStartUtc = now;
            session.ConsecutiveZeroMoveNearInteractable = 1;
        }
    }

    private static bool ShouldPreemptForUrgentThreat(
        ScriptGameSnapshot fresh,
        WorldModel world,
        CombatSessionState session,
        float hazardMargin,
        int prevHpCur,
        uint ignoreHazardId,
        long pollVMs = 0)
    {
        if (!fresh.InGame || fresh.Vitals is { IsDead: true })
            return true;
        if (ResolveActiveBlockingModal(fresh, out _, out _))
            return true;
        if (prevHpCur > 0 && fresh.Vitals is { } fv && fv.HpCur < prevHpCur - 2)
            return true;

        // V54 (live-verified V53 Att 2 ct[1427]->frame[119] -173HP): update VelocityTracker with fresh entities
        // during hold preemption so newly erupted Flame Fan / BossEffectWave / BossCharge threats preempt in <=16ms!
        if (pollVMs > 0 && fresh.Entities is { Count: > 0 })
            ObserveEntities(fresh, pollVMs, session);

        if (TryFindActiveWolfFogCenter(fresh) is { } fogCenter)
        {
            for (var i = 0; i < fresh.Entities.Count; i++)
            {
                var e = fresh.Entities[i];
                if (session.SeenWolfFogLungeIds.Contains(e.Id))
                    continue;
                if (string.IsNullOrEmpty(e.Metadata)
                    || !e.Metadata.Contains("SleepableServerEffect", StringComparison.OrdinalIgnoreCase))
                    continue;
                var rimDist = NumVec2.Distance(e.Grid, fogCenter);
                if (rimDist >= 35f && rimDist <= 68f)
                    return true;
            }
        }

        var baseHaz = world.FindGroundHazards(48f);
        var synth = WorldModel.SynthesizeActionAndVelocityHazards(
            baseHaz, fresh.Entities, fresh.PlayerGrid, session.Velocity, latencyBudgetMs: 120f);
        if (synth.Count == 0)
            return false;

        for (var i = 0; i < synth.Count; i++)
        {
            var h = synth[i];
            if (ignoreHazardId != 0 && h.EntityId == ignoreHazardId)
                continue;
            if (IsMatureStaticChilledPool(h))
                continue;
            if (!string.IsNullOrEmpty(h.ShortName) && h.ShortName.Equals("ForsakenSonBurningWallEdge", StringComparison.OrdinalIgnoreCase))
                continue;
            var effMargin = ResolveEffectiveTriggerMargin(h, hazardMargin);
            if (WorldModel.ComputeHazardClearance(fresh.PlayerGrid, h) <= effMargin)
                return true;
        }
        return false;
    }

    private static bool IsOfflineSimulator(IScriptRuntime runtime)
        => runtime is StrictCombatSimulator
            or MultiZoneStrictSimulator
            or OfflineSimulatorRuntime
            or SessionReplayRuntime;

    private static bool IsLiveGameRuntime(IScriptRuntime runtime, InputArbiter arbiter)
        => !IsOfflineSimulator(runtime)
            && !(arbiter.Capabilities.Mode == InputExecutionMode.BackgroundMessage
                && arbiter.Capabilities.SupportsBackgroundMouse);

    private static bool SupportsLiveInteractiveHold(IScriptRuntime runtime, InputArbiter arbiter)
        => IsLiveGameRuntime(runtime, arbiter);

    private static void TrackApproachProgress(CombatSessionState session, NumVec2 playerGrid, float targetDist = float.NaN)
    {
        var movedLittle = session.LastApproachOriginGrid is { } prev && NumVec2.Distance(playerGrid, prev) < 1.0f;
        var distWidened = !float.IsNaN(targetDist)
            && float.IsFinite(session.LastApproachTargetDist)
            && targetDist > session.LastApproachTargetDist + 1.5f;
        if (movedLittle || distWidened)
            session.ConsecutiveStalledApproaches++;
        else
            session.ConsecutiveStalledApproaches = 0;
        session.LastApproachOriginGrid = playerGrid;
        if (!float.IsNaN(targetDist))
            session.LastApproachTargetDist = targetDist;
    }

    private static bool IsNearAnyKeepout(NumVec2 pt, IReadOnlyList<NumVec2>? keepoutPoints, float minClearance = 8.5f)
    {
        if (keepoutPoints is not { Count: > 0 })
            return false;
        var minSq = minClearance * minClearance;
        for (int i = 0; i < keepoutPoints.Count; i++)
        {
            if (NumVec2.DistanceSquared(pt, keepoutPoints[i]) < minSq)
                return true;
        }
        return false;
    }

    private static float ResolveMaxUsableOffensiveSkillRange(
        CombatStrategyProfile profile,
        IReadOnlyDictionary<string, SkillSlotDescriptor>? observedBar,
        CombatSessionState session,
        DateTime now)
    {
        float maxSpammableUnmasked = 0f;
        float maxUnmasked = 0f;
        float maxFallback = 0f;
        for (int i = 0; i < profile.Rotation.Count; i++)
        {
            var r = profile.Rotation[i];
            if (!r.Enabled)
                continue;
            if (r.Role.Equals("buff", StringComparison.OrdinalIgnoreCase)
                || r.Role.Equals("movement", StringComparison.OrdinalIgnoreCase)
                || r.DeliveryKind == SkillDeliveryKind.Movement)
                continue;

            var isSpammable = r.CooldownMs <= 1500 || r.Role.Equals("clear", StringComparison.OrdinalIgnoreCase);

            if (r.MaxRange > maxFallback)
                maxFallback = r.MaxRange;

            if (observedBar is not null)
            {
                if (!observedBar.TryGetValue(r.Key, out var slot)
                    || slot.IsEmpty
                    || !slot.Equipped
                    || !string.IsNullOrEmpty(slot.BlockedReason)
                    || slot.DeliveryKind == SkillDeliveryKind.Movement)
                    continue;
                var effRange = slot.Range > 0f ? slot.Range : r.MaxRange;
                if (effRange > maxUnmasked)
                    maxUnmasked = effRange;
                if (isSpammable && effRange > maxSpammableUnmasked)
                    maxSpammableUnmasked = effRange;
            }
            else
            {
                if (session.SkillMaskedUntilUtc.TryGetValue(r.Key, out var maskUntil) && now < maskUntil)
                    continue;
                if (r.MaxRange > maxUnmasked)
                    maxUnmasked = r.MaxRange;
                if (isSpammable && r.MaxRange > maxSpammableUnmasked)
                    maxSpammableUnmasked = r.MaxRange;
            }
        }

        // Prefer spammable primary-attack range when ranged (>= 34 cells) so a long-cooldown command skill
        // (e.g. Skeletal Sniper 54 range, 8s CD) never creates a 44..54 dead-zone where Chaos Bolt (44 range) sits out-of-range!
        if (maxSpammableUnmasked >= 34f)
            return maxSpammableUnmasked;
        if (maxUnmasked > 0f)
            return maxUnmasked;
        return maxFallback > 0f ? maxFallback : 46f;
    }

    private static NumVec2? TryComputeSafeApproachGoal(
        ScriptGameSnapshot snap,
        NumVec2 targetGrid,
        float stopDist,
        float maxStep,
        IReadOnlyList<GroundHazard> hazards,
        float hazardMargin,
        CombatSessionState session,
        IReadOnlyList<NumVec2>? keepoutPoints,
        bool isMinionSummoner,
        float effMinRange,
        IReadOnlyList<Poe2Live.EntityDot> hostileMonsters,
        float nearestMobDist,
        float primaryDist,
        bool allowSoftFallback)
    {
        var goal = ComputeApproachWaypoint(snap, targetGrid, stopDist, maxStep, hazards, hazardMargin, session, keepoutPoints);
        if (!isMinionSummoner)
            return goal;

        var meleeFloor = MathF.Min(effMinRange, 16f);
        bool ViolatesFloor(NumVec2 pt, float floor)
        {
            for (int i = 0; i < hostileMonsters.Count; i++)
            {
                if ((hostileMonsters[i].Grid - pt).Length() < floor)
                    return true;
            }
            return false;
        }

        // Tangential spiral approach for ranged minion summoners: never walk dead-straight radially (0 deg)
        // into a stationary Boss firing frontal waves (V21 f#224 -351HP / V23 f#186-187 -307HP)!
        if (primaryDist > stopDist + 5f && primaryDist <= 85f)
        {
            var playerSp = snap.PlayerGrid;
            var toT = targetGrid - playerSp;
            var tDist = toT.Length();
            if (tDist > 6f)
            {
                var baseDir = toT / tDist;
                var sign = session.OrbitSign >= 0 ? 1f : -1f;
                var stepLen = MathF.Min(maxStep, MathF.Max(8f, tDist - stopDist));
                ReadOnlySpan<float> spiralAngles = [0.62f * sign, -0.62f * sign]; // ~36 deg diagonal inward spiral
                for (int si = 0; si < spiralAngles.Length; si++)
                {
                    var c = MathF.Cos(spiralAngles[si]);
                    var s = MathF.Sin(spiralAngles[si]);
                    var dirSp = new NumVec2(baseDir.X * c - baseDir.Y * s, baseDir.X * s + baseDir.Y * c);
                    var candSp = playerSp + dirSp * stepLen;
                    var gx = (int)MathF.Round(candSp.X);
                    var gy = (int)MathF.Round(candSp.Y);
                    if (snap.Terrain is not null && !snap.Terrain.IsWalkable(gx, gy))
                        continue;
                    if (snap.Terrain is not null && !AStarPathfinder.HasLineOfSight(
                            snap.Terrain.Walkable, snap.Terrain.Width, snap.Terrain.Height,
                            (int)MathF.Round(playerSp.X), (int)MathF.Round(playerSp.Y), gx, gy))
                        continue;
                    if (ViolatesFloor(candSp, meleeFloor))
                        continue;
                    if (ComputeSegmentHazardClearance(playerSp, candSp, hazards, hazardMargin) < 1.5f)
                        continue;
                    return candSp;
                }
            }
        }

        if (!ViolatesFloor(goal, meleeFloor))
            return goal;

        // Straight-line approach stepped near an add (e.g. summoned wolf off to one side of Boss):
        // search flanking approach angles that still reduce distance to target while keeping clearance from adds!
        var player = snap.PlayerGrid;
        var toTarget = targetGrid - player;
        var dist = toTarget.Length();
        if (dist <= 0.5f)
            return null;

        var baseAng = MathF.Atan2(toTarget.Y, toTarget.X);
        var terrain = snap.Terrain;
        var px = (int)MathF.Round(player.X);
        var py = (int)MathF.Round(player.Y);
        var startWalkable = terrain is not null && terrain.IsWalkable(px, py);
        ReadOnlySpan<float> angleOffsets = [0.42f, -0.42f, 0.78f, -0.78f, 1.12f, -1.12f];
        ReadOnlySpan<float> trySteps = [maxStep, MathF.Min(maxStep, 10f)];

        NumVec2? bestStrict = null;
        var bestStrictScore = float.NegativeInfinity;
        NumVec2? bestSoft = null;
        var bestSoftScore = float.NegativeInfinity;
        var softFloor = MathF.Min(9f, MathF.Max(4.5f, nearestMobDist - 0.5f));

        for (int sIdx = 0; sIdx < trySteps.Length; sIdx++)
        {
            var st = trySteps[sIdx];
            if (st < 2.5f) continue;
            for (int aIdx = 0; aIdx < angleOffsets.Length; aIdx++)
            {
                var ang = baseAng + angleOffsets[aIdx];
                var cand = player + new NumVec2(MathF.Cos(ang), MathF.Sin(ang)) * st;
                var newDist = (targetGrid - cand).Length();
                if (newDist >= primaryDist - 1.5f)
                    continue;

                if (terrain is not null)
                {
                    var cx = (int)MathF.Round(cand.X);
                    var cy = (int)MathF.Round(cand.Y);
                    if (!terrain.IsWalkable(cx, cy))
                        continue;
                    if (startWalkable && !AStarPathfinder.HasLineOfSight(terrain.Walkable, terrain.Width, terrain.Height, px, py, cx, cy))
                        continue;
                }
                if (TacticalPositioningEngine.IsInsideAnyHazard(cand, hazards, MathF.Min(hazardMargin, 2.0f)))
                    continue;
                if (IsNearAnyKeepout(cand, keepoutPoints, 8.5f))
                    continue;

                var minMob = float.PositiveInfinity;
                for (int m = 0; m < hostileMonsters.Count; m++)
                {
                    var d = (hostileMonsters[m].Grid - cand).Length();
                    if (d < minMob) minMob = d;
                }
                if (!float.IsFinite(minMob)) minMob = 999f;

                var progress = primaryDist - newDist;
                var score = progress * 12f + MathF.Min(minMob, 24f) * 8f;
                if (minMob >= meleeFloor)
                {
                    if (score > bestStrictScore)
                    {
                        bestStrictScore = score;
                        bestStrict = cand;
                    }
                }
                else if (allowSoftFallback && minMob >= softFloor)
                {
                    if (score > bestSoftScore)
                    {
                        bestSoftScore = score;
                        bestSoft = cand;
                    }
                }
            }
        }

        if (bestStrict.HasValue)
            return bestStrict.Value;
        if (allowSoftFallback && bestSoft.HasValue)
            return bestSoft.Value;
        if (allowSoftFallback && !ViolatesFloor(goal, 4.5f) && (targetGrid - goal).Length() < primaryDist - 1.0f)
            return goal;

        return null;
    }

    private static NumVec2? ComputeEmergencyHazardStep(
        ScriptGameSnapshot snap,
        GroundHazard triggerHazard,
        IReadOnlyList<GroundHazard> hazards,
        NumVec2? bossAnchorGrid,
        IReadOnlyList<NumVec2>? keepoutPoints)
    {
        var player = snap.PlayerGrid;
        var terrain = snap.Terrain;
        var px = (int)MathF.Round(player.X);
        var py = (int)MathF.Round(player.Y);
        var startWalkable = terrain is not null && terrain.IsWalkable(px, py);

        NumVec2? best = null;
        var bestScore = float.NegativeInfinity;
        ReadOnlySpan<float> steps = [9f, 14f, 6f];
        const int slots = 16;
        const float stepAng = 2f * MathF.PI / slots;

        for (int s = 0; s < steps.Length; s++)
        {
            var dist = steps[s];
            for (int i = 0; i < slots; i++)
            {
                var ang = i * stepAng;
                var cand = player + new NumVec2(MathF.Cos(ang), MathF.Sin(ang)) * dist;
                if (terrain is not null)
                {
                    var cx = (int)MathF.Round(cand.X);
                    var cy = (int)MathF.Round(cand.Y);
                    if (!terrain.IsWalkable(cx, cy))
                        continue;
                    if (startWalkable && !AStarPathfinder.HasLineOfSight(terrain.Walkable, terrain.Width, terrain.Height, px, py, cx, cy))
                        continue;
                }
                if (IsNearAnyKeepout(cand, keepoutPoints, 8.5f))
                    continue;

                var minClear = float.PositiveInfinity;
                for (int h = 0; h < hazards.Count; h++)
                {
                    var c = WorldModel.ComputeHazardClearance(cand, hazards[h]);
                    if (c < minClear) minClear = c;
                }
                if (!float.IsFinite(minClear))
                    minClear = WorldModel.ComputeHazardClearance(cand, triggerHazard);

                var score = minClear * 40f;
                if (bossAnchorGrid is { } anchor && NumVec2.Distance(player, anchor) > 46f)
                    score -= (NumVec2.Distance(cand, anchor) - NumVec2.Distance(player, anchor)) * 12f;

                if (score > bestScore)
                {
                    bestScore = score;
                    best = cand;
                }
            }
        }

        return best;
    }

    internal static NumVec2 ComputeApproachWaypoint(
        ScriptGameSnapshot snap,
        NumVec2 targetGrid,
        float stopDist,
        float maxStep,
        IReadOnlyList<GroundHazard> hazards,
        float hazardMargin,
        CombatSessionState session,
        IReadOnlyList<NumVec2>? keepoutPoints = null)
    {
        var player = snap.PlayerGrid;
        var toTarget = targetGrid - player;
        var dist = toTarget.Length();
        if (dist <= 0.5f)
            return player;

        var step = MathF.Min(maxStep, MathF.Max(2f, dist - stopDist));
        var dir = toTarget / dist;
        var directGoal = player + dir * step;
        var terrain = snap.Terrain;

        if (terrain is null)
            return directGoal;

        var px = (int)MathF.Round(player.X);
        var py = (int)MathF.Round(player.Y);
        var gx = (int)MathF.Round(directGoal.X);
        var gy = (int)MathF.Round(directGoal.Y);
        var tx = (int)MathF.Round(targetGrid.X);
        var ty = (int)MathF.Round(targetGrid.Y);

        // Require FULL-target LOS before taking a greedy straight-line step: checking only 16-cell directGoal LOS
        // causes 16-cell local-minimum oscillation whenever a cliff/wall sits 18..40 cells ahead of the player!
        var hasFullTargetLos = AStarPathfinder.HasLineOfSight(terrain.Walkable, terrain.Width, terrain.Height, px, py, tx, ty);
        var directNearKeepout = IsNearAnyKeepout(directGoal, keepoutPoints, 8.5f)
            || IsNearAnyKeepout(player + dir * (step * 0.5f), keepoutPoints, 7.0f);
        var directBlocked = !hasFullTargetLos
            || !terrain.IsWalkable(gx, gy)
            || !AStarPathfinder.HasLineOfSight(terrain.Walkable, terrain.Width, terrain.Height, px, py, gx, gy)
            || TacticalPositioningEngine.IsInsideAnyHazard(directGoal, hazards, MathF.Min(hazardMargin, 2.0f))
            || directNearKeepout;

        var stalled = session.ConsecutiveStalledApproaches >= 1
            && ((session.LastApproachOriginGrid is { } prev && NumVec2.Distance(player, prev) < 1.0f)
                || (float.IsFinite(session.LastApproachTargetDist) && dist > session.LastApproachTargetDist + 1.5f));

        if (!directBlocked && !stalled)
            return directGoal;

        // Route around Clearfell trees/pillars/walls/cliffs using A* all the way until unobstructed LOS to target
        var (startX, startY) = terrain.IsWalkable(px, py)
            ? (px, py)
            : AStarPathfinder.NearestWalkable(terrain.Walkable, terrain.Width, terrain.Height, px, py, maxRadius: 10);
        var (goalX, goalY) = terrain.IsWalkable(tx, ty)
            ? (tx, ty)
            : AStarPathfinder.NearestWalkable(terrain.Walkable, terrain.Width, terrain.Height, tx, ty, maxRadius: 12);

        NumVec2? astarGuideDir = null;
        if (!hasFullTargetLos || !terrain.IsWalkable(gx, gy) || !directNearKeepout)
        {
            var path = AStarPathfinder.FindPath(terrain.Walkable, terrain.Width, terrain.Height, startX, startY, goalX, goalY, maxNodes: 80_000);
            if (path is { Points.Count: >= 2 })
            {
                var pts = path.Value.Points;
                var guideIdx = Math.Min(pts.Count - 1, 16);
                var guideVec = new NumVec2(pts[guideIdx].X, pts[guideIdx].Y) - player;
                if (guideVec.LengthSquared() > 1f)
                    astarGuideDir = NumVec2.Normalize(guideVec);

                if (!stalled || !hasFullTargetLos)
                {
                    NumVec2? bestOpenWp = null;
                    float bestOpenDist = 0f;
                    NumVec2? bestWp = null;
                    float bestWpDist = 0f;
                    NumVec2? fallbackWp = null;
                    for (int i = 1; i < pts.Count; i++)
                    {
                        var wp = new NumVec2(pts[i].X, pts[i].Y);
                        var dFromPlayer = NumVec2.Distance(player, wp);
                        if (dFromPlayer < 3.5f && i < pts.Count - 1)
                            continue;
                        if (TacticalPositioningEngine.IsInsideAnyHazard(wp, hazards, 1.5f))
                            continue;
                        if (!AStarPathfinder.HasLineOfSight(terrain.Walkable, terrain.Width, terrain.Height, startX, startY, pts[i].X, pts[i].Y))
                        {
                            if (bestOpenWp.HasValue || bestWp.HasValue || fallbackWp.HasValue) break;
                            continue;
                        }
                        fallbackWp = wp;
                        if (!IsNearAnyKeepout(wp, keepoutPoints, 8.5f))
                        {
                            bestWp = wp;
                            bestWpDist = dFromPlayer;
                            if (TacticalPositioningEngine.ComputeOpenSpaceScore(terrain, wp) >= 0.45f)
                            {
                                bestOpenWp = wp;
                                bestOpenDist = dFromPlayer;
                            }
                        }
                        if (dFromPlayer >= MathF.Min(step, 14f) && (bestOpenWp.HasValue || bestWp.HasValue))
                            break;
                    }
                    if (bestWp.HasValue && (!bestOpenWp.HasValue || bestWpDist > bestOpenDist + 3.0f))
                        return bestWp.Value;
                    if (bestOpenWp.HasValue)
                        return bestOpenWp.Value;
                    if (fallbackWp.HasValue)
                        return fallbackWp.Value;
                }
            }
        }

        var guideDir = astarGuideDir ?? dir;
        var baseAng = MathF.Atan2(guideDir.Y, guideDir.X);
        ReadOnlySpan<float> forwardOffsets = [0.42f, -0.42f, 0.78f, -0.78f, 1.15f, -1.15f];
        var detourStep = MathF.Min(step, 12f);
        NumVec2? bestDetour = null;
        var bestDetourScore = float.NegativeInfinity;
        var preferredSideSign = (session.ConsecutiveStalledApproaches >= 3 && session.ConsecutiveStalledApproaches % 2 == 1) ? -1f : 1f;

        for (int i = 0; i < forwardOffsets.Length; i++)
        {
            var off = forwardOffsets[i] * preferredSideSign;
            var ang = baseAng + off;
            var candDir = new NumVec2(MathF.Cos(ang), MathF.Sin(ang));
            var cand = player + candDir * detourStep;
            var cx = (int)MathF.Round(cand.X);
            var cy = (int)MathF.Round(cand.Y);
            if (!terrain.IsWalkable(cx, cy))
                continue;
            if (!AStarPathfinder.HasLineOfSight(terrain.Walkable, terrain.Width, terrain.Height, startX, startY, cx, cy))
                continue;
            if (TacticalPositioningEngine.IsInsideAnyHazard(cand, hazards, 1.5f))
                continue;
            if (IsNearAnyKeepout(cand, keepoutPoints, 8.5f))
                continue;

            var candDist = NumVec2.Distance(cand, targetGrid);
            var progress = dist - candDist;
            var openness = TacticalPositioningEngine.ComputeOpenSpaceScore(terrain, cand);
            var opennessWeight = hasFullTargetLos ? 220f : 55f;
            var progressWeight = hasFullTargetLos ? 18f : 45f;
            var alignWeight = hasFullTargetLos ? 80f : 140f;
            var score = openness * opennessWeight + progress * progressWeight + NumVec2.Dot(candDir, guideDir) * alignWeight;
            if (candDist > dist + 1.0f)
                score -= (candDist - dist) * 75f;
            if (score > bestDetourScore)
            {
                bestDetourScore = score;
                bestDetour = cand;
            }
        }
        if (bestDetour.HasValue)
            return bestDetour.Value;

        // Wide fallback only if every forward/lateral angle is walled
        ReadOnlySpan<float> wideOffsets = [1.50f, -1.50f];
        for (int i = 0; i < wideOffsets.Length; i++)
        {
            var ang = baseAng + wideOffsets[i] * preferredSideSign;
            var cand = player + new NumVec2(MathF.Cos(ang), MathF.Sin(ang)) * detourStep;
            var cx = (int)MathF.Round(cand.X);
            var cy = (int)MathF.Round(cand.Y);
            if (!terrain.IsWalkable(cx, cy))
                continue;
            if (!AStarPathfinder.HasLineOfSight(terrain.Walkable, terrain.Width, terrain.Height, startX, startY, cx, cy))
                continue;
            if (TacticalPositioningEngine.IsInsideAnyHazard(cand, hazards, 1.5f))
                continue;
            if (IsNearAnyKeepout(cand, keepoutPoints, 8.5f))
                continue;
            return cand;
        }

        return directGoal;
    }

    private static ActionDispatchResult DispatchPreemptibleMoveClick(
        InputArbiter arbiter, InputPriority priority, int sx, int sy, int holdMs,
        StrictActionIntent? intent, ISimActionIntentSink? intentSink,
        Func<string, bool>? ensureFocused, bool dryRun, string desc, CancellationToken ct, int actionId,
        IScriptRuntime runtime, WorldModel world, CombatSessionState session,
        float hazardMargin, int prevHpCur, uint ignoreHazardId, out bool preempted)
    {
        preempted = false;
        if (!SupportsLiveInteractiveHold(runtime, arbiter))
        {
            return DispatchClickAtomic(arbiter, priority, sx, sy, MouseButton.Left, holdMs,
                intent, intentSink, ensureFocused, dryRun, desc, ct, actionId);
        }

        if (!dryRun && ensureFocused is not null && !ensureFocused(desc))
            return new ActionDispatchResult(false, ActionDispatchOutcome.RejectedNotFocused, "not_focused", actionId);

        var localPreempted = false;
        var res = arbiter.ExecuteDetailed(priority, inp =>
        {
            if (intent is not null) intentSink?.SetPendingIntent(intent);
            var down = false;
            try
            {
                inp.MouseMove(sx, sy);
                if (ct.CanBeCanceled) ct.WaitHandle.WaitOne(10);
                else Thread.Sleep(10);
                ct.ThrowIfCancellationRequested();

                inp.MouseDown(MouseButton.Left);
                down = true;

                // V54: Track true wall-clock elapsed ms instead of subtracting slice from remaining
                // (Windows 15.6ms timer ticks inflated 11x WaitOne(20) into 356ms blind holds on V53 Att 2!).
                var targetHoldMs = Math.Max(20, holdMs);
                var holdStartTs = System.Diagnostics.Stopwatch.GetTimestamp();
                while (true)
                {
                    var elapsedMs = System.Diagnostics.Stopwatch.GetElapsedTime(holdStartTs).TotalMilliseconds;
                    var remainingMs = targetHoldMs - elapsedMs;
                    if (remainingMs <= 0.5)
                        break;
                    var slice = Math.Clamp((int)Math.Ceiling(remainingMs), 1, 14);
                    if (ct.CanBeCanceled) ct.WaitHandle.WaitOne(slice);
                    else Thread.Sleep(slice);
                    ct.ThrowIfCancellationRequested();

                    var postElapsedMs = System.Diagnostics.Stopwatch.GetElapsedTime(holdStartTs).TotalMilliseconds;
                    if (postElapsedMs < targetHoldMs - 1.0)
                    {
                        var fresh = runtime.GetSnapshot();
                        var pollVMs = session.LastTickVMs + Math.Max(1L, (long)Math.Round(postElapsedMs));
                        if (ShouldPreemptForUrgentThreat(fresh, world, session, hazardMargin, prevHpCur, ignoreHazardId, pollVMs))
                        {
                            localPreempted = true;
                            session.PreemptedMovesCount++;
                            break;
                        }
                    }
                }
            }
            finally
            {
                if (down) inp.MouseUp(MouseButton.Left);
                intentSink?.ClearPendingIntent();
            }
        }, ct, actionId);

        preempted = localPreempted;
        return res;
    }

    private static ActionDispatchResult DispatchServoedCastAtomic(
        InputArbiter arbiter, InputPriority priority, int initSx, int initSy,
        MouseButton? mouseBtn, ushort keyVk, int holdMs,
        StrictActionIntent? intent, ISimActionIntentSink? intentSink,
        Func<string, bool>? ensureFocused, bool dryRun, string desc, CancellationToken ct, int actionId,
        bool holdShiftInPlace,
        IScriptRuntime runtime, WorldModel world, CombatSessionState session,
        uint targetEntityId, SkillAimMode aimMode, float projectileSpeed,
        bool lockedToComboAnchor, float hazardMargin, int prevHpCur, long startEpochMs,
        out bool preempted)
    {
        preempted = false;
        if (!SupportsLiveInteractiveHold(runtime, arbiter))
        {
            return mouseBtn is { } mb
                ? DispatchClickAtomic(arbiter, priority, initSx, initSy, mb, holdMs, intent, intentSink, ensureFocused, dryRun, desc, ct, actionId, holdShiftInPlace)
                : DispatchAimAndTapAtomic(arbiter, priority, initSx, initSy, keyVk, holdMs, intent, intentSink, ensureFocused, dryRun, desc, ct, actionId, holdShiftInPlace);
        }

        if (!dryRun && ensureFocused is not null && !ensureFocused(desc))
            return new ActionDispatchResult(false, ActionDispatchOutcome.RejectedNotFocused, "not_focused", actionId);

        var useNativeShift = arbiter.Capabilities.Mode == InputExecutionMode.HybridBackgroundKeys;
        var localPreempted = false;
        var res = arbiter.ExecuteDetailed(priority, inp =>
        {
            if (intent is not null) intentSink?.SetPendingIntent(intent);
            var shiftHeld = false;
            var btnDown = false;
            var keyDown = false;
            var curSx = initSx;
            var curSy = initSy;
            try
            {
                inp.MouseMove(curSx, curSy);
                // Live 60Hz frame settle (~22ms): PoE2 processes cursor position + native 3D hover soft-lock
                // on frame ticks; waiting >1 frame before KeyDown prevents casting toward the prior dodge cursor.
                var settleMs = IsOfflineSimulator(runtime) ? 10 : 22;
                if (ct.CanBeCanceled) ct.WaitHandle.WaitOne(settleMs);
                else Thread.Sleep(settleMs);
                ct.ThrowIfCancellationRequested();

                // Re-project latest Boss/target 3D torso centroid right before skill press so moving targets stay locked
                if (!IsOfflineSimulator(runtime) && !lockedToComboAnchor)
                {
                    var preSnap = runtime.GetSnapshot();
                    if (preSnap.InGame && preSnap.Entities is { Count: > 0 } preEnts)
                    {
                        for (var i = 0; i < preEnts.Count; i++)
                        {
                            var preTarget = preEnts[i];
                            if (preTarget.Id != targetEntityId || !preTarget.IsAlive) continue;
                            var preAgeSec = preSnap.CapturedAtUtc is { } cap
                                ? Math.Clamp((float)(DateTime.UtcNow - cap).TotalSeconds, 0f, 0.10f)
                                : 0f;
                            var preVMs = (long)(DateTime.UtcNow - DateTime.UnixEpoch).TotalMilliseconds - startEpochMs;
                            var preStationary = preTarget.Action is { Phase: Poe2Live.ActorActionPhase.Startup or Poe2Live.ActorActionPhase.Active };
                            var (preAimGrid, _, _) = session.Velocity.ComputeModeAwareAimPoint(
                                aimMode, preSnap.PlayerGrid, preTarget.Id, preTarget.Grid, projectileSpeed, preVMs,
                                preSnap.Terrain, isTargetStationaryAction: preStationary, snapshotAgeSec: preAgeSec);
                            var preAimZ = ComputeAimWorldZ(preTarget, aimMode, preSnap.PlayerWorld.Z);
                            var (nsx, nsy, nOn) = ProjectGridToScreen(preSnap, preAimGrid, preAimZ);
                            if (nOn && (Math.Abs(nsx - curSx) >= 2 || Math.Abs(nsy - curSy) >= 2))
                            {
                                curSx = nsx;
                                curSy = nsy;
                                inp.MouseMove(curSx, curSy);
                            }
                            break;
                        }
                    }
                }

                if (holdShiftInPlace)
                {
                    if (useNativeShift) SendInputNative.KeyDown(ShiftAttackInPlaceVk);
                    else inp.KeyDown(ShiftAttackInPlaceVk);
                    shiftHeld = true;
                }

                if (mouseBtn is { } mb)
                {
                    inp.MouseDown(mb);
                    btnDown = true;
                }
                else
                {
                    inp.KeyDown(keyVk);
                    keyDown = true;
                }

                // Closed-loop visual servoing (~64-83Hz, wall-clock bounded): continuously track target 3D centroid /
                // intercept while skill button/key is held, and preempt early if an urgent hazard/modal appears.
                var targetCastHoldMs = Math.Max(16, holdMs);
                var castStartTs = System.Diagnostics.Stopwatch.GetTimestamp();
                while (true)
                {
                    var elapsedCastMs = System.Diagnostics.Stopwatch.GetElapsedTime(castStartTs).TotalMilliseconds;
                    var remainingCastMs = targetCastHoldMs - elapsedCastMs;
                    if (remainingCastMs <= 0.5)
                        break;
                    var slice = Math.Clamp((int)Math.Ceiling(remainingCastMs), 1, 12);
                    if (ct.CanBeCanceled) ct.WaitHandle.WaitOne(slice);
                    else Thread.Sleep(slice);
                    ct.ThrowIfCancellationRequested();

                    var fresh = runtime.GetSnapshot();
                    var pollVMs = session.LastTickVMs + Math.Max(1L, (long)Math.Round(System.Diagnostics.Stopwatch.GetElapsedTime(castStartTs).TotalMilliseconds));
                    if (ShouldPreemptForUrgentThreat(fresh, world, session, hazardMargin, prevHpCur, 0, pollVMs))
                    {
                        localPreempted = true;
                        break;
                    }

                    if (!lockedToComboAnchor && fresh.InGame && fresh.Entities is { Count: > 0 } ents)
                    {
                        for (var i = 0; i < ents.Count; i++)
                        {
                            var te = ents[i];
                            if (te.Id != targetEntityId || !te.IsAlive) continue;
                            var nowMs = (long)(DateTime.UtcNow - DateTime.UnixEpoch).TotalMilliseconds - startEpochMs;
                            var ageSec = fresh.CapturedAtUtc is { } cap
                                ? Math.Clamp((float)(DateTime.UtcNow - cap).TotalSeconds, 0f, 0.10f)
                                : 0f;
                            var isStatAct = te.Action is
                                { Phase: Poe2Live.ActorActionPhase.Startup or Poe2Live.ActorActionPhase.Active };
                            var (nextGrid, _, _) = session.Velocity.ComputeModeAwareAimPoint(
                                aimMode, fresh.PlayerGrid, te.Id, te.Grid, projectileSpeed, nowMs,
                                fresh.Terrain, isTargetStationaryAction: isStatAct, snapshotAgeSec: ageSec);
                            var nextZ = ComputeAimWorldZ(te, aimMode, fresh.PlayerWorld.Z);
                            var (nsx, nsy, ok) = ProjectGridToScreen(fresh, nextGrid, nextZ);
                            if (ok && (Math.Abs(nsx - curSx) + Math.Abs(nsy - curSy) >= 4))
                            {
                                inp.MouseMove(nsx, nsy);
                                curSx = nsx;
                                curSy = nsy;
                                session.ServoAimAdjustments++;
                            }
                            break;
                        }
                    }
                }
            }
            finally
            {
                if (btnDown && mouseBtn is { } mbRel) inp.MouseUp(mbRel);
                if (keyDown) inp.KeyUp(keyVk);
                if (shiftHeld)
                {
                    if (useNativeShift) SendInputNative.KeyUp(ShiftAttackInPlaceVk);
                    else inp.KeyUp(ShiftAttackInPlaceVk);
                }
                intentSink?.ClearPendingIntent();
            }
        }, ct, actionId);

        preempted = localPreempted;
        return res;
    }

    private static ActionDispatchResult DispatchKeyAtomic(
        InputArbiter arbiter, InputPriority priority, ushort vk, int holdMs,
        StrictActionIntent? intent, ISimActionIntentSink? intentSink,
        Func<string, bool>? ensureFocused, bool dryRun, string desc, CancellationToken ct, int actionId)
    {
        if (!dryRun && ensureFocused is not null && !ensureFocused(desc))
            return new ActionDispatchResult(false, ActionDispatchOutcome.RejectedNotFocused, "not_focused", actionId);

        return arbiter.ExecuteDetailed(priority, inp =>
        {
            if (intent is not null) intentSink?.SetPendingIntent(intent);
            try { inp.Tap(vk, holdMs, ct); }
            finally { intentSink?.ClearPendingIntent(); }
        }, ct, actionId);
    }

    private static ActionDispatchResult DispatchClickAtomic(
        InputArbiter arbiter, InputPriority priority, int sx, int sy, MouseButton btn, int holdMs,
        StrictActionIntent? intent, ISimActionIntentSink? intentSink,
        Func<string, bool>? ensureFocused, bool dryRun, string desc, CancellationToken ct, int actionId,
        bool holdShiftInPlace = false)
    {
        if (!dryRun && ensureFocused is not null && !ensureFocused(desc))
            return new ActionDispatchResult(false, ActionDispatchOutcome.RejectedNotFocused, "not_focused", actionId);

        var useNativeShift = arbiter.Capabilities.Mode == InputExecutionMode.HybridBackgroundKeys;
        return arbiter.ExecuteDetailed(priority, inp =>
        {
            if (intent is not null) intentSink?.SetPendingIntent(intent);
            var shiftHeld = false;
            try
            {
                if (holdShiftInPlace)
                {
                    if (useNativeShift) SendInputNative.KeyDown(ShiftAttackInPlaceVk);
                    else inp.KeyDown(ShiftAttackInPlaceVk);
                    shiftHeld = true;
                }
                inp.MouseClick(sx, sy, btn, holdMs, ct);
            }
            finally
            {
                if (shiftHeld)
                {
                    if (useNativeShift) SendInputNative.KeyUp(ShiftAttackInPlaceVk);
                    else inp.KeyUp(ShiftAttackInPlaceVk);
                }
                intentSink?.ClearPendingIntent();
            }
        }, ct, actionId);
    }

    private static ActionDispatchResult DispatchAimAndTapAtomic(
        InputArbiter arbiter, InputPriority priority, int sx, int sy, ushort vk, int holdMs,
        StrictActionIntent? intent, ISimActionIntentSink? intentSink,
        Func<string, bool>? ensureFocused, bool dryRun, string desc, CancellationToken ct, int actionId,
        bool holdShiftInPlace = false)
    {
        if (!dryRun && ensureFocused is not null && !ensureFocused(desc))
            return new ActionDispatchResult(false, ActionDispatchOutcome.RejectedNotFocused, "not_focused", actionId);

        var useNativeShift = arbiter.Capabilities.Mode == InputExecutionMode.HybridBackgroundKeys;
        var isLiveMouse = arbiter.Capabilities.OccupiesPhysicalMouse;
        return arbiter.ExecuteDetailed(priority, inp =>
        {
            if (intent is not null) intentSink?.SetPendingIntent(intent);
            var shiftHeld = false;
            try
            {
                inp.MouseMove(sx, sy);
                if (isLiveMouse)
                {
                    // Live 60Hz cursor settle (>1.5 game frames): PoE2 polls mouse cursor position on frame ticks.
                    // Without this settle, PostMessage(Space) in HybridBackgroundKeys arrives BEFORE PoE2 reads the
                    // moved cursor, causing Space Dodge Roll to launch straight toward the previous Boss-aim cursor!
                    if (ct.CanBeCanceled) ct.WaitHandle.WaitOne(24);
                    else Thread.Sleep(24);
                    ct.ThrowIfCancellationRequested();
                    inp.MouseMove(sx, sy);
                    if (ct.CanBeCanceled) ct.WaitHandle.WaitOne(6);
                    else Thread.Sleep(6);
                    ct.ThrowIfCancellationRequested();
                }
                if (holdShiftInPlace)
                {
                    if (useNativeShift) SendInputNative.KeyDown(ShiftAttackInPlaceVk);
                    else inp.KeyDown(ShiftAttackInPlaceVk);
                    shiftHeld = true;
                }
                // For live Dodge Roll in Hybrid mode, dispatch Space via native SendInput (same FIFO hardware queue
                // as MouseMove) so Space NEVER overtakes MouseMove via PostMessage!
                if (isLiveMouse && useNativeShift && vk == DodgeRollVk)
                    SendInputNative.Tap(vk, Math.Max(holdMs, 45), ct);
                else
                    inp.Tap(vk, holdMs, ct);
            }
            finally
            {
                if (shiftHeld)
                {
                    if (useNativeShift) SendInputNative.KeyUp(ShiftAttackInPlaceVk);
                    else inp.KeyUp(ShiftAttackInPlaceVk);
                }
                intentSink?.ClearPendingIntent();
            }
        }, ct, actionId);
    }

    private static (int ScreenX, int ScreenY, bool OnScreen) ProjectGridToScreen(ScriptGameSnapshot snap, NumVec2 grid, float worldZ = 0f)
    {
        if (snap.CameraMatrix is { Length: >= 16 } && snap.WindowWidth > 0 && snap.WindowHeight > 0)
        {
            var z = worldZ != 0f ? worldZ : snap.PlayerWorld.Z;
            var proj = Core.Geometry.CameraProjection.WorldToScreen(
                grid.X * Poe2.WorldToGridRatio, grid.Y * Poe2.WorldToGridRatio, z,
                snap.CameraMatrix, snap.WindowX, snap.WindowY, snap.WindowWidth, snap.WindowHeight);
            if (proj.OnScreen)
                return ((int)MathF.Round(proj.ScreenX), (int)MathF.Round(proj.ScreenY), true);
        }
        return (0, 0, false);
    }

    private static void UpdateWorld(WorldModel world, ScriptGameSnapshot snap)
    {
        world.Update(new WorldFrameInput(
            InGame: snap.InGame,
            Area: new AreaIdentity(snap.AreaCode ?? "", snap.AreaHash),
            AreaLevel: snap.AreaLevel,
            PlayerGrid: snap.PlayerGrid,
            Vitals: snap.Vitals,
            Entities: snap.Entities,
            Landmarks: snap.Landmarks,
            Terrain: snap.Terrain,
            NpcDialog: snap.NpcDialog,
            Quests: snap.Quests,
            ResurrectDialog: snap.ResurrectDialog));
    }

    private static Poe2Live.EntityDot PickPriorityTarget(
        IReadOnlyList<Poe2Live.EntityDot> monsters,
        NumVec2 playerGrid,
        bool hasRevivingMinions = false)
    {
        var best = monsters[0];
        var bestScore = double.NegativeInfinity;
        for (int i = 0; i < monsters.Count; i++)
        {
            var m = monsters[i];
            var dist = (m.Grid - playerGrid).Length();
            var score = -dist * 2.0;
            if (m.IsBoss || m.Rarity == Poe2Live.Rarity.Unique) score += hasRevivingMinions ? 140.0 : 28.0;
            else if (m.Rarity == Poe2Live.Rarity.Rare) score += hasRevivingMinions ? 120.0 : 16.0;
            else if (m.Rarity == Poe2Live.Rarity.Magic) score += 6.0;
            if (dist < (hasRevivingMinions ? 9f : 14f)) score += 14.0;
            if (score > bestScore) { bestScore = score; best = m; }
        }
        return best;
    }

    private static bool IsNearTerrainWall(Poe2Live.TerrainData? terrain, NumVec2 point)
    {
        if (terrain is null)
            return false;
        return TacticalPositioningEngine.ComputeOpenSpaceScore(terrain, point) < 0.65f;
    }

    private static string ExtractShortName(string meta)
    {
        if (string.IsNullOrEmpty(meta)) return "";
        var slash = meta.LastIndexOf('/');
        var name = slash >= 0 ? meta[(slash + 1)..] : meta;
        var at = name.IndexOf('@');
        return at >= 0 ? name[..at] : name;
    }
}
