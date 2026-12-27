using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace POE2Radar.Core.Game;

public enum UiOverlayActionKind
{
    Unknown,
    Esc,
    SendInputEsc,
    ClickButton,
    Ignore,
}

public sealed record UiDetectedButton(
    string Text,
    float AbsX,
    float AbsY,
    float Width,
    float Height,
    double RatioX,
    double RatioY,
    bool IsDestructive);

public sealed record UiOverlayTrialRecord(
    DateTime TimestampUtc,
    string StrategyTried,
    string ButtonText,
    bool ClosedPanel,
    string Note);

public sealed class UiOverlayKnowledgeEntry
{
    public string SignatureKey { get; set; } = "";
    public int RootChildIndex { get; set; } = -1;
    public string ElementName { get; set; } = "";
    public string FirstSeenArea { get; set; } = "";
    public string LastSeenArea { get; set; } = "";
    public DateTime FirstSeenUtc { get; set; }
    public DateTime LastSeenUtc { get; set; }
    public int SeenCount { get; set; }
    public List<string> SampleTexts { get; set; } = [];
    public List<UiDetectedButton> Buttons { get; set; } = [];
    public UiOverlayActionKind LearnedAction { get; set; } = UiOverlayActionKind.Unknown;
    public string PreferredButtonText { get; set; } = "";
    public double PreferredButtonRatioX { get; set; }
    public double PreferredButtonRatioY { get; set; }
    public string Source { get; set; } = "auto_discovered";
    public int SuccessCount { get; set; }
    public int FailCount { get; set; }
    public int ConsecutiveFailCount { get; set; }
    public List<UiOverlayTrialRecord> TrialHistory { get; set; } = [];
}

public sealed record UiKnowledgeMatchResult(
    bool ShouldEmitModal,
    bool IsNewlyDiscovered,
    string SignatureKey,
    UiOverlayActionKind LearnedAction,
    IReadOnlyList<UiDetectedButton> DetectedButtons,
    Poe2Live.UiRect? ResolvedActionButton,
    string ResolvedActionButtonText);

