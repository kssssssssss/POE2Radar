using System.Numerics;
using Vector2 = System.Numerics.Vector2;

namespace POE2Radar.Core.Agent;

public sealed record AgentTickResult(
    SubsumptionBand Band,
    BtStatus Status,
    AgentIntent Intent,
    UtilityDecisionResult? CombatScores,
    SteeringResult? Steering,
    string ActiveHtnTask,
    string Summary);

public sealed class ReactiveAgentKernel
{
    private readonly UtilityDecisionEngine<CombatUtilityContext> _combatUtility;
    private readonly HtnMissionPlanner _htnPlanner;
    private readonly IBtNode _rootTree;

    public float PreferredMinRange { get; set; } = 26f;
    public float PreferredMaxRange { get; set; } = 46f;
    public float EngageRadius { get; set; } = 56f;
    public float LootPickupRadius { get; set; } = 42f;
    public float ValuableChestRadius { get; set; } = 26f;
    public float CommonChestRadius { get; set; } = 16f;
    public int LootSettleMs { get; set; } = 550;
    public float SteeringStepCells { get; set; } = 14f;

    public ReactiveAgentKernel(
        UtilityDecisionEngine<CombatUtilityContext>? combatUtility = null,
        HtnMissionPlanner? htnPlanner = null)
    {
        _combatUtility = combatUtility ?? CombatUtilityPolicies.CreateDefault();
        _htnPlanner = htnPlanner ?? new HtnMissionPlanner();
        _rootTree = BuildSubsumptionTree();
    }

    public AgentTickResult Step(
        AgentFrame frame,
        LayeredCostmap costmap,
        AgentBlackboard bb,
        IReadOnlyList<MissionStepSpec>? mission = null)
    {
        bb.ActiveIntent = new AgentIntent(SubsumptionBand.Idle, AgentIntentKind.None);
        bb.LastCombatScores = null;
        bb.LastSteering = null;
        bb.ActiveHtnTask = "";
        bb.Set("mission", mission ?? Array.Empty<MissionStepSpec>());

        if (!frame.InGame || frame.IsDead)
        {
            _rootTree.Halt(bb);
            if (frame.IsDead)
                bb.OnPlayerDied();
            return new AgentTickResult(
                SubsumptionBand.Idle,
                BtStatus.Failure,
                bb.ActiveIntent,
                null,
                null,
                "",
                frame.IsDead ? "dead" : "not_in_game");
        }

        if (frame.HasOpenInventoryScan)
        {
            if (frame.BagFillRatio >= _htnPlanner.BagFullThreshold || !frame.CanFit2x2)
                bb.InventoryFullLatched = true;
            else if (frame.BagFillRatio < 0.70f && frame.CanFit2x2)
            {
                bb.InventoryFullLatched = false;
                bb.ConsecutiveFullBagRejects = 0;
            }
        }

        var inCombatNow = !frame.Ui.IsTownArea
            && (costmap.Sample(frame.PlayerGrid).TotalDangerCost >= 0.35f || PickPrimaryTarget(frame, EngageRadius).HasValue);
        if (bb.WasInCombatLastTick && !inCombatNow && !frame.Ui.IsTownArea && !IsBagBlocked(frame, bb))
            bb.LootSettleUntilMs = Math.Max(bb.LootSettleUntilMs, frame.VirtualMs + LootSettleMs);
        bb.WasInCombatLastTick = inCombatNow;

        var ctx = new BtTickContext(frame, costmap, bb);
        var status = _rootTree.Tick(in ctx);
        var intent = bb.ActiveIntent;
        var summary = string.IsNullOrEmpty(intent.Reason) ? intent.Kind.ToString() : $"{intent.Kind}:{intent.Reason}";
        return new AgentTickResult(
            intent.Band,
            status,
            intent,
            bb.LastCombatScores,
            bb.LastSteering,
            bb.ActiveHtnTask,
            summary);
    }

