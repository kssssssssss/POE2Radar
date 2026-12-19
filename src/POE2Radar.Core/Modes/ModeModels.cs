using System.Text.Json;
using System.Text.Json.Serialization;
using POE2Radar.Core.Game;

namespace POE2Radar.Core.Modes;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SettingValueKind
{
    Bool,
    Int,
    Double,
    Enum,
    String
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MechanicOutcomeStatus
{
    NotEncountered,
    Disabled,
    Incompatible,
    Discovered,
    InProgress,
    Completed,
    Skipped,
    Expired,
    Failed
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ModeRunStatus
{
    Pending,
    Running,
    Completed,
    Failed,
    Cancelled,
    BlockedUnknownZone,
    Timeout
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DecisionCandidateKind
{
    Mode,
    Mechanic,
    ZoneTransition,
    System
}

public sealed record SettingOption(
    string Value,
    string LabelEn,
    string LabelZh);

public sealed record SettingSchema(
    string Key,
    string LabelEn,
    string LabelZh,
    string DescriptionEn,
    string DescriptionZh,
    SettingValueKind Kind,
    JsonElement DefaultValue,
    double? Min = null,
    double? Max = null,
    List<SettingOption>? Options = null);

public sealed record CampaignProfileCatalogEntry(
    string Id,
    string NameEn,
    string NameZh,
    List<string> CoveredZones,
    string NoteEn,
    string NoteZh);

public sealed record ModeDefinition(
    string Id,
    string NameEn,
    string NameZh,
    string DescriptionEn,
    string DescriptionZh,
    string CompletionRuleEn,
    string CompletionRuleZh,
    List<SettingSchema> Settings);

public sealed record MechanicDefinition(
    string Id,
    string NameEn,
    string NameZh,
    List<string> Aliases,
    string DescriptionEn,
    string DescriptionZh,
    Poe2Live.LeagueMechanic? MappedLeagueMechanic,
    bool IsSimulatedLocalRule,
    string SimulationRuleNoteEn,
    string SimulationRuleNoteZh,
    List<string> CompatibleModeIds,
    int DefaultPriority,
    List<SettingSchema> Settings);

public sealed class RunMechanicConfig
{
    public string Id { get; set; } = "";
    public bool Enabled { get; set; }
    public int Priority { get; set; } = 50;
    public Dictionary<string, JsonElement> Settings { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public RunMechanicConfig Clone()
    {
        var clonedSettings = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        if (Settings is not null)
        {
            foreach (var kv in Settings)
                clonedSettings[kv.Key] = kv.Value.Clone();
        }

        return new RunMechanicConfig
        {
            Id = Id ?? "",
            Enabled = Enabled,
            Priority = Priority,
            Settings = clonedSettings
        };
    }
}

public sealed class RunProfile
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string ModeId { get; set; } = "campaign";
    public string BuildProfileId { get; set; } = "deadeye_leveling";
    public string? CampaignProfileId { get; set; }
    public Dictionary<string, JsonElement> ModeSettings { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<RunMechanicConfig> Mechanics { get; set; } = new();
    public bool IsPreset { get; set; }
    public string Notes { get; set; } = "";
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public RunProfile Clone()
    {
        var clonedModeSettings = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        if (ModeSettings is not null)
        {
            foreach (var kv in ModeSettings)
                clonedModeSettings[kv.Key] = kv.Value.Clone();
        }

        var clonedMechanics = new List<RunMechanicConfig>();
        if (Mechanics is not null)
        {
            foreach (var mechanic in Mechanics)
            {
                if (mechanic is not null)
                    clonedMechanics.Add(mechanic.Clone());
            }
        }

        return new RunProfile
        {
            SchemaVersion = SchemaVersion,
            Id = Id ?? "",
            Name = Name ?? "",
            ModeId = ModeId ?? "",
            BuildProfileId = BuildProfileId ?? "",
            CampaignProfileId = CampaignProfileId,
            ModeSettings = clonedModeSettings,
            Mechanics = clonedMechanics,
            IsPreset = IsPreset,
            Notes = Notes ?? "",
            UpdatedAtUtc = UpdatedAtUtc
        };
    }
}

public sealed record FieldValidationError(
    string Field,
    string Code,
    string MessageEn,
    string MessageZh);

public sealed record RunProfileValidationResult(
    bool Valid,
    List<FieldValidationError> Errors);

public sealed record CorruptedProfileFileInfo(
    string FileName,
    string FullPath,
    string ErrorEn,
    string ErrorZh);

public sealed record RunProfileImportResult(
    bool Ok,
    RunProfile? Profile,
    bool SavedAsCopy,
    string? OriginalId,
    List<FieldValidationError> Errors);

public sealed class ScenarioEvent
{
    public string EventId { get; set; } = "";
    public int Tick { get; set; }
    public string ZoneCode { get; set; } = "";
    public string Kind { get; set; } = "";
    public string? MechanicId { get; set; }
    public string? TargetId { get; set; }
    public string LabelEn { get; set; } = "";
    public string LabelZh { get; set; } = "";
    public Dictionary<string, JsonElement> Data { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class OfflineScenario
{
    public string Id { get; set; } = "";
    public string NameEn { get; set; } = "";
    public string NameZh { get; set; } = "";
    public string DescriptionEn { get; set; } = "";
    public string DescriptionZh { get; set; } = "";
    public string RecommendedModeId { get; set; } = "endgame";
    public string InitialZoneCode { get; set; } = "";
    public int DefaultSeed { get; set; } = 42;
    public int MaxTicks { get; set; } = 60;
    public int TickStepMs { get; set; } = 1000;
    public List<ScenarioEvent> Events { get; set; } = new();
}

public sealed record SkippedCandidateNote(
    DecisionCandidateKind Kind,
    string Id,
    string NameEn,
    string NameZh,
    int Priority,
    string ReasonCode,
    string ReasonEn,
    string ReasonZh);

public sealed record ModeDecisionRecord(
    int Tick,
    double VirtualTimeSec,
    string ZoneCode,
    DecisionCandidateKind SelectedKind,
    string SelectedId,
    string SelectedNameEn,
    string SelectedNameZh,
    string Action,
    string Outcome,
    string ReasonEn,
    string ReasonZh,
    List<SkippedCandidateNote> Skipped);

public sealed record MechanicRunOutcome(
    string MechanicId,
    string NameEn,
    string NameZh,
    bool Enabled,
    int Priority,
    MechanicOutcomeStatus Status,
    int EventsProcessed,
    int ProgressCurrent,
    int ProgressTarget,
    string SummaryEn,
    string SummaryZh,
    Dictionary<string, double> Metrics);

public sealed class ModeRunResult
{
    public long SessionId { get; set; }
    public string RunProfileId { get; set; } = "";
    public string RunProfileName { get; set; } = "";
    public string ModeId { get; set; } = "";
    public string BuildProfileId { get; set; } = "";
    public string ScenarioId { get; set; } = "";
    public string ScenarioNameEn { get; set; } = "";
    public string ScenarioNameZh { get; set; } = "";
    public int Seed { get; set; }
    public ModeRunStatus Status { get; set; } = ModeRunStatus.Pending;
    public string EndReasonCode { get; set; } = "";
    public string EndReasonEn { get; set; } = "";
    public string EndReasonZh { get; set; } = "";
    public int TotalTicks { get; set; }
    public double SimulatedDurationSec { get; set; }
    public int DuplicateEventsIgnored { get; set; }
    public int ZoneTransitions { get; set; }
    public double ModeProgressPct { get; set; }
    public List<string> CompletedModeObjectives { get; set; } = new();
    public List<string> UnmetModeObjectives { get; set; } = new();
    public List<string> PreservedCampaignGoals { get; set; } = new();
    public List<MechanicRunOutcome> MechanicOutcomes { get; set; } = new();
    public List<ModeDecisionRecord> Timeline { get; set; } = new();
    public int RealBackendAccessCount { get; set; }
    public DateTime CompletedAtUtc { get; set; }
    public string NormalizedDigest { get; set; } = "";
}

public sealed record ModeRunComparison(
    string RunALabel,
    string RunBLabel,
    ModeRunResult RunA,
    ModeRunResult RunB,
    List<string> MechanicOrderA,
    List<string> MechanicOrderB,
    int FirstDivergentTick,
    string? DivergenceSummaryEn,
    string? DivergenceSummaryZh,
    List<string> DifferencesEn,
    List<string> DifferencesZh);

public sealed record RunSessionInfo(
    long SessionId,
    string RunProfileId,
    string ScenarioId,
    bool Running,
    bool CancelRequested,
    DateTime StartedAtUtc,
    ModeRunResult? LastResult,
    string? Error);

public interface IOfflineBackendGuard
{
    int RealBackendAccessCount { get; }
    void AssertZeroRealBackendAccess();
    void RecordForbiddenRealBackendAttempt(string caller);
}

public sealed class StrictOfflineGuard : IOfflineBackendGuard
{
    private int _realBackendAccessCount;

    public int RealBackendAccessCount => Volatile.Read(ref _realBackendAccessCount);

    public void AssertZeroRealBackendAccess()
    {
        var count = RealBackendAccessCount;
        if (count > 0)
        {
            throw new InvalidOperationException(
                $"Offline isolation violation: detected {count} forbidden real backend access attempt(s). / 离线隔离违规：检测到 {count} 次禁止的真实后端访问尝试。");
        }
    }

    public void RecordForbiddenRealBackendAttempt(string caller)
    {
        var source = string.IsNullOrWhiteSpace(caller) ? "unknown" : caller.Trim();
        var count = Interlocked.Increment(ref _realBackendAccessCount);
        throw new InvalidOperationException(
            $"Forbidden real backend access attempted by '{source}' in strict offline mode (count={count}). / 严格离线模式下禁止 '{source}' 访问真实游戏后端（次数={count}）。");
    }
}

public static class ModeJson
{
    public static JsonSerializerOptions SerializerOptions { get; } = CreateOptions();

    public static JsonElement Bool(bool value) => JsonSerializer.SerializeToElement(value).Clone();
    public static JsonElement Int(int value) => JsonSerializer.SerializeToElement(value).Clone();
    public static JsonElement Double(double value) => JsonSerializer.SerializeToElement(value).Clone();
    public static JsonElement String(string value) => JsonSerializer.SerializeToElement(value ?? "").Clone();

    public static bool TryGetBool(IReadOnlyDictionary<string, JsonElement>? values, string key, out bool result)
    {
        if (values is not null && values.TryGetValue(key, out var element))
        {
            if (element.ValueKind == JsonValueKind.True)
            {
                result = true;
                return true;
            }

            if (element.ValueKind == JsonValueKind.False)
            {
                result = false;
                return true;
            }
        }

        result = default;
        return false;
    }

    public static bool TryGetInt(IReadOnlyDictionary<string, JsonElement>? values, string key, out int result)
    {
        if (values is not null
            && values.TryGetValue(key, out var element)
            && element.ValueKind == JsonValueKind.Number
            && element.TryGetInt32(out result))
        {
            return true;
        }

        result = default;
        return false;
    }

    public static bool TryGetDouble(IReadOnlyDictionary<string, JsonElement>? values, string key, out double result)
    {
        if (values is not null
            && values.TryGetValue(key, out var element)
            && element.ValueKind == JsonValueKind.Number
            && element.TryGetDouble(out result)
            && !double.IsNaN(result)
            && !double.IsInfinity(result))
        {
            return true;
        }

        result = default;
        return false;
    }

    public static bool TryGetString(IReadOnlyDictionary<string, JsonElement>? values, string key, out string result)
    {
        if (values is not null
            && values.TryGetValue(key, out var element)
            && element.ValueKind == JsonValueKind.String)
        {
            result = element.GetString() ?? "";
            return true;
        }

        result = "";
        return false;
    }

    public static bool ContainsForbiddenExecutableCode(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return false;

        return text.Contains("<script", StringComparison.OrdinalIgnoreCase)
            || text.Contains("javascript:", StringComparison.OrdinalIgnoreCase)
            || text.Contains("function(", StringComparison.OrdinalIgnoreCase)
            || text.Contains("eval(", StringComparison.OrdinalIgnoreCase);
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
