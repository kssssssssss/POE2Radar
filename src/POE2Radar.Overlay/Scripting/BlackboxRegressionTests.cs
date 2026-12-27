using NumVec2 = System.Numerics.Vector2;
using POE2Radar.Core.Combat;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Core.Time;
using POE2Radar.Overlay.Postmortem;

namespace POE2Radar.Overlay.Scripting;

internal static class BlackboxRegressionTests
{
    public static void RunAll()
    {
        TestCompletedRitualAltarExcluded();
        TestTownVendorUiSuppressesFalseStall();
        TestVoodooKingP3Hazards();
        TestJsHostApiStaticValidation();
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static ScriptGameSnapshot MakeSnapshot(
        string areaCode,
        NumVec2 playerGrid,
        IReadOnlyList<Poe2Live.EntityDot> entities,
        Poe2Live.InventoryUiInfo? inventoryUi = null,
        Poe2Live.NpcDialogInfo? npcDialog = null,
        Poe2Live.ProgressionUiInfo? progressionUi = null)
    {
        return new ScriptGameSnapshot(
            InGame: true,
            IsFocused: true,
            AreaCode: areaCode,
            AreaLevel: 12,
            AreaHash: 0x12345678u,
            MapVisible: false,
            PlayerGrid: playerGrid,
            PlayerWorld: default,
            PlayerName: "TestWitch",
            PlayerLevel: 13,
            Vitals: new Poe2Live.Vitals(186, 186, 100, 100, 40, 40),
            Entities: entities,
            Landmarks: Array.Empty<Poe2Live.Landmark>(),
            Terrain: null,
            ExploredCount: 100,
            IsCellExplored: (_, _) => true,
            CameraMatrix: null,
            WindowX: 0,
            WindowY: 0,
            WindowWidth: 1920,
            WindowHeight: 1080,
            NpcDialog: npcDialog,
            Quests: Array.Empty<Poe2Live.QuestEntry>(),
            ProgressionUi: progressionUi,
            InventoryUi: inventoryUi);
    }

    private static void TestCompletedRitualAltarExcluded()
    {
        var playerPos = new NumVec2(520f, 1200f);
        var completedAltar = new Poe2Live.EntityDot(
            Id: 37,
            Address: 0x37,
            Grid: new NumVec2(532f, 1206f),
            World: default,
            Category: Poe2Live.EntityCategory.Object,
            Metadata: "Metadata/Terrain/Gallows/Act1/1_12/Objects/CanopyRitualAltar",
            HpCur: 0,
            HpMax: 0,
            Poi: true,
            Reaction: 0,
            Rarity: Poe2Live.Rarity.NonMonster,
            Opened: false,
            IsBoss: false,
            IsTargetable: true,
            IsLocked: false,
            IsLarge: false,
            Scale: 1f,
            BaseSpeed: -1,
            League: Poe2Live.LeagueMechanic.Ritual,
            IconComplete: true);

        var snapCompletedOnly = MakeSnapshot("G1_12", playerPos, [completedAltar]);
        var pickedCompleted = MissionApi.FindNearbyQuestInteractable(snapCompletedOnly, new HashSet<uint>(), 48.0);
        Assert(pickedCompleted is null,
            $"Completed Ritual altar (IconComplete=true) must not be selected for interaction, got {pickedCompleted?.Metadata}");

        var activeAltar = completedAltar with { Id = 42, Address = 0x42, Grid = new NumVec2(540f, 1210f), IconComplete = false };
        var unseenDecorWithoutTargetable = new Poe2Live.EntityDot(
            Id: 292,
            Address: 0x292,
            Grid: new NumVec2(525f, 1202f),
            World: default,
            Category: Poe2Live.EntityCategory.Object,
            Metadata: "Metadata/Terrain/Act2/Objects/RitualTotemPillar",
            HpCur: 0,
            HpMax: 0,
            Poi: false,
            Reaction: 0,
            Rarity: Poe2Live.Rarity.NonMonster,
            Opened: false,
            IsBoss: false,
            IsTargetable: true,
            HasTargetableComponent: false);
        var ritualRune = unseenDecorWithoutTargetable with
        {
            Id = 293,
            Address = 0x293,
            Metadata = "Metadata/Terrain/Leagues/Ritual/RitualRuneObject",
        };

        var snapDecorOnly = MakeSnapshot("G1_12", playerPos, [unseenDecorWithoutTargetable, ritualRune]);
        var pickedDecor = MissionApi.FindNearbyQuestInteractable(snapDecorOnly, new HashSet<uint>(), 48.0);
        Assert(pickedDecor is null,
            $"Terrain objects without Targetable component must never be picked even if not blacklisted, got {pickedDecor?.Metadata}");
        Assert(!WorldModel.TryClassifyGroundHazard(ritualRune, out _, out _),
            "RitualRuneObject without Targetable component must not become a fake Rune ground hazard");

        var snapBoth = MakeSnapshot("G1_12", playerPos, [completedAltar, unseenDecorWithoutTargetable, activeAltar]);
        var pickedActive = MissionApi.FindNearbyQuestInteractable(snapBoth, new HashSet<uint>(), 48.0);
        Assert(pickedActive is { Id: 42 },
            $"Active Ritual altar (IconComplete=false, HasTargetableComponent=true) must be selected, got id={pickedActive?.Id}");
    }

    private static void TestTownVendorUiSuppressesFalseStall()
    {
        var clock = new VirtualClock(new DateTime(2026, 12, 27, 6, 34, 0, DateTimeKind.Utc));
        var tmpDir = Path.Combine(Path.GetTempPath(), "poe2radar_bb_watchdog_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmpDir);
        try
        {
            var runningStatus = new ScriptStatus(
                Running: true,
                ScriptName: "00_act1_mission.js",
                Step: "[Mission] 背包已满：回城出售多余装备",
                DryRun: true,
                DebugMode: false,
                Paused: false,
                CurrentLine: 12,
                ErrorLine: 0,
                ElapsedSec: 10.0,
                LastError: null,
                Breakpoints: Array.Empty<int>(),
                Variables: Array.Empty<DebugVariable>(),
                CallStack: Array.Empty<DebugFrame>(),
                Logs: Array.Empty<ScriptLogEntry>());

            var recorder = new FlightRecorderService(
                tmpDir,
                clock,
                getScriptStatus: () => runningStatus);

            var townPos = new NumVec2(282f, 252f);
            var vendorOpenUi = new Poe2Live.InventoryUiInfo(
                IsInventoryOpen: true,
                IsVendorWindowOpen: true,
                Gold: 1218,
                GridAbsX: 1200,
                GridAbsY: 600,
                GridWidth: 500,
                GridHeight: 250,
                Items: Array.Empty<Poe2Live.InventorySlotItem>(),
                OccupiedCells: 9);

            for (int sec = 0; sec <= 16; sec++)
            {
                var snap = MakeSnapshot("G1_town", townPos, Array.Empty<Poe2Live.EntityDot>(), inventoryUi: vendorOpenUi);
                var dumped = recorder.ObserveTick(snap);
                Assert(dumped is null,
                    $"Town vendor browsing at t={sec}s must not fire false ProgressStall, got {dumped?.TriggerKind}: {dumped?.TriggerSummary}");
                clock.Advance(TimeSpan.FromSeconds(1));
            }

            var fieldRecorder = new FlightRecorderService(
                tmpDir,
                clock,
                getScriptStatus: () => runningStatus with { Step = "[Mission] 前往坐标 (506,1196)" });
            IncidentBundle? fieldStall = null;
            for (int sec = 0; sec <= 10; sec++)
            {
                var snap = MakeSnapshot("G1_12", new NumVec2(510f, 1190f), Array.Empty<Poe2Live.EntityDot>());
                fieldStall ??= fieldRecorder.ObserveTick(snap);
                clock.Advance(TimeSpan.FromSeconds(1));
            }
            Assert(fieldStall is { TriggerKind: IncidentTriggerKind.ProgressStall },
                $"Real field stall in G1_12 must still fire ProgressStall, got {fieldStall?.TriggerKind}");
        }
        finally
        {
            try { Directory.Delete(tmpDir, recursive: true); } catch { }
        }
    }

    private static void TestVoodooKingP3Hazards()
    {
        var playerPos = new NumVec2(562.6f, 1247.3f);
        var voodooKing = new Poe2Live.EntityDot(
            Id: 2077,
            Address: 0x2077,
            Grid: new NumVec2(589.6f, 1213.0f),
            World: default,
            Category: Poe2Live.EntityCategory.Monster,
            Metadata: "Metadata/Monsters/VoodooKing/VoodooKingBoss3@11",
            HpCur: 1879,
            HpMax: 3567,
            Poi: false,
            Reaction: 0,
            Rarity: Poe2Live.Rarity.Unique,
            Opened: false,
            IsBoss: false,
            IsTargetable: true);

        var proj = new Poe2Live.EntityDot(
            Id: 2912325586u,
            Address: 0x2912,
            Grid: new NumVec2(576.0f, 1230.0f),
            World: default,
            Category: Poe2Live.EntityCategory.Other,
            Metadata: "Metadata/Projectiles/VoodooKing3SpellProj",
            HpCur: 0,
            HpMax: 0,
            Poi: false,
            Reaction: 0,
            Rarity: Poe2Live.Rarity.NonMonster,
            Opened: false,
            IsBoss: false,
            IsTargetable: false);

        var classified = WorldModel.TryClassifyGroundHazard(proj, out var projRadius, out var projWeight);
        Assert(classified && projRadius >= 4.5f && projWeight >= 3.5f,
            $"VoodooKing3SpellProj must classify as Boss/heavy projectile (r>=4.5, w>=3.5), got classified={classified} r={projRadius:F1} w={projWeight:F1}");

        var projBase = new GroundHazard(proj.Id, proj.Metadata, "VoodooKing3SpellProj", proj.Grid, projRadius, projWeight, NumVec2.Distance(playerPos, proj.Grid));
        var poolPos = new NumVec2(567.5f, 1243.5f);
        var srvA = new Poe2Live.EntityDot(
            Id: 1929,
            Address: 0x1929,
            Grid: poolPos,
            World: default,
            Category: Poe2Live.EntityCategory.Other,
            Metadata: "Metadata/Effects/ServerEffect",
            HpCur: 0,
            HpMax: 0,
            Poi: false,
            Reaction: 0,
            Rarity: Poe2Live.Rarity.NonMonster,
            Opened: false);
        var srvB = srvA with { Id = 1931, Address = 0x1931 };

        var tracker = new TargetVelocityTracker();
        for (long t = 0; t <= 14500; t += 500)
        {
            tracker.ObserveOne(t, srvA.Id, srvA.Grid);
            tracker.ObserveOne(t, srvB.Id, srvB.Grid);
        }

        var srvBaseA = new GroundHazard(srvA.Id, srvA.Metadata, "ServerEffect", srvA.Grid, 6.0f, 1.6f, NumVec2.Distance(playerPos, srvA.Grid));
        var srvBaseB = new GroundHazard(srvB.Id, srvB.Metadata, "ServerEffect", srvB.Grid, 6.0f, 1.6f, NumVec2.Distance(playerPos, srvB.Grid));
        var synthesized = WorldModel.SynthesizeActionAndVelocityHazards(
            [projBase, srvBaseA, srvBaseB],
            [voodooKing, proj, srvA, srvB],
            playerPos,
            tracker,
            120f);

        var projOut = synthesized.First(h => h.EntityId == proj.Id);
        Assert(projOut.Shape == HazardShapeKind.Line,
            $"Frame-1 VoodooKing3SpellProj must project a Line corridor toward player, got shape={projOut.Shape}");

        var poolOut = synthesized.First(h => h.EntityId == srvA.Id);
        Assert(poolOut.Radius >= 6.5f && WorldModel.IsPointInsideHazard(playerPos, poolOut, 0f),
            $"Stacked persistent blood-pool ServerEffects (#1929+#1931 at d=6.2) must retain >=6.5f keepout, got r={poolOut.Radius:F1}");
    }

    private static void TestJsHostApiStaticValidation()
    {
        var unknownMethod = ScriptEngine.ValidateSyntax("mission.nonExistentBossCall('King');");
        Assert(!unknownMethod.Ok && unknownMethod.Line == 1,
            $"ValidateSyntax must reject unknown host method mission.nonExistentBossCall, got Ok={unknownMethod.Ok} Error={unknownMethod.Error}");

        var wrongArity = ScriptEngine.ValidateSyntax("var x = player.hpPct(1, 2, 3);");
        Assert(!wrongArity.Ok && wrongArity.Line == 1,
            $"ValidateSyntax must reject wrong arity player.hpPct(1, 2, 3), got Ok={wrongArity.Ok} Error={wrongArity.Error}");

        var validCall = ScriptEngine.ValidateSyntax("var hp = player.hpPct(); mission.killBoss('King', { timeoutMs: 60000 });");
        Assert(validCall.Ok,
            $"ValidateSyntax must accept valid host calls, got Error={validCall.Error}");
    }
}
