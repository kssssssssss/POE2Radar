namespace POE2Radar.Overlay.Scripting;

/// <summary>
/// Standalone per-action live verification scripts (<c>test_01_*.js</c> .. <c>test_09_*.js</c>)
/// so each underlying engine verb (<c>AllocatePassives</c>, <c>NavTo</c>/Known-Map Coverage,
/// <c>TalkTo</c>, <c>Interact</c>, <c>EnterZone</c>, <c>combat.clearNearby</c>, <c>KillBoss</c>,
/// <c>LootNearby</c>, Global Modal Guard &amp; Focus) can be tested in isolation in the live game.
/// </summary>
internal static class ActionTestScripts
{
    public static readonly (string Name, string Code)[] All =
    [
        ("test_01_action_passives.js", Test01Passives),
        ("test_02_action_nav_knownmap.js", Test02NavKnownMap),
        ("test_03_action_talkto.js", Test03TalkTo),
        ("test_04_action_interact.js", Test04Interact),
        ("test_05_action_enterzone.js", Test05EnterZone),
        ("test_06_action_clear_and_dodge.js", Test06ClearAndDodge),
        ("test_07_action_killboss.js", Test07KillBoss),
        ("test_08_action_loot.js", Test08Loot),
        ("test_09_action_modal_and_focus.js", Test09ModalAndFocus),
    ];

    private const string Test01Passives = """
// [Action测试 01] 检测可用天赋并按推荐天赋完成加点 (CheckAndAllocatePassives / build.getProgressionUi)
// 用法：在安全区/城镇运行。自动检测是否有可用天赋点，按构筑推荐路线通过 2D 视口投影 + 拖拽归中 + 悬停核对 + 点击并套用完成加点。

const CONFIG = {
  maxPointsPerPass: 5,   // 单次最多自动加几点（按实际可用点数上限执行）
  safeRadius: 45,
};

function fmtUi(u) {
  return "hasUnspent=" + u.hasUnspentPassives
    + " unspent=" + u.unspentPassivePoints
    + " unconfirmed=" + u.unconfirmedPassiveChanges
    + " treeOpen=" + u.isPassiveTreeOpen
    + " applyBtn=" + u.hasApplyButton
    + " vpAvail=" + u.viewportAvailable
    + " pan=(" + u.viewportPosX + "," + u.viewportPosY + ")"
    + " zoom=" + u.viewportScale
    + " tip=\"" + (u.hoveredTooltipTitle || "") + "\"";
}

script.setStep("[T01] 读取实机天赋状态与构筑推荐计划");
const before = build.getProgressionUi();
log("[T01][BEFORE] " + fmtUi(before));

script.setStep("[T01] 执行 CheckAndAllocatePassives 闭环动作");
const res = CheckAndAllocatePassives({
  maxPointsPerPass: CONFIG.maxPointsPerPass,
  safeRadius: CONFIG.safeRadius,
});
const after = build.getProgressionUi();
log("[T01][RESULT] ok=" + res.ok + " hadUnspent=" + res.hadUnspent + " unspent=" + res.unspentBefore + "->" + res.unspentAfter + " allocated=" + res.allocatedCount + " applied=" + res.applied + " reason=" + res.reason);
if (res.allocatedNodes && res.allocatedNodes.length > 0) {
  log("[T01][NODES]  已分配节点: " + res.allocatedNodes.join(" -> "));
}
if (res.recommendedNext && res.recommendedNext.length > 0) {
  log("[T01][PLAN]   推荐下一节点: " + res.recommendedNext[0].nameZh + " (" + res.recommendedNext[0].name + ")");
}
log("[T01][AFTER]  " + fmtUi(after));

if (!res.hadUnspent) {
  log("[T01][PASS] 当前无可用天赋点，Action 正常跳过且未误开界面。");
} else if (script.isDryRun()) {
  log("[T01][PASS] Dry-Run 检测到可用天赋并完成推荐规划（未发送真实点击）。");
} else if (res.ok && res.applied && after.unspentPassivePoints < before.unspentPassivePoints && !after.isPassiveTreeOpen) {
  log("[T01][PASS] 实机按推荐路线完成加点、套用并关闭天赋树！");
} else {
  log("[T01][CHECK] 未完成自动扣点（reason=" + res.reason + "），请结合上方 [BEFORE]/[AFTER] 与节点投影日志定位。");
}
""";

