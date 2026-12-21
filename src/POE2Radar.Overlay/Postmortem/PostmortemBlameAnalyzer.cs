using System.Globalization;
using POE2Radar.Core.Combat;
using POE2Radar.Overlay.Scripting;

namespace POE2Radar.Overlay.Postmortem;

public static class PostmortemBlameAnalyzer
{
    private const float UnseenVisualMaxDist = 45f;
    private const float ThreatEntityMaxDist = 48f;
    private const float FastVelocityThresholdCellsPerSec = 18f;
    private const int MinNotableHpDrop = 5;

    private readonly record struct SequencedEvent(int Seq, TimeTravelEvent Event);

    private readonly record struct ThreatFinding(
        string Description,
        string DescriptionZh,
        float SpeedCellsPerSec,
        string SkillName);

    public static IReadOnlyList<TimeTravelEvent> QueryTimeTravel(
        IncidentBundle bundle,
        long lookbackMs = 5000,
        string? channelFilter = null)
    {
        ArgumentNullException.ThrowIfNull(bundle);

        var orderedFrames = OrderFrames(bundle.Frames);
        var incidentMs = ResolveIncidentAnchorMs(bundle, orderedFrames);
        var windowStart = incidentMs - Math.Max(0L, lookbackMs);
        var filter = string.IsNullOrWhiteSpace(channelFilter) ? null : channelFilter.Trim();

        var events = new List<SequencedEvent>();
        var seq = 0;

        bool AcceptsChannel(string channel) =>
            filter is null || string.Equals(filter, channel, StringComparison.OrdinalIgnoreCase);

        void AddEvent(long evMs, string channel, string summary, string detail)
        {
            if (!AcceptsChannel(channel))
                return;
            events.Add(new SequencedEvent(
                seq++,
                new TimeTravelEvent(evMs, evMs - incidentMs, channel, summary, detail)));
        }

        if (orderedFrames.Count > 0)
        {
            var seenVisualKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var lastEntityPhase = new Dictionary<uint, string>();
            FlightRecorderFrame? prevFrame = null;
            string prevScriptStep = "";
            int prevScriptLine = -1;
            string prevScriptName = "";

            for (var i = 0; i < orderedFrames.Count; i++)
            {
                var frame = orderedFrames[i];
                var inWindow = frame.VirtualMs >= windowStart && frame.VirtualMs <= incidentMs;

                if (inWindow && AcceptsChannel("vitals"))
                {
                    if (prevFrame is not null)
                    {
                        var hpDrop = prevFrame.HpCur - frame.HpCur;
                        if (hpDrop >= MinNotableHpDrop)
                        {
                            AddEvent(
                                frame.VirtualMs,
                                "vitals",
                                $"HP drop -{hpDrop} ({prevFrame.HpCur} -> {frame.HpCur})",
                                $"hpPct={frame.HpPct:F1}% esPct={frame.EsPct:F1}% pos=({frame.PlayerX:F1},{frame.PlayerY:F1}) area={frame.AreaCode}");
                        }
                    }

                    if (frame.IsDead && (prevFrame is null || !prevFrame.IsDead))
                    {
                        AddEvent(
                            frame.VirtualMs,
                            "vitals",
                            "Player died",
                            $"hp={frame.HpCur}/{frame.HpMax} pos=({frame.PlayerX:F1},{frame.PlayerY:F1}) area={frame.AreaCode}");
                    }
                }

                if (inWindow && AcceptsChannel("visual") && frame.UnknownVisuals.Count > 0)
                {
                    for (var v = 0; v < frame.UnknownVisuals.Count; v++)
                    {
                        var u = frame.UnknownVisuals[v];
                        if (IsBenignStaticProp(u.Metadata))
                            continue;
                        var dist = Distance(frame.PlayerX, frame.PlayerY, u.X, u.Y);
                        if (dist > UnseenVisualMaxDist)
                            continue;

                        var key = u.EntityId != 0 ? $"id:{u.EntityId}" : $"meta:{u.Metadata}";
                        if (!seenVisualKeys.Add(key))
                            continue;

                        AddEvent(
                            frame.VirtualMs,
                            "visual",
                            $"Unseen visual {ShortMetadataName(u.Metadata)} (d={dist:F1})",
                            $"id={u.EntityId} meta={u.Metadata} pos=({u.X:F1},{u.Y:F1}) scale={u.Scale:F2}");
                    }
                }

                if (inWindow && AcceptsChannel("script"))
                {
                    var hasScriptContext = !string.IsNullOrEmpty(frame.ScriptName)
                        || !string.IsNullOrEmpty(frame.ScriptStep)
                        || frame.ScriptLine > 0;
                    var changed = !string.Equals(frame.ScriptStep, prevScriptStep, StringComparison.Ordinal)
                        || frame.ScriptLine != prevScriptLine
                        || !string.Equals(frame.ScriptName, prevScriptName, StringComparison.Ordinal);

                    if (hasScriptContext && changed)
                    {
                        AddEvent(
                            frame.VirtualMs,
                            "script",
                            $"Step '{frame.ScriptStep}' @ {frame.ScriptName}:{frame.ScriptLine}",
                            $"running={frame.ScriptRunning} paused={frame.ScriptPaused} area={frame.AreaCode}");
                    }
                }

                if (AcceptsChannel("entity") && frame.Entities.Count > 0)
                {
                    for (var eIdx = 0; eIdx < frame.Entities.Count; eIdx++)
                    {
                        var ent = frame.Entities[eIdx];
                        if (!IsBossOrRare(ent))
                            continue;

                        var phase = ent.Action?.Phase ?? "";
                        var hadPrev = lastEntityPhase.TryGetValue(ent.Id, out var prevPhase);
                        lastEntityPhase[ent.Id] = phase;

                        if (!inWindow || ent.Action is null || !IsActiveActionPhase(phase))
                            continue;

                        if (hadPrev && string.Equals(prevPhase, phase, StringComparison.OrdinalIgnoreCase))
                            continue;

                        var role = ent.IsBoss ? "Boss" : ent.Rarity;
                        var skill = string.IsNullOrEmpty(ent.Action.SkillName) ? $"skill#{ent.Action.SkillId}" : ent.Action.SkillName;
                        AddEvent(
                            frame.VirtualMs,
                            "entity",
                            $"{role} {ShortMetadataName(ent.Metadata)} -> {phase} ({skill})",
                            $"id={ent.Id} shape={ent.Action.ShapeHint} range={ent.Action.Range:F1} width={ent.Action.WidthOrRadius:F1} elapsed={ent.Action.ElapsedMs:F0}/{ent.Action.StartupMs:F0}ms");
                    }
                }

                prevScriptStep = frame.ScriptStep;
                prevScriptLine = frame.ScriptLine;
                prevScriptName = frame.ScriptName;
                prevFrame = frame;
            }
        }

        if (AcceptsChannel("visual") && bundle.UnknownVisualTelemetry.Count > 0)
        {
            var seenTelemetry = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < bundle.UnknownVisualTelemetry.Count; i++)
            {
                var entry = bundle.UnknownVisualTelemetry[i];
                if (string.IsNullOrWhiteSpace(entry) || IsBenignStaticProp(entry) || !seenTelemetry.Add(entry))
                    continue;

                AddEvent(incidentMs, "visual", "Unknown visual telemetry", entry);
            }
        }

