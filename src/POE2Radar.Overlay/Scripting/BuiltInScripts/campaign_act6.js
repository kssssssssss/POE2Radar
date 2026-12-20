// PoE2 第六章终章自动过剧情 (残存之地 / 梦境首领战 -> 异界神塔避难所)：支持 G6_town / G6_*、C_G6_* 与终局衔接 | Act 6 Finale -> Atlas Endgame
// 使用方法：可在「模拟测试 (Dry-Run)」模式安全验证决策路径，或切换至游戏前台运行。
// 支持检查点断点续跑 (script.get/script.set)、繁简英三语匹配 ("EN|繁中|简中")、三梦境追踪与终局神塔避难所交接。

"use strict";

// ── 基础配置 (Configuration) ──
const CONFIG = {
  moveKey: "LMB",
  skills: ["Q", "RMB", "E"],
  bossSkills: ["Q", "RMB", "R", "E"],
  combatRadius: 48,
  bossSearchRadius: 280,
  kiteHpPct: 45,
  bossKiteHpPct: 50,
  emergencyHpPct: 30,
  healWellThresholdPct: 92,
  dryRunDefaultTicks: 3,
  liveDefaultMaxTicks: 0, // 0 = 无上限（可通过 script.set("max_ticks", N) 覆盖）
  maxStallTicks: 8,
  tickSleepMs: 220,
};

// ── 通用繁简英匹配模式 (Bilingual Pipe-Alias Patterns: EN|繁中|简中) ──
const PATTERNS = {
  waypoint: "Waypoint|傳送點|传送点",
  checkpoint: "Checkpoint|Checkpoints|檢查點|检查点",
  healingWell: "HealingWell|Healing Well|治療之井|治疗之井",
  portal: "Portal|TownPortal|傳送門|传送门",
  areaTransition: "AreaTransition|Transition|區域出口|区域出口",
  mapDevice: "MapDevice|Map Device|地圖儀|地图仪|地圖裝置|地图装置",
  questObject: "Quest|BeastDoor|Tentacle|Altar|Seal|Rift|Dream|Portal|Gate|任務|任务|巨獸之門|巨兽之门|邪獸之門|邪兽之门|野獸之門|野兽之门|觸手|触手|祭壇|祭坛|封印|夢境|梦境",
  dialogContinue: "Continue|Complete|Accept|Take|Reward|Travel|Enter|Awaken|Atlas|Endgame|Proceed|Talk|繼續|继续|完成|接受|領取|领取|獎勵|奖励|前往|進入|进入|喚醒|唤醒|異界|异界|終局|终局|對話|对话",
  dialogClose: "Goodbye|Farewell|Close|Leave|Exit|再會|再見|再见|離開|离开|關閉|关闭",
  dialogSkipVendor: "Buy|Sell|Purchase|Gamble|Disenchant|Respec|Passive|購買|购买|出售|販賣|贩卖|賭博|赌博|分解|重置天賦|重置天赋",
  townNpcs: "HoodedMentor|HoodedOne|Hooded One|連帽者|兜帽人|朦朧者|朦胧者|Doryani|多里亞尼|多里亚尼|多瑞亞尼|多瑞亚尼|Asala|艾薩拉|艾萨拉|阿薩拉|阿萨拉|Alva|阿爾瓦|阿尔瓦|Tavakai|塔瓦凱|塔瓦凯|Sin|罪",
  endgamePortal: "G_Endgame_Town|Endgame_Town|Ziggurat|Refuge|高地神塔庇護所|高地神塔庇护所|金字塔避難所|金字塔避难所|神塔避難所|神塔避难所|齊古拉特|齐古拉特|終局|终局",
};

// ── 三大盟友梦境追踪表 (Act 6 Three Ally Dreams in Corrupted Expanse) ──
const DREAM_BRANCHES = [
  {
    key: "dream_asala",
    zoneId: "G6_2",
    name: "Asala's Dream | 艾薩拉之夢 / 阿薩拉的夢境 | 艾萨拉之梦",
    portalPattern: "Asala|Sekhema|G6_2|艾薩拉|艾萨拉|阿薩拉|阿萨拉|瑟克赫瑪|瑟克赫玛",
    questPattern: "Asala|Sekhema|艾薩拉|艾萨拉|阿薩拉|阿萨拉",
  },
  {
    key: "dream_doryani",
    zoneId: "G6_3",
    name: "Doryani's Dream | 多里亞尼之夢 | 多里亚尼之梦",
    portalPattern: "Doryani|Prodigium|G6_3|多里亞尼|多里亚尼|多瑞亞尼|多瑞亚尼",
    questPattern: "Doryani|多里亞尼|多里亚尼|多瑞亞尼|多瑞亚尼",
  },
  {
    key: "dream_tavakai",
    zoneId: "G6_4",
    name: "Tavakai's Dream | 塔瓦凱之夢 | 塔瓦凯之梦",
    portalPattern: "Tavakai|Karui|Ngakuramakoi|G6_4|塔瓦凱|塔瓦凯|卡魯|卡鲁",
    questPattern: "Tavakai|Karui|塔瓦凱|塔瓦凯|卡魯|卡鲁",
  },
];

