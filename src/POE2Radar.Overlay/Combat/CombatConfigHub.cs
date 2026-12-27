using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using POE2Radar.Core.BuildEngine;
using POE2Radar.Core.Combat;

namespace POE2Radar.Overlay.Combat;

/// <summary>
/// Single shared configuration, plugin registry, build registry, character-scoped persistence,
/// and per-hazard safety coordinator. Persists explicit <see cref="CombatConfigMode"/>
/// (<c>AutoRecommend</c> vs <c>ManualLocked</c>) and plugin selection per character scope across
/// host restarts so switching between Deadeye and Witch (or two same-class Witches) never leaks state.
/// </summary>
public sealed class CombatConfigHub
{
    private static readonly JsonSerializerOptions CharJson = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly object _lock = new();
    private int _configVersion = 1;
    private CombatConfigMode _mode;
    private CombatConfigSource _activeSource;
    private string _manualProfileId = "";
    private string _manualPluginName = "";
    private bool _pluginDisabled;
    private string _activeDriver = "";
    private string _activeCharacterScopeKey = "";
    private string _activeBuildProfileId = "";
    private CharacterState? _importedCharacter;
    private CharacterState? _previousImportedCharacter;
    private IReadOnlyList<CombatSkillRule>? _liveSkillBarRotation;
    private string _liveSkillBarSignature = "";
    private readonly Dictionary<(uint AreaHash, uint HazardId), DateTime> _handledHazards = new();

    public CombatProfileStore Profiles { get; }
    public CombatPluginHost Plugins { get; }
    public BuildProfileRegistry Builds { get; }
    public string ConfigRoot { get; }

    public CombatConfigHub(
        CombatProfileStore profiles,
        CombatPluginHost plugins,
        BuildProfileRegistry builds,
        string configRoot)
    {
        Profiles = profiles;
        Plugins = plugins;
        Builds = builds;
        ConfigRoot = configRoot;

        // Restore persisted mode, profile, plugin, and active character scope cleanly on cold start
        _mode = profiles.PersistedMode;
        _manualProfileId = profiles.ActiveId;
        _pluginDisabled = profiles.PersistedPluginDisabled;
        _manualPluginName = _pluginDisabled ? "" : profiles.PersistedPluginName;
        _activeSource = _mode == CombatConfigMode.ManualLocked
            ? CombatConfigSource.ManualOverride
            : CombatConfigSource.DefaultFallback;
        _activeCharacterScopeKey = profiles.PersistedCharacterScopeKey;

        if (!string.IsNullOrEmpty(_activeCharacterScopeKey))
        {
            ApplyScopedStateFromDiskLocked(_activeCharacterScopeKey);
        }
    }

    public static CombatConfigHub CreateIsolated(string rootDir)
    {
        Directory.CreateDirectory(rootDir);
        return new CombatConfigHub(
            new CombatProfileStore(Path.Combine(rootDir, "combat_profiles")),
            new CombatPluginHost(Path.Combine(rootDir, "combat_plugins")),
            new BuildProfileRegistry(Path.Combine(rootDir, "builds"), loadEmbedded: true),
            rootDir);
    }

    public int ConfigVersion { get { lock (_lock) return _configVersion; } }
    public CombatConfigMode Mode { get { lock (_lock) return _mode; } }
    public CombatConfigSource ActiveSource { get { lock (_lock) return _activeSource; } }
    public string ActivePluginName { get { lock (_lock) return _pluginDisabled ? "" : _manualPluginName; } }
    public bool PluginDisabled { get { lock (_lock) return _pluginDisabled; } }
    public string ActiveDriver { get { lock (_lock) return _activeDriver; } }
    public string ActiveCharacterScopeKey { get { lock (_lock) return _activeCharacterScopeKey; } }
    public string ActiveCharacterBuildProfileId { get { lock (_lock) return _activeBuildProfileId; } }
    public string LoadDiagnostic => Profiles.LastLoadDiagnostic;

