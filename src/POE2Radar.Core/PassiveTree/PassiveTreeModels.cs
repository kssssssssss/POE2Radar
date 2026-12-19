using System.Text.Json.Serialization;

namespace POE2Radar.Core.PassiveTree;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TreeNodeKind
{
    Root,
    Small,
    AttributeChoice,
    Notable,
    Keystone,
    JewelSocket,
    ClassStart,
    AscendancyStart,
    AscendancySmall,
    AscendancyNotable,
    MultipleChoice,
    MultipleChoiceOption,
    Mastery
}

public sealed class TreeVersionInfo
{
    public string Version { get; init; } = "1.0.0";
    public string Source { get; init; } = string.Empty;
    public string Commit { get; init; } = string.Empty;
    public string ReleasedAt { get; init; } = string.Empty;
    public string DataSha256 { get; init; } = string.Empty;
    public string LicenseNotice { get; init; } = string.Empty;
    public IReadOnlyList<int> OrbitRadii { get; init; } = TreeConstants.DefaultOrbitRadii;
    public IReadOnlyList<int> SkillsPerOrbit { get; init; } = TreeConstants.DefaultSkillsPerOrbit;
    public bool IsExternal { get; init; }
}

public sealed class TreeConstants
{
    public static readonly IReadOnlyList<int> DefaultOrbitRadii =
        [0, 82, 164, 334, 488, 657, 839, 250, 1076, 1320];

    public static readonly IReadOnlyList<int> DefaultSkillsPerOrbit =
        [1, 12, 24, 24, 72, 72, 72, 24, 72, 144];

    private static readonly double[] NonUniformAngles16Rad = CreateRadians(
        0, 30, 45, 60, 90, 120, 135, 150, 180, 210, 225, 240, 270, 300, 315, 330);

    private static readonly double[] NonUniformAngles40Rad = CreateRadians(
        0, 10, 20, 30, 40, 45, 50, 60, 70, 80,
        90, 100, 110, 120, 130, 135, 140, 150, 160, 170,
        180, 190, 200, 210, 220, 225, 230, 240, 250, 260,
        270, 280, 290, 300, 310, 315, 320, 330, 340, 350);

    public IReadOnlyList<int> OrbitRadii { get; init; } = DefaultOrbitRadii;
    public IReadOnlyList<int> SkillsPerOrbit { get; init; } = DefaultSkillsPerOrbit;
    public double MinX { get; init; }
    public double MinY { get; init; }
    public double MaxX { get; init; }
    public double MaxY { get; init; }

    public int GetOrbitRadius(int orbit)
    {
        if (orbit <= 0 || OrbitRadii.Count == 0)
            return 0;

        return orbit < OrbitRadii.Count ? OrbitRadii[orbit] : OrbitRadii[^1];
    }

    public int GetConnectionOrbitRadius(int connectionOrbit)
    {
        var absOrbit = Math.Abs(connectionOrbit);
        if (absOrbit == 0 || OrbitRadii.Count == 0)
            return 0;

        // In GGG PoE2 1.0.0 data.json, connection.orbit is 1-based over radii[2..9] (i.e. orbit + 1).
        var shifted = absOrbit + 1;
        if (shifted < OrbitRadii.Count)
            return OrbitRadii[shifted];

        return absOrbit < OrbitRadii.Count ? OrbitRadii[absOrbit] : OrbitRadii[^1];
    }

    public int GetSkillsInOrbit(int orbit)
    {
        if (orbit <= 0 || SkillsPerOrbit.Count == 0)
            return 1;

        return orbit < SkillsPerOrbit.Count ? SkillsPerOrbit[orbit] : SkillsPerOrbit[^1];
    }

    public double GetOrbitAngleRadians(int orbit, int orbitIndex)
    {
        if (orbit <= 0)
            return 0.0;

        var count = GetSkillsInOrbit(orbit);
        if (count <= 1)
            return 0.0;

        var normalizedIndex = ((orbitIndex % count) + count) % count;

        if (count == 16)
            return NonUniformAngles16Rad[normalizedIndex];

        if (count == 40)
            return NonUniformAngles40Rad[normalizedIndex];

        return 2.0 * Math.PI * normalizedIndex / count;
    }

    private static double[] CreateRadians(params int[] degrees)
    {
        var result = new double[degrees.Length];
        for (var i = 0; i < degrees.Length; i++)
            result[i] = degrees[i] * (Math.PI / 180.0);
        return result;
    }
}

