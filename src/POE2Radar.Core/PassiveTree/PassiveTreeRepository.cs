using System.Collections.Concurrent;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace POE2Radar.Core.PassiveTree;

public sealed partial class PassiveTreeRepository
{
    public const string DefaultTreeVersion = "1.0.0";

    private static readonly JsonSerializerOptions ManifestJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private sealed record VersionSource(
        TreeVersionInfo Manifest,
        string? EmbeddedResourceName,
        string? ExternalFilePath,
        bool IsGzipped);

    private readonly string _externalRootDirectory;
    private readonly Assembly _resourceAssembly;
    private readonly ConcurrentDictionary<string, VersionSource> _sources = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Lazy<PassiveTreeData>> _cache = new(StringComparer.OrdinalIgnoreCase);

    public PassiveTreeRepository(string? externalRootDirectory = null, bool loadEmbedded = true)
    {
        _resourceAssembly = typeof(PassiveTreeRepository).Assembly;
        _externalRootDirectory = string.IsNullOrWhiteSpace(externalRootDirectory)
            ? Path.Combine(Directory.GetCurrentDirectory(), "config", "passive-tree")
            : externalRootDirectory;

        if (loadEmbedded)
            DiscoverEmbeddedVersions();

        DiscoverExternalVersions();
    }

    public string ExternalRootDirectory => _externalRootDirectory;

