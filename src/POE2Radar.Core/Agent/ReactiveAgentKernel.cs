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
            return new AgentTickResult(
                SubsumptionBand.Idle,
                BtStatus.Failure,
                bb.ActiveIntent,
                null,
                null,
                "",
                frame.IsDead ? "dead" : "not_in_game");
        }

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
            new ConditionNode("NeedsLifeFlask", ctx => !ctx.Frame.Ui.IsTownArea && ctx.Frame.HpPct <= 55f && ctx.Blackboard.UtilityMemory.GetCooldownRemainingMs(CombatUtilityPolicies.ActionUseLifeFlask, 1200, ctx.Frame.VirtualMs) == 0),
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
                && (ctx.Costmap.Sample(ctx.Frame.PlayerGrid).TotalDangerCost >= 0.35f || ctx.Frame.HasActiveBoss || ctx.Frame.Hostiles.Count > 0)),
            new ActionNode("EvaluateCombatUtility", EvaluateCombatUtility, onHalt: bb => bb.UtilityMemory.Reset()),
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
            objectiveBand,
        ]);
    }

    private BtStatus EvaluateCombatUtility(BtTickContext ctx)
    {
        var frame = ctx.Frame;
        var costmap = ctx.Costmap;
        var bb = ctx.Blackboard;
        var primary = PickPrimaryTarget(frame);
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

    private BtStatus RunHtnObjective(BtTickContext ctx)
    {
        var frame = ctx.Frame;
        var costmap = ctx.Costmap;
        var bb = ctx.Blackboard;
        if (!bb.TryGet<IReadOnlyList<MissionStepSpec>>("mission", out var steps) || steps.Count == 0)
            return BtStatus.Failure;
        var worldState = new HtnWorldState(
            AreaCode: frame.AreaCode,
            InTown: frame.Ui.IsTownArea,
            BagFillRatio: frame.BagFillRatio,
            CompletedMilestones: bb.CompletedMilestones,
            HasBlockingModal: frame.Ui.HasBlockingModal,
            HasVisibleBoss: frame.HasActiveBoss);

        var plan = _htnPlanner.BuildPlan(worldState, steps);
        if (plan.CurrentTask is not { } task)
            return BtStatus.Failure;

        bb.ActiveHtnTask = task.TaskId;

        if (string.Equals(task.Operator, "OpenTownPortal", StringComparison.OrdinalIgnoreCase))
        {
            bb.ActiveIntent = new AgentIntent(
                SubsumptionBand.Objective,
                AgentIntentKind.OpenTownPortal,
                Label: task.TaskId,
                Reason: plan.PlanReason);
            return BtStatus.Running;
        }

        if (string.Equals(task.Operator, "Interact", StringComparison.OrdinalIgnoreCase)
            || string.Equals(task.Operator, "TalkTo", StringComparison.OrdinalIgnoreCase)
            || string.Equals(task.Operator, "EnterZone", StringComparison.OrdinalIgnoreCase))
        {
            var match = FindMatchingInteractable(frame, bb.BlacklistedInteractableIds, task.Operator, task.TargetPattern);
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
                    return BtStatus.Failure;
                }

                var intentKind = task.Operator switch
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

        var steer = ContextSteering.Evaluate(frame, costmap, new SteeringGoal(
            AnchorGrid: null,
            ThreatFocusGrid: null,
            PreferredMinRange: 0f,
            PreferredMaxRange: 0f,
            StepDistance: SteeringStepCells,
            LastHeading: bb.LastHeading));
        bb.LastSteering = steer;
        if (!steer.HasMove)
            return BtStatus.Failure;

        bb.LastHeading = steer.Direction;
        bb.ActiveIntent = new AgentIntent(
            SubsumptionBand.Navigation,
            AgentIntentKind.MoveTo,
            TargetGrid: steer.TargetGrid,
            Label: task.TaskId,
            Reason: $"explore:{task.TargetPattern}");
        return BtStatus.Running;
    }

    private static ProjectedActor? PickPrimaryTarget(AgentFrame frame)
    {
        if (frame.Bosses.Count > 0)
        {
            var bestBoss = frame.Bosses[0];
            for (int i = 1; i < frame.Bosses.Count; i++)
            {
                if (frame.Bosses[i].Distance < bestBoss.Distance)
                    bestBoss = frame.Bosses[i];
            }
            if (bestBoss.IsTargetable)
                return bestBoss;
        }

        if (frame.Hostiles.Count == 0)
            return null;

        var best = frame.Hostiles[0];
        for (int i = 1; i < frame.Hostiles.Count; i++)
        {
            if (frame.Hostiles[i].Distance < best.Distance)
                best = frame.Hostiles[i];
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
                "EnterZone" => it.Kind == InteractableKind.Transition,
                _ => it.Kind is InteractableKind.QuestOrPoiObject or InteractableKind.ValuableChest or InteractableKind.CommonChest or InteractableKind.Waypoint,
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
