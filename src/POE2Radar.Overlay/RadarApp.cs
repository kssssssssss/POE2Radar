using System.Runtime.InteropServices;
using NumVec2 = System.Numerics.Vector2;
using POE2Radar.Core;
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
using POE2Radar.Overlay.Runtime;
using POE2Radar.Overlay.Scripting;
using POE2Radar.Overlay.Web;

#pragma warning disable CA1416

namespace POE2Radar.Overlay;

public sealed class RadarApp : IDisposable
{
    private const int TargetHz = 144;
    private const int WorldHz = 30;

    private readonly ProcessHandle _process;
    private readonly MemoryReader _reader;
    private readonly Poe2Live _live;
    private readonly CheatManager _cheats;
    private readonly OverlayWindow _window;
    private readonly OverlayRenderer _renderer;
    private readonly WatchedEntities _watched;
    private readonly PathingTargets _pathing;
    private readonly AutoRuleEngine _autoRules;
    private readonly InputArbiter _inputArbiter;
    private readonly ScriptEngine _scripts;
    private readonly DeathRecoveryPlugin _deathRecovery;
    private readonly HazardDodgePlugin _hazardDodge;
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

    private static readonly ScriptGameSnapshot EmptySnapshot = new(
        false, false, "", 0, 0, false, NumVec2.Zero, default, "", 0, null,
        Array.Empty<Poe2Live.EntityDot>(), Array.Empty<Poe2Live.Landmark>(),
        null, 0, static (_, _) => false, null, 0, 0, 0, 0);

    private DateTime _worldAt = DateTime.MinValue;
    private List<Poe2Live.EntityDot> _entities = new();
    private IReadOnlyList<Poe2Live.Landmark> _landmarks = Array.Empty<Poe2Live.Landmark>();
    private Poe2Live.TerrainData? _terrain;
    private Poe2Live.NpcDialogInfo _npcDialog = Poe2Live.NpcDialogInfo.Closed;
    private Poe2Live.ResurrectDialogInfo _resurrectDialog = Poe2Live.ResurrectDialogInfo.Closed;
    private IReadOnlyList<Poe2Live.QuestEntry> _quests = Array.Empty<Poe2Live.QuestEntry>();
    private uint _areaHash;
    private nint _lastAreaInstance;
    private volatile nint _gameHwnd;
    private volatile bool _shutdown;

    private DateTime _nextKeyAt = DateTime.MinValue;
    private List<(int X, int Y)>? _pathPoints;
    private NumVec2 _lastPathPlayerGrid;
    private string _lastPathTarget = "";
    private string? _manualPathPattern;
    private (int X, int Y)? _manualPathGridTarget;
    private readonly List<(float ScreenX, float ScreenY, string Metadata)> _entityScreenPos = new();
    private readonly ExplorationTracker _exploration = new();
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
    private string _lastScriptName = "01_campaign_auto.js";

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

    private void SyncSafetySettings()
    {
        _deathRecovery.Enabled = _radarSettings.EnableAutoResurrect;
        _deathRecovery.PreferCheckpoint = _radarSettings.ResurrectPreferCheckpoint;
        _hazardDodge.Enabled = _radarSettings.EnableHazardDodge;
        SendInputNative.UserYield.Enabled = _radarSettings.YieldOnUserMouse;
        SendInputNative.UserYield.YieldDurationMs = _radarSettings.UserMouseYieldMs;
        SendInputNative.UserYield.MoveThresholdPx = _radarSettings.UserMouseThresholdPx;
    }

