using NumVec2 = System.Numerics.Vector2;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Overlay.Input;

#pragma warning disable IDE1006 // camelCase method names are intentional for JavaScript API ergonomics

namespace POE2Radar.Overlay.Scripting;

/// <summary>
/// Auto-loot API exposed to JavaScript scripts as <c>loot</c>.
/// Merges exact on-screen <c>UiRoot[8]</c> ground labels with <c>WorldItem</c> entities,
/// prioritizes Quest Items > High Currency > Uncut Gems > Gold > Build-Relevant Equipment,
/// and enforces combat safety + failed-pickup blacklisting (e.g. full inventory).
/// </summary>
public sealed class LootApi
{
    private readonly ScriptHostContext _ctx;
    private readonly PlayerApi _player;
    private readonly WorldApi _world;
    private readonly NavApi _nav;
    private readonly InputApi _input;
    private readonly Func<IReadOnlyList<string>> _getPreferredWeapons;

    private uint _blacklistAreaHash;
    private readonly Dictionary<string, int> _failedAttempts = new(StringComparer.OrdinalIgnoreCase);
    private int _totalPickedCount;

    internal LootApi(
        ScriptHostContext ctx,
        PlayerApi player,
        WorldApi world,
        NavApi nav,
        InputApi input,
        Func<IReadOnlyList<string>> getPreferredWeapons)
    {
        _ctx = ctx;
        _player = player;
        _world = world;
        _nav = nav;
        _input = input;
        _getPreferredWeapons = getPreferredWeapons;
    }

    public object[] findGroundItems(IDictionary<string, object?>? opts = null)
    {
        var maxDist = ScriptHostContext.OptDouble(opts, "maxDist", 55);
        var pickupGold = ScriptHostContext.OptBool(opts, "gold", true);
        var pickupCurrency = ScriptHostContext.OptBool(opts, "currency", true);
        var pickupGems = ScriptHostContext.OptBool(opts, "gems", true);
        var pickupEquipment = ScriptHostContext.OptBool(opts, "equipment", true);
        var pickupFlasks = ScriptHostContext.OptBool(opts, "flasks", true);
        var onlyPickupable = ScriptHostContext.OptBool(opts, "onlyPickupable", true);

        var items = CollectLootCandidates(maxDist, pickupGold, pickupCurrency, pickupGems, pickupEquipment, pickupFlasks, onlyPickupable);
        return items.Select(i => new
        {
            key = i.Key,
            source = i.Source,
            kind = i.Classified.Kind.ToString(),
            categoryZh = i.Classified.CategoryZh,
            priority = i.Classified.Priority,
            shouldPickup = i.Classified.ShouldPickup,
            name = i.DisplayName,
            metadata = i.Classified.Metadata,
            screenX = i.ScreenX,
            screenY = i.ScreenY,
            hasScreenRect = i.HasScreenRect,
            x = Math.Round(i.GridX, 1),
            y = Math.Round(i.GridY, 1),
            dist = Math.Round(i.Dist, 1),
        }).ToArray();
    }

    public object pickupNearby(IDictionary<string, object?>? opts = null)
    {
        if (!_ctx.AllowSideEffect("loot.pickupNearby", "ground item / gold / currency pickup"))
            return new { picked = 0, skipped = 0, reason = "blocked_by_qa_guard", items = Array.Empty<string>() };
        var maxDist = ScriptHostContext.OptDouble(opts, "maxDist", 50);
        var maxItems = ScriptHostContext.OptInt(opts, "maxItems", 6);
        var dangerRadius = ScriptHostContext.OptDouble(opts, "dangerRadius", 28);
        var timeoutMs = ScriptHostContext.OptInt(opts, "timeoutMs", 8000);
        var pickupGold = ScriptHostContext.OptBool(opts, "gold", true);
        var pickupCurrency = ScriptHostContext.OptBool(opts, "currency", true);
        var pickupGems = ScriptHostContext.OptBool(opts, "gems", true);
        var pickupEquipment = ScriptHostContext.OptBool(opts, "equipment", true);
        var pickupFlasks = ScriptHostContext.OptBool(opts, "flasks", true);

        var s0 = _ctx.Snap();
        if (!s0.InGame || _player.isDead())
            return new { picked = 0, skipped = 0, reason = "not_alive", items = Array.Empty<string>() };

        ResetBlacklistOnAreaChange(s0.AreaHash);