    private const string Test02NavKnownMap = """
// [Action测试 02] 已知内存地图全局规划 + AOI航点推进 (nav.getCoveragePlan / nav.findRareTilePois / NavTo)
// 用法：在任意野外图运行。验证直接读取全图 TerrainData 生成的 AOI 覆盖航点、稀有 .tdt 瓦片与实际单向走位。

const CONFIG = {
  stepsToWalk: 5,        // 实机连续推进步数
  stepDelayMs: 180,
};

script.setStep("[T02] 读取已知内存地图全局规划");
const p0 = player.grid();
const plan = nav.getCoveragePlan();
const rare = nav.findRareTilePois(4);
const lms = world.landmarks();

log("[T02][MAP] 区域=" + game.areaCode() + " 起点=(" + p0.x + "," + p0.y + ") AOI全局航点数=" + plan.length + " 稀有.tdt数=" + rare.length + " 已知地标数=" + lms.length);
for (let i = 0; i < Math.min(plan.length, 6); i++) {
  const wp = plan[i];
  log("  航点#" + (i + 1) + ": [" + wp.kind + "] " + wp.label + " (" + wp.x + "," + wp.y + ") d=" + wp.dist + " cover=" + wp.coveredCells);
}
for (let i = 0; i < Math.min(rare.length, 5); i++) {
  const r = rare[i];
  log("  稀有瓦片#" + (i + 1) + ": " + r.name + " count=" + r.tileCount + " (" + r.x + "," + r.y + ") d=" + r.dist);
}

if (plan.length === 0) {
  log("[T02][FAIL] 未生成任何 AOI 航点（请确认当前地形已加载）。");
} else {
  script.setStep("[T02] 沿已知地图航点推进 " + CONFIG.stepsToWalk + " 步");
  let movedSteps = 0;
  for (let s = 0; s < CONFIG.stepsToWalk && isRunning(); s++) {
    const r = nav.exploreNext({ moveKey: "LMB", label: "T02 KnownMap" });
    log("[T02][STEP " + (s + 1) + "] moved=" + r.moved + " reason=" + r.reason + (r.target ? " target=(" + r.target.x + "," + r.target.y + ") d=" + r.target.dist : ""));
    if (r.moved) movedSteps++;
    if (script.isDryRun()) break;
    sleep(CONFIG.stepDelayMs);
  }
  const p1 = player.grid();
  const disp = Math.hypot(p1.x - p0.x, p1.y - p0.y);
  log("[T02][SUMMARY] 终点=(" + p1.x + "," + p1.y + ") 净位移=" + disp.toFixed(1) + " 格 | 执行步数=" + movedSteps);
  log(script.isDryRun() || disp >= 3.0 ? "[T02][PASS] 已知地图导航推进正常。" : "[T02][CHECK] 净位移偏小，请检查是否卡位或未聚焦。");
}
""";

    private const string Test03TalkTo = """
// [Action测试 03] NPC 寻路与自动对话交付 (TalkTo)
// 用法：在城镇或有任务 NPC 的区域运行。自动优先选择带感叹号的任务 NPC，也可在 CONFIG.npcPattern 指定名字。

const CONFIG = {
  npcPattern: "",        // 留空=自动选最近任务NPC/普通NPC；或填 "Una|乌娜|烏娜"
  timeoutMs: 25000,
};

script.setStep("[T03] 检索附近可交互 NPC");
const questNpcs = world.findQuestNpcs();
const allNpcs = world.findNpcs();
log("[T03][SCAN] 任务NPC=" + questNpcs.length + " 普通NPC=" + allNpcs.length);

let targetPattern = CONFIG.npcPattern;
if (!targetPattern) {
  const chosen = questNpcs.length > 0 ? questNpcs[0] : (allNpcs.length > 0 ? allNpcs[0] : null);
  if (chosen) {
    targetPattern = chosen.shortName;
    log("[T03][PICK] 自动选中 NPC: " + chosen.shortName + " d=" + chosen.dist + " questMarker=" + chosen.hasQuestMarker + " targetable=" + chosen.targetable);
  }
}

if (!targetPattern) {
  log("[T03][SKIP] 当前区域未检测到可交互 NPC。");
} else {
  script.setStep("[T03] 执行 TalkTo(\"" + targetPattern + "\")");
  const res = TalkTo(targetPattern, { timeoutMs: CONFIG.timeoutMs });
  log("[T03][RESULT] " + JSON.stringify(res));
  log("[T03][AFTER]  dialogStillOpen=" + ui.isDialogOpen());
  if (res && res.ok && !ui.isDialogOpen()) {
    log("[T03][PASS] TalkTo 执行成功且对话框已干净关闭。");
  } else {
    log("[T03][CHECK] TalkTo 未完全收敛，请检查对话框选项或目标是否被遮挡。");
  }
}
""";

