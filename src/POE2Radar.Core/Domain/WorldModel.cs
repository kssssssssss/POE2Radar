using System.Numerics;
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
    IReadOnlyList<Poe2Live.QuestEntry>? Quests);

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
