using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NumVec2 = System.Numerics.Vector2;
using POE2Radar.Core.BuildEngine;
using POE2Radar.Core.Combat;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Overlay.Combat;
using POE2Radar.Overlay.Input;

namespace POE2Radar.Overlay.Simulation;

// ════════════════════════════════════════════════════════════════════════════
// Data-Driven Boss Arena Module Schema (loaded from boss_arena_modules.json)
// ════════════════════════════════════════════════════════════════════════════

public sealed class BossArenaModuleCatalog
{
    public int SchemaVersion { get; set; } = 1;
    public string Description { get; set; } = "";
    public List<BossArenaModule> Bosses { get; set; } = new();
}

public sealed class BossResistsSpec
{
    public int Fire { get; set; }
    public int Cold { get; set; }
    public int Lightning { get; set; }
    public int Chaos { get; set; }
    public int Physical { get; set; }
}

public sealed class BossObstacleSpec
{
    public string Kind { get; set; } = "rect"; // rect | circle
    public float X { get; set; }
    public float Y { get; set; }
    public float Width { get; set; }
    public float Height { get; set; }
    public float Radius { get; set; }
    public string Label { get; set; } = "";
}

public sealed class BossArenaLayoutSpec
{
    public int GridWidth { get; set; } = 140;
    public int GridHeight { get; set; } = 140;
    public string Shape { get; set; } = "rect"; // rect | circle
    public int RoomMinX { get; set; } = 26;
    public int RoomMaxX { get; set; } = 114;
    public int RoomMinY { get; set; } = 26;
    public int RoomMaxY { get; set; } = 114;
    public float CenterX { get; set; } = 70f;
    public float CenterY { get; set; } = 70f;
    public float Radius { get; set; } = 40f;
    public float[] PlayerSpawn { get; set; } = [42f, 70f];
    public float[] BossSpawn { get; set; } = [92f, 70f];
    public List<BossObstacleSpec> Obstacles { get; set; } = new();
}

public sealed class BossFogRingSpec
{
    public float CenterX { get; set; } = 70f;
    public float CenterY { get; set; } = 70f;
    public float StartRadius { get; set; } = 35f;
    public float EndRadius { get; set; } = 22f;
    public int TickDamage { get; set; } = 45;
    public int TickIntervalMs { get; set; } = 600;
    public string Element { get; set; } = "Cold";
}

public sealed class BossPhaseSpec
{
    public int PhaseIndex { get; set; } = 1;
    public string Name { get; set; } = "";
    public float TriggerHpPct { get; set; } = 100f;
    public int TransitionInvulnMs { get; set; }
    public bool FullHealOnEnter { get; set; }
    public int UntargetableDurationMs { get; set; }
    public float SpeedMultiplier { get; set; } = 1f;
    public float DamageMultiplier { get; set; } = 1f;
    public float CooldownMultiplier { get; set; } = 1f;
    public BossFogRingSpec? FogRing { get; set; }
}

public sealed class BossSkillModuleSpec
{
    public string Id { get; set; } = "";
    public string SecondaryId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Kind { get; set; } = "ActionCircle";
    public string Element { get; set; } = "Physical";
    public int Damage { get; set; } = 100;
    public int CooldownMs { get; set; } = 5000;
    public int InitialDelayMs { get; set; } = 1500;
    public int Weight { get; set; } = 2;
    public float MinRange { get; set; }
    public float MaxRange { get; set; } = 65f;
    public float StartupMs { get; set; } = 800f;
    public float ActiveMs { get; set; } = 260f;
    public float RecoveryMs { get; set; } = 450f;
    public float Range { get; set; } = 26f;
    public float WidthOrRadius { get; set; } = 10f;
    public float HalfAngleDeg { get; set; } = 45f;
    public bool IsChargeDash { get; set; }
    public float ChargeSpeed { get; set; } = 36f;
    public float FollowupSweepRadius { get; set; }
    public int FollowupSweepDamage { get; set; }
    public bool TeleportNearPlayer { get; set; }
    public bool LeapToDest { get; set; }
    public bool UnavoidableByIframe { get; set; }
    public bool DodgeIframeAvoidable { get; set; } = true;
    public float TrackUntilRatio { get; set; }
    public float CullBelowHpPct { get; set; }
    public int BurstCount { get; set; } = 1;
    public int BurstStaggerMs { get; set; }
    public float RadiusStepPerBurst { get; set; }
    public bool VWallPattern { get; set; }
    public float ProjectileSpeed { get; set; }
    public float ProjectileHitRadius { get; set; } = 2.8f;
    public int PoolDurationMs { get; set; }
    public int PoolTickIntervalMs { get; set; }
    public int PoolTickDamage { get; set; }
    public float SlowMultiplier { get; set; } = 1f;
    public float? VisualScaleOverride { get; set; }
    public bool UseDynamicEffectId { get; set; }
    public string EffectMetadata { get; set; } = "";
    public string ApparitionMetadata { get; set; } = "";
    public string AddMetadata { get; set; } = "";
    public int AddHp { get; set; } = 140;
    public int AddCount { get; set; } = 2;
    public int AddMaxAlive { get; set; } = 3;
    public float AddMoveSpeed { get; set; } = 7f;
    public int AddMeleeDamage { get; set; } = 20;
    public int AddPulseDamage { get; set; }
    public int AddPulseIntervalMs { get; set; } = 1500;
    public float AddExplodeTriggerDist { get; set; }
    public float AddExplodeRadius { get; set; } = 9f;
    public int AddExplodeDamage { get; set; }
    public bool GrantFlaskOnKill { get; set; }
    public string CurseMode { get; set; } = ""; // StandStill | KeepMoving
    public int CurseWarnMs { get; set; } = 1000;
    public int CurseActiveMs { get; set; } = 1400;
    public float CurseMoveThresholdCells { get; set; } = 4.5f;
    public bool IndependentOfBossAction { get; set; }
    public int[] PhaseFilter { get; set; } = [1, 2];
}

public sealed class BossArenaModule
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string NameZh { get; set; } = "";
    public string AreaCode { get; set; } = "G1_8";
    public uint AreaHash { get; set; } = 0xB0550001u;
    public int Act { get; set; } = 1;
    public int RecommendedLevel { get; set; } = 9;
    public string StrategyProfileId { get; set; } = "";
    public string Metadata { get; set; } = "";
    public string P2Metadata { get; set; } = "";
    public string Pattern { get; set; } = "";
    public int HpMax { get; set; } = 1600;
    public float MoveSpeed { get; set; } = 6.5f;
    public float StrafeSpeed { get; set; } = 4.5f;
    public int MeleeDamage { get; set; } = 45;
    public int MeleeIntervalMs { get; set; } = 1100;
    public float MeleeRange { get; set; } = 8.0f;
    public string MeleeElement { get; set; } = "Physical";
    public int TimeoutMs { get; set; } = 60000;
    public BossResistsSpec Resists { get; set; } = new();
    public BossArenaLayoutSpec Arena { get; set; } = new();
    public List<BossPhaseSpec> Phases { get; set; } = new();
    public List<BossSkillModuleSpec> Skills { get; set; } = new();
}

// ════════════════════════════════════════════════════════════════════════════
// Training & Strategy Learning Reports
// ════════════════════════════════════════════════════════════════════════════

public sealed record BossTrainOptions(
    string BossSelector = "all",
    string ClassName = "witch",
    int Level = 0, // 0 = use boss recommended level
    int Runs = 10,
    bool Learn = false,
    int BaseSeed = 42001,
    string? OutJsonPath = null,
    string? CustomModulesPath = null);

public sealed record TacticalParamSet(
    float PreferredMinRange,
    float PreferredMaxRange,
    float HazardMarginBonus,
    int OrbitIntervalMs,
    bool PrioritizeAdds,
    float KiteHpPct = 54f)
{
    public string CompactKey => $"min={PreferredMinRange:F0},max={PreferredMaxRange:F0},hm={HazardMarginBonus:F1},orb={OrbitIntervalMs},adds={(PrioritizeAdds ? 1 : 0)}";

    public BossTacticalProfile ApplyTo(BossTacticalProfile baseline) => baseline with
    {
        PreferredMinRange = PreferredMinRange,
        PreferredMaxRange = PreferredMaxRange,
        HazardMarginBonus = HazardMarginBonus,
        OrbitIntervalMs = OrbitIntervalMs,
        PrioritizeAdds = PrioritizeAdds,
        KiteHpPct = KiteHpPct,
    };

    public static TacticalParamSet FromProfile(BossTacticalProfile p) => new(
        p.PreferredMinRange, p.PreferredMaxRange, p.HazardMarginBonus,
        p.OrbitIntervalMs, p.PrioritizeAdds, p.KiteHpPct);
}

public sealed record BossSkillTelemetrySummary(
    string SkillId,
    int Triggers,
    int Hits,
    double HitRatePct,
    int TotalMitigatedDamage,
    int FatalKills);

public sealed record SingleBossRunResult(
    string BossId,
    int Seed,
    bool Won,
    bool PlayerDied,
    bool TimedOut,
    long VirtualMs,
    long RealWallMs,
    double MinPlayerHpPct,
    double EndBossHpPct,
    int DodgeRolls,
    int AttacksDispatched,
    int PlayerDirectDamage,
    int MinionDamage,
    int ComboBonusDamage,
    string FatalSkillId,
    string FatalEventDetail,
    IReadOnlyDictionary<string, int> SkillTriggers,
    IReadOnlyDictionary<string, int> SkillHits,
    IReadOnlyDictionary<string, int> SkillDamage);

public sealed record CandidateEvaluationReport(
    string Label,
    TacticalParamSet Params,
    int Runs,
    int Wins,
    int Deaths,
    int Timeouts,
    double WinRatePct,
    double DeathRatePct,
    double AvgKillTimeSec,
    double AvgVirtualTimeSec,
    double AvgMinHpPct,
    double AvgEndBossHpPct,
    double AvgSkillHitsTaken,
    double AvgDodgeRolls,
    double FitnessScore,
    long TotalVirtualMs,
    long TotalRealWallMs,
    IReadOnlyList<BossSkillTelemetrySummary> PerSkillTelemetry,
    IReadOnlyDictionary<string, int> DeathCauses);

public sealed record BossTrainingSummary(
    string BossId,
    string BossName,
    string BossNameZh,
    string AreaCode,
    string PlayerClass,
    int PlayerLevel,
    int PlayerHpMax,
    int PlayerEsMax,
    string PlayerResistsSummary,
    string BossResistsSummary,
    string BaselineStrategyProfileId,
    CandidateEvaluationReport Baseline,
    CandidateEvaluationReport? LearnedBest,
    int CandidatesEvaluated,
    int TotalSimulationsRun,
    long TotalVirtualMs,
    long TotalRealWallMs,
    double SpeedupFactor,
    IReadOnlyList<string> ParameterDiffs,
    string RecommendationSummary);

public sealed record BossArenaTrainingReport(
    string GeneratedAtUtc,
    BossTrainOptions Options,
    int TotalSimulationsRun,
    long TotalVirtualMs,
    long TotalRealWallMs,
    double OverallSpeedupFactor,
    IReadOnlyList<BossTrainingSummary> Bosses);

/// <summary>
/// Offline 1000x-speed PoE2 Boss Training Arena &amp; Automated Strategy Learning Lab.
/// Reuses our REAL combat stack (<see cref="UnifiedCombatService"/>, <see cref="TacticalPositioningEngine"/>,
/// <see cref="WorldModel"/>, <see cref="BossStrategyRegistry"/>, <see cref="StrictCombatSimulator"/>,
/// <see cref="SimulatedCharacterFactory"/>) against data-driven Boss arena &amp; skill modules.
/// </summary>
public static class BossArenaTrainingLab
{
    private const uint BossEntityId = 1001;
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    public static BossArenaModuleCatalog LoadCatalog(string? customPath = null)
    {
        if (!string.IsNullOrWhiteSpace(customPath))
        {
            var raw = File.ReadAllText(customPath, Encoding.UTF8);
            var ext = JsonSerializer.Deserialize<BossArenaModuleCatalog>(raw, JsonOpts)
                ?? throw new InvalidDataException($"Failed to parse boss modules JSON: {customPath}");
            return ext;
        }

        using var stream = typeof(BossArenaTrainingLab).Assembly.GetManifestResourceStream("Simulation.boss_arena_modules.json")
            ?? throw new InvalidDataException("Missing embedded resource 'Simulation.boss_arena_modules.json'.");
        var catalog = JsonSerializer.Deserialize<BossArenaModuleCatalog>(stream, JsonOpts)
            ?? throw new InvalidDataException("Failed to deserialize embedded 'Simulation.boss_arena_modules.json'.");
        if (catalog.Bosses.Count == 0)
            throw new InvalidDataException("Embedded boss_arena_modules.json contains zero boss modules.");
        return catalog;
    }

