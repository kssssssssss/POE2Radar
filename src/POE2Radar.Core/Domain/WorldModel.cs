using System.Numerics;
using POE2Radar.Core.Combat;
using POE2Radar.Core.Game;
using POE2Radar.Core.Time;
using Vector2 = System.Numerics.Vector2;

namespace POE2Radar.Core.Domain;

public enum WorldEventKind
{
    ZoneChanged,
    EntitySpawned,
    EntityDied,
    BossWokeUp,
    DialogOpened,
    DialogClosed,
    QuestCompleted,
    PlayerDied,
    PlayerRespawned,
}

public readonly record struct WorldEvent(
    DateTime TimestampUtc,
    WorldEventKind Kind,
    string Subject,
    uint EntityId = 0,
    string Detail = "");

public sealed record EntityTrack(
    uint Id,
    string Metadata,
    string ShortName,
    Poe2Live.EntityCategory Category,
    Vector2 Grid,
    Vector2 Velocity,
    DateTime FirstSeenUtc,
    DateTime LastSeenUtc,
    int LastHpCur,
    int LastHpMax,
    bool WasAlive,
    bool WasTargetable,
    bool IsBoss,
    Poe2Live.Rarity Rarity);

public sealed record BlacklistEntry(uint EntityId, DateTime ExpiresAtUtc, string Reason);

public enum HazardShapeKind
{
    Circle = 0,
    Cone = 1,
    Line = 2,
}

public readonly record struct GroundHazard(
    uint EntityId,
    string Metadata,
    string ShortName,
    Vector2 Grid,
    float Radius,
    float ThreatWeight,
    float DistanceFromPlayer,
    HazardShapeKind Shape = HazardShapeKind.Circle,
    Vector2 Direction = default,
    float Length = 0f,
    float HalfAngleRad = 0f,
    float TimeToImpactMs = 0f,
    Vector2 Velocity = default,
    bool IsFromActorAction = false);

public sealed record WorldFrameInput(
    bool InGame,
    AreaIdentity Area,
    int AreaLevel,
    Vector2 PlayerGrid,
    Poe2Live.Vitals? Vitals,
    IReadOnlyList<Poe2Live.EntityDot> Entities,
    IReadOnlyList<Poe2Live.Landmark> Landmarks,
    Poe2Live.TerrainData? Terrain,
    Poe2Live.NpcDialogInfo? NpcDialog,
    IReadOnlyList<Poe2Live.QuestEntry>? Quests,
    Poe2Live.ResurrectDialogInfo? ResurrectDialog = null);

public sealed class WorldModel
{
    public const int MaxEvents = 200;

    private readonly object _lock = new();
    private readonly IClock _clock;
    private readonly Dictionary<uint, EntityTrack> _tracks = new();
    private readonly Dictionary<uint, BlacklistEntry> _blacklist = new();
    private readonly Queue<WorldEvent> _events = new(MaxEvents);
    private readonly Dictionary<string, bool> _questCompleted = new(StringComparer.Ordinal);

    private AreaIdentity _currentArea = AreaIdentity.Empty;
    private WorldFrameInput? _currentFrame;
    private bool _dialogWasOpen;
    private string _dialogTitle = "";
    private bool _questsInitialized;
    private bool _playerWasDead;

    public WorldModel(IClock? clock = null)
    {
        _clock = clock ?? SystemClock.Instance;
    }

    public IReadOnlyList<WorldEvent> RecentEvents
    {
        get
        {
            lock (_lock)
                return _events.ToArray();
        }
    }

    public AreaIdentity CurrentArea
    {
        get
        {
            lock (_lock)
                return _currentArea;
        }
    }

    public WorldFrameInput? CurrentFrame
    {
        get
        {
            lock (_lock)
                return _currentFrame;
        }
    }

    public bool IsPlayerDead
    {
        get
        {
            lock (_lock)
                return _currentFrame?.Vitals?.IsDead ?? false;
        }
    }

    public IReadOnlyList<WorldEvent> Update(WorldFrameInput frame)
    {
        ArgumentNullException.ThrowIfNull(frame);

        lock (_lock)
        {
            var now = _clock.UtcNow;
            EvictExpiredBlacklistLocked(now);
            _currentFrame = frame;

            if (!frame.InGame)
                return Array.Empty<WorldEvent>();

            var emitted = new List<WorldEvent>();

            if (frame.Area != _currentArea)
            {
                _currentArea = frame.Area;
                _tracks.Clear();
                _blacklist.Clear();
                _dialogWasOpen = false;
                _dialogTitle = "";

                emitted.Add(new WorldEvent(
                    now,
                    WorldEventKind.ZoneChanged,
                    frame.Area.Code,
                    0,
                    $"hash=0x{frame.Area.Hash:X8} lvl={frame.AreaLevel}"));
            }

            if (frame.Vitals is { } vitals)
            {
                var isDead = vitals.IsDead;
                if (isDead && !_playerWasDead)
                {
                    emitted.Add(new WorldEvent(
                        now,
                        WorldEventKind.PlayerDied,
                        frame.Area.Code,
                        0,
                        $"pos=({frame.PlayerGrid.X:F0},{frame.PlayerGrid.Y:F0})"));
                }
                else if (!isDead && _playerWasDead)
                {
                    emitted.Add(new WorldEvent(
                        now,
                        WorldEventKind.PlayerRespawned,
                        frame.Area.Code,
                        0,
                        $"hp={vitals.HpCur}/{vitals.HpUnreserved}"));
                }
                _playerWasDead = isDead;
            }

            if (frame.Entities is { Count: > 0 } entities)
            {
                for (var i = 0; i < entities.Count; i++)
                {
                    var e = entities[i];
                    var shortName = ExtractShortName(e.Metadata);
                    var isBossLike = IsBossLike(e);

                    if (_tracks.TryGetValue(e.Id, out var prev))
                    {
                        var dtSec = (float)(now - prev.LastSeenUtc).TotalSeconds;
                        var velocity = dtSec > 0.001f ? (e.Grid - prev.Grid) / dtSec : prev.Velocity;

                        if (prev.WasAlive && !e.IsAlive)
                        {
                            emitted.Add(new WorldEvent(
                                now,
                                WorldEventKind.EntityDied,
                                shortName,
                                e.Id,
                                e.Metadata));
                        }

                        if (isBossLike && !prev.WasTargetable && e.IsTargetable && e.IsAlive)
                        {
                            emitted.Add(new WorldEvent(
                                now,
                                WorldEventKind.BossWokeUp,
                                shortName,
                                e.Id,
                                e.Metadata));
                        }

                        _tracks[e.Id] = new EntityTrack(
                            e.Id,
                            e.Metadata,
                            shortName,
                            e.Category,
                            e.Grid,
                            velocity,
                            prev.FirstSeenUtc,
                            now,
                            e.HpCur,
                            e.HpMax,
                            e.IsAlive,
                            e.IsTargetable,
                            e.IsBoss,
                            e.Rarity);
                    }
                    else
                    {
                        _tracks[e.Id] = new EntityTrack(
                            e.Id,
                            e.Metadata,
                            shortName,
                            e.Category,
                            e.Grid,
                            Vector2.Zero,
                            now,
                            now,
                            e.HpCur,
                            e.HpMax,
                            e.IsAlive,
                            e.IsTargetable,
                            e.IsBoss,
                            e.Rarity);

                        if (isBossLike || e.Category is Poe2Live.EntityCategory.Npc or Poe2Live.EntityCategory.Transition)
                        {
                            emitted.Add(new WorldEvent(
                                now,
                                WorldEventKind.EntitySpawned,
                                shortName,
                                e.Id,
                                $"{e.Category} ({e.Grid.X:F0},{e.Grid.Y:F0})"));
                        }
                    }
                }
            }

            var dialogOpen = frame.NpcDialog is { IsOpen: true };
            var dialogTitle = frame.NpcDialog?.Title ?? "";
            if (dialogOpen && !_dialogWasOpen)
            {
                emitted.Add(new WorldEvent(
                    now,
                    WorldEventKind.DialogOpened,
                    dialogTitle,
                    0,
                    $"options={frame.NpcDialog?.Options?.Count ?? 0}"));
            }
            else if (!dialogOpen && _dialogWasOpen)
            {
                emitted.Add(new WorldEvent(
                    now,
                    WorldEventKind.DialogClosed,
                    _dialogTitle));
            }
            _dialogWasOpen = dialogOpen;
            _dialogTitle = dialogOpen ? dialogTitle : "";

            if (frame.Quests is { Count: > 0 } quests)
            {
                for (var i = 0; i < quests.Count; i++)
                {
                    var q = quests[i];
                    var key = !string.IsNullOrEmpty(q.Id) ? q.Id : q.Title;
                    if (string.IsNullOrEmpty(key)) continue;

                    if (_questCompleted.TryGetValue(key, out var wasCompleted))
                    {
                        if (!wasCompleted && q.Completed)
                        {
                            emitted.Add(new WorldEvent(
                                now,
                                WorldEventKind.QuestCompleted,
                                !string.IsNullOrEmpty(q.Title) ? q.Title : q.Id,
                                0,
                                q.Detail));
                        }
                        _questCompleted[key] = q.Completed;
                    }
                    else
                    {
                        _questCompleted[key] = q.Completed;
                        if (_questsInitialized && q.Completed)
                        {
                            emitted.Add(new WorldEvent(
                                now,
                                WorldEventKind.QuestCompleted,
                                !string.IsNullOrEmpty(q.Title) ? q.Title : q.Id,
                                0,
                                q.Detail));
                        }
                    }
                }

                _questsInitialized = true;
            }

            for (var i = 0; i < emitted.Count; i++)
            {
                if (_events.Count >= MaxEvents)
                    _events.Dequeue();
                _events.Enqueue(emitted[i]);
            }

            return emitted.Count == 0 ? Array.Empty<WorldEvent>() : emitted;
        }
    }

    public void Blacklist(uint entityId, TimeSpan ttl, string reason)
    {
        lock (_lock)
        {
            var now = _clock.UtcNow;
            EvictExpiredBlacklistLocked(now);
            if (ttl <= TimeSpan.Zero)
            {
                _blacklist.Remove(entityId);
                return;
            }
            _blacklist[entityId] = new BlacklistEntry(entityId, now + ttl, reason ?? "");
        }
    }

    public bool IsBlacklisted(uint entityId)
    {
        lock (_lock)
        {
            if (!_blacklist.TryGetValue(entityId, out var entry))
                return false;
            if (entry.ExpiresAtUtc > _clock.UtcNow)
                return true;
            _blacklist.Remove(entityId);
            return false;
        }
    }

    public void ClearBlacklist()
    {
        lock (_lock)
            _blacklist.Clear();
    }

    public IReadOnlyList<BlacklistEntry> GetBlacklist()
    {
        lock (_lock)
        {
            EvictExpiredBlacklistLocked(_clock.UtcNow);
            return _blacklist.Values.ToArray();
        }
    }

    public EntityTrack? GetTrack(uint entityId)
    {
        lock (_lock)
            return _tracks.TryGetValue(entityId, out var track) ? track : null;
    }

    public IReadOnlyList<Poe2Live.EntityDot> FindHostileMonsters(float maxDist = 80f, bool excludeBlacklisted = true)
    {
        lock (_lock)
        {
            if (_currentFrame is not { InGame: true, Entities: { Count: > 0 } entities })
                return Array.Empty<Poe2Live.EntityDot>();

            EvictExpiredBlacklistLocked(_clock.UtcNow);
            var player = _currentFrame.PlayerGrid;
            var maxDistSq = maxDist < 0f ? 0f : maxDist * maxDist;
            var result = new List<(Poe2Live.EntityDot Entity, float DistSq)>();

            for (var i = 0; i < entities.Count; i++)
            {
                var e = entities[i];
                if (!IsHostileMonster(e)) continue;
                if (excludeBlacklisted && _blacklist.ContainsKey(e.Id)) continue;
                var dSq = Vector2.DistanceSquared(e.Grid, player);
                if (dSq > maxDistSq) continue;
                result.Add((e, dSq));
            }

            if (result.Count == 0)
                return Array.Empty<Poe2Live.EntityDot>();

            result.Sort((a, b) => a.DistSq.CompareTo(b.DistSq));
            var arr = new Poe2Live.EntityDot[result.Count];
            for (var i = 0; i < result.Count; i++)
                arr[i] = result[i].Entity;
            return arr;
        }
    }

    public IReadOnlyList<Poe2Live.EntityDot> FindBosses(float maxDist = 250f, bool includeDormant = true)
    {
        lock (_lock)
        {
            if (_currentFrame is not { InGame: true, Entities: { Count: > 0 } entities })
                return Array.Empty<Poe2Live.EntityDot>();

            var player = _currentFrame.PlayerGrid;
            var maxDistSq = maxDist < 0f ? 0f : maxDist * maxDist;
            var result = new List<(Poe2Live.EntityDot Entity, float DistSq)>();

            for (var i = 0; i < entities.Count; i++)
            {
                var e = entities[i];
                if (e.Category != Poe2Live.EntityCategory.Monster || !e.IsAlive || e.IsFriendly) continue;
                if (!e.IsBoss && e.Rarity != Poe2Live.Rarity.Unique) continue;
                if (!includeDormant && !e.IsTargetable) continue;
                var dSq = Vector2.DistanceSquared(e.Grid, player);
                if (dSq > maxDistSq) continue;
                result.Add((e, dSq));
            }

            if (result.Count == 0)
                return Array.Empty<Poe2Live.EntityDot>();

            result.Sort((a, b) => a.DistSq.CompareTo(b.DistSq));
            var arr = new Poe2Live.EntityDot[result.Count];
            for (var i = 0; i < result.Count; i++)
                arr[i] = result[i].Entity;
            return arr;
        }
    }

    public IReadOnlyList<Poe2Live.EntityDot> FindQuestNpcs(bool targetableOnly = true, bool excludeBlacklisted = true)
    {
        lock (_lock)
        {
            if (_currentFrame is not { InGame: true, Entities: { Count: > 0 } entities })
                return Array.Empty<Poe2Live.EntityDot>();

            EvictExpiredBlacklistLocked(_clock.UtcNow);
            var player = _currentFrame.PlayerGrid;
            var result = new List<(Poe2Live.EntityDot Entity, float DistSq)>();

            for (var i = 0; i < entities.Count; i++)
            {
                var e = entities[i];
                if (e.Category != Poe2Live.EntityCategory.Npc) continue;
                if (targetableOnly && !e.IsTargetable) continue;
                if (!e.HasQuestMarker && !(e.Poi && !e.IconComplete)) continue;
                if (excludeBlacklisted && _blacklist.ContainsKey(e.Id)) continue;
                result.Add((e, Vector2.DistanceSquared(e.Grid, player)));
            }

            if (result.Count == 0)
                return Array.Empty<Poe2Live.EntityDot>();

            result.Sort((a, b) =>
            {
                var cmp = b.Entity.HasQuestMarker.CompareTo(a.Entity.HasQuestMarker);
                return cmp != 0 ? cmp : a.DistSq.CompareTo(b.DistSq);
            });

            var arr = new Poe2Live.EntityDot[result.Count];
            for (var i = 0; i < result.Count; i++)
                arr[i] = result[i].Entity;
            return arr;
        }
    }

    public Vector2? ComputeMonsterCentroid(float maxDist = 60f)
    {
        lock (_lock)
        {
            if (_currentFrame is not { InGame: true, Entities: { Count: > 0 } entities })
                return null;

            EvictExpiredBlacklistLocked(_clock.UtcNow);
            var player = _currentFrame.PlayerGrid;
            var maxDistSq = maxDist < 0f ? 0f : maxDist * maxDist;
            var sum = Vector2.Zero;
            var count = 0;

            for (var i = 0; i < entities.Count; i++)
            {
                var e = entities[i];
                if (!IsHostileMonster(e) || _blacklist.ContainsKey(e.Id)) continue;
                if (Vector2.DistanceSquared(e.Grid, player) > maxDistSq) continue;
                sum += e.Grid;
                count++;
            }

            return count > 0 ? sum / count : null;
        }
    }

    public Vector2? ComputeKiteDirection(float dangerRadius = 35f)
    {
        lock (_lock)
        {
            if (_currentFrame is not { InGame: true, Entities: { Count: > 0 } entities })
                return null;
            if (dangerRadius <= 0f)
                return null;

            EvictExpiredBlacklistLocked(_clock.UtcNow);
            var player = _currentFrame.PlayerGrid;
            var radiusSq = dangerRadius * dangerRadius;
            var away = Vector2.Zero;
            var nearestDistSq = float.PositiveInfinity;
            var nearestDelta = Vector2.Zero;
            var count = 0;

            for (var i = 0; i < entities.Count; i++)
            {
                var e = entities[i];
                if (!IsHostileMonster(e) || _blacklist.ContainsKey(e.Id)) continue;

                var delta = player - e.Grid;
                var distSq = delta.LengthSquared();
                if (distSq > radiusSq) continue;

                count++;
                if (distSq < nearestDistSq)
                {
                    nearestDistSq = distSq;
                    nearestDelta = delta;
                }

                if (distSq < 1e-6f) continue;

                var dist = MathF.Sqrt(distSq);
                var threatWeight = (e.IsBoss || e.Rarity == Poe2Live.Rarity.Unique) ? 3.0f
                    : e.Rarity == Poe2Live.Rarity.Rare ? 2.0f
                    : e.Rarity == Poe2Live.Rarity.Magic ? 1.3f
                    : 1.0f;
                var proximityWeight = ((dangerRadius - dist) / dangerRadius + 0.1f) / MathF.Max(dist, 1f);
                away += (delta / dist) * (threatWeight * proximityWeight);
            }

            if (count == 0)
                return null;

            var lenSq = away.LengthSquared();
            if (lenSq >= 1e-6f)
                return away / MathF.Sqrt(lenSq);

            if (nearestDistSq >= 1e-6f)
            {
                var perp = new Vector2(-nearestDelta.Y, nearestDelta.X);
                return perp / perp.Length();
            }

            return Vector2.UnitX;
        }
    }

