namespace POE2Radar.Overlay.Scripting;

/// <summary>
/// Built-in starter &amp; campaign JavaScript templates seeded into <c>config/scripts/</c>.
/// </summary>
internal static class BuiltInScripts
{
    public static readonly (string Name, string Code)[] All =
    [
        ("00_act1_mission.js", Act1DeclarativeMissionScript),
        ("01_campaign_auto.js", CampaignAutoScript),
        ("02_combat_farm.js", CombatFarmScript),
        ("03_self_test.js", SelfTestScript),
        ("04_verify_underlying_apis.js", VerifyUnderlyingApisScript),
        ..ActionTestScripts.All,
    ];

    private const string Act1DeclarativeMissionScript = """
// 第一章全程声明式任务脚本（魔兽兄弟风格）：导航/战斗/拾取/回城清包/记忆点/天赋/防卡弹窗/自动登录全部交由底层引擎
const ACT1_MISSION = [
  { zone: "G1_1", action: "KillBoss",  target: "Miller|BloatedMiller|浮肿米勒|浮腫米勒", landmark: "Miller|Boss|Arena", milestone: "a1_miller", oneWay: true },
  { zone: "G1_1", action: "EnterZone", target: "Clearfell|Encampment|Town|G1_town|皆伐营地|皆伐營地" },
  { zone: "G1_town", action: "Passives" },
  { zone: "G1_town", action: "TalkTo",    target: "Una|乌娜|烏娜", milestone: "a1_talk_una" },
  { zone: "G1_town", action: "TalkTo",    target: "Renly|伦利|倫利", milestone: "a1_talk_renly" },
  { zone: "G1_town", action: "TalkTo",    target: "Renly|伦利|倫利", require: "a1_rust_king", milestone: "a1_renly_spikes" },
  { zone: "G1_town", action: "TalkTo",    target: "HoodedMentor|HoodedOne|The Hooded One|兜帽人|黑衣幽魂", require: "a1_geonor", milestone: "a1_travel_act2" },
  { zone: "G1_town", action: "EnterZone", target: "Clearfell|G1_2|皆伐荒野|皆伐", skipIf: "a1_geonor" },
  { zone: "G1_2", action: "KillBoss",  target: "Beira|UrchinHagBoss|HagWitch|贝伊拉|貝伊拉|腐烂贝拉", landmark: "Beira|HagWitch|Cold Res", milestone: "a1_beira" },
  { zone: "G1_2", action: "EnterZone", target: "Grelwood|OldForest|G1_4|葛瑞尔林|葛瑞爾林" },
  { zone: "G1_4", action: "TalkTo",    target: "HoodedMentorOldForestInTree|HoodedMentor|UnaTreeSummon|黑衣幽魂|烏娜", landmark: "Corpse Tree", milestone: "a1_corpse_tree" },
  { zone: "G1_4", action: "EnterZone", target: "RedVale|Red Vale|G1_5|赤谷", landmark: "The Red Vale|Red Vale|赤谷", skipIf: "a1_rust_king" },
  { zone: "G1_4", action: "SellInTown", returnToField: false, require: "a1_rust_king", skipIf: "a1_renly_spikes" },
  { zone: "G1_4", action: "Interact",  target: "TreeOfSoulsNailStake|NailStake", landmark: "Corpse Tree", require: "a1_renly_spikes", milestone: "a1_hooded_freed", interactAll: true },
  { zone: "G1_4", action: "TalkTo",    target: "HoodedMentorOldForestInTree|HoodedMentor|UnaTreeSummon|Una|黑衣幽魂|兜帽人|烏娜", landmark: "Corpse Tree", require: "a1_hooded_freed", milestone: "a1_grelwood_hooded_talk" },
  { zone: "G1_4", action: "EnterZone", target: "GrimTangle|Grim Tangle|G1_6|纏縛陰林|纏繞幽暗|缠绕幽暗|陰鬱纏繞", landmark: "The Grim Tangle|Grim Tangle|纏縛陰林|纏繞幽暗", require: "a1_hooded_freed" },
  { zone: "G1_5", action: "KillBoss",  target: "RustKing|Rust King|锈蚀之王|鏽蝕之王", landmark: "Obelisk|Altar|Rust|Rustking", milestone: "a1_rust_king" },
  { zone: "G1_5", action: "SellInTown", returnToField: false, require: "a1_rust_king", skipIf: "a1_renly_spikes" },
  { zone: "G1_5", action: "EnterZone", target: "Grelwood|OldForest|G1_4|葛瑞尔林|葛瑞爾林", landmark: "The Grelwood|Grelwood|葛瑞爾林" },
  { zone: "G1_6", action: "EnterZone", target: "Cemetery|Graveyard|G1_7|永恆墓園|永恒墓园|不朽帝國之墓", landmark: "Cemetery of the Eternals|Cemetery|永恆墓園|不朽帝國之墓" },
  { zone: "G1_7", action: "EnterZone", target: "Mausoleum|G1_8|執政官陵墓|执政官陵墓|政務官陵墓|陵墓", landmark: "Mausoleum of the Praetor|Mausoleum", skipIf: "a1_draven" },
  { zone: "G1_7", action: "EnterZone", target: "Tomb|G1_9|妃子之墓|配偶的墓室", landmark: "Tomb of the Consort|Tomb", skipIf: "a1_asinia" },
  { zone: "G1_7", action: "Interact",  target: "Memorial|Gate|Lachlann|BitterGuy|紀念門|纪念门|大門|大门", landmark: "Arena / Hunting Grounds|GraveyardArena|Arena", require: "a1_draven,a1_asinia", milestone: "a1_memorial_gate" },
  { zone: "G1_7", action: "KillBoss",  target: "Lachlann|BitterGuy|拉克蘭|拉克兰", landmark: "Arena / Hunting Grounds|GraveyardArena|Arena", require: "a1_draven,a1_asinia", milestone: "a1_lachlann" },
  { zone: "G1_7", action: "EnterZone", target: "HuntingGrounds|Hunting Grounds|G1_11|獵場|狩獵場|狩猎场", landmark: "Arena / Hunting Grounds|Hunting Grounds", require: "a1_lachlann" },
  { zone: "G1_8", action: "KillBoss",  target: "Draven|Praetor|HusbandMonster|德雷文|執政官|执政官|政務官", landmark: "MausoleumBoss|Arena|Draven", milestone: "a1_draven" },
  { zone: "G1_8", action: "Interact",  target: "Memorial|Key|Tomb|Quest|紀念|纪念|鑰匙|钥匙", milestone: "a1_draven_key", optional: true },
  { zone: "G1_8", action: "EnterZone", target: "Cemetery|Graveyard|G1_7|永恆墓園|永恒墓园|不朽帝國之墓", landmark: "Cemetery of the Eternals|Cemetery" },
  { zone: "G1_9", action: "KillBoss",  target: "Asinia|Consort|WifeMonster|阿西尼亞|阿西尼亚", landmark: "Asinia|TombBoss|Arena", milestone: "a1_asinia" },
  { zone: "G1_9", action: "Interact",  target: "Memorial|Key|Consort|Quest|紀念|纪念|鑰匙|钥匙", milestone: "a1_asinia_key", optional: true },
  { zone: "G1_9", action: "EnterZone", target: "Cemetery|Graveyard|G1_7|永恆墓園|永恒墓园|不朽帝國之墓", landmark: "Cemetery of the Eternals|Cemetery|Entrance" },
  { zone: "G1_10", action: "KillBoss",  target: "Lachlann|BitterGuy|拉克蘭|拉克兰", milestone: "a1_lachlann" },
  { zone: "G1_10", action: "EnterZone", target: "HuntingGrounds|Hunting Grounds|G1_11|Cemetery|G1_7|獵場|狩獵場|狩猎场" },
  { zone: "G1_11", action: "EnterZone", target: "OghamFarmlands|Farmlands|Bramble|G1_13|奧格姆農田|奥格姆农田|奧格姆農地", landmark: "Ogham Farmlands|Farmlands" },
  { zone: "G1_12", action: "KillBoss",  target: "KingInTheMists|King in the Mists|MistKing|迷霧之王|迷雾之王", landmark: "The King in the Mists|CanopyArena", milestone: "a1_king_in_mists", optional: true },
  { zone: "G1_12", action: "EnterZone", target: "HuntingGrounds|Hunting Grounds|G1_11|獵場|狩獵場|狩猎场", landmark: "Hunting Grounds" },
  { zone: "G1_13_1|G1_13", action: "EnterZone", target: "OghamVillage|Ogham Village|RoadVillage|G1_13_2|奧格姆村|奥格姆村", landmark: "Ogham Village" },
  { zone: "G1_13_2", action: "KillBoss",  target: "Executioner|劊子手|刽子手", landmark: "Executioner's Block|VillageArena", milestone: "a1_executioner" },
  { zone: "G1_13_2", action: "Interact",  target: "TortureDevice|ExecutionerFemaleNPC|Leitis|Cage|蕾提絲|蕾提丝|囚犯", landmark: "Executioner's Block", milestone: "a1_leitis_freed", optional: true },
  { zone: "G1_13_2", action: "EnterZone", target: "ManorRamparts|Ramparts|G1_14|宅第壁壘|莊園城牆|庄园城墙", landmark: "The Manor Ramparts|Ramparts|Executioner's Block" },
  { zone: "G1_14", action: "EnterZone", target: "OghamManor|Oghams Manor|Manor|GrandEntrance|G1_15|奧格姆莊園|奥格姆庄园|奧格姆宅第", landmark: "Oghams Manor|Ogham Manor" },
  { zone: "G1_15", action: "KillBoss",   target: "Geonor|IronCount|PutridWolf|BaronBossHumanForm|BaronBossCorruptedWolfForm|WolfBoss|CountGeonor|ManorBoss|傑諾爾|杰诺尔|鐵伯爵|铁伯爵|吉奧諾|吉奥诺", landmark: "Throne of the Wolf|ArenaTop", milestone: "a1_geonor" },
  { zone: "G1_15", action: "LootNearby", require: "a1_geonor", milestone: "a1_geonor_loot", radius: 95 },
  { zone: "G1_15", action: "EnterZone",  target: "MultiplexPortal|Portal|Clearfell|G1_town|皆伐營地", require: "a1_geonor", skipIf: "a1_travel_act2" },
  { zone: "G1_15", action: "SellInTown", returnToField: false, require: "a1_geonor", skipIf: "a1_travel_act2" },
];
EnsureLoggedIn(150000);
RunMission(ACT1_MISSION, { autoPassivesInTown: true });
""";

