using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace POE2Radar.Overlay.Automation;

/// <summary>
/// Offline Windows DPAPI (<c>crypt32.dll</c>) secret protector bound to the current Windows user account.
/// </summary>
public static class DpapiSecretBox
{
    private const uint CRYPTPROTECT_UI_FORBIDDEN = 0x1;
    private const string Prefix = "DPAPI:";

    [StructLayout(LayoutKind.Sequential)]
    private struct DATA_BLOB
    {
        public int cbData;
        public nint pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DATA_BLOB pDataIn,
        string? szDataDescr,
        nint pOptionalEntropy,
        nint pvReserved,
        nint pPromptStruct,
        uint dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DATA_BLOB pDataIn,
        nint ppszDataDescr,
        nint pOptionalEntropy,
        nint pvReserved,
        nint pPromptStruct,
        uint dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint LocalFree(nint hMem);

    /// <summary>Encrypt UTF-8 plaintext with Windows DPAPI (CurrentUser scope, UI forbidden).</summary>
    public static string Protect(string plaintext)
    {
        if (string.IsNullOrEmpty(plaintext))
            return string.Empty;

        var plainBytes = Encoding.UTF8.GetBytes(plaintext);
        var inBlob = default(DATA_BLOB);
        var outBlob = default(DATA_BLOB);

        try
        {
            inBlob.cbData = plainBytes.Length;
            inBlob.pbData = Marshal.AllocHGlobal(plainBytes.Length);
            Marshal.Copy(plainBytes, 0, inBlob.pbData, plainBytes.Length);

            if (!CryptProtectData(
                    ref inBlob,
                    "POE2Radar.AutoLogin",
                    0,
                    0,
                    0,
                    CRYPTPROTECT_UI_FORBIDDEN,
                    out outBlob))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "DPAPI CryptProtectData failed.");
            }

            var cipherBytes = new byte[outBlob.cbData];
            if (outBlob.cbData > 0 && outBlob.pbData != 0)
                Marshal.Copy(outBlob.pbData, cipherBytes, 0, outBlob.cbData);

            return Prefix + Convert.ToBase64String(cipherBytes);
        }
        finally
        {
            Array.Clear(plainBytes);
            if (inBlob.pbData != 0)
            {
                if (inBlob.cbData > 0)
                    Marshal.Copy(plainBytes, 0, inBlob.pbData, Math.Min(plainBytes.Length, inBlob.cbData));
                Marshal.FreeHGlobal(inBlob.pbData);
            }
            if (outBlob.pbData != 0)
                LocalFree(outBlob.pbData);
        }
    }

    /// <summary>Decrypt a <c>DPAPI:</c>-prefixed Base64 secret back to UTF-8 plaintext.</summary>
    public static string Unprotect(string protectedText)
    {
        if (string.IsNullOrWhiteSpace(protectedText))
            return string.Empty;

        if (!protectedText.StartsWith(Prefix, StringComparison.Ordinal))
            throw new FormatException("Protected secret is missing the expected DPAPI prefix.");

        var payload = protectedText[Prefix.Length..].Trim();
        if (payload.Length == 0)
            return string.Empty;

        var cipherBytes = Convert.FromBase64String(payload);
        if (cipherBytes.Length == 0)
            return string.Empty;

        var inBlob = default(DATA_BLOB);
        var outBlob = default(DATA_BLOB);
        byte[]? plainBytes = null;

        try
        {
            inBlob.cbData = cipherBytes.Length;
            inBlob.pbData = Marshal.AllocHGlobal(cipherBytes.Length);
            Marshal.Copy(cipherBytes, 0, inBlob.pbData, cipherBytes.Length);

            if (!CryptUnprotectData(
                    ref inBlob,
                    0,
                    0,
                    0,
                    0,
                    CRYPTPROTECT_UI_FORBIDDEN,
                    out outBlob))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "DPAPI CryptUnprotectData failed.");
            }

            plainBytes = new byte[outBlob.cbData];
            if (outBlob.cbData > 0 && outBlob.pbData != 0)
                Marshal.Copy(outBlob.pbData, plainBytes, 0, outBlob.cbData);

            return Encoding.UTF8.GetString(plainBytes);
        }
        finally
        {
            if (plainBytes is not null)
                Array.Clear(plainBytes);

            if (outBlob.pbData != 0)
            {
                if (plainBytes is not null && outBlob.cbData > 0 && plainBytes.Length == outBlob.cbData)
                    Marshal.Copy(plainBytes, 0, outBlob.pbData, outBlob.cbData);
                LocalFree(outBlob.pbData);
            }
            if (inBlob.pbData != 0)
                Marshal.FreeHGlobal(inBlob.pbData);
        }
    }
}

