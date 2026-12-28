using Vector2 = System.Numerics.Vector2;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Overlay.Scripting;

namespace POE2Radar.Overlay.Combat;

// An estimated hazard, never proof of a hit or a successful dodge.
internal sealed record BossForecast(GroundHazard Trigger, int EtaMs);

internal sealed class BossMovePredictor
{
    private readonly record struct Sample(string Metadata, Vector2 Position, Vector2 Velocity, long Time);
    private readonly Dictionary<uint, Sample> _samples = new();
    private readonly Dictionary<uint, long> _handledUntil = new();
    private uint _area;
    private string _owner = "";
    private const int MaxAgeMs = 180;
    private const int WindupWindowMs = 420;
    private const int MotionWindowMs = 550;

    public void Reset()
    {
        _samples.Clear();
        _handledUntil.Clear();
    }

    public void Dispatched(BossForecast forecast, long now) =>
        _handledUntil[forecast.Trigger.EntityId] = now + Math.Clamp(forecast.EtaMs + 180, 350, 800);

    internal BossForecast? Observe(ScriptGameSnapshot snap, long now, int ageMs, bool enabled,
        List<GroundHazard>? avoid = null)
    {
        if (_area != snap.AreaHash || _owner != snap.PlayerName)
        {
            Reset();
            _area = snap.AreaHash;
            _owner = snap.PlayerName;
        }
        if (!enabled || !snap.InGame || !snap.IsFocused || snap.AreaHash == 0 || snap.Vitals is { IsDead: true }
            || ageMs > MaxAgeMs || snap.ResurrectDialog is { IsOpen: true })
        {
            Reset();
            return null;
        }
        var captured = now - Math.Max(ageMs, 0);
        BossForecast? best = null;
        void Consider(BossForecast? forecast)
        {
            if (forecast == null) return;
            avoid?.Add(forecast.Trigger);
            if (best == null || forecast.EtaMs < best.EtaMs) best = forecast;
        }
        List<BossForm>? shooters = null;
        foreach (var actor in snap.Entities)
        {
            if (actor.Category != Poe2Live.EntityCategory.Monster || actor.IsFriendly || !actor.IsAlive ||
                actor.Id == 0 || Vector2.DistanceSquared(actor.Grid, snap.PlayerGrid) > 100 * 100) continue;
            var form = BossMoveCatalog.Find(snap.AreaCode, actor.Metadata);
            if (form == null) continue;
            if (form.HasProjectile) (shooters ??= []).Add(form);
            if (_handledUntil.TryGetValue(actor.Id, out var until) && now < until) continue;

            BossForecast? candidate = null;
            var action = actor.Action;
            var move = action != null ? form.FindSkill(action.SkillName) : null;
            if (action != null && move != null)
                candidate = FromAction(form, move, actor, action, snap.PlayerGrid, Math.Max(0, ageMs));
            if (candidate == null && form.Motion != null && !form.Component && actor.IsTargetable &&
                action?.Phase != Poe2Live.ActorActionPhase.Recovery &&
                (move == null || action?.Phase == Poe2Live.ActorActionPhase.Idle ||
                 (move.Kind is "charge" or "leap" && action?.DestinationGrid == null)))
            {
                candidate = FromMotion(form, actor, snap.PlayerGrid, captured, Math.Max(0, ageMs));
            }
            else _samples.Remove(actor.Id);
            Consider(candidate);
        }
        // No inferred ownership from proximity alone. Only a projectile asset with an
        // exact skill token belonging to a present boss form can enter this predictor.
        if (shooters != null)
        {
            foreach (var shot in snap.Entities)
            {
                if (shot.Category != Poe2Live.EntityCategory.Other || shot.IsFriendly || shot.Id == 0 ||
                    Vector2.DistanceSquared(shot.Grid, snap.PlayerGrid) > 65 * 65 ||
                    string.IsNullOrEmpty(shot.Metadata) ||
                    !shot.Metadata.StartsWith("Metadata/Projectiles/", StringComparison.OrdinalIgnoreCase) ||
                    (_handledUntil.TryGetValue(shot.Id, out var until) && now < until)) continue;
                var token = shot.Metadata[(shot.Metadata.LastIndexOf('/') + 1)..];
                foreach (var shooter in shooters)
                {
                    if (shooter.FindSkill(token) is not { Kind: "projectile" } move) continue;
                    var candidate = FromMotion(shooter, shot, snap.PlayerGrid, captured, Math.Max(0, ageMs), move);
                    Consider(candidate);
                    break;
                }
            }
        }
        if (_samples.Count > 64)
            foreach (var key in _samples.Where(kv => captured - kv.Value.Time > 250).Select(kv => kv.Key).ToArray())
                _samples.Remove(key);
        if (_handledUntil.Count > 32)
            foreach (var key in _handledUntil.Where(kv => kv.Value <= now).Select(kv => kv.Key).ToArray())
                _handledUntil.Remove(key);
        return best;
    }

