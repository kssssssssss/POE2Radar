using Jint;
using Jint.Native;
using POE2Radar.Overlay.Combat;
using POE2Radar.Overlay.Input;

namespace POE2Radar.Overlay.Scripting;

internal sealed class ScriptHostApi
{
    private readonly ScriptHostContext _ctx;

    public GameApi Game { get; }
    public PlayerApi Player { get; }
    public WorldApi World { get; }
    public NavApi Nav { get; }
    public CombatApi Combat { get; }
    public InputApi Input { get; }
    public UiApi Ui { get; }
    public QuestApi Quest { get; }
    public BuildApi Build { get; }
    public LootApi Loot { get; }
    public MissionApi Mission { get; }
    public ScriptMetaApi Script { get; }
    public DryRunInputGuard? DryRunGuard => _ctx.DryRunGuard;
    public CombatSessionState CombatSession => _ctx.CombatSession;

    public ScriptHostApi(
        IScriptRuntime runtime,
        ScriptStorage storage,
        Action<string> log,
        Action<string> setStep,
        bool dryRun,
        CancellationToken ct,
        DryRunInputGuard? dryRunGuard = null,
        ScriptTestGuard? testGuard = null,
        CancellationTokenSource? sessionCts = null,
        CombatConfigHub? combatHub = null,
        InputArbiter? sharedArbiter = null,
        long sessionId = 0,
        Func<bool, (bool Ok, string? Error)>? triggerAutoLogin = null,
        Func<bool>? isAutoLoginRunning = null)
    {
        _ctx = new ScriptHostContext(runtime, storage, log, setStep, dryRun, ct, dryRunGuard, testGuard, sessionCts, combatHub, sharedArbiter, sessionId, triggerAutoLogin, isAutoLoginRunning);

        Game = new GameApi(_ctx);
        Player = new PlayerApi(_ctx);
        World = new WorldApi(_ctx);
        Input = new InputApi(_ctx);
        Ui = new UiApi(_ctx, Input);
        Quest = new QuestApi(_ctx);
        Combat = new CombatApi(_ctx, Player, World, Input, Ui);
        Nav = new NavApi(_ctx, Game, Player, World, Input, Ui, Combat.clearNearby, () => Combat.dodgeHazard());
        Combat.BindStepToward(Nav.stepToward);
        Build = new BuildApi(_ctx, Game, Player, World, Combat, Input, _ctx.CombatHub.Builds);
        Loot = new LootApi(_ctx, Player, World, Nav, Input, Build.GetPreferredWeaponTypes);
        Combat.BindLoot(Loot.pickupNearby);
        Mission = new MissionApi(_ctx, Game, Player, World, Nav, Combat, Ui, Loot, Build);
        Script = new ScriptMetaApi(_ctx);
    }

    internal void BindEngine(Engine engine) => _ctx.Engine = engine;

    public void Log(object? msg) => _ctx.Log(msg);

    public void Sleep(int ms) => _ctx.Sleep(ms);

    public bool IsRunning() => _ctx.IsRunning();

    public bool WaitUntil(JsValue predicate, int timeoutMs = 15000, int pollMs = 100)
        => _ctx.WaitUntil(predicate, timeoutMs, pollMs);
}
