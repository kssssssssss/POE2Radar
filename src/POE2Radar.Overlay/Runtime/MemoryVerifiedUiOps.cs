using System.Diagnostics;
using POE2Radar.Core.BuildEngine;
using POE2Radar.Core.Game;
using POE2Radar.Core.Time;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Native;
using POE2Radar.Overlay.Scripting;

namespace POE2Radar.Overlay.Runtime;

public sealed record UiOpResult(
    bool Ok,
    string Code,
    string Detail,
    int ElapsedMs,
    object? Data = null);

public sealed class MemoryVerifiedUiOps
{
    private const ushort EscapeVk = 0x1B;
    private const ushort InventoryKeyVk = 0x49;
    private const ushort SkillsKeyVk = 0x47;
    private const ushort LeftControlVk = 0xA2;
    private const ushort KeyA = 0x41;
    private const ushort PasteKeyVk = 0x56;

    private readonly IScriptRuntime _runtime;
    private readonly InputArbiter _arbiter;
    private readonly IClock _clock;
    private readonly CancellationToken _ct;
    private readonly Action<string>? _log;
    private readonly bool _dryRun;
    private readonly bool _isLiveNativeInput;
    private readonly Func<string, bool, bool, bool>? _ensureInputReady;
    private readonly Action? _onSkillBarChanged;

    public MemoryVerifiedUiOps(
        IScriptRuntime runtime,
        InputArbiter arbiter,
        IClock clock,
        CancellationToken ct,
        Action<string>? log = null,
        bool dryRun = false,
        bool isLiveNativeInput = false,
        Func<string, bool, bool, bool>? ensureInputReady = null,
        Action? onSkillBarChanged = null)
    {
        _runtime = runtime;
        _arbiter = arbiter;
        _clock = clock;
        _ct = ct;
        _log = log;
        _dryRun = dryRun;
        _isLiveNativeInput = isLiveNativeInput;
        _ensureInputReady = ensureInputReady;
        _onSkillBarChanged = onSkillBarChanged;
    }

    public static object BuildOpsState(ScriptGameSnapshot snap)
    {
        var pinv = snap.PersistentInventory ?? PersistentInventorySnapshot.Empty;
        var cm = snap.CharacterMemory ?? CharacterMemorySnapshot.Empty;
        var prog = snap.ProgressionUi ?? Poe2Live.ProgressionUiInfo.Empty;
        var invUi = snap.InventoryUi ?? Poe2Live.InventoryUiInfo.Empty;

        return new
        {
            ok = true,
            inGame = snap.InGame,
            areaCode = snap.AreaCode,
            hasPersistentInventory = pinv.HasData,
            bagOccupiedCells = pinv.HasData ? pinv.OccupiedBagCells : invUi.OccupiedCells,
            bagTotalCells = pinv.HasData ? pinv.TotalBagCells : invUi.TotalCells,
            cursorItem = pinv.CursorItem is { } cur
                ? new
                {
                    entityAddress = $"0x{cur.EntityAddress:X}",
                    displayName = cur.DisplayName,
                    metadata = cur.Metadata,
                    cellsW = cur.CellsW,
                    cellsH = cur.CellsH,
                }
                : null,
            openPanels = new
            {
                inventory = invUi.IsInventoryOpen,
                vendor = invUi.IsVendorWindowOpen,
                skills = prog.IsSkillsPanelOpen,
                gemCutting = prog.IsGemCutPanelOpen || prog.GemCutting?.IsOpen == true,
                skillPicker = prog.SkillBar?.IsPickerOpen == true,
                passiveTree = prog.IsPassiveTreeOpen,
            },
            equippedItems = pinv.EquippedItems.ToDictionary(
                kv => kv.Key,
                kv => new
                {
                    entityAddress = $"0x{kv.Value.EntityAddress:X}",
                    displayName = kv.Value.DisplayName,
                    rarity = kv.Value.Rarity.ToString(),
                    itemLevel = kv.Value.ItemLevel,
                    metadata = kv.Value.Metadata,
                }),
            bagGems = pinv.GetBackpackGems().Select(g => new
            {
                entityAddress = $"0x{g.EntityAddress:X}",
                col = g.Col,
                row = g.Row,
                displayName = g.DisplayName,
                gemLevel = g.EffectiveGemLevel,
                isUncut = g.IsUncutGem,
                isSupport = g.IsSupportGem,
                kind = g.IsUncutSkillGem ? "UncutSkill"
                    : g.IsUncutSupportGem ? "UncutSupport"
                    : g.IsUncutSpiritGem ? "UncutSpirit"
                    : g.IsSupportGem ? "CutSupport"
                    : "CutSkill",
                metadata = g.Metadata,
            }).ToArray(),
            equippedSkillGems = pinv.EquippedSkillGems.Select(g => new
            {
                entityAddress = $"0x{g.EntityAddress:X}",
                col = g.Col,
                row = g.Row,
                displayName = g.DisplayName,
                gemLevel = g.GemLevel,
                metadata = g.Metadata,
            }).ToArray(),
            actorSkills = (cm.ActorSkills ?? Array.Empty<MemoryActorSkillSnapshot>()).Select(s => new
            {
                skillId = s.SkillId,
                grantedEffectId = s.GrantedEffectId,
                actionType = s.ActionType,
                level = s.Level,
                castTimeMs = s.CastTimeMs,
            }).ToArray(),
            skillBarSlots = (prog.SkillBar?.Slots ?? Array.Empty<Poe2Live.SkillBarSlotInfo>()).Select(s => new
            {
                slotIndex = s.SlotIndex,
                key = s.KeyName,
                isBound = s.IsBound,
                iconStem = SkillAliasCatalog.ExtractIconStem(s.IconPath),
            }).ToArray(),
            spiritAvailable = prog.SkillsPanel?.SpiritAvailable ?? -1,
            spiritMax = prog.SkillsPanel?.SpiritMax ?? -1,
            passiveTree = new
            {
                isOpen = prog.IsPassiveTreeOpen,
                unspent = prog.UnspentPassivePoints,
                unconfirmed = prog.UnconfirmedPassiveChanges,
                viewportAvail = prog.PassiveViewport?.Available ?? false,
                posX = prog.PassiveViewport?.CanvasPosX ?? 0f,
                posY = prog.PassiveViewport?.CanvasPosY ?? 0f,
                zoom = prog.PassiveViewport?.CanvasScale ?? 0f,
            },
            skillsPanelRows = (prog.SkillsPanel?.Rows ?? Array.Empty<Poe2Live.SkillPanelRowInfo>()).Select(r =>
            {
                var canvasH = prog.SkillsPanel?.CanvasHeight ?? 1600f;
                int plusX = 0, plusY = 0, minusX = 0, minusY = 0;
                if (r.PlusButtonRect is { IsValid: true } pr)
                {
                    var (px, py) = Poe2Live.UiRectToClientPixel(pr, snap.WindowWidth, snap.WindowHeight, canvasH);
                    plusX = snap.WindowX + px; plusY = snap.WindowY + py;
                }
                if (r.MinusButtonRect is { IsValid: true } mr)
                {
                    var (mx, my) = Poe2Live.UiRectToClientPixel(mr, snap.WindowWidth, snap.WindowHeight, canvasH);
                    minusX = snap.WindowX + mx; minusY = snap.WindowY + my;
                }
                return new
                {
                    rowIndex = r.RowIndex,
                    title = r.Title,
                    gemLevel = r.GemLevel,
                    commandSubSkill = r.CommandSubSkillTitle,
                    isItemGranted = r.IsItemGranted,
                    isMinionRow = r.IsMinionRow,
                    minionCount = r.MinionCount,
                    openSupportSockets = r.SupportSockets.Count(s => !s.IsOccupied),
                    totalSupportSockets = r.SupportSockets.Count,
                    plusX, plusY, minusX, minusY,
                };
            }).ToArray(),
        };
    }

    public bool WaitUntil(Func<ScriptGameSnapshot, bool> predicate, int timeoutMs, int pollMs = 25)
    {
        if (predicate(_runtime.GetSnapshot()))
            return true;
        if (_dryRun)
            return false;
        int step = Math.Max(5, pollMs);
        var deadline = _clock.UtcNow.AddMilliseconds(Math.Max(step, timeoutMs));
        int maxPolls = Math.Max(1, timeoutMs / step + 4);
        for (int i = 0; i < maxPolls && _clock.UtcNow < deadline; i++)
        {
            _ct.ThrowIfCancellationRequested();
            _clock.Sleep(step, _ct);
            if (predicate(_runtime.GetSnapshot()))
                return true;
        }
        return predicate(_runtime.GetSnapshot());
    }

