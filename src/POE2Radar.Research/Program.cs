using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using POE2Radar.Core;
using POE2Radar.Core.Game;

// POE2Radar.Research — dev-time offset discovery / validation harness.
//
// There is no POEMCP-style oracle for PoE2, so validation here is manual + value-scan based:
//   --hp <N> [--mana <N>]   value-scan for the Life component, then back-walk to IngameData
//                           and dump the resolved chain so offsets can be checked by hand.
//   --dump <hexAddr> [len]  hex-dump a memory region (default 256 bytes) for manual inspection.
//   --aob                   scan for IngameState via the committed AOB patterns (if any).
//
// As PoE2 offsets get discovered, build this out into a per-patch sweep (see CLAUDE.md).

Console.WriteLine("POE2Radar.Research");
Console.WriteLine("==================");

if (args.Length == 0 || HasFlag(args, "--help") || HasFlag(args, "-h"))
{
    PrintUsage();
    return 0;
}

using var process = ProcessHandle.AttachToPoE();
if (process is null)
{
    Console.Error.WriteLine("PoE2 not running (no matching process found).");
    return 1;
}
Console.WriteLine($"Attached to {process.ProcessName} (PID {process.ProcessId})");
Console.WriteLine($"Main module base: 0x{process.MainModuleBase:X16}  size: 0x{process.MainModuleSize:X}");
var reader = new MemoryReader(process);

if (HasFlag(args, "--verify"))
    return RunVerify(process, reader);

if (HasFlag(args, "--aob"))
    return RunAobScan(process, reader);

if (HasFlag(args, "--chain"))
    return RunChainProbe(process, reader);

if (HasFlag(args, "--find-entities"))
    return RunFindEntities(process, reader, TryGetIntArg(args, "--window") ?? 0x4000);

if (HasFlag(args, "--find-terrain"))
    return RunFindTerrain(process, reader, TryGetIntArg(args, "--window") ?? 0x2000);

if (HasFlag(args, "--find-map"))
    return RunFindMap(process, reader);

if (HasFlag(args, "--watch"))
    return RunWatch(process, reader);

if (HasFlag(args, "--tiles"))
    return RunTiles(process, reader);

if (HasFlag(args, "--rarity"))
    return RunRarity(process, reader);

if (HasFlag(args, "--info"))
    return RunInfo(process, reader);

if (HasFlag(args, "--camera"))
    return RunCamera(process, reader);

if (HasFlag(args, "--probe-npc"))
    return RunProbeNpc(process, reader);

if (HasFlag(args, "--probe-ui"))
    return RunProbeUi(process, reader, TryGetStringArg(args, "--text"), HasFlag(args, "--all"));

if (HasFlag(args, "--probe-login-ui"))
    return RunProbeLoginUi(process, reader);

if (HasFlag(args, "--probe-quests"))
    return RunProbeQuests(process, reader);

if (HasFlag(args, "--probe-terrain"))
    return RunProbeTerrain(process, reader);

if (HasFlag(args, "--probe-actor"))
    return RunProbeActor(process, reader);

if (HasFlag(args, "--probe-hover"))
    return RunProbeHover(process, reader);

if (HasFlag(args, "--probe-passives"))
    return RunProbePassives(process, reader);

if (HasFlag(args, "--probe-inventory"))
    return RunProbeInventory(process, reader);

if (HasFlag(args, "--probe-structs"))
{
    var (gs, igs, ai, _) = ResolveChain(process, reader);
    if (gs == 0 || igs == 0 || ai == 0) { Console.Error.WriteLine("Not in-game."); return 1; }
    return POE2Radar.Research.MemoryStructProbe.Run(reader, gs, ai);
}

if (HasFlag(args, "--probe-core-structs"))
{
    var (gs, igs, ai, lp) = ResolveChain(process, reader);
    if (gs == 0 || igs == 0 || ai == 0 || lp == 0) { Console.Error.WriteLine("Not in-game."); return 1; }
    return POE2Radar.Research.MemoryStructProbe.RunCoreStructs(reader, gs, lp);
}

if (HasFlag(args, "--bench-and-probe"))
{
    var (gs, igs, ai, lp) = ResolveChain(process, reader);
    if (gs == 0 || igs == 0 || ai == 0 || lp == 0) { Console.Error.WriteLine("Not in-game."); return 1; }
    return POE2Radar.Research.MemoryStructProbe.RunBenchAndProbe(reader, gs, igs, ai, lp);
}

if (HasFlag(args, "--probe-combat-structs"))
{
    var (gs, igs, ai, lp) = ResolveChain(process, reader);
    if (gs == 0 || igs == 0 || ai == 0 || lp == 0) { Console.Error.WriteLine("Not in-game."); return 1; }
    return POE2Radar.Research.MemoryStructProbe.RunCombatStructsProbe(reader, gs, igs, ai, lp);
}

if (HasFlag(args, "--probe-chest-world"))
{
    var (gs, igs, ai, lp) = ResolveChain(process, reader);
    if (gs == 0 || igs == 0 || ai == 0 || lp == 0) { Console.Error.WriteLine("Not in-game."); return 1; }
    return POE2Radar.Research.MemoryStructProbe.RunChestAndWorldMapProbe(reader, gs, igs, ai, lp);
}

if (HasFlag(args, "--probe-ground-effects"))
{
    var (gs, igs, ai, lp) = ResolveChain(process, reader);
    if (gs == 0 || igs == 0 || ai == 0 || lp == 0) { Console.Error.WriteLine("Not in-game."); return 1; }
    return POE2Radar.Research.MemoryStructProbe.RunGroundEffectsProbe(reader, gs, igs, ai, lp);
}

if (HasFlag(args, "--probe-boss-deep"))
{
    var (gs, igs, ai, lp) = ResolveChain(process, reader);
    if (gs == 0 || igs == 0 || ai == 0 || lp == 0) { Console.Error.WriteLine("Not in-game."); return 1; }
    return POE2Radar.Research.MemoryStructProbe.RunBossDeepProbe(reader, gs, igs, ai, lp, TryGetIntArg(args, "--sec") ?? 14);
}

if (HasFlag(args, "--probe-skills"))
    return RunProbeSkills(process, reader, TryGetIntArg(args, "--root"));

if (HasFlag(args, "--probe-skills-live"))
    return RunProbeSkillsLive(process, reader);

if (HasFlag(args, "--probe-boss-diff"))
{
    var duration = TryGetOptionInt(args, "--duration") ?? 10;
    var hz = TryGetOptionInt(args, "--hz") ?? 20;
    var outPath = TryGetOptionString(args, "--out") ?? "docs/qa_reports/live_boss_diff_probe.json";
    return RunProbeBossDiff(process, reader, duration, hz, outPath);
}

if (TryGetHexArg(args, "--find") is { } needle)
    return RunFindPointer(reader, needle, TryGetHexArg(args, "--near"), TryGetIntArg(args, "--window") ?? 0x2000);

if (TryGetHexArg(args, "--dump") is { } dumpAddr)
    return RunDump(reader, dumpAddr, TryGetIntArg(args, "--dump-len") ?? 256);

if (TryGetHexArg(args, "--entity") is { } entAddr)
    return RunEntityProbe(reader, entAddr);

if (TryGetIntArg(args, "--hp") is { } hp)
    return RunValueScan(reader, hp, TryGetIntArg(args, "--mana"));

PrintUsage();
return 0;

static void PrintUsage()
{
    Console.WriteLine();
    Console.WriteLine("No mode specified. Options:");
    Console.WriteLine("  --verify                        validate full live chain, vitals, entities, terrain, map, camera");
    Console.WriteLine("  --chain                         resolve GameState -> InGameState -> AreaInstance -> LocalPlayer");
    Console.WriteLine("  --info                          dump area info, character name/level, camera");
    Console.WriteLine("  --probe-npc                     list NPCs, Targetable/MinimapIcon, NpcComponent.MarkerEnabled (+0x20) + 64B dump");
    Console.WriteLine("  --probe-ui [--text <substr>] [--all]");
    Console.WriteLine("                                  walk UiRoot, scan StdWString/rect/parent offsets (default visible only)");
    Console.WriteLine("  --probe-quests                  scan ServerData [0x0..0x3000) for QuestStates StdMap / StdVector candidates");
    Console.WriteLine("  --probe-actor                   probe Positioned.Rotation (0x1C0..0x220) and Actor/ActionWrapper offsets (read-only)");
    Console.WriteLine("  --probe-hover                   probe InGameState.HoveredEntity and Render.ModelBounds (+0x144) (read-only)");
    Console.WriteLine("  --probe-boss-diff [--duration=<sec>] [--hz=<rate>] [--out=<path>]");
    Console.WriteLine("                                  20Hz zero-filter entity diff + HP-drop correlation + Actor/Positioned diff probe (read-only)");
    Console.WriteLine("  --find-entities [--window <N>]  scan AreaInstance for entity std::maps");
    Console.WriteLine("  --find-terrain [--window <N>]   scan AreaInstance for terrain StdVectors");
    Console.WriteLine("  --find-map                      locate LargeMap/MiniMap UI elements");
    Console.WriteLine("  --tiles                         list terrain tile paths and sample TgtFileStruct");
    Console.WriteLine("  --rarity                        scan ObjectMagicProperties for monster rarity offset");
    Console.WriteLine("  --camera                        scan InGameState objects for WorldToScreen 4x4 matrix");
    Console.WriteLine("  --watch                         poll and dump AreaInstance header on area change");
    Console.WriteLine("  --find <hexPtr> [--near <hexAddr>] [--window <N>]");
    Console.WriteLine("                                  pointer back-search");
    Console.WriteLine("  --hp <N> [--mana <N>]           value-scan for the player Life component");
    Console.WriteLine("  --dump <hexAddr> [--dump-len <N>]   hex-dump a region for inspection");
    Console.WriteLine("  --entity <hexAddr>              walk a PoE2 entity: id, metadata, components, Render, Life");
    Console.WriteLine("  --aob                           scan for IngameState via AOB patterns");
}

// ── PoE2 entity / component-map probe ──────────────────────────────────────
// Validates the GameHelper2 PoE2 layout: Entity{Id@0x80, IsValid@0x84, ItemBase{
//   EntityDetailsPtr@0x08, ComponentList StdVector@0x10}}, EntityDetails{name@0x08,
//   ComponentLookUpPtr@0x28}, ComponentLookUp.StdBucket@0x28 of (NamePtr, Index) →
//   ComponentList[Index]. Render.CurrentWorldPosition@0xB8; grid = world / (250/23).
static int RunEntityProbe(MemoryReader reader, nint entity)
{
    const float WorldToGridRatio = 250f / 23f; // ≈ 10.8696 (GameHelper2 TileStructure)

    Console.WriteLine($"Entity @ 0x{entity:X16}");
    if (!reader.TryReadStruct<uint>(entity + 0x80, out var id) ||
        !reader.TryReadStruct<byte>(entity + 0x84, out var isValid))
    {
        Console.Error.WriteLine("  could not read Entity.Id / IsValid");
        return 1;
    }
    Console.WriteLine($"  Id        : {id} (0x{id:X8})   IsValid byte: 0x{isValid:X2} (valid={(isValid & 1) == 0})");

    var detailsPtr   = reader.ReadPointer(entity + 0x08);
    var componentList = reader.ReadStruct<POE2Radar.Core.Game.StdVector>(entity + 0x10);
    var compCount = ((long)componentList.Last - (long)componentList.First) / 8;
    Console.WriteLine($"  Details   : 0x{detailsPtr:X16}   ComponentList: {compCount} entries");

    if (detailsPtr == 0) { Console.Error.WriteLine("  null details"); return 1; }
    Console.WriteLine($"  Metadata  : {ReadStdWString(reader, detailsPtr + 0x08)}");

    var lookupPtr = reader.ReadPointer(detailsPtr + 0x28);
    if (lookupPtr == 0) { Console.Error.WriteLine("  null component lookup"); return 1; }

    // StdBucket.Data (StdVector) lives at ComponentLookUp + 0x28; element = {IntPtr Name, int Index, int pad} = 16 bytes.
    var bucket = reader.ReadStruct<POE2Radar.Core.Game.StdVector>(lookupPtr + 0x28);
    var entryCount = ((long)bucket.Last - (long)bucket.First) / 16;
    Console.WriteLine($"  Components : {entryCount} named");
    if (entryCount <= 0 || entryCount > 256) { Console.Error.WriteLine("  implausible component count — chain offset likely wrong"); return 1; }

    var byName = new Dictionary<string, nint>(StringComparer.Ordinal);
    for (long i = 0; i < entryCount; i++)
    {
        var entryAddr = bucket.First + (nint)(i * 16);
        var namePtr = reader.ReadPointer(entryAddr);
        if (!reader.TryReadStruct<int>(entryAddr + 8, out var index)) continue;
        var name = reader.ReadStringUtf8(namePtr, 64);
        if (string.IsNullOrEmpty(name) || index < 0 || index >= compCount) continue;
        var compAddr = reader.ReadPointer(componentList.First + (nint)(index * 8));
        byName[name] = compAddr;
        Console.WriteLine($"    [{index,2}] {name,-22} @ 0x{compAddr:X16}");
    }

    // Render.CurrentWorldPosition validated @ +0x138 on live PoE2 (GameHelper2's 0xB8 is stale here).
    if (byName.TryGetValue("Render", out var render) && render != 0 &&
        reader.TryReadStruct<POE2Radar.Core.Game.Vector3>(render + Poe2.Render.CurrentWorldPosition, out var world))
    {
        Console.WriteLine($"  Render.World : ({world.X:F1}, {world.Y:F1}, {world.Z:F1})");
        Console.WriteLine($"  → Grid       : ({world.X / WorldToGridRatio:F1}, {world.Y / WorldToGridRatio:F1})");
    }
    if (byName.TryGetValue("Life", out var life) && life != 0 &&
        reader.TryReadStruct<POE2Radar.Core.Game.VitalStruct>(life + Poe2.Life.Health, out var hp))
    {
        Console.WriteLine($"  Life.Health  : {hp.Current} / {hp.Max}");
    }
    if (byName.TryGetValue("Player", out var pc) && pc != 0)
    {
        // PoE2 Player component char-name offset unknown yet; dump a window to find the character name.
        Console.WriteLine($"  Player comp  @ 0x{pc:X16} (char-name offset TBD — dump to locate)");
    }
    return 0;
}

// Pointer back-search: find 8-byte-aligned locations holding `needle`. With --near <addr>,
// only scans [addr, addr+window) (fast, for locating a field offset within one object);
// otherwise scans all readable private regions (slow). Prints each hit and, when --near is
// given, its offset from the near base.
static int RunFindPointer(MemoryReader reader, nint needle, nint? near, int window)
{
    var target = (long)needle;
    var hits = 0;
    if (near is { } baseAddr)
    {
        Console.WriteLine($"Searching [0x{baseAddr:X}, +0x{window:X}) for 0x{needle:X16}...");
        var buf = new byte[window];
        var n = reader.TryReadBytes(baseAddr, buf);
        for (var i = 0; i + 8 <= n; i += 8)
            if (BitConverter.ToInt64(buf, i) == target)
                { Console.WriteLine($"  hit @ 0x{baseAddr + i:X16}  (base +0x{i:X})"); hits++; }
        Console.WriteLine($"{hits} hit(s).");
        return 0;
    }

    Console.WriteLine($"Scanning all private regions for 0x{needle:X16} (8-byte aligned)...");
    var regions = reader.Process.EnumerateReadableRegions(privateOnly: true).ToArray();
    var chunk = new byte[1 << 20];
    for (var ri = 0; ri < regions.Length && hits < 60; ri++)
    {
        var (regionBase, regionSize) = regions[ri];
        long off = 0;
        while (off < regionSize && hits < 60)
        {
            var toRead = (int)Math.Min(chunk.Length, regionSize - off);
            var read = reader.TryReadBytes(regionBase + (nint)off, chunk.AsSpan(0, toRead));
            if (read == 0) break;
            for (var i = 0; i + 8 <= read; i += 8)
                if (BitConverter.ToInt64(chunk, i) == target)
                    { Console.WriteLine($"  hit @ 0x{regionBase + (nint)(off + i):X16}"); if (++hits >= 60) break; }
            if (read != toRead) break;
            off += toRead;
        }
    }
    Console.WriteLine($"{hits} hit(s){(hits >= 60 ? " (capped)" : "")}.");
    return 0;
}

// ── Camera: find the WorldToScreen 4x4 matrix. Scans pointers reachable from InGameState; for
// each pointed object, treats every 16-float window as a row-major matrix, projects the player's
// world position, and reports any that land the player near screen-center (the camera follows
// the player). Run standing still.
static int RunCamera(ProcessHandle process, MemoryReader reader)
{
    var (_, igs, ai, lp) = ResolveChain(process, reader);   // 2nd element = InGameState
    if (igs == 0) { Console.Error.WriteLine("no chain"); return 1; }
    var render = ResolveComponentAddr(reader, lp, "Render");
    if (render == 0 || !reader.TryReadStruct<POE2Radar.Core.Game.Vector3>(render + 0x138, out var w))
    { Console.Error.WriteLine("no player world pos"); return 1; }
    Win.GetClientRect(Win.GetForegroundWindow(), out var rc);
    int W = rc.right - rc.left, H = rc.bottom - rc.top;
    if (W <= 0) { W = 1920; H = 1080; }
    var camObj = SafePtr(reader, igs + Poe2.InGameState.Camera);
    Console.WriteLine($"InGameState 0x{igs:X}  Camera(*+0x{Poe2.InGameState.Camera:X}) 0x{camObj:X}  player world=({w.X:F1},{w.Y:F1},{w.Z:F1})  window={W}x{H}");
    var monsters = new List<POE2Radar.Core.Game.Vector3>();
    var head = SafePtr(reader, ai + Poe2.AreaInstance.AwakeEntities);
    if (head != 0)
    {
        var q = new Queue<nint>(); q.Enqueue(SafePtr(reader, head + Poe2.StdMapNode.Parent));
        var seen = new HashSet<nint>();
        while (q.Count > 0 && seen.Count < 100000 && monsters.Count < 10)
        {
            var node = q.Dequeue();
            if (node == 0 || node == head || !seen.Add(node)) continue;
            if (!reader.TryReadStruct<byte>(node + Poe2.StdMapNode.IsNil, out var nil) || nil != 0) continue;
            var ent = SafePtr(reader, node + Poe2.StdMapNode.ValueEntityPtr);
            q.Enqueue(SafePtr(reader, node + Poe2.StdMapNode.Left));
            q.Enqueue(SafePtr(reader, node + Poe2.StdMapNode.Right));
            if (ent == 0 || !ReadEntityMetadata(reader, ent).Contains("/Monsters/", StringComparison.Ordinal)) continue;
            var r = ResolveComponentAddr(reader, ent, "Render");
            if (r != 0 && reader.TryReadStruct<POE2Radar.Core.Game.Vector3>(r + 0x138, out var mw)) monsters.Add(mw);
        }
    }
    Console.WriteLine($"validating against {monsters.Count} monster world positions.");

    static (float sx, float sy, float cw) Project(float[] m, POE2Radar.Core.Game.Vector3 v, int W, int H)
    {
        float cx = v.X*m[0]+v.Y*m[4]+v.Z*m[8]+m[12];
        float cy = v.X*m[1]+v.Y*m[5]+v.Z*m[9]+m[13];
        float cw = v.X*m[3]+v.Y*m[7]+v.Z*m[11]+m[15];
        return ((cx/cw/2f + 0.5f) * W, (0.5f - cy/cw/2f) * H, cw);
    }

    // Zoom per Poe2.Camera.Zoom — a sanity readout.
    if (camObj != 0 && reader.TryReadStruct<float>(camObj + Poe2.Camera.Zoom, out var zoom)) Console.WriteLine($"  Camera.Zoom(*+0x{Poe2.Camera.Zoom:X}) = {zoom}");

    // Scan candidate camera objects: the Camera object first, then any pointer in InGameState.
    var objs = new List<(string label, nint addr)>();
    if (camObj != 0) objs.Add(($"Camera+0x{Poe2.InGameState.Camera:X}", camObj));
    for (var o = 0; o < 0x600; o += 8) { var p = SafePtr(reader, igs + o); if (p != 0 && p != camObj) objs.Add(($"IGS+0x{o:X3}", p)); }

    var buf = new byte[0x600];
    foreach (var (label, cam) in objs)
    {
        if (reader.TryReadBytes(cam, buf) < buf.Length) continue;
        for (var mo = 0; mo + 64 <= buf.Length; mo += 4)
        {
            var m = new float[16];
            for (var i = 0; i < 16; i++) m[i] = BitConverter.ToSingle(buf, mo + i * 4);
            var (sx, sy, cw) = Project(m, w, W, H);
            if (cw < 1f || cw > 1_000_000f) continue;
            if (sx < W*0.25f || sx > W*0.75f || sy < H*0.25f || sy > H*0.75f) continue; // player ~ center
            int on = 0; float minx = 9e9f, maxx = -9e9f;
            foreach (var mw in monsters)
            {
                var (msx, msy, mcw) = Project(m, mw, W, H);
                if (mcw > 0 && msx >= 0 && msx <= W && msy >= 0 && msy <= H) { on++; minx = Math.Min(minx, msx); maxx = Math.Max(maxx, msx); }
            }
            var need = monsters.Count == 0 ? 0 : Math.Max(1, (int)(monsters.Count * 0.6));
            if (on < need) continue;
            // spreadX = how far apart monsters land horizontally — a real projection spreads them; a
            // degenerate one stacks them near center.
            var spread = on > 1 ? (int)(maxx - minx) : 0;
            Console.WriteLine($"  {label} (0x{cam:X}) matrix@+0x{mo:X3} -> player=({sx:F0},{sy:F0}) w={cw:F1}  onScreen={on}/{monsters.Count} spreadX={spread}");
        }
    }
    Console.WriteLine("Real W2S: from the Camera+0x368 object, player≈center, all monsters on-screen, and a healthy spreadX.");
    return 0;
}

// ── Info: validate the community-note fields reachable from town — area name, character
// name/level, camera/zoom — and dump the camera object so the WorldToScreen matrix can be found.
static int RunInfo(ProcessHandle process, MemoryReader reader)
{
    var (_, igs, ai, lp) = ResolveChain(process, reader);
    if (ai == 0) { Console.Error.WriteLine("Could not resolve chain (in game?)."); return 1; }
    Console.WriteLine($"InGameState 0x{igs:X}  AreaInstance 0x{ai:X}  LocalPlayer 0x{lp:X}");

    // Area name: AreaInstance+AreaInfoPtr -> AreaInfo -> +0x00 -> UTF-16 "Code\0Name\0".
    var areaInfo = SafePtr(reader, ai + Poe2.AreaInstance.AreaInfoPtr);
    var strPtr = SafePtr(reader, areaInfo);
    var code = reader.ReadStringUtf16(strPtr, 64);
    var name = code.Length > 0 ? reader.ReadStringUtf16(strPtr + (nint)((code.Length + 1) * 2), 64) : "";
    Console.WriteLine($"AreaInfo 0x{areaInfo:X}  Code='{code}'  Name='{name}'");

    // Character: try the Player component, then a 'Character' component if present.
    foreach (var compName in new[] { "Player", "Character", "PlayerClass" })
    {
        var c = ResolveComponentAddr(reader, lp, compName);
        if (c == 0) continue;
        var nmRaw = reader.ReadStringUtf16(c + Poe2.PlayerComponent.Name, 32);
        var nmStd = ReadStdWString(reader, c + Poe2.PlayerComponent.Name);
        reader.TryReadStruct<int>(c + Poe2.PlayerComponent.Level, out var lvlInt);
        reader.TryReadStruct<byte>(c + Poe2.PlayerComponent.Level, out var lvlByte);
        Console.WriteLine($"  [{compName}] @0x{c:X}  name@0x{Poe2.PlayerComponent.Name:X}(raw)='{nmRaw}' (std)='{nmStd}'  lvl@0x{Poe2.PlayerComponent.Level:X} int={lvlInt} byte={lvlByte}");
    }

    // Camera: InGameState+Camera -> Camera; Zoom @ Poe2.Camera.Zoom.
    var cam = SafePtr(reader, igs + Poe2.InGameState.Camera);
    Console.WriteLine($"Camera 0x{cam:X}");
    if (cam != 0)
    {
        reader.TryReadStruct<float>(cam + Poe2.Camera.Zoom, out var zoom);
        Console.WriteLine($"  Zoom@0x{Poe2.Camera.Zoom:X} = {zoom}");
        var buf = new byte[0x160];
        if (reader.TryReadBytes(cam, buf) == buf.Length)
            for (var i = 0; i < buf.Length; i += 16)
            {
                var f = string.Join(" ", Enumerable.Range(0, 4).Select(j => BitConverter.ToSingle(buf, i + j * 4).ToString("0.###")));
                Console.WriteLine($"  +0x{i:X3}  {f}");
            }
    }
    return 0;
}

// ── Rarity: find the ObjectMagicProperties rarity offset. Walks all alive monsters, resolves
// each one's ObjectMagicProperties component, and for every 4-byte offset records the set of
// values seen. The rarity field is the offset whose values are all small (0..3) AND vary across
// the sample (white/magic/rare/unique). Run while standing in a mixed pack.
static int RunRarity(ProcessHandle process, MemoryReader reader)
{
    var (_, _, ai, _) = ResolveChain(process, reader);
    if (ai == 0) { Console.Error.WriteLine("Could not resolve chain (in game?)."); return 1; }

    var head = SafePtr(reader, ai + Poe2.AreaInstance.AwakeEntities);
    reader.TryReadStruct<int>(ai + Poe2.AreaInstance.AwakeEntities + 8, out var size);
    if (head == 0 || size <= 0) { Console.Error.WriteLine("no awake entities"); return 1; }

    const int span = 0x180;
    var perOffset = new Dictionary<int, HashSet<int>>();
    var sampled = 0;
    var queue = new Queue<nint>(); queue.Enqueue(SafePtr(reader, head + Poe2.StdMapNode.Parent));
    var visited = new HashSet<nint>();
    var buf = new byte[span];
    while (queue.Count > 0 && visited.Count < 200000 && sampled < 200)
    {
        var node = queue.Dequeue();
        if (node == 0 || node == head || !visited.Add(node)) continue;
        if (!reader.TryReadStruct<byte>(node + Poe2.StdMapNode.IsNil, out var nil) || nil != 0) continue;
        reader.TryReadStruct<uint>(node + Poe2.StdMapNode.KeyId, out var id);
        var entity = SafePtr(reader, node + Poe2.StdMapNode.ValueEntityPtr);
        queue.Enqueue(SafePtr(reader, node + Poe2.StdMapNode.Left));
        queue.Enqueue(SafePtr(reader, node + Poe2.StdMapNode.Right));
        if (entity == 0 || id >= Poe2.EntityList.VisualIdThreshold) continue;
        if (!ReadEntityMetadata(reader, entity).Contains("/Monsters/", StringComparison.Ordinal)) continue;

        var omp = ResolveComponentAddr(reader, entity, "ObjectMagicProperties");
        if (omp == 0 || reader.TryReadBytes(omp, buf) != span) continue;
        sampled++;
        for (var o = 0; o + 4 <= span; o += 4)
        {
            var v = BitConverter.ToInt32(buf, o);
            (perOffset.TryGetValue(o, out var s) ? s : perOffset[o] = new HashSet<int>()).Add(v);
        }
    }
    Console.WriteLine($"sampled {sampled} monsters' ObjectMagicProperties.");
    Console.WriteLine("offsets whose values are all in 0..3 and vary (rarity candidates):");
    foreach (var (o, set) in perOffset.OrderBy(k => k.Key))
        if (set.Count > 1 && set.All(v => v is >= 0 and <= 3))
            Console.WriteLine($"  +0x{o:X3}: values {{{string.Join(",", set.OrderBy(x => x))}}}");
    Console.WriteLine("\n(also showing offsets all in 0..4 with >=3 distinct, in case Unique/special tiers present:)");
    foreach (var (o, set) in perOffset.OrderBy(k => k.Key))
        if (set.Count >= 3 && set.All(v => v is >= 0 and <= 6))
            Console.WriteLine($"  +0x{o:X3}: values {{{string.Join(",", set.OrderBy(x => x))}}}");
    return 0;
}

// Resolve a component address by name (same StdBucket walk as Poe2Live, inline for probes).
static nint ResolveComponentAddr(MemoryReader reader, nint entity, string name)
{
    var details = SafePtr(reader, entity + Poe2.Entity.EntityDetailsPtr);
    if (details == 0) return 0;
    var lookup = SafePtr(reader, details + Poe2.EntityDetails.ComponentLookUpPtr);
    if (lookup == 0) return 0;
    if (!reader.TryReadStruct<POE2Radar.Core.Game.StdVector>(entity + Poe2.Entity.ComponentList, out var cl)) return 0;
    var compCount = ((long)cl.Last - (long)cl.First) / 8;
    if (compCount is <= 0 or > 256) return 0;
    var bFirst = SafePtr(reader, lookup + Poe2.ComponentLookUp.NameAndIndexBucket);
    if (!reader.TryReadStruct<nint>(lookup + Poe2.ComponentLookUp.NameAndIndexBucket + 8, out var bLast)) return 0;
    var entries = ((long)bLast - (long)bFirst) / Poe2.ComponentLookUp.EntryStride;
    if (bFirst == 0 || entries is <= 0 or > 256) return 0;
    for (long i = 0; i < entries; i++)
    {
        var e = bFirst + (nint)(i * Poe2.ComponentLookUp.EntryStride);
        if (!reader.TryReadStruct<int>(e + 8, out var index) || index < 0 || index >= compCount) continue;
        if (reader.ReadStringUtf8(SafePtr(reader, e), 40) != name) continue;
        return SafePtr(reader, cl.First + (nint)(index * 8));
    }
    return 0;
}

