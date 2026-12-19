using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace POE2Radar.Core.BuildEngine;

public sealed class BuildProfileRegistry
{
    public static JsonSerializerOptions JsonOptions { get; } = CreateJsonOptions();

    private readonly object _sync = new();
    private readonly Dictionary<string, BuildProfile> _profiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _externalDirectory;

    public BuildProfileRegistry(string? externalProfilesDirectory = null, bool loadEmbedded = true)
    {
        _externalDirectory = string.IsNullOrWhiteSpace(externalProfilesDirectory)
            ? Path.Combine(Directory.GetCurrentDirectory(), "config", "builds")
            : externalProfilesDirectory;

        if (loadEmbedded)
            LoadEmbeddedProfiles();

        LoadExternalProfiles(_externalDirectory);
    }

    public string ExternalProfilesDirectory => _externalDirectory;

    public IReadOnlyList<BuildProfile> ListProfiles()
    {
        lock (_sync)
        {
            return _profiles.Values
                .OrderBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public BuildProfile? GetProfile(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;

        lock (_sync)
        {
            return _profiles.TryGetValue(id, out var profile) ? profile : null;
        }
    }

    public BuildProfile RegisterOrSaveProfile(BuildProfile profile, bool persistToDisk = false)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var errors = ValidateProfile(profile);
        if (errors.Count > 0)
            throw new InvalidOperationException($"Invalid build profile '{profile.Id}': {string.Join("; ", errors)}");

        lock (_sync)
        {
            _profiles[profile.Id] = profile;
        }

        if (persistToDisk)
            SaveProfileToDisk(profile);

        return profile;
    }

    public BuildProfile RegisterFromJson(string json, bool persistToDisk = false)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new ArgumentException("Profile JSON cannot be empty.", nameof(json));

        var profile = JsonSerializer.Deserialize<BuildProfile>(json, JsonOptions)
            ?? throw new InvalidOperationException("Failed to deserialize build profile JSON.");

        return RegisterOrSaveProfile(profile, persistToDisk);
    }

