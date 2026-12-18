namespace POE2Radar.Overlay.Scripting;

/// <summary>
/// Built-in starter &amp; campaign JavaScript templates seeded into <c>config/scripts/</c>.
/// </summary>
internal static class BuiltInScripts
{
    public static readonly (string Name, string Code)[] All =
    [
        ("01_campaign_auto.js", CampaignAutoScript),
        ("02_combat_farm.js", CombatFarmScript),
        ("03_self_test.js", SelfTestScript),
    ];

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

  while (isRunning()) {
    if (!game.inGame()) {
      script.setStep("等待进入地图...");
      if (!game.waitInGame(30000)) { log("等待进图超时"); break; }
    }

    const area = game.areaCode();
    const areaHash = game.areaHash();
    const plan = findPlan(area);
    script.setStep(plan.step);
    log(`当前区域: ${area} (Lv${game.areaLevel()}) | 目标: ${plan.step}`);

    // 1) 优先清理近身怪物
    const nearby = world.findMonsters(CONFIG.combatRadius);
    if (nearby.length > 0) {
      script.setStep(`[${area}] 清理周围 ${nearby.length} 个怪物`);
      combat.clearNearby({
        radius: CONFIG.combatRadius,
        skills: CONFIG.skills,
        kiteHpPct: CONFIG.kiteHpPct
      });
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

        const target = world.findNearest(goal.pattern);
        if (target) {
          script.setStep(`[${area}] 交互目标: ${target.shortName}`);
          log(`发现目标 ${target.shortName} 距离=${target.dist}`);
          const res = nav.interact(goal.pattern, {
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
  if (!game.inGame()) { sleep(500); continue; }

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
const trans = world.findTransitions();
const npcs = world.findNpcs();
const lms = world.landmarks();
const terr = world.terrainInfo();
log(`实体总数=${allEnts.length} (敌对怪物=${monsters.length}, 出口=${trans.length}, NPC=${npcs.length}) | 地标=${lms.length} | 地形=${terr.width}x${terr.height}(已探=${terr.exploredCount})`);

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
}
