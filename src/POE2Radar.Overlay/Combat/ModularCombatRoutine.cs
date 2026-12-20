using POE2Radar.Core.BuildEngine;
using POE2Radar.Core.Combat;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Time;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Modules;
using POE2Radar.Overlay.Scripting;

namespace POE2Radar.Overlay.Combat;

/// <summary>
/// <see cref="ICombatRoutine"/> adapter backed directly by <see cref="UnifiedCombatService"/>
/// so <c>StrategyRunner</c> shares the exact same combat decision engine, plugin host,
/// skill-bar verifier, velocity lead-aimer, and execution feedback as campaign scripts.
/// </summary>
public sealed class ModularCombatRoutine : ICombatRoutine
{
    private readonly CombatConfigHub _hub;
    private readonly UnifiedCombatService _service;
    private readonly CombatSessionState _session;
    private readonly IScriptRuntime? _runtime;

    public string Name => $"ModularCombat:{_hub.Profiles.ActiveId}";
    public CombatConfigHub Hub => _hub;
    public CombatProfileStore Store => _hub.Profiles;
    public CombatPluginHost Plugins => _hub.Plugins;
    public SmartFlaskManager Flasks => _session.Flasks;
    public UnifiedCombatService Service => _service;
    public CombatSessionState Session => _session;
    public CombatDecisionTrace? LastTrace { get; private set; }

    public ModularCombatRoutine(CombatConfigHub hub, IScriptRuntime? runtime = null, IClock? clock = null)
    {
        _hub = hub;
        var clk = clock ?? runtime?.Clock ?? SystemClock.Instance;
        _runtime = runtime;
        _service = new UnifiedCombatService(hub, clk);
        _session = new CombatSessionState(sessionId: 0, clk);
    }

    public ModularCombatRoutine(CombatProfileStore store, CombatPluginHost plugins, IClock? clock = null)
        : this(new CombatConfigHub(store, plugins, new BuildProfileRegistry(Path.Combine(Path.GetTempPath(), "poe2_mod_builds"), loadEmbedded: true), store.DirectoryPath), null, clock)
    {
    }

    public bool ShouldEngage(WorldModel world)
    {
        var profile = _hub.ResolveActiveProfile(out _, out _);
        if (world.FindHostileMonsters(profile.Range.EngageRadius).Count > 0)
            return true;
        var bosses = world.FindBosses(profile.Range.EngageRadius + 20f, includeDormant: true);
        return bosses.Any(b => b.IsAlive && !b.IsTargetable && !world.IsBlacklisted(b.Id));
    }

    public CombatActionResult EvaluateTick(
        ScriptGameSnapshot snap,
        WorldModel world,
        InputArbiter arbiter,
        NavigatorService navigator,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var profile = _hub.ResolveActiveProfile(out _, out _);
        var spec = new CombatEngagementSpec(
            Caller: "strategy_runner",
            IsBossEncounter: false,
            EngageRadius: MathF.Max(profile.Range.EngageRadius, 52f),
            AllowChase: true,
            DodgeHazards: profile.Evasion.Enabled,
            AutoResurrect: false);

        var rt = _runtime ?? new SingleSnapshotRuntimeAdapter(snap, arbiter, _service.Hub is not null ? SystemClock.Instance : SystemClock.Instance);
        var outcome = _service.EvaluateSingleTick(
            snap, world, arbiter, spec, _session, rt,
            dryRun: false, disableAutoFlask: false, ct: ct);

        LastTrace = outcome.Trace;
        return new CombatActionResult(outcome.Handled, outcome.Summary, outcome.Trace.PrimaryTargetId ?? 0);
    }

    private sealed class SingleSnapshotRuntimeAdapter(ScriptGameSnapshot snap, IScriptInput input, IClock clock) : IScriptRuntime
    {
        public IScriptInput Input => input;
        public IClock Clock => clock;
        public bool AutoRulesEnabled { get; set; }
        public ScriptGameSnapshot GetSnapshot() => snap;
        public void SetScriptPathHighlight(List<(int X, int Y)>? path, string? label) { }
    }
}
