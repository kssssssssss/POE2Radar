using System.Text.Json;

namespace POE2Radar.Core.BuildEngine;

public static class BuildSerialization
{
    public static CharacterState ImportCharacterJson(string json, BuildProfile? fallbackProfile = null)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new ArgumentException("Character JSON cannot be null or empty.", nameof(json));

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            });
        }
        catch (JsonException ex)
        {
            throw new ArgumentException($"Invalid character JSON: {ex.Message}", nameof(json), ex);
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new ArgumentException("Character JSON root must be a JSON object.", nameof(json));

            if (TryGetPropertyCaseInsensitive(root, "state", out var legacyState)
                && legacyState.ValueKind == JsonValueKind.Object
                && IsLegacyPlannerState(legacyState))
            {
                return ImportLegacyPlannerState(root, legacyState, fallbackProfile);
            }
        }

        CharacterState? character;
        try
        {
            character = JsonSerializer.Deserialize<CharacterState>(json, BuildProfileRegistry.JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new ArgumentException($"Failed to deserialize CharacterState JSON: {ex.Message}", nameof(json), ex);
        }

        if (character is null)
            throw new ArgumentException("CharacterState JSON deserialized to null.", nameof(json));

        character.AttributeChoices = new Dictionary<string, AttributeKind>(
            character.AttributeChoices,
            StringComparer.OrdinalIgnoreCase);

        if (fallbackProfile is not null)
        {
            if (string.IsNullOrWhiteSpace(character.ProfileId))
                character.ProfileId = fallbackProfile.Id;
            if (string.IsNullOrWhiteSpace(character.ClassName))
                character.ClassName = fallbackProfile.ClassName;
            if (character.BaseAttributes.IsZero)
                character.BaseAttributes = fallbackProfile.BaseAttributes with { };
        }

        return character;
    }

    public static string ExportCharacterJson(CharacterState character)
    {
        ArgumentNullException.ThrowIfNull(character);
        return JsonSerializer.Serialize(character, BuildProfileRegistry.JsonOptions);
    }

    public static string ExportPlanJson(BuildAdjustmentPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return JsonSerializer.Serialize(plan, BuildProfileRegistry.JsonOptions);
    }

    public static BuildAdjustmentPlan? ImportPlanJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        return JsonSerializer.Deserialize<BuildAdjustmentPlan>(json, BuildProfileRegistry.JsonOptions);
    }

    private static bool IsLegacyPlannerState(JsonElement state) =>
        TryGetPropertyCaseInsensitive(state, "level", out _)
        && (TryGetPropertyCaseInsensitive(state, "points", out _)
            || TryGetPropertyCaseInsensitive(state, "spirit", out _)
            || TryGetPropertyCaseInsensitive(state, "skills", out _)
            || TryGetPropertyCaseInsensitive(state, "tree", out _)
            || TryGetPropertyCaseInsensitive(state, "asc", out _));

    private static CharacterState ImportLegacyPlannerState(
        JsonElement root,
        JsonElement legacyState,
        BuildProfile? fallbackProfile)
    {
        var level = Math.Clamp(ReadInt(legacyState, "level", 1), 1, 100);
        var points = Math.Max(0, ReadInt(legacyState, "points", 0));
        var spiritRaw = Math.Max(0, ReadInt(legacyState, "spirit", 0));
        var goalRaw = ReadString(legacyState, "goal");

        var spiritMax = ResolveLegacySpiritMax(spiritRaw, fallbackProfile);
        var goal = ParseGoal(goalRaw);
        var act = EstimateActFromLevel(level);

        var buildTitle = ReadString(root, "build");
        var characterName = !string.IsNullOrWhiteSpace(buildTitle)
            ? buildTitle
            : fallbackProfile?.Name ?? "Imported Character";

        var ownedGems = new List<OwnedGemState>();
        var seenGemIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in ReadStringArray(legacyState, "skills"))
        {
            var matchedGem = MatchGem(token, fallbackProfile);
            var gemId = matchedGem?.Id ?? token;
            if (seenGemIds.Add(gemId))
            {
                ownedGems.Add(new OwnedGemState
                {
                    GemId = gemId,
                    Level = 1,
                    Sockets = 2,
                    Enabled = true
                });
            }
        }

        var allocatedPassives = new List<string>();
        var seenNormalNodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var legacyTreeTokens = ReadStringArray(legacyState, "tree");
        if (legacyTreeTokens.Count > 0
            && fallbackProfile is not null
            && !string.IsNullOrWhiteSpace(fallbackProfile.PassiveTree.ClassStartNodeId)
            && seenNormalNodes.Add(fallbackProfile.PassiveTree.ClassStartNodeId))
        {
            allocatedPassives.Add(fallbackProfile.PassiveTree.ClassStartNodeId);
        }

        foreach (var token in legacyTreeTokens)
        {
            var matchedNode = MatchNode(token, fallbackProfile, isAscendancy: false);
            var nodeId = matchedNode?.Id ?? token;
            if (seenNormalNodes.Add(nodeId))
                allocatedPassives.Add(nodeId);
        }

        var allocatedAscendancy = new List<string>();
        var seenAscNodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var legacyAscTokens = ReadStringArray(legacyState, "asc");
        if (legacyAscTokens.Count > 0
            && fallbackProfile is not null
            && !string.IsNullOrWhiteSpace(fallbackProfile.PassiveTree.AscendancyStartNodeId)
            && seenAscNodes.Add(fallbackProfile.PassiveTree.AscendancyStartNodeId))
        {
            allocatedAscendancy.Add(fallbackProfile.PassiveTree.AscendancyStartNodeId);
        }

        foreach (var token in legacyAscTokens)
        {
            var matchedNode = MatchNode(token, fallbackProfile, isAscendancy: true);
            var nodeId = matchedNode?.Id ?? token;
            if (seenAscNodes.Add(nodeId))
                allocatedAscendancy.Add(nodeId);
        }

        return new CharacterState
        {
            Name = characterName,
            ProfileId = fallbackProfile?.Id ?? "",
            ClassName = fallbackProfile?.ClassName ?? "",
            Ascendancy = allocatedAscendancy.Count > 0 ? (fallbackProfile?.Ascendancy ?? "") : "",
            Level = level,
            Act = act,
            Goal = goal,
            BaseAttributes = fallbackProfile is null ? AttributeSet.Zero : fallbackProfile.BaseAttributes with { },
            AvailablePassivePoints = points,
            SpiritMax = spiritMax,
            OwnedGems = ownedGems,
            AllocatedPassiveIds = allocatedPassives,
            AllocatedAscendancyIds = allocatedAscendancy,
            LifeFlaskLevel = level,
            ManaFlaskLevel = level
        };
    }

    private static int ResolveLegacySpiritMax(int spiritRaw, BuildProfile? fallbackProfile)
    {
        if (spiritRaw <= 0)
            return 0;

        if (spiritRaw > 5)
            return spiritRaw;

        if (fallbackProfile is not null)
        {
            var spiritGems = fallbackProfile.Gems
                .Where(g => g.Kind == GemKind.Spirit && g.SpiritCost > 0)
                .ToList();

            if (spiritGems.Count > 0)
            {
                var total = 0;
                for (var i = 0; i < spiritRaw; i++)
                {
                    total += i < spiritGems.Count ? spiritGems[i].SpiritCost : 30;
                }
                return total;
            }
        }

        return spiritRaw * 30;
    }

    private static BuildGoal ParseGoal(string raw)
    {
        var normalized = raw.Trim();
        if (normalized.Equals("首领", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("Boss", StringComparison.OrdinalIgnoreCase))
        {
            return BuildGoal.Boss;
        }

        if (normalized.Equals("生存", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("Survival", StringComparison.OrdinalIgnoreCase))
        {
            return BuildGoal.Survival;
        }

        return BuildGoal.Clear;
    }

    private static int EstimateActFromLevel(int level) => level switch
    {
        <= 15 => 1,
        <= 30 => 2,
        <= 40 => 3,
        <= 52 => 4,
        _ => 5
    };

    private static GemSpec? MatchGem(string token, BuildProfile? profile)
    {
        if (profile is null || string.IsNullOrWhiteSpace(token))
            return null;

        var trimmed = token.Trim();
        return profile.Gems.FirstOrDefault(g =>
            string.Equals(g.Id, trimmed, StringComparison.OrdinalIgnoreCase)
            || string.Equals(g.Name, trimmed, StringComparison.OrdinalIgnoreCase)
            || string.Equals(g.NameZh, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    private static PassiveNode? MatchNode(string token, BuildProfile? profile, bool isAscendancy)
    {
        if (profile is null || string.IsNullOrWhiteSpace(token))
            return null;

        var trimmed = token.Trim();
        return profile.PassiveTree.Nodes.FirstOrDefault(n =>
            n.IsAscendancy == isAscendancy
            && (string.Equals(n.Id, trimmed, StringComparison.OrdinalIgnoreCase)
                || string.Equals(n.Name, trimmed, StringComparison.OrdinalIgnoreCase)
                || string.Equals(n.NameZh, trimmed, StringComparison.OrdinalIgnoreCase)));
    }

    private static bool TryGetPropertyCaseInsensitive(JsonElement obj, string propertyName, out JsonElement value)
    {
        if (obj.TryGetProperty(propertyName, out value))
            return true;

        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static int ReadInt(JsonElement obj, string propertyName, int fallback)
    {
        if (!TryGetPropertyCaseInsensitive(obj, propertyName, out var el))
            return fallback;

        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var num))
            return num;

        if (el.ValueKind == JsonValueKind.String && int.TryParse(el.GetString(), out var parsed))
            return parsed;

        return fallback;
    }

    private static string ReadString(JsonElement obj, string propertyName)
    {
        if (!TryGetPropertyCaseInsensitive(obj, propertyName, out var el))
            return "";

        return el.ValueKind == JsonValueKind.String ? (el.GetString() ?? "") : "";
    }

    private static List<string> ReadStringArray(JsonElement obj, string propertyName)
    {
        if (!TryGetPropertyCaseInsensitive(obj, propertyName, out var el)
            || el.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var result = new List<string>();
        foreach (var item in el.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                var value = item.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(value))
                    result.Add(value);
            }
        }

        return result;
    }
}
