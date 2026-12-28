using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Core.Geometry;

#pragma warning disable IDE1006 // camelCase method names are intentional for JavaScript API ergonomics

namespace POE2Radar.Overlay.Scripting;

public sealed class WorldApi
{
    private readonly ScriptHostContext _ctx;

    internal WorldApi(ScriptHostContext ctx) => _ctx = ctx;

    public ScriptEntity[] entities(object? filter = null)
    {
        var s = _ctx.Snap();
        IEnumerable<Poe2Live.EntityDot> q = s.Entities;

        if (filter is ScriptEntity se)
        {
            q = q.Where(e => e.Id == se.id);
        }
        else if (filter is string pat)
        {
            q = q.Where(e => ScriptHostContext.MatchesPattern(e.Metadata, pat)
                || ScriptHostContext.MatchesPattern(ScriptHostContext.ShortName(e.Metadata), pat));
        }
        else if (filter is IDictionary<string, object?> map)
        {
            if (map.ContainsKey("id"))
            {
                var wantId = (uint)Math.Max(0, ScriptHostContext.OptInt(map, "id", 0));
                if (wantId > 0)
                    q = q.Where(e => e.Id == wantId);
            }

            var cat = ScriptHostContext.OptString(map, "category", "");
            if (cat.Length > 0)
                q = q.Where(e => string.Equals(e.Category.ToString(), cat, StringComparison.OrdinalIgnoreCase));

            var p = ScriptHostContext.OptString(map, "pattern", "");
            if (p.Length > 0)
                q = q.Where(e => ScriptHostContext.MatchesPattern(e.Metadata, p)
                    || ScriptHostContext.MatchesPattern(ScriptHostContext.ShortName(e.Metadata), p));

            if (map.ContainsKey("alive"))
            {
                var alive = ScriptHostContext.OptBool(map, "alive", true);
                q = q.Where(e => e.IsAlive == alive);
            }

            if (map.ContainsKey("hostile") && ScriptHostContext.OptBool(map, "hostile", false))
                q = q.Where(e => !e.IsFriendly);

            if (map.ContainsKey("targetable"))
            {
                var tgt = ScriptHostContext.OptBool(map, "targetable", true);
                q = q.Where(e => tgt
                    ? (e.IsTargetable && (e.Category != Poe2Live.EntityCategory.Object || e.HasTargetableComponent))
                    : (!e.IsTargetable || (e.Category == Poe2Live.EntityCategory.Object && !e.HasTargetableComponent)));
            }

            if (map.ContainsKey("isBoss"))
            {
                var boss = ScriptHostContext.OptBool(map, "isBoss", true);
                q = q.Where(e => e.IsBoss == boss);
            }

            if (map.ContainsKey("opened"))
            {
                var op = ScriptHostContext.OptBool(map, "opened", false);
                q = q.Where(e => e.Opened == op);
            }

            if (map.ContainsKey("hasQuestMarker"))
            {
                var qm = ScriptHostContext.OptBool(map, "hasQuestMarker", true);
                q = q.Where(e => e.HasQuestMarker == qm);
            }

            if (map.ContainsKey("poi"))
            {
                var poi = ScriptHostContext.OptBool(map, "poi", true);
                q = q.Where(e => e.Poi == poi);
            }

            if (map.ContainsKey("iconComplete"))
            {
                var ic = ScriptHostContext.OptBool(map, "iconComplete", false);
                q = q.Where(e => e.IconComplete == ic);
            }

            var rar = ScriptHostContext.OptString(map, "rarity", "");
            if (rar.Length > 0)
                q = q.Where(e => string.Equals(e.Rarity.ToString(), rar, StringComparison.OrdinalIgnoreCase));

            var maxDist = ScriptHostContext.OptDouble(map, "maxDist", 0);
            if (maxDist > 0)
                q = q.Where(e => (e.Grid - s.PlayerGrid).Length() <= maxDist);
        }

        return q
            .OrderBy(e => (e.Grid - s.PlayerGrid).Length())
            .Select(e => ScriptHostContext.ToScriptEntity(e, s.PlayerGrid))
            .ToArray();
    }

    public ScriptEntity? findNearest(object? patternOrFilter = null)
        => entities(patternOrFilter).FirstOrDefault();

