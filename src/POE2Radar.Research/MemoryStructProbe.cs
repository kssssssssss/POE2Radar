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

    public static int RunChestAndWorldMapProbe(
        MemoryReader reader,
        nint gameStateSlot,
        nint inGameState,
        nint areaInstance,
        nint localPlayer)
    {
        var live = new Poe2Live(reader, gameStateSlot);
        var ents = live.Entities(areaInstance);
        var byCat = ents.GroupBy(e => e.Category).Select(g => $"{g.Key}={g.Count()}");
        Console.WriteLine($"=== 1) ENTITIES & CHEST COMPONENT RAW BYTES (area={live.AreaCode(areaInstance)}, awake={ents.Count}: {string.Join(", ", byCat)}) ===");
        var chestAddrs = new List<(nint Addr, string Meta)>();
        foreach (var mapOff in new[] { Poe2.AreaInstance.AwakeEntities, Poe2.AreaInstance.SleepingEntities })
        {
            var head = ReadPtr(reader, areaInstance + mapOff);
            if (head == 0) continue;
            var root = ReadPtr(reader, head + Poe2.StdMapNode.Parent);
            var q = new Queue<nint>();
            var vis = new HashSet<nint>();
            q.Enqueue(root);
            while (q.Count > 0 && vis.Count < 4096)
            {
                var node = q.Dequeue();
                if (node == 0 || node == head || !vis.Add(node)) continue;
                var nbuf = new byte[0x30];
                if (reader.TryReadBytes(node, nbuf) < 0x30 || nbuf[Poe2.StdMapNode.IsNil] != 0) continue;
                q.Enqueue((nint)BitConverter.ToInt64(nbuf, Poe2.StdMapNode.Left));
                q.Enqueue((nint)BitConverter.ToInt64(nbuf, Poe2.StdMapNode.Right));
                var ent = (nint)BitConverter.ToInt64(nbuf, Poe2.StdMapNode.ValueEntityPtr);
                if (ent == 0) continue;
                var det = ReadPtr(reader, ent + Poe2.Entity.EntityDetailsPtr);
                var meta = det != 0 ? ReadWStr(reader, det + Poe2.EntityDetails.Name) : "";
                if (meta.Contains("/Chests/", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("Suppl", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("Crate", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("Barrel", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("Urn", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("Coffin", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("Sarcophagus", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("Cache", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("Breakable", StringComparison.OrdinalIgnoreCase))
                {
                    if (!meta.Contains("/Monsters/", StringComparison.OrdinalIgnoreCase))
                        chestAddrs.Add((ent, meta));
                }
            }
        }
        Console.WriteLine($"Matched chest/supply entities across Awake+Sleeping: {chestAddrs.Count}");
        foreach (var (entAddr, meta) in chestAddrs.Take(10))
        {
            Console.WriteLine($"ChestEntity addr=0x{entAddr:X} meta={meta}");
            var details = ReadPtr(reader, entAddr + Poe2.Entity.EntityDetailsPtr);
            var compArr = ReadPtr(reader, entAddr + Poe2.Entity.ComponentList);
            var compArrEnd = ReadPtr(reader, entAddr + Poe2.Entity.ComponentList + 8);
            var lookup = details != 0 ? ReadPtr(reader, details + Poe2.EntityDetails.ComponentLookUpPtr) : 0;
            if (lookup == 0 || compArr == 0) continue;
            var bFirst = ReadPtr(reader, lookup + Poe2.ComponentLookUp.NameAndIndexBucket);
            var bLast = ReadPtr(reader, lookup + Poe2.ComponentLookUp.NameAndIndexBucket + 8);
            var nEntries = (int)Math.Clamp(((long)bLast - (long)bFirst) / Poe2.ComponentLookUp.EntryStride, 0, 128);
            var compCount = (int)Math.Clamp(((long)compArrEnd - (long)compArr) / 8, 0, 128);
            nint chestPtr = 0;
            nint tgtPtr = 0;
            var names = new List<string>();
            for (int i = 0; i < nEntries; i++)
            {
                var nPtr = ReadPtr(reader, bFirst + i * Poe2.ComponentLookUp.EntryStride);
                reader.TryReadStruct<int>(bFirst + i * Poe2.ComponentLookUp.EntryStride + 8, out var idx);
                if (nPtr > 0x10000 && idx >= 0 && idx < compCount)
                {
                    var nm = ReadAscii(reader, nPtr, 48);
                    if (!string.IsNullOrEmpty(nm))
                    {
                        names.Add(nm);
                        if (nm == "Chest") chestPtr = ReadPtr(reader, compArr + idx * 8);
                        if (nm == "Targetable") tgtPtr = ReadPtr(reader, compArr + idx * 8);
                    }
                }
            }
            Console.WriteLine($"  Comps=[{string.Join(", ", names)}] Chest=0x{chestPtr:X} Tgt=0x{tgtPtr:X}");
            if (chestPtr != 0)
            {
                var buf = new byte[0x1A0];
                if (reader.TryReadBytes(chestPtr, buf) >= 0x180)
                {
                    for (int off = 0; off < 0x1A0; off += 16)
                    {
                        if (!buf.AsSpan(off, 16).ContainsAnyExcept((byte)0)) continue;
                        var hex = string.Join(" ", buf.Skip(off).Take(16).Select(b => b.ToString("X2")));
                        Console.WriteLine($"    +0x{off:X3}: {hex}");
                    }
                    foreach (var pOff in new[] { 0x10, 0x18, 0x20, 0x28, 0x158, 0x160 })
                    {
                        var p = (nint)BitConverter.ToInt64(buf, pOff);
                        if (p > 0x100000000 && p < 0x7FFFFFFFFFFF)
                        {
                            var sub = new byte[0x50];
                            if (reader.TryReadBytes(p, sub) >= 0x40)
                                Console.WriteLine($"    *[+0x{pOff:X3}]=0x{p:X}: {string.Join(" ", sub.Take(48).Select(b => b.ToString("X2")))}");
                        }
                    }
                }
            }
        }

        var ch = live.ReadCharacterMemory(localPlayer);
        var wpBits = new List<int>();
        for (int b = 0; b < ch.WaypointBitset.Length; b++)
            for (int bit = 0; bit < 8; bit++)
                if ((ch.WaypointBitset[b] & (1 << bit)) != 0) wpBits.Add(b * 8 + bit);
        var qBits = new List<int>();
        for (int b = 0; b < ch.QuestFlagBitset.Length; b++)
            for (int bit = 0; bit < 8; bit++)
                if ((ch.QuestFlagBitset[b] & (1 << bit)) != 0) qBits.Add(b * 8 + bit);
        Console.WriteLine($"\n=== 2) PROGRESS BITSETS ===");
        Console.WriteLine($"WaypointBits ({wpBits.Count}): [{string.Join(", ", wpBits)}]");
        Console.WriteLine($"QuestFlagBits ({qBits.Count} total, first 40): [{string.Join(", ", qBits.Take(40))}]");

        Console.WriteLine($"\n=== 3) UiRoot[23.0.0.2] ACT 1 MAP PINS ===");
        var uiRoot = ReadPtr(reader, inGameState + Poe2.InGameState.UiRoot);
        var rFirst = ReadPtr(reader, uiRoot + Poe2.UiElement.Children);
        var ws = ReadPtr(reader, rFirst + Poe2.UiElementTextAndRect.WorldScreenPanelIndex * 8);
        reader.TryReadStruct<uint>(ws + Poe2.UiElement.Flags, out var wsFlags);
        var wsVis = (wsFlags & (1u << Poe2.UiElement.FlagVisibleBit)) != 0;
        Console.WriteLine($"WorldScreen=0x{ws:X} vis={wsVis} flags=0x{wsFlags:X}");

        nint ChildAt(nint p, int idx)
        {
            if (p == 0) return 0;
            var a = ReadPtr(reader, p + Poe2.UiElement.Children);
            var b = ReadPtr(reader, p + Poe2.UiElement.Children + 8);
            var n = (int)Math.Clamp(((long)b - (long)a) / 8, 0, 512);
            return idx >= 0 && idx < n ? ReadPtr(reader, a + idx * 8) : 0;
        }
        int ChildCount(nint p)
        {
            if (p == 0) return 0;
            var a = ReadPtr(reader, p + Poe2.UiElement.Children);
            var b = ReadPtr(reader, p + Poe2.UiElement.Children + 8);
            return (int)Math.Clamp(((long)b - (long)a) / 8, 0, 512);
        }

        var mapControl = ChildAt(ws, 0);
        var act1Map = ChildAt(mapControl, 0);
        reader.TryReadStruct<float>(mapControl + Poe2.UiElementTextAndRect.PosX, out var mcx);
        reader.TryReadStruct<float>(mapControl + Poe2.UiElementTextAndRect.PosY, out var mcy);
        reader.TryReadStruct<float>(act1Map + Poe2.UiElementTextAndRect.PosX, out var amx);
        reader.TryReadStruct<float>(act1Map + Poe2.UiElementTextAndRect.PosY, out var amy);
        reader.TryReadStruct<float>(act1Map + Poe2.UiElementTextAndRect.Width, out var amw);
        reader.TryReadStruct<float>(act1Map + Poe2.UiElementTextAndRect.Height, out var amh);
        var pinContainer = ChildAt(act1Map, 2);
        reader.TryReadStruct<float>(pinContainer + Poe2.UiElementTextAndRect.PosX, out var pcx);
        reader.TryReadStruct<float>(pinContainer + Poe2.UiElementTextAndRect.PosY, out var pcy);
        Console.WriteLine($"map_control=({mcx:F1},{mcy:F1}) act1Map=({amx:F1},{amy:F1} {amw:F0}x{amh:F0}) pinCont=({pcx:F1},{pcy:F1}) kids={ChildCount(pinContainer)}");

        static bool IsAreaId(string s)
            => s.Length is >= 3 and <= 32 && (s.StartsWith("G1_") || s.StartsWith("G2_") || s.StartsWith("G3_") || s.StartsWith("C_G1_"));
        var areaPins = new List<(int Idx, nint Pin, nint DefPtr, nint AreaRow, string Code, string Name, float X, float Y, float W, float H, uint Flags, byte[] PinRaw, byte[] DefRaw, byte[] RowRaw)>();
        var wpSet = new HashSet<int>(wpBits);
        for (int i = 0; i < ChildCount(pinContainer); i++)
        {
            var pin = ChildAt(pinContainer, i);
            if (pin == 0) continue;
            var defPtr = ReadPtr(reader, pin + 0x2D8);
            var areaRow = ReadPtr(reader, pin + 0x2E8);
            if (areaRow == 0) continue;
            var codePtr = ReadPtr(reader, areaRow + 0x00);
            var namePtr = ReadPtr(reader, areaRow + 0x08);
            var code = codePtr != 0 ? ReadNullWStr(reader, codePtr, 40) : "";
            var name = namePtr != 0 ? ReadNullWStr(reader, namePtr, 48) : "";
            if (!IsAreaId(code)) continue;
            reader.TryReadStruct<float>(pin + Poe2.UiElementTextAndRect.PosX, out var px);
            reader.TryReadStruct<float>(pin + Poe2.UiElementTextAndRect.PosY, out var py);
            reader.TryReadStruct<float>(pin + Poe2.UiElementTextAndRect.Width, out var pw);
            reader.TryReadStruct<float>(pin + Poe2.UiElementTextAndRect.Height, out var ph);
            reader.TryReadStruct<uint>(pin + Poe2.UiElement.Flags, out var fl);
            var pinRaw = new byte[0x400]; reader.TryReadBytes(pin, pinRaw);
            var defRaw = new byte[0x120]; if (defPtr != 0) reader.TryReadBytes(defPtr, defRaw);
            var rowRaw = new byte[0x120]; reader.TryReadBytes(areaRow, rowRaw);
            var wpMatches = new List<string>();
            for (int o = 0; o < 0x100; o += 2)
            {
                int v16 = BitConverter.ToUInt16(rowRaw, o);
                if (wpSet.Contains(v16)) wpMatches.Add($"row+0x{o:X}={v16}");
            }
            for (int o = 0; o < 0x100; o += 2)
            {
                int v16 = BitConverter.ToUInt16(defRaw, o);
                if (wpSet.Contains(v16)) wpMatches.Add($"def+0x{o:X}={v16}");
            }
            var pState = new List<string>();
            for (int o = 0x2B0; o < 0x3D0; o += 4)
            {
                uint v = BitConverter.ToUInt32(pinRaw, o);
                if (v is >= 1 and <= 255) pState.Add($"+0x{o:X}={v}");
            }
            bool vis = (fl & (1u << Poe2.UiElement.FlagVisibleBit)) != 0;
            Console.WriteLine($"  pin[{i,3}] v={(vis?1:0)} {code,-9} \"{name,-8}\" rect=({px:F0},{py:F0} {pw:F0}x{ph:F0}) fl=0x{fl:X} wpMatch=[{string.Join(",", wpMatches.Take(6))}] pInt=[{string.Join(" ", pState.Take(10))}]");
            areaPins.Add((i, pin, defPtr, areaRow, code, name, px, py, pw, ph, fl, pinRaw, defRaw, rowRaw));
        }
        var wanted = new HashSet<string> { "G1_1", "G1_town", "G1_2", "G1_3", "G1_7", "G1_8", "G1_9", "G1_11", "G1_12", "G1_13_1", "G1_13_2", "G1_14", "G1_15" };
        var seen = new HashSet<string>();
        foreach (var p in areaPins)
        {
            if (p.Y < 0 || !wanted.Contains(p.Code) || !seen.Add(p.Code)) continue;
            var hex = string.Join(" ", p.RowRaw.Skip(0x10).Take(0x40).Select(b => b.ToString("X2")));
            bool clickable = (p.Flags & 0x08000000u) != 0;
            Console.WriteLine($"  ROW {p.Code,-8} clk={(clickable?1:0)} pin=({p.X:F0},{p.Y:F0}) +0x10..4F: {hex}");
        }
        var wm = live.ReadWorldMap(inGameState);
        Console.WriteLine($"\n=== 4) LIVE ReadWorldMap(): hasData={wm.HasData} open={wm.IsWorldScreenOpen} quests={wm.Quests.Count} (done={wm.CompletedQuestCount}) pins={wm.Pins.Count} (wpUnlocked={wm.UnlockedWaypointCount}) ===");
        foreach (var p in wm.Pins.Where(x => x.Act == 1))
            Console.WriteLine($"  PIN {p.AreaCode,-8} \"{p.AreaName,-8}\" town={p.IsTown} hasWp={p.HasWaypoint} unlocked={p.IsWaypointUnlocked} vis={p.IsVisible} rect=({p.AbsX:F0},{p.AbsY:F0} {p.Width:F0}x{p.Height:F0})");
        return 0;
    }

    public static int RunGroundEffectsProbe(
        MemoryReader reader,
        nint gameStateSlot,
        nint inGameState,
        nint areaInstance,
        nint localPlayer)
    {
        var live = new Poe2Live(reader, gameStateSlot);
        var area = live.AreaCode(areaInstance);
        var pGrid = live.PlayerGrid(localPlayer) ?? System.Numerics.Vector2.Zero;
        Console.WriteLine($"=== GROUND EFFECTS MEMORY PROBE (read-only) area={area} player=({pGrid.X:F1},{pGrid.Y:F1}) ai=0x{areaInstance:X} ===");

        var allCompHist = new Dictionary<string, int>(StringComparer.Ordinal);
        var interesting = new List<(string Map, uint Id, nint Addr, string Meta, float X, float Y, List<(string Name, nint Ptr)> Comps)>();

        void ScanMap(string mapName, int mapOff)
        {
            var head = ReadPtr(reader, areaInstance + mapOff);
            reader.TryReadStruct<int>(areaInstance + mapOff + 8, out var mapSize);
            Console.WriteLine($"  Map {mapName} (+0x{mapOff:X}): head=0x{head:X} size={mapSize}");
            if (head == 0) return;
            var root = ReadPtr(reader, head + Poe2.StdMapNode.Parent);
            var q = new Queue<nint>();
            var vis = new HashSet<nint>();
            q.Enqueue(root);
            while (q.Count > 0 && vis.Count < 8192)
            {
                var node = q.Dequeue();
                if (node == 0 || node == head || !vis.Add(node)) continue;
                var nbuf = new byte[0x30];
                if (reader.TryReadBytes(node, nbuf) < 0x30 || nbuf[Poe2.StdMapNode.IsNil] != 0) continue;
                q.Enqueue((nint)BitConverter.ToInt64(nbuf, Poe2.StdMapNode.Left));
                q.Enqueue((nint)BitConverter.ToInt64(nbuf, Poe2.StdMapNode.Right));
                var id = BitConverter.ToUInt32(nbuf, Poe2.StdMapNode.KeyId);
                var ent = (nint)BitConverter.ToInt64(nbuf, Poe2.StdMapNode.ValueEntityPtr);
                if (ent == 0) continue;

                var det = ReadPtr(reader, ent + Poe2.Entity.EntityDetailsPtr);
                var meta = det != 0 ? ReadWStr(reader, det + Poe2.EntityDetails.Name) : "";
                var comps = ReadEntityComponents(reader, ent);
                foreach (var (cn, _) in comps)
                    allCompHist[cn] = allCompHist.GetValueOrDefault(cn) + 1;

                bool hasGroundComp = comps.Any(c =>
                    c.Name.Contains("Ground", StringComparison.OrdinalIgnoreCase)
                    || c.Name.Contains("Effect", StringComparison.OrdinalIgnoreCase)
                    || c.Name.Contains("Fire", StringComparison.OrdinalIgnoreCase)
                    || c.Name.Contains("Sector", StringComparison.OrdinalIgnoreCase)
                    || c.Name.Contains("ControlZone", StringComparison.OrdinalIgnoreCase)
                    || c.Name.Contains("Shape", StringComparison.OrdinalIgnoreCase)
                    || c.Name.Contains("TriggerableBlockage", StringComparison.OrdinalIgnoreCase));
                bool metaMatch = meta.Contains("GroundFire", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("FlameWall", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("ForsakenSon", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("ground_effects", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("Effects/Effect", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("PermanentEffect", StringComparison.OrdinalIgnoreCase);
                if (hasGroundComp || metaMatch)
                {
                    float gx = 0, gy = 0;
                    var rend = comps.FirstOrDefault(c => c.Name == "Render").Ptr;
                    if (rend != 0 && reader.TryReadStruct<System.Numerics.Vector3>(rend + Poe2.Render.CurrentWorldPosition, out var wp))
                    {
                        gx = wp.X / Poe2.WorldToGridRatio;
                        gy = wp.Y / Poe2.WorldToGridRatio;
                    }
                    interesting.Add((mapName, id, ent, meta, gx, gy, comps));
                }
            }
        }

        ScanMap("Awake", Poe2.AreaInstance.AwakeEntities);
        ScanMap("Sleeping", Poe2.AreaInstance.SleepingEntities);

        Console.WriteLine($"\n=== 1) ALL COMPONENT NAMES SEEN ({allCompHist.Count}) ===");
        foreach (var kv in allCompHist.OrderByDescending(x => x.Value))
            Console.WriteLine($"  {kv.Key,-32} count={kv.Value}");

        Console.WriteLine($"\n=== 2) MATCHED GROUND/EFFECT ENTITIES ({interesting.Count}) ===");
        var printedPerMeta = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var it in interesting)
        {
            var cnt = printedPerMeta.GetValueOrDefault(it.Meta);
            int limit = it.Meta.Contains("GroundFire", StringComparison.OrdinalIgnoreCase)
                || it.Meta.Contains("FlameWall", StringComparison.OrdinalIgnoreCase)
                || it.Meta.Contains("ForsakenSon", StringComparison.OrdinalIgnoreCase) ? 6 : 2;
            if (cnt >= limit) continue;
            printedPerMeta[it.Meta] = cnt + 1;
            var dist = MathF.Sqrt((it.X - pGrid.X) * (it.X - pGrid.X) + (it.Y - pGrid.Y) * (it.Y - pGrid.Y));
            Console.WriteLine($"  [{it.Map}] id=0x{it.Id:X} pos=({it.X:F1},{it.Y:F1}) d={dist:F1} meta={it.Meta}");
            Console.WriteLine($"    comps=[{string.Join(", ", it.Comps.Select(c => $"{c.Name}@0x{c.Ptr:X}"))}]");
            foreach (var (cname, cptr) in it.Comps)
            {
                if (cname is "Render" or "Positioned" or "Monster" or "Life" or "Actor" or "Targetable" or "Pathfinding" or "ClientAnimationController" or "Animated" or "ObjectMagicProperties")
                {
                    if (cname != "Positioned" || !it.Meta.Contains("GroundFire", StringComparison.OrdinalIgnoreCase))
                        continue;
                }
                DumpComponentFields(reader, cname, cptr, 0x160);
            }
        }

        // 3) Snapshot AreaInstance [0x000..0x2000) for StdVectors and StdMaps, wait 4s, diff!
        Console.WriteLine("\n=== 3) AreaInstance [0x000..0x2000) CONTAINERS & 4s DIFF ===");
        var snap0 = ScanAreaContainers(reader, areaInstance, 0x2000);
        // Also snapshot the 4 2.28MB terrain layers inside the boss arena window around player
        var layerOffs = new[] { 0xA10, 0xA28, 0xA40, 0xA58 };
        byte[][]? layers0 = ReadTerrainLayerCopies(reader, areaInstance, layerOffs);
        System.Threading.Thread.Sleep(4000);
        var snap1 = ScanAreaContainers(reader, areaInstance, 0x2000);
        byte[][]? layers1 = ReadTerrainLayerCopies(reader, areaInstance, layerOffs);
        foreach (var kv in snap1.OrderBy(k => k.Key))
        {
            var had0 = snap0.TryGetValue(kv.Key, out var v0);
            var changed = !had0 || v0 != kv.Value;
            if (changed || (kv.Key >= 0x700 && kv.Key <= 0xC00))
                Console.WriteLine($"  +0x{kv.Key:X3} {(changed ? "[CHG]" : "     ")} {kv.Value}{(changed && had0 ? $" (was {v0})" : "")}");
        }
        Console.WriteLine("\n=== 3b) TERRAIN 4 LAYERS 4s BYTE DIFF ===");
        if (layers0 is not null && layers1 is not null)
        {
            for (int li = 0; li < layerOffs.Length; li++)
            {
                var a = layers0[li]; var b = layers1[li];
                int diffCnt = 0;
                int firstIdx = -1;
                int len = Math.Min(a.Length, b.Length);
                for (int i = 0; i < len; i++)
                {
                    if (a[i] != b[i]) { if (firstIdx < 0) firstIdx = i; diffCnt++; }
                }
                Console.WriteLine($"  Layer +0x{layerOffs[li]:X3} (len={len}): changedBytes={diffCnt}{(firstIdx >= 0 ? $" first@{firstIdx} (0x{a[firstIdx]:X2}->0x{b[firstIdx]:X2})" : "")}");
            }
        }

        // 4) Dump TerrainMetadata (+0x940 .. +0xA60) raw 8-byte slots
        Console.WriteLine("\n=== 4) TerrainMetadata (+0x940..+0xA60) ===");
        var tbuf = new byte[0x120];
        if (reader.TryReadBytes(areaInstance + Poe2.AreaInstance.TerrainMetadata, tbuf) >= 0x120)
        {
            for (int off = 0; off < 0x120; off += 8)
            {
                long qv = BitConverter.ToInt64(tbuf, off);
                int i0 = BitConverter.ToInt32(tbuf, off);
                int i1 = BitConverter.ToInt32(tbuf, off + 4);
                if (qv != 0)
                    Console.WriteLine($"  +0x{off:X3} (ai+0x{Poe2.AreaInstance.TerrainMetadata + off:X3}): q=0x{qv:X16} i=({i0},{i1})");
            }
        }

        return 0;
    }

    public static int RunBossDeepProbe(
        MemoryReader reader,
        nint gameStateSlot,
        nint inGameState,
        nint areaInstance,
        nint localPlayer,
        int durationSec = 14)
    {
        var live = new Poe2Live(reader, gameStateSlot);
        var area = live.AreaCode(areaInstance);
        Console.WriteLine($"=== BOSS DEEP MEMORY PROBE (read-only) area={area} dur={durationSec}s ai=0x{areaInstance:X} ===");

        // Helper: find primary boss entity (ForsakenSon or highest-HP unique monster with Actor)
        (uint Id, nint Ent, string Meta, List<(string Name, nint Ptr)> Comps)? FindBoss()
        {
            var head = ReadPtr(reader, areaInstance + Poe2.AreaInstance.AwakeEntities);
            if (head == 0) return null;
            var root = ReadPtr(reader, head + Poe2.StdMapNode.Parent);
            var q = new Queue<nint>();
            var vis = new HashSet<nint>();
            q.Enqueue(root);
            (uint Id, nint Ent, string Meta, List<(string Name, nint Ptr)> Comps)? best = null;
            while (q.Count > 0 && vis.Count < 4096)
            {
                var node = q.Dequeue();
                if (node == 0 || node == head || !vis.Add(node)) continue;
                var nbuf = new byte[0x30];
                if (reader.TryReadBytes(node, nbuf) < 0x30 || nbuf[Poe2.StdMapNode.IsNil] != 0) continue;
                q.Enqueue((nint)BitConverter.ToInt64(nbuf, Poe2.StdMapNode.Left));
                q.Enqueue((nint)BitConverter.ToInt64(nbuf, Poe2.StdMapNode.Right));
                var id = BitConverter.ToUInt32(nbuf, Poe2.StdMapNode.KeyId);
                var ent = (nint)BitConverter.ToInt64(nbuf, Poe2.StdMapNode.ValueEntityPtr);
                if (ent == 0) continue;
                var det = ReadPtr(reader, ent + Poe2.Entity.EntityDetailsPtr);
                var meta = det != 0 ? ReadWStr(reader, det + Poe2.EntityDetails.Name) : "";
                if (!meta.Contains("Act2/ForsakenSon", StringComparison.OrdinalIgnoreCase)
                    && !meta.Contains("MastodonBoss", StringComparison.OrdinalIgnoreCase)
                    && !meta.Contains("NecromancerBoss", StringComparison.OrdinalIgnoreCase))
                    continue;
                var comps = ReadEntityComponents(reader, ent);
                if (comps.Any(c => c.Name == "Actor"))
                {
                    best = (id, ent, meta, comps);
                    if (meta.Contains("Act2/ForsakenSon", StringComparison.OrdinalIgnoreCase))
                        return best;
                }
            }
            return best;
        }

        var boss = FindBoss();
        if (boss is null)
        {
            Console.WriteLine("Boss entity not found in AwakeEntities.");
            return 1;
        }
        var actorPtr = boss.Value.Comps.FirstOrDefault(c => c.Name == "Actor").Ptr;
        var posPtr = boss.Value.Comps.FirstOrDefault(c => c.Name == "Positioned").Ptr;
        var renderPtr = boss.Value.Comps.FirstOrDefault(c => c.Name == "Render").Ptr;
        Console.WriteLine($"Found Boss id=0x{boss.Value.Id:X} meta={boss.Value.Meta} ent=0x{boss.Value.Ent:X} actor=0x{actorPtr:X} pos=0x{posPtr:X}");

        // 1) Dump ActorSkillsVec (+0xB28)
        Console.WriteLine("\n=== 1) BOSS ACTOR SKILLS (+0xB28) ===");
        var skFirst = ReadPtr(reader, actorPtr + Poe2.ActorComponent.ActorSkillsVec);
        var skLast = ReadPtr(reader, actorPtr + Poe2.ActorComponent.ActorSkillsVec + 8);
        var skCount = (int)Math.Clamp(((long)skLast - (long)skFirst) / Poe2.ActorComponent.ActorSkillStride, 0, 128);
        Console.WriteLine($"ActorSkillsVec: first=0x{skFirst:X} last=0x{skLast:X} count={skCount}");
        var skillNames = new Dictionary<int, string>();
        var skillByPtr = new Dictionary<nint, string>();
        for (int i = 0; i < skCount; i++)
        {
            var entryPtr = ReadPtr(reader, skFirst + i * Poe2.ActorComponent.ActorSkillStride);
            if (entryPtr < 0x10000) continue;
            reader.TryReadStruct<ushort>(entryPtr + Poe2.ActorComponent.ActorSkillId, out var sid);
            var actTypeRow = ReadPtr(reader, entryPtr + Poe2.ActorComponent.ActorSkillActionTypePtr);
            var actTypeNamePtr = actTypeRow > 0x10000 ? ReadPtr(reader, actTypeRow) : 0;
            var actTypeName = actTypeNamePtr > 0x10000 ? ReadNullWStr(reader, actTypeNamePtr, 64) : "";
            var geDetails = ReadPtr(reader, entryPtr + Poe2.ActorComponent.ActorSkillGeDetailsPtr);
            int castMs = 0;
            if (geDetails > 0x10000)
                reader.TryReadStruct<int>(geDetails + Poe2.ActorComponent.GeDetailsCastTimeMs, out castMs);
            var gepl = ReadPtr(reader, entryPtr + Poe2.ActorComponent.ActorSkillGeplPtr);
            var geRow = gepl > 0x10000 ? ReadPtr(reader, gepl + Poe2.ActorComponent.GeplGrantedEffectPtr) : 0;
            var geNamePtr = geRow > 0x10000 ? ReadPtr(reader, geRow) : 0;
            var geName = geNamePtr > 0x10000 ? ReadNullWStr(reader, geNamePtr, 64) : "";
            Console.WriteLine($"  [{i,2}] ptr=0x{entryPtr:X} skillId={sid,-6} castMs={castMs,-5} actType=\"{actTypeName}\" ge=\"{geName}\"");
            var label = !string.IsNullOrEmpty(geName) ? geName : actTypeName;
            skillByPtr[entryPtr] = label;
            if (sid > 0 && !skillNames.ContainsKey(sid))
                skillNames[sid] = label;
        }

        // 2) Inspect AreaInstance +0x088 and +0xB10 containers
        Console.WriteLine("\n=== 2) AreaInstance +0x088 & +0xB10 SNAPSHOT ===");
        void DumpVec(string label, int aiOff, int maxBytes)
        {
            var a = ReadPtr(reader, areaInstance + aiOff);
            var b = ReadPtr(reader, areaInstance + aiOff + 8);
            long len = (long)b - (long)a;
            Console.WriteLine($"  {label} (+0x{aiOff:X3}): first=0x{a:X} bytes={len}");
            if (a > 0x10000 && len > 0)
            {
                int rd = (int)Math.Min(len, maxBytes);
                var buf = new byte[rd];
                reader.TryReadBytes(a, buf);
                for (int off = 0; off + 8 <= rd; off += 8)
                {
                    long qv = BitConverter.ToInt64(buf, off);
                    int i0 = BitConverter.ToInt32(buf, off);
                    int i1 = BitConverter.ToInt32(buf, off + 4);
                    float f0 = BitConverter.ToSingle(buf, off);
                    float f1 = BitConverter.ToSingle(buf, off + 4);
                    Console.WriteLine($"    +0x{off:X3}: q=0x{qv:X16} i=({i0},{i1}) f=({f0:F2},{f1:F2})");
                }
            }
        }
        DumpVec("ai+0x088", 0x088, 128);
        DumpVec("ai+0xB10", 0xB10, 128);

        // 3) 20Hz live capture of Boss Actor + Positioned + rotation scan + HP drops
        Console.WriteLine($"\n=== 3) {durationSec}s 20Hz LIVE BOSS ACTION & ROTATION PROBE ===");
        int ticks = Math.Clamp(durationSec * 20, 20, 400);
        const int posSize = 0x300;
        const int actSize = 0x300;
        var posHist = new List<(int Ms, float IdealAngle, byte[] Buf)>();
        var seenActPtrs = new HashSet<nint>();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int prevHp = -1;
        string prevSummary = "";
        for (int t = 0; t < ticks; t++)
        {
            int ms = (int)sw.ElapsedMilliseconds;
            var pGrid = live.PlayerGrid(localPlayer) ?? System.Numerics.Vector2.Zero;
            var vit = live.PlayerVitals(localPlayer);
            int curHp = vit?.HpCur ?? 0;
            System.Numerics.Vector3 bWorld = default;
            if (renderPtr > 0x10000)
                reader.TryReadStruct<System.Numerics.Vector3>(renderPtr + Poe2.Render.CurrentWorldPosition, out bWorld);
            float bx = bWorld.X / Poe2.WorldToGridRatio;
            float by = bWorld.Y / Poe2.WorldToGridRatio;
            float bd = MathF.Sqrt((pGrid.X - bx) * (pGrid.X - bx) + (pGrid.Y - by) * (pGrid.Y - by));
            float idealAng = MathF.Atan2(pGrid.Y - by, pGrid.X - bx);

            var pBuf = new byte[posSize];
            var aBuf = new byte[actSize];
            reader.TryReadBytes(posPtr, pBuf);
            reader.TryReadBytes(actorPtr, aBuf);
            posHist.Add((ms, idealAng, pBuf));

            uint actFlags = BitConverter.ToUInt32(aBuf, Poe2.ActorComponent.ActionFlags);
            uint actSeq = BitConverter.ToUInt32(aBuf, Poe2.ActorComponent.ActionSeq);
            float actEl = BitConverter.ToSingle(aBuf, Poe2.ActorComponent.ElapsedSec);
            ushort actSk = BitConverter.ToUInt16(aBuf, Poe2.ActorComponent.SkillId);
            nint curActPtr = (nint)BitConverter.ToInt64(aBuf, 0x260);
            nint curActPtr250 = (nint)BitConverter.ToInt64(aBuf, 0x250);
            float posDur = BitConverter.ToSingle(pBuf, 0x280);
            float posEl = BitConverter.ToSingle(pBuf, 0x28C);
            float posProg = BitConverter.ToSingle(pBuf, 0x298);
            float posRot1E8 = BitConverter.ToSingle(pBuf, Poe2.Positioned.Rotation);

            string matchedSkill = "";
            // Check EVERY 8-byte slot in Actor [0x000..0x300) for a direct pointer or 1-hop pointer to ActorSkill*!
            for (int ao = 0x10; ao + 8 <= actSize; ao += 8)
            {
                nint ap = (nint)BitConverter.ToInt64(aBuf, ao);
                if (ap > 0x10000 && skillByPtr.TryGetValue(ap, out var directNm))
                    matchedSkill += $" [A+0x{ao:X}={directNm}]";
            }
            if (curActPtr > 0x10000 && curActPtr < 0x7FFFFFFFFFFFL)
            {
                var cb = new byte[0xA0];
                if (reader.TryReadBytes(curActPtr, cb) >= 0x60)
                {
                    for (int o = 0; o < 0xA0; o += 8)
                    {
                        nint sub = (nint)BitConverter.ToInt64(cb, o);
                        if (sub > 0x10000 && skillByPtr.TryGetValue(sub, out var sname))
                            matchedSkill += $" [*260+0x{o:X}={sname}]";
                    }
                    // Look for grid/world coords near Player or Boss inside *Actor+0x260
                    string coordsFound = "";
                    for (int o = 0; o + 8 <= 0xA0; o += 4)
                    {
                        int gx = BitConverter.ToInt32(cb, o);
                        int gy = BitConverter.ToInt32(cb, o + 4);
                        if (gx >= 950 && gx <= 1220 && gy >= 1980 && gy <= 2250)
                            coordsFound += $" i@+0x{o:X}=({gx},{gy})";
                        float fx = BitConverter.ToSingle(cb, o);
                        float fy = BitConverter.ToSingle(cb, o + 4);
                        if (fx >= 950f && fx <= 1220f && fy >= 1980f && fy <= 2250f)
                            coordsFound += $" fg@+0x{o:X}=({fx:F0},{fy:F0})";
                        if (fx >= 10000f && fx <= 14000f && fy >= 21000f && fy <= 25000f)
                            coordsFound += $" fw@+0x{o:X}=({fx / Poe2.WorldToGridRatio:F0},{fy / Poe2.WorldToGridRatio:F0})";
                    }
                    if (!string.IsNullOrEmpty(coordsFound))
                        matchedSkill += $" DST({coordsFound.Trim()})";
                    if (seenActPtrs.Add(curActPtr))
                    {
                        var hexParts = new List<string>();
                        for (int o = 0; o < 0xA0; o += 4)
                        {
                            int iv = BitConverter.ToInt32(cb, o);
                            float fv = BitConverter.ToSingle(cb, o);
                            if (iv == 0) continue;
                            if (o % 8 == 0)
                            {
                                long qv = BitConverter.ToInt64(cb, o);
                                if (qv > 0x10000000000L && qv < 0x7FFFFFFFFFFFL)
                                {
                                    string tag = skillByPtr.TryGetValue((nint)qv, out var sn) ? $"({sn})" : "";
                                    hexParts.Add($"+0x{o:X2}=0x{qv:X}{tag}");
                                    o += 4;
                                    continue;
                                }
                            }
                            hexParts.Add($"+0x{o:X2}=i:{iv}/f:{fv:F2}");
                        }
                        Console.WriteLine($"  [NEW *Actor+0x260=0x{curActPtr:X}] {string.Join(" ", hexParts)}");
                    }
                }
            }
            if (curActPtr250 > 0x10000 && curActPtr250 < 0x7FFFFFFFFFFFL && seenActPtrs.Add(curActPtr250))
            {
                var cb = new byte[0xA0];
                if (reader.TryReadBytes(curActPtr250, cb) >= 0x60)
                {
                    var hexParts = new List<string>();
                    for (int o = 0; o < 0xA0; o += 4)
                    {
                        int iv = BitConverter.ToInt32(cb, o);
                        if (iv == 0) continue;
                        if (o % 8 == 0)
                        {
                            long qv = BitConverter.ToInt64(cb, o);
                            if (qv > 0x10000000000L && qv < 0x7FFFFFFFFFFFL)
                            {
                                string tag = skillByPtr.TryGetValue((nint)qv, out var sn) ? $"({sn})" : "";
                                hexParts.Add($"+0x{o:X2}=0x{qv:X}{tag}");
                                o += 4;
                                continue;
                            }
                        }
                        hexParts.Add($"+0x{o:X2}=i:{iv}");
                    }
                    Console.WriteLine($"  [NEW *Actor+0x250=0x{curActPtr250:X}] {string.Join(" ", hexParts)}");
                }
            }

            bool hpDropped = prevHp > 0 && curHp < prevHp - 15;
            string skTag = skillNames.TryGetValue(actSk, out var nm) ? $"{actSk}({nm})" : $"{actSk}";
            string summary = $"fl=0x{actFlags:X} seq=0x{actSeq:X} sk={skTag} ptr260=0x{curActPtr:X} dur={posDur:F2}{matchedSkill}";
            if (summary != prevSummary || hpDropped || t % 4 == 0)
            {
                string hpNote = hpDropped ? $" ***HP_DROP {prevHp}->{curHp} (-{prevHp - curHp})***" : "";
                Console.WriteLine($"  t={ms,5}ms P({pGrid.X:F0},{pGrid.Y:F0}) B({bx:F0},{by:F0}) bd={bd:F1} ang={idealAng:F2} | fl=0x{actFlags:X} sk={skTag} aEl={actEl:F2} | pDur={posDur:F2} pEl={posEl:F2} pPr={posProg:F2}{matchedSkill}{hpNote}");
                prevSummary = summary;
            }
            prevHp = curHp;
            System.Threading.Thread.Sleep(50);
        }

        // 4) Scan Positioned [0x000..0x300) for float offsets that vary in [-6.3..6.3] and correlate with atan2(P-B)!
        Console.WriteLine("\n=== 4) POSITIONED ROTATION CANDIDATE SCAN ===");
        for (int off = 0x10; off + 4 <= posSize; off += 4)
        {
            int changes = 0;
            float minV = float.MaxValue, maxV = float.MinValue;
            float prevV = BitConverter.ToSingle(posHist[0].Buf, off);
            bool allFiniteInRange = true;
            double cosSum = 0;
            int validAngCnt = 0;
            var samples = new List<string>();
            for (int k = 0; k < posHist.Count; k++)
            {
                float v = BitConverter.ToSingle(posHist[k].Buf, off);
                if (!float.IsFinite(v) || MathF.Abs(v) > 6.5f) { allFiniteInRange = false; break; }
                if (v < minV) minV = v;
                if (v > maxV) maxV = v;
                if (k > 0 && MathF.Abs(v - prevV) > 0.01f)
                {
                    changes++;
                    if (samples.Count < 8) samples.Add($"{v:F2}(ideal={posHist[k].IdealAngle:F2})");
                }
                prevV = v;
                // Check angle alignment (allowing constant offset or sign flip)
                cosSum += Math.Cos(v - posHist[k].IdealAngle);
                validAngCnt++;
            }
            if (allFiniteInRange && changes >= 3)
            {
                double meanCos = validAngCnt > 0 ? cosSum / validAngCnt : 0;
                Console.WriteLine($"  pos+0x{off:X3}: chg={changes,3} range=[{minV:F2},{maxV:F2}] meanCos(v-ideal)={meanCos:F2} samples=[{string.Join(", ", samples)}]");
            }
        }

        Console.WriteLine("\n=== 5) AreaInstance +0x088 & +0xB10 AFTER FIGHT ===");
        DumpVec("ai+0x088", 0x088, 128);
        DumpVec("ai+0xB10", 0xB10, 128);
        return 0;
    }

    private static List<(string Name, nint Ptr)> ReadEntityComponents(MemoryReader reader, nint entAddr)
    {
        var list = new List<(string, nint)>();
        var details = ReadPtr(reader, entAddr + Poe2.Entity.EntityDetailsPtr);
        var compArr = ReadPtr(reader, entAddr + Poe2.Entity.ComponentList);
        var compArrEnd = ReadPtr(reader, entAddr + Poe2.Entity.ComponentList + 8);
        var lookup = details != 0 ? ReadPtr(reader, details + Poe2.EntityDetails.ComponentLookUpPtr) : 0;
        if (lookup == 0 || compArr == 0) return list;
        var bFirst = ReadPtr(reader, lookup + Poe2.ComponentLookUp.NameAndIndexBucket);
        var bLast = ReadPtr(reader, lookup + Poe2.ComponentLookUp.NameAndIndexBucket + 8);
        var nEntries = (int)Math.Clamp(((long)bLast - (long)bFirst) / Poe2.ComponentLookUp.EntryStride, 0, 128);
        var compCount = (int)Math.Clamp(((long)compArrEnd - (long)compArr) / 8, 0, 128);
        for (int i = 0; i < nEntries; i++)
        {
            var nPtr = ReadPtr(reader, bFirst + i * Poe2.ComponentLookUp.EntryStride);
            reader.TryReadStruct<int>(bFirst + i * Poe2.ComponentLookUp.EntryStride + 8, out var idx);
            if (nPtr > 0x10000 && idx >= 0 && idx < compCount)
            {
                var nm = ReadAscii(reader, nPtr, 48);
                if (!string.IsNullOrEmpty(nm))
                    list.Add((nm, ReadPtr(reader, compArr + idx * 8)));
            }
        }
        return list;
    }

    private static void DumpComponentFields(MemoryReader reader, string cname, nint cptr, int size)
    {
        if (cptr < 0x10000) return;
        var buf = new byte[size];
        int n = reader.TryReadBytes(cptr, buf);
        if (n < 16) return;
        var parts = new List<string>();
        for (int off = 0x10; off + 8 <= n; off += 4)
        {
            int iv = BitConverter.ToInt32(buf, off);
            float fv = BitConverter.ToSingle(buf, off);
            if (iv == 0) continue;
            if (off % 8 == 0)
            {
                long qv = BitConverter.ToInt64(buf, off);
                if (qv > 0x10000000000L && qv < 0x7FFFFFFFFFFFL)
                {
                    parts.Add($"+0x{off:X2}=ptr(0x{qv:X})");
                    off += 4;
                    continue;
                }
            }
            if (float.IsFinite(fv) && MathF.Abs(fv) is >= 0.01f and <= 100000f)
                parts.Add($"+0x{off:X2}=f:{fv:F2}/i:{iv}");
            else if (iv is >= -100000 and <= 100000)
                parts.Add($"+0x{off:X2}=i:{iv}");
        }
        Console.WriteLine($"      [{cname}] {string.Join(" ", parts.Take(24))}");
    }

    private static byte[][] ReadTerrainLayerCopies(MemoryReader reader, nint ai, int[] offs)
    {
        var outArr = new byte[offs.Length][];
        for (int i = 0; i < offs.Length; i++)
        {
            var first = ReadPtr(reader, ai + offs[i]);
            var last = ReadPtr(reader, ai + offs[i] + 8);
            long len = (long)last - (long)first;
            if (first > 0x10000 && len > 0 && len <= 8 * 1024 * 1024)
            {
                var buf = new byte[len];
                reader.TryReadBytes(first, buf);
                outArr[i] = buf;
            }
            else
            {
                outArr[i] = Array.Empty<byte>();
            }
        }
        return outArr;
    }

    private static Dictionary<int, string> ScanAreaContainers(MemoryReader reader, nint ai, int maxOff)
    {
        var res = new Dictionary<int, string>();
        var buf = new byte[maxOff];
        if (reader.TryReadBytes(ai, buf) < maxOff) return res;
        for (int off = 0; off + 24 <= maxOff; off += 8)
        {
            long a = BitConverter.ToInt64(buf, off);
            long b = BitConverter.ToInt64(buf, off + 8);
            long c = BitConverter.ToInt64(buf, off + 16);
            // StdVector<T>: a,b,c are valid user heap ptrs with a < b <= c and (b-a) <= 16MB
            if (a > 0x10000000000L && a < 0x7FFFFFFFFFFFL
                && b > a && b < 0x7FFFFFFFFFFFL
                && c >= b && c < 0x7FFFFFFFFFFFL
                && (b - a) <= 16 * 1024 * 1024 && (c - a) <= 32 * 1024 * 1024)
            {
                res[off] = $"Vec(first=0x{a:X},bytes={b - a},cap={c - a})";
            }
            // StdMap: head ptr + int size in [1..50000]
            else if (a > 0x10000000000L && a < 0x7FFFFFFFFFFFL)
            {
                int sz = BitConverter.ToInt32(buf, off + 8);
                int pad = BitConverter.ToInt32(buf, off + 12);
                if (sz >= 1 && sz <= 50000 && pad == 0)
                    res[off] = $"Map?(head=0x{a:X},sz={sz})";
            }
        }
        return res;
    }

    private static string ReadNullWStr(MemoryReader r, nint addr, int maxChars)
    {
        var buf = new byte[maxChars * 2];
        int n = r.TryReadBytes(addr, buf);
        if (n < 4) return "";
        int chars = n / 2;
        int end = 0;
        for (; end < chars; end++)
        {
            ushort ch = BitConverter.ToUInt16(buf, end * 2);
            if (ch == 0) break;
            if (ch < 0x20 || ch == 0xFFFF || (ch >= 0xD800 && ch <= 0xDFFF)) return "";
        }
        return end >= 2 ? System.Text.Encoding.Unicode.GetString(buf, 0, end * 2) : "";
    }

    private static nint ReadPtr(MemoryReader r, nint addr)
        => addr > 0x10000 && r.TryReadStruct<nint>(addr, out var v) ? v : 0;

    private static string ReadAscii(MemoryReader r, nint addr, int maxLen)
    {
        var buf = new byte[maxLen];
        int n = r.TryReadBytes(addr, buf);
        if (n <= 0) return "";
        int end = Array.IndexOf(buf, (byte)0, 0, n);
        return System.Text.Encoding.ASCII.GetString(buf, 0, end >= 0 ? end : n);
    }

    private static string ReadWStr(MemoryReader r, nint addr)
    {
        var buf = new byte[32];
        if (r.TryReadBytes(addr, buf) < 32) return "";
        var len = BitConverter.ToUInt64(buf, 16);
        var cap = BitConverter.ToUInt64(buf, 24);
        if (len == 0 || len > 256 || cap < len || cap > 4096) return "";
        byte[] raw;
        if (cap >= 8)
        {
            var ptr = (nint)BitConverter.ToInt64(buf, 0);
            raw = new byte[len * 2];
            if (r.TryReadBytes(ptr, raw) < raw.Length) return "";
        }
        else
        {
            raw = buf[..(int)(len * 2)];
        }
        return System.Text.Encoding.Unicode.GetString(raw).TrimEnd('\0');
    }
}