    public bool TryParkCursorToFreeCell(int preferredCol = -1, int preferredRow = -1, bool keepInventoryOpen = true)
    {
        var snap = _runtime.GetSnapshot();
        var pinv = snap.PersistentInventory;
        var invUi = snap.InventoryUi;
        var hasCursor = (pinv is { HasData: true, HasCursorItem: true })
            || (pinv is not { HasData: true } && invUi is { HasCursorItem: true });
        if (!hasCursor)
            return true;

        var openedInv = false;
        try
        {
            if (!EnsureInventoryOpen(ref openedInv, "ops.park_cursor"))
                return false;

            snap = _runtime.GetSnapshot();
            pinv = snap.PersistentInventory;
            invUi = snap.InventoryUi;
            if (invUi is not { IsInventoryOpen: true } || invUi.GridWidth < 24f || invUi.GridHeight < 10f)
                return false;

            int reqW = pinv?.CursorItem?.CellsW ?? (invUi.CursorItemCellsW is >= 1 and <= 4 ? invUi.CursorItemCellsW : 1);
            int reqH = pinv?.CursorItem?.CellsH ?? (invUi.CursorItemCellsH is >= 1 and <= 4 ? invUi.CursorItemCellsH : 1);

            int dropCol = -1;
            int dropRow = -1;
            if (pinv is { HasData: true })
            {
                if (preferredCol >= 0 && preferredRow >= 0 && CanFitAt(pinv, preferredCol, preferredRow, reqW, reqH))
                {
                    dropCol = preferredCol;
                    dropRow = preferredRow;
                }
                else if (pinv.TryFindEmptyRect(reqW, reqH, out var fc, out var fr))
                {
                    dropCol = fc;
                    dropRow = fr;
                }
            }
            else if (invUi.TryFindEmptySlotCenter(reqW, reqH) is { } uiSlot)
            {
                dropCol = uiSlot.Col;
                dropRow = uiSlot.Row;
            }

            if (dropCol < 0 || dropRow < 0)
                return false;

            if (!TryBagCellToScreenPixel(snap, dropCol, dropRow, reqW, reqH, out var sx, out var sy))
                return false;

            Click(sx, sy, MouseButton.Left, 40);
            return WaitUntil(s =>
                (s.PersistentInventory is { HasData: true } p && !p.HasCursorItem)
                || (s.PersistentInventory is not { HasData: true } && s.InventoryUi is { HasCursorItem: false }),
                timeoutMs: 420);
        }
        finally
        {
            if (openedInv && !keepInventoryOpen)
                ClosePanelsCleanly();
        }
    }

    public UiOpResult EquipItemFromBag(
        int col,
        int row,
        string? targetSlot = null,
        bool allowOffHandSlide = false,
        bool keepInventoryOpen = false)
    {
        var sw = Stopwatch.StartNew();
        var snap = _runtime.GetSnapshot();
        if (!snap.InGame)
            return Fail("not_in_game", "Not in game", sw);
        var pinv = snap.PersistentInventory;
        if (pinv is not { HasData: true })
            return Fail("no_persistent_inventory", "PersistentInventory not available", sw);

        var bagItem = pinv.FindBackpackItemAt(col, row);
        if (bagItem is null)
            return Fail("bag_slot_empty", $"No item at backpack ({col},{row})", sw);

        var slotName = !string.IsNullOrWhiteSpace(targetSlot) ? targetSlot.Trim() : bagItem.InferredEquipmentSlot;
        if (string.IsNullOrEmpty(slotName))
            return Fail("unknown_target_slot", $"Cannot infer equipment slot for \"{bagItem.DisplayName}\"", sw);

        if (!EnsureReady($"ops.equip_item({bagItem.DisplayName}->{slotName})"))
            return Fail("input_not_ready", "Game window not focused or input blocked", sw);

        var openedInv = false;
        try
        {
            if (!TryParkCursorToFreeCell(keepInventoryOpen: true))
                return Fail("cursor_occupied", "Cursor already holds an item and bag has no space", sw);
            if (!EnsureInventoryOpen(ref openedInv, "ops.equip_item.open_inv"))
                return Fail("inventory_open_failed", "Failed to open Inventory panel", sw);

            snap = _runtime.GetSnapshot();
            if (!TryBagCellToScreenPixel(snap, bagItem.Col, bagItem.Row, bagItem.CellsW, bagItem.CellsH, out var bx, out var by))
                return Fail("bag_geometry_unavailable", "Inventory grid geometry unavailable", sw);
            if (!TryEquipSlotToScreenPixel(snap, slotName, out var ex, out var ey))
                return Fail("equip_slot_geometry_unavailable", $"Equipment slot \"{slotName}\" geometry unavailable", sw);

            var expectedAddr = bagItem.EntityAddress;
            var prevEquippedAddr = snap.PersistentInventory?.EquippedItems.TryGetValue(slotName, out var prevEq) == true
                ? prevEq.EntityAddress
                : 0;
            var partnerRingSlot = string.Equals(slotName, "Ring1", StringComparison.OrdinalIgnoreCase)
                ? "Ring2"
                : string.Equals(slotName, "Ring2", StringComparison.OrdinalIgnoreCase)
                    ? "Ring1"
                    : "";
            var prevPartnerRingAddr = !string.IsNullOrEmpty(partnerRingSlot)
                && snap.PersistentInventory?.EquippedItems.TryGetValue(partnerRingSlot, out var prevPr) == true
                ? prevPr.EntityAddress
                : 0;
            var prevFlaskAddrs = new HashSet<nint>(
                (snap.PersistentInventory?.FlaskItems ?? Array.Empty<MemoryItemSnapshot>()).Select(f => f.EntityAddress));

            Click(bx, by, MouseButton.Left, 40);
            var lifted = WaitUntil(s =>
                MatchesItemIdentity(s.PersistentInventory?.CursorItem, bagItem), 450);
            if (!lifted)
                return Fail("pickup_failed", $"Item \"{bagItem.DisplayName}\" was not lifted onto cursor", sw);

            Click(ex, ey, MouseButton.Left, 40);
            string actualSlot = slotName;
            var landed = WaitUntil(s =>
            {
                var p = s.PersistentInventory;
                if (p is not { HasData: true }) return false;
                if (p.EquippedItems.TryGetValue(slotName, out var eqNow)
                    && eqNow.EntityAddress != prevEquippedAddr
                    && MatchesItemIdentity(eqNow, bagItem))
                {
                    actualSlot = slotName;
                    return true;
                }
                if (!string.IsNullOrEmpty(partnerRingSlot)
                    && p.EquippedItems.TryGetValue(partnerRingSlot, out var prNow)
                    && prNow.EntityAddress != prevPartnerRingAddr
                    && MatchesItemIdentity(prNow, bagItem))
                {
                    actualSlot = partnerRingSlot;
                    return true;
                }
                if (string.Equals(slotName, "OffHand", StringComparison.OrdinalIgnoreCase)
                    && p.EquippedItems.TryGetValue("MainHand", out var mhNow)
                    && MatchesItemIdentity(mhNow, bagItem))
                {
                    actualSlot = "MainHand";
                    return true;
                }
                if ((string.Equals(slotName, "LifeFlask", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(slotName, "ManaFlask", StringComparison.OrdinalIgnoreCase))
                    && p.FlaskItems.Any(f => !prevFlaskAddrs.Contains(f.EntityAddress) && MatchesItemIdentity(f, bagItem)))
                {
                    return true;
                }
                return false;
            }, 520);

            var postSnap = _runtime.GetSnapshot();
            var postCursor = postSnap.PersistentInventory?.CursorItem;
            if (!landed)
            {
                if (postCursor is not null)
                    TryParkCursorToFreeCell(bagItem.Col, bagItem.Row, keepInventoryOpen: true);
                return Fail("equip_rejected_rolled_back",
                    $"Equip \"{bagItem.DisplayName}\" into {slotName} rejected by client; item safely returned", sw);
            }

            if (postCursor is not null)
            {
                var slidToOffHand = false;
                if (allowOffHandSlide
                    && string.Equals(actualSlot, "MainHand", StringComparison.OrdinalIgnoreCase)
                    && postSnap.PersistentInventory?.EquippedItems.ContainsKey("OffHand") != true
                    && TryEquipSlotToScreenPixel(postSnap, "OffHand", out var ohx, out var ohy))
                {
                    Click(ohx, ohy, MouseButton.Left, 40);
                    slidToOffHand = WaitUntil(s => s.PersistentInventory is { HasData: true, HasCursorItem: false }, 420);
                }

                if (!slidToOffHand)
                    TryParkCursorToFreeCell(bagItem.Col, bagItem.Row, keepInventoryOpen: true);
            }

            var finalEqAddr = _runtime.GetSnapshot().PersistentInventory?.EquippedItems.TryGetValue(actualSlot, out var finalEq) == true
                ? finalEq.EntityAddress
                : expectedAddr;
            _log?.Invoke($"[OPS][EQUIP] {bagItem.DisplayName} -> {actualSlot} ({sw.ElapsedMilliseconds}ms)");
            return Ok("equipped", $"Equipped \"{bagItem.DisplayName}\" into {actualSlot}", sw, new
            {
                actualSlot,
                displayName = bagItem.DisplayName,
                entityAddress = $"0x{finalEqAddr:X}",
                replacedAddress = prevEquippedAddr != 0 ? $"0x{prevEquippedAddr:X}" : "",
                cursorCleared = _runtime.GetSnapshot().PersistentInventory?.HasCursorItem != true,
            });
        }
        finally
        {
            if (_runtime.GetSnapshot().PersistentInventory?.HasCursorItem == true)
                TryParkCursorToFreeCell(bagItem.Col, bagItem.Row, keepInventoryOpen: true);
            if (openedInv && !keepInventoryOpen)
                ClosePanelsCleanly();
        }
    }

    public UiOpResult EquipItemByName(
        string itemQuery,
        string? targetSlot = null,
        bool allowOffHandSlide = false,
        bool keepInventoryOpen = false)
    {
        var sw = Stopwatch.StartNew();
        var pinv = _runtime.GetSnapshot().PersistentInventory;
        if (pinv is not { HasData: true })
            return Fail("no_persistent_inventory", "PersistentInventory not available", sw);
        var q = (itemQuery ?? "").Trim();
        if (q.Length == 0)
            return Fail("empty_item_query", "Item query is empty", sw);

        var match = pinv.BackpackItems.FirstOrDefault(it =>
            it.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)
            || it.BaseId.Contains(q, StringComparison.OrdinalIgnoreCase)
            || it.Metadata.Contains(q, StringComparison.OrdinalIgnoreCase));
        if (match is null)
            return Fail("bag_item_not_found", $"No backpack item matching \"{q}\"", sw);
        return EquipItemFromBag(match.Col, match.Row, targetSlot, allowOffHandSlide, keepInventoryOpen);
    }

