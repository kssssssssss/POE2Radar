using System.Collections;
using POE2Radar.Core.Game;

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
        "Continue|Accept|Complete|Reward|Take|Help|Talk|繼續|继续|接受|完成|獎勵|奖励|交付|領取|领取";
    private const string DefaultDialogClosePattern =
        "Goodbye|Farewell|Leave|Close|再會|再見|再见|離開|离开|關閉|关闭";

    private readonly ScriptHostContext _ctx;
    private readonly GameApi _game;
    private readonly PlayerApi _player;
    private readonly WorldApi _world;
    private readonly NavApi _nav;
    private readonly CombatApi _combat;
    private readonly UiApi _ui;
    private readonly LootApi _loot;
    private readonly BuildApi _build;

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
        var timeoutMs = ScriptHostContext.OptInt(opts, "timeoutMs", 90_000);
        var combatRadius = ScriptHostContext.OptDouble(opts, "combatRadius", 42.0);
        var autoLoot = ScriptHostContext.OptBool(opts, "autoLoot", true);
        var searchRadius = ScriptHostContext.OptDouble(opts, "searchRadius", 240.0);
        var deadline = _ctx.Clock.UtcNow.AddMilliseconds(Math.Max(2000, timeoutMs));
        var startHash = _ctx.Snap().AreaHash;
        var landmarkTried = false;

        _ctx.SetStep($"[Mission] 击杀首领: {bossPattern}");
        _ctx.Log($"[MISSION] KillBoss(\"{bossPattern}\") 启动");

        while (_ctx.IsRunning() && _ctx.Clock.UtcNow <= deadline)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            if (!EnsureAliveAndCleanModal("KillBoss"))
                return new { ok = false, defeated = false, skipped = false, reason = "player_died" };

            var s = _ctx.Snap();
            if (!s.InGame || (startHash != 0 && s.AreaHash != startHash))
                return new { ok = false, defeated = false, skipped = false, reason = "zone_changed" };

            // 1) Check if target Boss is already in live AOI
            var boss = FindMatchingBoss(bossPattern, searchRadius);
            if (boss is not null)
            {
                var fightOpts = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["searchRadius"] = searchRadius,
                    ["timeoutMs"] = Math.Min(60_000, Math.Max(8000, (int)(deadline - _ctx.Clock.UtcNow).TotalMilliseconds)),
                    ["autoLootAfterKill"] = autoLoot,
                    ["caller"] = $"mission.killBoss:{bossPattern}",
                };
                var res = _combat.fightBoss(boss, fightOpts);
                var defeated = ReadBoolProp(res, "defeated");
                if (defeated)
                {
                    MarkMilestoneDone(milestone);
                    _ctx.Log($"[MISSION] KillBoss(\"{bossPattern}\") 完成！");
                    return new { ok = true, defeated = true, skipped = false, reason = "boss_defeated", fight = res };
                }

                if (_ctx.DryRun)
                    return new { ok = true, defeated = false, skipped = false, reason = "dry_run_preview", fight = res };

                var reason = ReadStringProp(res, "reason");
                if (reason is "player_died" or "zone_changed")
                    return new { ok = false, defeated = false, skipped = false, reason, fight = res };

                _ctx.Sleep(180);
                continue;
            }

            // 2) Clear immediate blocking monsters before advancing
            if (combatRadius > 0 && _world.findMonsters(Math.Min(combatRadius, 36.0)).Length > 0)
            {
                _combat.clearNearby(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["radius"] = combatRadius,
                    ["timeoutMs"] = 10_000,
                    ["caller"] = "mission.killBoss.clear",
                });
                if (_ctx.DryRun)
                    return new { ok = true, defeated = false, skipped = false, reason = "dry_run_preview" };
                continue;
            }

            // 3) Direct known-map Landmark routing when Boss arena tile is known
            if (!landmarkTried && !string.IsNullOrWhiteSpace(landmarkPattern))
            {
                var lm = _world.nearestLandmark(landmarkPattern);
                if (lm is not null)
                {
                    landmarkTried = true;
                    _ctx.Log($"[MISSION] 已知地图直达地标 {lm.name} ({lm.x},{lm.y}) 寻找首领");
                    _nav.moveTo(lm.x, lm.y, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["arriveDist"] = 22.0,
                        ["combatRadius"] = combatRadius,
                        ["timeoutMs"] = 25_000,
                        ["label"] = $"BossLM:{lm.name}",
                    });
                    if (_ctx.DryRun)
                        return new { ok = true, defeated = false, skipped = false, reason = "dry_run_preview" };
                    continue;
                }
            }

            // 4) Known-Map AOI Watchman Route sweep until Boss enters server AOI bubble
            var exp = _nav.exploreNext(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["label"] = $"FindBoss:{bossPattern}",
            });
            if (_ctx.DryRun)
                return new { ok = true, defeated = false, skipped = false, reason = "dry_run_preview" };
            if (!ReadBoolProp(exp, "moved"))
                return new { ok = false, defeated = false, skipped = false, reason = "boss_not_found_after_coverage" };

            _ctx.Sleep(140);
        }

        return new { ok = false, defeated = false, skipped = false, reason = "timeout" };
    }

    /// <summary>
    /// Declarative verb: navigate to an entity pattern, static Landmark, or {x, y} coordinates
    /// using the known memory map (Landmark -> AOI Watchman Route) with combat &amp; modal handling.
    /// </summary>
    public object navTo(object target, IDictionary<string, object?>? opts = null)
    {
        var arriveDist = ScriptHostContext.OptDouble(opts, "arriveDist", 16.0);
        var combatRadius = ScriptHostContext.OptDouble(opts, "combatRadius", 38.0);
        var timeoutMs = ScriptHostContext.OptInt(opts, "timeoutMs", 45_000);
        var deadline = _ctx.Clock.UtcNow.AddMilliseconds(Math.Max(1500, timeoutMs));

        if (!EnsureAliveAndCleanModal("NavTo"))
            return new { ok = false, arrived = false, reason = "player_died" };

        // Direct coordinate form: NavTo({ x: 100, y: 200 })
        if (target is IDictionary<string, object?> coords && coords.ContainsKey("x") && coords.ContainsKey("y"))
        {
            var gx = ScriptHostContext.OptDouble(coords, "x", 0);
            var gy = ScriptHostContext.OptDouble(coords, "y", 0);
            _ctx.SetStep($"[Mission] 前往坐标 ({gx:F0},{gy:F0})");
            var mr = _nav.moveTo(gx, gy, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["arriveDist"] = arriveDist,
                ["combatRadius"] = combatRadius,
                ["timeoutMs"] = timeoutMs,
                ["label"] = $"NavTo({gx:F0},{gy:F0})",
            });
            var arr = ReadBoolProp(mr, "arrived");
            return new { ok = arr || _ctx.DryRun, arrived = arr, reason = ReadStringProp(mr, "reason") };
        }

        var pattern = target?.ToString() ?? "";
        if (string.IsNullOrWhiteSpace(pattern))
            return new { ok = false, arrived = false, reason = "empty_target" };

        _ctx.SetStep($"[Mission] 导航至: {pattern}");
        var startHash = _ctx.Snap().AreaHash;
        var landmarkTried = false;

        while (_ctx.IsRunning() && _ctx.Clock.UtcNow <= deadline)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            if (!EnsureAliveAndCleanModal("NavTo"))
                return new { ok = false, arrived = false, reason = "player_died" };
            var s = _ctx.Snap();
            if (!s.InGame || (startHash != 0 && s.AreaHash != startHash))
                return new { ok = false, arrived = false, reason = "zone_changed" };

            var ent = _world.findNearest(pattern);
            if (ent is not null)
            {
                if (ent.dist <= arriveDist)
                    return new { ok = true, arrived = true, reason = "arrived", entity = ent };

                var mr = _nav.moveToEntity(pattern, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["arriveDist"] = arriveDist,
                    ["combatRadius"] = combatRadius,
                    ["timeoutMs"] = Math.Min(25_000, Math.Max(4000, (int)(deadline - _ctx.Clock.UtcNow).TotalMilliseconds)),
                });
                var arr = ReadBoolProp(mr, "arrived");
                if (arr || _ctx.DryRun)
                    return new { ok = true, arrived = arr, reason = ReadStringProp(mr, "reason"), entity = ent };
            }

            if (!landmarkTried)
            {
                var lm = _world.nearestLandmark(pattern);
                if (lm is not null)
                {
                    landmarkTried = true;
                    var mr = _nav.moveTo(lm.x, lm.y, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["arriveDist"] = Math.Max(arriveDist, 18.0),
                        ["combatRadius"] = combatRadius,
                        ["timeoutMs"] = 25_000,
                        ["label"] = $"NavLM:{lm.name}",
                    });
                    var arr = ReadBoolProp(mr, "arrived");
                    if (arr && _world.findNearest(pattern) is null)
                        return new { ok = true, arrived = true, reason = "arrived_landmark", landmark = lm };
                    if (_ctx.DryRun)
                        return new { ok = true, arrived = arr, reason = "dry_run_preview", landmark = lm };
                    continue;
                }
            }

            if (combatRadius > 0 && _world.findMonsters(Math.Min(combatRadius, 34.0)).Length > 0)
            {
                _combat.clearNearby(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["radius"] = combatRadius,
                    ["timeoutMs"] = 10_000,
                    ["caller"] = "mission.navTo.clear",
                });
                if (_ctx.DryRun) return new { ok = true, arrived = false, reason = "dry_run_preview" };
                continue;
            }

            var exp = _nav.exploreNext(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["label"] = $"NavSearch:{pattern}",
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

        var navRes = navTo(npcPattern, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["arriveDist"] = 20.0,
            ["combatRadius"] = ScriptHostContext.OptDouble(opts, "combatRadius", 28.0),
            ["timeoutMs"] = ScriptHostContext.OptInt(opts, "timeoutMs", 30_000),
        });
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
        if (ReadBoolProp(ir, "ok"))
        {
            var waitUntil = _ctx.Clock.UtcNow.AddMilliseconds(1200);
            while (_ctx.Clock.UtcNow < waitUntil && !_ui.isDialogOpen())
                _ctx.Sleep(100);

            for (int i = 0; i < maxClicks && _ui.isDialogOpen(); i++)
            {
                if (ReadBoolProp(_ui.selectDialog(optionPattern, 240), "ok"))
                {
                    clickedOptions++;
                    continue;
                }
                if (ReadBoolProp(_ui.selectDialog(DefaultDialogClosePattern, 180), "ok"))
                    break;
                _ui.closeDialog();
                break;
            }
            if (_ui.isDialogOpen())
                _ui.closeDialog();

            MarkMilestoneDone(milestone);
            return new { ok = true, skipped = false, clickedOptions, reason = "talked" };
        }

        return new { ok = false, skipped = false, clickedOptions, reason = ReadStringProp(ir, "reason") };
    }

    /// <summary>
    /// Declarative verb: navigate to and interact with a quest object, chest, shrine, or waypoint.
    /// </summary>
    public object interact(string pattern, IDictionary<string, object?>? opts = null)
    {
        var milestone = ScriptHostContext.OptString(opts, "milestone", "");
        if (IsMilestoneDone(milestone))
            return new { ok = true, skipped = true, reason = "milestone_already_done" };

        _ctx.SetStep($"[Mission] 交互目标: {pattern}");
        var navRes = navTo(pattern, opts);
        if (!ReadBoolProp(navRes, "ok"))
            return new { ok = false, skipped = false, reason = "target_not_found" };
        if (_ctx.DryRun)
            return new { ok = true, skipped = false, reason = "dry_run_preview" };

        var ir = _nav.interact(pattern, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["arriveDist"] = ScriptHostContext.OptDouble(opts, "arriveDist", 18.0),
            ["expectZoneChange"] = ScriptHostContext.OptBool(opts, "expectZoneChange", false),
            ["combatRadius"] = ScriptHostContext.OptDouble(opts, "combatRadius", 36.0),
            ["timeoutMs"] = ScriptHostContext.OptInt(opts, "timeoutMs", 15_000),
        });
        var ok = ReadBoolProp(ir, "ok");
        if (ok) MarkMilestoneDone(milestone);
        return new { ok, skipped = false, reason = ReadStringProp(ir, "reason"), result = ir };
    }

    /// <summary>
    /// Declarative verb: locate an AreaTransition (entity -> landmark -> AOI Watchman Route) and enter the next zone.
    /// </summary>
    public object enterZone(string transitionPattern, IDictionary<string, object?>? opts = null)
    {
        _ctx.SetStep($"[Mission] 切换区域: {transitionPattern}");
        var startHash = _ctx.Snap().AreaHash;
        var navRes = navTo(transitionPattern, new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["arriveDist"] = 22.0,
            ["combatRadius"] = ScriptHostContext.OptDouble(opts, "combatRadius", 38.0),
            ["timeoutMs"] = ScriptHostContext.OptInt(opts, "timeoutMs", 45_000),
        });
        if (!ReadBoolProp(navRes, "ok"))
            return new { ok = false, zoneChanged = false, reason = "transition_not_found" };
        if (_ctx.DryRun)
            return new { ok = true, zoneChanged = false, reason = "dry_run_preview" };

        var ir = _nav.interact(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["category"] = "Transition",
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

    public object lootNearby(IDictionary<string, object?>? opts = null)
        => _loot.pickupNearby(opts);

    public object allocatePassives(IDictionary<string, object?>? opts = null)
        => _build.autoAllocatePassives(opts);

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

        var maxPasses = ScriptHostContext.OptInt(opts, "maxPasses", _ctx.DryRun ? 1 : 40);
        var autoPassivesInTown = ScriptHostContext.OptBool(opts, "autoPassivesInTown", true);
        var executed = 0;
        var completed = 0;

        for (int pass = 0; pass < maxPasses && _ctx.IsRunning(); pass++)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            EnsureAliveAndCleanModal("RunMission");

            var areaCode = _game.areaCode();
            if (autoPassivesInTown
                && areaCode.Contains("town", StringComparison.OrdinalIgnoreCase)
                && _build.hasUnspentPassives())
            {
                _build.autoAllocatePassives();
            }

            var didStep = false;
            for (int i = 0; i < steps.Count && _ctx.IsRunning(); i++)
            {
                var step = steps[i];
                var milestone = ScriptHostContext.OptString(step, "milestone", "");
                if (IsMilestoneDone(milestone))
                    continue;

                var zoneFilter = ScriptHostContext.OptString(step, "zone", "");
                if (!string.IsNullOrWhiteSpace(zoneFilter)
                    && !ScriptHostContext.MatchesPattern(areaCode, zoneFilter))
                    continue;

                var action = ScriptHostContext.OptString(step, "action", "");
                var target = step.TryGetValue("target", out var tv) ? tv : null;
                var targetStr = target?.ToString() ?? "";

                object stepRes = action.ToLowerInvariant() switch
                {
                    "killboss" => killBoss(targetStr, step),
                    "navto" => navTo(target ?? targetStr, step),
                    "talkto" => talkTo(targetStr, step),
                    "interact" => interact(targetStr, step),
                    "enterzone" => enterZone(targetStr, step),
                    "loot" or "lootnearby" => lootNearby(step),
                    "passives" or "allocatepassives" => allocatePassives(step),
                    _ => new { ok = false, reason = $"unknown_action:{action}" },
                };

                executed++;
                didStep = true;
                if (ReadBoolProp(stepRes, "ok"))
                    completed++;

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

    private bool EnsureAliveAndCleanModal(string caller)
    {
        if (_player.isDead() || _ui.isResurrectOpen())
        {
            _ctx.Log($"[MISSION] 检测到角色死亡，尝试自动复活 ({caller})");
            _ui.clickResurrect();
            if (!_ctx.DryRun) _ctx.Sleep(450);
            if (_player.isDead()) return false;
        }
        _ctx.DismissBlockingModalIfOpen($"mission:{caller}");
        return true;
    }

    private ScriptEntity? FindMatchingBoss(string pattern, double searchRadius)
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
        if (!string.IsNullOrWhiteSpace(pattern))
        {
            var named = _world.findNearest(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["category"] = "Monster",
                ["pattern"] = pattern,
                ["alive"] = true,
                ["maxDist"] = searchRadius,
            });
            if (named is not null)
                return named;
        }
        return null;
    }

    private bool IsMilestoneDone(string milestone)
    {
        if (string.IsNullOrWhiteSpace(milestone)) return false;
        var val = _ctx.Storage.GetState($"mission:{milestone}", false);
        return val is true || string.Equals(val?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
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

    private static bool ReadBoolProp(object? obj, string name)
        => obj?.GetType().GetProperty(name)?.GetValue(obj) is true;

    private static string ReadStringProp(object? obj, string name)
        => obj?.GetType().GetProperty(name)?.GetValue(obj)?.ToString() ?? "";
}