    public static IReadOnlyList<BossArenaModule> SelectBosses(BossArenaModuleCatalog catalog, string selector)
    {
        var norm = (selector ?? "all").Trim();
        if (string.IsNullOrEmpty(norm) || norm.Equals("all", StringComparison.OrdinalIgnoreCase))
            return catalog.Bosses;

        var tokens = norm.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var selected = new List<BossArenaModule>();
        foreach (var tok in tokens)
        {
            var match = catalog.Bosses.FirstOrDefault(b =>
                b.Id.Equals(tok, StringComparison.OrdinalIgnoreCase)
                || b.Name.Contains(tok, StringComparison.OrdinalIgnoreCase)
                || b.Pattern.Contains(tok, StringComparison.OrdinalIgnoreCase)
                || b.AreaCode.Equals(tok, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                var known = string.Join(", ", catalog.Bosses.Select(b => b.Id));
                throw new ArgumentException($"Unknown boss module '{tok}'. Available bosses: {known}");
            }
            if (!selected.Contains(match))
                selected.Add(match);
        }
        return selected;
    }

    public static BossArenaTrainingReport Run(BossTrainOptions options, Action<string>? progressLog = null)
    {
        var catalog = LoadCatalog(options.CustomModulesPath);
        var bosses = SelectBosses(catalog, options.BossSelector);
        var runs = Math.Clamp(options.Runs, 1, 100);

        var tempDir = Path.Combine(Path.GetTempPath(), $"poe2_boss_lab_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        int workerSeq = 0;
        using var workerHubs = new ThreadLocal<CombatConfigHub>(() =>
        {
            var id = Interlocked.Increment(ref workerSeq);
            return CombatConfigHub.CreateIsolated(Path.Combine(tempDir, $"hub_{id}"));
        }, trackAllValues: false);
        try
        {
            var sharedBuilds = workerHubs.Value!.Builds;
            var totalSw = Stopwatch.StartNew();
            var summaries = new List<BossTrainingSummary>(bosses.Count);
            int totalSims = 0;
            long totalVirtualMs = 0;

            foreach (var boss in bosses)
            {
                var level = options.Level > 0 ? options.Level : boss.RecommendedLevel;
                var summary = TrainSingleBoss(
                    () => workerHubs.Value!,
                    sharedBuilds,
                    boss,
                    options.ClassName,
                    level,
                    runs,
                    options.Learn,
                    options.BaseSeed,
                    progressLog);
                summaries.Add(summary);
                totalSims += summary.TotalSimulationsRun;
                totalVirtualMs += summary.TotalVirtualMs;
            }

            totalSw.Stop();
            var totalRealWallMs = Math.Max(1L, totalSw.ElapsedMilliseconds);
            var speedup = Math.Round((double)totalVirtualMs / totalRealWallMs, 1);
            var report = new BossArenaTrainingReport(
                GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
                Options: options,
                TotalSimulationsRun: totalSims,
                TotalVirtualMs: totalVirtualMs,
                TotalRealWallMs: totalRealWallMs,
                OverallSpeedupFactor: speedup,
                Bosses: summaries);

            if (!string.IsNullOrWhiteSpace(options.OutJsonPath))
            {
                var fullPath = Path.GetFullPath(options.OutJsonPath);
                var dir = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(fullPath, JsonSerializer.Serialize(report, JsonOpts), Encoding.UTF8);
            }

            return report;
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    public static string FormatSummaryTable(BossArenaTrainingReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("========================================================================================================================");
        sb.AppendLine($"PoE2 Boss Arena Training Lab | Class={report.Options.ClassName} | Lv={(report.Options.Level > 0 ? report.Options.Level.ToString(CultureInfo.InvariantCulture) : "Auto")} | Runs={report.Options.Runs} | Learn={report.Options.Learn}");
        sb.AppendLine($"Simulations={report.TotalSimulationsRun} | VirtualTime={report.TotalVirtualMs / 1000.0:F1}s | WallTime={report.TotalRealWallMs}ms | Speedup={report.OverallSpeedupFactor:F1}x");
        sb.AppendLine("========================================================================================================================");
        sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
            "{0,-14} | {1,-4} | {2,-15} | {3,-15} | {4,-12} | {5,-10} | {6,-26} | {7}",
            "Boss", "Lv", "Base Win/HP/s", "Best Win/HP/s", "Hits B->L", "Speedup", "Top Lethal/Hit Skills", "Learned Strategy Diff"));
        sb.AppendLine(new string('-', 120));

        foreach (var b in report.Bosses)
        {
            var baseCol = $"{b.Baseline.WinRatePct:F0}%/{b.Baseline.AvgMinHpPct:F0}%/{(b.Baseline.AvgKillTimeSec > 0 ? $"{b.Baseline.AvgKillTimeSec:F1}s" : "—")}";
            var best = b.LearnedBest ?? b.Baseline;
            var bestCol = b.LearnedBest is not null
                ? $"{best.WinRatePct:F0}%/{best.AvgMinHpPct:F0}%/{(best.AvgKillTimeSec > 0 ? $"{best.AvgKillTimeSec:F1}s" : "—")}"
                : "(baseline only)";
            var hitsCol = b.LearnedBest is not null
                ? $"{b.Baseline.AvgSkillHitsTaken:F1}->{best.AvgSkillHitsTaken:F1}"
                : $"{b.Baseline.AvgSkillHitsTaken:F1}";

            var topSkills = b.Baseline.PerSkillTelemetry
                .OrderByDescending(s => s.FatalKills)
                .ThenByDescending(s => s.TotalMitigatedDamage)
                .Take(2)
                .Select(s => s.FatalKills > 0 ? $"{s.SkillId}({s.Hits}h,{s.FatalKills}k)" : $"{s.SkillId}({s.Hits}h)")
                .ToArray();
            var topSkillStr = topSkills.Length > 0 ? string.Join(", ", topSkills) : "none";
            if (topSkillStr.Length > 26) topSkillStr = topSkillStr[..25] + "…";

            var diffStr = b.ParameterDiffs.Count > 0 ? string.Join("; ", b.ParameterDiffs) : "baseline optimal";
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "{0,-14} | {1,-4} | {2,-15} | {3,-15} | {4,-12} | {5,-10} | {6,-26} | {7}",
                b.BossId, b.PlayerLevel, baseCol, bestCol, hitsCol, $"{b.SpeedupFactor:F0}x", topSkillStr, diffStr));
        }

        sb.AppendLine("========================================================================================================================");
        foreach (var b in report.Bosses)
        {
            sb.AppendLine($"[{b.BossId}] {b.BossName} ({b.BossNameZh}, {b.AreaCode}) | BossRes=[{b.BossResistsSummary}] | Dummy=[{b.PlayerClass} Lv{b.PlayerLevel}, HP={b.PlayerHpMax}, ES={b.PlayerEsMax}, {b.PlayerResistsSummary}]");
            sb.AppendLine($"  Baseline ({b.BaselineStrategyProfileId}): {b.Baseline.Params.CompactKey} => Win={b.Baseline.WinRatePct:F1}% ({b.Baseline.Wins}/{b.Baseline.Runs}), Death={b.Baseline.Deaths}, Timeout={b.Baseline.Timeouts}, AvgKill={b.Baseline.AvgKillTimeSec:F1}s, MinHP={b.Baseline.AvgMinHpPct:F1}%, AvgHits={b.Baseline.AvgSkillHitsTaken:F1}");
            if (b.LearnedBest is { } lb)
            {
                sb.AppendLine($"  Learned  ({b.CandidatesEvaluated} cands): {lb.Params.CompactKey} => Win={lb.WinRatePct:F1}% ({lb.Wins}/{lb.Runs}), Death={lb.Deaths}, Timeout={lb.Timeouts}, AvgKill={lb.AvgKillTimeSec:F1}s, MinHP={lb.AvgMinHpPct:F1}%, AvgHits={lb.AvgSkillHitsTaken:F1}");
            }
            var skillDetails = b.Baseline.PerSkillTelemetry
                .Where(s => s.Triggers > 0 || s.Hits > 0)
                .OrderByDescending(s => s.FatalKills)
                .ThenByDescending(s => s.TotalMitigatedDamage)
                .ThenByDescending(s => s.Hits)
                .Select(s => s.Triggers > 0
                    ? $"{s.SkillId}: {s.Hits}/{s.Triggers} ({s.HitRatePct:F0}%, dmg={s.TotalMitigatedDamage}, kills={s.FatalKills})"
                    : $"{s.SkillId}: {s.Hits} hits (dmg={s.TotalMitigatedDamage}, kills={s.FatalKills})");
            sb.AppendLine($"  Base Skill Telemetry: {string.Join(" | ", skillDetails)}");
            if (b.LearnedBest is { } lb2)
            {
                var learnedSkills = lb2.PerSkillTelemetry
                    .Where(s => s.Triggers > 0 || s.Hits > 0)
                    .OrderByDescending(s => s.FatalKills)
                    .ThenByDescending(s => s.TotalMitigatedDamage)
                    .ThenByDescending(s => s.Hits)
                    .Select(s => s.Triggers > 0
                        ? $"{s.SkillId}: {s.Hits}/{s.Triggers} ({s.HitRatePct:F0}%, dmg={s.TotalMitigatedDamage}, kills={s.FatalKills})"
                        : $"{s.SkillId}: {s.Hits} hits (dmg={s.TotalMitigatedDamage}, kills={s.FatalKills})");
                sb.AppendLine($"  Best Skill Telemetry: {string.Join(" | ", learnedSkills)}");
            }
            sb.AppendLine($"  Recommendation: {b.RecommendationSummary}");
        }
        return sb.ToString();
    }

    // ════════════════════════════════════════════════════════════════════════
    // Core Per-Boss Training & Automated Strategy Parameter Learner
    // ════════════════════════════════════════════════════════════════════════

    private static BossTrainingSummary TrainSingleBoss(
        Func<CombatConfigHub> getWorkerHub,
        BuildProfileRegistry builds,
        BossArenaModule boss,
        string className,
        int level,
        int runs,
        bool learn,
        int baseSeed,
        Action<string>? progressLog)
    {
        var bossSw = Stopwatch.StartNew();
        var walkable = BuildArenaWalkable(boss.Arena);
        var dummy = BuildDummyPlayer(builds, className, level);
        var baselineProfile = BossStrategyRegistry.Match(boss.Metadata, boss.AreaCode);
        var baselineParams = TacticalParamSet.FromProfile(baselineProfile);
        var seeds = Enumerable.Range(0, runs).Select(i => baseSeed + (boss.AreaHash.GetHashCode() & 0xFFF) + i * 17).ToArray();

        int totalSims = 0;
        long totalVirt = 0;

        List<CandidateEvaluationReport> EvalBatch(IReadOnlyList<(string Label, TacticalParamSet Params)> batch, int[] evalSeeds)
        {
            var reports = EvaluateCandidatesParallel(getWorkerHub, boss, walkable, dummy, baselineProfile, batch, evalSeeds);
            for (int i = 0; i < reports.Count; i++)
            {
                totalSims += reports[i].Runs;
                totalVirt += reports[i].TotalVirtualMs;
            }
            return reports;
        }

        progressLog?.Invoke($"[BOSS-LAB] Evaluating baseline for {boss.Id} ({boss.NameZh}, Lv{level} {dummy.ClassName}, {runs} seeds)...");
        var baselineEval = EvalBatch([("baseline", baselineParams)], seeds)[0];

        CandidateEvaluationReport? learnedBest = null;
        int candidatesEvaluated = 1;

        if (learn)
        {
            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { baselineParams.CompactKey };
            var screenSeeds = seeds.Length > 4 ? seeds[..4] : seeds;

            // Stage 1: Orthogonal coarse sweep + direct baseline axis probes in parallel
            var coarseBatch = new List<(string Label, TacticalParamSet Params)>();
            foreach (var cand in BuildCoarseCandidateGrid(baselineParams))
            {
                if (seenKeys.Add(cand.CompactKey))
                    coarseBatch.Add(($"s1:{cand.CompactKey}", cand));
            }

            var stage1Reports = EvalBatch(coarseBatch, screenSeeds);
            candidatesEvaluated += stage1Reports.Count;

            var stage1Ranked = new List<(TacticalParamSet Params, double Score)>
            {
                (baselineParams, baselineEval.FitnessScore),
            };
            foreach (var r in stage1Reports)
                stage1Ranked.Add((r.Params, r.FitnessScore));

            var topStage1 = stage1Ranked
                .OrderByDescending(x => x.Score)
                .ThenBy(x => x.Params.CompactKey, StringComparer.Ordinal)
                .Take(4)
                .ToList();

            // Promote top Stage-1 candidates to ALL seeds in parallel for apples-to-apples ranking
            var fullEvaluated = new Dictionary<string, CandidateEvaluationReport>(StringComparer.OrdinalIgnoreCase)
            {
                [baselineParams.CompactKey] = baselineEval,
            };

            var promoBatch = new List<(string Label, TacticalParamSet Params)>();
            foreach (var t in topStage1)
            {
                if (!fullEvaluated.ContainsKey(t.Params.CompactKey))
                    promoBatch.Add(($"s1_full:{t.Params.CompactKey}", t.Params));
            }
            if (promoBatch.Count > 0)
            {
                foreach (var full in EvalBatch(promoBatch, seeds))
                    fullEvaluated[full.Params.CompactKey] = full;
            }

            // Stage 2: Parallel coordinate descent refinement around the best full-seed candidate
            var currentBest = fullEvaluated.Values
                .OrderByDescending(e => e.FitnessScore)
                .ThenBy(e => e.Params.CompactKey, StringComparer.Ordinal)
                .First();
            var stage2Batch = new List<(string Label, TacticalParamSet Params)>();
            foreach (var nb in BuildCoordinateNeighbors(currentBest.Params))
            {
                if (!fullEvaluated.ContainsKey(nb.CompactKey) && stage2Batch.All(x => !x.Params.CompactKey.Equals(nb.CompactKey, StringComparison.OrdinalIgnoreCase)))
                    stage2Batch.Add(($"s2:{nb.CompactKey}", nb));
            }
            if (stage2Batch.Count > 0)
            {
                var s2Reports = EvalBatch(stage2Batch, seeds);
                candidatesEvaluated += s2Reports.Count;
                foreach (var r in s2Reports)
                    fullEvaluated[r.Params.CompactKey] = r;
            }

            // Stage 2b: Polish check — if best candidate changed PrioritizeAdds, verify reverting PrioritizeAdds alone doesn't match/beat it
            var prePolishBest = fullEvaluated.Values
                .OrderByDescending(e => e.FitnessScore)
                .ThenBy(e => e.Params.CompactKey, StringComparer.Ordinal)
                .First();
            if (prePolishBest.Params.PrioritizeAdds != baselineParams.PrioritizeAdds)
            {
                var altAdds = prePolishBest.Params with { PrioritizeAdds = baselineParams.PrioritizeAdds };
                if (!fullEvaluated.ContainsKey(altAdds.CompactKey))
                {
                    var altRep = EvalBatch([($"s2_adds:{altAdds.CompactKey}", altAdds)], seeds)[0];
                    candidatesEvaluated++;
                    fullEvaluated[altAdds.CompactKey] = altRep;
                }
            }

            learnedBest = fullEvaluated.Values
                .OrderByDescending(e => e.FitnessScore)
                .ThenBy(e => e.Params.PrioritizeAdds == baselineParams.PrioritizeAdds ? 0 : 1)
                .ThenBy(e => e.Params.CompactKey, StringComparer.Ordinal)
                .First();
            progressLog?.Invoke($"[BOSS-LAB] {boss.Id} done: baseWin={baselineEval.WinRatePct:F0}% (minHP={baselineEval.AvgMinHpPct:F0}%) -> bestWin={learnedBest.WinRatePct:F0}% (minHP={learnedBest.AvgMinHpPct:F0}%, {learnedBest.Params.CompactKey})");
        }

        bossSw.Stop();
        var totalWall = Math.Max(1L, bossSw.ElapsedMilliseconds);

        var diffs = new List<string>();
        var finalParams = learnedBest?.Params ?? baselineParams;
        if (MathF.Abs(finalParams.PreferredMinRange - baselineParams.PreferredMinRange) >= 0.5f)
            diffs.Add($"PreferredMinRange:{baselineParams.PreferredMinRange:F0}->{finalParams.PreferredMinRange:F0}");
        if (MathF.Abs(finalParams.PreferredMaxRange - baselineParams.PreferredMaxRange) >= 0.5f)
            diffs.Add($"PreferredMaxRange:{baselineParams.PreferredMaxRange:F0}->{finalParams.PreferredMaxRange:F0}");
        if (MathF.Abs(finalParams.HazardMarginBonus - baselineParams.HazardMarginBonus) >= 0.25f)
            diffs.Add($"HazardMarginBonus:{baselineParams.HazardMarginBonus:F1}->{finalParams.HazardMarginBonus:F1}");
        if (finalParams.OrbitIntervalMs != baselineParams.OrbitIntervalMs)
            diffs.Add($"OrbitIntervalMs:{baselineParams.OrbitIntervalMs}->{finalParams.OrbitIntervalMs}");
        if (finalParams.PrioritizeAdds != baselineParams.PrioritizeAdds)
            diffs.Add($"PrioritizeAdds:{baselineParams.PrioritizeAdds}->{finalParams.PrioritizeAdds}");

        var recText = BuildRecommendationText(boss, baselineEval, learnedBest, diffs);
        var speedup = Math.Round((double)totalVirt / totalWall, 1);

        return new BossTrainingSummary(
            BossId: boss.Id,
            BossName: boss.Name,
            BossNameZh: boss.NameZh,
            AreaCode: boss.AreaCode,
            PlayerClass: dummy.ClassName,
            PlayerLevel: dummy.Level,
            PlayerHpMax: dummy.HpMax,
            PlayerEsMax: dummy.EsMax,
            PlayerResistsSummary: $"F{dummy.FireRes}/C{dummy.ColdRes}/L{dummy.LightningRes}/Ch{dummy.ChaosRes}%",
            BossResistsSummary: $"F{boss.Resists.Fire}/C{boss.Resists.Cold}/L{boss.Resists.Lightning}/Ch{boss.Resists.Chaos}%",
            BaselineStrategyProfileId: baselineProfile.Id,
            Baseline: baselineEval,
            LearnedBest: learnedBest,
            CandidatesEvaluated: candidatesEvaluated,
            TotalSimulationsRun: totalSims,
            TotalVirtualMs: totalVirt,
            TotalRealWallMs: totalWall,
            SpeedupFactor: speedup,
            ParameterDiffs: diffs,
            RecommendationSummary: recText);
    }

