using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Core.Geometry;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Scripting;

namespace POE2Radar.Overlay.Modules;

public sealed record CombatConfig(
    IReadOnlyList<string> Skills,
    float EngageRadius = 48f,
    float PreferredMinRange = 10f,
    float PreferredMaxRange = 36f,
    float KiteHpPct = 35f,
    int SkillHoldMs = 80);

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

public sealed class DefaultArpgCombatRoutine : ICombatRoutine
{
    private const ushort DodgeRollVk = 0x20;
    private const float KiteDangerRadius = 25f;
    private const float DormantBossRadiusBonus = 20f;
    private const float DormantBossWakeRange = 22f;
    private static readonly string[] DefaultSkills = ["Q", "RMB"];

    private int _skillIndex;
    private DateTime _lastHazardDodgeUtc = DateTime.MinValue;

    public string Name => "DefaultArpgCombat";
    public CombatConfig Config { get; }

    public DefaultArpgCombatRoutine(CombatConfig? config = null)
    {
        Config = config ?? new CombatConfig(DefaultSkills);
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

        if (world.ComputeSafeDodgeTarget(dodgeDistance: 18f, safetyMargin: 3.5f) is { } hazardPlan)
        {
            var (hx, hy) = NavigatorService.ComputeSafeScreenPoint(snap, hazardPlan.TargetGrid.X, hazardPlan.TargetGrid.Y);
            var now = DateTime.UtcNow;
            if ((now - _lastHazardDodgeUtc).TotalMilliseconds >= 450)
            {
                _lastHazardDodgeUtc = now;
                arbiter.Execute(InputPriority.HazardDodge, inp =>
                {
                    inp.MouseMove(hx, hy);
                    inp.Tap(DodgeRollVk, 40, ct);
                }, ct);
                return new CombatActionResult(true, $"dodge_hazard:{hazardPlan.TriggerHazard.ShortName} d={hazardPlan.TriggerHazard.DistanceFromPlayer:F1}");
            }

            arbiter.MouseClickWithPriority(hx, hy, MouseButton.Left, 90, InputPriority.HazardDodge, ct);
            return new CombatActionResult(true, $"step_out_hazard:{hazardPlan.TriggerHazard.ShortName} d={hazardPlan.TriggerHazard.DistanceFromPlayer:F1}");
        }

        var hpPct = snap.Vitals?.HpPct ?? 100f;
        if (Config.KiteHpPct > 0f && hpPct < Config.KiteHpPct && world.FindHostileMonsters(KiteDangerRadius).Count > 0)
        {
            var kiteDir = world.ComputeKiteDirection(KiteDangerRadius);
            if (kiteDir is { } dir)
            {
                var kiteTarget = snap.PlayerGrid + dir * 20f;
                var (kx, ky) = NavigatorService.ComputeSafeScreenPoint(snap, kiteTarget.X, kiteTarget.Y);
                arbiter.Execute(InputPriority.Combat, inp =>
                {
                    inp.MouseMove(kx, ky);
                    inp.Tap(DodgeRollVk, 40, ct);
                }, ct);
            }
            else
            {
                arbiter.TapWithPriority(DodgeRollVk, 40, InputPriority.Combat, ct);
            }

            return new CombatActionResult(true, $"kite_dodge hp={hpPct:F0}%");
        }

        var monsters = world.FindHostileMonsters(Config.EngageRadius);
        if (monsters.Count > 0)
        {
            var target = PickPriorityTarget(monsters, snap.PlayerGrid);
            var dist = (target.Grid - snap.PlayerGrid).Length();
            var shortName = ExtractShortName(target.Metadata);

            if (dist > Config.PreferredMaxRange)
            {
                var arrive = MathF.Max(Config.PreferredMinRange, Config.PreferredMaxRange * 0.8f);
                var nav = navigator.StepToward(
                    snap,
                    world,
                    arbiter,
                    target.Grid.X,
                    target.Grid.Y,
                    arriveDist: arrive,
                    targetEntityId: target.Id,
                    label: $"Engage {shortName}",
                    ct: ct);
                return new CombatActionResult(true, $"approach:{shortName} dist={dist:F1} nav={nav.Status}", target.Id);
            }

            var (sx, sy, onScreen) = ProjectEntity(snap, target);
            if (!onScreen)
            {
                var nav = navigator.StepToward(
                    snap,
                    world,
                    arbiter,
                    target.Grid.X,
                    target.Grid.Y,
                    arriveDist: Config.PreferredMinRange,
                    targetEntityId: target.Id,
                    label: $"Reacquire {shortName}",
                    ct: ct);
                return new CombatActionResult(true, $"reacquire:{shortName} nav={nav.Status}", target.Id);
            }

            var skills = Config.Skills is { Count: > 0 } ? Config.Skills : DefaultSkills;
            var skill = skills[_skillIndex++ % skills.Count];
            ExecuteSkill(arbiter, skill, sx, sy, Config.SkillHoldMs, ct);

            return new CombatActionResult(true, $"attack:{shortName} skill={skill} dist={dist:F1}", target.Id);
        }

        var bosses = world.FindBosses(Config.EngageRadius + DormantBossRadiusBonus, includeDormant: true);
        for (var i = 0; i < bosses.Count; i++)
        {
            var boss = bosses[i];
            if (!boss.IsAlive || boss.IsTargetable || world.IsBlacklisted(boss.Id))
                continue;

            var dist = (boss.Grid - snap.PlayerGrid).Length();
            var shortName = ExtractShortName(boss.Metadata);
            if (dist > DormantBossWakeRange)
            {
                var nav = navigator.StepToward(
                    snap,
                    world,
                    arbiter,
                    boss.Grid.X,
                    boss.Grid.Y,
                    arriveDist: DormantBossWakeRange - 4f,
                    targetEntityId: boss.Id,
                    label: $"Wake {shortName}",
                    ct: ct);
                return new CombatActionResult(true, $"wake_boss:{shortName} dist={dist:F1} nav={nav.Status}", boss.Id);
            }

            return new CombatActionResult(true, $"wait_boss_wake:{shortName} dist={dist:F1}", boss.Id);
        }

        return new CombatActionResult(false, "no_target");
    }

