using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Vector2 = System.Numerics.Vector2;

namespace POE2Radar.Core.Agent;

public enum BtStatus
{
    Success,
    Failure,
    Running,
}

public enum SubsumptionBand
{
    Idle,
    Survival,
    HazardDodge,
    Interrupt,
    Combat,
    Loot,
    Objective,
    Navigation,
}

public enum AgentIntentKind
{
    None,
    UseLifeFlask,
    DismissModal,
    ClaimQuestReward,
    DodgeRoll,
    MoveTo,
    CastPrimarySkill,
    PickupLoot,
    WaitForLootSettle,
    InteractEntity,
    EnterTransition,
    TalkNpc,
    SelectDialogOption,
    ExploreFrontier,
    OpenTownPortal,
    SellBagItems,
    DisenchantBagItems,
    UseConsumableReward,
    RunTownProgression,
}

public sealed record AgentIntent(
    SubsumptionBand Band,
    AgentIntentKind Kind,
    Vector2 TargetGrid = default,
    uint TargetEntityId = 0,
    string Label = "",
    string Reason = "",
    bool HasScreenPoint = false,
    int ScreenX = 0,
    int ScreenY = 0);

public readonly record struct BtTickContext(
    AgentFrame Frame,
    LayeredCostmap Costmap,
    AgentBlackboard Blackboard);

public sealed class AgentBlackboard
{
    private readonly Dictionary<string, object?> _values = new(StringComparer.Ordinal);