    private static readonly string[] BenignHazardExclusions =
    [
        "Attachment", "Cosmetic", "Microtransaction", "Environment", "Decoration",
        "Torch", "Campfire", "WorldItem", "MinimapIcon", "HealingWell",
        "Bench", "Stash", "Waypoint", "Portal", "Hairstyle", "Hairtsyle",
        "Outfit", "Audio", "Camera", "DrawCircle", "Landmark",
        "ReviveIcon", "AreaTransition", "Footprint", "Ambient", "Grass",
        "Tree", "Rain", "Fog", "Cloud", "Dust", "Portrait", "PermanentEffect", "PermanentServerEffect"
    ];

    private static readonly string[] HighThreatHazardKeywords =
    [
        "Meteor", "Slam", "Detonate", "Explosion", "Volatile", "Blast", "Beam",
        "Laser", "Eruption", "Bomb", "Grenade", "Flashbang", "Telegraph", "Strike", "Nova", "Shatter",
        "Cataclysm", "Fissure", "Sunder", "Shockwave",
        "Explode", "Detonation", "Afterdeath", "OnDeath", "CorpseExplosion",
        "Geyser", "Bubble", "Delayed", "Impact",
        "Cleave", "Sweep", "Swipe", "Smash", "Crush", "Charge", "Rush", "Lunge",
        "Leap", "Stomp", "Quake", "Tremor", "Cone", "Boulder", "Spike",
        "Vomit", "Bile", "Warning", "Indicator", "Danger",
        "Guillotine", "Solstice", "Avalanche", "Purge", "Thorngrip", "BloodTele", "BlazingLance",
        "FlameWave", "Ghostflame", "ObsidianStorm", "bone_storm", "VolatileSpawner"
    ];

    private static readonly string[] GroundEffectHazardKeywords =
    [
        "Ground", "Burning", "Caustic", "Desecrated", "ChilledGround", "ShockedGround",
        "Pool", "Puddle", "Vortex", "Tornado", "Storm", "Daemon", "Hazard",
        "Effects/Monsters", "Effects/Spells", "Effects/Monster", "Effects/Boss", "AoE", "Trap", "Mine", "Wave",
        "Spire", "Orb", "Crack", "Fire", "Cold", "Lightning", "Chaos", "Poison", "Blood",
        "Water", "Frost", "Ice", "Crystal", "Spike", "Swirl", "Warning",
        "Rune", "Sigil", "Effects/", "Projectiles/", "Swollen", "Miller", "Bloat", "Putrid",
        "Ghostflame", "Icicle", "ColdGround", "Degen", "Toad", "Effigy", "OilGround", "Tar"
    ];

    private static readonly string[] BossOrHeavyProjectileKeywords =
    [
        "Shard", "RustKing", "Boss", "IceSpear", "IceBreath", "Meteor", "Mortar", "Snipe", "Fireball",
        "MagmaOrb", "BallLightning", "Nova", "Barrage", "Volley", "Spear",
        "Cleave", "Balls", "HusbandMonster", "WifeMonster", "Lachlann", "MistKing", "VoodooKing",
        "Executioner", "Geonor", "IronCount", "Baron", "GigaStab", "Icicle", "Moonbeam", "BloodBurst",
        "Wolf", "Slash", "Wave", "Skull", "Spirit", "Orb",
        "BugBomb", "BugSoulrend", "Siphon", "SporePod", "Rudja", "Grenade", "Tar", "Flashbang", "ObsidianStorm", "PerennialKing",
        "MastodonNecroBossBall", "NecroCultistKineticBlast", "SoulOrbLarge"
    ];

    private static readonly string[] ProjectileHazardKeywords =
    [
        "Projectile", "Arrow", "Bolt", "Fireball", "IceSpear",
        "BallLightning", "MagmaOrb", "Mortar", "Spit", "Volley", "Barrage",
        "MastodonNecroBossBall", "NecroCultistKineticBlast"
    ];

    private static readonly string[] ActionConeKeywords =
    [
        "cleave", "cone", "sweep", "breath", "arc", "slash"
    ];

    private static readonly string[] ActionLineKeywords =
    [
        "charge", "dash", "beam", "laser", "lunge", "rush", "pierce", "thrust", "lance", "sunder"
    ];

    /// <summary>
    /// Exact signed distance in grid cells from <paramref name="point"/> to <paramref name="hazard"/>:
    /// negative inside the hitbox, zero on the boundary, positive outside.
    /// Supports Circle, Cone (circular sector), and Line (capsule corridor) shapes.
    /// </summary>
    public static float ComputeHazardClearance(Vector2 point, GroundHazard hazard)
    {
        switch (hazard.Shape)
        {
            case HazardShapeKind.Cone:
            {
                if (hazard.Direction.LengthSquared() < 1e-4f)
                    return Vector2.Distance(point, hazard.Grid) - hazard.Radius;

                var dir = Vector2.Normalize(hazard.Direction);
                var len = hazard.Length > 0.5f ? hazard.Length : MathF.Max(hazard.Radius, 12f);
                var halfAngle = hazard.HalfAngleRad > 0.02f ? hazard.HalfAngleRad : 0.65f;
                var rel = point - hazard.Grid;
                var d = rel.Length();
                if (d < 1e-4f)
                    return -MathF.Min(len, 2.5f);
                if (halfAngle >= MathF.PI - 1e-3f)
                    return d - len;

                var ang = MathF.Acos(Math.Clamp(Vector2.Dot(rel / d, dir), -1f, 1f));
                var cosH = MathF.Cos(halfAngle);
                var sinH = MathF.Sin(halfAngle);
                var rayLeft = new Vector2(dir.X * cosH - dir.Y * sinH, dir.X * sinH + dir.Y * cosH);
                var rayRight = new Vector2(dir.X * cosH + dir.Y * sinH, -dir.X * sinH + dir.Y * cosH);
                var distToRayLeft = DistanceToRaySegment(rel, rayLeft, len);
                var distToRayRight = DistanceToRaySegment(rel, rayRight, len);
                var minRayDist = MathF.Min(distToRayLeft, distToRayRight);

                if (d <= len && ang <= halfAngle)
                    return -MathF.Min(len - d, minRayDist);
                if (ang <= halfAngle)
                    return d - len;
                return minRayDist;
            }

            case HazardShapeKind.Line:
            {
                if (hazard.Direction.LengthSquared() < 1e-4f)
                    return Vector2.Distance(point, hazard.Grid) - hazard.Radius;

                var dir = Vector2.Normalize(hazard.Direction);
                var len = hazard.Length > 0.5f ? hazard.Length : MathF.Max(hazard.Radius * 2f, 16f);
                var halfWidth = MathF.Max(1.5f, hazard.Radius);
                var t = Math.Clamp(Vector2.Dot(point - hazard.Grid, dir), 0f, len);
                var closest = hazard.Grid + dir * t;
                return Vector2.Distance(point, closest) - halfWidth;
            }

            default:
                return Vector2.Distance(point, hazard.Grid) - hazard.Radius;
        }
    }

    public static bool IsPointInsideHazard(Vector2 point, GroundHazard hazard, float extraMargin = 0f)
        => ComputeHazardClearance(point, hazard) <= extraMargin;

    public static float ComputeHazardExitTimeMs(
        Vector2 point,
        GroundHazard hazard,
        float moveSpeedCellsPerSec = 26f,
        float safetyMarginCells = 2.5f)
    {
        var clearance = ComputeHazardClearance(point, hazard);
        if (clearance >= safetyMarginCells)
            return 0f;
        return ((safetyMarginCells - clearance) / MathF.Max(1f, moveSpeedCellsPerSec)) * 1000f;
    }