// ── 第六章已知区域路由表 (PoE2 1.0 Act 6: All That Remains -> Nexus of Nightmare -> Endgame) ──
const ACT6_ZONES = {
  "G6_town": {
    id: "G6_town",
    name: "All That Remains | 留存之境 / 僅存之物 | 留存之境 / 仅存之物",
    level: 61,
    isTown: true,
    resAdvice: "第六章终章据点：承受完整剧情抗性惩罚！请先与兜帽人对话并检查三抗/混沌抗性后再进入腐化荒原。 | Act 6 Hub: Full campaign resistance penalty active! Cap elemental res & talk to The Hooded One.",
    npcPattern: PATTERNS.townNpcs,
    nextTransitionPattern: "CorruptedExpanse|Corrupted Expanse|Expanse|G6_1|腐化荒原|腐化疆域|腐化廣袤|腐化广袤|遭腐化廣闊地帶|遭腐化广阔地带",
    backTransitionPattern: "Hideaway|G5_|避難所|避难所",
  },
  "G6_1": {
    id: "G6_1",
    name: "Corrupted Expanse | 腐化荒原 / 腐化疆域 | 腐化荒原 / 腐化疆域",
    level: 61,
    isTown: false,
    isDreamHub: true,
    resAdvice: "腐化荒原枢纽：需依次进入并解放艾萨拉、多里亚尼、塔瓦凯三个梦境，随后解锁奥莉安娜之梦！ | Corrupted Expanse Hub: clear Asala's, Doryani's, and Tavakai's Dreams to unlock Oriana's Dream.",
    landmarkPattern: "Dream|Asala|Doryani|Tavakai|Oriana|Domain|Portal|夢境|梦境|之夢|之梦|艾薩拉|艾萨拉|阿薩拉|阿萨拉|多里亞尼|多里亚尼|塔瓦凱|塔瓦凯|奧莉安娜|奥莉安娜|歐莉雅娜|欧莉雅娜|傳送門|传送门",
    nextTransitionPattern: "Oriana|Domain|Beast|G6_5|G6_6|奧莉安娜|奥莉安娜|歐莉雅娜|欧莉雅娜|奧麗安娜|奥丽安娜|巨獸領域|巨兽领域|邪獸領域|邪兽领域|野獸領域|野兽领域",
    backTransitionPattern: "AllThatRemains|All That Remains|G6_town|留存之境|僅存之物|仅存之物|殘存之地|残存之地|萬物殘存|万物残存",
  },
  "G6_2": {
    id: "G6_2",
    name: "Asala's Dream | 艾薩拉之夢 | 艾萨拉之梦",
    level: 62,
    isTown: false,
    dreamKey: "dream_asala",
    resAdvice: "梦境首领「神圣瑟克赫玛 艾萨拉」：高机动攻击，注意保持走位与闪避。 | Boss Asala, the Divine Sekhema: stay mobile & dodge dashes.",
    bossPattern: "Asala|Sekhema|艾薩拉|艾萨拉|阿薩拉|阿萨拉|神聖瑟克赫瑪|神圣瑟克赫玛",
    landmarkPattern: "Asala|Arena|Boss|Portal|艾薩拉|艾萨拉|阿薩拉|阿萨拉|競技場|竞技场|首領|首领|傳送門|传送门",
    npcPattern: "Asala|HoodedMentor|HoodedOne|艾薩拉|艾萨拉|阿薩拉|阿萨拉|連帽者|兜帽人",
    nextTransitionPattern: "CorruptedExpanse|Expanse|AllThatRemains|G6_1|G6_town|Portal|腐化荒原|腐化疆域|腐化廣袤|腐化广袤|留存之境|僅存之物|仅存之物|傳送門|传送门",
    backTransitionPattern: "",
  },
  "G6_3": {
    id: "G6_3",
    name: "Doryani's Dream | 多里亞尼之夢 | 多里亚尼之梦",
    level: 62,
    isTown: false,
    dreamKey: "dream_doryani",
    resAdvice: "梦境首领「奇才 多里亚尼」：强力瓦尔元素光束与范围技，务必确保元素抗性达标。 | Boss Doryani, the Prodigium: heavy elemental beams; cap Fire/Cold/Lightning res.",
    bossPattern: "Doryani|Prodigium|多里亞尼|多里亚尼|多瑞亞尼|多瑞亚尼|奇才",
    landmarkPattern: "Doryani|Arena|Boss|Portal|多里亞尼|多里亚尼|多瑞亞尼|多瑞亚尼|競技場|竞技场|首領|首领|傳送門|传送门",
    npcPattern: "Doryani|HoodedMentor|HoodedOne|多里亞尼|多里亚尼|多瑞亞尼|多瑞亚尼|連帽者|兜帽人",
    nextTransitionPattern: "CorruptedExpanse|Expanse|AllThatRemains|G6_1|G6_town|Portal|腐化荒原|腐化疆域|腐化廣袤|腐化广袤|留存之境|僅存之物|仅存之物|傳送門|传送门",
    backTransitionPattern: "",
  },
  "G6_4": {
    id: "G6_4",
    name: "Tavakai's Dream | 塔瓦凱之夢 | 塔瓦凯之梦",
    level: 62,
    isTown: false,
    dreamKey: "dream_tavakai",
    resAdvice: "卡鲁酋长「塔瓦凯」梦境：强力物理与火焰猛击，预留翻滚躲避地面震击。 | Karui Chieftain Tavakai: heavy physical & fire slams; save dodge-roll.",
    bossPattern: "Tavakai|Ngakuramakoi|Karui|塔瓦凱|塔瓦凯|卡魯|卡鲁",
    landmarkPattern: "Tavakai|Karui|Arena|Boss|Portal|塔瓦凱|塔瓦凯|卡魯|卡鲁|競技場|竞技场|首領|首领|傳送門|传送门",
    npcPattern: "Tavakai|HoodedMentor|HoodedOne|塔瓦凱|塔瓦凯|連帽者|兜帽人",
    nextTransitionPattern: "CorruptedExpanse|Expanse|AllThatRemains|G6_1|G6_town|Portal|腐化荒原|腐化疆域|腐化廣袤|腐化广袤|留存之境|僅存之物|仅存之物|傳送門|传送门",
    backTransitionPattern: "",
  },
  "G6_5": {
    id: "G6_5",
    name: "Oriana's Dream | 歐莉雅娜之夢 | 奥莉安娜之梦",
    level: 63,
    isTown: false,
    dreamKey: "dream_oriana",
    resAdvice: "倒数第二首领「破碎者 奥莉安娜」（击败奖励专精之书 +2 武器套装天赋点），之后直通邪兽领域！ | Penultimate boss Oriana (+2 Weapon Set Passive Points) -> Domain of the Beast.",
    bossPattern: "Oriana|Fractured|TwilightCountess|奧莉安娜|奥莉安娜|歐莉雅娜|欧莉雅娜|奧麗安娜|奥丽安娜|破碎者",
    landmarkPattern: "Oriana|Domain|Beast|Arena|Boss|Portal|奧莉安娜|奥莉安娜|歐莉雅娜|欧莉雅娜|巨獸領域|巨兽领域|邪獸領域|邪兽领域|野獸領域|野兽领域|競技場|竞技场|首領|首领|傳送門|传送门",
    npcPattern: "HoodedMentor|HoodedOne|Doryani|連帽者|兜帽人|多里亞尼|多里亚尼",
    nextTransitionPattern: "Domain|Beast|G6_6|G6_6_1|CorruptedExpanse|G6_1|巨獸領域|巨兽领域|邪獸領域|邪兽领域|野獸領域|野兽领域|腐化荒原|腐化疆域",
    backTransitionPattern: "",
  },
  "G6_6": {
    id: "G6_6",
    name: "Domain of the Beast | 巨獸領域 / 邪獸領域 | 巨兽领域 / 邪兽领域",
    level: 63,
    isTown: false,
    resAdvice: "穿越邪兽领域并开启巨兽触手之门，准备迎接全剧情最终首领！ | Clear Domain of the Beast & open Beast Door toward Nexus of Nightmare.",
    bossPattern: "BeastGuardian|Tentacle|Warden|巨獸守衛|巨兽守卫|邪獸守衛|邪兽守卫|野獸守衛|野兽守卫|觸手|触手",
    landmarkPattern: "Nexus|Nightmare|BeastDoor|Arena|Boss|夢魘核心|梦魇核心|夢魘樞紐|梦魇枢纽|夢魘中樞|梦魇中枢|巨獸之門|巨兽之门|野獸之門|野兽之门|首領|首领",
    questObjPattern: "BeastDoor|Tentacle|Gate|Seal|巨獸之門|巨兽之门|邪獸之門|邪兽之门|野獸之門|野兽之门|觸手|触手|大門|大门|封印",
    nextTransitionPattern: "Nexus|Nightmare|G6_6_2|G6_7|夢魘核心|梦魇核心|夢魘樞紐|梦魇枢纽|夢魘中樞|梦魇中枢",
    backTransitionPattern: "Oriana|CorruptedExpanse|G6_5|G6_1|奧莉安娜|奥莉安娜|歐莉雅娜|欧莉雅娜|腐化荒原|腐化疆域",
  },
  "G6_6_2": {
    id: "G6_6_2",
    name: "Nexus of Nightmare | 夢魘核心 | 梦魇枢纽",
    level: 64,
    isTown: false,
    isFinalBossZone: true,
    resAdvice: "全剧情最终决战「巨兽 / 邪兽 (The Beast)」！三阶段覆盖火/冰/电全元素伤害，务必满 75% 三抗、保持高血量并灵活翻滚！ | FINAL BOSS The Beast (3 phases: Fire/Cold/Lightning) — cap all 3 elemental resistances!",
    bossPattern: "TheBeast|thebeast|Beast|Nightmare|巨獸|巨兽|邪獸|邪兽|野獸|野兽|夢魘|梦魇",
    landmarkPattern: "Beast|Nexus|Nightmare|Arena|Boss|Portal|巨獸|巨兽|邪獸|邪兽|野獸|野兽|夢魘|梦魇|競技場|竞技场|首領|首领|傳送門|传送门",
    npcPattern: "Doryani|HoodedMentor|HoodedOne|多里亞尼|多里亚尼|連帽者|兜帽人",
    nextTransitionPattern: PATTERNS.endgamePortal + "|Portal|傳送門|传送门",
    backTransitionPattern: "Domain|G6_6|G6_6_1|巨獸領域|巨兽领域|邪獸領域|邪兽领域|野獸領域|野兽领域",
  },
  "G6_7": {
    id: "G6_7",
    name: "Nexus of Nightmare | 夢魘核心 | 梦魇枢纽",
    level: 64,
    isTown: false,
    isFinalBossZone: true,
    resAdvice: "全剧情最终决战「巨兽 / 邪兽 (The Beast)」！三阶段覆盖火/冰/电全元素伤害，务必满 75% 三抗、保持高血量并灵活翻滚！ | FINAL BOSS The Beast (3 phases: Fire/Cold/Lightning) — cap all 3 elemental resistances!",
    bossPattern: "TheBeast|thebeast|Beast|Nightmare|巨獸|巨兽|邪獸|邪兽|野獸|野兽|夢魘|梦魇",
    landmarkPattern: "Beast|Nexus|Nightmare|Arena|Boss|Portal|巨獸|巨兽|邪獸|邪兽|野獸|野兽|夢魘|梦魇|競技場|竞技场|首領|首领|傳送門|传送门",
    npcPattern: "Doryani|HoodedMentor|HoodedOne|多里亞尼|多里亚尼|連帽者|兜帽人",
    nextTransitionPattern: PATTERNS.endgamePortal + "|Portal|傳送門|传送门",
    backTransitionPattern: "Domain|G6_6|G6_6_1|巨獸領域|巨兽领域|邪獸領域|邪兽领域|野獸領域|野兽领域",
  },
};

