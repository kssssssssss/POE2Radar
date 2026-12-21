using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using POE2Radar.Overlay.Scripting;

namespace POE2Radar.Overlay.Input;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum InputExecutionMode
{
    /// <summary>Traditional foreground SendInput with automatic user-mouse yield and optional cursor save/restore.</summary>
    ForegroundShared = 0,

    /// <summary>
    /// Zero-focus-steal Win32 PostMessage directly to the game HWND (zero physical mouse/keyboard hijack).
    /// Note: verified live on PoE2 that background keyboard hotkeys work while background world mouse clicks
    /// are ignored by PoE2's client when unfocused.
    /// </summary>
    BackgroundMessage = 1,

    /// <summary>
    /// Hybrid mode: dispatches keyboard hotkeys via background PostMessage (zero keyboard occupation)
    /// and uses cooperative foreground SendInput with cursor save-and-restore only for mouse aim/clicks.
    /// </summary>
    HybridBackgroundKeys = 2,

    /// <summary>
    /// Remote HTTP Worker running inside an isolated Windows session or local VM (Hyper-V/VMware/RDP).
    /// Full mouse and keyboard automation with 0% occupation of the host physical mouse and keyboard.
    /// </summary>
    RemoteWorker = 3,
}

public sealed record InputCapabilities(
    InputExecutionMode Mode,
    bool RequiresForegroundFocus,
    bool RequiresMouseForegroundFocus,
    bool OccupiesPhysicalMouse,
    bool OccupiesPhysicalKeyboard,
    bool SupportsBackgroundKeyboard,
    bool SupportsBackgroundMouse,
    bool SupportsCursorRestore,
    string SummaryZh,
    string SummaryEn)
{
    public static InputCapabilities Virtual { get; } = new(
        Mode: InputExecutionMode.BackgroundMessage,
        RequiresForegroundFocus: false,
        RequiresMouseForegroundFocus: false,
        OccupiesPhysicalMouse: false,
        OccupiesPhysicalKeyboard: false,
        SupportsBackgroundKeyboard: true,
        SupportsBackgroundMouse: true,
        SupportsCursorRestore: false,
        SummaryZh: "虚拟/离线模拟输入后端（不接触系统键鼠）",
        SummaryEn: "Virtual/offline simulation backend (zero OS input)");

    public static InputCapabilities Foreground(bool restoreCursor) => new(
        Mode: InputExecutionMode.ForegroundShared,
        RequiresForegroundFocus: true,
        RequiresMouseForegroundFocus: true,
        OccupiesPhysicalMouse: true,
        OccupiesPhysicalKeyboard: true,
        SupportsBackgroundKeyboard: false,
        SupportsBackgroundMouse: false,
        SupportsCursorRestore: restoreCursor,
        SummaryZh: restoreCursor
            ? "前台协作模式（SendInput + 自动让权 + 点击后还原光标）"
            : "前台共享模式（SendInput + 手动移动鼠标自动让权）",
        SummaryEn: restoreCursor
            ? "Foreground cooperative SendInput with user yield and cursor restore"
            : "Foreground shared SendInput with automatic user-mouse yield");

    public static InputCapabilities BackgroundMsg { get; } = new(
        Mode: InputExecutionMode.BackgroundMessage,
        RequiresForegroundFocus: false,
        RequiresMouseForegroundFocus: false,
        OccupiesPhysicalMouse: false,
        OccupiesPhysicalKeyboard: false,
        SupportsBackgroundKeyboard: true,
        SupportsBackgroundMouse: false,
        SupportsCursorRestore: false,
        SummaryZh: "纯后台窗口消息模式（PostMessage，不抢焦点不占键鼠；实测 PoE2 支持后台按键，后台世界鼠标受游戏客户端限制）",
        SummaryEn: "Background Win32 PostMessage (zero focus steal/input hijack; PoE2 supports background keys, client gates unfocused world mouse)");

    public static InputCapabilities Hybrid(bool restoreCursor) => new(
        Mode: InputExecutionMode.HybridBackgroundKeys,
        RequiresForegroundFocus: false,
        RequiresMouseForegroundFocus: true,
        OccupiesPhysicalMouse: true,
        OccupiesPhysicalKeyboard: false,
        SupportsBackgroundKeyboard: true,
        SupportsBackgroundMouse: false,
        SupportsCursorRestore: restoreCursor,
        SummaryZh: "混合模式（按键走后台 PostMessage 零占用，仅鼠标瞄准/点击按需前台协作并自动让权）",
        SummaryEn: "Hybrid mode (background PostMessage keys with zero keyboard hijack; cooperative foreground mouse only when needed)");

    public static InputCapabilities Remote(string endpoint) => new(
        Mode: InputExecutionMode.RemoteWorker,
        RequiresForegroundFocus: false,
        RequiresMouseForegroundFocus: false,
        OccupiesPhysicalMouse: false,
        OccupiesPhysicalKeyboard: false,
        SupportsBackgroundKeyboard: true,
        SupportsBackgroundMouse: true,
        SupportsCursorRestore: false,
        SummaryZh: $"远程隔离会话 Worker（{endpoint}，宿主机物理键鼠 0% 占用）",
        SummaryEn: $"Remote isolated-session worker ({endpoint}, 0% host mouse/keyboard occupation)");

    public bool RequiresFocusFor(bool needsMouse)
        => needsMouse ? (RequiresForegroundFocus || RequiresMouseForegroundFocus) : RequiresForegroundFocus;
}

