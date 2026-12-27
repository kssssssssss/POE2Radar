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

    public static int RunCoreStructs(
        MemoryReader reader,
        nint gameStateSlot,
        nint localPlayer)
    {
        var live = new Poe2Live(reader, gameStateSlot);
        var ch = live.ReadCharacterMemory(localPlayer);
        Console.WriteLine("=== Poe2Live.ReadCharacterMemory (read-only) ===");
        Console.WriteLine($"HasData={ch.HasData} Name=\"{ch.Name}\" Level={ch.Level} Stats={ch.RawStats.Count}");
        Console.WriteLine($"Attributes: Str={ch.Strength} Dex={ch.Dexterity} Int={ch.Intelligence} Spirit={ch.MaxSpirit}");
        Console.WriteLine($"Vitals: HP={ch.MaxLife} MP={ch.MaxMana} ES={ch.MaxEnergyShield}");
        Console.WriteLine($"Defenses: FireRes={ch.FireResistance}% ColdRes={ch.ColdResistance}% LightRes={ch.LightningResistance}% ChaosRes={ch.ChaosResistance}% Armour={ch.ArmourRating}({ch.EstimatedPhysReductionPct}%) Eva={ch.EvasionPct}% Block={ch.BlockChancePct}%");
        Console.WriteLine($"ProgressBitsets: QuestFlagBits={ch.CompletedQuestFlagBitsCount} ({ch.QuestFlagBitset.Length}B) WaypointBits={ch.UnlockedWaypointBitsCount} ({ch.WaypointBitset.Length}B)");
        Console.WriteLine($"ActiveBuffs ({ch.ActiveBuffs.Count}): [{string.Join(", ", ch.ActiveBuffs.Select(b => $"{b.Name}(chg={b.Charges},{(b.IsPermanent ? "perm" : $"{b.TimeLeft:F1}s")})"))}]");
        return ch.HasData ? 0 : 1;
    }
}
