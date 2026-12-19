using System.Text.RegularExpressions;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Scripting;

namespace POE2Radar.Overlay.Modules;

public sealed record ProfileGoal(
    string Id,
    string Type,
    string Pattern,
    bool ExpectZoneChange = false,
    bool Once = true,
    string? DialogOption = null,
    string? RequiresQuest = null);

public sealed record ZoneProfile(
    string AreaCodePrefix,
    string Label,
    IReadOnlyList<ProfileGoal> Goals);

public sealed record CampaignProfile(
    string Name,
    IReadOnlyList<ZoneProfile> Zones,
    CombatConfig Combat)
{
    public static CampaignProfile CreateDefaultClearfell() => new(
        Name: "Act1-Clearfell",
        Zones:
        [
            new ZoneProfile(
                AreaCodePrefix: "G1_town",
                Label: "Clearfell Encampment",
                Goals:
                [
                    new ProfileGoal(
                        Id: "talk_una",
                        Type: "talkNpc",
                        Pattern: "Una",
                        ExpectZoneChange: false,
                        Once: true,
                        DialogOption: "Secrets in the Dark|黑暗中的秘密"),
                    new ProfileGoal(
                        Id: "exit_clearfell",
                        Type: "portal",
                        Pattern: "AreaTransition",
                        ExpectZoneChange: true,
                        Once: false),
                ]),
            new ZoneProfile(
                AreaCodePrefix: "G1_2",
                Label: "Clearfell",
                Goals:
                [
                    new ProfileGoal(
                        Id: "kill_clearfell_boss",
                        Type: "killBoss",
                        Pattern: "Boss",
                        ExpectZoneChange: false,
                        Once: true),
                    new ProfileGoal(
                        Id: "visit_mud_burrow",
                        Type: "landmark",
                        Pattern: "Mud Burrow|泥沼陋居",
                        ExpectZoneChange: false,
                        Once: true),
                    new ProfileGoal(
                        Id: "enter_next_zone",
                        Type: "portal",
                        Pattern: "AreaTransition",
                        ExpectZoneChange: true,
                        Once: false),
                ]),
        ],
        Combat: new CombatConfig(["Q", "RMB"]));
}

public sealed record ModeActionResult(
    bool Handled,
    string Band,
    string Summary,
    bool Completed = false);

public interface IBotMode
{
    string Name { get; }
    void OnZoneChanged(AreaIdentity newArea);
    ModeActionResult EvaluateTick(
        ScriptGameSnapshot snap,
        WorldModel world,
        InputArbiter arbiter,
        NavigatorService navigator,
        ScriptStorage storage,
        CancellationToken ct);
}

public sealed class CampaignProfileMode : IBotMode
{
    private const ushort EscapeVk = 0x1B;
    private const float InteractRange = 18f;
    private const float LandmarkArriveRange = 18f;

    private readonly CampaignProfile _profile;
    private readonly HashSet<uint> _seenBossIds = new();

    public string Name => _profile.Name;
    public CampaignProfile Profile => _profile;

    public CampaignProfileMode(CampaignProfile? profile = null)
    {
        _profile = profile ?? CampaignProfile.CreateDefaultClearfell();
    }

    public void OnZoneChanged(AreaIdentity newArea)
    {
        _seenBossIds.Clear();
    }

    public bool ExpectsDialog(ScriptGameSnapshot snap, ScriptStorage storage)
    {
        var zone = MatchZone(snap.AreaCode);
        if (zone is null)
            return false;

        for (var i = 0; i < zone.Goals.Count; i++)
        {
            var goal = zone.Goals[i];
            if (!string.Equals(goal.Type, "talkNpc", StringComparison.OrdinalIgnoreCase))
                continue;
            if (goal.Once && IsGoalDone(storage, snap.AreaHash, goal.Id))
                continue;
            if (!QuestRequirementMet(snap, goal.RequiresQuest))
                continue;
            return true;
        }

        return false;
    }