    private static List<TacticalParamSet> BuildCoarseCandidateGrid(TacticalParamSet baseline)
    {
        // Structured orthogonal sweep + direct single-axis baseline probes
        return
        [
            baseline with { PrioritizeAdds = !baseline.PrioritizeAdds },
            baseline with { HazardMarginBonus = Math.Clamp(baseline.HazardMarginBonus + 2.5f, 4.0f, 9.5f) },
            baseline with { OrbitIntervalMs = baseline.OrbitIntervalMs > 1200 ? 900 : 2200 },
            new(16f, 30f, 7.5f, 950,  true,  baseline.KiteHpPct),
            new(16f, 34f, 5.5f, 1100, false, baseline.KiteHpPct),
            new(18f, 34f, 8.5f, 900,  true,  baseline.KiteHpPct),
            new(18f, 38f, 6.5f, 900,  false, baseline.KiteHpPct),
            new(20f, 36f, 8.5f, 1000, false, baseline.KiteHpPct),
            new(20f, 40f, 5.0f, 1800, true,  baseline.KiteHpPct),
            new(20f, 42f, 8.0f, 1100, false, baseline.KiteHpPct),
            new(20f, 44f, 9.5f, 950,  true,  baseline.KiteHpPct),
            new(22f, 38f, 7.5f, 1100, true,  baseline.KiteHpPct),
            new(22f, 44f, 7.0f, 2200, false, baseline.KiteHpPct),
            new(24f, 42f, 8.5f, 1000, false, baseline.KiteHpPct),
            new(24f, 46f, 9.0f, 1400, true,  baseline.KiteHpPct),
            new(24f, 48f, 6.0f, 2600, false, baseline.KiteHpPct),
            new(26f, 46f, 9.0f, 950,  true,  baseline.KiteHpPct),
            new(28f, 48f, 8.0f, 1300, false, baseline.KiteHpPct),
            new(28f, 52f, 9.5f, 1900, true,  baseline.KiteHpPct),
        ];
    }

    private static List<TacticalParamSet> BuildCoordinateNeighbors(TacticalParamSet center)
    {
        var list = new List<TacticalParamSet>();
        float[] minDeltas = [-4f, 4f];
        float[] maxDeltas = [-6f, 6f];
        float[] hmDeltas = [-1.5f, 1.5f];
        int[] orbitChoices = [800, 1100, 1600, 2400];

        foreach (var dm in minDeltas)
        {
            var nm = Math.Clamp(center.PreferredMinRange + dm, 14f, 32f);
            var nx = MathF.Max(center.PreferredMaxRange, nm + 12f);
            list.Add(center with { PreferredMinRange = nm, PreferredMaxRange = nx });
        }
        foreach (var dx in maxDeltas)
        {
            var nx = Math.Clamp(center.PreferredMaxRange + dx, MathF.Max(28f, center.PreferredMinRange + 12f), 54f);
            list.Add(center with { PreferredMaxRange = nx });
        }
        foreach (var dh in hmDeltas)
        {
            var nh = Math.Clamp(center.HazardMarginBonus + dh, 4.0f, 9.5f);
            list.Add(center with { HazardMarginBonus = nh });
        }
        foreach (var orb in orbitChoices)
        {
            if (orb != center.OrbitIntervalMs)
                list.Add(center with { OrbitIntervalMs = orb });
        }
        list.Add(center with { PrioritizeAdds = !center.PrioritizeAdds });
        return list;
    }

    private static List<CandidateEvaluationReport> EvaluateCandidatesParallel(
        Func<CombatConfigHub> getWorkerHub,
        BossArenaModule boss,
        byte[] walkable,
        DummyPlayerBuild dummy,
        BossTacticalProfile baselineProfile,
        IReadOnlyList<(string Label, TacticalParamSet Params)> candidates,
        int[] seeds)
    {
        if (candidates.Count == 0) return [];
        int candCount = candidates.Count;
        int seedCount = seeds.Length;
        var resultsMatrix = new SingleBossRunResult[candCount][];
        var profiles = new BossTacticalProfile[candCount];
        for (int c = 0; c < candCount; c++)
        {
            resultsMatrix[c] = new SingleBossRunResult[seedCount];
            profiles[c] = candidates[c].Params.ApplyTo(baselineProfile);
        }

        int totalTasks = candCount * seedCount;
        Parallel.For(0, totalTasks, taskIdx =>
        {
            int c = taskIdx / seedCount;
            int s = taskIdx % seedCount;
            var hub = getWorkerHub();
            hub.ClearTransientSafetyState();
            resultsMatrix[c][s] = RunSingleEncounter(hub, boss, walkable, dummy, profiles[c], seeds[s]);
        });

        var reports = new List<CandidateEvaluationReport>(candCount);
        for (int c = 0; c < candCount; c++)
            reports.Add(AggregateCandidateReport(candidates[c].Label, candidates[c].Params, resultsMatrix[c]));
        return reports;
    }

    private static CandidateEvaluationReport AggregateCandidateReport(
        string label,
        TacticalParamSet paramSet,
        IReadOnlyList<SingleBossRunResult> runResults)
    {
        var totalTriggers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var totalHits = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var totalDmg = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var fatalKills = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var deathCauses = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < runResults.Count; i++)
        {
            var res = runResults[i];
            foreach (var (sk, cnt) in res.SkillTriggers)
                totalTriggers[sk] = totalTriggers.GetValueOrDefault(sk) + cnt;
            foreach (var (sk, cnt) in res.SkillHits)
                totalHits[sk] = totalHits.GetValueOrDefault(sk) + cnt;
            foreach (var (sk, dmg) in res.SkillDamage)
                totalDmg[sk] = totalDmg.GetValueOrDefault(sk) + dmg;

            if (res.PlayerDied)
            {
                var fatalKey = string.IsNullOrWhiteSpace(res.FatalSkillId) ? "Unknown" : res.FatalSkillId;
                fatalKills[fatalKey] = fatalKills.GetValueOrDefault(fatalKey) + 1;
                deathCauses[fatalKey] = deathCauses.GetValueOrDefault(fatalKey) + 1;
            }
        }

        int n = runResults.Count;
        int wins = runResults.Count(r => r.Won);
        int deaths = runResults.Count(r => r.PlayerDied);
        int timeouts = runResults.Count(r => r.TimedOut);
        double winRate = n > 0 ? wins * 100.0 / n : 0.0;
        double deathRate = n > 0 ? deaths * 100.0 / n : 0.0;
        var winTimes = runResults.Where(r => r.Won).Select(r => r.VirtualMs / 1000.0).ToList();
        double avgKillSec = winTimes.Count > 0 ? winTimes.Average() : 0.0;
        double avgVirtSec = n > 0 ? runResults.Average(r => r.VirtualMs / 1000.0) : 0.0;
        double avgMinHp = n > 0 ? runResults.Average(r => r.MinPlayerHpPct) : 0.0;
        double avgEndBossHp = n > 0 ? runResults.Average(r => r.EndBossHpPct) : 100.0;
        double avgHits = n > 0 ? runResults.Average(r => (double)r.SkillHits.Values.Sum()) : 0.0;
        double avgRolls = n > 0 ? runResults.Average(r => (double)r.DodgeRolls) : 0.0;

        // Multi-objective fitness: WinRate >> ZeroDeaths > LowEndBossHp > MinHpFloor > LowSkillHits > KillSpeed
        double fitness =
            (winRate * 10.0)
            - (deathRate * 5.5)
            - (avgEndBossHp * 1.4)
            + (avgMinHp * 2.2)
            - (avgHits * 14.0)
            - (avgKillSec > 0 ? avgKillSec * 1.1 : avgVirtSec * 0.6);

        var allSkills = totalTriggers.Keys
            .Union(totalHits.Keys, StringComparer.OrdinalIgnoreCase)
            .Union(fatalKills.Keys, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(k => fatalKills.GetValueOrDefault(k))
            .ThenByDescending(k => totalHits.GetValueOrDefault(k))
            .ThenBy(k => k, StringComparer.OrdinalIgnoreCase)
            .Select(sk =>
            {
                int tr = totalTriggers.GetValueOrDefault(sk);
                int hi = totalHits.GetValueOrDefault(sk);
                return new BossSkillTelemetrySummary(
                    SkillId: sk,
                    Triggers: tr,
                    Hits: hi,
                    HitRatePct: tr > 0 ? Math.Round(hi * 100.0 / tr, 1) : (hi > 0 ? 100.0 : 0.0),
                    TotalMitigatedDamage: totalDmg.GetValueOrDefault(sk),
                    FatalKills: fatalKills.GetValueOrDefault(sk));
            })
            .ToList();

        return new CandidateEvaluationReport(
            Label: label,
            Params: paramSet,
            Runs: n,
            Wins: wins,
            Deaths: deaths,
            Timeouts: timeouts,
            WinRatePct: Math.Round(winRate, 1),
            DeathRatePct: Math.Round(deathRate, 1),
            AvgKillTimeSec: Math.Round(avgKillSec, 2),
            AvgVirtualTimeSec: Math.Round(avgVirtSec, 2),
            AvgMinHpPct: Math.Round(avgMinHp, 1),
            AvgEndBossHpPct: Math.Round(avgEndBossHp, 1),
            AvgSkillHitsTaken: Math.Round(avgHits, 2),
            AvgDodgeRolls: Math.Round(avgRolls, 1),
            FitnessScore: Math.Round(fitness, 2),
            TotalVirtualMs: runResults.Sum(r => r.VirtualMs),
            TotalRealWallMs: runResults.Sum(r => r.RealWallMs),
            PerSkillTelemetry: allSkills,
            DeathCauses: deathCauses);
    }

    private static SingleBossRunResult RunSingleEncounter(
        CombatConfigHub hub,
        BossArenaModule boss,
        byte[] walkable,
        DummyPlayerBuild dummy,
        BossTacticalProfile bossStrat,
        int seed)
    {
        var sw = Stopwatch.StartNew();
        var rng = new Random(seed);

        // Seeded jitter on player & boss spawn within safe walkable arena spots so learning generalizes across angles
        var basePx = boss.Arena.PlayerSpawn.Length >= 2 ? boss.Arena.PlayerSpawn[0] : 42f;
        var basePy = boss.Arena.PlayerSpawn.Length >= 2 ? boss.Arena.PlayerSpawn[1] : 70f;
        var baseBx = boss.Arena.BossSpawn.Length >= 2 ? boss.Arena.BossSpawn[0] : 92f;
        var baseBy = boss.Arena.BossSpawn.Length >= 2 ? boss.Arena.BossSpawn[1] : 70f;

        var spawnAngle = (float)(rng.NextDouble() * Math.PI * 2.0);
        var spawnRadius = 24f + (float)(rng.NextDouble() * 8.0);
        var cx = boss.Arena.CenterX;
        var cy = boss.Arena.CenterY;
        float px = cx + MathF.Cos(spawnAngle) * spawnRadius;
        float py = cy + MathF.Sin(spawnAngle) * spawnRadius;
        float bx = cx - MathF.Cos(spawnAngle) * MathF.Min(22f, spawnRadius * 0.85f);
        float by = cy - MathF.Sin(spawnAngle) * MathF.Min(22f, spawnRadius * 0.85f);

        if (!IsWalkableCell(walkable, boss.Arena.GridWidth, boss.Arena.GridHeight, px, py))
        {
            px = basePx;
            py = basePy;
        }
        if (!IsWalkableCell(walkable, boss.Arena.GridWidth, boss.Arena.GridHeight, bx, by))
        {
            bx = baseBx;
            by = baseBy;
        }

        var director = new BossArenaDirector(boss, BossEntityId, seed);
        var bossSpec = new StrictEnemySpec(
            Id: BossEntityId,
            Metadata: boss.Metadata,
            X: bx,
            Y: by,
            HpMax: boss.HpMax,
            IsBoss: true,
            Rarity: Poe2Live.Rarity.Unique,
            MoveSpeed: boss.MoveSpeed,
            MeleeDamage: boss.MeleeDamage,
            MeleeIntervalMs: boss.MeleeIntervalMs,
            StrafeSpeed: boss.StrafeSpeed,
            StrafePattern: SimStrafePattern.PeriodicReverse,
            StrafeReverseIntervalMs: 2600,
            FireRes: boss.Resists.Fire,
            ColdRes: boss.Resists.Cold,
            LightningRes: boss.Resists.Lightning,
            ChaosRes: boss.Resists.Chaos,
            PhysicalMitPct: boss.Resists.Physical,
            MeleeElement: boss.MeleeElement,
            MeleeRange: boss.MeleeRange);

        var simCfg = new StrictScenarioConfig(
            Name: $"BossLab_{boss.Id}_s{seed}",
            AreaCode: boss.AreaCode,
            AreaHash: boss.AreaHash,
            Seed: seed,
            GridWidth: boss.Arena.GridWidth,
            GridHeight: boss.Arena.GridHeight,
            Walkable: walkable,
            SpawnX: px,
            SpawnY: py,
            PlayerHpMax: dummy.HpMax,
            PlayerManaStart: dummy.ManaMax,
            PlayerManaMax: dummy.ManaMax,
            Enemies: [bossSpec],
            Hazards: Array.Empty<StrictHazardSpec>(),
            UseProjectileFlight: true,
            ProjectileSpeed: 64f,
            HitRadius: 3.0f,
            AttackRange: 48f,
            AttackDamage: 28,
            SkillManaCost: 8,
            DodgeRollMaxDistance: 8.5f,
            DodgeRollCooldownMs: 580,
            SkillBar: dummy.SkillBar,
            SnapshotDelayMs: 80,
            BudgetMs: boss.TimeoutMs,
            EnableComboPhysics: true,
            EnableMinionPhysics: dummy.EnableMinionPhysics,
            MinionConfig: dummy.MinionConfig,
            PlayerFireRes: dummy.FireRes,
            PlayerColdRes: dummy.ColdRes,
            PlayerLightningRes: dummy.LightningRes,
            PlayerChaosRes: dummy.ChaosRes,
            PlayerEsMax: dummy.EsMax,
            BossArenaHook: director,
            PlayerWalkSpeedCellsPerSec: 14.5f + MathF.Min(2.2f, dummy.Level * 0.12f));

        var sim = new StrictCombatSimulator(simCfg);
        using var arbiter = new InputArbiter(sim.Input, sim.Clock, maxActionsPerSecond: 100);
        var svc = new UnifiedCombatService(hub, sim.Clock);
        var session = new CombatSessionState(seed, sim.Clock);

        // Configure combat strategy profile in session (no disk writes -> 1000x+ speed!)
        var effMargin = Math.Clamp(2.5f + bossStrat.HazardMarginBonus * 0.5f, 2.5f, 7.5f);
        var sessionProfile = dummy.CreateSessionProfile(bossStrat, effMargin);
        session.SessionOverrideProfile = sessionProfile;
        session.SessionOverrideSource = CombatConfigSource.ManualOverride;
        session.SessionPluginExplicitlyCleared = true;

        var spec = new CombatEngagementSpec(
            Caller: $"boss_lab:{boss.Id}",
            IsBossEncounter: true,
            LockedTargetId: BossEntityId,
            TargetPattern: boss.Pattern,
            EngageRadius: 64f,
            AllowChase: true,
            DodgeHazards: true,
            AutoResurrect: false,
            TimeoutMs: boss.TimeoutMs,
            OverrideMinRange: bossStrat.PreferredMinRange,
            OverrideMaxRange: bossStrat.PreferredMaxRange,
            OverrideKiteHpPct: bossStrat.KiteHpPct,
            OverrideHazardMargin: effMargin,
            SearchRadius: 220f,
            OverrideBossProfile: bossStrat);

        var enc = svc.RunEncounterLoop(
            sim, arbiter, spec, session,
            dryRun: false, disableAutoFlask: false, CancellationToken.None);

        sw.Stop();
        var metrics = sim.BuildMetrics();
        bool won = metrics.TargetBossKilled && !metrics.PlayerDied;
        bool timedOut = !metrics.PlayerDied && !metrics.TargetBossKilled;

        return new SingleBossRunResult(
            BossId: boss.Id,
            Seed: seed,
            Won: won,
            PlayerDied: metrics.PlayerDied,
            TimedOut: timedOut,
            VirtualMs: metrics.TotalVirtualMs,
            RealWallMs: Math.Max(1, sw.ElapsedMilliseconds),
            MinPlayerHpPct: Math.Min(enc.MinPlayerHpPct, sim.MinPlayerHpPct),
            EndBossHpPct: won ? 0.0 : enc.EndBossHpPct,
            DodgeRolls: metrics.DodgeRolls,
            AttacksDispatched: enc.AttacksDispatched,
            PlayerDirectDamage: metrics.PlayerDirectDamageDealt,
            MinionDamage: metrics.MinionDamageDealt,
            ComboBonusDamage: metrics.ComboBonusDamage,
            FatalSkillId: director.FatalSkillId,
            FatalEventDetail: metrics.FirstFatalEvent,
            SkillTriggers: director.SnapshotTriggers(),
            SkillHits: director.SnapshotHits(),
            SkillDamage: director.SnapshotDamage());
    }

