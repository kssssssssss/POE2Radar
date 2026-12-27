using POE2Radar.Core.Agent;
using POE2Radar.Core.Combat;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Core.Time;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Modules;
using POE2Radar.Overlay.Scripting;

namespace POE2Radar.Overlay.Runtime;

public sealed class ReactiveMissionMode : IBotMode
{
    private const ushort EscapeVk = 0x1B;
    private const ushort SpaceVk = 0x20;
    private const ushort Flask1Vk = 0x31;
    private const ushort PortalVk = 0x54;

    private readonly IReadOnlyList<MissionStepSpec> _missionSteps;
    private readonly ReactiveAgentKernel _kernel;
    private readonly AgentBlackboard _blackboard = new();
    private readonly TargetVelocityTracker _velocityTracker = new();
    private readonly IClock _clock;
    private readonly DateTime _startedAtUtc;
    private uint _lastAreaHash;

    public string Name { get; }
    public AgentBlackboard Blackboard => _blackboard;
    public AgentTickResult? LastTickResult { get; private set; }

    public ReactiveMissionMode(
        string name,
        IReadOnlyList<MissionStepSpec> missionSteps,
        ReactiveAgentKernel? kernel = null,
        IClock? clock = null)
    {
        Name = string.IsNullOrWhiteSpace(name) ? "ReactiveMissionMode" : name;
        _missionSteps = missionSteps;
        _kernel = kernel ?? new ReactiveAgentKernel();
        _clock = clock ?? SystemClock.Instance;
        _startedAtUtc = _clock.UtcNow;
    }

    public void OnZoneChanged(AreaIdentity newArea)
    {
        _lastAreaHash = newArea.Hash;
        _velocityTracker.Clear();
        _blackboard.OnZoneChanged();
    }

    public ModeActionResult EvaluateTick(
        ScriptGameSnapshot snap,
        WorldModel world,
        InputArbiter arbiter,
        NavigatorService navigator,
        ScriptStorage storage,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (_lastAreaHash != 0 && snap.AreaHash != 0 && snap.AreaHash != _lastAreaHash)
            OnZoneChanged(new AreaIdentity(snap.AreaCode ?? "", snap.AreaHash));
        else if (snap.AreaHash != 0)
            _lastAreaHash = snap.AreaHash;

        SyncCompletedMilestones(storage);

        var virtualMs = Math.Max(0L, (long)(_clock.UtcNow - _startedAtUtc).TotalMilliseconds);
        for (int i = 0; i < snap.Entities.Count; i++)
        {
            var e = snap.Entities[i];
            _velocityTracker.ObserveOne(virtualMs, e.Id, e.Grid);
        }

        var frame = PerceptionProjection.Project(
            virtualMs: virtualMs,
            inGame: snap.InGame,
            areaCode: snap.AreaCode,
            areaHash: snap.AreaHash,
            playerGrid: snap.PlayerGrid,
            vitals: snap.Vitals,
            entities: snap.Entities,
            terrain: snap.Terrain,
            velocityTracker: _velocityTracker,
            inventoryUi: snap.InventoryUi,
            npcDialog: snap.NpcDialog,
            progressionUi: snap.ProgressionUi,
            modalOverlay: snap.ModalOverlay);

        var costmap = LayeredCostmap.Build(frame);
        var tickResult = _kernel.Step(frame, costmap, _blackboard, _missionSteps);
        LastTickResult = tickResult;

        var handled = DispatchIntent(tickResult.Intent, snap, world, arbiter, navigator, ct);
        return new ModeActionResult(
            Handled: handled,
            Band: tickResult.Band.ToString(),
            Summary: tickResult.Summary,
            Completed: tickResult.Intent.Kind == AgentIntentKind.None && string.IsNullOrEmpty(tickResult.ActiveHtnTask));
    }

    private void SyncCompletedMilestones(ScriptStorage storage)
    {
        for (int i = 0; i < _missionSteps.Count; i++)
        {
            var ms = _missionSteps[i].Milestone;
            if (string.IsNullOrWhiteSpace(ms) || _blackboard.CompletedMilestones.Contains(ms))
                continue;
            var val = storage.GetState($"mission:{ms}");
            if (val is bool b && b)
                _blackboard.CompletedMilestones.Add(ms);
        }
    }

    private static bool DispatchIntent(
        AgentIntent intent,
        ScriptGameSnapshot snap,
        WorldModel world,
        InputArbiter arbiter,
        NavigatorService navigator,
        CancellationToken ct)
    {
        switch (intent.Kind)
        {
            case AgentIntentKind.None:
                return false;

            case AgentIntentKind.UseLifeFlask:
                return arbiter.TapWithPriority(Flask1Vk, 35, InputPriority.Survival, ct);

            case AgentIntentKind.DismissModal:
                return arbiter.TapWithPriority(EscapeVk, 35, InputPriority.Dialog, ct);

            case AgentIntentKind.OpenTownPortal:
                return arbiter.TapWithPriority(PortalVk, 40, InputPriority.Objective, ct);

            case AgentIntentKind.DodgeRoll:
            {
                var step = navigator.StepToward(snap, world, arbiter, intent.TargetGrid.X, intent.TargetGrid.Y, arriveDist: 2f, label: "dodge_roll", ct: ct);
                var rolled = arbiter.TapWithPriority(SpaceVk, 45, InputPriority.HazardDodge, ct);
                return step.Status is NavStepStatus.Moving or NavStepStatus.Arrived || rolled;
            }

            case AgentIntentKind.MoveTo:
            {
                var step = navigator.StepToward(snap, world, arbiter, intent.TargetGrid.X, intent.TargetGrid.Y, arriveDist: 4f, targetEntityId: intent.TargetEntityId, label: intent.Label, ct: ct);
                return step.Status is NavStepStatus.Moving or NavStepStatus.Arrived;
            }

            case AgentIntentKind.CastPrimarySkill:
            {
                var step = navigator.StepToward(snap, world, arbiter, intent.TargetGrid.X, intent.TargetGrid.Y, arriveDist: 40f, moveKey: "RMB", targetEntityId: intent.TargetEntityId, label: intent.Label, ct: ct);
                return step.Status is NavStepStatus.Moving or NavStepStatus.Arrived;
            }

            case AgentIntentKind.InteractEntity:
            case AgentIntentKind.TalkNpc:
            case AgentIntentKind.EnterTransition:
            {
                var step = navigator.StepToward(snap, world, arbiter, intent.TargetGrid.X, intent.TargetGrid.Y, arriveDist: 10f, targetEntityId: intent.TargetEntityId, label: intent.Label, ct: ct);
                return step.Status is NavStepStatus.Moving or NavStepStatus.Arrived;
            }

            default:
                return false;
        }
    }
}

public sealed class ReactiveDelegatedCombatRoutine : ICombatRoutine
{
    public static readonly ReactiveDelegatedCombatRoutine Instance = new();

    public string Name => "ReactiveDelegatedCombat";

    public bool ShouldEngage(WorldModel world) => false;

    public CombatActionResult EvaluateTick(
        ScriptGameSnapshot snap,
        WorldModel world,
        InputArbiter arbiter,
        NavigatorService navigator,
        CancellationToken ct)
        => new(false, "delegated_to_reactive_mode");
}