    private IBtNode BuildSubsumptionTree()
    {
        var survivalBand = new ReactiveSequence("Band.Survival",
        [
            new ConditionNode("NeedsLifeFlask", ctx =>
            {
                var threshold = ctx.Frame.HasActiveBoss ? 68f : 55f;
                return !ctx.Frame.Ui.IsTownArea
                    && ctx.Frame.HpPct <= threshold
                    && ctx.Blackboard.UtilityMemory.GetCooldownRemainingMs(CombatUtilityPolicies.ActionUseLifeFlask, 1200, ctx.Frame.VirtualMs) == 0;
            }),
            new ActionNode("UseLifeFlask", ctx =>
            {
                ctx.Blackboard.UtilityMemory.CommitChoice(CombatUtilityPolicies.ActionUseLifeFlask, ctx.Frame.VirtualMs, isOneShot: true);
                ctx.Blackboard.ActiveIntent = new AgentIntent(
                    SubsumptionBand.Survival,
                    AgentIntentKind.UseLifeFlask,
                    Reason: $"hp={ctx.Frame.HpPct:F1}%");
                return BtStatus.Success;
            }),
        ]);

        var interruptBand = new ReactiveSequence("Band.Interrupt",
        [
            new ConditionNode("HasBlockingModal", ctx => ctx.Frame.Ui.HasBlockingModal),
            new ActionNode("DismissBlockingModal", ctx =>
            {
                ctx.Blackboard.ActiveIntent = new AgentIntent(
                    SubsumptionBand.Interrupt,
                    AgentIntentKind.DismissModal,
                    Reason: "blocking_modal");
                return BtStatus.Running;
            }),
        ]);

        var combatAndEvadeBand = new ReactiveSequence("Band.CombatAndEvade",
        [
            new ConditionNode("InDangerOrCombat", ctx =>
                !ctx.Frame.Ui.IsTownArea
                && (ctx.Costmap.Sample(ctx.Frame.PlayerGrid).TotalDangerCost >= 0.35f || PickPrimaryTarget(ctx.Frame, EngageRadius).HasValue)),
            new ActionNode("EvaluateCombatUtility", EvaluateCombatUtility, onHalt: bb => bb.UtilityMemory.ClearActiveAction()),
        ]);

        var lootBand = new ReactiveSequence("Band.Loot",
        [
            new ConditionNode("HasOpportunisticWork", ctx =>
                !ctx.Frame.Ui.IsTownArea
                && HasOpportunisticWork(ctx.Frame, ctx.Costmap, ctx.Blackboard)),
            new ActionNode("RunOpportunistic", RunOpportunistic, onHalt: bb =>
            {
                bb.PendingLootKey = "";
                bb.PendingLootClickCount = 0;
                bb.PendingChestEntityId = 0;
                bb.ActionSupervisor.Cancel("preempted_by_higher_band");
            }),
        ]);

        var objectiveBand = new ReactiveSequence("Band.Objective",
        [
            new ConditionNode("HasMissionSteps", ctx =>
                ctx.Blackboard.TryGet<IReadOnlyList<MissionStepSpec>>("mission", out var steps) && steps.Count > 0),
            new ActionNode("RunHtnObjective", RunHtnObjective, onHalt: bb => bb.ActionSupervisor.Cancel("preempted_by_higher_band")),
        ]);

        return new ReactiveFallback("Root.Subsumption",
        [
            survivalBand,
            interruptBand,
            combatAndEvadeBand,
            lootBand,
            objectiveBand,
        ]);
    }

