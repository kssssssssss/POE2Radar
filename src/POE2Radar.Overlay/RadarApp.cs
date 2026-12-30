using System.Runtime.InteropServices;
using NumVec2 = System.Numerics.Vector2;
using POE2Radar.Core;
using POE2Radar.Core.Agent;
using POE2Radar.Core.Cheats;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Core.Geometry;
using POE2Radar.Core.Pathfinding;
using static POE2Radar.Core.Pathfinding.ExplorationTracker;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Modules;
using POE2Radar.Overlay.Native;
using POE2Radar.Overlay.Automation;
using POE2Radar.Overlay.Combat;
using POE2Radar.Overlay.Postmortem;
using POE2Radar.Overlay.Runtime;
using POE2Radar.Overlay.Scripting;
using POE2Radar.Overlay.Web;

#pragma warning disable CA1416

namespace POE2Radar.Overlay;

public sealed class RadarApp : IDisposable
{
    private const int TargetHz = 144;
    private const int WorldHz = 50;

    private readonly ProcessHandle _process;
    private readonly MemoryReader _reader;
    private readonly Poe2Live _live;
    private readonly CheatManager _cheats;
    private readonly OverlayWindow _window;
    private readonly OverlayRenderer _renderer;
    private readonly WatchedEntities _watched;
    private readonly PathingTargets _pathing;
    private readonly AutoRuleEngine _autoRules;
    private readonly CombatProfileStore _combatProfiles;
    private readonly CombatPluginHost _combatPlugins;
    private readonly CombatConfigHub _combatHub;
    private readonly SwappableScriptInput _inputRouter;
    private readonly InputArbiter _inputArbiter;
    private readonly ScriptEngine _scripts;
    private readonly IScriptRuntime _scriptRuntime;
    private readonly DeathRecoveryPlugin _deathRecovery;
    private readonly HazardDodgePlugin _hazardDodge;
    private readonly AutoProgressionPlugin _autoProgression;
    private readonly FlightRecorderService _flightRecorder;
    private readonly FlightRecorderPlugin _flightRecorderPlugin;
    private readonly LiveBossSystemIdProbe _bossSysIdProbe;
    private readonly AgentDebugRepairService _postmortemRepair;
    private readonly SessionTelemetryTracker _telemetry;
    private readonly WorldModel _safetyWorld = new();
    private DateTime _safetyTickAt = DateTime.MinValue;
    private readonly StrategyRunner _strategy;
    private readonly AutoLoginService _autoLogin;
    private readonly bool _ownsAutoLogin;
    private readonly ApiServer _api;
    private readonly RadarSettings _radarSettings;
    private SettingsForm? _settingsForm;
    private volatile RadarState _state = RadarState.Empty;
    private volatile ScriptGameSnapshot _scriptSnapshot = EmptySnapshot;
    private volatile List<(int X, int Y)>? _scriptPathPoints;
    private volatile string? _scriptPathLabel;
    private readonly object _scriptLookaheadLock = new();
    private (int X, int Y)? _scriptLookahead;
    private byte[]? _lastTerrainRaw;
    private DateTime _lastTerrainRefreshAt = DateTime.MinValue;
    private volatile bool _terrainRefreshRequested;

    private static readonly ScriptGameSnapshot EmptySnapshot = new(
        false, false, "", 0, 0, false, NumVec2.Zero, default, "", 0, null,
        Array.Empty<Poe2Live.EntityDot>(), Array.Empty<Poe2Live.Landmark>(),
        null, 0, static (_, _) => false, null, 0, 0, 0, 0);

    private DateTime _worldAt = DateTime.MinValue;
    private List<Poe2Live.EntityDot> _entities = new();
    private IReadOnlyList<Poe2Live.Landmark> _landmarks = Array.Empty<Poe2Live.Landmark>();
    private IReadOnlyList<Poe2Live.TilePathEntry> _tilePaths = Array.Empty<Poe2Live.TilePathEntry>();
    private Poe2Live.TerrainData? _terrain;
    private Poe2Live.NpcDialogInfo _npcDialog = Poe2Live.NpcDialogInfo.Closed;
    private Poe2Live.ResurrectDialogInfo _resurrectDialog = Poe2Live.ResurrectDialogInfo.Closed;
    private Poe2Live.ModalOverlayInfo _modalOverlay = Poe2Live.ModalOverlayInfo.Closed;
    private SanctumHudSnapshot _sanctumHud = SanctumHudSnapshot.Empty;
    private nint _hoveredEntityAddress;
    private Poe2Live.ProgressionUiInfo _progressionUi = Poe2Live.ProgressionUiInfo.Empty;
    private Poe2Live.InventoryUiInfo _inventoryUi = Poe2Live.InventoryUiInfo.Empty;
    private PersistentInventorySnapshot _persistentInventory = PersistentInventorySnapshot.Empty;
    private CharacterMemorySnapshot _characterMemory = CharacterMemorySnapshot.Empty;
    private WorldMapSnapshot _worldMap = WorldMapSnapshot.Empty;
    private MinionSnapshotInfo? _liveMinions;
    private IReadOnlyList<Poe2Live.GroundLabelInfo> _groundLabels = Array.Empty<Poe2Live.GroundLabelInfo>();
    private IReadOnlyList<Poe2Live.QuestEntry> _quests = Array.Empty<Poe2Live.QuestEntry>();
    private uint _areaHash;
    private nint _lastAreaInstance;
    private volatile nint _gameHwnd;
    private volatile bool _shutdown;
    public bool ProcessExited { get; private set; }
    public string? ScriptNameBeforeProcessExit { get; private set; }

    private DateTime _nextKeyAt = DateTime.MinValue;
    private List<(int X, int Y)>? _pathPoints;
    private NumVec2 _lastPathPlayerGrid;
    private string _lastPathTarget = "";
    private DateTime _lastPathLogUtc = DateTime.MinValue;
    private string? _manualPathPattern;
    private (int X, int Y)? _manualPathGridTarget;
    private readonly List<(float ScreenX, float ScreenY, string Metadata)> _entityScreenPos = new();
    private readonly ExplorationTracker _exploration = new();
    private readonly ZoneFloorGraphTracker _floorGraph = new();
    private string? _inspectedEntity;
    private string? _inspectedMeta;
    private DateTime _inspectedAt;
    private readonly List<(float ScreenX, float ScreenY, float GridX, float GridY, string Name)> _landmarkScreenPos = new();

    private DateTime _nextToggleAt = DateTime.MinValue;
    private DateTime _lastAutoKeyAt = DateTime.MinValue;
    private DateTime _moveSampleAt = DateTime.MinValue;
    private NumVec2 _moveSampleGrid;
    private bool _playerMoving;
    private float _hpPct = 100f, _manaPct = 100f, _esPct = 0f;
    private bool _hasEs;
    private Poe2Live.Vitals? _lastVitals;
    private Vector3 _lastPlayerWorld;
    private string _flaskNote = "";
    private string _areaCode = "", _charName = "";
    private int _charLevel;
    private float[]? _cameraMatrix;
    private bool _overlayVisible = true;
    private string _lastScriptName = "00_act1_mission.js";

    private DateTime _nextCheatKeyAt = DateTime.MinValue;
    private static readonly (int Vk, string Name)[] CheatKeys =
    [
        (0x70, "NoAtlasFog"),        // F1
        (0x71, "RevealMap"),         // F2
        (0x72, "InfiniteZoom"),      // F3
        (0x73, "EnemyHealthBars"),   // F4
        (0x74, "PlayerLightRadius"), // F5
    ];

    public void RequestShutdown() => _shutdown = true;

