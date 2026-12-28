using System.Collections;
using NumVec2 = System.Numerics.Vector2;
using POE2Radar.Core.Agent;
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
    private readonly Dictionary<string, int> _spotClickCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (int Fails, DateTime LastUtc)> _nameFailedInArea = new(StringComparer.OrdinalIgnoreCase);
    private int _totalPickedCount;
    private int _consecutiveFullBagRejects;
    private bool _inventoryFullLatched;
    private HashSet<string>? _lastObservedEmptyEquipSlots;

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
        var filter = BuildLootFilter(opts, ignoreFullBag: true);
        var onlyPickupable = ScriptHostContext.OptBool(opts, "onlyPickupable", true);

        var items = CollectLootCandidates(maxDist, filter, onlyPickupable);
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

    public bool isInventoryFull()
    {
        var s = _ctx.Snap();
        if (s.PersistentInventory is { HasData: true } pinv)
        {
            if (pinv.OccupiedBagCells >= 54 || !pinv.CanFitRect(2, 2))
            {
                _inventoryFullLatched = true;
                return true;
            }
            _inventoryFullLatched = false;
            _consecutiveFullBagRejects = 0;
            return false;
        }
        if (s.InventoryUi is { IsInventoryOpen: true } inv)
        {
            if (inv.OccupiedCells >= 54)
            {
                _inventoryFullLatched = true;
                return true;
            }
            if (inv.HasItemScan && inv.OccupiedCells < 48)
            {
                _inventoryFullLatched = false;
                _consecutiveFullBagRejects = 0;
                return false;
            }
        }
        return _inventoryFullLatched || _consecutiveFullBagRejects >= 3;
    }

    public object inventoryInfo()
    {
        var s = _ctx.Snap();
        var inv = s.InventoryUi ?? Poe2Live.InventoryUiInfo.Empty;
        var pinv = s.PersistentInventory;
        var hasMem = pinv is { HasData: true };
        return new
        {
            hasPersistentMemory = hasMem,
            isOpen = inv.IsInventoryOpen,
            vendorOpen = inv.IsVendorWindowOpen,
            gold = inv.Gold,
            occupiedCells = hasMem ? pinv!.OccupiedBagCells : inv.OccupiedCells,
            freeCells = hasMem ? pinv!.FreeBagCells : inv.FreeCells,
            totalCells = hasMem ? pinv!.TotalBagCells : inv.TotalCells,
            canFit2x2 = hasMem ? pinv!.CanFitRect(2, 2) : inv.CanFitRect(2, 2),
            itemCount = hasMem ? pinv!.BackpackItems.Count : inv.Items.Count,
            scrollsOfWisdom = hasMem ? pinv!.CountScrollsOfWisdom() : 0,
            consumableQuestCount = hasMem ? pinv!.GetConsumableQuestRewards().Count : 0,
            lifeFlaskUses = hasMem ? pinv!.LifeFlaskUsesRemaining : 0,
            manaFlaskUses = hasMem ? pinv!.ManaFlaskUsesRemaining : 0,
            hasCursorItem = (hasMem && pinv!.HasCursorItem) || inv.HasCursorItem,
            hasPortalButton = inv.PortalHudButton.HasValue,
            consecutiveRejects = _consecutiveFullBagRejects,
            isFull = isInventoryFull(),
        };
    }

    public void resetFullBagFlag()
    {
        _inventoryFullLatched = false;
        _consecutiveFullBagRejects = 0;
    }

    public void markInventoryFull() => _inventoryFullLatched = true;

    public object pickupNearby(IDictionary<string, object?>? opts = null)
    {
        if (!_ctx.AllowSideEffect("loot.pickupNearby", "ground item / gold / currency pickup"))
            return new { picked = 0, skipped = 0, inventoryFull = isInventoryFull(), reason = "blocked_by_qa_guard", items = Array.Empty<string>() };
        var maxDist = ScriptHostContext.OptDouble(opts, "maxDist", 50);
        var maxItems = ScriptHostContext.OptInt(opts, "maxItems", 6);
        var dangerRadius = ScriptHostContext.OptDouble(opts, "dangerRadius", 28);
        var timeoutMs = ScriptHostContext.OptInt(opts, "timeoutMs", 8000);
        var baseFilter = BuildLootFilter(opts, ignoreFullBag: true);
        var ignoreFullBag = ScriptHostContext.OptBool(opts, "ignoreFullBag", false);

        var s0 = _ctx.Snap();
        if (!s0.InGame || _player.isDead())
            return new { picked = 0, skipped = 0, inventoryFull = isInventoryFull(), reason = "not_alive", items = Array.Empty<string>() };

        ResetBlacklistOnAreaChange(s0.AreaHash);

        var pickedNames = new List<string>();
        var skipped = 0;
        var deadline = _ctx.Clock.UtcNow.AddMilliseconds(timeoutMs);

        for (int attempt = 0; attempt < maxItems && _ctx.Clock.UtcNow <= deadline; attempt++)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            var s = _ctx.Snap();
            if (!s.InGame || s.AreaHash != s0.AreaHash)
                return new { picked = pickedNames.Count, skipped, inventoryFull = isInventoryFull(), reason = "zone_changed", items = pickedNames.ToArray() };
            if (_player.isDead() || _world.inHazard())
                return new { picked = pickedNames.Count, skipped, inventoryFull = isInventoryFull(), reason = "danger_abort", items = pickedNames.ToArray() };
            if (dangerRadius > 0 && _world.findMonsters(dangerRadius).Length > 0)
                return new { picked = pickedNames.Count, skipped, inventoryFull = isInventoryFull(), reason = "monsters_nearby", items = pickedNames.ToArray() };

            // When backpack is already latched full, still allow Gold & QuestItems, but suppress bulky items
            // so the bot never spams ground equipment clicks instead of TPing to town to sell.
            var fullNow = !ignoreFullBag && isInventoryFull();
            var lowSpace = !ignoreFullBag && s.PersistentInventory is { HasData: true } lpInv && lpInv.OccupiedBagCells >= 48;
            var mediumSpace = !ignoreFullBag && s.PersistentInventory is { HasData: true } mpInv && mpInv.OccupiedBagCells >= 38;
            var filter = fullNow
                ? baseFilter with { Currency = false, Gems = false, Equipment = false, Flasks = false }
                : baseFilter;

            var candidates = CollectLootCandidates(maxDist, filter, onlyPickupable: true);
            var target = candidates.FirstOrDefault(c =>
                !IsBlacklisted(c)
                && !(lowSpace && c.Classified.Kind is LootKind.Equipment or LootKind.Other && c.Classified.Priority < 80)
                && !(mediumSpace && c.Classified.Kind is LootKind.Equipment or LootKind.Other && c.Classified.Priority < 75));
            if (target is null)
                break;

            if (target.HasScreenRect)
            {
                if (!_ctx.EnsureInputReady($"loot click {target.DisplayName} @ ({target.ScreenX},{target.ScreenY})", needsMouse: true))
                    return new { picked = pickedNames.Count, skipped, inventoryFull = isInventoryFull(), reason = "not_focused", items = pickedNames.ToArray() };

                _ctx.Log($"[LOOT] 拾取 [{target.Classified.CategoryZh}] {target.DisplayName} (prio={target.Classified.Priority})");
                var posBeforeClick = s.PlayerGrid;
                var beforeNearWorldItems = CountNearbyWorldItems(s, posBeforeClick, 24f);
                var beforeMemCount = s.PersistentInventory is { HasData: true } bpi ? bpi.BackpackItems.Count : -1;
                var beforeOccCells = s.PersistentInventory is { HasData: true } bpo ? bpo.OccupiedBagCells : -1;
                var spotClickKey = BuildSpotClickKey(posBeforeClick, target.DisplayName);
                var spotClicks = _spotClickCounts.TryGetValue(spotClickKey, out var sc0) ? sc0 + 1 : 1;
                _spotClickCounts[spotClickKey] = spotClicks;
                _input.click(target.ScreenX, target.ScreenY, "LMB", 55);

                if (_ctx.DryRun)
                {
                    pickedNames.Add(target.DisplayName);
                    _totalPickedCount++;
                    return new { picked = pickedNames.Count, skipped, inventoryFull = isInventoryFull(), reason = "dry_run_preview", items = pickedNames.ToArray() };
                }

                // Wait up to 900ms while label is still present AND player is walking toward it,
                // returning immediately (~260ms) once the item disappears from ground.
                bool stillThere = true;
                var lastPos = posBeforeClick;
                var totalMoved = 0f;
                for (int poll = 0; poll < 5; poll++)
                {
                    _ctx.Sleep(poll == 0 ? 260 : 150);
                    var curSnap = _ctx.Snap();
                    if (!curSnap.InGame || curSnap.AreaHash != s0.AreaHash)
                        return new { picked = pickedNames.Count, skipped, inventoryFull = isInventoryFull(), reason = "zone_changed", items = pickedNames.ToArray() };
                    var stepMoved = (curSnap.PlayerGrid - lastPos).Length();
                    totalMoved = (curSnap.PlayerGrid - posBeforeClick).Length();
                    lastPos = curSnap.PlayerGrid;

                    var afterCandidates = CollectLootCandidates(maxDist, filter, onlyPickupable: true);
                    stillThere = afterCandidates.Any(c =>
                        string.Equals(c.Key, target.Key, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(c.StableKey, target.StableKey, StringComparison.OrdinalIgnoreCase)
                        || (c.HasScreenRect
                            && string.Equals(c.DisplayName, target.DisplayName, StringComparison.OrdinalIgnoreCase)
                            && Math.Abs(c.ScreenX - target.ScreenX) <= 64
                            && Math.Abs(c.ScreenY - target.ScreenY) <= 64));
                    if (!stillThere)
                        break;
                    // If the player stopped moving (already at item or blocked), no need to wait further
                    if (poll >= 1 && stepMoved < 0.8f)
                        break;
                }
                var afterSnap = _ctx.Snap();
                var afterNearWorldItems = CountNearbyWorldItems(afterSnap, posBeforeClick, 24f);
                var isNonStackableLoot = target.Classified.Kind is LootKind.Equipment or LootKind.Flask or LootKind.SkillGem or LootKind.Other;
                var memVerifiedUnpicked = isNonStackableLoot
                    && !stillThere
                    && beforeMemCount >= 0
                    && afterSnap.PersistentInventory is { HasData: true } api
                    && api.BackpackItems.Count <= beforeMemCount
                    && api.OccupiedBagCells <= beforeOccCells;
                var dropSwapChurn = target.Classified.Kind != LootKind.Gold
                    && !stillThere
                    && totalMoved < 8.0f
                    && ((beforeNearWorldItems > 0 && afterNearWorldItems >= beforeNearWorldItems && spotClicks >= 2)
                        || spotClicks >= 4);
                if (stillThere || dropSwapChurn || memVerifiedUnpicked)
                {
                    RecordFailedAttempt(target);
                    if (dropSwapChurn)
                    {
                        // Blacklist both label and nearby WorldItem spatial buckets so cursor-drop ID churn cannot loop!
                        RecordFailedAttempt(target);
                        BlacklistNearbyWorldItemSpots(afterSnap, posBeforeClick, 24f);
                    }
                    skipped++;
                    // Only count toward full-bag latch if it's a non-Gold item AND the player wasn't still walking a long distance to reach it
                    if (target.Classified.Kind != LootKind.Gold && totalMoved < 8.0f)
                    {
                        _consecutiveFullBagRejects++;
                        if (_consecutiveFullBagRejects >= 3)
                        {
                            _inventoryFullLatched = true;
                            _ctx.Log($"[LOOT] 连续 {_consecutiveFullBagRejects} 次点击地面物品 \"{target.DisplayName}\" 均未能入包（含原地回弹），判定背包已满，停止重试并准备回城出售");
                            break;
                        }
                    }
                }
                else
                {
                    pickedNames.Add(target.DisplayName);
                    _totalPickedCount++;
                    _consecutiveFullBagRejects = 0;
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
                        return new { picked = pickedNames.Count, skipped, inventoryFull = isInventoryFull(), reason = "dry_run_approach", items = pickedNames.ToArray() };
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
                        var beforeSnap = _ctx.Snap();
                        var itemGrid = new System.Numerics.Vector2(target.GridX, target.GridY);
                        var beforeNearWorldItems = CountNearbyWorldItems(beforeSnap, itemGrid, 14f);
                        var spotClickKey = BuildSpotClickKey(itemGrid, target.DisplayName);
                        var spotClicks = _spotClickCounts.TryGetValue(spotClickKey, out var sc0) ? sc0 + 1 : 1;
                        _spotClickCounts[spotClickKey] = spotClicks;

                        _ctx.Log($"[LOOT] 点击拾取 [{target.Classified.CategoryZh}] {target.DisplayName}");
                        _input.click(sp.screenX, sp.screenY, "LMB", 55);
                        if (_ctx.DryRun)
                        {
                            pickedNames.Add(target.DisplayName);
                            _totalPickedCount++;
                            return new { picked = pickedNames.Count, skipped, inventoryFull = isInventoryFull(), reason = "dry_run_preview", items = pickedNames.ToArray() };
                        }
                        _ctx.Sleep(260);

                        var afterSnap = _ctx.Snap();
                        var entityStillPresent = target.EntityId != 0
                            && afterSnap.Entities.Any(e => e.Id == target.EntityId);
                        var afterNearWorldItems = CountNearbyWorldItems(afterSnap, itemGrid, 14f);
                        // Detect PoE2 full-bag/cursor-drop ID churn: old EntityId vanishes while a new WorldItem
                        // immediately respawns on the exact same spot (afterNearWorldItems >= beforeNearWorldItems)!
                        var entityChurn = !entityStillPresent
                            && beforeNearWorldItems > 0
                            && afterNearWorldItems >= beforeNearWorldItems;
                        if (entityStillPresent || entityChurn || spotClicks >= 3)
                        {
                            RecordFailedAttempt(target);
                            if (entityChurn || spotClicks >= 3)
                                RecordFailedAttempt(target);
                            skipped++;
                            // Only treat verified pickup/re-drop churn (not missed 3D floor clicks) as a full-bag signal.
                            if (entityChurn)
                            {
                                _consecutiveFullBagRejects++;
                                if (_consecutiveFullBagRejects >= 3)
                                {
                                    _inventoryFullLatched = true;
                                    _ctx.Log($"[LOOT] 连续 {_consecutiveFullBagRejects} 次点击掉落实体 \"{target.DisplayName}\" 出现原地回弹，判定背包已满，准备回城出售");
                                    break;
                                }
                            }
                        }
                        else
                        {
                            pickedNames.Add(target.DisplayName);
                            _totalPickedCount++;
                            _consecutiveFullBagRejects = 0;
                        }
                    }
                    else
                    {
                        RecordFailedAttempt(target);
                        skipped++;
                    }
                }
            }
        }

        var invFull = isInventoryFull();
        return new
        {
            picked = pickedNames.Count,
            skipped,
            totalSessionPicked = _totalPickedCount,
            inventoryFull = invFull,
            reason = pickedNames.Count > 0 ? "picked" : (invFull ? "inventory_full" : "none_nearby"),
            items = pickedNames.ToArray(),
        };
    }

    public void clearBlacklist()
    {
        _failedAttempts.Clear();
        _spotClickCounts.Clear();
        _nameFailedInArea.Clear();
    }

    public void resetInventoryFullLatch()
    {
        _inventoryFullLatched = false;
        _consecutiveFullBagRejects = 0;
    }

    private bool IsBlacklisted(LootCandidate c)
    {
        if (_failedAttempts.TryGetValue(c.Key, out var f1) && f1 >= 2)
            return true;
        if (!string.IsNullOrEmpty(c.StableKey) && _failedAttempts.TryGetValue(c.StableKey, out var f2) && f2 >= 2)
            return true;
        if (c.Classified.Kind is not (LootKind.Gold or LootKind.QuestItem)
            && !string.IsNullOrWhiteSpace(c.DisplayName)
            && _nameFailedInArea.TryGetValue(c.DisplayName.Trim(), out var nf))
        {
            if (nf.Fails >= 3 && (_ctx.Clock.UtcNow - nf.LastUtc).TotalSeconds <= 180.0)
                return true;
            if ((_ctx.Clock.UtcNow - nf.LastUtc).TotalSeconds > 180.0)
                _nameFailedInArea.Remove(c.DisplayName.Trim());
        }
        return false;
    }

    private void RecordFailedAttempt(LootCandidate c)
    {
        _failedAttempts[c.Key] = _failedAttempts.TryGetValue(c.Key, out var f1) ? f1 + 1 : 1;
        if (!string.IsNullOrEmpty(c.StableKey) && !string.Equals(c.StableKey, c.Key, StringComparison.OrdinalIgnoreCase))
            _failedAttempts[c.StableKey] = _failedAttempts.TryGetValue(c.StableKey, out var f2) ? f2 + 1 : 1;
        if (c.Classified.Kind is not (LootKind.Gold or LootKind.QuestItem) && !string.IsNullOrWhiteSpace(c.DisplayName))
        {
            var key = c.DisplayName.Trim();
            var prev = _nameFailedInArea.TryGetValue(key, out var p)
                && (_ctx.Clock.UtcNow - p.LastUtc).TotalSeconds <= 180.0 ? p.Fails : 0;
            _nameFailedInArea[key] = (prev + 1, _ctx.Clock.UtcNow);
        }
    }

    private void ResetBlacklistOnAreaChange(uint areaHash)
    {
        if (areaHash != _blacklistAreaHash)
        {
            _blacklistAreaHash = areaHash;
            _failedAttempts.Clear();
            _spotClickCounts.Clear();
            _nameFailedInArea.Clear();
            _consecutiveFullBagRejects = 0;
        }
    }

    private static string BuildSpotClickKey(System.Numerics.Vector2 grid, string displayName)
        => $"spot:{(int)MathF.Round(grid.X / 12f)}:{(int)MathF.Round(grid.Y / 12f)}:{displayName.Trim()}";

    private static string BuildEntitySpotKey(float gx, float gy)
        => $"entspot:{(int)MathF.Round(gx / 8f)}:{(int)MathF.Round(gy / 8f)}";

    private static int CountNearbyWorldItems(ScriptGameSnapshot snap, System.Numerics.Vector2 center, float radius)
    {
        var rSq = radius * radius;
        var count = 0;
        for (int i = 0; i < snap.Entities.Count; i++)
        {
            var e = snap.Entities[i];
            if (e.Category != Poe2Live.EntityCategory.Loot
                && !e.Metadata.Contains("WorldItem", StringComparison.OrdinalIgnoreCase)
                && !e.Metadata.Contains("/Items/", StringComparison.OrdinalIgnoreCase))
                continue;
            if (System.Numerics.Vector2.DistanceSquared(e.Grid, center) <= rSq)
                count++;
        }
        return count;
    }

    private void BlacklistNearbyWorldItemSpots(ScriptGameSnapshot snap, System.Numerics.Vector2 center, float radius)
    {
        var rSq = radius * radius;
        for (int i = 0; i < snap.Entities.Count; i++)
        {
            var e = snap.Entities[i];
            if (e.Category != Poe2Live.EntityCategory.Loot
                && !e.Metadata.Contains("WorldItem", StringComparison.OrdinalIgnoreCase)
                && !e.Metadata.Contains("/Items/", StringComparison.OrdinalIgnoreCase))
                continue;
            if (System.Numerics.Vector2.DistanceSquared(e.Grid, center) <= rSq)
            {
                var sk = BuildEntitySpotKey(e.Grid.X, e.Grid.Y);
                _failedAttempts[sk] = 4;
                _failedAttempts[$"ent:{e.Id}"] = 4;
            }
        }
    }

    private sealed record LootCandidate(
        string Key,
        string StableKey,
        string Source,
        ClassifiedLoot Classified,
        string DisplayName,
        bool HasScreenRect,
        int ScreenX,
        int ScreenY,
        float GridX,
        float GridY,
        float Dist,
        uint EntityId = 0);

    private static IReadOnlyList<string>? OptStringList(IDictionary<string, object?>? opts, string key)
    {
        if (opts is null || !opts.TryGetValue(key, out var raw) || raw is null)
            return null;
        if (raw is IReadOnlyList<string> strList)
            return strList;
        if (raw is IEnumerable seq && raw is not string)
        {
            var res = new List<string>();
            foreach (var item in seq)
            {
                var s = item?.ToString()?.Trim();
                if (!string.IsNullOrEmpty(s))
                    res.Add(s);
            }
            return res;
        }
        return null;
    }

    private AgentLootFilter BuildLootFilter(IDictionary<string, object?>? opts, bool ignoreFullBag)
    {
        var auto = _ctx.CombatHub.ResolveActiveProfile(out _, out _).Automation;
        var hasCustom = opts is not null;
        var enabled = !hasCustom || !opts!.ContainsKey("enabled")
            ? true
            : ScriptHostContext.OptBool(opts, "enabled", true);
        var questItems = hasCustom && opts!.ContainsKey("questItems")
            ? ScriptHostContext.OptBool(opts, "questItems", true)
            : (auto?.LootQuestItems ?? true);
        var gold = ScriptHostContext.OptBool(opts, "gold", auto?.LootGold ?? true);
        var currency = ScriptHostContext.OptBool(opts, "currency", auto?.LootCurrency ?? true);
        var gems = ScriptHostContext.OptBool(opts, "gems", auto?.LootGems ?? true);
        var equipment = ScriptHostContext.OptBool(opts, "equipment", auto?.LootEquipment ?? true);
        var flasks = ScriptHostContext.OptBool(opts, "flasks", auto?.LootFlasks ?? true);
        var whitelist = OptStringList(opts, "whitelist") ?? auto?.LootWhitelist;
        var blacklist = OptStringList(opts, "blacklist") ?? auto?.LootBlacklist;
        _ = ignoreFullBag;
        return new AgentLootFilter(enabled, questItems, currency, gems, gold, equipment, flasks, whitelist, blacklist);
    }

    private List<LootCandidate> CollectLootCandidates(
        double maxDist,
        AgentLootFilter filter,
        bool onlyPickupable)
    {
        var s = _ctx.Snap();
        if (s.PersistentInventory is { HasData: true } pinv)
        {
            var empty = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var slotName in new[] { "MainHand", "OffHand", "Helm", "BodyArmour", "Gloves", "Boots", "Belt", "Amulet", "Ring1", "Ring2" })
            {
                if (!pinv.EquippedItems.ContainsKey(slotName))
                    empty.Add(slotName);
            }
            _lastObservedEmptyEquipSlots = empty;
        }
        else if (s.InventoryUi?.EquipmentSlots is { Count: > 0 } eqSlots
            && eqSlots.Values.Any(v => v.IsOccupied))
        {
            var empty = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in eqSlots)
            {
                if (!kv.Value.IsOccupied)
                    empty.Add(kv.Key);
            }
            _lastObservedEmptyEquipSlots = empty;
        }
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
                var okPick = PerceptionProjection.TryClassifyFilteredLoot(
                    lb.Metadata, lb.Text, in filter, preferredWeapons, out var cls,
                    groundItem: null, emptyEquipSlots: _lastObservedEmptyEquipSlots);
                if (onlyPickupable && !okPick) continue;

                var scale = winH / Math.Max(1.0, lb.CanvasHeight > 0 ? lb.CanvasHeight : 1600.0);
                var cx = (int)Math.Round((lb.X + lb.Width * 0.5) * scale);
                var cy = (int)Math.Round((lb.Y + lb.Height * 0.5) * scale);
                // Ignore labels clipped under HUD bars
                if (cx < winW * 0.04 || cx > winW * 0.96 || cy < winH * 0.05 || cy > winH * 0.84) continue;

                var key = $"lbl:{lb.Address:X}";
                if (!seenKeys.Add(key)) continue;
                var display = !string.IsNullOrWhiteSpace(lb.Text) ? lb.Text : ScriptHostContext.ShortName(lb.Metadata);
                var stableKey = $"lblgrid:{display.Trim()}@{(int)MathF.Round(s.PlayerGrid.X / 24f)}:{(int)MathF.Round(s.PlayerGrid.Y / 24f)}";
                var screenCenterDist = MathF.Sqrt((cx - winW * 0.5f) * (cx - winW * 0.5f) + (cy - winH * 0.45f) * (cy - winH * 0.45f)) / 40f;
                list.Add(new LootCandidate(key, stableKey, "label", cls, display, true, s.WindowX + cx, s.WindowY + cy, s.PlayerGrid.X, s.PlayerGrid.Y, screenCenterDist));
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

            var itemMeta = !string.IsNullOrWhiteSpace(e.GroundItem?.Metadata) ? e.GroundItem!.Metadata : e.Metadata;
            var itemLabel = !string.IsNullOrWhiteSpace(e.GroundItem?.DisplayName) ? e.GroundItem!.DisplayName : "";
            var okPick = PerceptionProjection.TryClassifyFilteredLoot(
                itemMeta, itemLabel, in filter, preferredWeapons, out var cls,
                groundItem: e.GroundItem, emptyEquipSlots: _lastObservedEmptyEquipSlots);
            if (onlyPickupable && !okPick) continue;

            var key = $"ent:{e.Id}";
            if (!seenKeys.Add(key)) continue;
            var stableEntityKey = BuildEntitySpotKey(e.Grid.X, e.Grid.Y);
            var display = !string.IsNullOrWhiteSpace(itemLabel) ? itemLabel : ScriptHostContext.ShortName(itemMeta);
            list.Add(new LootCandidate(key, stableEntityKey, "entity", cls, string.IsNullOrWhiteSpace(display) ? cls.CategoryZh : display, false, 0, 0, e.Grid.X, e.Grid.Y, dist, e.Id));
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
