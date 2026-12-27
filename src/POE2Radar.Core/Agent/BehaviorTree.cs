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
    Objective,
    Navigation,
}

public enum AgentIntentKind
{
    None,
    UseLifeFlask,
    DismissModal,
    DodgeRoll,
    MoveTo,
    CastPrimarySkill,
    InteractEntity,
    EnterTransition,
    TalkNpc,
    OpenTownPortal,
}

public sealed record AgentIntent(
    SubsumptionBand Band,
    AgentIntentKind Kind,
    Vector2 TargetGrid = default,
    uint TargetEntityId = 0,
    string Label = "",
    string Reason = "");

public sealed class AgentBlackboard
{
    private readonly Dictionary<string, object?> _values = new(StringComparer.Ordinal);

    public AgentFrame Frame { get; set; } = null!;
    public LayeredCostmap Costmap { get; set; } = null!;
    public UtilityMemory UtilityMemory { get; } = new();
    public SupervisedActionRunner ActionSupervisor { get; } = new();
    public HashSet<string> CompletedMilestones { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<uint> BlacklistedInteractableIds { get; } = new();
    public Vector2 LastHeading { get; set; }
    public int OrbitSign { get; set; } = 1;
    public AgentIntent ActiveIntent { get; set; } = new(SubsumptionBand.Idle, AgentIntentKind.None);
    public UtilityDecisionResult? LastCombatScores { get; set; }
    public SteeringResult? LastSteering { get; set; }
    public string ActiveHtnTask { get; set; } = "";
    public int HaltCount { get; private set; }

    public void RecordHalt() => HaltCount++;

    public void Set<T>(string key, T value) => _values[key] = value;

    public bool TryGet<T>(string key, out T value)
    {
        if (_values.TryGetValue(key, out var raw) && raw is T typed)
        {
            value = typed;
            return true;
        }
        value = default!;
        return false;
    }

    public void OnZoneChanged()
    {
        BlacklistedInteractableIds.Clear();
        ActionSupervisor.Cancel("zone_changed");
        LastHeading = Vector2.Zero;
    }
}

public interface IBtNode
{
    string Name { get; }
    BtStatus Tick(AgentBlackboard bb);
    void Halt(AgentBlackboard bb);
}

public sealed class ConditionNode : IBtNode
{
    private readonly Func<AgentBlackboard, bool> _predicate;

    public string Name { get; }

    public ConditionNode(string name, Func<AgentBlackboard, bool> predicate)
    {
        Name = name;
        _predicate = predicate;
    }

    public BtStatus Tick(AgentBlackboard bb) => _predicate(bb) ? BtStatus.Success : BtStatus.Failure;
    public void Halt(AgentBlackboard bb) { }
}

public sealed class ActionNode : IBtNode
{
    private readonly Func<AgentBlackboard, BtStatus> _tick;
    private readonly Action<AgentBlackboard>? _onHalt;
    private bool _wasRunning;

    public string Name { get; }

    public ActionNode(string name, Func<AgentBlackboard, BtStatus> tick, Action<AgentBlackboard>? onHalt = null)
    {
        Name = name;
        _tick = tick;
        _onHalt = onHalt;
    }

    public BtStatus Tick(AgentBlackboard bb)
    {
        var status = _tick(bb);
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

    public BtStatus Tick(AgentBlackboard bb)
    {
        for (int i = 0; i < _children.Count; i++)
        {
            var status = _children[i].Tick(bb);
            if (status == BtStatus.Failure)
            {
                HaltFrom(bb, i + 1);
                if (_runningIndex == i)
                    _children[i].Halt(bb);
                _runningIndex = -1;
                return BtStatus.Failure;
            }
            if (status == BtStatus.Running)
            {
                HaltFrom(bb, i + 1);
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

    public BtStatus Tick(AgentBlackboard bb)
    {
        for (int i = 0; i < _children.Count; i++)
        {
            var status = _children[i].Tick(bb);
            if (status == BtStatus.Success)
            {
                HaltExcept(bb, i);
                _runningIndex = -1;
                return BtStatus.Success;
            }
            if (status == BtStatus.Running)
            {
                HaltExcept(bb, i);
                _runningIndex = i;
                return BtStatus.Running;
            }
        }

        HaltFrom(bb, 0);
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
