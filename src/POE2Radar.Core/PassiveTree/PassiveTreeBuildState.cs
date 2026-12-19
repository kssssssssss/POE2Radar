using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace POE2Radar.Core.PassiveTree;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TreeAllocationLayer
{
    Main = 0,
    WeaponSet1 = 1,
    WeaponSet2 = 2
}

public sealed class TreeBuildSnapshot
{
    public string TreeVersion { get; set; } = PassiveTreeRepository.DefaultTreeVersion;
    public string Name { get; set; } = "New Build";
    public string NameZh { get; set; } = "新建构筑";
    public int ClassIndex { get; set; } = 2;
    public string? AscendancyId { get; set; }
    public int MaxNormalPoints { get; set; } = 123;
    public int MaxAscendancyPoints { get; set; } = 8;
    public int MaxWeaponSetPoints { get; set; } = 24;
    public List<string> AllocatedNodeIds { get; set; } = [];
    public List<string> WeaponSet1NodeIds { get; set; } = [];
    public List<string> WeaponSet2NodeIds { get; set; } = [];
    public Dictionary<string, string> AttributeChoices { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, int> VariantChoices { get; set; } = new(StringComparer.Ordinal);

    public TreeBuildSnapshot Clone()
    {
        return new TreeBuildSnapshot
        {
            TreeVersion = TreeVersion,
            Name = Name,
            NameZh = NameZh,
            ClassIndex = ClassIndex,
            AscendancyId = AscendancyId,
            MaxNormalPoints = MaxNormalPoints,
            MaxAscendancyPoints = MaxAscendancyPoints,
            MaxWeaponSetPoints = MaxWeaponSetPoints,
            AllocatedNodeIds = [.. AllocatedNodeIds],
            WeaponSet1NodeIds = [.. WeaponSet1NodeIds],
            WeaponSet2NodeIds = [.. WeaponSet2NodeIds],
            AttributeChoices = new Dictionary<string, string>(AttributeChoices, StringComparer.Ordinal),
            VariantChoices = new Dictionary<string, int>(VariantChoices, StringComparer.Ordinal)
        };
    }
}

public sealed record TreePointUsage(
    int NormalMainUsed,
    int WeaponSet1Used,
    int WeaponSet2Used,
    int TotalNormalBudgetUsed,
    int NormalBudgetMax,
    int AscendancyUsed,
    int AscendancyMax,
    int WeaponSetBudgetMax)
{
    public int NormalRemaining => NormalBudgetMax - TotalNormalBudgetUsed;
    public int AscendancyRemaining => AscendancyMax - AscendancyUsed;
    public int WeaponSet1Remaining => Math.Min(WeaponSetBudgetMax - WeaponSet1Used, NormalBudgetMax - (NormalMainUsed + WeaponSet1Used));
    public int WeaponSet2Remaining => Math.Min(WeaponSetBudgetMax - WeaponSet2Used, NormalBudgetMax - (NormalMainUsed + WeaponSet2Used));
}

public sealed record TreePathPreview(
    bool Reachable,
    string TargetNodeId,
    TreeAllocationLayer Layer,
    bool IsAscendancy,
    List<string> NodesToAllocate,
    int PointCost,
    string? Reason,
    string? ReasonZh);

public sealed record TreeMutationResult(
    bool Success,
    TreeBuildSnapshot Build,
    TreePointUsage Points,
    List<string> AddedNodeIds,
    List<string> RemovedNodeIds,
    List<string> DependentOrphanIds,
    string? Error,
    string? ErrorZh);

public sealed record TreeValidationResult(
    bool Valid,
    TreePointUsage Points,
    List<string> DisconnectedNormalIds,
    List<string> DisconnectedAscendancyIds,
    List<string> DisconnectedSet1Ids,
    List<string> DisconnectedSet2Ids,
    List<string> Errors,
    List<string> ErrorsZh);

public sealed record TreeStatValue(
    string Key,
    string LabelEn,
    string LabelZh,
    double Value,
    string Unit);

public sealed record UnimplementedMechanicNote(
    string NodeId,
    string NodeName,
    string NodeNameZh,
    string StatEn,
    string StatZh,
    string ReasonEn,
    string ReasonZh);

public sealed record TreeLayerStats(
    List<TreeStatValue> AggregatedStats,
    List<string> RawStatsEn,
    List<string> RawStatsZh,
    int TotalStrength,
    int TotalDexterity,
    int TotalIntelligence);

public sealed record TreeStatReport(
    TreePointUsage Points,
    TreeValidationResult Validation,
    TreeLayerStats Main,
    TreeLayerStats WeaponSet1,
    TreeLayerStats WeaponSet2,
    List<UnimplementedMechanicNote> UnimplementedMechanics,
    string DpsPolicyEn,
    string DpsPolicyZh);

public sealed record TreeStatDelta(
    string Key,
    string LabelEn,
    string LabelZh,
    double ValueA,
    double ValueB,
    double Delta,
    string Unit);

public sealed record TreeBuildComparison(
    string BuildAName,
    string BuildBName,
    TreePointUsage PointsA,
    TreePointUsage PointsB,
    List<string> AddedMainNodeIds,
    List<string> RemovedMainNodeIds,
    List<string> AddedSet1NodeIds,
    List<string> RemovedSet1NodeIds,
    List<string> AddedSet2NodeIds,
    List<string> RemovedSet2NodeIds,
    Dictionary<string, (string? Before, string? After)> ChangedAttributeChoices,
    List<TreeStatDelta> MainStatDeltas,
    List<TreeStatDelta> Set1StatDeltas,
    List<TreeStatDelta> Set2StatDeltas);

public sealed record CandidateNodePlan(
    string NodeId,
    string Name,
    string NameZh,
    bool AlreadyAllocated,
    bool Reachable,
    bool IsAscendancy,
    int PointCost,
    List<string> PathNodeIds,
    string? Reason,
    string? ReasonZh);

public sealed record TreeCandidatePlanReport(
    List<CandidateNodePlan> IndividualCandidates,
    List<string> CombinedOrderedNodesToAllocate,
    int CombinedTotalPointCost,
    List<string> UnreachableCandidateIds);

public static class PassiveTreeSerializer
{
    public const string ShareCodePrefix = "POE2TREE1:";
    private const int MaxDecompressedBytes = 4 * 1024 * 1024;

