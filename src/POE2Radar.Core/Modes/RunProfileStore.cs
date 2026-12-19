using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using POE2Radar.Core.BuildEngine;

namespace POE2Radar.Core.Modes;

public sealed class RunProfileStore
{
    public const string ActiveSelectionFileName = "active_selection.json";
    public const string DeletedPresetsFileName = "deleted_presets.json";

    public const string PresetCampaignId = "preset_deadeye_campaign";
    public const string PresetEndgameExpeditionId = "preset_deadeye_endgame_expedition";
    public const string PresetEndgameBreachId = "preset_deadeye_endgame_breach";
    public const string PresetEndgameHybridId = "preset_deadeye_endgame_hybrid";

    private static readonly Regex IdRegex = new("^[a-z0-9][a-z0-9_-]{1,63}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly HashSet<string> BuiltInPresetIds = new(StringComparer.OrdinalIgnoreCase)
    {
        PresetCampaignId,
        PresetEndgameExpeditionId,
        PresetEndgameBreachId,
        PresetEndgameHybridId
    };

    private readonly object _sync = new();
    private readonly string _storageDir;
    private readonly BuildProfileRegistry _buildRegistry;
    private readonly Dictionary<string, RunProfile> _profiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<CorruptedProfileFileInfo> _corruptedFiles = new();
    private readonly HashSet<string> _deletedPresets = new(StringComparer.OrdinalIgnoreCase);
    private string? _activeProfileId;

    public RunProfileStore(string? storageDir, BuildProfileRegistry buildRegistry)
    {
        ArgumentNullException.ThrowIfNull(buildRegistry);

        _storageDir = string.IsNullOrWhiteSpace(storageDir)
            ? Path.Combine(Directory.GetCurrentDirectory(), "config", "run-profiles")
            : storageDir;
        _buildRegistry = buildRegistry;

        LoadAndEnsurePresets();
    }

    public string StorageDirectory => _storageDir;

    public static bool IsValidProfileId(string? id)
    {
        if (string.IsNullOrEmpty(id))
            return false;

        return IdRegex.IsMatch(id);
    }

    public static bool IsBuiltInPresetId(string? id)
    {
        return !string.IsNullOrWhiteSpace(id) && BuiltInPresetIds.Contains(id.Trim());
    }

    public void Reload()
    {
        lock (_sync)
        {
            LoadAndEnsurePresetsLocked();
        }
    }

    public IReadOnlyList<RunProfile> List()
    {
        lock (_sync)
        {
            return _profiles.Values
                .OrderByDescending(p => p.IsPreset)
                .ThenBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
                .Select(p => p.Clone())
                .ToList();
        }
    }

    public RunProfile? Get(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;

        lock (_sync)
        {
            return _profiles.TryGetValue(id.Trim(), out var profile) ? profile.Clone() : null;
        }
    }

    public IReadOnlyList<CorruptedProfileFileInfo> GetCorruptedFiles()
    {
        lock (_sync)
        {
            return _corruptedFiles.ToList();
        }
    }

    public string? GetActiveProfileId()
    {
        lock (_sync)
        {
            return _activeProfileId;
        }
    }

    public RunProfileValidationResult SetActiveProfileId(string? id)
    {
        var trimmed = id?.Trim() ?? "";
        lock (_sync)
        {
            if (string.IsNullOrEmpty(trimmed) || !_profiles.ContainsKey(trimmed))
            {
                return new RunProfileValidationResult(
                    false,
                    [
                        new FieldValidationError(
                            "activeProfileId",
                            "not_found",
                            $"Run profile '{trimmed}' does not exist.",
                            $"运行方案 '{trimmed}' 不存在。")
                    ]);
            }

            _activeProfileId = _profiles[trimmed].Id;
            SaveActiveSelectionLocked();
            return new RunProfileValidationResult(true, []);
        }
    }

    public RunProfileValidationResult Validate(
        RunProfile? profile,
        bool checkDuplicateId = false,
        string? ignoreIdForDuplicate = null)
    {
        lock (_sync)
        {
            return ValidateLocked(profile, checkDuplicateId, ignoreIdForDuplicate);
        }
    }

    public (RunProfileValidationResult Validation, RunProfile? Profile) CreateOrUpdate(RunProfile profile, bool isCreate = false)
    {
        lock (_sync)
        {
            var validation = ValidateLocked(profile, checkDuplicateId: isCreate, ignoreIdForDuplicate: null);
            if (!validation.Valid)
                return (validation, null);

            var normalized = NormalizeProfileForSave(profile);
            var fullPath = GetSafeProfilePath(normalized.Id);
            var json = JsonSerializer.Serialize(normalized, ModeJson.SerializerOptions);
            WriteFileAtomic(fullPath, json);

            _profiles[normalized.Id] = normalized;
            if (_deletedPresets.Remove(normalized.Id))
                SaveDeletedPresetsLocked();

            if (string.IsNullOrWhiteSpace(_activeProfileId) || !_profiles.ContainsKey(_activeProfileId))
            {
                _activeProfileId = normalized.Id;
                SaveActiveSelectionLocked();
            }

            return (validation, normalized.Clone());
        }
    }

    public (RunProfileValidationResult Validation, RunProfile? Profile) Duplicate(string sourceId, string? newName = null)
    {
        lock (_sync)
        {
            var trimmedSource = sourceId?.Trim() ?? "";
            if (!_profiles.TryGetValue(trimmedSource, out var source))
            {
                return (
                    new RunProfileValidationResult(
                        false,
                        [
                            new FieldValidationError(
                                "sourceId",
                                "not_found",
                                $"Source run profile '{trimmedSource}' was not found.",
                                $"未找到源运行方案 '{trimmedSource}'。")
                        ]),
                    null);
            }

            var copy = source.Clone();
            copy.Id = GenerateUniqueCopyIdLocked(source.Id);
            copy.IsPreset = false;
            copy.UpdatedAtUtc = DateTime.UtcNow;

            if (!string.IsNullOrWhiteSpace(newName))
            {
                copy.Name = newName.Trim();
            }
            else
            {
                const string suffix = " (Copy)";
                var baseName = source.Name.Trim();
                if (baseName.Length + suffix.Length > 80)
                    baseName = baseName[..(80 - suffix.Length)].TrimEnd();
                copy.Name = baseName + suffix;
            }

            var validation = ValidateLocked(copy, checkDuplicateId: true, ignoreIdForDuplicate: null);
            if (!validation.Valid)
                return (validation, null);

            var fullPath = GetSafeProfilePath(copy.Id);
            var json = JsonSerializer.Serialize(copy, ModeJson.SerializerOptions);
            WriteFileAtomic(fullPath, json);

            _profiles[copy.Id] = copy;
            return (validation, copy.Clone());
        }
    }

    public (RunProfileValidationResult Validation, RunProfile? Profile) Rename(string id, string newName)
    {
        lock (_sync)
        {
            var trimmedId = id?.Trim() ?? "";
            if (!_profiles.TryGetValue(trimmedId, out var existing))
            {
                return (
                    new RunProfileValidationResult(
                        false,
                        [
                            new FieldValidationError(
                                "id",
                                "not_found",
                                $"Run profile '{trimmedId}' was not found.",
                                $"未找到运行方案 '{trimmedId}'。")
                        ]),
                    null);
            }

            var updated = existing.Clone();
            updated.Name = newName?.Trim() ?? "";
            updated.UpdatedAtUtc = DateTime.UtcNow;

            var validation = ValidateLocked(updated, checkDuplicateId: false, ignoreIdForDuplicate: existing.Id);
            if (!validation.Valid)
                return (validation, null);

            var fullPath = GetSafeProfilePath(updated.Id);
            var json = JsonSerializer.Serialize(updated, ModeJson.SerializerOptions);
            WriteFileAtomic(fullPath, json);

            _profiles[updated.Id] = updated;
            return (validation, updated.Clone());
        }
    }

    public bool Delete(string id)
    {
        lock (_sync)
        {
            var trimmedId = id?.Trim() ?? "";
            if (!_profiles.TryGetValue(trimmedId, out var existing))
                return false;

            var fullPath = GetSafeProfilePath(existing.Id);
            if (File.Exists(fullPath))
                File.Delete(fullPath);

            _profiles.Remove(existing.Id);

            if (IsBuiltInPresetId(existing.Id))
            {
                _deletedPresets.Add(existing.Id);
                SaveDeletedPresetsLocked();
            }

            if (string.Equals(_activeProfileId, existing.Id, StringComparison.OrdinalIgnoreCase))
            {
                _activeProfileId = PickDefaultActiveProfileIdLocked();
                SaveActiveSelectionLocked();
            }

            return true;
        }
    }

    public string? ExportJson(string id)
    {
        lock (_sync)
        {
            var trimmedId = id?.Trim() ?? "";
            if (!_profiles.TryGetValue(trimmedId, out var profile))
                return null;

            return JsonSerializer.Serialize(profile, ModeJson.SerializerOptions);
        }
    }

    public RunProfileImportResult ImportJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new RunProfileImportResult(
                false,
                null,
                false,
                null,
                [
                    new FieldValidationError(
                        "json",
                        "empty_json",
                        "Import JSON cannot be empty.",
                        "导入的 JSON 内容不能为空。")
                ]);
        }

