namespace POE2Radar.Core.Game;

public sealed partial class Poe2Live : IGameMemoryInventoryReader
{
    private static readonly (int SlotId, string Name)[] EquippedSlotBindings =
    [
        (Poe2.InventorySlotIds.BodyArmour, "BodyArmour"),
        (Poe2.InventorySlotIds.MainHand,   "MainHand"),
        (Poe2.InventorySlotIds.OffHand,    "OffHand"),
        (Poe2.InventorySlotIds.Helm,       "Helm"),
        (Poe2.InventorySlotIds.Amulet,     "Amulet"),
        (Poe2.InventorySlotIds.Ring1,      "Ring1"),
        (Poe2.InventorySlotIds.Ring2,      "Ring2"),
        (Poe2.InventorySlotIds.Gloves,     "Gloves"),
        (Poe2.InventorySlotIds.Boots,       "Boots"),
        (Poe2.InventorySlotIds.Belt,        "Belt"),
        (Poe2.InventorySlotIds.Weapon2Main, "Weapon2Main"),
        (Poe2.InventorySlotIds.Weapon2Off,  "Weapon2Off"),
    ];

    private sealed class CachedItemDecode
    {
        public required MemoryItemSnapshot Snapshot;
        public nint DetailsPtr;
        public nint StackComp;
        public nint ChargesComp;
        public nint ModsComp;
        public int MaxCharges;
        public int ChargesPerUse;
    }

    private sealed class CachedGridState
    {
        public int Width;
        public int Height;
        public byte[] RawPtrBytes = Array.Empty<byte>();
        public bool[] Occupancy = Array.Empty<bool>();
        public int OccupiedCells;
        public List<(nint ItemEntity, int ServerSlotId, int MinX, int MinY, int CellsW, int CellsH)> Slots = new();
    }

    private readonly Dictionary<nint, Dictionary<string, int>> _detailsCompIdxCache = new();
    private readonly Dictionary<nint, string> _buffDefNameCache = new();
    private readonly Dictionary<nint, string> _actionTypeNameCache = new();
    private readonly Dictionary<nint, string> _grantedEffectIdCache = new();
    private readonly Dictionary<nint, CachedItemDecode> _itemEntityCache = new();
    private readonly Dictionary<nint, CachedGridState> _invGridCache = new();

    private nint _cachedCharPlayer;
    private nint _cachedCharStatsComp;
    private nint _cachedCharPlayerComp;
    private nint _cachedCharBuffsComp;
    private nint _cachedCharActorComp;
    private string _cachedCharName = "";
    private nint _cachedSkillsFirst;
    private nint _cachedSkillsLast;
    private IReadOnlyList<string> _cachedActiveActionSkills = Array.Empty<string>();
    private IReadOnlyList<MemoryActorSkillSnapshot> _cachedActorSkills = Array.Empty<MemoryActorSkillSnapshot>();
    private Dictionary<ushort, string> _cachedSkillNameById = new();
    private byte[] _cachedDeployedRaw = Array.Empty<byte>();
    private IReadOnlyList<MemoryDeployedObjectSnapshot> _cachedDeployedObjects = Array.Empty<MemoryDeployedObjectSnapshot>();
    private ulong _lastQuestFlagHash;
    private nint _cachedWorldScreen;
    private ulong _cachedWorldMapQuestHash;
    private DateTime _cachedWorldMapAt = DateTime.MinValue;
    private WorldMapSnapshot _cachedWorldMap = WorldMapSnapshot.Empty;

    public PersistentInventorySnapshot ReadPersistentInventory(nint areaInstance)
    {
        if (areaInstance == 0)
            return PersistentInventorySnapshot.Empty;

        var sdHolder = Ptr(areaInstance + Poe2.AreaInstance.ServerDataPtr);
        if (!IsValidMemoryPtr(sdHolder))
            return PersistentInventorySnapshot.Empty;

        var sdVecFirst = Ptr(sdHolder + Poe2.PersistentServerData.RealServerDataVec);
        if (!IsValidMemoryPtr(sdVecFirst))
            return PersistentInventorySnapshot.Empty;

        var realServerData = Ptr(sdVecFirst);
        if (!IsValidMemoryPtr(realServerData))
            return PersistentInventorySnapshot.Empty;

        var invVecHeader = new byte[16];
        if (_reader.TryReadBytes(realServerData + Poe2.PersistentServerData.PlayerInventoriesVec, invVecHeader) != 16)
            return PersistentInventorySnapshot.Empty;
        var invFirst = (nint)BitConverter.ToInt64(invVecHeader, 0);
        var invLast = (nint)BitConverter.ToInt64(invVecHeader, 8);
        if (!IsValidMemoryPtr(invFirst) || (long)invLast <= (long)invFirst)
            return PersistentInventorySnapshot.Empty;

        long invBytes = (long)invLast - (long)invFirst;
        int invCount = (int)Math.Min(invBytes / Poe2.PersistentServerData.InventoryEntryStride, 256);
        if (invCount <= 0)
            return PersistentInventorySnapshot.Empty;

        var rawEntries = new byte[invCount * Poe2.PersistentServerData.InventoryEntryStride];
        if (_reader.TryReadBytes(invFirst, rawEntries) != rawEntries.Length)
            return PersistentInventorySnapshot.Empty;

        var slotPtrById = new Dictionary<int, nint>(32);
        for (int i = 0; i < invCount; i++)
        {
            int baseOff = i * Poe2.PersistentServerData.InventoryEntryStride;
            int slotId = BitConverter.ToInt32(rawEntries, baseOff + Poe2.PersistentServerData.InventorySlotIdOffset);
            var invPtr = (nint)BitConverter.ToInt64(rawEntries, baseOff + Poe2.PersistentServerData.InventoryPtrOffset);
            if (IsValidMemoryPtr(invPtr))
                slotPtrById[slotId] = invPtr;
        }

        if (!slotPtrById.TryGetValue(Poe2.InventorySlotIds.MainBackpack, out var bagInvPtr))
            return PersistentInventorySnapshot.Empty;

        var (bagW, bagH, bagOcc, bagOccupiedCells, backpackItems) = ReadServerInventoryGrid(bagInvPtr, expectMinWidth: 1, expectMaxWidth: 24);
        if (bagW <= 0 || bagH <= 0)
            return PersistentInventorySnapshot.Empty;

        var equipped = new Dictionary<string, MemoryItemSnapshot>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < EquippedSlotBindings.Length; i++)
        {
            var (slotId, name) = EquippedSlotBindings[i];
            if (!slotPtrById.TryGetValue(slotId, out var eqInvPtr))
                continue;
            var (_, _, _, _, eqItems) = ReadServerInventoryGrid(eqInvPtr, 1, 24);
            if (eqItems.Count > 0)
                equipped[name] = eqItems[0];
        }

        IReadOnlyList<MemoryItemSnapshot> flasks = Array.Empty<MemoryItemSnapshot>();
        if (slotPtrById.TryGetValue(Poe2.InventorySlotIds.Flasks, out var flaskInvPtr))
            flasks = ReadServerInventoryGrid(flaskInvPtr, 1, 24).Items;

        MemoryItemSnapshot? cursorItem = null;
        if (slotPtrById.TryGetValue(Poe2.InventorySlotIds.Cursor, out var cursorInvPtr))
        {
            var curItems = ReadServerInventoryGrid(cursorInvPtr, 1, 24).Items;
            if (curItems.Count > 0)
                cursorItem = curItems[0];
        }

        IReadOnlyList<MemoryItemSnapshot> skillGems = Array.Empty<MemoryItemSnapshot>();
        if (slotPtrById.TryGetValue(Poe2.InventorySlotIds.SkillGems, out var gemInvPtr))
            skillGems = ReadServerInventoryGrid(gemInvPtr, 1, 32).Items;

        if (_itemEntityCache.Count > 1024)
            _itemEntityCache.Clear();