    public CharacterState? GetImportedCharacterClone()
    {
        lock (_lock) return _importedCharacter?.Clone();
    }

    public int SetImportedCharacter(CharacterState? character)
    {
        lock (_lock)
        {
            _previousImportedCharacter = _importedCharacter?.Clone();
            _importedCharacter = character?.Clone();
            if (_importedCharacter is not null)
            {
                _importedCharacter.StateVersion = Math.Max(1, _importedCharacter.StateVersion);
                var scope = _importedCharacter.ResolveCharacterScopeKey();
                if (!string.IsNullOrEmpty(scope))
                {
                    var switched = !string.Equals(_activeCharacterScopeKey, scope, StringComparison.OrdinalIgnoreCase);
                    _activeCharacterScopeKey = scope;
                    PersistCharacterSnapshotLocked(scope, _importedCharacter);
                    if (switched)
                    {
                        _handledHazards.Clear();
                        ActivateCharacterBindingLocked(scope, _importedCharacter);
                    }
                    else if (!string.IsNullOrWhiteSpace(_importedCharacter.ProfileId))
                    {
                        _activeBuildProfileId = _importedCharacter.ProfileId;
                    }
                }
            }
            return _importedCharacter?.StateVersion ?? 0;
        }
    }

    /// <summary>
    /// Explicitly activates or creates an isolated character scope. Never copies another character's
    /// manual locks, plugins, rotation, passives, or milestones.
    /// </summary>
    public int SwitchCharacter(CharacterState character, string? combatProfileId = null, string? buildProfileId = null, bool lockManual = false)
    {
        ArgumentNullException.ThrowIfNull(character);
        lock (_lock)
        {
            var scope = character.ResolveCharacterScopeKey();
            if (string.IsNullOrEmpty(scope))
                throw new InvalidOperationException("Character must specify a stable non-empty CharacterId for isolated switching.");

            _handledHazards.Clear();
            _previousImportedCharacter = null;
            _activeCharacterScopeKey = scope;
            _importedCharacter = character.Clone();
            _importedCharacter.StateVersion = Math.Max(1, _importedCharacter.StateVersion);
            if (!string.IsNullOrWhiteSpace(buildProfileId))
                _importedCharacter.ProfileId = buildProfileId.Trim();

            PersistCharacterSnapshotLocked(scope, _importedCharacter);
            var existing = Profiles.GetCharacterBinding(scope);
            if (existing is not null && string.IsNullOrWhiteSpace(combatProfileId) && !lockManual)
            {
                ApplyBindingLocked(existing);
                Profiles.SaveActiveCharacterScope(scope);
            }
            else
            {
                var defCombat = !string.IsNullOrWhiteSpace(combatProfileId)
                    ? combatProfileId.Trim()
                    : InferDefaultCombatProfileForCharacter(_importedCharacter);
                var defBuild = !string.IsNullOrWhiteSpace(_importedCharacter.ProfileId)
                    ? _importedCharacter.ProfileId
                    : InferDefaultBuildProfileForCharacter(_importedCharacter);
                var binding = new CombatProfileStore.CharacterCombatBinding
                {
                    CombatProfileId = defCombat,
                    BuildProfileId = defBuild,
                    Mode = lockManual ? CombatConfigMode.ManualLocked : CombatConfigMode.AutoRecommend,
                    ActivePluginName = "",
                    PluginDisabled = true,
                };
                Profiles.SaveCharacterBinding(scope, binding, setActiveScope: true);
                ApplyBindingLocked(binding);
            }

            _configVersion++;
            return _importedCharacter.StateVersion;
        }
    }