    public ScriptEntity[] findMonsters(double maxDist = 80)
    {
        var s = _ctx.Snap();
        var now = _ctx.Clock.UtcNow;
        return s.Entities
            .Where(e => e.Category == Poe2Live.EntityCategory.Monster
                && e.IsAlive && !e.IsFriendly && e.IsTargetable
                && !POE2Radar.Core.Domain.WorldModel.IsNonCombatPropMonster(e)
                && !_ctx.CombatSession.IsTargetBlacklisted(e.Id, now)
                && (e.Grid - s.PlayerGrid).Length() <= maxDist)
            .OrderBy(e => (e.Grid - s.PlayerGrid).Length())
            .Select(e => ScriptHostContext.ToScriptEntity(e, s.PlayerGrid))
            .ToArray();
    }

    public ScriptEntity[] findTransitions(string? pattern = null)
    {
        var s = _ctx.Snap();
        return s.Entities
            .Where(e => e.Category == Poe2Live.EntityCategory.Transition
                && e.IsTargetable
                && (string.IsNullOrEmpty(pattern) || ScriptHostContext.MatchesPattern(e.Metadata, pattern)))
            .OrderBy(e => (e.Grid - s.PlayerGrid).Length())
            .Select(e => ScriptHostContext.ToScriptEntity(e, s.PlayerGrid))
            .ToArray();
    }

