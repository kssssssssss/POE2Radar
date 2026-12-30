using System.Diagnostics;
using Jint;
using Jint.Native;
using NumVec2 = System.Numerics.Vector2;
using POE2Radar.Core.Game;
using POE2Radar.Core.Time;
using POE2Radar.Overlay.Combat;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Native;
using POE2Radar.Overlay.Runtime;

namespace POE2Radar.Overlay.Scripting;

/// <summary>
/// Marker interface implemented by live OS-backed runtimes (such as RadarApp's runtime
/// which wraps <see cref="NativeScriptInput"/> in <see cref="InputArbiter"/>).
/// </summary>
internal interface ILiveNativeScriptRuntime { }

internal sealed class ScriptHostContext
{
    private static readonly string[] Poe2ProcessNames =
    [
        "PathOfExile",
        "PathOfExileSteam",
        "PathOfExileEGS",
        "PathOfExile_x64",
        "PathOfExile_x64Steam",
    ];

    private readonly Action<string> _log;
    private readonly Action<string> _setStep;
    private readonly Func<bool, (bool Ok, string? Error)>? _triggerAutoLogin;
    private readonly Func<bool>? _isAutoLoginRunning;

    public IScriptRuntime Runtime { get; }
    public IScriptInput EffectiveInput { get; }
    public InputArbiter Arbiter { get; }
    public CombatConfigHub CombatHub { get; }
    public UnifiedCombatService CombatService { get; }
    public CombatSessionState CombatSession { get; }
    public DryRunInputGuard? DryRunGuard { get; }
    public ScriptStorage Storage { get; }
    public UiOverlayKnowledgeBase UiKnowledge { get; }
    public IClock Clock { get; }
    public CancellationToken CancellationToken { get; }
    public bool DryRun { get; }
    public Engine? Engine { get; set; }
    public ScriptTestGuard? TestGuard { get; }
    public CancellationTokenSource? SessionCts { get; }
    public bool IsLiveNativeInput =>
        Runtime is ILiveNativeScriptRuntime
        || Runtime.Input is NativeScriptInput or ForegroundNativeInput or HybridScriptInput or SwappableScriptInput
        || InputArbiter.FindBackend<SwappableScriptInput>(Runtime.Input) is not null
        || InputArbiter.FindBackend<ForegroundNativeInput>(Runtime.Input) is not null
        || InputArbiter.FindBackend<NativeScriptInput>(Runtime.Input) is not null;
    public DateTime LastPauseEndedUtc { get; private set; } = DateTime.MinValue;
    public int GlobalModalDismissCount { get; private set; }
    private DateTime _lastRefocusAttemptUtc = DateTime.MinValue;
    private DateTime _lastUnfocusedWaitLogUtc = DateTime.MinValue;
    private DateTime _lastModalEscUtc = DateTime.MinValue;
    private DateTime _lastCursorParkUtc = DateTime.MinValue;
    private bool _inCursorParkRecovery;
    private const ushort EscapeVk = 0x1B;
    private const ushort InventoryKeyVk = 0x49;

    public bool HasAutoLogin => _triggerAutoLogin is not null;
    public bool IsAutoLoginRunning => _isAutoLoginRunning?.Invoke() ?? false;
    public (bool Ok, string? Error) TriggerAutoLogin(bool dryRun)
        => _triggerAutoLogin is not null ? _triggerAutoLogin(dryRun) : (false, "autologin_unavailable");

    public ScriptHostContext(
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
        Func<bool>? isAutoLoginRunning = null,
        UiOverlayKnowledgeBase? uiKnowledge = null)
    {
        Runtime = runtime;
        Storage = storage;
        UiKnowledge = uiKnowledge ?? UiOverlayKnowledgeBase.Shared;
        _log = log;
        _setStep = setStep;
        _triggerAutoLogin = triggerAutoLogin;
        _isAutoLoginRunning = isAutoLoginRunning;
        DryRun = dryRun;
        CancellationToken = ct;
        Clock = runtime.Clock;
        TestGuard = testGuard;
        SessionCts = sessionCts;
        DryRunGuard = dryRun
            ? (dryRunGuard ?? new DryRunInputGuard(log, () => Clock.UtcNow))
            : null;
        EffectiveInput = DryRunGuard ?? runtime.Input;
        Arbiter = (!dryRun && sharedArbiter is not null)
            ? sharedArbiter
            : new InputArbiter(EffectiveInput, Clock, maxActionsPerSecond: 120, defaultPriority: InputPriority.Combat, isUserYielding: null);
        CombatHub = combatHub ?? CombatConfigHub.CreateIsolated(Path.Combine(storage.ScriptsDirectory, "_combat_hub"));
        CombatService = new UnifiedCombatService(CombatHub, Clock);
        CombatSession = new CombatSessionState(sessionId, Clock);

        if (!dryRun && IsLiveNativeInput)
            SendInputNative.UserYield.Reset();
    }

    public bool AllowSideEffect(string capability, string detail)
        => TestGuard is null || TestGuard.CheckAllowed(capability, detail, _log, SessionCts);