// ── Jint 4 安全工具函数 (CLR-array safe helpers) ──
function isList(v) {
  return v != null && typeof v.length === "number";
}

function matchesPipePattern(text, pattern) {
  if (!pattern) return true;
  if (!text) return false;
  const hay = String(text).toLowerCase();
  const segs = String(pattern).split("|");
  for (let i = 0; i < segs.length; i++) {
    const seg = segs[i].trim().toLowerCase();
    if (seg.length === 0) continue;
    if (hay.indexOf(seg) >= 0) return true;
  }
  return false;
}

function normalizeAreaCode(rawCode) {
  const raw = String(rawCode || "").trim();
  let isCruel = false;
  let base = raw;
  if (base.indexOf("C_") === 0 || base.indexOf("c_") === 0) {
    isCruel = true;
    base = base.substring(2);
  } else if (base.toLowerCase().indexOf("cruel_") === 0) {
    isCruel = true;
    base = base.substring(6);
  }
  return { raw: raw, base: base, isCruel: isCruel };
}

function isAct6Area(baseCode) {
  if (!baseCode) return false;
  const up = baseCode.toUpperCase();
  return up === "G6_TOWN" || up.indexOf("G6_") === 0;
}

function isEndgameTown(baseCode) {
  if (!baseCode) return false;
  const up = baseCode.toUpperCase();
  return up === "G_ENDGAME_TOWN" || up === "ENDGAME_TOWN" || up.indexOf("HIDEOUT") === 0;
}

