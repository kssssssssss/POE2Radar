using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;

namespace POE2Radar.Core.PassiveTree;

public static class OfficialTreeParser
{
    private const string RootNodeId = "root";

    private readonly record struct RawConnectionMeta(int Orbit, double? OrbitX, double? OrbitY);

    private sealed class AscendancyBuilder
    {
        public string Id { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public int ClassIndex { get; init; }
        public string ClassName { get; init; } = string.Empty;
        public bool IsAvailable { get; init; }
        public string? StartNodeId { get; set; }
        public double OffsetX { get; init; }
        public double OffsetY { get; init; }
        public string? FlavourText { get; init; }
        public string? Image { get; init; }
    }

    private sealed class ClassBuilder
    {
        public int Index { get; init; }
        public string Name { get; init; } = string.Empty;
        public int BaseStrength { get; init; }
        public int BaseDexterity { get; init; }
        public int BaseIntelligence { get; init; }
        public string? StartNodeId { get; set; }
        public List<AscendancyBuilder> Ascendancies { get; } = [];
    }

    public static PassiveTreeData ParseFromJson(string json, TreeVersionInfo? versionInfo = null)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new ArgumentException("Passive tree JSON cannot be empty.", nameof(json));

        var sw = Stopwatch.StartNew();
        using var document = JsonDocument.Parse(json);
        return ParseDocument(document, versionInfo, sw);
    }

    public static PassiveTreeData ParseFromStream(Stream stream, bool gzipped, TreeVersionInfo? versionInfo = null)
    {
        ArgumentNullException.ThrowIfNull(stream);

        var sw = Stopwatch.StartNew();
        if (gzipped)
        {
            using var gzip = new GZipStream(stream, CompressionMode.Decompress, leaveOpen: true);
            using var document = JsonDocument.Parse(gzip);
            return ParseDocument(document, versionInfo, sw);
        }

        using (var document = JsonDocument.Parse(stream))
        {
            return ParseDocument(document, versionInfo, sw);
        }
    }

    private static PassiveTreeData ParseDocument(JsonDocument document, TreeVersionInfo? versionInfo, Stopwatch sw)
    {
        var root = document.RootElement;
        var resolvedVersion = versionInfo ?? new TreeVersionInfo();

        var treeName = GetString(root, "tree") ?? "Default";
        var minX = GetDouble(root, "min_x") ?? 0.0;
        var minY = GetDouble(root, "min_y") ?? 0.0;
        var maxX = GetDouble(root, "max_x") ?? 0.0;
        var maxY = GetDouble(root, "max_y") ?? 0.0;

        var orbitRadii = resolvedVersion.OrbitRadii.Count > 0
            ? resolvedVersion.OrbitRadii
            : TreeConstants.DefaultOrbitRadii;
        var skillsPerOrbit = resolvedVersion.SkillsPerOrbit.Count > 0
            ? resolvedVersion.SkillsPerOrbit
            : TreeConstants.DefaultSkillsPerOrbit;

        var constants = new TreeConstants
        {
            OrbitRadii = orbitRadii,
            SkillsPerOrbit = skillsPerOrbit,
            MinX = minX,
            MinY = minY,
            MaxX = maxX,
            MaxY = maxY
        };

        var jewelSlotNodeIds = ParseJewelSlots(root);
        var skillOverrideCount = root.TryGetProperty("skillOverrides", out var overridesEl) &&
                                 overridesEl.ValueKind == JsonValueKind.Object
            ? CountProperties(overridesEl)
            : 0;

        var groups = ParseGroups(root);
        var (classBuilders, ascendancyBuilders) = ParseClasses(root);

        var nodes = new Dictionary<string, TreeNode>(6000, StringComparer.Ordinal);
        var rawConnections = new Dictionary<(string From, string To), RawConnectionMeta>();
        var maxCoordDeltaPx = 0.0;

        if (root.TryGetProperty("nodes", out var nodesEl) && nodesEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in nodesEl.EnumerateObject())
            {
                var nodeId = prop.Name;
                var el = prop.Value;
                if (el.ValueKind != JsonValueKind.Object)
                    continue;

                var node = ParseNode(
                    nodeId,
                    el,
                    groups,
                    constants,
                    classBuilders,
                    ascendancyBuilders,
                    rawConnections,
                    ref maxCoordDeltaPx);

                nodes[nodeId] = node;
            }
        }

