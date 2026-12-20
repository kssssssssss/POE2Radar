using NumVec2 = System.Numerics.Vector2;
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
    int HazardsDodgeUnconfirmed = 0);

internal sealed class PendingActionEvidence
{
    public int TraceIndex { get; init; }
    public int DecisionActionId { get; init; }
    public uint AreaHash { get; init; }
    public CombatDecisionKind Kind { get; init; }
    public uint? TargetId { get; init; }
    public int TargetHpBefore { get; init; }
    public uint HazardId { get; init; }
    public NumVec2 HazardCenter { get; init; }
    public float HazardRadius { get; init; }
    public NumVec2 PlayerPosBefore { get; init; }
    public int PlayerHpBefore { get; init; }
    public long DispatchedAtMs { get; init; }
    public bool DisplacedRecorded { get; set; }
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
    private readonly List<CombatDecisionTrace> _traces = new();
    internal readonly List<PendingActionEvidence> PendingEvidence = new();
    internal readonly List<ActiveComboAnchor> ComboAnchors = new();

    public long SessionId { get; }
    public TargetVelocityTracker Velocity { get; } = new();
    public SmartFlaskManager Flasks { get; }
    public Dictionary<string, DateTime> SkillLastUsedUtc { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, DateTime> SkillRetryAfterUtc { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<uint> SeenAliveEnemyIds { get; } = new();
    public HashSet<uint> ConfirmedDeadEnemyIds { get; } = new();
    public Dictionary<uint, int> LastSeenEnemyHp { get; } = new();

    public uint LastObservedAreaHash { get; set; }
    public string LastObservedOwnerCharacterId { get; set; } = "";
    public DateTime LastHazardDodgeUtc { get; set; } = DateTime.MinValue;
    public DateTime LastKiteUtc { get; set; } = DateTime.MinValue;
    public DateTime LastOrbitUtc { get; set; } = DateTime.MinValue;
    public int OrbitSign { get; set; } = 1;
    public int LosSideSign { get; set; } = 1;
    public int TickSeq { get; set; }
    public int ActionSeq { get; set; }
    public DateTime? TrackedTargetMissingSinceUtc { get; set; }
    public uint? TrackedTargetId { get; set; }
    public string TrackedTargetName { get; set; } = "";
    public CombatStrategyProfile? SessionOverrideProfile { get; set; }
    public CombatConfigSource SessionOverrideSource { get; set; } = CombatConfigSource.DefaultFallback;
    public string SessionPluginOverride { get; set; } = "";
    public bool SessionPluginExplicitlyCleared { get; set; }

    // Separated honest hazard dodge counters (reset per encounter)
    public int HazardsDodgeRequested { get; set; }
    public int HazardsDodgeDispatched { get; set; }
    public int HazardsDodgeDisplaced { get; set; }
    public int HazardsDodgedConfirmed { get; set; }
    public int HazardsDodgeFailedHit { get; set; }
    public int HazardsDodgeUnconfirmed { get; set; }

    public CombatSessionState(long sessionId, IClock clock)
    {
        SessionId = sessionId;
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
                    HazardCenter = PendingEvidence[i].HazardCenter,
                    HazardRadius = PendingEvidence[i].HazardRadius,
                    PlayerPosBefore = PendingEvidence[i].PlayerPosBefore,
                    PlayerHpBefore = PendingEvidence[i].PlayerHpBefore,
                    DispatchedAtMs = PendingEvidence[i].DispatchedAtMs,
                    DisplacedRecorded = PendingEvidence[i].DisplacedRecorded,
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

    public void ResetTransientEncounterState()
    {
        TrackedTargetMissingSinceUtc = null;
        TrackedTargetId = null;
        TrackedTargetName = "";
        PendingEvidence.Clear();
        ComboAnchors.Clear();
        HazardsDodgeRequested = 0;
        HazardsDodgeDispatched = 0;
        HazardsDodgeDisplaced = 0;
        HazardsDodgedConfirmed = 0;
        HazardsDodgeFailedHit = 0;
        HazardsDodgeUnconfirmed = 0;
    }

    public void OnZoneChangedOrDeath(uint newAreaHash)
    {
        LastObservedAreaHash = newAreaHash;
        Velocity.Clear();
        SeenAliveEnemyIds.Clear();
        ConfirmedDeadEnemyIds.Clear();
        LastSeenEnemyHp.Clear();
        TrackedTargetMissingSinceUtc = null;
        TrackedTargetId = null;
        TrackedTargetName = "";
        PendingEvidence.Clear();
        ComboAnchors.Clear();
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
    private const ushort ShiftAttackInPlaceVk = 0xA0; // VK_LSHIFT: forces PoE2 Attack-In-Place for ranged casts
    private const int MissingBossGraceMs = 1200;
    private const int MaxSkillBarAgeMs = 5000;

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

    private static EffectiveSynergyInfo ResolveEffectiveSynergy(
        VerifiedSkillSlot vs,
        bool hasContagionPair,
        bool hasSpearGasPair)
    {
        if (!string.IsNullOrWhiteSpace(vs.Rule.SynergyGroup)
            && !string.Equals(vs.Rule.SynergyRole, "None", StringComparison.OrdinalIgnoreCase))
        {
            var grp = vs.Rule.SynergyGroup;
            var sameTarget = grp.Contains("contagion", StringComparison.OrdinalIgnoreCase)
                || grp.Contains("ed_", StringComparison.OrdinalIgnoreCase);
            var radius = grp.Contains("spear", StringComparison.OrdinalIgnoreCase)
                || grp.Contains("gas", StringComparison.OrdinalIgnoreCase)
                ? 9.5f
                : 11.5f;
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
            }
            session.LastObservedOwnerCharacterId = minInfo.OwnerCharacterId;
        }

        // Settle closed-loop evidence for previously dispatched actions
        var intentSink = runtime as ISimActionIntentSink;
        SettlePendingEvidence(snap, world, session, intentSink, vMs);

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
                    HazardCenter = pending.HazardCenter,
                    HazardRadius = pending.HazardRadius,
                    PlayerPosBefore = pending.PlayerPosBefore,
                    PlayerHpBefore = pending.PlayerHpBefore,
                    DispatchedAtMs = vMs,
                });
            }
            return new CombatTickOutcome(handled, kind, encOutcome, chosenReason, trace, dispatch, sleepMs, moved, castAccepted, usedBasic, dodged);
        }

