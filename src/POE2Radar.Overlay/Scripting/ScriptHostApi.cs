using Jint;
using Jint.Native;
using NumVec2 = System.Numerics.Vector2;
using POE2Radar.Core.Game;
using POE2Radar.Core.Pathfinding;
using POE2Radar.Overlay.Input;

#pragma warning disable IDE1006 // camelCase method names are intentional for JavaScript API ergonomics

namespace POE2Radar.Overlay.Scripting;

public sealed record ScriptEntity(
    uint id,
    string address,
    string category,
    string metadata,
    string shortName,
    double x,
    double y,
    double worldX,
    double worldY,
    double worldZ,
    double dist,
    int hpCur,
    int hpMax,
    double hpPct,
    bool alive,
    bool friendly,
    string rarity,
    bool isBoss,
    bool opened,
    bool locked,
    bool targetable,
    bool poi,
    bool iconComplete,
    string league);

public sealed record ScriptLandmark(
    string name,
    string path,
    double x,
    double y,
    int tiles,
    double dist);

public sealed record ScriptScreenPoint(
    int x,
    int y,
    int screenX,
    int screenY,
    bool onScreen);

public sealed record ScriptGridPoint(
    int x,
    int y,
    double dist);

internal sealed class ScriptHostApi
{
    private readonly IScriptRuntime _runtime;
    private readonly ScriptStorage _storage;
    private readonly Action<string> _log;
    private readonly Action<string> _setStep;
    private readonly bool _dryRun;
    private readonly CancellationToken _ct;
    private Engine? _engine;

    public GameApi Game { get; }
    public PlayerApi Player { get; }
    public WorldApi World { get; }
    public NavApi Nav { get; }
    public CombatApi Combat { get; }
    public InputApi Input { get; }
    public ScriptMetaApi Script { get; }

    public ScriptHostApi(
        IScriptRuntime runtime,
        ScriptStorage storage,
        Action<string> log,
        Action<string> setStep,
        bool dryRun,
        CancellationToken ct)
    {
        _runtime = runtime;
        _storage = storage;
        _log = log;
        _setStep = setStep;
        _dryRun = dryRun;
        _ct = ct;

        Game = new GameApi(this);
        Player = new PlayerApi(this);
        World = new WorldApi(this);
        Nav = new NavApi(this);
        Combat = new CombatApi(this);
        Input = new InputApi(this);
        Script = new ScriptMetaApi(this);
    }

    internal void BindEngine(Engine engine) => _engine = engine;

    internal ScriptGameSnapshot Snap() => _runtime.GetSnapshot();

    public void Log(object? msg) => _log(msg?.ToString() ?? "null");

    public void Sleep(int ms)
    {
        if (ms <= 0) { _ct.ThrowIfCancellationRequested(); return; }
        if (_ct.WaitHandle.WaitOne(ms))
            _ct.ThrowIfCancellationRequested();
    }

    public bool IsRunning() => !_ct.IsCancellationRequested;

