using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using POE2Radar.Core.BuildEngine;
using POE2Radar.Core.Time;

namespace POE2Radar.Core.Modes;

public static class OfflineModeRunner
{
    public static ModeRunResult Run(
        RunProfile profile,
        OfflineScenario scenario,
        int? seedOverride = null,
        BuildProfileRegistry? buildRegistry = null,
        IOfflineBackendGuard? guard = null,
        CancellationToken ct = default,
        long sessionId = 0,
        int stepDelayMs = 0)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(scenario);

        var validationErrors = ValidateForRun(profile, buildRegistry);
        if (validationErrors.Count > 0)
        {
            var summary = string.Join("; ", validationErrors.Select(e => $"{e.Field}: {e.MessageEn}"));
            throw new ArgumentException($"Invalid run profile '{profile.Id}': {summary}", nameof(profile));
        }

        // Deep-clone immediately so external mutations never touch an in-flight run.
        var runProfile = profile.Clone();
        var offlineGuard = guard ?? new StrictOfflineGuard();
        offlineGuard.AssertZeroRealBackendAccess();

        var modeDef = ModeRegistry.Get(runProfile.ModeId)!;
        var modeId = modeDef.Id;
        var modeDefaults = ModeRegistry.GetDefaultSettings(modeId);

        var seed = seedOverride ?? scenario.DefaultSeed;
        var rng = new Random(seed);
        var clock = new VirtualClock();
        var startUtc = clock.UtcNow;
        var tickStepMs = Math.Max(100, scenario.TickStepMs);
        var tickStepSec = tickStepMs / 1000.0;

        // Mode settings
        var campaignProfileId = ResolveCampaignProfileId(runProfile, modeDefaults);
        var campaignProfile = string.Equals(modeId, "campaign", StringComparison.OrdinalIgnoreCase)
            ? ModeRegistry.GetCampaignProfile(campaignProfileId)
            : null;
        var allowOptionalMechanics = GetModeBool(runProfile.ModeSettings, modeDefaults, "allowOptionalMechanics", false);
        var stopOnUnknownZone = GetModeBool(runProfile.ModeSettings, modeDefaults, "stopOnUnknownZone", true);
        var maxZoneTicks = GetModeInt(runProfile.ModeSettings, modeDefaults, "maxZoneTicks", 40);

        var minMapClearPct = GetModeInt(runProfile.ModeSettings, modeDefaults, "minMapClearPct", 80);
        var bossRequired = GetModeBool(runProfile.ModeSettings, modeDefaults, "bossRequired", true);
        var requireAllEnabledMechanics = GetModeBool(runProfile.ModeSettings, modeDefaults, "requireAllEnabledMechanics", false);
        var maxMapTicks = GetModeInt(runProfile.ModeSettings, modeDefaults, "maxMapTicks", 60);

        var requiredRooms = GetModeInt(runProfile.ModeSettings, modeDefaults, "requiredRooms", 3);
        var maxHonourLossPct = GetModeInt(runProfile.ModeSettings, modeDefaults, "maxHonourLossPct", 70);
        var bossStageRequired = GetModeBool(runProfile.ModeSettings, modeDefaults, "bossStageRequired", true);

        var targetBossId = GetModeString(runProfile.ModeSettings, modeDefaults, "targetBossId", "count_geonor");
        var requireAllPhases = GetModeBool(runProfile.ModeSettings, modeDefaults, "requireAllPhases", true);
        var maxDeaths = GetModeInt(runProfile.ModeSettings, modeDefaults, "maxDeaths", 1);
        var enrageTimeoutTicks = GetModeInt(runProfile.ModeSettings, modeDefaults, "enrageTimeoutTicks", 40);

        var scenarioMaxTicks = Math.Max(1, scenario.MaxTicks);
        var maxTicks = modeId switch
        {
            "endgame" => Math.Min(scenarioMaxTicks, maxMapTicks),
            "boss" => Math.Min(scenarioMaxTicks, enrageTimeoutTicks),
            _ => scenarioMaxTicks
        };

        // Initialize mechanic slots for all 8 registered mechanics in canonical order.
        var configuredById = new Dictionary<string, RunMechanicConfig>(StringComparer.OrdinalIgnoreCase);
        if (runProfile.Mechanics is not null)
        {
            foreach (var m in runProfile.Mechanics)
            {
                if (m is not null && !string.IsNullOrWhiteSpace(m.Id))
                    configuredById[m.Id.Trim()] = m;
            }
        }

        var mechanicSlots = new List<MechanicSlot>();
        var mechanicSlotById = new Dictionary<string, MechanicSlot>(StringComparer.OrdinalIgnoreCase);
        foreach (var mechDef in MechanicRegistry.All)
        {
            var handler = MechanicHandlerRegistry.Get(mechDef.Id)
                ?? throw new InvalidOperationException($"Missing offline handler for mechanic '{mechDef.Id}'.");

            var config = configuredById.TryGetValue(mechDef.Id, out var existing)
                ? existing.Clone()
                : new RunMechanicConfig
                {
                    Id = mechDef.Id,
                    Enabled = false,
                    Priority = mechDef.DefaultPriority,
                    Settings = MechanicRegistry.GetDefaultSettings(mechDef.Id)
                };

            var compatible = mechDef.CompatibleModeIds.Any(m => string.Equals(m, modeId, StringComparison.OrdinalIgnoreCase));
            var state = handler.CreateInitialState(config);
            if (!config.Enabled)
            {
                state.Status = MechanicOutcomeStatus.Disabled;
                state.SummaryEn = $"{mechDef.NameEn} is disabled in this run profile.";
                state.SummaryZh = $"{mechDef.NameZh}在当前方案中未启用。";
            }
            else if (!compatible)
            {
                state.Status = MechanicOutcomeStatus.Incompatible;
                state.SummaryEn = $"{mechDef.NameEn} is incompatible with mode '{modeDef.NameEn}'.";
                state.SummaryZh = $"{mechDef.NameZh}与 '{modeDef.NameZh}' 模式不兼容。";
            }

            var slot = new MechanicSlot(mechDef, config, handler, state, compatible);
            mechanicSlots.Add(slot);
            mechanicSlotById[mechDef.Id] = slot;
        }

