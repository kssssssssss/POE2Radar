using Vector2 = System.Numerics.Vector2;
using POE2Radar.Core.Combat;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Overlay.Combat;
using POE2Radar.Overlay.Scripting;

namespace POE2Radar.Overlay.Simulation;

internal static class BossMoveChecks
{
    internal static IEnumerable<ReauditFixCheckResult> Run(ScriptGameSnapshot seed)
    {
        static ReauditFixCheckResult Check(string key, bool ok, string summary) =>
            new("BOSS-" + key, "BossForecast", ok, summary, new Dictionary<string, object?>());
        var forms = BossMoveCatalog.Forms.ToArray();
        var main = forms.Where(f => f.Group == "campaign" && !f.Component).ToArray();
        var miller = BossMoveCatalog.Find("G1_1", "Metadata/Monsters/SwollenMiller/SwollenMillerBoss");
        var total = forms.Sum(f => f.Skills.Length);
        yield return Check("CATALOG",
            main.Select(f => f.Boss).Distinct().Count() == 14 && main.Length == 17 &&
            main.All(f => f.Skills.Length > 0 || f.Metadata.EndsWith("/BaronBossHumanFormWolf")) &&
            main.Sum(f => f.Skills.Length) == 329 && total == 397 &&
            miller?.FindSkill("SwollenMillerSlam") is { AttackMs: 1995, CooldownMs: 9000 } &&
            miller.FindSkill("SwollenMillerChargeNear") is { Kind: "charge", CooldownMs: 8000 } &&
            BossMoveCatalog.Find("G1_15", "Metadata/Monsters/Baron/BaronBossHumanFormMap") == null,
            $"campaignForms={main.Length}, records={forms.Length}, skills={total}");

        var player = new Vector2(50, 50);
        var beira = seed.Entities.Single(e => e.Id == 501) with
        {
            Grid = new Vector2(70, 50), Metadata = "Metadata/Monsters/Hags/UrchinHagBoss"
        };
        var snap = seed with { PlayerGrid = player, Entities = [beira] };
        var nova = new Poe2Live.EntityActionState("GSCarrionCroneIceNova", 0, Poe2Live.ActorActionPhase.Startup,
            ElapsedMs: 500, StartupMs: 800, ActiveMs: 100, RecoveryMs: 300,
            DestinationGrid: player, ShapeHint: "Circle", WidthOrRadius: 6);
        ScriptGameSnapshot Cast(Poe2Live.EntityActionState action) => snap with { Entities = [beira with { Action = action }] };
        BossForecast? Read(Poe2Live.EntityActionState action, int age = 0) =>
            new BossMovePredictor().Observe(Cast(action), 1000, age, true);

        var hit = Read(nova, 50);
        yield return Check("CIRCLE", hit is { EtaMs: 250, Trigger.Shape: HazardShapeKind.Circle } &&
            hit.Trigger.ShortName.Contains(nova.SkillName) && WorldModel.IsPointInsideHazard(player, hit.Trigger) &&
            Read(nova with { DestinationGrid = new Vector2(50, 67) }) == null, $"observed={hit?.Trigger.ShortName} eta={hit?.EtaMs}");
        yield return Check("TIME", Read(nova with { ElapsedMs = 10 }) == null &&
            Read(nova with { Phase = Poe2Live.ActorActionPhase.Recovery }) == null &&
            Read(nova with { ElapsedMs = 890 }, 100) == null && Read(nova, 300) == null &&
            Read(nova with { ElapsedMs = float.NaN }) == null,
            "early windup, recovery, expired, stale and invalid frames ignored");
        yield return Check("IDENTITY", Read(nova with { SkillName = "SwollenMillerSlam" }) == null &&
            Read(nova with { SkillName = "IceNova" }) == null && Read(nova with { DestinationGrid = null }) == null &&
            new BossMovePredictor().Observe(Cast(nova) with { AreaCode = "G1_1" }, 1000, 0, true) == null,
            "foreign skill, substring, missing geometry and wrong area rejected");

        var line = nova with { SkillName = "HagBossIceSpear", ShapeHint = "Line", Range = 40, WidthOrRadius = 3 };
        var beam = Read(line);
        var estimated = Read(line with { ShapeHint = "", WidthOrRadius = 0, Range = 0 });
        yield return Check("TEMPLATE", estimated is { Trigger.Shape: HazardShapeKind.Line } &&
            estimated.Trigger.ShortName.EndsWith(":estimated") &&
            beam?.Trigger.ShortName.EndsWith(":estimated") == false &&
            Read(nova with { ShapeHint = "" }) == null &&
            main.Where(f => f.Skills.Any(s => s.EstimatedShape != null)).Select(f => f.Boss).Distinct().Count() == 14,
            "14 campaign bosses covered, observed geometry preferred, unmodeled windup ignored");
        yield return Check("LINE", beam is { Trigger.Shape: HazardShapeKind.Line } &&
            WorldModel.IsPointInsideHazard(player + new Vector2(-9, 0), beam.Trigger) &&
            !WorldModel.IsPointInsideHazard(player + new Vector2(0, 9), beam.Trigger) &&
            Read(line with { DestinationGrid = new Vector2(90, 50) }) == null,
            "backward landing still in lane, side landing clear");
        var coneCast = nova with { SkillName = "HagExpandingConeTest", ShapeHint = "Cone", HalfAngleDeg = 20, Range = 30 };
        var cone = Read(coneCast);
        yield return Check("CONE", cone is { Trigger.Shape: HazardShapeKind.Cone } &&
            WorldModel.IsPointInsideHazard(player, cone.Trigger) && !WorldModel.IsPointInsideHazard(player + new Vector2(0, 12), cone.Trigger) &&
            Read(coneCast with { Range = 8 }) == null && Read(coneCast with { HalfAngleDeg = 0 }) == null,
            "sector angle and range both checked");
        var predictor = new BossMovePredictor();
        if (hit != null)
        {
            predictor.Observe(Cast(nova), 1000, 0, true);
            predictor.Dispatched(hit, 1000);
        }
        yield return Check("REARM",
            hit != null && predictor.Observe(Cast(nova), 1100, 0, true) == null &&
            predictor.Observe(Cast(nova) with { AreaHash = 99 }, 1200, 0, true) != null,
            "no double dodge, reset on area hash change");

        BossForecast? Incoming(string id, byte reaction, bool present, bool away)
        {
            var tracker = new BossMovePredictor();
            BossForecast? prediction = null;
            for (int i = 0; i < 3; i++)
            {
                var shot = beira with { Id = 72, Metadata = "Metadata/Projectiles/" + id, IsBoss = false,
                    Reaction = reaction, Category = Poe2Live.EntityCategory.Other,
                    Grid = new Vector2(75 + i * (away ? 5 : -5), 50) };
                var frame = snap with { Entities = present ? [beira, shot] : [shot] };
                prediction = tracker.Observe(frame, 100 * i, 0, true);
            }
            return prediction;
        }
        const string spear = "HagBossIceSpear";
        yield return Check("PROJECTILE", Incoming(spear, 2, true, false)?.Trigger.ShortName.Contains(spear) == true &&
            Incoming(spear, 1, true, false) == null && Incoming(spear, 2, false, false) == null &&
            Incoming(spear, 2, true, true) == null && Incoming("IceSpear", 2, true, false) == null,
            "incoming matched projectile only, ignores friendly, absent owner, outgoing and partial match");

        var policy = new CombatEvasionPolicy { DodgeRollDistance = 8 };
        var range = new CombatRangePolicy();
        var big = new GroundHazard(42, "", "Slam", player, 10, 3f, 0);
        var walk = TacticalPositioningEngine.PlanHazardEscape(player, null, [big], big, [], range, policy,
            canDodgeRoll: true, checkRollLanding: true);
        yield return Check("ROLL-RANGE", walk.Kind == PositioningMoveKind.WalkKite && walk.Distance > 10,
            $"radius=10 roll=8 plan={walk.Kind} distance={walk.Distance}");
    }
}
