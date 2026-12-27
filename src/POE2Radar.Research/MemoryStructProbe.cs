using POE2Radar.Core;
using POE2Radar.Core.Game;

namespace POE2Radar.Research;

internal static class MemoryStructProbe
{
    public static int Run(
        MemoryReader reader,
        nint gameStateSlot,
        nint areaInstance)
    {
        var live = new Poe2Live(reader, gameStateSlot);
        var inv = live.ReadPersistentInventory(areaInstance);
        Console.WriteLine($"=== Poe2Live.ReadPersistentInventory (read-only) ===");
        Console.WriteLine($"HasData={inv.HasData} Grid={inv.BagWidth}x{inv.BagHeight} Occupied={inv.OccupiedBagCells}/{inv.TotalBagCells} Free={inv.FreeBagCells} CanFit2x2={inv.CanFitRect(2, 2)} Scrolls={inv.CountScrollsOfWisdom()} Cursor={(inv.CursorItem?.DisplayName ?? "none")}");

        Console.WriteLine($"\nBackpack ({inv.BackpackItems.Count}):");
        foreach (var it in inv.BackpackItems)
            Console.WriteLine($"  ({it.Col},{it.Row} {it.CellsW}x{it.CellsH}) \"{it.DisplayName}\" stk={it.StackSize} {it.Rarity}/{(it.IsIdentified ? "ID" : "UNID")} iLvl={it.ItemLevel} questUse={it.IsPermanentQuestConsumable} sell={it.IsSellableGear} disenchant={it.IsDisenchantableGear} meta={it.Metadata}");

        Console.WriteLine($"\nEquipped ({inv.EquippedItems.Count}):");
        foreach (var kv in inv.EquippedItems)
            Console.WriteLine($"  [{kv.Key,-10}] \"{kv.Value.DisplayName}\" {kv.Value.Rarity}/{(kv.Value.IsIdentified ? "ID" : "UNID")} iLvl={kv.Value.ItemLevel} mods={kv.Value.ExplicitMods.Count}");

        Console.WriteLine($"\nFlasks ({inv.FlaskItems.Count}):");
        foreach (var it in inv.FlaskItems)
            Console.WriteLine($"  ({it.Col},{it.Row}) \"{it.DisplayName}\" {it.Rarity} iLvl={it.ItemLevel}");

        Console.WriteLine($"\nEquipped Skill Gems ({inv.EquippedSkillGems.Count}):");
        foreach (var it in inv.EquippedSkillGems)
            Console.WriteLine($"  ({it.Col},{it.Row}) \"{it.DisplayName}\" Lv{it.GemLevel} meta={it.Metadata}");

        return inv.HasData ? 0 : 1;
    }
}
