using POE2Radar.Overlay.Input;

#pragma warning disable IDE1006 // camelCase method names are intentional for JavaScript API ergonomics

namespace POE2Radar.Overlay.Scripting;

public sealed class InputApi
{
    private readonly ScriptHostContext _ctx;

    internal InputApi(ScriptHostContext ctx) => _ctx = ctx;

    public string mode() => _ctx.EffectiveInput.Capabilities.Mode.ToString();

    public object capabilities()
    {
        var c = _ctx.EffectiveInput.Capabilities;
        return new
        {
            mode = c.Mode.ToString(),
            requiresForegroundFocus = c.RequiresForegroundFocus,
            requiresMouseForegroundFocus = c.RequiresMouseForegroundFocus,
            occupiesPhysicalMouse = c.OccupiesPhysicalMouse,
            occupiesPhysicalKeyboard = c.OccupiesPhysicalKeyboard,
            supportsBackgroundKeyboard = c.SupportsBackgroundKeyboard,
            supportsBackgroundMouse = c.SupportsBackgroundMouse,
            supportsCursorRestore = c.SupportsCursorRestore,
            summaryZh = c.SummaryZh,
            summaryEn = c.SummaryEn,
        };
    }

    public void tap(string key, int holdMs = 35)
    {
        if (!SendInputNative.TryParseKey(key, out var vk, out var mb))
            throw new ArgumentException($"Unknown key: '{key}'");
        if (!_ctx.EnsureInputReady($"tap({key}, {holdMs}ms)", needsMouse: mb is not null)) return;

        if (mb is { } btn)
        {
            _ctx.EffectiveInput.MouseDown(btn);
            try
            {
                if (!_ctx.DryRun) _ctx.Sleep(holdMs);
            }
            finally
            {
                _ctx.EffectiveInput.MouseUp(btn);
            }
        }
        else
        {
            _ctx.EffectiveInput.Tap(vk, holdMs, _ctx.CancellationToken);
        }
    }

    public void keyDown(string key, bool allowModal = false)
    {
        if (!SendInputNative.TryParseKey(key, out var vk, out var mb))
            throw new ArgumentException($"Unknown key: '{key}'");
        if (!_ctx.EnsureInputReady($"keyDown({key})", needsMouse: mb is not null, allowModalOverlay: allowModal)) return;
        if (mb is { } btn) _ctx.EffectiveInput.MouseDown(btn);
        else _ctx.EffectiveInput.KeyDown(vk);
    }

    public void keyUp(string key)
    {
        if (!SendInputNative.TryParseKey(key, out var vk, out var mb))
            throw new ArgumentException($"Unknown key: '{key}'");
        if (mb is { } btn) _ctx.EffectiveInput.MouseUp(btn);
        else _ctx.EffectiveInput.KeyUp(vk);
    }

    public void moveMouse(int screenX, int screenY, bool allowModal = false)
    {
        if (!_ctx.EnsureInputReady($"moveMouse({screenX}, {screenY})", needsMouse: true, allowModalOverlay: allowModal)) return;
        _ctx.EffectiveInput.MouseMove(screenX, screenY);
    }

    public void moveMouseClient(int clientX, int clientY)
    {
        var s = _ctx.Snap();
        moveMouse(s.WindowX + clientX, s.WindowY + clientY);
    }

    public void click(int screenX, int screenY, string button = "LMB", int holdMs = 40, bool allowModal = false)
    {
        var btn = ParseButton(button);
        if (!_ctx.EnsureInputReady($"click({screenX}, {screenY}, {button})", needsMouse: true, allowModalOverlay: allowModal)) return;
        _ctx.EffectiveInput.MouseClick(screenX, screenY, btn, holdMs, _ctx.CancellationToken);
    }

    public void clickClient(int clientX, int clientY, string button = "LMB", int holdMs = 40, bool allowModal = false)
    {
        var s = _ctx.Snap();
        click(s.WindowX + clientX, s.WindowY + clientY, button, holdMs, allowModal);
    }

    public void releaseAll() => _ctx.EffectiveInput.ReleaseAll();

    private static MouseButton ParseButton(string button) => button.Trim().ToUpperInvariant() switch
    {
        "RMB" or "RIGHT" or "MOUSE2" => MouseButton.Right,
        "MMB" or "MIDDLE" or "MOUSE3" => MouseButton.Middle,
        _ => MouseButton.Left,
    };
}