    public RadarApp(ProcessHandle process, MemoryReader reader, nint gameStateSlot, AutoLoginService? sharedAutoLogin = null)
    {
        _process = process;
        _reader = reader;
        _live = new Poe2Live(reader, gameStateSlot);
        _cheats = new CheatManager(process, reader);
        Console.WriteLine("Hotkeys: F1-F5 cheats, F6 script start/stop, F7 pathing, F8 auto-rules, F9 settings, F10 overlay, F11 web dashboard");
        _window = OverlayWindow.Create();
        _renderer = new OverlayRenderer(_window);
        var configDir = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath) ?? ".", "config");
        _radarSettings = RadarSettings.Load(Path.Combine(configDir, "radar_settings.json"));
        _watched = new WatchedEntities(Path.Combine(configDir, "watched_entities.json"));
        _pathing = new PathingTargets(Path.Combine(configDir, "pathing_targets.json"));
        _autoRules = new AutoRuleEngine(Path.Combine(configDir, "auto_rules.json"));
        var scriptStorage = new ScriptStorage(Path.Combine(configDir, "scripts"));
        _inputArbiter = new InputArbiter(NativeScriptInput.Instance);
        var scriptRuntime = new RadarScriptRuntime(this);
        _scripts = new ScriptEngine(scriptRuntime, scriptStorage);
        _deathRecovery = new DeathRecoveryPlugin();
        _hazardDodge = new HazardDodgePlugin();
        SyncSafetySettings();
        _strategy = new StrategyRunner(
            scriptRuntime,
            scriptStorage,
            new CampaignProfileMode(CampaignProfile.CreateDefaultClearfell()),
            new DefaultArpgCombatRoutine(),
            new IPlugin[] { _deathRecovery, new AutoFlaskPlugin(_autoRules), _hazardDodge, new SessionRecorderPlugin() },
            _inputArbiter);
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
        _api = new ApiServer(() => _state, _watched, _radarSettings, _pathing, _autoRules, _scripts, strategy: _strategy, autoLogin: _autoLogin);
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
        while (!_shutdown)
        {
            if (_gameHwnd == 0) _gameHwnd = OverlayNative.FindWindowForProcess(_process.ProcessId);
            if (_gameHwnd != 0) _window.TrackGameWindow(_gameHwnd);
            if (!_window.PumpMessages()) break;
            Tick();
            Thread.Sleep(targetMs);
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
            if (areaInstance != _lastAreaInstance) { _terrain = null; _lastAreaInstance = areaInstance; }
            _areaHash = _live.AreaHash(areaInstance);
            areaLevel = _live.AreaLevel(areaInstance);
            _areaCode = _live.AreaCode(areaInstance);

            player = _live.PlayerGrid(localPlayer) ?? NumVec2.Zero;
            _lastPlayerWorld = _live.PlayerWorld(localPlayer) ?? default;
            _exploration.Update(player.X, player.Y, new AreaIdentity(_areaCode, _areaHash));
            map = _live.ReadMap(inGameState, areaInstance);
            _charName = _live.PlayerName(localPlayer);
            _charLevel = _live.PlayerLevel(localPlayer);
            _cameraMatrix = _live.CameraMatrix(inGameState);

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
                _terrain ??= _live.Terrain(areaInstance);
                _entities = _live.Entities(areaInstance);
                _landmarks = _live.Landmarks(areaInstance);
                _npcDialog = _live.ReadNpcDialog(inGameState);
                _resurrectDialog = _live.ReadResurrectDialog(inGameState, _lastVitals?.IsDead == true);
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
            _quests = Array.Empty<Poe2Live.QuestEntry>();
        }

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
            ResurrectDialog: _resurrectDialog);

        _state = new RadarState(inGame, _areaHash, areaLevel, map.IsVisible, map.Zoom, player, _entities, _landmarks,
            _hpPct, _manaPct, _autoRules.Enabled, _flaskNote, _areaCode, _charName, _charLevel,
            EsPct: _esPct, ExploredCount: expRef.ExploredCount, NpcDialog: _npcDialog, Quests: _quests);

        var scriptRunning = _scripts.IsRunning;
        var activePathPoints = scriptRunning && _scriptPathPoints is { Count: >= 2 } ? _scriptPathPoints : _pathPoints;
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
            PathTargetName: activePathBanner);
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
        if (GetForegroundWindow() != _gameHwnd) { _flaskNote = "paused"; return; }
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

        var result = AStarPathfinder.FindPath(t.Walkable, t.Width, t.Height, px, py, destX, destY);
        if (result != null)
        {
            _pathPoints = AStarPathfinder.Simplify(result.Value.Points);
            Console.WriteLine($"  Path found: {result.Value.Points.Count} pts, {result.Value.GridDistance:F0} dist, {result.Value.NodesVisited} visited");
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

    private sealed class RadarScriptRuntime(RadarApp app) : IScriptRuntime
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
        }
    }

    public void Dispose()
    {
        _api.Dispose();
        if (_ownsAutoLogin) _autoLogin.Dispose();
        _strategy.Dispose();
        _scripts.Dispose();
        _inputArbiter.Dispose();
        SendInputNative.ReleaseAll();
        _cheats.RestoreAll();
        _settingsForm?.Dispose();
        _renderer.Dispose();
        _window.Dispose();
    }
}