    public UiOpResult SwapSkillBarSlot(string keyName, string skillQuery, bool allowReplace = true, bool fallbackAnyUnbound = false)
    {
        var sw = Stopwatch.StartNew();
        var snap = _runtime.GetSnapshot();
        if (!snap.InGame)
            return Fail("not_in_game", "Not in game", sw);

        var targetKey = (keyName ?? "").Trim().ToUpperInvariant();
        if (targetKey is not ("RMB" or "MMB" or "Q" or "W" or "E" or "R" or "T"))
            return Fail("invalid_skill_key", $"Unsupported skill bar key \"{keyName}\"", sw);

        var (canonical, aliases, stems) = SkillAliasCatalog.ResolveQuery(skillQuery);
        if (aliases.Count == 0 && stems.Count == 0 && !fallbackAnyUnbound)
            return Fail("empty_skill_query", "Skill query is empty", sw);

        var sb0 = snap.ProgressionUi?.SkillBar;
        if (sb0 is not { Slots.Count: >= 4 })
            return Fail("skill_bar_unavailable", "HUD skill bar geometry unavailable", sw);

        var slot0 = sb0.Slots.FirstOrDefault(s => string.Equals(s.KeyName, targetKey, StringComparison.OrdinalIgnoreCase));
        if (slot0 is null || !slot0.Rect.IsValid)
            return Fail("skill_slot_not_found", $"Skill bar slot {targetKey} not found", sw);

        if (slot0.IsBound && MatchesIconPath(slot0.IconPath, stems, aliases))
            return Ok("already_bound", $"{targetKey} already bound to {canonical}", sw, new { key = targetKey, skill = canonical });

        if (slot0.IsBound && !allowReplace)
            return Fail("slot_occupied", $"{targetKey} is already bound and allowReplace is false", sw);

        if (!EnsureReady($"ops.swap_skill({targetKey}={canonical})"))
            return Fail("input_not_ready", "Game window not focused or input blocked", sw);

        ClosePanelsCleanly();
        snap = _runtime.GetSnapshot();
        var sb = snap.ProgressionUi?.SkillBar;
        var slot = sb?.Slots.FirstOrDefault(s => string.Equals(s.KeyName, targetKey, StringComparison.OrdinalIgnoreCase));
        if (sb is null || slot is null || !slot.Rect.IsValid)
            return Fail("skill_slot_lost", $"Skill bar slot {targetKey} lost after closing panels", sw);

        var (sx, sy) = CanvasRectToScreenPixel(snap, slot.Rect, sb.CanvasHeight);
        Click(sx, sy, MouseButton.Left, 45);

        if (!WaitUntil(s => s.ProgressionUi?.SkillBar?.IsPickerOpen == true, 800))
            return Fail("picker_open_failed", $"Skill picker did not open for {targetKey}", sw);

        var pickerSnap = _runtime.GetSnapshot();
        var pickerBar = pickerSnap.ProgressionUi?.SkillBar;
        if (pickerBar is not { IsPickerOpen: true })
            return Fail("picker_closed", "Skill picker closed unexpectedly", sw);

        var tile = MatchPickerTile(pickerBar.PickerTiles, stems, aliases);
        if (tile is null && fallbackAnyUnbound)
        {
            tile = pickerBar.PickerTiles.FirstOrDefault(t =>
                t.Rect.IsValid && !t.IsAlreadyBound
                && !string.IsNullOrEmpty(t.IconPath)
                && !t.IconPath.Contains("Basic", StringComparison.OrdinalIgnoreCase));
        }
        if (tile is null)
        {
            Click(sx, sy, MouseButton.Left, 35);
            WaitUntil(s => s.ProgressionUi?.SkillBar?.IsPickerOpen != true, 350);
            if (_runtime.GetSnapshot().ProgressionUi?.SkillBar?.IsPickerOpen == true)
                TapKey(EscapeVk, 35);
            return Fail("skill_tile_not_found", $"Skill \"{skillQuery}\" not found in picker ({pickerBar.PickerTiles.Count} tiles)", sw);
        }

        var prevIcon = slot.IconPath;
        var (tx, ty) = CanvasRectToScreenPixel(pickerSnap, tile.Rect, pickerBar.CanvasHeight);
        Click(tx, ty, MouseButton.Left, 45);

        var confirmed = WaitUntil(s =>
        {
            var cur = s.ProgressionUi?.SkillBar?.Slots
                .FirstOrDefault(x => string.Equals(x.KeyName, targetKey, StringComparison.OrdinalIgnoreCase));
            return cur is { IsBound: true }
                && (MatchesIconPath(cur.IconPath, stems, aliases)
                    || !string.Equals(cur.IconPath, prevIcon, StringComparison.OrdinalIgnoreCase));
        }, 650);

        WaitUntil(s => s.ProgressionUi?.SkillBar?.IsPickerOpen != true, 400);
        if (_runtime.GetSnapshot().ProgressionUi?.SkillBar?.IsPickerOpen == true)
            TapKey(EscapeVk, 35);

        if (!confirmed)
            return Fail("bind_not_confirmed", $"Clicked \"{canonical}\" tile for {targetKey}, but slot state did not confirm", sw);

        _onSkillBarChanged?.Invoke();
        var finalSlot = _runtime.GetSnapshot().ProgressionUi?.SkillBar?.Slots
            .FirstOrDefault(x => string.Equals(x.KeyName, targetKey, StringComparison.OrdinalIgnoreCase));
        var stem = SkillAliasCatalog.ExtractIconStem(finalSlot?.IconPath ?? tile.IconPath);
        _log?.Invoke($"[OPS][SKILLBAR] {targetKey} = {canonical} ({stem}) ({sw.ElapsedMilliseconds}ms)");
        return Ok("skill_bound", $"Bound {canonical} to {targetKey}", sw, new
        {
            key = targetKey,
            skill = canonical,
            iconStem = stem,
        });
    }