// ── Tiles: read the terrain tile grid (GameHelper2 GetTgtFileData) — each tile's TgtPath →
// grid positions. Shows what static tile-based landmarks exist (boss arenas, special rooms,
// waypoints) and whether a per-tile semantic "detail name" is reachable. TerrainStruct @
// AreaInstance+0x8A0: TotalTiles@+0x18, TileDetailsPtr StdVector@+0x28 (TileStructure=0x38);
// TileStructure.TgtFilePtr@+0x8 → TgtFileStruct.TgtPath (StdWString)@+0x8.
static int RunTiles(ProcessHandle process, MemoryReader reader)
{
    var (_, _, ai, _) = ResolveChain(process, reader);
    if (ai == 0) { Console.Error.WriteLine("Could not resolve chain (in game?)."); return 1; }
    var terrain = ai + Poe2.AreaInstance.TerrainMetadata;
    reader.TryReadStruct<long>(terrain + 0x18, out var tilesX);
    reader.TryReadStruct<nint>(terrain + 0x28, out var first);
    reader.TryReadStruct<nint>(terrain + 0x30, out var last);
    var count = first == 0 ? 0 : ((long)last - (long)first) / 0x38;
    Console.WriteLine($"AreaInstance 0x{ai:X}  terrain 0x{terrain:X}  tilesX={tilesX}  tileCount={count}");
    if (count is <= 0 or > 200000) { Console.Error.WriteLine("implausible tile count"); return 1; }

    // Dump the first non-empty tile's TgtFileStruct so we can look for a semantic detail-name ptr.
    var byPath = new Dictionary<string, int>(StringComparer.Ordinal);
    nint sampleTgt = 0;
    for (long i = 0; i < count; i++)
    {
        var tile = first + (nint)(i * 0x38);
        var tgtFile = SafePtr(reader, tile + 0x8);
        if (tgtFile == 0) continue;
        var path = ReadStdWString(reader, tgtFile + 0x8);
        if (path.Length == 0) continue;
        if (sampleTgt == 0) sampleTgt = tgtFile;
        byPath[path] = byPath.GetValueOrDefault(path) + 1;
    }
    Console.WriteLine($"distinct tile paths: {byPath.Count}");
    Console.WriteLine("\n--- paths matching boss/arena/unique/waypoint/mechanic/encounter ---");
    foreach (var kv in byPath.Where(k => k.Key.Contains("oss", StringComparison.OrdinalIgnoreCase)
            || k.Key.Contains("rena", StringComparison.OrdinalIgnoreCase)
            || k.Key.Contains("nique", StringComparison.OrdinalIgnoreCase)
            || k.Key.Contains("aypoint", StringComparison.OrdinalIgnoreCase)
            || k.Key.Contains("ncounter", StringComparison.OrdinalIgnoreCase)
            || k.Key.Contains("itual", StringComparison.OrdinalIgnoreCase))
        .OrderByDescending(k => k.Value))
        Console.WriteLine($"  {kv.Value,4}  {kv.Key}");

    Console.WriteLine("\n--- top 25 tile paths by count ---");
    foreach (var kv in byPath.OrderByDescending(k => k.Value).Take(25))
        Console.WriteLine($"  {kv.Value,4}  {kv.Key}");

    if (sampleTgt != 0)
    {
        Console.WriteLine($"\n--- sample TgtFileStruct @ 0x{sampleTgt:X} (+0x00..+0x60; look for a detail-name ptr) ---");
        var buf = new byte[0x60];
        if (reader.TryReadBytes(sampleTgt, buf) == buf.Length)
            for (var i = 0; i < buf.Length; i += 16)
                Console.WriteLine($"  +0x{i:X2}  {string.Join(' ', Enumerable.Range(0, 16).Select(j => buf[i + j].ToString("X2")))}");
    }
    return 0;
}

// ── Watch: poll as the player plays, logging an AreaInstance snapshot on every area
// change so the area-hash/level offsets can be diffed out across zones. Resolves the
// GameState slot once (AOB), then cheap chain derefs each poll. Run in the background and
// inspect the log. Each area block also reads a few candidate fields so drift is obvious.
static int RunWatch(ProcessHandle process, MemoryReader reader)
{
    nint slot = 0;
    foreach (var pat in AobPatterns.GameStateRefs)
        foreach (var s in AobScanner.ScanForResolvedAddresses(process, reader, pat).Distinct())
        {
            if (new Poe2Live(reader, s).TryResolve(out _, out _, out _)) { slot = s; break; }
            if (slot != 0) break;
        }
    if (slot == 0) { Console.Error.WriteLine("Could not lock GameState slot (in game?)."); return 1; }
    var live = new Poe2Live(reader, slot);
    Console.WriteLine($"WATCH started, GameState slot 0x{slot:X16}. Logging on area change. Ctrl+C to stop.");

    nint prevArea = 0; var idx = 0;
    while (true)
    {
        if (live.TryResolve(out var igs, out var ai, out var lp) && ai != prevArea)
        {
            prevArea = ai;
            idx++;
            var meta = "";
            { var d = reader.TryReadStruct<nint>(lp + Poe2.Entity.EntityDetailsPtr, out var dp) ? dp : 0;
              if (d != 0) meta = ReadStdWString(reader, d + Poe2.EntityDetails.Name); }
            Console.WriteLine($"\n##### AREA #{idx}  AreaInstance=0x{ai:X16}  player={meta}  (t={Environment.TickCount64}) #####");
            // Candidate fields (GH2): level byte @0xBC, hash uint @0xFC — likely drifted.
            reader.TryReadStruct<byte>(ai + 0xBC, out var ghLvl);
            reader.TryReadStruct<uint>(ai + 0xFC, out var ghHash);
            Console.WriteLine($"  GH2 guesses: level@0xBC={ghLvl}  hash@0xFC=0x{ghHash:X8}");
            // Dump 0x00..0x200 so the changing uint (hash) + a 1..100 byte (level) can be found.
            var buf = new byte[0x200];
            if (reader.TryReadBytes(ai, buf) == buf.Length)
                for (var i = 0; i < buf.Length; i += 16)
                {
                    var hex = string.Join(' ', Enumerable.Range(0, 16).Select(j => buf[i + j].ToString("X2")));
                    Console.WriteLine($"  +0x{i:X3}  {hex}");
                }
        }
        Thread.Sleep(1500);
    }
}

// ── Discovery: large-map UI element + its visibility flag ───────────────────
// 1) Auto-detect UiRoot from InGameState (a pointer to a self-referential UiElement, which also
//    confirms the Self offset). 2) Auto-detect the children StdVector offset (a vector of
//    self-referential UiElements). 3) BFS the tree; identify the LargeMap by its DefaultShift
//    signature (0.0, -20.0). 4) Report its address, the visible-flag region, Zoom/Shift.
static int RunFindMap(ProcessHandle process, MemoryReader reader)
{
    var (_, inGameState, _, _) = ResolveChain(process, reader);
    if (inGameState == 0) { Console.Error.WriteLine("Could not resolve chain (in game?)."); return 1; }

    // 1+2) Find UiRoot: a self-referential UiElement whose children StdVector holds elements
    //      that are ALSO self-referential at the same offset. Try every self-ref candidate in
    //      InGameState and accept the first whose children validate (auto-detects Self + Children).
    int[] selfCandidates = { 0x30, 0x28, 0x38, 0x20, 0x18, 0x10, 0x08 };
    nint uiRoot = 0; var selfOff = -1; var childOff = -1; var rootField = -1;
    for (var o = 0; o < 0x1000 && uiRoot == 0; o += 8)
    {
        var p = SafePtr(reader, inGameState + o);
        if (p == 0) continue;
        foreach (var so in selfCandidates)
        {
            if (SafePtr(reader, p + so) != p) continue;
            // try to find a children vector under p whose first element self-refs at the same so
            for (var co = so + 8; co <= so + 0x60; co += 8)
            {
                var first = SafePtr(reader, p + co);
                if (first == 0) continue;
                if (!reader.TryReadStruct<nint>(p + co + 8, out var last)) continue;
                var n = ((long)last - (long)first) / 8;
                if (n < 1 || n > 8192) continue;
                var c0 = SafePtr(reader, first);
                if (c0 != 0 && SafePtr(reader, c0 + so) == c0)
                { uiRoot = p; selfOff = so; childOff = co; rootField = o; break; }
            }
            if (uiRoot != 0) break;
        }
    }
    if (uiRoot == 0) { Console.Error.WriteLine("No UiRoot (self-ref element with self-ref children) found in InGameState[0..0x1000]."); return 1; }
    Console.WriteLine($"UiRoot 0x{uiRoot:X16}  (InGameState+0x{rootField:X}, Self@+0x{selfOff:X}, Children@+0x{childOff:X})\n");

    // 3) BFS; collect elements carrying the DefaultShift (0,-20) signature, recording the
    //    offset it was found at and the element's child count. The large/mini map are outliers:
    //    a rare DefaultShift offset, with children (the map icons), and a real Zoom at +0x38.
    Console.WriteLine("Walking UI tree for map-element candidates (DefaultShift = (0,-20))...");
    var queue = new Queue<nint>(); queue.Enqueue(uiRoot);
    var visited = new HashSet<nint>();
    var parent = new Dictionary<nint, nint>();
    var hits = new List<(nint el, int dsOff, long children, float zoom)>();
    var body = new byte[0x400];
    while (queue.Count > 0 && visited.Count < 30000)
    {
        var el = queue.Dequeue();
        if (el == 0 || !visited.Add(el)) continue;

        var first0 = SafePtr(reader, el + childOff);
        long childCount = 0;
        if (first0 != 0 && reader.TryReadStruct<nint>(el + childOff + 8, out var last0))
        {
            childCount = ((long)last0 - (long)first0) / 8;
            if (childCount is > 0 and <= 8192)
                for (long k = 0; k < childCount; k++)
                {
                    var c = SafePtr(reader, first0 + (nint)(k * 8));
                    if (c != 0 && !parent.ContainsKey(c)) parent[c] = el;
                    queue.Enqueue(c);
                }
        }

        var n = reader.TryReadBytes(el, body);
        for (var i = 0x100; i + 8 <= n; i += 4)   // map fields are deep in the struct
        {
            if (BitConverter.ToSingle(body, i) != 0f || BitConverter.ToSingle(body, i + 4) != -20f) continue;
            var zoom = i + 0x3C <= n ? BitConverter.ToSingle(body, i + 0x38) : 0f; // GH2: Zoom = DefaultShift+0x38
            hits.Add((el, i, childCount, zoom));
            break;
        }
    }

    // The real map elements have a non-default zoom (0.5 live). Print their ancestry + a flag
    // fingerprint per ancestor, so the parent that toggles visibility can be diffed open/closed.
    foreach (var h in hits.Where(h => h.zoom is > 0.05f and < 4f && MathF.Abs(h.zoom - 1f) > 0.01f))
    {
        Console.WriteLine($"\nMAP element 0x{h.el:X16} (DefaultShift@+0x{h.dsOff:X}, Zoom={h.zoom:F3}) ancestry:");
        var cur = h.el; var depth = 0;
        while (cur != 0 && depth++ < 14)
        {
            reader.TryReadStruct<uint>(cur + 0x88, out var f88);
            reader.TryReadStruct<uint>(cur + 0xA8, out var fA8);
            reader.TryReadStruct<uint>(cur + 0x190, out var f190);
            reader.TryReadStruct<uint>(cur + 0x1B8, out var f1B8);
            Console.WriteLine($"  0x{cur:X16}  [+0x88]={f88:X8} [+0xA8]={fA8:X8} [+0x190]={f190:X8} [+0x1B8]={f1B8:X8}");
            if (!parent.TryGetValue(cur, out var par) || par == cur) break;
            cur = par;
        }
    }

    // Group by DefaultShift offset; rare offsets with children + plausible zoom are the map.
    Console.WriteLine($"\n{hits.Count} (0,-20) elements. Grouped by DefaultShift offset:");
    foreach (var g in hits.GroupBy(h => h.dsOff).OrderBy(g => g.Count()))
    {
        Console.WriteLine($"  DefaultShift@+0x{g.Key:X}: {g.Count()} element(s)");
        if (g.Count() <= 4) // likely the map (large+mini) — show details
            foreach (var h in g)
                Console.WriteLine($"      0x{h.el:X16}  children={h.children}  Zoom@+0x{h.dsOff + 0x38:X}={h.zoom:F3}");
    }
    Console.WriteLine("\nThe large map = a rare-offset element with children and a sensible Zoom.");
    Console.WriteLine("Confirm by toggling the map and re-running: the count/visibility of that group changes.");
    return 0;
}

// ── PoE2 top-level chain resolver ───────────────────────────────────────────
// AOB "Game States" → GameState → CurrentStatePtr StdVector @+0x08; its first element is the
// active InGameState. InGameState+0x290 → AreaInstance. AreaInstance+0x5A0 → LocalPlayer.
// Validated live (resolved LocalPlayer == the value-scanned player entity). Falls back to
// scanning the 12 States[] slots if the current-state vector doesn't validate.
static (nint gameState, nint inGameState, nint areaInstance, nint localPlayer) ResolveChain(
    ProcessHandle process, MemoryReader reader)
{
    foreach (var pattern in AobPatterns.GameStateRefs)
    foreach (var slot in AobScanner.ScanForResolvedAddresses(process, reader, pattern).Distinct())
    {
        var gameState = SafePtr(reader, slot);
        if (gameState == 0) continue;

        var candidates = new List<nint>();
        var vecFirst = SafePtr(reader, gameState + Poe2.GameState.CurrentStatePtr);
        if (vecFirst != 0) candidates.Add(SafePtr(reader, vecFirst));
        for (var i = 0; i < Poe2.GameState.StateSlotCount; i++)
            candidates.Add(SafePtr(reader, gameState + Poe2.GameState.States + (nint)(i * Poe2.GameState.StateSlotStride)));

        foreach (var inGameState in candidates)
        {
            if (inGameState == 0) continue;
            var areaInstance = SafePtr(reader, inGameState + Poe2.InGameState.AreaInstanceData);
            if (areaInstance == 0) continue;
            var localPlayer = SafePtr(reader, areaInstance + Poe2.AreaInstance.LocalPlayer);
            if (localPlayer == 0) continue;
            if (!ReadEntityMetadata(reader, localPlayer).StartsWith("Metadata/", StringComparison.Ordinal)) continue;
            return (gameState, inGameState, areaInstance, localPlayer);
        }
    }
    return (0, 0, 0, 0);
}

static int RunChainProbe(ProcessHandle process, MemoryReader reader)
{
    var (gameState, inGameState, areaInstance, localPlayer) = ResolveChain(process, reader);
    if (areaInstance == 0) { Console.Error.WriteLine("Could not resolve in-game chain (are you in game?)."); return 1; }
    Console.WriteLine($"GameState    : 0x{gameState:X16}");
    Console.WriteLine($"InGameState  : 0x{inGameState:X16}");
    Console.WriteLine($"AreaInstance : 0x{areaInstance:X16}");
    Console.WriteLine($"LocalPlayer  : 0x{localPlayer:X16}  ({ReadEntityMetadata(reader, localPlayer)})");
    return 0;
}

// ── Discovery: entity-list StdMap offset within AreaInstance ────────────────
// Scans [AreaInstance, +scan) for {ptr Head, int Size} pairs that validate as a std::map of
// entities: Head is a heap ptr whose Parent (root) leads to a node whose value is an Entity
// (metadata starts with "Metadata/"). Reports the offset(s) — these are AwakeEntities/Sleeping.
static int RunFindEntities(ProcessHandle process, MemoryReader reader, int scan)
{
    var (_, _, areaInstance, _) = ResolveChain(process, reader);
    if (areaInstance == 0) { Console.Error.WriteLine("Could not resolve chain (in game?)."); return 1; }
    Console.WriteLine($"AreaInstance 0x{areaInstance:X16} — scanning +0x0..+0x{scan:X} for entity std::maps...");

    var found = 0;
    for (var o = 0; o + 0x10 <= scan; o += 8)
    {
        var head = SafePtr(reader, areaInstance + o);
        if (head == 0) continue;
        if (!reader.TryReadStruct<int>(areaInstance + o + 8, out var size)) continue;
        if (size <= 0 || size > 100000) continue;

        var root = SafePtr(reader, head + Poe2.StdMapNode.Parent);
        if (root == 0) continue;
        // root node should be non-nil; its value should be an entity.
        if (!reader.TryReadStruct<byte>(root + Poe2.StdMapNode.IsNil, out var nil) || nil != 0) continue;
        var entityPtr = SafePtr(reader, root + Poe2.StdMapNode.ValueEntityPtr);
        var meta = ReadEntityMetadata(reader, entityPtr);
        if (!meta.StartsWith("Metadata/", StringComparison.Ordinal)) continue;

        found++;
        Console.WriteLine($"\n  +0x{o:X}: std::map size={size} head=0x{head:X16}  (root entity: {meta})");
        WalkEntityMap(reader, head, size);
    }
    if (found == 0) Console.WriteLine("  no entity std::map found in range — widen --window.");
    return 0;
}

// ── Discovery: terrain StdVectors within AreaInstance ───────────────────────
// Lists StdVector-looking triples {First,Last,End} with First≤Last≤End (heap), reporting byte
// count + a guess. The walkable grid is a big byte vector (≈ rows × bytesPerRow); an int right
// after a big vector is a BytesPerRow candidate. Helps locate the TerrainStruct.
static int RunFindTerrain(ProcessHandle process, MemoryReader reader, int scan)
{
    var (_, _, areaInstance, _) = ResolveChain(process, reader);
    if (areaInstance == 0) { Console.Error.WriteLine("Could not resolve chain (in game?)."); return 1; }
    Console.WriteLine($"AreaInstance 0x{areaInstance:X16} — scanning +0x0..+0x{scan:X} for StdVectors...");

    for (var o = 0; o + 24 <= scan; o += 8)
    {
        var first = SafePtr(reader, areaInstance + o);
        if (first == 0) continue;
        if (!reader.TryReadStruct<nint>(areaInstance + o + 8, out var last)) continue;
        if (!reader.TryReadStruct<nint>(areaInstance + o + 16, out var end)) continue;
        var u = (ulong)last;
        if (u < 0x10000 || u > 0x7FFFFFFFFFFF) continue;
        if ((long)last < (long)first || (long)end < (long)last) continue;
        var bytes = (long)last - (long)first;
        if (bytes < 0x200 || bytes > 0x4000000) continue;       // big-ish allocations only
        reader.TryReadStruct<int>(areaInstance + o + 24, out var trailingInt); // BytesPerRow candidate
        Console.WriteLine($"  +0x{o:X4}: vec first=0x{first:X12} bytes={bytes} (0x{bytes:X})  nextInt={trailingInt}");
    }
    Console.WriteLine("Look for a large byte vector whose size ≈ gridRows × bytesPerRow (nextInt≈row stride).");
    return 0;
}

// BFS over the MSVC std::map red-black tree. Node: Left@0, Parent@8, Right@0x10, IsNil@0x19;
// Data@0x20 = key{uint id}, value{IntPtr EntityPtr}@0x28. Leaf children point at the nil sentinel.
static void WalkEntityMap(MemoryReader reader, nint head, int size)
{
    if (head == 0 || size <= 0 || size > 200000) return;
    var root = SafePtr(reader, head + Poe2.StdMapNode.Parent);
    var queue = new Queue<nint>();
    queue.Enqueue(root);
    var seen = 0; var printed = 0; var visited = new HashSet<nint>();
    while (queue.Count > 0 && seen < size + 8 && visited.Count < 300000)
    {
        var node = queue.Dequeue();
        if (node == 0 || node == head || !visited.Add(node)) continue;
        if (!reader.TryReadStruct<byte>(node + Poe2.StdMapNode.IsNil, out var isNil) || isNil != 0) continue;
        seen++;

        reader.TryReadStruct<uint>(node + Poe2.StdMapNode.KeyId, out var id);
        var entityPtr = SafePtr(reader, node + Poe2.StdMapNode.ValueEntityPtr);
        if (printed < 14 && entityPtr != 0 && id < Poe2.EntityList.VisualIdThreshold)
        {
            var meta = ReadEntityMetadata(reader, entityPtr);
            if (meta.Length > 0)
            {
                Console.WriteLine($"      id {id,-10} 0x{entityPtr:X16}  {meta}");
                printed++;
            }
        }
        queue.Enqueue(SafePtr(reader, node + Poe2.StdMapNode.Left));
        queue.Enqueue(SafePtr(reader, node + Poe2.StdMapNode.Right));
    }
    Console.WriteLine($"      … walked {seen} non-nil nodes (printed first {printed} real entities).");
}

// Safe pointer read — returns 0 on any failure (never throws). Also rejects obviously-bad
// pointers (non-canonical / low addresses) so garbage from a wrong chain branch can't propagate.
static nint SafePtr(MemoryReader reader, nint addr)
{
    if (!reader.TryReadStruct<nint>(addr, out var p)) return 0;
    var u = (ulong)p;
    if (u < 0x10000 || u > 0x7FFFFFFFFFFF) return 0; // user-mode heap range sanity
    return p;
}

// Resolve an entity's metadata path via EntityDetails (ptr @ +0x08) → name StdWString @ +0x08.
static string ReadEntityMetadata(MemoryReader reader, nint entity)
{
    if (entity == 0) return "";
    var detailsPtr = SafePtr(reader, entity + Poe2.Entity.EntityDetailsPtr);
    if (detailsPtr == 0) return "";
    return ReadStdWString(reader, detailsPtr + Poe2.EntityDetails.Name);
}

// Read a PoE/MSVC std::wstring (SSO): Length (chars) at +0x10; inline UTF-16 at base when
// Length < 8, otherwise Buffer (at +0x00) is a pointer to the chars.
static string ReadStdWString(MemoryReader reader, nint addr)
{
    if (!reader.TryReadStruct<int>(addr + 0x10, out var len) || len <= 0 || len > 1024) return "";
    if (len < 8) return reader.ReadStringUtf16(addr, len);
    var ptr = SafePtr(reader, addr);
    return ptr == 0 ? "" : reader.ReadStringUtf16(ptr, len);
}

static int RunValueScan(MemoryReader reader, int hp, int? mana)
{
    Console.WriteLine($"Value-scanning for LifeComponent (hp={hp}{(mana.HasValue ? $", mana={mana}" : "")})...");
    var matches = LifeValidator.FindCandidates(reader, hp, mana,
        onProgress: p =>
        {
            if (p.RegionsScanned % 20 == 0 || p.RegionsScanned == p.TotalRegions)
                Console.Write($"\r  {p.RegionsScanned}/{p.TotalRegions} regions  {p.BytesScanned / 1024 / 1024} MB  {p.CandidatesFound} hit(s)   ");
        });
    Console.WriteLine();

    if (matches.Count == 0)
    {
        Console.Error.WriteLine("No match. HP must equal the current value at scan time; stand still in town.");
        return 1;
    }

    Console.WriteLine($"{matches.Count} candidate Life component(s):");
    foreach (var m in matches)
        Console.WriteLine($"  Life @ 0x{m.LifeComponentAddress:X16}  owner(entity) @ 0x{m.OwnerAddress:X16}");
    Console.WriteLine("Use --entity <owner> to walk the entity, or --chain to resolve roots via AOB.");
    return 0;
}

static int RunDump(MemoryReader reader, nint addr, int len)
{
    Console.WriteLine($"Dumping 0x{len:X} bytes @ 0x{addr:X16}:");
    var buf = new byte[len];
    if (reader.TryReadBytes(addr, buf) != len)
    {
        Console.Error.WriteLine("Read failed (or partial).");
        return 1;
    }
    for (var i = 0; i < len; i += 16)
    {
        var n = Math.Min(16, len - i);
        var hex = string.Join(' ', Enumerable.Range(0, n).Select(j => buf[i + j].ToString("X2")));
        Console.WriteLine($"  +0x{i:X3}  {hex}");
    }
    return 0;
}

static int RunVerify(ProcessHandle process, MemoryReader reader)
{
    nint slot = 0;
    foreach (var pat in AobPatterns.GameStateRefs)
    {
        foreach (var s in AobScanner.ScanForResolvedAddresses(process, reader, pat).Distinct())
        {
            if (new Poe2Live(reader, s).TryResolve(out _, out _, out _)) { slot = s; break; }
        }
        if (slot != 0) break;
    }
    if (slot == 0) { Console.Error.WriteLine("FAIL: Could not resolve GameState slot / in-game chain."); return 1; }

    var live = new Poe2Live(reader, slot);
    if (!live.TryResolve(out var igs, out var ai, out var lp))
    { Console.Error.WriteLine("FAIL: TryResolve returned false."); return 1; }

    Console.WriteLine($"GameStateSlot : 0x{slot:X16}");
    Console.WriteLine($"InGameState   : 0x{igs:X16}");
    Console.WriteLine($"AreaInstance  : 0x{ai:X16}");
    Console.WriteLine($"LocalPlayer   : 0x{lp:X16}");
    Console.WriteLine($"Area          : code='{live.AreaCode(ai)}'  level={live.AreaLevel(ai)}  hash=0x{live.AreaHash(ai):X8}");
    Console.WriteLine($"Player        : name='{live.PlayerName(lp)}'  level={live.PlayerLevel(lp)}  grid={live.PlayerGrid(lp)}");
    var vit = live.PlayerVitals(lp);
    Console.WriteLine(vit is { } v
        ? $"Vitals        : HP={v.HpCur}/{v.HpUnreserved} ({v.HpPct:F0}%)  Mana={v.ManaCur}/{v.ManaUnreserved} ({v.ManaPct:F0}%)  ES={v.EsCur}/{v.EsUnreserved} ({v.EsPct:F0}%)"
        : "Vitals        : <null>");
    var ents = live.Entities(ai);
    Console.WriteLine($"Entities      : {ents.Count} ({string.Join(", ", ents.GroupBy(e => e.Category).Select(g => $"{g.Key}={g.Count()}"))})");
    foreach (var tr in ents.Where(e => e.Category == Poe2Live.EntityCategory.Transition))
        Console.WriteLine($"  Transition  : id={tr.Id} grid=({tr.Grid.X:F1},{tr.Grid.Y:F1}) targetable={tr.IsTargetable} meta=\"{tr.Metadata}\"");
    foreach (var e in ents.Where(e => e.Category is Poe2Live.EntityCategory.Chest or Poe2Live.EntityCategory.Loot or Poe2Live.EntityCategory.Npc or Poe2Live.EntityCategory.Object or Poe2Live.EntityCategory.Other && (e.Category is Poe2Live.EntityCategory.Chest or Poe2Live.EntityCategory.Loot or Poe2Live.EntityCategory.Npc || e.IsTargetable || e.Poi)))
        Console.WriteLine($"  Entity      : id={e.Id} cat={e.Category} grid=({e.Grid.X:F1},{e.Grid.Y:F1}) tgt={e.IsTargetable} open={e.Opened} poi={e.Poi} meta=\"{e.Metadata}\"");
    var terr = live.Terrain(ai);
    Console.WriteLine(terr is { } t ? $"Terrain       : {t.Width}x{t.Height} ({t.Walkable.Count(b => b != 0)} walkable cells)" : "Terrain       : <null>");
    var lms = live.Landmarks(ai);
    Console.WriteLine($"Landmarks     : {lms.Count}");
    foreach (var lm in lms)
        Console.WriteLine($"  Landmark    : name=\"{lm.Name}\" grid=({lm.Center.X:F1},{lm.Center.Y:F1}) path=\"{lm.Path}\"");
    var gls = live.ReadGroundLabels(igs);
    Console.WriteLine($"GroundLabels  : {gls.Count}");
    foreach (var gl in gls.Take(20))
        Console.WriteLine($"  Label       : text=\"{gl.Text}\" meta=\"{gl.Metadata}\" rect=({gl.X:F0},{gl.Y:F0},{gl.Width:F0}x{gl.Height:F0})");
    var map = live.ReadMap(igs, ai);
    Console.WriteLine($"MapUI         : visible={map.IsVisible} shift=({map.ShiftX:F1},{map.ShiftY:F1}) zoom={map.Zoom:F3}  minimapAvail={live.GameMinimap.Available} minimapZoom={live.GameMinimap.Zoom:F3}");
    var cam = live.CameraMatrix(igs);
    Console.WriteLine(cam != null ? $"CameraMatrix  : OK (m0={cam[0]:F5}, m5={cam[5]:F5}, m15={cam[15]:F2})" : "CameraMatrix  : <null>");
    Console.WriteLine("\nCheats:");
    var cm = new POE2Radar.Core.Cheats.CheatManager(process, reader);
    cm.ScanAndResolve();
    return 0;
}

static int RunAobScan(ProcessHandle process, MemoryReader reader)
{
    if (AobPatterns.IngameStateRefs.Length == 0)
    {
        Console.Error.WriteLine("No AOB patterns committed yet (AobPatterns.IngameStateRefs is empty).");
        Console.Error.WriteLine("Discover a PoE2 IngameState pattern first, then add it to AobPatterns.cs.");
        return 1;
    }
    foreach (var pattern in AobPatterns.IngameStateRefs)
    {
        Console.WriteLine($"Scanning pattern: {pattern}");
        var slots = AobScanner.ScanForResolvedAddresses(process, reader, pattern);
        foreach (var slot in slots)
            Console.WriteLine($"  slot @ 0x{slot:X16}  -> 0x{(reader.TryReadStruct<nint>(slot, out var v) ? v : 0):X16}");
    }
    return 0;
}