    /// <summary>Returns active player Town Portals (MultiplexPortal / TownPortal) sorted by distance.</summary>
    public ScriptEntity[] findPortals()
    {
        var s = _ctx.Snap();
        return s.Entities
            .Where(e => e.Metadata.Contains("MultiplexPortal", StringComparison.OrdinalIgnoreCase)
                     || e.Metadata.Contains("TownPortal", StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => (e.Grid - s.PlayerGrid).Length())
            .Select(e => ScriptHostContext.ToScriptEntity(e, s.PlayerGrid))
            .ToArray();
    }

    public ScriptEntity[] findNpcs(string? pattern = null)
    {
        var s = _ctx.Snap();
        return s.Entities
            .Where(e => e.Category == Poe2Live.EntityCategory.Npc
                && (string.IsNullOrEmpty(pattern) || ScriptHostContext.MatchesPattern(e.Metadata, pattern)))
            .OrderBy(e => (e.Grid - s.PlayerGrid).Length())
            .Select(e => ScriptHostContext.ToScriptEntity(e, s.PlayerGrid))
            .ToArray();
    }

    private static readonly string[] TownPhaseGhostSuffixes =
    [
        "AfterIronCount", "VisitedAct2", "VisitedAct3", "Injured", "AfterHeal",
        "Intro", "Posting", "WeaponCache", "ExecutionerFemaleNPCTown"
    ];

    public ScriptEntity[] findQuestNpcs(string? pattern = null)
    {
        var s = _ctx.Snap();
        var raw = s.Entities
            .Where(e => e.Category == Poe2Live.EntityCategory.Npc
                && e.IsTargetable
                && (e.HasQuestMarker || (e.Poi && !e.IconComplete))
                && (string.IsNullOrEmpty(pattern)
                    || ScriptHostContext.MatchesPattern(e.Metadata, pattern)
                    || ScriptHostContext.MatchesPattern(ScriptHostContext.ShortName(e.Metadata), pattern)))
            .OrderByDescending(e => e.HasQuestMarker)
            .ThenBy(e => IsTownPhaseGhost(e.Metadata) ? 1 : 0)
            .ThenBy(e => (e.Grid - s.PlayerGrid).Length())
            .ToList();

        // Filter out PoE2 town phase-variant duplicates when base NPCs exist, and deduplicate stacked coords
        var hasBaseNpc = raw.Any(e => !IsTownPhaseGhost(e.Metadata));
        var deduped = new List<ScriptEntity>();
        foreach (var e in raw)
        {
            if (hasBaseNpc && string.IsNullOrEmpty(pattern) && IsTownPhaseGhost(e.Metadata))
                continue;
            if (deduped.Any(prev => Math.Abs(prev.x - e.Grid.X) <= 5.0 && Math.Abs(prev.y - e.Grid.Y) <= 5.0))
                continue;
            deduped.Add(ScriptHostContext.ToScriptEntity(e, s.PlayerGrid));
        }

        return deduped.ToArray();
    }

    private static bool IsTownPhaseGhost(string metadata)
    {
        if (string.IsNullOrEmpty(metadata)) return false;
        for (int i = 0; i < TownPhaseGhostSuffixes.Length; i++)
        {
            if (metadata.Contains(TownPhaseGhostSuffixes[i], StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public ScriptEntity[] findBosses(double maxDist = 250)
    {
        var s = _ctx.Snap();
        return s.Entities
            .Where(e => e.Category == Poe2Live.EntityCategory.Monster
                && e.IsAlive && !e.IsFriendly
                && (e.IsBoss || e.Rarity == Poe2Live.Rarity.Unique)
                && (e.Grid - s.PlayerGrid).Length() <= maxDist)
            .OrderBy(e => (e.Grid - s.PlayerGrid).Length())
            .Select(e => ScriptHostContext.ToScriptEntity(e, s.PlayerGrid))
            .ToArray();
    }

    public ScriptEntity[] findChests(bool onlyClosed = true)
    {
        var s = _ctx.Snap();
        return s.Entities
            .Where(e => e.Category == Poe2Live.EntityCategory.Chest
                && (onlyClosed ? !e.Opened : e.IsTargetable))
            .OrderBy(e => (e.Grid - s.PlayerGrid).Length())
            .Select(e => ScriptHostContext.ToScriptEntity(e, s.PlayerGrid))
            .ToArray();
    }

    public object[] findHazards(double maxDist = 45)
    {
        var s = _ctx.Snap();
        var list = new List<(object Item, float Dist)>();
        for (int i = 0; i < s.Entities.Count; i++)
        {
            var e = s.Entities[i];
            if (!WorldModel.TryClassifyGroundHazard(e, out var radius, out var threat))
                continue;
            var dist = (e.Grid - s.PlayerGrid).Length();
            if (dist > maxDist) continue;
            list.Add((new
            {
                id = e.Id,
                metadata = e.Metadata,
                shortName = ScriptHostContext.ShortName(e.Metadata),
                x = Math.Round(e.Grid.X, 1),
                y = Math.Round(e.Grid.Y, 1),
                dist = Math.Round(dist, 1),
                radius = Math.Round(radius, 1),
                threat = Math.Round(threat, 1),
                inDanger = dist <= radius + 3.5f,
            }, dist));
        }
        return list.OrderBy(x => x.Dist).Select(x => x.Item).ToArray();
    }

    public bool inHazard(double safetyMargin = 3.5)
    {
        var s = _ctx.Snap();
        for (int i = 0; i < s.Entities.Count; i++)
        {
            var e = s.Entities[i];
            if (!WorldModel.TryClassifyGroundHazard(e, out var radius, out _))
                continue;
            if ((e.Grid - s.PlayerGrid).Length() <= radius + (float)safetyMargin)
                return true;
        }
        return false;
    }

    public ScriptLandmark[] landmarks(string? pattern = null)
    {
        var s = _ctx.Snap();
        return s.Landmarks
            .Where(l => string.IsNullOrEmpty(pattern)
                || ScriptHostContext.MatchesPattern(l.Name, pattern)
                || ScriptHostContext.MatchesPattern(l.Path, pattern))
            .OrderBy(l => (l.Center - s.PlayerGrid).Length())
            .Select(l => new ScriptLandmark(
                l.Name, l.Path,
                Math.Round(l.Center.X, 1), Math.Round(l.Center.Y, 1),
                l.TileCount,
                Math.Round((l.Center - s.PlayerGrid).Length(), 1)))
            .ToArray();
    }

    public ScriptLandmark? nearestLandmark(string? pattern = null)
        => landmarks(pattern).FirstOrDefault();

    public object terrainInfo()
    {
        var s = _ctx.Snap();
        return new
        {
            ready = s.Terrain != null,
            width = s.Terrain?.Width ?? 0,
            height = s.Terrain?.Height ?? 0,
            exploredCount = s.ExploredCount,
        };
    }

    public ScriptScreenPoint worldToScreen(double wx, double wy, double wz = 0)
    {
        var s = _ctx.Snap();
        var proj = CameraProjection.WorldToScreen(
            wx, wy, wz,
            s.CameraMatrix,
            s.WindowX, s.WindowY, s.WindowWidth, s.WindowHeight);
        return new ScriptScreenPoint(proj.ClientX, proj.ClientY, proj.ScreenX, proj.ScreenY, proj.OnScreen);
    }

    public ScriptScreenPoint gridToScreen(double gx, double gy, double? wz = null)
    {
        var s = _ctx.Snap();
        var z = wz ?? s.PlayerWorld.Z;
        var proj = CameraProjection.GridToScreen(
            gx, gy, z,
            s.CameraMatrix,
            s.WindowX, s.WindowY, s.WindowWidth, s.WindowHeight);
        return new ScriptScreenPoint(proj.ClientX, proj.ClientY, proj.ScreenX, proj.ScreenY, proj.OnScreen);
    }

    public ScriptScreenPoint entityToScreen(object? entity)
    {
        if (entity is ScriptEntity se)
            return worldToScreen(se.worldX, se.worldY, se.worldZ);
        if (entity is IDictionary<string, object?> map)
        {
            var wx = ScriptHostContext.OptDouble(map, "worldX", double.NaN);
            var wy = ScriptHostContext.OptDouble(map, "worldY", double.NaN);
            var wz = ScriptHostContext.OptDouble(map, "worldZ", _ctx.Snap().PlayerWorld.Z);
            if (!double.IsNaN(wx) && !double.IsNaN(wy))
                return worldToScreen(wx, wy, wz);
            var gx = ScriptHostContext.OptDouble(map, "x", double.NaN);
            var gy = ScriptHostContext.OptDouble(map, "y", double.NaN);
            if (!double.IsNaN(gx) && !double.IsNaN(gy))
                return gridToScreen(gx, gy);
        }
        return new ScriptScreenPoint(0, 0, 0, 0, false);
    }

    public object floorGraph(double? goalX = null, double? goalY = null)
    {
        var s = _ctx.Snap();
        var fg = s.FloorGraph;
        if (fg is null || !fg.HasFloorPartition)
            return new { hasData = false, currentFloorId = -1, floorCount = 0, floors = Array.Empty<object>(), edges = Array.Empty<object>(), arrivals = Array.Empty<object>() };

        var goalFloorId = goalX.HasValue && goalY.HasValue
            ? fg.GetFloorId(new System.Numerics.Vector2((float)goalX.Value, (float)goalY.Value))
            : -1;
        var advice = fg.PlanNextTransition(goalFloorId, s.PlayerGrid);
        return new
        {
            hasData = true,
            areaCode = fg.AreaCode,
            areaHash = fg.AreaHash,
            currentFloorId = fg.CurrentFloorId,
            goalFloorId,
            floorCount = fg.Floors.Count,
            floors = fg.Floors.Select(f => new
            {
                floorId = f.FloorId,
                cells = f.CoarseCells,
                x = Math.Round(f.Centroid.X, 1),
                y = Math.Round(f.Centroid.Y, 1),
                visited = f.Visited,
                visitOrder = f.VisitOrder,
            }).ToArray(),
            edges = fg.Edges.Select(e => new
            {
                id = e.TransitionId,
                fromFloor = e.FromFloorId,
                toFloor = e.ToFloorId,
                x = Math.Round(e.EntryGrid.X, 1),
                y = Math.Round(e.EntryGrid.Y, 1),
                arrivalX = Math.Round(e.ArrivalGrid.X, 1),
                arrivalY = Math.Round(e.ArrivalGrid.Y, 1),
                pairedReturnId = e.PairedReturnId,
                direction = e.Direction.ToString(),
                traversed = e.Traversed,
                metadata = e.Metadata,
            }).ToArray(),
            arrivals = fg.Arrivals.Select(a => new
            {
                floorId = a.FloorId,
                fromFloorId = a.FromFloorId,
                outgoingTransitionId = a.OutgoingTransitionId,
                x = Math.Round(a.ArrivalGrid.X, 1),
                y = Math.Round(a.ArrivalGrid.Y, 1),
            }).ToArray(),
            nextTransition = advice.ShouldTakeTransition
                ? new { id = advice.TransitionId, toFloor = advice.TargetFloorId, x = Math.Round(advice.EntryGrid.X, 1), y = Math.Round(advice.EntryGrid.Y, 1), reason = advice.Reason }
                : null,
        };
    }
}