    public UiOpResult EquipSkillGemFromBag(int col, int row, int replaceRowIndex = -1, bool keepPanelsOpen = false)
    {
        var sw = Stopwatch.StartNew();
        var snap = _runtime.GetSnapshot();
        if (!snap.InGame)
            return Fail("not_in_game", "Not in game", sw);
        var pinv = snap.PersistentInventory;
        if (pinv is not { HasData: true })
            return Fail("no_persistent_inventory", "PersistentInventory not available", sw);

        var gem = pinv.FindBackpackItemAt(col, row);
        if (gem is null || !gem.IsCutGem || gem.IsSupportGem)
            return Fail("invalid_skill_gem", $"No cut skill gem at backpack ({col},{row})", sw);

        if (!EnsureReady($"ops.equip_skill_gem({gem.DisplayName})"))
            return Fail("input_not_ready", "Game window not focused or input blocked", sw);

        var openedInv = false;
        var openedSkills = false;
        try
        {
            if (!TryParkCursorToFreeCell(keepInventoryOpen: true))
                return Fail("cursor_occupied", "Cursor occupied and backpack full", sw);
            if (!EnsureInventoryOpen(ref openedInv, "ops.equip_gem.open_inv"))
                return Fail("inventory_open_failed", "Failed to open Inventory panel", sw);
            if (!EnsureSkillsOpen(ref openedSkills, "ops.equip_gem.open_skills"))
                return Fail("skills_open_failed", "Failed to open Skills panel", sw);

            snap = _runtime.GetSnapshot();
            if (!TryBagCellToScreenPixel(snap, gem.Col, gem.Row, gem.CellsW, gem.CellsH, out var bx, out var by))
                return Fail("bag_geometry_unavailable", "Inventory grid geometry unavailable", sw);

            var expectedAddr = gem.EntityAddress;
            var prevEquippedGemAddrs = new HashSet<nint>(
                (snap.PersistentInventory?.EquippedSkillGems ?? Array.Empty<MemoryItemSnapshot>()).Select(g => g.EntityAddress));
            var prevGemCount = prevEquippedGemAddrs.Count;
            var prevRows = snap.ProgressionUi?.SkillsPanel?.Rows.Count ?? 0;
            var equipped = false;

            if (replaceRowIndex < 0)
            {
                Click(bx, by, MouseButton.Right, 45);
                equipped = WaitUntil(s =>
                {
                    var p = s.PersistentInventory;
                    if (p is { HasData: true })
                    {
                        if (p.HasCursorItem) return false;
                        if (p.EquippedSkillGems.Count > prevGemCount
                            || p.EquippedSkillGems.Any(g => !prevEquippedGemAddrs.Contains(g.EntityAddress) && MatchesItemIdentity(g, gem)))
                            return true;
                        var atCell = p.FindBackpackItemAt(gem.Col, gem.Row);
                        if (atCell is null || atCell.EntityAddress != expectedAddr)
                            return true;
                    }
                    return (s.ProgressionUi?.SkillsPanel?.Rows.Count ?? prevRows) > prevRows;
                }, 480);
            }

            if (!equipped)
            {
                if (_runtime.GetSnapshot().PersistentInventory?.HasCursorItem == true)
                    TryParkCursorToFreeCell(gem.Col, gem.Row, keepInventoryOpen: true);

                var targetRect = ScrollSkillsPanelUntilRectVisible(sp =>
                {
                    if (sp is null) return null;
                    if (replaceRowIndex >= 0)
                        return sp.Rows.FirstOrDefault(r => r.RowIndex == replaceRowIndex)?.MainGemSocketRect;
                    if (sp.EmptySkillGemSlots.Count == 0) return null;
                    var inView = sp.EmptySkillGemSlots.FirstOrDefault(r => r.IsValid && r.AbsY >= 210f && r.AbsY <= 1240f);
                    return inView.IsValid ? inView : sp.EmptySkillGemSlots[0];
                });

                if (targetRect is not { IsValid: true } rect || rect.AbsY < 200f || rect.AbsY > 1260f)
                    return Fail("no_visible_skill_socket", "No visible target socket in Skills panel", sw);

                snap = _runtime.GetSnapshot();
                if (!TryBagCellToScreenPixel(snap, gem.Col, gem.Row, gem.CellsW, gem.CellsH, out bx, out by))
                    return Fail("bag_geometry_unavailable", "Inventory grid geometry unavailable", sw);

                Click(bx, by, MouseButton.Left, 40);
                if (!WaitUntil(s => MatchesItemIdentity(s.PersistentInventory?.CursorItem, gem), 450))
                    return Fail("pickup_failed", $"Failed to lift skill gem \"{gem.DisplayName}\"", sw);

                var ch = snap.ProgressionUi?.SkillsPanel?.CanvasHeight ?? 1600f;
                var (tx, ty) = CanvasRectToScreenPixel(snap, rect, ch);
                Click(tx, ty, MouseButton.Left, 40);

                equipped = WaitUntil(s =>
                {
                    var p = s.PersistentInventory;
                    if (p is { HasData: true })
                    {
                        if (p.EquippedSkillGems.Any(g => !prevEquippedGemAddrs.Contains(g.EntityAddress) && MatchesItemIdentity(g, gem)))
                            return true;
                        if (replaceRowIndex >= 0 && p.CursorItem is { } cur && !MatchesItemIdentity(cur, gem))
                            return true;
                        if (!p.HasCursorItem && p.FindBackpackItemAt(gem.Col, gem.Row)?.EntityAddress != expectedAddr)
                            return true;
                    }
                    return (s.ProgressionUi?.SkillsPanel?.Rows.Count ?? prevRows) > prevRows;
                }, 520);

                if (_runtime.GetSnapshot().PersistentInventory?.HasCursorItem == true)
                    TryParkCursorToFreeCell(gem.Col, gem.Row, keepInventoryOpen: true);
            }

            if (!equipped)
                return Fail("equip_gem_failed", $"Could not socket skill gem \"{gem.DisplayName}\"", sw);

            _log?.Invoke($"[OPS][GEM-EQUIP] {gem.DisplayName} ({sw.ElapsedMilliseconds}ms)");
            return Ok("skill_gem_equipped", $"Equipped skill gem \"{gem.DisplayName}\"", sw, new
            {
                displayName = gem.DisplayName,
                entityAddress = $"0x{expectedAddr:X}",
                replacedRow = replaceRowIndex,
            });
        }
        finally
        {
            if (_runtime.GetSnapshot().PersistentInventory?.HasCursorItem == true)
                TryParkCursorToFreeCell(gem.Col, gem.Row, keepInventoryOpen: true);
            if ((openedSkills || openedInv) && !keepPanelsOpen)
                ClosePanelsCleanly();
        }
    }

