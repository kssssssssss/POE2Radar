namespace POE2Radar.Core.Game;

public enum MemoryItemRarity
{
    Normal = 0,
    Magic = 1,
    Rare = 2,
    Unique = 3,
}

[Flags]
public enum MemoryItemFlags
{
    None = 0,
    Quest = 1 << 0,
    Usable = 1 << 1,
    SkillGem = 1 << 2,
    Flask = 1 << 3,
    Armour = 1 << 4,
    Weapon = 1 << 5,
    Currency = 1 << 6,
    Jewellery = 1 << 7,
    HasMods = 1 << 8,
}

public sealed record MemoryItemMod(
    string ModId,
    IReadOnlyList<int> Values);

public sealed record MemoryItemSnapshot(
    nint EntityAddress,
    int ServerSlotId,
    int Col,
    int Row,
    int CellsW,
    int CellsH,
    string Metadata,
    string DisplayName,
    string BaseId,
    int StackSize,
    MemoryItemRarity Rarity,
    bool IsIdentified,
    int ItemLevel,
    int RequiredLevel,
    int GemLevel,
    MemoryItemFlags Flags,
    IReadOnlyList<MemoryItemMod> ImplicitMods,
    IReadOnlyList<MemoryItemMod> ExplicitMods,
    int CurrentCharges = 0,
    int MaxCharges = 0,
    int ChargesPerUse = 0)
{
    public int CellArea => Math.Max(1, CellsW) * Math.Max(1, CellsH);
    public int UsesRemaining => ChargesPerUse > 0 ? CurrentCharges / ChargesPerUse : 0;
    public bool CanUseFlask => IsFlask && ChargesPerUse > 0 && CurrentCharges >= ChargesPerUse;
    public bool IsLifeFlask => IsFlask && Metadata.Contains("Life", StringComparison.OrdinalIgnoreCase);
    public bool IsManaFlask => IsFlask && Metadata.Contains("Mana", StringComparison.OrdinalIgnoreCase);

    public bool IsQuestItem => Flags.HasFlag(MemoryItemFlags.Quest)
        || Metadata.Contains("/QuestItems/", StringComparison.OrdinalIgnoreCase);

    public bool IsPermanentQuestConsumable => IsQuestItem && Flags.HasFlag(MemoryItemFlags.Usable);

    public bool IsSkillGem => !IsCurrency && !IsQuestItem
        && (Flags.HasFlag(MemoryItemFlags.SkillGem)
            || Metadata.Contains("/Gem/", StringComparison.OrdinalIgnoreCase)
            || Metadata.Contains("/Gems/", StringComparison.OrdinalIgnoreCase)
            || Metadata.Contains("SkillGem", StringComparison.OrdinalIgnoreCase)
            || Metadata.Contains("SupportGem", StringComparison.OrdinalIgnoreCase));

    public bool IsUncutSkillGem => IsSkillGem
        && Metadata.Contains("Uncut", StringComparison.OrdinalIgnoreCase)
        && !Metadata.Contains("Support", StringComparison.OrdinalIgnoreCase)
        && !Metadata.Contains("Spirit", StringComparison.OrdinalIgnoreCase)
        && !Metadata.Contains("ReservationGem", StringComparison.OrdinalIgnoreCase)
        && !Metadata.Contains("MetaGem", StringComparison.OrdinalIgnoreCase);

    public bool IsUncutSupportGem => IsSkillGem
        && Metadata.Contains("Uncut", StringComparison.OrdinalIgnoreCase)
        && Metadata.Contains("Support", StringComparison.OrdinalIgnoreCase);

    public bool IsUncutSpiritGem => IsSkillGem
        && Metadata.Contains("Uncut", StringComparison.OrdinalIgnoreCase)
        && (Metadata.Contains("Spirit", StringComparison.OrdinalIgnoreCase)
            || Metadata.Contains("ReservationGem", StringComparison.OrdinalIgnoreCase)
            || Metadata.Contains("MetaGem", StringComparison.OrdinalIgnoreCase));

    public bool IsUncutGem => IsSkillGem && Metadata.Contains("Uncut", StringComparison.OrdinalIgnoreCase);

    public bool IsSupportGem => IsSkillGem && Metadata.Contains("Support", StringComparison.OrdinalIgnoreCase);

    public bool IsCutGem => IsSkillGem && !IsUncutGem;

    public int EffectiveGemLevel
    {
        get
        {
            if (GemLevel > 0) return GemLevel;
            if (!IsUncutGem) return 0;
            static int ParseUncutTier(string text)
            {
                if (string.IsNullOrEmpty(text)) return 0;
                int idx = text.IndexOf("Uncut", StringComparison.OrdinalIgnoreCase);
                if (idx >= 0)
                {
                    int start = idx + 5;
                    while (start < text.Length && !char.IsDigit(text[start])) start++;
                    int end = start;
                    while (end < text.Length && char.IsDigit(text[end])) end++;
                    if (end > start && int.TryParse(text.AsSpan(start, end - start), out var t) && t is >= 1 and <= 25)
                        return t;
                }
                return 0;
            }
            var fromMeta = ParseUncutTier(Metadata);
            if (fromMeta > 0) return fromMeta;
            var fromBase = ParseUncutTier(BaseId);
            if (fromBase > 0) return fromBase;
            for (int i = 0; i < DisplayName.Length; i++)
            {
                if (!char.IsDigit(DisplayName[i])) continue;
                int j = i;
                while (j < DisplayName.Length && char.IsDigit(DisplayName[j])) j++;
                if (int.TryParse(DisplayName.AsSpan(i, j - i), out var lv) && lv is >= 1 and <= 25)
                    return lv;
                break;
            }
            return 0;
        }
    }

    public bool IsCharm => Metadata.Contains("/Charms/", StringComparison.OrdinalIgnoreCase)
        || Metadata.Contains("Charm", StringComparison.OrdinalIgnoreCase);

    public string InferredEquipmentSlot
    {
        get
        {
            if (IsLifeFlask) return "LifeFlask";
            if (IsManaFlask) return "ManaFlask";
            if (IsCharm) return "Charm1";
            if (!IsEquipment) return "";
            if (Metadata.Contains("/BodyArmours/", StringComparison.OrdinalIgnoreCase)) return "BodyArmour";
            if (Metadata.Contains("/Helmets/", StringComparison.OrdinalIgnoreCase)) return "Helm";
            if (Metadata.Contains("/Gloves/", StringComparison.OrdinalIgnoreCase)) return "Gloves";
            if (Metadata.Contains("/Boots/", StringComparison.OrdinalIgnoreCase)) return "Boots";
            if (Metadata.Contains("/Belts/", StringComparison.OrdinalIgnoreCase)) return "Belt";
            if (Metadata.Contains("/Amulets/", StringComparison.OrdinalIgnoreCase)) return "Amulet";
            if (Metadata.Contains("/Rings/", StringComparison.OrdinalIgnoreCase)) return "Ring1";
            if (Metadata.Contains("/Shields/", StringComparison.OrdinalIgnoreCase)
                || Metadata.Contains("/Quivers/", StringComparison.OrdinalIgnoreCase)
                || Metadata.Contains("/Focus/", StringComparison.OrdinalIgnoreCase)) return "OffHand";
            if (Metadata.Contains("/Weapons/", StringComparison.OrdinalIgnoreCase)
                || Flags.HasFlag(MemoryItemFlags.Weapon)) return "MainHand";
            return "";
        }
    }

    public bool IsFlask => Flags.HasFlag(MemoryItemFlags.Flask)
        || Metadata.Contains("/Flasks/", StringComparison.OrdinalIgnoreCase);

    public bool IsCurrency => Flags.HasFlag(MemoryItemFlags.Currency)
        || Metadata.Contains("/Currency/", StringComparison.OrdinalIgnoreCase);

    public bool IsScrollOfWisdom => Metadata.EndsWith("/CurrencyIdentification", StringComparison.OrdinalIgnoreCase)
        || string.Equals(BaseId, "CurrencyIdentification", StringComparison.OrdinalIgnoreCase);

    public bool IsEquipment => !IsQuestItem && !IsCurrency && !IsSkillGem && !IsFlask
        && (Flags.HasFlag(MemoryItemFlags.Armour)
            || Flags.HasFlag(MemoryItemFlags.Weapon)
            || Flags.HasFlag(MemoryItemFlags.Jewellery)
            || Metadata.Contains("/Armours/", StringComparison.OrdinalIgnoreCase)
            || Metadata.Contains("/Weapons/", StringComparison.OrdinalIgnoreCase)
            || Metadata.Contains("/Rings/", StringComparison.OrdinalIgnoreCase)
            || Metadata.Contains("/Amulets/", StringComparison.OrdinalIgnoreCase)
            || Metadata.Contains("/Belts/", StringComparison.OrdinalIgnoreCase)
            || Metadata.Contains("/Quivers/", StringComparison.OrdinalIgnoreCase)
            || Metadata.Contains("/Shields/", StringComparison.OrdinalIgnoreCase)
            || Metadata.Contains("/Focus/", StringComparison.OrdinalIgnoreCase));

    public bool IsSellableGear => IsEquipment && Rarity is MemoryItemRarity.Normal or MemoryItemRarity.Magic or MemoryItemRarity.Rare;

    public bool IsDisenchantableGear => IsEquipment && Rarity is MemoryItemRarity.Magic or MemoryItemRarity.Rare;
}