public sealed class TreeAscendancyInfo
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string NameZh { get; init; } = string.Empty;
    public int ClassIndex { get; init; }
    public string ClassName { get; init; } = string.Empty;
    public bool IsAvailable { get; init; }
    public string? StartNodeId { get; init; }
    public double OffsetX { get; init; }
    public double OffsetY { get; init; }
    public string? FlavourText { get; init; }
    public string? Image { get; init; }
}

public sealed class TreeClassInfo
{
    public int Index { get; init; }
    public string Name { get; init; } = string.Empty;
    public string NameZh { get; init; } = string.Empty;
    public int BaseStrength { get; init; }
    public int BaseDexterity { get; init; }
    public int BaseIntelligence { get; init; }
    public string? StartNodeId { get; init; }
    public IReadOnlyList<TreeAscendancyInfo> Ascendancies { get; init; } = [];
}

public sealed class TreeGroup
{
    public int Id { get; init; }
    public double X { get; init; }
    public double Y { get; init; }
    public IReadOnlyList<int> Orbits { get; init; } = [];
    public IReadOnlyList<string> NodeIds { get; init; } = [];
}

public sealed class TreeVariantEffect
{
    public int EffectId { get; init; }
    public IReadOnlyList<string> RawStats { get; init; } = [];
    public IReadOnlyList<string> Stats { get; init; } = [];
    public IReadOnlyList<string> StatsZh { get; init; } = [];
}

public sealed class TreeNode
{
    public string Id { get; init; } = string.Empty;
    public string? CodeId { get; init; }
    public int SkillId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string NameZh { get; init; } = string.Empty;
    public TreeNodeKind Kind { get; init; }
    public string KindZh { get; init; } = string.Empty;
    public string? Icon { get; init; }
    public IReadOnlyList<string> RawStats { get; init; } = [];
    public IReadOnlyList<string> Stats { get; init; } = [];
    public IReadOnlyList<string> StatsZh { get; init; } = [];
    public IReadOnlyList<string> FlavourText { get; init; } = [];
    public int GroupId { get; init; }
    public int Orbit { get; init; }
    public int OrbitIndex { get; init; }
    public double X { get; init; }
    public double Y { get; init; }
    public double ComputedX { get; init; }
    public double ComputedY { get; init; }
    public double? ExportedX { get; init; }
    public double? ExportedY { get; init; }
    public double CoordDeltaPx { get; init; }
    public IReadOnlyList<int> ClassStartIndices { get; init; } = [];
    public string? AscendancyId { get; init; }
    public string? AscendancyName { get; init; }
    public bool IsClassStart { get; init; }
    public bool IsAscendancyStart { get; init; }
    public bool IsNotable { get; init; }
    public bool IsKeystone { get; init; }
    public bool IsJewelSocket { get; init; }
    public bool IsGenericAttribute { get; init; }
    public bool IsFree { get; init; }
    public bool IsBlighted { get; init; }
    public bool IsMastery { get; init; }
    public bool IsMultipleChoice { get; init; }
    public bool IsMultipleChoiceOption { get; init; }
    public bool IsMultipleChoiceVariant { get; init; }
    public string? MultipleChoiceParentId { get; init; }
    public bool HideConnection { get; init; }
    public int GrantedStrength { get; init; }
    public int GrantedDexterity { get; init; }
    public int GrantedIntelligence { get; init; }
    public int GrantedPassivePoints { get; init; }
    public int WeaponPassivePointsGranted { get; init; }
    public IReadOnlyList<string> OutIds { get; init; } = [];
    public IReadOnlyList<string> InIds { get; init; } = [];
    public IReadOnlyList<string> NeighborIds { get; internal set; } = [];
    public IReadOnlyList<TreeVariantEffect> VariantEffects { get; init; } = [];

    [JsonIgnore]
    public bool IsAscendancyNode => !string.IsNullOrEmpty(AscendancyId);
}

public sealed class TreeConnection
{
    public string FromId { get; init; } = string.Empty;
    public string ToId { get; init; } = string.Empty;
    public bool IsCurved { get; init; }
    public double ArcCenterX { get; init; }
    public double ArcCenterY { get; init; }
    public double ArcRadius { get; init; }
    public double StartAngle { get; init; }
    public double EndAngle { get; init; }
    public bool Anticlockwise { get; init; }
    public bool IsClassToAscendancyBridge { get; init; }
    public bool IsAscendancyConnection { get; init; }
    public string? AscendancyId { get; init; }
}

public sealed class PassiveTreeData
{
    private readonly Dictionary<int, TreeNode> _nodesBySkillId;
    private readonly Dictionary<int, TreeClassInfo> _classesByIndex;