        if (!snap.InGame || snap.Vitals is { IsDead: true })
        {
            _hub.ClearTransientSafetyState();
            session.OnZoneChangedOrDeath(snap.AreaHash);
            return Finish(false, CombatDecisionKind.None, CombatEncounterOutcome.PlayerDied, "", "not_alive", "none", null, "", 0f, null, "none", 50);
        }

        ObserveEntities(snap, vMs, session);

        var isTown = (snap.AreaCode ?? "").Contains("_town", StringComparison.OrdinalIgnoreCase);
        var hpPct = snap.Vitals?.HpPct ?? 100f;
        var manaPct = snap.Vitals?.ManaPct ?? 100f;
        var esPct = snap.Vitals?.EsPct ?? 0f;
        var playerHpCur = snap.Vitals?.HpCur ?? 0;

        var hostileMonsters = world.FindHostileMonsters(MathF.Max(spec.EngageRadius, 52f));
        var monsterCoords = hostileMonsters.Select(m => m.Grid).ToArray();
        var hasBossNearby = hostileMonsters.Any(m => m.IsBoss || m.Rarity == Poe2Live.Rarity.Unique);
        var nearestMobDist = hostileMonsters.Count > 0 ? hostileMonsters.Min(m => (m.Grid - snap.PlayerGrid).Length()) : 999f;

        var effHazardMargin = spec.OverrideHazardMargin ?? profile.Evasion.BaseHazardMargin;
        var hazards = world.FindGroundHazards(54f).ToList();
        GroundHazard triggerHazard = default;
        var inHazard = spec.DodgeHazards && world.IsStandingInHazard(effHazardMargin, out triggerHazard);

        // Dynamic Boss Charge / Lunge Trajectory Detection:
        // Detects fast bosses (e.g. Bloated Miller Charge, Geonor Pounce, Silverfist Roll) lunging
        // directly at the player even when PoE2 does not spawn a separate static ground circle entity.
        if (spec.DodgeHazards && !inHazard && hostileMonsters.Count > 0)
        {
            for (int i = 0; i < hostileMonsters.Count; i++)
            {
                var b = hostileMonsters[i];
                if (!b.IsBoss && b.Rarity != Poe2Live.Rarity.Unique) continue;
                var toPlayer = snap.PlayerGrid - b.Grid;
                var dist = toPlayer.Length();
                if (dist < 5f || dist > 44f) continue;

                var bVel = session.Velocity.EstimateVelocity(b.Id, vMs);
                var speed = bVel.Length();
                if (speed < 20f) continue;

                var align = NumVec2.Dot(bVel / speed, toPlayer / dist);
                if (align < 0.78f) continue;

                var impactCenter = b.Grid + (bVel / speed) * MathF.Min(dist, 14f);
                var chargeHazard = new GroundHazard(
                    EntityId: b.Id,
                    Grid: impactCenter,
                    Radius: 11f,
                    DistanceFromPlayer: (snap.PlayerGrid - impactCenter).Length(),
                    ThreatWeight: 3.5f,
                    Metadata: b.Metadata,
                    ShortName: $"BossCharge:{ExtractShortName(b.Metadata)}");
                hazards.Add(chargeHazard);
                triggerHazard = chargeHazard;
                inHazard = true;
                break;
            }
        }

        var hazardState = inHazard ? $"in_hazard:{triggerHazard.ShortName}#{triggerHazard.EntityId}" : $"clear({hazards.Count})";