function resolveAct6Zone(baseCode) {
  if (ACT6_ZONES[baseCode]) return ACT6_ZONES[baseCode];
  const keys = Object.keys(ACT6_ZONES);
  const low = baseCode.toLowerCase();
  for (let i = 0; i < keys.length; i++) {
    if (keys[i].toLowerCase() === low) return ACT6_ZONES[keys[i]];
  }
  const parts = baseCode.split("_");
  if (parts.length >= 2) {
    const parent = parts[0] + "_" + parts[1];
    if (ACT6_ZONES[parent]) return ACT6_ZONES[parent];
  }
  return null;
}

// ── 状态持久化与检查点 (Checkpoints via script.get/script.set) ──
function stateKey(suffix) {
  return "act6:" + suffix;
}

function markVisited(areaHash, tag) {
  script.set(stateKey("done:" + areaHash + ":" + tag), true);
}

function isVisited(areaHash, tag) {
  return script.get(stateKey("done:" + areaHash + ":" + tag), false) === true;
}

function isDreamDone(dream) {
  if (script.get(stateKey(dream.key + "_done"), false) === true) return true;
  if (dream.questPattern && quest.isCompleted(dream.questPattern)) {
    script.set(stateKey(dream.key + "_done"), true);
    return true;
  }
  return false;
}

function allThreeAllyDreamsDone() {
  for (let i = 0; i < DREAM_BRANCHES.length; i++) {
    if (!isDreamDone(DREAM_BRANCHES[i])) return false;
  }
  return true;
}

function recordCheckpoint(areaInfo, zoneName) {
  script.set(stateKey("last_area"), areaInfo.raw);
  script.set(stateKey("last_base_area"), areaInfo.base);
  script.set(stateKey("cruel_mode"), areaInfo.isCruel);
  if (zoneName) script.set(stateKey("last_zone_name"), zoneName);
}

// ── 生存与抗性提醒 (Act 6 Final Resistance Penalty Guard) ──
function logAct6SurvivalReminder(areaInfo, zone) {
  const actWarnKey = stateKey("warned_res_penalty");
  if (!script.get(actWarnKey, false)) {
    log("[生存/抗性提醒 | Survival] 第六章终章生效完整剧情抗性惩罚！三梦境与最终首领「野兽」包含火/冰/电全元素高伤，请务必堆满三抗并准备解冻/解点燃药剂！");
    script.set(actWarnKey, true);
  }
  if (zone && zone.resAdvice) {
    const zoneWarnKey = stateKey("warned_zone:" + areaInfo.base);
    if (!script.get(zoneWarnKey, false)) {
      log("[区域提示 | Zone Advice] " + zone.name + ": " + zone.resAdvice);
      script.set(zoneWarnKey, true);
    }
  }
}

function checkEmergencySurvival() {
  const hp = player.hpPct();
  if (hp > 0 && hp <= CONFIG.emergencyHpPct) {
    log("[紧急保命 | Survival] 生命危险 (" + hp + "%)，立即翻滚脱离！");
    input.tap("Space", 45);
    sleep(150);
    return true;
  }
  return false;
}

// ── 任务追踪日志 (Active Quest Tracking via quest.active()) ──
function logActiveQuestsIfChanged() {
  const active = quest.active();
  if (!isList(active) || active.length === 0) return [];
  const parts = [];
  for (let i = 0; i < active.length && i < 4; i++) {
    const q = active[i];
    parts.push((q.title || q.id || "Quest") + (q.detail ? "(" + q.detail + ")" : ""));
  }
  const sig = parts.join(" | ");
  if (script.get(stateKey("last_quest_sig"), "") !== sig) {
    log("[任务追踪 | Active Quests] " + sig);
    script.set(stateKey("last_quest_sig"), sig);
  }
  return active;
}

// ── NPC 对话处理 (Bilingual Dialog Handler) ──
function handleOpenDialog(maxSteps) {
  const limit = maxSteps || 4;
  let handled = false;
  for (let step = 0; step < limit && isRunning(); step++) {
    if (!ui.isDialogOpen()) break;
    const title = ui.dialogTitle();
    const opts = ui.dialogOptions();
    if (!isList(opts) || opts.length === 0) {
      ui.closeDialog(false, 180);
      break;
    }

    const picked = ui.selectDialog(PATTERNS.dialogContinue, 260);
    if (picked && picked.ok) {
      log("[对话 | Dialog] " + title + " -> 点击任务/终局选项: " + (picked.option ? picked.option.text : ""));
      handled = true;
      if (script.isDryRun()) break;
      continue;
    }

    let storyIdx = -1;
    for (let i = 0; i < opts.length; i++) {
      const txt = opts[i].text || "";
      if (!txt) continue;
      if (matchesPipePattern(txt, PATTERNS.dialogSkipVendor)) continue;
      if (matchesPipePattern(txt, PATTERNS.dialogClose)) continue;
      storyIdx = i;
      break;
    }
    if (storyIdx >= 0) {
      const res = ui.selectDialog(storyIdx, 260);
      if (res && res.ok) {
        log("[对话 | Dialog] " + title + " -> 选择剧情项[" + storyIdx + "]: " + opts[storyIdx].text);
        handled = true;
        if (script.isDryRun()) break;
        continue;
      }
    }

    const bye = ui.selectDialog(PATTERNS.dialogClose, 200);
    if (!bye || !bye.ok) ui.closeDialog(false, 200);
    handled = true;
    break;
  }
  return handled;
}

