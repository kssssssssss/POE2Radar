using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using POE2Radar.Core.Game;
using POE2Radar.Overlay.Input;

namespace POE2Radar.Overlay.Automation;

public enum AutoLoginState
{
    Idle,
    LaunchingGame,
    WaitingForWindow,
    FocusingWindow,
    EnteringEmail,
    EnteringPassword,
    ClickingLogin,
    WaitingForCharSelect,
    SelectingCharacter,
    EnteringGame,
    InGame,
    PausedForCaptchaOr2FA,
    Failed,
    Cancelled,
}

public sealed record AutoLoginWindowCheckSnapshot(
    bool WindowFound,
    int CurrentWidth,
    int CurrentHeight,
    int RequiredWidth,
    int RequiredHeight,
    int TolerancePx,
    bool SizeMatched,
    string MessageEn,
    string MessageZh);

public enum ObservedGameScreen
{
    NotRunning,
    WindowStarting,
    WindowMinimized,
    LoginErrorModal,
    CaptchaOrUnlock2FA,
    ConnectingOrQueue,
    LoginScreen,
    CharacterSelectScreen,
    LoadingScreen,
    InGame,
    UnknownUnattached,
}

public sealed record AutoLoginObservationSnapshot(
    string Screen,
    string ScreenEn,
    string ScreenZh,
    string Detail,
    string NextActionEn,
    string NextActionZh,
    bool HasLiveMemoryUi);

public sealed record AutoLoginStatusSnapshot(
    bool Running,
    bool DryRun,
    string State,
    int ProgressPct,
    string MessageEn,
    string MessageZh,
    string LastError,
    IReadOnlyList<string> Logs,
    AutoLoginWindowCheckSnapshot? WindowCheck = null,
    AutoLoginObservationSnapshot? Observation = null);

public sealed record AutoLoginPickResult(
    bool Ok,
    bool Cancelled,
    string Target,
    double RatioX,
    double RatioY,
    int PixelX,
    int PixelY,
    int WindowWidth,
    int WindowHeight,
    string? Error,
    AutoLoginConfigDto? Config);

public sealed class AutoLoginConfigUpdate
{
    public string? GameExePath { get; set; }
    public string? LaunchArgs { get; set; }
    public string? AccountEmail { get; set; }
    public string? Password { get; set; }
    public bool ClearPassword { get; set; }
    public string? CharacterName { get; set; }
    public int? CharacterSlotIndex { get; set; }
    public bool? AutoLaunchIfNotRunning { get; set; }
    public bool? AutoSelectCharacter { get; set; }
    public int? WindowWaitTimeoutSec { get; set; }
    public int? LoginWaitTimeoutSec { get; set; }
    public int? CharSelectWaitTimeoutSec { get; set; }
    public int? EnterGameWaitTimeoutSec { get; set; }
    public double? EmailFieldX { get; set; }
    public double? EmailFieldY { get; set; }
    public double? PasswordFieldX { get; set; }
    public double? PasswordFieldY { get; set; }
    public double? LoginButtonX { get; set; }
    public double? LoginButtonY { get; set; }
    public double? CharListX { get; set; }
    public double? CharFirstRowY { get; set; }
    public double? CharRowStepY { get; set; }
    public double? PlayButtonX { get; set; }
    public double? PlayButtonY { get; set; }
    public int? RequiredWindowWidth { get; set; }
    public int? RequiredWindowHeight { get; set; }
    public int? WindowSizeTolerancePx { get; set; }
    public bool? EnforceWindowSize { get; set; }
    public bool? AutoResizeWindow { get; set; }
}

public interface IAutoLoginHost
{
    bool IsGameProcessRunning();
    bool FileExists(string path);
    void LaunchGame(string exePath, string args);
    bool TryGetGameWindowRect(out nint hwnd, out int x, out int y, out int w, out int h);
    bool FocusWindow(nint hwnd);
    bool ResizeWindow(nint hwnd, int clientWidth, int clientHeight);
    bool IsInGame();
    bool HasCaptchaOrTwoFactorPrompt();
    Poe2Live.LoginUiSnapshot? ReadLoginUi() => null;
    bool TryRestoreMinimizedGameWindow() => false;
    void MoveMouse(int screenX, int screenY) { }
    void Click(int screenX, int screenY);
    void SelectAllAndClear(CancellationToken ct);
    void TypeText(string text, CancellationToken ct);
    void PressEnter(CancellationToken ct);
    void Sleep(int ms, CancellationToken ct);
}

public sealed class LiveAutoLoginHost : IAutoLoginHost
{
    private const ushort VkReturn = 0x0D;

    private static readonly string[] Poe2ProcessNames =
    [
        "PathOfExile",
        "PathOfExileSteam",
        "PathOfExileEGS",
        "PathOfExile_x64",
        "PathOfExile_x64Steam",
    ];

    private static readonly HashSet<string> Poe2ProcessNameSet = new(Poe2ProcessNames, StringComparer.OrdinalIgnoreCase);

    private static readonly string[] VerificationWindowKeywords =
    [
        "steam guard",
        "two-factor authentication",
        "enter unlock code",
        "human verification",
        "security verification",
        "captcha challenge",
    ];

    private readonly object _cacheLock = new();
    private volatile Func<bool>? _isInGame;
    private volatile Func<nint>? _getGameHwnd;
    private volatile Func<bool>? _hasCaptchaOrTwoFactor;
    private volatile Func<Poe2Live.LoginUiSnapshot?>? _readLoginUi;
    private nint _cachedHwnd;
    private long _lastProcScanTicks = -1500;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hWnd, out NativeRect lpRect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(nint hWnd);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(nint hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint hWnd, StringBuilder lpString, int nMaxCount);

    public LiveAutoLoginHost(
        Func<bool>? isInGame = null,
        Func<nint>? getGameHwnd = null,
        Func<bool>? hasCaptchaOrTwoFactor = null,
        Func<Poe2Live.LoginUiSnapshot?>? readLoginUi = null)
    {
        _isInGame = isInGame;
        _getGameHwnd = getGameHwnd;
        _hasCaptchaOrTwoFactor = hasCaptchaOrTwoFactor;
        _readLoginUi = readLoginUi;
    }

    public void AttachLiveProviders(
        Func<bool>? isInGame,
        Func<nint>? getGameHwnd,
        Func<Poe2Live.LoginUiSnapshot?>? readLoginUi,
        Func<bool>? hasCaptchaOrTwoFactor = null)
    {
        _isInGame = isInGame;
        _getGameHwnd = getGameHwnd;
        _readLoginUi = readLoginUi;
        if (hasCaptchaOrTwoFactor is not null)
            _hasCaptchaOrTwoFactor = hasCaptchaOrTwoFactor;
        lock (_cacheLock)
        {
            _cachedHwnd = 0;
            _lastProcScanTicks = -1500;
        }
    }

    public void DetachLiveProviders()
    {
        _isInGame = null;
        _getGameHwnd = null;
        _readLoginUi = null;
        _hasCaptchaOrTwoFactor = null;
        lock (_cacheLock)
        {
            _cachedHwnd = 0;
            _lastProcScanTicks = -1500;
        }
    }

    public Poe2Live.LoginUiSnapshot? ReadLoginUi()
    {
        if (_readLoginUi is null || !IsGameProcessRunning()) return null;
        try { return _readLoginUi(); }
        catch { return null; }
    }

    public bool TryRestoreMinimizedGameWindow()
    {
        nint hwnd = 0;
        if (_getGameHwnd is not null)
        {
            try { hwnd = _getGameHwnd(); }
            catch { hwnd = 0; }
        }
        if (hwnd == 0)
        {
            lock (_cacheLock) { hwnd = _cachedHwnd; }
        }
        if (hwnd == 0 || !IsWindow(hwnd))
            ScanGameProcess(out hwnd);
        if (hwnd == 0 || !IsWindow(hwnd))
            return false;
        return SendInputNative.FocusWindow(hwnd);
    }

    public bool IsGameProcessRunning()
    {
        if (_getGameHwnd is not null)
        {
            try
            {
                var attached = _getGameHwnd();
                if (attached != 0 && IsWindow(attached))
                {
                    lock (_cacheLock) { _cachedHwnd = attached; }
                    return true;
                }
            }
            catch
            {
                // Ignore provider errors and fall through.
            }
        }

        nint cached;
        lock (_cacheLock) { cached = _cachedHwnd; }
        if (cached != 0)
        {
            if (IsWindow(cached))
                return true;

            lock (_cacheLock)
            {
                if (_cachedHwnd == cached)
                    _cachedHwnd = 0;
            }
        }

        var found = ScanGameProcess(out var scannedHwnd);
        if (scannedHwnd != 0)
        {
            lock (_cacheLock)
            {
                _cachedHwnd = scannedHwnd;
                _lastProcScanTicks = Environment.TickCount64;
            }
        }

        return found;
    }

    public bool FileExists(string path) =>
        !string.IsNullOrWhiteSpace(path) && File.Exists(path);

    public void LaunchGame(string exePath, string args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = args ?? string.Empty,
            WorkingDirectory = Path.GetDirectoryName(exePath) ?? string.Empty,
            UseShellExecute = true,
        };

