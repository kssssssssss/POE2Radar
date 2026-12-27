using POE2Radar.Core.Agent;
using POE2Radar.Core.BuildEngine;
using POE2Radar.Core.Combat;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Core.Time;
using POE2Radar.Overlay.Combat;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Modules;
using POE2Radar.Overlay.Scripting;

namespace POE2Radar.Overlay.Runtime;

public sealed class ReactiveMissionMode : IBotMode
{
    private const ushort EscapeVk = 0x1B;
    private const ushort SpaceVk = 0x20;
    private const ushort Flask1Vk = 0x31;
    private const ushort InventoryVk = 0x49;
    private const ushort PortalVk = 0x54;
    private const ushort LeftControlVk = 0xA2;
    private const ushort KeyCVk = 0x43;
    private const float InteractClickRange = 18f;
    private const float CastSkillRange = 46f;

    private readonly IReadOnlyList<MissionStepSpec> _missionSteps;
    private readonly ReactiveAgentKernel _kernel;
    private readonly CombatConfigHub? _combatHub;
    private readonly IScriptRuntime? _runtime;
    private readonly Action<AgentAutomationOptions, CancellationToken>? _onRunTownProgression;
    private readonly HtnMissionPlanner _dialogPlanner = new();
    private readonly AgentBlackboard _blackboard = new();
    private readonly TargetVelocityTracker _velocityTracker = new();
    private readonly Dictionary<string, long> _skillLastCastMs = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _inspectedSellSlots = new(StringComparer.Ordinal);
    private readonly HashSet<string> _inspectedConsumableSlots = new(StringComparer.Ordinal);
    private readonly IClock _clock;
    private readonly DateTime _startedAtUtc;
    private uint _lastAreaHash;
    private long _lastRollMs = long.MinValue;
    private long _lastPortalClickMs = long.MinValue;
    private int _consumableOpenAttempts;

    public string Name { get; }
    public AgentBlackboard Blackboard => _blackboard;
    public AgentTickResult? LastTickResult { get; private set; }

    public ReactiveMissionMode(
        string name,
        IReadOnlyList<MissionStepSpec> missionSteps,
        ReactiveAgentKernel? kernel = null,
        IClock? clock = null,
        CombatConfigHub? combatHub = null,
        IScriptRuntime? runtime = null,
        Action<AgentAutomationOptions, CancellationToken>? onRunTownProgression = null)
    {
        Name = string.IsNullOrWhiteSpace(name) ? "ReactiveMissionMode" : name;
        _missionSteps = missionSteps;
        _kernel = kernel ?? new ReactiveAgentKernel();
        _clock = clock ?? SystemClock.Instance;
        _combatHub = combatHub;
        _runtime = runtime;
        _onRunTownProgression = onRunTownProgression;
        _startedAtUtc = _clock.UtcNow;
    }

    public void OnZoneChanged(AreaIdentity newArea)
    {
        _lastAreaHash = newArea.Hash;
        _velocityTracker.Clear();
        _inspectedSellSlots.Clear();
        _inspectedConsumableSlots.Clear();
        _consumableOpenAttempts = 0;
        _blackboard.OnZoneChanged();
    }