    private BtStatus EvaluateCombatUtility(BtTickContext ctx)
    {
        var frame = ctx.Frame;
        var costmap = ctx.Costmap;
        var bb = ctx.Blackboard;
        var primary = PickPrimaryTarget(frame, EngageRadius);
        var safeAnchor = costmap.FindSafestAnchor(frame.PlayerGrid, 10f, 36f, stride: 4);
        var steeringGoal = new SteeringGoal(
            AnchorGrid: safeAnchor,
            ThreatFocusGrid: primary?.Grid,
            PreferredMinRange: PreferredMinRange,
            PreferredMaxRange: PreferredMaxRange,
            StepDistance: SteeringStepCells,
            LastHeading: bb.LastHeading,
            OrbitSign: bb.OrbitSign);
        var steering = ContextSteering.Evaluate(frame, costmap, in steeringGoal);
        bb.LastSteering = steering;

        var utilCtx = new CombatUtilityContext(frame, costmap, steering, primary, PreferredMinRange, PreferredMaxRange);
        var scores = _combatUtility.Evaluate(utilCtx, bb.UtilityMemory, frame.VirtualMs);
        bb.LastCombatScores = scores;

        if (scores.ChosenActionId is null)
            return BtStatus.Failure;

        switch (scores.ChosenActionId)
        {
            case CombatUtilityPolicies.ActionUseLifeFlask:
                bb.ActiveIntent = new AgentIntent(
                    SubsumptionBand.Survival,
                    AgentIntentKind.UseLifeFlask,
                    Reason: scores.FormatCompactSummary());
                return BtStatus.Success;

            case CombatUtilityPolicies.ActionEvadeHazard:
                bb.LastHeading = steering.Direction;
                bb.ActiveIntent = new AgentIntent(
                    SubsumptionBand.HazardDodge,
                    steering.NeedsRoll ? AgentIntentKind.DodgeRoll : AgentIntentKind.MoveTo,
                    TargetGrid: steering.TargetGrid,
                    Reason: scores.FormatCompactSummary());
                return BtStatus.Running;

            case CombatUtilityPolicies.ActionKiteReposition:
                bb.LastHeading = steering.Direction;
                bb.ActiveIntent = new AgentIntent(
                    SubsumptionBand.Combat,
                    AgentIntentKind.MoveTo,
                    TargetGrid: steering.TargetGrid,
                    TargetEntityId: primary?.Id ?? 0,
                    Label: primary?.ShortName ?? "",
                    Reason: scores.FormatCompactSummary());
                return BtStatus.Running;

            case CombatUtilityPolicies.ActionAttackTarget when primary is { } target:
                bb.ActiveIntent = new AgentIntent(
                    SubsumptionBand.Combat,
                    AgentIntentKind.CastPrimarySkill,
                    TargetGrid: target.Grid,
                    TargetEntityId: target.Id,
                    Label: target.ShortName,
                    Reason: scores.FormatCompactSummary());
                return BtStatus.Running;

            default:
                return BtStatus.Failure;
        }
    }

    private bool IsBagBlocked(AgentFrame frame, AgentBlackboard bb)
        => bb.InventoryFullLatched || frame.BagFillRatio >= _htnPlanner.BagFullThreshold;

    private bool HasOpportunisticWork(AgentFrame frame, LayeredCostmap costmap, AgentBlackboard bb)
    {
        var bagBlocked = IsBagBlocked(frame, bb);
        if (FindNextLoot(frame, bb.BlacklistedLootKeys, LootPickupRadius, goldOnly: bagBlocked).HasValue)
            return true;
        if (!bagBlocked && FindNearbySafeChest(frame, costmap, bb.BlacklistedInteractableIds).HasValue)
            return true;
        if (!bagBlocked && bb.PendingChestEntityId != 0)
            return true;
        return !bagBlocked && frame.VirtualMs < bb.LootSettleUntilMs;
    }