        if (AcceptsChannel("combat") && bundle.CombatTraces.Count > 0)
        {
            for (var i = 0; i < bundle.CombatTraces.Count; i++)
            {
                var tr = bundle.CombatTraces[i];
                if (tr.VirtualMs < windowStart || tr.VirtualMs > incidentMs)
                    continue;

                string summary;
                if (tr.Dispatch is { Accepted: false } rej)
                {
                    summary = $"REJECTED {tr.ChosenKind} ({rej.Outcome}: {rej.Reason})";
                }
                else if (HasNoSafeEscape(tr))
                {
                    summary = $"NO_SAFE_ESCAPE ({tr.HazardState})";
                }
                else
                {
                    var keyPart = string.IsNullOrEmpty(tr.ChosenKey) ? "" : $" [{tr.ChosenKey}]";
                    summary = $"{tr.ChosenKind}{keyPart} ({tr.HazardState})";
                }

                var dispatchDetail = tr.Dispatch is null
                    ? "none"
                    : $"{(tr.Dispatch.Accepted ? "accepted" : "rejected")}:{tr.Dispatch.Outcome}:{tr.Dispatch.Reason}";

                AddEvent(
                    tr.VirtualMs,
                    "combat",
                    summary,
                    $"reason={tr.ChosenReason} target={tr.PrimaryTargetName}({tr.PrimaryTargetDist:F1}) move={tr.MovementInitiator} dispatch={dispatchDetail}");
            }
        }

        if (AcceptsChannel("script") && bundle.ScriptLogs.Count > 0)
        {
            for (var i = 0; i < bundle.ScriptLogs.Count; i++)
            {
                var entry = bundle.ScriptLogs[i];
                if (!IsErrorLog(entry.Message))
                    continue;

                AddEvent(
                    incidentMs,
                    "script",
                    "Script error log",
                    string.IsNullOrEmpty(entry.Time) ? entry.Message : $"{entry.Time} {entry.Message}");
            }
        }

        if (AcceptsChannel("watchdog") && bundle.Watchdog is { Triggered: true } wd)
        {
            var cycleText = wd.LivelockCycle.Count > 0
                ? string.Join(" -> ", wd.LivelockCycle)
                : "none";
            AddEvent(
                incidentMs,
                "watchdog",
                $"{wd.Kind}: {wd.Summary}",
                $"windowMs={wd.WindowMs} maxDisp={wd.MaxDisplacementCells:F1} area={wd.AreaCode} step={wd.ScriptStep} cycle=[{cycleText}]");
        }

        events.Sort(static (a, b) =>
        {
            var cmp = a.Event.VirtualMs.CompareTo(b.Event.VirtualMs);
            return cmp != 0 ? cmp : a.Seq.CompareTo(b.Seq);
        });

        var result = new TimeTravelEvent[events.Count];
        for (var i = 0; i < events.Count; i++)
            result[i] = events[i].Event;