    public bool WaitUntil(JsValue predicate, int timeoutMs = 15000, int pollMs = 100)
    {
        if (_engine == null || predicate.IsNull() || predicate.IsUndefined()) return false;
        pollMs = Math.Clamp(pollMs, 20, 1000);
        var deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(0, timeoutMs));
        while (DateTime.UtcNow <= deadline)
        {
            _ct.ThrowIfCancellationRequested();
            var res = _engine.Invoke(predicate);
            if (!res.IsNull() && !res.IsUndefined() && res.AsBoolean())
                return true;
            Sleep(pollMs);
        }
        return false;
    }

    internal bool EnsureForegroundOrDryRun(string actionDesc)
    {
        _ct.ThrowIfCancellationRequested();
        if (_dryRun)
        {
            _log($"[DRY-RUN] {actionDesc}");
            return false;
        }
        var s = Snap();
        if (!s.IsFocused)
        {
            // Never send OS input to non-game windows; pause briefly until user refocuses PoE2.
            _log($"[WAIT] 游戏窗口未聚焦，暂停操作: {actionDesc}");
            var waitUntil = DateTime.UtcNow.AddSeconds(3);
            while (DateTime.UtcNow < waitUntil)
            {
                Sleep(150);
                if (Snap().IsFocused) return true;
            }
            return false;
        }
        return true;
    }

    internal static string ShortName(string meta)
    {
        if (string.IsNullOrEmpty(meta)) return "";
        var slash = meta.LastIndexOf('/');
        var name = slash >= 0 ? meta[(slash + 1)..] : meta;
        var at = name.IndexOf('@');
        return at >= 0 ? name[..at] : name;
    }

    internal static bool MatchesPattern(string text, string pattern)
    {
        if (string.IsNullOrEmpty(pattern)) return true;
        if (pattern.Contains('*') || pattern.Contains('?'))
        {
            var regex = "^" + System.Text.RegularExpressions.Regex.Escape(pattern)
                .Replace("\\*", ".*").Replace("\\?", ".") + "$";
            return System.Text.RegularExpressions.Regex.IsMatch(text, regex,
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }
        return text.Contains(pattern, StringComparison.OrdinalIgnoreCase);
    }

    internal static ScriptEntity ToScriptEntity(Poe2Live.EntityDot e, NumVec2 playerGrid)
    {
        var dist = (e.Grid - playerGrid).Length();
        return new ScriptEntity(
            id: e.Id,
            address: $"0x{e.Address:X}",
            category: e.Category.ToString(),
            metadata: e.Metadata,
            shortName: ShortName(e.Metadata),
            x: Math.Round(e.Grid.X, 1),
            y: Math.Round(e.Grid.Y, 1),
            worldX: Math.Round(e.World.X, 1),
            worldY: Math.Round(e.World.Y, 1),
            worldZ: Math.Round(e.World.Z, 1),
            dist: Math.Round(dist, 1),
            hpCur: e.HpCur,
            hpMax: e.HpMax,
            hpPct: Math.Round(e.HpFraction * 100.0, 1),
            alive: e.IsAlive,
            friendly: e.IsFriendly,
            rarity: e.Rarity.ToString(),
            isBoss: e.IsBoss,
            opened: e.Opened,
            locked: e.IsLocked,
            targetable: e.IsTargetable,
            poi: e.Poi,
            iconComplete: e.IconComplete,
            league: e.League.ToString());
    }

    internal static double OptDouble(IDictionary<string, object?>? opts, string key, double def)
    {
        if (opts == null || !opts.TryGetValue(key, out var v) || v == null) return def;
        return Convert.ToDouble(v);
    }

    internal static int OptInt(IDictionary<string, object?>? opts, string key, int def)
    {
        if (opts == null || !opts.TryGetValue(key, out var v) || v == null) return def;
        return Convert.ToInt32(v);
    }

    internal static bool OptBool(IDictionary<string, object?>? opts, string key, bool def)
    {
        if (opts == null || !opts.TryGetValue(key, out var v) || v == null) return def;
        return Convert.ToBoolean(v);
    }

    internal static string OptString(IDictionary<string, object?>? opts, string key, string def)
    {
        if (opts == null || !opts.TryGetValue(key, out var v) || v == null) return def;
        return v.ToString() ?? def;
    }

    internal static string[] OptStringArray(IDictionary<string, object?>? opts, string key, string[] def)
    {
        if (opts == null || !opts.TryGetValue(key, out var v) || v == null) return def;
        if (v is IEnumerable<object?> en)
        {
            var list = en.Select(x => x?.ToString() ?? "").Where(s => s.Length > 0).ToArray();
            return list.Length > 0 ? list : def;
        }
        return def;
    }

    // ── game.* ───────────────────────────────────────────────────────────────

    public sealed class GameApi(ScriptHostApi host)
    {
        public bool inGame() => host.Snap().InGame;
        public bool isFocused() => host.Snap().IsFocused;
        public string areaCode() => host.Snap().AreaCode;
        public int areaLevel() => host.Snap().AreaLevel;
        public uint areaHash() => host.Snap().AreaHash;
        public bool isMapOpen() => host.Snap().MapVisible;

        public object windowRect()
        {
            var s = host.Snap();
            return new { x = s.WindowX, y = s.WindowY, width = s.WindowWidth, height = s.WindowHeight };
        }

        public bool waitInGame(int timeoutMs = 30000)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(0, timeoutMs));
            while (DateTime.UtcNow <= deadline)
            {
                host._ct.ThrowIfCancellationRequested();
                if (host.Snap().InGame) return true;
                host.Sleep(150);
            }
            return false;
        }

        public bool waitForZoneChange(long fromAreaHash, int timeoutMs = 20000)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(0, timeoutMs));
            while (DateTime.UtcNow <= deadline)
            {
                host._ct.ThrowIfCancellationRequested();
                var s = host.Snap();
                if (s.InGame && s.AreaHash != 0 && s.AreaHash != (uint)fromAreaHash)
                    return true;
                host.Sleep(150);
            }
            return false;
        }

        public bool waitForArea(string areaPattern, int timeoutMs = 20000)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(0, timeoutMs));
            while (DateTime.UtcNow <= deadline)
            {
                host._ct.ThrowIfCancellationRequested();
                var s = host.Snap();
                if (s.InGame && MatchesPattern(s.AreaCode, areaPattern))
                    return true;
                host.Sleep(150);
            }
            return false;
        }
    }

    // ── player.* ─────────────────────────────────────────────────────────────

    public sealed class PlayerApi(ScriptHostApi host)
    {
        public object grid()
        {
            var g = host.Snap().PlayerGrid;
            return new { x = Math.Round(g.X, 1), y = Math.Round(g.Y, 1) };
        }

        public object world()
        {
            var w = host.Snap().PlayerWorld;
            return new { x = Math.Round(w.X, 1), y = Math.Round(w.Y, 1), z = Math.Round(w.Z, 1) };
        }

        public double hpPct() => Math.Round(host.Snap().Vitals?.HpPct ?? 100.0, 1);
        public double manaPct() => Math.Round(host.Snap().Vitals?.ManaPct ?? 100.0, 1);
        public double esPct() => Math.Round(host.Snap().Vitals?.EsPct ?? 0.0, 1);
        public string name() => host.Snap().PlayerName;
        public int level() => host.Snap().PlayerLevel;

        public object vitals()
        {
            var v = host.Snap().Vitals;
            if (v is not { } vit)
                return new { hpCur = 0, hpMax = 0, hpPct = 100.0, manaCur = 0, manaMax = 0, manaPct = 100.0, esCur = 0, esMax = 0, esPct = 0.0 };
            return new
            {
                hpCur = vit.HpCur,
                hpMax = vit.HpUnreserved,
                hpPct = Math.Round(vit.HpPct, 1),
                manaCur = vit.ManaCur,
                manaMax = vit.ManaUnreserved,
                manaPct = Math.Round(vit.ManaPct, 1),
                esCur = vit.EsCur,
                esMax = vit.EsUnreserved,
                esPct = Math.Round(vit.EsPct, 1),
            };
        }

        public double distanceTo(double x, double y)
        {
            var g = host.Snap().PlayerGrid;
            return Math.Round((new NumVec2((float)x, (float)y) - g).Length(), 1);
        }
    }

    // ── world.* ──────────────────────────────────────────────────────────────

    public sealed class WorldApi(ScriptHostApi host)
    {
        public ScriptEntity[] entities(object? filter = null)
        {
            var s = host.Snap();
            IEnumerable<Poe2Live.EntityDot> q = s.Entities;

            if (filter is string pat)
            {
                q = q.Where(e => MatchesPattern(e.Metadata, pat) || MatchesPattern(ShortName(e.Metadata), pat));
            }
            else if (filter is IDictionary<string, object?> map)
            {
                var cat = OptString(map, "category", "");
                if (cat.Length > 0)
                    q = q.Where(e => string.Equals(e.Category.ToString(), cat, StringComparison.OrdinalIgnoreCase));

                var p = OptString(map, "pattern", "");
                if (p.Length > 0)
                    q = q.Where(e => MatchesPattern(e.Metadata, p) || MatchesPattern(ShortName(e.Metadata), p));

                if (map.ContainsKey("alive"))
                {
                    var alive = OptBool(map, "alive", true);
                    q = q.Where(e => e.IsAlive == alive);
                }

                if (map.ContainsKey("hostile") && OptBool(map, "hostile", false))
                    q = q.Where(e => !e.IsFriendly);

                if (map.ContainsKey("targetable"))
                {
                    var tgt = OptBool(map, "targetable", true);
                    q = q.Where(e => e.IsTargetable == tgt);
                }

                if (map.ContainsKey("isBoss"))
                {
                    var boss = OptBool(map, "isBoss", true);
                    q = q.Where(e => e.IsBoss == boss);
                }

                if (map.ContainsKey("opened"))
                {
                    var op = OptBool(map, "opened", false);
                    q = q.Where(e => e.Opened == op);
                }

                var rar = OptString(map, "rarity", "");
                if (rar.Length > 0)
                    q = q.Where(e => string.Equals(e.Rarity.ToString(), rar, StringComparison.OrdinalIgnoreCase));

                var maxDist = OptDouble(map, "maxDist", 0);
                if (maxDist > 0)
                    q = q.Where(e => (e.Grid - s.PlayerGrid).Length() <= maxDist);
            }

            return q
                .OrderBy(e => (e.Grid - s.PlayerGrid).Length())
                .Select(e => ToScriptEntity(e, s.PlayerGrid))
                .ToArray();
        }

        public ScriptEntity? findNearest(object? patternOrFilter = null)
            => entities(patternOrFilter).FirstOrDefault();

        public ScriptEntity[] findMonsters(double maxDist = 80)
        {
            var s = host.Snap();
            return s.Entities
                .Where(e => e.Category == Poe2Live.EntityCategory.Monster
                    && e.IsAlive && !e.IsFriendly && e.IsTargetable
                    && (e.Grid - s.PlayerGrid).Length() <= maxDist)
                .OrderBy(e => (e.Grid - s.PlayerGrid).Length())
                .Select(e => ToScriptEntity(e, s.PlayerGrid))
                .ToArray();
        }

        public ScriptEntity[] findTransitions(string? pattern = null)
        {
            var s = host.Snap();
            return s.Entities
                .Where(e => e.Category == Poe2Live.EntityCategory.Transition
                    && (string.IsNullOrEmpty(pattern) || MatchesPattern(e.Metadata, pattern)))
                .OrderBy(e => (e.Grid - s.PlayerGrid).Length())
                .Select(e => ToScriptEntity(e, s.PlayerGrid))
                .ToArray();
        }

        public ScriptEntity[] findNpcs(string? pattern = null)
        {
            var s = host.Snap();
            return s.Entities
                .Where(e => e.Category == Poe2Live.EntityCategory.Npc
                    && (string.IsNullOrEmpty(pattern) || MatchesPattern(e.Metadata, pattern)))
                .OrderBy(e => (e.Grid - s.PlayerGrid).Length())
                .Select(e => ToScriptEntity(e, s.PlayerGrid))
                .ToArray();
        }

        public ScriptEntity[] findChests(bool onlyClosed = true)
        {
            var s = host.Snap();
            return s.Entities
                .Where(e => e.Category == Poe2Live.EntityCategory.Chest && (!onlyClosed || !e.Opened))
                .OrderBy(e => (e.Grid - s.PlayerGrid).Length())
                .Select(e => ToScriptEntity(e, s.PlayerGrid))
                .ToArray();
        }

        public ScriptLandmark[] landmarks(string? pattern = null)
        {
            var s = host.Snap();
            return s.Landmarks
                .Where(l => string.IsNullOrEmpty(pattern)
                    || MatchesPattern(l.Name, pattern)
                    || MatchesPattern(l.Path, pattern))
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
            var s = host.Snap();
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
            var s = host.Snap();
            var m = s.CameraMatrix;
            if (m == null || m.Length < 16 || s.WindowWidth <= 0 || s.WindowHeight <= 0)
                return new ScriptScreenPoint(0, 0, 0, 0, false);

            var cw = (float)(wx * m[3] + wy * m[7] + wz * m[11] + m[15]);
            if (cw <= 0.001f)
                return new ScriptScreenPoint(0, 0, 0, 0, false);

            var cx = (float)(wx * m[0] + wy * m[4] + wz * m[8] + m[12]);
            var cy = (float)(wx * m[1] + wy * m[5] + wz * m[9] + m[13]);
            var sx = (int)Math.Round((cx / cw / 2f + 0.5f) * s.WindowWidth);
            var sy = (int)Math.Round((0.5f - cy / cw / 2f) * s.WindowHeight);
            var onScreen = sx >= 0 && sx <= s.WindowWidth && sy >= 0 && sy <= s.WindowHeight;
            return new ScriptScreenPoint(sx, sy, s.WindowX + sx, s.WindowY + sy, onScreen);
        }

        public ScriptScreenPoint gridToScreen(double gx, double gy, double? wz = null)
        {
            var z = wz ?? host.Snap().PlayerWorld.Z;
            return worldToScreen(gx * Poe2.WorldToGridRatio, gy * Poe2.WorldToGridRatio, z);
        }

        public ScriptScreenPoint entityToScreen(object? entity)
        {
            if (entity is ScriptEntity se)
                return worldToScreen(se.worldX, se.worldY, se.worldZ);
            if (entity is IDictionary<string, object?> map)
            {
                var wx = OptDouble(map, "worldX", double.NaN);
                var wy = OptDouble(map, "worldY", double.NaN);
                var wz = OptDouble(map, "worldZ", host.Snap().PlayerWorld.Z);
                if (!double.IsNaN(wx) && !double.IsNaN(wy))
                    return worldToScreen(wx, wy, wz);
                var gx = OptDouble(map, "x", double.NaN);
                var gy = OptDouble(map, "y", double.NaN);
                if (!double.IsNaN(gx) && !double.IsNaN(gy))
                    return gridToScreen(gx, gy);
            }
            return new ScriptScreenPoint(0, 0, 0, 0, false);
        }
    }

    // ── nav.* ────────────────────────────────────────────────────────────────

    public sealed class NavApi(ScriptHostApi host)
    {
        public object findPath(double destX, double destY, int maxNodes = 400_000)
        {
            var s = host.Snap();
            if (s.Terrain is not { } t)
                return new { found = false, distance = 0.0, points = Array.Empty<object>() };

            var res = AStarPathfinder.FindPath(
                t.Walkable, t.Width, t.Height,
                (int)s.PlayerGrid.X, (int)s.PlayerGrid.Y,
                (int)destX, (int)destY, maxNodes);

            if (res is not { } pr)
                return new { found = false, distance = 0.0, points = Array.Empty<object>() };

            var simple = AStarPathfinder.Simplify(pr.Points, every: 4);
            return new
            {
                found = true,
                distance = Math.Round(pr.GridDistance, 1),
                points = simple.Select(p => new { x = p.X, y = p.Y }).ToArray(),
            };
        }

        public void setHighlight(double destX, double destY, string? label = null)
        {
            var s = host.Snap();
            if (s.Terrain is not { } t) { host._runtime.SetScriptPathHighlight(null, label); return; }
            var res = AStarPathfinder.FindPath(t.Walkable, t.Width, t.Height,
                (int)s.PlayerGrid.X, (int)s.PlayerGrid.Y, (int)destX, (int)destY, 400_000);
            host._runtime.SetScriptPathHighlight(
                res is { } pr ? AStarPathfinder.Simplify(pr.Points, 4) : null,
                label);
        }

        public void clearHighlight() => host._runtime.SetScriptPathHighlight(null, null);

        public object stepToward(double destX, double destY, IDictionary<string, object?>? opts = null)
        {
            var s = host.Snap();
            var moveKey = OptString(opts, "moveKey", "LMB");
            var stepGrid = OptDouble(opts, "stepGrid", 18);
            var arriveDist = OptDouble(opts, "arriveDist", 10);
            var holdMs = OptInt(opts, "holdMs", 160);
            var label = OptString(opts, "label", $"Script ({destX:F0},{destY:F0})");

            var dist = (new NumVec2((float)destX, (float)destY) - s.PlayerGrid).Length();
            if (dist <= arriveDist)
                return new { moved = false, arrived = true, dist = Math.Round(dist, 1), nextX = destX, nextY = destY, screenX = 0, screenY = 0 };

            double nextX = destX, nextY = destY;
            if (s.Terrain is { } t)
            {
                var path = AStarPathfinder.FindPath(t.Walkable, t.Width, t.Height,
                    (int)s.PlayerGrid.X, (int)s.PlayerGrid.Y, (int)destX, (int)destY, 400_000);
                if (path is { } pr && pr.Points.Count > 1)
                {
                    host._runtime.SetScriptPathHighlight(AStarPathfinder.Simplify(pr.Points, 4), label);
                    var chosen = pr.Points[^1];
                    foreach (var pt in pr.Points)
                    {
                        var d = (new NumVec2(pt.X, pt.Y) - s.PlayerGrid).Length();
                        if (d >= stepGrid) { chosen = pt; break; }
                    }
                    nextX = chosen.X;
                    nextY = chosen.Y;
                }
            }

            var (clickSx, clickSy) = ComputeSafeMoveScreenPoint(s, nextX, nextY);
            if (host.EnsureForegroundOrDryRun($"stepToward ({nextX:F0},{nextY:F0}) -> screen({clickSx},{clickSy}) key={moveKey}"))
            {
                if (SendInputNative.TryParseKey(moveKey, out var vk, out var mb))
                {
                    if (mb is { } btn)
                        host._runtime.Input.MouseClick(clickSx, clickSy, btn, holdMs, host._ct);
                    else
                    {
                        host._runtime.Input.MouseMove(clickSx, clickSy);
                        host._runtime.Input.Tap(vk, holdMs, host._ct);
                    }
                }
            }
            return new { moved = true, arrived = false, dist = Math.Round(dist, 1), nextX, nextY, screenX = clickSx, screenY = clickSy };
        }

        public object moveTo(double destX, double destY, IDictionary<string, object?>? opts = null)
        {
            var arriveDist = OptDouble(opts, "arriveDist", 12);
            var timeoutMs = OptInt(opts, "timeoutMs", 45000);
            var combatRadius = OptDouble(opts, "combatRadius", 0);
            var stuckMs = OptInt(opts, "stuckTimeoutMs", 3000);
            var stepDelayMs = OptInt(opts, "stepDelayMs", 120);

            var startAreaHash = host.Snap().AreaHash;
            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            var lastProgressAt = DateTime.UtcNow;
            var lastPos = host.Snap().PlayerGrid;
            int steps = 0;

            while (DateTime.UtcNow <= deadline)
            {
                host._ct.ThrowIfCancellationRequested();
                var s = host.Snap();
                if (!s.InGame) return new { arrived = false, reason = "not_in_game", dist = 0.0, steps };
                if (s.AreaHash != startAreaHash) return new { arrived = false, reason = "zone_changed", dist = 0.0, steps };

                var dist = (new NumVec2((float)destX, (float)destY) - s.PlayerGrid).Length();
                if (dist <= arriveDist)
                {
                    clearHighlight();
                    return new { arrived = true, reason = "arrived", dist = Math.Round(dist, 1), steps };
                }

                if (combatRadius > 0)
                {
                    var nearby = host.World.findMonsters(combatRadius);
                    if (nearby.Length > 0)
                        host.Combat.clearNearby(opts);
                }

                if ((s.PlayerGrid - lastPos).Length() >= 2.5f)
                {
                    lastPos = s.PlayerGrid;
                    lastProgressAt = DateTime.UtcNow;
                }
                else if (!host._dryRun && (DateTime.UtcNow - lastProgressAt).TotalMilliseconds >= stuckMs)
                {
                    host._log("[NAV] 检测到卡位，尝试翻滚/偏航脱困");
                    host.Input.tap("Space", 40);
                    lastProgressAt = DateTime.UtcNow;
                }

                stepToward(destX, destY, opts);
                steps++;

                if (host._dryRun && steps >= 3)
                    return new { arrived = false, reason = "dry_run_preview", dist = Math.Round(dist, 1), steps };

                host.Sleep(stepDelayMs);
            }

            return new { arrived = false, reason = "timeout", dist = host.Player.distanceTo(destX, destY), steps };
        }

        public object moveToEntity(object patternOrFilter, IDictionary<string, object?>? opts = null)
        {
            var arriveDist = OptDouble(opts, "arriveDist", 16);
            var timeoutMs = OptInt(opts, "timeoutMs", 45000);
            var combatRadius = OptDouble(opts, "combatRadius", 0);
            var stepDelayMs = OptInt(opts, "stepDelayMs", 120);
            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            var startHash = host.Snap().AreaHash;
            int steps = 0;

            while (DateTime.UtcNow <= deadline)
            {
                host._ct.ThrowIfCancellationRequested();
                var s = host.Snap();
                if (!s.InGame || s.AreaHash != startHash)
                    return new { arrived = false, reason = "zone_changed", entity = (ScriptEntity?)null };

                var target = host.World.findNearest(patternOrFilter);
                if (target == null)
                    return new { arrived = false, reason = "not_found", entity = (ScriptEntity?)null };

                if (target.dist <= arriveDist)
                {
                    clearHighlight();
                    return new { arrived = true, reason = "arrived", entity = target };
                }

                if (combatRadius > 0 && host.World.findMonsters(combatRadius).Length > 0)
                    host.Combat.clearNearby(opts);

                stepToward(target.x, target.y, opts);
                steps++;
                if (host._dryRun && steps >= 2)
                    return new { arrived = false, reason = "dry_run_preview", entity = target };

                host.Sleep(stepDelayMs);
            }

            return new { arrived = false, reason = "timeout", entity = host.World.findNearest(patternOrFilter) };
        }

        public object moveToLandmark(string pattern, IDictionary<string, object?>? opts = null)
        {
            var lm = host.World.nearestLandmark(pattern);
            if (lm == null) return new { arrived = false, reason = "landmark_not_found", landmark = (ScriptLandmark?)null };
            var res = moveTo(lm.x, lm.y, opts);
            return new { result = res, landmark = lm };
        }

        public ScriptGridPoint? findUnexploredPoint(double minDist = 25, double maxDist = 280)
        {
            var s = host.Snap();
            if (s.Terrain is not { } t) return null;

            const int stride = 12;
            int bestX = -1, bestY = -1;
            double bestDist = double.MaxValue;

            for (int y = stride; y < t.Height - stride; y += stride)
            {
                for (int x = stride; x < t.Width - stride; x += stride)
                {
                    if (t.Walkable[y * t.Width + x] == 0) continue;
                    if (s.IsCellExplored(x, y)) continue;
                    var d = (new NumVec2(x, y) - s.PlayerGrid).Length();
                    if (d < minDist || d > maxDist) continue;
                    if (d < bestDist) { bestDist = d; bestX = x; bestY = y; }
                }
            }

            if (bestX < 0) return null;
            return new ScriptGridPoint(bestX, bestY, Math.Round(bestDist, 1));
        }

        public object exploreNext(IDictionary<string, object?>? opts = null)
        {
            var minDist = OptDouble(opts, "minDist", 25);
            var maxDist = OptDouble(opts, "maxDist", 280);
            var target = findUnexploredPoint(minDist, maxDist);
            if (target == null)
                return new { moved = false, arrived = false, reason = "fully_explored", target = (object?)null };

            var res = stepToward(target.x, target.y, opts);
            return new { moved = true, target, step = res, reason = "exploring" };
        }

        public object interact(object patternOrFilter, IDictionary<string, object?>? opts = null)
        {
            var expectZoneChange = OptBool(opts, "expectZoneChange", false);
            var retries = OptInt(opts, "retries", 3);
            var arriveDist = OptDouble(opts, "arriveDist", 18);

            var moveOpts = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["arriveDist"] = arriveDist,
                ["timeoutMs"] = OptInt(opts, "timeoutMs", 45000),
                ["combatRadius"] = OptDouble(opts, "combatRadius", 0),
                ["moveKey"] = OptString(opts, "moveKey", "LMB"),
            };

            var navRes = moveToEntity(patternOrFilter, moveOpts);
            var entity = host.World.findNearest(patternOrFilter);
            if (entity == null)
                return new { ok = false, reason = "not_found", zoneChanged = false, entity = (ScriptEntity?)null };

            var beforeHash = host.Snap().AreaHash;
            for (int i = 0; i < retries; i++)
            {
                host._ct.ThrowIfCancellationRequested();
                entity = host.World.findNearest(patternOrFilter);
                if (entity == null) break;

                var sp = host.World.entityToScreen(entity);
                if (!sp.onScreen)
                {
                    stepToward(entity.x, entity.y, moveOpts);
                    host.Sleep(150);
                    continue;
                }

                host.Input.click(sp.screenX, sp.screenY, "LMB", 50);
                if (host._dryRun)
                    return new { ok = true, reason = "dry_run_clicked", zoneChanged = false, entity };

                if (expectZoneChange)
                {
                    if (host.Game.waitForZoneChange(beforeHash, 3500))
                        return new { ok = true, reason = "zone_changed", zoneChanged = true, entity };
                }
                else
                {
                    host.Sleep(350);
                    return new { ok = true, reason = "clicked", zoneChanged = host.Snap().AreaHash != beforeHash, entity };
                }
            }

            return new { ok = false, reason = "interact_failed", zoneChanged = host.Snap().AreaHash != beforeHash, entity };
        }

        private (int screenX, int screenY) ComputeSafeMoveScreenPoint(ScriptGameSnapshot s, double targetGx, double targetGy)
        {
            var w = Math.Max(800, s.WindowWidth);
            var h = Math.Max(600, s.WindowHeight);
            var sp = host.World.gridToScreen(targetGx, targetGy);
            int cx, cy;
            if (sp.onScreen && sp.x > 0 && sp.y > 0)
            {
                cx = sp.x;
                cy = sp.y;
            }
            else
            {
                // Fallback: isometric screen direction from player toward target grid cell
                var delta = new Vector2 { X = (float)(targetGx - s.PlayerGrid.X), Y = (float)(targetGy - s.PlayerGrid.Y) };
                var md = MapProjection.GridDeltaToMapDelta(delta, 1f);
                var len = MathF.Sqrt(md.X * md.X + md.Y * md.Y);
                var dirX = len > 0.001f ? md.X / len : 0f;
                var dirY = len > 0.001f ? md.Y / len : -1f;
                cx = (int)(w * 0.5f + dirX * w * 0.28f);
                cy = (int)(h * 0.46f + dirY * h * 0.25f);
            }

            // Clamp inside safe playable ellipse/box so we never click bottom skill/flask HUD or top bar
            cx = Math.Clamp(cx, (int)(w * 0.14f), (int)(w * 0.86f));
            cy = Math.Clamp(cy, (int)(h * 0.14f), (int)(h * 0.78f));
            return (s.WindowX + cx, s.WindowY + cy);
        }
    }

    // ── combat.* ─────────────────────────────────────────────────────────────

    public sealed class CombatApi(ScriptHostApi host)
    {
        public bool aimAt(object? entity)
        {
            var sp = host.World.entityToScreen(entity);
            if (!sp.onScreen) return false;
            host.Input.moveMouse(sp.screenX, sp.screenY);
            return true;
        }

        public bool attack(object? entity, string skillKey = "RMB", int holdMs = 80)
        {
            var sp = host.World.entityToScreen(entity);
            if (!sp.onScreen) return false;

            if (!SendInputNative.TryParseKey(skillKey, out var vk, out var mb)) return false;
            if (!host.EnsureForegroundOrDryRun($"attack key={skillKey} @ screen({sp.screenX},{sp.screenY})"))
                return host._dryRun;

            if (mb is { } btn)
            {
                host._runtime.Input.MouseClick(sp.screenX, sp.screenY, btn, holdMs, host._ct);
            }
            else
            {
                host._runtime.Input.MouseMove(sp.screenX, sp.screenY);
                host.Sleep(12);
                host._runtime.Input.Tap(vk, holdMs, host._ct);
            }
            return true;
        }

        public object clearNearby(IDictionary<string, object?>? opts = null)
        {
            var radius = OptDouble(opts, "radius", OptDouble(opts, "combatRadius", 45));
            var timeoutMs = OptInt(opts, "combatTimeoutMs", OptInt(opts, "timeoutMs", 15000));
            var skills = OptStringArray(opts, "skills", ["Q", "RMB"]);
            var holdMs = OptInt(opts, "attackHoldMs", 90);
            var kiteHpPct = OptDouble(opts, "kiteHpPct", 35);

            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            var startHash = host.Snap().AreaHash;
            var seenIds = new HashSet<uint>();
            int skillIdx = 0;
            int swings = 0;

            while (DateTime.UtcNow <= deadline)
            {
                host._ct.ThrowIfCancellationRequested();
                var s = host.Snap();
                if (!s.InGame || s.AreaHash != startHash)
                    return new { cleared = false, killed = seenIds.Count, remaining = 0, reason = "zone_changed" };

                var monsters = host.World.findMonsters(radius);
                if (monsters.Length == 0)
                    return new { cleared = true, killed = seenIds.Count, remaining = 0, reason = "cleared" };

                // Prioritize Boss / Unique / Rare, then nearest
                var target = monsters
                    .OrderByDescending(m => m.isBoss ? 3 : m.rarity == "Unique" ? 2 : m.rarity == "Rare" ? 1 : 0)
                    .ThenBy(m => m.dist)
                    .First();
                seenIds.Add(target.id);

                if (kiteHpPct > 0 && host.Player.hpPct() < kiteHpPct)
                {
                    host.Input.tap("Space", 40);
                    host.Sleep(150);
                }

                var skill = skills[skillIdx++ % skills.Length];
                attack(target, skill, holdMs);
                swings++;

                if (host._dryRun && swings >= 2)
                    return new { cleared = false, killed = 0, remaining = monsters.Length, reason = "dry_run_preview" };

                host.Sleep(140);
            }

            var left = host.World.findMonsters(radius).Length;
            return new { cleared = left == 0, killed = seenIds.Count, remaining = left, reason = "timeout" };
        }

        public void setAutoRules(bool enabled) => host._runtime.AutoRulesEnabled = enabled;
        public bool isAutoRulesEnabled() => host._runtime.AutoRulesEnabled;
    }

    // ── input.* ──────────────────────────────────────────────────────────────

    public sealed class InputApi(ScriptHostApi host)
    {
        public void tap(string key, int holdMs = 35)
        {
            if (!SendInputNative.TryParseKey(key, out var vk, out var mb))
                throw new ArgumentException($"Unknown key: '{key}'");
            if (!host.EnsureForegroundOrDryRun($"tap({key}, {holdMs}ms)")) return;

            if (mb is { } btn)
            {
                host._runtime.Input.MouseDown(btn);
                try { host.Sleep(holdMs); }
                finally { host._runtime.Input.MouseUp(btn); }
            }
            else
            {
                host._runtime.Input.Tap(vk, holdMs, host._ct);
            }
        }

        public void keyDown(string key)
        {
            if (!SendInputNative.TryParseKey(key, out var vk, out var mb))
                throw new ArgumentException($"Unknown key: '{key}'");
            if (!host.EnsureForegroundOrDryRun($"keyDown({key})")) return;
            if (mb is { } btn) host._runtime.Input.MouseDown(btn);
            else host._runtime.Input.KeyDown(vk);
        }

        public void keyUp(string key)
        {
            if (!SendInputNative.TryParseKey(key, out var vk, out var mb))
                throw new ArgumentException($"Unknown key: '{key}'");
            if (host._dryRun) { host._log($"[DRY-RUN] keyUp({key})"); return; }
            if (mb is { } btn) host._runtime.Input.MouseUp(btn);
            else host._runtime.Input.KeyUp(vk);
        }

        public void moveMouse(int screenX, int screenY)
        {
            if (!host.EnsureForegroundOrDryRun($"moveMouse({screenX}, {screenY})")) return;
            host._runtime.Input.MouseMove(screenX, screenY);
        }

        public void moveMouseClient(int clientX, int clientY)
        {
            var s = host.Snap();
            moveMouse(s.WindowX + clientX, s.WindowY + clientY);
        }

        public void click(int screenX, int screenY, string button = "LMB", int holdMs = 40)
        {
            var btn = ParseButton(button);
            if (!host.EnsureForegroundOrDryRun($"click({screenX}, {screenY}, {button})")) return;
            host._runtime.Input.MouseClick(screenX, screenY, btn, holdMs, host._ct);
        }

        public void clickClient(int clientX, int clientY, string button = "LMB", int holdMs = 40)
        {
            var s = host.Snap();
            click(s.WindowX + clientX, s.WindowY + clientY, button, holdMs);
        }

        public void releaseAll()
        {
            if (host._dryRun) { host._log("[DRY-RUN] releaseAll()"); return; }
            host._runtime.Input.ReleaseAll();
        }

        private static MouseButton ParseButton(string button) => button.Trim().ToUpperInvariant() switch
        {
            "RMB" or "RIGHT" or "MOUSE2" => MouseButton.Right,
            "MMB" or "MIDDLE" or "MOUSE3" => MouseButton.Middle,
            _ => MouseButton.Left,
        };
    }

    // ── script.* ─────────────────────────────────────────────────────────────

    public sealed class ScriptMetaApi(ScriptHostApi host)
    {
        public void setStep(string step) => host._setStep(step ?? "");
        public object? get(string key, object? defaultValue = null) => host._storage.GetState(key, defaultValue);
        public void set(string key, object? value) => host._storage.SetState(key, value);
        public void clearState() => host._storage.ClearState();
        public bool isDryRun() => host._dryRun;
    }
}
