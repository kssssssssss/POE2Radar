using System.Collections.Concurrent;

namespace POE2Radar.Overlay.Scripting;

public sealed record SideEffectInterception(
    DateTime TimestampUtc,
    string Capability,
    string Detail,
    bool TerminatedRound);

/// <summary>
/// Host capability boundary enforced in QA test mode to guarantee a campaign script
/// cannot silently trigger forbidden side effects (auto-rules, level-up progression,
/// passive allocation, looting, resurrecting, zone transitions, or NPC/town mutations).
/// </summary>
public sealed class ScriptTestGuard
{
    private readonly ConcurrentQueue<SideEffectInterception> _interceptions = new();
    private volatile bool _violated;
    private string? _firstViolation;

    public bool Enabled { get; }
    public bool TerminateOnFirstViolation { get; }
    public bool AllowCombatAndMovementOnly { get; }
    public bool Violated => _violated;
    public string? FirstViolation => _firstViolation;

    public ScriptTestGuard(bool enabled = false, bool terminateOnFirstViolation = true, bool allowCombatAndMovementOnly = true)
    {
        Enabled = enabled;
        TerminateOnFirstViolation = terminateOnFirstViolation;
        AllowCombatAndMovementOnly = allowCombatAndMovementOnly;
    }

    /// <summary>
    /// Checks whether a host side-effect capability is permitted.
    /// Returns true if allowed; returns false (and optionally throws <see cref="OperationCanceledException"/>
    /// to terminate the round immediately) if blocked by QA test mode.
    /// </summary>
    public bool CheckAllowed(string capability, string detail, Action<string>? log = null, CancellationTokenSource? roundCts = null)
    {
        if (!Enabled) return true;

        var entry = new SideEffectInterception(DateTime.UtcNow, capability, detail, TerminateOnFirstViolation);
        _interceptions.Enqueue(entry);
        while (_interceptions.Count > 200) _interceptions.TryDequeue(out _);

        log?.Invoke($"[QA-GUARD] 拦截越界宿主副作用: {capability} ({detail})");

        if (TerminateOnFirstViolation)
        {
            _violated = true;
            _firstViolation ??= $"{capability}: {detail}";
            try { roundCts?.Cancel(); } catch { }
            throw new OperationCanceledException($"QA side-effect guard blocked '{capability}': {detail}");
        }

        return false;
    }

    public IReadOnlyList<SideEffectInterception> Snapshot() => _interceptions.ToArray();
}

/// <summary>
/// Structured configuration for managed QA runs (<c>--qa-test-mode</c> / <c>--offline-test-host</c>).
/// </summary>
public sealed class QaHostOptions
{
    public bool QaTestMode { get; init; }
    public bool OfflineTestHost { get; init; }
    public bool TerminateOnSideEffect { get; init; } = true;
    public int Port { get; init; } = 7777;
    public string InstanceId { get; init; } = "";
    public string ShutdownEventName { get; init; } = "";
    public string AbortFlagPath { get; init; } = "";
    public string HeartbeatFilePath { get; init; } = "";
    public int HeartbeatTimeoutSec { get; init; } = 0;
    public string ScriptsDir { get; init; } = "";
    public IReadOnlySet<string> ScriptWhitelist { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public string OfflineScenarioName { get; init; } = "act1_beira";
    public int SimulateStuckStopMs { get; init; } = 0;
}