    private BossForecast? FromMotion(BossForm form, Poe2Live.EntityDot actor, Vector2 player, long captured, int age,
        BossMove? projectile = null)
    {
        var id = actor.Id;
        if (!_samples.TryGetValue(id, out var prev) || prev.Metadata != actor.Metadata ||
            captured < prev.Time || captured - prev.Time > 250)
        {
            _samples[id] = new(actor.Metadata, actor.Grid, default, captured);
            return null;
        }
        var dt = captured - prev.Time;
        if (dt < 20) return null; // duplicate snapshot
        var v = (actor.Grid - prev.Position) * (1000f / dt);
        var speed = v.Length();
        var plausible = speed >= 20f && speed <= (projectile == null ? 150f : 300f);
        _samples[id] = new(actor.Metadata, actor.Grid, plausible ? v : default, captured);
        if (!plausible || prev.Velocity == default) return null;
        var dir = v / speed;
        if (Vector2.Dot(dir, Vector2.Normalize(prev.Velocity)) < 0.92f) return null;

        // Local grid estimates, not a skill ID, cast time or cooldown inference.
        var origin = actor.Grid + v * (age / 1000f);
        var along = Vector2.Dot(player - origin, dir);
        var radius = projectile != null ? 3f : form.Motion == "leap" ? 5.5f : 4.5f;
        if (along <= 0 || along > 45) return null;
        var lateral = Vector2.Distance(player, origin + dir * along);
        if (lateral > radius) return null;
        var eta = (int)(1000f * Math.Max(0, along - MathF.Sqrt(radius * radius - lateral * lateral)) / speed);
        if (eta > MotionWindowMs) return null;
        return Corridor(actor, player, origin, dir, along + 18f, radius, 0, eta,
            projectile == null ? $"BossForecast:{form.Motion}:{form.Boss}:motion"
                : $"BossForecast:projectile:{form.Boss}:{projectile.Id}");
    }