public sealed record PersistentInventorySnapshot(
    bool HasData,
    int BagWidth,
    int BagHeight,
    int OccupiedBagCells,
    int TotalBagCells,
    bool[] BagOccupancy,
    IReadOnlyList<MemoryItemSnapshot> BackpackItems,
    IReadOnlyDictionary<string, MemoryItemSnapshot> EquippedItems,
    IReadOnlyList<MemoryItemSnapshot> FlaskItems,
    MemoryItemSnapshot? CursorItem,
    IReadOnlyList<MemoryItemSnapshot> EquippedSkillGems)
{
    public static readonly PersistentInventorySnapshot Empty = new(
        HasData: false,
        BagWidth: 12,
        BagHeight: 5,
        OccupiedBagCells: 0,
        TotalBagCells: 60,
        BagOccupancy: Array.Empty<bool>(),
        BackpackItems: Array.Empty<MemoryItemSnapshot>(),
        EquippedItems: new Dictionary<string, MemoryItemSnapshot>(StringComparer.OrdinalIgnoreCase),
        FlaskItems: Array.Empty<MemoryItemSnapshot>(),
        CursorItem: null,
        EquippedSkillGems: Array.Empty<MemoryItemSnapshot>());

    public int FreeBagCells => Math.Max(0, TotalBagCells - OccupiedBagCells);
    public float BagFillRatio => TotalBagCells > 0 ? Math.Clamp((float)OccupiedBagCells / TotalBagCells, 0f, 1f) : 0f;
    public bool HasCursorItem => CursorItem is not null;
    public int LifeFlaskUsesRemaining => CountFlaskUses(isLife: true);
    public int ManaFlaskUsesRemaining => CountFlaskUses(isLife: false);
    public bool HasUsableLifeFlask => LifeFlaskUsesRemaining > 0;
    public bool HasUsableManaFlask => ManaFlaskUsesRemaining > 0;

    private int CountFlaskUses(bool isLife)
    {
        int uses = 0;
        for (int i = 0; i < FlaskItems.Count; i++)
        {
            var fl = FlaskItems[i];
            if ((isLife && fl.IsLifeFlask) || (!isLife && fl.IsManaFlask))
                uses += fl.UsesRemaining;
        }
        return uses;
    }

    public bool CanFitRect(int reqW, int reqH)
        => TryFindEmptyRect(reqW, reqH, out _, out _);

    public bool TryFindEmptyRect(int reqW, int reqH, out int foundCol, out int foundRow)
    {
        foundCol = -1;
        foundRow = -1;
        if (!HasData || BagWidth <= 0 || BagHeight <= 0 || BagOccupancy.Length < BagWidth * BagHeight)
            return false;

        int w = Math.Clamp(reqW, 1, BagWidth);
        int h = Math.Clamp(reqH, 1, BagHeight);
        for (int c = 0; c <= BagWidth - w; c++)
        {
            for (int r = 0; r <= BagHeight - h; r++)
            {
                var free = true;
                for (int dc = 0; dc < w && free; dc++)
                {
                    for (int dr = 0; dr < h; dr++)
                    {
                        if (BagOccupancy[(r + dr) * BagWidth + (c + dc)])
                        {
                            free = false;
                            break;
                        }
                    }
                }
                if (free)
                {
                    foundCol = c;
                    foundRow = r;
                    return true;
                }
            }
        }
        return false;
    }

    public MemoryItemSnapshot? FindBackpackItemAt(int col, int row)
    {
        for (int i = 0; i < BackpackItems.Count; i++)
        {
            var it = BackpackItems[i];
            if (col >= it.Col && col < it.Col + it.CellsW && row >= it.Row && row < it.Row + it.CellsH)
                return it;
        }
        return null;
    }

    public int CountScrollsOfWisdom()
    {
        int total = 0;
        for (int i = 0; i < BackpackItems.Count; i++)
        {
            if (BackpackItems[i].IsScrollOfWisdom)
                total += Math.Max(1, BackpackItems[i].StackSize);
        }
        return total;
    }

    public IReadOnlyList<MemoryItemSnapshot> GetConsumableQuestRewards()
    {
        var list = new List<MemoryItemSnapshot>();
        for (int i = 0; i < BackpackItems.Count; i++)
        {
            if (BackpackItems[i].IsPermanentQuestConsumable)
                list.Add(BackpackItems[i]);
        }
        return list;
    }

    public IReadOnlyList<MemoryItemSnapshot> GetDisenchantableGear()
    {
        var list = new List<MemoryItemSnapshot>();
        for (int i = 0; i < BackpackItems.Count; i++)
        {
            if (BackpackItems[i].IsDisenchantableGear)
                list.Add(BackpackItems[i]);
        }
        return list;
    }

    public IReadOnlyList<MemoryItemSnapshot> GetSellableGear()
    {
        int maxLifeFlaskIlvl = 0;
        int maxManaFlaskIlvl = 0;
        for (int i = 0; i < FlaskItems.Count; i++)
        {
            var fl = FlaskItems[i];
            if (fl.IsCharm) continue;
            if (fl.IsLifeFlask) maxLifeFlaskIlvl = Math.Max(maxLifeFlaskIlvl, fl.ItemLevel);
            if (fl.IsManaFlask) maxManaFlaskIlvl = Math.Max(maxManaFlaskIlvl, fl.ItemLevel);
        }

        var list = new List<MemoryItemSnapshot>();
        for (int i = 0; i < BackpackItems.Count; i++)
        {
            var it = BackpackItems[i];
            if (it.IsSellableGear)
            {
                list.Add(it);
                continue;
            }
            // Sell inferior/equal non-unique Life/Mana flasks once better ones are equipped so
            // spare flasks do not pile up and trigger constant town runs.
            if (it.IsFlask && !it.IsCharm && !it.IsQuestItem
                && it.Rarity is MemoryItemRarity.Normal or MemoryItemRarity.Magic or MemoryItemRarity.Rare
                && ((it.IsLifeFlask && maxLifeFlaskIlvl > 0 && it.ItemLevel <= maxLifeFlaskIlvl)
                    || (it.IsManaFlask && maxManaFlaskIlvl > 0 && it.ItemLevel <= maxManaFlaskIlvl)))
            {
                list.Add(it);
            }
        }
        return list;
    }

    public bool HasBackpackGem
    {
        get
        {
            for (int i = 0; i < BackpackItems.Count; i++)
            {
                if (BackpackItems[i].IsSkillGem)
                    return true;
            }
            return false;
        }
    }

    public IReadOnlyList<MemoryItemSnapshot> GetBackpackGems()
    {
        var list = new List<MemoryItemSnapshot>();
        for (int i = 0; i < BackpackItems.Count; i++)
        {
            if (BackpackItems[i].IsSkillGem)
                list.Add(BackpackItems[i]);
        }
        return list;
    }

    public MemoryItemSnapshot? FindEquippedGemByName(string fragment)
    {
        if (string.IsNullOrEmpty(fragment))
            return null;
        for (int i = 0; i < EquippedSkillGems.Count; i++)
        {
            var g = EquippedSkillGems[i];
            if (g.DisplayName.Contains(fragment, StringComparison.OrdinalIgnoreCase)
                || g.BaseId.Contains(fragment, StringComparison.OrdinalIgnoreCase)
                || g.Metadata.Contains(fragment, StringComparison.OrdinalIgnoreCase))
                return g;
        }
        return null;
    }
}