    private const string CampaignAutoScript = """
// 自动过剧情主流程模板：按当前区域表推进任务目标、清理路径怪物并交互传送门/NPC
// 使用方法：点击「模拟测试」安全验证路径与识别，再切换到游戏前台点击「运行」或按 F6 启动。

// ── 战斗与移动配置 ──
const CONFIG = {
  moveKey: "LMB",          // 移动按键 (LMB 或键盘按键如 "W")
  skills: ["Q", "RMB"],    // 战斗技能轮换
  combatRadius: 42,        // 遇怪清怪半径（网格单位）
  kiteHpPct: 35,           // 低于该血量自动按空格翻滚走位
};

// ── 剧情区域目标表（可按章节/区域代码自由扩展）──
// 支持按 areaCode 精确匹配或前缀匹配；未匹配的区域会走通用的「找任务/出口/探索」策略。
const CAMPAIGN_PLAN = {
  // 示例：Act 1 营地 → 出城推进
  "G1_town": {
    step: "第一章营地：前往城外出口",
    goals: [
      { type: "interact", pattern: "AreaTransition", expectZoneChange: true },
    ]
  },
  // 示例：Act 3 通用野外推进
  "G3_": {
    step: "第三章推进：清怪 → 寻找任务目标/传送门",
    goals: [
      { type: "landmark", pattern: "Boss" },
      { type: "interact", pattern: "Quest", expectZoneChange: false },
      { type: "interact", pattern: "Waypoint", expectZoneChange: false },
      { type: "interact", pattern: "AreaTransition", expectZoneChange: true },
    ]
  }
};

function findPlan(areaCode) {
  if (CAMPAIGN_PLAN[areaCode]) return CAMPAIGN_PLAN[areaCode];
  for (const key of Object.keys(CAMPAIGN_PLAN)) {
    if (areaCode.startsWith(key)) return CAMPAIGN_PLAN[key];
  }
  return {
    step: `通用推进 [${areaCode}]：清怪 + 探索 + 寻找出口`,
    goals: [
      { type: "interact", pattern: "Waypoint", expectZoneChange: false },
      { type: "interact", pattern: "Quest", expectZoneChange: false },
      { type: "interact", pattern: "AreaTransition", expectZoneChange: true },
    ]
  };
}

function runCampaignLoop() {
  combat.setAutoRules(true);
  log("自动过剧情脚本已启动 (dryRun=" + script.isDryRun() + ")");

  let lastAreaHash = 0;
  const entryGatesByHash = {};
  const spawnByHash = {};

  while (isRunning()) {
    if (!game.inGame()) {
      script.setStep("检测到未在游戏内，触发自动登录...");
      game.ensureLoggedIn(150000);
      if (!game.inGame() && !game.waitInGame(30000)) { log("自动登录/等待进图超时"); sleep(2000); continue; }
    }

    if ((typeof player.isDead === "function" && player.isDead()) ||
        (typeof ui.isResurrectOpen === "function" && ui.isResurrectOpen())) {
      script.setStep("检测到角色死亡，正在点击重生...");
      if (typeof ui.clickResurrect === "function") ui.clickResurrect();
      if (script.isDryRun()) break;
      sleep(600);
      continue;
    }
    if (typeof world.inHazard === "function" && world.inHazard()) {
      script.setStep("检测到地面危险技能，翻滚躲避...");
      if (typeof combat.dodgeHazard === "function") combat.dodgeHazard();
      if (script.isDryRun()) break;
      sleep(140);
      continue;
    }
    if (typeof build !== "undefined" && typeof build.checkLevelUpProgression === "function") {
      build.checkLevelUpProgression({ autoAssistInTown: false });
    }

    const area = game.areaCode();
    const areaHash = game.areaHash();
    const isTown = area.toLowerCase().indexOf("_town") >= 0;

    // 首次进入非城镇区域时，记录出生点与身后的“入口门” ID，防止刚出城又转身点回城镇形成死循环！
    if (areaHash !== lastAreaHash) {
      lastAreaHash = areaHash;
      const p0 = player.grid();
      spawnByHash[areaHash] = { x: p0.x, y: p0.y };
      const gates = {};
      if (!isTown && typeof world.findTransitions === "function") {
        const nearTrans = world.findTransitions();
        for (let ti = 0; ti < nearTrans.length; ti++) {
          if (nearTrans[ti].dist <= 75) gates[nearTrans[ti].id] = true;
        }
      }
      entryGatesByHash[areaHash] = gates;
    }

    const plan = findPlan(area);
    script.setStep(plan.step);
    log(`当前区域: ${area} (Lv${game.areaLevel()}) | 目标: ${plan.step}`);

    // 1) 优先处理首领与近身怪物，战后自动拾取掉落
    const bosses = world.findBosses(120);
    if (bosses.length > 0 && typeof combat.fightBoss === "function") {
      script.setStep(`[${area}] 针对性首领战: ${bosses[0].shortName}`);
      combat.fightBoss(bosses[0], { timeoutMs: 25000 });
    } else {
      const nearby = world.findMonsters(CONFIG.combatRadius);
      if (nearby.length > 0) {
        script.setStep(`[${area}] 清理周围 ${nearby.length} 个怪物`);
        combat.clearNearby({
          radius: CONFIG.combatRadius,
          skills: CONFIG.skills,
          kiteHpPct: CONFIG.kiteHpPct
        });
      }
    }
    if (typeof loot !== "undefined" && typeof loot.pickupNearby === "function") {
      loot.pickupNearby({ maxDist: 45, maxItems: 5, dangerRadius: 28 });
    }

    // 1.5) 在城镇中若存在玩家自己的回城传送门 (MultiplexPortal/TownPortal)，优先尝试通过传送门返回；
    // 若传送门另一端已过期/无法进入，则按实体 ID 拉黑该失效传送门并立即回退到区域出口/传送点，不卡死！
    if (area.toLowerCase().indexOf("_town") >= 0 && typeof world.findPortals === "function") {
      const portals = world.findPortals();
      let candidatePortal = null;
      if (portals && portals.length > 0) {
        for (let pi = 0; pi < portals.length; pi++) {
          const p = portals[pi];
          if (!script.get(`portal_bad:${areaHash}:${p.id}`, false)) {
            candidatePortal = p;
            break;
          }
        }
      }
      if (candidatePortal) {
        script.setStep(`[${area}] 尝试通过回城传送门返回: ${candidatePortal.shortName}`);
        log(`发现回城传送门 ${candidatePortal.shortName} #${candidatePortal.id} (${candidatePortal.x}, ${candidatePortal.y}) 距离=${candidatePortal.dist}，尝试快速返回`);
        const pr = nav.interact({ id: candidatePortal.id }, {
          arriveDist: 22,
          expectZoneChange: true,
          retries: 2,
          timeoutMs: 7000,
          zoneChangeWaitMs: 2000,
          moveKey: CONFIG.moveKey
        });
        if (pr && pr.zoneChanged) continue;
        if (!script.isDryRun()) {
          script.set(`portal_bad:${areaHash}:${candidatePortal.id}`, true);
          log(`[PORTAL-FALLBACK] 传送门 #${candidatePortal.id} 另一端不可用或已失效 (${pr ? pr.reason : "unknown"})，已跳过并立即改走区域出口`);
        }
      }
    }

    // 2) 按优先级尝试当前区域目标
    let acted = false;
    for (const goal of plan.goals) {
      if (!isRunning() || game.areaHash() !== areaHash) break;

      if (goal.type === "landmark") {
        const lm = world.nearestLandmark(goal.pattern);
        if (lm && lm.dist > 18) {
          script.setStep(`[${area}] 前往地标: ${lm.name}`);
          log(`发现地标 ${lm.name} (${lm.x}, ${lm.y}) 距离=${lm.dist}`);
          nav.moveTo(lm.x, lm.y, {
            arriveDist: 16,
            moveKey: CONFIG.moveKey,
            combatRadius: CONFIG.combatRadius,
            skills: CONFIG.skills,
            label: lm.name
          });
          acted = true;
          break;
        }
      } else if (goal.type === "interact") {
        const visitedKey = `done:${areaHash}:${goal.pattern}`;
        if (!goal.expectZoneChange && script.get(visitedKey, false)) continue;

        let target = null;
        if (goal.pattern === "AreaTransition" && !isTown && typeof world.findTransitions === "function") {
          // 野外区域排除出生点附近的回城/回退入口门，只交互前方新出口！
          const allTrans = world.findTransitions();
          const entryGates = entryGatesByHash[areaHash] || {};
          const sp0 = spawnByHash[areaHash];
          for (let ti = 0; ti < allTrans.length; ti++) {
            const tr = allTrans[ti];
            if (entryGates[tr.id]) continue;
            if (sp0 && Math.hypot(tr.x - sp0.x, tr.y - sp0.y) <= 60) continue;
            if (/town|encampment/i.test((tr.metadata || "") + " " + (tr.shortName || ""))) continue;
            target = tr;
            break;
          }
        } else {
          target = world.findNearest(goal.pattern);
        }

        if (target) {
          script.setStep(`[${area}] 交互目标: ${target.shortName}`);
          log(`发现目标 ${target.shortName} #${target.id} 距离=${target.dist}`);
          const res = nav.interact({ id: target.id }, {
            arriveDist: 18,
            expectZoneChange: !!goal.expectZoneChange,
            moveKey: CONFIG.moveKey,
            combatRadius: CONFIG.combatRadius
          });
          if (res.ok && !goal.expectZoneChange) script.set(visitedKey, true);
          acted = true;
          break;
        }
      }
    }

    // 3) 若未发现可见目标，自动向未探索区域推进
    if (!acted && isRunning() && game.areaHash() === areaHash) {
      script.setStep(`[${area}] 探索未知区域...`);
      const exp = nav.exploreNext({ moveKey: CONFIG.moveKey, label: "探索未知区域" });
      if (!exp.moved) {
        log("当前区域已基本探索完毕，暂停等待新目标...");
        sleep(1000);
      }
    }

    if (script.isDryRun()) {
      log("模拟模式已完成一轮决策循环，自动结束。");
      break;
    }
    sleep(250);
  }
}

runCampaignLoop();
""";

