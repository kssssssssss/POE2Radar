using POE2Radar.Core.Combat;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Time;
using POE2Radar.Overlay.Combat;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Scripting;

namespace POE2Radar.Overlay.Modules;

public sealed record CombatSkillSpec(
    string Name,
    string Key,
    string Role = "clear", // clear | single | combo | burst | buff | movement | basic
    int CooldownMs = 0,
    float MinManaPct = 0f,
    int MinTargets = 1,
    float MaxRange = 46f,
    int HoldMs = 85,
    int Priority = 50,
    bool BossOrRareOnly = false,
    SkillDeliveryKind DeliveryKind = SkillDeliveryKind.Unknown,
    float ProjectileSpeed = 0f);

public sealed record CombatConfig(
    IReadOnlyList<string> Skills,
    float EngageRadius = 48f,
    float PreferredMinRange = 10f,
    float PreferredMaxRange = 36f,
    float KiteHpPct = 35f,
    int SkillHoldMs = 80,
    IReadOnlyList<CombatSkillSpec>? Rotation = null,
    int KiteCooldownMs = 1400);

public sealed record CombatActionResult(bool Handled, string Summary, uint TargetId = 0);

public interface ICombatRoutine
{
    string Name { get; }
    bool ShouldEngage(WorldModel world);
    CombatActionResult EvaluateTick(
        ScriptGameSnapshot snap,
        WorldModel world,
        InputArbiter arbiter,
        NavigatorService navigator,
        CancellationToken ct);
}

/// <summary>
/// Compatibility adapter for <see cref="ICombatRoutine"/> that delegates every decision
/// directly to <see cref="UnifiedCombatService"/> so no legacy standalone combat loop
/// can diverge from the unified Trinity combat pipeline.
/// </summary>
public sealed class DefaultArpgCombatRoutine : ICombatRoutine
{
    private const float DormantBossRadiusBonus = 20f;
    private static readonly string[] DefaultSkills = ["Q", "RMB"];

    private readonly UnifiedCombatService _service;
    private readonly CombatSessionState _session;

    public string Name => "DefaultArpgCombat";
    public CombatConfig Config { get; }

    public DefaultArpgCombatRoutine(CombatConfig? config = null, CombatConfigHub? hub = null, IClock? clock = null)
    {
        Config = config ?? new CombatConfig(DefaultSkills);
        var clk = clock ?? SystemClock.Instance;
        var effectiveHub = hub ?? CombatConfigHub.CreateIsolated(
            Path.Combine(Path.GetTempPath(), "poe2_default_routine", Guid.NewGuid().ToString("N")[..8]));
        _service = new UnifiedCombatService(effectiveHub, clk);
        _session = new CombatSessionState(sessionId: 0, clk)
        {
            SessionOverrideProfile = BuildProfileFromConfig(Config),
            SessionOverrideSource = CombatConfigSource.DefaultFallback,
        };
    }

    public bool ShouldEngage(WorldModel world)
    {
        ArgumentNullException.ThrowIfNull(world);

        if (world.FindHostileMonsters(Config.EngageRadius).Count > 0)
            return true;

        var bosses = world.FindBosses(Config.EngageRadius + DormantBossRadiusBonus, includeDormant: true);
        for (var i = 0; i < bosses.Count; i++)
        {
            var boss = bosses[i];
            if (boss.IsAlive && !boss.IsTargetable && !world.IsBlacklisted(boss.Id))
                return true;
        }

        return false;
    }

    public CombatActionResult EvaluateTick(
        ScriptGameSnapshot snap,
        WorldModel world,
        InputArbiter arbiter,
        NavigatorService navigator,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(snap);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(arbiter);
        ArgumentNullException.ThrowIfNull(navigator);
        ct.ThrowIfCancellationRequested();

        if (snap.Vitals is { IsDead: true })
            return new CombatActionResult(false, "player_dead");

        var spec = new CombatEngagementSpec(
            Caller: "default_arpg_adapter",
            IsBossEncounter: false,
            EngageRadius: Config.EngageRadius,
            AllowChase: true,
            DodgeHazards: true,
            AutoResurrect: false,
            OverrideMinRange: Config.PreferredMinRange,
            OverrideMaxRange: Config.PreferredMaxRange,
            OverrideKiteHpPct: Config.KiteHpPct,
            OverrideHoldMs: Config.SkillHoldMs);

        var outcome = _service.EvaluateSingleTick(
            snap, world, arbiter, spec, _session,
            new SnapshotAdapter(snap, arbiter),
            dryRun: false, disableAutoFlask: true, ct: ct);

        return new CombatActionResult(outcome.Handled, outcome.Summary, outcome.Trace.PrimaryTargetId ?? 0);
    }

