using System.Collections.Frozen;
using System.Text.Json;

namespace POE2Radar.Overlay.Combat;

// Source timing describes base skill properties. None of it is a measured hit frame.
internal sealed record BossMove(string Id, string Kind, string[] Types, int? CooldownMs, int? AttackMs,
    int? CastMs, float? AttackDamagePct, string[]? Flags, string? EstimatedShape);

internal sealed record BossForm(
    string Boss, string Group, string Metadata, string[] Areas, bool Component, BossMove[] Skills)
{
    internal readonly string? Motion = Skills.Any(m => m.Kind == "charge") ? "charge"
        : Skills.Any(m => m.Kind == "leap") ? "leap" : null;
    internal readonly bool HasProjectile = Skills.Any(m => m.Kind == "projectile");

    internal BossMove? FindSkill(string name) =>
        Array.Find(Skills, s => string.Equals(s.Id, name, StringComparison.OrdinalIgnoreCase));
}

internal static class BossMoveCatalog
{
    private sealed record Catalog(int Schema, BossForm[] Forms);
    private static readonly FrozenDictionary<string, BossForm> ByMetadata = Load();

    internal static IEnumerable<BossForm> Forms => ByMetadata.Values;

    private static FrozenDictionary<string, BossForm> Load()
    {
        using var stream = typeof(BossMoveCatalog).Assembly.GetManifestResourceStream("Combat.act1_boss_moves.json")
            ?? throw new InvalidDataException("Missing embedded Act 1 moves");
        var table = JsonSerializer.Deserialize<Catalog>(stream, JsonSerializerOptions.Web);
        if (table is not { Schema: 1, Forms.Length: > 0 })
            throw new InvalidDataException("Invalid Act 1 move schema");
        return table.Forms.ToFrozenDictionary(f => f.Metadata, StringComparer.OrdinalIgnoreCase);
    }

    internal static BossForm? Find(string? area, string? metadata)
    {
        if (string.IsNullOrEmpty(metadata)) return null;
        var at = metadata.IndexOf('@');
        var lookup = at >= 0 ? metadata[..at] : metadata;
        if (lookup.Length == 0 || !ByMetadata.TryGetValue(lookup, out var form)) return null;
        return form.Areas.Contains(area, StringComparer.OrdinalIgnoreCase) ? form : null;
    }
}
