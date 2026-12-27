using POE2Radar.Core.Combat;
using POE2Radar.Core.Game;
using POE2Radar.Overlay.Combat;
using POE2Radar.Overlay.Runtime;
using POE2Radar.Overlay.Scripting;
using POE2Radar.Overlay.Simulation;

namespace POE2Radar.Overlay.Postmortem;

public enum IncidentTriggerKind
{
    PlayerDeath = 0,
    ScriptLivelock = 1,
    ProgressStall = 2,
    ScriptException = 3,
    ManualDump = 4,
}

public enum BlameCategory
{
    PerceptionGap = 0,
    ThreatModelGap = 1,
    PlannerBlocked = 2,
    InputRejected = 3,
    ScriptLivelock = 4,
    BuildUndergeared = 5,
    UnavoidableOrUnknown = 6,
}

public enum RepairPatchStatus
{
    PendingReview = 0,
    GatePassed = 1,
    GateFailed = 2,
    Applied = 3,
    Rejected = 4,
}

public sealed record RecordedEntityAction(
    string SkillName,
    int SkillId,
    string Phase,
    float ElapsedMs,
    float StartupMs,
    float ActiveMs,
    float RecoveryMs,
    float? DestX,
    float? DestY,
    string ShapeHint,
    float Range,
    float WidthOrRadius,
    float HalfAngleDeg);

public sealed record RecordedEntityState(
    uint Id,
    string Category,
    string Metadata,
    float X,
    float Y,
    int HpCur,
    int HpMax,
    bool IsBoss,
    bool IsFriendly,
    bool IsTargetable,
    string Rarity,
    float Scale,
    float Rotation,
    RecordedEntityAction? Action = null,
    bool IconComplete = false,
    bool Opened = false,
    bool HasTargetableComponent = true);

public sealed record RecordedUnknownVisual(
    uint EntityId,
    string Metadata,
    float X,
    float Y,
    float Scale,
    DateTime ObservedAtUtc);

public sealed record FlightRecorderFrame(
    DateTime TimestampUtc,
    long VirtualMs,
    string AreaCode,
    uint AreaHash,
    bool InGame,
    bool IsFocused,
    float PlayerX,
    float PlayerY,
    int HpCur,
    int HpMax,
    float HpPct,
    float ManaCur,
    float ManaMax,
    float ManaPct,
    float EsPct,
    bool IsDead,
    int ActiveQuestCount,
    IReadOnlyList<RecordedEntityState> Entities,
    IReadOnlyList<RecordedUnknownVisual> UnknownVisuals,
    bool ScriptRunning,
    string ScriptName,
    string ScriptStep,
    int ScriptLine,
    bool ScriptPaused,
    IReadOnlyList<DebugFrame> CallStack,
    IReadOnlyList<DebugVariable> Variables,
    bool IsVendorOpen = false,
    bool IsInventoryOpen = false,
    bool IsDialogOpen = false);

public sealed record FlightRecorderTerrain(
    int Width,
    int Height,
    string WalkableRle);

public sealed record WatchdogEvidence(
    bool Triggered,
    IncidentTriggerKind Kind,
    string Summary,
    long WindowMs,
    float MaxDisplacementCells,
    string AreaCode,
    string ScriptName,
    string ScriptStep,
    int ScriptLine,
    IReadOnlyList<string> LivelockCycle);

public sealed record IncidentBundle(
    string IncidentId,
    DateTime CreatedAtUtc,
    IncidentTriggerKind TriggerKind,
    string TriggerSummary,
    string AreaCode,
    uint AreaHash,
    string ScriptName,
    int ScriptLine,
    string ScriptStep,
    int WindowX,
    int WindowY,
    int WindowWidth,
    int WindowHeight,
    FlightRecorderTerrain? Terrain,
    IReadOnlyList<FlightRecorderFrame> Frames,
    IReadOnlyList<CombatDecisionTrace> CombatTraces,
    IReadOnlyList<DecisionTrace> DecisionTraces,
    IReadOnlyList<string> UnknownVisualTelemetry,
    WatchdogEvidence? Watchdog,
    IReadOnlyList<ScriptLogEntry> ScriptLogs);

public sealed record IncidentListItem(
    string IncidentId,
    DateTime CreatedAtUtc,
    IncidentTriggerKind TriggerKind,
    string TriggerSummary,
    string AreaCode,
    string ScriptName,
    int ScriptLine,
    int FrameCount,
    int CombatTraceCount,
    string FilePath);