        // Index scenario events by tick.
        var scenarioEvents = scenario.Events ?? [];
        var eventsByTick = new Dictionary<int, List<ScenarioEvent>>();
        var maxEventTick = 0;
        var totalCampaignObjectives = 0;
        var totalBossPhases = 0;
        var uniqueCampaignObjectiveIds = new HashSet<string>(StringComparer.Ordinal);
        var uniqueBossPhaseIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var ev in scenarioEvents)
        {
            if (ev is null)
                continue;

            if (!eventsByTick.TryGetValue(ev.Tick, out var bucket))
            {
                bucket = new List<ScenarioEvent>();
                eventsByTick[ev.Tick] = bucket;
            }
            bucket.Add(ev);

            if (ev.Tick > maxEventTick)
                maxEventTick = ev.Tick;

            var kindLower = (ev.Kind ?? "").Trim().ToLowerInvariant();
            if (kindLower == "mode_objective" && string.Equals(modeId, "campaign", StringComparison.OrdinalIgnoreCase))
            {
                var key = !string.IsNullOrWhiteSpace(ev.EventId) ? ev.EventId : $"{ev.Tick}:{ev.TargetId}:{ev.LabelEn}";
                if (uniqueCampaignObjectiveIds.Add(key))
                    totalCampaignObjectives++;
            }
            else if (kindLower == "mode_boss_phase" && string.Equals(modeId, "boss", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(ev.TargetId) || string.Equals(ev.TargetId.Trim(), targetBossId, StringComparison.OrdinalIgnoreCase))
                {
                    var key = !string.IsNullOrWhiteSpace(ev.EventId) ? ev.EventId : $"{ev.Tick}:{ev.TargetId}:{ev.LabelEn}";
                    if (uniqueBossPhaseIds.Add(key))
                        totalBossPhases++;
                }
            }
        }

        var modeTracker = new ModeRuntimeTracker(
            modeDef,
            campaignProfile,
            minMapClearPct,
            bossRequired,
            requireAllEnabledMechanics,
            requiredRooms,
            maxHonourLossPct,
            bossStageRequired,
            targetBossId,
            requireAllPhases,
            maxDeaths,
            totalCampaignObjectives,
            totalBossPhases);

        var timeline = new List<ModeDecisionRecord>();
        var seenEventIds = new HashSet<string>(StringComparer.Ordinal);
        var currentZone = scenario.InitialZoneCode ?? "";
        var duplicateEventsIgnored = 0;
        var zoneTransitions = 0;
        var zoneTicks = 0;
        var ticksExecuted = 0;

        var finalStatus = ModeRunStatus.Pending;
        var endReasonCode = "";
        var endReasonEn = "";
        var endReasonZh = "";

        for (var tick = 0; tick <= maxTicks; tick++)
        {
            ct.ThrowIfCancellationRequested();
            offlineGuard.AssertZeroRealBackendAccess();

            ticksExecuted = tick + 1;
            var virtualTimeSec = Math.Round((clock.UtcNow - startUtc).TotalSeconds, 3);

            // 1. Ingest all events scheduled for this tick, deduplicating by EventId.
            if (eventsByTick.TryGetValue(tick, out var tickEvents))
            {
                foreach (var ev in tickEvents)
                {
                    if (!string.IsNullOrWhiteSpace(ev.EventId) && !seenEventIds.Add(ev.EventId))
                    {
                        duplicateEventsIgnored++;
                        continue;
                    }

                    var kind = (ev.Kind ?? "").Trim().ToLowerInvariant();
                    switch (kind)
                    {
                        case "zone_enter":
                        {
                            var newZone = !string.IsNullOrWhiteSpace(ev.ZoneCode)
                                ? ev.ZoneCode.Trim()
                                : (ModeJson.TryGetString(ev.Data, "zoneCode", out var zc) ? zc.Trim() : currentZone);

                            zoneTransitions++;
                            var prevZone = currentZone;
                            currentZone = newZone;
                            zoneTicks = 0;

                            foreach (var slot in mechanicSlots)
                            {
                                if (slot.Config.Enabled && slot.Compatible)
                                    slot.Handler.OnZoneChanged(slot.State, currentZone);
                            }

                            var reasonEn = !string.IsNullOrWhiteSpace(ev.LabelEn)
                                ? ev.LabelEn
                                : $"Entered zone '{currentZone}' from '{prevZone}' (preserved {modeTracker.PreservedCampaignGoals.Count} campaign goal(s)).";
                            var reasonZh = !string.IsNullOrWhiteSpace(ev.LabelZh)
                                ? ev.LabelZh
                                : $"从 '{prevZone}' 切换至区域 '{currentZone}'（保留 {modeTracker.PreservedCampaignGoals.Count} 项已达成剧情目标）。";

                            timeline.Add(new ModeDecisionRecord(
                                Tick: tick,
                                VirtualTimeSec: virtualTimeSec,
                                ZoneCode: currentZone,
                                SelectedKind: DecisionCandidateKind.ZoneTransition,
                                SelectedId: currentZone,
                                SelectedNameEn: $"Zone {currentZone}",
                                SelectedNameZh: $"区域 {currentZone}",
                                Action: "zone_enter",
                                Outcome: "transitioned",
                                ReasonEn: reasonEn,
                                ReasonZh: reasonZh,
                                Skipped: []));
                            break;
                        }

                        case "mechanic_discover":
                        case "mechanic_progress":
                        case "mechanic_complete":
                        case "mechanic_expire":
                        case "mechanic_fail":
                        {
                            if (!string.IsNullOrWhiteSpace(ev.MechanicId)
                                && mechanicSlotById.TryGetValue(ev.MechanicId.Trim(), out var slot))
                            {
                                if (slot.Config.Enabled && slot.Compatible)
                                {
                                    slot.Handler.IngestEvent(slot.State, ev, slot.Config, rng);
                                }
                                else if (!slot.Config.Enabled)
                                {
                                    slot.State.EventsProcessed++;
                                    slot.State.Status = MechanicOutcomeStatus.Disabled;
                                }
                                else
                                {
                                    slot.State.EventsProcessed++;
                                    slot.State.Status = MechanicOutcomeStatus.Incompatible;
                                }
                            }
                            break;
                        }

                        case "mode_objective":
                        case "mode_boss":
                        case "mode_trial_room":
                        case "mode_boss_phase":
                            modeTracker.EnqueueEvent(ev);
                            break;

                        case "mode_death":
                        {
                            var count = ModeJson.TryGetInt(ev.Data, "count", out var c) ? Math.Max(1, c) : 1;
                            modeTracker.Deaths += count;
                            timeline.Add(new ModeDecisionRecord(
                                Tick: tick,
                                VirtualTimeSec: virtualTimeSec,
                                ZoneCode: currentZone,
                                SelectedKind: DecisionCandidateKind.Mode,
                                SelectedId: modeDef.Id,
                                SelectedNameEn: modeDef.NameEn,
                                SelectedNameZh: modeDef.NameZh,
                                Action: "mode_death",
                                Outcome: $"deaths={modeTracker.Deaths}/{maxDeaths}",
                                ReasonEn: !string.IsNullOrWhiteSpace(ev.LabelEn) ? ev.LabelEn : $"Recorded player death ({modeTracker.Deaths}/{maxDeaths}).",
                                ReasonZh: !string.IsNullOrWhiteSpace(ev.LabelZh) ? ev.LabelZh : $"记录死亡事件（{modeTracker.Deaths}/{maxDeaths}）。",
                                Skipped: []));
                            break;
                        }

                        case "mode_honour_loss":
                        {
                            if (ModeJson.TryGetDouble(ev.Data, "honourLossPct", out var absLoss))
                                modeTracker.HonourLossPct = Math.Max(modeTracker.HonourLossPct, absLoss);
                            else if (ModeJson.TryGetDouble(ev.Data, "honourLossDelta", out var deltaLoss))
                                modeTracker.HonourLossPct += Math.Max(0, deltaLoss);

                            timeline.Add(new ModeDecisionRecord(
                                Tick: tick,
                                VirtualTimeSec: virtualTimeSec,
                                ZoneCode: currentZone,
                                SelectedKind: DecisionCandidateKind.Mode,
                                SelectedId: modeDef.Id,
                                SelectedNameEn: modeDef.NameEn,
                                SelectedNameZh: modeDef.NameZh,
                                Action: "mode_honour_loss",
                                Outcome: $"honourLoss={modeTracker.HonourLossPct:0.#}%/{maxHonourLossPct}%",
                                ReasonEn: !string.IsNullOrWhiteSpace(ev.LabelEn) ? ev.LabelEn : $"Honour loss increased to {modeTracker.HonourLossPct:0.#}%.",
                                ReasonZh: !string.IsNullOrWhiteSpace(ev.LabelZh) ? ev.LabelZh : $"荣誉损耗上升至 {modeTracker.HonourLossPct:0.#}%。",
                                Skipped: []));
                            break;
                        }

                        case "mode_fail":
                        {
                            modeTracker.ModeFailed = true;
                            modeTracker.FailReasonEn = !string.IsNullOrWhiteSpace(ev.LabelEn)
                                ? ev.LabelEn
                                : $"{modeDef.NameEn} failed due to scenario failure event.";
                            modeTracker.FailReasonZh = !string.IsNullOrWhiteSpace(ev.LabelZh)
                                ? ev.LabelZh
                                : $"{modeDef.NameZh}因场景失败事件终止。";
                            break;
                        }
                    }
                }
            }

            // 2. Campaign covered-zone check (immediate stop on unknown zone when configured).
            if (string.Equals(modeId, "campaign", StringComparison.OrdinalIgnoreCase)
                && campaignProfile is not null
                && !string.IsNullOrWhiteSpace(currentZone)
                && !campaignProfile.CoveredZones.Any(z => string.Equals(z, currentZone, StringComparison.OrdinalIgnoreCase))
                && stopOnUnknownZone)
            {
                finalStatus = ModeRunStatus.BlockedUnknownZone;
                endReasonCode = "unknown_zone_blocked";
                endReasonEn = $"Unknown zone '{currentZone}' is not included in covered campaign profile '{campaignProfile.Id}'; stopped progression to prevent false claims.";
                endReasonZh = $"未知区域 '{currentZone}' 未包含在已覆盖剧情配置 '{campaignProfile.Id}' 中，停止推进以防误判。";

                timeline.Add(new ModeDecisionRecord(
                    Tick: tick,
                    VirtualTimeSec: virtualTimeSec,
                    ZoneCode: currentZone,
                    SelectedKind: DecisionCandidateKind.System,
                    SelectedId: "campaign_zone_guard",
                    SelectedNameEn: "Campaign Zone Guard",
                    SelectedNameZh: "剧情区域覆盖保护",
                    Action: "block_unknown_zone",
                    Outcome: "blocked_unknown_zone",
                    ReasonEn: endReasonEn,
                    ReasonZh: endReasonZh,
                    Skipped: []));
                break;
            }

            // 3. Immediate mode failure checks.
            if (TryCheckImmediateModeFailure(
                modeId,
                modeTracker,
                tick,
                zoneTicks,
                maxZoneTicks,
                enrageTimeoutTicks,
                out finalStatus,
                out endReasonCode,
                out endReasonEn,
                out endReasonZh))
            {
                timeline.Add(new ModeDecisionRecord(
                    Tick: tick,
                    VirtualTimeSec: virtualTimeSec,
                    ZoneCode: currentZone,
                    SelectedKind: DecisionCandidateKind.System,
                    SelectedId: modeDef.Id,
                    SelectedNameEn: modeDef.NameEn,
                    SelectedNameZh: modeDef.NameZh,
                    Action: "mode_guard_stop",
                    Outcome: finalStatus.ToString().ToLowerInvariant(),
                    ReasonEn: endReasonEn,
                    ReasonZh: endReasonZh,
                    Skipped: []));
                break;
            }

            // 4. Candidate arbitration — ONLY 1 candidate advances per tick!
            var skipped = new List<SkippedCandidateNote>();
            var eligible = new List<(MechanicSlot Slot, MechanicStepEvaluation Eval)>();

            foreach (var slot in mechanicSlots)
            {
                if (!slot.Config.Enabled)
                {
                    skipped.Add(new SkippedCandidateNote(
                        DecisionCandidateKind.Mechanic,
                        slot.Def.Id,
                        slot.Def.NameEn,
                        slot.Def.NameZh,
                        slot.Config.Priority,
                        "disabled",
                        "Mechanic is disabled in profile.",
                        "该玩法在当前方案中已禁用。"));
                    continue;
                }

                if (!slot.Compatible)
                {
                    skipped.Add(new SkippedCandidateNote(
                        DecisionCandidateKind.Mechanic,
                        slot.Def.Id,
                        slot.Def.NameEn,
                        slot.Def.NameZh,
                        slot.Config.Priority,
                        "incompatible",
                        $"Mechanic is incompatible with mode '{modeDef.Id}'.",
                        $"该玩法与 '{modeDef.NameZh}' 模式不兼容。"));
                    continue;
                }

                if (string.Equals(modeId, "campaign", StringComparison.OrdinalIgnoreCase) && !allowOptionalMechanics)
                {
                    skipped.Add(new SkippedCandidateNote(
                        DecisionCandidateKind.Mechanic,
                        slot.Def.Id,
                        slot.Def.NameEn,
                        slot.Def.NameZh,
                        slot.Config.Priority,
                        "campaign_optional_disabled",
                        "Optional mechanics are disabled by campaign setting allowOptionalMechanics=false.",
                        "剧情模式未开启允许可选赛季玩法（allowOptionalMechanics=false）。"));
                    continue;
                }

                if (slot.State.Status is MechanicOutcomeStatus.Completed or MechanicOutcomeStatus.Skipped or MechanicOutcomeStatus.Expired or MechanicOutcomeStatus.Failed)
                {
                    skipped.Add(new SkippedCandidateNote(
                        DecisionCandidateKind.Mechanic,
                        slot.Def.Id,
                        slot.Def.NameEn,
                        slot.Def.NameZh,
                        slot.Config.Priority,
                        "already_ended",
                        $"Mechanic already ended with status {slot.State.Status}.",
                        $"该玩法已结束（状态：{slot.State.Status}）。"));
                    continue;
                }

                if (!slot.State.ZoneActive)
                {
                    skipped.Add(new SkippedCandidateNote(
                        DecisionCandidateKind.Mechanic,
                        slot.Def.Id,
                        slot.Def.NameEn,
                        slot.Def.NameZh,
                        slot.Config.Priority,
                        "missing_event",
                        "No active event for this mechanic in current zone.",
                        "当前区域尚未触发该玩法事件。"));
                    continue;
                }

                var eval = slot.Handler.EvaluateCandidate(slot.State, slot.Config);
                if (eval.HasCandidate)
                {
                    eligible.Add((slot, eval));
                }
                else
                {
                    var code = eval.SkipReasonCode ?? "not_ready";
                    var rEn = eval.SkipReasonEn ?? eval.SummaryEn;
                    var rZh = eval.SkipReasonZh ?? eval.SummaryZh;

                    if (string.Equals(code, "setting_filtered", StringComparison.OrdinalIgnoreCase))
                    {
                        slot.State.Status = MechanicOutcomeStatus.Skipped;
                        slot.State.ZoneActive = false;
                        slot.State.LastAction = eval.Action;
                        slot.State.LastOutcome = "skipped";
                        slot.State.SummaryEn = rEn;
                        slot.State.SummaryZh = rZh;
                    }
                    else if (string.Equals(code, "expired", StringComparison.OrdinalIgnoreCase))
                    {
                        slot.State.Status = MechanicOutcomeStatus.Expired;
                        slot.State.ZoneActive = false;
                        slot.State.LastAction = eval.Action;
                        slot.State.LastOutcome = "expired";
                        slot.State.SummaryEn = rEn;
                        slot.State.SummaryZh = rZh;
                    }
                    else if (string.Equals(code, "failed", StringComparison.OrdinalIgnoreCase))
                    {
                        slot.State.Status = MechanicOutcomeStatus.Failed;
                        slot.State.ZoneActive = false;
                        slot.State.LastAction = eval.Action;
                        slot.State.LastOutcome = "failed";
                        slot.State.SummaryEn = rEn;
                        slot.State.SummaryZh = rZh;
                    }

                    skipped.Add(new SkippedCandidateNote(
                        DecisionCandidateKind.Mechanic,
                        slot.Def.Id,
                        slot.Def.NameEn,
                        slot.Def.NameZh,
                        slot.Config.Priority,
                        code,
                        rEn,
                        rZh));
                }
            }

            if (eligible.Count > 0)
            {
                // Deterministic arbitration: Priority DESC, then MechanicId ASC (OrdinalIgnoreCase).
                eligible.Sort((a, b) =>
                {
                    var prioCmp = b.Slot.Config.Priority.CompareTo(a.Slot.Config.Priority);
                    return prioCmp != 0
                        ? prioCmp
                        : StringComparer.OrdinalIgnoreCase.Compare(a.Slot.Def.Id, b.Slot.Def.Id);
                });

                var winner = eligible[0];
                for (var i = 1; i < eligible.Count; i++)
                {
                    var loser = eligible[i];
                    var tied = loser.Slot.Config.Priority == winner.Slot.Config.Priority;
                    skipped.Add(new SkippedCandidateNote(
                        DecisionCandidateKind.Mechanic,
                        loser.Slot.Def.Id,
                        loser.Slot.Def.NameEn,
                        loser.Slot.Def.NameZh,
                        loser.Slot.Config.Priority,
                        tied ? "tie_broken_by_id" : "lower_priority",
                        tied
                            ? $"Tied at priority {loser.Slot.Config.Priority}; deferred to '{winner.Slot.Def.Id}' by alphabetical ID tie-break."
                            : $"Priority {loser.Slot.Config.Priority} < '{winner.Slot.Def.Id}' ({winner.Slot.Config.Priority}).",
                        tied
                            ? $"与 '{winner.Slot.Def.Id}' 同为优先级 {loser.Slot.Config.Priority}，按 ID 字典序延后执行。"
                            : $"优先级 {loser.Slot.Config.Priority} 低于 '{winner.Slot.Def.Id}'（{winner.Slot.Config.Priority}）。"));
                }

                skipped.Add(new SkippedCandidateNote(
                    DecisionCandidateKind.Mode,
                    modeDef.Id,
                    modeDef.NameEn,
                    modeDef.NameZh,
                    0,
                    "deferred_for_mechanic",
                    $"Main mode '{modeDef.NameEn}' deferred while executing mechanic '{winner.Slot.Def.NameEn}'.",
                    $"主模式 '{modeDef.NameZh}' 因优先执行 '{winner.Slot.Def.NameZh}' 而延后。"));

                winner.Slot.Handler.ApplyStep(winner.Slot.State, winner.Slot.Config, rng);

                timeline.Add(new ModeDecisionRecord(
                    Tick: tick,
                    VirtualTimeSec: virtualTimeSec,
                    ZoneCode: currentZone,
                    SelectedKind: DecisionCandidateKind.Mechanic,
                    SelectedId: winner.Slot.Def.Id,
                    SelectedNameEn: winner.Slot.Def.NameEn,
                    SelectedNameZh: winner.Slot.Def.NameZh,
                    Action: winner.Slot.State.LastAction,
                    Outcome: winner.Slot.State.LastOutcome,
                    ReasonEn: winner.Slot.State.SummaryEn,
                    ReasonZh: winner.Slot.State.SummaryZh,
                    Skipped: skipped));
            }
            else if (modeTracker.HasPendingWork)
            {
                var step = modeTracker.ApplyNextStep();
                timeline.Add(new ModeDecisionRecord(
                    Tick: tick,
                    VirtualTimeSec: virtualTimeSec,
                    ZoneCode: currentZone,
                    SelectedKind: DecisionCandidateKind.Mode,
                    SelectedId: modeDef.Id,
                    SelectedNameEn: modeDef.NameEn,
                    SelectedNameZh: modeDef.NameZh,
                    Action: step.Action,
                    Outcome: step.Outcome,
                    ReasonEn: step.ReasonEn,
                    ReasonZh: step.ReasonZh,
                    Skipped: skipped));

                // Re-check immediate failure right after executing a mode step (e.g., honour loss spike in a trial room).
                if (TryCheckImmediateModeFailure(
                    modeId,
                    modeTracker,
                    tick,
                    zoneTicks,
                    maxZoneTicks,
                    enrageTimeoutTicks,
                    out finalStatus,
                    out endReasonCode,
                    out endReasonEn,
                    out endReasonZh))
                {
                    timeline.Add(new ModeDecisionRecord(
                        Tick: tick,
                        VirtualTimeSec: virtualTimeSec,
                        ZoneCode: currentZone,
                        SelectedKind: DecisionCandidateKind.System,
                        SelectedId: modeDef.Id,
                        SelectedNameEn: modeDef.NameEn,
                        SelectedNameZh: modeDef.NameZh,
                        Action: "mode_guard_stop",
                        Outcome: finalStatus.ToString().ToLowerInvariant(),
                        ReasonEn: endReasonEn,
                        ReasonZh: endReasonZh,
                        Skipped: []));
                    break;
                }
            }

            // 5. Passive tick passage for active time-sensitive mechanics (e.g., Breach timer).
            foreach (var slot in mechanicSlots)
            {
                if (slot.Config.Enabled && slot.Compatible && slot.State.ZoneActive
                    && slot.State.Status is MechanicOutcomeStatus.Discovered or MechanicOutcomeStatus.InProgress)
                {
                    slot.Handler.OnTickPassed(slot.State, slot.Config, tickStepSec);
                }
            }

            // 6. Check terminal completion once all scenario events up to maxEventTick are exhausted
            //    and no active eligible mechanics or pending mode steps remain.
            var hasActiveEligibleMechanic = mechanicSlots.Any(s =>
                s.Config.Enabled
                && s.Compatible
                && !(string.Equals(modeId, "campaign", StringComparison.OrdinalIgnoreCase) && !allowOptionalMechanics)
                && s.State.ZoneActive
                && s.State.Status is MechanicOutcomeStatus.Discovered or MechanicOutcomeStatus.InProgress);

            if (tick >= maxEventTick && !hasActiveEligibleMechanic && !modeTracker.HasPendingWork)
            {
                var completion = modeTracker.EvaluateCompletion(mechanicSlots);
                if (completion.Completed)
                {
                    finalStatus = ModeRunStatus.Completed;
                    endReasonCode = "objectives_completed";
                    endReasonEn = completion.ReasonEn;
                    endReasonZh = completion.ReasonZh;
                }
                else
                {
                    finalStatus = ModeRunStatus.Failed;
                    endReasonCode = "objectives_unmet";
                    endReasonEn = completion.ReasonEn;
                    endReasonZh = completion.ReasonZh;
                }
                break;
            }

            // Advance virtual clock for next tick.
            zoneTicks++;
            clock.AdvanceMs(tickStepMs);
            if (stepDelayMs > 0)
                Task.Delay(stepDelayMs, ct).GetAwaiter().GetResult();
        }

        // Handle loop exhaustion without hitting terminal status.
        if (finalStatus == ModeRunStatus.Pending)
        {
            var completion = modeTracker.EvaluateCompletion(mechanicSlots);
            if (completion.Completed)
            {
                finalStatus = ModeRunStatus.Completed;
                endReasonCode = "objectives_completed";
                endReasonEn = completion.ReasonEn;
                endReasonZh = completion.ReasonZh;
            }
            else
            {
                finalStatus = ModeRunStatus.Timeout;
                endReasonCode = string.Equals(modeId, "boss", StringComparison.OrdinalIgnoreCase)
                    ? "boss_enrage_timeout"
                    : "max_ticks_timeout";
                endReasonEn = $"Timed out after {ticksExecuted} ticks before completing all objectives. {completion.ReasonEn}";
                endReasonZh = $"达到最大 {ticksExecuted} Tick 超时上限，仍有未完成目标。{completion.ReasonZh}";
            }
        }

        // Compute final unmet/completed objectives & progress.
        var finalEval = modeTracker.EvaluateCompletion(mechanicSlots);
        var outcomes = mechanicSlots
            .Select(s => s.Handler.BuildOutcome(s.State, s.Config))
            .ToList();

        offlineGuard.AssertZeroRealBackendAccess();

        var result = new ModeRunResult
        {
            SessionId = sessionId,
            RunProfileId = runProfile.Id,
            RunProfileName = runProfile.Name,
            ModeId = modeDef.Id,
            BuildProfileId = runProfile.BuildProfileId,
            ScenarioId = scenario.Id,
            ScenarioNameEn = scenario.NameEn,
            ScenarioNameZh = scenario.NameZh,
            Seed = seed,
            Status = finalStatus,
            EndReasonCode = endReasonCode,
            EndReasonEn = endReasonEn,
            EndReasonZh = endReasonZh,
            TotalTicks = ticksExecuted,
            SimulatedDurationSec = Math.Round(ticksExecuted * tickStepSec, 3),
            DuplicateEventsIgnored = duplicateEventsIgnored,
            ZoneTransitions = zoneTransitions,
            ModeProgressPct = Math.Round(finalEval.ProgressPct, 1),
            CompletedModeObjectives = finalEval.CompletedObjectives,
            UnmetModeObjectives = finalEval.UnmetObjectives,
            PreservedCampaignGoals = modeTracker.PreservedCampaignGoals.ToList(),
            MechanicOutcomes = outcomes,
            Timeline = timeline,
            RealBackendAccessCount = offlineGuard.RealBackendAccessCount,
            CompletedAtUtc = DateTime.UtcNow
        };

        result.NormalizedDigest = ComputeNormalizedDigest(result);
        return result;
    }

    public static ModeRunComparison CompareRuns(
        ModeRunResult runA,
        ModeRunResult runB,
        string? labelA = null,
        string? labelB = null)
    {
        ArgumentNullException.ThrowIfNull(runA);
        ArgumentNullException.ThrowIfNull(runB);

        var resolvedLabelA = !string.IsNullOrWhiteSpace(labelA)
            ? labelA.Trim()
            : (!string.IsNullOrWhiteSpace(runA.RunProfileName) ? runA.RunProfileName : runA.RunProfileId);
        var resolvedLabelB = !string.IsNullOrWhiteSpace(labelB)
            ? labelB.Trim()
            : (!string.IsNullOrWhiteSpace(runB.RunProfileName) ? runB.RunProfileName : runB.RunProfileId);

        var orderA = ExtractMechanicOrder(runA.Timeline);
        var orderB = ExtractMechanicOrder(runB.Timeline);

        var firstDivergentTick = -1;
        string? divSummaryEn = null;
        string? divSummaryZh = null;

        var minLen = Math.Min(runA.Timeline.Count, runB.Timeline.Count);
        for (var i = 0; i < minLen; i++)
        {
            var a = runA.Timeline[i];
            var b = runB.Timeline[i];
            if (a.Tick != b.Tick
                || a.SelectedKind != b.SelectedKind
                || !string.Equals(a.SelectedId, b.SelectedId, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(a.Action, b.Action, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(a.Outcome, b.Outcome, StringComparison.OrdinalIgnoreCase))
            {
                firstDivergentTick = Math.Min(a.Tick, b.Tick);
                divSummaryEn = $"First divergence at tick {firstDivergentTick}: {resolvedLabelA} ran [{a.SelectedId}:{a.Action}] ({a.Outcome}) while {resolvedLabelB} ran [{b.SelectedId}:{b.Action}] ({b.Outcome}).";
                divSummaryZh = $"首次分歧出现在第 {firstDivergentTick} Tick：{resolvedLabelA} 执行 [{a.SelectedNameZh}:{a.Action}]（{a.Outcome}），而 {resolvedLabelB} 执行 [{b.SelectedNameZh}:{b.Action}]（{b.Outcome}）。";
                break;
            }
        }

        if (firstDivergentTick < 0 && runA.Timeline.Count != runB.Timeline.Count)
        {
            var extra = runA.Timeline.Count > runB.Timeline.Count
                ? runA.Timeline[minLen]
                : runB.Timeline[minLen];
            firstDivergentTick = extra.Tick;
            divSummaryEn = $"Timelines diverged in length at tick {firstDivergentTick} ({runA.Timeline.Count} vs {runB.Timeline.Count} records).";
            divSummaryZh = $"时间线在第 {firstDivergentTick} Tick 出现长度分歧（{runA.Timeline.Count} 条 vs {runB.Timeline.Count} 条记录）。";
        }

        if (divSummaryEn is null)
        {
            divSummaryEn = "No timeline divergence detected between the two runs.";
            divSummaryZh = "两次运行的时间线决策完全一致，无分歧。";
        }

        var diffsEn = new List<string>();
        var diffsZh = new List<string>();

        if (runA.Status != runB.Status)
        {
            diffsEn.Add($"Final status: {resolvedLabelA} = {runA.Status} vs {resolvedLabelB} = {runB.Status}.");
            diffsZh.Add($"最终状态：{resolvedLabelA} = {runA.Status}，{resolvedLabelB} = {runB.Status}。");
        }

        if (!orderA.SequenceEqual(orderB, StringComparer.OrdinalIgnoreCase))
        {
            var seqA = orderA.Count > 0 ? string.Join(" -> ", orderA) : "(none)";
            var seqB = orderB.Count > 0 ? string.Join(" -> ", orderB) : "(none)";
            diffsEn.Add($"Mechanic execution order: [{seqA}] vs [{seqB}].");
            diffsZh.Add($"赛季玩法执行顺序：[{seqA}] 对比 [{seqB}]。");
        }

        if (runA.TotalTicks != runB.TotalTicks || Math.Abs(runA.SimulatedDurationSec - runB.SimulatedDurationSec) > 0.001)
        {
            diffsEn.Add($"Duration/Ticks: {runA.TotalTicks} ticks ({runA.SimulatedDurationSec:0.##}s) vs {runB.TotalTicks} ticks ({runB.SimulatedDurationSec:0.##}s).");
            diffsZh.Add($"耗时与步数：{runA.TotalTicks} Tick（{runA.SimulatedDurationSec:0.##}秒）对比 {runB.TotalTicks} Tick（{runB.SimulatedDurationSec:0.##}秒）。");
        }

        if (Math.Abs(runA.ModeProgressPct - runB.ModeProgressPct) > 0.05)
        {
            diffsEn.Add($"Mode progress: {runA.ModeProgressPct:0.#}% vs {runB.ModeProgressPct:0.#}%.");
            diffsZh.Add($"模式进度：{runA.ModeProgressPct:0.#}% 对比 {runB.ModeProgressPct:0.#}%。");
        }

        var mapA = runA.MechanicOutcomes.ToDictionary(m => m.MechanicId, StringComparer.OrdinalIgnoreCase);
        var mapB = runB.MechanicOutcomes.ToDictionary(m => m.MechanicId, StringComparer.OrdinalIgnoreCase);
        var allMechanicIds = mapA.Keys.Union(mapB.Keys, StringComparer.OrdinalIgnoreCase)
            .OrderBy(id => id, StringComparer.OrdinalIgnoreCase);

        foreach (var mechId in allMechanicIds)
        {
            mapA.TryGetValue(mechId, out var mA);
            mapB.TryGetValue(mechId, out var mB);

            var statusA = mA?.Status ?? MechanicOutcomeStatus.NotEncountered;
            var statusB = mB?.Status ?? MechanicOutcomeStatus.NotEncountered;
            var nameEn = mA?.NameEn ?? mB?.NameEn ?? mechId;
            var nameZh = mA?.NameZh ?? mB?.NameZh ?? mechId;

            if (statusA != statusB)
            {
                diffsEn.Add($"{nameEn} status: {statusA} vs {statusB}.");
                diffsZh.Add($"{nameZh}状态：{statusA} 对比 {statusB}。");
            }

            if (mA is not null && mB is not null)
            {
                var metricKeys = mA.Metrics.Keys.Union(mB.Metrics.Keys, StringComparer.OrdinalIgnoreCase)
                    .OrderBy(k => k, StringComparer.OrdinalIgnoreCase);
                var metricDiffsEn = new List<string>();
                var metricDiffsZh = new List<string>();

                foreach (var mk in metricKeys)
                {
                    mA.Metrics.TryGetValue(mk, out var vA);
                    mB.Metrics.TryGetValue(mk, out var vB);
                    if (Math.Abs(vA - vB) > 0.001)
                    {
                        metricDiffsEn.Add($"{mk}: {vA:0.##} vs {vB:0.##}");
                        metricDiffsZh.Add($"{mk}: {vA:0.##} vs {vB:0.##}");
                    }
                }

                if (metricDiffsEn.Count > 0)
                {
                    diffsEn.Add($"{nameEn} metrics differed ({string.Join(", ", metricDiffsEn)}).");
                    diffsZh.Add($"{nameZh}指标差异（{string.Join("，", metricDiffsZh)}）。");
                }
            }
        }

        if (diffsEn.Count == 0 && !string.Equals(runA.NormalizedDigest, runB.NormalizedDigest, StringComparison.OrdinalIgnoreCase))
        {
            diffsEn.Add("Normalized run digests differ due to internal timeline details.");
            diffsZh.Add("两次运行的规范化摘要不同（时间线细节存在差异）。");
        }

        return new ModeRunComparison(
            RunALabel: resolvedLabelA,
            RunBLabel: resolvedLabelB,
            RunA: runA,
            RunB: runB,
            MechanicOrderA: orderA,
            MechanicOrderB: orderB,
            FirstDivergentTick: firstDivergentTick,
            DivergenceSummaryEn: divSummaryEn,
            DivergenceSummaryZh: divSummaryZh,
            DifferencesEn: diffsEn,
            DifferencesZh: diffsZh);
    }

    private static List<string> ExtractMechanicOrder(IReadOnlyList<ModeDecisionRecord> timeline)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        foreach (var rec in timeline)
        {
            if (rec.SelectedKind == DecisionCandidateKind.Mechanic && seen.Add(rec.SelectedId))
                order.Add(rec.SelectedId);
        }
        return order;
    }

    private static List<FieldValidationError> ValidateForRun(RunProfile profile, BuildProfileRegistry? buildRegistry)
    {
        var errors = new List<FieldValidationError>();

        var modeId = profile.ModeId?.Trim() ?? "";
        var modeDef = ModeRegistry.Get(modeId);
        if (modeDef is null)
        {
            errors.Add(new FieldValidationError(
                "modeId",
                "unknown_mode",
                $"Unknown mode '{modeId}'.",
                $"未知模式 '{modeId}'。"));
        }
        else
        {
            errors.AddRange(ModeRegistry.ValidateModeSettings(modeDef.Id, profile.ModeSettings));
        }

        if (buildRegistry is not null)
        {
            var buildId = profile.BuildProfileId?.Trim() ?? "";
            if (string.IsNullOrEmpty(buildId) || buildRegistry.GetProfile(buildId) is null)
            {
                errors.Add(new FieldValidationError(
                    "buildProfileId",
                    "unknown_build_profile",
                    $"Build profile '{buildId}' was not found.",
                    $"构筑方案 '{buildId}' 不存在。"));
            }
        }

        if (string.Equals(modeId, "campaign", StringComparison.OrdinalIgnoreCase))
        {
            var campaignId = ResolveCampaignProfileId(profile, ModeRegistry.GetDefaultSettings("campaign"));
            if (ModeRegistry.GetCampaignProfile(campaignId) is null)
            {
                errors.Add(new FieldValidationError(
                    "campaignProfileId",
                    "unknown_campaign_profile",
                    $"Unknown campaign profile '{campaignId}'.",
                    $"未知剧情路线方案 '{campaignId}'。"));
            }
        }

        if (profile.Mechanics is not null)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var mech in profile.Mechanics)
            {
                var id = mech?.Id?.Trim() ?? "";
                if (!string.IsNullOrEmpty(id) && !seen.Add(id))
                {
                    errors.Add(new FieldValidationError(
                        $"mechanics[{id}]",
                        "duplicate_mechanic",
                        $"Duplicate mechanic entry '{id}'.",
                        $"重复的玩法配置项 '{id}'。"));
                    continue;
                }

                errors.AddRange(MechanicRegistry.ValidateMechanicConfig(modeDef?.Id ?? modeId, mech));
            }
        }

        return errors;
    }

    private static bool TryCheckImmediateModeFailure(
        string modeId,
        ModeRuntimeTracker tracker,
        int tick,
        int zoneTicks,
        int maxZoneTicks,
        int enrageTimeoutTicks,
        out ModeRunStatus status,
        out string code,
        out string reasonEn,
        out string reasonZh)
    {
        if (tracker.ModeFailed)
        {
            status = ModeRunStatus.Failed;
            code = "mode_event_failed";
            reasonEn = tracker.FailReasonEn;
            reasonZh = tracker.FailReasonZh;
            return true;
        }

        if (string.Equals(modeId, "ascendancy", StringComparison.OrdinalIgnoreCase)
            && tracker.HonourLossPct > tracker.MaxHonourLossPct)
        {
            status = ModeRunStatus.Failed;
            code = "honour_budget_exceeded";
            reasonEn = $"Ascendancy trial failed: honour loss ({tracker.HonourLossPct:0.#}%) exceeded maxHonourLossPct ({tracker.MaxHonourLossPct}%).";
            reasonZh = $"升华试炼失败：荣誉损耗（{tracker.HonourLossPct:0.#}%）超过上限（{tracker.MaxHonourLossPct}%）。";
            return true;
        }

        if (string.Equals(modeId, "boss", StringComparison.OrdinalIgnoreCase)
            && tracker.Deaths > tracker.MaxDeaths)
        {
            status = ModeRunStatus.Failed;
            code = "max_deaths_exceeded";
            reasonEn = $"Boss encounter failed: deaths ({tracker.Deaths}) exceeded maxDeaths ({tracker.MaxDeaths}).";
            reasonZh = $"首领战失败：死亡次数（{tracker.Deaths}）超过允许上限（{tracker.MaxDeaths}）。";
            return true;
        }

        if (string.Equals(modeId, "boss", StringComparison.OrdinalIgnoreCase)
            && tick >= enrageTimeoutTicks
            && !tracker.BossDefeated)
        {
            status = ModeRunStatus.Timeout;
            code = "boss_enrage_timeout";
            reasonEn = $"Boss '{tracker.TargetBossId}' enraged after {enrageTimeoutTicks} ticks before defeat.";
            reasonZh = $"首领 '{tracker.TargetBossId}' 在 {enrageTimeoutTicks} Tick 后狂暴超时，未能击败。";
            return true;
        }

        if (string.Equals(modeId, "campaign", StringComparison.OrdinalIgnoreCase)
            && zoneTicks >= maxZoneTicks)
        {
            status = ModeRunStatus.Timeout;
            code = "campaign_zone_timeout";
            reasonEn = $"Campaign zone timed out after {maxZoneTicks} ticks.";
            reasonZh = $"剧情单区域耗时达到 {maxZoneTicks} Tick 上限超时。";
            return true;
        }

        status = ModeRunStatus.Pending;
        code = "";
        reasonEn = "";
        reasonZh = "";
        return false;
    }

    private static string ResolveCampaignProfileId(RunProfile profile, IReadOnlyDictionary<string, JsonElement> defaults)
    {
        if (!string.IsNullOrWhiteSpace(profile.CampaignProfileId))
            return profile.CampaignProfileId.Trim();
        if (ModeJson.TryGetString(profile.ModeSettings, "campaignProfileId", out var fromSettings) && !string.IsNullOrWhiteSpace(fromSettings))
            return fromSettings.Trim();
        if (ModeJson.TryGetString(defaults, "campaignProfileId", out var fromDef) && !string.IsNullOrWhiteSpace(fromDef))
            return fromDef.Trim();
        return "act1_clearfell";
    }

    private static bool GetModeBool(IReadOnlyDictionary<string, JsonElement>? settings, IReadOnlyDictionary<string, JsonElement> defaults, string key, bool fallback)
    {
        if (ModeJson.TryGetBool(settings, key, out var val))
            return val;
        if (ModeJson.TryGetBool(defaults, key, out var defVal))
            return defVal;
        return fallback;
    }

    private static int GetModeInt(IReadOnlyDictionary<string, JsonElement>? settings, IReadOnlyDictionary<string, JsonElement> defaults, string key, int fallback)
    {
        if (ModeJson.TryGetInt(settings, key, out var val))
            return val;
        if (ModeJson.TryGetInt(defaults, key, out var defVal))
            return defVal;
        return fallback;
    }

    private static string GetModeString(IReadOnlyDictionary<string, JsonElement>? settings, IReadOnlyDictionary<string, JsonElement> defaults, string key, string fallback)
    {
        if (ModeJson.TryGetString(settings, key, out var val) && !string.IsNullOrWhiteSpace(val))
            return val.Trim();
        if (ModeJson.TryGetString(defaults, key, out var defVal) && !string.IsNullOrWhiteSpace(defVal))
            return defVal.Trim();
        return fallback;
    }

    internal static string ComputeNormalizedDigest(ModeRunResult result)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder(1024);
        sb.Append("v1|")
          .Append(result.RunProfileId).Append('|')
          .Append(result.ModeId).Append('|')
          .Append(result.BuildProfileId).Append('|')
          .Append(result.ScenarioId).Append('|')
          .Append(result.Seed.ToString(inv)).Append('|')
          .Append(result.Status).Append('|')
          .Append(result.EndReasonCode).Append('|')
          .Append(result.TotalTicks.ToString(inv)).Append('|')
          .Append(result.SimulatedDurationSec.ToString("0.###", inv)).Append('|')
          .Append(result.DuplicateEventsIgnored.ToString(inv)).Append('|')
          .Append(result.ZoneTransitions.ToString(inv)).Append('|')
          .Append(result.ModeProgressPct.ToString("0.#", inv)).Append('|')
          .Append(result.RealBackendAccessCount.ToString(inv)).Append('\n');

        foreach (var obj in result.CompletedModeObjectives)
            sb.Append("CO:").Append(obj).Append('\n');
        foreach (var obj in result.UnmetModeObjectives)
            sb.Append("UO:").Append(obj).Append('\n');
        foreach (var goal in result.PreservedCampaignGoals)
            sb.Append("CG:").Append(goal).Append('\n');

        foreach (var m in result.MechanicOutcomes.OrderBy(o => o.MechanicId, StringComparer.OrdinalIgnoreCase))
        {
            sb.Append("M:")
              .Append(m.MechanicId).Append('|')
              .Append(m.Enabled ? '1' : '0').Append('|')
              .Append(m.Priority.ToString(inv)).Append('|')
              .Append(m.Status).Append('|')
              .Append(m.EventsProcessed.ToString(inv)).Append('|')
              .Append(m.ProgressCurrent.ToString(inv)).Append('/')
              .Append(m.ProgressTarget.ToString(inv));

            foreach (var kv in m.Metrics.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            {
                sb.Append('|').Append(kv.Key).Append('=').Append(kv.Value.ToString("0.###", inv));
            }
            sb.Append('\n');
        }

        foreach (var rec in result.Timeline)
        {
            sb.Append("T:")
              .Append(rec.Tick.ToString(inv)).Append('|')
              .Append(rec.VirtualTimeSec.ToString("0.###", inv)).Append('|')
              .Append(rec.ZoneCode).Append('|')
              .Append(rec.SelectedKind).Append('|')
              .Append(rec.SelectedId).Append('|')
              .Append(rec.Action).Append('|')
              .Append(rec.Outcome);

            foreach (var skip in rec.Skipped)
            {
                sb.Append("|S:").Append(skip.Kind).Append(':').Append(skip.Id).Append(':').Append(skip.ReasonCode);
            }
            sb.Append('\n');
        }

        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private sealed record MechanicSlot(
        MechanicDefinition Def,
        RunMechanicConfig Config,
        IOfflineMechanicHandler Handler,
        MechanicRuntimeState State,
        bool Compatible);

    private sealed record ModeStepResult(string Action, string Outcome, string ReasonEn, string ReasonZh);

    private sealed record ModeCompletionCheck(
        bool Completed,
        double ProgressPct,
        List<string> CompletedObjectives,
        List<string> UnmetObjectives,
        string ReasonEn,
        string ReasonZh);

    private sealed class ModeRuntimeTracker
    {
        private readonly ModeDefinition _modeDef;
        private readonly CampaignProfileCatalogEntry? _campaignProfile;
        private readonly int _minMapClearPct;
        private readonly bool _bossRequired;
        private readonly bool _requireAllEnabledMechanics;
        private readonly int _requiredRooms;
        private readonly bool _bossStageRequired;
        private readonly bool _requireAllPhases;
        private readonly int _totalCampaignObjectives;
        private readonly int _totalBossPhases;
        private readonly Queue<ScenarioEvent> _pendingEvents = new();

        public ModeRuntimeTracker(
            ModeDefinition modeDef,
            CampaignProfileCatalogEntry? campaignProfile,
            int minMapClearPct,
            bool bossRequired,
            bool requireAllEnabledMechanics,
            int requiredRooms,
            int maxHonourLossPct,
            bool bossStageRequired,
            string targetBossId,
            bool requireAllPhases,
            int maxDeaths,
            int totalCampaignObjectives,
            int totalBossPhases)
        {
            _modeDef = modeDef;
            _campaignProfile = campaignProfile;
            _minMapClearPct = minMapClearPct;
            _bossRequired = bossRequired;
            _requireAllEnabledMechanics = requireAllEnabledMechanics;
            _requiredRooms = requiredRooms;
            MaxHonourLossPct = maxHonourLossPct;
            _bossStageRequired = bossStageRequired;
            TargetBossId = targetBossId;
            _requireAllPhases = requireAllPhases;
            MaxDeaths = maxDeaths;
            _totalCampaignObjectives = totalCampaignObjectives;
            _totalBossPhases = totalBossPhases;
        }

        public int MaxHonourLossPct { get; }
        public string TargetBossId { get; }
        public int MaxDeaths { get; }

        public bool ModeFailed { get; set; }
        public string FailReasonEn { get; set; } = "";
        public string FailReasonZh { get; set; } = "";

        public double MapClearPct { get; private set; }
        public bool BossDefeated { get; private set; }
        public int RoomsCompleted { get; private set; }
        public double HonourLossPct { get; set; }
        public bool TrialBossCleared { get; private set; }
        public int BossPhasesCompleted { get; private set; }
        public int Deaths { get; set; }
        public List<string> PreservedCampaignGoals { get; } = new();

        public bool HasPendingWork => _pendingEvents.Count > 0;

        public void EnqueueEvent(ScenarioEvent ev)
        {
            _pendingEvents.Enqueue(ev);
        }

        public ModeStepResult ApplyNextStep()
        {
            var ev = _pendingEvents.Dequeue();
            var kind = (ev.Kind ?? "").Trim().ToLowerInvariant();
            var modeId = _modeDef.Id;

            if (string.Equals(modeId, "campaign", StringComparison.OrdinalIgnoreCase))
            {
                var goalName = !string.IsNullOrWhiteSpace(ev.LabelEn)
                    ? ev.LabelEn
                    : (!string.IsNullOrWhiteSpace(ev.TargetId) ? ev.TargetId : ev.EventId);
                if (!string.IsNullOrWhiteSpace(goalName) && !PreservedCampaignGoals.Contains(goalName, StringComparer.OrdinalIgnoreCase))
                    PreservedCampaignGoals.Add(goalName);

                var reasonEn = !string.IsNullOrWhiteSpace(ev.LabelEn)
                    ? $"Completed campaign objective: {ev.LabelEn}."
                    : $"Completed campaign objective '{goalName}'.";
                var reasonZh = !string.IsNullOrWhiteSpace(ev.LabelZh)
                    ? $"完成剧情目标：{ev.LabelZh}。"
                    : $"完成剧情目标 '{goalName}'。";
                return new ModeStepResult("complete_campaign_objective", "completed", reasonEn, reasonZh);
            }

            if (string.Equals(modeId, "endgame", StringComparison.OrdinalIgnoreCase))
            {
                if (kind == "mode_boss")
                {
                    BossDefeated = true;
                    var reasonEn = !string.IsNullOrWhiteSpace(ev.LabelEn)
                        ? ev.LabelEn
                        : "Defeated the map boss.";
                    var reasonZh = !string.IsNullOrWhiteSpace(ev.LabelZh)
                        ? ev.LabelZh
                        : "已击败地图首领。";
                    return new ModeStepResult("defeat_map_boss", "completed", reasonEn, reasonZh);
                }

                if (ModeJson.TryGetDouble(ev.Data, "clearPct", out var absClear))
                    MapClearPct = Math.Clamp(Math.Max(MapClearPct, absClear), 0, 100);
                else if (ModeJson.TryGetDouble(ev.Data, "clearDelta", out var deltaClear))
                    MapClearPct = Math.Clamp(MapClearPct + Math.Max(0, deltaClear), 0, 100);
                else
                    MapClearPct = Math.Clamp(MapClearPct + 35, 0, 100);

                var clrEn = !string.IsNullOrWhiteSpace(ev.LabelEn)
                    ? $"{ev.LabelEn} (clear={MapClearPct:0.#}%/{_minMapClearPct}%)."
                    : $"Cleared map packs to {MapClearPct:0.#}% (target {_minMapClearPct}%).";
                var clrZh = !string.IsNullOrWhiteSpace(ev.LabelZh)
                    ? $"{ev.LabelZh}（清图率 {MapClearPct:0.#}%/{_minMapClearPct}%）。"
                    : $"推进终局刷图清图率至 {MapClearPct:0.#}%（目标 {_minMapClearPct}%）。";
                return new ModeStepResult("advance_map_clear", MapClearPct >= _minMapClearPct ? "target_met" : "in_progress", clrEn, clrZh);
            }

            if (string.Equals(modeId, "ascendancy", StringComparison.OrdinalIgnoreCase))
            {
                if (ModeJson.TryGetDouble(ev.Data, "honourLossPct", out var absLoss))
                    HonourLossPct = Math.Max(HonourLossPct, absLoss);
                else if (ModeJson.TryGetDouble(ev.Data, "honourLossDelta", out var deltaLoss))
                    HonourLossPct += Math.Max(0, deltaLoss);

                if (kind == "mode_boss")
                {
                    TrialBossCleared = true;
                    var bEn = !string.IsNullOrWhiteSpace(ev.LabelEn)
                        ? $"{ev.LabelEn} (honourLoss={HonourLossPct:0.#}%/{MaxHonourLossPct}%)."
                        : $"Cleared ascendancy trial boss (honourLoss={HonourLossPct:0.#}%/{MaxHonourLossPct}%).";
                    var bZh = !string.IsNullOrWhiteSpace(ev.LabelZh)
                        ? $"{ev.LabelZh}（荣誉损耗 {HonourLossPct:0.#}%/{MaxHonourLossPct}%）。"
                        : $"击败升华试炼首领（荣誉损耗 {HonourLossPct:0.#}%/{MaxHonourLossPct}%）。";
                    return new ModeStepResult("clear_trial_boss", "completed", bEn, bZh);
                }

                RoomsCompleted++;
                var rEn = !string.IsNullOrWhiteSpace(ev.LabelEn)
                    ? $"{ev.LabelEn} (rooms={RoomsCompleted}/{_requiredRooms}, honourLoss={HonourLossPct:0.#}%/{MaxHonourLossPct}%)."
                    : $"Cleared trial room {RoomsCompleted}/{_requiredRooms} (honourLoss={HonourLossPct:0.#}%).";
                var rZh = !string.IsNullOrWhiteSpace(ev.LabelZh)
                    ? $"{ev.LabelZh}（已通关房间 {RoomsCompleted}/{_requiredRooms}，荣誉损耗 {HonourLossPct:0.#}%/{MaxHonourLossPct}%）。"
                    : $"通关第 {RoomsCompleted}/{_requiredRooms} 个试炼房间（荣誉损耗 {HonourLossPct:0.#}%）。";
                return new ModeStepResult("clear_trial_room", RoomsCompleted >= _requiredRooms ? "rooms_met" : "in_progress", rEn, rZh);
            }

            // Boss mode
            if (ModeJson.TryGetInt(ev.Data, "deathsDelta", out var deathsDelta) && deathsDelta > 0)
                Deaths += deathsDelta;

            var targetMatches = string.IsNullOrWhiteSpace(ev.TargetId)
                || string.Equals(ev.TargetId.Trim(), TargetBossId, StringComparison.OrdinalIgnoreCase);

            if (kind == "mode_boss")
            {
                if (targetMatches)
                    BossDefeated = true;

                var bdEn = !string.IsNullOrWhiteSpace(ev.LabelEn)
                    ? $"{ev.LabelEn} (deaths={Deaths}/{MaxDeaths})."
                    : $"Defeated target boss '{TargetBossId}' (deaths={Deaths}/{MaxDeaths}).";
                var bdZh = !string.IsNullOrWhiteSpace(ev.LabelZh)
                    ? $"{ev.LabelZh}（死亡 {Deaths}/{MaxDeaths}）。"
                    : $"击败目标首领 '{TargetBossId}'（死亡 {Deaths}/{MaxDeaths}）。";
                return new ModeStepResult("defeat_target_boss", targetMatches ? "completed" : "ignored_other_boss", bdEn, bdZh);
            }

            if (targetMatches)
                BossPhasesCompleted++;

            var phEn = !string.IsNullOrWhiteSpace(ev.LabelEn)
                ? $"{ev.LabelEn} (phase {BossPhasesCompleted}/{Math.Max(1, _totalBossPhases)})."
                : $"Cleared boss phase {BossPhasesCompleted}/{Math.Max(1, _totalBossPhases)} for '{TargetBossId}'.";
            var phZh = !string.IsNullOrWhiteSpace(ev.LabelZh)
                ? $"{ev.LabelZh}（阶段 {BossPhasesCompleted}/{Math.Max(1, _totalBossPhases)}）。"
                : $"完成目标首领 '{TargetBossId}' 第 {BossPhasesCompleted}/{Math.Max(1, _totalBossPhases)} 阶段。";
            return new ModeStepResult("clear_boss_phase", "in_progress", phEn, phZh);
        }

        public ModeCompletionCheck EvaluateCompletion(IReadOnlyList<MechanicSlot> mechanicSlots)
        {
            var completed = new List<string>();
            var unmet = new List<string>();
            var modeId = _modeDef.Id;

            if (string.Equals(modeId, "campaign", StringComparison.OrdinalIgnoreCase))
            {
                completed.AddRange(PreservedCampaignGoals);
                var target = Math.Max(1, _totalCampaignObjectives);
                var pct = _totalCampaignObjectives > 0
                    ? Math.Min(100.0, 100.0 * PreservedCampaignGoals.Count / target)
                    : 100.0;

                if (_totalCampaignObjectives > 0 && PreservedCampaignGoals.Count < _totalCampaignObjectives)
                {
                    unmet.Add($"Campaign objectives remaining: {PreservedCampaignGoals.Count}/{_totalCampaignObjectives}");
                }

                var ok = unmet.Count == 0 && !ModeFailed;
                var profileLabel = _campaignProfile?.Id ?? "campaign";
                return new ModeCompletionCheck(
                    ok,
                    pct,
                    completed,
                    unmet,
                    ok
                        ? $"Campaign route '{profileLabel}' completed ({PreservedCampaignGoals.Count}/{_totalCampaignObjectives} objectives)."
                        : $"Campaign route '{profileLabel}' incomplete ({PreservedCampaignGoals.Count}/{_totalCampaignObjectives} objectives).",
                    ok
                        ? $"剧情路线 '{profileLabel}' 已完成（达成 {PreservedCampaignGoals.Count}/{_totalCampaignObjectives} 项区域目标）。"
                        : $"剧情路线 '{profileLabel}' 未完成（仅达成 {PreservedCampaignGoals.Count}/{_totalCampaignObjectives} 项区域目标）。");
            }

            if (string.Equals(modeId, "endgame", StringComparison.OrdinalIgnoreCase))
            {
                var clearOk = MapClearPct >= _minMapClearPct;
                if (clearOk)
                    completed.Add($"Map clear {MapClearPct:0.#}% >= {_minMapClearPct}%");
                else
                    unmet.Add($"Map clear {MapClearPct:0.#}% < {_minMapClearPct}%");

                if (_bossRequired)
                {
                    if (BossDefeated)
                        completed.Add("Map boss defeated");
                    else
                        unmet.Add("Map boss not defeated");
                }

                if (_requireAllEnabledMechanics)
                {
                    foreach (var slot in mechanicSlots.Where(s => s.Config.Enabled && s.Compatible))
                    {
                        if (slot.State.Status == MechanicOutcomeStatus.Completed)
                            completed.Add($"Mechanic completed: {slot.Def.Id}");
                        else
                            unmet.Add($"Mechanic not completed: {slot.Def.Id} ({slot.State.Status})");
                    }
                }

                var clearShare = Math.Min(1.0, _minMapClearPct > 0 ? MapClearPct / _minMapClearPct : 1.0);
                var pct = _bossRequired
                    ? (clearShare * 70.0) + (BossDefeated ? 30.0 : 0.0)
                    : clearShare * 100.0;

                var ok = unmet.Count == 0 && !ModeFailed;
                return new ModeCompletionCheck(
                    ok,
                    pct,
                    completed,
                    unmet,
                    ok
                        ? $"Endgame map completed (clear={MapClearPct:0.#}%, bossDefeated={BossDefeated})."
                        : $"Endgame map incomplete: {string.Join("; ", unmet)}.",
                    ok
                        ? $"终局地图已完成（清图率 {MapClearPct:0.#}%，首领击败={BossDefeated}）。"
                        : $"终局地图未完成：{string.Join("；", unmet)}。");
            }

            if (string.Equals(modeId, "ascendancy", StringComparison.OrdinalIgnoreCase))
            {
                if (RoomsCompleted >= _requiredRooms)
                    completed.Add($"Trial rooms cleared: {RoomsCompleted}/{_requiredRooms}");
                else
                    unmet.Add($"Trial rooms cleared: {RoomsCompleted}/{_requiredRooms}");

                if (HonourLossPct <= MaxHonourLossPct)
                    completed.Add($"Honour loss within budget: {HonourLossPct:0.#}% <= {MaxHonourLossPct}%");
                else
                    unmet.Add($"Honour loss exceeded: {HonourLossPct:0.#}% > {MaxHonourLossPct}%");

                if (_bossStageRequired)
                {
                    if (TrialBossCleared)
                        completed.Add("Trial boss defeated");
                    else
                        unmet.Add("Trial boss not defeated");
                }

                var roomShare = Math.Min(1.0, (double)RoomsCompleted / Math.Max(1, _requiredRooms));
                var pct = _bossStageRequired
                    ? (roomShare * 75.0) + (TrialBossCleared ? 25.0 : 0.0)
                    : roomShare * 100.0;

                var ok = unmet.Count == 0 && !ModeFailed;
                return new ModeCompletionCheck(
                    ok,
                    pct,
                    completed,
                    unmet,
                    ok
                        ? $"Ascendancy trial completed ({RoomsCompleted}/{_requiredRooms} rooms, honourLoss={HonourLossPct:0.#}%)."
                        : $"Ascendancy trial incomplete: {string.Join("; ", unmet)}.",
                    ok
                        ? $"升华试炼完成（通关 {RoomsCompleted}/{_requiredRooms} 间试炼房，荣誉损耗 {HonourLossPct:0.#}%）。"
                        : $"升华试炼未完成：{string.Join("；", unmet)}。");
            }

            // Boss mode
            if (_requireAllPhases && _totalBossPhases > 0)
            {
                if (BossPhasesCompleted >= _totalBossPhases)
                    completed.Add($"Boss phases cleared: {BossPhasesCompleted}/{_totalBossPhases}");
                else
                    unmet.Add($"Boss phases cleared: {BossPhasesCompleted}/{_totalBossPhases}");
            }

            if (BossDefeated)
                completed.Add($"Target boss '{TargetBossId}' defeated");
            else
                unmet.Add($"Target boss '{TargetBossId}' not defeated");

            if (Deaths <= MaxDeaths)
                completed.Add($"Deaths within budget: {Deaths}/{MaxDeaths}");
            else
                unmet.Add($"Deaths exceeded: {Deaths} > {MaxDeaths}");

            var totalUnits = (_requireAllPhases ? _totalBossPhases : 0) + 1;
            var doneUnits = (_requireAllPhases ? Math.Min(BossPhasesCompleted, _totalBossPhases) : 0) + (BossDefeated ? 1 : 0);
            var bossPct = 100.0 * doneUnits / Math.Max(1, totalUnits);

            var bossOk = unmet.Count == 0 && !ModeFailed;
            return new ModeCompletionCheck(
                bossOk,
                bossPct,
                completed,
                unmet,
                bossOk
                    ? $"Boss '{TargetBossId}' defeated across {BossPhasesCompleted} phase(s) with {Deaths}/{MaxDeaths} death(s)."
                    : $"Boss encounter incomplete: {string.Join("; ", unmet)}.",
                bossOk
                    ? $"目标首领 '{TargetBossId}' 已击败（完成 {BossPhasesCompleted} 个阶段，死亡 {Deaths}/{MaxDeaths} 次）。"
                    : $"首领战未完成：{string.Join("；", unmet)}。");
        }
    }
}