    public PassiveTreeData(
        string treeName,
        TreeVersionInfo versionInfo,
        TreeConstants constants,
        IReadOnlyList<TreeClassInfo> classes,
        IReadOnlyDictionary<string, TreeAscendancyInfo> ascendancies,
        IReadOnlyDictionary<int, TreeGroup> groups,
        IReadOnlyDictionary<string, TreeNode> nodes,
        IReadOnlyList<TreeConnection> connections,
        IReadOnlyList<string> jewelSlotNodeIds,
        int skillOverrideCount,
        double maxCoordDeltaPx,
        double parseDurationMs)
    {
        TreeName = treeName;
        VersionInfo = versionInfo;
        Constants = constants;
        Classes = classes;
        Ascendancies = ascendancies;
        Groups = groups;
        Nodes = nodes;
        Connections = connections;
        JewelSlotNodeIds = jewelSlotNodeIds;
        SkillOverrideCount = skillOverrideCount;
        MaxCoordDeltaPx = maxCoordDeltaPx;
        ParseDurationMs = parseDurationMs;

        _nodesBySkillId = new Dictionary<int, TreeNode>(nodes.Count);
        foreach (var node in nodes.Values)
        {
            if (node.SkillId > 0)
                _nodesBySkillId[node.SkillId] = node;
        }

        _classesByIndex = new Dictionary<int, TreeClassInfo>(classes.Count);
        foreach (var cls in classes)
            _classesByIndex[cls.Index] = cls;
    }

    public string TreeName { get; }
    public TreeVersionInfo VersionInfo { get; }
    public TreeConstants Constants { get; }
    public IReadOnlyList<TreeClassInfo> Classes { get; }
    public IReadOnlyDictionary<string, TreeAscendancyInfo> Ascendancies { get; }
    public IReadOnlyDictionary<int, TreeGroup> Groups { get; }
    public IReadOnlyDictionary<string, TreeNode> Nodes { get; }
    public IReadOnlyList<TreeConnection> Connections { get; }
    public IReadOnlyList<string> JewelSlotNodeIds { get; }
    public int SkillOverrideCount { get; }
    public double MaxCoordDeltaPx { get; }
    public double ParseDurationMs { get; }

    public TreeNode? GetNode(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;

        return Nodes.TryGetValue(id, out var node) ? node : null;
    }

    public TreeNode? GetNode(int skillId)
    {
        return _nodesBySkillId.TryGetValue(skillId, out var node) ? node : null;
    }

    public IReadOnlyList<TreeNode> FindNodesByName(string query, int maxResults = 50)
    {
        if (string.IsNullOrWhiteSpace(query) || maxResults <= 0)
            return [];

        var trimmed = query.Trim();
        var exact = new List<TreeNode>();
        var prefix = new List<TreeNode>();
        var contains = new List<TreeNode>();

        foreach (var node in Nodes.Values)
        {
            if (node.Kind == TreeNodeKind.Root)
                continue;

            var name = node.Name;
            var nameZh = node.NameZh;

            if (string.Equals(name, trimmed, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(nameZh, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                exact.Add(node);
            }
            else if (name.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase) ||
                     nameZh.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase))
            {
                prefix.Add(node);
            }
            else if (name.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ||
                     nameZh.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
            {
                contains.Add(node);
            }
        }

        var results = new List<TreeNode>(Math.Min(maxResults, exact.Count + prefix.Count + contains.Count));
        AppendUpTo(results, exact, maxResults);
        AppendUpTo(results, prefix, maxResults);
        AppendUpTo(results, contains, maxResults);
        return results;
    }

    public TreeClassInfo? GetClassByIndex(int index)
    {
        return _classesByIndex.TryGetValue(index, out var cls) ? cls : null;
    }

    public TreeClassInfo? GetClassByName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;

        var trimmed = name.Trim();
        foreach (var cls in Classes)
        {
            if (string.Equals(cls.Name, trimmed, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(cls.NameZh, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return cls;
            }
        }

        return null;
    }

    public TreeAscendancyInfo? GetAscendancy(string idOrName)
    {
        if (string.IsNullOrWhiteSpace(idOrName))
            return null;

        var trimmed = idOrName.Trim();
        if (Ascendancies.TryGetValue(trimmed, out var byId))
            return byId;

        foreach (var asc in Ascendancies.Values)
        {
            if (string.Equals(asc.Name, trimmed, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(asc.NameZh, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return asc;
            }
        }

        return null;
    }

    private static void AppendUpTo(List<TreeNode> target, List<TreeNode> source, int maxResults)
    {
        for (var i = 0; i < source.Count && target.Count < maxResults; i++)
            target.Add(source[i]);
    }
}
