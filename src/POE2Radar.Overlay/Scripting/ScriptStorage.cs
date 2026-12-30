using System.Reflection;
using System.Text;
using System.Text.Json;

namespace POE2Radar.Overlay.Scripting;

public sealed record ScriptFileInfo(string Name, long Size, DateTime ModifiedAt, string Description);

/// <summary>
/// Manages user &amp; built-in JavaScript campaign scripts in <c>config/scripts/</c>
/// plus a persistent key-value state store (<c>_state.json</c>) for multi-zone quest progress.
/// </summary>
public sealed class ScriptStorage
{
    private readonly string _scriptsDir;
    private readonly string _stateFile;
    private readonly object _stateLock = new();
    private Dictionary<string, JsonElement> _state = new(StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public string ScriptsDirectory => _scriptsDir;

    public ScriptStorage(string scriptsDir)
    {
        _scriptsDir = scriptsDir;
        _stateFile = Path.Combine(scriptsDir, "_state.json");
        Directory.CreateDirectory(_scriptsDir);
        LoadState();
        EnsureBuiltInScripts();
    }

    public IReadOnlyList<ScriptFileInfo> List()
    {
        Directory.CreateDirectory(_scriptsDir);
        var list = new List<ScriptFileInfo>();
        foreach (var path in Directory.GetFiles(_scriptsDir, "*.js").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var fi = new FileInfo(path);
            var desc = ExtractDescription(path);
            list.Add(new ScriptFileInfo(fi.Name, fi.Length, fi.LastWriteTimeUtc, desc));
        }
        return list;
    }

    public string? Read(string name)
    {
        var path = ResolveSafePath(name);
        return path != null && File.Exists(path) ? File.ReadAllText(path) : null;
    }

    public string Save(string name, string code)
    {
        var path = ResolveSafePath(name)
            ?? throw new ArgumentException($"Invalid script name: '{name}'");
        Directory.CreateDirectory(_scriptsDir);
        File.WriteAllText(path, code ?? "");
        return Path.GetFileName(path);
    }

    public bool Delete(string name)
    {
        var path = ResolveSafePath(name);
        if (path == null || !File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }

    public object? GetState(string key, object? defaultValue = null)
    {
        lock (_stateLock)
        {
            if (!_state.TryGetValue(key, out var el)) return defaultValue;
            return el.ValueKind switch
            {
                JsonValueKind.String => el.GetString(),
                JsonValueKind.Number => el.TryGetInt64(out var i) ? i : el.GetDouble(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Null => null,
                _ => el.GetRawText(),
            };
        }
    }

    /// <summary>
    /// Character-scoped state read. When <paramref name="characterScopeKey"/> is non-empty,
    /// reads strictly from <c>char:&lt;scope&gt;:&lt;key&gt;</c> and NEVER inherits legacy unscoped keys
    /// or another character's keys.
    /// </summary>
    public object? GetScopedState(string? characterScopeKey, string key, object? defaultValue = null)
        => string.IsNullOrWhiteSpace(characterScopeKey)
            ? GetState(key, defaultValue)
            : GetState($"char:{characterScopeKey.Trim()}:{key}", defaultValue);

    public void SetState(string key, object? value)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        lock (_stateLock)
        {
            var json = JsonSerializer.Serialize(value);
            _state[key] = JsonDocument.Parse(json).RootElement.Clone();
            SaveStateLocked();
        }
    }

    public void SetScopedState(string? characterScopeKey, string key, object? value)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        var fullKey = string.IsNullOrWhiteSpace(characterScopeKey)
            ? key
            : $"char:{characterScopeKey.Trim()}:{key}";
        SetState(fullKey, value);
    }

    public void ClearScopedState(string? characterScopeKey)
    {
        if (string.IsNullOrWhiteSpace(characterScopeKey))
        {
            ClearState();
            return;
        }
        var prefix = $"char:{characterScopeKey.Trim()}:";
        lock (_stateLock)
        {
            var keys = _state.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var k in keys) _state.Remove(k);
            SaveStateLocked();
        }
    }

    public void ClearState()
    {
        lock (_stateLock)
        {
            _state.Clear();
            SaveStateLocked();
        }
    }

    private string? ResolveSafePath(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var clean = name.Trim();
        if (!clean.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
            clean += ".js";

        // Reject directory traversal and invalid filename chars
        if (clean.Contains('/') || clean.Contains('\\') || clean.Contains("..")) return null;
        if (clean.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        if (clean.StartsWith('_')) return null;

        var full = Path.GetFullPath(Path.Combine(_scriptsDir, clean));
        var root = Path.GetFullPath(_scriptsDir);
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return null;
        return full;
    }

    private static string ExtractDescription(string filePath)
    {
        try
        {
            using var sr = new StreamReader(filePath);
            for (var i = 0; i < 4; i++)
            {
                var line = sr.ReadLine();
                if (line == null) break;
                var trimmed = line.Trim();
                if (trimmed.StartsWith("//"))
                {
                    var desc = trimmed[2..].Trim();
                    if (desc.Length > 0) return desc;
                }
            }
        }
        catch { }
        return "";
    }

    private void LoadState()
    {
        try
        {
            if (!File.Exists(_stateFile)) return;
            var loaded = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(_stateFile));
            if (loaded != null) _state = new(loaded, StringComparer.OrdinalIgnoreCase);
        }
        catch { }
    }

    private void SaveStateLocked()
    {
        try
        {
            Directory.CreateDirectory(_scriptsDir);
            File.WriteAllText(_stateFile, JsonSerializer.Serialize(_state, JsonOpts));
        }
        catch { }
    }

    private void EnsureBuiltInScripts()
    {
        foreach (var (name, code) in BuiltInScripts.All)
        {
            var path = Path.Combine(_scriptsDir, name);
            if (!File.Exists(path))
            {
                File.WriteAllText(path, code);
                continue;
            }
            if (name is "00_act1_mission.js" or "00_act2_mission.js" or "00_sekhema_trial.js")
            {
                var existing = File.ReadAllText(path, Encoding.UTF8);
                var isCatalogManaged = existing.StartsWith("// 第一章正式版声明式主线脚本", StringComparison.Ordinal)
                    || existing.StartsWith("// 第二章正式版声明式主线脚本", StringComparison.Ordinal)
                    || existing.StartsWith("// 丝克玛试炼（一阶段升华）正式版自动化脚本", StringComparison.Ordinal);
                if (isCatalogManaged && !string.Equals(existing, code, StringComparison.Ordinal))
                    File.WriteAllText(path, code, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
        }

        const string resourceMarker = ".Scripting.BuiltInScripts.";
        var asm = typeof(ScriptStorage).Assembly;
        foreach (var resName in asm.GetManifestResourceNames().OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            var markerIdx = resName.IndexOf(resourceMarker, StringComparison.OrdinalIgnoreCase);
            if (markerIdx < 0 || !resName.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
                continue;

            var fileName = resName[(markerIdx + resourceMarker.Length)..];
            var targetPath = ResolveSafePath(fileName);
            if (targetPath == null || File.Exists(targetPath))
                continue;

            using var stream = asm.GetManifestResourceStream(resName);
            if (stream == null)
                continue;

            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var content = reader.ReadToEnd();
            File.WriteAllText(targetPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
    }
}
