using System.Text;
using System.Text.Json;

namespace POE2Radar.Core.Domain;

public enum PlayerLifePhase
{
    Unknown = 0,
    Alive = 1,
    Dead = 2,
}

public readonly record struct TelemetrySample(
    DateTime UtcNow,
    bool InGame,
    string CharacterName,
    int Level,
    long Experience,
    bool HasCharacterData,
    bool HasVitals,
    bool IsDead,
    string AreaCode,
    uint AreaHash);

public sealed record DeathEventRecord(
    DateTime Utc,
    string AreaCode,
    int Level,
    long XpAtDeath);

public sealed record SessionTelemetrySnapshot(
    bool HasData,
    string CharacterName,
    int Level,
    long CurrentXp,
    long LevelStartXp,
    long NextLevelXp,
    long XpIntoLevel,
    long XpRequiredForLevel,
    long XpToNextLevel,
    double LevelProgressPct,
    long SessionStartXp,
    long SessionXpGained,
    long SessionXpLost,
    long NetSessionXp,
    long TotalXpGained,
    double XpPerHour,
    double RecentXpPerHour,
    double? EtaNextLevelMinutes,
    int SessionDeaths,
    int TotalDeaths,
    DateTime? LastDeathUtc,
    string LastDeathArea,
    IReadOnlyList<DeathEventRecord> RecentDeaths,
    DateTime SessionStartedUtc,
    double SessionWallSeconds,
    double SessionOnlineSeconds,
    double TotalOnlineSeconds,
    double CurrentAreaSeconds,
    double ClientUptimeSeconds,
    PlayerLifePhase LifePhase)
{
    public static readonly SessionTelemetrySnapshot Empty = new(
        HasData: false,
        CharacterName: "",
        Level: 0,
        CurrentXp: 0L,
        LevelStartXp: 0L,
        NextLevelXp: 0L,
        XpIntoLevel: 0L,
        XpRequiredForLevel: 0L,
        XpToNextLevel: 0L,
        LevelProgressPct: 0.0,
        SessionStartXp: 0L,
        SessionXpGained: 0L,
        SessionXpLost: 0L,
        NetSessionXp: 0L,
        TotalXpGained: 0L,
        XpPerHour: 0.0,
        RecentXpPerHour: 0.0,
        EtaNextLevelMinutes: null,
        SessionDeaths: 0,
        TotalDeaths: 0,
        LastDeathUtc: null,
        LastDeathArea: "",
        RecentDeaths: Array.Empty<DeathEventRecord>(),
        SessionStartedUtc: DateTime.MinValue,
        SessionWallSeconds: 0.0,
        SessionOnlineSeconds: 0.0,
        TotalOnlineSeconds: 0.0,
        CurrentAreaSeconds: 0.0,
        ClientUptimeSeconds: 0.0,
        LifePhase: PlayerLifePhase.Unknown);
}

/// <summary>
/// Thread-safe, per-character tracker for memory-backed death edge detection,
/// experience gain/loss rate accounting, and active online time statistics.
/// </summary>
public sealed class SessionTelemetryTracker
{
    private const double MaxTickDeltaSeconds = 5.0;
    private const double RollingWindowSeconds = 300.0;
    private const double AutoSaveIntervalSeconds = 30.0;
    private const int MaxRecentDeaths = 20;