// ── Probe NPC: live-verify NpcComponent.MarkerEnabled (+0x20) across all NPCs in the area ──
static int RunProbeNpc(ProcessHandle process, MemoryReader reader)
{
    var (_, igs, ai, lp) = ResolveChain(process, reader);
    if (ai == 0) { Console.Error.WriteLine("Could not resolve in-game chain (are you in game?)."); return 1; }
    Console.WriteLine($"InGameState 0x{igs:X16}  AreaInstance 0x{ai:X16}  LocalPlayer 0x{lp:X16}");

    var head = SafePtr(reader, ai + Poe2.AreaInstance.AwakeEntities);
    reader.TryReadStruct<int>(ai + Poe2.AreaInstance.AwakeEntities + 8, out var size);
    if (head == 0 || size <= 0) { Console.Error.WriteLine("No awake entities found."); return 1; }

    var npcs = new List<(uint id, nint addr, string meta, byte? targetable, nint iconAddr, int? iconCompleted, nint npcComp, byte? marker, byte[]? npcDump)>();
    var queue = new Queue<nint>();
    queue.Enqueue(SafePtr(reader, head + Poe2.StdMapNode.Parent));
    var visited = new HashSet<nint>();
    var nodeBuf = new byte[0x30];

    while (queue.Count > 0 && visited.Count < 200000)
    {
        var node = queue.Dequeue();
        if (node == 0 || node == head || !visited.Add(node)) continue;
        if (reader.TryReadBytes(node, nodeBuf) < nodeBuf.Length) continue;
        if (nodeBuf[Poe2.StdMapNode.IsNil] != 0) continue;

        var id = BitConverter.ToUInt32(nodeBuf, Poe2.StdMapNode.KeyId);
        var entity = (nint)BitConverter.ToInt64(nodeBuf, Poe2.StdMapNode.ValueEntityPtr);
        queue.Enqueue((nint)BitConverter.ToInt64(nodeBuf, Poe2.StdMapNode.Left));
        queue.Enqueue((nint)BitConverter.ToInt64(nodeBuf, Poe2.StdMapNode.Right));

        if (entity == 0 || id >= Poe2.EntityList.VisualIdThreshold) continue;
        var meta = ReadEntityMetadata(reader, entity);
        var isNpcMeta = meta.Contains("/NPC/", StringComparison.OrdinalIgnoreCase);
        var npcComp = isNpcMeta || !meta.Contains("/Terrain/", StringComparison.OrdinalIgnoreCase)
            ? ResolveComponentAddr(reader, entity, "NPC")
            : 0;
        if (!isNpcMeta && npcComp == 0) continue;

        byte? targetable = null;
        var targAddr = ResolveComponentAddr(reader, entity, "Targetable");
        if (targAddr != 0 && reader.TryReadStruct<byte>(targAddr + Poe2.Targetable.IsTargetable, out var tVal))
            targetable = tVal;

        int? iconCompleted = null;
        var iconAddr = ResolveComponentAddr(reader, entity, "MinimapIcon");
        if (iconAddr != 0 && reader.TryReadStruct<int>(iconAddr + Poe2.MinimapIcon.CompletedState, out var icVal))
            iconCompleted = icVal;

        byte? marker = null;
        byte[]? dump = null;
        if (npcComp != 0)
        {
            if (reader.TryReadStruct<byte>(npcComp + Poe2.NpcComponent.MarkerEnabled, out var mVal))
                marker = mVal;
            var raw = new byte[0x40];
            if (reader.TryReadBytes(npcComp, raw) == raw.Length)
                dump = raw;
        }

        npcs.Add((id, entity, meta, targetable, iconAddr, iconCompleted, npcComp, marker, dump));
    }

    Console.WriteLine($"Found {npcs.Count} NPC entity(ies) in AwakeEntities (map size={size}):\n");
    foreach (var n in npcs.OrderByDescending(x => x.marker ?? 0).ThenBy(x => x.meta, StringComparer.Ordinal))
    {
        var targStr = n.targetable.HasValue ? $"{n.targetable.Value} (0x{n.targetable.Value:X2})" : "<none>";
        var iconStr = n.iconAddr != 0
            ? $"0x{n.iconAddr:X16} completed@+0x{Poe2.MinimapIcon.CompletedState:X}={(n.iconCompleted.HasValue ? n.iconCompleted.Value.ToString() : "?")}"
            : "<none>";
        var npcStr = n.npcComp != 0
            ? $"0x{n.npcComp:X16} MarkerEnabled@+0x{Poe2.NpcComponent.MarkerEnabled:X}={(n.marker.HasValue ? $"{n.marker.Value} (0x{n.marker.Value:X2})" : "?")}"
            : "<none>";

        Console.WriteLine($"NPC id={n.id} (0x{n.id:X})  addr=0x{n.addr:X16}  {n.meta}");
        Console.WriteLine($"  Targetable(+0x{Poe2.Targetable.IsTargetable:X})={targStr}  MinimapIcon={iconStr}");
        Console.WriteLine($"  NPC={npcStr}");
        if (n.npcDump is not null)
            PrintHexDump(n.npcDump, "    ");
    }

    var withMarker = npcs.Count(x => x.marker is > 0);
    var withoutMarker = npcs.Count(x => x.marker == 0);
    Console.WriteLine($"\nSummary: {npcs.Count} NPCs ({withMarker} with MarkerEnabled!=0, {withoutMarker} with MarkerEnabled==0).");
    return 0;
}

static int RunProbeLoginUi(ProcessHandle process, MemoryReader reader)
{
    nint gs = 0;
    foreach (var pattern in AobPatterns.GameStateRefs)
    {
        foreach (var slot in AobScanner.ScanForResolvedAddresses(process, reader, pattern).Distinct())
        {
            var cand = SafePtr(reader, slot);
            if (cand == 0) continue;
            var vf = SafePtr(reader, cand + Poe2.GameState.CurrentStatePtr);
            if (vf != 0) { gs = cand; break; }
        }
        if (gs != 0) break;
    }
    if (gs == 0) { Console.Error.WriteLine("Could not resolve GameState ptr."); return 1; }

    // Also verify Poe2Live.ReadLoginUiSnapshot() directly against the live process!
    nint gsSlot = 0;
    foreach (var pattern in AobPatterns.GameStateRefs)
    {
        foreach (var s in AobScanner.ScanForResolvedAddresses(process, reader, pattern).Distinct())
        {
            if (SafePtr(reader, s) == gs) { gsSlot = s; break; }
        }
        if (gsSlot != 0) break;
    }
    if (gsSlot != 0)
    {
        var live = new Poe2Live(reader, gsSlot);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var snap = live.ReadLoginUiSnapshot();
        sw.Stop();
        Console.WriteLine($"[Poe2Live.ReadLoginUiSnapshot] elapsed={sw.Elapsed.TotalMilliseconds:F2}ms isLogin={snap.IsLoginScreen} isCharSelect={snap.IsCharacterSelectScreen} connecting={snap.IsConnectingOrQueue} unlock2FA={snap.HasUnlockOrVerificationPrompt} canvasH={snap.CanvasHeight}");
        if (snap.UsernameBox is { } u) { var p = Poe2Live.UiNodeToClientPixel(u, 1920, 1080, snap.CanvasHeight); Console.WriteLine($"  UsernameBox : ui=({u.X:0.#},{u.Y:0.#} {u.Width:0.#}x{u.Height:0.#}) -> 1080p=({p.X},{p.Y})"); }
        if (snap.PasswordBox is { } pw) { var p = Poe2Live.UiNodeToClientPixel(pw, 1920, 1080, snap.CanvasHeight); Console.WriteLine($"  PasswordBox : ui=({pw.X:0.#},{pw.Y:0.#} {pw.Width:0.#}x{pw.Height:0.#}) -> 1080p=({p.X},{p.Y})"); }
        if (snap.LoginButton is { } lb) { var p = Poe2Live.UiNodeToClientPixel(lb, 1920, 1080, snap.CanvasHeight); Console.WriteLine($"  LoginButton : ui=({lb.X:0.#},{lb.Y:0.#} {lb.Width:0.#}x{lb.Height:0.#}) -> 1080p=({p.X},{p.Y})"); }
        if (snap.PlayButton is { } pb) { var p = Poe2Live.UiNodeToClientPixel(pb, 1920, 1080, snap.CanvasHeight); Console.WriteLine($"  PlayButton  : \"{pb.Text}\" ui=({pb.X:0.#},{pb.Y:0.#} {pb.Width:0.#}x{pb.Height:0.#}) -> 1080p=({p.X},{p.Y})"); }
        for (var ci = 0; ci < snap.CharacterEntries.Count; ci++)
        {
            var ce = snap.CharacterEntries[ci];
            var p = Poe2Live.UiNodeToClientPixel(ce, 1920, 1080, snap.CanvasHeight);
            Console.WriteLine($"  Char[{ci}]     : \"{ce.Text}\" ui=({ce.X:0.#},{ce.Y:0.#} {ce.Width:0.#}x{ce.Height:0.#}) -> 1080p=({p.X},{p.Y})");
        }
        if (snap.HasErrorDialog) Console.WriteLine($"  ErrorDialog : title=\"{snap.DialogTitle}\" msg=\"{snap.DialogMessage}\"");
    }

    var vecFirst = SafePtr(reader, gs + Poe2.GameState.CurrentStatePtr);
    var vecLast = SafePtr(reader, gs + Poe2.GameState.CurrentStatePtr + 8);
    var curCount = (vecFirst != 0 && vecLast > vecFirst && (vecLast - vecFirst) <= 64) ? (int)((vecLast - vecFirst) / 8) : 0;
    Console.WriteLine($"GameState=0x{gs:X16} CurrentStates({curCount}):");
    var activeStates = new List<nint>();
    for (var i = 0; i < curCount; i++)
    {
        var st = SafePtr(reader, vecFirst + i * 8);
        Console.WriteLine($"  Current[{i}] = 0x{st:X16}");
        if (st != 0) activeStates.Add(st);
    }

    Console.WriteLine("GameState.States[0..12]:");
    for (var i = 0; i < Poe2.GameState.StateSlotCount; i++)
    {
        var st = SafePtr(reader, gs + Poe2.GameState.States + i * Poe2.GameState.StateSlotStride);
        var mark = activeStates.Contains(st) ? " <-- ACTIVE" : "";
        var rootHint = "";
        if (st != 0)
        {
            var sb = new byte[0x400];
            if (reader.TryReadBytes(st, sb) >= 0x100)
            {
                for (var off = 0; off + 8 <= sb.Length; off += 8)
                {
                    var p = (nint)BitConverter.ToInt64(sb, off);
                    if (!IsUserPtr(p) || ((ulong)p & 7) != 0) continue;
                    if (SafePtr(reader, p + Poe2.UiElement.Self) != p) continue;
                    var rn = ReadStdWStringAt(reader, p + Poe2.UiElement.ElementName);
                    if (!string.IsNullOrEmpty(rn)) { rootHint = $"  (+0x{off:X3} \"{rn}\")"; break; }
                }
            }
        }
        Console.WriteLine($"  States[{i,2}] = 0x{st:X16}{mark}{rootHint}");
    }

    foreach (var st in activeStates)
    {
        Console.WriteLine($"\nScanning active state 0x{st:X16} [0x0..0x600) for UiRoot pointers (where *(ptr+0x08)==ptr):");
        var buf = new byte[0x600];
        if (reader.TryReadBytes(st, buf) < 0x100) continue;
        var foundRoots = new HashSet<nint>();
        for (var off = 0; off + 8 <= buf.Length; off += 8)
        {
            var p = (nint)BitConverter.ToInt64(buf, off);
            if (!IsUserPtr(p) || ((ulong)p & 7) != 0) continue;
            var self = SafePtr(reader, p + Poe2.UiElement.Self);
            if (self != p) continue;
            if (!foundRoots.Add(p)) continue;

            var childFirst = SafePtr(reader, p + Poe2.UiElement.Children);
            var childLast = SafePtr(reader, p + Poe2.UiElement.Children + 8);
            var childCnt = (childFirst != 0 && childLast >= childFirst && (childLast - childFirst) <= 8192)
                ? (int)((childLast - childFirst) / 8)
                : -1;
            reader.TryReadStruct<float>(p + Poe2.UiElementTextAndRect.Width, out var rw);
            reader.TryReadStruct<float>(p + Poe2.UiElementTextAndRect.Height, out var rh);
            var rName = ReadStdWStringAt(reader, p + Poe2.UiElement.ElementName);
            Console.WriteLine($"  [UiRoot!] State+0x{off:X3} -> 0x{p:X16} name=\"{rName}\" size=({rw:0.#}x{rh:0.#}) children={childCnt}");

            // Walk visible tree and print elements with text or meaningful names/input size
            var q = new Queue<(nint node, int depth, float ox, float oy, bool vis)>();
            q.Enqueue((p, 0, 0f, 0f, true));
            var visSet = new HashSet<nint>();
            var printed = 0;
            while (q.Count > 0 && visSet.Count < 8000)
            {
                var (node, depth, ox, oy, pvis) = q.Dequeue();
                if (node == 0 || !visSet.Add(node)) continue;
                var localVis = reader.TryReadStruct<uint>(node + Poe2.UiElement.Flags, out var fl)
                    && (fl & (1u << Poe2.UiElement.FlagVisibleBit)) != 0;
                var cvis = depth == 0 ? true : (pvis && localVis);
                if (!cvis) continue;

                reader.TryReadStruct<float>(node + Poe2.UiElementTextAndRect.PosX, out var px);
                reader.TryReadStruct<float>(node + Poe2.UiElementTextAndRect.PosY, out var py);
                reader.TryReadStruct<float>(node + Poe2.UiElementTextAndRect.Width, out var nw);
                reader.TryReadStruct<float>(node + Poe2.UiElementTextAndRect.Height, out var nh);
                var ax = depth == 0 ? 0f : ox + (float.IsFinite(px) ? px : 0f);
                var ay = depth == 0 ? 0f : oy + (float.IsFinite(py) ? py : 0f);
                var name = ReadStdWStringAt(reader, node + Poe2.UiElement.ElementName);
                var text = ReadStdWStringAt(reader, node + Poe2.UiElementTextAndRect.TextStdWString);

                if (printed < 120 && (!string.IsNullOrWhiteSpace(text) || !string.IsNullOrWhiteSpace(name)))
                {
                    var cleanT = (text ?? "").Replace("\r", "\\r").Replace("\n", "\\n");
                    if (cleanT.Length > 60) cleanT = cleanT[..60] + "...";
                    Console.WriteLine($"    d={depth,2} ({ax,6:0.#},{ay,6:0.#}) {nw,6:0.#}x{nh,-5:0.#} name=\"{name}\" text=\"{cleanT}\"");
                    printed++;
                }

                var cf = SafePtr(reader, node + Poe2.UiElement.Children);
                var cl = SafePtr(reader, node + Poe2.UiElement.Children + 8);
                if (cf != 0 && cl > cf && (cl - cf) <= 4096)
                {
                    var cnt = (int)((cl - cf) / 8);
                    for (var ci = 0; ci < cnt; ci++)
                    {
                        var ch = SafePtr(reader, cf + ci * 8);
                        if (ch != 0) q.Enqueue((ch, depth + 1, ax, ay, cvis));
                    }
                }
            }
            Console.WriteLine($"    (total visible walked={visSet.Count}, printed={printed})");
        }
    }
    return 0;
}

static string ReadStdWStringAt(MemoryReader reader, nint addr)
{
    var raw = new byte[32];
    if (reader.TryReadBytes(addr, raw) < 32) return "";
    var len = BitConverter.ToInt64(raw, 16);
    var cap = BitConverter.ToInt64(raw, 24);
    if (len <= 0 || len > 256 || cap < len || cap > 4096) return "";
    byte[] chars;
    if (cap >= 8)
    {
        var ptr = (nint)BitConverter.ToInt64(raw, 0);
        if (!IsUserPtr(ptr)) return "";
        chars = new byte[len * 2];
        if (reader.TryReadBytes(ptr, chars) < chars.Length) return "";
    }
    else
    {
        chars = raw[..(int)(len * 2)];
    }
    return System.Text.Encoding.Unicode.GetString(chars);
}

// ── Probe UI: walk UiRoot and scan for StdWString text, screen-space rect floats, and Parent ptr ──
static int RunProbeUi(ProcessHandle process, MemoryReader reader, string? textFilter, bool includeAll)
{
    var (_, igs, _, _) = ResolveChain(process, reader);
    if (igs == 0) { Console.Error.WriteLine("Could not resolve in-game chain (are you in game?)."); return 1; }

    var uiRoot = SafePtr(reader, igs + Poe2.InGameState.UiRoot);
    if (uiRoot == 0) { Console.Error.WriteLine($"UiRoot at InGameState+0x{Poe2.InGameState.UiRoot:X} is null."); return 1; }

    reader.TryReadStruct<uint>(uiRoot + Poe2.UiElement.Flags, out var rootFlags);
    Console.WriteLine($"InGameState 0x{igs:X16}  UiRoot 0x{uiRoot:X16}  flags=0x{rootFlags:X8}  filter={(textFilter is null ? "<none (top visible grouped by rootChildIndex)>" : $"\"{textFilter}\"")}  all={includeAll}");

    var queue = new Queue<(nint node, nint parent, int depth, int rootChildIndex, bool chainVisible)>();
    queue.Enqueue((uiRoot, 0, 0, -1, true));
    var visited = new HashSet<nint>();

    var body = new byte[0x420];
    var strScratch = new byte[256];
    var matches = new List<(nint node, nint parent, int depth, int rootChildIndex, bool localVis, bool chainVis, int textOff, string text, List<int> parentOffs, List<(int off, float x, float y)> posCand, List<(int off, float w, float h)> sizeCand)>();
    var scannedNodes = 0;

    while (queue.Count > 0 && visited.Count < 30000)
    {
        var (node, parent, depth, rootChildIndex, parentChainVis) = queue.Dequeue();
        if (node == 0 || !visited.Add(node)) continue;

        var localVis = reader.TryReadStruct<uint>(node + Poe2.UiElement.Flags, out var flags)
            && (flags & (1u << Poe2.UiElement.FlagVisibleBit)) != 0;
        var chainVis = depth == 0 ? true : (parentChainVis && localVis);

        var first = SafePtr(reader, node + Poe2.UiElement.Children);
        if (first != 0 && reader.TryReadStruct<nint>(node + Poe2.UiElement.Children + 8, out var last))
        {
            var childCount = ((long)last - (long)first) / 8;
            if (childCount is > 0 and <= 8192)
            {
                for (long k = 0; k < childCount; k++)
                {
                    var child = SafePtr(reader, first + (nint)(k * 8));
                    if (child == 0) continue;
                    var rci = depth == 0 ? (int)k : rootChildIndex;
                    queue.Enqueue((child, node, depth + 1, rci, chainVis));
                }
            }
        }

        if (!includeAll && !chainVis) continue;
        scannedNodes++;

        var n = reader.TryReadBytes(node, body);
        if (n < 0x20) continue;

        var textHits = new List<(int off, string text)>();
        var maxTextOff = Math.Min(0x400, n - 0x20);
        for (var off = 0; off <= maxTextOff; off += 8)
        {
            if (!TryReadPlausibleStdWString(reader, body, n, off, strScratch, out var txt)) continue;
            if (textFilter is not null && !txt.Contains(textFilter, StringComparison.OrdinalIgnoreCase)) continue;
            textHits.Add((off, txt));
        }

        if (textHits.Count == 0) continue;

        var parentOffs = new List<int>();
        if (parent != 0)
        {
            var maxParOff = Math.Min(0x300, n - 8);
            for (var off = 0; off <= maxParOff; off += 8)
                if (BitConverter.ToInt64(body, off) == (long)parent)
                    parentOffs.Add(off);
        }

        var posCand = new List<(int off, float x, float y)>();
        var sizeCand = new List<(int off, float w, float h)>();
        var maxFloatOff = Math.Min(0x300, n - 8);
        for (var off = 0; off <= maxFloatOff; off += 4)
        {
            var a = BitConverter.ToSingle(body, off);
            var b = BitConverter.ToSingle(body, off + 4);
            if (!float.IsFinite(a) || !float.IsFinite(b)) continue;

            if (a >= 0f && a <= 3840f && b >= 0f && b <= 2160f &&
                (a == 0f || a >= 1f) && (b == 0f || b >= 1f) && (a >= 1f || b >= 1f))
                posCand.Add((off, a, b));

            if (a >= 10f && a <= 2000f && b >= 10f && b <= 1200f)
                sizeCand.Add((off, a, b));
        }

        foreach (var (textOff, txt) in textHits)
            matches.Add((node, parent, depth, rootChildIndex, localVis, chainVis, textOff, txt, parentOffs, posCand, sizeCand));
    }

    Console.WriteLine($"Walked {visited.Count} UiElement(s), scanned {scannedNodes}, found {matches.Count} text hit(s).\n");

    static string EscapePreview(string s)
    {
        var clean = s.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
        return clean.Length > 90 ? clean[..90] + "..." : clean;
    }

    static string FormatOffs(List<int> offs) =>
        offs.Count == 0 ? "<none>" : string.Join(", ", offs.Select(o => $"+0x{o:X}"));

    static string FormatPairs(List<(int off, float a, float b)> pairs, int max = 6) =>
        pairs.Count == 0
            ? "<none>"
            : string.Join(" ", pairs.Take(max).Select(p => $"+0x{p.off:X}=({p.a:0.#},{p.b:0.#})"))
              + (pairs.Count > max ? $" (+{pairs.Count - max} more)" : "");

    if (textFilter is not null)
    {
        foreach (var m in matches.Take(60))
        {
            Console.WriteLine($"[rootChild={m.rootChildIndex} depth={m.depth} vis={(m.chainVis ? "Y" : (m.localVis ? "local" : "N"))}] node=0x{m.node:X16} parent=0x{m.parent:X16}");
            Console.WriteLine($"  text@+0x{m.textOff:X3} : \"{EscapePreview(m.text)}\"");
            Console.WriteLine($"  parentOff  : {FormatOffs(m.parentOffs)}");
            Console.WriteLine($"  pos(x,y)   : {FormatPairs(m.posCand)}");
            Console.WriteLine($"  size(w,h)  : {FormatPairs(m.sizeCand)}");
        }
        if (matches.Count > 60)
            Console.WriteLine($"... ({matches.Count - 60} more hits omitted; narrow --text to see all)");
    }
    else
    {
        foreach (var grp in matches.GroupBy(m => m.rootChildIndex).OrderByDescending(g => g.Count()).Take(20))
        {
            Console.WriteLine($"=== rootChildIndex={grp.Key} ({grp.Count()} text hits) ===");
            foreach (var m in grp.Take(6))
            {
                Console.WriteLine($"  depth={m.depth} node=0x{m.node:X16} text@+0x{m.textOff:X3}=\"{EscapePreview(m.text)}\"");
                Console.WriteLine($"    parentOff={FormatOffs(m.parentOffs)}  pos={FormatPairs(m.posCand, 4)}  size={FormatPairs(m.sizeCand, 4)}");
            }
        }
    }

    if (matches.Count > 0)
    {
        var textHist = matches.GroupBy(m => m.textOff).OrderByDescending(g => g.Count()).Take(8);
        var parHist = matches.SelectMany(m => m.parentOffs).GroupBy(o => o).OrderByDescending(g => g.Count()).Take(6);
        var posHist = matches.SelectMany(m => m.posCand.Select(p => p.off)).GroupBy(o => o).OrderByDescending(g => g.Count()).Take(8);
        var sizeHist = matches.SelectMany(m => m.sizeCand.Select(p => p.off)).GroupBy(o => o).OrderByDescending(g => g.Count()).Take(8);

        Console.WriteLine("\n--- Offset frequency summary across matched UI elements ---");
        Console.WriteLine("  TextStdWString : " + string.Join(", ", textHist.Select(g => $"+0x{g.Key:X}({g.Count()})")));
        Console.WriteLine("  ParentPtr      : " + string.Join(", ", parHist.Select(g => $"+0x{g.Key:X}({g.Count()})")));
        Console.WriteLine("  Pos(x,y)       : " + string.Join(", ", posHist.Select(g => $"+0x{g.Key:X}({g.Count()})")));
        Console.WriteLine("  Size(w,h)      : " + string.Join(", ", sizeHist.Select(g => $"+0x{g.Key:X}({g.Count()})")));
    }

    return 0;
}

// ── Probe Quests: scan ServerData [0x0000..0x3000) for QuestStates StdMap / StdVector candidates ──
static int RunProbeQuests(ProcessHandle process, MemoryReader reader)
{
    var (_, _, ai, _) = ResolveChain(process, reader);
    if (ai == 0) { Console.Error.WriteLine("Could not resolve in-game chain (are you in game?)."); return 1; }

    var serverData = SafePtr(reader, ai + Poe2.AreaInstance.ServerDataPtr);
    if (serverData == 0)
    {
        Console.Error.WriteLine($"ServerData at AreaInstance+0x{Poe2.AreaInstance.ServerDataPtr:X} is null.");
        return 1;
    }

    const int scanSize = 0x3000;
    const int chunkSize = 0x200;
    Console.WriteLine($"AreaInstance 0x{ai:X16}  ServerData(*+0x{Poe2.AreaInstance.ServerDataPtr:X}) 0x{serverData:X16}");
    Console.WriteLine($"Scanning ServerData [0x0000..0x{scanSize:X}) in 8-byte steps...\n");

    var sdBuf = new byte[scanSize];
    var chunkOk = new bool[scanSize / chunkSize];
    var readableBytes = 0;
    for (var off = 0; off < scanSize; off += chunkSize)
    {
        if (reader.TryReadBytes(serverData + off, sdBuf.AsSpan(off, chunkSize)) == chunkSize)
        {
            chunkOk[off / chunkSize] = true;
            readableBytes += chunkSize;
        }
    }
    Console.WriteLine($"Readable ServerData span: 0x{readableBytes:X} / 0x{scanSize:X} bytes.\n");

    bool RangeOk(int off, int len)
    {
        var startChunk = off / chunkSize;
        var endChunk = (off + len - 1) / chunkSize;
        for (var c = startChunk; c <= endChunk; c++)
            if (c < 0 || c >= chunkOk.Length || !chunkOk[c]) return false;
        return true;
    }

    // Part 1: plausible StdMap {HeadPtr, Size}
    var mapCandidates = new List<(int off, nint head, long size, nint root)>();
    var headBuf = new byte[0x20];
    for (var o = 0; o + 0x10 <= scanSize; o += 8)
    {
        if (!RangeOk(o, 0x10)) continue;
        var head = (nint)BitConverter.ToInt64(sdBuf, o);
        var size = BitConverter.ToInt64(sdBuf, o + 8);
        if (!IsUserPtr(head) || ((ulong)head & 7) != 0) continue;
        if (size is < 1 or > 4000) continue;

        if (reader.TryReadBytes(head, headBuf) != headBuf.Length) continue;
        var headLeft = (nint)BitConverter.ToInt64(headBuf, Poe2.StdMapNode.Left);
        var root = (nint)BitConverter.ToInt64(headBuf, Poe2.StdMapNode.Parent);
        var headRight = (nint)BitConverter.ToInt64(headBuf, Poe2.StdMapNode.Right);
        var headIsNil = headBuf[Poe2.StdMapNode.IsNil];

        if (headIsNil != 1 || !IsUserPtr(root) || root == head) continue;
        if (!IsUserPtr(headLeft) || !IsUserPtr(headRight)) continue;
        if (!reader.TryReadStruct<byte>(root + Poe2.StdMapNode.IsNil, out var rootIsNil) || rootIsNil != 0) continue;

        mapCandidates.Add((o, head, size, root));
    }

    Console.WriteLine($"=== StdMap candidates ({mapCandidates.Count}) ===");
    var nodeData = new byte[0x30];
    foreach (var (o, head, size, root) in mapCandidates.Take(30))
    {
        Console.WriteLine($"  +0x{o:X4}: StdMap size={size,-5} head=0x{head:X16} root=0x{root:X16}");
        var q = new Queue<nint>();
        q.Enqueue(root);
        var seen = new HashSet<nint>();
        var printed = 0;
        while (q.Count > 0 && seen.Count < 64 && printed < 4)
        {
            var node = q.Dequeue();
            if (node == 0 || node == head || !seen.Add(node)) continue;
            if (!reader.TryReadStruct<byte>(node + Poe2.StdMapNode.IsNil, out var isNil) || isNil != 0) continue;
            q.Enqueue(SafePtr(reader, node + Poe2.StdMapNode.Left));
            q.Enqueue(SafePtr(reader, node + Poe2.StdMapNode.Right));

            var got = reader.TryReadBytes(node + Poe2.StdMapNode.Data, nodeData);
            if (got < 16) continue;
            var k32 = BitConverter.ToUInt32(nodeData, 0);
            var v32 = BitConverter.ToUInt32(nodeData, 4);
            var q1 = BitConverter.ToUInt64(nodeData, 8);
            var hexLen = Math.Min(32, got);
            var hex = string.Join(' ', Enumerable.Range(0, hexLen).Select(j => nodeData[j].ToString("X2")));
            var hint = FindStringHint(reader, nodeData.AsSpan(0, got));
            Console.WriteLine($"      node 0x{node:X12} u32=({k32},{v32}) q1=0x{q1:X}  [{hex}]{(hint.Length > 0 ? $"  str=\"{hint}\"" : "")}");
            printed++;
        }
    }

    // Part 2: plausible StdVector {First, Last, End}
    var vecCandidates = new List<(int off, nint first, long bytes, long capBytes, byte[] sample, string hint)>();
    for (var o = 0; o + 24 <= scanSize; o += 8)
    {
        if (!RangeOk(o, 24)) continue;
        var first = (nint)BitConverter.ToInt64(sdBuf, o);
        var last = (nint)BitConverter.ToInt64(sdBuf, o + 8);
        var end = (nint)BitConverter.ToInt64(sdBuf, o + 16);
        if (!IsUserPtr(first) || !IsUserPtr(last) || !IsUserPtr(end)) continue;
        if ((long)last <= (long)first || (long)end < (long)last) continue;

        var bytes = (long)last - (long)first;
        var capBytes = (long)end - (long)first;
        if (bytes is < 8 or > 0x40000 || capBytes > 0x100000) continue;

        var sampleLen = (int)Math.Min(64, bytes);
        var sample = new byte[sampleLen];
        if (reader.TryReadBytes(first, sample) != sampleLen) continue;

        var hint = FindStringHint(reader, sample);
        vecCandidates.Add((o, first, bytes, capBytes, sample, hint));
    }

    Console.WriteLine($"\n=== StdVector candidates ({vecCandidates.Count}, prioritized by string hints) ===");
    int[] commonStrides = [8, 16, 24, 32, 40, 48];
    var orderedVecs = vecCandidates
        .OrderByDescending(v => v.hint.Length > 0)
        .ThenBy(v => v.off)
        .Take(40);
    foreach (var v in orderedVecs)
    {
        var counts = string.Join(", ", commonStrides
            .Where(s => v.bytes % s == 0 && v.bytes / s <= 4000)
            .Select(s => $"{v.bytes / s}x{s}B"));
        var hexLen = Math.Min(32, v.sample.Length);
        var hex = string.Join(' ', Enumerable.Range(0, hexLen).Select(j => v.sample[j].ToString("X2")));
        Console.WriteLine($"  +0x{v.off:X4}: StdVector first=0x{v.first:X12} bytes={v.bytes} (0x{v.bytes:X}) cap=0x{v.capBytes:X} [{counts}]{(v.hint.Length > 0 ? $"  str=\"{v.hint}\"" : "")}");
        Console.WriteLine($"      data[0..{hexLen - 1}]: {hex}");
    }
    if (vecCandidates.Count > 40)
        Console.WriteLine($"  ... ({vecCandidates.Count - 40} more StdVector candidates omitted)");

    Console.WriteLine("\nTip: advance a quest step in-game and re-run --probe-quests to diff changed map sizes/values or vector bytes.");
    return 0;
}

