using System.Text.Json;
using POE2Radar.Core.BuildEngine;
using POE2Radar.Core.Combat;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Core.PassiveTree;
using POE2Radar.Overlay.Combat;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Modules;
using POE2Radar.Overlay.Simulation;

#pragma warning disable IDE1006 // camelCase method names are intentional for JavaScript API ergonomics

namespace POE2Radar.Overlay.Scripting;

/// <summary>
/// BuildEngine-backed progression API exposed to JavaScript scripts as <c>build</c>.
/// Drives level/act-aware combat skill rotations, skill/support gem unlock notifications,
/// and live passive tree point detection + guided/automated allocation assistance.
/// </summary>
public sealed class BuildApi
{
    private const string ProfileStateKey = "build_active_profile";
    private const string AllocatedPassivesStateKey = "build_allocated_passives";
    private const string LastSyncedLevelKey = "build_last_synced_level";
    private const string LastSyncedStageKey = "build_last_synced_stage";
    private const string LastPassiveCheckLevelKey = "build_last_passive_check_level";

    private static string ResolveSafeConfigRoot()
    {
        var procPath = Environment.ProcessPath ?? "";
        var procName = Path.GetFileNameWithoutExtension(procPath);
        if (!string.IsNullOrWhiteSpace(procPath) && !string.Equals(procName, "dotnet", StringComparison.OrdinalIgnoreCase))
            return Path.Combine(Path.GetDirectoryName(procPath)!, "config");
        return Path.Combine(Path.GetTempPath(), "poe2radar_offline_config", Environment.ProcessId.ToString());
    }

    private static readonly Lazy<BuildProfileRegistry> SharedRegistry = new(() =>
        new BuildProfileRegistry(Path.Combine(ResolveSafeConfigRoot(), "builds"), loadEmbedded: true));
    private static readonly Lazy<PassiveTreeRepository> SharedTreeRepository = new(() =>
        new PassiveTreeRepository(Path.Combine(ResolveSafeConfigRoot(), "passive-tree"), loadEmbedded: true));

    private readonly ScriptHostContext _ctx;
    private readonly GameApi _game;
    private readonly PlayerApi _player;
    private readonly WorldApi _world;
    private readonly CombatApi _combat;
    private readonly InputApi _input;
    private readonly BuildProfileRegistry _registry;

    private string _activeProfileId;
    private string? _lastPostFightCauseKey;
    private string _lastSyncedSkillBarSignature = "";

    internal BuildApi(
        ScriptHostContext ctx,
        GameApi game,
        PlayerApi player,
        WorldApi world,
        CombatApi combat,
        InputApi input,
        BuildProfileRegistry? registry = null)
    {
        _ctx = ctx;
        _game = game;
        _player = player;
        _world = world;
        _combat = combat;
        _input = input;
        _registry = registry ?? SharedRegistry.Value;

        var saved = GetScopedBuildState(ProfileStateKey, null)?.ToString();
        var hubProfile = _ctx.CombatHub.GetImportedCharacterClone()?.ProfileId;
        if (string.IsNullOrWhiteSpace(hubProfile))
            hubProfile = _ctx.CombatHub.ActiveCharacterBuildProfileId;
        _activeProfileId = !string.IsNullOrWhiteSpace(hubProfile) && _registry.GetProfile(hubProfile) is not null
            ? hubProfile
            : !string.IsNullOrWhiteSpace(saved) && _registry.GetProfile(saved) is not null
                ? saved
                : (_registry.ListProfiles().FirstOrDefault()?.Id ?? "deadeye_leveling");
    }

    private string CharScope => _ctx.CombatHub.ActiveCharacterScopeKey;

    private object? GetScopedBuildState(string key, object? defaultValue = null)
        => _ctx.Storage.GetScopedState(CharScope, key, defaultValue);

    private void SetScopedBuildState(string key, object? value)
        => _ctx.Storage.SetScopedState(CharScope, key, value);

    public string getCharacterScope() => CharScope;

    public object[] listProfiles()
    {
        return _registry.ListProfiles()
            .Select(p => new
            {
                id = p.Id,
                name = p.Name,
                nameZh = p.NameZh,
                className = p.ClassName,
                classNameZh = p.ClassNameZh,
                ascendancy = p.Ascendancy,
                ascendancyZh = p.AscendancyZh,
                stages = p.Stages.Count,
            })
            .ToArray();
    }

    public object? getProfile()
    {
        var p = ResolveActiveProfile();
        if (p is null) return null;
        return new
        {
            id = p.Id,
            name = p.Name,
            nameZh = p.NameZh,
            className = p.ClassName,
            classNameZh = p.ClassNameZh,
            ascendancy = p.Ascendancy,
            ascendancyZh = p.AscendancyZh,
            primaryWeapons = p.PrimaryWeaponTypes.ToArray(),
            archetypeTags = p.ArchetypeTags.ToArray(),
        };
    }

    internal (BuildProfile? Profile, CharacterState? Character) GetActiveBuildContext()
    {
        var profile = ResolveActiveProfile();
        if (profile is null) return (null, null);
        return (profile, BuildCurrentCharacterSnapshot(profile, null, null));
    }

    internal (BuildProfile? Profile, BuildStage? Stage, CharacterState? Character) GetActiveStageContext()
    {
        var profile = ResolveActiveProfile();
        if (profile is null) return (null, null, null);
        var ch = BuildCurrentCharacterSnapshot(profile, null, null);
        var (stage, _) = ResolveStage(profile, ch.Level, ch.AreaCode);
        return (profile, stage, ch);
    }

