using System.Collections.Concurrent;
using System.Collections.Specialized;
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using POE2Radar.Core.Agent;
using POE2Radar.Core.BuildEngine;
using POE2Radar.Core.Combat;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Core.Modes;
using POE2Radar.Core.PassiveTree;
using POE2Radar.Core.Time;
using POE2Radar.Overlay.Automation;
using POE2Radar.Overlay.Combat;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Modules;
using POE2Radar.Overlay.Postmortem;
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
    private readonly CombatProfileStore _combatProfiles;
    private readonly CombatPluginHost _combatPlugins;
    private readonly CombatConfigHub _combatHub;
    private readonly AutoLoginService _autoLogin;
    private readonly bool _ownsAutoLogin;
    private readonly QaHostOptions? _qaOptions;
    private readonly Func<object>? _getInputStatus;
    private readonly Func<InputExecutionOptions, object>? _updateInputOptions;
    private readonly Func<object>? _getProgressionPluginStatus;
    private readonly Func<bool, object>? _setProgressionPluginEnabled;
    private readonly Func<ScriptGameSnapshot>? _getScriptSnapshot;
    private readonly Func<string, Dictionary<string, JsonElement>, UiOpResult>? _executeUiOp;
    private readonly Func<bool, SessionTelemetrySnapshot>? _resetTelemetry;
    private readonly AgentDebugRepairService? _postmortemRepair;
    private readonly FlightRecorderService? _flightRecorder;
    private readonly int _port;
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
    private static readonly JsonSerializerOptions PostmortemJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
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
        BuildProfileRegistry? buildRegistry = null,
        PassiveTreeRepository? treeRepository = null,
        RunProfileStore? runProfileStore = null,
        AutoLoginService? autoLogin = null,
        QaHostOptions? qaOptions = null,
        CombatProfileStore? combatProfiles = null,
        CombatPluginHost? combatPlugins = null,
        CombatConfigHub? combatHub = null,
        Func<object>? getInputStatus = null,
        Func<InputExecutionOptions, object>? updateInputOptions = null,
        Func<object>? getProgressionPluginStatus = null,
        Func<bool, object>? setProgressionPluginEnabled = null,
        AgentDebugRepairService? postmortemRepair = null,
        FlightRecorderService? flightRecorder = null,
        Func<ScriptGameSnapshot>? getScriptSnapshot = null,
        Func<string, Dictionary<string, JsonElement>, UiOpResult>? executeUiOp = null,
        Func<bool, SessionTelemetrySnapshot>? resetTelemetry = null)
    {
        _state = state;
        _watched = watched;
        _pathing = pathing;
        _autoRules = autoRules;
        _scripts = scripts;
        _strategy = strategy;
        _settings = settings;
        _qaOptions = qaOptions;
        _getInputStatus = getInputStatus;
        _updateInputOptions = updateInputOptions;
        _getProgressionPluginStatus = getProgressionPluginStatus;
        _setProgressionPluginEnabled = setProgressionPluginEnabled;
        _getScriptSnapshot = getScriptSnapshot;
        _executeUiOp = executeUiOp;
        _resetTelemetry = resetTelemetry;
        _postmortemRepair = postmortemRepair;
        _flightRecorder = flightRecorder
            ?? (postmortemRepair is not null
                ? typeof(AgentDebugRepairService)
                    .GetField("_flightRecorder", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.GetValue(postmortemRepair) as FlightRecorderService
                : null);
        _port = port;
        _buildRegistry = buildRegistry ?? combatHub?.Builds ?? new BuildProfileRegistry(Path.Combine(AppContext.BaseDirectory, "config", "builds"));
        _treeRepo = treeRepository ?? new PassiveTreeRepository(Path.Combine(AppContext.BaseDirectory, "config", "passive-tree"));
        _runProfileStore = runProfileStore ?? new RunProfileStore(Path.Combine(AppContext.BaseDirectory, "config", "run-profiles"), _buildRegistry);
        _modeSessions = new ModeSessionManager(_buildRegistry);
        _combatProfiles = combatProfiles ?? combatHub?.Profiles ?? new CombatProfileStore(Path.Combine(AppContext.BaseDirectory, "config", "combat_profiles"));
        _combatPlugins = combatPlugins ?? combatHub?.Plugins ?? new CombatPluginHost(Path.Combine(AppContext.BaseDirectory, "config", "combat_plugins"));
        _combatHub = combatHub ?? scripts?.CombatHub ?? new CombatConfigHub(_combatProfiles, _combatPlugins, _buildRegistry, AppContext.BaseDirectory);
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

        if (string.Equals(path, "/combat", StringComparison.Ordinal))
        {
            if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
            {
                WriteBuildJson(ctx, new { error = "GET required" }, 405);
                return;
            }
            WriteHtml(ctx, CombatHtml.Page);
            return;
        }

        if (string.Equals(path, "/boss-lab", StringComparison.Ordinal))
        {
            if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
            {
                WritePostmortemJson(ctx, new { error = "GET required" }, 405);
                return;
            }
            WriteHtml(ctx, BossLabHtml.Render());
            return;
        }

        if (path.StartsWith("/api/boss-lab/", StringComparison.Ordinal)
            && TryHandleBossLabEndpoint(ctx, path, method, q))
        {
            return;
        }

        if (path.StartsWith("/api/combat/", StringComparison.Ordinal)
            && TryHandleCombatEndpoint(ctx, path, method, q))
        {
            return;
        }

        if (path.StartsWith("/api/autologin/", StringComparison.Ordinal)
            && TryHandleAutoLoginEndpoint(ctx, path, method))
        {
            return;
        }

        if ((path.StartsWith("/api/input/", StringComparison.Ordinal)
             || path.StartsWith("/api/plugins/progression/", StringComparison.Ordinal))
            && TryHandleInputAndPluginEndpoint(ctx, path, method))
        {
            return;
        }

        if ((path.StartsWith("/api/postmortem/", StringComparison.Ordinal)
             || path.StartsWith("/api/aci/debug/", StringComparison.Ordinal))
            && TryHandlePostmortemAndAciDebugEndpoint(ctx, path, method, q))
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
                    inventory = s.PersistentInventory is { HasData: true } pinv
                        ? new
                        {
                            hasData = true,
                            occupiedCells = pinv.OccupiedBagCells,
                            totalCells = pinv.TotalBagCells,
                            freeCells = pinv.FreeBagCells,
                            canFit2x2 = pinv.CanFitRect(2, 2),
                            scrollsOfWisdom = pinv.CountScrollsOfWisdom(),
                            hasCursorItem = pinv.HasCursorItem,
                            backpackItemCount = pinv.BackpackItems.Count,
                            consumableQuestCount = pinv.GetConsumableQuestRewards().Count,
                            lifeFlaskUses = pinv.LifeFlaskUsesRemaining,
                            manaFlaskUses = pinv.ManaFlaskUsesRemaining,
                        }
                        : null,
                    character = s.CharacterMemory is { HasData: true } cm
                        ? new
                        {
                            hasData = true,
                            name = cm.Name,
                            level = cm.Level,
                            experience = cm.Experience,
                            xpProgressPct = Math.Round(ExperienceTable.ComputeProgress(cm.Level, cm.Experience).ProgressPct, 2),
                            strength = cm.Strength,
                            dexterity = cm.Dexterity,
                            intelligence = cm.Intelligence,
                            maxSpirit = cm.MaxSpirit,
                            fireRes = cm.FireResistance,
                            coldRes = cm.ColdResistance,
                            lightningRes = cm.LightningResistance,
                            chaosRes = cm.ChaosResistance,
                            isLifeFlaskActive = cm.IsLifeFlaskActive,
                            isManaFlaskActive = cm.IsManaFlaskActive,
                            hasDangerousAilment = cm.HasDangerousAilment,
                            activeBuffCount = cm.ActiveBuffs.Count,
                            deployedObjects = cm.DeployedObjectCount,
                            questFlagBits = cm.CompletedQuestFlagBitsCount,
                            waypointBits = cm.UnlockedWaypointBitsCount,
                        }
                        : null,
                    telemetry = FormatTelemetryJson(s.Telemetry ?? SessionTelemetrySnapshot.Empty, includeOk: false),
                    sanctum = FormatSanctumHudJson(s.SanctumHud ?? SanctumHudSnapshot.Empty),
                });
                break;
            }

            case "/api/telemetry":
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(ctx, new { ok = false, error = "GET required" }, 405);
                    break;
                }
                WriteBuildJson(ctx, FormatTelemetryJson(s.Telemetry ?? SessionTelemetrySnapshot.Empty, includeOk: true));
                break;
            }

            case "/api/telemetry/reset":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(ctx, new { ok = false, error = "POST required" }, 405);
                    break;
                }
                if (_resetTelemetry is null)
                {
                    WriteJson(ctx, new { ok = false, error = "telemetry reset unavailable" }, 503);
                    break;
                }
                bool includeTotals = false;
                var rawBody = ReadBody(ctx);
                if (!string.IsNullOrWhiteSpace(rawBody))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(rawBody);
                        if (doc.RootElement.ValueKind == JsonValueKind.Object)
                        {
                            foreach (var prop in doc.RootElement.EnumerateObject())
                            {
                                if (string.Equals(prop.Name, "includeTotals", StringComparison.OrdinalIgnoreCase)
                                    && prop.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                                {
                                    includeTotals = prop.Value.GetBoolean();
                                    break;
                                }
                            }
                        }
                    }
                    catch (JsonException)
                    {
                        WriteJson(ctx, new { ok = false, error = "invalid json" }, 400);
                        break;
                    }
                }
                var resetSnap = _resetTelemetry(includeTotals);
                WriteBuildJson(ctx, FormatTelemetryJson(resetSnap, includeOk: true));
                break;
            }

            case "/api/memory/inventory":
            {
                var pinv = s.PersistentInventory ?? PersistentInventorySnapshot.Empty;
                WriteBuildJson(ctx, FormatPersistentInventoryJson(pinv, includeOk: true));
                break;
            }

            case "/api/memory/character":
            {
                var cm = s.CharacterMemory ?? CharacterMemorySnapshot.Empty;
                WriteBuildJson(ctx, FormatCharacterMemoryJson(cm, includeOk: true));
                break;
            }

            case "/api/memory/worldmap":
            {
                var wm = s.WorldMap ?? WorldMapSnapshot.Empty;
                WriteBuildJson(ctx, FormatWorldMapJson(wm, includeOk: true));
                break;
            }

            case "/api/floor-graph":
            {
                var fg = s.FloorGraph ?? ZoneFloorGraphSnapshot.Empty;
                WriteBuildJson(ctx, new
                {
                    ok = true,
                    hasFloorPartition = fg.HasFloorPartition,
                    areaCode = fg.AreaCode,
                    areaHash = fg.AreaHash,
                    currentFloorId = fg.CurrentFloorId,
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
                });
                break;
            }

            case "/api/memory/snapshot":
            {
                var pinv = s.PersistentInventory ?? PersistentInventorySnapshot.Empty;
                var cm = s.CharacterMemory ?? CharacterMemorySnapshot.Empty;
                var wm = s.WorldMap ?? WorldMapSnapshot.Empty;
                var groundItems = s.Entities
                    .Where(e => e.GroundItem is not null)
                    .Select(e => new
                    {
                        entityId = e.Id,
                        x = e.Grid.X,
                        y = e.Grid.Y,
                        dist = (int)Dist(e.Grid, s.Player),
                        item = FormatMemoryItemJson(e.GroundItem!),
                    })
                    .ToArray();
                WriteBuildJson(ctx, new
                {
                    ok = true,
                    inGame = s.InGame,
                    areaCode = s.AreaCode,
                    areaLevel = s.AreaLevel,
                    areaHash = s.AreaHash,
                    player = new { x = s.Player.X, y = s.Player.Y, hpPct = s.HpPct, manaPct = s.ManaPct, esPct = s.EsPct },
                    character = FormatCharacterMemoryJson(cm, includeOk: false),
                    telemetry = FormatTelemetryJson(s.Telemetry ?? SessionTelemetrySnapshot.Empty, includeOk: false),
                    sanctum = FormatSanctumHudJson(s.SanctumHud ?? SanctumHudSnapshot.Empty),
                    inventory = FormatPersistentInventoryJson(pinv, includeOk: false),
                    worldMap = FormatWorldMapJson(wm, includeOk: false),
                    quests = s.Quests ?? Array.Empty<Poe2Live.QuestEntry>(),
                    groundItems,
                });
                break;
            }

            case "/api/ops/state":
            {
                if (_getScriptSnapshot is not null)
                {
                    WriteBuildJson(ctx, MemoryVerifiedUiOps.BuildOpsState(_getScriptSnapshot()));
                }
                else
                {
                    var fallbackSnap = new ScriptGameSnapshot(
                        s.InGame, false, s.AreaCode, s.AreaLevel, s.AreaHash, s.MapVisible,
                        s.Player, default, s.CharName, s.CharLevel, null, s.Entities, s.Landmarks,
                        null, s.ExploredCount, static (_, _) => false, null, 0, 0, 0, 0,
                        PersistentInventory: s.PersistentInventory,
                        CharacterMemory: s.CharacterMemory);
                    WriteBuildJson(ctx, MemoryVerifiedUiOps.BuildOpsState(fallbackSnap));
                }
                break;
            }

            case "/api/ops/equip-item":
            case "/api/ops/swap-skill":
            case "/api/ops/equip-gem":
            case "/api/ops/socket-support":
            case "/api/ops/engrave-gem":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(ctx, new { ok = false, error = "POST required" }, 405);
                    break;
                }
                if (_executeUiOp is null)
                {
                    WriteJson(ctx, new { ok = false, code = "ops_unavailable", detail = "Live UI ops handler not attached" }, 503);
                    break;
                }
                var rawBody = ReadBody(ctx);
                Dictionary<string, JsonElement>? payload = null;
                if (!string.IsNullOrWhiteSpace(rawBody))
                {
                    try { payload = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(rawBody, BuildJson); }
                    catch (JsonException)
                    {
                        WriteJson(ctx, new { ok = false, code = "invalid_json", detail = "Invalid JSON payload" }, 400);
                        break;
                    }
                }
                var opName = path["/api/ops/".Length..];
                var res = _executeUiOp(opName, payload ?? new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase));
                WriteBuildJson(ctx, new
                {
                    ok = res.Ok,
                    code = res.Code,
                    detail = res.Detail,
                    elapsedMs = res.ElapsedMs,
                    data = res.Data,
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
                    x = float.IsFinite(e.Grid.X) ? e.Grid.X : 0f,
                    y = float.IsFinite(e.Grid.Y) ? e.Grid.Y : 0f,
                    hpCur = e.HpCur, hpMax = e.HpMax,
                    alive = e.IsAlive,
                    dist = float.IsFinite(Dist(e.Grid, s.Player)) ? (int)Dist(e.Grid, s.Player) : 0,
                    watched = _watched.IsWatched(e.Metadata),
                    groundItem = e.GroundItem is { } gi ? FormatMemoryItemJson(gi) : null,
                    isFrozen = e.IsFrozen,
                    buffs = e.Buffs is { Count: > 0 }
                        ? e.Buffs.Select(b => new
                        {
                            name = b.Name,
                            maxTime = b.MaxTime,
                            timeLeft = b.TimeLeft,
                            charges = b.Charges,
                            isPermanent = b.IsPermanent,
                        }).ToArray()
                        : null,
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

            case "/api/qa/info":
            {
                var abortActive = !string.IsNullOrWhiteSpace(_qaOptions?.AbortFlagPath) && File.Exists(_qaOptions.AbortFlagPath);
                WriteJson(ctx, new
                {
                    instanceId = _qaOptions?.InstanceId ?? "",
                    pid = Environment.ProcessId,
                    port = _port,
                    qaTestMode = _qaOptions?.QaTestMode ?? false,
                    offlineTestHost = _qaOptions?.OfflineTestHost ?? false,
                    autoLoginDisabled = _qaOptions?.QaTestMode ?? false,
                    autoRulesEnabled = _autoRules.Enabled,
                    strategyRunning = _strategy?.IsRunning ?? false,
                    abortFlagActive = abortActive,
                    scriptWhitelist = _qaOptions?.ScriptWhitelist.ToArray() ?? Array.Empty<string>(),
                });
                break;
            }

            case "/api/scripts/run":
            {
                if (_scripts == null) { WriteJson(ctx, new { error = "scripts unavailable" }, 503); break; }
                if (method != "POST") { WriteJson(ctx, new { error = "POST required" }, 405); break; }
                var body = ReadBody(ctx);
                var doc = string.IsNullOrWhiteSpace(body) ? null : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(body);
                var hasExplicitDryRun = doc != null && doc.ContainsKey("dryRun");
                var dryRun = doc != null && doc.TryGetValue("dryRun", out var drEl) && drEl.ValueKind == JsonValueKind.True;
                var debugMode = doc != null && doc.TryGetValue("debugMode", out var dbEl) && dbEl.ValueKind == JsonValueKind.True;
                var pauseOnEntry = doc != null && doc.TryGetValue("pauseOnEntry", out var peEl) && peEl.ValueKind == JsonValueKind.True;
                var name = doc != null && doc.TryGetValue("name", out var nEl) ? nEl.GetString() : null;
                var code = doc != null && doc.TryGetValue("code", out var cEl) ? cEl.GetString() : null;
                int[]? breakpoints = null;
                if (doc != null && doc.TryGetValue("breakpoints", out var bpEl) && bpEl.ValueKind == JsonValueKind.Array)
                    breakpoints = bpEl.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number).Select(x => x.GetInt32()).ToArray();

                if (_qaOptions is { QaTestMode: true })
                {
                    if (!string.IsNullOrWhiteSpace(_qaOptions.AbortFlagPath) && File.Exists(_qaOptions.AbortFlagPath))
                    {
                        WriteJson(ctx, new { ok = false, error = "qa_abort_locked" }, 423);
                        break;
                    }
                    if (!string.IsNullOrEmpty(code))
                    {
                        WriteJson(ctx, new { ok = false, error = "inline_code_forbidden_in_qa_mode" }, 403);
                        break;
                    }
                    if (!hasExplicitDryRun)
                    {
                        WriteJson(ctx, new { ok = false, error = "explicit_dryRun_mode_required_in_qa_mode" }, 400);
                        break;
                    }
                    if (string.IsNullOrWhiteSpace(name) || (_qaOptions.ScriptWhitelist.Count > 0 && !_qaOptions.ScriptWhitelist.Contains(name)))
                    {
                        WriteJson(ctx, new { ok = false, error = "script_not_whitelisted", name }, 403);
                        break;
                    }
                }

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
                var stopRes = _scripts.StopVerified(1500);
                WriteJson(ctx, new
                {
                    ok = stopRes.WorkerExited,
                    workerExited = stopRes.WorkerExited,
                    timedOut = stopRes.TimedOut,
                    workerStillAlive = stopRes.WorkerStillAlive,
                    sessionId = stopRes.SessionId,
                    status = _scripts.GetStatus(),
                }, stopRes.WorkerExited ? 200 : 504);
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

            case "/api/ui-knowledge":
            {
                if (string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(ctx, UiOverlayKnowledgeBase.Shared.GetStatusSnapshot());
                    break;
                }
                if (string.Equals(method, "DELETE", StringComparison.OrdinalIgnoreCase))
                {
                    var sig = q["signatureKey"] ?? "";
                    var ok = UiOverlayKnowledgeBase.Shared.Forget(sig);
                    WriteJson(ctx, new { ok, signatureKey = sig });
                    break;
                }
                WriteJson(ctx, new { error = "GET or DELETE required" }, 405);
                break;
            }

            case "/api/ui-knowledge/teach":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(ctx, new { error = "POST required" }, 405);
                    break;
                }
                try
                {
                    var body = ReadBody(ctx);
                    using var doc = JsonDocument.Parse(body);
                    var root = doc.RootElement;
                    var sig = root.TryGetProperty("signatureKey", out var sp) ? (sp.GetString() ?? "") : "";
                    var actionStr = root.TryGetProperty("action", out var ap) ? (ap.GetString() ?? "") : "";
                    if (!Enum.TryParse<UiOverlayActionKind>(actionStr, ignoreCase: true, out var act))
                    {
                        WriteJson(ctx, new { ok = false, error = $"invalid action '{actionStr}'" }, 400);
                        break;
                    }
                    var btnText = root.TryGetProperty("buttonText", out var bp) ? bp.GetString() : null;
                    double? rx = root.TryGetProperty("ratioX", out var rxp) && rxp.TryGetDouble(out var rxv) ? rxv : null;
                    double? ry = root.TryGetProperty("ratioY", out var ryp) && ryp.TryGetDouble(out var ryv) ? ryv : null;
                    var ok = UiOverlayKnowledgeBase.Shared.Teach(sig, act, btnText, rx, ry);
                    WriteJson(ctx, new { ok, signatureKey = sig, action = act.ToString() }, ok ? 200 : 400);
                }
                catch (Exception ex)
                {
                    WriteJson(ctx, new { ok = false, error = ex.Message }, 400);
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

                var inferredFallbackProfile = InferDefaultBuildProfileFromClass(TryPeekJsonStringField(rawJson, "className"));
                var resolvedProfileId = FirstNonEmptyOrDefault(inferredFallbackProfile, wrapperProfileId, q["profileId"], innerProfileId);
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

                character.DataSource = "imported";
                character.ObservedAtUtc ??= DateTimeOffset.UtcNow;
                var stateVer = !string.IsNullOrWhiteSpace(character.CharacterId)
                    ? _combatHub.SwitchCharacter(character, buildProfileId: profile.Id)
                    : _combatHub.SetImportedCharacter(character);
                var plan = _buildAdvisor.Evaluate(profile, character);
                var scopeKey = !string.IsNullOrWhiteSpace(character.CharacterId)
                    ? character.ResolveCharacterScopeKey()
                    : _combatHub.ActiveCharacterScopeKey;
                var activeCombat = _combatHub.ResolveActiveProfile(out var cfgVer, out _);
                WriteBuildJson(ctx, new
                {
                    ok = true,
                    profileId = profile.Id,
                    buildProfileId = profile.Id,
                    combatProfileId = activeCombat.Id,
                    characterScopeKey = scopeKey,
                    stateVersion = stateVer,
                    configVersion = cfgVer,
                    minionRoster = character.MinionRoster,
                    minionObservationState = character.MinionObservationState,
                    character,
                    plan
                });
                return true;
            }

            case "/api/build/switch-character":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteBuildJson(ctx, new { ok = false, error = "POST required" }, 405);
                    return true;
                }

                var body = ReadBody(ctx);
                if (string.IsNullOrWhiteSpace(body))
                {
                    WriteBuildJson(ctx, new { ok = false, error = "Request body is empty." }, 400);
                    return true;
                }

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
                        WriteBuildJson(ctx, new { ok = false, error = "Payload must be a JSON object." }, 400);
                        return true;
                    }

                    if (TryGetJsonPropertyIgnoreCase(root, "character", out var chEl) && chEl.ValueKind == JsonValueKind.Object)
                    {
                        var chRaw = chEl.GetRawText();
                        var reqBuildId = TryGetJsonPropertyIgnoreCase(root, "buildProfileId", out var bpEl) && bpEl.ValueKind == JsonValueKind.String
                            ? bpEl.GetString()
                            : (TryGetJsonPropertyIgnoreCase(root, "profileId", out var pidEl) && pidEl.ValueKind == JsonValueKind.String ? pidEl.GetString() : null);
                        var reqCombatId = TryGetJsonPropertyIgnoreCase(root, "combatProfileId", out var cpEl) && cpEl.ValueKind == JsonValueKind.String
                            ? cpEl.GetString()
                            : null;
                        var lockManual = TryGetJsonPropertyIgnoreCase(root, "lockManual", out var lmEl) && lmEl.ValueKind == JsonValueKind.True;

                        var fallbackId = InferDefaultBuildProfileFromClass(TryPeekJsonStringField(chRaw, "className"));
                        var resolvedBuildId = FirstNonEmptyOrDefault(fallbackId, reqBuildId, q["profileId"], TryPeekProfileId(chRaw));
                        var bp = _buildRegistry.GetProfile(resolvedBuildId) ?? _buildRegistry.ListProfiles().FirstOrDefault();

                        var ch = BuildSerialization.ImportCharacterJson(chRaw, bp);
                        if (string.IsNullOrWhiteSpace(ch.CharacterId))
                        {
                            WriteBuildJson(ctx, new { ok = false, error = "character.characterId is required for isolated character switching." }, 400);
                            return true;
                        }
                        if (string.IsNullOrWhiteSpace(ch.DataSource) || ch.DataSource == "unknown")
                            ch.DataSource = "imported";
                        ch.ObservedAtUtc ??= DateTimeOffset.UtcNow;

                        var stateVer = _combatHub.SwitchCharacter(ch, combatProfileId: reqCombatId, buildProfileId: bp?.Id, lockManual: lockManual);
                        var eff = _combatHub.ResolveActiveProfile(out var cfgVer, out var src);
                        var activeCh = _combatHub.GetImportedCharacterClone() ?? ch;
                        WriteBuildJson(ctx, new
                        {
                            ok = true,
                            characterScopeKey = _combatHub.ActiveCharacterScopeKey,
                            combatProfileId = eff.Id,
                            buildProfileId = FirstNonEmptyOrDefault(eff.BuildProfileId, _combatHub.ActiveCharacterBuildProfileId, activeCh.ProfileId),
                            mode = _combatHub.Mode.ToString(),
                            source = src.ToString(),
                            activePluginName = _combatHub.ActivePluginName,
                            stateVersion = stateVer,
                            configVersion = cfgVer,
                            minionRoster = activeCh.MinionRoster,
                            minionObservationState = activeCh.MinionObservationState,
                            character = activeCh,
                        });
                        return true;
                    }

                    if (TryGetJsonPropertyIgnoreCase(root, "scopeKey", out var skEl) && skEl.ValueKind == JsonValueKind.String)
                    {
                        var scopeKey = skEl.GetString()?.Trim() ?? "";
                        if (string.IsNullOrWhiteSpace(scopeKey))
                        {
                            WriteBuildJson(ctx, new { ok = false, error = "scopeKey cannot be empty." }, 400);
                            return true;
                        }

                        var switched = _combatHub.SwitchCharacterByScope(scopeKey);
                        if (!switched)
                        {
                            WriteBuildJson(ctx, new
                            {
                                ok = false,
                                error = $"character scope not found: {scopeKey}",
                                characterScopeKey = _combatHub.ActiveCharacterScopeKey,
                            }, 404);
                            return true;
                        }

                        var eff = _combatHub.ResolveActiveProfile(out var cfgVer, out var src);
                        var activeCh = _combatHub.GetImportedCharacterClone();
                        WriteBuildJson(ctx, new
                        {
                            ok = true,
                            characterScopeKey = _combatHub.ActiveCharacterScopeKey,
                            combatProfileId = eff.Id,
                            buildProfileId = FirstNonEmptyOrDefault(eff.BuildProfileId, _combatHub.ActiveCharacterBuildProfileId, activeCh?.ProfileId),
                            mode = _combatHub.Mode.ToString(),
                            source = src.ToString(),
                            activePluginName = _combatHub.ActivePluginName,
                            stateVersion = activeCh?.StateVersion ?? 0,
                            configVersion = cfgVer,
                            minionRoster = activeCh?.MinionRoster ?? [],
                            minionObservationState = activeCh?.MinionObservationState ?? "Unknown",
                            character = activeCh,
                        });
                        return true;
                    }

                    WriteBuildJson(ctx, new { ok = false, error = "scopeKey or character is required." }, 400);
                    return true;
                }
                catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
                {
                    WriteBuildJson(ctx, new { ok = false, error = ex.Message }, 400);
                    return true;
                }
            }

            case "/api/build/progression/plan":
            {
                HandleProgressionPlanEndpoint(ctx, q);
                return true;
            }

            case "/api/build/boss-readiness":
            {
                HandleBossReadinessEndpoint(ctx, q);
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
        => TryPeekJsonStringField(rawJson, "profileId");

    private static string? TryPeekJsonStringField(string rawJson, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
            return null;

        try
        {
            using var innerDoc = JsonDocument.Parse(rawJson, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            });

            if (innerDoc.RootElement.ValueKind == JsonValueKind.Object
                && TryGetJsonPropertyIgnoreCase(innerDoc.RootElement, fieldName, out var el)
                && el.ValueKind == JsonValueKind.String)
            {
                return el.GetString();
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

    private string InferDefaultBuildProfileFromClass(string? className)
    {
        if (string.Equals(className, "Witch", StringComparison.OrdinalIgnoreCase)
            && _buildRegistry.GetProfile("witch_minion_leveling") is not null)
            return "witch_minion_leveling";
        if (string.Equals(className, "Monk", StringComparison.OrdinalIgnoreCase)
            && _buildRegistry.GetProfile("monk_hollow_palm_cold") is not null)
            return "monk_hollow_palm_cold";
        return "deadeye_leveling";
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

    private static void WritePostmortemJson(HttpListenerContext ctx, object data, int status = 200)
        => TryWrite(ctx, status, "application/json", JsonSerializer.Serialize(data, PostmortemJson));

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

    private bool TryHandleCombatEndpoint(HttpListenerContext ctx, string path, string method, NameValueCollection q)
    {
        switch (path)
        {
            case "/api/combat/automation":
            {
                if (string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    var eff = _combatHub.ResolveActiveProfile(out var ver, out _);
                    WriteBuildJson(ctx, BuildCombatAutomationPayload(eff, ver));
                    return true;
                }
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(ctx, new { error = "GET or POST required" }, 405);
                    return true;
                }
                var doc = DeserializeBody(ctx);
                if (doc is null)
                {
                    WriteBuildJson(ctx, new { ok = false, error = "Invalid automation JSON" }, 400);
                    return true;
                }
                var saved = _combatHub.UpdateActiveProfile(p => ApplyAutomationPatch(p, doc), out var nextVer);
                WriteBuildJson(ctx, BuildCombatAutomationPayload(saved, nextVer));
                return true;
            }

            case "/api/combat/profiles":
            {
                var eff = _combatHub.ResolveActiveProfile(out var ver, out var src);
                WriteBuildJson(ctx, new
                {
                    activeId = eff.Id,
                    characterScopeKey = _combatHub.ActiveCharacterScopeKey,
                    activeBuildProfileId = _combatHub.ActiveCharacterBuildProfileId,
                    mode = _combatHub.Mode.ToString(),
                    source = src.ToString(),
                    activePluginName = _combatHub.ActivePluginName,
                    pluginDisabled = _combatHub.PluginDisabled,
                    configVersion = ver,
                    loadDiagnostic = _combatHub.LoadDiagnostic,
                    effectiveTiming = "immediate_next_tick",
                    profiles = _combatProfiles.List(),
                });
                return true;
            }

            case "/api/combat/mode":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase)) { WriteJson(ctx, new { error = "POST required" }, 405); return true; }
                var doc = DeserializeBody(ctx);
                var modeStr = doc != null && doc.TryGetValue("mode", out var el) ? el.GetString() ?? "" : "";
                if (!Enum.TryParse<CombatConfigMode>(modeStr, ignoreCase: true, out var parsedMode))
                {
                    WriteBuildJson(ctx, new { ok = false, error = "Invalid mode. Use AutoRecommend or ManualLocked." }, 400);
                    return true;
                }
                _combatHub.SetMode(parsedMode);
                WriteBuildJson(ctx, new
                {
                    ok = true,
                    mode = _combatHub.Mode.ToString(),
                    source = _combatHub.ActiveSource.ToString(),
                    activeId = _combatProfiles.ActiveId,
                    activePluginName = _combatHub.ActivePluginName,
                    configVersion = _combatHub.ConfigVersion,
                    effectiveTiming = "immediate_next_tick",
                });
                return true;
            }

            case "/api/combat/profiles/active":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase)) { WriteJson(ctx, new { error = "POST required" }, 405); return true; }
                var doc = DeserializeBody(ctx);
                var id = doc != null && doc.TryGetValue("id", out var el) ? el.GetString() ?? "" : "";
                var ok = _combatHub.SetManualProfile(id);
                WriteBuildJson(ctx, new
                {
                    ok,
                    activeId = _combatProfiles.ActiveId,
                    mode = _combatHub.Mode.ToString(),
                    source = _combatHub.ActiveSource.ToString(),
                    activePluginName = _combatHub.ActivePluginName,
                    configVersion = _combatHub.ConfigVersion,
                    effectiveTiming = "immediate_next_tick",
                }, ok ? 200 : 404);
                return true;
            }

            case "/api/combat/plugins/active":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase)) { WriteJson(ctx, new { error = "POST required" }, 405); return true; }
                var doc = DeserializeBody(ctx);
                var fileName = doc != null && doc.TryGetValue("fileName", out var el) ? el.GetString() ?? "" : "";
                var (ok, err, activeFile) = _combatHub.SetManualPlugin(fileName);
                WriteBuildJson(ctx, new
                {
                    ok,
                    error = err,
                    activePluginName = activeFile,
                    pluginDisabled = _combatHub.PluginDisabled,
                    mode = _combatHub.Mode.ToString(),
                    configVersion = _combatHub.ConfigVersion,
                    effectiveTiming = "immediate_next_tick",
                }, ok ? 200 : 400);
                return true;
            }

            case "/api/combat/profiles/save":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase)) { WriteJson(ctx, new { error = "POST required" }, 405); return true; }
                var raw = ReadBody(ctx);
                var profile = string.IsNullOrWhiteSpace(raw) ? null : JsonSerializer.Deserialize<CombatStrategyProfile>(raw, BuildJson);
                if (profile is null) { WriteBuildJson(ctx, new { ok = false, error = "Invalid profile JSON" }, 400); return true; }
                var saved = _combatProfiles.Save(profile);
                _combatHub.NotifyProfileSaved(saved.Id);
                WriteBuildJson(ctx, new { ok = true, profile = saved, configVersion = _combatHub.ConfigVersion });
                return true;
            }

            case "/api/combat/profiles/delete":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase)) { WriteJson(ctx, new { error = "POST required" }, 405); return true; }
                var doc = DeserializeBody(ctx);
                var id = doc != null && doc.TryGetValue("id", out var el) ? el.GetString() ?? "" : "";
                var ok = _combatProfiles.Delete(id);
                WriteBuildJson(ctx, new { ok, error = ok ? null : "Cannot delete built-in or missing profile" }, ok ? 200 : 400);
                return true;
            }

            case "/api/combat/plugins":
                WriteBuildJson(ctx, new { directory = _combatPlugins.DirectoryPath, plugins = _combatPlugins.List() });
                return true;

            case "/api/combat/plugins/read":
            {
                var name = q["name"] ?? "";
                var code = _combatPlugins.ReadCode(name);
                if (code is null) { WriteBuildJson(ctx, new { ok = false, error = "Plugin not found" }, 404); return true; }
                WriteBuildJson(ctx, new { ok = true, fileName = name, code });
                return true;
            }

            case "/api/combat/plugins/save":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase)) { WriteJson(ctx, new { error = "POST required" }, 405); return true; }
                var doc = DeserializeBody(ctx);
                var name = doc != null && doc.TryGetValue("fileName", out var nEl) ? nEl.GetString() ?? "" : "";
                var code = doc != null && doc.TryGetValue("code", out var cEl) ? cEl.GetString() ?? "" : "";
                var (ok, err, info) = _combatPlugins.Save(name, code);
                WriteBuildJson(ctx, new { ok, error = err, info }, ok ? 200 : 400);
                return true;
            }

            case "/api/combat/plugins/delete":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase)) { WriteJson(ctx, new { error = "POST required" }, 405); return true; }
                var doc = DeserializeBody(ctx);
                var name = doc != null && doc.TryGetValue("fileName", out var nEl) ? nEl.GetString() ?? "" : "";
                var ok = _combatPlugins.Delete(name);
                WriteBuildJson(ctx, new { ok, error = ok ? null : "Cannot delete built-in or missing plugin" }, ok ? 200 : 400);
                return true;
            }

            case "/api/combat/plugins/test":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase)) { WriteJson(ctx, new { error = "POST required" }, 405); return true; }
                var doc = DeserializeBody(ctx);
                var name = doc != null && doc.TryGetValue("fileName", out var nEl) ? nEl.GetString() ?? "" : "";
                var sampleCtx = new
                {
                    hpPct = 72.0,
                    manaPct = 65.0,
                    esPct = 0.0,
                    isTown = false,
                    inHazard = false,
                    nearestMonsterDist = 26.0,
                    monsterCount = 3,
                    playerX = 60.0,
                    playerY = 70.0,
                    primaryTarget = new { id = 1001, shortName = "HagWitch_Beira", x = 86.0, y = 70.0, dist = 26.0, isBoss = true, rarity = "Unique", hpPct = 85.0 },
                    safeKitePoint = new { valid = true, x = 48.0, y = 70.0, kind = "WalkKite" },
                    canCastQ = true,
                    canCastW = true,
                    canCastE = true,
                    canCastR = true,
                };
                var (decide, dErr) = _combatPlugins.InvokeOnDecide(name, sampleCtx);
                var (flask, fErr) = _combatPlugins.InvokeOnFlask(name, new { hpPct = 28.0, manaPct = 40.0, esPct = 0.0, isTown = false, inHazard = false, monsterCount = 3, hasBoss = true, nearestMonsterDist = 20.0 });
                WriteBuildJson(ctx, new { ok = dErr is null && fErr is null, onDecide = decide, decideError = dErr, onFlask = flask, flaskError = fErr });
                return true;
            }

            case "/api/combat/progression/plan":
            {
                HandleProgressionPlanEndpoint(ctx, q);
                return true;
            }

            case "/api/combat/simulate":
            {
                var raw = ReadBody(ctx);
                CombatStrategyProfile profile = _combatProfiles.GetActive();
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    try
                    {
                        using var jd = JsonDocument.Parse(raw);
                        if (jd.RootElement.TryGetProperty("profile", out var pEl))
                            profile = JsonSerializer.Deserialize<CombatStrategyProfile>(pEl.GetRawText(), BuildJson) ?? profile;
                    }
                    catch { }
                }

                // 1) Tactical positioning test: monster pack on East (+X) + hazard under player -> MUST escape West/North/South, NEVER into East pack!
                var arena = new byte[120 * 120];
                for (int y = 2; y < 118; y++) for (int x = 2; x < 118; x++) arena[y * 120 + x] = 5;
                var terrain = new Poe2Live.TerrainData(arena, 120, 120);
                var playerPos = new System.Numerics.Vector2(60, 60);
                var monsterPackEast = new System.Numerics.Vector2[] { new(70, 60), new(72, 62), new(71, 58), new(68, 60) };
                var hazard = new GroundHazard(9001, "Metadata/Effects/Spells/ground_effects/IceExplosion", "IceExplosion", new System.Numerics.Vector2(57, 60), 8f, 1.5f, 3f);
                var esc = TacticalPositioningEngine.PlanHazardEscape(playerPos, terrain, [hazard], hazard, monsterPackEast, profile.Range, profile.Evasion, canDodgeRoll: true);
                var kite = TacticalPositioningEngine.PlanRangedKite(playerPos, terrain, Array.Empty<GroundHazard>(), monsterPackEast, monsterPackEast[0], profile.Range, profile.Evasion, emergencyLowHp: false, canDodgeRoll: true);

                // 2) Smart flask savings test: 6 ticks of gradual recovery after a hit -> SmartFlask drinks 1x vs Naive static chugging 3x
                var vClock = new VirtualClock();
                var fm = new SmartFlaskManager(vClock);
                int smartDrinks = 0;
                float[] hpSeq = [100f, 52f, 56f, 60f, 64f, 68f];
                for (int i = 0; i < hpSeq.Length; i++)
                {
                    if (i > 0) vClock.AdvanceMs(500);
                    var d = fm.Evaluate(profile.Flasks, new SmartFlaskTelemetry(hpSeq[i], 80f, 0f, false, false, NearbyEnemies: 3, BossNearby: false, InHazard: false));
                    if (d.ShouldUse && d.Kind.StartsWith("life", StringComparison.Ordinal)) smartDrinks++;
                }

                WriteBuildJson(ctx, new
                {
                    ok = true,
                    profileId = profile.Id,
                    archetype = profile.Archetype.ToString(),
                    hazardEscape = new
                    {
                        kind = esc.Kind.ToString(),
                        targetX = Math.Round(esc.TargetGrid.X, 1),
                        targetY = Math.Round(esc.TargetGrid.Y, 1),
                        isHazardSafe = esc.IsHazardSafe,
                        isMonsterSafe = esc.IsMonsterSafe,
                        landingMinMonsterDist = Math.Round(esc.LandingMinMonsterDist, 1),
                        landingNearbyEnemies = esc.LandingNearbyEnemies,
                        reason = esc.Reason,
                    },
                    rangedKite = new
                    {
                        kind = kite.Kind.ToString(),
                        targetX = Math.Round(kite.TargetGrid.X, 1),
                        targetY = Math.Round(kite.TargetGrid.Y, 1),
                        isMonsterSafe = kite.IsMonsterSafe,
                        landingMinMonsterDist = Math.Round(kite.LandingMinMonsterDist, 1),
                        reason = kite.Reason,
                    },
                    smartFlaskCheck = new
                    {
                        smartLifeFlasksUsed = smartDrinks,
                        naiveStaticDrinksOnSameTrace = 3,
                        chargesSaved = Math.Max(0, 3 - smartDrinks),
                    },
                });
                return true;
            }

            default:
                return false;
        }
    }

    private BuildProfile? ResolveBuildProfileForRequest(
        Dictionary<string, JsonElement>? doc,
        NameValueCollection q,
        CombatStrategyProfile activeCombat,
        CharacterState? importedHubCharacter)
    {
        var reqBuildId = doc != null && doc.TryGetValue("buildProfileId", out var bEl) && bEl.ValueKind == JsonValueKind.String
            ? bEl.GetString()
            : (doc != null && doc.TryGetValue("profileId", out var pEl) && pEl.ValueKind == JsonValueKind.String ? pEl.GetString() : null);

        string? payloadCharProfileId = null;
        string? payloadCharClass = null;
        if (doc != null && doc.TryGetValue("character", out var chEl) && chEl.ValueKind == JsonValueKind.Object)
        {
            var raw = chEl.GetRawText();
            payloadCharProfileId = TryPeekJsonStringField(raw, "profileId");
            payloadCharClass = TryPeekJsonStringField(raw, "className");
        }

        string?[] candidates =
        [
            reqBuildId,
            q["buildProfileId"],
            q["profileId"],
            payloadCharProfileId,
            !string.IsNullOrWhiteSpace(payloadCharClass) ? InferDefaultBuildProfileFromClass(payloadCharClass) : null,
            _combatHub.ActiveCharacterBuildProfileId,
            importedHubCharacter?.ProfileId,
            !string.IsNullOrWhiteSpace(importedHubCharacter?.ClassName) ? InferDefaultBuildProfileFromClass(importedHubCharacter.ClassName) : null,
            activeCombat.BuildProfileId,
        ];

        foreach (var id in candidates)
        {
            if (string.IsNullOrWhiteSpace(id)) continue;
            var found = _buildRegistry.GetProfile(id.Trim());
            if (found is not null) return found;
        }

        return _buildRegistry.ListProfiles().FirstOrDefault();
    }

    private void HandleProgressionPlanEndpoint(HttpListenerContext ctx, NameValueCollection q)
    {
        var doc = DeserializeBody(ctx);
        var demoMode = doc != null && doc.TryGetValue("demoMode", out var dmEl) && dmEl.ValueKind == JsonValueKind.True;
        var activeCombat = _combatHub.ResolveActiveProfile(out var cfgVer, out _);
        var importedClone = _combatHub.GetImportedCharacterClone();
        var bp = ResolveBuildProfileForRequest(doc, q, activeCombat, importedClone);
        if (bp is null)
        {
            WriteBuildJson(ctx, new { ok = false, error = "No build profiles loaded" }, 404);
            return;
        }

        CharacterState ch;
        List<EquipmentItem> candidates = [];
        int unspent;

        if (doc != null && doc.TryGetValue("character", out var chEl) && chEl.ValueKind == JsonValueKind.Object)
        {
            ch = BuildSerialization.ImportCharacterJson(chEl.GetRawText(), bp);
            if (string.IsNullOrWhiteSpace(ch.DataSource) || ch.DataSource == "unknown")
                ch.DataSource = "request_payload";
            ch.ObservedAtUtc ??= DateTimeOffset.UtcNow;
            unspent = doc.TryGetValue("unspentPassivePoints", out var uEl) && uEl.TryGetInt32(out var up) ? Math.Clamp(up, 0, 120) : ch.AvailablePassivePoints;
            if (doc.TryGetValue("bagCandidates", out var bagEl) && bagEl.ValueKind == JsonValueKind.Array)
            {
                var parsedBag = JsonSerializer.Deserialize<List<EquipmentItem>>(bagEl.GetRawText(), BuildJson);
                if (parsedBag is not null) candidates = parsedBag;
            }
            else
            {
                candidates = ch.BagCandidates;
            }
        }
        else if (demoMode)
        {
            // Explicit opt-in Demo Mode (NEVER used on normal requests!)
            var level = doc != null && doc.TryGetValue("level", out var lEl) && lEl.TryGetInt32(out var lv) ? Math.Clamp(lv, 1, 100) : 8;
            unspent = doc != null && doc.TryGetValue("unspentPassivePoints", out var uEl) && uEl.TryGetInt32(out var up) ? Math.Clamp(up, 0, 120) : 3;
            ch = new CharacterState
            {
                Name = "DemoCharacter",
                ProfileId = bp.Id,
                ClassName = bp.ClassName,
                Level = level,
                Act = level <= 16 ? 1 : 2,
                AreaCode = "G1_2",
                BaseAttributes = new AttributeSet(Strength: 24, Dexterity: 42, Intelligence: 22),
                AvailablePassivePoints = unspent,
                DataSource = "demo",
                ObservedAtUtc = DateTimeOffset.UtcNow,
            };
            if (!string.IsNullOrWhiteSpace(bp.PassiveTree.ClassStartNodeId))
                ch.AllocatedPassiveIds.Add(bp.PassiveTree.ClassStartNodeId);
            candidates =
            [
                new()
                {
                    Id = "demo_bow_upgrade",
                    Name = "Shortbow of Lightning (Demo Sample)",
                    Slot = EquipmentSlot.MainHand,
                    ItemType = "Bow",
                    ItemLevel = Math.Max(4, level),
                    RequiredLevel = Math.Max(1, level - 2),
                    RequiredAttributes = new AttributeSet(Dexterity: 20),
                    Stats = new StatBlock { FlatAddedAttackDamage = 28, IncreasedDamagePct = 35, AttackSpeedPct = 12 },
                },
                new()
                {
                    Id = "demo_boots_ms",
                    Name = "Rawhide Boots of Fleetness (Demo Sample)",
                    Slot = EquipmentSlot.Boots,
                    ItemType = "Boots",
                    ItemLevel = Math.Max(4, level),
                    RequiredLevel = Math.Max(1, level - 2),
                    Stats = new StatBlock { Life = 32, ColdRes = 18, MovementSpeedPct = 15 },
                },
            ];
        }
        else if (importedClone is not null)
        {
            ch = importedClone;
            unspent = doc != null && doc.TryGetValue("unspentPassivePoints", out var uEl) && uEl.TryGetInt32(out var up) ? Math.Clamp(up, 0, 120) : ch.AvailablePassivePoints;
            candidates = ch.BagCandidates;
        }
        else
        {
            // Honest host-snapshot / minimal request state: NEVER fabricate demo items, gems, or inflated attributes!
            var hostState = _state();
            var level = doc != null && doc.TryGetValue("level", out var lEl) && lEl.TryGetInt32(out var lv)
                ? Math.Clamp(lv, 1, 100)
                : (hostState.AreaLevel > 0 ? hostState.AreaLevel : 1);
            unspent = doc != null && doc.TryGetValue("unspentPassivePoints", out var uEl) && uEl.TryGetInt32(out var up) ? Math.Clamp(up, 0, 120) : 0;
            ch = new CharacterState
            {
                Name = "",
                ProfileId = bp.Id,
                ClassName = bp.ClassName,
                Level = level,
                Act = level <= 16 ? 1 : 2,
                AreaCode = hostState.AreaCode ?? "",
                BaseAttributes = bp.BaseAttributes with { },
                AvailablePassivePoints = unspent,
                DataSource = hostState.InGame ? "host_snapshot" : "unknown",
                ObservedAtUtc = hostState.InGame ? DateTimeOffset.UtcNow : null,
                KnownMissingFields = new HashSet<string>(["EquippedItems", "OwnedGems", "CompletedMilestones"], StringComparer.OrdinalIgnoreCase),
            };
            if (!string.IsNullOrWhiteSpace(bp.PassiveTree.ClassStartNodeId))
                ch.AllocatedPassiveIds.Add(bp.PassiveTree.ClassStartNodeId);
        }

        var computedStats = StatCalculator.Compute(bp, ch);
        var plan = AutoProgressionPlanner.BuildPlan(bp, ch, candidates, activeCombat.Progression, unspent, ch.AvailableAscendancyPoints);
        var bossCode = doc != null && doc.TryGetValue("bossPattern", out var bpEl) ? bpEl.GetString() ?? "" : "";
        var bossProf = BossStrategyRegistry.Match(bossCode, ch.AreaCode);
        var (execStage, _) = StageResolver.Resolve(bp, ch);
        var readiness = CombatPowerAndBossEvaluator.EvaluateBossReadiness(
            bp, ch, bossProf.Id, bossProf.NameZh, bossProf.PrimaryElement,
            execStage.TargetLife, execStage.TargetColdRes, Math.Max(20.0, ch.Level * 6.0),
            candidates, unspent);
        var scopeKey = !string.IsNullOrWhiteSpace(ch.CharacterId)
            ? ch.ResolveCharacterScopeKey()
            : _combatHub.ActiveCharacterScopeKey;

        WriteBuildJson(ctx, new
        {
            ok = true,
            demoMode,
            dataSource = ch.DataSource,
            observedAtUtc = ch.ObservedAtUtc,
            areaCode = ch.AreaCode,
            characterName = ch.Name,
            characterScopeKey = scopeKey,
            combatProfileId = activeCombat.Id,
            buildProfileId = bp.Id,
            directDps = Math.Round(computedStats.DirectDps, 1),
            minionDps = Math.Round(computedStats.MinionDps, 1),
            activePersistentMinionCap = computedStats.ActivePersistentMinionCap,
            minionObservationState = ch.MinionObservationState,
            minionRoster = ch.MinionRoster,
            stateVersion = ch.StateVersion,
            configVersion = cfgVer,
            missingFields = plan.MissingFields,
            plan,
            combatPower = plan.CombatPower,
            bossReadiness = readiness,
        });
    }

    private void HandleBossReadinessEndpoint(HttpListenerContext ctx, NameValueCollection q)
    {
        var doc = DeserializeBody(ctx);
        var activeCombat = _combatHub.ResolveActiveProfile(out var cfgVer, out _);
        var importedClone = _combatHub.GetImportedCharacterClone();
        var bp = ResolveBuildProfileForRequest(doc, q, activeCombat, importedClone);
        if (bp is null)
        {
            WriteBuildJson(ctx, new { ok = false, error = "No build profiles loaded" }, 404);
            return;
        }

        CharacterState ch;
        if (doc != null && doc.TryGetValue("character", out var chEl) && chEl.ValueKind == JsonValueKind.Object)
            ch = BuildSerialization.ImportCharacterJson(chEl.GetRawText(), bp);
        else if (importedClone is not null)
            ch = importedClone;
        else
            ch = new CharacterState
            {
                ProfileId = bp.Id,
                ClassName = bp.ClassName,
                Level = 1,
                Act = 1,
                DataSource = "unknown",
                KnownMissingFields = new HashSet<string>(["EquippedItems", "OwnedGems", "CompletedMilestones"], StringComparer.OrdinalIgnoreCase)
            };

        var bossPat = doc != null && doc.TryGetValue("bossPattern", out var bpEl) ? bpEl.GetString() ?? "" : "";
        var bossProf = BossStrategyRegistry.Match(bossPat, ch.AreaCode);
        var stageRes = StageResolver.ResolveDetailed(bp, ch);
        var computedStats = StatCalculator.Compute(bp, ch);
        var report = CombatPowerAndBossEvaluator.EvaluateBossReadiness(
            bp, ch, bossProf.Id, bossProf.NameZh, bossProf.PrimaryElement,
            stageRes.ExecutableStage.TargetLife, stageRes.ExecutableStage.TargetColdRes,
            Math.Max(20.0, ch.Level * 6.0), ch.BagCandidates, ch.AvailablePassivePoints);
        var scopeKey = !string.IsNullOrWhiteSpace(ch.CharacterId)
            ? ch.ResolveCharacterScopeKey()
            : _combatHub.ActiveCharacterScopeKey;

        WriteBuildJson(ctx, new
        {
            ok = true,
            demoMode = false,
            characterScopeKey = scopeKey,
            combatProfileId = activeCombat.Id,
            buildProfileId = bp.Id,
            directDps = Math.Round(computedStats.DirectDps, 1),
            minionDps = Math.Round(computedStats.MinionDps, 1),
            activePersistentMinionCap = computedStats.ActivePersistentMinionCap,
            minionObservationState = ch.MinionObservationState,
            stateVersion = ch.StateVersion,
            configVersion = cfgVer,
            report,
        });
    }

    private bool TryHandleInputAndPluginEndpoint(HttpListenerContext ctx, string path, string method)
    {
        switch (path)
        {
            case "/api/input/status":
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(ctx, new { ok = false, error = "GET required" }, 405);
                    return true;
                }

                var status = _getInputStatus is not null
                    ? _getInputStatus()
                    : BuildFallbackInputStatus();
                WriteJson(ctx, status);
                return true;
            }

            case "/api/input/mode":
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

                JsonDocument doc;
                try
                {
                    doc = JsonDocument.Parse(body);
                }
                catch (JsonException ex)
                {
                    WriteJson(ctx, new { ok = false, error = $"Invalid JSON: {ex.Message}" }, 400);
                    return true;
                }

                using (doc)
                {
                    if (doc.RootElement.ValueKind != JsonValueKind.Object)
                    {
                        WriteJson(ctx, new { ok = false, error = "Payload must be a JSON object." }, 400);
                        return true;
                    }

                    var root = doc.RootElement;
                    var curMode = Enum.TryParse<InputExecutionMode>(_settings.InputExecutionMode, ignoreCase: true, out var parsedCur)
                        ? parsedCur
                        : InputExecutionMode.HybridBackgroundKeys;
                    var mode = curMode;
                    if (TryGetJsonPropertyIgnoreCase(root, "mode", out var modeEl) && modeEl.ValueKind == JsonValueKind.String)
                    {
                        var modeRaw = modeEl.GetString() ?? "";
                        if (!Enum.TryParse<InputExecutionMode>(modeRaw, ignoreCase: true, out mode))
                        {
                            WriteJson(ctx, new
                            {
                                ok = false,
                                error = $"Invalid input execution mode '{modeRaw}'. Use ForegroundShared, BackgroundMessage, HybridBackgroundKeys, or RemoteWorker."
                            }, 400);
                            return true;
                        }
                    }

                    var autoFocus = _settings.AutoFocusOnStart;
                    if (TryGetJsonPropertyIgnoreCase(root, "autoFocusOnStart", out var afEl)
                        && (afEl.ValueKind == JsonValueKind.True || afEl.ValueKind == JsonValueKind.False))
                    {
                        autoFocus = afEl.GetBoolean();
                    }

                    var restoreCursor = _settings.RestoreCursorAfterClick;
                    if (TryGetJsonPropertyIgnoreCase(root, "restoreCursorAfterClick", out var rcEl)
                        && (rcEl.ValueKind == JsonValueKind.True || rcEl.ValueKind == JsonValueKind.False))
                    {
                        restoreCursor = rcEl.GetBoolean();
                    }

                    var remoteEndpoint = _settings.RemoteInputEndpoint;
                    if (TryGetJsonPropertyIgnoreCase(root, "remoteEndpoint", out var epEl) && epEl.ValueKind == JsonValueKind.String)
                    {
                        var epVal = epEl.GetString()?.Trim();
                        remoteEndpoint = string.IsNullOrWhiteSpace(epVal) ? "http://127.0.0.1:7788" : epVal;
                    }

                    var remoteToken = _settings.RemoteInputToken ?? "";
                    if (TryGetJsonPropertyIgnoreCase(root, "remoteToken", out var tkEl) && tkEl.ValueKind == JsonValueKind.String)
                    {
                        remoteToken = tkEl.GetString() ?? "";
                    }

                    var opts = new InputExecutionOptions(
                        Mode: mode,
                        AutoFocusOnStart: autoFocus,
                        RestoreCursorAfterClick: restoreCursor,
                        RemoteEndpoint: string.IsNullOrWhiteSpace(remoteEndpoint) ? "http://127.0.0.1:7788" : remoteEndpoint.Trim(),
                        RemoteToken: remoteToken);

                    object status;
                    if (_updateInputOptions is not null)
                    {
                        status = _updateInputOptions(opts);
                    }
                    else
                    {
                        _settings.WithLock(s =>
                        {
                            s.InputExecutionMode = opts.Mode.ToString();
                            s.AutoFocusOnStart = opts.AutoFocusOnStart;
                            s.RestoreCursorAfterClick = opts.RestoreCursorAfterClick;
                            s.RemoteInputEndpoint = opts.RemoteEndpoint;
                            s.RemoteInputToken = opts.RemoteToken;
                        });
                        _settings.Save();
                        status = BuildFallbackInputStatus();
                    }

                    WriteJson(ctx, new { ok = true, mode = opts.Mode.ToString(), status });
                    return true;
                }
            }

            case "/api/plugins/progression/status":
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(ctx, new { ok = false, error = "GET required" }, 405);
                    return true;
                }

                var status = _getProgressionPluginStatus is not null
                    ? _getProgressionPluginStatus()
                    : new
                    {
                        enabled = _settings.EnableAutoProgressionPlugin,
                        attached = false,
                        active = false,
                    };
                WriteJson(ctx, status);
                return true;
            }

            case "/api/plugins/progression/toggle":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(ctx, new { ok = false, error = "POST required" }, 405);
                    return true;
                }

                var doc = DeserializeBody(ctx);
                var enabled = !_settings.EnableAutoProgressionPlugin;
                if (doc != null)
                {
                    foreach (var kv in doc)
                    {
                        if (string.Equals(kv.Key, "enabled", StringComparison.OrdinalIgnoreCase)
                            && (kv.Value.ValueKind == JsonValueKind.True || kv.Value.ValueKind == JsonValueKind.False))
                        {
                            enabled = kv.Value.GetBoolean();
                            break;
                        }
                    }
                }

                object status;
                if (_setProgressionPluginEnabled is not null)
                {
                    status = _setProgressionPluginEnabled(enabled);
                }
                else
                {
                    _settings.WithLock(s => s.EnableAutoProgressionPlugin = enabled);
                    _settings.Save();
                    status = new { enabled, attached = false, active = false };
                }

                WriteJson(ctx, new { ok = true, enabled, status });
                return true;
            }

            default:
                return false;
        }
    }

    private object BuildFallbackInputStatus()
    {
        InputExecutionMode mode = InputExecutionMode.HybridBackgroundKeys;
        bool autoFocus = false;
        bool restoreCursor = true;
        string endpoint = "http://127.0.0.1:7788";
        bool hasToken = false;

        _settings.WithLock(s =>
        {
            if (Enum.TryParse<InputExecutionMode>(s.InputExecutionMode, ignoreCase: true, out var parsed))
                mode = parsed;
            autoFocus = s.AutoFocusOnStart;
            restoreCursor = s.RestoreCursorAfterClick;
            endpoint = string.IsNullOrWhiteSpace(s.RemoteInputEndpoint) ? "http://127.0.0.1:7788" : s.RemoteInputEndpoint.Trim();
            hasToken = !string.IsNullOrWhiteSpace(s.RemoteInputToken);
        });

        var caps = mode switch
        {
            InputExecutionMode.ForegroundShared => InputCapabilities.Foreground(restoreCursor),
            InputExecutionMode.BackgroundMessage => InputCapabilities.BackgroundMsg,
            InputExecutionMode.RemoteWorker => InputCapabilities.Remote(endpoint),
            _ => InputCapabilities.Hybrid(restoreCursor),
        };

        return new
        {
            mode = mode.ToString(),
            autoFocusOnStart = autoFocus,
            restoreCursorAfterClick = restoreCursor,
            remoteEndpoint = endpoint,
            hasRemoteToken = hasToken,
            remoteHealthy = false,
            remoteDetail = "",
            remoteSent = 0L,
            remoteErrors = 0L,
            hasGameWindow = false,
            capabilities = new
            {
                requiresForegroundFocus = caps.RequiresForegroundFocus,
                requiresMouseForegroundFocus = caps.RequiresMouseForegroundFocus,
                occupiesPhysicalMouse = caps.OccupiesPhysicalMouse,
                occupiesPhysicalKeyboard = caps.OccupiesPhysicalKeyboard,
                supportsBackgroundKeyboard = caps.SupportsBackgroundKeyboard,
                supportsBackgroundMouse = caps.SupportsBackgroundMouse,
                supportsCursorRestore = caps.SupportsCursorRestore,
                summaryZh = caps.SummaryZh,
                summaryEn = caps.SummaryEn,
            },
        };
    }

    private static Dictionary<string, JsonElement>? DeserializeBody(HttpListenerContext ctx)
    {
        var body = ReadBody(ctx);
        if (string.IsNullOrWhiteSpace(body)) return null;
        try { return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(body); }
        catch { return null; }
    }

    private static object FormatMemoryItemJson(MemoryItemSnapshot item) => new
    {
        entityAddress = $"0x{item.EntityAddress:X}",
        serverSlotId = item.ServerSlotId,
        col = item.Col,
        row = item.Row,
        cellsW = item.CellsW,
        cellsH = item.CellsH,
        metadata = item.Metadata,
        displayName = item.DisplayName,
        baseId = item.BaseId,
        stackSize = item.StackSize,
        rarity = item.Rarity.ToString(),
        isIdentified = item.IsIdentified,
        itemLevel = item.ItemLevel,
        requiredLevel = item.RequiredLevel,
        gemLevel = item.GemLevel,
        isQuestItem = item.IsQuestItem,
        isPermanentQuestConsumable = item.IsPermanentQuestConsumable,
        isEquipment = item.IsEquipment,
        isSellableGear = item.IsSellableGear,
        isDisenchantableGear = item.IsDisenchantableGear,
        isCurrency = item.IsCurrency,
        isSkillGem = item.IsSkillGem,
        isFlask = item.IsFlask,
        currentCharges = item.CurrentCharges,
        maxCharges = item.MaxCharges,
        chargesPerUse = item.ChargesPerUse,
        usesRemaining = item.UsesRemaining,
        canUseFlask = item.CanUseFlask,
        implicitMods = item.ImplicitMods.Select(m => new { modId = m.ModId, values = m.Values }).ToArray(),
        explicitMods = item.ExplicitMods.Select(m => new { modId = m.ModId, values = m.Values }).ToArray(),
    };

    private static object FormatPersistentInventoryJson(PersistentInventorySnapshot pinv, bool includeOk) => new
    {
        ok = includeOk ? (bool?)true : null,
        hasData = pinv.HasData,
        bagWidth = pinv.BagWidth,
        bagHeight = pinv.BagHeight,
        occupiedBagCells = pinv.OccupiedBagCells,
        totalBagCells = pinv.TotalBagCells,
        freeBagCells = pinv.FreeBagCells,
        bagFillRatio = pinv.BagFillRatio,
        canFit2x2 = pinv.CanFitRect(2, 2),
        canFit2x3 = pinv.CanFitRect(2, 3),
        scrollsOfWisdom = pinv.CountScrollsOfWisdom(),
        lifeFlaskUsesRemaining = pinv.LifeFlaskUsesRemaining,
        manaFlaskUsesRemaining = pinv.ManaFlaskUsesRemaining,
        hasUsableLifeFlask = pinv.HasUsableLifeFlask,
        hasUsableManaFlask = pinv.HasUsableManaFlask,
        hasCursorItem = pinv.HasCursorItem,
        cursorItem = pinv.CursorItem is { } cur ? FormatMemoryItemJson(cur) : null,
        consumableQuestRewards = pinv.GetConsumableQuestRewards().Select(FormatMemoryItemJson).ToArray(),
        backpackItems = pinv.BackpackItems.Select(FormatMemoryItemJson).ToArray(),
        equippedItems = pinv.EquippedItems.ToDictionary(kv => kv.Key, kv => FormatMemoryItemJson(kv.Value)),
        flaskItems = pinv.FlaskItems.Select(FormatMemoryItemJson).ToArray(),
        equippedSkillGems = pinv.EquippedSkillGems.Select(FormatMemoryItemJson).ToArray(),
    };

    private static object FormatWorldMapJson(WorldMapSnapshot wm, bool includeOk) => new
    {
        ok = includeOk ? (bool?)true : null,
        hasData = wm.HasData,
        isWorldScreenOpen = wm.IsWorldScreenOpen,
        activeActIndex = wm.ActiveActIndex,
        canvasWidth = wm.CanvasWidth,
        canvasHeight = wm.CanvasHeight,
        completedQuestCount = wm.CompletedQuestCount,
        unlockedWaypointCount = wm.UnlockedWaypointCount,
        quests = wm.Quests.Select(q => new
        {
            title = q.Title,
            status = q.Status,
            isCompleted = q.IsCompleted,
        }).ToArray(),
        pins = wm.Pins.Select(p => new
        {
            areaCode = p.AreaCode,
            areaName = p.AreaName,
            act = p.Act,
            isTown = p.IsTown,
            hasWaypoint = p.HasWaypoint,
            isWaypointUnlocked = p.IsWaypointUnlocked,
            isVisible = p.IsVisible,
            absX = p.AbsX,
            absY = p.AbsY,
            width = p.Width,
            height = p.Height,
            hasSubIcon = p.HasSubIcon,
            isSubIconVisible = p.IsSubIconVisible,
            subIconAbsX = p.SubIconAbsX,
            subIconAbsY = p.SubIconAbsY,
            subIconWidth = p.SubIconWidth,
            subIconHeight = p.SubIconHeight,
        }).ToArray(),
    };

    private static object FormatSanctumHudJson(SanctumHudSnapshot sh) => new
    {
        hasData = sh.HasData,
        honourCur = sh.HonourCur,
        honourMax = sh.HonourMax,
        honourPct = sh.HonourPct,
        sacredWater = sh.SacredWater,
        bronzeKeys = sh.BronzeKeys,
        silverKeys = sh.SilverKeys,
        goldKeys = sh.GoldKeys,
        afflictions = sh.Afflictions,
    };

    private static object FormatTelemetryJson(SessionTelemetrySnapshot t, bool includeOk) => new
    {
        ok = includeOk ? (bool?)true : null,
        hasData = t.HasData,
        characterName = t.CharacterName,
        level = t.Level,
        currentXp = t.CurrentXp,
        levelStartXp = t.LevelStartXp,
        nextLevelXp = t.NextLevelXp,
        xpIntoLevel = t.XpIntoLevel,
        xpRequiredForLevel = t.XpRequiredForLevel,
        xpToNextLevel = t.XpToNextLevel,
        levelProgressPct = Math.Round(t.LevelProgressPct, 2),
        sessionStartXp = t.SessionStartXp,
        sessionXpGained = t.SessionXpGained,
        sessionXpLost = t.SessionXpLost,
        netSessionXp = t.NetSessionXp,
        totalXpGained = t.TotalXpGained,
        xpPerHour = Math.Round(t.XpPerHour, 1),
        recentXpPerHour = Math.Round(t.RecentXpPerHour, 1),
        etaNextLevelMinutes = t.EtaNextLevelMinutes.HasValue ? Math.Round(t.EtaNextLevelMinutes.Value, 1) : (double?)null,
        sessionDeaths = t.SessionDeaths,
        totalDeaths = t.TotalDeaths,
        lastDeathUtc = t.LastDeathUtc,
        lastDeathArea = t.LastDeathArea,
        recentDeaths = t.RecentDeaths.Select(d => new
        {
            utc = d.Utc,
            areaCode = d.AreaCode,
            level = d.Level,
            xpAtDeath = d.XpAtDeath,
        }).ToArray(),
        sessionStartedUtc = t.SessionStartedUtc,
        sessionWallSeconds = Math.Round(t.SessionWallSeconds, 1),
        sessionOnlineSeconds = Math.Round(t.SessionOnlineSeconds, 1),
        totalOnlineSeconds = Math.Round(t.TotalOnlineSeconds, 1),
        currentAreaSeconds = Math.Round(t.CurrentAreaSeconds, 1),
        clientUptimeSeconds = Math.Round(t.ClientUptimeSeconds, 1),
        lifePhase = t.LifePhase.ToString(),
    };

    private static object FormatCharacterMemoryJson(CharacterMemorySnapshot cm, bool includeOk)
    {
        var xpProg = cm.HasData && cm.Level > 0
            ? ExperienceTable.ComputeProgress(cm.Level, cm.Experience)
            : default;
        return new
        {
            ok = includeOk ? (bool?)true : null,
            hasData = cm.HasData,
            name = cm.Name,
            level = cm.Level,
            experience = cm.Experience,
            levelStartXp = xpProg.LevelStartXp,
            nextLevelXp = xpProg.NextLevelXp,
            xpToNextLevel = xpProg.XpToNextLevel,
            xpProgressPct = Math.Round(xpProg.ProgressPct, 2),
            strength = cm.Strength,
            dexterity = cm.Dexterity,
            intelligence = cm.Intelligence,
            maxLife = cm.MaxLife,
            maxMana = cm.MaxMana,
            maxEnergyShield = cm.MaxEnergyShield,
            maxSpirit = cm.MaxSpirit,
            fireResistance = cm.FireResistance,
            coldResistance = cm.ColdResistance,
            lightningResistance = cm.LightningResistance,
            chaosResistance = cm.ChaosResistance,
            armourRating = cm.ArmourRating,
            estimatedPhysReductionPct = cm.EstimatedPhysReductionPct,
            evasionPct = cm.EvasionPct,
            blockChancePct = cm.BlockChancePct,
            isLifeFlaskActive = cm.IsLifeFlaskActive,
            isManaFlaskActive = cm.IsManaFlaskActive,
            hasDangerousAilment = cm.HasDangerousAilment,
            questFlagBitsetBytes = cm.QuestFlagBitset.Length,
            questFlagBits = cm.CompletedQuestFlagBitsCount,
            waypointBitsetBytes = cm.WaypointBitset.Length,
            waypointBits = cm.UnlockedWaypointBitsCount,
            rawStatCount = cm.RawStats.Count,
            deployedObjectCount = cm.DeployedObjectCount,
            activeActionSkills = cm.ActiveActionSkills ?? Array.Empty<string>(),
            actorSkills = (cm.ActorSkills ?? Array.Empty<MemoryActorSkillSnapshot>()).Select(s => new
            {
                skillId = s.SkillId,
                grantedEffectId = s.GrantedEffectId,
                actionType = s.ActionType,
                level = s.Level,
                castTimeMs = s.CastTimeMs,
            }).ToArray(),
            deployedObjects = (cm.DeployedObjects ?? Array.Empty<MemoryDeployedObjectSnapshot>()).Select(d => new
            {
                skillId = d.SkillId,
                skillName = d.SkillName,
                objectId = d.ObjectId,
                instanceIndex = d.InstanceIndex,
            }).ToArray(),
            activeBuffs = cm.ActiveBuffs.Select(b => new
            {
                name = b.Name,
                maxTime = b.MaxTime,
                timeLeft = b.TimeLeft,
                charges = b.Charges,
                isPermanent = b.IsPermanent,
            }).ToArray(),
        };
    }

    private static object BuildCombatAutomationPayload(CombatStrategyProfile profile, int configVersion)
    {
        var auto = profile.Automation ?? new CombatAutomationPolicy();
        var prog = profile.Progression ?? new AutoProgressionPolicy();
        return new
        {
            ok = true,
            profileId = profile.Id,
            configVersion,
            autoTownOnFullBag = auto.AutoTownOnFullBag,
            autoSellInTown = auto.AutoSellInTown,
            autoDisenchantInTown = auto.AutoDisenchantInTown,
            autoOpenChests = auto.AutoOpenChests,
            autoAllocatePassives = prog.AutoAllocatePassives,
            autoEquipUpgrades = prog.AutoEquipUpgrades,
            autoCutAndEquipGems = auto.AutoCutAndEquipGems,
            autoUseConsumableRewards = auto.AutoUseConsumableRewards,
            autoLootEnabled = auto.AutoLootEnabled,
            lootQuestItems = auto.LootQuestItems,
            lootCurrency = auto.LootCurrency,
            lootGems = auto.LootGems,
            lootGold = auto.LootGold,
            lootEquipment = auto.LootEquipment,
            lootFlasks = auto.LootFlasks,
            lootWhitelist = auto.LootWhitelist ?? new List<string>(),
            lootBlacklist = auto.LootBlacklist ?? new List<string>(),
        };
    }

    private static void ApplyAutomationPatch(CombatStrategyProfile profile, Dictionary<string, JsonElement> doc)
    {
        var auto = profile.Automation ??= new CombatAutomationPolicy();
        var prog = profile.Progression ??= new AutoProgressionPolicy();

        if (TryReadBoolField(doc, "autoTownOnFullBag", out var v)) auto.AutoTownOnFullBag = v;
        if (TryReadBoolField(doc, "autoSellInTown", out v)) auto.AutoSellInTown = v;
        if (TryReadBoolField(doc, "autoDisenchantInTown", out v)) auto.AutoDisenchantInTown = v;
        if (TryReadBoolField(doc, "autoOpenChests", out v)) auto.AutoOpenChests = v;
        if (TryReadBoolField(doc, "autoAllocatePassives", out v)) prog.AutoAllocatePassives = v;
        if (TryReadBoolField(doc, "autoEquipUpgrades", out v)) prog.AutoEquipUpgrades = v;
        if (TryReadBoolField(doc, "autoCutAndEquipGems", out v)) auto.AutoCutAndEquipGems = v;
        if (TryReadBoolField(doc, "autoUseConsumableRewards", out v)) auto.AutoUseConsumableRewards = v;
        if (TryReadBoolField(doc, "autoLootEnabled", out v)) auto.AutoLootEnabled = v;
        if (TryReadBoolField(doc, "lootQuestItems", out v)) auto.LootQuestItems = v;
        if (TryReadBoolField(doc, "lootCurrency", out v)) auto.LootCurrency = v;
        if (TryReadBoolField(doc, "lootGems", out v)) auto.LootGems = v;
        if (TryReadBoolField(doc, "lootGold", out v)) auto.LootGold = v;
        if (TryReadBoolField(doc, "lootEquipment", out v)) auto.LootEquipment = v;
        if (TryReadBoolField(doc, "lootFlasks", out v)) auto.LootFlasks = v;

        if (TryReadStringListField(doc, "lootWhitelist", out var wl))
            auto.LootWhitelist = CombatProfileStore.NormalizeItemList(wl);
        if (TryReadStringListField(doc, "lootBlacklist", out var bl))
            auto.LootBlacklist = CombatProfileStore.NormalizeItemList(bl);
    }

    private static bool TryGetFieldIgnoreCase(Dictionary<string, JsonElement> doc, string key, out JsonElement element)
    {
        if (doc.TryGetValue(key, out element))
            return true;
        foreach (var kv in doc)
        {
            if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                element = kv.Value;
                return true;
            }
        }
        element = default;
        return false;
    }

    private static bool TryReadBoolField(Dictionary<string, JsonElement> doc, string key, out bool value)
    {
        if (TryGetFieldIgnoreCase(doc, key, out var el) && el.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            value = el.GetBoolean();
            return true;
        }
        value = false;
        return false;
    }

    private static bool TryReadStringListField(Dictionary<string, JsonElement> doc, string key, out List<string> items)
    {
        items = new List<string>();
        if (!TryGetFieldIgnoreCase(doc, key, out var el))
            return false;

        if (el.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in el.EnumerateArray())
            {
                if (child.ValueKind == JsonValueKind.String)
                {
                    var s = child.GetString();
                    if (!string.IsNullOrWhiteSpace(s))
                        items.Add(s);
                }
            }
            return true;
        }

        if (el.ValueKind == JsonValueKind.String)
        {
            var raw = el.GetString() ?? "";
            var split = raw.Split([',', '，', ';', '；', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            items.AddRange(split);
            return true;
        }

        return false;
    }

    private sealed class PostmortemDumpRequest
    {
        public string? Reason { get; set; }
        public string? Kind { get; set; }
    }

    private sealed class PostmortemWindowRequest
    {
        public string? Id { get; set; }
        public long? MaxWindowMs { get; set; }
    }

    private sealed class PostmortemCounterfactualRequest
    {
        public string? Id { get; set; }
        public string? BaselineProfileId { get; set; }
        public string? CandidateProfileId { get; set; }
        public CombatStrategyProfile? CandidateProfile { get; set; }
        public long? MaxWindowMs { get; set; }
    }

    private sealed class PostmortemRegressionRunRequest
    {
        public string? ProfileId { get; set; }
    }

    private sealed class PostmortemPatchProposeRequest
    {
        public string? IncidentId { get; set; }
        public string? TargetKind { get; set; }
        public string? TargetName { get; set; }
        public JsonElement? PatchedContent { get; set; }
        public string? Description { get; set; }
        public string? DescriptionZh { get; set; }
        public string? BaselineProfileId { get; set; }
    }

    private sealed class PostmortemPatchActionRequest
    {
        public string? PatchId { get; set; }
        public string? Id { get; set; }
    }

    private sealed class AciBreakpointRequest
    {
        public int Line { get; set; }
        public string? Condition { get; set; }
        public bool Remove { get; set; }
    }

    private sealed class AciEvalRequest
    {
        public string? Expression { get; set; }
        public int? TimeoutMs { get; set; }
    }

    private static bool TryReadPostmortemBody<T>(HttpListenerContext ctx, out T? payload)
    {
        payload = default;
        var body = ReadBody(ctx);
        if (string.IsNullOrWhiteSpace(body))
            return true;
        try
        {
            payload = JsonSerializer.Deserialize<T>(body, PostmortemJson);
            return true;
        }
        catch (JsonException ex)
        {
            WritePostmortemJson(ctx, new { ok = false, error = $"Invalid JSON: {ex.Message}" }, 400);
            return false;
        }
    }

    private string ResolveBlackboxIncidentsDir()
        => !string.IsNullOrWhiteSpace(_flightRecorder?.Store.DirectoryPath)
            ? _flightRecorder.Store.DirectoryPath
            : Path.Combine(AppContext.BaseDirectory, "config", "incidents");

    private bool TryHandleBossLabEndpoint(HttpListenerContext ctx, string path, string method, NameValueCollection q)
    {
        switch (path)
        {
            case "/api/boss-lab/catalog":
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WritePostmortemJson(ctx, new { error = "GET required" }, 405);
                    return true;
                }
                WritePostmortemJson(ctx, BossArenaTrainingLab.BuildWebCatalog());
                return true;
            }

            case "/api/boss-lab/run":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WritePostmortemJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }
                if (!TryReadPostmortemBody<BossVisualReplayRequest>(ctx, out var req))
                    return true;
                try
                {
                    var safeReq = (req ?? new BossVisualReplayRequest()) with { CustomModulesPath = null };
                    var replay = BossArenaTrainingLab.RunVisualReplay(safeReq);
                    TryWrite(ctx, 200, "application/json", BossArenaTrainingLab.SerializeReplayJson(replay));
                }
                catch (ArgumentException ex)
                {
                    WritePostmortemJson(ctx, new { ok = false, error = ex.Message }, 400);
                }
                return true;
            }

            case "/api/boss-lab/blackboxes":
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WritePostmortemJson(ctx, new { error = "GET required" }, 405);
                    return true;
                }
                var limit = int.TryParse(q["limit"], out var parsedLimit) ? Math.Clamp(parsedLimit, 1, 200) : 50;
                WritePostmortemJson(ctx, BossArenaTrainingLab.ListBlackboxes(ResolveBlackboxIncidentsDir(), limit));
                return true;
            }

            case "/api/boss-lab/blackbox":
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WritePostmortemJson(ctx, new { error = "GET required" }, 405);
                    return true;
                }
                var id = q["id"]?.Trim();
                if (string.IsNullOrWhiteSpace(id))
                {
                    WritePostmortemJson(ctx, new { ok = false, error = "missing id" }, 400);
                    return true;
                }
                var replay = BossArenaTrainingLab.LoadBlackboxReplay(ResolveBlackboxIncidentsDir(), id);
                if (replay is null)
                {
                    WritePostmortemJson(ctx, new { ok = false, error = "blackbox not found", id }, 404);
                    return true;
                }
                TryWrite(ctx, 200, "application/json", BossArenaTrainingLab.SerializeReplayJson(replay));
                return true;
            }

            default:
                return false;
        }
    }

    private bool TryHandlePostmortemAndAciDebugEndpoint(HttpListenerContext ctx, string path, string method, NameValueCollection q)
    {
        if (_postmortemRepair is null)
        {
            WritePostmortemJson(ctx, new { error = "postmortem service unavailable" }, 503);
            return true;
        }

        switch (path)
        {
            case "/api/postmortem/status":
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WritePostmortemJson(ctx, new { error = "GET required" }, 405);
                    return true;
                }
                if (_flightRecorder is null)
                {
                    WritePostmortemJson(ctx, new { error = "postmortem service unavailable" }, 503);
                    return true;
                }
                WritePostmortemJson(ctx, _flightRecorder.GetStatusSnapshot());
                return true;
            }

            case "/api/postmortem/incidents":
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WritePostmortemJson(ctx, new { error = "GET required" }, 405);
                    return true;
                }
                if (_flightRecorder is null)
                {
                    WritePostmortemJson(ctx, new { error = "postmortem service unavailable" }, 503);
                    return true;
                }
                var limit = int.TryParse(q["limit"], out var parsedLimit) ? Math.Clamp(parsedLimit, 1, 500) : 50;
                WritePostmortemJson(ctx, _flightRecorder.Store.List(limit));
                return true;
            }

            case "/api/postmortem/dump":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WritePostmortemJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }
                if (_flightRecorder is null)
                {
                    WritePostmortemJson(ctx, new { error = "postmortem service unavailable" }, 503);
                    return true;
                }
                if (!TryReadPostmortemBody<PostmortemDumpRequest>(ctx, out var req))
                    return true;

                var kind = IncidentTriggerKind.ManualDump;
                if (!string.IsNullOrWhiteSpace(req?.Kind)
                    && !Enum.TryParse<IncidentTriggerKind>(req.Kind.Trim(), ignoreCase: true, out kind))
                {
                    WritePostmortemJson(ctx, new { error = $"invalid kind: {req.Kind}" }, 400);
                    return true;
                }
                var reason = string.IsNullOrWhiteSpace(req?.Reason) ? "manual dump" : req.Reason.Trim();
                var bundle = _flightRecorder.DumpNow(kind, reason);
                WritePostmortemJson(ctx, bundle);
                return true;
            }

            case "/api/postmortem/inspect":
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WritePostmortemJson(ctx, new { error = "GET required" }, 405);
                    return true;
                }
                var id = q["id"]?.Trim();
                if (string.IsNullOrWhiteSpace(id))
                {
                    WritePostmortemJson(ctx, new { error = "missing id" }, 400);
                    return true;
                }
                var lookbackMs = long.TryParse(q["lookbackMs"], out var lb) ? Math.Clamp(lb, 250, 60_000) : 5000L;
                var result = _postmortemRepair.InspectIncident(id, lookbackMs);
                if (result is null)
                {
                    WritePostmortemJson(ctx, new { error = "incident not found", id }, 404);
                    return true;
                }
                WritePostmortemJson(ctx, result);
                return true;
            }

            case "/api/postmortem/timetravel":
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WritePostmortemJson(ctx, new { error = "GET required" }, 405);
                    return true;
                }
                var id = q["id"]?.Trim();
                if (string.IsNullOrWhiteSpace(id))
                {
                    WritePostmortemJson(ctx, new { error = "missing id" }, 400);
                    return true;
                }
                var lookbackMs = long.TryParse(q["lookbackMs"], out var lb) ? Math.Clamp(lb, 250, 60_000) : 5000L;
                var channel = q["channel"];
                var events = _postmortemRepair.QueryTimeTravel(id, lookbackMs, channel);
                if (events is null)
                {
                    WritePostmortemJson(ctx, new { error = "incident not found", id }, 404);
                    return true;
                }
                WritePostmortemJson(ctx, events);
                return true;
            }

            case "/api/postmortem/minimize":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WritePostmortemJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }
                if (!TryReadPostmortemBody<PostmortemWindowRequest>(ctx, out var req))
                    return true;
                var id = FirstNonEmptyOrDefault("", req?.Id, q["id"]);
                if (string.IsNullOrEmpty(id))
                {
                    WritePostmortemJson(ctx, new { error = "missing id" }, 400);
                    return true;
                }
                var maxWindowMs = req?.MaxWindowMs is > 0 ? Math.Clamp(req.MaxWindowMs.Value, 250, 60_000) : 5000L;
                var fixture = _postmortemRepair.MinimizeIncident(id, maxWindowMs);
                if (fixture is null)
                {
                    WritePostmortemJson(ctx, new { error = "incident not found", id }, 404);
                    return true;
                }
                WritePostmortemJson(ctx, fixture);
                return true;
            }

            case "/api/postmortem/counterfactual":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WritePostmortemJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }
                if (!TryReadPostmortemBody<PostmortemCounterfactualRequest>(ctx, out var req))
                    return true;
                var id = FirstNonEmptyOrDefault("", req?.Id, q["id"]);
                if (string.IsNullOrEmpty(id))
                {
                    WritePostmortemJson(ctx, new { error = "missing id" }, 400);
                    return true;
                }

                CombatStrategyProfile? baselineProfile;
                if (!string.IsNullOrWhiteSpace(req?.BaselineProfileId))
                {
                    baselineProfile = _combatHub.Profiles.Get(req.BaselineProfileId.Trim());
                    if (baselineProfile is null)
                    {
                        WritePostmortemJson(ctx, new { error = $"baseline profile not found: {req.BaselineProfileId}" }, 404);
                        return true;
                    }
                }
                else
                {
                    baselineProfile = _combatHub.ResolveActiveProfile(out _, out _);
                }

                CombatStrategyProfile? candidateProfile = req?.CandidateProfile;
                if (candidateProfile is null)
                {
                    if (string.IsNullOrWhiteSpace(req?.CandidateProfileId))
                    {
                        WritePostmortemJson(ctx, new { error = "missing candidateProfileId" }, 400);
                        return true;
                    }
                    candidateProfile = _combatHub.Profiles.Get(req.CandidateProfileId.Trim());
                    if (candidateProfile is null)
                    {
                        WritePostmortemJson(ctx, new { error = $"candidate profile not found: {req.CandidateProfileId}" }, 404);
                        return true;
                    }
                }

                var maxWindowMs = req?.MaxWindowMs is > 0 ? Math.Clamp(req.MaxWindowMs.Value, 250, 60_000) : 5000L;
                var result = _postmortemRepair.RunCounterfactual(id, baselineProfile, candidateProfile, maxWindowMs);
                if (result is null)
                {
                    WritePostmortemJson(ctx, new { error = "incident not found", id }, 404);
                    return true;
                }
                WritePostmortemJson(ctx, result);
                return true;
            }

            case "/api/postmortem/promote":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WritePostmortemJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }
                if (!TryReadPostmortemBody<PostmortemWindowRequest>(ctx, out var req))
                    return true;
                var id = FirstNonEmptyOrDefault("", req?.Id, q["id"]);
                if (string.IsNullOrEmpty(id))
                {
                    WritePostmortemJson(ctx, new { error = "missing id" }, 400);
                    return true;
                }
                var maxWindowMs = req?.MaxWindowMs is > 0 ? Math.Clamp(req.MaxWindowMs.Value, 250, 60_000) : 5000L;
                var fixture = _postmortemRepair.PromoteIncidentToRegression(id, maxWindowMs);
                if (fixture is null)
                {
                    WritePostmortemJson(ctx, new { error = "incident not found", id }, 404);
                    return true;
                }
                WritePostmortemJson(ctx, fixture);
                return true;
            }

            case "/api/postmortem/regressions":
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WritePostmortemJson(ctx, new { error = "GET required" }, 405);
                    return true;
                }
                WritePostmortemJson(ctx, _postmortemRepair.Regressions.List());
                return true;
            }

            case "/api/postmortem/regressions/run":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WritePostmortemJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }
                if (!TryReadPostmortemBody<PostmortemRegressionRunRequest>(ctx, out var req))
                    return true;

                CombatStrategyProfile activeProfile;
                if (!string.IsNullOrWhiteSpace(req?.ProfileId))
                {
                    var found = _combatHub.Profiles.Get(req.ProfileId.Trim());
                    if (found is null)
                    {
                        WritePostmortemJson(ctx, new { error = $"profile not found: {req.ProfileId}" }, 404);
                        return true;
                    }
                    activeProfile = found;
                }
                else
                {
                    activeProfile = _combatHub.ResolveActiveProfile(out _, out _);
                }

                WritePostmortemJson(ctx, _postmortemRepair.Regressions.RunAll(activeProfile));
                return true;
            }

            case "/api/postmortem/patches":
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WritePostmortemJson(ctx, new { error = "GET required" }, 405);
                    return true;
                }
                WritePostmortemJson(ctx, _postmortemRepair.ListPatches());
                return true;
            }

            case "/api/postmortem/patches/propose":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WritePostmortemJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }
                if (!TryReadPostmortemBody<PostmortemPatchProposeRequest>(ctx, out var req))
                    return true;
                if (req is null || string.IsNullOrWhiteSpace(req.TargetKind))
                {
                    WritePostmortemJson(ctx, new { error = "missing targetKind" }, 400);
                    return true;
                }

                var targetKind = req.TargetKind.Trim();
                var incidentId = req.IncidentId?.Trim() ?? "";
                var desc = req.Description ?? "";
                var descZh = req.DescriptionZh ?? "";

                if (string.Equals(targetKind, "script", StringComparison.OrdinalIgnoreCase))
                {
                    if (string.IsNullOrWhiteSpace(req.TargetName))
                    {
                        WritePostmortemJson(ctx, new { error = "missing targetName" }, 400);
                        return true;
                    }
                    var patchedCode = req.PatchedContent is { ValueKind: JsonValueKind.String } codeEl
                        ? codeEl.GetString() ?? ""
                        : "";
                    var proposal = _postmortemRepair.ProposeAndVerifyScriptPatch(
                        incidentId,
                        req.TargetName.Trim(),
                        patchedCode,
                        desc,
                        descZh);
                    WritePostmortemJson(ctx, proposal);
                    return true;
                }

                if (string.Equals(targetKind, "combat_profile", StringComparison.OrdinalIgnoreCase))
                {
                    CombatStrategyProfile? baselineProfile;
                    if (!string.IsNullOrWhiteSpace(req.BaselineProfileId))
                    {
                        baselineProfile = _combatHub.Profiles.Get(req.BaselineProfileId.Trim());
                        if (baselineProfile is null)
                        {
                            WritePostmortemJson(ctx, new { error = $"baseline profile not found: {req.BaselineProfileId}" }, 404);
                            return true;
                        }
                    }
                    else if (!string.IsNullOrWhiteSpace(req.TargetName))
                    {
                        baselineProfile = _combatHub.Profiles.Get(req.TargetName.Trim())
                            ?? _combatHub.ResolveActiveProfile(out _, out _);
                    }
                    else
                    {
                        baselineProfile = _combatHub.ResolveActiveProfile(out _, out _);
                    }

                    string? candidateJson = req.PatchedContent switch
                    {
                        { ValueKind: JsonValueKind.String } strEl => strEl.GetString(),
                        { ValueKind: JsonValueKind.Object } objEl => objEl.GetRawText(),
                        _ => null,
                    };
                    if (string.IsNullOrWhiteSpace(candidateJson))
                    {
                        WritePostmortemJson(ctx, new { error = "missing patchedContent for combat_profile" }, 400);
                        return true;
                    }

                    CombatStrategyProfile? candidateProfile;
                    try
                    {
                        candidateProfile = JsonSerializer.Deserialize<CombatStrategyProfile>(candidateJson, PostmortemJson);
                    }
                    catch (JsonException ex)
                    {
                        WritePostmortemJson(ctx, new { error = $"invalid candidate combat_profile JSON: {ex.Message}" }, 400);
                        return true;
                    }

                    if (candidateProfile is null)
                    {
                        WritePostmortemJson(ctx, new { error = "candidate combat_profile deserialized to null" }, 400);
                        return true;
                    }

                    var proposal = _postmortemRepair.ProposeAndVerifyCombatProfilePatch(
                        incidentId,
                        baselineProfile,
                        candidateProfile,
                        desc,
                        descZh);
                    WritePostmortemJson(ctx, proposal);
                    return true;
                }

                WritePostmortemJson(ctx, new { error = $"unsupported targetKind: {targetKind}" }, 400);
                return true;
            }

            case "/api/postmortem/patches/apply":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WritePostmortemJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }
                if (!TryReadPostmortemBody<PostmortemPatchActionRequest>(ctx, out var req))
                    return true;
                var patchId = FirstNonEmptyOrDefault("", req?.PatchId, req?.Id);
                if (string.IsNullOrEmpty(patchId))
                {
                    WritePostmortemJson(ctx, new { ok = false, error = "missing patchId" }, 400);
                    return true;
                }
                var (ok, message, patch) = _postmortemRepair.ApproveAndApplyPatch(patchId);
                var status = ok ? 200 : (string.Equals(message, "patch_not_found", StringComparison.Ordinal) ? 404 : 400);
                WritePostmortemJson(ctx, new { ok, message, patch }, status);
                return true;
            }

            case "/api/postmortem/patches/reject":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WritePostmortemJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }
                if (!TryReadPostmortemBody<PostmortemPatchActionRequest>(ctx, out var req))
                    return true;
                var patchId = FirstNonEmptyOrDefault("", req?.PatchId, req?.Id);
                if (string.IsNullOrEmpty(patchId))
                {
                    WritePostmortemJson(ctx, new { ok = false, error = "missing patchId" }, 400);
                    return true;
                }
                var (ok, message, patch) = _postmortemRepair.RejectPatch(patchId);
                var status = ok ? 200 : (string.Equals(message, "patch_not_found", StringComparison.Ordinal) ? 404 : 400);
                WritePostmortemJson(ctx, new { ok, message, patch }, status);
                return true;
            }

            case "/api/aci/debug/state":
            {
                if (!string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    WritePostmortemJson(ctx, new { error = "GET required" }, 405);
                    return true;
                }
                WritePostmortemJson(ctx, _postmortemRepair.CaptureAciDebugState());
                return true;
            }

            case "/api/aci/debug/breakpoint":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WritePostmortemJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }
                if (!TryReadPostmortemBody<AciBreakpointRequest>(ctx, out var req))
                    return true;
                if (req is null || req.Line <= 0)
                {
                    WritePostmortemJson(ctx, new { ok = false, error = "line must be > 0" }, 400);
                    return true;
                }
                if (req.Remove)
                {
                    var removed = _postmortemRepair.RemoveBreakpoint(req.Line);
                    WritePostmortemJson(ctx, new { ok = true, removed, state = _postmortemRepair.CaptureAciDebugState() });
                }
                else
                {
                    _postmortemRepair.SetBreakpoint(req.Line, req.Condition);
                    WritePostmortemJson(ctx, new { ok = true, state = _postmortemRepair.CaptureAciDebugState() });
                }
                return true;
            }

            case "/api/aci/debug/pause":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WritePostmortemJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }
                _postmortemRepair.Pause();
                WritePostmortemJson(ctx, new { ok = true, state = _postmortemRepair.CaptureAciDebugState() });
                return true;
            }

            case "/api/aci/debug/continue":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WritePostmortemJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }
                _postmortemRepair.Continue();
                WritePostmortemJson(ctx, new { ok = true, state = _postmortemRepair.CaptureAciDebugState() });
                return true;
            }

            case "/api/aci/debug/step-over":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WritePostmortemJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }
                _postmortemRepair.StepOver();
                WritePostmortemJson(ctx, new { ok = true, state = _postmortemRepair.CaptureAciDebugState() });
                return true;
            }

            case "/api/aci/debug/step-into":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WritePostmortemJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }
                _postmortemRepair.StepInto();
                WritePostmortemJson(ctx, new { ok = true, state = _postmortemRepair.CaptureAciDebugState() });
                return true;
            }

            case "/api/aci/debug/step-out":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WritePostmortemJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }
                _postmortemRepair.StepOut();
                WritePostmortemJson(ctx, new { ok = true, state = _postmortemRepair.CaptureAciDebugState() });
                return true;
            }

            case "/api/aci/debug/eval":
            {
                if (!string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    WritePostmortemJson(ctx, new { error = "POST required" }, 405);
                    return true;
                }
                if (!TryReadPostmortemBody<AciEvalRequest>(ctx, out var req))
                    return true;
                var expr = req?.Expression ?? "";
                var result = req?.TimeoutMs is { } timeoutMs
                    ? _postmortemRepair.Eval(expr, timeoutMs)
                    : _postmortemRepair.Eval(expr);
                WritePostmortemJson(ctx, result);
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
    IReadOnlyList<Poe2Live.QuestEntry>? Quests = null,
    PersistentInventorySnapshot? PersistentInventory = null,
    CharacterMemorySnapshot? CharacterMemory = null,
    WorldMapSnapshot? WorldMap = null,
    ZoneFloorGraphSnapshot? FloorGraph = null,
    SessionTelemetrySnapshot? Telemetry = null,
    SanctumHudSnapshot? SanctumHud = null)
{
    public static readonly RadarState Empty =
        new(false, 0, 0, false, 0, System.Numerics.Vector2.Zero,
            Array.Empty<Poe2Live.EntityDot>(), Array.Empty<Poe2Live.Landmark>(), 100, 100, false, "", "", "", 0);
}