    public UiOpResult SocketSupportGemFromBag(int col, int row, string targetSkillOrRow, bool keepPanelsOpen = false)
    {
        var sw = Stopwatch.StartNew();
        var snap = _runtime.GetSnapshot();
        if (!snap.InGame)
            return Fail("not_in_game", "Not in game", sw);
        var pinv = snap.PersistentInventory;
        if (pinv is not { HasData: true })
            return Fail("no_persistent_inventory", "PersistentInventory not available", sw);

        var gem = pinv.FindBackpackItemAt(col, row);
        if (gem is null || !gem.IsCutGem)
            return Fail("invalid_support_gem", $"No cut support gem at backpack ({col},{row})", sw);

        if (!EnsureReady($"ops.socket_support({gem.DisplayName}->{targetSkillOrRow})"))
            return Fail("input_not_ready", "Game window not focused or input blocked", sw);

        var openedInv = false;
        var openedSkills = false;
        try
        {
            if (!TryParkCursorToFreeCell(keepInventoryOpen: true))
                return Fail("cursor_occupied", "Cursor occupied and backpack full", sw);
            if (!EnsureInventoryOpen(ref openedInv, "ops.socket_support.open_inv"))
                return Fail("inventory_open_failed", "Failed to open Inventory panel", sw);
            if (!EnsureSkillsOpen(ref openedSkills, "ops.socket_support.open_skills"))
                return Fail("skills_open_failed", "Failed to open Skills panel", sw);

            snap = _runtime.GetSnapshot();
            var sp = snap.ProgressionUi?.SkillsPanel;
            var targetRow = ResolveSkillPanelRow(sp, targetSkillOrRow);
            if (targetRow is null)
                return Fail("target_skill_row_not_found", $"Skill row \"{targetSkillOrRow}\" not found in Skills panel", sw);

            var emptySocket = targetRow.SupportSockets.FirstOrDefault(s => !s.IsOccupied && s.Rect.IsValid);
            if (emptySocket is null)
                return Fail("no_empty_support_socket", $"Skill \"{targetRow.Title}\" has no empty support socket", sw);

            int rowIdx = targetRow.RowIndex;
            int sockIdx = emptySocket.SocketIndex;
            var visSock = ScrollSkillsPanelUntilRectVisible(panel =>
                panel?.Rows.FirstOrDefault(r => r.RowIndex == rowIdx)?
                    .SupportSockets.FirstOrDefault(s => s.SocketIndex == sockIdx)?.Rect);
            if (visSock is not { IsValid: true } sockRect || sockRect.AbsY < 248f || sockRect.AbsY > 1220f)
                return Fail("support_socket_offscreen", $"Support socket on \"{targetRow.Title}\" stayed outside viewport (AbsY={visSock?.AbsY ?? -1f:F0})", sw);

            snap = _runtime.GetSnapshot();
            if (!TryBagCellToScreenPixel(snap, gem.Col, gem.Row, gem.CellsW, gem.CellsH, out var bx, out var by))
                return Fail("bag_geometry_unavailable", "Inventory grid geometry unavailable", sw);

            var expectedAddr = gem.EntityAddress;
            Click(bx, by, MouseButton.Left, 40);
            if (!WaitUntil(s => MatchesItemIdentity(s.PersistentInventory?.CursorItem, gem), 450))
                return Fail("pickup_failed", $"Failed to lift support gem \"{gem.DisplayName}\"", sw);

            var ch = snap.ProgressionUi?.SkillsPanel?.CanvasHeight ?? 1600f;
            var (tx, ty) = CanvasRectToScreenPixel(snap, sockRect, ch);
            Click(tx, ty, MouseButton.Left, 40);

            var socketed = WaitUntil(s =>
            {
                var p = s.PersistentInventory;
                if (p is { HasData: true, HasCursorItem: false } && p.FindBackpackItemAt(gem.Col, gem.Row)?.EntityAddress != expectedAddr)
                    return true;
                return s.ProgressionUi?.SkillsPanel?.Rows
                    .FirstOrDefault(r => r.RowIndex == rowIdx)?
                    .SupportSockets.FirstOrDefault(x => x.SocketIndex == sockIdx)?.IsOccupied == true;
            }, 520);

            if (!socketed)
            {
                if (_runtime.GetSnapshot().PersistentInventory?.HasCursorItem == true)
                    TryParkCursorToFreeCell(gem.Col, gem.Row, keepInventoryOpen: true);
                return Fail("support_rejected_returned",
                    $"Support gem \"{gem.DisplayName}\" incompatible with \"{targetRow.Title}\"; returned to bag", sw);
            }

            _log?.Invoke($"[OPS][SUPPORT] {gem.DisplayName} -> {targetRow.Title}[{sockIdx}] ({sw.ElapsedMilliseconds}ms)");
            return Ok("support_socketed", $"Socketed \"{gem.DisplayName}\" into \"{targetRow.Title}\"", sw, new
            {
                supportName = gem.DisplayName,
                targetSkill = targetRow.Title,
                rowIndex = rowIdx,
                socketIndex = sockIdx,
            });
        }
        finally
        {
            if (_runtime.GetSnapshot().PersistentInventory?.HasCursorItem == true)
                TryParkCursorToFreeCell(gem.Col, gem.Row, keepInventoryOpen: true);
            if ((openedSkills || openedInv) && !keepPanelsOpen)
                ClosePanelsCleanly();
        }
    }

    public UiOpResult EquipSkillGemByName(string gemQuery, int replaceRowIndex = -1, bool keepPanelsOpen = false)
    {
        var sw = Stopwatch.StartNew();
        var pinv = _runtime.GetSnapshot().PersistentInventory;
        if (pinv is not { HasData: true })
            return Fail("no_persistent_inventory", "PersistentInventory not available", sw);
        var (_, aliases, _) = SkillAliasCatalog.ResolveQuery(gemQuery);
        var match = pinv.GetBackpackGems().FirstOrDefault(g =>
            g.IsCutGem && !g.IsSupportGem
            && (MatchesAnyAlias(g.DisplayName, aliases) || MatchesAnyAlias(g.BaseId, aliases)
                || g.Metadata.Contains(gemQuery, StringComparison.OrdinalIgnoreCase)));
        if (match is null)
            return Fail("bag_skill_gem_not_found", $"No cut skill gem matching \"{gemQuery}\" in backpack", sw);
        return EquipSkillGemFromBag(match.Col, match.Row, replaceRowIndex, keepPanelsOpen);
    }

    public UiOpResult SocketSupportGemByName(string supportQuery, string targetSkillOrRow, bool keepPanelsOpen = false)
    {
        var sw = Stopwatch.StartNew();
        var pinv = _runtime.GetSnapshot().PersistentInventory;
        if (pinv is not { HasData: true })
            return Fail("no_persistent_inventory", "PersistentInventory not available", sw);
        var (_, aliases, _) = SkillAliasCatalog.ResolveQuery(supportQuery);
        var match = pinv.GetBackpackGems().FirstOrDefault(g =>
            g.IsCutGem && g.IsSupportGem
            && (MatchesAnyAlias(g.DisplayName, aliases) || MatchesAnyAlias(g.BaseId, aliases)
                || g.Metadata.Contains(supportQuery, StringComparison.OrdinalIgnoreCase)));
        if (match is null)
            return Fail("bag_support_gem_not_found", $"No cut support gem matching \"{supportQuery}\" in backpack", sw);
        return SocketSupportGemFromBag(match.Col, match.Row, targetSkillOrRow, keepPanelsOpen);
    }

    public UiOpResult EngraveGemByName(string targetGemQuery, string? uncutKind = null, bool keepInventoryOpen = false)
    {
        var sw = Stopwatch.StartNew();
        var pinv = _runtime.GetSnapshot().PersistentInventory;
        if (pinv is not { HasData: true })
            return Fail("no_persistent_inventory", "PersistentInventory not available", sw);
        var uncut = pinv.GetBackpackGems().Where(g => g.IsUncutGem).ToList();
        if (uncut.Count == 0)
            return Fail("no_uncut_gem_in_bag", "No uncut gem found in backpack", sw);

        var kind = (uncutKind ?? "").Trim();
        if (kind.Length == 0)
        {
            var entry = SkillAliasCatalog.FindByLocalizedName(targetGemQuery) ?? SkillAliasCatalog.FindBySkillId(targetGemQuery);
            if (entry is not null && string.Equals(entry.Role, "support", StringComparison.OrdinalIgnoreCase))
                kind = "Support";
        }

        MemoryItemSnapshot? picked = kind.ToLowerInvariant() switch
        {
            "support" => uncut.Where(g => g.IsUncutSupportGem).OrderByDescending(g => g.EffectiveGemLevel).FirstOrDefault(),
            "spirit" => uncut.Where(g => g.IsUncutSpiritGem).OrderByDescending(g => g.EffectiveGemLevel).FirstOrDefault(),
            "skill" => uncut.Where(g => g.IsUncutSkillGem).OrderByDescending(g => g.EffectiveGemLevel).FirstOrDefault(),
            _ => uncut.Where(g => g.IsUncutSkillGem).OrderByDescending(g => g.EffectiveGemLevel).FirstOrDefault()
                ?? uncut.OrderByDescending(g => g.EffectiveGemLevel).FirstOrDefault(),
        };
        if (picked is null)
            return Fail("matching_uncut_gem_not_found", $"No uncut {kind} gem found in backpack", sw);
        return EngraveUncutGemFromBag(picked.Col, picked.Row, targetGemQuery, keepInventoryOpen);
    }

