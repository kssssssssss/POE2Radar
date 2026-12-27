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