public sealed record InputExecutionOptions(
    InputExecutionMode Mode = InputExecutionMode.HybridBackgroundKeys,
    bool AutoFocusOnStart = true,
    bool RestoreCursorAfterClick = true,
    string RemoteEndpoint = "http://127.0.0.1:7788",
    string RemoteToken = "",
    bool AutoRefocusOnLoss = true);

/// <summary>
/// Foreground SendInput driver with optional instant cursor save-and-restore around clicks so
/// discrete script actions do not permanently yank the user's pointer away.
/// </summary>
public sealed class ForegroundNativeInput : IScriptInput
{
    public bool RestoreCursorAfterClick { get; set; } = true;

    public InputCapabilities Capabilities => InputCapabilities.Foreground(RestoreCursorAfterClick);

    public void KeyDown(ushort vk) => SendInputNative.KeyDown(vk);

    public void KeyUp(ushort vk) => SendInputNative.KeyUp(vk);

    public void Tap(ushort vk, int holdMs, CancellationToken ct) => SendInputNative.Tap(vk, holdMs, ct);

    public void MouseMove(int screenX, int screenY) => SendInputNative.MouseMove(screenX, screenY);

    public void MouseDown(MouseButton button) => SendInputNative.MouseDown(button);

    public void MouseUp(MouseButton button) => SendInputNative.MouseUp(button);

    public void MouseClick(int screenX, int screenY, MouseButton button, int holdMs, CancellationToken ct)
    {
        int origX = 0, origY = 0;
        var saved = RestoreCursorAfterClick && SendInputNative.TryGetCursorPos(out origX, out origY);

        SendInputNative.MouseClick(screenX, screenY, button, holdMs, ct);

        if (saved && !ct.IsCancellationRequested)
        {
            SendInputNative.SetCursorPos(origX, origY);
            SendInputNative.UserYield.RecordBotCursorMove(origX, origY, DateTime.UtcNow);
        }
    }

    public void ReleaseAll() => SendInputNative.ReleaseAll();
}