/// <summary>
/// Safe JSON projection of <see cref="AutoLoginConfig"/> for API/UI responses.
/// Never exposes plaintext or encrypted password material.
/// </summary>
public sealed class AutoLoginConfigDto
{
    public string GameExePath { get; set; } = "";
    public string LaunchArgs { get; set; } = "";
    public string AccountEmail { get; set; } = "";
    public bool HasPassword { get; set; }
    public string PasswordMask { get; set; } = "";
    public string CharacterName { get; set; } = "";
    public int CharacterSlotIndex { get; set; }
    public bool AutoLaunchIfNotRunning { get; set; }
    public bool AutoSelectCharacter { get; set; }
    public int WindowWaitTimeoutSec { get; set; }
    public int LoginWaitTimeoutSec { get; set; }
    public int CharSelectWaitTimeoutSec { get; set; }
    public int EnterGameWaitTimeoutSec { get; set; }
    public double EmailFieldX { get; set; }
    public double EmailFieldY { get; set; }
    public double PasswordFieldX { get; set; }
    public double PasswordFieldY { get; set; }
    public double LoginButtonX { get; set; }
    public double LoginButtonY { get; set; }
    public double CharListX { get; set; }
    public double CharFirstRowY { get; set; }
    public double CharRowStepY { get; set; }
    public double PlayButtonX { get; set; }
    public double PlayButtonY { get; set; }
    public int RequiredWindowWidth { get; set; } = 1920;
    public int RequiredWindowHeight { get; set; } = 1080;
    public int WindowSizeTolerancePx { get; set; } = 8;
    public bool EnforceWindowSize { get; set; } = true;
    public bool AutoResizeWindow { get; set; } = false;
}

/// <summary>
/// Persistent configuration for Auto-Launch / Auto-Login / Character-Select automation.
/// Passwords are always encrypted via <see cref="DpapiSecretBox"/> before being stored.
/// </summary>
public sealed class AutoLoginConfig
{
    private const string DpapiPrefix = "DPAPI:";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private static readonly string[] DefaultGameExeCandidates =
    [
        @"C:\Program Files (x86)\Grinding Gear Games\Path of Exile 2 - poe2_production\PathOfExile.exe",
        @"C:\Program Files (x86)\Grinding Gear Games\Path of Exile 2\PathOfExile.exe",
        @"C:\Program Files (x86)\Steam\steamapps\common\Path of Exile 2\PathOfExileSteam.exe",
        @"D:\SteamLibrary\steamapps\common\Path of Exile 2\PathOfExileSteam.exe",
        @"E:\SteamLibrary\steamapps\common\Path of Exile 2\PathOfExileSteam.exe",
        @"C:\Program Files\Epic Games\PathOfExile2\PathOfExileEGS.exe",
        @"D:\Games\Path of Exile 2\PathOfExile.exe",
    ];

    private readonly object _ioLock = new();

    [JsonIgnore]
    public string FilePath { get; set; } = "";

    public string GameExePath { get; set; } = "";
    public string LaunchArgs { get; set; } = "";
    public string AccountEmail { get; set; } = "";
    public string EncryptedPassword { get; set; } = "";
    public string CharacterName { get; set; } = "";
    public int CharacterSlotIndex { get; set; } = 0;
    public bool AutoLaunchIfNotRunning { get; set; } = true;
    public bool AutoSelectCharacter { get; set; } = true;
    public int WindowWaitTimeoutSec { get; set; } = 60;
    public int LoginWaitTimeoutSec { get; set; } = 30;
    public int CharSelectWaitTimeoutSec { get; set; } = 30;
    public int EnterGameWaitTimeoutSec { get; set; } = 45;

    // Live-measured PoE2 1.0.0c normalized screen ratios (16:9 @ 1920x1080, verified against
    // login_state_root_control: username_textbox=(1422,1050), password_textbox=(1422,1140),
    // login_button=(1422.5,1352.5) on 2844.4x1600 canvas). Memory UI reading overrides these
    // automatically whenever attached to a live PoE2 process.
    public double EmailFieldX { get; set; } = 0.50;
    public double EmailFieldY { get; set; } = 0.6563;
    public double PasswordFieldX { get; set; } = 0.50;
    public double PasswordFieldY { get; set; } = 0.7125;
    public double LoginButtonX { get; set; } = 0.50;
    public double LoginButtonY { get; set; } = 0.8453;
    public double CharListX { get; set; } = 0.824;
    public double CharFirstRowY { get; set; } = 0.237;
    public double CharRowStepY { get; set; } = 0.100;
    public double PlayButtonX { get; set; } = 0.383;
    public double PlayButtonY { get; set; } = 0.901;
    public int RequiredWindowWidth { get; set; } = 1920;
    public int RequiredWindowHeight { get; set; } = 1080;
    public int WindowSizeTolerancePx { get; set; } = 8;
    public bool EnforceWindowSize { get; set; } = true;
    public bool AutoResizeWindow { get; set; } = false;