public sealed class ModeSessionManager : IDisposable
{
    private readonly object _sync = new();
    private readonly BuildProfileRegistry? _buildRegistry;
    private readonly IOfflineBackendGuard? _guard;
    private readonly int _maxHistory;
    private readonly LinkedList<ModeRunResult> _history = new();

    private long _nextSessionId;
    private long _activeSessionId;
    private string _activeProfileId = "";
    private string _activeScenarioId = "";
    private bool _running;
    private bool _cancelRequested;
    private DateTime _startedAtUtc;
    private ModeRunResult? _lastResult;
    private string? _lastError;
    private CancellationTokenSource? _activeCts;
    private Task? _activeTask;
    private bool _disposed;

    public ModeSessionManager(
        BuildProfileRegistry? buildRegistry = null,
        IOfflineBackendGuard? guard = null,
        int maxHistory = 20)
    {
        _buildRegistry = buildRegistry;
        _guard = guard;
        _maxHistory = Math.Clamp(maxHistory, 1, 100);
    }

    public ModeRunResult RunSynchronously(
        RunProfile profile,
        OfflineScenario scenario,
        int? seed = null,
        int stepDelayMs = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(scenario);

        var clonedProfile = profile.Clone();
        var (mySessionId, myCts, priorTask) = BeginNewSession(clonedProfile, scenario);
        WaitForPriorTaskQuietly(priorTask);

        try
        {
            var result = OfflineModeRunner.Run(
                clonedProfile,
                scenario,
                seedOverride: seed,
                buildRegistry: _buildRegistry,
                guard: _guard,
                ct: myCts.Token,
                sessionId: mySessionId,
                stepDelayMs: stepDelayMs);

            CompleteSession(mySessionId, myCts, result, error: null);
            return result;
        }
        catch (OperationCanceledException)
        {
            var cancelled = BuildCancelledResult(mySessionId, clonedProfile, scenario, seed);
            CompleteSession(mySessionId, myCts, cancelled, error: null);
            return cancelled;
        }
        catch (Exception ex)
        {
            CompleteSession(mySessionId, myCts, result: null, error: ex.Message);
            throw;
        }
    }