    private static BossForecast? FromAction(BossForm form, BossMove move, Poe2Live.EntityDot actor,
        Poe2Live.EntityActionState action, Vector2 player, int age)
    {
        if (action.Phase is not (Poe2Live.ActorActionPhase.Startup or Poe2Live.ActorActionPhase.Active)
            || action.DestinationGrid is not { } dest || !float.IsFinite(dest.X) || !float.IsFinite(dest.Y)
            || !(action.ElapsedMs >= 0 && float.IsFinite(action.ElapsedMs))
            || !(action.StartupMs >= 0 && float.IsFinite(action.StartupMs))
            || !(action.ActiveMs >= 0 && float.IsFinite(action.ActiveMs))) return null;
        if (move.Kind == "summon" || (move.Flags?.Contains("base_deal_no_damage") == true &&
            move.Kind is not ("charge" or "leap"))) return null;
        var remaining = action.RemainingStartupMs - age;
        if (remaining > WindupWindowMs ||
            (action.Phase == Poe2Live.ActorActionPhase.Startup && !(action.StartupMs > 0)) ||
            action.ElapsedMs + age >= action.StartupMs + action.ActiveMs) return null;
        int eta = (int)Math.Max(0, remaining);
        string label = $"BossForecast:{move.Kind}:{form.Boss}:{move.Id}";
        // Some providers expose phase + destination only. Never infer the target from
        // player position or use a skill's base attack/cast duration as a windup.
        if (string.IsNullOrEmpty(action.ShapeHint) && move.EstimatedShape is { } shape)
        {
            label += ":estimated";
            var isLargeBossCircle = shape == "Circle" && (
                (move.AttackDamagePct ?? 0f) >= 250f
                || move.Id.Contains("Guill", StringComparison.OrdinalIgnoreCase)
                || move.Id.Contains("Moonbeam", StringComparison.OrdinalIgnoreCase)
                || move.Id.Contains("TeleSlam", StringComparison.OrdinalIgnoreCase)
                || move.Id.Contains("MegaSlam", StringComparison.OrdinalIgnoreCase));
            var isWideBossLine = shape == "Line" && (
                (move.AttackDamagePct ?? 0f) >= 220f
                || move.Id.Contains("ExecutionerGATriggered", StringComparison.OrdinalIgnoreCase)
                || move.Id.Contains("LacerateSlam", StringComparison.OrdinalIgnoreCase)
                || move.Id.Contains("SwordDangerRectangle", StringComparison.OrdinalIgnoreCase));
            action = action with
            {
                ShapeHint = shape,
                WidthOrRadius = action.WidthOrRadius > 0
                    ? action.WidthOrRadius
                    : shape == "Circle" ? (isLargeBossCircle ? 9.5f : 6f) : (isWideBossLine ? 6f : 4f),
                HalfAngleDeg = action.HalfAngleDeg > 0 ? action.HalfAngleDeg : 28f,
            };
        }
        float radius = action.WidthOrRadius;
        if (string.Equals(action.ShapeHint, "Circle", StringComparison.OrdinalIgnoreCase))
        {
            if (!(radius is > 0 and <= 70) || Vector2.Distance(player, dest) > radius + 1f) return null;
            var hit = new GroundHazard(actor.Id, actor.Metadata, label, dest, radius, 3.5f,
                Vector2.Distance(player, dest), TimeToImpactMs: eta, IsFromActorAction: true);
            return new(hit, eta);
        }
        var delta = dest - actor.Grid;
        if (!(delta.LengthSquared() >= 0.01f && float.IsFinite(delta.LengthSquared()))) return null;
        var length = action.Range > 0 ? action.Range : delta.Length();
        if (!(length is > 0 and <= 140)) return null;
        var cone = string.Equals(action.ShapeHint, "Cone", StringComparison.OrdinalIgnoreCase);
        if (cone && !(action.HalfAngleDeg is > 0 and < 85)) return null;
        if (!cone && (!string.Equals(action.ShapeHint, "Line", StringComparison.OrdinalIgnoreCase)
            || !(radius is > 0 and <= 40))) return null;
        return Corridor(actor, player, actor.Grid, Vector2.Normalize(delta), length,
            cone ? 0f : radius, cone ? action.HalfAngleDeg * MathF.PI / 180 : 0f, eta, label, true);
    }

    private static BossForecast? Corridor(Poe2Live.EntityDot actor, Vector2 player, Vector2 start,
        Vector2 dir, float length, float radius, float halfAngle, int eta, string label, bool observedAction = false)
    {
        var hit = new GroundHazard(actor.Id, actor.Metadata, label, start, radius, 3.5f,
            Vector2.Distance(player, start), halfAngle > 0 ? HazardShapeKind.Cone : HazardShapeKind.Line,
            dir, length, halfAngle, eta, IsFromActorAction: observedAction);
        return WorldModel.IsPointInsideHazard(player, hit, 1f) ? new(hit, eta) : null;
    }
}
