using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;

namespace POE2Radar.Overlay.Web;

public sealed class WatchedEntities
{
    private readonly string _filePath;
    private readonly object _lock = new();
    private readonly Dictionary<string, WatchedEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public WatchedEntities(string filePath)
    {
        _filePath = filePath;
        Load();
        bool isEmpty;
        lock (_lock) isEmpty = _entries.Count == 0;
        if (isEmpty) LoadDefaults();
    }

    public IReadOnlyDictionary<string, WatchedEntry> All
    {
        get
        {
            lock (_lock)
            {
                return new Dictionary<string, WatchedEntry>(_entries, StringComparer.OrdinalIgnoreCase);
            }
        }
    }

    public bool IsWatched(string metadata)
    {
        lock (_lock)
        {
            foreach (var (pattern, _) in _entries)
                if (metadata.Contains(pattern, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    public bool TryGet(string pattern, [MaybeNullWhen(false)] out WatchedEntry entry)
    {
        lock (_lock)
        {
            return _entries.TryGetValue(pattern, out entry);
        }
    }

    public WatchedEntry? Match(string metadata)
    {
        lock (_lock)
        {
            foreach (var (pattern, entry) in _entries)
                if (metadata.Contains(pattern, StringComparison.OrdinalIgnoreCase)) return entry;
            return null;
        }
    }

    public void Add(string pattern, string label, string color, float size = 7f)
    {
        lock (_lock)
        {
            _entries[pattern] = new WatchedEntry(pattern, label, color, true, size);
            Save();
        }
    }

    public void Update(string pattern, string? label = null, string? color = null, bool? enabled = null, float? size = null)
    {
        lock (_lock)
        {
            if (!_entries.TryGetValue(pattern, out var e)) return;
            _entries[pattern] = e with
            {
                Label = label ?? e.Label,
                Color = color ?? e.Color,
                Enabled = enabled ?? e.Enabled,
                Size = size ?? e.Size,
            };
            Save();
        }
    }

    public void Remove(string pattern)
    {
        lock (_lock)
        {
            _entries.Remove(pattern);
            Save();
        }
    }

    public void Toggle(string pattern, bool enabled)
    {
        lock (_lock)
        {
            if (_entries.TryGetValue(pattern, out var e))
            {
                _entries[pattern] = e with { Enabled = enabled };
                Save();
            }
        }
    }

    private void Load()
    {
        lock (_lock)
        {
            try
            {
                if (!File.Exists(_filePath)) return;
                var json = File.ReadAllText(_filePath);
                var list = JsonSerializer.Deserialize<List<WatchedEntry>>(json, Json);
                if (list == null) return;
                foreach (var e in list) _entries[e.Pattern] = e;
            }
            catch { }
        }
    }

    private void LoadDefaults()
    {
        lock (_lock)
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                var name = asm.GetManifestResourceNames().FirstOrDefault(n => n.Contains("default_watched"));
                if (name == null) return;
                using var stream = asm.GetManifestResourceStream(name)!;
                var list = JsonSerializer.Deserialize<List<WatchedEntry>>(stream, Json);
                if (list == null) return;
                foreach (var e in list) _entries[e.Pattern] = e;
                Save();
                Console.WriteLine($"  Loaded {list.Count} default watched entities");
            }
            catch { }
        }
    }

    private void Save()
    {
        lock (_lock)
        {
            try
            {
                var dir = Path.GetDirectoryName(_filePath);
                if (dir != null) Directory.CreateDirectory(dir);
                File.WriteAllText(_filePath, JsonSerializer.Serialize(_entries.Values.ToList(), Json));
            }
            catch (Exception ex) { Console.WriteLine($"Failed to save watched entities: {ex.Message}"); }
        }
    }
}

public sealed record WatchedEntry(string Pattern, string Label, string Color, bool Enabled, float Size = 7f);