public sealed class UiApi
{
    private readonly ScriptHostContext _ctx;
    private readonly InputApi _input;

    internal UiApi(ScriptHostContext ctx, InputApi input)
    {
        _ctx = ctx;
        _input = input;
    }

    public bool isDialogOpen() => _ctx.Snap().NpcDialog?.IsOpen ?? false;

    public string modalKind() => _ctx.Snap().ModalOverlay is { IsOpen: true } m ? m.Kind : "";

    public string dialogTitle() => _ctx.Snap().NpcDialog?.Title ?? "";

    public ScriptUiOption[] dialogOptions()
    {
        var s = _ctx.Snap();
        var dlg = s.NpcDialog;
        if (dlg == null || !dlg.IsOpen || dlg.Options.Count == 0)
            return Array.Empty<ScriptUiOption>();

        // PoE2 scales all UI uniformly by height (virtual height 1600 -> 2844.4x1600 on 16:9).
        // Using WindowWidth/2560 shifts X right by ~111px at 1920x1080 and misses dialog buttons!
        var scale = dlg.CanvasHeight > 0f && s.WindowHeight > 0
            ? s.WindowHeight / (double)dlg.CanvasHeight
            : (dlg.CanvasWidth > 0f && s.WindowWidth > 0 ? s.WindowWidth / (double)dlg.CanvasWidth : 1.0);
        var scaleX = scale;
        var scaleY = scale;

        var result = new ScriptUiOption[dlg.Options.Count];
        for (int i = 0; i < dlg.Options.Count; i++)
        {
            var n = dlg.Options[i];
            var cx = n.X * scaleX;
            var cy = n.Y * scaleY;
            var cw = n.Width * scaleX;
            var ch = n.Height * scaleY;
            var sx = s.WindowX + (int)Math.Round(cx + cw * 0.5);
            var sy = s.WindowY + (int)Math.Round(cy + ch * 0.5);
            result[i] = new ScriptUiOption(
                index: i,
                text: n.Text,
                x: Math.Round(cx, 1),
                y: Math.Round(cy, 1),
                width: Math.Round(cw, 1),
                height: Math.Round(ch, 1),
                screenX: sx,
                screenY: sy,
                visible: n.Visible);
        }
        return result;
    }

    public object selectDialog(object? patternOrIndex, int waitAfterMs = 250)
    {
        if (!isDialogOpen())
            return new { ok = false, reason = "dialog_closed", option = (ScriptUiOption?)null };

        var options = dialogOptions();
        ScriptUiOption? match = null;

        if (patternOrIndex is sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal)
        {
            var idx = Convert.ToInt32(patternOrIndex);
            if (idx >= 0 && idx < options.Length)
                match = options[idx];
        }
        else if (patternOrIndex is string pat)
        {
            match = MatchDialogOption(options, pat);
        }
        else
        {
            return new { ok = false, reason = "invalid_selector", option = (ScriptUiOption?)null };
        }

        if (match == null)
            return new { ok = false, reason = "option_not_found", option = (ScriptUiOption?)null };

        _input.click(match.screenX, match.screenY, "LMB", 40);
        if (_ctx.DryRun)
            return new { ok = true, reason = "dry_run_clicked", option = match };

        if (waitAfterMs > 0) _ctx.Sleep(waitAfterMs);
        return new { ok = true, reason = "clicked", option = match };
    }

    internal static ScriptUiOption? MatchDialogOption(IReadOnlyList<ScriptUiOption> options, string pattern)
    {
        if (options.Count == 0 || string.IsNullOrWhiteSpace(pattern))
            return null;

        var tokens = pattern.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        // Pass 1 (highest priority): visible option whose trimmed text exactly matches any token (case-insensitive)
        for (int t = 0; t < tokens.Length; t++)
        {
            var token = tokens[t];
            for (int i = 0; i < options.Count; i++)
            {
                var opt = options[i];
                if (opt.visible && string.Equals((opt.text ?? "").Trim(), token, StringComparison.OrdinalIgnoreCase))
                    return opt;
            }
        }

        // Pass 2: visible short option (<= 80 chars, preferring button labels over long dialog body prose)
        for (int i = 0; i < options.Count; i++)
        {
            var opt = options[i];
            if (opt.visible && (opt.text ?? "").Trim().Length <= 80 && ScriptHostContext.MatchesPattern(opt.text, pattern))
                return opt;
        }

        // Pass 3: existing fallback (any visible substring match, then any match)
        for (int i = 0; i < options.Count; i++)
        {
            if (options[i].visible && ScriptHostContext.MatchesPattern(options[i].text, pattern))
                return options[i];
        }
        for (int i = 0; i < options.Count; i++)
        {
            if (ScriptHostContext.MatchesPattern(options[i].text, pattern))
                return options[i];
        }
        return null;
    }

