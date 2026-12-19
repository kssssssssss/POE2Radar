using NumVec2 = System.Numerics.Vector2;
using GameVec3 = POE2Radar.Core.Game.Vector3;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Core.Geometry;
using POE2Radar.Core.Pathfinding;
using POE2Radar.Core.Time;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Scripting;

namespace POE2Radar.Overlay.Simulation;

public sealed record SimMetrics(
    int Ticks,
    long VirtualElapsedMs,
    int Clicks,
    int KeyTaps,
    int Attacks,
    int Kills,
    int WallCollisions,
    int DialogsOpened,
    int DialogOptionsSelected,
    int QuestsCompleted,
    IReadOnlyList<string> ZonesVisited,
    string FinalAreaCode,
    double FinalPlayerX,
    double FinalPlayerY);

public sealed class OfflineSimulatorRuntime : IScriptRuntime
{
    private const int FixedTickMs = 50;
    private const double MoveSpeedCellsPerSec = 100.0;
    private const double MovementStepSize = 0.5;
    private const float InteractPlayerRange = 22f;
    private const float InteractClickRadius = 14f;
    private const float AttackRange = 65f;
    private const int AttackDamage = 120;
    private const double DodgeRollDistance = 8.0;
    private const float MonsterAggroRange = 30f;
    private const float MonsterMeleeRange = 12f;
    private const float MonsterMoveSpeedCellsPerSec = 6f;

    // Camera spans ~110 grid cells horizontally and ~90 vertically from center so entities within combat/nav range stay on screen.
    private const float CameraHalfSpanXGrid = 110f;
    private const float CameraHalfSpanYGrid = 90f;

    private sealed class SimEntityState
    {
        public SimEntitySpec Spec { get; }
        public float X { get; set; }
        public float Y { get; set; }
        public int HpCur { get; set; }
        public bool IsTargetable { get; set; }
        public bool Opened { get; set; }
        public bool IconComplete { get; set; }
        public bool HasQuestMarker { get; set; }
        public int WakeupProgressMs { get; set; }

        public bool IsAlive => Spec.HpMax <= 0 || HpCur > 0;

        public SimEntityState(SimEntitySpec spec)
        {
            Spec = spec;
            X = spec.X;
            Y = spec.Y;
            HpCur = spec.HpMax;
            IsTargetable = spec.IsTargetable;
            Opened = spec.Opened;
            IconComplete = spec.IconComplete;
            HasQuestMarker = spec.HasQuestMarker;
        }
    }

    private sealed class SimZoneState
    {
        public SimZoneSpec Spec { get; }
        public Poe2Live.TerrainData Terrain { get; }
        public List<SimEntityState> Entities { get; }
        public Poe2Live.Landmark[] Landmarks { get; }

        public SimZoneState(SimZoneSpec spec)
        {
            Spec = spec;
            var walkableCopy = new byte[spec.Walkable.Length];
            Buffer.BlockCopy(spec.Walkable, 0, walkableCopy, 0, spec.Walkable.Length);
            Terrain = new Poe2Live.TerrainData(walkableCopy, spec.Width, spec.Height);
            Entities = spec.Entities.Select(e => new SimEntityState(e)).ToList();
            Landmarks = spec.Landmarks
                .Select(l => new Poe2Live.Landmark(l.Name, l.Path, new NumVec2(l.X, l.Y), l.TileCount))
                .ToArray();
        }
    }

    private sealed class SimQuestState
    {
        public string Id { get; }
        public string Title { get; }
        public string Detail { get; }
        public int State { get; set; }
        public bool Completed { get; set; }

        public SimQuestState(SimQuestSpec spec)
        {
            Id = spec.Id;
            Title = spec.Title;
            Detail = spec.Detail;
            State = spec.State;
            Completed = spec.Completed;
        }
    }

    private readonly SimScenario _scenario;
    private readonly Dictionary<string, SimZoneState> _zones;
    private readonly List<SimQuestState> _quests;
    private readonly ExplorationTracker _exploration = new();
    private readonly object _simLock = new();
    private readonly SimInput _input;
    private readonly List<string> _zonesVisited = new();