        var classes = BuildClasses(classBuilders);
        var ascendancies = BuildAscendancies(ascendancyBuilders);
        var connections = BuildGraphAndConnections(nodes, groups, constants, rawConnections);

        sw.Stop();

        return new PassiveTreeData(
            treeName: treeName,
            versionInfo: resolvedVersion,
            constants: constants,
            classes: classes,
            ascendancies: ascendancies,
            groups: groups,
            nodes: nodes,
            connections: connections,
            jewelSlotNodeIds: jewelSlotNodeIds,
            skillOverrideCount: skillOverrideCount,
            maxCoordDeltaPx: maxCoordDeltaPx,
            parseDurationMs: sw.Elapsed.TotalMilliseconds);
    }

    private static List<string> ParseJewelSlots(JsonElement root)
    {
        var result = new List<string>();
        if (!root.TryGetProperty("jewelSlots", out var el) || el.ValueKind != JsonValueKind.Array)
            return result;

        foreach (var item in el.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var intVal))
                result.Add(intVal.ToString());
            else if (item.ValueKind == JsonValueKind.String)
            {
                var strVal = item.GetString();
                if (!string.IsNullOrEmpty(strVal))
                    result.Add(strVal);
            }
        }

        return result;
    }

    private static Dictionary<int, TreeGroup> ParseGroups(JsonElement root)
    {
        var groups = new Dictionary<int, TreeGroup>(2200);
        if (!root.TryGetProperty("groups", out var groupsEl) || groupsEl.ValueKind != JsonValueKind.Object)
            return groups;

        foreach (var prop in groupsEl.EnumerateObject())
        {
            if (!int.TryParse(prop.Name, out var groupId))
                continue;

            var el = prop.Value;
            if (el.ValueKind != JsonValueKind.Object)
                continue;

            var x = GetDouble(el, "x") ?? 0.0;
            var y = GetDouble(el, "y") ?? 0.0;
            var orbits = GetIntArray(el, "orbits");
            var nodeIds = GetStringArray(el, "nodes");

            groups[groupId] = new TreeGroup
            {
                Id = groupId,
                X = x,
                Y = y,
                Orbits = orbits,
                NodeIds = nodeIds
            };
        }

        return groups;
    }

    private static (List<ClassBuilder> Classes, Dictionary<string, AscendancyBuilder> Ascendancies) ParseClasses(JsonElement root)
    {
        var classes = new List<ClassBuilder>(12);
        var ascendancies = new Dictionary<string, AscendancyBuilder>(StringComparer.OrdinalIgnoreCase);

        if (!root.TryGetProperty("classes", out var classesEl) || classesEl.ValueKind != JsonValueKind.Array)
            return (classes, ascendancies);

        var index = 0;
        foreach (var el in classesEl.EnumerateArray())
        {
            var className = GetString(el, "name") ?? $"Class{index}";
            var cls = new ClassBuilder
            {
                Index = index,
                Name = className,
                BaseStrength = GetInt(el, "base_str"),
                BaseDexterity = GetInt(el, "base_dex"),
                BaseIntelligence = GetInt(el, "base_int")
            };

            if (el.TryGetProperty("ascendancies", out var ascEl) && ascEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in ascEl.EnumerateArray())
                {
                    var ascId = GetString(a, "id") ?? string.Empty;
                    var ascName = GetString(a, "name");
                    var isAvailable = !string.IsNullOrWhiteSpace(ascName);

                    var asc = new AscendancyBuilder
                    {
                        Id = ascId,
                        Name = ascName ?? string.Empty,
                        ClassIndex = index,
                        ClassName = className,
                        IsAvailable = isAvailable,
                        OffsetX = GetDouble(a, "offsetX") ?? 0.0,
                        OffsetY = GetDouble(a, "offsetY") ?? 0.0,
                        FlavourText = GetString(a, "flavourText"),
                        Image = GetString(a, "image")
                    };

                    cls.Ascendancies.Add(asc);
                    if (!string.IsNullOrEmpty(ascId))
                        ascendancies[ascId] = asc;
                }
            }

            classes.Add(cls);
            index++;
        }

        return (classes, ascendancies);
    }

    private static TreeNode ParseNode(
        string nodeId,
        JsonElement el,
        Dictionary<int, TreeGroup> groups,
        TreeConstants constants,
        List<ClassBuilder> classBuilders,
        Dictionary<string, AscendancyBuilder> ascendancyBuilders,
        Dictionary<(string From, string To), RawConnectionMeta> rawConnections,
        ref double maxCoordDeltaPx)
    {
        var isRoot = string.Equals(nodeId, RootNodeId, StringComparison.Ordinal);

        string? codeId = null;
        int skillId = 0;
        string name = string.Empty;
        string? icon = null;
        int groupId = 0;
        int orbit = 0;
        int orbitIndex = 0;
        double? exportedX = null;
        double? exportedY = null;

        IReadOnlyList<int> classStartIndices = [];
        string? ascendancyId = null;
        bool isAscendancyStart = false;
        bool isNotable = false;
        bool isKeystone = false;
        bool isJewelSocket = false;
        bool isGenericAttribute = false;
        bool isFree = false;
        bool isBlighted = false;
        bool isMastery = false;
        bool isMultipleChoice = false;
        bool isMultipleChoiceOption = false;
        bool isMultipleChoiceVariant = false;
        string? multipleChoiceParentId = null;
        bool hideConnection = false;

        int grantedStrength = 0;
        int grantedDexterity = 0;
        int grantedIntelligence = 0;
        int grantedPassivePoints = 0;
        int passivePointsGranted = 0;
        int weaponPassivePointsGranted = 0;

        IReadOnlyList<string> outIds = [];
        IReadOnlyList<string> inIds = [];
        IReadOnlyList<string> rawStats = [];
        IReadOnlyList<string> flavourText = [];
        List<TreeVariantEffect> variantEffects = [];

        foreach (var prop in el.EnumerateObject())
        {
            var v = prop.Value;
            switch (prop.Name)
            {
                case "id":
                    if (v.ValueKind == JsonValueKind.String) codeId = v.GetString();
                    break;
                case "skill":
                    if (v.ValueKind == JsonValueKind.Number) v.TryGetInt32(out skillId);
                    break;
                case "name":
                    if (v.ValueKind == JsonValueKind.String) name = v.GetString() ?? string.Empty;
                    break;
                case "icon":
                    if (v.ValueKind == JsonValueKind.String) icon = v.GetString();
                    break;
                case "group":
                    if (v.ValueKind == JsonValueKind.Number) v.TryGetInt32(out groupId);
                    break;
                case "orbit":
                    if (v.ValueKind == JsonValueKind.Number) v.TryGetInt32(out orbit);
                    break;
                case "orbitIndex":
                    if (v.ValueKind == JsonValueKind.Number) v.TryGetInt32(out orbitIndex);
                    break;
                case "x":
                    if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var vx)) exportedX = vx;
                    break;
                case "y":
                    if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var vy)) exportedY = vy;
                    break;
                case "classStartIndex":
                    classStartIndices = ReadIntArray(v);
                    break;
                case "ascendancyId":
                    if (v.ValueKind == JsonValueKind.String) ascendancyId = v.GetString();
                    break;
                case "isAscendancyStart":
                    isAscendancyStart = v.ValueKind == JsonValueKind.True;
                    break;
                case "isNotable":
                    isNotable = v.ValueKind == JsonValueKind.True;
                    break;
                case "isKeystone":
                    isKeystone = v.ValueKind == JsonValueKind.True;
                    break;
                case "isJewelSocket":
                    isJewelSocket = v.ValueKind == JsonValueKind.True;
                    break;
                case "isGenericAttribute":
                    isGenericAttribute = v.ValueKind == JsonValueKind.True;
                    break;
                case "isFree":
                    isFree = v.ValueKind == JsonValueKind.True;
                    break;
                case "isBlighted":
                    isBlighted = v.ValueKind == JsonValueKind.True;
                    break;
                case "isMastery":
                    isMastery = v.ValueKind == JsonValueKind.True;
                    break;
                case "isMultipleChoice":
                    isMultipleChoice = v.ValueKind == JsonValueKind.True;
                    break;
                case "isMultipleChoiceOption":
                    isMultipleChoiceOption = v.ValueKind == JsonValueKind.True;
                    break;
                case "isMultipleChoiceVariant":
                    isMultipleChoiceVariant = v.ValueKind == JsonValueKind.True;
                    break;
                case "multipleChoiceParent":
                    if (v.ValueKind == JsonValueKind.String) multipleChoiceParentId = v.GetString();
                    else if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var mp)) multipleChoiceParentId = mp.ToString();
                    break;
                case "hideConnection":
                    hideConnection = v.ValueKind == JsonValueKind.True;
                    break;
                case "grantedStrength":
                    if (v.ValueKind == JsonValueKind.Number) v.TryGetInt32(out grantedStrength);
                    break;
                case "grantedDexterity":
                    if (v.ValueKind == JsonValueKind.Number) v.TryGetInt32(out grantedDexterity);
                    break;
                case "grantedIntelligence":
                    if (v.ValueKind == JsonValueKind.Number) v.TryGetInt32(out grantedIntelligence);
                    break;
                case "grantedPassivePoints":
                    if (v.ValueKind == JsonValueKind.Number) v.TryGetInt32(out grantedPassivePoints);
                    break;
                case "passivePointsGranted":
                    if (v.ValueKind == JsonValueKind.Number) v.TryGetInt32(out passivePointsGranted);
                    break;
                case "weaponPassivePointsGranted":
                    if (v.ValueKind == JsonValueKind.Number) v.TryGetInt32(out weaponPassivePointsGranted);
                    break;
                case "out":
                    outIds = ReadStringArray(v);
                    break;
                case "in":
                    inIds = ReadStringArray(v);
                    break;
                case "stats":
                    rawStats = ReadStringArray(v);
                    break;
                case "flavourText":
                    flavourText = ReadStringArray(v);
                    break;
                case "variantEffects":
                    variantEffects = ParseVariantEffectsArray(v);
                    break;
                case "connections":
                    if (!isRoot && v.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var c in v.EnumerateArray())
                        {
                            var toId = GetStringOrIntAsString(c, "to");
                            if (string.IsNullOrEmpty(toId) || string.Equals(toId, RootNodeId, StringComparison.Ordinal))
                                continue;

                            var connOrbit = GetInt(c, "orbit");
                            var orbitX = GetDouble(c, "orbitX");
                            var orbitY = GetDouble(c, "orbitY");
                            var key = CanonicalEdge(nodeId, toId);

                            if (connOrbit != 0 || !rawConnections.ContainsKey(key))
                                rawConnections[key] = new RawConnectionMeta(connOrbit, orbitX, orbitY);
                        }
                    }
                    break;
            }
        }

        if (grantedPassivePoints == 0)
            grantedPassivePoints = passivePointsGranted;

        double computedX = 0.0;
        double computedY = 0.0;
        double coordDeltaPx = 0.0;

        if (!isRoot && groups.TryGetValue(groupId, out var group))
        {
            var radius = constants.GetOrbitRadius(orbit);
            var angle = constants.GetOrbitAngleRadians(orbit, orbitIndex);
            computedX = group.X + Math.Sin(angle) * radius;
            computedY = group.Y - Math.Cos(angle) * radius;

            if (exportedX.HasValue && exportedY.HasValue)
            {
                coordDeltaPx = double.Hypot(exportedX.Value - computedX, exportedY.Value - computedY);
                if (coordDeltaPx > maxCoordDeltaPx)
                    maxCoordDeltaPx = coordDeltaPx;
            }
        }

        var finalX = exportedX ?? computedX;
        var finalY = exportedY ?? computedY;

        var isClassStart = classStartIndices.Count > 0;
        var kind = ClassifyNode(
            isRoot,
            isClassStart,
            isAscendancyStart,
            isKeystone,
            isJewelSocket,
            isMastery,
            isMultipleChoiceOption,
            isMultipleChoice,
            !string.IsNullOrEmpty(ascendancyId),
            isNotable,
            isGenericAttribute);

        if (isClassStart)
        {
            foreach (var classIdx in classStartIndices)
            {
                if (classIdx >= 0 && classIdx < classBuilders.Count)
                    classBuilders[classIdx].StartNodeId = nodeId;
            }
        }

        string? ascendancyName = null;
        if (!string.IsNullOrEmpty(ascendancyId) &&
            ascendancyBuilders.TryGetValue(ascendancyId, out var ascBuilder))
        {
            ascendancyName = string.IsNullOrEmpty(ascBuilder.Name) ? null : ascBuilder.Name;
            if (isAscendancyStart)
                ascBuilder.StartNodeId = nodeId;
        }

        var cleanStats = rawStats.Count == 0 ? Array.Empty<string>() : new string[rawStats.Count];
        var statsZh = rawStats.Count == 0 ? Array.Empty<string>() : new string[rawStats.Count];
        for (var i = 0; i < rawStats.Count; i++)
        {
            var cleaned = PassiveTreeLocalization.CleanStatText(rawStats[i]);
            cleanStats[i] = cleaned;
            statsZh[i] = PassiveTreeLocalization.TranslateStatLineZh(cleaned);
        }

        return new TreeNode
        {
            Id = nodeId,
            CodeId = codeId,
            SkillId = skillId,
            Name = name,
            NameZh = isRoot
                ? PassiveTreeLocalization.GetNodeKindZh(TreeNodeKind.Root)
                : PassiveTreeLocalization.GetNodeNameZh(name, kind),
            Kind = kind,
            KindZh = PassiveTreeLocalization.GetNodeKindZh(kind),
            Icon = icon,
            RawStats = rawStats,
            Stats = cleanStats,
            StatsZh = statsZh,
            FlavourText = flavourText,
            GroupId = groupId,
            Orbit = orbit,
            OrbitIndex = orbitIndex,
            X = finalX,
            Y = finalY,
            ComputedX = computedX,
            ComputedY = computedY,
            ExportedX = exportedX,
            ExportedY = exportedY,
            CoordDeltaPx = coordDeltaPx,
            ClassStartIndices = classStartIndices,
            AscendancyId = ascendancyId,
            AscendancyName = ascendancyName,
            IsClassStart = isClassStart,
            IsAscendancyStart = isAscendancyStart,
            IsNotable = isNotable,
            IsKeystone = isKeystone,
            IsJewelSocket = isJewelSocket,
            IsGenericAttribute = isGenericAttribute,
            IsFree = isFree,
            IsBlighted = isBlighted,
            IsMastery = isMastery,
            IsMultipleChoice = isMultipleChoice,
            IsMultipleChoiceOption = isMultipleChoiceOption,
            IsMultipleChoiceVariant = isMultipleChoiceVariant,
            MultipleChoiceParentId = multipleChoiceParentId,
            HideConnection = hideConnection,
            GrantedStrength = grantedStrength,
            GrantedDexterity = grantedDexterity,
            GrantedIntelligence = grantedIntelligence,
            GrantedPassivePoints = grantedPassivePoints,
            WeaponPassivePointsGranted = weaponPassivePointsGranted,
            OutIds = outIds,
            InIds = inIds,
            VariantEffects = variantEffects
        };
    }

    private static List<TreeVariantEffect> ParseVariantEffectsArray(JsonElement veEl)
    {
        if (veEl.ValueKind != JsonValueKind.Array)
            return [];

        var list = new List<TreeVariantEffect>();
        foreach (var item in veEl.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                continue;

            var effectId = GetInt(item, "effect");
            var rawStats = GetStringArray(item, "stats");
            var cleanStats = new string[rawStats.Count];
            var statsZh = new string[rawStats.Count];
            for (var i = 0; i < rawStats.Count; i++)
            {
                var cleaned = PassiveTreeLocalization.CleanStatText(rawStats[i]);
                cleanStats[i] = cleaned;
                statsZh[i] = PassiveTreeLocalization.TranslateStatLineZh(cleaned);
            }

            list.Add(new TreeVariantEffect
            {
                EffectId = effectId,
                RawStats = rawStats,
                Stats = cleanStats,
                StatsZh = statsZh
            });
        }

        return list;
    }

    private static List<TreeClassInfo> BuildClasses(List<ClassBuilder> builders)
    {
        var result = new List<TreeClassInfo>(builders.Count);
        foreach (var cls in builders)
        {
            var ascList = new List<TreeAscendancyInfo>(cls.Ascendancies.Count);
            foreach (var asc in cls.Ascendancies)
            {
                ascList.Add(new TreeAscendancyInfo
                {
                    Id = asc.Id,
                    Name = asc.Name,
                    NameZh = asc.IsAvailable ? PassiveTreeLocalization.GetAscendancyNameZh(asc.Name) : string.Empty,
                    ClassIndex = asc.ClassIndex,
                    ClassName = asc.ClassName,
                    IsAvailable = asc.IsAvailable,
                    StartNodeId = asc.StartNodeId,
                    OffsetX = asc.OffsetX,
                    OffsetY = asc.OffsetY,
                    FlavourText = asc.FlavourText,
                    Image = asc.Image
                });
            }

            result.Add(new TreeClassInfo
            {
                Index = cls.Index,
                Name = cls.Name,
                NameZh = PassiveTreeLocalization.GetClassNameZh(cls.Name),
                BaseStrength = cls.BaseStrength,
                BaseDexterity = cls.BaseDexterity,
                BaseIntelligence = cls.BaseIntelligence,
                StartNodeId = cls.StartNodeId,
                Ascendancies = ascList
            });
        }

        return result;
    }

    private static Dictionary<string, TreeAscendancyInfo> BuildAscendancies(Dictionary<string, AscendancyBuilder> builders)
    {
        var result = new Dictionary<string, TreeAscendancyInfo>(builders.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var asc in builders.Values)
        {
            result[asc.Id] = new TreeAscendancyInfo
            {
                Id = asc.Id,
                Name = asc.Name,
                NameZh = asc.IsAvailable ? PassiveTreeLocalization.GetAscendancyNameZh(asc.Name) : string.Empty,
                ClassIndex = asc.ClassIndex,
                ClassName = asc.ClassName,
                IsAvailable = asc.IsAvailable,
                StartNodeId = asc.StartNodeId,
                OffsetX = asc.OffsetX,
                OffsetY = asc.OffsetY,
                FlavourText = asc.FlavourText,
                Image = asc.Image
            };
        }

        return result;
    }

    private static List<TreeConnection> BuildGraphAndConnections(
        Dictionary<string, TreeNode> nodes,
        Dictionary<int, TreeGroup> groups,
        TreeConstants constants,
        Dictionary<(string From, string To), RawConnectionMeta> rawConnections)
    {
        var adjacency = new Dictionary<string, HashSet<string>>(nodes.Count, StringComparer.Ordinal);
        var uniqueEdges = new HashSet<(string From, string To)>();

        void RegisterEdge(string a, string b)
        {
            if (string.Equals(a, b, StringComparison.Ordinal) ||
                string.Equals(a, RootNodeId, StringComparison.Ordinal) ||
                string.Equals(b, RootNodeId, StringComparison.Ordinal))
            {
                return;
            }

            if (!nodes.ContainsKey(a) || !nodes.ContainsKey(b))
                return;

            if (!adjacency.TryGetValue(a, out var setA))
            {
                setA = new HashSet<string>(StringComparer.Ordinal);
                adjacency[a] = setA;
            }
            setA.Add(b);

            if (!adjacency.TryGetValue(b, out var setB))
            {
                setB = new HashSet<string>(StringComparer.Ordinal);
                adjacency[b] = setB;
            }
            setB.Add(a);

            uniqueEdges.Add(CanonicalEdge(a, b));
        }

        foreach (var node in nodes.Values)
        {
            if (node.Kind == TreeNodeKind.Root)
                continue;

            foreach (var target in node.OutIds)
                RegisterEdge(node.Id, target);

            foreach (var source in node.InIds)
                RegisterEdge(node.Id, source);
        }

        foreach (var edge in rawConnections.Keys)
            RegisterEdge(edge.From, edge.To);

        foreach (var node in nodes.Values)
        {
            if (node.Kind == TreeNodeKind.Root)
            {
                node.NeighborIds = [];
                continue;
            }

            if (adjacency.TryGetValue(node.Id, out var neighbors) && neighbors.Count > 0)
            {
                var arr = new string[neighbors.Count];
                neighbors.CopyTo(arr);
                Array.Sort(arr, StringComparer.Ordinal);
                node.NeighborIds = arr;
            }
            else
            {
                node.NeighborIds = [];
            }
        }

        var connections = new List<TreeConnection>(uniqueEdges.Count);
        foreach (var edge in uniqueEdges)
        {
            var n1 = nodes[edge.From];
            var n2 = nodes[edge.To];

            if (n1.HideConnection || n2.HideConnection)
                continue;

            var isClassToAscendancyBridge =
                (n1.IsClassStart && n2.IsAscendancyStart) ||
                (n2.IsClassStart && n1.IsAscendancyStart);

            var isAscendancyConnection =
                !isClassToAscendancyBridge &&
                (!string.IsNullOrEmpty(n1.AscendancyId) || !string.IsNullOrEmpty(n2.AscendancyId));
            var ascendancyId = isAscendancyConnection ? (n1.AscendancyId ?? n2.AscendancyId) : null;

            if (TryBuildArcConnection(
                n1,
                n2,
                groups,
                constants,
                rawConnections,
                edge,
                isClassToAscendancyBridge,
                isAscendancyConnection,
                ascendancyId,
                out var curvedConnection))
            {
                connections.Add(curvedConnection);
            }
            else
            {
                connections.Add(new TreeConnection
                {
                    FromId = n1.Id,
                    ToId = n2.Id,
                    IsCurved = false,
                    IsClassToAscendancyBridge = isClassToAscendancyBridge,
                    IsAscendancyConnection = isAscendancyConnection,
                    AscendancyId = ascendancyId
                });
            }
        }

        return connections;
    }

    private static bool TryBuildArcConnection(
        TreeNode n1,
        TreeNode n2,
        Dictionary<int, TreeGroup> groups,
        TreeConstants constants,
        Dictionary<(string From, string To), RawConnectionMeta> rawConnections,
        (string From, string To) edge,
        bool isClassToAscendancyBridge,
        bool isAscendancyConnection,
        string? ascendancyId,
        out TreeConnection connection)
    {
        if (rawConnections.TryGetValue(edge, out var meta) && meta.Orbit != 0)
        {
            if (meta.OrbitX.HasValue && meta.OrbitY.HasValue)
            {
                var cx = meta.OrbitX.Value;
                var cy = meta.OrbitY.Value;
                var r1 = double.Hypot(n1.X - cx, n1.Y - cy);
                var r2 = double.Hypot(n2.X - cx, n2.Y - cy);
                var radius = (r1 + r2) * 0.5;
                if (radius > 1e-3)
                {
                    connection = CreateArcConnection(
                        n1, n2, cx, cy, radius,
                        isClassToAscendancyBridge, isAscendancyConnection, ascendancyId);
                    return true;
                }
            }
            else
            {
                var radius = (double)constants.GetConnectionOrbitRadius(meta.Orbit);
                var dx = n2.X - n1.X;
                var dy = n2.Y - n1.Y;
                var dist = double.Hypot(dx, dy);
                if (radius > 1e-3 && dist > 1e-6 && dist < 2.0 * radius)
                {
                    var halfDist = dist * 0.5;
                    var perp = Math.Sqrt(Math.Max(0.0, radius * radius - halfDist * halfDist));
                    var mx = (n1.X + n2.X) * 0.5;
                    var my = (n1.Y + n2.Y) * 0.5;
                    var sign = meta.Orbit > 0 ? 1.0 : -1.0;
                    var cx = mx + sign * (-dy / dist) * perp;
                    var cy = my + sign * (dx / dist) * perp;

                    connection = CreateArcConnection(
                        n1, n2, cx, cy, radius,
                        isClassToAscendancyBridge, isAscendancyConnection, ascendancyId);
                    return true;
                }
            }
        }

        if (n1.GroupId > 0 &&
            n1.GroupId == n2.GroupId &&
            n1.Orbit == n2.Orbit &&
            n1.Orbit > 0 &&
            groups.TryGetValue(n1.GroupId, out var group))
        {
            var radius = (double)constants.GetOrbitRadius(n1.Orbit);
            if (radius > 1e-3)
            {
                connection = CreateArcConnection(
                    n1, n2, group.X, group.Y, radius,
                    isClassToAscendancyBridge, isAscendancyConnection, ascendancyId);
                return true;
            }
        }

        connection = null!;
        return false;
    }

    private static TreeConnection CreateArcConnection(
        TreeNode n1,
        TreeNode n2,
        double cx,
        double cy,
        double radius,
        bool isClassToAscendancyBridge,
        bool isAscendancyConnection,
        string? ascendancyId)
    {
        var startAngle = Math.Atan2(n1.Y - cy, n1.X - cx);
        var endAngle = Math.Atan2(n2.Y - cy, n2.X - cx);
        var delta = NormalizeSignedAngle(endAngle - startAngle);
        var anticlockwise = delta < 0.0;

        return new TreeConnection
        {
            FromId = n1.Id,
            ToId = n2.Id,
            IsCurved = true,
            ArcCenterX = cx,
            ArcCenterY = cy,
            ArcRadius = radius,
            StartAngle = startAngle,
            EndAngle = endAngle,
            Anticlockwise = anticlockwise,
            IsClassToAscendancyBridge = isClassToAscendancyBridge,
            IsAscendancyConnection = isAscendancyConnection,
            AscendancyId = ascendancyId
        };
    }

    private static double NormalizeSignedAngle(double radians)
    {
        var angle = radians % (2.0 * Math.PI);
        if (angle <= -Math.PI)
            angle += 2.0 * Math.PI;
        else if (angle > Math.PI)
            angle -= 2.0 * Math.PI;
        return angle;
    }

    private static TreeNodeKind ClassifyNode(
        bool isRoot,
        bool isClassStart,
        bool isAscendancyStart,
        bool isKeystone,
        bool isJewelSocket,
        bool isMastery,
        bool isMultipleChoiceOption,
        bool isMultipleChoice,
        bool hasAscendancy,
        bool isNotable,
        bool isGenericAttribute)
    {
        if (isRoot) return TreeNodeKind.Root;
        if (isClassStart) return TreeNodeKind.ClassStart;
        if (isAscendancyStart) return TreeNodeKind.AscendancyStart;
        if (isKeystone) return TreeNodeKind.Keystone;
        if (isJewelSocket) return TreeNodeKind.JewelSocket;
        if (isMastery) return TreeNodeKind.Mastery;
        if (isMultipleChoiceOption) return TreeNodeKind.MultipleChoiceOption;
        if (isMultipleChoice) return TreeNodeKind.MultipleChoice;
        if (hasAscendancy) return isNotable ? TreeNodeKind.AscendancyNotable : TreeNodeKind.AscendancySmall;
        if (isNotable) return TreeNodeKind.Notable;
        if (isGenericAttribute) return TreeNodeKind.AttributeChoice;
        return TreeNodeKind.Small;
    }

    private static (string From, string To) CanonicalEdge(string a, string b)
    {
        return StringComparer.Ordinal.Compare(a, b) <= 0 ? (a, b) : (b, a);
    }

    private static int CountProperties(JsonElement obj)
    {
        var count = 0;
        foreach (var _ in obj.EnumerateObject())
            count++;
        return count;
    }

    private static string? GetString(JsonElement el, string name)
    {
        if (el.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
            return prop.GetString();
        return null;
    }

    private static string? GetStringOrIntAsString(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var prop))
            return null;

        if (prop.ValueKind == JsonValueKind.String)
            return prop.GetString();

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var intVal))
            return intVal.ToString();

        return null;
    }

    private static int GetInt(JsonElement el, string name)
    {
        if (el.TryGetProperty(name, out var prop) &&
            prop.ValueKind == JsonValueKind.Number &&
            prop.TryGetInt32(out var value))
        {
            return value;
        }

        return 0;
    }

    private static double? GetDouble(JsonElement el, string name)
    {
        if (el.TryGetProperty(name, out var prop) &&
            prop.ValueKind == JsonValueKind.Number &&
            prop.TryGetDouble(out var value))
        {
            return value;
        }

        return null;
    }

    private static IReadOnlyList<int> GetIntArray(JsonElement el, string name)
    {
        return el.TryGetProperty(name, out var prop) ? ReadIntArray(prop) : [];
    }

    private static IReadOnlyList<int> ReadIntArray(JsonElement prop)
    {
        if (prop.ValueKind != JsonValueKind.Array)
            return [];

        var len = prop.GetArrayLength();
        if (len == 0)
            return [];

        var list = new List<int>(len);
        foreach (var item in prop.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var val))
                list.Add(val);
        }

        return list;
    }

    private static IReadOnlyList<string> GetStringArray(JsonElement el, string name)
    {
        return el.TryGetProperty(name, out var prop) ? ReadStringArray(prop) : [];
    }

    private static IReadOnlyList<string> ReadStringArray(JsonElement prop)
    {
        if (prop.ValueKind != JsonValueKind.Array)
            return [];

        var len = prop.GetArrayLength();
        if (len == 0)
            return [];

        var list = new List<string>(len);
        foreach (var item in prop.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                var str = item.GetString();
                if (str is not null)
                    list.Add(str);
            }
            else if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var intVal))
            {
                list.Add(intVal.ToString());
            }
        }

        return list;
    }
}