    public ModeActionResult EvaluateTick(
        ScriptGameSnapshot snap,
        WorldModel world,
        InputArbiter arbiter,
        NavigatorService navigator,
        ScriptStorage storage,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(snap);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(arbiter);
        ArgumentNullException.ThrowIfNull(navigator);
        ArgumentNullException.ThrowIfNull(storage);
        ct.ThrowIfCancellationRequested();

        var zone = MatchZone(snap.AreaCode);
        if (zone is null)
            return EvaluateGenericZone(snap, world, arbiter, navigator, ct);

        var allOnceDone = true;
        for (var i = 0; i < zone.Goals.Count; i++)
        {
            var goal = zone.Goals[i];
            if (goal.Once && IsGoalDone(storage, snap.AreaHash, goal.Id))
                continue;
            if (!QuestRequirementMet(snap, goal.RequiresQuest))
                continue;

            if (goal.Once)
                allOnceDone = false;

            var result = EvaluateGoal(goal, snap, world, arbiter, navigator, storage, ct);
            if (result is { } handled)
                return handled;
        }

        var exp = navigator.ExploreFrontier(snap, world, arbiter, ct: ct);
        if (exp.Status is NavStepStatus.Moving or NavStepStatus.StuckRecovering)
            return new ModeActionResult(true, "Navigation", $"explore:{exp.Status} ({exp.NextX},{exp.NextY})");

        return new ModeActionResult(false, "Idle", $"explore:{exp.Status} {exp.Note}", Completed: allOnceDone);
    }

    private ModeActionResult? EvaluateGoal(
        ProfileGoal goal,
        ScriptGameSnapshot snap,
        WorldModel world,
        InputArbiter arbiter,
        NavigatorService navigator,
        ScriptStorage storage,
        CancellationToken ct)
    {
        return goal.Type.ToLowerInvariant() switch
        {
            "talknpc" => EvaluateTalkNpc(goal, snap, world, arbiter, navigator, storage, ct),
            "killboss" => EvaluateKillBoss(goal, snap, world, arbiter, navigator, storage, ct),
            "landmark" => EvaluateLandmark(goal, snap, world, arbiter, navigator, storage, ct),
            "interact" => EvaluateEntityInteract(goal, isPortal: false, snap, world, arbiter, navigator, storage, ct),
            "portal" => EvaluateEntityInteract(goal, isPortal: true, snap, world, arbiter, navigator, storage, ct),
            _ => null,
        };
    }

    private ModeActionResult? EvaluateTalkNpc(
        ProfileGoal goal,
        ScriptGameSnapshot snap,
        WorldModel world,
        InputArbiter arbiter,
        NavigatorService navigator,
        ScriptStorage storage,
        CancellationToken ct)
    {
        if (snap.NpcDialog is { IsOpen: true } dlg)
        {
            var clickedOption = false;
            var optionNote = "no_option";

            if (!string.IsNullOrWhiteSpace(goal.DialogOption) && dlg.Options.Count > 0)
            {
                var opt = FindDialogOption(dlg, goal.DialogOption);
                if (opt is { } matched)
                {
                    var (sx, sy) = ComputeDialogOptionScreenCenter(snap, dlg, matched);
                    arbiter.MouseClickWithPriority(sx, sy, MouseButton.Left, 45, InputPriority.Dialog, ct);
                    clickedOption = true;
                    optionNote = $"clicked:{matched.Text}";
                }
            }

            if (goal.Once && (clickedOption || string.IsNullOrWhiteSpace(goal.DialogOption)))
                MarkGoalDone(storage, snap.AreaHash, goal.Id);

            arbiter.TapWithPriority(EscapeVk, 35, InputPriority.Dialog, ct);
            return new ModeActionResult(true, "Objective", $"talkNpc:{goal.Pattern} {optionNote} closed_dialog");
        }

        var npc = FindNearestMatchingEntity(snap, world, goal.Pattern, preferCategory: Poe2Live.EntityCategory.Npc);
        if (npc is not { } target)
            return null;

        var dist = (target.Grid - snap.PlayerGrid).Length();
        if (dist > InteractRange)
        {
            var nav = navigator.StepToward(
                snap,
                world,
                arbiter,
                target.Grid.X,
                target.Grid.Y,
                arriveDist: InteractRange - 2f,
                targetEntityId: target.Id,
                label: $"NPC {goal.Pattern}",
                ct: ct);
            return new ModeActionResult(true, "Navigation", $"approach_npc:{goal.Pattern} dist={dist:F1} nav={nav.Status}");
        }

        var (ex, ey, onScreen) = DefaultArpgCombatRoutine.ProjectEntity(snap, target);
        if (!onScreen)
        {
            var nav = navigator.StepToward(
                snap, world, arbiter, target.Grid.X, target.Grid.Y, arriveDist: 8f, targetEntityId: target.Id, ct: ct);
            return new ModeActionResult(true, "Navigation", $"reposition_npc:{goal.Pattern} nav={nav.Status}");
        }

        arbiter.MouseClickWithPriority(ex, ey, MouseButton.Left, 45, InputPriority.Objective, ct);
        return new ModeActionResult(true, "Objective", $"interact_npc:{goal.Pattern} ({ex},{ey})");
    }

