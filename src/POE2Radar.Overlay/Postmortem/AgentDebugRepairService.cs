using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using POE2Radar.Core.Combat;
using POE2Radar.Core.Time;
using POE2Radar.Overlay.Combat;
using POE2Radar.Overlay.Scripting;

namespace POE2Radar.Overlay.Postmortem;

public sealed class AgentDebugRepairService
{
    private const int MaxTopTimelineEvents = 25;
    private const int MaxRecentLogs = 30;
    private const int MaxLcsMatrixCells = 2_000_000;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly FlightRecorderService _flightRecorder;
    private readonly ScriptEngine _scriptEngine;
    private readonly CombatConfigHub _combatHub;
    private readonly IClock _clock;
    private readonly string _patchesDir;
    private readonly string _normalizedPatchesRoot;
    private readonly string _backupsDir;
    private readonly object _patchLock = new();

    public FlightRecorderService FlightRecorder => _flightRecorder;
    public RegressionFixtureStore Regressions { get; }

    public AgentDebugRepairService(
        FlightRecorderService flightRecorder,
        ScriptEngine scriptEngine,
        CombatConfigHub combatHub,
        string postmortemRootDir,
        IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(flightRecorder);
        ArgumentNullException.ThrowIfNull(scriptEngine);
        ArgumentNullException.ThrowIfNull(combatHub);
        ArgumentException.ThrowIfNullOrWhiteSpace(postmortemRootDir);

        _flightRecorder = flightRecorder;
        _scriptEngine = scriptEngine;
        _combatHub = combatHub;
        _clock = clock ?? SystemClock.Instance;

        var fullRoot = Path.GetFullPath(postmortemRootDir);
        Regressions = new RegressionFixtureStore(Path.Combine(fullRoot, "regression_fixtures"));
        _patchesDir = Path.GetFullPath(Path.Combine(fullRoot, "patches"));
        _normalizedPatchesRoot = _patchesDir.EndsWith(Path.DirectorySeparatorChar)
            ? _patchesDir
            : _patchesDir + Path.DirectorySeparatorChar;
        _backupsDir = Path.Combine(_patchesDir, "backups");
        Directory.CreateDirectory(_patchesDir);
    }

    // -------------------------------------------------------------------------
    // ACI Incident Investigation & Counterfactual Replay
    // -------------------------------------------------------------------------

    public object? InspectIncident(string incidentId, long lookbackMs = 5000)
    {
        var bundle = LoadIncidentSafe(incidentId);
        if (bundle is null) return null;

        var blame = PostmortemBlameAnalyzer.Analyze(bundle, lookbackMs);
        var timeline = blame.TimeTravelTimeline;
        var topTimeline = timeline.Count <= MaxTopTimelineEvents
            ? timeline
            : timeline.Skip(timeline.Count - MaxTopTimelineEvents).ToArray();

        return new
        {
            incidentId = bundle.IncidentId,
            triggerKind = bundle.TriggerKind,
            triggerSummary = bundle.TriggerSummary,
            areaCode = bundle.AreaCode,
            scriptName = bundle.ScriptName,
            scriptLine = bundle.ScriptLine,
            frameCount = bundle.Frames.Count,
            blame,
            topTimeline,
        };
    }

    public IReadOnlyList<TimeTravelEvent>? QueryTimeTravel(
        string incidentId,
        long lookbackMs = 5000,
        string? channel = null)
    {
        var bundle = LoadIncidentSafe(incidentId);
        if (bundle is null) return null;

        return PostmortemBlameAnalyzer.QueryTimeTravel(bundle, lookbackMs, channel);
    }

    public MinimizedReplayFixture? MinimizeIncident(string incidentId, long maxWindowMs = 5000)
    {
        var bundle = LoadIncidentSafe(incidentId);
        if (bundle is null) return null;

        return IncidentMinimizerAndReplay.MinimizeToFixture(bundle, maxWindowMs);
    }

    public MinimizedReplayFixture? PromoteIncidentToRegression(string incidentId, long maxWindowMs = 5000)
    {
        var fixture = MinimizeIncident(incidentId, maxWindowMs);
        if (fixture is null) return null;

        Regressions.Promote(fixture);
        return fixture;
    }

