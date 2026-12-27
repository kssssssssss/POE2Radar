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
    IReadOnlyList<MemoryItemMod> ExplicitMods)
{
    public int CellArea => Math.Max(1, CellsW) * Math.Max(1, CellsH);

    public bool IsQuestItem => Flags.HasFlag(MemoryItemFlags.Quest)
        || Metadata.Contains("/QuestItems/", StringComparison.OrdinalIgnoreCase);

    public bool IsPermanentQuestConsumable => IsQuestItem && Flags.HasFlag(MemoryItemFlags.Usable);

    public bool IsSkillGem => Flags.HasFlag(MemoryItemFlags.SkillGem)
        || Metadata.Contains("/Gem/", StringComparison.OrdinalIgnoreCase)
        || Metadata.Contains("/Gems/", StringComparison.OrdinalIgnoreCase);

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
        var list = new List<MemoryItemSnapshot>();
        for (int i = 0; i < BackpackItems.Count; i++)
        {
            if (BackpackItems[i].IsSellableGear)
                list.Add(BackpackItems[i]);
        }
        return list;
    }
}

public interface IGameMemoryInventoryReader
{
    PersistentInventorySnapshot ReadPersistentInventory(nint areaInstance);
    MemoryItemSnapshot? ReadItemEntity(nint itemEntity, int serverSlotId = 0, int col = 0, int row = 0, int cellsW = 0, int cellsH = 0);
}
