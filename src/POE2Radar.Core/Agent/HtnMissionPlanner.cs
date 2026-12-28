namespace POE2Radar.Core.Agent;

public sealed record MissionStepSpec(
    string ZonePattern,
    string Action,
    string TargetPattern = "",
    string LandmarkPattern = "",
    string RequireCsv = "",
    string SkipIfCsv = "",
    string Milestone = "",
    bool Optional = false,
    bool InteractAll = false,
    string DialogOption = "",
    bool OneWay = false,
    bool? ReturnToField = null,
    int? Radius = null);

public sealed record HtnWorldState(
    string AreaCode,
    bool InTown,
    float BagFillRatio,
    IReadOnlySet<string> CompletedMilestones,
    bool HasBlockingModal,
    bool HasVisibleBoss,
    bool AllowTownFullBag = true);

public sealed record HtnPrimitiveTask(
    string TaskId,
    string Operator,
    string TargetPattern,
    string LandmarkPattern,
    string Milestone,
    bool IsTownMaintenance = false,
    string DialogOption = "",
    bool InteractAll = false,
    bool Optional = false);

public sealed record HtnPlan(
    IReadOnlyList<HtnPrimitiveTask> Tasks,
    string PlanReason)
{
    public HtnPrimitiveTask? CurrentTask => Tasks.Count > 0 ? Tasks[0] : null;
}

public sealed class HtnMissionPlanner
{
    public float BagFullThreshold { get; set; } = 0.85f;

    public HtnPlan BuildPlan(HtnWorldState state, IReadOnlyList<MissionStepSpec> missionSteps)
    {
        var tasks = new List<HtnPrimitiveTask>(8);

        if (state.AllowTownFullBag && state.InTown && state.BagFillRatio >= BagFullThreshold)
        {
            tasks.Add(new HtnPrimitiveTask(
                "town_maint:sell_in_town",
                "SellInTown",
                "Renly|Una|Finn",
                "",
                "",
                IsTownMaintenance: true));
            return new HtnPlan(tasks, "town_bag_full_sell");
        }

        if (state.AllowTownFullBag && !state.InTown && !state.HasVisibleBoss && state.BagFillRatio >= BagFullThreshold)
        {
            tasks.Add(new HtnPrimitiveTask(
                "town_maint:open_portal",
                "OpenTownPortal",
                "",
                "",
                "",
                IsTownMaintenance: true));
            tasks.Add(new HtnPrimitiveTask(
                "town_maint:sell_in_town",
                "SellInTown",
                "Renly|Una|Finn",
                "",
                "",
                IsTownMaintenance: true));
            return new HtnPlan(tasks, "bag_full_maintenance_compound");
        }

        var simulatedMilestones = new HashSet<string>(state.CompletedMilestones, StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < missionSteps.Count; i++)
        {
            var step = missionSteps[i];
            if (!ZoneMatches(state.AreaCode, step.ZonePattern))
                continue;
            if (!string.IsNullOrWhiteSpace(step.Milestone) && simulatedMilestones.Contains(step.Milestone))
                continue;
            if (!string.IsNullOrWhiteSpace(step.SkipIfCsv) && AnyMilestoneDone(simulatedMilestones, step.SkipIfCsv))
                continue;
            if (!string.IsNullOrWhiteSpace(step.RequireCsv) && !AllMilestonesDone(simulatedMilestones, step.RequireCsv))
                continue;

            var taskId = !string.IsNullOrWhiteSpace(step.Milestone)
                ? $"{step.Action}:{step.Milestone}"
                : $"{step.Action}:{step.ZonePattern}:{i}";

            tasks.Add(new HtnPrimitiveTask(
                taskId,
                step.Action,
                step.TargetPattern,
                step.LandmarkPattern,
                step.Milestone,
                DialogOption: step.DialogOption,
                InteractAll: step.InteractAll,
                Optional: step.Optional));

            if (!string.IsNullOrWhiteSpace(step.Milestone))
                simulatedMilestones.Add(step.Milestone);

            if (string.Equals(step.Action, "EnterZone", StringComparison.OrdinalIgnoreCase))
                break;
        }

        var reason = tasks.Count > 0 ? $"decomposed:{tasks.Count}_tasks" : "zone_complete_or_idle";
        return new HtnPlan(tasks, reason);
    }

    public static bool ZoneMatches(string areaCode, string zonePattern)
    {
        if (string.IsNullOrWhiteSpace(zonePattern) || zonePattern == "*")
            return true;
        if (string.IsNullOrWhiteSpace(areaCode))
            return false;
        var tokens = zonePattern.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < tokens.Length; i++)
        {
            if (string.Equals(areaCode, tokens[i], StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static bool PatternMatches(string text, string pipePattern)
    {
        if (string.IsNullOrWhiteSpace(pipePattern))
            return true;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var tokens = pipePattern.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < tokens.Length; i++)
        {
            if (text.Contains(tokens[i], StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static bool AnyMilestoneDone(HashSet<string> done, string csv)
    {
        var parts = csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            if (done.Contains(parts[i]))
                return true;
        }
        return false;
    }

    private static bool AllMilestonesDone(HashSet<string> done, string csv)
    {
        var parts = csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            if (!done.Contains(parts[i]))
                return false;
        }
        return true;
    }
}