    private BtStatus RunOpportunistic(BtTickContext ctx)
    {
        var frame = ctx.Frame;
        var costmap = ctx.Costmap;
        var bb = ctx.Blackboard;

        if (bb.PendingChestEntityId != 0)
        {
            var chestStillOpenable = false;
            for (int i = 0; i < frame.Interactables.Count; i++)
            {
                if (frame.Interactables[i].Id == bb.PendingChestEntityId && frame.Interactables[i].IsInteractableNow)
                {
                    chestStillOpenable = true;
                    break;
                }
            }
            if (!chestStillOpenable)
            {
                bb.ActionSupervisor.Tick($"chest:{bb.PendingChestEntityId}", frame.VirtualMs, postconditionMet: true);
                bb.PendingChestEntityId = 0;
                bb.LootSettleUntilMs = Math.Max(bb.LootSettleUntilMs, frame.VirtualMs + LootSettleMs);
            }
        }

        if (!string.IsNullOrEmpty(bb.PendingLootKey))
        {
            var stillThere = false;
            for (int i = 0; i < frame.LootItems.Count; i++)
            {
                if (string.Equals(frame.LootItems[i].Key, bb.PendingLootKey, StringComparison.OrdinalIgnoreCase))
                {
                    stillThere = true;
                    break;
                }
            }
            if (!stillThere)
            {
                bb.ActionSupervisor.Tick($"loot:{bb.PendingLootKey}", frame.VirtualMs, postconditionMet: true);
                bb.PendingLootKey = "";
                bb.PendingLootClickCount = 0;
                bb.ConsecutiveFullBagRejects = 0;
            }
        }

        var bagBlocked = IsBagBlocked(frame, bb);
        var candidate = FindNextLoot(frame, bb.BlacklistedLootKeys, LootPickupRadius, goldOnly: bagBlocked);
        if (candidate is { } item)
        {
            var isGold = item.Kind == POE2Radar.Core.Domain.LootKind.Gold;
            var samePending = string.Equals(bb.PendingLootKey, item.Key, StringComparison.OrdinalIgnoreCase);
            if (samePending && !isGold && (item.HasScreenPoint || item.Distance <= 14f))
            {
                bb.PendingLootClickCount++;
                if (bb.PendingLootClickCount >= 4)
                {
                    bb.BlacklistedLootKeys.Add(item.Key);
                    bb.PendingLootKey = "";
                    bb.PendingLootClickCount = 0;
                    bb.ConsecutiveFullBagRejects++;
                    bb.InventoryFullLatched = true;
                    bb.ActionSupervisor.Cancel("inventory_full_detected");
                    return BtStatus.Failure;
                }
            }
            else if (!samePending)
            {
                bb.PendingLootClickCount = 1;
            }

            var goalKey = $"loot:{item.Key}";
            var fb = bb.ActionSupervisor.Tick(goalKey, frame.VirtualMs, postconditionMet: false, attemptTimeoutMs: 2200, maxRetries: 2);
            if (fb.Directive == SupervisionDirective.EscalateCloseModal)
            {
                bb.ActiveIntent = new AgentIntent(SubsumptionBand.Interrupt, AgentIntentKind.DismissModal, Reason: fb.Detail);
                return BtStatus.Running;
            }
            if (fb.Directive == SupervisionDirective.AbortAndReplan)
            {
                bb.BlacklistedLootKeys.Add(item.Key);
                bb.PendingLootKey = "";
                bb.PendingLootClickCount = 0;
                if (!isGold)
                {
                    bb.ConsecutiveFullBagRejects++;
                    bb.InventoryFullLatched = true;
                }
                return BtStatus.Failure;
            }

            bb.PendingLootKey = item.Key;
            bb.ActiveIntent = new AgentIntent(
                SubsumptionBand.Loot,
                AgentIntentKind.PickupLoot,
                TargetGrid: item.Grid,
                TargetEntityId: item.EntityId,
                Label: item.Label,
                Reason: $"{item.Kind}:p{item.Priority}:{item.Label}",
                HasScreenPoint: item.HasScreenPoint,
                ScreenX: item.ScreenX,
                ScreenY: item.ScreenY);
            return BtStatus.Running;
        }

        if (!bagBlocked)
        {
            var chest = FindNearbySafeChest(frame, costmap, bb.BlacklistedInteractableIds);
            if (chest is { } box)
            {
                var goalKey = $"chest:{box.Id}";
                var fb = bb.ActionSupervisor.Tick(goalKey, frame.VirtualMs, postconditionMet: false, attemptTimeoutMs: 3200, maxRetries: 2);
                if (fb.Directive == SupervisionDirective.EscalateCloseModal)
                {
                    bb.ActiveIntent = new AgentIntent(SubsumptionBand.Interrupt, AgentIntentKind.DismissModal, Reason: fb.Detail);
                    return BtStatus.Running;
                }
                if (fb.Directive == SupervisionDirective.AbortAndReplan)
                {
                    bb.BlacklistedInteractableIds.Add(box.Id);
                    bb.PendingChestEntityId = 0;
                    return BtStatus.Failure;
                }

                bb.PendingChestEntityId = box.Id;
                bb.ActiveIntent = new AgentIntent(
                    SubsumptionBand.Loot,
                    AgentIntentKind.InteractEntity,
                    TargetGrid: box.Grid,
                    TargetEntityId: box.Id,
                    Label: box.ShortName,
                    Reason: $"chest:{box.Kind}:{box.ShortName}");
                return BtStatus.Running;
            }

            if (frame.VirtualMs < bb.LootSettleUntilMs)
            {
                bb.ActiveIntent = new AgentIntent(
                    SubsumptionBand.Loot,
                    AgentIntentKind.WaitForLootSettle,
                    Reason: $"settle:{bb.LootSettleUntilMs - frame.VirtualMs}ms");
                return BtStatus.Running;
            }
        }

        return BtStatus.Failure;
    }

    private static ProjectedLoot? FindNextLoot(AgentFrame frame, HashSet<string> blacklisted, float maxDist, bool goldOnly)
    {
        for (int i = 0; i < frame.LootItems.Count; i++)
        {
            var item = frame.LootItems[i];
            if (blacklisted.Contains(item.Key))
                continue;
            if (goldOnly && item.Kind != POE2Radar.Core.Domain.LootKind.Gold)
                continue;
            if (!item.HasScreenPoint && item.Distance > maxDist)
                continue;
            return item;
        }
        return null;
    }