    public UtilityMemory UtilityMemory { get; } = new();
    public SupervisedActionRunner ActionSupervisor { get; } = new();
    public HashSet<string> CompletedMilestones { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> TransientInteractMilestones { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<uint> BlacklistedInteractableIds { get; } = new();
    public HashSet<string> BlacklistedLootKeys { get; } = new(StringComparer.OrdinalIgnoreCase);
    public string PendingLootKey { get; set; } = "";
    public POE2Radar.Core.Domain.LootKind PendingLootKind { get; set; } = POE2Radar.Core.Domain.LootKind.Other;
    public int PendingLootClickCount { get; set; }
    public Vector2 LastLootPlayerGrid { get; set; }
    public uint PendingChestEntityId { get; set; }
    public bool InventoryFullLatched { get; set; }
    public bool DisenchantDoneThisTrip { get; set; }
    public bool HasPendingConsumableCheck { get; set; }
    public int ConsumableMemoryRetries { get; set; }
    public uint TownProgressionDoneAreaHash { get; set; }
    public uint TownConsumableCheckedAreaHash { get; set; }
    public uint TownPassiveCheckedAreaHash { get; set; }
    public int ConsecutiveFullBagRejects { get; set; }
    public bool WasInCombatLastTick { get; set; }
    public long LootSettleUntilMs { get; set; }
    public Vector2 LastHeading { get; set; }
    public int OrbitSign { get; set; } = 1;
    public AgentIntent ActiveIntent { get; set; } = new(SubsumptionBand.Idle, AgentIntentKind.None);
    public UtilityDecisionResult? LastCombatScores { get; set; }
    public SteeringResult? LastSteering { get; set; }
    public string ActiveHtnTask { get; set; } = "";
    public string PendingGoalKey { get; set; } = "";
    public uint PendingTargetEntityId { get; set; }
    public string PendingMilestone { get; set; } = "";
    public bool PendingInteractAll { get; set; }
    public string PendingTargetPattern { get; set; } = "";
    public int HaltCount { get; private set; }

    public void RecordHalt() => HaltCount++;

    public void Set<T>(string key, T value) => _values[key] = value;

    public bool TryGet<T>(string key, [MaybeNullWhen(false)] out T value)
    {
        if (_values.TryGetValue(key, out var raw) && raw is T typed)
        {
            value = typed;
            return true;
        }
        value = default;
        return false;
    }

    public void OnPlayerDied()
    {
        foreach (var ms in TransientInteractMilestones)
            CompletedMilestones.Remove(ms);
        TransientInteractMilestones.Clear();
        BlacklistedInteractableIds.Clear();
        BlacklistedLootKeys.Clear();
        PendingLootKey = "";
        PendingLootKind = POE2Radar.Core.Domain.LootKind.Other;
        PendingLootClickCount = 0;
        LastLootPlayerGrid = Vector2.Zero;
        PendingChestEntityId = 0;
        WasInCombatLastTick = false;
        LootSettleUntilMs = 0;
        ActionSupervisor.Cancel("player_died");
        UtilityMemory.Reset();
        LastHeading = Vector2.Zero;
        PendingGoalKey = "";
        PendingTargetEntityId = 0;
        PendingMilestone = "";
        PendingInteractAll = false;
        PendingTargetPattern = "";
    }

    public void OnZoneChanged()
    {
        BlacklistedInteractableIds.Clear();
        BlacklistedLootKeys.Clear();
        PendingLootKey = "";
        PendingLootKind = POE2Radar.Core.Domain.LootKind.Other;
        PendingLootClickCount = 0;
        LastLootPlayerGrid = Vector2.Zero;
        PendingChestEntityId = 0;
        DisenchantDoneThisTrip = false;
        ConsumableMemoryRetries = 0;
        TownProgressionDoneAreaHash = 0;
        TownConsumableCheckedAreaHash = 0;
        TownPassiveCheckedAreaHash = 0;
        WasInCombatLastTick = false;
        LootSettleUntilMs = 0;
        ActionSupervisor.Cancel("zone_changed");
        LastHeading = Vector2.Zero;
        PendingGoalKey = "";
        PendingTargetEntityId = 0;
        PendingMilestone = "";
        PendingInteractAll = false;
        PendingTargetPattern = "";
    }
}

public interface IBtNode
{
    string Name { get; }
    BtStatus Tick(in BtTickContext ctx);
    void Halt(AgentBlackboard bb);
}

public sealed class ConditionNode : IBtNode
{
    private readonly Func<BtTickContext, bool> _predicate;

    public string Name { get; }

    public ConditionNode(string name, Func<BtTickContext, bool> predicate)
    {
        Name = name;
        _predicate = predicate;
    }

    public BtStatus Tick(in BtTickContext ctx) => _predicate(ctx) ? BtStatus.Success : BtStatus.Failure;
    public void Halt(AgentBlackboard bb) { }
}

public sealed class ActionNode : IBtNode
{
    private readonly Func<BtTickContext, BtStatus> _tick;
    private readonly Action<AgentBlackboard>? _onHalt;
    private bool _wasRunning;

    public string Name { get; }

    public ActionNode(string name, Func<BtTickContext, BtStatus> tick, Action<AgentBlackboard>? onHalt = null)
    {
        Name = name;
        _tick = tick;
        _onHalt = onHalt;
    }

    public BtStatus Tick(in BtTickContext ctx)
    {
        var status = _tick(ctx);
        _wasRunning = status == BtStatus.Running;
        return status;
    }

    public void Halt(AgentBlackboard bb)
    {
        if (!_wasRunning) return;
        _wasRunning = false;
        bb.RecordHalt();
        _onHalt?.Invoke(bb);
    }
}

public sealed class ReactiveSequence : IBtNode
{
    private readonly IReadOnlyList<IBtNode> _children;
    private int _runningIndex = -1;

    public string Name { get; }

    public ReactiveSequence(string name, IReadOnlyList<IBtNode> children)
    {
        Name = name;
        _children = children;
    }

    public BtStatus Tick(in BtTickContext ctx)
    {
        for (int i = 0; i < _children.Count; i++)
        {
            var status = _children[i].Tick(in ctx);
            if (status == BtStatus.Failure)
            {
                HaltFrom(ctx.Blackboard, i + 1);
                if (_runningIndex == i)
                    _children[i].Halt(ctx.Blackboard);
                _runningIndex = -1;
                return BtStatus.Failure;
            }
            if (status == BtStatus.Running)
            {
                HaltFrom(ctx.Blackboard, i + 1);
                _runningIndex = i;
                return BtStatus.Running;
            }
        }

        _runningIndex = -1;
        return BtStatus.Success;
    }

    public void Halt(AgentBlackboard bb)
    {
        HaltFrom(bb, 0);
        _runningIndex = -1;
    }

    private void HaltFrom(AgentBlackboard bb, int startIndex)
    {
        for (int i = startIndex; i < _children.Count; i++)
            _children[i].Halt(bb);
    }
}

public sealed class ReactiveFallback : IBtNode
{
    private readonly IReadOnlyList<IBtNode> _children;
    private int _runningIndex = -1;

    public string Name { get; }

    public ReactiveFallback(string name, IReadOnlyList<IBtNode> children)
    {
        Name = name;
        _children = children;
    }

    public BtStatus Tick(in BtTickContext ctx)
    {
        for (int i = 0; i < _children.Count; i++)
        {
            var status = _children[i].Tick(in ctx);
            if (status == BtStatus.Success)
            {
                HaltExcept(ctx.Blackboard, i);
                _runningIndex = -1;
                return BtStatus.Success;
            }
            if (status == BtStatus.Running)
            {
                HaltExcept(ctx.Blackboard, i);
                _runningIndex = i;
                return BtStatus.Running;
            }
        }

        HaltFrom(ctx.Blackboard, 0);
        _runningIndex = -1;
        return BtStatus.Failure;
    }

    public void Halt(AgentBlackboard bb)
    {
        HaltFrom(bb, 0);
        _runningIndex = -1;
    }

    private void HaltExcept(AgentBlackboard bb, int activeIndex)
    {
        if (_runningIndex >= 0 && _runningIndex != activeIndex && _runningIndex < _children.Count)
            _children[_runningIndex].Halt(bb);
    }

    private void HaltFrom(AgentBlackboard bb, int startIndex)
    {
        for (int i = startIndex; i < _children.Count; i++)
            _children[i].Halt(bb);
    }
}