    private InputExecutionOptions BuildInputOptionsFromSettings()
    {
        InputExecutionOptions opts = default!;
        _radarSettings.WithLock(s =>
        {
            var mode = Enum.TryParse<InputExecutionMode>(s.InputExecutionMode, ignoreCase: true, out var parsed)
                ? parsed
                : InputExecutionMode.HybridBackgroundKeys;
            opts = new InputExecutionOptions(
                Mode: mode,
                AutoFocusOnStart: s.AutoFocusOnStart,
                RestoreCursorAfterClick: s.RestoreCursorAfterClick,
                RemoteEndpoint: string.IsNullOrWhiteSpace(s.RemoteInputEndpoint)
                    ? "http://127.0.0.1:7788"
                    : s.RemoteInputEndpoint.Trim(),
                RemoteToken: s.RemoteInputToken ?? "");
        });
        return opts;
    }

    public object GetInputExecutionStatus() => _inputRouter.GetStatusSnapshot();

    public object UpdateInputExecutionOptions(InputExecutionOptions opts)
    {
        ArgumentNullException.ThrowIfNull(opts);
        var normalizedEndpoint = string.IsNullOrWhiteSpace(opts.RemoteEndpoint)
            ? "http://127.0.0.1:7788"
            : opts.RemoteEndpoint.Trim();
        var normalized = opts with
        {
            RemoteEndpoint = normalizedEndpoint,
            RemoteToken = opts.RemoteToken ?? "",
        };
        _radarSettings.WithLock(s =>
        {
            s.InputExecutionMode = normalized.Mode.ToString();
            s.AutoFocusOnStart = normalized.AutoFocusOnStart;
            s.RestoreCursorAfterClick = normalized.RestoreCursorAfterClick;
            s.RemoteInputEndpoint = normalized.RemoteEndpoint;
            s.RemoteInputToken = normalized.RemoteToken;
        });
        _radarSettings.Save();
        _inputRouter.Configure(normalized);
        return _inputRouter.GetStatusSnapshot();
    }

    public object GetAutoProgressionPluginStatus() => _autoProgression.GetStatusSnapshot();

    public object SetAutoProgressionPluginEnabled(bool enabled)
    {
        _radarSettings.WithLock(s => s.EnableAutoProgressionPlugin = enabled);
        _radarSettings.Save();
        _autoProgression.Enabled = enabled;
        return _autoProgression.GetStatusSnapshot();
    }

    private void SyncSafetySettings()
    {
        _deathRecovery.Enabled = _radarSettings.EnableAutoResurrect;
        _deathRecovery.PreferCheckpoint = _radarSettings.ResurrectPreferCheckpoint;
        _hazardDodge.Enabled = _radarSettings.EnableHazardDodge;
        _autoProgression.Enabled = _radarSettings.EnableAutoProgressionPlugin;
        var inputOpts = BuildInputOptionsFromSettings();
        if (_inputRouter.Options != inputOpts)
            _inputRouter.Configure(inputOpts);
        SendInputNative.UserYield.Enabled = _radarSettings.YieldOnUserMouse;
        SendInputNative.UserYield.YieldDurationMs = _radarSettings.UserMouseYieldMs;
        SendInputNative.UserYield.MoveThresholdPx = _radarSettings.UserMouseThresholdPx;
    }

    public RadarApp(ProcessHandle process, MemoryReader reader, nint gameStateSlot, AutoLoginService? sharedAutoLogin = null, QaHostOptions? qaOptions = null)
    {
        _process = process;
        _reader = reader;
        _live = new Poe2Live(reader, gameStateSlot);
        _cheats = new CheatManager(process, reader);
        Console.WriteLine("Hotkeys: F1-F5 cheats, F6 script start/stop, F7 pathing, F8 auto-rules, F9 settings, F10 overlay, F11 web dashboard");
        _window = OverlayWindow.Create();
        _renderer = new OverlayRenderer(_window);
        var procPath = Environment.ProcessPath ?? "";
        var defaultBaseDir = (!string.IsNullOrWhiteSpace(procPath)
            && !string.Equals(Path.GetFileNameWithoutExtension(procPath), "dotnet", StringComparison.OrdinalIgnoreCase))
            ? Path.GetDirectoryName(procPath)!
            : AppContext.BaseDirectory;
        var configDir = !string.IsNullOrWhiteSpace(qaOptions?.ScriptsDir)
            ? (Path.GetDirectoryName(qaOptions.ScriptsDir.TrimEnd('\\', '/')) ?? Path.Combine(defaultBaseDir, "config"))
            : Path.Combine(defaultBaseDir, "config");
        Directory.CreateDirectory(configDir);
        _live.UiKnowledge = UiOverlayKnowledgeBase.InitializeShared(Path.Combine(configDir, "ui_overlay_knowledge.json"));
        DateTime? clientStartUtc = null;
        try
        {
            using var proc = System.Diagnostics.Process.GetProcessById(process.ProcessId);
            clientStartUtc = proc.StartTime.ToUniversalTime();
        }
        catch { }
        _telemetry = new SessionTelemetryTracker(Path.Combine(configDir, "session_telemetry.json"), clientStartUtc);
        _radarSettings = RadarSettings.Load(Path.Combine(configDir, "radar_settings.json"));
        _watched = new WatchedEntities(Path.Combine(configDir, "watched_entities.json"));
        _pathing = new PathingTargets(Path.Combine(configDir, "pathing_targets.json"));
        _autoRules = new AutoRuleEngine(Path.Combine(configDir, "auto_rules.json"));
        _combatProfiles = new CombatProfileStore(Path.Combine(configDir, "combat_profiles"));
        _combatPlugins = new CombatPluginHost(Path.Combine(configDir, "combat_plugins"));
        _combatHub = new CombatConfigHub(
            _combatProfiles,
            _combatPlugins,
            new POE2Radar.Core.BuildEngine.BuildProfileRegistry(Path.Combine(configDir, "builds"), loadEmbedded: true),
            configDir);
        if (qaOptions is { QaTestMode: true })
            _autoRules.Enabled = false;
        var scriptsDir = !string.IsNullOrWhiteSpace(qaOptions?.ScriptsDir) ? qaOptions.ScriptsDir : Path.Combine(configDir, "scripts");
        var scriptStorage = new ScriptStorage(scriptsDir);
        _inputRouter = new SwappableScriptInput(() => _gameHwnd, BuildInputOptionsFromSettings());
        _inputArbiter = new InputArbiter(_inputRouter);
        if (sharedAutoLogin is not null)
        {
            _autoLogin = sharedAutoLogin;
            _ownsAutoLogin = false;
            _autoLogin.AttachLiveProviders(
                isInGame: () => _state.InGame,
                getGameHwnd: () => _gameHwnd,
                readLoginUi: () => _live.ReadLoginUiSnapshot());
        }
        else
        {
            _autoLogin = new AutoLoginService(
                AutoLoginConfig.Load(Path.Combine(configDir, "auto_login.json")),
                new LiveAutoLoginHost(
                    isInGame: () => _state.InGame,
                    getGameHwnd: () => _gameHwnd,
                    readLoginUi: () => _live.ReadLoginUiSnapshot()));
            _ownsAutoLogin = true;
        }
        var scriptRuntime = new RadarScriptRuntime(this);
        _scriptRuntime = scriptRuntime;
        _scripts = new ScriptEngine(
            scriptRuntime,
            scriptStorage,
            qaOptions,
            _combatHub,
            _inputArbiter,
            triggerAutoLogin: dry =>
            {
                var r = _autoLogin.Start(dry);
                return (r.Ok, r.Error);
            },
            isAutoLoginRunning: () => _autoLogin.GetStatus().Running);
        _deathRecovery = new DeathRecoveryPlugin();
        _hazardDodge = new HazardDodgePlugin();
        _autoProgression = new AutoProgressionPlugin(_combatHub, log: msg => Console.WriteLine(msg));
        var incidentsDir = Path.Combine(configDir, "incidents");
        _flightRecorder = new FlightRecorderService(
            incidentsDir,
            getScriptStatus: () => _scripts.GetStatus(),
            getCombatTraces: () => _scripts.GetCurrentOrLastCombatTraces(),
            getDecisionTraces: () => _strategy?.Traces.GetRecent(120) ?? Array.Empty<DecisionTrace>(),
            getUnknownVisualTelemetry: () => _scripts.GetCurrentOrLastUnknownVisualTelemetry(),
            log: msg => Console.WriteLine(msg));
        _flightRecorderPlugin = new FlightRecorderPlugin(_flightRecorder);
        _bossSysIdProbe = new LiveBossSystemIdProbe(_reader, incidentsDir, log: msg => Console.WriteLine(msg));
        SyncSafetySettings();
        _strategy = new StrategyRunner(
            scriptRuntime,
            scriptStorage,
            new ReactiveMissionMode(
                "ReactiveAct1",
                POE2Radar.Core.Agent.Act1MissionCatalog.DefaultSteps,
                combatHub: _combatHub,
                runtime: scriptRuntime,
                onRunTownProgression: (opts, ct) => RunReactiveTownProgression(scriptRuntime, scriptStorage, opts, ct)),
            ReactiveDelegatedCombatRoutine.Instance,
            new IPlugin[] { _deathRecovery, new AutoFlaskPlugin(_autoRules), _autoProgression, new SessionRecorderPlugin(), _flightRecorderPlugin },
            _inputArbiter,
            combatHub: _combatHub);
        _postmortemRepair = new AgentDebugRepairService(_flightRecorder, _scripts, _combatHub, incidentsDir);
        _api = new ApiServer(
            () => _state,
            _watched,
            _radarSettings,
            _pathing,
            _autoRules,
            _scripts,
            port: qaOptions?.Port ?? 7777,
            strategy: _strategy,
            buildRegistry: _combatHub.Builds,
            autoLogin: _autoLogin,
            qaOptions: qaOptions,
            combatProfiles: _combatProfiles,
            combatPlugins: _combatPlugins,
            combatHub: _combatHub,
            getInputStatus: GetInputExecutionStatus,
            updateInputOptions: UpdateInputExecutionOptions,
            getProgressionPluginStatus: GetAutoProgressionPluginStatus,
            setProgressionPluginEnabled: SetAutoProgressionPluginEnabled,
            postmortemRepair: _postmortemRepair,
            flightRecorder: _flightRecorder,
            getScriptSnapshot: () => _scriptSnapshot,
            executeUiOp: ExecuteHttpUiOp,
            resetTelemetry: includeTotals => _telemetry.ResetSession(includeTotals));
        try { _api.Start(); Console.WriteLine("API on http://localhost:7777 (/state, /entities)"); }
        catch (Exception ex) { Console.Error.WriteLine($"API server disabled: {ex.Message}"); }

        // Scan cheat AOB patterns asynchronously so the Web Dashboard is responsive in <0.2s.
        _ = Task.Run(() =>
        {
            try
            {
                Console.WriteLine("Scanning cheat patterns in background...");
                _cheats.ScanAndResolve();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Background cheat scan error: {ex.Message}");
            }
        });
    }