    private const string Test04Interact = """
// [Action测试 04] 物件/宝箱/传送点/任务物体交互 (Interact)
// 用法：在附近有宝箱、传送点(Waypoint)、尸树/祭坛等交互物时运行，验证寻路靠近与点击交互闭环。

const CONFIG = {
  targetPattern: "Waypoint|Chest|Altar|CorpseTree|Obelisk|传送点|傳送點|宝箱|寶箱|祭坛|祭壇|尸树|屍樹",
  timeoutMs: 20000,
};

script.setStep("[T04] 搜索最近可交互目标");
const ent = world.findNearest({ pattern: CONFIG.targetPattern, targetable: true });
if (!ent) {
  log("[T04][SKIP] 未在当前 AOI 内找到匹配目标: " + CONFIG.targetPattern);
} else {
  log("[T04][BEFORE] 目标=" + ent.shortName + " cat=" + ent.category + " d=" + ent.dist + " opened=" + ent.opened + " locked=" + ent.locked);
  script.setStep("[T04] 执行 Interact(\"" + ent.shortName + "\")");
  const res = Interact(ent.shortName, { timeoutMs: CONFIG.timeoutMs, expectZoneChange: false });
  const after = world.findNearest({ id: ent.id });
  log("[T04][RESULT] " + JSON.stringify(res));
  log("[T04][AFTER]  exists=" + (after != null) + (after ? " opened=" + after.opened + " targetable=" + after.targetable + " d=" + after.dist : ""));
  log(res && res.ok ? "[T04][PASS] Interact 交互完成。" : "[T04][CHECK] Interact 返回未成功，请查看上方日志。");
}
""";

    private const string Test05EnterZone = """
// [Action测试 05] 区域出口寻路与切图验证 (EnterZone)
// 用法：在需要切换地图时运行。自动打印当前图所有出口与地标，执行 EnterZone 并校验 areaHash / areaCode 变化。

const CONFIG = {
  transitionPattern: "", // 留空=自动选最近 AreaTransition；或填 "Clearfell|皆伐|G1_2"
  timeoutMs: 35000,
};

script.setStep("[T05] 扫描当前区域出口");
const beforeArea = game.areaCode();
const beforeHash = game.areaHash();
const trans = world.findTransitions();
log("[T05][BEFORE] area=" + beforeArea + " hash=0x" + beforeHash.toString(16) + " 可用出口数=" + trans.length);
for (let i = 0; i < Math.min(trans.length, 6); i++) {
  log("  出口#" + (i + 1) + ": id=" + trans[i].id + " " + trans[i].metadata + " targetable=" + trans[i].targetable + " d=" + trans[i].dist + " (" + trans[i].x + "," + trans[i].y + ")");
}

let autoPattern = "";
if (trans.length > 0) {
  const m = trans[0].metadata || "";
  const atIdx = m.indexOf("@");
  autoPattern = atIdx >= 0 ? m.substring(atIdx + 1) : trans[0].shortName;
}
const pattern = CONFIG.transitionPattern || autoPattern;
if (!pattern) {
  log("[T05][SKIP] 当前 AOI 内未发现 AreaTransition，可在 CONFIG.transitionPattern 填入目标地标名以触发全图搜索。");
} else {
  script.setStep("[T05] 执行 EnterZone(\"" + pattern + "\")");
  const res = EnterZone(pattern, { timeoutMs: CONFIG.timeoutMs });
  const afterArea = game.areaCode();
  const afterHash = game.areaHash();
  log("[T05][RESULT] " + JSON.stringify(res));
  log("[T05][AFTER]  area=" + afterArea + " hash=0x" + afterHash.toString(16));
  if (script.isDryRun() || (res && res.zoneChanged) || afterHash !== beforeHash) {
    log("[T05][PASS] EnterZone 切图验证通过。");
  } else {
    log("[T05][CHECK] 未检测到区域切换，请确认出口是否需要前置解锁或点击偏移。");
  }
}
""";