/// <summary>
/// Pure Win32 <c>PostMessage</c> input backend targeting the game window handle directly without
/// stealing OS foreground focus or moving the physical desktop mouse cursor.
/// </summary>
public sealed class WindowMessageScriptInput : IScriptInput
{
    private const uint WM_KEYDOWN = 0x0100;
    private const uint WM_KEYUP = 0x0101;
    private const uint WM_MOUSEMOVE = 0x0200;
    private const uint WM_LBUTTONDOWN = 0x0201;
    private const uint WM_LBUTTONUP = 0x0202;
    private const uint WM_RBUTTONDOWN = 0x0204;
    private const uint WM_RBUTTONUP = 0x0205;
    private const uint WM_MBUTTONDOWN = 0x0207;
    private const uint WM_MBUTTONUP = 0x0208;
    private const uint MAPVK_VK_TO_VSC = 0;

    private const int MK_LBUTTON = 0x0001;
    private const int MK_RBUTTON = 0x0002;
    private const int MK_MBUTTON = 0x0010;

    private readonly Func<nint> _getHwnd;
    private readonly Func<nint, uint, nint, nint, bool> _postMessage;
    private readonly Func<nint, int, int, (int ClientX, int ClientY)> _screenToClient;
    private readonly object _stateLock = new();
    private readonly HashSet<ushort> _heldKeys = new();
    private readonly HashSet<MouseButton> _heldButtons = new();
    private int _lastClientX;
    private int _lastClientY;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKeyW(uint uCode, uint uMapType);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ScreenToClient(nint hWnd, ref SendInputNative.POINT lpPoint);

    public WindowMessageScriptInput(
        Func<nint> getHwnd,
        Func<nint, uint, nint, nint, bool>? postMessage = null,
        Func<nint, int, int, (int ClientX, int ClientY)>? screenToClient = null)
    {
        _getHwnd = getHwnd ?? throw new ArgumentNullException(nameof(getHwnd));
        _postMessage = postMessage ?? PostMessageW;
        _screenToClient = screenToClient ?? DefaultScreenToClient;
    }

    public InputCapabilities Capabilities => InputCapabilities.BackgroundMsg;

    public void KeyDown(ushort vk)
    {
        var hwnd = _getHwnd();
        if (hwnd == 0) return;
        _postMessage(hwnd, WM_KEYDOWN, (nint)vk, BuildKeyLParam(vk, isKeyUp: false));
        lock (_stateLock) _heldKeys.Add(vk);
    }

    public void KeyUp(ushort vk)
    {
        var hwnd = _getHwnd();
        if (hwnd == 0) return;
        _postMessage(hwnd, WM_KEYUP, (nint)vk, BuildKeyLParam(vk, isKeyUp: true));
        lock (_stateLock) _heldKeys.Remove(vk);
    }

    public void Tap(ushort vk, int holdMs, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        KeyDown(vk);
        try
        {
            if (holdMs > 0)
            {
                if (ct.CanBeCanceled) ct.WaitHandle.WaitOne(holdMs);
                else Thread.Sleep(holdMs);
            }
        }
        finally
        {
            KeyUp(vk);
        }
    }

    public void MouseMove(int screenX, int screenY)
    {
        var hwnd = _getHwnd();
        if (hwnd == 0) return;
        var (cx, cy) = _screenToClient(hwnd, screenX, screenY);
        int wParam;
        lock (_stateLock)
        {
            _lastClientX = cx;
            _lastClientY = cy;
            wParam = BuildMouseWParam(_heldButtons);
        }
        _postMessage(hwnd, WM_MOUSEMOVE, (nint)wParam, MakePosLParam(cx, cy));
    }

    public void MouseDown(MouseButton button)
    {
        var hwnd = _getHwnd();
        if (hwnd == 0) return;
        int cx, cy, wParam;
        lock (_stateLock)
        {
            _heldButtons.Add(button);
            cx = _lastClientX;
            cy = _lastClientY;
            wParam = BuildMouseWParam(_heldButtons);
        }
        var msg = button switch
        {
            MouseButton.Right => WM_RBUTTONDOWN,
            MouseButton.Middle => WM_MBUTTONDOWN,
            _ => WM_LBUTTONDOWN,
        };
        _postMessage(hwnd, msg, (nint)wParam, MakePosLParam(cx, cy));
    }

