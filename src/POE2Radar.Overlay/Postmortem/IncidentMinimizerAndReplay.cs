using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using GameVec3 = POE2Radar.Core.Game.Vector3;
using NumVec2 = System.Numerics.Vector2;
using POE2Radar.Core.Combat;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Overlay.Combat;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Simulation;

namespace POE2Radar.Overlay.Postmortem;

public static partial class IncidentMinimizerAndReplay
{
    private const int DefaultArenaSize = 120;
    private const int DefaultArenaBorder = 2;
    private const float DefaultArenaCenter = 60f;
    private const float DefaultArenaMinCoord = 6f;
    private const float DefaultArenaMaxCoord = 114f;
    private const float UnknownVisualMaxDistCells = 45f;
    private const float MinProjectileSpeedCellsPerSec = 8f;

    private static readonly string[] ProjectileKeywords =
    [
        "Projectile", "Arrow", "Orb", "Bolt", "Barrage",
    ];

    private static readonly string[] GroundHazardKeywords =
    [
        "GroundEffect", "ground_effect", "Volatile", "Slam",
        "Explosion", "Beam", "Nova", "Pool", "Fire", "Lightning",
    ];

    private static readonly string[] ChargeDashKeywords =
    [
        "charge", "dash", "lunge",
    ];

    internal static readonly JsonSerializerOptions FixtureJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Converters = { new JsonStringEnumConverter() },
    };

    [GeneratedRegex(@"^[A-Za-z0-9_.-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeIdRegex();

    internal static string SanitizeSafeId(string? raw, string fallback)
    {
        var trimmed = Path.GetFileName((raw ?? "").Trim());
        if (string.IsNullOrEmpty(trimmed))
            return fallback;

        var sb = new StringBuilder(trimmed.Length);
        foreach (var ch in trimmed)
        {
            if ((ch >= 'A' && ch <= 'Z')
                || (ch >= 'a' && ch <= 'z')
                || (ch >= '0' && ch <= '9')
                || ch is '_' or '-' or '.')
            {
                sb.Append(ch);
            }
            else
            {
                sb.Append('_');
            }
        }

        var cleaned = sb.ToString().Trim('.');
        if (string.IsNullOrEmpty(cleaned) || cleaned.Contains("..", StringComparison.Ordinal) || !SafeIdRegex().IsMatch(cleaned))
            return fallback;
        return cleaned;
    }

    internal static bool IsSafeIdStrict(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        var trimmed = id.Trim();
        if (trimmed != Path.GetFileName(trimmed)) return false;
        if (trimmed is "." or ".." || trimmed.Contains("..", StringComparison.Ordinal)) return false;
        return SafeIdRegex().IsMatch(trimmed);
    }

    public static MinimizedReplayFixture MinimizeToFixture(
        IncidentBundle bundle,
        long maxWindowMs = 5000,
        float relevanceRadiusCells = 60f)
    {
        ArgumentNullException.ThrowIfNull(bundle);

        maxWindowMs = Math.Max(250, maxWindowMs);
        relevanceRadiusCells = Math.Max(5f, relevanceRadiusCells);

        var allFrames = bundle.Frames ?? Array.Empty<FlightRecorderFrame>();
        var originalFrameCount = allFrames.Count;

        var originalEntityIds = new HashSet<uint>();
        for (int i = 0; i < allFrames.Count; i++)
        {
            var ents = allFrames[i].Entities;
            if (ents is null) continue;
            for (int j = 0; j < ents.Count; j++)
                originalEntityIds.Add(ents[j].Id);
        }

        long endMs = 0;
        if (allFrames.Count > 0)
        {
            if (bundle.TriggerKind == IncidentTriggerKind.PlayerDeath)
            {
                FlightRecorderFrame? deathFrame = null;
                for (int i = 0; i < allFrames.Count; i++)
                {
                    if (allFrames[i].IsDead)
                    {
                        deathFrame = allFrames[i];
                        break;
                    }
                }
                endMs = deathFrame?.VirtualMs ?? allFrames[^1].VirtualMs;
            }
            else
            {
                endMs = allFrames[^1].VirtualMs;
            }
        }

        var cutStartMs = endMs - maxWindowMs;
        var slicedFrames = new List<FlightRecorderFrame>();
        for (int i = 0; i < allFrames.Count; i++)
        {
            var f = allFrames[i];
            if (f.VirtualMs >= cutStartMs && f.VirtualMs <= endMs)
                slicedFrames.Add(f);
        }

        if (slicedFrames.Count == 0 && allFrames.Count > 0)
            slicedFrames.Add(allFrames[^1]);

        var windowStartMs = slicedFrames.Count > 0 ? slicedFrames[0].VirtualMs : Math.Max(0, cutStartMs);
        var windowDurationMs = Math.Max(0, endMs - windowStartMs);

        var relevantEntityIds = new HashSet<uint>();
        for (int i = 0; i < slicedFrames.Count; i++)
        {
            var f = slicedFrames[i];
            var ents = f.Entities;
            if (ents is null) continue;
            for (int j = 0; j < ents.Count; j++)
            {
                var e = ents[j];
                var dist = float.Hypot(e.X - f.PlayerX, e.Y - f.PlayerY);
                if (dist <= relevanceRadiusCells)
                    relevantEntityIds.Add(e.Id);
            }
        }

        var firstPlayerX = slicedFrames.Count > 0 ? slicedFrames[0].PlayerX : DefaultArenaCenter;
        var firstPlayerY = slicedFrames.Count > 0 ? slicedFrames[0].PlayerY : DefaultArenaCenter;

        int gridWidth;
        int gridHeight;
        string walkableRle;
        bool reuseTerrain = false;

        if (bundle.Terrain is { Width: > 16, Height: > 16 } terrain
            && !string.IsNullOrWhiteSpace(terrain.WalkableRle))
        {
            try
            {
                _ = TerrainRle.Decode(terrain.WalkableRle, terrain.Width * terrain.Height);
                gridWidth = terrain.Width;
                gridHeight = terrain.Height;
                walkableRle = terrain.WalkableRle;
                reuseTerrain = true;
            }
            catch
            {
                gridWidth = DefaultArenaSize;
                gridHeight = DefaultArenaSize;
                walkableRle = TerrainRle.Encode(BuildOpenArena(DefaultArenaSize, DefaultArenaSize, DefaultArenaBorder));
            }
        }
        else
        {
            gridWidth = DefaultArenaSize;
            gridHeight = DefaultArenaSize;
            walkableRle = TerrainRle.Encode(BuildOpenArena(DefaultArenaSize, DefaultArenaSize, DefaultArenaBorder));
        }

        (float X, float Y) NormalizePos(float x, float y)
        {
            if (reuseTerrain)
            {
                return (
                    Math.Clamp(x, 2f, Math.Max(2f, gridWidth - 3f)),
                    Math.Clamp(y, 2f, Math.Max(2f, gridHeight - 3f)));
            }

            return (
                Math.Clamp(DefaultArenaCenter + (x - firstPlayerX), DefaultArenaMinCoord, DefaultArenaMaxCoord),
                Math.Clamp(DefaultArenaCenter + (y - firstPlayerY), DefaultArenaMinCoord, DefaultArenaMaxCoord));
        }

        var (spawnX, spawnY) = reuseTerrain
            ? NormalizePos(firstPlayerX, firstPlayerY)
            : (DefaultArenaCenter, DefaultArenaCenter);

        int observedHpMax = 0;
        float observedManaMax = 0f;
        for (int i = 0; i < slicedFrames.Count; i++)
        {
            if (slicedFrames[i].HpMax > observedHpMax) observedHpMax = slicedFrames[i].HpMax;
            if (slicedFrames[i].ManaMax > observedManaMax) observedManaMax = slicedFrames[i].ManaMax;
        }
        var playerHpMax = observedHpMax > 0 ? observedHpMax : 240;
        var playerManaMax = observedManaMax > 0f ? (int)MathF.Round(observedManaMax) : 120;

        var entityTracks = new Dictionary<uint, List<(long RelMs, RecordedEntityState Entity)>>();
        var unknownVisualTracks = new Dictionary<uint, (RecordedUnknownVisual First, long FirstRelMs, long LastRelMs)>();

        for (int i = 0; i < slicedFrames.Count; i++)
        {
            var f = slicedFrames[i];
            var relMs = Math.Max(0, f.VirtualMs - windowStartMs);

            if (f.Entities is not null)
            {
                for (int j = 0; j < f.Entities.Count; j++)
                {
                    var e = f.Entities[j];
                    if (!relevantEntityIds.Contains(e.Id)) continue;
                    if (!entityTracks.TryGetValue(e.Id, out var list))
                    {
                        list = new List<(long RelMs, RecordedEntityState Entity)>();
                        entityTracks[e.Id] = list;
                    }
                    list.Add((relMs, e));
                }
            }

            if (f.UnknownVisuals is not null)
            {
                for (int j = 0; j < f.UnknownVisuals.Count; j++)
                {
                    var uv = f.UnknownVisuals[j];
                    if (float.Hypot(uv.X - f.PlayerX, uv.Y - f.PlayerY) > UnknownVisualMaxDistCells)
                        continue;

                    if (unknownVisualTracks.TryGetValue(uv.EntityId, out var existing))
                    {
                        unknownVisualTracks[uv.EntityId] = (
                            existing.First,
                            Math.Min(existing.FirstRelMs, relMs),
                            Math.Max(existing.LastRelMs, relMs));
                    }
                    else
                    {
                        unknownVisualTracks[uv.EntityId] = (uv, relMs, relMs);
                    }
                }
            }
        }

        var enemies = new List<StrictEnemySpec>();
        var hazards = new List<StrictHazardSpec>();
        var projectiles = new List<StrictHostileProjectileSpec>();

        foreach (var (_, observations) in entityTracks.OrderBy(kv => kv.Key))
        {
            if (observations.Count == 0) continue;

            var firstObs = observations[0];
            var lastObs = observations[^1];
            var first = firstObs.Entity;
            if (first.IsFriendly) continue;

            var avgSpeed = ComputeAverageSpeed(observations);
            var totalDisp = float.Hypot(lastObs.Entity.X - first.X, lastObs.Entity.Y - first.Y);
            var spanSec = (lastObs.RelMs - firstObs.RelMs) / 1000f;
            var netSpeed = spanSec > 0.001f ? totalDisp / spanSec : 0f;
            var projectileSpeed = MathF.Max(avgSpeed, netSpeed);

            if (!first.IsBoss
                && ContainsAnyIgnoreCase(first.Metadata, ProjectileKeywords)
                && observations.Count >= 2
                && projectileSpeed >= MinProjectileSpeedCellsPerSec)
            {
                var (sx, sy) = NormalizePos(first.X, first.Y);
                var dx = lastObs.Entity.X - first.X;
                var dy = lastObs.Entity.Y - first.Y;
                var len = float.Hypot(dx, dy);
                var dirX = len > 0.001f ? dx / len : 1f;
                var dirY = len > 0.001f ? dy / len : 0f;
                var scale = first.Scale > 0.01f ? first.Scale : 1f;

                projectiles.Add(new StrictHostileProjectileSpec(
                    Id: first.Id,
                    Metadata: first.Metadata,
                    SpawnX: sx,
                    SpawnY: sy,
                    Speed: Math.Clamp(projectileSpeed, MinProjectileSpeedCellsPerSec, 95f),
                    HitRadius: Math.Clamp(scale * 2.5f, 1.8f, 5.0f),
                    SpawnAtMs: Math.Max(100, firstObs.RelMs),
                    Damage: Math.Max(120, playerHpMax / 2),
                    AimAtPlayerOnSpawn: false,
                    FixedDirX: dirX,
                    FixedDirY: dirY,
                    MaxRange: 80f));
                continue;
            }

            if (!first.IsBoss && IsStaticGroundHazard(first))
            {
                var (hx, hy) = NormalizePos(first.X, first.Y);
                var visibleAt = Math.Max(100, firstObs.RelMs);
                var scale = first.Scale > 0.01f ? first.Scale : 1f;
                hazards.Add(new StrictHazardSpec(
                    Id: first.Id,
                    Metadata: first.Metadata,
                    X: hx,
                    Y: hy,
                    Radius: Math.Clamp(scale * 8f, 8f, 14f),
                    VisibleAtMs: visibleAt,
                    DetonateAtMs: visibleAt + 650,
                    FadeAtMs: visibleAt + 1300,
                    Damage: Math.Max(140, playerHpMax / 2)));
                continue;
            }

            var isBoss = observations.Any(o => o.Entity.IsBoss);
            var isMonster = string.Equals(first.Category, "Monster", StringComparison.OrdinalIgnoreCase);
            if (!isMonster && !isBoss) continue;

            var (ex, ey) = NormalizePos(first.X, first.Y);
            var hpMax = 300;
            for (int i = 0; i < observations.Count; i++)
            {
                var obsHp = Math.Max(observations[i].Entity.HpMax, observations[i].Entity.HpCur);
                if (obsHp > hpMax) hpMax = obsHp;
            }

            var rarity = Enum.TryParse<Poe2Live.Rarity>(first.Rarity, ignoreCase: true, out var parsedRarity)
                ? parsedRarity
                : (isBoss ? Poe2Live.Rarity.Unique : Poe2Live.Rarity.Normal);

            var bossActions = ExtractBossActions(observations, playerHpMax);

            enemies.Add(new StrictEnemySpec(
                Id: first.Id,
                Metadata: first.Metadata,
                X: ex,
                Y: ey,
                HpMax: hpMax,
                IsBoss: isBoss,
                Rarity: rarity,
                MoveSpeed: Math.Clamp(avgSpeed, 0f, 28f),
                BossActions: bossActions.Count > 0 ? bossActions : null));
        }

        var unknownVisuals = new List<StrictUnknownVisualSpec>(unknownVisualTracks.Count);
        foreach (var (_, track) in unknownVisualTracks.OrderBy(kv => kv.Key))
        {
            var (ux, uy) = NormalizePos(track.First.X, track.First.Y);
            var spawnAt = Math.Max(50, track.FirstRelMs);
            var expireAt = Math.Max(spawnAt + 900, track.LastRelMs + 400);
            unknownVisuals.Add(new StrictUnknownVisualSpec(
                EntityId: track.First.EntityId,
                Metadata: track.First.Metadata,
                X: ux,
                Y: uy,
                Scale: track.First.Scale > 0.01f ? track.First.Scale : 1f,
                SpawnAtMs: spawnAt,
                ExpireAtMs: expireAt));
        }

        var safeIncidentId = SanitizeSafeId(bundle.IncidentId, "incident");
        return new MinimizedReplayFixture(
            FixtureId: $"fix_{safeIncidentId}",
            SourceIncidentId: bundle.IncidentId,
            CreatedAtUtc: DateTime.UtcNow,
            WindowStartMs: windowStartMs,
            WindowEndMs: endMs,
            WindowDurationMs: windowDurationMs,
            OriginalFrameCount: originalFrameCount,
            MinimizedFrameCount: slicedFrames.Count,
            OriginalEntityCount: originalEntityIds.Count,
            MinimizedEntityCount: relevantEntityIds.Count,
            AreaCode: bundle.AreaCode,
            AreaHash: bundle.AreaHash,
            GridWidth: gridWidth,
            GridHeight: gridHeight,
            WalkableRle: walkableRle,
            SpawnX: spawnX,
            SpawnY: spawnY,
            PlayerHpMax: playerHpMax,
            PlayerManaMax: playerManaMax,
            Enemies: enemies,
            Hazards: hazards,
            HostileProjectiles: projectiles,
            UnknownVisuals: unknownVisuals,
            ExpectedTriggerKind: bundle.TriggerKind,
            SourceScriptName: bundle.ScriptName,
            SourceScriptLine: bundle.ScriptLine);
    }

    public static StrictScenarioConfig BuildScenarioConfig(
        MinimizedReplayFixture fixture,
        CombatStrategyProfile? referenceProfile = null)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        int width = fixture.GridWidth > 4 ? fixture.GridWidth : DefaultArenaSize;
        int height = fixture.GridHeight > 4 ? fixture.GridHeight : DefaultArenaSize;
        byte[] walkable;
        if (!string.IsNullOrWhiteSpace(fixture.WalkableRle) && fixture.GridWidth > 4 && fixture.GridHeight > 4)
        {
            walkable = TerrainRle.Decode(fixture.WalkableRle, width * height);
        }
        else
        {
            width = DefaultArenaSize;
            height = DefaultArenaSize;
            walkable = BuildOpenArena(width, height, DefaultArenaBorder);
        }

        var skillBar = BuildSkillBar(referenceProfile);
        var budgetMs = Math.Clamp(fixture.WindowDurationMs + 2500, 3500, 9000);
        var playerHpMax = Math.Max(100, fixture.PlayerHpMax);
        var playerManaMax = Math.Max(60, fixture.PlayerManaMax);

        return new StrictScenarioConfig(
            Name: fixture.FixtureId,
            AreaCode: string.IsNullOrWhiteSpace(fixture.AreaCode) ? "PostmortemArena" : fixture.AreaCode,
            AreaHash: fixture.AreaHash != 0 ? fixture.AreaHash : 0x504D0001u,
            Seed: ComputeDeterministicSeed(fixture.FixtureId),
            GridWidth: width,
            GridHeight: height,
            Walkable: walkable,
            SpawnX: Math.Clamp(fixture.SpawnX, 2f, Math.Max(2f, width - 3f)),
            SpawnY: Math.Clamp(fixture.SpawnY, 2f, Math.Max(2f, height - 3f)),
            PlayerHpMax: playerHpMax,
            PlayerManaStart: playerManaMax,
            PlayerManaMax: playerManaMax,
            Enemies: fixture.Enemies ?? Array.Empty<StrictEnemySpec>(),
            Hazards: fixture.Hazards ?? Array.Empty<StrictHazardSpec>(),
            UseProjectileFlight: true,
            SkillBar: skillBar,
            BudgetMs: budgetMs,
            HostileProjectiles: fixture.HostileProjectiles,
            UnknownVisuals: fixture.UnknownVisuals);
    }

    public static CounterfactualReplayResult RunCounterfactualReplay(
        MinimizedReplayFixture fixture,
        CombatStrategyProfile baselineProfile,
        CombatStrategyProfile candidateProfile,
        string? tempWorkDir = null)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        ArgumentNullException.ThrowIfNull(baselineProfile);
        ArgumentNullException.ThrowIfNull(candidateProfile);

        var ownsTempDir = string.IsNullOrWhiteSpace(tempWorkDir);
        var rootDir = ownsTempDir
            ? Path.Combine(Path.GetTempPath(), "poe2radar_cf_" + Guid.NewGuid().ToString("N"))
            : tempWorkDir!;

        Directory.CreateDirectory(rootDir);
        try
        {
            var baseDir = Path.Combine(rootDir, "baseline_" + Guid.NewGuid().ToString("N")[..6]);
            var candDir = Path.Combine(rootDir, "candidate_" + Guid.NewGuid().ToString("N")[..6]);

            var baseM = RunProfileOnFixture(fixture, baselineProfile, baseDir, sessionId: 1);
            var candM = RunProfileOnFixture(fixture, candidateProfile, candDir, sessionId: 2);

            var baselineTotalHits = baseM.AvoidableHazardsHit + baseM.BossActionHazardsHit + baseM.HostileProjectilesHit;
            var candTotalHits = candM.AvoidableHazardsHit + candM.BossActionHazardsHit + candM.HostileProjectilesHit;

            var candidateSurvived = !candM.PlayerDied;
            var improved = (baseM.PlayerDied && !candM.PlayerDied)
                || (!candM.PlayerDied && candTotalHits < baselineTotalHits)
                || (baseM.PlayerDied == candM.PlayerDied && candTotalHits < baselineTotalHits);

            var deltaSummary =
                $"baseline(died={baseM.PlayerDied},hits={baselineTotalHits}[haz={baseM.AvoidableHazardsHit},boss={baseM.BossActionHazardsHit},proj={baseM.HostileProjectilesHit}])" +
                $" -> candidate(died={candM.PlayerDied},hits={candTotalHits}[haz={candM.AvoidableHazardsHit},boss={candM.BossActionHazardsHit},proj={candM.HostileProjectilesHit}])" +
                $"; survived={candidateSurvived}, improved={improved}";

            return new CounterfactualReplayResult(
                FixtureId: fixture.FixtureId,
                BaselineProfileId: baselineProfile.Id,
                CandidateProfileId: candidateProfile.Id,
                BaselineDied: baseM.PlayerDied,
                BaselineHazardsHit: baseM.AvoidableHazardsHit,
                BaselineBossActionHits: baseM.BossActionHazardsHit,
                BaselineProjectileHits: baseM.HostileProjectilesHit,
                CandidateDied: candM.PlayerDied,
                CandidateHazardsHit: candM.AvoidableHazardsHit,
                CandidateBossActionHits: candM.BossActionHazardsHit,
                CandidateProjectileHits: candM.HostileProjectilesHit,
                CandidateSurvived: candidateSurvived,
                ImprovedOverBaseline: improved,
                DeltaSummary: deltaSummary,
                BaselineMetrics: baseM,
                CandidateMetrics: candM);
        }
        finally
        {
            if (ownsTempDir)
                TryDeleteDirectory(rootDir);
        }
    }

    internal static StrictSimulationMetrics RunProfileOnFixture(
        MinimizedReplayFixture fixture,
        CombatStrategyProfile profile,
        string isolatedHubDir,
        long sessionId)
    {
        var cfg = BuildScenarioConfig(fixture, profile);
        var hub = CombatConfigHub.CreateIsolated(isolatedHubDir);
        var savedProfile = hub.Profiles.Save(profile);
        hub.SetManualProfile(savedProfile.Id, CombatConfigMode.ManualLocked);

        var sim = new StrictCombatSimulator(cfg);
        var svc = new UnifiedCombatService(hub, sim.Clock);
        var session = new CombatSessionState(sessionId, sim.Clock);
        using var arbiter = new InputArbiter(sim.Input, sim.Clock);

        var isBoss = fixture.Enemies.Any(e => e.IsBoss);
        var spec = new CombatEngagementSpec(
            Caller: fixture.FixtureId,
            IsBossEncounter: isBoss,
            EngageRadius: Math.Clamp(profile.Range.EngageRadius, 30f, 65f),
            AllowChase: true,
            DodgeHazards: profile.Evasion.Enabled,
            AutoResurrect: false,
            TimeoutMs: (int)cfg.BudgetMs);

        svc.RunEncounterLoop(
            sim,
            arbiter,
            spec,
            session,
            dryRun: false,
            disableAutoFlask: false,
            ct: CancellationToken.None);

        // If the encounter loop exited early (e.g., hazard-only fixture or enemies died before delayed AoE),
        // continue running closed-loop survival ticks until scheduled threats resolve or budget ends.
        var maxThreatEndMs = ComputeMaxScheduledThreatMs(fixture);
        var tailUntilMs = Math.Min(cfg.BudgetMs, maxThreatEndMs + 150);
        if (!sim.IsPlayerDead && sim.VirtualElapsedMs < tailUntilMs)
        {
            var world = new WorldModel(sim.Clock);
            while (!sim.IsPlayerDead && sim.VirtualElapsedMs < tailUntilMs)
            {
                var snap = sim.GetSnapshot();
                world.Update(new WorldFrameInput(
                    InGame: snap.InGame,
                    Area: new AreaIdentity(snap.AreaCode, snap.AreaHash),
                    AreaLevel: snap.AreaLevel,
                    PlayerGrid: snap.PlayerGrid,
                    Vitals: snap.Vitals,
                    Entities: snap.Entities,
                    Landmarks: snap.Landmarks,
                    Terrain: snap.Terrain,
                    NpcDialog: snap.NpcDialog,
                    Quests: snap.Quests,
                    ResurrectDialog: snap.ResurrectDialog));

                var tick = svc.EvaluateSingleTick(
                    snap,
                    world,
                    arbiter,
                    spec,
                    session,
                    sim,
                    dryRun: false,
                    disableAutoFlask: false,
                    ct: CancellationToken.None);

                var rem = (int)Math.Min(int.MaxValue, tailUntilMs - sim.VirtualElapsedMs);
                if (rem <= 0) break;
                var sleepMs = Math.Min(Math.Clamp(tick.SuggestedSleepMs, 25, 75), rem);
                sim.Clock.Sleep(sleepMs, CancellationToken.None);
            }
        }

        return sim.BuildMetrics();
    }

    private static long ComputeMaxScheduledThreatMs(MinimizedReplayFixture fixture)
    {
        long maxMs = 0;
        if (fixture.Hazards is not null)
        {
            for (int i = 0; i < fixture.Hazards.Count; i++)
                maxMs = Math.Max(maxMs, fixture.Hazards[i].FadeAtMs);
        }
        if (fixture.HostileProjectiles is not null)
        {
            for (int i = 0; i < fixture.HostileProjectiles.Count; i++)
                maxMs = Math.Max(maxMs, fixture.HostileProjectiles[i].SpawnAtMs + 1500);
        }
        return maxMs;
    }

    private static IReadOnlyDictionary<string, SimSkillSlot> BuildSkillBar(CombatStrategyProfile? referenceProfile)
    {
        var bar = new Dictionary<string, SimSkillSlot>(StringComparer.OrdinalIgnoreCase);

        if (referenceProfile is { Rotation.Count: > 0 })
        {
            foreach (var r in referenceProfile.Rotation)
            {
                if (!r.Enabled || string.IsNullOrWhiteSpace(r.Key))
                    continue;

                var key = r.Key.Trim();
                if (bar.ContainsKey(key))
                    continue;

                var isProjectile = r.DeliveryKind == SkillDeliveryKind.LinearProjectile
                    || (r.DeliveryKind == SkillDeliveryKind.Unknown
                        && (r.ProjectileSpeed > 0f
                            || r.Name.Contains("Arrow", StringComparison.OrdinalIgnoreCase)
                            || r.Name.Contains("Shot", StringComparison.OrdinalIgnoreCase)
                            || r.Name.Contains("Bolt", StringComparison.OrdinalIgnoreCase)
                            || r.Name.Contains("Projectile", StringComparison.OrdinalIgnoreCase)));

                var isBasic = string.Equals(r.Role, "basic", StringComparison.OrdinalIgnoreCase);
                var delivery = isProjectile ? SimSkillDelivery.LinearProjectile : SimSkillDelivery.GroundAoE;
                var range = r.MaxRange > 1f ? r.MaxRange : 44f;
                var manaCost = isBasic && r.MinManaPct <= 0f ? 0 : 8;
                var cdMs = Math.Max(200, r.CooldownMs);
                var projSpeed = r.ProjectileSpeed > 1f ? r.ProjectileSpeed : 68f;
                var name = string.IsNullOrWhiteSpace(r.Name) ? key : r.Name;

                bar[key] = new SimSkillSlot(
                    Name: name,
                    ManaCost: manaCost,
                    CooldownMs: cdMs,
                    Delivery: delivery,
                    ProjectileSpeed: projSpeed,
                    HitRadius: 2.3f,
                    Range: range,
                    Damage: isBasic ? 30 : 45);
            }
        }

        if (bar.Count == 0)
        {
            bar["RMB"] = new SimSkillSlot("LightningArrow", ManaCost: 8, CooldownMs: 200, Delivery: SimSkillDelivery.LinearProjectile, ProjectileSpeed: 68f, HitRadius: 2.3f, Range: 46f, Damage: 45);
            bar["Q"] = new SimSkillSlot("LightningRod", ManaCost: 8, CooldownMs: 2600, Delivery: SimSkillDelivery.GroundAoE, ProjectileSpeed: 68f, HitRadius: 3.0f, Range: 44f, Damage: 55);
            bar["T"] = new SimSkillSlot("BowShot", ManaCost: 0, CooldownMs: 200, Delivery: SimSkillDelivery.LinearProjectile, ProjectileSpeed: 68f, HitRadius: 2.3f, Range: 44f, Damage: 30);
        }

        return bar;
    }

    private static List<StrictBossActionSpec> ExtractBossActions(
        List<(long RelMs, RecordedEntityState Entity)> observations,
        int playerHpMax)
    {
        var actions = new List<StrictBossActionSpec>();
        string? lastKey = null;
        long lastTriggerRelMs = -10_000;
        float lastElapsedMs = -1f;

        for (int i = 0; i < observations.Count; i++)
        {
            var (relMs, entity) = observations[i];
            var act = entity.Action;
            if (act is null) continue;

            var skillName = string.IsNullOrWhiteSpace(act.SkillName) ? $"Skill_{act.SkillId}" : act.SkillName;
            var actionKey = $"{skillName}#{act.SkillId}";

            // Skip duplicate samples belonging to the same continuous action invocation
            if (string.Equals(actionKey, lastKey, StringComparison.OrdinalIgnoreCase)
                && relMs - lastTriggerRelMs < 1200
                && act.ElapsedMs >= lastElapsedMs - 25f)
            {
                lastElapsedMs = act.ElapsedMs;
                continue;
            }

            var shapeHint = string.IsNullOrWhiteSpace(act.ShapeHint) ? "Circle" : act.ShapeHint;
            var isChargeDash = string.Equals(shapeHint, "Line", StringComparison.OrdinalIgnoreCase)
                && ContainsAnyIgnoreCase(skillName, ChargeDashKeywords);

            actions.Add(new StrictBossActionSpec(
                TriggerAtMs: Math.Max(150, relMs),
                SkillName: skillName,
                ShapeHint: shapeHint,
                StartupMs: act.StartupMs > 0f ? act.StartupMs : 650f,
                ActiveMs: act.ActiveMs > 0f ? act.ActiveMs : 200f,
                RecoveryMs: act.RecoveryMs > 0f ? act.RecoveryMs : 450f,
                Range: act.Range > 0f ? act.Range : 24f,
                WidthOrRadius: act.WidthOrRadius > 0f ? act.WidthOrRadius : 10f,
                HalfAngleDeg: act.HalfAngleDeg > 0f ? act.HalfAngleDeg : 40f,
                Damage: Math.Max(140, playerHpMax / 2),
                IsChargeDash: isChargeDash));

            lastKey = actionKey;
            lastTriggerRelMs = relMs;
            lastElapsedMs = act.ElapsedMs;
        }

        return actions;
    }

    private static bool IsStaticGroundHazard(RecordedEntityState e)
    {
        if (e.IsFriendly || string.IsNullOrWhiteSpace(e.Metadata))
            return false;

        var cat = Enum.TryParse<Poe2Live.EntityCategory>(e.Category, ignoreCase: true, out var parsedCat)
            ? parsedCat
            : Poe2Live.EntityCategory.Other;

        if (cat is Poe2Live.EntityCategory.Npc
            or Poe2Live.EntityCategory.Chest
            or Poe2Live.EntityCategory.Transition
            or Poe2Live.EntityCategory.Player)
        {
            return false;
        }

        var dot = new Poe2Live.EntityDot(
            Id: e.Id,
            Address: 0,
            Grid: new NumVec2(e.X, e.Y),
            World: default(GameVec3),
            Category: cat,
            Metadata: e.Metadata,
            HpCur: e.HpCur,
            HpMax: e.HpMax,
            Poi: false,
            Reaction: e.IsFriendly ? (byte)1 : (byte)0,
            Rarity: Enum.TryParse<Poe2Live.Rarity>(e.Rarity, ignoreCase: true, out var rar) ? rar : Poe2Live.Rarity.NonMonster,
            Opened: false,
            IsBoss: e.IsBoss,
            IsTargetable: e.IsTargetable,
            Scale: e.Scale > 0.01f ? e.Scale : 1f,
            Rotation: e.Rotation);

        if (WorldModel.TryClassifyGroundHazard(dot, out _, out _))
            return true;

        var hazardEligibleCategory = cat == Poe2Live.EntityCategory.Other
            || (cat == Poe2Live.EntityCategory.Object && !e.IsTargetable)
            || (cat == Poe2Live.EntityCategory.Monster && !e.IsTargetable)
            || (cat == Poe2Live.EntityCategory.Monster && e.Metadata.Contains("Volatile", StringComparison.OrdinalIgnoreCase));

        return hazardEligibleCategory && ContainsAnyIgnoreCase(e.Metadata, GroundHazardKeywords);
    }

    private static float ComputeAverageSpeed(List<(long RelMs, RecordedEntityState Entity)> observations)
    {
        if (observations.Count < 2) return 0f;

        float totalDist = 0f;
        float totalSec = 0f;
        for (int i = 1; i < observations.Count; i++)
        {
            var dtMs = observations[i].RelMs - observations[i - 1].RelMs;
            if (dtMs <= 0) continue;
            totalDist += float.Hypot(
                observations[i].Entity.X - observations[i - 1].Entity.X,
                observations[i].Entity.Y - observations[i - 1].Entity.Y);
            totalSec += dtMs / 1000f;
        }

        return totalSec > 0.001f ? totalDist / totalSec : 0f;
    }

    private static byte[] BuildOpenArena(int width, int height, int border)
    {
        var grid = new byte[width * height];
        for (int y = 0; y < height; y++)
        {
            bool yWall = y < border || y >= height - border;
            for (int x = 0; x < width; x++)
            {
                bool xWall = x < border || x >= width - border;
                grid[y * width + x] = (xWall || yWall) ? (byte)0 : (byte)1;
            }
        }
        return grid;
    }

    private static bool ContainsAnyIgnoreCase(string? text, string[] keywords)
    {
        if (string.IsNullOrEmpty(text)) return false;
        for (int i = 0; i < keywords.Length; i++)
        {
            if (text.Contains(keywords[i], StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static int ComputeDeterministicSeed(string key)
    {
        unchecked
        {
            uint hash = 2166136261u;
            for (int i = 0; i < key.Length; i++)
            {
                hash ^= key[i];
                hash *= 16777619u;
            }
            return (int)(hash & 0x7FFFFFFFu);
        }
    }

    internal static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Best-effort temp cleanup
        }
    }
}

public sealed class RegressionFixtureStore
{
    private readonly string _directoryPath;
    private readonly string _normalizedRoot;
    private readonly object _lock = new();

    public string DirectoryPath => _directoryPath;

    public RegressionFixtureStore(string directoryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        _directoryPath = Path.GetFullPath(directoryPath);
        _normalizedRoot = _directoryPath.EndsWith(Path.DirectorySeparatorChar)
            ? _directoryPath
            : _directoryPath + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(_directoryPath);
    }

    public string Promote(MinimizedReplayFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        var safeId = IncidentMinimizerAndReplay.SanitizeSafeId(fixture.FixtureId, $"fix_{Guid.NewGuid().ToString("N")[..8]}");
        var normalized = string.Equals(fixture.FixtureId, safeId, StringComparison.Ordinal)
            ? fixture
            : fixture with { FixtureId = safeId };

        var path = ResolveSafePath(safeId)
            ?? throw new ArgumentException($"Invalid fixture ID '{fixture.FixtureId}'.", nameof(fixture));

        var json = JsonSerializer.Serialize(normalized, IncidentMinimizerAndReplay.FixtureJsonOptions);
        lock (_lock)
        {
            Directory.CreateDirectory(_directoryPath);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, json, Encoding.UTF8);
            File.Move(tmp, path, overwrite: true);
        }

        return path;
    }

    public IReadOnlyList<MinimizedReplayFixture> List()
    {
        lock (_lock)
        {
            if (!Directory.Exists(_directoryPath))
                return Array.Empty<MinimizedReplayFixture>();

            var list = new List<MinimizedReplayFixture>();
            foreach (var file in Directory.GetFiles(_directoryPath, "*.json", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    var text = File.ReadAllText(file, Encoding.UTF8);
                    var fixture = JsonSerializer.Deserialize<MinimizedReplayFixture>(text, IncidentMinimizerAndReplay.FixtureJsonOptions);
                    if (fixture is not null && !string.IsNullOrWhiteSpace(fixture.FixtureId))
                        list.Add(fixture);
                }
                catch
                {
                    // Skip unreadable or non-fixture JSON files
                }
            }

            list.Sort((a, b) =>
            {
                var cmp = b.CreatedAtUtc.CompareTo(a.CreatedAtUtc);
                return cmp != 0 ? cmp : string.Compare(a.FixtureId, b.FixtureId, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }
    }

    public MinimizedReplayFixture? Load(string fixtureId)
    {
        var path = ResolveSafePath(fixtureId);
        if (path is null) return null;

        lock (_lock)
        {
            if (!File.Exists(path)) return null;
            try
            {
                var text = File.ReadAllText(path, Encoding.UTF8);
                return JsonSerializer.Deserialize<MinimizedReplayFixture>(text, IncidentMinimizerAndReplay.FixtureJsonOptions);
            }
            catch
            {
                return null;
            }
        }
    }

    public RegressionSuiteResult RunAll(CombatStrategyProfile activeProfile)
    {
        ArgumentNullException.ThrowIfNull(activeProfile);

        var fixtures = List();
        if (fixtures.Count == 0)
            return new RegressionSuiteResult(Total: 0, Passed: 0, Failed: 0, AllPassed: true, Items: Array.Empty<RegressionFixtureRunItem>());

        var tempRoot = Path.Combine(Path.GetTempPath(), "poe2radar_reg_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            var items = new List<RegressionFixtureRunItem>(fixtures.Count);
            int passedCount = 0;

            for (int i = 0; i < fixtures.Count; i++)
            {
                var fixture = fixtures[i];
                var workDir = Path.Combine(tempRoot, $"run_{i}_{Guid.NewGuid().ToString("N")[..6]}");
                try
                {
                    var metrics = IncidentMinimizerAndReplay.RunProfileOnFixture(fixture, activeProfile, workDir, sessionId: i + 1);
                    var totalHits = metrics.AvoidableHazardsHit + metrics.BossActionHazardsHit + metrics.HostileProjectilesHit;
                    var passed = !metrics.PlayerDied && totalHits == 0;
                    if (passed) passedCount++;

                    var summary = passed
                        ? $"pass(survived,hits=0,ticksMs={metrics.TotalVirtualMs})"
                        : $"fail(died={metrics.PlayerDied},hits={totalHits},fatal={metrics.FirstFatalEvent})";

                    items.Add(new RegressionFixtureRunItem(
                        FixtureId: fixture.FixtureId,
                        SourceIncidentId: fixture.SourceIncidentId,
                        Passed: passed,
                        PlayerDied: metrics.PlayerDied,
                        TotalHits: totalHits,
                        Summary: summary));
                }
                catch (Exception ex)
                {
                    items.Add(new RegressionFixtureRunItem(
                        FixtureId: fixture.FixtureId,
                        SourceIncidentId: fixture.SourceIncidentId,
                        Passed: false,
                        PlayerDied: true,
                        TotalHits: 0,
                        Summary: $"error:{ex.GetType().Name}:{ex.Message}"));
                }
            }

            var failedCount = fixtures.Count - passedCount;
            return new RegressionSuiteResult(
                Total: fixtures.Count,
                Passed: passedCount,
                Failed: failedCount,
                AllPassed: failedCount == 0,
                Items: items);
        }
        finally
        {
            IncidentMinimizerAndReplay.TryDeleteDirectory(tempRoot);
        }
    }

    private string? ResolveSafePath(string? fixtureId)
    {
        if (!IncidentMinimizerAndReplay.IsSafeIdStrict(fixtureId))
            return null;

        var fileName = fixtureId!.Trim() + ".json";
        var full = Path.GetFullPath(Path.Combine(_directoryPath, fileName));
        return full.StartsWith(_normalizedRoot, StringComparison.OrdinalIgnoreCase) ? full : null;
    }
}