        return new PersistentInventorySnapshot(
            HasData: true,
            BagWidth: bagW,
            BagHeight: bagH,
            OccupiedBagCells: bagOccupiedCells,
            TotalBagCells: bagW * bagH,
            BagOccupancy: bagOcc,
            BackpackItems: backpackItems,
            EquippedItems: equipped,
            FlaskItems: flasks,
            CursorItem: cursorItem,
            EquippedSkillGems: skillGems);
    }

    private (int Width, int Height, bool[] Occupancy, int OccupiedCells, List<MemoryItemSnapshot> Items) ReadServerInventoryGrid(
        nint invPtr,
        int expectMinWidth,
        int expectMaxWidth)
    {
        Span<byte> hdr = stackalloc byte[0x30];
        if (_reader.TryReadBytes(invPtr + Poe2.ServerInventory.TotalBoxesX, hdr) != hdr.Length)
            return (0, 0, Array.Empty<bool>(), 0, new List<MemoryItemSnapshot>());

        int w = BitConverter.ToInt32(hdr.Slice(0, 4));
        int h = BitConverter.ToInt32(hdr.Slice(4, 4));
        if (w < expectMinWidth || w > expectMaxWidth || h < 1 || h > 24)
            return (0, 0, Array.Empty<bool>(), 0, new List<MemoryItemSnapshot>());

        int totalCells = w * h;
        var gridFirst = (nint)BitConverter.ToInt64(hdr.Slice(Poe2.ServerInventory.GridCellsVec - Poe2.ServerInventory.TotalBoxesX, 8));
        var gridLast = (nint)BitConverter.ToInt64(hdr.Slice(Poe2.ServerInventory.GridCellsVec - Poe2.ServerInventory.TotalBoxesX + 8, 8));
        if (!IsValidMemoryPtr(gridFirst) || (long)gridLast <= (long)gridFirst)
            return (w, h, new bool[totalCells], 0, new List<MemoryItemSnapshot>());

        int gridCount = (int)Math.Min(((long)gridLast - (long)gridFirst) / 8, totalCells);
        var rawPtrs = new byte[gridCount * 8];
        if (_reader.TryReadBytes(gridFirst, rawPtrs) != rawPtrs.Length)
            return (w, h, new bool[totalCells], 0, new List<MemoryItemSnapshot>());

        if (!_invGridCache.TryGetValue(invPtr, out var cached))
        {
            cached = new CachedGridState();
            _invGridCache[invPtr] = cached;
        }

        bool unchanged = cached.Width == w
            && cached.Height == h
            && cached.RawPtrBytes.Length == rawPtrs.Length
            && rawPtrs.AsSpan().SequenceEqual(cached.RawPtrBytes);

        if (!unchanged)
        {
            var occupancy = new bool[totalCells];
            var seenSlots = new HashSet<nint>();
            var slots = new List<(nint ItemEntity, int ServerSlotId, int MinX, int MinY, int CellsW, int CellsH)>();
            int occupiedCells = 0;
            Span<byte> slotBuf = stackalloc byte[0x1C];

            for (int idx = 0; idx < gridCount; idx++)
            {
                var slotPtr = (nint)BitConverter.ToInt64(rawPtrs, idx * 8);
                if (!IsValidMemoryPtr(slotPtr))
                    continue;
                occupancy[idx] = true;
                occupiedCells++;
                if (!seenSlots.Add(slotPtr))
                    continue;

                if (_reader.TryReadBytes(slotPtr, slotBuf) != slotBuf.Length)
                    continue;
                var itemEntity = (nint)BitConverter.ToInt64(slotBuf.Slice(Poe2.ServerInventorySlot.ItemEntityPtr, 8));
                if (!IsValidMemoryPtr(itemEntity))
                    continue;

                int minX = BitConverter.ToInt32(slotBuf.Slice(Poe2.ServerInventorySlot.MinX, 4));
                int minY = BitConverter.ToInt32(slotBuf.Slice(Poe2.ServerInventorySlot.MinY, 4));
                int maxX = BitConverter.ToInt32(slotBuf.Slice(Poe2.ServerInventorySlot.MaxX, 4));
                int maxY = BitConverter.ToInt32(slotBuf.Slice(Poe2.ServerInventorySlot.MaxY, 4));
                int serverSlotId = BitConverter.ToInt32(slotBuf.Slice(Poe2.ServerInventorySlot.ServerSlotId, 4));
                int cellsW = Math.Clamp(maxX - minX, 1, w);
                int cellsH = Math.Clamp(maxY - minY, 1, h);
                slots.Add((itemEntity, serverSlotId, minX, minY, cellsW, cellsH));
            }

            cached.Width = w;
            cached.Height = h;
            cached.RawPtrBytes = rawPtrs;
            cached.Occupancy = occupancy;
            cached.OccupiedCells = occupiedCells;
            cached.Slots = slots;
        }

        var items = new List<MemoryItemSnapshot>(cached.Slots.Count);
        for (int i = 0; i < cached.Slots.Count; i++)
        {
            var s = cached.Slots[i];
            var decoded = ReadItemEntityCached(s.ItemEntity, s.ServerSlotId, s.MinX, s.MinY, s.CellsW, s.CellsH);
            if (decoded is not null)
                items.Add(decoded);
        }

        return (cached.Width, cached.Height, cached.Occupancy, cached.OccupiedCells, items);
    }

    private MemoryItemSnapshot? ReadItemEntityCached(
        nint itemEntity,
        int serverSlotId,
        int col,
        int row,
        int cellsW,
        int cellsH)
    {
        if (_itemEntityCache.TryGetValue(itemEntity, out var cached))
        {
            var snap = cached.Snapshot;
            var curDetails = Ptr(itemEntity + Poe2.Entity.EntityDetailsPtr);
            if (curDetails != cached.DetailsPtr)
            {
                _itemEntityCache.Remove(itemEntity);
            }
            else if (cached.ModsComp != 0 && !snap.IsIdentified
                && _reader.TryReadStruct<byte>(cached.ModsComp + Poe2.ModsComponent.IsIdentified, out var nowId)
                && nowId != 0)
            {
                _itemEntityCache.Remove(itemEntity);
            }
            else
            {
                int stackSize = snap.StackSize;
                if (cached.StackComp != 0
                    && _reader.TryReadStruct<int>(cached.StackComp + Poe2.StackComponent.StackSize, out var stk)
                    && stk is > 0 and < 1_000_000)
                {
                    stackSize = stk;
                }

                int curCharges = snap.CurrentCharges;
                if (cached.ChargesComp != 0
                    && _reader.TryReadStruct<int>(cached.ChargesComp + Poe2.ChargesComponent.CurrentCharges, out var chg)
                    && chg is >= 0 and <= 1000)
                {
                    curCharges = chg;
                }

                if (snap.ServerSlotId != serverSlotId || snap.Col != col || snap.Row != row
                    || (cellsW > 0 && snap.CellsW != cellsW) || (cellsH > 0 && snap.CellsH != cellsH)
                    || snap.StackSize != stackSize || snap.CurrentCharges != curCharges)
                {
                    snap = snap with
                    {
                        ServerSlotId = serverSlotId,
                        Col = col,
                        Row = row,
                        CellsW = cellsW > 0 ? cellsW : snap.CellsW,
                        CellsH = cellsH > 0 ? cellsH : snap.CellsH,
                        StackSize = stackSize,
                        CurrentCharges = curCharges,
                    };
                    cached.Snapshot = snap;
                }
                return snap;
            }
        }

        var fresh = ReadItemEntityInternal(itemEntity, serverSlotId, col, row, cellsW, cellsH,
            out var detailsPtr, out var stackComp, out var chargesComp, out var modsComp, out var maxChg, out var perUse);
        if (fresh is not null)
        {
            _itemEntityCache[itemEntity] = new CachedItemDecode
            {
                Snapshot = fresh,
                DetailsPtr = detailsPtr,
                StackComp = stackComp,
                ChargesComp = chargesComp,
                ModsComp = modsComp,
                MaxCharges = maxChg,
                ChargesPerUse = perUse,
            };
        }
        return fresh;
    }

    public MemoryItemSnapshot? ReadItemEntity(
        nint itemEntity,
        int serverSlotId = 0,
        int col = 0,
        int row = 0,
        int cellsW = 0,
        int cellsH = 0)
        => ReadItemEntityInternal(itemEntity, serverSlotId, col, row, cellsW, cellsH, out _, out _, out _, out _, out _, out _);

    private MemoryItemSnapshot? ReadItemEntityInternal(
        nint itemEntity,
        int serverSlotId,
        int col,
        int row,
        int cellsW,
        int cellsH,
        out nint detailsPtrOut,
        out nint stackCompOut,
        out nint chargesCompOut,
        out nint modsCompOut,
        out int maxChargesOut,
        out int chargesPerUseOut)
    {
        detailsPtrOut = 0;
        stackCompOut = 0;
        chargesCompOut = 0;
        modsCompOut = 0;
        maxChargesOut = 0;
        chargesPerUseOut = 0;

        if (!IsValidMemoryPtr(itemEntity))
            return null;

        var details = Ptr(itemEntity + Poe2.Entity.EntityDetailsPtr);
        if (!IsValidMemoryPtr(details))
            return null;
        detailsPtrOut = details;

        var metadata = ReadStdWStringMemory(details + Poe2.EntityDetails.Name);
        if (string.IsNullOrEmpty(metadata) || !metadata.StartsWith("Metadata/", StringComparison.Ordinal))
            return null;

        var comps = ReadItemComponentMap(itemEntity, details);
        var displayName = "";
        var baseId = "";
        int baseW = 1, baseH = 1;

        if (comps.TryGetValue("Base", out var baseComp) && IsValidMemoryPtr(baseComp))
        {
            var internalStruct = Ptr(baseComp + Poe2.BaseComponent.InternalStructPtr);
            if (IsValidMemoryPtr(internalStruct))
            {
                if (_reader.TryReadStruct<byte>(internalStruct + Poe2.BaseComponent.InternalCellWidth, out var cw) && cw is >= 1 and <= 4)
                    baseW = cw;
                if (_reader.TryReadStruct<byte>(internalStruct + Poe2.BaseComponent.InternalCellHeight, out var ch) && ch is >= 1 and <= 4)
                    baseH = ch;
                displayName = ReadStdWStringMemory(internalStruct + Poe2.BaseComponent.InternalDisplayName);
            }

            var visualRow = Ptr(baseComp + Poe2.BaseComponent.VisualIdentityPtr);
            if (IsValidMemoryPtr(visualRow))
            {
                var idStrPtr = Ptr(visualRow);
                if (IsValidMemoryPtr(idStrPtr))
                    baseId = ReadPrintableUtf16(idStrPtr, 64);
            }
        }

        int stackSize = 1;
        if (comps.TryGetValue("Stack", out var stackComp) && IsValidMemoryPtr(stackComp))
        {
            stackCompOut = stackComp;
            if (_reader.TryReadStruct<int>(stackComp + Poe2.StackComponent.StackSize, out var stk) && stk > 0 && stk < 1_000_000)
                stackSize = stk;
        }

        int currentCharges = 0;
        int maxCharges = 0;
        int chargesPerUse = 0;
        if (comps.TryGetValue("Charges", out var chargesComp) && IsValidMemoryPtr(chargesComp))
        {
            chargesCompOut = chargesComp;
            Span<byte> cbuf = stackalloc byte[0x20];
            if (_reader.TryReadBytes(chargesComp, cbuf) == cbuf.Length)
            {
                int cur = BitConverter.ToInt32(cbuf.Slice(Poe2.ChargesComponent.CurrentCharges, 4));
                if (cur is >= 0 and <= 1000)
                    currentCharges = cur;
                var cInner = (nint)BitConverter.ToInt64(cbuf.Slice(Poe2.ChargesComponent.InternalStructPtr, 8));
                if (IsValidMemoryPtr(cInner))
                {
                    Span<byte> ibuf = stackalloc byte[0x20];
                    if (_reader.TryReadBytes(cInner, ibuf) == ibuf.Length)
                    {
                        int mc = BitConverter.ToInt32(ibuf.Slice(Poe2.ChargesComponent.InternalMaxCharges, 4));
                        int pu = BitConverter.ToInt32(ibuf.Slice(Poe2.ChargesComponent.InternalChargesPerUse, 4));
                        if (mc is > 0 and <= 1000) maxCharges = mc;
                        if (pu is > 0 and <= 500) chargesPerUse = pu;
                    }
                }
            }
            maxChargesOut = maxCharges;
            chargesPerUseOut = chargesPerUse;
        }

        var rarity = MemoryItemRarity.Normal;
        var isIdentified = true;
        int itemLevel = 0;
        int requiredLevel = 0;
        IReadOnlyList<MemoryItemMod> implicitMods = Array.Empty<MemoryItemMod>();
        IReadOnlyList<MemoryItemMod> explicitMods = Array.Empty<MemoryItemMod>();
        var flags = MemoryItemFlags.None;

        if (comps.TryGetValue("Mods", out var modsComp) && IsValidMemoryPtr(modsComp))
        {
            modsCompOut = modsComp;
            flags |= MemoryItemFlags.HasMods;
            if (_reader.TryReadStruct<byte>(modsComp + Poe2.ModsComponent.IsIdentified, out var idByte))
                isIdentified = idByte != 0;
            if (_reader.TryReadStruct<int>(modsComp + Poe2.ModsComponent.Rarity, out var rInt) && rInt is >= 0 and <= 3)
                rarity = (MemoryItemRarity)rInt;
            if (_reader.TryReadStruct<int>(modsComp + Poe2.ModsComponent.ItemLevel, out var ilvl) && ilvl is >= 0 and <= 200)
                itemLevel = ilvl;
            if (_reader.TryReadStruct<int>(modsComp + Poe2.ModsComponent.RequiredLevel, out var reqLvl) && reqLvl is >= 0 and <= 200)
                requiredLevel = reqLvl;

            implicitMods = ReadModsVector(modsComp + Poe2.ModsComponent.ImplicitModsVec);
            explicitMods = ReadModsVector(modsComp + Poe2.ModsComponent.ExplicitModsVec);
        }

        int gemLevel = 0;
        if (comps.TryGetValue("SkillGem", out var gemComp) && IsValidMemoryPtr(gemComp))
        {
            flags |= MemoryItemFlags.SkillGem;
            if (_reader.TryReadStruct<int>(gemComp + Poe2.SkillGemComponent.Level, out var gl) && gl is >= 0 and <= 40)
                gemLevel = gl;
        }

        if (comps.ContainsKey("Quest")) flags |= MemoryItemFlags.Quest;
        if (comps.ContainsKey("Usable")) flags |= MemoryItemFlags.Usable;
        if (comps.ContainsKey("Flask")) flags |= MemoryItemFlags.Flask;
        if (comps.ContainsKey("Armour")) flags |= MemoryItemFlags.Armour;
        if (comps.ContainsKey("Weapon")) flags |= MemoryItemFlags.Weapon;
        if (metadata.Contains("/Currency/", StringComparison.OrdinalIgnoreCase)) flags |= MemoryItemFlags.Currency;
        if (metadata.Contains("/Rings/", StringComparison.OrdinalIgnoreCase)
            || metadata.Contains("/Amulets/", StringComparison.OrdinalIgnoreCase)
            || metadata.Contains("/Belts/", StringComparison.OrdinalIgnoreCase))
        {
            flags |= MemoryItemFlags.Jewellery;
        }

        return new MemoryItemSnapshot(
            EntityAddress: itemEntity,
            ServerSlotId: serverSlotId,
            Col: col,
            Row: row,
            CellsW: cellsW > 0 ? cellsW : baseW,
            CellsH: cellsH > 0 ? cellsH : baseH,
            Metadata: metadata,
            DisplayName: displayName,
            BaseId: baseId,
            StackSize: stackSize,
            Rarity: rarity,
            IsIdentified: isIdentified,
            ItemLevel: itemLevel,
            RequiredLevel: requiredLevel,
            GemLevel: gemLevel,
            Flags: flags,
            ImplicitMods: implicitMods,
            ExplicitMods: explicitMods,
            CurrentCharges: currentCharges,
            MaxCharges: maxCharges,
            ChargesPerUse: chargesPerUse);
    }

    private IReadOnlyList<MemoryItemMod> ReadModsVector(nint vecAddr)
    {
        Span<byte> hdr = stackalloc byte[16];
        if (_reader.TryReadBytes(vecAddr, hdr) != 16)
            return Array.Empty<MemoryItemMod>();
        var first = (nint)BitConverter.ToInt64(hdr.Slice(0, 8));
        var last = (nint)BitConverter.ToInt64(hdr.Slice(8, 8));
        if (!IsValidMemoryPtr(first) || (long)last <= (long)first)
            return Array.Empty<MemoryItemMod>();

        long count = ((long)last - (long)first) / Poe2.ModsComponent.ModEntryStride;
        if (count <= 0 || count > 24)
            return Array.Empty<MemoryItemMod>();

        var rawMods = new byte[(int)count * Poe2.ModsComponent.ModEntryStride];
        if (_reader.TryReadBytes(first, rawMods) != rawMods.Length)
            return Array.Empty<MemoryItemMod>();

        var result = new List<MemoryItemMod>((int)count);
        Span<byte> vbufAll = stackalloc byte[32];
        for (int i = 0; i < count; i++)
        {
            int entryOff = i * Poe2.ModsComponent.ModEntryStride;
            var datRow = (nint)BitConverter.ToInt64(rawMods, entryOff + Poe2.ModsComponent.ModDatRowPtr);
            if (!IsValidMemoryPtr(datRow))
                continue;
            var modIdPtr = Ptr(datRow);
            if (!IsValidMemoryPtr(modIdPtr))
                continue;
            var modId = ReadPrintableUtf16(modIdPtr, 96);
            if (string.IsNullOrEmpty(modId))
                continue;

            var valFirst = (nint)BitConverter.ToInt64(rawMods, entryOff + Poe2.ModsComponent.ModValuesVec);
            var valLast = (nint)BitConverter.ToInt64(rawMods, entryOff + Poe2.ModsComponent.ModValuesVec + 8);
            var vals = new List<int>(2);
            if (IsValidMemoryPtr(valFirst) && (long)valLast > (long)valFirst)
            {
                int vc = (int)Math.Min(((long)valLast - (long)valFirst) / 4, 8);
                var vbuf = vbufAll[..(vc * 4)];
                if (_reader.TryReadBytes(valFirst, vbuf) == vbuf.Length)
                {
                    for (int v = 0; v < vc; v++)
                        vals.Add(BitConverter.ToInt32(vbuf.Slice(v * 4, 4)));
                }
            }

            result.Add(new MemoryItemMod(modId, vals));
        }

        return result;
    }

    internal Dictionary<string, int> GetOrReadComponentIndexMap(nint details)
    {
        if (_detailsCompIdxCache.TryGetValue(details, out var cached))
            return cached;

        var idxMap = new Dictionary<string, int>(StringComparer.Ordinal);
        var lookup = Ptr(details + Poe2.EntityDetails.ComponentLookUpPtr);
        if (IsValidMemoryPtr(lookup)
            && _reader.TryReadStruct<StdVector>(lookup + Poe2.ComponentLookUp.NameAndIndexBucket, out var bucket))
        {
            long entries = ((long)bucket.Last - (long)bucket.First) / Poe2.ComponentLookUp.EntryStride;
            if (IsValidMemoryPtr(bucket.First) && entries > 0 && entries <= 256)
            {
                var raw = new byte[(int)entries * Poe2.ComponentLookUp.EntryStride];
                if (_reader.TryReadBytes(bucket.First, raw) == raw.Length)
                {
                    for (int i = 0; i < entries; i++)
                    {
                        int off = i * Poe2.ComponentLookUp.EntryStride;
                        var namePtr = (nint)BitConverter.ToInt64(raw, off);
                        if (!IsValidMemoryPtr(namePtr))
                            continue;
                        int idx = BitConverter.ToInt32(raw, off + 8);
                        if (idx is < 0 or > 256)
                            continue;
                        var name = _reader.ReadStringUtf8(namePtr, 48);
                        if (!string.IsNullOrWhiteSpace(name))
                            idxMap[name] = idx;
                    }
                }
            }
        }

        if (_detailsCompIdxCache.Count > 2048)
            _detailsCompIdxCache.Clear();
        _detailsCompIdxCache[details] = idxMap;
        return idxMap;
    }

    private Dictionary<string, nint> ReadItemComponentMap(nint entity, nint details)
    {
        var result = new Dictionary<string, nint>(StringComparer.Ordinal);
        if (!_reader.TryReadStruct<StdVector>(entity + Poe2.Entity.ComponentList, out var compVec))
            return result;
        long compCount = ((long)compVec.Last - (long)compVec.First) / 8;
        if (!IsValidMemoryPtr(compVec.First) || compCount <= 0 || compCount > 256)
            return result;

        var idxMap = GetOrReadComponentIndexMap(details);
        if (idxMap.Count == 0)
            return result;

        var rawPtrs = new byte[(int)compCount * 8];
        if (_reader.TryReadBytes(compVec.First, rawPtrs) != rawPtrs.Length)
            return result;

        foreach (var (name, idx) in idxMap)
        {
            if (idx >= 0 && idx < compCount)
                result[name] = (nint)BitConverter.ToInt64(rawPtrs, idx * 8);
        }

        return result;
    }

    private string ReadStdWStringMemory(nint addr)
    {
        if (!IsValidMemoryPtr(addr))
            return "";
        Span<byte> hdr = stackalloc byte[0x20];
        if (_reader.TryReadBytes(addr, hdr) != hdr.Length)
            return "";
        long len = BitConverter.ToInt64(hdr.Slice(0x10, 8));
        long cap = BitConverter.ToInt64(hdr.Slice(0x18, 8));
        if (len <= 0 || len > 256 || cap < len || cap > 2048)
            return "";
        if (cap < 8)
            return System.Text.Encoding.Unicode.GetString(hdr.Slice(0, (int)len * 2));
        var strPtr = (nint)BitConverter.ToInt64(hdr.Slice(0, 8));
        if (!IsValidMemoryPtr(strPtr))
            return "";
        var s = _reader.ReadStringUtf16(strPtr, (int)len);
        return s.Length > (int)len ? s[..(int)len] : s;
    }

    private string ReadPrintableUtf16(nint addr, int maxChars)
    {
        var s = _reader.ReadStringUtf16(addr, maxChars);
        if (s.Length == 0)
            return "";
        for (int i = 0; i < s.Length; i++)
        {
            var ch = s[i];
            if (ch < 0x20 || (ch > 0x7E && ch < 0x4E00))
                return "";
        }
        return s;
    }

    private static bool IsValidMemoryPtr(nint p)
    {
        var u = (ulong)p;
        return u >= 0x10000 && u <= 0x7FFFFFFFFFFF;
    }

    public CharacterMemorySnapshot ReadCharacterMemory(nint localPlayer)
    {
        if (!IsValidMemoryPtr(localPlayer))
            return CharacterMemorySnapshot.Empty;

        if (localPlayer != _cachedCharPlayer)
        {
            var details = Ptr(localPlayer + Poe2.Entity.EntityDetailsPtr);
            if (!IsValidMemoryPtr(details))
                return CharacterMemorySnapshot.Empty;

            var comps = ReadItemComponentMap(localPlayer, details);
            if (comps.Count == 0)
                return CharacterMemorySnapshot.Empty;

            _cachedCharPlayer = localPlayer;
            _cachedCharStatsComp = comps.GetValueOrDefault("Stats");
            _cachedCharPlayerComp = comps.GetValueOrDefault("Player");
            _cachedCharBuffsComp = comps.GetValueOrDefault("Buffs");
            _cachedCharActorComp = comps.GetValueOrDefault("Actor");
            _cachedCharName = IsValidMemoryPtr(_cachedCharPlayerComp)
                ? ReadStdWStringMemory(_cachedCharPlayerComp + Poe2.PlayerComponent.Name)
                : "";
            _cachedSkillsFirst = 0;
            _cachedSkillsLast = 0;
            _cachedActiveActionSkills = Array.Empty<string>();
            _cachedActorSkills = Array.Empty<MemoryActorSkillSnapshot>();
            _cachedSkillNameById = new Dictionary<ushort, string>();
            _cachedDeployedRaw = Array.Empty<byte>();
            _cachedDeployedObjects = Array.Empty<MemoryDeployedObjectSnapshot>();
        }

        var rawStats = new Dictionary<int, int>();
        if (IsValidMemoryPtr(_cachedCharStatsComp))
        {
            var inner = Ptr(_cachedCharStatsComp + Poe2.StatsComponent.InnerStatsPtr);
            if (IsValidMemoryPtr(inner))
            {
                Span<byte> vecHdr = stackalloc byte[16];
                if (_reader.TryReadBytes(inner + Poe2.StatsComponent.StatsVectorOffset, vecHdr) == 16)
                {
                    var first = (nint)BitConverter.ToInt64(vecHdr.Slice(0, 8));
                    var last = (nint)BitConverter.ToInt64(vecHdr.Slice(8, 8));
                    if (IsValidMemoryPtr(first) && (long)last > (long)first)
                    {
                        int count = (int)Math.Min(((long)last - (long)first) / Poe2.StatsComponent.EntryStride, 1024);
                        var raw = new byte[count * Poe2.StatsComponent.EntryStride];
                        if (count > 0 && _reader.TryReadBytes(first, raw) == raw.Length)
                        {
                            for (int i = 0; i < count; i++)
                            {
                                int k = BitConverter.ToInt32(raw, i * 8);
                                int v = BitConverter.ToInt32(raw, i * 8 + 4);
                                rawStats[k] = v;
                            }
                        }
                    }
                }
            }
        }

        string name = _cachedCharName;
        int level = 0;
        long experience = 0;
        byte[] questFlags = Array.Empty<byte>();
        byte[] waypoints = Array.Empty<byte>();
        if (IsValidMemoryPtr(_cachedCharPlayerComp))
        {
            Span<byte> pHdr = stackalloc byte[0x9C];
            if (_reader.TryReadBytes(_cachedCharPlayerComp + Poe2.PlayerComponent.Experience, pHdr) == pHdr.Length)
            {
                experience = BitConverter.ToUInt32(pHdr.Slice(0, 4));
                level = pHdr[Poe2.PlayerComponent.Level - Poe2.PlayerComponent.Experience];
                int qOff = Poe2.PlayerComponent.QuestFlagsVec - Poe2.PlayerComponent.Experience;
                int wOff = Poe2.PlayerComponent.UnlockedWaypointsVec - Poe2.PlayerComponent.Experience;
                questFlags = ReadByteVectorFromSpan(
                    (nint)BitConverter.ToInt64(pHdr.Slice(qOff, 8)),
                    (nint)BitConverter.ToInt64(pHdr.Slice(qOff + 8, 8)),
                    maxBytes: 4096);
                waypoints = ReadByteVectorFromSpan(
                    (nint)BitConverter.ToInt64(pHdr.Slice(wOff, 8)),
                    (nint)BitConverter.ToInt64(pHdr.Slice(wOff + 8, 8)),
                    maxBytes: 512);
                _lastQuestFlagHash = ComputeFnv1a(questFlags);
            }
        }

        var buffs = IsValidMemoryPtr(_cachedCharBuffsComp)
            ? ReadBuffsFromComponent(_cachedCharBuffsComp)
            : Array.Empty<MemoryBuffSnapshot>();

        int deployedCount = 0;
        IReadOnlyList<string> activeSkills = _cachedActiveActionSkills;
        IReadOnlyList<MemoryActorSkillSnapshot> actorSkills = _cachedActorSkills;
        IReadOnlyList<MemoryDeployedObjectSnapshot> deployedObjects = _cachedDeployedObjects;
        if (IsValidMemoryPtr(_cachedCharActorComp))
        {
            bool skillsChanged = false;
            Span<byte> skHdr = stackalloc byte[16];
            if (_reader.TryReadBytes(_cachedCharActorComp + Poe2.ActorComponent.ActorSkillsVec, skHdr) == 16)
            {
                var sf = (nint)BitConverter.ToInt64(skHdr.Slice(0, 8));
                var sl = (nint)BitConverter.ToInt64(skHdr.Slice(8, 8));
                if (sf != _cachedSkillsFirst || sl != _cachedSkillsLast)
                {
                    _cachedSkillsFirst = sf;
                    _cachedSkillsLast = sl;
                    (_cachedActorSkills, _cachedActiveActionSkills, _cachedSkillNameById) = ReadActorSkills(sf, sl);
                    skillsChanged = true;
                }
                activeSkills = _cachedActiveActionSkills;
                actorSkills = _cachedActorSkills;
            }

            Span<byte> depHdr = stackalloc byte[16];
            if (_reader.TryReadBytes(_cachedCharActorComp + Poe2.ActorComponent.DeployedObjectsVec, depHdr) == 16)
            {
                var df = (nint)BitConverter.ToInt64(depHdr.Slice(0, 8));
                var dl = (nint)BitConverter.ToInt64(depHdr.Slice(8, 8));
                if (IsValidMemoryPtr(df) && (long)dl > (long)df)
                {
                    deployedCount = (int)Math.Min(((long)dl - (long)df) / Poe2.ActorComponent.DeployedObjectStride, 256);
                    if (deployedCount > 0)
                    {
                        var depRaw = new byte[deployedCount * Poe2.ActorComponent.DeployedObjectStride];
                        if (_reader.TryReadBytes(df, depRaw) == depRaw.Length)
                        {
                            if (skillsChanged || _cachedDeployedRaw.Length != depRaw.Length || !depRaw.AsSpan().SequenceEqual(_cachedDeployedRaw))
                            {
                                _cachedDeployedRaw = depRaw;
                                _cachedDeployedObjects = DecodeDeployedObjects(depRaw, deployedCount, _cachedSkillNameById);
                            }
                            deployedObjects = _cachedDeployedObjects;
                        }
                    }
                }
                else if (_cachedDeployedObjects.Count > 0)
                {
                    _cachedDeployedRaw = Array.Empty<byte>();
                    _cachedDeployedObjects = Array.Empty<MemoryDeployedObjectSnapshot>();
                    deployedObjects = _cachedDeployedObjects;
                }
            }
        }

        if (level == 0 && rawStats.TryGetValue(Poe2.KnownStatIds.CharacterLevel, out var statLv))
            level = statLv;

        int Stat(int id) => rawStats.TryGetValue(id, out var v) ? v : 0;

        return new CharacterMemorySnapshot(
            HasData: rawStats.Count > 0 || !string.IsNullOrEmpty(name),
            Name: name,
            Level: level,
            Strength: Stat(Poe2.KnownStatIds.Strength),
            Dexterity: Stat(Poe2.KnownStatIds.Dexterity),
            Intelligence: Stat(Poe2.KnownStatIds.Intelligence),
            MaxLife: Stat(Poe2.KnownStatIds.MaxLife),
            MaxMana: Stat(Poe2.KnownStatIds.MaxMana),
            MaxEnergyShield: Stat(Poe2.KnownStatIds.MaxEnergyShield),
            MaxSpirit: Stat(Poe2.KnownStatIds.MaxSpirit),
            FireResistance: Stat(Poe2.KnownStatIds.FireResistance),
            ColdResistance: Stat(Poe2.KnownStatIds.ColdResistance),
            LightningResistance: Stat(Poe2.KnownStatIds.LightningResistance),
            ChaosResistance: Stat(Poe2.KnownStatIds.ChaosResistance),
            ArmourRating: Stat(Poe2.KnownStatIds.ArmourRating),
            EstimatedPhysReductionPct: Stat(Poe2.KnownStatIds.EstimatedPhysDamageReductionPct),
            EvasionPct: Stat(Poe2.KnownStatIds.EvasionChancePct),
            BlockChancePct: Stat(Poe2.KnownStatIds.BlockChancePct),
            ActiveBuffs: buffs,
            QuestFlagBitset: questFlags,
            WaypointBitset: waypoints,
            RawStats: rawStats,
            DeployedObjectCount: deployedCount,
            ActiveActionSkills: activeSkills,
            ActorSkills: actorSkills,
            DeployedObjects: deployedObjects,
            Experience: experience);
    }

    private (IReadOnlyList<MemoryActorSkillSnapshot> Skills, IReadOnlyList<string> ActionNames, Dictionary<ushort, string> NameById) ReadActorSkills(nint first, nint last)
    {
        if (!IsValidMemoryPtr(first) || (long)last <= (long)first)
            return (Array.Empty<MemoryActorSkillSnapshot>(), Array.Empty<string>(), new Dictionary<ushort, string>());
        int count = (int)Math.Min(((long)last - (long)first) / Poe2.ActorComponent.ActorSkillStride, 128);
        if (count <= 0)
            return (Array.Empty<MemoryActorSkillSnapshot>(), Array.Empty<string>(), new Dictionary<ushort, string>());

        var raw = new byte[count * Poe2.ActorComponent.ActorSkillStride];
        if (_reader.TryReadBytes(first, raw) != raw.Length)
            return (Array.Empty<MemoryActorSkillSnapshot>(), Array.Empty<string>(), new Dictionary<ushort, string>());

        var skills = new List<MemoryActorSkillSnapshot>(32);
        var byKey = new Dictionary<(ushort SkillId, string GeId), int>();
        var actionNames = new List<string>(16);
        var seenActions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var nameById = new Dictionary<ushort, string>();

        Span<byte> skBuf = stackalloc byte[0x78];
        Span<byte> geplBuf = stackalloc byte[0x18];
        Span<byte> detBuf = stackalloc byte[0x18];

        for (int i = 0; i < count; i++)
        {
            var skPtr = (nint)BitConverter.ToInt64(raw, i * Poe2.ActorComponent.ActorSkillStride);
            if (!IsValidMemoryPtr(skPtr) || _reader.TryReadBytes(skPtr, skBuf) != skBuf.Length)
                continue;

            ushort skillId = BitConverter.ToUInt16(skBuf.Slice(Poe2.ActorComponent.ActorSkillId, 2));
            var actRow = (nint)BitConverter.ToInt64(skBuf.Slice(Poe2.ActorComponent.ActorSkillActionTypePtr, 8));
            string actionType = "";
            if (IsValidMemoryPtr(actRow))
            {
                if (_actionTypeNameCache.TryGetValue(actRow, out var cachedAct))
                {
                    actionType = cachedAct;
                }
                else
                {
                    var strPtr = Ptr(actRow);
                    actionType = IsValidMemoryPtr(strPtr) ? ReadPrintableUtf16(strPtr, 48) : "";
                    _actionTypeNameCache[actRow] = actionType;
                }
                if (!string.IsNullOrEmpty(actionType) && seenActions.Add(actionType))
                    actionNames.Add(actionType);
            }

            string geId = "";
            int level = 0;
            var geplPtr = (nint)BitConverter.ToInt64(skBuf.Slice(Poe2.ActorComponent.ActorSkillGeplPtr, 8));
            if (IsValidMemoryPtr(geplPtr) && _reader.TryReadBytes(geplPtr, geplBuf) == geplBuf.Length)
            {
                int lv = BitConverter.ToInt32(geplBuf.Slice(Poe2.ActorComponent.GeplLevel, 4));
                if (lv is >= 0 and <= 60)
                    level = lv;
                var gePtr = (nint)BitConverter.ToInt64(geplBuf.Slice(Poe2.ActorComponent.GeplGrantedEffectPtr, 8));
                if (IsValidMemoryPtr(gePtr))
                {
                    if (_grantedEffectIdCache.TryGetValue(gePtr, out var cachedGe))
                    {
                        geId = cachedGe;
                    }
                    else
                    {
                        var geStrPtr = Ptr(gePtr);
                        geId = IsValidMemoryPtr(geStrPtr) ? ReadPrintableUtf16(geStrPtr, 64) : "";
                        _grantedEffectIdCache[gePtr] = geId;
                    }
                }
            }

            int castTimeMs = 0;
            var detPtr = (nint)BitConverter.ToInt64(skBuf.Slice(Poe2.ActorComponent.ActorSkillGeDetailsPtr, 8));
            if (IsValidMemoryPtr(detPtr) && _reader.TryReadBytes(detPtr, detBuf) == detBuf.Length)
            {
                int ct = BitConverter.ToInt32(detBuf.Slice(Poe2.ActorComponent.GeDetailsCastTimeMs, 4));
                if (ct is >= 0 and <= 30000)
                    castTimeMs = ct;
            }

            if (string.IsNullOrEmpty(geId) && string.IsNullOrEmpty(actionType))
                continue;

            var snap = new MemoryActorSkillSnapshot(skillId, geId, actionType, level, castTimeMs);
            var key = (skillId, geId);
            if (byKey.TryGetValue(key, out var existingIdx))
            {
                if (level > skills[existingIdx].Level)
                    skills[existingIdx] = snap;
            }
            else
            {
                byKey[key] = skills.Count;
                skills.Add(snap);
            }

            var display = !string.IsNullOrEmpty(geId) ? geId : actionType;
            if (!string.IsNullOrEmpty(display))
            {
                var isCommand = display.StartsWith("Command", StringComparison.OrdinalIgnoreCase);
                if (!nameById.TryGetValue(skillId, out var cur)
                    || string.IsNullOrEmpty(cur)
                    || (!isCommand && cur.StartsWith("Command", StringComparison.OrdinalIgnoreCase)))
                {
                    nameById[skillId] = display;
                }
            }
        }

        return (skills, actionNames, nameById);
    }

    private static IReadOnlyList<MemoryDeployedObjectSnapshot> DecodeDeployedObjects(
        byte[] raw,
        int count,
        Dictionary<ushort, string> skillNameById)
    {
        var list = new List<MemoryDeployedObjectSnapshot>(count);
        for (int i = 0; i < count; i++)
        {
            int off = i * Poe2.ActorComponent.DeployedObjectStride;
            ushort skillId = BitConverter.ToUInt16(raw, off + Poe2.ActorComponent.DeployedObjectSkillId);
            ushort objId = BitConverter.ToUInt16(raw, off + Poe2.ActorComponent.DeployedObjectId);
            int instIdx = BitConverter.ToInt32(raw, off + Poe2.ActorComponent.DeployedObjectInstanceIdx);
            skillNameById.TryGetValue(skillId, out var skillName);
            list.Add(new MemoryDeployedObjectSnapshot(skillId, skillName ?? "", objId, instIdx));
        }
        return list;
    }

    private IReadOnlyList<MemoryBuffSnapshot> ReadEntityBuffsCached(nint entity)
    {
        if (!_buffsAddr.TryGetValue(entity, out var buffsComp))
        {
            buffsComp = ResolveComponent(entity, "Buffs");
            _buffsAddr[entity] = buffsComp;
        }
        return IsValidMemoryPtr(buffsComp)
            ? ReadBuffsFromComponent(buffsComp)
            : Array.Empty<MemoryBuffSnapshot>();
    }

    public MemoryItemSnapshot? ReadHoveredUiItem(nint inGameState)
    {
        if (!IsValidMemoryPtr(inGameState))
            return null;
        var hoverEl = Ptr(inGameState + Poe2.InGameState.UiHoverElement);
        if (!IsValidMemoryPtr(hoverEl) || Ptr(hoverEl + Poe2.UiElement.Self) != hoverEl)
            return null;
        var itemEnt = Ptr(hoverEl + Poe2.UiInventoryItem.ItemEntityPtr);
        return IsValidMemoryPtr(itemEnt) ? ReadItemEntityCached(itemEnt, 0, 0, 0, 0, 0) : null;
    }

    public IReadOnlyList<MemoryBuffSnapshot> ReadEntityBuffs(nint entity)
    {
        if (!IsValidMemoryPtr(entity))
            return Array.Empty<MemoryBuffSnapshot>();
        var details = Ptr(entity + Poe2.Entity.EntityDetailsPtr);
        if (!IsValidMemoryPtr(details))
            return Array.Empty<MemoryBuffSnapshot>();
        var comps = ReadItemComponentMap(entity, details);
        return comps.TryGetValue("Buffs", out var buffsComp) && IsValidMemoryPtr(buffsComp)
            ? ReadBuffsFromComponent(buffsComp)
            : Array.Empty<MemoryBuffSnapshot>();
    }

    public MemoryItemSnapshot? ReadWorldItemEntity(nint worldItemEntity)
    {
        if (!IsValidMemoryPtr(worldItemEntity))
            return null;
        var details = Ptr(worldItemEntity + Poe2.Entity.EntityDetailsPtr);
        if (!IsValidMemoryPtr(details))
            return null;
        var comps = ReadItemComponentMap(worldItemEntity, details);
        if (!comps.TryGetValue("WorldItem", out var wiComp) || !IsValidMemoryPtr(wiComp))
            return null;

        Span<byte> buf = stackalloc byte[0x60];
        if (_reader.TryReadBytes(wiComp, buf) < 0x38)
            return null;

        for (int off = 0x20; off + 8 <= buf.Length; off += 8)
        {
            var cand = (nint)BitConverter.ToInt64(buf.Slice(off, 8));
            if (!IsValidMemoryPtr(cand) || cand == worldItemEntity)
                continue;
            var decoded = ReadItemEntity(cand);
            if (decoded is not null && decoded.Metadata.StartsWith("Metadata/Items/", StringComparison.OrdinalIgnoreCase))
                return decoded;
        }
        return null;
    }

    private IReadOnlyList<MemoryBuffSnapshot> ReadBuffsFromComponent(nint buffsComp)
    {
        Span<byte> vecHdr = stackalloc byte[16];
        if (_reader.TryReadBytes(buffsComp + Poe2.BuffsComponent.ActiveBuffsVec, vecHdr) != 16)
            return Array.Empty<MemoryBuffSnapshot>();
        var first = (nint)BitConverter.ToInt64(vecHdr.Slice(0, 8));
        var last = (nint)BitConverter.ToInt64(vecHdr.Slice(8, 8));
        if (!IsValidMemoryPtr(first) || (long)last <= (long)first)
            return Array.Empty<MemoryBuffSnapshot>();

        int count = (int)Math.Min(((long)last - (long)first) / 8, 64);
        if (count <= 0)
            return Array.Empty<MemoryBuffSnapshot>();

        Span<byte> ptrBuf = stackalloc byte[count * 8];
        if (_reader.TryReadBytes(first, ptrBuf) != ptrBuf.Length)
            return Array.Empty<MemoryBuffSnapshot>();

        var result = new List<MemoryBuffSnapshot>(count);
        Span<byte> buf = stackalloc byte[0x44];
        for (int i = 0; i < count; i++)
        {
            var buffPtr = (nint)BitConverter.ToInt64(ptrBuf.Slice(i * 8, 8));
            if (!IsValidMemoryPtr(buffPtr) || _reader.TryReadBytes(buffPtr, buf) != buf.Length)
                continue;

            var defPtr = (nint)BitConverter.ToInt64(buf.Slice(Poe2.BuffsComponent.BuffDefinitionPtr, 8));
            if (!IsValidMemoryPtr(defPtr))
                continue;

            if (!_buffDefNameCache.TryGetValue(defPtr, out var name))
            {
                var namePtr = Ptr(defPtr);
                name = IsValidMemoryPtr(namePtr) ? ReadPrintableUtf16(namePtr, 96) : "";
                _buffDefNameCache[defPtr] = name;
            }
            if (string.IsNullOrEmpty(name))
                continue;

            var maxTime = BitConverter.ToSingle(buf.Slice(Poe2.BuffsComponent.BuffMaxTime, 4));
            var timeLeft = BitConverter.ToSingle(buf.Slice(Poe2.BuffsComponent.BuffTimeLeft, 4));
            var charges = BitConverter.ToUInt16(buf.Slice(Poe2.BuffsComponent.BuffCharges, 2));
            var isPermanent = float.IsInfinity(maxTime) || float.IsInfinity(timeLeft);
            result.Add(new MemoryBuffSnapshot(
                Name: name,
                MaxTime: float.IsFinite(maxTime) ? maxTime : 0f,
                TimeLeft: float.IsFinite(timeLeft) ? timeLeft : 0f,
                Charges: charges,
                IsPermanent: isPermanent));
        }

        return result;
    }

    private byte[] ReadByteVectorFromSpan(nint first, nint last, int maxBytes)
    {
        if (!IsValidMemoryPtr(first) || (long)last <= (long)first)
            return Array.Empty<byte>();
        long len = (long)last - (long)first;
        if (len <= 0 || len > maxBytes)
            return Array.Empty<byte>();
        var data = new byte[(int)len];
        return _reader.TryReadBytes(first, data) == data.Length ? data : Array.Empty<byte>();
    }

    private static ulong ComputeFnv1a(byte[] data)
    {
        ulong hash = 14695981039346656037UL;
        for (int i = 0; i < data.Length; i++)
        {
            hash ^= data[i];
            hash *= 1099511628211UL;
        }
        return hash;
    }

    public WorldMapSnapshot ReadWorldMap(nint inGameState)
    {
        if (!IsValidMemoryPtr(inGameState))
            return WorldMapSnapshot.Empty;

        var uiRoot = Ptr(inGameState + Poe2.InGameState.UiRoot);
        if (!IsValidMemoryPtr(uiRoot))
            return WorldMapSnapshot.Empty;

        var ws = GetUiChild(uiRoot, Poe2.UiElementTextAndRect.WorldScreenPanelIndex);
        if (!IsValidMemoryPtr(ws))
            return WorldMapSnapshot.Empty;

        var isOpen = IsVisible(ws);
        var nowUtc = DateTime.UtcNow;
        if (!isOpen
            && ws == _cachedWorldScreen
            && _cachedWorldMap.HasData
            && _cachedWorldMapQuestHash == _lastQuestFlagHash
            && (nowUtc - _cachedWorldMapAt).TotalMilliseconds < 1000.0)
        {
            return _cachedWorldMap with { IsWorldScreenOpen = false };
        }

        var (canvasW, canvasH) = ReadUiCanvasSize(uiRoot);
        var quests = ReadWorldScreenQuests(ws);
        var (pins, activeActIdx, desertDockPins) = ReadWorldScreenPins(ws);
        var actTabs = ReadWorldScreenActTabs(ws);

        var snapshot = new WorldMapSnapshot(
            HasData: quests.Count > 0 || pins.Count > 0,
            IsWorldScreenOpen: isOpen,
            ActiveActIndex: activeActIdx,
            CanvasWidth: canvasW,
            CanvasHeight: canvasH,
            Quests: quests,
            Pins: pins,
            ActTabs: actTabs,
            DesertDockPins: desertDockPins);

        _cachedWorldScreen = ws;
        _cachedWorldMapQuestHash = _lastQuestFlagHash;
        _cachedWorldMapAt = nowUtc;
        _cachedWorldMap = snapshot;
        return snapshot;
    }

    private IReadOnlyList<WorldMapActTabSnapshot> ReadWorldScreenActTabs(nint worldScreen)
    {
        var header = GetUiChild(worldScreen, Poe2.WorldScreen.HeaderChildIdx);
        var layout = IsValidMemoryPtr(header) ? GetUiChild(header, Poe2.WorldScreen.ActButtonsLayoutChildIdx) : 0;
        if (!IsValidMemoryPtr(layout) || !string.Equals(GetCachedUiElementName(layout), "act_buttons_layout", StringComparison.OrdinalIgnoreCase))
            layout = FindDescendantUiByName(worldScreen, "act_buttons_layout", maxDepth: 4);
        if (!IsValidMemoryPtr(layout))
            return Array.Empty<WorldMapActTabSnapshot>();

        int count = Math.Min(GetUiChildCount(layout), 10);
        if (count <= 0)
            return Array.Empty<WorldMapActTabSnapshot>();

        float baseX = ReadSafeUiCoord(worldScreen + Poe2.UiElementTextAndRect.PosX)
            + (IsValidMemoryPtr(header) ? ReadSafeUiCoord(header + Poe2.UiElementTextAndRect.PosX) : 0f)
            + ReadSafeUiCoord(layout + Poe2.UiElementTextAndRect.PosX);
        float baseY = ReadSafeUiCoord(worldScreen + Poe2.UiElementTextAndRect.PosY)
            + (IsValidMemoryPtr(header) ? ReadSafeUiCoord(header + Poe2.UiElementTextAndRect.PosY) : 0f)
            + ReadSafeUiCoord(layout + Poe2.UiElementTextAndRect.PosY);

        var result = new List<WorldMapActTabSnapshot>(count);
        for (int i = 0; i < count; i++)
        {
            var btn = GetUiChild(layout, i);
            if (!IsValidMemoryPtr(btn) || !IsVisible(btn))
                continue;
            float w = ReadSafeUiCoord(btn + Poe2.UiElementTextAndRect.Width);
            float h = ReadSafeUiCoord(btn + Poe2.UiElementTextAndRect.Height);
            if (w <= 1f || h <= 1f)
                continue;
            float bx = baseX + ReadSafeUiCoord(btn + Poe2.UiElementTextAndRect.PosX);
            float by = baseY + ReadSafeUiCoord(btn + Poe2.UiElementTextAndRect.PosY);
            var labelEl = GetUiChild(btn, 0);
            var label = IsValidMemoryPtr(labelEl) ? ReadStdWStringMemory(labelEl + Poe2.UiElementTextAndRect.TextStdWString).Trim() : "";
            result.Add(new WorldMapActTabSnapshot(i, label, bx, by, w, h));
        }
        return result;
    }

    private IReadOnlyList<WorldMapQuestEntry> ReadWorldScreenQuests(nint worldScreen)
    {
        var qPanel = GetUiChild(worldScreen, Poe2.WorldScreen.QuestPanelChildIdx);
        var qList = GetUiChild(qPanel, Poe2.WorldScreen.QuestListChildIdx);
        var selector = GetUiChild(qList, Poe2.WorldScreen.QuestSelectorChildIdx);
        if (!IsValidMemoryPtr(selector) || GetUiChildCount(selector) <= 0)
            selector = FindDescendantUiByName(worldScreen, "quest_selector", maxDepth: 5);
        if (!IsValidMemoryPtr(selector))
            return Array.Empty<WorldMapQuestEntry>();

        int count = Math.Min(GetUiChildCount(selector), 96);
        if (count <= 0)
            return Array.Empty<WorldMapQuestEntry>();

        var result = new List<WorldMapQuestEntry>(count);
        for (int i = 0; i < count; i++)
        {
            var qItem = GetUiChild(selector, i);
            if (!IsValidMemoryPtr(qItem))
                continue;
            var row = GetUiChild(qItem, 0);
            if (!IsValidMemoryPtr(row))
                continue;
            var titleEl = GetUiChild(row, 0);
            var statusEl = GetUiChild(row, 1);
            var title = IsValidMemoryPtr(titleEl) ? ReadStdWStringMemory(titleEl + Poe2.UiElementTextAndRect.TextStdWString).Trim() : "";
            var status = IsValidMemoryPtr(statusEl) ? ReadStdWStringMemory(statusEl + Poe2.UiElementTextAndRect.TextStdWString).Trim() : "";
            if (string.IsNullOrEmpty(title))
                continue;
            result.Add(new WorldMapQuestEntry(title, status, IsCompletedQuestStatus(status)));
        }
        return result;
    }

    private (IReadOnlyList<WorldMapPinSnapshot> Pins, int ActiveActIndex, IReadOnlyList<WorldMapDesertDockPin> DesertDockPins) ReadWorldScreenPins(nint worldScreen)
    {
        var mapControl = GetUiChild(worldScreen, Poe2.WorldScreen.MapControlChildIdx);
        if (!IsValidMemoryPtr(mapControl))
            return (Array.Empty<WorldMapPinSnapshot>(), 0, Array.Empty<WorldMapDesertDockPin>());

        float wsX = ReadSafeUiCoord(worldScreen + Poe2.UiElementTextAndRect.PosX);
        float wsY = ReadSafeUiCoord(worldScreen + Poe2.UiElementTextAndRect.PosY);
        float mcX = ReadSafeUiCoord(mapControl + Poe2.UiElementTextAndRect.PosX);
        float mcY = ReadSafeUiCoord(mapControl + Poe2.UiElementTextAndRect.PosY);

        int actCount = Math.Min(GetUiChildCount(mapControl), 8);
        int activeActIdx = 0;
        var byCode = new Dictionary<string, WorldMapPinSnapshot>(StringComparer.OrdinalIgnoreCase);
        var subIconsByCode = new Dictionary<string, (bool Visible, float AbsX, float AbsY, float W, float H)>(StringComparer.OrdinalIgnoreCase);
        var desertDockPins = new List<WorldMapDesertDockPin>();
        var order = new List<string>(32);
        Span<byte> rowBuf = stackalloc byte[0x20];

        for (int actIdx = 0; actIdx < actCount; actIdx++)
        {
            var actMap = GetUiChild(mapControl, actIdx);
            if (!IsValidMemoryPtr(actMap))
                continue;
            if (IsVisible(actMap))
                activeActIdx = actIdx;

            var pinContainer = GetUiChild(actMap, Poe2.WorldScreen.MapPinsContainerChildIdx);
            if (!IsValidMemoryPtr(pinContainer))
                continue;

            int pinCount = Math.Min(GetUiChildCount(pinContainer), 512);
            if (pinCount <= 0)
                continue;

            float baseX = wsX + mcX
                + ReadSafeUiCoord(actMap + Poe2.UiElementTextAndRect.PosX)
                + ReadSafeUiCoord(pinContainer + Poe2.UiElementTextAndRect.PosX);
            float baseY = wsY + mcY
                + ReadSafeUiCoord(actMap + Poe2.UiElementTextAndRect.PosY)
                + ReadSafeUiCoord(pinContainer + Poe2.UiElementTextAndRect.PosY);

            for (int p = 0; p < pinCount; p++)
            {
                var pin = GetUiChild(pinContainer, p);
                if (!IsValidMemoryPtr(pin))
                    continue;

                var areaRow = Ptr(pin + Poe2.WorldScreen.PinAreaRowPtr);
                if (!IsValidMemoryPtr(areaRow))
                    continue;
                bool isSubIcon = _reader.TryReadStruct<uint>(pin + Poe2.WorldScreen.PinKind, out var pinKind)
                    && pinKind == Poe2.WorldScreen.PinKindSubIcon;

                float px = ReadSafeUiCoord(pin + Poe2.UiElementTextAndRect.PosX);
                float py = ReadSafeUiCoord(pin + Poe2.UiElementTextAndRect.PosY);
                float pw = ReadSafeUiCoord(pin + Poe2.UiElementTextAndRect.Width);
                float ph = ReadSafeUiCoord(pin + Poe2.UiElementTextAndRect.Height);
                if (py < 0f || pw <= 1f || ph <= 1f)
                    continue;

                if (_reader.TryReadBytes(areaRow, rowBuf) != rowBuf.Length)
                    continue;
                var codePtr = (nint)BitConverter.ToInt64(rowBuf.Slice(Poe2.WorldAreaRow.CodePtr, 8));
                var namePtr = (nint)BitConverter.ToInt64(rowBuf.Slice(Poe2.WorldAreaRow.NamePtr, 8));
                if (!IsValidMemoryPtr(codePtr))
                    continue;
                var code = ReadNullTerminatedUtf16(codePtr, 48);
                if (string.IsNullOrEmpty(code))
                    continue;

                _reader.TryReadStruct<uint>(pin + Poe2.UiElement.Flags, out var flags);
                bool pinVis = (flags & (1u << Poe2.UiElement.FlagVisibleBit)) != 0;
                if (isSubIcon)
                {
                    if (!subIconsByCode.TryGetValue(code, out var exSub) || (!exSub.Visible && pinVis))
                        subIconsByCode[code] = (pinVis, baseX + px, baseY + py, pw, ph);
                    continue;
                }

                // Act 2 Ardura Caravan (G2_town) Desert Map exposes movable golden-wheel dock pins as
                // AreaCode="G2_town", PinKind=0, Visible=true, with >=1 child badge (unvisited docks such as
                // G2_13 Trial of the Sekhemas show a dimmed wheel whose c0 glow child is not yet visible).
                if (actIdx == 1
                    && pinVis
                    && string.Equals(code, "G2_town", StringComparison.OrdinalIgnoreCase)
                    && GetUiChildCount(pin) >= 1)
                {
                    desertDockPins.Add(new WorldMapDesertDockPin(baseX + px, baseY + py, pw, ph));
                }

                var name = IsValidMemoryPtr(namePtr) ? ReadNullTerminatedUtf16(namePtr, 64) : "";
                int act = BitConverter.ToInt32(rowBuf.Slice(Poe2.WorldAreaRow.Act, 4));
                bool isTown = rowBuf[Poe2.WorldAreaRow.IsTown] != 0;
                bool hasWp = rowBuf[Poe2.WorldAreaRow.HasWaypoint] != 0;
                bool wpUnlocked = hasWp && (flags & Poe2.WorldScreen.PinWaypointUnlockedFlag) != 0;

                var entry = new WorldMapPinSnapshot(
                    AreaCode: code,
                    AreaName: name,
                    Act: act,
                    IsTown: isTown,
                    HasWaypoint: hasWp,
                    IsWaypointUnlocked: wpUnlocked,
                    IsVisible: pinVis,
                    AbsX: baseX + px,
                    AbsY: baseY + py,
                    Width: pw,
                    Height: ph);

                if (!byCode.TryGetValue(code, out var existing))
                {
                    byCode[code] = entry;
                    order.Add(code);
                }
                else if ((!existing.IsWaypointUnlocked && entry.IsWaypointUnlocked)
                    || (existing.IsWaypointUnlocked == entry.IsWaypointUnlocked && !existing.IsVisible && entry.IsVisible))
                {
                    byCode[code] = entry;
                }
            }
        }

        var pins = new List<WorldMapPinSnapshot>(order.Count);
        for (int i = 0; i < order.Count; i++)
        {
            var pEntry = byCode[order[i]];
            if (subIconsByCode.TryGetValue(pEntry.AreaCode, out var sub))
            {
                pEntry = pEntry with
                {
                    HasSubIcon = true,
                    IsSubIconVisible = sub.Visible,
                    SubIconAbsX = sub.AbsX,
                    SubIconAbsY = sub.AbsY,
                    SubIconWidth = sub.W,
                    SubIconHeight = sub.H,
                };
            }
            pins.Add(pEntry);
        }
        return (pins, activeActIdx, desertDockPins);
    }

    private int GetUiChildCount(nint parent)
    {
        if (!IsValidMemoryPtr(parent)) return 0;
        var first = Ptr(parent + Poe2.UiElement.Children);
        if (!IsValidMemoryPtr(first) || !_reader.TryReadStruct<nint>(parent + Poe2.UiElement.Children + 8, out var last))
            return 0;
        long count = ((long)last - (long)first) / 8;
        return count is > 0 and <= 8192 ? (int)count : 0;
    }

    private nint FindDescendantUiByName(nint root, string targetName, int maxDepth)
    {
        var q = new Queue<(nint Addr, int Depth)>();
        var seen = new HashSet<nint>();
        q.Enqueue((root, 0));
        while (q.Count > 0 && seen.Count < 256)
        {
            var (cur, depth) = q.Dequeue();
            if (!IsValidMemoryPtr(cur) || !seen.Add(cur))
                continue;
            var nm = GetCachedUiElementName(cur);
            if (string.Equals(nm, targetName, StringComparison.OrdinalIgnoreCase))
                return cur;
            if (depth >= maxDepth)
                continue;
            int cnt = Math.Min(GetUiChildCount(cur), 64);
            for (int i = 0; i < cnt; i++)
                q.Enqueue((GetUiChild(cur, i), depth + 1));
        }
        return 0;
    }

    private float ReadSafeUiCoord(nint addr)
        => _reader.TryReadStruct<float>(addr, out var v) && float.IsFinite(v) && MathF.Abs(v) < 100_000f ? v : 0f;

    private string ReadNullTerminatedUtf16(nint addr, int maxChars)
    {
        if (!IsValidMemoryPtr(addr) || maxChars <= 0)
            return "";
        var buf = new byte[maxChars * 2];
        int n = _reader.TryReadBytes(addr, buf);
        if (n < 2)
            return "";
        int chars = n / 2;
        int end = 0;
        for (; end < chars; end++)
        {
            ushort ch = BitConverter.ToUInt16(buf, end * 2);
            if (ch == 0) break;
            if (ch < 0x20 || ch == 0xFFFF || (ch >= 0xD800 && ch <= 0xDFFF))
                return "";
        }
        return end > 0 ? System.Text.Encoding.Unicode.GetString(buf, 0, end * 2) : "";
    }

    private static bool IsCompletedQuestStatus(string status)
    {
        if (string.IsNullOrWhiteSpace(status))
            return false;
        return status.Contains("任務完成", StringComparison.Ordinal)
            || status.Contains("任务完成", StringComparison.Ordinal)
            || status.Contains("Quest Complete", StringComparison.OrdinalIgnoreCase)
            || string.Equals(status, "Complete", StringComparison.OrdinalIgnoreCase)
            || string.Equals(status, "Completed", StringComparison.OrdinalIgnoreCase);
    }
}