        return result;
    }

    public static PostmortemBlameReport Analyze(IncidentBundle bundle, long lookbackMs = 5000)
    {
        ArgumentNullException.ThrowIfNull(bundle);

        var orderedFrames = OrderFrames(bundle.Frames);
        var incidentMs = ResolveIncidentAnchorMs(bundle, orderedFrames);
        var windowStart = incidentMs - Math.Max(0L, lookbackMs);
        var timeline = QueryTimeTravel(bundle, lookbackMs);

        var playerDied = bundle.TriggerKind == IncidentTriggerKind.PlayerDeath
            || orderedFrames.Any(static f => f.IsDead);

        var hpDropTimestamps = CollectHpDropTimestamps(orderedFrames, windowStart, incidentMs);
        var fatalDeltaMs = playerDied && hpDropTimestamps.Count > 0
            ? Math.Max(0L, incidentMs - hpDropTimestamps[0])
            : 0L;

        var lethalAnchorMs = hpDropTimestamps.Count > 0 ? hpDropTimestamps[^1] : incidentMs;
        var unseenVisualsNearDeath = CollectUnseenVisualsNearDeath(
            bundle,
            orderedFrames,
            incidentMs,
            lethalAnchorMs);

        var nearDeathTraces2000 = CollectTracesInRange(bundle.CombatTraces, incidentMs - 2000, incidentMs);
        var nearDeathTraces2500 = CollectTracesInRange(bundle.CombatTraces, incidentMs - 2500, incidentMs);
        var nearDeathTraces1500 = CollectTracesInRange(bundle.CombatTraces, incidentMs - 1500, incidentMs);

        var rejectedInputsNearDeath = new List<string>();
        var survivalRejectedInputs = new List<string>();

        for (var i = 0; i < nearDeathTraces2000.Count; i++)
        {
            var tr = nearDeathTraces2000[i];
            if (tr.Dispatch is { Accepted: false } rej)
            {
                var desc = $"{tr.ChosenKind}({tr.ChosenKey}) rejected: {rej.Outcome} ({rej.Reason}) @t={tr.VirtualMs}ms";
                rejectedInputsNearDeath.Add(desc);
                if (IsSurvivalHazardOrKiteTrace(tr))
                    survivalRejectedInputs.Add(desc);
            }
            else if (HasSurvivalCandidateRejection(tr, out var candDesc))
            {
                rejectedInputsNearDeath.Add(candDesc);
                survivalRejectedInputs.Add(candDesc);
            }
        }

        var noSafeEscapeCount = 0;
        for (var i = 0; i < nearDeathTraces2500.Count; i++)
        {
            if (HasNoSafeEscape(nearDeathTraces2500[i]))
                noSafeEscapeCount++;
        }

        var livelockCycle = bundle.Watchdog?.LivelockCycle is { Count: > 0 } cyc
            ? cyc.ToArray()
            : Array.Empty<string>();

        var suspectVariables = ResolveLatestVariables(orderedFrames);
        var lastFrame = orderedFrames.Count > 0 ? orderedFrames[^1] : null;
        var suspectScriptName = bundle.Watchdog is { ScriptName.Length: > 0 }
            ? bundle.Watchdog.ScriptName
            : (!string.IsNullOrEmpty(bundle.ScriptName) ? bundle.ScriptName : (lastFrame?.ScriptName ?? ""));
        var suspectScriptLine = bundle.Watchdog is { ScriptLine: > 0 }
            ? bundle.Watchdog.ScriptLine
            : (bundle.ScriptLine > 0 ? bundle.ScriptLine : (lastFrame?.ScriptLine ?? 0));

        var isScriptLivelock = bundle.TriggerKind is IncidentTriggerKind.ScriptLivelock
            or IncidentTriggerKind.ProgressStall
            or IncidentTriggerKind.ScriptException
            || bundle.Watchdog is { Triggered: true };

        var isInputRejected = survivalRejectedInputs.Count > 0;
        var isPlannerBlocked = noSafeEscapeCount > 0;

        var hasNonBenignTelemetry = bundle.UnknownVisualTelemetry is { Count: > 0 }
            && bundle.UnknownVisualTelemetry.Any(static entry => !string.IsNullOrWhiteSpace(entry) && !IsBenignStaticProp(entry));
        var hasUnseenVisualEvidence = unseenVisualsNearDeath.Count > 0 || hasNonBenignTelemetry;
        var hasClearHazardState = nearDeathTraces2000.Any(
            static t => t.HazardState is { } hs && hs.StartsWith("clear(", StringComparison.OrdinalIgnoreCase));
        var hasAcceptedHazardEscape2000 = HasHazardEscapeDispatch(nearDeathTraces2000);
        var isPerceptionGap = hasUnseenVisualEvidence
            && (hasClearHazardState || !hasAcceptedHazardEscape2000);

        var hasHazardEscape1500 = HasHazardEscapeDispatch(nearDeathTraces1500);
        var threatFinding = DetectThreatModelGapEntity(orderedFrames, incidentMs - 2000, incidentMs);
        var isThreatModelGap = threatFinding is not null && !hasHazardEscape1500;

        var isBuildUndergeared = playerDied
            && hpDropTimestamps.Count >= 2
            && rejectedInputsNearDeath.Count == 0
            && noSafeEscapeCount == 0
            && !hasUnseenVisualEvidence;

        var matched = new List<BlameCategory>(6);
        if (isScriptLivelock) matched.Add(BlameCategory.ScriptLivelock);
        if (isInputRejected) matched.Add(BlameCategory.InputRejected);
        if (isPlannerBlocked) matched.Add(BlameCategory.PlannerBlocked);
        if (isPerceptionGap) matched.Add(BlameCategory.PerceptionGap);
        if (isThreatModelGap) matched.Add(BlameCategory.ThreatModelGap);
        if (isBuildUndergeared) matched.Add(BlameCategory.BuildUndergeared);

        var primary = matched.Count > 0 ? matched[0] : BlameCategory.UnavoidableOrUnknown;
        var secondary = matched.Count > 1 ? matched.Skip(1).ToArray() : Array.Empty<BlameCategory>();

        var (attackDutyCycle, wastedCastCount, emptyFlaskCount) = ComputeCombatEfficiencyMetrics(
            bundle.CombatTraces,
            orderedFrames);
        var safetyEnvelopeViolations = CountSafetyEnvelopeViolations(
            orderedFrames,
            windowStart,
            incidentMs);

        var (confidence, component, summary, summaryZh, baseActions, baseActionsZh) = BuildDiagnosisDetails(
            primary,
            bundle,
            suspectScriptName,
            suspectScriptLine,
            livelockCycle,
            survivalRejectedInputs,
            noSafeEscapeCount,
            unseenVisualsNearDeath,
            threatFinding,
            hpDropTimestamps.Count,
            fatalDeltaMs);

        var actions = new List<string>(baseActions);
        var actionsZh = new List<string>(baseActionsZh);
        if (safetyEnvelopeViolations > 0)
        {
            actions.Add($"Safety envelope violation ({safetyEnvelopeViolations}x): player walked inward from >=24 to <20 cells against a stationary Boss/Unique; enforce hard kiting/orbit distance floor.");
            actionsZh.Add($"安全包络违规（{safetyEnvelopeViolations} 次）：角色面对近乎静止的 Boss/暗金怪从 >=24 格向内走入 <20 格危险区，请强化风筝与环绕最小距离硬约束。");
        }
        if (bundle.CombatTraces is { Count: >= 10 } && attackDutyCycle < 0.35)
        {
            actions.Add($"Low attack duty cycle ({attackDutyCycle * 100.0:F1}% across {bundle.CombatTraces.Count} traces; wastedCasts={wastedCastCount}, emptyFlasks={emptyFlaskCount}): mask zero-effect skill slots and suppress empty flask spam.");
            actionsZh.Add($"攻击占空比过低（{bundle.CombatTraces.Count} 条决策中仅 {attackDutyCycle * 100.0:F1}%，无效施法={wastedCastCount}，空药水={emptyFlaskCount}）：请自动屏蔽零效果技能槽并抑制空药水连按。");
        }

        return new PostmortemBlameReport(
            IncidentId: bundle.IncidentId,
            TriggerKind: bundle.TriggerKind,
            PrimaryCategory: primary,
            SecondaryCategories: secondary,
            Confidence: confidence,
            Summary: summary,
            SummaryZh: summaryZh,
            SuspectBucketOrComponent: component,
            SuspectScriptName: suspectScriptName,
            SuspectScriptLine: suspectScriptLine,
            SuspectVariables: suspectVariables,
            FatalDeltaMs: fatalDeltaMs,
            UnseenVisualsNearDeath: unseenVisualsNearDeath,
            RejectedInputsNearDeath: rejectedInputsNearDeath,
            NoSafeEscapeCount: noSafeEscapeCount,
            LivelockCycle: livelockCycle,
            TimeTravelTimeline: timeline,
            RecommendedActions: actions,
            RecommendedActionsZh: actionsZh,
            AttackDutyCycle: attackDutyCycle,
            WastedCastCount: wastedCastCount,
            EmptyFlaskCount: emptyFlaskCount,
            SafetyEnvelopeViolations: safetyEnvelopeViolations);
    }

    private static List<FlightRecorderFrame> OrderFrames(IReadOnlyList<FlightRecorderFrame>? frames)
    {
        if (frames is not { Count: > 0 })
            return new List<FlightRecorderFrame>();

        var list = new List<FlightRecorderFrame>(frames);
        list.Sort(static (a, b) => a.VirtualMs.CompareTo(b.VirtualMs));
        return list;
    }

    private static long ResolveIncidentAnchorMs(IncidentBundle bundle, List<FlightRecorderFrame> orderedFrames)
    {
        if (bundle.TriggerKind == IncidentTriggerKind.PlayerDeath && orderedFrames.Count > 0)
        {
            for (var i = orderedFrames.Count - 1; i >= 0; i--)
            {
                if (orderedFrames[i].IsDead && (i == 0 || !orderedFrames[i - 1].IsDead))
                    return orderedFrames[i].VirtualMs;
            }

            for (var i = orderedFrames.Count - 1; i >= 0; i--)
            {
                if (orderedFrames[i].IsDead)
                    return orderedFrames[i].VirtualMs;
            }
        }

        if (orderedFrames.Count > 0)
            return orderedFrames[^1].VirtualMs;

        if (bundle.CombatTraces.Count > 0)
        {
            var maxMs = bundle.CombatTraces[0].VirtualMs;
            for (var i = 1; i < bundle.CombatTraces.Count; i++)
            {
                if (bundle.CombatTraces[i].VirtualMs > maxMs)
                    maxMs = bundle.CombatTraces[i].VirtualMs;
            }
            return maxMs;
        }

        return 0L;
    }

    private static List<long> CollectHpDropTimestamps(
        List<FlightRecorderFrame> orderedFrames,
        long windowStart,
        long incidentMs)
    {
        var drops = new List<long>();
        FlightRecorderFrame? prev = null;

        for (var i = 0; i < orderedFrames.Count; i++)
        {
            var frame = orderedFrames[i];
            if (prev is not null && frame.VirtualMs >= windowStart && frame.VirtualMs <= incidentMs)
            {
                var hpDelta = prev.HpCur - frame.HpCur;
                var lethalTransition = !prev.IsDead && frame.IsDead && prev.HpCur > 0;
                if (hpDelta >= MinNotableHpDrop || lethalTransition)
                    drops.Add(frame.VirtualMs);
            }
            prev = frame;
        }

        return drops;
    }

    private static IReadOnlyList<RecordedUnknownVisual> CollectUnseenVisualsNearDeath(
        IncidentBundle bundle,
        List<FlightRecorderFrame> orderedFrames,
        long incidentMs,
        long lethalAnchorMs)
    {
        var result = new List<RecordedUnknownVisual>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var minWindowMs = Math.Min(lethalAnchorMs, incidentMs) - 600L;

        for (var i = 0; i < orderedFrames.Count; i++)
        {
            var frame = orderedFrames[i];
            if (frame.VirtualMs < minWindowMs || frame.VirtualMs > incidentMs)
                continue;

            for (var v = 0; v < frame.UnknownVisuals.Count; v++)
            {
                var u = frame.UnknownVisuals[v];
                if (IsBenignStaticProp(u.Metadata))
                    continue;
                if (Distance(frame.PlayerX, frame.PlayerY, u.X, u.Y) > UnseenVisualMaxDist)
                    continue;

                var key = u.EntityId != 0 ? $"id:{u.EntityId}" : $"meta:{u.Metadata}";
                if (seenKeys.Add(key))
                    result.Add(u);
            }
        }

        if (bundle.UnknownVisualTelemetry.Count > 0)
        {
            var fallbackFrame = orderedFrames.Count > 0 ? orderedFrames[^1] : null;
            for (var i = 0; i < bundle.UnknownVisualTelemetry.Count; i++)
            {
                var raw = bundle.UnknownVisualTelemetry[i];
                if (string.IsNullOrWhiteSpace(raw) || IsBenignStaticProp(raw))
                    continue;

                var parsed = ParseTelemetryVisual(raw, fallbackFrame, bundle.CreatedAtUtc);
                if (IsBenignStaticProp(parsed.Metadata))
                    continue;
                var key = parsed.EntityId != 0 ? $"id:{parsed.EntityId}" : $"meta:{parsed.Metadata}";
                if (seenKeys.Add(key))
                    result.Add(parsed);
            }
        }

        return result;
    }

    private static RecordedUnknownVisual ParseTelemetryVisual(
        string raw,
        FlightRecorderFrame? fallbackFrame,
        DateTime fallbackUtc)
    {
        uint id = 0;
        var meta = raw.Trim();
        var x = fallbackFrame?.PlayerX ?? 0f;
        var y = fallbackFrame?.PlayerY ?? 0f;
        var scale = 1f;

        if (TryExtractToken(raw, "id=", out var idStr))
            uint.TryParse(idStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out id);

        if (TryExtractToken(raw, "meta=", out var metaStr) && !string.IsNullOrWhiteSpace(metaStr))
            meta = metaStr;

        if (TryExtractToken(raw, "scale=", out var scaleStr)
            && float.TryParse(scaleStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedScale)
            && float.IsFinite(parsedScale))
        {
            scale = parsedScale;
        }

        if (TryExtractToken(raw, "grid=", out var gridStr))
        {
            var trimmed = gridStr.Trim('(', ')');
            var comma = trimmed.IndexOf(',');
            if (comma > 0 && comma < trimmed.Length - 1)
            {
                if (float.TryParse(trimmed[..comma], NumberStyles.Float, CultureInfo.InvariantCulture, out var gx)
                    && float.TryParse(trimmed[(comma + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var gy)
                    && float.IsFinite(gx)
                    && float.IsFinite(gy))
                {
                    x = gx;
                    y = gy;
                }
            }
        }

        return new RecordedUnknownVisual(id, meta, x, y, scale, fallbackUtc);
    }

    private static bool TryExtractToken(string text, string key, out string value)
    {
        value = "";
        var idx = text.IndexOf(key, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
            return false;

        var start = idx + key.Length;
        if (start >= text.Length)
            return false;

        var end = start;
        while (end < text.Length && !char.IsWhiteSpace(text[end]))
            end++;

        value = text[start..end];
        return value.Length > 0;
    }

    private static List<CombatDecisionTrace> CollectTracesInRange(
        IReadOnlyList<CombatDecisionTrace>? traces,
        long startMs,
        long endMs)
    {
        var list = new List<CombatDecisionTrace>();
        if (traces is not { Count: > 0 })
            return list;

        for (var i = 0; i < traces.Count; i++)
        {
            var tr = traces[i];
            if (tr.VirtualMs >= startMs && tr.VirtualMs <= endMs)
                list.Add(tr);
        }

        return list;
    }

    private static bool IsSurvivalHazardOrKiteTrace(CombatDecisionTrace tr)
    {
        if (tr.ChosenKind is CombatDecisionKind.SmartFlask
            or CombatDecisionKind.HazardEscape
            or CombatDecisionKind.Kite)
        {
            return true;
        }

        if (ContainsAnyIgnoreCase(tr.ChosenReason, "hazard", "dodge", "flask", "kite", "survival"))
            return true;

        for (var i = 0; i < tr.Candidates.Count; i++)
        {
            var c = tr.Candidates[i];
            if (!c.Selected
                && !string.IsNullOrEmpty(c.RejectReason)
                && (c.Kind is CombatDecisionKind.SmartFlask or CombatDecisionKind.HazardEscape or CombatDecisionKind.Kite
                    || ContainsAnyIgnoreCase(c.Bucket, "survival", "hazard", "kite")))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasSurvivalCandidateRejection(CombatDecisionTrace tr, out string desc)
    {
        desc = "";
        for (var i = 0; i < tr.Candidates.Count; i++)
        {
            var c = tr.Candidates[i];
            if (!c.Selected
                && !string.IsNullOrEmpty(c.RejectReason)
                && !HasNoSafeEscapeText(c.Reason)
                && !HasNoSafeEscapeText(c.RejectReason)
                && (c.Kind is CombatDecisionKind.SmartFlask or CombatDecisionKind.HazardEscape or CombatDecisionKind.Kite)
                && ContainsAnyIgnoreCase(c.RejectReason, "reject", "focus", "priority", "rate", "yield", "offscreen", "invalid", "cancel"))
            {
                desc = $"{c.Kind}({c.Key}) rejected: {c.RejectReason} @t={tr.VirtualMs}ms";
                return true;
            }
        }
        return false;
    }

    private static bool HasNoSafeEscape(CombatDecisionTrace tr)
    {
        if (HasNoSafeEscapeText(tr.ChosenReason))
            return true;

        for (var i = 0; i < tr.Candidates.Count; i++)
        {
            var c = tr.Candidates[i];
            if (HasNoSafeEscapeText(c.Reason) || HasNoSafeEscapeText(c.RejectReason))
                return true;
        }

        return false;
    }

    private static bool HasNoSafeEscapeText(string? text) =>
        !string.IsNullOrEmpty(text)
        && (text.Contains("no_safe_escape", StringComparison.OrdinalIgnoreCase)
            || text.Contains("NoSafeEscape", StringComparison.OrdinalIgnoreCase));

    private static bool HasHazardEscapeDispatch(List<CombatDecisionTrace> traces)
    {
        for (var i = 0; i < traces.Count; i++)
        {
            var tr = traces[i];
            if (tr.ChosenKind == CombatDecisionKind.HazardEscape
                && (tr.Dispatch is null || tr.Dispatch.Accepted))
            {
                return true;
            }
        }
        return false;
    }

    private static ThreatFinding? DetectThreatModelGapEntity(
        List<FlightRecorderFrame> orderedFrames,
        long startMs,
        long endMs)
    {
        ThreatFinding? bestActionThreat = null;
        ThreatFinding? bestVelocityThreat = null;
        var prevPositions = new Dictionary<uint, (long VirtualMs, float X, float Y)>();

        for (var i = 0; i < orderedFrames.Count; i++)
        {
            var frame = orderedFrames[i];
            if (frame.VirtualMs < startMs || frame.VirtualMs > endMs)
                continue;

            for (var eIdx = 0; eIdx < frame.Entities.Count; eIdx++)
            {
                var ent = frame.Entities[eIdx];
                if (!IsHostileThreatCandidate(ent))
                    continue;

                var distToPlayer = Distance(frame.PlayerX, frame.PlayerY, ent.X, ent.Y);
                if (distToPlayer <= ThreatEntityMaxDist && ent.Action is { } act)
                {
                    if (string.Equals(act.Phase, "Startup", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(act.Phase, "Active", StringComparison.OrdinalIgnoreCase))
                    {
                        var label = ShortMetadataName(ent.Metadata);
                        var skill = string.IsNullOrEmpty(act.SkillName) ? $"skill#{act.SkillId}" : act.SkillName;
                        bestActionThreat = new ThreatFinding(
                            Description: $"{(ent.IsBoss ? "Boss" : ent.Category)} {label} executed {skill} ({act.Phase}) at d={distToPlayer:F1}",
                            DescriptionZh: $"{(ent.IsBoss ? "Boss" : ent.Category)} {label} 在距离 {distToPlayer:F1} 处施放 {skill} ({act.Phase})",
                            SpeedCellsPerSec: 0f,
                            SkillName: skill);
                    }
                }

                if (ent.Id != 0 && prevPositions.TryGetValue(ent.Id, out var prev))
                {
                    var dtMs = frame.VirtualMs - prev.VirtualMs;
                    if (dtMs >= 10 && dtMs <= 1000 && distToPlayer <= ThreatEntityMaxDist)
                    {
                        var moved = Distance(prev.X, prev.Y, ent.X, ent.Y);
                        var speed = moved / (dtMs / 1000f);
                        if (speed >= FastVelocityThresholdCellsPerSec
                            && (bestVelocityThreat is null || speed > bestVelocityThreat.Value.SpeedCellsPerSec))
                        {
                            var label = ShortMetadataName(ent.Metadata);
                            bestVelocityThreat = new ThreatFinding(
                                Description: $"Fast hostile {ent.Category} {label} moved at {speed:F1} cells/s within d={distToPlayer:F1}",
                                DescriptionZh: $"高速敌对单位 {ent.Category} {label} 以 {speed:F1} 格/秒 逼近至距离 {distToPlayer:F1}",
                                SpeedCellsPerSec: speed,
                                SkillName: "");
                        }
                    }
                }

                if (ent.Id != 0)
                    prevPositions[ent.Id] = (frame.VirtualMs, ent.X, ent.Y);
            }
        }

        return bestActionThreat ?? bestVelocityThreat;
    }

    private static IReadOnlyList<DebugVariable> ResolveLatestVariables(List<FlightRecorderFrame> orderedFrames)
    {
        for (var i = orderedFrames.Count - 1; i >= 0; i--)
        {
            if (orderedFrames[i].Variables.Count > 0)
                return orderedFrames[i].Variables.ToArray();
        }
        return Array.Empty<DebugVariable>();
    }

    private static (
        double Confidence,
        string Component,
        string Summary,
        string SummaryZh,
        IReadOnlyList<string> Actions,
        IReadOnlyList<string> ActionsZh)
        BuildDiagnosisDetails(
            BlameCategory primary,
            IncidentBundle bundle,
            string scriptName,
            int scriptLine,
            IReadOnlyList<string> livelockCycle,
            List<string> survivalRejectedInputs,
            int noSafeEscapeCount,
            IReadOnlyList<RecordedUnknownVisual> unseenVisuals,
            ThreatFinding? threatFinding,
            int hpDropCount,
            long fatalDeltaMs)
    {
        var scriptLoc = string.IsNullOrEmpty(scriptName)
            ? $"line {scriptLine}"
            : $"{scriptName}:{scriptLine}";
        var firstRejected = survivalRejectedInputs.Count > 0 ? survivalRejectedInputs[0] : "unknown";
        var threatSkill = threatFinding?.SkillName ?? "";

        return primary switch
        {
            BlameCategory.ScriptLivelock => BuildScriptLivelockDiagnosis(bundle, scriptLoc, livelockCycle),

            BlameCategory.InputRejected => (
                0.92,
                "InputArbiter/Dispatch",
                $"Critical survival/evasion input was rejected near death ({survivalRejectedInputs.Count} rejection(s), first: {firstRejected}).",
                $"死亡前关键生存/躲避输入被拒绝（共 {survivalRejectedInputs.Count} 次，首次：{firstRejected}）。",
                new[]
                {
                    "Verify game window focus and foreground lock before critical Survival/HazardDodge dispatches.",
                    "Inspect InputArbiter priority preemption and rate-limit windows for SmartFlask/HazardEscape.",
                    "Confirm skill/flask keybindings and off-screen click clamping for dodge targets.",
                },
                new[]
                {
                    "检查关键生存/躲避动作派发前游戏窗口是否保持焦点。",
                    "排查 InputArbiter 优先级抢占与限频窗口，确保 SmartFlask/HazardEscape 不被拦截。",
                    "核对药水与翻滚快捷键配置以及躲避目标的屏幕边界裁剪。",
                }),

            BlameCategory.PlannerBlocked => (
                0.90,
                "TacticalPositioningEngine/HazardEscape",
                $"Hazard escape planner returned NoSafeEscape {noSafeEscapeCount} time(s) within 2500ms before incident.",
                $"事件前 2500ms 内，危险逃逸规划器连续 {noSafeEscapeCount} 次返回 NoSafeEscape（无安全逃逸点）。",
                new[]
                {
                    "Inspect terrain walkability and keepout margins around the death location for corner-trap geometry.",
                    "Relax secondary escape constraints (e.g., monster density penalty or dodge roll distance) when surrounded.",
                    "Increase early hazard reaction margin so positioning escapes before overlapping hazards close off exits.",
                },
                new[]
                {
                    "检查死亡位置附近的可行走地形与禁区边距，排查墙角卡死问题。",
                    "在被包围时适当放宽次级躲避约束（怪物密度惩罚或翻滚距离），避免无路可逃。",
                    "提高危险预警边距，在多重 AoE 封死退路前提前位移。",
                }),

            BlameCategory.PerceptionGap => BuildPerceptionGapDiagnosis(bundle, unseenVisuals),

            BlameCategory.ThreatModelGap => (
                0.84,
                "BossMovePredictor/ThreatModel",
                $"{threatFinding?.Description ?? "Hostile active skill or fast projectile near death"}, yet zero HazardEscape dispatches occurred within 1500ms before death.",
                $"{threatFinding?.DescriptionZh ?? "死亡前附近存在活跃技能或高速投射物"}，但死亡前 1500ms 内未触发任何 HazardEscape 躲避。",
                new[]
                {
                    string.IsNullOrEmpty(threatSkill)
                        ? "Tune velocity-obstacle threat thresholds and reaction latency budget for fast projectiles/charges."
                        : $"Register boss/monster move '{threatSkill}' in act1_boss_moves.json or BossMoveCatalog with accurate shape/windup timing.",
                    "Verify WorldModel.SynthesizeActionAndVelocityHazards emits a hazard with sufficient safety margin and TTC.",
                },
                new[]
                {
                    string.IsNullOrEmpty(threatSkill)
                        ? "调优高速投射物/冲锋的速度障碍威胁阈值与反应延迟预算。"
                        : $"将技能 '{threatSkill}' 加入 Boss 招式目录并校准前摇与命中区域形状。",
                    "检查 WorldModel.SynthesizeActionAndVelocityHazards 是否为该动作生成了足够边距与碰撞时间的危险区。",
                }),

            BlameCategory.BuildUndergeared => (
                0.76,
                "BuildEngine/DefenseAndFlasks",
                $"Player died from sustained HP attrition ({hpDropCount} damage events over {fatalDeltaMs}ms) with no rejected inputs, planner blocks, or unseen visuals.",
                $"角色因持续掉血阵亡（{fatalDeltaMs}ms 内发生 {hpDropCount} 次掉血），期间无输入拒绝、无规划受阻、无未知视觉漏检。",
                new[]
                {
                    "Raise life flask HP threshold and defensive kiting distance in the active combat profile.",
                    "Upgrade defensive gear (life, resistances, energy shield/armour) or adjust engagement range for this zone.",
                },
                new[]
                {
                    "提高当前战斗配置的生命药水触发阈值与风筝安全距离。",
                    "提升防装属性（生命、抗性、护盾/护甲）或调整该区域的交战距离策略。",
                }),

            _ => (
                0.40,
                "Combat/Unknown",
                $"Insufficient deterministic blame signals for {bundle.TriggerKind} in {bundle.AreaCode} (fatalDeltaMs={fatalDeltaMs}).",
                $"在 {bundle.AreaCode} 发生的 {bundle.TriggerKind} 缺少明确根因信号（fatalDeltaMs={fatalDeltaMs}）。",
                new[]
                {
                    "Inspect the time-travel timeline across all channels to correlate vitals, combat traces, and entity actions.",
                    "Capture an additional flight recorder dump with verbose combat and visual telemetry enabled.",
                },
                new[]
                {
                    "查看全通道时间回溯事件线，交叉比对血量、战斗决策与实体动作。",
                    "开启更详细的战斗与视觉遥测后再次复现并抓取黑匣子快照。",
                }),
        };
    }

    private static (
        double Confidence,
        string Component,
        string Summary,
        string SummaryZh,
        IReadOnlyList<string> Actions,
        IReadOnlyList<string> ActionsZh)
        BuildScriptLivelockDiagnosis(IncidentBundle bundle, string scriptLoc, IReadOnlyList<string> livelockCycle)
    {
        if (bundle.TriggerKind == IncidentTriggerKind.ScriptException)
        {
            return (
                0.96,
                "ScriptEngine/Exception",
                $"Script threw an unhandled fault at {scriptLoc}: {bundle.TriggerSummary}",
                $"脚本在 {scriptLoc} 抛出未捕获异常：{bundle.TriggerSummary}",
                new[]
                {
                    $"Inspect script source around {scriptLoc} and guard null/undefined API return values.",
                    "Review SuspectVariables and recent ScriptLogs to reproduce the failing branch in DryRun.",
                },
                new[]
                {
                    $"检查 {scriptLoc} 附近的脚本代码，为空值或未定义返回值添加保护。",
                    "结合 SuspectVariables 与最近脚本日志，在模拟调试模式下复现异常分支。",
                });
        }

        if (livelockCycle.Count > 0)
        {
            var cycleStr = string.Join(" -> ", livelockCycle);
            return (
                0.94,
                "ScriptEngine/Watchdog",
                $"Script livelock oscillation detected at {scriptLoc} cycling [{cycleStr}] with no quest progress.",
                $"检测到脚本在 {scriptLoc} 陷入状态振荡死循环 [{cycleStr}] 且任务无推进。",
                new[]
                {
                    $"Add cycle/retry guards and exit conditions for states [{cycleStr}] around {scriptLoc}.",
                    "Verify zone transition / NPC interaction completion checks before looping back to the previous step.",
                },
                new[]
                {
                    $"在 {scriptLoc} 附近为循环状态 [{cycleStr}] 增加重试上限与跳出条件。",
                    "检查切图或 NPC 交互的完成判定条件，避免未满足前置条件时反复回跳。",
                });
        }

        return (
            0.90,
            "ScriptEngine/Watchdog",
            $"Script progress stall detected at {scriptLoc} in {bundle.AreaCode}: {bundle.Watchdog?.Summary ?? bundle.TriggerSummary}",
            $"检测到脚本在 {bundle.AreaCode} 的 {scriptLoc} 进度停滞：{bundle.Watchdog?.Summary ?? bundle.TriggerSummary}",
            new[]
            {
                $"Inspect blocking wait/navigation loop around {scriptLoc} and add timeout + unstuck recovery.",
                "Verify pathfinding destination reachability and quest progression conditions.",
            },
            new[]
            {
                $"检查 {scriptLoc} 附近的等待或寻路循环，补充超时与脱困恢复逻辑。",
                "核对寻路目标点是否可达以及任务状态推进条件是否正确。",
            });
    }

    private static (
        double Confidence,
        string Component,
        string Summary,
        string SummaryZh,
        IReadOnlyList<string> Actions,
        IReadOnlyList<string> ActionsZh)
        BuildPerceptionGapDiagnosis(IncidentBundle bundle, IReadOnlyList<RecordedUnknownVisual> unseenVisuals)
    {
        var sampleMeta = unseenVisuals.Count > 0
            ? unseenVisuals[0].Metadata
            : (bundle.UnknownVisualTelemetry.Count > 0 ? bundle.UnknownVisualTelemetry[0] : "unknown");

        return (
            0.88,
            "WorldModel/GroundHazardClassifier",
            $"Unclassified visual entity near death ({unseenVisuals.Count} visual(s), sample: {sampleMeta}) while hazard detector reported clear or dispatched no escape.",
            $"死亡前检测到未分类视觉实体（共 {unseenVisuals.Count} 个，示例：{sampleMeta}），但危险感知报告安全或未触发躲避。",
            new[]
            {
                $"Add hazard metadata classification keyword/pattern for '{sampleMeta}' in WorldModel.TryClassifyGroundHazard.",
                "Add a regression replay fixture from this incident to verify HazardEscape triggers on the newly classified visual.",
            },
            new[]
            {
                $"在 WorldModel.TryClassifyGroundHazard 中为 '{sampleMeta}' 补充危险视觉元数据匹配规则。",
                "将本次事故最小化为回归夹具，验证补全分类后能够稳定触发 HazardEscape。",
            });
    }

    public static bool IsBenignStaticProp(string? metadata)
    {
        if (string.IsNullOrWhiteSpace(metadata))
            return false;

        return ContainsAnyIgnoreCase(
            metadata,
            "MiscellaneousObjects/Doodad",
            "/Doodad",
            "MiscellaneousObjects/Checkpoint",
            "/Checkpoint",
            "MiscellaneousObjects/Waypoint",
            "/Waypoint",
            "AreaTransition");
    }

    private static (double AttackDutyCycle, int WastedCastCount, int EmptyFlaskCount) ComputeCombatEfficiencyMetrics(
        IReadOnlyList<CombatDecisionTrace>? traces,
        List<FlightRecorderFrame> orderedFrames)
    {
        if (traces is not { Count: > 0 })
            return (0.0, 0, 0);

        var total = traces.Count;
        var attackCount = 0;
        var wastedCastCount = 0;
        var emptyFlaskCount = 0;
        long? prevLifeFlaskMs = null;

        for (var i = 0; i < total; i++)
        {
            var tr = traces[i];
            if (tr.ChosenKind == CombatDecisionKind.Attack && tr.Dispatch is { Accepted: true })
                attackCount++;

            if (IsWastedCastTrace(tr))
                wastedCastCount++;

            var hasEmptyFlaskMarker = HasEmptyFlaskCandidateMarker(tr);
            if (hasEmptyFlaskMarker)
                emptyFlaskCount++;

            if (IsLifeFlaskDispatch(tr))
            {
                if (!hasEmptyFlaskMarker
                    && prevLifeFlaskMs is { } prevMs
                    && tr.VirtualMs >= prevMs
                    && (tr.VirtualMs - prevMs) <= 3000L
                    && HasZeroHpIncreaseBetween(orderedFrames, prevMs, tr.VirtualMs))
                {
                    emptyFlaskCount++;
                }

                prevLifeFlaskMs = tr.VirtualMs;
            }
        }

        var dutyCycle = Math.Round(attackCount / (double)total, 3);
        return (dutyCycle, wastedCastCount, emptyFlaskCount);
    }

    private static bool IsWastedCastTrace(CombatDecisionTrace tr)
    {
        if (tr.ChosenKind is CombatDecisionKind.Attack or CombatDecisionKind.Buff
            && ContainsAnyIgnoreCase(tr.ChosenReason, "zero_effect"))
        {
            return true;
        }

        for (var i = 0; i < tr.Candidates.Count; i++)
        {
            var c = tr.Candidates[i];
            if (ContainsAnyIgnoreCase(c.Reason, "masked_zero_effect_slot")
                || ContainsAnyIgnoreCase(c.RejectReason, "masked_zero_effect_slot"))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasEmptyFlaskCandidateMarker(CombatDecisionTrace tr)
    {
        if (ContainsAnyIgnoreCase(tr.ChosenReason, "empty_flask_cooldown", "suppressed_empty_life_flask"))
            return true;

        for (var i = 0; i < tr.Candidates.Count; i++)
        {
            var c = tr.Candidates[i];
            if (ContainsAnyIgnoreCase(c.Reason, "empty_flask_cooldown", "suppressed_empty_life_flask")
                || ContainsAnyIgnoreCase(c.RejectReason, "empty_flask_cooldown", "suppressed_empty_life_flask"))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsLifeFlaskDispatch(CombatDecisionTrace tr)
    {
        if (tr.ChosenKind != CombatDecisionKind.SmartFlask)
            return false;

        if (tr.Dispatch is { Accepted: false })
            return false;

        if (ContainsAnyIgnoreCase(tr.ChosenReason, "mana"))
            return false;

        if (ContainsAnyIgnoreCase(tr.ChosenReason, "life")
            || string.Equals(tr.ChosenKey, "1", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        for (var i = 0; i < tr.Candidates.Count; i++)
        {
            var c = tr.Candidates[i];
            if (c.Selected
                && c.Kind == CombatDecisionKind.SmartFlask
                && ContainsAnyIgnoreCase(c.Reason, "life"))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasZeroHpIncreaseBetween(
        List<FlightRecorderFrame> orderedFrames,
        long firstFlaskMs,
        long secondFlaskMs)
    {
        if (orderedFrames.Count == 0)
            return false;

        FlightRecorderFrame? baseline = null;
        var bestBaselineDelta = long.MaxValue;
        var foundWindowFrame = false;
        var maxHpAfter = int.MinValue;

        for (var i = 0; i < orderedFrames.Count; i++)
        {
            var f = orderedFrames[i];
            var deltaToFirst = Math.Abs(f.VirtualMs - firstFlaskMs);
            if (deltaToFirst <= 600L && deltaToFirst < bestBaselineDelta)
            {
                bestBaselineDelta = deltaToFirst;
                baseline = f;
            }

            if (f.VirtualMs >= firstFlaskMs && f.VirtualMs <= secondFlaskMs + 400L)
            {
                foundWindowFrame = true;
                if (f.HpCur > maxHpAfter)
                    maxHpAfter = f.HpCur;
            }
        }

        if (baseline is null || !foundWindowFrame)
            return false;

        return maxHpAfter <= baseline.HpCur;
    }

    private static int CountSafetyEnvelopeViolations(
        List<FlightRecorderFrame> orderedFrames,
        long windowStart,
        long incidentMs)
    {
        if (orderedFrames.Count < 2)
            return 0;

        var violations = 0;
        var bossAnchors = new Dictionary<uint, (float BossX, float BossY, bool Armed)>();

        for (var i = 0; i < orderedFrames.Count; i++)
        {
            var frame = orderedFrames[i];
            if (frame.VirtualMs < windowStart || frame.VirtualMs > incidentMs)
                continue;

            for (var eIdx = 0; eIdx < frame.Entities.Count; eIdx++)
            {
                var ent = frame.Entities[eIdx];
                if (ent.IsFriendly || (ent.HpMax > 0 && ent.HpCur <= 0))
                    continue;
                if (!ent.IsBoss && !string.Equals(ent.Rarity, "Unique", StringComparison.OrdinalIgnoreCase))
                    continue;

                var dist = Distance(frame.PlayerX, frame.PlayerY, ent.X, ent.Y);
                if (dist >= 24f)
                {
                    bossAnchors[ent.Id] = (ent.X, ent.Y, true);
                }
                else if (dist < 20f
                    && bossAnchors.TryGetValue(ent.Id, out var anchor)
                    && anchor.Armed)
                {
                    var bossMoved = Distance(anchor.BossX, anchor.BossY, ent.X, ent.Y);
                    if (bossMoved < 3f)
                        violations++;

                    bossAnchors[ent.Id] = (ent.X, ent.Y, false);
                }
            }
        }

        return violations;
    }

    private static bool IsBossOrRare(RecordedEntityState ent) =>
        ent.IsBoss
        || string.Equals(ent.Rarity, "Rare", StringComparison.OrdinalIgnoreCase)
        || string.Equals(ent.Rarity, "Unique", StringComparison.OrdinalIgnoreCase);

    private static bool IsHostileThreatCandidate(RecordedEntityState ent)
    {
        if (ent.IsFriendly)
            return false;

        return ent.IsBoss
            || string.Equals(ent.Category, "Monster", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ent.Category, "Projectile", StringComparison.OrdinalIgnoreCase)
            || ent.Metadata.Contains("Projectile", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsActiveActionPhase(string? phase) =>
        string.Equals(phase, "Startup", StringComparison.OrdinalIgnoreCase)
        || string.Equals(phase, "Active", StringComparison.OrdinalIgnoreCase)
        || string.Equals(phase, "Recovery", StringComparison.OrdinalIgnoreCase);

    private static bool IsErrorLog(string? message) =>
        !string.IsNullOrEmpty(message)
        && (message.Contains("ERROR", StringComparison.OrdinalIgnoreCase)
            || message.Contains("Exception", StringComparison.OrdinalIgnoreCase)
            || message.Contains("Fault", StringComparison.OrdinalIgnoreCase)
            || message.Contains("错误", StringComparison.Ordinal)
            || message.Contains("异常", StringComparison.Ordinal));

    private static bool ContainsAnyIgnoreCase(string? text, params string[] needles)
    {
        if (string.IsNullOrEmpty(text))
            return false;

        for (var i = 0; i < needles.Length; i++)
        {
            if (text.Contains(needles[i], StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static string ShortMetadataName(string? metadata)
    {
        if (string.IsNullOrWhiteSpace(metadata))
            return "unknown";

        var slash = metadata.LastIndexOf('/');
        return slash >= 0 && slash < metadata.Length - 1 ? metadata[(slash + 1)..] : metadata;
    }

    private static float Distance(float x1, float y1, float x2, float y2)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        return MathF.Sqrt(dx * dx + dy * dy);
    }
}