static bool IsUserPtr(nint p)
{
    var u = (ulong)p;
    return u >= 0x10000 && u <= 0x7FFFFFFFFFFF;
}

static void PrintHexDump(ReadOnlySpan<byte> buf, string indent = "  ")
{
    var sb = new System.Text.StringBuilder(48);
    for (var i = 0; i < buf.Length; i += 16)
    {
        sb.Clear();
        var n = Math.Min(16, buf.Length - i);
        for (var j = 0; j < n; j++)
        {
            if (j > 0) sb.Append(' ');
            sb.Append(buf[i + j].ToString("X2"));
        }
        Console.WriteLine($"{indent}+0x{i:X2}  {sb}");
    }
}

static bool IsPlausibleUiText(ReadOnlySpan<char> chars)
{
    var nonSpace = 0;
    var alphaNum = 0;
    for (var i = 0; i < chars.Length; i++)
    {
        var c = chars[i];
        if (c == '\0') return false;
        var ok = c is '\n' or '\r' or '\t'
            || (c >= 0x20 && c <= 0x7E)
            || (c >= 0xA0 && !char.IsControl(c) && !char.IsSurrogate(c));
        if (!ok) return false;
        if (!char.IsWhiteSpace(c)) nonSpace++;
        if (char.IsLetterOrDigit(c)) alphaNum++;
    }
    return nonSpace >= 2 && alphaNum >= 1;
}

static bool TryReadPlausibleStdWString(MemoryReader reader, byte[] body, int bodyLen, int off, byte[] scratch, out string text)
{
    text = "";
    if (off + 0x20 > bodyLen) return false;

    var len = BitConverter.ToUInt64(body, off + 0x10);
    var cap = BitConverter.ToUInt64(body, off + 0x18);
    if (len is < 2 or > 120 || cap is < 7 or > 4096 || cap < len) return false;

    var charLen = (int)len;
    if (cap < 8)
    {
        var byteLen = charLen * 2;
        if (off + byteLen + 2 > bodyLen) return false;
        if (body[off + byteLen] != 0 || body[off + byteLen + 1] != 0) return false;
        var s = System.Text.Encoding.Unicode.GetString(body, off, byteLen);
        if (!IsPlausibleUiText(s)) return false;
        text = s;
        return true;
    }

    var ptr = (nint)BitConverter.ToInt64(body, off);
    if (!IsUserPtr(ptr) || ((ulong)ptr & 1) != 0) return false;
    var needBytes = (charLen + 1) * 2;
    if (needBytes > scratch.Length) return false;
    if (reader.TryReadBytes(ptr, scratch.AsSpan(0, needBytes)) != needBytes) return false;
    if (scratch[charLen * 2] != 0 || scratch[charLen * 2 + 1] != 0) return false;

    var heapStr = System.Text.Encoding.Unicode.GetString(scratch, 0, charLen * 2);
    if (!IsPlausibleUiText(heapStr)) return false;
    text = heapStr;
    return true;
}

// Inspect 8-byte aligned qwords in a small struct buffer for direct or 1-hop UTF-16 string hints (e.g. .dat row IDs).
static string FindStringHint(MemoryReader reader, ReadOnlySpan<byte> buf)
{
    for (var i = 0; i + 8 <= buf.Length; i += 8)
    {
        var p = (nint)BitConverter.ToInt64(buf.Slice(i, 8));
        if (!IsUserPtr(p) || ((ulong)p & 1) != 0) continue;

        var direct = reader.ReadStringUtf16(p, 48);
        if (direct.Length is >= 2 and <= 48 && IsPlausibleUiText(direct))
            return direct.Replace("\r", "").Replace("\n", " ");

        // 1-hop: dat row pointer -> first or second qword points to UTF-16 ID/name
        foreach (var innerOff in new[] { 0, 8 })
        {
            var p2 = SafePtr(reader, p + innerOff);
            if (p2 == 0 || ((ulong)p2 & 1) != 0) continue;
            var indirect = reader.ReadStringUtf16(p2, 48);
            if (indirect.Length is >= 2 and <= 48 && IsPlausibleUiText(indirect))
                return indirect.Replace("\r", "").Replace("\n", " ");
        }
    }
    return "";
}

static int RunProbeTerrain(ProcessHandle process, MemoryReader reader)
{
    var (slot, inGameState, areaInstance, localPlayer) = ResolveChain(process, reader);
    if (areaInstance == 0) { Console.Error.WriteLine("Not in game."); return 1; }
    var live = new Poe2Live(reader, slot);
    var player = live.PlayerGrid(localPlayer) ?? default;
    var playerWorld = live.PlayerWorld(localPlayer) ?? default;
    var terrainObj = live.Terrain(areaInstance);
    if (terrainObj is not { } t) { Console.Error.WriteLine("Terrain null."); return 1; }
    var landmarks = live.Landmarks(areaInstance);
    var cam = live.CameraMatrix(inGameState);
    var hist = new int[16];
    for (int i = 0; i < t.Walkable.Length; i++) hist[t.Walkable[i] & 0x0F]++;
    Console.WriteLine($"Area={live.AreaCode(areaInstance)} Level={live.PlayerLevel(localPlayer)} Player=({player.X:F1},{player.Y:F1}) Terrain={t.Width}x{t.Height} Landmarks={landmarks.Count}");
    for (int v = 0; v < 16; v++)
        if (hist[v] > 0) Console.WriteLine($"  nibble {v}: {hist[v]} ({hist[v] * 100.0 / t.Walkable.Length:F2}%)");

    var swClr = System.Diagnostics.Stopwatch.StartNew();
    var clearance = POE2Radar.Core.Pathfinding.AStarPathfinder.ComputeWallClearanceCost(t.Walkable, t.Width, t.Height);
    swClr.Stop();
    Console.WriteLine($"Clearance build: {swClr.ElapsedMilliseconds}ms");

    var px = Math.Clamp((int)MathF.Round(player.X), 0, t.Width - 1);
    var py = Math.Clamp((int)MathF.Round(player.Y), 0, t.Height - 1);
    var (spx, spy) = POE2Radar.Core.Pathfinding.AStarPathfinder.NearestWalkable(t.Walkable, t.Width, t.Height, px, py, minValue: 2, maxRadius: 8);
    Console.WriteLine($"Player cell=({px},{py}) val={t.Walkable[py * t.Width + px]} -> snapped=({spx},{spy}) val={t.Walkable[spy * t.Width + spx]}");

    foreach (var lm in landmarks)
    {
        var gx = (int)MathF.Round(lm.Center.X);
        var gy = (int)MathF.Round(lm.Center.Y);
        var sw1 = System.Diagnostics.Stopwatch.StartNew();
        var plain = POE2Radar.Core.Pathfinding.AStarPathfinder.FindPath(t.Walkable, t.Width, t.Height, px, py, gx, gy, null, 0f, 550_000);
        sw1.Stop();
        var sw2 = System.Diagnostics.Stopwatch.StartNew();
        var withClr = POE2Radar.Core.Pathfinding.AStarPathfinder.FindGlobalPath(t.Walkable, t.Width, t.Height, px, py, gx, gy, clearance, 1.5f, 400_000);
        sw2.Stop();
        Console.WriteLine($"LM '{lm.Name}' ({gx},{gy}) straightDist={(lm.Center - player).Length():F1}:");
        Console.WriteLine($"  1x1 A*    : found={plain.HasValue} visited={plain?.NodesVisited ?? -1} dist={plain?.GridDistance ?? -1:F1} ms={sw1.ElapsedMilliseconds}");
        Console.WriteLine($"  Global 4x : has={withClr.HasValue} reached={withClr?.ReachedGoal ?? false} visited={withClr?.Path.NodesVisited ?? -1} dist={withClr?.Path.GridDistance ?? -1:F1} pts={withClr?.Path.Points.Count ?? 0} ms={sw2.ElapsedMilliseconds}");
        if (withClr is { Path.Points: { Count: > 1 } pts })
        {
            var simple = POE2Radar.Core.Pathfinding.AStarPathfinder.SimplifyLos(t.Walkable, t.Width, t.Height, pts, 24);
            Console.WriteLine($"  simplified({simple.Count}): {string.Join(" -> ", simple.Take(8).Select(p => $"({p.X},{p.Y})[v={t.Walkable[p.Y * t.Width + p.X]}]"))}");
            if (cam != null && simple.Count > 1)
            {
                var wp = simple[1];
                var proj = POE2Radar.Core.Geometry.CameraProjection.GridToScreen(wp.X, wp.Y, playerWorld.Z, cam, 0, 0, 1920, 1080);
                var directProj = POE2Radar.Core.Geometry.CameraProjection.GridToScreen(gx, gy, playerWorld.Z, cam, 0, 0, 1920, 1080);
                Console.WriteLine($"  wp[1]=({wp.X},{wp.Y}) d={MathF.Sqrt((wp.X - player.X)*(wp.X - player.X) + (wp.Y - player.Y)*(wp.Y - player.Y)):F1} -> screen=({proj.ClientX},{proj.ClientY}) onScreen={proj.OnScreen} | directLM screen=({directProj.ClientX},{directProj.ClientY}) onScreen={directProj.OnScreen}");
            }
        }
    }
    return 0;
}

// ── Probe Actor: read-only validation of Positioned.Rotation (+0x1E8) and Actor / ActionWrapper offsets ──
static int RunProbeActor(ProcessHandle process, MemoryReader reader)
{
    nint slot = 0;
    foreach (var pat in AobPatterns.GameStateRefs)
    {
        foreach (var s in AobScanner.ScanForResolvedAddresses(process, reader, pat).Distinct())
        {
            if (new Poe2Live(reader, s).TryResolve(out _, out _, out _)) { slot = s; break; }
        }
        if (slot != 0) break;
    }
    if (slot == 0)
    {
        Console.Error.WriteLine("Could not resolve GameState slot / in-game chain (are you in game?).");
        return 1;
    }

    var live = new Poe2Live(reader, slot);
    if (!live.TryResolve(out var igs, out var ai, out var lp))
    {
        Console.Error.WriteLine("Not in game (TryResolve returned false).");
        return 1;
    }

    var playerGrid = live.PlayerGrid(lp) ?? default;
    var allEntities = live.Entities(ai);
    Console.WriteLine($"InGameState 0x{igs:X16}  AreaInstance 0x{ai:X16}  LocalPlayer 0x{lp:X16}");
    Console.WriteLine($"Area='{live.AreaCode(ai)}'  Player='{live.PlayerName(lp)}'  Grid=({playerGrid.X:F1}, {playerGrid.Y:F1})  TotalEntities={allEntities.Count}");

    var playerDot = allEntities.FirstOrDefault(e => e.Address == lp);
    var targets = new List<(string Role, uint Id, nint Address, System.Numerics.Vector2 Grid, string Metadata, Poe2Live.Rarity Rarity, bool IsBoss, float LiveRot, Poe2Live.EntityActionState? LiveAction)>
    {
        (
            "LOCAL_PLAYER",
            playerDot.Address == lp ? playerDot.Id : 0u,
            lp,
            playerGrid,
            playerDot.Address == lp ? playerDot.Metadata : ReadEntityMetadata(reader, lp),
            Poe2Live.Rarity.NonMonster,
            false,
            playerDot.Address == lp ? playerDot.Rotation : float.NaN,
            playerDot.Address == lp ? playerDot.Action : null
        )
    };

    var eliteMonsters = allEntities
        .Where(e => e.Category == Poe2Live.EntityCategory.Monster
            && e.IsAlive
            && e.Address != lp
            && (e.IsBoss || e.Rarity is Poe2Live.Rarity.Rare or Poe2Live.Rarity.Unique))
        .OrderBy(e => System.Numerics.Vector2.DistanceSquared(e.Grid, playerGrid))
        .Take(8)
        .ToList();

    var usedFallback = false;
    var monsterPool = eliteMonsters;
    if (monsterPool.Count == 0)
    {
        usedFallback = true;
        monsterPool = allEntities
            .Where(e => e.Category == Poe2Live.EntityCategory.Monster && e.IsAlive && e.Address != lp)
            .OrderBy(e => System.Numerics.Vector2.DistanceSquared(e.Grid, playerGrid))
            .Take(8)
            .ToList();
    }

    for (var i = 0; i < monsterPool.Count; i++)
    {
        var m = monsterPool[i];
        targets.Add(($"MONSTER[{i}]", m.Id, m.Address, m.Grid, m.Metadata, m.Rarity, m.IsBoss, m.Rotation, m.Action));
    }

    Console.WriteLine($"Probing {targets.Count} target(s): 1 local player + {monsterPool.Count} monster(s){(usedFallback ? " (fallback: nearest alive)" : " (Boss/Rare/Unique)")}.");
    Console.WriteLine("Sampling Positioned [0x1C0..0x220] and Actor [0x080..0x300] twice (300ms apart)...");

    const int posStart = 0x1C0;
    const int posLen = 0x64; // covers 0x1C0..0x220 inclusive (4-byte float at 0x220)
    const int actorStart = 0x080;
    const int actorLen = 0x288; // covers 0x080..0x300 inclusive (covers live ActionFlags +0x2B0 .. SkillId +0x2D4)

    var posAddrs = new nint[targets.Count];
    var actorAddrs = new nint[targets.Count];
    var posSample1 = new byte[targets.Count][];
    var posSample2 = new byte[targets.Count][];
    var posOk1 = new bool[targets.Count];
    var posOk2 = new bool[targets.Count];
    var actorSample1 = new byte[targets.Count][];
    var actorSample2 = new byte[targets.Count][];
    var actorOk1 = new bool[targets.Count];
    var actorOk2 = new bool[targets.Count];

    for (var i = 0; i < targets.Count; i++)
    {
        posAddrs[i] = ResolveComponentAddr(reader, targets[i].Address, "Positioned");
        actorAddrs[i] = ResolveComponentAddr(reader, targets[i].Address, "Actor");
        posSample1[i] = new byte[posLen];
        posSample2[i] = new byte[posLen];
        actorSample1[i] = new byte[actorLen];
        actorSample2[i] = new byte[actorLen];

        if (posAddrs[i] != 0)
            posOk1[i] = reader.TryReadBytes(posAddrs[i] + posStart, posSample1[i]) == posLen;
        if (actorAddrs[i] != 0)
            actorOk1[i] = reader.TryReadBytes(actorAddrs[i] + actorStart, actorSample1[i]) == actorLen;
    }

    Thread.Sleep(300);

    for (var i = 0; i < targets.Count; i++)
    {
        if (posAddrs[i] != 0)
            posOk2[i] = reader.TryReadBytes(posAddrs[i] + posStart, posSample2[i]) == posLen;
        if (actorAddrs[i] != 0)
            actorOk2[i] = reader.TryReadBytes(actorAddrs[i] + actorStart, actorSample2[i]) == actorLen;
    }

    int rotPass = 0, rotDeltaCount = 0, rotChecked = 0;
    int actorChecked = 0, actionPtrValid = 0, actionPtrNull = 0, actionPtrDrift = 0;
    int wrapperDurationPass = 0, wrapperDestMatch = 0, wrapperSkillPtrValid = 0, wrapperTargetValid = 0;
    var actionBuf = new byte[0x40];

    static bool IsValidRotation(float v) => float.IsFinite(v) && MathF.Abs(v) <= MathF.Tau + 0.25f;

    for (var i = 0; i < targets.Count; i++)
    {
        var t = targets[i];
        var dist = System.Numerics.Vector2.Distance(t.Grid, playerGrid);
        Console.WriteLine();
        Console.WriteLine($"=== {t.Role} id={t.Id} addr=0x{t.Address:X16} dist={dist:F1} grid=({t.Grid.X:F1},{t.Grid.Y:F1}) rarity={t.Rarity} boss={t.IsBoss} ===");
        Console.WriteLine($"  Metadata : {t.Metadata}");
        Console.WriteLine($"  LiveRead : rot={(float.IsFinite(t.LiveRot) ? $"{t.LiveRot:F3} rad" : "<NaN>")}  action={(t.LiveAction is { } la ? $"{la.SkillName} ({la.Phase} {la.ElapsedMs:F0}/{la.TotalDurationMs:F0}ms dest={la.DestinationGrid})" : "<null>")}");

        // Part A: Positioned.Rotation [0x1C0..0x220]
        if (posAddrs[i] == 0)
        {
            Console.WriteLine("  [Positioned] <not present>");
        }
        else if (!posOk1[i] || !posOk2[i])
        {
            Console.WriteLine($"  [Positioned @ 0x{posAddrs[i]:X16}] read failed (ok1={posOk1[i]}, ok2={posOk2[i]})");
        }
        else
        {
            rotChecked++;
            var rotIdx = Poe2.Positioned.Rotation - posStart;
            var r1 = BitConverter.ToSingle(posSample1[i], rotIdx);
            var r2 = BitConverter.ToSingle(posSample2[i], rotIdx);
            var dr = r2 - r1;
            var ok = IsValidRotation(r1) && IsValidRotation(r2);
            if (ok) rotPass++;
            if (ok && MathF.Abs(dr) > 1e-4f) rotDeltaCount++;

            Console.WriteLine($"  [Positioned @ 0x{posAddrs[i]:X16}] Rotation(+0x{Poe2.Positioned.Rotation:X3}): t0={r1:F4}  t1={r2:F4}  delta={dr:+0.0000;-0.0000;0.0000}  [{(ok ? "PASS" : "DRIFT/INVALID")}]");

            var candidates = new List<string>();
            for (var rel = 0; rel + 4 <= posLen; rel += 4)
            {
                var off = posStart + rel;
                var v1 = BitConverter.ToSingle(posSample1[i], rel);
                var v2 = BitConverter.ToSingle(posSample2[i], rel);
                if (!float.IsFinite(v1) || !float.IsFinite(v2)) continue;
                if (MathF.Abs(v1) > MathF.Tau || MathF.Abs(v2) > MathF.Tau) continue;
                var changed = MathF.Abs(v2 - v1) > 1e-4f;
                if (!changed && off != Poe2.Positioned.Rotation && MathF.Abs(v1) < 1e-6f) continue;
                var tag = off == Poe2.Positioned.Rotation ? "*" : "";
                var deltaTag = changed ? $" (d={v2 - v1:+0.000;-0.000})" : "";
                candidates.Add($"+0x{off:X3}{tag}={v1:F3}->{v2:F3}{deltaTag}");
            }
            Console.WriteLine($"    [-2pi..2pi] candidates: {(candidates.Count == 0 ? "<none>" : string.Join(", ", candidates))}");
        }

        // Part B: Actor [0x080..0x180] and ActionWrapper
        if (actorAddrs[i] == 0)
        {
            Console.WriteLine("  [Actor] <not present>");
            continue;
        }
        if (!actorOk1[i] || !actorOk2[i])
        {
            Console.WriteLine($"  [Actor @ 0x{actorAddrs[i]:X16}] read failed (ok1={actorOk1[i]}, ok2={actorOk2[i]})");
            continue;
        }

        actorChecked++;
        var flagsIdx = Poe2.ActorComponent.ActionFlags - actorStart;
        var seqIdx = Poe2.ActorComponent.ActionSeq - actorStart;
        var elapsedIdx = Poe2.ActorComponent.ElapsedSec - actorStart;
        var skillIdx = Poe2.ActorComponent.SkillId - actorStart;
        var actIdx = Poe2.ActorComponent.CurrentActionPtr - actorStart;

        var flags1 = BitConverter.ToUInt32(actorSample1[i], flagsIdx);
        var flags2 = BitConverter.ToUInt32(actorSample2[i], flagsIdx);
        var seq1 = BitConverter.ToUInt32(actorSample1[i], seqIdx);
        var seq2 = BitConverter.ToUInt32(actorSample2[i], seqIdx);
        var elapsed1 = BitConverter.ToSingle(actorSample1[i], elapsedIdx);
        var elapsed2 = BitConverter.ToSingle(actorSample2[i], elapsedIdx);
        var skill1 = BitConverter.ToUInt16(actorSample1[i], skillIdx);
        var skill2 = BitConverter.ToUInt16(actorSample2[i], skillIdx);
        var actPtr1 = (nint)BitConverter.ToInt64(actorSample1[i], actIdx);
        var actPtr2 = (nint)BitConverter.ToInt64(actorSample2[i], actIdx);
        var actPtr = IsUserPtr(actPtr2) ? actPtr2 : actPtr1;

        string actPtrStatus;
        if (IsUserPtr(actPtr))
        {
            actionPtrValid++;
            actPtrStatus = "VALID_PTR";
        }
        else if (actPtr1 == 0 && actPtr2 == 0)
        {
            actionPtrNull++;
            actPtrStatus = "NULL/IDLE";
        }
        else
        {
            actionPtrDrift++;
            actPtrStatus = "DRIFT/NON_PTR";
        }

        Console.WriteLine($"  [Actor @ 0x{actorAddrs[i]:X16}] ActionFlags(+0x{Poe2.ActorComponent.ActionFlags:X3})=0x{flags1:X8}->0x{flags2:X8} (cast={(flags2 & Poe2.ActorComponent.ActionFlagCastingBit) != 0})  ActionSeq(+0x{Poe2.ActorComponent.ActionSeq:X3})=0x{seq1:X8}->0x{seq2:X8}  Elapsed(+0x{Poe2.ActorComponent.ElapsedSec:X3})={elapsed1:F3}s->{elapsed2:F3}s  SkillId(+0x{Poe2.ActorComponent.SkillId:X3})={skill1}->{skill2}  LegacyPtr(+0x{Poe2.ActorComponent.CurrentActionPtr:X3})=0x{actPtr1:X16}->0x{actPtr2:X16} [{actPtrStatus}]");

        var ptrOffsets = new List<(int Off, nint Ptr)>();
        for (var rel = 0; rel + 8 <= actorLen; rel += 8)
        {
            var p2 = (nint)BitConverter.ToInt64(actorSample2[i], rel);
            var p1 = (nint)BitConverter.ToInt64(actorSample1[i], rel);
            var p = IsUserPtr(p2) ? p2 : p1;
            if (!IsUserPtr(p) || ((ulong)p & 7UL) != 0) continue;
            ptrOffsets.Add((actorStart + rel, p));
        }

        var ptrSummary = ptrOffsets.Count == 0
            ? "<none>"
            : string.Join(", ", ptrOffsets.Take(12).Select(x => $"+0x{x.Off:X3}{(x.Off == Poe2.ActorComponent.CurrentActionPtr ? "*" : "")}=0x{x.Ptr:X}"));
        Console.WriteLine($"    heap ptrs in [0x080..0x180] ({ptrOffsets.Count}): {ptrSummary}");

        // Prioritize configured CurrentActionPtr (+0x0E0), then probe up to 5 nearby heap pointers.
        var toProbe = new List<(int Off, nint Ptr)>();
        if (IsUserPtr(actPtr))
            toProbe.Add((Poe2.ActorComponent.CurrentActionPtr, actPtr));
        foreach (var cand in ptrOffsets
            .Where(x => x.Off != Poe2.ActorComponent.CurrentActionPtr)
            .OrderBy(x => Math.Abs(x.Off - Poe2.ActorComponent.CurrentActionPtr))
            .Take(5))
        {
            toProbe.Add(cand);
        }

        foreach (var (off, ptr) in toProbe)
        {
            if (reader.TryReadBytes(ptr, actionBuf) < actionBuf.Length) continue;
            var isPrimary = off == Poe2.ActorComponent.CurrentActionPtr;

            var skillPtr = (nint)BitConverter.ToInt64(actionBuf, Poe2.ActionWrapper.SkillPtr);
            var targetPtr = (nint)BitConverter.ToInt64(actionBuf, Poe2.ActionWrapper.TargetEntityPtr);
            var destIx = BitConverter.ToInt32(actionBuf, Poe2.ActionWrapper.DestinationGrid);
            var destIy = BitConverter.ToInt32(actionBuf, Poe2.ActionWrapper.DestinationGrid + 4);
            var destFx = BitConverter.ToSingle(actionBuf, Poe2.ActionWrapper.DestinationGrid);
            var destFy = BitConverter.ToSingle(actionBuf, Poe2.ActionWrapper.DestinationGrid + 4);
            var elapsed = BitConverter.ToSingle(actionBuf, Poe2.ActionWrapper.ElapsedSec);
            var total = BitConverter.ToSingle(actionBuf, Poe2.ActionWrapper.TotalDurationSec);

            var skillOk = IsUserPtr(skillPtr);
            var targetMeta = IsUserPtr(targetPtr) ? ReadEntityMetadata(reader, targetPtr) : "";
            var targetOk = targetMeta.StartsWith("Metadata/", StringComparison.Ordinal);

            var intDestOk = (destIx != 0 || destIy != 0)
                && destIx is > -100000 and < 100000 && destIy is > -100000 and < 100000
                && System.Numerics.Vector2.Distance(new System.Numerics.Vector2(destIx, destIy), t.Grid) <= 250f;
            var fltDestOk = (destFx != 0f || destFy != 0f)
                && float.IsFinite(destFx) && float.IsFinite(destFy)
                && System.Numerics.Vector2.Distance(new System.Numerics.Vector2(destFx, destFy), t.Grid) <= 250f;
            var durOk = float.IsFinite(total) && total > 0f && total <= 15f
                && float.IsFinite(elapsed) && elapsed >= 0f && elapsed <= 15f;

            // Scan wrapper [0x00..0x3C] for any plausible duration floats in (0, 15] or nearby grid pairs.
            var floatHits = new List<string>();
            var gridHits = new List<string>();
            for (var wo = 0; wo + 4 <= actionBuf.Length; wo += 4)
            {
                var fv = BitConverter.ToSingle(actionBuf, wo);
                if (float.IsFinite(fv) && fv > 0.01f && fv <= 15f)
                    floatHits.Add($"+0x{wo:X2}={fv:F3}");

                if (wo + 8 <= actionBuf.Length)
                {
                    var gx = BitConverter.ToInt32(actionBuf, wo);
                    var gy = BitConverter.ToInt32(actionBuf, wo + 4);
                    if ((gx != 0 || gy != 0) && gx is > -100000 and < 100000 && gy is > -100000 and < 100000)
                    {
                        var gd = System.Numerics.Vector2.Distance(new System.Numerics.Vector2(gx, gy), t.Grid);
                        if (gd <= 250f)
                            gridHits.Add($"+0x{wo:X2}:i({gx},{gy})[d={gd:F1}]");
                    }
                    var fx = BitConverter.ToSingle(actionBuf, wo);
                    var fy = BitConverter.ToSingle(actionBuf, wo + 4);
                    if ((fx != 0f || fy != 0f) && float.IsFinite(fx) && float.IsFinite(fy))
                    {
                        var gd = System.Numerics.Vector2.Distance(new System.Numerics.Vector2(fx, fy), t.Grid);
                        if (gd <= 250f)
                            gridHits.Add($"+0x{wo:X2}:f({fx:F1},{fy:F1})[d={gd:F1}]");
                    }
                }
            }

            // Always print primary (+0x0E0); for nearby candidates, print only if they show ActionWrapper signals.
            if (!isPrimary && !durOk && !intDestOk && !fltDestOk && !targetOk && floatHits.Count == 0 && gridHits.Count == 0)
                continue;

            if (isPrimary)
            {
                if (durOk) wrapperDurationPass++;
                if (intDestOk || fltDestOk) wrapperDestMatch++;
                if (skillOk) wrapperSkillPtrValid++;
                if (targetOk) wrapperTargetValid++;
            }

            var skillHint = "";
            if (skillOk)
            {
                var skBuf = new byte[0x20];
                if (reader.TryReadBytes(skillPtr, skBuf) == skBuf.Length)
                    skillHint = FindStringHint(reader, skBuf);
            }

            Console.WriteLine($"    ActionWrapper cand [Actor+0x{off:X3}{(isPrimary ? " PRIMARY" : "")}] -> 0x{ptr:X16}:");
            Console.WriteLine($"      SkillPtr(+0x{Poe2.ActionWrapper.SkillPtr:X2})=0x{skillPtr:X16} [{(skillOk ? "PTR" : "NULL/BAD")}]{(skillHint.Length > 0 ? $" hint=\"{skillHint}\"" : "")}");
            Console.WriteLine($"      TargetPtr(+0x{Poe2.ActionWrapper.TargetEntityPtr:X2})=0x{targetPtr:X16} [{(targetOk ? $"ENT {targetMeta}" : (targetPtr == 0 ? "NULL" : "NON_ENT"))}]");
            Console.WriteLine($"      DestGrid(+0x{Poe2.ActionWrapper.DestinationGrid:X2}): int32=({destIx},{destIy})[{(intDestOk ? "MATCH" : "no")}]  f32=({destFx:F1},{destFy:F1})[{(fltDestOk ? "MATCH" : "no")}]");
            Console.WriteLine($"      Duration(+0x{Poe2.ActionWrapper.ElapsedSec:X2}/+0x{Poe2.ActionWrapper.TotalDurationSec:X2}): elapsed={elapsed:F3}s  total={total:F3}s  [{(durOk ? "PASS" : "DRIFT/IDLE")}]");
            if (floatHits.Count > 0)
                Console.WriteLine($"      floats(0,15] : {string.Join(", ", floatHits.Take(10))}");
            if (gridHits.Count > 0)
                Console.WriteLine($"      grid<=250    : {string.Join(", ", gridHits.Take(8))}");
        }
    }

    Console.WriteLine();
    Console.WriteLine("--- Diagnostic Summary (--probe-actor, read-only) ---");
    Console.WriteLine($"  Positioned.Rotation (+0x{Poe2.Positioned.Rotation:X3})      : {rotPass}/{rotChecked} PASS (live deltas={rotDeltaCount}) -> {(rotChecked == 0 ? "NO_DATA" : rotPass == rotChecked ? "PASS" : rotPass > 0 ? "PARTIAL" : "DRIFT")}");
    Console.WriteLine($"  Actor.CurrentActionPtr (+0x{Poe2.ActorComponent.CurrentActionPtr:X3})   : valid={actionPtrValid} idle/null={actionPtrNull} drift={actionPtrDrift} (of {actorChecked}) -> {(actionPtrDrift > 0 ? "DRIFT" : actionPtrValid > 0 ? "PASS" : "IDLE_OR_UNVERIFIED")}");
    Console.WriteLine($"  ActionWrapper.Duration (+0x{Poe2.ActionWrapper.ElapsedSec:X2}/+0x{Poe2.ActionWrapper.TotalDurationSec:X2}): {wrapperDurationPass}/{actionPtrValid} PASS");
    Console.WriteLine($"  ActionWrapper.DestGrid (+0x{Poe2.ActionWrapper.DestinationGrid:X2})    : {wrapperDestMatch}/{actionPtrValid} MATCH (<=250 grid)");
    Console.WriteLine($"  ActionWrapper.SkillPtr (+0x{Poe2.ActionWrapper.SkillPtr:X2})    : {wrapperSkillPtrValid}/{actionPtrValid} PTR   TargetEntityPtr(+0x{Poe2.ActionWrapper.TargetEntityPtr:X2}): {wrapperTargetValid}/{actionPtrValid} ENT");
    return 0;
}