        // ── BUCKET 1: SURVIVAL / SMART FLASK ──
        if (!dryRun && !disableAutoFlask && !isTown)
        {
            if (!string.IsNullOrWhiteSpace(activePlugin))
            {
                var flaskCtx = new { hpPct, manaPct, esPct, isTown, inHazard, monsterCount = hostileMonsters.Count, hasBoss = hasBossNearby, nearestMonsterDist = Math.Round(nearestMobDist, 1) };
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

            var flaskDec = session.Flasks.Evaluate(profile.Flasks, new SmartFlaskTelemetry(
                hpPct, manaPct, esPct, IsDead: false, IsTown: isTown,
                NearbyEnemies: hostileMonsters.Count, BossNearby: hasBossNearby, InHazard: inHazard));
            if (flaskDec.ShouldUse && SendInputNative.TryParseKey(flaskDec.Key, out var fvk, out _))
            {
                var dRes = DispatchKeyAtomic(arbiter, InputPriority.Survival, fvk, 35, null, intentSink, ensureFocused, dryRun, $"smart_flask:{flaskDec.Kind}({flaskDec.Key})", ct, ++session.ActionSeq);
                candidates.Add(new CombatCandidateRecord("Survival", CombatDecisionKind.SmartFlask, flaskDec.Key, "", flaskDec.Reason, dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
                if (dRes.Accepted)
                    return Finish(true, CombatDecisionKind.SmartFlask, CombatEncounterOutcome.InProgress, flaskDec.Key, $"smart_flask:{flaskDec.Kind}({flaskDec.Key})", "none", null, "", 0f, dRes, hazardState, 40);
            }
        }

        // ── BUCKET 2: HAZARD EVASION (per-hazard dedup + closed-loop confirmation!) ──
        var canRoll = session.LastHazardDodgeUtc == DateTime.MinValue
            || (now - session.LastHazardDodgeUtc).TotalMilliseconds >= Math.Max(200, profile.Evasion.DodgeRollCooldownMs);

        if (profile.Evasion.Enabled && inHazard)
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

            var escape = TacticalPositioningEngine.PlanHazardEscape(
                snap.PlayerGrid, snap.Terrain, hazards, triggerHazard, monsterCoords,
                profile.Range, evasionPolicy, canRoll);

            if (escape.Kind == PositioningMoveKind.NoSafeEscape)
            {
                candidates.Add(new CombatCandidateRecord("Hazard", CombatDecisionKind.HazardEscape, "", triggerHazard.ShortName, "no_safe_escape", false, escape.Reason));
            }
            else
            {
                var (hx, hy) = NavigatorService.ComputeSafeScreenPoint(snap, escape.TargetGrid.X, escape.TargetGrid.Y);
                var actionId = ++session.ActionSeq;
                var moveInit = escape.Kind == PositioningMoveKind.RollEscape ? "hazard_roll" : "hazard_walk";
                var intent = new StrictActionIntent(actionId, null, moveInit, null, moveInit, escape.Reason);

                ActionDispatchResult dRes = escape.Kind == PositioningMoveKind.RollEscape
                    ? DispatchAimAndTapAtomic(arbiter, InputPriority.HazardDodge, hx, hy, DodgeRollVk, 40, intent, intentSink, ensureFocused, dryRun, $"dodge_roll:{triggerHazard.ShortName}", ct, actionId)
                    : DispatchClickAtomic(arbiter, InputPriority.HazardDodge, hx, hy, MouseButton.Left, 95, intent, intentSink, ensureFocused, dryRun, $"dodge_walk:{triggerHazard.ShortName}", ct, actionId);

                candidates.Add(new CombatCandidateRecord("Hazard", CombatDecisionKind.HazardEscape, escape.Kind == PositioningMoveKind.RollEscape ? "Space" : "LMB", triggerHazard.ShortName, escape.Reason, dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));

                if (dRes.Accepted)
                {
                    session.HazardsDodgeDispatched++;
                    if (escape.Kind == PositioningMoveKind.RollEscape)
                        session.LastHazardDodgeUtc = now;
                    _hub.MarkCombatHazardHandled(snap.AreaHash, triggerHazard.EntityId, now);
                    var pendingHaz = new PendingActionEvidence
                    {
                        DecisionActionId = actionId,
                        Kind = CombatDecisionKind.HazardEscape,
                        HazardId = triggerHazard.EntityId,
                        HazardCenter = triggerHazard.Grid,
                        HazardRadius = triggerHazard.Radius,
                        PlayerPosBefore = snap.PlayerGrid,
                        PlayerHpBefore = playerHpCur,
                    };
                    return Finish(true, CombatDecisionKind.HazardEscape, CombatEncounterOutcome.InProgress,
                        escape.Kind == PositioningMoveKind.RollEscape ? "Space" : "LMB",
                        escape.Reason, moveInit, null, triggerHazard.ShortName, 0f, dRes, hazardState,
                        sleepMs: 55, moved: true, dodged: true, pending: pendingHaz);
                }
                return Finish(false, CombatDecisionKind.HazardEscape, CombatEncounterOutcome.InProgress, "",
                    $"hazard_dodge_rejected:{dRes.Reason}", "none", null, triggerHazard.ShortName, 0f, dRes, hazardState, sleepMs: 60);
            }
        }

        // ── BUCKET 3: TARGET RESOLUTION & HONEST MISSING/DEATH DETECTION ──
        Poe2Live.EntityDot? bossEntity = null;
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
                    candidates.Add(new CombatCandidateRecord("Perception", CombatDecisionKind.WaitMissing, "", session.TrackedTargetName, $"boss_temp_missing({missingMs:F0}ms)", true));
                    return Finish(true, CombatDecisionKind.WaitMissing, CombatEncounterOutcome.InProgress, "",
                        $"boss_temp_missing_wait({missingMs:F0}ms)", "none", session.TrackedTargetId, session.TrackedTargetName, 0f, null, hazardState, 65);
                }
                return Finish(false, CombatDecisionKind.None, CombatEncounterOutcome.TemporarilyMissing, "",
                    "boss_missing_unconfirmed", "none", session.TrackedTargetId, session.TrackedTargetName, 0f, null, hazardState, 20);
            }
            if (bossLookup.State == BossLookupState.NeverFound)
            {
                return Finish(false, CombatDecisionKind.None, CombatEncounterOutcome.OutOfRange, "",
                    "boss_not_found", "none", null, "", 0f, null, hazardState, 20);
            }