    private ProjectedInteractable? FindNearbySafeChest(AgentFrame frame, LayeredCostmap costmap, HashSet<uint> blacklisted)
    {
        ProjectedInteractable? best = null;
        for (int i = 0; i < frame.Interactables.Count; i++)
        {
            var it = frame.Interactables[i];
            if (!it.IsInteractableNow || blacklisted.Contains(it.Id))
                continue;
            if (it.Kind is not (InteractableKind.ValuableChest or InteractableKind.CommonChest))
                continue;
            var radius = it.Kind == InteractableKind.ValuableChest ? ValuableChestRadius : CommonChestRadius;
            if (it.Distance > radius)
                continue;
            if (costmap.Sample(it.Grid).TotalDangerCost >= 0.45f)
                continue;
            if (best is null || it.Distance < best.Value.Distance)
                best = it;
        }
        return best;
    }

    private BtStatus RunHtnObjective(BtTickContext ctx)
    {
        var frame = ctx.Frame;
        var bb = ctx.Blackboard;
        if (!bb.TryGet<IReadOnlyList<MissionStepSpec>>("mission", out var steps) || steps.Count == 0)
            return BtStatus.Failure;

        if (!string.IsNullOrEmpty(bb.PendingGoalKey) && bb.PendingTargetEntityId != 0)
        {
            var stillActionable = false;
            for (int i = 0; i < frame.Interactables.Count; i++)
            {
                if (frame.Interactables[i].Id == bb.PendingTargetEntityId && frame.Interactables[i].IsInteractableNow)
                {
                    stillActionable = true;
                    break;
                }
            }
            if (!stillActionable)
            {
                bb.ActionSupervisor.Tick(bb.PendingGoalKey, frame.VirtualMs, postconditionMet: true);
                var moreLeft = bb.PendingInteractAll
                    && FindMatchingInteractable(frame, bb.BlacklistedInteractableIds, "Interact", bb.PendingTargetPattern).HasValue;
                if (!moreLeft && !string.IsNullOrWhiteSpace(bb.PendingMilestone))
                {
                    bb.CompletedMilestones.Add(bb.PendingMilestone);
                    if (bb.PendingInteractAll)
                        bb.TransientInteractMilestones.Add(bb.PendingMilestone);
                }
                bb.PendingGoalKey = "";
                bb.PendingTargetEntityId = 0;
                bb.PendingMilestone = "";
                bb.PendingInteractAll = false;
                bb.PendingTargetPattern = "";
            }
        }

        var effectiveBagFill = bb.InventoryFullLatched ? 1.0f : frame.BagFillRatio;
        var worldState = new HtnWorldState(
            AreaCode: frame.AreaCode,
            InTown: frame.Ui.IsTownArea,
            BagFillRatio: effectiveBagFill,
            CompletedMilestones: bb.CompletedMilestones,
            HasBlockingModal: frame.Ui.HasBlockingModal,
            HasVisibleBoss: frame.HasActiveBoss);

        var plan = _htnPlanner.BuildPlan(worldState, steps);
        if (plan.CurrentTask is not { } task)
            return BtStatus.Failure;

        var maxAdvances = 4;
        while (maxAdvances-- > 0)
        {
            var autoCompleted = false;
            if (string.Equals(task.Operator, "KillBoss", StringComparison.OrdinalIgnoreCase)
                && (HasMatchingDeadBoss(frame, task.TargetPattern)
                    || (task.Optional && !frame.HasActiveBoss && HasCompletedBossAltar(frame))))
            {
                autoCompleted = true;
            }
            else if (string.Equals(task.Operator, "Interact", StringComparison.OrdinalIgnoreCase)
                && !FindMatchingInteractable(frame, bb.BlacklistedInteractableIds, "Interact", task.TargetPattern).HasValue
                && HasMatchingCompletedInteractable(frame, task.TargetPattern))
            {
                autoCompleted = true;
            }

            if (!autoCompleted)
                break;

            if (!string.IsNullOrWhiteSpace(task.Milestone))
                bb.CompletedMilestones.Add(task.Milestone);
            plan = _htnPlanner.BuildPlan(worldState with { CompletedMilestones = bb.CompletedMilestones }, steps);
            if (plan.CurrentTask is not { } nextTask)
                return BtStatus.Success;
            task = nextTask;
        }

        bb.ActiveHtnTask = task.TaskId;

        if (string.Equals(task.Operator, "OpenTownPortal", StringComparison.OrdinalIgnoreCase))
        {
            var portal = FindMatchingInteractable(frame, bb.BlacklistedInteractableIds, "Portal", "");
            if (portal is { } p)
            {
                bb.ActiveIntent = new AgentIntent(
                    SubsumptionBand.Objective,
                    AgentIntentKind.EnterTransition,
                    TargetGrid: p.Grid,
                    TargetEntityId: p.Id,
                    Label: p.ShortName,
                    Reason: "enter_town_portal");
                return BtStatus.Running;
            }
            bb.ActiveIntent = new AgentIntent(
                SubsumptionBand.Objective,
                AgentIntentKind.OpenTownPortal,
                Label: task.TaskId,
                Reason: plan.PlanReason);
            return BtStatus.Running;
        }

        if (string.Equals(task.Operator, "SellInTown", StringComparison.OrdinalIgnoreCase))
        {
            if (frame.Ui.IsVendorOpen)
            {
                bb.ActiveIntent = new AgentIntent(
                    SubsumptionBand.Objective,
                    AgentIntentKind.SellBagItems,
                    Label: task.TaskId,
                    Reason: "sell_bag_items");
                return BtStatus.Running;
            }
            if (frame.Ui.IsDialogOpen)
            {
                bb.ActiveIntent = new AgentIntent(
                    SubsumptionBand.Objective,
                    AgentIntentKind.SelectDialogOption,
                    Label: "Sell Items|出售物品|販賣物品|交易|Trade|Purchase|Buy",
                    Reason: "open_vendor_window");
                return BtStatus.Running;
            }
        }

        if (string.Equals(task.Operator, "TalkTo", StringComparison.OrdinalIgnoreCase)
            && frame.Ui.IsDialogOpen)
        {
            if (!string.IsNullOrEmpty(bb.PendingGoalKey))
            {
                bb.ActionSupervisor.Tick(bb.PendingGoalKey, frame.VirtualMs, postconditionMet: true);
                bb.PendingGoalKey = "";
                bb.PendingTargetEntityId = 0;
                bb.PendingMilestone = "";
            }
            bb.ActiveIntent = new AgentIntent(
                SubsumptionBand.Objective,
                AgentIntentKind.SelectDialogOption,
                Label: task.DialogOption,
                Reason: task.Milestone);
            return BtStatus.Running;
        }

        var effectiveOp = string.Equals(task.Operator, "SellInTown", StringComparison.OrdinalIgnoreCase)
            ? "TalkTo"
            : task.Operator;

        if (string.Equals(effectiveOp, "Interact", StringComparison.OrdinalIgnoreCase)
            || string.Equals(effectiveOp, "TalkTo", StringComparison.OrdinalIgnoreCase)
            || string.Equals(effectiveOp, "EnterZone", StringComparison.OrdinalIgnoreCase))
        {
            var match = FindMatchingInteractable(frame, bb.BlacklistedInteractableIds, effectiveOp, task.TargetPattern);
            if (match is { } target)
            {
                var goalKey = $"{task.TaskId}#{target.Id}";
                var fb = bb.ActionSupervisor.Tick(goalKey, frame.VirtualMs, postconditionMet: false, attemptTimeoutMs: 4000, maxRetries: 2);
                if (fb.Directive == SupervisionDirective.EscalateCloseModal)
                {
                    bb.ActiveIntent = new AgentIntent(SubsumptionBand.Interrupt, AgentIntentKind.DismissModal, Reason: fb.Detail);
                    return BtStatus.Running;
                }
                if (fb.Directive == SupervisionDirective.AbortAndReplan)
                {
                    bb.BlacklistedInteractableIds.Add(target.Id);
                    bb.PendingGoalKey = "";
                    bb.PendingTargetEntityId = 0;
                    bb.PendingMilestone = "";
                    return BtStatus.Failure;
                }

                if (string.Equals(effectiveOp, "Interact", StringComparison.OrdinalIgnoreCase))
                {
                    bb.PendingGoalKey = goalKey;
                    bb.PendingTargetEntityId = target.Id;
                    bb.PendingMilestone = task.Milestone;
                    bb.PendingInteractAll = task.InteractAll;
                    bb.PendingTargetPattern = task.TargetPattern;
                }

                var intentKind = effectiveOp switch
                {
                    "TalkTo" => AgentIntentKind.TalkNpc,
                    "EnterZone" => AgentIntentKind.EnterTransition,
                    _ => AgentIntentKind.InteractEntity,
                };
                bb.ActiveIntent = new AgentIntent(
                    SubsumptionBand.Objective,
                    intentKind,
                    TargetGrid: target.Grid,
                    TargetEntityId: target.Id,
                    Label: target.ShortName,
                    Reason: $"{task.TaskId}({fb.Detail})");
                return BtStatus.Running;
            }
        }

        bb.ActiveIntent = new AgentIntent(
            SubsumptionBand.Navigation,
            AgentIntentKind.ExploreFrontier,
            Label: task.LandmarkPattern,
            Reason: $"explore:{task.TargetPattern}");
        return BtStatus.Running;
    }