// ── Probe Boss Diff: 20Hz zero-filter entity diff + HP-drop correlation + Actor/Positioned diff (read-only) ──
static int RunProbeBossDiff(ProcessHandle process, MemoryReader reader, int durationSec, int hz, string outPath)
{
    durationSec = Math.Clamp(durationSec, 1, 120);
    hz = Math.Clamp(hz, 1, 50);
    var intervalMs = Math.Clamp(1000 / hz, 20, 200);

    nint slot = 0;
    foreach (var pat in AobPatterns.GameStateRefs)
    {
        foreach (var s in AobScanner.ScanForResolvedAddresses(process, reader, pat).Distinct())
        {
            if (new Poe2Live(reader, s).TryResolve(out _, out _, out _)) { slot = s; break; }
        }
        if (slot != 0) break;
    }
    if (slot == 0)
    {
        Console.Error.WriteLine("Could not resolve GameState slot / in-game chain (are you in game?).");
        return 1;
    }

    var live = new Poe2Live(reader, slot);
    if (!live.TryResolve(out var igs, out var ai, out var lp))
    {
        Console.Error.WriteLine("Not in game (TryResolve returned false).");
        return 1;
    }

    var areaCode = live.AreaCode(ai);
    var playerName = live.PlayerName(lp);
    var playerLevel = live.PlayerLevel(lp);
    var initialPlayerGrid = live.PlayerGrid(lp);
    var lastKnownPlayerGrid = initialPlayerGrid;

    Console.WriteLine($"InGameState 0x{igs:X16}  AreaInstance 0x{ai:X16}  LocalPlayer 0x{lp:X16}");
    Console.WriteLine($"Area='{areaCode}'  Player='{playerName}' (Lv{playerLevel})  Duration={durationSec}s  TargetHz={hz} (interval={intervalMs}ms)");
    Console.WriteLine($"Output='{outPath}' (read-only capture starting...)");

    const int maxNodesPerTick = 8192;
    const int actorBufLen = 0x300; // 768 bytes [0x000..0x300)
    const int posBufLen = 0x2C0;   // 704 bytes [0x000..0x2C0)

    var entCache = new Dictionary<nint, BossDiffEntityCache>(1024);
    var lifecycles = new Dictionary<uint, BossDiffLifecycle>(2048);
    var hpDrops = new List<BossDiffHpDropRaw>(32);

    var nodeQueue = new Queue<nint>(512);
    var nodeVisited = new HashSet<nint>(1024);
    var nodeBuf = new byte[0x30];
    var actorReadBuf = new byte[actorBufLen];
    var posReadBuf = new byte[posBufLen];
    var derefReadBuf = new byte[0x60];

    var lpComps = ResolveBossDiffComponents(reader, lp);
    var lpMeta = ReadEntityMetadata(reader, lp);
    var lpDiff = new BossDiffMemoryTarget(
        role: "LocalPlayer",
        id: 0u,
        entityAddr: lp,
        metadata: lpMeta,
        actorAddr: lpComps.Actor,
        positionedAddr: lpComps.Positioned,
        actorBytes: actorBufLen,
        positionedBytes: posBufLen);

    BossDiffMemoryTarget? bossDiff = null;
    void TryAcquirePrimaryBoss(nint curAi, nint curLp, System.Numerics.Vector2 curPlayerGrid)
    {
        var ents = live.Entities(curAi);
        var aliveMonsters = ents
            .Where(e => e.Category == Poe2Live.EntityCategory.Monster && e.IsAlive && e.Address != curLp)
            .ToList();
        if (aliveMonsters.Count == 0) return;

        var preferred = aliveMonsters
            .Where(e => e.IsBoss
                || e.Rarity == Poe2Live.Rarity.Unique
                || e.Metadata.Contains("Boss", StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => System.Numerics.Vector2.DistanceSquared(e.Grid, curPlayerGrid))
            .FirstOrDefault();

        var chosen = preferred.Address != 0
            ? preferred
            : aliveMonsters
                .OrderBy(e => System.Numerics.Vector2.DistanceSquared(e.Grid, curPlayerGrid))
                .First();

        var comps = ResolveBossDiffComponents(reader, chosen.Address);
        bossDiff = new BossDiffMemoryTarget(
            role: "PrimaryBoss",
            id: chosen.Id,
            entityAddr: chosen.Address,
            metadata: chosen.Metadata,
            actorAddr: comps.Actor,
            positionedAddr: comps.Positioned,
            actorBytes: actorBufLen,
            positionedBytes: posBufLen);
        bossDiff.LastGrid = chosen.Grid;
        Console.WriteLine($"PrimaryBoss locked: id={chosen.Id} addr=0x{chosen.Address:X16} rarity={chosen.Rarity} isBoss={chosen.IsBoss} meta='{chosen.Metadata}' Actor=0x{comps.Actor:X} Pos=0x{comps.Positioned:X}");
    }

    TryAcquirePrimaryBoss(ai, lp, lastKnownPlayerGrid ?? default);

    BossDiffDerefSample? DereferenceHeapPtr(long ptrVal, System.Numerics.Vector2? refGrid)
    {
        var ptr = (nint)ptrVal;
        if (!IsUserPtr(ptr)) return null;
        if (reader.TryReadBytes(ptr, derefReadBuf) < derefReadBuf.Length) return null;

        var floats = new List<BossDiffDerefFloat>();
        var intCoords = new List<BossDiffDerefIntCoord>();
        var fltCoords = new List<BossDiffDerefFloatCoord>();

        for (var off = 0; off + 4 <= derefReadBuf.Length; off += 4)
        {
            var fv = BitConverter.ToSingle(derefReadBuf, off);
            if (float.IsFinite(fv) && fv > 0f && fv <= 30f)
                floats.Add(new BossDiffDerefFloat($"+0x{off:X2}", MathF.Round(fv, 4)));

            if (refGrid is { } g && off + 8 <= derefReadBuf.Length)
            {
                var ix = BitConverter.ToInt32(derefReadBuf, off);
                var iy = BitConverter.ToInt32(derefReadBuf, off + 4);
                if ((ix != 0 || iy != 0) && ix is > -100000 and < 100000 && iy is > -100000 and < 100000)
                {
                    var d = System.Numerics.Vector2.Distance(new System.Numerics.Vector2(ix, iy), g);
                    if (float.IsFinite(d) && d <= 250f)
                        intCoords.Add(new BossDiffDerefIntCoord($"+0x{off:X2}", ix, iy, MathF.Round(d, 2)));
                }

                var fx = BitConverter.ToSingle(derefReadBuf, off);
                var fy = BitConverter.ToSingle(derefReadBuf, off + 4);
                if ((fx != 0f || fy != 0f) && float.IsFinite(fx) && float.IsFinite(fy))
                {
                    var d = System.Numerics.Vector2.Distance(new System.Numerics.Vector2(fx, fy), g);
                    if (float.IsFinite(d) && d <= 250f)
                        fltCoords.Add(new BossDiffDerefFloatCoord($"+0x{off:X2}", MathF.Round(fx, 2), MathF.Round(fy, 2), MathF.Round(d, 2)));
                }
            }
        }

        var hint = FindStringHint(reader, derefReadBuf);
        return new BossDiffDerefSample(
            $"0x{ptrVal:X16}",
            floats,
            intCoords,
            fltCoords,
            hint);
    }

    int? prevHpCur = null;
    var curAiKey = ai;
    var totalTicks = 0;
    var durationMs = (long)durationSec * 1000L;
    var sw = Stopwatch.StartNew();

    while (true)
    {
        var tMs = sw.ElapsedMilliseconds;
        if (totalTicks > 0 && tMs >= durationMs)
            break;

        var tickIdx = totalTicks;
        if (live.TryResolve(out igs, out ai, out lp))
        {
            if (ai != curAiKey)
            {
                curAiKey = ai;
                entCache.Clear();
            }

            // Read local player vitals & grid
            var pGrid = live.PlayerGrid(lp);
            if (pGrid.HasValue)
                lastKnownPlayerGrid = pGrid.Value;

            if (lpDiff.EntityAddr == lp)
                lpDiff.LastGrid = lastKnownPlayerGrid;

            var vitals = live.PlayerVitals(lp);
            if (vitals is { } v)
            {
                if (prevHpCur.HasValue && v.HpCur < prevHpCur.Value)
                {
                    hpDrops.Add(new BossDiffHpDropRaw(
                        tMs,
                        prevHpCur.Value,
                        v.HpCur,
                        prevHpCur.Value - v.HpCur,
                        lastKnownPlayerGrid));
                }
                prevHpCur = v.HpCur;
            }

            if (bossDiff is null && tickIdx > 0 && tickIdx % 10 == 0)
                TryAcquirePrimaryBoss(ai, lp, lastKnownPlayerGrid ?? default);

            // (a) Zero-Filter Entity Diff walk over AreaInstance.AwakeEntities (capped at 8192 nodes)
            var head = SafePtr(reader, ai + Poe2.AreaInstance.AwakeEntities);
            reader.TryReadStruct<int>(ai + Poe2.AreaInstance.AwakeEntities + 8, out var mapSize);
            if (head != 0 && mapSize > 0 && mapSize <= 200000)
            {
                var root = SafePtr(reader, head + Poe2.StdMapNode.Parent);
                nodeQueue.Clear();
                nodeVisited.Clear();
                if (root != 0)
                    nodeQueue.Enqueue(root);

                while (nodeQueue.Count > 0 && nodeVisited.Count < maxNodesPerTick)
                {
                    var node = nodeQueue.Dequeue();
                    if (node == 0 || node == head || !nodeVisited.Add(node)) continue;
                    if (reader.TryReadBytes(node, nodeBuf) < nodeBuf.Length) continue;
                    if (nodeBuf[Poe2.StdMapNode.IsNil] != 0) continue;

                    var id = BitConverter.ToUInt32(nodeBuf, Poe2.StdMapNode.KeyId);
                    var entAddr = (nint)BitConverter.ToInt64(nodeBuf, Poe2.StdMapNode.ValueEntityPtr);
                    nodeQueue.Enqueue((nint)BitConverter.ToInt64(nodeBuf, Poe2.StdMapNode.Left));
                    nodeQueue.Enqueue((nint)BitConverter.ToInt64(nodeBuf, Poe2.StdMapNode.Right));

                    if (entAddr == 0) continue;

                    if (!entCache.TryGetValue(entAddr, out var cached) || cached.Id != id)
                    {
                        var meta = ReadEntityMetadata(reader, entAddr);
                        var comps = ResolveBossDiffComponents(reader, entAddr);
                        cached = new BossDiffEntityCache(id, meta, comps.Render, comps.Positioned, comps.Actor);
                        entCache[entAddr] = cached;
                    }

                    byte reaction = 0;
                    if (cached.Positioned != 0 && reader.TryReadStruct<byte>(cached.Positioned + Poe2.Positioned.Reaction, out var rVal))
                        reaction = rVal;

                    Vector3? worldPos = null;
                    System.Numerics.Vector2? gridPos = null;
                    float distToPlayer = -1f;
                    if (cached.Render != 0
                        && reader.TryReadStruct<Vector3>(cached.Render + Poe2.Render.CurrentWorldPosition, out var wp)
                        && float.IsFinite(wp.X) && float.IsFinite(wp.Y) && float.IsFinite(wp.Z))
                    {
                        worldPos = wp;
                        var gp = new System.Numerics.Vector2(wp.X / Poe2.WorldToGridRatio, wp.Y / Poe2.WorldToGridRatio);
                        gridPos = gp;
                        if (lastKnownPlayerGrid is { } pg)
                        {
                            var d = System.Numerics.Vector2.Distance(gp, pg);
                            if (float.IsFinite(d))
                                distToPlayer = d;
                        }
                    }

                    if (entAddr == lp && lpDiff.Id == 0u)
                        lpDiff.Id = id;
                    if (bossDiff is not null && entAddr == bossDiff.EntityAddr && gridPos.HasValue)
                        bossDiff.LastGrid = gridPos.Value;

                    if (!lifecycles.TryGetValue(id, out var lc))
                    {
                        lc = new BossDiffLifecycle(
                            id,
                            entAddr,
                            cached.Metadata,
                            cached.Render != 0,
                            cached.Positioned != 0,
                            cached.Actor != 0,
                            reaction,
                            tMs,
                            tickIdx,
                            spawnedAfterStart: tickIdx > 0);
                        lifecycles[id] = lc;
                    }

                    lc.RecordObservation(entAddr, reaction, worldPos, gridPos, distToPlayer, tMs, tickIdx);
                }
            }

            // (c) Differential Memory Dissection (Actor [0x000..0x300) & Positioned [0x000..0x2C0))
            SampleMemoryDiffTarget(reader, lpDiff, actorReadBuf, posReadBuf, DereferenceHeapPtr);
            if (bossDiff is not null)
                SampleMemoryDiffTarget(reader, bossDiff, actorReadBuf, posReadBuf, DereferenceHeapPtr);
        }

        totalTicks++;

        var nextTargetMs = (long)totalTicks * intervalMs;
        if (nextTargetMs >= durationMs)
            break;

        var sleepMs = (int)(nextTargetMs - sw.ElapsedMilliseconds);
        if (sleepMs > 0)
            Thread.Sleep(sleepMs);
    }

    sw.Stop();
    var elapsedMs = sw.ElapsedMilliseconds;
    var actualHz = elapsedMs > 0 ? totalTicks * 1000.0 / elapsedMs : 0.0;

    foreach (var lc in lifecycles.Values)
        lc.DespawnedBeforeEnd = totalTicks > 0 && lc.LastSeenTick < totalTicks - 1;

    static float SortDistKey(float d) => d >= 0f ? d : float.MaxValue;

    static object SerializeLifecycle(BossDiffLifecycle lc, bool? spawnedInWindow = null) => new
    {
        id = lc.Id,
        idHex = $"0x{lc.Id:X8}",
        isVisualId = lc.Id >= Poe2.EntityList.VisualIdThreshold,
        lastAddrHex = $"0x{lc.LastAddr:X16}",
        metadata = lc.Metadata,
        hasRender = lc.HasRender,
        hasPositioned = lc.HasPositioned,
        hasActor = lc.HasActor,
        reaction = lc.Reaction,
        firstSeenMs = lc.FirstSeenMs,
        lastSeenMs = lc.LastSeenMs,
        seenCount = lc.SeenCount,
        spawnedAfterStart = lc.SpawnedAfterStart,
        despawnedBeforeEnd = lc.DespawnedBeforeEnd,
        spawnedInWindow,
        minDistToPlayer = lc.MinDistToPlayer >= 0f ? MathF.Round(lc.MinDistToPlayer, 2) : -1f,
        lastPos = lc.LastGrid is { } g ? new[] { MathF.Round(g.X, 2), MathF.Round(g.Y, 2) } : null,
        lastWorldPos = lc.LastWorld is { } w ? new[] { MathF.Round(w.X, 1), MathF.Round(w.Y, 1), MathF.Round(w.Z, 1) } : null,
        movedCells = MathF.Round(lc.MovedCells, 2)
    };

    var hpDropReports = new List<object>(hpDrops.Count);
    foreach (var drop in hpDrops)
    {
        var windowStart = drop.TMs - 1200L;
        var windowEnd = drop.TMs + 200L;
        var inWindow = lifecycles.Values
            .Where(e => e.FirstSeenMs <= windowEnd && e.LastSeenMs >= windowStart)
            .OrderBy(e => SortDistKey(e.MinDistToPlayer))
            .ThenByDescending(e => e.SpawnedAfterStart)
            .ThenBy(e => e.FirstSeenMs)
            .ToList();

        var spawnedInWin = inWindow
            .Where(e => e.SpawnedAfterStart && e.FirstSeenMs >= windowStart && e.FirstSeenMs <= windowEnd)
            .ToList();

        var selectedIds = new HashSet<uint>();
        var mergedNearby = new List<BossDiffLifecycle>();
        foreach (var e in spawnedInWin)
        {
            if (selectedIds.Add(e.Id))
                mergedNearby.Add(e);
        }
        foreach (var e in inWindow.Take(60))
        {
            if (selectedIds.Add(e.Id))
                mergedNearby.Add(e);
        }
        mergedNearby.Sort((a, b) =>
        {
            var cmp = SortDistKey(a.MinDistToPlayer).CompareTo(SortDistKey(b.MinDistToPlayer));
            if (cmp != 0) return cmp;
            return a.FirstSeenMs.CompareTo(b.FirstSeenMs);
        });

        hpDropReports.Add(new
        {
            tMs = drop.TMs,
            prevHp = drop.PrevHp,
            hpCur = drop.HpCur,
            drop = drop.Drop,
            playerGrid = drop.PlayerGrid is { } pg ? new[] { MathF.Round(pg.X, 2), MathF.Round(pg.Y, 2) } : null,
            spawnedInWindowCount = spawnedInWin.Count,
            activeInWindowCount = inWindow.Count,
            nearbyEntities = mergedNearby.Select(e =>
                SerializeLifecycle(e, spawnedInWindow: e.SpawnedAfterStart && e.FirstSeenMs >= windowStart && e.FirstSeenMs <= windowEnd)).ToList()
        });
    }

    var dynamicEntities = lifecycles.Values
        .Where(e => e.SpawnedAfterStart || e.DespawnedBeforeEnd)
        .OrderBy(e => SortDistKey(e.MinDistToPlayer))
        .ThenBy(e => e.FirstSeenMs)
        .ToList();

    var allEntitiesOrdered = lifecycles.Values
        .OrderByDescending(e => e.SpawnedAfterStart || e.DespawnedBeforeEnd)
        .ThenBy(e => SortDistKey(e.MinDistToPlayer))
        .ThenBy(e => e.Id)
        .ToList();

    var bossSummary = bossDiff is null ? null : bossDiff.BuildReport();
    var lpSummary = lpDiff.BuildReport();

    var report = new
    {
        capturedAtUtc = DateTime.UtcNow.ToString("O"),
        summary = new
        {
            areaCode,
            playerName,
            playerLevel,
            durationSecRequested = durationSec,
            elapsedMs,
            targetHz = hz,
            intervalMs,
            totalTicks,
            actualHz = Math.Round(actualHz, 2),
            totalEntitiesSeen = lifecycles.Count,
            spawnedAfterStartCount = lifecycles.Values.Count(e => e.SpawnedAfterStart),
            despawnedBeforeEndCount = lifecycles.Values.Count(e => e.DespawnedBeforeEnd),
            visualIdEntitiesCount = lifecycles.Values.Count(e => e.Id >= Poe2.EntityList.VisualIdThreshold),
            noRenderEntitiesCount = lifecycles.Values.Count(e => !e.HasRender),
            hpDropCount = hpDrops.Count,
            primaryBossFound = bossDiff is not null,
            primaryBossMetadata = bossDiff?.Metadata ?? ""
        },
        hpDrops = hpDropReports,
        spawnedOrDespawnedEntities = dynamicEntities.Select(e => SerializeLifecycle(e)).ToList(),
        memoryDiff = new
        {
            primaryBoss = bossSummary,
            localPlayer = lpSummary
        },
        allEntities = allEntitiesOrdered.Select(e => SerializeLifecycle(e)).ToList()
    };

    var fullOutPath = Path.GetFullPath(outPath);
    var outDir = Path.GetDirectoryName(fullOutPath);
    if (!string.IsNullOrEmpty(outDir))
        Directory.CreateDirectory(outDir);

    var jsonOptions = new JsonSerializerOptions
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };
    File.WriteAllText(fullOutPath, JsonSerializer.Serialize(report, jsonOptions));

    // Concise stdout summary
    Console.WriteLine();
    Console.WriteLine("=== Boss Diff Probe Summary (read-only) ===");
    Console.WriteLine($"  Ticks           : {totalTicks} in {elapsedMs}ms ({actualHz:F1} Hz)");
    Console.WriteLine($"  Entities seen   : {lifecycles.Count} total | spawned={lifecycles.Values.Count(e => e.SpawnedAfterStart)} | despawned={lifecycles.Values.Count(e => e.DespawnedBeforeEnd)} | visualId={lifecycles.Values.Count(e => e.Id >= Poe2.EntityList.VisualIdThreshold)} | noRender={lifecycles.Values.Count(e => !e.HasRender)}");

    if (dynamicEntities.Count > 0)
    {
        Console.WriteLine($"  Top spawned/despawned entities (nearest first, showing up to 15 of {dynamicEntities.Count}):");
        foreach (var e in dynamicEntities.Take(15))
        {
            var flags = $"{(e.SpawnedAfterStart ? "SPAWN" : "INIT")}/{(e.DespawnedBeforeEnd ? "DESPAWN" : "ALIVE")}";
            var distStr = e.MinDistToPlayer >= 0f ? $"{e.MinDistToPlayer:F1}" : "noRender";
            Console.WriteLine($"    id=0x{e.Id:X8} [{flags}] dist={distStr} moved={e.MovedCells:F1} react={e.Reaction} R={(e.HasRender ? 1 : 0)} P={(e.HasPositioned ? 1 : 0)} A={(e.HasActor ? 1 : 0)} t=[{e.FirstSeenMs}..{e.LastSeenMs}]ms  {e.Metadata}");
        }
    }

    Console.WriteLine($"  Player HP drops : {hpDrops.Count}");
    foreach (var drop in hpDrops.Take(8))
    {
        var winStart = drop.TMs - 1200L;
        var winEnd = drop.TMs + 200L;
        var spawnedNear = lifecycles.Values
            .Where(e => e.SpawnedAfterStart && e.FirstSeenMs >= winStart && e.FirstSeenMs <= winEnd)
            .OrderBy(e => SortDistKey(e.MinDistToPlayer))
            .Take(5)
            .ToList();
        Console.WriteLine($"    t={drop.TMs}ms HP {drop.PrevHp}->{drop.HpCur} (-{drop.Drop}) spawnedInWin={spawnedNear.Count}");
        foreach (var se in spawnedNear)
        {
            var ds = se.MinDistToPlayer >= 0f ? $"{se.MinDistToPlayer:F1}" : "noRender";
            Console.WriteLine($"      + id=0x{se.Id:X8} dist={ds} t0={se.FirstSeenMs}ms react={se.Reaction} {se.Metadata}");
        }
    }

    PrintMemoryDiffSummary(bossDiff);
    PrintMemoryDiffSummary(lpDiff);

    Console.WriteLine($"  JSON report     : {fullOutPath}");
    return 0;
}

static (nint Render, nint Positioned, nint Actor) ResolveBossDiffComponents(MemoryReader reader, nint entity)
{
    nint render = 0, positioned = 0, actor = 0;
    var details = SafePtr(reader, entity + Poe2.Entity.EntityDetailsPtr);
    if (details == 0) return (0, 0, 0);
    var lookup = SafePtr(reader, details + Poe2.EntityDetails.ComponentLookUpPtr);
    if (lookup == 0) return (0, 0, 0);
    if (!reader.TryReadStruct<StdVector>(entity + Poe2.Entity.ComponentList, out var cl)) return (0, 0, 0);
    var compCount = ((long)cl.Last - (long)cl.First) / 8;
    if (compCount is <= 0 or > 256) return (0, 0, 0);
    var bFirst = SafePtr(reader, lookup + Poe2.ComponentLookUp.NameAndIndexBucket);
    if (!reader.TryReadStruct<nint>(lookup + Poe2.ComponentLookUp.NameAndIndexBucket + 8, out var bLast)) return (0, 0, 0);
    var entries = ((long)bLast - (long)bFirst) / Poe2.ComponentLookUp.EntryStride;
    if (bFirst == 0 || entries is <= 0 or > 256) return (0, 0, 0);

    for (long i = 0; i < entries; i++)
    {
        var e = bFirst + (nint)(i * Poe2.ComponentLookUp.EntryStride);
        if (!reader.TryReadStruct<int>(e + 8, out var index) || index < 0 || index >= compCount) continue;
        var name = reader.ReadStringUtf8(SafePtr(reader, e), 32);
        if (name == "Render")
            render = SafePtr(reader, cl.First + (nint)(index * 8));
        else if (name == "Positioned")
            positioned = SafePtr(reader, cl.First + (nint)(index * 8));
        else if (name == "Actor")
            actor = SafePtr(reader, cl.First + (nint)(index * 8));

        if (render != 0 && positioned != 0 && actor != 0)
            break;
    }
    return (render, positioned, actor);
}

static void SampleMemoryDiffTarget(
    MemoryReader reader,
    BossDiffMemoryTarget target,
    byte[] actorBuf,
    byte[] posBuf,
    Func<long, System.Numerics.Vector2?, BossDiffDerefSample?> derefFn)
{
    if (target.PositionedAddr != 0 && reader.TryReadBytes(target.PositionedAddr, posBuf) == posBuf.Length)
        target.PositionedDiff.RecordTick(posBuf, target.LastGrid, capturePtrDerefs: false, derefFn: null);

    if (target.ActorAddr != 0 && reader.TryReadBytes(target.ActorAddr, actorBuf) == actorBuf.Length)
        target.ActorDiff.RecordTick(actorBuf, target.LastGrid, capturePtrDerefs: true, derefFn: derefFn);
}

static void PrintMemoryDiffSummary(BossDiffMemoryTarget? target)
{
    if (target is null)
    {
        Console.WriteLine("  [PrimaryBoss Diff] <no monster locked>");
        return;
    }

    var rotCands = target.PositionedDiff.GetRotationCandidates();
    var intCands = target.ActorDiff.GetActorIntCandidates();
    var ptrCands = target.ActorDiff.GetActorPtrCandidates();

    Console.WriteLine($"  [{target.Role} Diff] id={target.Id} meta='{target.Metadata}' (ActorSamples={target.ActorDiff.SampleCount}, PosSamples={target.PositionedDiff.SampleCount})");
    Console.WriteLine($"    Positioned float rotation candidates ({rotCands.Count}): " +
        (rotCands.Count == 0
            ? "<none>"
            : string.Join(", ", rotCands.Take(8).Select(c => $"{c.OffsetHex}(chg={c.ChangeCount}, [{string.Join(",", c.Samples.Take(4).Select(v => v.ToString("F3")))}])"))));
    Console.WriteLine($"    Actor int/short candidates ({intCands.Count}): " +
        (intCands.Count == 0
            ? "<none>"
            : string.Join(", ", intCands.Take(8).Select(c => $"{c.OffsetHex}(chg={c.ChangeCount}, [{string.Join(",", c.Samples.Take(4))}])"))));
    Console.WriteLine($"    Actor 8B heap ptr candidates ({ptrCands.Count}): " +
        (ptrCands.Count == 0
            ? "<none>"
            : string.Join(", ", ptrCands.Take(8).Select(c =>
            {
                var derefTag = c.Derefs.Count > 0
                    ? $" derefs={c.Derefs.Count}(f={c.Derefs.Sum(d => d.FloatsIn0To30.Count)},ic={c.Derefs.Sum(d => d.NearbyIntCoords.Count)},fc={c.Derefs.Sum(d => d.NearbyFloatCoords.Count)})"
                    : "";
                return $"{c.OffsetHex}(chg={c.ChangeCount}{derefTag})";
            }))));
}

static string? TryGetOptionString(string[] args, string flag)
{
    var prefix = flag + "=";
    foreach (var a in args)
    {
        if (a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return a[prefix.Length..];
    }
    return TryGetStringArg(args, flag);
}

static int? TryGetOptionInt(string[] args, string flag)
{
    var s = TryGetOptionString(args, flag);
    return s is not null && int.TryParse(s, out var v) ? v : null;
}

static bool HasFlag(string[] args, string flag) => Array.IndexOf(args, flag) >= 0;

static string? TryGetStringArg(string[] args, string flag)
{
    var idx = Array.IndexOf(args, flag);
    return idx >= 0 && idx + 1 < args.Length ? args[idx + 1] : null;
}

static int? TryGetIntArg(string[] args, string flag)
{
    var idx = Array.IndexOf(args, flag);
    if (idx < 0 || idx + 1 >= args.Length) return null;
    return int.TryParse(args[idx + 1], out var v) ? v : null;
}

static nint? TryGetHexArg(string[] args, string flag)
{
    var idx = Array.IndexOf(args, flag);
    if (idx < 0 || idx + 1 >= args.Length) return null;
    var s = args[idx + 1];
    if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s[2..];
    return long.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out var v) ? (nint)v : null;
}

