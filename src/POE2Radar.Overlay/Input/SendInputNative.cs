using System.Runtime.InteropServices;

namespace POE2Radar.Overlay.Input;

public enum MouseButton
{
    Left,
    Right,
    Middle,
}

/// <summary>
/// Reliable Win32 <c>SendInput</c> keyboard &amp; mouse automation layer.
/// Sends scancode-backed keystrokes with a real hold duration between DOWN and UP so frame-polled
/// games (like PoE2) never drop events, tracks held keys/buttons for guaranteed <see cref="ReleaseAll"/>
/// cleanup on stop/exit, and provides multi-monitor absolute mouse positioning.
/// </summary>
internal static class SendInputNative
{
    private const uint INPUT_MOUSE = 0;
    private const uint INPUT_KEYBOARD = 1;

    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_UNICODE = 0x0004;
    private const uint KEYEVENTF_SCANCODE = 0x0008;
    private const uint MAPVK_VK_TO_VSC = 0;

    private const int SW_RESTORE = 9;
    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
    private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
    private const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;
    private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;

    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;

    private static readonly object StateLock = new();
    private static readonly HashSet<ushort> HeldKeys = new();
    private static readonly HashSet<MouseButton> HeldButtons = new();
    private static readonly SemaphoreSlim AsyncTapGate = new(1, 1);

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public nint dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public nint dwExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit, Size = 32)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint uCode, uint uMapType);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    public static extern bool ClientToScreen(nint hWnd, ref POINT lpPoint);

    [DllImport("user32.dll")]
    public static extern bool GetClientRect(nint hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    public static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    public static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetCursorPos(int X, int Y);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(nint hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("user32.dll")]
    private static extern void SwitchToThisWindow(nint hWnd, bool fAltTab);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    public static extern bool IsIconic(nint hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern int GetWindowLong(nint hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool AdjustWindowRectEx(
        ref RECT lpRect,
        uint dwStyle,
        [MarshalAs(UnmanagedType.Bool)] bool bMenu,
        uint dwExStyle);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetWindowPos(
        nint hWnd,
        nint hWndInsertAfter,
        int X,
        int Y,
        int cx,
        int cy,
        uint uFlags);

    public static bool FocusWindow(nint hwnd)
    {
        if (hwnd == 0) return false;
        if (GetForegroundWindow() == hwnd) return true;
        if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);
        if (SetForegroundWindow(hwnd) && GetForegroundWindow() == hwnd)
            return true;

        var fg = GetForegroundWindow();
        var curTid = GetCurrentThreadId();
        var fgTid = fg != 0 ? GetWindowThreadProcessId(fg, out _) : 0u;
        var tgtTid = GetWindowThreadProcessId(hwnd, out _);
        var attachedFg = fgTid != 0 && fgTid != curTid && AttachThreadInput(curTid, fgTid, true);
        var attachedTgt = tgtTid != 0 && tgtTid != curTid && tgtTid != fgTid && AttachThreadInput(curTid, tgtTid, true);
        try
        {
            BringWindowToTop(hwnd);
            ShowWindow(hwnd, IsIconic(hwnd) ? SW_RESTORE : 5 /* SW_SHOW */);
            SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attachedTgt) AttachThreadInput(curTid, tgtTid, false);
            if (attachedFg) AttachThreadInput(curTid, fgTid, false);
        }

        if (GetForegroundWindow() == hwnd)
            return true;

        // When GetForegroundWindow() == 0 (e.g. desktop/taskbar active), SwitchToThisWindow reliably activates the target.
        SwitchToThisWindow(hwnd, true);
        SetForegroundWindow(hwnd);
        return GetForegroundWindow() == hwnd;
    }

    public static bool ResizeClientWindow(nint hwnd, int clientWidth, int clientHeight)
    {
        if (hwnd == 0 || clientWidth < 320 || clientHeight < 240) return false;
        if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);

        var style = unchecked((uint)GetWindowLong(hwnd, GWL_STYLE));
        var exStyle = unchecked((uint)GetWindowLong(hwnd, GWL_EXSTYLE));
        var rect = new RECT { Left = 0, Top = 0, Right = clientWidth, Bottom = clientHeight };
        if (!AdjustWindowRectEx(ref rect, style, false, exStyle))
            return false;

        var outerW = rect.Right - rect.Left;
        var outerH = rect.Bottom - rect.Top;
        if (outerW <= 0 || outerH <= 0)
            return false;

        return SetWindowPos(hwnd, 0, 0, 0, outerW, outerH, SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    public static bool IsKeyDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    public static bool TryGetCursorPos(out int x, out int y)
    {
        if (GetCursorPos(out var pt))
        {
            x = pt.X;
            y = pt.Y;
            return true;
        }
        x = y = 0;
        return false;
    }

    public static bool IsButtonHeldByBot(MouseButton button)
    {
        lock (StateLock) return HeldButtons.Contains(button);
    }

    /// <summary>
    /// Global user-mouse takeover yield tracker so moving the mouse, clicking, or holding Alt
    /// immediately pauses bot mouse hijacking and hands smooth control back to the user.
    /// </summary>
    public static UserInputYieldTracker UserYield { get; } = new();

    public static bool CheckUserMouseYield(DateTime nowUtc, out bool newlyTriggered, out int remainingMs)
    {
        newlyTriggered = false;
        remainingMs = 0;
        if (!UserYield.Enabled) return false;

        TryGetCursorPos(out var cx, out var cy);
        var userLmb = IsKeyDown(0x01) && !IsButtonHeldByBot(MouseButton.Left);
        var userRmb = IsKeyDown(0x02) && !IsButtonHeldByBot(MouseButton.Right);
        var altHeld = IsKeyDown(0x12); // VK_MENU (Alt)
        return UserYield.Evaluate(cx, cy, userLmb, userRmb, altHeld, nowUtc, out newlyTriggered, out remainingMs);
    }

    public static bool IsUserMouseYielding(DateTime nowUtc)
        => CheckUserMouseYield(nowUtc, out _, out _);

    /// <summary>Get the game client rectangle in desktop screen coordinates.</summary>
    public static bool TryGetClientScreenRect(nint hwnd, out int x, out int y, out int width, out int height)
    {
        x = y = width = height = 0;
        if (hwnd == 0 || !GetClientRect(hwnd, out var rc)) return false;
        var pt = new POINT { X = 0, Y = 0 };
        if (!ClientToScreen(hwnd, ref pt)) return false;
        x = pt.X;
        y = pt.Y;
        width = rc.Right - rc.Left;
        height = rc.Bottom - rc.Top;
        return width > 0 && height > 0;
    }

    public static void KeyDown(ushort vk)
    {
        var scan = (ushort)MapVirtualKey(vk, MAPVK_VK_TO_VSC);
        var flags = scan != 0 ? KEYEVENTF_SCANCODE : 0u;
        if (IsExtendedKey(vk)) flags |= KEYEVENTF_EXTENDEDKEY;

        var inputs = new INPUT[1];
        inputs[0].type = INPUT_KEYBOARD;
        inputs[0].U.ki = new KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags };
        SendInput(1, inputs, Marshal.SizeOf<INPUT>());

        lock (StateLock) HeldKeys.Add(vk);
    }

    public static void KeyUp(ushort vk)
    {
        var scan = (ushort)MapVirtualKey(vk, MAPVK_VK_TO_VSC);
        var flags = (scan != 0 ? KEYEVENTF_SCANCODE : 0u) | KEYEVENTF_KEYUP;
        if (IsExtendedKey(vk)) flags |= KEYEVENTF_EXTENDEDKEY;

        var inputs = new INPUT[1];
        inputs[0].type = INPUT_KEYBOARD;
        inputs[0].U.ki = new KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags };
        SendInput(1, inputs, Marshal.SizeOf<INPUT>());

        lock (StateLock) HeldKeys.Remove(vk);
    }

    /// <summary>Blocking press-hold-release keystroke (use from script/worker threads).</summary>
    public static void Tap(ushort vk, int holdMs = 35, CancellationToken ct = default)
    {
        KeyDown(vk);
        try
        {
            WaitInterruptible(holdMs, ct);
        }
        finally
        {
            KeyUp(vk);
        }
    }

    /// <summary>
    /// Send a single Unicode character using <c>KEYEVENTF_UNICODE</c> (IME- and keyboard-layout-independent).
    /// </summary>
    public static void TypeUnicodeChar(char ch, int holdMs = 15, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var down = new INPUT[1];
        down[0].type = INPUT_KEYBOARD;
        down[0].U.ki = new KEYBDINPUT
        {
            wVk = 0,
            wScan = ch,
            dwFlags = KEYEVENTF_UNICODE,
        };

        var up = new INPUT[1];
        up[0].type = INPUT_KEYBOARD;
        up[0].U.ki = new KEYBDINPUT
        {
            wVk = 0,
            wScan = ch,
            dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP,
        };

        SendInput(1, down, Marshal.SizeOf<INPUT>());
        try
        {
            WaitInterruptible(holdMs, ct);
        }
        finally
        {
            SendInput(1, up, Marshal.SizeOf<INPUT>());
        }
    }

    /// <summary>
    /// Type an arbitrary Unicode string character-by-character with an inter-character delay.
    /// </summary>
    public static void TypeText(string text, int charDelayMs = 25, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(text)) return;

        for (var i = 0; i < text.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            TypeUnicodeChar(text[i], holdMs: 15, ct: ct);

            if (charDelayMs > 0 && i + 1 < text.Length)
            {
                WaitInterruptible(charDelayMs, ct);
                ct.ThrowIfCancellationRequested();
            }
        }
    }

    /// <summary>
    /// Type an arbitrary Unicode string in atomic batches of up to 32 characters per <c>SendInput</c> call
    /// without per-character timer sleeps.
    /// </summary>
    public static void TypeTextFast(string text, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(text)) return;

        const int maxBatchChars = 32;
        var inputSize = Marshal.SizeOf<INPUT>();

        for (var offset = 0; offset < text.Length; offset += maxBatchChars)
        {
            ct.ThrowIfCancellationRequested();
            var count = Math.Min(maxBatchChars, text.Length - offset);
            var inputs = new INPUT[count * 2];

            for (var i = 0; i < count; i++)
            {
                var ch = text[offset + i];
                var idx = i * 2;

                inputs[idx].type = INPUT_KEYBOARD;
                inputs[idx].U.ki = new KEYBDINPUT
                {
                    wVk = 0,
                    wScan = ch,
                    dwFlags = KEYEVENTF_UNICODE,
                };

                inputs[idx + 1].type = INPUT_KEYBOARD;
                inputs[idx + 1].U.ki = new KEYBDINPUT
                {
                    wVk = 0,
                    wScan = ch,
                    dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP,
                };
            }

            SendInput((uint)inputs.Length, inputs, inputSize);
        }
    }

    /// <summary>
    /// Select all (<c>Ctrl+A</c>) and press <c>Backspace</c> to reliably clear pre-filled input fields.
    /// </summary>
    public static void SelectAllAndClear(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        KeyDown(0xA2); // VK_LCONTROL
        try
        {
            WaitInterruptible(10, ct);
            Tap(0x41, holdMs: 15, ct: ct); // 'A'
            WaitInterruptible(10, ct);
        }
        finally
        {
            KeyUp(0xA2);
        }

        ct.ThrowIfCancellationRequested();
        WaitInterruptible(15, ct);
        Tap(0x08, holdMs: 15, ct: ct); // VK_BACK
    }

    private static void WaitInterruptible(int ms, CancellationToken ct)
    {
        if (ms <= 0) return;
        if (ct.CanBeCanceled) ct.WaitHandle.WaitOne(ms);
        else Thread.Sleep(ms);
    }

    /// <summary>
    /// Non-blocking press-hold-release for the 144Hz render loop (AutoRuleEngine).
    /// Serialized via a semaphore so simultaneous rule triggers never drop or interleave badly.
    /// </summary>
    public static void TapAsync(ushort vk, int holdMs = 35)
    {
        _ = Task.Run(async () =>
        {
            await AsyncTapGate.WaitAsync().ConfigureAwait(false);
            try
            {
                KeyDown(vk);
                try { await Task.Delay(Math.Clamp(holdMs, 15, 250)).ConfigureAwait(false); }
                finally { KeyUp(vk); }
            }
            catch { }
            finally
            {
                AsyncTapGate.Release();
            }
        });
    }

    public static void MouseMove(int screenX, int screenY)
    {
        if (SetCursorPos(screenX, screenY))
        {
            var movePing = new INPUT[1];
            movePing[0].type = INPUT_MOUSE;
            movePing[0].U.mi = new MOUSEINPUT
            {
                dx = 0,
                dy = 0,
                dwFlags = MOUSEEVENTF_MOVE,
            };
            SendInput(1, movePing, Marshal.SizeOf<INPUT>());
            UserYield.RecordBotCursorMove(screenX, screenY, DateTime.UtcNow);
            return;
        }

        var vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
        var vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
        var vw = Math.Max(1, GetSystemMetrics(SM_CXVIRTUALSCREEN));
        var vh = Math.Max(1, GetSystemMetrics(SM_CYVIRTUALSCREEN));

        var normX = (int)Math.Round((screenX - vx) * 65535.0 / Math.Max(1, vw - 1));
        var normY = (int)Math.Round((screenY - vy) * 65535.0 / Math.Max(1, vh - 1));
        normX = Math.Clamp(normX, 0, 65535);
        normY = Math.Clamp(normY, 0, 65535);

        var inputs = new INPUT[1];
        inputs[0].type = INPUT_MOUSE;
        inputs[0].U.mi = new MOUSEINPUT
        {
            dx = normX,
            dy = normY,
            dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK,
        };
        SendInput(1, inputs, Marshal.SizeOf<INPUT>());
        UserYield.RecordBotCursorMove(screenX, screenY, DateTime.UtcNow);
    }

    public static void MouseDown(MouseButton button)
    {
        var flag = button switch
        {
            MouseButton.Right  => MOUSEEVENTF_RIGHTDOWN,
            MouseButton.Middle => MOUSEEVENTF_MIDDLEDOWN,
            _                  => MOUSEEVENTF_LEFTDOWN,
        };
        var inputs = new INPUT[1];
        inputs[0].type = INPUT_MOUSE;
        inputs[0].U.mi = new MOUSEINPUT { dwFlags = flag };
        SendInput(1, inputs, Marshal.SizeOf<INPUT>());

        lock (StateLock) HeldButtons.Add(button);
    }

    public static void MouseUp(MouseButton button)
    {
        var flag = button switch
        {
            MouseButton.Right  => MOUSEEVENTF_RIGHTUP,
            MouseButton.Middle => MOUSEEVENTF_MIDDLEUP,
            _                  => MOUSEEVENTF_LEFTUP,
        };
        var inputs = new INPUT[1];
        inputs[0].type = INPUT_MOUSE;
        inputs[0].U.mi = new MOUSEINPUT { dwFlags = flag };
        SendInput(1, inputs, Marshal.SizeOf<INPUT>());
        UserYield.RecordBotButtonRelease(button, DateTime.UtcNow);

        lock (StateLock) HeldButtons.Remove(button);
    }

    public static void MouseClick(int screenX, int screenY, MouseButton button = MouseButton.Left, int holdMs = 40, CancellationToken ct = default)
    {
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

    public static void MouseWheel(int delta)
    {
        const uint MOUSEEVENTF_WHEEL = 0x0800;
        var inputs = new INPUT[1];
        inputs[0].type = INPUT_MOUSE;
        inputs[0].U.mi = new MOUSEINPUT { mouseData = unchecked((uint)delta), dwFlags = MOUSEEVENTF_WHEEL };
        SendInput(1, inputs, Marshal.SizeOf<INPUT>());
    }

    /// <summary>Release every key and mouse button currently tracked as held down.</summary>
    public static void ReleaseAll()
    {
        ushort[] keys;
        MouseButton[] buttons;
        lock (StateLock)
        {
            keys = [.. HeldKeys];
            buttons = [.. HeldButtons];
        }
        foreach (var k in keys) KeyUp(k);
        foreach (var b in buttons) MouseUp(b);
    }

    /// <summary>
    /// Releases any orphaned OS-level virtual LMB/RMB down state left behind if a previous Overlay
    /// process was force-killed mid-click/hold, preventing perpetual [YIELD] pause on startup.
    /// </summary>
    public static void ReleaseStuckModifiersIfNotHeldByBot()
    {
        ReadOnlySpan<ushort> modifiers = [0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5];
        for (int i = 0; i < modifiers.Length; i++)
        {
            var vk = modifiers[i];
            bool tracked;
            lock (StateLock) tracked = HeldKeys.Contains(vk);
            if (!tracked && IsKeyDown(vk))
                KeyUp(vk);
        }
    }

    public static void ReleaseOrphanedMouseButtonsOnStartup()
    {
        if (IsKeyDown(0x01)) MouseUp(MouseButton.Left);
        if (IsKeyDown(0x02)) MouseUp(MouseButton.Right);
        ReadOnlySpan<ushort> modifiers = [0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5];
        for (int i = 0; i < modifiers.Length; i++)
        {
            if (IsKeyDown(modifiers[i]))
                KeyUp(modifiers[i]);
        }
    }

    /// <summary>Parse a human-readable key name ("Q", "1", "Space", "F1", "0x51") to a VK code.</summary>
    public static bool TryParseKey(string key, out ushort vk, out MouseButton? mouseButton)
    {
        vk = 0;
        mouseButton = null;
        if (string.IsNullOrWhiteSpace(key)) return false;
        var k = key.Trim().ToUpperInvariant();
        switch (k)
        {
            case "LMB": case "LEFT": case "MOUSE1":   mouseButton = MouseButton.Left; return true;
            case "RMB": case "RIGHT": case "MOUSE2":  mouseButton = MouseButton.Right; return true;
            case "MMB": case "MIDDLE": case "MOUSE3": mouseButton = MouseButton.Middle; return true;
            case "SPACE": case "SPACEBAR": vk = 0x20; return true;
            case "ESC": case "ESCAPE":     vk = 0x1B; return true;
            case "ENTER": case "RETURN":   vk = 0x0D; return true;
            case "TAB":                    vk = 0x09; return true;
            case "SHIFT": case "LSHIFT":   vk = 0xA0; return true;
            case "CTRL": case "LCTRL":     vk = 0xA2; return true;
            case "ALT": case "LALT":       vk = 0xA4; return true;
            case "BACKSPACE":              vk = 0x08; return true;
            case "UP":                     vk = 0x26; return true;
            case "DOWN":                   vk = 0x28; return true;
            case "LEFTARROW":              vk = 0x25; return true;
            case "RIGHTARROW":             vk = 0x27; return true;
        }
        if (k.Length == 1 && ((k[0] >= '0' && k[0] <= '9') || (k[0] >= 'A' && k[0] <= 'Z')))
        {
            vk = k[0];
            return true;
        }
        if (k.StartsWith('F') && int.TryParse(k[1..], out var fn) && fn is >= 1 and <= 12)
        {
            vk = (ushort)(0x6F + fn);
            return true;
        }
        if (k.StartsWith("0X") && ushort.TryParse(k[2..], System.Globalization.NumberStyles.HexNumber, null, out var hex))
        {
            vk = hex;
            return true;
        }
        if (ushort.TryParse(k, out var dec) && dec > 0)
        {
            vk = dec;
            return true;
        }
        return false;
    }

    private static bool IsExtendedKey(ushort vk) => vk is
        0x21 or 0x22 or 0x23 or 0x24 or // PageUp/Down, End, Home
        0x25 or 0x26 or 0x27 or 0x28 or // Arrows
        0x2D or 0x2E or                 // Insert, Delete
        0xA1 or 0xA3 or 0xA5;           // RShift, RCtrl, RAlt

    private const uint CfUnicodeText = 13;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(nint hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint GetClipboardData(uint uFormat);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetClipboardData(uint uFormat, nint hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint GlobalAlloc(uint uFlags, nuint dwBytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint GlobalFree(nint hMem);

    private const uint GmemMoveable = 0x0002;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint GlobalLock(nint hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalUnlock(nint hMem);

    /// <summary>
    /// MTA-safe Win32 clipboard clear (no STA apartment requirement). Used before PoE2's official
    /// Ctrl+C item-text copy so stale clipboard contents can never be misread as an item.
    /// </summary>
    public static bool TryClearClipboard()
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            if (OpenClipboard(0))
            {
                try
                {
                    return EmptyClipboard();
                }
                finally
                {
                    CloseClipboard();
                }
            }
            Thread.Sleep(8);
        }
        return false;
    }

    /// <summary>
    /// MTA-safe Win32 UTF-16 clipboard text read (used to inspect PoE2's Ctrl+C item tooltip copy).
    /// </summary>
    public static string? TryGetClipboardText()
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            if (OpenClipboard(0))
            {
                try
                {
                    var handle = GetClipboardData(CfUnicodeText);
                    if (handle == 0) return null;
                    var ptr = GlobalLock(handle);
                    if (ptr == 0) return null;
                    try
                    {
                        return Marshal.PtrToStringUni(ptr);
                    }
                    finally
                    {
                        GlobalUnlock(handle);
                    }
                }
                finally
                {
                    CloseClipboard();
                }
            }
            Thread.Sleep(8);
        }
        return null;
    }

    /// <summary>
    /// MTA-safe Win32 UTF-16 clipboard text write (used to paste localized gem names into PoE2's search box).
    /// </summary>
    public static bool TrySetClipboardText(string text)
    {
        text ??= "";
        var chars = (text + "\0").ToCharArray();
        var bytes = (nuint)(chars.Length * sizeof(char));
        for (int attempt = 0; attempt < 4; attempt++)
        {
            if (OpenClipboard(0))
            {
                nint hGlobal = 0;
                try
                {
                    if (!EmptyClipboard()) return false;
                    hGlobal = GlobalAlloc(GmemMoveable, bytes);
                    if (hGlobal == 0) return false;
                    var ptr = GlobalLock(hGlobal);
                    if (ptr == 0)
                    {
                        GlobalFree(hGlobal);
                        return false;
                    }
                    try
                    {
                        Marshal.Copy(chars, 0, ptr, chars.Length);
                    }
                    finally
                    {
                        GlobalUnlock(hGlobal);
                    }
                    if (SetClipboardData(CfUnicodeText, hGlobal) == 0)
                    {
                        GlobalFree(hGlobal);
                        return false;
                    }
                    hGlobal = 0; // Ownership transferred to Windows clipboard
                    return true;
                }
                finally
                {
                    if (hGlobal != 0) GlobalFree(hGlobal);
                    CloseClipboard();
                }
            }
            Thread.Sleep(8);
        }
        return false;
    }
}