    public Task<ModeRunResult> StartAsync(
        RunProfile profile,
        OfflineScenario scenario,
        int? seed = null,
        int stepDelayMs = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(scenario);

        var clonedProfile = profile.Clone();
        var (mySessionId, myCts, priorTask) = BeginNewSession(clonedProfile, scenario);

        var task = Task.Run(() =>
        {
            WaitForPriorTaskQuietly(priorTask);

            try
            {
                myCts.Token.ThrowIfCancellationRequested();
                var result = OfflineModeRunner.Run(
                    clonedProfile,
                    scenario,
                    seedOverride: seed,
                    buildRegistry: _buildRegistry,
                    guard: _guard,
                    ct: myCts.Token,
                    sessionId: mySessionId,
                    stepDelayMs: stepDelayMs);

                CompleteSession(mySessionId, myCts, result, error: null);
                return result;
            }
            catch (OperationCanceledException)
            {
                var cancelled = BuildCancelledResult(mySessionId, clonedProfile, scenario, seed);
                CompleteSession(mySessionId, myCts, cancelled, error: null);
                return cancelled;
            }
            catch (Exception ex)
            {
                CompleteSession(mySessionId, myCts, result: null, error: ex.Message);
                throw;
            }
        });

        lock (_sync)
        {
            if (_activeSessionId == mySessionId)
                _activeTask = task;
        }

        return task;
    }