    private static CombatStrategyProfile BuildProfileFromConfig(CombatConfig cfg)
    {
        var rules = cfg.Rotation is { Count: > 0 }
            ? cfg.Rotation.Select(r => new CombatSkillRule
            {
                Name = r.Name, Key = r.Key, Role = r.Role, CooldownMs = r.CooldownMs,
                MinManaPct = r.MinManaPct, MinTargets = r.MinTargets, MaxRange = r.MaxRange,
                HoldMs = r.HoldMs, Priority = r.Priority, BossOrRareOnly = r.BossOrRareOnly, Enabled = true,
            }).ToList()
            : cfg.Skills.Select((k, idx) => new CombatSkillRule
            {
                Name = $"Skill_{k}", Key = k, Role = idx == 0 && cfg.Skills.Count > 1 ? "combo" : "clear",
                CooldownMs = idx == 0 && cfg.Skills.Count > 1 ? 1500 : 0, MinManaPct = 0f,
                MaxRange = cfg.PreferredMaxRange, HoldMs = cfg.SkillHoldMs, Priority = 80 - idx * 15, Enabled = true,
            }).ToList();

        return new CombatStrategyProfile
        {
            Id = "default_arpg_compat",
            Name = "Default ARPG Compat",
            NameZh = "默认兼容策略",
            Archetype = CombatArchetype.RangedKite,
            Range = new CombatRangePolicy
            {
                EngageRadius = cfg.EngageRadius,
                PreferredMinRange = cfg.PreferredMinRange,
                PreferredMaxRange = cfg.PreferredMaxRange,
                IdealBandMin = cfg.PreferredMinRange,
                IdealBandMax = cfg.PreferredMaxRange,
                KiteHpPct = cfg.KiteHpPct,
                KiteCooldownMs = cfg.KiteCooldownMs,
                ForbidRollIntoMonsters = true,
            },
            Evasion = new CombatEvasionPolicy { Enabled = true },
            Flasks = new SmartFlaskPolicy { Enabled = false },
            Rotation = rules,
        };
    }

    internal static (int ScreenX, int ScreenY, bool OnScreen) ProjectEntity(ScriptGameSnapshot snap, POE2Radar.Core.Game.Poe2Live.EntityDot entity)
    {
        if (snap.CameraMatrix is { Length: >= 16 } && snap.WindowWidth > 0 && snap.WindowHeight > 0)
        {
            var w = entity.World;
            var proj = POE2Radar.Core.Geometry.CameraProjection.WorldToScreen(
                w.X, w.Y, w.Z, snap.CameraMatrix, snap.WindowX, snap.WindowY, snap.WindowWidth, snap.WindowHeight);
            if (proj.OnScreen)
                return ((int)MathF.Round(proj.ScreenX), (int)MathF.Round(proj.ScreenY), true);
        }
        return (0, 0, false);
    }

    internal static string ExtractShortName(string meta)
    {
        if (string.IsNullOrEmpty(meta)) return "";
        var slash = meta.LastIndexOf('/');
        var name = slash >= 0 ? meta[(slash + 1)..] : meta;
        var at = name.IndexOf('@');
        return at >= 0 ? name[..at] : name;
    }

    private sealed class SnapshotAdapter(ScriptGameSnapshot snap, IScriptInput input) : IScriptRuntime
    {
        public IScriptInput Input => input;
        public IClock Clock => SystemClock.Instance;
        public bool AutoRulesEnabled { get; set; }
        public ScriptGameSnapshot GetSnapshot() => snap;
        public void SetScriptPathHighlight(List<(int X, int Y)>? path, string? label) { }
    }
}