/// <summary>
/// Pure, testable detector for manual user mouse takeover so scripts and combat routines
/// automatically yield control whenever the user moves the cursor, clicks, or holds Alt.
/// </summary>
public sealed class UserInputYieldTracker
{
    private readonly object _lock = new();
    private bool _hasBotPos;
    private int _botX;
    private int _botY;
    private bool _hasLastUserPos;
    private int _lastUserX;
    private int _lastUserY;
    private DateTime _yieldUntilUtc = DateTime.MinValue;
    private DateTime _lastBotLeftReleaseUtc = DateTime.MinValue;
    private DateTime _lastBotRightReleaseUtc = DateTime.MinValue;

    public bool Enabled { get; set; } = true;
    public int YieldDurationMs { get; set; } = 1500;
    public int MoveThresholdPx { get; set; } = 28;
    public int PostBotReleaseGraceMs { get; set; } = 75;

    public void RecordBotButtonRelease(MouseButton button, DateTime nowUtc)
    {
        lock (_lock)
        {
            if (button == MouseButton.Left)
                _lastBotLeftReleaseUtc = nowUtc;
            else if (button == MouseButton.Right)
                _lastBotRightReleaseUtc = nowUtc;
        }
    }

    public void RecordBotCursorMove(int screenX, int screenY, DateTime nowUtc)
    {
        lock (_lock)
        {
            _hasBotPos = true;
            _botX = screenX;
            _botY = screenY;
            _hasLastUserPos = true;
            _lastUserX = screenX;
            _lastUserY = screenY;
            _ = nowUtc;
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            _hasBotPos = false;
            _hasLastUserPos = false;
            _yieldUntilUtc = DateTime.MinValue;
            _lastBotLeftReleaseUtc = DateTime.MinValue;
            _lastBotRightReleaseUtc = DateTime.MinValue;
        }
    }