    /// <summary>
    /// Restores a previously persisted character scope (snapshot + combat/build/plugin binding) by scope key.
    /// </summary>
    public bool SwitchCharacterByScope(string scopeKey)
    {
        if (string.IsNullOrWhiteSpace(scopeKey)) return false;
        lock (_lock)
        {
            var clean = scopeKey.Trim();
            var loaded = LoadCharacterSnapshotLocked(clean);
            var binding = Profiles.GetCharacterBinding(clean);
            if (loaded is null && binding is null) return false;

            _handledHazards.Clear();
            _previousImportedCharacter = null;
            _activeCharacterScopeKey = clean;
            _importedCharacter = loaded;
            if (binding is not null)
                ApplyBindingLocked(binding);
            else if (loaded is not null)
                ActivateCharacterBindingLocked(clean, loaded);
            Profiles.SaveActiveCharacterScope(clean);
            _configVersion++;
            return true;
        }
    }

    public void ClearCharacterScope()
    {
        lock (_lock)
        {
            _activeCharacterScopeKey = "";
            _activeBuildProfileId = "";
            _importedCharacter = null;
            _previousImportedCharacter = null;
            _handledHazards.Clear();
            _mode = Profiles.PersistedMode;
            _manualProfileId = Profiles.ActiveId;
            _pluginDisabled = Profiles.PersistedPluginDisabled;
            _manualPluginName = _pluginDisabled ? "" : Profiles.PersistedPluginName;
            _activeSource = _mode == CombatConfigMode.ManualLocked
                ? CombatConfigSource.ManualOverride
                : CombatConfigSource.DefaultFallback;
            Profiles.SaveActiveCharacterScope("");
            _configVersion++;
        }
    }

    public CharacterState? RollbackImportedCharacter()
    {
        lock (_lock)
        {
            if (_previousImportedCharacter is null) return null;
            _importedCharacter = _previousImportedCharacter.Clone();
            _previousImportedCharacter = null;
            var scope = _importedCharacter.ResolveCharacterScopeKey();
            if (!string.IsNullOrEmpty(scope))
                PersistCharacterSnapshotLocked(scope, _importedCharacter);
            return _importedCharacter.Clone();
        }
    }

    public CombatStrategyProfile ResolveActiveProfile(out int version, out CombatConfigSource source)
    {
        lock (_lock)
        {
            version = _configVersion;
            source = _activeSource;
            var p = !string.IsNullOrWhiteSpace(_manualProfileId)
                ? (Profiles.Get(_manualProfileId) ?? Profiles.GetActive())
                : Profiles.GetActive();
            CombatProfileStore.NormalizeProfile(p);
            if (_pluginDisabled)
                p.CustomPluginName = "";
            else if (!string.IsNullOrWhiteSpace(_manualPluginName))
                p.CustomPluginName = _manualPluginName;
            if (_liveSkillBarRotation is { Count: > 0 })
                p.Rotation = _liveSkillBarRotation.Select(CloneSkillRule).ToList();
            return p;
        }
    }

    public CombatStrategyProfile UpdateActiveProfile(Action<CombatStrategyProfile> mutate, out int version)
    {
        ArgumentNullException.ThrowIfNull(mutate);
        lock (_lock)
        {
            var profileId = !string.IsNullOrWhiteSpace(_manualProfileId) ? _manualProfileId : Profiles.ActiveId;
            var profile = CombatProfileStore.NormalizeProfile(Profiles.Get(profileId) ?? Profiles.GetActive());
            mutate(profile);
            var saved = Profiles.Save(profile);
            _configVersion++;
            version = _configVersion;
            return saved;
        }
    }

    public bool SetLiveSkillBarRotation(IReadOnlyList<CombatSkillRule>? rotation, string signature)
    {
        signature ??= "";
        lock (_lock)
        {
            if (rotation is null || rotation.Count == 0)
            {
                if (_liveSkillBarRotation is null) return false;
                _liveSkillBarRotation = null;
                _liveSkillBarSignature = "";
                _configVersion++;
                return true;
            }
            if (string.Equals(_liveSkillBarSignature, signature, StringComparison.Ordinal)
                && _liveSkillBarRotation is { Count: > 0 })
                return false;

            _liveSkillBarRotation = rotation.Select(CloneSkillRule).ToList();
            _liveSkillBarSignature = signature;
            _configVersion++;
            return true;
        }
    }

