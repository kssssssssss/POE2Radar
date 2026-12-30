using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Vector2 = System.Numerics.Vector2;
using POE2Radar.Core;
using POE2Radar.Core.Agent;
using POE2Radar.Core.BuildEngine;
using POE2Radar.Core.Combat;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Core.Modes;
using POE2Radar.Core.Time;
using POE2Radar.Overlay.Automation;
using POE2Radar.Overlay.Combat;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Modules;
using POE2Radar.Overlay.Postmortem;
using POE2Radar.Overlay.Runtime;
using POE2Radar.Overlay.Simulation;
using POE2Radar.Overlay.Web;

namespace POE2Radar.Overlay.Scripting;

internal static class ReactiveFrameworkTests
{
    public static void RunAll()
    {
        TestPerceptionAclAndLayeredCostmap();
        TestContextSteeringCornerEscapeAndInertia();
        TestUtilityDecisionInertiaRuntimeAndCooldown();
        TestBehaviorTreeReactiveHaltHtnAndSupervisor();
        TestStrategyRunnerReactiveModeIntegration();
        TestDeterministicReplaySyntheticAndRealBlackbox();
        TestAutomationOptionTogglesAndLootFilters();
        TestCombatAutomationHttpApiAndLiveModeSync();
        TestPersistentMemoryAndExecutionReliability();
        TestChestsSuppliesAndWorldMapTeleport();
        TestAct2LiveHardening();
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static Poe2Live.TerrainData BuildWalledArena(int width, int height, int wallRightX)
    {
        var walkable = new byte[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                var isBorder = x < 4 || y < 4 || x >= width - 4 || y >= height - 4;
                var isWestWall = x <= wallRightX;
                walkable[y * width + x] = (byte)(isBorder || isWestWall ? 0 : 1);
            }
        }
        return new Poe2Live.TerrainData(walkable, width, height);
    }

    private static Poe2Live.EntityDot MakeEntity(
        uint id,
        Vector2 grid,
        Poe2Live.EntityCategory category,
        string metadata,
        int hpCur = 0,
        int hpMax = 0,
        bool isBoss = false,
        bool isTargetable = true,
        bool hasTargetableComponent = true,
        bool iconComplete = false,
        Poe2Live.Rarity rarity = Poe2Live.Rarity.NonMonster,
        Poe2Live.EntityActionState? action = null)
    {
        return new Poe2Live.EntityDot(
            Id: id,
            Address: (nint)id,
            Grid: grid,
            World: default,
            Category: category,
            Metadata: metadata,
            HpCur: hpCur,
            HpMax: hpMax,
            Poi: false,
            Reaction: 0,
            Rarity: rarity,
            Opened: false,
            IsBoss: isBoss,
            IsTargetable: isTargetable,
            IsLocked: false,
            IsLarge: isBoss,
            Scale: 1f,
            BaseSpeed: -1,
            League: metadata.Contains("Ritual", StringComparison.OrdinalIgnoreCase)
                ? Poe2Live.LeagueMechanic.Ritual
                : Poe2Live.LeagueMechanic.None,
            IconComplete: iconComplete,
            HasQuestMarker: false,
            Rotation: 0f,
            Action: action,
            ModelHeightWorld: 0f,
            HasTargetableComponent: hasTargetableComponent);
    }