// ── 城镇处理 (All That Remains / G6_town) ──
function handleAct6Town(areaInfo, areaHash, zone) {
  script.setStep("[Act 6 城镇] " + (zone ? zone.name : areaInfo.raw));

  if (ui.isDialogOpen()) {
    handleOpenDialog(4);
    return true;
  }

  // 1) 治疗之井
  const vit = player.vitals();
  if ((vit.hpPct < CONFIG.healWellThresholdPct || vit.manaPct < CONFIG.healWellThresholdPct)
      && !isVisited(areaHash, "healing_well")) {
    const well = world.findNearest(PATTERNS.healingWell);
    if (well) {
      script.setStep("[Act 6 城镇] 使用治疗之井 | Healing Well");
      const res = nav.interact(PATTERNS.healingWell, {
        arriveDist: 18,
        expectZoneChange: false,
        moveKey: CONFIG.moveKey,
      });
      if (res && res.ok) markVisited(areaHash, "healing_well");
      return true;
    }
  }

  // 2) 传送点
  if (!isVisited(areaHash, "waypoint")) {
    const wp = world.findNearest(PATTERNS.waypoint);
    if (wp) {
      script.setStep("[Act 6 城镇] 激活传送点 | Waypoint");
      const res = nav.interact(PATTERNS.waypoint, {
        arriveDist: 18,
        expectZoneChange: false,
        moveKey: CONFIG.moveKey,
      });
      if (res && res.ok) markVisited(areaHash, "waypoint");
      return true;
    }
  }

  // 3) 交互带任务标记的城镇 NPC（兜帽人 / 多里亚尼 / 解放后的盟友）
  const qNpcs = world.findQuestNpcs();
  if (isList(qNpcs) && qNpcs.length > 0) {
    for (let i = 0; i < qNpcs.length; i++) {
      const npc = qNpcs[i];
      const tag = "npc:" + (npc.shortName || npc.id);
      if (isVisited(areaHash, tag)) continue;
      script.setStep("[Act 6 城镇] 交接任务 NPC: " + npc.shortName);
      log("[城镇 | Town] 交互任务 NPC: " + npc.shortName + " (d=" + npc.dist + ")");
      const res = nav.interact(npc.shortName || PATTERNS.townNpcs, {
        arriveDist: 18,
        expectZoneChange: false,
        moveKey: CONFIG.moveKey,
      });
      if (res && res.ok) {
        if (ui.isDialogOpen()) handleOpenDialog(4);
        markVisited(areaHash, tag);
      }
      return true;
    }
  }

  // 4) 前往腐化广袤 (Corrupted Expanse) 或终局神塔避难所
  const nextPat = script.get(stateKey("beast_defeated"), false)
    ? (PATTERNS.endgamePortal + "|" + PATTERNS.portal)
    : (zone && zone.nextTransitionPattern ? zone.nextTransitionPattern : PATTERNS.areaTransition);
  const backPat = zone && zone.backTransitionPattern ? zone.backTransitionPattern : "";

  if (tryTakeBestTransition(areaHash, nextPat, backPat, "[Act 6 城镇] 前往下一区域")) {
    return true;
  }

  const exp = nav.exploreNext({ moveKey: CONFIG.moveKey, label: "探索残存之地" });
  return !!(exp && exp.moved);
}

// ── 终局神塔避难所交接 (G_Endgame_Town / Ziggurat Refuge Atlas Handoff) ──
function handleEndgameTownHandoff(areaInfo, areaHash) {
  script.setStep("[终局交接 | Atlas Endgame] " + areaInfo.raw);
  log("[终局已抵达 | Endgame Reached] 已进入终局神塔避难所 (" + areaInfo.raw + ")，开始领取终局奖励并定位地图仪！");

  if (ui.isDialogOpen()) {
    handleOpenDialog(4);
  }

  // 1) 与带任务标记的多里亚尼 / 兜帽人对话领取终局天赋点并解锁异界
  const qNpcs = world.findQuestNpcs();
  if (isList(qNpcs) && qNpcs.length > 0) {
    const npc = qNpcs[0];
    if (!isVisited(areaHash, "endgame_npc:" + (npc.shortName || npc.id))) {
      log("[终局交接 | Endgame NPC] 交互 " + npc.shortName + " 领取奖励与异界引导");
      const res = nav.interact(npc.shortName || PATTERNS.townNpcs, {
        arriveDist: 18,
        expectZoneChange: false,
        moveKey: CONFIG.moveKey,
      });
      if (res && res.ok) {
        if (ui.isDialogOpen()) handleOpenDialog(4);
        markVisited(areaHash, "endgame_npc:" + (npc.shortName || npc.id));
      }
    }
  }

  // 2) 高亮或移动至异界地图仪 (Map Device)
  const mapDev = world.findNearest(PATTERNS.mapDevice);
  if (mapDev) {
    log("[异界就绪 | Map Device Found] 已定位地图仪 " + mapDev.shortName + " (" + mapDev.x + "," + mapDev.y + ") d=" + mapDev.dist);
    nav.setHighlight(mapDev.x, mapDev.y, "异界地图仪 | Map Device");
  }

  script.set(stateKey("completed"), true);
  script.set("act6_completed", true);
  script.set("endgame_unlocked", true);
  script.set("campaign_completed", true);
  log("=== 全六章剧情已通关并接入终局异界 (G_Endgame_Town)！| Act 6 Complete -> Atlas Endgame Unlocked ===");
}