    public void MouseUp(MouseButton button)
    {
        var hwnd = _getHwnd();
        if (hwnd == 0) return;
        int cx, cy, wParam;
        lock (_stateLock)
        {
            _heldButtons.Remove(button);
            cx = _lastClientX;
            cy = _lastClientY;
            wParam = BuildMouseWParam(_heldButtons);
        }
        var msg = button switch
        {
            MouseButton.Right => WM_RBUTTONUP,
            MouseButton.Middle => WM_MBUTTONUP,
            _ => WM_LBUTTONUP,
        };
        _postMessage(hwnd, msg, (nint)wParam, MakePosLParam(cx, cy));
    }

    public void MouseClick(int screenX, int screenY, MouseButton button, int holdMs, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        MouseMove(screenX, screenY);
        if (ct.CanBeCanceled) ct.WaitHandle.WaitOne(12);
        else Thread.Sleep(12);
        MouseDown(button);
        try
        {
            if (holdMs > 0)
            {
                if (ct.CanBeCanceled) ct.WaitHandle.WaitOne(holdMs);
                else Thread.Sleep(holdMs);
            }
        }
        finally
        {
            MouseUp(button);
        }
    }

    public void ReleaseAll()
    {
        ushort[] keys;
        MouseButton[] buttons;
        lock (_stateLock)
        {
            keys = [.. _heldKeys];
            buttons = [.. _heldButtons];
        }
        foreach (var k in keys) KeyUp(k);
        foreach (var b in buttons) MouseUp(b);
    }

    internal static nint BuildKeyLParam(ushort vk, bool isKeyUp)
    {
        var scan = MapVirtualKeyW(vk, MAPVK_VK_TO_VSC) & 0xFFu;
        uint lp = 1u | (scan << 16);
        if (IsExtendedKey(vk)) lp |= 1u << 24;
        if (isKeyUp) lp |= (1u << 30) | (1u << 31);
        return (nint)unchecked((int)lp);
    }

    internal static nint MakePosLParam(int clientX, int clientY)
        => (nint)((clientY << 16) | (clientX & 0xFFFF));

    private static int BuildMouseWParam(HashSet<MouseButton> held)
    {
        int flags = 0;
        if (held.Contains(MouseButton.Left)) flags |= MK_LBUTTON;
        if (held.Contains(MouseButton.Right)) flags |= MK_RBUTTON;
        if (held.Contains(MouseButton.Middle)) flags |= MK_MBUTTON;
        return flags;
    }

    private static (int ClientX, int ClientY) DefaultScreenToClient(nint hwnd, int screenX, int screenY)
    {
        var pt = new SendInputNative.POINT { X = screenX, Y = screenY };
        return ScreenToClient(hwnd, ref pt) ? (pt.X, pt.Y) : (screenX, screenY);
    }

    private static bool IsExtendedKey(ushort vk) => vk is
        0x21 or 0x22 or 0x23 or 0x24 or
        0x25 or 0x26 or 0x27 or 0x28 or
        0x2D or 0x2E or
        0xA1 or 0xA3 or 0xA5;
}

/// <summary>
/// Hybrid input driver: routes all keyboard actions through background <see cref="WindowMessageScriptInput"/>
/// (zero keyboard hijack, works unfocused on PoE2) while routing mouse operations through cooperative
/// <see cref="ForegroundNativeInput"/> with cursor save-and-restore.
/// </summary>
public sealed class HybridScriptInput : IScriptInput
{
    private readonly WindowMessageScriptInput _keyboardBackend;
    private readonly ForegroundNativeInput _mouseBackend;

    public HybridScriptInput(WindowMessageScriptInput keyboardBackend, ForegroundNativeInput mouseBackend)
    {
        _keyboardBackend = keyboardBackend ?? throw new ArgumentNullException(nameof(keyboardBackend));
        _mouseBackend = mouseBackend ?? throw new ArgumentNullException(nameof(mouseBackend));
    }