    public CounterfactualReplayResult? RunCounterfactual(
        string incidentId,
        CombatStrategyProfile baselineProfile,
        CombatStrategyProfile candidateProfile,
        long maxWindowMs = 5000)
    {
        ArgumentNullException.ThrowIfNull(baselineProfile);
        ArgumentNullException.ThrowIfNull(candidateProfile);

        var fixture = MinimizeIncident(incidentId, maxWindowMs);
        if (fixture is null) return null;

        return IncidentMinimizerAndReplay.RunCounterfactualReplay(fixture, baselineProfile, candidateProfile);
    }

    // -------------------------------------------------------------------------
    // DAP-like Live Script Debugger Control
    // -------------------------------------------------------------------------

    public AciDebugStateSnapshot CaptureAciDebugState()
    {
        var status = _scriptEngine.GetStatus();
        var conditionalBreakpoints = _scriptEngine.GetConditionalBreakpoints();
        var watchdog = _flightRecorder.Watchdog.LastTriggered;
        var recentLogs = status.Logs.Count <= MaxRecentLogs
            ? status.Logs
            : status.Logs.Skip(status.Logs.Count - MaxRecentLogs).ToArray();

        return new AciDebugStateSnapshot(
            Running: status.Running,
            Paused: status.Paused,
            DryRun: status.DryRun,
            DebugMode: status.DebugMode,
            State: status.State,
            ScriptName: status.ScriptName,
            Step: status.Step,
            CurrentLine: status.CurrentLine,
            ErrorLine: status.ErrorLine,
            LastError: status.LastError,
            Breakpoints: status.Breakpoints,
            ConditionalBreakpoints: conditionalBreakpoints,
            CallStack: status.CallStack,
            Variables: status.Variables,
            Watchdog: watchdog,
            RecentLogs: recentLogs);
    }

    public void SetBreakpoint(int line, string? condition = null)
        => _scriptEngine.SetConditionalBreakpoint(line, condition);

    public bool RemoveBreakpoint(int line)
        => _scriptEngine.RemoveConditionalBreakpoint(line);

    public void Pause() => _scriptEngine.Pause();
    public void Continue() => _scriptEngine.Continue();
    public void StepOver() => _scriptEngine.StepOver();
    public void StepInto() => _scriptEngine.StepInto();
    public void StepOut() => _scriptEngine.StepOut();

    public DebugEvalResult Eval(string expression, int timeoutMs = 3000)
    {
        if (timeoutMs <= 0)
            return new DebugEvalResult(false, "", "invalid_timeout");
        return _scriptEngine.Evaluate(expression, allowInput: false);
    }

    // -------------------------------------------------------------------------
    // Controlled APR Repair Gate (Propose -> Verify -> Approve/Reject)
    // -------------------------------------------------------------------------

    public RepairPatchProposal ProposeAndVerifyScriptPatch(
        string incidentId,
        string scriptName,
        string patchedCode,
        string description,
        string descriptionZh,
        Func<string, (bool Resolved, string Summary)>? sandboxVerifier = null,
        Func<(bool Passed, string Summary)>? regressionGateRunner = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptName);

        var now = _clock.UtcNow;
        var patchId = CreatePatchId(now);
        var safeTargetName = Path.GetFileName(scriptName.Trim());
        var original = _scriptEngine.Storage.Read(safeTargetName) ?? "";
        var candidate = patchedCode ?? "";
        var unifiedDiff = BuildUnifiedDiff(safeTargetName, original, candidate);

        var syn = ScriptEngine.ValidateSyntax(candidate);
        RepairPatchProposal proposal;