    private ModeActionResult? EvaluateKillBoss(
        ProfileGoal goal,
        ScriptGameSnapshot snap,
        WorldModel world,
        InputArbiter arbiter,
        NavigatorService navigator,
        ScriptStorage storage,
        CancellationToken ct)
    {
        var anyBossPattern = string.IsNullOrWhiteSpace(goal.Pattern)
            || goal.Pattern.Equals("Boss", StringComparison.OrdinalIgnoreCase);

        Poe2Live.EntityDot? aliveBoss = null;
        var aliveBossDistSq = float.MaxValue;
        var foundDeadBoss = false;

        var bosses = world.FindBosses(maxDist: 500f, includeDormant: true);
        for (var i = 0; i < bosses.Count; i++)
        {
            var b = bosses[i];
            if (world.IsBlacklisted(b.Id)) continue;
            if (!anyBossPattern && !MatchesEntity(b, goal.Pattern)) continue;

            var dSq = System.Numerics.Vector2.DistanceSquared(b.Grid, snap.PlayerGrid);
            if (dSq < aliveBossDistSq)
            {
                aliveBossDistSq = dSq;
                aliveBoss = b;
            }
        }

        for (var i = 0; i < snap.Entities.Count; i++)
        {
            var e = snap.Entities[i];
            if (e.Category != Poe2Live.EntityCategory.Monster || e.IsFriendly) continue;
            var isBossLike = e.IsBoss || e.Rarity == Poe2Live.Rarity.Unique;
            if (!isBossLike) continue;
            if (!anyBossPattern && !MatchesEntity(e, goal.Pattern)) continue;

            if (!e.IsAlive)
            {
                foundDeadBoss = true;
                continue;
            }

            if (world.IsBlacklisted(e.Id)) continue;
            var dSq = System.Numerics.Vector2.DistanceSquared(e.Grid, snap.PlayerGrid);
            if (dSq < aliveBossDistSq)
            {
                aliveBossDistSq = dSq;
                aliveBoss = e;
            }
        }

        if (aliveBoss is { } boss)
        {
            _seenBossIds.Add(boss.Id);
            var dist = MathF.Sqrt(aliveBossDistSq);

            if (!boss.IsTargetable || dist > 22f)
            {
                var nav = navigator.StepToward(
                    snap,
                    world,
                    arbiter,
                    boss.Grid.X,
                    boss.Grid.Y,
                    arriveDist: 16f,
                    targetEntityId: boss.Id,
                    label: $"Boss {DefaultArpgCombatRoutine.ExtractShortName(boss.Metadata)}",
                    ct: ct);
                return new ModeActionResult(
                    true,
                    "Objective",
                    $"approach_boss:{DefaultArpgCombatRoutine.ExtractShortName(boss.Metadata)} dormant={!boss.IsTargetable} dist={dist:F1} nav={nav.Status}");
            }

            return new ModeActionResult(
                true,
                "Objective",
                $"engage_boss:{DefaultArpgCombatRoutine.ExtractShortName(boss.Metadata)} dist={dist:F1}");
        }

        if (!foundDeadBoss && _seenBossIds.Count > 0)
        {
            foreach (var bossId in _seenBossIds)
            {
                var track = world.GetTrack(bossId);
                if (track is { WasAlive: false })
                {
                    foundDeadBoss = true;
                    break;
                }
            }
        }

        if (foundDeadBoss)
        {
            if (goal.Once)
                MarkGoalDone(storage, snap.AreaHash, goal.Id);
            return new ModeActionResult(true, "Objective", $"boss_killed:{goal.Pattern}");
        }

        return null;
    }