    private static CombatSkillRule CloneSkillRule(CombatSkillRule r) => new()
    {
        Name = r.Name,
        Key = r.Key,
        Role = r.Role,
        CooldownMs = r.CooldownMs,
        MinManaPct = r.MinManaPct,
        MinTargets = r.MinTargets,
        MaxRange = r.MaxRange,
        HoldMs = r.HoldMs,
        Priority = r.Priority,
        BossOrRareOnly = r.BossOrRareOnly,
        CastWhileMoving = r.CastWhileMoving,
        Enabled = r.Enabled,
        DeliveryKind = r.DeliveryKind,
        AimMode = r.AimMode,
        ProjectileSpeed = r.ProjectileSpeed,
        SynergyGroup = r.SynergyGroup,
        SynergyRole = r.SynergyRole,
        SynergyMinSetups = r.SynergyMinSetups,
        SynergyMaxSetups = r.SynergyMaxSetups,
        SynergyExpiryMs = r.SynergyExpiryMs,
        SynergyMinDist = r.SynergyMinDist,
        SynergyMaxDist = r.SynergyMaxDist,
        RequiresTargetFrozen = r.RequiresTargetFrozen,
        SynergyFallbackKey = r.SynergyFallbackKey,
        SkillCategory = r.SkillCategory,
        RequiresMinionSacrifice = r.RequiresMinionSacrifice,
        RequiresCorpse = r.RequiresCorpse,
        MinAliveMinions = r.MinAliveMinions,
        DoNotRecastWhilePersistentActive = r.DoNotRecastWhilePersistentActive,
    };

    public bool SetMode(CombatConfigMode mode)
    {
        lock (_lock)
        {
            _mode = mode;
            _activeSource = mode == CombatConfigMode.ManualLocked
                ? CombatConfigSource.ManualOverride
                : CombatConfigSource.DefaultFallback;
            PersistActiveOrScopedStateLocked();
            _configVersion++;
            return true;
        }
    }

    public bool SetManualProfile(string profileId, CombatConfigMode mode = CombatConfigMode.ManualLocked)
    {
        lock (_lock)
        {
            if (Profiles.Get(profileId) is null) return false;
            _manualProfileId = profileId.Trim();
            _mode = mode;
            _activeSource = mode == CombatConfigMode.ManualLocked
                ? CombatConfigSource.ManualOverride
                : CombatConfigSource.DefaultFallback;
            PersistActiveOrScopedStateLocked();
            _configVersion++;
            return true;
        }
    }

    public (bool Ok, string Error, string FileName) SetManualPlugin(string? pluginFileName)
    {
        var name = (pluginFileName ?? "").Trim();
        if (string.IsNullOrEmpty(name))
        {
            lock (_lock)
            {
                _manualPluginName = "";
                _pluginDisabled = true;
                PersistActiveOrScopedStateLocked();
                _configVersion++;
            }
            return (true, "", "");
        }
        var found = Plugins.List().FirstOrDefault(p => string.Equals(p.FileName, name, StringComparison.OrdinalIgnoreCase));
        if (found is null || !found.Valid)
            return (false, found?.LastError ?? "plugin_not_found", name);
        lock (_lock)
        {
            _manualPluginName = found.FileName;
            _pluginDisabled = false;
            _mode = CombatConfigMode.ManualLocked;
            _activeSource = CombatConfigSource.ManualOverride;
            PersistActiveOrScopedStateLocked();
            _configVersion++;
        }
        return (true, "", found.FileName);
    }