    private const string Test06ClearAndDodge = """
// [Action测试 06] 清怪战斗 + 防滚怪堆 + 危险躲避 (combat.clearNearby / combat.getConfigStatus)
// 用法：在野外怪群附近运行。限时 12 秒验证技能施法、风筝走位、多怪密度防滚入与危险躲避统计。

const CONFIG = {
  radius: 44,
  timeoutMs: 12000,
};

script.setStep("[T06] 读取战斗配置与周边敌情");
const cfg = combat.getConfigStatus();
const mobs = world.findMonsters(CONFIG.radius);
const hpBefore = player.hpPct();
log("[T06][BEFORE] 策略=" + cfg.profileNameZh + "(" + cfg.archetype + ") 射程=" + cfg.preferredMinRange + "-" + cfg.preferredMaxRange + " 附近怪物=" + mobs.length + " HP=" + hpBefore + "% inHazard=" + world.inHazard());

if (mobs.length === 0) {
  log("[T06][SKIP] 半径 " + CONFIG.radius + " 格内无敌怪，靠近怪群后再测。");
} else {
  script.setStep("[T06] 执行 combat.clearNearby (限时 " + (CONFIG.timeoutMs / 1000) + "s)");
  const res = combat.clearNearby({
    radius: CONFIG.radius,
    timeoutMs: CONFIG.timeoutMs,
    dodgeHazards: true,
    caller: "test_06_clear",
  });
  log("[T06][RESULT] cleared=" + res.cleared + " killed=" + res.killed + " remaining=" + res.remaining
    + " swings=" + res.swings + " rejected=" + res.attacksRejected + " kites=" + res.kites
    + " dodgeConfirm=" + res.hazardsDodgedConfirmed + " dodgeHit=" + res.hazardsDodgeFailedHit
    + " reason=" + res.reason + " HP=" + player.hpPct() + "%");
  log(script.isDryRun() || res.swings > 0 || res.cleared ? "[T06][PASS] 清怪与规避循环执行正常。" : "[T06][CHECK] 施法次数为 0，请检查技能栏绑定或 noSkillReason=" + res.noSkillReason);
}
""";

    private const string Test07KillBoss = """
// [Action测试 07] 首领寻路 + 闭环瞄准Boss战 + 战后自动拾取 (KillBoss)
// 用法：在含 Boss 的地图运行。验证 Boss 定位、技能伺服锁定、扇形/直线躲避与击杀后的自动战利品拾取。

const CONFIG = {
  bossPattern: "",       // 留空=匹配当前视野任意 Boss/传奇怪；或填 "Miller|Beira|RustKing"
  landmarkPattern: "Boss|Arena|Miller|Beira|首领|首領",
  timeoutMs: 45000,
  autoLoot: true,
};

script.setStep("[T07] 检索区域 Boss 与战术配置");
const bosses = world.findBosses(240);
log("[T07][SCAN] 视野内 Boss 数=" + bosses.length);
for (let i = 0; i < bosses.length; i++) {
  const b = bosses[i];
  log("  Boss#" + (i + 1) + ": " + b.shortName + " hp=" + b.hpPct + "% targetable=" + b.targetable + " d=" + b.dist);
}

const pat = CONFIG.bossPattern || (bosses.length > 0 ? bosses[0].shortName : "");
if (!pat && !world.nearestLandmark(CONFIG.landmarkPattern)) {
  log("[T07][SKIP] 当前区域无可见 Boss 且无匹配 Boss 地标，可在 CONFIG.bossPattern 指定目标名测试全图搜寻。");
} else {
  script.setStep("[T07] 执行 KillBoss(\"" + (pat || "Boss") + "\")");
  const res = KillBoss(pat || "Boss", {
    landmark: CONFIG.landmarkPattern,
    timeoutMs: CONFIG.timeoutMs,
    autoLoot: CONFIG.autoLoot,
  });
  log("[T07][RESULT] ok=" + res.ok + " defeated=" + res.defeated + " reason=" + res.reason);
  if (res && res.fight && res.fight.loot) {
    log("[T07][POST-LOOT] " + JSON.stringify(res.fight.loot));
  }
  const analysis = combat.getLastAnalysis();
  if (analysis) log("[T07][ANALYSIS] " + JSON.stringify(analysis));
  log(script.isDryRun() || (res && res.defeated) ? "[T07][PASS] KillBoss 动作测试通过。" : "[T07][CHECK] Boss 尚未击杀（reason=" + (res ? res.reason : "null") + "），请结合战报诊断。");
}
""";