    public InputCapabilities Capabilities => InputCapabilities.Hybrid(_mouseBackend.RestoreCursorAfterClick);

    public void KeyDown(ushort vk) => _keyboardBackend.KeyDown(vk);
    public void KeyUp(ushort vk) => _keyboardBackend.KeyUp(vk);
    public void Tap(ushort vk, int holdMs, CancellationToken ct) => _keyboardBackend.Tap(vk, holdMs, ct);
    public void MouseMove(int screenX, int screenY) => _mouseBackend.MouseMove(screenX, screenY);
    public void MouseDown(MouseButton button) => _mouseBackend.MouseDown(button);
    public void MouseUp(MouseButton button) => _mouseBackend.MouseUp(button);
    public void MouseClick(int screenX, int screenY, MouseButton button, int holdMs, CancellationToken ct)
        => _mouseBackend.MouseClick(screenX, screenY, button, holdMs, ct);

    public void ReleaseAll()
    {
        _keyboardBackend.ReleaseAll();
        _mouseBackend.ReleaseAll();
    }
}

public sealed record RemoteInputCommand(
    string Op,
    ushort Vk = 0,
    int HoldMs = 35,
    int X = 0,
    int Y = 0,
    string Button = "Left");

/// <summary>
/// HTTP client transport that dispatches <see cref="IScriptInput"/> operations to a remote
/// <see cref="RemoteInputWorkerServer"/> running inside an isolated VM or secondary desktop session,
/// achieving 0% occupation of the host machine's physical mouse and keyboard.
/// </summary>
public sealed class RemoteWorkerScriptInput : IScriptInput, IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsClient;
    private readonly string _baseUrl;
    private readonly string _token;
    private long _sentCount;
    private long _errorCount;
    private string _lastError = "";

    public RemoteWorkerScriptInput(string endpoint, string token = "", HttpClient? httpClient = null)
    {
        _baseUrl = string.IsNullOrWhiteSpace(endpoint) ? "http://127.0.0.1:7788" : endpoint.Trim().TrimEnd('/');
        _token = token?.Trim() ?? "";
        _ownsClient = httpClient is null;
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
    }

    public string Endpoint => _baseUrl;
    public long SentCount => Interlocked.Read(ref _sentCount);
    public long ErrorCount => Interlocked.Read(ref _errorCount);
    public string LastError => Volatile.Read(ref _lastError);

    public InputCapabilities Capabilities => InputCapabilities.Remote(_baseUrl);

    public void KeyDown(ushort vk) => Send(new RemoteInputCommand("keyDown", Vk: vk), CancellationToken.None);
    public void KeyUp(ushort vk) => Send(new RemoteInputCommand("keyUp", Vk: vk), CancellationToken.None);
    public void Tap(ushort vk, int holdMs, CancellationToken ct) => Send(new RemoteInputCommand("tap", Vk: vk, HoldMs: holdMs), ct);
    public void MouseMove(int screenX, int screenY) => Send(new RemoteInputCommand("mouseMove", X: screenX, Y: screenY), CancellationToken.None);
    public void MouseDown(MouseButton button) => Send(new RemoteInputCommand("mouseDown", Button: button.ToString()), CancellationToken.None);
    public void MouseUp(MouseButton button) => Send(new RemoteInputCommand("mouseUp", Button: button.ToString()), CancellationToken.None);
    public void MouseClick(int screenX, int screenY, MouseButton button, int holdMs, CancellationToken ct)
        => Send(new RemoteInputCommand("mouseClick", X: screenX, Y: screenY, Button: button.ToString(), HoldMs: holdMs), ct);
    public void ReleaseAll() => Send(new RemoteInputCommand("releaseAll"), CancellationToken.None);

    public bool CheckHealth(out string detail)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{_baseUrl}/input/health");
            if (_token.Length > 0) req.Headers.TryAddWithoutValidation("X-Worker-Token", _token);
            using var resp = _http.Send(req);
            var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (resp.IsSuccessStatusCode)
            {
                detail = string.IsNullOrWhiteSpace(body) ? "ok" : body;
                Volatile.Write(ref _lastError, "");
                return true;
            }
            detail = $"HTTP {(int)resp.StatusCode}: {body}";
            Volatile.Write(ref _lastError, detail);
            return false;
        }
        catch (Exception ex)
        {
            detail = ex.Message;
            Volatile.Write(ref _lastError, detail);
            return false;
        }
    }

    private void Send(RemoteInputCommand cmd, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{_baseUrl}/input/action")
            {
                Content = JsonContent.Create(cmd),
            };
            if (_token.Length > 0) req.Headers.TryAddWithoutValidation("X-Worker-Token", _token);
            using var resp = _http.Send(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                Interlocked.Increment(ref _errorCount);
                Volatile.Write(ref _lastError, $"HTTP {(int)resp.StatusCode} on {cmd.Op}");
                return;
            }
            Interlocked.Increment(ref _sentCount);
            Volatile.Write(ref _lastError, "");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref _errorCount);
            Volatile.Write(ref _lastError, ex.Message);
        }
    }

    public void Dispose()
    {
        if (_ownsClient) _http.Dispose();
    }
}