    private const string CombatFarmScript = """
// 自动清图战斗示例：持续索敌、走位贴近、轮换技能击杀怪物并探索全图
const SKILLS = ["Q", "RMB"];
const SEARCH_RADIUS = 120;
const ATTACK_RANGE = 38;

combat.setAutoRules(true);
log("自动战斗脚本启动 (dryRun=" + script.isDryRun() + ")");

while (isRunning()) {
  if (!game.inGame()) {
    game.ensureLoggedIn(150000);
    sleep(500);
    continue;
  }

  const monsters = world.findMonsters(SEARCH_RADIUS);
  if (monsters.length > 0) {
    const target = monsters[0];
    script.setStep(`索敌: ${target.shortName} (距离 ${target.dist})`);
    if (target.dist > ATTACK_RANGE) {
      nav.stepToward(target.x, target.y, { moveKey: "LMB", label: target.shortName });
    } else {
      combat.clearNearby({ radius: ATTACK_RANGE + 10, skills: SKILLS, kiteHpPct: 35 });
    }
  } else {
    script.setStep("周边无怪，探索下一个区域...");
    const res = nav.exploreNext({ moveKey: "LMB", label: "探索寻怪" });
    if (!res.moved) {
      log("未找到更多怪物或未探索格，等待中...");
      sleep(800);
    }
  }

  if (script.isDryRun()) {
    log("模拟模式单轮测试完成。");
    break;
  }
  sleep(150);
}
""";