static int RunProbeHover(ProcessHandle process, MemoryReader reader)
{
    Console.WriteLine("--- Probe Hover & ModelBounds (read-only) ---");
    var (slot, igs, ai, lp) = ResolveChain(process, reader);
    if (slot == 0 || ai == 0)
    {
        Console.WriteLine("Not in-game (ResolveChain failed).");
        return 1;
    }

    var live = new Poe2Live(reader, slot);

    var entities = live.Entities(ai);
    var entityAddrs = new Dictionary<nint, Poe2Live.EntityDot>();
    foreach (var e in entities)
        entityAddrs[e.Address] = e;

    Console.WriteLine($"InGameState=0x{igs:X16} AreaInstance=0x{ai:X16} Entities={entities.Count}");
    Console.WriteLine("Nearby monsters Render.ModelBounds (+0x144):");
    var playerGrid = live.PlayerGrid(lp) ?? System.Numerics.Vector2.Zero;
    foreach (var m in entities
        .Where(e => e.Category == Poe2Live.EntityCategory.Monster && e.IsAlive)
        .OrderBy(e => System.Numerics.Vector2.Distance(e.Grid, playerGrid))
        .Take(10))
    {
        Console.WriteLine($"  id={m.Id} boss={m.IsBoss} rarity={m.Rarity} scale={m.Scale:F2} modelH={m.ModelHeightWorld:F1} torsoZ={m.TorsoZOffsetWorld:F1} {m.Metadata}");
    }

    static Dictionary<int, nint> ScanEntityPtrs(MemoryReader r, nint baseAddr, int size, Dictionary<nint, Poe2Live.EntityDot> known)
    {
        var hits = new Dictionary<int, nint>();
        var buf = new byte[size];
        if (r.TryReadBytes(baseAddr, buf) < size) return hits;
        for (var off = 0; off + 8 <= size; off += 8)
        {
            var ptr = (nint)BitConverter.ToInt64(buf, off);
            if (ptr != 0 && known.ContainsKey(ptr))
                hits[off] = ptr;
        }
        return hits;
    }

    var igs1 = ScanEntityPtrs(reader, igs, 0x800, entityAddrs);
    var ai1 = ScanEntityPtrs(reader, ai, 0xA00, entityAddrs);
    Console.WriteLine("Move mouse onto/off a target within 2s to diff HoveredEntity pointer...");
    Thread.Sleep(2000);
    var igs2 = ScanEntityPtrs(reader, igs, 0x800, entityAddrs);
    var ai2 = ScanEntityPtrs(reader, ai, 0xA00, entityAddrs);

    static void PrintDiff(string label, Dictionary<int, nint> a, Dictionary<int, nint> b, Dictionary<nint, Poe2Live.EntityDot> known)
    {
        var keys = a.Keys.Union(b.Keys).OrderBy(k => k).ToList();
        var printed = 0;
        foreach (var off in keys)
        {
            a.TryGetValue(off, out var p1);
            b.TryGetValue(off, out var p2);
            if (p1 == p2) continue;
            var m1 = p1 != 0 && known.TryGetValue(p1, out var e1) ? e1.Metadata : "<null>";
            var m2 = p2 != 0 && known.TryGetValue(p2, out var e2) ? e2.Metadata : "<null>";
            Console.WriteLine($"  [DIFF] {label}+0x{off:X3}: 0x{p1:X} ({m1}) -> 0x{p2:X} ({m2})");
            printed++;
        }
        if (printed == 0)
            Console.WriteLine($"  [DIFF] {label}: no changing entity pointers detected.");
    }

    PrintDiff("InGameState", igs1, igs2, entityAddrs);
    PrintDiff("AreaInstance", ai1, ai2, entityAddrs);
    return 0;
}

static int RunProbeInventory(ProcessHandle process, MemoryReader reader)
{
    Console.WriteLine("--- Probe Inventory & Vendor Sell UI (read-only) ---");
    var (slot, igs, ai, lp) = ResolveChain(process, reader);
    if (slot == 0 || igs == 0) { Console.WriteLine("Not in-game."); return 1; }
    if (!reader.TryReadStruct<nint>(igs + Poe2.InGameState.UiRoot, out var uiRoot) || uiRoot == 0) return 1;
    if (!reader.TryReadStruct<nint>(uiRoot + Poe2.UiElement.Children, out var first)
        || !reader.TryReadStruct<nint>(uiRoot + Poe2.UiElement.Children + 8, out var last)
        || first == 0 || last <= first) return 1;

    var count = (long)(last - first) / 8;
    Console.WriteLine($"UiRoot=0x{uiRoot:X16} children={count}");

    string ReadStdW(nint addr)
    {
        if (addr == 0) return "";
        if (!reader.TryReadStruct<long>(addr + 0x10, out var len) || len <= 0 || len > 256) return "";
        if (!reader.TryReadStruct<long>(addr + 0x18, out var cap) || cap < len || cap > 2048) return "";
        nint strPtr = cap >= 8 ? (reader.TryReadStruct<nint>(addr, out var p) ? p : 0) : addr;
        if (strPtr == 0) return "";
        var s = reader.ReadStringUtf16(strPtr, (int)len);
        return s.Length > (int)len ? s[..(int)len] : s;
    }
    bool IsVis(nint el) => reader.TryReadStruct<uint>(el + Poe2.UiElement.Flags, out var fl) && (fl & (1u << Poe2.UiElement.FlagVisibleBit)) != 0;
    List<nint> Children(nint el)
    {
        var list = new List<nint>();
        if (!reader.TryReadStruct<nint>(el + Poe2.UiElement.Children, out var cf)
            || !reader.TryReadStruct<nint>(el + Poe2.UiElement.Children + 8, out var cl)
            || cf == 0 || cl <= cf) return list;
        var n = (long)(cl - cf) / 8;
        if (n <= 0 || n > 512) return list;
        for (long i = 0; i < n; i++)
            if (reader.TryReadStruct<nint>(cf + (nint)(i * 8), out var c) && c != 0)
                list.Add(c);
        return list;
    }

    // List all UiRoot[i] top-level panels with name/size/vis
    for (long i = 0; i < count && i < 160; i++)
    {
        if (!reader.TryReadStruct<nint>(first + (nint)(i * 8), out var el) || el == 0) continue;
        var name = ReadStdW(el + Poe2.UiElement.ElementName);
        var text = ReadStdW(el + Poe2.UiElementTextAndRect.TextStdWString);
        var kids = Children(el);
        reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.PosX, out var px);
        reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.PosY, out var py);
        reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.Width, out var w);
        reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.Height, out var h);
        if (i is 36 or 54 or 66 or 78 or 86 or 89 || IsVis(el) || !string.IsNullOrEmpty(name) || !string.IsNullOrEmpty(text))
            Console.WriteLine($"  UiRoot[{i}] vis={IsVis(el)} kids={kids.Count} pos=({px:F0},{py:F0}) sz=({w:F0},{h:F0}) name=\"{name}\" text=\"{text}\"");
    }

    // Deep dump UiRoot[36] (InventoryPanel) up to depth 5
    if (count > 36 && reader.TryReadStruct<nint>(first + 36 * 8, out var invRoot) && invRoot != 0)
    {
        Console.WriteLine($"\n=== UiRoot[36] InventoryPanel (0x{invRoot:X16}, vis={IsVis(invRoot)}) ===");
        var q = new Queue<(nint El, int D, string Path, float AbsX, float AbsY)>();
        var seen = new HashSet<nint> { invRoot };
        reader.TryReadStruct<float>(invRoot + Poe2.UiElementTextAndRect.PosX, out var rpx);
        reader.TryReadStruct<float>(invRoot + Poe2.UiElementTextAndRect.PosY, out var rpy);
        q.Enqueue((invRoot, 0, "36", rpx, rpy));
        int printed = 0;
        while (q.Count > 0 && printed < 160)
        {
            var (el, d, path, ax, ay) = q.Dequeue();
            var vis = IsVis(el);
            var name = ReadStdW(el + Poe2.UiElement.ElementName);
            var text = ReadStdW(el + Poe2.UiElementTextAndRect.TextStdWString);
            reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.PosX, out var px);
            reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.PosY, out var py);
            reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.Width, out var w);
            reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.Height, out var h);
            var curAx = d == 0 ? px : ax + px;
            var curAy = d == 0 ? py : ay + py;
            var kids = Children(el);
            Console.WriteLine($"  [{path}] d={d} vis={vis} kids={kids.Count} rel=({px:F0},{py:F0}) abs=({curAx:F0},{curAy:F0}) sz=({w:F0},{h:F0}) name=\"{name}\" text=\"{text}\"");
            printed++;
            if (d < 4)
            {
                for (int i = 0; i < kids.Count; i++)
                    if (seen.Add(kids[i]))
                        q.Enqueue((kids[i], d + 1, $"{path}.{i}", curAx, curAy));
            }
        }

        // Dump [36.7] (54 children = equipment frame/slot anchors) and [36.5.15..38] equipment slot containers
        var invKids = Children(invRoot);
        if (invKids.Count > 7)
        {
            reader.TryReadStruct<float>(invKids[7] + Poe2.UiElementTextAndRect.PosX, out var p7x);
            reader.TryReadStruct<float>(invKids[7] + Poe2.UiElementTextAndRect.PosY, out var p7y);
            var k7 = Children(invKids[7]);
            Console.WriteLine($"\n=== UiRoot[36].7 EQUIP-LAYOUT abs=({rpx + p7x:F0},{rpy + p7y:F0}) kids={k7.Count} ===");
            for (int i = 0; i < k7.Count; i++)
            {
                var c = k7[i];
                reader.TryReadStruct<float>(c + Poe2.UiElementTextAndRect.PosX, out var cx);
                reader.TryReadStruct<float>(c + Poe2.UiElementTextAndRect.PosY, out var cy);
                reader.TryReadStruct<float>(c + Poe2.UiElementTextAndRect.Width, out var cw);
                reader.TryReadStruct<float>(c + Poe2.UiElementTextAndRect.Height, out var ch);
                Console.WriteLine($"  [36.7.{i}] vis={IsVis(c)} abs=({rpx + p7x + cx:F0},{rpy + p7y + cy:F0}) sz=({cw:F0},{ch:F0}) kids={Children(c).Count} name=\"{ReadStdW(c + Poe2.UiElement.ElementName)}\"");
            }
        }
        if (invKids.Count > 5)
        {
            var gKids = Children(invKids[5]);
            Console.WriteLine($"\n=== UiRoot[36].5.15..38 EQUIP-SLOTS (parent chain walk) ===");
            for (int i = 15; i <= 38 && i < gKids.Count; i++)
            {
                var sl = gKids[i];
                reader.TryReadStruct<float>(sl + Poe2.UiElementTextAndRect.PosX, out var sx);
                reader.TryReadStruct<float>(sl + Poe2.UiElementTextAndRect.PosY, out var sy);
                reader.TryReadStruct<float>(sl + Poe2.UiElementTextAndRect.Width, out var sw);
                reader.TryReadStruct<float>(sl + Poe2.UiElementTextAndRect.Height, out var sh);
                // Check float pairs in +0x0C0..+0x140 that look like screen coordinates (1800..2800, 100..1300)
                var extraPos = "";
                for (int off = 0xC0; off <= 0x150; off += 4)
                {
                    if (reader.TryReadStruct<float>(sl + off, out var fx) && reader.TryReadStruct<float>(sl + off + 4, out var fy)
                        && fx is >= 1800f and <= 2844f && fy is >= 120f and <= 1300f)
                        extraPos += $" +0x{off:X}=({fx:F0},{fy:F0})";
                }
                var slKids = Children(sl);
                Console.WriteLine($"  [36.5.{i}] vis={IsVis(sl)} rel=({sx:F0},{sy:F0}) sz=({sw:F0},{sh:F0}) kids={slKids.Count}{extraPos}");
            }
            if (gKids.Count > 39)
            {
                var bagGrid = gKids[39];
                reader.TryReadStruct<float>(bagGrid + Poe2.UiElementTextAndRect.PosX, out var bx);
                reader.TryReadStruct<float>(bagGrid + Poe2.UiElementTextAndRect.PosY, out var by);
                reader.TryReadStruct<float>(bagGrid + Poe2.UiElementTextAndRect.Width, out var bw);
                reader.TryReadStruct<float>(bagGrid + Poe2.UiElementTextAndRect.Height, out var bh);
                var bKids = Children(bagGrid);
                Console.WriteLine($"\n=== BACKPACK GRID UiRoot[36].5.39 (0x{bagGrid:X16}) pos=({bx:F0},{by:F0}) sz=({bw:F0},{bh:F0}) kids={bKids.Count} ===");
                for (int i = 0; i < bKids.Count; i++)
                {
                    var sub = bKids[i];
                    var sKids = Children(sub);
                    reader.TryReadStruct<float>(sub + Poe2.UiElementTextAndRect.PosX, out var sx);
                    reader.TryReadStruct<float>(sub + Poe2.UiElementTextAndRect.PosY, out var sy);
                    reader.TryReadStruct<float>(sub + Poe2.UiElementTextAndRect.Width, out var sw);
                    reader.TryReadStruct<float>(sub + Poe2.UiElementTextAndRect.Height, out var sh);
                    Console.WriteLine($"  [36.5.39.{i}] vis={IsVis(sub)} pos=({sx:F0},{sy:F0}) sz=({sw:F0},{sh:F0}) kids={sKids.Count} name=\"{ReadStdW(sub + Poe2.UiElement.ElementName)}\"");
                    for (int j = 0; j < sKids.Count && j < 80; j++)
                    {
                        var it = sKids[j];
                        reader.TryReadStruct<float>(it + Poe2.UiElementTextAndRect.PosX, out var ix);
                        reader.TryReadStruct<float>(it + Poe2.UiElementTextAndRect.PosY, out var iy);
                        reader.TryReadStruct<float>(it + Poe2.UiElementTextAndRect.Width, out var iw);
                        reader.TryReadStruct<float>(it + Poe2.UiElementTextAndRect.Height, out var ih);
                        var itKids = Children(it);
                        var txt = ReadStdW(it + Poe2.UiElementTextAndRect.TextStdWString);
                        // Also check 1-level child texts (stack count!)
                        var subTxt = "";
                        foreach (var tk in itKids.Take(6))
                        {
                            var t2 = ReadStdW(tk + Poe2.UiElementTextAndRect.TextStdWString);
                            if (!string.IsNullOrEmpty(t2)) subTxt += t2 + " ";
                        }
                        Console.WriteLine($"    item[{j}] vis={IsVis(it)} pos=({ix:F0},{iy:F0}) sz=({iw:F0},{ih:F0}) grid=({ix/78f:F1},{iy/78f:F1} {iw/78f:F1}x{ih/78f:F1}) kids={itKids.Count} name=\"{ReadStdW(it + Poe2.UiElement.ElementName)}\" txt=\"{txt}\" sub=\"{subTxt.Trim()}\"");
                    }
                }
            }
        }
    }

    var liveInv = new Poe2Live(reader, slot);
    var invInfo = liveInv.ReadInventoryUi(igs);
    var pbDesc = invInfo.PortalHudButton is { } pb ? $"({pb.X:F0},{pb.Y:F0} {pb.Width:F0}x{pb.Height:F0})" : "null";
    var eqDesc = invInfo.EquipmentSlots is { Count: > 0 } eq ? $"{eq.Count} [{string.Join(", ", eq.Values.Select(v => $"{v.SlotName}@({v.AbsX:F0},{v.AbsY:F0})"))}]" : "0";
    Console.WriteLine($"[LIVE-VERIFY] ReadInventoryUi: InvOpen={invInfo.IsInventoryOpen} VendorOpen={invInfo.IsVendorWindowOpen} Gold={invInfo.Gold} Grid=({invInfo.GridAbsX:F0},{invInfo.GridAbsY:F0} {invInfo.GridWidth:F0}x{invInfo.GridHeight:F0}) Occupied={invInfo.OccupiedCells}/{invInfo.TotalCells} Items={invInfo.Items.Count} PortalBtn={pbDesc} EquipSlots={eqDesc} CanvasH={invInfo.CanvasHeight:F0}");
    foreach (var it in invInfo.Items.Take(20))
        Console.WriteLine($"  [LIVE-ITEM] col={it.Col} row={it.Row} sz={it.CellsW}x{it.CellsH} abs=({it.AbsX:F0},{it.AbsY:F0}) txt=\"{it.Text}\"");

    // Dump UiRoot[86] (NPCBuyWindow) visible hierarchy to locate live vendor stock items & price nodes
    if (count > 86 && reader.TryReadStruct<nint>(first + 86 * 8, out var shopRoot) && shopRoot != 0 && IsVis(shopRoot))
    {
        Console.WriteLine($"\n=== UiRoot[86] NPCBuyWindow (0x{shopRoot:X16}, vis=True) ===");
        var sq = new Queue<(nint El, int D, string Path, float AbsX, float AbsY)>();
        var sseen = new HashSet<nint> { shopRoot };
        reader.TryReadStruct<float>(shopRoot + Poe2.UiElementTextAndRect.PosX, out var spx);
        reader.TryReadStruct<float>(shopRoot + Poe2.UiElementTextAndRect.PosY, out var spy);
        sq.Enqueue((shopRoot, 0, "86", spx, spy));
        int sp = 0;
        while (sq.Count > 0 && sp < 260)
        {
            var (el, d, path, ax, ay) = sq.Dequeue();
            var vis = IsVis(el);
            if (!vis && d > 0) continue;
            var name = ReadStdW(el + Poe2.UiElement.ElementName);
            var text = ReadStdW(el + Poe2.UiElementTextAndRect.TextStdWString);
            reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.PosX, out var px);
            reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.PosY, out var py);
            reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.Width, out var w);
            reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.Height, out var h);
            var curAx = d == 0 ? px : ax + px;
            var curAy = d == 0 ? py : ay + py;
            var kids = Children(el);
            if (d <= 5 || (w >= 60 && h >= 60) || !string.IsNullOrEmpty(name) || !string.IsNullOrEmpty(text))
            {
                Console.WriteLine($"  [{path}] d={d} kids={kids.Count} rel=({px:F0},{py:F0}) abs=({curAx:F0},{curAy:F0}) sz=({w:F0},{h:F0}) name=\"{name}\" text=\"{text}\"");
                sp++;
            }
            if (d < 6)
            {
                for (int i = 0; i < kids.Count; i++)
                    if (sseen.Add(kids[i]))
                        sq.Enqueue((kids[i], d + 1, $"{path}.{i}", curAx, curAy));
            }
        }
    }

    // Dump UiRoot[103] (HUD) visible children up to depth 5 to locate built-in Town Portal skill button
    if (count > 103 && reader.TryReadStruct<nint>(first + 103 * 8, out var hudRoot) && hudRoot != 0)
    {
        Console.WriteLine($"\n=== UiRoot[103] HUD (0x{hudRoot:X16}, vis={IsVis(hudRoot)}) ===");
        var hq = new Queue<(nint El, int D, string Path, float AbsX, float AbsY)>();
        var hseen = new HashSet<nint> { hudRoot };
        reader.TryReadStruct<float>(hudRoot + Poe2.UiElementTextAndRect.PosX, out var hpx);
        reader.TryReadStruct<float>(hudRoot + Poe2.UiElementTextAndRect.PosY, out var hpy);
        hq.Enqueue((hudRoot, 0, "103", hpx, hpy));
        int hp = 0;
        while (hq.Count > 0 && hp < 320)
        {
            var (el, d, path, ax, ay) = hq.Dequeue();
            var vis = IsVis(el);
            if (!vis && d > 0) continue;
            var name = ReadStdW(el + Poe2.UiElement.ElementName);
            var text = ReadStdW(el + Poe2.UiElementTextAndRect.TextStdWString);
            reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.PosX, out var px);
            reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.PosY, out var py);
            reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.Width, out var w);
            reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.Height, out var h);
            var curAx = d == 0 ? px : ax + px;
            var curAy = d == 0 ? py : ay + py;
            var kids = Children(el);
            if (d <= 4 || !string.IsNullOrEmpty(name) || !string.IsNullOrEmpty(text))
            {
                Console.WriteLine($"  [{path}] d={d} kids={kids.Count} abs=({curAx:F0},{curAy:F0}) sz=({w:F0},{h:F0}) name=\"{name}\" text=\"{text}\"");
                hp++;
            }
            if (d < 5)
            {
                for (int i = 0; i < kids.Count; i++)
                    if (hseen.Add(kids[i]))
                        hq.Enqueue((kids[i], d + 1, $"{path}.{i}", curAx, curAy));
            }
        }
    }

    return 0;
}

static int RunProbeSkills(ProcessHandle process, MemoryReader reader, int? explicitRootIdx)
{
    Console.WriteLine("--- Probe Skills Panel (G), Skill Bar HUD, Spirit & Gemcutting UI (read-only) ---");
    var (slot, igs, ai, lp) = ResolveChain(process, reader);
    if (slot == 0 || igs == 0) { Console.WriteLine("Not in-game."); return 1; }
    var live = new Poe2Live(reader, slot);
    var pName = live.PlayerName(lp);
    var pLevel = live.PlayerLevel(lp);
    var area = live.AreaCode(ai);
    Console.WriteLine($"Player=\"{pName}\" Lv={pLevel} Area={area}");

    if (!reader.TryReadStruct<nint>(igs + Poe2.InGameState.UiRoot, out var uiRoot) || uiRoot == 0) return 1;
    if (!reader.TryReadStruct<nint>(uiRoot + Poe2.UiElement.Children, out var first)
        || !reader.TryReadStruct<nint>(uiRoot + Poe2.UiElement.Children + 8, out var last)
        || first == 0 || last <= first) return 1;

    var count = (long)(last - first) / 8;
    Console.WriteLine($"UiRoot=0x{uiRoot:X16} children={count}");

    string ReadStdW(nint addr)
    {
        if (addr == 0) return "";
        if (!reader.TryReadStruct<long>(addr + 0x10, out var len) || len <= 0 || len > 256) return "";
        if (!reader.TryReadStruct<long>(addr + 0x18, out var cap) || cap < len || cap > 2048) return "";
        nint strPtr = cap >= 8 ? (reader.TryReadStruct<nint>(addr, out var p) ? p : 0) : addr;
        if (strPtr == 0) return "";
        var s = reader.ReadStringUtf16(strPtr, (int)len);
        return s.Length > (int)len ? s[..(int)len] : s;
    }
    bool IsVis(nint el) => reader.TryReadStruct<uint>(el + Poe2.UiElement.Flags, out var fl) && (fl & (1u << Poe2.UiElement.FlagVisibleBit)) != 0;
    List<nint> Children(nint el)
    {
        var list = new List<nint>();
        if (!reader.TryReadStruct<nint>(el + Poe2.UiElement.Children, out var cf)
            || !reader.TryReadStruct<nint>(el + Poe2.UiElement.Children + 8, out var cl)
            || cf == 0 || cl <= cf) return list;
        var n = (long)(cl - cf) / 8;
        if (n <= 0 || n > 512) return list;
        for (long i = 0; i < n; i++)
            if (reader.TryReadStruct<nint>(cf + (nint)(i * 8), out var c) && c != 0)
                list.Add(c);
        return list;
    }

    void DumpTree(nint root, string rootTag, int maxDepth, int maxNodes, bool visibleOnly, float minAbsY = -99999f)
    {
        Console.WriteLine($"\n=== {rootTag} (0x{root:X16}, vis={IsVis(root)}) ===");
        var q = new Queue<(nint El, int D, string Path, float AbsX, float AbsY, bool AncVis)>();
        var seen = new HashSet<nint> { root };
        reader.TryReadStruct<float>(root + Poe2.UiElementTextAndRect.PosX, out var rpx);
        reader.TryReadStruct<float>(root + Poe2.UiElementTextAndRect.PosY, out var rpy);
        q.Enqueue((root, 0, rootTag, rpx, rpy, IsVis(root)));
        int printed = 0;
        while (q.Count > 0 && printed < maxNodes)
        {
            var (el, d, path, ax, ay, ancVis) = q.Dequeue();
            var vis = IsVis(el);
            var effVis = ancVis && vis;
            if (visibleOnly && d > 0 && !vis) continue;
            reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.PosX, out var px);
            reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.PosY, out var py);
            reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.Width, out var w);
            reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.Height, out var h);
            var curAx = d == 0 ? px : ax + px;
            var curAy = d == 0 ? py : ay + py;
            var name = ReadStdW(el + Poe2.UiElement.ElementName);
            var text = ReadStdW(el + Poe2.UiElementTextAndRect.TextStdWString);
            var kids = Children(el);
            var yOk = curAy + h >= minAbsY || d <= 2;
            if (yOk && (d <= 3 || !string.IsNullOrEmpty(name) || !string.IsNullOrEmpty(text) || (w >= 20 && h >= 20 && kids.Count == 0)))
            {
                Console.WriteLine($"  [{path}] d={d} vis={vis}(eff={effVis}) kids={kids.Count} rel=({px:F0},{py:F0}) abs=({curAx:F0},{curAy:F0}) sz=({w:F0},{h:F0}) name=\"{name}\" text=\"{text}\" @0x{el:X}");
                printed++;
            }
            if (d < maxDepth)
            {
                for (int i = 0; i < kids.Count; i++)
                    if (seen.Add(kids[i]))
                        q.Enqueue((kids[i], d + 1, $"{path}.{i}", curAx, curAy, effVis));
            }
        }
    }

    if (explicitRootIdx is { } idx && idx >= 0 && idx < count)
    {
        if (reader.TryReadStruct<nint>(first + (nint)(idx * 8), out var targetEl) && targetEl != 0)
            DumpTree(targetEl, $"UiRoot[{idx}]", maxDepth: 10, maxNodes: 650, visibleOnly: false);
        return 0;
    }

    var nearbyHostiles = live.Entities(ai).Count(e => e.Category == Poe2Live.EntityCategory.Monster && e.IsAlive && !e.IsFriendly
        && System.Numerics.Vector2.Distance(e.Grid, live.PlayerGrid(lp) ?? default) <= 65f);
    var pGrid = live.PlayerGrid(lp) ?? default;
    var vitals = live.PlayerVitals(lp);
    Console.WriteLine($"PlayerGrid=({pGrid.X:F1},{pGrid.Y:F1}) Vitals={vitals} NearbyHostiles(65)={nearbyHostiles}");

    // Deep inspect skills_bar (UiRoot[103].10.11) including hidden children (popup skill picker + bound skill flags!)
    if (count > 103 && reader.TryReadStruct<nint>(first + 103 * 8, out var hudRoot2) && hudRoot2 != 0)
    {
        var hKids = Children(hudRoot2);
        if (hKids.Count > 10)
        {
            var hrKids = Children(hKids[10]);
            // Print all children of HUDRight (103.10) to find Spirit counter / skill bar / popups
            Console.WriteLine("\n=== UiRoot[103].10 HUDRight direct children ===");
            for (int hi = 0; hi < hrKids.Count; hi++)
            {
                var c = hrKids[hi];
                reader.TryReadStruct<float>(c + Poe2.UiElementTextAndRect.PosX, out var cx);
                reader.TryReadStruct<float>(c + Poe2.UiElementTextAndRect.PosY, out var cy);
                reader.TryReadStruct<float>(c + Poe2.UiElementTextAndRect.Width, out var cw);
                reader.TryReadStruct<float>(c + Poe2.UiElementTextAndRect.Height, out var ch);
                Console.WriteLine($"  [103.10.{hi}] vis={IsVis(c)} kids={Children(c).Count} rel=({cx:F0},{cy:F0}) sz=({cw:F0},{ch:F0}) name=\"{ReadStdW(c + Poe2.UiElement.ElementName)}\" text=\"{ReadStdW(c + Poe2.UiElementTextAndRect.TextStdWString)}\"");
            }
            if (hrKids.Count > 11)
            {
                var sb = hrKids[11];
                var sbKids = Children(sb);
                Console.WriteLine($"\n=== UiRoot[103].10.11 skills_bar (kids={sbKids.Count}) ===");
                for (int si = 0; si < sbKids.Count; si++)
                {
                    var sEl = sbKids[si];
                    reader.TryReadStruct<float>(sEl + Poe2.UiElementTextAndRect.PosX, out var sx);
                    reader.TryReadStruct<float>(sEl + Poe2.UiElementTextAndRect.PosY, out var sy);
                    reader.TryReadStruct<float>(sEl + Poe2.UiElementTextAndRect.Width, out var sw);
                    reader.TryReadStruct<float>(sEl + Poe2.UiElementTextAndRect.Height, out var sh);
                    var sk = Children(sEl);
                    var visBits = string.Join(",", sk.Select((k, ki) => $"{ki}:{(IsVis(k) ? "1" : "0")}"));
                    // Also read any text inside slot subtree
                    var slotTexts = new List<string>();
                    var sq = new Queue<(nint E, int D)>();
                    sq.Enqueue((sEl, 0));
                    while (sq.Count > 0 && slotTexts.Count < 8)
                    {
                        var (ce, cd) = sq.Dequeue();
                        var ct = ReadStdW(ce + Poe2.UiElementTextAndRect.TextStdWString);
                        if (!string.IsNullOrEmpty(ct)) slotTexts.Add($"d{cd}:{ct}");
                        if (cd < 5) foreach (var ck in Children(ce)) sq.Enqueue((ck, cd + 1));
                    }
                    // Scan skill-id / metadata hints on sEl [0x200..0x420]
                    var ptrHints = new List<string>();
                    for (int off = 0x200; off <= 0x420; off += 8)
                    {
                        if (reader.TryReadStruct<nint>(sEl + off, out var pv) && pv > 0x10000 && pv < 0x7FFFFFFFFFFF)
                        {
                            var st = ReadStdW(pv);
                            if (st.Length is >= 2 and <= 64 && !st.Contains('\0')) ptrHints.Add($"+0x{off:X}->\"{st}\"");
                        }
                    }
                    Console.WriteLine($"  slot[{si,2}] vis={IsVis(sEl)} pos=({sx:F0},{sy:F0}) sz=({sw:F0},{sh:F0}) kids={sk.Count} kidVis=[{visBits}] texts=[{string.Join("|", slotTexts)}] hints=[{string.Join(",", ptrHints.Take(4))}] @0x{sEl:X}");
                }
            }
        }
    }

    Console.WriteLine("\n=== UiRoot Summary (visible OR skill/gem/spirit/bar/stash related) ===");
    for (long i = 0; i < count && i < 200; i++)
    {
        if (!reader.TryReadStruct<nint>(first + (nint)(i * 8), out var el) || el == 0) continue;
        var vis = IsVis(el);
        var name = ReadStdW(el + Poe2.UiElement.ElementName);
        var text = ReadStdW(el + Poe2.UiElementTextAndRect.TextStdWString);
        var kids = Children(el);
        reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.PosX, out var px);
        reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.PosY, out var py);
        reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.Width, out var w);
        reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.Height, out var h);
        var interesting = vis
            || i is >= 45 and <= 65
            || i is 36 or 37 or 38 or 103
            || name.Contains("skill", StringComparison.OrdinalIgnoreCase)
            || name.Contains("gem", StringComparison.OrdinalIgnoreCase)
            || name.Contains("spirit", StringComparison.OrdinalIgnoreCase)
            || name.Contains("bar", StringComparison.OrdinalIgnoreCase)
            || name.Contains("stash", StringComparison.OrdinalIgnoreCase);
        if (interesting)
            Console.WriteLine($"  UiRoot[{i,3}] vis={vis} kids={kids.Count} pos=({px:F0},{py:F0}) sz=({w:F0},{h:F0}) name=\"{name}\" text=\"{text}\"");
    }

    // Dump Skills panels [50], [51] and Gemcut panels [57], [59] if visible (or shallow if hidden)
    int[] keyPanels = [50, 51, 57, 59];
    foreach (var pi in keyPanels)
    {
        if (pi < count && reader.TryReadStruct<nint>(first + pi * 8, out var pel) && pel != 0)
        {
            var vis = IsVis(pel);
            DumpTree(pel, $"UiRoot[{pi}]", maxDepth: vis ? 8 : 4, maxNodes: vis ? 420 : 80, visibleOnly: vis);
        }
    }

    // Dump HUD UiRoot[103] lower skill bar & spirit globe region (absY >= 1100 on 1600p canvas)
    if (count > 103 && reader.TryReadStruct<nint>(first + 103 * 8, out var hudEl) && hudEl != 0)
    {
        DumpTree(hudEl, "UiRoot[103]_SkillBar", maxDepth: 7, maxNodes: 350, visibleOnly: true, minAbsY: 1100f);
    }

    // Also inspect LocalPlayer Actor component skill list / Spirit vitals if present!
    var inv = live.ReadInventoryUi(igs);
    Console.WriteLine($"\n[Inventory] Open={inv.IsInventoryOpen} Gold={inv.Gold} Items={inv.Items.Count} Occupied={inv.OccupiedCells}/{inv.TotalCells}");
    return 0;
}