    public ScriptGameSnapshot Snap() => Runtime.GetSnapshot();

    public void Log(object? msg) => _log(msg?.ToString() ?? "null");

    public void SetStep(string step) => _setStep(step ?? "");

    public bool IsRunning() => !CancellationToken.IsCancellationRequested;

    public void Sleep(int ms)
    {
        if (ms <= 0)
        {
            CancellationToken.ThrowIfCancellationRequested();
            return;
        }
        Clock.Sleep(ms, CancellationToken);
    }

    public bool WaitUntil(JsValue predicate, int timeoutMs = 15000, int pollMs = 100)
    {
        if (Engine == null || predicate.IsNull() || predicate.IsUndefined()) return false;
        pollMs = Math.Clamp(pollMs, 20, 1000);
        var deadline = Clock.UtcNow.AddMilliseconds(Math.Max(0, timeoutMs));
        while (Clock.UtcNow <= deadline)
        {
            CancellationToken.ThrowIfCancellationRequested();
            var res = Engine.Invoke(predicate);
            if (!res.IsNull() && !res.IsUndefined() && res.AsBoolean())
                return true;
            Sleep(pollMs);
        }
        return false;
    }

    public bool EnsureInputReady(string actionDesc, bool needsMouse = true, bool allowModalOverlay = false)
    {
        CancellationToken.ThrowIfCancellationRequested();
        if (DryRun)
            return true;

        // Skip Global Supervisory Modal Guard when the caller is itself Bucket 0 modal_dismiss/modal_watchdog
        // (across both focus-required and background/non-focus paths) to prevent double-Esc into PauseMenu!
        var callerIsModalDismiss = !string.IsNullOrEmpty(actionDesc)
            && (actionDesc.StartsWith("modal_dismiss", StringComparison.OrdinalIgnoreCase)
                || actionDesc.StartsWith("modal_watchdog", StringComparison.OrdinalIgnoreCase));

        var caps = EffectiveInput.Capabilities;
        var requiresFocus = caps.RequiresFocusFor(needsMouse)
            || ReferenceEquals(caps, InputCapabilities.Virtual);
        if (!requiresFocus)
        {
            if (!allowModalOverlay && !callerIsModalDismiss)
                DismissBlockingModalIfOpen(actionDesc);
            return true;
        }

        var s = Snap();
        if (!s.IsFocused)
        {
            var now = Clock.UtcNow;
            var canAutoRefocus = IsLiveNativeInput
                && IsAutoRefocusEnabled()
                && !SendInputNative.IsUserMouseYielding(now)
                && (now - _lastRefocusAttemptUtc).TotalMilliseconds >= 2000.0;

            if (canAutoRefocus)
            {
                _lastRefocusAttemptUtc = now;
                if (TryFocusGameWindow(skipIfMinimized: false))
                {
                    Log($"[FOCUS] 检测到窗口失焦/最小化，已自动恢复焦点至游戏窗口 ({actionDesc})");
                    Sleep(140);
                    s = Snap();
                    if (s.IsFocused)
                        LastPauseEndedUtc = Clock.UtcNow;
                }
            }

            if (!s.IsFocused)
            {
                // Never send foreground OS input to non-game windows; pause briefly until game regains focus.
                if ((Clock.UtcNow - _lastUnfocusedWaitLogUtc).TotalSeconds >= 20.0)
                {
                    _lastUnfocusedWaitLogUtc = Clock.UtcNow;
                    Log($"[WAIT] 游戏窗口未聚焦，暂停操作: {actionDesc}");
                }
                var waitUntil = Clock.UtcNow.AddSeconds(3);
                while (Clock.UtcNow < waitUntil)
                {
                    Sleep(150);
                    if (Snap().IsFocused) break;
                }
                LastPauseEndedUtc = Clock.UtcNow;
                if (!Snap().IsFocused) return false;
            }
            _lastUnfocusedWaitLogUtc = DateTime.MinValue;
        }

        // Auto-yield whenever the user manually moves the mouse, clicks, or holds Alt
        // ONLY when the active backend occupies the physical host mouse and this action needs mouse.
        if (IsLiveNativeInput
            && caps.OccupiesPhysicalMouse
            && needsMouse
            && SendInputNative.CheckUserMouseYield(Clock.UtcNow, out var newlyYielded, out var remainingMs))
        {
            if (newlyYielded)
                Log($"[YIELD] 检测到手动鼠标操作，暂停脚本输入 {remainingMs}ms（停止操作后自动恢复，按 F6 停止脚本）");
            while (SendInputNative.CheckUserMouseYield(Clock.UtcNow, out _, out _))
            {
                CancellationToken.ThrowIfCancellationRequested();
                Sleep(80);
            }
            LastPauseEndedUtc = Clock.UtcNow;
            if (!Snap().IsFocused) return false;
        }

        // Global Supervisory Modal Guard: dismiss accidental non-combat blocking panels
        // (Checkpoint travel, Waypoint, WorldMap, PauseMenu) before dispatching navigation/loot/combat input.
        if (!allowModalOverlay && !callerIsModalDismiss)
            DismissBlockingModalIfOpen(actionDesc);

        return true;
    }