    public bool Evaluate(
        int cursorX,
        int cursorY,
        bool userPressedLeft,
        bool userPressedRight,
        bool altHeld,
        DateTime nowUtc,
        out bool newlyTriggered,
        out int remainingMs)
    {
        newlyTriggered = false;
        remainingMs = 0;

        lock (_lock)
        {
            if (!Enabled)
                return false;

            var threshold = Math.Max(8, MoveThresholdPx);
            var thresholdSq = (long)threshold * threshold;
            var wasYielding = nowUtc < _yieldUntilUtc;

            var userMoved = false;
            if (wasYielding)
            {
                if (_hasLastUserPos)
                {
                    long dx = cursorX - _lastUserX;
                    long dy = cursorY - _lastUserY;
                    if (dx * dx + dy * dy >= 64) // >= 8px continued motion keeps extending yield smoothly
                        userMoved = true;
                }
            }
            else if (_hasBotPos)
            {
                long dx = cursorX - _botX;
                long dy = cursorY - _botY;
                if (dx * dx + dy * dy >= thresholdSq)
                    userMoved = true;
            }

            _hasLastUserPos = true;
            _lastUserX = cursorX;
            _lastUserY = cursorY;

            // Ignore brief Windows GetAsyncKeyState lag right after SendInput(MOUSEEVENTF_*UP)
            // so bot-released clicks never self-trigger false [YIELD] pauses.
            var graceMs = Math.Clamp(PostBotReleaseGraceMs, 0, 500);
            var effectiveLeft = userPressedLeft
                && (_lastBotLeftReleaseUtc == DateTime.MinValue || (nowUtc - _lastBotLeftReleaseUtc).TotalMilliseconds >= graceMs);
            var effectiveRight = userPressedRight
                && (_lastBotRightReleaseUtc == DateTime.MinValue || (nowUtc - _lastBotRightReleaseUtc).TotalMilliseconds >= graceMs);

            if (userMoved || effectiveLeft || effectiveRight || altHeld)
            {
                var holdMs = Math.Clamp(YieldDurationMs, 200, 15000);
                _yieldUntilUtc = nowUtc.AddMilliseconds(holdMs);
                // Re-anchor baseline to the user's current cursor position so once the user
                // stops moving and the cooldown expires, the bot resumes instead of re-triggering
                // indefinitely against a stale pre-yield bot coordinate.
                _botX = cursorX;
                _botY = cursorY;
                if (!wasYielding)
                    newlyTriggered = true;
            }

            if (nowUtc < _yieldUntilUtc)
            {
                remainingMs = Math.Max(1, (int)Math.Ceiling((_yieldUntilUtc - nowUtc).TotalMilliseconds));
                return true;
            }

            return false;
        }
    }
}