        using var proc = Process.Start(psi);
        lock (_cacheLock)
        {
            _cachedHwnd = 0;
            _lastProcScanTicks = -1500;
        }
    }

    public bool TryGetGameWindowRect(out nint hwnd, out int x, out int y, out int w, out int h)
    {
        hwnd = 0;
        x = y = w = h = 0;

        nint candidate = 0;
        if (_getGameHwnd is not null)
        {
            try
            {
                var attached = _getGameHwnd();
                if (attached != 0 && IsWindow(attached))
                {
                    candidate = attached;
                    lock (_cacheLock) { _cachedHwnd = attached; }
                }
            }
            catch { candidate = 0; }
        }

        if (candidate == 0)
        {
            nint cached;
            lock (_cacheLock) { cached = _cachedHwnd; }
            if (cached != 0 && IsWindow(cached))
            {
                candidate = cached;
            }
            else
            {
                var shouldScan = false;
                var now = Environment.TickCount64;
                lock (_cacheLock)
                {
                    if (_cachedHwnd == cached)
                        _cachedHwnd = 0;

                    if (now - _lastProcScanTicks >= 1500)
                    {
                        _lastProcScanTicks = now;
                        shouldScan = true;
                    }
                }

                if (shouldScan)
                {
                    ScanGameProcess(out candidate);
                    if (candidate != 0)
                    {
                        lock (_cacheLock) { _cachedHwnd = candidate; }
                    }
                }
            }
        }

        if (candidate == 0)
            return false;

        if (SendInputNative.TryGetClientScreenRect(candidate, out var cx, out var cy, out var cw, out var ch) &&
            cw > 100 && ch > 100)
        {
            hwnd = candidate;
            x = cx;
            y = cy;
            w = cw;
            h = ch;
            return true;
        }

        if (GetWindowRect(candidate, out var rc))
        {
            var ww = rc.Right - rc.Left;
            var wh = rc.Bottom - rc.Top;
            if (ww > 100 && wh > 100)
            {
                hwnd = candidate;
                x = rc.Left;
                y = rc.Top;
                w = ww;
                h = wh;
                return true;
            }
        }

        return false;
    }

    public bool FocusWindow(nint hwnd) => SendInputNative.FocusWindow(hwnd);

    public bool ResizeWindow(nint hwnd, int clientWidth, int clientHeight) =>
        SendInputNative.ResizeClientWindow(hwnd, clientWidth, clientHeight);

    public bool IsInGame()
    {
        if (_isInGame is null || !IsGameProcessRunning())
            return false;
        try
        {
            return _isInGame();
        }
        catch
        {
            return false;
        }
    }

    public bool HasCaptchaOrTwoFactorPrompt()
    {
        try
        {
            if (_hasCaptchaOrTwoFactor?.Invoke() == true)
                return true;
        }
        catch
        {
            // Fall through to passive window title inspection.
        }

        return HasVisibleVerificationWindow();
    }

    public void MoveMouse(int screenX, int screenY) =>
        SendInputNative.MouseMove(screenX, screenY);

    public void Click(int screenX, int screenY) =>
        SendInputNative.MouseClick(screenX, screenY, MouseButton.Left);

    public void SelectAllAndClear(CancellationToken ct) =>
        SendInputNative.SelectAllAndClear(ct);

    public void TypeText(string text, CancellationToken ct) =>
        SendInputNative.TypeTextFast(text, ct);

    public void PressEnter(CancellationToken ct) =>
        SendInputNative.Tap(VkReturn, holdMs: 35, ct: ct);

    public void Sleep(int ms, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (ms <= 0)
            return;

        ct.WaitHandle.WaitOne(ms);
        ct.ThrowIfCancellationRequested();
    }

    private static bool ScanGameProcess(out nint mainHwnd)
    {
        mainHwnd = 0;
        var foundAny = false;
        Process[] procs;
        try
        {
            procs = Process.GetProcesses();
        }
        catch
        {
            return false;
        }

        try
        {
            foreach (var proc in procs)
            {
                try
                {
                    if (!Poe2ProcessNameSet.Contains(proc.ProcessName))
                        continue;

                    foundAny = true;
                    if (mainHwnd == 0)
                    {
                        var handle = proc.MainWindowHandle;
                        if (handle != 0)
                            mainHwnd = handle;
                    }
                }
                catch
                {
                    // Process may have exited between enumeration and access.
                }
            }
        }
        finally
        {
            foreach (var proc in procs)
            {
                try { proc.Dispose(); }
                catch { }
            }
        }

        return foundAny;
    }

    private static bool HasVisibleVerificationWindow()
    {
        try
        {
            var fg = GetForegroundWindow();
            if (fg == 0)
                return false;

            var len = GetWindowTextLength(fg);
            if (len <= 0 || len > 512)
                return false;

            var sb = new StringBuilder(len + 1);
            if (GetWindowText(fg, sb, sb.Capacity) <= 0)
                return false;

            var title = sb.ToString();
            foreach (var keyword in VerificationWindowKeywords)
            {
                if (title.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch
        {
            return false;
        }

        return false;
    }
}

public sealed class DryRunAutoLoginHost : IAutoLoginHost
{
    private const nint SimulatedHwnd = 0x1000;

    private readonly object _lock = new();
    private readonly List<string> _actions = [];
    private readonly Action<string>? _logSink;
    private int _simW;
    private int _simH;

    private bool _processRunning;
    private int _typeCount;
    private bool _loginClicked;
    private bool _playTriggered;
    private int _postLoginInGameChecks;

    public DryRunAutoLoginHost(
        Action<string>? logSink = null,
        int simulatedWidth = 1920,
        int simulatedHeight = 1080)
    {
        _logSink = logSink;
        _simW = Math.Max(320, simulatedWidth);
        _simH = Math.Max(240, simulatedHeight);
    }

    public IReadOnlyList<string> RecordedActions
    {
        get
        {
            lock (_lock)
            {
                return _actions.ToArray();
            }
        }
    }

    public bool IsGameProcessRunning()
    {
        lock (_lock)
        {
            return _processRunning;
        }
    }

    public bool FileExists(string path)
    {
        Record($"FileExists({(string.IsNullOrWhiteSpace(path) ? "<empty>" : path)})");
        return true;
    }

    public void LaunchGame(string exePath, string args)
    {
        lock (_lock)
        {
            _processRunning = true;
        }

        Record($"LaunchGame(exe=\"{exePath}\", args=\"{args ?? string.Empty}\")");
    }

    public bool TryGetGameWindowRect(out nint hwnd, out int x, out int y, out int w, out int h)
    {
        hwnd = SimulatedHwnd;
        x = 0;
        y = 0;
        lock (_lock)
        {
            w = _simW;
            h = _simH;
        }
        Record($"TryGetGameWindowRect(0x{hwnd:X}, {x}, {y}, {w}x{h})");
        return true;
    }

    public bool FocusWindow(nint hwnd)
    {
        Record($"FocusWindow(0x{hwnd:X})");
        return true;
    }

    public bool ResizeWindow(nint hwnd, int clientWidth, int clientHeight)
    {
        lock (_lock)
        {
            _simW = clientWidth;
            _simH = clientHeight;
        }

        Record($"ResizeWindow({clientWidth}x{clientHeight})");
        return true;
    }

    public bool IsInGame()
    {
        lock (_lock)
        {
            if (_playTriggered)
                return true;

            if (_loginClicked)
            {
                _postLoginInGameChecks++;
                if (_postLoginInGameChecks >= 3)
                    return true;
            }

            return false;
        }
    }

    public bool HasCaptchaOrTwoFactorPrompt() => false;

    public void MoveMouse(int screenX, int screenY) =>
        Record($"MoveMouse({screenX},{screenY})");

    public void Click(int screenX, int screenY)
    {
        lock (_lock)
        {
            if (_typeCount >= 2 && !_loginClicked)
                _loginClicked = true;
        }

        Record($"Click({screenX}, {screenY})");
    }

    public void SelectAllAndClear(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Record("SelectAllAndClear()");
    }

    public void TypeText(string text, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var len = text?.Length ?? 0;

        lock (_lock)
        {
            _typeCount++;
        }

        // Security invariant: never log or store plaintext text in dry-run actions.
        Record($"TypeText(length={len}, redacted=******)");
    }

    public void PressEnter(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        lock (_lock)
        {
            _playTriggered = true;
        }

        Record("PressEnter()");
    }

    public void Sleep(int ms, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Record($"Sleep({ms}ms)");

        var capped = Math.Clamp(ms, 0, 8);
        if (capped > 0)
        {
            ct.WaitHandle.WaitOne(capped);
            ct.ThrowIfCancellationRequested();
        }
    }

    private void Record(string action)
    {
        lock (_lock)
        {
            _actions.Add(action);
        }

        try
        {
            _logSink?.Invoke(action);
        }
        catch
        {
            // Ignore sink errors during dry-run simulation.
        }
    }
}

public sealed class AutoLoginService : IDisposable
{
    private const int MaxLogEntries = 200;

    private readonly object _sync = new();
    private readonly AutoLoginConfig _config;
    private readonly IAutoLoginHost _liveHost;
    private readonly Queue<string> _logs = new();

    private CancellationTokenSource? _cts;
    private Task? _runTask;
    private bool _disposed;

    private bool _running;
    private bool _dryRun;
    private AutoLoginState _state = AutoLoginState.Idle;
    private int _progressPct;
    private string _messageEn = "Idle.";
    private string _messageZh = "空闲。";
    private string _lastError = string.Empty;
    private AutoLoginWindowCheckSnapshot? _lastWindowCheck;
    private AutoLoginWindowCheckSnapshot? _cachedWindowCheck;
    private long _cachedWindowCheckTicks;
    private AutoLoginObservationSnapshot? _lastObservation;
    private AutoLoginObservationSnapshot? _cachedObservation;
    private long _cachedObservationTicks = -400;

    private sealed record RunConfigSnapshot(
        string GameExePath,
        string LaunchArgs,
        string AccountEmail,
        string CharacterName,
        int CharacterSlotIndex,
        bool AutoLaunchIfNotRunning,
        bool AutoSelectCharacter,
        int WindowWaitTimeoutSec,
        int LoginWaitTimeoutSec,
        int CharSelectWaitTimeoutSec,
        int EnterGameWaitTimeoutSec,
        double EmailFieldX,
        double EmailFieldY,
        double PasswordFieldX,
        double PasswordFieldY,
        double LoginButtonX,
        double LoginButtonY,
        double CharListX,
        double CharFirstRowY,
        double CharRowStepY,
        double PlayButtonX,
        double PlayButtonY,
        int RequiredWindowWidth,
        int RequiredWindowHeight,
        int WindowSizeTolerancePx,
        bool EnforceWindowSize,
        bool AutoResizeWindow);

    public AutoLoginService(AutoLoginConfig config, IAutoLoginHost? liveHost = null)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _liveHost = liveHost ?? new LiveAutoLoginHost();
    }

    public void AttachLiveProviders(
        Func<bool>? isInGame,
        Func<nint>? getGameHwnd,
        Func<Poe2Live.LoginUiSnapshot?>? readLoginUi,
        Func<bool>? hasCaptchaOrTwoFactor = null)
    {
        if (_liveHost is LiveAutoLoginHost live)
            live.AttachLiveProviders(isInGame, getGameHwnd, readLoginUi, hasCaptchaOrTwoFactor);
        lock (_sync)
        {
            _cachedWindowCheck = null;
            _cachedWindowCheckTicks = -400;
            _cachedObservation = null;
            _cachedObservationTicks = -400;
        }
    }

    public void DetachLiveProviders()
    {
        if (_liveHost is LiveAutoLoginHost live)
            live.DetachLiveProviders();
        lock (_sync)
        {
            _lastWindowCheck = null;
            _cachedWindowCheck = null;
            _cachedWindowCheckTicks = -400;
            _lastObservation = null;
            _cachedObservation = null;
            _cachedObservationTicks = -400;
        }
    }

    public AutoLoginConfigDto GetSafeConfig()
    {
        lock (_sync)
        {
            return _config.ToSafeDto();
        }
    }

    public (bool Ok, string? Error, AutoLoginConfigDto Config) UpdateConfig(AutoLoginConfigUpdate update)
    {
        if (update is null)
            return (false, "Update payload is required.", GetSafeConfig());

        lock (_sync)
        {
            try
            {
                if (update.GameExePath is not null)
                    _config.GameExePath = update.GameExePath.Trim();
                if (update.LaunchArgs is not null)
                    _config.LaunchArgs = update.LaunchArgs.Trim();
                if (update.AccountEmail is not null)
                    _config.AccountEmail = update.AccountEmail.Trim();

                if (update.ClearPassword)
                    _config.SetPassword(null);
                else if (!string.IsNullOrEmpty(update.Password))
                    _config.SetPassword(update.Password);

                if (update.CharacterName is not null)
                    _config.CharacterName = update.CharacterName.Trim();
                if (update.CharacterSlotIndex.HasValue)
                    _config.CharacterSlotIndex = Math.Max(0, update.CharacterSlotIndex.Value);
                if (update.AutoLaunchIfNotRunning.HasValue)
                    _config.AutoLaunchIfNotRunning = update.AutoLaunchIfNotRunning.Value;
                if (update.AutoSelectCharacter.HasValue)
                    _config.AutoSelectCharacter = update.AutoSelectCharacter.Value;
                if (update.WindowWaitTimeoutSec.HasValue)
                    _config.WindowWaitTimeoutSec = Math.Clamp(update.WindowWaitTimeoutSec.Value, 1, 600);
                if (update.LoginWaitTimeoutSec.HasValue)
                    _config.LoginWaitTimeoutSec = Math.Clamp(update.LoginWaitTimeoutSec.Value, 1, 600);
                if (update.CharSelectWaitTimeoutSec.HasValue)
                    _config.CharSelectWaitTimeoutSec = Math.Clamp(update.CharSelectWaitTimeoutSec.Value, 1, 600);
                if (update.EnterGameWaitTimeoutSec.HasValue)
                    _config.EnterGameWaitTimeoutSec = Math.Clamp(update.EnterGameWaitTimeoutSec.Value, 1, 600);

                if (update.EmailFieldX.HasValue)
                    _config.EmailFieldX = Math.Clamp(update.EmailFieldX.Value, 0.0, 1.0);
                if (update.EmailFieldY.HasValue)
                    _config.EmailFieldY = Math.Clamp(update.EmailFieldY.Value, 0.0, 1.0);
                if (update.PasswordFieldX.HasValue)
                    _config.PasswordFieldX = Math.Clamp(update.PasswordFieldX.Value, 0.0, 1.0);
                if (update.PasswordFieldY.HasValue)
                    _config.PasswordFieldY = Math.Clamp(update.PasswordFieldY.Value, 0.0, 1.0);
                if (update.LoginButtonX.HasValue)
                    _config.LoginButtonX = Math.Clamp(update.LoginButtonX.Value, 0.0, 1.0);
                if (update.LoginButtonY.HasValue)
                    _config.LoginButtonY = Math.Clamp(update.LoginButtonY.Value, 0.0, 1.0);
                if (update.CharListX.HasValue)
                    _config.CharListX = Math.Clamp(update.CharListX.Value, 0.0, 1.0);
                if (update.CharFirstRowY.HasValue)
                    _config.CharFirstRowY = Math.Clamp(update.CharFirstRowY.Value, 0.0, 1.0);
                if (update.CharRowStepY.HasValue)
                    _config.CharRowStepY = Math.Clamp(update.CharRowStepY.Value, 0.0, 1.0);
                if (update.PlayButtonX.HasValue)
                    _config.PlayButtonX = Math.Clamp(update.PlayButtonX.Value, 0.0, 1.0);
                if (update.PlayButtonY.HasValue)
                    _config.PlayButtonY = Math.Clamp(update.PlayButtonY.Value, 0.0, 1.0);

                if (update.RequiredWindowWidth.HasValue)
                    _config.RequiredWindowWidth = Math.Clamp(update.RequiredWindowWidth.Value, 640, 7680);
                if (update.RequiredWindowHeight.HasValue)
                    _config.RequiredWindowHeight = Math.Clamp(update.RequiredWindowHeight.Value, 480, 4320);
                if (update.WindowSizeTolerancePx.HasValue)
                    _config.WindowSizeTolerancePx = Math.Clamp(update.WindowSizeTolerancePx.Value, 0, 100);
                if (update.EnforceWindowSize.HasValue)
                    _config.EnforceWindowSize = update.EnforceWindowSize.Value;
                if (update.AutoResizeWindow.HasValue)
                    _config.AutoResizeWindow = update.AutoResizeWindow.Value;

                if (!string.IsNullOrWhiteSpace(_config.FilePath))
                    _config.Save();

                _cachedWindowCheck = null;
                return (true, null, _config.ToSafeDto());
            }
            catch (Exception ex)
            {
                var safeErr = ScrubSecret(ex.Message, update.Password);
                return (false, safeErr, _config.ToSafeDto());
            }
        }
    }

    public (bool Found, string Path) DetectGameExe()
    {
        var detected = AutoLoginConfig.AutoDetectGameExePath();
        return string.IsNullOrWhiteSpace(detected)
            ? (false, string.Empty)
            : (true, detected);
    }

    public AutoLoginWindowCheckSnapshot GetWindowCheck(bool forceRefresh = false)
    {
        int reqW, reqH, tol;
        var now = Environment.TickCount64;
        lock (_sync)
        {
            reqW = _config.RequiredWindowWidth;
            reqH = _config.RequiredWindowHeight;
            tol = _config.WindowSizeTolerancePx;

            if (!forceRefresh &&
                _cachedWindowCheck is not null &&
                now - _cachedWindowCheckTicks < 400 &&
                _cachedWindowCheck.RequiredWidth == reqW &&
                _cachedWindowCheck.RequiredHeight == reqH &&
                _cachedWindowCheck.TolerancePx == tol)
            {
                return _cachedWindowCheck;
            }
        }

        bool found;
        int w = 0, h = 0;
        try
        {
            found = _liveHost.TryGetGameWindowRect(out _, out _, out _, out w, out h) && w > 0 && h > 0;
        }
        catch
        {
            found = false;
            w = 0;
            h = 0;
        }

        var snapshot = BuildWindowCheckSnapshot(found, w, h, reqW, reqH, tol);
        lock (_sync)
        {
            _cachedWindowCheck = snapshot;
            _cachedWindowCheckTicks = Environment.TickCount64;
        }
        return snapshot;
    }

    public (bool Ok, string? Error, AutoLoginWindowCheckSnapshot WindowCheck) ResizeGameWindowToRequired()
    {
        int reqW, reqH;
        lock (_sync)
        {
            reqW = _config.RequiredWindowWidth;
            reqH = _config.RequiredWindowHeight;
        }

        nint hwnd = 0;
        bool found;
        try
        {
            found = _liveHost.TryGetGameWindowRect(out hwnd, out _, out _, out _, out _) && hwnd != 0;
        }
        catch
        {
            found = false;
        }

        if (!found)
            return (false, "Game window not found / 未检测到游戏窗口", GetWindowCheck(forceRefresh: true));

        bool resized;
        try
        {
            resized = _liveHost.ResizeWindow(hwnd, reqW, reqH);
        }
        catch
        {
            resized = false;
        }

        var check = GetWindowCheck(forceRefresh: true);
        return (
            resized,
            resized
                ? null
                : "Failed to resize game window (ensure windowed mode, not exclusive fullscreen) / 调整窗口尺寸失败（请确认游戏为窗口化模式，而非独占全屏）",
            check);
    }

    public AutoLoginPickResult CaptureCursorForTarget(string target, int cursorX, int cursorY)
    {
        if (!TryNormalizeCalibrationTarget(target, out var normTarget))
        {
            return new AutoLoginPickResult(
                Ok: false,
                Cancelled: false,
                Target: target ?? string.Empty,
                RatioX: 0,
                RatioY: 0,
                PixelX: 0,
                PixelY: 0,
                WindowWidth: 0,
                WindowHeight: 0,
                Error: "Invalid calibration target / 无效的校准目标",
                Config: null);
        }

        if (!_liveHost.TryGetGameWindowRect(out _, out var wx, out var wy, out var ww, out var wh) ||
            ww <= 0 || wh <= 0)
        {
            return new AutoLoginPickResult(
                Ok: false,
                Cancelled: false,
                Target: normTarget,
                RatioX: 0,
                RatioY: 0,
                PixelX: 0,
                PixelY: 0,
                WindowWidth: 0,
                WindowHeight: 0,
                Error: "Game window not found / 未检测到游戏窗口",
                Config: null);
        }

        if (cursorX < wx || cursorX > wx + ww || cursorY < wy || cursorY > wy + wh)
        {
            return new AutoLoginPickResult(
                Ok: false,
                Cancelled: false,
                Target: normTarget,
                RatioX: 0,
                RatioY: 0,
                PixelX: cursorX - wx,
                PixelY: cursorY - wy,
                WindowWidth: ww,
                WindowHeight: wh,
                Error: "Cursor is outside the game window / 鼠标不在游戏窗口客户区内",
                Config: null);
        }

        var localX = cursorX - wx;
        var localY = cursorY - wy;
        var rx = Math.Round(localX / (double)ww, 4);
        var ry = Math.Round(localY / (double)wh, 4);

        lock (_sync)
        {
            switch (normTarget)
            {
                case "email":
                    _config.EmailFieldX = rx;
                    _config.EmailFieldY = ry;
                    break;
                case "password":
                    _config.PasswordFieldX = rx;
                    _config.PasswordFieldY = ry;
                    break;
                case "login":
                    _config.LoginButtonX = rx;
                    _config.LoginButtonY = ry;
                    break;
                case "char1":
                    _config.CharListX = rx;
                    _config.CharFirstRowY = ry;
                    break;
                case "char2":
                    _config.CharListX = rx;
                    _config.CharRowStepY = Math.Round(Math.Clamp(Math.Abs(ry - _config.CharFirstRowY), 0.02, 0.30), 4);
                    break;
                case "play":
                    _config.PlayButtonX = rx;
                    _config.PlayButtonY = ry;
                    break;
            }

            if (!string.IsNullOrWhiteSpace(_config.FilePath))
                _config.Save();

            return new AutoLoginPickResult(
                Ok: true,
                Cancelled: false,
                Target: normTarget,
                RatioX: rx,
                RatioY: ry,
                PixelX: localX,
                PixelY: localY,
                WindowWidth: ww,
                WindowHeight: wh,
                Error: null,
                Config: _config.ToSafeDto());
        }
    }

    public AutoLoginPickResult PickCoordinate(string target, int timeoutSec = 15, CancellationToken ct = default)
    {
        if (!TryNormalizeCalibrationTarget(target, out var normTarget))
        {
            return new AutoLoginPickResult(
                Ok: false,
                Cancelled: false,
                Target: target ?? string.Empty,
                RatioX: 0,
                RatioY: 0,
                PixelX: 0,
                PixelY: 0,
                WindowWidth: 0,
                WindowHeight: 0,
                Error: "Invalid calibration target / 无效的校准目标",
                Config: null);
        }

        if (!_liveHost.TryGetGameWindowRect(out _, out _, out _, out var ww, out var wh) ||
            ww <= 0 || wh <= 0)
        {
            return new AutoLoginPickResult(
                Ok: false,
                Cancelled: false,
                Target: normTarget,
                RatioX: 0,
                RatioY: 0,
                PixelX: 0,
                PixelY: 0,
                WindowWidth: 0,
                WindowHeight: 0,
                Error: "Game window not found / 未检测到游戏窗口",
                Config: null);
        }

        const int vkEscape = 0x1B;
        const int vkF2 = 0x71;
        const int vkMButton = 0x04;

        var releaseSw = Stopwatch.StartNew();
        while (releaseSw.ElapsedMilliseconds < 300 &&
               (SendInputNative.IsKeyDown(vkF2) || SendInputNative.IsKeyDown(vkEscape) || SendInputNative.IsKeyDown(vkMButton)))
        {
            if (ct.IsCancellationRequested)
            {
                return new AutoLoginPickResult(
                    Ok: false,
                    Cancelled: true,
                    Target: normTarget,
                    RatioX: 0,
                    RatioY: 0,
                    PixelX: 0,
                    PixelY: 0,
                    WindowWidth: ww,
                    WindowHeight: wh,
                    Error: "Calibration cancelled / 已取消拾取",
                    Config: null);
            }

            if (ct.CanBeCanceled) ct.WaitHandle.WaitOne(20);
            else Thread.Sleep(20);
        }

        var deadlineMs = Math.Clamp(timeoutSec, 3, 60) * 1000L;
        var pollSw = Stopwatch.StartNew();
        while (pollSw.ElapsedMilliseconds < deadlineMs)
        {
            if (ct.IsCancellationRequested || SendInputNative.IsKeyDown(vkEscape))
            {
                return new AutoLoginPickResult(
                    Ok: false,
                    Cancelled: true,
                    Target: normTarget,
                    RatioX: 0,
                    RatioY: 0,
                    PixelX: 0,
                    PixelY: 0,
                    WindowWidth: ww,
                    WindowHeight: wh,
                    Error: "Calibration cancelled / 已取消拾取",
                    Config: null);
            }

            if (SendInputNative.IsKeyDown(vkF2) || SendInputNative.IsKeyDown(vkMButton))
            {
                if (SendInputNative.TryGetCursorPos(out var cx, out var cy))
                    return CaptureCursorForTarget(normTarget, cx, cy);
            }

            if (ct.CanBeCanceled) ct.WaitHandle.WaitOne(20);
            else Thread.Sleep(20);
        }

        return new AutoLoginPickResult(
            Ok: false,
            Cancelled: false,
            Target: normTarget,
            RatioX: 0,
            RatioY: 0,
            PixelX: 0,
            PixelY: 0,
            WindowWidth: ww,
            WindowHeight: wh,
            Error: "Timed out waiting for F2 confirmation / 等待按 F2 确认超时",
            Config: null);
    }

    public (bool Ok, string? Error, int ScreenX, int ScreenY, int LocalX, int LocalY) TestPoint(string target)
    {
        if (!TryNormalizeCalibrationTarget(target, out var normTarget))
            return (false, "Invalid calibration target / 无效的校准目标", 0, 0, 0, 0);

        double rx, ry;
        lock (_sync)
        {
            (rx, ry) = normTarget switch
            {
                "email" => (_config.EmailFieldX, _config.EmailFieldY),
                "password" => (_config.PasswordFieldX, _config.PasswordFieldY),
                "login" => (_config.LoginButtonX, _config.LoginButtonY),
                "char1" => (_config.CharListX, _config.CharFirstRowY),
                "char2" => (_config.CharListX, Math.Clamp(_config.CharFirstRowY + _config.CharRowStepY, 0.0, 1.0)),
                "play" => (_config.PlayButtonX, _config.PlayButtonY),
                _ => (0.5, 0.5),
            };
        }

        if (!_liveHost.TryGetGameWindowRect(out var hwnd, out var wx, out var wy, out var ww, out var wh) ||
            ww <= 0 || wh <= 0)
        {
            return (false, "Game window not found / 未检测到游戏窗口", 0, 0, 0, 0);
        }

        var (sx, sy) = ResolveLiveOrRatioPoint(_liveHost, normTarget, wx, wy, ww, wh, rx, ry, out _);
        _liveHost.FocusWindow(hwnd);
        _liveHost.MoveMouse(sx, sy);
        return (true, null, sx, sy, sx - wx, sy - wy);
    }

    private static (int X, int Y) ResolveLiveOrRatioPoint(
        IAutoLoginHost host,
        string target,
        int wx,
        int wy,
        int ww,
        int wh,
        double fallbackRx,
        double fallbackRy,
        out string source,
        Poe2Live.LoginUiSnapshot? preReadUi = null,
        string? characterName = null,
        int characterSlotIndex = 0)
    {
        var ui = preReadUi ?? host.ReadLoginUi();
        if (ui is not null)
        {
            Poe2Live.UiNode? node = target switch
            {
                "email" => ui.UsernameBox,
                "password" => ui.PasswordBox,
                "login" => ui.LoginButton,
                "play" => ui.PlayButton,
                "char" => SelectCharacterNode(ui.CharacterEntries, characterName, characterSlotIndex),
                "char1" => ui.CharacterEntries.Count > 0 ? ui.CharacterEntries[0] : null,
                "char2" => ui.CharacterEntries.Count > 1 ? ui.CharacterEntries[1] : null,
                _ => null,
            };

            if (node is { Width: > 10f, Height: > 10f } found)
            {
                var (lx, ly) = Poe2Live.UiNodeToClientPixel(found, ww, wh, ui.CanvasHeight);
                source = "UI-Mem";
                return (wx + lx, wy + ly);
            }
        }

        source = "Ratio";
        return ToScreen(wx, wy, ww, wh, fallbackRx, fallbackRy);
    }

    private static Poe2Live.UiNode? SelectCharacterNode(
        IReadOnlyList<Poe2Live.UiNode> entries,
        string? characterName,
        int slotIndex)
    {
        if (entries.Count == 0) return null;
        if (!string.IsNullOrWhiteSpace(characterName))
        {
            for (var i = 0; i < entries.Count; i++)
            {
                if (entries[i].Text.Contains(characterName.Trim(), StringComparison.OrdinalIgnoreCase))
                    return entries[i];
            }
        }
        return slotIndex >= 0 && slotIndex < entries.Count ? entries[slotIndex] : entries[0];
    }

    private static bool TryNormalizeCalibrationTarget(string? target, out string normalized)
    {
        normalized = (target ?? string.Empty).Trim().ToLowerInvariant();
        return normalized is "email" or "password" or "login" or "char1" or "char2" or "play";
    }

    public AutoLoginObservationSnapshot GetCurrentObservation(bool forceRefresh = false)
    {
        var now = Environment.TickCount64;
        if (!forceRefresh)
        {
            lock (_sync)
            {
                if (_cachedObservation is not null && now - _cachedObservationTicks < 400)
                    return _cachedObservation;
            }
        }

        var obs = ObserveScreen(_liveHost).Snapshot;
        lock (_sync)
        {
            _cachedObservation = obs;
            _cachedObservationTicks = Environment.TickCount64;
        }
        return obs;
    }

    public (bool Ok, string? Error, AutoLoginStatusSnapshot Status) Start(bool dryRun = false)
    {
        RunConfigSnapshot snapshot;
        string secretPassword = string.Empty;
        IAutoLoginHost host;

        // Observe real live state FIRST so users already on Character Select / In Game don't get blocked
        // by credential checks when no login step is needed!
        var preScreen = dryRun ? ObservedGameScreen.UnknownUnattached : ObserveScreen(_liveHost).Screen;
        var needsCredentialsNow = dryRun || preScreen is not (
            ObservedGameScreen.InGame or
            ObservedGameScreen.CharacterSelectScreen or
            ObservedGameScreen.LoadingScreen or
            ObservedGameScreen.ConnectingOrQueue);

        lock (_sync)
        {
            if (_disposed)
                return (false, "Auto-login service has been disposed. / 自动登录服务已释放。", BuildStatusSnapshotLocked());

            if (_running)
                return (false, "Auto-login is already running. / 自动登录已在运行中。", BuildStatusSnapshotLocked());

            if (needsCredentialsNow)
            {
                if (string.IsNullOrWhiteSpace(_config.AccountEmail))
                    return (false, "Account email is required. / 请先填写登录邮箱。", BuildStatusSnapshotLocked());

                if (!_config.HasPassword ||
                    !_config.TryGetDecryptedPassword(out secretPassword) ||
                    string.IsNullOrEmpty(secretPassword))
                {
                    return (false,
                        "Account password is not configured or could not be decrypted. / 请先设置登录密码或重新保存密码。",
                        BuildStatusSnapshotLocked());
                }
            }
            else if (_config.HasPassword)
            {
                _config.TryGetDecryptedPassword(out secretPassword);
            }

            snapshot = CaptureConfigSnapshotLocked();
            host = dryRun
                ? new DryRunAutoLoginHost(
                    action => AppendLog($"[DryRun] {action}"),
                    snapshot.RequiredWindowWidth,
                    snapshot.RequiredWindowHeight)
                : _liveHost;
        }

        if (!dryRun && preScreen == ObservedGameScreen.NotRunning && snapshot.AutoLaunchIfNotRunning)
        {
            if (string.IsNullOrWhiteSpace(snapshot.GameExePath) || !host.FileExists(snapshot.GameExePath))
            {
                const string err =
                    "Game executable path is missing or does not exist. Please configure or auto-detect Path of Exile 2. / 游戏可执行文件路径缺失或不存在，请配置或自动检测流放之路2程序路径。";
                return (false, err, GetStatus());
            }
        }

        lock (_sync)
        {
            if (_disposed)
                return (false, "Auto-login service has been disposed. / 自动登录服务已释放。", BuildStatusSnapshotLocked());

            if (_running)
                return (false, "Auto-login is already running. / 自动登录已在运行中。", BuildStatusSnapshotLocked());

            var cts = new CancellationTokenSource();
            _cts = cts;
            _running = true;
            _dryRun = dryRun;
            _state = AutoLoginState.Idle;
            _progressPct = 0;
            _messageEn = dryRun ? "Starting dry-run auto-login..." : "Inspecting current game state...";
            _messageZh = dryRun ? "正在启动演练模式自动登录..." : "正在检测当前游戏所处状态...";
            _lastError = string.Empty;
            _lastWindowCheck = null;
            _lastObservation = null;
            _logs.Clear();

            AppendLogLocked(dryRun
                ? $"Auto-login started (dry-run) for {MaskEmail(snapshot.AccountEmail)}."
                : $"Auto-login reconciler started (initial screen: {preScreen}) for {MaskEmail(snapshot.AccountEmail)}.");

            var ct = cts.Token;
            _runTask = Task.Run(() => RunFlow(host, dryRun, snapshot, secretPassword, cts, ct));

            return (true, null, BuildStatusSnapshotLocked());
        }
    }

    public AutoLoginStatusSnapshot Stop()
    {
        CancellationTokenSource? ctsToCancel;
        AutoLoginStatusSnapshot snapshot;

        lock (_sync)
        {
            ctsToCancel = _cts;
            if (_running)
            {
                _running = false;
                _state = AutoLoginState.Cancelled;
                _messageEn = "Auto-login cancelled.";
                _messageZh = "自动登录已取消。";
                AppendLogLocked("Auto-login stop requested.");
            }
            snapshot = BuildStatusSnapshotLocked();
        }

        if (ctsToCancel is not null)
        {
            try { ctsToCancel.Cancel(); }
            catch (ObjectDisposedException) { }
        }

        return snapshot;
    }

    public AutoLoginStatusSnapshot GetStatus()
    {
        AutoLoginWindowCheckSnapshot? cachedWin = null;
        AutoLoginObservationSnapshot? cachedObs = null;
        var isRunning = false;
        lock (_sync)
        {
            isRunning = _running;
            if (_running)
            {
                cachedWin = _lastWindowCheck;
                cachedObs = _lastObservation;
            }
        }

        var windowCheck = (isRunning && cachedWin is not null) ? cachedWin : GetWindowCheck();
        var observation = (isRunning && cachedObs is not null) ? cachedObs : GetCurrentObservation();
        lock (_sync)
        {
            return BuildStatusSnapshotLocked(windowCheck, observation);
        }
    }

    public Task WaitForCompletionAsync(CancellationToken ct = default)
    {
        Task? task;
        lock (_sync)
        {
            task = _runTask;
        }

        return task is null ? Task.CompletedTask : task.WaitAsync(ct);
    }

    public void Dispose()
    {
        CancellationTokenSource? ctsToCancel;
        lock (_sync)
        {
            if (_disposed)
                return;

            _disposed = true;
            ctsToCancel = _cts;
            if (_running)
            {
                _running = false;
                _state = AutoLoginState.Cancelled;
                _messageEn = "Auto-login cancelled.";
                _messageZh = "自动登录已取消。";
            }
        }

        if (ctsToCancel is not null)
        {
            try { ctsToCancel.Cancel(); }
            catch (ObjectDisposedException) { }
        }
    }

    private sealed record ObservedState(
        ObservedGameScreen Screen,
        AutoLoginObservationSnapshot Snapshot,
        nint Hwnd,
        int Wx,
        int Wy,
        int Ww,
        int Wh,
        Poe2Live.LoginUiSnapshot? Ui);

    private static ObservedState ObserveScreen(IAutoLoginHost host)
    {
        if (!host.IsGameProcessRunning())
        {
            return new ObservedState(
                ObservedGameScreen.NotRunning,
                new AutoLoginObservationSnapshot(
                    nameof(ObservedGameScreen.NotRunning),
                    "Game Not Running",
                    "游戏未启动",
                    string.Empty,
                    "Launch Path of Exile 2 client.",
                    "将自动启动流放之路 2 客户端。",
                    HasLiveMemoryUi: false),
                0, 0, 0, 0, 0, null);
        }

        if (host.IsInGame())
        {
            host.TryGetGameWindowRect(out var igHwnd, out var igX, out var igY, out var igW, out var igH);
            return new ObservedState(
                ObservedGameScreen.InGame,
                new AutoLoginObservationSnapshot(
                    nameof(ObservedGameScreen.InGame),
                    "Already In Game",
                    "已在游戏世界中",
                    string.Empty,
                    "Already logged in — no action needed.",
                    "已登录且在游戏内，无需重复输入账密。",
                    HasLiveMemoryUi: true),
                igHwnd, igX, igY, igW, igH, null);
        }

        if (host.HasCaptchaOrTwoFactorPrompt())
        {
            host.TryGetGameWindowRect(out var cHwnd, out var cX, out var cY, out var cW, out var cH);
            return new ObservedState(
                ObservedGameScreen.CaptchaOrUnlock2FA,
                new AutoLoginObservationSnapshot(
                    nameof(ObservedGameScreen.CaptchaOrUnlock2FA),
                    "CAPTCHA / 2FA Verification",
                    "等待人工安全验证（CAPTCHA / 2FA）",
                    string.Empty,
                    "Paused for manual verification.",
                    "需手动在游戏窗口完成验证。",
                    HasLiveMemoryUi: false),
                cHwnd, cX, cY, cW, cH, null);
        }

        var hasRect = host.TryGetGameWindowRect(out var hwnd, out var wx, out var wy, out var ww, out var wh)
                      && ww > 100 && wh > 100;
        if (!hasRect)
        {
            return new ObservedState(
                ObservedGameScreen.WindowStarting,
                new AutoLoginObservationSnapshot(
                    nameof(ObservedGameScreen.WindowStarting),
                    "Window Starting / Minimized",
                    "游戏窗口启动中或已最小化",
                    string.Empty,
                    "Restore or wait for game window.",
                    "将尝试恢复或等待游戏窗口就绪。",
                    HasLiveMemoryUi: false),
                0, 0, 0, 0, 0, null);
        }

        var ui = host.ReadLoginUi();
        if (ui is not null && ui.HasActiveGameState)
        {
            if (ui.HasUnlockOrVerificationPrompt)
            {
                return new ObservedState(
                    ObservedGameScreen.CaptchaOrUnlock2FA,
                    new AutoLoginObservationSnapshot(
                        nameof(ObservedGameScreen.CaptchaOrUnlock2FA),
                        "Email Unlock / 2FA Prompt",
                        "邮箱解锁 / 二次验证弹窗",
                        string.Empty,
                        "Paused for manual unlock verification.",
                        "检测到邮箱解锁验证，暂停等待人工完成。",
                        HasLiveMemoryUi: true),
                    hwnd, wx, wy, ww, wh, ui);
            }

            if (ui.HasErrorDialog)
            {
                var detail = string.Join(" — ", new[] { ui.DialogTitle, ui.DialogMessage }.Where(s => !string.IsNullOrWhiteSpace(s)));
                return new ObservedState(
                    ObservedGameScreen.LoginErrorModal,
                    new AutoLoginObservationSnapshot(
                        nameof(ObservedGameScreen.LoginErrorModal),
                        "Game Dialog / Error Modal",
                        "游戏提示弹窗",
                        detail,
                        "Dismiss stale dialog or report login rejection.",
                        "关闭旧提示框，或报告本次登录报错。",
                        HasLiveMemoryUi: true),
                    hwnd, wx, wy, ww, wh, ui);
            }

            if (ui.IsConnectingOrQueue)
            {
                return new ObservedState(
                    ObservedGameScreen.ConnectingOrQueue,
                    new AutoLoginObservationSnapshot(
                        nameof(ObservedGameScreen.ConnectingOrQueue),
                        "Connecting / Login Queue",
                        "正在连接服务器 / 排队中",
                        string.Empty,
                        "Wait for server connection (will not re-enter credentials).",
                        "等待服务器响应（不会重复输账密）。",
                        HasLiveMemoryUi: true),
                    hwnd, wx, wy, ww, wh, ui);
            }

            if (ui.IsCharacterSelectScreen)
            {
                var charPreview = ui.CharacterEntries.Count > 0
                    ? string.Join(", ", ui.CharacterEntries.Take(4).Select(c => c.Text))
                    : string.Empty;
                return new ObservedState(
                    ObservedGameScreen.CharacterSelectScreen,
                    new AutoLoginObservationSnapshot(
                        nameof(ObservedGameScreen.CharacterSelectScreen),
                        "Character Select Screen",
                        "角色选择界面（已登录）",
                        charPreview,
                        "Already logged in — skip credentials, select character & enter game.",
                        "已处于登录状态，直接跳过输账密并选角色进游戏。",
                        HasLiveMemoryUi: ui.PlayButton is not null || ui.CharacterEntries.Count > 0),
                    hwnd, wx, wy, ww, wh, ui);
            }

            if (ui.IsLoginScreen)
            {
                var liveBoxes = ui.UsernameBox is not null && ui.PasswordBox is not null && ui.LoginButton is not null;
                return new ObservedState(
                    ObservedGameScreen.LoginScreen,
                    new AutoLoginObservationSnapshot(
                        nameof(ObservedGameScreen.LoginScreen),
                        "Login Screen",
                        "账号登录界面",
                        liveBoxes ? "UI-Mem ready" : "Ratio fallback",
                        liveBoxes
                            ? "Enter email & password via live memory UI controls and click Login."
                            : "Enter email & password and click Login.",
                        liveBoxes
                            ? "已识别实时内存控件，输入账密并精准点击登录。"
                            : "输入账号密码并点击登录。",
                        HasLiveMemoryUi: liveBoxes),
                    hwnd, wx, wy, ww, wh, ui);
            }

            return new ObservedState(
                ObservedGameScreen.LoadingScreen,
                new AutoLoginObservationSnapshot(
                    nameof(ObservedGameScreen.LoadingScreen),
                    "Loading / Transitioning",
                    "游戏加载 / 场景切换中",
                    string.Empty,
                    "Wait for character select or in-game world (will not re-enter credentials).",
                    "等待场景加载完成（不会重复输账密）。",
                    HasLiveMemoryUi: true),
                hwnd, wx, wy, ww, wh, ui);
        }

        return new ObservedState(
            ObservedGameScreen.UnknownUnattached,
            new AutoLoginObservationSnapshot(
                nameof(ObservedGameScreen.UnknownUnattached),
                "Game Window Ready (Unattached)",
                "游戏窗口已就绪（未附加内存，使用校准坐标）",
                string.Empty,
                "Run calibrated window-relative login sequence.",
                "使用窗口相对坐标执行登录流程。",
                HasLiveMemoryUi: false),
            hwnd, wx, wy, ww, wh, null);
    }

    private void SetLastObservation(AutoLoginObservationSnapshot obs)
    {
        lock (_sync)
        {
            _lastObservation = obs;
            _cachedObservation = obs;
            _cachedObservationTicks = Environment.TickCount64;
        }
    }

    private void RunFlow(
        IAutoLoginHost host,
        bool dryRun,
        RunConfigSnapshot cfg,
        string secretPassword,
        CancellationTokenSource ownedCts,
        CancellationToken ct)
    {
        try
        {
            ct.ThrowIfCancellationRequested();

            // State-driven convergent reconciler: every tick observes the ACTUAL current screen
            // and executes only the next valid action for THAT screen — never blindly restarting
            // from step 1 or typing credentials when already on Character Select / In Game!
            var launchIssued = false;
            var restoreTried = false;
            var windowFocused = false;
            var windowSizeValidated = false;
            var staleModalDismissed = false;
            var loginSubmitted = false;
            var unattachedLoginSettled = false;
            var charPlaySubmitted = false;

            var windowWaitTimeoutMs = Math.Max(1, cfg.WindowWaitTimeoutSec) * 1000;
            var loginWaitTimeoutMs = Math.Max(1, cfg.LoginWaitTimeoutSec) * 1000;
            var enterWaitTimeoutMs = Math.Max(1, cfg.EnterGameWaitTimeoutSec) * 1000;
            var unattachedLoginWaitMs = dryRun ? 100 : Math.Min(1500, loginWaitTimeoutMs);

            var windowWaitSimMs = 0;
            var loginWaitSimMs = 0;
            var enterWaitSimMs = 0;
            var windowWaitSw = new Stopwatch();
            var loginWaitSw = new Stopwatch();
            var enterWaitSw = new Stopwatch();
            ObservedGameScreen? lastLoggedScreen = null;

            while (true)
            {
                ct.ThrowIfCancellationRequested();

                var obs = ObserveScreen(host);
                SetLastObservation(obs.Snapshot);

                if (lastLoggedScreen != obs.Screen)
                {
                    AppendLog($"Observed screen: {obs.Screen}{(string.IsNullOrEmpty(obs.Snapshot.Detail) ? "" : $" ({obs.Snapshot.Detail})")}.");
                    lastLoggedScreen = obs.Screen;
                }

                switch (obs.Screen)
                {
                    case ObservedGameScreen.InGame:
                        CompleteInGame(
                            loginSubmitted || charPlaySubmitted ? "Successfully entered game." : "Already in game.",
                            loginSubmitted || charPlaySubmitted ? "已成功进入游戏。" : "已在游戏中，无需重复登录。");
                        return;

                    case ObservedGameScreen.CaptchaOrUnlock2FA:
                        PauseForCaptchaOr2FA();
                        return;

                    case ObservedGameScreen.NotRunning:
                        if (!launchIssued)
                        {
                            if (!cfg.AutoLaunchIfNotRunning)
                            {
                                Fail(
                                    "Game process is not running and auto-launch is disabled.",
                                    "游戏进程未运行且已禁用自动启动。");
                                return;
                            }

                            SetProgress(
                                AutoLoginState.LaunchingGame,
                                10,
                                "Launching Path of Exile 2...",
                                "正在启动流放之路 2...");

                            var exePath = string.IsNullOrWhiteSpace(cfg.GameExePath) && dryRun
                                ? "PathOfExile.exe"
                                : cfg.GameExePath;
                            AppendLog($"Launching game process: {exePath}");
                            host.LaunchGame(exePath, cfg.LaunchArgs);
                            launchIssued = true;
                            windowWaitSw.Restart();
                            windowWaitSimMs = 0;
                            continue;
                        }

                        if (!windowWaitSw.IsRunning) windowWaitSw.Start();
                        if (windowWaitSw.ElapsedMilliseconds >= windowWaitTimeoutMs || windowWaitSimMs >= windowWaitTimeoutMs)
                        {
                            Fail(
                                $"Timed out waiting for game process after {cfg.WindowWaitTimeoutSec}s.",
                                $"等待游戏进程启动超时（{cfg.WindowWaitTimeoutSec}秒）。");
                            return;
                        }
                        host.Sleep(250, ct);
                        windowWaitSimMs += 250;
                        break;

                    case ObservedGameScreen.WindowStarting:
                    case ObservedGameScreen.WindowMinimized:
                        SetProgress(
                            AutoLoginState.WaitingForWindow,
                            22,
                            "Waiting for game window...",
                            "正在等待或恢复游戏窗口...");

                        if (!restoreTried)
                        {
                            restoreTried = true;
                            if (host.TryRestoreMinimizedGameWindow())
                            {
                                host.Sleep(150, ct);
                                continue;
                            }
                        }

                        if (!windowWaitSw.IsRunning) windowWaitSw.Start();
                        if (windowWaitSw.ElapsedMilliseconds >= windowWaitTimeoutMs || windowWaitSimMs >= windowWaitTimeoutMs)
                        {
                            Fail(
                                $"Timed out waiting for game window after {cfg.WindowWaitTimeoutSec}s.",
                                $"等待游戏窗口超时（{cfg.WindowWaitTimeoutSec}秒）。");
                            return;
                        }
                        host.Sleep(250, ct);
                        windowWaitSimMs += 250;
                        break;

                    case ObservedGameScreen.LoginErrorModal:
                        if (loginSubmitted)
                        {
                            Fail(
                                $"Game login rejected: {obs.Snapshot.Detail}",
                                $"游戏提示登录失败：{obs.Snapshot.Detail}");
                            return;
                        }

                        if (staleModalDismissed)
                        {
                            Fail(
                                $"Could not dismiss existing game dialog: {obs.Snapshot.Detail}",
                                $"无法关闭当前游戏弹窗：{obs.Snapshot.Detail}");
                            return;
                        }

                        if (!windowFocused)
                        {
                            host.FocusWindow(obs.Hwnd);
                            host.Sleep(60, ct);
                            windowFocused = true;
                        }

                        AppendLog($"Dismissing existing PoE2 dialog before login: {obs.Snapshot.Detail}");
                        if (obs.Ui?.DialogConfirmButton is { Width: > 10f, Height: > 10f } btn)
                        {
                            var (bx, by) = Poe2Live.UiNodeToClientPixel(btn, obs.Ww, obs.Wh, obs.Ui.CanvasHeight);
                            host.Click(obs.Wx + bx, obs.Wy + by);
                            host.Sleep(120, ct);
                        }
                        else
                        {
                            host.PressEnter(ct);
                            host.Sleep(120, ct);
                        }
                        staleModalDismissed = true;
                        break;

                    case ObservedGameScreen.ConnectingOrQueue:
                        SetProgress(
                            AutoLoginState.WaitingForCharSelect,
                            74,
                            "Connecting to server / in login queue...",
                            "正在连接服务器 / 排队中，不会重复输账密...");

                        if (!loginWaitSw.IsRunning) loginWaitSw.Start();
                        if (loginWaitSw.ElapsedMilliseconds >= loginWaitTimeoutMs || loginWaitSimMs >= loginWaitTimeoutMs)
                        {
                            Fail(
                                $"Timed out while connecting / in queue after {cfg.LoginWaitTimeoutSec}s.",
                                $"连接服务器或排队超时（{cfg.LoginWaitTimeoutSec}秒）。");
                            return;
                        }
                        host.Sleep(150, ct);
                        loginWaitSimMs += 150;
                        break;

                    case ObservedGameScreen.LoginScreen:
                        if (!EnsureWindowReadyForInput(host, cfg, ref obs, ref windowFocused, ref windowSizeValidated, ct))
                            return;

                        if (!loginSubmitted)
                        {
                            if (!ValidateCredentialsForLogin(cfg, secretPassword))
                                return;

                            PerformCredentialLogin(host, cfg, secretPassword, obs, ct);
                            loginSubmitted = true;
                            loginWaitSw.Restart();
                            loginWaitSimMs = 0;
                            continue;
                        }

                        SetProgress(
                            AutoLoginState.WaitingForCharSelect,
                            76,
                            "Waiting for login response...",
                            "正在等待登录响应...");

                        if (!loginWaitSw.IsRunning) loginWaitSw.Start();
                        if (loginWaitSw.ElapsedMilliseconds >= loginWaitTimeoutMs || loginWaitSimMs >= loginWaitTimeoutMs)
                        {
                            Fail(
                                $"Still on login screen after {cfg.LoginWaitTimeoutSec}s (check credentials or network).",
                                $"等待登录响应超时（{cfg.LoginWaitTimeoutSec}秒），仍停留在登录界面，请检查账号密码或网络。");
                            return;
                        }
                        host.Sleep(150, ct);
                        loginWaitSimMs += 150;
                        break;

                    case ObservedGameScreen.CharacterSelectScreen:
                        if (!EnsureWindowReadyForInput(host, cfg, ref obs, ref windowFocused, ref windowSizeValidated, ct))
                            return;

                        if (!cfg.AutoSelectCharacter)
                        {
                            SetProgress(
                                AutoLoginState.EnteringGame,
                                90,
                                "On character select (auto-select disabled); waiting to enter game...",
                                "已在角色选择界面（未开启自动选人），等待进入游戏...");
                        }
                        else if (!charPlaySubmitted)
                        {
                            PerformCharacterSelectAndPlay(host, cfg, obs, ct);
                            charPlaySubmitted = true;
                            enterWaitSw.Restart();
                            enterWaitSimMs = 0;
                            continue;
                        }
                        else
                        {
                            SetProgress(
                                AutoLoginState.EnteringGame,
                                94,
                                "Entering game world...",
                                "正在进入游戏世界...");
                        }

                        if (!enterWaitSw.IsRunning) enterWaitSw.Start();
                        if (enterWaitSw.ElapsedMilliseconds >= enterWaitTimeoutMs || enterWaitSimMs >= enterWaitTimeoutMs)
                        {
                            Fail(
                                $"Timed out waiting to enter game after {cfg.EnterGameWaitTimeoutSec}s.",
                                $"等待进入游戏超时（{cfg.EnterGameWaitTimeoutSec}秒）。");
                            return;
                        }
                        host.Sleep(150, ct);
                        enterWaitSimMs += 150;
                        break;

                    case ObservedGameScreen.LoadingScreen:
                        SetProgress(
                            AutoLoginState.EnteringGame,
                            94,
                            "Loading into game world...",
                            "正在加载进入游戏世界...");

                        if (!enterWaitSw.IsRunning) enterWaitSw.Start();
                        if (enterWaitSw.ElapsedMilliseconds >= enterWaitTimeoutMs || enterWaitSimMs >= enterWaitTimeoutMs)
                        {
                            Fail(
                                $"Timed out waiting to enter game after {cfg.EnterGameWaitTimeoutSec}s.",
                                $"等待进入游戏超时（{cfg.EnterGameWaitTimeoutSec}秒）。");
                            return;
                        }
                        host.Sleep(150, ct);
                        enterWaitSimMs += 150;
                        break;

                    case ObservedGameScreen.UnknownUnattached:
                        if (!EnsureWindowReadyForInput(host, cfg, ref obs, ref windowFocused, ref windowSizeValidated, ct))
                            return;

                        if (!loginSubmitted)
                        {
                            if (!ValidateCredentialsForLogin(cfg, secretPassword))
                                return;

                            PerformCredentialLogin(host, cfg, secretPassword, obs, ct);
                            loginSubmitted = true;
                            loginWaitSw.Restart();
                            loginWaitSimMs = 0;
                            continue;
                        }

                        if (!unattachedLoginSettled)
                        {
                            SetProgress(
                                AutoLoginState.WaitingForCharSelect,
                                76,
                                "Waiting for character selection screen...",
                                "正在等待角色选择界面...");

                            if (loginWaitSw.ElapsedMilliseconds >= unattachedLoginWaitMs || loginWaitSimMs >= unattachedLoginWaitMs)
                            {
                                unattachedLoginSettled = true;
                                continue;
                            }

                            var stepMs = Math.Min(150, Math.Max(50, unattachedLoginWaitMs - loginWaitSimMs));
                            host.Sleep(stepMs, ct);
                            loginWaitSimMs += stepMs;
                            break;
                        }

                        if (cfg.AutoSelectCharacter && !charPlaySubmitted)
                        {
                            PerformCharacterSelectAndPlay(host, cfg, obs, ct);
                            charPlaySubmitted = true;
                            enterWaitSw.Restart();
                            enterWaitSimMs = 0;
                            continue;
                        }

                        SetProgress(
                            AutoLoginState.EnteringGame,
                            94,
                            "Entering game world...",
                            "正在进入游戏世界...");

                        if (!enterWaitSw.IsRunning) enterWaitSw.Start();
                        if (enterWaitSw.ElapsedMilliseconds >= enterWaitTimeoutMs || enterWaitSimMs >= enterWaitTimeoutMs)
                        {
                            Fail(
                                $"Timed out waiting to enter game after {cfg.EnterGameWaitTimeoutSec}s.",
                                $"等待进入游戏超时（{cfg.EnterGameWaitTimeoutSec}秒）。");
                            return;
                        }
                        host.Sleep(150, ct);
                        enterWaitSimMs += 150;
                        break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            MarkCancelled();
        }
        catch (ObjectDisposedException) when (ct.IsCancellationRequested)
        {
            MarkCancelled();
        }
        catch (Exception ex)
        {
            var safeMessage = ScrubSecret(ex.Message, secretPassword);
            Fail(
                $"Auto-login failed: {safeMessage}",
                $"自动登录失败：{safeMessage}");
        }
        finally
        {
            lock (_sync)
            {
                _running = false;
                if (ReferenceEquals(_cts, ownedCts))
                    _cts = null;
            }

            ownedCts.Dispose();
        }
    }

    private bool EnsureWindowReadyForInput(
        IAutoLoginHost host,
        RunConfigSnapshot cfg,
        ref ObservedState obs,
        ref bool windowFocused,
        ref bool windowSizeValidated,
        CancellationToken ct)
    {
        if (!windowFocused)
        {
            SetProgress(
                AutoLoginState.FocusingWindow,
                32,
                "Focusing game window...",
                "正在激活游戏窗口...");

            var focused = host.FocusWindow(obs.Hwnd);
            AppendLog(focused
                ? $"Focused game window (0x{obs.Hwnd:X}): ({obs.Wx},{obs.Wy}) {obs.Ww}x{obs.Wh}."
                : "FocusWindow returned false; continuing cautiously.");
            host.Sleep(60, ct);
            windowFocused = true;
            if (CheckAndHandleCaptchaOr2FA(host))
                return false;
        }

        if (windowSizeValidated)
            return true;

        var hwnd = obs.Hwnd;
        var wx = obs.Wx;
        var wy = obs.Wy;
        var ww = obs.Ww;
        var wh = obs.Wh;

        var matched = Math.Abs(ww - cfg.RequiredWindowWidth) <= cfg.WindowSizeTolerancePx &&
                      Math.Abs(wh - cfg.RequiredWindowHeight) <= cfg.WindowSizeTolerancePx;

        if (!matched && cfg.AutoResizeWindow)
        {
            AppendLog(
                $"Window size {ww}x{wh} does not match required {cfg.RequiredWindowWidth}x{cfg.RequiredWindowHeight}; attempting auto-resize... / 当前窗口尺寸 {ww}×{wh} 不符合要求的 {cfg.RequiredWindowWidth}×{cfg.RequiredWindowHeight}，正在尝试自动调整窗口尺寸...");
            var resized = host.ResizeWindow(hwnd, cfg.RequiredWindowWidth, cfg.RequiredWindowHeight);
            host.Sleep(350, ct);

            if (host.TryGetGameWindowRect(out var resizedHwnd, out var rwx, out var rwy, out var rww, out var rwh) &&
                rww > 100 && rwh > 100)
            {
                hwnd = resizedHwnd;
                wx = rwx;
                wy = rwy;
                ww = rww;
                wh = rwh;
            }

            matched = Math.Abs(ww - cfg.RequiredWindowWidth) <= cfg.WindowSizeTolerancePx &&
                      Math.Abs(wh - cfg.RequiredWindowHeight) <= cfg.WindowSizeTolerancePx;
            AppendLog(matched
                ? $"Auto-resize succeeded (resized={resized}): window is now {ww}x{wh}."
                : $"Auto-resize finished (resized={resized}), window is now {ww}x{wh}.");
        }

        SetLastWindowCheck(BuildWindowCheckSnapshot(
            windowFound: true,
            currentWidth: ww,
            currentHeight: wh,
            reqW: cfg.RequiredWindowWidth,
            reqH: cfg.RequiredWindowHeight,
            tol: cfg.WindowSizeTolerancePx));

        var hasLiveMemControls = obs.Snapshot.HasLiveMemoryUi &&
            (obs.Screen == ObservedGameScreen.LoginScreen || obs.Screen == ObservedGameScreen.CharacterSelectScreen);

        if (!matched && cfg.EnforceWindowSize && !hasLiveMemControls)
        {
            Fail(
                $"Aborted: game window is {ww}x{wh}, but required size is {cfg.RequiredWindowWidth}x{cfg.RequiredWindowHeight}. Resize the window or enable auto-resize.",
                $"已中止：当前游戏窗口尺寸为 {ww}×{wh}，要求固定为 {cfg.RequiredWindowWidth}×{cfg.RequiredWindowHeight}。请先调整窗口尺寸（或在页面点击一键调整）。");
            return false;
        }

        if (!matched && hasLiveMemControls)
            AppendLog($"Window is {ww}x{wh} (differs from {cfg.RequiredWindowWidth}x{cfg.RequiredWindowHeight}), using live PoE2 UI memory coordinates.");

        obs = obs with { Hwnd = hwnd, Wx = wx, Wy = wy, Ww = ww, Wh = wh };
        windowSizeValidated = true;
        return true;
    }

    private bool ValidateCredentialsForLogin(RunConfigSnapshot cfg, string secretPassword)
    {
        if (string.IsNullOrWhiteSpace(cfg.AccountEmail) || string.IsNullOrEmpty(secretPassword))
        {
            Fail(
                "Account email and password are required on the login screen.",
                "当前处于登录界面，请先配置账号邮箱和密码。");
            return false;
        }
        return true;
    }

    private void PerformCredentialLogin(
        IAutoLoginHost host,
        RunConfigSnapshot cfg,
        string secretPassword,
        ObservedState obs,
        CancellationToken ct)
    {
        int wx = obs.Wx, wy = obs.Wy, ww = obs.Ww, wh = obs.Wh;
        var loginUi = obs.Ui;

        // Email
        ct.ThrowIfCancellationRequested();
        SetProgress(AutoLoginState.EnteringEmail, 45, "Entering account email...", "正在输入登录邮箱...");
        if (host.TryGetGameWindowRect(out _, out var ewx, out var ewy, out var eww, out var ewh) && eww > 100 && ewh > 100)
        { wx = ewx; wy = ewy; ww = eww; wh = ewh; }
        var (emailX, emailY) = ResolveLiveOrRatioPoint(
            host, "email", wx, wy, ww, wh, cfg.EmailFieldX, cfg.EmailFieldY, out var emailSrc, loginUi);
        AppendLog($"Clicking email field ({emailX},{emailY}) [{emailSrc}] and typing {MaskEmail(cfg.AccountEmail)}.");
        host.Click(emailX, emailY);
        host.Sleep(40, ct);
        host.SelectAllAndClear(ct);
        host.Sleep(25, ct);
        host.TypeText(cfg.AccountEmail, ct);
        host.Sleep(40, ct);

        // Password
        ct.ThrowIfCancellationRequested();
        SetProgress(AutoLoginState.EnteringPassword, 58, "Entering account password...", "正在输入登录密码...");
        if (host.TryGetGameWindowRect(out _, out var pwx, out var pwy, out var pww, out var pwh) && pww > 100 && pwh > 100)
        { wx = pwx; wy = pwy; ww = pww; wh = pwh; }
        var (passX, passY) = ResolveLiveOrRatioPoint(
            host, "password", wx, wy, ww, wh, cfg.PasswordFieldX, cfg.PasswordFieldY, out var passSrc, loginUi);
        AppendLog($"Clicking password field ({passX},{passY}) [{passSrc}]. Entering password (******).");
        host.Click(passX, passY);
        host.Sleep(40, ct);
        host.SelectAllAndClear(ct);
        host.Sleep(25, ct);
        host.TypeText(secretPassword, ct);
        host.Sleep(40, ct);

        // Login button
        ct.ThrowIfCancellationRequested();
        SetProgress(AutoLoginState.ClickingLogin, 68, "Submitting login...", "正在点击登录...");
        if (host.TryGetGameWindowRect(out _, out var lwx, out var lwy, out var lww, out var lwh) && lww > 100 && lwh > 100)
        { wx = lwx; wy = lwy; ww = lww; wh = lwh; }
        var (loginX, loginY) = ResolveLiveOrRatioPoint(
            host, "login", wx, wy, ww, wh, cfg.LoginButtonX, cfg.LoginButtonY, out var loginSrc, loginUi);
        AppendLog($"Clicking login button ({loginX},{loginY}) [{loginSrc}].");
        host.Click(loginX, loginY);
        host.Sleep(150, ct);
    }

    private void PerformCharacterSelectAndPlay(
        IAutoLoginHost host,
        RunConfigSnapshot cfg,
        ObservedState obs,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        SetProgress(AutoLoginState.SelectingCharacter, 86, "Selecting character...", "正在选择角色...");

        int wx = obs.Wx, wy = obs.Wy, ww = obs.Ww, wh = obs.Wh;
        if (host.TryGetGameWindowRect(out _, out var nwx, out var nwy, out var nww, out var nwh) && nww > 100 && nwh > 100)
        { wx = nwx; wy = nwy; ww = nww; wh = nwh; }

        var charUi = obs.Ui ?? host.ReadLoginUi();
        var slotYRatio = Math.Clamp(cfg.CharFirstRowY + cfg.CharacterSlotIndex * cfg.CharRowStepY, 0.05, 0.95);
        var (charX, charY) = ResolveLiveOrRatioPoint(
            host, "char", wx, wy, ww, wh, cfg.CharListX, slotYRatio, out var charSrc, charUi, cfg.CharacterName, cfg.CharacterSlotIndex);
        var (playX, playY) = ResolveLiveOrRatioPoint(
            host, "play", wx, wy, ww, wh, cfg.PlayButtonX, cfg.PlayButtonY, out var playSrc, charUi);

        var charLabel = string.IsNullOrWhiteSpace(cfg.CharacterName)
            ? $"slot #{cfg.CharacterSlotIndex}"
            : $"slot #{cfg.CharacterSlotIndex} ({cfg.CharacterName})";

        AppendLog($"Selecting character {charLabel} at ({charX},{charY}) [{charSrc}].");
        host.Click(charX, charY);
        host.Sleep(100, ct);

        if (CheckAndHandleCaptchaOr2FA(host))
            return;

        AppendLog($"Clicking Play button ({playX},{playY}) [{playSrc}] and pressing Enter.");
        host.Click(playX, playY);
        host.Sleep(60, ct);
        host.PressEnter(ct);
    }

    private bool CheckAndHandleCaptchaOr2FA(IAutoLoginHost host)
    {
        if (!host.HasCaptchaOrTwoFactorPrompt())
            return false;

        PauseForCaptchaOr2FA();
        return true;
    }

    private void PauseForCaptchaOr2FA()
    {
        lock (_sync)
        {
            _running = false;
            _state = AutoLoginState.PausedForCaptchaOr2FA;
            _messageEn = "Paused: CAPTCHA or 2FA / email unlock verification detected. Please complete verification manually.";
            _messageZh = "已暂停：检测到人机验证或二次验证/邮箱解锁提示，请在游戏窗口中手动完成验证。";
            _lastError = string.Empty;
            AppendLogLocked("Paused for manual CAPTCHA/2FA/email-unlock verification.");
        }
    }

    private void SetProgress(AutoLoginState state, int progressPct, string messageEn, string messageZh)
    {
        lock (_sync)
        {
            _state = state;
            _progressPct = Math.Clamp(progressPct, 0, 100);
            _messageEn = messageEn;
            _messageZh = messageZh;
        }
    }

    private void CompleteInGame(string messageEn, string messageZh)
    {
        lock (_sync)
        {
            _running = false;
            _state = AutoLoginState.InGame;
            _progressPct = 100;
            _messageEn = messageEn;
            _messageZh = messageZh;
            _lastError = string.Empty;
            AppendLogLocked(messageEn);
        }
    }

    private void Fail(string messageEn, string messageZh)
    {
        lock (_sync)
        {
            _running = false;
            _state = AutoLoginState.Failed;
            _messageEn = messageEn;
            _messageZh = messageZh;
            _lastError = messageEn;
            AppendLogLocked($"Failed: {messageEn}");
        }
    }

    private void MarkCancelled()
    {
        lock (_sync)
        {
            var alreadyCancelled = _state == AutoLoginState.Cancelled;
            _running = false;
            _state = AutoLoginState.Cancelled;
            _messageEn = "Auto-login cancelled.";
            _messageZh = "自动登录已取消。";
            if (!alreadyCancelled)
                AppendLogLocked("Auto-login cancelled.");
        }
    }

    private void AppendLog(string message)
    {
        lock (_sync)
        {
            AppendLogLocked(message);
        }
    }

    private void AppendLogLocked(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        _logs.Enqueue(line);
        while (_logs.Count > MaxLogEntries)
            _logs.Dequeue();
    }

    private void SetLastWindowCheck(AutoLoginWindowCheckSnapshot snapshot)
    {
        lock (_sync)
        {
            _lastWindowCheck = snapshot;
        }
    }

    private static AutoLoginWindowCheckSnapshot BuildWindowCheckSnapshot(
        bool windowFound,
        int currentWidth,
        int currentHeight,
        int reqW,
        int reqH,
        int tol)
    {
        if (!windowFound)
        {
            return new AutoLoginWindowCheckSnapshot(
                WindowFound: false,
                CurrentWidth: 0,
                CurrentHeight: 0,
                RequiredWidth: reqW,
                RequiredHeight: reqH,
                TolerancePx: tol,
                SizeMatched: false,
                MessageEn: $"Game window not detected. Required client size: {reqW} x {reqH}.",
                MessageZh: $"未检测到游戏窗口。要求窗口客户区尺寸：{reqW} × {reqH}。");
        }

        var matched = Math.Abs(currentWidth - reqW) <= tol && Math.Abs(currentHeight - reqH) <= tol;
        var msgEn = matched
            ? $"Window size matched: {currentWidth} x {currentHeight} (required {reqW} x {reqH})."
            : $"Window size mismatch! Current: {currentWidth} x {currentHeight}, Required: {reqW} x {reqH} (±{tol}px).";
        var msgZh = matched
            ? $"窗口尺寸已匹配：{currentWidth} × {currentHeight}（要求 {reqW} × {reqH}）。"
            : $"窗口尺寸不匹配！当前：{currentWidth} × {currentHeight}，要求：{reqW} × {reqH}（容差 ±{tol}px）。";

        return new AutoLoginWindowCheckSnapshot(
            WindowFound: true,
            CurrentWidth: currentWidth,
            CurrentHeight: currentHeight,
            RequiredWidth: reqW,
            RequiredHeight: reqH,
            TolerancePx: tol,
            SizeMatched: matched,
            MessageEn: msgEn,
            MessageZh: msgZh);
    }

    private AutoLoginStatusSnapshot BuildStatusSnapshotLocked(
        AutoLoginWindowCheckSnapshot? windowCheck = null,
        AutoLoginObservationSnapshot? observation = null) =>
        new(
            Running: _running,
            DryRun: _dryRun,
            State: _state.ToString(),
            ProgressPct: _progressPct,
            MessageEn: _messageEn,
            MessageZh: _messageZh,
            LastError: _lastError,
            Logs: _logs.ToArray(),
            WindowCheck: windowCheck ?? _lastWindowCheck,
            Observation: observation ?? _lastObservation);

    private RunConfigSnapshot CaptureConfigSnapshotLocked() =>
        new(
            GameExePath: _config.GameExePath,
            LaunchArgs: _config.LaunchArgs,
            AccountEmail: _config.AccountEmail,
            CharacterName: _config.CharacterName,
            CharacterSlotIndex: _config.CharacterSlotIndex,
            AutoLaunchIfNotRunning: _config.AutoLaunchIfNotRunning,
            AutoSelectCharacter: _config.AutoSelectCharacter,
            WindowWaitTimeoutSec: _config.WindowWaitTimeoutSec,
            LoginWaitTimeoutSec: _config.LoginWaitTimeoutSec,
            CharSelectWaitTimeoutSec: _config.CharSelectWaitTimeoutSec,
            EnterGameWaitTimeoutSec: _config.EnterGameWaitTimeoutSec,
            EmailFieldX: _config.EmailFieldX,
            EmailFieldY: _config.EmailFieldY,
            PasswordFieldX: _config.PasswordFieldX,
            PasswordFieldY: _config.PasswordFieldY,
            LoginButtonX: _config.LoginButtonX,
            LoginButtonY: _config.LoginButtonY,
            CharListX: _config.CharListX,
            CharFirstRowY: _config.CharFirstRowY,
            CharRowStepY: _config.CharRowStepY,
            PlayButtonX: _config.PlayButtonX,
            PlayButtonY: _config.PlayButtonY,
            RequiredWindowWidth: _config.RequiredWindowWidth,
            RequiredWindowHeight: _config.RequiredWindowHeight,
            WindowSizeTolerancePx: _config.WindowSizeTolerancePx,
            EnforceWindowSize: _config.EnforceWindowSize,
            AutoResizeWindow: _config.AutoResizeWindow);

    private static (int X, int Y) ToScreen(int wx, int wy, int ww, int wh, double rx, double ry) =>
        (wx + (int)Math.Round(ww * rx), wy + (int)Math.Round(wh * ry));

    private static string MaskEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email))
            return "(empty)";

        var trimmed = email.Trim();
        var atIndex = trimmed.IndexOf('@');
        if (atIndex > 0)
        {
            var local = trimmed[..atIndex];
            var domain = trimmed[atIndex..];
            var prefixLen = Math.Min(2, local.Length);
            return $"{local[..prefixLen]}***{domain}";
        }

        return trimmed.Length <= 2 ? "***" : $"{trimmed[..2]}***";
    }

    private static string ScrubSecret(string text, string? secret)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(secret))
            return text ?? string.Empty;

        return text.Replace(secret, "******", StringComparison.Ordinal);
    }
}