        string? detectedOriginalId = null;
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });

            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new RunProfileImportResult(
                    false,
                    null,
                    false,
                    null,
                    [
                        new FieldValidationError(
                            "json",
                            "invalid_root",
                            "Import JSON root must be an object.",
                            "导入的 JSON 根节点必须是对象。")
                    ]);
            }

            if (TryGetPropertyIgnoreCase(doc.RootElement, "id", out var idElem) && idElem.ValueKind == JsonValueKind.String)
                detectedOriginalId = idElem.GetString();

            if (TryGetPropertyIgnoreCase(doc.RootElement, "schemaVersion", out var versionElem))
            {
                if (versionElem.ValueKind != JsonValueKind.Number || !versionElem.TryGetInt32(out var version))
                {
                    return new RunProfileImportResult(
                        false,
                        null,
                        false,
                        detectedOriginalId,
                        [
                            new FieldValidationError(
                                "schemaVersion",
                                "invalid_schema_version",
                                "Profile schemaVersion must be an integer.",
                                "方案版本号（schemaVersion）必须为整数。")
                        ]);
                }

                if (version > RunProfile.CurrentSchemaVersion)
                {
                    return new RunProfileImportResult(
                        false,
                        null,
                        false,
                        detectedOriginalId,
                        [
                            new FieldValidationError(
                                "schemaVersion",
                                "unsupported_schema_version",
                                $"Unsupported profile schema version v{version} (maximum supported is v{RunProfile.CurrentSchemaVersion}).",
                                $"不支持的方案版本 v{version}（当前最高支持 v{RunProfile.CurrentSchemaVersion}）")
                        ]);
                }
            }
        }
        catch (JsonException ex)
        {
            return new RunProfileImportResult(
                false,
                null,
                false,
                detectedOriginalId,
                [
                    new FieldValidationError(
                        "json",
                        "invalid_json",
                        $"Failed to parse import JSON: {ex.Message}",
                        $"导入 JSON 解析失败：{ex.Message}")
                ]);
        }

        RunProfile? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<RunProfile>(json, ModeJson.SerializerOptions);
        }
        catch (JsonException ex)
        {
            return new RunProfileImportResult(
                false,
                null,
                false,
                detectedOriginalId,
                [
                    new FieldValidationError(
                        "json",
                        "deserialize_failed",
                        $"Failed to deserialize run profile: {ex.Message}",
                        $"运行方案反序列化失败：{ex.Message}")
                ]);
        }

        if (parsed is null)
        {
            return new RunProfileImportResult(
                false,
                null,
                false,
                detectedOriginalId,
                [
                    new FieldValidationError(
                        "json",
                        "null_profile",
                        "Imported JSON produced a null run profile.",
                        "导入的 JSON 解析结果为空。")
                ]);
        }

        lock (_sync)
        {
            var initialValidation = ValidateLocked(parsed, checkDuplicateId: false, ignoreIdForDuplicate: null);
            if (!initialValidation.Valid)
            {
                return new RunProfileImportResult(
                    false,
                    null,
                    false,
                    parsed.Id,
                    initialValidation.Errors);
            }

            var toSave = NormalizeProfileForSave(parsed);
            toSave.IsPreset = false;

            var savedAsCopy = false;
            string? originalId = null;
            if (_profiles.ContainsKey(toSave.Id))
            {
                originalId = toSave.Id;
                toSave.Id = GenerateUniqueCopyIdLocked(toSave.Id);
                savedAsCopy = true;
            }

            var finalValidation = ValidateLocked(toSave, checkDuplicateId: true, ignoreIdForDuplicate: null);
            if (!finalValidation.Valid)
            {
                return new RunProfileImportResult(
                    false,
                    null,
                    savedAsCopy,
                    originalId,
                    finalValidation.Errors);
            }

            var fullPath = GetSafeProfilePath(toSave.Id);
            var serialized = JsonSerializer.Serialize(toSave, ModeJson.SerializerOptions);
            WriteFileAtomic(fullPath, serialized);

            _profiles[toSave.Id] = toSave;
            if (string.IsNullOrWhiteSpace(_activeProfileId) || !_profiles.ContainsKey(_activeProfileId))
            {
                _activeProfileId = toSave.Id;
                SaveActiveSelectionLocked();
            }

            return new RunProfileImportResult(
                true,
                toSave.Clone(),
                savedAsCopy,
                originalId,
                []);
        }
    }

    public static IReadOnlyList<RunProfile> CreateBuiltInPresets()
    {
        return
        [
            new RunProfile
            {
                SchemaVersion = RunProfile.CurrentSchemaVersion,
                Id = PresetCampaignId,
                Name = "锐眼剧情开荒 (Deadeye Campaign)",
                ModeId = "campaign",
                BuildProfileId = "deadeye_leveling",
                CampaignProfileId = "act1_act2_route",
                ModeSettings = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase)
                {
                    ["campaignProfileId"] = ModeJson.String("act1_act2_route"),
                    ["allowOptionalMechanics"] = ModeJson.Bool(false),
                    ["stopOnUnknownZone"] = ModeJson.Bool(true),
                    ["maxZoneTicks"] = ModeJson.Int(40)
                },
                Mechanics =
                [
                    new RunMechanicConfig
                    {
                        Id = "expedition",
                        Enabled = false,
                        Priority = 80,
                        Settings = MechanicRegistry.GetDefaultSettings("expedition")
                    },
                    new RunMechanicConfig
                    {
                        Id = "essence",
                        Enabled = false,
                        Priority = 50,
                        Settings = MechanicRegistry.GetDefaultSettings("essence")
                    },
                    new RunMechanicConfig
                    {
                        Id = "strongbox",
                        Enabled = false,
                        Priority = 45,
                        Settings = MechanicRegistry.GetDefaultSettings("strongbox")
                    }
                ],
                IsPreset = true,
                Notes = "Built-in offline Deadeye campaign preset covering explicit Act 1-2 route zones only. / 内置锐眼剧情离线预设，仅覆盖明确列出的第一至二章区域。",
                UpdatedAtUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            },
            new RunProfile
            {
                SchemaVersion = RunProfile.CurrentSchemaVersion,
                Id = PresetEndgameExpeditionId,
                Name = "锐眼终局炸坟 (Deadeye Endgame Expedition)",
                ModeId = "endgame",
                BuildProfileId = "deadeye_leveling",
                CampaignProfileId = null,
                ModeSettings = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase)
                {
                    ["minMapClearPct"] = ModeJson.Int(80),
                    ["bossRequired"] = ModeJson.Bool(true),
                    ["requireAllEnabledMechanics"] = ModeJson.Bool(false),
                    ["maxMapTicks"] = ModeJson.Int(60)
                },
                Mechanics =
                [
                    new RunMechanicConfig
                    {
                        Id = "expedition",
                        Enabled = true,
                        Priority = 90,
                        Settings = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["maxRemnantRisk"] = ModeJson.Int(6),
                            ["prioritizeLogbooks"] = ModeJson.Bool(true),
                            ["minExplosivesToCommit"] = ModeJson.Int(2)
                        }
                    },
                    new RunMechanicConfig
                    {
                        Id = "breach",
                        Enabled = false,
                        Priority = 70,
                        Settings = MechanicRegistry.GetDefaultSettings("breach")
                    }
                ],
                IsPreset = true,
                Notes = "Built-in Deadeye Endgame preset focused on Expedition (logbook-first). / 内置锐眼终局炸坟预设，默认仅启用先祖秘藏（优先日志爆破）。",
                UpdatedAtUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            },
            new RunProfile
            {
                SchemaVersion = RunProfile.CurrentSchemaVersion,
                Id = PresetEndgameBreachId,
                Name = "锐眼终局裂隙 (Deadeye Endgame Breach)",
                ModeId = "endgame",
                BuildProfileId = "deadeye_leveling",
                CampaignProfileId = null,
                ModeSettings = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase)
                {
                    ["minMapClearPct"] = ModeJson.Int(80),
                    ["bossRequired"] = ModeJson.Bool(true),
                    ["requireAllEnabledMechanics"] = ModeJson.Bool(false),
                    ["maxMapTicks"] = ModeJson.Int(60)
                },
                Mechanics =
                [
                    new RunMechanicConfig
                    {
                        Id = "breach",
                        Enabled = true,
                        Priority = 90,
                        Settings = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["minTimeRemainingSec"] = ModeJson.Int(15),
                            ["targetSplinterThreshold"] = ModeJson.Int(12),
                            ["abortOnLowStability"] = ModeJson.Bool(true)
                        }
                    },
                    new RunMechanicConfig
                    {
                        Id = "expedition",
                        Enabled = false,
                        Priority = 80,
                        Settings = MechanicRegistry.GetDefaultSettings("expedition")
                    }
                ],
                IsPreset = true,
                Notes = "Built-in Deadeye Endgame preset focused on Breach farming. / 内置锐眼终局裂隙预设，默认仅启用裂隙玩法。",
                UpdatedAtUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            },
            new RunProfile
            {
                SchemaVersion = RunProfile.CurrentSchemaVersion,
                Id = PresetEndgameHybridId,
                Name = "锐眼终局混合 (Deadeye Endgame Hybrid)",
                ModeId = "endgame",
                BuildProfileId = "deadeye_leveling",
                CampaignProfileId = null,
                ModeSettings = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase)
                {
                    ["minMapClearPct"] = ModeJson.Int(80),
                    ["bossRequired"] = ModeJson.Bool(true),
                    ["requireAllEnabledMechanics"] = ModeJson.Bool(false),
                    ["maxMapTicks"] = ModeJson.Int(60)
                },
                Mechanics =
                [
                    new RunMechanicConfig
                    {
                        Id = "expedition",
                        Enabled = true,
                        Priority = 85,
                        Settings = MechanicRegistry.GetDefaultSettings("expedition")
                    },
                    new RunMechanicConfig
                    {
                        Id = "breach",
                        Enabled = true,
                        Priority = 75,
                        Settings = MechanicRegistry.GetDefaultSettings("breach")
                    },
                    new RunMechanicConfig
                    {
                        Id = "ritual",
                        Enabled = false,
                        Priority = 65,
                        Settings = MechanicRegistry.GetDefaultSettings("ritual")
                    },
                    new RunMechanicConfig
                    {
                        Id = "delirium",
                        Enabled = false,
                        Priority = 60,
                        Settings = MechanicRegistry.GetDefaultSettings("delirium")
                    },
                    new RunMechanicConfig
                    {
                        Id = "abyss",
                        Enabled = false,
                        Priority = 55,
                        Settings = MechanicRegistry.GetDefaultSettings("abyss")
                    },
                    new RunMechanicConfig
                    {
                        Id = "essence",
                        Enabled = false,
                        Priority = 50,
                        Settings = MechanicRegistry.GetDefaultSettings("essence")
                    },
                    new RunMechanicConfig
                    {
                        Id = "strongbox",
                        Enabled = false,
                        Priority = 45,
                        Settings = MechanicRegistry.GetDefaultSettings("strongbox")
                    },
                    new RunMechanicConfig
                    {
                        Id = "vaal",
                        Enabled = false,
                        Priority = 40,
                        Settings = MechanicRegistry.GetDefaultSettings("vaal")
                    }
                ],
                IsPreset = true,
                Notes = "Built-in Deadeye Endgame hybrid preset with Expedition and Breach enabled. / 内置锐眼终局混合预设，默认同时启用先祖秘藏（炸坟）与裂隙。",
                UpdatedAtUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            }
        ];
    }

    private void LoadAndEnsurePresets()
    {
        lock (_sync)
        {
            LoadAndEnsurePresetsLocked();
        }
    }

    private void LoadAndEnsurePresetsLocked()
    {
        Directory.CreateDirectory(_storageDir);

        _profiles.Clear();
        _corruptedFiles.Clear();
        _deletedPresets.Clear();

        LoadDeletedPresetsLocked();
        ScanProfileFilesLocked();
        SeedMissingBuiltInPresetsLocked();
        LoadActiveSelectionLocked();
    }

    private void LoadDeletedPresetsLocked()
    {
        var path = Path.Combine(_storageDir, DeletedPresetsFileName);
        if (!File.Exists(path))
            return;

        try
        {
            var json = File.ReadAllText(path, Encoding.UTF8);
            var ids = JsonSerializer.Deserialize<List<string>>(json, ModeJson.SerializerOptions);
            if (ids is null)
                return;

            foreach (var id in ids)
            {
                if (!string.IsNullOrWhiteSpace(id))
                    _deletedPresets.Add(id.Trim());
            }
        }
        catch
        {
            // Keep existing file untouched; do not fail store initialization on deleted-preset marker corruption.
        }
    }

    private void SaveDeletedPresetsLocked()
    {
        var path = Path.Combine(_storageDir, DeletedPresetsFileName);
        var ordered = _deletedPresets.OrderBy(id => id, StringComparer.OrdinalIgnoreCase).ToList();
        var json = JsonSerializer.Serialize(ordered, ModeJson.SerializerOptions);
        WriteFileAtomic(path, json);
    }

    private void ScanProfileFilesLocked()
    {
        foreach (var filePath in Directory.EnumerateFiles(_storageDir, "*.json", SearchOption.TopDirectoryOnly)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            var fileName = Path.GetFileName(filePath);
            if (string.Equals(fileName, ActiveSelectionFileName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(fileName, DeletedPresetsFileName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                var json = File.ReadAllText(filePath, Encoding.UTF8);
                using (var doc = JsonDocument.Parse(json, new JsonDocumentOptions
                {
                    CommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true
                }))
                {
                    if (doc.RootElement.ValueKind != JsonValueKind.Object)
                    {
                        _corruptedFiles.Add(new CorruptedProfileFileInfo(
                            fileName,
                            filePath,
                            $"Corrupted profile file '{fileName}': JSON root is not an object. File was preserved untouched for manual recovery.",
                            $"损坏的方案文件 '{fileName}'：JSON 根节点不是对象。原文件已保留未覆盖，请手动修复或移出。"));
                        continue;
                    }

                    if (TryGetPropertyIgnoreCase(doc.RootElement, "schemaVersion", out var versionElem)
                        && versionElem.ValueKind == JsonValueKind.Number
                        && versionElem.TryGetInt32(out var version)
                        && version > RunProfile.CurrentSchemaVersion)
                    {
                        _corruptedFiles.Add(new CorruptedProfileFileInfo(
                            fileName,
                            filePath,
                            $"Unsupported profile schema version v{version} in '{fileName}' (maximum supported is v{RunProfile.CurrentSchemaVersion}). File was preserved untouched.",
                            $"文件 '{fileName}' 使用了不支持的方案版本 v{version}（当前最高支持 v{RunProfile.CurrentSchemaVersion}）。原文件已保留未覆盖。"));
                        continue;
                    }
                }

                var parsed = JsonSerializer.Deserialize<RunProfile>(json, ModeJson.SerializerOptions);
                if (parsed is null || !IsValidProfileId(parsed.Id))
                {
                    _corruptedFiles.Add(new CorruptedProfileFileInfo(
                        fileName,
                        filePath,
                        $"Corrupted profile file '{fileName}': missing or invalid profile Id. File was preserved untouched for manual recovery.",
                        $"损坏的方案文件 '{fileName}'：缺少或包含非法方案 ID。原文件已保留未覆盖，请手动修复或移出。"));
                    continue;
                }

                _profiles[parsed.Id] = parsed.Clone();
            }
            catch (Exception ex)
            {
                _corruptedFiles.Add(new CorruptedProfileFileInfo(
                    fileName,
                    filePath,
                    $"Failed to parse profile file '{fileName}': {ex.Message}. Original file was preserved untouched for manual recovery.",
                    $"方案文件 '{fileName}' 解析失败：{ex.Message}。原文件已保留未覆盖，请手动修复或移出。"));
            }
        }
    }

    private void SeedMissingBuiltInPresetsLocked()
    {
        foreach (var preset in CreateBuiltInPresets())
        {
            if (_deletedPresets.Contains(preset.Id))
                continue;

            var fullPath = GetSafeProfilePath(preset.Id);
            if (File.Exists(fullPath) || _profiles.ContainsKey(preset.Id))
                continue;

            var json = JsonSerializer.Serialize(preset, ModeJson.SerializerOptions);
            WriteFileAtomic(fullPath, json);
            _profiles[preset.Id] = preset.Clone();
        }
    }

    private void LoadActiveSelectionLocked()
    {
        var path = Path.Combine(_storageDir, ActiveSelectionFileName);
        string? candidate = null;

        if (File.Exists(path))
        {
            try
            {
                var json = File.ReadAllText(path, Encoding.UTF8);
                var selection = JsonSerializer.Deserialize<ActiveSelectionState>(json, ModeJson.SerializerOptions);
                candidate = selection?.ActiveProfileId;
            }
            catch
            {
                candidate = null;
            }
        }

        if (!string.IsNullOrWhiteSpace(candidate) && _profiles.TryGetValue(candidate.Trim(), out var found))
        {
            _activeProfileId = found.Id;
            return;
        }

        _activeProfileId = PickDefaultActiveProfileIdLocked();
        if (_activeProfileId is not null)
            SaveActiveSelectionLocked();
    }

    private string? PickDefaultActiveProfileIdLocked()
    {
        if (_profiles.ContainsKey(PresetCampaignId))
            return _profiles[PresetCampaignId].Id;

        return _profiles.Values
            .OrderByDescending(p => p.IsPreset)
            .ThenBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
            .Select(p => p.Id)
            .FirstOrDefault();
    }

    private void SaveActiveSelectionLocked()
    {
        var path = Path.Combine(_storageDir, ActiveSelectionFileName);
        var state = new ActiveSelectionState { ActiveProfileId = _activeProfileId };
        var json = JsonSerializer.Serialize(state, ModeJson.SerializerOptions);
        WriteFileAtomic(path, json);
    }

    private RunProfileValidationResult ValidateLocked(
        RunProfile? profile,
        bool checkDuplicateId,
        string? ignoreIdForDuplicate)
    {
        var errors = new List<FieldValidationError>();
        if (profile is null)
        {
            errors.Add(new FieldValidationError(
                "profile",
                "null_profile",
                "Run profile cannot be null.",
                "运行方案不能为空。"));
            return new RunProfileValidationResult(false, errors);
        }

        if (profile.SchemaVersion > RunProfile.CurrentSchemaVersion)
        {
            errors.Add(new FieldValidationError(
                "schemaVersion",
                "unsupported_schema_version",
                $"Unsupported profile schema version v{profile.SchemaVersion} (maximum supported is v{RunProfile.CurrentSchemaVersion}).",
                $"不支持的方案版本 v{profile.SchemaVersion}（当前最高支持 v{RunProfile.CurrentSchemaVersion}）"));
        }
        else if (profile.SchemaVersion < 1)
        {
            errors.Add(new FieldValidationError(
                "schemaVersion",
                "invalid_schema_version",
                $"Invalid profile schema version v{profile.SchemaVersion} (must be v{RunProfile.CurrentSchemaVersion}).",
                $"无效的方案版本 v{profile.SchemaVersion}（必须为 v{RunProfile.CurrentSchemaVersion}）。"));
        }

        var id = profile.Id ?? "";
        if (!IsValidProfileId(id))
        {
            errors.Add(new FieldValidationError(
                "id",
                "invalid_id",
                $"Profile Id '{id}' is invalid. It must match ^[a-z0-9][a-z0-9_-]{{1,63}}$ (lowercase letters, digits, '-' or '_', no paths or spaces).",
                $"方案 ID '{id}' 无效，必须匹配 ^[a-z0-9][a-z0-9_-]{{1,63}}$（仅限小写字母、数字、'-' 或 '_'，禁止路径分隔符与空格）。"));
        }
        else if (checkDuplicateId
            && _profiles.ContainsKey(id)
            && !string.Equals(id, ignoreIdForDuplicate, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add(new FieldValidationError(
                "id",
                "duplicate_id",
                $"Profile Id '{id}' already exists.",
                $"方案 ID '{id}' 已存在。"));
        }

        var name = profile.Name?.Trim() ?? "";
        if (string.IsNullOrEmpty(name))
        {
            errors.Add(new FieldValidationError(
                "name",
                "required",
                "Profile name is required.",
                "方案名称不能为空。"));
        }
        else
        {
            if (name.Length > 80)
            {
                errors.Add(new FieldValidationError(
                    "name",
                    "max_length",
                    $"Profile name must be at most 80 characters (got {name.Length}).",
                    $"方案名称不能超过 80 个字符（当前 {name.Length} 个）。"));
            }

            if (ModeJson.ContainsForbiddenExecutableCode(name))
            {
                errors.Add(new FieldValidationError(
                    "name",
                    "forbidden_code_pattern",
                    "Profile name contains forbidden executable code patterns.",
                    "方案名称包含禁止的可执行代码片段。"));
            }
        }

        var notes = profile.Notes ?? "";
        if (notes.Length > 2000)
        {
            errors.Add(new FieldValidationError(
                "notes",
                "max_length",
                $"Profile notes must be at most 2000 characters (got {notes.Length}).",
                $"方案备注不能超过 2000 个字符（当前 {notes.Length} 个）。"));
        }
        else if (ModeJson.ContainsForbiddenExecutableCode(notes))
        {
            errors.Add(new FieldValidationError(
                "notes",
                "forbidden_code_pattern",
                "Profile notes contain forbidden executable code patterns.",
                "方案备注包含禁止的可执行代码片段。"));
        }

        var modeId = profile.ModeId?.Trim() ?? "";
        var modeDef = ModeRegistry.Get(modeId);
        if (modeDef is null)
        {
            errors.Add(new FieldValidationError(
                "modeId",
                "unknown_mode",
                $"Unknown mode '{modeId}'.",
                $"未知模式 '{modeId}'。"));
        }

        var buildId = profile.BuildProfileId?.Trim() ?? "";
        if (string.IsNullOrEmpty(buildId) || _buildRegistry.GetProfile(buildId) is null)
        {
            errors.Add(new FieldValidationError(
                "buildProfileId",
                "unknown_build_profile",
                $"Build profile '{buildId}' was not found in BuildProfileRegistry.",
                $"构筑方案 '{buildId}' 在 BuildProfileRegistry 中不存在。"));
        }

        if (!string.IsNullOrWhiteSpace(profile.CampaignProfileId))
        {
            var campaignId = profile.CampaignProfileId.Trim();
            if (ModeJson.ContainsForbiddenExecutableCode(campaignId))
            {
                errors.Add(new FieldValidationError(
                    "campaignProfileId",
                    "forbidden_code_pattern",
                    "Campaign profile Id contains forbidden executable code patterns.",
                    "剧情路线 ID 包含禁止的可执行代码片段。"));
            }
            else if (string.Equals(modeId, "campaign", StringComparison.OrdinalIgnoreCase)
                && ModeRegistry.GetCampaignProfile(campaignId) is null)
            {
                errors.Add(new FieldValidationError(
                    "campaignProfileId",
                    "unknown_campaign_profile",
                    $"Unknown campaign profile '{campaignId}'.",
                    $"未知剧情路线方案 '{campaignId}'。"));
            }
        }

        if (modeDef is not null)
            errors.AddRange(ModeRegistry.ValidateModeSettings(modeDef.Id, profile.ModeSettings));

        if (profile.Mechanics is not null)
        {
            var seenMechanics = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var mech in profile.Mechanics)
            {
                var mechId = mech?.Id?.Trim() ?? "";
                if (!string.IsNullOrEmpty(mechId) && !seenMechanics.Add(mechId))
                {
                    errors.Add(new FieldValidationError(
                        $"mechanics[{mechId}]",
                        "duplicate_mechanic",
                        $"Duplicate mechanic entry '{mechId}'.",
                        $"重复的玩法配置项 '{mechId}'。"));
                    continue;
                }

                errors.AddRange(MechanicRegistry.ValidateMechanicConfig(modeDef?.Id ?? modeId, mech));
            }
        }

        return new RunProfileValidationResult(errors.Count == 0, errors);
    }

    private RunProfile NormalizeProfileForSave(RunProfile profile)
    {
        var copy = profile.Clone();
        copy.Id = copy.Id.Trim();
        copy.Name = copy.Name.Trim();
        copy.ModeId = copy.ModeId.Trim();
        copy.BuildProfileId = copy.BuildProfileId.Trim();
        copy.CampaignProfileId = string.IsNullOrWhiteSpace(copy.CampaignProfileId) ? null : copy.CampaignProfileId.Trim();
        copy.UpdatedAtUtc = DateTime.UtcNow;

        if (string.Equals(copy.ModeId, "campaign", StringComparison.OrdinalIgnoreCase))
        {
            if (copy.CampaignProfileId is null
                && ModeJson.TryGetString(copy.ModeSettings, "campaignProfileId", out var settingCampaignId)
                && !string.IsNullOrWhiteSpace(settingCampaignId))
            {
                copy.CampaignProfileId = settingCampaignId.Trim();
            }
            else if (copy.CampaignProfileId is not null && !copy.ModeSettings.ContainsKey("campaignProfileId"))
            {
                copy.ModeSettings["campaignProfileId"] = ModeJson.String(copy.CampaignProfileId);
            }
        }

        foreach (var mech in copy.Mechanics)
            mech.Id = mech.Id.Trim();

        return copy;
    }

    private string GenerateUniqueCopyIdLocked(string sourceId)
    {
        var baseId = Regex.Replace(sourceId.Trim().ToLowerInvariant(), @"_copy_\d+$", "", RegexOptions.CultureInvariant);
        if (!IsValidProfileId(baseId))
            baseId = "profile";

        for (var i = 1; i <= 9999; i++)
        {
            var suffix = $"_copy_{i}";
            var maxBaseLen = 64 - suffix.Length;
            var truncatedBase = baseId.Length > maxBaseLen ? baseId[..maxBaseLen].TrimEnd('_', '-') : baseId;
            if (string.IsNullOrEmpty(truncatedBase) || !char.IsAsciiLetterOrDigit(truncatedBase[0]))
                truncatedBase = "p";

            var candidate = truncatedBase + suffix;
            if (IsValidProfileId(candidate)
                && !_profiles.ContainsKey(candidate)
                && !File.Exists(GetSafeProfilePath(candidate)))
            {
                return candidate;
            }
        }

        return $"p_{Guid.NewGuid():N}"[..34];
    }

    private string GetSafeProfilePath(string id)
    {
        if (!IsValidProfileId(id))
            throw new ArgumentException($"Unsafe profile Id '{id}'.", nameof(id));

        var rootFull = Path.GetFullPath(_storageDir);
        var fullPath = Path.GetFullPath(Path.Combine(rootFull, id + ".json"));
        var rootPrefix = rootFull.EndsWith(Path.DirectorySeparatorChar)
            ? rootFull
            : rootFull + Path.DirectorySeparatorChar;

        if (!fullPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Resolved path escapes profile storage directory for Id '{id}'.");

        return fullPath;
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    public static void WriteFileAtomic(string path, string content)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var tmpPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var fs = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(fs, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
            {
                writer.Write(content);
                writer.Flush();
                fs.Flush(flushToDisk: true);
            }

            File.Move(tmpPath, path, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tmpPath))
                    File.Delete(tmpPath);
            }
            catch
            {
                // Best-effort cleanup of temp file.
            }

            throw;
        }
    }

    private sealed class ActiveSelectionState
    {
        public string? ActiveProfileId { get; set; }
    }
}
