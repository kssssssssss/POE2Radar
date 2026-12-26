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
        "Tree", "Rain", "Fog", "Cloud", "Dust", "Portrait", "PermanentEffect"
    ];

    private static readonly string[] HighThreatHazardKeywords =
    [
        "Meteor", "Slam", "Detonate", "Explosion", "Volatile", "Blast", "Beam",
        "Laser", "Eruption", "Bomb", "Telegraph", "Strike", "Nova", "Shatter",
        "Cataclysm", "Fissure", "Sunder", "Shockwave",
        "Explode", "Detonation", "Afterdeath", "OnDeath", "CorpseExplosion",
        "Geyser", "Bubble", "Delayed", "Impact",
        "Cleave", "Sweep", "Swipe", "Smash", "Crush", "Charge", "Rush", "Lunge",
        "Leap", "Stomp", "Quake", "Tremor", "Cone", "Boulder", "Spike",
        "Vomit", "Bile", "Warning", "Indicator", "Danger",
        "Guillotine", "Solstice", "Avalanche", "Purge", "Thorngrip", "BloodTele", "BlazingLance"
    ];

    private static readonly string[] GroundEffectHazardKeywords =
    [
        "Ground", "Burning", "Caustic", "Desecrated", "ChilledGround", "ShockedGround",
        "Pool", "Puddle", "Vortex", "Tornado", "Storm", "Daemon", "Hazard",
        "Effects/Monsters", "Effects/Spells", "Effects/Monster", "Effects/Boss", "AoE", "Trap", "Mine", "Wave",
        "Spire", "Orb", "Crack", "Fire", "Cold", "Lightning", "Chaos", "Poison", "Blood",
        "Water", "Frost", "Ice", "Crystal", "Spike", "Swirl", "Warning",
        "Rune", "Sigil", "Effects/", "Projectiles/", "Swollen", "Miller", "Bloat", "Putrid",
        "Ghostflame", "BoneWall", "Icicle", "ColdGround", "Degen", "Toad", "Effigy"
    ];

    private static readonly string[] ProjectileHazardKeywords =
    [
        "Projectile", "Arrow", "Bolt", "Fireball", "IceSpear",
        "BallLightning", "MagmaOrb", "Mortar", "Spit", "Volley", "Barrage"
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

        if (existingHazards is { Count: > 0 })
        {
            for (var i = 0; i < existingHazards.Count; i++)
            {
                var hazard = existingHazards[i];
                if (velocityTracker is not null && hazard.EntityId != 0)
                {
                    var vel = velocityTracker.GetVelocity(hazard.EntityId);
                    var speed = vel.Length();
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
                            && ContainsAnyIgnoreCase(hazard.Metadata, ["Shard", "RustKing", "Boss", "IceSpear", "Meteor", "Mortar", "Snipe", "Fireball", "MagmaOrb", "BallLightning", "Nova", "Barrage", "Volley", "Spear"]);
                        var toPlayerLen = toPlayer.Length();
                        var headedTowardPlayer = projAlong > 0f && toPlayerLen > 0.5f
                            && Vector2.Dot(velDir, toPlayer / toPlayerLen) >= 0.72f;

                        if (isBossOrHeavyProjectile && speed >= 12f && headedTowardPlayer)
                        {
                            // Proactive corridor ONLY for Boss/heavy projectiles actually aimed toward the player
                            // (ignores the 7/8 shards in a 360-degree RustKing fan that are flying away from us!).
                            shape = HazardShapeKind.Line;
                            length = Math.Clamp(speed * 0.75f, 16f, 38f);
                            radius = MathF.Max(MathF.Min(hazard.Radius, 6.0f), 4.8f);
                            threatWeight = MathF.Max(hazard.ThreatWeight, 3.2f);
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

                        result.Add(hazard with
                        {
                            Grid = shiftedGrid,
                            Radius = radius,
                            ThreatWeight = threatWeight,
                            DistanceFromPlayer = Vector2.Distance(playerGrid, shiftedGrid),
                            Shape = shape,
                            Direction = direction,
                            Length = length,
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

                var shape = ResolveActionShape(act.ShapeHint, act.SkillName);
                Vector2 hazardGrid;
                float radius;
                float length = 0f;
                float halfAngleRad = 0f;
                Vector2 velocity = default;

                if (shape == HazardShapeKind.Cone)
                {
                    hazardGrid = e.Grid;
                    length = act.Range > 1f ? act.Range : 22f;
                    halfAngleRad = (act.HalfAngleDeg > 1f ? act.HalfAngleDeg : 42f) * MathF.PI / 180f;
                    radius = length;
                }
                else if (shape == HazardShapeKind.Line)
                {
                    hazardGrid = e.Grid;
                    length = act.Range > 1f ? act.Range : 34f;
                    radius = act.WidthOrRadius > 1f ? act.WidthOrRadius : 5.5f;
                    velocity = dir * (length / MathF.Max(0.18f, act.ActiveMs / 1000f));
                    if (IsBossLike(e))
                        (bossLineActionIds ??= new HashSet<uint>()).Add(e.Id);
                }
                else
                {
                    hazardGrid = act.DestinationGrid ?? e.Grid;
                    radius = act.WidthOrRadius > 1f
                        ? act.WidthOrRadius
                        : (act.Range > 1f ? MathF.Min(act.Range, 18f) : 14f);
                }

                var shortName = !string.IsNullOrWhiteSpace(act.SkillName)
                    ? act.SkillName
                    : ExtractShortName(e.Metadata);

                result.Add(new GroundHazard(
                    EntityId: e.Id,
                    Metadata: e.Metadata ?? "",
                    ShortName: shortName,
                    Grid: hazardGrid,
                    Radius: radius,
                    ThreatWeight: IsBossLike(e) ? 4.2f : 2.6f,
                    DistanceFromPlayer: Vector2.Distance(playerGrid, hazardGrid),
                    Shape: shape,
                    Direction: dir,
                    Length: length,
                    HalfAngleRad: halfAngleRad,
                    TimeToImpactMs: ttcMs,
                    Velocity: velocity,
                    IsFromActorAction: true));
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
                if (speed < 20f)
                    continue;

                var toPlayer = playerGrid - e.Grid;
                var dist = toPlayer.Length();
                if (dist < 4f || dist > 44f)
                    continue;

                var velDir = vel / speed;
                var align = Vector2.Dot(velDir, toPlayer / dist);
                if (align < 0.78f)
                    continue;

                var start = velocityTracker.EstimatePositionWithLatency(e.Id, e.Grid, effLatencyMs, 14f);
                var length = Math.Clamp(speed * 0.9f, 18f, 38f);
                var ttcMs = MathF.Max(0f, ((dist - 6.5f) / speed) * 1000f - effLatencyMs);

                result.Add(new GroundHazard(
                    EntityId: e.Id,
                    Metadata: e.Metadata ?? "",
                    ShortName: $"BossCharge:{ExtractShortName(e.Metadata)}",
                    Grid: start,
                    Radius: 6.5f,
                    ThreatWeight: 4.0f,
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

        // Generic Effect Instancing (Metadata/Effects/Effect, id >= 0xC0000000, reaction == 0, excluding PermanentEffect):
        // During active Boss fights, promote dynamic generic effects spawned in the close-range danger zone
        // or concurrent with a Boss cast into multi-shape (Line / Cone / Circle) evasion hazards.
        if (activeBosses is { Count: > 0 })
        {
            var hasApparitionMeteorBoss = false;
            var hasLargeDelayedAoeBoss = false;
            for (var bIdx = 0; bIdx < activeBosses.Count; bIdx++)
            {
                var bm = activeBosses[bIdx].Metadata ?? "";
                if (bm.Contains("WifeMonster", StringComparison.OrdinalIgnoreCase)
                    || bm.Contains("Apparition", StringComparison.OrdinalIgnoreCase))
                {
                    hasApparitionMeteorBoss = true;
                    hasLargeDelayedAoeBoss = true;
                }
                else if (bm.Contains("HusbandMonster", StringComparison.OrdinalIgnoreCase)
                    || bm.Contains("Executioner", StringComparison.OrdinalIgnoreCase)
                    || bm.Contains("IronCount", StringComparison.OrdinalIgnoreCase)
                    || bm.Contains("PutridWolf", StringComparison.OrdinalIgnoreCase)
                    || bm.Contains("Geonor", StringComparison.OrdinalIgnoreCase))
                {
                    hasLargeDelayedAoeBoss = true;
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
                var effectVel = velocityTracker is not null ? velocityTracker.GetVelocity(e.Id) : Vector2.Zero;
                var effectSpeed = effectVel.Length();
                var toPlayerFromEff = playerGrid - e.Grid;
                var incomingFastProjectile = effectSpeed >= 16f
                    && distToPlayer <= 28f
                    && toPlayerFromEff.LengthSquared() > 1f
                    && Vector2.Dot(effectVel / effectSpeed, Vector2.Normalize(toPlayerFromEff)) >= 0.45f;

                // IFF threat attribution gate (reduces FAR on friendly/minion/ambient Metadata/Effects/Effect):
                // Require causal Boss attribution (Boss casting, within 22 cells of Boss, or fast incoming projectile)
                // so player cast flashes, minion sparks, and footstep particles at dp<=6.5 while Boss is far & idle
                // NEVER trigger self-dodge Space roll loops.
                // Delayed ground detonations (e.g. WifeMonsterApparition Bone Ring / Meteor, Executioner / Geonor slams)
                // linger on the floor 1-2s AFTER the Boss finishes its cast animation; keep tracking them until despawn.
                var bossCausalLink = anyBossCasting || nearestBossCasting || minBossDist <= 22f;
                var directImpactZone = distToPlayer <= 6.5f && bossCausalLink;
                var nearBossOrigin = minBossDist <= 20f && distToPlayer <= 14f;
                var concurrentWithBossCast = (anyBossCasting || nearestBossCasting)
                    && (minBossDist <= 28f || distToPlayer <= 24f);
                var delayedArenaDetonation = hasLargeDelayedAoeBoss
                    && distToPlayer >= 4.0f
                    && distToPlayer <= 26f
                    && minBossDist <= 68f;
                if (!directImpactZone && !nearBossOrigin && !concurrentWithBossCast && !incomingFastProjectile && !delayedArenaDetonation)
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
                        shift *= 12f / shiftLen;
                    var origin = e.Grid + shift;
                    var radius = MathF.Max(5.5f, 5.5f * scale);
                    var length = Math.Clamp(effectSpeed * 0.65f, 14f, 34f);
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

                var circleRadius = hasApparitionMeteorBoss
                    ? Math.Clamp(20.0f * scale, 19.0f, 25.0f)
                    : (hasLargeDelayedAoeBoss
                        ? Math.Clamp(14.5f * scale, 13.5f, 20.0f)
                        : Math.Clamp(9.5f * scale, 8.5f, 16f));
                var threatWeight = (anyBossCasting || nearestBossCasting) ? 3.8f : 3.4f;

                // If spawned along the vector between a casting Boss and the player beyond direct impact radius,
                // project a forward Cone sweep from the Boss through the effect; otherwise treat as an impact Circle.
                if ((anyBossCasting || nearestBossCasting)
                    && minBossDist >= 3.5f
                    && minBossDist <= 22f
                    && distToPlayer > circleRadius
                    && distToPlayer <= 24f)
                {
                    var bossToEffect = e.Grid - nearestBoss.Grid;
                    var bossToPlayer = playerGrid - nearestBoss.Grid;
                    var bteLen = bossToEffect.Length();
                    var btpLen = bossToPlayer.Length();
                    if (bteLen > 1f && btpLen > 1f)
                    {
                        var coneDir = bossToEffect / bteLen;
                        if (Vector2.Dot(coneDir, bossToPlayer / btpLen) >= 0.65f)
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
        }

        return result;
    }

    public static bool IsDynamicGenericEffect(Poe2Live.EntityDot e)
        => e.Id >= Poe2.EntityList.DynamicEffectIdThreshold
        && e.Reaction == 0
        && e.Category == Poe2Live.EntityCategory.Other
        && Poe2Live.IsDynamicGenericEffectMetadata(e.Metadata);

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

        if (e.Category == Poe2Live.EntityCategory.Monster && !e.IsAlive)
            return false;

        if (ContainsAnyIgnoreCase(meta, BenignHazardExclusions) || ContainsBenignLight(meta))
            return false;

        // Generic dynamic Metadata/Effects/Effect entities are evaluated with Boss-fight context
        // (close-range danger zone or concurrent Boss cast) inside SynthesizeActionAndVelocityHazards
        // so non-boss ambient hit sparks never cause false-positive evasion.
        if (Poe2Live.IsDynamicGenericEffectMetadata(meta))
            return false;

        var isOther = e.Category == Poe2Live.EntityCategory.Other;
        var isUntargetableObject = e.Category == Poe2Live.EntityCategory.Object && !e.IsTargetable;
        var isUntargetableMonster = e.Category == Poe2Live.EntityCategory.Monster && !e.IsTargetable;
        var isVolatileMonster = e.Category == Poe2Live.EntityCategory.Monster
            && meta.Contains("Volatile", StringComparison.OrdinalIgnoreCase);

        float baseRadius;
        if (isOther && meta.Contains("IceSpike", StringComparison.OrdinalIgnoreCase))
        {
            baseRadius = 7.2f;
            threatWeight = 3.2f;
        }
        else if ((isOther || isUntargetableObject || isUntargetableMonster || isVolatileMonster)
            && ContainsAnyIgnoreCase(meta, HighThreatHazardKeywords))
        {
            baseRadius = 11f;
            threatWeight = 3.0f;
        }
        else if (isOther && ContainsAnyIgnoreCase(meta, ProjectileHazardKeywords))
        {
            var isBossOrHeavyProjectile = ContainsAnyIgnoreCase(meta, ["Shard", "RustKing", "Boss", "IceSpear", "Meteor", "Mortar", "Snipe", "Fireball", "MagmaOrb", "BallLightning", "Nova", "Barrage", "Volley", "Spear"]);
            baseRadius = isBossOrHeavyProjectile ? 6.0f : 3.2f;
            threatWeight = isBossOrHeavyProjectile ? 3.0f : 1.5f;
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

    private static bool IsHostileMonster(Poe2Live.EntityDot e)
        => e.Category == Poe2Live.EntityCategory.Monster && e.IsAlive && !e.IsFriendly && e.IsTargetable;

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
