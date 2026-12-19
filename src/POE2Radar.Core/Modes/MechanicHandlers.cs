using System.Text.Json;

namespace POE2Radar.Core.Modes;

public sealed class MechanicRuntimeState
{
    public MechanicRuntimeState(string mechanicId)
    {
        MechanicId = mechanicId;
    }

    public string MechanicId { get; }
    public MechanicOutcomeStatus Status { get; set; } = MechanicOutcomeStatus.NotEncountered;
    public string CurrentZone { get; set; } = "";
    public bool ZoneActive { get; set; }
    public int EventsProcessed { get; set; }
    public int ProgressCurrent { get; set; }
    public int ProgressTarget { get; set; }
    public int DiscoveredTick { get; set; } = -1;
    public int LastEventTick { get; set; } = -1;
    public string LastAction { get; set; } = "";
    public string LastOutcome { get; set; } = "";
    public string SummaryEn { get; set; } = "";
    public string SummaryZh { get; set; } = "";
    public Dictionary<string, double> Metrics { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, bool> Flags { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Tags { get; } = new(StringComparer.OrdinalIgnoreCase);

    public double GetMetric(string key, double defaultValue = 0)
    {
        return Metrics.TryGetValue(key, out var val) ? val : defaultValue;
    }

    public int GetMetricInt(string key, int defaultValue = 0)
    {
        return Metrics.TryGetValue(key, out var val) ? (int)Math.Round(val) : defaultValue;
    }

    public void SetMetric(string key, double value)
    {
        Metrics[key] = Math.Round(value, 3);
    }

    public bool GetFlag(string key, bool defaultValue = false)
    {
        return Flags.TryGetValue(key, out var val) ? val : defaultValue;
    }

    public void SetFlag(string key, bool value)
    {
        Flags[key] = value;
    }

    public string GetTag(string key, string defaultValue = "")
    {
        return Tags.TryGetValue(key, out var val) ? val : defaultValue;
    }

    public void SetTag(string key, string value)
    {
        Tags[key] = value;
    }
}

public sealed record MechanicStepEvaluation(
    bool HasCandidate,
    string Action,
    string Outcome,
    string SummaryEn,
    string SummaryZh,
    string? SkipReasonCode = null,
    string? SkipReasonEn = null,
    string? SkipReasonZh = null);

public interface IOfflineMechanicHandler
{
    string MechanicId { get; }
    MechanicRuntimeState CreateInitialState(RunMechanicConfig config);
    void OnZoneChanged(MechanicRuntimeState state, string newZone);
    void IngestEvent(MechanicRuntimeState state, ScenarioEvent ev, RunMechanicConfig config, Random rng);
    MechanicStepEvaluation EvaluateCandidate(MechanicRuntimeState state, RunMechanicConfig config);
    void ApplyStep(MechanicRuntimeState state, RunMechanicConfig config, Random rng);
    MechanicRunOutcome BuildOutcome(MechanicRuntimeState state, RunMechanicConfig config);
    void OnTickPassed(MechanicRuntimeState state, RunMechanicConfig config, double elapsedSec) { }
}

public abstract class OfflineMechanicHandlerBase : IOfflineMechanicHandler
{
    protected OfflineMechanicHandlerBase(string mechanicId)
    {
        MechanicId = mechanicId;
        Definition = MechanicRegistry.Get(mechanicId)
            ?? throw new InvalidOperationException($"Mechanic '{mechanicId}' is not registered in MechanicRegistry.");
        DefaultSettings = MechanicRegistry.GetDefaultSettings(mechanicId);
    }

    public string MechanicId { get; }
    protected MechanicDefinition Definition { get; }
    protected IReadOnlyDictionary<string, JsonElement> DefaultSettings { get; }

    public virtual MechanicRuntimeState CreateInitialState(RunMechanicConfig config)
    {
        return new MechanicRuntimeState(MechanicId)
        {
            Status = MechanicOutcomeStatus.NotEncountered,
            SummaryEn = $"{Definition.NameEn} was not encountered.",
            SummaryZh = $"未遇到{Definition.NameZh}。"
        };
    }

    public virtual void OnZoneChanged(MechanicRuntimeState state, string newZone)
    {
        var previousZone = state.CurrentZone;
        if (state.ZoneActive && state.Status is MechanicOutcomeStatus.Discovered or MechanicOutcomeStatus.InProgress)
        {
            state.Status = MechanicOutcomeStatus.Skipped;
            state.LastAction = "zone_exit_cleanup";
            state.LastOutcome = "skipped_zone_change";
            state.SummaryEn = $"Left zone '{previousZone}' before completing {Definition.NameEn}; cleared active zone state.";
            state.SummaryZh = $"离开区域 '{previousZone}' 时尚未完成{Definition.NameZh}，已清理区域内状态。";
            state.SetMetric("zoneAbortedCount", state.GetMetric("zoneAbortedCount") + 1);
        }

        state.ZoneActive = false;
        state.CurrentZone = newZone ?? "";
        ClearZoneLocalState(state);
    }

    protected virtual void ClearZoneLocalState(MechanicRuntimeState state)
    {
        state.Flags.Clear();
    }

    public void IngestEvent(MechanicRuntimeState state, ScenarioEvent ev, RunMechanicConfig config, Random rng)
    {
        state.EventsProcessed++;
        state.LastEventTick = ev.Tick;
        if (!string.IsNullOrWhiteSpace(ev.ZoneCode))
            state.CurrentZone = ev.ZoneCode;

        var kind = (ev.Kind ?? "").Trim().ToLowerInvariant();
        switch (kind)
        {
            case "mechanic_discover":
                OnDiscover(state, ev, config, rng);
                break;

            case "mechanic_progress":
                if (state.ZoneActive && state.Status is MechanicOutcomeStatus.Discovered or MechanicOutcomeStatus.InProgress)
                    OnProgress(state, ev, config, rng);
                break;

            case "mechanic_complete":
                if (state.ZoneActive && state.Status is MechanicOutcomeStatus.Discovered or MechanicOutcomeStatus.InProgress)
                {
                    state.Status = MechanicOutcomeStatus.Completed;
                    state.ZoneActive = false;
                    state.ProgressCurrent = Math.Max(state.ProgressCurrent, Math.Max(1, state.ProgressTarget));
                    state.LastAction = "mechanic_complete";
                    state.LastOutcome = "completed";
                    state.SummaryEn = !string.IsNullOrWhiteSpace(ev.LabelEn)
                        ? ev.LabelEn
                        : $"{Definition.NameEn} completed.";
                    state.SummaryZh = !string.IsNullOrWhiteSpace(ev.LabelZh)
                        ? ev.LabelZh
                        : $"{Definition.NameZh}已完成。";
                    OnExternalComplete(state, ev, config);
                }
                break;

            case "mechanic_expire":
                if (state.ZoneActive && state.Status is MechanicOutcomeStatus.Discovered or MechanicOutcomeStatus.InProgress)
                {
                    state.Status = MechanicOutcomeStatus.Expired;
                    state.ZoneActive = false;
                    state.LastAction = "mechanic_expire";
                    state.LastOutcome = "expired";
                    state.SummaryEn = !string.IsNullOrWhiteSpace(ev.LabelEn)
                        ? ev.LabelEn
                        : $"{Definition.NameEn} expired before completion.";
                    state.SummaryZh = !string.IsNullOrWhiteSpace(ev.LabelZh)
                        ? ev.LabelZh
                        : $"{Definition.NameZh}在完成前已超时失效。";
                }
                break;

            case "mechanic_fail":
                if (state.ZoneActive || state.Status is MechanicOutcomeStatus.NotEncountered or MechanicOutcomeStatus.Discovered or MechanicOutcomeStatus.InProgress)
                {
                    state.Status = MechanicOutcomeStatus.Failed;
                    state.ZoneActive = false;
                    state.LastAction = "mechanic_fail";
                    state.LastOutcome = "failed";
                    state.SummaryEn = !string.IsNullOrWhiteSpace(ev.LabelEn)
                        ? ev.LabelEn
                        : $"{Definition.NameEn} failed during encounter.";
                    state.SummaryZh = !string.IsNullOrWhiteSpace(ev.LabelZh)
                        ? ev.LabelZh
                        : $"{Definition.NameZh}执行失败。";
                }
                break;
        }
    }

    protected abstract void OnDiscover(MechanicRuntimeState state, ScenarioEvent ev, RunMechanicConfig config, Random rng);

    protected virtual void OnProgress(MechanicRuntimeState state, ScenarioEvent ev, RunMechanicConfig config, Random rng)
    {
    }

    protected virtual void OnExternalComplete(MechanicRuntimeState state, ScenarioEvent ev, RunMechanicConfig config)
    {
    }

    public abstract MechanicStepEvaluation EvaluateCandidate(MechanicRuntimeState state, RunMechanicConfig config);

    public abstract void ApplyStep(MechanicRuntimeState state, RunMechanicConfig config, Random rng);

    public virtual void OnTickPassed(MechanicRuntimeState state, RunMechanicConfig config, double elapsedSec)
    {
    }

    public virtual MechanicRunOutcome BuildOutcome(MechanicRuntimeState state, RunMechanicConfig config)
    {
        var summaryEn = string.IsNullOrWhiteSpace(state.SummaryEn)
            ? GetDefaultStatusSummaryEn(state.Status)
            : state.SummaryEn;
        var summaryZh = string.IsNullOrWhiteSpace(state.SummaryZh)
            ? GetDefaultStatusSummaryZh(state.Status)
            : state.SummaryZh;

        var sortedMetrics = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in state.Metrics.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            sortedMetrics[kv.Key] = Math.Round(kv.Value, 3);

        return new MechanicRunOutcome(
            MechanicId: Definition.Id,
            NameEn: Definition.NameEn,
            NameZh: Definition.NameZh,
            Enabled: config.Enabled,
            Priority: config.Priority,
            Status: state.Status,
            EventsProcessed: state.EventsProcessed,
            ProgressCurrent: state.ProgressCurrent,
            ProgressTarget: state.ProgressTarget,
            SummaryEn: summaryEn,
            SummaryZh: summaryZh,
            Metrics: sortedMetrics);
    }

    protected bool GetBoolSetting(RunMechanicConfig config, string key, bool fallback)
    {
        if (ModeJson.TryGetBool(config.Settings, key, out var val))
            return val;
        if (ModeJson.TryGetBool(DefaultSettings, key, out var defVal))
            return defVal;
        return fallback;
    }

    protected int GetIntSetting(RunMechanicConfig config, string key, int fallback)
    {
        if (ModeJson.TryGetInt(config.Settings, key, out var val))
            return val;
        if (ModeJson.TryGetInt(DefaultSettings, key, out var defVal))
            return defVal;
        return fallback;
    }

    protected string GetStringSetting(RunMechanicConfig config, string key, string fallback)
    {
        if (ModeJson.TryGetString(config.Settings, key, out var val) && !string.IsNullOrWhiteSpace(val))
            return val.Trim();
        if (ModeJson.TryGetString(DefaultSettings, key, out var defVal) && !string.IsNullOrWhiteSpace(defVal))
            return defVal.Trim();
        return fallback;
    }

    protected static MechanicStepEvaluation InactiveEvaluation(MechanicRuntimeState state)
    {
        if (state.Status is MechanicOutcomeStatus.Completed or MechanicOutcomeStatus.Skipped or MechanicOutcomeStatus.Expired or MechanicOutcomeStatus.Failed)
        {
            return new MechanicStepEvaluation(
                false,
                "none",
                state.Status.ToString().ToLowerInvariant(),
                state.SummaryEn,
                state.SummaryZh,
                "already_ended",
                "Mechanic already reached a terminal state.",
                "该玩法已进入终态。");
        }

        return new MechanicStepEvaluation(
            false,
            "none",
            "not_encountered",
            state.SummaryEn,
            state.SummaryZh,
            "missing_event",
            "No active encounter discovered for this mechanic.",
            "当前区域未发现该玩法事件。");
    }

    protected static void MarkSettingSkipped(MechanicRuntimeState state, string action, string reasonEn, string reasonZh)
    {
        state.Status = MechanicOutcomeStatus.Skipped;
        state.ZoneActive = false;
        state.LastAction = action;
        state.LastOutcome = "skipped";
        state.SummaryEn = reasonEn;
        state.SummaryZh = reasonZh;
    }

    private string GetDefaultStatusSummaryEn(MechanicOutcomeStatus status) => status switch
    {
        MechanicOutcomeStatus.Disabled => $"{Definition.NameEn} is disabled in this run profile.",
        MechanicOutcomeStatus.Incompatible => $"{Definition.NameEn} is incompatible with the selected mode.",
        MechanicOutcomeStatus.NotEncountered => $"{Definition.NameEn} did not appear in this scenario.",
        MechanicOutcomeStatus.Completed => $"{Definition.NameEn} completed.",
        MechanicOutcomeStatus.Skipped => $"{Definition.NameEn} was skipped.",
        MechanicOutcomeStatus.Expired => $"{Definition.NameEn} expired.",
        MechanicOutcomeStatus.Failed => $"{Definition.NameEn} failed.",
        _ => $"{Definition.NameEn} is {status}."
    };

    private string GetDefaultStatusSummaryZh(MechanicOutcomeStatus status) => status switch
    {
        MechanicOutcomeStatus.Disabled => $"{Definition.NameZh}在当前方案中未启用。",
        MechanicOutcomeStatus.Incompatible => $"{Definition.NameZh}与当前运行模式不兼容。",
        MechanicOutcomeStatus.NotEncountered => $"本次场景未遇到{Definition.NameZh}。",
        MechanicOutcomeStatus.Completed => $"{Definition.NameZh}已完成。",
        MechanicOutcomeStatus.Skipped => $"{Definition.NameZh}已跳过。",
        MechanicOutcomeStatus.Expired => $"{Definition.NameZh}已超时失效。",
        MechanicOutcomeStatus.Failed => $"{Definition.NameZh}执行失败。",
        _ => $"{Definition.NameZh}当前状态：{status}。"
    };
}

public sealed class ExpeditionMechanicHandler : OfflineMechanicHandlerBase
{
    public ExpeditionMechanicHandler() : base("expedition") { }

    protected override void OnDiscover(MechanicRuntimeState state, ScenarioEvent ev, RunMechanicConfig config, Random rng)
    {
        var explosivesAvailable = ModeJson.TryGetInt(ev.Data, "explosivesAvailable", out var exp) ? Math.Max(0, exp) : 3;
        var blastStages = ModeJson.TryGetInt(ev.Data, "blastStages", out var stages)
            ? Math.Max(1, stages)
            : Math.Max(1, explosivesAvailable);
        var remnantRisk = ModeJson.TryGetInt(ev.Data, "remnantRisk", out var risk) ? Math.Clamp(risk, 0, 10) : 4;
        var hasLogbook = ModeJson.TryGetBool(ev.Data, "hasLogbook", out var lb) && lb;

        state.Status = MechanicOutcomeStatus.Discovered;
        state.ZoneActive = true;
        state.DiscoveredTick = ev.Tick;
        state.ProgressCurrent = 0;
        state.ProgressTarget = blastStages;

        state.SetMetric("explosivesAvailable", explosivesAvailable);
        state.SetMetric("explosivesUsed", 0);
        state.SetMetric("blastStagesCompleted", 0);
        state.SetMetric("blastStagesTarget", blastStages);
        state.SetMetric("remnantRisk", remnantRisk);
        state.SetMetric("logbooksTargeted", 0);
        state.SetMetric("logbooksSecured", 0);
        state.SetFlag("hasLogbook", hasLogbook);

        state.SummaryEn = $"Discovered Expedition site (explosives={explosivesAvailable}, risk={remnantRisk}, logbook={hasLogbook}).";
        state.SummaryZh = $"发现先祖秘藏遗址（可用炸药={explosivesAvailable}，遗物风险={remnantRisk}，含日志={hasLogbook}）。";
    }

    protected override void OnProgress(MechanicRuntimeState state, ScenarioEvent ev, RunMechanicConfig config, Random rng)
    {
        if (ModeJson.TryGetInt(ev.Data, "remnantRisk", out var risk))
            state.SetMetric("remnantRisk", Math.Clamp(risk, 0, 10));
        if (ModeJson.TryGetInt(ev.Data, "explosivesAvailable", out var exp))
            state.SetMetric("explosivesAvailable", Math.Max(0, exp));
        if (ModeJson.TryGetBool(ev.Data, "hasLogbook", out var hasLogbook))
            state.SetFlag("hasLogbook", hasLogbook);
    }

    public override MechanicStepEvaluation EvaluateCandidate(MechanicRuntimeState state, RunMechanicConfig config)
    {
        if (!state.ZoneActive || state.Status is not (MechanicOutcomeStatus.Discovered or MechanicOutcomeStatus.InProgress))
            return InactiveEvaluation(state);

        var maxRemnantRisk = GetIntSetting(config, "maxRemnantRisk", 6);
        var minExplosives = GetIntSetting(config, "minExplosivesToCommit", 2);
        var prioritizeLogbooks = GetBoolSetting(config, "prioritizeLogbooks", true);

        var explosivesAvailable = state.GetMetricInt("explosivesAvailable");
        var explosivesUsed = state.GetMetricInt("explosivesUsed");
        var remnantRisk = state.GetMetricInt("remnantRisk");
        var hasLogbook = state.GetFlag("hasLogbook");
        var logbooksSecured = state.GetMetricInt("logbooksSecured");

        if (explosivesUsed == 0 && explosivesAvailable < minExplosives)
        {
            var reasonEn = $"Skipped Expedition: available explosives ({explosivesAvailable}) < minExplosivesToCommit ({minExplosives}).";
            var reasonZh = $"跳过先祖秘藏：可用炸药（{explosivesAvailable}）低于最低投入阈值（{minExplosives}）。";
            return new MechanicStepEvaluation(false, "skip_low_explosives", "skipped", reasonEn, reasonZh, "setting_filtered", reasonEn, reasonZh);
        }

        if (remnantRisk > maxRemnantRisk)
        {
            var reasonEn = $"Skipped Expedition: remnant risk ({remnantRisk}) exceeds maxRemnantRisk ({maxRemnantRisk}).";
            var reasonZh = $"跳过先祖秘藏：遗物风险（{remnantRisk}）超过上限（{maxRemnantRisk}）。";
            return new MechanicStepEvaluation(false, "skip_hazardous_remnant", "skipped", reasonEn, reasonZh, "setting_filtered", reasonEn, reasonZh);
        }

        var nextStage = state.GetMetricInt("blastStagesCompleted") + 1;
        var targetStages = Math.Max(1, state.GetMetricInt("blastStagesTarget", 1));
        var targetingLogbook = hasLogbook && prioritizeLogbooks && logbooksSecured == 0;
        var action = targetingLogbook ? "blast_logbook_stage" : "detonate_excavation_stage";
        var outcome = nextStage >= targetStages ? "completed" : "in_progress";
        var summaryEn = targetingLogbook
            ? $"Expedition stage {nextStage}/{targetStages}: prioritized Logbook blast marker (risk {remnantRisk}/{maxRemnantRisk})."
            : $"Expedition stage {nextStage}/{targetStages}: detonated excavation marker (risk {remnantRisk}/{maxRemnantRisk}).";
        var summaryZh = targetingLogbook
            ? $"先祖秘藏第 {nextStage}/{targetStages} 阶段：优先爆破日志目标（风险 {remnantRisk}/{maxRemnantRisk}）。"
            : $"先祖秘藏第 {nextStage}/{targetStages} 阶段：执行常规遗址爆破（风险 {remnantRisk}/{maxRemnantRisk}）。";

        return new MechanicStepEvaluation(true, action, outcome, summaryEn, summaryZh);
    }

    public override void ApplyStep(MechanicRuntimeState state, RunMechanicConfig config, Random rng)
    {
        var eval = EvaluateCandidate(state, config);
        if (!eval.HasCandidate)
        {
            if (eval.SkipReasonCode == "setting_filtered")
                MarkSettingSkipped(state, eval.Action, eval.SkipReasonEn ?? eval.SummaryEn, eval.SkipReasonZh ?? eval.SummaryZh);
            return;
        }

        var prioritizeLogbooks = GetBoolSetting(config, "prioritizeLogbooks", true);
        var hasLogbook = state.GetFlag("hasLogbook");

        state.Status = MechanicOutcomeStatus.InProgress;
        var explosivesUsed = state.GetMetricInt("explosivesUsed") + 1;
        var stagesCompleted = state.GetMetricInt("blastStagesCompleted") + 1;
        var targetStages = Math.Max(1, state.GetMetricInt("blastStagesTarget", 1));
        var explosivesAvailable = state.GetMetricInt("explosivesAvailable");

        state.SetMetric("explosivesUsed", explosivesUsed);
        state.SetMetric("blastStagesCompleted", stagesCompleted);
        state.ProgressCurrent = stagesCompleted;
        state.ProgressTarget = targetStages;

        if (hasLogbook && prioritizeLogbooks && state.GetMetricInt("logbooksSecured") == 0)
        {
            state.SetMetric("logbooksTargeted", 1);
            state.SetMetric("logbooksSecured", 1);
        }

        state.LastAction = eval.Action;
        if (stagesCompleted >= targetStages || explosivesUsed >= explosivesAvailable)
        {
            state.Status = MechanicOutcomeStatus.Completed;
            state.ZoneActive = false;
            state.LastOutcome = "completed";
            var lb = state.GetMetricInt("logbooksSecured");
            state.SummaryEn = $"Expedition completed ({stagesCompleted}/{targetStages} blasts, explosivesUsed={explosivesUsed}, logbooksSecured={lb}).";
            state.SummaryZh = $"先祖秘藏完成（爆破 {stagesCompleted}/{targetStages} 阶段，消耗炸药 {explosivesUsed}，获取日志 {lb}）。";
        }
        else
        {
            state.LastOutcome = "in_progress";
            state.SummaryEn = eval.SummaryEn;
            state.SummaryZh = eval.SummaryZh;
        }
    }
}

public sealed class BreachMechanicHandler : OfflineMechanicHandlerBase
{
    public BreachMechanicHandler() : base("breach") { }

    protected override void OnDiscover(MechanicRuntimeState state, ScenarioEvent ev, RunMechanicConfig config, Random rng)
    {
        var targetSplinters = GetIntSetting(config, "targetSplinterThreshold", 10);
        var timeRemainingSec = ModeJson.TryGetDouble(ev.Data, "timeRemainingSec", out var t) ? Math.Max(0, t) : 25.0;
        var stabilityPct = ModeJson.TryGetDouble(ev.Data, "stabilityPct", out var s) ? Math.Clamp(s, 0, 100) : 80.0;
        var splintersPerWave = ModeJson.TryGetInt(ev.Data, "splintersPerWave", out var spw) ? Math.Max(1, spw) : 4;
        var stabilityDecay = ModeJson.TryGetDouble(ev.Data, "stabilityDecayPerWave", out var dec) ? Math.Max(0, dec) : 6.0;

        state.Status = MechanicOutcomeStatus.Discovered;
        state.ZoneActive = true;
        state.DiscoveredTick = ev.Tick;
        state.ProgressCurrent = 0;
        state.ProgressTarget = targetSplinters;

        state.SetMetric("timeRemainingSec", timeRemainingSec);
        state.SetMetric("stabilityPct", stabilityPct);
        state.SetMetric("splintersCollected", 0);
        state.SetMetric("wavesCleared", 0);
        state.SetMetric("targetSplinterThreshold", targetSplinters);
        state.SetMetric("splintersPerWave", splintersPerWave);
        state.SetMetric("stabilityDecayPerWave", stabilityDecay);

        state.SummaryEn = $"Discovered Breach (time={timeRemainingSec:0.#}s, stability={stabilityPct:0.#}%).";
        state.SummaryZh = $"发现裂隙（剩余时间={timeRemainingSec:0.#}秒，稳定度={stabilityPct:0.#}%）。";
    }

    protected override void OnProgress(MechanicRuntimeState state, ScenarioEvent ev, RunMechanicConfig config, Random rng)
    {
        if (ModeJson.TryGetDouble(ev.Data, "timeRemainingSec", out var t))
            state.SetMetric("timeRemainingSec", Math.Max(0, t));
        if (ModeJson.TryGetDouble(ev.Data, "stabilityPct", out var s))
            state.SetMetric("stabilityPct", Math.Clamp(s, 0, 100));
        if (ModeJson.TryGetInt(ev.Data, "splintersDelta", out var delta))
        {
            var next = Math.Max(0, state.GetMetricInt("splintersCollected") + delta);
            state.SetMetric("splintersCollected", next);
            state.ProgressCurrent = next;
        }
    }

    public override void OnTickPassed(MechanicRuntimeState state, RunMechanicConfig config, double elapsedSec)
    {
        if (!state.ZoneActive || state.Status is not (MechanicOutcomeStatus.Discovered or MechanicOutcomeStatus.InProgress))
            return;

        var remaining = Math.Max(0, state.GetMetric("timeRemainingSec") - Math.Max(0, elapsedSec));
        state.SetMetric("timeRemainingSec", remaining);

        if (remaining <= 0)
        {
            var target = GetIntSetting(config, "targetSplinterThreshold", 10);
            var splinters = state.GetMetricInt("splintersCollected");
            state.ZoneActive = false;
            if (splinters >= target)
            {
                state.Status = MechanicOutcomeStatus.Completed;
                state.LastAction = "breach_close_target_met";
                state.LastOutcome = "completed";
                state.SummaryEn = $"Breach closed after reaching target ({splinters}/{target} splinters).";
                state.SummaryZh = $"裂隙关闭并达成目标（已收集碎片 {splinters}/{target}）。";
            }
            else
            {
                state.Status = MechanicOutcomeStatus.Expired;
                state.LastAction = "breach_timer_expired";
                state.LastOutcome = "expired";
                state.SummaryEn = $"Breach timer expired ({splinters}/{target} splinters collected).";
                state.SummaryZh = $"裂隙倒计时耗尽（收集碎片 {splinters}/{target}）。";
            }
        }
    }

    public override MechanicStepEvaluation EvaluateCandidate(MechanicRuntimeState state, RunMechanicConfig config)
    {
        if (!state.ZoneActive || state.Status is not (MechanicOutcomeStatus.Discovered or MechanicOutcomeStatus.InProgress))
            return InactiveEvaluation(state);

        var minTime = GetIntSetting(config, "minTimeRemainingSec", 15);
        var abortOnLowStability = GetBoolSetting(config, "abortOnLowStability", true);
        var targetSplinters = GetIntSetting(config, "targetSplinterThreshold", 10);

        var timeRemaining = state.GetMetric("timeRemainingSec");
        var stabilityPct = state.GetMetric("stabilityPct");

        if (timeRemaining <= 0)
        {
            var reasonEn = $"Breach expired with 0s remaining ({state.GetMetricInt("splintersCollected")}/{targetSplinters} splinters).";
            var reasonZh = $"裂隙剩余时间为 0 秒已失效（已收集碎片 {state.GetMetricInt("splintersCollected")}/{targetSplinters}）。";
            return new MechanicStepEvaluation(false, "breach_expired", "expired", reasonEn, reasonZh, "expired", reasonEn, reasonZh);
        }

        if (state.Status == MechanicOutcomeStatus.Discovered && timeRemaining < minTime)
        {
            var reasonEn = $"Skipped Breach: remaining time ({timeRemaining:0.#}s) < minTimeRemainingSec ({minTime}s).";
            var reasonZh = $"跳过裂隙：剩余时间（{timeRemaining:0.#}秒）低于最低要求（{minTime}秒）。";
            return new MechanicStepEvaluation(false, "skip_low_time", "skipped", reasonEn, reasonZh, "setting_filtered", reasonEn, reasonZh);
        }

        if (stabilityPct < 25)
        {
            if (abortOnLowStability)
            {
                var reasonEn = $"Aborted Breach safely: stability ({stabilityPct:0.#}%) dropped below 25%.";
                var reasonZh = $"裂隙安全提前退出：稳定度（{stabilityPct:0.#}%）低于 25%。";
                return new MechanicStepEvaluation(false, "abort_low_stability", "skipped", reasonEn, reasonZh, "setting_filtered", reasonEn, reasonZh);
            }

            if (stabilityPct <= 0)
            {
                var reasonEn = "Breach collapsed at 0% stability with abortOnLowStability disabled.";
                var reasonZh = "未开启低稳定度退出，裂隙稳定度归零导致坍塌失败。";
                return new MechanicStepEvaluation(false, "breach_collapse_fail", "failed", reasonEn, reasonZh, "failed", reasonEn, reasonZh);
            }
        }

        var nextWave = state.GetMetricInt("wavesCleared") + 1;
        var summaryEn = $"Expanded Breach wave {nextWave} (time={timeRemaining:0.#}s, stability={stabilityPct:0.#}%).";
        var summaryZh = $"推进裂隙第 {nextWave} 波（剩余时间={timeRemaining:0.#}秒，稳定度={stabilityPct:0.#}%）。";
        return new MechanicStepEvaluation(true, "expand_breach_wave", "in_progress", summaryEn, summaryZh);
    }

    public override void ApplyStep(MechanicRuntimeState state, RunMechanicConfig config, Random rng)
    {
        var eval = EvaluateCandidate(state, config);
        if (!eval.HasCandidate)
        {
            if (eval.SkipReasonCode == "setting_filtered")
                MarkSettingSkipped(state, eval.Action, eval.SkipReasonEn ?? eval.SummaryEn, eval.SkipReasonZh ?? eval.SummaryZh);
            else if (eval.SkipReasonCode == "expired")
            {
                state.Status = MechanicOutcomeStatus.Expired;
                state.ZoneActive = false;
                state.SummaryEn = eval.SkipReasonEn ?? eval.SummaryEn;
                state.SummaryZh = eval.SkipReasonZh ?? eval.SummaryZh;
            }
            else if (eval.SkipReasonCode == "failed")
            {
                state.Status = MechanicOutcomeStatus.Failed;
                state.ZoneActive = false;
                state.SummaryEn = eval.SkipReasonEn ?? eval.SummaryEn;
                state.SummaryZh = eval.SkipReasonZh ?? eval.SummaryZh;
            }

            return;
        }

        var targetSplinters = GetIntSetting(config, "targetSplinterThreshold", 10);
        var abortOnLowStability = GetBoolSetting(config, "abortOnLowStability", true);
        var timeRemaining = state.GetMetric("timeRemainingSec");
        var stabilityPct = state.GetMetric("stabilityPct");
        var splintersPerWave = Math.Max(1, state.GetMetricInt("splintersPerWave", 4));
        var stabilityDecay = state.GetMetric("stabilityDecayPerWave", 6.0);

        state.Status = MechanicOutcomeStatus.InProgress;
        var waves = state.GetMetricInt("wavesCleared") + 1;
        var tempoBonus = timeRemaining >= 18.0 ? 2 : (timeRemaining >= 12.0 ? 0 : -1);
        var gained = Math.Max(1, splintersPerWave + tempoBonus);
        var splinters = state.GetMetricInt("splintersCollected") + gained;
        var nextStability = Math.Max(0, stabilityPct - stabilityDecay);

        state.SetMetric("wavesCleared", waves);
        state.SetMetric("splintersCollected", splinters);
        state.SetMetric("stabilityPct", nextStability);
        state.SetMetric("targetSplinterThreshold", targetSplinters);
        state.ProgressCurrent = splinters;
        state.ProgressTarget = targetSplinters;
        state.LastAction = eval.Action;

        if (splinters >= targetSplinters)
        {
            state.Status = MechanicOutcomeStatus.Completed;
            state.ZoneActive = false;
            state.LastOutcome = "completed";
            state.SummaryEn = $"Breach completed: {splinters}/{targetSplinters} splinters across {waves} waves ({timeRemaining:0.#}s left, stability {nextStability:0.#}%).";
            state.SummaryZh = $"裂隙完成：推进 {waves} 波收集碎片 {splinters}/{targetSplinters}（剩余 {timeRemaining:0.#}秒，稳定度 {nextStability:0.#}%）。";
        }
        else if (nextStability <= 0 && !abortOnLowStability)
        {
            state.Status = MechanicOutcomeStatus.Failed;
            state.ZoneActive = false;
            state.LastOutcome = "failed";
            state.SummaryEn = $"Breach failed: stability hit 0% after {waves} waves ({splinters}/{targetSplinters} splinters).";
            state.SummaryZh = $"裂隙失败：第 {waves} 波后稳定度归零（已收集碎片 {splinters}/{targetSplinters}）。";
        }
        else
        {
            state.LastOutcome = "in_progress";
            state.SummaryEn = $"Cleared Breach wave {waves}: +{gained} splinters ({splinters}/{targetSplinters}, {timeRemaining:0.#}s left).";
            state.SummaryZh = $"清理裂隙第 {waves} 波：+{gained} 碎片（{splinters}/{targetSplinters}，剩余 {timeRemaining:0.#}秒）。";
        }
    }
}

public sealed class RitualMechanicHandler : OfflineMechanicHandlerBase
{
    public RitualMechanicHandler() : base("ritual") { }

    protected override void OnDiscover(MechanicRuntimeState state, ScenarioEvent ev, RunMechanicConfig config, Random rng)
    {
        var maxAltars = GetIntSetting(config, "maxAltarsToRun", 3);
        var totalAltars = ModeJson.TryGetInt(ev.Data, "totalAltars", out var tot) ? Math.Max(1, tot) : 3;
        var tributePerAltar = ModeJson.TryGetInt(ev.Data, "tributePerAltar", out var tpa) ? Math.Max(50, tpa) : 350;
        var hasChaosHazard = ModeJson.TryGetBool(ev.Data, "hasChaosHazard", out var ch) && ch;
        var target = Math.Min(maxAltars, totalAltars);

        state.Status = MechanicOutcomeStatus.Discovered;
        state.ZoneActive = true;
        state.DiscoveredTick = ev.Tick;
        state.ProgressCurrent = 0;
        state.ProgressTarget = target;

        state.SetMetric("altarsCompleted", 0);
        state.SetMetric("totalAltars", totalAltars);
        state.SetMetric("tribute", 0);
        state.SetMetric("tributePerAltar", tributePerAltar);
        state.SetMetric("deferredReward", 0);
        state.SetMetric("hasChaosHazard", hasChaosHazard ? 1 : 0);
        state.SetFlag("hasChaosHazard", hasChaosHazard);

        state.SummaryEn = $"Discovered Ritual site ({totalAltars} altars, chaosHazard={hasChaosHazard}).";
        state.SummaryZh = $"发现祭祀祭坛（共 {totalAltars} 座，混沌危险={hasChaosHazard}）。";
    }

    protected override void OnProgress(MechanicRuntimeState state, ScenarioEvent ev, RunMechanicConfig config, Random rng)
    {
        if (ModeJson.TryGetBool(ev.Data, "hasChaosHazard", out var ch))
        {
            state.SetFlag("hasChaosHazard", ch);
            state.SetMetric("hasChaosHazard", ch ? 1 : 0);
        }

        if (ModeJson.TryGetInt(ev.Data, "tributeDelta", out var td))
            state.SetMetric("tribute", Math.Max(0, state.GetMetricInt("tribute") + td));
    }

    public override MechanicStepEvaluation EvaluateCandidate(MechanicRuntimeState state, RunMechanicConfig config)
    {
        if (!state.ZoneActive || state.Status is not (MechanicOutcomeStatus.Discovered or MechanicOutcomeStatus.InProgress))
            return InactiveEvaluation(state);

        var skipChaosHazard = GetBoolSetting(config, "skipChaosHazard", true);
        var hasChaosHazard = state.GetFlag("hasChaosHazard");

        if (hasChaosHazard && skipChaosHazard)
        {
            var reasonEn = "Skipped Ritual altar due to lethal chaos hazard (skipChaosHazard=true).";
            var reasonZh = "检测到混沌危险祭坛且已开启跳过配置，已跳过本次祭祀。";
            return new MechanicStepEvaluation(false, "skip_chaos_hazard", "skipped", reasonEn, reasonZh, "setting_filtered", reasonEn, reasonZh);
        }

        var nextAltar = state.GetMetricInt("altarsCompleted") + 1;
        var target = Math.Max(1, state.ProgressTarget);
        var summaryEn = $"Activate Ritual altar {nextAltar}/{target}.";
        var summaryZh = $"激活第 {nextAltar}/{target} 座祭祀祭坛。";
        return new MechanicStepEvaluation(true, "activate_ritual_altar", nextAltar >= target ? "completed" : "in_progress", summaryEn, summaryZh);
    }

    public override void ApplyStep(MechanicRuntimeState state, RunMechanicConfig config, Random rng)
    {
        var eval = EvaluateCandidate(state, config);
        if (!eval.HasCandidate)
        {
            if (eval.SkipReasonCode == "setting_filtered")
                MarkSettingSkipped(state, eval.Action, eval.SkipReasonEn ?? eval.SummaryEn, eval.SkipReasonZh ?? eval.SummaryZh);
            return;
        }

        var maxAltars = GetIntSetting(config, "maxAltarsToRun", 3);
        var minTributeForDefer = GetIntSetting(config, "minTributeForDefer", 800);
        var totalAltars = Math.Max(1, state.GetMetricInt("totalAltars", 3));
        var effectiveTarget = Math.Min(maxAltars, totalAltars);
        var tributePerAltar = Math.Max(50, state.GetMetricInt("tributePerAltar", 350));

        state.Status = MechanicOutcomeStatus.InProgress;
        var altarsCompleted = state.GetMetricInt("altarsCompleted") + 1;
        var tribute = state.GetMetricInt("tribute") + tributePerAltar;
        var deferred = tribute >= minTributeForDefer ? 1 : 0;

        state.SetMetric("altarsCompleted", altarsCompleted);
        state.SetMetric("tribute", tribute);
        state.SetMetric("deferredReward", deferred);
        state.ProgressCurrent = altarsCompleted;
        state.ProgressTarget = effectiveTarget;
        state.LastAction = eval.Action;

        if (altarsCompleted >= effectiveTarget)
        {
            state.Status = MechanicOutcomeStatus.Completed;
            state.ZoneActive = false;
            state.LastOutcome = "completed";
            state.SummaryEn = $"Ritual completed ({altarsCompleted}/{effectiveTarget} altars, tribute={tribute}, deferredReward={deferred}).";
            state.SummaryZh = $"祭祀完成（完成 {altarsCompleted}/{effectiveTarget} 座祭坛，累计贡品 {tribute}，延后奖励={deferred}）。";
        }
        else
        {
            state.LastOutcome = "in_progress";
            state.SummaryEn = $"Completed Ritual altar {altarsCompleted}/{effectiveTarget} (tribute={tribute}).";
            state.SummaryZh = $"已完成第 {altarsCompleted}/{effectiveTarget} 座祭坛（累计贡品={tribute}）。";
        }
    }
}

public sealed class DeliriumMechanicHandler : OfflineMechanicHandlerBase
{
    public DeliriumMechanicHandler() : base("delirium") { }

    protected override void OnDiscover(MechanicRuntimeState state, ScenarioEvent ev, RunMechanicConfig config, Random rng)
    {
        var targetStage = GetIntSetting(config, "targetRewardStage", 4);
        var endEarly = GetBoolSetting(config, "endEarlyAtTarget", false);
        var fogDepthRisk = ModeJson.TryGetInt(ev.Data, "fogDepthRisk", out var risk) ? Math.Clamp(risk, 0, 10) : 2;
        var riskPerStep = ModeJson.TryGetInt(ev.Data, "riskPerStep", out var rps) ? Math.Max(0, rps) : 1;
        var stagePerStep = ModeJson.TryGetInt(ev.Data, "stagePerStep", out var sps) ? Math.Max(1, sps) : 1;
        var initialStage = ModeJson.TryGetInt(ev.Data, "rewardStage", out var st) ? Math.Max(0, st) : 0;
        var maxStages = ModeJson.TryGetInt(ev.Data, "maxStages", out var ms)
            ? Math.Max(targetStage, ms)
            : targetStage + 1;

        state.Status = MechanicOutcomeStatus.Discovered;
        state.ZoneActive = true;
        state.DiscoveredTick = ev.Tick;
        state.ProgressCurrent = initialStage;
        state.ProgressTarget = endEarly ? targetStage : maxStages;

        state.SetMetric("rewardStage", initialStage);
        state.SetMetric("targetRewardStage", targetStage);
        state.SetMetric("maxStages", maxStages);
        state.SetMetric("fogDepthRisk", fogDepthRisk);
        state.SetMetric("riskPerStep", riskPerStep);
        state.SetMetric("stagePerStep", stagePerStep);
        state.SetMetric("endedEarly", 0);

        state.SummaryEn = $"Discovered Delirium mirror (fogDepthRisk={fogDepthRisk}, targetStage={targetStage}).";
        state.SummaryZh = $"发现惊悸迷雾之镜（迷雾风险={fogDepthRisk}，目标奖励层数={targetStage}）。";
    }

    protected override void OnProgress(MechanicRuntimeState state, ScenarioEvent ev, RunMechanicConfig config, Random rng)
    {
        if (ModeJson.TryGetInt(ev.Data, "fogDepthRisk", out var risk))
            state.SetMetric("fogDepthRisk", Math.Clamp(risk, 0, 10));
        if (ModeJson.TryGetInt(ev.Data, "rewardStage", out var stage))
        {
            state.SetMetric("rewardStage", Math.Max(0, stage));
            state.ProgressCurrent = Math.Max(0, stage);
        }
    }

    public override MechanicStepEvaluation EvaluateCandidate(MechanicRuntimeState state, RunMechanicConfig config)
    {
        if (!state.ZoneActive || state.Status is not (MechanicOutcomeStatus.Discovered or MechanicOutcomeStatus.InProgress))
            return InactiveEvaluation(state);

        var maxFogDepthRisk = GetIntSetting(config, "maxFogDepthRisk", 7);
        var fogDepthRisk = state.GetMetricInt("fogDepthRisk");

        if (fogDepthRisk > maxFogDepthRisk)
        {
            var reasonEn = $"Aborted Delirium mirror safely: fog depth risk ({fogDepthRisk}) exceeds maxFogDepthRisk ({maxFogDepthRisk}).";
            var reasonZh = $"惊悸迷雾安全提前中止：迷雾深度风险（{fogDepthRisk}）超过上限（{maxFogDepthRisk}）。";
            return new MechanicStepEvaluation(false, "abort_high_fog_risk", "skipped", reasonEn, reasonZh, "setting_filtered", reasonEn, reasonZh);
        }

        var nextStage = state.GetMetricInt("rewardStage") + Math.Max(1, state.GetMetricInt("stagePerStep", 1));
        var target = GetIntSetting(config, "targetRewardStage", 4);
        var summaryEn = $"Push Delirium fog toward stage {nextStage} (target {target}, risk {fogDepthRisk}/{maxFogDepthRisk}).";
        var summaryZh = $"推进惊悸迷雾至第 {nextStage} 层（目标 {target} 层，当前风险 {fogDepthRisk}/{maxFogDepthRisk}）。";
        return new MechanicStepEvaluation(true, "push_delirium_fog", "in_progress", summaryEn, summaryZh);
    }

    public override void ApplyStep(MechanicRuntimeState state, RunMechanicConfig config, Random rng)
    {
        var eval = EvaluateCandidate(state, config);
        if (!eval.HasCandidate)
        {
            if (eval.SkipReasonCode == "setting_filtered")
                MarkSettingSkipped(state, eval.Action, eval.SkipReasonEn ?? eval.SummaryEn, eval.SkipReasonZh ?? eval.SummaryZh);
            return;
        }

        var targetStage = GetIntSetting(config, "targetRewardStage", 4);
        var maxFogDepthRisk = GetIntSetting(config, "maxFogDepthRisk", 7);
        var endEarly = GetBoolSetting(config, "endEarlyAtTarget", false);
        var stagePerStep = Math.Max(1, state.GetMetricInt("stagePerStep", 1));
        var riskPerStep = Math.Max(0, state.GetMetricInt("riskPerStep", 1));
        var maxStages = Math.Max(targetStage, state.GetMetricInt("maxStages", targetStage + 1));

        state.Status = MechanicOutcomeStatus.InProgress;
        var rewardStage = state.GetMetricInt("rewardStage") + stagePerStep;
        var fogDepthRisk = state.GetMetricInt("fogDepthRisk") + riskPerStep;

        state.SetMetric("rewardStage", rewardStage);
        state.SetMetric("fogDepthRisk", fogDepthRisk);
        state.ProgressCurrent = rewardStage;
        state.ProgressTarget = endEarly ? targetStage : maxStages;
        state.LastAction = eval.Action;

        if (endEarly && rewardStage >= targetStage)
        {
            state.SetMetric("endedEarly", 1);
            state.Status = MechanicOutcomeStatus.Completed;
            state.ZoneActive = false;
            state.LastAction = "end_delirium_early";
            state.LastOutcome = "completed";
            state.SummaryEn = $"Delirium ended early at target stage {rewardStage}/{targetStage} (risk={fogDepthRisk}).";
            state.SummaryZh = $"惊悸迷雾达到目标第 {rewardStage}/{targetStage} 层后立即结束锁定收益（风险={fogDepthRisk}）。";
        }
        else if (rewardStage >= maxStages)
        {
            state.Status = MechanicOutcomeStatus.Completed;
            state.ZoneActive = false;
            state.LastOutcome = "completed";
            state.SummaryEn = $"Delirium completed at stage {rewardStage} (target={targetStage}, risk={fogDepthRisk}).";
            state.SummaryZh = $"惊悸迷雾完成，达到奖励第 {rewardStage} 层（目标 {targetStage} 层，风险={fogDepthRisk}）。";
        }
        else if (fogDepthRisk > maxFogDepthRisk)
        {
            state.ZoneActive = false;
            if (rewardStage >= targetStage)
            {
                state.Status = MechanicOutcomeStatus.Completed;
                state.LastOutcome = "completed";
                state.SummaryEn = $"Delirium closed at stage {rewardStage} after hitting risk cap ({fogDepthRisk}/{maxFogDepthRisk}).";
                state.SummaryZh = $"惊悸迷雾在达成目标第 {rewardStage} 层且触及风险上限（{fogDepthRisk}/{maxFogDepthRisk}）后安全结束。";
            }
            else
            {
                state.Status = MechanicOutcomeStatus.Skipped;
                state.LastOutcome = "skipped";
                state.SummaryEn = $"Delirium aborted safely at stage {rewardStage}/{targetStage} due to fog risk ({fogDepthRisk} > {maxFogDepthRisk}).";
                state.SummaryZh = $"惊悸迷雾在第 {rewardStage}/{targetStage} 层因风险过高（{fogDepthRisk} > {maxFogDepthRisk}）提前安全中止。";
            }
        }
        else
        {
            state.LastOutcome = "in_progress";
            state.SummaryEn = $"Delirium reached stage {rewardStage}/{targetStage} (risk={fogDepthRisk}/{maxFogDepthRisk}).";
            state.SummaryZh = $"惊悸迷雾推进至第 {rewardStage}/{targetStage} 层（风险={fogDepthRisk}/{maxFogDepthRisk}）。";
        }
    }
}

public sealed class AbyssMechanicHandler : OfflineMechanicHandlerBase
{
    public AbyssMechanicHandler() : base("abyss") { }

    protected override void OnDiscover(MechanicRuntimeState state, ScenarioEvent ev, RunMechanicConfig config, Random rng)
    {
        var maxBranches = GetIntSetting(config, "maxBranches", 3);
        var enterDepths = GetBoolSetting(config, "enterAbyssalDepths", true);
        var totalBranches = ModeJson.TryGetInt(ev.Data, "totalBranches", out var tb) ? Math.Max(1, tb) : 2;
        var chaseDistance = ModeJson.TryGetInt(ev.Data, "chaseDistance", out var dist) ? Math.Max(0, dist) : 80;
        var isDepths = ModeJson.TryGetBool(ev.Data, "isDepths", out var d) && d;
        var targetBranches = Math.Min(maxBranches, totalBranches);

        state.Status = MechanicOutcomeStatus.Discovered;
        state.ZoneActive = true;
        state.DiscoveredTick = ev.Tick;
        state.ProgressCurrent = 0;
        state.ProgressTarget = targetBranches + (isDepths && enterDepths ? 1 : 0);

        state.SetMetric("branchesCompleted", 0);
        state.SetMetric("totalBranches", totalBranches);
        state.SetMetric("targetBranches", targetBranches);
        state.SetMetric("chaseDistance", chaseDistance);
        state.SetMetric("depthsEntered", 0);
        state.SetMetric("depthsCleared", 0);
        state.SetMetric("depthsSkipped", 0);
        state.SetFlag("isDepths", isDepths);

        state.SummaryEn = $"Discovered Abyss fissure (branches={totalBranches}, chaseDistance={chaseDistance}, depths={isDepths}).";
        state.SummaryZh = $"发现深渊裂缝（分支={totalBranches}，追踪距离={chaseDistance}，含深处入口={isDepths}）。";
    }

    protected override void OnProgress(MechanicRuntimeState state, ScenarioEvent ev, RunMechanicConfig config, Random rng)
    {
        if (ModeJson.TryGetInt(ev.Data, "chaseDistance", out var dist))
            state.SetMetric("chaseDistance", Math.Max(0, dist));
        if (ModeJson.TryGetBool(ev.Data, "isDepths", out var isDepths))
            state.SetFlag("isDepths", isDepths);
    }

    public override MechanicStepEvaluation EvaluateCandidate(MechanicRuntimeState state, RunMechanicConfig config)
    {
        if (!state.ZoneActive || state.Status is not (MechanicOutcomeStatus.Discovered or MechanicOutcomeStatus.InProgress))
            return InactiveEvaluation(state);

        var maxChaseDistance = GetIntSetting(config, "maxChaseDistance", 120);
        var enterDepths = GetBoolSetting(config, "enterAbyssalDepths", true);
        var chaseDistance = state.GetMetricInt("chaseDistance");

        if (chaseDistance > maxChaseDistance)
        {
            var reasonEn = $"Skipped Abyss branch: chase distance ({chaseDistance}) exceeds maxChaseDistance ({maxChaseDistance}).";
            var reasonZh = $"跳过深渊分支：追踪距离（{chaseDistance}）超过上限（{maxChaseDistance}）。";
            return new MechanicStepEvaluation(false, "skip_long_chase", "skipped", reasonEn, reasonZh, "setting_filtered", reasonEn, reasonZh);
        }

        var branchesCompleted = state.GetMetricInt("branchesCompleted");
        var targetBranches = Math.Max(1, state.GetMetricInt("targetBranches", 1));
        var isDepths = state.GetFlag("isDepths");

        if (branchesCompleted >= targetBranches && isDepths && enterDepths)
        {
            return new MechanicStepEvaluation(
                true,
                "clear_abyssal_depths",
                "completed",
                "Enter and clear Abyssal Depths.",
                "进入并清理深渊深处。");
        }

        var nextBranch = branchesCompleted + 1;
        return new MechanicStepEvaluation(
            true,
            "chase_abyss_branch",
            "in_progress",
            $"Chase Abyss fissure branch {nextBranch}/{targetBranches} (distance {chaseDistance}).",
            $"追踪深渊裂缝第 {nextBranch}/{targetBranches} 分支（距离 {chaseDistance}）。");
    }

    public override void ApplyStep(MechanicRuntimeState state, RunMechanicConfig config, Random rng)
    {
        var eval = EvaluateCandidate(state, config);
        if (!eval.HasCandidate)
        {
            if (eval.SkipReasonCode == "setting_filtered")
                MarkSettingSkipped(state, eval.Action, eval.SkipReasonEn ?? eval.SummaryEn, eval.SkipReasonZh ?? eval.SummaryZh);
            return;
        }

        var maxBranches = GetIntSetting(config, "maxBranches", 3);
        var enterDepths = GetBoolSetting(config, "enterAbyssalDepths", true);
        var totalBranches = Math.Max(1, state.GetMetricInt("totalBranches", 2));
        var targetBranches = Math.Min(maxBranches, totalBranches);
        var isDepths = state.GetFlag("isDepths");
        var branchesCompleted = state.GetMetricInt("branchesCompleted");

        state.Status = MechanicOutcomeStatus.InProgress;
        state.SetMetric("targetBranches", targetBranches);
        state.ProgressTarget = targetBranches + (isDepths && enterDepths ? 1 : 0);
        state.LastAction = eval.Action;

        if (branchesCompleted < targetBranches)
        {
            branchesCompleted++;
            state.SetMetric("branchesCompleted", branchesCompleted);
            state.ProgressCurrent = branchesCompleted;

            if (branchesCompleted >= targetBranches)
            {
                if (!isDepths)
                {
                    state.Status = MechanicOutcomeStatus.Completed;
                    state.ZoneActive = false;
                    state.LastOutcome = "completed";
                    state.SummaryEn = $"Abyss completed at Abyssal Trove ({branchesCompleted}/{targetBranches} branches).";
                    state.SummaryZh = $"深渊完成并开启深渊宝箱（完成 {branchesCompleted}/{targetBranches} 分支）。";
                }
                else if (!enterDepths)
                {
                    state.SetMetric("depthsEntered", 0);
                    state.SetMetric("depthsCleared", 0);
                    state.SetMetric("depthsSkipped", 1);
                    state.Status = MechanicOutcomeStatus.Completed;
                    state.ZoneActive = false;
                    state.LastOutcome = "completed";
                    state.SummaryEn = $"Abyss finished at Trove ({branchesCompleted}/{targetBranches} branches; Abyssal Depths skipped by config).";
                    state.SummaryZh = $"深渊在宝箱阶段完成（{branchesCompleted}/{targetBranches} 分支；按配置跳过深渊深处）。";
                }
                else
                {
                    state.LastOutcome = "in_progress";
                    state.SummaryEn = $"Cleared {branchesCompleted}/{targetBranches} Abyss branches; Abyssal Depths portal opened.";
                    state.SummaryZh = $"已完成 {branchesCompleted}/{targetBranches} 个深渊分支，深渊深处入口已开启。";
                }
            }
            else
            {
                state.LastOutcome = "in_progress";
                state.SummaryEn = $"Chased Abyss branch {branchesCompleted}/{targetBranches}.";
                state.SummaryZh = $"已追踪深渊第 {branchesCompleted}/{targetBranches} 分支。";
            }
        }
        else
        {
            state.SetMetric("depthsEntered", 1);
            state.SetMetric("depthsCleared", 1);
            state.ProgressCurrent = state.ProgressTarget;
            state.Status = MechanicOutcomeStatus.Completed;
            state.ZoneActive = false;
            state.LastOutcome = "completed";
            state.SummaryEn = $"Abyss completed including Abyssal Depths ({branchesCompleted}/{targetBranches} branches, depthsCleared=1).";
            state.SummaryZh = $"深渊及深渊深处已全部完成（{branchesCompleted}/{targetBranches} 分支，已通关深处）。";
        }
    }
}

public sealed class EssenceMechanicHandler : OfflineMechanicHandlerBase
{
    public EssenceMechanicHandler() : base("essence") { }

    protected override void OnDiscover(MechanicRuntimeState state, ScenarioEvent ev, RunMechanicConfig config, Random rng)
    {
        var useVaal = GetBoolSetting(config, "useVaalCorruption", false);
        var tier = ModeJson.TryGetInt(ev.Data, "essenceTier", out var t) ? Math.Clamp(t, 1, 8) : 3;
        var corrupted = ModeJson.TryGetBool(ev.Data, "corrupted", out var c) && c;

        state.Status = MechanicOutcomeStatus.Discovered;
        state.ZoneActive = true;
        state.DiscoveredTick = ev.Tick;
        state.ProgressCurrent = 0;
        state.ProgressTarget = useVaal && !corrupted ? 2 : 1;

        state.SetMetric("essenceTier", tier);
        state.SetMetric("corrupted", corrupted ? 1 : 0);
        state.SetMetric("released", 0);
        state.SetFlag("corrupted", corrupted);

        state.SummaryEn = $"Discovered Essence monolith (tier={tier}, corrupted={corrupted}).";
        state.SummaryZh = $"发现精髓石碑（阶数={tier}，已腐化={corrupted}）。";
    }

    public override MechanicStepEvaluation EvaluateCandidate(MechanicRuntimeState state, RunMechanicConfig config)
    {
        if (!state.ZoneActive || state.Status is not (MechanicOutcomeStatus.Discovered or MechanicOutcomeStatus.InProgress))
            return InactiveEvaluation(state);

        var minTier = GetIntSetting(config, "minEssenceTier", 2);
        var skipHighTier = GetIntSetting(config, "skipHighTierThreshold", 6);
        var useVaal = GetBoolSetting(config, "useVaalCorruption", false);

        var tier = state.GetMetricInt("essenceTier");
        var corrupted = state.GetFlag("corrupted");

        if (tier < minTier)
        {
            var reasonEn = $"Skipped Essence monolith: tier ({tier}) < minEssenceTier ({minTier}).";
            var reasonZh = $"跳过精髓石碑：阶数（{tier}）低于最低要求（{minTier}）。";
            return new MechanicStepEvaluation(false, "skip_low_tier_essence", "skipped", reasonEn, reasonZh, "setting_filtered", reasonEn, reasonZh);
        }

        if (state.Status == MechanicOutcomeStatus.Discovered && tier >= skipHighTier)
        {
            var reasonEn = $"Skipped Essence monolith: tier ({tier}) >= skipHighTierThreshold ({skipHighTier}).";
            var reasonZh = $"跳过高危精髓石碑：阶数（{tier}）达到或超过跳过阈值（{skipHighTier}）。";
            return new MechanicStepEvaluation(false, "skip_high_tier_essence", "skipped", reasonEn, reasonZh, "setting_filtered", reasonEn, reasonZh);
        }

        if (useVaal && !corrupted)
        {
            return new MechanicStepEvaluation(
                true,
                "corrupt_essence_monolith",
                "in_progress",
                $"Apply Vaal corruption to tier {tier} Essence monolith.",
                $"对 {tier} 阶精髓石碑使用瓦尔腐化。");
        }

        return new MechanicStepEvaluation(
            true,
            "release_essence_monolith",
            "completed",
            $"Release and defeat tier {tier} Essence monolith.",
            $"释放并击败 {tier} 阶精髓石碑怪物。");
    }

    public override void ApplyStep(MechanicRuntimeState state, RunMechanicConfig config, Random rng)
    {
        var eval = EvaluateCandidate(state, config);
        if (!eval.HasCandidate)
        {
            if (eval.SkipReasonCode == "setting_filtered")
                MarkSettingSkipped(state, eval.Action, eval.SkipReasonEn ?? eval.SummaryEn, eval.SkipReasonZh ?? eval.SummaryZh);
            return;
        }

        var useVaal = GetBoolSetting(config, "useVaalCorruption", false);
        var tier = state.GetMetricInt("essenceTier");
        var corrupted = state.GetFlag("corrupted");

        state.Status = MechanicOutcomeStatus.InProgress;
        state.LastAction = eval.Action;

        if (useVaal && !corrupted)
        {
            var boostedTier = Math.Min(8, tier + 1);
            state.SetFlag("corrupted", true);
            state.SetMetric("corrupted", 1);
            state.SetMetric("essenceTier", boostedTier);
            state.ProgressTarget = 2;
            state.ProgressCurrent = 1;
            state.LastOutcome = "in_progress";
            state.SummaryEn = $"Corrupted Essence monolith with Vaal Orb (tier {tier} -> {boostedTier}).";
            state.SummaryZh = $"已对精髓石碑使用瓦尔腐化（阶数 {tier} -> {boostedTier}）。";
        }
        else
        {
            state.SetMetric("released", 1);
            state.ProgressCurrent = Math.Max(1, state.ProgressTarget);
            state.Status = MechanicOutcomeStatus.Completed;
            state.ZoneActive = false;
            state.LastOutcome = "completed";
            var corrFlag = state.GetMetricInt("corrupted");
            state.SummaryEn = $"Essence monolith released and cleared (tier={tier}, corrupted={corrFlag}).";
            state.SummaryZh = $"精髓石碑已释放并清理完成（阶数={tier}，腐化={corrFlag}）。";
        }
    }
}

public sealed class StrongboxMechanicHandler : OfflineMechanicHandlerBase
{
    public StrongboxMechanicHandler() : base("strongbox") { }

    public static int ParseRarity(string? rarity) => (rarity?.Trim().ToLowerInvariant()) switch
    {
        "normal" => 1,
        "magic" => 2,
        "rare" => 3,
        "unique" => 4,
        _ => 2
    };

    public static string RarityName(int rarity) => rarity switch
    {
        <= 1 => "Normal",
        2 => "Magic",
        3 => "Rare",
        _ => "Unique"
    };

    protected override void OnDiscover(MechanicRuntimeState state, ScenarioEvent ev, RunMechanicConfig config, Random rng)
    {
        var rarity = 3;
        if (ModeJson.TryGetString(ev.Data, "rarity", out var rarityStr))
            rarity = ParseRarity(rarityStr);
        else if (ModeJson.TryGetInt(ev.Data, "rarity", out var rarityInt))
            rarity = Math.Clamp(rarityInt, 1, 4);

        var isCorrupted = ModeJson.TryGetBool(ev.Data, "isCorrupted", out var corr) && corr;
        var minRarity = ParseRarity(GetStringSetting(config, "minRarity", "Magic"));
        var rollCurrency = GetBoolSetting(config, "rollCurrency", false);
        var needsRoll = rarity < minRarity && rollCurrency && !isCorrupted;

        state.Status = MechanicOutcomeStatus.Discovered;
        state.ZoneActive = true;
        state.DiscoveredTick = ev.Tick;
        state.ProgressCurrent = 0;
        state.ProgressTarget = needsRoll ? 2 : 1;

        state.SetMetric("rarity", rarity);
        state.SetMetric("isCorrupted", isCorrupted ? 1 : 0);
        state.SetMetric("rolledCurrency", 0);
        state.SetMetric("ambushCleared", 0);
        state.SetFlag("isCorrupted", isCorrupted);

        state.SummaryEn = $"Discovered {RarityName(rarity)} Strongbox (corrupted={isCorrupted}).";
        state.SummaryZh = $"发现{RarityName(rarity)}保险箱（已腐化={isCorrupted}）。";
    }

    public override MechanicStepEvaluation EvaluateCandidate(MechanicRuntimeState state, RunMechanicConfig config)
    {
        if (!state.ZoneActive || state.Status is not (MechanicOutcomeStatus.Discovered or MechanicOutcomeStatus.InProgress))
            return InactiveEvaluation(state);

        var minRarityStr = GetStringSetting(config, "minRarity", "Magic");
        var minRarity = ParseRarity(minRarityStr);
        var rollCurrency = GetBoolSetting(config, "rollCurrency", false);
        var skipCorrupted = GetBoolSetting(config, "skipCorrupted", false);

        var rarity = state.GetMetricInt("rarity", 1);
        var isCorrupted = state.GetFlag("isCorrupted");

        if (isCorrupted && skipCorrupted)
        {
            var reasonEn = "Skipped corrupted Strongbox (skipCorrupted=true).";
            var reasonZh = "已开启跳过腐化保险箱配置，跳过该腐化保险箱。";
            return new MechanicStepEvaluation(false, "skip_corrupted_strongbox", "skipped", reasonEn, reasonZh, "setting_filtered", reasonEn, reasonZh);
        }

        if (rarity < minRarity)
        {
            if (rollCurrency && !isCorrupted && rarity < 3)
            {
                return new MechanicStepEvaluation(
                    true,
                    "roll_strongbox_currency",
                    "in_progress",
                    $"Upgrade {RarityName(rarity)} Strongbox to Rare with currency before opening.",
                    $"开启前使用通货将 {RarityName(rarity)} 保险箱升级为 Rare。");
            }

            var reasonEn = $"Skipped Strongbox: rarity {RarityName(rarity)} < minRarity {RarityName(minRarity)} (corrupted={isCorrupted}, rollCurrency={rollCurrency}).";
            var reasonZh = $"跳过保险箱：稀有度 {RarityName(rarity)} 低于最低要求 {RarityName(minRarity)}（腐化={isCorrupted}，洗词缀={rollCurrency}）。";
            return new MechanicStepEvaluation(false, "skip_low_rarity_strongbox", "skipped", reasonEn, reasonZh, "setting_filtered", reasonEn, reasonZh);
        }

        return new MechanicStepEvaluation(
            true,
            "open_strongbox_ambush",
            "completed",
            $"Open {RarityName(rarity)} Strongbox and clear ambush pack.",
            $"开启 {RarityName(rarity)} 保险箱并清理伏击怪物。");
    }

    public override void ApplyStep(MechanicRuntimeState state, RunMechanicConfig config, Random rng)
    {
        var eval = EvaluateCandidate(state, config);
        if (!eval.HasCandidate)
        {
            if (eval.SkipReasonCode == "setting_filtered")
                MarkSettingSkipped(state, eval.Action, eval.SkipReasonEn ?? eval.SummaryEn, eval.SkipReasonZh ?? eval.SummaryZh);
            return;
        }

        var minRarity = ParseRarity(GetStringSetting(config, "minRarity", "Magic"));
        var rollCurrency = GetBoolSetting(config, "rollCurrency", false);
        var rarity = state.GetMetricInt("rarity", 1);
        var isCorrupted = state.GetFlag("isCorrupted");

        state.Status = MechanicOutcomeStatus.InProgress;
        state.LastAction = eval.Action;

        if (rarity < minRarity && rollCurrency && !isCorrupted && rarity < 3)
        {
            state.SetMetric("rarity", 3);
            state.SetMetric("rolledCurrency", 1);
            state.ProgressTarget = 2;
            state.ProgressCurrent = 1;
            state.LastOutcome = "in_progress";
            state.SummaryEn = $"Rolled Strongbox currency ({RarityName(rarity)} -> Rare).";
            state.SummaryZh = $"已对保险箱使用通货升级（{RarityName(rarity)} -> Rare）。";
        }
        else
        {
            state.SetMetric("ambushCleared", 1);
            state.ProgressCurrent = Math.Max(1, state.ProgressTarget);
            state.Status = MechanicOutcomeStatus.Completed;
            state.ZoneActive = false;
            state.LastOutcome = "completed";
            var rolled = state.GetMetricInt("rolledCurrency");
            state.SummaryEn = $"Strongbox opened and ambush cleared (rarity={RarityName(rarity)}, rolledCurrency={rolled}).";
            state.SummaryZh = $"保险箱已开启并清理伏击（稀有度={RarityName(rarity)}，通货升级={rolled}）。";
        }
    }
}

public sealed class VaalMechanicHandler : OfflineMechanicHandlerBase
{
    public VaalMechanicHandler() : base("vaal") { }

    protected override void OnDiscover(MechanicRuntimeState state, ScenarioEvent ev, RunMechanicConfig config, Random rng)
    {
        var targetVessels = GetIntSetting(config, "targetVesselCount", 2);
        var hasCurseHazard = ModeJson.TryGetBool(ev.Data, "hasCurseHazard", out var ch) && ch;

        state.Status = MechanicOutcomeStatus.Discovered;
        state.ZoneActive = true;
        state.DiscoveredTick = ev.Tick;
        state.ProgressCurrent = 0;
        state.ProgressTarget = targetVessels;

        state.SetMetric("sideAreaEntered", 0);
        state.SetMetric("vesselsCleared", 0);
        state.SetMetric("targetVesselCount", targetVessels);
        state.SetMetric("hasCurseHazard", hasCurseHazard ? 1 : 0);
        state.SetFlag("hasCurseHazard", hasCurseHazard);

        state.SummaryEn = $"Discovered Vaal side area (targetVessels={targetVessels}, curseHazard={hasCurseHazard}).";
        state.SummaryZh = $"发现瓦尔侧区（目标容器数={targetVessels}，诅咒危险={hasCurseHazard}）。";
    }

    protected override void OnProgress(MechanicRuntimeState state, ScenarioEvent ev, RunMechanicConfig config, Random rng)
    {
        if (ModeJson.TryGetBool(ev.Data, "hasCurseHazard", out var ch))
        {
            state.SetFlag("hasCurseHazard", ch);
            state.SetMetric("hasCurseHazard", ch ? 1 : 0);
        }
    }

    public override MechanicStepEvaluation EvaluateCandidate(MechanicRuntimeState state, RunMechanicConfig config)
    {
        if (!state.ZoneActive || state.Status is not (MechanicOutcomeStatus.Discovered or MechanicOutcomeStatus.InProgress))
            return InactiveEvaluation(state);

        var enterSideArea = GetBoolSetting(config, "enterSideArea", true);
        var abortOnCurseHazard = GetBoolSetting(config, "abortOnCurseHazard", true);
        var hasCurseHazard = state.GetFlag("hasCurseHazard");

        if (!enterSideArea)
        {
            var reasonEn = "Skipped Vaal side area (enterSideArea=false).";
            var reasonZh = "未开启进入瓦尔侧区配置，已跳过瓦尔侧区。";
            return new MechanicStepEvaluation(false, "skip_vaal_side_area", "skipped", reasonEn, reasonZh, "setting_filtered", reasonEn, reasonZh);
        }

        if (hasCurseHazard && abortOnCurseHazard)
        {
            var reasonEn = "Aborted Vaal side area due to lethal curse hazard (abortOnCurseHazard=true).";
            var reasonZh = "检测到致命瓦尔诅咒危害且已开启自动中止，已撤出瓦尔侧区。";
            return new MechanicStepEvaluation(false, "abort_vaal_curse", "skipped", reasonEn, reasonZh, "setting_filtered", reasonEn, reasonZh);
        }

        var nextVessel = state.GetMetricInt("vesselsCleared") + 1;
        var target = GetIntSetting(config, "targetVesselCount", 2);
        var action = state.GetMetricInt("sideAreaEntered") == 0 ? "enter_vaal_and_clear_vessel" : "clear_vaal_vessel";
        var summaryEn = $"Clear Vaal vessel {nextVessel}/{target}.";
        var summaryZh = $"清理第 {nextVessel}/{target} 个瓦尔容器。";
        return new MechanicStepEvaluation(true, action, nextVessel >= target ? "completed" : "in_progress", summaryEn, summaryZh);
    }

    public override void ApplyStep(MechanicRuntimeState state, RunMechanicConfig config, Random rng)
    {
        var eval = EvaluateCandidate(state, config);
        if (!eval.HasCandidate)
        {
            if (eval.SkipReasonCode == "setting_filtered")
                MarkSettingSkipped(state, eval.Action, eval.SkipReasonEn ?? eval.SummaryEn, eval.SkipReasonZh ?? eval.SummaryZh);
            return;
        }

        var target = GetIntSetting(config, "targetVesselCount", 2);
        state.Status = MechanicOutcomeStatus.InProgress;
        state.SetMetric("sideAreaEntered", 1);

        var cleared = state.GetMetricInt("vesselsCleared") + 1;
        state.SetMetric("vesselsCleared", cleared);
        state.SetMetric("targetVesselCount", target);
        state.ProgressCurrent = cleared;
        state.ProgressTarget = target;
        state.LastAction = eval.Action;

        if (cleared >= target)
        {
            state.Status = MechanicOutcomeStatus.Completed;
            state.ZoneActive = false;
            state.LastOutcome = "completed";
            state.SummaryEn = $"Vaal side area completed ({cleared}/{target} vessels cleared).";
            state.SummaryZh = $"瓦尔侧区清理完成（已清理容器 {cleared}/{target}）。";
        }
        else
        {
            state.LastOutcome = "in_progress";
            state.SummaryEn = $"Cleared Vaal vessel {cleared}/{target}.";
            state.SummaryZh = $"已清理第 {cleared}/{target} 个瓦尔容器。";
        }
    }
}

public static class MechanicHandlerRegistry
{
    private static readonly IReadOnlyList<IOfflineMechanicHandler> _handlers =
    [
        new ExpeditionMechanicHandler(),
        new BreachMechanicHandler(),
        new RitualMechanicHandler(),
        new DeliriumMechanicHandler(),
        new AbyssMechanicHandler(),
        new EssenceMechanicHandler(),
        new StrongboxMechanicHandler(),
        new VaalMechanicHandler()
    ];

    private static readonly IReadOnlyDictionary<string, IOfflineMechanicHandler> _handlerMap =
        _handlers.ToDictionary(h => h.MechanicId, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<IOfflineMechanicHandler> All => _handlers;

    public static IOfflineMechanicHandler? Get(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;

        return _handlerMap.TryGetValue(id.Trim(), out var handler) ? handler : null;
    }
}
