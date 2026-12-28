using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NumVec2 = System.Numerics.Vector2;
using POE2Radar.Core.Combat;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Core.Time;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Runtime;
using POE2Radar.Overlay.Scripting;
using POE2Radar.Overlay.Simulation;

namespace POE2Radar.Overlay.Postmortem;

public sealed class IncidentStore
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly HashSet<string> WindowsReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private readonly object _lock = new();
    private readonly string _dirWithSep;

    public string DirectoryPath { get; }

    public IncidentStore(string directoryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        DirectoryPath = Path.GetFullPath(directoryPath);
        _dirWithSep = DirectoryPath.EndsWith(Path.DirectorySeparatorChar)
            ? DirectoryPath
            : DirectoryPath + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(DirectoryPath);
    }

    public string Save(IncidentBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);

        var safeId = SanitizeIncidentId(bundle.IncidentId);
        var targetPath = Path.GetFullPath(Path.Combine(DirectoryPath, $"{safeId}.json"));
        if (!targetPath.StartsWith(_dirWithSep, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Resolved incident path escaped store directory: {safeId}");

        var normalized = string.Equals(bundle.IncidentId, safeId, StringComparison.Ordinal)
            ? bundle
            : bundle with { IncidentId = safeId };

        var json = JsonSerializer.Serialize(normalized, JsonOptions);

        lock (_lock)
        {
            Directory.CreateDirectory(DirectoryPath);
            var tempPath = Path.Combine(DirectoryPath, $".{safeId}.{Guid.NewGuid():N}.tmp");
            try
            {
                File.WriteAllText(tempPath, json, Utf8NoBom);
                File.Move(tempPath, targetPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        return targetPath;
    }

    public IncidentBundle? Load(string incidentId)
    {
        if (!TryResolveSafePath(incidentId, out var fullPath))
            return null;

        lock (_lock)
        {
            return LoadFromPathUnsafe(fullPath);
        }
    }

    public IReadOnlyList<IncidentListItem> List(int limit = 50)
    {
        if (limit <= 0)
            return Array.Empty<IncidentListItem>();

        lock (_lock)
        {
            if (!Directory.Exists(DirectoryPath))
                return Array.Empty<IncidentListItem>();

            var items = new List<IncidentListItem>();
            foreach (var filePath in Directory.EnumerateFiles(DirectoryPath, "*.json", SearchOption.TopDirectoryOnly))
            {
                var bundle = LoadFromPathUnsafe(filePath);
                if (bundle is null)
                    continue;

                items.Add(new IncidentListItem(
                    IncidentId: bundle.IncidentId,
                    CreatedAtUtc: bundle.CreatedAtUtc,
                    TriggerKind: bundle.TriggerKind,
                    TriggerSummary: bundle.TriggerSummary,
                    AreaCode: bundle.AreaCode,
                    ScriptName: bundle.ScriptName,
                    ScriptLine: bundle.ScriptLine,
                    FrameCount: bundle.Frames?.Count ?? 0,
                    CombatTraceCount: bundle.CombatTraces?.Count ?? 0,
                    FilePath: filePath));
            }

            items.Sort(static (a, b) =>
            {
                var cmp = b.CreatedAtUtc.CompareTo(a.CreatedAtUtc);
                return cmp != 0 ? cmp : string.CompareOrdinal(b.IncidentId, a.IncidentId);
            });

            if (items.Count > limit)
                items.RemoveRange(limit, items.Count - limit);

            return items;
        }
    }

    public bool Delete(string incidentId)
    {
        if (!TryResolveSafePath(incidentId, out var fullPath))
            return false;

        lock (_lock)
        {
            if (!File.Exists(fullPath))
                return false;

            File.Delete(fullPath);
            return true;
        }
    }

    private IncidentBundle? LoadFromPathUnsafe(string fullPath)
    {
        if (!File.Exists(fullPath))
            return null;

        try
        {
            var json = File.ReadAllText(fullPath, Encoding.UTF8);
            var bundle = JsonSerializer.Deserialize<IncidentBundle>(json, JsonOptions);
            if (bundle is null || string.IsNullOrWhiteSpace(bundle.IncidentId))
                return null;
            return bundle;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return null;
        }
    }

    private bool TryResolveSafePath(string? incidentId, out string fullPath)
    {
        fullPath = "";
        if (string.IsNullOrWhiteSpace(incidentId))
            return false;

        var trimmed = incidentId.Trim();
        if (trimmed.Contains("..", StringComparison.Ordinal)
            || trimmed.Contains('/', StringComparison.Ordinal)
            || trimmed.Contains('\\', StringComparison.Ordinal)
            || trimmed.Contains(':', StringComparison.Ordinal)
            || trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || trimmed == ".")
        {
            return false;
        }

        for (var i = 0; i < trimmed.Length; i++)
        {
            var c = trimmed[i];
            if (!(char.IsLetterOrDigit(c) || c == '_' || c == '-'))
                return false;
        }

        if (WindowsReservedNames.Contains(trimmed))
            return false;

        var candidate = Path.GetFullPath(Path.Combine(DirectoryPath, $"{trimmed}.json"));
        if (!candidate.StartsWith(_dirWithSep, StringComparison.OrdinalIgnoreCase))
            return false;

        fullPath = candidate;
        return true;
    }

    private static string SanitizeIncidentId(string? rawId)
    {
        if (string.IsNullOrWhiteSpace(rawId))
            return $"inc_{DateTime.UtcNow:yyyyMMdd_HHmmss_fff}";

        var sb = new StringBuilder(rawId.Length);
        var lastWasUnderscore = false;
        for (var i = 0; i < rawId.Length; i++)
        {
            var c = rawId[i];
            if (char.IsLetterOrDigit(c) || c == '-')
            {
                sb.Append(c);
                lastWasUnderscore = false;
            }
            else if (c == '_')
            {
                sb.Append('_');
                lastWasUnderscore = true;
            }
            else if (!lastWasUnderscore && sb.Length > 0)
            {
                sb.Append('_');
                lastWasUnderscore = true;
            }
        }

        var cleaned = sb.ToString().Trim('_');
        if (string.IsNullOrEmpty(cleaned) || WindowsReservedNames.Contains(cleaned))
            cleaned = $"inc_{cleaned}_{DateTime.UtcNow:yyyyMMdd_HHmmss_fff}".Trim('_');

        if (cleaned.Length > 120)
            cleaned = cleaned[..120].TrimEnd('_');

        return string.IsNullOrEmpty(cleaned) ? $"inc_{DateTime.UtcNow:yyyyMMdd_HHmmss_fff}" : cleaned;
    }
}

public sealed class ProgressLivelockWatchdog
{
    private readonly record struct ObservationSample(
        long VirtualMs,
        string AreaCode,
        NumVec2 PlayerGrid,
        string ScriptStep,
        int ActiveQuestCount,
        bool CombatDamageProgress);

    private readonly record struct StateTransition(
        long VirtualMs,
        string Key,
        int ActiveQuestCount);

    private readonly object _lock = new();
    private readonly List<ObservationSample> _samples = new();
    private readonly List<StateTransition> _transitions = new();

    private long _lastObservedMs = long.MinValue;
    private long _lastTriggerMs = long.MinValue;
    private WatchdogEvidence? _lastTriggered;

    public long StallWindowMs { get; set; } = 8000;
    public long TownUiStallWindowMs { get; set; } = 35000;
    public float RequiredMovementRadius { get; set; } = 3.5f;
    public long LivelockWindowMs { get; set; } = 20000;
    public int MinOscillationRepeats { get; set; } = 3;
    public long CooldownMs { get; set; } = 8000;

    public WatchdogEvidence? LastTriggered
    {
        get
        {
            lock (_lock)
                return _lastTriggered;
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            _samples.Clear();
            _transitions.Clear();
            _lastObservedMs = long.MinValue;
            _lastTriggerMs = long.MinValue;
            _lastTriggered = null;
        }
    }

    public WatchdogEvidence? Observe(
        long virtualMs,
        string areaCode,
        System.Numerics.Vector2 playerGrid,
        bool scriptRunning,
        bool scriptPaused,
        string scriptName,
        string scriptStep,
        int scriptLine,
        int activeQuestCount,
        bool combatDamageProgress = false,
        bool stationaryUiActive = false)
    {
        areaCode ??= "";
        scriptName ??= "";
        scriptStep ??= "";

        lock (_lock)
        {
            if (_lastObservedMs != long.MinValue && virtualMs < _lastObservedMs)
            {
                _samples.Clear();
                _transitions.Clear();
                _lastTriggerMs = long.MinValue;
            }

            _lastObservedMs = virtualMs;

            if (!scriptRunning || scriptPaused)
            {
                _samples.Clear();
                if (!scriptRunning)
                    _transitions.Clear();
                return null;
            }

            var stallWindow = Math.Max(1000L, StallWindowMs);
            var effectiveStallWindow = stationaryUiActive
                ? Math.Max(stallWindow, Math.Max(1000L, TownUiStallWindowMs))
                : stallWindow;
            var livelockWindow = Math.Max(1000L, LivelockWindowMs);
            var maxWindow = Math.Max(effectiveStallWindow, livelockWindow);
            var pruneBeforeMs = virtualMs - maxWindow;

            _samples.Add(new ObservationSample(
                virtualMs,
                areaCode,
                playerGrid,
                scriptStep,
                activeQuestCount,
                combatDamageProgress));

            PruneSamplesLocked(pruneBeforeMs);

            var stateKey = $"{areaCode}|{scriptStep}";
            if (_transitions.Count == 0 || !string.Equals(_transitions[^1].Key, stateKey, StringComparison.Ordinal))
                _transitions.Add(new StateTransition(virtualMs, stateKey, activeQuestCount));

            PruneTransitionsLocked(virtualMs - livelockWindow);

            var canTrigger = _lastTriggerMs == long.MinValue
                || (virtualMs - _lastTriggerMs) >= Math.Max(0L, CooldownMs);

            if (TryDetectOscillationLocked(virtualMs, livelockWindow, activeQuestCount, out var cycle, out var cycleSpanMs))
            {
                if (!canTrigger)
                    return null;

                var maxDisp = ComputeMaxDisplacementSinceLocked(virtualMs - Math.Max(1L, cycleSpanMs), playerGrid);
                var evidence = new WatchdogEvidence(
                    Triggered: true,
                    Kind: IncidentTriggerKind.ScriptLivelock,
                    Summary: $"Script livelock detected: period-{cycle.Count} cycle [{string.Join(" -> ", cycle)}] repeated {Math.Max(2, MinOscillationRepeats)}x within {cycleSpanMs}ms (quests={activeQuestCount})",
                    WindowMs: cycleSpanMs,
                    MaxDisplacementCells: maxDisp,
                    AreaCode: areaCode,
                    ScriptName: scriptName,
                    ScriptStep: scriptStep,
                    ScriptLine: scriptLine,
                    LivelockCycle: cycle);

                _lastTriggerMs = virtualMs;
                _lastTriggered = evidence;
                return evidence;
            }

            if (TryDetectStallLocked(virtualMs, effectiveStallWindow, areaCode, playerGrid, scriptStep, activeQuestCount, out var stallSpanMs, out var stallMaxDisp))
            {
                if (!canTrigger)
                    return null;

                var evidence = new WatchdogEvidence(
                    Triggered: true,
                    Kind: IncidentTriggerKind.ProgressStall,
                    Summary: $"Progress stall detected: displacement {stallMaxDisp:F2} < {RequiredMovementRadius:F1} cells over {stallSpanMs}ms in {areaCode} step='{scriptStep}' (quests={activeQuestCount})",
                    WindowMs: stallSpanMs,
                    MaxDisplacementCells: stallMaxDisp,
                    AreaCode: areaCode,
                    ScriptName: scriptName,
                    ScriptStep: scriptStep,
                    ScriptLine: scriptLine,
                    LivelockCycle: Array.Empty<string>());

                _lastTriggerMs = virtualMs;
                _lastTriggered = evidence;
                return evidence;
            }

            return null;
        }
    }

    private void PruneSamplesLocked(long cutoffMs)
    {
        var removeCount = 0;
        while (removeCount < _samples.Count - 1 && _samples[removeCount].VirtualMs < cutoffMs)
            removeCount++;

        if (removeCount > 0)
            _samples.RemoveRange(0, removeCount);
    }

    private void PruneTransitionsLocked(long cutoffMs)
    {
        var removeCount = 0;
        while (removeCount < _transitions.Count && _transitions[removeCount].VirtualMs < cutoffMs)
            removeCount++;

        if (removeCount > 0)
            _transitions.RemoveRange(0, removeCount);
    }

    private bool TryDetectOscillationLocked(
        long virtualMs,
        long livelockWindowMs,
        int activeQuestCount,
        out IReadOnlyList<string> cycle,
        out long spanMs)
    {
        cycle = Array.Empty<string>();
        spanMs = 0;

        var repeats = Math.Max(2, MinOscillationRepeats);
        for (var period = 2; period <= 3; period++)
        {
            var needed = period * repeats;
            if (_transitions.Count < needed)
                continue;

            var start = _transitions.Count - needed;
            var windowSpan = virtualMs - _transitions[start].VirtualMs;
            if (windowSpan > livelockWindowMs)
                continue;

            var firstKey = _transitions[start].Key;
            var secondKey = _transitions[start + 1].Key;
            if (string.Equals(firstKey, secondKey, StringComparison.Ordinal))
                continue;

            if (period == 3)
            {
                var thirdKey = _transitions[start + 2].Key;
                if (string.Equals(thirdKey, firstKey, StringComparison.Ordinal)
                    || string.Equals(thirdKey, secondKey, StringComparison.Ordinal))
                {
                    continue;
                }
            }

            var valid = true;
            for (var i = 0; i < needed; i++)
            {
                var entry = _transitions[start + i];
                if (entry.ActiveQuestCount != activeQuestCount)
                {
                    valid = false;
                    break;
                }

                var expectedKey = _transitions[start + (i % period)].Key;
                if (!string.Equals(entry.Key, expectedKey, StringComparison.Ordinal))
                {
                    valid = false;
                    break;
                }
            }

            if (!valid)
                continue;

            var pattern = new string[period];
            for (var i = 0; i < period; i++)
                pattern[i] = _transitions[start + i].Key;

            cycle = pattern;
            spanMs = Math.Max(0L, _transitions[^1].VirtualMs - _transitions[start].VirtualMs);
            return true;
        }

        return false;
    }

    private bool TryDetectStallLocked(
        long virtualMs,
        long stallWindowMs,
        string currentArea,
        NumVec2 currentPos,
        string currentStep,
        int currentQuestCount,
        out long spanMs,
        out float maxDisplacement)
    {
        spanMs = 0;
        maxDisplacement = 0f;

        if (_samples.Count < 2)
            return false;

        var radiusLimit = MathF.Max(0.1f, RequiredMovementRadius);
        var earliestValidIndex = _samples.Count - 1;
        var maxDist = 0f;

        for (var i = _samples.Count - 1; i >= 0; i--)
        {
            var s = _samples[i];
            if (s.CombatDamageProgress
                || s.ActiveQuestCount != currentQuestCount
                || !string.Equals(s.AreaCode, currentArea, StringComparison.Ordinal)
                || !string.Equals(s.ScriptStep, currentStep, StringComparison.Ordinal))
            {
                break;
            }

            var distToCurrent = NumVec2.Distance(s.PlayerGrid, currentPos);
            if (distToCurrent >= radiusLimit)
                break;

            if (distToCurrent > maxDist)
                maxDist = distToCurrent;

            earliestValidIndex = i;
        }

        var oldest = _samples[earliestValidIndex];
        var observedSpan = virtualMs - oldest.VirtualMs;
        if (observedSpan < stallWindowMs)
            return false;

        var originPos = oldest.PlayerGrid;
        for (var i = earliestValidIndex; i < _samples.Count; i++)
        {
            var dOrigin = NumVec2.Distance(_samples[i].PlayerGrid, originPos);
            if (dOrigin >= radiusLimit)
                return false;
            if (dOrigin > maxDist)
                maxDist = dOrigin;
        }

        spanMs = observedSpan;
        maxDisplacement = maxDist;
        return true;
    }

    private float ComputeMaxDisplacementSinceLocked(long sinceMs, NumVec2 anchor)
    {
        var maxDisp = 0f;
        for (var i = _samples.Count - 1; i >= 0; i--)
        {
            var s = _samples[i];
            if (s.VirtualMs < sinceMs)
                break;
            var d = NumVec2.Distance(s.PlayerGrid, anchor);
            if (d > maxDisp)
                maxDisp = d;
        }
        return maxDisp;
    }
}

public sealed class FlightRecorderService
{
    private const int MaxEntitiesPerFrame = 48;
    private const int MaxCombatTracesPerDump = 120;
    private const int MaxDecisionTracesPerDump = 120;
    private const int MaxUnknownVisualTelemetryPerDump = 120;
    private const int MaxScriptLogsPerDump = 60;
    private const long DeathDumpCooldownMs = 2500;

    private readonly object _lock = new();
    private readonly IClock _clock;
    private readonly DateTime _startedAtUtc;
    private readonly Func<ScriptStatus?>? _getScriptStatus;
    private readonly Func<IReadOnlyList<CombatDecisionTrace>>? _getCombatTraces;
    private readonly Func<IReadOnlyList<DecisionTrace>>? _getDecisionTraces;
    private readonly Func<IReadOnlyList<string>>? _getUnknownVisualTelemetry;
    private readonly Action<string>? _log;

    private readonly Queue<FlightRecorderFrame> _frames = new();
    private readonly Dictionary<uint, int> _lastHostileHpById = new();

    private FlightRecorderTerrain? _cachedTerrain;
    private uint _cachedTerrainAreaHash;
    private string _lastAreaCode = "";
    private uint _lastAreaHash;
    private int _windowX;
    private int _windowY;
    private int _windowWidth;
    private int _windowHeight;

    private long _lastSampleMs = long.MinValue;
    private long _lastDeathDumpMs = long.MinValue;
    private bool _wasDead;
    private long _lastFaultedSessionId = -1;
    private string _lastZeroSessionFaultSignature = "";

    private string _lastGeneratedBaseId = "";
    private int _sameTimestampSeq;
    private int _totalDumps;
    private IncidentBundle? _lastDumpedIncident;

    public IncidentStore Store { get; }
    public ProgressLivelockWatchdog Watchdog { get; } = new();
    public int WindowMs { get; set; } = 15_000;
    public int MaxFrames { get; set; } = 320;
    public int SampleIntervalMs { get; set; } = 50;

    public int BufferedFrameCount
    {
        get
        {
            lock (_lock)
                return _frames.Count;
        }
    }

    public int TotalDumps
    {
        get
        {
            lock (_lock)
                return _totalDumps;
        }
    }

    public IncidentBundle? LastDumpedIncident
    {
        get
        {
            lock (_lock)
                return _lastDumpedIncident;
        }
    }

    public FlightRecorderService(
        string incidentsDir,
        IClock? clock = null,
        Func<ScriptStatus?>? getScriptStatus = null,
        Func<IReadOnlyList<CombatDecisionTrace>>? getCombatTraces = null,
        Func<IReadOnlyList<DecisionTrace>>? getDecisionTraces = null,
        Func<IReadOnlyList<string>>? getUnknownVisualTelemetry = null,
        Action<string>? log = null)
    {
        Store = new IncidentStore(incidentsDir);
        _clock = clock ?? SystemClock.Instance;
        _startedAtUtc = _clock.UtcNow;
        _getScriptStatus = getScriptStatus;
        _getCombatTraces = getCombatTraces;
        _getDecisionTraces = getDecisionTraces;
        _getUnknownVisualTelemetry = getUnknownVisualTelemetry;
        _log = log;
    }

    public void OnZoneChanged(AreaIdentity newArea)
    {
        lock (_lock)
        {
            _lastAreaCode = newArea.Code ?? "";
            _lastAreaHash = newArea.Hash;
            if (newArea.Hash != _cachedTerrainAreaHash)
            {
                _cachedTerrain = null;
                _cachedTerrainAreaHash = 0;
            }
            _lastHostileHpById.Clear();
        }
    }

    public IncidentBundle? ObserveTick(ScriptGameSnapshot snap, WorldModel? world = null)
    {
        ArgumentNullException.ThrowIfNull(snap);

        var status = _getScriptStatus?.Invoke();
        var now = _clock.UtcNow;
        var virtualMs = Math.Max(0L, (long)(now - _startedAtUtc).TotalMilliseconds);
        var isDead = snap.Vitals is { IsDead: true };
        var areaCode = snap.AreaCode ?? "";
        var activeQuestCount = CountActiveQuests(snap.Quests);

        IncidentTriggerKind? triggerKind = null;
        string triggerReason = "";
        WatchdogEvidence? watchdogEvidence = null;

        lock (_lock)
        {
            _lastAreaCode = areaCode;
            _lastAreaHash = snap.AreaHash;
            _windowX = snap.WindowX;
            _windowY = snap.WindowY;
            _windowWidth = snap.WindowWidth;
            _windowHeight = snap.WindowHeight;

            UpdateCachedTerrainLocked(snap);

            var combatDamageProgress = DetectCombatDamageProgressLocked(snap);

            var deathTriggered = !_wasDead
                && isDead
                && (_lastDeathDumpMs == long.MinValue || (virtualMs - _lastDeathDumpMs) >= DeathDumpCooldownMs);
            _wasDead = isDead;

            var faultTriggered = false;
            if (status is not null && string.Equals(status.State, "Faulted", StringComparison.OrdinalIgnoreCase))
            {
                if (status.SessionId > 0)
                {
                    if (status.SessionId != _lastFaultedSessionId)
                    {
                        _lastFaultedSessionId = status.SessionId;
                        faultTriggered = true;
                    }
                }
                else
                {
                    var sig = $"{status.ScriptName}|{status.ErrorLine}|{status.LastError}";
                    if (!string.Equals(sig, _lastZeroSessionFaultSignature, StringComparison.Ordinal))
                    {
                        _lastZeroSessionFaultSignature = sig;
                        faultTriggered = true;
                    }
                }
            }

            var townUi = POE2Radar.Core.Agent.PerceptionProjection.ProjectTownUi(
                areaCode, snap.InventoryUi, snap.NpcDialog, snap.ProgressionUi, snap.ModalOverlay);

            var windowInactive = !snap.IsFocused || snap.WindowX < -10_000 || snap.WindowY < -10_000;
            watchdogEvidence = Watchdog.Observe(
                virtualMs: virtualMs,
                areaCode: areaCode,
                playerGrid: snap.PlayerGrid,
                scriptRunning: status?.Running ?? false,
                scriptPaused: (status?.Paused ?? false) || windowInactive,
                scriptName: status?.ScriptName ?? "",
                scriptStep: status?.Step ?? "",
                scriptLine: status?.CurrentLine ?? 0,
                activeQuestCount: activeQuestCount,
                combatDamageProgress: combatDamageProgress,
                stationaryUiActive: townUi.IsStationaryTownUi);

            var forced = deathTriggered || faultTriggered || watchdogEvidence is { Triggered: true };
            if (!forced
                && _lastSampleMs != long.MinValue
                && (virtualMs - _lastSampleMs) < Math.Max(0, SampleIntervalMs))
            {
                return null;
            }

            var frame = BuildFrame(now, virtualMs, snap, status, isDead, activeQuestCount);
            AppendFrameLocked(frame, virtualMs);
            _lastSampleMs = virtualMs;

            if (deathTriggered)
            {
                _lastDeathDumpMs = virtualMs;
                triggerKind = IncidentTriggerKind.PlayerDeath;
                triggerReason = $"Player died in {areaCode} at ({snap.PlayerGrid.X:F1},{snap.PlayerGrid.Y:F1})";
            }
            else if (faultTriggered && status is not null)
            {
                triggerKind = IncidentTriggerKind.ScriptException;
                triggerReason = $"Script faulted at {status.ScriptName}:{status.ErrorLine} - {status.LastError ?? "unknown error"}";
            }
            else if (watchdogEvidence is { Triggered: true })
            {
                triggerKind = watchdogEvidence.Kind;
                triggerReason = watchdogEvidence.Summary;
            }
        }

        if (triggerKind is { } kind)
            return DumpNow(kind, triggerReason, watchdogEvidence);

        return null;
    }

    public IncidentBundle DumpNow(IncidentTriggerKind kind, string reason, WatchdogEvidence? watchdog = null)
    {
        var status = _getScriptStatus?.Invoke();
        var combatTraces = TakeTail(_getCombatTraces?.Invoke(), MaxCombatTracesPerDump);
        var decisionTraces = TakeTail(_getDecisionTraces?.Invoke(), MaxDecisionTracesPerDump);
        var unknownVisualTelemetry = TakeTail(_getUnknownVisualTelemetry?.Invoke(), MaxUnknownVisualTelemetryPerDump);
        var scriptLogs = TakeTail(status?.Logs, MaxScriptLogsPerDump);

        var now = _clock.UtcNow;
        FlightRecorderFrame[] frames;
        FlightRecorderTerrain? terrain;
        string areaCode;
        uint areaHash;
        int wx, wy, ww, wh;
        string incidentId;

        lock (_lock)
        {
            frames = _frames.ToArray();
            terrain = _cachedTerrain;
            var latestFrame = frames.Length > 0 ? frames[^1] : null;
            areaCode = latestFrame is { AreaCode.Length: > 0 }
                ? latestFrame.AreaCode
                : (watchdog is { AreaCode.Length: > 0 } ? watchdog.AreaCode : _lastAreaCode);
            areaHash = latestFrame?.AreaHash ?? _lastAreaHash;
            wx = _windowX;
            wy = _windowY;
            ww = _windowWidth;
            wh = _windowHeight;

            var baseId = $"inc_{now:yyyyMMdd_HHmmss_fff}_{kind.ToString().ToLowerInvariant()}";
            if (string.Equals(baseId, _lastGeneratedBaseId, StringComparison.Ordinal))
            {
                _sameTimestampSeq++;
                incidentId = $"{baseId}_{_sameTimestampSeq}";
            }
            else
            {
                _lastGeneratedBaseId = baseId;
                _sameTimestampSeq = 0;
                incidentId = baseId;
            }
        }

        var lastFrame = frames.Length > 0 ? frames[^1] : null;
        var scriptName = status is { ScriptName.Length: > 0 }
            ? status.ScriptName
            : (lastFrame is { ScriptName.Length: > 0 }
                ? lastFrame.ScriptName
                : (watchdog is { ScriptName.Length: > 0 } ? watchdog.ScriptName : ""));
        var scriptLine = kind == IncidentTriggerKind.ScriptException && status is { ErrorLine: > 0 }
            ? status.ErrorLine
            : (status is { CurrentLine: > 0 } ? status.CurrentLine : (lastFrame?.ScriptLine ?? watchdog?.ScriptLine ?? 0));
        var scriptStep = status is { Step.Length: > 0 }
            ? status.Step
            : (lastFrame is { ScriptStep.Length: > 0 }
                ? lastFrame.ScriptStep
                : (watchdog is { ScriptStep.Length: > 0 } ? watchdog.ScriptStep : ""));

        var effectiveWatchdog = watchdog
            ?? (kind is IncidentTriggerKind.ScriptLivelock or IncidentTriggerKind.ProgressStall
                ? Watchdog.LastTriggered
                : null);

        if (frames.Length > 0 && combatTraces.Count > 0)
        {
            var anchorFrameMs = ResolveAnchorFrameMs(frames, kind);
            var lastTraceMs = combatTraces[^1].VirtualMs;
            if (Math.Abs(anchorFrameMs - lastTraceMs) > 5000)
            {
                var offset = anchorFrameMs - lastTraceMs;
                var rebased = new CombatDecisionTrace[combatTraces.Count];
                for (var i = 0; i < combatTraces.Count; i++)
                {
                    var t = combatTraces[i];
                    rebased[i] = t with { VirtualMs = Math.Max(0L, t.VirtualMs + offset) };
                }
                combatTraces = rebased;
            }
        }

        var bundle = new IncidentBundle(
            IncidentId: incidentId,
            CreatedAtUtc: now,
            TriggerKind: kind,
            TriggerSummary: reason ?? "",
            AreaCode: areaCode,
            AreaHash: areaHash,
            ScriptName: scriptName,
            ScriptLine: scriptLine,
            ScriptStep: scriptStep,
            WindowX: wx,
            WindowY: wy,
            WindowWidth: ww,
            WindowHeight: wh,
            Terrain: terrain,
            Frames: frames,
            CombatTraces: combatTraces,
            DecisionTraces: decisionTraces,
            UnknownVisualTelemetry: unknownVisualTelemetry,
            Watchdog: effectiveWatchdog,
            ScriptLogs: scriptLogs);

        Store.Save(bundle);

        lock (_lock)
        {
            _lastDumpedIncident = bundle;
            _totalDumps++;
        }

        _log?.Invoke($"[FLIGHT-RECORDER] Dumped {bundle.IncidentId} ({kind}): {bundle.TriggerSummary} [frames={frames.Length}, combat={combatTraces.Count}, decisions={decisionTraces.Count}]");
        return bundle;
    }

    public object GetStatusSnapshot()
    {
        var wd = Watchdog.LastTriggered;
        lock (_lock)
        {
            return new
            {
                bufferedFrames = _frames.Count,
                windowMs = WindowMs,
                totalDumps = _totalDumps,
                lastIncidentId = _lastDumpedIncident?.IncidentId ?? "",
                watchdogTriggered = wd?.Triggered ?? false,
                watchdogSummary = wd?.Summary ?? "",
                incidentsDir = Store.DirectoryPath,
            };
        }
    }

    private void UpdateCachedTerrainLocked(ScriptGameSnapshot snap)
    {
        if (snap.Terrain is not { Walkable: not null, Width: > 0, Height: > 0 } terrain)
            return;

        if (_cachedTerrain is not null
            && snap.AreaHash == _cachedTerrainAreaHash
            && _cachedTerrain.Width == terrain.Width
            && _cachedTerrain.Height == terrain.Height)
        {
            return;
        }

        _cachedTerrain = new FlightRecorderTerrain(
            terrain.Width,
            terrain.Height,
            TerrainRle.Encode(terrain.Walkable));
        _cachedTerrainAreaHash = snap.AreaHash;
    }

    private bool DetectCombatDamageProgressLocked(ScriptGameSnapshot snap)
    {
        if (snap.Entities is not { Count: > 0 } entities)
            return false;

        var damaged = false;
        var seenThisTick = new HashSet<uint>();

        for (var i = 0; i < entities.Count; i++)
        {
            var e = entities[i];
            if (e.Id == 0 || e.IsFriendly || e.Category != Poe2Live.EntityCategory.Monster || e.HpMax <= 0)
                continue;

            seenThisTick.Add(e.Id);
            if (_lastHostileHpById.TryGetValue(e.Id, out var prevHp) && e.HpCur < prevHp)
                damaged = true;

            _lastHostileHpById[e.Id] = e.HpCur;
        }

        if (_lastHostileHpById.Count > seenThisTick.Count + 64)
        {
            var stale = new List<uint>();
            foreach (var id in _lastHostileHpById.Keys)
            {
                if (!seenThisTick.Contains(id))
                    stale.Add(id);
            }
            for (var i = 0; i < stale.Count; i++)
                _lastHostileHpById.Remove(stale[i]);
        }

        return damaged;
    }

    private void AppendFrameLocked(FlightRecorderFrame frame, long virtualMs)
    {
        _frames.Enqueue(frame);

        var maxFrames = Math.Max(1, MaxFrames);
        var cutoff = virtualMs - Math.Max(1000, WindowMs);

        while (_frames.Count > maxFrames || (_frames.Count > 1 && _frames.Peek().VirtualMs < cutoff))
            _frames.Dequeue();
    }

    private static FlightRecorderFrame BuildFrame(
        DateTime nowUtc,
        long virtualMs,
        ScriptGameSnapshot snap,
        ScriptStatus? status,
        bool isDead,
        int activeQuestCount)
    {
        var entities = CaptureNearestEntities(snap.Entities, snap.PlayerGrid);
        var unknownVisuals = CaptureUnknownVisuals(snap.RecentUnknownVisuals);

        return new FlightRecorderFrame(
            TimestampUtc: nowUtc,
            VirtualMs: virtualMs,
            AreaCode: snap.AreaCode ?? "",
            AreaHash: snap.AreaHash,
            InGame: snap.InGame,
            IsFocused: snap.IsFocused,
            PlayerX: snap.PlayerGrid.X,
            PlayerY: snap.PlayerGrid.Y,
            HpCur: snap.Vitals?.HpCur ?? 0,
            HpMax: snap.Vitals?.HpUnreserved ?? 0,
            HpPct: snap.Vitals?.HpPct ?? 100f,
            ManaCur: snap.Vitals?.ManaCur ?? 0f,
            ManaMax: snap.Vitals?.ManaUnreserved ?? 0f,
            ManaPct: snap.Vitals?.ManaPct ?? 100f,
            EsPct: snap.Vitals?.EsPct ?? 0f,
            IsDead: isDead,
            ActiveQuestCount: activeQuestCount,
            Entities: entities,
            UnknownVisuals: unknownVisuals,
            ScriptRunning: status?.Running ?? false,
            ScriptName: status?.ScriptName ?? "",
            ScriptStep: status?.Step ?? "",
            ScriptLine: status?.CurrentLine ?? 0,
            ScriptPaused: status?.Paused ?? false,
            CallStack: status?.CallStack is { Count: > 0 } cs ? cs.ToArray() : Array.Empty<DebugFrame>(),
            Variables: status?.Variables is { Count: > 0 } vars ? vars.ToArray() : Array.Empty<DebugVariable>(),
            IsVendorOpen: snap.InventoryUi is { IsVendorWindowOpen: true },
            IsInventoryOpen: snap.InventoryUi is { IsInventoryOpen: true },
            IsDialogOpen: snap.NpcDialog is { IsOpen: true });
    }

    private static IReadOnlyList<RecordedEntityState> CaptureNearestEntities(
        IReadOnlyList<Poe2Live.EntityDot>? entities,
        NumVec2 playerGrid)
    {
        if (entities is not { Count: > 0 })
            return Array.Empty<RecordedEntityState>();

        var scored = new List<(float DistSq, Poe2Live.EntityDot Entity)>(entities.Count);
        for (var i = 0; i < entities.Count; i++)
        {
            var e = entities[i];
            if (e.Category == Poe2Live.EntityCategory.Player)
                continue;
            var distSq = NumVec2.DistanceSquared(e.Grid, playerGrid);
            scored.Add((distSq, e));
        }

        if (scored.Count == 0)
            return Array.Empty<RecordedEntityState>();

        scored.Sort(static (a, b) => a.DistSq.CompareTo(b.DistSq));
        var count = Math.Min(MaxEntitiesPerFrame, scored.Count);
        var result = new RecordedEntityState[count];

        for (var i = 0; i < count; i++)
        {
            var e = scored[i].Entity;
            result[i] = new RecordedEntityState(
                Id: e.Id,
                Category: e.Category.ToString(),
                Metadata: e.Metadata ?? "",
                X: e.Grid.X,
                Y: e.Grid.Y,
                HpCur: e.HpCur,
                HpMax: e.HpMax,
                IsBoss: e.IsBoss,
                IsFriendly: e.IsFriendly,
                IsTargetable: e.IsTargetable,
                Rarity: e.Rarity.ToString(),
                Scale: float.IsFinite(e.Scale) ? e.Scale : 1f,
                Rotation: float.IsFinite(e.Rotation) ? e.Rotation : 0f,
                Action: MapAction(e.Action),
                IconComplete: e.IconComplete,
                Opened: e.Opened,
                HasTargetableComponent: e.HasTargetableComponent);
        }

        return result;
    }

    private static RecordedEntityAction? MapAction(Poe2Live.EntityActionState? action)
    {
        if (action is null)
            return null;

        return new RecordedEntityAction(
            SkillName: action.SkillName ?? "",
            SkillId: action.SkillId,
            Phase: action.Phase.ToString(),
            ElapsedMs: action.ElapsedMs,
            StartupMs: action.StartupMs,
            ActiveMs: action.ActiveMs,
            RecoveryMs: action.RecoveryMs,
            DestX: action.DestinationGrid?.X,
            DestY: action.DestinationGrid?.Y,
            ShapeHint: action.ShapeHint ?? "",
            Range: action.Range,
            WidthOrRadius: action.WidthOrRadius,
            HalfAngleDeg: action.HalfAngleDeg);
    }

    private static long ResolveAnchorFrameMs(FlightRecorderFrame[] frames, IncidentTriggerKind kind)
    {
        if (kind == IncidentTriggerKind.PlayerDeath)
        {
            for (var i = frames.Length - 1; i >= 0; i--)
            {
                if (frames[i].IsDead && (i == 0 || !frames[i - 1].IsDead))
                    return frames[i].VirtualMs;
            }

            for (var i = frames.Length - 1; i >= 0; i--)
            {
                if (frames[i].IsDead)
                    return frames[i].VirtualMs;
            }
        }

        return frames[^1].VirtualMs;
    }

    private static bool IsBenignPropMetadata(string? metadata)
    {
        if (string.IsNullOrWhiteSpace(metadata))
            return false;

        return metadata.Contains("MiscellaneousObjects/Doodad", StringComparison.OrdinalIgnoreCase)
            || metadata.Contains("/Doodad", StringComparison.OrdinalIgnoreCase)
            || metadata.Contains("MiscellaneousObjects/Checkpoint", StringComparison.OrdinalIgnoreCase)
            || metadata.Contains("/Checkpoint", StringComparison.OrdinalIgnoreCase)
            || metadata.Contains("MiscellaneousObjects/Waypoint", StringComparison.OrdinalIgnoreCase)
            || metadata.Contains("/Waypoint", StringComparison.OrdinalIgnoreCase)
            || metadata.Contains("AreaTransition", StringComparison.OrdinalIgnoreCase);
    }

    private static IReadOnlyList<RecordedUnknownVisual> CaptureUnknownVisuals(
        IReadOnlyList<Poe2Live.UnknownVisualSample>? visuals)
    {
        if (visuals is not { Count: > 0 })
            return Array.Empty<RecordedUnknownVisual>();

        List<RecordedUnknownVisual>? result = null;
        for (var i = 0; i < visuals.Count; i++)
        {
            var u = visuals[i];
            if (IsBenignPropMetadata(u.Metadata))
                continue;

            result ??= new List<RecordedUnknownVisual>(visuals.Count);
            result.Add(new RecordedUnknownVisual(
                EntityId: u.EntityId,
                Metadata: u.Metadata ?? "",
                X: u.Grid.X,
                Y: u.Grid.Y,
                Scale: float.IsFinite(u.Scale) ? u.Scale : 1f,
                ObservedAtUtc: u.ObservedAtUtc));
        }

        return result is null ? Array.Empty<RecordedUnknownVisual>() : result.ToArray();
    }

    private static int CountActiveQuests(IReadOnlyList<Poe2Live.QuestEntry>? quests)
    {
        if (quests is not { Count: > 0 })
            return 0;

        var active = 0;
        for (var i = 0; i < quests.Count; i++)
        {
            if (!quests[i].Completed)
                active++;
        }
        return active;
    }

    private static IReadOnlyList<T> TakeTail<T>(IReadOnlyList<T>? source, int maxCount)
    {
        if (source is not { Count: > 0 } || maxCount <= 0)
            return Array.Empty<T>();

        if (source.Count <= maxCount)
            return source.ToArray();

        var start = source.Count - maxCount;
        var result = new T[maxCount];
        for (var i = 0; i < maxCount; i++)
            result[i] = source[start + i];
        return result;
    }
}

public sealed class FlightRecorderPlugin : IPlugin
{
    public FlightRecorderService Service { get; }
    public string Name => "FlightRecorder";
    public bool Enabled { get; set; } = true;
    public DecisionBand Band => DecisionBand.Idle;

    public FlightRecorderPlugin(FlightRecorderService service)
    {
        ArgumentNullException.ThrowIfNull(service);
        Service = service;
    }

    public void OnZoneChanged(AreaIdentity newArea) => Service.OnZoneChanged(newArea);

    public PluginTickResult OnTick(
        ScriptGameSnapshot snap,
        WorldModel world,
        InputArbiter arbiter,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(snap);
        ct.ThrowIfCancellationRequested();

        if (!Enabled)
            return new PluginTickResult(false, Band, "disabled");

        var dumped = Service.ObserveTick(snap, world);
        return new PluginTickResult(
            false,
            Band,
            dumped is not null ? $"dumped:{dumped.IncidentId}" : "buffered");
    }
}
