using NumVec2 = System.Numerics.Vector2;
using POE2Radar.Core.Domain;

namespace POE2Radar.Core.Combat;

public enum ActionDispatchOutcome
{
    Accepted,
    RejectedByPriority,
    RejectedByRateLimit,
    RejectedByUserYield,
    RejectedNotFocused,
    RejectedInvalidKey,
    RejectedOffScreen,
    RejectedNoSafePoint,
    Cancelled,
}

public sealed record ActionDispatchResult(
    bool Accepted,
    ActionDispatchOutcome Outcome,
    string Reason,
    int DecisionActionId = 0);

public enum SkillBindingState
{
    Confirmed,
    RecommendedUnverified,
    Empty,
    MovementSkill,
    InsufficientMana,
    OnCooldown,
    OutOfRange,
    Unknown,
}

public enum CombatConfigMode
{
    AutoRecommend,
    ManualLocked,
}

public enum CombatConfigSource
{
    DefaultFallback,
    AutoMatched,
    BuildRecommendation,
    ManualOverride,
}

public enum CombatEncounterOutcome
{
    InProgress,
    ConfirmedKilled,
    ScriptedExecutionReady,
    AreaCleared,
    TemporarilyMissing,
    UntargetablePhase,
    OutOfRange,
    ZoneChanged,
    PlayerDied,
    Timeout,
    NoCastableSkill,
    Cancelled,
    DryRunPreview,
}

public sealed record ScriptedBossExecutionSpec(
    string AreaPattern,
    string BossMetadataToken,
    float MaxHpFraction,
    string FinisherNpcPattern,
    float MaxFinisherDistance = 240f);

public enum CombatDecisionKind
{
    None,
    SmartFlask,
    HazardEscape,
    Kite,
    OrbitStrafe,
    RepositionForLos,
    Approach,
    Buff,
    Attack,
    WaitPhase,
    WaitMissing,
    WaitCooldownOrMana,
    NoCastableSkill,
}

public sealed record CombatEngagementSpec(
    string Caller,
    bool IsBossEncounter,
    uint? LockedTargetId = null,
    string? TargetPattern = null,
    float EngageRadius = 48f,
    bool AllowChase = true,
    bool DodgeHazards = true,
    bool AutoResurrect = true,
    int TimeoutMs = 15000,
    float? OverrideMinRange = null,
    float? OverrideMaxRange = null,
    float? OverrideKiteHpPct = null,
    float? OverrideHazardMargin = null,
    int? OverrideHoldMs = null,
    float SearchRadius = 220f,
    BossTacticalProfile? OverrideBossProfile = null);

public sealed record CombatCandidateRecord(
    string Bucket,
    CombatDecisionKind Kind,
    string Key,
    string TargetSummary,
    string Reason,
    bool Selected,
    string RejectReason = "");

public sealed record CombatDecisionTrace(
    int TickSeq,
    long VirtualMs,
    long SessionId,
    string Caller,
    string ProfileId,
    int ConfigVersion,
    string RoutineName,
    string PluginName,
    CombatConfigSource BindingSource,
    int SnapshotAgeMs,
    uint? PrimaryTargetId,
    string PrimaryTargetName,
    float PrimaryTargetDist,
    CombatDecisionKind ChosenKind,
    string ChosenKey,
    string ChosenReason,
    string MovementInitiator,
    IReadOnlyList<CombatCandidateRecord> Candidates,
    ActionDispatchResult? Dispatch,
    string HazardState,
    string SubsequentEvidence = "");

public enum SkillDeliveryKind
{
    Unknown,
    InstantPoint,
    LinearProjectile,
    GroundAoE,
    Movement,
    Buff,
}

public enum SkillBindingSource
{
    Unknown,
    ProfileConfig,
    BuildRecommendation,
    ObservedOrSimulatedBar,
}

public enum SkillConfirmationState
{
    Unknown,
    Configured,
    Confirmed,
    Conflict,
    Stale,
}

/// <summary>
/// Runtime-agnostic skill slot observation shared across live runtimes, replays, configs, and simulators.
/// </summary>
public sealed record SkillSlotDescriptor(
    string SkillId,
    string SlotKey,
    bool Equipped,
    SkillBindingSource BindingSource,
    SkillConfirmationState ConfirmationState,
    SkillDeliveryKind DeliveryKind,
    int ManaCost,
    int CooldownMs,
    float Range,
    float ProjectileSpeed,
    DateTime? ObservedAtUtc = null,
    bool IsEmpty = false,
    string BlockedReason = "");

/// <summary>
/// Lightweight optional runtime boundary for exposing observed or simulated skill bar descriptors
/// without coupling combat decision logic to any concrete simulator type.
/// </summary>
public interface ISkillBarProvider
{
    IReadOnlyDictionary<string, SkillSlotDescriptor>? GetSkillBarDescriptors();
}

public sealed record VerifiedSkillSlot(
    CombatSkillRule Rule,
    SkillBindingState State,
    string Reason,
    float EffectiveRange,
    float ProjectileSpeed,
    bool IsProjectile,
    bool IsGroundAoE,
    bool IsMovementSkill,
    SkillDeliveryKind DeliveryKind = SkillDeliveryKind.Unknown,
    SkillBindingSource BindingSource = SkillBindingSource.Unknown,
    SkillConfirmationState ConfirmationState = SkillConfirmationState.Unknown,
    string SkillId = "");