public sealed record MemoryBuffSnapshot(
    string Name,
    float MaxTime,
    float TimeLeft,
    int Charges,
    bool IsPermanent);

public sealed record MemoryActorSkillSnapshot(
    ushort SkillId,
    string GrantedEffectId,
    string ActionType,
    int Level,
    int CastTimeMs);

public sealed record MemoryDeployedObjectSnapshot(
    ushort SkillId,
    string SkillName,
    ushort ObjectId,
    int InstanceIndex);

public sealed record CharacterMemorySnapshot(
    bool HasData,
    string Name,
    int Level,
    int Strength,
    int Dexterity,
    int Intelligence,
    int MaxLife,
    int MaxMana,
    int MaxEnergyShield,
    int MaxSpirit,
    int FireResistance,
    int ColdResistance,
    int LightningResistance,
    int ChaosResistance,
    int ArmourRating,
    int EstimatedPhysReductionPct,
    int EvasionPct,
    int BlockChancePct,
    IReadOnlyList<MemoryBuffSnapshot> ActiveBuffs,
    byte[] QuestFlagBitset,
    byte[] WaypointBitset,
    IReadOnlyDictionary<int, int> RawStats,
    int DeployedObjectCount = 0,
    IReadOnlyList<string>? ActiveActionSkills = null,
    IReadOnlyList<MemoryActorSkillSnapshot>? ActorSkills = null,
    IReadOnlyList<MemoryDeployedObjectSnapshot>? DeployedObjects = null,
    long Experience = 0)
{
    public static readonly CharacterMemorySnapshot Empty = new(
        HasData: false,
        Name: "",
        Level: 0,
        Strength: 0,
        Dexterity: 0,
        Intelligence: 0,
        MaxLife: 0,
        MaxMana: 0,
        MaxEnergyShield: 0,
        MaxSpirit: 0,
        FireResistance: 0,
        ColdResistance: 0,
        LightningResistance: 0,
        ChaosResistance: 0,
        ArmourRating: 0,
        EstimatedPhysReductionPct: 0,
        EvasionPct: 0,
        BlockChancePct: 0,
        ActiveBuffs: Array.Empty<MemoryBuffSnapshot>(),
        QuestFlagBitset: Array.Empty<byte>(),
        WaypointBitset: Array.Empty<byte>(),
        RawStats: new Dictionary<int, int>());

    public bool HasActiveBuff(string nameFragment)
    {
        if (string.IsNullOrEmpty(nameFragment))
            return false;
        for (int i = 0; i < ActiveBuffs.Count; i++)
        {
            if (ActiveBuffs[i].Name.Contains(nameFragment, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public bool IsLifeFlaskActive => HasActiveBuff("flask_effect_life");
    public bool IsManaFlaskActive => HasActiveBuff("flask_effect_mana");

    public bool HasDangerousAilment =>
        HasActiveBuff("frozen")
        || HasActiveBuff("bleeding")
        || HasActiveBuff("corrupted_blood")
        || HasActiveBuff("poison");

    public int CountBuffsMatching(string nameFragment)
    {
        if (string.IsNullOrEmpty(nameFragment))
            return 0;
        int count = 0;
        for (int i = 0; i < ActiveBuffs.Count; i++)
        {
            if (ActiveBuffs[i].Name.Contains(nameFragment, StringComparison.OrdinalIgnoreCase))
                count++;
        }
        return count;
    }

    public int CompletedQuestFlagBitsCount => CountSetBits(QuestFlagBitset);
    public int UnlockedWaypointBitsCount => CountSetBits(WaypointBitset);

    public bool HasQuestFlagBit(int bitIndex) => IsBitSet(QuestFlagBitset, bitIndex);
    public bool HasWaypointBit(int bitIndex) => IsBitSet(WaypointBitset, bitIndex);

    public int GetStat(int statId, int fallback = 0)
        => RawStats.TryGetValue(statId, out var val) ? val : fallback;

    public MemoryActorSkillSnapshot? FindSkillById(ushort skillId)
    {
        if (ActorSkills is null) return null;
        for (int i = 0; i < ActorSkills.Count; i++)
        {
            if (ActorSkills[i].SkillId == skillId)
                return ActorSkills[i];
        }
        return null;
    }

    public MemoryActorSkillSnapshot? FindSkillByName(string fragment)
    {
        if (ActorSkills is null || string.IsNullOrEmpty(fragment)) return null;
        for (int i = 0; i < ActorSkills.Count; i++)
        {
            var s = ActorSkills[i];
            if (s.GrantedEffectId.Contains(fragment, StringComparison.OrdinalIgnoreCase)
                || s.ActionType.Contains(fragment, StringComparison.OrdinalIgnoreCase))
                return s;
        }
        return null;
    }

    private static bool IsBitSet(byte[] bytes, int bitIndex)
    {
        if (bitIndex < 0) return false;
        int byteIdx = bitIndex >> 3;
        if (byteIdx >= bytes.Length) return false;
        return (bytes[byteIdx] & (1 << (bitIndex & 7))) != 0;
    }

    private static int CountSetBits(byte[] bytes)
    {
        int total = 0;
        for (int i = 0; i < bytes.Length; i++)
            total += System.Numerics.BitOperations.PopCount(bytes[i]);
        return total;
    }
}

public sealed record WorldMapQuestEntry(
    string Title,
    string Status,
    bool IsCompleted);

public sealed record WorldMapPinSnapshot(
    string AreaCode,
    string AreaName,
    int Act,
    bool IsTown,
    bool HasWaypoint,
    bool IsWaypointUnlocked,
    bool IsVisible,
    float AbsX,
    float AbsY,
    float Width,
    float Height,
    bool HasSubIcon = false,
    bool IsSubIconVisible = false,
    float SubIconAbsX = 0f,
    float SubIconAbsY = 0f,
    float SubIconWidth = 0f,
    float SubIconHeight = 0f)
{
    public float CenterX => AbsX + Width * 0.5f;
    public float CenterY => AbsY + Height * 0.5f;
    public float SubIconCenterX => SubIconAbsX + SubIconWidth * 0.5f;
    public float SubIconCenterY => SubIconAbsY + SubIconHeight * 0.5f;
}

public sealed record WorldMapActTabSnapshot(
    int ActIndex,
    string Label,
    float AbsX,
    float AbsY,
    float Width,
    float Height);

public sealed record WorldMapDesertDockPin(
    float AbsX,
    float AbsY,
    float Width,
    float Height)
{
    public float CenterX => AbsX + Width * 0.5f;
    public float CenterY => AbsY + Height * 0.5f;
}

public sealed record WorldMapSnapshot(
    bool HasData,
    bool IsWorldScreenOpen,
    int ActiveActIndex,
    float CanvasWidth,
    float CanvasHeight,
    IReadOnlyList<WorldMapQuestEntry> Quests,
    IReadOnlyList<WorldMapPinSnapshot> Pins,
    IReadOnlyList<WorldMapActTabSnapshot>? ActTabs = null,
    IReadOnlyList<WorldMapDesertDockPin>? DesertDockPins = null)
{
    public static readonly WorldMapSnapshot Empty = new(
        HasData: false,
        IsWorldScreenOpen: false,
        ActiveActIndex: 0,
        CanvasWidth: 2560f,
        CanvasHeight: 1600f,
        Quests: Array.Empty<WorldMapQuestEntry>(),
        Pins: Array.Empty<WorldMapPinSnapshot>(),
        ActTabs: Array.Empty<WorldMapActTabSnapshot>());

    public WorldMapActTabSnapshot? FindActTab(int actIndex)
    {
        if (ActTabs is null) return null;
        for (int i = 0; i < ActTabs.Count; i++)
        {
            if (ActTabs[i].ActIndex == actIndex)
                return ActTabs[i];
        }
        return null;
    }

    public int CompletedQuestCount
    {
        get
        {
            int c = 0;
            for (int i = 0; i < Quests.Count; i++)
                if (Quests[i].IsCompleted) c++;
            return c;
        }
    }

    public int UnlockedWaypointCount
    {
        get
        {
            int c = 0;
            for (int i = 0; i < Pins.Count; i++)
                if (Pins[i].IsWaypointUnlocked) c++;
            return c;
        }
    }

    public WorldMapPinSnapshot? FindPin(string? areaCode)
    {
        if (string.IsNullOrWhiteSpace(areaCode))
            return null;
        for (int i = 0; i < Pins.Count; i++)
        {
            if (string.Equals(Pins[i].AreaCode, areaCode, StringComparison.OrdinalIgnoreCase))
                return Pins[i];
        }
        return null;
    }

    public bool IsWaypointUnlocked(string? areaCode)
        => FindPin(areaCode) is { IsWaypointUnlocked: true };

    public bool IsQuestCompleted(string titleFragment)
    {
        if (string.IsNullOrWhiteSpace(titleFragment))
            return false;
        for (int i = 0; i < Quests.Count; i++)
        {
            if (Quests[i].IsCompleted && Quests[i].Title.Contains(titleFragment, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}

public sealed record SanctumHudSnapshot(
    bool HasData,
    int HonourCur,
    int HonourMax,
    double HonourPct,
    int SacredWater,
    int BronzeKeys,
    int SilverKeys,
    int GoldKeys,
    IReadOnlyList<string> Afflictions,
    IReadOnlyList<string> RawTexts)
{
    public static readonly SanctumHudSnapshot Empty = new(
        HasData: false,
        HonourCur: 0,
        HonourMax: 0,
        HonourPct: 0.0,
        SacredWater: 0,
        BronzeKeys: 0,
        SilverKeys: 0,
        GoldKeys: 0,
        Afflictions: Array.Empty<string>(),
        RawTexts: Array.Empty<string>());
}

public interface IGameMemoryInventoryReader
{
    PersistentInventorySnapshot ReadPersistentInventory(nint areaInstance);
    MemoryItemSnapshot? ReadItemEntity(nint itemEntity, int serverSlotId = 0, int col = 0, int row = 0, int cellsW = 0, int cellsH = 0);
    CharacterMemorySnapshot ReadCharacterMemory(nint localPlayer);
    IReadOnlyList<MemoryBuffSnapshot> ReadEntityBuffs(nint entity);
    MemoryItemSnapshot? ReadWorldItemEntity(nint worldItemEntity);
    MemoryItemSnapshot? ReadHoveredUiItem(nint inGameState);
}