    public UiOpResult EngraveUncutGemFromBag(int col, int row, string targetGemQuery, bool keepInventoryOpen = false)
    {
        var sw = Stopwatch.StartNew();
        var snap = _runtime.GetSnapshot();
        if (!snap.InGame)
            return Fail("not_in_game", "Not in game", sw);
        var pinv = snap.PersistentInventory;
        if (pinv is not { HasData: true })
            return Fail("no_persistent_inventory", "PersistentInventory not available", sw);

        var gem = pinv.FindBackpackItemAt(col, row);
        if (gem is null || !gem.IsUncutGem)
            return Fail("invalid_uncut_gem", $"No uncut gem at backpack ({col},{row})", sw);

        var (canonical, aliases, _) = SkillAliasCatalog.ResolveQuery(targetGemQuery);
        if (aliases.Count == 0)
            return Fail("empty_target_gem", "Target gem query is empty", sw);

        if (!EnsureReady($"ops.engrave_gem({canonical})"))
            return Fail("input_not_ready", "Game window not focused or input blocked", sw);

        var openedInv = false;
        try
        {
            if (!TryParkCursorToFreeCell(keepInventoryOpen: true))
                return Fail("cursor_occupied", "Cursor occupied and backpack full", sw);
            if (!EnsureInventoryOpen(ref openedInv, "ops.engrave.open_inv"))
                return Fail("inventory_open_failed", "Failed to open Inventory panel", sw);

            snap = _runtime.GetSnapshot();
            if (!TryBagCellToScreenPixel(snap, gem.Col, gem.Row, gem.CellsW, gem.CellsH, out var bx, out var by))
                return Fail("bag_geometry_unavailable", "Inventory grid geometry unavailable", sw);

            var expectedAddr = gem.EntityAddress;
            var prevMaxGemLvSum = (snap.PersistentInventory?.EquippedSkillGems ?? Array.Empty<MemoryItemSnapshot>())
                .Sum(g => g.GemLevel);

            Click(bx, by, MouseButton.Right, 45);
            if (!WaitUntil(s => s.ProgressionUi?.GemCutting?.IsOpen == true, 900))
                return Fail("gemcut_open_failed", $"GemCutting panel did not open for \"{gem.DisplayName}\"", sw);

            var gcSnap = _runtime.GetSnapshot();
            var gc = gcSnap.ProgressionUi?.GemCutting;
            var card = gc is not null ? MatchGemCutCard(gc.Cards, aliases) : null;

            if (card is null && gc is { IsOpen: true })
            {
                var tabRect = gc.AllGemsTabRect ?? gc.AllValidTabRect;
                if (tabRect is { IsValid: true })
                {
                    var (tx, ty) = CanvasRectToScreenPixel(gcSnap, tabRect.Value, gc.CanvasHeight);
                    Click(tx, ty, MouseButton.Left, 40);
                    WaitUntil(s =>
                    {
                        var g2 = s.ProgressionUi?.GemCutting;
                        return g2 is { IsOpen: true } && MatchGemCutCard(g2.Cards, aliases) is not null;
                    }, 350);
                    gcSnap = _runtime.GetSnapshot();
                    gc = gcSnap.ProgressionUi?.GemCutting;
                    if (gc is { IsOpen: true })
                        card = MatchGemCutCard(gc.Cards, aliases);
                }
            }

            var triedQueries = new List<string>();
            if (gc is { IsOpen: true, SearchBoxRect: { IsValid: true } searchRect }
                && (card is null || card.Rect.AbsY < 205f || card.Rect.AbsY + card.Rect.Height > 1330f))
            {
                var preferCjk = gc.Cards.Any(c => HasCjk(c.Name));
                var queries = BuildSearchQueries(card, aliases, preferCjk);
                triedQueries.AddRange(queries);
                var (qx, qy) = CanvasRectToScreenPixel(gcSnap, searchRect, gc.CanvasHeight);
                var clearRect = new Poe2Live.UiRect(searchRect.AbsX + MathF.Max(0f, searchRect.Width - 26f), searchRect.AbsY, 22f, searchRect.Height);
                var (qClearX, qClearY) = CanvasRectToScreenPixel(gcSnap, clearRect, gc.CanvasHeight);

                for (int qi = 0; qi < queries.Count; qi++)
                {
                    if (qi > 0)
                    {
                        Click(qClearX, qClearY, MouseButton.Left, 35);
                        Sleep(45);
                    }
                    Click(qx, qy, MouseButton.Left, 35);
                    Sleep(40);
                    PasteText(queries[qi]);
                    WaitUntil(s =>
                    {
                        var g2 = s.ProgressionUi?.GemCutting;
                        return g2 is { IsOpen: true } && MatchGemCutCard(g2.Cards, aliases) is not null;
                    }, 320);
                    gcSnap = _runtime.GetSnapshot();
                    gc = gcSnap.ProgressionUi?.GemCutting;
                    if (gc is not { IsOpen: true }) break;
                    card = MatchGemCutCard(gc.Cards, aliases);
                    if (card is not null) break;
                }
            }

            if (gc is not { IsOpen: true } || card is null)
            {
                var cardCount = gc?.Cards.Count ?? 0;
                var sampleCards = gc is { Cards.Count: > 0 }
                    ? string.Join(", ", gc.Cards.Take(6).Select(c => c.Name))
                    : "";
                var triedDesc = triedQueries.Count > 0 ? string.Join("/", triedQueries) : "(none)";
                var panelOpen = gc?.IsOpen == true;
                if (_runtime.GetSnapshot().ProgressionUi?.GemCutting?.IsOpen == true)
                    TapKey(EscapeVk, 35);
                return Fail("gemcut_card_not_found", $"Target gem card \"{targetGemQuery}\" not found (open={panelOpen}, tried=[{triedDesc}], cards={cardCount}, sample=[{sampleCards}])", sw);
            }

            var (cx, cy) = CanvasRectToScreenPixel(gcSnap, card.Rect, gc.CanvasHeight);
            Click(cx, cy, MouseButton.Left, 45);
            WaitUntil(s => s.ProgressionUi?.GemCutting is { IsOpen: true, EngraveButtonRect: { IsValid: true } }, 550);

            gcSnap = _runtime.GetSnapshot();
            gc = gcSnap.ProgressionUi?.GemCutting;
            if (gc is { IsOpen: true })
            {
                var btnRect = gc.EngraveButtonRect is { IsValid: true } eng
                    ? eng
                    : new Poe2Live.UiRect(card.Rect.AbsX, card.Rect.AbsY + card.Rect.Height * 0.72f, card.Rect.Width, MathF.Max(20f, card.Rect.Height * 0.26f));
                var (ex, ey) = CanvasRectToScreenPixel(gcSnap, btnRect, gc.CanvasHeight);
                Click(ex, ey, MouseButton.Left, 55);
            }

            var engraved = WaitUntil(s =>
            {
                var p = s.PersistentInventory;
                if (p is { HasData: true })
                {
                    var curBag = p.FindBackpackItemAt(gem.Col, gem.Row);
                    if (curBag is null || curBag.EntityAddress != expectedAddr || !curBag.IsUncutGem)
                        return true;
                    if (p.EquippedSkillGems.Sum(g => g.GemLevel) > prevMaxGemLvSum)
                        return true;
                }
                return false;
            }, 950);

            if (_runtime.GetSnapshot().ProgressionUi?.GemCutting?.IsOpen == true)
            {
                TapKey(EscapeVk, 35);
                WaitUntil(s => s.ProgressionUi?.GemCutting?.IsOpen != true, 350);
            }

            if (!engraved)
                return Fail("engrave_not_confirmed", $"Engrave \"{canonical}\" did not mutate uncut gem at ({gem.Col},{gem.Row})", sw);

            var afterCell = _runtime.GetSnapshot().PersistentInventory?.FindBackpackItemAt(gem.Col, gem.Row);
            _log?.Invoke($"[OPS][GEM-CUT] {canonical} ({sw.ElapsedMilliseconds}ms, cell={afterCell?.DisplayName ?? "upgraded/consumed"})");
            return Ok("gem_engraved", $"Engraved \"{canonical}\"", sw, new
            {
                targetGem = canonical,
                cardName = card.Name,
                resultItem = afterCell?.DisplayName ?? "",
                col = gem.Col,
                row = gem.Row,
            });
        }
        finally
        {
            if (openedInv && !keepInventoryOpen)
                ClosePanelsCleanly();
        }
    }

    public static bool TryBagCellToScreenPixel(
        ScriptGameSnapshot snap,
        int col,
        int row,
        int cellsW,
        int cellsH,
        out int screenX,
        out int screenY)
    {
        screenX = 0;
        screenY = 0;
        var inv = snap.InventoryUi;
        if (inv is null || inv.GridWidth < 24f || inv.GridHeight < 10f || snap.WindowWidth <= 0 || snap.WindowHeight <= 0)
            return false;
        var pinv = snap.PersistentInventory;
        int bagW = pinv is { HasData: true, BagWidth: > 0 } ? pinv.BagWidth : 12;
        int bagH = pinv is { HasData: true, BagHeight: > 0 } ? pinv.BagHeight : 5;
        float cellW = inv.GridWidth / bagW;
        float cellH = inv.GridHeight / bagH;
        float absX = inv.GridAbsX + (col + Math.Clamp(cellsW, 1, 4) * 0.5f) * cellW;
        float absY = inv.GridAbsY + (row + Math.Clamp(cellsH, 1, 4) * 0.5f) * cellH;
        double scale = snap.WindowHeight / Math.Max(1.0, inv.CanvasHeight > 100f ? inv.CanvasHeight : 1600.0);
        int winW = Math.Max(800, snap.WindowWidth);
        int winH = Math.Max(600, snap.WindowHeight);
        screenX = snap.WindowX + Math.Clamp((int)Math.Round(absX * scale), 12, winW - 12);
        screenY = snap.WindowY + Math.Clamp((int)Math.Round(absY * scale), 12, winH - 12);
        return true;
    }