/// <summary>
/// Lightweight HTTP worker hosted via <c>Overlay.exe --input-worker --port 7788</c> inside an
/// isolated VM or secondary desktop session. Executes incoming <see cref="RemoteInputCommand"/>
/// payloads against the local session's <see cref="IScriptInput"/> backend.
/// </summary>
public sealed class RemoteInputWorkerServer : IDisposable
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private readonly HttpListener _listener = new();
    private readonly IScriptInput _executor;
    private readonly string _token;
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread _thread;
    private long _handledCount;

    public string Prefix { get; }
    public long HandledCount => Interlocked.Read(ref _handledCount);

    public RemoteInputWorkerServer(string prefix, IScriptInput executor, string token = "")
    {
        Prefix = prefix.EndsWith('/') ? prefix : prefix + "/";
        _executor = executor ?? throw new ArgumentNullException(nameof(executor));
        _token = token?.Trim() ?? "";
        _listener.Prefixes.Add(Prefix);
        _listener.Start();
        _thread = new Thread(AcceptLoop) { IsBackground = true, Name = "RemoteInputWorker" };
        _thread.Start();
    }

    private void AcceptLoop()
    {
        while (!_cts.IsCancellationRequested && _listener.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = _listener.GetContext(); }
            catch { break; }

            try
            {
                HandleRequest(ctx);
            }
            catch
            {
                try { ctx.Response.StatusCode = 500; ctx.Response.Close(); } catch { }
            }
        }
    }

    private void HandleRequest(HttpListenerContext ctx)
    {
        if (_token.Length > 0)
        {
            var supplied = ctx.Request.Headers["X-Worker-Token"] ?? "";
            if (!string.Equals(supplied, _token, StringComparison.Ordinal))
            {
                WriteJson(ctx.Response, 401, new { ok = false, error = "unauthorized" });
                return;
            }
        }

        var path = ctx.Request.Url?.AbsolutePath ?? "";
        if (string.Equals(path, "/input/health", StringComparison.OrdinalIgnoreCase))
        {
            WriteJson(ctx.Response, 200, new
            {
                ok = true,
                handled = HandledCount,
                mode = _executor.Capabilities.Mode.ToString(),
            });
            return;
        }

        if (string.Equals(path, "/input/action", StringComparison.OrdinalIgnoreCase) && ctx.Request.HttpMethod == "POST")
        {
            using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
            var body = reader.ReadToEnd();
            var cmd = JsonSerializer.Deserialize<RemoteInputCommand>(body, JsonOpts);
            if (cmd is null || string.IsNullOrWhiteSpace(cmd.Op))
            {
                WriteJson(ctx.Response, 400, new { ok = false, error = "invalid_command" });
                return;
            }

            Dispatch(cmd);
            Interlocked.Increment(ref _handledCount);
            WriteJson(ctx.Response, 200, new { ok = true, op = cmd.Op, handled = HandledCount });
            return;
        }

        WriteJson(ctx.Response, 404, new { ok = false, error = "not_found" });
    }

    private void Dispatch(RemoteInputCommand cmd)
    {
        var btn = ParseMouseButton(cmd.Button);
        switch (cmd.Op.Trim().ToLowerInvariant())
        {
            case "keydown":    _executor.KeyDown(cmd.Vk); break;
            case "keyup":      _executor.KeyUp(cmd.Vk); break;
            case "tap":        _executor.Tap(cmd.Vk, cmd.HoldMs, _cts.Token); break;
            case "mousemove":  _executor.MouseMove(cmd.X, cmd.Y); break;
            case "mousedown":  _executor.MouseDown(btn); break;
            case "mouseup":    _executor.MouseUp(btn); break;
            case "mouseclick": _executor.MouseClick(cmd.X, cmd.Y, btn, cmd.HoldMs, _cts.Token); break;
            case "releaseall": _executor.ReleaseAll(); break;
        }
    }

    private static MouseButton ParseMouseButton(string? s) => (s ?? "").Trim().ToLowerInvariant() switch
    {
        "right" or "rmb" => MouseButton.Right,
        "middle" or "mmb" => MouseButton.Middle,
        _ => MouseButton.Left,
    };

    private static void WriteJson(HttpListenerResponse resp, int status, object payload)
    {
        resp.StatusCode = status;
        resp.ContentType = "application/json; charset=utf-8";
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
        resp.ContentLength64 = bytes.Length;
        resp.OutputStream.Write(bytes, 0, bytes.Length);
        resp.Close();
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener.Stop(); } catch { }
        try { _listener.Close(); } catch { }
        _thread.Join(500);
        _cts.Dispose();
    }
}