    public RunSessionInfo Stop(string? reason = null)
    {
        CancellationTokenSource? ctsToCancel;
        Task? taskToWait;
        long stoppedSessionId;

        lock (_sync)
        {
            stoppedSessionId = _activeSessionId;
            ctsToCancel = _activeCts;
            taskToWait = _activeTask;

            if (_running)
                _cancelRequested = true;

            if (!string.IsNullOrWhiteSpace(reason))
                _lastError = reason.Trim();
        }

        if (ctsToCancel is not null)
        {
            try
            {
                ctsToCancel.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already disposed by completing worker.
            }
        }

        WaitForPriorTaskQuietly(taskToWait);

        lock (_sync)
        {
            if (_activeSessionId == stoppedSessionId && _activeCts == ctsToCancel)
            {
                _running = false;
                if (taskToWait is null || taskToWait.IsCompleted)
                {
                    _activeCts?.Dispose();
                    _activeCts = null;
                    _activeTask = null;
                }
            }

            return BuildSessionInfoLocked();
        }
    }

    public bool OnActiveProfileSwitched(string newProfileId)
    {
        var normalized = newProfileId?.Trim() ?? "";
        var shouldStop = false;

        lock (_sync)
        {
            if (_running && !string.Equals(_activeProfileId, normalized, StringComparison.OrdinalIgnoreCase))
                shouldStop = true;
        }

        if (shouldStop)
        {
            Stop($"Stopped previous session because active profile switched to '{normalized}'.");
            return true;
        }

        return false;
    }