    private static readonly JsonSerializerOptions IndentedJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly JsonSerializerOptions CompactJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static string ExportJson(TreeBuildSnapshot build, bool indented = true)
    {
        ArgumentNullException.ThrowIfNull(build);
        return JsonSerializer.Serialize(build, indented ? IndentedJsonOptions : CompactJsonOptions);
    }

    public static TreeBuildSnapshot ImportJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new FormatException("Build JSON cannot be empty.");

        TreeBuildSnapshot? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<TreeBuildSnapshot>(json, IndentedJsonOptions);
        }
        catch (JsonException ex)
        {
            throw new FormatException($"Invalid passive tree build JSON: {ex.Message}", ex);
        }

        if (parsed is null)
            throw new FormatException("Build JSON deserialized to null.");

        return Normalize(parsed);
    }

    public static string ExportShareCode(TreeBuildSnapshot build)
    {
        ArgumentNullException.ThrowIfNull(build);
        var compactJson = JsonSerializer.Serialize(build, CompactJsonOptions);
        var utf8 = Encoding.UTF8.GetBytes(compactJson);

        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            gzip.Write(utf8, 0, utf8.Length);
        }

        var encoded = Base64UrlEncode(output.ToArray());
        return ShareCodePrefix + encoded;
    }

    public static TreeBuildSnapshot ImportShareCode(string code)
    {
        if (string.IsNullOrWhiteSpace(code))
            throw new FormatException("Share code or build JSON cannot be empty.");

        var trimmed = code.Trim();
        if (trimmed.StartsWith('{'))
            return ImportJson(trimmed);

        if (!trimmed.StartsWith(ShareCodePrefix, StringComparison.OrdinalIgnoreCase))
            throw new FormatException($"Unsupported share code format. Expected '{ShareCodePrefix}...' or raw JSON.");

        var payload = trimmed[ShareCodePrefix.Length..].Trim();
        if (payload.Length == 0)
            throw new FormatException("Share code payload is empty.");

        byte[] compressed;
        try
        {
            compressed = Base64UrlDecode(payload);
        }
        catch (FormatException ex)
        {
            throw new FormatException($"Invalid Base64Url payload in share code: {ex.Message}", ex);
        }

        try
        {
            using var input = new MemoryStream(compressed);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            var buffer = new byte[4096];
            int totalRead = 0;
            int read;
            while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0)
            {
                totalRead += read;
                if (totalRead > MaxDecompressedBytes)
                    throw new FormatException("Share code payload exceeds maximum allowed size.");

                output.Write(buffer, 0, read);
            }

            var json = Encoding.UTF8.GetString(output.ToArray());
            return ImportJson(json);
        }
        catch (InvalidDataException ex)
        {
            throw new FormatException($"Corrupted GZip payload in share code: {ex.Message}", ex);
        }
    }

    private static TreeBuildSnapshot Normalize(TreeBuildSnapshot raw)
    {
        return new TreeBuildSnapshot
        {
            TreeVersion = string.IsNullOrWhiteSpace(raw.TreeVersion)
                ? PassiveTreeRepository.DefaultTreeVersion
                : raw.TreeVersion.Trim(),
            Name = string.IsNullOrWhiteSpace(raw.Name) ? "Imported Build" : raw.Name.Trim(),
            NameZh = string.IsNullOrWhiteSpace(raw.NameZh) ? "导入构筑" : raw.NameZh.Trim(),
            ClassIndex = raw.ClassIndex,
            AscendancyId = string.IsNullOrWhiteSpace(raw.AscendancyId) ? null : raw.AscendancyId.Trim(),
            MaxNormalPoints = raw.MaxNormalPoints > 0 ? raw.MaxNormalPoints : 123,
            MaxAscendancyPoints = raw.MaxAscendancyPoints >= 0 ? raw.MaxAscendancyPoints : 8,
            MaxWeaponSetPoints = raw.MaxWeaponSetPoints >= 0 ? raw.MaxWeaponSetPoints : 24,
            AllocatedNodeIds = DeduplicateIds(raw.AllocatedNodeIds),
            WeaponSet1NodeIds = DeduplicateIds(raw.WeaponSet1NodeIds),
            WeaponSet2NodeIds = DeduplicateIds(raw.WeaponSet2NodeIds),
            AttributeChoices = raw.AttributeChoices is null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : new Dictionary<string, string>(raw.AttributeChoices, StringComparer.Ordinal),
            VariantChoices = raw.VariantChoices is null
                ? new Dictionary<string, int>(StringComparer.Ordinal)
                : new Dictionary<string, int>(raw.VariantChoices, StringComparer.Ordinal)
        };
    }

    private static List<string> DeduplicateIds(List<string>? ids)
    {
        if (ids is null || ids.Count == 0)
            return [];

        var result = new List<string>(ids.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            if (string.IsNullOrWhiteSpace(id))
                continue;

            var trimmed = id.Trim();
            if (seen.Add(trimmed))
                result.Add(trimmed);
        }

        return result;
    }

    private static string Base64UrlEncode(byte[] bytes)
    {
        return Convert.ToBase64String(bytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }

    private static byte[] Base64UrlDecode(string encoded)
    {
        var base64 = encoded.Replace('-', '+').Replace('_', '/');
        var mod = base64.Length % 4;
        if (mod == 2)
            base64 += "==";
        else if (mod == 3)
            base64 += "=";
        else if (mod == 1)
            throw new FormatException("Invalid Base64Url string length.");

        return Convert.FromBase64String(base64);
    }
}