    /// <summary>
    /// Enriches existing ground hazards with causal velocity / Dead Reckoning / TTC / Line-VO upgrades,
    /// synthesizes multi-shape hazards from hostile monster &amp; boss Actor Action windups (Startup/Active),
    /// and detects un-telegraphed high-speed Boss charges via causal velocity tracking.
    /// </summary>
    public static IReadOnlyList<GroundHazard> SynthesizeActionAndVelocityHazards(
        IReadOnlyList<GroundHazard> existingHazards,
        IReadOnlyList<Poe2Live.EntityDot> entities,
        Vector2 playerGrid,
        TargetVelocityTracker? velocityTracker,
        float latencyBudgetMs = 120f)
    {
        var effLatencyMs = float.IsFinite(latencyBudgetMs) && latencyBudgetMs > 0f ? latencyBudgetMs : 0f;
        var result = new List<GroundHazard>((existingHazards?.Count ?? 0) + 8);
        var hasActiveBoss = false;
        var hasChilledGroundOnlyBoss = false;
        var hasLargeGroundDegenContext = false;
        if (entities is { Count: > 0 })
        {
            for (var i = 0; i < entities.Count; i++)
            {
                var ent = entities[i];
                if (Vector2.DistanceSquared(ent.Grid, playerGrid) > 100f * 100f)
                    continue;
                if (ent.Category == Poe2Live.EntityCategory.Monster
                    && ent.IsAlive
                    && !ent.IsFriendly
                    && IsBossLike(ent))
                {
                    hasActiveBoss = true;
                    if (IsChilledGroundOnlyBossMetadata(ent.Metadata))
                        hasChilledGroundOnlyBoss = true;
                    if (IsLargeGroundDegenBossMetadata(ent.Metadata))
                        hasLargeGroundDegenContext = true;
                }
                else if (!string.IsNullOrEmpty(ent.Metadata)
                    && (ent.Metadata.Contains("CanopyBossRitualAltar", StringComparison.OrdinalIgnoreCase)
                        || ent.Metadata.Contains("SummonFinnBoss", StringComparison.OrdinalIgnoreCase)
                        || ent.Metadata.Contains("RitualRuneObject", StringComparison.OrdinalIgnoreCase)))
                {
                    hasLargeGroundDegenContext = true;
                }
            }
        }

        if (existingHazards is { Count: > 0 })
        {
            for (var i = 0; i < existingHazards.Count; i++)
            {
                var hazard = existingHazards[i];
                var isChasingMonsterHazard = IsChasingHazardMetadata(hazard.Metadata);
                var isSurgeMonsterHazard = IsSurgeHazardMetadata(hazard.Metadata);

                if (isSurgeMonsterHazard)
                {
                    var surgeThreat = MathF.Max(hazard.ThreatWeight, 4.2f);
                    var surgeTtc = hazard.TimeToImpactMs > 0f ? hazard.TimeToImpactMs : 180f;
                    var surgeVel = velocityTracker is not null && hazard.EntityId != 0
                        ? velocityTracker.GetVelocity(hazard.EntityId)
                        : Vector2.Zero;
                    result.Add(hazard with
                    {
                        Radius = MathF.Max(hazard.Radius, 15.5f),
                        ThreatWeight = surgeThreat,
                        TimeToImpactMs = surgeTtc,
                        Velocity = surgeVel,
                    });

                    // Live-verified on Lachlann V3 (inc_20261227_021232 F138-F140):
                    // BitterGuyWifeSurge / Child1Surge_ / Child2Surge dealt 8 hits (-424 HP) including a lethal
                    // cold wave at d=17.8..21.4 along the Surge->player axis. Synthesize a perpendicular-escapable
                    // Line wave (length=24f, radius=6.5f) for fresh Surges (age <= 1800ms) within 28f of player.
                    var surgeAgeMs = velocityTracker is not null && hazard.EntityId != 0
                        ? velocityTracker.GetTrackedAgeMs(hazard.EntityId)
                        : 0L;
                    var toPlayer = playerGrid - hazard.Grid;
                    var distToPlayer = toPlayer.Length();
                    if (surgeAgeMs <= 1800 && distToPlayer <= 28f)
                    {
                        var waveDir = Vector2.Zero;
                        var surgeSpeed = surgeVel.Length();
                        if (surgeSpeed >= 3.0f)
                        {
                            waveDir = surgeVel / surgeSpeed;
                        }
                        else if (distToPlayer > 0.5f)
                        {
                            var toPlayerDir = toPlayer / distToPlayer;
                            if (entities is { Count: > 0 } && hazard.EntityId != 0)
                            {
                                for (var eIdx = 0; eIdx < entities.Count; eIdx++)
                                {
                                    var se = entities[eIdx];
                                    if (se.Id != hazard.EntityId)
                                        continue;
                                    if (se.HasRotation && MathF.Abs(se.Rotation) >= 1e-4f)
                                    {
                                        var rotDir = new Vector2(MathF.Cos(se.Rotation), MathF.Sin(se.Rotation));
                                        if (Vector2.Dot(rotDir, toPlayerDir) >= 0.35f)
                                            waveDir = rotDir;
                                    }
                                    break;
                                }
                            }

                            if (waveDir.LengthSquared() < 1e-4f)
                            {
                                waveDir = velocityTracker is not null && hazard.EntityId != 0
                                    ? velocityTracker.GetOrLatchHazardDirection(hazard.EntityId, toPlayerDir)
                                    : toPlayerDir;
                            }
                        }

                        if (waveDir.LengthSquared() > 1e-4f)
                        {
                            result.Add(hazard with
                            {
                                ShortName = $"{hazard.ShortName}:Wave",
                                Shape = HazardShapeKind.Line,
                                Direction = waveDir,
                                Length = 24f,
                                Radius = 6.5f,
                                ThreatWeight = surgeThreat,
                                TimeToImpactMs = surgeTtc,
                                Velocity = surgeVel,
                            });
                        }
                    }

                    continue;
                }

                // Live-verified on Lachlann V3 & V14: BitterGuyWifeChasingDaemon & BitterGuyWifeGhost
                // chase rapidly and unleash a ~13-cell Cold Nova (-144/-165 HP). Give ChasingDaemon a 13.5f
                // keepout radius & longer chase corridor so AI dodges well before detonation!
                if (isChasingMonsterHazard)
                {
                    var isDaemonNova = !string.IsNullOrEmpty(hazard.Metadata)
                        && (hazard.Metadata.Contains("ChasingDaemon", StringComparison.OrdinalIgnoreCase)
                            || hazard.Metadata.Contains("ObsidianStorm", StringComparison.OrdinalIgnoreCase)
                            || hazard.Metadata.Contains("SoulOrbLarge", StringComparison.OrdinalIgnoreCase));
                    var isSoulOrbLarge = !string.IsNullOrEmpty(hazard.Metadata)
                        && hazard.Metadata.Contains("SoulOrbLarge", StringComparison.OrdinalIgnoreCase);
                    var chaseRadius = MathF.Max(hazard.Radius, isSoulOrbLarge ? 13.0f : (isDaemonNova ? 13.5f : 10.5f));
                    var chaseWeight = MathF.Max(hazard.ThreatWeight, 4.2f);
                    var vel = velocityTracker is not null && hazard.EntityId != 0
                        ? velocityTracker.GetVelocity(hazard.EntityId)
                        : Vector2.Zero;
                    var speed = vel.Length();
                    if (speed >= 3.0f)
                    {
                        var velDir = vel / speed;
                        var toPlayer = playerGrid - hazard.Grid;
                        var toPlayerLen = toPlayer.Length();
                        var projAlong = Vector2.Dot(velDir, toPlayer);
                        var ttcMs = projAlong > 0f
                            ? MathF.Max(0f, ((projAlong - chaseRadius) / speed) * 1000f - effLatencyMs)
                            : 200f;
                        var chasingPlayer = projAlong > 0f && toPlayerLen > 0.5f
                            && Vector2.Dot(velDir, toPlayer / toPlayerLen) >= 0.45f;
                        if (chasingPlayer)
                        {
                            var latencyLead = MathF.Min(speed * (effLatencyMs / 1000f), 4.5f);
                            var corridorLen = isDaemonNova
                                ? Math.Clamp(speed * 0.85f, 12.0f, 20.0f) + latencyLead
                                : Math.Clamp(speed * 0.75f, 9.5f, 16.5f) + latencyLead;
                            result.Add(hazard with
                            {
                                Shape = HazardShapeKind.Line,
                                Direction = velDir,
                                Length = corridorLen,
                                Radius = isDaemonNova ? MathF.Max(chaseRadius, 12.0f) : MathF.Max(MathF.Min(chaseRadius, 10.5f), 9.5f),
                                ThreatWeight = chaseWeight,
                                TimeToImpactMs = ttcMs,
                                Velocity = vel,
                            });
                            continue;
                        }
                    }

                    result.Add(hazard with
                    {
                        Radius = chaseRadius,
                        ThreatWeight = chaseWeight,
                        TimeToImpactMs = hazard.TimeToImpactMs > 0f ? hazard.TimeToImpactMs : 220f,
                        Velocity = vel,
                    });
                    continue;
                }

                // Live-verified on The Executioner (boss_probe_164903, inc_174131, inc_174333, inc_20261227_234842_804):
                // ServerResumingEffect is the ~1.6-2.0s Guillotine Drop whose detonation one-shots (411 EHP -> 0)
                // all the way out to dist=18.6. Keep full lethal radius (21.5f in boss fights, weight 5.2f so minor
                // ground patches never push the player back inside its blast zone) even when velocityTracker is null.
                var isServerResumingEffect = !string.IsNullOrEmpty(hazard.Metadata)
                    && hazard.Metadata.EndsWith("/ServerResumingEffect", StringComparison.OrdinalIgnoreCase);
                if (isServerResumingEffect)
                {
                    var vel = velocityTracker is not null && hazard.EntityId != 0
                        ? velocityTracker.GetVelocity(hazard.EntityId)
                        : Vector2.Zero;
                    var speed = vel.Length();
                    var resumeRadius = hasActiveBoss ? MathF.Max(hazard.Radius, 21.5f) : MathF.Max(hazard.Radius, 9.5f);
                    var shiftGrid = speed >= 3f
                        ? hazard.Grid + vel * MathF.Min(0.35f, MathF.Max(0.12f, effLatencyMs / 1000f))
                        : hazard.Grid;
                    result.Add(hazard with
                    {
                        ShortName = hasActiveBoss ? "Guillotine:ServerResumingEffect" : "ServerResumingEffect",
                        Grid = shiftGrid,
                        Radius = resumeRadius,
                        ThreatWeight = MathF.Max(hazard.ThreatWeight, hasActiveBoss ? 5.2f : 4.2f),
                        DistanceFromPlayer = Vector2.Distance(playerGrid, shiftGrid),
                        TimeToImpactMs = hazard.TimeToImpactMs > 0f ? MathF.Min(hazard.TimeToImpactMs, 200f) : 200f,
                        Velocity = vel,
                    });
                    continue;
                }

                if (velocityTracker is not null && hazard.EntityId != 0)
                {
                    var isServerEffect = !string.IsNullOrEmpty(hazard.Metadata)
                        && hazard.Metadata.EndsWith("/ServerEffect", StringComparison.OrdinalIgnoreCase);
                    var isVisibleServerGroundEffect = !string.IsNullOrEmpty(hazard.Metadata)
                        && hazard.Metadata.Contains("VisibleServerGroundEffect", StringComparison.OrdinalIgnoreCase);
                    var trackedAgeMs = velocityTracker.GetTrackedAgeMs(hazard.EntityId);
                    var movedCells = velocityTracker.GetMovedCells(hazard.EntityId);
                    var vel = velocityTracker.GetVelocity(hazard.EntityId);
                    var speed = vel.Length();

                    // Live-verified on King in the Mists (inc_20261227_070319_692 F123..F182):
                    // Blood/Ritual VisibleServerGroundEffect pools deal lethal continuous DoT (-257 HP across 32 ticks
                    // out to d=15.9) even after 3.2s; NEVER shrink them to Lachlann's 4.4f chilled-ground stub!
                    // Only Lachlann/BitterGuy chilled-ground patches (and non-boss ambient pools) decay to 4.4f/1.1f.
                    if (isVisibleServerGroundEffect && speed < 4f && movedCells < 1.0f)
                    {
                        if (hasLargeGroundDegenContext)
                        {
                            result.Add(hazard with
                            {
                                ShortName = "BloodPool:VSGE",
                                Radius = MathF.Max(hazard.Radius, 16.5f),
                                ThreatWeight = MathF.Max(hazard.ThreatWeight, 3.2f),
                                TimeToImpactMs = 450f,
                            });
                        }
                        else if (hasActiveBoss && !hasChilledGroundOnlyBoss)
                        {
                            // Non-VoodooKing bosses (e.g. Executioner burning ground / Geonor sword ice):
                            // keep 8.0f during initial eruption (<3.2s) and compact 5.8f after so patches don't
                            // swallow tight arenas and force endless rolls into melee adds.
                            var bossPoolRadius = trackedAgeMs > 3200
                                ? MathF.Max(hazard.Radius, 5.8f)
                                : MathF.Max(hazard.Radius, 8.0f);
                            result.Add(hazard with
                            {
                                ShortName = "GroundDegen:VSGE",
                                Radius = bossPoolRadius,
                                ThreatWeight = trackedAgeMs > 3200 ? 2.0f : 3.0f,
                                TimeToImpactMs = trackedAgeMs > 3200 ? 450f : (hazard.TimeToImpactMs > 0f ? hazard.TimeToImpactMs : 220f),
                            });
                        }
                        else if (trackedAgeMs > 3200)
                        {
                            result.Add(hazard with
                            {
                                Radius = MathF.Min(hazard.Radius, 4.4f),
                                ThreatWeight = 1.1f,
                                TimeToImpactMs = 600f,
                            });
                        }
                        else
                        {
                            result.Add(hazard with
                            {
                                Radius = MathF.Max(hazard.Radius, 8.2f),
                                ThreatWeight = 3.2f,
                                TimeToImpactMs = hazard.TimeToImpactMs > 0f ? hazard.TimeToImpactMs : 220f,
                            });
                        }
                        continue;
                    }

                    if (isServerEffect && speed < 4f && trackedAgeMs > 4500)
                    {
                        var isStackedPool = false;
                        for (var otherIdx = 0; otherIdx < existingHazards.Count; otherIdx++)
                        {
                            var other = existingHazards[otherIdx];
                            if (other.EntityId == hazard.EntityId || string.IsNullOrEmpty(other.Metadata))
                                continue;
                            if (other.Metadata.EndsWith("/ServerEffect", StringComparison.OrdinalIgnoreCase)
                                && Vector2.DistanceSquared(other.Grid, hazard.Grid) <= 2.25f)
                            {
                                isStackedPool = true;
                                break;
                            }
                        }
                        var stackedRadius = hasLargeGroundDegenContext ? 11.5f : 7.2f;
                        var stackedWeight = hasLargeGroundDegenContext ? 3.2f : 2.8f;
                        result.Add(hazard with
                        {
                            ShortName = isStackedPool && hasLargeGroundDegenContext ? "BloodPool:ServerEffect" : hazard.ShortName,
                            Radius = isStackedPool ? stackedRadius : 2.6f,
                            ThreatWeight = isStackedPool ? stackedWeight : 2.0f,
                            TimeToImpactMs = isStackedPool ? (hasLargeGroundDegenContext ? 450f : 350f) : 500f,
                        });
                        continue;
                    }
                    if (!string.IsNullOrEmpty(hazard.Metadata)
                        && (hazard.Metadata.Contains("StormcallArenaMarker", StringComparison.OrdinalIgnoreCase)
                            || hazard.Metadata.Contains("MeteorMarker", StringComparison.OrdinalIgnoreCase)))
                    {
                        result.Add(hazard with
                        {
                            TimeToImpactMs = MathF.Max(180f, 1500f - trackedAgeMs),
                        });
                        continue;
                    }
                    if (!string.IsNullOrEmpty(hazard.Metadata)
                        && hazard.Metadata.Contains("InvisibleProj", StringComparison.OrdinalIgnoreCase)
                        && speed < 4f && trackedAgeMs > 2500)
                        continue;

                    // Live-verified on Rathbreaker (G2_1, inc_20261228_044447_327 & inc_20261228_045246_520):
                    // Run 2 proved 146/154 HyenaCentaurSpearBallistic entities stay motionless (0 movement) for up to 14.8s
                    // across the cliffside arena while fresh volleys spawn continuously; even a 1800ms cutoff still left
                    // ~18 circles overlapping simultaneously (59/120 traces stuck in HazardEscape, Boss killed us via
                    // BossEffect x10 = -746 HP while DPS collapsed to 0.24%/s). Only dodge actively moving spears or
                    // brand-new spawns (<=450ms); ignore settled motionless spears immediately.
                    if (!string.IsNullOrEmpty(hazard.Metadata)
                        && hazard.Metadata.Contains("HyenaCentaurSpearBallistic", StringComparison.OrdinalIgnoreCase)
                        && speed < 3f && movedCells < 0.8f && trackedAgeMs > 450)
                        continue;

                    if (isServerEffect && speed < 4f && trackedAgeMs >= 260)
                    {
                        var freshRadius = hasActiveBoss ? 12.5f : 8.8f;
                        result.Add(hazard with
                        {
                            Radius = MathF.Max(hazard.Radius, freshRadius),
                            ThreatWeight = MathF.Max(hazard.ThreatWeight, 3.8f),
                            TimeToImpactMs = hazard.TimeToImpactMs > 0f ? hazard.TimeToImpactMs : 180f,
                        });
                        continue;
                    }

                    if (speed >= 6f)
                    {
                        var velDir = vel / speed;
                        var shift = vel * (effLatencyMs / 1000f);
                        var shiftLen = shift.Length();
                        if (shiftLen > 12f)
                            shift *= 12f / shiftLen;
                        var shiftedGrid = hazard.Grid + shift;

                        var toPlayer = playerGrid - hazard.Grid;
                        var projAlong = Vector2.Dot(velDir, toPlayer);
                        var ttcMs = hazard.TimeToImpactMs;
                        if (projAlong > 0f)
                        {
                            var computedTtc = MathF.Max(0f, ((projAlong - hazard.Radius) / speed) * 1000f - effLatencyMs);
                            ttcMs = ttcMs > 0f ? MathF.Min(ttcMs, computedTtc) : computedTtc;
                        }

                        var shape = hazard.Shape;
                        var length = hazard.Length;
                        var radius = hazard.Radius;
                        var threatWeight = hazard.ThreatWeight;
                        var looksLikeProjectile = !string.IsNullOrEmpty(hazard.Metadata)
                            && ContainsAnyIgnoreCase(hazard.Metadata, ProjectileHazardKeywords);
                        var isBossOrHeavyProjectile = looksLikeProjectile
                            && ContainsAnyIgnoreCase(hazard.Metadata, BossOrHeavyProjectileKeywords);
                        var toPlayerLen = toPlayer.Length();
                        var aimCosThreshold = isBossOrHeavyProjectile ? 0.64f : 0.72f;
                        var perpDistToRay = toPlayerLen > 0.5f
                            ? MathF.Abs(velDir.X * toPlayer.Y - velDir.Y * toPlayer.X)
                            : 0f;
                        var headedTowardPlayer = projAlong > 0f && toPlayerLen > 0.5f
                            && Vector2.Dot(velDir, toPlayer / toPlayerLen) >= aimCosThreshold;
                        // Also catch close side-grazing Boss projectiles (e.g. CleaveBalls at d=3.1 where cos < 0.64
                        // yet perpendicular distance to flight line is <= 10 cells): previously these fell through to
                        // Circle + shiftedGrid (+11.4 cells), teleporting past the player ("haz=clear(11)" -> -24HP death!).
                        var closeBossCorridorThreat = isBossOrHeavyProjectile
                            && toPlayerLen <= 22f
                            && projAlong > -1.5f
                            && perpDistToRay <= 6.0f;

                        if (isBossOrHeavyProjectile && speed >= 12f && (headedTowardPlayer || closeBossCorridorThreat))
                        {
                            // Proactive corridor ONLY for Boss/heavy projectiles actually aimed toward or grazing the player
                            // (ignores the 7/8 shards in a 360-degree RustKing fan that are flying away from us!).
                            var isMastodonBall = hazard.Metadata.Contains("MastodonNecroBossBall", StringComparison.OrdinalIgnoreCase);
                            shape = HazardShapeKind.Line;
                            // Live-verified on inc_20261229_044612 (HIT118 perp=5.24, HIT163 perp=4.74):
                            // SoulOrbLarge emits a 10-ball 360-deg nova (15.7 cells between balls at d=25).
                            // 4.6f missed perp=4.74..5.24 ("hz=clear"); 8.0f sealed the ring.
                            // 5.8f x 30f catches perp<=5.8 while leaving a 4.1-cell clear lane between balls!
                            length = isMastodonBall
                                ? Math.Clamp(speed * 0.36f, 16f, 30f)
                                : Math.Clamp(speed * 0.75f, 16f, 38f);
                            radius = isMastodonBall
                                ? MathF.Max(hazard.Radius, 5.8f)
                                : MathF.Max(MathF.Min(hazard.Radius, 5.2f), 4.4f);
                            threatWeight = MathF.Max(hazard.ThreatWeight, isMastodonBall ? 4.3f : 3.6f);
                        }
                        else if (looksLikeProjectile && speed >= 18f && headedTowardPlayer)
                        {
                            // Basic trash arrows/spit: short tight corridor so stray trash archers never spam Space roll
                            shape = HazardShapeKind.Line;
                            length = Math.Clamp(speed * 0.40f, 10f, 18f);
                            radius = MathF.Min(hazard.Radius, 3.5f);
                        }
                        else if (!looksLikeProjectile && speed >= 18f)
                        {
                            var maxLineLen = speed >= 80f ? 48f : 36f;
                            if (shape == HazardShapeKind.Circle && speed >= 22f)
                            {
                                shape = HazardShapeKind.Line;
                                length = Math.Clamp(speed * 0.65f, 14f, maxLineLen);
                                radius = MathF.Max(hazard.Radius, 4.5f);
                            }
                            else if (shape == HazardShapeKind.Line)
                            {
                                length = length > 0.5f ? length : Math.Clamp(speed * 0.65f, 14f, maxLineLen);
                                radius = MathF.Max(hazard.Radius, 4.5f);
                            }
                        }

                        var direction = shape == HazardShapeKind.Cone && hazard.Direction.LengthSquared() > 1e-4f
                            ? hazard.Direction
                            : velDir;

                        // CRITICAL (Draven CleaveBalls blackbox inc_20261226_223823): fast projectiles (~95 cells/s)
                        // produce shiftLen = 11.4 cells. Shifting a Line's START origin forward by 11.4 cells teleports
                        // the corridor PAST the player, leaving a 12-cell blind spot ("haz=clear(13)" while taking -116HP)!
                        // For Line corridors, anchor Grid at hazard.Grid and add shiftLen to Length instead!
                        // Never shift a Circle hazard PAST the player along its flight path (prevents fast projectiles
                        // from teleporting 11+ cells behind the player and reading as safe).
                        if (shape != HazardShapeKind.Line && projAlong > 0f && shiftLen > projAlong)
                            shiftedGrid = hazard.Grid + velDir * projAlong;

                        var finalGrid = shape == HazardShapeKind.Line ? hazard.Grid : shiftedGrid;
                        var finalLength = shape == HazardShapeKind.Line ? (length + shiftLen) : length;

                        result.Add(hazard with
                        {
                            Grid = finalGrid,
                            Radius = radius,
                            ThreatWeight = threatWeight,
                            DistanceFromPlayer = Vector2.Distance(playerGrid, finalGrid),
                            Shape = shape,
                            Direction = direction,
                            Length = finalLength,
                            TimeToImpactMs = ttcMs,
                            Velocity = vel,
                        });
                        continue;
                    }
                }

                result.Add(hazard);
            }
        }

        if (entities is not { Count: > 0 })
            return result;

        HashSet<uint>? bossLineActionIds = null;
        HashSet<uint>? existingHazardIds = null;
        if (result.Count > 0)
        {
            existingHazardIds = new HashSet<uint>(result.Count);
            for (var i = 0; i < result.Count; i++)
            {
                if (result[i].EntityId != 0)
                    existingHazardIds.Add(result[i].EntityId);
            }
        }

        List<Poe2Live.EntityDot>? activeBosses = null;
        var anyBossCasting = false;

        for (var i = 0; i < entities.Count; i++)
        {
            var e = entities[i];
            if (e.Category != Poe2Live.EntityCategory.Monster || !e.IsAlive || e.IsFriendly)
                continue;

            if (IsBossLike(e) && Vector2.DistanceSquared(e.Grid, playerGrid) <= 100f * 100f)
            {
                (activeBosses ??= new List<Poe2Live.EntityDot>(2)).Add(e);
                if (e.Action is { Phase: Poe2Live.ActorActionPhase.Startup or Poe2Live.ActorActionPhase.Active })
                    anyBossCasting = true;
            }

            if (e.Action is { } act
                && (act.Phase == Poe2Live.ActorActionPhase.Startup || act.Phase == Poe2Live.ActorActionPhase.Active))
            {
                var isPosWindup = string.Equals(act.SkillName, "boss_windup", StringComparison.OrdinalIgnoreCase);
                // Positioned heavy windup (e.g. Azarian 1.70s DoubleSlam / 1.90s LacerateFire):
                // During the early windup (> 680ms remaining), the Boss is still tracking/turning; let the player
                // calmly strafe in midfield without burning Roll early. In the final 680ms before impact, emit a
                // crisp perpendicular-escapable Line along Boss -> Player so the character dodges/rolls 90 deg
                // sideways (never straight back into corner braziers!) right before the lethal slam/fire wave lands!
                if (isPosWindup && act.Phase == Poe2Live.ActorActionPhase.Startup && act.RemainingStartupMs > 780f)
                    continue;

                Vector2 dir;
                if (act.DestinationGrid is { } dst && Vector2.DistanceSquared(dst, e.Grid) > 1f)
                    dir = Vector2.Normalize(dst - e.Grid);
                else if (e.HasRotation)
                    dir = new Vector2(MathF.Cos(e.Rotation), MathF.Sin(e.Rotation));
                else if (Vector2.DistanceSquared(playerGrid, e.Grid) > 1f)
                    dir = Vector2.Normalize(playerGrid - e.Grid);
                else
                    dir = new Vector2(1f, 0f);

                var ttcMs = act.Phase == Poe2Live.ActorActionPhase.Active
                    ? 0f
                    : MathF.Max(0f, act.RemainingStartupMs - effLatencyMs);

                var isBossActor = IsBossLike(e);
                var distToActor = Vector2.Distance(playerGrid, e.Grid);
                var shape = ResolveActionShape(act.ShapeHint, act.SkillName);
                if (isPosWindup)
                {
                    var isForsakenSonWindup = !string.IsNullOrEmpty(e.Metadata)
                        && e.Metadata.Contains("ForsakenSon", StringComparison.OrdinalIgnoreCase);
                    if (isForsakenSonWindup)
                    {
                        const float lineLen = 95f;
                        const float lineRadius = 13.0f;
                        if (distToActor <= lineLen)
                        {
                            // Single source of truth for Azarian's real ActorAction windup (final <=780ms or Active):
                            // latch for 1500ms so one clean perpendicular escape clears it without mid-slam latch expiry.
                            var latchedDir = velocityTracker is not null
                                ? velocityTracker.GetOrLatchHazardDirection(e.Id ^ 0x5A5A0000u, dir, maxLatchMs: 1500)
                                : dir;
                            var distToLine = DistanceToRaySegment(playerGrid - e.Grid, latchedDir, lineLen);
                            result.Add(new GroundHazard(
                                EntityId: e.Id,
                                Metadata: e.Metadata ?? "",
                                ShortName: "ForsakenSonSlamLine",
                                Grid: e.Grid,
                                Radius: lineRadius,
                                ThreatWeight: 5.4f,
                                DistanceFromPlayer: distToLine,
                                Shape: HazardShapeKind.Line,
                                Direction: latchedDir,
                                Length: lineLen,
                                HalfAngleRad: 0f,
                                TimeToImpactMs: MathF.Max(60f, MathF.Min(ttcMs, 460f)),
                                Velocity: Vector2.Zero,
                                IsFromActorAction: true));
                        }
                        continue;
                    }
                    var slamLineLen = 56f;
                    var slamLineRadius = 12.0f;
                    if (distToActor <= slamLineLen)
                    {
                        var latchedDir = velocityTracker is not null
                            ? velocityTracker.GetOrLatchHazardDirection(e.Id ^ 0x5A5A0000u, dir, maxLatchMs: 2200)
                            : dir;
                        var distToLine = DistanceToRaySegment(playerGrid - e.Grid, latchedDir, slamLineLen);
                        result.Add(new GroundHazard(
                            EntityId: e.Id,
                            Metadata: e.Metadata ?? "",
                            ShortName: "BossWindupLine",
                            Grid: e.Grid,
                            Radius: slamLineRadius,
                            ThreatWeight: 4.6f,
                            DistanceFromPlayer: distToLine,
                            Shape: HazardShapeKind.Line,
                            Direction: latchedDir,
                            Length: slamLineLen,
                            HalfAngleRad: 0f,
                            TimeToImpactMs: MathF.Max(60f, ttcMs),
                            Velocity: Vector2.Zero,
                            IsFromActorAction: true));
                    }
                    continue;
                }
                // Universal Boss-metadata fallback when SkillId is randomized/unmapped and ShapeHint is absent:
                // synthesize a directional 36-cell / 50-deg Cone at mid-long range or a 15-cell melee Circle when close.
                if (isBossActor
                    && string.IsNullOrWhiteSpace(act.ShapeHint)
                    && shape == HazardShapeKind.Circle
                    && act.DestinationGrid is null
                    && distToActor > 15f)
                {
                    shape = HazardShapeKind.Cone;
                }

                Vector2 hazardGrid;
                float radius;
                float length = 0f;
                float halfAngleRad = 0f;
                Vector2 velocity = default;

                if (shape == HazardShapeKind.Cone)
                {
                    hazardGrid = e.Grid;
                    length = act.Range > 1f ? act.Range : (isBossActor ? 36f : 22f);
                    // When an unmapped Boss action has no reliable facing rotation (rot=NaN/0, so dir falls back to
                    // playerGrid - e.Grid), cap fallback Cone range to 24f so long-range kiting at d=28..45 is never
                    // trapped in an arena-wide 39.4f tracking cone (while keeping close-range 15f melee slams intact).
                    var isKnownProfile = Poe2Live.IsKnownSkillFrameProfile(act.SkillId);
                    if (isBossActor
                        && !isKnownProfile
                        && act.DestinationGrid is null
                        && (!e.HasRotation || MathF.Abs(e.Rotation) < 1e-4f))
                    {
                        length = MathF.Min(length, 24f);
                    }
                    halfAngleRad = (act.HalfAngleDeg > 1f ? act.HalfAngleDeg : (isBossActor ? 50f : 42f)) * MathF.PI / 180f;
                    radius = length;
                }
                else if (shape == HazardShapeKind.Line)
                {
                    hazardGrid = e.Grid;
                    length = act.Range > 1f ? act.Range : 34f;
                    radius = act.WidthOrRadius > 1f ? act.WidthOrRadius : 5.5f;
                    velocity = dir * (length / MathF.Max(0.18f, act.ActiveMs / 1000f));
                    if (isBossActor)
                        (bossLineActionIds ??= new HashSet<uint>()).Add(e.Id);
                }
                else
                {
                    hazardGrid = act.DestinationGrid ?? e.Grid;
                    var defaultCircleRadius = isBossActor ? 15f : 14f;
                    radius = act.WidthOrRadius > 1f
                        ? act.WidthOrRadius
                        : (act.Range > 1f ? MathF.Min(act.Range, 18f) : defaultCircleRadius);
                }

                var shortName = !string.IsNullOrWhiteSpace(act.SkillName)
                    ? act.SkillName
                    : ExtractShortName(e.Metadata);

                var actionHazard = new GroundHazard(
                    EntityId: e.Id,
                    Metadata: e.Metadata ?? "",
                    ShortName: shortName,
                    Grid: hazardGrid,
                    Radius: radius,
                    ThreatWeight: isBossActor ? 4.2f : 2.6f,
                    DistanceFromPlayer: Vector2.Distance(playerGrid, hazardGrid),
                    Shape: shape,
                    Direction: dir,
                    Length: length,
                    HalfAngleRad: halfAngleRad,
                    TimeToImpactMs: ttcMs,
                    Velocity: velocity,
                    IsFromActorAction: true);
                result.Add(actionHazard);

                // Close-range Boss slam protection: when a Boss executes an active Cone/cleave while the player is
                // inside melee slam range (<= 15 cells) but oblique to e.Rotation, also emit a 15-cell melee Circle
                // so heavy 360-degree / close-range slams (-120/-152 HP) trigger immediate proactive dodge rolls!
                if (isBossActor
                    && shape == HazardShapeKind.Cone
                    && act.DestinationGrid is null
                    && distToActor <= MathF.Max(15f, act.WidthOrRadius)
                    && !IsPointInsideHazard(playerGrid, actionHazard, 0f))
                {
                    var meleeSlamRadius = MathF.Max(15f, act.WidthOrRadius);
                    result.Add(new GroundHazard(
                        EntityId: e.Id,
                        Metadata: e.Metadata ?? "",
                        ShortName: $"{shortName}:MeleeSlam",
                        Grid: e.Grid,
                        Radius: meleeSlamRadius,
                        ThreatWeight: 4.2f,
                        DistanceFromPlayer: distToActor,
                        Shape: HazardShapeKind.Circle,
                        Direction: Vector2.Zero,
                        Length: 0f,
                        HalfAngleRad: 0f,
                        TimeToImpactMs: ttcMs,
                        Velocity: Vector2.Zero,
                        IsFromActorAction: true));
                }
            }
        }

        if (velocityTracker is not null)
        {
            for (var i = 0; i < entities.Count; i++)
            {
                var e = entities[i];
                if (!IsBossLike(e) || !e.IsAlive || e.IsFriendly)
                    continue;
                if (bossLineActionIds is not null && bossLineActionIds.Contains(e.Id))
                    continue;

                var vel = velocityTracker.GetVelocity(e.Id);
                var speed = vel.Length();
                var isMastodonBoss = !string.IsNullOrEmpty(e.Metadata)
                    && e.Metadata.Contains("MastodonBoss", StringComparison.OrdinalIgnoreCase);
                var isForsakenSonActor = !string.IsNullOrEmpty(e.Metadata)
                    && e.Metadata.Contains("ForsakenSon", StringComparison.OrdinalIgnoreCase);
                var toPlayer = playerGrid - e.Grid;
                var dist = toPlayer.Length();
                // Live-verified on V37 Att 1 & V39 Att 1 (inc_20261229_124553 -415HP):
                // When Azarian sprints/charges at >=22 cells/s, BossCharge:ForsakenSon ALREADY models his directed
                // spinning rush as a Line hazard; emitting a simultaneous 26-cell Circle vetoed 90-deg perpendicular
                // sidesteps and forced collinear South retreat down his charge lane! Suppress the Circle while charging.
                var azarianIsCharging = speed >= 22f && dist <= 52f && toPlayer.LengthSquared() > 1f
                    && Vector2.Dot(vel / speed, toPlayer / dist) >= 0.45f;
                var azarianSpinTriggerDist = speed >= 10f ? 28.5f : 25.5f;
                var azarianSpinRadius = speed >= 10f ? 26.0f : 23.0f;
                if (isForsakenSonActor && !azarianIsCharging && dist <= azarianSpinTriggerDist)
                {
                    result.Add(new GroundHazard(
                        EntityId: e.Id,
                        Metadata: e.Metadata ?? "",
                        ShortName: "ForsakenSonMeleeSpin",
                        Grid: e.Grid,
                        Radius: azarianSpinRadius,
                        ThreatWeight: 4.7f,
                        DistanceFromPlayer: dist,
                        Shape: HazardShapeKind.Circle,
                        Direction: default,
                        Length: 0f,
                        HalfAngleRad: 0f,
                        TimeToImpactMs: 140f,
                        Velocity: vel,
                        IsFromActorAction: true));
                }
                // Live-verified on G2_5_2 Blackrib Pit dual-boss (inc_20261229_040427): while player focuses Iktab,
                // MastodonBoss walks/tramples into melee (5x -469 HP + 2x -209 HP charge). Keep a 14.5f cleave bubble
                // around the nearest MastodonBoss anchor once it closes within 20f (dedup across its 5 sub-entities!).
                if (isMastodonBoss && dist <= 22f)
                {
                    var alreadyAddedMastodonCleave = false;
                    for (var rIdx = result.Count - 1; rIdx >= 0; rIdx--)
                    {
                        if (result[rIdx].ShortName == "MastodonMeleeCleave")
                        {
                            alreadyAddedMastodonCleave = true;
                            break;
                        }
                    }
                    if (!alreadyAddedMastodonCleave)
                    {
                        result.Add(new GroundHazard(
                            EntityId: e.Id,
                            Metadata: e.Metadata ?? "",
                            ShortName: "MastodonMeleeCleave",
                            Grid: e.Grid,
                            Radius: 16.5f,
                            ThreatWeight: 4.1f,
                            DistanceFromPlayer: dist,
                            Shape: HazardShapeKind.Circle,
                            Direction: default,
                            Length: 0f,
                            HalfAngleRad: 0f,
                            TimeToImpactMs: 180f,
                            Velocity: vel,
                            IsFromActorAction: true));
                    }
                }
                var minChargeSpeed = isForsakenSonActor ? 14f : 20f;
                if (speed < minChargeSpeed)
                    continue;
                if (dist < 4f || dist > (isForsakenSonActor ? 54f : 44f))
                    continue;

                var velDir = vel / speed;
                var align = Vector2.Dot(velDir, toPlayer / dist);
                if (align < (isForsakenSonActor ? 0.50f : 0.78f))
                    continue;

                var start = velocityTracker.EstimatePositionWithLatency(e.Id, e.Grid, effLatencyMs, 14f);
                var length = Math.Clamp(speed * 0.95f, 20f, isForsakenSonActor ? 46f : 38f);
                var chargeRadius = isMastodonBoss ? 11.5f : (isForsakenSonActor ? 17.5f : 6.5f);
                var ttcMs = MathF.Max(0f, ((dist - chargeRadius) / speed) * 1000f - effLatencyMs);

                result.Add(new GroundHazard(
                    EntityId: e.Id,
                    Metadata: e.Metadata ?? "",
                    ShortName: $"BossCharge:{ExtractShortName(e.Metadata)}",
                    Grid: start,
                    Radius: chargeRadius,
                    ThreatWeight: isMastodonBoss ? 4.3f : 4.0f,
                    DistanceFromPlayer: Vector2.Distance(playerGrid, start),
                    Shape: HazardShapeKind.Line,
                    Direction: velDir,
                    Length: length,
                    HalfAngleRad: 0f,
                    TimeToImpactMs: ttcMs,
                    Velocity: vel,
                    IsFromActorAction: true));
            }
        }

        // Frame-1 Boss projectile proactive corridor (Draven CleaveBalls / Asinia SoulMortar):
        // Fast ~95 cells/s Boss volleys arrive 75ms after spawning, BEFORE VelocityTracker gets a 2nd frame!
        // On Frame 1 (Velocity ~ 0), infer outward trajectory from nearest Boss -> projectile and project a Line corridor immediately.
        if (activeBosses is { Count: > 0 } && result.Count > 0)
        {
            for (var i = 0; i < result.Count; i++)
            {
                var h = result[i];
                if (h.Shape != HazardShapeKind.Circle || h.Velocity.LengthSquared() >= 16f)
                    continue;
                // HyenaCentaurSpearBallistic rains vertically from cliffside minions and embeds motionless in the ground;
                // it is NOT an outward Boss volley (Draven CleaveBalls / Asinia SoulMortar), so never project a 36x9.6 Line corridor from the Boss.
                if (string.IsNullOrEmpty(h.Metadata)
                    || h.Metadata.Contains("HyenaCentaurSpearBallistic", StringComparison.OrdinalIgnoreCase)
                    || !ContainsAnyIgnoreCase(h.Metadata, ProjectileHazardKeywords)
                    || !ContainsAnyIgnoreCase(h.Metadata, BossOrHeavyProjectileKeywords))
                    continue;
                var isMastodonFrame1Ball = h.Metadata.Contains("MastodonNecroBossBall", StringComparison.OrdinalIgnoreCase);
                var toPlayer = playerGrid - h.Grid;
                var distToPlayer = toPlayer.Length();
                if (distToPlayer < 0.5f || distToPlayer > 36f)
                    continue;

                Vector2 originGrid = activeBosses[0].Grid;
                var bestOriginDist = Vector2.Distance(h.Grid, originGrid);
                var usedSoulOrbOrigin = false;
                // Live-verified on G2_5_2 inc_20261229_044612 f#117: MastodonNecroBossBall spawns as a
                // 10-ball radial nova from BoneCultist_NecromancerBossSoulOrbLarge, NOT from Iktab himself.
                if (isMastodonFrame1Ball)
                {
                    var bestOrbDist = float.MaxValue;
                    for (var eIdx = 0; eIdx < entities.Count; eIdx++)
                    {
                        var orb = entities[eIdx];
                        if (!orb.IsAlive || string.IsNullOrEmpty(orb.Metadata)
                            || !orb.Metadata.Contains("SoulOrbLarge", StringComparison.OrdinalIgnoreCase))
                            continue;
                        var od = Vector2.Distance(h.Grid, orb.Grid);
                        if (od >= 1.5f && od <= 22f && od < bestOrbDist)
                        {
                            bestOrbDist = od;
                            originGrid = orb.Grid;
                            bestOriginDist = od;
                            usedSoulOrbOrigin = true;
                        }
                    }
                }
                if (!usedSoulOrbOrigin)
                {
                    for (var bIdx = 1; bIdx < activeBosses.Count; bIdx++)
                    {
                        var bd = Vector2.Distance(h.Grid, activeBosses[bIdx].Grid);
                        if (bd < bestOriginDist)
                        {
                            bestOriginDist = bd;
                            originGrid = activeBosses[bIdx].Grid;
                        }
                    }
                }
                if (bestOriginDist < 1.5f || bestOriginDist > 34f)
                    continue;

                var outDir = Vector2.Normalize(h.Grid - originGrid);
                if (Vector2.Dot(outDir, toPlayer / distToPlayer) >= 0.52f)
                {
                    result[i] = h with
                    {
                        Shape = HazardShapeKind.Line,
                        Direction = outDir,
                        Length = isMastodonFrame1Ball ? 30f : 36f,
                        Radius = MathF.Max(h.Radius, isMastodonFrame1Ball ? 5.8f : 4.8f),
                        ThreatWeight = MathF.Max(h.ThreatWeight, isMastodonFrame1Ball ? 4.3f : 3.8f),
                        TimeToImpactMs = h.TimeToImpactMs > 0f ? MathF.Min(h.TimeToImpactMs, 110f) : 110f,
                    };
                }
            }
        }

        // Boss Apparitions (e.g. WifeMonsterApparition in Draven's arena / HusbandMonsterApparition in Asinia's):
        // They teleport next to the player and unleash massive ~95 HP slams/cleaves without normal Boss Action flags!
        if (activeBosses is { Count: > 0 })
        {
            for (var i = 0; i < entities.Count; i++)
            {
                var e = entities[i];
                if (e.IsFriendly || !e.IsAlive || string.IsNullOrEmpty(e.Metadata))
                    continue;
                if (!e.Metadata.Contains("Apparition", StringComparison.OrdinalIgnoreCase))
                    continue;
                var dApp = Vector2.Distance(e.Grid, playerGrid);
                if (dApp > 24f)
                    continue;
                result.Add(new GroundHazard(
                    EntityId: e.Id,
                    Metadata: e.Metadata,
                    ShortName: ExtractShortName(e.Metadata),
                    Grid: e.Grid,
                    Radius: 11.5f,
                    ThreatWeight: 4.2f,
                    DistanceFromPlayer: dApp,
                    Shape: HazardShapeKind.Circle,
                    Direction: Vector2.Zero,
                    Length: 0f,
                    HalfAngleRad: 0f,
                    TimeToImpactMs: 150f,
                    Velocity: Vector2.Zero,
                    IsFromActorAction: true));
            }
        }

        // Generic Effect Instancing (Metadata/Effects/Effect, id >= 0xC0000000, reaction == 0, excluding PermanentEffect):
        // During active Boss fights, promote dynamic generic effects spawned in the close-range danger zone
        // or concurrent with a Boss cast into multi-shape (Line / Cone / Circle) evasion hazards.
        // IMPORTANT: keep strict Boss causal link and realistic 9.5f circle radius so player's own Flame Wall /
        // Gas Arrow / Contagion effects NEVER become 20-cell self-dodge zones that starve Boss DPS!
        if (activeBosses is { Count: > 0 })
        {
            List<Vector2>? friendlyMinionPositions = null;
            List<Vector2>? friendlySpellOriginPositions = null;
            Vector2? wolfFogDaemonPos = null;
            for (var fIdx = 0; fIdx < entities.Count; fIdx++)
            {
                var fe = entities[fIdx];
                if (fe.IsAlive
                    && fe.Grid.LengthSquared() >= 1f
                    && !string.IsNullOrEmpty(fe.Metadata)
                    && fe.Metadata.Contains("BaronBossCorruptedWolfFogDaemon", StringComparison.OrdinalIgnoreCase))
                {
                    wolfFogDaemonPos = fe.Grid;
                }
                if (fe.IsFriendly
                    && fe.Category != Poe2Live.EntityCategory.Player
                    && fe.Grid.LengthSquared() >= 1f
                    && !string.IsNullOrEmpty(fe.Metadata))
                {
                    if (fe.Metadata.Contains("PlayerSummoned", StringComparison.OrdinalIgnoreCase)
                        || fe.Metadata.Contains("Skeleton", StringComparison.OrdinalIgnoreCase)
                        || fe.Metadata.Contains("Minion", StringComparison.OrdinalIgnoreCase))
                    {
                        friendlyMinionPositions ??= new List<Vector2>(8);
                        friendlyMinionPositions.Add(fe.Grid);
                    }
                    else if (fe.Metadata.Contains("Anomalies/Firewall", StringComparison.OrdinalIgnoreCase)
                        || fe.Metadata.Contains("Projectiles/FireGrenade", StringComparison.OrdinalIgnoreCase)
                        || fe.Metadata.Contains("Projectiles/Siphon", StringComparison.OrdinalIgnoreCase))
                    {
                        friendlySpellOriginPositions ??= new List<Vector2>(8);
                        friendlySpellOriginPositions.Add(fe.Grid);
                    }
                }
            }

            for (var i = 0; i < entities.Count; i++)
            {
                var e = entities[i];
                if (!IsDynamicGenericEffect(e))
                    continue;
                if (e.Grid.LengthSquared() < 1f)
                    continue;
                if (existingHazardIds is not null && existingHazardIds.Contains(e.Id))
                    continue;

                // Live-verified on Count Geonor Phase 2 (inc_20261227_213124): BaronBossCorruptedWolfFogDaemon
                // spawns a persistent static Metadata/Effects/Effect right on the safe clearing center (dist <= 4)
                // to render the fog boundary itself; dodging it yeets the player out into lethal cold mist!
                if (wolfFogDaemonPos is { } fogCenterPos
                    && Vector2.DistanceSquared(e.Grid, fogCenterPos) <= 16f)
                {
                    var fogEffVel = velocityTracker is not null ? velocityTracker.GetVelocity(e.Id) : Vector2.Zero;
                    if (fogEffVel.LengthSquared() < 64f) // static (< 8 cells/s) fog-ring visual
                        continue;
                }

                var effectVel = velocityTracker is not null ? velocityTracker.GetVelocity(e.Id) : Vector2.Zero;
                var effectSpeed = effectVel.Length();
                var effectAgeMs = velocityTracker is not null ? velocityTracker.GetTrackedAgeMs(e.Id) : 0;

                // Live-verified in G2_5_2 & G2_4_3 boss probes: player's own Firewall, Arsonist FireGrenade, Siphon,
                // and summoned minions spawn attached static Metadata/Effects/Effect visuals with isFriendly=false.
                // Exclude slow/static visuals anchored on those friendly entities ONLY (never Player, never fast projectiles!).
                if (effectSpeed < 16f && (friendlyMinionPositions is not null || friendlySpellOriginPositions is not null))
                {
                    var onFriendly = false;
                    if (friendlyMinionPositions is not null)
                    {
                        for (var fp = 0; fp < friendlyMinionPositions.Count; fp++)
                        {
                            if (Vector2.DistanceSquared(e.Grid, friendlyMinionPositions[fp]) <= 1.96f) // 1.4 cells
                            {
                                onFriendly = true;
                                break;
                            }
                        }
                    }
                    if (!onFriendly && friendlySpellOriginPositions is not null)
                    {
                        for (var sp = 0; sp < friendlySpellOriginPositions.Count; sp++)
                        {
                            // Keep strict 1.5-cell match so player's Flame Wall never masks a Boss slam telegraph 2.8+ cells away
                            // (live-verified on G2_7 Zalmarath inc_20261229_033748 f177: Firewall@2.83 hid Effect #1253).
                            if (Vector2.DistanceSquared(e.Grid, friendlySpellOriginPositions[sp]) <= 2.25f) // 1.5 cells
                            {
                                onFriendly = true;
                                break;
                            }
                        }
                    }
                    if (onFriendly)
                        continue;
                }

                var distToPlayer = Vector2.Distance(e.Grid, playerGrid);
                var nearestBoss = activeBosses[0];
                var minBossDist = Vector2.Distance(e.Grid, nearestBoss.Grid);
                for (var bIdx = 1; bIdx < activeBosses.Count; bIdx++)
                {
                    var b = activeBosses[bIdx];
                    var bd = Vector2.Distance(e.Grid, b.Grid);
                    if (bd < minBossDist)
                    {
                        minBossDist = bd;
                        nearestBoss = b;
                    }
                }

                var nearestBossCasting = nearestBoss.Action is
                    { Phase: Poe2Live.ActorActionPhase.Startup or Poe2Live.ActorActionPhase.Active };

                // Permanent static arena props (e.g. Draven's 4 grave markers persisting 15+ seconds) are NOT
                // impending delayed explosions; real Boss delayed AoEs (Asinia 1.95s, Draven 1.88s) expire <= 4.2s.
                if (effectSpeed < 16f && effectAgeMs > 4500)
                    continue;

                var toPlayerFromEff = playerGrid - e.Grid;
                var incomingFastProjectile = effectSpeed >= 16f
                    && distToPlayer <= 28f
                    && toPlayerFromEff.LengthSquared() > 1f
                    && Vector2.Dot(effectVel / effectSpeed, Vector2.Normalize(toPlayerFromEff)) >= 0.45f;

                var isRathbreakerBoss = !string.IsNullOrEmpty(nearestBoss.Metadata)
                    && nearestBoss.Metadata.Contains("Rathbreaker", StringComparison.OrdinalIgnoreCase);
                // Live-verified on Blackrib Pit dual-boss (G2_5_2 inc_20261229_022118): MastodonBoss & BoneCultist_NecromancerBoss
                // already emit explicit hazards (MastodonNecroBossBall, NecroCultistKineticBlast, MeteorMarker, StormcallArenaMarker,
                // bone_storm), while spawning 24+ simultaneous ambient Metadata/Effects/Effect particles that otherwise swallow the arena
                // in 12.5f BossEffect circles & 48f BossEffectWaves (87/120 escapes, 0 Attack, 0.16%/s DPS).
                var hasExplicitArenaHazards = !string.IsNullOrEmpty(nearestBoss.Metadata)
                    && (nearestBoss.Metadata.Contains("MastodonBoss", StringComparison.OrdinalIgnoreCase)
                        || nearestBoss.Metadata.Contains("BoneCultist_NecromancerBoss", StringComparison.OrdinalIgnoreCase));
                var suppressGenericEffectInflation = isRathbreakerBoss || hasExplicitArenaHazards;
                var bossCausalLink = anyBossCasting || nearestBossCasting || minBossDist <= 22f;
                // Live-verified on Asinia (G1_9) & Rathbreaker V3/V5/V9: 60ms over-promoted transient spawn flashes
                // into arena-wide BossEffect escapes. On Rathbreaker, 36 simultaneous scale=1 blood/spear decals
                // tiled the floor with 12.5-cell circles (V9: 79 HazardEscape vs 2 Attack, 0.04%/s DPS).
                // Live-verified on G2_5_2 V8 (inc_20261229_050307 HIT48 -95HP at d=4.3, HIT78 -127HP at d=0.3->8.8;
                // inc_20261229_050624 f15 -92HP at d=1.1): Iktab spawns stationary feet-targeted Effect detonations
                // directly under the player (d<=5.0 at spawn, blasting out to ~9.5 cells 240-360ms later).
                // Allow ONLY strict feet-targeted Effects (d<=5.0f at spawn) on hasExplicitArenaHazards while keeping
                // all ambient distant particles suppressed (no persistentDelayedAoE / freshBossRayWave inflation!).
                var targetedAtPlayerFeet = velocityTracker is not null
                    && (bossCausalLink || effectAgeMs >= 140)
                    && velocityTracker.MarkOrCheckBossTargetedFeetEffect(
                        e.Id, distToPlayer, (isRathbreakerBoss || hasExplicitArenaHazards) ? 5.0f : 6.5f);
                var persistentDelayedAoE = !suppressGenericEffectInflation
                    && velocityTracker is not null
                    && effectAgeMs >= 350
                    && effectAgeMs <= 4500
                    && distToPlayer <= 14.5f;
                var bossToEffect = e.Grid - nearestBoss.Grid;
                var bossToPlayer = playerGrid - nearestBoss.Grid;
                var bteLen = bossToEffect.Length();
                var btpLen = bossToPlayer.Length();
                var rayAlign = bteLen > 1f && btpLen > 1f
                    ? Vector2.Dot(bossToEffect / bteLen, bossToPlayer / btpLen)
                    : -1f;
                var isForsakenSonBoss = !string.IsNullOrEmpty(nearestBoss.Metadata)
                    && nearestBoss.Metadata.Contains("ForsakenSon", StringComparison.OrdinalIgnoreCase);
                // Live-verified across Azarian deaths (inc_100711 -232/-209HP, inc_100855 -346HP, inc_101656 -242HP,
                // inc_101836 -279HP):
                // - Ambient dual-blade charge visuals sit at db<=13.2; erupted Flame Shot / Twin Wave nodes spawn at
                //   db=13.5..28.0 (inc_101656 fatal -242HP had BOTH waves at db=14.3 and 14.4!).
                // - Single waves need Radius=11.0f (8.5f missed inc_100711 at perp=8.7); 2+ simultaneous fresh waves
                //   are additionally unified into a full ForsakenSonFlameFan Cone below to seal the center blind hole.
                if (isForsakenSonBoss
                    && effectSpeed < 16f
                    && bteLen >= 4.0f
                    && ((bteLen <= 28.0f && effectAgeMs <= 950)
                        || (bteLen <= 65.0f && rayAlign >= 0.82f && effectAgeMs <= 650))
                    && btpLen <= 120.0f)
                {
                    if (bteLen < 13.5f)
                    {
                        // Live-verified across 6 fatal Flame Fans (including V44 inc_20261229_132057 -499EHP):
                        // Azarian's 3-spin overhead flail charge spawns 2-3 stationary Effect nodes at db=8.5..13.5
                        // at the SAME angle (~30-68 deg offset from body facing, rayAlign=0.37..0.90) every ~540ms
                        // for 1,345ms BEFORE the 115-deg 3-wave Flame Fan erupts! Collect front-hemisphere charge
                        // nodes here and promote ONLY when >=2 SAME-ANGLE nodes (pairwise dot>=0.85) coexist below
                        // (rejecting 103-deg opposite-side dual-flail melee swings against skeletons).
                        if (bteLen >= 10.0f && bteLen <= 13.2f && effectSpeed < 12f && rayAlign >= 0.08f && effectAgeMs <= 800)
                        {
                            result.Add(new GroundHazard(
                                EntityId: e.Id,
                                Metadata: e.Metadata ?? "",
                                ShortName: "AzarianChargeNode",
                                Grid: nearestBoss.Grid,
                                Radius: 8.5f,
                                ThreatWeight: 4.4f,
                                DistanceFromPlayer: DistanceToRaySegment(bossToPlayer, bossToEffect / bteLen, 70.0f),
                                Shape: HazardShapeKind.Line,
                                Direction: bossToEffect / bteLen,
                                Length: 70.0f,
                                HalfAngleRad: 0f,
                                TimeToImpactMs: 520f,
                                Velocity: default,
                                IsFromActorAction: true));
                        }
                        continue;
                    }
                    var slamDir = bossToEffect / bteLen;
                    var distToRay = DistanceToRaySegment(bossToPlayer, slamDir, 105.0f);
                    result.Add(new GroundHazard(
                        EntityId: e.Id,
                        Metadata: e.Metadata ?? "",
                        ShortName: "BossEffectWave",
                        Grid: nearestBoss.Grid,
                        Radius: 11.0f,
                        ThreatWeight: 5.2f,
                        DistanceFromPlayer: distToRay,
                        Shape: HazardShapeKind.Line,
                        Direction: slamDir,
                        Length: 105.0f,
                        HalfAngleRad: 0f,
                        TimeToImpactMs: 60f,
                        Velocity: default,
                        IsFromActorAction: true));
                    continue;
                }
                var isTitanBoss = !string.IsNullOrEmpty(nearestBoss.Metadata)
                    && nearestBoss.Metadata.Contains("TitanBoss", StringComparison.OrdinalIgnoreCase);
                var isLongRangeUntrackedBoss = isForsakenSonBoss || isTitanBoss;
                var closeFreshBossEffect = isLongRangeUntrackedBoss
                    && distToPlayer <= (isTitanBoss ? 11.0f : 6.5f)
                    && effectAgeMs <= (isTitanBoss ? 2800 : 650)
                    && minBossDist <= 75f;
                var directImpactZone = (!hasExplicitArenaHazards && distToPlayer <= (isRathbreakerBoss ? 5.0f : 6.5f) && bossCausalLink)
                    || closeFreshBossEffect
                    || targetedAtPlayerFeet
                    || persistentDelayedAoE;
                var nearBossOrigin = !hasExplicitArenaHazards
                    && minBossDist <= 20f
                    && distToPlayer <= (isRathbreakerBoss ? 8.5f : 14f)
                    && effectAgeMs <= (isRathbreakerBoss ? 900 : 2200);
                var concurrentWithBossCast = !suppressGenericEffectInflation
                    && (anyBossCasting || nearestBossCasting)
                    && (minBossDist <= 28f || distToPlayer <= 24f);
                // Live-verified on Lachlann V4/V13/V14 (F121->F123 -142HP at bteLen=37.8, btpLen=50.0, d=12.7):
                // Long-range Boss ground fissures spawn advancing Effect nodes along the Boss->Player ray out to
                // 46+ cells from Boss and detonate ~150ms later (-85..-142 HP). When Boss is casting, cover full
                // ranged kite band (btpLen<=62f); when idle, keep strict mid-ray IFF (bteLen<=22f, distToPlayer>6.5f)
                // so static feet-targeted circles (r=12.5f) and distant idle effects are never misclassified!
                var bossCastingNow = anyBossCasting || nearestBossCasting;
                var freshBossRayWave = !suppressGenericEffectInflation
                    && effectSpeed < 16f
                    && effectAgeMs <= (bossCastingNow ? 1600 : 1200)
                    && !targetedAtPlayerFeet
                    && bteLen >= 2.5f
                    && bteLen <= (bossCastingNow ? 46f : 22f)
                    && btpLen > bteLen
                    && btpLen <= (bossCastingNow ? 62f : 46f)
                    && (bossCastingNow || distToPlayer > 6.5f)
                    && rayAlign >= 0.72f;
                var incomingRayNodeClose = !suppressGenericEffectInflation
                    && bossCastingNow
                    && effectSpeed < 16f
                    && effectAgeMs <= 1600
                    && !targetedAtPlayerFeet
                    && distToPlayer <= 14.5f
                    && bteLen >= 2.5f
                    && btpLen > bteLen
                    && btpLen <= 64f
                    && rayAlign >= 0.70f;
                if (!directImpactZone && !nearBossOrigin && !concurrentWithBossCast && !incomingFastProjectile && !freshBossRayWave && !incomingRayNodeClose)
                    continue;

                var scale = Math.Clamp(e.Scale > 0.01f ? e.Scale : 1f, 0.8f, 2.5f);

                float defaultTtcMs = 160f;
                if (nearestBoss.Action is { } bossAct)
                {
                    defaultTtcMs = bossAct.Phase == Poe2Live.ActorActionPhase.Active
                        ? 0f
                        : MathF.Max(0f, MathF.Min(bossAct.RemainingStartupMs, 360f) - effLatencyMs);
                }

                if (effectSpeed >= 16f)
                {
                    var velDir = effectVel / effectSpeed;
                    var shift = effectVel * (effLatencyMs / 1000f);
                    var shiftLen = shift.Length();
                    if (shiftLen > 12f)
                        shiftLen = 12f;
                    var origin = e.Grid;
                    var radius = MathF.Max(4.6f, 4.6f * scale);
                    var length = Math.Clamp(effectSpeed * 0.65f, 14f, 34f) + shiftLen;
                    var along = Vector2.Dot(velDir, playerGrid - e.Grid);
                    var lineTtc = along > 0f
                        ? MathF.Max(0f, ((along - radius) / effectSpeed) * 1000f - effLatencyMs)
                        : defaultTtcMs;

                    result.Add(new GroundHazard(
                        EntityId: e.Id,
                        Metadata: e.Metadata ?? "",
                        ShortName: "BossEffectLine",
                        Grid: origin,
                        Radius: radius,
                        ThreatWeight: 3.6f,
                        DistanceFromPlayer: Vector2.Distance(playerGrid, origin),
                        Shape: HazardShapeKind.Line,
                        Direction: velDir,
                        Length: length,
                        HalfAngleRad: 0f,
                        TimeToImpactMs: lineTtc,
                        Velocity: effectVel,
                        IsFromActorAction: false));
                    continue;
                }

                var circleRadius = suppressGenericEffectInflation
                    ? Math.Clamp(5.2f * scale, 4.5f, 6.5f)
                    : Math.Clamp(8.0f * scale, 7.2f, 11.0f);
                // Live-verified on Lachlann (inc_20261227_014404 F81-F85): fresh (<=4.5s) static Boss cold eruptions
                // detonate out to ~13 cells (-62 HP at d=13.0 after stopping dodge at d=10.8 > r=9.0).
                if (!suppressGenericEffectInflation && (targetedAtPlayerFeet || persistentDelayedAoE))
                    circleRadius = MathF.Max(circleRadius, 12.5f);
                else if (hasExplicitArenaHazards && targetedAtPlayerFeet)
                    circleRadius = MathF.Max(circleRadius, 10.5f);
                var threatWeight = hasExplicitArenaHazards && targetedAtPlayerFeet
                    ? 4.2f
                    : suppressGenericEffectInflation
                        ? 3.2f
                        : ((targetedAtPlayerFeet || persistentDelayedAoE)
                            ? 4.4f
                            : ((anyBossCasting || nearestBossCasting) ? 3.8f : 3.4f));

                if (freshBossRayWave || incomingRayNodeClose)
                {
                    var rayDir = bteLen > 0.5f ? bossToEffect / bteLen : (btpLen > 0.5f ? bossToPlayer / btpLen : Vector2.UnitX);
                    var waveTtc = distToPlayer <= 18f ? 150f : ((anyBossCasting || nearestBossCasting) ? MathF.Min(defaultTtcMs, 220f) : 220f);
                    var waveLen = MathF.Max(48f, btpLen + 14f);
                    result.Add(new GroundHazard(
                        EntityId: e.Id,
                        Metadata: e.Metadata ?? "",
                        ShortName: "BossEffectWave",
                        Grid: nearestBoss.Grid,
                        Radius: 7.0f,
                        ThreatWeight: MathF.Max(threatWeight, 4.1f),
                        DistanceFromPlayer: btpLen,
                        Shape: HazardShapeKind.Line,
                        Direction: rayDir,
                        Length: waveLen,
                        HalfAngleRad: 0f,
                        TimeToImpactMs: waveTtc,
                        Velocity: default,
                        IsFromActorAction: false));

                    // Preserve BossEffectCone when Boss is actively casting within 24f; otherwise once player is
                    // beyond the local impact circle, the full-range Line wave drives clean 90deg lateral escape.
                    if (!(anyBossCasting || nearestBossCasting) && distToPlayer > circleRadius)
                        continue;
                }

                // If spawned along the vector between a casting Boss and the player beyond direct impact radius,
                // project a forward Cone sweep from the Boss through the effect; otherwise treat as an impact Circle.
                if ((anyBossCasting || nearestBossCasting)
                    && minBossDist >= 3.5f
                    && minBossDist <= 22f
                    && distToPlayer > circleRadius
                    && distToPlayer <= 24f)
                {
                    if (bteLen > 1f && btpLen > 1f)
                    {
                        var coneDir = bossToEffect / bteLen;
                        if (rayAlign >= 0.65f)
                        {
                            var coneLen = MathF.Max(22f, btpLen + 4f);
                            result.Add(new GroundHazard(
                                EntityId: e.Id,
                                Metadata: e.Metadata ?? "",
                                ShortName: "BossEffectCone",
                                Grid: nearestBoss.Grid,
                                Radius: coneLen,
                                ThreatWeight: threatWeight,
                                DistanceFromPlayer: Vector2.Distance(playerGrid, nearestBoss.Grid),
                                Shape: HazardShapeKind.Cone,
                                Direction: coneDir,
                                Length: coneLen,
                                HalfAngleRad: 36f * MathF.PI / 180f,
                                TimeToImpactMs: defaultTtcMs,
                                Velocity: default,
                                IsFromActorAction: false));
                            continue;
                        }
                    }
                }

                result.Add(new GroundHazard(
                    EntityId: e.Id,
                    Metadata: e.Metadata ?? "",
                    ShortName: "BossEffect",
                    Grid: e.Grid,
                    Radius: circleRadius,
                    ThreatWeight: threatWeight,
                    DistanceFromPlayer: distToPlayer,
                    Shape: HazardShapeKind.Circle,
                    Direction: default,
                    Length: 0f,
                    HalfAngleRad: 0f,
                    TimeToImpactMs: defaultTtcMs,
                    Velocity: default,
                    IsFromActorAction: false));
            }

            // Live-verified on Azarian (G2_4_3 inc_20261229_030902 & inc_20261229_031800): the 100x100 arena has
            // 4 corner braziers (ForsakenSonCenser) with ~22-cell alleys behind them to the stone walls. Placing a
            // Live-verified on G2_4_3 Azarian (inc_20261229_054515 / 055704): the 4 ForsakenSonCenser braziers
            // define an exact 101x100 wide-open safe central square. Keep all 4 sealed outer walls active so the
            // player stays strictly in the central midfield and never breaks corner braziers.
            // Ambient db=7..15.5 blade Effects exist on 77.5% of frames (proven in V22 inc_092018) and are NOT a
            // reliable slam trigger; real slams are handled by isPosWindup + BossEffectWave + continuous one-way orbit.
            if (activeBosses.Any(b => b.Metadata.Contains("ForsakenSon", StringComparison.OrdinalIgnoreCase)))
            {
                var azarian = activeBosses.First(b => b.Metadata.Contains("ForsakenSon", StringComparison.OrdinalIgnoreCase));

                // Promote >=2 simultaneous SAME-ANGLE AzarianChargeNode pre-warnings (pairwise dot>=0.85,
                // eliminating 103-deg opposite-side dual-flail melee attacks) while Azarian is stationary into
                // an early ~800ms-advance full 115-deg (+/-58.5 deg) ForsakenSonFlameFan cone aimed toward the
                // player's current sector (the real 3-wave fan centers on the player, NOT on the offset flail arm!).
                List<Vector2>? chargeDirs = null;
                List<int>? chargeIndices = null;
                uint chargeAnchorId = azarian.Id;
                for (var rIdx = 0; rIdx < result.Count; rIdx++)
                {
                    var rh = result[rIdx];
                    if (rh.ShortName == "AzarianChargeNode" && rh.Direction.LengthSquared() > 0.5f)
                    {
                        chargeDirs ??= new List<Vector2>(4);
                        chargeIndices ??= new List<int>(4);
                        chargeDirs.Add(Vector2.Normalize(rh.Direction));
                        chargeIndices.Add(rIdx);
                        chargeAnchorId = rh.EntityId;
                    }
                }
                if (chargeIndices is not null)
                {
                    for (var mIdx = chargeIndices.Count - 1; mIdx >= 0; mIdx--)
                        result.RemoveAt(chargeIndices[mIdx]);
                    var azarianSpeedNow = velocityTracker?.GetVelocity(azarian.Id).Length() ?? 0f;
                    bool hasSameAngleChargePair = false;
                    // Live-verified on V45 Att 1 (inc_20261229_133034 -341HP): #405(-114 deg) + #406(-56 deg)
                    // were 58 deg apart (dot=0.53), whereas opposite-side dual-flail melee swings are ~103 deg
                    // apart (dot=-0.22). Threshold 0.42 (<=65 deg) catches all 3-wave Flame Fan charges 630-810ms early!
                    if (chargeDirs is { Count: >= 2 } && azarianSpeedNow < 10f)
                    {
                        for (var i = 0; i < chargeDirs.Count && !hasSameAngleChargePair; i++)
                        {
                            for (var j = i + 1; j < chargeDirs.Count; j++)
                            {
                                if (Vector2.Dot(chargeDirs[i], chargeDirs[j]) >= 0.50f)
                                {
                                    hasSameAngleChargePair = true;
                                    break;
                                }
                            }
                        }
                    }
                    if (hasSameAngleChargePair)
                    {
                        var toPlayerVec = playerGrid - azarian.Grid;
                        var toPlayerLen = toPlayerVec.Length();
                        var fanAxis = toPlayerLen > 1f
                            ? toPlayerVec / toPlayerLen
                            : Vector2.Normalize(chargeDirs![0]);
                        result.Add(new GroundHazard(
                            EntityId: chargeAnchorId,
                            Metadata: azarian.Metadata ?? "",
                            ShortName: "ForsakenSonFlameFan",
                            Grid: azarian.Grid,
                            Radius: 12.0f,
                            ThreatWeight: 5.2f,
                            DistanceFromPlayer: toPlayerLen,
                            Shape: HazardShapeKind.Cone,
                            Direction: fanAxis,
                            Length: 105.0f,
                            HalfAngleRad: 1.02f,
                            TimeToImpactMs: 520f,
                            Velocity: default,
                            IsFromActorAction: true));
                    }
                }

                // Unify 2+ simultaneous BossEffectWave lines from Azarian into a single full-sector ForsakenSonFlameFan Cone
                // and REMOVE the merged child BossEffectWave lines so lateral escape never gets blocked/flipped by
                // sibling rays (with EntityId != exitingHazardId) inside EvaluateContextSteering!
                List<Vector2>? fanDirs = null;
                List<int>? mergedWaveIndices = null;
                uint fanAnchorId = azarian.Id;
                for (var rIdx = 0; rIdx < result.Count; rIdx++)
                {
                    var rh = result[rIdx];
                    if (rh.ShortName == "BossEffectWave"
                        && rh.Shape == HazardShapeKind.Line
                        && rh.Direction.LengthSquared() > 0.5f
                        && Vector2.DistanceSquared(rh.Grid, azarian.Grid) <= 4.0f)
                    {
                        fanDirs ??= new List<Vector2>(4);
                        mergedWaveIndices ??= new List<int>(4);
                        fanDirs.Add(Vector2.Normalize(rh.Direction));
                        mergedWaveIndices.Add(rIdx);
                        fanAnchorId = rh.EntityId;
                    }
                }
                if (fanDirs is { Count: >= 2 } && mergedWaveIndices is not null)
                {
                    var sumDir = Vector2.Zero;
                    for (var fIdx = 0; fIdx < fanDirs.Count; fIdx++)
                        sumDir += fanDirs[fIdx];
                    if (sumDir.LengthSquared() > 0.04f)
                    {
                        var bisector = Vector2.Normalize(sumDir);
                        float maxHalfAngle = 0f;
                        for (var fIdx = 0; fIdx < fanDirs.Count; fIdx++)
                        {
                            var dot = Math.Clamp(Vector2.Dot(fanDirs[fIdx], bisector), -1f, 1f);
                            var ang = MathF.Acos(dot);
                            if (ang > maxHalfAngle) maxHalfAngle = ang;
                        }
                        if (maxHalfAngle <= 1.25f)
                        {
                            // Remove merged child BossEffectWave entries in reverse index order
                            for (var mIdx = mergedWaveIndices.Count - 1; mIdx >= 0; mIdx--)
                                result.RemoveAt(mergedWaveIndices[mIdx]);

                            var coneHalf = Math.Clamp(maxHalfAngle + 0.16f, 0.30f, 1.15f);
                            var toPlayer = playerGrid - azarian.Grid;
                            result.Add(new GroundHazard(
                                EntityId: fanAnchorId,
                                Metadata: azarian.Metadata ?? "",
                                ShortName: "ForsakenSonFlameFan",
                                Grid: azarian.Grid,
                                Radius: 12.0f,
                                ThreatWeight: 5.5f,
                                DistanceFromPlayer: toPlayer.Length(),
                                Shape: HazardShapeKind.Cone,
                                Direction: bisector,
                                Length: 105.0f,
                                HalfAngleRad: coneHalf,
                                TimeToImpactMs: 60f,
                                Velocity: default,
                                IsFromActorAction: true));
                        }
                    }
                }

                // Live-verified on V51 Att 1 (tick 195->196 -403HP): when an erupted lethal wave (FlameFan /
                // BossEffectWave / SlamLine with ttc <= 200ms) is active, suppress ForsakenSonMeleeSpin so it
                // never overrides the wave's i-frame roll or U-turns the player back into the wave!
                bool hasEruptedAzarianWave = false;
                for (var rIdx = 0; rIdx < result.Count; rIdx++)
                {
                    var rh = result[rIdx];
                    if (rh.TimeToImpactMs > 0f && rh.TimeToImpactMs <= 200f
                        && (rh.ShortName == "ForsakenSonFlameFan"
                            || rh.ShortName == "BossEffectWave"
                            || rh.ShortName == "ForsakenSonSlamLine"))
                    {
                        hasEruptedAzarianWave = true;
                        break;
                    }
                }
                if (hasEruptedAzarianWave)
                {
                    for (var rIdx = result.Count - 1; rIdx >= 0; rIdx--)
                    {
                        if (result[rIdx].ShortName == "ForsakenSonMeleeSpin")
                            result.RemoveAt(rIdx);
                    }
                }

                float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
                float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
                int censerCount = 0;
                List<Vector2>? litBraziers = null;
                for (var i = 0; i < entities.Count; i++)
                {
                    var fe = entities[i];
                    if (fe.Metadata is null) continue;
                    if (fe.Metadata.Contains("ForsakenSonCenser", StringComparison.OrdinalIgnoreCase))
                    {
                        if (fe.Grid.X < minX) minX = fe.Grid.X;
                        if (fe.Grid.X > maxX) maxX = fe.Grid.X;
                        if (fe.Grid.Y < minY) minY = fe.Grid.Y;
                        if (fe.Grid.Y > maxY) maxY = fe.Grid.Y;
                        censerCount++;
                    }
                    else if (fe.Metadata.Contains("ForsakenSonFillGroundFire", StringComparison.OrdinalIgnoreCase))
                    {
                        litBraziers ??= new List<Vector2>(4);
                        litBraziers.Add(fe.Grid);
                    }
                }
                var hasValidCenserBox = censerCount >= 4 && (maxX - minX) >= 55f && (maxY - minY) >= 55f;
                if (hasValidCenserBox)
                {
                    velocityTracker?.UpdateAzarianCenserBounds(minX, maxX, minY, maxY);
                }
                else if (velocityTracker?.GetAzarianCenserBounds() is { } cachedBox)
                {
                    var cx = (cachedBox.MinX + cachedBox.MaxX) * 0.5f;
                    var cy = (cachedBox.MinY + cachedBox.MaxY) * 0.5f;
                    if (MathF.Abs(azarian.Grid.X - cx) <= 140f && MathF.Abs(azarian.Grid.Y - cy) <= 140f)
                    {
                        minX = cachedBox.MinX;
                        maxX = cachedBox.MaxX;
                        minY = cachedBox.MinY;
                        maxY = cachedBox.MaxY;
                        hasValidCenserBox = true;
                    }
                }
                if (hasValidCenserBox)
                {
                    var cxBox = (minX + maxX) * 0.5f;
                    var cyBox = (minY + maxY) * 0.5f;
                    bool nwCornerLit = false, neCornerLit = false, swCornerLit = false, seCornerLit = false;
                    if (litBraziers is not null)
                    {
                        for (var a = 0; a < litBraziers.Count; a++)
                        {
                            var lb = litBraziers[a];
                            if (lb.X <= cxBox && lb.Y <= cyBox) nwCornerLit = true;
                            else if (lb.X > cxBox && lb.Y <= cyBox) neCornerLit = true;
                            else if (lb.X <= cxBox && lb.Y > cyBox) swCornerLit = true;
                            else seCornerLit = true;
                        }
                    }
                    if (velocityTracker is not null)
                    {
                        var mask = velocityTracker.UpdateAndGetAzarianLitBrazierMask(nwCornerLit, neCornerLit, swCornerLit, seCornerLit);
                        nwCornerLit = (mask & 1) != 0;
                        neCornerLit = (mask & 2) != 0;
                        swCornerLit = (mask & 4) != 0;
                        seCornerLit = (mask & 8) != 0;
                    }
                    var westLit = nwCornerLit || swCornerLit;
                    var eastLit = neCornerLit || seCornerLit;
                    var northLit = nwCornerLit || neCornerLit;
                    var southLit = swCornerLit || seCornerLit;

                    // Keep ALL 4 outer borders active so the player NEVER drifts past unlit braziers into corner alleys
                    // (V18 walked to y=876 past y=854, luring Azarian to smash 2 braziers for -352HP!).
                    // Unlit walls sit +6f outside the brazier line (shift=40, r=34 -> zero false escapes inside the
                    // 100x100 open room even with +4..5 safetyMargin, yet blocks stepping past the braziers!);
                    // lit walls tighten to +3f (shift=37, r=34, weight=6.5) flush with the burning ground edge.
                    const float wallInset = 0.0f;
                    const float wallRadius = 34.0f;
                    void AddBorderWall(Vector2 start, Vector2 dir, float len, bool isLit)
                    {
                        var distToEdge = DistanceToRaySegment(playerGrid - start, dir, len);
                        result.Add(new GroundHazard(
                            EntityId: 0,
                            Metadata: "ForsakenSonBurningWallEdge",
                            ShortName: "ForsakenSonBurningWallEdge",
                            Grid: start,
                            Radius: wallRadius,
                            ThreatWeight: isLit ? 6.5f : 3.2f,
                            DistanceFromPlayer: distToEdge,
                            Shape: HazardShapeKind.Line,
                            Direction: dir,
                            Length: len,
                            HalfAngleRad: 0f,
                            TimeToImpactMs: isLit ? 950f : 1100f,
                            Velocity: default,
                            IsFromActorAction: false));
                    }

                    var innerMinX = minX + wallInset;
                    var innerMaxX = maxX - wallInset;
                    var innerMinY = minY + wallInset;
                    var innerMaxY = maxY - wallInset;
                    // Calibrated to ResolveEffectiveTriggerMargin("ForsakenSonBurningWallEdge") = 0.5f (exact geometric edge):
                    // - Unlit: shift=32, r=34 -> inner trigger = minX + 2.5 (96x95 open midfield, never steps past braziers!).
                    // - Lit:   shift=27, r=34 -> inner trigger = minX + 7.5 (86x85 fire-free center; V34 proved minX+5 took 0 fire dmg!).
                    const float cornerExt = 45.0f;
                    var spanX = (innerMaxX - innerMinX) + cornerExt * 2f;
                    var spanY = (innerMaxY - innerMinY) + cornerExt * 2f;
                    var westShift = westLit ? 27.0f : 32.0f;
                    var eastShift = eastLit ? 27.0f : 32.0f;
                    var northShift = northLit ? 27.0f : 32.0f;
                    var southShift = southLit ? 27.0f : 32.0f;
                    AddBorderWall(new Vector2(innerMinX - westShift, innerMinY - cornerExt), Vector2.UnitY, spanY, westLit);
                    AddBorderWall(new Vector2(innerMaxX + eastShift, innerMinY - cornerExt), Vector2.UnitY, spanY, eastLit);
                    AddBorderWall(new Vector2(innerMinX - cornerExt, innerMinY - northShift), Vector2.UnitX, spanX, northLit);
                    AddBorderWall(new Vector2(innerMinX - cornerExt, innerMaxY + southShift), Vector2.UnitX, spanX, southLit);
                }
            }
        }

        return result;
    }