    public bool closeDialog(bool force = false, int waitAfterMs = 200)
    {
        if (!isDialogOpen() && !force) return false;
        _input.tap("Escape", 35);
        if (!_ctx.DryRun && waitAfterMs > 0) _ctx.Sleep(waitAfterMs);
        return true;
    }

    public bool isResurrectOpen() => _ctx.Snap().ResurrectDialog?.IsOpen ?? false;

    public ScriptUiOption[] resurrectButtons()
    {
        var s = _ctx.Snap();
        var dlg = s.ResurrectDialog;
        if (dlg == null || !dlg.IsOpen || dlg.Buttons.Count == 0)
            return Array.Empty<ScriptUiOption>();

        var scale = dlg.CanvasHeight > 0f && s.WindowHeight > 0 ? s.WindowHeight / (double)dlg.CanvasHeight : 1.0;

        var result = new ScriptUiOption[dlg.Buttons.Count];
        for (int i = 0; i < dlg.Buttons.Count; i++)
        {
            var n = dlg.Buttons[i];
            var cx = n.X * scale;
            var cy = n.Y * scale;
            var cw = n.Width * scale;
            var ch = n.Height * scale;
            var sx = s.WindowX + (int)Math.Round(cx + cw * 0.5);
            var sy = s.WindowY + (int)Math.Round(cy + ch * 0.5);
            result[i] = new ScriptUiOption(
                index: i,
                text: n.Text,
                x: Math.Round(cx, 1),
                y: Math.Round(cy, 1),
                width: Math.Round(cw, 1),
                height: Math.Round(ch, 1),
                screenX: sx,
                screenY: sy,
                visible: n.Visible);
        }
        return result;
    }

    public object clickResurrect(string preferPattern = "Checkpoint|記錄點|记录点|檢查點|检查点|Hideout|藏身處|藏身处|Town|城鎮|城镇|Resurrect|Respawn|重生|復活|复活", int waitAfterMs = 1200, bool allowFallbackCenter = true)
    {
        if (!_ctx.AllowSideEffect("ui.clickResurrect", "resurrect click forbidden in QA test mode"))
            return new { ok = false, reason = "blocked_by_qa_guard", button = (ScriptUiOption?)null };
        var s = _ctx.Snap();
        var isDead = s.Vitals?.IsDead ?? false;
        if (!isDead && !isResurrectOpen())
            return new { ok = false, reason = "not_dead", button = (ScriptUiOption?)null };

        var buttons = resurrectButtons();
        ScriptUiOption? match = null;
        if (buttons.Length > 0)
        {
            if (!string.IsNullOrWhiteSpace(preferPattern))
            {
                foreach (var seg in preferPattern.Split('|'))
                {
                    var trimmed = seg.Trim();
                    if (trimmed.Length == 0) continue;
                    match = buttons.FirstOrDefault(b => b.visible && ScriptHostContext.MatchesPattern(b.text, trimmed));
                    if (match != null) break;
                }
            }
            match ??= buttons.FirstOrDefault(b => b.visible) ?? buttons[0];
        }

        if (match != null
            && (s.WindowWidth <= 0 || s.WindowHeight <= 0
                || (match.screenX >= s.WindowX + 16 && match.screenX <= s.WindowX + s.WindowWidth - 16
                    && match.screenY >= s.WindowY + 16 && match.screenY <= s.WindowY + s.WindowHeight - 16)))
        {
            _input.click(match.screenX, match.screenY, "LMB", 50);
            if (_ctx.DryRun)
                return new { ok = true, reason = "dry_run_clicked", button = match };
            if (waitAfterMs > 0) _ctx.Sleep(waitAfterMs);
            return new { ok = true, reason = "clicked", button = match };
        }