    public bool setProfile(string profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId)) return false;
        var p = _registry.GetProfile(profileId.Trim());
        if (p is null) return false;
        _activeProfileId = p.Id;
        SetScopedBuildState(ProfileStateKey, p.Id);
        _ctx.Log($"[BUILD] 已切换构筑配置: {p.NameZh} ({p.Id})");
        return true;
    }

    public object? getStage(int? level = null, string? areaCode = null)
    {
        var profile = ResolveActiveProfile();
        if (profile is null) return null;
        var (active, next) = ResolveStage(profile, level, areaCode);
        return new
        {
            id = active.Id,
            name = active.Name,
            nameZh = active.NameZh,
            minLevel = active.MinLevel,
            maxLevel = active.MaxLevel,
            acts = active.Acts.ToArray(),
            nextStageId = next?.Id ?? "",
            nextStageNameZh = next?.NameZh ?? "",
            skillCount = active.SkillSetups.Count,
            passiveTargetCount = active.PassiveTargets.Count,
        };
    }

    public object getSkillPlan(int? level = null, string? areaCode = null)
    {
        var profile = ResolveActiveProfile();
        if (profile is null)
            return new { ok = false, stageId = "", skills = Array.Empty<object>(), spiritGems = Array.Empty<object>() };

        var charLevel = Math.Max(1, level ?? _player.level());
        var (stage, _) = ResolveStage(profile, charLevel, areaCode);
        var mapped = BuildStageSkillBindings(profile, stage, charLevel);

        var spirit = stage.SpiritOrderDefault
            .Select(id => profile.FindGem(id))
            .Where(g => g is not null)
            .Select(g => new
            {
                id = g!.Id,
                name = g.Name,
                nameZh = g.NameZh,
                unlockLevel = g.UnlockLevel,
                unlocked = g.UnlockLevel <= charLevel,
                spiritCost = g.SpiritCost,
            })
            .ToArray();

        return new
        {
            ok = true,
            profileId = profile.Id,
            stageId = stage.Id,
            stageNameZh = stage.NameZh,
            level = charLevel,
            skills = mapped.Select(m => new
            {
                id = m.GemId,
                name = m.Spec.Name,
                nameZh = m.NameZh,
                key = m.Spec.Key,
                role = m.Spec.Role,
                unlockLevel = m.UnlockLevel,
                unlocked = m.UnlockLevel <= charLevel,
                cooldownMs = m.Spec.CooldownMs,
                minManaPct = m.Spec.MinManaPct,
                bossOrRareOnly = m.Spec.BossOrRareOnly,
                supports = m.Supports,
            }).ToArray(),
            spiritGems = spirit,
        };
    }

    public object getRecommendedCombat(int? level = null, string? areaCode = null)
    {
        var profile = ResolveActiveProfile();
        if (profile is null)
            return _combat.getProfile();

        var ch = BuildCurrentCharacterSnapshot(profile, level, areaCode);
        var plan = AutoProgressionPlanner.BuildPlan(profile, ch, ch.BagCandidates, _ctx.CombatHub.ResolveActiveProfile(out _, out _).Progression, ch.AvailablePassivePoints);
        var isRanged = AutoProgressionPlanner.IsRangedProfile(profile);
        var minRange = isRanged ? 11f : 0f;
        var maxRange = isRanged ? 42f : 22f;

        return new
        {
            profileName = $"{profile.Id}:{plan.StageId}",
            stageNameZh = plan.StageNameZh,
            recommendedStageId = plan.RecommendedStageId,
            executableStageId = plan.StageId,
            stateVersion = plan.InputStateVersion,
            preferredMinRange = minRange,
            preferredMaxRange = maxRange,
            kiteHpPct = minRange > 0 ? 40 : 32,
            rotation = plan.GeneratedRotation.Select(s => new
            {
                name = s.Name,
                key = s.Key,
                role = s.Role,
                cooldownMs = s.CooldownMs,
                minManaPct = s.MinManaPct,
                minTargets = s.MinTargets,
                maxRange = s.MaxRange,
                holdMs = s.HoldMs,
                priority = s.Priority,
                bossOrRareOnly = s.BossOrRareOnly,
                synergyGroup = s.SynergyGroup,
                synergyRole = s.SynergyRole,
            }).ToArray(),
        };
    }

    public object applyRecommendedCombat(IDictionary<string, object?>? overrides = null)
    {
        var profile = ResolveActiveProfile();
        if (profile is null)
            return _combat.getProfile();

        var ch = BuildCurrentCharacterSnapshot(profile, null, null);
        var plan = AutoProgressionPlanner.BuildPlan(profile, ch, ch.BagCandidates, _ctx.CombatHub.ResolveActiveProfile(out _, out _).Progression, ch.AvailablePassivePoints);
        var isRanged = AutoProgressionPlanner.IsRangedProfile(profile);
        var minRange = isRanged ? 11f : 0f;
        var maxRange = isRanged ? 42f : 22f;

        var finalMin = (float)ScriptHostContext.OptDouble(overrides, "preferredMinRange", minRange);
        var finalMax = (float)ScriptHostContext.OptDouble(overrides, "preferredMaxRange", maxRange);
        var finalKiteHp = (float)ScriptHostContext.OptDouble(overrides, "kiteHpPct", minRange > 0 ? 40 : 32);
        var finalKiteCd = ScriptHostContext.OptInt(overrides, "kiteCooldownMs", 1400);

        // If live HUD skill bar has bound active slots, synchronize rules to the ACTUAL bound keys
        // so combat never presses empty/unbound slots.
        var (stage, _) = ResolveStage(profile, ch.Level, ch.AreaCode);
        var progSnap = _ctx.Snap().ProgressionUi;
        var liveBar = progSnap?.SkillBar;
        var livePanel = progSnap?.SkillsPanel;
        var liveRules = liveBar is { Slots.Count: > 0 }
            ? CombatPrepPlanner.BuildLiveSyncedCombatRotation(profile, stage, ch.Level, liveBar, livePanel)
            : null;
        var effectiveRotation = liveRules is { Count: > 0 }
            ? liveRules
            : plan.GeneratedRotation;

        if (liveRules is { Count: > 0 })
        {
            var sig = CombatPrepPlanner.ComputeSkillBarSignature(liveBar, livePanel);
            _ctx.CombatSession.LiveSkillBarRotation = liveRules;
            _ctx.CombatHub.SetLiveSkillBarRotation(liveRules, sig);
            _lastSyncedSkillBarSignature = sig;
        }

        _combat.ApplySkillRules($"{profile.Id}:{plan.StageId}", effectiveRotation, finalMin, finalMax, finalKiteHp, finalKiteCd);

        var bindingSummary = string.Join(", ", effectiveRotation.Select(r => $"{r.Key}={r.Name}({r.Role})"));
        var syncSrc = liveRules is { Count: > 0 } ? "实机技能栏同步" : "构筑默认";
        _ctx.Log($"[BUILD] 已同步战斗技能循环 ({syncSrc}) [{profile.NameZh} / {plan.StageNameZh} Lv{ch.Level}]: {bindingSummary}");
        return _combat.getProfile();
    }

    /// <summary>
    /// Pure in-memory check: whenever the player's live HUD skill bar changes (or hasn't been synced yet in this session),
    /// automatically adds every bound active/command skill onto the active combat skill rotation.
    /// </summary>
    internal bool SyncLiveSkillBarRotationIfChanged(bool force = false)
    {
        var progSnap = _ctx.Snap().ProgressionUi;
        var liveBar = progSnap?.SkillBar;
        var livePanel = progSnap?.SkillsPanel;
        var sig = CombatPrepPlanner.ComputeSkillBarSignature(liveBar, livePanel);
        if (string.IsNullOrEmpty(sig))
            return false;
        if (!force
            && string.Equals(sig, _lastSyncedSkillBarSignature, StringComparison.Ordinal)
            && _ctx.CombatSession.LiveSkillBarRotation is { Count: > 0 })
            return false;

        var profile = ResolveActiveProfile();
        var ch = profile is not null ? BuildCurrentCharacterSnapshot(profile, null, null) : null;
        BuildStage? stage = null;
        if (profile is not null && ch is not null)
            (stage, _) = ResolveStage(profile, ch.Level, ch.AreaCode);

        var liveRules = CombatPrepPlanner.BuildLiveSyncedCombatRotation(profile, stage, ch?.Level ?? _player.level(), liveBar, livePanel);
        if (liveRules.Count == 0)
            return false;

        _ctx.CombatSession.LiveSkillBarRotation = liveRules;
        _ctx.CombatHub.SetLiveSkillBarRotation(liveRules, sig);
        _lastSyncedSkillBarSignature = sig;
        var summary = string.Join(", ", liveRules.Select(r => $"{r.Key}={r.Name}({r.Role})"));
        _ctx.Log($"[BUILD][SKILLBAR-SYNC] 自动将已装备技能同步至战斗循环: {summary}");
        return true;
    }

    public object getProgressionPlan(IDictionary<string, object?>? opts = null)
    {
        var profile = ResolveActiveProfile();
        if (profile is null) return new { ok = false, reason = "no_profile" };

        int? lv = opts is not null && opts.ContainsKey("level") ? ScriptHostContext.OptInt(opts, "level", 1) : null;
        string? area = opts is not null && opts.ContainsKey("areaCode") ? ScriptHostContext.OptString(opts, "areaCode", "") : null;
        var ch = BuildCurrentCharacterSnapshot(profile, lv, area);
        var unspent = opts is not null && opts.ContainsKey("unspentPassivePoints")
            ? ScriptHostContext.OptInt(opts, "unspentPassivePoints", ch.AvailablePassivePoints)
            : ch.AvailablePassivePoints;
        var policy = _ctx.CombatHub.ResolveActiveProfile(out _, out _).Progression;
        var plan = AutoProgressionPlanner.BuildPlan(profile, ch, ch.BagCandidates, policy, unspent, ch.AvailableAscendancyPoints);

        return new
        {
            ok = true,
            planId = plan.PlanId,
            profileId = plan.BuildProfileId,
            stateVersion = plan.InputStateVersion,
            dataSource = plan.DataSource,
            level = plan.CharacterLevel,
            recommendedStageId = plan.RecommendedStageId,
            recommendedStageNameZh = plan.RecommendedStageNameZh,
            executableStageId = plan.StageId,
            executableStageNameZh = plan.StageNameZh,
            isStageTransitionBlocked = plan.IsStageTransitionBlocked,
            transitionBlockersZh = plan.TransitionBlockersZh ?? Array.Empty<string>(),
            prepSteps = plan.PrepSteps ?? Array.Empty<GrowthActionRecommendation>(),
            rewardRecommendations = plan.RewardRecommendations ?? Array.Empty<GrowthActionRecommendation>(),
            actionablePassives = plan.ActionablePassiveSteps ?? Array.Empty<PlannedPassiveStep>(),
            previewPassives = plan.PreviewPassiveSteps ?? Array.Empty<PlannedPassiveStep>(),
            equipmentSwaps = plan.EquipmentSwaps,
            selectedEquipmentItemIds = plan.SelectedEquipmentItemIds,
            combatPower = plan.CombatPower,
            missingFields = plan.MissingFields ?? Array.Empty<string>(),
            warningsZh = plan.WarningsZh ?? Array.Empty<string>(),
        };
    }

    public object getCombatPower()
    {
        var profile = ResolveActiveProfile();
        if (profile is null) return new { ok = false, reason = "no_profile" };
        var ch = BuildCurrentCharacterSnapshot(profile, null, null);
        var power = CombatPowerAndBossEvaluator.EvaluateCombatPower(profile, ch);
        return new { ok = true, power };
    }

    public object evaluateBossReadiness(string? bossPatternOrName = null)
    {
        var profile = ResolveActiveProfile();
        if (profile is null) return new { ok = false, verdict = "InsufficientInfo", blocksCampaign = false };

        var ch = BuildCurrentCharacterSnapshot(profile, null, null);
        var s = _ctx.Snap();
        var boss = BossStrategyRegistry.Match(bossPatternOrName ?? _combat.LastReport?.TargetName ?? "", s.AreaCode);
        var (stage, _) = StageResolver.Resolve(profile, ch);
        var targetRes = boss.PrimaryElement.ToLowerInvariant() switch
        {
            "cold" => stage.TargetColdRes,
            "fire" => stage.TargetFireRes,
            "lightning" => stage.TargetLightningRes,
            _ => Math.Max(stage.TargetColdRes, stage.TargetFireRes),
        };
        var report = CombatPowerAndBossEvaluator.EvaluateBossReadiness(
            profile, ch, boss.Id, boss.NameZh, boss.PrimaryElement,
            stage.TargetLife, targetRes, targetMinSingleDps: Math.Max(20.0, ch.Level * 6.0),
            bagCandidates: ch.BagCandidates, unspentNormalPoints: ch.AvailablePassivePoints);

        return new
        {
            ok = true,
            bossId = report.BossId,
            bossNameZh = report.BossNameZh,
            primaryElement = report.PrimaryElement,
            verdict = report.Verdict.ToString(),
            blocksCampaign = report.BlocksCampaign,
            stateVersion = report.StateVersion,
            evidenceSummary = report.EvidenceSummary,
            missingDataFields = report.MissingDataFields,
            topRecommendations = report.TopRecommendations,
            power = report.Power,
        };
    }

    public object diagnoseLastFight(string? bossPatternOrName = null)
    {
        var profile = ResolveActiveProfile();
        if (profile is null) return new { ok = false, primaryCause = "InsufficientEvidence" };

        var ch = BuildCurrentCharacterSnapshot(profile, null, null);
        var stats = StatCalculator.Compute(profile, ch);
        var s = _ctx.Snap();
        var boss = BossStrategyRegistry.Match(bossPatternOrName ?? _combat.LastReport?.TargetName ?? "", s.AreaCode);
        var lr = _combat.LastReport;
        CombatTelemetrySummary? tele = lr is null ? null : new CombatTelemetrySummary(
            AttacksDispatched: lr.TotalSwings,
            HitsDamaged: lr.TotalSwings,
            Misses: 0,
            BasicFallbackSwings: lr.BasicFallbackSwings,
            SynergyOpportunities: 0,
            SynergyTriggersConfirmed: 0,
            HazardsTotal: lr.HazardsDodged + lr.BurstHitsTaken,
            HazardsHit: lr.BurstHitsTaken,
            HazardsDodgeFailedHit: 0,
            MinPlayerHpPct: lr.MinPlayerHpPct,
            BossHpPerSec: lr.BossHpPerSec,
            PlayerDied: lr.PlayerDied,
            BossDefeated: lr.TargetDefeated,
            DurationSec: lr.DurationSec);

        var diag = CombatPowerAndBossEvaluator.DiagnosePostFight(
            boss.NameZh, boss.PrimaryElement, tele, ch, stats, _lastPostFightCauseKey);
        _lastPostFightCauseKey = diag.CauseKey;

        return new
        {
            ok = true,
            bossNameZh = diag.BossNameZh,
            primaryCause = diag.PrimaryCause.ToString(),
            causeKey = diag.CauseKey,
            isDuplicateOfPrevious = diag.IsDuplicateOfPrevious,
            shouldRecomputeGear = diag.ShouldRecomputeGear,
            diagnosisZh = diag.DiagnosisZh,
            actionableFixesZh = diag.ActionableFixesZh,
        };
    }

    private bool IsOfflineSimulationRuntime()
        => _ctx.Runtime is OfflineSimulatorRuntime or StrictCombatSimulator or MultiZoneStrictSimulator;

    /// <summary>
    /// Simulation-only: imports a local CharacterState JSON into the isolated CombatConfigHub
    /// so scripts, Web API, planner, and UnifiedCombatService observe the exact same StateVersion.
    /// Refused on live game runtime!
    /// </summary>
    public object importSimulatedCharacter(string characterJson)
    {
        if (!IsOfflineSimulationRuntime())
            return new { ok = false, reason = "simulation_write_forbidden_in_live_runtime" };

        var profile = ResolveActiveProfile();
        if (profile is null) return new { ok = false, reason = "no_profile" };
        var imported = BuildSerialization.ImportCharacterJson(characterJson, profile);
        if (string.IsNullOrWhiteSpace(imported.DataSource) || imported.DataSource == "unknown")
            imported.DataSource = "simulated";
        imported.ObservedAtUtc ??= DateTimeOffset.UtcNow;
        var ver = _ctx.CombatHub.SetImportedCharacter(imported);
        return new { ok = true, stateVersion = ver, level = imported.Level, profileId = imported.ProfileId };
    }

    /// <summary>
    /// Simulation-only: applies ONLY legal, budget-bounded passives and canonical gear swaps onto
    /// a cloned CharacterState without ever touching live game memory or legacy UI click helpers.
    /// </summary>
    public object applySimulatedProgression(IDictionary<string, object?>? opts = null)
    {
        if (!IsOfflineSimulationRuntime())
            return new { ok = false, reason = "simulation_write_forbidden_in_live_runtime" };

        var profile = ResolveActiveProfile();
        if (profile is null) return new { ok = false, reason = "no_profile" };
        var cur = _ctx.CombatHub.GetImportedCharacterClone();
        if (cur is null) return new { ok = false, reason = "no_simulated_character_imported" };

        var policy = _ctx.CombatHub.ResolveActiveProfile(out _, out _).Progression;
        var unspent = opts is not null && opts.ContainsKey("unspentPassivePoints")
            ? ScriptHostContext.OptInt(opts, "unspentPassivePoints", cur.AvailablePassivePoints)
            : cur.AvailablePassivePoints;

        var (updated, passivesApplied, itemsApplied) = AutoProgressionPlanner.ApplyPlanToCharacterState(
            profile, cur, cur.BagCandidates, policy, unspent, cur.AvailableAscendancyPoints);
        var ver = _ctx.CombatHub.SetImportedCharacter(updated);

        // Sync combat rotation if not manually locked
        applyRecommendedCombat(opts);

        return new
        {
            ok = true,
            stateVersion = ver,
            passivesAllocated = passivesApplied,
            itemsEquipped = itemsApplied,
            remainingPassivePoints = updated.AvailablePassivePoints,
            executableStageId = updated.LastExecutableStageId,
        };
    }

    public object rollbackSimulatedCharacter()
    {
        if (!IsOfflineSimulationRuntime())
            return new { ok = false, reason = "simulation_write_forbidden_in_live_runtime" };

        var restored = _ctx.CombatHub.RollbackImportedCharacter();
        return restored is null
            ? new { ok = false, reason = "no_rollback_snapshot" }
            : new { ok = true, stateVersion = restored.StateVersion, level = restored.Level };
    }

    private CharacterState BuildCurrentCharacterSnapshot(BuildProfile profile, int? levelOverride, string? areaOverride)
    {
        var imported = _ctx.CombatHub.GetImportedCharacterClone();
        var s = _ctx.Snap();
        var liveLevel = Math.Max(1, levelOverride ?? (imported is not null ? imported.Level : _player.level()));
        var liveArea = !string.IsNullOrWhiteSpace(areaOverride)
            ? areaOverride.Trim()
            : (!string.IsNullOrWhiteSpace(s.AreaCode) ? s.AreaCode : (imported?.AreaCode ?? ""));

        if (imported is not null)
        {
            imported.Level = liveLevel;
            if (!string.IsNullOrWhiteSpace(liveArea))
            {
                imported.AreaCode = liveArea;
                imported.Act = InferActFromAreaCode(liveArea, liveLevel);
            }
            return imported;
        }

        // Honest host snapshot: never fabricate items, gems, or completed milestones!
        var allocated = LoadAllocatedPassives(profile);
        var uiUnspent = s.ProgressionUi?.UnspentPassivePoints ?? 0;
        return new CharacterState
        {
            Name = s.PlayerName ?? "",
            ProfileId = profile.Id,
            ClassName = profile.ClassName,
            Level = liveLevel,
            Act = InferActFromAreaCode(liveArea, liveLevel),
            AreaCode = liveArea,
            BaseAttributes = profile.BaseAttributes with { },
            AvailablePassivePoints = Math.Max(0, uiUnspent),
            AllocatedPassiveIds = [.. allocated],
            DataSource = s.InGame ? "host_snapshot" : "unknown",
            ObservedAtUtc = s.CapturedAtUtc is { } cap ? new DateTimeOffset(cap, TimeSpan.Zero) : null,
            KnownMissingFields = new HashSet<string>(["EquippedItems", "OwnedGems", "CompletedMilestones"], StringComparer.OrdinalIgnoreCase),
        };
    }

    public object[] getNextPassives(int maxCount = 5, int? level = null, string? areaCode = null)
    {
        var profile = ResolveActiveProfile();
        if (profile is null) return Array.Empty<object>();

        var (stage, _) = ResolveStage(profile, level, areaCode);
        var allocated = LoadAllocatedPassives(profile);
        var ordered = ComputeOrderedNextPassiveNodes(profile, stage, allocated, Math.Clamp(maxCount, 1, 20));

        return ordered.Select(n => new
        {
            id = n.Id,
            name = n.Name,
            nameZh = string.IsNullOrWhiteSpace(n.NameZh) ? n.Name : n.NameZh,
            kind = n.Kind.ToString(),
            pointCost = n.PointCost,
            attributeChoice = n.DefaultAttributeChoice?.ToString() ?? "",
            notesZh = string.IsNullOrWhiteSpace(n.NotesZh) ? n.Notes : n.NotesZh,
        }).ToArray();
    }

    public bool markPassiveAllocated(string nodeId)
    {
        if (string.IsNullOrWhiteSpace(nodeId)) return false;
        var profile = ResolveActiveProfile();
        if (profile is null) return false;
        var set = LoadAllocatedPassives(profile);
        if (!set.Add(nodeId.Trim())) return false;
        SaveAllocatedPassives(set);
        return true;
    }

    public object getProgressionUi()
    {
        var ui = _ctx.Snap().ProgressionUi ?? Poe2Live.ProgressionUiInfo.Empty;
        var vp = ui.PassiveViewport ?? Poe2Live.PassiveTreeViewportInfo.Empty;
        return new
        {
            hasUnspentPassives = ui.HasUnspentPassiveIndicator || ui.UnspentPassivePoints > 0,
            isPassiveTreeOpen = ui.IsPassiveTreeOpen,
            unspentPassivePoints = ui.UnspentPassivePoints,
            unconfirmedPassiveChanges = ui.UnconfirmedPassiveChanges,
            isSkillsPanelOpen = ui.IsSkillsPanelOpen,
            isGemCutPanelOpen = ui.IsGemCutPanelOpen,
            hasApplyButton = ui.PassiveApplyButton.HasValue,
            viewportAvailable = vp.Available,
            viewportPosX = Math.Round(vp.CanvasPosX, 1),
            viewportPosY = Math.Round(vp.CanvasPosY, 1),
            viewportScale = Math.Round(vp.CanvasScale, 4),
            hoveredTooltipTitle = vp.HoveredTooltipTitle,
        };
    }

    public bool hasUnspentPassives()
    {
        var ui = _ctx.Snap().ProgressionUi;
        return ui is not null && (ui.HasUnspentPassiveIndicator || ui.UnspentPassivePoints > 0);
    }

    /// <summary>
    /// Safe progression helper: verifies no monsters are nearby, computes the next planned
    /// passive nodes from the active BuildProfile, and optionally opens the Passive Tree (P)
    /// and highlights the next target node via PoE2's built-in search bar (or clicks Apply
    /// if unconfirmed changes are pending).
    /// </summary>
    public object assistPassiveAllocation(IDictionary<string, object?>? opts = null)
    {
        if (!_ctx.AllowSideEffect("build.assistPassiveAllocation", "passive allocation / tree UI"))
            return new { ok = false, reason = "blocked_by_qa_guard", nextNodes = Array.Empty<object>() };
        var safeRadius = ScriptHostContext.OptDouble(opts, "safeRadius", 55);
        var openTreeAndSearch = ScriptHostContext.OptBool(opts, "openTreeAndSearch", true);
        var clickApplyIfUnconfirmed = ScriptHostContext.OptBool(opts, "clickApplyIfUnconfirmed", true);
        var forceOpen = ScriptHostContext.OptBool(opts, "forceOpen", false);
        var checkInTownOncePerLevel = ScriptHostContext.OptBool(opts, "checkInTownOncePerLevel", false);
        var useChineseSearch = ScriptHostContext.OptBool(opts, "useChineseSearch", true);

        var s = _ctx.Snap();
        if (!s.InGame || _player.isDead())
            return new { ok = false, reason = "not_alive", nextNodes = Array.Empty<object>() };

        if (_world.findMonsters(safeRadius).Length > 0)
            return new { ok = false, reason = "monsters_nearby", nextNodes = Array.Empty<object>() };

        var charLevel = Math.Max(1, _player.level());
        if (checkInTownOncePerLevel)
        {
            var lastChkObj = GetScopedBuildState(LastPassiveCheckLevelKey, 0);
            var lastChk = lastChkObj is int ci ? ci : lastChkObj is long cl ? (int)cl : int.TryParse(lastChkObj?.ToString(), out var cp) ? cp : 0;
            if (lastChk == charLevel && !hasUnspentPassives())
                return new { ok = false, reason = "already_checked_this_level", nextNodes = Array.Empty<object>() };
            forceOpen = true;
        }

        var profile = ResolveActiveProfile();
        if (profile is null)
            return new { ok = false, reason = "no_profile", nextNodes = Array.Empty<object>() };

        var (stage, _) = ResolveStage(profile, null, null);
        var allocated = LoadAllocatedPassives(profile);
        var nextNodes = ComputeOrderedNextPassiveNodes(profile, stage, allocated, 5);
        var nextDtos = nextNodes.Select(n => new
        {
            id = n.Id,
            name = n.Name,
            nameZh = string.IsNullOrWhiteSpace(n.NameZh) ? n.Name : n.NameZh,
            kind = n.Kind.ToString(),
        }).ToArray();

        if (nextNodes.Count == 0)
            return new { ok = true, reason = "all_stage_passives_planned", nextNodes = nextDtos };

        var ui = s.ProgressionUi ?? Poe2Live.ProgressionUiInfo.Empty;
        if (!forceOpen && !_ctx.DryRun && !ui.HasUnspentPassiveIndicator && ui.UnspentPassivePoints <= 0 && ui.UnconfirmedPassiveChanges <= 0)
            return new { ok = false, reason = "no_unspent_points", nextNodes = nextDtos };

        var topNode = nextNodes[0];
        var displayName = string.IsNullOrWhiteSpace(topNode.NameZh) ? topNode.Name : $"{topNode.NameZh} ({topNode.Name})";
        _ctx.Log($"[BUILD-PASSIVE] 下一步推荐加点: {displayName} | 后续: {string.Join(" -> ", nextNodes.Skip(1).Take(3).Select(n => string.IsNullOrWhiteSpace(n.NameZh) ? n.Name : n.NameZh))}");

        if (_ctx.DryRun)
        {
            if (checkInTownOncePerLevel) SetScopedBuildState(LastPassiveCheckLevelKey, charLevel);
            return new
            {
                ok = true,
                reason = "dry_run_planned",
                targetNode = new { id = topNode.Id, name = topNode.Name, nameZh = topNode.NameZh },
                nextNodes = nextDtos,
            };
        }

        if (!openTreeAndSearch)
            return new { ok = true, reason = "plan_logged", nextNodes = nextDtos };

        var autoClickNodes = ScriptHostContext.OptBool(opts, "autoClickNodes", false);
        var maxPointsPerPass = Math.Clamp(ScriptHostContext.OptInt(opts, "maxPointsPerPass", 5), 1, 20);
        if (!_ctx.EnsureInputReady("assistPassiveAllocation", needsMouse: autoClickNodes, allowModalOverlay: true))
            return new { ok = false, reason = "not_focused", nextNodes = nextDtos };

        // Close any open NPC dialog first so 'P' reliably opens Passive Tree
        if (_ctx.Snap().NpcDialog?.IsOpen == true)
        {
            _input.tap("Escape", 40);
            _ctx.Sleep(220);
        }

        // Open Passive Skill Tree (P) if not already open
        if (!ui.IsPassiveTreeOpen)
        {
            _input.tap("P", 50);
            _ctx.Sleep(450);
            ui = _ctx.Snap().ProgressionUi ?? Poe2Live.ProgressionUiInfo.Empty;
        }

        if (checkInTownOncePerLevel)
            SetScopedBuildState(LastPassiveCheckLevelKey, charLevel);

        if (!ui.IsPassiveTreeOpen)
            return new { ok = false, reason = "tree_did_not_open", nextNodes = nextDtos };

        // If verified 0 unspent points and 0 unconfirmed changes, close tree cleanly and resume campaign
        if (ui.UnspentPassivePoints <= 0 && ui.UnconfirmedPassiveChanges <= 0)
        {
            _ctx.Log("[BUILD-PASSIVE] 实机确认当前无剩余天赋点，自动关闭天赋树继续主线");
            _input.tap("Escape", 40);
            _ctx.Sleep(220);
            return new { ok = true, reason = "no_unspent_points_verified", unspentPoints = 0, nextNodes = nextDtos };
        }

        // If user/prior step already queued unconfirmed allocations, click Apply/Confirm cleanly
        if (clickApplyIfUnconfirmed && ui.UnconfirmedPassiveChanges > 0 && ui.PassiveApplyButton is { } applyBtn)
        {
            if (!_ctx.EnsureInputReady("assistPassiveAllocation:apply", needsMouse: true, allowModalOverlay: true))
                return new { ok = false, reason = "not_focused", nextNodes = nextDtos };
            var scale = s.WindowHeight / Math.Max(1.0, ui.CanvasHeight > 0 ? ui.CanvasHeight : 1600.0);
            var ax = s.WindowX + (int)Math.Round((applyBtn.X + applyBtn.Width * 0.5) * scale);
            var ay = s.WindowY + (int)Math.Round((applyBtn.Y + applyBtn.Height * 0.5) * scale);
            _ctx.EffectiveInput.MouseClick(ax, ay, MouseButton.Left, 60, _ctx.CancellationToken);
            var appliedExisting = WaitForUnconfirmedZero(timeoutMs: 900);
            _ctx.Log($"[BUILD-PASSIVE] 已点击确认应用 {ui.UnconfirmedPassiveChanges} 点天赋更改 | applied={appliedExisting}");
            _ctx.EffectiveInput.Tap(0x1B, 40, _ctx.CancellationToken);
            _ctx.Sleep(200);
            return new { ok = appliedExisting, reason = appliedExisting ? "applied_unconfirmed" : "apply_not_confirmed", unconfirmedApplied = ui.UnconfirmedPassiveChanges, nextNodes = nextDtos };
        }

        // Closed-loop BFS Frontier allocation via live 2D Viewport Transform + Pan-to-Center + Tooltip/Unconfirmed verify
        if (autoClickNodes && ui.UnspentPassivePoints > 0 && ui.PassiveViewport is { Available: true })
        {
            var closedLoopRes = TryAllocateFrontierClosedLoop(profile, stage, allocated, nextNodes, maxPointsPerPass, clickApplyIfUnconfirmed);
            if (closedLoopRes is not null)
                return closedLoopRes;
            ui = _ctx.Snap().ProgressionUi ?? Poe2Live.ProgressionUiInfo.Empty;
            if (!ui.IsPassiveTreeOpen)
            {
                return new
                {
                    ok = false,
                    reason = "closed_loop_rolled_back",
                    unspentPoints = ui.UnspentPassivePoints,
                    nextNodes = nextDtos,
                };
            }
        }

        // Focus PoE2 Passive Tree search box (Ctrl+F) and highlight the target passive node
        var searchTerm = useChineseSearch && !string.IsNullOrWhiteSpace(topNode.NameZh) ? topNode.NameZh : topNode.Name;
        if (!string.IsNullOrWhiteSpace(searchTerm))
        {
            var caps = _ctx.EffectiveInput.Capabilities;
            _ctx.EffectiveInput.KeyDown(0x11); // VK_CONTROL
            try
            {
                _ctx.Sleep(25);
                _ctx.EffectiveInput.Tap(0x46, 35, _ctx.CancellationToken); // F
                _ctx.Sleep(25);
            }
            finally
            {
                _ctx.EffectiveInput.KeyUp(0x11);
            }
            _ctx.Sleep(120);
            if (caps.OccupiesPhysicalKeyboard)
                SendInputNative.TypeTextFast(searchTerm, _ctx.CancellationToken);
            _ctx.Log($"[BUILD-PASSIVE] 已在天赋树搜索并高亮节点: {searchTerm} (剩余天赋点: {ui.UnspentPassivePoints})");
        }

        var autoCloseAfterHighlight = ScriptHostContext.OptBool(opts, "autoCloseAfterHighlight", false);
        if (autoCloseAfterHighlight)
        {
            var waitMs = ScriptHostContext.OptInt(opts, "highlightWaitMs", 0);
            if (waitMs > 0) _ctx.Sleep(waitMs);
            var afterUi = _ctx.Snap().ProgressionUi ?? Poe2Live.ProgressionUiInfo.Empty;
            if (clickApplyIfUnconfirmed && afterUi.UnconfirmedPassiveChanges > 0 && afterUi.PassiveApplyButton is { } applyAfter)
            {
                var scale2 = s.WindowHeight / Math.Max(1.0, afterUi.CanvasHeight > 0 ? afterUi.CanvasHeight : 1600.0);
                var ax2 = s.WindowX + (int)Math.Round((applyAfter.X + applyAfter.Width * 0.5) * scale2);
                var ay2 = s.WindowY + (int)Math.Round((applyAfter.Y + applyAfter.Height * 0.5) * scale2);
                if (_ctx.EnsureInputReady("assistPassiveAllocation:applyAfter", needsMouse: true, allowModalOverlay: true))
                {
                    _input.click(ax2, ay2, "LMB", 60);
                    _ctx.Sleep(220);
                }
            }
            if ((_ctx.Snap().ProgressionUi?.IsPassiveTreeOpen ?? false))
            {
                _input.tap("Escape", 40);
                _ctx.Sleep(200);
            }
        }

        return new
        {
            ok = true,
            reason = "highlighted_in_tree",
            unspentPoints = ui.UnspentPassivePoints,
            searchTerm,
            nextNodes = nextDtos,
        };
    }

    /// <summary>
    /// Safe one-call passive-point helper: when unspent passive points exist and no enemies/hazards
    /// are nearby, applies unconfirmed allocations (or offline simulated points), or opens the tree,
    /// highlights the next planned build node via Ctrl+F, and cleanly closes the tree so scripts never stall.
    /// </summary>
    public object autoAllocatePassives(IDictionary<string, object?>? opts = null)
    {
        if (IsOfflineSimulationRuntime())
            return applySimulatedProgression(opts);

        var merged = opts is not null
            ? new Dictionary<string, object?>(opts, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (!merged.ContainsKey("openTreeAndSearch")) merged["openTreeAndSearch"] = true;
        if (!merged.ContainsKey("autoClickNodes")) merged["autoClickNodes"] = true;
        if (!merged.ContainsKey("clickApplyIfUnconfirmed")) merged["clickApplyIfUnconfirmed"] = true;
        if (!merged.ContainsKey("autoCloseAfterHighlight")) merged["autoCloseAfterHighlight"] = true;
        return assistPassiveAllocation(merged);
    }

    private object? TryAllocateFrontierClosedLoop(
        BuildProfile profile,
        BuildStage stage,
        HashSet<string> allocated,
        List<PassiveNode> nextNodes,
        int maxPointsPerPass,
        bool clickApplyIfUnconfirmed)
    {
        PassiveTreeData tree;
        try { tree = SharedTreeRepository.Value.GetTree(); }
        catch (Exception ex)
        {
            _ctx.Log($"[BUILD-PASSIVE] 加载天赋树数据失败: {ex.Message}");
            return null;
        }

        var desiredTargets = new List<string>(nextNodes.Count * 2);
        for (int i = 0; i < nextNodes.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(nextNodes[i].Name)) desiredTargets.Add(nextNodes[i].Name);
            if (!string.IsNullOrWhiteSpace(nextNodes[i].NameZh)) desiredTargets.Add(nextNodes[i].NameZh);
            if (!string.IsNullOrWhiteSpace(nextNodes[i].Id)) desiredTargets.Add(nextNodes[i].Id);
        }

        // If the live passive tree opened zoomed in (e.g. zoom=0.42 or 0.22), zoom out to default ~0.16 first
        // inside an atomic Arbiter scope so the cursor stays on canvas center and never leaks to the 3D camera.
        if (_ctx.IsLiveNativeInput)
        {
            for (int zTry = 0; zTry < 8; zTry++)
            {
                var zSnap = _ctx.Snap();
                var zUi = zSnap.ProgressionUi ?? Poe2Live.ProgressionUiInfo.Empty;
                if (!zUi.IsPassiveTreeOpen || zUi.PassiveViewport is not { Available: true } zVp || zVp.CanvasScale <= 0.165f)
                    break;
                if (!_ctx.EnsureInputReady("passive:zoom_out", needsMouse: true, allowModalOverlay: true))
                    break;
                var zcx = zSnap.WindowX + zSnap.WindowWidth / 2;
                var zcy = zSnap.WindowY + (int)(zSnap.WindowHeight * 0.48);
                _ctx.Arbiter.ExecuteDetailed(InputPriority.Dialog, inp =>
                {
                    inp.MouseMove(zcx, zcy);
                    _ctx.Sleep(25);
                    SendInputNative.MouseWheel(-240);
                }, _ctx.CancellationToken, requiresMouse: true);
                _ctx.Sleep(110);
            }
        }

        var workingAllocated = new HashSet<string>(allocated, StringComparer.OrdinalIgnoreCase);
        var allocatedNames = new List<string>();
        var rolledBack = false;
        var defaultAttr = nextNodes.FirstOrDefault(n => n.DefaultAttributeChoice.HasValue)?.DefaultAttributeChoice?.ToString()
            ?? "Intelligence";
        var initialUi = _ctx.Snap().ProgressionUi ?? Poe2Live.ProgressionUiInfo.Empty;
        var initialAvailable = Math.Max(0, initialUi.UnspentPassivePoints);
        var syncProbes = 0;
        const int MaxSyncProbes = 28;
        var maxIterations = maxPointsPerPass + MaxSyncProbes;

        for (int step = 0; step < maxIterations && allocatedNames.Count < maxPointsPerPass; step++)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            var snap = _ctx.Snap();
            var ui = snap.ProgressionUi ?? Poe2Live.ProgressionUiInfo.Empty;
            // Live PoE2 immediately decrements UnspentPassivePoints as each draft node is clicked
            // (e.g. 2->1->0 while Unconfirmed goes 0->1->2). Bounding by (initialAvailable - allocatedNames.Count)
            // prevents double-subtraction on live PoE2 while also capping mocks that do not decrement Unspent.
            var remainingPoints = Math.Min(ui.UnspentPassivePoints, initialAvailable - allocatedNames.Count);
            if (!ui.IsPassiveTreeOpen || remainingPoints <= 0)
                break;
            if (ui.PassiveViewport is not { Available: true } vp)
            {
                _ctx.Log("[BUILD-PASSIVE] 视口不可用，中止闭环加点");
                break;
            }

            var frontierPlan = PassiveTreeViewportController.PlanNextFrontierNode(tree, profile.ClassName, workingAllocated, desiredTargets);
            if (frontierPlan is null)
            {
                _ctx.Log("[BUILD-PASSIVE] PlanNextFrontierNode 无可用下一跳，结束闭环");
                break;
            }

            var hopNode = frontierPlan.NextNode;
            var proj = PassiveTreeViewportController.ProjectNodeToClient(
                hopNode, tree.Constants, vp, snap.WindowWidth, snap.WindowHeight, ui.CanvasHeight);

            // Pan-to-Center loop (up to 6 atomic bounded drags) if node is outside safe clickable viewport
            for (int panAttempt = 0; panAttempt < 6 && !proj.InSafeZone; panAttempt++)
            {
                var drag = PassiveTreeViewportController.ComputePanDragStep(proj, snap.WindowWidth, snap.WindowHeight);
                if (!drag.NeedsPan) break;
                if (!_ctx.EnsureInputReady("passive:pan", needsMouse: true, allowModalOverlay: true))
                    return null;

                var sx0 = snap.WindowX + drag.StartClientX;
                var sy0 = snap.WindowY + drag.StartClientY;
                var sx1 = snap.WindowX + drag.EndClientX;
                var sy1 = snap.WindowY + drag.EndClientY;
                _ctx.Arbiter.ExecuteDetailed(InputPriority.Dialog, inp =>
                {
                    inp.MouseMove(sx0, sy0);
                    _ctx.Sleep(30);
                    inp.MouseDown(MouseButton.Left);
                    try
                    {
                        const int dragSteps = 5;
                        for (int di = 1; di <= dragSteps; di++)
                        {
                            var t = di / (double)dragSteps;
                            var ix = (int)Math.Round(sx0 + (sx1 - sx0) * t);
                            var iy = (int)Math.Round(sy0 + (sy1 - sy0) * t);
                            _ctx.Sleep(22);
                            inp.MouseMove(ix, iy);
                        }
                        _ctx.Sleep(30);
                    }
                    finally
                    {
                        inp.MouseUp(MouseButton.Left);
                    }
                }, _ctx.CancellationToken, requiresMouse: true);
                _ctx.Sleep(120);

                snap = _ctx.Snap();
                ui = snap.ProgressionUi ?? Poe2Live.ProgressionUiInfo.Empty;
                if (!ui.IsPassiveTreeOpen || ui.PassiveViewport is not { Available: true } nextVp)
                    return null;
                vp = nextVp;
                proj = PassiveTreeViewportController.ProjectNodeToClient(
                    hopNode, tree.Constants, vp, snap.WindowWidth, snap.WindowHeight, ui.CanvasHeight);
            }

            if (!proj.InSafeZone)
            {
                _ctx.Log($"[BUILD-PASSIVE] 节点 {hopNode.NameZh}({hopNode.Name},id={hopNode.Id}) 拖拽后仍未入安全区 client=({proj.ClientX},{proj.ClientY}) pan=({vp.CanvasPosX:F0},{vp.CanvasPosY:F0}) zoom={vp.CanvasScale:F3}");
                break;
            }

            if (!_ctx.EnsureInputReady($"passive:hover:{hopNode.Name}", needsMouse: true, allowModalOverlay: true))
                return null;

            var clickSx = snap.WindowX + proj.ClientX;
            var clickSy = snap.WindowY + proj.ClientY;
            var tooltip = "";
            var hoverSnap = snap;
            var hoverUi = ui;
            var beforeUnconfirmed = ui.UnconfirmedPassiveChanges;
            var tooltipRejected = false;

            _ctx.Arbiter.ExecuteDetailed(InputPriority.Dialog, inp =>
            {
                inp.MouseMove(clickSx, clickSy);
                _ctx.Sleep(95);

                hoverSnap = _ctx.Snap();
                hoverUi = hoverSnap.ProgressionUi ?? Poe2Live.ProgressionUiInfo.Empty;
                tooltip = hoverUi.PassiveViewport?.HoveredTooltipTitle ?? "";
                if (!string.IsNullOrWhiteSpace(tooltip)
                    && !PassiveTreeViewportController.DoesTooltipMatchNode(tooltip, hopNode))
                {
                    tooltipRejected = true;
                    return;
                }

                beforeUnconfirmed = hoverUi.UnconfirmedPassiveChanges;
                inp.MouseClick(clickSx, clickSy, MouseButton.Left, 55, _ctx.CancellationToken);

                // PoE2 AttributeChoice (+5 Str/Dex/Int) secondary radial click
                if (frontierPlan.IsAttributeChoice)
                {
                    _ctx.Sleep(130);
                    var (ox, oy) = PassiveTreeViewportController.ComputeAttributeChoiceOffset(
                        defaultAttr, vp.CanvasScale, hoverSnap.WindowHeight, hoverUi.CanvasHeight);
                    inp.MouseClick(clickSx + ox, clickSy + oy, MouseButton.Left, 55, _ctx.CancellationToken);
                }
            }, _ctx.CancellationToken, requiresMouse: true);

            _ctx.Log($"[BUILD-PASSIVE] 节点投影 {hopNode.NameZh}({hopNode.Name},id={hopNode.Id}) world=({hopNode.X:F0},{hopNode.Y:F0}) pan=({vp.CanvasPosX:F0},{vp.CanvasPosY:F0}) pivot=({vp.PivotX:F0},{vp.PivotY:F0}) zoom={vp.CanvasScale:F3} eff={vp.EffectiveScale:F4} -> screen=({clickSx},{clickSy}) tip=\"{tooltip}\"");
            if (tooltipRejected)
            {
                _ctx.Log($"[BUILD-PASSIVE] 悬停校验不匹配: 期望={hopNode.NameZh}/{hopNode.Name} 实际Tooltip=\"{tooltip}\"，放弃盲点");
                rolledBack = true;
                break;
            }

            _ctx.Sleep(180);
            var afterUi = _ctx.Snap().ProgressionUi ?? Poe2Live.ProgressionUiInfo.Empty;
            if (afterUi.UnconfirmedPassiveChanges == beforeUnconfirmed + 1)
            {
                workingAllocated.Add(hopNode.Id);
                allocatedNames.Add(string.IsNullOrWhiteSpace(hopNode.NameZh) ? hopNode.Name : hopNode.NameZh);
                _ctx.Log($"[BUILD-PASSIVE] 闭环确认加点草稿 +1: {hopNode.NameZh} ({hopNode.Name}, id={hopNode.Id})");
            }
            else if (_ctx.IsLiveNativeInput && afterUi.UnconfirmedPassiveChanges == beforeUnconfirmed && syncProbes < MaxSyncProbes)
            {
                // Pre-allocated character sync: clicking an already-allocated node in PoE2 leaves Unconfirmed unchanged.
                // Mark it in workingAllocated and advance BFS down the chain to find the real unallocated frontier!
                syncProbes++;
                workingAllocated.Add(hopNode.Id);
                _ctx.Log($"[BUILD-PASSIVE] 节点已点亮同步 ({syncProbes}/{MaxSyncProbes}): {hopNode.NameZh}({hopNode.Name},id={hopNode.Id})，继续沿路线推进边界");
            }
            else
            {
                _ctx.Log($"[BUILD-PASSIVE] 事务校验未通过 ({hopNode.Name}: unconfirmed {beforeUnconfirmed}->{afterUi.UnconfirmedPassiveChanges})，立即撤销草稿");
                rolledBack = true;
                break;
            }
        }

        if (rolledBack)
        {
            // Discard any unconfirmed draft cleanly via Escape so no misallocated passive is ever committed
            var cur = _ctx.Snap().ProgressionUi ?? Poe2Live.ProgressionUiInfo.Empty;
            if (cur.IsPassiveTreeOpen)
            {
                _input.tap("Escape", 45);
                _ctx.Sleep(220);
                if ((_ctx.Snap().ProgressionUi?.IsPassiveTreeOpen ?? false))
                {
                    _input.tap("Escape", 45);
                    _ctx.Sleep(200);
                }
            }
            return null;
        }

        if (allocatedNames.Count == 0)
            return null;

        allocated.UnionWith(workingAllocated);

        // Commit verified draft via Retained-Mode Apply button, then verify Unconfirmed == 0 and close tree
        var finalSnap = _ctx.Snap();
        var finalUi = finalSnap.ProgressionUi ?? Poe2Live.ProgressionUiInfo.Empty;
        var applied = false;
        if (clickApplyIfUnconfirmed && finalUi.UnconfirmedPassiveChanges > 0 && finalUi.PassiveApplyButton is { } applyBtn)
        {
            if (_ctx.EnsureInputReady("passive:apply", needsMouse: true, allowModalOverlay: true))
            {
                var scale = finalSnap.WindowHeight / Math.Max(1.0, finalUi.CanvasHeight > 0 ? finalUi.CanvasHeight : 1600.0);
                var ax = finalSnap.WindowX + (int)Math.Round((applyBtn.X + applyBtn.Width * 0.5) * scale);
                var ay = finalSnap.WindowY + (int)Math.Round((applyBtn.Y + applyBtn.Height * 0.5) * scale);
                _ctx.EffectiveInput.MouseClick(ax, ay, MouseButton.Left, 60, _ctx.CancellationToken);
                applied = WaitForUnconfirmedZero(timeoutMs: 900);
                if (applied)
                    SaveAllocatedPassives(allocated);
                _ctx.Log($"[BUILD-PASSIVE] 已提交 {allocatedNames.Count} 点天赋 ({string.Join(" -> ", allocatedNames)}) | apply=({ax},{ay}) applied={applied}");
            }
        }

        if (_ctx.Snap().ProgressionUi?.IsPassiveTreeOpen == true)
        {
            _ctx.EffectiveInput.Tap(0x1B, 45, _ctx.CancellationToken);
            _ctx.Sleep(200);
            if (_ctx.Snap().ProgressionUi?.IsPassiveTreeOpen == true)
            {
                _ctx.EffectiveInput.Tap(0x1B, 45, _ctx.CancellationToken);
                _ctx.Sleep(180);
            }
        }

        return new
        {
            ok = applied || !clickApplyIfUnconfirmed,
            reason = applied ? "allocated_and_applied" : "allocated_unconfirmed",
            allocatedCount = allocatedNames.Count,
            allocatedNodes = allocatedNames.ToArray(),
            applied,
        };
    }

    private bool WaitForUnconfirmedZero(int timeoutMs)
    {
        var deadline = _ctx.Clock.UtcNow.AddMilliseconds(Math.Max(150, timeoutMs));
        while (true)
        {
            _ctx.Sleep(90);
            var ui = _ctx.Snap().ProgressionUi;
            if (ui is null || ui.UnconfirmedPassiveChanges == 0)
                return true;
            if (_ctx.Clock.UtcNow >= deadline)
                return false;
        }
    }

    /// <summary>
    /// One-line hook for campaign scripts: keeps combat skill rotation synced to the character's
    /// current level &amp; act, announces newly unlocked skills/support gems, and detects unspent passives.
    /// </summary>
    internal IReadOnlyList<string> GetPreferredWeaponTypes()
        => ResolveActiveProfile()?.PrimaryWeaponTypes ?? (IReadOnlyList<string>)Array.Empty<string>();

    /// <summary>
    /// Combines the active BuildStage gear/resistance checkpoints, matched Boss tactical profile,
    /// and the latest combat encounter telemetry into a structured readiness &amp; upgrade diagnosis.
    /// </summary>
    public object analyzeCombatAndGear(string? bossPatternOrName = null)
    {
        var profile = ResolveActiveProfile();
        var s = _ctx.Snap();
        var charLevel = Math.Max(1, _player.level());
        var bossProfile = BossStrategyRegistry.Match(bossPatternOrName ?? _combat.LastReport?.TargetName ?? "", s.AreaCode);
        var lastReport = _combat.LastReport;

        var gearTips = new List<string>();
        var stageNameZh = "";
        int targetLife = 0, targetFire = 0, targetCold = 0, targetLight = 0;
        var checkpoints = Array.Empty<object>();

        if (profile is not null)
        {
            var (stage, _) = ResolveStage(profile, charLevel, s.AreaCode);
            stageNameZh = stage.NameZh;
            targetLife = stage.TargetLife;
            targetFire = stage.TargetFireRes;
            targetCold = stage.TargetColdRes;
            targetLight = stage.TargetLightningRes;

            var maxHp = s.Vitals?.HpUnreserved ?? 0;
            if (maxHp > 0 && targetLife > 0 && maxHp < targetLife * 0.85)
                gearTips.Add($"当前最大生命 {maxHp} 低于阶段目标 {targetLife}，建议优先补充带最大生命的胸甲/头盔/腰带/戒指");

            checkpoints = stage.GearCheckpoints
                .Where(g => g.MinLevel <= charLevel + 4)
                .Select(g => (object)new
                {
                    slot = g.Slot.ToString(),
                    minLevel = g.MinLevel,
                    itemLevelTarget = g.ItemLevelTarget,
                    priorityStats = g.PriorityStats.ToArray(),
                    notesZh = string.IsNullOrWhiteSpace(g.NotesZh) ? g.Notes : g.NotesZh,
                })
                .ToArray();
        }

        if (!string.IsNullOrWhiteSpace(bossProfile.GearTipZh))
            gearTips.Add(bossProfile.GearTipZh);
        if (lastReport is not null)
        {
            foreach (var tip in lastReport.GearRecommendationsZh)
                if (!gearTips.Contains(tip)) gearTips.Add(tip);
        }

        return new
        {
            level = charLevel,
            areaCode = s.AreaCode,
            currentMaxHp = s.Vitals?.HpUnreserved ?? 0,
            stageNameZh,
            targets = new { life = targetLife, fireRes = targetFire, coldRes = targetCold, lightningRes = targetLight },
            boss = new
            {
                id = bossProfile.Id,
                nameZh = bossProfile.NameZh,
                primaryElement = bossProfile.PrimaryElement,
                tacticalNoteZh = bossProfile.TacticalNoteZh,
                gearTipZh = bossProfile.GearTipZh,
            },
            lastEncounter = _combat.getLastAnalysis(),
            gearCheckpoints = checkpoints,
            recommendationsZh = gearTips.ToArray(),
        };
    }

    public object checkLevelUpProgression(IDictionary<string, object?>? opts = null)
    {
        if (!_ctx.AllowSideEffect("build.checkLevelUpProgression", "level-up progression side-effect"))
            return new { synced = false, reason = "blocked_by_qa_guard" };
        var autoAssistInTown = ScriptHostContext.OptBool(opts, "autoAssistInTown", false);
        var profile = ResolveActiveProfile();
        if (profile is null)
            return new { synced = false, reason = "no_profile" };

        var charLevel = Math.Max(1, _player.level());
        var areaCode = _game.areaCode();
        var ch = BuildCurrentCharacterSnapshot(profile, charLevel, areaCode);
        var stageRes = StageResolver.ResolveDetailed(profile, ch);
        var stage = stageRes.ExecutableStage;

        var lastLevelObj = GetScopedBuildState(LastSyncedLevelKey, 0);
        var lastLevel = lastLevelObj is int i ? i : lastLevelObj is long l ? (int)l : int.TryParse(lastLevelObj?.ToString(), out var p) ? p : 0;
        var lastStage = GetScopedBuildState(LastSyncedStageKey, "")?.ToString() ?? "";

        var stageChanged = !string.Equals(lastStage, stage.Id, StringComparison.OrdinalIgnoreCase);
        var levelChanged = charLevel != lastLevel;

        if (stageChanged || levelChanged || _combat.getProfile().GetType().GetProperty("profileName")?.GetValue(_combat.getProfile())?.ToString() == "default")
        {
            applyRecommendedCombat(opts);

            if (levelChanged && lastLevel > 0)
            {
                var newlyUnlocked = profile.Gems
                    .Where(g => g.UnlockLevel > lastLevel && g.UnlockLevel <= charLevel)
                    .Select(g => $"{g.NameZh}({g.Name})")
                    .ToList();
                if (newlyUnlocked.Count > 0)
                    _ctx.Log($"[BUILD-GEM] 升级至 Lv{charLevel}，新解锁技能/辅助宝石: {string.Join("、", newlyUnlocked)}");
            }

            SetScopedBuildState(LastSyncedLevelKey, charLevel);
            SetScopedBuildState(LastSyncedStageKey, stage.Id);
        }

        var unspent = hasUnspentPassives();
        object? assistResult = null;
        if (unspent)
        {
            var next = getNextPassives(3, charLevel, areaCode);
            if (levelChanged || stageChanged)
                _ctx.Log($"[BUILD-PASSIVE] 检测到未分配天赋点！推荐顺序: {JsonSerializer.Serialize(next)}");
            if (autoAssistInTown && areaCode.Contains("town", StringComparison.OrdinalIgnoreCase))
                assistResult = assistPassiveAllocation(opts);
        }

        return new
        {
            synced = true,
            level = charLevel,
            stageId = stage.Id,
            stageNameZh = stage.NameZh,
            stageChanged,
            levelChanged,
            hasUnspentPassives = unspent,
            assistResult,
        };
    }

    /// <summary>
    /// Unified single-call progression coordinator for JavaScript scripts:
    /// (a) Passive tree plan + optional UI assist,
    /// (b) Equipment upgrade evaluation against bag &amp; nearby ground candidates via
    ///     <see cref="AutoProgressionPlanner"/> and <see cref="EquipmentEvaluator"/> legality guards,
    /// (c) Skill / support / spirit gem setup &amp; combat rotation synchronization.
    /// </summary>
    public object autoConfigureBuild(IDictionary<string, object?>? opts = null)
    {
        var profile = ResolveActiveProfile();
        if (profile is null)
        {
            return new
            {
                ok = false,
                stageId = "",
                stageNameZh = "",
                passivePlan = (object?)null,
                equipmentPlan = (object?)null,
                skillPlan = (object?)null,
                summaryZh = "未找到激活的构筑配置",
            };
        }

        int? levelOverride = opts is not null && opts.ContainsKey("level")
            ? ScriptHostContext.OptInt(opts, "level", Math.Max(1, _player.level()))
            : null;
        string? areaOverride = opts is not null && opts.ContainsKey("areaCode")
            ? ScriptHostContext.OptString(opts, "areaCode", "")
            : null;
        var assistPassives = ScriptHostContext.OptBool(opts, "assistPassives", false);
        var autoAssistInTown = ScriptHostContext.OptBool(opts, "autoAssistInTown", false);
        var syncCombat = ScriptHostContext.OptBool(opts, "syncCombat", true);
        var includeGroundCandidates = ScriptHostContext.OptBool(opts, "includeGroundCandidates", true);
        var applySimulated = ScriptHostContext.OptBool(opts, "applySimulated", false);

        object? simulatedApplyResult = null;
        if (applySimulated && IsOfflineSimulationRuntime())
            simulatedApplyResult = applySimulatedProgression(opts);

        var ch = BuildCurrentCharacterSnapshot(profile, levelOverride, areaOverride);
        var unspent = opts is not null && opts.ContainsKey("unspentPassivePoints")
            ? ScriptHostContext.OptInt(opts, "unspentPassivePoints", ch.AvailablePassivePoints)
            : ch.AvailablePassivePoints;
        var policy = _ctx.CombatHub.ResolveActiveProfile(out _, out _).Progression;
        var plan = AutoProgressionPlanner.BuildPlan(profile, ch, ch.BagCandidates, policy, unspent, ch.AvailableAscendancyPoints);

        // (a) Passive tree plan + optional assist
        object? assistResult = null;
        var inTown = (ch.AreaCode ?? "").Contains("town", StringComparison.OrdinalIgnoreCase);
        if ((assistPassives || (autoAssistInTown && inTown && hasUnspentPassives()))
            && _ctx.AllowSideEffect("build.autoConfigureBuild.passives", "passive tree assist"))
        {
            assistResult = assistPassiveAllocation(opts);
        }

        var actionablePassives = (plan.ActionablePassiveSteps ?? Array.Empty<PlannedPassiveStep>())
            .Select(p => new
            {
                nodeId = p.NodeId,
                name = p.Name,
                nameZh = p.NameZh,
                kind = p.Kind,
                pointCost = p.PointCost,
                chosenAttribute = p.ChosenAttribute,
                reasonZh = p.ReasonZh,
            })
            .ToArray();
        var previewPassives = (plan.PreviewPassiveSteps ?? Array.Empty<PlannedPassiveStep>())
            .Select(p => new
            {
                nodeId = p.NodeId,
                name = p.Name,
                nameZh = p.NameZh,
                kind = p.Kind,
                pointCost = p.PointCost,
                chosenAttribute = p.ChosenAttribute,
                reasonZh = p.ReasonZh,
            })
            .ToArray();

        var passivePlan = new
        {
            unspentPoints = plan.UnspentPassivePoints,
            actionableCount = actionablePassives.Length,
            actionable = actionablePassives,
            preview = previewPassives,
            assistResult,
            simulatedApplyResult,
        };

        // (b) Equipment upgrade evaluation against bag & nearby ground candidates via legality guards
        var approvedSwaps = plan.EquipmentSwaps
            .Where(sw => sw.ShouldEquip && sw.NewlyBrokenRequirements == 0 && !sw.ResistanceCapBreached)
            .Select(sw => new
            {
                slot = sw.Slot.ToString(),
                itemId = sw.ItemId,
                candidateName = sw.CandidateName,
                currentName = sw.CurrentName,
                shouldEquip = sw.ShouldEquip,
                scoreDelta = Math.Round(sw.ScoreDelta, 2),
                dpsDeltaPct = Math.Round(sw.DpsDeltaPct, 2),
                ehpDeltaPct = Math.Round(sw.EhpDeltaPct, 2),
                newlyBrokenRequirements = sw.NewlyBrokenRequirements,
                resistanceCapBreached = sw.ResistanceCapBreached,
                isComboSwap = sw.IsComboSwap,
                comboPartnerItemId = sw.ComboPartnerItemId,
                reasonZh = sw.ReasonZh,
                tradeoffZh = sw.TradeoffZh,
            })
            .ToArray();

        var rejectedSwaps = plan.EquipmentSwaps
            .Where(sw => !sw.ShouldEquip || sw.NewlyBrokenRequirements > 0 || sw.ResistanceCapBreached)
            .Select(sw => new
            {
                slot = sw.Slot.ToString(),
                itemId = sw.ItemId,
                candidateName = sw.CandidateName,
                currentName = sw.CurrentName,
                scoreDelta = Math.Round(sw.ScoreDelta, 2),
                newlyBrokenRequirements = sw.NewlyBrokenRequirements,
                resistanceCapBreached = sw.ResistanceCapBreached,
                reasonZh = sw.ReasonZh,
            })
            .ToArray();

        var groundCandidates = includeGroundCandidates
            ? ScanGroundEquipmentCandidates(profile)
            : Array.Empty<object>();

        var equipmentPlan = new
        {
            approvedCount = approvedSwaps.Length,
            rejectedCount = rejectedSwaps.Length,
            approvedSwaps,
            rejectedSwaps,
            selectedEquipmentItemIds = plan.SelectedEquipmentItemIds is not null
                ? plan.SelectedEquipmentItemIds.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value)
                : new Dictionary<string, string>(),
            acquisitionTargets = (plan.GearAcquisitionTargets ?? Array.Empty<GearAcquisitionTarget>())
                .Select(t => new
                {
                    slot = t.Slot.ToString(),
                    itemLevelTarget = t.ItemLevelTarget,
                    priorityStats = t.PriorityStats,
                    notesZh = t.NotesZh,
                })
                .ToArray(),
            groundCandidates,
        };

        // (c) Skill / support / spirit gem setup & combat rotation sync
        if (syncCombat)
        {
            var isRanged = AutoProgressionPlanner.IsRangedProfile(profile);
            var minRange = (float)ScriptHostContext.OptDouble(opts, "preferredMinRange", isRanged ? 11.0 : 0.0);
            var maxRange = (float)ScriptHostContext.OptDouble(opts, "preferredMaxRange", isRanged ? 42.0 : 22.0);
            var kiteHp = (float)ScriptHostContext.OptDouble(opts, "kiteHpPct", minRange > 0 ? 40.0 : 32.0);
            var kiteCd = ScriptHostContext.OptInt(opts, "kiteCooldownMs", 1400);
            _combat.ApplySkillRules($"{profile.Id}:{plan.StageId}", plan.GeneratedRotation, minRange, maxRange, kiteHp, kiteCd);
        }

        var execStage = profile.Stages.FirstOrDefault(st => string.Equals(st.Id, plan.StageId, StringComparison.OrdinalIgnoreCase))
            ?? StageResolver.ResolveDetailed(profile, ch).ExecutableStage;
        var spiritGems = execStage.SpiritOrderDefault
            .Select(id => profile.FindGem(id))
            .Where(g => g is not null)
            .Select(g => new
            {
                id = g!.Id,
                name = g.Name,
                nameZh = string.IsNullOrWhiteSpace(g.NameZh) ? g.Name : g.NameZh,
                unlockLevel = g.UnlockLevel,
                unlocked = g.UnlockLevel <= ch.Level,
                spiritCost = g.SpiritCost,
            })
            .ToArray();

        var skillPlan = new
        {
            syncedCombat = syncCombat,
            rotationCount = plan.GeneratedRotation.Count,
            skills = plan.SkillPlan.Select(sk => new
            {
                id = sk.SkillId,
                name = sk.Name,
                nameZh = sk.NameZh,
                key = sk.BoundKey,
                role = sk.Role,
                unlocked = sk.Unlocked,
                supportsZh = sk.SupportsZh,
                synergyGroup = sk.SynergyGroup,
                synergyRole = sk.SynergyRole,
            }).ToArray(),
            spiritGems,
            combatProfile = _combat.getProfile(),
        };

        var summaryZh = $"[{profile.NameZh} / {plan.StageNameZh} Lv{ch.Level}] " +
            $"天赋: 可点{actionablePassives.Length}个/预览{previewPassives.Length}个(余{plan.UnspentPassivePoints}点); " +
            $"装备: 推荐更换{approvedSwaps.Length}件/拦截{rejectedSwaps.Length}件/地面候选{groundCandidates.Length}件; " +
            $"技能: {plan.SkillPlan.Count}组({(syncCombat ? "已同步循环" : "仅规划")})";
        _ctx.Log($"[BUILD-AUTO] {summaryZh}");

        return new
        {
            ok = true,
            stageId = plan.StageId,
            stageNameZh = plan.StageNameZh,
            passivePlan,
            equipmentPlan,
            skillPlan,
            summaryZh,
        };
    }

    private object[] ScanGroundEquipmentCandidates(BuildProfile profile)
    {
        var s = _ctx.Snap();
        var preferredWeapons = profile.PrimaryWeaponTypes;
        var results = new List<object>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (s.GroundLabels is { Count: > 0 } labels)
        {
            for (int i = 0; i < labels.Count; i++)
            {
                var lb = labels[i];
                var cls = LootClassifier.Classify(lb.Metadata, lb.Text, pickupGold: false, pickupCurrency: false, pickupGems: false, pickupEquipment: true, pickupFlasks: false, preferredWeaponTypes: preferredWeapons);
                if (cls.Kind != LootKind.Equipment || !cls.ShouldPickup) continue;
                var name = !string.IsNullOrWhiteSpace(lb.Text) ? lb.Text : ScriptHostContext.ShortName(lb.Metadata);
                if (!seen.Add($"lbl:{lb.Address:X}")) continue;
                results.Add(new
                {
                    source = "label",
                    name,
                    metadata = lb.Metadata,
                    categoryZh = cls.CategoryZh,
                    priority = cls.Priority,
                });
            }
        }

        for (int i = 0; i < s.Entities.Count; i++)
        {
            var e = s.Entities[i];
            if (e.Category != Poe2Live.EntityCategory.Loot
                && !e.Metadata.Contains("WorldItem", StringComparison.OrdinalIgnoreCase)
                && !e.Metadata.Contains("/Items/", StringComparison.OrdinalIgnoreCase))
                continue;
            var dist = (e.Grid - s.PlayerGrid).Length();
            if (dist > 60f) continue;
            var cls = LootClassifier.Classify(e.Metadata, "", pickupGold: false, pickupCurrency: false, pickupGems: false, pickupEquipment: true, pickupFlasks: false, preferredWeaponTypes: preferredWeapons);
            if (cls.Kind != LootKind.Equipment || !cls.ShouldPickup) continue;
            if (!seen.Add($"ent:{e.Id}")) continue;
            results.Add(new
            {
                source = "entity",
                name = ScriptHostContext.ShortName(e.Metadata),
                metadata = e.Metadata,
                categoryZh = cls.CategoryZh,
                priority = cls.Priority,
                dist = Math.Round(dist, 1),
            });
        }

        return results.ToArray();
    }

    private BuildProfile? ResolveActiveProfile()
    {
        var imported = _ctx.CombatHub.GetImportedCharacterClone();
        if (imported is not null && !string.IsNullOrWhiteSpace(imported.ProfileId))
        {
            var fromChar = _registry.GetProfile(imported.ProfileId);
            if (fromChar is not null) return fromChar;
        }
        var hubBuild = _ctx.CombatHub.ActiveCharacterBuildProfileId;
        if (!string.IsNullOrWhiteSpace(hubBuild))
        {
            var fromHub = _registry.GetProfile(hubBuild);
            if (fromHub is not null) return fromHub;
        }
        var scoped = GetScopedBuildState(ProfileStateKey, null)?.ToString();
        if (!string.IsNullOrWhiteSpace(scoped))
        {
            var fromScope = _registry.GetProfile(scoped);
            if (fromScope is not null) return fromScope;
        }
        var activeCombat = _ctx.CombatHub.ResolveActiveProfile(out _, out _);
        if (!string.IsNullOrWhiteSpace(activeCombat.BuildProfileId))
        {
            var fromCombat = _registry.GetProfile(activeCombat.BuildProfileId);
            if (fromCombat is not null) return fromCombat;
        }
        return _registry.GetProfile(_activeProfileId) ?? _registry.ListProfiles().FirstOrDefault();
    }

    private (BuildStage Active, BuildStage? Next) ResolveStage(BuildProfile profile, int? levelOverride, string? areaOverride)
    {
        var level = Math.Max(1, levelOverride ?? _player.level());
        var area = string.IsNullOrWhiteSpace(areaOverride) ? _game.areaCode() : areaOverride.Trim();
        var act = InferActFromAreaCode(area, level);
        var state = new CharacterState
        {
            ProfileId = profile.Id,
            ClassName = profile.ClassName,
            Level = level,
            Act = act,
            AreaCode = area,
        };
        return StageResolver.Resolve(profile, state);
    }

    private static int InferActFromAreaCode(string areaCode, int level)
    {
        if (!string.IsNullOrWhiteSpace(areaCode))
        {
            var code = areaCode.Trim();
            var cruel = code.StartsWith("C_", StringComparison.OrdinalIgnoreCase);
            var trimmed = cruel ? code[2..] : code;
            if (trimmed.Length >= 2 && (trimmed[0] == 'G' || trimmed[0] == 'g') && char.IsDigit(trimmed[1]))
            {
                var n = trimmed[1] - '0';
                if (cruel && n is >= 1 and <= 3) return n + 3;
                if (n is >= 1 and <= 6) return n;
            }
        }
        return level switch
        {
            <= 16 => 1,
            <= 32 => 2,
            <= 45 => 3,
            <= 54 => 4,
            <= 60 => 5,
            _ => 6,
        };
    }

    private sealed record BoundStageSkill(string GemId, string NameZh, int UnlockLevel, CombatSkillSpec Spec, string[] Supports);

    private static List<BoundStageSkill> BuildStageSkillBindings(BuildProfile profile, BuildStage stage, int charLevel)
    {
        var results = new List<BoundStageSkill>();
        var usedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var isRanged = IsRangedProfile(profile);
        var maxRange = isRanged ? 44f : 18f;

        var setups = stage.SkillSetups
            .OrderBy(s => s.Priority)
            .ToList();

        string[] fallbackKeys = ["Q", "W", "E", "R", "T"];
        int fallbackIdx = 0;

        string TakeKey(string preferred)
        {
            if (usedKeys.Add(preferred)) return preferred;
            while (fallbackIdx < fallbackKeys.Length)
            {
                var cand = fallbackKeys[fallbackIdx++];
                if (usedKeys.Add(cand)) return cand;
            }
            return preferred;
        }

        foreach (var setup in setups)
        {
            var gem = profile.FindGem(setup.SkillId);
            if (gem is null || gem.Kind == GemKind.Support || gem.Kind == GemKind.Spirit)
                continue;

            var isMovement = gem.Tags.Any(t => t.Contains("Movement", StringComparison.OrdinalIgnoreCase)
                                            || t.Contains("Travel", StringComparison.OrdinalIgnoreCase))
                             || gem.Id.Contains("escape", StringComparison.OrdinalIgnoreCase)
                             || gem.Id.Contains("blink", StringComparison.OrdinalIgnoreCase);

            string role;
            string key;
            int cdMs;
            float minMana;
            int priority;
            bool bossOnly = setup.BossOnly;

            if (isMovement)
            {
                role = "movement";
                key = TakeKey("E");
                cdMs = 2600;
                minMana = 10f;
                priority = 70;
            }
            else if (setup.Purpose == GemRole.Clear && !usedKeys.Contains("RMB"))
            {
                role = "clear";
                key = TakeKey("RMB");
                cdMs = 0;
                minMana = 8f;
                priority = 68;
            }
            else if (setup.Purpose == GemRole.Boss && !usedKeys.Contains("Q"))
            {
                role = "combo";
                key = TakeKey("Q");
                cdMs = 2600;
                minMana = 12f;
                priority = 84;
            }
            else if (setup.Purpose is GemRole.Boss or GemRole.Offense)
            {
                role = "burst";
                key = TakeKey("W");
                cdMs = 4500;
                minMana = 14f;
                priority = 88;
                bossOnly = true;
            }
            else if (setup.Purpose == GemRole.Defense)
            {
                role = "buff";
                key = TakeKey("R");
                cdMs = 6000;
                minMana = 10f;
                priority = 92;
            }
            else
            {
                role = "combo";
                key = TakeKey("W");
                cdMs = 4000;
                minMana = 12f;
                priority = 78;
            }

            var supports = setup.SupportOrder
                .Select(id => profile.FindGem(id))
                .Where(g => g is not null)
                .Select(g => string.IsNullOrWhiteSpace(g!.NameZh) ? g.Name : g.NameZh)
                .ToArray();

            var spec = new CombatSkillSpec(
                Name: string.IsNullOrWhiteSpace(gem.Name) ? gem.Id : gem.Name,
                Key: key,
                Role: role,
                CooldownMs: cdMs,
                MinManaPct: minMana,
                MinTargets: role == "clear" ? 1 : 1,
                MaxRange: maxRange,
                HoldMs: 85,
                Priority: priority,
                BossOrRareOnly: bossOnly);

            results.Add(new BoundStageSkill(gem.Id, string.IsNullOrWhiteSpace(gem.NameZh) ? gem.Name : gem.NameZh, gem.UnlockLevel, spec, supports));
        }

        // Always provide a 0-mana basic fallback on a non-movement keyboard slot (never LMB, which collides with moveKey!)
        var basicName = isRanged ? "Bow Shot (Basic)" : "Basic Attack";
        var basicKey = TakeKey("T");
        results.Add(new BoundStageSkill(
            "basic_attack",
            isRanged ? "弓箭普攻(零耗蓝兜底)" : "普通攻击(零耗蓝兜底)",
            1,
            new CombatSkillSpec(basicName, basicKey, "basic", CooldownMs: 0, MinManaPct: 0f, MinTargets: 1, MaxRange: maxRange, HoldMs: 80, Priority: 15),
            Array.Empty<string>()));

        return results;
    }

    private static (List<CombatSkillSpec> Rotation, float MinRange, float MaxRange) BuildCombatRotation(
        BuildProfile profile,
        BuildStage stage,
        int charLevel)
    {
        var isRanged = IsRangedProfile(profile);
        var bound = BuildStageSkillBindings(profile, stage, charLevel);
        var unlocked = bound.Where(b => b.UnlockLevel <= charLevel).Select(b => b.Spec).ToList();
        if (unlocked.Count == 0)
            unlocked = bound.Select(b => b.Spec).ToList();

        return (unlocked, isRanged ? 11f : 0f, isRanged ? 42f : 18f);
    }

    private static bool IsRangedProfile(BuildProfile profile)
    {
        return profile.PrimaryWeaponTypes.Any(w =>
                   w.Contains("Bow", StringComparison.OrdinalIgnoreCase)
                   || w.Contains("Crossbow", StringComparison.OrdinalIgnoreCase)
                   || w.Contains("Wand", StringComparison.OrdinalIgnoreCase)
                   || w.Contains("Staff", StringComparison.OrdinalIgnoreCase))
               || profile.ArchetypeTags.Any(t =>
                   t.Contains("Ranged", StringComparison.OrdinalIgnoreCase)
                   || t.Contains("Bow", StringComparison.OrdinalIgnoreCase)
                   || t.Contains("Projectile", StringComparison.OrdinalIgnoreCase)
                   || t.Contains("Spell", StringComparison.OrdinalIgnoreCase));
    }

    private HashSet<string> LoadAllocatedPassives(BuildProfile profile)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(profile.PassiveTree.ClassStartNodeId))
            set.Add(profile.PassiveTree.ClassStartNodeId);

        var imported = _ctx.CombatHub.GetImportedCharacterClone();
        if (imported is not null && imported.AllocatedPassiveIds.Count > 0)
        {
            foreach (var id in imported.AllocatedPassiveIds)
                if (!string.IsNullOrWhiteSpace(id)) set.Add(id);
            return set;
        }

        var saved = GetScopedBuildState(AllocatedPassivesStateKey, null)?.ToString();
        if (!string.IsNullOrWhiteSpace(saved))
        {
            foreach (var part in saved.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                set.Add(part);
        }
        return set;
    }

    private void SaveAllocatedPassives(HashSet<string> set)
        => SetScopedBuildState(AllocatedPassivesStateKey, string.Join(",", set));

    private static List<PassiveNode> ComputeOrderedNextPassiveNodes(
        BuildProfile profile,
        BuildStage stage,
        HashSet<string> allocated,
        int maxCount)
    {
        var result = new List<PassiveNode>();
        var visited = new HashSet<string>(allocated, StringComparer.OrdinalIgnoreCase);

        void AppendWithPrereqs(string nodeId)
        {
            if (result.Count >= maxCount || visited.Contains(nodeId)) return;
            var node = profile.FindNode(nodeId);
            if (node is null) return;
            foreach (var pre in node.Prerequisites)
                AppendWithPrereqs(pre);
            if (result.Count >= maxCount || !visited.Add(node.Id)) return;
            if (node.Kind != PassiveNodeKind.Start)
                result.Add(node);
        }

        foreach (var targetId in stage.PassiveTargets)
        {
            AppendWithPrereqs(targetId);
            if (result.Count >= maxCount) break;
        }

        if (result.Count < maxCount)
        {
            foreach (var node in profile.PassiveTree.Nodes)
            {
                if (node.IsAscendancy) continue;
                AppendWithPrereqs(node.Id);
                if (result.Count >= maxCount) break;
            }
        }

        return result;
    }
}
