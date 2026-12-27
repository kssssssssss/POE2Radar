using System.Diagnostics;
using POE2Radar.Core.Domain;
using POE2Radar.Overlay.Combat;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Modules;
using POE2Radar.Overlay.Scripting;

namespace POE2Radar.Overlay.Runtime;

public sealed record StrategyStatus(
    bool Running,
    string ModeName,
    string CombatName,
    long Ticks,
    string LastBand,
    string LastAction,
    string AreaCode,
    int ActivePlugins,
    int TraceCount,
    InputArbiterStats InputStats);

public sealed class StrategyRunner : IDisposable
{
    private const ushort EscapeVk = 0x1B;

    private readonly IScriptRuntime _runtime;
    private readonly ScriptStorage _storage;
    private readonly IBotMode _mode;
    private readonly ICombatRoutine _combat;
    private readonly CombatConfigHub? _combatHub;
    private readonly List<IPlugin> _plugins;
    private readonly bool _ownsArbiter;
    private readonly object _runLock = new();
    private readonly object _statusLock = new();

    private CancellationTokenSource? _cts;
    private Task? _worker;
    private volatile bool _running;
    private long _ticks;
    private DecisionBand _lastBand = DecisionBand.Idle;
    private string _lastAction = "";
    private string _lastAreaCode = "";
    private bool _disposed;

    public DecisionTraceLog Traces { get; } = new();
    public WorldModel World { get; }
    public InputArbiter Arbiter { get; }
    public NavigatorService Navigator { get; }
    public bool IsRunning => _running;

    public StrategyRunner(
        IScriptRuntime runtime,
        ScriptStorage storage,
        IBotMode mode,
        ICombatRoutine combat,
        IEnumerable<IPlugin>? plugins = null,
        InputArbiter? arbiter = null,
        WorldModel? world = null,
        NavigatorService? navigator = null,
        CombatConfigHub? combatHub = null)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(mode);
        ArgumentNullException.ThrowIfNull(combat);

        _runtime = runtime;
        _storage = storage;
        _mode = mode;
        _combat = combat;
        _combatHub = combatHub ?? (combat as ModularCombatRoutine)?.Hub;
        _plugins = plugins?.Where(p => p is not null).ToList() ?? [];