        if (allowFallbackCenter && s.WindowWidth > 0 && s.WindowHeight > 0)
        {
            var fx = s.WindowX + (int)Math.Round(s.WindowWidth * 0.50);
            var fy = s.WindowY + (int)Math.Round(s.WindowHeight * 0.72);
            _input.click(fx, fy, "LMB", 50);
            if (_ctx.DryRun)
                return new { ok = true, reason = "dry_run_fallback_clicked", button = (ScriptUiOption?)null };
            if (waitAfterMs > 0) _ctx.Sleep(waitAfterMs);
            return new { ok = true, reason = "fallback_clicked", button = (ScriptUiOption?)null };
        }

        return new { ok = false, reason = "resurrect_button_not_found", button = (ScriptUiOption?)null };
    }

    public object opsState()
        => POE2Radar.Overlay.Runtime.MemoryVerifiedUiOps.BuildOpsState(_ctx.Snap());

    public object equipItem(int col, int row, string? targetSlot = null, bool allowOffHandSlide = false)
        => FormatUiOpResult(_ctx.CreateUiOps().EquipItemFromBag(col, row, targetSlot, allowOffHandSlide));

    public object equipItemByName(string itemQuery, string? targetSlot = null, bool allowOffHandSlide = false)
        => FormatUiOpResult(_ctx.CreateUiOps().EquipItemByName(itemQuery, targetSlot, allowOffHandSlide));

    public object swapSkill(string keyName, string skillQuery, bool allowReplace = true)
        => FormatUiOpResult(_ctx.CreateUiOps().SwapSkillBarSlot(keyName, skillQuery, allowReplace));

    public object equipSkillGem(int col, int row, int replaceRowIndex = -1)
        => FormatUiOpResult(_ctx.CreateUiOps().EquipSkillGemFromBag(col, row, replaceRowIndex));

    public object equipSkillGemByName(string gemQuery, int replaceRowIndex = -1)
        => FormatUiOpResult(_ctx.CreateUiOps().EquipSkillGemByName(gemQuery, replaceRowIndex));

    public object socketSupportGem(int col, int row, string targetSkillOrRow)
        => FormatUiOpResult(_ctx.CreateUiOps().SocketSupportGemFromBag(col, row, targetSkillOrRow));

    public object socketSupportGemByName(string supportQuery, string targetSkillOrRow)
        => FormatUiOpResult(_ctx.CreateUiOps().SocketSupportGemByName(supportQuery, targetSkillOrRow));

    public object engraveGem(int col, int row, string targetGemQuery)
        => FormatUiOpResult(_ctx.CreateUiOps().EngraveUncutGemFromBag(col, row, targetGemQuery));

    public object engraveGemByName(string targetGemQuery, string? uncutKind = null)
        => FormatUiOpResult(_ctx.CreateUiOps().EngraveGemByName(targetGemQuery, uncutKind));

    private static object FormatUiOpResult(POE2Radar.Overlay.Runtime.UiOpResult r) => new
    {
        ok = r.Ok,
        code = r.Code,
        detail = r.Detail,
        elapsedMs = r.ElapsedMs,
        data = r.Data,
    };
}

public sealed class QuestApi
{
    private readonly ScriptHostContext _ctx;

    internal QuestApi(ScriptHostContext ctx) => _ctx = ctx;

    public bool isAvailable() => (_ctx.Snap().Quests?.Count ?? 0) > 0;

    public ScriptQuest[] list()
    {
        var qs = _ctx.Snap().Quests;
        if (qs == null || qs.Count == 0) return Array.Empty<ScriptQuest>();
        var result = new ScriptQuest[qs.Count];
        for (int i = 0; i < qs.Count; i++)
        {
            var q = qs[i];
            result[i] = new ScriptQuest(q.Id, q.Title, q.Detail, q.State, q.Completed);
        }
        return result;
    }

    public ScriptQuest[] active() => list().Where(q => !q.completed).ToArray();

    public ScriptQuest? find(string pattern)
        => list().FirstOrDefault(q =>
            ScriptHostContext.MatchesPattern(q.id, pattern)
            || ScriptHostContext.MatchesPattern(q.title, pattern)
            || ScriptHostContext.MatchesPattern(q.detail, pattern));

    public bool has(string pattern) => find(pattern) != null;

    public bool isCompleted(string pattern) => find(pattern)?.completed ?? false;
}