    private static bool HasMatchingCompletedInteractable(AgentFrame frame, string pattern)
    {
        for (int i = 0; i < frame.CompletedInteractableMetadatas.Count; i++)
        {
            if (HtnMissionPlanner.PatternMatches(frame.CompletedInteractableMetadatas[i], pattern))
                return true;
        }
        return false;
    }

    private static bool HasCompletedBossAltar(AgentFrame frame)
    {
        for (int i = 0; i < frame.CompletedInteractableMetadatas.Count; i++)
        {
            if (frame.CompletedInteractableMetadatas[i].Contains("BossRitualAltar", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static bool HasMatchingDeadBoss(AgentFrame frame, string pattern)
    {
        if (frame.DeadBosses.Count == 0)
            return false;
        var matchAny = string.IsNullOrWhiteSpace(pattern)
            || string.Equals(pattern, "Boss", StringComparison.OrdinalIgnoreCase);
        for (int i = 0; i < frame.DeadBosses.Count; i++)
        {
            var b = frame.DeadBosses[i];
            if (matchAny
                || HtnMissionPlanner.PatternMatches(b.Metadata, pattern)
                || HtnMissionPlanner.PatternMatches(b.ShortName, pattern))
            {
                return true;
            }
        }
        return false;
    }

    private static ProjectedActor? PickPrimaryTarget(AgentFrame frame, float engageRadius)
    {
        var bossEngage = engageRadius + 24f;
        if (frame.Bosses.Count > 0)
        {
            ProjectedActor? bestBoss = null;
            for (int i = 0; i < frame.Bosses.Count; i++)
            {
                var b = frame.Bosses[i];
                if (!b.IsTargetable || b.Distance > bossEngage)
                    continue;
                if (bestBoss is null || b.Distance < bestBoss.Value.Distance)
                    bestBoss = b;
            }
            if (bestBoss.HasValue)
                return bestBoss;
        }

        if (frame.Hostiles.Count == 0)
            return null;

        ProjectedActor? best = null;
        for (int i = 0; i < frame.Hostiles.Count; i++)
        {
            var h = frame.Hostiles[i];
            if (h.Distance > engageRadius)
                continue;
            if (best is null || h.Distance < best.Value.Distance)
                best = h;
        }
        return best;
    }

    private static ProjectedInteractable? FindMatchingInteractable(
        AgentFrame frame,
        HashSet<uint> blacklisted,
        string op,
        string targetPattern)
    {
        ProjectedInteractable? best = null;
        for (int i = 0; i < frame.Interactables.Count; i++)
        {
            var it = frame.Interactables[i];
            if (!it.IsInteractableNow || blacklisted.Contains(it.Id))
                continue;
            var kindOk = op switch
            {
                "TalkTo" => it.Kind is InteractableKind.TownNpc or InteractableKind.FieldQuestNpc,
                "EnterZone" => it.Kind is InteractableKind.Transition or InteractableKind.Portal,
                "Portal" => it.Kind == InteractableKind.Portal,
                _ => it.Kind is InteractableKind.QuestOrPoiObject or InteractableKind.ValuableChest or InteractableKind.CommonChest or InteractableKind.Waypoint or InteractableKind.Stash,
            };
            if (!kindOk)
                continue;
            if (!HtnMissionPlanner.PatternMatches(it.Metadata, targetPattern)
                && !HtnMissionPlanner.PatternMatches(it.ShortName, targetPattern))
                continue;
            if (best is null || it.Distance < best.Value.Distance)
                best = it;
        }
        return best;
    }
}