    public static bool TryEquipSlotToScreenPixel(
        ScriptGameSnapshot snap,
        string slotName,
        out int screenX,
        out int screenY)
    {
        screenX = 0;
        screenY = 0;
        var inv = snap.InventoryUi;
        if (inv?.EquipmentSlots is not { Count: > 0 } slots || snap.WindowWidth <= 0 || snap.WindowHeight <= 0)
            return false;

        Poe2Live.EquipmentSlotRect rect;
        if (!slots.TryGetValue(slotName, out rect))
        {
            if ((string.Equals(slotName, "Charm", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(slotName, "Charm1", StringComparison.OrdinalIgnoreCase))
                && slots.TryGetValue("Belt", out var belt)
                && slots.TryGetValue("LifeFlask", out var life)
                && slots.TryGetValue("ManaFlask", out var mana))
            {
                var left = life.AbsX + life.Width + 6f;
                var right = mana.AbsX - 6f;
                rect = new Poe2Live.EquipmentSlotRect("Charm", left, belt.AbsY + belt.Height + 6f, MathF.Max(36f, right - left), MathF.Max(64f, life.Height * 0.72f));
            }
            else
            {
                return false;
            }
        }

        double scale = snap.WindowHeight / Math.Max(1.0, inv.CanvasHeight > 100f ? inv.CanvasHeight : 1600.0);
        int winW = Math.Max(800, snap.WindowWidth);
        int winH = Math.Max(600, snap.WindowHeight);
        screenX = snap.WindowX + Math.Clamp((int)Math.Round((rect.AbsX + rect.Width * 0.5) * scale), 12, winW - 12);
        screenY = snap.WindowY + Math.Clamp((int)Math.Round((rect.AbsY + rect.Height * 0.5) * scale), 12, winH - 12);
        return true;
    }

    private static (int X, int Y) CanvasRectToScreenPixel(ScriptGameSnapshot snap, Poe2Live.UiRect rect, float canvasHeight)
    {
        double scale = snap.WindowHeight / Math.Max(1.0, canvasHeight > 100f ? canvasHeight : 1600.0);
        int winW = Math.Max(800, snap.WindowWidth);
        int winH = Math.Max(600, snap.WindowHeight);
        int sx = snap.WindowX + Math.Clamp((int)Math.Round(rect.CenterX * scale), 12, winW - 12);
        int sy = snap.WindowY + Math.Clamp((int)Math.Round(rect.CenterY * scale), 12, winH - 12);
        return (sx, sy);
    }

    private static bool MatchesItemIdentity(MemoryItemSnapshot? candidate, MemoryItemSnapshot expected)
    {
        if (candidate is null)
            return false;
        if (candidate.EntityAddress == expected.EntityAddress)
            return true;
        return string.Equals(candidate.Metadata, expected.Metadata, StringComparison.OrdinalIgnoreCase)
            && string.Equals(candidate.DisplayName, expected.DisplayName, StringComparison.OrdinalIgnoreCase)
            && candidate.Rarity == expected.Rarity
            && candidate.ItemLevel == expected.ItemLevel
            && candidate.GemLevel == expected.GemLevel;
    }

    private static bool CanFitAt(PersistentInventorySnapshot pinv, int col, int row, int w, int h)
    {
        if (col < 0 || row < 0 || col + w > pinv.BagWidth || row + h > pinv.BagHeight)
            return false;
        if (pinv.BagOccupancy.Length < pinv.BagWidth * pinv.BagHeight)
            return false;
        for (int dc = 0; dc < w; dc++)
        {
            for (int dr = 0; dr < h; dr++)
            {
                if (pinv.BagOccupancy[(row + dr) * pinv.BagWidth + (col + dc)])
                    return false;
            }
        }
        return true;
    }

    private bool EnsureInventoryOpen(ref bool openedByUs, string caller)
    {
        var cur = _runtime.GetSnapshot().InventoryUi;
        if (cur is { IsInventoryOpen: true, GridWidth: >= 24f })
            return true;
        if (cur?.IsInventoryOpen != true)
        {
            if (!TapKey(InventoryKeyVk, 45))
                return false;
            openedByUs = true;
        }
        return WaitUntil(s => s.InventoryUi is { IsInventoryOpen: true, GridWidth: >= 24f }, 900);
    }

    private bool EnsureSkillsOpen(ref bool openedByUs, string caller)
    {
        var cur = _runtime.GetSnapshot().ProgressionUi;
        if (cur is { IsSkillsPanelOpen: true, SkillsPanel: { } sp0 }
            && (sp0.Rows.Count > 0 || sp0.EmptySkillGemSlots.Count > 0))
            return true;
        if (cur?.IsSkillsPanelOpen != true)
        {
            if (!TapKey(SkillsKeyVk, 45))
                return false;
            openedByUs = true;
        }
        return WaitUntil(s =>
            s.ProgressionUi is { IsSkillsPanelOpen: true, SkillsPanel: { } sp }
            && (sp.Rows.Count > 0 || sp.EmptySkillGemSlots.Count > 0), 900);
    }

    public void ClosePanelsCleanly()
    {
        for (int i = 0; i < 4; i++)
        {
            var s = _runtime.GetSnapshot();
            var anyOpen = s.InventoryUi?.IsInventoryOpen == true
                || s.ProgressionUi?.IsSkillsPanelOpen == true
                || s.ProgressionUi?.IsGemCutPanelOpen == true
                || s.ProgressionUi?.GemCutting?.IsOpen == true
                || s.ProgressionUi?.SkillBar?.IsPickerOpen == true;
            if (!anyOpen)
                return;
            TapKey(EscapeVk, 35);
            WaitUntil(n =>
                n.InventoryUi?.IsInventoryOpen != true
                && n.ProgressionUi?.IsSkillsPanelOpen != true
                && n.ProgressionUi?.IsGemCutPanelOpen != true
                && n.ProgressionUi?.GemCutting?.IsOpen != true
                && n.ProgressionUi?.SkillBar?.IsPickerOpen != true, 240);
        }
    }

    public Poe2Live.UiRect? ScrollSkillsPanelUntilRectVisible(Func<Poe2Live.SkillsPanelUiInfo?, Poe2Live.UiRect?> resolveRect)
    {
        for (int attempt = 0; attempt < 8; attempt++)
        {
            var snap = _runtime.GetSnapshot();
            var sp = snap.ProgressionUi?.SkillsPanel;
            if (sp is null || !sp.IsOpen)
                return null;
            var rect = resolveRect(sp);
            if (rect is not { IsValid: true })
                return null;
            if (rect.Value.AbsY >= 248f && rect.Value.AbsY <= 1220f)
                return rect.Value;
            if (!_isLiveNativeInput)
                return rect.Value;

            var ch = sp.CanvasHeight > 100f ? sp.CanvasHeight : 1600f;
            var prevY = rect.Value.AbsY;
            var scrollDown = prevY > 1220f;
            var (scx, scy) = CanvasRectToScreenPixel(snap, new Poe2Live.UiRect(340f, 650f, 120f, 120f), ch);
            // Keep MouseWheel INSIDE ExecuteDetailed so Hybrid cursor-restore never snaps the mouse back
            // over the 3D game world before scrolling (which otherwise zooms the game camera in/out!).
            _arbiter.ExecuteDetailed(InputPriority.Dialog, inp =>
            {
                inp.MouseMove(scx, scy);
                Sleep(25);
                SendInputNative.MouseWheel(scrollDown ? -240 : 240);
                Sleep(35);
                SendInputNative.MouseWheel(scrollDown ? -240 : 240);
            }, _ct, requiresMouse: true);
            var moved = WaitUntil(s =>
            {
                var next = resolveRect(s.ProgressionUi?.SkillsPanel);
                return next is { IsValid: true } n && MathF.Abs(n.AbsY - prevY) >= 4f;
            }, 220);

            if (!moved)
            {
                var track = sp.ScrollbarTrackRect is { IsValid: true } tr
                    ? tr
                    : new Poe2Live.UiRect(953f, 346f, 18f, 860f);
                var thumb = sp.ScrollbarThumbRect is { IsValid: true } th
                    ? th
                    : new Poe2Live.UiRect(track.AbsX, scrollDown ? track.AbsY + 24f : track.AbsY + track.Height - 48f, track.Width, 64f);

                float dragFromX = thumb.CenterX;
                float dragFromY = thumb.CenterY;
                float step = MathF.Max(140f, track.Height * 0.28f);
                float dragToY = scrollDown
                    ? MathF.Min(track.AbsY + track.Height - 16f, dragFromY + step)
                    : MathF.Max(track.AbsY + 16f, dragFromY - step);
                var (sbx, sby1) = CanvasRectToScreenPixel(snap, new Poe2Live.UiRect(dragFromX - 4f, dragFromY - 4f, 8f, 8f), ch);
                var (_, sby2) = CanvasRectToScreenPixel(snap, new Poe2Live.UiRect(dragFromX - 4f, dragToY - 4f, 8f, 8f), ch);
                _arbiter.ExecuteDetailed(InputPriority.Dialog, inp =>
                {
                    inp.MouseMove(sbx, sby1);
                    Sleep(35);
                    inp.MouseDown(MouseButton.Left);
                    Sleep(55);
                    inp.MouseMove(sbx, (sby1 + sby2) / 2);
                    Sleep(40);
                    inp.MouseMove(sbx, sby2);
                    Sleep(60);
                    inp.MouseUp(MouseButton.Left);
                }, _ct, requiresMouse: true);
                moved = WaitUntil(s =>
                {
                    var next = resolveRect(s.ProgressionUi?.SkillsPanel);
                    return next is { IsValid: true } n && MathF.Abs(n.AbsY - prevY) >= 4f;
                }, 200);

                if (!moved)
                {
                    var jumpY = scrollDown
                        ? MathF.Min(track.AbsY + track.Height - 24f, thumb.AbsY + thumb.Height + 90f)
                        : MathF.Max(track.AbsY + 24f, thumb.AbsY - 90f);
                    var (jx, jy) = CanvasRectToScreenPixel(snap, new Poe2Live.UiRect(track.CenterX - 4f, jumpY - 4f, 8f, 8f), ch);
                    Click(jx, jy, MouseButton.Left, 40);
                    WaitUntil(s =>
                    {
                        var next = resolveRect(s.ProgressionUi?.SkillsPanel);
                        return next is { IsValid: true } n && MathF.Abs(n.AbsY - prevY) >= 4f;
                    }, 180);
                }
            }
        }
        return resolveRect(_runtime.GetSnapshot().ProgressionUi?.SkillsPanel);
    }

    private static Poe2Live.SkillPanelRowInfo? ResolveSkillPanelRow(Poe2Live.SkillsPanelUiInfo? sp, string query)
    {
        if (sp is not { Rows.Count: > 0 })
            return null;
        if (int.TryParse((query ?? "").Trim(), out var rowIdx))
            return sp.Rows.FirstOrDefault(r => r.RowIndex == rowIdx);

        var (_, aliases, _) = SkillAliasCatalog.ResolveQuery(query ?? "");
        foreach (var row in sp.Rows)
        {
            if (MatchesAnyAlias(row.Title, aliases) || MatchesAnyAlias(row.CommandSubSkillTitle, aliases))
                return row;
        }
        return null;
    }

    private static Poe2Live.SkillPickerTileInfo? MatchPickerTile(
        IReadOnlyList<Poe2Live.SkillPickerTileInfo> tiles,
        IReadOnlyList<string> stems,
        IReadOnlyList<string> aliases)
    {
        Poe2Live.SkillPickerTileInfo? fallbackBound = null;
        for (int i = 0; i < tiles.Count; i++)
        {
            var t = tiles[i];
            if (!t.Rect.IsValid || !MatchesIconPath(t.IconPath, stems, aliases))
                continue;
            if (!t.IsAlreadyBound)
                return t;
            fallbackBound ??= t;
        }
        return fallbackBound;
    }

    private static bool MatchesIconPath(string iconPath, IReadOnlyList<string> stems, IReadOnlyList<string> aliases)
    {
        var stem = SkillAliasCatalog.ExtractIconStem(iconPath);
        if (string.IsNullOrEmpty(stem))
            return false;
        for (int i = 0; i < stems.Count; i++)
        {
            if (stem.Contains(stems[i], StringComparison.OrdinalIgnoreCase)
                || stems[i].Contains(stem, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        var byIcon = SkillAliasCatalog.FindByIconPath(iconPath);
        if (byIcon is not null && MatchesAnyAlias(byIcon.CanonicalName, aliases))
            return true;
        return false;
    }

    private static Poe2Live.GemCutCardInfo? MatchGemCutCard(IReadOnlyList<Poe2Live.GemCutCardInfo> cards, IReadOnlyList<string> aliases)
    {
        for (int i = 0; i < cards.Count; i++)
        {
            if (cards[i].Rect.IsValid && MatchesAnyAlias(cards[i].Name, aliases))
                return cards[i];
        }
        return null;
    }

    private static bool MatchesAnyAlias(string? observed, IReadOnlyList<string> aliases)
    {
        var obsNorm = SkillAliasCatalog.Normalize(observed);
        if (string.IsNullOrEmpty(obsNorm))
            return false;
        for (int i = 0; i < aliases.Count; i++)
        {
            var aNorm = SkillAliasCatalog.Normalize(aliases[i]);
            if (aNorm.Length < 2) continue;
            if (obsNorm.Equals(aNorm, StringComparison.Ordinal)
                || obsNorm.Contains(aNorm, StringComparison.Ordinal)
                || aNorm.Contains(obsNorm, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static bool HasCjk(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] is >= '\u4E00' and <= '\u9FFF')
                return true;
        }
        return false;
    }

    private static List<string> BuildSearchQueries(Poe2Live.GemCutCardInfo? card, IReadOnlyList<string> aliases, bool preferCjk)
    {
        var queries = new List<string>(5);
        if (card is not null && !string.IsNullOrWhiteSpace(card.Name))
        {
            queries.Add(card.Name.Trim());
            return queries;
        }
        var ordered = preferCjk
            ? aliases.Where(HasCjk).Concat(aliases.Where(a => !HasCjk(a)))
            : aliases.AsEnumerable();
        foreach (var a in ordered)
        {
            var t = a.Trim();
            if (t.Length > 0 && !queries.Contains(t, StringComparer.OrdinalIgnoreCase))
            {
                queries.Add(t);
                if (queries.Count >= 5) break;
            }
        }
        return queries;
    }

    private bool EnsureReady(string caller)
        => _ensureInputReady is null || _ensureInputReady(caller, true, true);

    private bool TapKey(ushort vk, int holdMs)
    {
        if (_dryRun)
        {
            _runtime.Input.Tap(vk, holdMs, _ct);
            return true;
        }
        return _arbiter.ExecuteDetailed(InputPriority.Dialog, inp => inp.Tap(vk, holdMs, _ct), _ct, requiresMouse: false).Accepted;
    }

    private void Click(int x, int y, MouseButton button, int holdMs)
    {
        if (_dryRun)
        {
            _runtime.Input.MouseMove(x, y);
            _runtime.Input.MouseClick(x, y, button, holdMs, _ct);
            return;
        }
        _arbiter.ExecuteDetailed(InputPriority.Dialog, inp =>
        {
            SendInputNative.ReleaseStuckModifiersIfNotHeldByBot();
            inp.MouseMove(x, y);
            Sleep(20);
            inp.MouseClick(x, y, button, holdMs, _ct);
        }, _ct, requiresMouse: true);
    }

    private void PasteText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        _runtime.SetClipboardText(text);
        if (_dryRun)
        {
            _runtime.Input.KeyDown(LeftControlVk);
            _runtime.Input.Tap(KeyA, 20, _ct);
            _runtime.Input.Tap(PasteKeyVk, 20, _ct);
            _runtime.Input.KeyUp(LeftControlVk);
            return;
        }
        var useNative = _isLiveNativeInput;
        if (useNative) SendInputNative.KeyDown(LeftControlVk);
        else _runtime.Input.KeyDown(LeftControlVk);
        try
        {
            Sleep(20);
            if (useNative) SendInputNative.Tap(KeyA, 20, _ct);
            else _runtime.Input.Tap(KeyA, 20, _ct);
            Sleep(25);
            if (useNative) SendInputNative.Tap(PasteKeyVk, 20, _ct);
            else _runtime.Input.Tap(PasteKeyVk, 20, _ct);
            Sleep(20);
        }
        finally
        {
            if (useNative) SendInputNative.KeyUp(LeftControlVk);
            else _runtime.Input.KeyUp(LeftControlVk);
        }
    }

    private void Sleep(int ms)
    {
        if (ms <= 0 || _dryRun) return;
        _clock.Sleep(ms, _ct);
    }

    private static UiOpResult Ok(string code, string detail, Stopwatch sw, object? data = null)
        => new(true, code, detail, (int)sw.ElapsedMilliseconds, data);

    private static UiOpResult Fail(string code, string detail, Stopwatch sw, object? data = null)
        => new(false, code, detail, (int)sw.ElapsedMilliseconds, data);
}