    private static string BuildRecommendationText(
        BossArenaModule boss,
        CandidateEvaluationReport baseline,
        CandidateEvaluationReport? learned,
        List<string> diffs)
    {
        var topThreat = baseline.PerSkillTelemetry
            .OrderByDescending(s => s.FatalKills)
            .ThenByDescending(s => s.TotalMitigatedDamage)
            .FirstOrDefault();
        var threatText = topThreat is not null
            ? $"Top threat={topThreat.SkillId} ({topThreat.Hits} hits, {topThreat.FatalKills} kills, {topThreat.TotalMitigatedDamage} dmg)"
            : "No lethal hits";

        if (learned is null || diffs.Count == 0)
            return $"Baseline ({baseline.WinRatePct:F0}% win, minHP={baseline.AvgMinHpPct:F0}%) already Pareto-optimal. {threatText}.";

        var winDelta = learned.WinRatePct - baseline.WinRatePct;
        var hpDelta = learned.AvgMinHpPct - baseline.AvgMinHpPct;
        var hitDelta = learned.AvgSkillHitsTaken - baseline.AvgSkillHitsTaken;
        return $"Apply [{string.Join(", ", diffs)}] => Win {winDelta:+0.0;-0.0;0.0}%, MinHP {hpDelta:+0.0;-0.0;0.0}%, AvgHits {hitDelta:+0.0;-0.0;0.0}. {threatText}.";
    }

    // ════════════════════════════════════════════════════════════════════════
    // Arena Walkability Grid Builder (PoE2 0..5 Distance-Transform Nibble)
    // ════════════════════════════════════════════════════════════════════════