        var pickedNames = new List<string>();
        var skipped = 0;
        var deadline = _ctx.Clock.UtcNow.AddMilliseconds(timeoutMs);

        for (int attempt = 0; attempt < maxItems && _ctx.Clock.UtcNow <= deadline; attempt++)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            var s = _ctx.Snap();
            if (!s.InGame || s.AreaHash != s0.AreaHash)
                return new { picked = pickedNames.Count, skipped, reason = "zone_changed", items = pickedNames.ToArray() };
            if (_player.isDead() || _world.inHazard())
                return new { picked = pickedNames.Count, skipped, reason = "danger_abort", items = pickedNames.ToArray() };
            if (dangerRadius > 0 && _world.findMonsters(dangerRadius).Length > 0)
                return new { picked = pickedNames.Count, skipped, reason = "monsters_nearby", items = pickedNames.ToArray() };

            var candidates = CollectLootCandidates(maxDist, pickupGold, pickupCurrency, pickupGems, pickupEquipment, pickupFlasks, onlyPickupable: true);
            var target = candidates.FirstOrDefault(c => !_failedAttempts.TryGetValue(c.Key, out var fails) || fails < 2);
            if (target is null)
                break;

            if (target.HasScreenRect)
            {
                if (!_ctx.EnsureInputReady($"loot click {target.DisplayName} @ ({target.ScreenX},{target.ScreenY})", needsMouse: true))
                    return new { picked = pickedNames.Count, skipped, reason = "not_focused", items = pickedNames.ToArray() };

                _ctx.Log($"[LOOT] 拾取 [{target.Classified.CategoryZh}] {target.DisplayName} (prio={target.Classified.Priority})");
                _input.click(target.ScreenX, target.ScreenY, "LMB", 55);
                pickedNames.Add(target.DisplayName);
                _totalPickedCount++;

                if (_ctx.DryRun)
                    return new { picked = pickedNames.Count, skipped, reason = "dry_run_preview", items = pickedNames.ToArray() };

                _ctx.Sleep(280);

                // Verify label vanished; if still present at same rect, increment failure count (prevents full-bag infinite loop)
                var stillThere = CollectLootCandidates(maxDist, pickupGold, pickupCurrency, pickupGems, pickupEquipment, pickupFlasks, onlyPickupable: true)
                    .Any(c => string.Equals(c.Key, target.Key, StringComparison.OrdinalIgnoreCase));
                if (stillThere)
                {
                    _failedAttempts[target.Key] = _failedAttempts.TryGetValue(target.Key, out var f) ? f + 1 : 1;
                    skipped++;
                }
            }
            else
            {
                // Off-screen WorldItem entity: Gold auto-collects on approach; other items walk close then click.
                if (target.Dist > 12)
                {
                    _nav.stepToward(target.GridX, target.GridY, new Dictionary<string, object?>
                    {
                        ["arriveDist"] = target.Classified.Kind == LootKind.Gold ? 8.0 : 12.0,
                        ["stepGrid"] = 18.0,
                        ["holdMs"] = 180,
                        ["label"] = $"Loot {target.DisplayName}",
                    });
                    if (_ctx.DryRun)
                        return new { picked = pickedNames.Count, skipped, reason = "dry_run_approach", items = pickedNames.ToArray() };
                    _ctx.Sleep(220);
                }

                if (target.Classified.Kind == LootKind.Gold)
                {
                    _ctx.Log($"[LOOT] 靠近拾取金币 ({target.GridX:F0},{target.GridY:F0})");
                    pickedNames.Add(target.DisplayName);
                    _totalPickedCount++;
                    _failedAttempts[target.Key] = 2; // prevent re-walking same gold spot
                }
                else
                {
                    var sp = _world.gridToScreen(target.GridX, target.GridY);
                    if (sp.onScreen && _ctx.EnsureInputReady($"loot entity {target.DisplayName}", needsMouse: true))
                    {
                        _ctx.Log($"[LOOT] 点击拾取 [{target.Classified.CategoryZh}] {target.DisplayName}");
                        _input.click(sp.screenX, sp.screenY, "LMB", 55);
                        pickedNames.Add(target.DisplayName);
                        _totalPickedCount++;
                        _ctx.Sleep(260);
                    }
                    _failedAttempts[target.Key] = _failedAttempts.TryGetValue(target.Key, out var f) ? f + 1 : 1;
                }
            }
        }