/// <summary>
/// Thread-safe, hot-swappable input router held by <see cref="RadarApp"/> inside <see cref="InputArbiter"/>.
/// Allows switching between <see cref="InputExecutionMode"/> backends at runtime without restarting the overlay.
/// </summary>
public sealed class SwappableScriptInput : IScriptInput, IDisposable
{
    private readonly Func<nint> _getHwnd;
    private readonly ForegroundNativeInput _foreground = new();
    private readonly WindowMessageScriptInput _bgMessage;
    private readonly HybridScriptInput _hybrid;
    private readonly object _swapLock = new();

    private RemoteWorkerScriptInput? _remote;
    private IScriptInput _active;
    private InputExecutionOptions _options = new();

    public SwappableScriptInput(Func<nint> getHwnd, InputExecutionOptions? initialOptions = null)
    {
        _getHwnd = getHwnd ?? throw new ArgumentNullException(nameof(getHwnd));
        _bgMessage = new WindowMessageScriptInput(_getHwnd);
        _hybrid = new HybridScriptInput(_bgMessage, _foreground);
        _active = _hybrid;
        Configure(initialOptions ?? new InputExecutionOptions());
    }

    public InputExecutionOptions Options
    {
        get { lock (_swapLock) return _options; }
    }

    public InputExecutionMode Mode => Options.Mode;

    public InputCapabilities Capabilities => Volatile.Read(ref _active).Capabilities;

    public bool AutoFocusOnStart => Options.AutoFocusOnStart;
    public bool AutoRefocusOnLoss => Options.AutoRefocusOnLoss;