// ── 战斗与多阶段首领战处理 (Boss Rush & 3-Phase Final Boss) ──
function handleCombatAndBosses(areaInfo, areaHash, zone) {
  checkEmergencySurvival();

  const bosses = world.findBosses(CONFIG.bossSearchRadius);
  if (isList(bosses) && bosses.length > 0) {
    let targetBoss = bosses[0];
    if (zone && zone.bossPattern) {
      for (let i = 0; i < bosses.length; i++) {
        if (matchesPipePattern(bosses[i].metadata, zone.bossPattern)
            || matchesPipePattern(bosses[i].shortName, zone.bossPattern)) {
          targetBoss = bosses[i];
          break;
        }
      }
    }

    if (zone && zone.dreamKey) {
      script.set(stateKey(zone.dreamKey + "_engaged"), true);
    }
    if (zone && zone.isFinalBossZone) {
      script.set(stateKey("beast_engaged"), true);
    }

    script.setStep("[Act 6 首领战 | Boss] " + targetBoss.shortName + " (HP " + targetBoss.hpPct + "%)");
    log("[首领战 | Boss] " + targetBoss.shortName + " HP=" + targetBoss.hpPct + "% targetable=" + targetBoss.targetable + " d=" + targetBoss.dist);

    if (!targetBoss.targetable) {
      // 野兽三阶段/梦境转阶段：清小怪并保持安全距离
      const adds = world.findMonsters(CONFIG.combatRadius);
      if (isList(adds) && adds.length > 0) {
        combat.clearNearby({
          radius: CONFIG.combatRadius,
          skills: CONFIG.skills,
          kiteHpPct: CONFIG.kiteHpPct,
        });
      } else if (targetBoss.dist > 40) {
        nav.stepToward(targetBoss.x, targetBoss.y, {
          moveKey: CONFIG.moveKey,
          arriveDist: 30,
          label: "等待转阶段 " + targetBoss.shortName,
        });
      } else {
        sleep(250);
      }
      return true;
    }

    if (targetBoss.dist > CONFIG.combatRadius) {
      nav.moveTo(targetBoss.x, targetBoss.y, {
        arriveDist: Math.max(20, CONFIG.combatRadius - 10),
        moveKey: CONFIG.moveKey,
        combatRadius: CONFIG.combatRadius,
        skills: CONFIG.skills,
        timeoutMs: 12000,
        label: "追击首领 " + targetBoss.shortName,
      });
    } else {
      if (typeof combat.fightBoss === "function") {
        const br = combat.fightBoss(targetBoss, { timeoutMs: 25000 });
        if (br && (br.defeated || br.reason === "player_died") && typeof build !== "undefined" && typeof build.analyzeCombatAndGear === "function") {
          const gd = build.analyzeCombatAndGear(targetBoss.metadata);
          if (gd && gd.recommendationsZh && gd.recommendationsZh.length > 0) log("[GEAR-DIAG] " + gd.recommendationsZh.join(" | "));
        }
      } else {
        combat.clearNearby({ radius: CONFIG.combatRadius + 16, skills: CONFIG.bossSkills, kiteHpPct: CONFIG.bossKiteHpPct, timeoutMs: 10000 });
      }
      if (typeof loot !== "undefined" && typeof loot.pickupNearby === "function") {
        loot.pickupNearby({ maxDist: 55, maxItems: 8, dangerRadius: 24 });
      }
    }
    return true;
  }

  // 若先前在梦境或终战区开打首领且如今视野内已无存活首领，记录首领击败检查点
  if (zone && zone.dreamKey && script.get(stateKey(zone.dreamKey + "_engaged"), false)
      && !script.get(stateKey(zone.dreamKey + "_done"), false)) {
    script.set(stateKey(zone.dreamKey + "_done"), true);
    log("[梦境通关 | Dream Cleared] 已击败 " + zone.name + " 首领并更新检查点！");
  }
  if (zone && zone.isFinalBossZone && script.get(stateKey("beast_engaged"), false)
      && !script.get(stateKey("beast_defeated"), false)) {
    script.set(stateKey("beast_defeated"), true);
    log("[最终首领击败 | The Beast Defeated] 最终首领「野兽」已倒下！准备对话并前往终局神塔避难所！");
  }

  // 近身清怪
  const nearby = world.findMonsters(CONFIG.combatRadius);
  if (isList(nearby) && nearby.length > 0) {
    script.setStep("[" + areaInfo.base + "] 清理周边怪物 (" + nearby.length + ")");
    combat.clearNearby({
      radius: CONFIG.combatRadius,
      skills: CONFIG.skills,
      kiteHpPct: CONFIG.kiteHpPct,
      timeoutMs: 12000,
    });
    return true;
  }

  return false;
}

// ── 出口选择与过图 (Smart Transition Selector) ──
function tryTakeBestTransition(areaHash, preferredPattern, backPattern, stepLabel) {
  const transitions = world.findTransitions();
  if (!isList(transitions) || transitions.length === 0) return false;

  let chosen = null;

  if (preferredPattern) {
    for (let i = 0; i < transitions.length; i++) {
      const t = transitions[i];
      const text = (t.metadata || "") + " " + (t.shortName || "");
      if (backPattern && matchesPipePattern(text, backPattern)) continue;
      if (matchesPipePattern(text, preferredPattern)) {
        chosen = t;
        break;
      }
    }
  }

  if (!chosen) {
    for (let i = 0; i < transitions.length; i++) {
      const t = transitions[i];
      const text = (t.metadata || "") + " " + (t.shortName || "");
      if (backPattern && matchesPipePattern(text, backPattern)) continue;
      if (!isVisited(areaHash, "tr:" + t.id)) {
        chosen = t;
        break;
      }
    }
  }

  if (!chosen && transitions.length === 1) {
    chosen = transitions[0];
  }

  if (!chosen) return false;

  script.setStep(stepLabel + ": " + chosen.shortName);
  log("[出口 | Transition] 前往 " + chosen.shortName + " (" + chosen.x + "," + chosen.y + ") d=" + chosen.dist);
  const res = nav.interact(chosen.shortName || PATTERNS.areaTransition, {
    arriveDist: 18,
    expectZoneChange: true,
    moveKey: CONFIG.moveKey,
    combatRadius: CONFIG.combatRadius,
    timeoutMs: 25000,
  });
  if (res && res.ok) {
    markVisited(areaHash, "tr:" + chosen.id);
    if (res.zoneChanged) {
      log("[过图成功 | Zone Changed] 进入新区域: " + game.areaCode());
    }
  }
  return true;
}

// ── 腐化广袤梦境枢纽调度 (Corrupted Expanse Dream Hub Dispatcher) ──
function pickNextDreamPattern() {
  for (let i = 0; i < DREAM_BRANCHES.length; i++) {
    const dream = DREAM_BRANCHES[i];
    if (!isDreamDone(dream)) {
      log("[梦境枢纽 | Dream Hub] 下一个未完成梦境: " + dream.name);
      return dream.portalPattern;
    }
  }
  log("[梦境枢纽 | Dream Hub] 三大盟友梦境已全部解放，前往奥莉安娜之梦 / 邪兽领域！");
  return "Oriana|Domain|Beast|G6_5|G6_6|G6_6_1|奧莉安娜|奥莉安娜|歐莉雅娜|欧莉雅娜|奧麗安娜|奥丽安娜|巨獸領域|巨兽领域|邪獸領域|邪兽领域|野獸領域|野兽领域";
}

