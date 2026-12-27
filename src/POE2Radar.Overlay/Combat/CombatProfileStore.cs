using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using POE2Radar.Core.Combat;

namespace POE2Radar.Overlay.Combat;

/// <summary>
/// Persists class/archetype <see cref="CombatStrategyProfile"/> JSON files under <c>config/combat_profiles/</c>
/// alongside active profile selection. Ships 5 built-in presets and supports full user CRUD.
/// </summary>
public sealed class CombatProfileStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public sealed class CharacterCombatBinding
    {
        public string CombatProfileId { get; set; } = "";
        public string BuildProfileId { get; set; } = "";
        public CombatConfigMode Mode { get; set; } = CombatConfigMode.AutoRecommend;
        public string ActivePluginName { get; set; } = "";
        public bool PluginDisabled { get; set; } = true;

        public CharacterCombatBinding Clone() => new()
        {
            CombatProfileId = CombatProfileId,
            BuildProfileId = BuildProfileId,
            Mode = Mode,
            ActivePluginName = ActivePluginName,
            PluginDisabled = PluginDisabled,
        };
    }

    private sealed class ActiveConfigFile
    {
        public string ActiveId { get; set; } = "deadeye_ranged_kite";
        public CombatConfigMode? Mode { get; set; }
        public string? ActivePluginName { get; set; }
        public bool? PluginDisabled { get; set; }
        public int? SchemaVersion { get; set; }
        public string? ActiveCharacterScopeKey { get; set; }
        public Dictionary<string, CharacterCombatBinding>? CharacterBindings { get; set; }
    }

    private readonly object _lock = new();
    private readonly string _dir;
    private readonly string _activeFile;
    private readonly Dictionary<string, CombatStrategyProfile> _profiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CharacterCombatBinding> _characterBindings = new(StringComparer.OrdinalIgnoreCase);
    private string _activeId = "deadeye_ranged_kite";
    private CombatConfigMode _mode = CombatConfigMode.AutoRecommend;
    private string _activePluginName = "";
    private bool _pluginDisabled;
    private string _activeCharacterScopeKey = "";

    public string DirectoryPath => _dir;
    public string LastLoadDiagnostic { get; private set; } = "";
    public CombatConfigMode PersistedMode { get { lock (_lock) return _mode; } }
    public string PersistedPluginName { get { lock (_lock) return _activePluginName; } }
    public bool PersistedPluginDisabled { get { lock (_lock) return _pluginDisabled; } }
    public string PersistedCharacterScopeKey { get { lock (_lock) return _activeCharacterScopeKey; } }

    public CombatProfileStore(string directoryPath)
    {
        _dir = directoryPath;
        _activeFile = Path.Combine(_dir, "_active.json");
        Directory.CreateDirectory(_dir);
        Reload();
    }

    public void Reload()
    {
        lock (_lock)
        {
            _profiles.Clear();
            foreach (var preset in CombatStrategyProfile.CreateBuiltInPresets())
                _profiles[preset.Id] = preset;

            if (Directory.Exists(_dir))
            {
                foreach (var file in Directory.GetFiles(_dir, "*.json"))
                {
                    var name = Path.GetFileName(file);
                    if (name.StartsWith('_')) continue;
                    try
                    {
                        var text = File.ReadAllText(file, Encoding.UTF8);
                        var parsed = JsonSerializer.Deserialize<CombatStrategyProfile>(text, Json);
                        if (parsed is not null && !string.IsNullOrWhiteSpace(parsed.Id))
                            _profiles[parsed.Id] = NormalizeProfile(parsed);
                    }
                    catch { }
                }
            }

            LastLoadDiagnostic = "";
            _mode = CombatConfigMode.AutoRecommend;
            _activePluginName = "";
            _pluginDisabled = false;
            _activeCharacterScopeKey = "";
            _characterBindings.Clear();

            if (File.Exists(_activeFile))
            {
                try
                {
                    var rawActive = File.ReadAllText(_activeFile, Encoding.UTF8);
                    var doc = JsonSerializer.Deserialize<ActiveConfigFile>(rawActive, Json);
                    if (doc is null)
                    {
                        LastLoadDiagnostic = "corrupt_active_file_null_fallback";
                    }
                    else
                    {
                        if (!string.IsNullOrWhiteSpace(doc.ActiveId) && _profiles.ContainsKey(doc.ActiveId))
                            _activeId = doc.ActiveId;
                        else if (!string.IsNullOrWhiteSpace(doc.ActiveId))
                            LastLoadDiagnostic = $"missing_active_profile_fallback:{doc.ActiveId}";

                        if (doc.Mode.HasValue)
                        {
                            _mode = doc.Mode.Value;
                            _activePluginName = doc.ActivePluginName ?? "";
                            _pluginDisabled = doc.PluginDisabled ?? string.IsNullOrEmpty(_activePluginName);
                        }
                        else
                        {
                            // Legacy v1 file only has {"activeId": "..."}: preserve selection in AutoRecommend without enabling unrequested plugins
                            _mode = CombatConfigMode.AutoRecommend;
                            _activePluginName = "";
                            _pluginDisabled = true;
                            if (string.IsNullOrEmpty(LastLoadDiagnostic))
                                LastLoadDiagnostic = "migrated_legacy_active_v1";
                        }

                        _activeCharacterScopeKey = (doc.ActiveCharacterScopeKey ?? "").Trim();
                        if (doc.CharacterBindings is not null)
                        {
                            foreach (var (k, v) in doc.CharacterBindings)
                            {
                                if (!string.IsNullOrWhiteSpace(k) && v is not null)
                                    _characterBindings[k.Trim()] = v.Clone();
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    // Never overwrite corrupt file; keep original on disk and record clear fallback reason
                    LastLoadDiagnostic = $"corrupt_active_file_fallback:{ex.GetType().Name}";
                }
            }
            else
            {
                LastLoadDiagnostic = "missing_active_file_using_default";
            }

            if (!_profiles.ContainsKey(_activeId))
                _activeId = _profiles.Keys.FirstOrDefault() ?? "deadeye_ranged_kite";
        }
    }

    private static CombatStrategyProfile Clone(CombatStrategyProfile p)
        => NormalizeProfile(JsonSerializer.Deserialize<CombatStrategyProfile>(JsonSerializer.Serialize(p, Json), Json) ?? p);

    public static List<string> NormalizeItemList(IEnumerable<string>? items)
    {
        var result = new List<string>();
        if (items is null) return result;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in items)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var trimmed = raw.Trim();
            if (seen.Add(trimmed))
                result.Add(trimmed);
        }
        return result;
    }

    public static CombatStrategyProfile NormalizeProfile(CombatStrategyProfile p)
    {
        p.Range ??= new();
        p.Evasion ??= new();
        p.Flasks ??= new();
        p.Flasks.UtilityFlasks ??= new();
        p.Progression ??= new();
        p.Automation ??= new();
        p.Automation.LootWhitelist = NormalizeItemList(p.Automation.LootWhitelist);
        p.Automation.LootBlacklist = NormalizeItemList(p.Automation.LootBlacklist);
        p.Rotation ??= new();
        return p;
    }

    public IReadOnlyList<CombatStrategyProfile> List()
    {
        lock (_lock)
            return _profiles.Values
                .OrderByDescending(p => p.IsBuiltIn)
                .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Select(Clone)
                .ToList();
    }

    public CombatStrategyProfile? Get(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        lock (_lock)
            return _profiles.TryGetValue(id.Trim(), out var p) ? Clone(p) : null;
    }

    public CombatStrategyProfile GetActive()
    {
        lock (_lock)
        {
            if (_profiles.TryGetValue(_activeId, out var p)) return Clone(p);
            return Clone(_profiles.Values.First());
        }
    }

    public string ActiveId
    {
        get { lock (_lock) return _activeId; }
    }

    public bool SetActive(string id) => SaveActiveState(id, _mode, _activePluginName, _pluginDisabled);

    public bool SaveActiveState(string? activeId, CombatConfigMode mode, string? activePluginName, bool pluginDisabled)
    {
        lock (_lock)
        {
            var nextId = string.IsNullOrWhiteSpace(activeId) ? _activeId : activeId.Trim();
            if (!_profiles.ContainsKey(nextId)) return false;
            _activeId = nextId;
            _mode = mode;
            _activePluginName = pluginDisabled ? "" : (activePluginName ?? "").Trim();
            _pluginDisabled = pluginDisabled;
            var payload = new ActiveConfigFile
            {
                ActiveId = _activeId,
                Mode = _mode,
                ActivePluginName = _activePluginName,
                PluginDisabled = _pluginDisabled,
                SchemaVersion = _characterBindings.Count > 0 || !string.IsNullOrEmpty(_activeCharacterScopeKey) ? 3 : 2,
                ActiveCharacterScopeKey = string.IsNullOrEmpty(_activeCharacterScopeKey) ? null : _activeCharacterScopeKey,
                CharacterBindings = _characterBindings.Count > 0
                    ? _characterBindings.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase)
                    : null,
            };
            WriteAtomic(_activeFile, JsonSerializer.Serialize(payload, Json));
            return true;
        }
    }

    public CharacterCombatBinding? GetCharacterBinding(string? scopeKey)
    {
        if (string.IsNullOrWhiteSpace(scopeKey)) return null;
        lock (_lock)
            return _characterBindings.TryGetValue(scopeKey.Trim(), out var b) ? b.Clone() : null;
    }

    public void SaveCharacterBinding(string scopeKey, CharacterCombatBinding binding, bool setActiveScope = true)
    {
        if (string.IsNullOrWhiteSpace(scopeKey)) return;
        lock (_lock)
        {
            var key = scopeKey.Trim();
            _characterBindings[key] = binding.Clone();
            if (setActiveScope) _activeCharacterScopeKey = key;
            PersistActiveLocked();
        }
    }

    public void SaveActiveCharacterScope(string? scopeKey)
    {
        lock (_lock)
        {
            _activeCharacterScopeKey = (scopeKey ?? "").Trim();
            PersistActiveLocked();
        }
    }

    private void PersistActiveLocked()
    {
        var payload = new ActiveConfigFile
        {
            ActiveId = _activeId,
            Mode = _mode,
            ActivePluginName = _activePluginName,
            PluginDisabled = _pluginDisabled,
            SchemaVersion = 3,
            ActiveCharacterScopeKey = string.IsNullOrEmpty(_activeCharacterScopeKey) ? null : _activeCharacterScopeKey,
            CharacterBindings = _characterBindings.Count > 0
                ? _characterBindings.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase)
                : null,
        };
        WriteAtomic(_activeFile, JsonSerializer.Serialize(payload, Json));
    }

    public CombatStrategyProfile Save(CombatStrategyProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var copy = Clone(profile);
        var safeId = SanitizeId(string.IsNullOrWhiteSpace(copy.Id) ? copy.Name : copy.Id);
        if (string.IsNullOrWhiteSpace(safeId))
            safeId = "custom_" + Guid.NewGuid().ToString("N")[..6];
        copy.Id = safeId;

        // Protect LMB from ever being accidentally saved as a basic skill key when ranged forbids close-in
        if (copy.Range.ForbidRollIntoMonsters && copy.Rotation is { Count: > 0 })
        {
            foreach (var r in copy.Rotation)
            {
                if (r.Role.Equals("basic", StringComparison.OrdinalIgnoreCase)
                    && r.Key.Equals("LMB", StringComparison.OrdinalIgnoreCase))
                    r.Key = "T";
            }
        }

        lock (_lock)
        {
            _profiles[copy.Id] = copy;
            var path = Path.Combine(_dir, copy.Id + ".json");
            WriteAtomic(path, JsonSerializer.Serialize(copy, Json));
            return Clone(copy);
        }
    }

    public bool Delete(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        var clean = SanitizeId(id);
        lock (_lock)
        {
            if (!_profiles.TryGetValue(clean, out var existing) || existing.IsBuiltIn)
                return false;
            _profiles.Remove(clean);
            var path = Path.Combine(_dir, clean + ".json");
            if (File.Exists(path)) File.Delete(path);
            if (string.Equals(_activeId, clean, StringComparison.OrdinalIgnoreCase))
            {
                _activeId = _profiles.Keys.FirstOrDefault() ?? "deadeye_ranged_kite";
                WriteAtomic(_activeFile, JsonSerializer.Serialize(new { activeId = _activeId }, Json));
            }
            return true;
        }
    }

    private static string SanitizeId(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw.Trim())
        {
            if (char.IsLetterOrDigit(ch) || ch is '_' or '-')
                sb.Append(char.ToLowerInvariant(ch));
            else if (ch == ' ')
                sb.Append('_');
        }
        return sb.ToString();
    }

    private static void WriteAtomic(string path, string content)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, content, Encoding.UTF8);
        File.Move(tmp, path, overwrite: true);
    }
}