    public static bool IsDynamicGenericEffect(Poe2Live.EntityDot e)
        => e.Id >= Poe2.EntityList.DynamicEffectIdThreshold
        && e.Reaction == 0
        && e.Category == Poe2Live.EntityCategory.Other
        && (Poe2Live.IsDynamicGenericEffectMetadata(e.Metadata)
            || string.Equals(e.Metadata, "Metadata/Effects/BeamEffect", StringComparison.OrdinalIgnoreCase)
            || string.Equals(e.Metadata, "Metadata/Effects/SleepableEffect", StringComparison.OrdinalIgnoreCase));

    private static float DistanceToRaySegment(Vector2 rel, Vector2 unitRayDir, float segLen)
    {
        var proj = Math.Clamp(Vector2.Dot(rel, unitRayDir), 0f, segLen);
        return Vector2.Distance(rel, unitRayDir * proj);
    }

    private static HazardShapeKind ResolveActionShape(string? shapeHint, string? skillName)
    {
        if (!string.IsNullOrWhiteSpace(shapeHint))
        {
            if (shapeHint.Equals("Cone", StringComparison.OrdinalIgnoreCase))
                return HazardShapeKind.Cone;
            if (shapeHint.Equals("Line", StringComparison.OrdinalIgnoreCase))
                return HazardShapeKind.Line;
            if (shapeHint.Equals("Circle", StringComparison.OrdinalIgnoreCase))
                return HazardShapeKind.Circle;
        }

        if (!string.IsNullOrEmpty(skillName))
        {
            if (ContainsAnyIgnoreCase(skillName, ActionConeKeywords))
                return HazardShapeKind.Cone;
            if (ContainsAnyIgnoreCase(skillName, ActionLineKeywords))
                return HazardShapeKind.Line;
        }

        return HazardShapeKind.Circle;
    }