    public void Run()
    {
        var targetMs = 1000 / TargetHz;
        _gameHwnd = OverlayNative.FindWindowForProcess(_process.ProcessId);
        var nextAliveCheckAt = DateTime.UtcNow.AddSeconds(1);
        while (!_shutdown)
        {
            var now = DateTime.UtcNow;
            if (now >= nextAliveCheckAt)
            {
                nextAliveCheckAt = now.AddSeconds(1);
                if (!IsAttachedProcessAlive(_process.ProcessId))
                {
                    ScriptNameBeforeProcessExit = _scripts.GetRunningNonDryRunScriptFileName();
                    ProcessExited = true;
                    break;
                }
            }
            if (_gameHwnd == 0) _gameHwnd = OverlayNative.FindWindowForProcess(_process.ProcessId);
            if (_gameHwnd != 0) _window.TrackGameWindow(_gameHwnd);
            if (!_window.PumpMessages()) break;
            Tick();
            Thread.Sleep(targetMs);
        }
    }

    public void ScheduleAutoResumeScript(string scriptName)
    {
        if (string.IsNullOrWhiteSpace(scriptName)) return;
        _ = Task.Run(async () =>
        {
            var deadline = DateTime.UtcNow.AddSeconds(120);
            while (!_shutdown && DateTime.UtcNow < deadline)
            {
                if (_state.InGame)
                {
                    if (!_scripts.IsRunning)
                    {
                        Console.WriteLine($"[AUTO-LOGIN] Re-entered game — auto-resuming script [{scriptName}]...");
                        _scripts.RunFile(scriptName, dryRun: false);
                    }
                    return;
                }
                await Task.Delay(500).ConfigureAwait(false);
            }
        });
    }

    private static bool IsAttachedProcessAlive(int pid)
    {
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch
        {
            return false;
        }
    }