        if (!syn.Ok)
        {
            proposal = new RepairPatchProposal(
                PatchId: patchId,
                IncidentId: incidentId ?? "",
                TargetKind: "script",
                TargetName: safeTargetName,
                Description: description ?? "",
                DescriptionZh: descriptionZh ?? "",
                OriginalContent: original,
                PatchedContent: candidate,
                UnifiedDiff: unifiedDiff,
                CreatedAtUtc: now,
                Status: RepairPatchStatus.GateFailed,
                VerificationSummary: $"syntax_error:line={syn.Line}:{syn.Error}",
                CounterfactualResult: null,
                SyntaxValid: false,
                IncidentReproResolved: false,
                RegressionGatePassed: false,
                RegressionGateSummary: "skipped_due_to_syntax_error");
        }
        else
        {
            (bool reproResolved, string reproSummary) = RunSandboxVerifier(original, candidate, sandboxVerifier);

            var activeProfile = _combatHub.ResolveActiveProfile(out _, out _);
            var (regPassed, regSummary) = RunRegressionGate(activeProfile, regressionGateRunner);

            var gatePassed = syn.Ok && reproResolved && regPassed;
            proposal = new RepairPatchProposal(
                PatchId: patchId,
                IncidentId: incidentId ?? "",
                TargetKind: "script",
                TargetName: safeTargetName,
                Description: description ?? "",
                DescriptionZh: descriptionZh ?? "",
                OriginalContent: original,
                PatchedContent: candidate,
                UnifiedDiff: unifiedDiff,
                CreatedAtUtc: now,
                Status: gatePassed ? RepairPatchStatus.GatePassed : RepairPatchStatus.GateFailed,
                VerificationSummary: $"{reproSummary} | reg: {regSummary}",
                CounterfactualResult: null,
                SyntaxValid: true,
                IncidentReproResolved: reproResolved,
                RegressionGatePassed: regPassed,
                RegressionGateSummary: regSummary);
        }