    private void PersistActiveOrScopedStateLocked()
    {
        if (!string.IsNullOrEmpty(_activeCharacterScopeKey))
        {
            var binding = new CombatProfileStore.CharacterCombatBinding
            {
                CombatProfileId = _manualProfileId,
                BuildProfileId = _activeBuildProfileId,
                Mode = _mode,
                ActivePluginName = _pluginDisabled ? "" : _manualPluginName,
                PluginDisabled = _pluginDisabled,
            };
            Profiles.SaveCharacterBinding(_activeCharacterScopeKey, binding, setActiveScope: true);
        }
        else
        {
            Profiles.SaveActiveState(_manualProfileId, _mode, _manualPluginName, _pluginDisabled);
        }
    }

    private void ApplyScopedStateFromDiskLocked(string scopeKey)
    {
        _importedCharacter = LoadCharacterSnapshotLocked(scopeKey);
        var binding = Profiles.GetCharacterBinding(scopeKey);
        if (binding is not null)
        {
            ApplyBindingLocked(binding);
        }
        else if (_importedCharacter is not null)
        {
            ActivateCharacterBindingLocked(scopeKey, _importedCharacter);
        }
    }

    private void ActivateCharacterBindingLocked(string scopeKey, CharacterState ch)
    {
        var existing = Profiles.GetCharacterBinding(scopeKey);
        if (existing is not null)
        {
            ApplyBindingLocked(existing);
            Profiles.SaveActiveCharacterScope(scopeKey);
            return;
        }
        var binding = new CombatProfileStore.CharacterCombatBinding
        {
            CombatProfileId = InferDefaultCombatProfileForCharacter(ch),
            BuildProfileId = !string.IsNullOrWhiteSpace(ch.ProfileId) ? ch.ProfileId : InferDefaultBuildProfileForCharacter(ch),
            Mode = CombatConfigMode.AutoRecommend,
            ActivePluginName = "",
            PluginDisabled = true,
        };
        Profiles.SaveCharacterBinding(scopeKey, binding, setActiveScope: true);
        ApplyBindingLocked(binding);
    }

    private void ApplyBindingLocked(CombatProfileStore.CharacterCombatBinding binding)
    {
        if (!string.IsNullOrWhiteSpace(binding.CombatProfileId) && Profiles.Get(binding.CombatProfileId) is not null)
            _manualProfileId = binding.CombatProfileId;
        else
            _manualProfileId = "deadeye_ranged_kite";
        _activeBuildProfileId = binding.BuildProfileId ?? "";
        _mode = binding.Mode;
        _pluginDisabled = binding.PluginDisabled;
        _manualPluginName = binding.PluginDisabled ? "" : (binding.ActivePluginName ?? "");
        _activeSource = _mode == CombatConfigMode.ManualLocked
            ? CombatConfigSource.ManualOverride
            : CombatConfigSource.DefaultFallback;
    }

    private static string InferDefaultCombatProfileForCharacter(CharacterState ch)
    {
        if (ch.ProfileId.Contains("witch_minion", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ch.ClassName, "Witch", StringComparison.OrdinalIgnoreCase))
            return "witch_minion_safe";
        if (string.Equals(ch.ClassName, "Sorceress", StringComparison.OrdinalIgnoreCase))
            return "sorceress_spell_kite";
        if (string.Equals(ch.ClassName, "Warrior", StringComparison.OrdinalIgnoreCase))
            return "warrior_melee_slam";
        if (string.Equals(ch.ClassName, "Monk", StringComparison.OrdinalIgnoreCase))
            return "monk_agile_striker";
        return "deadeye_ranged_kite";
    }

    private static string InferDefaultBuildProfileForCharacter(CharacterState ch)
    {
        if (string.Equals(ch.ClassName, "Witch", StringComparison.OrdinalIgnoreCase))
            return "witch_minion_leveling";
        if (string.Equals(ch.ClassName, "Monk", StringComparison.OrdinalIgnoreCase))
            return "monk_hollow_palm_cold";
        return "deadeye_leveling";
    }