public sealed record TimeTravelEvent(
    long VirtualMs,
    long RelativeToIncidentMs,
    string Channel,
    string Summary,
    string Detail);

public sealed record PostmortemBlameReport(
    string IncidentId,
    IncidentTriggerKind TriggerKind,
    BlameCategory PrimaryCategory,
    IReadOnlyList<BlameCategory> SecondaryCategories,
    double Confidence,
    string Summary,
    string SummaryZh,
    string SuspectBucketOrComponent,
    string SuspectScriptName,
    int SuspectScriptLine,
    IReadOnlyList<DebugVariable> SuspectVariables,
    long FatalDeltaMs,
    IReadOnlyList<RecordedUnknownVisual> UnseenVisualsNearDeath,
    IReadOnlyList<string> RejectedInputsNearDeath,
    int NoSafeEscapeCount,
    IReadOnlyList<string> LivelockCycle,
    IReadOnlyList<TimeTravelEvent> TimeTravelTimeline,
    IReadOnlyList<string> RecommendedActions,
    IReadOnlyList<string> RecommendedActionsZh,
    double AttackDutyCycle = 0.0,
    int WastedCastCount = 0,
    int EmptyFlaskCount = 0,
    int SafetyEnvelopeViolations = 0);

public sealed record MinimizedReplayFixture(
    string FixtureId,
    string SourceIncidentId,
    DateTime CreatedAtUtc,
    long WindowStartMs,
    long WindowEndMs,
    long WindowDurationMs,
    int OriginalFrameCount,
    int MinimizedFrameCount,
    int OriginalEntityCount,
    int MinimizedEntityCount,
    string AreaCode,
    uint AreaHash,
    int GridWidth,
    int GridHeight,
    string WalkableRle,
    float SpawnX,
    float SpawnY,
    int PlayerHpMax,
    int PlayerManaMax,
    IReadOnlyList<StrictEnemySpec> Enemies,
    IReadOnlyList<StrictHazardSpec> Hazards,
    IReadOnlyList<StrictHostileProjectileSpec> HostileProjectiles,
    IReadOnlyList<StrictUnknownVisualSpec> UnknownVisuals,
    IncidentTriggerKind ExpectedTriggerKind,
    string SourceScriptName = "",
    int SourceScriptLine = 0);

public sealed record CounterfactualReplayResult(
    string FixtureId,
    string BaselineProfileId,
    string CandidateProfileId,
    bool BaselineDied,
    int BaselineHazardsHit,
    int BaselineBossActionHits,
    int BaselineProjectileHits,
    bool CandidateDied,
    int CandidateHazardsHit,
    int CandidateBossActionHits,
    int CandidateProjectileHits,
    bool CandidateSurvived,
    bool ImprovedOverBaseline,
    string DeltaSummary,
    StrictSimulationMetrics BaselineMetrics,
    StrictSimulationMetrics CandidateMetrics);

public sealed record RegressionFixtureRunItem(
    string FixtureId,
    string SourceIncidentId,
    bool Passed,
    bool PlayerDied,
    int TotalHits,
    string Summary);

public sealed record RegressionSuiteResult(
    int Total,
    int Passed,
    int Failed,
    bool AllPassed,
    IReadOnlyList<RegressionFixtureRunItem> Items);

public sealed record RepairPatchProposal(
    string PatchId,
    string IncidentId,
    string TargetKind, // "script" | "combat_profile"
    string TargetName,
    string Description,
    string DescriptionZh,
    string OriginalContent,
    string PatchedContent,
    string UnifiedDiff,
    DateTime CreatedAtUtc,
    RepairPatchStatus Status,
    string VerificationSummary,
    CounterfactualReplayResult? CounterfactualResult = null,
    bool SyntaxValid = true,
    bool IncidentReproResolved = false,
    bool RegressionGatePassed = false,
    string RegressionGateSummary = "",
    string? BackupPath = null);

public sealed record AciDebugStateSnapshot(
    bool Running,
    bool Paused,
    bool DryRun,
    bool DebugMode,
    string State,
    string ScriptName,
    string Step,
    int CurrentLine,
    int ErrorLine,
    string? LastError,
    IReadOnlyList<int> Breakpoints,
    IReadOnlyDictionary<int, string> ConditionalBreakpoints,
    IReadOnlyList<DebugFrame> CallStack,
    IReadOnlyList<DebugVariable> Variables,
    WatchdogEvidence? Watchdog,
    IReadOnlyList<ScriptLogEntry> RecentLogs);