    public static bool TryClassifyGroundHazard(Poe2Live.EntityDot e, out float radius, out float threatWeight)
    {
        radius = 0f;
        threatWeight = 0f;

        if (e.IsFriendly) return false;
        if (e.Category is Poe2Live.EntityCategory.Npc
            or Poe2Live.EntityCategory.Chest
            or Poe2Live.EntityCategory.Transition
            or Poe2Live.EntityCategory.Player)
            return false;

        var meta = e.Metadata;
        if (string.IsNullOrEmpty(meta)) return false;

        if (e.Category == Poe2Live.EntityCategory.Monster && (!e.IsAlive || IsDestructibleWallMonster(e)))
            return false;

        if (ContainsAnyIgnoreCase(meta, BenignHazardExclusions) || ContainsBenignLight(meta))
            return false;

        // Generic dynamic Metadata/Effects/Effect and Metadata/Effects/BeamEffect entities (e.g. graveyard
        // sunbeams / ambient tethers in G1_6/G1_7/G1_9) are evaluated with Boss-fight context inside
        // SynthesizeActionAndVelocityHazards so ambient decorations never repel navigation into loops!
        if (Poe2Live.IsDynamicGenericEffectMetadata(meta)
            || meta.Equals("Metadata/Effects/BeamEffect", StringComparison.OrdinalIgnoreCase)
            || meta.Equals("Metadata/Effects/SleepableEffect", StringComparison.OrdinalIgnoreCase))
            return false;

        var isOther = e.Category == Poe2Live.EntityCategory.Other;
        var isUntargetableObject = e.Category == Poe2Live.EntityCategory.Object && !e.IsTargetable;
        var isUntargetableMonster = e.Category == Poe2Live.EntityCategory.Monster && !e.IsTargetable;
        var isVolatileMonster = e.Category == Poe2Live.EntityCategory.Monster
            && meta.Contains("Volatile", StringComparison.OrdinalIgnoreCase);

        float baseRadius;
        if (IsAct2ArenaObjectHazardMetadata(meta))
        {
            // Live-verified across G2_4_3, G2_5_2, G2_7 boss probes: these arena objects spawn as Monster
            // with hpMax<=1 and hasTargetableComponent=false, yet deal lethal damage. Use tight measured radii.
            if (meta.Contains("ForsakenSonFlameWall", StringComparison.OrdinalIgnoreCase))
            {
                // Live-verified on Azarian V4 Att 2 (inc_20261229_055123 f#205->f#206): 5 flame wall pillars
                // spaced 8 cells apart one-shotted 404 HP + 21% ES at dp=3.0 when baseRadius was only 4.2f!
                baseRadius = 8.0f;
                threatWeight = 4.2f;
            }
            else if (meta.Contains("TitanBossFissureLine", StringComparison.OrdinalIgnoreCase))
            {
                // Live-verified on G2_7 Zalmarath (inc_20261229_033748 f184): -137 HP kill at d=9.5!
                baseRadius = 11.5f;
                threatWeight = 4.2f;
            }
            else if (meta.Contains("RotatingLaserShow", StringComparison.OrdinalIgnoreCase))
            {
                baseRadius = 10.5f;
                threatWeight = 4.2f;
            }
            else if (meta.Contains("TitanBossFlameWalk", StringComparison.OrdinalIgnoreCase))
            {
                baseRadius = 11.0f;
                threatWeight = 4.0f;
            }
            else if (meta.Contains("VolatileSpawner", StringComparison.OrdinalIgnoreCase))
            {
                baseRadius = 8.5f;
                threatWeight = 4.2f;
            }
            else if (meta.Contains("MeteorMarker", StringComparison.OrdinalIgnoreCase))
            {
                // Live-verified in G2_5_2 V5/V6/V14: 13.5f clears the lethal core without suffocating the 70-cell room.
                baseRadius = 13.5f;
                threatWeight = 4.5f;
            }
            else if (meta.Contains("StormcallArenaMarker", StringComparison.OrdinalIgnoreCase))
            {
                // Live-verified on G2_5_2 Att 3 (inc_20261229_074842): 17.5f (+margin=20.5f) filled 95% of the arena
                // causing 30/120 Stormcall escapes & 0.41 RagingSpirits! 11.5f clears the lightning strike cleanly.
                baseRadius = 11.5f;
                threatWeight = 4.2f;
            }
            else
            {
                baseRadius = 9.5f;
                threatWeight = 4.2f;
            }
        }
        else if (IsBaronObjectHazardMetadata(meta))
        {
            // Live-verified on Count Geonor (G1_15 probes 194310, 203259, 203411, 211050):
            // BaronHumanFormSword / Icicle / BloodOrb / GroundIce / MDBaronWolfBloodBurst have hasActor=false
            // so Poe2Live categorizes them as Other rather than Monster. Classify them regardless of Category!
            if (meta.Contains("BaronHumanFormSword", StringComparison.OrdinalIgnoreCase)
                || meta.Contains("MDBaronWolfBloodBurst", StringComparison.OrdinalIgnoreCase))
            {
                baseRadius = 11.5f;
                threatWeight = 4.2f;
            }
            else if (meta.Contains("BaronCorruptWolfFormIcicle", StringComparison.OrdinalIgnoreCase)
                || meta.Contains("BaronHumanFormIceWall", StringComparison.OrdinalIgnoreCase))
            {
                baseRadius = 6.5f;
                threatWeight = 3.8f;
            }
            else if (meta.Contains("BaronWolfBloodOrb", StringComparison.OrdinalIgnoreCase))
            {
                baseRadius = 9.0f;
                threatWeight = 4.0f;
            }
            else
            {
                baseRadius = 10.0f;
                threatWeight = 3.8f;
            }
        }
        else if (IsBossHazardMonster(e, out var isChasingHazard, out var isSurgeHazard))
        {
            if (isSurgeHazard)
            {
                // Live-verified on Lachlann (G1_7 probe 011117) and Count Geonor (G1_15 probes 194310, 203259, 203411):
                // BitterGuyWifeSurge / BaronHumanFormSword / MDBaronWolfBloodBurst / BaronWolfBloodOrb / Icicles.
                if (meta.Contains("BaronHumanFormSword", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("MDBaronWolfBloodBurst", StringComparison.OrdinalIgnoreCase))
                {
                    baseRadius = 11.5f;
                    threatWeight = 4.2f;
                }
                else if (meta.Contains("BaronCorruptWolfFormIcicle", StringComparison.OrdinalIgnoreCase))
                {
                    baseRadius = 6.5f;
                    threatWeight = 3.6f;
                }
                else if (meta.Contains("BaronWolfBloodOrb", StringComparison.OrdinalIgnoreCase))
                {
                    baseRadius = 9.0f;
                    threatWeight = 4.0f;
                }
                else
                {
                    baseRadius = 10.0f;
                    threatWeight = 4.0f;
                }
            }
            else if (IsPodOrBombHazardMetadata(meta))
            {
                // Live-verified on King in the Mists (inc_20261227_070319_692): SporePod (Monster, hp=0/0, targetable=true)
                // detonates for -43..-60 HP; keep wide 10.5f avoidance radius and never target as regular mob.
                baseRadius = 10.5f;
                threatWeight = 4.0f;
            }
            else
            {
                // Live-verified on Lachlann (G1_7 probes 011104 & 021130): BitterGuyWifeChasingDaemon / BitterGuyWifeGhost
                // chase the player rapidly and deal -165 HP bursts; velocity projection extends 9.5f corridor in SynthesizeActionAndVelocityHazards.
                baseRadius = isChasingHazard
                    ? (meta.Contains("ObsidianStorm", StringComparison.OrdinalIgnoreCase) ? 13.5f : 9.5f)
                    : 8.0f;
                threatWeight = isChasingHazard ? 4.0f : 3.8f;
            }
        }
        else if (e.Category == Poe2Live.EntityCategory.Monster
            && meta.Contains("DeathEffigy", StringComparison.OrdinalIgnoreCase))
        {
            // King in the Mists VoodooKingDeathEffigy (hp=3/3): targetable from range so minions/Witch can kill it,
            // while maintaining a 9.5f proximity keepout hazard so player never stands in its curse/detonation zone.
            baseRadius = 9.5f;
            threatWeight = 3.4f;
        }
        else if (isOther && meta.Contains("VisibleServerGroundEffect", StringComparison.OrdinalIgnoreCase))
        {
            // Fresh static chilled/degen ground pool baseline (decays to 3.4f / 0.9f after 2.5s in SynthesizeActionAndVelocityHazards)
            baseRadius = 5.6f;
            threatWeight = 2.2f;
        }
        else if (isOther && meta.Contains("IceSpike", StringComparison.OrdinalIgnoreCase))
        {
            baseRadius = 7.2f;
            threatWeight = 3.2f;
        }
        else if (isOther && meta.Contains("FireWake", StringComparison.OrdinalIgnoreCase))
        {
            // Compact real FireWake hitbox (4.2f; live blackbox hits occur at 2.3..5.6 cells, zero at >= 8)
            // so paired with 2.6-2.8f boss margin we get ~7.0f total radius instead of an arena-filling 10.2f wall!
            baseRadius = 4.2f;
            threatWeight = 3.2f;
        }
        else if (isOther && ContainsAnyIgnoreCase(meta, ProjectileHazardKeywords))
        {
            var isBossOrHeavyProjectile = ContainsAnyIgnoreCase(meta, BossOrHeavyProjectileKeywords);
            var isBaronGigaStab = meta.Contains("BaronGigaStab", StringComparison.OrdinalIgnoreCase);
            var isBaronIceBreath = meta.Contains("BaronBossIceBreath", StringComparison.OrdinalIgnoreCase);
            var isHyenaSpear = meta.Contains("HyenaCentaurSpearBallistic", StringComparison.OrdinalIgnoreCase);
            baseRadius = isBaronGigaStab ? 7.0f : (isBaronIceBreath ? 7.5f : (isHyenaSpear ? 2.2f : (isBossOrHeavyProjectile ? 4.5f : 3.2f)));
            threatWeight = isBaronGigaStab ? 4.2f : (isBaronIceBreath ? 4.6f : (isHyenaSpear ? 1.2f : (isBossOrHeavyProjectile ? 3.5f : 1.5f)));
        }
        else if (isOther && meta.Contains("ForsakenSonFillGroundFire", StringComparison.OrdinalIgnoreCase))
        {
            // Base brazier core stays compact (6.0f); outward-shifted ForsakenSonLitBrazierOuter +
            // ForsakenSonBurningWallEdge handle wide avoidance so escape vectors always point inward to arena center.
            baseRadius = 6.0f;
            threatWeight = 2.4f;
        }
        else if (isOther && meta.Contains("bone_storm", StringComparison.OrdinalIgnoreCase))
        {
            baseRadius = 10.5f;
            threatWeight = 3.8f;
        }
        else if (isOther && meta.EndsWith("/SleepableServerBeamEffect", StringComparison.OrdinalIgnoreCase))
        {
            // Live-verified on Count Geonor (G1_15 probes 194310 & 194849): high-burst cold/blood beam.
            baseRadius = 11.5f;
            threatWeight = 4.2f;
        }
        else if ((isOther || isUntargetableObject || isUntargetableMonster || isVolatileMonster)
            && ContainsAnyIgnoreCase(meta, HighThreatHazardKeywords))
        {
            baseRadius = 11f;
            threatWeight = 3.0f;
        }
        else if (isOther && meta.EndsWith("/ServerResumingEffect", StringComparison.OrdinalIgnoreCase))
        {
            baseRadius = 11.5f;
            threatWeight = 4.2f;
        }
        else if (isOther && meta.EndsWith("/ServerEffect", StringComparison.OrdinalIgnoreCase))
        {
            baseRadius = 6.0f;
            threatWeight = 1.6f;
        }
        else if ((isOther || (isUntargetableMonster && !IsBossLike(e)))
            && ContainsAnyIgnoreCase(meta, GroundEffectHazardKeywords))
        {
            baseRadius = 8.5f;
            threatWeight = 2.0f;
        }
        else
        {
            return false;
        }

        var scale = Math.Clamp(e.Scale > 0.01f ? e.Scale : 1f, 0.7f, 3.0f);
        radius = baseRadius * scale;
        return true;
    }

    public IReadOnlyList<GroundHazard> FindGroundHazards(float maxDist = 45f)
    {
        lock (_lock)
            return FindGroundHazardsLocked(maxDist);
    }

    public bool IsStandingInHazard(out GroundHazard worstHazard)
        => IsStandingInHazard(3.0f, out worstHazard);

    public bool IsStandingInHazard(float safetyMargin, out GroundHazard worstHazard)
    {
        lock (_lock)
            return IsStandingInHazardLocked(safetyMargin, out worstHazard);
    }

    public (Vector2 TargetGrid, GroundHazard TriggerHazard)? ComputeSafeDodgeTarget(
        float dodgeDistance = 18f,
        float safetyMargin = 4.0f)
    {
        lock (_lock)
        {
            if (!IsStandingInHazardLocked(safetyMargin, out var trigger))
                return null;

            var frame = _currentFrame!;
            var player = frame.PlayerGrid;
            var terrain = frame.Terrain;

            var hazardSearchDist = MathF.Max(45f, dodgeDistance + 35f);
            var hazards = FindGroundHazardsLocked(hazardSearchDist);

            EvictExpiredBlacklistLocked(_clock.UtcNow);
            var monsters = new List<Vector2>();
            if (frame.Entities is { Count: > 0 } entities)
            {
                var monsterMaxDistSq = (dodgeDistance + 16f) * (dodgeDistance + 16f);
                for (var i = 0; i < entities.Count; i++)
                {
                    var e = entities[i];
                    if (!IsHostileMonster(e) || _blacklist.ContainsKey(e.Id)) continue;
                    if (Vector2.DistanceSquared(e.Grid, player) <= monsterMaxDistSq)
                        monsters.Add(e.Grid);
                }
            }

            var awayFromTrigger = player - trigger.Grid;
            var awayLen = awayFromTrigger.Length();
            var awayDir = awayLen > 1e-4f ? awayFromTrigger / awayLen : Vector2.UnitX;

            const int AngleCount = 16;
            const float AngleStep = 2f * MathF.PI / AngleCount;
            // Include executable dodge-roll distance (8) alongside walk-step distances (12, 16, dodgeDistance)
            ReadOnlySpan<float> stepDistances = [8f, 12f, MathF.Min(dodgeDistance, 16f), dodgeDistance];

            var hasBest = false;
            var bestScore = float.NegativeInfinity;
            var bestTarget = Vector2.Zero;

            for (var s = 0; s < stepDistances.Length; s++)
            {
                var stepDist = stepDistances[s];
                if (stepDist <= 0f) continue;

                for (var a = 0; a < AngleCount; a++)
                {
                    var angle = a * AngleStep;
                    var dir = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                    var cand = player + dir * stepDist;

                    // Sample full straight path every ~2.0 grid cells for wall collisions AND intermediate hazard traversal
                    var samples = Math.Max(3, (int)MathF.Ceiling(stepDist / 2f));
                    var pathBlocked = false;
                    var pathHazardPenalty = 0f;
                    for (var k = 1; k <= samples; k++)
                    {
                        var t = k / (float)samples;
                        var pt = player + dir * (stepDist * t);
                        if (terrain is not null)
                        {
                            var px = (int)MathF.Round(pt.X);
                            var py = (int)MathF.Round(pt.Y);
                            if (!terrain.IsWalkable(px, py))
                            {
                                pathBlocked = true;
                                break;
                            }
                        }

                        if (k < samples)
                        {
                            for (var hIdx = 0; hIdx < hazards.Count; hIdx++)
                            {
                                var h = hazards[hIdx];
                                if (h.EntityId == trigger.EntityId) continue; // exiting trigger hazard itself is expected
                                if (ComputeHazardClearance(pt, h) <= 1.0f)
                                    pathHazardPenalty += 120f * h.ThreatWeight;
                            }
                        }
                    }

                    if (pathBlocked) continue;

                    var score = -pathHazardPenalty;
                    var minRawClearance = float.PositiveInfinity;
                    var minMarginClearance = float.PositiveInfinity;
                    for (var hIdx = 0; hIdx < hazards.Count; hIdx++)
                    {
                        var h = hazards[hIdx];
                        var rawClearance = ComputeHazardClearance(cand, h);
                        var marginClearance = rawClearance - safetyMargin;
                        if (rawClearance < minRawClearance) minRawClearance = rawClearance;
                        if (marginClearance < minMarginClearance) minMarginClearance = marginClearance;
                        if (rawClearance <= 0f)
                            score -= 2000f * h.ThreatWeight;
                        else if (marginClearance <= 0f)
                            score -= 250f * h.ThreatWeight;
                    }

                    // Strict honesty: NEVER claim a candidate cell that is still inside a hazard's lethal radius is safe!
                    if (minRawClearance <= 0f)
                        continue;

                    if (float.IsFinite(minMarginClearance))
                        score += MathF.Min(minMarginClearance, 25f) * 4f;

                    for (var mIdx = 0; mIdx < monsters.Count; mIdx++)
                    {
                        var mDist = Vector2.Distance(cand, monsters[mIdx]);
                        if (mDist < 16f)
                            score -= (16f - mDist) * 2.5f;
                    }

                    score += Vector2.Dot(dir, awayDir) * 8f;
                    // Prefer closer executable escape when equally safe so a single 8-grid roll clears the hazard cleanly
                    if (minMarginClearance > 0f)
                        score -= stepDist * 0.4f;

                    if (!hasBest || score > bestScore)
                    {
                        hasBest = true;
                        bestScore = score;
                        bestTarget = cand;
                    }
                }
            }

            if (hasBest)
                return (bestTarget, trigger);

            if (terrain is null)
                return (player + awayDir * MathF.Max(dodgeDistance, 1f), trigger);

            // No reachable cell exits the hazard radius -> explicitly report null instead of fabricating a safe target
            return null;
        }
    }

    private IReadOnlyList<GroundHazard> FindGroundHazardsLocked(float maxDist)
    {
        if (_currentFrame is not { InGame: true, Entities: { Count: > 0 } entities })
            return Array.Empty<GroundHazard>();

        var player = _currentFrame.PlayerGrid;
        var maxDistSq = maxDist < 0f ? 0f : maxDist * maxDist;
        var result = new List<GroundHazard>();

        for (var i = 0; i < entities.Count; i++)
        {
            var e = entities[i];
            if (!TryClassifyGroundHazard(e, out var radius, out var threatWeight)) continue;
            if (IsAsalaProtectiveShieldDome(entities, e)) continue;
            var distSq = Vector2.DistanceSquared(e.Grid, player);
            if (distSq > maxDistSq) continue;

            result.Add(new GroundHazard(
                e.Id,
                e.Metadata,
                ExtractShortName(e.Metadata),
                e.Grid,
                radius,
                threatWeight,
                MathF.Sqrt(distSq)));
        }

        if (result.Count == 0)
            return Array.Empty<GroundHazard>();

        result.Sort((a, b) => a.DistanceFromPlayer.CompareTo(b.DistanceFromPlayer));
        return result;
    }

    private bool IsStandingInHazardLocked(float safetyMargin, out GroundHazard worstHazard)
    {
        worstHazard = default;
        if (_currentFrame is not { InGame: true, Entities: { Count: > 0 } entities })
            return false;

        var player = _currentFrame.PlayerGrid;
        var found = false;

        for (var i = 0; i < entities.Count; i++)
        {
            var e = entities[i];
            if (!TryClassifyGroundHazard(e, out var radius, out var threatWeight)) continue;
            if (IsAsalaProtectiveShieldDome(entities, e)) continue;
            var dist = Vector2.Distance(e.Grid, player);
            if (dist > radius + safetyMargin) continue;

            if (!found
                || threatWeight > worstHazard.ThreatWeight
                || (threatWeight == worstHazard.ThreatWeight && dist < worstHazard.DistanceFromPlayer))
            {
                worstHazard = new GroundHazard(
                    e.Id,
                    e.Metadata,
                    ExtractShortName(e.Metadata),
                    e.Grid,
                    radius,
                    threatWeight,
                    dist);
                found = true;
            }
        }

        return found;
    }

    /// <summary>
    /// Live-verified on G2_12 Jamanra (inc_20261229_194525_612): Asala's protective Sandstorm shield
    /// spawns a <c>ServerResumingEffect</c> directly at <c>MarakethMatriarchDreadnought</c>'s feet.
    /// Never classify that friendly shelter dome as a hostile ground hazard (which otherwise causes
    /// <c>HazardDodgePlugin</c> to roll the player out of Asala's shield into the lethal Sandstorm).
    /// </summary>
    private static bool IsAsalaProtectiveShieldDome(IReadOnlyList<Poe2Live.EntityDot> entities, Poe2Live.EntityDot candidate)
    {
        if (string.IsNullOrEmpty(candidate.Metadata)
            || !candidate.Metadata.Contains("ServerResumingEffect", StringComparison.OrdinalIgnoreCase))
            return false;

        for (var i = 0; i < entities.Count; i++)
        {
            var other = entities[i];
            if (other.Metadata is { Length: > 0 } meta
                && meta.Contains("MarakethMatriarchDreadnought", StringComparison.OrdinalIgnoreCase)
                && Vector2.DistanceSquared(other.Grid, candidate.Grid) <= 100f)
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsAnyIgnoreCase(string value, string[] keywords)
    {
        for (var i = 0; i < keywords.Length; i++)
        {
            if (value.Contains(keywords[i], StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static bool ContainsBenignLight(string value)
    {
        var idx = 0;
        while ((idx = value.IndexOf("Light", idx, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var after = idx + 5;
            if (after + 4 > value.Length
                || !value.AsSpan(after, 4).Equals("ning".AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            idx = after;
        }
        return false;
    }

    private void EvictExpiredBlacklistLocked(DateTime now)
    {
        if (_blacklist.Count == 0) return;

        List<uint>? expired = null;
        foreach (var kv in _blacklist)
        {
            if (kv.Value.ExpiresAtUtc <= now)
                (expired ??= []).Add(kv.Key);
        }

        if (expired is null) return;
        for (var i = 0; i < expired.Count; i++)
            _blacklist.Remove(expired[i]);
    }

    public static bool IsDestructibleWallMonster(Poe2Live.EntityDot e)
    {
        if (e.Category != Poe2Live.EntityCategory.Monster || e.IsBoss || e.Rarity == Poe2Live.Rarity.Unique)
            return false;
        if (!e.IsAlive || e.HpMax <= 0)
            return false;
        var meta = e.Metadata;
        if (string.IsNullOrEmpty(meta))
            return false;
        return meta.Contains("BoneWall", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("BoneCage", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("PrisonWall", StringComparison.OrdinalIgnoreCase)
            || (meta.Contains("IceWall", StringComparison.OrdinalIgnoreCase)
                && !meta.Contains("BaronHumanFormIceWall", StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsNonCombatPropMonster(Poe2Live.EntityDot e)
    {
        if (e.IsBoss || e.Rarity == Poe2Live.Rarity.Unique)
            return false;
        var meta = e.Metadata;
        if (string.IsNullOrEmpty(meta))
            return false;
        return meta.Contains("Arena_Blocker", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("ArenaBlocker", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("Blocker_Visual", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("BlockerVisual", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("StageBlocking", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("TortureDevice", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("Anomalies/Firewall", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("BaronMinerPleb", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("GargoyleGlyph", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("ForsakenSonCenser", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("BaronBossCorruptedWolfFogDaemon", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("WallAnimated", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("InvisibleWall", StringComparison.OrdinalIgnoreCase)
            // Live-verified in G2_4_3 Buried Shrines: dozens of dormant terracotta statues line hallways with
            // targetable=true, alive=true, HpCur==HpMax (0 damage on 6 hits -> wasted 4+ min blacklisting one by one).
            // Skip untouched full-HP Ambush statues; if awakened and damaged by minions (HpCur < HpMax), engage normally.
            || (e.HpMax > 0 && e.HpCur >= e.HpMax
                && meta.Contains("TerracottaGuardian", StringComparison.OrdinalIgnoreCase)
                && meta.Contains("Ambush", StringComparison.OrdinalIgnoreCase))
            // Live-verified in G2_9_1 Path of Mourning (Shifting Vases): dormant VaseMonster_ statues take 0 damage
            // until triggered; skip untouched full-HP vases and engage normally if awakened/damaged (HpCur < HpMax).
            || (e.HpMax > 0 && e.HpCur >= e.HpMax
                && meta.Contains("VaseMonster", StringComparison.OrdinalIgnoreCase))
            // Live-verified in G2_9_2 Spires of Deshar: wall-perched VultureDemonWall starts dormant at full HP
            // taking 0 damage until swooping down; skip untouched full-HP perched gargoyles.
            || (e.HpMax > 0 && e.HpCur >= e.HpMax
                && meta.Contains("VultureDemonWall", StringComparison.OrdinalIgnoreCase))
            // Live-verified in G2_9_2 Spires of Deshar: KinarhaSpawner lines walkways as Category=Monster with
            // HpMax==0, HpCur==0, IsTargetable==true, causing combat to shoot 0-HP spawner triggers forever.
            || (e.HpMax <= 0 && meta.Contains("Spawner", StringComparison.OrdinalIgnoreCase))
            || (e.HpMax <= 0 && meta.Contains("/Objects/", StringComparison.OrdinalIgnoreCase)
                && !IsPodOrBombHazardMetadata(meta)
                && !IsBaronObjectHazardMetadata(meta))
            || (e.HpMax <= 0 && meta.Contains("Visual", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Classifies Boss-spawned spell/hazard monster actors (e.g. Lachlann's BitterGuyWifeChasingDaemon,
    /// BitterGuyWifeGhost, BitterGuyWifeSurge, BitterGuyChild1Surge_, BitterGuyChild2Surge, and general
    /// untargetable or reaction=0 *ChasingDaemon*/*WifeGhost*/*Surge* monster-hazards) that must be evaded
    /// as high-threat GroundHazards rather than targeted as regular killable monsters.
    /// </summary>
    public static bool IsBossHazardMonster(Poe2Live.EntityDot e, out bool isChasingHazard, out bool isSurgeHazard)
    {
        isChasingHazard = false;
        isSurgeHazard = false;

        if (e.Category != Poe2Live.EntityCategory.Monster || !e.IsAlive || e.IsFriendly)
            return false;
        if (IsBossLike(e) || IsDestructibleWallMonster(e) || IsNonCombatPropMonster(e))
            return false;

        var meta = e.Metadata;
        if (string.IsNullOrEmpty(meta))
            return false;

        if (IsSurgeHazardMetadata(meta)
            && (!e.IsTargetable
                || e.Reaction == 0
                || meta.Contains("BitterGuy", StringComparison.OrdinalIgnoreCase)
                || meta.Contains("WifeSurge", StringComparison.OrdinalIgnoreCase)
                || meta.Contains("Child1Surge", StringComparison.OrdinalIgnoreCase)
                || meta.Contains("Child2Surge", StringComparison.OrdinalIgnoreCase)))
        {
            // Guard against regular killable map trash that happens to have "Surge" in its name:
            // require untargetable, OR explicit Boss/BitterGuy/Wife/Child surge actor with reaction == 0.
            var explicitBossSurge = meta.Contains("BitterGuy", StringComparison.OrdinalIgnoreCase)
                || meta.Contains("WifeSurge", StringComparison.OrdinalIgnoreCase)
                || meta.Contains("Child1Surge", StringComparison.OrdinalIgnoreCase)
                || meta.Contains("Child2Surge", StringComparison.OrdinalIgnoreCase)
                || meta.Contains("Boss", StringComparison.OrdinalIgnoreCase);
            if (!e.IsTargetable || (explicitBossSurge && e.Reaction == 0))
            {
                isSurgeHazard = true;
                return true;
            }
        }

        if (IsChasingHazardMetadata(meta))
        {
            var explicitChasingActor = meta.Contains("ChasingDaemon", StringComparison.OrdinalIgnoreCase)
                || meta.Contains("WifeGhost", StringComparison.OrdinalIgnoreCase)
                || meta.Contains("ObsidianStorm", StringComparison.OrdinalIgnoreCase)
                || meta.Contains("MDTitanBossLaserTarget", StringComparison.OrdinalIgnoreCase)
                || meta.Contains("SoulOrbLarge", StringComparison.OrdinalIgnoreCase);
            if (explicitChasingActor || !e.IsTargetable || (meta.Contains("BitterGuy", StringComparison.OrdinalIgnoreCase) && e.Reaction == 0))
            {
                isChasingHazard = true;
                return true;
            }
        }

        if (IsPodOrBombHazardMetadata(meta) && (e.HpMax <= 0 || !e.IsTargetable))
            return true;

        if (IsBaronObjectHazardMetadata(meta))
        {
            isSurgeHazard = true;
            return true;
        }

        if (IsAct2ArenaObjectHazardMetadata(meta) && e.HpMax <= 1 && (!e.HasTargetableComponent || !e.IsTargetable))
        {
            return true;
        }

        return false;
    }

    public static bool IsAct2ArenaObjectHazardMetadata(string? meta)
    {
        if (string.IsNullOrEmpty(meta))
            return false;
        if (meta.Contains("TitanBossFissureLineStart", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("TitanBossFissureLineEnd", StringComparison.OrdinalIgnoreCase))
            return false;
        return meta.Contains("ForsakenSonFlameWall", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("MeteorMarker", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("StormcallArenaMarker", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("TitanBossFissureLine", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("RotatingLaserShow", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("TitanBossFlameWalk", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("VolatileSpawner", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsBaronObjectHazardMetadata(string? meta)
    {
        if (string.IsNullOrEmpty(meta))
            return false;
        return meta.Contains("BaronHumanFormSword", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("BaronHumanFormIceWall", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("BaronCorruptWolfFormGroundIce", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("BaronCorruptWolfFormIcicle", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("BaronWolfBloodOrb", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("MDBaronWolfBloodBurst", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsPodOrBombHazardMetadata(string? meta)
    {
        if (string.IsNullOrEmpty(meta))
            return false;
        return meta.Contains("SporePod", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("BugBomb", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("BloatPod", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsChilledGroundOnlyBossMetadata(string? meta)
    {
        if (string.IsNullOrEmpty(meta))
            return false;
        return meta.Contains("BitterGuy", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("Lachlann", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsLargeGroundDegenBossMetadata(string? meta)
    {
        if (string.IsNullOrEmpty(meta))
            return false;
        return meta.Contains("VoodooKing", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("MistKing", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("KingInTheMists", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("CanopyBoss", StringComparison.OrdinalIgnoreCase)
            // Live-verified on G2_9_2 Tor Gul (inc_20261229_165830): Tor Gul's burning/toxic
            // VisibleServerGroundEffect pools deal lethal DoT out to 15-20+ cells (-1,997 HP when shrunk to 5.8f).
            || meta.Contains("GiantSkeletonSnakeBoss", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("GiantSnakeSkeletonBoss", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsChasingHazardMetadata(string? meta)
    {
        if (string.IsNullOrEmpty(meta))
            return false;
        return meta.Contains("ChasingDaemon", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("WifeGhost", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("ObsidianStorm", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("MDTitanBossLaserTarget", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("SoulOrbLarge", StringComparison.OrdinalIgnoreCase)
            || (meta.Contains("BitterGuy", StringComparison.OrdinalIgnoreCase)
                && (meta.Contains("Ghost", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("Daemon", StringComparison.OrdinalIgnoreCase)));
    }

    public static bool IsSurgeHazardMetadata(string? meta)
    {
        if (string.IsNullOrEmpty(meta))
            return false;
        return meta.Contains("WifeSurge", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("Child1Surge", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("Child2Surge", StringComparison.OrdinalIgnoreCase)
            || (meta.Contains("Surge", StringComparison.OrdinalIgnoreCase)
                && (meta.Contains("BitterGuy", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("Boss", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("Monsters/", StringComparison.OrdinalIgnoreCase)));
    }

    private static bool IsHostileMonster(Poe2Live.EntityDot e)
        => e.Category == Poe2Live.EntityCategory.Monster
        && e.IsAlive
        && !e.IsFriendly
        && e.IsTargetable
        && !IsNonCombatPropMonster(e)
        && !IsBossHazardMonster(e, out _, out _);

    private static bool IsBossLike(Poe2Live.EntityDot e)
        => e.Category == Poe2Live.EntityCategory.Monster && (e.IsBoss || e.Rarity == Poe2Live.Rarity.Unique);

    private static string ExtractShortName(string? meta)
    {
        if (string.IsNullOrEmpty(meta)) return "";
        var slash = meta.LastIndexOf('/');
        var name = slash >= 0 ? meta[(slash + 1)..] : meta;
        var at = name.IndexOf('@');
        return at >= 0 ? name[..at] : name;
    }
}
