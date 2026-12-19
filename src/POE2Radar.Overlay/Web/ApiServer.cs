using System.Collections.Concurrent;
using System.Collections.Specialized;
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using POE2Radar.Core.BuildEngine;
using POE2Radar.Core.Game;
using POE2Radar.Core.Modes;
using POE2Radar.Core.PassiveTree;
using POE2Radar.Overlay.Automation;
using POE2Radar.Overlay.Modules;
using POE2Radar.Overlay.Runtime;
using POE2Radar.Overlay.Scripting;
using POE2Radar.Overlay.Simulation;

namespace POE2Radar.Overlay.Web;

public sealed class ApiServer : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly Func<RadarState> _state;
    private readonly WatchedEntities _watched;
    private readonly PathingTargets _pathing;
    private readonly AutoRuleEngine _autoRules;
    private readonly ScriptEngine? _scripts;
    private readonly StrategyRunner? _strategy;
    private readonly RadarSettings _settings;
    private readonly BuildProfileRegistry _buildRegistry;
    private readonly BuildAdvisor _buildAdvisor = new();
    private readonly PassiveTreeRepository _treeRepo;
    private readonly RunProfileStore _runProfileStore;
    private readonly ModeSessionManager _modeSessions;
    private readonly AutoLoginService _autoLogin;
    private readonly bool _ownsAutoLogin;
    private readonly ConcurrentDictionary<string, CachedCompressedPayload> _treeDataCache = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool _running;

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly JsonSerializerOptions AutoLoginJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };
    private static readonly JsonSerializerOptions BuildJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter(), new NullableStringTupleConverter() }
    };

    public WatchedEntities Watched => _watched;

    public ApiServer(
        Func<RadarState> state,
        WatchedEntities watched,
        RadarSettings settings,
        PathingTargets pathing,
        AutoRuleEngine autoRules,
        ScriptEngine? scripts = null,
        int port = 7777,
        StrategyRunner? strategy = null,
        BuildProfileRegistry? buildRegistry = null,
        PassiveTreeRepository? treeRepository = null,
        RunProfileStore? runProfileStore = null,
        AutoLoginService? autoLogin = null)
    {
        _state = state;
        _watched = watched;
        _pathing = pathing;
        _autoRules = autoRules;
        _scripts = scripts;
        _strategy = strategy;
        _settings = settings;
        _buildRegistry = buildRegistry ?? new BuildProfileRegistry(Path.Combine(AppContext.BaseDirectory, "config", "builds"));
        _treeRepo = treeRepository ?? new PassiveTreeRepository(Path.Combine(AppContext.BaseDirectory, "config", "passive-tree"));
        _runProfileStore = runProfileStore ?? new RunProfileStore(Path.Combine(AppContext.BaseDirectory, "config", "run-profiles"), _buildRegistry);
        _modeSessions = new ModeSessionManager(_buildRegistry);
        if (autoLogin is not null)
        {
            _autoLogin = autoLogin;
            _ownsAutoLogin = false;
        }
        else
        {
            _autoLogin = new AutoLoginService(AutoLoginConfig.Load(Path.Combine(AppContext.BaseDirectory, "config", "auto_login.json")));
            _ownsAutoLogin = true;
        }
        _listener.Prefixes.Add($"http://localhost:{port}/");
    }

    public void Start()
    {
        _listener.Start();
        _running = true;
        new Thread(Loop) { IsBackground = true, Name = "ApiThread" }.Start();
    }

    private void Loop()
    {
        while (_running)
        {
            HttpListenerContext ctx;
            try { ctx = _listener.GetContext(); }
            catch (HttpListenerException) { return; }
            catch (ObjectDisposedException) { return; }
            catch
            {
                if (!_running) return;
                continue;
            }

            if (!_running)
            {
                try { ctx.Response.Abort(); } catch { }
                return;
            }

            _ = Task.Run(() => HandleSafe(ctx));
        }
    }

    private void HandleSafe(HttpListenerContext ctx)
    {
        try
        {
            if (string.Equals(ctx.Request.HttpMethod, "OPTIONS", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Response.AddHeader("Access-Control-Allow-Origin", "*");
                ctx.Response.AddHeader("Access-Control-Allow-Methods", "GET, POST, PUT, DELETE, OPTIONS");
                ctx.Response.AddHeader("Access-Control-Allow-Headers", "Content-Type");
                ctx.Response.StatusCode = 204;
                ctx.Response.Close();
                return;
            }
            Handle(ctx);
            if (ctx.Response.OutputStream.CanWrite && ctx.Response.ContentLength64 == 0)
                TryWrite(ctx, 405, "application/json", JsonSerializer.Serialize(new { error = "method not allowed" }, Json));
        }
        catch (ObjectDisposedException) { }
        catch (HttpListenerException) { }
        catch (JsonException jex) { TryWrite(ctx, 400, "application/json", JsonSerializer.Serialize(new { error = $"bad json: {jex.Message}" }, Json)); }
        catch (Exception ex) { TryWrite(ctx, 500, "application/json", JsonSerializer.Serialize(new { error = ex.Message }, Json)); }
    }

    private void Handle(HttpListenerContext ctx)
    {
        var path = ctx.Request.Url?.AbsolutePath ?? "/";
        var method = ctx.Request.HttpMethod;
        var q = ctx.Request.QueryString;

        if (path.StartsWith("/api/build/", StringComparison.Ordinal)
            && TryHandleBuildEndpoint(ctx, path, method, q))
        {
            return;
        }

        if (string.Equals(path, "/passive-tree", StringComparison.Ordinal))
        {
            if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
            {
                WriteBuildJson(ctx, new { error = "GET required" }, 405);
                return;
            }

            WriteHtml(ctx, PassiveTreeHtml.Page);
            return;
        }

        if (string.Equals(path, "/assets/pixi.min.js", StringComparison.Ordinal))
        {
            if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
            {
                WriteBuildJson(ctx, new { error = "GET required" }, 405);
                return;
            }

            ServePixiJs(ctx);
            return;
        }

        if (path.StartsWith("/api/tree/", StringComparison.Ordinal)
            && TryHandleTreeEndpoint(ctx, path, method, q))
        {
            return;
        }

        if (string.Equals(path, "/modes", StringComparison.Ordinal))
        {
            if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
            {
                WriteBuildJson(ctx, new { error = "GET required" }, 405);
                return;
            }

            WriteHtml(ctx, ModesHtml.Page);
            return;
        }

        if (path.StartsWith("/api/modes/", StringComparison.Ordinal)
            && TryHandleModesEndpoint(ctx, path, method, q))
        {
            return;
        }

        if (path.StartsWith("/api/autologin/", StringComparison.Ordinal)
            && TryHandleAutoLoginEndpoint(ctx, path, method))
        {
            return;
        }

        var s = _state();

        switch (path)
        {
            case "/":
                WriteHtml(ctx, DashboardHtml.Page);
                break;

            case "/health":
                WriteJson(ctx, new { ok = true, inGame = s.InGame });
                break;

            case "/state":
            {
                var counts = s.Entities.GroupBy(e => e.Category).ToDictionary(g => g.Key.ToString(), g => g.Count());
                WriteJson(ctx, new
                {
                    s.InGame, areaCode = s.AreaCode,
                    areaName = L10n.AreaName(s.AreaCode, zh: false),
                    areaNameZh = L10n.AreaName(s.AreaCode, zh: true),
                    areaHash = s.AreaHash, areaLevel = s.AreaLevel,
                    mapVisible = s.MapVisible, zoom = s.Zoom,
                    hpPct = s.HpPct, manaPct = s.ManaPct, esPct = s.EsPct, autoFlask = s.AutoFlask,
                    flask = s.FlaskNote,
                    flaskZh = L10n.FlaskStatus(s.FlaskNote, zh: true),
                    player = new { x = s.Player.X, y = s.Player.Y },
                    entityCount = s.Entities.Count, counts,
                    exploredCount = s.ExploredCount,
                    npcDialog = s.NpcDialog is { } dlg
                        ? new
                        {
                            isOpen = dlg.IsOpen,
                            title = dlg.Title,
                            canvasWidth = dlg.CanvasWidth,
                            canvasHeight = dlg.CanvasHeight,
                            options = dlg.Options.Select(o => new
                            {
                                address = $"0x{o.Address:X}",
                                text = o.Text,
                                x = o.X,
                                y = o.Y,
                                width = o.Width,
                                height = o.Height,
                                visible = o.Visible,
                                depth = o.Depth,
                            }).ToArray(),
                        }
                        : null,
                    quests = s.Quests,
                });
                break;
            }

            case "/landmarks":
            {
                var list = s.Landmarks.OrderBy(l => Dist(l.Center, s.Player)).Select(l => new
                {
                    name = l.Name,
                    nameZh = L10n.LandmarkDisplayName(l.Name, zh: true),
                    path = l.Path, tiles = l.TileCount,
                    x = l.Center.X, y = l.Center.Y, dist = (int)Dist(l.Center, s.Player),
                });
                WriteJson(ctx, list);
                break;
            }

            case "/entities":
            {
                var category = q["category"];
                var aliveOnly = string.Equals(q["alive"], "true", StringComparison.OrdinalIgnoreCase);
                _ = float.TryParse(q["radius"], out var radius);
                _ = int.TryParse(q["limit"], out var limit);
                if (limit <= 0) limit = 500;

                IEnumerable<Poe2Live.EntityDot> q2 = s.Entities;
                if (!string.IsNullOrEmpty(category))
                    q2 = q2.Where(e => string.Equals(e.Category.ToString(), category, StringComparison.OrdinalIgnoreCase));
                if (aliveOnly) q2 = q2.Where(e => e.HpCur > 0);
                if (radius > 0) q2 = q2.Where(e => Dist(e.Grid, s.Player) <= radius);

                var list = q2.OrderBy(e => Dist(e.Grid, s.Player)).Take(limit).Select(e => new
                {
                    id = e.Id,
                    addr = $"0x{e.Address:X}",
                    category = e.Category.ToString(),
                    metadata = e.Metadata,
                    name = L10n.EntityDisplayName(e.Metadata, e.Category, zh: false),
                    nameZh = L10n.EntityDisplayName(e.Metadata, e.Category, zh: true),
                    poi = e.Poi, friendly = e.IsFriendly, rarity = e.Rarity.ToString(),
                    boss = e.IsBoss, league = e.League.ToString(),
                    locked = e.IsLocked, large = e.IsLarge, opened = e.Opened,
                    targetable = e.IsTargetable, hasQuestMarker = e.HasQuestMarker,
                    x = e.Grid.X, y = e.Grid.Y, hpCur = e.HpCur, hpMax = e.HpMax,
                    alive = e.IsAlive, dist = (int)Dist(e.Grid, s.Player),
                    watched = _watched.IsWatched(e.Metadata),
                });
                WriteJson(ctx, list);
                break;
            }

            case "/api/watched":
            {
                if (method == "GET")
                {
                    WriteJson(ctx, _watched.All.Values.ToList());
                }
                else if (method == "POST")
                {
                    var body = ReadBody(ctx);
                    var entry = JsonSerializer.Deserialize<WatchedEntry>(body, Json);
                    if (entry != null)
                    {
                        _watched.Add(entry.Pattern, entry.Label, entry.Color, entry.Size);
                        WriteJson(ctx, new { ok = true });
                    }
                    else WriteJson(ctx, new { error = "bad json" }, 400);
                }
                else if (method == "PUT")
                {
                    var body = ReadBody(ctx);
                    var patch = JsonSerializer.Deserialize<WatchedEntry>(body, Json);
                    if (patch != null)
                    {
                        _watched.Update(patch.Pattern, patch.Label, patch.Color, patch.Enabled, patch.Size);
                        WriteJson(ctx, new { ok = true });
                    }
                    else WriteJson(ctx, new { error = "bad json" }, 400);
                }
                else if (method == "DELETE")
                {
                    var pattern = q["pattern"];
                    if (!string.IsNullOrEmpty(pattern))
                    {
                        _watched.Remove(pattern);
                        WriteJson(ctx, new { ok = true });
                    }
                    else WriteJson(ctx, new { error = "missing pattern" }, 400);
                }
                break;
            }

            case "/api/settings":
            {
                if (method == "GET")
                    TryWrite(ctx, 200, "application/json", _settings.ToJsonSnapshot());
                else if (method == "POST")
                {
                    var body = ReadBody(ctx);
                    var patch = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(body);
                    if (patch != null) ApplySettings(patch);
                    TryWrite(ctx, 200, "application/json", _settings.ToJsonSnapshot());
                }
                break;
            }

            case "/api/settings/reset":
            {
                if (method != "POST") { WriteJson(ctx, new { error = "POST required" }, 405); break; }
                _settings.ResetToDefaults();
                _settings.Save();
                TryWrite(ctx, 200, "application/json", _settings.ToJsonSnapshot());
                break;
            }

            case "/api/watched/export":
            {
                var json = JsonSerializer.Serialize(_watched.All.Values.ToList(), Json);
                ctx.Response.AddHeader("Content-Disposition", "attachment; filename=watched_entities.json");
                TryWrite(ctx, 200, "application/json", json);
                break;
            }

            case "/api/watched/import":
            {
                if (method == "POST")
                {
                    var body = ReadBody(ctx);
                    try
                    {
                        var list = JsonSerializer.Deserialize<List<WatchedEntry>>(body, Json);
                        var added = 0;
                        if (list != null)
                        {
                            foreach (var e in list)
                            {
                                if (!string.IsNullOrEmpty(e.Pattern))
                                {
                                    _watched.Add(e.Pattern, e.Label ?? e.Pattern.Split('/')[^1], e.Color ?? "#ff5555");
                                    added++;
                                }
                            }
                        }
                        WriteJson(ctx, new { ok = true, imported = added, total = _watched.All.Count });
                    }
                    catch (Exception ex) { WriteJson(ctx, new { error = ex.Message }, 400); }
                }
                break;
            }

            case "/api/pathing":
            {
                if (method == "GET")
                    WriteJson(ctx, new { targets = _pathing.All, current = _pathing.CurrentIndex });
                else if (method == "POST")
                {
                    var body = ReadBody(ctx);
                    var entry = JsonSerializer.Deserialize<PathingEntry>(body, Json);
                    if (entry != null) { _pathing.Add(entry.Pattern, entry.Label); WriteJson(ctx, new { ok = true }); }
                    else WriteJson(ctx, new { error = "bad json" }, 400);
                }
                else if (method == "PUT")
                {
                    var body = ReadBody(ctx);
                    var entry = JsonSerializer.Deserialize<PathingEntry>(body, Json);
                    if (entry != null) { _pathing.Update(entry.Pattern, entry.Label, entry.Enabled); WriteJson(ctx, new { ok = true }); }
                    else WriteJson(ctx, new { error = "bad json" }, 400);
                }
                else if (method == "DELETE")
                {
                    var pattern = q["pattern"];
                    if (!string.IsNullOrEmpty(pattern)) { _pathing.Remove(pattern); WriteJson(ctx, new { ok = true }); }
                    else WriteJson(ctx, new { error = "missing pattern" }, 400);
                }
                break;
            }

            case "/api/pathing/cycle":
            {
                var next = _pathing.CycleNext();
                WriteJson(ctx, new { ok = true, current = next?.Pattern, label = next?.Label });
                break;
            }

            case "/api/rules":
            {
                if (method == "GET")
                    WriteJson(ctx, new { enabled = _autoRules.Enabled, rules = _autoRules.Rules });
                else if (method == "POST")
                {
                    var body = ReadBody(ctx);
                    var rule = JsonSerializer.Deserialize<AutoRule>(body, Json);
                    if (rule != null) { _autoRules.Add(rule); WriteJson(ctx, new { ok = true }); }
                    else WriteJson(ctx, new { error = "bad json" }, 400);
                }
                else if (method == "PUT")
                {
                    var body = ReadBody(ctx);
                    var data = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(body);
                    if (data != null && data.TryGetValue("index", out var idxEl))
                    {
                        var idx = idxEl.GetInt32();
                        if (data.TryGetValue("enabled", out var enEl))
                            _autoRules.Enabled = enEl.GetBoolean();
                        if (data.TryGetValue("rule", out var ruleEl))
                        {
                            var rule = JsonSerializer.Deserialize<AutoRule>(ruleEl.GetRawText(), Json);
                            if (rule != null) _autoRules.Update(idx, rule);
                        }
                        WriteJson(ctx, new { ok = true });
                    }
                    else WriteJson(ctx, new { error = "missing index" }, 400);
                }
                else if (method == "DELETE")
                {
                    var idxStr = q["index"];
                    if (int.TryParse(idxStr, out var idx)) { _autoRules.Remove(idx); WriteJson(ctx, new { ok = true }); }
                    else WriteJson(ctx, new { error = "missing index" }, 400);
                }
                break;
            }

            case "/api/rules/toggle":
            {
                _autoRules.Enabled = !_autoRules.Enabled;
                WriteJson(ctx, new { enabled = _autoRules.Enabled });
                break;
            }

            case "/api/database":
            {
                var richFlag = q["rich"];
                if (string.Equals(richFlag, "1", StringComparison.Ordinal)
                    || string.Equals(richFlag, "true", StringComparison.OrdinalIgnoreCase))
                    TryWrite(ctx, 200, "application/json", LoadRichEntityDatabaseJson());
                else
                    WriteJson(ctx, LoadEntityDatabase());
                break;
            }

            case "/api/scripts":
            {
                if (_scripts == null) { WriteJson(ctx, new { error = "scripts unavailable" }, 503); break; }
                WriteJson(ctx, new { scripts = _scripts.Storage.List(), status = _scripts.GetStatus() });
                break;
            }

            case "/api/scripts/file":
            {
                if (_scripts == null) { WriteJson(ctx, new { error = "scripts unavailable" }, 503); break; }
                if (method == "GET")
                {
                    var name = q["name"];
                    if (string.IsNullOrEmpty(name)) { WriteJson(ctx, new { error = "missing name" }, 400); break; }
                    var code = _scripts.Storage.Read(name);
                    if (code == null) { WriteJson(ctx, new { error = "not found" }, 404); break; }
                    WriteJson(ctx, new { name, code });
                }
                else if (method == "POST")
                {
                    var body = ReadBody(ctx);
                    var doc = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(body);
                    if (doc == null || !doc.TryGetValue("name", out var nEl)) { WriteJson(ctx, new { error = "missing name" }, 400); break; }
                    var name = nEl.GetString() ?? "";
                    var code = doc.TryGetValue("code", out var cEl) ? cEl.GetString() ?? "" : "";
                    var savedName = _scripts.Storage.Save(name, code);
                    WriteJson(ctx, new { ok = true, name = savedName });
                }
                else if (method == "DELETE")
                {
                    var name = q["name"];
                    if (string.IsNullOrEmpty(name)) { WriteJson(ctx, new { error = "missing name" }, 400); break; }
                    var ok = _scripts.Storage.Delete(name);
                    WriteJson(ctx, new { ok });
                }
                break;
            }

            case "/api/scripts/run":
            {
                if (_scripts == null) { WriteJson(ctx, new { error = "scripts unavailable" }, 503); break; }
                if (method != "POST") { WriteJson(ctx, new { error = "POST required" }, 405); break; }
                var body = ReadBody(ctx);
                var doc = string.IsNullOrWhiteSpace(body) ? null : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(body);
                var dryRun = doc != null && doc.TryGetValue("dryRun", out var drEl) && drEl.ValueKind == JsonValueKind.True;
                var debugMode = doc != null && doc.TryGetValue("debugMode", out var dbEl) && dbEl.ValueKind == JsonValueKind.True;
                var pauseOnEntry = doc != null && doc.TryGetValue("pauseOnEntry", out var peEl) && peEl.ValueKind == JsonValueKind.True;
                var name = doc != null && doc.TryGetValue("name", out var nEl) ? nEl.GetString() : null;
                var code = doc != null && doc.TryGetValue("code", out var cEl) ? cEl.GetString() : null;
                int[]? breakpoints = null;
                if (doc != null && doc.TryGetValue("breakpoints", out var bpEl) && bpEl.ValueKind == JsonValueKind.Array)
                    breakpoints = bpEl.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number).Select(x => x.GetInt32()).ToArray();
                bool ok;
                if (!string.IsNullOrEmpty(code))
                    ok = _scripts.RunCode(code, string.IsNullOrEmpty(name) ? "<inline>" : name, dryRun, debugMode, breakpoints, pauseOnEntry);
                else if (!string.IsNullOrEmpty(name))
                    ok = _scripts.RunFile(name, dryRun, debugMode, breakpoints, pauseOnEntry);
                else
                { WriteJson(ctx, new { error = "missing name or code" }, 400); break; }
                WriteJson(ctx, new { ok, status = _scripts.GetStatus() }, ok ? 200 : 404);
                break;
            }

            case "/api/scripts/stop":
            {
                if (_scripts == null) { WriteJson(ctx, new { error = "scripts unavailable" }, 503); break; }
                _scripts.Stop();
                WriteJson(ctx, new { ok = true, status = _scripts.GetStatus() });
                break;
            }

            case "/api/scripts/debug/breakpoints":
            {
                if (_scripts == null) { WriteJson(ctx, new { error = "scripts unavailable" }, 503); break; }
                var body = ReadBody(ctx);
                var doc = string.IsNullOrWhiteSpace(body) ? null : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(body);
                var bps = doc != null && doc.TryGetValue("breakpoints", out var bpEl) && bpEl.ValueKind == JsonValueKind.Array
                    ? bpEl.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number).Select(x => x.GetInt32()).ToArray()
                    : Array.Empty<int>();
                _scripts.SetBreakpoints(bps);
                WriteJson(ctx, new { ok = true, breakpoints = _scripts.GetStatus().Breakpoints });
                break;
            }

            case "/api/scripts/debug/pause":
            {
                if (_scripts == null) { WriteJson(ctx, new { error = "scripts unavailable" }, 503); break; }
                _scripts.Pause();
                WriteJson(ctx, new { ok = true, status = _scripts.GetStatus() });
                break;
            }

            case "/api/scripts/debug/continue":
            {
                if (_scripts == null) { WriteJson(ctx, new { error = "scripts unavailable" }, 503); break; }
                _scripts.Continue();
                WriteJson(ctx, new { ok = true, status = _scripts.GetStatus() });
                break;
            }

            case "/api/scripts/debug/step-over":
            {
                if (_scripts == null) { WriteJson(ctx, new { error = "scripts unavailable" }, 503); break; }
                _scripts.StepOver();
                WriteJson(ctx, new { ok = true, status = _scripts.GetStatus() });
                break;
            }

            case "/api/scripts/debug/step-into":
            {
                if (_scripts == null) { WriteJson(ctx, new { error = "scripts unavailable" }, 503); break; }
                _scripts.StepInto();
                WriteJson(ctx, new { ok = true, status = _scripts.GetStatus() });
                break;
            }

            case "/api/scripts/debug/step-out":
            {
                if (_scripts == null) { WriteJson(ctx, new { error = "scripts unavailable" }, 503); break; }
                _scripts.StepOut();
                WriteJson(ctx, new { ok = true, status = _scripts.GetStatus() });
                break;
            }

            case "/api/scripts/validate":
            {
                var body = ReadBody(ctx);
                var doc = string.IsNullOrWhiteSpace(body) ? null : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(body);
                var code = doc != null && doc.TryGetValue("code", out var cEl) ? cEl.GetString() ?? "" : "";
                WriteJson(ctx, ScriptEngine.ValidateSyntax(code));
                break;
            }

            case "/api/scripts/eval":
            {
                if (_scripts == null) { WriteJson(ctx, new { error = "scripts unavailable" }, 503); break; }
                var body = ReadBody(ctx);
                var doc = string.IsNullOrWhiteSpace(body) ? null : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(body);
                var expr = doc != null && doc.TryGetValue("expression", out var eEl) ? eEl.GetString() ?? "" : "";
                var allowInput = doc != null && doc.TryGetValue("allowInput", out var aiEl) && aiEl.ValueKind == JsonValueKind.True;
                WriteJson(ctx, _scripts.Evaluate(expr, allowInput));
                break;
            }

            case "/api/scripts/status":
            {
                if (_scripts == null) { WriteJson(ctx, new { error = "scripts unavailable" }, 503); break; }
                WriteJson(ctx, _scripts.GetStatus());
                break;
            }

            case "/api/scripts/sessions":
            {
                if (_scripts == null) { WriteJson(ctx, new { error = "scripts unavailable" }, 503); break; }
                WriteJson(ctx, new
                {
                    sessions = _scripts.GetRecentSessions(),
                    dryRunActions = _scripts.GetLastDryRunActions(),
                });
                break;
            }

            case "/api/scripts/logs/clear":
            {
                if (_scripts == null) { WriteJson(ctx, new { error = "scripts unavailable" }, 503); break; }
                _scripts.ClearLogs();
                WriteJson(ctx, new { ok = true });
                break;
            }

            case "/api/strategy/status":
            {
                if (_strategy == null) { WriteJson(ctx, new { error = "strategy unavailable" }, 503); break; }
                WriteJson(ctx, _strategy.GetStatus());
                break;
            }

            case "/api/strategy/traces":
            {
                if (_strategy == null) { WriteJson(ctx, new { error = "strategy unavailable" }, 503); break; }
                var limit = int.TryParse(q["limit"], out var parsedLimit) ? Math.Clamp(parsedLimit, 1, 300) : 100;
                WriteJson(ctx, new { traces = _strategy.Traces.GetRecent(limit) });
                break;
            }

            case "/api/strategy/start":
            {
                if (_strategy == null) { WriteJson(ctx, new { error = "strategy unavailable" }, 503); break; }
                if (method != "POST") { WriteJson(ctx, new { error = "POST required" }, 405); break; }
                var body = ReadBody(ctx);
                var doc = string.IsNullOrWhiteSpace(body) ? null : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(body);
                var tickIntervalMs = doc != null && doc.TryGetValue("tickIntervalMs", out var tiEl) && tiEl.ValueKind == JsonValueKind.Number
                    ? Math.Clamp(tiEl.GetInt32(), 10, 5000)
                    : 100;
                _strategy.Start(tickIntervalMs);
                WriteJson(ctx, new { ok = true, status = _strategy.GetStatus() });
                break;
            }

            case "/api/strategy/stop":
            {
                if (_strategy == null) { WriteJson(ctx, new { error = "strategy unavailable" }, 503); break; }
                if (method != "POST") { WriteJson(ctx, new { error = "POST required" }, 405); break; }
                _strategy.Stop();
                WriteJson(ctx, new { ok = true, status = _strategy.GetStatus() });
                break;
            }

            case "/api/sim/run":
            {
                if (method != "POST") { WriteJson(ctx, new { error = "POST required" }, 405); break; }
                var body = ReadBody(ctx);
                var doc = string.IsNullOrWhiteSpace(body) ? null : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(body);
                var scenarioName = doc != null && doc.TryGetValue("scenario", out var scEl) && scEl.ValueKind == JsonValueKind.String
                    ? scEl.GetString()
                    : null;
                var scriptName = doc != null && doc.TryGetValue("scriptName", out var snEl) && snEl.ValueKind == JsonValueKind.String
                    ? snEl.GetString()
                    : null;
                var code = doc != null && doc.TryGetValue("code", out var cEl) && cEl.ValueKind == JsonValueKind.String
                    ? cEl.GetString()
                    : null;
                var maxTicks = doc != null && doc.TryGetValue("maxTicks", out var mtEl) && mtEl.ValueKind == JsonValueKind.Number
                    ? Math.Clamp(mtEl.GetInt32(), 1, 500)
                    : 120;

                var spec = (scenarioName ?? "").Trim().ToLowerInvariant() switch
                {
                    "multiphaseboss" => SimScenarios.MultiPhaseBoss(),
                    "narrowcorridormaze" => SimScenarios.NarrowCorridorMaze(),
                    "highdpitowndialog" => SimScenarios.HighDpiTownDialog(),
                    _ => SimScenarios.ClearfellCampaign(),
                };

                var tempDir = Path.Combine(Path.GetTempPath(), "poe2radar_sim_" + Guid.NewGuid().ToString("N")[..8]);
                Directory.CreateDirectory(tempDir);
                try
                {
                    var storage = new ScriptStorage(tempDir);
                    var sim = new OfflineSimulatorRuntime(spec);
                    if (!string.IsNullOrWhiteSpace(code) || !string.IsNullOrWhiteSpace(scriptName))
                    {
                        var scriptCode = !string.IsNullOrWhiteSpace(code)
                            ? code
                            : _scripts?.Storage.Read(scriptName!) ?? storage.Read(scriptName!);
                        if (scriptCode == null)
                        {
                            WriteJson(ctx, new { ok = false, error = $"script not found: {scriptName}" }, 404);
                            break;
                        }

                        using var tempEngine = new ScriptEngine(sim, storage);
                        var label = !string.IsNullOrWhiteSpace(scriptName) ? scriptName! : "<sim-inline>";
                        var started = tempEngine.RunCode(scriptCode, label, dryRun: false);
                        var finished = started && tempEngine.WaitForExit(5000);
                        if (!finished) tempEngine.Stop();
                        var status = tempEngine.GetStatus();
                        var ok = started && finished && status.LastError == null;
                        WriteJson(ctx, new
                        {
                            ok,
                            mode = "script",
                            scenario = spec.Name,
                            metrics = sim.GetMetrics(),
                            status,
                        });
                    }
                    else
                    {
                        using var simRunner = new StrategyRunner(
                            sim,
                            storage,
                            new CampaignProfileMode(CampaignProfile.CreateDefaultClearfell()),
                            new DefaultArpgCombatRoutine());
                        simRunner.RunTicks(maxTicks);
                        WriteJson(ctx, new
                        {
                            ok = true,
                            mode = "strategy",
                            scenario = spec.Name,
                            metrics = sim.GetMetrics(),
                            status = simRunner.GetStatus(),
                            traces = simRunner.Traces.GetRecent(50),
                        });
                    }
                }
                finally
                {
                    try { Directory.Delete(tempDir, true); } catch { }
                }
                break;
            }

            default:
                WriteJson(ctx, new { error = "not found", path }, 404);
                break;
        }
    }

    private bool TryHandleBuildEndpoint(HttpListenerContext ctx, string path, string method, NameValueCollection q)
    {
        switch (path)
        {
            case "/api/build/profiles":
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "GET required" }, 405);
                    return true;
                }

                var profiles = _buildRegistry.ListProfiles().Select(p => new
                {
                    id = p.Id,
                    name = p.Name,
                    nameZh = p.NameZh,
                    gameVersion = p.GameVersion,
                    className = p.ClassName,
                    classNameZh = p.ClassNameZh,
                    ascendancy = p.Ascendancy,
                    ascendancyZh = p.AscendancyZh,
                    archetypeTags = p.ArchetypeTags,
                    primaryWeaponTypes = p.PrimaryWeaponTypes,
                    stageCount = p.Stages.Count,
                    gemCount = p.Gems.Count,
                    nodeCount = p.PassiveTree.Nodes.Count,
                    treeVerified = p.PassiveTree.TreeVerified,
                }).ToList();

                WriteBuildJson(ctx, profiles);
                return true;
            }

            case "/api/build/profile":
            {
                if (string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    var id = q["id"];
                    var profile = string.IsNullOrWhiteSpace(id) ? null : _buildRegistry.GetProfile(id.Trim());
                    if (profile is null)
                    {
                        WriteBuildJson(ctx, new { error = "profile not found" }, 404);
                        return true;
                    }

                    WriteBuildJson(ctx, profile);
                    return true;
                }

                if (string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    var persist = true;
                    var persistParam = q["persist"];
                    if (!string.IsNullOrWhiteSpace(persistParam))
                    {
                        if (bool.TryParse(persistParam, out var parsedPersist))
                            persist = parsedPersist;
                        else if (string.Equals(persistParam, "0", StringComparison.Ordinal))
                            persist = false;
                    }

                    var body = ReadBody(ctx);
                    if (string.IsNullOrWhiteSpace(body))
                    {
                        WriteBuildJson(ctx, new { ok = false, errors = new[] { "Request body is empty." } }, 400);
                        return true;
                    }

                    BuildProfile? profile;
                    try
                    {
                        profile = JsonSerializer.Deserialize<BuildProfile>(body, BuildJson);
                    }
                    catch (JsonException ex)
                    {
                        WriteBuildJson(ctx, new { ok = false, errors = new[] { $"Invalid JSON: {ex.Message}" } }, 400);
                        return true;
                    }

                    if (profile is null)
                    {
                        WriteBuildJson(ctx, new { ok = false, errors = new[] { "Profile JSON deserialized to null." } }, 400);
                        return true;
                    }

                    var errors = BuildProfileRegistry.ValidateProfile(profile);
                    if (errors.Count > 0)
                    {
                        WriteBuildJson(ctx, new { ok = false, errors }, 400);
                        return true;
                    }

                    var saved = _buildRegistry.RegisterOrSaveProfile(profile, persist);
                    WriteBuildJson(ctx, new { ok = true, id = saved.Id, profile = saved });
                    return true;
                }

                WriteBuildJson(ctx, new { error = "GET or POST required" }, 405);
                return true;
            }

            case "/api/build/demo-character":
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "GET required" }, 405);
                    return true;
                }

                var profileId = FirstNonEmptyOrDefault("deadeye_leveling", q["profileId"]);
                var profile = _buildRegistry.GetProfile(profileId);
                if (profile is null)
                {
                    WriteBuildJson(ctx, new { error = "profile not found" }, 404);
                    return true;
                }

                var scenario = q["scenario"]?.Trim();
                var level = int.TryParse(q["level"], out var parsedLevel) ? parsedLevel : 5;
                var goal = Enum.TryParse<BuildGoal>(q["goal"], ignoreCase: true, out var parsedGoal)
                    ? parsedGoal
                    : BuildGoal.Clear;

                CharacterState character;
                if (!string.IsNullOrWhiteSpace(scenario)
                    && profile.Id.Equals("deadeye_leveling", StringComparison.OrdinalIgnoreCase)
                    && (scenario.Equals("act1_starter", StringComparison.OrdinalIgnoreCase)
                        || scenario.Equals("act2_midgame", StringComparison.OrdinalIgnoreCase)
                        || scenario.Equals("act5_endgame_prep", StringComparison.OrdinalIgnoreCase)))
                {
                    character = SimulatedCharacterFactory.CreateDeadeyeScenario(profile, scenario);
                }
                else
                {
                    character = SimulatedCharacterFactory.CreateForProfile(profile, level, goal);
                }

                WriteBuildJson(ctx, character);
                return true;
            }

            case "/api/build/import":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }

                var body = ReadBody(ctx);
                if (string.IsNullOrWhiteSpace(body))
                {
                    WriteBuildJson(ctx, new { ok = false, error = "Request body is empty." }, 400);
                    return true;
                }

                string? wrapperProfileId = null;
                string? innerProfileId = null;
                string rawJson;

                try
                {
                    using var doc = JsonDocument.Parse(body, new JsonDocumentOptions
                    {
                        AllowTrailingCommas = true,
                        CommentHandling = JsonCommentHandling.Skip
                    });

                    var root = doc.RootElement;
                    if (root.ValueKind != JsonValueKind.Object)
                    {
                        WriteBuildJson(ctx, new { ok = false, error = "Import payload must be a JSON object." }, 400);
                        return true;
                    }

                    if (TryGetJsonPropertyIgnoreCase(root, "json", out var jsonEl))
                    {
                        if (jsonEl.ValueKind == JsonValueKind.String)
                        {
                            rawJson = jsonEl.GetString() ?? "";
                        }
                        else if (jsonEl.ValueKind == JsonValueKind.Object)
                        {
                            rawJson = jsonEl.GetRawText();
                        }
                        else
                        {
                            WriteBuildJson(ctx, new { ok = false, error = "Field 'json' must be a JSON string or object." }, 400);
                            return true;
                        }

                        if (TryGetJsonPropertyIgnoreCase(root, "profileId", out var pidEl) && pidEl.ValueKind == JsonValueKind.String)
                            wrapperProfileId = pidEl.GetString();

                        innerProfileId = TryPeekProfileId(rawJson);
                    }
                    else
                    {
                        rawJson = body;
                        if (TryGetJsonPropertyIgnoreCase(root, "profileId", out var pidEl) && pidEl.ValueKind == JsonValueKind.String)
                            innerProfileId = pidEl.GetString();
                    }
                }
                catch (JsonException ex)
                {
                    WriteBuildJson(ctx, new { ok = false, error = ex.Message }, 400);
                    return true;
                }

                var resolvedProfileId = FirstNonEmptyOrDefault("deadeye_leveling", wrapperProfileId, q["profileId"], innerProfileId);
                var profile = _buildRegistry.GetProfile(resolvedProfileId);
                if (profile is null)
                {
                    WriteBuildJson(ctx, new { ok = false, error = $"profile not found: {resolvedProfileId}" }, 404);
                    return true;
                }

                CharacterState character;
                try
                {
                    character = BuildSerialization.ImportCharacterJson(rawJson, profile);
                }
                catch (Exception ex) when (ex is ArgumentException or JsonException)
                {
                    WriteBuildJson(ctx, new { ok = false, error = ex.Message }, 400);
                    return true;
                }

                var plan = _buildAdvisor.Evaluate(profile, character);
                WriteBuildJson(ctx, new { ok = true, profileId = profile.Id, character, plan });
                return true;
            }

            case "/api/build/evaluate":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }

                var body = ReadBody(ctx);
                if (string.IsNullOrWhiteSpace(body))
                {
                    WriteBuildJson(ctx, new { error = "Request body is empty." }, 400);
                    return true;
                }

                BuildEvaluateRequest? req;
                try
                {
                    req = JsonSerializer.Deserialize<BuildEvaluateRequest>(body, BuildJson);
                }
                catch (JsonException ex)
                {
                    WriteBuildJson(ctx, new { error = $"Invalid JSON: {ex.Message}" }, 400);
                    return true;
                }

                if (req?.Character is null)
                {
                    WriteBuildJson(ctx, new { error = "character is required" }, 400);
                    return true;
                }

                var profileId = FirstNonEmptyOrDefault("deadeye_leveling", req.ProfileId, q["profileId"], req.Character.ProfileId);
                var profile = _buildRegistry.GetProfile(profileId);
                if (profile is null)
                {
                    WriteBuildJson(ctx, new { error = "profile not found" }, 404);
                    return true;
                }

                var plan = _buildAdvisor.Evaluate(profile, req.Character.Clone(), req.PreviousPlan);
                WriteBuildJson(ctx, plan);
                return true;
            }

            case "/api/build/passive/simulate":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }

                var body = ReadBody(ctx);
                if (string.IsNullOrWhiteSpace(body))
                {
                    WriteBuildJson(ctx, new { error = "Request body is empty." }, 400);
                    return true;
                }

                BuildPassiveSimulateRequest? payload;
                try
                {
                    payload = JsonSerializer.Deserialize<BuildPassiveSimulateRequest>(body, BuildJson);
                }
                catch (JsonException ex)
                {
                    WriteBuildJson(ctx, new { error = $"Invalid JSON: {ex.Message}" }, 400);
                    return true;
                }

                if (payload?.Character is null)
                {
                    WriteBuildJson(ctx, new { error = "character is required" }, 400);
                    return true;
                }

                var profileId = FirstNonEmptyOrDefault("deadeye_leveling", payload.ProfileId, q["profileId"], payload.Character.ProfileId);
                var profile = _buildRegistry.GetProfile(profileId);
                if (profile is null)
                {
                    WriteBuildJson(ctx, new { error = "profile not found" }, 404);
                    return true;
                }

                var rawReq = payload.Request;
                var simRequest = rawReq is null
                    ? new PassiveSimulationRequest()
                    : new PassiveSimulationRequest
                    {
                        AddNodeIds = rawReq.AddNodeIds ?? [],
                        RemoveNodeIds = rawReq.RemoveNodeIds ?? [],
                        AttributeChoiceOverrides = rawReq.AttributeChoiceOverrides is null
                            ? new Dictionary<string, AttributeKind>(StringComparer.OrdinalIgnoreCase)
                            : new Dictionary<string, AttributeKind>(rawReq.AttributeChoiceOverrides, StringComparer.OrdinalIgnoreCase),
                        IgnoreGoldCost = rawReq.IgnoreGoldCost,
                    };

                var result = PassiveTreeEngine.Simulate(profile, payload.Character.Clone(), simRequest);
                WriteBuildJson(ctx, result);
                return true;
            }

            case "/api/build/equipment/compare":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }

                var body = ReadBody(ctx);
                if (string.IsNullOrWhiteSpace(body))
                {
                    WriteBuildJson(ctx, new { error = "Request body is empty." }, 400);
                    return true;
                }

                BuildEquipmentCompareRequest? payload;
                try
                {
                    payload = JsonSerializer.Deserialize<BuildEquipmentCompareRequest>(body, BuildJson);
                }
                catch (JsonException ex)
                {
                    WriteBuildJson(ctx, new { error = $"Invalid JSON: {ex.Message}" }, 400);
                    return true;
                }

                if (payload?.Character is null)
                {
                    WriteBuildJson(ctx, new { error = "character is required" }, 400);
                    return true;
                }

                if (payload.Candidate is null)
                {
                    WriteBuildJson(ctx, new { error = "candidate is required" }, 400);
                    return true;
                }

                var profileId = FirstNonEmptyOrDefault("deadeye_leveling", payload.ProfileId, q["profileId"], payload.Character.ProfileId);
                var profile = _buildRegistry.GetProfile(profileId);
                if (profile is null)
                {
                    WriteBuildJson(ctx, new { error = "profile not found" }, 404);
                    return true;
                }

                var comparison = EquipmentEvaluator.CompareSwap(profile, payload.Character.Clone(), payload.Candidate);
                WriteBuildJson(ctx, comparison);
                return true;
            }

            default:
                return false;
        }
    }

    private sealed class BuildEvaluateRequest
    {
        public string? ProfileId { get; set; }
        public CharacterState? Character { get; set; }
        public BuildAdjustmentPlan? PreviousPlan { get; set; }
    }

    private sealed class BuildPassiveSimulateRequest
    {
        public string? ProfileId { get; set; }
        public CharacterState? Character { get; set; }
        public PassiveSimulationRequest? Request { get; set; }
    }

    private sealed class BuildEquipmentCompareRequest
    {
        public string? ProfileId { get; set; }
        public CharacterState? Character { get; set; }
        public EquipmentItem? Candidate { get; set; }
    }

    private sealed record CachedCompressedPayload(byte[] Raw, byte[] Gzip);

    private static CachedCompressedPayload? _pixiJsCache;
    private static readonly object _pixiLock = new();

    private bool TryHandleTreeEndpoint(HttpListenerContext ctx, string path, string method, NameValueCollection q)
    {
        switch (path)
        {
            case "/api/tree/versions":
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "GET required" }, 405);
                    return true;
                }

                WriteBuildJson(ctx, new
                {
                    defaultVersion = _treeRepo.GetDefaultVersion(),
                    versions = _treeRepo.ListVersions()
                });
                return true;
            }

            case "/api/tree/data":
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "GET required" }, 405);
                    return true;
                }

                if (!TryGetTree(ctx, q["version"], out var tree))
                    return true;

                var cacheKey = $"{tree.VersionInfo.Version}|{tree.VersionInfo.DataSha256}";
                var payload = _treeDataCache.GetOrAdd(cacheKey, _ => BuildTreeDataPayload(tree));
                var useGzip = ClientAcceptsGzip(ctx);
                TryWriteBytes(
                    ctx,
                    200,
                    "application/json; charset=utf-8",
                    useGzip ? payload.Gzip : payload.Raw,
                    gzipEncoded: useGzip,
                    cacheControl: "public, max-age=300");
                return true;
            }

            case "/api/tree/preset":
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "GET required" }, 405);
                    return true;
                }

                var id = q["id"]?.Trim();
                if (!string.IsNullOrEmpty(id)
                    && !string.Equals(id, "deadeye_leveling", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { ok = false, error = $"Unknown preset '{id}'." }, 404);
                    return true;
                }

                if (!TryGetTree(ctx, q["version"], out var tree))
                    return true;

                var build = PassiveTreeSimulator.CreateDeadeyeLevelingPreset(tree);
                var report = PassiveTreeStatAggregator.Evaluate(tree, build);
                WriteBuildJson(ctx, new { ok = true, build, report });
                return true;
            }

            case "/api/tree/path":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }

                if (!TryDeserializeTreeRequest<TreePathRequest>(ctx, out var req))
                    return true;

                if (req.Build is null || string.IsNullOrWhiteSpace(req.TargetNodeId))
                {
                    WriteBuildJson(ctx, new { error = "build and targetNodeId are required" }, 400);
                    return true;
                }

                var version = FirstNonEmptyOrDefault("", req.Version, q["version"], req.Build.TreeVersion);
                if (!TryGetTree(ctx, version, out var tree))
                    return true;

                var preview = PassiveTreeSimulator.FindShortestPath(tree, req.Build, req.TargetNodeId, req.Layer);
                WriteBuildJson(ctx, preview);
                return true;
            }

            case "/api/tree/allocate":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }

                if (!TryDeserializeTreeRequest<TreeAllocateRequest>(ctx, out var req))
                    return true;

                if (req.Build is null || string.IsNullOrWhiteSpace(req.TargetNodeId))
                {
                    WriteBuildJson(ctx, new { error = "build and targetNodeId are required" }, 400);
                    return true;
                }

                var version = FirstNonEmptyOrDefault("", req.Version, q["version"], req.Build.TreeVersion);
                if (!TryGetTree(ctx, version, out var tree))
                    return true;

                var result = PassiveTreeSimulator.Allocate(tree, req.Build, req.TargetNodeId, req.Layer, req.DefaultAttribute);
                var report = PassiveTreeStatAggregator.Evaluate(tree, result.Build);
                WriteBuildJson(ctx, new { result, report });
                return true;
            }

            case "/api/tree/deallocate":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }

                if (!TryDeserializeTreeRequest<TreeDeallocateRequest>(ctx, out var req))
                    return true;

                if (req.Build is null || string.IsNullOrWhiteSpace(req.NodeId))
                {
                    WriteBuildJson(ctx, new { error = "build and nodeId are required" }, 400);
                    return true;
                }

                var version = FirstNonEmptyOrDefault("", req.Version, q["version"], req.Build.TreeVersion);
                if (!TryGetTree(ctx, version, out var tree))
                    return true;

                var result = PassiveTreeSimulator.Deallocate(tree, req.Build, req.NodeId, req.Cascade);
                var report = PassiveTreeStatAggregator.Evaluate(tree, result.Build);
                WriteBuildJson(ctx, new { result, report });
                return true;
            }

            case "/api/tree/evaluate":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }

                if (!TryDeserializeTreeRequest<TreeEvaluateRequest>(ctx, out var req))
                    return true;

                if (req.Build is null)
                {
                    WriteBuildJson(ctx, new { error = "build is required" }, 400);
                    return true;
                }

                var version = FirstNonEmptyOrDefault("", req.Version, q["version"], req.Build.TreeVersion);
                if (!TryGetTree(ctx, version, out var tree))
                    return true;

                var report = PassiveTreeStatAggregator.Evaluate(tree, req.Build);
                WriteBuildJson(ctx, report);
                return true;
            }

            case "/api/tree/compare":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }

                if (!TryDeserializeTreeRequest<TreeCompareRequest>(ctx, out var req))
                    return true;

                if (req.BuildA is null || req.BuildB is null)
                {
                    WriteBuildJson(ctx, new { error = "buildA and buildB are required" }, 400);
                    return true;
                }

                var version = FirstNonEmptyOrDefault("", req.Version, q["version"], req.BuildA.TreeVersion, req.BuildB.TreeVersion);
                if (!TryGetTree(ctx, version, out var tree))
                    return true;

                var comparison = PassiveTreeSimulator.CompareBuilds(tree, req.BuildA, req.BuildB);
                WriteBuildJson(ctx, comparison);
                return true;
            }

            case "/api/tree/plan":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }

                if (!TryDeserializeTreeRequest<TreePlanRequest>(ctx, out var req))
                    return true;

                if (req.Build is null)
                {
                    WriteBuildJson(ctx, new { error = "build is required" }, 400);
                    return true;
                }

                var version = FirstNonEmptyOrDefault("", req.Version, q["version"], req.Build.TreeVersion);
                if (!TryGetTree(ctx, version, out var tree))
                    return true;

                var plan = PassiveTreeSimulator.PlanCandidateNodes(tree, req.Build, req.CandidateNodeIds ?? []);
                WriteBuildJson(ctx, plan);
                return true;
            }

            case "/api/tree/import":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }

                var body = ReadBody(ctx);
                if (string.IsNullOrWhiteSpace(body))
                {
                    WriteBuildJson(ctx, new { ok = false, error = "Request body is empty." }, 400);
                    return true;
                }

                var trimmed = body.Trim();
                string? wrapperVersion = null;
                string rawData;

                if (trimmed.StartsWith(PassiveTreeSerializer.ShareCodePrefix, StringComparison.OrdinalIgnoreCase))
                {
                    rawData = trimmed;
                }
                else
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(trimmed, new JsonDocumentOptions
                        {
                            AllowTrailingCommas = true,
                            CommentHandling = JsonCommentHandling.Skip
                        });

                        var root = doc.RootElement;
                        if (root.ValueKind == JsonValueKind.String)
                        {
                            rawData = root.GetString() ?? "";
                        }
                        else if (root.ValueKind == JsonValueKind.Object)
                        {
                            if (TryGetJsonPropertyIgnoreCase(root, "version", out var verEl) && verEl.ValueKind == JsonValueKind.String)
                                wrapperVersion = verEl.GetString();

                            if (TryGetJsonPropertyIgnoreCase(root, "data", out var dataEl))
                            {
                                if (dataEl.ValueKind == JsonValueKind.String)
                                {
                                    rawData = dataEl.GetString() ?? "";
                                }
                                else if (dataEl.ValueKind == JsonValueKind.Object)
                                {
                                    rawData = dataEl.GetRawText();
                                }
                                else
                                {
                                    WriteBuildJson(ctx, new { ok = false, error = "Field 'data' must be a share code string or JSON object." }, 400);
                                    return true;
                                }
                            }
                            else
                            {
                                rawData = trimmed;
                            }
                        }
                        else
                        {
                            WriteBuildJson(ctx, new { ok = false, error = "Import payload must be a share code or JSON object." }, 400);
                            return true;
                        }
                    }
                    catch (JsonException ex)
                    {
                        WriteBuildJson(ctx, new { ok = false, error = $"Invalid JSON: {ex.Message}" }, 400);
                        return true;
                    }
                }

                TreeBuildSnapshot build;
                try
                {
                    build = PassiveTreeSerializer.ImportShareCode(rawData);
                }
                catch (Exception ex) when (ex is FormatException or JsonException or ArgumentException)
                {
                    WriteBuildJson(ctx, new { ok = false, error = ex.Message }, 400);
                    return true;
                }

                var version = FirstNonEmptyOrDefault("", wrapperVersion, q["version"], build.TreeVersion);
                if (!TryGetTree(ctx, version, out var tree))
                    return true;

                var report = PassiveTreeStatAggregator.Evaluate(tree, build);
                WriteBuildJson(ctx, new { ok = true, build, report });
                return true;
            }

            case "/api/tree/export":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }

                var body = ReadBody(ctx);
                if (string.IsNullOrWhiteSpace(body))
                {
                    WriteBuildJson(ctx, new { ok = false, error = "Request body is empty." }, 400);
                    return true;
                }

                TreeBuildSnapshot? build;
                try
                {
                    var wrapped = JsonSerializer.Deserialize<TreeExportRequest>(body, BuildJson);
                    build = wrapped?.Build;
                    if (build is null)
                    {
                        using var doc = JsonDocument.Parse(body);
                        if (doc.RootElement.ValueKind == JsonValueKind.Object
                            && (TryGetJsonPropertyIgnoreCase(doc.RootElement, "allocatedNodeIds", out _)
                                || TryGetJsonPropertyIgnoreCase(doc.RootElement, "classIndex", out _)))
                        {
                            build = JsonSerializer.Deserialize<TreeBuildSnapshot>(body, BuildJson);
                        }
                    }
                }
                catch (JsonException ex)
                {
                    WriteBuildJson(ctx, new { ok = false, error = $"Invalid JSON: {ex.Message}" }, 400);
                    return true;
                }

                if (build is null)
                {
                    WriteBuildJson(ctx, new { ok = false, error = "build is required" }, 400);
                    return true;
                }

                WriteBuildJson(ctx, new
                {
                    ok = true,
                    shareCode = PassiveTreeSerializer.ExportShareCode(build),
                    json = PassiveTreeSerializer.ExportJson(build)
                });
                return true;
            }

            default:
                return false;
        }
    }

    private bool TryGetTree(HttpListenerContext ctx, string? version, [NotNullWhen(true)] out PassiveTreeData? tree)
    {
        try
        {
            tree = _treeRepo.GetTree(string.IsNullOrWhiteSpace(version) ? null : version);
            return true;
        }
        catch (KeyNotFoundException ex)
        {
            tree = null;
            WriteBuildJson(ctx, new { ok = false, error = ex.Message }, 404);
            return false;
        }
    }

    private static bool TryDeserializeTreeRequest<T>(HttpListenerContext ctx, [NotNullWhen(true)] out T? request) where T : class
    {
        var body = ReadBody(ctx);
        if (string.IsNullOrWhiteSpace(body))
        {
            request = null;
            WriteBuildJson(ctx, new { error = "Request body is empty." }, 400);
            return false;
        }

        try
        {
            request = JsonSerializer.Deserialize<T>(body, BuildJson);
        }
        catch (JsonException ex)
        {
            request = null;
            WriteBuildJson(ctx, new { error = $"Invalid JSON: {ex.Message}" }, 400);
            return false;
        }

        if (request is null)
        {
            WriteBuildJson(ctx, new { error = "Request JSON deserialized to null." }, 400);
            return false;
        }

        return true;
    }

    private static CachedCompressedPayload BuildTreeDataPayload(PassiveTreeData tree)
    {
        var payload = new
        {
            version = tree.VersionInfo,
            minX = tree.Constants.MinX,
            maxX = tree.Constants.MaxX,
            minY = tree.Constants.MinY,
            maxY = tree.Constants.MaxY,
            classes = tree.Classes,
            ascendancies = tree.Ascendancies,
            nodes = tree.Nodes.Values.Where(n => n.Kind != TreeNodeKind.Root).Select(n => new
            {
                id = n.Id,
                name = n.Name,
                nameZh = n.NameZh,
                kind = n.Kind,
                x = Math.Round(n.X, 2),
                y = Math.Round(n.Y, 2),
                groupId = n.GroupId,
                orbit = n.Orbit,
                orbitIndex = n.OrbitIndex,
                ascendancyId = n.AscendancyId,
                classStartIndices = n.ClassStartIndices,
                isNotable = n.IsNotable,
                isKeystone = n.IsKeystone,
                isJewelSocket = n.IsJewelSocket,
                isGenericAttribute = n.IsGenericAttribute,
                isAscendancyStart = n.IsAscendancyStart,
                isFree = n.IsFree,
                isMultipleChoiceVariant = n.IsMultipleChoiceVariant,
                variantEffects = n.VariantEffects,
                statsClean = n.Stats,
                statsZh = n.StatsZh,
                neighbors = n.NeighborIds
            }),
            connections = tree.Connections.Select(c => new
            {
                fromId = c.FromId,
                toId = c.ToId,
                isCurved = c.IsCurved,
                arcCenterX = Math.Round(c.ArcCenterX, 2),
                arcCenterY = Math.Round(c.ArcCenterY, 2),
                arcRadius = Math.Round(c.ArcRadius, 2),
                startAngle = Math.Round(c.StartAngle, 5),
                endAngle = Math.Round(c.EndAngle, 5),
                anticlockwise = c.Anticlockwise,
                isAscendancy = c.IsAscendancyConnection,
                isBridge = c.IsClassToAscendancyBridge
            })
        };

        var raw = JsonSerializer.SerializeToUtf8Bytes(payload, BuildJson);
        return new CachedCompressedPayload(raw, GzipCompress(raw));
    }

    private static void ServePixiJs(HttpListenerContext ctx)
    {
        var payload = LoadPixiJsPayload();
        if (payload is null)
        {
            WriteBuildJson(ctx, new { error = "pixi.min.js asset not found" }, 404);
            return;
        }

        var useGzip = ClientAcceptsGzip(ctx);
        TryWriteBytes(
            ctx,
            200,
            "application/javascript; charset=utf-8",
            useGzip ? payload.Gzip : payload.Raw,
            gzipEncoded: useGzip,
            cacheControl: "public, max-age=86400");
    }

    private static CachedCompressedPayload? LoadPixiJsPayload()
    {
        if (_pixiJsCache is not null)
            return _pixiJsCache;

        lock (_pixiLock)
        {
            if (_pixiJsCache is not null)
                return _pixiJsCache;

            var asm = Assembly.GetExecutingAssembly();
            var resName = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("pixi.min.js", StringComparison.OrdinalIgnoreCase));
            if (resName is null)
                return null;

            using var stream = asm.GetManifestResourceStream(resName);
            if (stream is null)
                return null;

            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            var raw = ms.ToArray();
            _pixiJsCache = new CachedCompressedPayload(raw, GzipCompress(raw));
            return _pixiJsCache;
        }
    }

    private static bool ClientAcceptsGzip(HttpListenerContext ctx)
    {
        var accept = ctx.Request.Headers["Accept-Encoding"];
        return !string.IsNullOrEmpty(accept)
            && accept.Contains("gzip", StringComparison.OrdinalIgnoreCase);
    }

    private static byte[] GzipCompress(byte[] raw)
    {
        using var ms = new MemoryStream();
        using (var gzip = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        {
            gzip.Write(raw, 0, raw.Length);
        }
        return ms.ToArray();
    }

    private sealed class TreePathRequest
    {
        public string? Version { get; set; }
        public TreeBuildSnapshot? Build { get; set; }
        public string? TargetNodeId { get; set; }
        public TreeAllocationLayer Layer { get; set; } = TreeAllocationLayer.Main;
    }

    private sealed class TreeAllocateRequest
    {
        public string? Version { get; set; }
        public TreeBuildSnapshot? Build { get; set; }
        public string? TargetNodeId { get; set; }
        public TreeAllocationLayer Layer { get; set; } = TreeAllocationLayer.Main;
        public string? DefaultAttribute { get; set; }
    }

    private sealed class TreeDeallocateRequest
    {
        public string? Version { get; set; }
        public TreeBuildSnapshot? Build { get; set; }
        public string? NodeId { get; set; }
        public bool Cascade { get; set; }
    }

    private sealed class TreeEvaluateRequest
    {
        public string? Version { get; set; }
        public TreeBuildSnapshot? Build { get; set; }
    }

    private sealed class TreeCompareRequest
    {
        public string? Version { get; set; }
        public TreeBuildSnapshot? BuildA { get; set; }
        public TreeBuildSnapshot? BuildB { get; set; }
    }

    private sealed class TreePlanRequest
    {
        public string? Version { get; set; }
        public TreeBuildSnapshot? Build { get; set; }
        public List<string>? CandidateNodeIds { get; set; }
    }

    private sealed class TreeExportRequest
    {
        public TreeBuildSnapshot? Build { get; set; }
    }

    private bool TryHandleModesEndpoint(HttpListenerContext ctx, string path, string method, NameValueCollection q)
    {
        switch (path)
        {
            case "/api/modes/catalog":
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "GET required" }, 405);
                    return true;
                }

                WriteBuildJson(ctx, new
                {
                    modes = ModeRegistry.All,
                    mechanics = MechanicRegistry.All,
                    campaignProfiles = ModeRegistry.CampaignProfiles,
                    buildProfiles = _buildRegistry.ListProfiles().Select(p => new
                    {
                        id = p.Id,
                        name = p.Name,
                        nameZh = p.NameZh,
                        className = p.ClassName,
                        classNameZh = p.ClassNameZh,
                        ascendancy = p.Ascendancy,
                        ascendancyZh = p.AscendancyZh
                    }),
                    scenarios = OfflineScenarioCatalog.All,
                    offlineOnly = true
                });
                return true;
            }

            case "/api/modes/profiles":
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "GET required" }, 405);
                    return true;
                }

                WriteBuildJson(ctx, new
                {
                    activeProfileId = _runProfileStore.GetActiveProfileId(),
                    profiles = _runProfileStore.List(),
                    corruptedFiles = _runProfileStore.GetCorruptedFiles()
                });
                return true;
            }

            case "/api/modes/profile":
            {
                if (string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    var id = q["id"];
                    var profile = string.IsNullOrWhiteSpace(id) ? null : _runProfileStore.Get(id.Trim());
                    if (profile is null)
                    {
                        WriteBuildJson(ctx, new { error = "profile not found" }, 404);
                        return true;
                    }

                    WriteBuildJson(ctx, profile);
                    return true;
                }

                if (string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    var createParam = q["create"];
                    var isCreate = !string.IsNullOrWhiteSpace(createParam)
                        && ((bool.TryParse(createParam, out var parsedCreate) && parsedCreate)
                            || string.Equals(createParam, "1", StringComparison.Ordinal));

                    var body = ReadBody(ctx);
                    if (string.IsNullOrWhiteSpace(body))
                    {
                        WriteBuildJson(ctx, new
                        {
                            ok = false,
                            errors = new[]
                            {
                                new FieldValidationError("profile", "empty_body", "Request body is empty.", "请求体不能为空。")
                            }
                        }, 400);
                        return true;
                    }

                    RunProfile? profile;
                    try
                    {
                        profile = JsonSerializer.Deserialize<RunProfile>(body, ModeJson.SerializerOptions);
                    }
                    catch (JsonException ex)
                    {
                        WriteBuildJson(ctx, new
                        {
                            ok = false,
                            errors = new[]
                            {
                                new FieldValidationError("profile", "invalid_json", $"Invalid JSON: {ex.Message}", $"无效的 JSON：{ex.Message}")
                            }
                        }, 400);
                        return true;
                    }

                    if (profile is null)
                    {
                        WriteBuildJson(ctx, new
                        {
                            ok = false,
                            errors = new[]
                            {
                                new FieldValidationError("profile", "null_profile", "Profile JSON deserialized to null.", "方案 JSON 解析为空。")
                            }
                        }, 400);
                        return true;
                    }

                    var (validation, saved) = _runProfileStore.CreateOrUpdate(profile, isCreate);
                    if (!validation.Valid || saved is null)
                    {
                        WriteBuildJson(ctx, new { ok = false, errors = validation.Errors }, 400);
                        return true;
                    }

                    WriteBuildJson(ctx, new
                    {
                        ok = true,
                        profile = saved,
                        activeProfileId = _runProfileStore.GetActiveProfileId()
                    });
                    return true;
                }

                if (string.Equals(method, "DELETE", StringComparison.OrdinalIgnoreCase))
                {
                    var id = q["id"];
                    if (string.IsNullOrWhiteSpace(id) || !_runProfileStore.Delete(id.Trim()))
                    {
                        WriteBuildJson(ctx, new { ok = false, error = "profile not found" }, 404);
                        return true;
                    }

                    var nextActiveId = _runProfileStore.GetActiveProfileId();
                    _modeSessions.OnActiveProfileSwitched(nextActiveId ?? "");
                    WriteBuildJson(ctx, new { ok = true, activeProfileId = nextActiveId });
                    return true;
                }

                WriteBuildJson(ctx, new { error = "GET, POST, or DELETE required" }, 405);
                return true;
            }

            case "/api/modes/profile/duplicate":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }

                if (!TryDeserializeModeRequest<ModeDuplicateRequest>(ctx, out var req))
                    return true;

                var (validation, profile) = _runProfileStore.Duplicate(req.Id ?? "", req.NewName);
                if (!validation.Valid || profile is null)
                {
                    var status = validation.Errors.Any(e => string.Equals(e.Code, "not_found", StringComparison.OrdinalIgnoreCase)) ? 404 : 400;
                    WriteBuildJson(ctx, new { ok = false, errors = validation.Errors }, status);
                    return true;
                }

                WriteBuildJson(ctx, new
                {
                    ok = true,
                    profile,
                    activeProfileId = _runProfileStore.GetActiveProfileId()
                });
                return true;
            }

            case "/api/modes/profile/rename":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }

                if (!TryDeserializeModeRequest<ModeRenameRequest>(ctx, out var req))
                    return true;

                var (validation, profile) = _runProfileStore.Rename(req.Id ?? "", req.Name ?? "");
                if (!validation.Valid || profile is null)
                {
                    var status = validation.Errors.Any(e => string.Equals(e.Code, "not_found", StringComparison.OrdinalIgnoreCase)) ? 404 : 400;
                    WriteBuildJson(ctx, new { ok = false, errors = validation.Errors }, status);
                    return true;
                }

                WriteBuildJson(ctx, new { ok = true, profile });
                return true;
            }

            case "/api/modes/active":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }

                if (!TryDeserializeModeRequest<ModeActiveRequest>(ctx, out var req))
                    return true;

                var id = req.Id?.Trim() ?? "";
                var res = _runProfileStore.SetActiveProfileId(id);
                if (!res.Valid)
                {
                    WriteBuildJson(ctx, new
                    {
                        ok = false,
                        error = res.Errors.FirstOrDefault()?.MessageEn ?? "profile not found",
                        errors = res.Errors
                    }, 404);
                    return true;
                }

                var activeId = _runProfileStore.GetActiveProfileId() ?? id;
                _modeSessions.OnActiveProfileSwitched(activeId);
                WriteBuildJson(ctx, new { ok = true, activeProfileId = activeId });
                return true;
            }

            case "/api/modes/profile/export":
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "GET required" }, 405);
                    return true;
                }

                var id = q["id"];
                var json = string.IsNullOrWhiteSpace(id) ? null : _runProfileStore.ExportJson(id.Trim());
                if (json is null)
                {
                    WriteBuildJson(ctx, new { ok = false, error = "profile not found" }, 404);
                    return true;
                }

                TryWrite(ctx, 200, "application/json; charset=utf-8", json);
                return true;
            }

            case "/api/modes/profile/import":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }

                var body = ReadBody(ctx);
                var rawJson = body;

                if (!string.IsNullOrWhiteSpace(body))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(body, new JsonDocumentOptions
                        {
                            AllowTrailingCommas = true,
                            CommentHandling = JsonCommentHandling.Skip
                        });

                        if (doc.RootElement.ValueKind == JsonValueKind.Object
                            && TryGetJsonPropertyIgnoreCase(doc.RootElement, "json", out var jsonEl))
                        {
                            if (jsonEl.ValueKind == JsonValueKind.String)
                            {
                                rawJson = jsonEl.GetString() ?? "";
                            }
                            else if (jsonEl.ValueKind == JsonValueKind.Object)
                            {
                                rawJson = jsonEl.GetRawText();
                            }
                        }
                    }
                    catch (JsonException)
                    {
                        // Pass raw body through so RunProfileStore.ImportJson returns structured bilingual validation errors.
                        rawJson = body;
                    }
                }

                var importResult = _runProfileStore.ImportJson(rawJson);
                WriteBuildJson(ctx, importResult, importResult.Ok ? 200 : 400);
                return true;
            }

            case "/api/modes/run":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }

                if (!TryDeserializeModeRequest<ModeRunRequest>(ctx, out var req))
                    return true;

                RunProfile? profile;
                if (req.Profile is not null)
                {
                    profile = req.Profile;
                }
                else
                {
                    var resolvedId = FirstNonEmptyOrDefault("", req.ProfileId, _runProfileStore.GetActiveProfileId());
                    profile = string.IsNullOrWhiteSpace(resolvedId) ? null : _runProfileStore.Get(resolvedId);
                }

                if (profile is null)
                {
                    WriteBuildJson(ctx, new
                    {
                        ok = false,
                        error = "profile not found",
                        errors = new[]
                        {
                            new FieldValidationError("profileId", "not_found", "Run profile was not found.", "未找到指定的运行方案。")
                        }
                    }, 404);
                    return true;
                }

                var validation = _runProfileStore.Validate(profile);
                if (!validation.Valid)
                {
                    WriteBuildJson(ctx, new { ok = false, errors = validation.Errors }, 400);
                    return true;
                }

                var scenario = OfflineScenarioCatalog.Get(req.ScenarioId);
                if (scenario is null)
                {
                    WriteBuildJson(ctx, new { ok = false, error = "scenario not found" }, 404);
                    return true;
                }

                var stepDelayMs = req.StepDelayMs.HasValue ? Math.Clamp(req.StepDelayMs.Value, 0, 500) : 0;
                var result = _modeSessions.RunSynchronously(profile, scenario, req.Seed, stepDelayMs);
                WriteBuildJson(ctx, new
                {
                    ok = true,
                    session = _modeSessions.GetSessionInfo(),
                    result
                });
                return true;
            }

            case "/api/modes/stop":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }

                var session = _modeSessions.Stop("user_stop");
                WriteBuildJson(ctx, new { ok = true, session });
                return true;
            }

            case "/api/modes/session":
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "GET required" }, 405);
                    return true;
                }

                var limit = int.TryParse(q["limit"], out var parsedLimit) ? Math.Clamp(parsedLimit, 1, 50) : 10;
                WriteBuildJson(ctx, new
                {
                    session = _modeSessions.GetSessionInfo(),
                    history = _modeSessions.GetRecentHistory(limit)
                });
                return true;
            }

            case "/api/modes/compare":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }

                if (!TryDeserializeModeRequest<ModeCompareRequest>(ctx, out var req))
                    return true;

                if (req.RunA is null || req.RunB is null)
                {
                    WriteBuildJson(ctx, new { ok = false, error = "runA and runB are required" }, 400);
                    return true;
                }

                var comparison = OfflineModeRunner.CompareRuns(req.RunA, req.RunB, req.LabelA, req.LabelB);
                WriteBuildJson(ctx, comparison);
                return true;
            }

            default:
                WriteBuildJson(ctx, new { error = "not found", path }, 404);
                return true;
        }
    }

    private static bool TryDeserializeModeRequest<T>(HttpListenerContext ctx, [NotNullWhen(true)] out T? request) where T : class
    {
        var body = ReadBody(ctx);
        if (string.IsNullOrWhiteSpace(body))
        {
            request = null;
            WriteBuildJson(ctx, new
            {
                ok = false,
                error = "Request body is empty.",
                errors = new[]
                {
                    new FieldValidationError("body", "empty_body", "Request body is empty.", "请求体不能为空。")
                }
            }, 400);
            return false;
        }

        try
        {
            request = JsonSerializer.Deserialize<T>(body, ModeJson.SerializerOptions);
        }
        catch (JsonException ex)
        {
            request = null;
            WriteBuildJson(ctx, new
            {
                ok = false,
                error = $"Invalid JSON: {ex.Message}",
                errors = new[]
                {
                    new FieldValidationError("body", "invalid_json", $"Invalid JSON: {ex.Message}", $"无效的 JSON：{ex.Message}")
                }
            }, 400);
            return false;
        }

        if (request is null)
        {
            WriteBuildJson(ctx, new
            {
                ok = false,
                error = "Request JSON deserialized to null.",
                errors = new[]
                {
                    new FieldValidationError("body", "null_body", "Request JSON deserialized to null.", "请求 JSON 解析为空。")
                }
            }, 400);
            return false;
        }

        return true;
    }

    private sealed class ModeDuplicateRequest
    {
        public string? Id { get; set; }
        public string? NewName { get; set; }
    }

    private sealed class ModeRenameRequest
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
    }

    private sealed class ModeActiveRequest
    {
        public string? Id { get; set; }
    }

    private sealed class ModeRunRequest
    {
        public string? ProfileId { get; set; }
        public RunProfile? Profile { get; set; }
        public string? ScenarioId { get; set; }
        public int? Seed { get; set; }
        public int? StepDelayMs { get; set; }
    }

    private sealed class ModeCompareRequest
    {
        public ModeRunResult? RunA { get; set; }
        public ModeRunResult? RunB { get; set; }
        public string? LabelA { get; set; }
        public string? LabelB { get; set; }
    }

    private sealed class NullableStringTupleConverter : JsonConverter<(string? Before, string? After)>
    {
        public override (string? Before, string? After) Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartObject)
                throw new JsonException("Expected object for attribute change diff.");

            string? before = null;
            string? after = null;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                    return (before, after);

                if (reader.TokenType != JsonTokenType.PropertyName)
                    throw new JsonException("Expected property name.");

                var propName = reader.GetString();
                reader.Read();
                if (string.Equals(propName, "before", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(propName, "item1", StringComparison.OrdinalIgnoreCase))
                {
                    before = reader.TokenType == JsonTokenType.Null ? null : reader.GetString();
                }
                else if (string.Equals(propName, "after", StringComparison.OrdinalIgnoreCase)
                         || string.Equals(propName, "item2", StringComparison.OrdinalIgnoreCase))
                {
                    after = reader.TokenType == JsonTokenType.Null ? null : reader.GetString();
                }
                else
                {
                    reader.Skip();
                }
            }

            throw new JsonException("Unexpected end of JSON object.");
        }

        public override void Write(Utf8JsonWriter writer, (string? Before, string? After) value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteString("before", value.Before);
            writer.WriteString("after", value.After);
            writer.WriteEndObject();
        }
    }

    private static string FirstNonEmptyOrDefault(string fallback, params string?[] values)
    {
        foreach (var v in values)
        {
            if (!string.IsNullOrWhiteSpace(v))
                return v.Trim();
        }
        return fallback;
    }

    private static bool TryGetJsonPropertyIgnoreCase(JsonElement obj, string propertyName, out JsonElement value)
    {
        if (obj.TryGetProperty(propertyName, out value))
            return true;

        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string? TryPeekProfileId(string rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
            return null;

        using var innerDoc = JsonDocument.Parse(rawJson, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });

        if (innerDoc.RootElement.ValueKind == JsonValueKind.Object
            && TryGetJsonPropertyIgnoreCase(innerDoc.RootElement, "profileId", out var el)
            && el.ValueKind == JsonValueKind.String)
        {
            return el.GetString();
        }

        return null;
    }

    private void ApplySettings(Dictionary<string, JsonElement> patch)
    {
        _settings.WithLock(settings =>
        {
            foreach (var (key, val) in patch)
            {
                var prop = typeof(RadarSettings).GetProperties()
                    .FirstOrDefault(p => string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase));
                if (prop == null || !prop.CanWrite) continue;
                try
                {
                    if (prop.PropertyType == typeof(float))
                        prop.SetValue(settings, val.GetSingle());
                    else if (prop.PropertyType == typeof(bool))
                        prop.SetValue(settings, val.GetBoolean());
                    else if (prop.PropertyType == typeof(string))
                        prop.SetValue(settings, val.GetString());
                    else if (prop.PropertyType == typeof(int))
                        prop.SetValue(settings, val.GetInt32());
                }
                catch { }
            }
            settings.Save();
        });
    }

    private sealed record RichDbEntry(string Path, string Cat, string CatZh, string Name, string NameZh);

    private static string[]? _dbCache;
    private static RichDbEntry[]? _richDbCache;
    private static string? _richDbJsonCache;
    private static readonly object _dbLock = new();

    private static string[] LoadEntityDatabase()
    {
        if (_dbCache != null) return _dbCache;
        lock (_dbLock)
        {
            if (_dbCache != null) return _dbCache;
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                var name = asm.GetManifestResourceNames().FirstOrDefault(n => n.Contains("entity_database"));
                if (name == null) return _dbCache = [];
                using var stream = asm.GetManifestResourceStream(name)!;
                _dbCache = JsonSerializer.Deserialize<string[]>(stream) ?? [];
            }
            catch { _dbCache = []; }
            return _dbCache;
        }
    }

    private static RichDbEntry[] LoadRichEntityDatabase()
    {
        if (_richDbCache != null) return _richDbCache;
        lock (_dbLock)
        {
            if (_richDbCache != null) return _richDbCache;
            var raw = LoadEntityDatabase();
            var list = new RichDbEntry[raw.Length];
            for (int i = 0; i < raw.Length; i++)
            {
                var p = raw[i];
                var parts = p.Split('/');
                var rawCat = parts.Length >= 2 ? parts[1] : "?";
                list[i] = new RichDbEntry(
                    Path: p,
                    Cat: L10n.DbCategoryName(rawCat, zh: false),
                    CatZh: L10n.DbCategoryName(rawCat, zh: true),
                    Name: L10n.DatabaseEntryName(p, zh: false),
                    NameZh: L10n.DatabaseEntryName(p, zh: true));
            }
            _richDbCache = list;
            return _richDbCache;
        }
    }

    private static string LoadRichEntityDatabaseJson()
    {
        if (_richDbJsonCache != null) return _richDbJsonCache;
        lock (_dbLock)
        {
            return _richDbJsonCache ??= JsonSerializer.Serialize(LoadRichEntityDatabase(), Json);
        }
    }

    private static float Dist(System.Numerics.Vector2 a, System.Numerics.Vector2 b) => (a - b).Length();

    private static string ReadBody(HttpListenerContext ctx)
    {
        using var reader = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
        return reader.ReadToEnd();
    }

    private static void WriteJson(HttpListenerContext ctx, object data, int status = 200)
        => TryWrite(ctx, status, "application/json", JsonSerializer.Serialize(data, Json));

    private static void WriteBuildJson(HttpListenerContext ctx, object data, int status = 200)
        => TryWrite(ctx, status, "application/json", JsonSerializer.Serialize(data, BuildJson));

    private static void WriteHtml(HttpListenerContext ctx, string html)
        => TryWrite(ctx, 200, "text/html; charset=utf-8", html);

    private static void TryWrite(HttpListenerContext ctx, int status, string contentType, string body)
        => TryWriteBytes(ctx, status, contentType, Encoding.UTF8.GetBytes(body));

    private static void TryWriteBytes(
        HttpListenerContext ctx,
        int status,
        string contentType,
        byte[] bytes,
        bool gzipEncoded = false,
        string? cacheControl = null)
    {
        try
        {
            ctx.Response.StatusCode = status;
            ctx.Response.ContentType = contentType;
            ctx.Response.AddHeader("Access-Control-Allow-Origin", "*");
            if (!string.IsNullOrEmpty(cacheControl))
                ctx.Response.AddHeader("Cache-Control", cacheControl);
            if (gzipEncoded)
            {
                ctx.Response.AddHeader("Content-Encoding", "gzip");
                ctx.Response.AddHeader("Vary", "Accept-Encoding");
            }
            ctx.Response.ContentLength64 = bytes.Length;
            ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
            ctx.Response.OutputStream.Close();
        }
        catch { }
    }

    private sealed class AutoLoginStartRequest
    {
        public bool? DryRun { get; set; }
    }

    private sealed class AutoLoginPickPointRequest
    {
        public string? Target { get; set; }
        public int? TimeoutSec { get; set; }
    }

    private sealed class AutoLoginTestPointRequest
    {
        public string? Target { get; set; }
    }

    private bool TryHandleAutoLoginEndpoint(HttpListenerContext ctx, string path, string method)
    {
        switch (path)
        {
            case "/api/autologin/config":
            {
                if (string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(ctx, _autoLogin.GetSafeConfig());
                    return true;
                }

                if (string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    var body = ReadBody(ctx);
                    if (string.IsNullOrWhiteSpace(body))
                    {
                        WriteJson(ctx, new { ok = false, error = "Request body is empty." }, 400);
                        return true;
                    }

                    AutoLoginConfigUpdate? update;
                    try
                    {
                        update = JsonSerializer.Deserialize<AutoLoginConfigUpdate>(body, AutoLoginJson);
                    }
                    catch (JsonException)
                    {
                        WriteJson(ctx, new { ok = false, error = "Invalid JSON request body." }, 400);
                        return true;
                    }

                    if (update is null)
                    {
                        WriteJson(ctx, new { ok = false, error = "Invalid JSON request body." }, 400);
                        return true;
                    }

                    var (ok, error, config) = _autoLogin.UpdateConfig(update);
                    if (!ok)
                    {
                        WriteJson(ctx, new { ok = false, error = error ?? "Failed to update auto-login config." }, 400);
                        return true;
                    }

                    WriteJson(ctx, new { ok = true, config });
                    return true;
                }

                WriteJson(ctx, new { ok = false, error = "GET or POST required" }, 405);
                return true;
            }

            case "/api/autologin/detect-exe":
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(ctx, new { ok = false, error = "GET required" }, 405);
                    return true;
                }

                var (found, exePath) = _autoLogin.DetectGameExe();
                WriteJson(ctx, new { found, path = exePath });
                return true;
            }

            case "/api/autologin/start":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(ctx, new { ok = false, error = "POST required" }, 405);
                    return true;
                }

                var dryRun = false;
                var body = ReadBody(ctx);
                if (!string.IsNullOrWhiteSpace(body))
                {
                    AutoLoginStartRequest? req;
                    try
                    {
                        req = JsonSerializer.Deserialize<AutoLoginStartRequest>(body, AutoLoginJson);
                    }
                    catch (JsonException)
                    {
                        WriteJson(ctx, new { ok = false, error = "Invalid JSON request body." }, 400);
                        return true;
                    }

                    if (req is null)
                    {
                        WriteJson(ctx, new { ok = false, error = "Invalid JSON request body." }, 400);
                        return true;
                    }

                    dryRun = req.DryRun ?? false;
                }

                var (ok, error, status) = _autoLogin.Start(dryRun);
                if (!ok)
                {
                    WriteJson(ctx, new { ok = false, error = error ?? "Failed to start auto-login.", status }, 400);
                    return true;
                }

                WriteJson(ctx, new { ok = true, status });
                return true;
            }

            case "/api/autologin/stop":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(ctx, new { ok = false, error = "POST required" }, 405);
                    return true;
                }

                var status = _autoLogin.Stop();
                WriteJson(ctx, new { ok = true, status });
                return true;
            }

            case "/api/autologin/status":
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(ctx, new { ok = false, error = "GET required" }, 405);
                    return true;
                }

                WriteJson(ctx, _autoLogin.GetStatus());
                return true;
            }

            case "/api/autologin/window-check":
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(ctx, new { ok = false, error = "GET required" }, 405);
                    return true;
                }

                WriteJson(ctx, _autoLogin.GetWindowCheck(forceRefresh: true));
                return true;
            }

            case "/api/autologin/resize-window":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(ctx, new { ok = false, error = "POST required" }, 405);
                    return true;
                }

                var (ok, error, windowCheck) = _autoLogin.ResizeGameWindowToRequired();
                if (!ok)
                {
                    WriteJson(ctx, new { ok = false, error = error ?? "Failed to resize game window.", windowCheck }, 400);
                    return true;
                }

                WriteJson(ctx, new { ok = true, windowCheck });
                return true;
            }

            case "/api/autologin/pick-point":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(ctx, new { ok = false, error = "POST required" }, 405);
                    return true;
                }

                var body = ReadBody(ctx);
                if (string.IsNullOrWhiteSpace(body))
                {
                    WriteJson(ctx, new { ok = false, error = "Request body is empty." }, 400);
                    return true;
                }

                AutoLoginPickPointRequest? req;
                try
                {
                    req = JsonSerializer.Deserialize<AutoLoginPickPointRequest>(body, AutoLoginJson);
                }
                catch (JsonException)
                {
                    WriteJson(ctx, new { ok = false, error = "Invalid JSON request body." }, 400);
                    return true;
                }

                var target = req?.Target?.Trim();
                if (string.IsNullOrEmpty(target))
                {
                    WriteJson(ctx, new { ok = false, error = "target is required." }, 400);
                    return true;
                }

                var timeoutSec = req!.TimeoutSec is > 0 ? req.TimeoutSec.Value : 15;
                var res = _autoLogin.PickCoordinate(target, timeoutSec);
                var statusCode = (res.Ok || res.Cancelled) ? 200 : 400;
                WriteJson(ctx, res, statusCode);
                return true;
            }

            case "/api/autologin/test-point":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(ctx, new { ok = false, error = "POST required" }, 405);
                    return true;
                }

                var body = ReadBody(ctx);
                if (string.IsNullOrWhiteSpace(body))
                {
                    WriteJson(ctx, new { ok = false, error = "Request body is empty." }, 400);
                    return true;
                }

                AutoLoginTestPointRequest? req;
                try
                {
                    req = JsonSerializer.Deserialize<AutoLoginTestPointRequest>(body, AutoLoginJson);
                }
                catch (JsonException)
                {
                    WriteJson(ctx, new { ok = false, error = "Invalid JSON request body." }, 400);
                    return true;
                }

                var target = req?.Target?.Trim();
                if (string.IsNullOrEmpty(target))
                {
                    WriteJson(ctx, new { ok = false, error = "target is required." }, 400);
                    return true;
                }

                var (ok, error, screenX, screenY, localX, localY) = _autoLogin.TestPoint(target);
                if (!ok)
                {
                    WriteJson(ctx, new { ok = false, error = error ?? "Failed to test point." }, 400);
                    return true;
                }

                WriteJson(ctx, new { ok = true, screenX, screenY, localX, localY });
                return true;
            }

            default:
                return false;
        }
    }

    public void Dispose()
    {
        _running = false;
        if (_ownsAutoLogin)
        {
            try { _autoLogin.Dispose(); } catch { }
        }
        try { _modeSessions.Dispose(); } catch { }
        try { _listener.Stop(); } catch { }
        _listener.Close();
    }
}

public sealed record RadarState(
    bool InGame, uint AreaHash, int AreaLevel, bool MapVisible, float Zoom,
    System.Numerics.Vector2 Player,
    IReadOnlyList<Poe2Live.EntityDot> Entities,
    IReadOnlyList<Poe2Live.Landmark> Landmarks,
    float HpPct, float ManaPct, bool AutoFlask, string FlaskNote,
    string AreaCode, string CharName, int CharLevel,
    float EsPct = 0f,
    int ExploredCount = 0,
    Poe2Live.NpcDialogInfo? NpcDialog = null,
    IReadOnlyList<Poe2Live.QuestEntry>? Quests = null)
{
    public static readonly RadarState Empty =
        new(false, 0, 0, false, 0, System.Numerics.Vector2.Zero,
            Array.Empty<Poe2Live.EntityDot>(), Array.Empty<Poe2Live.Landmark>(), 100, 100, false, "", "", "", 0);
}