            session.TrackedTargetMissingSinceUtc = null;
            if (bossLookup.Entity is not { } foundBoss)
                return Finish(false, CombatDecisionKind.None, CombatEncounterOutcome.OutOfRange, "", "boss_not_found", "none", null, "", 0f, null, hazardState, 20);
            bossEntity = foundBoss;
            session.TrackedTargetId = foundBoss.Id;
            session.TrackedTargetName = ExtractShortName(foundBoss.Metadata);
            bossStrat = BossStrategyRegistry.Match(foundBoss.Metadata, snap.AreaCode);
        }

        Poe2Live.EntityDot? primaryOpt = null;
        if (bossEntity is { } be)
        {
            primaryOpt = be;
            if (bossStrat is { PrioritizeAdds: true })
            {
                var closeAdd = hostileMonsters
                    .Where(m => m.Id != be.Id && (m.Grid - snap.PlayerGrid).Length() <= 22f && m.IsTargetable)
                    .OrderBy(m => (m.Grid - snap.PlayerGrid).Length())
                    .FirstOrDefault();
                if (closeAdd.Id != 0)
                    primaryOpt = closeAdd;
            }
        }
        else if (hostileMonsters.Count > 0)
        {
            primaryOpt = PickPriorityTarget(hostileMonsters, snap.PlayerGrid);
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
        var primaryDist = (primary.Grid - snap.PlayerGrid).Length();
        var primaryName = ExtractShortName(primary.Metadata);
        var effMinRange = spec.OverrideMinRange ?? MathF.Max(profile.Range.PreferredMinRange, isRangedArchetype ? (bossStrat?.PreferredMinRange ?? 0f) : 0f);
        if (isMinionSummoner && !spec.OverrideMinRange.HasValue)
            effMinRange = MathF.Max(effMinRange, 26f);
        var maxUsableSkillRange = profile.Rotation
            .Where(r => r.Enabled && r.MaxRange > 0f && !r.Role.Equals("buff", StringComparison.OrdinalIgnoreCase))
            .Select(r => r.MaxRange)
            .DefaultIfEmpty(46f)
            .Max();
        var profileMax = profile.Range.PreferredMaxRange > 0 ? profile.Range.PreferredMaxRange : 46f;
        var bossMax = bossStrat?.PreferredMaxRange ?? 48f;
        var effMaxRange = spec.OverrideMaxRange
            ?? MathF.Min(maxUsableSkillRange, isRangedArchetype ? MathF.Max(profileMax, bossMax) : MathF.Min(profileMax, bossMax));
        if (isMinionSummoner && !spec.OverrideMaxRange.HasValue)
            effMaxRange = MathF.Min(maxUsableSkillRange, MathF.Max(effMaxRange, effMinRange + 14f));
        var effKiteHp = spec.OverrideKiteHpPct ?? MathF.Max(profile.Range.KiteHpPct, bossStrat?.KiteHpPct ?? 0f);

        var effRangePolicy = new CombatRangePolicy
        {
            EngageRadius = profile.Range.EngageRadius,
            PreferredMinRange = effMinRange,
            PreferredMaxRange = effMaxRange,
            IdealBandMin = MathF.Max(effMinRange, profile.Range.IdealBandMin),
            IdealBandMax = MathF.Min(effMaxRange, profile.Range.IdealBandMax),
            KiteHpPct = effKiteHp,
            KiteCooldownMs = profile.Range.KiteCooldownMs,
            ForbidRollIntoMonsters = isMinionSummoner || profile.Range.ForbidRollIntoMonsters,
            MinLandingMonsterClearance = isMinionSummoner ? MathF.Max(12f, profile.Range.MinLandingMonsterClearance) : profile.Range.MinLandingMonsterClearance,
            MaxAcceptableLandingEnemies = isMinionSummoner ? 0 : profile.Range.MaxAcceptableLandingEnemies,
        };

        var kitePlan = TacticalPositioningEngine.PlanRangedKite(
            snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
            effRangePolicy, profile.Evasion,
            emergencyLowHp: hpPct < effKiteHp,
            canDodgeRoll: canRoll);

        var isBossOrRare = primary.IsBoss || primary.Rarity is Poe2Live.Rarity.Rare or Poe2Live.Rarity.Unique;
        var hasLos = snap.Terrain is null || AStarPathfinder.HasLineOfSight(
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
                var step = MathF.Min(16f, primaryDist - wakeStopDist);
                var dir = NumVec2.Normalize(primary.Grid - snap.PlayerGrid);
                var goal = snap.PlayerGrid + dir * step;
                var (wx, wy) = NavigatorService.ComputeSafeScreenPoint(snap, goal.X, goal.Y);
                var actId = ++session.ActionSeq;
                var dRes = DispatchClickAtomic(arbiter, InputPriority.Combat, wx, wy, MouseButton.Left, 150,
                    new StrictActionIntent(actId, primary.Id, "wake_dormant_boss", null, "wake_dormant_boss"),
                    intentSink, ensureFocused, dryRun, "wake_dormant_boss", ct, actId);
                candidates.Add(new CombatCandidateRecord("Phase", CombatDecisionKind.Approach, "LMB", primaryName, $"wake_dormant({primaryDist:F1}->22)", dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
                if (dRes.Accepted)
                    return Finish(true, CombatDecisionKind.Approach, CombatEncounterOutcome.InProgress, "LMB",
                        $"wake_dormant_boss({primaryDist:F1})", "wake_dormant_boss", primary.Id, primaryName, primaryDist, dRes, hazardState, 80, moved: true);
            }
            if (bossStrat is { OrbitStrafe: true } && (now - session.LastOrbitUtc).TotalMilliseconds >= bossStrat.OrbitIntervalMs)
            {
                var orb = TacticalPositioningEngine.PlanSafeOrbitStrafe(
                    snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                    session.OrbitSign, effRangePolicy, profile.Evasion);
                session.OrbitSign = -session.OrbitSign;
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

        // ── BUCKET 6: SPACING / KITING ──
        var criticallyCloseRanged = isRangedArchetype && spec.IsBossEncounter && primaryDist < effMinRange * 0.72f;
        var effKiteCooldownMs = criticallyCloseRanged
            ? Math.Min(380, Math.Max(260, effRangePolicy.KiteCooldownMs))
            : Math.Max(400, effRangePolicy.KiteCooldownMs);
        var kiteWalkHoldMs = criticallyCloseRanged ? 240 : (isMinionSummoner ? 185 : 130);
        if ((primaryDist < effMinRange || hpPct < effKiteHp)
            && kitePlan.Kind is PositioningMoveKind.WalkKite or PositioningMoveKind.RollEscape
            && (now - session.LastKiteUtc).TotalMilliseconds >= effKiteCooldownMs)
        {
            var (kx, ky) = NavigatorService.ComputeSafeScreenPoint(snap, kitePlan.TargetGrid.X, kitePlan.TargetGrid.Y);
            var actId = ++session.ActionSeq;
            var initName = kitePlan.Kind == PositioningMoveKind.RollEscape ? "kite_roll" : "kite_walk";
            var intent = new StrictActionIntent(actId, primary.Id, initName, null, initName, kitePlan.Reason);
            ActionDispatchResult dRes = kitePlan.Kind == PositioningMoveKind.RollEscape
                ? DispatchAimAndTapAtomic(arbiter, InputPriority.Combat, kx, ky, DodgeRollVk, 40, intent, intentSink, ensureFocused, dryRun, "kite_roll", ct, actId)
                : DispatchClickAtomic(arbiter, InputPriority.Combat, kx, ky, MouseButton.Left, kiteWalkHoldMs, intent, intentSink, ensureFocused, dryRun, "kite_walk", ct, actId);

            candidates.Add(new CombatCandidateRecord("Positioning", CombatDecisionKind.Kite, kitePlan.Kind == PositioningMoveKind.RollEscape ? "Space" : "LMB", primaryName, kitePlan.Reason, dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
            if (dRes.Accepted)
            {
                session.LastKiteUtc = now;
                if (kitePlan.Kind == PositioningMoveKind.RollEscape) session.LastHazardDodgeUtc = now;
                return Finish(true, CombatDecisionKind.Kite, CombatEncounterOutcome.InProgress,
                    kitePlan.Kind == PositioningMoveKind.RollEscape ? "Space" : "LMB",
                    kitePlan.Reason, initName, primary.Id, primaryName, primaryDist, dRes, hazardState, 75, moved: true);
            }
        }

        // ── BUCKET 7: LINE-OF-SIGHT UNBLOCK & RANGE APPROACH ──
        if (!hasLos)
        {
            var losPlan = TacticalPositioningEngine.PlanLosReposition(
                snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                effRangePolicy, profile.Evasion, session.LosSideSign);
            if (losPlan.Kind == PositioningMoveKind.WalkKite)
            {
                var (lx, ly) = NavigatorService.ComputeSafeScreenPoint(snap, losPlan.TargetGrid.X, losPlan.TargetGrid.Y);
                var actId = ++session.ActionSeq;
                var dRes = DispatchClickAtomic(arbiter, InputPriority.Combat, lx, ly, MouseButton.Left, 190,
                    new StrictActionIntent(actId, primary.Id, "los_reposition", null, "los_reposition", losPlan.Reason),
                    intentSink, ensureFocused, dryRun, "los_reposition", ct, actId);
                candidates.Add(new CombatCandidateRecord("Positioning", CombatDecisionKind.RepositionForLos, "LMB", primaryName, losPlan.Reason, dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
                if (dRes.Accepted)
                    return Finish(true, CombatDecisionKind.RepositionForLos, CombatEncounterOutcome.InProgress, "LMB",
                        losPlan.Reason, "los_reposition", primary.Id, primaryName, primaryDist, dRes, hazardState, 75, moved: true);
            }
            else
            {
                session.LosSideSign = -session.LosSideSign;
                candidates.Add(new CombatCandidateRecord("Positioning", CombatDecisionKind.RepositionForLos, "", primaryName, "no_los_reposition", false, losPlan.Reason));
                return Finish(false, CombatDecisionKind.RepositionForLos, CombatEncounterOutcome.InProgress, "",
                    "los_blocked_no_reposition", "none", primary.Id, primaryName, primaryDist, null, hazardState, 80);
            }
        }

        var minionsActivelyEngaging = snap.Minions is { OwnerVerified: true, MinionsActivelyAttacking: true }
            && !string.Equals(snap.Minions.ObservationState, "Unknown", StringComparison.OrdinalIgnoreCase)
            && (snap.Minions.ActivePersistentCount + snap.Minions.ActiveTemporaryCount) > 0;

        if (primaryDist > effMaxRange
            && !(isMinionSummoner && minionsActivelyEngaging && primaryDist <= MathF.Max(effMaxRange + 6f, 52f)))
        {
            if (!spec.AllowChase)
            {
                candidates.Add(new CombatCandidateRecord("Positioning", CombatDecisionKind.Approach, "", primaryName, "chase_disabled", false, "out_of_range"));
                return Finish(false, CombatDecisionKind.None, CombatEncounterOutcome.OutOfRange, "",
                    "target_out_of_range_no_chase", "none", primary.Id, primaryName, primaryDist, null, hazardState, 60);
            }

            var stopDist = isRangedArchetype
                ? MathF.Max(effMinRange + 4f, effMaxRange * 0.86f)
                : MathF.Max(effMinRange, effMaxRange * 0.78f);
            var step = MathF.Min(16f, primaryDist - stopDist);
            if (step > 1.5f)
            {
                var dir = NumVec2.Normalize(primary.Grid - snap.PlayerGrid);
                var goal = snap.PlayerGrid + dir * step;
                var approachEntersMelee = isMinionSummoner
                    && hostileMonsters.Any(m => (m.Grid - goal).Length() < MathF.Min(effMinRange, 16f));
                if (!approachEntersMelee)
                {
                    var (ax, ay) = NavigatorService.ComputeSafeScreenPoint(snap, goal.X, goal.Y);
                    var actId = ++session.ActionSeq;
                    var dRes = DispatchClickAtomic(arbiter, InputPriority.Combat, ax, ay, MouseButton.Left, 150,
                        new StrictActionIntent(actId, primary.Id, "approach_to_range", null, "approach_to_range"),
                        intentSink, ensureFocused, dryRun, "approach_to_range", ct, actId);
                    candidates.Add(new CombatCandidateRecord("Positioning", CombatDecisionKind.Approach, "LMB", primaryName, $"approach({primaryDist:F1}->{stopDist:F1})", dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
                    if (dRes.Accepted)
                        return Finish(true, CombatDecisionKind.Approach, CombatEncounterOutcome.InProgress, "LMB",
                            $"approach_to_range({primaryDist:F1})", "approach_to_range", primary.Id, primaryName, primaryDist, dRes, hazardState, 75, moved: true);
                }
            }
        }

        // ── BUCKET 8: PERIODIC SAFE BOSS ORBIT STRAFE ──
        var effOrbitIntervalMs = isRangedArchetype
            ? Math.Max(bossStrat?.OrbitIntervalMs ?? 3200, 3200)
            : (bossStrat?.OrbitIntervalMs ?? 1800);
        if (bossStrat is { OrbitStrafe: true }
            && session.TickSeq > 1
            && (!isRangedArchetype || primaryDist >= effMinRange + 2f)
            && (now - session.LastOrbitUtc).TotalMilliseconds >= effOrbitIntervalMs)
        {
            var orb = TacticalPositioningEngine.PlanSafeOrbitStrafe(
                snap.PlayerGrid, snap.Terrain, hazards, monsterCoords, primary.Grid,
                session.OrbitSign, effRangePolicy, profile.Evasion);
            session.OrbitSign = -session.OrbitSign;
            if (orb.Kind == PositioningMoveKind.OrbitStrafe)
            {
                var (ox, oy) = NavigatorService.ComputeSafeScreenPoint(snap, orb.TargetGrid.X, orb.TargetGrid.Y);
                var actId = ++session.ActionSeq;
                var dRes = DispatchClickAtomic(arbiter, InputPriority.Combat, ox, oy, MouseButton.Left, 95,
                    new StrictActionIntent(actId, primary.Id, "boss_orbit", null, "boss_orbit", orb.Reason),
                    intentSink, ensureFocused, dryRun, "boss_orbit", ct, actId);
                candidates.Add(new CombatCandidateRecord("Positioning", CombatDecisionKind.OrbitStrafe, "LMB", primaryName, orb.Reason, dRes.Accepted, dRes.Accepted ? "" : dRes.Reason));
                if (dRes.Accepted)
                {
                    session.LastOrbitUtc = now;
                    return Finish(true, CombatDecisionKind.OrbitStrafe, CombatEncounterOutcome.InProgress, "LMB",
                        orb.Reason, "boss_orbit", primary.Id, primaryName, primaryDist, dRes, hazardState, 50, moved: true);
                }
            }
        }

        // ── BUCKET 9: VERIFIED SKILL SELECTION (SYNERGY-AWARE) & ATOMIC LEAD-AIM CAST ──
        VerifiedSkillSlot? chosenSkill = null;
        EffectiveSynergyInfo chosenSynergy = default;
        ActiveComboAnchor? chosenOverlapAnchor = null;
        string? firstBlockReason = null;
        string synergyTag = "";

        var hasContagionPair = evaluatedSkills.Any(s => MatchesSkillToken(s, "contagion"))
            && evaluatedSkills.Any(s => MatchesSkillToken(s, "essence_drain", "essence drain"));
        var hasSpearGasPair = evaluatedSkills.Any(s => MatchesSkillToken(s, "explosive_spear", "explosive spear"))
            && evaluatedSkills.Any(s => MatchesSkillToken(s, "gas_arrow", "gas arrow")
                || (string.Equals(s.Rule.SkillCategory, "MinionCommand", StringComparison.OrdinalIgnoreCase) && MatchesSkillToken(s, "sniper", "gas")));

        var usableSkills = evaluatedSkills
            .Where(s => s.State is SkillBindingState.Confirmed or SkillBindingState.RecommendedUnverified)
            .OrderByDescending(s => s.Rule.Priority)
            .ToList();

        var usableSynergies = new Dictionary<VerifiedSkillSlot, EffectiveSynergyInfo>(usableSkills.Count);
        foreach (var s in usableSkills)
            usableSynergies[s] = ResolveEffectiveSynergy(s, hasContagionPair, hasSpearGasPair);

        // Check active synergy groups among usable skills (re-verifies anchor position/target, expiry, distance, and resource every tick!)
        var synergyGroups = usableSkills
            .Select(s => usableSynergies[s].Group)
            .Where(g => !string.IsNullOrWhiteSpace(g))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var grp in synergyGroups)
        {
            var setupSkill = usableSkills.FirstOrDefault(s =>
                string.Equals(usableSynergies[s].Group, grp, StringComparison.OrdinalIgnoreCase)
                && string.Equals(usableSynergies[s].Role, "Setup", StringComparison.OrdinalIgnoreCase));
            var triggerOrConsume = usableSkills.FirstOrDefault(s =>
                string.Equals(usableSynergies[s].Group, grp, StringComparison.OrdinalIgnoreCase)
                && (string.Equals(usableSynergies[s].Role, "Trigger", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(usableSynergies[s].Role, "Consume", StringComparison.OrdinalIgnoreCase)
                    || (string.Equals(usableSynergies[s].Role, "Payoff", StringComparison.OrdinalIgnoreCase) && !s.Rule.RequiresTargetFrozen)));

            var refSyn = setupSkill is not null
                ? usableSynergies[setupSkill]
                : (triggerOrConsume is not null ? usableSynergies[triggerOrConsume] : default);

            int activeNear = refSyn.SameTargetOnly
                ? session.CountActiveComboAnchorsForTarget(grp, primary.Id, vMs)
                : session.CountActiveComboAnchorsNear(grp, primary.Grid, refSyn.AnchorRadius > 0f ? refSyn.AnchorRadius : 11.5f, vMs);
            int maxSetups = refSyn.MaxSetups > 0 ? refSyn.MaxSetups : 1;

            if (setupSkill is not null && activeNear < maxSetups)
            {
                var allowSetupOnTarget = (!setupSkill.Rule.BossOrRareOnly && !string.Equals(grp, "la_rod_chain", StringComparison.OrdinalIgnoreCase))
                    || spec.IsBossEncounter
                    || primary.IsBoss
                    || primary.Rarity >= Poe2Live.Rarity.Rare;
                if (allowSetupOnTarget)
                {
                    chosenSkill = setupSkill;
                    chosenSynergy = usableSynergies[setupSkill];
                    synergyTag = $"synergy_setup:{grp}(active={activeNear}/{maxSetups})";
                    break;
                }
            }

            if (triggerOrConsume is not null && activeNear > 0)
            {
                var trigSyn = usableSynergies[triggerOrConsume];
                bool distOk = (trigSyn.MinDist <= 0f || primaryDist >= trigSyn.MinDist)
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

        foreach (var vs in evaluatedSkills.OrderByDescending(s => s.Rule.Priority))
        {
            if (vs.State is SkillBindingState.Confirmed or SkillBindingState.RecommendedUnverified)
            {
                var effSyn = usableSynergies.TryGetValue(vs, out var cachedSyn)
                    ? cachedSyn
                    : ResolveEffectiveSynergy(vs, hasContagionPair, hasSpearGasPair);

                // Suppress redundant Setup casts when active anchors near/on target already satisfy MaxSetups
                if (chosenSkill is null
                    && string.Equals(effSyn.Role, "Setup", StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(effSyn.Group))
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
            if (minionsActivelyEngaging)
            {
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

            if (dRes.Accepted)
                session.SkillLastUsedUtc[rule.Key] = now;
            else
                session.SkillRetryAfterUtc[rule.Key] = now.AddMilliseconds(120);

            return Finish(dRes.Accepted, CombatDecisionKind.Buff, CombatEncounterOutcome.InProgress, rule.Key,
                dRes.Accepted ? $"buff:{rule.Name}({rule.Key})" : $"buff_rejected:{dRes.Reason}", "none", primary.Id, primaryName, primaryDist, dRes, hazardState, 55, castAccepted: dRes.Accepted);
        }

        // Only apply lead-aim when skill is explicitly known/confirmed to be a LinearProjectile with valid speed!
        var baseAimGrid = chosenOverlapAnchor is not null ? chosenOverlapAnchor.WorldGrid : primary.Grid;
        var (aimGrid, leadSec, estVel) = chosenSkill.IsProjectile && chosenOverlapAnchor is null
            ? session.Velocity.ComputeLeadAimPoint(snap.PlayerGrid, primary.Id, primary.Grid, chosenSkill.ProjectileSpeed, vMs, snap.Terrain)
            : (baseAimGrid, 0f, NumVec2.Zero);

        var (aimSx, aimSy, onScreen) = ProjectGridToScreen(snap, aimGrid, primary.World.Z);
        if (!onScreen)
            (aimSx, aimSy, onScreen) = ProjectGridToScreen(snap, primary.Grid, primary.World.Z);
        if (!onScreen)
        {
            var offRes = new ActionDispatchResult(false, ActionDispatchOutcome.RejectedOffScreen, "target_off_screen");
            return Finish(false, CombatDecisionKind.Attack, CombatEncounterOutcome.InProgress, rule.Key, "target_off_screen", "none", primary.Id, primaryName, primaryDist, offRes, hazardState, 55);
        }

        if (!SendInputNative.TryParseKey(rule.Key, out var svk, out var smb))
            return Finish(false, CombatDecisionKind.Attack, CombatEncounterOutcome.InProgress, rule.Key, "invalid_skill_key", "none", primary.Id, primaryName, primaryDist,
                new ActionDispatchResult(false, ActionDispatchOutcome.RejectedInvalidKey, "invalid_key"), hazardState, 50);

        var castActionId = ++session.ActionSeq;
        var delivery = chosenSkill.IsProjectile ? SimSkillDelivery.LinearProjectile
            : chosenSkill.IsGroundAoE ? SimSkillDelivery.GroundAoE
            : SimSkillDelivery.InstantPoint;
        var castIntent = new StrictActionIntent(castActionId, primary.Id, rule.Name, delivery, spec.Caller,
            leadSec > 0.01f ? $"lead={leadSec:F2}s,v=({estVel.X:F1},{estVel.Y:F1})" : "direct");

        // Hold LShift (Attack-In-Place) on live ranged casts so PoE2 never auto-walks ranged characters into melee range!
        var holdShiftInPlace = isRangedArchetype && !dryRun
            && (arbiter.Capabilities.OccupiesPhysicalMouse || arbiter.Capabilities.Mode == InputExecutionMode.RemoteWorker);
        ActionDispatchResult castDispatch = smb is { } mouseBtn
            ? DispatchClickAtomic(arbiter, InputPriority.Combat, aimSx, aimSy, mouseBtn, holdMs, castIntent, intentSink, ensureFocused, dryRun, $"attack:{rule.Name}({rule.Key})", ct, castActionId, holdShiftInPlace: holdShiftInPlace)
            : DispatchAimAndTapAtomic(arbiter, InputPriority.Combat, aimSx, aimSy, svk, holdMs, castIntent, intentSink, ensureFocused, dryRun, $"attack:{rule.Name}({rule.Key})", ct, castActionId, holdShiftInPlace: holdShiftInPlace);

        if (castDispatch.Accepted)
        {
            session.SkillLastUsedUtc[rule.Key] = now;
            if (!string.IsNullOrWhiteSpace(chosenSynergy.Group))
            {
                if (string.Equals(chosenSynergy.Role, "Setup", StringComparison.OrdinalIgnoreCase))
                {
                    var anchorGrid = chosenSynergy.SameTargetOnly ? primary.Grid : aimGrid;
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
            };
            var reasonStr = string.IsNullOrEmpty(synergyTag)
                ? $"attack:{rule.Name}({rule.Key}) lead={leadSec:F2}s"
                : $"attack:{rule.Name}({rule.Key}) {synergyTag} lead={leadSec:F2}s";
            return Finish(true, CombatDecisionKind.Attack, CombatEncounterOutcome.InProgress, rule.Key,
                reasonStr, "none", primary.Id, primaryName, primaryDist, castDispatch, hazardState,
                sleepMs: 55, castAccepted: true, usedBasic: isBasic, pending: pendingAtk);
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
            bossStrat = BossStrategyRegistry.Match(b0.Metadata, s0.AreaCode);
            startBossHpPct = b0.HpMax > 0 ? Math.Round(b0.HpCur * 100.0 / b0.HpMax, 1) : 100.0;
            lastBossHpPct = startBossHpPct;
            var hm = Math.Min(5.0f, 2.5f + bossStrat.HazardMarginBonus * 0.4f);
            spec = spec with { OverrideHazardMargin = spec.OverrideHazardMargin ?? hm };
            var activeProf = ResolveEffectiveProfile(session, out _, out _, out _);
            var isRangedLog = activeProf.Archetype is CombatArchetype.RangedKite or CombatArchetype.MinionSummoner;
            var logMinR = isRangedLog
                ? MathF.Max(activeProf.Range.PreferredMinRange, bossStrat.PreferredMinRange)
                : activeProf.Range.PreferredMinRange;
            if (activeProf.Archetype == CombatArchetype.MinionSummoner) logMinR = MathF.Max(logMinR, 28f);
            var profMax = activeProf.Range.PreferredMaxRange > 0 ? activeProf.Range.PreferredMaxRange : 46f;
            var logMaxR = isRangedLog
                ? MathF.Max(MathF.Max(profMax, bossStrat.PreferredMaxRange), activeProf.Archetype == CombatArchetype.MinionSummoner ? 54f : 48f)
                : MathF.Min(profMax, bossStrat.PreferredMaxRange);
            log?.Invoke($"[BOSS] 启动统一战斗策略 [{bossStrat.NameZh}] ({bossShortName}): 射程={logMinR:F0}-{logMaxR:F0} (远程原地施法={isRangedLog}), 危险躲避余量={hm:F1}, 环绕走位={bossStrat.OrbitStrafe}, 优先清小怪={bossStrat.PrioritizeAdds}");
        }

        double minPlayerHpPct = s0.Vitals?.HpPct ?? 100.0;
        double prevPlayerHpPct = minPlayerHpPct;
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
            var sleep = Math.Min(Math.Clamp(tick.SuggestedSleepMs, 25, 110), remMs);
            _clock.Sleep(sleep, ct);
        }

        // Final closed-loop settlement pass before generating report
        var endSnap = runtime.GetSnapshot();
        var endVMs = runtime is StrictCombatSimulator s2 ? s2.VirtualElapsedMs : (long)(_clock.UtcNow - DateTime.UnixEpoch).TotalMilliseconds - startEpochMs;
        UpdateWorld(world, endSnap);
        SettlePendingEvidence(endSnap, world, session, runtime as ISimActionIntentSink, endVMs, finalPass: true);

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
            HazardsDodgeUnconfirmed: session.HazardsDodgeUnconfirmed);
    }

    private static void SettlePendingEvidence(
        ScriptGameSnapshot snap,
        WorldModel world,
        CombatSessionState session,
        ISimActionIntentSink? intentSink,
        long vMs,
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

                // Live/non-sim fallback: inspect observed HP delta on target entity
                if (p.TargetId is { } tid)
                {
                    var ent = snap.Entities.FirstOrDefault(e => e.Id == tid);
                    if (ent.Id != 0 && ent.HpCur < p.TargetHpBefore)
                    {
                        p.Settled = true;
                        session.UpdateTraceEvidence(p.TraceIndex, $"ObservedHpDrop({p.TargetHpBefore}->{ent.HpCur})");
                        continue;
                    }
                }

                if (finalPass || (vMs - p.DispatchedAtMs) >= 450)
                {
                    p.Settled = true;
                    session.UpdateTraceEvidence(p.TraceIndex, "Unknown(no_impact_observation)");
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
                var distFromHazard = (snap.PlayerGrid - p.HazardCenter).Length();
                var hazardStillActive = activeHazards.Any(h => h.EntityId == p.HazardId);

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
            var targetHasLos = target.Id == primary.Id ? primaryHasLos : (snap.Terrain is null || AStarPathfinder.HasLineOfSight(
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
                if (matchedSlot.State is SkillBindingState.Empty or SkillBindingState.MovementSkill)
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
                session.SkillLastUsedUtc[pDec.Key] = now;
                var pending = new PendingActionEvidence
                {
                    DecisionActionId = actId,
                    Kind = CombatDecisionKind.Attack,
                    TargetId = target.Id,
                    TargetHpBefore = target.HpCur,
                    PlayerPosBefore = snap.PlayerGrid,
                    PlayerHpBefore = snap.Vitals?.HpCur ?? 0,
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

    private static (BossLookupState State, Poe2Live.EntityDot? Entity) ResolveBossEntity(
        ScriptGameSnapshot snap, WorldModel world, CombatEngagementSpec spec, CombatSessionState session)
    {
        var trackedId = spec.LockedTargetId ?? session.TrackedTargetId;
        if (trackedId is { } tid)
        {
            for (int i = 0; i < snap.Entities.Count; i++)
            {
                var e = snap.Entities[i];
                if (e.Id == tid)
                {
                    if (!e.IsAlive)
                    {
                        session.ConfirmedDeadEnemyIds.Add(tid);
                        return (BossLookupState.ConfirmedDead, null);
                    }
                    return (BossLookupState.Alive, e);
                }
            }
            if (session.ConfirmedDeadEnemyIds.Contains(tid))
                return (BossLookupState.ConfirmedDead, null);
            return (BossLookupState.TemporarilyMissing, null);
        }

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

    private static void ObserveEntities(ScriptGameSnapshot snap, long vMs, CombatSessionState session)
    {
        for (int i = 0; i < snap.Entities.Count; i++)
        {
            var e = snap.Entities[i];
            if (e.Category != Poe2Live.EntityCategory.Monster || e.IsFriendly) continue;
            if (e.IsAlive)
            {
                session.SeenAliveEnemyIds.Add(e.Id);
                session.LastSeenEnemyHp[e.Id] = e.HpCur;
                session.Velocity.ObserveOne(vMs, e.Id, e.Grid);
            }
            else if (session.SeenAliveEnemyIds.Contains(e.Id) || (e.HpMax > 0 && e.HpCur == 0))
            {
                session.ConfirmedDeadEnemyIds.Add(e.Id);
                session.LastSeenEnemyHp[e.Id] = 0;
            }
        }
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
        return arbiter.ExecuteDetailed(priority, inp =>
        {
            if (intent is not null) intentSink?.SetPendingIntent(intent);
            var shiftHeld = false;
            try
            {
                inp.MouseMove(sx, sy);
                if (holdShiftInPlace)
                {
                    if (useNativeShift) SendInputNative.KeyDown(ShiftAttackInPlaceVk);
                    else inp.KeyDown(ShiftAttackInPlaceVk);
                    shiftHeld = true;
                }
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

    private static Poe2Live.EntityDot PickPriorityTarget(IReadOnlyList<Poe2Live.EntityDot> monsters, NumVec2 playerGrid)
    {
        var best = monsters[0];
        var bestScore = double.NegativeInfinity;
        for (int i = 0; i < monsters.Count; i++)
        {
            var m = monsters[i];
            var dist = (m.Grid - playerGrid).Length();
            var score = -dist * 2.0;
            if (m.IsBoss || m.Rarity == Poe2Live.Rarity.Unique) score += 28.0;
            else if (m.Rarity == Poe2Live.Rarity.Rare) score += 16.0;
            else if (m.Rarity == Poe2Live.Rarity.Magic) score += 6.0;
            if (dist < 14f) score += 14.0;
            if (score > bestScore) { bestScore = score; best = m; }
        }
        return best;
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