    public static byte[] BuildArenaWalkable(BossArenaLayoutSpec layout)
    {
        int w = layout.GridWidth;
        int h = layout.GridHeight;
        var raw = new byte[w * h];

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                bool inside;
                if (layout.Shape.Equals("circle", StringComparison.OrdinalIgnoreCase))
                {
                    var dx = x - layout.CenterX;
                    var dy = y - layout.CenterY;
                    inside = (dx * dx + dy * dy) <= layout.Radius * layout.Radius;
                }
                else
                {
                    inside = x >= layout.RoomMinX && x <= layout.RoomMaxX && y >= layout.RoomMinY && y <= layout.RoomMaxY;
                }

                if (!inside) continue;

                bool blocked = false;
                for (int i = 0; i < layout.Obstacles.Count; i++)
                {
                    var ob = layout.Obstacles[i];
                    if (ob.Kind.Equals("circle", StringComparison.OrdinalIgnoreCase))
                    {
                        var dx = x - ob.X;
                        var dy = y - ob.Y;
                        if (dx * dx + dy * dy <= ob.Radius * ob.Radius)
                        {
                            blocked = true;
                            break;
                        }
                    }
                    else
                    {
                        var hw = ob.Width * 0.5f;
                        var hh = ob.Height * 0.5f;
                        if (x >= ob.X - hw && x <= ob.X + hw && y >= ob.Y - hh && y <= ob.Y + hh)
                        {
                            blocked = true;
                            break;
                        }
                    }
                }

                if (!blocked)
                    raw[y * w + x] = 5;
            }
        }

        // Compute PoE2-faithful 1..5 Chebyshev distance-transform nibble from walls/obstacles
        var grid = new byte[w * h];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                if (raw[y * w + x] == 0) continue;
                int dist = 5;
                for (int r = 1; r <= 4; r++)
                {
                    bool hitWall = false;
                    for (int dy = -r; dy <= r && !hitWall; dy++)
                    {
                        for (int dx = -r; dx <= r; dx++)
                        {
                            if (Math.Abs(dx) != r && Math.Abs(dy) != r) continue;
                            int nx = x + dx;
                            int ny = y + dy;
                            if ((uint)nx >= (uint)w || (uint)ny >= (uint)h || raw[ny * w + nx] == 0)
                            {
                                hitWall = true;
                                break;
                            }
                        }
                    }
                    if (hitWall)
                    {
                        dist = r;
                        break;
                    }
                }
                grid[y * w + x] = (byte)dist;
            }
        }
        return grid;
    }

    private static bool IsWalkableCell(byte[] walkable, int w, int h, float gx, float gy)
    {
        int x = (int)MathF.Round(gx);
        int y = (int)MathF.Round(gy);
        return (uint)x < (uint)w && (uint)y < (uint)h && walkable[y * w + x] != 0;
    }

    // ════════════════════════════════════════════════════════════════════════
    // Realistic Matched-Class Dummy Player Builder (SimulatedCharacterFactory)
    // ════════════════════════════════════════════════════════════════════════

    private sealed record DummyPlayerBuild(
        string ClassName,
        int Level,
        CombatArchetype Archetype,
        string BuildProfileId,
        int HpMax,
        int EsMax,
        int ManaMax,
        int FireRes,
        int ColdRes,
        int LightningRes,
        int ChaosRes,
        bool EnableMinionPhysics,
        MinionSimConfig? MinionConfig,
        IReadOnlyDictionary<string, SimSkillSlot> SkillBar,
        IReadOnlyList<CombatSkillRule> BaseRotation)
    {
        public CombatStrategyProfile CreateSessionProfile(BossTacticalProfile bossStrat, float effHazardMargin)
        {
            var minR = bossStrat.PreferredMinRange;
            var maxR = MathF.Max(minR + 10f, bossStrat.PreferredMaxRange);
            return new CombatStrategyProfile
            {
                Id = $"lab_{ClassName.ToLowerInvariant()}_lv{Level}",
                Name = $"BossLab {ClassName} Lv{Level}",
                NameZh = $"首领训练假人 {ClassName} Lv{Level}",
                Archetype = Archetype,
                ClassName = ClassName,
                BuildProfileId = BuildProfileId,
                Range = new CombatRangePolicy
                {
                    EngageRadius = 60f,
                    PreferredMinRange = minR,
                    IdealBandMin = minR + 2f,
                    IdealBandMax = MathF.Max(minR + 6f, maxR - 4f),
                    PreferredMaxRange = maxR,
                    ForbidRollIntoMonsters = Archetype != CombatArchetype.MeleeBruiser,
                    MinLandingMonsterClearance = Archetype == CombatArchetype.MeleeBruiser ? 5f : 12f,
                    MaxAcceptableLandingEnemies = Archetype == CombatArchetype.MeleeBruiser ? 2 : 0,
                    RollOnlyOnEmergencyOrHazard = true,
                    KiteHpPct = bossStrat.KiteHpPct,
                    KiteCooldownMs = 520,
                },
                Evasion = new CombatEvasionPolicy
                {
                    Enabled = true,
                    BaseHazardMargin = effHazardMargin,
                    MaxHazardMargin = 8.5f,
                    PreferWalkOutWhenSafe = true,
                    DodgeRollCooldownMs = 580,
                    DodgeRollDistance = 8.5f,
                    OrbitStrafeEnabled = bossStrat.OrbitStrafe,
                    OrbitIntervalMs = bossStrat.OrbitIntervalMs,
                    MonsterDensityPenaltyWeight = 180f,
                    WallClearanceWeight = 12f,
                },
                Flasks = new SmartFlaskPolicy
                {
                    Enabled = true,
                    CombatOnly = true,
                    LifeFlaskKey = "1",
                    LifeEmergencyHpPct = 42f,
                    LifeCombatHpPct = 66f,
                    LifeBurstDropPct = 15f,
                    LifeRecoveryWindowMs = 1500,
                    LifeMinCooldownMs = 1200,
                    ManaFlaskKey = "2",
                    ManaCombatPct = 24f,
                    ManaEmergencyPct = 12f,
                    ManaRecoveryWindowMs = 1500,
                    ManaMinCooldownMs = 1200,
                },
                Rotation = BaseRotation.ToList(),
            };
        }
    }

    private static DummyPlayerBuild BuildDummyPlayer(BuildProfileRegistry builds, string className, int level)
    {
        var lv = Math.Clamp(level, 1, 65);
        var key = (className ?? "witch").Trim().ToLowerInvariant();

        if (key is "ranger" or "deadeye")
            return BuildDeadeyeDummy(builds, lv);
        if (key is "sorceress" or "sorc")
            return BuildSorceressDummy(builds, lv);
        if (key is "monk")
            return BuildMonkDummy(builds, lv);
        if (key is "warrior")
            return BuildWarriorDummy(builds, lv);

        return BuildWitchDummy(builds, lv);
    }

    private static DummyPlayerBuild BuildWitchDummy(BuildProfileRegistry builds, int level)
    {
        var profile = builds.GetProfile("witch_minion_leveling")
            ?? builds.ListProfiles().First(p => p.ClassName.Equals("Witch", StringComparison.OrdinalIgnoreCase));
        var ch = SimulatedCharacterFactory.CreateForProfile(profile, level, BuildGoal.Boss);

        // Equip realistic Act 1 Witch progression gear (Rattling Sceptre + light Silk Vestment + Ring; matches real ~185-220 HP at Lv9, ~260-290 HP at Lv13)
        ch.EquippedItems[EquipmentSlot.OffHand] = new EquipmentItem
        {
            Id = "lab_rattling_sceptre",
            Name = $"Rattling Sceptre (Lv {level})",
            Slot = EquipmentSlot.OffHand,
            ItemType = "Sceptre",
            ItemLevel = level,
            RequiredLevel = Math.Max(1, level - 2),
            GrantedFreeMinionCount = 2,
            GrantedSkillIds = ["skeletal_warrior"],
            GrantedSkillLevel = Math.Clamp((level / 3) + 1, 1, 8),
            Stats = new StatBlock
            {
                Spirit = 100,
                MinionDamagePct = 10 + level * 1.8,
                MinionSkillLevels = level >= 12 ? 2 : 1,
            },
        };
        ch.EquippedItems[EquipmentSlot.BodyArmour] = new EquipmentItem
        {
            Id = "lab_witch_robe",
            Name = $"Act 1 Silk Vestment (Lv {level})",
            Slot = EquipmentSlot.BodyArmour,
            ItemType = "BodyArmour",
            ItemLevel = level,
            RequiredLevel = Math.Max(1, level - 2),
            Stats = new StatBlock
            {
                Life = level >= 12 ? 14 : 6,
                EnergyShield = 18 + level * 2.2,
                FireRes = level >= 11 ? 12 : 8,
                ColdRes = level >= 11 ? 14 : 8,
                LightningRes = level >= 11 ? 10 : 6,
            },
        };
        ch.EquippedItems[EquipmentSlot.Ring1] = new EquipmentItem
        {
            Id = "lab_witch_res_ring",
            Name = $"Act 1 Resistance Ring (Lv {level})",
            Slot = EquipmentSlot.Ring1,
            ItemType = "Ring",
            ItemLevel = level,
            RequiredLevel = Math.Max(1, level - 3),
            Stats = new StatBlock
            {
                FireRes = level >= 12 ? 12 : 8,
                ColdRes = level >= 12 ? 12 : 6,
                LightningRes = 8,
                Intelligence = 4 + level / 3,
            },
        };
        if (level >= 12)
            ch.SpiritMax = 30; // King in the Mists +30 permanent Spirit

        var stats = StatCalculator.Compute(profile, ch);
        int hpMax = Math.Clamp((int)Math.Round(stats.MaxLife), 160, 850);
        int esMax = Math.Clamp((int)Math.Round(stats.MaxEnergyShield), 25, 320);
        int manaMax = Math.Clamp((int)Math.Round(stats.MaxMana), 110, 450);
        int fireRes = Math.Clamp((int)Math.Round(stats.FireRes), 0, 75);
        int coldRes = Math.Clamp((int)Math.Round(stats.ColdRes) + (level >= 8 ? 10 : 0), 0, 75); // Beira +10% Cold Res reward
        int lightRes = Math.Clamp((int)Math.Round(stats.LightningRes), 0, 75);
        int chaosRes = Math.Clamp((int)Math.Round(stats.ChaosRes), 0, 75);

        // Scale Witch skill & minion damages cleanly with character level
        float dmgScale = 0.72f + (level * 0.055f); // Lv9 = 1.215x, Lv13 = 1.435x
        int edDmg = (int)MathF.Round(34 * dmgScale);
        int contagionDmg = (int)MathF.Round(22 * dmgScale);
        int flameWallDmg = (int)MathF.Round(28 * dmgScale);
        int gasArrowDmg = (int)MathF.Round(30 * dmgScale);
        int chaosBoltDmg = (int)MathF.Round(19 * dmgScale);

        int sniperCount = level >= 12 ? 2 : 2;
        int arsonistCount = level >= 12 ? 2 : 1;
        var minions = new List<SimMinionSpec>
        {
            new("skeletal_warrior", "Skeletal Warrior", "骷髅战士", MinionOriginKind.ItemGranted,
                Count: 2, HpMax: 110 + level * 12, DamagePerHit: (int)MathF.Round(13 * dmgScale),
                AttackIntervalMs: 1050, AttackRange: 14f, ReviveMs: 4200, SpiritPerUnit: 0,
                SourceItemId: "lab_rattling_sceptre", Element: "Physical"),
            new("skeletal_sniper", "Skeletal Sniper", "魔侍神射手", MinionOriginKind.PersistentSpirit,
                Count: sniperCount, HpMax: 85 + level * 10, DamagePerHit: (int)MathF.Round(16 * dmgScale),
                AttackIntervalMs: 1050, AttackRange: 44f, ReviveMs: 4500, SpiritPerUnit: 30, Element: "Physical"),
            new("skeletal_arsonist", "Skeletal Arsonist", "魔侍纵火者", MinionOriginKind.PersistentSpirit,
                Count: arsonistCount, HpMax: 90 + level * 10, DamagePerHit: (int)MathF.Round(18 * dmgScale),
                AttackIntervalMs: 1200, AttackRange: 40f, ReviveMs: 4500, SpiritPerUnit: 30, Element: "Fire"),
        };

        var skillBar = new Dictionary<string, SimSkillSlot>(StringComparer.OrdinalIgnoreCase)
        {
            ["W"] = new("Contagion", ManaCost: 9, CooldownMs: 3600, Delivery: SimSkillDelivery.InstantPoint,
                HitRadius: 3.4f, Range: 48f, Damage: contagionDmg, SkillCategory: "DirectDamage", Element: "Chaos"),
            ["E"] = new("Skeletal Sniper Gas Arrow", ManaCost: 11, CooldownMs: 3400, Delivery: SimSkillDelivery.GroundAoE,
                ProjectileSpeed: 58f, HitRadius: 4.5f, Range: 48f, Damage: gasArrowDmg, SkillCategory: "MinionCommand", Element: "Chaos"),
            ["Q"] = new("Flame Wall", ManaCost: 10, CooldownMs: 2800, Delivery: SimSkillDelivery.GroundAoE,
                ProjectileSpeed: 75f, HitRadius: 5.0f, Range: 46f, Damage: flameWallDmg, SkillCategory: "TemporarySummon", Element: "Fire"),
            ["RMB"] = new("Essence Drain", ManaCost: 8, CooldownMs: 480, Delivery: SimSkillDelivery.LinearProjectile,
                ProjectileSpeed: 64f, HitRadius: 2.8f, Range: 50f, Damage: edDmg, SkillCategory: "DirectDamage", Element: "Chaos"),
            ["T"] = new("Chaos Bolt", ManaCost: 0, CooldownMs: 380, Delivery: SimSkillDelivery.LinearProjectile,
                ProjectileSpeed: 66f, HitRadius: 2.6f, Range: 48f, Damage: chaosBoltDmg, SkillCategory: "DirectDamage", Element: "Chaos"),
        };

        var rotation = new List<CombatSkillRule>
        {
            new() { Name = "Contagion", Key = "W", Role = "combo", CooldownMs = 3800, MinManaPct = 10, MaxRange = 48, HoldMs = 75, Priority = 90, DeliveryKind = SkillDeliveryKind.InstantPoint, SynergyGroup = "witch_ed_contagion", SynergyRole = "Setup", SynergyMaxSetups = 1, SynergyExpiryMs = 5000, SkillCategory = "DirectDamage" },
            new() { Name = "Skeletal Sniper Gas Arrow", Key = "E", Role = "combo", CooldownMs = 3500, MinManaPct = 12, MaxRange = 48, HoldMs = 75, Priority = 86, DeliveryKind = SkillDeliveryKind.GroundAoE, SynergyGroup = "witch_flame_gas", SynergyRole = "Setup", SynergyMaxSetups = 1, SynergyExpiryMs = 4500, SkillCategory = "MinionCommand", MinAliveMinions = 1 },
            new() { Name = "Flame Wall", Key = "Q", Role = "combo", CooldownMs = 2800, MinManaPct = 12, MaxRange = 46, HoldMs = 75, Priority = 84, DeliveryKind = SkillDeliveryKind.GroundAoE, SynergyGroup = "witch_flame_gas", SynergyRole = "Consume", SynergyExpiryMs = 4500, SkillCategory = "TemporarySummon" },
            new() { Name = "Essence Drain", Key = "RMB", Role = "clear", CooldownMs = 480, MinManaPct = 8, MaxRange = 50, HoldMs = 80, Priority = 72, DeliveryKind = SkillDeliveryKind.LinearProjectile, ProjectileSpeed = 64f, SynergyGroup = "witch_ed_contagion", SynergyRole = "Consume", SynergyExpiryMs = 5000, SkillCategory = "DirectDamage" },
            new() { Name = "Chaos Bolt", Key = "T", Role = "basic", CooldownMs = 380, MinManaPct = 0, MaxRange = 48, HoldMs = 75, Priority = 20, DeliveryKind = SkillDeliveryKind.LinearProjectile, ProjectileSpeed = 66f, SkillCategory = "DirectDamage" },
        };

        var minionCfg = new MinionSimConfig(
            OwnerCharacterId: $"boss_lab_witch_lv{level}",
            OwnerVerified: true,
            EmitMinionSnapshot: true,
            PersistentMinions: minions,
            EnemyMinionCleaveDamage: 38,
            EnemyMinionCleaveIntervalMs: 2600,
            RagingSpiritsActive: level >= 10,
            RagingSpiritDamage: (int)MathF.Round(12 * dmgScale),
            RagingSpiritAttackIntervalMs: 950,
            RagingSpiritDurationMs: 4000,
            RagingSpiritMaxCap: 4,
            PlayerName: $"LabWitchLv{level}",
            PlayerMetadata: "Metadata/Characters/Int/IntFour",
            PlayerLevel: level);

        return new DummyPlayerBuild(
            ClassName: "Witch",
            Level: level,
            Archetype: CombatArchetype.MinionSummoner,
            BuildProfileId: profile.Id,
            HpMax: hpMax,
            EsMax: esMax,
            ManaMax: manaMax,
            FireRes: fireRes,
            ColdRes: coldRes,
            LightningRes: lightRes,
            ChaosRes: chaosRes,
            EnableMinionPhysics: true,
            MinionConfig: minionCfg,
            SkillBar: skillBar,
            BaseRotation: rotation);
    }

    private static DummyPlayerBuild BuildDeadeyeDummy(BuildProfileRegistry builds, int level)
    {
        var profile = builds.GetProfile("deadeye_leveling") ?? builds.ListProfiles().First();
        var ch = SimulatedCharacterFactory.CreateForProfile(profile, level, BuildGoal.Boss);
        var stats = StatCalculator.Compute(profile, ch);
        float dmgScale = 0.85f + level * 0.06f;

        var skillBar = new Dictionary<string, SimSkillSlot>(StringComparer.OrdinalIgnoreCase)
        {
            ["Q"] = new("Lightning Rod", ManaCost: 10, CooldownMs: 2400, Delivery: SimSkillDelivery.GroundAoE, ProjectileSpeed: 68f, HitRadius: 4.0f, Range: 46f, Damage: (int)MathF.Round(36 * dmgScale), Element: "Lightning"),
            ["W"] = new("Frost Bomb", ManaCost: 10, CooldownMs: 3800, Delivery: SimSkillDelivery.GroundAoE, ProjectileSpeed: 65f, HitRadius: 4.5f, Range: 44f, Damage: (int)MathF.Round(32 * dmgScale), Element: "Cold"),
            ["RMB"] = new("Lightning Arrow", ManaCost: 8, CooldownMs: 380, Delivery: SimSkillDelivery.LinearProjectile, ProjectileSpeed: 72f, HitRadius: 2.8f, Range: 48f, Damage: (int)MathF.Round(42 * dmgScale), Element: "Lightning"),
            ["T"] = new("Bow Shot", ManaCost: 0, CooldownMs: 380, Delivery: SimSkillDelivery.LinearProjectile, ProjectileSpeed: 70f, HitRadius: 2.6f, Range: 46f, Damage: (int)MathF.Round(24 * dmgScale), Element: "Physical"),
        };
        var rot = new List<CombatSkillRule>
        {
            new() { Name = "Lightning Rod", Key = "Q", Role = "combo", CooldownMs = 2400, MinManaPct = 10, MaxRange = 46, HoldMs = 75, Priority = 88, DeliveryKind = SkillDeliveryKind.GroundAoE, SynergyGroup = "la_rod_chain", SynergyRole = "Setup", SynergyMaxSetups = 2 },
            new() { Name = "Frost Bomb", Key = "W", Role = "combo", CooldownMs = 3800, MinManaPct = 10, MaxRange = 44, HoldMs = 75, Priority = 80, DeliveryKind = SkillDeliveryKind.GroundAoE },
            new() { Name = "Lightning Arrow", Key = "RMB", Role = "clear", CooldownMs = 380, MinManaPct = 8, MaxRange = 48, HoldMs = 80, Priority = 70, DeliveryKind = SkillDeliveryKind.LinearProjectile, ProjectileSpeed = 72f, SynergyGroup = "la_rod_chain", SynergyRole = "Trigger" },
            new() { Name = "Bow Shot", Key = "T", Role = "basic", CooldownMs = 380, MinManaPct = 0, MaxRange = 46, HoldMs = 75, Priority = 18, DeliveryKind = SkillDeliveryKind.LinearProjectile, ProjectileSpeed = 70f },
        };
        return new DummyPlayerBuild(
            "Ranger", level, CombatArchetype.RangedKite, profile.Id,
            Math.Clamp((int)Math.Round(stats.MaxLife) + 75, 190, 900), 0, Math.Clamp((int)Math.Round(stats.MaxMana) + 40, 110, 420),
            FireRes: Math.Min(40, 12 + level * 2), ColdRes: Math.Min(50, 20 + level * 2), LightningRes: Math.Min(35, 10 + level), ChaosRes: 0,
            EnableMinionPhysics: false, MinionConfig: null, SkillBar: skillBar, BaseRotation: rot);
    }

    private static DummyPlayerBuild BuildSorceressDummy(BuildProfileRegistry builds, int level)
    {
        var profile = builds.GetProfile("witch_infernalist_sample") ?? builds.ListProfiles().First();
        var ch = SimulatedCharacterFactory.CreateForProfile(profile, level, BuildGoal.Boss);
        var stats = StatCalculator.Compute(profile, ch);
        float dmgScale = 0.85f + level * 0.06f;

        var skillBar = new Dictionary<string, SimSkillSlot>(StringComparer.OrdinalIgnoreCase)
        {
            ["Q"] = new("Flame Wall", ManaCost: 10, CooldownMs: 3000, Delivery: SimSkillDelivery.GroundAoE, ProjectileSpeed: 75f, HitRadius: 4.5f, Range: 46f, Damage: (int)MathF.Round(34 * dmgScale), Element: "Fire"),
            ["W"] = new("Frost Bomb", ManaCost: 10, CooldownMs: 3600, Delivery: SimSkillDelivery.GroundAoE, ProjectileSpeed: 65f, HitRadius: 4.5f, Range: 46f, Damage: (int)MathF.Round(40 * dmgScale), Element: "Cold"),
            ["RMB"] = new("Spark", ManaCost: 8, CooldownMs: 380, Delivery: SimSkillDelivery.LinearProjectile, ProjectileSpeed: 62f, HitRadius: 3.0f, Range: 46f, Damage: (int)MathF.Round(40 * dmgScale), Element: "Lightning"),
            ["T"] = new("Wand Basic", ManaCost: 0, CooldownMs: 380, Delivery: SimSkillDelivery.LinearProjectile, ProjectileSpeed: 68f, HitRadius: 2.6f, Range: 46f, Damage: (int)MathF.Round(22 * dmgScale), Element: "Cold"),
        };
        var rot = new List<CombatSkillRule>
        {
            new() { Name = "Flame Wall", Key = "Q", Role = "combo", CooldownMs = 3000, MinManaPct = 10, MaxRange = 46, HoldMs = 75, Priority = 86, DeliveryKind = SkillDeliveryKind.GroundAoE },
            new() { Name = "Frost Bomb", Key = "W", Role = "combo", CooldownMs = 3600, MinManaPct = 10, MaxRange = 46, HoldMs = 75, Priority = 82, DeliveryKind = SkillDeliveryKind.GroundAoE },
            new() { Name = "Spark", Key = "RMB", Role = "clear", CooldownMs = 380, MinManaPct = 8, MaxRange = 46, HoldMs = 80, Priority = 70, DeliveryKind = SkillDeliveryKind.LinearProjectile, ProjectileSpeed = 62f },
            new() { Name = "Wand Basic", Key = "T", Role = "basic", CooldownMs = 380, MinManaPct = 0, MaxRange = 46, HoldMs = 75, Priority = 18, DeliveryKind = SkillDeliveryKind.LinearProjectile, ProjectileSpeed = 68f },
        };
        return new DummyPlayerBuild(
            "Sorceress", level, CombatArchetype.SpellCaster, profile.Id,
            Math.Clamp((int)Math.Round(stats.MaxLife) + 60, 180, 900), 40 + level * 5, Math.Clamp((int)Math.Round(stats.MaxMana) + 60, 140, 500),
            FireRes: Math.Min(40, 14 + level * 2), ColdRes: Math.Min(50, 22 + level * 2), LightningRes: Math.Min(35, 12 + level), ChaosRes: 0,
            EnableMinionPhysics: false, MinionConfig: null, SkillBar: skillBar, BaseRotation: rot);
    }

    private static DummyPlayerBuild BuildMonkDummy(BuildProfileRegistry builds, int level)
    {
        var profile = builds.GetProfile("monk_hollow_palm_cold") ?? builds.ListProfiles().First();
        var ch = SimulatedCharacterFactory.CreateForProfile(profile, level, BuildGoal.Boss);
        var stats = StatCalculator.Compute(profile, ch);
        float dmgScale = 0.90f + level * 0.06f;

        var skillBar = new Dictionary<string, SimSkillSlot>(StringComparer.OrdinalIgnoreCase)
        {
            ["Q"] = new("Frozen Locus", ManaCost: 10, CooldownMs: 3200, Delivery: SimSkillDelivery.InstantPoint, HitRadius: 3.8f, Range: 26f, Damage: (int)MathF.Round(34 * dmgScale), Element: "Cold"),
            ["RMB"] = new("Glacial Cascade", ManaCost: 8, CooldownMs: 420, Delivery: SimSkillDelivery.LinearProjectile, ProjectileSpeed: 68f, HitRadius: 3.0f, Range: 30f, Damage: (int)MathF.Round(46 * dmgScale), Element: "Cold"),
            ["T"] = new("Ice Strike", ManaCost: 0, CooldownMs: 400, Delivery: SimSkillDelivery.InstantPoint, HitRadius: 3.5f, Range: 22f, Damage: (int)MathF.Round(28 * dmgScale), Element: "Cold"),
        };
        var rot = new List<CombatSkillRule>
        {
            new() { Name = "Frozen Locus", Key = "Q", Role = "combo", CooldownMs = 3200, MinManaPct = 10, MaxRange = 26, HoldMs = 75, Priority = 86, DeliveryKind = SkillDeliveryKind.InstantPoint, SynergyGroup = "hollow_palm_ice", SynergyRole = "Setup", SynergyMaxSetups = 1 },
            new() { Name = "Glacial Cascade", Key = "RMB", Role = "clear", CooldownMs = 420, MinManaPct = 8, MaxRange = 30, HoldMs = 80, Priority = 72, DeliveryKind = SkillDeliveryKind.LinearProjectile, ProjectileSpeed = 68f, SynergyGroup = "hollow_palm_ice", SynergyRole = "Payoff", SynergyMinDist = 12f, SynergyMaxDist = 24f },
            new() { Name = "Ice Strike", Key = "T", Role = "basic", CooldownMs = 400, MinManaPct = 0, MaxRange = 22, HoldMs = 75, Priority = 18, DeliveryKind = SkillDeliveryKind.InstantPoint },
        };
        return new DummyPlayerBuild(
            "Monk", level, CombatArchetype.DotMobility, profile.Id,
            Math.Clamp((int)Math.Round(stats.MaxLife) + 95, 210, 950), 25 + level * 3, Math.Clamp((int)Math.Round(stats.MaxMana) + 35, 110, 420),
            FireRes: Math.Min(40, 14 + level * 2), ColdRes: Math.Min(50, 22 + level * 2), LightningRes: Math.Min(35, 12 + level), ChaosRes: 0,
            EnableMinionPhysics: false, MinionConfig: null, SkillBar: skillBar, BaseRotation: rot);
    }

    private static DummyPlayerBuild BuildWarriorDummy(BuildProfileRegistry builds, int level)
    {
        var profile = builds.ListProfiles().First();
        var ch = SimulatedCharacterFactory.CreateForProfile(profile, level, BuildGoal.Boss);
        var stats = StatCalculator.Compute(profile, ch);
        float dmgScale = 0.95f + level * 0.065f;

        var skillBar = new Dictionary<string, SimSkillSlot>(StringComparer.OrdinalIgnoreCase)
        {
            ["Q"] = new("Heavy Slam", ManaCost: 10, CooldownMs: 2400, Delivery: SimSkillDelivery.InstantPoint, HitRadius: 4.0f, Range: 20f, Damage: (int)MathF.Round(56 * dmgScale), Element: "Physical"),
            ["RMB"] = new("Rolling Slam", ManaCost: 8, CooldownMs: 480, Delivery: SimSkillDelivery.InstantPoint, HitRadius: 3.6f, Range: 18f, Damage: (int)MathF.Round(44 * dmgScale), Element: "Physical"),
            ["T"] = new("Mace Strike", ManaCost: 0, CooldownMs: 420, Delivery: SimSkillDelivery.InstantPoint, HitRadius: 3.2f, Range: 16f, Damage: (int)MathF.Round(30 * dmgScale), Element: "Physical"),
        };
        var rot = new List<CombatSkillRule>
        {
            new() { Name = "Heavy Slam", Key = "Q", Role = "burst", CooldownMs = 2400, MinManaPct = 10, MaxRange = 20, HoldMs = 85, Priority = 88, DeliveryKind = SkillDeliveryKind.InstantPoint },
            new() { Name = "Rolling Slam", Key = "RMB", Role = "clear", CooldownMs = 480, MinManaPct = 8, MaxRange = 18, HoldMs = 85, Priority = 70, DeliveryKind = SkillDeliveryKind.InstantPoint },
            new() { Name = "Mace Strike", Key = "T", Role = "basic", CooldownMs = 420, MinManaPct = 0, MaxRange = 16, HoldMs = 75, Priority = 18, DeliveryKind = SkillDeliveryKind.InstantPoint },
        };
        return new DummyPlayerBuild(
            "Warrior", level, CombatArchetype.MeleeBruiser, profile.Id,
            Math.Clamp((int)Math.Round(stats.MaxLife) + 145, 250, 1200), 0, Math.Clamp((int)Math.Round(stats.MaxMana) + 25, 100, 380),
            FireRes: Math.Min(45, 18 + level * 2), ColdRes: Math.Min(50, 24 + level * 2), LightningRes: Math.Min(35, 14 + level), ChaosRes: 0,
            EnableMinionPhysics: false, MinionConfig: null, SkillBar: skillBar, BaseRotation: rot);
    }

    // ════════════════════════════════════════════════════════════════════════
    // Dynamic Data-Driven Boss Encounter Director (IBossArenaPhysicsHook)
    // ════════════════════════════════════════════════════════════════════════

    private sealed class BossArenaDirector : IBossArenaPhysicsHook
    {
        private readonly BossArenaModule _boss;
        private readonly uint _bossId;
        private readonly Random _rng;
        private readonly Dictionary<string, long> _skillReadyAtMs = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _skillTriggers = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _skillHits = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _skillDamage = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<TrackedAddState> _trackedAdds = new();
        private readonly List<ActiveCurseState> _activeCurses = new();
        private readonly List<ScheduledSubEvent> _pendingSubEvents = new();
        private readonly HashSet<int> _enteredPhases = [1];

        private int _currentPhase = 1;
        private float _damageMult = 1f;
        private float _cooldownMult = 1f;
        private long _bossBusyUntilMs = 600;
        private long _phaseInvulnUntilMs = -1;
        private long _fogPhaseStartMs = -1;
        private long _fogPhaseEndMs = -1;
        private BossFogRingSpec? _activeFogRing;
        private int _fogTickAccumMs;
        private int _fogLungesFired;
        private long _nextFogLungeAtMs = -1;
        private uint _nextHazardId = 30_000;
        private uint _nextDynamicEffectId = 0xC0000100u;
        private uint _nextProjId = 60_000;
        private uint _nextAddId = 40_000;

        public string FatalSkillId { get; private set; } = "";

        public BossArenaDirector(BossArenaModule boss, uint bossId, int seed)
        {
            _boss = boss;
            _bossId = bossId;
            _rng = new Random(seed ^ unchecked((int)0x5F3759DF));

            foreach (var sk in boss.Skills)
            {
                var jitter = _rng.Next(-200, 350);
                _skillReadyAtMs[sk.Id] = Math.Max(400, sk.InitialDelayMs + jitter);
            }
        }

        public Dictionary<string, int> SnapshotTriggers() => new(_skillTriggers, StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> SnapshotHits() => new(_skillHits, StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> SnapshotDamage() => new(_skillDamage, StringComparer.OrdinalIgnoreCase);

        public void OnEnemyDamaged(BossArenaSimContext ctx, uint enemyId, int prevHp, ref int newHp)
        {
            if (enemyId != _bossId) return;
            var bossView = ctx.GetEnemy(_bossId);
            if (bossView is not { } bv || bv.HpMax <= 0) return;

            var newPct = newHp * 100f / bv.HpMax;
            foreach (var ph in _boss.Phases.OrderByDescending(p => p.TriggerHpPct))
            {
                if (ph.PhaseIndex <= 1 || _enteredPhases.Contains(ph.PhaseIndex)) continue;
                if (newPct <= ph.TriggerHpPct)
                {
                    if (ph.FullHealOnEnter && newHp <= 0)
                        newHp = 1;
                    else if (ph.UntargetableDurationMs > 0 && newHp <= 0)
                        newHp = Math.Max(1, (int)(bv.HpMax * 0.15f));

                    EnterPhase(ctx, ph, bv);
                    if (ph.FullHealOnEnter)
                        newHp = bv.HpMax;
                    break;
                }
            }
        }

        public void OnEnemyKilled(BossArenaSimContext ctx, uint enemyId, string metadata)
        {
            for (int i = _trackedAdds.Count - 1; i >= 0; i--)
            {
                var add = _trackedAdds[i];
                if (add.EnemyId != enemyId) continue;
                if (add.GrantFlaskOnKill)
                    ctx.GrantLifeFlaskCharge(1);
                _trackedAdds.RemoveAt(i);
                break;
            }
        }

        public void OnPlayerDamaged(BossArenaSimContext ctx, string skillId, string element, int rawDmg, int mitigatedDmg, bool wasFatal)
        {
            var key = string.IsNullOrWhiteSpace(skillId) ? "Unknown" : skillId;
            _skillHits[key] = _skillHits.GetValueOrDefault(key) + 1;
            _skillDamage[key] = _skillDamage.GetValueOrDefault(key) + mitigatedDmg;
            if (wasFatal && string.IsNullOrEmpty(FatalSkillId))
                FatalSkillId = key;
        }

        public void OnStep(BossArenaSimContext ctx, int dtMs)
        {
            if (ctx.PlayerDead) return;
            var now = ctx.VirtualMs;

            // 1. Execute scheduled sub-events (e.g. followup sweep, apparition despawn, bone storm)
            for (int i = _pendingSubEvents.Count - 1; i >= 0; i--)
            {
                if (now >= _pendingSubEvents[i].AtMs)
                {
                    var ev = _pendingSubEvents[i];
                    _pendingSubEvents.RemoveAt(i);
                    ev.Action(ctx);
                }
            }

            // 2. Step tracked adds (AfflictionTotem pulses, VolatileToad chasing detonations)
            StepTrackedAdds(ctx, dtMs);
            if (ctx.PlayerDead) return;

            // 3. Step active Ritual Curses (King in the Mists Red=StandStill / Purple=KeepMoving)
            StepActiveCurses(ctx, dtMs);
            if (ctx.PlayerDead) return;

            var bossOpt = ctx.GetEnemy(_bossId);
            if (bossOpt is not { IsAlive: true } bv) return;

            // 4. Phase invuln / Fog-Poetry phase completion
            if (_phaseInvulnUntilMs > 0 && now >= _phaseInvulnUntilMs)
            {
                _phaseInvulnUntilMs = -1;
                ctx.SetEnemyPhaseState(_bossId, isTargetable: true);
            }

            if (_activeFogRing is { } fog && _fogPhaseEndMs > 0)
            {
                if (now >= _fogPhaseEndMs)
                {
                    _activeFogRing = null;
                    _fogPhaseEndMs = -1;
                    _currentPhase = 2; // Return to P2 Putrid Wolf after poetry ends
                    ctx.SetEnemyPhaseState(_bossId, isTargetable: true);
                }
                else
                {
                    StepFogPhase(ctx, fog, dtMs);
                    if (ctx.PlayerDead) return;
                    return; // Fog lunges handle Boss attacks during fog intermission
                }
            }

            // 5a. Independent / overlapping arena skills (Apparitions, Guillotine, Totems, Ritual Curses, Degen Pools)
            if (bv.IsTargetable)
            {
                var playerPosInd = ctx.PlayerPos;
                var bossPosInd = new NumVec2(bv.X, bv.Y);
                var distInd = NumVec2.Distance(playerPosInd, bossPosInd);
                for (int i = 0; i < _boss.Skills.Count; i++)
                {
                    var sk = _boss.Skills[i];
                    if (!sk.IndependentOfBossAction) continue;
                    if (sk.PhaseFilter.Length > 0 && !sk.PhaseFilter.Contains(_currentPhase)) continue;
                    if (distInd < sk.MinRange || distInd > sk.MaxRange) continue;
                    if (_skillReadyAtMs.TryGetValue(sk.Id, out var readyAt) && now < readyAt) continue;
                    if (sk.Kind.Equals("SummonAdds", StringComparison.OrdinalIgnoreCase))
                    {
                        int aliveOfKind = CountAliveAdds(ctx, sk.AddMetadata);
                        if (aliveOfKind >= Math.Max(1, sk.AddMaxAlive)) continue;
                    }
                    ExecuteBossSkill(ctx, bv, sk);
                    if (ctx.PlayerDead) return;
                }
            }

            // 5b. Boss Primary Skill AI Selection & Dispatch
            if (!bv.IsTargetable || bv.HasActiveAction || now < _bossBusyUntilMs)
                return;

            var playerPos = ctx.PlayerPos;
            var bossPos = new NumVec2(bv.X, bv.Y);
            var dist = NumVec2.Distance(playerPos, bossPos);

            var ready = new List<BossSkillModuleSpec>();
            int totalWeight = 0;
            for (int i = 0; i < _boss.Skills.Count; i++)
            {
                var sk = _boss.Skills[i];
                if (sk.IndependentOfBossAction)
                    continue;
                if (sk.PhaseFilter.Length > 0 && !sk.PhaseFilter.Contains(_currentPhase))
                    continue;
                if (dist < sk.MinRange || dist > sk.MaxRange)
                    continue;
                if (_skillReadyAtMs.TryGetValue(sk.Id, out var readyAt) && now < readyAt)
                    continue;
                if (sk.Kind.Equals("SummonAdds", StringComparison.OrdinalIgnoreCase))
                {
                    int aliveOfKind = CountAliveAdds(ctx, sk.AddMetadata);
                    if (aliveOfKind >= Math.Max(1, sk.AddMaxAlive))
                        continue;
                }
                ready.Add(sk);
                totalWeight += Math.Max(1, sk.Weight);
            }

            if (ready.Count == 0) return;

            int roll = _rng.Next(totalWeight);
            BossSkillModuleSpec chosen = ready[0];
            int acc = 0;
            for (int i = 0; i < ready.Count; i++)
            {
                acc += Math.Max(1, ready[i].Weight);
                if (roll < acc)
                {
                    chosen = ready[i];
                    break;
                }
            }

            ExecuteBossSkill(ctx, bv, chosen);
        }

        private void EnterPhase(BossArenaSimContext ctx, BossPhaseSpec ph, BossArenaEnemyView bv)
        {
            _enteredPhases.Add(ph.PhaseIndex);
            _currentPhase = ph.PhaseIndex;
            _damageMult = ph.DamageMultiplier > 0 ? ph.DamageMultiplier : 1f;
            _cooldownMult = ph.CooldownMultiplier > 0 ? ph.CooldownMultiplier : 1f;

            string? newMeta = (ph.PhaseIndex == 2 && !string.IsNullOrWhiteSpace(_boss.P2Metadata))
                ? _boss.P2Metadata
                : null;
            int? healHp = ph.FullHealOnEnter ? bv.HpMax : null;
            bool? targetable = (ph.TransitionInvulnMs > 0 || ph.UntargetableDurationMs > 0) ? false : null;

            ctx.SetEnemyPhaseState(_bossId, newMeta, healHp, targetable, ph.SpeedMultiplier);

            if (ph.TransitionInvulnMs > 0)
            {
                _phaseInvulnUntilMs = ctx.VirtualMs + ph.TransitionInvulnMs;
                _bossBusyUntilMs = Math.Max(_bossBusyUntilMs, _phaseInvulnUntilMs + 150);
            }

            // Reset phase-specific skill initial delays
            foreach (var sk in _boss.Skills)
            {
                if (sk.PhaseFilter.Contains(ph.PhaseIndex) && !sk.PhaseFilter.Contains(1))
                    _skillReadyAtMs[sk.Id] = ctx.VirtualMs + sk.InitialDelayMs;
            }

            if (ph.UntargetableDurationMs > 0 && ph.FogRing is not null)
            {
                _fogPhaseStartMs = ctx.VirtualMs;
                _fogPhaseEndMs = ctx.VirtualMs + ph.UntargetableDurationMs;
                _activeFogRing = ph.FogRing;
                _fogTickAccumMs = 0;
                _fogLungesFired = 0;
                _nextFogLungeAtMs = ctx.VirtualMs + 1400;

                // Spawn Fog Wolf Pack immediately upon entering Poetry phase
                var wolfSkill = _boss.Skills.FirstOrDefault(s => s.PhaseFilter.Contains(ph.PhaseIndex) && s.Kind.Equals("SummonAdds", StringComparison.OrdinalIgnoreCase));
                if (wolfSkill is not null)
                {
                    RecordTrigger(wolfSkill.Id);
                    ExecuteSummonAdds(ctx, bv, wolfSkill);
                }
            }
        }

        private void StepFogPhase(BossArenaSimContext ctx, BossFogRingSpec fog, int dtMs)
        {
            var now = ctx.VirtualMs;
            float progress = Math.Clamp((now - _fogPhaseStartMs) / MathF.Max(1f, _fogPhaseEndMs - _fogPhaseStartMs), 0f, 1f);
            float safeRadius = fog.StartRadius + (fog.EndRadius - fog.StartRadius) * progress;
            var center = new NumVec2(fog.CenterX, fog.CenterY);

            _fogTickAccumMs += dtMs;
            if (_fogTickAccumMs >= Math.Max(200, fog.TickIntervalMs))
            {
                _fogTickAccumMs -= Math.Max(200, fog.TickIntervalMs);
                var playerDist = NumVec2.Distance(ctx.PlayerPos, center);
                if (playerDist > safeRadius)
                {
                    RecordTrigger("FogRingDegen");
                    ctx.ApplySkillDamageToPlayer(ScaleDmg(fog.TickDamage), fog.Element, "FogRingDegen", unavoidableByIframe: true);
                    if (ctx.PlayerDead) return;
                }
            }

            // Fire 4 high-speed Poetry Lunges across the safe circle
            if (_fogLungesFired < 4 && now >= _nextFogLungeAtMs)
            {
                _fogLungesFired++;
                var lungeSkill = _boss.Skills.FirstOrDefault(s => s.PhaseFilter.Contains(3) && s.Kind.Equals("ActionLine", StringComparison.OrdinalIgnoreCase));
                if (lungeSkill is not null)
                {
                    var ang = (float)(_rng.NextDouble() * Math.PI * 2.0);
                    var edgeX = fog.CenterX + MathF.Cos(ang) * MathF.Min(safeRadius - 1f, 22f);
                    var edgeY = fog.CenterY + MathF.Sin(ang) * MathF.Min(safeRadius - 1f, 22f);
                    ctx.TeleportEnemy(_bossId, edgeX, edgeY);
                    RecordTrigger(lungeSkill.Id);
                    ctx.EnqueueBossAction(_bossId, new StrictBossActionSpec(
                        TriggerAtMs: now,
                        SkillName: lungeSkill.Id,
                        ShapeHint: "Line",
                        StartupMs: lungeSkill.StartupMs,
                        ActiveMs: lungeSkill.ActiveMs,
                        RecoveryMs: lungeSkill.RecoveryMs,
                        Range: lungeSkill.Range,
                        WidthOrRadius: lungeSkill.WidthOrRadius,
                        HalfAngleDeg: 0f,
                        Damage: ScaleDmg(lungeSkill.Damage),
                        AimAtPlayerOnStart: true,
                        IsChargeDash: true,
                        ChargeSpeed: lungeSkill.ChargeSpeed,
                        Element: lungeSkill.Element,
                        UnavoidableByIframe: lungeSkill.UnavoidableByIframe));
                    _nextFogLungeAtMs = now + Math.Max(1700, lungeSkill.CooldownMs);
                }
            }
        }

        private void ExecuteBossSkill(BossArenaSimContext ctx, BossArenaEnemyView bv, BossSkillModuleSpec sk)
        {
            var now = ctx.VirtualMs;
            var cd = (long)Math.Max(1200, Math.Round(sk.CooldownMs * _cooldownMult));
            _skillReadyAtMs[sk.Id] = now + cd;
            RecordTrigger(sk.Id);

            var scaledDmg = ScaleDmg(sk.Damage);
            var playerPos = ctx.PlayerPos;
            var bossPos = new NumVec2(bv.X, bv.Y);
            var toPlayer = playerPos - bossPos;
            var toLen = toPlayer.Length();
            var dir = toLen > 0.1f ? toPlayer / toLen : new NumVec2(1f, 0f);

            switch (sk.Kind)
            {
                case "ActionCone":
                {
                    ctx.EnqueueBossAction(_bossId, new StrictBossActionSpec(
                        TriggerAtMs: now, SkillName: sk.Id, ShapeHint: "Cone",
                        StartupMs: sk.StartupMs, ActiveMs: sk.ActiveMs, RecoveryMs: sk.RecoveryMs,
                        Range: sk.Range, WidthOrRadius: sk.Range, HalfAngleDeg: sk.HalfAngleDeg,
                        Damage: scaledDmg, AimAtPlayerOnStart: true, Element: sk.Element,
                        CullBelowHpPct: sk.CullBelowHpPct, UnavoidableByIframe: sk.UnavoidableByIframe));

                    // Optional cone fire projectiles (e.g. Draven's HusbandMonsterCleaveBalls)
                    if (sk.BurstCount > 1 && sk.ProjectileSpeed > 5f)
                    {
                        var baseAngle = MathF.Atan2(dir.Y, dir.X);
                        var spread = MathF.Min(sk.HalfAngleDeg * 0.7f, 60f) * MathF.PI / 180f;
                        for (int b = 0; b < sk.BurstCount; b++)
                        {
                            var frac = sk.BurstCount == 1 ? 0f : -1f + 2f * b / (sk.BurstCount - 1);
                            var ang = baseAngle + frac * spread;
                            ctx.SpawnHostileProjectile(new StrictHostileProjectileSpec(
                                Id: ++_nextProjId,
                                Metadata: string.IsNullOrEmpty(sk.EffectMetadata) ? $"Metadata/Projectiles/{sk.Id}" : sk.EffectMetadata,
                                SpawnX: bv.X, SpawnY: bv.Y,
                                Speed: sk.ProjectileSpeed, HitRadius: sk.ProjectileHitRadius,
                                SpawnAtMs: now + (long)sk.StartupMs,
                                Damage: (int)MathF.Round(scaledDmg * 0.65f),
                                AimAtPlayerOnSpawn: false,
                                FixedDirX: MathF.Cos(ang), FixedDirY: MathF.Sin(ang),
                                MaxRange: 55f, SkillTag: sk.Id, Element: sk.Element));
                        }
                    }

                    // Optional persistent chill ground left by IceBreath
                    if (sk.PoolDurationMs > 0)
                    {
                        var midPt = bossPos + dir * MathF.Min(sk.Range * 0.55f, MathF.Max(8f, toLen));
                        if (ctx.TryFindWalkableNear(midPt.X, midPt.Y, 6f, out var poolPt))
                        {
                            ctx.SpawnHazard(new StrictHazardSpec(
                                Id: ++_nextHazardId,
                                Metadata: string.IsNullOrEmpty(sk.EffectMetadata) ? "Metadata/Effects/Spells/ground_effects/ColdGroundDegen" : sk.EffectMetadata,
                                X: poolPt.X, Y: poolPt.Y, Radius: 9.0f,
                                VisibleAtMs: now + (long)sk.StartupMs,
                                DetonateAtMs: now + (long)(sk.StartupMs + 150),
                                FadeAtMs: now + (long)sk.StartupMs + sk.PoolDurationMs,
                                Damage: ScaleDmg(sk.PoolTickDamage > 0 ? sk.PoolTickDamage : 22),
                                SkillTag: sk.Id, Element: sk.Element,
                                TickIntervalMs: Math.Max(350, sk.PoolTickIntervalMs),
                                SlowMultiplier: sk.SlowMultiplier > 0 ? sk.SlowMultiplier : 0.6f));
                        }
                    }

                    _bossBusyUntilMs = now + (long)(sk.StartupMs + sk.ActiveMs + sk.RecoveryMs);
                    break;
                }

                case "ActionLine":
                {
                    ctx.EnqueueBossAction(_bossId, new StrictBossActionSpec(
                        TriggerAtMs: now, SkillName: sk.Id, ShapeHint: "Line",
                        StartupMs: sk.StartupMs, ActiveMs: sk.ActiveMs, RecoveryMs: sk.RecoveryMs,
                        Range: sk.Range, WidthOrRadius: sk.WidthOrRadius, HalfAngleDeg: 0f,
                        Damage: scaledDmg, AimAtPlayerOnStart: true,
                        IsChargeDash: sk.IsChargeDash, ChargeSpeed: sk.ChargeSpeed,
                        Element: sk.Element, CullBelowHpPct: sk.CullBelowHpPct,
                        UnavoidableByIframe: sk.UnavoidableByIframe));

                    // Optional dash followup sweep (Draven's GAHusbandCleaveDash Line + Sweep)
                    if (sk.FollowupSweepRadius > 1f)
                    {
                        var sweepAt = now + (long)(sk.StartupMs + sk.ActiveMs);
                        var sweepDmg = ScaleDmg(sk.FollowupSweepDamage > 0 ? sk.FollowupSweepDamage : 85);
                        _pendingSubEvents.Add(new ScheduledSubEvent(sweepAt, c =>
                        {
                            var bNow = c.GetEnemy(_bossId);
                            if (bNow is not { IsAlive: true } bn) return;
                            c.SpawnHazard(new StrictHazardSpec(
                                Id: ++_nextHazardId,
                                Metadata: "Metadata/Effects/Spells/ground_effects/GAHusbandCleaveDashSweep",
                                X: bn.X, Y: bn.Y, Radius: sk.FollowupSweepRadius,
                                VisibleAtMs: sweepAt - 280,
                                DetonateAtMs: sweepAt + 220,
                                FadeAtMs: sweepAt + 550,
                                Damage: sweepDmg,
                                SkillTag: sk.Id, Element: sk.Element,
                                DodgeIframeAvoidable: true));
                        }));
                    }

                    if (sk.ProjectileSpeed > 5f)
                    {
                        ctx.SpawnHostileProjectile(new StrictHostileProjectileSpec(
                            Id: ++_nextProjId,
                            Metadata: string.IsNullOrEmpty(sk.EffectMetadata) ? $"Metadata/Projectiles/{sk.Id}" : sk.EffectMetadata,
                            SpawnX: bv.X, SpawnY: bv.Y,
                            Speed: sk.ProjectileSpeed, HitRadius: sk.ProjectileHitRadius,
                            SpawnAtMs: now + (long)sk.StartupMs,
                            Damage: (int)MathF.Round(scaledDmg * 0.8f),
                            AimAtPlayerOnSpawn: true, MaxRange: 64f,
                            SkillTag: sk.Id, Element: sk.Element));
                    }

                    _bossBusyUntilMs = now + (long)(sk.StartupMs + sk.ActiveMs + sk.RecoveryMs);
                    break;
                }

                case "ActionCircle":
                {
                    if (sk.TeleportNearPlayer)
                    {
                        var offsetAng = (float)(_rng.NextDouble() * Math.PI * 2.0);
                        var tx = playerPos.X + MathF.Cos(offsetAng) * 6.5f;
                        var ty = playerPos.Y + MathF.Sin(offsetAng) * 6.5f;
                        ctx.TeleportEnemy(_bossId, tx, ty);
                    }
                    ctx.EnqueueBossAction(_bossId, new StrictBossActionSpec(
                        TriggerAtMs: now, SkillName: sk.Id, ShapeHint: "Circle",
                        StartupMs: sk.StartupMs, ActiveMs: sk.ActiveMs, RecoveryMs: sk.RecoveryMs,
                        Range: sk.WidthOrRadius, WidthOrRadius: sk.WidthOrRadius, HalfAngleDeg: 0f,
                        Damage: scaledDmg, AimAtPlayerOnStart: true,
                        Element: sk.Element, CullBelowHpPct: sk.CullBelowHpPct,
                        LeapToDest: sk.LeapToDest, UnavoidableByIframe: sk.UnavoidableByIframe));
                    _bossBusyUntilMs = now + (long)(sk.StartupMs + sk.ActiveMs + sk.RecoveryMs);
                    break;
                }

                case "DoubleSlamFrontBack":
                {
                    // Front slam + immediately chained Back slam along reverse vector (Lachlann!)
                    var lockedAngle = MathF.Atan2(dir.Y, dir.X);
                    ctx.EnqueueBossAction(_bossId, new StrictBossActionSpec(
                        TriggerAtMs: now, SkillName: sk.Id, ShapeHint: "Cone",
                        StartupMs: sk.StartupMs, ActiveMs: sk.ActiveMs, RecoveryMs: 220f,
                        Range: sk.Range, WidthOrRadius: sk.WidthOrRadius, HalfAngleDeg: sk.HalfAngleDeg,
                        Damage: scaledDmg, AimAtPlayerOnStart: false, FixedAngleRad: lockedAngle,
                        Element: sk.Element, UnavoidableByIframe: sk.UnavoidableByIframe));

                    var backId = string.IsNullOrEmpty(sk.SecondaryId) ? sk.Id + "Back" : sk.SecondaryId;
                    var backTriggerAt = now + (long)(sk.StartupMs + sk.ActiveMs + 140f);
                    RecordTrigger(backId);
                    ctx.EnqueueBossAction(_bossId, new StrictBossActionSpec(
                        TriggerAtMs: backTriggerAt, SkillName: backId, ShapeHint: "Cone",
                        StartupMs: MathF.Max(580f, sk.BurstStaggerMs), ActiveMs: sk.ActiveMs, RecoveryMs: sk.RecoveryMs,
                        Range: sk.Range + 2f, WidthOrRadius: sk.WidthOrRadius + 1f, HalfAngleDeg: sk.HalfAngleDeg + 5f,
                        Damage: (int)MathF.Round(scaledDmg * 1.05f), AimAtPlayerOnStart: false, FixedAngleRad: lockedAngle,
                        Element: sk.Element, ReverseDirection: true, UnavoidableByIframe: sk.UnavoidableByIframe));

                    _bossBusyUntilMs = backTriggerAt + (long)(MathF.Max(580f, sk.BurstStaggerMs) + sk.ActiveMs + sk.RecoveryMs);
                    break;
                }

                case "DelayedGroundBlast":
                {
                    int bursts = Math.Max(1, sk.BurstCount);
                    var meta = string.IsNullOrEmpty(sk.EffectMetadata)
                        ? $"Metadata/Effects/Spells/ground_effects/{sk.Id}"
                        : sk.EffectMetadata;

                    // Optional Apparition entity spawn (Draven's WifeMonsterApparition_ with Metadata/Effects/Effect!)
                    if (!string.IsNullOrEmpty(sk.ApparitionMetadata))
                    {
                        var appId = ++_nextAddId;
                        if (ctx.TryFindWalkableNear(playerPos.X, playerPos.Y, 6f, out var appPt))
                        {
                            ctx.SpawnEnemy(new StrictEnemySpec(
                                Id: appId, Metadata: sk.ApparitionMetadata, X: appPt.X, Y: appPt.Y,
                                HpMax: 100, IsBoss: true, Rarity: Poe2Live.Rarity.Unique,
                                StartsUntargetable: true, BecomeTargetableAtMs: long.MaxValue));
                            var despawnAt = now + (long)sk.StartupMs + 450;
                            _pendingSubEvents.Add(new ScheduledSubEvent(despawnAt, c => c.KillEnemySilently(appId)));
                        }
                    }

                    for (int b = 0; b < bursts; b++)
                    {
                        var delay = b * Math.Max(0, sk.BurstStaggerMs);
                        var radius = sk.WidthOrRadius + b * sk.RadiusStepPerBurst;
                        var hazId = sk.UseDynamicEffectId ? ++_nextDynamicEffectId : ++_nextHazardId;
                        float hx = playerPos.X;
                        float hy = playerPos.Y;

                        if (sk.VWallPattern && bursts >= 3)
                        {
                            // V-wall chevron flanking player escape direction (Geonor Avalanche)
                            var perp = new NumVec2(-dir.Y, dir.X);
                            var offset = b switch
                            {
                                0 => dir * 4f + perp * 7.5f,
                                1 => dir * 4f - perp * 7.5f,
                                _ => dir * 9f,
                            };
                            hx = playerPos.X + offset.X;
                            hy = playerPos.Y + offset.Y;
                        }
                        else if (bursts == 4 && sk.RadiusStepPerBurst <= 0f)
                        {
                            // 4 staggered sky beams (Geonor Winter Solstice)
                            var ang = b * (MathF.PI * 0.5f) + (float)(_rng.NextDouble() * 0.6);
                            var offR = b == 0 ? 0f : 7.5f;
                            hx = playerPos.X + MathF.Cos(ang) * offR;
                            hy = playerPos.Y + MathF.Sin(ang) * offR;
                        }

                        var visAt = now + delay;
                        var extraStartup = sk.RadiusStepPerBurst > 0f ? (long)(b * 180) : 0L;
                        var detAt = visAt + (long)sk.StartupMs + extraStartup;
                        var trackUntil = sk.TrackUntilRatio > 0f
                            ? visAt + (long)(sk.StartupMs * Math.Clamp(sk.TrackUntilRatio, 0.1f, 0.85f))
                            : -1L;

                        ctx.SpawnHazard(new StrictHazardSpec(
                            Id: hazId,
                            Metadata: meta,
                            X: hx, Y: hy,
                            Radius: radius,
                            VisibleAtMs: visAt,
                            DetonateAtMs: detAt,
                            FadeAtMs: detAt + 400,
                            Damage: scaledDmg,
                            TrackPlayerOnSpawn: b == 0,
                            SkillTag: sk.Id,
                            Element: sk.Element,
                            TrackUntilMs: trackUntil,
                            CullBelowHpPct: sk.CullBelowHpPct,
                            VisualScaleOverride: sk.VisualScaleOverride,
                            DodgeIframeAvoidable: sk.DodgeIframeAvoidable));
                    }
                    if (!sk.IndependentOfBossAction)
                        _bossBusyUntilMs = now + 750;
                    break;
                }

                case "DegenPool":
                {
                    var dur = Math.Max(3000, sk.PoolDurationMs);
                    var tickInt = Math.Max(300, sk.PoolTickIntervalMs);
                    var tickDmg = ScaleDmg(sk.PoolTickDamage > 0 ? sk.PoolTickDamage : sk.Damage);
                    var meta = string.IsNullOrEmpty(sk.EffectMetadata)
                        ? $"Metadata/Effects/Spells/ground_effects/{sk.Id}"
                        : sk.EffectMetadata;
                    ctx.SpawnHazard(new StrictHazardSpec(
                        Id: ++_nextHazardId,
                        Metadata: meta,
                        X: playerPos.X, Y: playerPos.Y,
                        Radius: sk.WidthOrRadius,
                        VisibleAtMs: now,
                        DetonateAtMs: now + (long)sk.StartupMs,
                        FadeAtMs: now + (long)sk.StartupMs + dur,
                        Damage: tickDmg,
                        TrackPlayerOnSpawn: true,
                        SkillTag: sk.Id,
                        Element: sk.Element,
                        TickIntervalMs: tickInt,
                        SlowMultiplier: sk.SlowMultiplier > 0 ? sk.SlowMultiplier : 1f));
                    if (!sk.IndependentOfBossAction)
                        _bossBusyUntilMs = now + 700;
                    break;
                }

                case "ProjectileVolley":
                {
                    int cnt = Math.Max(1, sk.BurstCount);
                    var baseAng = MathF.Atan2(dir.Y, dir.X);
                    var meta = string.IsNullOrEmpty(sk.EffectMetadata)
                        ? $"Metadata/Projectiles/{sk.Id}"
                        : sk.EffectMetadata;
                    for (int i = 0; i < cnt; i++)
                    {
                        var spread = cnt == 1 ? 0f : (-0.28f + 0.56f * i / (cnt - 1));
                        var ang = baseAng + spread;
                        ctx.SpawnHostileProjectile(new StrictHostileProjectileSpec(
                            Id: ++_nextProjId, Metadata: meta,
                            SpawnX: bv.X, SpawnY: bv.Y,
                            Speed: MathF.Max(26f, sk.ProjectileSpeed), HitRadius: sk.ProjectileHitRadius,
                            SpawnAtMs: now + i * 160,
                            Damage: scaledDmg, AimAtPlayerOnSpawn: i == 0,
                            FixedDirX: MathF.Cos(ang), FixedDirY: MathF.Sin(ang),
                            MaxRange: 62f, SkillTag: sk.Id, Element: sk.Element));
                    }
                    // Also spawn mortar landing impact circle near player
                    if (sk.WidthOrRadius > 1f)
                    {
                        ctx.SpawnHazard(new StrictHazardSpec(
                            Id: ++_nextHazardId,
                            Metadata: "Metadata/Effects/Spells/ground_effects/SpiritMortarImpact",
                            X: playerPos.X, Y: playerPos.Y, Radius: sk.WidthOrRadius,
                            VisibleAtMs: now + 200, DetonateAtMs: now + 1150, FadeAtMs: now + 1500,
                            Damage: scaledDmg, TrackPlayerOnSpawn: true,
                            SkillTag: sk.Id, Element: sk.Element, DodgeIframeAvoidable: true));
                    }
                    _bossBusyUntilMs = now + 850;
                    break;
                }

                case "BoneWallCage":
                {
                    // Spawn destructible bone wall adds flanking player + delayed inner sword rain!
                    ExecuteSummonAdds(ctx, bv, sk);
                    ctx.SpawnHazard(new StrictHazardSpec(
                        Id: ++_nextHazardId,
                        Metadata: string.IsNullOrEmpty(sk.EffectMetadata) ? "Metadata/Effects/Spells/ground_effects/GSWifeMonsterBoneStorm" : sk.EffectMetadata,
                        X: playerPos.X, Y: playerPos.Y, Radius: sk.WidthOrRadius,
                        VisibleAtMs: now + 150,
                        DetonateAtMs: now + (long)sk.StartupMs,
                        FadeAtMs: now + (long)sk.StartupMs + 450,
                        Damage: scaledDmg,
                        TrackPlayerOnSpawn: false,
                        SkillTag: sk.Id,
                        Element: sk.Element,
                        DodgeIframeAvoidable: sk.DodgeIframeAvoidable));
                    _bossBusyUntilMs = now + 950;
                    break;
                }

                case "SummonAdds":
                {
                    ExecuteSummonAdds(ctx, bv, sk);
                    if (!sk.IndependentOfBossAction)
                        _bossBusyUntilMs = now + 650;
                    break;
                }

                case "RitualCurse":
                {
                    var warnEnd = now + Math.Max(600, sk.CurseWarnMs);
                    var activeEnd = warnEnd + Math.Max(800, sk.CurseActiveMs);
                    _activeCurses.Add(new ActiveCurseState(
                        skillId: sk.Id,
                        element: sk.Element,
                        mode: sk.CurseMode,
                        warnEndMs: warnEnd,
                        activeEndMs: activeEnd,
                        moveThreshold: sk.CurseMoveThresholdCells,
                        damage: scaledDmg));
                    if (!sk.IndependentOfBossAction)
                        _bossBusyUntilMs = now + 700;
                    break;
                }
            }
        }

        private void ExecuteSummonAdds(BossArenaSimContext ctx, BossArenaEnemyView bv, BossSkillModuleSpec sk)
        {
            int alive = CountAliveAdds(ctx, sk.AddMetadata);
            int toSpawn = Math.Min(Math.Max(1, sk.AddCount), Math.Max(0, Math.Max(1, sk.AddMaxAlive) - alive));
            bool isCage = sk.Kind.Equals("BoneWallCage", StringComparison.OrdinalIgnoreCase);
            bool isStationaryTotem = !isCage && sk.AddMoveSpeed <= 0.1f && sk.AddPulseDamage > 0;
            var anchor = isCage || isStationaryTotem
                ? ctx.PlayerPos
                : new NumVec2(bv.X * 0.35f + ctx.PlayerPos.X * 0.65f, bv.Y * 0.35f + ctx.PlayerPos.Y * 0.65f);

            for (int i = 0; i < toSpawn; i++)
            {
                var ang = (float)(_rng.NextDouble() * Math.PI * 2.0);
                var rad = isCage ? 7.5f : (isStationaryTotem ? 12.5f : 11f);
                var sx = anchor.X + MathF.Cos(ang) * rad;
                var sy = anchor.Y + MathF.Sin(ang) * rad;
                if (!ctx.TryFindWalkableNear(sx, sy, 8f, out var pt)) continue;

                var addId = ++_nextAddId;
                ctx.SpawnEnemy(new StrictEnemySpec(
                    Id: addId,
                    Metadata: string.IsNullOrEmpty(sk.AddMetadata) ? $"Metadata/Monsters/BossAdd/{sk.Id}" : sk.AddMetadata,
                    X: pt.X, Y: pt.Y,
                    HpMax: Math.Max(50, sk.AddHp),
                    IsBoss: false,
                    Rarity: Poe2Live.Rarity.Normal,
                    MoveSpeed: sk.AddMoveSpeed,
                    MeleeDamage: sk.AddMeleeDamage,
                    MeleeIntervalMs: 1100,
                    MeleeElement: sk.Element));

                _trackedAdds.Add(new TrackedAddState(
                    enemyId: addId,
                    skillId: sk.Id,
                    element: sk.Element,
                    pulseDamage: ScaleDmg(sk.AddPulseDamage),
                    pulseIntervalMs: Math.Max(500, sk.AddPulseIntervalMs),
                    explodeTriggerDist: sk.AddExplodeTriggerDist,
                    explodeRadius: sk.AddExplodeRadius,
                    explodeDamage: ScaleDmg(sk.AddExplodeDamage),
                    grantFlaskOnKill: sk.GrantFlaskOnKill,
                    spawnedAtMs: ctx.VirtualMs));
            }
        }

        private void StepTrackedAdds(BossArenaSimContext ctx, int dtMs)
        {
            for (int i = _trackedAdds.Count - 1; i >= 0; i--)
            {
                var add = _trackedAdds[i];
                var view = ctx.GetEnemy(add.EnemyId);
                if (view is not { IsAlive: true } av)
                {
                    _trackedAdds.RemoveAt(i);
                    continue;
                }

                // Totem aura pulse (AfflictionTotem)
                if (add.PulseDamage > 0)
                {
                    add.PulseAccumMs += dtMs;
                    if (add.PulseAccumMs >= add.PulseIntervalMs)
                    {
                        add.PulseAccumMs -= add.PulseIntervalMs;
                        var d = NumVec2.Distance(ctx.PlayerPos, new NumVec2(av.X, av.Y));
                        if (d <= 55f)
                        {
                            ctx.ApplySkillDamageToPlayer(add.PulseDamage, add.Element, add.SkillId, unavoidableByIframe: true);
                            if (ctx.PlayerDead) return;
                        }
                    }
                }

                // Volatile exploding add (VolatileToads)
                if (add.ExplodeTriggerDist > 0f && add.ExplodeDamage > 0)
                {
                    var d = NumVec2.Distance(ctx.PlayerPos, new NumVec2(av.X, av.Y));
                    if (d <= add.ExplodeTriggerDist || (ctx.VirtualMs - add.SpawnedAtMs) >= 5200)
                    {
                        ctx.KillEnemySilently(add.EnemyId);
                        _trackedAdds.RemoveAt(i);
                        ctx.SpawnHazard(new StrictHazardSpec(
                            Id: ++_nextHazardId,
                            Metadata: "Metadata/Effects/Spells/ground_effects/VolatileToadExplode",
                            X: av.X, Y: av.Y, Radius: add.ExplodeRadius,
                            VisibleAtMs: ctx.VirtualMs,
                            DetonateAtMs: ctx.VirtualMs + 480,
                            FadeAtMs: ctx.VirtualMs + 820,
                            Damage: add.ExplodeDamage,
                            SkillTag: add.SkillId,
                            Element: add.Element,
                            DodgeIframeAvoidable: true));
                    }
                }
            }
        }

        private void StepActiveCurses(BossArenaSimContext ctx, int dtMs)
        {
            var now = ctx.VirtualMs;
            for (int i = _activeCurses.Count - 1; i >= 0; i--)
            {
                var c = _activeCurses[i];
                if (now < c.WarnEndMs) continue;

                if (!c.ActiveStarted)
                {
                    c.ActiveStarted = true;
                    c.LastPos = ctx.PlayerPos;
                    c.CumulativeMove = 0f;
                }
                else
                {
                    var delta = NumVec2.Distance(ctx.PlayerPos, c.LastPos);
                    c.CumulativeMove += delta;
                    c.LastPos = ctx.PlayerPos;
                }

                if (c.Mode.Equals("StandStill", StringComparison.OrdinalIgnoreCase))
                {
                    if (!c.Punished && c.CumulativeMove > c.MoveThreshold)
                    {
                        c.Punished = true;
                        ctx.ApplySkillDamageToPlayer(c.Damage, c.Element, c.SkillId, unavoidableByIframe: true);
                        if (ctx.PlayerDead) return;
                    }
                }

                if (now >= c.ActiveEndMs)
                {
                    if (c.Mode.Equals("KeepMoving", StringComparison.OrdinalIgnoreCase) && !c.Punished && c.CumulativeMove < c.MoveThreshold)
                    {
                        c.Punished = true;
                        ctx.ApplySkillDamageToPlayer(c.Damage, c.Element, c.SkillId, unavoidableByIframe: true);
                        if (ctx.PlayerDead) return;
                    }
                    _activeCurses.RemoveAt(i);
                }
            }
        }

        private int CountAliveAdds(BossArenaSimContext ctx, string addMetadata)
        {
            int count = 0;
            var enemies = ctx.GetEnemies();
            for (int i = 0; i < enemies.Count; i++)
            {
                var e = enemies[i];
                if (e.IsAlive && !e.IsBoss && e.Metadata.Equals(addMetadata, StringComparison.OrdinalIgnoreCase))
                    count++;
            }
            return count;
        }

        private int ScaleDmg(int raw) => raw <= 0 ? 0 : Math.Max(1, (int)MathF.Round(raw * _damageMult));

        private void RecordTrigger(string skillId)
            => _skillTriggers[skillId] = _skillTriggers.GetValueOrDefault(skillId) + 1;

        private sealed class TrackedAddState(
            uint enemyId, string skillId, string element,
            int pulseDamage, int pulseIntervalMs,
            float explodeTriggerDist, float explodeRadius, int explodeDamage,
            bool grantFlaskOnKill, long spawnedAtMs)
        {
            public uint EnemyId { get; } = enemyId;
            public string SkillId { get; } = skillId;
            public string Element { get; } = element;
            public int PulseDamage { get; } = pulseDamage;
            public int PulseIntervalMs { get; } = pulseIntervalMs;
            public int PulseAccumMs { get; set; }
            public float ExplodeTriggerDist { get; } = explodeTriggerDist;
            public float ExplodeRadius { get; } = explodeRadius;
            public int ExplodeDamage { get; } = explodeDamage;
            public bool GrantFlaskOnKill { get; } = grantFlaskOnKill;
            public long SpawnedAtMs { get; } = spawnedAtMs;
        }

        private sealed class ActiveCurseState(
            string skillId, string element, string mode,
            long warnEndMs, long activeEndMs, float moveThreshold, int damage)
        {
            public string SkillId { get; } = skillId;
            public string Element { get; } = element;
            public string Mode { get; } = mode;
            public long WarnEndMs { get; } = warnEndMs;
            public long ActiveEndMs { get; } = activeEndMs;
            public float MoveThreshold { get; } = moveThreshold;
            public int Damage { get; } = damage;
            public bool ActiveStarted { get; set; }
            public bool Punished { get; set; }
            public NumVec2 LastPos { get; set; }
            public float CumulativeMove { get; set; }
        }

        private readonly record struct ScheduledSubEvent(long AtMs, Action<BossArenaSimContext> Action);
    }
}