    public bool ExpectsDialog(ScriptGameSnapshot snap)
    {
        var area = snap.AreaCode ?? "";
        var fill = _blackboard.InventoryFullLatched
            ? 1.0f
            : (snap.InventoryUi is { TotalCells: > 0 } inv ? (float)inv.OccupiedCells / inv.TotalCells : 0f);
        var ws = new HtnWorldState(
            AreaCode: area,
            InTown: PerceptionProjection.IsTownArea(area),
            BagFillRatio: fill,
            CompletedMilestones: _blackboard.CompletedMilestones,
            HasBlockingModal: false,
            HasVisibleBoss: false,
            AllowTownFullBag: _kernel.Options.AutoTownOnFullBag);
        var plan = _dialogPlanner.BuildPlan(ws, _missionSteps);
        return plan.CurrentTask is { } task
            && (string.Equals(task.Operator, "TalkTo", StringComparison.OrdinalIgnoreCase)
                || string.Equals(task.Operator, "SellInTown", StringComparison.OrdinalIgnoreCase));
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

        var activeProfile = _combatHub?.ResolveActiveProfile(out _, out _);
        var lootFilter = _kernel.Options.AutoLootEnabled
            ? AgentLootFilter.Default
            : new AgentLootFilter(Enabled: false);
        if (activeProfile is not null)
        {
            var auto = activeProfile.Automation ?? new CombatAutomationPolicy();
            var prog = activeProfile.Progression ?? new AutoProgressionPolicy();
            _kernel.PreferredMinRange = activeProfile.Range.PreferredMinRange;
            _kernel.PreferredMaxRange = activeProfile.Range.PreferredMaxRange;
            _kernel.EngageRadius = MathF.Max(48f, activeProfile.Range.EngageRadius);
            _kernel.Options = new AgentAutomationOptions(
                AutoTownOnFullBag: auto.AutoTownOnFullBag,
                AutoSellInTown: auto.AutoSellInTown,
                AutoDisenchantInTown: auto.AutoDisenchantInTown,
                AutoOpenChests: auto.AutoOpenChests,
                AutoAllocatePassives: prog.AutoAllocatePassives,
                AutoEquipUpgrades: prog.AutoEquipUpgrades,
                AutoCutAndEquipGems: auto.AutoCutAndEquipGems,
                AutoUseConsumableRewards: auto.AutoUseConsumableRewards,
                AutoLootEnabled: auto.AutoLootEnabled);
            lootFilter = new AgentLootFilter(
                Enabled: auto.AutoLootEnabled,
                QuestItems: auto.LootQuestItems,
                Currency: auto.LootCurrency,
                Gems: auto.LootGems,
                Gold: auto.LootGold,
                Equipment: auto.LootEquipment,
                Flasks: auto.LootFlasks,
                Whitelist: auto.LootWhitelist,
                Blacklist: auto.LootBlacklist);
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
            modalOverlay: snap.ModalOverlay,
            groundLabels: snap.GroundLabels,
            windowX: snap.WindowX,
            windowY: snap.WindowY,
            windowWidth: snap.WindowWidth,
            windowHeight: snap.WindowHeight,
            lootFilter: lootFilter);

        var costmap = LayeredCostmap.Build(frame);
        var tickResult = _kernel.Step(frame, costmap, _blackboard, _missionSteps);
        LastTickResult = tickResult;

        var handled = DispatchIntent(tickResult.Intent, virtualMs, activeProfile, snap, world, arbiter, navigator, storage, ct);
        PersistCompletedMilestones(storage);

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
            var step = _missionSteps[i];
            if (step.InteractAll || string.IsNullOrWhiteSpace(step.Milestone) || _blackboard.CompletedMilestones.Contains(step.Milestone))
                continue;
            var val = storage.GetState($"mission:{step.Milestone}");
            if (val is bool b && b)
                _blackboard.CompletedMilestones.Add(step.Milestone);
        }
    }

    private void PersistCompletedMilestones(ScriptStorage storage)
    {
        for (int i = 0; i < _missionSteps.Count; i++)
        {
            var step = _missionSteps[i];
            if (string.IsNullOrWhiteSpace(step.Milestone) || step.InteractAll)
                continue;
            if (_blackboard.CompletedMilestones.Contains(step.Milestone) && storage.GetState($"mission:{step.Milestone}") is not true)
                storage.SetState($"mission:{step.Milestone}", true);
        }
    }

    private bool DispatchIntent(
        AgentIntent intent,
        long virtualMs,
        CombatStrategyProfile? profile,
        ScriptGameSnapshot snap,
        WorldModel world,
        InputArbiter arbiter,
        NavigatorService navigator,
        ScriptStorage storage,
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
            {
                if (_lastPortalClickMs != long.MinValue && (virtualMs - _lastPortalClickMs) < 1500)
                    return true;
                _lastPortalClickMs = virtualMs;
                if (snap.InventoryUi?.PortalHudButton is { } btn && snap.WindowWidth > 0 && snap.WindowHeight > 0)
                {
                    var (px, py) = Poe2Live.UiNodeToClientPixel(btn, snap.WindowWidth, snap.WindowHeight, snap.InventoryUi.CanvasHeight);
                    return arbiter.MouseClickWithPriority(snap.WindowX + px, snap.WindowY + py, MouseButton.Left, 50, InputPriority.Objective, ct);
                }
                return arbiter.TapWithPriority(PortalVk, 45, InputPriority.Objective, ct);
            }

            case AgentIntentKind.WaitForLootSettle:
                return true;

            case AgentIntentKind.SellBagItems:
                return ExecuteVendorSellTick(snap, arbiter, ct);

            case AgentIntentKind.DisenchantBagItems:
                return ExecuteVendorDisenchantTick(snap, arbiter, ct);

            case AgentIntentKind.UseConsumableReward:
                return ExecuteUseConsumableRewardTick(snap, arbiter, ct);

            case AgentIntentKind.RunTownProgression:
            {
                _blackboard.TownProgressionDoneAreaHash = snap.AreaHash;
                _onRunTownProgression?.Invoke(_kernel.Options, ct);
                var afterSnap = _runtime?.GetSnapshot() ?? snap;
                if (afterSnap.ProgressionUi is { UnspentPassivePoints: > 0 } or { HasUnspentPassiveIndicator: true })
                    _blackboard.TownPassiveCheckedAreaHash = snap.AreaHash;
                return true;
            }

            case AgentIntentKind.DodgeRoll:
            {
                var step = navigator.StepToward(snap, world, arbiter, intent.TargetGrid.X, intent.TargetGrid.Y, arriveDist: 2f, label: "dodge_roll", ct: ct);
                var rollCd = profile?.Evasion.DodgeRollCooldownMs ?? 550;
                var rolled = false;
                if (_lastRollMs == long.MinValue || (virtualMs - _lastRollMs) >= rollCd)
                {
                    rolled = arbiter.TapWithPriority(SpaceVk, 45, InputPriority.HazardDodge, ct);
                    if (rolled)
                        _lastRollMs = virtualMs;
                }
                return step.Status is NavStepStatus.Moving or NavStepStatus.Arrived || rolled;
            }

            case AgentIntentKind.MoveTo:
            {
                var step = navigator.StepToward(snap, world, arbiter, intent.TargetGrid.X, intent.TargetGrid.Y, arriveDist: 4f, targetEntityId: intent.TargetEntityId, label: intent.Label, ct: ct);
                return step.Status is NavStepStatus.Moving or NavStepStatus.Arrived;
            }

            case AgentIntentKind.CastPrimarySkill:
            {
                var target = FindEntityById(snap, intent.TargetEntityId);
                if (target is { } enemy)
                {
                    var dist = System.Numerics.Vector2.Distance(enemy.Grid, snap.PlayerGrid);
                    var maxRange = profile?.Range.PreferredMaxRange ?? CastSkillRange;
                    if (dist <= maxRange)
                    {
                        var (ex, ey, onScreen) = DefaultArpgCombatRoutine.ProjectEntity(snap, enemy);
                        if (onScreen)
                            return CastConfiguredSkill(ex, ey, dist, virtualMs, profile, snap, arbiter, ct);
                    }
                }
                var approach = navigator.StepToward(snap, world, arbiter, intent.TargetGrid.X, intent.TargetGrid.Y, arriveDist: 28f, targetEntityId: intent.TargetEntityId, label: intent.Label, ct: ct);
                return approach.Status is NavStepStatus.Moving or NavStepStatus.Arrived;
            }

            case AgentIntentKind.PickupLoot:
            {
                if (intent.HasScreenPoint)
                    return arbiter.MouseClickWithPriority(intent.ScreenX, intent.ScreenY, MouseButton.Left, 45, InputPriority.Objective, ct);

                var lootEntity = FindEntityById(snap, intent.TargetEntityId);
                if (lootEntity is { } drop)
                {
                    var dist = System.Numerics.Vector2.Distance(drop.Grid, snap.PlayerGrid);
                    if (dist <= InteractClickRange)
                    {
                        var (ex, ey, onScreen) = DefaultArpgCombatRoutine.ProjectEntity(snap, drop);
                        if (onScreen)
                            return arbiter.MouseClickWithPriority(ex, ey, MouseButton.Left, 45, InputPriority.Objective, ct);
                    }
                }
                var lootNav = navigator.StepToward(snap, world, arbiter, intent.TargetGrid.X, intent.TargetGrid.Y, arriveDist: 8f, targetEntityId: intent.TargetEntityId, label: $"loot:{intent.Label}", ct: ct);
                return lootNav.Status is NavStepStatus.Moving or NavStepStatus.Arrived;
            }

            case AgentIntentKind.InteractEntity:
            case AgentIntentKind.TalkNpc:
            case AgentIntentKind.EnterTransition:
            {
                var target = FindEntityById(snap, intent.TargetEntityId);
                if (target is { } entity)
                {
                    var dist = System.Numerics.Vector2.Distance(entity.Grid, snap.PlayerGrid);
                    if (dist <= InteractClickRange)
                    {
                        var (ex, ey, onScreen) = DefaultArpgCombatRoutine.ProjectEntity(snap, entity);
                        if (onScreen)
                            return arbiter.MouseClickWithPriority(ex, ey, MouseButton.Left, 45, InputPriority.Objective, ct);
                    }
                }
                var approach = navigator.StepToward(snap, world, arbiter, intent.TargetGrid.X, intent.TargetGrid.Y, arriveDist: InteractClickRange - 4f, targetEntityId: intent.TargetEntityId, label: intent.Label, ct: ct);
                return approach.Status is NavStepStatus.Moving or NavStepStatus.Arrived;
            }

            case AgentIntentKind.SelectDialogOption:
            {
                if (snap.NpcDialog is not { IsOpen: true } dlg)
                    return false;

                if (!string.IsNullOrWhiteSpace(intent.Label) && dlg.Options.Count > 0)
                {
                    var opt = FindDialogOption(dlg, intent.Label);
                    if (opt is { } matched)
                    {
                        var (sx, sy) = ComputeDialogOptionScreenCenter(snap, dlg, matched);
                        arbiter.MouseClickWithPriority(sx, sy, MouseButton.Left, 45, InputPriority.Dialog, ct);
                    }
                }

                var keepDialogWindow = string.Equals(intent.Reason, "open_vendor_window", StringComparison.Ordinal)
                    || string.Equals(intent.Reason, "open_disenchant_window", StringComparison.Ordinal);
                if (!string.IsNullOrWhiteSpace(intent.Reason) && !keepDialogWindow)
                {
                    _blackboard.CompletedMilestones.Add(intent.Reason);
                    storage.SetState($"mission:{intent.Reason}", true);
                    arbiter.TapWithPriority(EscapeVk, 35, InputPriority.Dialog, ct);
                }
                else if (string.IsNullOrWhiteSpace(intent.Reason))
                {
                    arbiter.TapWithPriority(EscapeVk, 35, InputPriority.Dialog, ct);
                }
                return true;
            }

            case AgentIntentKind.ExploreFrontier:
            {
                if (!string.IsNullOrWhiteSpace(intent.Label) && snap.Landmarks is { Count: > 0 })
                {
                    for (int i = 0; i < snap.Landmarks.Count; i++)
                    {
                        var lm = snap.Landmarks[i];
                        if (HtnMissionPlanner.PatternMatches(lm.Name, intent.Label)
                            || HtnMissionPlanner.PatternMatches(lm.Path, intent.Label))
                        {
                            var lmStep = navigator.StepToward(snap, world, arbiter, lm.Center.X, lm.Center.Y, arriveDist: 16f, label: lm.Name, ct: ct);
                            if (lmStep.Status is NavStepStatus.Moving or NavStepStatus.StuckRecovering)
                                return true;
                        }
                    }
                }
                var exp = navigator.ExploreFrontier(snap, world, arbiter, ct: ct);
                return exp.Status is NavStepStatus.Moving or NavStepStatus.StuckRecovering;
            }

            default:
                return false;
        }
    }

    private bool ExecuteVendorSellTick(ScriptGameSnapshot snap, InputArbiter arbiter, CancellationToken ct)
    {
        var inv = snap.InventoryUi;
        if (inv is null || !inv.IsVendorWindowOpen)
            return false;

        if (inv.HasItemScan && inv.OccupiedCells < 36 && inv.CanFitRect(2, 2))
        {
            _blackboard.InventoryFullLatched = false;
            _blackboard.ConsecutiveFullBagRejects = 0;
            _inspectedSellSlots.Clear();
            return arbiter.TapWithPriority(EscapeVk, 35, InputPriority.Dialog, ct);
        }

        Poe2Live.InventorySlotItem? candidate = null;
        for (int i = 0; i < inv.Items.Count; i++)
        {
            var it = inv.Items[i];
            if (it.CellArea < 2)
                continue;
            var slotKey = $"{it.Col},{it.Row},{it.CellsW}x{it.CellsH}";
            if (_inspectedSellSlots.Contains(slotKey))
                continue;
            candidate = it;
            _inspectedSellSlots.Add(slotKey);
            break;
        }

        if (candidate is not { } item)
        {
            _blackboard.InventoryFullLatched = false;
            _blackboard.ConsecutiveFullBagRejects = 0;
            _inspectedSellSlots.Clear();
            return arbiter.TapWithPriority(EscapeVk, 35, InputPriority.Dialog, ct);
        }

        var scale = snap.WindowHeight / Math.Max(1.0, inv.CanvasHeight > 100f ? inv.CanvasHeight : 1600.0);
        var sx = snap.WindowX + (int)Math.Round((item.AbsX + item.Width * 0.5) * scale);
        var sy = snap.WindowY + (int)Math.Round((item.AbsY + item.Height * 0.5) * scale);

        if (_runtime is null)
            return true;

        _runtime.ClearClipboard();
        arbiter.Execute(InputPriority.Dialog, b =>
        {
            b.MouseMove(sx, sy);
            _clock.Sleep(35, ct);
            b.KeyDown(LeftControlVk);
            try { b.Tap(KeyCVk, 30, ct); }
            finally { b.KeyUp(LeftControlVk); }
        }, ct, requiresMouse: true);

        _clock.Sleep(45, ct);
        var raw = _runtime.ReadClipboardText();
        if (string.IsNullOrWhiteSpace(raw))
            return true;

        var parsed = Poe2ItemTextParser.Parse(raw);
        if (parsed is not { IsSellableGear: true })
            return true;

        return arbiter.Execute(InputPriority.Dialog, b =>
        {
            b.KeyDown(LeftControlVk);
            try
            {
                _clock.Sleep(25, ct);
                b.MouseClick(sx, sy, MouseButton.Left, 35, ct);
            }
            finally
            {
                b.KeyUp(LeftControlVk);
            }
        }, ct, requiresMouse: true);
    }

    private bool ExecuteVendorDisenchantTick(ScriptGameSnapshot snap, InputArbiter arbiter, CancellationToken ct)
    {
        var inv = snap.InventoryUi;
        if (inv is null || !inv.IsVendorWindowOpen)
            return false;

        Poe2Live.InventorySlotItem? candidate = null;
        for (int i = 0; i < inv.Items.Count; i++)
        {
            var it = inv.Items[i];
            if (it.CellArea < 2)
                continue;
            var slotKey = $"{it.Col},{it.Row},{it.CellsW}x{it.CellsH}";
            if (_inspectedSellSlots.Contains(slotKey))
                continue;
            candidate = it;
            _inspectedSellSlots.Add(slotKey);
            break;
        }

        if (candidate is not { } item)
        {
            _blackboard.DisenchantDoneThisTrip = true;
            _inspectedSellSlots.Clear();
            return arbiter.TapWithPriority(EscapeVk, 35, InputPriority.Dialog, ct);
        }

        var scale = snap.WindowHeight / Math.Max(1.0, inv.CanvasHeight > 100f ? inv.CanvasHeight : 1600.0);
        var sx = snap.WindowX + (int)Math.Round((item.AbsX + item.Width * 0.5) * scale);
        var sy = snap.WindowY + (int)Math.Round((item.AbsY + item.Height * 0.5) * scale);

        if (_runtime is null)
            return true;

        _runtime.ClearClipboard();
        arbiter.Execute(InputPriority.Dialog, b =>
        {
            b.MouseMove(sx, sy);
            _clock.Sleep(35, ct);
            b.KeyDown(LeftControlVk);
            try { b.Tap(KeyCVk, 30, ct); }
            finally { b.KeyUp(LeftControlVk); }
        }, ct, requiresMouse: true);

        _clock.Sleep(45, ct);
        var raw = _runtime.ReadClipboardText();
        if (string.IsNullOrWhiteSpace(raw))
            return true;

        var parsed = Poe2ItemTextParser.Parse(raw);
        if (parsed is not { IsSellableGear: true } || parsed.Rarity is not ("Magic" or "Rare"))
            return true;

        return arbiter.Execute(InputPriority.Dialog, b =>
        {
            b.KeyDown(LeftControlVk);
            try
            {
                _clock.Sleep(25, ct);
                b.MouseClick(sx, sy, MouseButton.Left, 35, ct);
            }
            finally
            {
                b.KeyUp(LeftControlVk);
            }
        }, ct, requiresMouse: true);
    }

    private bool ExecuteUseConsumableRewardTick(ScriptGameSnapshot snap, InputArbiter arbiter, CancellationToken ct)
    {
        var inv = snap.InventoryUi;
        if (inv is null)
        {
            _blackboard.HasPendingConsumableCheck = false;
            _inspectedConsumableSlots.Clear();
            _consumableOpenAttempts = 0;
            return false;
        }

        if (!inv.IsInventoryOpen)
        {
            _consumableOpenAttempts++;
            if (_consumableOpenAttempts > 3)
            {
                _blackboard.HasPendingConsumableCheck = false;
                _inspectedConsumableSlots.Clear();
                _consumableOpenAttempts = 0;
                return false;
            }
            return arbiter.TapWithPriority(InventoryVk, 45, InputPriority.Dialog, ct);
        }

        _consumableOpenAttempts = 0;
        Poe2Live.InventorySlotItem? candidate = null;
        for (int i = 0; i < inv.Items.Count; i++)
        {
            var it = inv.Items[i];
            var slotKey = $"{it.Col},{it.Row},{it.CellsW}x{it.CellsH}";
            if (_inspectedConsumableSlots.Contains(slotKey))
                continue;
            candidate = it;
            _inspectedConsumableSlots.Add(slotKey);
            break;
        }

        if (candidate is not { } item)
        {
            _blackboard.HasPendingConsumableCheck = false;
            _inspectedConsumableSlots.Clear();
            return arbiter.TapWithPriority(EscapeVk, 35, InputPriority.Dialog, ct);
        }

        var scale = snap.WindowHeight / Math.Max(1.0, inv.CanvasHeight > 100f ? inv.CanvasHeight : 1600.0);
        var sx = snap.WindowX + (int)Math.Round((item.AbsX + item.Width * 0.5) * scale);
        var sy = snap.WindowY + (int)Math.Round((item.AbsY + item.Height * 0.5) * scale);

        if (_runtime is null)
            return true;

        _runtime.ClearClipboard();
        arbiter.Execute(InputPriority.Dialog, b =>
        {
            b.MouseMove(sx, sy);
            _clock.Sleep(35, ct);
            b.KeyDown(LeftControlVk);
            try { b.Tap(KeyCVk, 30, ct); }
            finally { b.KeyUp(LeftControlVk); }
        }, ct, requiresMouse: true);

        _clock.Sleep(45, ct);
        var raw = _runtime.ReadClipboardText();
        if (string.IsNullOrWhiteSpace(raw))
            return true;

        var parsed = Poe2ItemTextParser.Parse(raw);
        if (parsed is not { IsPermanentStatConsumable: true })
            return true;

        _blackboard.TownPassiveCheckedAreaHash = 0;
        return arbiter.MouseClickWithPriority(sx, sy, MouseButton.Right, 45, InputPriority.Dialog, ct);
    }

    private bool CastConfiguredSkill(
        int screenX,
        int screenY,
        float targetDist,
        long virtualMs,
        CombatStrategyProfile? profile,
        ScriptGameSnapshot snap,
        InputArbiter arbiter,
        CancellationToken ct)
    {
        var manaPct = snap.Vitals?.ManaPct ?? 100f;
        var chosenKey = "RMB";
        var chosenHoldMs = 85;
        var chosenCooldownMs = 0;

        if (profile?.Rotation is { Count: > 0 } rotation)
        {
            var bestPriority = int.MinValue;
            for (int i = 0; i < rotation.Count; i++)
            {
                var skill = rotation[i];
                if (!skill.Enabled || string.IsNullOrWhiteSpace(skill.Key))
                    continue;
                if (skill.MaxRange > 0f && targetDist > skill.MaxRange)
                    continue;
                if (manaPct < skill.MinManaPct)
                    continue;
                if (skill.CooldownMs > 0
                    && _skillLastCastMs.TryGetValue(skill.Key, out var lastMs)
                    && (virtualMs - lastMs) < skill.CooldownMs)
                {
                    continue;
                }
                if (skill.Priority > bestPriority)
                {
                    bestPriority = skill.Priority;
                    chosenKey = skill.Key;
                    chosenHoldMs = Math.Clamp(skill.HoldMs > 0 ? skill.HoldMs : 75, 35, 160);
                    chosenCooldownMs = skill.CooldownMs;
                }
            }
        }

        if (SendInputNative.TryParseKey(chosenKey, out var vk, out var mouseButton))
        {
            var sent = mouseButton.HasValue
                ? arbiter.MouseClickWithPriority(screenX, screenY, mouseButton.Value, chosenHoldMs, InputPriority.Combat, ct)
                : arbiter.Execute(InputPriority.Combat, b => { b.MouseMove(screenX, screenY); b.Tap(vk, chosenHoldMs, ct); }, ct, requiresMouse: true);
            if (sent && chosenCooldownMs > 0)
                _skillLastCastMs[chosenKey] = virtualMs;
            return sent;
        }

        return arbiter.MouseClickWithPriority(screenX, screenY, MouseButton.Right, 85, InputPriority.Combat, ct);
    }

    private static Poe2Live.EntityDot? FindEntityById(ScriptGameSnapshot snap, uint id)
    {
        if (id == 0)
            return null;
        for (int i = 0; i < snap.Entities.Count; i++)
        {
            if (snap.Entities[i].Id == id)
                return snap.Entities[i];
        }
        return null;
    }

    private static Poe2Live.UiNode? FindDialogOption(Poe2Live.NpcDialogInfo dlg, string pattern)
    {
        Poe2Live.UiNode? fallback = null;
        for (int i = 0; i < dlg.Options.Count; i++)
        {
            var opt = dlg.Options[i];
            if (!HtnMissionPlanner.PatternMatches(opt.Text, pattern))
                continue;
            if (opt.Visible)
                return opt;
            fallback ??= opt;
        }
        return fallback;
    }

    private static (int ScreenX, int ScreenY) ComputeDialogOptionScreenCenter(
        ScriptGameSnapshot snap,
        Poe2Live.NpcDialogInfo dlg,
        Poe2Live.UiNode opt)
    {
        var scaleX = dlg.CanvasWidth > 0f && snap.WindowWidth > 0 ? snap.WindowWidth / (double)dlg.CanvasWidth : 1.0;
        var scaleY = dlg.CanvasHeight > 0f && snap.WindowHeight > 0 ? snap.WindowHeight / (double)dlg.CanvasHeight : 1.0;
        var cx = (opt.X + opt.Width * 0.5) * scaleX;
        var cy = (opt.Y + opt.Height * 0.5) * scaleY;
        return (snap.WindowX + (int)Math.Round(cx), snap.WindowY + (int)Math.Round(cy));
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
