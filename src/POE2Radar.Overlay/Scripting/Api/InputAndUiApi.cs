using POE2Radar.Overlay.Input;

#pragma warning disable IDE1006 // camelCase method names are intentional for JavaScript API ergonomics

namespace POE2Radar.Overlay.Scripting;

public sealed class InputApi
{
    private readonly ScriptHostContext _ctx;

    internal InputApi(ScriptHostContext ctx) => _ctx = ctx;

    public void tap(string key, int holdMs = 35)
    {
        if (!SendInputNative.TryParseKey(key, out var vk, out var mb))
            throw new ArgumentException($"Unknown key: '{key}'");
        if (!_ctx.EnsureForegroundOrDryRun($"tap({key}, {holdMs}ms)")) return;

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

    public void keyDown(string key)
    {
        if (!SendInputNative.TryParseKey(key, out var vk, out var mb))
            throw new ArgumentException($"Unknown key: '{key}'");
        if (!_ctx.EnsureForegroundOrDryRun($"keyDown({key})")) return;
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

    public void moveMouse(int screenX, int screenY)
    {
        if (!_ctx.EnsureForegroundOrDryRun($"moveMouse({screenX}, {screenY})")) return;
        _ctx.EffectiveInput.MouseMove(screenX, screenY);
    }

    public void moveMouseClient(int clientX, int clientY)
    {
        var s = _ctx.Snap();
        moveMouse(s.WindowX + clientX, s.WindowY + clientY);
    }

    public void click(int screenX, int screenY, string button = "LMB", int holdMs = 40)
    {
        var btn = ParseButton(button);
        if (!_ctx.EnsureForegroundOrDryRun($"click({screenX}, {screenY}, {button})")) return;
        _ctx.EffectiveInput.MouseClick(screenX, screenY, btn, holdMs, _ctx.CancellationToken);
    }

    public void clickClient(int clientX, int clientY, string button = "LMB", int holdMs = 40)
    {
        var s = _ctx.Snap();
        click(s.WindowX + clientX, s.WindowY + clientY, button, holdMs);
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

    public string dialogTitle() => _ctx.Snap().NpcDialog?.Title ?? "";

    public ScriptUiOption[] dialogOptions()
    {
        var s = _ctx.Snap();
        var dlg = s.NpcDialog;
        if (dlg == null || !dlg.IsOpen || dlg.Options.Count == 0)
            return Array.Empty<ScriptUiOption>();

        var scaleX = dlg.CanvasWidth > 0f && s.WindowWidth > 0 ? s.WindowWidth / (double)dlg.CanvasWidth : 1.0;
        var scaleY = dlg.CanvasHeight > 0f && s.WindowHeight > 0 ? s.WindowHeight / (double)dlg.CanvasHeight : 1.0;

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
            match = options.FirstOrDefault(o => o.visible && ScriptHostContext.MatchesPattern(o.text, pat))
                ?? options.FirstOrDefault(o => ScriptHostContext.MatchesPattern(o.text, pat));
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

    public bool closeDialog(bool force = false, int waitAfterMs = 200)
    {
        if (!isDialogOpen() && !force) return false;
        _input.tap("Escape", 35);
        if (!_ctx.DryRun && waitAfterMs > 0) _ctx.Sleep(waitAfterMs);
        return true;
    }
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