static int RunProbeSkillsLive(ProcessHandle process, MemoryReader reader)
{
    Console.WriteLine("--- Probe Skills Panel Rows, Spirit Counter, Skill Picker & Gemcut Controls (read-only) ---");
    var (slot, igs, ai, lp) = ResolveChain(process, reader);
    if (slot == 0 || igs == 0) { Console.WriteLine("Not in-game."); return 1; }
    if (!reader.TryReadStruct<nint>(igs + Poe2.InGameState.UiRoot, out var uiRoot) || uiRoot == 0) return 1;
    if (!reader.TryReadStruct<nint>(uiRoot + Poe2.UiElement.Children, out var first)
        || !reader.TryReadStruct<nint>(uiRoot + Poe2.UiElement.Children + 8, out var last)
        || first == 0 || last <= first) return 1;
    var count = (long)(last - first) / 8;

    string ReadStdW(nint addr)
    {
        if (addr == 0) return "";
        if (!reader.TryReadStruct<long>(addr + 0x10, out var len) || len <= 0 || len > 256) return "";
        if (!reader.TryReadStruct<long>(addr + 0x18, out var cap) || cap < len || cap > 2048) return "";
        nint strPtr = cap >= 8 ? (reader.TryReadStruct<nint>(addr, out var p) ? p : 0) : addr;
        if (strPtr == 0) return "";
        var s = reader.ReadStringUtf16(strPtr, (int)len);
        return s.Length > (int)len ? s[..(int)len] : s;
    }
    bool IsVis(nint el) => reader.TryReadStruct<uint>(el + Poe2.UiElement.Flags, out var fl) && (fl & (1u << Poe2.UiElement.FlagVisibleBit)) != 0;
    List<nint> Children(nint el)
    {
        var list = new List<nint>();
        if (!reader.TryReadStruct<nint>(el + Poe2.UiElement.Children, out var cf)
            || !reader.TryReadStruct<nint>(el + Poe2.UiElement.Children + 8, out var cl)
            || cf == 0 || cl <= cf) return list;
        var n = (long)(cl - cf) / 8;
        if (n <= 0 || n > 512) return list;
        for (long i = 0; i < n; i++)
            if (reader.TryReadStruct<nint>(cf + (nint)(i * 8), out var c) && c != 0)
                list.Add(c);
        return list;
    }
    (float X, float Y, float W, float H) Rect(nint el)
    {
        reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.PosX, out var px);
        reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.PosY, out var py);
        reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.Width, out var w);
        reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.Height, out var h);
        return (px, py, w, h);
    }

    void DumpAllRecursive(nint el, string path, float ax, float ay, int depth, int maxDepth, ref int budget, bool skipInvisible)
    {
        if (budget <= 0) return;
        var vis = IsVis(el);
        if (skipInvisible && depth > 0 && !vis) return;
        var (px, py, w, h) = Rect(el);
        var curAx = depth == 0 ? px : ax + px;
        var curAy = depth == 0 ? py : ay + py;
        var nm = ReadStdW(el + Poe2.UiElement.ElementName);
        var tx = ReadStdW(el + Poe2.UiElementTextAndRect.TextStdWString).Replace("\r", "").Replace("\n", "\\n");
        var kids = Children(el);
        Console.WriteLine($"  [{path}] d={depth} vis={vis} kids={kids.Count} rel=({px:F0},{py:F0}) abs=({curAx:F0},{curAy:F0}) sz=({w:F0},{h:F0}) name=\"{nm}\" text=\"{tx}\"");
        budget--;
        if (depth >= maxDepth) return;
        for (int i = 0; i < kids.Count && budget > 0; i++)
            DumpAllRecursive(kids[i], $"{path}.{i}", curAx, curAy, depth + 1, maxDepth, ref budget, skipInvisible);
    }

    // 1) Skills Panel UiRoot[50]: find all VISIBLE rows or rows with a real skill name
    if (count > 50 && reader.TryReadStruct<nint>(first + 50 * 8, out var p50) && p50 != 0)
    {
        Console.WriteLine($"\n=== UiRoot[50] Skills Panel (vis={IsVis(p50)}) ===");
        var p50r = Rect(p50);
        // Walk to UiRoot[50].2.0.1.1.0 (row list) and also print all non-row children of [50].2.0
        var c2 = Children(p50).ElementAtOrDefault(2);
        var c2r = c2 != 0 ? Rect(c2) : default;
        var c20 = c2 != 0 ? Children(c2).ElementAtOrDefault(0) : 0;
        var c20r = c20 != 0 ? Rect(c20) : default;
        float ax20 = p50r.X + c2r.X + c20r.X, ay20 = p50r.Y + c2r.Y + c20r.Y;
        var c20Kids = c20 != 0 ? Children(c20) : [];
        for (int i = 0; i < c20Kids.Count; i++)
        {
            var r = Rect(c20Kids[i]);
            var tx = ReadStdW(c20Kids[i] + Poe2.UiElementTextAndRect.TextStdWString).Replace("\n", "\\n");
            Console.WriteLine($"  [50.2.0.{i}] vis={IsVis(c20Kids[i])} kids={Children(c20Kids[i]).Count} abs=({ax20 + r.X:F0},{ay20 + r.Y:F0}) sz=({r.W:F0},{r.H:F0}) name=\"{ReadStdW(c20Kids[i] + Poe2.UiElement.ElementName)}\" text=\"{tx}\"");
        }
        if (c20Kids.Count > 1)
        {
            var scroller = c20Kids[1];
            var sr = Rect(scroller);
            float sax = ax20 + sr.X, say = ay20 + sr.Y;
            var sKids = Children(scroller);
            for (int si = 0; si < sKids.Count; si++)
            {
                var r = Rect(sKids[si]);
                Console.WriteLine($"  [50.2.0.1.{si}] vis={IsVis(sKids[si])} kids={Children(sKids[si]).Count} abs=({sax + r.X:F0},{say + r.Y:F0}) sz=({r.W:F0},{r.H:F0}) name=\"{ReadStdW(sKids[si] + Poe2.UiElement.ElementName)}\"");
            }
            if (sKids.Count > 1)
            {
                var k1 = sKids[1];
                var k1r = Rect(k1);
                var k1Kids = Children(k1);
                if (k1Kids.Count > 0)
                {
                    var rowContainer = k1Kids[0];
                    var rcr = Rect(rowContainer);
                    float baseAx = sax + k1r.X + rcr.X;
                    float baseAy = say + k1r.Y + rcr.Y;
                    var rows = Children(rowContainer);
                    Console.WriteLine($"  RowContainer [50.2.0.1.1.0] vis={IsVis(rowContainer)} abs=({baseAx:F0},{baseAy:F0}) sz=({rcr.W:F0},{rcr.H:F0}) totalRows={rows.Count}");
                    for (int ri = 0; ri < rows.Count; ri++)
                    {
                        var row = rows[ri];
                        var rVis = IsVis(row);
                        var rr = Rect(row);
                        // Check if row is visible OR has a non-empty title at row.0.5
                        var rk0 = Children(row).ElementAtOrDefault(0);
                        var titleEl = rk0 != 0 ? Children(rk0).ElementAtOrDefault(5) : 0;
                        var titleTxt = titleEl != 0 ? ReadStdW(titleEl + Poe2.UiElementTextAndRect.TextStdWString) : "";
                        if (!rVis && string.IsNullOrEmpty(titleTxt)) continue;
                        string FindArtPath(nint rootNode)
                        {
                            var found = new List<string>();
                            var q = new Queue<(nint E, int D)>();
                            q.Enqueue((rootNode, 0));
                            while (q.Count > 0 && found.Count < 8)
                            {
                                var (e, d) = q.Dequeue();
                                if (reader.TryReadStruct<nint>(e + 0x240, out var p240) && p240 > 0x10000 && p240 < 0x7FFFFFFFFFFF
                                    && reader.TryReadStruct<nint>(p240 + 0x08, out var sp) && sp > 0x10000 && sp < 0x7FFFFFFFFFFF)
                                {
                                    var w = reader.ReadStringUtf16(sp, 96);
                                    if (w.Contains("Art/", StringComparison.OrdinalIgnoreCase)) found.Add(w);
                                }
                                if (d < 4) foreach (var k in Children(e)) q.Enqueue((k, d + 1));
                            }
                            return string.Join(" ; ", found);
                        }
                        var icon8 = rk0 != 0 ? Children(rk0).ElementAtOrDefault(8) : 0;
                        var subRow = rk0 != 0 ? Children(Children(rk0).ElementAtOrDefault(1)).ElementAtOrDefault(0) : 0;
                        var subTitle = subRow != 0 ? ReadStdW(Children(subRow).ElementAtOrDefault(1) + Poe2.UiElementTextAndRect.TextStdWString) : "";
                        Console.WriteLine($"  [ROW-ICON] row[{ri}] title=\"{titleTxt}\" icon=\"{(icon8 != 0 ? FindArtPath(icon8) : "")}\" | subTitle=\"{subTitle}\" subIcon=\"{(subRow != 0 ? FindArtPath(subRow) : "")}\"");
                    }
                    // Also inspect ONE GemCut card in UiRoot[57] and UiRoot[58] completely!
                    foreach (var gi in new[] { 57, 58, 59 })
                    {
                        if (gi >= count || !reader.TryReadStruct<nint>(first + gi * 8, out var gRoot) || gRoot == 0) continue;
                        var gKids = Children(gRoot);
                        Console.WriteLine($"\n=== GemCut[{gi}] detailed controls (kids={gKids.Count}) ===");
                        for (int ci = 0; ci < Math.Min(3, gKids.Count); ci++)
                        {
                            int gb = 25;
                            DumpAllRecursive(gKids[ci], $"g{gi}.{ci}", 0, 0, 0, 4, ref gb, skipInvisible: false);
                        }
                        var g3 = gKids.ElementAtOrDefault(3);
                        var g31 = g3 != 0 ? Children(g3).ElementAtOrDefault(1) : 0;
                        var g310 = g31 != 0 ? Children(g31).ElementAtOrDefault(0) : 0;
                        var g3102 = g310 != 0 ? Children(g310).ElementAtOrDefault(2) : 0;
                        var tiers = g3102 != 0 ? Children(g3102) : [];
                        Console.WriteLine($"  GemCut[{gi}] tiers={tiers.Count}");
                        for (int ti = 0; ti < Math.Min(3, tiers.Count); ti++)
                        {
                            var tGrid = Children(tiers[ti]).ElementAtOrDefault(2);
                            var cards = tGrid != 0 ? Children(tGrid) : [];
                            Console.WriteLine($"    tier[{ti}] vis={IsVis(tiers[ti])} cards={cards.Count}");
                            if (cards.Count > 0)
                            {
                                int cb = 30;
                                DumpAllRecursive(cards[0], $"g{gi}.t{ti}.c0", 0, 0, 0, 4, ref cb, skipInvisible: false);
                                // Check icon path on card[0] children
                                var cKids = Children(cards[0]);
                                for (int ck = 0; ck < cKids.Count; ck++)
                                {
                                    if (reader.TryReadStruct<nint>(cKids[ck] + 0x240, out var p240) && p240 > 0x10000 && p240 < 0x7FFFFFFFFFFF
                                        && reader.TryReadStruct<nint>(p240 + 0x08, out var sp) && sp > 0x10000 && sp < 0x7FFFFFFFFFFF)
                                        Console.WriteLine($"      card[0].{ck} icon=\"{reader.ReadStringUtf16(sp, 96)}\"");
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    // 2) Spirit counter & skills_list popup under UiRoot[103]
    if (count > 103 && reader.TryReadStruct<nint>(first + 103 * 8, out var hud) && hud != 0)
    {
        Console.WriteLine("\n=== UiRoot[103] Spirit & Text Elements ===");
        var q = new Queue<(nint El, string P, float Ax, float Ay, int D)>();
        var seen = new HashSet<nint> { hud };
        q.Enqueue((hud, "103", 0, 0, 0));
        while (q.Count > 0 && seen.Count < 2500)
        {
            var (el, p, ax, ay, d) = q.Dequeue();
            var (px, py, w, h) = Rect(el);
            var cax = d == 0 ? px : ax + px;
            var cay = d == 0 ? py : ay + py;
            var nm = ReadStdW(el + Poe2.UiElement.ElementName);
            var tx = ReadStdW(el + Poe2.UiElementTextAndRect.TextStdWString).Replace("\n", "\\n");
            if (nm.Contains("spirit", StringComparison.OrdinalIgnoreCase)
                || nm.Contains("skills_list", StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrEmpty(tx) && (tx.Contains('/') || tx.Contains("精魂") || tx.Contains("Spirit", StringComparison.OrdinalIgnoreCase))))
            {
                Console.WriteLine($"  [{p}] vis={IsVis(el)} kids={Children(el).Count} abs=({cax:F0},{cay:F0}) sz=({w:F0},{h:F0}) name=\"{nm}\" text=\"{tx}\"");
            }
            if (d < 8)
            {
                var ks = Children(el);
                for (int i = 0; i < ks.Count; i++)
                    if (seen.Add(ks[i])) q.Enqueue((ks[i], $"{p}.{i}", cax, cay, d + 1));
            }
        }

        // Deep dump skills_list (find by name under HUDRight since PoE2 brings it to front z-order when open!)
        var hr = Children(hud).ElementAtOrDefault(10);
        if (hr != 0)
        {
            var hrr = Rect(hr);
            nint sl = 0;
            foreach (var hc in Children(hr))
            {
                if (string.Equals(ReadStdW(hc + Poe2.UiElement.ElementName), "skills_list", StringComparison.OrdinalIgnoreCase))
                {
                    sl = hc;
                    break;
                }
            }
            if (sl != 0)
            {
                Console.WriteLine($"\n=== HUDRight -> skills_list (vis={IsVis(sl)}) ===");
                int b = 260;
                DumpAllRecursive(sl, "skills_list", hrr.X, hrr.Y, 0, 7, ref b, skipInvisible: false);
            }

            // Scan skills_bar slots [0..7] and skills_list tiles for SkillId / IconPath / Tooltip UiElement pointer!
            void InspectSkillSlotElement(string tag, nint el)
            {
                var buf = new byte[0x580];
                var got = reader.TryReadBytes(el, buf);
                if (got < 0x200) return;
                var findings = new List<string>();
                // Read key badge text from child 16 if present
                var kids17 = Children(el);
                if (kids17.Count > 16)
                {
                    var badgeTexts = new List<string>();
                    var bq = new Queue<(nint E, int D)>();
                    bq.Enqueue((kids17[16], 0));
                    while (bq.Count > 0 && badgeTexts.Count < 4)
                    {
                        var (ce, cd) = bq.Dequeue();
                        if (!IsVis(ce)) continue;
                        var t = ReadStdW(ce + Poe2.UiElementTextAndRect.TextStdWString);
                        if (!string.IsNullOrEmpty(t)) badgeTexts.Add(t);
                        if (cd < 4) foreach (var ck in Children(ce)) bq.Enqueue((ck, cd + 1));
                    }
                    if (badgeTexts.Count > 0) findings.Add($"badge=\"{string.Join("/", badgeTexts)}\"");
                }
                for (int off = 0x180; off + 8 <= got; off += 8)
                {
                    var pv = (nint)BitConverter.ToInt64(buf, off);
                    if (pv < 0x10000 || pv > 0x7FFFFFFFFFFF) continue;
                    // Check if pv is a Tooltip UiElement (self-ptr at +0x08 == pv)
                    if (reader.TryReadStruct<nint>(pv + Poe2.UiElement.Self, out var selfP) && selfP == pv && pv != el)
                    {
                        var tTexts = new List<string>();
                        var tq = new Queue<(nint E, int D)>();
                        var tseen = new HashSet<nint> { pv };
                        tq.Enqueue((pv, 0));
                        while (tq.Count > 0 && tseen.Count < 160 && tTexts.Count < 6)
                        {
                            var (te, td) = tq.Dequeue();
                            var tx = ReadStdW(te + Poe2.UiElementTextAndRect.TextStdWString).Replace("\n", "\\n");
                            if (!string.IsNullOrEmpty(tx) && tx != "Noto Sans CJK TC") tTexts.Add(tx);
                            if (td < 6) foreach (var tk in Children(te)) if (tseen.Add(tk)) tq.Enqueue((tk, td + 1));
                        }
                        if (tTexts.Count > 0)
                            findings.Add($"Ui@+0x{off:X3}[{string.Join(" | ", tTexts.Take(3))}]");
                        continue;
                    }
                    // Check if pv points directly to a UTF-16 string or a struct with UTF-16 string ptr at +0x00/+0x08/+0x10/+0x18/+0x20
                    var directW = ReadStdW(el + off);
                    if (directW.Length >= 3 && !directW.Contains("Noto Sans", StringComparison.Ordinal))
                        findings.Add($"WStr@+0x{off:X3}=\"{directW}\"");
                    else
                    {
                        var rawW = reader.ReadStringUtf16(pv, 48);
                        if (rawW.Length >= 4 && rawW.All(ch => ch >= 0x20 && ch < 0xFFFE))
                            findings.Add($"PtrW@+0x{off:X3}=\"{rawW}\"");
                        else
                        {
                            // Dereference 1 level for Skill / GrantedEffectsPerLevel / Icon DDS path!
                            for (int sub = 0; sub <= 0x40; sub += 8)
                            {
                                if (!reader.TryReadStruct<nint>(pv + sub, out var sp) || sp < 0x10000 || sp > 0x7FFFFFFFFFFF) continue;
                                var sw = reader.ReadStringUtf16(sp, 48);
                                if (sw.Length >= 4 && sw.All(ch => ch >= 0x20 && ch < 0xFFFE)
                                    && (sw.Contains("Art/", StringComparison.OrdinalIgnoreCase) || sw.Contains("Skill", StringComparison.OrdinalIgnoreCase) || sw.Any(c => c > 0x4E00)))
                                {
                                    findings.Add($"Deref@+0x{off:X3}+0x{sub:X2}=\"{sw}\"");
                                    break;
                                }
                            }
                        }
                    }
                }
                // Also dump u16/u32 non-zero scalar values at +0x380..+0x4B0
                var scalars = new List<string>();
                for (int off = 0x380; off + 4 <= Math.Min(got, 0x4D0); off += 4)
                {
                    var v = BitConverter.ToUInt32(buf, off);
                    if (v is > 0 and < 65536) scalars.Add($"+0x{off:X3}={v}");
                }
                Console.WriteLine($"  {tag}: {string.Join("; ", findings.Take(10))} | u32=[{string.Join(",", scalars.Take(12))}]");
            }

            Console.WriteLine("\n=== SkillBar & SkillsList Internal Struct Inspection ===");
            var sb = Children(hr).FirstOrDefault(c => string.Equals(ReadStdW(c + Poe2.UiElement.ElementName), "skills_bar", StringComparison.OrdinalIgnoreCase));
            if (sb != 0)
            {
                var sbKids = Children(sb);
                string[] slotNames = ["LMB", "MMB", "RMB", "Q", "W", "E", "R", "T"];
                for (int si = 0; si < Math.Min(8, sbKids.Count); si++)
                    InspectSkillSlotElement($"Bar[{slotNames[si]}]", sbKids[si]);
            }
            if (sl != 0)
            {
                var sl0 = Children(sl).ElementAtOrDefault(0);
                var secs = sl0 != 0 ? Children(sl0) : [];
                for (int sIdx = 0; sIdx < secs.Count; sIdx++)
                {
                    var secTitle = ReadStdW(Children(secs[sIdx]).ElementAtOrDefault(0) + Poe2.UiElementTextAndRect.TextStdWString);
                    var grid = Children(secs[sIdx]).ElementAtOrDefault(1);
                    var tiles = grid != 0 ? Children(grid) : [];
                    for (int ti = 0; ti < tiles.Count; ti++)
                        InspectSkillSlotElement($"List[{secTitle}][{ti}]", tiles[ti]);
                }
            }
        }
    }

    // 2.5) Dump any visible tooltip text across UiRoot[105..135] (to see skill hover tooltip!)
    Console.WriteLine("\n=== Visible Tooltips / Popups in UiRoot[105..end] ===");
    for (long ti = 105; ti < count; ti++)
    {
        if (!reader.TryReadStruct<nint>(first + (nint)(ti * 8), out var tel) || tel == 0 || !IsVis(tel)) continue;
        var tq = new Queue<(nint El, string P, int D)>();
        var tseen = new HashSet<nint> { tel };
        tq.Enqueue((tel, $"UiRoot[{ti}]", 0));
        int tHits = 0;
        while (tq.Count > 0 && tseen.Count < 400 && tHits < 12)
        {
            var (el, p, d) = tq.Dequeue();
            if (d > 0 && !IsVis(el)) continue;
            var tx = ReadStdW(el + Poe2.UiElementTextAndRect.TextStdWString).Replace("\n", "\\n");
            if (!string.IsNullOrEmpty(tx))
            {
                Console.WriteLine($"  [{p}] name=\"{ReadStdW(el + Poe2.UiElement.ElementName)}\" text=\"{tx}\"");
                tHits++;
            }
            if (d < 8)
            {
                var ks = Children(el);
                for (int k = 0; k < ks.Count; k++)
                    if (tseen.Add(ks[k])) tq.Enqueue((ks[k], $"{p}.{k}", d + 1));
            }
        }
    }

    // 3) Check any newly visible UiRoot panels (tooltips, popups, gemcut)
    Console.WriteLine("\n=== Visible UiRoot Panels (non-standard) ===");
    for (long i = 0; i < count && i < 160; i++)
    {
        if (!reader.TryReadStruct<nint>(first + (nint)(i * 8), out var el) || el == 0 || !IsVis(el)) continue;
        if (i is <= 20 or 56 or 103 or 104 or 105 or 108 or 109 or 132 or 135) continue;
        var (px, py, w, h) = Rect(el);
        Console.WriteLine($"  UiRoot[{i}] vis=True kids={Children(el).Count} abs=({px:F0},{py:F0}) sz=({w:F0},{h:F0}) name=\"{ReadStdW(el + Poe2.UiElement.ElementName)}\"");
    }

    // 4) Check UiRoot[57] / [58] / [59] Engrave button or action buttons (search for texts like 銘刻 / 切割 / Engrave)
    foreach (var gi in new[] { 57, 58, 59 })
    {
        if (gi >= count || !reader.TryReadStruct<nint>(first + gi * 8, out var gel) || gel == 0) continue;
        Console.WriteLine($"\n=== GemCut UiRoot[{gi}] text nodes (vis={IsVis(gel)}) ===");
        var gq = new Queue<(nint El, string P, float Ax, float Ay, int D)>();
        var gseen = new HashSet<nint> { gel };
        gq.Enqueue((gel, $"UiRoot[{gi}]", 0, 0, 0));
        int hits = 0;
        while (gq.Count > 0 && gseen.Count < 4000 && hits < 45)
        {
            var (el, p, ax, ay, d) = gq.Dequeue();
            var (px, py, w, h) = Rect(el);
            var cax = d == 0 ? px : ax + px;
            var cay = d == 0 ? py : ay + py;
            var nm = ReadStdW(el + Poe2.UiElement.ElementName);
            var tx = ReadStdW(el + Poe2.UiElementTextAndRect.TextStdWString).Replace("\n", "\\n");
            if (!string.IsNullOrEmpty(tx) && tx.Length <= 40 && !tx.StartsWith("I") && !tx.StartsWith("V") && !tx.StartsWith("X"))
            {
                Console.WriteLine($"  [{p}] vis={IsVis(el)} abs=({cax:F0},{cay:F0}) sz=({w:F0},{h:F0}) name=\"{nm}\" text=\"{tx}\"");
                hits++;
            }
            if (d < 8)
            {
                var ks = Children(el);
                for (int i = 0; i < ks.Count; i++)
                    if (gseen.Add(ks[i])) gq.Enqueue((ks[i], $"{p}.{i}", cax, cay, d + 1));
            }
        }
    }

    return 0;
}

static int RunProbePassives(ProcessHandle process, MemoryReader reader)
{
    Console.WriteLine("--- Probe Passive Tree UI, HUD Available Points & Canvas Viewport (read-only) ---");
    var (slot, igs, ai, lp) = ResolveChain(process, reader);
    if (slot == 0 || igs == 0)
    {
        Console.WriteLine("Not in-game (ResolveChain failed).");
        return 1;
    }

    var live = new Poe2Live(reader, slot);
    var curUi = live.ReadProgressionUi(igs);
    var curVp = curUi.PassiveViewport ?? Poe2Live.PassiveTreeViewportInfo.Empty;
    Console.WriteLine($"[LIVE-VERIFY] ReadProgressionUi: HasIndicator={curUi.HasUnspentPassiveIndicator} TreeOpen={curUi.IsPassiveTreeOpen} Unspent={curUi.UnspentPassivePoints} Unconfirmed={curUi.UnconfirmedPassiveChanges} ApplyBtn={curUi.PassiveApplyButton.HasValue} HudBtn={curUi.PassiveHudButton.HasValue} ViewportAvail={curVp.Available} Pan=({curVp.CanvasPosX:F1},{curVp.CanvasPosY:F1}) Zoom={curVp.CanvasScale:F4} Tip=\"{curVp.HoveredTooltipTitle}\"");

    if (!reader.TryReadStruct<nint>(igs + Poe2.InGameState.UiRoot, out var uiRoot) || uiRoot == 0)
        return 1;
    if (!reader.TryReadStruct<nint>(uiRoot + Poe2.UiElement.Children, out var first)
        || !reader.TryReadStruct<nint>(uiRoot + Poe2.UiElement.Children + 8, out var last)
        || first == 0 || last <= first)
        return 1;

    var count = (long)(last - first) / 8;
    Console.WriteLine($"UiRoot=0x{uiRoot:X16} children={count}");

    string ReadStdW(nint addr)
    {
        if (addr == 0) return "";
        if (!reader.TryReadStruct<long>(addr + 0x10, out var len) || len <= 0 || len > 256) return "";
        if (!reader.TryReadStruct<long>(addr + 0x18, out var cap) || cap < len || cap > 2048) return "";
        nint strPtr = cap >= 8 ? (reader.TryReadStruct<nint>(addr, out var p) ? p : 0) : addr;
        if (strPtr == 0) return "";
        var s = reader.ReadStringUtf16(strPtr, (int)len);
        return s.Length > (int)len ? s[..(int)len] : s;
    }

    bool IsVis(nint el) => reader.TryReadStruct<uint>(el + Poe2.UiElement.Flags, out var fl) && (fl & (1u << Poe2.UiElement.FlagVisibleBit)) != 0;

    List<nint> Children(nint el)
    {
        var list = new List<nint>();
        if (!reader.TryReadStruct<nint>(el + Poe2.UiElement.Children, out var cf)
            || !reader.TryReadStruct<nint>(el + Poe2.UiElement.Children + 8, out var cl)
            || cf == 0 || cl <= cf) return list;
        var n = (long)(cl - cf) / 8;
        if (n <= 0 || n > 256) return list;
        for (long i = 0; i < n; i++)
            if (reader.TryReadStruct<nint>(cf + (nint)(i * 8), out var c) && c != 0)
                list.Add(c);
        return list;
    }

    void DumpSubtree(nint root, int maxDepth, int maxNodes, string label)
    {
        Console.WriteLine($"\n=== {label} (0x{root:X16}, vis={IsVis(root)}) ===");
        var q = new Queue<(nint El, int D, string Path, bool AncVis)>();
        var seen = new HashSet<nint> { root };
        q.Enqueue((root, 0, "0", IsVis(root)));
        int printed = 0;
        while (q.Count > 0 && printed < maxNodes)
        {
            var (el, d, path, ancVis) = q.Dequeue();
            var vis = IsVis(el);
            var effVis = ancVis && vis;
            var name = ReadStdW(el + Poe2.UiElement.ElementName);
            var text = ReadStdW(el + Poe2.UiElementTextAndRect.TextStdWString);
            reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.PosX, out var px);
            reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.PosY, out var py);
            reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.Width, out var w);
            reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.Height, out var h);
            var kids = Children(el);
            if (!string.IsNullOrEmpty(name) || !string.IsNullOrEmpty(text) || d <= 2)
            {
                Console.WriteLine($"  [{path}] d={d} vis={vis}(eff={effVis}) kids={kids.Count} pos=({px:F1},{py:F1}) size=({w:F1},{h:F1}) name=\"{name}\" text=\"{text}\" @0x{el:X}");
                printed++;
            }
            if (d < maxDepth)
            {
                for (int i = 0; i < kids.Count; i++)
                    if (seen.Add(kids[i]))
                        q.Enqueue((kids[i], d + 1, $"{path}.{i}", effVis));
            }
        }
    }

    // 1) HUD UiRoot[103] -> find available_points_button & passiveButton
    if (count > 103 && reader.TryReadStruct<nint>(first + 103 * 8, out var hud) && hud != 0)
    {
        Console.WriteLine($"\n=== HUD UiRoot[103] (0x{hud:X16}, vis={IsVis(hud)}) ===");
        var q = new Queue<(nint El, int D, bool AncVis)>();
        var seen = new HashSet<nint> { hud };
        q.Enqueue((hud, 0, IsVis(hud)));
        while (q.Count > 0 && seen.Count < 1200)
        {
            var (el, d, ancVis) = q.Dequeue();
            var vis = IsVis(el);
            var effVis = ancVis && vis;
            var name = ReadStdW(el + Poe2.UiElement.ElementName);
            if (name.Contains("points", StringComparison.OrdinalIgnoreCase)
                || name.Contains("passive", StringComparison.OrdinalIgnoreCase))
            {
                DumpSubtree(el, maxDepth: 3, maxNodes: 30, $"HUD match \"{name}\" (d={d}, effVis={effVis})");
            }
            if (d < 6)
            {
                foreach (var k in Children(el))
                    if (seen.Add(k)) q.Enqueue((k, d + 1, effVis));
            }
        }
    }

    // 2) Passive Tree UiRoot[25] full layout + float scan for camera Pan/Zoom
    if (count > 25 && reader.TryReadStruct<nint>(first + 25 * 8, out var tree) && tree != 0)
    {
        DumpSubtree(tree, maxDepth: 5, maxNodes: 140, "PassiveTree UiRoot[25]");

        Console.WriteLine("\n=== PassiveTree UiRoot[25] & direct children float scan (0x000..0x600) ===");
        var scanTargets = new List<(string Label, nint Addr)> { ("UiRoot[25]", tree) };
        var topKids = Children(tree);
        for (int i = 0; i < Math.Min(topKids.Count, 16); i++)
        {
            var nm = ReadStdW(topKids[i] + Poe2.UiElement.ElementName);
            scanTargets.Add(($"UiRoot[25].{i}({nm})", topKids[i]));
        }

        var buf = new byte[0x900];
        foreach (var (lbl, addr) in scanTargets)
        {
            var got = reader.TryReadBytes(addr, buf);
            if (got < 0x100) continue;
            var interesting = new List<string>();
            for (int off = 0x0C0; off + 4 <= got; off += 4)
            {
                var f = BitConverter.ToSingle(buf, off);
                if (!float.IsFinite(f) || f == 0f) continue;
                var af = MathF.Abs(f);
                if ((af >= 0.05f && af <= 5.0f && MathF.Abs(af - 1f) > 1e-4f) || (af >= 10f && af <= 60000f))
                    interesting.Add($"+0x{off:X3}={f:F3}");
            }
            if (interesting.Count > 0)
                Console.WriteLine($"  {lbl}: {string.Join(" ", interesting.Take(48))}");
        }

        // 2b) Scan ServerData & UiRoot[25].2 for allocated passive SkillIds (ushort OR uint32 vectors) and canvas structs
        var treeDataForScan = new POE2Radar.Core.PassiveTree.PassiveTreeRepository(loadEmbedded: true).GetTree();
        var validSkillIds = new HashSet<ushort>();
        foreach (var n in treeDataForScan.Nodes.Values)
            if (n.SkillId is > 0 and <= ushort.MaxValue)
                validSkillIds.Add((ushort)n.SkillId);

        void ScanRegionForPassiveVectors(string regionName, nint baseAddr, int sizeBytes)
        {
            Console.WriteLine($"\n=== {regionName} (0x{baseAddr:X16}) Passive Vector Scan [0x0..0x{sizeBytes:X}) ===");
            var rBuf = new byte[sizeBytes];
            var rRead = reader.TryReadBytes(baseAddr, rBuf);
            int hits = 0;
            for (int off = 0; off + 24 <= rRead && hits < 25; off += 8)
            {
                var p0 = BitConverter.ToInt64(rBuf, off);
                var p1 = BitConverter.ToInt64(rBuf, off + 8);
                var p2 = BitConverter.ToInt64(rBuf, off + 16);
                if (p0 < 0x10000 || p0 > 0x7FFFFFFFFFFF) continue;
                if (p1 <= p0 || p1 > 0x7FFFFFFFFFFF) continue;
                var byteLen = p1 - p0;
                if (byteLen < 2 || byteLen > 1200) continue;
                if (p2 < p1 || (p2 - p0) > 8192) continue;
                var elemBuf = new byte[byteLen];
                if (reader.TryReadBytes((nint)p0, elemBuf) != byteLen) continue;

                // Try ushort[]
                if ((byteLen % 2) == 0 && byteLen <= 400)
                {
                    var cnt16 = (int)(byteLen / 2);
                    int m16 = 0; bool hasWitch = false;
                    var ids = new List<ushort>(cnt16);
                    for (int k = 0; k < cnt16; k++)
                    {
                        var id = BitConverter.ToUInt16(elemBuf, k * 2);
                        ids.Add(id);
                        if (validSkillIds.Contains(id)) m16++;
                        if (id == 54447 || id == 4739 || id == 44871) hasWitch = true;
                    }
                    if (hasWitch || (cnt16 >= 1 && cnt16 <= 80 && m16 == cnt16 && ids.Any(id => id > 1000)))
                    {
                        Console.WriteLine($"  [u16] +0x{off:X4}: cnt={cnt16} witch={hasWitch} ids=[{string.Join(",", ids.Select(id => treeDataForScan.Nodes.TryGetValue(id.ToString(), out var tn) ? $"{id}({tn.Name})" : id.ToString()))}]");
                        hits++;
                    }
                }
                // Try uint32[]
                if ((byteLen % 4) == 0 && byteLen <= 800)
                {
                    var cnt32 = (int)(byteLen / 4);
                    int m32 = 0; bool hasWitch = false;
                    var ids = new List<uint>(cnt32);
                    for (int k = 0; k < cnt32; k++)
                    {
                        var id = BitConverter.ToUInt32(elemBuf, k * 4);
                        ids.Add(id);
                        if (id <= ushort.MaxValue && validSkillIds.Contains((ushort)id)) m32++;
                        if (id == 54447 || id == 4739 || id == 44871) hasWitch = true;
                    }
                    if (hasWitch || (cnt32 >= 1 && cnt32 <= 80 && m32 == cnt32 && ids.Any(id => id > 1000)))
                    {
                        Console.WriteLine($"  [u32] +0x{off:X4}: cnt={cnt32} witch={hasWitch} ids=[{string.Join(",", ids.Select(id => treeDataForScan.Nodes.TryGetValue(id.ToString(), out var tn) ? $"{id}({tn.Name})" : id.ToString()))}]");
                        hits++;
                    }
                }
            }
            if (hits == 0) Console.WriteLine("  (no vector hit)");
        }

        if (ai != 0 && reader.TryReadStruct<nint>(ai + Poe2.AreaInstance.ServerDataPtr, out var sd) && sd != 0)
            ScanRegionForPassiveVectors("ServerData", sd, 0x20000);
        ScanRegionForPassiveVectors("UiRoot[25]", tree, 0x1000);
        if (topKids.Count > 2)
        {
            ScanRegionForPassiveVectors("UiRoot[25].2", topKids[2], 0x1000);
            // Also inspect pointers in UiRoot[25].2 [0x280..0x700) to find PassiveSkillGraph / hovered node / viewport transform!
            Console.WriteLine("\n=== UiRoot[25].2 Pointer & Vector Inventory [0x280..0x700) ===");
            var cBuf = new byte[0x700];
            var cRead = reader.TryReadBytes(topKids[2], cBuf);
            for (int off = 0x280; off + 24 <= cRead; off += 8)
            {
                var p0 = BitConverter.ToInt64(cBuf, off);
                var p1 = BitConverter.ToInt64(cBuf, off + 8);
                var p2 = BitConverter.ToInt64(cBuf, off + 16);
                if (p0 > 0x10000 && p0 < 0x7FFFFFFFFFFF && p1 > p0 && p1 < 0x7FFFFFFFFFFF && p2 >= p1 && (p1 - p0) < 10_000_000 && (p2 - p0) < 20_000_000)
                {
                    Console.WriteLine($"  Vec @ +0x{off:X3}: begin=0x{p0:X} bytes={p1 - p0} cap={p2 - p0}");
                }
            }
        }

        // 2c) Scan UiRoot top-level children for tooltip/hover/passive overlays
        Console.WriteLine("\n=== UiRoot top-level tooltip/hover/passive/visible summary ===");
        for (long i = 0; i < count; i++)
        {
            if (!reader.TryReadStruct<nint>(first + (nint)(i * 8), out var child) || child == 0) continue;
            var nm = ReadStdW(child + Poe2.UiElement.ElementName);
            var vis = IsVis(child);
            if (nm.Contains("tip", StringComparison.OrdinalIgnoreCase)
                || nm.Contains("hover", StringComparison.OrdinalIgnoreCase)
                || nm.Contains("passive", StringComparison.OrdinalIgnoreCase)
                || nm.Contains("skill", StringComparison.OrdinalIgnoreCase)
                || i == 25 || i >= count - 10)
            {
                Console.WriteLine($"  UiRoot[{i,3}] vis={vis} kids={Children(child).Count} name=\"{nm}\" @0x{child:X}");
            }
        }

        // 3) Compare UiRoot[25].2 canvas geometry against official embedded PassiveTreeData world bounds!
        try
        {
            var repo = new POE2Radar.Core.PassiveTree.PassiveTreeRepository(loadEmbedded: true);
            var treeData = repo.GetTree();
            var c = treeData.Constants;
            Console.WriteLine($"\n=== Official PassiveTreeData Bounds vs UiRoot[25].2 ===");
            Console.WriteLine($"  Tree Min=({c.MinX:F1},{c.MinY:F1}) Max=({c.MaxX:F1},{c.MaxY:F1}) Span=({c.MaxX - c.MinX:F1},{c.MaxY - c.MinY:F1}) Nodes={treeData.Nodes.Count}");
            var witch = treeData.Classes.FirstOrDefault(cl => cl.Name.Contains("Witch", StringComparison.OrdinalIgnoreCase));
            if (witch?.StartNodeId is { } sid && treeData.Nodes.TryGetValue(sid, out var sn))
            {
                Console.WriteLine($"  Witch start: id={sn.Id} skillId={sn.SkillId} world=({sn.X:F1},{sn.Y:F1}) neighbors=[{string.Join(",", sn.NeighborIds)}]");
                foreach (var nid in sn.NeighborIds)
                    if (treeData.Nodes.TryGetValue(nid, out var nn))
                        Console.WriteLine($"    neighbor id={nn.Id} skillId={nn.SkillId} name=\"{nn.Name}\" zh=\"{nn.NameZh}\" world=({nn.X:F1},{nn.Y:F1})");
            }
            foreach (var n in treeData.Nodes.Values.Where(n => n.Name.Contains("Deadly Swarm", StringComparison.OrdinalIgnoreCase) || n.NameZh.Contains("致命", StringComparison.Ordinal)).Take(4))
                Console.WriteLine($"  Sample target: id={n.Id} skillId={n.SkillId} name=\"{n.Name}\" zh=\"{n.NameZh}\" world=({n.X:F1},{n.Y:F1})");

            if (topKids.Count > 2)
            {
                var canvas = topKids[2];
                reader.TryReadStruct<float>(canvas + Poe2.UiElementTextAndRect.PosX, out var cx);
                reader.TryReadStruct<float>(canvas + Poe2.UiElementTextAndRect.PosY, out var cy);
                reader.TryReadStruct<float>(canvas + Poe2.UiElementTextAndRect.PassiveCanvasZoomOff, out var cs);
                reader.TryReadStruct<float>(canvas + Poe2.UiElementTextAndRect.Width, out var cw);
                reader.TryReadStruct<float>(canvas + Poe2.UiElementTextAndRect.Height, out var ch);
                Console.WriteLine($"  UiRoot[25].2 canvas: pos=({cx:F2},{cy:F2}) scale(+0x118)={cs:F4} size=({cw:F1},{ch:F1})");
                if (witch?.StartNodeId is { } wsid && treeData.Nodes.TryGetValue(wsid, out var wn))
                {
                    // Test affine projection formulas:
                    // Formula A: canvasPos + (world - min) * scale
                    var ax = (cx + (wn.X - c.MinX)) * cs;
                    var ay = (cy + (wn.Y - c.MinY)) * cs;
                    // Formula B: canvasPos + (world - min) directly (if pos & size are already in scaled canvas coords or vice versa)
                    var bx = cx + (wn.X - c.MinX) * cs;
                    var by = cy + (wn.Y - c.MinY) * cs;
                    // Formula C: canvasPos + (world + size/2) * scale  (origin at center of canvas!)
                    var gx = (cx + cw * 0.5 + wn.X) * cs;
                    var gy = (cy + ch * 0.5 + wn.Y) * cs;
                    Console.WriteLine($"  Projection test for WitchStart({wn.X:F1},{wn.Y:F1}) on 2560x1600 virtual canvas:");
                    Console.WriteLine($"    A (cx+(w-min))*s      = ({ax:F1}, {ay:F1})");
                    Console.WriteLine($"    B cx+(w-min)*s        = ({bx:F1}, {by:F1})");
                    Console.WriteLine($"    C (cx+cw/2+w)*s       = ({gx:F1}, {gy:F1})");
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  Tree bounds check error: {ex.Message}");
        }
    }

    return 0;
}

static class Win
{
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct RECT { public int left, top, right, bottom; }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern nint GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern bool GetClientRect(nint h, out RECT r);
}

sealed record BossDiffEntityCache(uint Id, string Metadata, nint Render, nint Positioned, nint Actor);

sealed record BossDiffHpDropRaw(long TMs, int PrevHp, int HpCur, int Drop, System.Numerics.Vector2? PlayerGrid);

sealed record BossDiffDerefFloat(string OffsetHex, float Value);
sealed record BossDiffDerefIntCoord(string OffsetHex, int X, int Y, float Dist);
sealed record BossDiffDerefFloatCoord(string OffsetHex, float X, float Y, float Dist);
sealed record BossDiffDerefSample(
    string PtrHex,
    List<BossDiffDerefFloat> FloatsIn0To30,
    List<BossDiffDerefIntCoord> NearbyIntCoords,
    List<BossDiffDerefFloatCoord> NearbyFloatCoords,
    string StringHint);

sealed record BossDiffRotationCandidate(string OffsetHex, int Offset, int ChangeCount, float MinVal, float MaxVal, float MaxStepDelta, List<float> Samples);
sealed record BossDiffIntCandidate(string OffsetHex, int Offset, int ChangeCount, bool AllSmall, bool FlipsZeroNonZero, List<int> Samples, List<string> LowHighU16Samples);
sealed record BossDiffPtrCandidate(string OffsetHex, int Offset, int ChangeCount, bool SawZero, int DistinctValidPtrCount, List<string> SamplesHex, List<BossDiffDerefSample> Derefs);

sealed class BossDiffLifecycle
{
    public uint Id { get; }
    public nint LastAddr { get; private set; }
    public string Metadata { get; }
    public bool HasRender { get; }
    public bool HasPositioned { get; }
    public bool HasActor { get; }
    public byte Reaction { get; private set; }
    public long FirstSeenMs { get; }
    public long LastSeenMs { get; private set; }
    public int LastSeenTick { get; private set; }
    public int SeenCount { get; private set; }
    public bool SpawnedAfterStart { get; }
    public bool DespawnedBeforeEnd { get; set; }
    public float MinDistToPlayer { get; private set; } = -1f;
    public System.Numerics.Vector2? LastGrid { get; private set; }
    public Vector3? LastWorld { get; private set; }
    public float MovedCells { get; private set; }

    public BossDiffLifecycle(
        uint id,
        nint addr,
        string metadata,
        bool hasRender,
        bool hasPositioned,
        bool hasActor,
        byte reaction,
        long firstSeenMs,
        int firstTick,
        bool spawnedAfterStart)
    {
        Id = id;
        LastAddr = addr;
        Metadata = metadata;
        HasRender = hasRender;
        HasPositioned = hasPositioned;
        HasActor = hasActor;
        Reaction = reaction;
        FirstSeenMs = firstSeenMs;
        LastSeenMs = firstSeenMs;
        LastSeenTick = firstTick;
        SpawnedAfterStart = spawnedAfterStart;
    }

    public void RecordObservation(
        nint addr,
        byte reaction,
        Vector3? worldPos,
        System.Numerics.Vector2? gridPos,
        float distToPlayer,
        long tMs,
        int tickIdx)
    {
        LastAddr = addr;
        Reaction = reaction;
        LastSeenMs = tMs;
        LastSeenTick = tickIdx;
        SeenCount++;

        if (distToPlayer >= 0f && (MinDistToPlayer < 0f || distToPlayer < MinDistToPlayer))
            MinDistToPlayer = distToPlayer;

        if (worldPos.HasValue)
            LastWorld = worldPos;

        if (gridPos is { } gp)
        {
            if (LastGrid is { } prev)
            {
                var step = System.Numerics.Vector2.Distance(prev, gp);
                if (float.IsFinite(step))
                    MovedCells += step;
            }
            LastGrid = gp;
        }
    }
}

sealed class BossDiffSlot4
{
    public int Offset { get; }
    public int ChangeCount { get; set; }
    public bool AllFinite { get; set; } = true;
    public bool AllInTauRange { get; set; } = true;
    public float MinF32 { get; set; }
    public float MaxF32 { get; set; }
    public float MaxStepDeltaF32 { get; set; }
    public bool AllSmallInt { get; set; } = true;
    public bool SawZero { get; set; }
    public bool SawNonZero { get; set; }
    public List<int> DistinctI32 { get; } = new(6);
    public List<float> DistinctF32 { get; } = new(6);

    public BossDiffSlot4(int offset) => Offset = offset;
}

sealed class BossDiffSlot8
{
    public int Offset { get; }
    public int ChangeCount { get; set; }
    public bool SawZero { get; set; }
    public bool SawValidPtr { get; set; }
    public List<long> DistinctI64 { get; } = new(6);
    public HashSet<long> DistinctValidPtrs { get; } = new();
    public HashSet<long> DerefedPtrs { get; } = new();
    public List<BossDiffDerefSample> Derefs { get; } = new(4);

    public BossDiffSlot8(int offset) => Offset = offset;
}

sealed class BossDiffComponentTracker
{
    private readonly byte[] _prevBuf;
    private readonly BossDiffSlot4[] _slots4;
    private readonly BossDiffSlot8[] _slots8;

    public int SampleCount { get; private set; }

    public BossDiffComponentTracker(int byteLen)
    {
        _prevBuf = new byte[byteLen];
        _slots4 = new BossDiffSlot4[byteLen / 4];
        for (var i = 0; i < _slots4.Length; i++)
            _slots4[i] = new BossDiffSlot4(i * 4);
        _slots8 = new BossDiffSlot8[byteLen / 8];
        for (var i = 0; i < _slots8.Length; i++)
            _slots8[i] = new BossDiffSlot8(i * 8);
    }

    private static bool IsHeapPtr(long v) => v > 0x10000L && v < 0x7FFFFFFFFFFFL;

    public void RecordTick(
        byte[] curBuf,
        System.Numerics.Vector2? refGrid,
        bool capturePtrDerefs,
        Func<long, System.Numerics.Vector2?, BossDiffDerefSample?>? derefFn)
    {
        if (SampleCount == 0)
        {
            for (var i = 0; i < _slots4.Length; i++)
            {
                var off = i * 4;
                var s = _slots4[i];
                var i32 = BitConverter.ToInt32(curBuf, off);
                var f32 = BitConverter.ToSingle(curBuf, off);

                s.DistinctI32.Add(i32);
                s.AllSmallInt = i32 is >= 0 and <= 100_000;
                s.SawZero = i32 == 0;
                s.SawNonZero = i32 != 0;

                if (float.IsFinite(f32))
                {
                    s.AllFinite = true;
                    s.AllInTauRange = MathF.Abs(f32) <= MathF.Tau + 0.1f;
                    s.MinF32 = f32;
                    s.MaxF32 = f32;
                    s.DistinctF32.Add(MathF.Round(f32, 4));
                }
                else
                {
                    s.AllFinite = false;
                    s.AllInTauRange = false;
                }
            }

            for (var j = 0; j < _slots8.Length; j++)
            {
                var off = j * 8;
                var s = _slots8[j];
                var i64 = BitConverter.ToInt64(curBuf, off);
                s.DistinctI64.Add(i64);
                if (i64 == 0) s.SawZero = true;
                if (IsHeapPtr(i64))
                {
                    s.SawValidPtr = true;
                    s.DistinctValidPtrs.Add(i64);
                }
            }

            Buffer.BlockCopy(curBuf, 0, _prevBuf, 0, _prevBuf.Length);
            SampleCount = 1;
            return;
        }

        for (var i = 0; i < _slots4.Length; i++)
        {
            var off = i * 4;
            var s = _slots4[i];
            var curU32 = BitConverter.ToUInt32(curBuf, off);
            var prevU32 = BitConverter.ToUInt32(_prevBuf, off);
            var curI32 = unchecked((int)curU32);
            var curF32 = BitConverter.ToSingle(curBuf, off);
            var prevF32 = BitConverter.ToSingle(_prevBuf, off);

            if (curI32 is < 0 or > 100_000) s.AllSmallInt = false;
            if (curI32 == 0) s.SawZero = true; else s.SawNonZero = true;

            if (!float.IsFinite(curF32))
            {
                s.AllFinite = false;
                s.AllInTauRange = false;
            }
            else
            {
                if (MathF.Abs(curF32) > MathF.Tau + 0.1f)
                    s.AllInTauRange = false;
                if (curF32 < s.MinF32) s.MinF32 = curF32;
                if (curF32 > s.MaxF32) s.MaxF32 = curF32;
            }

            if (curU32 != prevU32)
            {
                s.ChangeCount++;
                if (s.DistinctI32.Count < 6 && !s.DistinctI32.Contains(curI32))
                    s.DistinctI32.Add(curI32);

                if (float.IsFinite(curF32))
                {
                    var rounded = MathF.Round(curF32, 4);
                    if (s.DistinctF32.Count < 6 && !s.DistinctF32.Any(v => MathF.Abs(v - rounded) < 1e-4f))
                        s.DistinctF32.Add(rounded);
                    if (float.IsFinite(prevF32))
                    {
                        var delta = MathF.Abs(curF32 - prevF32);
                        if (delta > s.MaxStepDeltaF32)
                            s.MaxStepDeltaF32 = delta;
                    }
                }
            }
        }

        for (var j = 0; j < _slots8.Length; j++)
        {
            var off = j * 8;
            var s = _slots8[j];
            var curI64 = BitConverter.ToInt64(curBuf, off);
            var prevI64 = BitConverter.ToInt64(_prevBuf, off);

            if (curI64 == 0) s.SawZero = true;
            if (IsHeapPtr(curI64))
            {
                s.SawValidPtr = true;
                if (s.DistinctValidPtrs.Count < 16)
                    s.DistinctValidPtrs.Add(curI64);
            }

            if (curI64 != prevI64)
            {
                s.ChangeCount++;
                if (s.DistinctI64.Count < 6 && !s.DistinctI64.Contains(curI64))
                    s.DistinctI64.Add(curI64);

                if (capturePtrDerefs && derefFn is not null && s.Derefs.Count < 4)
                {
                    if (IsHeapPtr(curI64) && s.DerefedPtrs.Add(curI64))
                    {
                        var sample = derefFn(curI64, refGrid);
                        if (sample is not null)
                            s.Derefs.Add(sample);
                    }
                    if (s.Derefs.Count < 4 && IsHeapPtr(prevI64) && s.DerefedPtrs.Add(prevI64))
                    {
                        var sample = derefFn(prevI64, refGrid);
                        if (sample is not null)
                            s.Derefs.Add(sample);
                    }
                }
            }
        }

        Buffer.BlockCopy(curBuf, 0, _prevBuf, 0, _prevBuf.Length);
        SampleCount++;
    }

    public List<BossDiffRotationCandidate> GetRotationCandidates()
    {
        var list = new List<BossDiffRotationCandidate>();
        foreach (var s in _slots4)
        {
            if (!s.AllFinite || !s.AllInTauRange || s.ChangeCount < 2) continue;
            var span = s.MaxF32 - s.MinF32;
            if (s.MaxStepDeltaF32 <= 0.01f && span <= 0.01f) continue;
            list.Add(new BossDiffRotationCandidate(
                $"+0x{s.Offset:X3}",
                s.Offset,
                s.ChangeCount,
                MathF.Round(s.MinF32, 4),
                MathF.Round(s.MaxF32, 4),
                MathF.Round(s.MaxStepDeltaF32, 4),
                s.DistinctF32));
        }
        return list.OrderByDescending(c => c.ChangeCount).ThenBy(c => c.Offset).ToList();
    }

    public List<BossDiffIntCandidate> GetActorIntCandidates()
    {
        var list = new List<BossDiffIntCandidate>();
        foreach (var s in _slots4)
        {
            var flipsZero = s.SawZero && s.SawNonZero;
            if (s.ChangeCount < 2 || (!s.AllSmallInt && !flipsZero)) continue;
            var u16s = s.DistinctI32
                .Select(v => $"({(ushort)(v & 0xFFFF)},{(ushort)((uint)v >> 16)})")
                .ToList();
            list.Add(new BossDiffIntCandidate(
                $"+0x{s.Offset:X3}",
                s.Offset,
                s.ChangeCount,
                s.AllSmallInt,
                flipsZero,
                s.DistinctI32,
                u16s));
        }
        return list.OrderByDescending(c => c.ChangeCount).ThenBy(c => c.Offset).ToList();
    }

    public List<BossDiffPtrCandidate> GetActorPtrCandidates()
    {
        var list = new List<BossDiffPtrCandidate>();
        foreach (var s in _slots8)
        {
            if (s.ChangeCount < 1 || !s.SawValidPtr) continue;
            if (!s.SawZero && s.DistinctValidPtrs.Count < 2) continue;
            list.Add(new BossDiffPtrCandidate(
                $"+0x{s.Offset:X3}",
                s.Offset,
                s.ChangeCount,
                s.SawZero,
                s.DistinctValidPtrs.Count,
                s.DistinctI64.Select(v => $"0x{v:X16}").ToList(),
                s.Derefs));
        }
        return list.OrderByDescending(c => c.ChangeCount).ThenBy(c => c.Offset).ToList();
    }
}

sealed class BossDiffMemoryTarget
{
    public string Role { get; }
    public uint Id { get; set; }
    public nint EntityAddr { get; }
    public string Metadata { get; }
    public nint ActorAddr { get; }
    public nint PositionedAddr { get; }
    public System.Numerics.Vector2? LastGrid { get; set; }
    public BossDiffComponentTracker ActorDiff { get; }
    public BossDiffComponentTracker PositionedDiff { get; }

    public BossDiffMemoryTarget(
        string role,
        uint id,
        nint entityAddr,
        string metadata,
        nint actorAddr,
        nint positionedAddr,
        int actorBytes,
        int positionedBytes)
    {
        Role = role;
        Id = id;
        EntityAddr = entityAddr;
        Metadata = metadata;
        ActorAddr = actorAddr;
        PositionedAddr = positionedAddr;
        ActorDiff = new BossDiffComponentTracker(actorBytes);
        PositionedDiff = new BossDiffComponentTracker(positionedBytes);
    }

    public object BuildReport() => new
    {
        role = Role,
        id = Id,
        entityAddrHex = $"0x{EntityAddr:X16}",
        metadata = Metadata,
        actorAddrHex = $"0x{ActorAddr:X16}",
        positionedAddrHex = $"0x{PositionedAddr:X16}",
        actorSamples = ActorDiff.SampleCount,
        positionedSamples = PositionedDiff.SampleCount,
        positionedRotationCandidates = PositionedDiff.GetRotationCandidates(),
        actorIntCandidates = ActorDiff.GetActorIntCandidates(),
        actorPtrCandidates = ActorDiff.GetActorPtrCandidates()
    };
}