    public RunSessionInfo GetSessionInfo()
    {
        lock (_sync)
        {
            return BuildSessionInfoLocked();
        }
    }

    public IReadOnlyList<ModeRunResult> GetRecentHistory(int limit = 10)
    {
        var clamped = Math.Clamp(limit, 1, _maxHistory);
        lock (_sync)
        {
            return _history.Take(clamped).ToList();
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
                return;
            _disposed = true;
        }

        Stop();
    }

    private (long SessionId, CancellationTokenSource Cts, Task? PriorTask) BeginNewSession(
        RunProfile clonedProfile,
        OfflineScenario scenario)
    {
        CancellationTokenSource? oldCts;
        Task? priorTask;
        long mySessionId;
        var newCts = new CancellationTokenSource();

        lock (_sync)
        {
            oldCts = _activeCts;
            priorTask = _activeTask;

            mySessionId = ++_nextSessionId;
            _activeSessionId = mySessionId;
            _activeProfileId = clonedProfile.Id;
            _activeScenarioId = scenario.Id;
            _running = true;
            _cancelRequested = false;
            _startedAtUtc = DateTime.UtcNow;
            _lastError = null;
            _activeCts = newCts;
            _activeTask = null;
        }

        if (oldCts is not null)
        {
            try
            {
                oldCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Ignore if already disposed.
            }
        }

        return (mySessionId, newCts, priorTask);
    }