    private void Tick()
    {
        HandleCalibrationKeys();
        HandleCheatKeys();
        HandleSettingsToggle();
        HandleAltClick();
        HandleShiftInspect();

        var inGame = _live.TryResolve(out var inGameState, out var areaInstance, out var localPlayer);
        var player = NumVec2.Zero;
        var map = default(Poe2Live.MapUi);
        var areaLevel = 0;

        if (inGame)
        {
            if (areaInstance != _lastAreaInstance)
            {
                _terrain = null;
                _lastTerrainRaw = null;
                _lastTerrainRefreshAt = DateTime.MinValue;
                _terrainRefreshRequested = false;
                _lastAreaInstance = areaInstance;
            }
            _areaHash = _live.AreaHash(areaInstance);
            areaLevel = _live.AreaLevel(areaInstance);
            _areaCode = _live.AreaCode(areaInstance);

            player = _live.PlayerGrid(localPlayer) ?? NumVec2.Zero;
            _lastPlayerWorld = _live.PlayerWorld(localPlayer) ?? default;
            _exploration.Update(player.X, player.Y, new AreaIdentity(_areaCode, _areaHash), _terrain);
            map = _live.ReadMap(inGameState, areaInstance);
            _charName = _live.PlayerName(localPlayer);
            _charLevel = _live.PlayerLevel(localPlayer);
            _cameraMatrix = _live.CameraMatrix(inGameState);
            _hoveredEntityAddress = _live.ReadHoveredEntity(inGameState);

            var now = DateTime.UtcNow;
            if ((now - _moveSampleAt).TotalMilliseconds >= 150)
            {
                _playerMoving = (player - _moveSampleGrid).Length() > 0.25f;
                _moveSampleGrid = player;
                _moveSampleAt = now;
            }

            if ((now - _worldAt).TotalMilliseconds >= 1000.0 / WorldHz)
            {
                _worldAt = now;
                if (_terrain is null
                    || _terrainRefreshRequested
                    || (now - _lastTerrainRefreshAt).TotalMilliseconds >= 1500.0)
                {
                    _terrainRefreshRequested = false;
                    _lastTerrainRefreshAt = now;
                    var hadTerrain = _terrain is not null;
                    if (_live.TryRefreshTerrain(areaInstance, _terrain, ref _lastTerrainRaw, out var refreshed)
                        && refreshed is not null)
                    {
                        _terrain = refreshed;
                        if (hadTerrain)
                        {
                            _pathPoints = null;
                            _lastPathPlayerGrid = NumVec2.Zero;
                            Console.WriteLine($"[TERRAIN] 检测到内存地图动态变化 (rev={refreshed.Revision}, {refreshed.Width}x{refreshed.Height})，已热刷新导航网格");
                        }
                    }
                }
                _entities = _live.Entities(areaInstance);
                _landmarks = _live.Landmarks(areaInstance);
                _tilePaths = _live.TilePaths(areaInstance);
                _floorGraph.Observe(_areaHash, _areaCode, player, _terrain, _entities, _landmarks);
                _npcDialog = _live.ReadNpcDialog(inGameState);
                _resurrectDialog = _live.ReadResurrectDialog(inGameState, _lastVitals?.IsDead == true);
                _modalOverlay = _lastVitals?.IsDead == true ? Poe2Live.ModalOverlayInfo.Closed : _live.ReadModalOverlay(inGameState, _areaCode);
                _sanctumHud = (_areaCode.StartsWith("Sanctum", StringComparison.OrdinalIgnoreCase)
                    || _areaCode.Equals("G2_13", StringComparison.OrdinalIgnoreCase))
                    ? _live.ReadSanctumHud(inGameState)
                    : SanctumHudSnapshot.Empty;
                _progressionUi = _live.ReadProgressionUi(inGameState);
                SyncLiveSkillBarToCombatHub(_progressionUi.SkillBar, _progressionUi.SkillsPanel, Math.Max(1, _charLevel));
                _inventoryUi = _live.ReadInventoryUi(inGameState);
                _persistentInventory = _live.ReadPersistentInventory(areaInstance);
                _characterMemory = _live.ReadCharacterMemory(localPlayer);
                _worldMap = _live.ReadWorldMap(inGameState);
                _liveMinions = BuildLiveMinionSnapshot(_characterMemory, _entities, player, _charName);
                _groundLabels = _live.ReadGroundLabels(inGameState);
                _quests = _live.ReadQuests(inGameState, areaInstance);
                SyncSafetySettings();
                UpdatePath(player);
            }
            TickAutoFlask(localPlayer, player);
        }
        else
        {
            _npcDialog = Poe2Live.NpcDialogInfo.Closed;
            _resurrectDialog = Poe2Live.ResurrectDialogInfo.Closed;
            _modalOverlay = Poe2Live.ModalOverlayInfo.Closed;
            _sanctumHud = SanctumHudSnapshot.Empty;
            _hoveredEntityAddress = 0;
            _progressionUi = Poe2Live.ProgressionUiInfo.Empty;
            _inventoryUi = Poe2Live.InventoryUiInfo.Empty;
            _persistentInventory = PersistentInventorySnapshot.Empty;
            _characterMemory = CharacterMemorySnapshot.Empty;
            _worldMap = WorldMapSnapshot.Empty;
            _floorGraph.Reset();
            _liveMinions = null;
            _lastVitals = null;
            _groundLabels = Array.Empty<Poe2Live.GroundLabelInfo>();
            _quests = Array.Empty<Poe2Live.QuestEntry>();
        }

        var telemetrySnap = _telemetry.Observe(new TelemetrySample(
            UtcNow: DateTime.UtcNow,
            InGame: inGame,
            CharacterName: !string.IsNullOrEmpty(_characterMemory.Name) ? _characterMemory.Name : _charName,
            Level: _characterMemory.HasData && _characterMemory.Level > 0 ? _characterMemory.Level : _charLevel,
            Experience: _characterMemory.Experience,
            HasCharacterData: _characterMemory.HasData,
            HasVitals: inGame && _lastVitals.HasValue,
            IsDead: inGame && _lastVitals?.IsDead == true,
            AreaCode: _areaCode,
            AreaHash: _areaHash));

        var isFocused = _gameHwnd != 0 && GetForegroundWindow() == _gameHwnd;
        SendInputNative.TryGetClientScreenRect(_gameHwnd, out var wx, out var wy, out var ww, out var wh);
        var expRef = _exploration;
        _scriptSnapshot = new ScriptGameSnapshot(
            InGame: inGame,
            IsFocused: isFocused,
            AreaCode: _areaCode,
            AreaLevel: areaLevel,
            AreaHash: _areaHash,
            MapVisible: map.IsVisible,
            PlayerGrid: player,
            PlayerWorld: _lastPlayerWorld,
            PlayerName: _charName,
            PlayerLevel: _charLevel,
            Vitals: _lastVitals,
            Entities: _entities,
            Landmarks: _landmarks,
            Terrain: _terrain,
            ExploredCount: expRef.ExploredCount,
            IsCellExplored: (gx, gy) => expRef.IsExplored(gx, gy),
            CameraMatrix: _cameraMatrix != null ? (float[])_cameraMatrix.Clone() : null,
            WindowX: wx,
            WindowY: wy,
            WindowWidth: ww > 0 ? ww : _window.Width,
            WindowHeight: wh > 0 ? wh : _window.Height,
            NpcDialog: _npcDialog,
            Quests: _quests,
            ResurrectDialog: _resurrectDialog,
            ProgressionUi: _progressionUi,
            GroundLabels: _groundLabels,
            CapturedAtUtc: DateTime.UtcNow,
            Minions: _liveMinions,
            RecentUnknownVisuals: inGame ? _live.GetRecentUnknownVisuals(600) : Array.Empty<Poe2Live.UnknownVisualSample>(),
            ModalOverlay: _modalOverlay,
            HoveredEntityAddress: _hoveredEntityAddress,
            TilePaths: _tilePaths,
            InventoryUi: _inventoryUi,
            PersistentInventory: _persistentInventory,
            CharacterMemory: _characterMemory,
            WorldMap: _worldMap,
            FloorGraph: inGame ? _floorGraph.Snapshot : ZoneFloorGraphSnapshot.Empty,
            Telemetry: telemetrySnap,
            SanctumHud: _sanctumHud);

        if (!_strategy.IsRunning)
        {
            try { _flightRecorder.ObserveTick(_scriptSnapshot); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"[FLIGHT-RECORDER] Tick error: {ex.Message}");
            }
        }