/// <summary>
/// Persistent self-learning registry for unfamiliar PoE2 UI overlays discovered in live memory.
/// Records structured UI signatures (root index, element name, canonical text tokens, button rects),
/// tracks closed-loop dismissal trials (Esc -> SendInputEsc -> safe non-destructive button -> Ignore),
/// and persists learned rules to <c>config/ui_overlay_knowledge.json</c>.
/// </summary>
public sealed class UiOverlayKnowledgeBase
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly Regex DigitsRegex = new(@"\d+([.,:/-]\d+)*", RegexOptions.Compiled);
    private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex ShortHudStatOrTimerRegex = new(@"^(?:[+\-]?\d+(?:[.,:/\-]\d+)*\s*(?:%|s|ms|m|h|x)?|[xX]\d+)$", RegexOptions.Compiled);

    private static readonly string[] DestructiveButtonKeywords =
    [
        "離開", "离开", "退出", "摧毀", "摧毁", "刪除", "删除", "放棄", "放弃",
        "登出", "返回角色", "回到角色", "返回登入", "回到登入", "重置全部", "全部重置",
        "exit", "quit", "logout", "log out", "character selection", "destroy", "delete",
        "abandon", "reset all", "uninstall", "unequip all", "respec all"
    ];

    private static readonly string[] SafeCloseButtonPriority1 =
    [
        "關閉", "关闭", "取消", "返回", "跳過", "跳过", "知道了", "繼續遊戲", "继续游戏",
        "close", "cancel", "back", "skip", "dismiss", "got it", "resume", "continue", "繼續", "继续"
    ];

    private static readonly string[] SafeAckButtonPriority2 =
    [
        "確認", "确认", "確定", "确定", "好的", "明白", "接受", "ok", "okay", "accept", "confirm", "done", "完成"
    ];

    private static readonly string[] ExtraSkipElementNames =
    [
        "stash", "character_panel", "character_sheet", "party", "social", "guild",
        "microtransaction", "mtx", "shop", "cosmetic", "challenges", "help_panel_icon",
        "minimap", "overlay_map", "chat_box", "buff_bar", "debuff_bar", "status_icons",
        "bottom_icons_layout", "top_layout", "full_description_fixture",
        "icons_layout", "description_fixture", "tooltip", "xp_bar",
        "notification_display", "notification", "toast",
        "performance_graph", "fps", "latency", "watermark", "version"
    ];

    private readonly object _lock = new();
    private readonly Dictionary<string, UiOverlayKnowledgeEntry> _entries = new(StringComparer.Ordinal);
    private readonly string? _filePath;
    private DateTime _lastSeenTouchUtc = DateTime.MinValue;

    public static UiOverlayKnowledgeBase Shared { get; private set; } = new(null);

    public UiOverlayKnowledgeBase(string? filePath)
    {
        _filePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath;
        if (_filePath is not null)
            LoadLocked();
    }

    public static UiOverlayKnowledgeBase InitializeShared(string filePath)
    {
        var kb = new UiOverlayKnowledgeBase(filePath);
        Shared = kb;
        return kb;
    }

    public static bool IsDestructiveButtonText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        foreach (var kw in DestructiveButtonKeywords)
        {
            if (text.Contains(kw, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static bool IsSafeCloseButtonText(string? text, out int priority)
    {
        priority = 99;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var trimmed = text.Trim();
        if (trimmed.Length > 24 || IsDestructiveButtonText(trimmed))
            return false;

        foreach (var kw in SafeCloseButtonPriority1)
        {
            if (trimmed.Equals(kw, StringComparison.OrdinalIgnoreCase))
            {
                priority = 1;
                return true;
            }
        }
        foreach (var kw in SafeAckButtonPriority2)
        {
            if (trimmed.Equals(kw, StringComparison.OrdinalIgnoreCase))
            {
                priority = 2;
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Selects the safest non-destructive button to click when Esc/SendInputEsc failed to close an unfamiliar UI.
    /// Never selects destructive buttons and avoids clicking "Confirm/OK" on dialogs whose body mentions destruction/exit.
    /// </summary>
    public static UiDetectedButton? PickSafestDismissButton(
        IReadOnlyList<UiDetectedButton>? buttons,
        IReadOnlyList<string>? panelTexts = null)
    {
        if (buttons is null || buttons.Count == 0)
            return null;

        var panelHasDestructiveContext = false;
        if (panelTexts is not null)
        {
            for (var i = 0; i < panelTexts.Count; i++)
            {
                if (IsDestructiveButtonText(panelTexts[i]))
                {
                    panelHasDestructiveContext = true;
                    break;
                }
            }
        }

        UiDetectedButton? best = null;
        var bestPri = int.MaxValue;
        for (var i = 0; i < buttons.Count; i++)
        {
            var b = buttons[i];
            if (b.IsDestructive || b.Width < 16f || b.Height < 10f)
                continue;
            if (!IsSafeCloseButtonText(b.Text, out var pri))
                continue;
            if (panelHasDestructiveContext && pri >= 2)
                continue;
            if (pri < bestPri)
            {
                bestPri = pri;
                best = b;
            }
        }
        return best;
    }

    public static string NormalizeToken(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var s = DigitsRegex.Replace(raw.Trim(), "#");
        s = WhitespaceRegex.Replace(s, " ");
        if (s.Length > 48) s = s[..48];
        return s.ToLowerInvariant();
    }

    public static string ComputeSignatureKey(int rootChildIndex, string elementName, IReadOnlyList<string> texts)
    {
        var normName = NormalizeToken(elementName);
        var tokens = new List<string>(6);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < texts.Count && tokens.Count < 6; i++)
        {
            var tok = NormalizeToken(texts[i]);
            if (tok.Length == 0 || tok == "#") continue;
            if (seen.Add(tok))
                tokens.Add(tok);
        }
        tokens.Sort(StringComparer.Ordinal);

        var sb = new StringBuilder(128);
        sb.Append('r').Append(rootChildIndex).Append('|');
        sb.Append(normName.Length > 0 ? normName : "unnamed");
        if (tokens.Count > 0)
        {
            sb.Append('|');
            sb.Append(string.Join(';', tokens));
        }
        return sb.ToString();
    }

    /// <summary>
    /// Returns true when <paramref name="elementName"/> identifies a passive PoE2 HUD container
    /// (buff/debuff bar, status icons layout, tooltip description fixture, top layout, etc.)
    /// that must NEVER be treated as a blocking modal overlay.
    /// </summary>
    public static bool IsExcludedHudElementName(string? elementName)
    {
        if (string.IsNullOrWhiteSpace(elementName))
            return false;
        if (elementName.EndsWith("_icons_layout", StringComparison.OrdinalIgnoreCase))
            return true;
        foreach (var skip in ExtraSkipElementNames)
        {
            if (elementName.Contains(skip, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Returns true when <paramref name="text"/> is solely a short HUD timer, stack count, or stat/debuff
    /// percentage token (e.g. "-30%", "0:02", "5", "100%", "+15%", "3.5s") rather than dialog text.
    /// </summary>
    public static bool IsShortHudStatOrTimerText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var trimmed = text.Trim();
        return trimmed.Length <= 12 && ShortHudStatOrTimerRegex.IsMatch(trimmed);
    }

    /// <summary>
    /// Strict geometry + text gate that filters out passive corner HUD chrome while capturing
    /// genuinely unfamiliar modal/dialog panels (centered text + interactive/button controls).
    /// </summary>
    public static bool LooksLikeBlockingModalCandidate(
        int rootChildIndex,
        string elementName,
        IReadOnlyList<Poe2Live.UiNode> nodes,
        float canvasW,
        float canvasH)
    {
        if (rootChildIndex < 0 || nodes.Count == 0)
            return false;

        if (IsExcludedHudElementName(elementName))
            return false;

        var effW = canvasW > 200f ? canvasW : 2560f;
        var effH = canvasH > 200f ? canvasH : 1600f;
        var centeredTextCount = 0;
        var hasSafeActionBtn = false;
        var nonEmptyNodeCount = 0;
        var allInTopLeftHudStrip = true;
        var minX = float.MaxValue;
        var minY = float.MaxValue;
        var maxX = float.MinValue;
        var maxY = float.MinValue;
        var meaningfulDistinctTexts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            if (string.IsNullOrWhiteSpace(n.Text)) continue;
            var t = n.Text.Trim();
            if (t.Length == 0) continue;

            // Never misclassify active death screens as unknown modals
            if (t.Contains("你已死亡", StringComparison.OrdinalIgnoreCase)
                || t.Contains("已死亡", StringComparison.OrdinalIgnoreCase)
                || t.Contains("You have died", StringComparison.OrdinalIgnoreCase))
                return false;

            nonEmptyNodeCount++;
            if (n.X < minX) minX = n.X;
            if (n.Y < minY) minY = n.Y;
            if (n.X + MathF.Max(0f, n.Width) > maxX) maxX = n.X + MathF.Max(0f, n.Width);
            if (n.Y + MathF.Max(0f, n.Height) > maxY) maxY = n.Y + MathF.Max(0f, n.Height);

            var rx = (n.X + n.Width * 0.5f) / effW;
            var ry = (n.Y + n.Height * 0.5f) / effH;
            var inTopLeftHudStrip = rx < 0.35f && ry < 0.22f;
            if (!inTopLeftHudStrip)
                allInTopLeftHudStrip = false;

            // Ignore pure timer/stat/debuff numeric tokens ("-30%", "0:02", "5", "100%")
            if (IsShortHudStatOrTimerText(t))
                continue;

            meaningfulDistinctTexts.Add(t);
            var inCenterViewport = !inTopLeftHudStrip
                && rx is >= 0.14f and <= 0.86f
                && ry is >= 0.10f and <= 0.88f;
            if (inCenterViewport && n.Width >= 14f && n.Height >= 10f)
            {
                centeredTextCount++;
                if (IsSafeCloseButtonText(t, out _))
                    hasSafeActionBtn = true;
            }
        }

        // Never classify top-left buff/debuff strips or elements with ONLY short stat/timer tokens as modals
        if (nonEmptyNodeCount == 0 || meaningfulDistinctTexts.Count == 0 || allInTopLeftHudStrip)
            return false;

        // Reject compact floating HUD badges/widgets lacking any safe dialog action button
        var spanWRatio = (maxX - minX) / effW;
        var spanHRatio = (maxY - minY) / effH;
        if (!hasSafeActionBtn && spanWRatio < 0.10f && spanHRatio < 0.06f)
            return false;

        if (hasSafeActionBtn && meaningfulDistinctTexts.Count >= 2)
            return true;

        return centeredTextCount >= 2 && meaningfulDistinctTexts.Count >= 2;
    }

    public static List<UiDetectedButton> ExtractButtons(
        IReadOnlyList<Poe2Live.UiNode> nodes,
        float canvasW,
        float canvasH)
    {
        var effW = canvasW > 200f ? canvasW : 2560f;
        var effH = canvasH > 200f ? canvasH : 1600f;
        var buttons = new List<UiDetectedButton>(8);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < nodes.Count && buttons.Count < 10; i++)
        {
            var n = nodes[i];
            var t = n.Text?.Trim() ?? "";
            if (t.Length == 0 || t.Length > 28) continue;
            if (n.Width is < 16f or > 900f || n.Height is < 10f or > 160f) continue;

            var isDestructive = IsDestructiveButtonText(t);
            var isSafe = IsSafeCloseButtonText(t, out _);
            if (!isSafe && !isDestructive && t.Length > 14) continue;

            var rx = Math.Round(Math.Clamp((n.X + n.Width * 0.5) / effW, 0.0, 1.0), 4);
            var ry = Math.Round(Math.Clamp((n.Y + n.Height * 0.5) / effH, 0.0, 1.0), 4);
            var key = $"{t}@{rx:F2},{ry:F2}";
            if (!seen.Add(key)) continue;

            buttons.Add(new UiDetectedButton(t, n.X, n.Y, n.Width, n.Height, rx, ry, isDestructive));
        }

        return buttons;
    }

    /// <summary>
    /// Records an unfamiliar visible UI overlay and resolves any previously learned handling policy.
    /// </summary>
    public UiKnowledgeMatchResult ObserveAndMatch(
        int rootChildIndex,
        string elementName,
        IReadOnlyList<Poe2Live.UiNode> nodes,
        float canvasW,
        float canvasH,
        string areaCode = "")
    {
        if (IsExcludedHudElementName(elementName))
        {
            return new UiKnowledgeMatchResult(
                ShouldEmitModal: false,
                IsNewlyDiscovered: false,
                SignatureKey: "",
                LearnedAction: UiOverlayActionKind.Ignore,
                DetectedButtons: Array.Empty<UiDetectedButton>(),
                ResolvedActionButton: null,
                ResolvedActionButtonText: "");
        }

        var sampleTexts = new List<string>(12);
        var seenText = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < nodes.Count && sampleTexts.Count < 12; i++)
        {
            var t = nodes[i].Text?.Trim() ?? "";
            if (t.Length > 0 && seenText.Add(t))
                sampleTexts.Add(t.Length > 96 ? t[..96] : t);
        }

        var sig = ComputeSignatureKey(rootChildIndex, elementName, sampleTexts);
        var buttons = ExtractButtons(nodes, canvasW, canvasH);
        var now = DateTime.UtcNow;

        bool isNew = false;
        UiOverlayActionKind action;
        string prefBtnText;
        double prefRx, prefRy;

        lock (_lock)
        {
            if (!_entries.TryGetValue(sig, out var entry))
            {
                isNew = true;
                entry = new UiOverlayKnowledgeEntry
                {
                    SignatureKey = sig,
                    RootChildIndex = rootChildIndex,
                    ElementName = elementName ?? "",
                    FirstSeenArea = areaCode ?? "",
                    LastSeenArea = areaCode ?? "",
                    FirstSeenUtc = now,
                    LastSeenUtc = now,
                    SeenCount = 1,
                    SampleTexts = sampleTexts,
                    Buttons = buttons,
                    LearnedAction = UiOverlayActionKind.Unknown,
                    Source = "auto_discovered",
                };
                _entries[sig] = entry;
                SaveLocked();
            }
            else
            {
                entry.LastSeenUtc = now;
                if (!string.IsNullOrWhiteSpace(areaCode))
                    entry.LastSeenArea = areaCode;
                entry.SeenCount++;
                if (buttons.Count > 0)
                    entry.Buttons = buttons;
                if ((now - _lastSeenTouchUtc).TotalSeconds >= 15)
                {
                    _lastSeenTouchUtc = now;
                    SaveLocked();
                }
            }

            action = entry.LearnedAction;
            prefBtnText = entry.PreferredButtonText;
            prefRx = entry.PreferredButtonRatioX;
            prefRy = entry.PreferredButtonRatioY;
        }

        if (action == UiOverlayActionKind.Ignore)
        {
            return new UiKnowledgeMatchResult(
                ShouldEmitModal: false,
                IsNewlyDiscovered: isNew,
                SignatureKey: sig,
                LearnedAction: UiOverlayActionKind.Ignore,
                DetectedButtons: buttons,
                ResolvedActionButton: null,
                ResolvedActionButtonText: "");
        }

        Poe2Live.UiRect? resolvedRect = null;
        string resolvedText = prefBtnText;
        if (action == UiOverlayActionKind.ClickButton)
        {
            for (var i = 0; i < buttons.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(prefBtnText)
                    && buttons[i].Text.Equals(prefBtnText, StringComparison.OrdinalIgnoreCase)
                    && !buttons[i].IsDestructive)
                {
                    resolvedRect = new Poe2Live.UiRect(buttons[i].AbsX, buttons[i].AbsY, buttons[i].Width, buttons[i].Height);
                    resolvedText = buttons[i].Text;
                    break;
                }
            }
            if (resolvedRect is null && prefRx is > 0.01 and < 0.99 && prefRy is > 0.01 and < 0.99)
            {
                var effW = canvasW > 200f ? canvasW : 2560f;
                var effH = canvasH > 200f ? canvasH : 1600f;
                resolvedRect = new Poe2Live.UiRect((float)(prefRx * effW) - 20f, (float)(prefRy * effH) - 12f, 40f, 24f);
            }
        }

        return new UiKnowledgeMatchResult(
            ShouldEmitModal: true,
            IsNewlyDiscovered: isNew,
            SignatureKey: sig,
            LearnedAction: action,
            DetectedButtons: buttons,
            ResolvedActionButton: resolvedRect,
            ResolvedActionButtonText: resolvedText);
    }

    /// <summary>
    /// Records the closed-loop outcome of a dismissal strategy on an unfamiliar or learned UI panel,
    /// promoting working strategies immediately and demoting/ignoring non-dismissible overlays.
    /// </summary>
    public UiOverlayActionKind RecordTrialResult(
        string signatureKey,
        UiOverlayActionKind strategyTried,
        bool closedPanel,
        string buttonText = "",
        double buttonRatioX = 0,
        double buttonRatioY = 0,
        string note = "")
    {
        if (string.IsNullOrWhiteSpace(signatureKey))
            return UiOverlayActionKind.Unknown;

        lock (_lock)
        {
            if (!_entries.TryGetValue(signatureKey, out var entry))
            {
                entry = new UiOverlayKnowledgeEntry
                {
                    SignatureKey = signatureKey,
                    FirstSeenUtc = DateTime.UtcNow,
                    LastSeenUtc = DateTime.UtcNow,
                    SeenCount = 1,
                };
                _entries[signatureKey] = entry;
            }

            entry.LastSeenUtc = DateTime.UtcNow;
            entry.TrialHistory.Add(new UiOverlayTrialRecord(
                DateTime.UtcNow,
                strategyTried.ToString(),
                buttonText ?? "",
                closedPanel,
                note ?? ""));
            if (entry.TrialHistory.Count > 12)
                entry.TrialHistory.RemoveAt(0);

            if (closedPanel && strategyTried is UiOverlayActionKind.Esc or UiOverlayActionKind.SendInputEsc or UiOverlayActionKind.ClickButton)
            {
                entry.SuccessCount++;
                entry.ConsecutiveFailCount = 0;
                entry.LearnedAction = strategyTried;
                entry.Source = "auto_learned";
                if (strategyTried == UiOverlayActionKind.ClickButton)
                {
                    entry.PreferredButtonText = buttonText ?? "";
                    entry.PreferredButtonRatioX = Math.Round(Math.Clamp(buttonRatioX, 0.0, 1.0), 4);
                    entry.PreferredButtonRatioY = Math.Round(Math.Clamp(buttonRatioY, 0.0, 1.0), 4);
                }
            }
            else if (!closedPanel)
            {
                entry.FailCount++;
                entry.ConsecutiveFailCount++;
                if (entry.LearnedAction != UiOverlayActionKind.Unknown && entry.Source != "user_taught" && entry.ConsecutiveFailCount >= 2)
                {
                    entry.LearnedAction = UiOverlayActionKind.Unknown;
                    entry.Source = "auto_relearning";
                }
                else if (entry.LearnedAction == UiOverlayActionKind.Unknown && entry.ConsecutiveFailCount >= 2 && strategyTried == UiOverlayActionKind.Ignore)
                {
                    entry.LearnedAction = UiOverlayActionKind.Ignore;
                    entry.Source = "auto_ignored_nonblocking";
                }
            }

            if (strategyTried == UiOverlayActionKind.Ignore && closedPanel)
            {
                entry.LearnedAction = UiOverlayActionKind.Ignore;
                entry.Source = "auto_ignored_nonblocking";
            }

            SaveLocked();
            return entry.LearnedAction;
        }
    }

    public UiOverlayKnowledgeEntry? GetEntry(string signatureKey)
    {
        if (string.IsNullOrWhiteSpace(signatureKey)) return null;
        lock (_lock)
            return _entries.TryGetValue(signatureKey, out var e) ? CloneEntry(e) : null;
    }

    public bool Teach(
        string signatureKey,
        UiOverlayActionKind action,
        string? buttonText = null,
        double? ratioX = null,
        double? ratioY = null)
    {
        if (string.IsNullOrWhiteSpace(signatureKey))
            return false;
        if (action == UiOverlayActionKind.ClickButton && IsDestructiveButtonText(buttonText))
            return false;

        lock (_lock)
        {
            if (!_entries.TryGetValue(signatureKey, out var entry))
            {
                entry = new UiOverlayKnowledgeEntry
                {
                    SignatureKey = signatureKey,
                    FirstSeenUtc = DateTime.UtcNow,
                    LastSeenUtc = DateTime.UtcNow,
                    SeenCount = 1,
                };
                _entries[signatureKey] = entry;
            }

            entry.LearnedAction = action;
            entry.Source = "user_taught";
            entry.ConsecutiveFailCount = 0;
            entry.LastSeenUtc = DateTime.UtcNow;
            if (action == UiOverlayActionKind.ClickButton)
            {
                entry.PreferredButtonText = (buttonText ?? "").Trim();
                if (ratioX.HasValue) entry.PreferredButtonRatioX = Math.Round(Math.Clamp(ratioX.Value, 0.0, 1.0), 4);
                if (ratioY.HasValue) entry.PreferredButtonRatioY = Math.Round(Math.Clamp(ratioY.Value, 0.0, 1.0), 4);
            }
            SaveLocked();
            return true;
        }
    }

    public bool Forget(string signatureKey)
    {
        if (string.IsNullOrWhiteSpace(signatureKey)) return false;
        lock (_lock)
        {
            if (!_entries.Remove(signatureKey)) return false;
            SaveLocked();
            return true;
        }
    }

    public object GetStatusSnapshot()
    {
        lock (_lock)
        {
            var list = _entries.Values
                .OrderByDescending(e => e.LastSeenUtc)
                .Select(CloneEntry)
                .ToList();
            return new
            {
                filePath = _filePath ?? "",
                total = list.Count,
                learned = list.Count(e => e.LearnedAction is UiOverlayActionKind.Esc or UiOverlayActionKind.SendInputEsc or UiOverlayActionKind.ClickButton),
                ignored = list.Count(e => e.LearnedAction == UiOverlayActionKind.Ignore),
                unknown = list.Count(e => e.LearnedAction == UiOverlayActionKind.Unknown),
                entries = list,
            };
        }
    }

    private static UiOverlayKnowledgeEntry CloneEntry(UiOverlayKnowledgeEntry e) => new()
    {
        SignatureKey = e.SignatureKey,
        RootChildIndex = e.RootChildIndex,
        ElementName = e.ElementName,
        FirstSeenArea = e.FirstSeenArea,
        LastSeenArea = e.LastSeenArea,
        FirstSeenUtc = e.FirstSeenUtc,
        LastSeenUtc = e.LastSeenUtc,
        SeenCount = e.SeenCount,
        SampleTexts = [.. e.SampleTexts],
        Buttons = [.. e.Buttons],
        LearnedAction = e.LearnedAction,
        PreferredButtonText = e.PreferredButtonText,
        PreferredButtonRatioX = e.PreferredButtonRatioX,
        PreferredButtonRatioY = e.PreferredButtonRatioY,
        Source = e.Source,
        SuccessCount = e.SuccessCount,
        FailCount = e.FailCount,
        ConsecutiveFailCount = e.ConsecutiveFailCount,
        TrialHistory = [.. e.TrialHistory],
    };

    private void LoadLocked()
    {
        if (_filePath is null || !File.Exists(_filePath))
            return;
        try
        {
            var json = File.ReadAllText(_filePath, Encoding.UTF8);
            var loaded = JsonSerializer.Deserialize<List<UiOverlayKnowledgeEntry>>(json, JsonOptions);
            if (loaded is null) return;
            foreach (var entry in loaded)
            {
                if (!string.IsNullOrWhiteSpace(entry.SignatureKey))
                    _entries[entry.SignatureKey] = entry;
            }
        }
        catch
        {
            // Ignore malformed file on load; fresh entries will overwrite cleanly on next save.
        }
    }

    private void SaveLocked()
    {
        if (_filePath is null) return;
        try
        {
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);
            var ordered = _entries.Values
                .OrderByDescending(e => e.LastSeenUtc)
                .Take(200)
                .ToList();
            var json = JsonSerializer.Serialize(ordered, JsonOptions);
            var tmp = _filePath + ".tmp";
            File.WriteAllText(tmp, json, Encoding.UTF8);
            File.Move(tmp, _filePath, overwrite: true);
        }
        catch
        {
            // Non-fatal persistence failure; in-memory knowledge stays active.
        }
    }
}