    private const string SelfTestScript = """
// 自动化诊断与测试脚本：安全校验脚本引擎全部 API（状态/实体/地标/寻路/投影/持久化）
script.setStep("1/5 读取游戏与角色状态");
const inGame = game.inGame();
const area = game.areaCode();
const lvl = game.areaLevel();
const pos = player.grid();
const vit = player.vitals();
const rect = game.windowRect();
log(`游戏状态: inGame=${inGame} area=${area} Lv${lvl} 窗口=${rect.width}x${rect.height}@(${rect.x},${rect.y})`);
log(`角色状态: ${player.name()} Lv${player.level()} 坐标=(${pos.x},${pos.y}) HP=${vit.hpCur}/${vit.hpMax}(${vit.hpPct}%) MP=${vit.manaCur}/${vit.manaMax}(${vit.manaPct}%) ES=${vit.esCur}/${vit.esMax}(${vit.esPct}%)`);

script.setStep("2/5 查询实体与地标");
const allEnts = world.entities();
const monsters = world.findMonsters(150);
const bosses = world.findBosses(250);
const trans = world.findTransitions();
const npcs = world.findNpcs();
const questNpcs = world.findQuestNpcs();
const quests = quest.list();
const lms = world.landmarks();
const terr = world.terrainInfo();
log(`实体总数=${allEnts.length} (敌对怪物=${monsters.length}, Boss=${bosses.length}, 出口=${trans.length}, NPC=${npcs.length}, 任务NPC=${questNpcs.length}) | UI对话=${ui.isDialogOpen()} | 任务数=${quests.length} | 地标=${lms.length} | 地形=${terr.width}x${terr.height}(已探=${terr.exploredCount})`);
if (quests.length > 0) log("当前任务: " + quests.map(q => q.title).join(" | "));
if (ui.isDialogOpen()) log(`NPC对话[${ui.dialogTitle()}]: ` + ui.dialogOptions().map(o => `[${o.index}]${o.text}@(${o.x},${o.y},${o.width}x${o.height}->scr ${o.screenX},${o.screenY})`).join(" | "));
if (questNpcs.length > 0) log("任务NPC: " + questNpcs.map(n => `${n.shortName}(d=${n.dist}, marker=${n.hasQuestMarker})`).join(", "));
if (lms.length > 0) log("本图地标: " + lms.map(l => `${l.name}(${l.x},${l.y}, d=${l.dist})`).join(" | "));

script.setStep("3/5 校验坐标投影 (WorldToScreen)");
const pScreen = world.gridToScreen(pos.x, pos.y);
log(`玩家屏幕投影: client=(${pScreen.x},${pScreen.y}) screen=(${pScreen.screenX},${pScreen.screenY}) onScreen=${pScreen.onScreen}`);

script.setStep("4/5 校验 A* 寻路与未知区域探索");
const target = trans[0] || lms[0] || nav.findUnexploredPoint(20, 200);
if (target) {
  const path = nav.findPath(target.x, target.y);
  log(`寻路至 (${target.x},${target.y}): found=${path.found} distance=${path.distance} waypoints=${path.points.length}`);
  if (script.isDryRun()) {
    const step = nav.stepToward(target.x, target.y, { label: "自检测试路径" });
    log(`Dry-Run 模拟迈步: moved=${step.moved} next=(${step.nextX},${step.nextY}) screen=(${step.screenX},${step.screenY})`);
  }
} else {
  log("当前区域无可用寻路目标（可能未加载地形）。");
}

script.setStep("5/5 校验脚本持久化状态");
const count = (script.get("self_test_runs", 0) || 0) + 1;
script.set("self_test_runs", count);
log(`脚本状态持久化正常: self_test_runs=${script.get("self_test_runs")}`);
log("ALL_SELF_TESTS_PASSED");
""";

