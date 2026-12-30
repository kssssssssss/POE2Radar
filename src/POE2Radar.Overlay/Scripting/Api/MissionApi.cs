using System.Collections;
using POE2Radar.Core.Agent;
using POE2Radar.Core.BuildEngine;
using POE2Radar.Core.Combat;
using POE2Radar.Core.Game;
using POE2Radar.Overlay.Combat;
using POE2Radar.Overlay.Input;

#pragma warning disable IDE1006 // camelCase method names are intentional for JavaScript API ergonomics

namespace POE2Radar.Overlay.Scripting;

/// <summary>
/// Declarative Honorbuddy-style high-level mission engine exposed to JS as <c>mission</c>
/// and top-level verbs (<c>KillBoss</c>, <c>NavTo</c>, <c>TalkTo</c>, <c>Interact</c>,
/// <c>EnterZone</c>, <c>LootNearby</c>, <c>AllocatePassives</c>, <c>RunMission</c>).
///
/// <para>Scripts declare <em>what</em> to accomplish in 1 line; this engine owns <em>how</em>:
/// known-map Landmark &amp; AOI Watchman Route discovery, global modal-overlay dismissal,
/// auto-resurrection, encounter combat, post-Boss auto-loot, and safe passive checks.</para>
/// </summary>
public sealed class MissionApi
{
    private const string DefaultDialogAdvancePattern =
        "Continue|Accept|Complete|Reward|Take|Claim|Help|Talk|Forge|Reforge|Runic|Rune|Spike|Travel|Sandswept Marsh|風沙沼澤|风沙沼泽|East|Caravan|Vastiri|Act 2|Beast|Confirm|Retry|繼續|继续|接受|完成|獎勵|奖励|交付|領取|领取|拿取|魔符|尖刺|鍛造|锻造|符文|重鑄|重铸|旅行|前往|啟程|启程|起程|出發|出发|向東|向东|往東|前往東方|商隊|商队|第二章|第二幕|追尋巨獸|追寻巨兽|確認|确认|再次嘗試試煉|絲克瑪試煉";
    private const string DefaultDialogClosePattern =
        "Goodbye|Farewell|Leave|Close|再會|再見|再见|離開|离开|關閉|关闭";
    private const string DefaultStashPattern = "Stash|倉庫|仓库";
    private const string DefaultVendorPattern =
        "Renly|Una|Zarka|MarakethVastiriOutskirts|MarakethTrader|MarakethMystic|Shambrin|Oswald|Servi|伦利|倫利|乌娜|烏娜|扎卡|札卡|夏布林|沙姆布林|莎瑪琳";
    private const string DefaultVendorSellOptionPattern =
        "Buy or Sell|Sell Items|Purchase|Sell|Trade|購買或販賣物品|購買或販賣|購買或販售物品|購買或販售|購買或出售|购买或出售|购买或贩售|販賣物品|販售物品|購買物品|购买物品|檢視商品|查看商品|買賣|买卖|出售物品|出售|販賣|販售|贩售|交易物品|交易|購買|购买";
    private const string DefaultVendorDisenchantOptionPattern =
        "Disenchant|祛魔物品|祛魔|分解物品|分解|拆解物品|拆解";
    private const string DefaultDisenchantVendorPattern =
        "Una|烏娜|乌娜|Servi|Zarka|MarakethVastiriOutskirts|MarakethMystic|札卡|扎卡|Shambrin|MarakethTrader|夏布林|沙姆布林|莎瑪琳";
    private const string DefaultHoodedOnePattern =
        "HoodedMentor|HoodedOne|The Hooded One|兜帽人|黑衣幽魂|辛";
    private const string DefaultIdentifyOptionPattern =
        "Identify Items|Identify|鑑定物品|鉴定物品|鑑定|鉴定";
    private const ushort TownPortalVk = 0x54; // 'T' (hotkey fallback when HUD button unavailable)
    private const ushort InventoryKeyVk = 0x49; // 'I'
    private const ushort SkillsKeyVk = 0x47; // 'G'
    private const ushort KeyA = 0x41; // 'A'
    private const ushort CopyKeyVk = 0x43; // 'C'
    private const ushort PasteKeyVk = 0x56; // 'V'
    private const ushort LeftShiftVk = 0xA0; // VK_LSHIFT
    private const ushort LeftControlVk = 0xA2; // VK_LCONTROL
    private const ushort EscapeVk = 0x1B; // VK_ESCAPE

    private readonly ScriptHostContext _ctx;
    private readonly GameApi _game;
    private readonly PlayerApi _player;
    private readonly WorldApi _world;
    private readonly NavApi _nav;
    private readonly CombatApi _combat;
    private readonly UiApi _ui;
    private readonly LootApi _loot;
    private readonly BuildApi _build;
    private string _lastPassivesAttemptKey = "";
    private string _lastSpiritExhaustedKey = "";
    private string _lastBagGemPrepSig = "";
    private uint _enRouteAreaHash;
    private readonly HashSet<uint> _enRouteInteractedIds = new();
    private readonly HashSet<nint> _attemptedConsumableAddrs = new();
    private readonly Dictionary<uint, (int CloseAttempts, int TotalAttempts, DateTime CooldownUntilUtc)> _enRoutePoiCooldowns = new();
    private readonly HashSet<uint> _activatedCheckpoints = new();
    private readonly HashSet<uint> _activatedWaypoints = new();
    private readonly HashSet<uint> _visitedBossCheckpoints = new();
    private readonly HashSet<uint> _usedInZoneTransitions = new();
    private readonly List<System.Numerics.Vector2> _usedInZoneLandingZones = new();
    private uint _usedInZoneTransAreaHash;
    private static readonly object _sharedRejectedSupportLock = new();
    private static readonly Dictionary<string, HashSet<(string SupportName, int RowIndex)>> _sharedRejectedSupportByChar = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<(string SupportName, int RowIndex)> GetRejectedSupportRowPairs(ScriptGameSnapshot? snap = null)
    {
        var s = snap ?? _ctx.Snap();
        var key = $"{s.PlayerName}|lv={s.PlayerLevel}";
        lock (_sharedRejectedSupportLock)
        {
            if (!_sharedRejectedSupportByChar.TryGetValue(key, out var set))
            {
                set = new HashSet<(string SupportName, int RowIndex)>();
                _sharedRejectedSupportByChar[key] = set;
            }
            return set;
        }
    }
    private void ClearRejectedSupportRowPairs(ScriptGameSnapshot? snap = null)
    {
        var s = snap ?? _ctx.Snap();
        var prefix = $"{s.PlayerName}|";
        lock (_sharedRejectedSupportLock)
        {
            foreach (var k in _sharedRejectedSupportByChar.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
                _sharedRejectedSupportByChar.Remove(k);
        }
    }
    private readonly Dictionary<(uint AreaHash, string DestAreaCode), DateTime> _waypointTeleportCooldowns = new();
    private readonly Dictionary<(uint AreaHash, string BossPattern), (System.Numerics.Vector2 Grid, string Name, DateTime SeenUtc)> _lastKnownBossByArea = new();
    private DateTime _lastEnRouteLootUtc = DateTime.MinValue;
    private DateTime _lastAutoSellUtc = DateTime.MinValue;
    private DateTime _autoSellBlockedUntilUtc = DateTime.MinValue;

    private static readonly (string AreaCode, string TargetToken, (int X, int Y)[] Waypoints)[] TownNpcFallbackWaypoints =
    [
        ("G2_town", "HoodedMentorReveal", [(386, 369), (379, 801)]),
        ("G2_town", "MarakethMatriarchCouncil", [(386, 369), (578, 264)]),
    ];

    private static (int X, int Y)[]? ResolveTownNpcFallbackWaypoints(string? areaCode, string targetPattern)
    {
        if (string.IsNullOrWhiteSpace(areaCode) || string.IsNullOrWhiteSpace(targetPattern))
            return null;
        var normArea = areaCode.Trim();
        if (normArea.StartsWith("C_", StringComparison.OrdinalIgnoreCase))
            normArea = normArea[2..];
        for (int i = 0; i < TownNpcFallbackWaypoints.Length; i++)
        {
            var entry = TownNpcFallbackWaypoints[i];
            if (string.Equals(normArea, entry.AreaCode, StringComparison.OrdinalIgnoreCase)
                && targetPattern.Contains(entry.TargetToken, StringComparison.OrdinalIgnoreCase))
            {
                return entry.Waypoints;
            }
        }
        return null;
    }

    private static bool TryFindWalkableNear(Poe2Live.TerrainData terrain, int x, int y, int maxRadius, out int outX, out int outY)
    {
        if (terrain.IsWalkable(x, y))
        {
            outX = x;
            outY = y;
            return true;
        }
        for (int r = 1; r <= maxRadius; r++)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Abs(dx) != r && Math.Abs(dy) != r)
                        continue;
                    int cx = x + dx;
                    int cy = y + dy;
                    if (terrain.IsWalkable(cx, cy))
                    {
                        outX = cx;
                        outY = cy;
                        return true;
                    }
                }
            }
        }
        outX = x;
        outY = y;
        return false;
    }

    private static readonly string[] SellProtectedItemKeywords =
    [
        "Quest", "任務", "任务", "Lute", "魯特琴", "鲁特琴", "Tools", "工具",
        "Runic", "Runed", "Spike", "符文", "釘", "钉", "Memorial", "Key", "鑰匙", "钥匙"
    ];

    internal MissionApi(
        ScriptHostContext ctx,
        GameApi game,
        PlayerApi player,
        WorldApi world,
        NavApi nav,
        CombatApi combat,
        UiApi ui,
        LootApi loot,
        BuildApi build)
    {
        _ctx = ctx;
        _game = game;
        _player = player;
        _world = world;
        _nav = nav;
        _combat = combat;
        _ui = ui;
        _loot = loot;
        _build = build;
    }

    /// <summary>
    /// Declarative verb: find and defeat the specified Boss (via live entity -> known-map Landmark ->
    /// AOI Watchman Route), automatically loot drops afterward, and record optional milestone completion.
    /// </summary>
    public object killBoss(string bossPattern, IDictionary<string, object?>? opts = null)
    {
        var milestone = ScriptHostContext.OptString(opts, "milestone", "");
        if (IsMilestoneDone(milestone))
            return new { ok = true, defeated = true, skipped = true, reason = "milestone_already_done" };

        var landmarkPattern = ScriptHostContext.OptString(opts, "landmark", bossPattern);
        var timeoutMs = ScriptHostContext.OptInt(opts, "timeoutMs", 480_000);
        var combatRadius = ScriptHostContext.OptDouble(opts, "combatRadius", 42.0);
        var autoLoot = ScriptHostContext.OptBool(opts, "autoLoot", true);
        var autoInteractPoi = ScriptHostContext.OptBool(opts, "autoInteractPoi", true);
        var searchRadius = ScriptHostContext.OptDouble(opts, "searchRadius", 240.0);
        var deadline = _ctx.Clock.UtcNow.AddMilliseconds(Math.Max(2000, timeoutMs));
        var startHash = _ctx.Snap().AreaHash;
        var landmarkArrived = false;
        var landmarkLogged = false;
        var landmarkUnreachableCount = 0;
        System.Numerics.Vector2? lastKnownBossGrid = null;
        string lastKnownBossName = "";
        var bossCacheKey = (startHash, bossPattern);
        if (startHash != 0 && _lastKnownBossByArea.TryGetValue(bossCacheKey, out var cachedBoss)
            && (_ctx.Clock.UtcNow - cachedBoss.SeenUtc).TotalMinutes <= 10.0)
        {
            lastKnownBossGrid = cachedBoss.Grid;
            lastKnownBossName = cachedBoss.Name;
        }

        bool IsBossReadyForEngage()
        {
            var liveBoss = FindMatchingBoss(bossPattern, searchRadius);
            if (liveBoss is null || liveBoss.dist > 60.0)
                return false;
            var curSnap = _ctx.Snap();
            if (curSnap.Terrain is not null)
            {
                var hasLosToBoss = POE2Radar.Core.Pathfinding.AStarPathfinder.HasProjectileLineOfSight(
                    curSnap.Terrain.Walkable, curSnap.Terrain.Width, curSnap.Terrain.Height,
                    (int)MathF.Round(curSnap.PlayerGrid.X), (int)MathF.Round(curSnap.PlayerGrid.Y),
                    (int)MathF.Round((float)liveBoss.x), (int)MathF.Round((float)liveBoss.y));
                if (!hasLosToBoss && liveBoss.dist > 36.0)
                    return false;
            }
            return true;
        }

        _ctx.SetStep($"[Mission] 击杀首领: {bossPattern}");
        _ctx.Log($"[MISSION] KillBoss(\"{bossPattern}\") 启动");
        // Level-up vendor refresh: PoE2 refreshes all town vendor inventories on every character level-up!
        // If we leveled up en route to a Boss, quickly portal to town to shop BOTH Una & Renly + allocate passives
        // and portal right back before pulling the Boss.
        if (!_ctx.DryRun && !_player.isDead() && !_world.inHazard() && _world.findMonsters(26.0).Length == 0)
        {
            TryRefreshVendorsOnLevelUp(returnToField: true, caller: "KillBoss.pre_fight");
        }

        if (!_ctx.DryRun && !_player.isDead() && !_world.inHazard() && _world.findMonsters(26.0).Length == 0 && _world.findBosses(120.0).Length == 0)
        {
            var prePrep = prepareCombat(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["requireSafe"] = true,
                ["allocatePassives"] = true,
                ["manageGems"] = true,
                ["allocateSpirit"] = true,
                ["bindSkillBar"] = true,
                ["syncCombat"] = true,
            });
            var barSnap = _ctx.Snap().ProgressionUi?.SkillBar;
            var barText = barSnap is { Slots.Count: > 0 }
                ? string.Join(", ", barSnap.Slots
                    .Where(sl => sl.IsBound && !string.Equals(sl.KeyName, "LMB", StringComparison.OrdinalIgnoreCase) && !string.Equals(sl.KeyName, "MMB", StringComparison.OrdinalIgnoreCase))
                    .Select(sl => $"{sl.KeyName}={SkillAliasCatalog.ExtractIconStem(sl.IconPath)}"))
                : "(未读取)";
            _ctx.Log($"[PRE-FIGHT-CHECK] 开战前战备校对完成: 铭刻+{ReadIntProp(prePrep, "gemsEngraved")}, 装备技能+{ReadIntProp(prePrep, "skillsEquipped")}, 绑定按键+{ReadIntProp(prePrep, "skillsBound")}, 当前技能栏=[{barText}]");
        }
        _ctx.SetStep($"[Mission] 击杀首领: {bossPattern}");
        _build.SyncLiveSkillBarRotationIfChanged();

        var lastFloorCheckPos = new System.Numerics.Vector2(float.NaN, float.NaN);
        var goalOnAnotherFloor = false;
        var loggedOtherFloor = false;
        var visitedDescentLandmarks = new List<System.Numerics.Vector2>();

        while (_ctx.IsRunning() && _ctx.Clock.UtcNow <= deadline)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            if (!EnsureAliveAndCleanModal("KillBoss"))
                return new { ok = false, defeated = false, skipped = false, reason = "player_died" };

            var s = _ctx.Snap();
            if (!s.InGame || (startHash != 0 && s.AreaHash != startHash))
                return new { ok = false, defeated = false, skipped = false, reason = "zone_changed" };
            if (s.AreaHash != _usedInZoneTransAreaHash)
            {
                _usedInZoneTransAreaHash = s.AreaHash;
                _usedInZoneTransitions.Clear();
                _usedInZoneLandingZones.Clear();
            }

            var goalFloorId = -1;
            var fg = s.FloorGraph;
            var resolvedByFloorGraph = false;
            if (fg is { HasFloorPartition: true } && fg.CurrentFloorId >= 0)
            {
                if (!string.IsNullOrWhiteSpace(landmarkPattern))
                {
                    var checkLm = _world.nearestLandmark(landmarkPattern);
                    if (checkLm is not null)
                        goalFloorId = fg.GetFloorId(new System.Numerics.Vector2((float)checkLm.x, (float)checkLm.y));
                }
                if (goalFloorId < 0)
                {
                    var anyBoss = FindMatchingBoss(bossPattern, 4000.0);
                    if (anyBoss is not null)
                        goalFloorId = fg.GetFloorId(new System.Numerics.Vector2((float)anyBoss.x, (float)anyBoss.y));
                }
                if (goalFloorId >= 0)
                {
                    resolvedByFloorGraph = true;
                    goalOnAnotherFloor = fg.CurrentFloorId != goalFloorId;
                    if (!goalOnAnotherFloor)
                        loggedOtherFloor = false;
                }
            }
            if (!resolvedByFloorGraph
                && !string.IsNullOrWhiteSpace(landmarkPattern)
                && (float.IsNaN(lastFloorCheckPos.X) || (s.PlayerGrid - lastFloorCheckPos).Length() >= 100f))
            {
                lastFloorCheckPos = s.PlayerGrid;
                var checkLm = _world.nearestLandmark(landmarkPattern);
                if (checkLm is not null && s.Terrain is not null)
                {
                    var fp = _nav.findPath(checkLm.x, checkLm.y, 400_000);
                    goalOnAnotherFloor = !ReadBoolProp(fp, "reachedGoal") && !ReadBoolProp(fp, "isGateBridge");
                    if (!goalOnAnotherFloor)
                        loggedOtherFloor = false;
                }
                else
                {
                    goalOnAnotherFloor = false;
                }
            }

            var boss = FindMatchingBoss(bossPattern, searchRadius);
            if (boss is not null)
            {
                lastKnownBossGrid = new System.Numerics.Vector2((float)boss.x, (float)boss.y);
                lastKnownBossName = string.IsNullOrWhiteSpace(boss.shortName) ? bossPattern : boss.shortName;
                if (startHash != 0)
                    _lastKnownBossByArea[bossCacheKey] = (lastKnownBossGrid.Value, lastKnownBossName, _ctx.Clock.UtcNow);
                if (!boss.targetable && boss.dist > 60.0)
                {
                    var navRemMs = Math.Max(8000, (int)(deadline - _ctx.Clock.UtcNow).TotalMilliseconds);
                    _ctx.Log($"[MISSION] 首领 {lastKnownBossName} 尚在远处未激活 (d={boss.dist:F0}格)，使用导航贴近后开战");
                    var approachRes = _nav.MoveToAlongPlannedRoute(
                        boss.x, boss.y,
                        new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["arriveDist"] = 36.0,
                            ["combatRadius"] = Math.Min(combatRadius, 36.0),
                            ["timeoutMs"] = Math.Min(35_000, navRemMs),
                            ["label"] = $"ApproachBoss:{lastKnownBossName}",
                        },
                        shouldAbortEarly: IsBossReadyForEngage,
                        onAfterCombat: null,
                        onEnRouteTick: null);
                    if (_ctx.DryRun)
                        return new { ok = true, defeated = false, skipped = false, reason = "dry_run_preview" };
                    if (ReadBoolProp(approachRes, "arrived") || IsBossReadyForEngage())
                        continue;
                    var approachReason = ReadStringProp(approachRes, "reason");
                    if (approachReason is not ("unreachable" or "stuck_aborted" or "unreachable_deadend"))
                        continue;
                }
                var remMs = (int)(deadline - _ctx.Clock.UtcNow).TotalMilliseconds;
                var fightBudgetMs = Math.Clamp(Math.Max(remMs, 360_000), 180_000, Math.Max(480_000, timeoutMs));
                if (remMs < fightBudgetMs)
                    deadline = _ctx.Clock.UtcNow.AddMilliseconds(fightBudgetMs + 15_000);
                var fightOpts = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["searchRadius"] = searchRadius,
                    ["timeoutMs"] = fightBudgetMs,
                    ["autoLootAfterKill"] = autoLoot,
                    ["caller"] = $"mission.killBoss:{bossPattern}",
                };
                var res = _combat.fightBoss(boss, fightOpts);
                var defeated = ReadBoolProp(res, "defeated");
                var fightReason = ReadStringProp(res, "reason");
                var fightOutcome = ReadStringProp(res, "outcome");
                if (!defeated && !_ctx.DryRun
                    && (string.Equals(fightOutcome, nameof(CombatEncounterOutcome.ScriptedExecutionReady), StringComparison.OrdinalIgnoreCase)
                        || fightReason.StartsWith("boss_execution_ready:", StringComparison.OrdinalIgnoreCase)))
                {
                    var finisherPat = fightReason.StartsWith("boss_execution_ready:", StringComparison.OrdinalIgnoreCase)
                        && fightReason.Length > "boss_execution_ready:".Length
                        ? fightReason["boss_execution_ready:".Length..].TrimEnd('_')
                        : "MarakethMatriarchDreadnought";
                    if (string.IsNullOrWhiteSpace(finisherPat))
                        finisherPat = "MarakethMatriarchDreadnought";
                    _ctx.Log($"[MISSION] 首领进入剧情处决阶段 ({fightReason})，交互终结 NPC [{finisherPat}] 完成处决");
                    if (TryExecuteScriptedBossFinisher(boss.id, bossPattern, finisherPat, startHash))
                    {
                        defeated = true;
                        if (autoLoot && _ctx.IsLiveNativeInput && !_player.isDead() && !_world.inHazard())
                        {
                            var dropWaitUntil = _ctx.Clock.UtcNow.AddMilliseconds(2800);
                            while (_ctx.Clock.UtcNow < dropWaitUntil)
                            {
                                _ctx.CancellationToken.ThrowIfCancellationRequested();
                                var curDropSnap = _ctx.Snap();
                                if (!curDropSnap.InGame || curDropSnap.AreaHash != startHash || _player.isDead() || _world.inHazard())
                                    break;
                                var hasDrop = (curDropSnap.GroundLabels is { Count: > 0 })
                                    || curDropSnap.Entities.Any(e => e.Category == Poe2Live.EntityCategory.Loot && e.IsTargetable
                                        && (e.Grid - curDropSnap.PlayerGrid).Length() <= 75f);
                                if (hasDrop)
                                {
                                    _ctx.Sleep(600);
                                    break;
                                }
                                _ctx.Sleep(180);
                            }
                        }
                    }
                    else
                    {
                        _ctx.Log($"[MISSION] 剧情处决交互后首领尚未确认阵亡，继续检测");
                        _ctx.Sleep(250);
                        continue;
                    }
                }
                if (defeated)
                {
                    if (!_ctx.DryRun && !_player.isDead())
                    {
                        var remainingBoss = FindMatchingBoss(bossPattern, Math.Max(searchRadius, 180.0));
                        if (remainingBoss is not null
                            && remainingBoss.alive
                            && remainingBoss.hpCur > 0)
                        {
                            _ctx.Log($"[MISSION] 阶段目标已击破，检测到同场存活首领 {remainingBoss.shortName} (#{remainingBoss.id}, HP={remainingBoss.hpCur}/{remainingBoss.hpMax})，继续击杀");
                            continue;
                        }
                    }
                    _lastKnownBossByArea.Remove(bossCacheKey);
                    // Final safety sweep for delayed Boss quest drops (e.g. Rust King 3rd Rune) before leaving arena!
                    if (!_ctx.DryRun && autoLoot && !_player.isDead() && !_world.inHazard())
                    {
                        var postSnap = _ctx.Snap();
                        var leftoverLoot = (postSnap.GroundLabels is { Count: > 0 })
                            || postSnap.Entities.Any(e => e.Category == Poe2Live.EntityCategory.Loot && e.IsTargetable
                                && (e.Grid - postSnap.PlayerGrid).Length() <= 72f);
                        if (leftoverLoot)
                        {
                            _loot.pickupNearby(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                            {
                                ["maxDist"] = 72.0,
                                ["maxItems"] = 10,
                                ["dangerRadius"] = 22.0,
                                ["timeoutMs"] = 8_000,
                            });
                        }
                    }
                    MarkMilestoneDone(milestone);
                    _ctx.Log($"[MISSION] KillBoss(\"{bossPattern}\") 完成！");
                    if (!_ctx.DryRun)
                    {
                        var (auto, _) = ResolveAutomationPolicies();
                        TryUsePermanentConsumablesIfSafe("KillBoss.Complete");
                        TryAllocatePassivesIfSafe("KillBoss.Complete");
                        if (autoLoot && auto.AutoTownOnFullBag && _loot.isInventoryFull() && _ctx.Clock.UtcNow >= _autoSellBlockedUntilUtc
                            && VerifyBackpackActuallyFullBeforePortal("KillBoss.PostLoot"))
                        {
                            _lastAutoSellUtc = _ctx.Clock.UtcNow;
                            _ctx.Log("[MISSION][SELL] Boss 战利品装满背包，自动回城鉴定/换装/出售后传回继续");
                            var postBossSell = sellInTown(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                            {
                                ["combatRadius"] = combatRadius,
                                ["returnToField"] = true,
                            });
                            var postSellReason = ReadStringProp(postBossSell, "reason");
                            if (postSellReason is "portal_spawn_failed" or "portal_enter_failed")
                            {
                                _autoSellBlockedUntilUtc = _ctx.Clock.UtcNow.AddSeconds(35);
                            }
                            else if (ReadIntProp(postBossSell, "sold") == 0
                                && ReadIntProp(postBossSell, "stashed") == 0
                                && ReadIntProp(postBossSell, "equipped") == 0
                                && ReadIntProp(postBossSell, "consumed") == 0
                                && _loot.isInventoryFull())
                            {
                                _autoSellBlockedUntilUtc = _ctx.Clock.UtcNow.AddSeconds(300);
                            }
                        }
                    }
                    return new { ok = true, defeated = true, skipped = false, reason = "boss_defeated", fight = res };
                }

                if (_ctx.DryRun)
                    return new { ok = true, defeated = false, skipped = false, reason = "dry_run_preview", fight = res };

                var reason = fightReason;
                if (reason is "player_died" or "zone_changed")
                    return new { ok = false, defeated = false, skipped = false, reason, fight = res };

                _ctx.Sleep(180);
                continue;
            }

            if (!_ctx.DryRun
                && FindInZoneBossArenaTransition(
                    s,
                    maxDist: goalOnAnotherFloor ? 260f : 180f,
                    includeInZoneStairs: goalOnAnotherFloor,
                    excludeIds: _usedInZoneTransitions,
                    excludeLandingZones: _usedInZoneLandingZones,
                    goalFloorId: goalFloorId) is { } bossTrans)
            {
                var prePos = s.PlayerGrid;
                var btDist = (bossTrans.Grid - prePos).Length();
                var isDedicatedBossDown = ZoneFloorGraphTracker.IsDedicatedBossDownMetadata(bossTrans.Metadata);
                _ctx.Log($"[MISSION] 发现同图战区/跨层入口 {ScriptHostContext.ShortName(bossTrans.Metadata)} (#{bossTrans.Id}, d={btDist:F0}格)，进入下一层");
                _nav.interact(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["id"] = bossTrans.Id },
                    new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["arriveDist"] = 22.0,
                        ["expectZoneChange"] = false,
                        ["retries"] = 3,
                        ["timeoutMs"] = 14_000,
                    });
                var waitJump = _ctx.Clock.UtcNow.AddMilliseconds(4500);
                var jumped = false;
                while (_ctx.Clock.UtcNow < waitJump && _ctx.IsRunning())
                {
                    if ((_ctx.Snap().PlayerGrid - prePos).Length() >= 60f)
                    {
                        jumped = true;
                        break;
                    }
                    _ctx.Sleep(150);
                }
                var hasFloorGraph = _ctx.Snap().FloorGraph is { HasFloorPartition: true };
                if (jumped)
                {
                    _ctx.Sleep(900);
                    var postSnap = _ctx.Snap();
                    // Always exclude immediate return transitions at the landing spot (e.g. G2_4_3 Heart of Keth
                    // BossTransition_Default -> AreaTransition_Animate exit 23 cells behind landing) even for
                    // dedicated boss-down entrances so KillBoss never walks right back out of the boss room.
                    var returnExcludeRadius = isDedicatedBossDown ? 65f : 150f;
                    foreach (var e in postSnap.Entities)
                    {
                        if (e.Category == Poe2Live.EntityCategory.Transition
                            && (e.Grid - postSnap.PlayerGrid).Length() <= returnExcludeRadius)
                        {
                            _usedInZoneTransitions.Add(e.Id);
                        }
                    }
                    if (!isDedicatedBossDown && !hasFloorGraph)
                    {
                        _usedInZoneTransitions.Add(bossTrans.Id);
                        _usedInZoneLandingZones.Add(postSnap.PlayerGrid);
                    }
                }
                else if (!isDedicatedBossDown)
                {
                    _usedInZoneTransitions.Add(bossTrans.Id);
                }
                _ctx.Runtime.RequestTerrainRefresh();
                lastFloorCheckPos = new System.Numerics.Vector2(float.NaN, float.NaN);
                landmarkArrived = false;
                landmarkLogged = false;
                lastKnownBossGrid = null;
                continue;
            }

            // 1.5) Arena Leash Recovery: if Boss temporarily left AOI during kiting (boss_missing_unconfirmed),
            //      sprint straight back to lastKnownBossGrid with zero NPC/POI detours instead of re-exploring!
            if (lastKnownBossGrid is { } savedBoss)
            {
                var distToSaved = (savedBoss - s.PlayerGrid).Length();
                if (distToSaved > 26.0f)
                {
                    var remMs = Math.Max(8000, (int)(deadline - _ctx.Clock.UtcNow).TotalMilliseconds);
                    _ctx.Log($"[MISSION] 首领 {lastKnownBossName} 暂离视野，直接返回上次已知坐标 ({savedBoss.X:F0},{savedBoss.Y:F0}) dist={distToSaved:F0}格");
                    var backRes = _nav.MoveToAlongPlannedRoute(
                        savedBoss.X, savedBoss.Y,
                        new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["arriveDist"] = 24.0,
                            ["combatRadius"] = Math.Min(combatRadius, 24.0),
                            ["timeoutMs"] = Math.Min(35_000, remMs),
                            ["label"] = $"ReengageBoss:{lastKnownBossName}",
                        },
                        shouldAbortEarly: IsBossReadyForEngage,
                        onAfterCombat: null,
                        onEnRouteTick: () => TryEnRouteLootAndInteract("KillBoss.Reengage", autoLoot: false, autoInteractPoi: autoInteractPoi, combatRadius, forceLoot: false, poiMaxDist: 180.0));
                    if (_ctx.DryRun)
                        return new { ok = true, defeated = false, skipped = false, reason = "dry_run_preview" };
                    var backReason = ReadStringProp(backRes, "reason");
                    if (ReadBoolProp(backRes, "arrived") || backReason is "unreachable" or "stuck_aborted" or "unreachable_deadend")
                    {
                        if (FindMatchingBoss(bossPattern, searchRadius) is null)
                            lastKnownBossGrid = null;
                    }
                    continue;
                }
                else
                {
                    // Already at lastKnownBossGrid and Boss is still absent -> clear cache and fall back to Landmark/Explore
                    lastKnownBossGrid = null;
                }
            }

            // 2) Clear immediate blocking monsters (full combatRadius + generous timeout), then run en-route loot/POI
            if (combatRadius > 0 && _world.findMonsters(combatRadius).Length > 0)
            {
                _combat.clearNearby(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["radius"] = Math.Max(combatRadius, 48.0),
                    ["timeoutMs"] = 22_000,
                    ["caller"] = "mission.killBoss.clear",
                });
                if (_ctx.DryRun)
                    return new { ok = true, defeated = false, skipped = false, reason = "dry_run_preview" };
                TryEnRouteLootAndInteract("KillBoss", autoLoot, autoInteractPoi, combatRadius, forceLoot: true);
                continue;
            }

            if (TryEnRouteLootAndInteract("KillBoss", autoLoot, autoInteractPoi, combatRadius, forceLoot: false))
            {
                if (_ctx.DryRun)
                    return new { ok = true, defeated = false, skipped = false, reason = "dry_run_preview" };
                continue;
            }

            if (goalOnAnotherFloor)
            {
                if (!loggedOtherFloor)
                {
                    loggedOtherFloor = true;
                    _ctx.Log($"[MISSION] 首领地标 \"{landmarkPattern}\" 位于同图其他楼层（当前层地形不连通），优先直奔当前层向下楼梯地标或探索跨层入口");
                }
                if (FindReachableDescentLandmark(s, _usedInZoneLandingZones, visitedDescentLandmarks) is { } downLm)
                {
                    var remMs = Math.Max(8000, (int)(deadline - _ctx.Clock.UtcNow).TotalMilliseconds);
                    _ctx.Log($"[MISSION] 规划当前层向下楼梯路径 -> \"{downLm.Name}\" ({downLm.Center.X:F0},{downLm.Center.Y:F0})");
                    var stRes = _nav.MoveToAlongPlannedRoute(
                        downLm.Center.X, downLm.Center.Y,
                        new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["arriveDist"] = 24.0,
                            ["combatRadius"] = combatRadius,
                            ["timeoutMs"] = Math.Min(65_000, remMs),
                            ["label"] = $"StairsDown:{downLm.Name}",
                        },
                        shouldAbortEarly: () => IsBossReadyForEngage()
                            || FindInZoneBossArenaTransition(_ctx.Snap(), 260f, includeInZoneStairs: true, _usedInZoneTransitions, _usedInZoneLandingZones, goalFloorId) is not null,
                        onAfterCombat: () => TryEnRouteLootAndInteract("KillBoss.Stairs", autoLoot, autoInteractPoi, combatRadius, forceLoot: true),
                        onEnRouteTick: () => TryEnRouteLootAndInteract("KillBoss.Stairs", autoLoot, autoInteractPoi, combatRadius, forceLoot: false));
                    if (_ctx.DryRun)
                        return new { ok = true, defeated = false, skipped = false, reason = "dry_run_preview" };
                    var stReason = ReadStringProp(stRes, "reason");
                    if (ReadBoolProp(stRes, "arrived") || stReason is "unreachable" or "stuck_aborted" or "unreachable_deadend")
                        visitedDescentLandmarks.Add(downLm.Center);
                    continue;
                }
            }
            else if (!landmarkArrived && !string.IsNullOrWhiteSpace(landmarkPattern))
            {
                var lm = _world.nearestLandmark(landmarkPattern);
                if (lm is not null)
                {
                    var remMs = Math.Max(8000, (int)(deadline - _ctx.Clock.UtcNow).TotalMilliseconds);
                    if (!landmarkLogged)
                    {
                        landmarkLogged = true;
                        _ctx.Log($"[MISSION] 全局地图预规划路径 -> 地标 \"{lm.name}\" ({lm.x:F0},{lm.y:F0}) dist={lm.dist:F0}格");
                    }
                    var mr = _nav.MoveToAlongPlannedRoute(
                        lm.x, lm.y,
                        new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["arriveDist"] = 24.0,
                            ["combatRadius"] = combatRadius,
                            ["timeoutMs"] = Math.Min(65_000, remMs),
                            ["label"] = $"BossRoute:{lm.name}",
                        },
                        shouldAbortEarly: IsBossReadyForEngage,
                        onAfterCombat: () => TryEnRouteLootAndInteract("KillBoss.Route", autoLoot, autoInteractPoi, combatRadius, forceLoot: true),
                        onEnRouteTick: () => TryEnRouteLootAndInteract("KillBoss.Route", autoLoot, autoInteractPoi, combatRadius, forceLoot: false));
                    if (_ctx.DryRun)
                        return new { ok = true, defeated = false, skipped = false, reason = "dry_run_preview" };
                    var moveReason = ReadStringProp(mr, "reason");
                    if (ReadBoolProp(mr, "arrived"))
                    {
                        landmarkArrived = true;
                    }
                    else if (moveReason == "gate_approach_reached")
                    {
                        landmarkUnreachableCount = 0;
                        if (combatRadius > 0 && _world.findMonsters(Math.Max(combatRadius, 48.0)).Length > 0)
                        {
                            _combat.clearNearby(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                            {
                                ["radius"] = Math.Max(combatRadius, 48.0),
                                ["timeoutMs"] = 22_000,
                                ["caller"] = "mission.killBoss.gate_clear",
                            });
                        }
                        TryEnRouteLootAndInteract("KillBoss.Gate", autoLoot, autoInteractPoi, combatRadius, forceLoot: false, poiMaxDist: 75.0);
                        _ctx.Runtime.RequestTerrainRefresh();
                        _ctx.Sleep(300);
                    }
                    else if (moveReason is "unreachable" or "stuck_aborted" or "unreachable_deadend")
                    {
                        landmarkUnreachableCount += moveReason == "unreachable_deadend" ? 2 : 1;
                        _ctx.Runtime.RequestTerrainRefresh();
                        TryEnRouteLootAndInteract("KillBoss.Unblock", autoLoot, autoInteractPoi, combatRadius, forceLoot: false, poiMaxDist: 75.0);
                        if (landmarkUnreachableCount >= 3)
                            landmarkArrived = true;
                    }
                    else
                    {
                        landmarkUnreachableCount = 0;
                    }
                    continue;
                }
            }

            // 3.5) Boss Checkpoint / Quest Summon Trigger fallback (e.g. G1_5 Rust King has multiple CheckpointBoss_Rustking
            //      + QuestChestBase "鐵鏽方尖碑" in live AOI even when static Landmarks have no boss tile name).
            {
                var bossCp = FindBossCheckpointEntity(s, bossPattern, searchRadius, _visitedBossCheckpoints);
                if (bossCp is { } cp)
                {
                    _visitedBossCheckpoints.Add(cp.Id);
                    var cpDist = (cp.Grid - s.PlayerGrid).Length();
                    if (cpDist > 20.0f)
                    {
                        _ctx.Log($"[MISSION] 发现首领专属记忆点 {ScriptHostContext.ShortName(cp.Metadata)} ({cp.Grid.X:F0},{cp.Grid.Y:F0}) dist={cpDist:F0}格，直奔首领触发区");
                        _nav.MoveToAlongPlannedRoute(
                            cp.Grid.X, cp.Grid.Y,
                            new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                            {
                                ["arriveDist"] = 16.0,
                                ["combatRadius"] = combatRadius,
                                ["timeoutMs"] = Math.Min(45_000, Math.Max(8000, (int)(deadline - _ctx.Clock.UtcNow).TotalMilliseconds)),
                                ["label"] = $"BossCP:{ScriptHostContext.ShortName(cp.Metadata)}",
                            },
                            shouldAbortEarly: IsBossReadyForEngage,
                            onAfterCombat: () => TryEnRouteLootAndInteract("KillBoss.BossCP", autoLoot, autoInteractPoi, combatRadius, forceLoot: true),
                            onEnRouteTick: () => TryEnRouteLootAndInteract("KillBoss.BossCP", autoLoot, autoInteractPoi, combatRadius, forceLoot: false));
                        if (_ctx.DryRun)
                            return new { ok = true, defeated = false, skipped = false, reason = "dry_run_preview" };
                    }
                    TryEnRouteLootAndInteract("KillBoss.BossCP", autoLoot, autoInteractPoi, combatRadius, forceLoot: false, poiMaxDist: 180.0);
                    continue;
                }
            }

            // 4) Fallback only when no Landmark matches, Landmark is on another floor, or Landmark already reached
            var exp = _nav.exploreNext(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["label"] = $"FindBoss:{bossPattern}",
                ["combatRadius"] = combatRadius,
                ["timeoutMs"] = goalOnAnotherFloor ? 16_000 : 35_000,
            });
            if (_ctx.DryRun)
                return new { ok = true, defeated = false, skipped = false, reason = "dry_run_preview" };
            if (!ReadBoolProp(exp, "moved"))
                return new { ok = false, defeated = false, skipped = false, reason = "boss_not_found_after_coverage" };

            _ctx.Sleep(140);
        }

        return new { ok = false, defeated = false, skipped = false, reason = "timeout" };
    }

    private bool TryExecuteScriptedBossFinisher(uint bossId, string bossPattern, string finisherPattern, uint startHash)
    {
        bool IsBossDead(ScriptGameSnapshot snap, out bool bossPresent)
        {
            bossPresent = false;
            for (int i = 0; i < snap.Entities.Count; i++)
            {
                var e = snap.Entities[i];
                bool matchesId = bossId != 0 && e.Id == bossId;
                bool matchesBoss = !matchesId
                    && e.Category == Poe2Live.EntityCategory.Monster
                    && !e.IsFriendly
                    && (e.IsBoss || e.Rarity == Poe2Live.Rarity.Unique)
                    && (ScriptHostContext.MatchesPattern(e.Metadata, bossPattern)
                        || ScriptHostContext.MatchesPattern(ScriptHostContext.ShortName(e.Metadata), bossPattern));
                if (!matchesId && !matchesBoss)
                    continue;
                bossPresent = true;
                if (!e.IsAlive || e.HpCur <= 0)
                    return true;
                return false;
            }
            return false;
        }

        bool HasTargetableFinisher(ScriptGameSnapshot snap)
        {
            for (int i = 0; i < snap.Entities.Count; i++)
            {
                var e = snap.Entities[i];
                if (e.IsTargetable && ScriptHostContext.MatchesPattern(e.Metadata, finisherPattern))
                    return true;
            }
            return false;
        }

        var interacted = false;
        for (int attempt = 1; attempt <= 3 && _ctx.IsRunning(); attempt++)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            if (!EnsureAliveAndCleanModal("KillBoss.Execution"))
                return false;
            var cur0 = _ctx.Snap();
            if (!cur0.InGame || (startHash != 0 && cur0.AreaHash != startHash))
                return false;
            if (IsBossDead(cur0, out _))
                return true;

            _ctx.Log($"[MISSION] 剧情处决交互尝试 {attempt}/3 -> [{finisherPattern}]");
            var ir = _nav.interact(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["pattern"] = finisherPattern,
                ["targetable"] = true,
            }, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["arriveDist"] = 20.0,
                ["expectZoneChange"] = false,
                ["combatRadius"] = 0.0,
                ["retries"] = 2,
                ["timeoutMs"] = 10_000,
            });
            if (ReadBoolProp(ir, "ok"))
                interacted = true;

            for (int di = 0; di < 4 && _ui.isDialogOpen(); di++)
            {
                if (ReadBoolProp(_ui.selectDialog(DefaultDialogAdvancePattern, 220), "ok"))
                    continue;
                if (ReadBoolProp(_ui.selectDialog(DefaultDialogClosePattern, 160), "ok"))
                    break;
                _ui.closeDialog();
                break;
            }

            var waitStart = _ctx.Clock.UtcNow;
            var fullExecDeadline = waitStart.AddSeconds(22);
            var waitUntil = attempt < 3 ? waitStart.AddMilliseconds(5_500) : fullExecDeadline;
            var animationStarted = false;
            var missingPolls = 0;

            while (_ctx.IsRunning() && _ctx.Clock.UtcNow < waitUntil)
            {
                _ctx.CancellationToken.ThrowIfCancellationRequested();
                var snap = _ctx.Snap();
                if (!snap.InGame || (startHash != 0 && snap.AreaHash != startHash) || _player.isDead())
                    return false;

                if (IsBossDead(snap, out var bossPresent))
                {
                    _ctx.Log("[MISSION] 剧情处决确认首领阵亡！");
                    return true;
                }

                if (interacted && !bossPresent)
                {
                    if (++missingPolls >= 3)
                    {
                        _ctx.Log("[MISSION] 剧情处决后首领实体消散，确认阵亡！");
                        return true;
                    }
                }
                else
                {
                    missingPolls = 0;
                }

                if (interacted && !animationStarted && !HasTargetableFinisher(snap))
                {
                    animationStarted = true;
                    waitUntil = fullExecDeadline;
                }

                if (_ui.isDialogOpen())
                {
                    if (!ReadBoolProp(_ui.selectDialog(DefaultDialogAdvancePattern, 200), "ok"))
                        _ui.closeDialog();
                }

                _ctx.Sleep(200);
            }

            if (animationStarted)
                break;
        }

        return false;
    }

    /// <summary>
    /// Declarative verb: navigate to an entity pattern, static Landmark, or {x, y} coordinates
    /// using the known memory map (Landmark -> AOI Watchman Route) with combat &amp; modal handling.
    /// </summary>
    public object navTo(object target, IDictionary<string, object?>? opts = null)
    {
        var arriveDist = ScriptHostContext.OptDouble(opts, "arriveDist", 16.0);
        var combatRadius = ScriptHostContext.OptDouble(opts, "combatRadius", 38.0);
        var timeoutMs = ScriptHostContext.OptInt(opts, "timeoutMs", 120_000);
        var autoLoot = ScriptHostContext.OptBool(opts, "autoLoot", true);
        var autoInteractPoi = ScriptHostContext.OptBool(opts, "autoInteractPoi", true);
        var deadline = _ctx.Clock.UtcNow.AddMilliseconds(Math.Max(1500, timeoutMs));

        if (!EnsureAliveAndCleanModal("NavTo"))
            return new { ok = false, arrived = false, reason = "player_died" };

        // Direct coordinate form: NavTo({ x: 100, y: 200 })
        if (target is IDictionary<string, object?> coords && coords.ContainsKey("x") && coords.ContainsKey("y"))
        {
            var gx = ScriptHostContext.OptDouble(coords, "x", 0);
            var gy = ScriptHostContext.OptDouble(coords, "y", 0);
            _ctx.SetStep($"[Mission] 前往坐标 ({gx:F0},{gy:F0})");
            var mr = _nav.MoveToAlongPlannedRoute(gx, gy, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["arriveDist"] = arriveDist,
                ["combatRadius"] = combatRadius,
                ["timeoutMs"] = timeoutMs,
                ["label"] = $"NavTo({gx:F0},{gy:F0})",
            },
            shouldAbortEarly: null,
            onAfterCombat: () => TryEnRouteLootAndInteract("NavTo.Coord", autoLoot, autoInteractPoi, combatRadius, forceLoot: true),
            onEnRouteTick: () => TryEnRouteLootAndInteract("NavTo.Coord", autoLoot, autoInteractPoi, combatRadius, forceLoot: false));
            var arr = ReadBoolProp(mr, "arrived");
            return new { ok = arr || _ctx.DryRun, arrived = arr, reason = ReadStringProp(mr, "reason") };
        }

        var pattern = target?.ToString() ?? "";
        if (string.IsNullOrWhiteSpace(pattern))
            return new { ok = false, arrived = false, reason = "empty_target" };

        var landmarkPattern = ScriptHostContext.OptString(opts, "landmark", pattern);
        var requireEntity = ScriptHostContext.OptBool(opts, "requireEntity", false);
        var allowUnnamedFloorStairs = ScriptHostContext.OptBool(opts, "allowUnnamedFloorStairs", false);
        var category = ScriptHostContext.OptString(opts, "category", "");
        var hasTargetableFilter = opts is not null && opts.ContainsKey("targetable");
        var targetableFilter = ScriptHostContext.OptBool(opts, "targetable", true);
        object entityFilter = string.IsNullOrEmpty(category) && !hasTargetableFilter
            ? pattern
            : BuildEntityFilter(pattern, category, hasTargetableFilter ? targetableFilter : null);

        _ctx.SetStep($"[Mission] 导航至: {pattern}");
        var startHash = _ctx.Snap().AreaHash;
        var landmarkArrived = false;
        var landmarkLogged = false;
        var landmarkUnreachableCount = 0;
        var triedTownFallbackWaypoints = false;
        var visitedLandmarks = new List<(double X, double Y)>();

        while (_ctx.IsRunning() && _ctx.Clock.UtcNow <= deadline)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            if (!EnsureAliveAndCleanModal("NavTo"))
                return new { ok = false, arrived = false, reason = "player_died" };
            var s = _ctx.Snap();
            if (!s.InGame || (startHash != 0 && s.AreaHash != startHash))
                return new { ok = false, arrived = false, reason = "zone_changed" };

            var ent = _world.findNearest(entityFilter);
            if (ent is not null)
            {
                if (ent.dist <= arriveDist)
                    return new { ok = true, arrived = true, reason = "arrived", entity = ent };

                var mr = _nav.MoveToAlongPlannedRoute(
                    ent.x, ent.y,
                    new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["arriveDist"] = arriveDist,
                        ["combatRadius"] = combatRadius,
                        ["timeoutMs"] = Math.Min(45_000, Math.Max(6000, (int)(deadline - _ctx.Clock.UtcNow).TotalMilliseconds)),
                        ["label"] = $"Entity:{ent.shortName}",
                    },
                    shouldAbortEarly: () =>
                    {
                        var cur = _world.findNearest(entityFilter);
                        return cur is not null && cur.dist <= arriveDist;
                    },
                    onAfterCombat: () => TryEnRouteLootAndInteract("NavTo.Ent", autoLoot, autoInteractPoi, combatRadius, forceLoot: true),
                    onEnRouteTick: () => TryEnRouteLootAndInteract("NavTo.Ent", autoLoot, autoInteractPoi, combatRadius, forceLoot: false));
                var latest = _world.findNearest(entityFilter);
                var arr = ReadBoolProp(mr, "arrived") || (latest is not null && latest.dist <= arriveDist);
                if (arr || _ctx.DryRun)
                    return new { ok = true, arrived = arr, reason = ReadStringProp(mr, "reason"), entity = latest ?? ent };
            }

            bool HasUnvisitedUnnamedStair(double maxDist)
            {
                if (!allowUnnamedFloorStairs || _ctx.DryRun)
                    return false;
                return _world.findTransitions().Any(t =>
                    t.targetable
                    && t.dist <= maxDist
                    && !(t.metadata ?? "").Contains('@')
                    && (t.metadata ?? "").Contains("AreaTransition_Animate", StringComparison.OrdinalIgnoreCase)
                    && !_usedInZoneTransitions.Contains(t.id)
                    && !_usedInZoneLandingZones.Any(z => (new System.Numerics.Vector2((float)t.x, (float)t.y) - z).Length() < 45f));
            }
            if (HasUnvisitedUnnamedStair(85.0))
                return new { ok = false, arrived = false, reason = "unnamed_transition_found" };

            if (!triedTownFallbackWaypoints && ResolveTownNpcFallbackWaypoints(s.AreaCode, pattern) is { Length: > 0 } townHops)
            {
                triedTownFallbackWaypoints = true;
                for (int hi = 0; hi < townHops.Length && _ctx.IsRunning() && _ctx.Clock.UtcNow <= deadline; hi++)
                {
                    if (_world.findNearest(entityFilter) is not null)
                        break;
                    var hopSnap = _ctx.Snap();
                    if (!hopSnap.InGame || (startHash != 0 && hopSnap.AreaHash != startHash))
                        return new { ok = false, arrived = false, reason = "zone_changed" };

                    int goalX = townHops[hi].X;
                    int goalY = townHops[hi].Y;
                    if (hopSnap.Terrain is { } hopTerrain)
                    {
                        if (!TryFindWalkableNear(hopTerrain, goalX, goalY, maxRadius: 12, out goalX, out goalY))
                        {
                            _ctx.Log($"[MISSION] [{s.AreaCode}] 城镇中继点 ({townHops[hi].X},{townHops[hi].Y}) 地形不可通行，跳过");
                            continue;
                        }
                        var hopPath = _nav.findPath(goalX, goalY, 400_000);
                        if (!_ctx.DryRun && !ReadBoolProp(hopPath, "reachedGoal") && !ReadBoolProp(hopPath, "isGateBridge"))
                        {
                            _ctx.Log($"[MISSION] [{s.AreaCode}] 城镇中继点 ({goalX},{goalY}) A* 不可达，跳过");
                            continue;
                        }
                    }

                    _ctx.Log($"[MISSION] [{s.AreaCode}] 目标 \"{pattern}\" 尚未进入 AOI，沿已校验城镇中继点 ({goalX},{goalY}) 前进 ({hi + 1}/{townHops.Length})");
                    var hopRemMs = Math.Max(8000, (int)(deadline - _ctx.Clock.UtcNow).TotalMilliseconds);
                    _nav.MoveToAlongPlannedRoute(
                        goalX, goalY,
                        new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["arriveDist"] = Math.Max(arriveDist, 24.0),
                            ["combatRadius"] = 0.0,
                            ["timeoutMs"] = Math.Min(35_000, hopRemMs),
                            ["label"] = $"TownHop:{goalX},{goalY}",
                        },
                        shouldAbortEarly: () => _world.findNearest(entityFilter) is not null,
                        onAfterCombat: null,
                        onEnRouteTick: null);
                    if (_ctx.DryRun)
                        return new { ok = true, arrived = false, reason = "dry_run_preview" };
                }
                if (_world.findNearest(entityFilter) is not null)
                    continue;
            }

            if (!landmarkArrived && !string.IsNullOrWhiteSpace(landmarkPattern))
            {
                var matchingLms = _world.landmarks(landmarkPattern);
                ScriptLandmark? lm = null;
                for (int li = 0; li < matchingLms.Length; li++)
                {
                    var candLm = matchingLms[li];
                    var alreadyVisited = false;
                    for (int vi = 0; vi < visitedLandmarks.Count; vi++)
                    {
                        var dx = candLm.x - visitedLandmarks[vi].X;
                        var dy = candLm.y - visitedLandmarks[vi].Y;
                        if (dx * dx + dy * dy <= 900.0)
                        {
                            alreadyVisited = true;
                            break;
                        }
                    }
                    if (!alreadyVisited)
                    {
                        lm = candLm;
                        break;
                    }
                }
                if (lm is null)
                {
                    landmarkArrived = true;
                }
                else
                {
                    var fp = _nav.findPath(lm.x, lm.y, 400_000);
                    if (!_ctx.DryRun && !ReadBoolProp(fp, "reachedGoal") && !ReadBoolProp(fp, "isGateBridge"))
                    {
                        _ctx.Log($"[MISSION] 地标 \"{lm.name}\" ({lm.x:F0},{lm.y:F0}) 位于其他楼层/隔墙不可达，跳过并探索当前层入口");
                        visitedLandmarks.Add((lm.x, lm.y));
                        landmarkLogged = false;
                        landmarkUnreachableCount = 0;
                        continue;
                    }
                    var remMs = Math.Max(8000, (int)(deadline - _ctx.Clock.UtcNow).TotalMilliseconds);
                    if (!landmarkLogged)
                    {
                        landmarkLogged = true;
                        _ctx.Log($"[MISSION] 全局地图预规划路径 -> 地标 \"{lm.name}\" ({lm.x:F0},{lm.y:F0}) dist={lm.dist:F0}格");
                    }
                    var mr = _nav.MoveToAlongPlannedRoute(
                        lm.x, lm.y,
                        new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["arriveDist"] = Math.Max(arriveDist, 22.0),
                            ["combatRadius"] = combatRadius,
                            ["timeoutMs"] = Math.Min(65_000, remMs),
                            ["label"] = $"NavLM:{lm.name}",
                        },
                        shouldAbortEarly: () => _world.findNearest(entityFilter) is not null || HasUnvisitedUnnamedStair(85.0),
                        onAfterCombat: () => TryEnRouteLootAndInteract("NavTo.LM", autoLoot, autoInteractPoi, combatRadius, forceLoot: true),
                        onEnRouteTick: () => TryEnRouteLootAndInteract("NavTo.LM", autoLoot, autoInteractPoi, combatRadius, forceLoot: false));
                    var arr = ReadBoolProp(mr, "arrived");
                    if (_ctx.DryRun)
                        return new { ok = true, arrived = arr, reason = "dry_run_preview", landmark = lm };
                    if (arr && _world.findNearest(entityFilter) is null)
                    {
                        visitedLandmarks.Add((lm.x, lm.y));
                        landmarkLogged = false;
                        landmarkUnreachableCount = 0;
                        if (!requireEntity && !lm.name.Contains("Deadend", StringComparison.OrdinalIgnoreCase))
                            return new { ok = true, arrived = true, reason = "arrived_landmark", landmark = lm };
                        _ctx.Log($"[MISSION] 抵达地标 \"{lm.name}\" ({lm.x:F0},{lm.y:F0}) 未见目标实体，继续排查其余候选地标或全图探索");
                        continue;
                    }
                    var moveReason = ReadStringProp(mr, "reason");
                    if (arr)
                    {
                        visitedLandmarks.Add((lm.x, lm.y));
                        landmarkLogged = false;
                    }
                    else if (moveReason == "gate_approach_reached")
                    {
                        landmarkUnreachableCount = 0;
                        if (combatRadius > 0 && _world.findMonsters(Math.Max(combatRadius, 48.0)).Length > 0)
                        {
                            _combat.clearNearby(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                            {
                                ["radius"] = Math.Max(combatRadius, 48.0),
                                ["timeoutMs"] = 22_000,
                                ["caller"] = "mission.navTo.gate_clear",
                            });
                        }
                        TryEnRouteLootAndInteract("NavTo.Gate", autoLoot, autoInteractPoi, combatRadius, forceLoot: false, poiMaxDist: 75.0);
                        _ctx.Runtime.RequestTerrainRefresh();
                        _ctx.Sleep(300);
                    }
                    else if (moveReason is "unreachable" or "stuck_aborted" or "unreachable_deadend")
                    {
                        landmarkUnreachableCount += moveReason == "unreachable_deadend" ? 2 : 1;
                        _ctx.Runtime.RequestTerrainRefresh();
                        TryEnRouteLootAndInteract("NavTo.Unblock", autoLoot, autoInteractPoi, combatRadius, forceLoot: false, poiMaxDist: 75.0);
                        if (landmarkUnreachableCount >= 3)
                        {
                            visitedLandmarks.Add((lm.x, lm.y));
                            landmarkLogged = false;
                            landmarkUnreachableCount = 0;
                        }
                    }
                    else
                    {
                        landmarkUnreachableCount = 0;
                    }
                    continue;
                }
            }

            if (combatRadius > 0 && _world.findMonsters(combatRadius).Length > 0)
            {
                _combat.clearNearby(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["radius"] = Math.Max(combatRadius, 48.0),
                    ["timeoutMs"] = 22_000,
                    ["caller"] = "mission.navTo.clear",
                });
                if (_ctx.DryRun) return new { ok = true, arrived = false, reason = "dry_run_preview" };
                TryEnRouteLootAndInteract("NavTo", autoLoot, autoInteractPoi, combatRadius, forceLoot: true);
                continue;
            }

            if (TryEnRouteLootAndInteract("NavTo", autoLoot, autoInteractPoi, combatRadius, forceLoot: false))
            {
                if (_ctx.DryRun) return new { ok = true, arrived = false, reason = "dry_run_preview" };
                continue;
            }

            var exp = _nav.exploreNext(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["label"] = $"NavSearch:{pattern}",
                ["combatRadius"] = combatRadius,
            });
            if (_ctx.DryRun) return new { ok = true, arrived = false, reason = "dry_run_preview" };
            if (!ReadBoolProp(exp, "moved"))
                return new { ok = false, arrived = false, reason = "target_not_found" };
            _ctx.Sleep(140);
        }

        return new { ok = false, arrived = false, reason = "timeout" };
    }

    /// <summary>
    /// Declarative verb: walk to an NPC, talk, auto-advance quest/reward options, and close dialog cleanly.
    /// </summary>
    public object talkTo(string npcPattern, IDictionary<string, object?>? opts = null)
    {
        var milestone = ScriptHostContext.OptString(opts, "milestone", "");
        if (IsMilestoneDone(milestone))
            return new { ok = true, skipped = true, reason = "milestone_already_done" };

        var optionPattern = ScriptHostContext.OptString(opts, "option", DefaultDialogAdvancePattern);
        var maxClicks = ScriptHostContext.OptInt(opts, "maxDialogClicks", 6);
        _ctx.SetStep($"[Mission] 对话 NPC: {npcPattern}");

        var landmark = ScriptHostContext.OptString(opts, "landmark", "");
        var defaultTalkTimeoutMs = !string.IsNullOrWhiteSpace(landmark)
            ? 120_000
            : (ResolveTownNpcFallbackWaypoints(_game.areaCode(), npcPattern) is not null ? 75_000 : 30_000);
        var navOpts = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["category"] = "Npc",
            ["targetable"] = true,
            ["arriveDist"] = 20.0,
            ["autoInteractPoi"] = ScriptHostContext.OptBool(opts, "autoInteractPoi", false),
            ["combatRadius"] = ScriptHostContext.OptDouble(opts, "combatRadius", 28.0),
            ["timeoutMs"] = ScriptHostContext.OptInt(opts, "timeoutMs", defaultTalkTimeoutMs),
        };
        if (!string.IsNullOrWhiteSpace(landmark))
            navOpts["landmark"] = landmark;
        var navRes = navTo(npcPattern, navOpts);
        if (!ReadBoolProp(navRes, "ok"))
            return new { ok = false, skipped = false, reason = "npc_not_found" };
        if (_ctx.DryRun)
            return new { ok = true, skipped = false, reason = "dry_run_preview" };

        var ir = _nav.interact(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["category"] = "Npc",
            ["pattern"] = npcPattern,
            ["targetable"] = true,
        }, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["arriveDist"] = 18.0,
            ["expectZoneChange"] = false,
            ["timeoutMs"] = 12_000,
        });

        var clickedOptions = 0;
        var claimedRewards = 0;
        if (ReadBoolProp(ir, "ok"))
        {
            var waitUntil = _ctx.Clock.UtcNow.AddMilliseconds(1300);
            while (_ctx.Clock.UtcNow < waitUntil
                && !_ui.isDialogOpen()
                && _ctx.Snap().ModalOverlay is not { IsOpen: true, Kind: "QuestReward" })
            {
                _ctx.Sleep(100);
            }

            claimedRewards += TryClaimOpenQuestRewards(npcPattern);

            var startAreaCode = _game.areaCode();
            for (int i = 0; i < maxClicks && _ui.isDialogOpen(); i++)
            {
                if (ReadBoolProp(_ui.selectDialog(optionPattern, 280), "ok"))
                {
                    clickedOptions++;
                    _ctx.Sleep(320);
                    var postClickSnap = _ctx.Snap();
                    if (!postClickSnap.InGame
                        || !string.Equals(postClickSnap.AreaCode, startAreaCode, StringComparison.OrdinalIgnoreCase))
                    {
                        var loadWaitUntil = _ctx.Clock.UtcNow.AddSeconds(12);
                        while (_ctx.Clock.UtcNow < loadWaitUntil && !_ctx.Snap().InGame)
                            _ctx.Sleep(150);
                        break;
                    }
                    claimedRewards += TryClaimOpenQuestRewards(npcPattern);
                    continue;
                }
                if (ReadBoolProp(_ui.selectDialog(DefaultDialogClosePattern, 180), "ok"))
                    break;
                _ui.closeDialog();
                break;
            }
            claimedRewards += TryClaimOpenQuestRewards(npcPattern);
            if (_ctx.Snap().InGame && _ui.isDialogOpen())
                _ui.closeDialog();

            MarkMilestoneDone(milestone);
            return new { ok = true, skipped = false, clickedOptions, claimedRewards, reason = "talked" };
        }

        return new { ok = false, skipped = false, clickedOptions, claimedRewards, reason = ReadStringProp(ir, "reason") };
    }

    private int TryClaimOpenQuestRewards(string caller)
    {
        var claimed = 0;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var snap = _ctx.Snap();
            if (snap.ModalOverlay is not { IsOpen: true, Kind: "QuestReward" } qr)
                break;

            if (!_ctx.EnsureInputReady($"quest_reward:{caller}", needsMouse: true, allowModalOverlay: true))
                break;

            var winW = Math.Max(800, snap.WindowWidth);
            var winH = Math.Max(600, snap.WindowHeight);
            int cx, cy;
            if (qr.ActionButton is { IsValid: true } ab)
            {
                var scale = winH / Math.Max(1.0, qr.CanvasHeight > 100f ? qr.CanvasHeight : 1600.0);
                cx = snap.WindowX + Math.Clamp((int)Math.Round((ab.AbsX + ab.Width * 0.5) * scale), 12, winW - 12);
                cy = snap.WindowY + Math.Clamp((int)Math.Round((ab.AbsY + ab.Height * 0.5) * scale), 12, winH - 12);
            }
            else
            {
                cx = snap.WindowX + (int)Math.Round(winW * 0.501);
                cy = snap.WindowY + (int)Math.Round(winH * 0.481);
            }

            _ctx.Log($"[MISSION][REWARD] 检测到任务奖励界面 (UiRoot[{qr.RootChildIndex}])，自动点击领取奖励 -> ({cx},{cy})");
            _ctx.EffectiveInput.MouseMove(cx, cy);
            _ctx.Sleep(100);
            var useNativeCtrlReward = UseNativeModifierKeys();
            if (useNativeCtrlReward) SendInputNative.KeyDown(LeftControlVk);
            else _ctx.EffectiveInput.KeyDown(LeftControlVk);
            try
            {
                _ctx.Sleep(50);
                _ctx.EffectiveInput.MouseClick(cx, cy, MouseButton.Left, 60, _ctx.CancellationToken);
                _ctx.Sleep(55);
            }
            finally
            {
                if (useNativeCtrlReward) SendInputNative.KeyUp(LeftControlVk);
                else _ctx.EffectiveInput.KeyUp(LeftControlVk);
            }
            _ctx.Sleep(450);

            var after = _ctx.Snap();
            if (after.ModalOverlay is not { IsOpen: true, Kind: "QuestReward" })
            {
                claimed++;
                continue;
            }

            // Fallback: plain LMB picks the reward onto the cursor, then park directly into a free 12x5 backpack slot.
            _ctx.EffectiveInput.MouseMove(cx, cy);
            _ctx.Sleep(80);
            _ctx.EffectiveInput.MouseClick(cx, cy, MouseButton.Left, 60, _ctx.CancellationToken);
            _ctx.Sleep(320);
            _ctx.TryParkStuckCursorItemInBag($"quest_reward:{caller}", keepInventoryOpen: false, allowSwapPark: false);
            _ctx.Sleep(260);
            if (_ctx.Snap().ModalOverlay is not { IsOpen: true, Kind: "QuestReward" })
            {
                claimed++;
                continue;
            }
            break;
        }
        return claimed;
    }

    /// <summary>
    /// Declarative verb: navigate to and interact with a quest object, chest, shrine, or waypoint.
    /// Supports <c>interactAll: true</c> to sequentially trigger multi-part quest objects (e.g. all 3 Corpse Tree
    /// <c>TreeOfSoulsNailStake</c> stakes) and verifies live state change before marking milestones complete.
    /// </summary>
    public object interact(string pattern, IDictionary<string, object?>? opts = null)
    {
        var milestone = ScriptHostContext.OptString(opts, "milestone", "");
        if (IsMilestoneDone(milestone))
            return new { ok = true, skipped = true, reason = "milestone_already_done" };

        var interactAll = ScriptHostContext.OptBool(opts, "interactAll", false)
            || pattern.Contains("NailStake", StringComparison.OrdinalIgnoreCase);
        var maxPasses = interactAll ? ScriptHostContext.OptInt(opts, "maxObjects", 5) : 1;

        _ctx.SetStep($"[Mission] 交互目标: {pattern}");
        var interactNavOpts = opts is not null
            ? new Dictionary<string, object?>(opts, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (!interactNavOpts.ContainsKey("autoInteractPoi"))
            interactNavOpts["autoInteractPoi"] = false;
        var navRes = navTo(pattern, interactNavOpts);
        if (!ReadBoolProp(navRes, "ok"))
            return new { ok = false, skipped = false, reason = "target_not_found" };
        if (_ctx.DryRun)
            return new { ok = true, skipped = false, reason = "dry_run_preview" };

        var attemptedIds = new HashSet<uint>();
        var stateChangedCount = 0;
        var clickedAny = false;
        object? lastIr = null;

        for (int pass = 0; pass < maxPasses; pass++)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            var matching = _world.entities(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["pattern"] = pattern,
                ["targetable"] = true,
            }).Where(e => !e.opened && !e.iconComplete && !attemptedIds.Contains(e.id))
              .OrderBy(e => e.dist)
              .FirstOrDefault();

            if (matching is null)
                break;

            var targetFilter = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["id"] = (int)matching.id };
            var ir = _nav.interact(targetFilter, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["arriveDist"] = ScriptHostContext.OptDouble(opts, "arriveDist", 16.0),
                ["expectZoneChange"] = ScriptHostContext.OptBool(opts, "expectZoneChange", false),
                ["combatRadius"] = ScriptHostContext.OptDouble(opts, "combatRadius", 36.0),
                ["timeoutMs"] = ScriptHostContext.OptInt(opts, "timeoutMs", 15_000),
            });
            lastIr = ir;
            attemptedIds.Add(matching.id);
            if (!ReadBoolProp(ir, "ok"))
                continue;
            clickedAny = true;

            var consumed = false;
            var settleDeadline = _ctx.Clock.UtcNow.AddMilliseconds(1300);
            while (_ctx.Clock.UtcNow < settleDeadline)
            {
                _ctx.Sleep(220);
                var afterEnt = _world.findNearest(targetFilter);
                if (afterEnt is null || !afterEnt.targetable || afterEnt.opened || afterEnt.iconComplete || _ui.isDialogOpen())
                {
                    consumed = true;
                    break;
                }
            }
            if (consumed)
            {
                stateChangedCount++;
                for (int di = 0; di < 6 && _ui.isDialogOpen(); di++)
                {
                    if (ReadBoolProp(_ui.selectDialog(DefaultDialogAdvancePattern, 220), "ok"))
                        continue;
                    if (ReadBoolProp(_ui.selectDialog(DefaultDialogClosePattern, 160), "ok"))
                        break;
                    _ui.closeDialog();
                    break;
                }
                if (_ui.isDialogOpen())
                    _ui.closeDialog();
            }

            if (!interactAll)
                break;
        }

        var ok = interactAll ? stateChangedCount > 0 : clickedAny;
        if (ok) MarkMilestoneDone(milestone);
        var reason = ok
            ? (interactAll ? $"interacted_{stateChangedCount}" : ReadStringProp(lastIr, "reason"))
            : (clickedAny ? "no_state_change" : ReadStringProp(lastIr, "reason"));
        return new { ok, skipped = false, interacted = stateChangedCount, reason, result = lastIr };
    }

    /// <summary>
    /// Opens the PoE2 Escape/Pause menu (<c>Esc</c>), clicks live <c>在記錄點重生</c> / <c>Respawn at Checkpoint</c>
    /// using memory-read <see cref="Poe2Live.ModalOverlayInfo.RespawnCheckpointButton"/>, and waits for the checkpoint
    /// reset to complete (clears per-area POI &amp; Boss caches). Useful for deterministic multi-run Boss verification.
    /// </summary>
    public object respawnAtCheckpoint(IDictionary<string, object?>? opts = null)
    {
        if (!_ctx.AllowSideEffect("mission.respawnAtCheckpoint", "Esc pause menu -> Respawn at Checkpoint"))
            return new { ok = false, respawned = false, reason = "blocked_by_qa_guard" };
        if (_ctx.DryRun)
            return new { ok = true, respawned = false, reason = "dry_run_preview" };

        var timeoutMs = ScriptHostContext.OptInt(opts, "timeoutMs", 10_000);
        var startSnap = _ctx.Snap();
        if (!startSnap.InGame)
            return new { ok = false, respawned = false, reason = "not_in_game" };
        var startGrid = startSnap.PlayerGrid;
        var startHash = startSnap.AreaHash;

        // 1) Open Escape Pause Menu cleanly (or handle already-open Respawn ConfirmDialog)
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var cur = _ctx.Snap();
            if (cur.ModalOverlay is { IsOpen: true, Kind: "PauseMenu" or "RespawnConfirmDialog" or "ConfirmDialog" })
                break;
            if (!TapUiKey(EscapeVk, 45, "mission.respawnCheckpoint.open_pause"))
                return new { ok = false, respawned = false, reason = "input_blocked" };
            var waitOpen = _ctx.Clock.UtcNow.AddMilliseconds(900);
            while (_ctx.Clock.UtcNow < waitOpen && _ctx.Snap().ModalOverlay is not { IsOpen: true, Kind: "PauseMenu" or "RespawnConfirmDialog" or "ConfirmDialog" })
                _ctx.Sleep(80);
        }

        var pauseSnap = _ctx.Snap();
        var modal = pauseSnap.ModalOverlay;
        if (modal is not { IsOpen: true, Kind: "PauseMenu" or "RespawnConfirmDialog" or "ConfirmDialog" })
            return new { ok = false, respawned = false, reason = "pause_menu_not_open" };

        if (!_ctx.EnsureInputReady("mission.respawnCheckpoint.click", needsMouse: true, allowModalOverlay: true))
            return new { ok = false, respawned = false, reason = "input_blocked" };

        if (modal.Kind == "PauseMenu")
        {
            int btnX, btnY;
            if (modal.RespawnCheckpointButton is { IsValid: true } r)
            {
                var scale = pauseSnap.WindowHeight / Math.Max(1.0, modal.CanvasHeight > 100f ? modal.CanvasHeight : 1600.0);
                var winW = Math.Max(800, pauseSnap.WindowWidth);
                var winH = Math.Max(600, pauseSnap.WindowHeight);
                btnX = pauseSnap.WindowX + Math.Clamp((int)Math.Round((r.AbsX + r.Width * 0.5) * scale), 12, winW - 12);
                btnY = pauseSnap.WindowY + Math.Clamp((int)Math.Round((r.AbsY + r.Height * 0.5) * scale), 12, winH - 12);
            }
            else
            {
                TapUiKey(EscapeVk, 40, "mission.respawnCheckpoint.close_no_btn");
                return new { ok = false, respawned = false, reason = "respawn_button_not_found" };
            }

            _ctx.Log($"[MISSION][CHECKPOINT-RESET] 点击暂停菜单 \"在記錄點重生\" -> ({btnX},{btnY})");
            _ctx.EffectiveInput.MouseMove(btnX, btnY);
            _ctx.Sleep(45);
            _ctx.EffectiveInput.MouseClick(btnX, btnY, MouseButton.Left, 50, _ctx.CancellationToken);
        }

        // 2) PoE2 shows a secondary confirmation dialog ("你確定要在上一個儲存點復活嗎？" -> 返回 / 確認).
        //    Wait briefly for it and click the live memory-read ConfirmButton (or verified ratio fallback).
        var confirmWaitDeadline = _ctx.Clock.UtcNow.AddMilliseconds(950);
        var confirmClicked = false;
        while (_ctx.Clock.UtcNow < confirmWaitDeadline)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            _ctx.Sleep(120);
            var cur = _ctx.Snap();
            if (!cur.InGame || cur.ModalOverlay is not { IsOpen: true })
                break;
            if (cur.ModalOverlay.ConfirmButton is { IsValid: true } cr)
            {
                var scale = cur.WindowHeight / Math.Max(1.0, cur.ModalOverlay.CanvasHeight > 100f ? cur.ModalOverlay.CanvasHeight : 1600.0);
                var winW = Math.Max(800, cur.WindowWidth);
                var winH = Math.Max(600, cur.WindowHeight);
                var cx = cur.WindowX + Math.Clamp((int)Math.Round((cr.AbsX + cr.Width * 0.5) * scale), 12, winW - 12);
                var cy = cur.WindowY + Math.Clamp((int)Math.Round((cr.AbsY + cr.Height * 0.5) * scale), 12, winH - 12);
                _ctx.Log($"[MISSION][CHECKPOINT-RESET] 点击确认弹窗 \"確認\" (UI-Mem) -> ({cx},{cy})");
                _ctx.EffectiveInput.MouseMove(cx, cy);
                _ctx.Sleep(45);
                _ctx.EffectiveInput.MouseClick(cx, cy, MouseButton.Left, 50, _ctx.CancellationToken);
                confirmClicked = true;
                break;
            }
        }

        if (!confirmClicked)
        {
            var cur = _ctx.Snap();
            if (cur.InGame && cur.ModalOverlay is { IsOpen: true, Kind: "PauseMenu" or "RespawnConfirmDialog" or "ConfirmDialog" })
            {
                var winW = Math.Max(800, cur.WindowWidth);
                var winH = Math.Max(600, cur.WindowHeight);
                var cx = cur.WindowX + (int)Math.Round(winW * 0.575);
                var cy = cur.WindowY + (int)Math.Round(winH * 0.547);
                _ctx.Log($"[MISSION][CHECKPOINT-RESET] 点击确认弹窗 \"確認\" (Ratio) -> ({cx},{cy})");
                _ctx.EffectiveInput.MouseMove(cx, cy);
                _ctx.Sleep(45);
                _ctx.EffectiveInput.MouseClick(cx, cy, MouseButton.Left, 50, _ctx.CancellationToken);
                confirmClicked = true;
            }
        }

        var confirmSentAt = _ctx.Clock.UtcNow;
        var deadline = confirmSentAt.AddMilliseconds(Math.Max(3000, timeoutMs));
        var respawned = false;
        var sawLoadingScreen = false;
        while (_ctx.Clock.UtcNow < deadline)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            _ctx.Sleep(180);
            var cur = _ctx.Snap();
            if (!cur.InGame)
            {
                sawLoadingScreen = true;
                continue;
            }
            var movedDist = (cur.PlayerGrid - startGrid).Length();
            if (cur.ModalOverlay is not { IsOpen: true, Kind: "PauseMenu" or "RespawnConfirmDialog" or "ConfirmDialog" }
                && (sawLoadingScreen || movedDist >= 8f || (startHash != 0 && cur.AreaHash != startHash) || (_ctx.Clock.UtcNow - confirmSentAt).TotalMilliseconds >= 1600))
            {
                respawned = true;
                break;
            }
        }

        if (respawned)
        {
            _enRouteInteractedIds.Clear();
            _enRoutePoiCooldowns.Clear();
            _lastKnownBossByArea.Clear();
            _usedInZoneTransitions.Clear();
            _usedInZoneLandingZones.Clear();
            _ctx.Sleep(700);
            _ctx.Log("[MISSION][CHECKPOINT-RESET] 已在记录点重生并重置首领/区域进度");
        }
        else
        {
            for (int esc = 0; esc < 2 && _ctx.Snap().ModalOverlay is { IsOpen: true, Kind: "PauseMenu" or "RespawnConfirmDialog" or "ConfirmDialog" }; esc++)
            {
                TapUiKey(EscapeVk, 40, "mission.respawnCheckpoint.close_timeout");
                _ctx.Sleep(180);
            }
        }

        return new { ok = respawned, respawned, reason = respawned ? "respawned" : "timeout" };
    }

    /// <summary>
    /// Declarative verb: locate an AreaTransition (entity -> landmark -> AOI Watchman Route) and enter the next zone.
    /// </summary>
    public object enterZone(string transitionPattern, IDictionary<string, object?>? opts = null)
    {
        _ctx.SetStep($"[Mission] 切换区域: {transitionPattern}");
        var startHash = _ctx.Snap().AreaHash;
        if (!_ctx.DryRun && string.Equals(_game.areaCode(), "G2_town", StringComparison.OrdinalIgnoreCase))
        {
            if (TryClickDynamicGroundLabelTransition(transitionPattern, startHash))
                return new { ok = true, zoneChanged = true, reason = "zone_changed_ground_label" };
            var dmPin = _ctx.Snap().WorldMap?.Pins.FirstOrDefault(p =>
                p.Act == 2 && !p.IsTown && p.IsVisible
                && (ScriptHostContext.MatchesPattern(p.AreaCode, transitionPattern)
                    || ScriptHostContext.MatchesPattern(p.AreaName, transitionPattern)));
            if (dmPin is not null)
            {
                if (dmPin.IsWaypointUnlocked
                    && TryTeleportViaWaypoint(dmPin.AreaCode, combatRadius: 0.0, allowPortalFallback: false))
                    return new { ok = true, zoneChanged = true, reason = "zone_changed_waypoint" };
                if (TryTravelViaDesertMap(transitionPattern, startHash))
                    return new { ok = true, zoneChanged = true, reason = "zone_changed_desert_map" };
                return new { ok = false, zoneChanged = false, reason = "desert_map_failed" };
            }
        }
        var landmarkOverride = ScriptHostContext.OptString(opts, "landmark", "");
        var combatRadius = ScriptHostContext.OptDouble(opts, "combatRadius", 38.0);
        var autoLoot = ScriptHostContext.OptBool(opts, "autoLoot", true);
        var autoInteractPoi = ScriptHostContext.OptBool(opts, "autoInteractPoi", true);
        var timeoutMs = ScriptHostContext.OptInt(opts, "timeoutMs", 240_000);
        if (_usedInZoneTransAreaHash != startHash)
        {
            _usedInZoneTransAreaHash = startHash;
            _usedInZoneTransitions.Clear();
            _usedInZoneLandingZones.Clear();
        }
        for (int floorHop = 0; floorHop < 8; floorHop++)
        {
            var navOpts = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["category"] = "Transition",
                ["targetable"] = true,
                ["requireEntity"] = true,
                ["arriveDist"] = 22.0,
                ["combatRadius"] = combatRadius,
                ["timeoutMs"] = timeoutMs,
                ["autoLoot"] = autoLoot,
                ["autoInteractPoi"] = autoInteractPoi,
                ["allowUnnamedFloorStairs"] = floorHop < 7,
            };
            if (floorHop == 0 && !string.IsNullOrWhiteSpace(landmarkOverride))
                navOpts["landmark"] = landmarkOverride;
            var navRes = navTo(transitionPattern, navOpts);
            if (!_ctx.DryRun && _ctx.Snap().AreaHash != startHash)
            {
                var curArea = _game.areaCode() ?? "";
                var landedInTown = curArea.Contains("town", StringComparison.OrdinalIgnoreCase);
                var targetIsTown = transitionPattern.Contains("town", StringComparison.OrdinalIgnoreCase)
                    || transitionPattern.Contains("營地", StringComparison.Ordinal)
                    || transitionPattern.Contains("營區", StringComparison.Ordinal)
                    || transitionPattern.Contains("車隊", StringComparison.Ordinal)
                    || transitionPattern.Contains("车队", StringComparison.Ordinal);
                if (landedInTown && !targetIsTown)
                    return new { ok = false, zoneChanged = true, reason = "redirected_to_town" };
                return new { ok = true, zoneChanged = true, reason = "zone_changed" };
            }
            if (!ReadBoolProp(navRes, "ok"))
            {
                var available = _world.findTransitions();
                var visibleMatch = available.FirstOrDefault(t =>
                    t.targetable
                    && (ScriptHostContext.MatchesPattern(t.metadata, transitionPattern)
                        || ScriptHostContext.MatchesPattern(t.shortName, transitionPattern)));
                if (visibleMatch is null)
                {
                    // Also match non-Transition portal/crane objects (e.g. G2_10_1 QuarryCrane_ExitPortal -> G2_10_2)
                    visibleMatch = _world.entities(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["pattern"] = "ExitPortal",
                        ["targetable"] = true,
                    }).FirstOrDefault(e =>
                        ScriptHostContext.MatchesPattern(e.metadata, transitionPattern)
                        || ScriptHostContext.MatchesPattern(e.shortName, transitionPattern));
                }
                if (visibleMatch is null)
                {
                    // Act 2 Ardura Caravan (G2_town) keeps ExitTransition entities marked non-targetable with stale
                    // static destination metadata (@G2_1/@G3_1), and Act 2 crane lifts expose ExitPortal ground labels!
                    if (!_ctx.DryRun && TryClickDynamicGroundLabelTransition(transitionPattern, startHash))
                        return new { ok = true, zoneChanged = true, reason = "zone_changed_ground_label" };

                    // Act 2 multi-floor zones (e.g. G2_4_1 KethEntrance_01 "樓梯") place an unnamed in-zone
                    // AreaTransition_Animate (no "@dest" suffix) at the arrived landmark leading to the lower floor.
                    if (!_ctx.DryRun && floorHop < 7)
                    {
                        var preHopSnap = _ctx.Snap();
                        var preHopGrid = preHopSnap.PlayerGrid;
                        var unnamedStair = available.FirstOrDefault(t =>
                            t.targetable
                            && t.dist <= 110.0
                            && !(t.metadata ?? "").Contains('@')
                            && (t.metadata ?? "").Contains("AreaTransition_Animate", StringComparison.OrdinalIgnoreCase)
                            && !_usedInZoneTransitions.Contains(t.id)
                            && !_usedInZoneLandingZones.Any(z => (new System.Numerics.Vector2((float)t.x, (float)t.y) - z).Length() < 45f));
                        if (unnamedStair is not null)
                        {
                            _usedInZoneTransitions.Add(unnamedStair.id);
                            _ctx.Log($"[MISSION][ENTER-ZONE] 发现无后缀跨层出口 {unnamedStair.metadata} (#{unnamedStair.id}, d={unnamedStair.dist:F1})，尝试下层推进 ({floorHop + 1}/7)");
                            _nav.interact(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                            {
                                ["id"] = (int)unnamedStair.id,
                            }, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                            {
                                ["arriveDist"] = 18.0,
                                ["expectZoneChange"] = false,
                                ["combatRadius"] = combatRadius,
                                ["timeoutMs"] = 20_000,
                            });
                            _ctx.Sleep(700);
                            var postHopSnap = _ctx.Snap();
                            if (postHopSnap.InGame && postHopSnap.AreaHash != 0 && postHopSnap.AreaHash != startHash)
                                return new { ok = true, zoneChanged = true, reason = "zone_changed_unnamed_transition" };
                            if (postHopSnap.InGame && (postHopSnap.PlayerGrid - preHopGrid).Length() >= 100f)
                            {
                                _usedInZoneLandingZones.Add(postHopSnap.PlayerGrid);
                                _ctx.Log($"[MISSION][ENTER-ZONE] 同图跨层成功 ({preHopGrid.X:F0},{preHopGrid.Y:F0}) -> ({postHopSnap.PlayerGrid.X:F0},{postHopSnap.PlayerGrid.Y:F0})，继续寻找 \"{transitionPattern}\"");
                                continue;
                            }
                        }
                    }

                    var availDesc = available.Length == 0
                        ? "none"
                        : string.Join(", ", available.Take(6).Select(t => $"{t.metadata}@({t.x:F0},{t.y:F0})"));
                    _ctx.Log($"[MISSION][ENTER-ZONE] 未找到匹配出口 \"{transitionPattern}\" | 当前区域可见出口({available.Length}): {availDesc}");
                    return new { ok = false, zoneChanged = false, reason = "transition_not_found" };
                }
                _ctx.Log($"[MISSION][ENTER-ZONE] 导航未标记到达但匹配出口已在视野内 ({visibleMatch.metadata} d={visibleMatch.dist:F1})，直接交互切图");
                if (!_ctx.DryRun && !string.Equals(visibleMatch.category, "Transition", StringComparison.OrdinalIgnoreCase))
                {
                    var objIr = _nav.interact(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["id"] = (int)visibleMatch.id,
                    }, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["arriveDist"] = 20.0,
                        ["expectZoneChange"] = true,
                        ["combatRadius"] = combatRadius,
                        ["timeoutMs"] = ScriptHostContext.OptInt(opts, "timeoutMs", 15_000),
                    });
                    var objChanged = ReadBoolProp(objIr, "zoneChanged") || (_ctx.Snap().AreaHash != startHash && startHash != 0);
                    return new { ok = objChanged || ReadBoolProp(objIr, "ok"), zoneChanged = objChanged, reason = ReadStringProp(objIr, "reason") };
                }
            }
            break;
        }
        if (_ctx.DryRun)
            return new { ok = true, zoneChanged = false, reason = "dry_run_preview" };

        var ir = _nav.interact(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["category"] = "Transition",
            ["targetable"] = true,
            ["pattern"] = transitionPattern,
        }, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["arriveDist"] = 20.0,
            ["expectZoneChange"] = true,
            ["combatRadius"] = ScriptHostContext.OptDouble(opts, "combatRadius", 38.0),
            ["timeoutMs"] = ScriptHostContext.OptInt(opts, "timeoutMs", 15_000),
        });

        var changed = ReadBoolProp(ir, "zoneChanged") || (_ctx.Snap().AreaHash != startHash && startHash != 0);
        return new { ok = changed || ReadBoolProp(ir, "ok"), zoneChanged = changed, reason = ReadStringProp(ir, "reason") };
    }

    private bool TryClickDynamicGroundLabelTransition(string transitionPattern, uint startHash)
    {
        var snap = _ctx.Snap();
        if (snap.GroundLabels is not { Count: > 0 } labels)
            return false;
        var match = labels.FirstOrDefault(lb =>
            (lb.Metadata.Contains("ExitTransition", StringComparison.OrdinalIgnoreCase)
                || lb.Metadata.Contains("AreaTransition", StringComparison.OrdinalIgnoreCase)
                || lb.Metadata.Contains("ExitPortal", StringComparison.OrdinalIgnoreCase))
            && lb.Width > 5f && lb.Height > 5f
            && ScriptHostContext.MatchesPattern(lb.Text, transitionPattern));
        if (match is null)
            return false;
        var scale = snap.WindowHeight / Math.Max(1.0, match.CanvasHeight > 0f ? match.CanvasHeight : 1600.0);
        var rawCx = (match.X + match.Width * 0.5f) * scale;
        var rawCy = (match.Y + match.Height * 0.5f) * scale;
        if (rawCx < 24.0 || rawCx > snap.WindowWidth - 24.0 || rawCy < 24.0 || rawCy > snap.WindowHeight - 24.0)
            return false;
        var (px, py) = Poe2Live.UiRectToClientPixel(
            new Poe2Live.UiRect(match.X, match.Y, match.Width, match.Height),
            snap.WindowWidth, snap.WindowHeight, match.CanvasHeight);
        var sx = snap.WindowX + px;
        var sy = snap.WindowY + py;
        if (!_ctx.EnsureInputReady($"mission.enterZone.groundLabel({match.Text})", needsMouse: true))
            return false;
        _ctx.Log($"[MISSION][ENTER-ZONE] 通过实时地面标签点击动态出口 \"{match.Text}\" -> ({sx},{sy})");
        _ctx.EffectiveInput.MouseMove(sx, sy);
        _ctx.Sleep(80);
        _ctx.EffectiveInput.MouseClick(sx, sy, MouseButton.Left, 55, _ctx.CancellationToken);
        var waitUntil = _ctx.Clock.UtcNow.AddMilliseconds(4500);
        while (_ctx.Clock.UtcNow < waitUntil)
        {
            _ctx.Sleep(150);
            var cur = _ctx.Snap();
            if (cur.InGame && cur.AreaHash != 0 && cur.AreaHash != startHash)
                return true;
        }
        return false;
    }

    private bool TryTravelViaDesertMap(string transitionPattern, uint startHash)
    {
        var snap = _ctx.Snap();
        var wm = snap.WorldMap;
        if (wm is not { HasData: true } || wm.Pins is not { Count: > 0 })
            return false;

        WorldMapPinSnapshot? MatchDesertPin(WorldMapSnapshot? w)
        {
            if (w is not { HasData: true } || w.Pins is not { Count: > 0 })
                return null;
            return w.Pins.FirstOrDefault(p =>
                p.Act == 2
                && !p.IsTown
                && p.IsVisible
                && (ScriptHostContext.MatchesPattern(p.AreaCode, transitionPattern)
                    || ScriptHostContext.MatchesPattern(p.AreaName, transitionPattern)));
        }

        var pin = MatchDesertPin(wm);
        if (pin is null)
            return false;

        // If the destination already has an unlocked waypoint, let standard waypoint TP handle it fast.
        if (pin.IsWaypointUnlocked && TryTeleportViaWaypoint(pin.AreaCode, combatRadius: 0.0, allowPortalFallback: false))
            return true;

        var mapTable = _world.entities(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["pattern"] = "MapTable",
            ["targetable"] = true,
        }).FirstOrDefault();
        if (mapTable is null)
            return false;

        // If regular U WorldMap is open instead of the caravan MapTable Desert Map, DesertDockPins
        // only exposes at most 1 dock wheel. Close it with Esc first so we cleanly open MapTable!
        if (wm.IsWorldScreenOpen && (wm.DesertDockPins?.Count ?? 0) <= 1)
        {
            _ctx.Log($"[MISSION][DESERT-MAP] 检测到普通世界地图开启(docks={wm.DesertDockPins?.Count ?? 0})，先按 Esc 关闭再点击沙漠地圖 MapTable");
            _ctx.Arbiter.ExecuteDetailed(InputPriority.Survival, inp => inp.Tap(EscapeVk, 35, _ctx.CancellationToken), _ctx.CancellationToken, requiresMouse: false);
            var closeUntil = _ctx.Clock.UtcNow.AddMilliseconds(1200);
            while (_ctx.Clock.UtcNow < closeUntil && _ctx.IsRunning())
            {
                _ctx.Sleep(100);
                snap = _ctx.Snap();
                wm = snap.WorldMap;
                if (wm is not { IsWorldScreenOpen: true })
                    break;
            }
        }

        if (wm is not { IsWorldScreenOpen: true })
        {
            _ctx.Log($"[MISSION][DESERT-MAP] 前往沙漠地圖 MapTable 选择目标 [{pin.AreaCode}] {pin.AreaName}");
            var mv = _nav.moveTo(mapTable.x, mapTable.y, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["arriveDist"] = 18.0,
                ["timeoutMs"] = 65_000,
                ["allowModalOverlay"] = false,
            });
            _nav.interact(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["pattern"] = "MapTable",
                ["targetable"] = true,
            }, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["arriveDist"] = 20.0,
                ["timeoutMs"] = 12_000,
                ["expectWorldScreen"] = true,
            });
            var openUntil = _ctx.Clock.UtcNow.AddMilliseconds(3500);
            while (_ctx.Clock.UtcNow < openUntil && _ctx.IsRunning())
            {
                _ctx.Sleep(120);
                snap = _ctx.Snap();
                wm = snap.WorldMap;
                if (wm is { IsWorldScreenOpen: true })
                    break;
            }
            if (wm is { IsWorldScreenOpen: true })
                _ctx.Sleep(350);
        }

        if (wm is not { IsWorldScreenOpen: true })
        {
            _ctx.Log($"[MISSION][DESERT-MAP] 未能打开沙漠地圖界面，目标 [{pin.AreaCode}]");
            return false;
        }

        pin = wm.FindPin(pin.AreaCode) ?? MatchDesertPin(wm);
        if (pin is null || snap.WindowWidth <= 0 || snap.WindowHeight <= 0)
            return false;

        // Match the nearest visible Act 2 caravan dock golden-wheel pin (AreaCode="G2_town" with visible badge child)
        // since the target area's own WorldMap pin marks the static landmark rather than the clickable wheel!
        WorldMapDesertDockPin? bestDock = null;
        float bestDockDist = 340f;
        if (wm.DesertDockPins is { Count: > 0 } docks)
        {
            for (int dIdx = 0; dIdx < docks.Count; dIdx++)
            {
                var dk = docks[dIdx];
                var ddx = dk.CenterX - pin.CenterX;
                var ddy = dk.CenterY - pin.CenterY;
                var dd = MathF.Sqrt(ddx * ddx + ddy * ddy);
                if (dd < bestDockDist)
                {
                    bestDockDist = dd;
                    bestDock = dk;
                }
            }
        }

        var useDock = bestDock is not null;
        // Never fall back to pin.SubIcon here: on Act 2 pins SubIcon is the optional boss skull / lore badge
        // (e.g. Kabala on G2_4_1), not a clickable caravan travel button.
        var rectX = useDock ? bestDock!.AbsX : pin.AbsX;
        var rectY = useDock ? bestDock!.AbsY : pin.AbsY;
        var rectW = useDock ? bestDock!.Width : pin.Width;
        var rectH = useDock ? bestDock!.Height : pin.Height;
        var (px, py) = Poe2Live.UiRectToClientPixel(
            new Poe2Live.UiRect(rectX, rectY, rectW, rectH),
            snap.WindowWidth, snap.WindowHeight, wm.CanvasHeight);
        var sx = snap.WindowX + px;
        var sy = snap.WindowY + py;
        _ctx.Log($"[MISSION][DESERT-MAP] 点击沙漠地圖金轮 [{pin.AreaCode}] {pin.AreaName} useDock={useDock}(d={bestDockDist:F0},n={wm.DesertDockPins?.Count ?? 0}) abs=({rectX:F0},{rectY:F0},{rectW:F0}x{rectH:F0}) main=({pin.AbsX:F0},{pin.AbsY:F0}) -> ({sx},{sy}) unlocked={pin.IsWaypointUnlocked}");

        if (!_ctx.EnsureInputReady($"mission.desert_map.click({pin.AreaCode},{sx},{sy})", needsMouse: true, allowModalOverlay: true))
            return false;

        // Hover long enough for PoE2's route wheel tooltip ("點擊以移動至 ...") to engage, and hold click without instant cursor yank.
        bool ClickGoldenWheelOnce()
        {
            _ctx.EffectiveInput.MouseMove(sx, sy);
            _ctx.Sleep(320);
            _ctx.EffectiveInput.MouseDown(MouseButton.Left);
            try
            {
                _ctx.Sleep(85);
            }
            finally
            {
                _ctx.EffectiveInput.MouseUp(MouseButton.Left);
            }
            _ctx.Sleep(150);
            return true;
        }

        ClickGoldenWheelOnce();
        var clickedRetry = false;
        var clickAt = _ctx.Clock.UtcNow;

        var waitUntil = _ctx.Clock.UtcNow.AddMilliseconds(9000);
        while (_ctx.Clock.UtcNow < waitUntil && _ctx.IsRunning())
        {
            _ctx.Sleep(180);
            var after = _ctx.Snap();
            if (!after.InGame)
            {
                waitUntil = _ctx.Clock.UtcNow.AddMilliseconds(10_000);
                continue;
            }
            if (after.AreaHash != 0 && after.AreaHash != startHash)
                return string.Equals(after.AreaCode, pin.AreaCode, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(after.AreaCode, "G2_town", StringComparison.OrdinalIgnoreCase);
            if (after.WorldMap is { IsWorldScreenOpen: false })
            {
                // Caravan drives to destination and reveals ExitTransition ground label at rear/side door (~200 cells from MapTable).
                _ctx.Sleep(900);
                if (TryClickDynamicGroundLabelTransition(transitionPattern, startHash))
                    return true;
                // Caravan drives to destination and reveals ExitTransition ground label; G2_town may expose both
                // a dummy front/side ExitTransition near MapTable (~563,297) and the real rear door (~386,344).
                // Probe distinct door clusters sorted by x ascending (rear door first) so we never stall on the dummy.
                var exitClusters = _world.entities(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["category"] = "Transition",
                })
                .Where(e => (e.metadata ?? "").Contains("ExitTransition", StringComparison.OrdinalIgnoreCase)
                    && !(e.metadata ?? "").Contains("ExpeditionSubArea", StringComparison.OrdinalIgnoreCase))
                .OrderBy(e => e.x)
                .ToList();
                var distinctDoors = new List<ScriptEntity>();
                foreach (var cand in exitClusters)
                {
                    if (!distinctDoors.Any(d => Math.Abs(d.x - cand.x) < 40.0 && Math.Abs(d.y - cand.y) < 40.0))
                        distinctDoors.Add(cand);
                }
                foreach (var exitEnt in distinctDoors)
                {
                    _ctx.Log($"[MISSION][DESERT-MAP] 商队已就位，前往出口 ({exitEnt.x:F0},{exitEnt.y:F0}) dist={exitEnt.dist:F0} 查找 \"{transitionPattern}\" 标签");
                    _nav.moveTo(exitEnt.x, exitEnt.y, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["arriveDist"] = 22.0,
                        ["timeoutMs"] = 65_000,
                        ["allowModalOverlay"] = false,
                    });
                    var postMoveWait = _ctx.Clock.UtcNow.AddMilliseconds(4500);
                    while (_ctx.Clock.UtcNow < postMoveWait && _ctx.IsRunning())
                    {
                        var postMove = _ctx.Snap();
                        if (postMove.InGame && postMove.AreaHash != 0 && postMove.AreaHash != startHash)
                            return string.Equals(postMove.AreaCode, pin.AreaCode, StringComparison.OrdinalIgnoreCase)
                                || !string.Equals(postMove.AreaCode, "G2_town", StringComparison.OrdinalIgnoreCase);
                        if (postMove.InGame)
                            break;
                        _ctx.Sleep(150);
                    }
                    _ctx.Sleep(500);
                    if (TryClickDynamicGroundLabelTransition(transitionPattern, startHash))
                        return true;
                }
                return false;
            }
            if (!clickedRetry && (_ctx.Clock.UtcNow - clickAt).TotalMilliseconds >= 2200)
            {
                clickedRetry = true;
                _ctx.Log($"[MISSION][DESERT-MAP] 沙漠地圖仍未关闭，补点一次金轮 [{pin.AreaCode}] ({sx},{sy})");
                ClickGoldenWheelOnce();
            }
        }
        return false;
    }

    public object lootNearby(IDictionary<string, object?>? opts = null)
    {
        var milestone = ScriptHostContext.OptString(opts, "milestone", "");
        if (IsMilestoneDone(milestone))
            return new { ok = true, skipped = true, reason = "milestone_already_done" };
        var res = _loot.pickupNearby(opts);
        if (!string.IsNullOrWhiteSpace(milestone))
            MarkMilestoneDone(milestone);
        return res;
    }

    /// <summary>
    /// Closed-loop town sell routine: clears immediate monsters, opens a native PoE2 Town Portal (<c>T</c>),
    /// enters town, talks to the nearest town vendor, opens <c>NPCBuyWindow</c> (<c>UiRoot[86]</c>),
    /// Ctrl+Clicks bulky sellable equipment while protecting 1x1 currency/scrolls/gems/quest items,
    /// closes the vendor window, checks unspent passives, and returns through the player's Town Portal.
    /// </summary>
    public object sellInTown(IDictionary<string, object?>? opts = null)
    {
        if (!_ctx.AllowSideEffect("mission.sellInTown", "town portal + vendor sell"))
            return new { ok = false, sold = 0, returned = false, reason = "blocked_by_qa_guard" };

        var (autoPolicy, progPolicy) = ResolveAutomationPolicies();
        var vendorPattern = ScriptHostContext.OptString(opts, "vendorPattern", DefaultVendorPattern);
        var returnToField = ScriptHostContext.OptBool(opts, "returnToField", true);
        var combatRadius = ScriptHostContext.OptDouble(opts, "combatRadius", 36.0);
        var portalKey = ScriptHostContext.OptString(opts, "portalKey", "");
        var identifyAndEquip = opts is not null && opts.ContainsKey("identifyAndEquip")
            ? ScriptHostContext.OptBool(opts, "identifyAndEquip", true)
            : (progPolicy.AutoEquipUpgrades || autoPolicy.AutoUseConsumableRewards || autoPolicy.AutoSellInTown || autoPolicy.AutoDisenchantInTown);
        var allowEquipUpgrades = opts is not null && opts.ContainsKey("equipUpgrades")
            ? ScriptHostContext.OptBool(opts, "equipUpgrades", true)
            : progPolicy.AutoEquipUpgrades;
        var allowConsumeRewards = opts is not null && opts.ContainsKey("consumeRewards")
            ? ScriptHostContext.OptBool(opts, "consumeRewards", true)
            : autoPolicy.AutoUseConsumableRewards;
        var allowDisenchantInTown = opts is not null && opts.ContainsKey("disenchant")
            ? ScriptHostContext.OptBool(opts, "disenchant", true)
            : autoPolicy.AutoDisenchantInTown;
        var allowSellInTown = opts is not null && opts.ContainsKey("sell")
            ? ScriptHostContext.OptBool(opts, "sell", true)
            : autoPolicy.AutoSellInTown;
        var allowManageGems = opts is not null && opts.ContainsKey("manageGems")
            ? ScriptHostContext.OptBool(opts, "manageGems", true)
            : autoPolicy.AutoCutAndEquipGems;

        var startSnap = _ctx.Snap();
        if (!startSnap.InGame || _player.isDead())
            return new { ok = false, sold = 0, returned = false, reason = "not_alive" };

        var startArea = startSnap.AreaCode ?? "";
        var startedInTown = startArea.Contains("town", StringComparison.OrdinalIgnoreCase);
        var usedWaypointFallbackTown = false;

        _ctx.SetStep("[Mission] 背包已满：回城出售多余装备");
        _ctx.Log($"[MISSION][SELL] 启动回城清包流程 (area={startArea}, startedInTown={startedInTown})");

        if (!startedInTown)
        {
            if (combatRadius > 0 && _world.findMonsters(Math.Min(combatRadius, 36.0)).Length > 0)
            {
                _combat.clearNearby(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["radius"] = Math.Max(combatRadius, 44.0),
                    ["timeoutMs"] = 18_000,
                    ["caller"] = "mission.sellInTown.pre_tp_clear",
                });
            }

            if (!EnsureAliveAndCleanModal("SellInTown"))
                return new { ok = false, sold = 0, returned = false, reason = "player_died" };

            var enteredTownDirectly = !returnToField && TryEnterNearbyTownTransition(105.0, combatRadius);
            if (!enteredTownDirectly)
            {
                var snapBeforeTp = _ctx.Snap();
                var curWm = snapBeforeTp.WorldMap;
                var currentActTown = ResolveActTownAreaCode(startArea);
                var currentActTownLocked = curWm is { HasData: true }
                    && !string.IsNullOrEmpty(currentActTown)
                    && !curWm.IsWaypointUnlocked(currentActTown);
                var fallbackTown = currentActTownLocked ? ResolveFallbackSellTown(curWm, startArea) : null;

                if (currentActTownLocked && !string.IsNullOrEmpty(fallbackTown))
                {
                    if (HasNearbyWaypointOrLandmark(snapBeforeTp, 180.0) && curWm!.IsWaypointUnlocked(startArea))
                    {
                        _ctx.Log($"[MISSION][SELL] 当前幕主城 {currentActTown} 尚未解锁，改用传送点跨幕前往 {fallbackTown} 完成鉴定与出售");
                        if (TryTeleportViaWaypoint(fallbackTown, combatRadius, allowPortalFallback: false))
                            usedWaypointFallbackTown = true;
                        else
                            return new { ok = false, sold = 0, returned = false, reason = "waypoint_fallback_failed" };
                    }
                    else
                    {
                        _ctx.Log($"[MISSION][SELL] 当前幕主城 {currentActTown} 尚未解锁且附近无传送点，跳过无效回城门；待回到传送点后自动跨幕至 {fallbackTown} 出售");
                        return new { ok = false, sold = 0, returned = false, reason = "act_town_locked_no_nearby_waypoint" };
                    }
                }
                else if (!TryCastAndEnterTownPortal(combatRadius, portalKey, "[MISSION][SELL]", maxPortalTries: 3, out var tpFailReason, out var dryRunRes))
                {
                    if (dryRunRes is not null)
                        return dryRunRes;
                    var postFailSnap = _ctx.Snap();
                    var postFailFallback = ResolveFallbackSellTown(postFailSnap.WorldMap, startArea);
                    if (!string.IsNullOrEmpty(postFailFallback)
                        && postFailSnap.WorldMap is { HasData: true } pfWm
                        && pfWm.IsWaypointUnlocked(startArea)
                        && HasNearbyWaypointOrLandmark(postFailSnap, 180.0))
                    {
                        _ctx.Log($"[MISSION][SELL] 回城传送门失败 ({tpFailReason})，改用传送点跨幕前往 {postFailFallback} 完成鉴定与出售");
                        if (TryTeleportViaWaypoint(postFailFallback, combatRadius, allowPortalFallback: false))
                            usedWaypointFallbackTown = true;
                        else
                            return new { ok = false, sold = 0, returned = false, reason = tpFailReason };
                    }
                    else
                    {
                        return new { ok = false, sold = 0, returned = false, reason = tpFailReason };
                    }
                }
            }

            _ctx.Sleep(750);
        }

        var postPortalArea = _ctx.Snap().AreaCode ?? "";
        if (!postPortalArea.Contains("town", StringComparison.OrdinalIgnoreCase))
        {
            _ctx.Log($"[MISSION][SELL] 回城传送后仍位于非城镇区域 ({postPortalArea})，中止出售以免误寻路场景NPC");
            return new { ok = false, sold = 0, returned = false, reason = "portal_enter_failed" };
        }

        // ── Phase B: Identify all items, auto-consume permanent stat quest items, equip upgrades & low-tier craft ──
        var identifiedCount = 0;
        var equippedCount = 0;
        var consumedCount = 0;
        var craftedCount = 0;
        var stashedCount = 0;
        var boughtCount = 0;
        int? occupiedCellsWhileOpen = null;
        List<(int ScreenX, int ScreenY)>? scannedSellTargets = null;
        List<(int ScreenX, int ScreenY)>? scannedStashTargets = null;
        var phaseBSawGems = false;
        var phaseBNeeded = identifyAndEquip && !_ctx.DryRun;
        if (phaseBNeeded && _ctx.Snap().PersistentInventory is { HasData: true } preBPinv)
        {
            var hasUnid = preBPinv.BackpackItems.Any(it => !it.IsIdentified && (it.IsEquipment || it.IsFlask));
            var hasConsumable = allowConsumeRewards && preBPinv.GetConsumableQuestRewards().Count > 0;
            var hasInspectable = allowEquipUpgrades && preBPinv.BackpackItems.Any(it =>
                (it.IsEquipment && it.Rarity != MemoryItemRarity.Normal) || it.IsFlask || it.IsCharm);
            phaseBSawGems = preBPinv.HasBackpackGem;
            if (!hasUnid && !hasConsumable && !hasInspectable)
            {
                occupiedCellsWhileOpen = preBPinv.OccupiedBagCells;
                scannedSellTargets = new List<(int ScreenX, int ScreenY)>();
                phaseBNeeded = false;
            }
        }
        if (phaseBNeeded)
        {
            TryIdentifyAndEquipInTown(
                out identifiedCount, out equippedCount, out consumedCount, out craftedCount,
                out scannedSellTargets, out scannedStashTargets, out var phaseBOccupied, out var needsScrollBuyInPhaseC,
                out phaseBSawGems,
                allowEquipAndCraft: allowEquipUpgrades,
                allowConsumeRewards: allowConsumeRewards);
            if (phaseBOccupied.HasValue)
                occupiedCellsWhileOpen = phaseBOccupied;
            if (needsScrollBuyInPhaseC)
            {
                scannedSellTargets = null;
                scannedStashTargets = null;
            }
        }

        var prepareCombatInTown = ScriptHostContext.OptBool(opts, "prepareCombat", true);
        if (prepareCombatInTown && allowManageGems && phaseBSawGems && !_ctx.DryRun)
        {
            var prepGemRes = prepareCombat(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["allocatePassives"] = false,
                ["manageGems"] = true,
                ["allocateSpirit"] = false,
                ["bindSkillBar"] = false,
                ["syncCombat"] = false,
                ["requireSafe"] = false,
            });
            if (ReadIntProp(prepGemRes, "gemsEngraved") > 0
                || ReadIntProp(prepGemRes, "skillsEquipped") > 0
                || ReadIntProp(prepGemRes, "supportsSocketed") > 0)
            {
                scannedStashTargets = null;
            }
        }

        var disenchantedCount = 0;
        if (allowDisenchantInTown && !_ctx.DryRun
            && _ctx.Snap().PersistentInventory is { HasData: true } disPinv
            && disPinv.GetDisenchantableGear().Count > 0)
        {
            disenchantedCount = TryDisenchantInTown(ref occupiedCellsWhileOpen);
        }

        var stashInTown = ScriptHostContext.OptBool(opts, "stashValuables", true);
        if (stashInTown && !_ctx.DryRun && scannedStashTargets is { Count: > 0 })
        {
            stashedCount += TryStashValuableItemsInTown(scannedStashTargets, ref occupiedCellsWhileOpen);
            scannedStashTargets = null;
        }

        var soldCount = 0;
        var phaseCSawGems = false;
        var goldBefore = _ctx.Snap().InventoryUi?.Gold ?? 0;
        int? goldAfterOpen = null;
        var vendorOpened = false;
        var forceBuyUpgrades = opts is not null && opts.ContainsKey("buyUpgrades")
            && ScriptHostContext.OptBool(opts, "buyUpgrades", false);
        var scanVendorShop = ScriptHostContext.OptBool(opts, "buyUpgrades", allowEquipUpgrades);
        var memSellCount = _ctx.Snap().PersistentInventory is { HasData: true } preSellPinv
            ? preSellPinv.GetSellableGear().Count
            : -1;
        var hasSellWork = allowSellInTown && (memSellCount > 0 || (memSellCount < 0 && (scannedSellTargets is null || scannedSellTargets.Count > 0)));
        var primaryVendorHint = _world.findNpcs(vendorPattern).FirstOrDefault(n => n.targetable)?.shortName
            ?? _world.findNpcs(DefaultVendorPattern).FirstOrDefault(n => n.targetable)?.shortName
            ?? vendorPattern;
        var needVendorVisit = hasSellWork
            || (scanVendorShop && (forceBuyUpgrades || !IsVendorShopScannedAtLevel(primaryVendorHint, _player.level())) && goldBefore >= 60);

        if (needVendorVisit)
        {
            var curAreaBeforeVendor = _ctx.Snap().AreaCode ?? "";
            if (!curAreaBeforeVendor.Contains("town", StringComparison.OrdinalIgnoreCase))
            {
                _ctx.Log($"[MISSION][SELL] 当前区域已离开城镇 ({curAreaBeforeVendor})，中止商人交互避免误点野外 NPC");
                return new { ok = false, identified = identifiedCount, equipped = equippedCount, sold = 0, returned = false, reason = "left_town_before_vendor" };
            }

            static bool IsNonVendorStoryNpc(ScriptEntity n)
            {
                var meta = n.metadata ?? "";
                var sn = n.shortName ?? "";
                // Note: UnaHoodedOneInjured / UnaAfterHealHoodedMentor / RenlyAfterIronCount / FinnHoodedMentorInjured /
                // RenlyVisitedAct2 / UnaVisitedAct2 ARE the active targetable vendor entities during those story phases!
                var isKnownVendor = sn.StartsWith("Una", StringComparison.OrdinalIgnoreCase)
                    || sn.StartsWith("Renly", StringComparison.OrdinalIgnoreCase)
                    || sn.StartsWith("Zarka", StringComparison.OrdinalIgnoreCase)
                    || sn.StartsWith("Finn", StringComparison.OrdinalIgnoreCase)
                    || sn.Equals("MarakethTrader", StringComparison.OrdinalIgnoreCase)
                    || sn.Equals("MarakethMystic", StringComparison.OrdinalIgnoreCase)
                    || sn.Equals("MarakethVastiriOutskirts", StringComparison.OrdinalIgnoreCase);
                return (meta.Contains("HoodedMentor", StringComparison.OrdinalIgnoreCase) && !sn.StartsWith("Una", StringComparison.OrdinalIgnoreCase) && !sn.StartsWith("Finn", StringComparison.OrdinalIgnoreCase))
                    || meta.Contains("CaravanGuard", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("StandAsideGuard", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("Matriarch", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("VarekTown", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("Intro", StringComparison.OrdinalIgnoreCase)
                    || (meta.Contains("VisitedAct", StringComparison.OrdinalIgnoreCase) && !isKnownVendor)
                    || meta.Contains("Kneeling", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("Summon", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("Posting", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("WeaponCache", StringComparison.OrdinalIgnoreCase)
                    || sn.Contains("Intro", StringComparison.OrdinalIgnoreCase)
                    || (sn.Contains("VisitedAct", StringComparison.OrdinalIgnoreCase) && !isKnownVendor)
                    || sn.Contains("Posting", StringComparison.OrdinalIgnoreCase)
                    || sn.Contains("WeaponCache", StringComparison.OrdinalIgnoreCase);
            }

            var candidateVendors = new List<ScriptEntity>();
            void AddVendors(IEnumerable<ScriptEntity> list)
            {
                foreach (var n in list)
                {
                    if (n.targetable && !IsNonVendorStoryNpc(n) && candidateVendors.All(c => c.id != n.id))
                        candidateVendors.Add(n);
                }
            }
            AddVendors(_world.findNpcs(vendorPattern));
            AddVendors(_world.findNpcs(DefaultVendorPattern));
            AddVendors(_world.findNpcs());

            if (candidateVendors.Count == 0 && !_ctx.DryRun)
            {
                var curTownSnap = _ctx.Snap();
                var curTownArea = curTownSnap.AreaCode ?? "";
                var fallbackTown = ResolveFallbackSellTown(curTownSnap.WorldMap, curTownArea);
                if (!string.IsNullOrEmpty(fallbackTown)
                    && !string.Equals(fallbackTown, curTownArea, StringComparison.OrdinalIgnoreCase))
                {
                    _ctx.Log($"[MISSION][SELL] 当前城镇 {curTownArea} 未找到可用商人，通过传送点跨幕前往 {fallbackTown} 出售装备");
                    if (TryTeleportViaWaypoint(fallbackTown, combatRadius, allowPortalFallback: false))
                    {
                        usedWaypointFallbackTown = true;
                        _ctx.Sleep(600);
                        AddVendors(_world.findNpcs(vendorPattern));
                        AddVendors(_world.findNpcs(DefaultVendorPattern));
                        AddVendors(_world.findNpcs());
                    }
                }
            }

            if (candidateVendors.Count > 0)
            {
                if (_ctx.DryRun)
                    return new { ok = true, identified = 0, equipped = 0, sold = 0, returned = false, reason = "dry_run_preview" };

                string openedVendorName = vendorPattern;
                for (int vIdx = 0; vIdx < Math.Min(2, candidateVendors.Count) && !vendorOpened; vIdx++)
                {
                    var vendor = candidateVendors[vIdx];
                    openedVendorName = string.IsNullOrWhiteSpace(vendor.shortName) ? vendorPattern : vendor.shortName;
                    _ctx.Log($"[MISSION][SELL] 前往城镇商人 {vendor.shortName} (#{vendor.id}, d={vendor.dist:F1}) 出售无用装备");

                    for (int attempt = 0; attempt < 3 && !vendorOpened; attempt++)
                    {
                        var vr = _nav.interact(
                            new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["id"] = (int)vendor.id },
                            new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                            {
                                ["arriveDist"] = attempt == 0 ? 18.0 : 12.0,
                                ["expectZoneChange"] = false,
                                ["retries"] = 1,
                                ["timeoutMs"] = attempt == 0 ? 18_000 : 9_000,
                            });
                        if (!ReadBoolProp(vr, "ok"))
                            continue;

                        var waitDlg = _ctx.Clock.UtcNow.AddMilliseconds(1800);
                        while (_ctx.Clock.UtcNow < waitDlg && !_ui.isDialogOpen() && !IsVendorOrInventoryOpen())
                            _ctx.Sleep(80);

                        if (IsVendorOrInventoryOpen())
                        {
                            vendorOpened = true;
                            break;
                        }

                        var advancedQuestDialog = false;
                        for (int click = 0; click < 8 && _ui.isDialogOpen() && !IsVendorOrInventoryOpen(); click++)
                        {
                            if (ReadBoolProp(_ui.selectDialog(DefaultVendorSellOptionPattern, 350), "ok"))
                                break;
                            if (ReadBoolProp(_ui.selectDialog(DefaultDialogAdvancePattern, 320), "ok"))
                            {
                                advancedQuestDialog = true;
                                _ctx.Sleep(250);
                                continue;
                            }
                            break;
                        }

                        var waitVendor = _ctx.Clock.UtcNow.AddMilliseconds(1500);
                        while (_ctx.Clock.UtcNow < waitVendor && !IsVendorOrInventoryOpen())
                            _ctx.Sleep(100);

                        vendorOpened = IsVendorOrInventoryOpen();
                        if (!vendorOpened && advancedQuestDialog)
                        {
                            _ctx.Log($"[MISSION][SELL] 与 {vendor.shortName} 完成了任务/剧情对话，重新交互以打开商店出售装备 (attempt={attempt + 2}/3)");
                            _ctx.Sleep(350);
                        }
                    }
                }

                // Safe Ctrl+Click sell loop: ONLY sell exact Ctrl+C classified unwanted gear (protects Currency/Gems/
                // QuestItems/Charms/Waystones/Uniques). NEVER blind-sweep inventory columns when Ctrl+C scan fails!
                if (vendorOpened)
                {
                    // Fallback / Scroll-Buy path: if Phase B missed opening Inventory OR deferred because bag had
                    // unidentified gear with 0 Scrolls of Wisdom, PoE2's Vendor window HAS opened both the shop
                    // and the full right-hand Inventory + Equipment paper-doll — buy scrolls, identify, equip, craft!
                    if (scannedSellTargets is null && !_ctx.DryRun)
                    {
                        var waitItemsUntil = _ctx.Clock.UtcNow.AddMilliseconds(500);
                        while (_ctx.Clock.UtcNow < waitItemsUntil
                            && (_ctx.Snap().InventoryUi?.Items.Count ?? 0) == 0
                            && _ctx.Snap().PersistentInventory is not { HasData: true, BackpackItems.Count: > 0 })
                            _ctx.Sleep(75);
                        TryIdentifyAndEquipInTown(
                            out var cId, out var cEq, out var cCons, out var cCraft, out scannedSellTargets,
                            out var phaseCStashTargets, out var phaseCOccupied, out _, out phaseCSawGems,
                            allowEquipAndCraft: true,
                            allowVendorScrollBuy: true);
                        identifiedCount += cId;
                        equippedCount += cEq;
                        consumedCount += cCons;
                        craftedCount += cCraft;
                        if (phaseCStashTargets is { Count: > 0 })
                            scannedStashTargets = phaseCStashTargets;
                        if (phaseCOccupied.HasValue)
                            occupiedCellsWhileOpen = phaseCOccupied;
                    }

                    var snapNow = _ctx.Snap();
                    var invUi = snapNow.InventoryUi ?? Poe2Live.InventoryUiInfo.Empty;
                    goldBefore = invUi.Gold;
                    List<(int ScreenX, int ScreenY)> targets;
                    if (!allowSellInTown)
                    {
                        targets = new List<(int ScreenX, int ScreenY)>();
                    }
                    else if (snapNow.PersistentInventory is { HasData: true } liveSellPinv)
                    {
                        targets = BuildMemorySellClickTargets(snapNow, liveSellPinv);
                    }
                    else if (scannedSellTargets is not null)
                    {
                        targets = scannedSellTargets;
                    }
                    else
                    {
                        _ctx.Log("[MISSION][SELL] 背包 Ctrl+C 扫描未成功，为保护高价值通货/传奇/宝石已安全中止自动出售");
                        targets = BuildSellClickTargets(snapNow, invUi);
                    }

                    if (targets.Count > 0 && _ctx.EnsureInputReady("mission.sellInTown.ctrl_click", needsMouse: true, allowModalOverlay: true))
                    {
                        if (_ctx.Snap().InventoryUi?.HasCursorItem == true)
                            _ctx.TryParkStuckCursorItemInBag("mission.sellInTown.pre_sell_cursor", keepInventoryOpen: true, allowSwapPark: true);

                        const string modeDesc = "已鉴定筛选后的无用装备（自动保护通货/卷轴/宝石/任务物品/传奇）";
                        _ctx.Log($"[MISSION][SELL] 商人界面已开启，准备单次按住 Ctrl 快速出售 {targets.Count} 件{modeDesc}");
                        var useNativeCtrl = UseNativeModifierKeys();
                        if (useNativeCtrl) SendInputNative.KeyDown(LeftControlVk);
                        else _ctx.EffectiveInput.KeyDown(LeftControlVk);
                        try
                        {
                            _ctx.Sleep(30);
                            for (int i = 0; i < targets.Count; i++)
                            {
                                _ctx.CancellationToken.ThrowIfCancellationRequested();
                                var curSnap = _ctx.Snap();
                                var curInv = curSnap.InventoryUi;
                                if (curInv is { IsVendorWindowOpen: false, IsInventoryOpen: false })
                                    break;
                                var preItems = curInv?.Items.Count ?? 0;
                                var preMemItems = curSnap.PersistentInventory?.BackpackItems.Count ?? 0;
                                var preGold = curInv?.Gold ?? 0;
                                var (sx, sy) = targets[i];
                                _ctx.EffectiveInput.MouseMove(sx, sy);
                                _ctx.Sleep(18);
                                _ctx.EffectiveInput.MouseClick(sx, sy, MouseButton.Left, 28, _ctx.CancellationToken);
                                if (_ctx.IsLiveNativeInput)
                                {
                                    var confirmed = false;
                                    var waitSold = _ctx.Clock.UtcNow.AddMilliseconds(120);
                                    while (_ctx.Clock.UtcNow < waitSold)
                                    {
                                        _ctx.Sleep(22);
                                        var afterSnap = _ctx.Snap();
                                        var afterClick = afterSnap.InventoryUi;
                                        var afterMemItems = afterSnap.PersistentInventory?.BackpackItems.Count ?? preMemItems;
                                        if (afterMemItems < preMemItems
                                            || (afterClick is not null && (afterClick.Items.Count < preItems || afterClick.Gold > preGold)))
                                        {
                                            confirmed = true;
                                            break;
                                        }
                                    }
                                    if (confirmed)
                                        soldCount++;
                                }
                                else
                                {
                                    soldCount++;
                                }
                            }
                        }
                        finally
                        {
                            if (useNativeCtrl) SendInputNative.KeyUp(LeftControlVk);
                            else _ctx.EffectiveInput.KeyUp(LeftControlVk);
                        }
                        _ctx.Sleep(120);
                    }

                    var postSaleInv = _ctx.Snap().InventoryUi;
                    if (postSaleInv is not null)
                    {
                        if (postSaleInv.Gold > 0)
                            goldAfterOpen = postSaleInv.Gold;
                        if (postSaleInv.IsInventoryOpen || postSaleInv.IsVendorWindowOpen)
                            occupiedCellsWhileOpen = postSaleInv.OccupiedCells;
                    }

                    var curPlayerLv = _player.level();
                    var shouldScanShopNow = scanVendorShop
                        && !_ctx.DryRun
                        && IsVendorOrInventoryOpen()
                        && (forceBuyUpgrades || !IsVendorShopScannedAtLevel(openedVendorName, curPlayerLv));
                    if (shouldScanShopNow)
                    {
                        boughtCount = TryScanAndBuyVendorUpgrades(ref equippedCount);
                        MarkVendorShopScannedAtLevel(openedVendorName, curPlayerLv);
                        var postBuyInv = _ctx.Snap().InventoryUi;
                        if (postBuyInv is not null)
                        {
                            if (postBuyInv.Gold >= 0)
                                goldAfterOpen = postBuyInv.Gold;
                            if (postBuyInv.IsInventoryOpen || postBuyInv.IsVendorWindowOpen)
                                occupiedCellsWhileOpen = postBuyInv.OccupiedCells;
                        }
                    }

                    // Close vendor & inventory panels cleanly
                    for (int c = 0; c < 2 && (IsVendorOrInventoryOpen() || _ui.isDialogOpen()); c++)
                    {
                        if (TapUiKey(EscapeVk, 35, "mission.sellInTown.close_vendor"))
                            _ctx.Sleep(200);
                    }
                }
                else if (_ui.isDialogOpen())
                {
                    _ui.closeDialog();
                }
            }
            else
            {
                _ctx.Log("[MISSION][SELL] 城镇中未找到可用商人");
            }
        }
        else
        {
            vendorOpened = true; // All backpack gear was equipped or protected; no vendor trip needed
        }

        // Phase C.2.5: Engrave uncut gems, equip cut skills & socket supports BEFORE Phase C.3 stashes spare gems!
        if (prepareCombatInTown && allowManageGems && phaseCSawGems && !_ctx.DryRun)
        {
            var prepGemRes = prepareCombat(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["allocatePassives"] = false,
                ["manageGems"] = true,
                ["allocateSpirit"] = false,
                ["bindSkillBar"] = false,
                ["syncCombat"] = false,
                ["requireSafe"] = false,
            });
            if (ReadIntProp(prepGemRes, "gemsEngraved") > 0
                || ReadIntProp(prepGemRes, "skillsEquipped") > 0
                || ReadIntProp(prepGemRes, "supportsSocketed") > 0)
            {
                scannedStashTargets = null;
            }
        }

        // Phase C.3: If Phase C discovered Uniques/valuables/un-equippable upgrades while in Vendor, deposit them into town Stash now!
        if (stashInTown && !_ctx.DryRun && scannedStashTargets is { Count: > 0 })
        {
            stashedCount += TryStashValuableItemsInTown(scannedStashTargets, ref occupiedCellsWhileOpen);
        }

        var goldAfter = goldAfterOpen ?? (_ctx.Snap().InventoryUi?.Gold ?? goldBefore);
        if (soldCount > 0 || disenchantedCount > 0 || stashedCount > 0 || equippedCount > 0 || consumedCount > 0 || goldAfter > goldBefore
            || occupiedCellsWhileOpen is < 48
            || (_ctx.Snap().InventoryUi is { HasItemScan: true, OccupiedCells: < 48 }))
        {
            _loot.resetFullBagFlag();
            _loot.clearBlacklist();
        }

        // Opportunity check: allocate passives, unused Spirit (e.g. from newly equipped Sceptre),
        // and bind any newly unlocked/equipped skills onto the skill bar while safely in town!
        if (prepareCombatInTown && !_ctx.DryRun)
        {
            prepareCombat(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["allocatePassives"] = ShouldAttemptPassivesNow(),
                ["manageGems"] = false,
                ["allocateSpirit"] = true,
                ["bindSkillBar"] = true,
                ["syncCombat"] = true,
                ["requireSafe"] = false,
            });
        }
        else if (ShouldAttemptPassivesNow())
        {
            TryRunPassivesOncePerState();
        }

        var returned = startedInTown;
        if (!startedInTown && returnToField)
        {
            var curReturnArea = _game.areaCode();
            if (string.Equals(curReturnArea, startArea, StringComparison.OrdinalIgnoreCase))
            {
                returned = true;
            }
            else
            {
                if (!curReturnArea.Contains("town", StringComparison.OrdinalIgnoreCase))
                {
                    _ctx.Log($"[MISSION][SELL] 检测到误触城镇入口进入 [{curReturnArea}]，通过原入口返回城镇保留原回城传送门");
                    TryEnterNearbyTownTransition(130.0, combatRadius);
                    curReturnArea = _game.areaCode();
                }

                if (curReturnArea.Contains("town", StringComparison.OrdinalIgnoreCase))
                {
                    // Live-verified (06:55:27): after auto-equipping a newly looted/swapped flask in town,
                    // always refill at the town HealingWell before taking the portal back so we never enter
                    // a Boss arena with 0/7 Life Flasks!
                    var preReturnPinv = _ctx.Snap().PersistentInventory;
                    if (preReturnPinv is { HasData: true }
                        && (preReturnPinv.LifeFlaskUsesRemaining < 5 || preReturnPinv.ManaFlaskUsesRemaining < 5))
                    {
                        var well = _world.findNearest("HealingWell");
                        if (well is not null)
                        {
                            _ctx.Log($"[MISSION][SELL] 回传前药剂未满 (life={preReturnPinv.LifeFlaskUsesRemaining}, mana={preReturnPinv.ManaFlaskUsesRemaining})，顺路使用水井补满");
                            _nav.interact(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["id"] = well.id },
                                new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                                {
                                    ["arriveDist"] = 20.0,
                                    ["expectZoneChange"] = false,
                                    ["retries"] = 2,
                                    ["timeoutMs"] = 10_000,
                                });
                            _ctx.Sleep(350);
                        }
                    }

                    if (usedWaypointFallbackTown)
                    {
                        _ctx.Log($"[MISSION][SELL] 跨幕出售完成，通过传送点返回原图 {startArea}");
                        returned = TryTeleportViaWaypoint(startArea, combatRadius, allowPortalFallback: false)
                            || string.Equals(_game.areaCode(), startArea, StringComparison.OrdinalIgnoreCase);
                    }
                    else
                    {
                        var townPortal = _world.findPortals().FirstOrDefault(p => p.targetable)
                            ?? _world.findPortals().FirstOrDefault();
                        if (townPortal is not null)
                        {
                            if (townPortal.dist > 20.0)
                            {
                                _ctx.Log($"[MISSION][SELL] 走近城镇传送门 ({townPortal.x:F0},{townPortal.y:F0}) dist={townPortal.dist:F1}格 后返回原图");
                                _nav.MoveToAlongPlannedRoute(
                                    townPortal.x, townPortal.y,
                                    new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                                    {
                                        ["arriveDist"] = 16.0,
                                        ["combatRadius"] = 0.0,
                                        ["timeoutMs"] = 12_000,
                                        ["label"] = "ReturnTownPortal",
                                    },
                                    shouldAbortEarly: () => string.Equals(_game.areaCode(), startArea, StringComparison.OrdinalIgnoreCase),
                                    onAfterCombat: null,
                                    onEnRouteTick: null);
                            }

                            if (string.Equals(_game.areaCode(), startArea, StringComparison.OrdinalIgnoreCase))
                            {
                                returned = true;
                            }
                            else if (_game.areaCode().Contains("town", StringComparison.OrdinalIgnoreCase))
                            {
                                var retRes = _nav.interact(
                                    new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                                    {
                                        ["id"] = (int)townPortal.id,
                                        ["category"] = "Transition",
                                    },
                                    new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                                    {
                                        ["arriveDist"] = 18.0,
                                        ["expectZoneChange"] = true,
                                        ["retries"] = 3,
                                        ["timeoutMs"] = 15_000,
                                        ["zoneChangeWaitMs"] = 3500,
                                    });
                                returned = ReadBoolProp(retRes, "zoneChanged")
                                    || string.Equals(_game.areaCode(), startArea, StringComparison.OrdinalIgnoreCase);
                            }
                        }
                    }
                }
            }
        }

        // ── Phase D.2: Resume picking up any leftover ground drops left behind when the bag filled up! ──
        var resumedLootCount = 0;
        if (!startedInTown && returnToField && returned && !_ctx.DryRun && !_loot.isInventoryFull())
        {
            _ctx.Sleep(350);
            if (combatRadius > 0 && _world.findMonsters(24.0).Length > 0)
            {
                _combat.clearNearby(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["radius"] = Math.Min(combatRadius, 36.0),
                    ["timeoutMs"] = 10_000,
                    ["caller"] = "mission.sellInTown.post_return_clear",
                });
            }
            if (_world.findMonsters(20.0).Length == 0 && !_player.isDead())
            {
                var resumeRes = _loot.pickupNearby(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["maxDist"] = 55.0,
                    ["maxItems"] = 12,
                    ["dangerRadius"] = 22.0,
                    ["timeoutMs"] = 8500,
                });
                resumedLootCount = ReadIntProp(resumeRes, "picked");
                if (resumedLootCount > 0)
                    _ctx.Log($"[MISSION][SELL] 传回原图后自动补捡 {resumedLootCount} 件之前未拾取的地面掉落");
            }
        }

        var ok = vendorOpened && (startedInTown || !returnToField || returned);
        var reason = !vendorOpened
            ? "vendor_open_failed"
            : (!returned && returnToField && !startedInTown ? "return_portal_failed" : "sold_and_returned");
        _ctx.Log($"[MISSION][SELL] 回城整理结束: ok={ok} identified={identifiedCount} consumed={consumedCount} equipped={equippedCount} crafted={craftedCount} stashed={stashedCount} bought={boughtCount} sold={soldCount} resumedLoot={resumedLootCount} gold={goldBefore}->{goldAfter} returned={returned} reason={reason}");
        return new { ok, identified = identifiedCount, consumed = consumedCount, equipped = equippedCount, crafted = craftedCount, stashed = stashedCount, bought = boughtCount, sold = soldCount, resumedLoot = resumedLootCount, goldBefore, goldAfter, returned, reason };
    }

    private sealed class ScannedBagEntry
    {
        public Poe2Live.InventorySlotItem Slot { get; init; }
        public int ScreenX { get; init; }
        public int ScreenY { get; init; }
        public ParsedPoe2Item? Parsed { get; set; }
        public bool IsNowEmpty { get; set; }
        public bool KeepForStash { get; set; }
    }

    private bool TryIdentifyAllWithHoodedOne()
    {
        var hooded = _world.findNpcs(DefaultHoodedOnePattern)
            .FirstOrDefault(n => n.targetable
                && !n.shortName.StartsWith("Finn", StringComparison.OrdinalIgnoreCase)
                && !n.shortName.StartsWith("Una", StringComparison.OrdinalIgnoreCase)
                && !n.shortName.StartsWith("Renly", StringComparison.OrdinalIgnoreCase));
        if (hooded is null)
            return false;

        _ctx.Log($"[MISSION][IDENTIFY] 发现兜帽人 {hooded.shortName} (#{hooded.id}, d={hooded.dist:F1})，自动免费一键鉴定全部背包装备");
        var ir = _nav.interact(
            new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["id"] = (int)hooded.id },
            new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["arriveDist"] = 18.0,
                ["expectZoneChange"] = false,
                ["timeoutMs"] = 16_000,
            });
        if (!ReadBoolProp(ir, "ok"))
            return false;

        var waitDlg = _ctx.Clock.UtcNow.AddMilliseconds(2800);
        while (_ctx.Clock.UtcNow < waitDlg && !_ui.isDialogOpen())
            _ctx.Sleep(100);

        var clickedIdentify = false;
        if (_ui.isDialogOpen())
        {
            clickedIdentify = ReadBoolProp(_ui.selectDialog(DefaultIdentifyOptionPattern, 320), "ok");
            if (clickedIdentify)
                _ctx.Log("[MISSION][IDENTIFY] 已通过兜帽人免费鉴定全部装备");
            else
            {
                var opts = _ctx.Snap().NpcDialog?.Options;
                var optSummary = opts is { Count: > 0 }
                    ? string.Join(" | ", opts.Take(6).Select(o => o.Text))
                    : "(none)";
                _ctx.Log($"[MISSION][IDENTIFY] 兜帽人对话未匹配鉴定项，当前选项: {optSummary}");
            }
            if (_ui.isDialogOpen())
                _ui.closeDialog();
        }
        else
        {
            _ctx.Log("[MISSION][IDENTIFY] 点击兜帽人后 2.8s 内未打开对话框");
        }
        return clickedIdentify;
    }

    private bool UseNativeModifierKeys()
        => _ctx.IsLiveNativeInput && _ctx.Arbiter.Capabilities.Mode == InputExecutionMode.HybridBackgroundKeys;

    private bool TapUiKey(ushort vk, int holdMs, string desc)
    {
        var useNative = UseNativeModifierKeys();
        if (!_ctx.EnsureInputReady(desc, needsMouse: useNative, allowModalOverlay: true))
            return false;
        if (useNative)
            SendInputNative.Tap(vk, holdMs, _ctx.CancellationToken);
        else
            _ctx.EffectiveInput.Tap(vk, holdMs, _ctx.CancellationToken);
        return true;
    }

    private string? TryCopyItemTextAt(int screenX, int screenY)
    {
        if (!_ctx.EnsureInputReady($"mission.inspect_item({screenX},{screenY})", needsMouse: true, allowModalOverlay: true))
            return null;

        _ctx.Runtime.ClearClipboard();
        _ctx.EffectiveInput.MouseMove(screenX, screenY);
        _ctx.Sleep(65);
        var useNativeCtrl = UseNativeModifierKeys();
        if (useNativeCtrl)
            SendInputNative.KeyDown(LeftControlVk);
        else
            _ctx.EffectiveInput.KeyDown(LeftControlVk);
        try
        {
            _ctx.Sleep(20);
            if (useNativeCtrl)
                SendInputNative.Tap(CopyKeyVk, 25, _ctx.CancellationToken);
            else
                _ctx.EffectiveInput.Tap(CopyKeyVk, 25, _ctx.CancellationToken);
            _ctx.Sleep(20);
        }
        finally
        {
            if (useNativeCtrl)
                SendInputNative.KeyUp(LeftControlVk);
            else
                _ctx.EffectiveInput.KeyUp(LeftControlVk);
        }

        _ctx.Sleep(55);
        var text = _ctx.Runtime.ReadClipboardText();
        if (string.IsNullOrWhiteSpace(text))
        {
            _ctx.Sleep(55);
            text = _ctx.Runtime.ReadClipboardText();
        }
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static ParsedPoe2Item BuildParsedFromMemory(MemoryItemSnapshot m)
    {
        var category = m.IsQuestItem ? Poe2ItemCategory.QuestItem
            : m.IsCurrency ? Poe2ItemCategory.Currency
            : m.IsSkillGem ? Poe2ItemCategory.Gem
            : m.IsFlask ? Poe2ItemCategory.Flask
            : m.IsEquipment ? Poe2ItemCategory.Equipment
            : m.Metadata.Contains("/Waystone", StringComparison.OrdinalIgnoreCase) ? Poe2ItemCategory.Waystone
            : m.Metadata.Contains("/Charm", StringComparison.OrdinalIgnoreCase) ? Poe2ItemCategory.Charm
            : Poe2ItemCategory.Unknown;

        var gemKind = Poe2GemKind.None;
        if (m.IsSkillGem)
        {
            if (m.IsUncutGem)
            {
                gemKind = m.IsUncutSupportGem ? Poe2GemKind.UncutSupport
                    : m.IsUncutSpiritGem ? Poe2GemKind.UncutSpirit
                    : Poe2GemKind.UncutSkill;
            }
            else
            {
                gemKind = m.IsSupportGem ? Poe2GemKind.CutSupport
                    : (m.Metadata.Contains("Spirit", StringComparison.OrdinalIgnoreCase)
                        || m.Metadata.Contains("Reservation", StringComparison.OrdinalIgnoreCase)) ? Poe2GemKind.CutSpirit
                    : Poe2GemKind.CutSkill;
            }
        }

        var rarity = m.Rarity.ToString();
        var isProtected = m.IsQuestItem || m.IsCurrency || m.IsSkillGem || m.Rarity == MemoryItemRarity.Unique;
        var name = !string.IsNullOrWhiteSpace(m.DisplayName) ? m.DisplayName : m.BaseId;
        return new ParsedPoe2Item(
            RawText: m.Metadata,
            Name: name,
            BaseType: name,
            ItemClass: category.ToString(),
            Rarity: rarity,
            Category: category,
            Slot: null,
            IsUnidentified: !m.IsIdentified,
            IsScrollOfWisdom: m.IsScrollOfWisdom,
            IsProtectedFromSale: isProtected,
            Equipment: null,
            IsPermanentStatConsumable: m.IsPermanentQuestConsumable,
            CraftOrbKind: SafeCraftOrbKind.None,
            IsHighValueProtectedCurrency: m.IsCurrency && !m.IsScrollOfWisdom,
            ModLineCount: m.ExplicitMods.Count,
            QualityPct: 0,
            GemKind: gemKind,
            GemLevel: m.EffectiveGemLevel);
    }

    internal void RunTownIdentifyAndEquipOnly(bool allowConsumeRewards = true)
    {
        TryIdentifyAndEquipInTown(
            out _, out _, out _, out _,
            out _, out _, out _, out _, out _,
            allowEquipAndCraft: true,
            allowVendorScrollBuy: false,
            allowConsumeRewards: allowConsumeRewards);
    }

    private void TryIdentifyAndEquipInTown(
        out int identifiedCount,
        out int equippedCount,
        out int consumedCount,
        out int craftedCount,
        out List<(int ScreenX, int ScreenY)>? scannedSellTargets,
        out List<(int ScreenX, int ScreenY)>? scannedStashTargets,
        out int? observedOccupiedCells,
        out bool needsScrollBuyInPhaseC,
        out bool hasBagGems,
        bool allowEquipAndCraft = true,
        bool allowVendorScrollBuy = false,
        bool allowConsumeRewards = true)
    {
        identifiedCount = 0;
        equippedCount = 0;
        consumedCount = 0;
        craftedCount = 0;
        scannedSellTargets = null;
        scannedStashTargets = null;
        observedOccupiedCells = null;
        needsScrollBuyInPhaseC = false;
        hasBagGems = false;

        // 1) Free mass-identification via The Hooded One when available in town (only before opening Vendor)
        var usedHoodedOne = !allowVendorScrollBuy && allowEquipAndCraft && TryIdentifyAllWithHoodedOne();

        // 2) Open Inventory panel ('I') so we can inspect items via Ctrl+C, fallback-ID with Scrolls of Wisdom, and equip upgrades
        var openedByUs = false;
        if (!allowVendorScrollBuy && !IsVendorOrInventoryOpen())
        {
            _ctx.DismissBlockingModalIfOpen("mission.sellInTown.pre_inventory");
            for (int openTry = 0; openTry < 3 && !IsVendorOrInventoryOpen(); openTry++)
            {
                if (!TapUiKey(InventoryKeyVk, 50, "mission.sellInTown.open_inventory"))
                    return;
                openedByUs = true;
                var waitOpen = _ctx.Clock.UtcNow.AddMilliseconds(950);
                while (_ctx.Clock.UtcNow < waitOpen && !IsVendorOrInventoryOpen())
                    _ctx.Sleep(90);
            }
        }

        (int Sx, int Sy)? lastTouchedEquipPt = null;
        string lastTouchedEquipLabel = "";
        try
        {
            var snap = _ctx.Snap();
            var inv = snap.InventoryUi;
            var pinv = snap.PersistentInventory;
            var hasMemInv = pinv is { HasData: true } && pinv.BackpackItems.Count > 0;
            if (inv is null || (!inv.IsInventoryOpen && !inv.IsVendorWindowOpen) || (!hasMemInv && inv.Items.Count == 0) || snap.WindowWidth <= 0 || snap.WindowHeight <= 0)
            {
                if (inv is not null && (inv.IsInventoryOpen || inv.IsVendorWindowOpen))
                    observedOccupiedCells = hasMemInv ? pinv!.OccupiedBagCells : inv.OccupiedCells;
                _ctx.Log($"[MISSION][SELL] {(allowVendorScrollBuy ? "PhaseC" : "PhaseB")} 背包未就绪 (invOpen={inv?.IsInventoryOpen ?? false}, vendorOpen={inv?.IsVendorWindowOpen ?? false}, items={inv?.Items.Count ?? 0}, memItems={pinv?.BackpackItems.Count ?? 0})");
                return;
            }
            observedOccupiedCells = hasMemInv ? pinv!.OccupiedBagCells : inv.OccupiedCells;

            var scale = snap.WindowHeight / Math.Max(1.0, inv.CanvasHeight > 100f ? inv.CanvasHeight : 1600.0);
            var winW = Math.Max(800, snap.WindowWidth);
            var winH = Math.Max(600, snap.WindowHeight);

            var entries = new List<ScannedBagEntry>(hasMemInv ? pinv!.BackpackItems.Count : inv.Items.Count);
            int parsedCount = 0;
            (int Sx, int Sy)? wisdomScrollPt = null;
            ScannedBagEntry? wisdomScrollEntry = null;

            if (hasMemInv)
            {
                for (int i = 0; i < pinv!.BackpackItems.Count; i++)
                {
                    _ctx.CancellationToken.ThrowIfCancellationRequested();
                    var memItem = pinv.BackpackItems[i];
                    if (!POE2Radar.Overlay.Runtime.MemoryVerifiedUiOps.TryBagCellToScreenPixel(
                            snap, memItem.Col, memItem.Row, memItem.CellsW, memItem.CellsH, out var sx, out var sy))
                        continue;

                    bool needsFullTooltip = allowEquipAndCraft
                        && memItem.IsIdentified
                        && ((memItem.IsEquipment && memItem.Rarity != MemoryItemRarity.Normal)
                            || memItem.IsFlask
                            || (memItem.IsCurrency && !memItem.IsScrollOfWisdom && memItem.Metadata.Contains("Upgrade", StringComparison.OrdinalIgnoreCase)));
                    var parsed = needsFullTooltip
                        ? Poe2ItemTextParser.Parse(TryCopyItemTextAt(sx, sy)) ?? BuildParsedFromMemory(memItem)
                        : BuildParsedFromMemory(memItem);

                    var syntheticSlot = new Poe2Live.InventorySlotItem(
                        memItem.EntityAddress, memItem.Col, memItem.Row, memItem.CellsW, memItem.CellsH,
                        0f, 0f, 0f, 0f);
                    var entryObj = new ScannedBagEntry { Slot = syntheticSlot, ScreenX = sx, ScreenY = sy, Parsed = parsed };
                    parsedCount++;
                    if (parsed.IsScrollOfWisdom && wisdomScrollPt is null)
                    {
                        wisdomScrollPt = (sx, sy);
                        wisdomScrollEntry = entryObj;
                    }
                    entries.Add(entryObj);
                }
            }
            else
            {
                for (int i = 0; i < inv.Items.Count; i++)
                {
                    _ctx.CancellationToken.ThrowIfCancellationRequested();
                    var it = inv.Items[i];
                    var sx = snap.WindowX + Math.Clamp((int)Math.Round((it.AbsX + it.Width * 0.5) * scale), 12, winW - 12);
                    var sy = snap.WindowY + Math.Clamp((int)Math.Round((it.AbsY + it.Height * 0.5) * scale), 12, winH - 12);

                    var parsed = Poe2ItemTextParser.Parse(TryCopyItemTextAt(sx, sy));
                    var entryObj = new ScannedBagEntry { Slot = it, ScreenX = sx, ScreenY = sy, Parsed = parsed };
                    if (parsed is not null)
                    {
                        parsedCount++;
                        if (parsed.IsScrollOfWisdom && wisdomScrollPt is null)
                        {
                            wisdomScrollPt = (sx, sy);
                            wisdomScrollEntry = entryObj;
                        }
                    }
                    entries.Add(entryObj);
                }
            }

            // If clipboard copy returned nothing (e.g. headless/offline mock without clipboard), let Phase C fall back cleanly
            if (parsedCount == 0)
            {
                _ctx.Log($"[MISSION][SELL] {(allowEquipAndCraft ? "PhaseB" : "PhaseC")} Ctrl+C 扫描 0/{inv.Items.Count} 件成功");
                return;
            }

            if (usedHoodedOne)
                identifiedCount += entries.Count(e => e.Parsed is { Category: Poe2ItemCategory.Equipment, IsUnidentified: false });

            if (allowConsumeRewards)
            {
                foreach (var entry in entries)
                {
                    if (entry.IsNowEmpty || entry.Parsed is not { IsPermanentStatConsumable: true } cons)
                        continue;
                    if (!_ctx.EnsureInputReady($"mission.consume_quest({cons.Name})", needsMouse: true, allowModalOverlay: true))
                        break;
                    _ctx.Log($"[MISSION][CONSUME] 自动右键使用永久属性任务物品 \"{cons.Name}\"");
                    _ctx.EffectiveInput.MouseMove(entry.ScreenX, entry.ScreenY);
                    _ctx.Sleep(35);
                    _ctx.EffectiveInput.MouseClick(entry.ScreenX, entry.ScreenY, MouseButton.Right, 45, _ctx.CancellationToken);
                    _ctx.Sleep(240);
                    var postConsSnap = _ctx.Snap();
                    ParsedPoe2Item? afterCons;
                    if (postConsSnap.PersistentInventory is { HasData: true } postPinv)
                    {
                        var remainingMem = postPinv.FindBackpackItemAt(entry.Slot.Col, entry.Slot.Row);
                        afterCons = remainingMem is null ? null : BuildParsedFromMemory(remainingMem);
                    }
                    else
                    {
                        afterCons = Poe2ItemTextParser.Parse(TryCopyItemTextAt(entry.ScreenX, entry.ScreenY));
                    }
                    if (afterCons is null || !string.Equals(afterCons.Name, cons.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        consumedCount++;
                        entry.Parsed = afterCons;
                        entry.IsNowEmpty = afterCons is null;
                        _ctx.Log($"[MISSION][CONSUME] 已成功使用 \"{cons.Name}\"，永久属性已生效！");
                    }
                }
            }

            // 3) Scroll of Wisdom identification: always identify gear BEFORE equip-evaluation & selling
            //    (higher vendor gold value + discovers hidden build upgrades!).
            var unidEntries = entries
                .Where(e => e.Parsed is { IsUnidentified: true, Category: Poe2ItemCategory.Equipment or Poe2ItemCategory.Flask })
                .ToList();
            if (unidEntries.Count > 0 && wisdomScrollPt is null)
            {
                if (!allowVendorScrollBuy && !usedHoodedOne && inv.Gold >= 25)
                {
                    // Defer identification/equip/sale to Phase C once Vendor opens so we can buy Scrolls of Wisdom (25g each) first!
                    _ctx.Log($"[MISSION][IDENTIFY] 发现 {unidEntries.Count} 件未鉴定装备但背包无知识卷轴 (金币={inv.Gold})，先前往商人补买卷轴再鉴定与评估换装");
                    needsScrollBuyInPhaseC = true;
                    return;
                }
                if (allowVendorScrollBuy && inv.IsVendorWindowOpen && inv.Gold >= 25)
                {
                    wisdomScrollPt = TryBuyWisdomScrollsInVendor(unidEntries.Count, snap, inv, scale, winW, winH);
                }
            }
            if (unidEntries.Count > 0 && wisdomScrollPt is { } scrollPt)
            {
                _ctx.Log($"[MISSION][IDENTIFY] 使用背包内知识卷轴鉴定 {unidEntries.Count} 件未鉴定装备");
                if (_ctx.EnsureInputReady("mission.sellInTown.scroll_id", needsMouse: true, allowModalOverlay: true))
                {
                    // Identify one-by-one (RMB Scroll -> LMB Item) and verify the scroll cell is still occupied before each
                    // item so running out of scrolls mid-batch NEVER LMB-lifts the next item onto the mouse cursor.
                    var scrollsExhaustedMidBatch = false;
                    foreach (var ue in unidEntries)
                    {
                        _ctx.CancellationToken.ThrowIfCancellationRequested();
                        var preSnap = _ctx.Snap();
                        var preInv = preSnap.InventoryUi;
                        var outOfScrolls = preSnap.PersistentInventory is { HasData: true } prePinv
                            ? prePinv.CountScrollsOfWisdom() <= 0
                            : (wisdomScrollEntry is not null
                                && preInv is { IsInventoryOpen: true }
                                && !preInv.IsCellOccupied(wisdomScrollEntry.Slot.Col, wisdomScrollEntry.Slot.Row));
                        if (outOfScrolls)
                        {
                            scrollsExhaustedMidBatch = true;
                            _ctx.Log("[MISSION][IDENTIFY] 知识卷轴已用尽，停止继续鉴定以防误拾装备");
                            break;
                        }
                        var beforeItems = preInv?.Items.Count ?? 0;

                        _ctx.EffectiveInput.MouseMove(scrollPt.Sx, scrollPt.Sy);
                        _ctx.Sleep(35);
                        _ctx.EffectiveInput.MouseClick(scrollPt.Sx, scrollPt.Sy, MouseButton.Right, 45, _ctx.CancellationToken);
                        _ctx.Sleep(70);

                        _ctx.EffectiveInput.MouseMove(ue.ScreenX, ue.ScreenY);
                        _ctx.Sleep(30);
                        _ctx.EffectiveInput.MouseClick(ue.ScreenX, ue.ScreenY, MouseButton.Left, 40, _ctx.CancellationToken);
                        _ctx.Sleep(_ctx.IsLiveNativeInput ? 220 : 110);

                        var postSnap = _ctx.Snap();
                        var postInv = postSnap.InventoryUi;
                        var hasCursorNow = (postSnap.PersistentInventory is { HasData: true, HasCursorItem: true })
                            || postInv?.HasCursorItem == true;
                        if (hasCursorNow
                            || (beforeItems > 0 && postInv is { IsInventoryOpen: true } && postInv.Items.Count < beforeItems - 1))
                        {
                            if (hasCursorNow)
                            {
                                _ctx.EffectiveInput.MouseMove(ue.ScreenX, ue.ScreenY);
                                _ctx.Sleep(35);
                                _ctx.EffectiveInput.MouseClick(ue.ScreenX, ue.ScreenY, MouseButton.Left, 40, _ctx.CancellationToken);
                                _ctx.Sleep(220);
                            }
                            if ((_ctx.Snap().PersistentInventory is { HasData: true, HasCursorItem: true })
                                || _ctx.Snap().InventoryUi?.HasCursorItem == true)
                                _ctx.TryParkStuckCursorItemInBag("mission.identify.guard", keepInventoryOpen: true, allowSwapPark: true);
                            break;
                        }
                    }

                    // Cancel Scroll-of-Wisdom cursor mode safely by right-clicking the panel header area (never closes Inventory)
                    var cancelX = snap.WindowX + Math.Clamp((int)Math.Round((inv.GridAbsX + inv.GridWidth * 0.5) * scale), 12, winW - 12);
                    var cancelY = snap.WindowY + Math.Clamp((int)Math.Round(Math.Max(40.0, inv.GridAbsY - 30.0) * scale), 12, winH - 12);
                    _ctx.EffectiveInput.MouseClick(cancelX, cancelY, MouseButton.Right, 35, _ctx.CancellationToken);
                    _ctx.Sleep(60);

                    var remainingUnid = 0;
                    foreach (var ue in unidEntries)
                    {
                        var reRaw = TryCopyItemTextAt(ue.ScreenX, ue.ScreenY);
                        var reParsed = Poe2ItemTextParser.Parse(reRaw);
                        if (reParsed is not null)
                        {
                            ue.Parsed = reParsed;
                            if (!reParsed.IsUnidentified)
                                identifiedCount++;
                            else
                                remainingUnid++;
                        }
                    }

                    // If scrolls ran out mid-batch leaving unidentified Sceptres/Wands/gear behind, defer to Phase C
                    // so the bot buys the remaining Wisdom Scrolls from the vendor and evaluates every item!
                    if ((scrollsExhaustedMidBatch || remainingUnid > 0) && !allowVendorScrollBuy && !usedHoodedOne && inv.Gold >= 25)
                    {
                        _ctx.Log($"[MISSION][IDENTIFY] 中途卷轴用尽仍有 {Math.Max(1, remainingUnid)} 件未鉴定装备 (金币={inv.Gold})，前往商人补买卷轴后继续鉴定与换装");
                        needsScrollBuyInPhaseC = true;
                        return;
                    }
                }
            }

            // 4) Build-aware upgrade evaluation & safe closed-loop 3-click equip (only when full Inventory, not Vendor panel)
            var (profile, baseChar) = _build.GetActiveBuildContext();
            if (allowEquipAndCraft && profile is not null && baseChar is not null && inv.EquipmentSlots is { Count: > 0 } equipSlots)
            {
                var equippedCache = new Dictionary<EquipmentSlot, ParsedPoe2Item?>();

                (int Sx, int Sy)? GetEquipSlotScreenCenter(EquipmentSlot slot)
                {
                    if (!TryResolveEquipmentSlotRect(equipSlots, slot, out var r))
                        return null;
                    var ex = snap.WindowX + Math.Clamp((int)Math.Round((r.AbsX + r.Width * 0.5) * scale), 12, winW - 12);
                    var ey = snap.WindowY + Math.Clamp((int)Math.Round((r.AbsY + r.Height * 0.5) * scale), 12, winH - 12);
                    return (ex, ey);
                }

                ParsedPoe2Item? GetEquippedSlot(EquipmentSlot slot)
                {
                    if (equippedCache.TryGetValue(slot, out var cached))
                        return cached;
                    if (hasMemInv
                        && slot is not (EquipmentSlot.LifeFlask or EquipmentSlot.ManaFlask or EquipmentSlot.Charm1)
                        && !pinv!.EquippedItems.ContainsKey(slot.ToString()))
                    {
                        equippedCache[slot] = null;
                        return null;
                    }
                    var pt = GetEquipSlotScreenCenter(slot);
                    if (pt is null)
                    {
                        equippedCache[slot] = null;
                        return null;
                    }
                    var raw = TryCopyItemTextAt(pt.Value.Sx, pt.Value.Sy);
                    var parsed = Poe2ItemTextParser.Parse(raw);
                    if (parsed is null && slot is EquipmentSlot.MainHand or EquipmentSlot.OffHand)
                    {
                        // Jitter cursor off-pixel and sweep upper/center points to force PoE2 WM_MOUSEMOVE tooltip refresh
                        _ctx.EffectiveInput.MouseMove(Math.Max(12, pt.Value.Sx - 10), Math.Max(12, pt.Value.Sy - 10));
                        _ctx.Sleep(45);
                        raw = TryCopyItemTextAt(pt.Value.Sx, pt.Value.Sy);
                        parsed = Poe2ItemTextParser.Parse(raw);
                        if (parsed is null && equipSlots.TryGetValue(slot.ToString(), out var eqRect) && eqRect.IsOccupied)
                        {
                            raw = TryCopyItemTextAt(pt.Value.Sx, Math.Max(12, pt.Value.Sy - 28));
                            parsed = Poe2ItemTextParser.Parse(raw);
                        }
                    }
                    equippedCache[slot] = parsed;
                    return parsed;
                }

                // Never treat a memory-confirmed occupied MainHand/OffHand slot as empty if Ctrl+C failed to read it!
                bool IsSlotOccupiedButUnreadable(EquipmentSlot slot) =>
                    equipSlots.TryGetValue(slot.ToString(), out var r) && r.IsOccupied && GetEquippedSlot(slot) is null;

                // For Wand/Spear + Sceptre profiles: if a Sceptre is sitting in MainHand while OffHand is empty,
                // relocate it to OffHand first so MainHand is open to equip a Wand/Spear (preserving +100 Spirit!).
                TryRelocateMainHandSceptreToEmptyOffHand(profile, equippedCache, GetEquipSlotScreenCenter, GetEquippedSlot, snap.WindowX + 40, snap.WindowY + 40);

                // Rank all identified candidates first and equip ONLY the single highest-scoring upgrade per slot
                // (prevents equipping junk 2x4 Tower Shields before a Sceptre, avoiding redundant size-mismatch swaps).
                var bestBySlot = new Dictionary<EquipmentSlot, (ScannedBagEntry Entry, TownGearUpgradeDecision Decision)>();
                foreach (var entry in entries)
                {
                    _ctx.CancellationToken.ThrowIfCancellationRequested();
                    var cand = entry.Parsed;
                    if (cand is not { Category: Poe2ItemCategory.Equipment or Poe2ItemCategory.Flask or Poe2ItemCategory.Charm, IsUnidentified: false, Slot: not null })
                        continue;

                    var slot = cand.Slot.Value;
                    ParsedPoe2Item? eqPrimary;
                    ParsedPoe2Item? eqSecondary = null;
                    ParsedPoe2Item? mhCtx = null;
                    ParsedPoe2Item? ohCtx = null;

                    if (slot is EquipmentSlot.Ring1 or EquipmentSlot.Ring2)
                    {
                        eqPrimary = GetEquippedSlot(EquipmentSlot.Ring1);
                        eqSecondary = GetEquippedSlot(EquipmentSlot.Ring2);
                    }
                    else
                    {
                        eqPrimary = GetEquippedSlot(slot);
                    }

                    if (slot is EquipmentSlot.MainHand or EquipmentSlot.OffHand)
                    {
                        mhCtx = GetEquippedSlot(EquipmentSlot.MainHand);
                        ohCtx = GetEquippedSlot(EquipmentSlot.OffHand);
                    }

                    var decision = Poe2ItemTextParser.DecideUpgrade(profile, baseChar, cand, eqPrimary, eqSecondary, mhCtx, ohCtx);
                    if (!decision.ShouldEquip)
                        continue;
                    if (IsSlotOccupiedButUnreadable(decision.TargetSlot))
                    {
                        _ctx.Log($"[MISSION][EQUIP] 槽位 [{decision.TargetSlot}] 内存已占用但 Ctrl+C 未读出原装，跳过盲目覆盖以保护现有装备");
                        continue;
                    }

                    if (!bestBySlot.TryGetValue(decision.TargetSlot, out var curBest)
                        || decision.ScoreDelta > curBest.Decision.ScoreDelta)
                    {
                        bestBySlot[decision.TargetSlot] = (entry, decision);
                    }
                }

                // Equip MainHand FIRST, then OffHand, then remaining slots so a 1H Wand always seats in MainHand
                // before a Sceptre seats in OffHand (PoE2 snaps a lone Sceptre into MainHand if MainHand is empty).
                var orderedUpgrades = bestBySlot
                    .OrderBy(kv => kv.Key == EquipmentSlot.MainHand ? 0 : kv.Key == EquipmentSlot.OffHand ? 1 : 2)
                    .ToList();

                foreach (var (_, (entry, decision)) in orderedUpgrades)
                {
                    _ctx.CancellationToken.ThrowIfCancellationRequested();
                    if (_ctx.Snap().InventoryUi?.HasCursorItem == true)
                    {
                        _ctx.TryParkStuckCursorItemInBag("mission.equip.pre_loop_cursor", keepInventoryOpen: true, allowSwapPark: true);
                        if (_ctx.Snap().InventoryUi?.HasCursorItem == true)
                        {
                            _ctx.Log("[MISSION][EQUIP] 背包空间不足导致鼠标仍有待放置装备，停止后续换装以避免覆盖刚装备的武器");
                            break;
                        }
                    }
                    var cand = entry.Parsed!;
                    var targetPt = GetEquipSlotScreenCenter(decision.TargetSlot);
                    if (targetPt is null)
                        continue;

                    if (!_ctx.EnsureInputReady($"mission.equip({cand.Name}->{decision.TargetSlot})", needsMouse: true, allowModalOverlay: true))
                        break;

                    var oldEquipped = GetEquippedSlot(decision.TargetSlot);
                    var oldName = oldEquipped?.Name ?? "空";
                    var slideSceptreToEmptyOffHand = decision.TargetSlot == EquipmentSlot.MainHand
                        && cand.Equipment?.IsTwoHanded != true
                        && !string.Equals(cand.Equipment?.ItemType, "Sceptre", StringComparison.OrdinalIgnoreCase)
                        && string.Equals(oldEquipped?.Equipment?.ItemType, "Sceptre", StringComparison.OrdinalIgnoreCase)
                        && GetEquippedSlot(EquipmentSlot.OffHand) is null
                        && !IsSlotOccupiedButUnreadable(EquipmentSlot.OffHand);
                    var slideOffHandPt = slideSceptreToEmptyOffHand ? GetEquipSlotScreenCenter(EquipmentSlot.OffHand) : null;
                    var preInvSnap = _ctx.Snap().InventoryUi;
                    var preEquipItems = preInvSnap?.Items.Count ?? 0;
                    var preEquipOcc = preInvSnap?.OccupiedCells ?? 0;

                    if (hasMemInv && _ctx.Snap().PersistentInventory?.FindBackpackItemAt(entry.Slot.Col, entry.Slot.Row) is { } memBagEquip)
                    {
                        var uiOps = _ctx.CreateUiOps();
                        var opRes = uiOps.EquipItemFromBag(
                            memBagEquip.Col,
                            memBagEquip.Row,
                            decision.TargetSlot.ToString(),
                            allowOffHandSlide: slideSceptreToEmptyOffHand,
                            keepInventoryOpen: true);
                        if (opRes.Ok)
                        {
                            equippedCount++;
                            equippedCache[decision.TargetSlot] = cand;
                            var afterBagMem = _ctx.Snap().PersistentInventory?.FindBackpackItemAt(memBagEquip.Col, memBagEquip.Row);
                            entry.Parsed = afterBagMem is not null ? BuildParsedFromMemory(afterBagMem) : null;
                            entry.IsNowEmpty = afterBagMem is null;
                            _ctx.Log($"[MISSION][EQUIP] 升级换装 [{decision.TargetSlot}]: 换上 \"{cand.Name}\" (原 \"{oldName}\", 内存闭环 {opRes.ElapsedMs}ms) | {decision.ReasonZh}");
                        }
                        else
                        {
                            entry.KeepForStash = true;
                            _ctx.Log($"[MISSION][EQUIP] 暂不满足穿戴条件 ({opRes.Code})，保留提升装 \"{cand.Name}\" [{decision.TargetSlot}] 存入仓库（绝不出售）");
                        }
                        if (_ctx.Snap().PersistentInventory?.HasCursorItem == true)
                            break;
                        continue;
                    }

                    // 3-click atomic safe swap: pick up bag item -> verify cursor lifted item -> click equip slot ->
                    // slide displaced MainHand Sceptre into empty OffHand (if applicable) OR drop old item into original bag cell.
                    _ctx.EffectiveInput.MouseMove(entry.ScreenX, entry.ScreenY);
                    _ctx.Sleep(30);
                    _ctx.EffectiveInput.MouseClick(entry.ScreenX, entry.ScreenY, MouseButton.Left, 40, _ctx.CancellationToken);
                    _ctx.Sleep(95);

                    _ctx.EffectiveInput.MouseMove(targetPt.Value.Sx, targetPt.Value.Sy);
                    if (_ctx.IsLiveNativeInput && preEquipItems > 0)
                    {
                        var lifted = false;
                        var waitLiftUntil = _ctx.Clock.UtcNow.AddMilliseconds(360);
                        Poe2Live.InventoryUiInfo? afterPickInv = null;
                        while (_ctx.Clock.UtcNow < waitLiftUntil)
                        {
                            _ctx.Sleep(40);
                            afterPickInv = _ctx.Snap().InventoryUi;
                            if (afterPickInv is not { IsInventoryOpen: true }
                                || afterPickInv.HasCursorItem
                                || afterPickInv.Items.Count < preEquipItems
                                || afterPickInv.OccupiedCells < preEquipOcc)
                            {
                                lifted = true;
                                break;
                            }
                        }
                        if (!lifted && afterPickInv is { IsInventoryOpen: true })
                        {
                            _ctx.Log($"[MISSION][EQUIP] 点击背包未拾起 \"{cand.Name}\" (items={afterPickInv.Items.Count}/{preEquipItems})，中止本次换装以保护 [{decision.TargetSlot}] 原装备");
                            continue;
                        }
                    }
                    else
                    {
                        _ctx.Sleep(30);
                    }

                    _ctx.EffectiveInput.MouseClick(targetPt.Value.Sx, targetPt.Value.Sy, MouseButton.Left, 40, _ctx.CancellationToken);
                    _ctx.Sleep(140);

                    if (slideOffHandPt is { } ohSlidePt)
                    {
                        _ctx.EffectiveInput.MouseMove(ohSlidePt.Sx, ohSlidePt.Sy);
                        _ctx.Sleep(35);
                        _ctx.EffectiveInput.MouseClick(ohSlidePt.Sx, ohSlidePt.Sy, MouseButton.Left, 40, _ctx.CancellationToken);
                        _ctx.Sleep(140);
                        var slidOh = Poe2ItemTextParser.Parse(TryCopyItemTextAt(ohSlidePt.Sx, ohSlidePt.Sy));
                        if (slidOh is not null)
                        {
                            equippedCache[EquipmentSlot.OffHand] = slidOh;
                            _ctx.Log($"[MISSION][EQUIP] 主手换上 \"{cand.Name}\" 时，原主手权杖 \"{oldName}\" 已同步滑入空副手 [OffHand]（保留 +100 精魂）");
                        }
                    }
                    else
                    {
                        _ctx.EffectiveInput.MouseMove(entry.ScreenX, entry.ScreenY);
                        _ctx.Sleep(30);
                        _ctx.EffectiveInput.MouseClick(entry.ScreenX, entry.ScreenY, MouseButton.Left, 40, _ctx.CancellationToken);
                        _ctx.Sleep(115);
                    }

                    // Closed-loop verification: confirm the target equipment slot now holds the new item.
                    // In PoE2, dropping a Sceptre onto OffHand while MainHand is empty auto-snaps it into MainHand;
                    // verify MainHand too so the bot recognizes the successful equip instead of misclassifying it as rejected!
                    var actualSlot = decision.TargetSlot;
                    var afterEquip = Poe2ItemTextParser.Parse(TryCopyItemTextAt(targetPt.Value.Sx, targetPt.Value.Sy));
                    var swapConfirmed = afterEquip is not null
                        && (string.Equals(afterEquip.Name, cand.Name, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(afterEquip.BaseType, cand.BaseType, StringComparison.OrdinalIgnoreCase));
                    if (!swapConfirmed && decision.TargetSlot == EquipmentSlot.OffHand
                        && string.Equals(cand.Equipment?.ItemType, "Sceptre", StringComparison.OrdinalIgnoreCase)
                        && GetEquipSlotScreenCenter(EquipmentSlot.MainHand) is { } mhVerifyPt)
                    {
                        var mhAfter = Poe2ItemTextParser.Parse(TryCopyItemTextAt(mhVerifyPt.Sx, mhVerifyPt.Sy));
                        if (mhAfter is not null
                            && (string.Equals(mhAfter.Name, cand.Name, StringComparison.OrdinalIgnoreCase)
                                || string.Equals(mhAfter.BaseType, cand.BaseType, StringComparison.OrdinalIgnoreCase)))
                        {
                            afterEquip = mhAfter;
                            actualSlot = EquipmentSlot.MainHand;
                            swapConfirmed = true;
                        }
                    }

                    // Move off the bag grid before checking postSwapInv (eliminates PoE2 hover-preview ghost cells!)
                    // and ALWAYS run TryParkStuckCursorItemInBag when bag item count dropped (clicking an empty cell
                    // with an empty cursor is a 100% no-op, while a secretly swapped 2x4 old item gets parked instantly!).
                    _ctx.EffectiveInput.MouseMove(snap.WindowX + 40, snap.WindowY + 40);
                    _ctx.Sleep(160);
                    var postSwapInv = _ctx.Snap().InventoryUi;
                    if ((postSwapInv?.HasCursorItem == true)
                        || (preEquipItems > 0 && postSwapInv is { IsInventoryOpen: true } && postSwapInv.Items.Count < preEquipItems))
                    {
                        var confirmedCursorItem = (postSwapInv?.HasCursorItem == true) || oldName != "空" || !swapConfirmed;
                        _ctx.TryParkStuckCursorItemInBag($"mission.equip.park({oldName})", keepInventoryOpen: true, allowSwapPark: confirmedCursorItem);
                    }

                    if (swapConfirmed)
                    {
                        equippedCount++;
                        equippedCache[actualSlot] = afterEquip;
                        _ctx.Log($"[MISSION][EQUIP] 升级换装 [{actualSlot}]: 换上 \"{cand.Name}\" (原 \"{oldName}\") | {decision.ReasonZh}");

                        // Inspect what now sits in the original bag slot (replaced old gear -> sellable; empty -> skip)
                        var bagAfter = Poe2ItemTextParser.Parse(TryCopyItemTextAt(entry.ScreenX, entry.ScreenY));
                        if (bagAfter is not null)
                        {
                            entry.Parsed = bagAfter;
                            entry.IsNowEmpty = false;
                        }
                        else
                        {
                            entry.Parsed = null;
                            entry.IsNowEmpty = true;
                        }
                    }
                    else
                    {
                        entry.KeepForStash = true;
                        _ctx.Log($"[MISSION][EQUIP] 暂不满足穿戴条件，保留提升装 \"{cand.Name}\" [{decision.TargetSlot}] 存入仓库（绝不出售）");
                    }

                    if (_ctx.Snap().InventoryUi?.HasCursorItem == true)
                    {
                        _ctx.Log("[MISSION][EQUIP] 换装后旧装备暂无法放回满包，保留当前新装并转交商人阶段先清包");
                        break;
                    }
                }

                // 4.5) Low-tier safe crafting on equipped gear (Transmutation / Augmentation / Alchemy / Regal / Quality orbs ONLY;
                //      strictly protects Mirror, Divine, Chaos, Exalted, Annul, Vaal, Chance!).
                //      NEVER run currency crafting while a Vendor shop window is open (PoE2 disables right-click currency
                //      use while Vendor is open, so LMB would unequip the weapon!) or while an item is stuck on the cursor!
                var preCraftInv = _ctx.Snap().InventoryUi;
                if (preCraftInv?.IsVendorWindowOpen != true && preCraftInv?.HasCursorItem != true)
                    craftedCount = TryCraftEquippedWithLowTierOrbs(snap, inv, entries, equippedCache, GetEquipSlotScreenCenter, GetEquippedSlot, scale, winW, winH, ref lastTouchedEquipPt, ref lastTouchedEquipLabel);
            }

            // 5) Partition remaining backpack items into:
            //    - scannedStashTargets: Uniques, high-value/non-scroll Currency, Gems, Waystones, Charms, and un-equippable upgrade gear (NEVER sold!)
            //    - scannedSellTargets: ONLY unwanted Normal/Magic/Rare equipment & flasks (strictly protects all valuables/Uniques/QuestItems)
            scannedSellTargets = new List<(int ScreenX, int ScreenY)>();
            scannedStashTargets = new List<(int ScreenX, int ScreenY)>();
            int unkCount = 0, keepCount = 0;
            var unkSamples = new List<string>();
            foreach (var entry in entries)
            {
                if (entry.IsNowEmpty || entry.Parsed is null) continue;
                if (entry.Parsed.Category == Poe2ItemCategory.Gem)
                {
                    hasBagGems = true;
                    // Never auto-stash Uncut or Cut Gems during town trips before PrepareCombat has a chance to
                    // engrave, upgrade, equip, or socket them!
                    if (entry.Parsed.IsUncutGem || entry.Parsed.IsCutGem)
                    {
                        keepCount++;
                        continue;
                    }
                }
                if (entry.KeepForStash || entry.Parsed.IsStashCandidate)
                    scannedStashTargets.Add((entry.ScreenX, entry.ScreenY));
                else if (entry.Parsed.IsSellableGear)
                    scannedSellTargets.Add((entry.ScreenX, entry.ScreenY));
                else if (entry.Parsed.Category == Poe2ItemCategory.Unknown)
                {
                    unkCount++;
                    if (unkSamples.Count < 4) unkSamples.Add($"{entry.Parsed.ItemClass}:{entry.Parsed.Name}");
                }
                else
                {
                    keepCount++;
                }
            }
            var unkNote = unkSamples.Count > 0 ? $" unk=[{string.Join(", ", unkSamples)}]" : "";
            _ctx.Log($"[MISSION][BAG-SCAN] 扫描 {parsedCount}/{entries.Count} 件 ({inv.OccupiedCells}/{inv.TotalCells}格): sell={scannedSellTargets.Count}, stash={scannedStashTargets.Count}, keep={keepCount}, unk={unkCount}{unkNote}");
        }
        finally
        {
            // Hard cursor-safety invariant BEFORE closing Inventory: NEVER walk away holding an equipped weapon/item!
            if (_ctx.IsLiveNativeInput && (_ctx.Snap().InventoryUi?.IsInventoryOpen ?? false))
            {
                _ctx.Sleep(180);
                if (_ctx.Snap().InventoryUi?.HasCursorItem == true)
                {
                    if (lastTouchedEquipPt is { } eqRestorePt)
                    {
                        for (int rTry = 0; rTry < 3 && _ctx.Snap().InventoryUi?.HasCursorItem == true; rTry++)
                        {
                            _ctx.EffectiveInput.MouseMove(eqRestorePt.Sx, eqRestorePt.Sy);
                            _ctx.Sleep(40);
                            _ctx.EffectiveInput.MouseClick(eqRestorePt.Sx, eqRestorePt.Sy, MouseButton.Left, 45, _ctx.CancellationToken);
                            _ctx.Sleep(240);
                        }
                        if (_ctx.Snap().InventoryUi?.HasCursorItem == false)
                            _ctx.Log($"[MISSION][EQUIP-GUARD] 关闭背包前已将鼠标滞留装备安全放回原槽位 [{lastTouchedEquipLabel}]");
                    }
                    if (_ctx.Snap().InventoryUi?.HasCursorItem == true)
                        _ctx.TryParkStuckCursorItemInBag("mission.town_inv.finally_guard", keepInventoryOpen: true, allowSwapPark: true);
                }
            }
            if (openedByUs && (_ctx.Snap().InventoryUi?.IsInventoryOpen ?? false))
            {
                if (TapUiKey(EscapeVk, 35, "mission.sellInTown.close_inventory"))
                    _ctx.Sleep(180);
            }
        }
    }

    private int TryStashValuableItemsInTown(
        List<(int ScreenX, int ScreenY)> stashTargets,
        ref int? occupiedCellsWhileOpen)
    {
        if (stashTargets.Count == 0 || _ctx.DryRun)
            return 0;

        var stashEnt = _world.entities(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["pattern"] = DefaultStashPattern,
            ["targetable"] = true,
        }).FirstOrDefault(e =>
            !e.metadata.Contains("Guild", StringComparison.OrdinalIgnoreCase)
            && !e.shortName.Contains("Guild", StringComparison.OrdinalIgnoreCase));

        if (stashEnt is null)
            return 0;

        _ctx.Log($"[MISSION][STASH] 前往城镇仓库 {stashEnt.shortName} (#{stashEnt.id}, d={stashEnt.dist:F1}) 存入 {stashTargets.Count} 件贵重/传奇/保留物品");
        var ir = _nav.interact(
            new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["id"] = (int)stashEnt.id },
            new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["arriveDist"] = 18.0,
                ["expectZoneChange"] = false,
                ["timeoutMs"] = 16_000,
            });
        if (!ReadBoolProp(ir, "ok"))
            return 0;

        var waitOpen = _ctx.Clock.UtcNow.AddMilliseconds(1800);
        while (_ctx.Clock.UtcNow < waitOpen && !(_ctx.Snap().InventoryUi?.IsInventoryOpen ?? false))
            _ctx.Sleep(100);

        if (!(_ctx.Snap().InventoryUi?.IsInventoryOpen ?? false))
        {
            _ctx.Log("[MISSION][STASH] 仓库界面未打开，跳过存仓（受保护物品仍保留在背包，绝不出售）");
            return 0;
        }

        var stashed = 0;
        if (_ctx.EnsureInputReady("mission.stash.ctrl_click", needsMouse: true, allowModalOverlay: true))
        {
            if (_ctx.Snap().InventoryUi?.HasCursorItem == true
                || _ctx.Snap().PersistentInventory?.HasCursorItem == true)
            {
                _ctx.TryParkStuckCursorItemInBag("mission.stash.pre_cursor", keepInventoryOpen: true, allowSwapPark: true);
            }
            var useNativeCtrl = UseNativeModifierKeys();
            if (useNativeCtrl) SendInputNative.KeyDown(LeftControlVk);
            else _ctx.EffectiveInput.KeyDown(LeftControlVk);
            try
            {
                _ctx.Sleep(45);
                for (int i = 0; i < stashTargets.Count; i++)
                {
                    _ctx.CancellationToken.ThrowIfCancellationRequested();
                    var beforeInv = _ctx.Snap().InventoryUi;
                    if (beforeInv is not { IsInventoryOpen: true })
                        break;
                    var countBefore = beforeInv.Items.Count;
                    var (sx, sy) = stashTargets[i];
                    _ctx.EffectiveInput.MouseMove(sx, sy);
                    _ctx.Sleep(25);
                    _ctx.EffectiveInput.MouseClick(sx, sy, MouseButton.Left, 35, _ctx.CancellationToken);
                    _ctx.Sleep(110);
                    var afterInv = _ctx.Snap().InventoryUi;
                    if (afterInv is not null && afterInv.Items.Count < countBefore)
                        stashed++;
                }
            }
            finally
            {
                if (useNativeCtrl) SendInputNative.KeyUp(LeftControlVk);
                else _ctx.EffectiveInput.KeyUp(LeftControlVk);
            }
            _ctx.Sleep(150);
        }

        var postStashInv = _ctx.Snap().InventoryUi;
        if (postStashInv is { IsInventoryOpen: true })
            occupiedCellsWhileOpen = postStashInv.OccupiedCells;

        for (int c = 0; c < 2 && (_ctx.Snap().InventoryUi?.IsInventoryOpen ?? false); c++)
        {
            if (TapUiKey(EscapeVk, 35, "mission.stash.close"))
                _ctx.Sleep(180);
        }

        if (stashed == 0 && stashTargets.Count > 0)
            _ctx.Log($"[MISSION][STASH] 自动存仓完成: 已存入 0/{stashTargets.Count} 件物品（当前仓库页可能为专用页或只读/已满）");
        else
            _ctx.Log($"[MISSION][STASH] 自动存仓完成: 已存入 {stashed}/{stashTargets.Count} 件物品");
        return stashed;
    }

    /// <summary>
    /// Scans the open Vendor shop (<c>UiRoot[86]</c>) for <c>Scroll of Wisdom</c> / <c>知識卷軸</c>,
    /// purchases enough scrolls to identify the player's unidentified gear (25g each in PoE2),
    /// and returns the screen coordinates of the newly acquired scroll stack in the backpack.
    /// </summary>
    private (int Sx, int Sy)? TryBuyWisdomScrollsInVendor(
        int neededCount,
        ScriptGameSnapshot snap,
        Poe2Live.InventoryUiInfo inv,
        double scale,
        int winW,
        int winH)
    {
        if (inv.VendorShopItems is not { Count: > 0 } shopSlots || inv.FreeCells < 1 || inv.Gold < 25)
            return null;

        (int Sx, int Sy)? shopScrollPt = null;
        var maxScan = Math.Min(shopSlots.Count, 24);
        for (int i = 0; i < maxScan; i++)
        {
            var sSlot = shopSlots[i];
            if (sSlot.MemoryItem is { IsScrollOfWisdom: true })
            {
                var sx = snap.WindowX + Math.Clamp((int)Math.Round((sSlot.AbsX + sSlot.Width * 0.5) * scale), 12, winW - 12);
                var sy = snap.WindowY + Math.Clamp((int)Math.Round((sSlot.AbsY + sSlot.Height * 0.5) * scale), 12, winH - 12);
                shopScrollPt = (sx, sy);
                break;
            }
        }
        if (shopScrollPt is null)
        {
            for (int i = 0; i < maxScan; i++)
            {
                _ctx.CancellationToken.ThrowIfCancellationRequested();
                var sSlot = shopSlots[i];
                if (sSlot.MemoryItem is not null)
                    continue;
                var sx = snap.WindowX + Math.Clamp((int)Math.Round((sSlot.AbsX + sSlot.Width * 0.5) * scale), 12, winW - 12);
                var sy = snap.WindowY + Math.Clamp((int)Math.Round((sSlot.AbsY + sSlot.Height * 0.5) * scale), 12, winH - 12);
                var parsed = Poe2ItemTextParser.Parse(TryCopyItemTextAt(sx, sy));
                if (parsed is { IsScrollOfWisdom: true })
                {
                    shopScrollPt = (sx, sy);
                    break;
                }
            }
        }

        if (shopScrollPt is not { } buyPt)
            return null;

        var preInv = _ctx.Snap().InventoryUi ?? inv;
        var prevBagKeys = new HashSet<int>(preInv.Items.Select(x => x.Row * 12 + x.Col));
        var affordable = Math.Max(1, preInv.Gold / 25);
        var buyTarget = Math.Clamp(Math.Min(neededCount, affordable), 1, 8);
        var bought = 0;

        if (!_ctx.EnsureInputReady("mission.buy_wisdom_scrolls", needsMouse: true, allowModalOverlay: true))
            return null;

        var useNativeCtrl = UseNativeModifierKeys();
        if (useNativeCtrl) SendInputNative.KeyDown(LeftControlVk);
        else _ctx.EffectiveInput.KeyDown(LeftControlVk);
        try
        {
            _ctx.Sleep(35);
            for (int k = 0; k < buyTarget; k++)
            {
                _ctx.CancellationToken.ThrowIfCancellationRequested();
                var curBefore = _ctx.Snap().InventoryUi;
                if (curBefore is not { IsVendorWindowOpen: true } || curBefore.Gold < 25)
                    break;
                var goldPre = curBefore.Gold;
                var cntPre = curBefore.Items.Count;
                _ctx.EffectiveInput.MouseMove(buyPt.Sx, buyPt.Sy);
                _ctx.Sleep(25);
                _ctx.EffectiveInput.MouseClick(buyPt.Sx, buyPt.Sy, MouseButton.Left, 40, _ctx.CancellationToken);
                _ctx.Sleep(130);
                var curAfter = _ctx.Snap().InventoryUi;
                if (curAfter is not null && (curAfter.Gold < goldPre || curAfter.Items.Count > cntPre))
                    bought++;
                else
                    break;
            }
        }
        finally
        {
            if (useNativeCtrl) SendInputNative.KeyUp(LeftControlVk);
            else _ctx.EffectiveInput.KeyUp(LeftControlVk);
        }

        if (bought == 0)
            return null;

        _ctx.Log($"[MISSION][IDENTIFY] 已从商人处自动购入 {bought} 张知識卷軸用于鉴定 {neededCount} 件未鉴定装备");
        var afterSnap = _ctx.Snap();
        var afterInv = afterSnap.InventoryUi;
        if (afterInv is not { Items.Count: > 0 })
            return null;

        if (afterSnap.PersistentInventory is { HasData: true } afterPinv)
        {
            foreach (var it in afterInv.Items)
            {
                if (afterPinv.FindBackpackItemAt(it.Col, it.Row) is { IsScrollOfWisdom: true })
                {
                    var bx = snap.WindowX + Math.Clamp((int)Math.Round((it.AbsX + it.Width * 0.5) * scale), 12, winW - 12);
                    var by = snap.WindowY + Math.Clamp((int)Math.Round((it.AbsY + it.Height * 0.5) * scale), 12, winH - 12);
                    return (bx, by);
                }
            }
        }

        foreach (var it in afterInv.Items)
        {
            if (prevBagKeys.Contains(it.Row * 12 + it.Col))
                continue;
            var bx = snap.WindowX + Math.Clamp((int)Math.Round((it.AbsX + it.Width * 0.5) * scale), 12, winW - 12);
            var by = snap.WindowY + Math.Clamp((int)Math.Round((it.AbsY + it.Height * 0.5) * scale), 12, winH - 12);
            var p = Poe2ItemTextParser.Parse(TryCopyItemTextAt(bx, by));
            if (p is { IsScrollOfWisdom: true })
                return (bx, by);
        }

        foreach (var it in afterInv.Items)
        {
            if (it.CellsW != 1 || it.CellsH != 1) continue;
            var bx = snap.WindowX + Math.Clamp((int)Math.Round((it.AbsX + it.Width * 0.5) * scale), 12, winW - 12);
            var by = snap.WindowY + Math.Clamp((int)Math.Round((it.AbsY + it.Height * 0.5) * scale), 12, winH - 12);
            var p = Poe2ItemTextParser.Parse(TryCopyItemTextAt(bx, by));
            if (p is { IsScrollOfWisdom: true })
                return (bx, by);
        }

        return null;
    }

    private int TryCraftEquippedWithLowTierOrbs(
        ScriptGameSnapshot snap,
        Poe2Live.InventoryUiInfo inv,
        List<ScannedBagEntry> entries,
        Dictionary<EquipmentSlot, ParsedPoe2Item?> equippedCache,
        Func<EquipmentSlot, (int Sx, int Sy)?> getEquipCenter,
        Func<EquipmentSlot, ParsedPoe2Item?> getEquipped,
        double scale,
        int winW,
        int winH,
        ref (int Sx, int Sy)? lastTouchedEquipPt,
        ref string lastTouchedEquipLabel)
    {
        var orbEntries = entries
            .Where(e => !e.IsNowEmpty && e.Parsed is { CraftOrbKind: not SafeCraftOrbKind.None, IsHighValueProtectedCurrency: false })
            .ToList();
        if (orbEntries.Count == 0)
            return 0;

        // Strictly exclude MainHand & OffHand weapons from in-place orb crafting: in PoE2, if a right-click orb
        // misses activation, LMB lifts MainHand and PoE2 immediately auto-slides an OffHand Sceptre into MainHand,
        // causing rollback clicks to ping-pong Wand/Sceptre onto the cursor and park one in the backpack!
        ReadOnlySpan<EquipmentSlot> craftPriority =
        [
            EquipmentSlot.Boots, EquipmentSlot.BodyArmour, EquipmentSlot.Helm,
            EquipmentSlot.Ring1, EquipmentSlot.Ring2, EquipmentSlot.Amulet,
            EquipmentSlot.Gloves, EquipmentSlot.Belt
        ];

        int applied = 0;
        var orbActivationFailed = false;
        var cancelX = snap.WindowX + Math.Clamp((int)Math.Round((inv.GridAbsX + inv.GridWidth * 0.5) * scale), 12, winW - 12);
        var cancelY = snap.WindowY + Math.Clamp((int)Math.Round(Math.Max(40.0, inv.GridAbsY - 30.0) * scale), 12, winH - 12);
        (int Sx, int Sy)? localLastEqPt = lastTouchedEquipPt;
        string localLastEqLabel = lastTouchedEquipLabel;

        bool TryApplyOrb(ScannedBagEntry orbEntry, EquipmentSlot targetSlot, (int Sx, int Sy) eqPt, string orbLabel, out ParsedPoe2Item? updated)
        {
            updated = null;
            if (!_ctx.EnsureInputReady($"mission.craft({orbLabel}->{targetSlot})", needsMouse: true, allowModalOverlay: true))
                return false;
            var curCraftInv = _ctx.Snap().InventoryUi;
            if (curCraftInv?.HasCursorItem == true || curCraftInv?.IsVendorWindowOpen == true)
                return false;

            // Avoid clicking orbs tucked under bottom-right desktop floating widgets (e.g. ToDesk) when targeting
            // critical MainHand/OffHand weapon slots so a blocked right-click can never unequip the weapon!
            if (_ctx.IsLiveNativeInput
                && targetSlot is EquipmentSlot.MainHand or EquipmentSlot.OffHand
                && orbEntry.ScreenX >= snap.WindowX + winW - 220
                && orbEntry.ScreenY >= snap.WindowY + winH - 320)
            {
                _ctx.Log($"[MISSION][CRAFT] 通货 \"{orbLabel}\" 位于右下角遮挡风险区 ({orbEntry.ScreenX},{orbEntry.ScreenY})，跳过对 [{targetSlot}] 强化以保护武器");
                return false;
            }

            // Live guard: re-verify the orb still resides at orbEntry before right-clicking so we never
            // LMB-click an equipment slot without an active currency cursor (which would unequip the weapon!).
            if (_ctx.IsLiveNativeInput)
            {
                var verifyOrb = Poe2ItemTextParser.Parse(TryCopyItemTextAt(orbEntry.ScreenX, orbEntry.ScreenY));
                if (verifyOrb is null || verifyOrb.CraftOrbKind == SafeCraftOrbKind.None || verifyOrb.IsHighValueProtectedCurrency)
                {
                    orbEntry.Parsed = verifyOrb;
                    orbEntry.IsNowEmpty = verifyOrb is null;
                    return false;
                }
                // Ensure Ctrl from TryCopyItemTextAt is fully settled and refresh hover before Right-Click
                _ctx.Sleep(110);
                _ctx.EffectiveInput.MouseMove(Math.Max(12, orbEntry.ScreenX - 6), Math.Max(12, orbEntry.ScreenY - 6));
                _ctx.Sleep(35);
            }

            localLastEqPt = eqPt;
            localLastEqLabel = targetSlot.ToString();

            _ctx.EffectiveInput.MouseMove(orbEntry.ScreenX, orbEntry.ScreenY);
            _ctx.Sleep(45);
            _ctx.EffectiveInput.MouseClick(orbEntry.ScreenX, orbEntry.ScreenY, MouseButton.Right, 55, _ctx.CancellationToken);
            _ctx.Sleep(150);
            _ctx.EffectiveInput.MouseMove(eqPt.Sx, eqPt.Sy);
            _ctx.Sleep(45);
            _ctx.EffectiveInput.MouseClick(eqPt.Sx, eqPt.Sy, MouseButton.Left, 45, _ctx.CancellationToken);
            _ctx.Sleep(_ctx.IsLiveNativeInput ? 280 : 120);

            // Closed-loop cursor recovery: if currency mode failed to activate, LMB picked up the equipped item
            // onto the cursor instead of crafting it -> retry clicking eqPt up to 3x UNTIL HasCursorItem == false!
            if (_ctx.IsLiveNativeInput && _ctx.Snap().InventoryUi?.HasCursorItem == true)
            {
                orbActivationFailed = true;
                for (int rTry = 0; rTry < 3 && _ctx.Snap().InventoryUi?.HasCursorItem == true; rTry++)
                {
                    _ctx.EffectiveInput.MouseMove(eqPt.Sx, eqPt.Sy);
                    _ctx.Sleep(45);
                    _ctx.EffectiveInput.MouseClick(eqPt.Sx, eqPt.Sy, MouseButton.Left, 45, _ctx.CancellationToken);
                    _ctx.Sleep(260);
                }
                var restoredOk = _ctx.Snap().InventoryUi?.HasCursorItem != true;
                _ctx.Log($"[MISSION][CRAFT] 检测到通货模式未激活导致取下 [{targetSlot}]，闭环放回原装备槽 -> restored={restoredOk}");
                return false;
            }

            // Cancel orb cursor mode cleanly so no orb stays stuck on cursor
            _ctx.EffectiveInput.MouseClick(cancelX, cancelY, MouseButton.Right, 35, _ctx.CancellationToken);
            _ctx.Sleep(55);

            updated = Poe2ItemTextParser.Parse(TryCopyItemTextAt(eqPt.Sx, eqPt.Sy));
            var orbAfter = Poe2ItemTextParser.Parse(TryCopyItemTextAt(orbEntry.ScreenX, orbEntry.ScreenY));
            orbEntry.Parsed = orbAfter;
            orbEntry.IsNowEmpty = orbAfter is null;
            return updated is not null;
        }

        for (int sIdx = 0; sIdx < craftPriority.Length && applied < 4 && !orbActivationFailed; sIdx++)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            var slot = craftPriority[sIdx];
            var eqPt = getEquipCenter(slot);
            if (eqPt is null) continue;
            var cur = getEquipped(slot);
            if (cur is not { Category: Poe2ItemCategory.Equipment, IsUnidentified: false, Equipment: not null })
                continue;
            if (string.Equals(cur.Rarity, "Unique", StringComparison.OrdinalIgnoreCase))
                continue;

            // 1) Normal (white) gear -> Alchemy (on top-value slots) or Transmutation -> Magic/Rare
            if (!orbActivationFailed && string.Equals(cur.Rarity, "Normal", StringComparison.OrdinalIgnoreCase))
            {
                var isHighPrioSlot = slot is EquipmentSlot.MainHand or EquipmentSlot.Boots or EquipmentSlot.OffHand or EquipmentSlot.Amulet or EquipmentSlot.Ring1;
                var orb = (isHighPrioSlot ? orbEntries.FirstOrDefault(e => !e.IsNowEmpty && e.Parsed?.CraftOrbKind == SafeCraftOrbKind.Alchemy) : null)
                    ?? orbEntries.FirstOrDefault(e => !e.IsNowEmpty && e.Parsed?.CraftOrbKind == SafeCraftOrbKind.Transmutation);
                if (orb is not null && TryApplyOrb(orb, slot, eqPt.Value, orb.Parsed!.Name, out var after)
                    && !string.Equals(after!.Rarity, "Normal", StringComparison.OrdinalIgnoreCase))
                {
                    equippedCache[slot] = after;
                    cur = after;
                    applied++;
                    _ctx.Log($"[MISSION][CRAFT] 使用低级通货强化 [{slot}] -> {after.Rarity} \"{after.Name}\"");
                }
            }

            // 2) 1-mod Magic (blue) gear -> Augmentation -> 2-mod Magic
            if (!orbActivationFailed && string.Equals(cur.Rarity, "Magic", StringComparison.OrdinalIgnoreCase) && cur.ModLineCount <= 1)
            {
                var prevMods = cur.ModLineCount;
                var aug = orbEntries.FirstOrDefault(e => !e.IsNowEmpty && e.Parsed?.CraftOrbKind == SafeCraftOrbKind.Augmentation);
                if (aug is not null && TryApplyOrb(aug, slot, eqPt.Value, aug.Parsed!.Name, out var after)
                    && after!.ModLineCount > prevMods)
                {
                    equippedCache[slot] = after;
                    cur = after;
                    applied++;
                    _ctx.Log($"[MISSION][CRAFT] 使用增幅石强化 [{slot}] -> \"{after.Name}\" (词缀数 {prevMods}->{after.ModLineCount})");
                }
            }

            // 3) Strong Magic MainHand/Boots/OffHand -> Regal -> Rare
            if (!orbActivationFailed && string.Equals(cur.Rarity, "Magic", StringComparison.OrdinalIgnoreCase)
                && cur.Equipment is { } curEq3
                && slot is EquipmentSlot.MainHand or EquipmentSlot.Boots or EquipmentSlot.OffHand
                && (curEq3.Stats.MovementSpeedPct >= 10.0
                    || curEq3.Stats.MinionSkillLevels + curEq3.Stats.SpellSkillLevels + curEq3.Stats.ProjectileSkillLevels + curEq3.Stats.AllSkillLevels >= 1
                    || curEq3.Stats.Spirit >= 60))
            {
                var reg = orbEntries.FirstOrDefault(e => !e.IsNowEmpty && e.Parsed?.CraftOrbKind == SafeCraftOrbKind.Regal);
                if (reg is not null && TryApplyOrb(reg, slot, eqPt.Value, reg.Parsed!.Name, out var after)
                    && string.Equals(after!.Rarity, "Rare", StringComparison.OrdinalIgnoreCase))
                {
                    equippedCache[slot] = after;
                    cur = after;
                    applied++;
                    _ctx.Log($"[MISSION][CRAFT] 使用富豪石提品 [{slot}] -> Rare \"{after.Name}\"");
                }
            }

            // 4) Low-quality (< 15%) weapon / armour -> Whetstone / Armourer's Scrap / Arcanist's Etcher
            if (!orbActivationFailed && cur.QualityPct < 15 && applied < 4 && cur.Equipment is { } curEq4)
            {
                var isCasterWeapon = curEq4.ItemType is "Wand" or "Staff" or "Sceptre"
                    || cur.BaseType.Contains("Sceptre", StringComparison.OrdinalIgnoreCase)
                    || cur.BaseType.Contains("權杖", StringComparison.Ordinal)
                    || cur.BaseType.Contains("权杖", StringComparison.Ordinal);
                SafeCraftOrbKind neededQual = slot == EquipmentSlot.MainHand
                    ? (isCasterWeapon ? SafeCraftOrbKind.ArcanistEtcher : SafeCraftOrbKind.Whetstone)
                    : (slot == EquipmentSlot.OffHand && isCasterWeapon
                        ? SafeCraftOrbKind.ArcanistEtcher
                        : (slot is EquipmentSlot.Helm or EquipmentSlot.BodyArmour or EquipmentSlot.Gloves or EquipmentSlot.Boots or EquipmentSlot.OffHand
                            ? SafeCraftOrbKind.ArmourerScrap
                            : SafeCraftOrbKind.None));
                if (neededQual != SafeCraftOrbKind.None)
                {
                    var qOrb = orbEntries.FirstOrDefault(e => !e.IsNowEmpty && e.Parsed?.CraftOrbKind == neededQual);
                    if (qOrb is not null && TryApplyOrb(qOrb, slot, eqPt.Value, qOrb.Parsed!.Name, out var after)
                        && after!.QualityPct > cur.QualityPct)
                    {
                        equippedCache[slot] = after;
                        applied++;
                        _ctx.Log($"[MISSION][CRAFT] 提升装备品质 [{slot}] \"{after.Name}\" +{after.QualityPct}%");
                    }
                }
            }
        }

        lastTouchedEquipPt = localLastEqPt;
        lastTouchedEquipLabel = localLastEqLabel;
        return applied;
    }

    private int TryScanAndBuyVendorUpgrades(ref int equippedCount)
    {
        var snap = _ctx.Snap();
        var inv = snap.InventoryUi;
        if (inv is not { IsVendorWindowOpen: true, IsInventoryOpen: true }
            || inv.VendorShopItems is not { Count: > 0 } shopSlots
            || inv.Gold < 40
            || inv.FreeCells < 2
            || snap.WindowWidth <= 0
            || snap.WindowHeight <= 0)
        {
            return 0;
        }

        var (profile, baseChar) = _build.GetActiveBuildContext();
        if (profile is null || baseChar is null)
            return 0;

        var scale = snap.WindowHeight / Math.Max(1.0, inv.CanvasHeight > 100f ? inv.CanvasHeight : 1600.0);
        var winW = Math.Max(800, snap.WindowWidth);
        var winH = Math.Max(600, snap.WindowHeight);
        var equipSlots = inv.EquipmentSlots;
        var equippedCache = new Dictionary<EquipmentSlot, ParsedPoe2Item?>();

        (int Sx, int Sy)? GetEquipCenter(EquipmentSlot slot)
        {
            if (equipSlots is null || !TryResolveEquipmentSlotRect(equipSlots, slot, out var r))
                return null;
            var ex = snap.WindowX + Math.Clamp((int)Math.Round((r.AbsX + r.Width * 0.5) * scale), 12, winW - 12);
            var ey = snap.WindowY + Math.Clamp((int)Math.Round((r.AbsY + r.Height * 0.5) * scale), 12, winH - 12);
            return (ex, ey);
        }

        ParsedPoe2Item? GetEquipped(EquipmentSlot slot)
        {
            if (equippedCache.TryGetValue(slot, out var cached))
                return cached;
            var pt = GetEquipCenter(slot);
            if (pt is null) { equippedCache[slot] = null; return null; }
            var parsed = Poe2ItemTextParser.Parse(TryCopyItemTextAt(pt.Value.Sx, pt.Value.Sy));
            if (parsed is null && slot is EquipmentSlot.MainHand or EquipmentSlot.OffHand or EquipmentSlot.Ring1 or EquipmentSlot.Ring2 or EquipmentSlot.Amulet or EquipmentSlot.BodyArmour or EquipmentSlot.Helm or EquipmentSlot.Gloves or EquipmentSlot.Boots or EquipmentSlot.Belt)
            {
                _ctx.EffectiveInput.MouseMove(Math.Max(12, pt.Value.Sx - 10), Math.Max(12, pt.Value.Sy - 10));
                _ctx.Sleep(45);
                parsed = Poe2ItemTextParser.Parse(TryCopyItemTextAt(pt.Value.Sx, pt.Value.Sy));
            }
            equippedCache[slot] = parsed;
            return parsed;
        }

        // Relocate MainHand Sceptre -> empty OffHand before evaluating Vendor shop weapons so Wands aren't blocked by Spirit loss!
        TryRelocateMainHandSceptreToEmptyOffHand(profile, equippedCache, GetEquipCenter, GetEquipped, snap.WindowX + 40, snap.WindowY + 40);

        int bought = 0;
        var boughtSlots = new HashSet<EquipmentSlot>();
        var shopTabs = inv.VendorShopTabs;
        var tabCount = shopTabs is { Count: > 1 } ? Math.Min(shopTabs.Count, 4) : 1;

        for (int tabIdx = 0; tabIdx < tabCount; tabIdx++)
        {
            if (bought >= 5) break;
            if (tabIdx > 0 && shopTabs is not null && tabIdx < shopTabs.Count)
            {
                var tabNode = shopTabs[tabIdx];
                if (!string.IsNullOrWhiteSpace(tabNode.Text)
                    && (tabNode.Text.Contains("Buyback", StringComparison.OrdinalIgnoreCase)
                        || tabNode.Text.Contains("回購", StringComparison.OrdinalIgnoreCase)
                        || tabNode.Text.Contains("回购", StringComparison.OrdinalIgnoreCase)))
                {
                    _ctx.Log($"[MISSION][SHOP] 跳过回购页签 {tabIdx + 1}/{tabCount} ({tabNode.Text})");
                    continue;
                }
                if (tabCount >= 4 && tabIdx == tabCount - 1 && string.IsNullOrWhiteSpace(tabNode.Text))
                {
                    _ctx.Log($"[MISSION][SHOP] 跳过疑似回购末尾页签 {tabIdx + 1}/{tabCount}");
                    continue;
                }
                var tx = snap.WindowX + Math.Clamp((int)Math.Round((tabNode.X + tabNode.Width * 0.5) * scale), 12, winW - 12);
                var ty = snap.WindowY + Math.Clamp((int)Math.Round((tabNode.Y + tabNode.Height * 0.5) * scale), 12, winH - 12);
                if (!_ctx.EnsureInputReady($"mission.vendor_tab({tabIdx})", needsMouse: true, allowModalOverlay: true))
                    break;
                _ctx.EffectiveInput.MouseMove(tx, ty);
                _ctx.Sleep(30);
                _ctx.EffectiveInput.MouseClick(tx, ty, MouseButton.Left, 40, _ctx.CancellationToken);
                _ctx.Sleep(240);
                var tabInv = _ctx.Snap().InventoryUi;
                if (tabInv is not { IsVendorWindowOpen: true, VendorShopItems.Count: > 0 } || tabInv.Gold < 40 || tabInv.FreeCells < 2)
                    continue;
                inv = tabInv;
                shopSlots = tabInv.VendorShopItems;
            }

            var candidates = new List<(Poe2Live.InventorySlotItem Slot, int Sx, int Sy, ParsedPoe2Item Item, VendorPurchaseDecision Decision)>();
            var maxScan = Math.Min(shopSlots.Count, 42);
            var parsedShopCount = 0;
            var curPlayerLv = _player.level();
            var pinvShop = _ctx.Snap().PersistentInventory;
            for (int i = 0; i < maxScan; i++)
            {
                _ctx.CancellationToken.ThrowIfCancellationRequested();
                var sSlot = shopSlots[i];
                if (sSlot.MemoryItem is { } memShopItem
                    && !IsPromisingVendorShopItem(memShopItem, profile, pinvShop, curPlayerLv))
                    continue;
                var sx = snap.WindowX + Math.Clamp((int)Math.Round((sSlot.AbsX + sSlot.Width * 0.5) * scale), 12, winW - 12);
                var sy = snap.WindowY + Math.Clamp((int)Math.Round((sSlot.AbsY + sSlot.Height * 0.5) * scale), 12, winH - 12);
                var parsed = Poe2ItemTextParser.Parse(TryCopyItemTextAt(sx, sy));
                if (parsed is not { Category: Poe2ItemCategory.Equipment or Poe2ItemCategory.Flask or Poe2ItemCategory.Charm, IsUnidentified: false, Slot: not null })
                    continue;
                parsedShopCount++;

                var slot = parsed.Slot.Value;
                var isRing = slot is EquipmentSlot.Ring1 or EquipmentSlot.Ring2;
                ParsedPoe2Item? eqPrimary = isRing ? GetEquipped(EquipmentSlot.Ring1) : GetEquipped(slot);
                ParsedPoe2Item? eqSecondary = isRing ? GetEquipped(EquipmentSlot.Ring2) : null;
                var primaryKey = isRing ? "Ring1" : slot.ToString();
                var primaryOccupiedUnparsed = false;
                var secondaryOccupiedUnparsed = false;
                if (eqPrimary is null && pinvShop is { HasData: true }
                    && pinvShop.EquippedItems.TryGetValue(primaryKey, out var memEq1))
                {
                    eqPrimary = BuildParsedFromMemory(memEq1);
                    if (eqPrimary.Equipment is null && parsed.Category == Poe2ItemCategory.Equipment)
                        primaryOccupiedUnparsed = true;
                }
                if (isRing && eqSecondary is null && pinvShop is { HasData: true }
                    && pinvShop.EquippedItems.TryGetValue("Ring2", out var memEq2))
                {
                    eqSecondary = BuildParsedFromMemory(memEq2);
                    if (eqSecondary.Equipment is null && parsed.Category == Poe2ItemCategory.Equipment)
                        secondaryOccupiedUnparsed = true;
                }
                if (primaryOccupiedUnparsed || secondaryOccupiedUnparsed)
                {
                    // Never treat a memory-occupied slot with unparsed UI text (Equipment == null) as an empty slot!
                    continue;
                }
                ParsedPoe2Item? mhCtx = slot is EquipmentSlot.MainHand or EquipmentSlot.OffHand ? GetEquipped(EquipmentSlot.MainHand) : null;
                ParsedPoe2Item? ohCtx = slot is EquipmentSlot.MainHand or EquipmentSlot.OffHand ? GetEquipped(EquipmentSlot.OffHand) : null;

                var buyDec = Poe2ItemTextParser.DecideVendorPurchase(
                    profile, baseChar, parsed, eqPrimary, eqSecondary, mhCtx, ohCtx, playerGold: inv.Gold);
                if (buyDec.ShouldBuy)
                    candidates.Add((sSlot, sx, sy, parsed, buyDec));
            }

            _ctx.Log($"[MISSION][SHOP] 扫描商店页 {tabIdx + 1}/{tabCount} ({maxScan}/{shopSlots.Count} 格，解析装备/药剂/护符 {parsedShopCount} 件)，候选升级 {candidates.Count} 件 (金币={inv.Gold})");
            if (candidates.Count == 0)
                continue;

            candidates.Sort((a, b) => b.Decision.PriorityScore.CompareTo(a.Decision.PriorityScore));

            foreach (var cand in candidates)
        {
            if (bought >= 5) break;
            if (boughtSlots.Contains(cand.Decision.TargetSlot)) continue;

            var preInv = _ctx.Snap().InventoryUi;
            if (preInv is not { IsVendorWindowOpen: true } || preInv.Gold < 40 || preInv.FreeCells < 2)
                break;

            var goldPre = preInv.Gold;
            var countPre = preInv.Items.Count;
            var memCountPre = _ctx.Snap().PersistentInventory?.BackpackItems.Count ?? 0;
            var prevBagKeys = new HashSet<int>(preInv.Items.Select(x => x.Row * 12 + x.Col));

            if (!_ctx.EnsureInputReady($"mission.vendor_buy({cand.Item.Name})", needsMouse: true, allowModalOverlay: true))
                break;

            _ctx.EffectiveInput.MouseMove(cand.Sx, cand.Sy);
            _ctx.Sleep(30);
            var useNativeCtrl = UseNativeModifierKeys();
            if (useNativeCtrl) SendInputNative.KeyDown(LeftControlVk);
            else _ctx.EffectiveInput.KeyDown(LeftControlVk);
            try
            {
                _ctx.Sleep(25);
                _ctx.EffectiveInput.MouseClick(cand.Sx, cand.Sy, MouseButton.Left, 35, _ctx.CancellationToken);
            }
            finally
            {
                if (useNativeCtrl) SendInputNative.KeyUp(LeftControlVk);
                else _ctx.EffectiveInput.KeyUp(LeftControlVk);
            }

            var purchased = false;
            Poe2Live.InventoryUiInfo? postInv = null;
            var waitBuyUntil = _ctx.Clock.UtcNow.AddMilliseconds(_ctx.IsLiveNativeInput ? 320 : 40);
            while (_ctx.Clock.UtcNow < waitBuyUntil)
            {
                _ctx.Sleep(25);
                var checkSnap = _ctx.Snap();
                postInv = checkSnap.InventoryUi;
                var memCountNow = checkSnap.PersistentInventory?.BackpackItems.Count ?? memCountPre;
                if (postInv is not null && !postInv.HasCursorItem
                    && (postInv.Gold < goldPre || postInv.Items.Count > countPre || memCountNow > memCountPre))
                {
                    purchased = true;
                    break;
                }
            }
            if (!purchased)
            {
                // Fallback when PoE2 vendor ignores Ctrl+Click: pick item with LMB and drop straight into an open bag cell!
                var curInvFb = _ctx.Snap().InventoryUi;
                if (curInvFb is { IsVendorWindowOpen: true, FreeCells: >= 2 } && TryFindEmptyBagCellScreenPt(snap, curInvFb, scale, winW, winH, out var dropSx, out var dropSy))
                {
                    _ctx.EffectiveInput.MouseMove(cand.Sx, cand.Sy); _ctx.Sleep(35);
                    _ctx.EffectiveInput.MouseClick(cand.Sx, cand.Sy, MouseButton.Left, 45, _ctx.CancellationToken); _ctx.Sleep(180);
                    _ctx.EffectiveInput.MouseMove(dropSx, dropSy); _ctx.Sleep(35);
                    _ctx.EffectiveInput.MouseClick(dropSx, dropSy, MouseButton.Left, 45, _ctx.CancellationToken); _ctx.Sleep(240);
                    postInv = _ctx.Snap().InventoryUi;
                    if (postInv is not null && !postInv.HasCursorItem && (postInv.Gold < goldPre || postInv.Items.Count > countPre))
                        purchased = true;
                }
            }
            if (purchased && postInv is not null && postInv.Gold >= goldPre && _ctx.IsLiveNativeInput)
            {
                // Confirm gold deduction stabilized before reporting spend (reject unpaid UI previews).
                var waitGoldUntil = _ctx.Clock.UtcNow.AddMilliseconds(220);
                while (_ctx.Clock.UtcNow < waitGoldUntil)
                {
                    _ctx.Sleep(25);
                    var goldCheck = _ctx.Snap().InventoryUi;
                    if (goldCheck is not null)
                    {
                        postInv = goldCheck;
                        if (postInv.Gold < goldPre)
                            break;
                    }
                }
            }
            if (!purchased || postInv is null || (postInv.Gold >= goldPre && postInv.Items.Count <= countPre))
            {
                _ctx.Log($"[MISSION][SHOP] 尝试购买 \"{cand.Item.Name}\" 未成交（金币 {goldPre}->{postInv?.Gold ?? goldPre}，背包 {countPre}->{postInv?.Items.Count ?? countPre}）");
                continue;
            }

            boughtSlots.Add(cand.Decision.TargetSlot);
            bought++;
            _ctx.Log($"[MISSION][SHOP] 已购入商店好装 \"{cand.Item.Name}\" (花费 {Math.Max(0, goldPre - postInv.Gold)} 金币) | {cand.Decision.ReasonZh}");

            // Immediately equip the newly purchased item while Inventory is open (closed-loop lift + cursor-park verified!)
            var newBagSlot = postInv.Items.FirstOrDefault(x => !prevBagKeys.Contains(x.Row * 12 + x.Col));
            if (newBagSlot.Width <= 0 && _ctx.IsLiveNativeInput)
            {
                var waitBagSlotUntil = _ctx.Clock.UtcNow.AddMilliseconds(320);
                while (_ctx.Clock.UtcNow < waitBagSlotUntil && newBagSlot.Width <= 0)
                {
                    _ctx.Sleep(30);
                    var retryInv = _ctx.Snap().InventoryUi;
                    if (retryInv is { IsInventoryOpen: true })
                    {
                        postInv = retryInv;
                        newBagSlot = retryInv.Items.FirstOrDefault(x => !prevBagKeys.Contains(x.Row * 12 + x.Col));
                    }
                }
            }
            var targetEqPt = GetEquipCenter(cand.Decision.TargetSlot);
            if (newBagSlot.Width > 0 && targetEqPt is not null)
            {
                var bx = snap.WindowX + Math.Clamp((int)Math.Round((newBagSlot.AbsX + newBagSlot.Width * 0.5) * scale), 12, winW - 12);
                var by = snap.WindowY + Math.Clamp((int)Math.Round((newBagSlot.AbsY + newBagSlot.Height * 0.5) * scale), 12, winH - 12);
                var preShopItems = postInv.Items.Count;
                var preShopOcc = postInv.OccupiedCells;
                var hadPrevEquipped = GetEquipped(cand.Decision.TargetSlot) is not null;

                _ctx.EffectiveInput.MouseMove(bx, by); _ctx.Sleep(30);
                _ctx.EffectiveInput.MouseClick(bx, by, MouseButton.Left, 40, _ctx.CancellationToken); _ctx.Sleep(95);
                _ctx.EffectiveInput.MouseMove(targetEqPt.Value.Sx, targetEqPt.Value.Sy);

                var lifted = !_ctx.IsLiveNativeInput || preShopItems <= 0;
                if (!lifted)
                {
                    var waitShopLiftUntil = _ctx.Clock.UtcNow.AddMilliseconds(360);
                    while (_ctx.Clock.UtcNow < waitShopLiftUntil)
                    {
                        _ctx.Sleep(40);
                        var midInv = _ctx.Snap().InventoryUi;
                        if (midInv is not { IsInventoryOpen: true }
                            || midInv.HasCursorItem
                            || midInv.Items.Count < preShopItems
                            || midInv.OccupiedCells < preShopOcc)
                        {
                            lifted = true;
                            break;
                        }
                    }
                    if (!lifted)
                        _ctx.Log($"[MISSION][SHOP-EQUIP] 未能从背包拾起新购装备 \"{cand.Item.Name}\"，跳过自动穿戴以保护 [{cand.Decision.TargetSlot}] 原装备");
                }
                else
                {
                    _ctx.Sleep(30);
                }

                if (lifted)
                {
                    var prevMhEquipped = GetEquipped(cand.Decision.TargetSlot);
                    var slideShopSceptreToOh = cand.Decision.TargetSlot == EquipmentSlot.MainHand
                        && cand.Item.Equipment?.IsTwoHanded != true
                        && !string.Equals(cand.Item.Equipment?.ItemType, "Sceptre", StringComparison.OrdinalIgnoreCase)
                        && string.Equals(prevMhEquipped?.Equipment?.ItemType, "Sceptre", StringComparison.OrdinalIgnoreCase)
                        && GetEquipped(EquipmentSlot.OffHand) is null;
                    var ohShopPt = slideShopSceptreToOh ? GetEquipCenter(EquipmentSlot.OffHand) : null;

                    _ctx.EffectiveInput.MouseClick(targetEqPt.Value.Sx, targetEqPt.Value.Sy, MouseButton.Left, 40, _ctx.CancellationToken); _ctx.Sleep(140);
                    if (ohShopPt is { } ohP)
                    {
                        _ctx.EffectiveInput.MouseMove(ohP.Sx, ohP.Sy); _ctx.Sleep(35);
                        _ctx.EffectiveInput.MouseClick(ohP.Sx, ohP.Sy, MouseButton.Left, 40, _ctx.CancellationToken); _ctx.Sleep(140);
                        var slidShopOh = Poe2ItemTextParser.Parse(TryCopyItemTextAt(ohP.Sx, ohP.Sy));
                        if (slidShopOh is not null)
                        {
                            equippedCache[EquipmentSlot.OffHand] = slidShopOh;
                            _ctx.Log($"[MISSION][SHOP-EQUIP] 购入主手 \"{cand.Item.Name}\" 时，原主手权杖 \"{prevMhEquipped!.Name}\" 已同步滑入空副手 [OffHand]");
                        }
                    }
                    else
                    {
                        _ctx.EffectiveInput.MouseMove(bx, by); _ctx.Sleep(30);
                        _ctx.EffectiveInput.MouseClick(bx, by, MouseButton.Left, 40, _ctx.CancellationToken); _ctx.Sleep(115);
                    }

                    var postEqSnap = _ctx.Snap();
                    var slotNameKey = cand.Decision.TargetSlot.ToString();
                    var shopSwapOk = postEqSnap.PersistentInventory is { HasData: true } eqPinv
                        && eqPinv.EquippedItems.TryGetValue(slotNameKey, out var eqMemItem)
                        && (string.Equals(eqMemItem.DisplayName, cand.Item.Name, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(eqMemItem.DisplayName, cand.Item.BaseType, StringComparison.OrdinalIgnoreCase));
                    ParsedPoe2Item? verifyEq = null;
                    if (!shopSwapOk)
                    {
                        verifyEq = Poe2ItemTextParser.Parse(TryCopyItemTextAt(targetEqPt.Value.Sx, targetEqPt.Value.Sy));
                        shopSwapOk = verifyEq is not null && (string.Equals(verifyEq.Name, cand.Item.Name, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(verifyEq.BaseType, cand.Item.BaseType, StringComparison.OrdinalIgnoreCase));
                    }
                    else
                    {
                        verifyEq = cand.Item;
                    }

                    _ctx.EffectiveInput.MouseMove(snap.WindowX + 40, snap.WindowY + 40);
                    _ctx.Sleep(160);
                    var postShopSwapInv = _ctx.Snap().InventoryUi;
                    if ((postShopSwapInv?.HasCursorItem == true)
                        || (preShopItems > 0 && postShopSwapInv is { IsInventoryOpen: true }
                            && postShopSwapInv.Items.Count < preShopItems))
                    {
                        _ctx.TryParkStuckCursorItemInBag($"mission.shop_equip.park({cand.Item.Name})", keepInventoryOpen: true, allowSwapPark: (postShopSwapInv?.HasCursorItem == true) || hadPrevEquipped || !shopSwapOk);
                    }

                    if (shopSwapOk)
                    {
                        equippedCount++;
                        equippedCache[cand.Decision.TargetSlot] = verifyEq;
                        _ctx.Log($"[MISSION][SHOP-EQUIP] 购入即穿戴 [{cand.Decision.TargetSlot}]: \"{cand.Item.Name}\"");
                    }
                }
            }
        }
        }

        return bought;
    }

    private static bool TryFindEmptyBagCellScreenPt(
        ScriptGameSnapshot snap,
        Poe2Live.InventoryUiInfo inv,
        double scale,
        int winW,
        int winH,
        out int sx,
        out int sy)
    {
        sx = 0; sy = 0;
        if (inv.GridWidth <= 100f || inv.GridHeight <= 100f)
            return false;
        var occ = new bool[5, 12];
        foreach (var it in inv.Items)
        {
            for (int r = Math.Max(0, it.Row); r < Math.Min(5, it.Row + Math.Max(1, it.CellsH)); r++)
                for (int c = Math.Max(0, it.Col); c < Math.Min(12, it.Col + Math.Max(1, it.CellsW)); c++)
                    occ[r, c] = true;
        }
        var cellW = inv.GridWidth / 12.0;
        var cellH = inv.GridHeight / 5.0;
        for (int c = 0; c < 12; c++)
        {
            for (int r = 0; r < 5; r++)
            {
                if (occ[r, c]) continue;
                sx = snap.WindowX + Math.Clamp((int)Math.Round((inv.GridAbsX + (c + 0.5) * cellW) * scale), 12, winW - 12);
                sy = snap.WindowY + Math.Clamp((int)Math.Round((inv.GridAbsY + (r + 0.5) * cellH) * scale), 12, winH - 12);
                return true;
            }
        }
        return false;
    }

    private static bool TryResolveEquipmentSlotRect(
        IReadOnlyDictionary<string, Poe2Live.EquipmentSlotRect> equipSlots,
        EquipmentSlot slot,
        out Poe2Live.EquipmentSlotRect rect)
    {
        if (equipSlots.TryGetValue(slot.ToString(), out rect))
            return true;

        if (slot == EquipmentSlot.Charm1
            && equipSlots.TryGetValue("Belt", out var beltRect)
            && equipSlots.TryGetValue("LifeFlask", out var lifeRect)
            && equipSlots.TryGetValue("ManaFlask", out var manaRect))
        {
            var charmLeft = lifeRect.AbsX + lifeRect.Width;
            var charmRight = manaRect.AbsX;
            var charmTop = beltRect.AbsY + beltRect.Height;
            var charmBottom = MathF.Max(lifeRect.AbsY + lifeRect.Height, manaRect.AbsY + manaRect.Height);
            if (charmRight - charmLeft >= 60f && charmBottom - charmTop >= 45f)
            {
                // PoE2 has 3 charm boxes below Belt; ONLY the leftmost 1st third is unlocked by default!
                var span = charmRight - charmLeft;
                var cw = MathF.Min(78f, span * 0.30f);
                var ch = MathF.Min(110f, charmBottom - charmTop);
                var cx = charmLeft + span * 0.03f;
                var cy = charmTop + (charmBottom - charmTop - ch) * 0.5f;
                rect = new Poe2Live.EquipmentSlotRect("Charm1", cx, cy, cw, ch, IsOccupied: false);
                return true;
            }
        }

        rect = default;
        return false;
    }

    private const string VendorRefreshLevelStateKey = "vendor_refresh_last_level";
    private bool _inVendorRefreshOnLevelUp;

    /// <summary>
    /// PoE2 refreshes every town vendor's inventory each time the character levels up.
    /// When character level exceeds the last refreshed level, portals to town, scans BOTH primary
    /// class vendor (Una for Witch/Sorceress) and secondary vendor (Renly), allocates passives/gems,
    /// records the refreshed level, and returns via Town Portal.
    /// </summary>
    public object refreshShopOnLevelUp(IDictionary<string, object?>? opts = null)
    {
        var returnToField = ScriptHostContext.OptBool(opts, "returnToField", true);
        var force = ScriptHostContext.OptBool(opts, "force", false);
        var ok = TryRefreshVendorsOnLevelUp(returnToField, "script.refreshShopOnLevelUp", force, out var boughtTotal, out var equippedTotal, out var reason);
        return new { ok, level = _player.level(), bought = boughtTotal, equipped = equippedTotal, reason };
    }

    private bool TryRefreshVendorsOnLevelUp(bool returnToField, string caller, bool force = false)
        => TryRefreshVendorsOnLevelUp(returnToField, caller, force, out _, out _, out _);

    private bool TryRefreshVendorsOnLevelUp(
        bool returnToField,
        string caller,
        bool force,
        out int boughtTotal,
        out int equippedTotal,
        out string reason)
    {
        boughtTotal = 0;
        equippedTotal = 0;
        reason = "not_needed";
        if (_ctx.DryRun || _inVendorRefreshOnLevelUp || (!_ctx.IsLiveNativeInput && !force))
            return false;

        var curLevel = _player.level();
        if (curLevel < 2)
            return false;

        var lastRefreshed = 0;
        var savedObj = _ctx.Storage.GetState(VendorRefreshLevelStateKey, 0);
        if (savedObj is not null)
            int.TryParse(savedObj.ToString(), out lastRefreshed);

        if (!force && curLevel <= lastRefreshed)
            return false;

        _inVendorRefreshOnLevelUp = true;
        try
        {
            var startArea = _game.areaCode();
            var startedInTown = startArea.Contains("town", StringComparison.OrdinalIgnoreCase);
            if (!startedInTown && (string.Equals(startArea, "G2_1", StringComparison.OrdinalIgnoreCase)
                || string.Equals(startArea, "C_G2_1", StringComparison.OrdinalIgnoreCase)))
            {
                _ctx.Log($"[MISSION][LVL-SHOP] 当前区域 {startArea} 无直接回城门，跳过自动升级扫货避免误传回营地门口");
                reason = "no_town_portal_in_zone";
                return false;
            }
            var (profile, _) = _build.GetActiveBuildContext();
            var preferCasterFirst = profile is null
                || profile.ClassName.Equals("Witch", StringComparison.OrdinalIgnoreCase)
                || profile.ClassName.Equals("Sorceress", StringComparison.OrdinalIgnoreCase);
            var isAct2Town = startArea.StartsWith("G2", StringComparison.OrdinalIgnoreCase)
                || startArea.StartsWith("C_G2", StringComparison.OrdinalIgnoreCase);
            var casterVendor = isAct2Town
                ? "MarakethMystic|Zarka|札卡|扎卡"
                : "Una|烏娜|乌娜|MarakethMystic|Zarka|札卡|扎卡|Servi";
            var martialVendor = isAct2Town
                ? "MarakethTrader|Shambrin|夏布林|沙姆布林"
                : "Renly|倫利|伦利|MarakethTrader|Shambrin|夏布林|沙姆布林|Oswald";
            var firstVendor = preferCasterFirst ? casterVendor : martialVendor;
            var secondVendor = preferCasterFirst ? martialVendor : casterVendor;
            var pairLabel = isAct2Town
                ? (preferCasterFirst ? "札卡+夏布林" : "夏布林+札卡")
                : (preferCasterFirst ? "乌娜+伦利" : "伦利+乌娜");

            _ctx.Log($"[MISSION][LVL-SHOP] 检测到角色升级刷新商店 (Lv{lastRefreshed} -> Lv{curLevel}, caller={caller})，自动回城依次扫货 {pairLabel}");

            var r1 = sellInTown(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["vendorPattern"] = firstVendor,
                ["buyUpgrades"] = true,
                ["prepareCombat"] = true,
                ["returnToField"] = false,
            });
            boughtTotal += ReadIntProp(r1, "bought");
            equippedTotal += ReadIntProp(r1, "equipped");

            var inTownNow = _game.areaCode().Contains("town", StringComparison.OrdinalIgnoreCase);
            if (!inTownNow)
            {
                reason = ReadStringProp(r1, "reason");
                return false;
            }

            // Re-resolve Act 2 vendor names once actually inside town (field -> G2_town transition).
            var townAreaNow = _game.areaCode();
            if (!isAct2Town && (townAreaNow.StartsWith("G2", StringComparison.OrdinalIgnoreCase)
                || townAreaNow.StartsWith("C_G2", StringComparison.OrdinalIgnoreCase)))
            {
                secondVendor = preferCasterFirst
                    ? "MarakethTrader|Shambrin|夏布林|沙姆布林"
                    : "MarakethMystic|Zarka|札卡|扎卡";
            }

            _ctx.Storage.SetState(VendorRefreshLevelStateKey, curLevel);

            var r2 = sellInTown(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["vendorPattern"] = secondVendor,
                ["buyUpgrades"] = true,
                ["prepareCombat"] = false,
                ["returnToField"] = false,
            });
            boughtTotal += ReadIntProp(r2, "bought");
            equippedTotal += ReadIntProp(r2, "equipped");

            if (!startedInTown && returnToField)
            {
                var portal = _world.entities().FirstOrDefault(e =>
                    e.targetable
                    && (e.metadata.Contains("MultiplexPortal", StringComparison.OrdinalIgnoreCase)
                        || e.metadata.Contains("TownPortal", StringComparison.OrdinalIgnoreCase)));
                if (portal is not null)
                {
                    _nav.interact(
                        new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["id"] = (int)portal.id },
                        new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["expectZoneChange"] = true,
                            ["timeoutMs"] = 18_000,
                        });
                    _ctx.Sleep(1000);
                }
            }

            reason = "refreshed";
            _ctx.Log($"[MISSION][LVL-SHOP] Lv{curLevel} 升级刷新扫货完成: 购入={boughtTotal}, 穿戴={equippedTotal}, 当前区域={_game.areaCode()}");
            return true;
        }
        finally
        {
            _inVendorRefreshOnLevelUp = false;
        }
    }

    private void TryRelocateMainHandSceptreToEmptyOffHand(
        BuildProfile profile,
        Dictionary<EquipmentSlot, ParsedPoe2Item?> equippedCache,
        Func<EquipmentSlot, (int Sx, int Sy)?> getEquipCenter,
        Func<EquipmentSlot, ParsedPoe2Item?> getEquipped,
        int neutralX,
        int neutralY)
    {
        // In PoE2, dropping a Sceptre onto OffHand while MainHand is empty ALWAYS auto-snaps it back to MainHand
        // (leaving the cursor empty — a blind rollback click on MainHand then unequipped the Sceptre!).
        // Instead, Wand->MainHand swaps atomically slide any displaced MainHand Sceptre straight into empty OffHand.
        _ = (profile, equippedCache, getEquipCenter, getEquipped, neutralX, neutralY);
    }

    private (CombatAutomationPolicy Auto, AutoProgressionPolicy Prog) ResolveAutomationPolicies()
    {
        var active = _ctx.CombatHub.ResolveActiveProfile(out _, out _);
        return (active.Automation ?? new CombatAutomationPolicy(), active.Progression ?? new AutoProgressionPolicy());
    }

    private int TryDisenchantInTown(ref int? occupiedCellsWhileOpen)
    {
        var pinv0 = _ctx.Snap().PersistentInventory;
        if (pinv0 is not { HasData: true })
            return 0;
        var initialTargets = pinv0.GetDisenchantableGear();
        if (initialTargets.Count == 0)
            return 0;

        var disNpc = _world.findNpcs(DefaultDisenchantVendorPattern).FirstOrDefault(n => n.targetable);
        if (disNpc is null)
            return 0;

        _ctx.Log($"[MISSION][DISENCHANT] 前往 {disNpc.shortName} (#{disNpc.id}, d={disNpc.dist:F1}) 自动分解 {initialTargets.Count} 件魔法/稀有装备");
        var windowOpened = false;
        for (int attempt = 0; attempt < 2 && !windowOpened; attempt++)
        {
            var vr = _nav.interact(
                new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["id"] = (int)disNpc.id },
                new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["arriveDist"] = 18.0,
                    ["expectZoneChange"] = false,
                    ["retries"] = 1,
                    ["timeoutMs"] = 14_000,
                });
            if (!ReadBoolProp(vr, "ok")) continue;

            var waitDlg = _ctx.Clock.UtcNow.AddMilliseconds(1500);
            while (_ctx.Clock.UtcNow < waitDlg && !_ui.isDialogOpen() && !IsVendorOrInventoryOpen())
                _ctx.Sleep(100);

            if (_ui.isDialogOpen())
            {
                if (!ReadBoolProp(_ui.selectDialog(DefaultVendorDisenchantOptionPattern, 350), "ok"))
                {
                    _ui.closeDialog();
                    return 0;
                }
            }

            var waitWin = _ctx.Clock.UtcNow.AddMilliseconds(1400);
            while (_ctx.Clock.UtcNow < waitWin && !IsVendorOrInventoryOpen())
                _ctx.Sleep(100);
            windowOpened = IsVendorOrInventoryOpen();
        }

        if (!windowOpened)
            return 0;

        var disenchanted = 0;
        try
        {
            var snapNow = _ctx.Snap();
            var pinv = snapNow.PersistentInventory;
            if (pinv is not { HasData: true }) return 0;
            var targets = pinv.GetDisenchantableGear();
            if (targets.Count == 0 || !_ctx.EnsureInputReady("mission.disenchant.ctrl_click", needsMouse: true, allowModalOverlay: true))
                return 0;

            if (snapNow.InventoryUi?.HasCursorItem == true)
                _ctx.TryParkStuckCursorItemInBag("mission.disenchant.pre_cursor", keepInventoryOpen: true, allowSwapPark: true);

            var useNativeCtrl = UseNativeModifierKeys();
            if (useNativeCtrl) SendInputNative.KeyDown(LeftControlVk);
            else _ctx.EffectiveInput.KeyDown(LeftControlVk);
            try
            {
                _ctx.Sleep(30);
                for (int i = 0; i < targets.Count; i++)
                {
                    _ctx.CancellationToken.ThrowIfCancellationRequested();
                    var curSnap = _ctx.Snap();
                    if (curSnap.InventoryUi is { IsVendorWindowOpen: false, IsInventoryOpen: false })
                        break;
                    var item = targets[i];
                    if (curSnap.PersistentInventory is { HasData: true } liveDisPinv
                        && liveDisPinv.FindBackpackItemAt(item.Col, item.Row) is null)
                        continue;
                    if (!POE2Radar.Overlay.Runtime.MemoryVerifiedUiOps.TryBagCellToScreenPixel(
                            curSnap, item.Col, item.Row, item.CellsW, item.CellsH, out var sx, out var sy))
                        continue;
                    var preCount = curSnap.PersistentInventory?.BackpackItems.Count ?? 0;
                    _ctx.EffectiveInput.MouseMove(sx, sy);
                    _ctx.Sleep(18);
                    _ctx.EffectiveInput.MouseClick(sx, sy, MouseButton.Left, 28, _ctx.CancellationToken);
                    if (_ctx.IsLiveNativeInput)
                    {
                        var confirmed = false;
                        var waitDis = _ctx.Clock.UtcNow.AddMilliseconds(120);
                        while (_ctx.Clock.UtcNow < waitDis)
                        {
                            _ctx.Sleep(22);
                            var postCount = _ctx.Snap().PersistentInventory?.BackpackItems.Count ?? preCount;
                            if (postCount < preCount)
                            {
                                confirmed = true;
                                break;
                            }
                        }
                        if (confirmed)
                            disenchanted++;
                    }
                    else
                    {
                        disenchanted++;
                    }
                }
            }
            finally
            {
                if (useNativeCtrl) SendInputNative.KeyUp(LeftControlVk);
                else _ctx.EffectiveInput.KeyUp(LeftControlVk);
            }

            if (_ctx.Snap().PersistentInventory is { HasData: true } postPinv)
                occupiedCellsWhileOpen = postPinv.OccupiedBagCells;
            _ctx.Log($"[MISSION][DISENCHANT] 城镇自动分解完成: disenchanted={disenchanted}/{targets.Count}");
        }
        finally
        {
            for (int c = 0; c < 2 && (IsVendorOrInventoryOpen() || _ui.isDialogOpen()); c++)
            {
                if (TapUiKey(EscapeVk, 35, "mission.disenchant.close"))
                    _ctx.Sleep(180);
            }
        }
        return disenchanted;
    }

    private int TryUsePermanentConsumablesIfSafe(string caller)
    {
        if (_ctx.DryRun || _player.isDead() || _world.inHazard())
            return 0;

        var (auto, _) = ResolveAutomationPolicies();
        if (!auto.AutoUseConsumableRewards)
            return 0;

        var snap0 = _ctx.Snap();
        var pinv0 = snap0.PersistentInventory;
        if (pinv0 is not { HasData: true })
            return 0;

        var pending = pinv0.GetConsumableQuestRewards()
            .Where(item => !_attemptedConsumableAddrs.Contains(item.EntityAddress))
            .ToList();
        if (pending.Count == 0)
            return 0;

        var inTown = (snap0.AreaCode ?? "").Contains("town", StringComparison.OrdinalIgnoreCase);
        if (!inTown && _world.findMonsters(28.0).Length > 0)
            return 0;

        var openedByUs = false;
        if (snap0.InventoryUi?.IsInventoryOpen != true)
        {
            _ctx.DismissBlockingModalIfOpen("mission.consumable.pre_inv");
            if (!TapUiKey(InventoryKeyVk, 45, "mission.consumable.open_inv"))
                return 0;
            openedByUs = true;
            var waitOpen = _ctx.Clock.UtcNow.AddMilliseconds(900);
            while (_ctx.Clock.UtcNow < waitOpen && _ctx.Snap().InventoryUi?.IsInventoryOpen != true)
                _ctx.Sleep(75);
        }

        var consumed = 0;
        try
        {
            if (_ctx.Snap().InventoryUi?.IsInventoryOpen != true)
                return 0;
            if (_ctx.Snap().InventoryUi?.HasCursorItem == true)
                _ctx.TryParkStuckCursorItemInBag("mission.consumable.pre_cursor", keepInventoryOpen: true, allowSwapPark: true);

            for (int i = 0; i < pending.Count; i++)
            {
                _ctx.CancellationToken.ThrowIfCancellationRequested();
                var item = pending[i];
                _attemptedConsumableAddrs.Add(item.EntityAddress);
                var snap = _ctx.Snap();
                if (!POE2Radar.Overlay.Runtime.MemoryVerifiedUiOps.TryBagCellToScreenPixel(
                        snap, item.Col, item.Row, item.CellsW, item.CellsH, out var sx, out var sy))
                    continue;
                if (!_ctx.EnsureInputReady($"mission.consumable({item.DisplayName})", needsMouse: true, allowModalOverlay: true))
                    break;

                var beforeSpirit = snap.CharacterMemory?.MaxSpirit ?? 0;
                var beforeLife = snap.CharacterMemory?.MaxLife ?? 0;
                var beforeCold = snap.CharacterMemory?.ColdResistance ?? 0;
                var beforePts = snap.ProgressionUi?.UnspentPassivePoints ?? 0;

                _ctx.EffectiveInput.MouseMove(sx, sy);
                _ctx.Sleep(35);
                _ctx.EffectiveInput.MouseClick(sx, sy, MouseButton.Right, 45, _ctx.CancellationToken);

                var ok = false;
                var waitDone = _ctx.Clock.UtcNow.AddMilliseconds(750);
                while (_ctx.Clock.UtcNow < waitDone)
                {
                    _ctx.Sleep(80);
                    var cur = _ctx.Snap();
                    var gone = cur.PersistentInventory is { HasData: true } cp
                        && !cp.BackpackItems.Any(b => b.EntityAddress == item.EntityAddress);
                    var statGrew = (cur.CharacterMemory?.MaxSpirit ?? 0) > beforeSpirit
                        || (cur.CharacterMemory?.MaxLife ?? 0) > beforeLife
                        || (cur.CharacterMemory?.ColdResistance ?? 0) > beforeCold
                        || (cur.ProgressionUi?.UnspentPassivePoints ?? 0) > beforePts;
                    if (gone || statGrew)
                    {
                        ok = true;
                        break;
                    }
                }

                var after = _ctx.Snap();
                if (ok) consumed++;
                _ctx.Log($"[MISSION][CONSUME] 自动使用永久属性任务奖励 \"{item.DisplayName}\" ({caller}) -> ok={ok} spirit={beforeSpirit}->{after.CharacterMemory?.MaxSpirit ?? beforeSpirit} life={beforeLife}->{after.CharacterMemory?.MaxLife ?? beforeLife}");
            }
        }
        finally
        {
            if (openedByUs && _ctx.Snap().InventoryUi?.IsInventoryOpen == true)
            {
                TapUiKey(EscapeVk, 35, "mission.consumable.close_inv");
                _ctx.Sleep(160);
            }
        }
        return consumed;
    }

    private string BuildBagGemPrepSignature(PersistentInventorySnapshot pinv, int charLevel)
    {
        var gems = pinv.GetBackpackGems();
        if (gems.Count == 0) return "";
        return string.Join("|", gems.Select(g => $"{g.Col},{g.Row}:{g.Metadata}:{g.EffectiveGemLevel}")) + $"@L{charLevel}";
    }

    private void TryAllocatePassivesIfSafe(string caller)
    {
        if (_ctx.DryRun || _player.isDead() || _world.inHazard())
            return;
        var inTown = _game.areaCode().Contains("town", StringComparison.OrdinalIgnoreCase);
        if (!inTown && _world.findMonsters(38.0).Length > 0)
            return;

        var (auto, prog) = ResolveAutomationPolicies();

        if (prog.AutoAllocatePassives && _build.hasUnspentPassives())
        {
            _ctx.Log($"[MISSION][LEVEL-UP] 检测到未分配天赋点 ({caller})，安全自动加点");
            TryRunPassivesOncePerState();
        }

        if (HasLightweightCombatPrepNeed())
        {
            var (_, _, ch) = _build.GetActiveStageContext();
            var preGemSig = _ctx.Snap().PersistentInventory is { HasData: true } prePinv && ch is not null
                ? BuildBagGemPrepSignature(prePinv, ch.Level)
                : "";
            _ctx.Log($"[MISSION][PREP] 检测到待切割宝石/未分配精魂或未上栏技能 ({caller})，执行战备同步");
            var prepRes = prepareCombat(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["allocatePassives"] = false,
                ["manageGems"] = auto.AutoCutAndEquipGems,
                ["allocateSpirit"] = true,
                ["bindSkillBar"] = true,
                ["syncCombat"] = true,
                ["requireSafe"] = !inTown,
            });
            if (!string.IsNullOrEmpty(preGemSig)
                && ReadIntProp(prepRes, "gemsEngraved") == 0
                && ReadIntProp(prepRes, "skillsEquipped") == 0
                && ReadIntProp(prepRes, "supportsSocketed") == 0)
            {
                _lastBagGemPrepSig = preGemSig;
            }
        }
    }

    private bool HasLightweightCombatPrepNeed()
    {
        var (profile, stage, ch) = _build.GetActiveStageContext();
        if (profile is null || stage is null || ch is null) return false;
        var snap = _ctx.Snap();
        var (auto, _) = ResolveAutomationPolicies();
        if (auto.AutoCutAndEquipGems && snap.PersistentInventory is { HasData: true, HasBackpackGem: true } pinv)
        {
            var gemSig = BuildBagGemPrepSignature(pinv, ch.Level);
            if (!string.IsNullOrEmpty(gemSig) && !string.Equals(_lastBagGemPrepSig, gemSig, StringComparison.Ordinal))
                return true;
        }
        var prog = snap.ProgressionUi;
        if (prog is null) return false;
        var sp = prog.SkillsPanel;
        if (sp is { SpiritAvailable: >= 20 })
        {
            var spiritStateKey = $"{sp.SpiritAvailable}:{sp.SpiritMax}";
            if (!string.Equals(_lastSpiritExhaustedKey, spiritStateKey, StringComparison.Ordinal)
                && (sp.Rows.Count == 0 || CombatPrepPlanner.PlanSpiritAllocation(profile, stage, sp).Count > 0))
            {
                return true;
            }
        }
        if (CombatPrepPlanner.PlanSkillBarBindings(profile, stage, ch.Level, prog.SkillsPanel, prog.SkillBar).Count > 0)
            return true;
        return false;
    }

    /// <summary>
    /// Idempotent closed-loop combat preparation pipeline:
    /// (1) allocate available passives,
    /// (2) engrave Uncut Skill/Spirit/Support Gems via UiRoot[57/58/59] and socket cut Skill/Support Gems into UiRoot[50],
    /// (3) allocate unused Spirit to persistent minions via UiRoot[50] '+' buttons,
    /// (4) bind usable equipped active/command skills onto HUD skill bar Q/W/E/R/T/RMB (never touching LMB),
    /// (5) synchronize UnifiedCombatService skill rules with the live bound skill bar.
    /// </summary>
    public object prepareCombat(IDictionary<string, object?>? opts = null)
    {
        if (!_ctx.AllowSideEffect("mission.prepareCombat", "passives + gem cut/socket + spirit + skill bar bind"))
            return new { ok = true, passivesAllocated = 0, gemsEngraved = 0, skillsEquipped = 0, supportsSocketed = 0, spiritAllocated = 0, skillsBound = 0, reason = "dry_run_preview" };

        _ctx.SetStep("[Mission] 战备整理 (天赋/宝石/精魂/技能栏)");

        var requireSafe = ScriptHostContext.OptBool(opts, "requireSafe", true);
        var doPassives = ScriptHostContext.OptBool(opts, "allocatePassives", true);
        var doGems = ScriptHostContext.OptBool(opts, "manageGems", true);
        var doSpirit = ScriptHostContext.OptBool(opts, "allocateSpirit", true);
        var doBindBar = ScriptHostContext.OptBool(opts, "bindSkillBar", true);
        var doSyncCombat = ScriptHostContext.OptBool(opts, "syncCombat", true);

        if (_player.isDead() || _world.inHazard())
            return new { ok = false, passivesAllocated = 0, gemsEngraved = 0, skillsEquipped = 0, supportsSocketed = 0, spiritAllocated = 0, skillsBound = 0, reason = "unsafe_state" };

        var inTown = _game.areaCode().Contains("town", StringComparison.OrdinalIgnoreCase);
        if (requireSafe && !inTown && _world.findMonsters(32.0).Length > 0)
            return new { ok = false, passivesAllocated = 0, gemsEngraved = 0, skillsEquipped = 0, supportsSocketed = 0, spiritAllocated = 0, skillsBound = 0, reason = "hostiles_nearby" };

        var (profile, stage, baseChar) = _build.GetActiveStageContext();
        if (profile is null || stage is null || baseChar is null)
            return new { ok = false, passivesAllocated = 0, gemsEngraved = 0, skillsEquipped = 0, supportsSocketed = 0, spiritAllocated = 0, skillsBound = 0, reason = "no_build_profile" };

        int passivesAllocated = 0;
        int gemsEngraved = 0;
        int skillsEquipped = 0;
        int supportsSocketed = 0;
        int spiritAllocated = 0;
        int skillsBound = 0;

        // ── 1) Passives ──
        if (doPassives && _build.hasUnspentPassives())
        {
            var pRes = TryRunPassivesOncePerState();
            passivesAllocated = ReadIntProp(pRes, "allocatedCount");
        }

        // ── 2) Bag Gem Engraving + Cut Skill Equipping + Cut Support Socketing ──
        if (doGems)
        {
            TryManageBagGemsClosedLoop(profile, stage, baseChar.Level, ref gemsEngraved, ref skillsEquipped, ref supportsSocketed);
        }

        // ── 3) Unused Spirit -> Persistent Minion '+' Allocation ──
        if (doSpirit)
        {
            spiritAllocated = TryAllocateUnusedSpiritClosedLoop(profile, stage);
        }

        // Ensure all modal panels (G / I / GemCut) are cleanly closed before clicking the HUD skill bar
        CloseCombatPrepPanelsCleanly();

        // ── 4) Skill Bar Binding (Q/W/E/R/T/RMB, NEVER LMB) ──
        if (doBindBar)
        {
            skillsBound = TryBindSkillBarClosedLoop(profile, stage, baseChar.Level);
        }

        // ── 5) Sync UnifiedCombatService to actual live bound skill bar ──
        if (doSyncCombat)
        {
            _build.applyRecommendedCombat();
        }

        var finalProg = _ctx.Snap().ProgressionUi;
        var spiritAvail = finalProg?.SkillsPanel?.SpiritAvailable ?? 0;
        var spiritMax = finalProg?.SkillsPanel?.SpiritMax ?? 0;
        var boundSummary = finalProg?.SkillBar is { Slots.Count: > 0 } sb
            ? string.Join(", ", sb.Slots.Where(s => s.IsBound && !string.Equals(s.KeyName, "LMB", StringComparison.OrdinalIgnoreCase))
                .Select(s => $"{s.KeyName}={SkillAliasCatalog.ExtractIconStem(s.IconPath)}"))
            : "";

        _ctx.Log($"[MISSION][PREP] 战备完成: 天赋+{passivesAllocated}, 铭刻+{gemsEngraved}, 装备技能+{skillsEquipped}, 嵌入辅助+{supportsSocketed}, 精魂召唤+{spiritAllocated} (剩{spiritAvail}/{spiritMax}), 绑定技能栏+{skillsBound} [{boundSummary}]");
        return new
        {
            ok = true,
            passivesAllocated,
            gemsEngraved,
            skillsEquipped,
            supportsSocketed,
            spiritAllocated,
            skillsBound,
            spiritAvailable = spiritAvail,
            spiritMax,
            boundSummary,
            reason = "completed",
        };
    }

    private (int Sx, int Sy) CanvasRectToScreenPixel(ScriptGameSnapshot snap, Poe2Live.UiRect rect, float canvasHeight)
    {
        var winW = Math.Max(800, snap.WindowWidth);
        var winH = Math.Max(600, snap.WindowHeight);
        var (px, py) = Poe2Live.UiRectToClientPixel(rect, winW, winH, canvasHeight);
        return (snap.WindowX + px, snap.WindowY + py);
    }

    private void CloseCombatPrepPanelsCleanly()
        => _ctx.CreateUiOps().ClosePanelsCleanly();

    private List<BagGemCandidate> ScanBagGemsWhileInventoryOpen()
    {
        var result = new List<BagGemCandidate>();
        var snap = _ctx.Snap();
        var inv = snap.InventoryUi;
        if (inv is null || !inv.IsInventoryOpen || snap.WindowWidth <= 0 || snap.WindowHeight <= 0)
            return result;

        if (snap.PersistentInventory is { HasData: true } pinv)
        {
            var memGems = pinv.GetBackpackGems();
            for (int i = 0; i < memGems.Count; i++)
            {
                var g = memGems[i];
                if (!POE2Radar.Overlay.Runtime.MemoryVerifiedUiOps.TryBagCellToScreenPixel(
                        snap, g.Col, g.Row, g.CellsW, g.CellsH, out var gx, out var gy))
                    continue;
                var parsed = BuildParsedFromMemory(g);
                if (parsed.GemKind != Poe2GemKind.None)
                    result.Add(new BagGemCandidate(g.Row * pinv.BagWidth + g.Col, gx, gy, parsed));
            }
            return result;
        }

        if (inv.Items.Count == 0)
            return result;

        var ch = inv.CanvasHeight > 100f ? inv.CanvasHeight : 1600f;
        var scale = snap.WindowHeight / (double)ch;
        var winW = Math.Max(800, snap.WindowWidth);
        var winH = Math.Max(600, snap.WindowHeight);

        for (int i = 0; i < inv.Items.Count; i++)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            var it = inv.Items[i];
            var sx = snap.WindowX + Math.Clamp((int)Math.Round((it.AbsX + it.Width * 0.5) * scale), 12, winW - 12);
            var sy = snap.WindowY + Math.Clamp((int)Math.Round((it.AbsY + it.Height * 0.5) * scale), 12, winH - 12);
            var raw = TryCopyItemTextAt(sx, sy);
            var parsed = Poe2ItemTextParser.Parse(raw);
            if (parsed is { Category: Poe2ItemCategory.Gem } && parsed.GemKind != Poe2GemKind.None)
                result.Add(new BagGemCandidate(i, sx, sy, parsed));
        }
        return result;
    }

    private void TryManageBagGemsClosedLoop(
        BuildProfile profile,
        BuildStage stage,
        int charLevel,
        ref int gemsEngraved,
        ref int skillsEquipped,
        ref int supportsSocketed)
    {
        if (_ctx.Snap().PersistentInventory is { HasData: true, HasBackpackGem: false })
            return;

        var openedInv = false;
        var openedSkills = false;
        try
        {
            if (_ctx.Snap().InventoryUi?.IsInventoryOpen != true)
            {
                _ctx.DismissBlockingModalIfOpen("mission.prepareCombat.pre_inv");
                if (!TapUiKey(InventoryKeyVk, 50, "mission.prepareCombat.open_inventory"))
                    return;
                openedInv = true;
                var waitInv = _ctx.Clock.UtcNow.AddMilliseconds(950);
                while (_ctx.Clock.UtcNow < waitInv && _ctx.Snap().InventoryUi?.IsInventoryOpen != true)
                    _ctx.Sleep(85);
            }
            if (_ctx.Snap().InventoryUi?.IsInventoryOpen != true)
                return;

            // Park any lingering cursor-held item before right-clicking Uncut Gems (PoE2 ignores right-clicks while holding an item!)
            if (_ctx.Snap().InventoryUi?.HasCursorItem == true)
                _ctx.TryParkStuckCursorItemInBag("mission.prepareCombat.pre_gem_cursor", keepInventoryOpen: true, allowSwapPark: true);

            var bagGems = ScanBagGemsWhileInventoryOpen();
            if (bagGems.Count == 0)
                return;

            // If we hold any Uncut Skill/Support/Spirit Gem, open Skills panel (G) briefly first if Rows are stale/empty
            // so PlanUncutGemEngraving sees live gem levels (for Arsonist upgrades!), open support sockets, and Str/Dex/Int caps!
            if (bagGems.Any(b => b.Parsed.IsUncutGem)
                && (_ctx.Snap().ProgressionUi?.SkillsPanel?.Rows.Count ?? 0) == 0
                && _ctx.Snap().ProgressionUi?.IsSkillsPanelOpen != true)
            {
                if (TapUiKey(SkillsKeyVk, 50, "mission.prepareCombat.peek_skills_for_cut"))
                {
                    openedSkills = true;
                    var waitPeek = _ctx.Clock.UtcNow.AddMilliseconds(800);
                    while (_ctx.Clock.UtcNow < waitPeek && (_ctx.Snap().ProgressionUi?.SkillsPanel?.Rows.Count ?? 0) == 0)
                        _ctx.Sleep(80);
                }
            }

            // 2a) Uncut Skill / Spirit / Support Gem Engraving (UiRoot[57/58/59])
            var cutProg = _ctx.Snap().ProgressionUi;
            var cutPlan = CombatPrepPlanner.PlanUncutGemEngraving(
                profile, stage, charLevel, cutProg?.SkillsPanel, bagGems, cutProg?.SkillBar);
            var bagByIdx = bagGems.ToDictionary(b => b.BagIndex);

            foreach (var step in cutPlan)
            {
                _ctx.CancellationToken.ThrowIfCancellationRequested();
                if (!bagByIdx.TryGetValue(step.BagIndex, out var bg)) continue;
                if (_ctx.Snap().PersistentInventory is { HasData: true } cutPinv)
                {
                    int cutCol = step.BagIndex % Math.Max(1, cutPinv.BagWidth);
                    int cutRow = step.BagIndex / Math.Max(1, cutPinv.BagWidth);
                    var ops = _ctx.CreateUiOps();
                    var attempts = new List<string> { step.TargetNameEn };
                    if (step.FallbackTargetNames is { Count: > 0 })
                        attempts.AddRange(step.FallbackTargetNames);
                    for (int ai = 0; ai < attempts.Count; ai++)
                    {
                        var targetName = attempts[ai];
                        var res = ops.EngraveUncutGemFromBag(cutCol, cutRow, targetName, keepInventoryOpen: true);
                        if (res.Ok)
                        {
                            gemsEngraved++;
                            _ctx.Log($"[MISSION][GEM-CUT] 铭刻成功: \"{targetName}\" ({res.ElapsedMs}ms)");
                            break;
                        }
                        _ctx.Log($"[MISSION][GEM-CUT] 铭刻跳过: \"{targetName}\" code={res.Code} ({res.Detail})");
                        if (res.Code is not ("gemcut_card_not_found" or "engrave_not_confirmed"))
                            break;
                    }
                    continue;
                }
                if (!_ctx.EnsureInputReady($"mission.engrave({step.TargetGemId})", needsMouse: true, allowModalOverlay: true))
                    break;

                _ctx.Log($"[MISSION][GEM-CUT] {step.ReasonZh}");
                _ctx.EffectiveInput.MouseMove(bg.ScreenX, bg.ScreenY);
                _ctx.Sleep(35);
                _ctx.EffectiveInput.MouseClick(bg.ScreenX, bg.ScreenY, MouseButton.Right, 45, _ctx.CancellationToken);

                var waitCut = _ctx.Clock.UtcNow.AddMilliseconds(950);
                while (_ctx.Clock.UtcNow < waitCut && _ctx.Snap().ProgressionUi?.GemCutting?.IsOpen != true)
                    _ctx.Sleep(75);

                var gcSnap = _ctx.Snap();
                var gc = gcSnap.ProgressionUi?.GemCutting;
                if (gc is not { IsOpen: true })
                {
                    _ctx.Log($"[MISSION][GEM-CUT] 右键 \"{bg.Parsed.Name}\" 后未检测到宝石切割面板打开，跳过");
                    continue;
                }

                // Switch to "All Gems" or "All Valid" tab if target card is not yet listed
                var card = CombatPrepPlanner.MatchGemCutCard(gc.Cards, step);
                if (card is null)
                {
                    var tabRect = gc.AllGemsTabRect ?? gc.AllValidTabRect;
                    if (tabRect is { IsValid: true })
                    {
                        var (tx, ty) = CanvasRectToScreenPixel(gcSnap, tabRect.Value, gc.CanvasHeight);
                        _ctx.EffectiveInput.MouseClick(tx, ty, MouseButton.Left, 40, _ctx.CancellationToken);
                        _ctx.Sleep(240);
                        gcSnap = _ctx.Snap();
                        gc = gcSnap.ProgressionUi?.GemCutting;
                        if (gc is { IsOpen: true })
                            card = CombatPrepPlanner.MatchGemCutCard(gc.Cards, step);
                    }
                }

                // Use search box to bring off-screen or hidden cards to the top of viewport.
                // Prefer CJK aliases when PoE2 UI displays CJK cards (e.g. TW client won't match English "Contagion").
                if (gc is { IsOpen: true, SearchBoxRect: { IsValid: true } searchRect }
                    && (card is null || card.Rect.AbsY < 205f || card.Rect.AbsY + card.Rect.Height > 1330f))
                {
                    static bool HasCjk(string? text)
                    {
                        if (string.IsNullOrEmpty(text)) return false;
                        for (int ci = 0; ci < text.Length; ci++)
                        {
                            var ch = text[ci];
                            if (ch >= 0x4E00 && ch <= 0x9FFF) return true;
                        }
                        return false;
                    }

                    var preferCjk = gc.Cards.Any(c => HasCjk(c.Name));
                    var queries = new List<string>();
                    if (card is not null && !string.IsNullOrWhiteSpace(card.Name))
                    {
                        queries.Add(card.Name);
                    }
                    else
                    {
                        var orderedAliases = preferCjk
                            ? step.MatchAliases.Where(HasCjk).Concat(step.MatchAliases.Where(a => !HasCjk(a)))
                            : step.MatchAliases.AsEnumerable();
                        foreach (var a in orderedAliases)
                        {
                            var trimmed = a?.Trim() ?? "";
                            if (trimmed.Length > 0 && !queries.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                            {
                                queries.Add(trimmed);
                                if (queries.Count >= 5) break;
                            }
                        }
                        if (queries.Count == 0 && !string.IsNullOrWhiteSpace(step.TargetNameEn))
                            queries.Add(step.TargetNameEn);
                    }

                    var (qx, qy) = CanvasRectToScreenPixel(gcSnap, searchRect, gc.CanvasHeight);
                    var (qClearX, qClearY) = CanvasRectToScreenPixel(
                        gcSnap,
                        new Poe2Live.UiRect(searchRect.AbsX + MathF.Max(0f, searchRect.Width - 26f), searchRect.AbsY, 22f, searchRect.Height),
                        gc.CanvasHeight);
                    for (int qi = 0; qi < queries.Count; qi++)
                    {
                        var query = queries[qi];
                        if (qi > 0)
                        {
                            // Click the built-in clear (X) icon on the right side of PoE2's GemCutting search bar
                            _ctx.EffectiveInput.MouseClick(qClearX, qClearY, MouseButton.Left, 35, _ctx.CancellationToken);
                            _ctx.Sleep(70);
                        }
                        _ctx.EffectiveInput.MouseClick(qx, qy, MouseButton.Left, 35, _ctx.CancellationToken);
                        _ctx.Sleep(60);
                        PasteTextIntoFocusedInput(query);
                        _ctx.Sleep(260);
                        gcSnap = _ctx.Snap();
                        gc = gcSnap.ProgressionUi?.GemCutting;
                        if (gc is not { IsOpen: true }) break;
                        card = CombatPrepPlanner.MatchGemCutCard(gc.Cards, step);
                        if (card is not null) break;
                    }

                    if (card is null && gc is { IsOpen: true })
                    {
                        var sampleCards = string.Join(", ", gc.Cards.Take(6).Select(c => c.Name));
                        _ctx.Log($"[MISSION][GEM-CUT] 未匹配到卡片 target={step.TargetNameEn} tried=[{string.Join("/", queries)}] cards={gc.Cards.Count} sample=[{sampleCards}]");
                    }
                }

                if (gc is { IsOpen: true } && card is not null)
                {
                    var (cx, cy) = CanvasRectToScreenPixel(gcSnap, card.Rect, gc.CanvasHeight);
                    _ctx.EffectiveInput.MouseMove(cx, cy);
                    _ctx.Sleep(35);
                    _ctx.EffectiveInput.MouseClick(cx, cy, MouseButton.Left, 45, _ctx.CancellationToken);
                    // Wait for slow-poll ProgressionUi to refresh with EngraveButtonRect visible (up to 650ms)
                    var waitBtn = _ctx.Clock.UtcNow.AddMilliseconds(650);
                    do
                    {
                        _ctx.Sleep(110);
                        gcSnap = _ctx.Snap();
                        gc = gcSnap.ProgressionUi?.GemCutting;
                    } while (_ctx.Clock.UtcNow < waitBtn && gc is { IsOpen: true } && gc.EngraveButtonRect is not { IsValid: true });

                    if (gc is { IsOpen: true })
                    {
                        if (gc.EngraveButtonRect is { IsValid: true } engRect)
                        {
                            var (ex, ey) = CanvasRectToScreenPixel(gcSnap, engRect, gc.CanvasHeight);
                            _ctx.Log($"[MISSION][GEM-CUT] 选中卡片 \"{card.Name}\" @({cx},{cy}) -> 点击铭刻按钮 @({ex},{ey})");
                            _ctx.EffectiveInput.MouseMove(ex, ey);
                            _ctx.Sleep(35);
                            _ctx.EffectiveInput.MouseClick(ex, ey, MouseButton.Left, 55, _ctx.CancellationToken);
                        }
                        else
                        {
                            // Live-verified on TW PoE2 1.0: clicking a gem card reveals the [銘刻] button inside
                            // the bottom ~24% of the card itself (center of bottom strip, ~AbsY + Height * 0.80f).
                            var inCardBtnRect = new Poe2Live.UiRect(
                                card.Rect.AbsX,
                                card.Rect.AbsY + card.Rect.Height * 0.72f,
                                card.Rect.Width,
                                MathF.Max(20f, card.Rect.Height * 0.26f));
                            var (ibx, iby) = CanvasRectToScreenPixel(gcSnap, inCardBtnRect, gc.CanvasHeight);
                            _ctx.Log($"[MISSION][GEM-CUT] 选中卡片 \"{card.Name}\" @({cx},{cy}) -> 点击卡内铭刻按钮 @({ibx},{iby})");
                            _ctx.EffectiveInput.MouseMove(ibx, iby);
                            _ctx.Sleep(35);
                            _ctx.EffectiveInput.MouseClick(ibx, iby, MouseButton.Left, 55, _ctx.CancellationToken);
                        }
                    }

                    var waitClose = _ctx.Clock.UtcNow.AddMilliseconds(950);
                    while (_ctx.Clock.UtcNow < waitClose && _ctx.Snap().ProgressionUi?.GemCutting?.IsOpen == true)
                        _ctx.Sleep(80);
                }

                // Dismiss GemCut panel cleanly if still open
                if (_ctx.Snap().ProgressionUi?.GemCutting?.IsOpen == true)
                {
                    TapUiKey(EscapeVk, 35, "mission.prepareCombat.close_gemcut");
                    _ctx.Sleep(180);
                }

                // Closed-loop verify: bag slot changed from Uncut -> Cut (or consumed for upgrade)
                if (_ctx.Snap().InventoryUi?.IsInventoryOpen != true)
                {
                    TapUiKey(InventoryKeyVk, 50, "mission.prepareCombat.reopen_inv_post_cut");
                    _ctx.Sleep(240);
                }
                var afterRaw = TryCopyItemTextAt(bg.ScreenX, bg.ScreenY);
                var afterParsed = Poe2ItemTextParser.Parse(afterRaw);
                if (afterParsed is null || !afterParsed.IsUncutGem)
                {
                    gemsEngraved++;
                    _ctx.Log($"[MISSION][GEM-CUT] 铭刻成功: \"{step.TargetNameEn}\" (背包格现状: {afterParsed?.Name ?? "已消耗/升级"})");
                }
            }

            // Re-scan bag gems after engraving so newly cut Skill/Spirit/Support gems get socketed immediately!
            if (gemsEngraved > 0)
                bagGems = ScanBagGemsWhileInventoryOpen();

            // 2b) Check whether we need Skills panel (G) open for Cut Skill Equip or Cut Support Socketing.
            // CRITICAL: when G is closed, curSkillsPanel.EmptySkillGemSlots may be empty (0) until G is opened!
            // Never short-circuit when bagGems contains a Cut Skill/Spirit gem; for Cut Support gems only,
            // once SkillsPanel rows are already known and every row rejected them, skip re-opening G.
            var hasCutSkillGem = bagGems.Any(b => b.Parsed.GemKind is Poe2GemKind.CutSkill or Poe2GemKind.CutSpirit);
            var hasCutSupportGem = bagGems.Any(b => b.Parsed.GemKind == Poe2GemKind.CutSupport);
            var curSnapForSup = _ctx.Snap();
            var curSkillsPanel = curSnapForSup.ProgressionUi?.SkillsPanel;
            var equipPlan = CombatPrepPlanner.PlanCutSkillEquipping(profile, stage, curSkillsPanel, bagGems);
            var supportPlan = CombatPrepPlanner.PlanSupportSocketing(profile, stage, curSkillsPanel, bagGems, GetRejectedSupportRowPairs(curSnapForSup));

            var knownSkillsPanel = curSkillsPanel is { Rows.Count: > 0 };
            if (!hasCutSkillGem && equipPlan.Count == 0 && supportPlan.Count == 0
                && (!hasCutSupportGem || knownSkillsPanel))
                return;

            // Open Skills panel (G) on the left while Inventory (I) stays open on the right
            if (_ctx.Snap().ProgressionUi?.IsSkillsPanelOpen != true)
            {
                if (!TapUiKey(SkillsKeyVk, 50, "mission.prepareCombat.open_skills"))
                    return;
                openedSkills = true;
                var waitSk = _ctx.Clock.UtcNow.AddMilliseconds(900);
                while (_ctx.Clock.UtcNow < waitSk && _ctx.Snap().ProgressionUi?.IsSkillsPanelOpen != true)
                    _ctx.Sleep(80);
            }
            if (_ctx.Snap().ProgressionUi?.IsSkillsPanelOpen != true)
                return;

            // Re-plan using fresh open SkillsPanel coordinates
            var openSnap = _ctx.Snap();
            curSkillsPanel = openSnap.ProgressionUi?.SkillsPanel;
            bagByIdx = bagGems.ToDictionary(b => b.BagIndex);
            equipPlan = CombatPrepPlanner.PlanCutSkillEquipping(profile, stage, curSkillsPanel, bagGems);

            // Equip Cut Skill / Spirit Gems into empty G rows.
            // In PoE2, when 5+ skill rows fill the G panel viewport, row 6's empty socket is scrolled off-screen
            // (AbsY > 1280). Right-clicking a Cut Skill/Spirit Gem in Inventory auto-sockets it directly into the
            // first empty G slot regardless of scroll position AND binds it to a free skill-bar key!
            // Fall back to scrolling G down + LMB drag only if Right-Click leaves the gem in bag.
            foreach (var eq in equipPlan)
            {
                _ctx.CancellationToken.ThrowIfCancellationRequested();
                if (!bagByIdx.TryGetValue(eq.BagIndex, out var bg)) continue;
                if (_ctx.Snap().PersistentInventory is { HasData: true } eqPinv)
                {
                    int eqCol = eq.BagIndex % Math.Max(1, eqPinv.BagWidth);
                    int eqRow = eq.BagIndex / Math.Max(1, eqPinv.BagWidth);
                    var res = _ctx.CreateUiOps().EquipSkillGemFromBag(eqCol, eqRow, keepPanelsOpen: true);
                    if (res.Ok)
                    {
                        skillsEquipped++;
                        _lastSpiritExhaustedKey = "";
                        bagByIdx.Remove(eq.BagIndex);
                        _ctx.Log($"[MISSION][GEM-EQUIP] 已装备技能宝石 \"{eq.GemName}\" ({res.ElapsedMs}ms)");
                    }
                    continue;
                }
                if (!_ctx.EnsureInputReady($"mission.equip_gem({eq.GemName})", needsMouse: true, allowModalOverlay: true))
                    break;

                var snapNow = _ctx.Snap();
                var sp = snapNow.ProgressionUi?.SkillsPanel;
                var rowsBefore = sp?.Rows.Count ?? 0;
                var ch = sp?.CanvasHeight ?? 1600f;

                _ctx.Log($"[MISSION][GEM-EQUIP] {eq.ReasonZh}");

                // Attempt 1: Right-Click Cut Skill/Spirit Gem directly in bag (scroll-independent in PoE2!)
                _ctx.EffectiveInput.MouseMove(bg.ScreenX, bg.ScreenY);
                _ctx.Sleep(35);
                _ctx.EffectiveInput.MouseClick(bg.ScreenX, bg.ScreenY, MouseButton.Right, 45, _ctx.CancellationToken);
                _ctx.Sleep(240);

                var rowsAfter = _ctx.Snap().ProgressionUi?.SkillsPanel?.Rows.Count ?? rowsBefore;
                var bagAfter = Poe2ItemTextParser.Parse(TryCopyItemTextAt(bg.ScreenX, bg.ScreenY));
                var cursorStuck = _ctx.Snap().InventoryUi?.HasCursorItem == true;
                var equipped = !cursorStuck && (rowsAfter > rowsBefore || bagAfter is null || !bagAfter.IsCutGem);

                // Attempt 2: Only if Right-Click did not move the gem, drag to visible empty slot in G (scroll G if below viewport)
                if (!equipped)
                {
                    if (cursorStuck)
                    {
                        _ctx.EffectiveInput.MouseClick(bg.ScreenX, bg.ScreenY, MouseButton.Left, 40, _ctx.CancellationToken);
                        _ctx.Sleep(100);
                    }
                    var targetRect = eq.TargetEmptySlotRect;
                    if (!targetRect.IsValid || targetRect.AbsY < 210f || targetRect.AbsY > 1240f)
                    {
                        var visEmpty = ScrollSkillsPanelUntilRectVisible(spPanel =>
                        {
                            if (spPanel is not { EmptySkillGemSlots.Count: > 0 }) return null;
                            var inView = spPanel.EmptySkillGemSlots.FirstOrDefault(r => r.IsValid && r.AbsY >= 210f && r.AbsY <= 1240f);
                            return inView.IsValid ? inView : spPanel.EmptySkillGemSlots[0];
                        });
                        if (visEmpty is { IsValid: true })
                            targetRect = visEmpty.Value;
                    }

                    // Safety: NEVER fall back to a hardcoded screen coordinate that could overwrite/swap out an occupied skill gem!
                    if (targetRect.IsValid && targetRect.AbsY >= 210f && targetRect.AbsY <= 1250f)
                    {
                        var (tx, ty) = CanvasRectToScreenPixel(_ctx.Snap(), targetRect, ch);
                        _ctx.EffectiveInput.MouseMove(bg.ScreenX, bg.ScreenY);
                        _ctx.Sleep(30);
                        _ctx.EffectiveInput.MouseClick(bg.ScreenX, bg.ScreenY, MouseButton.Left, 40, _ctx.CancellationToken);
                        _ctx.Sleep(95);
                        _ctx.EffectiveInput.MouseMove(tx, ty);
                        _ctx.Sleep(30);
                        _ctx.EffectiveInput.MouseClick(tx, ty, MouseButton.Left, 40, _ctx.CancellationToken);
                        _ctx.Sleep(200);

                        rowsAfter = _ctx.Snap().ProgressionUi?.SkillsPanel?.Rows.Count ?? rowsBefore;
                        bagAfter = Poe2ItemTextParser.Parse(TryCopyItemTextAt(bg.ScreenX, bg.ScreenY));
                        cursorStuck = _ctx.Snap().InventoryUi?.HasCursorItem == true;
                        equipped = !cursorStuck && (rowsAfter > rowsBefore || bagAfter is null || !bagAfter.IsCutGem);
                        if (!equipped && cursorStuck)
                        {
                            _ctx.EffectiveInput.MouseClick(bg.ScreenX, bg.ScreenY, MouseButton.Left, 40, _ctx.CancellationToken);
                            _ctx.Sleep(100);
                        }
                    }
                }

                if (equipped)
                {
                    skillsEquipped++;
                    _lastSpiritExhaustedKey = "";
                    bagByIdx.Remove(eq.BagIndex);
                    _ctx.Log($"[MISSION][GEM-EQUIP] 已装备技能宝石 \"{eq.GemName}\" (技能栏行数 {rowsBefore}->{rowsAfter})");
                }
                else
                {
                    _ctx.Log($"[MISSION][GEM-EQUIP] 未能将 \"{eq.GemName}\" 嵌入技能面板，保留在背包避免误丢");
                }
            }

            // Re-read SkillsPanel (includes newly equipped skills!) and socket Cut Support Gems
            var remainingGems = bagByIdx.Values.ToList();
            openSnap = _ctx.Snap();
            curSkillsPanel = openSnap.ProgressionUi?.SkillsPanel;
            var rejectedSupports = GetRejectedSupportRowPairs(openSnap);
            supportPlan = CombatPrepPlanner.PlanSupportSocketing(profile, stage, curSkillsPanel, remainingGems, rejectedSupports);

            foreach (var spStep in supportPlan)
            {
                _ctx.CancellationToken.ThrowIfCancellationRequested();
                if (!bagByIdx.TryGetValue(spStep.BagIndex, out var bg)) continue;
                if (_ctx.Snap().PersistentInventory is { HasData: true } spPinv)
                {
                    int spCol = spStep.BagIndex % Math.Max(1, spPinv.BagWidth);
                    int spRow = spStep.BagIndex / Math.Max(1, spPinv.BagWidth);
                    var normSupName = spStep.SupportName.Trim().ToLowerInvariant();
                    var targets = new List<PlannedSupportCandidate>
                    {
                        new(spStep.TargetRowIndex, spStep.TargetSkillTitle, spStep.TargetSocketIndex, spStep.TargetSocketRect)
                    };
                    if (spStep.FallbackTargets is { Count: > 0 })
                        targets.AddRange(spStep.FallbackTargets);

                    foreach (var cand in targets)
                    {
                        _ctx.CancellationToken.ThrowIfCancellationRequested();
                        if (rejectedSupports.Contains((normSupName, cand.RowIndex)))
                            continue;
                        var res = _ctx.CreateUiOps().SocketSupportGemFromBag(spCol, spRow, cand.RowIndex.ToString(), keepPanelsOpen: true);
                        if (res.Ok)
                        {
                            supportsSocketed++;
                            ClearRejectedSupportRowPairs(openSnap);
                            bagByIdx.Remove(spStep.BagIndex);
                            _ctx.Log($"[MISSION][SUPPORT] 已嵌入辅助宝石 \"{spStep.SupportName}\" -> \"{cand.SkillTitle}\" ({res.ElapsedMs}ms)");
                            break;
                        }
                        if (string.Equals(res.Code, "support_rejected_returned", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(res.Code, "support_incompatible", StringComparison.OrdinalIgnoreCase))
                        {
                            rejectedSupports.Add((normSupName, cand.RowIndex));
                            _ctx.Log($"[MISSION][SUPPORT] 嵌入跳过: \"{spStep.SupportName}\" -> \"{cand.SkillTitle}\" code={res.Code}，尝试下一兼容技能");
                            continue;
                        }
                        _ctx.Log($"[MISSION][SUPPORT] 嵌入跳过: \"{spStep.SupportName}\" -> \"{cand.SkillTitle}\" code={res.Code} ({res.Detail})");
                        break;
                    }
                    continue;
                }
                if (!_ctx.EnsureInputReady($"mission.socket_support({spStep.SupportName})", needsMouse: true, allowModalOverlay: true))
                    break;

                var visibleSock = ScrollSkillsPanelUntilRectVisible(spPanel =>
                    spPanel?.Rows.FirstOrDefault(r => r.RowIndex == spStep.TargetRowIndex)?
                        .SupportSockets.FirstOrDefault(s => s.SocketIndex == spStep.TargetSocketIndex)?.Rect);
                if (visibleSock is not { IsValid: true } sockRect || sockRect.AbsY < 200f || sockRect.AbsY > 1260f)
                {
                    _ctx.Log($"[MISSION][SUPPORT] 技能 \"{spStep.TargetSkillTitle}\" 辅助孔滚动后仍不在可视区域，跳过避免误点");
                    continue;
                }

                var snapNow = _ctx.Snap();
                var skPanel = snapNow.ProgressionUi?.SkillsPanel;
                var ch = skPanel?.CanvasHeight ?? 1600f;
                var (tx, ty) = CanvasRectToScreenPixel(snapNow, sockRect, ch);

                _ctx.Log($"[MISSION][SUPPORT] {spStep.ReasonZh}");
                _ctx.EffectiveInput.MouseMove(bg.ScreenX, bg.ScreenY);
                _ctx.Sleep(30);
                _ctx.EffectiveInput.MouseClick(bg.ScreenX, bg.ScreenY, MouseButton.Left, 40, _ctx.CancellationToken);
                _ctx.Sleep(95);
                _ctx.EffectiveInput.MouseMove(tx, ty);
                _ctx.Sleep(30);
                _ctx.EffectiveInput.MouseClick(tx, ty, MouseButton.Left, 40, _ctx.CancellationToken);
                _ctx.Sleep(180);

                var bagAfter = Poe2ItemTextParser.Parse(TryCopyItemTextAt(bg.ScreenX, bg.ScreenY));
                var socketNowOccupied = _ctx.Snap().ProgressionUi?.SkillsPanel?.Rows
                    .FirstOrDefault(r => r.RowIndex == spStep.TargetRowIndex)?
                    .SupportSockets.FirstOrDefault(s => s.SocketIndex == spStep.TargetSocketIndex)?.IsOccupied == true;

                if (socketNowOccupied || bagAfter is null || !string.Equals(bagAfter.Name, bg.Parsed.Name, StringComparison.OrdinalIgnoreCase))
                {
                    supportsSocketed++;
                    bagByIdx.Remove(spStep.BagIndex);
                    _ctx.Log($"[MISSION][SUPPORT] 已嵌入辅助宝石 \"{spStep.SupportName}\" -> \"{spStep.TargetSkillTitle}\"");
                }
                else
                {
                    // Game rejected support (incompatible tags/cap) -> drop safely back in bag cell
                    _ctx.EffectiveInput.MouseClick(bg.ScreenX, bg.ScreenY, MouseButton.Left, 40, _ctx.CancellationToken);
                    _ctx.Sleep(110);
                    _ctx.Log($"[MISSION][SUPPORT] 辅助宝石 \"{spStep.SupportName}\" 与 \"{spStep.TargetSkillTitle}\" 不兼容或属性容量不足，已安全放回背包");
                }
            }
        }
        finally
        {
            if (openedSkills || openedInv)
                CloseCombatPrepPanelsCleanly();
        }
    }

    private bool _spiritMeleeReclaimCheckedOnce;

    private int TryAllocateUnusedSpiritClosedLoop(BuildProfile profile, BuildStage stage)
    {
        var sp0 = _ctx.Snap().ProgressionUi?.SkillsPanel;
        if (sp0 is null)
            return 0;

        var needsReclaimCheck = !_spiritMeleeReclaimCheckedOnce && sp0.SpiritMax >= 60;
        var hasKnownReclaim = sp0.Rows.Count > 0 && CombatPrepPlanner.PlanSpiritReclaimFromMelee(profile, stage, sp0).Count > 0;
        var hasSpiritBuffWork = sp0.Rows.Count > 0
            && CombatPrepPlanner.PlanSpiritBuffActivations(profile, stage, sp0, _ctx.Snap().CharacterMemory?.ActiveBuffs).Count > 0;
        var hasFreeSpirit = sp0.SpiritAvailable >= 20;
        var hasFreeItemMinion = sp0.Rows.Any(r => r.IsMinionRow && r.IsItemGranted && r.MinionCount < 2);
        if (!needsReclaimCheck && !hasKnownReclaim && !hasFreeSpirit && !hasSpiritBuffWork && !hasFreeItemMinion)
            return 0;

        var initialSpiritKey = $"{sp0.SpiritAvailable}:{sp0.SpiritMax}";
        if (!needsReclaimCheck && !hasKnownReclaim && !hasSpiritBuffWork && !hasFreeItemMinion
            && string.Equals(_lastSpiritExhaustedKey, initialSpiritKey, StringComparison.Ordinal))
            return 0;
        if (!needsReclaimCheck && !hasKnownReclaim && !hasSpiritBuffWork && sp0.Rows.Count > 0
            && CombatPrepPlanner.PlanSpiritAllocation(profile, stage, sp0).Count == 0)
            return 0;

        var openedSkills = false;
        int allocated = 0;
        try
        {
            if (_ctx.Snap().ProgressionUi?.IsSkillsPanelOpen != true)
            {
                _ctx.DismissBlockingModalIfOpen("mission.prepareCombat.pre_spirit");
                if (!TapUiKey(SkillsKeyVk, 50, "mission.prepareCombat.open_skills_spirit"))
                    return 0;
                openedSkills = true;
                var waitSk = _ctx.Clock.UtcNow.AddMilliseconds(900);
                while (_ctx.Clock.UtcNow < waitSk && _ctx.Snap().ProgressionUi?.IsSkillsPanelOpen != true)
                    _ctx.Sleep(80);
            }
            if (_ctx.Snap().ProgressionUi?.IsSkillsPanelOpen != true)
                return 0;

            _spiritMeleeReclaimCheckedOnce = true;

            // Phase 1: Reclaim ANY paid Spirit wasted on melee Skeletal Warriors (click '-' until free Sceptre baseline!)
            int reclaimClicks = 0;
            const int maxReclaimClicks = 8;
            var reclaimStoppedRows = new HashSet<int>();
            while (reclaimClicks < maxReclaimClicks)
            {
                _ctx.CancellationToken.ThrowIfCancellationRequested();
                var snap = _ctx.Snap();
                var sp = snap.ProgressionUi?.SkillsPanel;
                var reclaims = CombatPrepPlanner.PlanSpiritReclaimFromMelee(profile, stage, sp);
                var nextRec = reclaims.FirstOrDefault(r => !reclaimStoppedRows.Contains(r.RowIndex));
                if (nextRec is null || sp is null)
                    break;
                if (!_ctx.EnsureInputReady($"mission.spirit_minus({nextRec.SkillTitle})", needsMouse: true, allowModalOverlay: true))
                    break;

                var visibleMinus = ScrollSkillsPanelUntilRectVisible(spPanel =>
                    spPanel?.Rows.FirstOrDefault(r => r.RowIndex == nextRec.RowIndex)?.MinusButtonRect);
                if (visibleMinus is not { IsValid: true } minusRect || minusRect.AbsY < 200f || minusRect.AbsY > 1260f)
                {
                    reclaimStoppedRows.Add(nextRec.RowIndex);
                    continue;
                }
                snap = _ctx.Snap();
                sp = snap.ProgressionUi?.SkillsPanel ?? sp;
                var beforeCount = nextRec.CurrentCount;
                var beforeSpirit = sp.SpiritAvailable;
                var (mx, my) = CanvasRectToScreenPixel(snap, minusRect, sp.CanvasHeight);
                _ctx.Log($"[MISSION][SPIRIT] {nextRec.ReasonZh}");
                _ctx.EffectiveInput.MouseMove(mx, my);
                _ctx.Sleep(35);
                _ctx.EffectiveInput.MouseClick(mx, my, MouseButton.Left, 45, _ctx.CancellationToken);
                reclaimClicks++;

                var decreased = false;
                var waitUntil = _ctx.Clock.UtcNow.AddMilliseconds(450);
                while (_ctx.Clock.UtcNow < waitUntil)
                {
                    _ctx.Sleep(70);
                    var afterSp = _ctx.Snap().ProgressionUi?.SkillsPanel;
                    var afterRow = afterSp?.Rows.FirstOrDefault(r => r.RowIndex == nextRec.RowIndex);
                    if ((afterRow is not null && afterRow.MinionCount < beforeCount)
                        || (afterSp is not null && afterSp.SpiritAvailable > beforeSpirit))
                    {
                        var freedSpirit = (afterSp?.SpiritAvailable ?? beforeSpirit) - beforeSpirit;
                        if (freedSpirit <= 0 && afterRow is not null && afterRow.MinionCount < beforeCount)
                        {
                            // Decrementing yielded 0 Spirit -> hit 0-Spirit weapon-granted free minion floor!
                            // Stop reclaiming this row immediately and restore the free minion via '+'.
                            reclaimStoppedRows.Add(nextRec.RowIndex);
                            if (afterRow.PlusButtonRect is { IsValid: true } plusRect && afterSp is not null)
                            {
                                var (rx, ry) = CanvasRectToScreenPixel(snap, plusRect, afterSp.CanvasHeight);
                                _ctx.Log($"[MISSION][SPIRIT] 检测到 0 精魂免费召唤 \"{nextRec.SkillTitle}\" (释放精魂=0)，立即停止收回并点击 '+' 恢复！");
                                _ctx.EffectiveInput.MouseMove(rx, ry);
                                _ctx.Sleep(35);
                                _ctx.EffectiveInput.MouseClick(rx, ry, MouseButton.Left, 45, _ctx.CancellationToken);
                                _ctx.Sleep(120);
                            }
                            decreased = true;
                            break;
                        }
                        decreased = true;
                        _lastSpiritExhaustedKey = "";
                        _ctx.Log($"[MISSION][SPIRIT] 已收回近战召唤 \"{nextRec.SkillTitle}\" 数量 {beforeCount}->{afterRow?.MinionCount ?? beforeCount - 1} (释放精魂 {beforeSpirit}->{afterSp?.SpiritAvailable ?? beforeSpirit}/{afterSp?.SpiritMax ?? sp.SpiritMax})");
                        break;
                    }
                }
                if (!decreased)
                    reclaimStoppedRows.Add(nextRec.RowIndex);
            }

            // Phase 2: Allocate ALL available Spirit exclusively to ranged/core summons (Arsonist / Sniper / Spectre)!
            int totalClicks = 0;
            const int maxClicks = 8;
            var exhaustedRows = new HashSet<int>();

            while (totalClicks < maxClicks)
            {
                _ctx.CancellationToken.ThrowIfCancellationRequested();
                var snap = _ctx.Snap();
                var sp = snap.ProgressionUi?.SkillsPanel;
                var steps = CombatPrepPlanner.PlanSpiritAllocation(profile, stage, sp);
                var next = steps.FirstOrDefault(s => !exhaustedRows.Contains(s.RowIndex));
                if (next is null || sp is null)
                    break;

                if (!_ctx.EnsureInputReady($"mission.spirit_plus({next.SkillTitle})", needsMouse: true, allowModalOverlay: true))
                    break;

                var visiblePlus = ScrollSkillsPanelUntilRectVisible(spPanel =>
                    spPanel?.Rows.FirstOrDefault(r => r.RowIndex == next.RowIndex)?.PlusButtonRect);
                if (visiblePlus is not { IsValid: true } plusRect || plusRect.AbsY < 200f || plusRect.AbsY > 1260f)
                {
                    _ctx.Log($"[MISSION][SPIRIT] 召唤物 \"{next.SkillTitle}\" '+' 按钮滚动后仍不在可视区，标记跳过");
                    exhaustedRows.Add(next.RowIndex);
                    continue;
                }
                snap = _ctx.Snap();
                sp = snap.ProgressionUi?.SkillsPanel ?? sp;
                var beforeCount = next.CurrentCount;
                var beforeSpirit = sp.SpiritAvailable;
                var (px, py) = CanvasRectToScreenPixel(snap, plusRect, sp.CanvasHeight);

                _ctx.Log($"[MISSION][SPIRIT] {next.ReasonZh}");
                SendInputNative.ReleaseStuckModifiersIfNotHeldByBot();
                _ctx.EffectiveInput.MouseMove(px, py);
                _ctx.Sleep(30);
                _ctx.EffectiveInput.MouseClick(px, py, MouseButton.Left, 50, _ctx.CancellationToken);
                totalClicks++;

                var increased = false;
                var waitUntil = _ctx.Clock.UtcNow.AddMilliseconds(420);
                while (_ctx.Clock.UtcNow < waitUntil)
                {
                    _ctx.Sleep(70);
                    var afterSp = _ctx.Snap().ProgressionUi?.SkillsPanel;
                    var afterRow = afterSp?.Rows.FirstOrDefault(r => r.RowIndex == next.RowIndex);
                    if ((afterRow is not null && afterRow.MinionCount > beforeCount)
                        || (afterSp is not null && afterSp.SpiritAvailable < beforeSpirit))
                    {
                        increased = true;
                        allocated++;
                        _ctx.Log($"[MISSION][SPIRIT] 召唤物 \"{next.SkillTitle}\" 数量 {beforeCount}->{afterRow?.MinionCount ?? beforeCount + 1} (剩余精魂 {afterSp?.SpiritAvailable ?? 0}/{afterSp?.SpiritMax ?? sp.SpiritMax})");
                        break;
                    }
                }

                if (!increased)
                {
                    // Remaining Spirit is below this minion's unit cost; mark row exhausted and check cheaper rows
                    exhaustedRows.Add(next.RowIndex);
                }
            }

            var buffSnap = _ctx.Snap();
            var buffSp = buffSnap.ProgressionUi?.SkillsPanel;
            var buffSteps = CombatPrepPlanner.PlanSpiritBuffActivations(
                profile, stage, buffSp, buffSnap.CharacterMemory?.ActiveBuffs);
            foreach (var buff in buffSteps)
            {
                _ctx.CancellationToken.ThrowIfCancellationRequested();
                if (!_ctx.EnsureInputReady($"mission.spirit_buff({buff.SkillTitle})", needsMouse: true, allowModalOverlay: true))
                    break;
                var visibleIcon = ScrollSkillsPanelUntilRectVisible(spPanel =>
                    spPanel?.Rows.FirstOrDefault(r => r.RowIndex == buff.RowIndex)?.HeaderIconRect);
                if (visibleIcon is not { IsValid: true } iconRect || iconRect.AbsY < 200f || iconRect.AbsY > 1260f)
                    continue;
                var curSnap = _ctx.Snap();
                var curSp = curSnap.ProgressionUi?.SkillsPanel;
                if (curSp is null)
                    break;
                var beforeSpirit = curSp.SpiritAvailable;
                var (bx, by) = CanvasRectToScreenPixel(curSnap, iconRect, curSp.CanvasHeight);
                _ctx.Log($"[MISSION][SPIRIT] {buff.ReasonZh}");
                SendInputNative.ReleaseStuckModifiersIfNotHeldByBot();
                _ctx.EffectiveInput.MouseMove(bx, by);
                _ctx.Sleep(35);
                _ctx.EffectiveInput.MouseClick(bx, by, MouseButton.Right, 50, _ctx.CancellationToken);

                var waitBuffUntil = _ctx.Clock.UtcNow.AddMilliseconds(500);
                while (_ctx.Clock.UtcNow < waitBuffUntil)
                {
                    _ctx.Sleep(70);
                    var afterSnap = _ctx.Snap();
                    var afterSpirit = afterSnap.ProgressionUi?.SkillsPanel?.SpiritAvailable ?? beforeSpirit;
                    var hasActive = afterSnap.CharacterMemory?.ActiveBuffs.Any(b =>
                        b.Name.Contains(buff.BuffNameHint, StringComparison.OrdinalIgnoreCase)) == true;
                    if (hasActive || afterSpirit < beforeSpirit)
                    {
                        allocated++;
                        _ctx.Log($"[MISSION][SPIRIT] 已开启常驻精魂增益 \"{buff.SkillTitle}\" (剩余精魂 {afterSpirit}/{afterSnap.ProgressionUi?.SkillsPanel?.SpiritMax ?? curSp.SpiritMax})");
                        break;
                    }
                }
            }

            var finalSp = _ctx.Snap().ProgressionUi?.SkillsPanel;
            if (finalSp is { SpiritAvailable: >= 20 })
                _lastSpiritExhaustedKey = $"{finalSp.SpiritAvailable}:{finalSp.SpiritMax}";
        }
        finally
        {
            if (openedSkills)
                CloseCombatPrepPanelsCleanly();
        }
        return allocated;
    }

    private Poe2Live.UiRect? ScrollSkillsPanelUntilRectVisible(Func<Poe2Live.SkillsPanelUiInfo?, Poe2Live.UiRect?> resolveRect)
        => _ctx.CreateUiOps().ScrollSkillsPanelUntilRectVisible(resolveRect);

    private int TryBindSkillBarClosedLoop(BuildProfile profile, BuildStage stage, int charLevel)
    {
        var snap = _ctx.Snap();
        var prog = snap.ProgressionUi;
        if (prog?.SkillBar is not { Slots.Count: >= 4 })
            return 0;

        // TryBindSkillBarClosedLoop runs AFTER CloseCombatPrepPanelsCleanly() closed SkillsPanel (G),
        // so prog.SkillsPanel.Rows is empty unless we briefly peek G when free active slots exist!
        var skillsPanel = prog.SkillsPanel;
        var hasFreeActiveSlot = prog.SkillBar.Slots.Any(s =>
            !s.IsBound
            && (string.Equals(s.KeyName, "Q", StringComparison.OrdinalIgnoreCase)
                || string.Equals(s.KeyName, "W", StringComparison.OrdinalIgnoreCase)
                || string.Equals(s.KeyName, "E", StringComparison.OrdinalIgnoreCase)
                || string.Equals(s.KeyName, "R", StringComparison.OrdinalIgnoreCase)));
        var hasActorSkills = snap.CharacterMemory is { HasData: true, ActorSkills.Count: > 0 };
        if (!_ctx.DryRun && !hasActorSkills && (skillsPanel is null || skillsPanel.Rows.Count == 0) && hasFreeActiveSlot)
        {
            if (TapUiKey(SkillsKeyVk, 50, "mission.prepareCombat.peek_skills_for_bind"))
            {
                var waitSk = _ctx.Clock.UtcNow.AddMilliseconds(700);
                while (_ctx.Clock.UtcNow < waitSk && _ctx.Snap().ProgressionUi?.SkillsPanel?.IsOpen != true)
                    _ctx.Sleep(75);
                skillsPanel = _ctx.Snap().ProgressionUi?.SkillsPanel;
                CloseCombatPrepPanelsCleanly();
                snap = _ctx.Snap();
                prog = snap.ProgressionUi;
                if (prog?.SkillBar is not { Slots.Count: >= 4 })
                    return 0;
            }
        }

        var plan = CombatPrepPlanner.PlanSkillBarBindings(profile, stage, charLevel, skillsPanel, prog.SkillBar);
        if (plan.Count == 0)
            return 0;

        int bound = 0;
        var uiOps = _ctx.CreateUiOps();
        foreach (var step in plan)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            if (string.Equals(step.TargetKey, "LMB", StringComparison.OrdinalIgnoreCase))
                continue;
            _ctx.Log($"[MISSION][SKILLBAR] {step.ReasonZh}");
            var query = !string.IsNullOrWhiteSpace(step.DesiredSkillId) ? step.DesiredSkillId : step.DesiredSkillName;
            var res = uiOps.SwapSkillBarSlot(step.TargetKey, query, allowReplace: false, fallbackAnyUnbound: step.FallbackAnyUnboundGemSkill);
            if (res.Ok)
            {
                bound++;
                _ctx.Log($"[MISSION][SKILLBAR] {res.Detail} ({res.ElapsedMs}ms)");
            }
            else if (string.Equals(res.Code, "input_not_ready", StringComparison.Ordinal))
            {
                break;
            }
        }

        return bound;
    }

    private void PasteTextIntoFocusedInput(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        _ctx.Runtime.SetClipboardText(text);
        var useNativeCtrl = UseNativeModifierKeys();
        if (useNativeCtrl) SendInputNative.KeyDown(LeftControlVk);
        else _ctx.EffectiveInput.KeyDown(LeftControlVk);
        try
        {
            _ctx.Sleep(25);
            if (useNativeCtrl) SendInputNative.Tap(KeyA, 25, _ctx.CancellationToken);
            else _ctx.EffectiveInput.Tap(KeyA, 25, _ctx.CancellationToken);
            _ctx.Sleep(30);
            if (useNativeCtrl) SendInputNative.Tap(PasteKeyVk, 25, _ctx.CancellationToken);
            else _ctx.EffectiveInput.Tap(PasteKeyVk, 25, _ctx.CancellationToken);
            _ctx.Sleep(35);
        }
        finally
        {
            if (useNativeCtrl) SendInputNative.KeyUp(LeftControlVk);
            else _ctx.EffectiveInput.KeyUp(LeftControlVk);
        }
    }

    private ScriptEntity? FindNearbyTargetablePortal(double maxDist)
        => _world.findPortals().FirstOrDefault(p => p.targetable && p.dist <= maxDist);

    private bool IsVendorOrInventoryOpen()
        => _ctx.Snap().InventoryUi is { IsVendorWindowOpen: true } or { IsInventoryOpen: true };

    /// <summary>
    /// Fallback sell-target builder when Ctrl+C item text scanning fails.
    /// Intentionally returns an empty list: <see cref="Poe2Live.InventorySlotItem.Text"/> only carries stack
    /// counts (empty for Uniques, single-stack Mirror/Divine/Chaos/Exalted orbs, and Gems), so blind column
    /// sweeping (cols 2..11 or 4..11) is strictly forbidden to prevent ever selling high-value items.
    /// </summary>
    internal static List<(int ScreenX, int ScreenY)> BuildSellClickTargets(ScriptGameSnapshot snap, Poe2Live.InventoryUiInfo inv)
    {
        _ = snap;
        _ = inv;
        return new List<(int ScreenX, int ScreenY)>();
    }

    public object allocatePassives(IDictionary<string, object?>? opts = null)
        => _build.autoAllocatePassives(opts);

    /// <summary>
    /// Dedicated declarative action: detects whether the character has any unspent passive skill
    /// points (or pending unconfirmed changes) from live memory UI, logs the recommended passive
    /// progression plan from the active BuildProfile, and allocates available points in closed-loop
    /// fashion (2D viewport pan -> hover tooltip verify -> click -> unconfirmed +1 verify -> Apply).
    /// Returns <c>ok = true</c> with <c>hadUnspent = false</c> when 0 points are available.
    /// </summary>
    public object checkAndAllocatePassives(IDictionary<string, object?>? opts = null)
    {
        _ctx.SetStep("[Mission] 检测可用天赋并按推荐加点");
        var beforeSnap = _ctx.Snap();
        var beforeUi = beforeSnap.ProgressionUi ?? Poe2Live.ProgressionUiInfo.Empty;
        var unspentBefore = beforeUi.UnspentPassivePoints;
        var unconfirmedBefore = beforeUi.UnconfirmedPassiveChanges;
        var hadUnspent = beforeUi.HasUnspentPassiveIndicator || unspentBefore > 0 || unconfirmedBefore > 0;
        var recommendedNext = _build.getNextPassives(5);

        if (!hadUnspent)
        {
            _ctx.Log("[MISSION][PASSIVES] 当前无可用天赋点，跳过加点");
            return new
            {
                ok = true,
                hadUnspent = false,
                unspentBefore = 0,
                unspentAfter = 0,
                allocatedCount = 0,
                allocatedNodes = Array.Empty<string>(),
                applied = false,
                recommendedNext,
                reason = "no_unspent_points",
            };
        }

        _ctx.Log($"[MISSION][PASSIVES] 检测到可用天赋点: unspent={unspentBefore}, unconfirmed={unconfirmedBefore}，按推荐路线自动加点");
        var merged = opts is not null
            ? new Dictionary<string, object?>(opts, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (!merged.ContainsKey("maxPointsPerPass"))
            merged["maxPointsPerPass"] = Math.Clamp(Math.Max(1, unspentBefore), 1, 20);
        if (!merged.ContainsKey("autoClickNodes"))
            merged["autoClickNodes"] = true;
        if (!merged.ContainsKey("clickApplyIfUnconfirmed"))
            merged["clickApplyIfUnconfirmed"] = true;
        if (!merged.ContainsKey("autoCloseAfterHighlight"))
            merged["autoCloseAfterHighlight"] = true;

        var res = _build.autoAllocatePassives(merged);
        var afterUi = _ctx.Snap().ProgressionUi ?? Poe2Live.ProgressionUiInfo.Empty;
        var ok = ReadBoolProp(res, "ok");
        var applied = ReadBoolProp(res, "applied") || (afterUi.UnspentPassivePoints < unspentBefore && afterUi.UnconfirmedPassiveChanges == 0);
        var allocatedCount = ReadIntProp(res, "allocatedCount");
        if (allocatedCount == 0 && unspentBefore > afterUi.UnspentPassivePoints)
            allocatedCount = unspentBefore - afterUi.UnspentPassivePoints;
        var allocatedNodes = res?.GetType().GetProperty("allocatedNodes")?.GetValue(res) as string[] ?? Array.Empty<string>();
        var reason = ReadStringProp(res, "reason");

        return new
        {
            ok,
            hadUnspent = true,
            unspentBefore,
            unspentAfter = afterUi.UnspentPassivePoints,
            allocatedCount,
            allocatedNodes,
            applied,
            recommendedNext,
            reason = string.IsNullOrEmpty(reason) ? (ok ? "allocated" : "failed") : reason,
            detail = res,
        };
    }

    /// <summary>
    /// Declarative mission runner: reconciles a list of high-level step specs
    /// (<c>{ zone?, action: "KillBoss"|"NavTo"|"TalkTo"|"Interact"|"EnterZone"|"Loot"|"Passives", target?, milestone?, ... }</c>)
    /// in order, skipping completed milestones and handling town passive allocation automatically.
    /// </summary>
    public object run(object stepsObj, IDictionary<string, object?>? opts = null)
    {
        var steps = ExtractStepList(stepsObj);
        if (steps.Count == 0)
            return new { ok = false, executed = 0, completed = 0, reason = "empty_mission" };

        var maxPasses = ScriptHostContext.OptInt(opts, "maxPasses", _ctx.DryRun ? 1 : 200);
        var autoPassivesInTown = ScriptHostContext.OptBool(opts, "autoPassivesInTown", true);
        var enforcePrereqs = ScriptHostContext.OptBool(opts, "enforcePrerequisites",
            !ScriptHostContext.OptBool(opts, "allowSkipPrereqZones", false));
        var executed = 0;
        var completed = 0;
        var lastFailedKey = "";
        var consecutiveStepFails = 0;
        var backtrackFailures = 0;

        for (int pass = 0; pass < maxPasses && _ctx.IsRunning(); pass++)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            if (!_ctx.Snap().InGame && !_ctx.DryRun)
            {
                if (!WaitInGameOrAutoLogin("RunMission", allowWaitWhenNoAutoLogin: true))
                {
                    _ctx.Sleep(1000);
                    continue;
                }
            }
            EnsureAliveAndCleanModal("RunMission");

            var areaCode = _game.areaCode();
            var passSnap = _ctx.Snap();
            SyncCompletedMilestonesFromMemory(passSnap);
            _build.SyncLiveSkillBarRotationIfChanged();
            TryUsePermanentConsumablesIfSafe($"RunMission:{areaCode}");
            var (_, runProg) = ResolveAutomationPolicies();
            if (autoPassivesInTown && ((runProg.AutoAllocatePassives && _build.hasUnspentPassives()) || HasLightweightCombatPrepNeed()))
            {
                TryAllocatePassivesIfSafe($"RunMission:{areaCode}");
            }

            if (!_ctx.DryRun && !_player.isDead() && _world.findBosses(140.0).Length == 0)
            {
                var tpSnap = _ctx.Snap();
                var tpPlan = CampaignProgressReconciler.PlanWaypointTeleport(
                    areaCode,
                    CollectCompletedMilestoneSet(steps),
                    BuildMissionStepSpecs(steps),
                    tpSnap.WorldMap);
                if (tpPlan.ShouldTeleport && !IsWaypointTeleportOnCooldown(tpSnap.AreaHash, tpPlan.DestinationAreaCode))
                {
                    _ctx.Log($"[MISSION][WAYPOINT-TP] 目标任务位于 [{tpPlan.TargetObjectiveZone}] ({tpPlan.TargetMilestone})，使用已解锁地图传送点直传 [{areaCode}] ({tpPlan.CurrentHops}跳) -> [{tpPlan.DestinationAreaCode}] {tpPlan.DestinationAreaName} ({tpPlan.DestinationHops}跳)");
                    if (TryTeleportViaWaypoint(tpPlan.DestinationAreaCode, combatRadius: 42.0))
                    {
                        executed++;
                        completed++;
                        lastFailedKey = "";
                        consecutiveStepFails = 0;
                        backtrackFailures = 0;
                        _ctx.Sleep(250);
                        continue;
                    }
                }
            }

            var didStep = false;
            for (int i = 0; i < steps.Count && _ctx.IsRunning(); i++)
            {
                var step = steps[i];
                var milestone = ScriptHostContext.OptString(step, "milestone", "");
                if (IsMilestoneDone(milestone))
                    continue;
                var skipIf = ScriptHostContext.OptString(step, "skipIf", "");
                if (!string.IsNullOrWhiteSpace(skipIf) && IsAnyMilestoneDone(skipIf))
                    continue;
                var requireMs = ScriptHostContext.OptString(step, "require", "");
                if (!string.IsNullOrWhiteSpace(requireMs) && !AreAllMilestonesDone(requireMs))
                    continue;

                var zoneFilter = ScriptHostContext.OptString(step, "zone", "");
                if (!string.IsNullOrWhiteSpace(zoneFilter)
                    && !HtnMissionPlanner.ZoneMatches(areaCode, zoneFilter))
                    continue;

                // Strict prerequisite guard: never silently skip an unfinished earlier-zone required milestone
                // (e.g. G1_2 Beira when starting in G1_4/G1_5, or G1_town Renly spike-forging after a1_rust_king).
                var action = ScriptHostContext.OptString(step, "action", "");
                var isTownPortalAction = action.Equals("sellintown", StringComparison.OrdinalIgnoreCase)
                    || action.Equals("sell", StringComparison.OrdinalIgnoreCase);
                if (enforcePrereqs && !isTownPortalAction && !string.IsNullOrWhiteSpace(zoneFilter)
                    && TryFindMissingEarlierMilestone(steps, i, areaCode, out var prereqZone, out var prereqMilestone, out var prereqAction, out var prereqTarget))
                {
                    _ctx.Log($"[MISSION][PREREQ] 当前位于 [{areaCode}]，但前置区域 [{prereqZone}] 的必做里程碑 \"{prereqMilestone}\" ({prereqAction}:{prereqTarget}) 尚未完成，禁止跳过！");
                    if (!_ctx.DryRun
                        && _ctx.Snap().WorldMap is { HasData: true } prereqWm
                        && prereqWm.IsWaypointUnlocked(prereqZone)
                        && !IsWaypointTeleportOnCooldown(_ctx.Snap().AreaHash, prereqZone))
                    {
                        _ctx.Log($"[MISSION][PREREQ] 前置区域 [{prereqZone}] 传送点已解锁，直接通过地图传送前往完成 \"{prereqMilestone}\"");
                        if (TryTeleportViaWaypoint(prereqZone, combatRadius: 42.0))
                        {
                            executed++;
                            backtrackFailures = 0;
                            didStep = true;
                            break;
                        }
                    }
                    if (!_ctx.DryRun && prereqZone.Contains("town", StringComparison.OrdinalIgnoreCase) && !areaCode.Contains("town", StringComparison.OrdinalIgnoreCase))
                    {
                        _ctx.Log($"[MISSION][PREREQ] 前置目标位于城镇 [{prereqZone}]，直接开启回城传送门返回城镇完成 \"{prereqMilestone}\"");
                        var townRes = sellInTown(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["returnToField"] = false,
                        });
                        executed++;
                        if (!string.Equals(_game.areaCode(), areaCode, StringComparison.OrdinalIgnoreCase))
                        {
                            backtrackFailures = 0;
                            didStep = true;
                            break;
                        }
                        backtrackFailures++;
                        if (backtrackFailures < 2)
                        {
                            didStep = true;
                            break;
                        }
                    }
                    if (!_ctx.DryRun && backtrackFailures < 2 && TryResolveBacktrackPattern(steps, areaCode, prereqZone, out var backPat, out var backLandmark))
                    {
                        var lmDesc = string.IsNullOrWhiteSpace(backLandmark) ? "" : $", landmark=\"{backLandmark}\"";
                        _ctx.Log($"[MISSION][PREREQ] 自动折返前置区域: [{areaCode}] -> EnterZone(\"{backPat}\"{lmDesc}) (目标前置: {prereqZone}:{prereqMilestone})");
                        Dictionary<string, object?>? btOpts = string.IsNullOrWhiteSpace(backLandmark)
                            ? null
                            : new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["landmark"] = backLandmark };
                        var btRes = enterZone(backPat, btOpts);
                        executed++;
                        if (ReadBoolProp(btRes, "zoneChanged") || !string.Equals(_game.areaCode(), areaCode, StringComparison.OrdinalIgnoreCase))
                        {
                            backtrackFailures = 0;
                            didStep = true;
                            break;
                        }
                        backtrackFailures++;
                        if (backtrackFailures < 2)
                        {
                            didStep = true;
                            break;
                        }
                    }

                    _ctx.Log($"[MISSION][PREREQ] 无法自动折返至 [{prereqZone}] 完成 \"{prereqMilestone}\"，终止任务防止漏掉任务/首领");
                    return new
                    {
                        ok = false,
                        executed,
                        completed,
                        reason = $"missing_prerequisite:{prereqZone}:{prereqMilestone}",
                        missingZone = prereqZone,
                        missingMilestone = prereqMilestone,
                    };
                }

                if (action.Equals("passives", StringComparison.OrdinalIgnoreCase)
                    || action.Equals("allocatepassives", StringComparison.OrdinalIgnoreCase)
                    || action.Equals("checkandallocatepassives", StringComparison.OrdinalIgnoreCase)
                    || action.Equals("autopassives", StringComparison.OrdinalIgnoreCase))
                {
                    if (!ShouldAttemptPassivesNow())
                        continue;
                }
                var target = step.TryGetValue("target", out var tv) ? tv : null;
                var targetStr = target?.ToString() ?? "";
                var stepBeforeSnap = _ctx.Snap();
                var stepBeforePos = stepBeforeSnap.PlayerGrid;
                var stepBeforeExplored = stepBeforeSnap.ExploredCount;
                var stepBeforeLevel = _player.level();

                object stepRes = action.ToLowerInvariant() switch
                {
                    "killboss" => killBoss(targetStr, step),
                    "navto" => navTo(target ?? targetStr, step),
                    "talkto" => talkTo(targetStr, step),
                    "interact" => interact(targetStr, step),
                    "enterzone" => enterZone(targetStr, step),
                    "loot" or "lootnearby" => lootNearby(step),
                    "sell" or "sellintown" => sellInTown(step),
                    "preparecombat" or "prepcombat" or "prep" => prepareCombat(step),
                    "passives" or "allocatepassives" or "checkandallocatepassives" or "autopassives" => TryRunPassivesOncePerState(step),
                    _ => new { ok = false, reason = $"unknown_action:{action}" },
                };

                executed++;
                didStep = true;
                var stepOk = ReadBoolProp(stepRes, "ok");
                var stepReason = ReadStringProp(stepRes, "reason");
                _ctx.Log($"[MISSION] [{areaCode}] {action}({targetStr}) -> ok={stepOk} reason={stepReason}");
                if (stepOk)
                {
                    completed++;
                    lastFailedKey = "";
                    consecutiveStepFails = 0;
                    if (!_ctx.DryRun && _player.level() > stepBeforeLevel)
                        TryRefreshVendorsOnLevelUp(returnToField: true, caller: "RunMission.level_up");
                }
                else if (!_ctx.DryRun)
                {
                    var stepAfterSnap = _ctx.Snap();
                    var movedDist = (stepAfterSnap.PlayerGrid - stepBeforePos).Length();
                    var exploredDelta = stepAfterSnap.ExploredCount - stepBeforeExplored;
                    var leveledUp = _player.level() > stepBeforeLevel;
                    if (stepReason == "redirected_to_town")
                    {
                        consecutiveStepFails = 0;
                        lastFailedKey = "";
                        _ctx.Log($"[MISSION] 步骤 [{areaCode}] {action}({targetStr}) 途中回城清包且未自动返图，不计入失败次数，下一轮从主城自动重返");
                    }
                    else if (stepReason == "timeout" && (movedDist >= 40f || exploredDelta >= 80 || leveledUp))
                    {
                        consecutiveStepFails = 0;
                        lastFailedKey = "";
                        _ctx.Log($"[MISSION] 步骤 [{areaCode}] {action}({targetStr}) 本轮超时但仍有实质推进 (位移={movedDist:F0}格, 探索+{exploredDelta}, 升级={leveledUp})，继续执行");
                    }
                    else
                    {
                        var failKey = $"{areaCode}:{i}:{action}:{targetStr}";
                        consecutiveStepFails = string.Equals(lastFailedKey, failKey, StringComparison.Ordinal)
                            ? consecutiveStepFails + 1
                            : 1;
                        lastFailedKey = failKey;
                        var maxAllowedFails = (action.Equals("killboss", StringComparison.OrdinalIgnoreCase) && stepReason == "player_died") ? 8 : 3;
                        if (action.Equals("killboss", StringComparison.OrdinalIgnoreCase)
                            && stepReason == "player_died"
                            && (consecutiveStepFails == 2 || consecutiveStepFails == 5)
                            && !areaCode.Contains("town", StringComparison.OrdinalIgnoreCase))
                        {
                            // Auto town power-up after repeated Boss deaths: resurrect safely, then portal to town
                            // to sell clutter, buy class-matching weapons/upgrades, engrave uncut gems & sync skills!
                            EnsureAliveAndCleanModal("RunMission.PostBossDeathPowerUp");
                            if (!_player.isDead() && _ctx.Snap().InGame)
                            {
                                _ctx.Log($"[MISSION][POWER-UP] 首领战连续阵亡 {consecutiveStepFails} 次，自动回城整理背包/选购本职业武器/铭刻技能辅助宝石后再战");
                                if (!TryRefreshVendorsOnLevelUp(returnToField: true, caller: "RunMission.PostBossDeathPowerUp", force: true))
                                {
                                    sellInTown(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                                    {
                                        ["returnToField"] = true,
                                        ["buyUpgrades"] = true,
                                        ["prepareCombat"] = true,
                                    });
                                }
                            }
                        }
                        if (consecutiveStepFails >= maxAllowedFails)
                        {
                            _ctx.Log($"[MISSION] 步骤 [{areaCode}] {action}({targetStr}) 连续失败 {consecutiveStepFails} 次 (reason={stepReason})，终止任务避免静默空转");
                            return new
                            {
                                ok = false,
                                executed,
                                completed,
                                reason = $"step_failed:{action}:{stepReason}",
                                failedAction = action,
                                failedTarget = targetStr,
                            };
                        }
                    }
                }

                if (_ctx.DryRun)
                    return new { ok = true, executed, completed, reason = "dry_run_preview" };

                break; // Re-evaluate current zone & milestones cleanly on next reconciliation pass
            }

            if (!didStep)
                break;

            _ctx.Sleep(150);
        }

        return new { ok = true, executed, completed, reason = "mission_finished" };
    }

    private static IDictionary<string, object?> BuildEntityFilter(string pattern, string category, bool? targetable)
    {
        var dict = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["pattern"] = pattern,
        };
        if (!string.IsNullOrEmpty(category))
            dict["category"] = category;
        if (targetable.HasValue)
            dict["targetable"] = targetable.Value;
        return dict;
    }

    private string BuildPassivesAttemptKey()
    {
        var s = _ctx.Snap();
        var unspent = s.ProgressionUi?.UnspentPassivePoints ?? 0;
        return $"{s.AreaHash}:{_player.level()}:{unspent}";
    }

    private bool ShouldAttemptPassivesNow()
    {
        if (!_build.hasUnspentPassives())
            return false;
        return !string.Equals(_lastPassivesAttemptKey, BuildPassivesAttemptKey(), StringComparison.Ordinal);
    }

    private object TryRunPassivesOncePerState(IDictionary<string, object?>? opts = null)
    {
        var key = BuildPassivesAttemptKey();
        if (string.Equals(_lastPassivesAttemptKey, key, StringComparison.Ordinal))
            return new { ok = true, skipped = true, reason = "passives_already_attempted_for_state" };
        _lastPassivesAttemptKey = key;
        return checkAndAllocatePassives(opts);
    }

    /// <summary>
    /// En-route mission opportunity handler: automatically picks up safe ground loot after combat/along
    /// the path and interacts with nearby field quest/POI objects (e.g. PrisonerCartDoor caravan door,
    /// quest chests, shrines, and spawned field quest NPCs) without blocking town steps or looping.
    /// </summary>
    internal bool TryEnRouteLootAndInteract(
        string caller,
        bool autoLoot,
        bool autoInteractPoi,
        double combatRadius,
        bool forceLoot,
        double poiMaxDist = 48.0)
    {
        var s = _ctx.Snap();
        if (!s.InGame || _player.isDead() || _world.inHazard())
            return false;

        if (s.AreaHash != _enRouteAreaHash)
        {
            _enRouteAreaHash = s.AreaHash;
            _enRouteInteractedIds.Clear();
            _attemptedConsumableAddrs.Clear();
            _enRoutePoiCooldowns.Clear();
            _activatedCheckpoints.Clear();
            _activatedWaypoints.Clear();
            _visitedBossCheckpoints.Clear();
            _lastEnRouteLootUtc = DateTime.MinValue;
        }

        var inTown = (s.AreaCode ?? "").Contains("town", StringComparison.OrdinalIgnoreCase);
        if (inTown)
            return false;

        var (autoPolicy, _) = ResolveAutomationPolicies();
        var didAction = false;

        if (autoPolicy.AutoLootEnabled)
        {
            var now = _ctx.Clock.UtcNow;
            if (forceLoot || (now - _lastEnRouteLootUtc).TotalMilliseconds >= 1200.0)
            {
                _lastEnRouteLootUtc = now;
                if (_world.findMonsters(20.0).Length == 0)
                {
                    var findOpts = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["maxDist"] = autoLoot ? 48.0 : 60.0,
                        ["onlyPickupable"] = true,
                        ["gold"] = autoLoot && autoPolicy.LootGold,
                        ["currency"] = autoPolicy.LootCurrency,
                        ["gems"] = autoPolicy.LootGems,
                        ["equipment"] = autoLoot && autoPolicy.LootEquipment,
                        ["flasks"] = autoLoot && autoPolicy.LootFlasks,
                        ["questItems"] = autoPolicy.LootQuestItems,
                        ["whitelist"] = autoPolicy.LootWhitelist,
                        ["blacklist"] = autoPolicy.LootBlacklist,
                    };
                    var items = _loot.findGroundItems(findOpts);
                    if (items.Length > 0)
                    {
                        var lr = _loot.pickupNearby(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["maxDist"] = autoLoot ? 48.0 : 60.0,
                            ["maxItems"] = 6,
                            ["dangerRadius"] = 20.0,
                            ["timeoutMs"] = 5500,
                            ["gold"] = autoLoot && autoPolicy.LootGold,
                            ["currency"] = autoPolicy.LootCurrency,
                            ["gems"] = autoPolicy.LootGems,
                            ["equipment"] = autoLoot && autoPolicy.LootEquipment,
                            ["flasks"] = autoLoot && autoPolicy.LootFlasks,
                            ["questItems"] = autoPolicy.LootQuestItems,
                            ["whitelist"] = autoPolicy.LootWhitelist,
                            ["blacklist"] = autoPolicy.LootBlacklist,
                        });
                        if (ReadIntProp(lr, "picked") > 0)
                        {
                            didAction = true;
                            if (TryUsePermanentConsumablesIfSafe($"{caller}.post_loot") > 0)
                                didAction = true;
                        }
                    }
                }
            }
        }

        if (autoLoot && autoPolicy.AutoTownOnFullBag)
        {

            // 1.5) Full-Bag Auto-Sell in Town: when backpack is full, TP to town, vendor bulky gear, and return!
            //      Never interrupt an active Boss approach/fight (boss within 140 cells), and apply 5-minute backoff if
            //      a town trip freed 0 slots so the character can NEVER enter an infinite town-portal loop!
            if (!_ctx.DryRun
                && _loot.isInventoryFull()
                && _ctx.Clock.UtcNow >= _autoSellBlockedUntilUtc
                && (_ctx.Clock.UtcNow - _lastAutoSellUtc).TotalSeconds >= 45.0
                && _world.findBosses(140.0).Length == 0
                && VerifyBackpackActuallyFullBeforePortal(caller))
            {
                _lastAutoSellUtc = _ctx.Clock.UtcNow;
                _ctx.Log($"[MISSION][SELL] 沿途检测到背包已满 ({caller})，自动回城出售装备并继续任务");
                var sellRes = sellInTown(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["combatRadius"] = combatRadius,
                    ["returnToField"] = true,
                });
                var soldCnt = ReadIntProp(sellRes, "sold");
                var stashCnt = ReadIntProp(sellRes, "stashed");
                var eqCnt = ReadIntProp(sellRes, "equipped");
                var consCnt = ReadIntProp(sellRes, "consumed");
                var sellReason = ReadStringProp(sellRes, "reason");
                if (sellReason is "portal_spawn_failed" or "portal_enter_failed" or "vendor_open_failed" or "waypoint_fallback_failed" or "act_town_locked_no_nearby_waypoint")
                {
                    var curArea = _ctx.Snap().AreaCode ?? "";
                    var actTown = ResolveActTownAreaCode(curArea);
                    var actTownLocked = !string.IsNullOrEmpty(actTown)
                        && _ctx.Snap().WorldMap is { HasData: true } wmBackoff
                        && !wmBackoff.IsWaypointUnlocked(actTown);
                    var backoffSec = sellReason == "vendor_open_failed"
                        ? 60
                        : (actTownLocked ? 180 : 90);
                    _autoSellBlockedUntilUtc = _ctx.Clock.UtcNow.AddSeconds(backoffSec);
                    _ctx.Log($"[MISSION][SELL] 本次回城未完成 ({sellReason}, area={curArea})，{backoffSec}s 内暂停自动回城防止循环阻断");
                }
                else if (soldCnt == 0 && stashCnt == 0 && eqCnt == 0 && consCnt == 0 && _loot.isInventoryFull())
                {
                    _autoSellBlockedUntilUtc = _ctx.Clock.UtcNow.AddSeconds(300);
                    _ctx.Log("[MISSION][SELL] 本次回城未释放背包空间（可能均为受保护物品），5 分钟内暂停自动回城防止死循环");
                }
                if (ReadBoolProp(sellRes, "ok"))
                    didAction = true;
                if ((_ctx.Snap().AreaCode ?? "").Contains("town", StringComparison.OrdinalIgnoreCase))
                    return didAction;
            }
        }

        // 1.8) En-route Checkpoint (proximity-only, NEVER click) & Waypoint (one-shot click + modal dismiss) activation
        if (autoInteractPoi && TryActivateNearbyCheckpointsAndWaypoints(_ctx.Snap(), combatRadius))
            didAction = true;

        // 2) En-route Quest/POI Interactables (e.g. PrisonerCartDoor caravan door, quest chests, spawned quest NPCs)
        if (autoInteractPoi)
        {
            var nowPoi = _ctx.Clock.UtcNow;
            HashSet<uint> skipIds = _enRouteInteractedIds;
            if (_enRoutePoiCooldowns.Count > 0)
            {
                skipIds = new HashSet<uint>(_enRouteInteractedIds);
                foreach (var kv in _enRoutePoiCooldowns)
                {
                    if (kv.Value.CooldownUntilUtc > nowPoi)
                        skipIds.Add(kv.Key);
                }
            }
            var poi = FindNearbyQuestInteractable(_ctx.Snap(), skipIds, maxDist: poiMaxDist, includeCommonChests: autoPolicy.AutoOpenChests);
            if (poi is { } maybeSkipPoi
                && ((IsMilestoneDone("a1_hooded_freed")
                        && (maybeSkipPoi.Metadata?.Contains("NailStake", StringComparison.OrdinalIgnoreCase) == true
                            || maybeSkipPoi.Metadata?.Contains("TreeOfSouls", StringComparison.OrdinalIgnoreCase) == true))
                    || (IsMilestoneDone("a2_outskirts_zarka")
                        && maybeSkipPoi.Metadata?.Contains("MarakethVastiriOutskirts", StringComparison.OrdinalIgnoreCase) == true)
                    || (!IsMilestoneDone("a2_azarian")
                        && maybeSkipPoi.Metadata?.Contains("WaterGoddess_Fire", StringComparison.OrdinalIgnoreCase) == true)))
            {
                _enRouteInteractedIds.Add(maybeSkipPoi.Id);
                poi = null;
            }
            if (poi is { } target)
            {
                // Clear nearby hostiles before stopping to open a caravan / quest object
                if (combatRadius > 0 && _world.findMonsters(26.0).Length > 0)
                {
                    _combat.clearNearby(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["radius"] = Math.Min(combatRadius, 36.0),
                        ["timeoutMs"] = 8000,
                        ["caller"] = $"{caller}.poi_clear",
                    });
                }

                var shortName = ScriptHostContext.ShortName(target.Metadata);
                _ctx.Log($"[MISSION][POI] 沿途发现任务/POI物件 {shortName} (#{target.Id}, cat={target.Category}, d={(target.Grid - _ctx.Snap().PlayerGrid).Length():F1})，自动交互");

                // Pre-clear wild packs around Boss/wave trigger objects (e.g. G1_5 QuestChestBase Obelisk, Altar, Ritual)
                // BEFORE clicking them, so wild SnakeFlowerMan / RisenArbalest packs never join the Boss fight!
                var isSummonTriggerPoi = shortName.Contains("QuestChest", StringComparison.OrdinalIgnoreCase)
                    || shortName.Contains("Obelisk", StringComparison.OrdinalIgnoreCase)
                    || shortName.Contains("Altar", StringComparison.OrdinalIgnoreCase)
                    || shortName.Contains("Ritual", StringComparison.OrdinalIgnoreCase)
                    || shortName.Contains("Memorial", StringComparison.OrdinalIgnoreCase);
                if (isSummonTriggerPoi && !_ctx.DryRun && combatRadius > 0)
                {
                    var distToPoi = (target.Grid - _ctx.Snap().PlayerGrid).Length();
                    if (distToPoi > 30f)
                    {
                        _nav.MoveToAlongPlannedRoute(target.Grid.X, target.Grid.Y, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["arriveDist"] = 26.0,
                            ["combatRadius"] = Math.Max(combatRadius, 48.0),
                            ["timeoutMs"] = 18_000,
                            ["label"] = $"PreClearApproach:{shortName}",
                        },
                        shouldAbortEarly: null,
                        onAfterCombat: null,
                        onEnRouteTick: null);
                    }
                    if (_world.findMonsters(62.0).Length > 0)
                    {
                        _ctx.Log($"[MISSION][POI] 点击触发物件 {shortName} 前先清空 62 格内野生小怪，避免 Boss 战混战");
                        _combat.clearNearby(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["radius"] = 62.0,
                            ["timeoutMs"] = 22_000,
                            ["caller"] = $"mission.poi.pre_clear:{shortName}",
                        });
                    }
                }

                var filter = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["id"] = (int)target.Id };
                _nav.interact(filter, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["arriveDist"] = 14.0,
                    ["expectZoneChange"] = false,
                    ["combatRadius"] = Math.Min(combatRadius, 30.0),
                    ["timeoutMs"] = 14_000,
                });

                if (_ctx.DryRun)
                {
                    _enRouteInteractedIds.Add(target.Id);
                }
                else
                {
                    _ctx.Sleep(240);
                    if (_player.isDead() || _ui.isResurrectOpen())
                        return didAction;
                    var afterEnt = _world.findNearest(filter);
                    if (!_ui.isDialogOpen() && afterEnt is not null && afterEnt.dist <= 28.0 && afterEnt.targetable && !afterEnt.opened && !afterEnt.iconComplete)
                    {
                        _nav.interact(filter, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["arriveDist"] = 10.0,
                            ["expectZoneChange"] = false,
                            ["retries"] = 2,
                            ["timeoutMs"] = 9000,
                        });
                        _ctx.Sleep(240);
                        afterEnt = _world.findNearest(filter);
                    }

                    var stillPending = afterEnt is not null && afterEnt.targetable && !afterEnt.opened && !afterEnt.iconComplete
                        && !_ui.isDialogOpen() && _world.findBosses(140.0).Length == 0;
                    if (!stillPending)
                    {
                        _enRouteInteractedIds.Add(target.Id);
                        _enRoutePoiCooldowns.Remove(target.Id);
                    }
                    else
                    {
                        _enRoutePoiCooldowns.TryGetValue(target.Id, out var prevAttempts);
                        var targetKind = POE2Radar.Core.Agent.PerceptionProjection.ClassifyInteractable(target, s.AreaCode, out _);
                        var isCommonChest = targetKind == POE2Radar.Core.Agent.InteractableKind.CommonChest;
                        var wasClose = afterEnt!.dist <= 22.0;
                        var nextClose = prevAttempts.CloseAttempts + (wasClose ? 1 : 0);
                        var nextTotal = prevAttempts.TotalAttempts + 1;
                        if (isCommonChest || nextClose >= 4 || nextTotal >= 5)
                        {
                            _enRouteInteractedIds.Add(target.Id);
                            _enRoutePoiCooldowns.Remove(target.Id);
                            _ctx.Log($"[MISSION][POI] 物件 {shortName} (#{target.Id}) 连续交互 {nextTotal} 次 (近距={nextClose}) 仍未触发，本区跳过防死循环");
                        }
                        else
                        {
                            var cdSec = wasClose ? 8.0 : Math.Min(25.0, 5.0 * nextTotal);
                            _enRoutePoiCooldowns[target.Id] = (nextClose, nextTotal, _ctx.Clock.UtcNow.AddSeconds(cdSec));
                            _ctx.Log($"[MISSION][POI] 物件 {shortName} (#{target.Id}, dist={afterEnt.dist:F1}) 仍可交互，{cdSec:F0}s 后重试 (close={nextClose}/4, total={nextTotal}/5)");
                        }
                    }

                    // Auto-advance & close any quest NPC dialog spawned by opening the object (e.g. VarekTutorial)
                    for (int di = 0; di < 6 && _ui.isDialogOpen(); di++)
                    {
                        if (ReadBoolProp(_ui.selectDialog(DefaultDialogAdvancePattern, 220), "ok"))
                            continue;
                        if (ReadBoolProp(_ui.selectDialog(DefaultDialogClosePattern, 160), "ok"))
                            break;
                        _ui.closeDialog();
                        break;
                    }
                    if (_ui.isDialogOpen())
                        _ui.closeDialog();

                    // Quest summon triggers (e.g. G1_5 Rust Obelisk QuestChestBase, G1_12 Ritual Altars)
                    // spawn an enemy wave or wake the Boss and drop a Quest Item right afterward.
                    var isSummonTrigger = ContainsAnyKeyword(target.Metadata ?? "", ["QuestChest", "Obelisk", "Altar", "Ritual", "Shrine"]);
                    if (isSummonTrigger)
                    {
                        _ctx.Sleep(450);
                        if (_world.findBosses(140.0).Length > 0)
                            return true;
                        if (combatRadius > 0 && _world.findMonsters(48.0).Length > 0)
                        {
                            _combat.clearNearby(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                            {
                                ["radius"] = Math.Max(combatRadius, 48.0),
                                ["timeoutMs"] = 18_000,
                                ["caller"] = $"{caller}.poi_wave_clear",
                            });
                            if (_world.findBosses(140.0).Length > 0)
                                return true;
                        }
                    }

                    if (autoLoot && _world.findMonsters(20.0).Length == 0)
                    {
                        if (target.Category == Poe2Live.EntityCategory.Chest)
                            _ctx.Sleep(260);
                        _loot.pickupNearby(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["maxDist"] = 48.0,
                            ["maxItems"] = 8,
                            ["dangerRadius"] = 20.0,
                            ["timeoutMs"] = 5500,
                        });
                    }
                }
                didAction = true;
            }
        }

        return didAction;
    }

    internal static Poe2Live.EntityDot? FindNearbyQuestInteractable(
        ScriptGameSnapshot s,
        IReadOnlySet<uint> attemptedIds,
        double maxDist = 48.0,
        bool includeCommonChests = true)
    {
        Poe2Live.EntityDot? best = null;
        var bestScore = double.MaxValue;

        for (int i = 0; i < s.Entities.Count; i++)
        {
            var e = s.Entities[i];
            if (attemptedIds.Contains(e.Id)) continue;
            if (!string.IsNullOrEmpty(e.Metadata)
                && e.Metadata.Contains("Inert", StringComparison.OrdinalIgnoreCase))
                continue;

            var kind = POE2Radar.Core.Agent.PerceptionProjection.ClassifyInteractable(e, s.AreaCode, out var interactableNow);
            if (!interactableNow || kind is POE2Radar.Core.Agent.InteractableKind.None
                or POE2Radar.Core.Agent.InteractableKind.TownNpc
                or POE2Radar.Core.Agent.InteractableKind.Transition
                or POE2Radar.Core.Agent.InteractableKind.Portal
                or POE2Radar.Core.Agent.InteractableKind.Waypoint
                or POE2Radar.Core.Agent.InteractableKind.Checkpoint
                or POE2Radar.Core.Agent.InteractableKind.Stash)
                continue;
            if (!includeCommonChests
                && (kind == POE2Radar.Core.Agent.InteractableKind.CommonChest
                    || (kind == POE2Radar.Core.Agent.InteractableKind.ValuableChest
                        && !e.Poi
                        && !(e.Metadata?.Contains("QuestChest", StringComparison.OrdinalIgnoreCase) ?? false))))
                continue;

            var dist = (e.Grid - s.PlayerGrid).Length();
            var effectiveMaxDist = kind switch
            {
                POE2Radar.Core.Agent.InteractableKind.QuestOrPoiObject => Math.Max(maxDist, 180.0),
                POE2Radar.Core.Agent.InteractableKind.FieldQuestNpc => Math.Max(maxDist, 90.0),
                POE2Radar.Core.Agent.InteractableKind.ValuableChest => e.Poi ? Math.Max(maxDist, 110.0) : Math.Max(maxDist, 60.0),
                POE2Radar.Core.Agent.InteractableKind.CommonChest => Math.Min(maxDist, 38.0),
                _ => Math.Max(maxDist, 52.0),
            };
            if (dist > effectiveMaxDist) continue;

            var prioBonus = kind switch
            {
                POE2Radar.Core.Agent.InteractableKind.QuestOrPoiObject => -18.0,
                POE2Radar.Core.Agent.InteractableKind.FieldQuestNpc => -10.0,
                POE2Radar.Core.Agent.InteractableKind.ValuableChest when e.Poi => -8.0,
                _ => 0.0,
            };
            if (kind is POE2Radar.Core.Agent.InteractableKind.ValuableChest or POE2Radar.Core.Agent.InteractableKind.CommonChest
                && s.Terrain is { } chestTerrain
                && POE2Radar.Core.Pathfinding.AStarPathfinder.HasLineOfSight(
                    chestTerrain.Walkable, chestTerrain.Width, chestTerrain.Height,
                    Math.Clamp((int)MathF.Round(s.PlayerGrid.X), 0, chestTerrain.Width - 1),
                    Math.Clamp((int)MathF.Round(s.PlayerGrid.Y), 0, chestTerrain.Height - 1),
                    Math.Clamp((int)MathF.Round(e.Grid.X), 0, chestTerrain.Width - 1),
                    Math.Clamp((int)MathF.Round(e.Grid.Y), 0, chestTerrain.Height - 1)))
            {
                prioBonus -= 12.0;
            }
            var score = dist + prioBonus;
            if (score < bestScore)
            {
                bestScore = score;
                best = e;
            }
        }

        return best;
    }

    /// <summary>
    /// Automatically activates passed Checkpoints (by walking within proximity <= 13 cells, NEVER clicking
    /// their hitbox) and unactivated Waypoints (single click + closed-loop World Map modal dismissal).
    /// </summary>
    internal bool TryActivateNearbyCheckpointsAndWaypoints(ScriptGameSnapshot s, double combatRadius)
    {
        if (!s.InGame || _player.isDead() || _world.inHazard())
            return false;
        if (_world.findMonsters(26.0).Length > 0)
            return false;

        // 1) Checkpoints: mark already-close ones immediately; approach nearby unvisited ones (<= 62 cells)
        Poe2Live.EntityDot? nearestCp = null;
        float nearestCpDist = float.MaxValue;
        for (int i = 0; i < s.Entities.Count; i++)
        {
            var e = s.Entities[i];
            if (_activatedCheckpoints.Contains(e.Id) || e.IconComplete) continue;
            var meta = e.Metadata ?? "";
            if (!meta.Contains("Checkpoint", StringComparison.OrdinalIgnoreCase)) continue;
            if (e.Category is Poe2Live.EntityCategory.Monster or Poe2Live.EntityCategory.Player) continue;

            var d = (e.Grid - s.PlayerGrid).Length();
            if (d <= 14.5f)
            {
                _activatedCheckpoints.Add(e.Id);
                _ctx.Log($"[MISSION][CHECKPOINT] 已路过并激活记忆点 {ScriptHostContext.ShortName(meta)} (#{e.Id}, d={d:F1})");
                continue;
            }
            if (d <= 62.0f && d < nearestCpDist)
            {
                nearestCpDist = d;
                nearestCp = e;
            }
        }

        if (nearestCp is { } cp)
        {
            _activatedCheckpoints.Add(cp.Id);
            var shortName = ScriptHostContext.ShortName(cp.Metadata ?? "");
            _ctx.Log($"[MISSION][CHECKPOINT] 贴近激活沿途记忆点 {shortName} (#{cp.Id}, d={nearestCpDist:F1}格)");
            _nav.MoveToAlongPlannedRoute(
                cp.Grid.X, cp.Grid.Y,
                new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["arriveDist"] = 12.0,
                    ["combatRadius"] = combatRadius,
                    ["timeoutMs"] = 9000,
                    ["label"] = $"ActivateCP:{shortName}",
                },
                shouldAbortEarly: () => (_ctx.Snap().PlayerGrid - cp.Grid).Length() <= 13.5f,
                onAfterCombat: null,
                onEnRouteTick: null);
            _ctx.DismissBlockingModalIfOpen("checkpoint_activate");
            return true;
        }

        if (s.WorldMap is { HasData: true } curWm && curWm.IsWaypointUnlocked(s.AreaCode))
            return false;

        Poe2Live.EntityDot? nearestWp = null;
        float nearestWpDist = float.MaxValue;
        for (int i = 0; i < s.Entities.Count; i++)
        {
            var e = s.Entities[i];
            if (!e.IsTargetable || e.Opened || e.IconComplete) continue;
            if (_activatedWaypoints.Contains(e.Id)) continue;
            if (s.AreaHash != 0 && _ctx.Storage.GetState($"a1:h:{s.AreaHash}:wp:{e.Id}", false) is true)
            {
                _activatedWaypoints.Add(e.Id);
                continue;
            }
            var meta = e.Metadata ?? "";
            if (!meta.Contains("Waypoint", StringComparison.OrdinalIgnoreCase)) continue;
            if (e.Category is Poe2Live.EntityCategory.Monster or Poe2Live.EntityCategory.Player) continue;

            var d = (e.Grid - s.PlayerGrid).Length();
            if (d <= 75.0f && d < nearestWpDist)
            {
                nearestWpDist = d;
                nearestWp = e;
            }
        }

        if (nearestWp is { } wp)
        {
            _activatedWaypoints.Add(wp.Id);
            if (!_ctx.DryRun && s.AreaHash != 0)
                _ctx.Storage.SetState($"a1:h:{s.AreaHash}:wp:{wp.Id}", true);
            var shortName = ScriptHostContext.ShortName(wp.Metadata ?? "");
            _ctx.Log($"[MISSION][WAYPOINT] 自动激活沿途传送点 {shortName} (#{wp.Id}, d={nearestWpDist:F1}格)");
            _nav.interact(
                new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["id"] = (int)wp.Id },
                new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["arriveDist"] = 16.0,
                    ["expectZoneChange"] = false,
                    ["retries"] = 1,
                    ["combatRadius"] = combatRadius,
                    ["timeoutMs"] = 10_000,
                });
            if (!_ctx.DryRun)
            {
                // Character may still be walking 10-15 grid cells toward the Waypoint after the click;
                // poll up to ~1s so WorldScreen (UiRoot[23]) is caught and dismissed as soon as it opens.
                for (int wi = 0; wi < 8; wi++)
                {
                    _ctx.Sleep(125);
                    if (_ctx.Snap().ModalOverlay is { IsOpen: true })
                    {
                        _ctx.DismissBlockingModalIfOpen("waypoint_activate");
                        if (_ctx.Snap().ModalOverlay is { IsOpen: true })
                        {
                            _ctx.Sleep(240);
                            _ctx.DismissBlockingModalIfOpen("waypoint_activate_verify");
                        }
                        break;
                    }
                }
            }
            return true;
        }

        return false;
    }

    internal static Poe2Live.Landmark? FindReachableDescentLandmark(
        ScriptGameSnapshot snap,
        IReadOnlyList<System.Numerics.Vector2>? excludeLandingZones = null,
        IReadOnlyList<System.Numerics.Vector2>? visitedLandmarks = null)
    {
        if (snap.FloorGraph is { HasFloorPartition: true } fg && snap.Landmarks is { Count: > 0 })
        {
            var graphLm = fg.FindCurrentFloorDescentLandmark(
                snap.Landmarks,
                snap.PlayerGrid,
                visitedLandmarks,
                excludeLandingZones,
                excludeLandingRadius: 160f);
            if (graphLm is { } gl)
                return gl;
            if (fg.CurrentFloorId >= 0)
                return null;
        }

        if (snap.Terrain is not { } t || snap.Landmarks is not { Count: > 0 })
            return null;

        Poe2Live.Landmark? best = null;
        var bestDist = float.MaxValue;
        var px = Math.Clamp((int)MathF.Round(snap.PlayerGrid.X), 0, t.Width - 1);
        var py = Math.Clamp((int)MathF.Round(snap.PlayerGrid.Y), 0, t.Height - 1);

        foreach (var lm in snap.Landmarks)
        {
            if (!ZoneFloorGraphTracker.IsDescentLandmark(lm))
                continue;

            var dist = (lm.Center - snap.PlayerGrid).Length();
            if (dist <= 24f || dist >= bestDist)
                continue;
            if (excludeLandingZones is { Count: > 0 } && excludeLandingZones.Any(z => (lm.Center - z).Length() <= 160f))
                continue;
            if (visitedLandmarks is { Count: > 0 } && visitedLandmarks.Any(v => (lm.Center - v).Length() <= 40f))
                continue;

            var gx = Math.Clamp((int)MathF.Round(lm.Center.X), 0, t.Width - 1);
            var gy = Math.Clamp((int)MathF.Round(lm.Center.Y), 0, t.Height - 1);
            var probe = POE2Radar.Core.Pathfinding.AStarPathfinder.FindGlobalPath(
                t.Walkable, t.Width, t.Height, px, py, gx, gy, maxNodes: 300_000);
            if (probe is { ReachedGoal: true } or { IsGateBridge: true })
            {
                bestDist = dist;
                best = lm;
            }
        }

        return best;
    }

    internal static Poe2Live.EntityDot? FindInZoneBossArenaTransition(
        ScriptGameSnapshot snap,
        float maxDist = 180f,
        bool includeInZoneStairs = false,
        IReadOnlySet<uint>? excludeIds = null,
        IReadOnlyList<System.Numerics.Vector2>? excludeLandingZones = null,
        int goalFloorId = -1)
    {
        var fg = snap.FloorGraph;
        var curFloorId = fg is { HasFloorPartition: true }
            ? (fg.CurrentFloorId >= 0 ? fg.CurrentFloorId : fg.GetFloorId(snap.PlayerGrid))
            : -1;

        if (fg is { HasFloorPartition: true } && includeInZoneStairs)
        {
            var advice = fg.PlanNextTransition(goalFloorId, snap.PlayerGrid, maxDist, excludeIds, excludeLandingZones, 110f);
            if (advice.ShouldTakeTransition && advice.TransitionId != 0)
            {
                var isKnownShortestPath = string.Equals(advice.Reason, "known_graph_shortest_path", StringComparison.Ordinal);
                for (int i = 0; i < snap.Entities.Count; i++)
                {
                    var e = snap.Entities[i];
                    if (e.Id != advice.TransitionId
                        || e.Category != Poe2Live.EntityCategory.Transition
                        || !e.IsTargetable
                        || (e.Grid - snap.PlayerGrid).Length() > maxDist)
                    {
                        continue;
                    }
                    var dir = ZoneFloorGraphTracker.ClassifyTransitionDirection(e.Metadata ?? "", e.Grid, snap.AreaCode, snap.Landmarks);
                    if (dir == FloorTransitionDirection.ExitZone || (!isKnownShortestPath && dir == FloorTransitionDirection.Up))
                        continue;
                    return e;
                }
            }
        }

        Poe2Live.EntityDot? bestDedicated = null;
        float bestDedicatedDist = maxDist;
        Poe2Live.EntityDot? bestStairs = null;
        float bestStairsDist = maxDist;

        foreach (var e in snap.Entities)
        {
            if (e.Category != Poe2Live.EntityCategory.Transition || !e.IsTargetable)
                continue;
            if (string.IsNullOrEmpty(e.Metadata))
                continue;
            if (excludeIds is not null && excludeIds.Contains(e.Id))
                continue;
            var d = (e.Grid - snap.PlayerGrid).Length();
            if (d > maxDist)
                continue;

            var dir = ZoneFloorGraphTracker.ClassifyTransitionDirection(e.Metadata, e.Grid, snap.AreaCode, snap.Landmarks);
            if (dir == FloorTransitionDirection.BossArena)
            {
                if (curFloorId >= 0 && fg is not null && fg.GetFloorId(e.Grid) is >= 0 and var ef && ef != curFloorId)
                    continue;
                if (d < bestDedicatedDist)
                {
                    bestDedicatedDist = d;
                    bestDedicated = e;
                }
                continue;
            }

            if (!includeInZoneStairs)
                continue;
            if (dir is FloorTransitionDirection.Up or FloorTransitionDirection.ExitZone)
                continue;
            if (excludeLandingZones is not null && excludeLandingZones.Any(lz => (e.Grid - lz).Length() <= 110f))
                continue;
            if (fg is { HasFloorPartition: true })
            {
                var ef = fg.GetFloorId(e.Grid);
                if (curFloorId >= 0 && ef >= 0 && ef != curFloorId)
                    continue;
                if (fg.IsReturnOrBacktrackTransition(e.Id, e.Grid, curFloorId, goalFloorId))
                    continue;
            }
            if (d < bestStairsDist)
            {
                bestStairsDist = d;
                bestStairs = e;
            }
        }
        return bestDedicated ?? bestStairs;
    }

    private static Poe2Live.EntityDot? FindBossCheckpointEntity(
        ScriptGameSnapshot s,
        string bossPattern,
        double maxDist,
        HashSet<uint>? excludeIds = null)
    {
        Poe2Live.EntityDot? bestMatched = null;
        float bestMatchedDist = float.MaxValue;
        Poe2Live.EntityDot? bestAny = null;
        float bestAnyDist = float.MaxValue;

        for (int i = 0; i < s.Entities.Count; i++)
        {
            var e = s.Entities[i];
            if (excludeIds is not null && excludeIds.Contains(e.Id)) continue;
            var meta = e.Metadata ?? "";
            if (!meta.Contains("CheckpointBoss", StringComparison.OrdinalIgnoreCase)) continue;
            var d = (e.Grid - s.PlayerGrid).Length();
            if (d > maxDist) continue;

            if (!string.IsNullOrWhiteSpace(bossPattern) && ScriptHostContext.MatchesPattern(meta, bossPattern))
            {
                if (d < bestMatchedDist) { bestMatchedDist = d; bestMatched = e; }
            }
            else if (d < bestAnyDist)
            {
                bestAnyDist = d;
                bestAny = e;
            }
        }
        return bestMatched ?? bestAny;
    }

    private bool TryFindMissingEarlierMilestone(
        List<IDictionary<string, object?>> steps,
        int currentStepIndex,
        string areaCode,
        out string prereqZone,
        out string prereqMilestone,
        out string prereqAction,
        out string prereqTarget)
    {
        prereqZone = "";
        prereqMilestone = "";
        prereqAction = "";
        prereqTarget = "";

        for (int p = 0; p < currentStepIndex; p++)
        {
            var prev = steps[p];
            if (ScriptHostContext.OptBool(prev, "optional", false))
                continue;
            var prevSkipIf = ScriptHostContext.OptString(prev, "skipIf", "");
            if (!string.IsNullOrWhiteSpace(prevSkipIf) && IsAnyMilestoneDone(prevSkipIf))
                continue;
            var prevReq = ScriptHostContext.OptString(prev, "require", "");
            if (!string.IsNullOrWhiteSpace(prevReq) && !AreAllMilestonesDone(prevReq))
                continue;
            var ms = ScriptHostContext.OptString(prev, "milestone", "");
            if (string.IsNullOrWhiteSpace(ms) || IsMilestoneDone(ms))
                continue;
            var pz = ScriptHostContext.OptString(prev, "zone", "");
            if (string.IsNullOrWhiteSpace(pz) || HtnMissionPlanner.ZoneMatches(areaCode, pz))
                continue;
            if (ScriptHostContext.OptBool(prev, "oneWay", false))
                continue;
            // PoE2 permanently locks out The Riverbank (G1_1) once the player enters Clearfell Encampment (G1_town)
            if (pz.Equals("G1_1", StringComparison.OrdinalIgnoreCase) && !areaCode.Equals("G1_1", StringComparison.OrdinalIgnoreCase))
                continue;

            prereqZone = pz;
            prereqMilestone = ms;
            prereqAction = ScriptHostContext.OptString(prev, "action", "");
            prereqTarget = prev.TryGetValue("target", out var tv) ? tv?.ToString() ?? "" : "";
            return true;
        }
        return false;
    }

    private bool TryResolveBacktrackPattern(
        List<IDictionary<string, object?>> steps,
        string currentAreaCode,
        string prereqZone,
        out string pattern,
        out string? landmarkOverride)
    {
        pattern = "";
        landmarkOverride = null;
        var orderedZones = new List<string>();
        var zoneEntryPatterns = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < steps.Count; i++)
        {
            var z = ScriptHostContext.OptString(steps[i], "zone", "");
            if (!string.IsNullOrWhiteSpace(z)
                && (orderedZones.Count == 0 || !string.Equals(orderedZones[^1], z, StringComparison.OrdinalIgnoreCase)))
            {
                orderedZones.Add(z);
            }

            var act = ScriptHostContext.OptString(steps[i], "action", "");
            if (act.Equals("enterzone", StringComparison.OrdinalIgnoreCase) && i + 1 < steps.Count)
            {
                var nextZ = ScriptHostContext.OptString(steps[i + 1], "zone", "");
                var tgt = steps[i].TryGetValue("target", out var tv) ? tv?.ToString() ?? "" : "";
                if (!string.IsNullOrWhiteSpace(nextZ) && !string.IsNullOrWhiteSpace(tgt) && !zoneEntryPatterns.ContainsKey(nextZ))
                    zoneEntryPatterns[nextZ] = tgt;
            }
        }

        // Candidate hop order: direct prereqZone first, then 1 hop backward along the mission zone sequence
        var candidatePatterns = new List<string>();
        if (zoneEntryPatterns.TryGetValue(prereqZone, out var directPat))
            candidatePatterns.Add(directPat);
        candidatePatterns.Add(prereqZone);

        string? hopPrimaryPattern = null;
        var curIdx = orderedZones.FindIndex(z => HtnMissionPlanner.ZoneMatches(currentAreaCode, z));
        var preIdx = orderedZones.FindIndex(z => string.Equals(z, prereqZone, StringComparison.OrdinalIgnoreCase));
        if (curIdx > 0 && preIdx >= 0 && preIdx < curIdx)
        {
            var hopZone = orderedZones[curIdx - 1];
            if (zoneEntryPatterns.TryGetValue(hopZone, out var hopPat))
            {
                candidatePatterns.Add(hopPat);
                hopPrimaryPattern = hopPat;
            }
            candidatePatterns.Add(hopZone);
            hopPrimaryPattern ??= hopZone;

            // Also honor any EnterZone step declared for currentAreaCode that targets hopZone (e.g. G1_5 -> G1_4)
            for (int i = 0; i < steps.Count; i++)
            {
                var z = ScriptHostContext.OptString(steps[i], "zone", "");
                var act = ScriptHostContext.OptString(steps[i], "action", "");
                if (!HtnMissionPlanner.ZoneMatches(currentAreaCode, z) || !act.Equals("enterzone", StringComparison.OrdinalIgnoreCase))
                    continue;
                var tgt = steps[i].TryGetValue("target", out var tv) ? tv?.ToString() ?? "" : "";
                if (!string.IsNullOrWhiteSpace(tgt) && tgt.Contains(hopZone, StringComparison.OrdinalIgnoreCase))
                {
                    candidatePatterns.Add(tgt);
                    hopPrimaryPattern = tgt;
                }
            }
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var cand in candidatePatterns)
        {
            if (string.IsNullOrWhiteSpace(cand) || !seen.Add(cand)) continue;
            if (_world.findTransitions(cand).Length > 0 || _world.nearestLandmark(cand) is not null)
            {
                pattern = cand;
                return true;
            }
        }

        // Generic fallback for any zone whose back-entrance .tdt tile is not yet mapped to the previous zone's
        // name in CustomLandmarks.json (e.g. "entrance_tile2" or "Entrance"): navigate toward that entrance
        // landmark while keeping the previous zone's real AreaTransition pattern so interact clicks the right exit.
        var fallbackPat = hopPrimaryPattern ?? candidatePatterns.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p));
        if (!string.IsNullOrWhiteSpace(fallbackPat) && _world.nearestLandmark("entrance_tile|Entrance") is not null)
        {
            pattern = fallbackPat;
            landmarkOverride = "entrance_tile|Entrance";
            return true;
        }

        return false;
    }

    private static bool ContainsAnyKeyword(string text, string[] keywords)
    {
        if (string.IsNullOrEmpty(text)) return false;
        for (int i = 0; i < keywords.Length; i++)
        {
            if (text.Contains(keywords[i], StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    internal bool VerifyBackpackActuallyFullBeforePortal(string caller)
    {
        if (_ctx.DryRun) return true;
        var s0 = _ctx.Snap();
        if (!s0.InGame || _player.isDead() || _world.inHazard() || _world.findMonsters(26.0).Length > 0)
            return false;

        if (s0.PersistentInventory is { HasData: true } pinv)
        {
            var fits2x2 = pinv.CanFitRect(2, 2);
            var fits2x3 = pinv.CanFitRect(2, 3);
            if (pinv.OccupiedBagCells < 48 && fits2x2 && fits2x3)
            {
                _loot.resetInventoryFullLatch();
                _ctx.Log($"[MISSION][SELL] 内存实测背包仅占 {pinv.OccupiedBagCells}/{pinv.TotalBagCells} 格（空余 {pinv.FreeBagCells} 格且可放 2x3），取消误报回城 ({caller})");
                return false;
            }
            _ctx.Log($"[MISSION][SELL] 内存实测背包已占 {pinv.OccupiedBagCells}/{pinv.TotalBagCells} 格 (fits2x2={fits2x2}, fits2x3={fits2x3})，确认回城整理 ({caller})");
            return true;
        }

        var inv0 = s0.InventoryUi;
        if (inv0 is { IsInventoryOpen: true, HasItemScan: true })
        {
            if (inv0.OccupiedCells < 48 && inv0.CanFitRect(2, 3))
            {
                _loot.resetInventoryFullLatch();
                _ctx.Log($"[MISSION][SELL] 实测背包仅占 {inv0.OccupiedCells}/{inv0.TotalCells} 格（空余 {inv0.FreeCells} 格且可放 2x3），取消误报回城 ({caller})");
                return false;
            }
            return true;
        }

        var openedByUs = false;
        try
        {
            if (!TapUiKey(InventoryKeyVk, 45, $"mission.verify_bag_full({caller})"))
                return false;
            openedByUs = true;
            var waitUntil = _ctx.Clock.UtcNow.AddMilliseconds(650);
            while (_ctx.Clock.UtcNow < waitUntil && !(_ctx.Snap().InventoryUi?.IsInventoryOpen ?? false))
                _ctx.Sleep(70);

            var inv = _ctx.Snap().InventoryUi;
            if (inv is { IsInventoryOpen: true, HasItemScan: true })
            {
                var fits2x3 = inv.CanFitRect(2, 3);
                if (inv.OccupiedCells < 48 && fits2x3)
                {
                    _loot.resetInventoryFullLatch();
                    _ctx.Log($"[MISSION][SELL] 实测背包仅占 {inv.OccupiedCells}/{inv.TotalCells} 格（空余 {inv.FreeCells} 格且可放 2x3），取消误报回城 ({caller})");
                    return false;
                }
                _ctx.Log($"[MISSION][SELL] 实测背包已占 {inv.OccupiedCells}/{inv.TotalCells} 格 (fits2x3={fits2x3})，确认回城整理 ({caller})");
                return true;
            }
            return true;
        }
        finally
        {
            if (openedByUs && (_ctx.Snap().InventoryUi?.IsInventoryOpen ?? false))
            {
                TapUiKey(EscapeVk, 35, "mission.verify_bag_full.close");
                _ctx.Sleep(110);
            }
        }
    }

    private const int AutoLoginOfflineGraceMs = 8000;

    private bool WaitInGameOrAutoLogin(string caller, bool allowWaitWhenNoAutoLogin)
    {
        if (_ctx.Snap().InGame) return true;
        if (_ctx.DryRun) return false;
        if (!allowWaitWhenNoAutoLogin && !_ctx.HasAutoLogin) return false;

        if (_game.waitInGame(AutoLoginOfflineGraceMs))
            return true;
        if (!_ctx.Snap().InGame && _ctx.HasAutoLogin)
        {
            _ctx.Log($"[MISSION][AUTO-LOGIN] 连续 {AutoLoginOfflineGraceMs / 1000}s 未在游戏内 ({caller})，自动触发登录流程...");
            _game.ensureLoggedIn(150_000);
        }
        return _ctx.Snap().InGame;
    }

    private bool EnsureAliveAndCleanModal(string caller)
    {
        if (!_ctx.Snap().InGame && !_ctx.DryRun && _ctx.HasAutoLogin)
        {
            if (!WaitInGameOrAutoLogin(caller, allowWaitWhenNoAutoLogin: false))
                return false;
        }
        if (_player.isDead() || _ui.isResurrectOpen())
        {
            _ctx.Log($"[MISSION] 检测到角色死亡，尝试自动复活 ({caller})");
            // PoE2 resets summon-triggered Boss objects (e.g. G1_5 Obelisk QuestChestBase) back to targetable on player death
            // within the same AreaHash; clear per-zone interacted caches so the character can re-trigger the Boss cleanly.
            _enRouteInteractedIds.Clear();
            _enRoutePoiCooldowns.Clear();
            _visitedBossCheckpoints.Clear();
            _usedInZoneTransitions.Clear();
            _usedInZoneLandingZones.Clear();
            _ui.clickResurrect();
            if (!_ctx.DryRun)
            {
                var waitReviveUntil = _ctx.Clock.UtcNow.AddMilliseconds(3800);
                var retriedClick = false;
                var retryAt = _ctx.Clock.UtcNow.AddMilliseconds(1600);
                while (_ctx.Clock.UtcNow < waitReviveUntil && (_player.isDead() || _ui.isResurrectOpen()))
                {
                    if (!retriedClick && _ctx.Clock.UtcNow >= retryAt && _ui.isResurrectOpen())
                    {
                        retriedClick = true;
                        _ui.clickResurrect();
                    }
                    _ctx.Sleep(120);
                }
            }
            if (_player.isDead()) return false;
        }
        _ctx.DismissBlockingModalIfOpen($"mission:{caller}");
        return true;
    }

    /// <summary>
    /// Strictly matches real Boss or Unique monsters only (via <see cref="WorldApi.findBosses"/>).
    /// Never falls back to Normal/Magic/Rare trash mobs (such as Clearfell's <c>UrchinHag1</c>),
    /// preventing false <c>boss_defeated</c> milestones before reaching the real Boss.
    /// </summary>
    internal ScriptEntity? FindMatchingBoss(string pattern, double searchRadius)
    {
        var bosses = _world.findBosses(searchRadius);
        for (int i = 0; i < bosses.Length; i++)
        {
            var b = bosses[i];
            if (!b.alive) continue;
            if (string.IsNullOrWhiteSpace(pattern)
                || ScriptHostContext.MatchesPattern(b.metadata, pattern)
                || ScriptHostContext.MatchesPattern(b.shortName, pattern))
                return b;
        }

        // General Boss Arena fallback: GGG often uses opaque internal monster metadata names
        // (e.g. HusbandMonster for Draven, WifeMonster for Asinia) that do not contain the display name.
        // When a BossForceFieldDoor or BossMedallion confirms we are at the zone's Boss Arena, lock onto
        // the live Unique/Boss monster inside that arena instead of timing out in NavTo.
        if (bosses.Length > 0)
        {
            var snap = _ctx.Snap();
            var arenaMarkers = new List<System.Numerics.Vector2>(4);
            for (int i = 0; i < snap.Entities.Count; i++)
            {
                var e = snap.Entities[i];
                var meta = e.Metadata ?? "";
                if (meta.Contains("BossForceFieldDoor", StringComparison.OrdinalIgnoreCase)
                    || meta.Contains("BossMedallion", StringComparison.OrdinalIgnoreCase))
                {
                    arenaMarkers.Add(e.Grid);
                }
            }
            if (arenaMarkers.Count > 0)
            {
                for (int i = 0; i < bosses.Length; i++)
                {
                    var b = bosses[i];
                    if (!b.alive || b.hpMax <= 0) continue;
                    var meta = b.metadata ?? "";
                    if (meta.Contains("Inert", StringComparison.OrdinalIgnoreCase)
                        || meta.Contains("Daemon", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var bg = new System.Numerics.Vector2((float)b.x, (float)b.y);
                    for (int m = 0; m < arenaMarkers.Count; m++)
                    {
                        if (System.Numerics.Vector2.Distance(bg, arenaMarkers[m]) <= 140f)
                            return b;
                    }
                }
            }
        }
        return null;
    }

    public object teleportToZone(string destAreaCode, IDictionary<string, object?>? opts = null)
    {
        var combatRadius = ScriptHostContext.OptDouble(opts, "combatRadius", 42.0);
        if (string.IsNullOrWhiteSpace(destAreaCode))
            return new { ok = false, reason = "empty_destination" };
        if (string.Equals(_game.areaCode(), destAreaCode, StringComparison.OrdinalIgnoreCase))
            return new { ok = true, alreadyThere = true, areaCode = destAreaCode, reason = "already_in_destination" };
        if (_ctx.DryRun)
        {
            var pin = _ctx.Snap().WorldMap?.FindPin(destAreaCode);
            return new
            {
                ok = pin is { IsWaypointUnlocked: true },
                destination = destAreaCode,
                areaName = pin?.AreaName ?? "",
                unlocked = pin?.IsWaypointUnlocked ?? false,
                reason = pin is { IsWaypointUnlocked: true } ? "dry_run_preview" : "waypoint_locked_or_missing",
            };
        }
        var ok = TryTeleportViaWaypoint(destAreaCode, combatRadius);
        return new { ok, areaCode = _game.areaCode(), destination = destAreaCode, reason = ok ? "teleported" : "teleport_failed" };
    }

    internal static string? ResolveActTownAreaCode(string? areaCode)
    {
        if (string.IsNullOrWhiteSpace(areaCode))
            return null;
        var norm = areaCode.Trim();
        var isCruel = norm.StartsWith("C_", StringComparison.OrdinalIgnoreCase);
        var core = isCruel ? norm[2..] : norm;
        if (core.Length < 3 || (core[0] != 'G' && core[0] != 'g'))
            return null;
        var usIdx = core.IndexOf('_');
        if (usIdx <= 1)
            return null;
        if (!int.TryParse(core.AsSpan(1, usIdx - 1), out var act) || act <= 0)
            return null;
        return $"{(isCruel ? "C_" : "")}G{act}_town";
    }

    internal static string? ResolveFallbackSellTown(WorldMapSnapshot? wm, string? currentAreaCode)
    {
        if (wm is not { HasData: true } || wm.Pins is not { Count: > 0 })
            return null;
        var cur = (currentAreaCode ?? "").Trim();
        var isCruel = cur.StartsWith("C_", StringComparison.OrdinalIgnoreCase);
        var core = isCruel ? cur[2..] : cur;
        var maxAct = 99;
        if (core.Length >= 3 && (core[0] == 'G' || core[0] == 'g'))
        {
            var us = core.IndexOf('_');
            if (us > 1 && int.TryParse(core.AsSpan(1, us - 1), out var parsedAct) && parsedAct > 0)
                maxAct = parsedAct;
        }

        string? bestSameDiff = null;
        int bestSameDiffAct = -1;
        string? bestAnyDiff = null;
        int bestAnyDiffAct = -1;

        for (int i = 0; i < wm.Pins.Count; i++)
        {
            var pin = wm.Pins[i];
            if (!pin.IsWaypointUnlocked || string.IsNullOrWhiteSpace(pin.AreaCode))
                continue;
            var code = pin.AreaCode.Trim();
            if (string.Equals(code, cur, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!code.EndsWith("_town", StringComparison.OrdinalIgnoreCase))
                continue;
            var pinCruel = code.StartsWith("C_", StringComparison.OrdinalIgnoreCase);
            var pinCore = pinCruel ? code[2..] : code;
            if (pinCore.Length < 7 || (pinCore[0] != 'G' && pinCore[0] != 'g'))
                continue;
            var pus = pinCore.IndexOf('_');
            if (pus <= 1 || !int.TryParse(pinCore.AsSpan(1, pus - 1), out var pinAct) || pinAct <= 0)
                continue;

            if (pinCruel == isCruel && pinAct <= maxAct && pinAct > bestSameDiffAct)
            {
                bestSameDiffAct = pinAct;
                bestSameDiff = code;
            }
            if (!pinCruel && pinAct > bestAnyDiffAct && (!isCruel || bestSameDiff is null))
            {
                bestAnyDiffAct = pinAct;
                bestAnyDiff = code;
            }
        }

        return bestSameDiff ?? bestAnyDiff;
    }

    private bool HasNearbyWaypointOrLandmark(ScriptGameSnapshot snap, double maxDist)
    {
        if (FindNearestWaypointEntity(snap, maxDist) is not null)
            return true;
        var lm = _world.nearestLandmark("Waypoint");
        return lm is not null && lm.dist <= maxDist;
    }

    internal bool TryTeleportViaWaypoint(string destAreaCode, double combatRadius, bool allowPortalFallback = true)
    {
        var startSnap = _ctx.Snap();
        if (!startSnap.InGame || _player.isDead() || _world.inHazard())
            return false;

        var startArea = startSnap.AreaCode ?? "";
        var startHash = startSnap.AreaHash;
        if (string.Equals(startArea, destAreaCode, StringComparison.OrdinalIgnoreCase))
            return true;

        var initialWm = startSnap.WorldMap;
        var initialPin = initialWm?.FindPin(destAreaCode);
        if (initialPin is not { IsWaypointUnlocked: true })
            return false;

        _ctx.SetStep($"[Mission] 传送点直传 -> {destAreaCode} ({initialPin.AreaName})");

        if (initialWm is { IsWorldScreenOpen: true })
        {
            TapUiKey(EscapeVk, 35, "mission.waypoint_tp.close_existing_worldscreen");
            var closeDeadline = _ctx.Clock.UtcNow.AddMilliseconds(600);
            while (_ctx.Clock.UtcNow < closeDeadline && (_ctx.Snap().WorldMap?.IsWorldScreenOpen ?? false))
                _ctx.Sleep(60);
        }

        var openOutcome = EnsurePhysicalWaypointOpen(destAreaCode, combatRadius, allowPortalFallback);
        if (openOutcome == WaypointOpenOutcome.AlreadyAtDestination)
            return true;
        if (openOutcome != WaypointOpenOutcome.Opened)
        {
            _waypointTeleportCooldowns[(startHash, destAreaCode)] = _ctx.Clock.UtcNow.AddSeconds(90);
            _ctx.Log($"[MISSION][WAYPOINT-TP] 无法打开物理传送点世界地图，90s 内暂停直传 [{destAreaCode}]");
            return false;
        }

        _ctx.Sleep(220);

        for (int attempt = 0; attempt < 2 && _ctx.IsRunning(); attempt++)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            var curSnap = _ctx.Snap();
            if (curSnap.InGame && string.Equals(curSnap.AreaCode, destAreaCode, StringComparison.OrdinalIgnoreCase))
                return true;

            var wm = curSnap.WorldMap;
            if (wm is not { IsWorldScreenOpen: true })
                break;

            var pin = wm.FindPin(destAreaCode);
            if (pin is not { IsWaypointUnlocked: true })
                break;

            if (curSnap.WindowWidth <= 0 || curSnap.WindowHeight <= 0)
                break;

            var targetActIdx = Math.Max(0, pin.Act - 1);
            if (wm.ActiveActIndex != targetActIdx)
            {
                var tab = wm.FindActTab(targetActIdx);
                if (tab is not null)
                {
                    var (tx, ty) = Poe2Live.UiRectToClientPixel(
                        new Poe2Live.UiRect(tab.AbsX, tab.AbsY, tab.Width, tab.Height),
                        curSnap.WindowWidth, curSnap.WindowHeight, wm.CanvasHeight);
                    var tsx = curSnap.WindowX + tx;
                    var tsy = curSnap.WindowY + ty;
                    if (!_ctx.EnsureInputReady($"mission.waypoint_tp.act_tab({targetActIdx},{tsx},{tsy})", needsMouse: true, allowModalOverlay: true))
                        break;
                    _ctx.Log($"[MISSION][WAYPOINT-TP] 切换世界地图章节标签 Act {pin.Act} ({tab.Label}) -> ({tsx},{tsy})");
                    _ctx.EffectiveInput.MouseMove(tsx, tsy);
                    _ctx.Sleep(70);
                    _ctx.EffectiveInput.MouseClick(tsx, tsy, MouseButton.Left, 50, _ctx.CancellationToken);
                    var tabDeadline = _ctx.Clock.UtcNow.AddMilliseconds(1800);
                    while (_ctx.Clock.UtcNow < tabDeadline && _ctx.IsRunning())
                    {
                        _ctx.Sleep(100);
                        curSnap = _ctx.Snap();
                        wm = curSnap.WorldMap;
                        if (wm is { IsWorldScreenOpen: true } && wm.ActiveActIndex == targetActIdx)
                            break;
                    }
                    pin = wm?.FindPin(destAreaCode);
                    if (wm is not { IsWorldScreenOpen: true } || pin is not { IsWaypointUnlocked: true })
                        break;
                }
            }

            static bool PinNeedsPan(WorldMapSnapshot wms, WorldMapPinSnapshot p)
            {
                bool nx = p.CenterX < 100f || p.CenterX > wms.CanvasWidth - 100f;
                bool ny = p.CenterY < 180f || p.CenterY > wms.CanvasHeight - 360f;
                // Act 2 bottom-center league tray covers roughly x=[0.36..0.64]*W, y=[0.80..1.0]*H
                bool tray = p.CenterY > wms.CanvasHeight - 320f
                    && p.CenterX > wms.CanvasWidth * 0.36f
                    && p.CenterX < wms.CanvasWidth * 0.64f;
                return nx || ny || tray;
            }

            for (int panTry = 0; panTry < 6 && PinNeedsPan(wm, pin); panTry++)
            {
                var prevX = pin.AbsX;
                var prevY = pin.AbsY;
                TryPanWorldMapTowardPin(curSnap, wm, pin);
                curSnap = _ctx.Snap();
                wm = curSnap.WorldMap;
                pin = wm?.FindPin(destAreaCode);
                if (wm is not { IsWorldScreenOpen: true } || pin is null)
                    break;
                if (Math.Abs(pin.AbsX - prevX) < 6f && Math.Abs(pin.AbsY - prevY) < 6f)
                    break;
            }
            if (wm is not { IsWorldScreenOpen: true } || pin is null)
                break;

            if (pin.CenterX < 30f || pin.CenterX > wm.CanvasWidth - 30f
                || pin.CenterY < 80f || pin.CenterY > wm.CanvasHeight - 50f)
            {
                _ctx.Log($"[MISSION][WAYPOINT-TP] 传送点 {destAreaCode} 仍位于视口外 ({pin.CenterX:F0},{pin.CenterY:F0})，跳过边缘误点");
                break;
            }

            var (px, py) = Poe2Live.UiRectToClientPixel(
                new Poe2Live.UiRect(pin.AbsX, pin.AbsY, pin.Width, pin.Height),
                curSnap.WindowWidth, curSnap.WindowHeight, wm.CanvasHeight);
            var sx = curSnap.WindowX + px;
            var sy = curSnap.WindowY + py;

            if (!_ctx.EnsureInputReady($"mission.waypoint_tp.click({destAreaCode},{sx},{sy})", needsMouse: true, allowModalOverlay: true))
                break;

            var preClickHash = curSnap.AreaHash;
            _ctx.Log($"[MISSION][WAYPOINT-TP] 点击世界地图传送点 {destAreaCode} ({pin.AreaName}) -> ({sx},{sy}) (attempt={attempt + 1}/2)");
            _ctx.EffectiveInput.MouseMove(sx, sy);
            _ctx.Sleep(90);
            _ctx.EffectiveInput.MouseClick(sx, sy, MouseButton.Left, 60, _ctx.CancellationToken);

            var waitDeadline = _ctx.Clock.UtcNow.AddMilliseconds(9000);
            var sawLoading = false;
            while (_ctx.Clock.UtcNow < waitDeadline && _ctx.IsRunning())
            {
                _ctx.CancellationToken.ThrowIfCancellationRequested();
                _ctx.Sleep(150);
                var after = _ctx.Snap();
                if (!after.InGame)
                {
                    if (!sawLoading)
                    {
                        sawLoading = true;
                        waitDeadline = _ctx.Clock.UtcNow.AddMilliseconds(12_000);
                    }
                    continue;
                }
                if (string.Equals(after.AreaCode, destAreaCode, StringComparison.OrdinalIgnoreCase))
                {
                    _ctx.Sleep(350);
                    _ctx.Log($"[MISSION][WAYPOINT-TP] 地图直传成功: {startArea} -> {destAreaCode} ({pin.AreaName})");
                    return true;
                }
                if (after.AreaHash != 0 && preClickHash != 0 && after.AreaHash != preClickHash)
                    return string.Equals(after.AreaCode, destAreaCode, StringComparison.OrdinalIgnoreCase);
            }
        }

        if (_ctx.Snap().WorldMap is { IsWorldScreenOpen: true })
        {
            TapUiKey(EscapeVk, 35, "mission.waypoint_tp.close_failed");
            _ctx.Sleep(160);
        }
        _waypointTeleportCooldowns[(startHash, destAreaCode)] = _ctx.Clock.UtcNow.AddSeconds(90);
        return false;
    }

    private enum WaypointOpenOutcome { Failed, Opened, AlreadyAtDestination }

    private WaypointOpenOutcome EnsurePhysicalWaypointOpen(string destAreaCode, double combatRadius, bool allowPortalFallback = true)
    {
        var snap = _ctx.Snap();
        var inTown = (snap.AreaCode ?? "").Contains("town", StringComparison.OrdinalIgnoreCase);
        var wp = FindNearestWaypointEntity(snap, inTown ? 320.0 : 140.0);

        if (wp is null)
        {
            var wpLandmark = _world.nearestLandmark("Waypoint");
            var maxLmDist = inTown ? 450.0 : 135.0;
            if (wpLandmark is not null && wpLandmark.dist <= maxLmDist)
            {
                _nav.MoveToAlongPlannedRoute(
                    wpLandmark.x, wpLandmark.y,
                    new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["arriveDist"] = 24.0,
                        ["combatRadius"] = inTown ? 0.0 : combatRadius,
                        ["timeoutMs"] = inTown ? 65_000 : 18_000,
                        ["label"] = "ApproachWaypoint",
                    },
                    shouldAbortEarly: () => FindNearestWaypointEntity(_ctx.Snap(), 70.0) is not null,
                    onAfterCombat: null,
                    onEnRouteTick: null);
                wp = FindNearestWaypointEntity(_ctx.Snap(), inTown ? 320.0 : 140.0);
            }
        }

        if (wp is null && !inTown)
        {
            if (TryEnterNearbyTownTransition(120.0, combatRadius))
            {
                if (string.Equals(_game.areaCode(), destAreaCode, StringComparison.OrdinalIgnoreCase))
                    return WaypointOpenOutcome.AlreadyAtDestination;
                _ctx.Sleep(350);
                snap = _ctx.Snap();
                wp = FindNearestWaypointEntity(snap, 320.0);
            }
        }

        if (wp is null && !inTown && allowPortalFallback)
        {
            _ctx.Log("[MISSION][WAYPOINT-TP] 当前区域附近无可用传送点与回城入口，先开启回城传送门返回城镇使用城镇传送点");
            if (!TryCastAndEnterTownPortal(combatRadius, portalKey: "T", "[MISSION][WAYPOINT-TP]", maxPortalTries: 2, out _, out _))
                return WaypointOpenOutcome.Failed;
            if (string.Equals(_game.areaCode(), destAreaCode, StringComparison.OrdinalIgnoreCase))
                return WaypointOpenOutcome.AlreadyAtDestination;
            _ctx.Sleep(400);
            snap = _ctx.Snap();
            wp = FindNearestWaypointEntity(snap, 320.0);
            if (wp is null)
            {
                var townWpLm = _world.nearestLandmark("Waypoint");
                if (townWpLm is not null)
                {
                    _nav.MoveToAlongPlannedRoute(
                        townWpLm.x, townWpLm.y,
                        new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["arriveDist"] = 22.0,
                            ["combatRadius"] = 0.0,
                            ["timeoutMs"] = 12_000,
                            ["label"] = "TownWaypoint",
                        },
                        shouldAbortEarly: () => FindNearestWaypointEntity(_ctx.Snap(), 80.0) is not null,
                        onAfterCombat: null,
                        onEnRouteTick: null);
                    wp = FindNearestWaypointEntity(_ctx.Snap(), 320.0);
                }
            }
        }

        if (wp is null)
            return WaypointOpenOutcome.Failed;

        var nowInTown = _game.areaCode().Contains("town", StringComparison.OrdinalIgnoreCase);
        var maxClickTries = nowInTown ? 3 : 2;
        for (int clickTry = 0; clickTry < maxClickTries && _ctx.IsRunning(); clickTry++)
        {
            if (combatRadius > 0 && !nowInTown && _world.findMonsters(28.0).Length > 0)
            {
                _combat.clearNearby(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["radius"] = 36.0,
                    ["timeoutMs"] = 10_000,
                    ["caller"] = "mission.waypoint_tp.clear",
                });
            }

            _nav.interact(
                new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["id"] = (int)wp.Value.Id },
                new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["arriveDist"] = clickTry == 0 ? 16.0 : 11.0,
                    ["expectZoneChange"] = false,
                    ["retries"] = 1,
                    ["combatRadius"] = nowInTown ? 0.0 : combatRadius,
                    ["timeoutMs"] = 15_000,
                });

            var waitOpen = _ctx.Clock.UtcNow.AddMilliseconds(4000);
            while (_ctx.Clock.UtcNow < waitOpen && _ctx.IsRunning())
            {
                _ctx.Sleep(100);
                if (_ctx.Snap().WorldMap is { IsWorldScreenOpen: true })
                    return WaypointOpenOutcome.Opened;
            }
        }

        return _ctx.Snap().WorldMap is { IsWorldScreenOpen: true }
            ? WaypointOpenOutcome.Opened
            : WaypointOpenOutcome.Failed;
    }

    private bool TryCastAndEnterTownPortal(
        double combatRadius,
        string portalKey,
        string logPrefix,
        int maxPortalTries,
        out string failReason,
        out object? dryRunPreview)
    {
        failReason = "";
        dryRunPreview = null;

        if (combatRadius > 0 && _world.findMonsters(36.0).Length > 0)
        {
            _combat.clearNearby(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["radius"] = Math.Max(combatRadius, 44.0),
                ["timeoutMs"] = 15_000,
                ["caller"] = "mission.town_portal.pre_clear",
            });
        }

        var portal = FindNearbyTargetablePortal(45.0);
        if (portal is null && !_ctx.DryRun)
        {
            var nearWp = FindNearestWaypointEntity(_ctx.Snap(), 14.0);
            if (nearWp is { } wpEnt)
            {
                var curSnap = _ctx.Snap();
                var dx = curSnap.PlayerGrid.X - wpEnt.Grid.X;
                var dy = curSnap.PlayerGrid.Y - wpEnt.Grid.Y;
                var len = MathF.Sqrt(dx * dx + dy * dy);
                var ux = len > 0.5f ? dx / len : 0.85f;
                var uy = len > 0.5f ? dy / len : -0.52f;
                var stepX = wpEnt.Grid.X + ux * 22f;
                var stepY = wpEnt.Grid.Y + uy * 22f;
                _ctx.Log($"{logPrefix} 距离传送点过近 (d={len:F1})，先移动至 ({stepX:F0},{stepY:F0}) 再施放回城传送门");
                _nav.moveTo(stepX, stepY, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["arriveDist"] = 8.0,
                    ["combatRadius"] = 0.0,
                    ["timeoutMs"] = 6000,
                });
                _ctx.Sleep(180);
            }
        }
        for (int tpTry = 0; tpTry < maxPortalTries && portal is null && _ctx.IsRunning(); tpTry++)
        {
            if (tpTry > 0 && combatRadius > 0 && _world.findMonsters(32.0).Length > 0)
            {
                _combat.clearNearby(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["radius"] = Math.Max(combatRadius, 42.0),
                    ["timeoutMs"] = 12_000,
                    ["caller"] = "mission.town_portal.retry_clear",
                });
            }

            var curSnap = _ctx.Snap();
            var curInv = curSnap.InventoryUi;
            var useHudButton = tpTry == 0
                && curInv?.PortalHudButton is { Width: > 10f, Height: > 10f }
                && curSnap.WindowWidth > 0 && curSnap.WindowHeight > 0;

            if (useHudButton)
            {
                var portalBtn = curInv!.PortalHudButton!.Value;
                var (px, py) = Poe2Live.UiNodeToClientPixel(portalBtn, curSnap.WindowWidth, curSnap.WindowHeight, curInv.CanvasHeight);
                var sx = curSnap.WindowX + px;
                var sy = curSnap.WindowY + py;

                if (_ctx.DryRun)
                {
                    dryRunPreview = new { ok = true, sold = 0, returned = false, portalSource = "hud_create_portal_button", portalX = sx, portalY = sy, reason = "dry_run_preview" };
                    return false;
                }

                if (!_ctx.EnsureInputReady($"mission.town_portal.click_btn({sx},{sy})", needsMouse: true))
                {
                    failReason = "not_focused";
                    return false;
                }

                _ctx.Log($"{logPrefix} 点击角色自带回城技能按钮 create_portal_button -> ({sx},{sy}) (attempt={tpTry + 1}/{maxPortalTries})");
                _ctx.EffectiveInput.MouseMove(sx, sy);
                _ctx.Sleep(45);
                _ctx.EffectiveInput.MouseClick(sx, sy, MouseButton.Left, 65, _ctx.CancellationToken);
            }
            else
            {
                if (_ctx.DryRun)
                {
                    dryRunPreview = new { ok = true, sold = 0, returned = false, portalSource = "hotkey_fallback", reason = "dry_run_preview" };
                    return false;
                }

                var vkToTap = TownPortalVk;
                var keyLabel = "T";
                if (!string.IsNullOrWhiteSpace(portalKey)
                    && SendInputNative.TryParseKey(portalKey, out var parsedVk, out var parsedMb)
                    && parsedMb is null)
                {
                    vkToTap = parsedVk;
                    keyLabel = portalKey;
                }

                var why = tpTry == 0 ? "未检测到 HUD create_portal_button，使用按键" : "HUD 回城按钮未生成传送门，改用原生按键";
                _ctx.Log($"{logPrefix} {why} {keyLabel} 开启回城传送门 (attempt={tpTry + 1}/{maxPortalTries})");
                if (!TapUiKey(vkToTap, 65, $"mission.town_portal.cast({keyLabel})"))
                {
                    failReason = "not_focused";
                    return false;
                }
            }

            var waitPortalUntil = _ctx.Clock.UtcNow.AddMilliseconds(tpTry == 0 ? 4500 : 4000);
            while (_ctx.Clock.UtcNow < waitPortalUntil && _ctx.IsRunning())
            {
                _ctx.CancellationToken.ThrowIfCancellationRequested();
                _ctx.Sleep(150);
                portal = FindNearbyTargetablePortal(45.0);
                if (portal is not null) break;
            }
        }

        if (portal is null)
        {
            _ctx.Log($"{logPrefix} 未检测到回城传送门生成，放弃本次回城");
            failReason = "portal_spawn_failed";
            return false;
        }

        var enterRes = _nav.interact(
            new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["id"] = (int)portal.id },
            new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["arriveDist"] = 20.0,
                ["expectZoneChange"] = true,
                ["retries"] = 3,
                ["timeoutMs"] = 18_000,
                ["zoneChangeWaitMs"] = 6500,
            });

        if (_ctx.DryRun)
        {
            dryRunPreview = new { ok = true, sold = 0, returned = false, reason = "dry_run_preview" };
            return false;
        }

        var afterTpArea = _game.areaCode();
        if (!afterTpArea.Contains("town", StringComparison.OrdinalIgnoreCase))
        {
            _ctx.Log($"{logPrefix} 点击传送门未能进入城镇 (area={afterTpArea}, reason={ReadStringProp(enterRes, "reason")})");
            failReason = "portal_enter_failed";
            return false;
        }

        return true;
    }

    internal static Poe2Live.EntityDot? FindNearbyTownTransitionEntity(ScriptGameSnapshot s, double maxDist)
    {
        Poe2Live.EntityDot? best = null;
        float bestDist = float.MaxValue;
        for (int i = 0; i < s.Entities.Count; i++)
        {
            var e = s.Entities[i];
            if (!e.IsTargetable || e.Category != Poe2Live.EntityCategory.Transition)
                continue;
            var meta = e.Metadata ?? "";
            if (meta.Contains("MultiplexPortal", StringComparison.OrdinalIgnoreCase)
                || meta.Contains("TownPortal", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!meta.Contains("_town", StringComparison.OrdinalIgnoreCase))
                continue;
            float d = (e.Grid - s.PlayerGrid).Length();
            if (d <= maxDist && d < bestDist)
            {
                bestDist = d;
                best = e;
            }
        }
        return best;
    }

    private bool TryEnterNearbyTownTransition(double maxDist, double combatRadius)
    {
        var snap = _ctx.Snap();
        if (!snap.InGame || (snap.AreaCode ?? "").Contains("town", StringComparison.OrdinalIgnoreCase))
            return false;
        var trans = FindNearbyTownTransitionEntity(snap, maxDist);
        if (trans is null)
            return false;

        _ctx.Log($"[MISSION][TOWN-ENTRY] 检测到附近城镇入口 {ScriptHostContext.ShortName(trans.Value.Metadata)} (#{trans.Value.Id}, d={(trans.Value.Grid - snap.PlayerGrid).Length():F1}格)，直接从入口回城以保留原有传送门");
        _nav.interact(
            new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["id"] = (int)trans.Value.Id },
            new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["arriveDist"] = 20.0,
                ["expectZoneChange"] = true,
                ["retries"] = 3,
                ["combatRadius"] = combatRadius,
                ["timeoutMs"] = 16_000,
                ["zoneChangeWaitMs"] = 6000,
            });
        return _game.areaCode().Contains("town", StringComparison.OrdinalIgnoreCase);
    }

    private static List<(int ScreenX, int ScreenY)> BuildMemorySellClickTargets(
        ScriptGameSnapshot snap,
        PersistentInventorySnapshot pinv)
    {
        var sellables = pinv.GetSellableGear();
        var targets = new List<(int ScreenX, int ScreenY)>(sellables.Count);
        for (int i = 0; i < sellables.Count; i++)
        {
            var item = sellables[i];
            if (POE2Radar.Overlay.Runtime.MemoryVerifiedUiOps.TryBagCellToScreenPixel(
                    snap, item.Col, item.Row, item.CellsW, item.CellsH, out var sx, out var sy))
            {
                targets.Add((sx, sy));
            }
        }
        return targets;
    }

    internal static bool IsPromisingVendorShopItem(
        MemoryItemSnapshot item,
        BuildProfile? profile,
        PersistentInventorySnapshot? pinv,
        int playerLevel)
    {
        if (!item.IsIdentified || item.IsCurrency || item.IsSkillGem || item.IsQuestItem)
            return false;
        if (playerLevel > 0 && item.RequiredLevel > playerLevel)
            return false;

        if (item.IsFlask)
        {
            if (pinv is { HasData: true })
            {
                int equippedMaxIlvl = 0;
                for (int i = 0; i < pinv.FlaskItems.Count; i++)
                {
                    var eq = pinv.FlaskItems[i];
                    if ((item.IsLifeFlask && eq.IsLifeFlask) || (item.IsManaFlask && eq.IsManaFlask))
                        equippedMaxIlvl = Math.Max(equippedMaxIlvl, eq.ItemLevel);
                }
                if (equippedMaxIlvl > 0 && item.ItemLevel <= equippedMaxIlvl)
                    return false;
            }
            return true;
        }

        if (item.IsCharm)
            return true;

        if (!item.IsEquipment || item.Rarity == MemoryItemRarity.Normal)
            return false;

        if (item.ExplicitMods.Count == 0 && item.ImplicitMods.Count == 0)
            return false;

        var isCaster = profile is not null
            && (profile.ClassName.Equals("Witch", StringComparison.OrdinalIgnoreCase)
                || profile.ClassName.Equals("Sorceress", StringComparison.OrdinalIgnoreCase));
        if (isCaster)
        {
            var m = item.Metadata;
            if (m.Contains("/Weapons/", StringComparison.OrdinalIgnoreCase)
                || m.Contains("/Quivers/", StringComparison.OrdinalIgnoreCase)
                || m.Contains("/Shields/", StringComparison.OrdinalIgnoreCase))
            {
                var casterAllowed = m.Contains("Wand", StringComparison.OrdinalIgnoreCase)
                    || m.Contains("Sceptre", StringComparison.OrdinalIgnoreCase)
                    || m.Contains("Staff", StringComparison.OrdinalIgnoreCase)
                    || m.Contains("Focus", StringComparison.OrdinalIgnoreCase);
                if (!casterAllowed)
                    return false;
            }
        }

        return true;
    }

    private static string NormalizeVendorCacheKey(string? vendorName)
    {
        var raw = (vendorName ?? "").Trim();
        if (string.IsNullOrEmpty(raw) || raw.Contains('|'))
            return "";
        return raw.ToLowerInvariant();
    }

    private bool IsVendorShopScannedAtLevel(string? vendorName, int level)
    {
        if (level <= 0) return false;
        var key = NormalizeVendorCacheKey(vendorName);
        if (string.IsNullOrEmpty(key)) return false;
        var val = _ctx.Storage.GetState($"vendor_shop_lv:{key}", 0);
        return val is not null && int.TryParse(val.ToString(), out var prev) && prev >= level;
    }

    private void MarkVendorShopScannedAtLevel(string? vendorName, int level)
    {
        if (level <= 0 || _ctx.DryRun) return;
        var key = NormalizeVendorCacheKey(vendorName);
        if (string.IsNullOrEmpty(key)) return;
        _ctx.Storage.SetState($"vendor_shop_lv:{key}", level);
    }

    private void TryPanWorldMapTowardPin(ScriptGameSnapshot snap, WorldMapSnapshot wm, WorldMapPinSnapshot pin)
    {
        if (!_ctx.EnsureInputReady("mission.waypoint_tp.pan", needsMouse: true, allowModalOverlay: true))
            return;

        void PerformDrag(int dragDx, int dragDy)
        {
            if (Math.Abs(dragDx) < 8 && Math.Abs(dragDy) < 8) return;
            int startX = snap.WindowX + snap.WindowWidth / 2;
            int startY = snap.WindowY + snap.WindowHeight / 2;
            int endX = Math.Clamp(startX + dragDx, snap.WindowX + 80, snap.WindowX + snap.WindowWidth - 80);
            int endY = Math.Clamp(startY + dragDy, snap.WindowY + 110, snap.WindowY + snap.WindowHeight - 160);

            _ctx.EffectiveInput.MouseMove(startX, startY);
            _ctx.Sleep(40);
            _ctx.EffectiveInput.MouseDown(MouseButton.Left);
            try
            {
                for (int step = 1; step <= 8; step++)
                {
                    int mx = startX + (endX - startX) * step / 8;
                    int my = startY + (endY - startY) * step / 8;
                    _ctx.EffectiveInput.MouseMove(mx, my);
                    _ctx.Sleep(25);
                }
            }
            finally
            {
                _ctx.EffectiveInput.MouseUp(MouseButton.Left);
            }
            _ctx.Sleep(220);
        }

        double scale = snap.WindowHeight / Math.Max(1.0, wm.CanvasHeight > 100f ? wm.CanvasHeight : 1600.0);
        float deltaCanvasX = (pin.CenterX < 100f || pin.CenterX > wm.CanvasWidth - 100f)
            ? (wm.CanvasWidth * 0.5f) - pin.CenterX
            : 0f;
        float deltaCanvasY = (pin.CenterY < 180f || pin.CenterY > wm.CanvasHeight - 360f)
            ? (wm.CanvasHeight * 0.50f) - pin.CenterY
            : 0f;
        int dragDx = Math.Clamp((int)Math.Round(deltaCanvasX * scale), -snap.WindowWidth / 3, snap.WindowWidth / 3);
        int dragDy = Math.Clamp((int)Math.Round(deltaCanvasY * scale), -snap.WindowHeight / 3, snap.WindowHeight / 3);
        PerformDrag(dragDx, dragDy);

        // If vertical pan hit the map's clamp and the pin still overlaps the bottom-center league tray
        // (e.g. G2_10_2 Mawdun Mine in Act 2), slide the map right so the pin clears the tray.
        var after = _ctx.Snap();
        var afterWm = after.WorldMap;
        var afterPin = afterWm?.FindPin(pin.AreaCode);
        if (afterWm is { IsWorldScreenOpen: true } && afterPin is not null
            && afterPin.CenterY > afterWm.CanvasHeight - 320f
            && afterPin.CenterX > afterWm.CanvasWidth * 0.36f
            && afterPin.CenterX < afterWm.CanvasWidth * 0.64f)
        {
            float slideCanvasX = (afterWm.CanvasWidth * 0.68f) - afterPin.CenterX;
            int slideDx = Math.Clamp((int)Math.Round(Math.Max(slideCanvasX, 240f) * scale), 120, snap.WindowWidth / 3);
            PerformDrag(slideDx, 0);
        }
    }

    private static Poe2Live.EntityDot? FindNearestWaypointEntity(ScriptGameSnapshot s, double maxDist)
    {
        Poe2Live.EntityDot? best = null;
        float bestDist = float.MaxValue;
        for (int i = 0; i < s.Entities.Count; i++)
        {
            var e = s.Entities[i];
            if (!e.IsTargetable || e.Category is Poe2Live.EntityCategory.Monster or Poe2Live.EntityCategory.Player)
                continue;
            var meta = e.Metadata ?? "";
            if (!meta.Contains("Waypoint", StringComparison.OrdinalIgnoreCase))
                continue;
            float d = (e.Grid - s.PlayerGrid).Length();
            if (d <= maxDist && d < bestDist)
            {
                bestDist = d;
                best = e;
            }
        }
        return best;
    }

    private bool IsWaypointTeleportOnCooldown(uint areaHash, string destAreaCode)
        => _waypointTeleportCooldowns.TryGetValue((areaHash, destAreaCode), out var until)
            && _ctx.Clock.UtcNow < until;

    private void SyncCompletedMilestonesFromMemory(ScriptGameSnapshot snap)
    {
        if (snap.WorldMap is not { HasData: true }
            && snap.Quests is not { Count: > 0 }
            && string.IsNullOrWhiteSpace(snap.AreaCode))
            return;

        var inferred = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CampaignProgressReconciler.ReconcileCompletedMilestones(snap.WorldMap, snap.AreaCode, inferred, snap.Quests);
        if (inferred.Count == 0)
            return;

        var newlyMarked = new List<string>();
        foreach (var ms in inferred)
        {
            if (IsMilestoneDone(ms))
                continue;
            MarkMilestoneDone(ms);
            newlyMarked.Add(ms);
        }

        if (newlyMarked.Count > 0)
            _ctx.Log($"[MISSION][QUEST-SYNC] 从游戏内存自动同步已完成任务里程碑 ({newlyMarked.Count}项): {string.Join(", ", newlyMarked)}");
    }

    private HashSet<string> CollectCompletedMilestoneSet(List<IDictionary<string, object?>> steps)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < steps.Count; i++)
        {
            AddDoneFromCsv(set, ScriptHostContext.OptString(steps[i], "milestone", ""));
            AddDoneFromCsv(set, ScriptHostContext.OptString(steps[i], "require", ""));
            AddDoneFromCsv(set, ScriptHostContext.OptString(steps[i], "skipIf", ""));
        }
        return set;
    }

    private void AddDoneFromCsv(HashSet<string> set, string csv)
    {
        if (string.IsNullOrWhiteSpace(csv)) return;
        var parts = csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            if (IsMilestoneDone(parts[i]))
                set.Add(parts[i]);
        }
    }

    private static List<MissionStepSpec> BuildMissionStepSpecs(List<IDictionary<string, object?>> steps)
    {
        var specs = new List<MissionStepSpec>(steps.Count);
        for (int i = 0; i < steps.Count; i++)
        {
            var s = steps[i];
                var dialogOpt = ScriptHostContext.OptString(s, "option", "");
                if (string.IsNullOrEmpty(dialogOpt))
                    dialogOpt = ScriptHostContext.OptString(s, "dialog", "");
                specs.Add(new MissionStepSpec(
                    ZonePattern: ScriptHostContext.OptString(s, "zone", ""),
                    Action: ScriptHostContext.OptString(s, "action", ""),
                    TargetPattern: s.TryGetValue("target", out var tv) ? tv?.ToString() ?? "" : "",
                    LandmarkPattern: ScriptHostContext.OptString(s, "landmark", ""),
                    RequireCsv: ScriptHostContext.OptString(s, "require", ""),
                    SkipIfCsv: ScriptHostContext.OptString(s, "skipIf", ""),
                    Milestone: ScriptHostContext.OptString(s, "milestone", ""),
                    Optional: ScriptHostContext.OptBool(s, "optional", false),
                    InteractAll: ScriptHostContext.OptBool(s, "interactAll", false),
                    DialogOption: dialogOpt));
        }
        return specs;
    }

    private bool IsMilestoneDone(string milestone)
    {
        if (string.IsNullOrWhiteSpace(milestone)) return false;
        var val = _ctx.Storage.GetState($"mission:{milestone.Trim()}", false);
        return val is true || string.Equals(val?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
    }

    private bool IsAnyMilestoneDone(string csvMilestones)
    {
        if (string.IsNullOrWhiteSpace(csvMilestones)) return false;
        var parts = csvMilestones.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < parts.Length; i++)
            if (IsMilestoneDone(parts[i])) return true;
        return false;
    }

    private bool AreAllMilestonesDone(string csvMilestones)
    {
        if (string.IsNullOrWhiteSpace(csvMilestones)) return true;
        var parts = csvMilestones.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < parts.Length; i++)
            if (!IsMilestoneDone(parts[i])) return false;
        return true;
    }

    private void MarkMilestoneDone(string milestone)
    {
        if (string.IsNullOrWhiteSpace(milestone) || _ctx.DryRun) return;
        _ctx.Storage.SetState($"mission:{milestone}", true);
    }

    private static List<IDictionary<string, object?>> ExtractStepList(object stepsObj)
    {
        var list = new List<IDictionary<string, object?>>();
        if (stepsObj is IEnumerable enumerable and not string)
        {
            foreach (var item in enumerable)
            {
                if (item is IDictionary<string, object?> dict)
                    list.Add(dict);
                else if (item is IDictionary rawDict)
                {
                    var converted = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                    foreach (DictionaryEntry de in rawDict)
                        if (de.Key is not null) converted[de.Key.ToString()!] = de.Value;
                    list.Add(converted);
                }
            }
        }
        return list;
    }

    private static int ReadIntProp(object? obj, string name)
    {
        var val = obj?.GetType().GetProperty(name)?.GetValue(obj);
        return val is int i ? i : val is long l ? (int)l : int.TryParse(val?.ToString(), out var p) ? p : 0;
    }

    private static bool ReadBoolProp(object? obj, string name)
        => obj?.GetType().GetProperty(name)?.GetValue(obj) is true;

    private static string ReadStringProp(object? obj, string name)
        => obj?.GetType().GetProperty(name)?.GetValue(obj)?.ToString() ?? "";
}