// ── 野外 / 梦境 / 终战区推进（含任意 G6_* 动态回退）──
function handleCombatZone(areaInfo, areaHash, zone) {
  const zoneLabel = zone ? zone.name : ("第六章未知区域 | Act 6 Dynamic Zone (" + areaInfo.base + ")");

  if (ui.isDialogOpen()) {
    handleOpenDialog(4);
    return true;
  }

  // 1) 首领战 & 近身清怪
  if (handleCombatAndBosses(areaInfo, areaHash, zone)) {
    return true;
  }

  // 2) 任务标记 NPC 优先交互（如终战后与多里亚尼/兜帽人对话开启神塔避难所）
  const qNpcs = world.findQuestNpcs();
  if (isList(qNpcs) && qNpcs.length > 0) {
    for (let i = 0; i < qNpcs.length; i++) {
      const npc = qNpcs[i];
      const tag = "qnpc:" + (npc.shortName || npc.id);
      if (isVisited(areaHash, tag)) continue;
      script.setStep("[" + areaInfo.base + "] 交互任务 NPC: " + npc.shortName);
      log("[任务NPC | Quest NPC] 交互 " + npc.shortName + " (d=" + npc.dist + ")");
      const res = nav.interact(npc.shortName || (zone && zone.npcPattern ? zone.npcPattern : PATTERNS.townNpcs), {
        arriveDist: 18,
        expectZoneChange: false,
        moveKey: CONFIG.moveKey,
        combatRadius: CONFIG.combatRadius,
      });
      if (res && res.ok) {
        if (ui.isDialogOpen()) handleOpenDialog(4);
        markVisited(areaHash, tag);
      }
      return true;
    }
  }

  // 3) 激活传送点
  if (!isVisited(areaHash, "waypoint")) {
    const wp = world.findNearest(PATTERNS.waypoint);
    if (wp && wp.dist <= 160) {
      script.setStep("[" + areaInfo.base + "] 激活传送点 | Waypoint");
      const res = nav.interact(PATTERNS.waypoint, {
        arriveDist: 18,
        expectZoneChange: false,
        moveKey: CONFIG.moveKey,
        combatRadius: CONFIG.combatRadius,
      });
      if (res && res.ok) markVisited(areaHash, "waypoint");
      return true;
    }
  }

  // 4) 区域任务物件 / 野兽触手门 / 封印
  const qObjPat = (zone && zone.questObjPattern) ? (zone.questObjPattern + "|" + PATTERNS.questObject) : PATTERNS.questObject;
  const qObj = world.findNearest({ pattern: qObjPat, targetable: true, maxDist: 140 });
  if (qObj && !isVisited(areaHash, "obj:" + qObj.id)) {
    script.setStep("[" + areaInfo.base + "] 交互任务物件: " + qObj.shortName);
    log("[任务物件 | Quest Object] 交互 " + qObj.shortName + " (d=" + qObj.dist + ")");
    const res = nav.interact(qObj.shortName || qObjPat, {
      arriveDist: 18,
      expectZoneChange: false,
      moveKey: CONFIG.moveKey,
      combatRadius: CONFIG.combatRadius,
    });
    if (res && res.ok) markVisited(areaHash, "obj:" + qObj.id);
    return true;
  }

  // 5) 腐化广袤梦境枢纽：优先进入未完成的梦境传送门
  if (zone && zone.isDreamHub) {
    const dreamPat = pickNextDreamPattern();
    if (tryTakeBestTransition(areaHash, dreamPat, zone.backTransitionPattern, "[腐化广袤] 进入梦境")) {
      return true;
    }
    const dreamPortal = world.findNearest(dreamPat);
    if (dreamPortal && dreamPortal.dist > 16) {
      script.setStep("[腐化广袤] 前往梦境入口: " + dreamPortal.shortName);
      nav.interact(dreamPortal.shortName || dreamPat, {
        arriveDist: 18,
        expectZoneChange: true,
        moveKey: CONFIG.moveKey,
        combatRadius: CONFIG.combatRadius,
      });
      return true;
    }
  }

  // 6) 终战区击败野兽后优先进入终局神塔避难所传送门
  if (zone && zone.isFinalBossZone) {
    const portal = world.findNearest(PATTERNS.endgamePortal + "|" + PATTERNS.portal);
    if (portal) {
      script.setStep("[梦魇中枢] 进入终局神塔避难所传送门: " + portal.shortName);
      nav.interact(portal.shortName || PATTERNS.portal, {
        arriveDist: 18,
        expectZoneChange: true,
        moveKey: CONFIG.moveKey,
      });
      return true;
    }
  }

  // 7) 地标导航
  const lmPattern = (zone && zone.landmarkPattern)
    ? zone.landmarkPattern
    : "Boss|Arena|Dream|Nexus|Portal|Quest|Transition|首領|首领|競技場|竞技场|夢境|梦境|傳送門|传送门|任務|任务";
  const lm = world.nearestLandmark(lmPattern) || world.nearestLandmark();
  if (lm && lm.dist > 20 && !isVisited(areaHash, "lm:" + lm.name)) {
    script.setStep("[" + areaInfo.base + "] 前往地标: " + lm.name);
    log("[地标 | Landmark] 前往 " + lm.name + " (" + lm.x + "," + lm.y + ") d=" + lm.dist);
    const moveRes = nav.moveTo(lm.x, lm.y, {
      arriveDist: 18,
      moveKey: CONFIG.moveKey,
      combatRadius: CONFIG.combatRadius,
      skills: CONFIG.skills,
      timeoutMs: 25000,
      label: lm.name,
    });
    if (moveRes && moveRes.arrived) {
      markVisited(areaHash, "lm:" + lm.name);
    }
    return true;
  }

  // 8) 区域出口过图
  const nextPat = zone && zone.nextTransitionPattern ? zone.nextTransitionPattern : PATTERNS.areaTransition;
  const backPat = zone && zone.backTransitionPattern ? zone.backTransitionPattern : "";
  if (tryTakeBestTransition(areaHash, nextPat, backPat, "[" + areaInfo.base + "] 推进下一区域")) {
    return true;
  }

  // 9) 动态前沿探索
  script.setStep("[" + areaInfo.base + "] 探索未知区域 | " + zoneLabel);
  const exp = nav.exploreNext({
    moveKey: CONFIG.moveKey,
    minDist: 25,
    maxDist: 280,
    label: "探索 " + areaInfo.base,
  });
  if (exp && exp.moved) {
    return true;
  }

  log("[探索完成 | Explored] 当前区域 " + areaInfo.raw + " 已探索完毕且暂无新目标。");
  return false;
}