        _ownsArbiter = arbiter is null;
        Arbiter = arbiter ?? new InputArbiter(runtime.Input, runtime.Clock);
        World = world ?? new WorldModel(runtime.Clock);
        Navigator = navigator ?? new NavigatorService(runtime.Clock, runtime.SetScriptPathHighlight);
    }

    public DecisionTrace StepOnce(int tickIntervalMs = 100, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var sw = Stopwatch.StartNew();
        var tick = Interlocked.Increment(ref _ticks);
        var snap = _runtime.GetSnapshot();
        var area = new AreaIdentity(snap.AreaCode ?? "", snap.AreaHash);

        var events = World.Update(new WorldFrameInput(
            InGame: snap.InGame,
            Area: area,
            AreaLevel: snap.AreaLevel,
            PlayerGrid: snap.PlayerGrid,
            Vitals: snap.Vitals,
            Entities: snap.Entities,
            Landmarks: snap.Landmarks,
            Terrain: snap.Terrain,
            NpcDialog: snap.NpcDialog,
            Quests: snap.Quests,
            ResurrectDialog: snap.ResurrectDialog));

        var zoneChanged = false;
        for (var i = 0; i < events.Count; i++)
        {
            if (events[i].Kind == WorldEventKind.ZoneChanged)
            {
                zoneChanged = true;
                break;
            }
        }

        if (zoneChanged)
        {
            Navigator.ClearCache();
            _mode.OnZoneChanged(area);
            for (var i = 0; i < _plugins.Count; i++)
                _plugins[i].OnZoneChanged(area);
        }

        RunPassiveObservers(snap, ct);

        DecisionTrace trace;
        if (!snap.InGame)
        {
            trace = CreateTrace(tick, area.Code, DecisionBand.Idle, "StrategyRunner", "not_in_game", "waiting", sw);
        }
        else
        {
            trace = EvaluatePreemptiveBands(tick, snap, area, sw, ct);
        }

        Traces.Record(trace);
        lock (_statusLock)
        {
            _lastBand = trace.Band;
            _lastAction = trace.Action;
            _lastAreaCode = trace.AreaCode;
        }

        if (tickIntervalMs > 0)
            _runtime.Clock.Sleep(tickIntervalMs, ct);

        return trace;
    }

    public IReadOnlyList<DecisionTrace> RunTicks(
        int maxTicks,
        int tickIntervalMs = 100,
        Func<WorldModel, bool>? stopWhen = null,
        CancellationToken ct = default)
    {
        if (maxTicks <= 0)
            return Array.Empty<DecisionTrace>();

        var results = new List<DecisionTrace>(Math.Min(maxTicks, 256));
        for (var i = 0; i < maxTicks; i++)
        {
            ct.ThrowIfCancellationRequested();
            var trace = StepOnce(tickIntervalMs, ct);
            results.Add(trace);
            if (stopWhen is not null && stopWhen(World))
                break;
        }

        return results;
    }

    public void Start(int tickIntervalMs = 100)
    {
        lock (_runLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_running)
                return;
            if (_combatHub is not null && !_combatHub.TryAcquireDriver("StrategyRunner", out var owner))
                throw new InvalidOperationException($"Cannot start StrategyRunner while {owner} is actively driving the character");

            var interval = Math.Max(10, tickIntervalMs);
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _running = true;

            _worker = Task.Run(() =>
            {
                try
                {
                    while (!token.IsCancellationRequested)
                    {
                        StepOnce(interval, token);
                    }
                }
                catch (OperationCanceledException) { }
                finally
                {
                    Arbiter.ReleaseAll(includeSurvival: false);
                    _combatHub?.ReleaseDriver("StrategyRunner");
                    _running = false;
                }
            }, token);
        }
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        Task? worker;

        lock (_runLock)
        {
            cts = _cts;
            worker = _worker;
            _cts = null;
            _worker = null;
            _running = false;
        }

        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
        }

        if (worker is not null)
        {
            try { worker.Wait(TimeSpan.FromSeconds(2)); } catch { }
        }

        cts?.Dispose();
    }

    public StrategyStatus GetStatus()
    {
        DecisionBand lastBand;
        string lastAction;
        string areaCode;

        lock (_statusLock)
        {
            lastBand = _lastBand;
            lastAction = _lastAction;
            areaCode = _lastAreaCode;
        }

        var activePlugins = 0;
        for (var i = 0; i < _plugins.Count; i++)
        {
            if (_plugins[i].Enabled)
                activePlugins++;
        }

        return new StrategyStatus(
            Running: _running,
            ModeName: _mode.Name,
            CombatName: _combat.Name,
            Ticks: Interlocked.Read(ref _ticks),
            LastBand: lastBand.ToString(),
            LastAction: lastAction,
            AreaCode: areaCode,
            ActivePlugins: activePlugins,
            TraceCount: Traces.Count,
            InputStats: Arbiter.GetStats());
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Stop();

        if (_ownsArbiter)
            Arbiter.Dispose();
    }

    private void RunPassiveObservers(ScriptGameSnapshot snap, CancellationToken ct)
    {
        for (var i = 0; i < _plugins.Count; i++)
        {
            var plugin = _plugins[i];
            if (plugin.Enabled && plugin.Band == DecisionBand.Idle)
                plugin.OnTick(snap, World, Arbiter, ct);
        }
    }

    private DecisionTrace EvaluatePreemptiveBands(
        long tick,
        ScriptGameSnapshot snap,
        AreaIdentity area,
        Stopwatch sw,
        CancellationToken ct)
    {
        // Band 1: Survival (e.g. AutoFlaskPlugin)
        if (TryRunPluginsForBand(DecisionBand.Survival, snap, ct, out var survPlugin, out var survResult))
            return CreateTrace(tick, area.Code, DecisionBand.Survival, survPlugin.Name, "plugin_tick", survResult.Summary, sw);

        // Band 2: HazardDodge
        if (TryRunPluginsForBand(DecisionBand.HazardDodge, snap, ct, out var hazardPlugin, out var hazardResult))
            return CreateTrace(tick, area.Code, DecisionBand.HazardDodge, hazardPlugin.Name, "plugin_tick", hazardResult.Summary, sw);

        // Band 3: Interrupt (plugins + unexpected open dialog)
        if (TryRunPluginsForBand(DecisionBand.Interrupt, snap, ct, out var intPlugin, out var intResult))
            return CreateTrace(tick, area.Code, DecisionBand.Interrupt, intPlugin.Name, "plugin_tick", intResult.Summary, sw);

        if (snap.NpcDialog is { IsOpen: true } dlg && !IsDialogExpectedByMode(snap))
        {
            Arbiter.TapWithPriority(EscapeVk, 35, InputPriority.Dialog, ct);
            return CreateTrace(
                tick,
                area.Code,
                DecisionBand.Interrupt,
                "StrategyRunner",
                "dismiss_unexpected_dialog",
                string.IsNullOrEmpty(dlg.Title) ? "closed" : dlg.Title,
                sw);
        }

        // Band 4: Combat
        if (TryRunPluginsForBand(DecisionBand.Combat, snap, ct, out var combatPlugin, out var combatPluginResult))
            return CreateTrace(tick, area.Code, DecisionBand.Combat, combatPlugin.Name, "plugin_tick", combatPluginResult.Summary, sw);

        if (_combat.ShouldEngage(World))
        {
            var combatRes = _combat.EvaluateTick(snap, World, Arbiter, Navigator, ct);
            if (combatRes.Handled)
            {
                return CreateTrace(
                    tick,
                    area.Code,
                    DecisionBand.Combat,
                    _combat.Name,
                    "evaluate_combat",
                    combatRes.Summary,
                    sw);
            }
        }

        // Band 5: Objective
        if (TryRunPluginsForBand(DecisionBand.Objective, snap, ct, out var objPlugin, out var objResult))
            return CreateTrace(tick, area.Code, DecisionBand.Objective, objPlugin.Name, "plugin_tick", objResult.Summary, sw);

        var modeRes = _mode.EvaluateTick(snap, World, Arbiter, Navigator, _storage, ct);
        if (modeRes.Handled)
        {
            var band = ParseBand(modeRes.Band, DecisionBand.Objective);
            return CreateTrace(tick, area.Code, band, _mode.Name, "evaluate_mode", modeRes.Summary, sw);
        }

        // Band 6: Navigation plugins fallback
        if (TryRunPluginsForBand(DecisionBand.Navigation, snap, ct, out var navPlugin, out var navResult))
            return CreateTrace(tick, area.Code, DecisionBand.Navigation, navPlugin.Name, "plugin_tick", navResult.Summary, sw);

        var idleBand = ParseBand(modeRes.Band, DecisionBand.Idle);
        return CreateTrace(tick, area.Code, idleBand, _mode.Name, "idle", modeRes.Summary, sw);
    }

    private bool TryRunPluginsForBand(
        DecisionBand band,
        ScriptGameSnapshot snap,
        CancellationToken ct,
        out IPlugin matchedPlugin,
        out PluginTickResult matchedResult)
    {
        for (var i = 0; i < _plugins.Count; i++)
        {
            var plugin = _plugins[i];
            if (!plugin.Enabled || plugin.Band != band)
                continue;

            var res = plugin.OnTick(snap, World, Arbiter, ct);
            if (res.Handled)
            {
                matchedPlugin = plugin;
                matchedResult = res;
                return true;
            }
        }

        matchedPlugin = null!;
        matchedResult = null!;
        return false;
    }

    private bool IsDialogExpectedByMode(ScriptGameSnapshot snap)
        => (_mode is CampaignProfileMode profileMode && profileMode.ExpectsDialog(snap, _storage))
           || (_mode is ReactiveMissionMode reactiveMode && reactiveMode.ExpectsDialog(snap));

    private DecisionTrace CreateTrace(
        long tick,
        string areaCode,
        DecisionBand band,
        string actor,
        string action,
        string outcome,
        Stopwatch sw)
    {
        return new DecisionTrace(
            Tick: tick,
            TimestampUtc: _runtime.Clock.UtcNow,
            AreaCode: areaCode,
            Band: band,
            Actor: actor,
            Action: action,
            Outcome: outcome,
            DurationMs: sw.Elapsed.TotalMilliseconds);
    }

    private static DecisionBand ParseBand(string? bandName, DecisionBand fallback)
        => !string.IsNullOrWhiteSpace(bandName) && Enum.TryParse<DecisionBand>(bandName, ignoreCase: true, out var parsed)
            ? parsed
            : fallback;
}