    [JsonIgnore]
    public bool HasPassword => !string.IsNullOrWhiteSpace(EncryptedPassword);

    /// <summary>
    /// Encrypt and store a password using Windows DPAPI, or clear it when null/empty.
    /// </summary>
    public void SetPassword(string? plainPassword)
    {
        EncryptedPassword = string.IsNullOrEmpty(plainPassword)
            ? string.Empty
            : DpapiSecretBox.Protect(plainPassword);
    }

    /// <summary>
    /// Attempt to decrypt the stored DPAPI password into memory.
    /// </summary>
    public bool TryGetDecryptedPassword(out string password)
    {
        password = string.Empty;
        if (!HasPassword)
            return false;

        try
        {
            var decrypted = DpapiSecretBox.Unprotect(EncryptedPassword);
            if (string.IsNullOrEmpty(decrypted))
                return false;

            password = decrypted;
            return true;
        }
        catch
        {
            password = string.Empty;
            return false;
        }
    }

    /// <summary>
    /// Create a safe DTO for UI/API serialization that never exposes the password.
    /// </summary>
    public AutoLoginConfigDto ToSafeDto() => new()
    {
        GameExePath = GameExePath,
        LaunchArgs = LaunchArgs,
        AccountEmail = AccountEmail,
        HasPassword = HasPassword,
        PasswordMask = HasPassword ? "••••••••" : string.Empty,
        CharacterName = CharacterName,
        CharacterSlotIndex = CharacterSlotIndex,
        AutoLaunchIfNotRunning = AutoLaunchIfNotRunning,
        AutoSelectCharacter = AutoSelectCharacter,
        WindowWaitTimeoutSec = WindowWaitTimeoutSec,
        LoginWaitTimeoutSec = LoginWaitTimeoutSec,
        CharSelectWaitTimeoutSec = CharSelectWaitTimeoutSec,
        EnterGameWaitTimeoutSec = EnterGameWaitTimeoutSec,
        EmailFieldX = EmailFieldX,
        EmailFieldY = EmailFieldY,
        PasswordFieldX = PasswordFieldX,
        PasswordFieldY = PasswordFieldY,
        LoginButtonX = LoginButtonX,
        LoginButtonY = LoginButtonY,
        CharListX = CharListX,
        CharFirstRowY = CharFirstRowY,
        CharRowStepY = CharRowStepY,
        PlayButtonX = PlayButtonX,
        PlayButtonY = PlayButtonY,
        RequiredWindowWidth = RequiredWindowWidth,
        RequiredWindowHeight = RequiredWindowHeight,
        WindowSizeTolerancePx = WindowSizeTolerancePx,
        EnforceWindowSize = EnforceWindowSize,
        AutoResizeWindow = AutoResizeWindow,
    };

    /// <summary>
    /// Load configuration from disk, returning defaults bound to <paramref name="filePath"/> when missing or unreadable.
    /// </summary>
    public static AutoLoginConfig Load(string filePath)
    {
        AutoLoginConfig? loaded = null;
        try
        {
            if (File.Exists(filePath))
            {
                var json = File.ReadAllText(filePath, Encoding.UTF8);
                loaded = JsonSerializer.Deserialize<AutoLoginConfig>(json, JsonOptions);
            }
        }
        catch
        {
            loaded = null;
        }

        var config = loaded ?? new AutoLoginConfig();
        config.FilePath = filePath;
        config.MigrateLegacyGuessedDefaults();
        config.Normalize();
        return config;
    }

    /// <summary>
    /// Upgrade configs that still carry the pre-measurement guessed login ratios
    /// (0.53 / 0.60 / 0.67) to the live-verified PoE2 1.0.0c coordinates while leaving
    /// any user-calibrated ratios untouched.
    /// </summary>
    private void MigrateLegacyGuessedDefaults()
    {
        static bool Near(double a, double b) => Math.Abs(a - b) < 0.0005;
        if (Near(EmailFieldX, 0.50) && Near(EmailFieldY, 0.53) &&
            Near(PasswordFieldX, 0.50) && Near(PasswordFieldY, 0.60) &&
            Near(LoginButtonX, 0.50) && Near(LoginButtonY, 0.67))
        {
            EmailFieldY = 0.6563;
            PasswordFieldY = 0.7125;
            LoginButtonY = 0.8453;
        }
        if (Near(CharListX, 0.80) && Near(CharFirstRowY, 0.24) &&
            Near(CharRowStepY, 0.085) && Near(PlayButtonX, 0.80) && Near(PlayButtonY, 0.89))
        {
            CharListX = 0.824;
            CharFirstRowY = 0.237;
            CharRowStepY = 0.100;
            PlayButtonX = 0.383;
            PlayButtonY = 0.901;
        }
    }