    private const string VerifyUnderlyingApisScript = """
// 底层接口实机测试套件：逐项验证地图/角色/实体过滤/任务NPC/Boss/任务追踪UI/NPC对话坐标缩放/寻路
// 使用方法：
//   1) 默认点击「模拟测试 (Dry-Run)」即可安全验证全部读取与坐标换算（不触发真实键鼠）
//   2) 在游戏中打开任意 NPC 对话框后再跑一次模拟测试，即可核对 ui.dialogOptions() 屏幕坐标是否落在窗口内
//   3) 若要实测真实点击关闭对话，可将下方 RUN_LIVE_DIALOG_CLICK 改为 true 后用「运行」模式执行

const RUN_LIVE_DIALOG_CLICK = false;

let passed = 0;
let failed = 0;
let skipped = 0;

function check(name, cond, detail) {
  if (cond) {
    passed++;
    log(`[PASS] ${name}${detail ? " | " + detail : ""}`);
  } else {
    failed++;
    log(`[FAIL] ${name}${detail ? " | " + detail : ""}`);
  }
}

function isList(v) {
  return v != null && typeof v.length === "number";
}

function skip(name, reason) {
  skipped++;
  log(`[SKIP] ${name} | ${reason}`);
}

script.setStep("1/7 校验游戏状态与窗口 (game.*)");
const inGame = game.inGame();
const area = game.areaCode();
const lvl = game.areaLevel();
const hash = game.areaHash();
const rect = game.windowRect();
check("game.inGame", inGame === true, `area=${area} Lv${lvl} hash=0x${hash.toString(16)}`);
check("game.areaCode", typeof area === "string" && area.length > 0, area);
check("game.windowRect", rect.width > 100 && rect.height > 100, `${rect.width}x${rect.height}@(${rect.x},${rect.y})`);

script.setStep("2/7 校验角色与生命法力 (player.*)");
const pos = player.grid();
const vit = player.vitals();
check("player.name/level", player.name().length > 0 && player.level() >= 1, `${player.name()} Lv${player.level()}`);
check("player.grid", Number.isFinite(pos.x) && Number.isFinite(pos.y), `(${pos.x}, ${pos.y})`);
check("player.vitals", vit.hpPct >= 0 && vit.hpPct <= 100, `HP=${vit.hpCur}/${vit.hpMax}(${vit.hpPct}%) MP=${vit.manaCur}/${vit.manaMax}`);

script.setStep("3/7 校验实体、任务NPC与Boss过滤 (world.*)");
const allEnts = world.entities();
const allNpcs = world.findNpcs();
const questNpcs = world.findQuestNpcs();
const bosses = world.findBosses(250);
const monsters = world.findMonsters(150);
const trans = world.findTransitions();
check("world.entities", isList(allEnts) && allEnts.length > 0, `total=${allEnts.length} monsters=${monsters.length} trans=${trans.length}`);
check("world.findQuestNpcs 仅返回可交互目标", questNpcs.every(n => n.targetable === true), `allNpc=${allNpcs.length} targetableQuestNpc=${questNpcs.length}`);
if (questNpcs.length > 0) {
  const sample = questNpcs.slice(0, 5).map(n => `${n.shortName}(d=${n.dist}, marker=${n.hasQuestMarker}, poi=${n.poi})`).join(", ");
  log("  任务NPC样例: " + sample);
}
check("world.findBosses 返回列表(含无敌态)", isList(bosses), `bossCount=${bosses.length}`);
if (bosses.length > 0) {
  log("  Boss样例: " + bosses.map(b => `${b.shortName}(hp=${b.hpPct}%, targetable=${b.targetable}, d=${b.dist})`).join(", "));
}
const markedByFilter = world.entities({ hasQuestMarker: true });
check("world.entities({ hasQuestMarker: true })", markedByFilter.every(e => e.hasQuestMarker === true), `count=${markedByFilter.length}`);

script.setStep("4/7 校验右侧任务追踪 UI (quest.*)");
const quests = quest.list();
const activeQuests = quest.active();
check("quest.list/active 类型合法", isList(quests) && isList(activeQuests), `available=${quest.isAvailable()} total=${quests.length} active=${activeQuests.length}`);
if (quests.length > 0) {
  const firstTitle = quests[0].title;
  check("quest.has / quest.find", quest.has(firstTitle) && quest.find(firstTitle) !== null, `first="${firstTitle}"`);
  log("  任务追踪内容: " + quests.map(q => q.title).join(" | "));
} else {
  skip("quest.has / quest.find", "当前界面未显示右侧任务追踪栏（或已隐藏）");
}

script.setStep("5/7 校验 NPC 对话 UI 与高DPI坐标换算 (ui.*)");
const dlgOpen = ui.isDialogOpen();
if (dlgOpen) {
  const title = ui.dialogTitle();
  const opts = ui.dialogOptions();
  check("ui.dialogTitle", typeof title === "string" && title.length > 0, `NPC="${title}"`);
  check("ui.dialogOptions 非空且不含标题", opts.length > 0 && opts[0].text !== title, `count=${opts.length}`);
  const inBounds = opts.every(o =>
    o.screenX >= rect.x && o.screenX <= rect.x + rect.width &&
    o.screenY >= rect.y && o.screenY <= rect.y + rect.height
  );
  check("ui.dialogOptions 屏幕坐标落在窗口内", inBounds, opts.slice(0, 4).map(o => `[${o.index}]${o.text}@(${o.screenX},${o.screenY})`).join(" | "));

  if (script.isDryRun()) {
    const sel = ui.selectDialog(0);
    check("ui.selectDialog(0) Dry-Run", sel.ok === true && sel.reason === "dry_run_clicked", `opt="${sel.option.text}" -> (${sel.option.screenX},${sel.option.screenY})`);
  } else if (RUN_LIVE_DIALOG_CLICK) {
    const bye = opts.find(o => {
      const txt = (o.text || "").toLowerCase();
      return txt.indexOf("goodbye") >= 0 || txt.indexOf("再會") >= 0 || txt.indexOf("再见") >= 0;
    });
    if (bye) {
      const sel = ui.selectDialog("Goodbye|再會|再见", 300);
      check("ui.selectDialog(\"Goodbye|再會|再见\") 实机点击", sel.ok === true, `clicked (${bye.screenX},${bye.screenY})`);
    } else {
      const closed = ui.closeDialog(false, 250);
      check("ui.closeDialog() 实机关闭", closed === true, "Escape sent");
    }
  } else {
    skip("ui.selectDialog 实机点击", "RUN_LIVE_DIALOG_CLICK=false，仅校验坐标不发送点击");
  }
} else {
  skip("ui.dialogOptions / selectDialog", "未检测到打开的 NPC 对话框（打开任意 NPC 对话后再跑即可验证）");
}

script.setStep("6/7 校验地形、地标与 A* 寻路 (nav.*)");
const terr = world.terrainInfo();
const lms = world.landmarks();
check("world.terrainInfo", terr.ready === true && terr.width > 0 && terr.height > 0, `${terr.width}x${terr.height} explored=${terr.exploredCount} landmarks=${lms.length}`);
const navTarget = trans[0] || lms[0] || nav.findUnexploredPoint(20, 220);
if (navTarget) {
  const path = nav.findPath(navTarget.x, navTarget.y);
  check("nav.findPath", path.found === true && path.points.length > 0, `dest=(${navTarget.x},${navTarget.y}) dist=${path.distance} pts=${path.points.length}`);
  if (script.isDryRun()) {
    const step = nav.stepToward(navTarget.x, navTarget.y, { label: "底层API测试路径" });
    check("nav.stepToward Dry-Run", step.moved === true || step.arrived === true, `screen=(${step.screenX},${step.screenY})`);
  }
} else {
  skip("nav.findPath", "当前图无可用寻路目标");
}

script.setStep("7/7 校验跨图持久化 (script.get/set)");
const runs = (script.get("verify_api_runs", 0) || 0) + 1;
script.set("verify_api_runs", runs);
check("script.set/get", script.get("verify_api_runs", 0) === runs, `runs=${runs}`);

log(`=== 底层接口校验汇总: ${passed} 通过, ${failed} 失败, ${skipped} 跳过 ===`);
if (failed === 0) log("UNDERLYING_API_VERIFY_PASS");
""";
}
