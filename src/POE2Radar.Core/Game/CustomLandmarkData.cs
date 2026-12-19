using System.Reflection;
using System.Text.Json;

namespace POE2Radar.Core.Game;

public static class CustomLandmarkData
{
    private static readonly Lazy<IReadOnlyDictionary<string, Dictionary<string, string>>> _data = new(LoadInternal);
    private static readonly Lazy<(string Prefix, Dictionary<string, string> Map)[]> _prefixEntries = new(BuildPrefixEntries);

    public static IReadOnlyDictionary<string, Dictionary<string, string>> Load() => _data.Value;

    private static IReadOnlyDictionary<string, Dictionary<string, string>> LoadInternal()
    {
        var data = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            var resName = asm.GetManifestResourceNames().FirstOrDefault(n => n.Contains("CustomLandmarks"));
            if (resName == null) return data;

            using var stream = asm.GetManifestResourceStream(resName);
            if (stream == null) return data;

            using var doc = JsonDocument.Parse(stream);
            foreach (var areaProp in doc.RootElement.EnumerateObject())
            {
                var areaCode = areaProp.Name;
                var tiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var tileProp in areaProp.Value.EnumerateObject())
                {
                    var tgtPath = tileProp.Name;
                    var colonIdx = tgtPath.IndexOf(':');
                    var cleanPath = colonIdx >= 0 ? tgtPath[..colonIdx] : tgtPath;
                    cleanPath = cleanPath.Replace(".tdtx", ".tdt");
                    tiles[cleanPath] = tileProp.Value.GetString() ?? tileProp.Name;
                }
                data[areaCode] = tiles;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Failed to load custom landmarks: {ex.Message}");
        }
        return data;
    }

    private static (string Prefix, Dictionary<string, string> Map)[] BuildPrefixEntries()
    {
        return _data.Value
            .Where(kv => kv.Key.Length > 1 && kv.Key[^1] == '*')
            .Select(kv => (Prefix: kv.Key[..^1], Map: kv.Value))
            .OrderByDescending(e => e.Prefix.Length)
            .ToArray();
    }

    public static string? TryMatch(string areaCode, string tilePath)
    {
        if (string.IsNullOrEmpty(tilePath))
            return null;

        var data = _data.Value;

        if (!string.IsNullOrEmpty(areaCode))
        {
            if (data.TryGetValue(areaCode, out var areaMap))
            {
                var exactMatch = MatchTile(areaMap, tilePath);
                if (exactMatch != null) return exactMatch;
            }

            foreach (var (prefix, map) in _prefixEntries.Value)
            {
                if (areaCode.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    var prefixMatch = MatchTile(map, tilePath);
                    if (prefixMatch != null) return prefixMatch;
                }
            }
        }

        if (data.TryGetValue("*", out var globalMap))
        {
            var globalMatch = MatchTile(globalMap, tilePath);
            if (globalMatch != null) return globalMatch;
        }

        return null;
    }

    private static string? MatchTile(Dictionary<string, string> map, string tilePath)
    {
        foreach (var (pattern, label) in map)
            if (tilePath.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                return label;

        return null;
    }
}