    private string CharacterSnapshotPath(string scopeKey)
    {
        var dir = Path.Combine(ConfigRoot, "characters");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, $"{scopeKey}.json");
    }

    private void PersistCharacterSnapshotLocked(string scopeKey, CharacterState ch)
    {
        try
        {
            var path = CharacterSnapshotPath(scopeKey);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(ch, CharJson), Encoding.UTF8);
            File.Move(tmp, path, overwrite: true);
        }
        catch { }
    }

    private CharacterState? LoadCharacterSnapshotLocked(string scopeKey)
    {
        try
        {
            var path = CharacterSnapshotPath(scopeKey);
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<CharacterState>(File.ReadAllText(path, Encoding.UTF8), CharJson);
        }
        catch { return null; }
    }

    public void NotifyProfileSaved(string profileId)
    {
        lock (_lock)
        {
            if (string.Equals(profileId, Profiles.ActiveId, StringComparison.OrdinalIgnoreCase))
            {
                _mode = CombatConfigMode.ManualLocked;
                _activeSource = CombatConfigSource.ManualOverride;
                Profiles.SaveActiveState(Profiles.ActiveId, _mode, _manualPluginName, _pluginDisabled);
            }
            _configVersion++;
        }
    }

    public bool TryAcquireDriver(string driverName, out string currentOwner)
    {
        lock (_lock)
        {
            if (!string.IsNullOrEmpty(_activeDriver)
                && !string.Equals(_activeDriver, driverName, StringComparison.OrdinalIgnoreCase))
            {
                currentOwner = _activeDriver;
                return false;
            }
            _activeDriver = driverName;
            currentOwner = driverName;
            return true;
        }
    }

    public void ReleaseDriver(string driverName)
    {
        lock (_lock)
        {
            if (string.Equals(_activeDriver, driverName, StringComparison.OrdinalIgnoreCase))
                _activeDriver = "";
        }
    }

    /// <summary>
    /// Marks a specific <paramref name="hazardId"/> in <paramref name="areaHash"/> as handled by
    /// the unified combat service so host fallback does not double-consume the exact same threat.
    /// </summary>
    public void MarkCombatHazardHandled(uint areaHash, uint hazardId, DateTime utcNow)
    {
        if (hazardId == 0) return;
        lock (_lock)
        {
            _handledHazards[(areaHash, hazardId)] = utcNow;
            PruneHandledHazardsLocked(utcNow);
        }
    }

    /// <summary>
    /// Checks whether the specific <paramref name="hazardId"/> in <paramref name="areaHash"/> was
    /// already handled within <paramref name="windowMs"/>. Distinct hazard IDs or hazards in a
    /// different zone (<paramref name="areaHash"/>) are NEVER swallowed.
    /// </summary>
    public bool WasHazardHandledRecently(uint areaHash, uint hazardId, DateTime utcNow, int windowMs = 650)
    {
        if (hazardId == 0) return false;
        lock (_lock)
        {
            PruneHandledHazardsLocked(utcNow);
            if (!_handledHazards.TryGetValue((areaHash, hazardId), out var handledAt))
                return false;
            var elapsed = (utcNow - handledAt).TotalMilliseconds;
            return elapsed >= 0 && elapsed < windowMs;
        }
    }

    public void ClearTransientSafetyState(uint? areaHashOnly = null)
    {
        lock (_lock)
        {
            if (areaHashOnly is null)
            {
                _handledHazards.Clear();
                return;
            }
            var toRemove = _handledHazards.Keys.Where(k => k.AreaHash == areaHashOnly.Value).ToList();
            foreach (var k in toRemove) _handledHazards.Remove(k);
        }
    }

    private void PruneHandledHazardsLocked(DateTime utcNow)
    {
        if (_handledHazards.Count <= 32) return;
        var stale = _handledHazards.Where(kv => (utcNow - kv.Value).TotalMilliseconds > 5000).Select(kv => kv.Key).ToList();
        foreach (var k in stale) _handledHazards.Remove(k);
    }
}