    private SimZoneState _currentZone;
    private float _playerX;
    private float _playerY;
    private int _playerHpCur;
    private readonly int _playerHpMax;
    private int _playerManaCur;
    private readonly int _playerManaMax;
    private SimDialogSpec? _openDialog;
    private SimEntityState? _openDialogNpc;

    private int _lastMouseX;
    private int _lastMouseY;
    private readonly HashSet<ushort> _heldKeys = new();
    private readonly HashSet<MouseButton> _heldButtons = new();

    private int _ticks;
    private long _virtualElapsedMs;
    private int _clicks;
    private int _keyTaps;
    private int _attacks;
    private int _kills;
    private int _wallCollisions;
    private int _dialogsOpened;
    private int _dialogOptionsSelected;
    private int _questsCompleted;
    private int _meleeDamageAccumMs;

    private List<(int X, int Y)>? _highlightPath;
    private string? _highlightLabel;

    public VirtualClock Clock { get; }
    IClock IScriptRuntime.Clock => Clock;
    public IScriptInput Input => _input;
    public bool AutoRulesEnabled { get; set; } = true;

    public string CurrentZoneCode
    {
        get
        {
            lock (_simLock) return _currentZone.Spec.AreaCode;
        }
    }

    public NumVec2 PlayerGrid
    {
        get
        {
            lock (_simLock) return new NumVec2(_playerX, _playerY);
        }
    }

    public IReadOnlyList<(int X, int Y)>? ScriptPathHighlight
    {
        get
        {
            lock (_simLock) return _highlightPath?.ToArray();
        }
    }

    public string? ScriptPathLabel
    {
        get
        {
            lock (_simLock) return _highlightLabel;
        }
    }

    public OfflineSimulatorRuntime(SimScenario scenario, DateTime? initialUtc = null)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        if (scenario.Zones == null || scenario.Zones.Count == 0)
            throw new ArgumentException("Scenario must define at least one zone.", nameof(scenario));

        _scenario = scenario;
        _zones = new Dictionary<string, SimZoneState>(StringComparer.OrdinalIgnoreCase);
        foreach (var zone in scenario.Zones)
        {
            if (zone.Width <= 0 || zone.Height <= 0)
                throw new ArgumentException($"Zone '{zone.AreaCode}' must have positive dimensions.", nameof(scenario));
            if (zone.Walkable.Length != zone.Width * zone.Height)
                throw new ArgumentException($"Zone '{zone.AreaCode}' walkable length {zone.Walkable.Length} does not match {zone.Width}x{zone.Height}.", nameof(scenario));
            _zones[zone.AreaCode] = new SimZoneState(zone);
        }

        if (!_zones.TryGetValue(scenario.StartZoneCode, out var startZone))
            throw new ArgumentException($"StartZoneCode '{scenario.StartZoneCode}' was not found in scenario zones.", nameof(scenario));

        _currentZone = startZone;
        _playerX = startZone.Spec.SpawnX;
        _playerY = startZone.Spec.SpawnY;
        _playerHpMax = Math.Max(1, scenario.PlayerHpMax);
        _playerHpCur = _playerHpMax;
        _playerManaMax = Math.Max(1, scenario.PlayerManaMax);
        _playerManaCur = _playerManaMax;
        _lastMouseX = scenario.WindowX + scenario.WindowWidth / 2;
        _lastMouseY = scenario.WindowY + scenario.WindowHeight / 2;

        _quests = (scenario.InitialQuests ?? Array.Empty<SimQuestSpec>())
            .Select(q => new SimQuestState(q))
            .ToList();

        _zonesVisited.Add(startZone.Spec.AreaCode);
        _exploration.Update(_playerX, _playerY, new AreaIdentity(startZone.Spec.AreaCode, startZone.Spec.AreaHash));