    private static Poe2Live.EntityDot PickPriorityTarget(
        IReadOnlyList<Poe2Live.EntityDot> monsters,
        System.Numerics.Vector2 playerGrid)
    {
        var best = monsters[0];
        var bestTier = ThreatTier(best);
        var bestDistSq = System.Numerics.Vector2.DistanceSquared(best.Grid, playerGrid);

        for (var i = 1; i < monsters.Count; i++)
        {
            var cand = monsters[i];
            var tier = ThreatTier(cand);
            var distSq = System.Numerics.Vector2.DistanceSquared(cand.Grid, playerGrid);
            if (tier > bestTier || (tier == bestTier && distSq < bestDistSq))
            {
                best = cand;
                bestTier = tier;
                bestDistSq = distSq;
            }
        }

        return best;
    }

    private static int ThreatTier(Poe2Live.EntityDot e)
        => e.IsBoss ? 3
            : e.Rarity == Poe2Live.Rarity.Unique ? 2
            : e.Rarity == Poe2Live.Rarity.Rare ? 1
            : 0;

    internal static (int ScreenX, int ScreenY, bool OnScreen) ProjectEntity(ScriptGameSnapshot snap, Poe2Live.EntityDot entity)
    {
        var hasCamera = snap.CameraMatrix is { Length: >= 16 } && snap.WindowWidth > 0 && snap.WindowHeight > 0;
        if (!hasCamera)
        {
            var (fx, fy) = NavigatorService.ComputeSafeScreenPoint(snap, entity.Grid.X, entity.Grid.Y);
            return (fx, fy, true);
        }

        var worldValid = entity.World.X != 0f || entity.World.Y != 0f || entity.World.Z != 0f;
        if (worldValid)
        {
            var proj = CameraProjection.WorldToScreen(
                entity.World.X,
                entity.World.Y,
                entity.World.Z,
                snap.CameraMatrix,
                snap.WindowX,
                snap.WindowY,
                snap.WindowWidth,
                snap.WindowHeight);
            if (proj.OnScreen)
                return (proj.ScreenX, proj.ScreenY, true);
        }

        var gridProj = CameraProjection.GridToScreen(
            entity.Grid.X,
            entity.Grid.Y,
            snap.PlayerWorld.Z,
            snap.CameraMatrix,
            snap.WindowX,
            snap.WindowY,
            snap.WindowWidth,
            snap.WindowHeight);
        return (gridProj.ScreenX, gridProj.ScreenY, gridProj.OnScreen);
    }

    private static void ExecuteSkill(
        InputArbiter arbiter,
        string skill,
        int screenX,
        int screenY,
        int holdMs,
        CancellationToken ct)
    {
        if (!SendInputNative.TryParseKey(skill, out var vk, out var mb))
        {
            arbiter.MouseClickWithPriority(screenX, screenY, MouseButton.Right, holdMs, InputPriority.Combat, ct);
            return;
        }

        if (mb is { } btn)
        {
            arbiter.MouseClickWithPriority(screenX, screenY, btn, holdMs, InputPriority.Combat, ct);
        }
        else
        {
            arbiter.Execute(InputPriority.Combat, inp =>
            {
                inp.MouseMove(screenX, screenY);
                inp.Tap(vk, holdMs, ct);
            }, ct);
        }
    }

    internal static string ExtractShortName(string? meta)
    {
        if (string.IsNullOrEmpty(meta)) return "";
        var slash = meta.LastIndexOf('/');
        var name = slash >= 0 ? meta[(slash + 1)..] : meta;
        var at = name.IndexOf('@');
        return at >= 0 ? name[..at] : name;
    }
}