        if (inGame && _lastAreaInstance != 0)
        {
            try { _bossSysIdProbe.MaybeStartForActiveBoss(_lastAreaInstance, _scriptSnapshot); }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[BOSS-SYSID] Trigger error: {ex.Message}");
            }
        }

        TickCombatSafety(inGame, isFocused);

        _state = new RadarState(inGame, _areaHash, areaLevel, map.IsVisible, map.Zoom, player, _entities, _landmarks,
            _hpPct, _manaPct, _autoRules.Enabled, _flaskNote, _areaCode, _charName, _charLevel,
            EsPct: _esPct, ExploredCount: expRef.ExploredCount, NpcDialog: _npcDialog, Quests: _quests,
            PersistentInventory: _persistentInventory, CharacterMemory: _characterMemory, WorldMap: _worldMap,
            FloorGraph: inGame ? _floorGraph.Snapshot : ZoneFloorGraphSnapshot.Empty,
            Telemetry: telemetrySnap,
            SanctumHud: _sanctumHud);

        var scriptRunning = _scripts.IsRunning;
        var activePathPoints = scriptRunning && _scriptPathPoints is { Count: >= 2 } ? _scriptPathPoints : _pathPoints;
        (int X, int Y)? activeLookahead = null;
        if (scriptRunning)
        {
            lock (_scriptLookaheadLock) activeLookahead = _scriptLookahead;
        }
        var scriptDetail = string.IsNullOrEmpty(_scriptPathLabel)
            ? _scripts.CurrentStep
            : $"{_scripts.CurrentStep} → {_scriptPathLabel}";
        var activePathBanner = scriptRunning
            ? (L10n.IsZh(_radarSettings)
                ? $"脚本 [{_scripts.CurrentScriptName}] {scriptDetail}"
                : $"Script [{_scripts.CurrentScriptName}] {scriptDetail}")
            : _manualPathPattern;

        var ctx = new RenderContext(
            InGame: inGame,
            Active: isFocused,
            WindowWidth: _window.Width,
            WindowHeight: _window.Height,
            PlayerGrid: player,
            Map: map,
            Entities: _entities,
            Landmarks: _landmarks,
            AreaHash: _areaHash,
            Terrain: _terrain,
            ScaleMul: _radarSettings.ScaleMul,
            OffsetX: _radarSettings.OffsetX,
            OffsetY: _radarSettings.OffsetY,
            HpPct: _hpPct,
            ManaPct: _manaPct,
            FlaskNote: _flaskNote,
            AreaCode: _areaCode,
            CharLevel: _charLevel,
            CameraMatrix: _cameraMatrix,
            CheatStatus: _cheats.GetStatus(),
            Radar: _radarSettings,
            OverlayVisible: _overlayVisible,
            Watched: _watched,
            PathPoints: activePathPoints,
            EntityScreenPositions: _entityScreenPos,
            LandmarkScreenPositions: _landmarkScreenPos,
            Exploration: _exploration,
            InspectedName: _inspectedEntity,
            InspectedMeta: _inspectedMeta,
            GameMinimap: _live.GameMinimap,
            PathTargetName: activePathBanner,
            PlayerWorldZ: _lastPlayerWorld.Z,
            PathLookahead: activeLookahead,
            Telemetry: telemetrySnap);
        _renderer.Render(ctx);
    }

    private void HandleSettingsToggle()
    {
        // F6 start/stop active script
        if (Down(0x75) && DateTime.UtcNow >= _nextToggleAt)
        {
            _nextToggleAt = DateTime.UtcNow.AddMilliseconds(400);
            if (_scripts.IsRunning)
            {
                _scripts.Stop();
                Console.WriteLine("\nScript: STOPPED (F6)");
            }
            else
            {
                var name = string.IsNullOrEmpty(_scripts.CurrentScriptName) || _scripts.CurrentScriptName == "<inline>"
                    ? _lastScriptName : _scripts.CurrentScriptName;
                _lastScriptName = name;
                _scripts.RunFile(name, dryRun: false);
            }
        }
        // F7 cycle pathing target, Escape = back to auto-nearest
        if (Down(0x1B) && DateTime.UtcNow >= _nextToggleAt && (_manualPathPattern != null || _manualPathGridTarget != null))
        {
            _nextToggleAt = DateTime.UtcNow.AddMilliseconds(300);
            _manualPathPattern = null;
            _manualPathGridTarget = null;
            _pathPoints = null;
            _lastPathTarget = "";
            _lastPathPlayerGrid = NumVec2.Zero;
            Console.WriteLine("\nPath: back to auto-nearest");
        }
        if (Down(0x76) && DateTime.UtcNow >= _nextToggleAt)
        {
            _nextToggleAt = DateTime.UtcNow.AddMilliseconds(300);
            var next = _pathing.CycleNext();
            if (next != null)
            {
                _manualPathPattern = next.Pattern;
                _manualPathGridTarget = null;
                _pathPoints = null;
                _lastPathTarget = "";
                _lastPathPlayerGrid = NumVec2.Zero;
                Console.WriteLine($"\nPath target: {next.Label} ({next.Pattern})");
            }
        }
        // F11 open web dashboard
        if (Down(0x7A) && DateTime.UtcNow >= _nextToggleAt)
        {
            _nextToggleAt = DateTime.UtcNow.AddMilliseconds(500);
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("http://localhost:7777") { UseShellExecute = true }); }
            catch { }
        }
        // F10 toggle overlay visibility
        if (Down(0x79) && DateTime.UtcNow >= _nextToggleAt)
        {
            _overlayVisible = !_overlayVisible;
            _nextToggleAt = DateTime.UtcNow.AddMilliseconds(300);
            Console.WriteLine($"\nOverlay: {(_overlayVisible ? "VISIBLE" : "HIDDEN")}");
        }
        if (Down(0x78) && DateTime.UtcNow >= _nextToggleAt) // F9
        {
            _nextToggleAt = DateTime.UtcNow.AddMilliseconds(300);
            if (_settingsForm == null || _settingsForm.IsDisposed)
            {
                _settingsForm = new SettingsForm(_cheats, _radarSettings);
                _settingsForm.Show();
            }
            else if (_settingsForm.Visible)
            {
                _settingsForm.Hide();
            }
            else
            {
                _settingsForm.SyncState();
                _settingsForm.Show();
            }
        }
    }

    private void TickAutoFlask(nint localPlayer, NumVec2 playerGrid)
    {
        if (_live.PlayerVitals(localPlayer) is not { } v) return;
        _lastVitals = v;
        _hpPct = v.HpPct;
        _manaPct = v.ManaPct;
        _esPct = v.EsPct;
        _hasEs = v.EsUnreserved > 0;

        if (!_autoRules.Enabled) { _flaskNote = "OFF (F8)"; return; }
        if (v.IsDead) { _flaskNote = "dead"; return; }
        if (_inputRouter.Capabilities.RequiresFocusFor(needsMouse: false) && GetForegroundWindow() != _gameHwnd) { _flaskNote = "paused"; return; }
        _flaskNote = "armed";

        var now = DateTime.UtcNow;
        if ((now - _lastAutoKeyAt).TotalMilliseconds < 40) return;

        var entities = _entities;
        int CountHostiles(float radius)
        {
            int count = 0;
            foreach (var e in entities)
            {
                if (e.Category != Poe2Live.EntityCategory.Monster || !e.IsAlive || e.IsFriendly || !e.IsTargetable) continue;
                if ((e.Grid - playerGrid).Length() <= radius) count++;
            }
            return count;
        }
        bool HasBoss(float radius)
        {
            foreach (var e in entities)
            {
                if (e.Category != Poe2Live.EntityCategory.Monster || !e.IsAlive || e.IsFriendly || !e.IsBoss) continue;
                if ((e.Grid - playerGrid).Length() <= radius) return true;
            }
            return false;
        }

        var ruleCtx = new AutoRuleContext(
            HpPct: _hpPct,
            ManaPct: _manaPct,
            EsPct: _esPct,
            HasEs: _hasEs,
            PlayerMoving: _playerMoving,
            CountHostileMonsters: CountHostiles,
            HasBossWithin: HasBoss,
            IsKeyHeld: SendInputNative.IsKeyDown);

        foreach (var rule in _autoRules.Rules)
        {
            if (!_autoRules.Evaluate(rule, in ruleCtx, now)) continue;
            var isLifeRule = rule.HpBelow.HasValue && !rule.ManaBelow.HasValue;
            var isManaRule = rule.ManaBelow.HasValue && !rule.HpBelow.HasValue;
            if (isLifeRule)
            {
                if (_persistentInventory is { HasData: true, FlaskItems.Count: > 0, HasUsableLifeFlask: false })
                    continue;
                if (_characterMemory is { HasData: true, IsLifeFlaskActive: true } && _hpPct > 35f)
                    continue;
            }
            else if (isManaRule)
            {
                if (_persistentInventory is { HasData: true, FlaskItems.Count: > 0, HasUsableManaFlask: false })
                    continue;
                if (_characterMemory is { HasData: true, IsManaFlaskActive: true } && _manaPct > 20f)
                    continue;
            }
            var ruleKey = (ushort)rule.Key;
            _ = Task.Run(() =>
            {
                try { _inputArbiter.TapWithPriority(ruleKey, 35, InputPriority.Survival); }
                catch (ObjectDisposedException) { }
            });
            _autoRules.MarkFired(rule, now);
            _lastAutoKeyAt = now;
            _flaskNote = rule.Name;
            Console.WriteLine($"\n[AutoRule] 触发: {rule.Name} (VK=0x{rule.Key:X2}, HP={_hpPct:F0}%, MP={_manaPct:F0}%)");
            break; // one rule per tick + global spacing
        }
    }

    private void TickCombatSafety(bool inGame, bool isFocused)
    {
        if (!inGame || !isFocused || !_scripts.IsRunning || _scripts.IsDryRun || _strategy.IsRunning)
            return;

        var now = DateTime.UtcNow;
        if ((now - _safetyTickAt).TotalMilliseconds < 50)
            return;
        _safetyTickAt = now;

        var snap = _scriptSnapshot;
        var area = new AreaIdentity(snap.AreaCode ?? "", snap.AreaHash);
        var events = _safetyWorld.Update(new WorldFrameInput(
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

        for (var i = 0; i < events.Count; i++)
        {
            if (events[i].Kind == WorldEventKind.ZoneChanged)
            {
                _deathRecovery.OnZoneChanged(area);
                _hazardDodge.OnZoneChanged(area);
                _flightRecorder.OnZoneChanged(area);
                _combatHub.ClearTransientSafetyState();
                break;
            }
        }

        try
        {
            if (_radarSettings.EnableAutoResurrect && (_lastVitals?.IsDead == true || _resurrectDialog.IsOpen))
            {
                _combatHub.ClearTransientSafetyState();
                _deathRecovery.OnTick(snap, _safetyWorld, _inputArbiter, CancellationToken.None);
            }
            else if (_radarSettings.EnableHazardDodge
                && !_strategy.IsRunning
                && _safetyWorld.IsStandingInHazard(3.5f, out var safetyHazard)
                && !_combatHub.WasHazardHandledRecently(snap.AreaHash, safetyHazard.EntityId, now))
            {
                // Per-(AreaHash, HazardId) dedup: only act when UnifiedCombatService has not already handled THIS hazard
                _hazardDodge.OnTick(snap, _safetyWorld, _inputArbiter, CancellationToken.None);
            }
        }
        catch (ObjectDisposedException) { }
    }

    private void HandleShiftInspect()
    {
        var shiftHeld = Down(0x10); // VK_SHIFT
        if (!shiftHeld && !Down(0x12)) // neither Shift nor Alt
            _window.SetInteractive(false);
        if (shiftHeld)
            _window.SetInteractive(true);

        if (!shiftHeld || !_window.HasClick) return;
        _window.ConsumeClick();

        if (_cameraMatrix == null || _cameraMatrix.Length < 16) return;

        var cx = _window.ClickX;
        var cy = _window.ClickY;
        var winW = _window.Width;
        var winH = _window.Height;
        var m = _cameraMatrix;

        string? bestMeta = null;
        string? bestName = null;
        var bestDist = 40f * 40f;

        foreach (var e in _entities)
        {
            var w = e.World;
            var proj = CameraProjection.WorldToScreen(w.X, w.Y, w.Z, m, 0, 0, winW, winH);
            if (!proj.OnScreen) continue;

            var dx = proj.ClientX - cx;
            var dy = proj.ClientY - cy;
            var d2 = dx * dx + dy * dy;
            if (d2 < bestDist)
            {
                bestDist = d2;
                bestMeta = e.Metadata;
                var parts = e.Metadata.Split('/');
                var zh = L10n.IsZh(_radarSettings);
                var rarText = L10n.RarityName(e.Rarity, zh);
                bestName = $"{L10n.CategoryName(e.Category, zh)} | {parts[^1].Split('@')[0]}" +
                    (string.IsNullOrEmpty(rarText) ? "" : $" | {rarText}") +
                    (e.HpMax > 0 ? $" | HP {e.HpCur}/{e.HpMax}" : "") +
                    (e.Poi ? " | POI" : "") +
                    (e.IsFriendly ? L10n.Pick(zh, " | 友方", " | Friendly") : "");
            }
        }

        if (bestMeta != null)
        {
            _inspectedEntity = bestName;
            _inspectedMeta = bestMeta;
            _inspectedAt = DateTime.UtcNow;
            Console.WriteLine($"\nInspect: {bestMeta}");
            Console.WriteLine($"  {bestName}");
        }
    }

    private void HandleAltClick()
    {
        var altHeld = Down(0x12); // VK_MENU (Alt)
        if (altHeld) _window.SetInteractive(true);

        if (!altHeld || !_window.HasClick) return;
        _window.ConsumeClick();

        var cx = _window.ClickX;
        var cy = _window.ClickY;
        var bestDist = 25f * 25f;

        // Check landmarks first (larger click target since they have text labels)
        string? bestLandmark = null;
        float bestLmGx = 0, bestLmGy = 0;
        foreach (var (sx, sy, gx, gy, name) in _landmarkScreenPos)
        {
            var dx = cx - sx;
            var dy = cy - sy;
            if (dx >= -15 && dx <= 300 && dy >= -25 && dy <= 25)
            {
                var d2 = dx * dx + dy * dy;
                if (d2 < bestDist) { bestDist = d2; bestLandmark = name; bestLmGx = gx; bestLmGy = gy; }
            }
        }

        if (bestLandmark != null)
        {
            _manualPathPattern = null;
            _manualPathGridTarget = ((int)bestLmGx, (int)bestLmGy);
            _pathPoints = null;
            _lastPathTarget = "";
            _lastPathPlayerGrid = NumVec2.Zero;
            Console.WriteLine($"\nAlt+click nav to landmark: {bestLandmark} grid=({(int)bestLmGx},{(int)bestLmGy})");
            return;
        }

        // Check entities
        string? bestMeta = null;
        bestDist = 35f * 35f;
        foreach (var (sx, sy, meta) in _entityScreenPos)
        {
            var dx = sx - cx;
            var dy = sy - cy;
            var d2 = dx * dx + dy * dy;
            if (d2 < bestDist) { bestDist = d2; bestMeta = meta; }
        }

        if (bestMeta != null)
        {
            var shortName = bestMeta.Split('/')[^1].Split('@')[0];
            _manualPathPattern = shortName;
            _manualPathGridTarget = null;
            _pathPoints = null;
            _lastPathTarget = "";
            _lastPathPlayerGrid = NumVec2.Zero;
            Console.WriteLine($"\nAlt+click nav: {shortName}");
        }
    }

    private void UpdatePath(NumVec2 playerGrid)
    {
        if (!_radarSettings.ShowPath || _terrain == null)
        {
            _pathPoints = null;
            return;
        }

        int destX, destY;
        string cacheKey;

        // Priority: 1) Alt+click grid target, 2) F7/Alt+click entity pattern, 3) auto-nearest
        if (_manualPathGridTarget is { } gridTarget)
        {
            destX = gridTarget.X;
            destY = gridTarget.Y;
            cacheKey = $"grid:{destX},{destY}";
        }
        else
        {
            string? targetPattern = _manualPathPattern;

            if (targetPattern == null)
            {
                if (_pathing.All.Count == 0) { _pathPoints = null; return; }
                var entityInfo = _entities
                    .Select(e => (e.Metadata, Distance: (e.Grid - playerGrid).Length(), e.IsAlive))
                    .ToList();
                targetPattern = _pathing.FindNearestPattern(entityInfo!);
            }

            if (targetPattern == null) { _pathPoints = null; return; }

            Poe2Live.EntityDot? closest = null;
            var closestDist = float.MaxValue;
            foreach (var e in _entities)
            {
                if (!e.IsAlive && e.HpMax > 0) continue;
                if (!e.Metadata.Contains(targetPattern, StringComparison.OrdinalIgnoreCase)) continue;
                var d = (e.Grid - playerGrid).Length();
                if (d < closestDist) { closestDist = d; closest = e; }
            }

            if (closest == null)
            {
                if (_manualPathPattern != null) return; // keep last path visible
                _pathPoints = null; return;
            }
            destX = (int)closest.Value.Grid.X;
            destY = (int)closest.Value.Grid.Y;
            cacheKey = $"entity:{targetPattern}:{destX},{destY}";
        }

        var playerMoved = (playerGrid - _lastPathPlayerGrid).Length() > 3f;
        var targetChanged = cacheKey != _lastPathTarget;
        if (!playerMoved && !targetChanged && _pathPoints != null) return;

        _lastPathPlayerGrid = playerGrid;
        _lastPathTarget = cacheKey;

        var t = _terrain;
        var px = (int)playerGrid.X;
        var py = (int)playerGrid.Y;

        if (destX < 0 || destX >= t.Width || destY < 0 || destY >= t.Height)
        {
            Console.WriteLine($"  Path dest out of bounds: ({destX},{destY}) grid=({t.Width}x{t.Height})");
            _pathPoints = null;
            return;
        }

        var result = AStarPathfinder.FindGlobalPath(t.Walkable, t.Width, t.Height, px, py, destX, destY);
        if (result is { Path: var pr })
        {
            _pathPoints = AStarPathfinder.SimplifyLos(t.Walkable, t.Width, t.Height, pr.Points, maxSegmentGrid: 20, clearanceRadius: 1);
            var nowUtc = DateTime.UtcNow;
            if (targetChanged || (nowUtc - _lastPathLogUtc).TotalSeconds >= 5.0)
            {
                _lastPathLogUtc = nowUtc;
                Console.WriteLine($"  Path found (reached={result.Value.ReachedGoal}): {pr.Points.Count} pts, {pr.GridDistance:F0} dist, {pr.NodesVisited} visited");
            }
        }
        else
        {
            Console.WriteLine($"  Path FAILED: ({px},{py}) -> ({destX},{destY})");
            _pathPoints = null;
        }
    }

    private void HandleCalibrationKeys()
    {
        if (Down(0x77) && DateTime.UtcNow >= _nextToggleAt)
        {
            _autoRules.Enabled = !_autoRules.Enabled;
            _nextToggleAt = DateTime.UtcNow.AddMilliseconds(300);
            Console.WriteLine($"\nAuto-rules: {(_autoRules.Enabled ? "ON" : "OFF")}");
        }
        if (DateTime.UtcNow < _nextKeyAt) return;
        var changed = false;
        _radarSettings.WithLock(s =>
        {
            if (Down(0x21)) { s.ScaleMul *= 1.03f; changed = true; }
            else if (Down(0x22)) { s.ScaleMul /= 1.03f; changed = true; }
            else if (Down(0x25)) { s.OffsetX -= 4; changed = true; }
            else if (Down(0x27)) { s.OffsetX += 4; changed = true; }
            else if (Down(0x26)) { s.OffsetY -= 4; changed = true; }
            else if (Down(0x28)) { s.OffsetY += 4; changed = true; }
            else if (Down(0x24)) { s.ScaleMul = 1f; s.OffsetX = 0; s.OffsetY = 0; changed = true; }
        });
        if (changed)
        {
            _nextKeyAt = DateTime.UtcNow.AddMilliseconds(40);
            Console.Write($"\rcalib: scaleMul={_radarSettings.ScaleMul:F3} off=({_radarSettings.OffsetX:F0},{_radarSettings.OffsetY:F0})        ");
        }
    }

    private void HandleCheatKeys()
    {
        if (DateTime.UtcNow < _nextCheatKeyAt) return;
        foreach (var (vk, name) in CheatKeys)
        {
            if (!Down(vk)) continue;
            _cheats.Toggle(name);
            _nextCheatKeyAt = DateTime.UtcNow.AddMilliseconds(300);
            break;
        }
    }

    private static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    private sealed class RadarScriptRuntime(RadarApp app) : IScriptRuntime, ILiveNativeScriptRuntime
    {
        public ScriptGameSnapshot GetSnapshot() => app._scriptSnapshot;
        public IScriptInput Input => app._inputArbiter;
        public bool AutoRulesEnabled
        {
            get => app._autoRules.Enabled;
            set => app._autoRules.Enabled = value;
        }
        public void SetScriptPathHighlight(List<(int X, int Y)>? path, string? label)
        {
            app._scriptPathPoints = path;
            app._scriptPathLabel = label;
            if (path is null)
            {
                lock (app._scriptLookaheadLock) app._scriptLookahead = null;
            }
        }
        public void SetScriptLookahead((int X, int Y)? lookahead)
        {
            lock (app._scriptLookaheadLock) app._scriptLookahead = lookahead;
        }
        public void RequestTerrainRefresh()
        {
            app._terrainRefreshRequested = true;
        }
        public void ClearClipboard() => SendInputNative.TryClearClipboard();
        public string? ReadClipboardText() => SendInputNative.TryGetClipboardText();
        public void SetClipboardText(string text) => SendInputNative.TrySetClipboardText(text);
    }

    private void RunReactiveTownProgression(
        IScriptRuntime scriptRuntime,
        ScriptStorage scriptStorage,
        POE2Radar.Core.Agent.AgentAutomationOptions opts,
        CancellationToken ct)
    {
        var hostApi = new ScriptHostApi(
            scriptRuntime,
            scriptStorage,
            msg => Console.WriteLine($"[REACTIVE][TOWN] {msg}"),
            _ => { },
            dryRun: false,
            ct: ct,
            combatHub: _combatHub,
            sharedArbiter: _inputArbiter);

        if (opts.AutoEquipUpgrades)
            hostApi.Mission.RunTownIdentifyAndEquipOnly(allowConsumeRewards: opts.AutoUseConsumableRewards);

        if (opts.AutoAllocatePassives || opts.AutoCutAndEquipGems)
        {
            hostApi.Mission.prepareCombat(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["allocatePassives"] = opts.AutoAllocatePassives,
                ["manageGems"] = opts.AutoCutAndEquipGems,
                ["allocateSpirit"] = opts.AutoCutAndEquipGems,
                ["bindSkillBar"] = opts.AutoCutAndEquipGems,
                ["syncCombat"] = opts.AutoCutAndEquipGems,
                ["requireSafe"] = true,
            });
        }
    }

    private string _lastHubSkillBarSig = "";
    private void SyncLiveSkillBarToCombatHub(Poe2Live.SkillBarUiInfo? skillBar, Poe2Live.SkillsPanelUiInfo? skillsPanel, int playerLevel)
    {
        var sig = POE2Radar.Core.BuildEngine.CombatPrepPlanner.ComputeSkillBarSignature(skillBar, skillsPanel);
        if (string.IsNullOrEmpty(sig) || string.Equals(sig, _lastHubSkillBarSig, StringComparison.Ordinal))
            return;

        var profileId = _combatHub.ActiveCharacterBuildProfileId;
        var profile = !string.IsNullOrWhiteSpace(profileId)
            ? _combatHub.Builds.GetProfile(profileId)
            : _combatHub.Builds.ListProfiles().FirstOrDefault();
        var rules = POE2Radar.Core.BuildEngine.CombatPrepPlanner.BuildLiveSyncedCombatRotation(profile, null, Math.Max(1, playerLevel), skillBar, skillsPanel);
        if (rules.Count == 0)
            return;

        _lastHubSkillBarSig = sig;
        if (_combatHub.SetLiveSkillBarRotation(rules, sig))
        {
            var summary = string.Join(", ", rules.Select(r => $"{r.Key}={r.Name}({r.Role})"));
            Console.WriteLine($"[COMBAT][SKILLBAR-SYNC] 检测到技能栏变更，已同步战斗循环: {summary}");
        }
    }

    internal static MinionSnapshotInfo? BuildLiveMinionSnapshot(
        CharacterMemorySnapshot cm,
        IReadOnlyList<Poe2Live.EntityDot> entities,
        NumVec2 playerGrid,
        string charName)
    {
        if (!cm.HasData)
            return null;

        var deployed = cm.DeployedObjects ?? Array.Empty<MemoryDeployedObjectSnapshot>();
        var ownerId = !string.IsNullOrWhiteSpace(cm.Name) ? cm.Name : charName;
        var persistentCount = 0;
        var temporaryCount = 0;
        var grouped = new Dictionary<(ushort SkillId, string Name, bool IsPersistent), int>();
        var hasReserveBuff = cm.HasActiveBuff("minion_reserve");

        for (int i = 0; i < deployed.Count; i++)
        {
            var dep = deployed[i];
            var name = dep.SkillName ?? "";
            var isTemp = name.Contains("Unearth", StringComparison.OrdinalIgnoreCase)
                || name.Contains("BoneConstruct", StringComparison.OrdinalIgnoreCase)
                || name.Contains("RagingSpirit", StringComparison.OrdinalIgnoreCase)
                || name.Contains("RaiseZombie", StringComparison.OrdinalIgnoreCase);
            var isPersistent = !isTemp && (
                name.Contains("SummonSkeletal", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Skeletal", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Spectre", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Companion", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Golem", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Hellhound", StringComparison.OrdinalIgnoreCase)
                || (string.IsNullOrEmpty(name) && hasReserveBuff));

            if (!isPersistent && !isTemp)
                continue;

            if (isPersistent) persistentCount++;
            else temporaryCount++;

            var key = (dep.SkillId, name, isPersistent);
            grouped[key] = grouped.TryGetValue(key, out var cnt) ? cnt + 1 : 1;
        }

        var units = new List<POE2Radar.Core.BuildEngine.MinionUnitStatus>(grouped.Count);
        foreach (var ((skillId, skillName, isPersistent), count) in grouped)
        {
            units.Add(new POE2Radar.Core.BuildEngine.MinionUnitStatus
            {
                SkillId = string.IsNullOrEmpty(skillName) ? $"0x{skillId:X4}" : skillName,
                Name = string.IsNullOrEmpty(skillName) ? $"Minion_0x{skillId:X4}" : skillName,
                OwnerCharacterId = ownerId,
                Origin = isPersistent
                    ? POE2Radar.Core.BuildEngine.MinionOriginKind.PersistentSpirit
                    : POE2Radar.Core.BuildEngine.MinionOriginKind.TemporaryTrigger,
                IsPersistent = isPersistent,
                State = POE2Radar.Core.BuildEngine.MinionAvailabilityState.Active,
                MaxCap = count,
                PlannedCount = count,
                AliveCount = count,
            });
        }

        var friendlyMonsters = new List<Poe2Live.EntityDot>();
        var hostileMonsters = new List<Poe2Live.EntityDot>();
        var corpsesNearby = 0;
        for (int i = 0; i < entities.Count; i++)
        {
            var e = entities[i];
            if (e.Category != Poe2Live.EntityCategory.Monster)
                continue;
            if (e.IsFriendly)
            {
                if (e.IsAlive) friendlyMonsters.Add(e);
            }
            else if (e.IsAlive)
            {
                hostileMonsters.Add(e);
            }
            else if ((e.Grid - playerGrid).LengthSquared() <= 32f * 32f)
            {
                corpsesNearby++;
            }
        }

        var activelyAttacking = false;
        for (int i = 0; i < friendlyMonsters.Count && !activelyAttacking; i++)
        {
            var fm = friendlyMonsters[i];
            if (fm.Action is { Phase: Poe2Live.ActorActionPhase.Startup or Poe2Live.ActorActionPhase.Active })
            {
                activelyAttacking = true;
                break;
            }
            for (int j = 0; j < hostileMonsters.Count; j++)
            {
                if ((fm.Grid - hostileMonsters[j].Grid).LengthSquared() <= 24f * 24f)
                {
                    activelyAttacking = true;
                    break;
                }
            }
        }

        return new MinionSnapshotInfo(
            OwnerCharacterId: ownerId,
            OwnerVerified: true,
            ObservationState: "Verified",
            ActivePersistentCount: persistentCount,
            ActiveTemporaryCount: temporaryCount,
            PlannedPersistentCap: persistentCount,
            DeadRespawningCount: 0,
            UnverifiedFriendlyCount: Math.Max(0, friendlyMonsters.Count - (persistentCount + temporaryCount)),
            TotalMinionDamageDealt: 0,
            MinionAttackTicks: 0,
            MinionsActivelyAttacking: activelyAttacking,
            CorpsesNearby: corpsesNearby,
            Units: units);
    }

    private UiOpResult ExecuteHttpUiOp(string opName, Dictionary<string, System.Text.Json.JsonElement> payload)
    {
        static string ReadStr(Dictionary<string, System.Text.Json.JsonElement> d, params string[] keys)
        {
            foreach (var k in keys)
            {
                if (d.TryGetValue(k, out var el) && el.ValueKind == System.Text.Json.JsonValueKind.String)
                    return el.GetString() ?? "";
            }
            return "";
        }

        static int ReadInt(Dictionary<string, System.Text.Json.JsonElement> d, int fallback, params string[] keys)
        {
            foreach (var k in keys)
            {
                if (d.TryGetValue(k, out var el) && el.ValueKind == System.Text.Json.JsonValueKind.Number && el.TryGetInt32(out var v))
                    return v;
            }
            return fallback;
        }

        static bool ReadBool(Dictionary<string, System.Text.Json.JsonElement> d, bool fallback, params string[] keys)
        {
            foreach (var k in keys)
            {
                if (d.TryGetValue(k, out var el) && el.ValueKind is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False)
                    return el.GetBoolean();
            }
            return fallback;
        }

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var ops = new MemoryVerifiedUiOps(
            _scriptRuntime,
            _inputArbiter,
            POE2Radar.Core.Time.SystemClock.Instance,
            cts.Token,
            log: msg => Console.WriteLine(msg),
            dryRun: false,
            isLiveNativeInput: true,
            ensureInputReady: (_, _, _) =>
            {
                if (_gameHwnd == 0) return false;
                if (GetForegroundWindow() != _gameHwnd)
                    SendInputNative.FocusWindow(_gameHwnd);
                return GetForegroundWindow() == _gameHwnd;
            },
            onSkillBarChanged: () => SyncLiveSkillBarToCombatHub(
                _scriptSnapshot.ProgressionUi?.SkillBar,
                _scriptSnapshot.ProgressionUi?.SkillsPanel,
                Math.Max(1, _charLevel)));

        return opName.ToLowerInvariant() switch
        {
            "equip-item" => !string.IsNullOrWhiteSpace(ReadStr(payload, "item", "itemQuery", "name"))
                ? ops.EquipItemByName(ReadStr(payload, "item", "itemQuery", "name"), ReadStr(payload, "slot", "targetSlot"), ReadBool(payload, false, "allowOffHandSlide"))
                : ops.EquipItemFromBag(ReadInt(payload, -1, "col"), ReadInt(payload, -1, "row"), ReadStr(payload, "slot", "targetSlot"), ReadBool(payload, false, "allowOffHandSlide")),
            "swap-skill" => ops.SwapSkillBarSlot(
                ReadStr(payload, "key", "keyName"),
                ReadStr(payload, "skill", "skillQuery", "name"),
                ReadBool(payload, true, "allowReplace")),
            "equip-gem" => !string.IsNullOrWhiteSpace(ReadStr(payload, "gem", "gemQuery", "name"))
                ? ops.EquipSkillGemByName(ReadStr(payload, "gem", "gemQuery", "name"), ReadInt(payload, -1, "replaceRowIndex"))
                : ops.EquipSkillGemFromBag(ReadInt(payload, -1, "col"), ReadInt(payload, -1, "row"), ReadInt(payload, -1, "replaceRowIndex")),
            "socket-support" => !string.IsNullOrWhiteSpace(ReadStr(payload, "support", "supportQuery", "name"))
                ? ops.SocketSupportGemByName(ReadStr(payload, "support", "supportQuery", "name"), ReadStr(payload, "targetSkill", "target", "row"))
                : ops.SocketSupportGemFromBag(ReadInt(payload, -1, "col"), ReadInt(payload, -1, "row"), ReadStr(payload, "targetSkill", "target", "row")),
            "engrave-gem" => ReadInt(payload, -1, "col") >= 0 && ReadInt(payload, -1, "row") >= 0
                ? ops.EngraveUncutGemFromBag(ReadInt(payload, -1, "col"), ReadInt(payload, -1, "row"), ReadStr(payload, "targetGem", "skill", "name"))
                : ops.EngraveGemByName(ReadStr(payload, "targetGem", "skill", "name"), ReadStr(payload, "uncutKind", "kind")),
            _ => new UiOpResult(false, "unknown_op", $"Unknown UI operation \"{opName}\"", 0),
        };
    }

    public void Dispose()
    {
        _telemetry.SaveNow();
        _bossSysIdProbe.Dispose();
        _api.Dispose();
        if (_ownsAutoLogin) _autoLogin.Dispose();
        else _autoLogin.DetachLiveProviders();
        _strategy.Dispose();
        _scripts.Dispose();
        _inputArbiter.Dispose();
        _inputRouter.Dispose();
        SendInputNative.ReleaseAll();
        _cheats.RestoreAll();
        _settingsForm?.Dispose();
        _renderer.Dispose();
        _window.Dispose();
    }
}