    /// <summary>
    /// Global Supervisory Modal Guard: closes unexpected non-combat blocking modal panels
    /// (Checkpoint travel, Waypoint, World Map, Pause Menu), executes previously learned
    /// strategies for LearnedModal panels, and runs a safe non-destructive closed-loop trial
    /// ladder (Esc -> SendInputEsc -> safe close button -> auto-Ignore) to learn unfamiliar
    /// UnknownModal panels automatically.
    /// </summary>
    public bool DismissBlockingModalIfOpen(string caller)
    {
        if (DryRun) return false;
        var s = Snap();
        if (!s.InGame || (s.Vitals?.IsDead ?? false)) return false;
        if (s.ModalOverlay is not { IsOpen: true } modal) return false;

        // Never Esc PoE2's Trial of the Sekhemas Failure banner (UiRoot[92] "絲克瑪試煉失敗")!
        // Pressing Esc opens PauseMenu on top of UiRoot[92] instead of dismissing it; callers must
        // detect ui.modalKind() === "SanctumTrialFailed" and call mission.respawnAtCheckpoint().
        if (string.Equals(modal.Kind, "SanctumTrialFailed", StringComparison.OrdinalIgnoreCase))
            return false;

        // Never Esc PoE2's QuestReward panel (UiRoot[67] "請選擇一個獎勵") or SanctumRelicAltar
        // (UiRoot[54] "聖物祭壇") while an NPC dialog / interaction / mouse click is actively operating it.
        if ((string.Equals(modal.Kind, "QuestReward", StringComparison.OrdinalIgnoreCase)
                || string.Equals(modal.Kind, "SanctumRelicAltar", StringComparison.OrdinalIgnoreCase)
                || string.Equals(modal.Kind, "SanctumEnterPanel", StringComparison.OrdinalIgnoreCase)
                || string.Equals(modal.Kind, "AscendancySelectPanel", StringComparison.OrdinalIgnoreCase))
            && !string.IsNullOrEmpty(caller)
            && (caller.Contains("dialog", StringComparison.OrdinalIgnoreCase)
                || caller.Contains("interact", StringComparison.OrdinalIgnoreCase)
                || caller.Contains("moveMouse", StringComparison.OrdinalIgnoreCase)
                || caller.Contains("click", StringComparison.OrdinalIgnoreCase)))
            return false;

        var now = Clock.UtcNow;
        if ((now - _lastModalEscUtc).TotalMilliseconds < 450.0)
            return false;

        _lastModalEscUtc = now;

        // 1) Self-learned UI overlay: replay verified strategy directly, reinforce on success or re-learn on repeated failure.
        if (string.Equals(modal.Kind, "LearnedModal", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(modal.SignatureKey))
        {
            return TryExecuteLearnedModalStrategy(s, modal, caller);
        }

        // 2) Brand-new unfamiliar UI overlay: record and safely explore non-destructive dismissal strategies closed-loop.
        if (string.Equals(modal.Kind, "UnknownModal", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(modal.SignatureKey))
        {
            return TryLearnAndDismissUnknownModal(s, modal, caller);
        }

        var dRes = Arbiter.ExecuteDetailed(
            InputPriority.Survival,
            inp => inp.Tap(EscapeVk, 35, CancellationToken),
            CancellationToken,
            requiresMouse: false);
        if (!dRes.Accepted)
            return false;

        GlobalModalDismissCount++;
        Sleep(130);
        var after = Snap();
        var closed = after.ModalOverlay is not { IsOpen: true };
        var usedNativeFallback = false;

        // Full-screen PoE2 modals such as UiRoot[23] WorldScreen may ignore background PostMessage(VK_ESCAPE)
        // in HybridBackgroundKeys mode; fall back to a verified native SendInput Esc tap when still open.
        if (!closed && IsLiveNativeInput && Arbiter.Capabilities.Mode == InputExecutionMode.HybridBackgroundKeys)
        {
            if (!after.IsFocused
                && IsAutoRefocusEnabled()
                && !SendInputNative.IsUserMouseYielding(Clock.UtcNow)
                && TryFocusGameWindow(skipIfMinimized: true))
            {
                Sleep(80);
                after = Snap();
            }

            if (after.IsFocused && after.ModalOverlay is { IsOpen: true })
            {
                SendInputNative.Tap(EscapeVk, 40, CancellationToken);
                usedNativeFallback = true;
                Sleep(160);
                after = Snap();
                closed = after.ModalOverlay is not { IsOpen: true };
            }
        }

        var via = usedNativeFallback ? " [via=SendInput]" : "";
        Log($"[MODAL-GUARD] 自动关闭阻塞弹窗 {modal.Kind} ({modal.PanelName}) [caller={caller}]{via} -> closed={closed}");

        // PoE2's ConfirmDialog ("請問要摧毀它嗎？" / "Would you like to destroy") ONLY appears when an item is stuck
        // on the mouse cursor during a ground LMB click. Pressing Esc cancels destroy, leaving the item stuck on the
        // cursor; immediately park it safely into a free backpack rectangle so it is never lost or re-triggered.
        // Note: RespawnConfirmDialog is handled separately and never implies a stuck cursor item.
        if (closed && string.Equals(modal.Kind, "ConfirmDialog", StringComparison.OrdinalIgnoreCase))
        {
            TryParkStuckCursorItemInBag($"modal:{caller}", keepInventoryOpen: false, allowSwapPark: true);
        }

        return true;
    }

    private bool TryExecuteLearnedModalStrategy(ScriptGameSnapshot snap, Poe2Live.ModalOverlayInfo modal, string caller)
    {
        var sig = modal.SignatureKey;
        var closed = false;
        var btnText = modal.ActionButtonText ?? "";
        double rx = 0, ry = 0;

        switch (modal.LearnedAction)
        {
            case UiOverlayActionKind.Esc:
            {
                var r = Arbiter.ExecuteDetailed(InputPriority.Survival, inp => inp.Tap(EscapeVk, 35, CancellationToken), CancellationToken, requiresMouse: false);
                if (!r.Accepted) return false;
                GlobalModalDismissCount++;
                Sleep(140);
                closed = IsModalSignatureCleared(Snap().ModalOverlay, sig);
                break;
            }
            case UiOverlayActionKind.SendInputEsc:
            {
                if (IsLiveNativeInput)
                {
                    if (!snap.IsFocused && IsAutoRefocusEnabled() && !SendInputNative.IsUserMouseYielding(Clock.UtcNow))
                    {
                        TryFocusGameWindow(skipIfMinimized: true);
                        Sleep(80);
                    }
                    SendInputNative.Tap(EscapeVk, 40, CancellationToken);
                }
                else
                {
                    Arbiter.ExecuteDetailed(InputPriority.Survival, inp => inp.Tap(EscapeVk, 40, CancellationToken), CancellationToken, requiresMouse: false);
                }
                GlobalModalDismissCount++;
                Sleep(160);
                closed = IsModalSignatureCleared(Snap().ModalOverlay, sig);
                break;
            }
            case UiOverlayActionKind.ClickButton:
            {
                if (UiOverlayKnowledgeBase.IsDestructiveButtonText(btnText))
                    return false;
                if (modal.ActionButton is { IsValid: true } rect && TryClickModalCanvasRect(snap, rect, modal.CanvasHeight, out rx, out ry))
                {
                    GlobalModalDismissCount++;
                    Sleep(170);
                    closed = IsModalSignatureCleared(Snap().ModalOverlay, sig);
                }
                break;
            }
            default:
                return false;
        }

        var updated = UiKnowledge.RecordTrialResult(sig, modal.LearnedAction, closed, btnText, rx, ry, $"learned_replay:{caller}");
        Log($"[UI-LEARN] 复用已学策略关闭界面 {sig} (action={modal.LearnedAction}, btn='{btnText}') [caller={caller}] -> closed={closed}, next={updated}");
        return true;
    }

    private bool TryLearnAndDismissUnknownModal(ScriptGameSnapshot snap, Poe2Live.ModalOverlayInfo modal, string caller)
    {
        var sig = modal.SignatureKey;
        var btnSummary = modal.DetectedButtons is { Count: > 0 }
            ? string.Join(", ", modal.DetectedButtons.Take(4).Select(b => b.IsDestructive ? $"{b.Text}[禁]" : b.Text))
            : "无按钮";
        Log($"[UI-LEARN] 感知到陌生界面 sig={sig} (root[{modal.RootChildIndex}] {modal.PanelName}, buttons=[{btnSummary}]) [caller={caller}] -> 开始闭环安全试探");

        // Trial 1: Standard Esc
        var escRes = Arbiter.ExecuteDetailed(InputPriority.Survival, inp => inp.Tap(EscapeVk, 35, CancellationToken), CancellationToken, requiresMouse: false);
        if (!escRes.Accepted)
            return false;
        GlobalModalDismissCount++;
        Sleep(140);
        var after = Snap();
        if (IsModalSignatureCleared(after.ModalOverlay, sig))
        {
            UiKnowledge.RecordTrialResult(sig, UiOverlayActionKind.Esc, closedPanel: true, note: $"auto_learned:{caller}");
            Log($"[UI-LEARN] 已学会陌生界面处理策略: {sig} -> Esc (已持久化)");
            return true;
        }

        // Trial 2: Native SendInput Esc when Hybrid background Esc is ignored
        if (IsLiveNativeInput && Arbiter.Capabilities.Mode == InputExecutionMode.HybridBackgroundKeys)
        {
            if (!after.IsFocused && IsAutoRefocusEnabled() && !SendInputNative.IsUserMouseYielding(Clock.UtcNow) && TryFocusGameWindow(skipIfMinimized: true))
            {
                Sleep(80);
                after = Snap();
            }
            if (after.IsFocused)
            {
                SendInputNative.Tap(EscapeVk, 40, CancellationToken);
                Sleep(160);
                after = Snap();
                if (IsModalSignatureCleared(after.ModalOverlay, sig))
                {
                    UiKnowledge.RecordTrialResult(sig, UiOverlayActionKind.SendInputEsc, closedPanel: true, note: $"auto_learned:{caller}");
                    Log($"[UI-LEARN] 已学会陌生界面处理策略: {sig} -> SendInputEsc (已持久化)");
                    return true;
                }
            }
        }

        // Trial 3: Click safest non-destructive close/cancel/back/ok button discovered in UI memory
        var entry = UiKnowledge.GetEntry(sig);
        var safeBtn = UiOverlayKnowledgeBase.PickSafestDismissButton(
            after.ModalOverlay?.DetectedButtons ?? modal.DetectedButtons,
            entry?.SampleTexts);
        if (safeBtn is not null)
        {
            var rect = new Poe2Live.UiRect(safeBtn.AbsX, safeBtn.AbsY, safeBtn.Width, safeBtn.Height);
            if (TryClickModalCanvasRect(after, rect, after.ModalOverlay?.CanvasHeight ?? modal.CanvasHeight, out var rx, out var ry))
            {
                Sleep(180);
                after = Snap();
                if (IsModalSignatureCleared(after.ModalOverlay, sig))
                {
                    UiKnowledge.RecordTrialResult(sig, UiOverlayActionKind.ClickButton, closedPanel: true,
                        buttonText: safeBtn.Text, buttonRatioX: rx, buttonRatioY: ry, note: $"auto_learned:{caller}");
                    Log($"[UI-LEARN] 已学会陌生界面处理策略: {sig} -> ClickButton('{safeBtn.Text}', {rx:F3},{ry:F3}) (已持久化)");
                    return true;
                }
            }
        }

        // Trial 4: All safe strategies failed — record failure; after 2 failures auto-promote to Ignore (non-blocking HUD)
        var afterFail = UiKnowledge.RecordTrialResult(sig, UiOverlayActionKind.Ignore, closedPanel: false,
            note: $"safe_trials_exhausted:{caller}");
        Log($"[UI-LEARN] 陌生界面 {sig} 经安全试探未关闭，已记录样本 (currentPolicy={afterFail})");
        return true;
    }

    private bool TryClickModalCanvasRect(
        ScriptGameSnapshot snap,
        Poe2Live.UiRect rect,
        float canvasHeight,
        out double ratioX,
        out double ratioY)
    {
        ratioX = 0;
        ratioY = 0;
        if (!rect.IsValid) return false;
        var winW = Math.Max(800, snap.WindowWidth);
        var winH = Math.Max(600, snap.WindowHeight);
        var scale = winH / Math.Max(1.0, canvasHeight > 100f ? canvasHeight : 1600.0);
        var localX = Math.Clamp((int)Math.Round((rect.AbsX + rect.Width * 0.5) * scale), 12, winW - 12);
        var localY = Math.Clamp((int)Math.Round((rect.AbsY + rect.Height * 0.5) * scale), 12, winH - 12);
        var screenX = snap.WindowX + localX;
        var screenY = snap.WindowY + localY;
        ratioX = Math.Round(localX / (double)winW, 4);
        ratioY = Math.Round(localY / (double)winH, 4);

        var clickRes = Arbiter.ExecuteDetailed(
            InputPriority.Survival,
            inp =>
            {
                inp.MouseMove(screenX, screenY);
                Sleep(40);
                inp.MouseClick(screenX, screenY, MouseButton.Left, 45, CancellationToken);
            },
            CancellationToken,
            requiresMouse: true);
        return clickRes.Accepted;
    }

    private static bool IsModalSignatureCleared(Poe2Live.ModalOverlayInfo? after, string sig)
        => after is not { IsOpen: true }
           || !string.Equals(after.SignatureKey, sig, StringComparison.Ordinal);

    public MemoryVerifiedUiOps CreateUiOps(Action? onSkillBarChanged = null)
        => new(
            Runtime,
            Arbiter,
            Clock,
            CancellationToken,
            log: Log,
            dryRun: DryRun,
            isLiveNativeInput: IsLiveNativeInput,
            ensureInputReady: EnsureInputReady,
            onSkillBarChanged: onSkillBarChanged);

    /// <summary>
    /// Safely parks an item accidentally held on the mouse cursor back into the largest fitting free rectangle
    /// of the 12x5 backpack grid, verified closed-loop via OccupiedCells / Items.Count growth. Never destroys items.
    /// Set <paramref name="allowSwapPark"/> ONLY when an item is confirmed held on the cursor (e.g. ConfirmDialog
    /// or a swap into an occupied equipment slot) so Phase 2 never picks up a bag item when the cursor is empty.
    /// </summary>
    public bool TryParkStuckCursorItemInBag(string caller, bool keepInventoryOpen = false, bool allowSwapPark = false)
    {
        if (DryRun || _inCursorParkRecovery)
            return false;

        var preSnap = Snap();
        if (preSnap.PersistentInventory is { HasData: true } prePinv)
        {
            if (!prePinv.HasCursorItem)
                return false;
            _inCursorParkRecovery = true;
            try
            {
                return CreateUiOps().TryParkCursorToFreeCell(keepInventoryOpen: keepInventoryOpen);
            }
            finally
            {
                _inCursorParkRecovery = false;
            }
        }

        var now = Clock.UtcNow;
        if (caller.StartsWith("modal:", StringComparison.Ordinal)
            && (now - _lastCursorParkUtc).TotalMilliseconds < 1500.0)
            return false;

        _inCursorParkRecovery = true;
        _lastCursorParkUtc = now;
        var openedInv = false;
        try
        {
            var s = Snap();
            if (!s.InGame || (s.Vitals?.IsDead ?? false))
                return false;

            if (IsLiveNativeInput && !s.IsFocused && IsAutoRefocusEnabled() && !SendInputNative.IsUserMouseYielding(Clock.UtcNow))
            {
                if (TryFocusGameWindow(skipIfMinimized: true))
                {
                    Sleep(80);
                    s = Snap();
                }
            }
            if (IsLiveNativeInput && !s.IsFocused)
                return false;

            if (s.InventoryUi?.IsInventoryOpen != true)
            {
                var openRes = Arbiter.ExecuteDetailed(
                    InputPriority.Survival,
                    inp => inp.Tap(InventoryKeyVk, 45, CancellationToken),
                    CancellationToken,
                    requiresMouse: false);
                if (!openRes.Accepted)
                    return false;
                openedInv = true;
                var waitUntil = Clock.UtcNow.AddMilliseconds(900);
                while (Clock.UtcNow < waitUntil && Snap().InventoryUi?.IsInventoryOpen != true)
                    Sleep(80);
                // Allow one extra slow UI poll tick so all InventoryUi.Items widgets finish populating before reading beforeOcc
                Sleep(240);
                s = Snap();
            }

            var inv = s.InventoryUi;
            if (inv is not { IsInventoryOpen: true } || inv.GridWidth < 24f || inv.GridHeight < 10f
                || s.WindowWidth <= 0 || s.WindowHeight <= 0)
                return false;

            // Move mouse completely OFF the 12x5 bag grid BEFORE reading beforeOcc and AFTER every click:
            // PoE2 renders a temporary placement-preview child inside bagGridEl whenever a cursor-held item
            // hovers over the grid, which otherwise tricks ReadInventoryUi into false occ growth (e.g. 48->54).
            var neutralX = s.WindowX + 40;
            var neutralY = s.WindowY + 40;
            EffectiveInput.MouseMove(neutralX, neutralY);
            Sleep(180);

            s = Snap();
            inv = s.InventoryUi;
            if (inv is not { IsInventoryOpen: true } || inv.GridWidth < 24f || inv.GridHeight < 10f)
                return false;

            var beforeOcc = inv.OccupiedCells;
            var beforeCount = inv.Items.Count;
            var hadLiveCursorItem = inv.HasCursorItem;
            // Live-verified via UiRoot[135]: when we have a live memory cursor read and it confirms the cursor
            // is already empty (and not called from a ConfirmDialog modal), skip unnecessary bag clicks immediately.
            if (IsLiveNativeInput && !hadLiveCursorItem && !allowSwapPark && !caller.StartsWith("modal:", StringComparison.Ordinal))
                return false;

            var scale = s.WindowHeight / Math.Max(1.0, inv.CanvasHeight > 100f ? inv.CanvasHeight : 1600.0);
            var winW = Math.Max(800, s.WindowWidth);
            var winH = Math.Max(600, s.WindowHeight);

            bool TryDirectEmptyDrop(ref int curBeforeOcc, ref int curBeforeCount, string phaseTag)
            {
                var sizeList = new List<(int W, int H)>(8);
                if (inv.HasCursorItem && inv.CursorItemCellsW is >= 1 and <= 4 && inv.CursorItemCellsH is >= 1 and <= 4)
                    sizeList.Add((inv.CursorItemCellsW, inv.CursorItemCellsH));
                foreach (var sz in new (int W, int H)[] { (2, 4), (2, 3), (2, 2), (1, 4), (1, 3), (1, 2), (1, 1) })
                    if (!sizeList.Contains(sz)) sizeList.Add(sz);
                var triedPixels = new HashSet<(int Sx, int Sy)>();
                foreach (var (w, h) in sizeList)
                {
                    CancellationToken.ThrowIfCancellationRequested();
                    var curSnap = Snap();
                    var curInv = curSnap.InventoryUi;
                    if (curInv is not { IsInventoryOpen: true })
                        break;

                    var slot = curInv.TryFindEmptySlotCenter(w, h);
                    if (slot is null)
                        continue;

                    var sx = curSnap.WindowX + Math.Clamp((int)Math.Round(slot.Value.CenterAbsX * scale), 12, winW - 12);
                    var sy = curSnap.WindowY + Math.Clamp((int)Math.Round(slot.Value.CenterAbsY * scale), 12, winH - 12);
                    if (!triedPixels.Add((sx, sy)))
                        continue;

                    EffectiveInput.MouseMove(sx, sy);
                    Sleep(35);
                    EffectiveInput.MouseClick(sx, sy, MouseButton.Left, 45, CancellationToken);
                    Sleep(60);
                    EffectiveInput.MouseMove(neutralX, neutralY);
                    Sleep(190);

                    var afterInv = Snap().InventoryUi;
                    var cursorCleared = hadLiveCursorItem && afterInv is { HasCursorItem: false };
                    var occGrew = afterInv is { IsInventoryOpen: true }
                        && (afterInv.OccupiedCells > curBeforeOcc || afterInv.Items.Count > curBeforeCount);
                    if (afterInv is { IsInventoryOpen: true } && (cursorCleared || (occGrew && !afterInv.HasCursorItem)))
                    {
                        Log($"[CURSOR-GUARD] 检测到鼠标吸附道具，已安全放回背包空格 ({slot.Value.Col},{slot.Value.Row}) [size={w}x{h}, occ={curBeforeOcc}->{afterInv.OccupiedCells}, {phaseTag}caller={caller}]");
                        curBeforeOcc = afterInv.OccupiedCells;
                        curBeforeCount = afterInv.Items.Count;
                        return true;
                    }
                }
                return false;
            }

            if (TryDirectEmptyDrop(ref beforeOcc, ref beforeCount, ""))
                return true;

            // Phase 2 (Fragmented Bag Swap-Park): ONLY run when an item is confirmed held on the cursor
            // (UiRoot[135] HasCursorItem OR ConfirmDialog OR swap into an occupied slot).
            var curInv2 = Snap().InventoryUi;
            if ((allowSwapPark || curInv2?.HasCursorItem == true) && curInv2 is { IsInventoryOpen: true, FreeCells: >= 4 })
            {
                (int W, int H)[] swapSizes = [(2, 4), (2, 3), (2, 2)];
                foreach (var (sw, sh) in swapSizes)
                {
                    var win = curInv2.TryFindSingleOverlapSwapWindow(sw, sh);
                    if (win is null) continue;

                    var curSnap = Snap();
                    var sx = curSnap.WindowX + Math.Clamp((int)Math.Round(win.Value.CenterAbsX * scale), 12, winW - 12);
                    var sy = curSnap.WindowY + Math.Clamp((int)Math.Round(win.Value.CenterAbsY * scale), 12, winH - 12);
                    EffectiveInput.MouseMove(sx, sy);
                    Sleep(35);
                    EffectiveInput.MouseClick(sx, sy, MouseButton.Left, 45, CancellationToken);
                    Sleep(60);
                    EffectiveInput.MouseMove(neutralX, neutralY);
                    Sleep(190);

                    var postSwap = Snap().InventoryUi;
                    if (postSwap is { IsInventoryOpen: true } && postSwap.OccupiedCells > beforeOcc)
                    {
                        Log($"[CURSOR-GUARD] 背包碎片化置换归位 ({win.Value.Col},{win.Value.Row}) [size={sw}x{sh}, occ={beforeOcc}->{postSwap.OccupiedCells}]，继续放回被换出的小件道具");
                        var midOcc = postSwap.OccupiedCells;
                        var midCount = postSwap.Items.Count;
                        TryDirectEmptyDrop(ref midOcc, ref midCount, "swap2:");
                        return true;
                    }
                    curInv2 = postSwap;
                    if (curInv2 is not { IsInventoryOpen: true }) break;
                }
            }

            Log($"[CURSOR-GUARD] 尝试放回鼠标道具未观察到背包增量 (occ={beforeOcc}/{inv.TotalCells}, caller={caller})");
            return false;
        }
        finally
        {
            if (openedInv && !keepInventoryOpen && Snap().InventoryUi?.IsInventoryOpen == true)
            {
                Arbiter.ExecuteDetailed(
                    InputPriority.Survival,
                    inp => inp.Tap(InventoryKeyVk, 45, CancellationToken),
                    CancellationToken,
                    requiresMouse: false);
                Sleep(150);
            }
            _inCursorParkRecovery = false;
        }
    }

    private bool IsAutoRefocusEnabled()
    {
        var swappable = InputArbiter.FindBackend<SwappableScriptInput>(EffectiveInput)
            ?? InputArbiter.FindBackend<SwappableScriptInput>(Arbiter);
        if (swappable is null)
            return true;
        return swappable.AutoFocusOnStart || swappable.AutoRefocusOnLoss;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsIconic(nint hWnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint cbSize;
        public uint dwTime;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInputInfo plii);

    private static bool TryDismissIdleSearchOverlay()
    {
        var fg = GetForegroundWindow();
        if (fg == 0) return false;
        _ = GetWindowThreadProcessId(fg, out var pid);
        if (pid == 0) return false;

        string procName;
        try
        {
            using var p = Process.GetProcessById((int)pid);
            procName = p.ProcessName;
        }
        catch
        {
            return false;
        }

        if (!string.Equals(procName, "SearchApp", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(procName, "SearchHost", StringComparison.OrdinalIgnoreCase))
            return false;

        var lii = new LastInputInfo { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<LastInputInfo>() };
        if (GetLastInputInfo(ref lii))
        {
            var idleMs = unchecked((uint)Environment.TickCount - lii.dwTime);
            if (idleMs < 3000)
                return false;
        }

        SendInputNative.Tap(EscapeVk, 35, CancellationToken.None);
        Thread.Sleep(70);
        return true;
    }

    private static bool TryFocusGameWindow(bool skipIfMinimized = false)
    {
        foreach (var name in Poe2ProcessNames)
        {
            Process[] procs;
            try { procs = Process.GetProcessesByName(name); }
            catch { continue; }

            try
            {
                foreach (var p in procs)
                {
                    try
                    {
                        var hwnd = p.MainWindowHandle;
                        if (hwnd == 0) hwnd = OverlayNative.FindWindowForProcess(p.Id);
                        if (hwnd == 0) continue;
                        if (skipIfMinimized && IsIconic(hwnd)) continue;
                        if (SendInputNative.FocusWindow(hwnd))
                            return true;
                        if (TryDismissIdleSearchOverlay() && SendInputNative.FocusWindow(hwnd))
                            return true;
                    }
                    catch
                    {
                        // Ignore exited or inaccessible processes
                    }
                }
            }
            finally
            {
                foreach (var p in procs)
                    p.Dispose();
            }
        }
        return false;
    }

    public static string ShortName(string meta)
    {
        if (string.IsNullOrEmpty(meta)) return "";
        var slash = meta.LastIndexOf('/');
        var name = slash >= 0 ? meta[(slash + 1)..] : meta;
        var at = name.IndexOf('@');
        return at >= 0 ? name[..at] : name;
    }

    public static bool MatchesPattern(string? text, string pattern)
    {
        if (string.IsNullOrEmpty(pattern)) return true;
        if (text == null) return false;
        if (pattern.Contains('|'))
        {
            foreach (var raw in pattern.Split('|'))
            {
                var seg = raw.Trim();
                if (seg.Length == 0) continue;
                if (MatchesSinglePattern(text, seg)) return true;
            }
            return false;
        }
        return MatchesSinglePattern(text, pattern);
    }

    private static bool MatchesSinglePattern(string text, string pattern)
    {
        if (pattern.Contains('*') || pattern.Contains('?'))
        {
            var regex = "^" + System.Text.RegularExpressions.Regex.Escape(pattern)
                .Replace("\\*", ".*").Replace("\\?", ".") + "$";
            return System.Text.RegularExpressions.Regex.IsMatch(text, regex,
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }
        return text.Contains(pattern, StringComparison.OrdinalIgnoreCase);
    }

    public static ScriptEntity ToScriptEntity(Poe2Live.EntityDot e, NumVec2 playerGrid)
    {
        var dist = (e.Grid - playerGrid).Length();
        return new ScriptEntity(
            id: e.Id,
            address: $"0x{e.Address:X}",
            category: e.Category.ToString(),
            metadata: e.Metadata,
            shortName: ShortName(e.Metadata),
            x: Math.Round(e.Grid.X, 1),
            y: Math.Round(e.Grid.Y, 1),
            worldX: Math.Round(e.World.X, 1),
            worldY: Math.Round(e.World.Y, 1),
            worldZ: Math.Round(e.World.Z, 1),
            dist: Math.Round(dist, 1),
            hpCur: e.HpCur,
            hpMax: e.HpMax,
            hpPct: Math.Round(e.HpFraction * 100.0, 1),
            alive: e.IsAlive,
            friendly: e.IsFriendly,
            rarity: e.Rarity.ToString(),
            isBoss: e.IsBoss,
            opened: e.Opened,
            locked: e.IsLocked,
            targetable: e.IsTargetable,
            poi: e.Poi,
            iconComplete: e.IconComplete,
            league: e.League.ToString(),
            hasQuestMarker: e.HasQuestMarker);
    }

    public static double OptDouble(IDictionary<string, object?>? opts, string key, double def)
    {
        if (opts == null || !opts.TryGetValue(key, out var v) || v == null) return def;
        return Convert.ToDouble(v);
    }

    public static int OptInt(IDictionary<string, object?>? opts, string key, int def)
    {
        if (opts == null || !opts.TryGetValue(key, out var v) || v == null) return def;
        return Convert.ToInt32(v);
    }

    public static bool OptBool(IDictionary<string, object?>? opts, string key, bool def)
    {
        if (opts == null || !opts.TryGetValue(key, out var v) || v == null) return def;
        return Convert.ToBoolean(v);
    }

    public static string OptString(IDictionary<string, object?>? opts, string key, string def)
    {
        if (opts == null || !opts.TryGetValue(key, out var v) || v == null) return def;
        return v.ToString() ?? def;
    }

    public static string[] OptStringArray(IDictionary<string, object?>? opts, string key, string[] def)
    {
        if (opts == null || !opts.TryGetValue(key, out var v) || v == null) return def;
        if (v is IEnumerable<object?> en)
        {
            var list = en.Select(x => x?.ToString() ?? "").Where(s => s.Length > 0).ToArray();
            return list.Length > 0 ? list : def;
        }
        return def;
    }
}