        return new
        {
            picked = pickedNames.Count,
            skipped,
            totalSessionPicked = _totalPickedCount,
            reason = pickedNames.Count > 0 ? "picked" : "none_nearby",
            items = pickedNames.ToArray(),
        };
    }

    public void clearBlacklist() => _failedAttempts.Clear();

    private void ResetBlacklistOnAreaChange(uint areaHash)
    {
        if (areaHash != _blacklistAreaHash)
        {
            _blacklistAreaHash = areaHash;
            _failedAttempts.Clear();
        }
    }

    private sealed record LootCandidate(
        string Key,
        string Source,
        ClassifiedLoot Classified,
        string DisplayName,
        bool HasScreenRect,
        int ScreenX,
        int ScreenY,
        float GridX,
        float GridY,
        float Dist);

    private List<LootCandidate> CollectLootCandidates(
        double maxDist,
        bool pickupGold,
        bool pickupCurrency,
        bool pickupGems,
        bool pickupEquipment,
        bool pickupFlasks,
        bool onlyPickupable)
    {
        var s = _ctx.Snap();
        var list = new List<LootCandidate>();
        var preferredWeapons = _getPreferredWeapons();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1) Exact on-screen UiRoot[8] ground labels (most accurate click coordinates in PoE2)
        if (s.GroundLabels is { Count: > 0 } labels)
        {
            var winW = Math.Max(800, s.WindowWidth);
            var winH = Math.Max(600, s.WindowHeight);
            for (int i = 0; i < labels.Count; i++)
            {
                var lb = labels[i];
                var cls = LootClassifier.Classify(lb.Metadata, lb.Text, pickupGold, pickupCurrency, pickupGems, pickupEquipment, pickupFlasks, preferredWeapons);
                if (onlyPickupable && !cls.ShouldPickup) continue;

                var scale = winH / Math.Max(1.0, lb.CanvasHeight > 0 ? lb.CanvasHeight : 1600.0);
                var cx = (int)Math.Round((lb.X + lb.Width * 0.5) * scale);
                var cy = (int)Math.Round((lb.Y + lb.Height * 0.5) * scale);
                // Ignore labels clipped under HUD bars
                if (cx < winW * 0.04 || cx > winW * 0.96 || cy < winH * 0.05 || cy > winH * 0.84) continue;

                var key = $"lbl:{lb.Address:X}";
                if (!seenKeys.Add(key)) continue;
                var display = !string.IsNullOrWhiteSpace(lb.Text) ? lb.Text : ScriptHostContext.ShortName(lb.Metadata);
                var screenCenterDist = MathF.Sqrt((cx - winW * 0.5f) * (cx - winW * 0.5f) + (cy - winH * 0.45f) * (cy - winH * 0.45f)) / 40f;
                list.Add(new LootCandidate(key, "label", cls, display, true, s.WindowX + cx, s.WindowY + cy, s.PlayerGrid.X, s.PlayerGrid.Y, screenCenterDist));
            }
        }

        // 2) WorldItem / Loot entities in AwakeEntities (for off-screen loot or Gold auto-walk)
        for (int i = 0; i < s.Entities.Count; i++)
        {
            var e = s.Entities[i];
            if (e.Category != Poe2Live.EntityCategory.Loot
                && !e.Metadata.Contains("WorldItem", StringComparison.OrdinalIgnoreCase)
                && !e.Metadata.Contains("/Items/", StringComparison.OrdinalIgnoreCase))
                continue;

            var dist = (e.Grid - s.PlayerGrid).Length();
            if (dist > maxDist) continue;

            var cls = LootClassifier.Classify(e.Metadata, "", pickupGold, pickupCurrency, pickupGems, pickupEquipment, pickupFlasks, preferredWeapons);
            if (onlyPickupable && !cls.ShouldPickup) continue;

            var key = $"ent:{e.Id}";
            if (!seenKeys.Add(key)) continue;
            var display = ScriptHostContext.ShortName(e.Metadata);
            list.Add(new LootCandidate(key, "entity", cls, string.IsNullOrWhiteSpace(display) ? cls.CategoryZh : display, false, 0, 0, e.Grid.X, e.Grid.Y, dist));
        }

        list.Sort((a, b) =>
        {
            var p = b.Classified.Priority.CompareTo(a.Classified.Priority);
            if (p != 0) return p;
            if (a.HasScreenRect != b.HasScreenRect) return a.HasScreenRect ? -1 : 1;
            return a.Dist.CompareTo(b.Dist);
        });
        return list;
    }
}