    public void Configure(InputExecutionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        RemoteWorkerScriptInput? oldRemote = null;
        IScriptInput previous;

        lock (_swapLock)
        {
            previous = _active;
            _foreground.RestoreCursorAfterClick = options.RestoreCursorAfterClick;
            _options = options;

            switch (options.Mode)
            {
                case InputExecutionMode.ForegroundShared:
                    _active = _foreground;
                    break;
                case InputExecutionMode.BackgroundMessage:
                    _active = _bgMessage;
                    break;
                case InputExecutionMode.RemoteWorker:
                    var ep = string.IsNullOrWhiteSpace(options.RemoteEndpoint) ? "http://127.0.0.1:7788" : options.RemoteEndpoint.Trim();
                    if (_remote is null
                        || !string.Equals(_remote.Endpoint, ep.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
                    {
                        oldRemote = _remote;
                        _remote = new RemoteWorkerScriptInput(ep, options.RemoteToken);
                    }
                    _active = _remote;
                    break;
                case InputExecutionMode.HybridBackgroundKeys:
                default:
                    _active = _hybrid;
                    break;
            }
        }

        if (!ReferenceEquals(previous, Volatile.Read(ref _active)))
        {
            try { previous.ReleaseAll(); } catch { }
        }
        oldRemote?.Dispose();
    }

    public object GetStatusSnapshot()
    {
        var opts = Options;
        var caps = Capabilities;
        var remote = _remote;
        var remoteHealthy = false;
        var remoteDetail = "";
        if (opts.Mode == InputExecutionMode.RemoteWorker && remote is not null)
            remoteHealthy = remote.CheckHealth(out remoteDetail);

        return new
        {
            mode = opts.Mode.ToString(),
            autoFocusOnStart = opts.AutoFocusOnStart,
            restoreCursorAfterClick = opts.RestoreCursorAfterClick,
            remoteEndpoint = opts.RemoteEndpoint,
            hasRemoteToken = !string.IsNullOrWhiteSpace(opts.RemoteToken),
            remoteHealthy,
            remoteDetail,
            remoteSent = remote?.SentCount ?? 0,
            remoteErrors = remote?.ErrorCount ?? 0,
            hasGameWindow = _getHwnd() != 0,
            capabilities = new
            {
                requiresForegroundFocus = caps.RequiresForegroundFocus,
                requiresMouseForegroundFocus = caps.RequiresMouseForegroundFocus,
                occupiesPhysicalMouse = caps.OccupiesPhysicalMouse,
                occupiesPhysicalKeyboard = caps.OccupiesPhysicalKeyboard,
                supportsBackgroundKeyboard = caps.SupportsBackgroundKeyboard,
                supportsBackgroundMouse = caps.SupportsBackgroundMouse,
                supportsCursorRestore = caps.SupportsCursorRestore,
                summaryZh = caps.SummaryZh,
                summaryEn = caps.SummaryEn,
            },
        };
    }

    public void KeyDown(ushort vk) => Volatile.Read(ref _active).KeyDown(vk);
    public void KeyUp(ushort vk) => Volatile.Read(ref _active).KeyUp(vk);
    public void Tap(ushort vk, int holdMs, CancellationToken ct) => Volatile.Read(ref _active).Tap(vk, holdMs, ct);
    public void MouseMove(int screenX, int screenY) => Volatile.Read(ref _active).MouseMove(screenX, screenY);
    public void MouseDown(MouseButton button) => Volatile.Read(ref _active).MouseDown(button);
    public void MouseUp(MouseButton button) => Volatile.Read(ref _active).MouseUp(button);
    public void MouseClick(int screenX, int screenY, MouseButton button, int holdMs, CancellationToken ct)
        => Volatile.Read(ref _active).MouseClick(screenX, screenY, button, holdMs, ct);

    public void ReleaseAll()
    {
        Volatile.Read(ref _active).ReleaseAll();
        _bgMessage.ReleaseAll();
    }

    public void Dispose()
    {
        try { ReleaseAll(); } catch { }
        lock (_swapLock)
        {
            _remote?.Dispose();
            _remote = null;
        }
    }
}