    private ModeActionResult? EvaluateLandmark(
        ProfileGoal goal,
        ScriptGameSnapshot snap,
        WorldModel world,
        InputArbiter arbiter,
        NavigatorService navigator,
        ScriptStorage storage,
        CancellationToken ct)
    {
        if (snap.Landmarks.Count == 0)
            return null;

        Poe2Live.Landmark? nearest = null;
        var bestDistSq = float.MaxValue;
        for (var i = 0; i < snap.Landmarks.Count; i++)
        {
            var lm = snap.Landmarks[i];
            if (!MatchesPattern(lm.Name, goal.Pattern) && !MatchesPattern(lm.Path, goal.Pattern))
                continue;
            var dSq = System.Numerics.Vector2.DistanceSquared(lm.Center, snap.PlayerGrid);
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                nearest = lm;
            }
        }

        if (nearest is not { } target)
            return null;

        var nav = navigator.StepToward(
            snap,
            world,
            arbiter,
            target.Center.X,
            target.Center.Y,
            arriveDist: LandmarkArriveRange,
            label: $"Landmark {target.Name}",
            ct: ct);

        if (nav.Status == NavStepStatus.Arrived)
        {
            if (goal.Once)
                MarkGoalDone(storage, snap.AreaHash, goal.Id);
            return new ModeActionResult(true, "Objective", $"arrived_landmark:{target.Name}");
        }

        if (nav.Status == NavStepStatus.Unreachable)
            return null;

