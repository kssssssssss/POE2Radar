using System.Collections.Specialized;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using POE2Radar.Core.BuildEngine;
using POE2Radar.Core.Game;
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
    private volatile bool _running;

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly JsonSerializerOptions BuildJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() }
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
        BuildProfileRegistry? buildRegistry = null)
    {
        _state = state;
        _watched = watched;
        _pathing = pathing;
        _autoRules = autoRules;
        _scripts = scripts;
        _strategy = strategy;
        _settings = settings;
        _buildRegistry = buildRegistry ?? new BuildProfileRegistry(Path.Combine(AppContext.BaseDirectory, "config", "builds"));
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
    {
        try
        {
            var bytes = Encoding.UTF8.GetBytes(body);
            ctx.Response.StatusCode = status;
            ctx.Response.ContentType = contentType;
            ctx.Response.AddHeader("Access-Control-Allow-Origin", "*");
            ctx.Response.ContentLength64 = bytes.Length;
            ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
            ctx.Response.OutputStream.Close();
        }
        catch { }
    }

    public void Dispose()
    {
        _running = false;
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