    public string GetDefaultVersion()
    {
        if (_sources.ContainsKey(DefaultTreeVersion))
            return DefaultTreeVersion;

        var first = _sources.Keys.OrderByDescending(v => v, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        return first ?? DefaultTreeVersion;
    }

    public IReadOnlyList<TreeVersionInfo> ListVersions()
    {
        DiscoverExternalVersions();

        return _sources.Values
            .Select(s => s.Manifest)
            .OrderByDescending(v => v.Version, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public PassiveTreeData GetTree(string? version = null)
    {
        var targetVersion = string.IsNullOrWhiteSpace(version) ? GetDefaultVersion() : version.Trim();

        if (!_sources.ContainsKey(targetVersion))
            DiscoverExternalVersions();

        if (!_sources.TryGetValue(targetVersion, out var source))
            throw new KeyNotFoundException($"Passive tree version '{targetVersion}' was not found.");

        var lazy = _cache.GetOrAdd(
            targetVersion,
            _ => new Lazy<PassiveTreeData>(() => LoadFromSource(source), LazyThreadSafetyMode.ExecutionAndPublication));

        return lazy.Value;
    }

    public PassiveTreeData RegisterExternalVersion(
        string version,
        string dataJson,
        TreeVersionInfo? manifest = null,
        bool persistToDisk = true)
    {
        if (string.IsNullOrWhiteSpace(version))
            throw new ArgumentException("Tree version cannot be empty.", nameof(version));

        if (string.IsNullOrWhiteSpace(dataJson))
            throw new ArgumentException("Passive tree JSON cannot be empty.", nameof(dataJson));

        var trimmedVersion = version.Trim();
        if (!SafeVersionRegex().IsMatch(trimmedVersion))
            throw new ArgumentException($"Invalid passive tree version identifier '{trimmedVersion}'.", nameof(version));

        var utf8Bytes = Encoding.UTF8.GetBytes(dataJson);
        var sha256 = Convert.ToHexStringLower(SHA256.HashData(utf8Bytes));

        var resolvedManifest = new TreeVersionInfo
        {
            Version = trimmedVersion,
            Source = manifest?.Source ?? "external",
            Commit = manifest?.Commit ?? string.Empty,
            ReleasedAt = string.IsNullOrWhiteSpace(manifest?.ReleasedAt)
                ? DateTimeOffset.UtcNow.ToString("O")
                : manifest.ReleasedAt,
            DataSha256 = string.IsNullOrWhiteSpace(manifest?.DataSha256) ? sha256 : manifest.DataSha256,
            LicenseNotice = manifest?.LicenseNotice ?? string.Empty,
            OrbitRadii = manifest?.OrbitRadii is { Count: > 0 } ? manifest.OrbitRadii : TreeConstants.DefaultOrbitRadii,
            SkillsPerOrbit = manifest?.SkillsPerOrbit is { Count: > 0 } ? manifest.SkillsPerOrbit : TreeConstants.DefaultSkillsPerOrbit,
            IsExternal = true
        };

        var parsed = OfficialTreeParser.ParseFromJson(dataJson, resolvedManifest);

        string? externalPath = null;
        if (persistToDisk)
        {
            var versionDir = Path.Combine(_externalRootDirectory, trimmedVersion);
            Directory.CreateDirectory(versionDir);

            externalPath = Path.Combine(versionDir, "data.json.gz");
            using (var fs = File.Create(externalPath))
            using (var gzip = new GZipStream(fs, CompressionLevel.Optimal))
            {
                gzip.Write(utf8Bytes, 0, utf8Bytes.Length);
            }

            var manifestPath = Path.Combine(versionDir, "manifest.json");
            var manifestJson = JsonSerializer.Serialize(resolvedManifest, ManifestJsonOptions);
            File.WriteAllText(manifestPath, manifestJson, Encoding.UTF8);
        }

        _sources[trimmedVersion] = new VersionSource(
            Manifest: resolvedManifest,
            EmbeddedResourceName: null,
            ExternalFilePath: externalPath,
            IsGzipped: true);

        _cache[trimmedVersion] = new Lazy<PassiveTreeData>(() => parsed, LazyThreadSafetyMode.ExecutionAndPublication);

        return parsed;
    }

    private PassiveTreeData LoadFromSource(VersionSource source)
    {
        if (!string.IsNullOrEmpty(source.ExternalFilePath))
        {
            using var fs = File.OpenRead(source.ExternalFilePath);
            return OfficialTreeParser.ParseFromStream(fs, source.IsGzipped, source.Manifest);
        }

        if (!string.IsNullOrEmpty(source.EmbeddedResourceName))
        {
            using var stream = _resourceAssembly.GetManifestResourceStream(source.EmbeddedResourceName)
                ?? throw new FileNotFoundException(
                    $"Embedded passive tree resource '{source.EmbeddedResourceName}' could not be opened.");

            return OfficialTreeParser.ParseFromStream(stream, source.IsGzipped, source.Manifest);
        }

        throw new InvalidOperationException($"No data source configured for passive tree version '{source.Manifest.Version}'.");
    }

    private void DiscoverEmbeddedVersions()
    {
        const string marker = ".PassiveTree.Data.";
        var resourceNames = _resourceAssembly.GetManifestResourceNames();

        var dataResources = new Dictionary<string, (string ResourceName, bool IsGzipped)>(StringComparer.OrdinalIgnoreCase);
        var manifestResources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var resName in resourceNames)
        {
            var idx = resName.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
                continue;

            var tail = resName[(idx + marker.Length)..];
            if (tail.EndsWith(".data.json.gz", StringComparison.OrdinalIgnoreCase))
            {
                var rawSegment = tail[..^".data.json.gz".Length];
                dataResources[rawSegment] = (resName, true);
            }
            else if (tail.EndsWith(".data.json", StringComparison.OrdinalIgnoreCase))
            {
                var rawSegment = tail[..^".data.json".Length];
                if (!dataResources.ContainsKey(rawSegment))
                    dataResources[rawSegment] = (resName, false);
            }
            else if (tail.EndsWith(".manifest.json", StringComparison.OrdinalIgnoreCase))
            {
                var rawSegment = tail[..^".manifest.json".Length];
                manifestResources[rawSegment] = resName;
            }
        }

        foreach (var (rawSegment, dataInfo) in dataResources)
        {
            TreeVersionInfo? manifest = null;
            if (manifestResources.TryGetValue(rawSegment, out var manifestResName))
            {
                using var stream = _resourceAssembly.GetManifestResourceStream(manifestResName);
                if (stream is not null)
                    manifest = TryDeserializeManifest(stream, isExternal: false);
            }

            var version = !string.IsNullOrWhiteSpace(manifest?.Version)
                ? manifest.Version
                : NormalizeEmbeddedVersionSegment(rawSegment);

            manifest ??= new TreeVersionInfo
            {
                Version = version,
                IsExternal = false
            };

            _sources[version] = new VersionSource(
                Manifest: manifest,
                EmbeddedResourceName: dataInfo.ResourceName,
                ExternalFilePath: null,
                IsGzipped: dataInfo.IsGzipped);
        }
    }

    private void DiscoverExternalVersions()
    {
        if (!Directory.Exists(_externalRootDirectory))
            return;

        foreach (var dir in Directory.GetDirectories(_externalRootDirectory))
        {
            var folderVersion = Path.GetFileName(dir);
            if (string.IsNullOrWhiteSpace(folderVersion))
                continue;

            var gzPath = Path.Combine(dir, "data.json.gz");
            var jsonPath = Path.Combine(dir, "data.json");

            string? dataPath = null;
            bool isGzipped = false;
            if (File.Exists(gzPath))
            {
                dataPath = gzPath;
                isGzipped = true;
            }
            else if (File.Exists(jsonPath))
            {
                dataPath = jsonPath;
                isGzipped = false;
            }

            if (dataPath is null)
                continue;

            TreeVersionInfo? manifest = null;
            var manifestPath = Path.Combine(dir, "manifest.json");
            if (File.Exists(manifestPath))
            {
                using var fs = File.OpenRead(manifestPath);
                manifest = TryDeserializeManifest(fs, isExternal: true);
            }

            var version = !string.IsNullOrWhiteSpace(manifest?.Version)
                ? manifest.Version
                : folderVersion;

            manifest ??= new TreeVersionInfo
            {
                Version = version,
                Source = "external",
                IsExternal = true
            };

            _sources[version] = new VersionSource(
                Manifest: manifest,
                EmbeddedResourceName: null,
                ExternalFilePath: dataPath,
                IsGzipped: isGzipped);
        }
    }

    private static TreeVersionInfo? TryDeserializeManifest(Stream stream, bool isExternal)
    {
        try
        {
            var raw = JsonSerializer.Deserialize<TreeVersionInfo>(stream, ManifestJsonOptions);
            if (raw is null)
                return null;

            return new TreeVersionInfo
            {
                Version = string.IsNullOrWhiteSpace(raw.Version) ? DefaultTreeVersion : raw.Version,
                Source = raw.Source ?? string.Empty,
                Commit = raw.Commit ?? string.Empty,
                ReleasedAt = raw.ReleasedAt ?? string.Empty,
                DataSha256 = raw.DataSha256 ?? string.Empty,
                LicenseNotice = raw.LicenseNotice ?? string.Empty,
                OrbitRadii = raw.OrbitRadii is { Count: > 0 } ? raw.OrbitRadii : TreeConstants.DefaultOrbitRadii,
                SkillsPerOrbit = raw.SkillsPerOrbit is { Count: > 0 } ? raw.SkillsPerOrbit : TreeConstants.DefaultSkillsPerOrbit,
                IsExternal = isExternal
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string NormalizeEmbeddedVersionSegment(string rawSegment)
    {
        // MSBuild prefixes dot-separated segments starting with a digit with '_' (e.g. "_1._0._0").
        return EmbeddedDigitPrefixRegex().Replace(rawSegment, "$1");
    }

    [GeneratedRegex(@"(?:^|(?<=\.))_(\d)", RegexOptions.Compiled)]
    private static partial Regex EmbeddedDigitPrefixRegex();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$", RegexOptions.Compiled)]
    private static partial Regex SafeVersionRegex();
}