    private void CompleteSession(long sessionId, CancellationTokenSource cts, ModeRunResult? result, string? error)
    {
        lock (_sync)
        {
            if (_activeSessionId == sessionId)
            {
                _running = false;
                if (result is not null)
                {
                    _lastResult = result;
                    _history.AddFirst(result);
                    while (_history.Count > _maxHistory)
                        _history.RemoveLast();
                }

                if (error is not null)
                    _lastError = error;

                if (ReferenceEquals(_activeCts, cts))
                {
                    _activeCts = null;
                    _activeTask = null;
                }
            }
        }

        try
        {
            cts.Dispose();
        }
        catch (ObjectDisposedException)
        {
            // Ignore double dispose.
        }
    }

    private RunSessionInfo BuildSessionInfoLocked()
    {
        return new RunSessionInfo(
            SessionId: _activeSessionId,
            RunProfileId: _activeProfileId,
            ScenarioId: _activeScenarioId,
            Running: _running,
            CancelRequested: _cancelRequested,
            StartedAtUtc: _startedAtUtc,
            LastResult: _lastResult,
            Error: _lastError);
    }

    private static ModeRunResult BuildCancelledResult(
        long sessionId,
        RunProfile profile,
        OfflineScenario scenario,
        int? seed)
    {
        var result = new ModeRunResult
        {
            SessionId = sessionId,
            RunProfileId = profile.Id,
            RunProfileName = profile.Name,
            ModeId = profile.ModeId,
            BuildProfileId = profile.BuildProfileId,
            ScenarioId = scenario.Id,
            ScenarioNameEn = scenario.NameEn,
            ScenarioNameZh = scenario.NameZh,
            Seed = seed ?? scenario.DefaultSeed,
            Status = ModeRunStatus.Cancelled,
            EndReasonCode = "cancelled",
            EndReasonEn = "Offline simulation session was cancelled.",
            EndReasonZh = "离线模拟会话已取消。",
            RealBackendAccessCount = 0,
            CompletedAtUtc = DateTime.UtcNow
        };
        result.NormalizedDigest = OfflineModeRunner.ComputeNormalizedDigest(result);
        return result;
    }

    private static void WaitForPriorTaskQuietly(Task? task)
    {
        if (task is null || task.IsCompleted)
            return;

        try
        {
            task.Wait(TimeSpan.FromMilliseconds(1000));
        }
        catch
        {
            // Expected on cancellation or error in prior session.
        }
    }
}