        return new ModeActionResult(true, "Navigation", $"landmark:{target.Name} status={nav.Status} dist={nav.Distance:F1}");
    }

    private ModeActionResult? EvaluateEntityInteract(
        ProfileGoal goal,
        bool isPortal,
        ScriptGameSnapshot snap,
        WorldModel world,
        InputArbiter arbiter,
        NavigatorService navigator,
        ScriptStorage storage,
        CancellationToken ct)
    {
        var entity = isPortal
            ? FindNearestPortal(snap, world, goal.Pattern)
            : FindNearestMatchingEntity(snap, world, goal.Pattern, preferCategory: null);

        if (entity is not { } target)
            return null;

        var dist = (target.Grid - snap.PlayerGrid).Length();
        if (dist > InteractRange)
        {
            var nav = navigator.StepToward(
                snap,
                world,
                arbiter,
                target.Grid.X,
                target.Grid.Y,
                arriveDist: InteractRange - 2f,
                targetEntityId: target.Id,
                label: $"{goal.Type} {goal.Pattern}",
                ct: ct);

            if (nav.Status == NavStepStatus.Unreachable)
                return null;

            return new ModeActionResult(true, "Navigation", $"approach_{goal.Type}:{goal.Pattern} dist={dist:F1} nav={nav.Status}");
        }

        var (ex, ey, onScreen) = DefaultArpgCombatRoutine.ProjectEntity(snap, target);
        if (!onScreen)
        {
            var nav = navigator.StepToward(
                snap, world, arbiter, target.Grid.X, target.Grid.Y, arriveDist: 8f, targetEntityId: target.Id, ct: ct);
            return new ModeActionResult(true, "Navigation", $"reposition_{goal.Type}:{goal.Pattern} nav={nav.Status}");
        }

        arbiter.MouseClickWithPriority(ex, ey, MouseButton.Left, 50, InputPriority.Objective, ct);
        if (goal.Once && !goal.ExpectZoneChange)
            MarkGoalDone(storage, snap.AreaHash, goal.Id);

        return new ModeActionResult(true, "Objective", $"click_{goal.Type}:{DefaultArpgCombatRoutine.ExtractShortName(target.Metadata)} ({ex},{ey})");
    }

    private ModeActionResult EvaluateGenericZone(
        ScriptGameSnapshot snap,
        WorldModel world,
        InputArbiter arbiter,
        NavigatorService navigator,
        CancellationToken ct)
    {
        var portal = FindNearestPortal(snap, world, "");
        if (portal is { } target)
        {
            var dist = (target.Grid - snap.PlayerGrid).Length();
            if (dist > InteractRange)
            {
                var nav = navigator.StepToward(
                    snap,
                    world,
                    arbiter,
                    target.Grid.X,
                    target.Grid.Y,
                    arriveDist: InteractRange - 2f,
                    targetEntityId: target.Id,
                    label: "Generic Portal",
                    ct: ct);
                if (nav.Status is NavStepStatus.Moving or NavStepStatus.StuckRecovering)
                    return new ModeActionResult(true, "Navigation", $"generic_portal dist={dist:F1} nav={nav.Status}");
            }
            else
            {
                var (ex, ey, onScreen) = DefaultArpgCombatRoutine.ProjectEntity(snap, target);
                if (onScreen)
                {
                    arbiter.MouseClickWithPriority(ex, ey, MouseButton.Left, 50, InputPriority.Objective, ct);
                    return new ModeActionResult(true, "Objective", $"generic_click_portal ({ex},{ey})");
                }
            }
        }

        var exp = navigator.ExploreFrontier(snap, world, arbiter, ct: ct);
        if (exp.Status is NavStepStatus.Moving or NavStepStatus.StuckRecovering)
            return new ModeActionResult(true, "Navigation", $"generic_explore:{exp.Status} ({exp.NextX},{exp.NextY})");

        return new ModeActionResult(false, "Idle", $"generic_explore:{exp.Status} {exp.Note}");
    }

    private ZoneProfile? MatchZone(string? areaCode)
    {
        if (string.IsNullOrEmpty(areaCode))
            return null;

        for (var i = 0; i < _profile.Zones.Count; i++)
        {
            var z = _profile.Zones[i];
            if (string.Equals(areaCode, z.AreaCodePrefix, StringComparison.OrdinalIgnoreCase))
                return z;
        }

        ZoneProfile? bestPrefix = null;
        for (var i = 0; i < _profile.Zones.Count; i++)
        {
            var z = _profile.Zones[i];
            if (string.IsNullOrEmpty(z.AreaCodePrefix)) continue;
            if (!areaCode.StartsWith(z.AreaCodePrefix, StringComparison.OrdinalIgnoreCase)) continue;
            if (bestPrefix is null || z.AreaCodePrefix.Length > bestPrefix.AreaCodePrefix.Length)
                bestPrefix = z;
        }

        return bestPrefix;
    }

    private static Poe2Live.EntityDot? FindNearestPortal(ScriptGameSnapshot snap, WorldModel world, string pattern)
    {
        var genericTransition = string.IsNullOrWhiteSpace(pattern)
            || pattern.Equals("AreaTransition", StringComparison.OrdinalIgnoreCase);

        Poe2Live.EntityDot? best = null;
        var bestDistSq = float.MaxValue;

        for (var i = 0; i < snap.Entities.Count; i++)
        {
            var e = snap.Entities[i];
            if (e.Category != Poe2Live.EntityCategory.Transition) continue;
            if (world.IsBlacklisted(e.Id)) continue;
            if (!genericTransition && !MatchesEntity(e, pattern)) continue;

            var dSq = System.Numerics.Vector2.DistanceSquared(e.Grid, snap.PlayerGrid);
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                best = e;
            }
        }

        return best;
    }

    private static Poe2Live.EntityDot? FindNearestMatchingEntity(
        ScriptGameSnapshot snap,
        WorldModel world,
        string pattern,
        Poe2Live.EntityCategory? preferCategory)
    {
        Poe2Live.EntityDot? best = null;
        var bestDistSq = float.MaxValue;
        var bestCategoryMatch = false;

        for (var i = 0; i < snap.Entities.Count; i++)
        {
            var e = snap.Entities[i];
            if (world.IsBlacklisted(e.Id)) continue;
            if (!MatchesEntity(e, pattern)) continue;

            var catMatch = preferCategory is { } cat && e.Category == cat;
            var dSq = System.Numerics.Vector2.DistanceSquared(e.Grid, snap.PlayerGrid);

            if (best is null || (catMatch && !bestCategoryMatch) || (catMatch == bestCategoryMatch && dSq < bestDistSq))
            {
                best = e;
                bestDistSq = dSq;
                bestCategoryMatch = catMatch;
            }
        }

        return best;
    }

    private static Poe2Live.UiNode? FindDialogOption(Poe2Live.NpcDialogInfo dlg, string pattern)
    {
        Poe2Live.UiNode? fallback = null;
        for (var i = 0; i < dlg.Options.Count; i++)
        {
            var opt = dlg.Options[i];
            if (!MatchesPattern(opt.Text, pattern)) continue;
            if (opt.Visible) return opt;
            fallback ??= opt;
        }
        return fallback;
    }

    private static (int ScreenX, int ScreenY) ComputeDialogOptionScreenCenter(
        ScriptGameSnapshot snap,
        Poe2Live.NpcDialogInfo dlg,
        Poe2Live.UiNode opt)
    {
        var scaleX = dlg.CanvasWidth > 0f && snap.WindowWidth > 0 ? snap.WindowWidth / (double)dlg.CanvasWidth : 1.0;
        var scaleY = dlg.CanvasHeight > 0f && snap.WindowHeight > 0 ? snap.WindowHeight / (double)dlg.CanvasHeight : 1.0;
        var cx = (opt.X + opt.Width * 0.5) * scaleX;
        var cy = (opt.Y + opt.Height * 0.5) * scaleY;
        return (snap.WindowX + (int)Math.Round(cx), snap.WindowY + (int)Math.Round(cy));
    }

    private static bool QuestRequirementMet(ScriptGameSnapshot snap, string? requiresQuest)
    {
        if (string.IsNullOrWhiteSpace(requiresQuest))
            return true;

        if (snap.Quests is not { Count: > 0 } quests)
            return false;

        for (var i = 0; i < quests.Count; i++)
        {
            var q = quests[i];
            if (q.Completed) continue;
            if (MatchesPattern(q.Id, requiresQuest)
                || MatchesPattern(q.Title, requiresQuest)
                || MatchesPattern(q.Detail, requiresQuest))
            {
                return true;
            }
        }

        return false;
    }

    private static string GoalStateKey(uint areaHash, string goalId) => $"profile:{areaHash}:{goalId}";

    private static bool IsGoalDone(ScriptStorage storage, uint areaHash, string goalId)
        => storage.GetState(GoalStateKey(areaHash, goalId)) is true;

    private static void MarkGoalDone(ScriptStorage storage, uint areaHash, string goalId)
        => storage.SetState(GoalStateKey(areaHash, goalId), true);

    private static bool MatchesEntity(Poe2Live.EntityDot entity, string pattern)
        => MatchesPattern(entity.Metadata, pattern)
           || MatchesPattern(DefaultArpgCombatRoutine.ExtractShortName(entity.Metadata), pattern);

    private static bool MatchesPattern(string? text, string pattern)
    {
        if (string.IsNullOrEmpty(pattern)) return true;
        if (string.IsNullOrEmpty(text)) return false;

        if (pattern.Contains('|'))
        {
            foreach (var raw in pattern.Split('|'))
            {
                var seg = raw.Trim();
                if (seg.Length == 0) continue;
                if (MatchesSinglePattern(text, seg)) return true;
            }
            return false;
        }

        return MatchesSinglePattern(text, pattern);
    }

    private static bool MatchesSinglePattern(string text, string pattern)
    {
        if (pattern.Contains('*') || pattern.Contains('?'))
        {
            var regex = "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
            return Regex.IsMatch(text, regex, RegexOptions.IgnoreCase);
        }

        return text.Contains(pattern, StringComparison.OrdinalIgnoreCase);
    }
}