    private const string Test08Loot = """
// [Action测试 08] 地面战利品识别与拾取 (loot.findGroundItems / LootNearby)
// 用法：在地面有金币、通货、技能宝石或装备掉落时运行。核对 UiRoot[8] 标签与 WorldItem 识别及实际点击拾取。

const CONFIG = {
  maxDist: 65,
  maxItems: 10,
  dangerRadius: 24,
};

script.setStep("[T08] 扫描地面可拾取物品");
const items = loot.findGroundItems({ maxDist: CONFIG.maxDist, onlyPickupable: false });
log("[T08][SCAN] 发现地面物品/标签总数=" + items.length);
for (let i = 0; i < Math.min(items.length, 10); i++) {
  const it = items[i];
  log("  #" + (i + 1) + " [" + it.source + "/" + it.categoryZh + "] " + it.name + " prio=" + it.priority + " pickup=" + it.shouldPickup + " hasRect=" + it.hasScreenRect + " d=" + it.dist);
}

if (items.length === 0) {
  log("[T08][SKIP] 附近未检测到地面物品或掉落标签。");
} else {
  script.setStep("[T08] 执行 LootNearby()");
  const res = LootNearby({
    maxDist: CONFIG.maxDist,
    maxItems: CONFIG.maxItems,
    dangerRadius: CONFIG.dangerRadius,
  });
  log("[T08][RESULT] " + JSON.stringify(res));
  log(script.isDryRun() || (res && res.picked > 0) ? "[T08][PASS] 拾取动作执行正常。" : "[T08][CHECK] 实际拾取 0 件（reason=" + (res ? res.reason : "null") + "），请检查是否被过滤或背包已满。");
}
""";

    private const string Test09ModalAndFocus = """
// [Action测试 09] 全局防弹窗守卫 + 窗口聚焦恢复 + 智能喝药 (ModalGuard / Focus / SmartFlask)
// 用法：可故意打开检查点传送/世界地图/暂停面板，或切出窗口后点运行，验证自动恢复焦点并单次 Esc 关闭意外弹窗。

script.setStep("[T09] 采集窗口焦点与 UI 状态");
const focusedBefore = game.isFocused();
const rect = game.windowRect();
const p0 = player.grid();
const prog = build.getProgressionUi();
log("[T09][BEFORE] focused=" + focusedBefore + " win=" + rect.width + "x" + rect.height + " dialogOpen=" + ui.isDialogOpen() + " resurrectOpen=" + ui.isResurrectOpen() + " treeOpen=" + prog.isPassiveTreeOpen);

script.setStep("[T09] 触发前置守卫（自动聚焦 + 清除非战斗阻塞弹窗 + 1步微移动）");
const stepRes = nav.stepToward(p0.x + 8, p0.y, { holdMs: 80, arriveDist: 2, label: "T09 Guard Check" });
const flaskRes = combat.tickSmartFlask();
const focusedAfter = game.isFocused();
log("[T09][STEP]  " + JSON.stringify(stepRes));
log("[T09][FLASK] " + JSON.stringify(flaskRes));
log("[T09][AFTER] focused=" + focusedAfter + " dialogOpen=" + ui.isDialogOpen());
log(script.isDryRun() || focusedAfter ? "[T09][PASS] 焦点守卫与弹窗守卫验证完成。" : "[T09][CHECK] 窗口仍未聚焦，请确认游戏未最小化且未按住 Alt 让权。");
""";
}