    public static IReadOnlyList<string> ValidateProfile(BuildProfile profile)
    {
        var errors = new List<string>();
        if (profile is null)
        {
            errors.Add("Profile cannot be null.");
            return errors;
        }

        if (string.IsNullOrWhiteSpace(profile.Id))
            errors.Add("Profile Id is required.");
        if (string.IsNullOrWhiteSpace(profile.Name))
            errors.Add("Profile Name is required.");
        if (string.IsNullOrWhiteSpace(profile.ClassName))
            errors.Add("Profile ClassName is required.");

        var gemMap = new Dictionary<string, GemSpec>(StringComparer.OrdinalIgnoreCase);
        foreach (var gem in profile.Gems)
        {
            if (string.IsNullOrWhiteSpace(gem.Id))
            {
                errors.Add("GemSpec Id cannot be empty.");
                continue;
            }

            if (!gemMap.TryAdd(gem.Id, gem))
                errors.Add($"Duplicate GemSpec Id '{gem.Id}'.");
        }

        var nodeMap = new Dictionary<string, PassiveNode>(StringComparer.OrdinalIgnoreCase);
        var tree = profile.PassiveTree;
        foreach (var node in tree.Nodes)
        {
            if (string.IsNullOrWhiteSpace(node.Id))
            {
                errors.Add("PassiveNode Id cannot be empty.");
                continue;
            }

            if (!nodeMap.TryAdd(node.Id, node))
                errors.Add($"Duplicate PassiveNode Id '{node.Id}'.");
        }

        if (string.IsNullOrWhiteSpace(tree.ClassStartNodeId))
        {
            errors.Add("PassiveTree.ClassStartNodeId is required.");
        }
        else if (!nodeMap.TryGetValue(tree.ClassStartNodeId, out var startNode))
        {
            errors.Add($"PassiveTree.ClassStartNodeId '{tree.ClassStartNodeId}' does not exist in Nodes.");
        }
        else if (startNode.IsAscendancy)
        {
            errors.Add($"PassiveTree.ClassStartNodeId '{tree.ClassStartNodeId}' must not be an ascendancy node.");
        }

        if (!string.IsNullOrWhiteSpace(tree.AscendancyStartNodeId))
        {
            if (!nodeMap.TryGetValue(tree.AscendancyStartNodeId, out var ascStart))
                errors.Add($"PassiveTree.AscendancyStartNodeId '{tree.AscendancyStartNodeId}' does not exist in Nodes.");
            else if (!ascStart.IsAscendancy)
                errors.Add($"PassiveTree.AscendancyStartNodeId '{tree.AscendancyStartNodeId}' must have IsAscendancy=true.");
        }

        var adjacency = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var nodeId in nodeMap.Keys)
            adjacency[nodeId] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < tree.Edges.Count; i++)
        {
            var edge = tree.Edges[i];
            if (edge is null || edge.Length != 2)
            {
                errors.Add($"PassiveTree.Edges[{i}] must contain exactly 2 node IDs.");
                continue;
            }

            var from = edge[0];
            var to = edge[1];
            if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add($"PassiveTree.Edges[{i}] cannot be a self-loop on '{from}'.");
                continue;
            }

            if (!nodeMap.TryGetValue(from, out var fromNode))
                errors.Add($"PassiveTree.Edges[{i}] references unknown node '{from}'.");
            if (!nodeMap.TryGetValue(to, out var toNode))
                errors.Add($"PassiveTree.Edges[{i}] references unknown node '{to}'.");

            if (fromNode is not null && toNode is not null)
            {
                if (fromNode.IsAscendancy != toNode.IsAscendancy)
                    errors.Add($"PassiveTree.Edges[{i}] connects normal node and ascendancy node ('{from}' <-> '{to}').");

                adjacency[fromNode.Id].Add(toNode.Id);
                adjacency[toNode.Id].Add(fromNode.Id);
            }
        }

        foreach (var node in tree.Nodes)
        {
            foreach (var prereq in node.Prerequisites)
            {
                if (!nodeMap.ContainsKey(prereq))
                    errors.Add($"PassiveNode '{node.Id}' prerequisite '{prereq}' does not exist.");
            }
        }

        foreach (var bonusNodeId in profile.Scaling.ConditionalScalingBonuses.Keys)
        {
            if (!nodeMap.ContainsKey(bonusNodeId))
                errors.Add($"Scaling.ConditionalScalingBonuses references unknown node '{bonusNodeId}'.");
        }

        if (tree.TreeVerified && !string.IsNullOrWhiteSpace(tree.ClassStartNodeId) && nodeMap.ContainsKey(tree.ClassStartNodeId))
        {
            var reachableNormal = ComputeReachable(tree.ClassStartNodeId, adjacency);
            foreach (var node in tree.Nodes.Where(n => !n.IsAscendancy))
            {
                if (!reachableNormal.Contains(node.Id))
                    errors.Add($"Normal node '{node.Id}' is not reachable from ClassStartNodeId '{tree.ClassStartNodeId}'.");
            }

            if (!string.IsNullOrWhiteSpace(tree.AscendancyStartNodeId) && nodeMap.ContainsKey(tree.AscendancyStartNodeId))
            {
                var reachableAsc = ComputeReachable(tree.AscendancyStartNodeId, adjacency);
                foreach (var node in tree.Nodes.Where(n => n.IsAscendancy))
                {
                    if (!reachableAsc.Contains(node.Id))
                        errors.Add($"Ascendancy node '{node.Id}' is not reachable from AscendancyStartNodeId '{tree.AscendancyStartNodeId}'.");
                }
            }
        }

        var stageIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var stage in profile.Stages)
        {
            if (string.IsNullOrWhiteSpace(stage.Id))
            {
                errors.Add("BuildStage Id cannot be empty.");
                continue;
            }

            if (!stageIds.Add(stage.Id))
                errors.Add($"Duplicate BuildStage Id '{stage.Id}'.");

            if (stage.MinLevel > stage.MaxLevel)
                errors.Add($"BuildStage '{stage.Id}' has MinLevel ({stage.MinLevel}) > MaxLevel ({stage.MaxLevel}).");

            foreach (var setup in stage.SkillSetups)
            {
                if (!gemMap.ContainsKey(setup.SkillId))
                    errors.Add($"BuildStage '{stage.Id}' SkillSetup references unknown gem '{setup.SkillId}'.");

                foreach (var supportId in setup.SupportOrder)
                {
                    if (!gemMap.TryGetValue(supportId, out var supportGem))
                        errors.Add($"BuildStage '{stage.Id}' SupportOrder for '{setup.SkillId}' references unknown gem '{supportId}'.");
                    else if (supportGem.Kind != GemKind.Support)
                        errors.Add($"BuildStage '{stage.Id}' SupportOrder gem '{supportId}' has Kind={supportGem.Kind} instead of Support.");
                }
            }

            ValidateSpiritList(stage.Id, nameof(stage.SpiritOrderDefault), stage.SpiritOrderDefault, gemMap, errors);
            ValidateSpiritList(stage.Id, nameof(stage.SpiritOrderSurvival), stage.SpiritOrderSurvival, gemMap, errors);

            ValidateNodeList(stage.Id, nameof(stage.PassiveTargets), stage.PassiveTargets, nodeMap, expectAscendancy: false, errors);
            ValidateNodeList(stage.Id, nameof(stage.SurvivalPriorityPassives), stage.SurvivalPriorityPassives, nodeMap, expectAscendancy: false, errors);
            ValidateNodeList(stage.Id, nameof(stage.AscendancyTargets), stage.AscendancyTargets, nodeMap, expectAscendancy: true, errors);
        }

        return errors;
    }

    private void LoadEmbeddedProfiles()
    {
        var assembly = typeof(BuildProfileRegistry).Assembly;
        var resourceNames = assembly.GetManifestResourceNames()
            .Where(name => name.Contains(".BuildEngine.Profiles.", StringComparison.OrdinalIgnoreCase)
                && name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase);

        foreach (var resourceName in resourceNames)
        {
            using var stream = assembly.GetManifestResourceStream(resourceName);
            if (stream is null)
                continue;

            using var reader = new StreamReader(stream);
            var json = reader.ReadToEnd();
            RegisterFromJson(json, persistToDisk: false);
        }
    }

    private void LoadExternalProfiles(string directory)
    {
        if (!Directory.Exists(directory))
            return;

        foreach (var filePath in Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            var json = File.ReadAllText(filePath);
            RegisterFromJson(json, persistToDisk: false);
        }
    }

    private void SaveProfileToDisk(BuildProfile profile)
    {
        Directory.CreateDirectory(_externalDirectory);
        var safeFileName = SanitizeFileName(profile.Id) + ".json";
        var fullPath = Path.Combine(_externalDirectory, safeFileName);
        var json = JsonSerializer.Serialize(profile, JsonOptions);
        File.WriteAllText(fullPath, json);
    }

    private static string SanitizeFileName(string id)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = id.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        return chars.Length == 0 ? "profile" : new string(chars);
    }

    private static HashSet<string> ComputeReachable(string startId, Dictionary<string, HashSet<string>> adjacency)
    {
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { startId };
        var queue = new Queue<string>();
        queue.Enqueue(startId);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!adjacency.TryGetValue(current, out var neighbors))
                continue;

            foreach (var next in neighbors)
            {
                if (visited.Add(next))
                    queue.Enqueue(next);
            }
        }

        return visited;
    }

    private static void ValidateSpiritList(
        string stageId,
        string fieldName,
        List<string> gemIds,
        Dictionary<string, GemSpec> gemMap,
        List<string> errors)
    {
        foreach (var gemId in gemIds)
        {
            if (!gemMap.TryGetValue(gemId, out var gem))
                errors.Add($"BuildStage '{stageId}' {fieldName} references unknown gem '{gemId}'.");
            else if (gem.Kind != GemKind.Spirit)
                errors.Add($"BuildStage '{stageId}' {fieldName} gem '{gemId}' has Kind={gem.Kind} instead of Spirit.");
        }
    }

    private static void ValidateNodeList(
        string stageId,
        string fieldName,
        List<string> nodeIds,
        Dictionary<string, PassiveNode> nodeMap,
        bool expectAscendancy,
        List<string> errors)
    {
        foreach (var nodeId in nodeIds)
        {
            if (!nodeMap.TryGetValue(nodeId, out var node))
                errors.Add($"BuildStage '{stageId}' {fieldName} references unknown node '{nodeId}'.");
            else if (node.IsAscendancy != expectAscendancy)
                errors.Add($"BuildStage '{stageId}' {fieldName} node '{nodeId}' has IsAscendancy={node.IsAscendancy}, expected {expectAscendancy}.");
        }
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            WriteIndented = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