    /// <summary>
    /// Atomically persist configuration to <see cref="FilePath"/> using a temporary file rename.
    /// </summary>
    public void Save()
    {
        if (string.IsNullOrWhiteSpace(FilePath))
            throw new InvalidOperationException("AutoLoginConfig.FilePath is not set.");

        Save(FilePath);
    }

    /// <summary>
    /// Atomically persist configuration to <paramref name="filePath"/> using a temporary file rename.
    /// </summary>
    public void Save(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("File path must not be empty.", nameof(filePath));

        lock (_ioLock)
        {
            FilePath = filePath;

            if (!string.IsNullOrWhiteSpace(EncryptedPassword) &&
                !EncryptedPassword.StartsWith(DpapiPrefix, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Refusing to persist unencrypted password material.");
            }

            Normalize();

            var dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var json = JsonSerializer.Serialize(this, JsonOptions);
            var tmpPath = $"{filePath}.{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllText(tmpPath, json, Encoding.UTF8);
                File.Move(tmpPath, filePath, overwrite: true);
            }
            catch
            {
                try
                {
                    if (File.Exists(tmpPath))
                        File.Delete(tmpPath);
                }
                catch { }
                throw;
            }
        }
    }

    /// <summary>
    /// Detect Path of Exile 2 executable path: inspects any running PoE2 process first,
    /// then probes common installation paths (read-only checks).
    /// </summary>
    public static string? AutoDetectGameExePath()
    {
        string[] runningNames =
        [
            "PathOfExile",
            "PathOfExileSteam",
            "PathOfExileEGS",
            "PathOfExile_x64",
            "PathOfExile_x64Steam",
        ];
        foreach (var procName in runningNames)
        {
            System.Diagnostics.Process[] procs;
            try { procs = System.Diagnostics.Process.GetProcessesByName(procName); }
            catch { continue; }
            try
            {
                foreach (var p in procs)
                {
                    try
                    {
                        var path = p.MainModule?.FileName;
                        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                            return path;
                    }
                    catch { }
                }
            }
            finally
            {
                foreach (var p in procs) { try { p.Dispose(); } catch { } }
            }
        }

        foreach (var candidate in DefaultGameExeCandidates)
        {
            if (File.Exists(candidate))
                return candidate;
        }
        return null;
    }

    private void Normalize()
    {
        GameExePath ??= string.Empty;
        LaunchArgs ??= string.Empty;
        AccountEmail ??= string.Empty;
        EncryptedPassword ??= string.Empty;
        CharacterName ??= string.Empty;

        if (!string.IsNullOrWhiteSpace(EncryptedPassword) &&
            !EncryptedPassword.StartsWith(DpapiPrefix, StringComparison.Ordinal))
        {
            EncryptedPassword = string.Empty;
        }

        CharacterSlotIndex = Math.Max(0, CharacterSlotIndex);
        WindowWaitTimeoutSec = Math.Clamp(WindowWaitTimeoutSec, 1, 600);
        LoginWaitTimeoutSec = Math.Clamp(LoginWaitTimeoutSec, 1, 600);
        CharSelectWaitTimeoutSec = Math.Clamp(CharSelectWaitTimeoutSec, 1, 600);
        EnterGameWaitTimeoutSec = Math.Clamp(EnterGameWaitTimeoutSec, 1, 600);

        EmailFieldX = Math.Clamp(EmailFieldX, 0.0, 1.0);
        EmailFieldY = Math.Clamp(EmailFieldY, 0.0, 1.0);
        PasswordFieldX = Math.Clamp(PasswordFieldX, 0.0, 1.0);
        PasswordFieldY = Math.Clamp(PasswordFieldY, 0.0, 1.0);
        LoginButtonX = Math.Clamp(LoginButtonX, 0.0, 1.0);
        LoginButtonY = Math.Clamp(LoginButtonY, 0.0, 1.0);
        CharListX = Math.Clamp(CharListX, 0.0, 1.0);
        CharFirstRowY = Math.Clamp(CharFirstRowY, 0.0, 1.0);
        CharRowStepY = Math.Clamp(CharRowStepY, 0.0, 1.0);
        PlayButtonX = Math.Clamp(PlayButtonX, 0.0, 1.0);
        PlayButtonY = Math.Clamp(PlayButtonY, 0.0, 1.0);

        RequiredWindowWidth = Math.Clamp(RequiredWindowWidth, 640, 7680);
        RequiredWindowHeight = Math.Clamp(RequiredWindowHeight, 480, 4320);
        WindowSizeTolerancePx = Math.Clamp(WindowSizeTolerancePx, 0, 100);
    }
}