        PersistPatch(proposal);
        return proposal;
    }

    public RepairPatchProposal ProposeAndVerifyCombatProfilePatch(
        string incidentId,
        CombatStrategyProfile baselineProfile,
        CombatStrategyProfile candidateProfile,
        string description,
        string descriptionZh,
        Func<(bool Passed, string Summary)>? regressionGateRunner = null)
    {
        ArgumentNullException.ThrowIfNull(baselineProfile);
        ArgumentNullException.ThrowIfNull(candidateProfile);

        var now = _clock.UtcNow;
        var patchId = CreatePatchId(now);
        var targetName = string.IsNullOrWhiteSpace(candidateProfile.Id) ? baselineProfile.Id : candidateProfile.Id;
        var originalJson = JsonSerializer.Serialize(baselineProfile, JsonOptions);
        var candidateJson = JsonSerializer.Serialize(candidateProfile, JsonOptions);
        var unifiedDiff = BuildUnifiedDiff($"{targetName}.json", originalJson, candidateJson);

        var bundle = LoadIncidentSafe(incidentId);
        RepairPatchProposal proposal;

        if (bundle is null)
        {
            proposal = new RepairPatchProposal(
                PatchId: patchId,
                IncidentId: incidentId ?? "",
                TargetKind: "combat_profile",
                TargetName: targetName,
                Description: description ?? "",
                DescriptionZh: descriptionZh ?? "",
                OriginalContent: originalJson,
                PatchedContent: candidateJson,
                UnifiedDiff: unifiedDiff,
                CreatedAtUtc: now,
                Status: RepairPatchStatus.GateFailed,
                VerificationSummary: $"incident_not_found:{incidentId}",
                CounterfactualResult: null,
                SyntaxValid: true,
                IncidentReproResolved: false,
                RegressionGatePassed: false,
                RegressionGateSummary: "skipped_missing_incident");
        }
        else
        {
            var fixture = IncidentMinimizerAndReplay.MinimizeToFixture(bundle, maxWindowMs: 5000);
            var cf = IncidentMinimizerAndReplay.RunCounterfactualReplay(fixture, baselineProfile, candidateProfile);
            var reproResolved = cf.CandidateSurvived && cf.ImprovedOverBaseline;

            var (regPassed, regSummary) = RunRegressionGate(candidateProfile, regressionGateRunner);
            var gatePassed = reproResolved && regPassed;

            proposal = new RepairPatchProposal(
                PatchId: patchId,
                IncidentId: bundle.IncidentId,
                TargetKind: "combat_profile",
                TargetName: targetName,
                Description: description ?? "",
                DescriptionZh: descriptionZh ?? "",
                OriginalContent: originalJson,
                PatchedContent: candidateJson,
                UnifiedDiff: unifiedDiff,
                CreatedAtUtc: now,
                Status: gatePassed ? RepairPatchStatus.GatePassed : RepairPatchStatus.GateFailed,
                VerificationSummary: $"{cf.DeltaSummary} | reg: {regSummary}",
                CounterfactualResult: cf,
                SyntaxValid: true,
                IncidentReproResolved: reproResolved,
                RegressionGatePassed: regPassed,
                RegressionGateSummary: regSummary);
        }

        PersistPatch(proposal);
        return proposal;
    }

    public IReadOnlyList<RepairPatchProposal> ListPatches()
    {
        lock (_patchLock)
        {
            if (!Directory.Exists(_patchesDir))
                return Array.Empty<RepairPatchProposal>();

            var list = new List<RepairPatchProposal>();
            foreach (var file in Directory.GetFiles(_patchesDir, "*.json", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    var text = File.ReadAllText(file, Encoding.UTF8);
                    var item = JsonSerializer.Deserialize<RepairPatchProposal>(text, JsonOptions);
                    if (item is not null && !string.IsNullOrWhiteSpace(item.PatchId))
                        list.Add(item);
                }
                catch
                {
                    // Skip malformed patch files
                }
            }

            list.Sort((a, b) =>
            {
                var cmp = b.CreatedAtUtc.CompareTo(a.CreatedAtUtc);
                return cmp != 0 ? cmp : string.Compare(a.PatchId, b.PatchId, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }
    }

    public RepairPatchProposal? LoadPatch(string patchId)
    {
        var path = ResolveSafePatchPath(patchId);
        if (path is null) return null;

        lock (_patchLock)
        {
            return LoadPatchFromPathLocked(path);
        }
    }

    public (bool Ok, string Message, RepairPatchProposal? Patch) ApproveAndApplyPatch(string patchId)
    {
        var path = ResolveSafePatchPath(patchId);
        if (path is null)
            return (false, "invalid_patch_id", null);

        lock (_patchLock)
        {
            var patch = LoadPatchFromPathLocked(path);
            if (patch is null)
                return (false, "patch_not_found", null);

            if (patch.Status != RepairPatchStatus.GatePassed)
                return (false, $"patch_not_gate_passed:{patch.Status}", patch);

            string? backupPath;
            var stamp = _clock.UtcNow.ToString("yyyyMMdd_HHmmss_fff");

            if (string.Equals(patch.TargetKind, "script", StringComparison.OrdinalIgnoreCase))
            {
                var existing = _scriptEngine.Storage.Read(patch.TargetName) ?? "";
                Directory.CreateDirectory(_backupsDir);
                var safeName = IncidentMinimizerAndReplay.SanitizeSafeId(patch.TargetName, "script");
                backupPath = Path.Combine(_backupsDir, $"{safeName}_{stamp}.bak");
                File.WriteAllText(backupPath, existing, Encoding.UTF8);

                _scriptEngine.Storage.Save(patch.TargetName, patch.PatchedContent);
            }
            else if (string.Equals(patch.TargetKind, "combat_profile", StringComparison.OrdinalIgnoreCase))
            {
                CombatStrategyProfile? profile;
                try
                {
                    profile = JsonSerializer.Deserialize<CombatStrategyProfile>(patch.PatchedContent, JsonOptions);
                }
                catch (Exception ex)
                {
                    return (false, $"invalid_combat_profile_json:{ex.Message}", patch);
                }

                if (profile is null)
                    return (false, "invalid_combat_profile_json:null", patch);

                Directory.CreateDirectory(_backupsDir);
                var existingProfile = _combatHub.Profiles.Get(profile.Id);
                var safeName = IncidentMinimizerAndReplay.SanitizeSafeId(profile.Id, "profile");
                backupPath = Path.Combine(_backupsDir, $"{safeName}_{stamp}.bak");
                var existingJson = existingProfile is not null
                    ? JsonSerializer.Serialize(existingProfile, JsonOptions)
                    : patch.OriginalContent;
                File.WriteAllText(backupPath, existingJson, Encoding.UTF8);

                var saved = _combatHub.Profiles.Save(profile);
                _combatHub.NotifyProfileSaved(saved.Id);
            }
            else
            {
                return (false, $"unsupported_target_kind:{patch.TargetKind}", patch);
            }

            var updated = patch with
            {
                Status = RepairPatchStatus.Applied,
                BackupPath = backupPath,
            };
            PersistPatchLocked(path, updated);
            return (true, "applied", updated);
        }
    }

    public (bool Ok, string Message, RepairPatchProposal? Patch) RejectPatch(string patchId)
    {
        var path = ResolveSafePatchPath(patchId);
        if (path is null)
            return (false, "invalid_patch_id", null);

        lock (_patchLock)
        {
            var patch = LoadPatchFromPathLocked(path);
            if (patch is null)
                return (false, "patch_not_found", null);

            if (patch.Status == RepairPatchStatus.Applied)
                return (false, "patch_already_applied", patch);

            var updated = patch with { Status = RepairPatchStatus.Rejected };
            PersistPatchLocked(path, updated);
            return (true, "rejected", updated);
        }
    }

    public static string BuildUnifiedDiff(string fileName, string originalText, string patchedText)
    {
        var label = string.IsNullOrWhiteSpace(fileName) ? "patch" : Path.GetFileName(fileName);
        var a = SplitLines(originalText);
        var b = SplitLines(patchedText);

        var sb = new StringBuilder();
        sb.AppendLine($"--- a/{label}");
        sb.AppendLine($"+++ b/{label}");

        if (a.SequenceEqual(b, StringComparer.Ordinal))
            return sb.ToString();

        var ops = ComputeLineDiffOps(a, b);
        const int context = 3;

        int i = 0;
        while (i < ops.Count)
        {
            while (i < ops.Count && ops[i].Kind == ' ') i++;
            if (i >= ops.Count) break;

            int hunkStart = Math.Max(0, i - context);
            int hunkEnd = i;
            while (hunkEnd < ops.Count)
            {
                if (ops[hunkEnd].Kind != ' ')
                {
                    hunkEnd++;
                    continue;
                }

                int runEnd = hunkEnd;
                while (runEnd < ops.Count && ops[runEnd].Kind == ' ') runEnd++;

                if (runEnd < ops.Count && runEnd - hunkEnd <= context * 2)
                {
                    hunkEnd = runEnd;
                }
                else
                {
                    hunkEnd = Math.Min(ops.Count, hunkEnd + context);
                    break;
                }
            }

            int oldStart = 1;
            int newStart = 1;
            for (int k = 0; k < hunkStart; k++)
            {
                if (ops[k].Kind != '+') oldStart++;
                if (ops[k].Kind != '-') newStart++;
            }

            int oldCount = 0;
            int newCount = 0;
            for (int k = hunkStart; k < hunkEnd; k++)
            {
                if (ops[k].Kind != '+') oldCount++;
                if (ops[k].Kind != '-') newCount++;
            }

            sb.AppendLine($"@@ -{oldStart},{oldCount} +{newStart},{newCount} @@");
            for (int k = hunkStart; k < hunkEnd; k++)
                sb.Append(ops[k].Kind).AppendLine(ops[k].Line);

            i = hunkEnd;
        }

        return sb.ToString();
    }

    // -------------------------------------------------------------------------
    // Internal Helpers
    // -------------------------------------------------------------------------

    private IncidentBundle? LoadIncidentSafe(string? incidentId)
    {
        if (!IncidentMinimizerAndReplay.IsSafeIdStrict(incidentId))
            return null;

        return _flightRecorder.Store.Load(incidentId!.Trim());
    }

    private static (bool Resolved, string Summary) RunSandboxVerifier(
        string original,
        string candidate,
        Func<string, (bool Resolved, string Summary)>? sandboxVerifier)
    {
        if (sandboxVerifier is not null)
        {
            try
            {
                var result = sandboxVerifier(candidate);
                return (result.Resolved, string.IsNullOrWhiteSpace(result.Summary)
                    ? (result.Resolved ? "verifier_passed" : "verifier_failed")
                    : result.Summary);
            }
            catch (Exception ex)
            {
                return (false, $"verifier_exception:{ex.GetType().Name}:{ex.Message}");
            }
        }

        if (string.IsNullOrWhiteSpace(candidate)
            || string.Equals(NormalizeNewlines(original), NormalizeNewlines(candidate), StringComparison.Ordinal))
        {
            return (false, "empty_or_noop_patch");
        }

        return (true, "syntax_and_static_ok");
    }

    private (bool Passed, string Summary) RunRegressionGate(
        CombatStrategyProfile profile,
        Func<(bool Passed, string Summary)>? regressionGateRunner)
    {
        var suite = Regressions.RunAll(profile);

        bool customPassed = true;
        string customSummary = "none";
        if (regressionGateRunner is not null)
        {
            try
            {
                var r = regressionGateRunner();
                customPassed = r.Passed;
                customSummary = string.IsNullOrWhiteSpace(r.Summary)
                    ? (r.Passed ? "ok" : "failed")
                    : r.Summary;
            }
            catch (Exception ex)
            {
                customPassed = false;
                customSummary = $"exception:{ex.GetType().Name}:{ex.Message}";
            }
        }

        var passed = suite.AllPassed && customPassed;
        var summary = $"fixtures={suite.Passed}/{suite.Total};custom={customSummary}";
        return (passed, summary);
    }

    private string CreatePatchId(DateTime utcNow)
        => $"patch_{utcNow:yyyyMMdd_HHmmss_fff}_{Guid.NewGuid().ToString("N")[..6]}";

    private string? ResolveSafePatchPath(string? patchId)
    {
        if (!IncidentMinimizerAndReplay.IsSafeIdStrict(patchId))
            return null;

        var full = Path.GetFullPath(Path.Combine(_patchesDir, patchId!.Trim() + ".json"));
        return full.StartsWith(_normalizedPatchesRoot, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    private void PersistPatch(RepairPatchProposal proposal)
    {
        var path = ResolveSafePatchPath(proposal.PatchId)
            ?? throw new InvalidOperationException($"Invalid generated patch ID '{proposal.PatchId}'.");

        lock (_patchLock)
        {
            PersistPatchLocked(path, proposal);
        }
    }

    private void PersistPatchLocked(string path, RepairPatchProposal proposal)
    {
        Directory.CreateDirectory(_patchesDir);
        var json = JsonSerializer.Serialize(proposal, JsonOptions);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, json, Encoding.UTF8);
        File.Move(tmp, path, overwrite: true);
    }

    private static RepairPatchProposal? LoadPatchFromPathLocked(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var text = File.ReadAllText(path, Encoding.UTF8);
            return JsonSerializer.Deserialize<RepairPatchProposal>(text, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static string NormalizeNewlines(string text)
        => (text ?? "").Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private static string[] SplitLines(string text)
    {
        var norm = NormalizeNewlines(text);
        if (norm.Length == 0) return Array.Empty<string>();
        return norm.Split('\n');
    }

    private static List<(char Kind, string Line)> ComputeLineDiffOps(string[] a, string[] b)
    {
        int prefix = 0;
        while (prefix < a.Length && prefix < b.Length && string.Equals(a[prefix], b[prefix], StringComparison.Ordinal))
            prefix++;

        int suffix = 0;
        while (suffix < a.Length - prefix
            && suffix < b.Length - prefix
            && string.Equals(a[a.Length - 1 - suffix], b[b.Length - 1 - suffix], StringComparison.Ordinal))
        {
            suffix++;
        }

        var ops = new List<(char Kind, string Line)>(a.Length + b.Length);
        for (int k = 0; k < prefix; k++)
            ops.Add((' ', a[k]));

        int n = a.Length - prefix - suffix;
        int m = b.Length - prefix - suffix;

        if ((long)n * m <= MaxLcsMatrixCells)
        {
            var dp = new int[n + 1, m + 1];
            for (int i = n - 1; i >= 0; i--)
            {
                for (int j = m - 1; j >= 0; j--)
                {
                    dp[i, j] = string.Equals(a[prefix + i], b[prefix + j], StringComparison.Ordinal)
                        ? dp[i + 1, j + 1] + 1
                        : Math.Max(dp[i + 1, j], dp[i, j + 1]);
                }
            }

            int x = 0, y = 0;
            while (x < n && y < m)
            {
                if (string.Equals(a[prefix + x], b[prefix + y], StringComparison.Ordinal))
                {
                    ops.Add((' ', a[prefix + x]));
                    x++;
                    y++;
                }
                else if (dp[x + 1, y] >= dp[x, y + 1])
                {
                    ops.Add(('-', a[prefix + x]));
                    x++;
                }
                else
                {
                    ops.Add(('+', b[prefix + y]));
                    y++;
                }
            }

            while (x < n) ops.Add(('-', a[prefix + x++]));
            while (y < m) ops.Add(('+', b[prefix + y++]));
        }
        else
        {
            for (int x = 0; x < n; x++) ops.Add(('-', a[prefix + x]));
            for (int y = 0; y < m; y++) ops.Add(('+', b[prefix + y]));
        }

        for (int k = a.Length - suffix; k < a.Length; k++)
            ops.Add((' ', a[k]));

        return ops;
    }
}