// ── 主循环 (Main State-Machine Loop) ──
function runAct6Campaign() {
  combat.setAutoRules(true);
  const dryRun = script.isDryRun();
  const configuredMaxTicks = Number(script.get("max_ticks", 0) || 0);
  const maxTicks = configuredMaxTicks > 0
    ? configuredMaxTicks
    : (dryRun ? CONFIG.dryRunDefaultTicks : CONFIG.liveDefaultMaxTicks);

  const prevArea = script.get(stateKey("last_area"), "");
  log("=== PoE2 第六章终章自动过剧情启动 | Act 6 Finale Started (dryRun=" + dryRun + ", maxTicks=" + maxTicks + ", resumeFrom=" + (prevArea || "fresh") + ") ===");

  let ticks = 0;
  let stallTicks = 0;

  while (isRunning()) {
    if (maxTicks > 0 && ticks >= maxTicks) {
      log("[停止 | Bounded Exit] 已达到最大步数限制 max_ticks=" + maxTicks + "，安全结束。");
      break;
    }
    ticks++;

    if (!game.inGame()) {
      script.setStep("等待进入游戏 | Waiting for InGame...");
      if (dryRun || !game.waitInGame(15000)) {
        log("[等待超时 | Not In Game] 当前未处于游戏场景，安全退出。");
        break;
      }
    }

    // 启动/每拍生存自检：死亡自动重生 + 地面爆炸/预警主动翻滚躲避
    if ((typeof player.isDead === "function" && player.isDead()) ||
        (typeof ui.isResurrectOpen === "function" && ui.isResurrectOpen())) {
      script.setStep("检测到角色死亡，正在点击重生...");
      log("[生存] 检测到角色死亡，尝试点击重生");
      if (typeof ui.clickResurrect === "function") ui.clickResurrect();
      if (!script.isDryRun()) sleep(600);
      continue;
    }
    if (typeof world.inHazard === "function" && world.inHazard()) {
      script.setStep("检测到地面危险技能，翻滚躲避...");
      if (typeof combat.dodgeHazard === "function") combat.dodgeHazard();
      if (!script.isDryRun()) sleep(140);
      continue;
    }

    // 构筑引擎联动：按角色等级/章节自动同步多技能战斗循环、提示新解锁宝石并检测未分配天赋点
    if (typeof build !== "undefined" && typeof build.checkLevelUpProgression === "function") {
      build.checkLevelUpProgression({ autoAssistInTown: true });
    }
    if (typeof loot !== "undefined" && typeof loot.pickupNearby === "function") {
      loot.pickupNearby({ maxDist: 42, maxItems: 4, dangerRadius: 28 });
    }

    const areaInfo = normalizeAreaCode(game.areaCode());
    const areaHash = game.areaHash();
    const areaLv = game.areaLevel();

    // 已抵达终局神塔避难所 -> 执行终局交接并优雅完成
    if (isEndgameTown(areaInfo.base)) {
      handleEndgameTownHandoff(areaInfo, areaHash);
      break;
    }

    // 非第六章区域安全提示
    if (!isAct6Area(areaInfo.base)) {
      log("[区域提示 | Area Check] 当前区域 " + areaInfo.raw + " (Lv" + areaLv + ") 不属于第六章 (G6_*) 或终局神塔避难所 (G_Endgame_Town)。");
      script.setStep("非第六章区域: " + areaInfo.raw);
      logActiveQuestsIfChanged();
      if (dryRun) {
        log("[Dry-Run] 非第六章区域预览完毕，安全结束。");
        break;
      }
      stallTicks++;
      if (stallTicks >= 2) break;
      sleep(CONFIG.tickSleepMs);
      continue;
    }

    const zone = resolveAct6Zone(areaInfo.base);
    recordCheckpoint(areaInfo, zone ? zone.name : areaInfo.base);
    logAct6SurvivalReminder(areaInfo, zone);
    logActiveQuestsIfChanged();

    const modeTag = areaInfo.isCruel ? " [残酷/Cruel]" : "";
    const zoneDesc = zone ? zone.name : ("动态第六章区域/Dynamic " + areaInfo.base);
    log("[Tick " + ticks + "] 区域=" + areaInfo.raw + modeTag + " (Lv" + areaLv + ") | " + zoneDesc + " | 三梦境完成=" + allThreeAllyDreamsDone());

    const acted = (zone && zone.isTown) || areaInfo.base.toLowerCase() === "g6_town"
      ? handleAct6Town(areaInfo, areaHash, zone)
      : handleCombatZone(areaInfo, areaHash, zone);

    if (acted) {
      stallTicks = 0;
    } else {
      stallTicks++;
      if (stallTicks >= CONFIG.maxStallTicks) {
        log("[安全结束 | Stall Guard] 连续 " + stallTicks + " 轮无新目标，停止等待以免空转。");
        break;
      }
    }

    if (dryRun && ticks >= maxTicks) {
      log("[Dry-Run] 第六章模拟决策循环完成 (" + ticks + " 轮)。");
      break;
    }

    sleep(CONFIG.tickSleepMs);
  }

  nav.clearHighlight();
  log("=== PoE2 第六章脚本结束 | Act 6 Finale Finished (ticks=" + ticks + ") ===");
}

runAct6Campaign();
