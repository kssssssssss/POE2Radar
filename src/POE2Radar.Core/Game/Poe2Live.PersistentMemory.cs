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
        (Poe2.InventorySlotIds.Boots,      "Boots"),
        (Poe2.InventorySlotIds.Belt,       "Belt"),
    ];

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

        var invFirst = Ptr(realServerData + Poe2.PersistentServerData.PlayerInventoriesVec);
        var invLast = Ptr(realServerData + Poe2.PersistentServerData.PlayerInventoriesVec + 8);
        if (!IsValidMemoryPtr(invFirst) || (long)invLast <= (long)invFirst)
            return PersistentInventorySnapshot.Empty;

        long invBytes = (long)invLast - (long)invFirst;
        int invCount = (int)Math.Min(invBytes / Poe2.PersistentServerData.InventoryEntryStride, 256);
        if (invCount <= 0)
            return PersistentInventorySnapshot.Empty;

        var slotPtrById = new Dictionary<int, nint>(32);
        for (int i = 0; i < invCount; i++)
        {
            var entryAddr = invFirst + i * Poe2.PersistentServerData.InventoryEntryStride;
            if (!_reader.TryReadStruct<int>(entryAddr + Poe2.PersistentServerData.InventorySlotIdOffset, out var slotId))
                continue;
            var invPtr = Ptr(entryAddr + Poe2.PersistentServerData.InventoryPtrOffset);
            if (!IsValidMemoryPtr(invPtr))
                continue;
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
        if (!_reader.TryReadStruct<int>(invPtr + Poe2.ServerInventory.TotalBoxesX, out var w)
            || !_reader.TryReadStruct<int>(invPtr + Poe2.ServerInventory.TotalBoxesY, out var h)
            || w < expectMinWidth || w > expectMaxWidth || h < 1 || h > 24)
        {
            return (0, 0, Array.Empty<bool>(), 0, new List<MemoryItemSnapshot>());
        }

        int totalCells = w * h;
        var occupancy = new bool[totalCells];
        var items = new List<MemoryItemSnapshot>();
        var gridFirst = Ptr(invPtr + Poe2.ServerInventory.GridCellsVec);
        var gridLast = Ptr(invPtr + Poe2.ServerInventory.GridCellsVec + 8);
        if (!IsValidMemoryPtr(gridFirst) || (long)gridLast <= (long)gridFirst)
            return (w, h, occupancy, 0, items);

        int gridCount = (int)Math.Min(((long)gridLast - (long)gridFirst) / 8, totalCells);
        var rawPtrs = new byte[gridCount * 8];
        if (_reader.TryReadBytes(gridFirst, rawPtrs) != rawPtrs.Length)
            return (w, h, occupancy, 0, items);

        var seenSlots = new HashSet<nint>();
        int occupiedCells = 0;
        for (int idx = 0; idx < gridCount; idx++)
        {
            var slotPtr = (nint)BitConverter.ToInt64(rawPtrs, idx * 8);
            if (!IsValidMemoryPtr(slotPtr))
                continue;
            occupancy[idx] = true;
            occupiedCells++;
            if (!seenSlots.Add(slotPtr))
                continue;

            var itemEntity = Ptr(slotPtr + Poe2.ServerInventorySlot.ItemEntityPtr);
            if (!IsValidMemoryPtr(itemEntity))
                continue;

            _reader.TryReadStruct<int>(slotPtr + Poe2.ServerInventorySlot.MinX, out var minX);
            _reader.TryReadStruct<int>(slotPtr + Poe2.ServerInventorySlot.MinY, out var minY);
            _reader.TryReadStruct<int>(slotPtr + Poe2.ServerInventorySlot.MaxX, out var maxX);
            _reader.TryReadStruct<int>(slotPtr + Poe2.ServerInventorySlot.MaxY, out var maxY);
            _reader.TryReadStruct<int>(slotPtr + Poe2.ServerInventorySlot.ServerSlotId, out var serverSlotId);
            int cellsW = Math.Clamp(maxX - minX, 1, w);
            int cellsH = Math.Clamp(maxY - minY, 1, h);

            var decoded = ReadItemEntity(itemEntity, serverSlotId, minX, minY, cellsW, cellsH);
            if (decoded is not null)
                items.Add(decoded);
        }

        return (w, h, occupancy, occupiedCells, items);
    }

    public MemoryItemSnapshot? ReadItemEntity(
        nint itemEntity,
        int serverSlotId = 0,
        int col = 0,
        int row = 0,
        int cellsW = 0,
        int cellsH = 0)
    {
        if (!IsValidMemoryPtr(itemEntity))
            return null;

        var details = Ptr(itemEntity + Poe2.Entity.EntityDetailsPtr);
        if (!IsValidMemoryPtr(details))
            return null;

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
            if (_reader.TryReadStruct<int>(stackComp + Poe2.StackComponent.StackSize, out var stk) && stk > 0 && stk < 1_000_000)
                stackSize = stk;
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
            ExplicitMods: explicitMods);
    }

    private IReadOnlyList<MemoryItemMod> ReadModsVector(nint vecAddr)
    {
        var first = Ptr(vecAddr);
        var last = Ptr(vecAddr + 8);
        if (!IsValidMemoryPtr(first) || (long)last <= (long)first)
            return Array.Empty<MemoryItemMod>();

        long count = ((long)last - (long)first) / Poe2.ModsComponent.ModEntryStride;
        if (count <= 0 || count > 24)
            return Array.Empty<MemoryItemMod>();

        var result = new List<MemoryItemMod>((int)count);
        for (long i = 0; i < count; i++)
        {
            var entry = first + (nint)(i * Poe2.ModsComponent.ModEntryStride);
            var datRow = Ptr(entry + Poe2.ModsComponent.ModDatRowPtr);
            if (!IsValidMemoryPtr(datRow))
                continue;
            var modIdPtr = Ptr(datRow);
            if (!IsValidMemoryPtr(modIdPtr))
                continue;
            var modId = ReadPrintableUtf16(modIdPtr, 96);
            if (string.IsNullOrEmpty(modId))
                continue;

            var valFirst = Ptr(entry + Poe2.ModsComponent.ModValuesVec);
            var valLast = Ptr(entry + Poe2.ModsComponent.ModValuesVec + 8);
            var vals = new List<int>(2);
            if (IsValidMemoryPtr(valFirst) && (long)valLast > (long)valFirst)
            {
                long vc = Math.Min(((long)valLast - (long)valFirst) / 4, 8);
                for (long v = 0; v < vc; v++)
                {
                    if (_reader.TryReadStruct<int>(valFirst + (nint)(v * 4), out var iv))
                        vals.Add(iv);
                }
            }

            result.Add(new MemoryItemMod(modId, vals));
        }

        return result;
    }

    private Dictionary<string, nint> ReadItemComponentMap(nint entity, nint details)
    {
        var result = new Dictionary<string, nint>(StringComparer.Ordinal);
        if (!_reader.TryReadStruct<StdVector>(entity + Poe2.Entity.ComponentList, out var compVec))
            return result;
        long compCount = ((long)compVec.Last - (long)compVec.First) / 8;
        if (!IsValidMemoryPtr(compVec.First) || compCount <= 0 || compCount > 128)
            return result;

        var lookup = Ptr(details + Poe2.EntityDetails.ComponentLookUpPtr);
        if (!IsValidMemoryPtr(lookup))
            return result;

        if (!_reader.TryReadStruct<StdVector>(lookup + Poe2.ComponentLookUp.NameAndIndexBucket, out var bucket))
            return result;
        long entries = ((long)bucket.Last - (long)bucket.First) / Poe2.ComponentLookUp.EntryStride;
        if (!IsValidMemoryPtr(bucket.First) || entries <= 0 || entries > 128)
            return result;

        for (long i = 0; i < entries; i++)
        {
            var addr = bucket.First + (nint)(i * Poe2.ComponentLookUp.EntryStride);
            var namePtr = Ptr(addr);
            if (!IsValidMemoryPtr(namePtr))
                continue;
            if (!_reader.TryReadStruct<int>(addr + 8, out var idx) || idx < 0 || idx >= compCount)
                continue;
            var name = _reader.ReadStringUtf8(namePtr, 48);
            if (string.IsNullOrWhiteSpace(name))
                continue;
            result[name] = Ptr(compVec.First + (nint)(idx * 8));
        }

        return result;
    }

    private string ReadStdWStringMemory(nint addr)
    {
        if (!IsValidMemoryPtr(addr))
            return "";
        if (!_reader.TryReadStruct<long>(addr + 0x10, out var len) || len <= 0 || len > 256)
            return "";
        if (!_reader.TryReadStruct<long>(addr + 0x18, out var cap) || cap < len || cap > 2048)
            return "";
        var strPtr = cap >= 8 ? Ptr(addr) : addr;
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

        var details = Ptr(localPlayer + Poe2.Entity.EntityDetailsPtr);
        if (!IsValidMemoryPtr(details))
            return CharacterMemorySnapshot.Empty;

        var comps = ReadItemComponentMap(localPlayer, details);
        if (comps.Count == 0)
            return CharacterMemorySnapshot.Empty;

        var rawStats = new Dictionary<int, int>();
        if (comps.TryGetValue("Stats", out var statsComp) && IsValidMemoryPtr(statsComp))
        {
            var inner = Ptr(statsComp + Poe2.StatsComponent.InnerStatsPtr);
            if (IsValidMemoryPtr(inner))
            {
                var first = Ptr(inner + Poe2.StatsComponent.StatsVectorOffset);
                var last = Ptr(inner + Poe2.StatsComponent.StatsVectorOffset + 8);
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

        string name = "";
        int level = 0;
        byte[] questFlags = Array.Empty<byte>();
        byte[] waypoints = Array.Empty<byte>();
        if (comps.TryGetValue("Player", out var playerComp) && IsValidMemoryPtr(playerComp))
        {
            name = ReadStdWStringMemory(playerComp + Poe2.PlayerComponent.Name);
            if (_reader.TryReadStruct<byte>(playerComp + Poe2.PlayerComponent.Level, out var lv))
                level = lv;
            questFlags = ReadByteVector(playerComp + Poe2.PlayerComponent.QuestFlagsVec, maxBytes: 4096);
            waypoints = ReadByteVector(playerComp + Poe2.PlayerComponent.UnlockedWaypointsVec, maxBytes: 512);
        }

        var buffs = comps.TryGetValue("Buffs", out var buffsComp) && IsValidMemoryPtr(buffsComp)
            ? ReadBuffsFromComponent(buffsComp)
            : Array.Empty<MemoryBuffSnapshot>();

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
            RawStats: rawStats);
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

        var buf = new byte[0x60];
        if (_reader.TryReadBytes(wiComp, buf) < 0x38)
            return null;

        for (int off = 0x20; off + 8 <= buf.Length; off += 8)
        {
            var cand = (nint)BitConverter.ToInt64(buf, off);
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
        var first = Ptr(buffsComp + Poe2.BuffsComponent.ActiveBuffsVec);
        var last = Ptr(buffsComp + Poe2.BuffsComponent.ActiveBuffsVec + 8);
        if (!IsValidMemoryPtr(first) || (long)last <= (long)first)
            return Array.Empty<MemoryBuffSnapshot>();

        int count = (int)Math.Min(((long)last - (long)first) / 8, 64);
        if (count <= 0)
            return Array.Empty<MemoryBuffSnapshot>();

        var result = new List<MemoryBuffSnapshot>(count);
        var buf = new byte[0x44];
        for (int i = 0; i < count; i++)
        {
            var buffPtr = Ptr(first + i * 8);
            if (!IsValidMemoryPtr(buffPtr) || _reader.TryReadBytes(buffPtr, buf) != buf.Length)
                continue;

            var defPtr = (nint)BitConverter.ToInt64(buf, Poe2.BuffsComponent.BuffDefinitionPtr);
            if (!IsValidMemoryPtr(defPtr))
                continue;
            var namePtr = Ptr(defPtr);
            if (!IsValidMemoryPtr(namePtr))
                continue;
            var name = ReadPrintableUtf16(namePtr, 96);
            if (string.IsNullOrEmpty(name))
                continue;

            var maxTime = BitConverter.ToSingle(buf, Poe2.BuffsComponent.BuffMaxTime);
            var timeLeft = BitConverter.ToSingle(buf, Poe2.BuffsComponent.BuffTimeLeft);
            var charges = BitConverter.ToUInt16(buf, Poe2.BuffsComponent.BuffCharges);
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

    private byte[] ReadByteVector(nint vecAddr, int maxBytes)
    {
        var first = Ptr(vecAddr);
        var last = Ptr(vecAddr + 8);
        if (!IsValidMemoryPtr(first) || (long)last <= (long)first)
            return Array.Empty<byte>();
        long len = (long)last - (long)first;
        if (len <= 0 || len > maxBytes)
            return Array.Empty<byte>();
        var data = new byte[(int)len];
        return _reader.TryReadBytes(first, data) == data.Length ? data : Array.Empty<byte>();
    }
}