    private static readonly JsonSerializerOptions StoreJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private sealed class PersistedStore
    {
        public int Version { get; set; } = 1;
        public Dictionary<string, PersistedCharacterRecord> Characters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class PersistedCharacterRecord
    {
        public string CharacterName { get; set; } = "";
        public int LastLevel { get; set; }
        public long LastExperience { get; set; }
        public long TotalXpGained { get; set; }
        public int TotalDeaths { get; set; }
        public double TotalOnlineSeconds { get; set; }
        public DateTime? LastDeathUtc { get; set; }
        public string LastDeathArea { get; set; } = "";
        public List<DeathEventRecord> RecentDeaths { get; set; } = new();
        public DateTime UpdatedUtc { get; set; }
    }

    private readonly object _gate = new();
    private readonly string? _storePath;
    private readonly DateTime? _clientStartedUtc;
    private readonly PersistedStore _store;
    private readonly Queue<(double OnlineSec, long XpDelta)> _rollingXpEvents = new();
    private readonly List<DeathEventRecord> _recentDeaths = new();

    private volatile SessionTelemetrySnapshot _snapshot;

    private DateTime _sessionStartedUtc;
    private DateTime? _lastSampleUtc;
    private DateTime _lastSaveUtc = DateTime.MinValue;
    private bool _dirty;
    private bool _wasInGame;

    private string _activeCharName = "";
    private int _lastLevel;
    private bool _hasBaselineXp;
    private long _sessionStartXp;
    private long _lastValidXp;
    private long _sessionXpGained;
    private long _sessionXpLost;
    private long _totalXpGained;
    private long _rollingXpSum;

    private PlayerLifePhase _lifePhase = PlayerLifePhase.Unknown;
    private int _sessionDeaths;
    private int _totalDeaths;
    private DateTime? _lastDeathUtc;
    private string _lastDeathArea = "";

    private double _sessionOnlineSeconds;
    private double _totalOnlineSeconds;
    private double _currentAreaSeconds;
    private bool _hasArea;
    private string _lastAreaCode = "";
    private uint _lastAreaHash;

    public SessionTelemetrySnapshot Snapshot => _snapshot;

    public SessionTelemetryTracker(string? storePath = null, DateTime? clientStartedUtc = null, DateTime? sessionStartedUtc = null)
    {
        _storePath = string.IsNullOrWhiteSpace(storePath) ? null : storePath;
        _clientStartedUtc = clientStartedUtc is { } cs ? NormalizeUtc(cs) : null;
        _sessionStartedUtc = sessionStartedUtc is { } ss ? NormalizeUtc(ss) : DateTime.MinValue;
        _store = LoadStore(_storePath);
        _snapshot = BuildSnapshot(_sessionStartedUtc == DateTime.MinValue ? DateTime.UtcNow : _sessionStartedUtc);
    }

    public SessionTelemetrySnapshot Observe(TelemetrySample sample)
    {
        lock (_gate)
        {
            var now = NormalizeUtc(sample.UtcNow);
            if (_sessionStartedUtc == DateTime.MinValue)
                _sessionStartedUtc = now;

            double dt = 0.0;
            if (_lastSampleUtc.HasValue)
                dt = Math.Clamp((now - _lastSampleUtc.Value).TotalSeconds, 0.0, MaxTickDeltaSeconds);
            _lastSampleUtc = now;

            if (!sample.InGame)
            {
                _wasInGame = false;
                _lifePhase = PlayerLifePhase.Unknown;
                _snapshot = BuildSnapshot(now);
                return _snapshot;
            }

            bool immediateSave = false;
            bool switchedCharacter = false;

            var incomingName = sample.CharacterName?.Trim() ?? "";
            if (!string.IsNullOrEmpty(incomingName))
            {
                if (string.IsNullOrEmpty(_activeCharName))
                {
                    ActivateCharacter(incomingName, now, isSwitch: false);
                }
                else if (!string.Equals(_activeCharName, incomingName, StringComparison.OrdinalIgnoreCase))
                {
                    SaveCurrentCharacterToStore(now);
                    SaveStoreToDiskIfConfigured();
                    _lastSaveUtc = now;
                    _dirty = false;
                    ActivateCharacter(incomingName, now, isSwitch: true);
                    switchedCharacter = true;
                }
            }

            var areaCode = sample.AreaCode ?? "";
            bool areaChanged = _hasArea && (
                (!string.IsNullOrEmpty(areaCode) && !string.Equals(_lastAreaCode, areaCode, StringComparison.OrdinalIgnoreCase))
                || (sample.AreaHash != 0 && _lastAreaHash != 0 && sample.AreaHash != _lastAreaHash));

            if (!_hasArea && (!string.IsNullOrEmpty(areaCode) || sample.AreaHash != 0))
            {
                _hasArea = true;
                _lastAreaCode = areaCode;
                _lastAreaHash = sample.AreaHash;
                _currentAreaSeconds = 0.0;
            }
            else if (areaChanged)
            {
                _lastAreaCode = areaCode;
                _lastAreaHash = sample.AreaHash;
                _currentAreaSeconds = 0.0;
            }

            if (_wasInGame && !switchedCharacter && dt > 0.0)
            {
                _sessionOnlineSeconds += dt;
                _totalOnlineSeconds += dt;
                if (!areaChanged)
                    _currentAreaSeconds += dt;
                _dirty = true;
            }
            _wasInGame = true;

            if (sample.Level is >= ExperienceTable.MinLevel and <= ExperienceTable.MaxLevel)
            {
                if (_lastLevel > 0 && sample.Level > _lastLevel)
                {
                    immediateSave = true;
                    _dirty = true;
                }
                _lastLevel = sample.Level;
            }

            bool xpValid = sample.HasCharacterData
                && sample.Experience >= 0
                && !(sample.Experience == 0 && (sample.Level > 1 || _lastLevel > 1));

            if (xpValid)
            {
                if (!_hasBaselineXp)
                {
                    _hasBaselineXp = true;
                    _sessionStartXp = sample.Experience;
                    _lastValidXp = sample.Experience;
                }
                else
                {
                    long delta = sample.Experience - _lastValidXp;
                    if (delta > 0)
                    {
                        _sessionXpGained += delta;
                        _totalXpGained += delta;
                        _rollingXpEvents.Enqueue((_sessionOnlineSeconds, delta));
                        _rollingXpSum += delta;
                        _lastValidXp = sample.Experience;
                        _dirty = true;
                    }
                    else if (delta < 0)
                    {
                        _sessionXpLost += -delta;
                        _lastValidXp = sample.Experience;
                        _dirty = true;
                    }
                }
            }

            PruneRollingXpWindow();

            if (sample.HasVitals)
            {
                if (sample.IsDead)
                {
                    if (_lifePhase == PlayerLifePhase.Alive)
                    {
                        _sessionDeaths++;
                        _totalDeaths++;
                        _lastDeathUtc = now;
                        _lastDeathArea = areaCode;
                        _recentDeaths.Add(new DeathEventRecord(
                            Utc: now,
                            AreaCode: areaCode,
                            Level: _lastLevel > 0 ? _lastLevel : sample.Level,
                            XpAtDeath: _hasBaselineXp ? _lastValidXp : Math.Max(0L, sample.Experience)));
                        while (_recentDeaths.Count > MaxRecentDeaths)
                            _recentDeaths.RemoveAt(0);
                        immediateSave = true;
                        _dirty = true;
                    }
                    _lifePhase = PlayerLifePhase.Dead;
                }
                else
                {
                    _lifePhase = PlayerLifePhase.Alive;
                }
            }

            if (_lastSaveUtc == DateTime.MinValue)
                _lastSaveUtc = now;

            if (!string.IsNullOrEmpty(_activeCharName)
                && (immediateSave || (_dirty && (now - _lastSaveUtc).TotalSeconds >= AutoSaveIntervalSeconds)))
            {
                SaveCurrentCharacterToStore(now);
                SaveStoreToDiskIfConfigured();
                _lastSaveUtc = now;
                _dirty = false;
            }

            _snapshot = BuildSnapshot(now);
            return _snapshot;
        }
    }

    public SessionTelemetrySnapshot ResetSession(bool includeTotals = false)
    {
        lock (_gate)
        {
            var now = _lastSampleUtc ?? DateTime.UtcNow;
            _sessionStartedUtc = now;
            _sessionStartXp = _hasBaselineXp ? _lastValidXp : 0L;
            _sessionXpGained = 0L;
            _sessionXpLost = 0L;
            _sessionDeaths = 0;
            _sessionOnlineSeconds = 0.0;
            _currentAreaSeconds = 0.0;
            _rollingXpEvents.Clear();
            _rollingXpSum = 0L;

            if (includeTotals)
            {
                _totalXpGained = 0L;
                _totalDeaths = 0;
                _totalOnlineSeconds = 0.0;
                _lastDeathUtc = null;
                _lastDeathArea = "";
                _recentDeaths.Clear();
            }

            if (!string.IsNullOrEmpty(_activeCharName))
            {
                SaveCurrentCharacterToStore(now);
                SaveStoreToDiskIfConfigured();
                _lastSaveUtc = now;
                _dirty = false;
            }

            _snapshot = BuildSnapshot(now);
            return _snapshot;
        }
    }

    public void SaveNow()
    {
        lock (_gate)
        {
            if (string.IsNullOrEmpty(_activeCharName))
                return;
            var now = _lastSampleUtc ?? DateTime.UtcNow;
            SaveCurrentCharacterToStore(now);
            SaveStoreToDiskIfConfigured();
            _lastSaveUtc = now;
            _dirty = false;
        }
    }

    private void ActivateCharacter(string characterName, DateTime now, bool isSwitch)
    {
        _activeCharName = characterName;
        if (isSwitch)
        {
            _sessionStartedUtc = now;
            _sessionXpGained = 0L;
            _sessionXpLost = 0L;
            _sessionDeaths = 0;
            _sessionOnlineSeconds = 0.0;
            _currentAreaSeconds = 0.0;
            _hasArea = false;
            _lastAreaCode = "";
            _lastAreaHash = 0;
            _rollingXpEvents.Clear();
            _rollingXpSum = 0L;
            _lastLevel = 0;
        }

        _lifePhase = PlayerLifePhase.Unknown;
        _hasBaselineXp = false;
        _sessionStartXp = 0L;
        _lastValidXp = 0L;
        _recentDeaths.Clear();

        if (_store.Characters.TryGetValue(characterName, out var rec))
        {
            _totalXpGained = Math.Max(0L, rec.TotalXpGained) + (isSwitch ? 0L : _sessionXpGained);
            _totalDeaths = Math.Max(0, rec.TotalDeaths) + (isSwitch ? 0 : _sessionDeaths);
            _totalOnlineSeconds = Math.Max(0.0, rec.TotalOnlineSeconds) + (isSwitch ? 0.0 : _sessionOnlineSeconds);
            _lastDeathUtc = rec.LastDeathUtc;
            _lastDeathArea = rec.LastDeathArea ?? "";
            if (rec.RecentDeaths is { Count: > 0 })
            {
                int start = Math.Max(0, rec.RecentDeaths.Count - MaxRecentDeaths);
                for (int i = start; i < rec.RecentDeaths.Count; i++)
                    _recentDeaths.Add(rec.RecentDeaths[i]);
            }
        }
        else
        {
            _totalXpGained = isSwitch ? 0L : _sessionXpGained;
            _totalDeaths = isSwitch ? 0 : _sessionDeaths;
            _totalOnlineSeconds = isSwitch ? 0.0 : _sessionOnlineSeconds;
            _lastDeathUtc = null;
            _lastDeathArea = "";
        }
    }

    private void PruneRollingXpWindow()
    {
        while (_rollingXpEvents.Count > 0 && (_sessionOnlineSeconds - _rollingXpEvents.Peek().OnlineSec) > RollingWindowSeconds)
        {
            var expired = _rollingXpEvents.Dequeue();
            _rollingXpSum = Math.Max(0L, _rollingXpSum - expired.XpDelta);
        }
    }

    private SessionTelemetrySnapshot BuildSnapshot(DateTime now)
    {
        bool hasData = _hasBaselineXp
            || _lastLevel > 0
            || !string.IsNullOrEmpty(_activeCharName)
            || _sessionOnlineSeconds > 0.0
            || _totalOnlineSeconds > 0.0
            || _totalDeaths > 0
            || _totalXpGained > 0L;

        long currentXp = _hasBaselineXp ? _lastValidXp : 0L;
        var prog = ExperienceTable.ComputeProgress(_lastLevel, currentXp);

        double xpPerHour = _sessionOnlineSeconds > 0.0 && _sessionXpGained > 0
            ? _sessionXpGained * 3600.0 / Math.Max(_sessionOnlineSeconds, 1.0)
            : 0.0;

        double recentSpan = Math.Min(_sessionOnlineSeconds, RollingWindowSeconds);
        double recentXpPerHour = recentSpan > 0.0 && _rollingXpSum > 0
            ? _rollingXpSum * 3600.0 / Math.Max(recentSpan, 1.0)
            : 0.0;

        double rateForEta = recentXpPerHour > 0.0 ? recentXpPerHour : xpPerHour;
        double? etaMinutes = prog.Level >= ExperienceTable.MinLevel
            && prog.Level < ExperienceTable.MaxLevel
            && prog.XpToNextLevel > 0
            && rateForEta > 0.0
            ? (prog.XpToNextLevel / rateForEta) * 60.0
            : null;

        double sessionWallSeconds = _sessionStartedUtc == DateTime.MinValue
            ? 0.0
            : Math.Max(0.0, (now - _sessionStartedUtc).TotalSeconds);

        double clientUptimeSeconds = _clientStartedUtc.HasValue
            ? Math.Max(0.0, (now - _clientStartedUtc.Value).TotalSeconds)
            : sessionWallSeconds;

        return new SessionTelemetrySnapshot(
            HasData: hasData,
            CharacterName: _activeCharName,
            Level: _lastLevel,
            CurrentXp: currentXp,
            LevelStartXp: prog.LevelStartXp,
            NextLevelXp: prog.NextLevelXp,
            XpIntoLevel: prog.XpIntoLevel,
            XpRequiredForLevel: prog.XpRequiredForLevel,
            XpToNextLevel: prog.XpToNextLevel,
            LevelProgressPct: prog.ProgressPct,
            SessionStartXp: _sessionStartXp,
            SessionXpGained: _sessionXpGained,
            SessionXpLost: _sessionXpLost,
            NetSessionXp: _sessionXpGained - _sessionXpLost,
            TotalXpGained: _totalXpGained,
            XpPerHour: xpPerHour,
            RecentXpPerHour: recentXpPerHour,
            EtaNextLevelMinutes: etaMinutes,
            SessionDeaths: _sessionDeaths,
            TotalDeaths: _totalDeaths,
            LastDeathUtc: _lastDeathUtc,
            LastDeathArea: _lastDeathArea,
            RecentDeaths: _recentDeaths.Count == 0 ? Array.Empty<DeathEventRecord>() : _recentDeaths.ToArray(),
            SessionStartedUtc: _sessionStartedUtc,
            SessionWallSeconds: sessionWallSeconds,
            SessionOnlineSeconds: _sessionOnlineSeconds,
            TotalOnlineSeconds: _totalOnlineSeconds,
            CurrentAreaSeconds: _currentAreaSeconds,
            ClientUptimeSeconds: clientUptimeSeconds,
            LifePhase: _lifePhase);
    }

    private void SaveCurrentCharacterToStore(DateTime now)
    {
        if (string.IsNullOrEmpty(_activeCharName))
            return;

        _store.Characters[_activeCharName] = new PersistedCharacterRecord
        {
            CharacterName = _activeCharName,
            LastLevel = _lastLevel,
            LastExperience = _hasBaselineXp ? _lastValidXp : 0L,
            TotalXpGained = _totalXpGained,
            TotalDeaths = _totalDeaths,
            TotalOnlineSeconds = _totalOnlineSeconds,
            LastDeathUtc = _lastDeathUtc,
            LastDeathArea = _lastDeathArea,
            RecentDeaths = new List<DeathEventRecord>(_recentDeaths),
            UpdatedUtc = now,
        };
    }

    private void SaveStoreToDiskIfConfigured()
    {
        if (string.IsNullOrEmpty(_storePath))
            return;

        string? tmpPath = null;
        try
        {
            var dir = Path.GetDirectoryName(_storePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            tmpPath = $"{_storePath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
            var json = JsonSerializer.Serialize(_store, StoreJsonOptions);
            File.WriteAllText(tmpPath, json, Encoding.UTF8);
            File.Move(tmpPath, _storePath, overwrite: true);
            tmpPath = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        finally
        {
            if (tmpPath is not null)
            {
                try { File.Delete(tmpPath); } catch { }
            }
        }
    }

    private static PersistedStore LoadStore(string? storePath)
    {
        if (string.IsNullOrEmpty(storePath) || !File.Exists(storePath))
            return new PersistedStore();

        try
        {
            var json = File.ReadAllText(storePath, Encoding.UTF8);
            var parsed = JsonSerializer.Deserialize<PersistedStore>(json, StoreJsonOptions);
            if (parsed is null)
                return new PersistedStore();

            var normalized = new PersistedStore { Version = parsed.Version > 0 ? parsed.Version : 1 };
            if (parsed.Characters is not null)
            {
                foreach (var (k, v) in parsed.Characters)
                {
                    if (!string.IsNullOrWhiteSpace(k) && v is not null)
                        normalized.Characters[k] = v;
                }
            }
            return normalized;
        }
        catch
        {
            return new PersistedStore();
        }
    }

    private static DateTime NormalizeUtc(DateTime dt) => dt.Kind switch
    {
        DateTimeKind.Utc => dt,
        DateTimeKind.Local => dt.ToUniversalTime(),
        _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc),
    };
}