        Clock = new VirtualClock(initialUtc);
        Clock.OnSleep = AdvanceSimulationMs;
        _input = new SimInput(this);
    }

    public void StepTime(int ms)
    {
        if (ms <= 0) return;
        Clock.AdvanceMs(ms);
        AdvanceSimulationMs(ms);
    }

    public void SetScriptPathHighlight(List<(int X, int Y)>? path, string? label)
    {
        lock (_simLock)
        {
            _highlightPath = path != null ? new List<(int X, int Y)>(path) : null;
            _highlightLabel = label;
        }
    }

    public SimMetrics GetMetrics()
    {
        lock (_simLock)
        {
            return new SimMetrics(
                Ticks: _ticks,
                VirtualElapsedMs: _virtualElapsedMs,
                Clicks: _clicks,
                KeyTaps: _keyTaps,
                Attacks: _attacks,
                Kills: _kills,
                WallCollisions: _wallCollisions,
                DialogsOpened: _dialogsOpened,
                DialogOptionsSelected: _dialogOptionsSelected,
                QuestsCompleted: _questsCompleted,
                ZonesVisited: _zonesVisited.ToArray(),
                FinalAreaCode: _currentZone.Spec.AreaCode,
                FinalPlayerX: Math.Round(_playerX, 2),
                FinalPlayerY: Math.Round(_playerY, 2));
        }
    }

    public ScriptGameSnapshot GetSnapshot()
    {
        lock (_simLock)
        {
            var zone = _currentZone;
            var playerGrid = new NumVec2(_playerX, _playerY);
            var playerWorld = GridToWorld(_playerX, _playerY);
            var cam = BuildCameraMatrix(_playerX, _playerY);

            var entities = new Poe2Live.EntityDot[zone.Entities.Count];
            for (int i = 0; i < zone.Entities.Count; i++)
            {
                var e = zone.Entities[i];
                var s = e.Spec;
                entities[i] = new Poe2Live.EntityDot(
                    Id: s.Id,
                    Address: (nint)(0x100000L + s.Id * 0x100L),
                    Grid: new NumVec2(e.X, e.Y),
                    World: GridToWorld(e.X, e.Y),
                    Category: s.Category,
                    Metadata: s.Metadata,
                    HpCur: e.HpCur,
                    HpMax: s.HpMax,
                    Poi: s.Poi,
                    Reaction: s.IsFriendly ? (byte)1 : (byte)0,
                    Rarity: s.Rarity,
                    Opened: e.Opened,
                    IsBoss: s.IsBoss,
                    IsTargetable: e.IsTargetable,
                    IsLocked: s.Locked,
                    IsLarge: s.IsBoss,
                    Scale: 1f,
                    BaseSpeed: s.Category == Poe2Live.EntityCategory.Monster ? 100 : 0,
                    League: Poe2Live.LeagueMechanic.None,
                    IconComplete: e.IconComplete,
                    HasQuestMarker: e.HasQuestMarker);
            }

            Poe2Live.NpcDialogInfo dialogInfo;
            if (_openDialog == null)
            {
                dialogInfo = Poe2Live.NpcDialogInfo.Closed;
            }
            else
            {
                var opts = new Poe2Live.UiNode[_openDialog.Options.Count];
                for (int i = 0; i < _openDialog.Options.Count; i++)
                {
                    var o = _openDialog.Options[i];
                    opts[i] = new Poe2Live.UiNode(
                        Address: (nint)(0x200000L + i * 0x40L),
                        Text: o.Text,
                        X: o.X,
                        Y: o.Y,
                        Width: o.Width,
                        Height: o.Height,
                        Visible: true,
                        Depth: 1);
                }
                dialogInfo = new Poe2Live.NpcDialogInfo(
                    IsOpen: true,
                    Title: _openDialog.Title,
                    Options: opts,
                    CanvasWidth: _scenario.UiCanvasWidth,
                    CanvasHeight: _scenario.UiCanvasHeight);
            }

            var quests = new Poe2Live.QuestEntry[_quests.Count];
            for (int i = 0; i < _quests.Count; i++)
            {
                var q = _quests[i];
                quests[i] = new Poe2Live.QuestEntry(q.Id, q.Title, q.Detail, q.State, q.Completed);
            }

            return new ScriptGameSnapshot(
                InGame: true,
                IsFocused: true,
                AreaCode: zone.Spec.AreaCode,
                AreaLevel: zone.Spec.AreaLevel,
                AreaHash: zone.Spec.AreaHash,
                MapVisible: false,
                PlayerGrid: playerGrid,
                PlayerWorld: playerWorld,
                PlayerName: _scenario.PlayerName,
                PlayerLevel: _scenario.PlayerLevel,
                Vitals: new Poe2Live.Vitals(_playerHpCur, _playerHpMax, _playerManaCur, _playerManaMax, 0, 0),
                Entities: entities,
                Landmarks: zone.Landmarks,
                Terrain: zone.Terrain,
                ExploredCount: _exploration.ExploredCount,
                IsCellExplored: _exploration.IsExplored,
                CameraMatrix: cam,
                WindowX: _scenario.WindowX,
                WindowY: _scenario.WindowY,
                WindowWidth: _scenario.WindowWidth,
                WindowHeight: _scenario.WindowHeight,
                NpcDialog: dialogInfo,
                Quests: quests);
        }
    }

    private void AdvanceSimulationMs(int ms)
    {
        if (ms <= 0) return;

        lock (_simLock)
        {
            int remaining = ms;
            while (remaining > 0)
            {
                int dt = Math.Min(FixedTickMs, remaining);
                StepPhysicsLocked(dt);
                remaining -= dt;
            }
        }
    }

    private void StepPhysicsLocked(int dtMs)
    {
        _ticks++;
        _virtualElapsedMs += dtMs;

        var zone = _currentZone;
        bool inMeleeContact = false;
        float dtSec = dtMs / 1000f;

        for (int i = 0; i < zone.Entities.Count; i++)
        {
            var e = zone.Entities[i];
            if (!e.IsAlive) continue;

            float dx = _playerX - e.X;
            float dy = _playerY - e.Y;
            float dist = MathF.Sqrt(dx * dx + dy * dy);

            if (!e.IsTargetable && e.Spec.WakeupDistance > 0f && dist <= e.Spec.WakeupDistance)
            {
                e.WakeupProgressMs += dtMs;
                if (e.WakeupProgressMs >= e.Spec.WakeupDelayMs)
                    e.IsTargetable = true;
            }

            if (e.Spec.Category == Poe2Live.EntityCategory.Monster && !e.Spec.IsFriendly && e.IsTargetable)
            {
                if (dist <= MonsterMeleeRange)
                {
                    inMeleeContact = true;
                }
                else if (dist <= MonsterAggroRange && dist > 0.001f)
                {
                    float step = Math.Min(dist - MonsterMeleeRange, MonsterMoveSpeedCellsPerSec * dtSec);
                    if (step > 0f)
                    {
                        float nx = e.X + (dx / dist) * step;
                        float ny = e.Y + (dy / dist) * step;
                        if (IsWalkable(zone, nx, ny))
                        {
                            e.X = nx;
                            e.Y = ny;
                        }
                    }
                }
            }
        }

        if (inMeleeContact)
        {
            _meleeDamageAccumMs += dtMs;
            while (_meleeDamageAccumMs >= 500)
            {
                _meleeDamageAccumMs -= 500;
                int floorHp = Math.Max(1, _playerHpMax / 5);
                _playerHpCur = Math.Max(floorHp, _playerHpCur - 5);
            }
        }
        else
        {
            _meleeDamageAccumMs = 0;
            if (_playerHpCur < _playerHpMax)
                _playerHpCur = Math.Min(_playerHpMax, _playerHpCur + Math.Max(1, (int)(20f * dtSec)));
        }
    }

    private void HandleLeftClickLocked(int sx, int sy, int holdMs)
    {
        _lastMouseX = sx;
        _lastMouseY = sy;
        _clicks++;

        if (_openDialog != null)
        {
            TrySelectDialogOptionLocked(sx, sy);
            return;
        }

        var cam = BuildCameraMatrix(_playerX, _playerY);
        var unproj = CameraProjection.ScreenToGridApprox(
            sx, sy, _playerX, _playerY, 0.0,
            cam, _scenario.WindowX, _scenario.WindowY, _scenario.WindowWidth, _scenario.WindowHeight);
        if (unproj is not { } target)
            return;

        if (TryInteractEntityLocked(target.GridX, target.GridY))
            return;

        double holdSec = Math.Clamp(holdMs, 30, 1000) / 1000.0;
        MovePlayerAlongRayLocked(target.GridX, target.GridY, MoveSpeedCellsPerSec * holdSec);
    }

    private void HandleRightClickLocked(int sx, int sy)
    {
        _lastMouseX = sx;
        _lastMouseY = sy;
        _clicks++;
        PerformAttackLocked(sx, sy);
    }

    private void HandleKeyTapLocked(ushort vk)
    {
        _keyTaps++;

        if (vk == 0x1B) // Escape
        {
            _openDialog = null;
            _openDialogNpc = null;
            return;
        }

        if (vk == 0x20) // Space: dodge roll
        {
            PerformDodgeRollLocked();
            return;
        }

        if (IsAttackSkillKey(vk))
            PerformAttackLocked(_lastMouseX, _lastMouseY);
    }

    private void TrySelectDialogOptionLocked(int sx, int sy)
    {
        if (_openDialog == null) return;

        double scaleX = _scenario.UiCanvasWidth > 0f && _scenario.WindowWidth > 0
            ? _scenario.WindowWidth / (double)_scenario.UiCanvasWidth
            : 1.0;
        double scaleY = _scenario.UiCanvasHeight > 0f && _scenario.WindowHeight > 0
            ? _scenario.WindowHeight / (double)_scenario.UiCanvasHeight
            : 1.0;

        foreach (var opt in _openDialog.Options)
        {
            double left = _scenario.WindowX + opt.X * scaleX;
            double top = _scenario.WindowY + opt.Y * scaleY;
            double right = _scenario.WindowX + (opt.X + opt.Width) * scaleX;
            double bottom = _scenario.WindowY + (opt.Y + opt.Height) * scaleY;

            if (sx >= left && sx <= right && sy >= top && sy <= bottom)
            {
                _dialogOptionsSelected++;

                if (!string.IsNullOrEmpty(opt.AdvancesQuestId))
                    AdvanceQuestLocked(opt.AdvancesQuestId, opt.MarksQuestComplete);

                if (opt.MarksQuestComplete && _openDialogNpc != null)
                {
                    _openDialogNpc.HasQuestMarker = false;
                    _openDialogNpc.IconComplete = true;
                }

                if (opt.ClosesDialog)
                {
                    _openDialog = null;
                    _openDialogNpc = null;
                }
                return;
            }
        }
    }

    private bool TryInteractEntityLocked(double clickGx, double clickGy)
    {
        var zone = _currentZone;
        SimEntityState? bestNpc = null;
        double bestNpcClickDist = double.MaxValue;
        SimEntityState? bestPortal = null;
        double bestPortalClickDist = double.MaxValue;
        SimEntityState? bestChest = null;
        double bestChestClickDist = double.MaxValue;

        foreach (var e in zone.Entities)
        {
            if (!e.IsTargetable) continue;
            double playerDist = Distance(_playerX, _playerY, e.X, e.Y);
            if (playerDist > InteractPlayerRange) continue;
            double clickDist = Distance(clickGx, clickGy, e.X, e.Y);
            if (clickDist > InteractClickRadius) continue;

            if (e.Spec.Category == Poe2Live.EntityCategory.Npc && clickDist < bestNpcClickDist)
            {
                bestNpc = e;
                bestNpcClickDist = clickDist;
            }
            else if (e.Spec.Category == Poe2Live.EntityCategory.Transition
                && !string.IsNullOrEmpty(e.Spec.TargetZoneCode)
                && clickDist < bestPortalClickDist)
            {
                bestPortal = e;
                bestPortalClickDist = clickDist;
            }
            else if (e.Spec.Category == Poe2Live.EntityCategory.Chest
                && !e.Opened && !e.Spec.Locked
                && clickDist < bestChestClickDist)
            {
                bestChest = e;
                bestChestClickDist = clickDist;
            }
        }

        if (bestNpc != null)
        {
            if (bestNpc.Spec.Dialog != null)
            {
                _openDialog = bestNpc.Spec.Dialog;
                _openDialogNpc = bestNpc;
                _dialogsOpened++;
            }
            if (!string.IsNullOrEmpty(bestNpc.Spec.CompletesQuestId))
                CompleteQuestLocked(bestNpc.Spec.CompletesQuestId);
            return true;
        }

        if (bestPortal != null)
        {
            if (!string.IsNullOrEmpty(bestPortal.Spec.CompletesQuestId))
                CompleteQuestLocked(bestPortal.Spec.CompletesQuestId);
            SwitchZoneLocked(bestPortal.Spec.TargetZoneCode!);
            return true;
        }

        if (bestChest != null)
        {
            bestChest.Opened = true;
            bestChest.IconComplete = true;
            if (!string.IsNullOrEmpty(bestChest.Spec.CompletesQuestId))
                CompleteQuestLocked(bestChest.Spec.CompletesQuestId);
            return true;
        }

        return false;
    }

    private void SwitchZoneLocked(string targetZoneCode)
    {
        if (!_zones.TryGetValue(targetZoneCode, out var nextZone))
            return;

        _currentZone = nextZone;
        _playerX = nextZone.Spec.SpawnX;
        _playerY = nextZone.Spec.SpawnY;
        _openDialog = null;
        _openDialogNpc = null;
        _meleeDamageAccumMs = 0;

        if (_zonesVisited.Count == 0 || !string.Equals(_zonesVisited[^1], nextZone.Spec.AreaCode, StringComparison.OrdinalIgnoreCase))
            _zonesVisited.Add(nextZone.Spec.AreaCode);

        _exploration.Update(_playerX, _playerY, new AreaIdentity(nextZone.Spec.AreaCode, nextZone.Spec.AreaHash));
    }

    private void MovePlayerAlongRayLocked(double targetGx, double targetGy, double maxDistance)
    {
        double dx = targetGx - _playerX;
        double dy = targetGy - _playerY;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        if (dist < 0.05 || maxDistance <= 0.0) return;

        double travel = Math.Min(dist, maxDistance);
        double dirX = dx / dist;
        double dirY = dy / dist;
        var zone = _currentZone;

        bool hitWallThisRay = false;
        double moved = 0.0;
        while (moved < travel)
        {
            double step = Math.Min(MovementStepSize, travel - moved);
            float nx = (float)(_playerX + dirX * step);
            float ny = (float)(_playerY + dirY * step);

            if (IsWalkable(zone, nx, ny))
            {
                _playerX = nx;
                _playerY = ny;
                moved += step;
                continue;
            }

            if (!hitWallThisRay)
            {
                _wallCollisions++;
                hitWallThisRay = true;
            }

            // Allow tangent wall-sliding when grazing a corner diagonally,
            // while head-on hits stop cleanly before the wall cell.
            if (Math.Abs(dirX) >= 0.15 && IsWalkable(zone, nx, _playerY))
            {
                _playerX = nx;
                moved += step;
            }
            else if (Math.Abs(dirY) >= 0.15 && IsWalkable(zone, _playerX, ny))
            {
                _playerY = ny;
                moved += step;
            }
            else
            {
                break;
            }
        }

        if (moved > 0.0)
            _exploration.Update(_playerX, _playerY, new AreaIdentity(zone.Spec.AreaCode, zone.Spec.AreaHash));
    }

    private void PerformDodgeRollLocked()
    {
        var cam = BuildCameraMatrix(_playerX, _playerY);
        var unproj = CameraProjection.ScreenToGridApprox(
            _lastMouseX, _lastMouseY, _playerX, _playerY, 0.0,
            cam, _scenario.WindowX, _scenario.WindowY, _scenario.WindowWidth, _scenario.WindowHeight);

        if (unproj is { } pt && Distance(_playerX, _playerY, pt.GridX, pt.GridY) >= 1.0)
        {
            MovePlayerAlongRayLocked(pt.GridX, pt.GridY, DodgeRollDistance);
            return;
        }

        ReadOnlySpan<(double Dx, double Dy)> fallbackDirs = [(1, 0), (0, 1), (-1, 0), (0, -1)];
        foreach (var (dx, dy) in fallbackDirs)
        {
            float probeX = (float)(_playerX + dx * 2.0);
            float probeY = (float)(_playerY + dy * 2.0);
            if (IsWalkable(_currentZone, probeX, probeY))
            {
                MovePlayerAlongRayLocked(_playerX + dx * DodgeRollDistance, _playerY + dy * DodgeRollDistance, DodgeRollDistance);
                return;
            }
        }
    }

    private void PerformAttackLocked(int aimSx, int aimSy)
    {
        _attacks++;

        var cam = BuildCameraMatrix(_playerX, _playerY);
        var aim = CameraProjection.ScreenToGridApprox(
            aimSx, aimSy, _playerX, _playerY, 0.0,
            cam, _scenario.WindowX, _scenario.WindowY, _scenario.WindowWidth, _scenario.WindowHeight);
        double aimGx = aim?.GridX ?? _playerX;
        double aimGy = aim?.GridY ?? _playerY;

        SimEntityState? bestTarget = null;
        double bestAimDist = double.MaxValue;
        double bestPlayerDist = double.MaxValue;

        foreach (var e in _currentZone.Entities)
        {
            if (e.Spec.Category != Poe2Live.EntityCategory.Monster || e.Spec.IsFriendly || !e.IsAlive || !e.IsTargetable)
                continue;

            double playerDist = Distance(_playerX, _playerY, e.X, e.Y);
            if (playerDist > AttackRange)
                continue;

            double aimDist = Distance(aimGx, aimGy, e.X, e.Y);
            if (aimDist < bestAimDist - 0.01 || (Math.Abs(aimDist - bestAimDist) <= 0.01 && playerDist < bestPlayerDist))
            {
                bestTarget = e;
                bestAimDist = aimDist;
                bestPlayerDist = playerDist;
            }
        }

        if (bestTarget == null)
            return;

        bestTarget.HpCur = Math.Max(0, bestTarget.HpCur - AttackDamage);
        if (bestTarget.HpCur <= 0)
        {
            _kills++;
            bestTarget.IconComplete = true;
            if (!string.IsNullOrEmpty(bestTarget.Spec.CompletesQuestId))
                CompleteQuestLocked(bestTarget.Spec.CompletesQuestId);
        }
    }

    private void AdvanceQuestLocked(string questId, bool markComplete)
    {
        var q = _quests.FirstOrDefault(x => string.Equals(x.Id, questId, StringComparison.OrdinalIgnoreCase));
        if (q == null) return;

        q.State++;
        if (markComplete && !q.Completed)
        {
            q.Completed = true;
            _questsCompleted++;
        }
    }

    private void CompleteQuestLocked(string questId)
    {
        var q = _quests.FirstOrDefault(x => string.Equals(x.Id, questId, StringComparison.OrdinalIgnoreCase));
        if (q == null || q.Completed) return;

        q.State++;
        q.Completed = true;
        _questsCompleted++;
    }

    private static bool IsAttackSkillKey(ushort vk) => vk is
        0x51 or // Q
        0x57 or // W
        0x45 or // E
        0x52 or // R
        0x54 or // T
        0x31 or // 1
        0x32 or // 2
        0x33 or // 3
        0x34 or // 4
        0x35;   // 5

    private static bool IsWalkable(SimZoneState zone, float gx, float gy)
    {
        int ix = (int)MathF.Floor(gx);
        int iy = (int)MathF.Floor(gy);
        if (ix < 0 || ix >= zone.Spec.Width || iy < 0 || iy >= zone.Spec.Height)
            return false;
        return zone.Terrain.Walkable[iy * zone.Spec.Width + ix] != 0;
    }

    private static double Distance(double ax, double ay, double bx, double by)
    {
        double dx = ax - bx;
        double dy = ay - by;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static GameVec3 GridToWorld(float gx, float gy) => new()
    {
        X = gx * CameraProjection.GridToWorld,
        Y = gy * CameraProjection.GridToWorld,
        Z = 0f,
    };

    /// <summary>
    /// Deterministic isometric orthographic view-projection matrix centered on the player.
    /// Aligns with PoE2's 38.7-degree MapProjection orientation and gives an exact inverse
    /// in <see cref="CameraProjection.ScreenToGridApprox"/>.
    /// </summary>
    public static float[] BuildCameraMatrix(float playerGridX, float playerGridY)
    {
        float pWx = playerGridX * CameraProjection.GridToWorld;
        float pWy = playerGridY * CameraProjection.GridToWorld;

        float scaleX = 1f / (CameraHalfSpanXGrid * CameraProjection.GridToWorld);
        float scaleY = 1f / (CameraHalfSpanYGrid * CameraProjection.GridToWorld);
        float cos = MapProjection.CameraCos;
        float sin = MapProjection.CameraSin;

        float m0 = cos * scaleX;
        float m4 = -cos * scaleX;
        float m12 = -(pWx - pWy) * cos * scaleX;

        float m1 = sin * scaleY;
        float m5 = sin * scaleY;
        float m13 = -(pWx + pWy) * sin * scaleY;

        return
        [
            m0,  m1,  0f, 0f,
            m4,  m5,  0f, 0f,
            0f,  0f,  1f, 0f,
            m12, m13, 0f, 1f,
        ];
    }

    private sealed class SimInput(OfflineSimulatorRuntime owner) : IScriptInput
    {
        public void KeyDown(ushort vk)
        {
            lock (owner._simLock)
                owner._heldKeys.Add(vk);
        }

        public void KeyUp(ushort vk)
        {
            lock (owner._simLock)
                owner._heldKeys.Remove(vk);
        }

        public void Tap(ushort vk, int holdMs, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            lock (owner._simLock)
                owner.HandleKeyTapLocked(vk);

            if (holdMs > 0)
                owner.Clock.Sleep(holdMs, ct);
        }

        public void MouseMove(int screenX, int screenY)
        {
            lock (owner._simLock)
            {
                owner._lastMouseX = screenX;
                owner._lastMouseY = screenY;
            }
        }

        public void MouseDown(MouseButton button)
        {
            lock (owner._simLock)
            {
                if (!owner._heldButtons.Add(button))
                    return;

                if (button == MouseButton.Right)
                    owner.HandleRightClickLocked(owner._lastMouseX, owner._lastMouseY);
                else if (button == MouseButton.Left)
                    owner.HandleLeftClickLocked(owner._lastMouseX, owner._lastMouseY, holdMs: 120);
            }
        }

        public void MouseUp(MouseButton button)
        {
            lock (owner._simLock)
                owner._heldButtons.Remove(button);
        }

        public void MouseClick(int screenX, int screenY, MouseButton button, int holdMs, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            lock (owner._simLock)
            {
                if (button == MouseButton.Right)
                    owner.HandleRightClickLocked(screenX, screenY);
                else if (button == MouseButton.Left)
                    owner.HandleLeftClickLocked(screenX, screenY, holdMs);
                else
                {
                    owner._lastMouseX = screenX;
                    owner._lastMouseY = screenY;
                    owner._clicks++;
                }
            }

            if (holdMs > 0)
                owner.Clock.Sleep(holdMs, ct);
        }

        public void ReleaseAll()
        {
            lock (owner._simLock)
            {
                owner._heldKeys.Clear();
                owner._heldButtons.Clear();
            }
        }
    }
}