    private static void TestPerceptionAclAndLayeredCostmap()
    {
        var player = new Vector2(60f, 60f);
        var terrain = BuildWalledArena(128, 128, wallRightX: 46);

        var entities = new List<Poe2Live.EntityDot>
        {
            MakeEntity(1, new Vector2(72f, 60f), Poe2Live.EntityCategory.Object, "Metadata/Terrain/Leagues/Ritual/RitualRuneObject", hasTargetableComponent: false),
            MakeEntity(2, new Vector2(74f, 60f), Poe2Live.EntityCategory.Object, "Metadata/Terrain/Act2/Objects/RitualTotemPillar", hasTargetableComponent: false),
            MakeEntity(3, new Vector2(76f, 60f), Poe2Live.EntityCategory.Object, "Metadata/Terrain/Gallows/Act1/1_12/Objects/CanopyRitualAltar", iconComplete: true),
            MakeEntity(4, new Vector2(82f, 60f), Poe2Live.EntityCategory.Object, "Metadata/Terrain/Gallows/Act1/1_12/Objects/CanopyRitualAltar", iconComplete: false),
            MakeEntity(5, new Vector2(60f, 74f), Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Undead/Skeleton", hpCur: 100, hpMax: 100, rarity: Poe2Live.Rarity.Normal),
            MakeEntity(6, new Vector2(68f, 52f), Poe2Live.EntityCategory.Other, "Metadata/Effects/Spells/ground_effects/BloodPool"),
            MakeEntity(7, new Vector2(56f, 58f), Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Bosses/VoodooKingBoss3@11", hpCur: 900, hpMax: 1000, isBoss: true, rarity: Poe2Live.Rarity.Unique),
            MakeEntity(8, new Vector2(59f, 59f), Poe2Live.EntityCategory.Other, "Metadata/Projectiles/Monsters/VoodooKing3SpellProj"),
            MakeEntity(13, new Vector2(55f, 65f), Poe2Live.EntityCategory.Other, "Metadata/Projectiles/BugBomb"),
            MakeEntity(14, new Vector2(55f, 68f), Poe2Live.EntityCategory.Other, "Metadata/Projectiles/BugSoulrend"),
            MakeEntity(15, new Vector2(180f, 180f), Poe2Live.EntityCategory.Monster, "Metadata/Monsters/CrazedCannibalPicts/PictMaleAxe@11", hpCur: 85, hpMax: 85, rarity: Poe2Live.Rarity.Normal),
            MakeEntity(9, new Vector2(64f, 64f), Poe2Live.EntityCategory.Object, "Metadata/MiscellaneousObjects/MultiplexPortal"),
            MakeEntity(10, new Vector2(66f, 64f), Poe2Live.EntityCategory.Object, "Metadata/MiscellaneousObjects/Stash"),
            MakeEntity(11, new Vector2(68f, 64f), Poe2Live.EntityCategory.Object, "Metadata/Terrain/Act1/Objects/AbandonedStash"),
            MakeEntity(12, new Vector2(70f, 64f), Poe2Live.EntityCategory.Object, "Metadata/Terrain/Act1/Objects/RustKingInert"),
        };

        var frame = PerceptionProjection.Project(
            virtualMs: 1000,
            inGame: true,
            areaCode: "G1_12",
            areaHash: 0x1001u,
            playerGrid: player,
            vitals: new Poe2Live.Vitals(180, 200, 80, 100, 0, 0),
            entities: entities,
            terrain: terrain);

        var actionableQuestIds = frame.Interactables
            .Where(i => i.IsInteractableNow && i.Kind == InteractableKind.QuestOrPoiObject)
            .Select(i => i.Id)
            .OrderBy(id => id)
            .ToList();
        Assert(actionableQuestIds.SequenceEqual([4u, 11u, 12u]),
            $"ACL must keep active altar #4, AbandonedStash #11, RustKingInert #12 while excluding decor/completed altars, got [{string.Join(",", actionableQuestIds)}]");
        Assert(frame.Interactables.Any(i => i.Id == 9 && i.Kind == InteractableKind.Portal),
            "ACL must expose town portals as InteractableKind.Portal");
        Assert(frame.Interactables.Any(i => i.Id == 10 && i.Kind == InteractableKind.Stash),
            "ACL must expose player stash as InteractableKind.Stash");

        var costmap = LayeredCostmap.Build(frame, halfExtent: 48);
        Assert(costmap.SampleLayer(new Vector2(45f, 60f), CostmapLayerKind.StaticWall) == 0f,
            "StaticWall layer must report 0 clearance inside wall");
        Assert(costmap.SampleLayer(new Vector2(60f, 74f), CostmapLayerKind.WildPack) > 0.5f,
            "WildPack layer must carry skeleton pack repulsion");
        Assert(costmap.SampleLayer(new Vector2(68f, 52f), CostmapLayerKind.GroundDegen) > 0.3f,
            "GroundDegen layer must isolate blood pool degen");
        Assert(costmap.SampleLayer(new Vector2(59f, 59f), CostmapLayerKind.BurstTelegraph) >= 1.0f,
            "BurstTelegraph layer must flag VoodooKing3SpellProj as lethal burst");
        Assert(costmap.SampleLayer(new Vector2(55f, 65f), CostmapLayerKind.BurstTelegraph) >= 1.0f
            && costmap.SampleLayer(new Vector2(55f, 68f), CostmapLayerKind.BurstTelegraph) >= 1.0f,
            "BurstTelegraph layer must flag BugBomb and BugSoulrend as lethal bursts");

        var safeAnchor = costmap.FindSafestAnchor(player, 10f, 34f, stride: 4);
        Assert(safeAnchor.HasValue, "LayeredCostmap must find a walkable safe anchor");
        var safeSample = costmap.Sample(safeAnchor.GetValueOrDefault());
        Assert(safeSample.WallClearance >= 3f && safeSample.BurstCost < 0.2f,
            $"Safest anchor must avoid walls and bursts, got wall={safeSample.WallClearance}, burst={safeSample.BurstCost}");
    }

    private static void TestContextSteeringCornerEscapeAndInertia()
    {
        var player = new Vector2(50f, 60f);
        var boss = new Vector2(62f, 60f);
        var terrain = BuildWalledArena(128, 128, wallRightX: 46);
        var entities = new List<Poe2Live.EntityDot>
        {
            MakeEntity(10, boss, Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Bosses/VoodooKingBoss3@11", hpCur: 1000, hpMax: 1000, isBoss: true, rarity: Poe2Live.Rarity.Unique),
            MakeEntity(11, new Vector2(49f, 60f), Poe2Live.EntityCategory.Other, "Metadata/Effects/Spells/ground_effects/BloodPool"),
        };

        var frame = PerceptionProjection.Project(
            virtualMs: 2000,
            inGame: true,
            areaCode: "G1_12",
            areaHash: 0x1002u,
            playerGrid: player,
            vitals: new Poe2Live.Vitals(160, 200, 100, 100, 0, 0),
            entities: entities,
            terrain: terrain);
        var costmap = LayeredCostmap.Build(frame, halfExtent: 48);

        var goal = new SteeringGoal(
            AnchorGrid: null,
            ThreatFocusGrid: boss,
            PreferredMinRange: 26f,
            PreferredMaxRange: 46f,
            StepDistance: 12f,
            LastHeading: Vector2.Zero,
            InertiaBonus: 0.14f,
            OrbitSign: 1);

        var first = ContextSteering.Evaluate(frame, costmap, in goal);
        Assert(first.HasMove, "ContextSteering must never stall to zero vector when pressed against a wall");
        Assert(first.TargetGrid.X > 47f && MathF.Abs(first.Direction.Y) > 0.35f,
            $"ContextSteering must slide tangentially out of wall corner instead of backing into West wall, got dir=({first.Direction.X:F2},{first.Direction.Y:F2}) target=({first.TargetGrid.X:F1},{first.TargetGrid.Y:F1})");
        Assert(costmap.Sample(first.TargetGrid).WallClearance > 0f,
            "ContextSteering target must remain in walkable space");

        var perturbedAnchor = new Vector2(40f, 59.2f);
        var noInertiaGoal = new SteeringGoal(
            AnchorGrid: perturbedAnchor,
            ThreatFocusGrid: null,
            PreferredMinRange: 0f,
            PreferredMaxRange: 0f,
            StepDistance: 12f,
            LastHeading: Vector2.Zero,
            InertiaBonus: 0.18f);
        var flippedWithoutInertia = ContextSteering.Evaluate(frame, costmap, in noInertiaGoal);
        var heldWithInertia = ContextSteering.Evaluate(frame, costmap, noInertiaGoal with { LastHeading = new Vector2(0f, 1f) });
        Assert(flippedWithoutInertia.Direction.Y < -0.2f && heldWithInertia.Direction.Y > 0.2f,
            $"Directional inertia must hold South heading against minor North perturbation: noInertiaY={flippedWithoutInertia.Direction.Y:F2}, withInertiaY={heldWithInertia.Direction.Y:F2}");
    }

    private static void TestUtilityDecisionInertiaRuntimeAndCooldown()
    {
        var scoreA = 0.70f;
        var scoreB = 0.74f;
        var allowA = true;

        var evaluators = new List<DecisionEvaluator<int>>
        {
            new(
                ActionId: "A",
                BaseWeight: 1.0f,
                Considerations:
                [
                    new Consideration<int>("AllowA", _ => allowA ? 1f : 0f, new ResponseCurve(ResponseCurveKind.Step, Threshold: 0.5f)),
                    new Consideration<int>("ScoreA", _ => scoreA, new ResponseCurve(ResponseCurveKind.Linear)),
                ],
                CooldownMs: 1000,
                MaxRuntimeMs: 600,
                InertiaBonus: 0.10f),
            new(
                ActionId: "B",
                BaseWeight: 1.0f,
                Considerations:
                [
                    new Consideration<int>("ScoreB", _ => scoreB, new ResponseCurve(ResponseCurveKind.Linear)),
                ],
                CooldownMs: 0,
                MaxRuntimeMs: 0,
                InertiaBonus: 0.05f),
        };

        var engine = new UtilityDecisionEngine<int>(evaluators);
        var memory = new UtilityMemory();

        scoreA = 0.80f;
        scoreB = 0.60f;
        var r0 = engine.Evaluate(0, memory, nowMs: 1000);
        Assert(r0.ChosenActionId == "A", $"Expected initial choice A, got {r0.ChosenActionId}");

        scoreA = 0.70f;
        scoreB = 0.74f;
        var r1 = engine.Evaluate(0, memory, nowMs: 1200);
        Assert(r1.ChosenActionId == "A",
            $"Action inertia (+0.10) should keep A over marginal B=0.74, got {r1.ChosenActionId}");

        var r2 = engine.Evaluate(0, memory, nowMs: 1700);
        Assert(r2.ChosenActionId == "B",
            $"MaxRuntimeMs (600ms) must cap A at t=1700ms and switch to B, got {r2.ChosenActionId}");

        scoreA = 0.98f;
        scoreB = 0.50f;
        var r3 = engine.Evaluate(0, memory, nowMs: 2100);
        Assert(r3.ChosenActionId == "B",
            $"CooldownMs (1000ms after ending at 1700ms) must block A at t=2100ms, got {r3.ChosenActionId}");

        var r4 = engine.Evaluate(0, memory, nowMs: 2800);
        Assert(r4.ChosenActionId == "A",
            $"After cooldown expires at t=2800ms, A should win again, got {r4.ChosenActionId}");

        allowA = false;
        var r5 = engine.Evaluate(0, memory, nowMs: 2900);
        Assert(r5.ChosenActionId == "B" && r5.Breakdown.First(b => b.ActionId == "A").Vetoed,
            "Multiplicative zero consideration must immediately veto A");
    }

    private static void TestBehaviorTreeReactiveHaltHtnAndSupervisor()
    {
        var planner = new HtnMissionPlanner { BagFullThreshold = 0.85f };
        var steps = new List<MissionStepSpec>
        {
            new("G1_12", "Interact", TargetPattern: "CanopyRitualAltar", Milestone: "ritual_done"),
            new("G1_12", "EnterZone", TargetPattern: "G1_13", RequireCsv: "ritual_done", Milestone: "enter_g1_13"),
        };

        var bagFullNoBoss = new HtnWorldState("G1_12", false, 0.90f, new HashSet<string>(), false, HasVisibleBoss: false);
        var maintPlan = planner.BuildPlan(bagFullNoBoss, steps);
        Assert(maintPlan.Tasks.Count == 2 && maintPlan.Tasks[0].Operator == "OpenTownPortal" && maintPlan.Tasks[1].Operator == "SellInTown",
            $"Bag full outside town without boss must inject OpenTownPortal -> SellInTown, got [{string.Join(",", maintPlan.Tasks.Select(t => t.Operator))}]");

        var bagFullWithBoss = bagFullNoBoss with { HasVisibleBoss = true };
        var bossPlan = planner.BuildPlan(bagFullWithBoss, steps);
        Assert(bossPlan.CurrentTask?.Operator == "Interact",
            $"Active boss must suppress town-return injection, got {bossPlan.CurrentTask?.Operator}");

        var supervisor = new SupervisedActionRunner();
        var f1 = supervisor.Tick("altar#4", nowMs: 0, postconditionMet: false, attemptTimeoutMs: 1000, maxRetries: 2);
        var f2 = supervisor.Tick("altar#4", nowMs: 1050, postconditionMet: false, attemptTimeoutMs: 1000, maxRetries: 2);
        var f3 = supervisor.Tick("altar#4", nowMs: 2100, postconditionMet: false, attemptTimeoutMs: 1000, maxRetries: 2);
        var f4 = supervisor.Tick("altar#4", nowMs: 3150, postconditionMet: false, attemptTimeoutMs: 1000, maxRetries: 2);
        Assert(f1.State == ActionLifecycleState.Active && f1.Directive == SupervisionDirective.Continue, "Initial supervised tick should be Active");
        Assert(f2.State == ActionLifecycleState.TimedOut && f2.Directive == SupervisionDirective.Retry, "First timeout should emit Retry");
        Assert(f3.State == ActionLifecycleState.TimedOut && f3.Directive == SupervisionDirective.EscalateCloseModal, "Final retry timeout should emit EscalateCloseModal");
        Assert(f4.State == ActionLifecycleState.Failed && f4.Directive == SupervisionDirective.AbortAndReplan, "Exhausted retries must emit AbortAndReplan");

        var kernel = new ReactiveAgentKernel();
        var bb = new AgentBlackboard();
        var altar = MakeEntity(4, new Vector2(64f, 60f), Poe2Live.EntityCategory.Object, "Metadata/Terrain/Gallows/Act1/1_12/Objects/CanopyRitualAltar");
        var farMonster = MakeEntity(99, new Vector2(160f, 60f), Poe2Live.EntityCategory.Monster, "Metadata/Monsters/CrazedCannibalPicts/PictMaleAxe@11", hpCur: 85, hpMax: 85, rarity: Poe2Live.Rarity.Normal);
        var frameObj = PerceptionProjection.Project(
            virtualMs: 5000,
            inGame: true,
            areaCode: "G1_12",
            areaHash: 0x2001u,
            playerGrid: new Vector2(60f, 60f),
            vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
            entities: [altar, farMonster],
            terrain: null);
        var tick1 = kernel.Step(frameObj, LayeredCostmap.Build(frameObj, 32), bb, steps);
        Assert(tick1.Band == SubsumptionBand.Objective && tick1.Intent.Kind == AgentIntentKind.InteractEntity && tick1.Intent.TargetEntityId == 4,
            $"Objective tick should interact with altar #4 and ignore 100-cell distant monster, got {tick1.Band}/{tick1.Intent.Kind}");
        Assert(bb.ActionSupervisor.State == ActionLifecycleState.Active, "ActionSupervisor should track active altar goal");

        var frameLowHp = PerceptionProjection.Project(
            virtualMs: 5200,
            inGame: true,
            areaCode: "G1_12",
            areaHash: 0x2001u,
            playerGrid: new Vector2(60f, 60f),
            vitals: new Poe2Live.Vitals(80, 200, 100, 100, 0, 0),
            entities: [altar],
            terrain: null);
        var tick2 = kernel.Step(frameLowHp, LayeredCostmap.Build(frameLowHp, 32), bb, steps);
        Assert(tick2.Band == SubsumptionBand.Survival && tick2.Intent.Kind == AgentIntentKind.UseLifeFlask,
            $"Low HP (40%) must immediately preempt RUNNING objective band, got {tick2.Band}/{tick2.Intent.Kind}");
        Assert(bb.HaltCount >= 1 && bb.ActionSupervisor.State == ActionLifecycleState.Preempted,
            $"ReactiveFallback preemption must Halt objective node and preempt ActionSupervisor, halts={bb.HaltCount}, state={bb.ActionSupervisor.State}");

        var frameLowHpNextTick = frameLowHp with { VirtualMs = 5300 };
        var tick3 = kernel.Step(frameLowHpNextTick, LayeredCostmap.Build(frameLowHpNextTick, 32), bb, steps);
        Assert(tick3.Intent.Kind != AgentIntentKind.UseLifeFlask,
            $"Band 1 Survival preemption halt must preserve UseLifeFlask cooldown on immediate next tick, got {tick3.Band}/{tick3.Intent.Kind}");

        var lootBb = new AgentBlackboard();
        var nearMonster = MakeEntity(50, new Vector2(72f, 60f), Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Undead/Skeleton", hpCur: 80, hpMax: 80, rarity: Poe2Live.Rarity.Normal);
        var exaltedLabel = new Poe2Live.GroundLabelInfo(0x5555, "Metadata/Items/Currency/CurrencyAddModToRare", "崇高石", 900f, 600f, 120f, 28f, 1600f);
        var combatWithLootFrame = PerceptionProjection.Project(
            virtualMs: 6000,
            inGame: true,
            areaCode: "G1_12",
            areaHash: 0x2001u,
            playerGrid: new Vector2(60f, 60f),
            vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
            entities: [altar, nearMonster],
            groundLabels: [exaltedLabel],
            windowWidth: 1920,
            windowHeight: 1080);
        var combatFirst = kernel.Step(combatWithLootFrame, LayeredCostmap.Build(combatWithLootFrame, 32), lootBb, steps);
        Assert(combatFirst.Band == SubsumptionBand.Combat,
            $"Active nearby combat must preempt loot pickup, got {combatFirst.Band}/{combatFirst.Intent.Kind}");

        var postCombatLootFrame = PerceptionProjection.Project(
            virtualMs: 6200,
            inGame: true,
            areaCode: "G1_12",
            areaHash: 0x2001u,
            playerGrid: new Vector2(60f, 60f),
            vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
            entities: [altar],
            groundLabels: [exaltedLabel],
            windowWidth: 1920,
            windowHeight: 1080);
        var lootTick = kernel.Step(postCombatLootFrame, LayeredCostmap.Build(postCombatLootFrame, 32), lootBb, steps);
        Assert(lootTick.Band == SubsumptionBand.Loot
            && lootTick.Intent.Kind == AgentIntentKind.PickupLoot
            && lootTick.Intent.HasScreenPoint
            && lootTick.Intent.ScreenX > 0
            && lootTick.Intent.ScreenY > 0,
            $"Post-combat must immediately pick up Exalted Orb before Objective, got {lootTick.Band}/{lootTick.Intent.Kind}");

        kernel.Step(postCombatLootFrame with { VirtualMs = 9000 }, LayeredCostmap.Build(postCombatLootFrame, 32), lootBb, steps);
        kernel.Step(postCombatLootFrame with { VirtualMs = 11800 }, LayeredCostmap.Build(postCombatLootFrame, 32), lootBb, steps);
        var afterTimeout = kernel.Step(postCombatLootFrame with { VirtualMs = 14600 }, LayeredCostmap.Build(postCombatLootFrame, 32), lootBb, steps);
        Assert(lootBb.InventoryFullLatched,
            "Repeated failed non-Gold loot clicks (even with UI closed) must latch InventoryFullLatched=true");
        Assert(afterTimeout.Band == SubsumptionBand.Objective && afterTimeout.Intent.Kind == AgentIntentKind.OpenTownPortal,
            $"Latched full bag must immediately trigger OpenTownPortal maintenance, got {afterTimeout.Band}/{afterTimeout.Intent.Kind}");

        var reallocBb = new AgentBlackboard();
        for (int click = 0; click < 4; click++)
        {
            var reallocatedLabel = new Poe2Live.GroundLabelInfo((nint)(0x7000 + click * 0x10), "Metadata/Items/QuestItems/GembloomSkull", "寶石花顱骨", 900f, 600f, 140f, 28f, 1600f);
            var f = PerceptionProjection.Project(
                virtualMs: 20000 + click * 150,
                inGame: true,
                areaCode: "G1_12",
                areaHash: 0x2001u,
                playerGrid: new Vector2(60f, 60f),
                vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
                entities: [altar],
                groundLabels: [reallocatedLabel],
                windowWidth: 1920,
                windowHeight: 1080);
            kernel.Step(f, LayeredCostmap.Build(f, 32), reallocBb, steps);
        }
        Assert(reallocBb.InventoryFullLatched,
            "Stable loot key must detect full bag even when PoE2 reallocates ground label addresses on every failed click");

        var chestBb = new AgentBlackboard();
        var safeChest = MakeEntity(88, new Vector2(72f, 60f), Poe2Live.EntityCategory.Chest, "Metadata/Chests/Strongbox", rarity: Poe2Live.Rarity.Magic);
        var chestFrame = PerceptionProjection.Project(
            virtualMs: 30000,
            inGame: true,
            areaCode: "G1_12",
            areaHash: 0x2001u,
            playerGrid: new Vector2(60f, 60f),
            vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
            entities: [altar, safeChest],
            terrain: null);
        var openChestTick = kernel.Step(chestFrame, LayeredCostmap.Build(chestFrame, 32), chestBb, steps);
        Assert(openChestTick.Band == SubsumptionBand.Loot && openChestTick.Intent.Kind == AgentIntentKind.InteractEntity && openChestTick.Intent.TargetEntityId == 88,
            $"Opportunistic band must open safe nearby ValuableChest #88 before Objective, got {openChestTick.Band}/{openChestTick.Intent.Kind}#{openChestTick.Intent.TargetEntityId}");

        var openedChestFrame = PerceptionProjection.Project(
            virtualMs: 30200,
            inGame: true,
            areaCode: "G1_12",
            areaHash: 0x2001u,
            playerGrid: new Vector2(60f, 60f),
            vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
            entities: [altar],
            terrain: null);
        var settleTick = kernel.Step(openedChestFrame, LayeredCostmap.Build(openedChestFrame, 32), chestBb, steps);
        Assert(settleTick.Band == SubsumptionBand.Loot && settleTick.Intent.Kind == AgentIntentKind.WaitForLootSettle,
            $"Opening a chest must hold for loot settling window before sprinting away, got {settleTick.Band}/{settleTick.Intent.Kind}");

        var doneAltarBb = new AgentBlackboard();
        var completedBossAltar = MakeEntity(27, new Vector2(68f, 60f), Poe2Live.EntityCategory.Object, "Metadata/Terrain/Gallows/Act1/1_12/Objects/CanopyBossRitualAltar", iconComplete: true);
        var exitTrans = MakeEntity(91, new Vector2(85f, 60f), Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition_HuntingGrounds");
        var g12DoneFrame = PerceptionProjection.Project(
            virtualMs: 40000,
            inGame: true,
            areaCode: "G1_12",
            areaHash: 0x2002u,
            playerGrid: new Vector2(60f, 60f),
            vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
            entities: [completedBossAltar, exitTrans],
            terrain: null);
        var exitTick = kernel.Step(g12DoneFrame, LayeredCostmap.Build(g12DoneFrame, 32), doneAltarBb, Act1MissionCatalog.DefaultSteps);
        Assert(exitTick.Band == SubsumptionBand.Objective && exitTick.Intent.Kind == AgentIntentKind.EnterTransition && exitTick.Intent.TargetEntityId == 91,
            $"Completed CanopyBossRitualAltar with no boss alive must auto-advance to HuntingGrounds transition #91, got {exitTick.Band}/{exitTick.Intent.Kind}#{exitTick.Intent.TargetEntityId}");
    }

    private static void TestStrategyRunnerReactiveModeIntegration()
    {
        var dir = Path.Combine(Path.GetTempPath(), "poe2radar_reactive_mode_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var fixedUtc = new DateTime(2026, 12, 27, 8, 0, 0, DateTimeKind.Utc);
            var sim = new OfflineSimulatorRuntime(SimScenarios.ClearfellCampaign(), fixedUtc);
            var storage = new ScriptStorage(Path.Combine(dir, "scripts"));
            var steps = new List<MissionStepSpec>
            {
                new("G1_town", "TalkTo", TargetPattern: "Una", Milestone: "talk_una", DialogOption: "Secrets in the Dark|黑暗中的秘密"),
                new("G1_town", "EnterZone", TargetPattern: "AreaTransition", RequireCsv: "talk_una", Milestone: "enter_clearfell"),
                new("G1_2", "KillBoss", TargetPattern: "Boss", Milestone: "kill_clearfell_boss"),
            };

            var mode = new ReactiveMissionMode("ReactiveAct1", steps, clock: sim.Clock);
            using var runner = new StrategyRunner(
                sim,
                storage,
                mode,
                ReactiveDelegatedCombatRoutine.Instance);

            var traces = runner.RunTicks(
                maxTicks: 260,
                tickIntervalMs: 100,
                stopWhen: _ => sim.GetMetrics().QuestsCompleted >= 1 && sim.CurrentZoneCode == "G1_2");

            var metrics = sim.GetMetrics();
            Assert(mode.LastTickResult is not null, "ReactiveMissionMode must publish LastTickResult after stepping");
            Assert(traces.Any(t => t.Actor == "ReactiveAct1"),
                "StrategyRunner traces must record ticks driven by ReactiveMissionMode");
            Assert(metrics.ZonesVisited.Contains("G1_town") && metrics.ZonesVisited.Contains("G1_2"),
                $"ReactiveMissionMode must transition G1_town -> G1_2, got [{string.Join(",", metrics.ZonesVisited)}] pos=({sim.GetSnapshot().PlayerGrid.X:F1},{sim.GetSnapshot().PlayerGrid.Y:F1}) dlg={metrics.DialogOptionsSelected} last={mode.LastTickResult?.Band}/{mode.LastTickResult?.Intent.Kind}:{mode.LastTickResult?.Summary}");
            Assert(metrics.DialogOptionsSelected >= 1,
                $"ReactiveMissionMode must select Una dialog option, got {metrics.DialogOptionsSelected}");
            Assert(metrics.Kills >= 1,
                $"ReactiveMissionMode must actually click and kill enemies in G1_2, got kills={metrics.Kills}");
            Assert(metrics.QuestsCompleted >= 1,
                $"ReactiveMissionMode must complete the Clearfell quest end-to-end, got quests={metrics.QuestsCompleted}");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static void TestDeterministicReplaySyntheticAndRealBlackbox()
    {
        var syntheticBundle = BuildSyntheticVoodooKingP3Bundle();
        var mission = new List<MissionStepSpec>
        {
            new("G1_12", "Interact", TargetPattern: "CanopyBossRitualAltar|CanopyRitualAltar|Ritual", Milestone: "ritual"),
        };

        var synA = DeterministicReplayHarness.ReplayBundle(syntheticBundle, mission);
        var synB = DeterministicReplayHarness.ReplayBundle(syntheticBundle, mission);
        Assert(synA.FramesReplayed == 12, $"Expected 12 synthetic frames, got {synA.FramesReplayed}");
        Assert(string.Equals(synA.DigestSha256, synB.DigestSha256, StringComparison.Ordinal),
            $"Synthetic blackbox replay must be byte-identical across runs: {synA.DigestSha256} vs {synB.DigestSha256}");
        Assert(synA.HazardEvasionTicks > 0, "King P3 synthetic replay must trigger HazardDodge evasion");
        Assert(synA.SurvivalFlaskTicks > 0, "King P3 low-HP synthetic frames must trigger Survival flask");
        Assert(synA.InvalidDecorClicks == 0, $"Must never click RitualRuneObject/completed altar, got {synA.InvalidDecorClicks}");

        var completedRitualBundle = BuildSyntheticCompletedRitualAndVendorBundle();
        var crReport = DeterministicReplayHarness.ReplayBundle(completedRitualBundle, mission);
        Assert(crReport.InvalidDecorClicks == 0 && !crReport.IntentCounts.ContainsKey("InteractEntity"),
            "Completed altar (IconComplete=true) and non-targetable decor must never be clicked during replay");

        var realKingPath = LocateRealIncidentFile("inc_20261227_070319_692_playerdeath.json");
        if (realKingPath is not null)
        {
            var realA = DeterministicReplayHarness.ReplayFile(realKingPath, mission);
            var realB = DeterministicReplayHarness.ReplayFile(realKingPath, mission);
            Assert(realA.FramesReplayed == 183, $"Expected 183 frames from real King P3 blackbox, got {realA.FramesReplayed}");
            Assert(string.Equals(realA.DigestSha256, realB.DigestSha256, StringComparison.Ordinal),
                $"Real 183-frame King P3 replay must be deterministic: {realA.DigestSha256} vs {realB.DigestSha256}");
            Assert(realA.HazardEvasionTicks > 0,
                $"Real King P3 blackbox replay must trigger HazardDodge evasion, got {realA.HazardEvasionTicks}");
            Assert(realA.SurvivalFlaskTicks is >= 1 and <= 15,
                $"One-shot flask cooldown must prevent per-tick flask spam in 12s fight, got {realA.SurvivalFlaskTicks}");
            Assert(realA.InvalidDecorClicks == 0,
                $"Real King P3 blackbox replay must emit 0 invalid decor clicks, got {realA.InvalidDecorClicks}");
            Assert(realA.WallTimeMs < 5000,
                $"Real 183-frame replay should finish well under 5s, took {realA.WallTimeMs}ms");
        }

        foreach (var extraFile in new[] { "inc_20261227_063437_295_progressstall.json", "inc_20261227_070055_614_progressstall.json" })
        {
            var extraPath = LocateRealIncidentFile(extraFile);
            if (extraPath is null)
                continue;
            var rep1 = DeterministicReplayHarness.ReplayFile(extraPath, mission);
            var rep2 = DeterministicReplayHarness.ReplayFile(extraPath, mission);
            Assert(rep1.FramesReplayed > 0 && string.Equals(rep1.DigestSha256, rep2.DigestSha256, StringComparison.Ordinal),
                $"Real incident {extraFile} must replay deterministically");
            Assert(rep1.InvalidDecorClicks == 0,
                $"Real incident {extraFile} must emit 0 invalid decor clicks, got {rep1.InvalidDecorClicks}");
        }
    }

    private static IncidentBundle BuildSyntheticCompletedRitualAndVendorBundle()
    {
        var baseUtc = new DateTime(2026, 12, 27, 7, 0, 0, DateTimeKind.Utc);
        var frames = new List<FlightRecorderFrame>
        {
            new(
                TimestampUtc: baseUtc,
                VirtualMs: 1000,
                AreaCode: "G1_12",
                AreaHash: 0x3333u,
                InGame: true,
                IsFocused: true,
                PlayerX: 50f,
                PlayerY: 50f,
                HpCur: 200,
                HpMax: 200,
                HpPct: 100f,
                ManaCur: 100f,
                ManaMax: 100f,
                ManaPct: 100f,
                EsPct: 0f,
                IsDead: false,
                ActiveQuestCount: 1,
                Entities:
                [
                    new(37, "Object", "Metadata/Terrain/Gallows/Act1/1_12/Objects/CanopyRitualAltar", 54f, 50f, 0, 0, false, false, true, "NonMonster", 1f, 0f, IconComplete: true),
                    new(292, "Object", "Metadata/Terrain/Act2/Objects/RitualTotemPillar", 53f, 50f, 0, 0, false, false, true, "NonMonster", 1f, 0f, HasTargetableComponent: false),
                ],
                UnknownVisuals: Array.Empty<RecordedUnknownVisual>(),
                ScriptRunning: true,
                ScriptName: "00_act1_mission.js",
                ScriptStep: "Ritual",
                ScriptLine: 1,
                ScriptPaused: false,
                CallStack: Array.Empty<DebugFrame>(),
                Variables: Array.Empty<DebugVariable>()),
            new(
                TimestampUtc: baseUtc.AddMilliseconds(250),
                VirtualMs: 1250,
                AreaCode: "G1_town",
                AreaHash: 0x4444u,
                InGame: true,
                IsFocused: true,
                PlayerX: 282f,
                PlayerY: 252f,
                HpCur: 200,
                HpMax: 200,
                HpPct: 100f,
                ManaCur: 100f,
                ManaMax: 100f,
                ManaPct: 100f,
                EsPct: 0f,
                IsDead: false,
                ActiveQuestCount: 1,
                Entities: Array.Empty<RecordedEntityState>(),
                UnknownVisuals: Array.Empty<RecordedUnknownVisual>(),
                ScriptRunning: true,
                ScriptName: "00_act1_mission.js",
                ScriptStep: "SellInTown",
                ScriptLine: 1,
                ScriptPaused: false,
                CallStack: Array.Empty<DebugFrame>(),
                Variables: Array.Empty<DebugVariable>(),
                IsVendorOpen: true,
                IsInventoryOpen: true),
        };

        return new IncidentBundle(
            IncidentId: "inc_synthetic_ritual_vendor",
            CreatedAtUtc: baseUtc,
            TriggerKind: IncidentTriggerKind.ProgressStall,
            TriggerSummary: "synthetic_completed_ritual_and_vendor",
            AreaCode: "G1_12",
            AreaHash: 0x3333u,
            ScriptName: "00_act1_mission.js",
            ScriptLine: 1,
            ScriptStep: "Ritual",
            WindowX: 0,
            WindowY: 0,
            WindowWidth: 1920,
            WindowHeight: 1080,
            Terrain: null,
            Frames: frames,
            CombatTraces: Array.Empty<CombatDecisionTrace>(),
            DecisionTraces: Array.Empty<DecisionTrace>(),
            UnknownVisualTelemetry: Array.Empty<string>(),
            Watchdog: null,
            ScriptLogs: Array.Empty<ScriptLogEntry>());
    }

    private static IncidentBundle BuildSyntheticVoodooKingP3Bundle()
    {
        var width = 128;
        var height = 128;
        var terrain = BuildWalledArena(width, height, wallRightX: 40);
        var rle = TerrainRle.Encode(terrain.Walkable);

        var frames = new List<FlightRecorderFrame>(12);
        var baseUtc = new DateTime(2026, 12, 27, 7, 3, 10, DateTimeKind.Utc);

        for (int i = 0; i < 12; i++)
        {
            var virtualMs = 1000L + i * 250L;
            var hpCur = i >= 8 ? 72 : 186;
            var hpPct = hpCur * 100f / 186f;
            var entities = new List<RecordedEntityState>
            {
                new(100, "Monster", "Metadata/Monsters/Bosses/VoodooKing/VoodooKingBoss3@11", 68f, 60f, 950 - i * 10, 1000, true, false, true, "Unique", 1.2f, 0f,
                    i is >= 2 and <= 5
                        ? new RecordedEntityAction("skill_43437", 43437, "Startup", (i - 2) * 120f, 550f, 800f, 420f, 56f, 60f, "Cone", 36f, 15f, 50f)
                        : null),
                new(101, "Other", "Metadata/Projectiles/Monsters/VoodooKing3SpellProj", 62f - i * 0.4f, 60f, 0, 0, false, false, false, "NonMonster", 1f, 0f),
                new(102, "Other", "Metadata/MiscellaneousObjects/ServerEffect", 56f, 60f, 0, 0, false, false, false, "NonMonster", 1f, 0f),
                new(103, "Other", "Metadata/MiscellaneousObjects/ServerEffect", 56f, 60f, 0, 0, false, false, false, "NonMonster", 1f, 0f),
                new(104, "Object", "Metadata/Terrain/Leagues/Ritual/RitualRuneObject", 57f, 62f, 0, 0, false, false, true, "NonMonster", 1f, 0f),
                new(105, "Object", "Metadata/Terrain/Gallows/Act1/1_12/Objects/CanopyBossRitualAltar", 58f, 63f, 0, 0, false, false, false, "NonMonster", 1f, 0f),
            };

            frames.Add(new FlightRecorderFrame(
                TimestampUtc: baseUtc.AddMilliseconds(i * 250),
                VirtualMs: virtualMs,
                AreaCode: "G1_12",
                AreaHash: 0xAABBCCDDu,
                InGame: true,
                IsFocused: true,
                PlayerX: 55f,
                PlayerY: 60f,
                HpCur: hpCur,
                HpMax: 186,
                HpPct: hpPct,
                ManaCur: 95f,
                ManaMax: 100f,
                ManaPct: 95f,
                EsPct: 0f,
                IsDead: false,
                ActiveQuestCount: 1,
                Entities: entities,
                UnknownVisuals: Array.Empty<RecordedUnknownVisual>(),
                ScriptRunning: true,
                ScriptName: "00_act1_mission.js",
                ScriptStep: "VoodooKingP3",
                ScriptLine: 1,
                ScriptPaused: false,
                CallStack: Array.Empty<DebugFrame>(),
                Variables: Array.Empty<DebugVariable>()));
        }

        return new IncidentBundle(
            IncidentId: "inc_synthetic_voodooking_p3",
            CreatedAtUtc: baseUtc,
            TriggerKind: IncidentTriggerKind.PlayerDeath,
            TriggerSummary: "synthetic_king_p3",
            AreaCode: "G1_12",
            AreaHash: 0xAABBCCDDu,
            ScriptName: "00_act1_mission.js",
            ScriptLine: 1,
            ScriptStep: "VoodooKingP3",
            WindowX: 0,
            WindowY: 0,
            WindowWidth: 1920,
            WindowHeight: 1080,
            Terrain: new FlightRecorderTerrain(width, height, rle),
            Frames: frames,
            CombatTraces: Array.Empty<CombatDecisionTrace>(),
            DecisionTraces: Array.Empty<DecisionTrace>(),
            UnknownVisualTelemetry: Array.Empty<string>(),
            Watchdog: null,
            ScriptLogs: Array.Empty<ScriptLogEntry>());
    }

    private static string? LocateRealIncidentFile(string fileName)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int depth = 0; depth < 8 && dir is not null; depth++, dir = dir.Parent)
        {
            var direct = Path.Combine(dir.FullName, "config", "incidents", fileName);
            if (File.Exists(direct))
                return direct;
            var relRelease = Path.Combine(dir.FullName, "src", "POE2Radar.Overlay", "bin", "Release", "net10.0-windows", "config", "incidents", fileName);
            if (File.Exists(relRelease))
                return relRelease;
        }
        return null;
    }

    private static void TestAutomationOptionTogglesAndLootFilters()
    {
        var steps = new List<MissionStepSpec>
        {
            new("G1_12", "Interact", TargetPattern: "CanopyRitualAltar", Milestone: "ritual_done"),
            new("G1_town", "TalkTo", TargetPattern: "Una", Milestone: "talk_una", DialogOption: "Continue"),
        };
        var altar = MakeEntity(4, new Vector2(68f, 60f), Poe2Live.EntityCategory.Object, "Metadata/Terrain/Gallows/Act1/1_12/Objects/CanopyRitualAltar");
        var safeChest = MakeEntity(88, new Vector2(65f, 60f), Poe2Live.EntityCategory.Chest, "Metadata/Chests/Strongbox", rarity: Poe2Live.Rarity.Magic);
        var unaNpc = MakeEntity(101, new Vector2(65f, 60f), Poe2Live.EntityCategory.Npc, "Metadata/NPC/Act1/Una");
        var renlyNpc = MakeEntity(102, new Vector2(67f, 60f), Poe2Live.EntityCategory.Npc, "Metadata/NPC/Act1/Renly");

        var chestFrame = PerceptionProjection.Project(
            virtualMs: 1000, inGame: true, areaCode: "G1_12", areaHash: 0x5101u,
            playerGrid: new Vector2(60f, 60f), vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
            entities: [altar, safeChest]);
        var chestKernelOn = new ReactiveAgentKernel { Options = AgentAutomationOptions.Default };
        var chestOnTick = chestKernelOn.Step(chestFrame, LayeredCostmap.Build(chestFrame, 32), new AgentBlackboard(), steps);
        Assert(chestOnTick.Band == SubsumptionBand.Loot && chestOnTick.Intent.Kind == AgentIntentKind.InteractEntity && chestOnTick.Intent.TargetEntityId == 88,
            $"AutoOpenChests=true must open safe chest #88, got {chestOnTick.Band}/{chestOnTick.Intent.Kind}#{chestOnTick.Intent.TargetEntityId}");

        var chestKernelOff = new ReactiveAgentKernel { Options = AgentAutomationOptions.Default with { AutoOpenChests = false } };
        var chestOffTick = chestKernelOff.Step(chestFrame, LayeredCostmap.Build(chestFrame, 32), new AgentBlackboard(), steps);
        Assert(chestOffTick.Band == SubsumptionBand.Objective && chestOffTick.Intent.Kind == AgentIntentKind.InteractEntity && chestOffTick.Intent.TargetEntityId == 4,
            $"AutoOpenChests=false must skip chest #88 and interact with altar #4, got {chestOffTick.Band}/{chestOffTick.Intent.Kind}#{chestOffTick.Intent.TargetEntityId}");

        var fullBagInv = new Poe2Live.InventoryUiInfo(true, false, 0, 0f, 0f, 0f, 0f, Array.Empty<Poe2Live.InventorySlotItem>(), OccupiedCells: 56, TotalCells: 60);
        var fullBagFieldFrame = PerceptionProjection.Project(
            virtualMs: 2000, inGame: true, areaCode: "G1_12", areaHash: 0x5101u,
            playerGrid: new Vector2(60f, 60f), vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
            entities: [altar], inventoryUi: fullBagInv);

        var tpOn = new ReactiveAgentKernel { Options = AgentAutomationOptions.Default with { AutoTownOnFullBag = true } }
            .Step(fullBagFieldFrame, LayeredCostmap.Build(fullBagFieldFrame, 32), new AgentBlackboard(), steps);
        Assert(tpOn.Intent.Kind == AgentIntentKind.OpenTownPortal,
            $"AutoTownOnFullBag=true must emit OpenTownPortal, got {tpOn.Intent.Kind}");

        var tpOff = new ReactiveAgentKernel { Options = AgentAutomationOptions.Default with { AutoTownOnFullBag = false } }
            .Step(fullBagFieldFrame, LayeredCostmap.Build(fullBagFieldFrame, 32), new AgentBlackboard(), steps);
        Assert(tpOff.Intent.Kind == AgentIntentKind.InteractEntity && tpOff.Intent.TargetEntityId == 4,
            $"AutoTownOnFullBag=false must suppress OpenTownPortal and run mission objective, got {tpOff.Intent.Kind}");

        var townFullVendorOpen = new Poe2Live.InventoryUiInfo(true, true, 0, 0f, 0f, 0f, 0f, Array.Empty<Poe2Live.InventorySlotItem>(), OccupiedCells: 56, TotalCells: 60);
        var townDialogOpen = new Poe2Live.NpcDialogInfo(true, "Una", Array.Empty<Poe2Live.UiNode>());
        var townFullClosed = new Poe2Live.InventoryUiInfo(false, false, 0, 0f, 0f, 0f, 0f, Array.Empty<Poe2Live.InventorySlotItem>(), OccupiedCells: 56, TotalCells: 60);

        var townBb = new AgentBlackboard { InventoryFullLatched = true };
        var disenchantKernel = new ReactiveAgentKernel { Options = AgentAutomationOptions.Default with { AutoDisenchantInTown = true, AutoSellInTown = true } };
        var townTalkUnaFrame = PerceptionProjection.Project(
            virtualMs: 3000, inGame: true, areaCode: "G1_town", areaHash: 0x5200u,
            playerGrid: new Vector2(60f, 60f), vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
            entities: [unaNpc, renlyNpc], inventoryUi: townFullClosed);
        var talkUnaTick = disenchantKernel.Step(townTalkUnaFrame, LayeredCostmap.Build(townTalkUnaFrame, 32), townBb, steps);
        Assert(talkUnaTick.Intent.Kind == AgentIntentKind.TalkNpc && talkUnaTick.Intent.TargetEntityId == 101,
            $"AutoDisenchantInTown=true must talk to Una #101 first, got {talkUnaTick.Intent.Kind}#{talkUnaTick.Intent.TargetEntityId}");

        var townDlgFrame = PerceptionProjection.Project(
            virtualMs: 3100, inGame: true, areaCode: "G1_town", areaHash: 0x5200u,
            playerGrid: new Vector2(60f, 60f), vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
            entities: [unaNpc, renlyNpc], inventoryUi: townFullClosed, npcDialog: townDialogOpen);
        var dlgDisenchantTick = disenchantKernel.Step(townDlgFrame, LayeredCostmap.Build(townDlgFrame, 32), townBb, steps);
        Assert(dlgDisenchantTick.Intent.Kind == AgentIntentKind.SelectDialogOption && dlgDisenchantTick.Intent.Reason == "open_disenchant_window",
            $"AutoDisenchantInTown dialog must select disenchant option, got {dlgDisenchantTick.Intent.Kind}:{dlgDisenchantTick.Intent.Reason}");

        var townVendorFrame = PerceptionProjection.Project(
            virtualMs: 3200, inGame: true, areaCode: "G1_town", areaHash: 0x5200u,
            playerGrid: new Vector2(60f, 60f), vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
            entities: [unaNpc, renlyNpc], inventoryUi: townFullVendorOpen);
        var disenchantTick = disenchantKernel.Step(townVendorFrame, LayeredCostmap.Build(townVendorFrame, 32), townBb, steps);
        Assert(disenchantTick.Intent.Kind == AgentIntentKind.DisenchantBagItems,
            $"AutoDisenchantInTown with vendor open must emit DisenchantBagItems, got {disenchantTick.Intent.Kind}");

        townBb.DisenchantDoneThisTrip = true;
        var sellAfterDisenchantTick = disenchantKernel.Step(townVendorFrame, LayeredCostmap.Build(townVendorFrame, 32), townBb, steps);
        Assert(sellAfterDisenchantTick.Intent.Kind == AgentIntentKind.SellBagItems,
            $"After DisenchantDoneThisTrip=true, AutoSellInTown=true must emit SellBagItems, got {sellAfterDisenchantTick.Intent.Kind}");

        var sellOnlyKernel = new ReactiveAgentKernel { Options = AgentAutomationOptions.Default with { AutoDisenchantInTown = false, AutoSellInTown = true } };
        var sellOnlyTick = sellOnlyKernel.Step(townVendorFrame, LayeredCostmap.Build(townVendorFrame, 32), new AgentBlackboard { InventoryFullLatched = true }, steps);
        Assert(sellOnlyTick.Intent.Kind == AgentIntentKind.SellBagItems,
            $"AutoDisenchantInTown=false, AutoSellInTown=true must go straight to SellBagItems, got {sellOnlyTick.Intent.Kind}");

        var neitherBb = new AgentBlackboard { InventoryFullLatched = true, TownProgressionDoneAreaHash = 0x5200u, TownConsumableCheckedAreaHash = 0x5200u };
        var neitherKernel = new ReactiveAgentKernel
        {
            Options = AgentAutomationOptions.Default with
            {
                AutoDisenchantInTown = false,
                AutoSellInTown = false,
                AutoUseConsumableRewards = false,
                AutoCutAndEquipGems = false,
                AutoEquipUpgrades = false,
                AutoAllocatePassives = false,
            }
        };
        var neitherTick = neitherKernel.Step(townTalkUnaFrame, LayeredCostmap.Build(townTalkUnaFrame, 32), neitherBb, steps);
        Assert(!neitherBb.InventoryFullLatched && neitherTick.Intent.Kind == AgentIntentKind.TalkNpc && neitherTick.Intent.TargetEntityId == 101,
            $"With both disenchant & sell disabled, kernel must clear InventoryFullLatched and advance cleanly, latched={neitherBb.InventoryFullLatched}, intent={neitherTick.Intent.Kind}");

        var questLabel = new Poe2Live.GroundLabelInfo(0x8100, "Metadata/Items/QuestItems/GembloomSkull", "寶石花顱骨", 900f, 600f, 140f, 28f, 1600f);
        var questOnBb = new AgentBlackboard();
        var questOnKernel = new ReactiveAgentKernel { Options = AgentAutomationOptions.Default with { AutoUseConsumableRewards = true } };
        var questPickupFrame = PerceptionProjection.Project(
            virtualMs: 4000, inGame: true, areaCode: "G1_12", areaHash: 0x5101u,
            playerGrid: new Vector2(60f, 60f), vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
            entities: [altar], groundLabels: [questLabel]);
        var qpTick = questOnKernel.Step(questPickupFrame, LayeredCostmap.Build(questPickupFrame, 32), questOnBb, steps);
        Assert(qpTick.Intent.Kind == AgentIntentKind.PickupLoot && questOnBb.PendingLootKind == LootKind.QuestItem,
            $"Quest item drop must record PendingLootKind=QuestItem, got {qpTick.Intent.Kind}/{questOnBb.PendingLootKind}");

        var questPickedFrame = PerceptionProjection.Project(
            virtualMs: 4200, inGame: true, areaCode: "G1_12", areaHash: 0x5101u,
            playerGrid: new Vector2(60f, 60f), vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
            entities: [altar]);
        var consumeTick = questOnKernel.Step(questPickedFrame, LayeredCostmap.Build(questPickedFrame, 32), questOnBb, steps);
        Assert(questOnBb.HasPendingConsumableCheck && consumeTick.Intent.Kind == AgentIntentKind.UseConsumableReward,
            $"Finishing QuestItem pickup with AutoUseConsumableRewards=true must emit UseConsumableReward, got {consumeTick.Intent.Kind}");

        var questOffBb = new AgentBlackboard();
        var questOffKernel = new ReactiveAgentKernel { Options = AgentAutomationOptions.Default with { AutoUseConsumableRewards = false } };
        questOffKernel.Step(questPickupFrame, LayeredCostmap.Build(questPickupFrame, 32), questOffBb, steps);
        var noConsumeTick = questOffKernel.Step(questPickedFrame, LayeredCostmap.Build(questPickedFrame, 32), questOffBb, steps);
        Assert(!questOffBb.HasPendingConsumableCheck && noConsumeTick.Intent.Kind != AgentIntentKind.UseConsumableReward,
            $"AutoUseConsumableRewards=false must not emit UseConsumableReward, got {noConsumeTick.Intent.Kind}");

        var progUiUnspent = new Poe2Live.ProgressionUiInfo(
            HasUnspentPassiveIndicator: true,
            IsPassiveTreeOpen: false,
            UnspentPassivePoints: 2,
            UnconfirmedPassiveChanges: 0,
            IsSkillsPanelOpen: false,
            IsGemCutPanelOpen: false);
        var townPassiveFrame = PerceptionProjection.Project(
            virtualMs: 5000, inGame: true, areaCode: "G1_town", areaHash: 0x5300u,
            playerGrid: new Vector2(60f, 60f), vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
            entities: [unaNpc], progressionUi: progUiUnspent);
        Assert(townPassiveFrame.HasUnspentPassivePoints, "AgentFrame must project HasUnspentPassivePoints=true when UnspentPassivePoints > 0");

        var passiveOnTick = new ReactiveAgentKernel
        {
            Options = AgentAutomationOptions.Default with
            {
                AutoUseConsumableRewards = false,
                AutoCutAndEquipGems = false,
                AutoEquipUpgrades = false,
                AutoAllocatePassives = true,
            }
        }.Step(townPassiveFrame, LayeredCostmap.Build(townPassiveFrame, 32), new AgentBlackboard(), steps);
        Assert(passiveOnTick.Intent.Kind == AgentIntentKind.RunTownProgression,
            $"AutoAllocatePassives=true with unspent points in town must emit RunTownProgression, got {passiveOnTick.Intent.Kind}");

        var passiveAndGemOffTick = new ReactiveAgentKernel
        {
            Options = AgentAutomationOptions.Default with
            {
                AutoUseConsumableRewards = false,
                AutoCutAndEquipGems = false,
                AutoEquipUpgrades = false,
                AutoAllocatePassives = false,
            }
        }.Step(townPassiveFrame, LayeredCostmap.Build(townPassiveFrame, 32), new AgentBlackboard(), steps);
        Assert(passiveAndGemOffTick.Intent.Kind != AgentIntentKind.RunTownProgression,
            $"All town progression toggles false must skip RunTownProgression, got {passiveAndGemOffTick.Intent.Kind}");

        var townNoPassivesFrame = PerceptionProjection.Project(
            virtualMs: 5100, inGame: true, areaCode: "G1_town", areaHash: 0x5301u,
            playerGrid: new Vector2(60f, 60f), vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
            entities: [unaNpc]);
        var cutGemsOnTick = new ReactiveAgentKernel
        {
            Options = AgentAutomationOptions.Default with
            {
                AutoUseConsumableRewards = false,
                AutoAllocatePassives = false,
                AutoEquipUpgrades = false,
                AutoCutAndEquipGems = true,
            }
        }.Step(townNoPassivesFrame, LayeredCostmap.Build(townNoPassivesFrame, 32), new AgentBlackboard(), steps);
        Assert(cutGemsOnTick.Intent.Kind == AgentIntentKind.RunTownProgression,
            $"AutoCutAndEquipGems=true on new town visit must emit RunTownProgression, got {cutGemsOnTick.Intent.Kind}");

        var goldLbl = new Poe2Live.GroundLabelInfo(0x9001, "Metadata/Items/Currency/Gold", "50 Gold", 800f, 500f, 90f, 24f, 1600f);
        var equipLbl = new Poe2Live.GroundLabelInfo(0x9002, "Metadata/Items/Weapons/TwoHandWeapons/Bows/ShortBow", "Rare Short Bow", 920f, 520f, 120f, 24f, 1600f);
        var exaltedLbl = new Poe2Live.GroundLabelInfo(0x9003, "Metadata/Items/Currency/CurrencyAddModToRare", "Exalted Orb", 960f, 560f, 120f, 24f, 1600f);
        var labels = new[] { goldLbl, equipLbl, exaltedLbl, questLabel };

        var lootOffFrame = PerceptionProjection.Project(
            virtualMs: 6000, inGame: true, areaCode: "G1_12", areaHash: 0x5101u,
            playerGrid: new Vector2(60f, 60f), vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
            entities: [altar], groundLabels: labels, lootFilter: new AgentLootFilter(Enabled: false));
        Assert(lootOffFrame.LootItems.Count == 0, $"AutoLootEnabled=false must collect 0 loot items, got {lootOffFrame.LootItems.Count}");

        var noGoldNoEquipFrame = PerceptionProjection.Project(
            virtualMs: 6100, inGame: true, areaCode: "G1_12", areaHash: 0x5101u,
            playerGrid: new Vector2(60f, 60f), vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
            entities: [altar], groundLabels: labels,
            lootFilter: new AgentLootFilter(Gold: false, Equipment: false, QuestItems: false));
        Assert(noGoldNoEquipFrame.LootItems.Count == 1 && noGoldNoEquipFrame.LootItems[0].Label == "Exalted Orb",
            $"Disabling Gold/Equipment/QuestItems must leave only Exalted Orb, got [{string.Join(",", noGoldNoEquipFrame.LootItems.Select(x => x.Label))}]");

        var wlBlFrame = PerceptionProjection.Project(
            virtualMs: 6200, inGame: true, areaCode: "G1_12", areaHash: 0x5101u,
            playerGrid: new Vector2(60f, 60f), vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
            entities: [altar], groundLabels: labels,
            lootFilter: new AgentLootFilter(
                Gold: false,
                Equipment: false,
                Currency: true,
                QuestItems: false,
                Whitelist: ["Short Bow", "Exalted Orb"],
                Blacklist: ["exalted"]));
        Assert(wlBlFrame.LootItems.Count == 1
            && wlBlFrame.LootItems[0].Label == "Rare Short Bow"
            && wlBlFrame.LootItems[0].Priority == 99,
            $"Whitelist must force-pick Short Bow at priority 99 while Blacklist blocks Exalted Orb even if whitelisted, got [{string.Join(",", wlBlFrame.LootItems.Select(x => $"{x.Label}:p{x.Priority}"))}]");

        var hazardOnlyBb = new AgentBlackboard();
        var bloodPool = MakeEntity(301, new Vector2(60f, 60f), Poe2Live.EntityCategory.Other, "Metadata/Effects/Spells/ground_effects/BloodPool");
        var inHazardFrame = PerceptionProjection.Project(
            virtualMs: 7000, inGame: true, areaCode: "G1_12", areaHash: 0x5101u,
            playerGrid: new Vector2(60f, 60f), vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
            entities: [altar, bloodPool]);
        var clearFrame = PerceptionProjection.Project(
            virtualMs: 7200, inGame: true, areaCode: "G1_12", areaHash: 0x5101u,
            playerGrid: new Vector2(60f, 60f), vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
            entities: [altar]);
        var settleKernel = new ReactiveAgentKernel();
        settleKernel.Step(inHazardFrame, LayeredCostmap.Build(inHazardFrame, 32), hazardOnlyBb, steps);
        var afterEmptyHazard = settleKernel.Step(clearFrame, LayeredCostmap.Build(clearFrame, 32), hazardOnlyBb, steps);
        Assert(afterEmptyHazard.Intent.Kind != AgentIntentKind.WaitForLootSettle && hazardOnlyBb.LootSettleUntilMs == 0,
            $"Stepping out of an empty hazard must not arm LootSettleUntilMs, got {afterEmptyHazard.Intent.Kind} settle={hazardOnlyBb.LootSettleUntilMs}");
    }

    private static void TestCombatAutomationHttpApiAndLiveModeSync()
    {
        var dir = Path.Combine(Path.GetTempPath(), "poe2radar_auto_api_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var hub = CombatConfigHub.CreateIsolated(dir);
            int port;
            using (var probe = new TcpListener(IPAddress.Loopback, 0))
            {
                probe.Start();
                port = ((IPEndPoint)probe.LocalEndpoint).Port;
            }

            var settings = RadarSettings.Load(Path.Combine(dir, "radar_settings.json"));
            var watched = new WatchedEntities(Path.Combine(dir, "watched.json"));
            var pathing = new PathingTargets(Path.Combine(dir, "pathing.json"));
            var autoRules = new AutoRuleEngine(Path.Combine(dir, "auto_rules.json"));
            using var api = new ApiServer(
                () => RadarState.Empty, watched, settings, pathing, autoRules,
                port: port, combatHub: hub);
            api.Start();

            using var http = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}") };

            var initialText = http.GetStringAsync("/api/combat/automation").GetAwaiter().GetResult();
            using (var initDoc = JsonDocument.Parse(initialText))
            {
                var r = initDoc.RootElement;
                Assert(r.GetProperty("ok").GetBoolean(), "GET /api/combat/automation must return ok=true");
                Assert(r.GetProperty("autoTownOnFullBag").GetBoolean()
                    && r.GetProperty("autoDisenchantInTown").GetBoolean()
                    && r.GetProperty("autoOpenChests").GetBoolean()
                    && r.GetProperty("autoAllocatePassives").GetBoolean()
                    && r.GetProperty("autoEquipUpgrades").GetBoolean()
                    && r.GetProperty("autoCutAndEquipGems").GetBoolean()
                    && r.GetProperty("autoUseConsumableRewards").GetBoolean()
                    && r.GetProperty("autoLootEnabled").GetBoolean(),
                    "Default automation toggles must all be true");
            }

            var verBefore = hub.ConfigVersion;
            var postPayload = JsonSerializer.Serialize(new
            {
                autoTownOnFullBag = false,
                autoDisenchantInTown = false,
                autoOpenChests = false,
                autoAllocatePassives = false,
                autoEquipUpgrades = false,
                autoCutAndEquipGems = false,
                autoUseConsumableRewards = false,
                lootGold = false,
                lootEquipment = false,
                lootWhitelist = new[] { "  Exalted Orb ", "exalted orb", "", "Divine Orb" },
                lootBlacklist = new[] { "Scroll of Wisdom", "SCROLL OF WISDOM" },
            });
            var postResp = http.PostAsync("/api/combat/automation", new StringContent(postPayload, Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            var postText = postResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            Assert(postResp.IsSuccessStatusCode, $"POST /api/combat/automation failed: {postResp.StatusCode} {postText}");
            using (var postDoc = JsonDocument.Parse(postText))
            {
                var r = postDoc.RootElement;
                Assert(r.GetProperty("configVersion").GetInt32() > verBefore, "POST /api/combat/automation must bump configVersion");
                Assert(!r.GetProperty("autoOpenChests").GetBoolean()
                    && !r.GetProperty("autoTownOnFullBag").GetBoolean()
                    && !r.GetProperty("autoDisenchantInTown").GetBoolean()
                    && !r.GetProperty("autoAllocatePassives").GetBoolean()
                    && !r.GetProperty("lootGold").GetBoolean(),
                    "POST /api/combat/automation must update active profile toggles");
                var wl = r.GetProperty("lootWhitelist").EnumerateArray().Select(e => e.GetString()).ToArray();
                var bl = r.GetProperty("lootBlacklist").EnumerateArray().Select(e => e.GetString()).ToArray();
                Assert(wl.SequenceEqual(["Exalted Orb", "Divine Orb"]),
                    $"Whitelist must be trimmed & deduped, got [{string.Join(",", wl)}]");
                Assert(bl.SequenceEqual(["Scroll of Wisdom"]),
                    $"Blacklist must be trimmed & deduped, got [{string.Join(",", bl)}]");
            }

            var reloadedStore = new CombatProfileStore(Path.Combine(dir, "combat_profiles"));
            var reloadedActive = reloadedStore.GetActive();
            Assert(!reloadedActive.Automation.AutoOpenChests
                && !reloadedActive.Automation.AutoDisenchantInTown
                && !reloadedActive.Progression.AutoAllocatePassives
                && reloadedActive.Automation.LootWhitelist.SequenceEqual(["Exalted Orb", "Divine Orb"])
                && reloadedActive.Automation.LootBlacklist.SequenceEqual(["Scroll of Wisdom"]),
                "Automation toggles and loot lists must persist across CombatProfileStore reload");

            var combatPage = http.GetStringAsync("/combat").GetAwaiter().GetResult();
            var dashPage = http.GetStringAsync("/").GetAwaiter().GetResult();
            Assert(combatPage.Contains("a_disenchantTown", StringComparison.Ordinal) && combatPage.Contains("/api/combat/automation", StringComparison.Ordinal),
                "/combat HTML must include automation checkboxes and API wiring");
            Assert(dashPage.Contains("ca_disenchantTown", StringComparison.Ordinal) && dashPage.Contains("ca_whitelist", StringComparison.Ordinal) && dashPage.Contains("/api/combat/automation", StringComparison.Ordinal),
                "Dashboard HTML must include compact automation checkboxes and whitelist/blacklist wiring");

            var steps = new List<MissionStepSpec>
            {
                new("G1_12", "Interact", TargetPattern: "CanopyRitualAltar", Milestone: "ritual_done"),
                new("G1_town", "TalkTo", TargetPattern: "Una", Milestone: "talk_una", DialogOption: "Continue"),
            };
            var vClock = new VirtualClock(new DateTime(2026, 12, 27, 9, 0, 0, DateTimeKind.Utc));
            var recInput = new TestRecordingInput();
            var mockRt = new MockClipboardRuntime(recInput, vClock);
            var storage = new ScriptStorage(Path.Combine(dir, "scripts"));
            var world = new WorldModel(vClock);
            var arbiter = new InputArbiter(recInput, vClock);
            var nav = new NavigatorService(vClock);

            int townProgCalls = 0;
            AgentAutomationOptions lastTownOpts = default;
            var mode = new ReactiveMissionMode(
                "ReactiveSyncTest",
                steps,
                clock: vClock,
                combatHub: hub,
                runtime: mockRt,
                onRunTownProgression: (opts, _) =>
                {
                    townProgCalls++;
                    lastTownOpts = opts;
                });

            var altar = MakeEntity(4, new Vector2(68f, 60f), Poe2Live.EntityCategory.Object, "Metadata/Terrain/Gallows/Act1/1_12/Objects/CanopyRitualAltar");
            var chest = MakeEntity(88, new Vector2(65f, 60f), Poe2Live.EntityCategory.Chest, "Metadata/Chests/Strongbox", rarity: Poe2Live.Rarity.Magic);
            var fieldSnap = new ScriptGameSnapshot(
                InGame: true, IsFocused: true, AreaCode: "G1_12", AreaLevel: 10, AreaHash: 0x7001u,
                MapVisible: false, PlayerGrid: new Vector2(60f, 60f), PlayerWorld: default,
                PlayerName: "Test", PlayerLevel: 10, Vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
                Entities: [altar, chest], Landmarks: Array.Empty<Poe2Live.Landmark>(), Terrain: null,
                ExploredCount: 0, IsCellExplored: static (_, _) => false, CameraMatrix: null,
                WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080);
            mockRt.CurrentSnapshot = fieldSnap;

            mode.EvaluateTick(fieldSnap, world, arbiter, nav, storage, CancellationToken.None);
            Assert(mode.LastTickResult is { Band: SubsumptionBand.Objective, Intent.TargetEntityId: 4 },
                $"With active profile autoOpenChests=false, ReactiveMissionMode must skip chest #88, got {mode.LastTickResult?.Band}/{mode.LastTickResult?.Intent.Kind}#{mode.LastTickResult?.Intent.TargetEntityId}");

            hub.UpdateActiveProfile(p =>
            {
                p.Automation.AutoCutAndEquipGems = true;
                p.Automation.AutoUseConsumableRewards = true;
                p.Automation.AutoDisenchantInTown = true;
                p.Automation.AutoTownOnFullBag = true;
                p.Progression.AutoAllocatePassives = true;
            }, out _);

            var slotMagic = new Poe2Live.InventorySlotItem(0x1001, 0, 0, 2, 2, 100f, 100f, 80f, 80f);
            var slotNormal = new Poe2Live.InventorySlotItem(0x1002, 2, 0, 2, 2, 200f, 100f, 80f, 80f);
            var disenchantSnap = fieldSnap with
            {
                AreaCode = "G1_town",
                AreaHash = 0x7002u,
                Entities = [MakeEntity(101, new Vector2(65f, 60f), Poe2Live.EntityCategory.Npc, "Metadata/NPC/Act1/Una")],
                InventoryUi = new Poe2Live.InventoryUiInfo(true, true, 100, 0f, 0f, 0f, 0f, [slotMagic, slotNormal], OccupiedCells: 56, TotalCells: 60, CanvasHeight: 1600f),
            };
            mockRt.CurrentSnapshot = disenchantSnap;
            mockRt.ClipboardQueue.Enqueue("Item Class: Body Armours\nRarity: Magic\nStout Leather Vest\n--------\nItem Level: 8\n");
            mockRt.ClipboardQueue.Enqueue("Item Class: Body Armours\nRarity: Normal\nLeather Vest\n--------\nItem Level: 8\n");

            mode.Blackboard.InventoryFullLatched = true;
            recInput.Clear();
            mode.EvaluateTick(disenchantSnap, world, arbiter, nav, storage, CancellationToken.None);
            Assert(mode.LastTickResult?.Intent.Kind == AgentIntentKind.DisenchantBagItems,
                $"Expected DisenchantBagItems on magic slot, got {mode.LastTickResult?.Intent.Kind}");
            var leftClicksAfterMagic = recInput.Actions.Count(a => a.Kind == "click" && a.Button == MouseButton.Left);
            Assert(leftClicksAfterMagic == 1, $"Magic gear must be Ctrl+LeftClicked for disenchant, clicks={leftClicksAfterMagic}");

            mode.EvaluateTick(disenchantSnap, world, arbiter, nav, storage, CancellationToken.None);
            var leftClicksAfterNormal = recInput.Actions.Count(a => a.Kind == "click" && a.Button == MouseButton.Left);
            Assert(leftClicksAfterNormal == 1, $"Normal white gear must NOT be disenchanted, clicks={leftClicksAfterNormal}");

            mode.EvaluateTick(disenchantSnap, world, arbiter, nav, storage, CancellationToken.None);
            Assert(mode.Blackboard.DisenchantDoneThisTrip, "DisenchantBagItems must set DisenchantDoneThisTrip=true after scanning all slots");

            mode.Blackboard.InventoryFullLatched = false;
            var consumableSlot = new Poe2Live.InventorySlotItem(0x2001, 0, 0, 1, 1, 100f, 100f, 40f, 40f);
            var townClosedInvSnap = disenchantSnap with
            {
                AreaHash = 0x7003u,
                InventoryUi = new Poe2Live.InventoryUiInfo(false, false, 100, 0f, 0f, 0f, 0f, Array.Empty<Poe2Live.InventorySlotItem>(), OccupiedCells: 8, TotalCells: 60, CanvasHeight: 1600f),
            };
            mockRt.CurrentSnapshot = townClosedInvSnap;
            recInput.Clear();
            mode.EvaluateTick(townClosedInvSnap, world, arbiter, nav, storage, CancellationToken.None);
            Assert(mode.LastTickResult?.Intent.Kind == AgentIntentKind.UseConsumableReward
                && recInput.Actions.Any(a => a.Kind == "tap" && a.Vk == 0x49),
                $"UseConsumableReward with closed inventory must tap 'I' (0x49), got {mode.LastTickResult?.Intent.Kind}");

            var townOpenConsumableSnap = townClosedInvSnap with
            {
                InventoryUi = new Poe2Live.InventoryUiInfo(true, false, 100, 100f, 100f, 480f, 200f, [consumableSlot], OccupiedCells: 8, TotalCells: 60, CanvasHeight: 1600f),
            };
            mockRt.CurrentSnapshot = townOpenConsumableSnap;
            mockRt.ClipboardQueue.Enqueue("Item Class: Quest Items\nRarity: Normal\nGembloom Skull\n--------\nRight click to gain +30 Spirit\n");
            recInput.Clear();
            mode.EvaluateTick(townOpenConsumableSnap, world, arbiter, nav, storage, CancellationToken.None);
            Assert(recInput.Actions.Any(a => a.Kind == "click" && a.Button == MouseButton.Right),
                "UseConsumableReward must right-click permanent stat consumable (Gembloom Skull)");

            mode.EvaluateTick(townOpenConsumableSnap, world, arbiter, nav, storage, CancellationToken.None);
            Assert(!mode.Blackboard.HasPendingConsumableCheck, "UseConsumableReward must clear HasPendingConsumableCheck once all slots are inspected");

            mode.EvaluateTick(townClosedInvSnap, world, arbiter, nav, storage, CancellationToken.None);
            Assert(mode.LastTickResult?.Intent.Kind == AgentIntentKind.RunTownProgression && townProgCalls == 1 && lastTownOpts.AutoCutAndEquipGems,
                $"ReactiveMissionMode must invoke onRunTownProgression in town, calls={townProgCalls}, intent={mode.LastTickResult?.Intent.Kind}");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static void TestPersistentMemoryAndExecutionReliability()
    {
        var occ = new bool[60];
        void MarkRect(int c0, int r0, int w, int h)
        {
            for (int r = r0; r < r0 + h; r++)
                for (int c = c0; c < c0 + w; c++)
                    occ[r * 12 + c] = true;
        }

        MarkRect(0, 0, 1, 1);
        MarkRect(1, 0, 2, 2);
        MarkRect(3, 0, 2, 2);
        MarkRect(5, 0, 2, 2);
        MarkRect(7, 0, 2, 2);

        var scrollItem = new MemoryItemSnapshot(0x101, 1, 0, 0, 1, 1, "Metadata/Items/Currency/CurrencyIdentification", "知識卷軸", "CurrencyIdentification", 5, MemoryItemRarity.Normal, true, 0, 0, 0, MemoryItemFlags.Currency | MemoryItemFlags.Usable, [], []);
        var magicHelm = new MemoryItemSnapshot(0x102, 2, 1, 0, 2, 2, "Metadata/Items/Armours/Helmets/FourHelmetDex2", "毛氈便帽", "FourHelmetDex2", 1, MemoryItemRarity.Magic, true, 11, 10, 0, MemoryItemFlags.Armour | MemoryItemFlags.HasMods, [], []);
        var normalHelm = new MemoryItemSnapshot(0x103, 3, 3, 0, 2, 2, "Metadata/Items/Armours/Helmets/FourHelmetStrDex1", "邊緣之盔", "FourHelmetStrDex1", 1, MemoryItemRarity.Normal, true, 11, 5, 0, MemoryItemFlags.Armour | MemoryItemFlags.HasMods, [], []);
        var uniqueBoots = new MemoryItemSnapshot(0x104, 4, 5, 0, 2, 2, "Metadata/Items/Armours/Boots/FourBootsStr1", "粗糙脛甲", "FourBootsStr1", 1, MemoryItemRarity.Unique, true, 4, 0, 0, MemoryItemFlags.Armour | MemoryItemFlags.HasMods, [], []);
        var skullReward = new MemoryItemSnapshot(0x105, 5, 7, 0, 2, 2, "Metadata/Items/QuestItems/Gallows/Act1/SpiritDraught1", "寶石花顱骨", "QuestSpiritDraught1", 1, MemoryItemRarity.Normal, true, 0, 0, 0, MemoryItemFlags.Quest | MemoryItemFlags.Usable, [], []);

        var pinv = new PersistentInventorySnapshot(
            HasData: true,
            BagWidth: 12,
            BagHeight: 5,
            OccupiedBagCells: 17,
            TotalBagCells: 60,
            BagOccupancy: occ,
            BackpackItems: [scrollItem, magicHelm, normalHelm, uniqueBoots, skullReward],
            EquippedItems: new Dictionary<string, MemoryItemSnapshot>(StringComparer.OrdinalIgnoreCase),
            FlaskItems: Array.Empty<MemoryItemSnapshot>(),
            CursorItem: null,
            EquippedSkillGems: Array.Empty<MemoryItemSnapshot>());

        Assert(pinv.CanFitRect(2, 2), "PersistentInventory with 17/60 cells must fit 2x2");
        Assert(pinv.CountScrollsOfWisdom() == 5, $"Expected 5 scrolls, got {pinv.CountScrollsOfWisdom()}");
        Assert(pinv.GetConsumableQuestRewards().Count == 1 && pinv.GetConsumableQuestRewards()[0].DisplayName == "寶石花顱骨",
            "PersistentInventory must identify Quest+Usable permanent consumable");
        Assert(pinv.GetDisenchantableGear().Count == 1 && pinv.GetDisenchantableGear()[0].DisplayName == "毛氈便帽",
            "GetDisenchantableGear must match only Magic/Rare gear");
        Assert(pinv.GetSellableGear().Count == 2 && pinv.GetSellableGear().All(x => x.Rarity != MemoryItemRarity.Unique),
            "GetSellableGear must exclude Uniques, Currency, and Quest items");

        var steps = new List<MissionStepSpec>
        {
            new("G1_12", "Interact", TargetPattern: "CanopyRitualAltar", Milestone: "ritual_done"),
            new("G1_town", "TalkTo", TargetPattern: "Finn", Milestone: "claim_finn", DialogOption: "Reward|獎勵"),
        };
        var altar = MakeEntity(4, new Vector2(68f, 60f), Poe2Live.EntityCategory.Object, "Metadata/Terrain/Gallows/Act1/1_12/Objects/CanopyRitualAltar");
        var lbl = new Poe2Live.GroundLabelInfo(0x9100, "Metadata/Items/Currency/CurrencyAddModToRare", "Exalted Orb", 900f, 600f, 120f, 24f, 1600f);

        var kernel = new ReactiveAgentKernel { Options = AgentAutomationOptions.Default with { AutoUseConsumableRewards = false } };
        var walkBb = new AgentBlackboard();
        for (int stepIdx = 0; stepIdx < 6; stepIdx++)
        {
            var f = PerceptionProjection.Project(
                virtualMs: 1000 + stepIdx * 100,
                inGame: true,
                areaCode: "G1_12",
                areaHash: 0x8100u,
                playerGrid: new Vector2(40f + stepIdx * 2.5f, 60f),
                vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
                entities: [altar],
                groundLabels: [lbl],
                persistentInventory: pinv);
            kernel.Step(f, LayeredCostmap.Build(f, 32), walkBb, steps);
        }
        Assert(!walkBb.InventoryFullLatched && !walkBb.BlacklistedLootKeys.Any(),
            $"Moving toward loot with open PersistentInventory must NOT blacklist or falsely latch full bag, latched={walkBb.InventoryFullLatched}, bl={walkBb.BlacklistedLootKeys.Count}");

        var vClock = new VirtualClock(new DateTime(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc));
        var recInput = new TestRecordingInput();
        var mockRt = new MockClipboardRuntime(recInput, vClock);
        var dir = Path.Combine(Path.GetTempPath(), "poe2radar_mem_rel_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var storage = new ScriptStorage(Path.Combine(dir, "scripts"));
            var world = new WorldModel(vClock);
            var arbiter = new InputArbiter(recInput, vClock);
            var nav = new NavigatorService(vClock);

            var mode = new ReactiveMissionMode(
                "MemReliabilityTest",
                steps,
                kernel: new ReactiveAgentKernel
                {
                    Options = AgentAutomationOptions.Default with
                    {
                        AutoUseConsumableRewards = true,
                        AutoDisenchantInTown = true,
                        AutoSellInTown = true,
                        AutoAllocatePassives = false,
                        AutoEquipUpgrades = false,
                        AutoCutAndEquipGems = false,
                    }
                },
                clock: vClock,
                runtime: mockRt);

            var openInvUi = new Poe2Live.InventoryUiInfo(
                IsInventoryOpen: true,
                IsVendorWindowOpen: true,
                Gold: 1827,
                GridAbsX: 1884f,
                GridAbsY: 875f,
                GridWidth: 936f,
                GridHeight: 390f,
                Items: Array.Empty<Poe2Live.InventorySlotItem>(),
                OccupiedCells: 56,
                TotalCells: 60,
                CanvasHeight: 1600f);
            var finnNpc = MakeEntity(13, new Vector2(64f, 60f), Poe2Live.EntityCategory.Npc, "Metadata/NPC/Four_Act1/Finn");

            var fullOcc = new bool[60];
            Array.Fill(fullOcc, true);
            var fullPinv = pinv with { OccupiedBagCells = 60, BagOccupancy = fullOcc };
            var townVendorSnap = new ScriptGameSnapshot(
                InGame: true, IsFocused: true, AreaCode: "G1_town", AreaLevel: 1, AreaHash: 0x8200u,
                MapVisible: false, PlayerGrid: new Vector2(60f, 60f), PlayerWorld: default,
                PlayerName: "Test", PlayerLevel: 10, Vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
                Entities: [finnNpc], Landmarks: Array.Empty<Poe2Live.Landmark>(), Terrain: null,
                ExploredCount: 0, IsCellExplored: static (_, _) => false, CameraMatrix: null,
                WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080,
                InventoryUi: openInvUi,
                PersistentInventory: fullPinv);

            recInput.Clear();
            mode.EvaluateTick(townVendorSnap, world, arbiter, nav, storage, CancellationToken.None);
            Assert(mode.LastTickResult?.Intent.Kind == AgentIntentKind.DisenchantBagItems,
                $"Expected memory-backed DisenchantBagItems, got {mode.LastTickResult?.Intent.Kind}");
            Assert(!recInput.Actions.Any(a => a.Kind == "tap" && a.Vk == 0x43),
                "Memory-backed DisenchantBagItems must NOT press Ctrl+C");
            Assert(recInput.Actions.Count(a => a.Kind == "click" && a.Button == MouseButton.Left) == 1,
                "Memory-backed DisenchantBagItems must Ctrl+Click the Magic helm directly");

            var openBagNoVendor = openInvUi with { IsVendorWindowOpen = false };
            var consumeSnap = townVendorSnap with { InventoryUi = openBagNoVendor, PersistentInventory = pinv };
            recInput.Clear();
            mode.EvaluateTick(consumeSnap, world, arbiter, nav, storage, CancellationToken.None);
            Assert(mode.LastTickResult?.Intent.Kind == AgentIntentKind.UseConsumableReward,
                $"Memory-detected Gembloom Skull must trigger UseConsumableReward, got {mode.LastTickResult?.Intent.Kind}");
            Assert(!recInput.Actions.Any(a => a.Kind == "tap" && a.Vk == 0x43),
                "Memory-backed UseConsumableReward must NOT press Ctrl+C");
            Assert(recInput.Actions.Any(a => a.Kind == "click" && a.Button == MouseButton.Right),
                "Memory-backed UseConsumableReward must Right-Click Gembloom Skull directly");

            var noRewardPinv = pinv with { BackpackItems = [scrollItem, magicHelm] };
            var dialogSnap = consumeSnap with
            {
                InventoryUi = openBagNoVendor with { IsInventoryOpen = false },
                PersistentInventory = noRewardPinv,
                NpcDialog = new Poe2Live.NpcDialogInfo(
                    IsOpen: true,
                    Title: "Finn",
                    Options: [new Poe2Live.UiNode(0x555, "領取獎勵", 400f, 300f, 200f, 40f, true, 1)],
                    CanvasWidth: 2560f,
                    CanvasHeight: 1600f),
            };
            recInput.Clear();
            mode.EvaluateTick(dialogSnap, world, arbiter, nav, storage, CancellationToken.None);
            Assert(!recInput.Actions.Any(a => a.Kind == "tap" && a.Vk == 0x1B),
                "SelectDialogOption must NOT press Escape on the exact same tick as clicking a dialog option");
            Assert(!mode.Blackboard.CompletedMilestones.Contains("claim_finn"),
                "SelectDialogOption must wait for dialog transition or reward window before completing milestone");

            var rewardBtn = new Poe2Live.UiRect(600f, 500f, 120f, 120f);
            var rewardModalSnap = dialogSnap with
            {
                NpcDialog = Poe2Live.NpcDialogInfo.Closed,
                ModalOverlay = new Poe2Live.ModalOverlayInfo(
                    IsOpen: true,
                    PanelName: "獎勵",
                    Kind: "QuestReward",
                    RootChildIndex: 67,
                    CanvasHeight: 1600f,
                    ActionButton: rewardBtn,
                    ActionButtonText: "QuestRewardItem"),
            };
            recInput.Clear();
            mode.EvaluateTick(rewardModalSnap, world, arbiter, nav, storage, CancellationToken.None);
            Assert(mode.LastTickResult?.Intent.Kind == AgentIntentKind.ClaimQuestReward,
                $"Open QuestReward panel must emit ClaimQuestReward, got {mode.LastTickResult?.Intent.Kind}");
            Assert(recInput.Actions.Any(a => a.Kind == "click" && a.Button == MouseButton.Left)
                && !recInput.Actions.Any(a => a.Kind == "tap" && a.Vk == 0x1B),
                "ClaimQuestReward must click the reward button instead of pressing Escape");

            var lifeFlaskFull = new MemoryItemSnapshot(0x201, 0, 0, 0, 1, 2, "Metadata/Items/Flasks/FourFlaskLife3", "良質生命藥劑", "FourFlaskLife3", 1, MemoryItemRarity.Normal, true, 12, 10, 0, MemoryItemFlags.Flask, [], [], CurrentCharges: 70, MaxCharges: 70, ChargesPerUse: 10);
            var lifeFlaskEmpty = lifeFlaskFull with { CurrentCharges = 5 };
            var manaFlaskFull = new MemoryItemSnapshot(0x202, 1, 1, 0, 1, 2, "Metadata/Items/Flasks/FourFlaskMana1", "低階魔力藥劑", "FourFlaskMana1", 1, MemoryItemRarity.Normal, true, 1, 1, 0, MemoryItemFlags.Flask, [], [], CurrentCharges: 60, MaxCharges: 60, ChargesPerUse: 10);
            var pinvWithFlasks = pinv with { FlaskItems = [lifeFlaskFull, manaFlaskFull] };
            var pinvEmptyLife = pinv with { FlaskItems = [lifeFlaskEmpty, manaFlaskFull] };
            Assert(pinvWithFlasks.LifeFlaskUsesRemaining == 7 && pinvWithFlasks.ManaFlaskUsesRemaining == 6 && pinvWithFlasks.HasUsableLifeFlask && !pinvEmptyLife.HasUsableLifeFlask,
                "PersistentInventorySnapshot must compute exact live Flask uses from ChargesComponent");

            var charMem = new CharacterMemorySnapshot(
                HasData: true,
                Name: "哈狗大帅",
                Level: 14,
                Strength: 7,
                Dexterity: 7,
                Intelligence: 68,
                MaxLife: 198,
                MaxMana: 222,
                MaxEnergyShield: 117,
                MaxSpirit: 100,
                FireResistance: 18,
                ColdResistance: 19,
                LightningResistance: 8,
                ChaosResistance: 0,
                ArmourRating: 52,
                EstimatedPhysReductionPct: 26,
                EvasionPct: 2,
                BlockChancePct: 10,
                ActiveBuffs:
                [
                    new MemoryBuffSnapshot("minion_reserve_buff", 0f, 0f, 1, true),
                    new MemoryBuffSnapshot("flask_effect_life", 4f, 2.5f, 1, false),
                    new MemoryBuffSnapshot("poison", 3f, 1.2f, 2, false),
                ],
                QuestFlagBitset: [0b0000_0101, 0b0000_0010],
                WaypointBitset: [0b0000_1001],
                RawStats: new Dictionary<int, int>
                {
                    [Poe2.KnownStatIds.CharacterLevel] = 14,
                    [Poe2.KnownStatIds.Intelligence] = 68,
                    [Poe2.KnownStatIds.MaxSpirit] = 100,
                },
                DeployedObjectCount: 2,
                ActiveActionSkills: ["GenericProjectileSpell", "SummonSkeleton", "Contagion"],
                ActorSkills:
                [
                    new MemoryActorSkillSnapshot(0x8604, "SummonSkeletalArsonistsPlayer", "SummonSkeleton", 4, 0),
                    new MemoryActorSkillSnapshot(0x8602, "ContagionPlayer", "Contagion", 3, 0),
                    new MemoryActorSkillSnapshot(0x8606, "EssenceDrainPlayer", "Siphon", 5, 700),
                ],
                DeployedObjects:
                [
                    new MemoryDeployedObjectSnapshot(0x8604, "SummonSkeletalArsonistsPlayer", 0x2AD6, 3),
                    new MemoryDeployedObjectSnapshot(0x8604, "SummonSkeletalArsonistsPlayer", 0x2AD6, 4),
                ]);

            Assert(charMem.FindSkillById(0x8604)?.GrantedEffectId == "SummonSkeletalArsonistsPlayer"
                && charMem.FindSkillByName("EssenceDrain")?.CastTimeMs == 700,
                "CharacterMemorySnapshot ActorSkills lookup helpers must match decoded skill ids and names");

            Assert(charMem.IsLifeFlaskActive && !charMem.IsManaFlaskActive && charMem.HasDangerousAilment,
                "CharacterMemorySnapshot buff flags must detect life flask and poison ailment");
            Assert(charMem.CountBuffsMatching("minion_reserve") == 1
                && charMem.CompletedQuestFlagBitsCount == 3
                && charMem.UnlockedWaypointBitsCount == 2
                && charMem.HasQuestFlagBit(0) && charMem.HasQuestFlagBit(2) && charMem.HasQuestFlagBit(9) && !charMem.HasQuestFlagBit(1)
                && charMem.HasWaypointBit(0) && charMem.HasWaypointBit(3) && !charMem.HasWaypointBit(2)
                && charMem.GetStat(Poe2.KnownStatIds.MaxSpirit) == 100,
                "CharacterMemorySnapshot bitset and stat helpers must match exact bit positions");

            var flaskKernel = new ReactiveAgentKernel();
            var flaskBb = new AgentBlackboard();
            var activeFlaskFrame = PerceptionProjection.Project(
                virtualMs: 5000, inGame: true, areaCode: "G1_5", areaHash: 0x8205u,
                playerGrid: new Vector2(50f, 50f),
                vitals: new Poe2Live.Vitals(95, 200, 100, 100, 0, 0),
                entities: Array.Empty<Poe2Live.EntityDot>(),
                characterMemory: charMem);
            Assert(activeFlaskFrame.IsLifeFlaskActive && activeFlaskFrame.HasDangerousAilment,
                "PerceptionProjection must surface CharacterMemory buff flags on AgentFrame");
            var suppressedTick = flaskKernel.Step(activeFlaskFrame, LayeredCostmap.Build(activeFlaskFrame), flaskBb);
            Assert(suppressedTick.Intent.Kind != AgentIntentKind.UseLifeFlask,
                $"Active flask_effect_life buff at 47.5% HP must suppress redundant UseLifeFlask, got {suppressedTick.Intent.Kind}");

            var panicFrame = activeFlaskFrame with { VirtualMs = 6500, HpPct = 30f };
            var panicTick = flaskKernel.Step(panicFrame, LayeredCostmap.Build(panicFrame), flaskBb);
            Assert(panicTick.Intent.Kind == AgentIntentKind.UseLifeFlask,
                $"Emergency <=35% HP must still trigger UseLifeFlask even while buff is active, got {panicTick.Intent.Kind}");

            var emptyFlaskFrame = PerceptionProjection.Project(
                virtualMs: 8500, inGame: true, areaCode: "G1_5", areaHash: 0x8205u,
                playerGrid: new Vector2(50f, 50f),
                vitals: new Poe2Live.Vitals(40, 200, 100, 100, 0, 0),
                entities: Array.Empty<Poe2Live.EntityDot>(),
                persistentInventory: pinvEmptyLife,
                characterMemory: charMem);
            Assert(!emptyFlaskFrame.HasUsableLifeFlask && emptyFlaskFrame.DeployedObjectCount == 2,
                "PerceptionProjection must surface empty flask status and deployed object count");
            var emptyFlaskTick = flaskKernel.Step(emptyFlaskFrame, LayeredCostmap.Build(emptyFlaskFrame), flaskBb);
            Assert(emptyFlaskTick.Intent.Kind != AgentIntentKind.UseLifeFlask,
                $"0-charge life flask must NOT emit UseLifeFlask even at 20% HP, got {emptyFlaskTick.Intent.Kind}");

            var divineGroundItem = new MemoryItemSnapshot(
                EntityAddress: 0x3333, ServerSlotId: 0, Col: 0, Row: 0, CellsW: 1, CellsH: 1,
                Metadata: "Metadata/Items/Currency/CurrencyModValues",
                DisplayName: "神聖石",
                BaseId: "CurrencyModValues",
                StackSize: 1, Rarity: MemoryItemRarity.Normal, IsIdentified: true,
                ItemLevel: 14, RequiredLevel: 0, GemLevel: 0,
                Flags: MemoryItemFlags.Currency,
                ImplicitMods: Array.Empty<MemoryItemMod>(),
                ExplicitMods: Array.Empty<MemoryItemMod>());
            var groundWorldEntity = new Poe2Live.EntityDot(
                991, 0x9910, new Vector2(54f, 50f), default,
                Poe2Live.EntityCategory.Loot, "Metadata/MiscellaneousObjects/WorldItem",
                0, 0, false, 0, Poe2Live.Rarity.NonMonster, false,
                GroundItem: divineGroundItem);
            var lootFrame = PerceptionProjection.Project(
                virtualMs: 7000, inGame: true, areaCode: "G1_5", areaHash: 0x8205u,
                playerGrid: new Vector2(50f, 50f),
                vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
                entities: [groundWorldEntity],
                lootFilter: new AgentLootFilter(Enabled: true, Currency: false, Whitelist: ["神聖石"]));
            Assert(lootFrame.LootItems.Count == 1
                && lootFrame.LootItems[0].Label == "神聖石"
                && lootFrame.LootItems[0].Metadata == "Metadata/Items/Currency/CurrencyModValues",
                $"WorldItem.GroundItem must project real item display name & metadata for whitelist matching, got count={lootFrame.LootItems.Count}");

            var blacklistedLootFrame = PerceptionProjection.Project(
                virtualMs: 7100, inGame: true, areaCode: "G1_5", areaHash: 0x8205u,
                playerGrid: new Vector2(50f, 50f),
                vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
                entities: [groundWorldEntity],
                lootFilter: new AgentLootFilter(Enabled: true, Currency: true, Blacklist: ["CurrencyModValues"]));
            Assert(blacklistedLootFrame.LootItems.Count == 0,
                "WorldItem.GroundItem BaseId blacklist must filter out matching ground items");

            var hub = CombatConfigHub.CreateIsolated(dir);
            var buildProfile = hub.Builds.ListProfiles().First();
            var liveCharSnap = townVendorSnap with { PlayerLevel = 14, CharacterMemory = charMem };
            var synthesizedChar = AutoProgressionPlugin.BuildCharacterState(buildProfile, imported: null, liveCharSnap);
            Assert(synthesizedChar.DataSource == "live_memory"
                && synthesizedChar.BaseAttributes.Intelligence == 68
                && synthesizedChar.SpiritMax == 100
                && synthesizedChar.Level == 14,
                $"AutoProgressionPlugin.BuildCharacterState must hydrate live attributes & Spirit when imported is null, got int={synthesizedChar.BaseAttributes.Intelligence} spirit={synthesizedChar.SpiritMax}");

            var importedChar = new CharacterState
            {
                Name = "OldName",
                ProfileId = buildProfile.Id,
                ClassName = buildProfile.ClassName,
                Level = 10,
                BaseAttributes = new AttributeSet(7, 7, 15),
                SpiritMax = 0,
                EquippedItems = new Dictionary<EquipmentSlot, EquipmentItem>
                {
                    [EquipmentSlot.MainHand] = new EquipmentItem
                    {
                        Name = "Test Sceptre",
                        Slot = EquipmentSlot.MainHand,
                        Stats = new StatBlock { Intelligence = 20, Spirit = 30 },
                    }
                },
            };
            var hydratedImported = AutoProgressionPlugin.BuildCharacterState(buildProfile, importedChar, liveCharSnap);
            var hydratedComputed = StatCalculator.Compute(buildProfile, hydratedImported);
            Assert(hydratedComputed.Attributes.Intelligence == 68 && hydratedComputed.SpiritMax == 100,
                $"Hydrating imported CharacterState with live memory must not double-count gear stats, got int={hydratedComputed.Attributes.Intelligence} spirit={hydratedComputed.SpiritMax}");

            int port;
            using (var probe = new TcpListener(IPAddress.Loopback, 0))
            {
                probe.Start();
                port = ((IPEndPoint)probe.LocalEndpoint).Port;
            }
            var settings = RadarSettings.Load(Path.Combine(dir, "radar_settings.json"));
            var watched = new WatchedEntities(Path.Combine(dir, "watched.json"));
            var pathing = new PathingTargets(Path.Combine(dir, "pathing.json"));
            var autoRules = new AutoRuleEngine(Path.Combine(dir, "auto_rules.json"));
            var ratio = Poe2.WorldToGridRatio;
            var bossDebuffedEntity = new Poe2Live.EntityDot(
                992, 0x9920, new Vector2(68f, 50f), new Vector3 { X = 68f * ratio, Y = 50f * ratio },
                Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Bosses/TestBoss",
                500, 1000, false, 0, Poe2Live.Rarity.Unique, false,
                IsBoss: true, IsTargetable: true,
                Buffs:
                [
                    new MemoryBuffSnapshot("frozen", 3f, 2.0f, 1, false),
                    new MemoryBuffSnapshot("contagion", 6f, 4.0f, 1, false),
                ]);
            var friendlyArsonist = new Poe2Live.EntityDot(
                993, 0x9930, new Vector2(62f, 50f), default,
                Poe2Live.EntityCategory.Monster, "Metadata/Monsters/RaisedSkeletons/Arsonist",
                100, 100, false, 1, Poe2Live.Rarity.Normal, false);
            var nearbyCorpse = new Poe2Live.EntityDot(
                994, 0x9940, new Vector2(56f, 50f), default,
                Poe2Live.EntityCategory.Monster, "Metadata/Monsters/Zombies/Zombie",
                0, 100, false, 0, Poe2Live.Rarity.Normal, false);

            Assert(bossDebuffedEntity.IsFrozen
                && bossDebuffedEntity.HasContagion
                && bossDebuffedEntity.HasActiveBuffWithMinRemaining("contagion", 1.2f)
                && !bossDebuffedEntity.HasCurse,
                "EntityDot.Buffs helpers must decode live Boss debuff flags and remaining time");

            var debuffedBossFrame = PerceptionProjection.Project(
                virtualMs: 7200, inGame: true, areaCode: "G1_5", areaHash: 0x8205u,
                playerGrid: new Vector2(50f, 50f),
                vitals: new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
                entities: [bossDebuffedEntity, friendlyArsonist, nearbyCorpse]);
            Assert(debuffedBossFrame.Bosses.Count == 1
                && debuffedBossFrame.Bosses[0].IsFrozen
                && debuffedBossFrame.Bosses[0].HasContagion,
                "PerceptionProjection must project EntityDot.Buffs onto ProjectedActor");

            var liveMinions = RadarApp.BuildLiveMinionSnapshot(
                charMem, [bossDebuffedEntity, friendlyArsonist, nearbyCorpse], new Vector2(50f, 50f), "哈狗大帅");
            Assert(liveMinions is { OwnerVerified: true, ObservationState: "Verified", ActivePersistentCount: 2, CorpsesNearby: 1, MinionsActivelyAttacking: true }
                && liveMinions.Units is { Count: 1 }
                && liveMinions.Units[0].SkillId == "SummonSkeletalArsonistsPlayer",
                "RadarApp.BuildLiveMinionSnapshot must build OwnerVerified MinionSnapshotInfo from DeployedObjects and awake entities");

            var stateWithInv = RadarState.Empty with
            {
                InGame = true,
                AreaCode = "G1_town",
                Entities = [groundWorldEntity, bossDebuffedEntity],
                PersistentInventory = pinvWithFlasks,
                CharacterMemory = charMem,
            };
            using var api = new ApiServer(() => stateWithInv, watched, settings, pathing, autoRules, port: port, combatHub: hub);
            api.Start();
            using var http = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}") };
            var memJson = http.GetStringAsync("/api/memory/inventory").GetAwaiter().GetResult();
            using var memDoc = JsonDocument.Parse(memJson);
            var root = memDoc.RootElement;
            Assert(root.GetProperty("ok").GetBoolean()
                && root.GetProperty("hasData").GetBoolean()
                && root.GetProperty("occupiedBagCells").GetInt32() == 17
                && root.GetProperty("scrollsOfWisdom").GetInt32() == 5
                && root.GetProperty("lifeFlaskUsesRemaining").GetInt32() == 7
                && root.GetProperty("manaFlaskUsesRemaining").GetInt32() == 6
                && root.GetProperty("consumableQuestRewards").GetArrayLength() == 1,
                $"GET /api/memory/inventory must expose live memory inventory summary, got {memJson}");

            var charJson = http.GetStringAsync("/api/memory/character").GetAwaiter().GetResult();
            using var charDoc = JsonDocument.Parse(charJson);
            var charRoot = charDoc.RootElement;
            Assert(charRoot.GetProperty("ok").GetBoolean()
                && charRoot.GetProperty("hasData").GetBoolean()
                && charRoot.GetProperty("intelligence").GetInt32() == 68
                && charRoot.GetProperty("maxSpirit").GetInt32() == 100
                && charRoot.GetProperty("isLifeFlaskActive").GetBoolean()
                && charRoot.GetProperty("deployedObjectCount").GetInt32() == 2
                && charRoot.GetProperty("activeActionSkills").GetArrayLength() == 3
                && charRoot.GetProperty("actorSkills").GetArrayLength() == 3
                && charRoot.GetProperty("deployedObjects").GetArrayLength() == 2
                && charRoot.GetProperty("deployedObjects")[0].GetProperty("skillName").GetString() == "SummonSkeletalArsonistsPlayer"
                && charRoot.GetProperty("waypointBits").GetInt32() == 2,
                $"GET /api/memory/character must expose live stats, buffs, actorSkills & deployedObjects, got {charJson}");

            var entitiesJson = http.GetStringAsync("/entities").GetAwaiter().GetResult();
            using var entitiesDoc = JsonDocument.Parse(entitiesJson);
            var bossJson = entitiesDoc.RootElement.EnumerateArray().First(el => el.GetProperty("id").GetUInt32() == 992u);
            Assert(bossJson.GetProperty("isFrozen").GetBoolean()
                && bossJson.GetProperty("buffs").GetArrayLength() == 2,
                $"GET /entities must expose Boss debuffs and isFrozen, got {entitiesJson}");

            var snapJson = http.GetStringAsync("/api/memory/snapshot").GetAwaiter().GetResult();
            using var snapDoc = JsonDocument.Parse(snapJson);
            var snapRoot = snapDoc.RootElement;
            Assert(snapRoot.GetProperty("ok").GetBoolean()
                && snapRoot.GetProperty("character").GetProperty("maxSpirit").GetInt32() == 100
                && snapRoot.GetProperty("inventory").GetProperty("occupiedBagCells").GetInt32() == 17
                && snapRoot.GetProperty("groundItems").GetArrayLength() == 1
                && snapRoot.GetProperty("groundItems")[0].GetProperty("item").GetProperty("displayName").GetString() == "神聖石",
                $"GET /api/memory/snapshot must combine character, inventory, and groundItems, got {snapJson}");

            var closedInvSnap = liveCharSnap with
            {
                InventoryUi = Poe2Live.InventoryUiInfo.Empty,
                PersistentInventory = fullPinv with { FlaskItems = [lifeFlaskFull, manaFlaskFull] },
                Entities = [groundWorldEntity],
            };
            mockRt.CurrentSnapshot = closedInvSnap;
            var jsHost = new ScriptHostApi(mockRt, storage, _ => { }, _ => { }, dryRun: true, CancellationToken.None, combatHub: hub);
            Assert(jsHost.Loot.isInventoryFull(), "LootApi.isInventoryFull must detect full bag via PersistentInventory even when UI is closed");
            var jsGround = jsHost.Loot.findGroundItems(new Dictionary<string, object?> { ["maxDist"] = 50.0 });
            Assert(jsGround.Length == 1, $"LootApi.findGroundItems must surface decoded EntityDot.GroundItem, got {jsGround.Length}");
            Assert(jsHost.Player.isLifeFlaskActive()
                && jsHost.Player.hasDangerousAilment()
                && jsHost.Player.deployedObjects() == 2
                && jsHost.Player.hasBuff("minion_reserve")
                && jsHost.Player.skills().Length == 3
                && jsHost.Player.deployedMinions().Length == 2,
                "PlayerApi must expose live CharacterMemory buff, skills and deployed minions to JS scripts");

            var combatSvc = new UnifiedCombatService(hub, vClock);
            hub.SetLiveSkillBarRotation(
            [
                new CombatSkillRule { Key = "E", Name = "Cold Snap", Role = "burst", Priority = 105, MaxRange = 45f, SynergyGroup = "freeze_payoff", SynergyRole = "Payoff", RequiresTargetFrozen = true },
                new CombatSkillRule { Key = "Q", Name = "Contagion", Role = "debuff", Priority = 100, MaxRange = 45f, SynergyGroup = "contagion_ed", SynergyRole = "Setup" },
                new CombatSkillRule { Key = "W", Name = "Essence Drain", Role = "primary", Priority = 90, MaxRange = 45f, SynergyGroup = "contagion_ed", SynergyRole = "Trigger" },
            ], "test-debuff-bar");
            var combatSession = new CombatSessionState(1, vClock);
            var combatArbiter = new InputArbiter(recInput, vClock);
            var combatWorld = new WorldModel();
            var combatSpec = new CombatEngagementSpec(
                Caller: "test82", IsBossEncounter: true, LockedTargetId: 992, TargetPattern: "TestBoss",
                EngageRadius: 60f, AllowChase: false, OverrideMinRange: 8f, OverrideMaxRange: 40f);
            var walkable = new byte[120 * 120];
            Array.Fill(walkable, (byte)1);
            var combatTerrain = new Poe2Live.TerrainData(walkable, 120, 120);
            var camMatrix = new float[16];
            camMatrix[0] = 0.0005f;
            camMatrix[5] = 0.0005f;
            camMatrix[15] = 1f;
            var frozenBossSnap = new ScriptGameSnapshot(
                InGame: true, IsFocused: true, AreaCode: "G1_5", AreaLevel: 14, AreaHash: 0x8205u, MapVisible: false,
                PlayerGrid: new Vector2(50f, 50f), PlayerWorld: new Vector3 { X = 50f * ratio, Y = 50f * ratio },
                PlayerName: "哈狗大帅", PlayerLevel: 14,
                Vitals: new Poe2Live.Vitals(200, 200, 200, 200, 0, 0),
                Entities: [bossDebuffedEntity],
                Landmarks: Array.Empty<Poe2Live.Landmark>(),
                Terrain: combatTerrain,
                ExploredCount: 100, IsCellExplored: static (_, _) => true,
                CameraMatrix: camMatrix, WindowX: 0, WindowY: 0, WindowWidth: 1920, WindowHeight: 1080,
                CapturedAtUtc: vClock.UtcNow, Minions: liveMinions, CharacterMemory: charMem);
            mockRt.CurrentSnapshot = frozenBossSnap;
            var frozenTick = combatSvc.EvaluateSingleTick(
                frozenBossSnap, combatWorld, combatArbiter, combatSpec, combatSession, mockRt,
                dryRun: true, disableAutoFlask: true, CancellationToken.None);
            Assert(frozenTick.Handled && string.Equals(frozenTick.Trace.ChosenKey, "E", StringComparison.OrdinalIgnoreCase),
                $"Frozen Boss must unlock RequiresTargetFrozen Payoff skill E, got kind={frozenTick.Kind} key={frozenTick.Trace.ChosenKey} reason={frozenTick.Trace.ChosenReason}");

            var contagionOnlyBoss = bossDebuffedEntity with
            {
                Buffs = [new MemoryBuffSnapshot("contagion", 6f, 4.0f, 1, false)],
            };
            var contagionBossSnap = frozenBossSnap with { Entities = [contagionOnlyBoss], CapturedAtUtc = vClock.UtcNow };
            mockRt.CurrentSnapshot = contagionBossSnap;
            var edTick = combatSvc.EvaluateSingleTick(
                contagionBossSnap, combatWorld, combatArbiter, combatSpec, new CombatSessionState(2, vClock), mockRt,
                dryRun: true, disableAutoFlask: true, CancellationToken.None);
            Assert(edTick.Handled && string.Equals(edTick.Trace.ChosenKey, "W", StringComparison.OrdinalIgnoreCase),
                $"Active Contagion debuff on Boss must skip redundant Contagion(Q) & locked Cold Snap(E) and cast Essence Drain(W), got kind={edTick.Kind} key={edTick.Trace.ChosenKey} reason={edTick.Trace.ChosenReason}");

            var opsStateJson = http.GetStringAsync("/api/ops/state").GetAwaiter().GetResult();
            using var opsDoc = JsonDocument.Parse(opsStateJson);
            var opsRoot = opsDoc.RootElement;
            Assert(opsRoot.GetProperty("ok").GetBoolean()
                && opsRoot.GetProperty("hasPersistentInventory").GetBoolean()
                && opsRoot.GetProperty("actorSkills").GetArrayLength() == 3,
                $"GET /api/ops/state must expose live memory ops snapshot, got {opsStateJson}");

            TestMemoryVerifiedUiOpsTransactions(vClock);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static void TestMemoryVerifiedUiOpsTransactions(VirtualClock vClock)
    {
        var newHelm = new MemoryItemSnapshot(
            0x5101, 1, 2, 0, 2, 2, "Metadata/Items/Armours/Helmets/HelmetInt2", "靈魂頭冠", "HelmetInt2",
            1, MemoryItemRarity.Rare, true, 14, 10, 0, MemoryItemFlags.Armour,
            Array.Empty<MemoryItemMod>(), Array.Empty<MemoryItemMod>());
        var oldHelm = new MemoryItemSnapshot(
            0x5100, 2, 0, 0, 2, 2, "Metadata/Items/Armours/Helmets/HelmetInt1", "舊頭盔", "HelmetInt1",
            1, MemoryItemRarity.Magic, true, 8, 6, 0, MemoryItemFlags.Armour,
            Array.Empty<MemoryItemMod>(), Array.Empty<MemoryItemMod>());
        var rejectedChest = new MemoryItemSnapshot(
            0x5102, 3, 4, 0, 2, 3, "Metadata/Items/Armours/BodyArmours/BodyStr9", "高需求胸甲", "BodyStr9",
            1, MemoryItemRarity.Rare, true, 50, 50, 0, MemoryItemFlags.Armour,
            Array.Empty<MemoryItemMod>(), Array.Empty<MemoryItemMod>());
        var cutSkillGem = new MemoryItemSnapshot(
            0x5201, 4, 0, 1, 1, 1, "Metadata/Items/Gems/SkillGemContagion", "瘟疫", "SkillGemContagion",
            1, MemoryItemRarity.Normal, true, 1, 1, 3, MemoryItemFlags.SkillGem,
            Array.Empty<MemoryItemMod>(), Array.Empty<MemoryItemMod>());
        var cutSupportGem = new MemoryItemSnapshot(
            0x5202, 5, 1, 1, 1, 1, "Metadata/Items/Gems/SupportGemSwiftAffliction", "極速苦痛", "SupportGemSwiftAffliction",
            1, MemoryItemRarity.Normal, true, 1, 1, 1, MemoryItemFlags.SkillGem,
            Array.Empty<MemoryItemMod>(), Array.Empty<MemoryItemMod>());
        var uncutSkillGem = new MemoryItemSnapshot(
            0x5203, 6, 7, 0, 1, 1, "Metadata/Items/Gems/SkillGemUncut", "未切割的技能寶石", "SkillGemUncut",
            1, MemoryItemRarity.Normal, true, 5, 1, 5, MemoryItemFlags.SkillGem,
            Array.Empty<MemoryItemMod>(), Array.Empty<MemoryItemMod>());

        Assert(newHelm.InferredEquipmentSlot == "Helm"
            && rejectedChest.InferredEquipmentSlot == "BodyArmour"
            && uncutSkillGem.IsUncutSkillGem
            && cutSupportGem.IsCutGem && cutSupportGem.IsSupportGem,
            "MemoryItemSnapshot gem and equipment-slot classifiers must match metadata paths");

        var bagItems = new List<MemoryItemSnapshot> { newHelm, rejectedChest, cutSkillGem, cutSupportGem, uncutSkillGem };
        var equippedMap = new Dictionary<string, MemoryItemSnapshot>(StringComparer.OrdinalIgnoreCase)
        {
            ["Helm"] = oldHelm,
        };
        var equippedGems = new List<MemoryItemSnapshot>();
        MemoryItemSnapshot? cursorItem = null;
        bool invOpen = false;
        bool skillsOpen = false;
        bool gemCutOpen = false;
        bool gemCardSelected = false;
        bool pickerOpen = false;
        bool supportSocketOccupied = false;
        string qIcon = "Art/2DArt/SkillIcons/ChaosBoltWeaponSkill.dds";

        var equipRects = new Dictionary<string, Poe2Live.EquipmentSlotRect>(StringComparer.OrdinalIgnoreCase)
        {
            ["Helm"] = new("Helm", 2100f, 220f, 156f, 156f, true),
            ["BodyArmour"] = new("BodyArmour", 2100f, 410f, 156f, 234f, false),
        };

        ScriptGameSnapshot BuildSnap()
        {
            var occ = new bool[60];
            int occCount = 0;
            foreach (var it in bagItems)
            {
                for (int dc = 0; dc < it.CellsW; dc++)
                {
                    for (int dr = 0; dr < it.CellsH; dr++)
                    {
                        int idx = (it.Row + dr) * 12 + (it.Col + dc);
                        if (idx >= 0 && idx < 60 && !occ[idx]) { occ[idx] = true; occCount++; }
                    }
                }
            }
            var pinv = new PersistentInventorySnapshot(
                true, 12, 5, occCount, 60, occ,
                bagItems.ToArray(),
                new Dictionary<string, MemoryItemSnapshot>(equippedMap, StringComparer.OrdinalIgnoreCase),
                Array.Empty<MemoryItemSnapshot>(),
                cursorItem,
                equippedGems.ToArray());
            var invUi = new Poe2Live.InventoryUiInfo(
                invOpen, false, 1000, 1800f, 800f, 960f, 400f,
                Array.Empty<Poe2Live.InventorySlotItem>(), occCount, 60, 1600f,
                EquipmentSlots: equipRects,
                HasCursorItem: cursorItem is not null,
                CursorItemCellsW: cursorItem?.CellsW ?? 0,
                CursorItemCellsH: cursorItem?.CellsH ?? 0);
            var skillsPanel = new Poe2Live.SkillsPanelUiInfo(
                skillsOpen, 40, 100, 1, 5, 1, 5, 2, 10,
                Rows:
                [
                    new Poe2Live.SkillPanelRowInfo(
                        0, "瘟疫", 3, "", false, false, 0, null, null,
                        new Poe2Live.UiRect(160f, 360f, 70f, 70f),
                        [new Poe2Live.SupportSocketUiInfo(0, new Poe2Live.UiRect(260f, 360f, 56f, 56f), supportSocketOccupied)])
                ],
                EmptySkillGemSlots: [new Poe2Live.UiRect(160f, 500f, 70f, 70f)],
                CanvasHeight: 1600f);
            var skillBar = new Poe2Live.SkillBarUiInfo(
                Slots:
                [
                    new Poe2Live.SkillBarSlotInfo(0, "LMB", new Poe2Live.UiRect(1800f, 1460f, 64f, 64f), "", false),
                    new Poe2Live.SkillBarSlotInfo(1, "MMB", new Poe2Live.UiRect(1870f, 1460f, 64f, 64f), "", false),
                    new Poe2Live.SkillBarSlotInfo(2, "RMB", new Poe2Live.UiRect(1940f, 1460f, 64f, 64f), "", false),
                    new Poe2Live.SkillBarSlotInfo(3, "Q", new Poe2Live.UiRect(2020f, 1460f, 64f, 64f), qIcon, true),
                ],
                IsPickerOpen: pickerOpen,
                PickerTiles: pickerOpen
                    ? [new Poe2Live.SkillPickerTileInfo("Skills", new Poe2Live.UiRect(2020f, 1200f, 64f, 64f), "Art/2DArt/SkillIcons/EssenceDrain.dds", false)]
                    : Array.Empty<Poe2Live.SkillPickerTileInfo>(),
                CanvasHeight: 1600f);
            var gemCut = new Poe2Live.GemCuttingUiInfo(
                gemCutOpen, 57, "Skill",
                new Poe2Live.UiRect(200f, 160f, 300f, 44f),
                null, null,
                gemCardSelected ? new Poe2Live.UiRect(400f, 920f, 180f, 56f) : null,
                gemCutOpen ? [new Poe2Live.GemCutCardInfo(3, "精華吸取", new Poe2Live.UiRect(320f, 420f, 260f, 100f), gemCardSelected, false)] : Array.Empty<Poe2Live.GemCutCardInfo>(),
                1600f);
            var progUi = new Poe2Live.ProgressionUiInfo(
                false, false, 0, 0, skillsOpen, gemCutOpen,
                CanvasHeight: 1600f, SkillsPanel: skillsPanel, SkillBar: skillBar, GemCutting: gemCut);
            return new ScriptGameSnapshot(
                true, true, "G1_town", 14, 0x8200u, false, new Vector2(50f, 50f), default,
                "哈狗大帅", 14, new Poe2Live.Vitals(200, 200, 200, 200, 0, 0),
                Array.Empty<Poe2Live.EntityDot>(), Array.Empty<Poe2Live.Landmark>(),
                null, 0, static (_, _) => false, null, 0, 0, 2844, 1600,
                ProgressionUi: progUi, InventoryUi: invUi, PersistentInventory: pinv);
        }

        var simInput = new TestRecordingInput();
        var simRt = new MockClipboardRuntime(simInput, vClock);
        simRt.CurrentSnapshot = BuildSnap();

        bool InRect(int x, int y, float rx, float ry, float rw, float rh)
            => x >= rx - 6 && x <= rx + rw + 6 && y >= ry - 6 && y <= ry + rh + 6;

        simInput.OnTap = vk =>
        {
            if (vk == 0x49) invOpen = !invOpen;
            else if (vk == 0x47) skillsOpen = !skillsOpen;
            else if (vk == 0x1B) { invOpen = false; skillsOpen = false; gemCutOpen = false; pickerOpen = false; }
            simRt.CurrentSnapshot = BuildSnap();
        };

        simInput.OnClick = (btn, x, y) =>
        {
            if (btn == MouseButton.Right && invOpen && x >= 1800 && x <= 2760 && y >= 800 && y <= 1200)
            {
                int c = Math.Clamp((x - 1800) / 80, 0, 11);
                int r = Math.Clamp((y - 800) / 80, 0, 4);
                var hit = bagItems.FirstOrDefault(it => c >= it.Col && c < it.Col + it.CellsW && r >= it.Row && r < it.Row + it.CellsH);
                if (hit is not null && hit.IsUncutGem)
                {
                    gemCutOpen = true;
                    gemCardSelected = false;
                }
                else if (hit is not null && hit.IsCutGem && !hit.IsSupportGem)
                {
                    bagItems.Remove(hit);
                    equippedGems.Add(hit);
                }
            }
            else if (btn == MouseButton.Left)
            {
                if (gemCutOpen)
                {
                    if (gemCardSelected && InRect(x, y, 400f, 920f, 180f, 56f))
                    {
                        bagItems.RemoveAll(it => it.EntityAddress == uncutSkillGem.EntityAddress);
                        bagItems.Add(uncutSkillGem with
                        {
                            EntityAddress = 0x5299,
                            Metadata = "Metadata/Items/Gems/SkillGemEssenceDrain",
                            DisplayName = "精華吸取",
                        });
                        gemCutOpen = false;
                        gemCardSelected = false;
                    }
                    else if (InRect(x, y, 320f, 420f, 260f, 100f))
                    {
                        gemCardSelected = true;
                    }
                }
                else if (pickerOpen && InRect(x, y, 2020f, 1200f, 64f, 64f))
                {
                    qIcon = "Art/2DArt/SkillIcons/EssenceDrain.dds";
                    pickerOpen = false;
                }
                else if (!invOpen && !skillsOpen && InRect(x, y, 2020f, 1460f, 64f, 64f))
                {
                    pickerOpen = !pickerOpen;
                }
                else if (skillsOpen && cursorItem is not null && InRect(x, y, 260f, 360f, 56f, 56f))
                {
                    supportSocketOccupied = true;
                    cursorItem = null;
                }
                else if (invOpen && InRect(x, y, 2100f, 220f, 156f, 156f) && cursorItem is not null)
                {
                    var prev = equippedMap["Helm"];
                    equippedMap["Helm"] = cursorItem;
                    cursorItem = prev;
                }
                else if (invOpen && InRect(x, y, 2100f, 410f, 156f, 234f) && cursorItem is not null)
                {
                }
                else if (invOpen && x >= 1800 && x <= 2760 && y >= 800 && y <= 1200)
                {
                    int c = Math.Clamp((x - 1800) / 80, 0, 11);
                    int r = Math.Clamp((y - 800) / 80, 0, 4);
                    if (cursorItem is null)
                    {
                        var hit = bagItems.FirstOrDefault(it => c >= it.Col && c < it.Col + it.CellsW && r >= it.Row && r < it.Row + it.CellsH);
                        if (hit is not null) { bagItems.Remove(hit); cursorItem = hit; }
                    }
                    else
                    {
                        bagItems.Add(cursorItem with { Col = c, Row = r });
                        cursorItem = null;
                    }
                }
            }
            simRt.CurrentSnapshot = BuildSnap();
        };

        var simArbiter = new InputArbiter(simInput, vClock);
        var ops = new MemoryVerifiedUiOps(simRt, simArbiter, vClock, CancellationToken.None, dryRun: true);

        simInput.Clear();
        var eqRes = ops.EquipItemByName("靈魂頭冠");
        Assert(eqRes.Ok && equippedMap["Helm"].EntityAddress == newHelm.EntityAddress && cursorItem is null,
            $"EquipItemByName must swap helm and auto-park displaced helm with 0 Ctrl+C, got {eqRes.Code}: {eqRes.Detail}");
        Assert(!simInput.Actions.Any(a => a.Kind == "tap" && a.Vk == 0x43), "EquipItemByName must execute 0 Ctrl+C taps");

        var rejRes = ops.EquipItemByName("高需求胸甲");
        Assert(!rejRes.Ok && rejRes.Code == "equip_rejected_rolled_back" && cursorItem is null
            && bagItems.Any(it => it.EntityAddress == rejectedChest.EntityAddress),
            $"Rejected equip must atomically roll back item to backpack, got {rejRes.Code}");

        var swapRes = ops.SwapSkillBarSlot("Q", "EssenceDrainPlayer", allowReplace: true);
        Assert(swapRes.Ok && qIcon.Contains("EssenceDrain", StringComparison.OrdinalIgnoreCase) && !pickerOpen,
            $"SwapSkillBarSlot must replace already-bound Q slot with EssenceDrain, got {swapRes.Code}: {swapRes.Detail}");

        var gemEqRes = ops.EquipSkillGemByName("瘟疫");
        Assert(gemEqRes.Ok && equippedGems.Any(g => g.EntityAddress == cutSkillGem.EntityAddress),
            $"EquipSkillGemByName must socket cut skill gem via memory diff with 0 Ctrl+C, got {gemEqRes.Code}");

        var supRes = ops.SocketSupportGemByName("極速苦痛", "Contagion");
        Assert(supRes.Ok && supportSocketOccupied && cursorItem is null,
            $"SocketSupportGemByName must resolve target row by alias and socket support gem, got {supRes.Code}: {supRes.Detail}");

        var cutRes = ops.EngraveGemByName("Essence Drain");
        Assert(cutRes.Ok && bagItems.Any(it => it.EntityAddress == 0x5299 && !it.IsUncutGem),
            $"EngraveGemByName must engrave uncut gem and verify mutation in PersistentInventory with 0 Ctrl+C, got {cutRes.Code}: {cutRes.Detail}");
        Assert(!simInput.Actions.Any(a => a.Kind == "tap" && a.Vk == 0x43),
            "All 4 MemoryVerifiedUiOps workflows must complete with ZERO Ctrl+C clipboard sweeps");
    }

    private static void TestChestsSuppliesAndWorldMapTeleport()
    {
        Assert(!Poe2Live.IsBreakableProp("Metadata/Chests/OghamSuppliesCrate"),
            "Supplies crates under /Chests/ must remain EntityCategory.Chest");
        Assert(!Poe2Live.IsBreakableProp("Metadata/Chests/GraveyardCoffin1"),
            "Coffins under /Chests/ must remain EntityCategory.Chest");
        Assert(!Poe2Live.IsBreakableProp("Metadata/Chests/MilitarySuppliesBarrel"),
            "Supply-named barrels must remain EntityCategory.Chest");
        Assert(Poe2Live.IsBreakableProp("Metadata/Chests/BreakablePot1"),
            "Plain breakable pots must remain excluded as scenery");

        var supplyCrate = MakeEntity(
            id: 501, grid: new Vector2(18f, 10f), category: Poe2Live.EntityCategory.Chest,
            metadata: "Metadata/Chests/OghamSuppliesCrate");
        var openedChest = supplyCrate with { Id = 502, Opened = true };
        var lockedChest = supplyCrate with { Id = 503, IsLocked = true };

        var kindOpenable = PerceptionProjection.ClassifyInteractable(supplyCrate, "G1_11", out var canOpen);
        Assert(canOpen && kindOpenable == InteractableKind.ValuableChest,
            $"Unopened unlocked supply crate must classify as ValuableChest, got {kindOpenable} (canOpen={canOpen})");
        Assert(PerceptionProjection.ClassifyInteractable(openedChest, "G1_11", out _) == InteractableKind.None,
            "Opened chest must classify as None");
        Assert(PerceptionProjection.ClassifyInteractable(lockedChest, "G1_11", out _) == InteractableKind.None,
            "Locked chest must classify as None");

        var snapWithSupply = new ScriptGameSnapshot(
            true, true, "G1_11", 12, 0x9100u, false, new Vector2(0f, 0f), default,
            "Tester", 14, new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
            [supplyCrate, openedChest, lockedChest], Array.Empty<Poe2Live.Landmark>(),
            null, 0, static (_, _) => false, null, 0, 0, 1920, 1080);
        var pickedSupply = MissionApi.FindNearbyQuestInteractable(snapWithSupply, new HashSet<uint>(), 48.0, includeCommonChests: true);
        Assert(pickedSupply is { Id: 501 }, $"FindNearbyQuestInteractable must pick supply crate #501 when AutoOpenChests=true, got {pickedSupply?.Id}");
        var skippedSupply = MissionApi.FindNearbyQuestInteractable(snapWithSupply, new HashSet<uint>(), 48.0, includeCommonChests: false);
        Assert(skippedSupply is null, $"FindNearbyQuestInteractable must skip non-quest supply chest when AutoOpenChests=false, got {skippedSupply?.Id}");

        var signpostNpc = MakeEntity(
            id: 504, grid: new Vector2(12f, 8f), category: Poe2Live.EntityCategory.Npc,
            metadata: "Metadata/NPC/Act1/HuntingGroundsSignpostGlyph");
        Assert(PerceptionProjection.ClassifyInteractable(signpostNpc, "G1_11", out var signpostCanInteract) == InteractableKind.None && !signpostCanInteract,
            "Signpost and Glyph NPC props must classify as non-interactable None");

        var worldMap = new WorldMapSnapshot(
            HasData: true,
            IsWorldScreenOpen: false,
            ActiveActIndex: 0,
            CanvasWidth: 2844f,
            CanvasHeight: 1600f,
            Quests:
            [
                new WorldMapQuestEntry("抵達皆伐", "任務完成", true),
                new WorldMapQuestEntry("黑暗中的秘密", "任務完成", true),
                new WorldMapQuestEntry("神祕的影魅", "任務完成", true),
                new WorldMapQuestEntry("石頭上的悲傷", "任務完成", true),
                new WorldMapQuestEntry("不祥祭壇", "和費恩交談以獲取獎勵", false),
                new WorldMapQuestEntry("腐化痕跡", "尋找村莊入口", false),
            ],
            Pins:
            [
                new WorldMapPinSnapshot("G1_town", "皆伐營地", 1, true, true, true, true, 500f, 500f, 120f, 120f),
                new WorldMapPinSnapshot("G1_2", "皆伐", 1, false, true, true, true, 700f, 500f, 120f, 120f),
                new WorldMapPinSnapshot("G1_4", "葛瑞爾林", 1, false, true, true, true, 900f, 500f, 120f, 120f),
                new WorldMapPinSnapshot("G1_5", "赤谷", 1, false, true, true, true, 950f, 700f, 120f, 120f),
                new WorldMapPinSnapshot("G1_6", "纏縛陰林", 1, false, true, true, true, 1100f, 500f, 120f, 120f),
                new WorldMapPinSnapshot("G1_7", "不朽帝國之墓", 1, false, true, true, true, 1300f, 600f, 120f, 120f),
                new WorldMapPinSnapshot("G1_11", "獵場", 1, false, true, true, true, 1929f, 1175f, 122f, 122f),
                new WorldMapPinSnapshot("G1_12", "弗雷索恩", 1, false, true, true, true, 2100f, 1300f, 122f, 122f),
                new WorldMapPinSnapshot("G1_13_1", "奧格姆農地", 1, false, true, false, false, 2200f, 1000f, 122f, 122f),
                new WorldMapPinSnapshot("G1_13_2", "奧格姆村", 1, false, true, false, false, 2400f, 900f, 122f, 122f),
            ]);

        var synced = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "a1_beira" };
        CampaignProgressReconciler.ReconcileCompletedMilestones(worldMap, "G1_7", synced);
        foreach (var expectedMs in new[] { "a1_miller", "a1_talk_una", "a1_talk_renly", "a1_rust_king", "a1_renly_spikes", "a1_hooded_freed", "a1_draven", "a1_asinia", "a1_memorial_gate", "a1_lachlann", "a1_king_in_mists" })
            Assert(synced.Contains(expectedMs), $"ReconcileCompletedMilestones must mark {expectedMs} from live WorldMap");

        var planFromG17 = CampaignProgressReconciler.PlanWaypointTeleport("G1_7", synced, Act1MissionCatalog.DefaultSteps, worldMap);
        Assert(planFromG17.ShouldTeleport
            && planFromG17.TargetObjectiveZone == "G1_13_2"
            && planFromG17.DestinationAreaCode == "G1_11"
            && planFromG17.DestinationHops == 2
            && planFromG17.CurrentHops == 3,
            $"From G1_7 with G1_11 & side-zone G1_12 unlocked, must teleport to G1_11 (2 hops), not G1_12 (3 hops), got {planFromG17}");

        var planFromTown = CampaignProgressReconciler.PlanWaypointTeleport("G1_town", synced, Act1MissionCatalog.DefaultSteps, worldMap);
        Assert(planFromTown.ShouldTeleport && planFromTown.DestinationAreaCode == "G1_11" && planFromTown.CurrentHops == 7,
            $"From G1_town must teleport directly to G1_11, got {planFromTown}");

        var planFromG111 = CampaignProgressReconciler.PlanWaypointTeleport("G1_11", synced, Act1MissionCatalog.DefaultSteps, worldMap);
        Assert(!planFromG111.ShouldTeleport,
            $"Already in G1_11 with G1_13_1 locked must NOT teleport, got {planFromG111}");

        var midActDone = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "a1_miller", "a1_talk_una", "a1_talk_renly", "a1_beira", "a1_corpse_tree", "a1_rust_king",
        };
        var planBackTown = CampaignProgressReconciler.PlanWaypointTeleport("G1_5", midActDone, Act1MissionCatalog.DefaultSteps, worldMap);
        Assert(planBackTown.ShouldTeleport && planBackTown.DestinationAreaCode == "G1_town" && planBackTown.TargetMilestone == "a1_renly_spikes",
            $"In G1_5 needing a1_renly_spikes must teleport straight to G1_town, got {planBackTown}");

        Assert(!HtnMissionPlanner.ZoneMatches("G1_11", "G1_1")
            && !HtnMissionPlanner.ZoneMatches("G1_13_1", "G1_1")
            && HtnMissionPlanner.ZoneMatches("G1_11", "G1_11")
            && HtnMissionPlanner.ZoneMatches("G1_13_1", "G1_13_1|G1_13"),
            "ZoneMatches must use exact token matching so G1_11..G1_15 never collide with G1_1");

        var witchProfile = new BuildProfile { Id = "test_witch", Name = "Test Witch", ClassName = "Witch" };
        var bowShopItem = new MemoryItemSnapshot(
            0x7001, 1, 0, 0, 2, 3, "Metadata/Items/Weapons/TwoHandWeapons/Bows/Bow1", "短弓", "Bow1", 1,
            MemoryItemRarity.Rare, true, 12, 8, 0, MemoryItemFlags.Weapon | MemoryItemFlags.HasMods,
            Array.Empty<MemoryItemMod>(), [new MemoryItemMod("LocalPhysicalDamage", [10])]);
        var wandShopItem = new MemoryItemSnapshot(
            0x7002, 2, 2, 0, 1, 3, "Metadata/Items/Weapons/OneHandWeapons/Wands/Wand1", "法杖", "Wand1", 1,
            MemoryItemRarity.Magic, true, 12, 8, 0, MemoryItemFlags.Weapon | MemoryItemFlags.HasMods,
            Array.Empty<MemoryItemMod>(), [new MemoryItemMod("SpellDamage", [22])]);
        var overLevelWand = wandShopItem with { EntityAddress = 0x7003, RequiredLevel = 20 };
        Assert(!MissionApi.IsPromisingVendorShopItem(bowShopItem, witchProfile, null, 14),
            "Memory shop pre-filter must skip off-class Bow for Witch without Ctrl+C");
        Assert(MissionApi.IsPromisingVendorShopItem(wandShopItem, witchProfile, null, 14),
            "Memory shop pre-filter must keep identified Magic Wand with mods for Witch");
        Assert(!MissionApi.IsPromisingVendorShopItem(overLevelWand, witchProfile, null, 14),
            "Memory shop pre-filter must skip items exceeding current player level");

        var townGate = MakeEntity(
            id: 601, grid: new Vector2(18f, 12f), category: Poe2Live.EntityCategory.Transition,
            metadata: "Metadata/MiscellaneousObjects/AreaTransition_Animate@G1_town|皆伐營地");
        var multiplexPortal = MakeEntity(
            id: 602, grid: new Vector2(8f, 6f), category: Poe2Live.EntityCategory.Transition,
            metadata: "Metadata/MiscellaneousObjects/MultiplexPortal@G1_town");
        var snapNearTownExit = new ScriptGameSnapshot(
            true, true, "G1_2", 2, 0x9200u, false, new Vector2(0f, 0f), default,
            "Tester", 14, new Poe2Live.Vitals(200, 200, 100, 100, 0, 0),
            [townGate, multiplexPortal], Array.Empty<Poe2Live.Landmark>(),
            null, 0, static (_, _) => false, null, 0, 0, 1920, 1080);
        var pickedTownEntry = MissionApi.FindNearbyTownTransitionEntity(snapNearTownExit, 120.0);
        Assert(pickedTownEntry is { Id: 601 },
            $"FindNearbyTownTransitionEntity must pick direct AreaTransition #601 over MultiplexPortal #602 to preserve existing Town Portal, got {pickedTownEntry?.Id}");

        var bossRootDoor = MakeEntity(
            id: 603, grid: new Vector2(655.5f, 409.5f), category: Poe2Live.EntityCategory.Object,
            metadata: "Metadata/Terrain/Gallows/Act1/1_11/Objects/BossRootDoor");
        var caravanDoor = MakeEntity(
            id: 604, grid: new Vector2(100f, 100f), category: Poe2Live.EntityCategory.Object,
            metadata: "Metadata/Terrain/Act1/PrisonerCartDoor");
        Assert(!NavigatorService.IsAccidentalInteractRisk(bossRootDoor),
            "BossRootDoor must NOT be flagged as an accidental-interact screen deflection hazard");
        Assert(NavigatorService.IsAccidentalInteractRisk(caravanDoor),
            "Clickable PrisonerCartDoor must remain protected from accidental clicks");

        Assert(Poe2.UiElementTextAndRect.ScrollOffsetY == 0x10C,
            "ScrollableContainer live scroll offset must stay pinned at +0x10C");
        Assert(Poe2.InventorySlotIds.Ring1 == 8 && Poe2.InventorySlotIds.Ring2 == 7,
            "Ring1/Ring2 ServerInventory slot IDs must match left/right UI ring slots");

        var rsrPanel = new Poe2Live.SkillsPanelUiInfo(
            true, 36, 130, 0, 1, 2, 1, 1, 15,
            [
                new Poe2Live.SkillPanelRowInfo(
                    142, "憤怒狂靈", 5, "", false, false, 0, null, null,
                    new Poe2Live.UiRect(130f, 500f, 98f, 98f),
                    Array.Empty<Poe2Live.SupportSocketUiInfo>(),
                    new Poe2Live.UiRect(150f, 430f, 64f, 64f)),
            ],
            Array.Empty<Poe2Live.UiRect>());
        var buffPlanOff = CombatPrepPlanner.PlanSpiritBuffActivations(witchProfile, new BuildStage(), rsrPanel, Array.Empty<MemoryBuffSnapshot>());
        Assert(buffPlanOff.Count == 1 && buffPlanOff[0].RowIndex == 142 && buffPlanOff[0].GemId == "raging_spirits",
            "PlanSpiritBuffActivations must toggle unactivated Raging Spirits when >= 30 Spirit is available");
        var buffPlanOn = CombatPrepPlanner.PlanSpiritBuffActivations(
            witchProfile, new BuildStage(), rsrPanel, [new MemoryBuffSnapshot("raging_spirits_buff", 0, 0, 0, true)]);
        Assert(buffPlanOn.Count == 0,
            "PlanSpiritBuffActivations must be idempotent when raging_spirits_buff is already active");

        var essenceMonolith = MakeEntity(
            id: 605, grid: new Vector2(80f, 80f), category: Poe2Live.EntityCategory.Other,
            metadata: "Metadata/MiscellaneousObjects/Monolith") with { Poi = true };
        Assert(PerceptionProjection.ClassifyInteractable(essenceMonolith, "G1_13_2", out var monoCanInteract) == InteractableKind.None
            && !monoCanInteract,
            "Essence Monolith must be excluded from campaign auto-POI interaction");

        var sniperBar = new Poe2Live.SkillBarUiInfo(
            [
                new Poe2Live.SkillBarSlotInfo(2, "RMB", default, "Art/2DArt/SkillIcons/ChaosBoltWeaponSkill.dds", true),
                new Poe2Live.SkillBarSlotInfo(4, "W", default, "Art/2DArt/SkillIcons/WitchArcherSkeleton.dds", true),
                new Poe2Live.SkillBarSlotInfo(6, "R", default, "Art/2DArt/SkillIcons/SorceressFlameWall.dds", true),
            ],
            false, Array.Empty<Poe2Live.SkillPickerTileInfo>());
        var zeroSniperPanel = new Poe2Live.SkillsPanelUiInfo(
            false, 6, 130, 0, 1, 2, 1, 1, 15,
            [
                new Poe2Live.SkillPanelRowInfo(
                    137, "骷髏狙擊手", 3, "號令：毒氣箭矢", false, true, 0, null, null,
                    new Poe2Live.UiRect(130f, 500f, 98f, 98f), Array.Empty<Poe2Live.SupportSocketUiInfo>()),
            ],
            Array.Empty<Poe2Live.UiRect>());
        var rotWithoutDeadSniper = CombatPrepPlanner.BuildLiveSyncedCombatRotation(witchProfile, null, 15, sniperBar, zeroSniperPanel);
        Assert(!rotWithoutDeadSniper.Any(r => string.Equals(r.Key, "W", StringComparison.OrdinalIgnoreCase)),
            "BuildLiveSyncedCombatRotation must skip minion command skills when SkillsPanel MinionCount is 0");

        var supTestStage = new BuildStage
        {
            SkillSetups =
            [
                new StageSkillSetup { SkillId = "contagion", Priority = 1, SupportOrder = ["swift_affliction_1"] },
                new StageSkillSetup { SkillId = "essence_drain", Priority = 2, SupportOrder = ["swift_affliction_1"] },
            ]
        };
        var supTestPanel = new Poe2Live.SkillsPanelUiInfo(
            true, 6, 130, 0, 1, 2, 1, 1, 15,
            [
                new Poe2Live.SkillPanelRowInfo(139, "瘟疫", 2, "", false, false, 0, null, null,
                    new Poe2Live.UiRect(130f, 300f, 98f, 98f),
                    [new Poe2Live.SupportSocketUiInfo(0, new Poe2Live.UiRect(240f, 300f, 64f, 64f), false)]),
                new Poe2Live.SkillPanelRowInfo(143, "靈魂吸取", 4, "", false, false, 0, null, null,
                    new Poe2Live.UiRect(130f, 450f, 98f, 98f),
                    [new Poe2Live.SupportSocketUiInfo(0, new Poe2Live.UiRect(240f, 450f, 64f, 64f), false)]),
            ],
            Array.Empty<Poe2Live.UiRect>());
        var parsedSwift = Poe2ItemTextParser.Parse("Item Class: Support Gems\nRarity: Gem\n極速苦痛 I\n")!;
        var bagSwift = new List<BagGemCandidate> { new(2, 0, 0, parsedSwift) };
        var supPlanFull = CombatPrepPlanner.PlanSupportSocketing(witchProfile, supTestStage, supTestPanel, bagSwift);
        Assert(supPlanFull.Count == 1 && supPlanFull[0].FallbackTargets is { Count: >= 1 } fbList
            && fbList.Any(f => f.RowIndex == 143),
            "PlanSupportSocketing must emit FallbackTargets including Essence Drain when primary skill may reject support");
        var supPlanRejected = CombatPrepPlanner.PlanSupportSocketing(
            witchProfile, supTestStage, supTestPanel, bagSwift,
            new HashSet<(string, int)> { ("極速苦痛 i", 139) });
        Assert(supPlanRejected.Count == 1 && supPlanRejected[0].TargetRowIndex == 143,
            "PlanSupportSocketing must skip rejected (support, row) pairs and promote Essence Drain");

        var leitisMap = new WorldMapSnapshot(
            true, false, 0, 2560f, 1600f,
            [new WorldMapQuestEntry("腐化痕跡", "釋放囚犯", false)],
            Array.Empty<WorldMapPinSnapshot>());
        var leitisMilestones = CampaignProgressReconciler.ReconcileCompletedMilestones(leitisMap, "G1_13_2", new HashSet<string>());
        Assert(leitisMilestones.Contains("a1_executioner", StringComparer.OrdinalIgnoreCase),
            "CampaignProgressReconciler must mark a1_executioner complete when Trail of Corruption is at Free the Prisoner");

        var elevDown = MakeEntity(
            id: 610, grid: new Vector2(1060.5f, 950.5f), category: Poe2Live.EntityCategory.Transition,
            metadata: "Metadata/Terrain/Gallows/Act1/1_15/Objects/BossElevatorTransitionDown");
        var elevUp = MakeEntity(
            id: 611, grid: new Vector2(1080f, 950f), category: Poe2Live.EntityCategory.Transition,
            metadata: "Metadata/Terrain/Gallows/Act1/1_15/Objects/BossElevatorTransitionUp@G1_15|奧格姆宅第");
        var snapAtElevator = new ScriptGameSnapshot(
            true, true, "G1_15", 15, 0x9500u, false, new Vector2(978f, 989f), default,
            "Tester", 16, new Poe2Live.Vitals(220, 220, 100, 100, 100, 100),
            [elevDown, elevUp], Array.Empty<Poe2Live.Landmark>(),
            null, 0, static (_, _) => false, null, 0, 0, 1920, 1080);
        var pickedElev = MissionApi.FindInZoneBossArenaTransition(snapAtElevator, 180f);
        Assert(pickedElev is { Id: 610 },
            "FindInZoneBossArenaTransition must select BossElevatorTransitionDown over BossElevatorTransitionUp");

        var extExit = MakeEntity(
            id: 612, grid: new Vector2(1650f, 3000f), category: Poe2Live.EntityCategory.Transition,
            metadata: "Metadata/MiscellaneousObjects/AreaTransition_Animate@G1_14|宅第壁壘");
        var floorStairs = MakeEntity(
            id: 613, grid: new Vector2(1680f, 2990f), category: Poe2Live.EntityCategory.Transition,
            metadata: "Metadata/MiscellaneousObjects/AreaTransition_Animate");
        var snapFloor1 = new ScriptGameSnapshot(
            true, true, "G1_15", 15, 0x9500u, false, new Vector2(1700f, 3000f), default,
            "Tester", 16, new Poe2Live.Vitals(220, 220, 100, 100, 100, 100),
            [extExit, floorStairs], Array.Empty<Poe2Live.Landmark>(),
            null, 0, static (_, _) => false, null, 0, 0, 1920, 1080);
        Assert(MissionApi.FindInZoneBossArenaTransition(snapFloor1, 260f, includeInZoneStairs: true, excludeIds: new HashSet<uint>()) is { Id: 613 },
            "FindInZoneBossArenaTransition(includeInZoneStairs=true) must pick in-zone bare AreaTransition_Animate over @G1_14 exit");
        Assert(MissionApi.FindInZoneBossArenaTransition(snapFloor1, 260f, includeInZoneStairs: true, excludeIds: new HashSet<uint> { 613 }) is null,
            "FindInZoneBossArenaTransition must skip already-used/arrival stairs IDs to avoid bouncing back upstairs");
        Assert(MissionApi.FindInZoneBossArenaTransition(
                snapFloor1, 260f, includeInZoneStairs: true,
                excludeIds: new HashSet<uint>(),
                excludeLandingZones: [new Vector2(1690f, 2995f)]) is null,
            "FindInZoneBossArenaTransition must skip newly-streamed return stairs inside recorded landing zones");
        var manorBottle = MakeEntity(
            id: 614, grid: new Vector2(100f, 100f), category: Poe2Live.EntityCategory.Chest,
            metadata: "Metadata/Chests/Manor/Bottle1");
        Assert(PerceptionProjection.ClassifyInteractable(manorBottle, "G1_15", out _) == InteractableKind.None,
            "Tiny Manor/Bottle clutter jars must be excluded from campaign chest POI detours");

        var fogCenter = new Vector2(1801.5f, 283.5f);
        var (ringPt, _, _) = UnifiedCombatService.ResolveSafeRingPerimeterStep(
            new Vector2(1801.5f, 286.0f), fogCenter, targetRadius: 15.5f, maxSafeRadius: 18.5f,
            terrain: null, hazards: Array.Empty<GroundHazard>(), monsterCoords: ReadOnlySpan<Vector2>.Empty,
            orbitSign: 1, hazardMargin: 3f);
        var ringDist = Vector2.Distance(ringPt, fogCenter);
        Assert(ringDist is >= 12.0f and <= 18.6f && Vector2.Distance(ringPt, new Vector2(1801.5f, 286.0f)) >= 6.5f,
            $"ResolveSafeRingPerimeterStep must push player out of dead center onto safe ring (12.0..18.6), got d={ringDist:F1}");

        var (inwardPt, _, _) = UnifiedCombatService.ResolveSafeRingPerimeterStep(
            new Vector2(1788.0f, 309.0f), fogCenter, targetRadius: 15.5f, maxSafeRadius: 18.5f,
            terrain: null, hazards: Array.Empty<GroundHazard>(), monsterCoords: ReadOnlySpan<Vector2>.Empty,
            orbitSign: 1, hazardMargin: 3f);
        Assert(Vector2.Distance(inwardPt, fogCenter) <= 18.5f,
            $"ResolveSafeRingPerimeterStep must recover inward from fogD=28.8 back inside <=18.5, got d={Vector2.Distance(inwardPt, fogCenter):F1}");

        var fogChargeHaz = new GroundHazard(3221228743u, "Metadata/Effects/Effect", "BossEffect", new Vector2(1818.5f, 262.5f), Radius: 10f, ThreatWeight: 3.0f, DistanceFromPlayer: 20.7f);
        var (avoidPt, _, _) = UnifiedCombatService.ResolveSafeRingPerimeterStep(
            new Vector2(1818.4f, 283.2f), fogCenter, targetRadius: 15.5f, maxSafeRadius: 18.5f,
            terrain: null, hazards: [fogChargeHaz], monsterCoords: ReadOnlySpan<Vector2>.Empty,
            orbitSign: -1, hazardMargin: 3f);
        Assert(Vector2.Distance(avoidPt, fogChargeHaz.Grid) > 13.0f,
            $"ResolveSafeRingPerimeterStep must reverse away from active BossEffect at (1818.5,262.5), got d={Vector2.Distance(avoidPt, fogChargeHaz.Grid):F1}");

        var fogSession = new CombatSessionState(1, SystemClock.Instance) { LastOrbitUtc = DateTime.MinValue };
        var fogPlanSnap = snapFloor1 with { PlayerGrid = new Vector2(1812.3f, 309.3f) };
        var hasFogPlan = UnifiedCombatService.TryPlanWolfFogPerimeterOrbit(
            fogPlanSnap, fogCenter, new List<Poe2Live.EntityDot>(), Array.Empty<GroundHazard>(), ReadOnlySpan<Vector2>.Empty,
            nearestMobDist: 99f, hazardMargin: 3f, fogSession, DateTime.UtcNow, out var fogPlan);
        Assert(hasFogPlan && !fogPlan.UseRoll && Vector2.Distance(fogPlan.TargetGrid, fogCenter) <= 16.0f,
            $"TryPlanWolfFogPerimeterOrbit must strictly run radially inward (UseRoll=false, target<=16.0), got roll={fogPlan.UseRoll} d={Vector2.Distance(fogPlan.TargetGrid, fogCenter):F1}");

        // Live blackbox regression (inc_20261228_033503_529_playerdeath): stalled at d=26.0 outside safe circle
        // with NO nearby interactables (LastMoveCommandOriginGrid=null) OR surrounded by werewolves must Space-roll inward.
        var stalledFogNow = new DateTime(2026, 12, 28, 3, 35, 2, DateTimeKind.Utc);
        var stalledFogSession = new CombatSessionState(1, SystemClock.Instance)
        {
            LastOrbitUtc = stalledFogNow.AddMilliseconds(-220),
            LastMoveCommandOriginGrid = null,
            LastWolfFogMoveOriginGrid = new Vector2(1811.5f, 307.5f),
            LastWolfFogMoveUtc = stalledFogNow.AddMilliseconds(-220),
        };
        var stalledFogSnap = snapFloor1 with { PlayerGrid = new Vector2(1811.5f, 307.5f) };
        var hasStalledFogPlan = UnifiedCombatService.TryPlanWolfFogPerimeterOrbit(
            stalledFogSnap, fogCenter, new List<Poe2Live.EntityDot>(), Array.Empty<GroundHazard>(), ReadOnlySpan<Vector2>.Empty,
            nearestMobDist: 99f, hazardMargin: 3f, stalledFogSession, stalledFogNow, out var stalledFogPlan);
        Assert(hasStalledFogPlan && stalledFogPlan.UseRoll && Vector2.Distance(stalledFogPlan.TargetGrid, fogCenter) <= 16.0f,
            $"Stalled Wolf Fog return (d=26.0, LastMoveCommandOriginGrid=null) must trigger Space roll inward, got roll={stalledFogPlan.UseRoll} d={Vector2.Distance(stalledFogPlan.TargetGrid, fogCenter):F1}");

        var surroundedFogSession = new CombatSessionState(1, SystemClock.Instance) { LastOrbitUtc = DateTime.MinValue };
        ReadOnlySpan<Vector2> surroundWolves = [new Vector2(1807.5f, 300.5f), new Vector2(1816.5f, 299.5f), new Vector2(1822.7f, 307.5f)];
        var hasSurroundedPlan = UnifiedCombatService.TryPlanWolfFogPerimeterOrbit(
            stalledFogSnap, fogCenter, new List<Poe2Live.EntityDot>(), Array.Empty<GroundHazard>(), surroundWolves,
            nearestMobDist: 8.1f, hazardMargin: 3f, surroundedFogSession, stalledFogNow, out var surroundedPlan);
        Assert(hasSurroundedPlan && surroundedPlan.UseRoll,
            $"Surrounded by >=2 werewolves outside Wolf Fog safe circle (d=26.0, nearest=8.1) must Space-roll inward, got roll={surroundedPlan.UseRoll}");

        var lungeOrigin = new Vector2(1842.5f, 255.5f);
        var lungePlayer = new Vector2(1781.5f, 296.5f);
        var lungeEffect = MakeEntity(
            id: 2129, grid: lungeOrigin, category: Poe2Live.EntityCategory.Other,
            metadata: "Metadata/Effects/SleepableServerEffect");
        var lungeSnap = snapFloor1 with { PlayerGrid = lungePlayer, Entities = [lungeEffect] };
        var lungeNow = new DateTime(2026, 12, 28, 1, 4, 10, DateTimeKind.Utc);
        var lungeHazards = UnifiedCombatService.TrackAndSynthesizeWolfFogLunges(
            lungeSnap, fogCenter, ReadOnlySpan<Vector2>.Empty, Array.Empty<GroundHazard>(), 3f, fogSession, lungeNow,
            out var lungeRollTarget, out var lungeRollId);
        Assert(lungeRollId == 2129u && lungeRollTarget is { } lrt
            && Vector2.Distance(lrt, fogCenter) <= 19.0f
            && lungeHazards.Any(h => h.EntityId == 2129u && h.Shape == HazardShapeKind.Line),
            $"TrackAndSynthesizeWolfFogLunges must detect SleepableServerEffect #2129 at fcD=49.6 and trigger perpendicular Space roll inside safe ring, got id={lungeRollId} pt={lungeRollTarget}");
        var lungeDir = Vector2.Normalize(lungePlayer - lungeOrigin);
        var rollPerpOff = MathF.Abs((lungeRollTarget!.Value.X - lungeOrigin.X) * lungeDir.Y - (lungeRollTarget.Value.Y - lungeOrigin.Y) * lungeDir.X);
        Assert(rollPerpOff >= 9.0f,
            $"WolfFogLunge perpendicular Space roll must clear the charge line by >=9 cells, got perp={rollPerpOff:F1}");

        fogSession.RolledWolfFogLungeIds.Add(2129u);
        var afterRollHazards = UnifiedCombatService.TrackAndSynthesizeWolfFogLunges(
            lungeSnap, fogCenter, ReadOnlySpan<Vector2>.Empty, Array.Empty<GroundHazard>(), 3f, fogSession, lungeNow.AddMilliseconds(150),
            out var afterRollTarget, out var afterRollId);
        Assert(afterRollId == 0u && afterRollTarget is null && !afterRollHazards.Any(h => h.EntityId == 2129u),
            $"Already-rolled WolfFogLunge #2129 must not re-emit walk_escape hazard or second roll, got id={afterRollId} count={afterRollHazards.Count}");

        var nearbyAdd = MakeEntity(
            id: 2414, grid: new Vector2(1816.0f, 290.0f), category: Poe2Live.EntityCategory.Monster,
            metadata: "Metadata/Monsters/Baron/BaronWerewolfProwlerSummon@15");
        var preLungeSnap = snapFloor1 with { PlayerGrid = new Vector2(1814.0f, 283.5f) };
        fogSession.LastOrbitUtc = lungeNow.AddMilliseconds(3500);
        fogSession.AttacksSinceLastStrafe = 0;
        var preLungeRuns = UnifiedCombatService.TryPlanWolfFogPerimeterOrbit(
            preLungeSnap, fogCenter, [nearbyAdd], Array.Empty<GroundHazard>(), [nearbyAdd.Grid],
            nearestMobDist: 14f, hazardMargin: 3f, fogSession, lungeNow.AddMilliseconds(3600), out var preLungePlan);
        Assert(preLungeRuns && !preLungePlan.UseRoll,
            $"Within 650ms of 4.0s WolfFogLunge cadence, perimeter orbit must keep running without pausing to cast, got planned={preLungeRuns} roll={preLungePlan.UseRoll}");

        // Live blackbox regression (inc_20261227_234842_804_playerdeath): Executioner ServerResumingEffect
        // (Guillotine Drop) one-shot at dist=18.6 must carry >=21.5f blast radius & high threat weight when Boss active.
        var execWorld = new WorldModel();
        var execBoss = MakeEntity(1401, new Vector2(900f, 2260f), Poe2Live.EntityCategory.Monster,
            "Metadata/Monsters/Executioner/GuillotineExecutioner@15", hpCur: 3000, hpMax: 4000, rarity: Poe2Live.Rarity.Unique, isBoss: true);
        var execGuillotine = MakeEntity(1423, new Vector2(910f, 2260f), Poe2Live.EntityCategory.Other,
            "Metadata/Effects/ServerResumingEffect");
        execWorld.Update(new WorldFrameInput(true, new AreaIdentity("G1_13_2", 0x1320), 1,
            new Vector2(928.6f, 2260f), new Poe2Live.Vitals(278, 278, 160, 160, 159, 159),
            [execBoss, execGuillotine], Array.Empty<Poe2Live.Landmark>(), null, null, null, null));
        var execSynth = WorldModel.SynthesizeActionAndVelocityHazards(
            execWorld.FindGroundHazards(80f), [execBoss, execGuillotine], new Vector2(928.6f, 2260f), new TargetVelocityTracker(), 0f);
        var execHaz = execSynth.FirstOrDefault(h => h.EntityId == 1423u);
        Assert(execHaz.EntityId == 1423u && execHaz.Radius >= 21.5f && execHaz.ThreatWeight >= 5.0f,
            $"Executioner ServerResumingEffect must classify with Radius>=21.5f and ThreatWeight>=5.0f, got R={execHaz.Radius:F1} W={execHaz.ThreatWeight:F1}");

        var geonorUiMilestones = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CampaignProgressReconciler.ReconcileCompletedMilestones(
            null,
            "G1_15",
            geonorUiMilestones,
            [new Poe2Live.QuestEntry("ui_quest_7", "返回皆伐營地並和黑衣幽魂交談", "", 1, false)]);
        Assert(geonorUiMilestones.Contains("a1_geonor"),
            "CampaignProgressReconciler must recognize live UI quest '返回皆伐營地並和黑衣幽魂交談' as a1_geonor completed");

        var formalAct1Js = Act1MissionCatalog.RenderDeclarativeScript();
        var act1Syntax = ScriptEngine.ValidateSyntax(formalAct1Js);
        Assert(act1Syntax.Ok, $"Act1MissionCatalog.RenderDeclarativeScript must produce valid JS, got: {act1Syntax.Error}");
        Assert(formalAct1Js.Contains("追尋巨獸的蹤跡", StringComparison.Ordinal)
            && formalAct1Js.Contains("MultiplexPortal", StringComparison.Ordinal)
            && formalAct1Js.Contains("CanopyRitualAltar", StringComparison.Ordinal)
            && formalAct1Js.Contains("VoodooKing", StringComparison.Ordinal)
            && formalAct1Js.Contains("a1_geonor_loot\", optional: true", StringComparison.Ordinal)
            && !formalAct1Js.Contains("a1_geonor_turnin", StringComparison.Ordinal),
            "Formal Act 1 mission script must match live-verified Act 1 steps without bogus G1_15 HoodedMentor turn-in");

        var manorDoor = MakeEntity(
            id: 615, grid: new Vector2(500f, 500f), category: Poe2Live.EntityCategory.Object,
            metadata: "Metadata/Terrain/Gallows/Act1/1_15/Objects/ManorDoor");
        Assert(!Modules.NavigatorService.IsAccidentalInteractRisk(manorDoor),
            "Regular walkable/openable Door must not be treated as accidental-interact deflection hitbox");

        var fullBagOcc = new bool[60];
        var fullBagItems = new List<MemoryItemSnapshot>();
        for (int c = 0; c < 11; c++)
        {
            fullBagItems.Add(new MemoryItemSnapshot(0x1000 + c, 1, c, 0, 1, 5, "Metadata/Items/Flasks/FourFlaskLife3", "Flask", "FourFlaskLife3", 1, MemoryItemRarity.Normal, true, 15, 10, 0, MemoryItemFlags.None, Array.Empty<MemoryItemMod>(), Array.Empty<MemoryItemMod>()));
            for (int r = 0; r < 5; r++)
                fullBagOcc[r * 12 + c] = true;
        }
        var fullPinv = new PersistentInventorySnapshot(
            HasData: true,
            BagWidth: 12,
            BagHeight: 5,
            OccupiedBagCells: 55,
            TotalBagCells: 60,
            BagOccupancy: fullBagOcc,
            BackpackItems: fullBagItems,
            EquippedItems: new Dictionary<string, MemoryItemSnapshot>(),
            FlaskItems: Array.Empty<MemoryItemSnapshot>(),
            CursorItem: null,
            EquippedSkillGems: Array.Empty<MemoryItemSnapshot>());
        var fullSnap = snapFloor1 with { AreaCode = "G1_14", PersistentInventory = fullPinv };
        var bagInput = new TestRecordingInput();
        var bagClock = new VirtualClock(new DateTime(2026, 12, 28, 0, 0, 0, DateTimeKind.Utc));
        var bagRt = new MockClipboardRuntime(bagInput, bagClock) { CurrentSnapshot = fullSnap };
        var bagApi = new ScriptHostApi(bagRt, new ScriptStorage(Path.Combine(Path.GetTempPath(), "poe2_bag_test_" + Guid.NewGuid().ToString("N")[..6])), _ => { }, _ => { }, dryRun: false, CancellationToken.None);
        Assert(bagApi.Mission.VerifyBackpackActuallyFullBeforePortal("test_full_bag") && bagInput.Actions.Count == 0,
            $"VerifyBackpackActuallyFullBeforePortal must confirm full bag directly via PersistentInventory without opening UI (actions={bagInput.Actions.Count})");

        var benchChest = MakeEntity(
            id: 616, grid: new Vector2(120f, 120f), category: Poe2Live.EntityCategory.Chest,
            metadata: "Metadata/Chests/Manor/BenchChest01");
        Assert(PerceptionProjection.ClassifyInteractable(benchChest, "G1_15", out var benchOk) == InteractableKind.ValuableChest && benchOk,
            "Metadata/Chests/Manor/BenchChest01 must classify as ValuableChest rather than being dropped by CraftingBench decor filter");

        var hangSaw = MakeEntity(
            id: 618, grid: new Vector2(121f, 120f), category: Poe2Live.EntityCategory.Chest,
            metadata: "Metadata/Chests/HangSaw01");
        Assert(PerceptionProjection.ClassifyInteractable(hangSaw, "G1_15", out var sawOk) == InteractableKind.CommonChest && sawOk,
            "Non-chest /Chests/HangSaw01 prop must classify as CommonChest rather than matching /Chests/ folder prefix as ValuableChest");

        var cargoCrate = MakeEntity(
            id: 617, grid: new Vector2(122f, 120f), category: Poe2Live.EntityCategory.Object,
            metadata: "Metadata/MiscellaneousObjects/CargoCrate01");
        Assert(PerceptionProjection.ClassifyInteractable(cargoCrate, "G1_15", out var crateOk) == InteractableKind.ValuableChest && crateOk,
            "Targetable CargoCrate01 object must classify as ValuableChest for automatic crate opening");
        var supplyObj = MakeEntity(
            id: 619, grid: new Vector2(123f, 120f), category: Poe2Live.EntityCategory.Object,
            metadata: "Metadata/MiscellaneousObjects/SupplyCrate01");
        Assert(PerceptionProjection.ClassifyInteractable(supplyObj, "G1_15", out var supObjOk) == InteractableKind.QuestOrPoiObject && supObjOk,
            "Targetable SupplyCrate01 object must classify as QuestOrPoiObject for automatic opening");
        Assert(!Poe2Live.IsBreakableProp("Metadata/Chests/BarrelCrate01"),
            "Crate metadata containing Barrel must not be filtered out as a breakable prop");
        Assert(NavApi.IsMatchingChestLabel("貨箱", "", "ManorChest4")
            && NavApi.IsMatchingChestLabel("寶箱", "", "BenchChest01")
            && !NavApi.IsMatchingChestLabel("宅第壁壘", "Metadata/MiscellaneousObjects/AreaTransition_Animate", "ManorChest4"),
            "Chest label matcher must accept 貨箱/寶箱 and reject unrelated nearby AreaTransition labels");

        var urnOther = MakeEntity(
            id: 620, grid: new Vector2(124f, 120f), category: Poe2Live.EntityCategory.Other,
            metadata: "Metadata/Chests/Manor/Urn2");
        Assert(PerceptionProjection.ClassifyInteractable(urnOther, "G1_15", out var urnOk) == InteractableKind.None && !urnOk,
            "Breakable prop Urn2 categorized as Other under /Chests/ must never re-enter ValuableChest via StandaloneContainerObjectKeywords");

        var gateSnap = snapFloor1 with
        {
            PlayerGrid = new Vector2(490f, 500f),
            Entities = [manorDoor],
        };
        Assert(NavApi.FindBlockingDoorNearGate(gateSnap, (500, 500)) is { Id: 615 },
            "FindBlockingDoorNearGate must detect closed interior ManorDoor right on the gate bridge");

        var floorWalk = new byte[120 * 120];
        for (int y = 5; y < 38; y++)
            for (int x = 10; x < 110; x++)
                floorWalk[y * 120 + x] = 3;
        for (int y = 85; y < 115; y++)
            for (int x = 10; x < 110; x++)
                floorWalk[y * 120 + x] = 3;
        var floorTerrain = new Poe2Live.TerrainData(floorWalk, 120, 120, Revision: 1);
        var multiFloorSnap = snapFloor1 with
        {
            PlayerGrid = new Vector2(20f, 20f),
            Terrain = floorTerrain,
            Landmarks =
            [
                new Poe2Live.Landmark("Stairs Up", "Metadata/Terrain/Manor/StairsUp_01.tdt", new Vector2(40f, 20f), 1),
                new Poe2Live.Landmark("Stairs Down", "Metadata/Terrain/Manor/StairsDown_01.tdt", new Vector2(90f, 20f), 1),
                new Poe2Live.Landmark("Stairs Down", "Metadata/Terrain/Manor/StairsDown_02.tdt", new Vector2(30f, 100f), 1),
            ],
        };
        var pickedDown = MissionApi.FindReachableDescentLandmark(multiFloorSnap);
        Assert(pickedDown is { Center: { X: 90f, Y: 20f } },
            $"FindReachableDescentLandmark must pick current-floor reachable Stairs Down (90,20) over Stairs Up or other-floor stairs, got {pickedDown}");

        var deadEndSnap = multiFloorSnap with { PlayerGrid = new Vector2(30f, 34f) };
        var deadEndInput = new TestRecordingInput();
        var deadEndClock = new VirtualClock(new DateTime(2026, 12, 28, 0, 0, 0, DateTimeKind.Utc));
        var deadEndRt = new MockClipboardRuntime(deadEndInput, deadEndClock) { CurrentSnapshot = deadEndSnap };
        var deadEndApi = new ScriptHostApi(deadEndRt, new ScriptStorage(Path.Combine(Path.GetTempPath(), "poe2_deadend_test_" + Guid.NewGuid().ToString("N")[..6])), _ => { }, _ => { }, dryRun: false, CancellationToken.None);
        var deadEndRes = deadEndApi.Nav.moveTo(30.0, 100.0, new Dictionary<string, object?> { ["timeoutMs"] = 5000, ["arriveDist"] = 12.0 });
        var deadEndReason = deadEndRes.GetType().GetProperty("reason")?.GetValue(deadEndRes)?.ToString();
        Assert(deadEndReason == "unreachable_deadend",
            $"NavApi.moveTo must abort with unreachable_deadend instead of clicking a walled bedroom corner until timeout, got {deadEndReason}");

        var stairTilePts = new List<(int X, int Y)>();
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                stairTilePts.Add((1380 + dx * 23, 2852 + dy * 23));
                stairTilePts.Add((573 + dx * 23, 1724 + dy * 23));
            }
        var clusteredStairs = Poe2Live.ClusterLandmarkTiles(stairTilePts, maxNeighborDist: 92f);
        Assert(clusteredStairs.Count == 2
            && clusteredStairs.Any(c => Vector2.Distance(c.Centroid, new Vector2(1380f, 2852f)) < 5f && c.TileCount == 9)
            && clusteredStairs.Any(c => Vector2.Distance(c.Centroid, new Vector2(573f, 1724f)) < 5f && c.TileCount == 9),
            $"ClusterLandmarkTiles must keep Floor 1 (1380,2852) and Floor 2 (573,1724) stairs separate instead of averaging into void, got count={clusteredStairs.Count}");

        var manorW = 320;
        var manorH = 320;
        var manorWalk = new byte[manorW * manorH];
        void FillRect(int x0, int y0, int x1, int y1)
        {
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                    manorWalk[y * manorW + x] = 3;
        }
        FillRect(16, 240, 120, 304);
        FillRect(16, 128, 120, 192);
        FillRect(16, 16, 62, 80);
        FillRect(64, 16, 120, 80);
        FillRect(200, 16, 296, 80);
        var manorTerrain = new Poe2Live.TerrainData(manorWalk, manorW, manorH, Revision: 1);

        var manorLandmarks = new List<Poe2Live.Landmark>
        {
            new("Stairs Down", "Metadata/Terrain/Woods/Manor/Interior/Features/ThickWall_StairsDown_Cc_01.tdt", new Vector2(100f, 272f), 9),
            new("Stairs Up", "Metadata/Terrain/Woods/Manor/Interior/Features/ThickWall_AreaTransition_01.tdt", new Vector2(32f, 160f), 4),
            new("Stairs Down", "Metadata/Terrain/Woods/Manor/Interior/Features/ThickWall_StairsDown_Cc_01.tdt", new Vector2(100f, 160f), 9),
            new("Stairs Up", "Metadata/Terrain/Woods/Manor/Interior/Features/ThickWall_AreaTransition_01.tdt", new Vector2(32f, 48f), 4),
            new("Throne of the Wolf", "Metadata/Terrain/Woods/Manor/Features/ArenaTop_01.tdt", new Vector2(100f, 48f), 90),
            new("ArenaBottom_01", "Metadata/Terrain/Woods/Manor/Features/ArenaBottom_01.tdt", new Vector2(248f, 48f), 169),
        };
        var tF1Down = MakeEntity(95, new Vector2(100f, 272f), Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition_Animate");
        var tF2Up = MakeEntity(945, new Vector2(32f, 160f), Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition_Animate");
        var tF2Down = MakeEntity(1053, new Vector2(100f, 160f), Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition_Animate");
        var tF3Up = MakeEntity(734, new Vector2(32f, 48f), Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition_Animate");
        var tF3Elev = MakeEntity(555, new Vector2(100f, 48f), Poe2Live.EntityCategory.Transition, "Metadata/Terrain/Gallows/Act1/1_15/Objects/BossElevatorTransitionDown");
        var tArenaUp = MakeEntity(604, new Vector2(216f, 48f), Poe2Live.EntityCategory.Transition, "Metadata/Terrain/Gallows/Act1/1_15/Objects/BossElevatorTransitionUp@G1_15|奧格姆宅第");

        var tracker = new ZoneFloorGraphTracker();
        var fg1 = tracker.Observe(0x1515u, "G1_15", new Vector2(96f, 272f), manorTerrain, [tF1Down], manorLandmarks);
        var f1Id = fg1.GetFloorId(new Vector2(40f, 272f));
        var f2Id = fg1.GetFloorId(new Vector2(40f, 160f));
        var f3LeftId = fg1.GetFloorId(new Vector2(32f, 48f));
        var f3RightId = fg1.GetFloorId(new Vector2(100f, 48f));
        var f4BossId = fg1.GetFloorId(new Vector2(248f, 48f));
        Assert(fg1.Floors.Count == 4 && f1Id >= 0 && f2Id >= 0 && f3LeftId >= 0 && f4BossId >= 0
            && f3LeftId == f3RightId && f1Id != f2Id && f2Id != f3LeftId && f3LeftId != f4BossId,
            $"ZoneFloorGraph must partition 4 floors and bridge 2-cell closed door on Floor 3, got floors={fg1.Floors.Count} ids=({f1Id},{f2Id},{f3LeftId}/{f3RightId},{f4BossId})");

        var fg2 = tracker.Observe(0x1515u, "G1_15", new Vector2(34f, 160f), manorTerrain, [tF2Up, tF2Down], manorLandmarks);
        var fg2AtDown = tracker.Observe(0x1515u, "G1_15", new Vector2(98f, 160f), manorTerrain, [tF2Up, tF2Down], manorLandmarks);
        var fg3Land = tracker.Observe(0x1515u, "G1_15", new Vector2(34f, 48f), manorTerrain, Array.Empty<Poe2Live.EntityDot>(), manorLandmarks);
        var fg3Streamed = tracker.Observe(0x1515u, "G1_15", new Vector2(36f, 48f), manorTerrain, [tF3Up, tF3Elev], manorLandmarks);

        Assert(fg3Streamed.IsReturnOrBacktrackTransition(734u, tF3Up.Grid, f3LeftId, f4BossId),
            "Delayed-streamed return stairs #734 at Floor 3 landing must be classified as return/backtrack transition");

        var f3Snap = snapFloor1 with
        {
            AreaCode = "G1_15",
            AreaHash = 0x1515u,
            PlayerGrid = new Vector2(36f, 48f),
            Terrain = manorTerrain,
            Entities = [tF3Up, tF3Elev],
            Landmarks = manorLandmarks,
            FloorGraph = fg3Streamed,
        };
        var f3Picked = MissionApi.FindInZoneBossArenaTransition(f3Snap, maxDist: 260f, includeInZoneStairs: true, excludeIds: null, excludeLandingZones: null, goalFloorId: f4BossId);
        Assert(f3Picked is { Id: 555u },
            $"On Floor 3 with empty excludeIds, FindInZoneBossArenaTransition must reject return stairs #734 and pick BossElevatorTransitionDown #555, got {f3Picked?.Id}");

        var f3Excluded = MissionApi.FindInZoneBossArenaTransition(
            f3Snap,
            maxDist: 260f,
            includeInZoneStairs: true,
            excludeIds: new HashSet<uint> { 555u },
            excludeLandingZones: null,
            goalFloorId: f4BossId);
        Assert(f3Excluded is null,
            $"FindInZoneBossArenaTransition must honor excludeIds even when PlanNextTransition selects #555, got {f3Excluded?.Id}");

        var f3OnlyUpSnap = f3Snap with { Entities = [tF3Up] };
        var f3OnlyUpPicked = MissionApi.FindInZoneBossArenaTransition(f3OnlyUpSnap, maxDist: 260f, includeInZoneStairs: true, excludeIds: null, excludeLandingZones: null, goalFloorId: f4BossId);
        Assert(f3OnlyUpPicked is null,
            $"On Floor 3 with only return stairs #734 visible, must return null instead of walking back up to Floor 2, got {f3OnlyUpPicked?.Id}");

        _ = tracker.Observe(0x1515u, "G1_15", new Vector2(100f, 48f), manorTerrain, [tF3Up, tF3Elev], manorLandmarks);
        var fg4Boss = tracker.Observe(0x1515u, "G1_15", new Vector2(218f, 48f), manorTerrain, [tArenaUp], manorLandmarks);
        var edge604Before = fg4Boss.Edges.FirstOrDefault(e => e.TransitionId == 604u);
        Assert(edge604Before is not null && edge604Before.PairedReturnId == 555u && edge604Before.ToFloorId == f3LeftId,
            $"BossArena return elevator #604 must pair with #555 back to Floor 3 ({f3LeftId}), got paired={edge604Before?.PairedReturnId} to={edge604Before?.ToFloorId}");

        var arrivalsBeforeCheckpoint = fg4Boss.Arrivals.Count;
        var fgBackF1 = tracker.Observe(0x1515u, "G1_15", new Vector2(40f, 272f), manorTerrain, [tF1Down], manorLandmarks);
        var edge604After = fgBackF1.Edges.FirstOrDefault(e => e.TransitionId == 604u);
        Assert(edge604After is not null && edge604After.PairedReturnId == 555u && edge604After.ToFloorId == f3LeftId
            && fgBackF1.Arrivals.Count == arrivalsBeforeCheckpoint,
            $"Near-transition checkpoint respawn from (218,48) to Floor 1 must not overwrite paired #604 or add bogus arrival, got to={edge604After?.ToFloorId} arrivals={fgBackF1.Arrivals.Count}/{arrivalsBeforeCheckpoint}");

        var edge95 = fgBackF1.Edges.FirstOrDefault(e => e.TransitionId == 95u);
        Assert(edge95 is not null && edge95.PairedReturnId == 945u && edge95.ToFloorId == f2Id,
            $"Checkpoint jump back to Floor 1 must not corrupt downward edge #95, got paired={edge95?.PairedReturnId} to={edge95?.ToFloorId}");

        var bfsPlan = fgBackF1.PlanNextTransition(f4BossId, new Vector2(40f, 272f));
        Assert(bfsPlan.ShouldTakeTransition && bfsPlan.TransitionId == 95u && bfsPlan.Reason == "known_graph_shortest_path",
            $"After learning F1->F2->F3->BossArena, BFS from F1 must directly choose #95, got {bfsPlan}");

        var tF1AltDown = MakeEntity(96, new Vector2(88f, 272f), Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition_Animate");
        _ = tracker.Observe(0x1515u, "G1_15", new Vector2(88f, 272f), manorTerrain, [tF1Down, tF1AltDown], manorLandmarks);
        var fgSymCheck = tracker.Observe(0x1515u, "G1_15", new Vector2(82f, 160f), manorTerrain, [tF2Up, tF2Down], manorLandmarks);
        var edge945Sym = fgSymCheck.Edges.FirstOrDefault(e => e.TransitionId == 945u);
        var edge96Sym = fgSymCheck.Edges.FirstOrDefault(e => e.TransitionId == 96u);
        Assert(edge945Sym is not null && edge945Sym.PairedReturnId == 95u && edge96Sym is not null && edge96Sym.PairedReturnId == 0u,
            $"Second outgoing edge #96 landing near already-paired return #945 must not break symmetric pairing with #95, got 945.paired={edge945Sym?.PairedReturnId} 96.paired={edge96Sym?.PairedReturnId}");

        var manorWalkRev2 = (byte[])manorWalk.Clone();
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
                manorWalkRev2[y * manorW + x] = 3;
        var manorTerrainRev2 = new Poe2Live.TerrainData(manorWalkRev2, manorW, manorH, Revision: 2);
        var fgRev2 = tracker.Observe(0x1515u, "G1_15", new Vector2(40f, 272f), manorTerrainRev2, [tF1Down], manorLandmarks);
        var rev2F3Id = fgRev2.GetFloorId(new Vector2(36f, 48f));
        var rev2F2Id = fgRev2.GetFloorId(new Vector2(40f, 160f));
        var rev2BossId = fgRev2.GetFloorId(new Vector2(248f, 48f));
        var edge734Rev2 = fgRev2.Edges.FirstOrDefault(e => e.TransitionId == 734u);
        Assert(edge734Rev2 is not null && edge734Rev2.ToFloorId == rev2F2Id && fgRev2.IsFloorVisited(rev2F2Id)
            && fgRev2.IsReturnOrBacktrackTransition(734u, tF3Up.Grid, rev2F3Id, rev2BossId),
            $"Terrain revision renumber must remap delayed return edge #734 ToFloorId to {rev2F2Id}, got {edge734Rev2?.ToFloorId}");

        var manorWalkRev3 = (byte[])manorWalkRev2.Clone();
        for (int y = 16; y < 80; y++)
            for (int x = 200; x < 296; x++)
                manorWalkRev3[y * manorW + x] = 0;
        var manorTerrainRev3 = new Poe2Live.TerrainData(manorWalkRev3, manorW, manorH, Revision: 3);
        var fgRev3 = tracker.Observe(0x1515u, "G1_15", new Vector2(40f, 272f), manorTerrainRev3, [tF1Down], manorLandmarks);
        var edge555Rev3 = fgRev3.Edges.FirstOrDefault(e => e.TransitionId == 555u);
        var edge604Rev3 = fgRev3.Edges.FirstOrDefault(e => e.TransitionId == 604u);
        Assert(edge555Rev3 is not null && edge555Rev3.ToFloorId == -1 && edge604Rev3 is not null && edge604Rev3.FromFloorId == -1,
            $"Removing BossArena floor in Revision 3 must reset #555.ToFloorId and #604.FromFloorId to -1, got to={edge555Rev3?.ToFloorId} from={edge604Rev3?.FromFloorId}");

        var tExitSameId = MakeEntity(95, new Vector2(100f, 272f), Poe2Live.EntityCategory.Transition, "Metadata/MiscellaneousObjects/AreaTransition_Animate@G1_14|宅第壁壘");
        var f1ExitSnap = f3Snap with
        {
            PlayerGrid = new Vector2(40f, 272f),
            Entities = [tExitSameId],
            FloorGraph = fgBackF1,
        };
        var pickedExit = MissionApi.FindInZoneBossArenaTransition(f1ExitSnap, maxDist: 260f, includeInZoneStairs: true, excludeIds: null, excludeLandingZones: null, goalFloorId: f4BossId);
        Assert(pickedExit is null,
            $"FindInZoneBossArenaTransition must still reject ExitZone transition even if graph BFS points at its id, got {pickedExit?.Id}");

        var sameAreaPortalDir = ZoneFloorGraphTracker.ClassifyTransitionDirection(
            "Metadata/Terrain/Gallows/PortalToArena@G1_15|奧格姆宅第",
            new Vector2(100f, 48f),
            "G1_15",
            manorLandmarks);
        Assert(sameAreaPortalDir != FloorTransitionDirection.ExitZone,
            $"Same-area @G1_15 portal transition must not be classified as ExitZone, got {sameAreaPortalDir}");

        var f2LandmarksTwo = new List<Poe2Live.Landmark>(manorLandmarks)
        {
            new("Stairs Down", "Metadata/Terrain/Woods/Manor/Interior/Features/ThickWall_StairsDown_Cc_01.tdt", new Vector2(114f, 184f), 9),
        };
        var f2SnapForLm = f3Snap with { PlayerGrid = new Vector2(40f, 160f), Landmarks = f2LandmarksTwo, FloorGraph = fg2 };
        var f2DownLm = MissionApi.FindReachableDescentLandmark(f2SnapForLm);
        Assert(f2DownLm is { Center: { X: 100f, Y: 160f } },
            $"FindReachableDescentLandmark via FloorGraph must pick Floor 2 Stairs Down (100,160), got {f2DownLm}");

        var f2DownLmAlt = MissionApi.FindReachableDescentLandmark(
            f2SnapForLm,
            excludeLandingZones: [new Vector2(100f, 160f)],
            visitedLandmarks: null);
        Assert(f2DownLmAlt is null,
            $"Excluding (100,160) with 160-cell radius excludes close (114,184) too, got {f2DownLmAlt}");

        var f2DownLmTwoFar = f2SnapForLm with
        {
            Landmarks =
            [
                new("Stairs Down", "Metadata/Terrain/Woods/Manor/Interior/Features/ThickWall_StairsDown_Cc_01.tdt", new Vector2(60f, 132f), 9),
                new("Stairs Down", "Metadata/Terrain/Woods/Manor/Interior/Features/ThickWall_StairsDown_Cc_01.tdt", new Vector2(118f, 188f), 9),
            ],
        };
        var f2DownLmSecond = MissionApi.FindReachableDescentLandmark(
            f2DownLmTwoFar,
            excludeLandingZones: [new Vector2(0f, 0f)],
            visitedLandmarks: null);
        Assert(f2DownLmSecond is { Center: { X: 118f, Y: 188f } },
            $"FindReachableDescentLandmark must skip excluded first landmark (60,132) and return second same-floor landmark (118,188), got {f2DownLmSecond}");
    }

    private static void TestAct2LiveHardening()
    {
        // 1) Act2MissionCatalog single source renders valid declarative JS with live-verified G2_1 steps
        var formalAct2Js = Act2MissionCatalog.RenderDeclarativeScript();
        var act2Syntax = ScriptEngine.ValidateSyntax(formalAct2Js);
        Assert(act2Syntax.Ok, $"Act2MissionCatalog.RenderDeclarativeScript must produce valid JS, got: {act2Syntax.Error}");
        Assert(formalAct2Js.Contains("MarakethVastiriOutskirts", StringComparison.Ordinal)
            && formalAct2Js.Contains("RathbreakerBoss", StringComparison.Ordinal)
            && formalAct2Js.Contains("撕裂者", StringComparison.Ordinal)
            && formalAct2Js.Contains("阿杜拉車隊", StringComparison.Ordinal)
            && formalAct2Js.Contains("Raiders Cliffs", StringComparison.Ordinal),
            "Formal Act 2 mission script must include live-verified G2_1 Zarka, Rathbreaker, Raiders Cliffs, and Ardura Caravan");

        // 2) CampaignProgressReconciler supports G2_* adjacency, Traditional Chinese quest sync, and C_G2_* normalization
        var a2Milestones = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var a2Wm = new WorldMapSnapshot(
            HasData: true,
            IsWorldScreenOpen: true,
            ActiveActIndex: 1,
            CanvasWidth: 2560f,
            CanvasHeight: 1600f,
            Quests: [new WorldMapQuestEntry("獲得通行許可", "擊敗撕裂者", false)],
            Pins:
            [
                new("G2_1", "瓦斯提里郊區", 2, false, true, true, true, 2105f, 1108f, 122f, 122f),
                new("G2_town", "阿杜拉車隊", 2, true, true, false, true, 1952f, 1059f, 122f, 122f),
            ],
            ActTabs:
            [
                new(0, "第 1 章", 1310f, 87f, 104f, 37f),
                new(1, "第 2 章", 1430f, 87f, 104f, 37f),
            ]);
        CampaignProgressReconciler.ReconcileCompletedMilestones(
            a2Wm,
            "G2_1",
            a2Milestones,
            [new Poe2Live.QuestEntry("ui_quest_1", "擊敗撕裂者", "", 1, false)]);
        Assert(a2Milestones.Contains("a2_outskirts_zarka") && !a2Milestones.Contains("a2_rathbreaker"),
            "G2_1 active quest '擊敗撕裂者' must mark a2_outskirts_zarka done without prematurely marking a2_rathbreaker");
        CampaignProgressReconciler.ReconcileCompletedMilestones(
            a2Wm,
            "G2_1",
            a2Milestones,
            [new Poe2Live.QuestEntry("ui_quest_1", "和札卡交談", "", 1, false)]);
        Assert(a2Milestones.Contains("a2_rathbreaker") && !a2Milestones.Contains("a2_outskirts_zarka_turnin"),
            "G2_1 active quest '和札卡交談' must mark a2_rathbreaker done while keeping a2_outskirts_zarka_turnin pending");
        Assert(formalAct2Js.Contains("a2_outskirts_zarka_turnin", StringComparison.Ordinal),
            "Formal Act 2 mission script must include Zarka turn-in step after defeating Rathbreaker");
        Assert(CampaignProgressReconciler.ShortestHopDistance("G1_town", "G2_1") == 1
            && CampaignProgressReconciler.ShortestHopDistance("C_G2_1", "G2_10_2") == 3
            && CampaignProgressReconciler.ShortestHopDistance("G2_12", "G2_town") == 1,
            "Act 2 adjacency must link G1_town<->G2_1 and normalize C_G2_* and G2_12 aliases across G2_town hub");

        // 2b) Hairpin-corner PurePursuit lookahead must stop at the corner vertex instead of cutting across a chasm
        var hairpinW = 60;
        var hairpinH = 60;
        var hairpinWalk = new byte[hairpinW * hairpinH];
        // Build an L/hairpin bridge: (10,20) -> (22,20) -> (14,32) with empty chasm inside the bend
        for (int x = 10; x <= 24; x++)
            for (int y = 19; y <= 21; y++)
                hairpinWalk[y * hairpinW + x] = 5;
        for (int s = 0; s <= 12; s++)
        {
            int bx = (int)MathF.Round(22 - s * (8f / 12f));
            int by = 20 + s;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    hairpinWalk[(by + dy) * hairpinW + (bx + dx)] = 5;
        }
        var hairpinTerrain = new Poe2Live.TerrainData(hairpinWalk, hairpinW, hairpinH, Revision: 1);
        var hairpinPts = new List<(int X, int Y)> { (10, 20), (22, 20), (14, 32) };
        var cornerPick = NavApi.SelectPurePursuitLookahead(
            hairpinTerrain, hairpinPts, 0, new System.Numerics.Vector2(10, 20), new System.Numerics.Vector2(10, 20), 22f, out _);
        Assert(cornerPick.X == 22 && cornerPick.Y == 20,
            $"SelectPurePursuitLookahead must stop at sharp hairpin corner (22,20) instead of cutting across chasm, got ({cornerPick.X},{cornerPick.Y})");

        // 2c) Narrow elevated bridge: coarse A* lifting must center along the bridge instead of hugging the -X railing,
        // and PurePursuit must cap lookahead <= 14 cells on narrow bridges to avoid railing-piercing clicks.
        var nbW = 400;
        var nbH = 400;
        var nbWalk = new byte[nbW * nbH];
        for (int y = 40; y <= 360; y++)
            for (int x = 100; x <= 105; x++)
                nbWalk[y * nbW + x] = (byte)(x is 100 or 105 ? 1 : 2);
        var nbClearance = POE2Radar.Core.Pathfinding.AStarPathfinder.ComputeWallClearanceCost(nbWalk, nbW, nbH);
        var nbRes = POE2Radar.Core.Pathfinding.AStarPathfinder.FindGlobalPath(nbWalk, nbW, nbH, 102, 340, 102, 60, nbClearance, dangerWeight: 1.5f);
        Assert(nbRes is { ReachedGoal: true, Path.Points.Count: > 5 },
            "FindGlobalPath must cross the 6-cell vertical bridge");
        var midPts = nbRes!.Value.Path.Points.Where(p => p.Y >= 100 && p.Y <= 240).ToList();
        var avgBridgeX = midPts.Average(p => (float)p.X);
        Assert(avgBridgeX >= 101.4f && avgBridgeX <= 103.6f,
            $"FindGlobalPath must center lifted bridge waypoints instead of hugging x=100 edge, got avgX={avgBridgeX:F2}");
        var nbTerrain = new Poe2Live.TerrainData(nbWalk, nbW, nbH, Revision: 1);
        var nbPts = new List<(int X, int Y)> { (102, 200), (102, 160) };
        var nbPick = NavApi.SelectPurePursuitLookahead(
            nbTerrain, nbPts, 0, new System.Numerics.Vector2(102, 200), new System.Numerics.Vector2(102, 200), 22f, out var nbVis);
        var nbDist = (new System.Numerics.Vector2(nbPick.X, nbPick.Y) - new System.Numerics.Vector2(102, 200)).Length();
        Assert(nbVis && nbDist <= 14.5f && nbWalk[nbPick.Y * nbW + nbPick.X] >= 2,
            $"SelectPurePursuitLookahead on narrow bridge must stay <= 14.5 cells on center clearance>=2, got ({nbPick.X},{nbPick.Y}) d={nbDist:F1} vis={nbVis}");
        Assert(a2Wm.FindActTab(1)?.Label == "第 2 章",
            "WorldMapSnapshot.FindActTab must locate Act 2 tab metadata");

        // 3) BossStrategyRegistry matches live RathbreakerBoss metadata & keeps PrioritizeAdds=true for melee hyena swarms
        var rbStrat = BossStrategyRegistry.Match("Metadata/Monsters/HyenaMonster/RathbreakerBoss@16", "G2_1");
        Assert(rbStrat.Id == "a2_rathbreaker" && rbStrat.NameZh == "撕裂者" && rbStrat.PrioritizeAdds && rbStrat.PreferredMinRange >= 26f,
            $"RathbreakerBoss must match a2_rathbreaker ('撕裂者') with PrioritizeAdds=true and minRange>=26, got {rbStrat.Id}/{rbStrat.NameZh}/adds={rbStrat.PrioritizeAdds}/min={rbStrat.PreferredMinRange}");

        // 3b) Dynamic Metadata/Effects/Effect at d=4.9, age=162ms with no boss action must promote to hazard (V3 F186 regression)
        var fxWorld = new WorldModel();
        var vtFx = new TargetVelocityTracker();
        var farRbBoss = MakeEntity(
            id: 589, grid: new Vector2(140f, 100f), category: Poe2Live.EntityCategory.Monster,
            metadata: "Metadata/Monsters/HyenaMonster/RathbreakerBoss@16", hpCur: 7000, hpMax: 9280, rarity: Poe2Live.Rarity.Unique, isBoss: true);
        var closeDynFx = MakeEntity(
            id: 0xC0000101u, grid: new Vector2(104.7f, 100f), category: Poe2Live.EntityCategory.Other,
            metadata: "Metadata/Effects/Effect");
        vtFx.Observe(1000, [(closeDynFx.Id, closeDynFx.Grid)]);
        vtFx.Observe(1162, [(closeDynFx.Id, closeDynFx.Grid)]);
        fxWorld.Update(new WorldFrameInput(true, new AreaIdentity("G2_1", 123), 1,
            new Vector2(100f, 100f), new Poe2Live.Vitals(290, 290, 338, 338, 159, 159),
            [farRbBoss, closeDynFx], Array.Empty<Poe2Live.Landmark>(), null, null, null, null));
        var fxHaz = WorldModel.SynthesizeActionAndVelocityHazards(
            fxWorld.FindGroundHazards(80f), [farRbBoss, closeDynFx], new Vector2(100f, 100f), vtFx, 0f);
        Assert(fxHaz.Any(h => h.EntityId == closeDynFx.Id),
            $"Close dynamic Metadata/Effects/Effect (d=4.7, age=162ms) must promote to evasion hazard instead of hz=clear, got count={fxHaz.Count}");

        // 4) WorldModel keeps brand-new HyenaCentaurSpearBallistic (<=450ms, compact 2.2f radius) and drops settled motionless spears (>450ms)
        var spearWorld = new WorldModel();
        var vtSpear = new TargetVelocityTracker();
        var freshSpearEnt = MakeEntity(
            id: 901, grid: new Vector2(101.5f, 100f), category: Poe2Live.EntityCategory.Other,
            metadata: "Metadata/Projectiles/HyenaCentaurSpearBallistic");
        var staleSpearEnt = MakeEntity(
            id: 902, grid: new Vector2(100f, 101.5f), category: Poe2Live.EntityCategory.Other,
            metadata: "Metadata/Projectiles/HyenaCentaurSpearBallistic");
        vtSpear.Observe(2500, [(902u, new Vector2(100f, 101.5f))]);
        vtSpear.Observe(3200, [(902u, new Vector2(100f, 101.5f))]);
        vtSpear.Observe(3000, [(901u, new Vector2(101.5f, 100f))]);
        vtSpear.Observe(3200, [(901u, new Vector2(101.5f, 100f))]);
        var rbBoss = MakeEntity(
            id: 589, grid: new Vector2(115f, 100f), category: Poe2Live.EntityCategory.Monster,
            metadata: "Metadata/Monsters/HyenaMonster/RathbreakerBoss@16", hpCur: 7000, hpMax: 9280, rarity: Poe2Live.Rarity.Unique, isBoss: true);
        spearWorld.Update(new WorldFrameInput(true, new AreaIdentity("G2_1", 123), 1,
            new Vector2(100f, 100f), new Poe2Live.Vitals(278, 278, 334, 334, 159, 159),
            [rbBoss, freshSpearEnt, staleSpearEnt], Array.Empty<Poe2Live.Landmark>(), null, null, null, null));
        var spearHaz = spearWorld.FindGroundHazards(80f);
        var filteredSpearHaz = WorldModel.SynthesizeActionAndVelocityHazards(
            spearHaz, [rbBoss, freshSpearEnt, staleSpearEnt], new Vector2(100f, 100f), vtSpear, 0f);
        var keptSpear = filteredSpearHaz.FirstOrDefault(h => h.EntityId == 901u);
        Assert(keptSpear.EntityId == 901u && keptSpear.Radius <= 2.5f && !filteredSpearHaz.Any(h => h.EntityId == 902u),
            $"WorldModel must keep brand-new HyenaCentaurSpearBallistic (#901, R<=2.5) and drop settled motionless spear (#902), got=[{string.Join(",", filteredSpearHaz.Select(h => $"{h.EntityId}:R={h.Radius:F1}"))}]");

        // 5) MissionApi.FindNearbyQuestInteractable must never auto-click camp Stash
        var campStash = MakeEntity(
            id: 141, grid: new Vector2(105f, 100f), category: Poe2Live.EntityCategory.Other,
            metadata: "Metadata/MiscellaneousObjects/Stash");
        var campSnap = new ScriptGameSnapshot(
            true, true, "G2_1", 16, 123, false, new Vector2(100f, 100f), default, "Hero", 19, null,
            [campStash], Array.Empty<Poe2Live.Landmark>(), null, 0, static (_, _) => true, null, 0, 0, 1920, 1080);
        Assert(MissionApi.FindNearbyQuestInteractable(campSnap, new HashSet<uint>(), maxDist: 48.0, includeCommonChests: true) is null,
            "FindNearbyQuestInteractable must ignore camp Stash entities");

        // 6) Cliff turret keepout: unwalkable high-ground javelin archers are carved out as cliff turrets,
        //    walkable arena-floor minions stay targetable, and HazardEscape steers away from the cliff rim.
        const int cw = 200, ch = 200;
        var cWalk = new byte[cw * ch];
        for (int y = 40; y <= 140; y++)
            for (int x = 40; x <= 140; x++)
                cWalk[y * cw + x] = 5;
        var cliffTerrain = new Poe2Live.TerrainData(cWalk, cw, ch, 0);
        var cliffArcher1 = MakeEntity(
            id: 603, grid: new Vector2(160f, 110f), category: Poe2Live.EntityCategory.Monster,
            metadata: "Metadata/Monsters/HyenaMonster/HyenaCentaurSpearBossMinion_@16", hpCur: 316, hpMax: 316);
        var cliffArcher2 = MakeEntity(
            id: 604, grid: new Vector2(160f, 110f), category: Poe2Live.EntityCategory.Monster,
            metadata: "Metadata/Monsters/HyenaMonster/HyenaCentaurSpearBossMinion_@16", hpCur: 316, hpMax: 316);
        var floorSpearMinion = MakeEntity(
            id: 593, grid: new Vector2(95f, 95f), category: Poe2Live.EntityCategory.Monster,
            metadata: "Metadata/Monsters/HyenaMonster/HyenaCentaurSpearBossMinion_@16", hpCur: 222, hpMax: 316);
        var cliffSnap = new ScriptGameSnapshot(
            true, true, "G2_1", 16, 123, false, new Vector2(130f, 110f), default, "Hero", 20, null,
            [cliffArcher1, cliffArcher2, floorSpearMinion], Array.Empty<Poe2Live.Landmark>(), cliffTerrain, 0,
            (gx, gy) => cliffTerrain.IsWalkable(gx, gy), null, 0, 0, 1920, 1080);
        var cliffs = POE2Radar.Overlay.Combat.UnifiedCombatService.ExtractCliffTurretKeepoutZones(cliffSnap, 140f);
        Assert(cliffs.Count == 1 && MathF.Abs(cliffs[0].X - 160f) < 0.5f,
            $"ExtractCliffTurretKeepoutZones must dedup unwalkable cliff archers to 1 point and skip walkable floor minion, got count={cliffs.Count}");
        Assert(!POE2Radar.Overlay.Combat.UnifiedCombatService.IsUnwalkableCliffMonster(cliffTerrain, floorSpearMinion)
            && POE2Radar.Overlay.Combat.UnifiedCombatService.IsUnwalkableCliffMonster(cliffTerrain, cliffArcher1),
            "Walkable floor spear minion must remain targetable while unwalkable cliff archer is treated as cliff turret");
        var cliffMap = BossSafeArenaMap.Build(123, cliffTerrain, new Vector2(90f, 90f), cliffHazardPoints: cliffs, cliffExcludeRadius: 42f);
        Assert(cliffMap is not null && cliffMap.SafeCenter.X < 118f,
            $"BossSafeArenaMap must carve out cliff rim so SafeCenter stays in lower-mid bowl, got {(cliffMap?.SafeCenter.ToString() ?? "null")}");
        var cliffTrig = new GroundHazard(
            777, "Metadata/Effects/Effect", "BossEffect", new Vector2(130f, 110f),
            Radius: 8f, ThreatWeight: 3.5f, DistanceFromPlayer: 0f,
            Shape: HazardShapeKind.Circle, TimeToImpactMs: 160f);
        var escPlan = TacticalPositioningEngine.PlanHazardEscape(
            new Vector2(130f, 110f), cliffTerrain, [cliffTrig], cliffTrig, [new Vector2(105f, 110f)],
            new CombatRangePolicy { PreferredMinRange = 26f, PreferredMaxRange = 44f, MinLandingMonsterClearance = 8f, ForbidRollIntoMonsters = true },
            new CombatEvasionPolicy { Enabled = true, BaseHazardMargin = 3f, MaxHazardMargin = 5f, DodgeRollDistance = 8f },
            canDodgeRoll: true, bossAnchorPos: new Vector2(105f, 110f), arenaOriginPos: new Vector2(90f, 90f),
            cliffHazardPoints: cliffs);
        Assert(escPlan.Kind != PositioningMoveKind.NoSafeEscape && escPlan.TargetGrid.X < 130f,
            $"HazardEscape near east cliff (d=30 to archer @160) must steer away from cliff (x<130), got {escPlan.Kind} -> ({escPlan.TargetGrid.X:F1},{escPlan.TargetGrid.Y:F1})");

        // 7) InputArbiter: HazardDodge waits behind an active Survival tap instead of dropping dodge with preempted_by_survival
        var testClock = new VirtualClock(new DateTime(2026, 12, 28, 7, 0, 0, DateTimeKind.Utc));
        var recInp = new TestRecordingInput();
        using var arb = new InputArbiter(recInp, testClock, maxActionsPerSecond: 30);
        using var survEntered = new ManualResetEventSlim(false);
        using var survRelease = new ManualResetEventSlim(false);
        var survJob = Task.Run(() => arb.Execute(InputPriority.Survival, inp =>
        {
            survEntered.Set();
            survRelease.Wait(2000);
            inp.Tap(0x31, 10, CancellationToken.None);
        }));
        Assert(survEntered.Wait(1000), "Survival job must enter gate");
        var combatBlocked = arb.ExecuteDetailed(InputPriority.Combat, inp => inp.Tap(0x52, 10, CancellationToken.None));
        Assert(!combatBlocked.Accepted && combatBlocked.Reason == "preempted_by_survival",
            $"Combat must still be preempted by active Survival, got {combatBlocked.Accepted}/{combatBlocked.Reason}");
        var dodgeJob = Task.Run(() => arb.ExecuteDetailed(InputPriority.HazardDodge, inp => inp.Tap(0x20, 10, CancellationToken.None)));
        Thread.Sleep(25);
        survRelease.Set();
        Assert(survJob.Wait(2000) && dodgeJob.Wait(2000) && dodgeJob.Result.Accepted,
            $"HazardDodge must wait for active Survival tap and execute instead of dropping, got {dodgeJob.Result.Accepted}/{dodgeJob.Result.Reason}");

        // 8) Cross-act fallback sell town resolution: Act 2 with locked G2_town falls back to unlocked G1_town
        var lockedG2Wm = new WorldMapSnapshot(
            HasData: true, IsWorldScreenOpen: false, ActiveActIndex: 1, CanvasWidth: 2560f, CanvasHeight: 1600f,
            Quests: Array.Empty<WorldMapQuestEntry>(),
            Pins:
            [
                new("G1_town", "皆伐營地", 1, true, true, true, true, 100f, 100f, 122f, 122f),
                new("G2_town", "阿杜拉車隊", 2, true, true, false, false, 1952f, 1059f, 122f, 122f),
                new("G2_1", "瓦斯提里郊區", 2, false, true, true, true, 2105f, 1108f, 122f, 122f),
            ],
            ActTabs: a2Wm.ActTabs);
        Assert(MissionApi.ResolveActTownAreaCode("G2_1") == "G2_town"
            && MissionApi.ResolveActTownAreaCode("C_G2_5_1") == "C_G2_town"
            && MissionApi.ResolveFallbackSellTown(lockedG2Wm, "G2_1") == "G1_town",
            "ResolveActTownAreaCode/ResolveFallbackSellTown must resolve G2_1 -> G1_town when G2_town is locked");
        var unlockedG1AndG2Wm = new WorldMapSnapshot(
            HasData: true, IsWorldScreenOpen: false, ActiveActIndex: 1, CanvasWidth: 2560f, CanvasHeight: 1600f,
            Quests: Array.Empty<WorldMapQuestEntry>(),
            Pins:
            [
                new("G1_town", "皆伐營地", 1, true, true, true, true, 100f, 100f, 122f, 122f),
                new("G2_town", "阿杜拉車隊", 2, true, true, true, true, 1952f, 1059f, 122f, 122f),
                new("G2_1", "瓦斯提里郊區", 2, false, true, true, true, 2105f, 1108f, 122f, 122f),
            ],
            ActTabs: a2Wm.ActTabs);
        Assert(MissionApi.ResolveFallbackSellTown(unlockedG1AndG2Wm, "G2_town") == "G1_town"
            && MissionApi.ResolveFallbackSellTown(unlockedG1AndG2Wm, "G2_1") == "G2_town",
            "ResolveFallbackSellTown must exclude current town and pick highest unlocked act town <= current act");

        // 9a) Act 2 Release v2.0.0 Catalog, G2_12 Dreadnought split, 3-relic Horn gate, Tor Gul, Epilogue, and ModeRegistry route
        Assert(Act2MissionCatalog.FormalScriptVersion == "2.0.0",
            $"Act2MissionCatalog.FormalScriptVersion must be 2.0.0, got {Act2MissionCatalog.FormalScriptVersion}");
        Assert(formalAct2Js.Contains("v2.0.0", StringComparison.Ordinal),
            "Rendered Act 2 declarative script must announce v2.0.0");
        var g2121Steps = Act2MissionCatalog.DefaultSteps
            .Where(st => string.Equals(st.ZonePattern, "G2_12_1", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert(g2121Steps.Count == 1
            && g2121Steps[0].Action == "EnterZone"
            && !HtnMissionPlanner.ZoneMatches("G2_12", g2121Steps[0].ZonePattern),
            "G2_12_1 EnterZone must only match G2_12_1 and NEVER intercept live G2_12 Jamanra arena");
        var g212Steps = Act2MissionCatalog.DefaultSteps
            .Where(st => HtnMissionPlanner.ZoneMatches("G2_12", st.ZonePattern))
            .ToList();
        Assert(g212Steps.Any(st => st.Action == "KillBoss" && st.Milestone == "a2_jamanra" && HtnMissionPlanner.ZoneMatches("G2_12_2", st.ZonePattern)),
            "G2_12|G2_12_2 must contain Jamanra KillBoss with milestone a2_jamanra");
        Assert(g212Steps.Any(st => st.Action == "SellInTown" && st.RequireCsv == "a2_jamanra" && st.SkipIfCsv == "a2_travel_act3" && st.ReturnToField == false),
            "G2_12|G2_12_2 must include post-Jamanra SellInTown with returnToField: false");
        Assert(!g212Steps.Any(st => string.Equals(st.Milestone, "a2_travel_act3", StringComparison.OrdinalIgnoreCase)),
            "G2_12|G2_12_2 must NEVER mark a2_travel_act3 prematurely in Dreadnought");
        var torGulStep = Act2MissionCatalog.DefaultSteps.FirstOrDefault(st => st.ZonePattern == "G2_9_2" && st.Action == "KillBoss");
        Assert(torGulStep is not null
            && (torGulStep.TargetPattern?.Contains("GiantSkeletonSnakeBoss", StringComparison.Ordinal) ?? false)
            && (torGulStep.TargetPattern?.Contains("GiantSnakeSkeletonBoss", StringComparison.Ordinal) ?? false),
            "G2_9_2 Tor Gul KillBoss must include GiantSkeletonSnakeBoss|GiantSnakeSkeletonBoss live metadata");
        var townHornStep = Act2MissionCatalog.DefaultSteps.FirstOrDefault(st =>
            st.ZonePattern == "G2_town" && st.Action == "EnterZone" && st.SkipIfCsv == "a2_horn_blown");
        var g23HornStep = Act2MissionCatalog.DefaultSteps.FirstOrDefault(st =>
            HtnMissionPlanner.ZoneMatches("G2_3", st.ZonePattern) && st.Action == "Interact" && st.Milestone == "a2_horn_blown");
        Assert(townHornStep?.RequireCsv == "a2_azarian,a2_bone_pits_boss,a2_zalmarath"
            && g23HornStep?.RequireCsv == "a2_azarian,a2_bone_pits_boss,a2_zalmarath",
            $"Horn gate in G2_town and G2_3 must require all 3 relics, got town='{townHornStep?.RequireCsv}', g2_3='{g23HornStep?.RequireCsv}'");
        var revealIdx = -1;
        var travelIdx = -1;
        for (int idx = 0; idx < Act2MissionCatalog.DefaultSteps.Count; idx++)
        {
            var st = Act2MissionCatalog.DefaultSteps[idx];
            if (st.ZonePattern == "G2_town" && st.Milestone == "a2_hooded_reveal") revealIdx = idx;
            if (st.ZonePattern == "G2_town" && st.Milestone == "a2_travel_act3") travelIdx = idx;
        }
        Assert(revealIdx >= 0 && travelIdx > revealIdx
            && Act2MissionCatalog.DefaultSteps[revealIdx].RequireCsv == "a2_jamanra"
            && Act2MissionCatalog.DefaultSteps[travelIdx].RequireCsv == "a2_jamanra,a2_hooded_reveal",
            "G2_town epilogue must sequence a2_hooded_reveal (require a2_jamanra) before a2_travel_act3 (require a2_jamanra,a2_hooded_reveal)");
        var act2FormalProfile = ModeRegistry.GetCampaignProfile("act2_formal_route");
        var campaignMode = ModeRegistry.Get("campaign");
        var campProfileSetting = campaignMode?.Settings.FirstOrDefault(st => st.Key == "campaignProfileId");
        Assert(act2FormalProfile is not null
            && act2FormalProfile.NameEn == "Act 2 Formal Route"
            && act2FormalProfile.NameZh == "第二章正式版路线"
            && act2FormalProfile.CoveredZones.Count == 19
            && act2FormalProfile.CoveredZones.Contains("G2_12")
            && act2FormalProfile.CoveredZones.Contains("G2_13")
            && act2FormalProfile.CoveredZones.Contains("G3_1")
            && (campProfileSetting?.Options?.Any(o => o.Value == "act2_formal_route") ?? false)
            && ModeRegistry.GetCampaignProfile("act1_clearfell") is not null
            && ModeRegistry.GetCampaignProfile("act1_act2_route") is not null,
            "ModeRegistry must register act2_formal_route with all 19 live-verified Act 2 zones while preserving Act 1 routes");

        // 9b) CampaignProgressReconciler second-half Act 2 reconciliation (ZH-TW + EN + G3_1 arrival)
        var hornZh = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CampaignProgressReconciler.ReconcileCompletedMilestones(null, "G2_town", hornZh,
            [new Poe2Live.QuestEntry("q1", "吹響瓦斯提里戰角", "", 1, false)]);
        Assert(hornZh.Contains("a2_azarian") && hornZh.Contains("a2_bone_pits_boss") && hornZh.Contains("a2_zalmarath") && !hornZh.Contains("a2_horn_blown"),
            "Active UI quest '吹響瓦斯提里戰角' must mark all 3 relics done without prematurely marking a2_horn_blown");
        CampaignProgressReconciler.ReconcileCompletedMilestones(null, "G2_town", hornZh,
            [new Poe2Live.QuestEntry("q1", "前往 戴斯哈", "", 1, false)]);
        Assert(hornZh.Contains("a2_horn_blown") && !hornZh.Contains("a2_tor_gul"),
            "Active UI quest '前往 戴斯哈' must mark a2_horn_blown without prematurely marking a2_tor_gul");

        var hornEn = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hornEnWm = new WorldMapSnapshot(true, false, 1, 2560f, 1600f,
            [new WorldMapQuestEntry("Sound the Horn", "", true)], Array.Empty<WorldMapPinSnapshot>(), a2Wm.ActTabs);
        CampaignProgressReconciler.ReconcileCompletedMilestones(hornEnWm, "G2_town", hornEn);
        Assert(hornEn.Contains("a2_horn_blown") && !hornEn.Contains("a2_tor_gul"),
            "Completed EN quest 'Sound the Horn' must mark a2_horn_blown");

        var torGulZh = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CampaignProgressReconciler.ReconcileCompletedMilestones(null, "G2_town", torGulZh,
            [new Poe2Live.QuestEntry("q2", "前往無畏號", "", 1, false)]);
        Assert(torGulZh.Contains("a2_horn_blown") && torGulZh.Contains("a2_tor_gul") && !torGulZh.Contains("a2_jamanra"),
            "Active UI quest '前往無畏號' must mark a2_tor_gul without prematurely marking a2_jamanra");

        var torGulEn = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var torGulEnWm = new WorldMapSnapshot(true, false, 1, 2560f, 1600f,
            [new WorldMapQuestEntry("The Spires of Deshar", "", true)], Array.Empty<WorldMapPinSnapshot>(), a2Wm.ActTabs);
        CampaignProgressReconciler.ReconcileCompletedMilestones(torGulEnWm, "G2_town", torGulEn);
        Assert(torGulEn.Contains("a2_tor_gul") && !torGulEn.Contains("a2_jamanra"),
            "Completed EN quest 'The Spires of Deshar' must mark a2_tor_gul");

        var jamanraZh = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CampaignProgressReconciler.ReconcileCompletedMilestones(null, "G2_town", jamanraZh,
            [new Poe2Live.QuestEntry("q3", "回到阿杜拉車隊，與神龕中的黑衣幽魂交談", "", 1, false)]);
        Assert(jamanraZh.Contains("a2_tor_gul") && jamanraZh.Contains("a2_jamanra") && !jamanraZh.Contains("a2_hooded_reveal"),
            "ZH-TW post-Jamanra shrine quest must mark a2_jamanra without marking a2_hooded_reveal");

        var jamanraEn = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CampaignProgressReconciler.ReconcileCompletedMilestones(null, "G2_town", jamanraEn,
            [new Poe2Live.QuestEntry("q3", "Speak with The Hooded One in the Shrine", "", 1, false)]);
        Assert(jamanraEn.Contains("a2_jamanra") && !jamanraEn.Contains("a2_hooded_reveal"),
            "EN post-Jamanra 'Hooded One in the Shrine' quest must mark a2_jamanra without marking a2_hooded_reveal");

        var revealZh = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CampaignProgressReconciler.ReconcileCompletedMilestones(null, "G2_town", revealZh,
            [new Poe2Live.QuestEntry("q4", "與阿薩拉交談前往風沙沼澤", "", 1, false)]);
        Assert(revealZh.Contains("a2_jamanra") && revealZh.Contains("a2_hooded_reveal") && !revealZh.Contains("a2_travel_act3"),
            "ZH-TW '與阿薩拉...風沙沼澤' quest must mark a2_hooded_reveal without prematurely marking a2_travel_act3");

        var revealEn = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CampaignProgressReconciler.ReconcileCompletedMilestones(null, "G2_town", revealEn,
            [new Poe2Live.QuestEntry("q4", "Speak with Asala to travel to the Sandswept Marsh", "", 1, false)]);
        Assert(revealEn.Contains("a2_jamanra") && revealEn.Contains("a2_hooded_reveal") && !revealEn.Contains("a2_travel_act3"),
            "EN 'Speak with Asala...Sandswept Marsh' quest must mark a2_hooded_reveal without marking a2_travel_act3");

        var act3Arrived = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CampaignProgressReconciler.ReconcileCompletedMilestones(null, "G3_1", act3Arrived);
        Assert(act3Arrived.Contains("a2_horn_blown")
            && act3Arrived.Contains("a2_tor_gul")
            && act3Arrived.Contains("a2_jamanra")
            && act3Arrived.Contains("a2_hooded_reveal")
            && act3Arrived.Contains("a2_travel_act3"),
            "Arriving in G3_1 must backfill a2_horn_blown, a2_tor_gul, a2_jamanra, a2_hooded_reveal, and a2_travel_act3");

        // 9c) UiApi.selectDialog exact-token preference: must pick button [1] "Continue" instead of prose [0]
        var dlgClock = new VirtualClock(new DateTime(2026, 12, 30, 14, 0, 0, DateTimeKind.Utc));
        var dlgInp = new TestRecordingInput();
        var dlgRt = new MockClipboardRuntime(dlgInp, dlgClock)
        {
            CurrentSnapshot = new ScriptGameSnapshot(
                true, true, "G2_town", 32, 0x2222u, false, new Vector2(578f, 264f), default, "Hero", 34,
                new Poe2Live.Vitals(600, 600, 300, 300, 120, 120),
                Array.Empty<Poe2Live.EntityDot>(), Array.Empty<Poe2Live.Landmark>(),
                null, 0, static (_, _) => true, null, 0, 0, 1920, 1080,
                NpcDialog: new Poe2Live.NpcDialogInfo(
                    IsOpen: true,
                    Title: "Sekhema Asala",
                    Options:
                    [
                        new Poe2Live.UiNode(1, "Once you continue to the Sandswept Marsh, you will leave Act 2 behind and begin Act 3. Are you sure you want to proceed?", 400f, 300f, 900f, 120f, true, 2),
                        new Poe2Live.UiNode(2, "Continue", 600f, 700f, 300f, 60f, true, 2),
                    ],
                    CanvasWidth: 2560f,
                    CanvasHeight: 1600f))
        };
        var dlgTempDir = Path.Combine(Path.GetTempPath(), $"poe2radar_a2dlg_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dlgTempDir);
        try
        {
            var dlgStorage = new ScriptStorage(dlgTempDir);
            var dlgCtx = new ScriptHostContext(dlgRt, dlgStorage, _ => { }, _ => { }, dryRun: false, CancellationToken.None);
            var dlgUi = new UiApi(dlgCtx, new InputApi(dlgCtx));
            var selRes = dlgUi.selectDialog("Travel to the Sandswept Marsh|前往風沙沼澤|前往风沙沼泽|Continue|繼續", waitAfterMs: 0);
            var selOpt = selRes.GetType().GetProperty("option")?.GetValue(selRes) as ScriptUiOption;
            var selOk = (bool)(selRes.GetType().GetProperty("ok")?.GetValue(selRes) ?? false);
            Assert(selOk && selOpt is { index: 1, text: "Continue" },
                $"selectDialog must pick exact button [1] 'Continue' instead of narrative body [0], got ok={selOk}, opt={selOpt?.index}:'{selOpt?.text}'");
            var clickAct = dlgInp.Actions.LastOrDefault(a => a.Kind == "click");
            Assert(clickAct is not null && clickAct.X == selOpt!.screenX && clickAct.Y == selOpt.screenY,
                "selectDialog must click the exact center coordinates of button [1]");

            // Pass 2 check: when no exact token matches, visible short button (<=80 chars) beats long body prose (>80 chars)
            dlgInp.Clear();
            dlgRt.CurrentSnapshot = dlgRt.CurrentSnapshot with
            {
                NpcDialog = new Poe2Live.NpcDialogInfo(
                    IsOpen: true,
                    Title: "Sekhema Asala",
                    Options:
                    [
                        new Poe2Live.UiNode(1, "Once you depart for the Sandswept Marsh, the caravan will pack up and sail east across the vast desert dunes.", 400f, 300f, 900f, 120f, true, 2),
                        new Poe2Live.UiNode(2, "Depart to Sandswept Marsh (Act 3)", 600f, 700f, 320f, 60f, true, 2),
                    ],
                    CanvasWidth: 2560f,
                    CanvasHeight: 1600f)
            };
            var selShortRes = dlgUi.selectDialog("Sandswept Marsh", waitAfterMs: 0);
            var selShortOpt = selShortRes.GetType().GetProperty("option")?.GetValue(selShortRes) as ScriptUiOption;
            Assert(selShortOpt is { index: 1 },
                $"selectDialog Pass 2 must prefer short visible button [1] over >80-char narrative [0], got {selShortOpt?.index}:'{selShortOpt?.text}'");
        }
        finally
        {
            try { Directory.Delete(dlgTempDir, true); } catch { }
        }

        // 9d) UnifiedCombatService Jamanra 1% scripted execution handoff (positive + 3 negative guards)
        var jClock = new VirtualClock(new DateTime(2026, 12, 30, 14, 10, 0, DateTimeKind.Utc));
        var jInp = new TestRecordingInput();
        var jTerrain = BuildWalledArena(128, 128, wallRightX: 10);
        var jHubDir = Path.Combine(Path.GetTempPath(), $"poe2radar_a2jam_{Guid.NewGuid():N}");
        Directory.CreateDirectory(jHubDir);
        try
        {
            var jHub = CombatConfigHub.CreateIsolated(jHubDir);
            var jSvc = new UnifiedCombatService(jHub, jClock);
            using var jArb = new InputArbiter(jInp, jClock, maxActionsPerSecond: 30);

            ScriptGameSnapshot MakeJamanraSnap(string areaCode, int bossHpCur, bool asalaTargetable)
            {
                var jBoss = MakeEntity(
                    id: 7001, grid: new Vector2(80f, 64f), category: Poe2Live.EntityCategory.Monster,
                    metadata: "Metadata/Monsters/PerennialKing/PerennialKing@32",
                    hpCur: bossHpCur, hpMax: 118842, isBoss: true, isTargetable: true, rarity: Poe2Live.Rarity.Unique);
                var asalaNpc = MakeEntity(
                    id: 7002, grid: new Vector2(72f, 64f), category: Poe2Live.EntityCategory.Npc,
                    metadata: "Metadata/NPC/Four_Act2/MarakethMatriarchDreadnought_@31",
                    isTargetable: asalaTargetable);
                return new ScriptGameSnapshot(
                    true, true, areaCode, 32, 0xD120u, false, new Vector2(60f, 64f), default, "Hero", 34,
                    new Poe2Live.Vitals(650, 650, 320, 320, 150, 150),
                    [jBoss, asalaNpc], Array.Empty<Poe2Live.Landmark>(),
                    jTerrain, 0, static (_, _) => true, null, 0, 0, 1920, 1080,
                    CapturedAtUtc: jClock.UtcNow);
            }

            var jSpec = new CombatEngagementSpec(
                Caller: "test.jamanra_exec",
                IsBossEncounter: true,
                TargetPattern: "PerennialKing",
                TimeoutMs: 5000);

            // Positive case: G2_12, Jamanra 1170/118842 HP (~0.98%), Asala targetable -> ScriptedExecutionReady
            var posSnap = MakeJamanraSnap("G2_12", 1170, asalaTargetable: true);
            var posRt = new MockClipboardRuntime(jInp, jClock) { CurrentSnapshot = posSnap };
            var posWorld = new WorldModel(jClock);
            posWorld.Update(new WorldFrameInput(true, new AreaIdentity(posSnap.AreaCode, posSnap.AreaHash), 1,
                posSnap.PlayerGrid, posSnap.Vitals, posSnap.Entities, posSnap.Landmarks, posSnap.Terrain, null, null, null));
            var posSess = new CombatSessionState(1, jClock);
            var posTick = jSvc.EvaluateSingleTick(posSnap, posWorld, jArb, jSpec, posSess, posRt, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(posTick.Handled
                && posTick.EncounterOutcome == CombatEncounterOutcome.ScriptedExecutionReady
                && posTick.Trace.ChosenReason == "boss_execution_ready:MarakethMatriarchDreadnought",
                $"G2_12 Jamanra 1% + targetable Asala must return ScriptedExecutionReady, got handled={posTick.Handled}, outcome={posTick.EncounterOutcome}, reason='{posTick.Trace.ChosenReason}'");

            // Encounter loop exit check: RunEncounterLoop must return ScriptedExecutionReady with Defeated=false, ConfirmedKilled=false
            var loopRes = jSvc.RunEncounterLoop(posRt, jArb, jSpec, new CombatSessionState(2, jClock), dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(loopRes.Outcome == CombatEncounterOutcome.ScriptedExecutionReady
                && !loopRes.Defeated
                && !loopRes.ConfirmedKilled
                && loopRes.Reason == "boss_execution_ready:MarakethMatriarchDreadnought",
                $"RunEncounterLoop must exit cleanly on ScriptedExecutionReady without marking Defeated/ConfirmedKilled, got outcome={loopRes.Outcome}, defeated={loopRes.Defeated}, killed={loopRes.ConfirmedKilled}, reason='{loopRes.Reason}'");

            // Negative case 1: 50% HP must NOT trigger ScriptedExecutionReady
            var hp50Snap = MakeJamanraSnap("G2_12", 59421, asalaTargetable: true);
            var hp50Rt = new MockClipboardRuntime(jInp, jClock) { CurrentSnapshot = hp50Snap };
            var hp50World = new WorldModel(jClock);
            hp50World.Update(new WorldFrameInput(true, new AreaIdentity(hp50Snap.AreaCode, hp50Snap.AreaHash), 1,
                hp50Snap.PlayerGrid, hp50Snap.Vitals, hp50Snap.Entities, hp50Snap.Landmarks, hp50Snap.Terrain, null, null, null));
            var hp50Tick = jSvc.EvaluateSingleTick(hp50Snap, hp50World, jArb, jSpec, new CombatSessionState(3, jClock), hp50Rt, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(hp50Tick.EncounterOutcome != CombatEncounterOutcome.ScriptedExecutionReady,
                $"50% HP Jamanra must NOT trigger ScriptedExecutionReady, got {hp50Tick.EncounterOutcome}");

            // Negative case 2: untargetable Asala must NOT trigger ScriptedExecutionReady
            var untargSnap = MakeJamanraSnap("G2_12", 1170, asalaTargetable: false);
            var untargRt = new MockClipboardRuntime(jInp, jClock) { CurrentSnapshot = untargSnap };
            var untargWorld = new WorldModel(jClock);
            untargWorld.Update(new WorldFrameInput(true, new AreaIdentity(untargSnap.AreaCode, untargSnap.AreaHash), 1,
                untargSnap.PlayerGrid, untargSnap.Vitals, untargSnap.Entities, untargSnap.Landmarks, untargSnap.Terrain, null, null, null));
            var untargTick = jSvc.EvaluateSingleTick(untargSnap, untargWorld, jArb, jSpec, new CombatSessionState(4, jClock), untargRt, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(untargTick.EncounterOutcome != CombatEncounterOutcome.ScriptedExecutionReady,
                $"Untargetable Asala must NOT trigger ScriptedExecutionReady, got {untargTick.EncounterOutcome}");

            // Negative case 3: wrong zone G2_3 (Halani Gates) must NOT trigger ScriptedExecutionReady
            var g23Snap = MakeJamanraSnap("G2_3", 1170, asalaTargetable: true);
            var g23Rt = new MockClipboardRuntime(jInp, jClock) { CurrentSnapshot = g23Snap };
            var g23World = new WorldModel(jClock);
            g23World.Update(new WorldFrameInput(true, new AreaIdentity(g23Snap.AreaCode, g23Snap.AreaHash), 1,
                g23Snap.PlayerGrid, g23Snap.Vitals, g23Snap.Entities, g23Snap.Landmarks, g23Snap.Terrain, null, null, null));
            var g23Tick = jSvc.EvaluateSingleTick(g23Snap, g23World, jArb, jSpec, new CombatSessionState(5, jClock), g23Rt, dryRun: false, disableAutoFlask: true, CancellationToken.None);
            Assert(g23Tick.EncounterOutcome != CombatEncounterOutcome.ScriptedExecutionReady,
                $"G2_3 Jamanra must NOT trigger Dreadnought ScriptedExecutionReady, got {g23Tick.EncounterOutcome}");
        }
        finally
        {
            try { Directory.Delete(jHubDir, true); } catch { }
        }
    }

    private sealed record RecordedTestInputAction(string Kind, ushort Vk = 0, MouseButton Button = MouseButton.Left, int X = 0, int Y = 0);

    private sealed class TestRecordingInput : IScriptInput
    {
        public List<RecordedTestInputAction> Actions { get; } = new();
        public Action<ushort>? OnTap { get; set; }
        public Action<MouseButton, int, int>? OnClick { get; set; }

        public void Clear() => Actions.Clear();
        public void KeyDown(ushort vk) => Actions.Add(new("keydown", Vk: vk));
        public void KeyUp(ushort vk) => Actions.Add(new("keyup", Vk: vk));
        public void Tap(ushort vk, int holdMs, CancellationToken ct)
        {
            Actions.Add(new("tap", Vk: vk));
            OnTap?.Invoke(vk);
        }
        public void MouseMove(int screenX, int screenY) => Actions.Add(new("move", X: screenX, Y: screenY));
        public void MouseDown(MouseButton button) => Actions.Add(new("mousedown", Button: button));
        public void MouseUp(MouseButton button) => Actions.Add(new("mouseup", Button: button));
        public void MouseClick(int screenX, int screenY, MouseButton button, int holdMs, CancellationToken ct)
        {
            Actions.Add(new("click", Button: button, X: screenX, Y: screenY));
            OnClick?.Invoke(button, screenX, screenY);
        }
        public void ReleaseAll() => Actions.Add(new("release"));
    }

    private sealed class MockClipboardRuntime : IScriptRuntime
    {
        private readonly IScriptInput _input;
        private readonly IClock _clock;
        private string? _lastClipboard;

        public ScriptGameSnapshot CurrentSnapshot { get; set; } = new(
            false, false, "", 0, 0, false, Vector2.Zero, default, "", 0, null,
            Array.Empty<Poe2Live.EntityDot>(), Array.Empty<Poe2Live.Landmark>(),
            null, 0, static (_, _) => false, null, 0, 0, 1920, 1080);

        public Queue<string> ClipboardQueue { get; } = new();

        public MockClipboardRuntime(IScriptInput input, IClock clock)
        {
            _input = input;
            _clock = clock;
        }

        public ScriptGameSnapshot GetSnapshot() => CurrentSnapshot;
        public IScriptInput Input => _input;
        public IClock Clock => _clock;
        public bool AutoRulesEnabled { get; set; }
        public void SetScriptPathHighlight(List<(int X, int Y)>? path, string? label) { }
        public void ClearClipboard() => _lastClipboard = null;
        public string? ReadClipboardText() => ClipboardQueue.Count > 0 ? ClipboardQueue.Dequeue() : _lastClipboard;
        public void SetClipboardText(string text) => _lastClipboard = text;
    }
}
