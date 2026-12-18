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
    private const uint KEYEVENTF_SCANCODE = 0x0008;
    private const uint MAPVK_VK_TO_VSC = 0;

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

    public static bool IsKeyDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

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
}
