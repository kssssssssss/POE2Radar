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
        Console.WriteLine($"HasData={inv.HasData} Grid={inv.BagWidth}x{inv.BagHeight} Occupied={inv.OccupiedBagCells}/{inv.TotalBagCells} Free={inv.FreeBagCells} CanFit2x2={inv.CanFitRect(2, 2)} Scrolls={inv.CountScrollsOfWisdom()} LifeFlaskUses={inv.LifeFlaskUsesRemaining} ManaFlaskUses={inv.ManaFlaskUsesRemaining} Cursor={(inv.CursorItem?.DisplayName ?? "none")}");

        Console.WriteLine($"\nBackpack ({inv.BackpackItems.Count}):");
        foreach (var it in inv.BackpackItems)
            Console.WriteLine($"  ({it.Col},{it.Row} {it.CellsW}x{it.CellsH}) \"{it.DisplayName}\" stk={it.StackSize} {it.Rarity}/{(it.IsIdentified ? "ID" : "UNID")} iLvl={it.ItemLevel} questUse={it.IsPermanentQuestConsumable} sell={it.IsSellableGear} disenchant={it.IsDisenchantableGear} meta={it.Metadata}");

        Console.WriteLine($"\nEquipped ({inv.EquippedItems.Count}):");
        foreach (var kv in inv.EquippedItems)
            Console.WriteLine($"  [{kv.Key,-10}] \"{kv.Value.DisplayName}\" {kv.Value.Rarity}/{(kv.Value.IsIdentified ? "ID" : "UNID")} iLvl={kv.Value.ItemLevel} mods={kv.Value.ExplicitMods.Count}");

        Console.WriteLine($"\nFlasks ({inv.FlaskItems.Count}):");
        foreach (var it in inv.FlaskItems)
            Console.WriteLine($"  ({it.Col},{it.Row}) \"{it.DisplayName}\" charges={it.CurrentCharges}/{it.MaxCharges} ({it.ChargesPerUse}/use, uses={it.UsesRemaining})");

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
        Console.WriteLine($"HasData={ch.HasData} Name=\"{ch.Name}\" Level={ch.Level} Stats={ch.RawStats.Count} DeployedObjects={ch.DeployedObjectCount}");
        Console.WriteLine($"Attributes: Str={ch.Strength} Dex={ch.Dexterity} Int={ch.Intelligence} Spirit={ch.MaxSpirit}");
        Console.WriteLine($"Vitals: HP={ch.MaxLife} MP={ch.MaxMana} ES={ch.MaxEnergyShield}");
        Console.WriteLine($"Defenses: FireRes={ch.FireResistance}% ColdRes={ch.ColdResistance}% LightRes={ch.LightningResistance}% ChaosRes={ch.ChaosResistance}% Armour={ch.ArmourRating}({ch.EstimatedPhysReductionPct}%) Eva={ch.EvasionPct}% Block={ch.BlockChancePct}%");
        Console.WriteLine($"ProgressBitsets: QuestFlagBits={ch.CompletedQuestFlagBitsCount} ({ch.QuestFlagBitset.Length}B) WaypointBits={ch.UnlockedWaypointBitsCount} ({ch.WaypointBitset.Length}B)");
        Console.WriteLine($"ActiveBuffs ({ch.ActiveBuffs.Count}): [{string.Join(", ", ch.ActiveBuffs.Select(b => $"{b.Name}(chg={b.Charges},{(b.IsPermanent ? "perm" : $"{b.TimeLeft:F1}s")})"))}]");
        Console.WriteLine($"ActiveActionSkills ({ch.ActiveActionSkills?.Count ?? 0}): [{string.Join(", ", (ch.ActiveActionSkills ?? Array.Empty<string>()).Take(20))}]");
        return ch.HasData ? 0 : 1;
    }

    public static int RunBenchAndProbe(
        MemoryReader reader,
        nint gameStateSlot,
        nint inGameState,
        nint areaInstance,
        nint localPlayer)
    {
        var live = new Poe2Live(reader, gameStateSlot);
        var areaCode = live.AreaCode(areaInstance);
        live.Entities(areaInstance);
        live.Landmarks(areaInstance);
        live.TilePaths(areaInstance);
        live.ReadNpcDialog(inGameState);
        live.ReadResurrectDialog(inGameState, false);
        live.ReadModalOverlay(inGameState, areaCode);
        var progUi0 = live.ReadProgressionUi(inGameState);
        var invUi0 = live.ReadInventoryUi(inGameState);
        var pinv0 = live.ReadPersistentInventory(areaInstance);
        var ch0 = live.ReadCharacterMemory(localPlayer);
        live.ReadGroundLabels(inGameState);
        live.ReadQuests(inGameState, areaInstance);

        Console.WriteLine($"=== PER-TICK RPM BENCHMARK (10 steady-state ticks, area={areaCode}) ===");
        Console.WriteLine($"Gold(UI)={invUi0.Gold} InvOpen={invUi0.IsInventoryOpen} TreeOpen={progUi0.IsPassiveTreeOpen} UnspentPts={progUi0.UnspentPassivePoints} Bag={pinv0.OccupiedBagCells}/{pinv0.TotalBagCells}");
        Console.WriteLine($"Flasks: {string.Join(" | ", pinv0.FlaskItems.Select(f => $"{f.DisplayName} {f.CurrentCharges}/{f.MaxCharges} ({f.UsesRemaining} uses)"))}");
        Console.WriteLine($"Character: {ch0.Name} Lv{ch0.Level} Deployed={ch0.DeployedObjectCount} ActionSkills={ch0.ActiveActionSkills?.Count ?? 0}");

        var steps = new (string Name, Action Fn)[]
        {
            ("Entities", () => live.Entities(areaInstance)),
            ("ReadNpcDialog", () => live.ReadNpcDialog(inGameState)),
            ("ReadResurrectDialog", () => live.ReadResurrectDialog(inGameState, false)),
            ("ReadModalOverlay", () => live.ReadModalOverlay(inGameState, areaCode)),
            ("ReadProgressionUi", () => live.ReadProgressionUi(inGameState)),
            ("ReadInventoryUi", () => live.ReadInventoryUi(inGameState)),
            ("ReadPersistentInventory", () => live.ReadPersistentInventory(areaInstance)),
            ("ReadCharacterMemory", () => live.ReadCharacterMemory(localPlayer)),
            ("ReadGroundLabels", () => live.ReadGroundLabels(inGameState)),
            ("ReadQuests", () => live.ReadQuests(inGameState, areaInstance)),
        };

        const int iters = 10;
        long totalReads = 0;
        long totalBytes = 0;
        double totalMs = 0;
        foreach (var (name, fn) in steps)
        {
            long r0 = reader.ReadCount;
            long b0 = reader.BytesRead;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < iters; i++) fn();
            sw.Stop();
            double avgR = (reader.ReadCount - r0) / (double)iters;
            double avgKb = (reader.BytesRead - b0) / (double)iters / 1024.0;
            double avgMs = sw.Elapsed.TotalMilliseconds / iters;
            totalReads += (reader.ReadCount - r0) / iters;
            totalBytes += (reader.BytesRead - b0) / iters;
            totalMs += avgMs;
            Console.WriteLine($"  {name,-26} reads={avgR,7:F1}/tick  kb={avgKb,7:F1}KB  time={avgMs,6:F2}ms");
        }
        Console.WriteLine($"  {"TOTAL / TICK",-26} reads={totalReads,7}/tick  kb={totalBytes / 1024.0,7:F1}KB  time={totalMs,6:F2}ms");
        return 0;
    }

    public static int RunCombatStructsProbe(
        MemoryReader reader,
        nint gameStateSlot,
        nint inGameState,
        nint areaInstance,
        nint localPlayer)
    {
        var live = new Poe2Live(reader, gameStateSlot);
        var ch = live.ReadCharacterMemory(localPlayer);
        var skills = ch.ActorSkills ?? Array.Empty<MemoryActorSkillSnapshot>();
        var deployed = ch.DeployedObjects ?? Array.Empty<MemoryDeployedObjectSnapshot>();
        var hoveredItem = live.ReadHoveredUiItem(inGameState);
        var invUi = live.ReadInventoryUi(inGameState);

        Console.WriteLine($"=== ActorSkills ({skills.Count}) ===");
        foreach (var sk in skills)
            Console.WriteLine($"  id=0x{sk.SkillId:X4} lv={sk.Level} cast={sk.CastTimeMs}ms ge=\"{sk.GrantedEffectId}\" act=\"{sk.ActionType}\"");

        Console.WriteLine($"\n=== DeployedObjects ({deployed.Count}) ===");
        foreach (var dep in deployed)
            Console.WriteLine($"  skillId=0x{dep.SkillId:X4} ({dep.SkillName}) objId=0x{dep.ObjectId:X4} inst={dep.InstanceIndex}");

        Console.WriteLine($"\n=== HoveredUiItem ===");
        Console.WriteLine(hoveredItem is not null
            ? $"  \"{hoveredItem.DisplayName}\" ({hoveredItem.Rarity}) meta={hoveredItem.Metadata}"
            : "  none");

        Console.WriteLine($"\n=== VendorShopItems ({invUi.VendorShopItems?.Count ?? 0}) ===");
        if (invUi.VendorShopItems is { Count: > 0 } shop)
        {
            foreach (var it in shop.Take(10))
                Console.WriteLine($"  ({it.Col},{it.Row}) \"{it.MemoryItem?.DisplayName ?? it.Text}\" scroll={it.MemoryItem?.IsScrollOfWisdom ?? false} meta={it.MemoryItem?.Metadata ?? ""}");
        }
        return ch.HasData ? 0 : 1;
    }
}
