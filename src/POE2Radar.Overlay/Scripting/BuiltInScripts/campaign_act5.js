// PoE2 第五章自动过剧情 (欧瑞亚 / 暮光教团)：支持 G5_town / G5_* 与残酷 C_G5_* 路由、任务追踪、首领与动态回退 | Act 5 Oriath Campaign Automation
// 使用方法：可在「模拟测试 (Dry-Run)」模式安全验证决策路径，或切换至游戏前台运行。
// 支持检查点断点续跑 (script.get/script.set)、繁简英三语匹配 ("EN|繁中|简中") 与离线模拟器有限步长退出 (max_ticks)。

"use strict";

// ── 基础配置 (Configuration) ──
const CONFIG = {
  moveKey: "LMB",
  skills: ["Q", "RMB", "E"],
  bossSkills: ["Q", "RMB", "R", "E"],
  combatRadius: 46,
  bossSearchRadius: 260,
  kiteHpPct: 40,
  emergencyHpPct: 28,
  healWellThresholdPct: 90,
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
  questObject: "Quest|Altar|Lever|Valve|Waterwheel|Statue|Pedestal|Seal|Switch|Cage|Cross|任務|任务|祭壇|祭坛|機關|机关|水車|水车|雕像|封印",
  dialogContinue: "Continue|Complete|Accept|Take|Reward|Rescue|Free|Travel|Enter|Sail|Proceed|Talk|繼續|继续|完成|接受|領取|领取|獎勵|奖励|解救|前往|進入|进入|對話|对话",
  dialogClose: "Goodbye|Farewell|Close|Leave|Exit|再會|再見|再见|離開|离开|關閉|关闭",
  dialogSkipVendor: "Buy|Sell|Purchase|Gamble|Disenchant|Respec|Passive|購買|购买|出售|販賣|贩卖|賭博|赌博|分解|重置天賦|重置天赋",
  townNpcs: "Cedrus|賽德魯斯|赛德鲁斯|Elwynian|艾爾溫妮安|埃尔温妮安|HoodedMentor|HoodedOne|Hooded One|連帽者|兜帽人|朦朧者|朦胧者|Sin|罪|Doryani|多里亞尼|多里亚尼|Alva|阿爾瓦|阿尔瓦",
  act6Portal: "AllThatRemains|All That Remains|CorruptedExpanse|G6_|留存之境|僅存之物|仅存之物|殘存之地|残存之地|萬物殘存|万物残存|腐化荒原|腐化疆域|腐化廣袤|腐化广袤",
};

// ── 第五章已知区域路由表 (PoE2 1.0 Act 5: Oriath / Twilight Order) ──
// 同时覆盖 G5_* 及通过 normalizeAreaCode 归一化后的残酷模式 C_G5_*。
const ACT5_ZONES = {
  "G5_1": {
    id: "G5_1",
    name: "Oriath Harbour | 奧瑞亞港口 / 歐瑞亞港口 | 奥瑞亚港口",
    level: 54,
    isTown: false,
    resAdvice: "注意物理与元素伤害，营救赛德鲁斯并击败看守队长欧迪格 | Watch physical & elemental hits; rescue Cedrus & defeat Odyg.",
    bossPattern: "Odyg|WatchSergeant|Watch Sergeant|HarbourGuard|看守隊長|看守队长|歐迪格|欧迪格",
    landmarkPattern: "Odyg|Cedrus|Hideaway|Boss|Arena|歐迪格|欧迪格|賽德魯斯|赛德鲁斯|避難所|避难所|隱秘處|隐秘处|首領|首领",
    questObjPattern: "Cedrus|Cross|Cage|賽德魯斯|赛德鲁斯|十字架|牢籠|牢笼",
    npcPattern: "Cedrus|賽德魯斯|赛德鲁斯|HoodedMentor|HoodedOne|連帽者|兜帽人|朦朧者|朦胧者",
    nextTransitionPattern: "Hideaway|G5_town|避難所|避难所|藏身處|藏身处|隱秘處|隐秘处|Town|城鎮|城镇",
    backTransitionPattern: "Kingsmarch|G4_|Boat|Ship|金斯馬奇|金斯马奇",
  },
  "G5_town": {
    id: "G5_town",
    name: "The Hideaway | 避難所 | 避难所",
    level: 54,
    isTown: true,
    resAdvice: "第五章城镇整备：检查三抗（应对章节抗性惩罚），与赛德鲁斯/艾尔温妮安/兜帽人交接任务 | Act 5 Town: check elemental resistances & turn in quests.",
    npcPattern: PATTERNS.townNpcs,
    nextTransitionPattern: "Slums|Theopolis|G5_2|貧民窟|贫民窟|西奧波利斯|西奥波利斯|Harbour|港口",
    backTransitionPattern: "Kingsmarch|G4_|金斯馬奇|金斯马奇",
  },
  "G5_2": {
    id: "G5_2",
    name: "Slums of Theopolis | 西奧波利斯貧民窟 | 西奥波利斯贫民窟",
    level: 54,
    isTown: false,
    bossPattern: "Ursea|Slumborn|Matron|烏爾西婭|乌尔西娅|貧民窟之母|贫民窟之母",
    landmarkPattern: "Ursea|Cistern|Plaza|Boss|Arena|烏爾西婭|乌尔西娅|蓄水池|廣場|广场|首領|首领",
    nextTransitionPattern: "Cistern|Cisterns|G5_3|Plaza|Patrons|蓄水池|地下水庫|地下水库|贊助者廣場|赞助者广场",
    backTransitionPattern: "Hideaway|G5_town|避難所|避难所",
  },
  "G5_3": {
    id: "G5_3",
    name: "The Cisterns | 蓄水池 | 蓄水池",
    level: 55,
    isTown: false,
    resAdvice: "蓄水池含水车/虫巢支线（永久生命奖励）与害虫领主 | Cisterns: waterwheel/roach nests (permanent life) & Vermin Lord.",
    bossPattern: "VerminLord|Vermin Lord|Vermin|鼠疫領主|害蟲領主|害虫领主",
    landmarkPattern: "Vermin|Waterwheel|Plaza|Boss|Arena|鼠疫|害蟲|害虫|水車|水车|贊助者廣場|赞助者广场|首領|首领",
    questObjPattern: "Waterwheel|Valve|Lever|Roach|Nest|水車|水车|閥門|阀门|機關|机关|蟲巢|虫巢",
    nextTransitionPattern: "Plaza|Patrons|G5_4|贊助者廣場|赞助者广场",
    backTransitionPattern: "Slums|Theopolis|G5_2|貧民窟|贫民窟",
  },
  "G5_4": {
    id: "G5_4",
    name: "Plaza of Patrons | 贊助者廣場 | 赞助者广场",
    level: 55,
    isTown: false,
    resAdvice: "亵渎巨像含高额冰霜伤害，建议冰抗达标 | Profane Colossus deals heavy Cold damage; cap Cold Resistance.",
    bossPattern: "ProfaneColossus|Profane Colossus|Colossus|褻瀆巨像|亵渎巨像",
    landmarkPattern: "Colossus|Pantheon|GrandArena|Grand Arena|Boss|Arena|巨像|萬神殿|万神殿|大競技場|大竞技场|首領|首领",
    nextTransitionPattern: "Pantheon|Eternal|G5_6|GrandArena|Grand Arena|G5_5|永恆萬神殿|永恒万神殿|大競技場|大竞技场",
    backTransitionPattern: "Cistern|Slums|G5_3|G5_2|蓄水池|貧民窟|贫民窟",
  },
  "G5_5": {
    id: "G5_5",
    name: "The Grand Arena | 大競技場 | 大竞技场",
    level: 56,
    isTown: false,
    resAdvice: "可选支线首领斯拉克斯（天赋点奖励），注意重击翻滚规避 | Optional boss Thrax (+2 Passive); dodge-roll heavy slams.",
    bossPattern: "Thrax|Cyclops|Trarthus|斯拉克斯|獨眼巨人|独眼巨人",
    landmarkPattern: "Thrax|Arena|Boss|斯拉克斯|競技場|竞技场|首領|首领",
    nextTransitionPattern: "Plaza|Patrons|G5_4|Pantheon|贊助者廣場|赞助者广场|萬神殿|万神殿",
    backTransitionPattern: "",
  },
  "G5_6": {
    id: "G5_6",
    name: "Eternal Pantheon | 永恆萬神殿 | 永恒万神殿",
    level: 56,
    isTown: false,
    resAdvice: "法诺斯含高额火焰伤害，建议火抗达标；留意雕像解谜机关 | Phanos deals heavy Fire damage; watch statue puzzle.",
    bossPattern: "Phanos|Auria|Disciple|法諾斯|法诺斯",
    landmarkPattern: "Phanos|Statue|Gardens|Cecilia|Tombs|Boss|Arena|法諾斯|法诺斯|雕像|花園|花园|古墓|首領|首领",
    questObjPattern: "Statue|Pedestal|Altar|Plaque|Display|雕像|底座|祭壇|祭坛|石碑",
    nextTransitionPattern: "Gardens|Cecilia|G5_8|Hallowed|Tombs|G5_7|塞西莉亞花園|塞西莉亚花园|聖潔古墓|圣洁古墓",
    backTransitionPattern: "Plaza|Patrons|G5_4|贊助者廣場|赞助者广场",
  },
  "G5_7": {
    id: "G5_7",
    name: "Hallowed Tombs / Blighted Crypt | 聖潔古墓 / 枯疫地穴 | 圣洁古墓 / 枯疫地穴",
    level: 57,
    isTown: false,
    resAdvice: "枯疫地穴首领「枯疫之心」奖励精魂 | Heart of the Blight awards permanent Spirit.",
    bossPattern: "Caelus|BlightedKnight|HeartOfTheBlight|Heart of the Blight|凱魯斯|凯鲁斯|枯疫之心|疫病之心",
    landmarkPattern: "Blight|Crypt|Caelus|Boss|Arena|枯疫|地穴|凱魯斯|凯鲁斯|首領|首领",
    nextTransitionPattern: "Blighted|Crypt|G5_7_2|Gardens|Cecilia|G5_8|Pantheon|G5_6|枯疫地穴|塞西莉亞花園|塞西莉亚花园|萬神殿|万神殿",
    backTransitionPattern: "",
  },
  "G5_8": {
    id: "G5_8",
    name: "Gardens of Cecilia | 塞西莉亞花園 | 塞西莉亚花园",
    level: 57,
    isTown: false,
    landmarkPattern: "Fallen|Estates|HighTemplar|Boss|Arena|陷落莊園|陷落庄园|大聖堂|大圣堂|首領|首领",
    nextTransitionPattern: "Fallen|Estates|G5_9|HighTemplar|High Templar|G5_10|陷落莊園|陷落庄园|大聖堂莊園|大圣堂庄园",
    backTransitionPattern: "Pantheon|G5_6|萬神殿|万神殿",
  },
  "G5_9": {
    id: "G5_9",
    name: "Fallen Estates / Den of Pleasure | 陷落莊園 / 享樂之窟 | 陷落庄园 / 享乐之窟",
    level: 58,
    isTown: false,
    resAdvice: "可选支线首领阿曼多奖励天赋点 | Optional boss Armando (+2 Passive).",
    bossPattern: "Armando|Showman|阿曼多|雜耍師|杂耍师",
    landmarkPattern: "Armando|Pleasure|HighTemplar|Boss|Arena|阿曼多|享樂|享乐|大聖堂|大圣堂|首領|首领",
    nextTransitionPattern: "HighTemplar|High Templar|Estate|G5_10|Den|Pleasure|G5_9_2|大聖堂莊園|大圣堂庄园|享樂之窟|享乐之窟",
    backTransitionPattern: "Gardens|Cecilia|G5_8|花園|花园",
  },
  "G5_10": {
    id: "G5_10",
    name: "Estate of the High Templar | 大聖堂莊園 | 大圣堂庄园",
    level: 58,
    isTown: false,
    resAdvice: "西罗含高额火焰伤害，请确认火抗与治疗药剂充能 | Siro deals heavy Fire damage; verify Fire Res & life flask.",
    bossPattern: "Siro|TorturedBeast|Tortured Beast|西羅|西罗|受刑野獸|受刑野兽",
    landmarkPattern: "Siro|Undercroft|Boss|Arena|西羅|西罗|地下墓室|首領|首领",
    nextTransitionPattern: "Undercroft|G5_11|地下墓室|地窖",
    backTransitionPattern: "Fallen|Gardens|G5_9|G5_8|陷落莊園|陷落庄园|花園|花园",
  },
  "G5_11": {
    id: "G5_11",
    name: "The Undercroft | 地下墓室 | 地下墓室",
    level: 58,
    isTown: false,
    landmarkPattern: "Cradle|Nine|Boss|Arena|九聖搖籃|九圣摇篮|首領|首领",
    nextTransitionPattern: "Cradle|Nine|G5_12|九聖搖籃|九圣摇篮",
    backTransitionPattern: "HighTemplar|Estate|G5_10|大聖堂|大圣堂",
  },
  "G5_12": {
    id: "G5_12",
    name: "Cradle of the Nine | 九聖搖籃 | 九圣摇篮",
    level: 59,
    isTown: false,
    landmarkPattern: "Procession|Hall|Boss|Arena|巡遊大廳|巡游大厅|首領|首领",
    nextTransitionPattern: "Procession|Hall|G5_13|巡遊大廳|巡游大厅",
    backTransitionPattern: "Undercroft|G5_11|地下墓室",
  },
  "G5_13": {
    id: "G5_13",
    name: "The Procession Hall | 巡遊大廳 | 巡游大厅",
    level: 59,
    isTown: false,
    bossPattern: "Paulius|Protector|保利烏斯|保利乌斯|九聖守護者|九圣守护者",
    landmarkPattern: "Paulius|Noble|Terraces|Boss|Arena|保利烏斯|保利乌斯|貴族露台|贵族露台|首領|首领",
    nextTransitionPattern: "Noble|Terraces|G5_14|貴族露台|贵族露台",
    backTransitionPattern: "Cradle|Nine|G5_12|九聖搖籃|九圣摇篮",
  },
  "G5_14": {
    id: "G5_14",
    name: "Noble Terraces | 貴族露台 | 贵族露台",
    level: 60,
    isTown: false,
    resAdvice: "尼禄与马格努斯双首领战（弱火），通关后即将进入第五章终战 | Dual bosses Nero & Magnus (weak to Fire); Act 5 finale ahead.",
    bossPattern: "Nero|Pontifex|Magnus|Gavel|尼祿|尼禄|馬格努斯|马格努斯",
    landmarkPattern: "Nero|Magnus|Square|Saviour|Savior|Boss|Arena|尼祿|尼禄|馬格努斯|马格努斯|救世主廣場|救世主广场|首領|首领",
    nextTransitionPattern: "Square|Saviour|Savior|G5_15|救世主廣場|救世主广场",
    backTransitionPattern: "Procession|Hall|G5_13|巡遊大廳|巡游大厅",
  },
  "G5_15": {
    id: "G5_15",
    name: "Square of the Saviour | 救世主廣場 | 救世主广场",
    level: 60,
    isTown: false,
    isActBossZone: true,
    resAdvice: "第五章关底首领「救世主 卢梅留斯」多阶段高伤物理重击+元素技，请保持满抗并留好翻滚！ | Act 5 Final Boss Lumerius: cap resistances & dodge-roll heavy slams!",
    bossPattern: "Lumerius|Saviour|Savior|TwilightCountess|盧梅留斯|卢梅留斯|盧米留斯|卢米留斯|救世主",
    landmarkPattern: "Lumerius|Saviour|Savior|Arena|Boss|Portal|盧梅留斯|卢梅留斯|盧米留斯|卢米留斯|救世主|競技場|竞技场|首領|首领|傳送門|传送门",
    npcPattern: "HoodedMentor|HoodedOne|Cedrus|Oriana|連帽者|兜帽人|賽德魯斯|赛德鲁斯|奧莉安娜|奥莉安娜|歐莉雅娜|欧莉雅娜|奧麗安娜|奥丽安娜",
    nextTransitionPattern: PATTERNS.act6Portal + "|Portal|傳送門|传送门",
    backTransitionPattern: "Noble|Terraces|G5_14|貴族露台|贵族露台",
  },
};

// ── Jint 4 安全的工具函数 (CLR-array safe helpers) ──
function isList(v) {
  return v != null && typeof v.length === "number";
}

function listLen(v) {
  return isList(v) ? v.length : 0;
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

function isAct5Area(baseCode) {
  if (!baseCode) return false;
  const up = baseCode.toUpperCase();
  return up === "G5_TOWN" || up.indexOf("G5_") === 0;
}

function isPostAct5Area(baseCode) {
  if (!baseCode) return false;
  const up = baseCode.toUpperCase();
  return up === "G6_TOWN" || up.indexOf("G6_") === 0 || up === "G_ENDGAME_TOWN" || up === "ENDGAME_TOWN";
}

function resolveAct5Zone(baseCode) {
  if (ACT5_ZONES[baseCode]) return ACT5_ZONES[baseCode];
  const keys = Object.keys(ACT5_ZONES);
  const low = baseCode.toLowerCase();
  for (let i = 0; i < keys.length; i++) {
    if (keys[i].toLowerCase() === low) return ACT5_ZONES[keys[i]];
  }
  // 子区域前缀回退 (e.g. G5_7_1 -> G5_7, G5_9_2 -> G5_9)
  const parts = baseCode.split("_");
  if (parts.length >= 2) {
    const parent = parts[0] + "_" + parts[1];
    if (ACT5_ZONES[parent]) return ACT5_ZONES[parent];
  }
  return null;
}

// ── 状态持久化与检查点 (Checkpoints via script.get/script.set) ──
function stateKey(suffix) {
  return "act5:" + suffix;
}

function markVisited(areaHash, tag) {
  script.set(stateKey("done:" + areaHash + ":" + tag), true);
}

function isVisited(areaHash, tag) {
  return script.get(stateKey("done:" + areaHash + ":" + tag), false) === true;
}

function recordCheckpoint(areaInfo, zoneName) {
  script.set(stateKey("last_area"), areaInfo.raw);
  script.set(stateKey("last_base_area"), areaInfo.base);
  script.set(stateKey("cruel_mode"), areaInfo.isCruel);
  if (zoneName) script.set(stateKey("last_zone_name"), zoneName);
}

// ── 生存与抗性提醒 (Act 5 Resistance Penalty & Survival Guard) ──
function logAct5SurvivalReminder(areaInfo, zone) {
  const actWarnKey = stateKey("warned_res_penalty");
  if (!script.get(actWarnKey, false)) {
    log("[生存/抗性提醒 | Survival] 第五章欧瑞亚含累计元素抗性惩罚！请确认火/冰/电抗尽量接近 75%，并开启自动喝药与翻滚躲避。");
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
    log("[紧急保命 | Survival] 当前生命=" + hp + "%，触发翻滚避险");
    input.tap("Space", 40);
    sleep(150);
    return true;
  }
  return false;
}

// ── 任务追踪日志 (Active Quest Inspection via quest.active()) ──
function logActiveQuestsIfChanged() {
  const active = quest.active();
  if (!isList(active) || active.length === 0) return [];
  const summaryParts = [];
  for (let i = 0; i < active.length && i < 4; i++) {
    const q = active[i];
    summaryParts.push((q.title || q.id || "Quest") + (q.detail ? "(" + q.detail + ")" : ""));
  }
  const summary = summaryParts.join(" | ");
  if (script.get(stateKey("last_quest_sig"), "") !== summary) {
    log("[任务追踪 | Active Quests] " + summary);
    script.set(stateKey("last_quest_sig"), summary);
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

    // 1) 优先选择明确的任务/推进选项
    let picked = ui.selectDialog(PATTERNS.dialogContinue, 260);
    if (picked && picked.ok) {
      log("[对话 | Dialog] " + title + " -> 点击任务选项: " + (picked.option ? picked.option.text : ""));
      handled = true;
      if (script.isDryRun()) break;
      continue;
    }

    // 2) 其次选择首个非商店、非关闭的剧情选项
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

    // 3) 收尾关闭对话
    const bye = ui.selectDialog(PATTERNS.dialogClose, 200);
    if (!bye || !bye.ok) ui.closeDialog(false, 200);
    handled = true;
    break;
  }
  return handled;
}

// ── 城镇流程 (The Hideaway / G5_town) ──
function handleAct5Town(areaInfo, areaHash, zone) {
  script.setStep("[Act 5 城镇] " + (zone ? zone.name : areaInfo.raw));

  // 1) 若当前已打开对话，先处理完
  if (ui.isDialogOpen()) {
    handleOpenDialog(4);
    return true;
  }

  // 2) 低血量或低蓝量先使用治疗之井
  const vit = player.vitals();
  if ((vit.hpPct < CONFIG.healWellThresholdPct || vit.manaPct < CONFIG.healWellThresholdPct)
      && !isVisited(areaHash, "healing_well")) {
    const well = world.findNearest(PATTERNS.healingWell);
    if (well) {
      script.setStep("[Act 5 城镇] 前往治疗之井回复 | Healing Well");
      log("[城镇 | Town] 使用治疗之井: " + well.shortName + " (HP=" + vit.hpPct + "% MP=" + vit.manaPct + "%)");
      const res = nav.interact(PATTERNS.healingWell, {
        arriveDist: 18,
        expectZoneChange: false,
        moveKey: CONFIG.moveKey,
      });
      if (res && res.ok) markVisited(areaHash, "healing_well");
      return true;
    }
  }

  // 3) 激活城镇传送点
  if (!isVisited(areaHash, "waypoint")) {
    const wp = world.findNearest(PATTERNS.waypoint);
    if (wp) {
      script.setStep("[Act 5 城镇] 激活传送点 | Waypoint");
      const res = nav.interact(PATTERNS.waypoint, {
        arriveDist: 18,
        expectZoneChange: false,
        moveKey: CONFIG.moveKey,
      });
      if (res && res.ok) markVisited(areaHash, "waypoint");
      return true;
    }
  }

  // 4) 优先交互带任务标记的城镇 NPC (赛德鲁斯 / 艾尔温妮安 / 兜帽人)
  const qNpcs = world.findQuestNpcs();
  if (isList(qNpcs) && qNpcs.length > 0) {
    for (let i = 0; i < qNpcs.length; i++) {
      const npc = qNpcs[i];
      const npcTag = "npc:" + (npc.shortName || npc.id);
      if (isVisited(areaHash, npcTag)) continue;
      script.setStep("[Act 5 城镇] 交接任务 NPC: " + npc.shortName);
      log("[城镇 | Town] 交互任务 NPC: " + npc.shortName + " (d=" + npc.dist + ")");
      const res = nav.interact(npc.shortName || PATTERNS.townNpcs, {
        arriveDist: 18,
        expectZoneChange: false,
        moveKey: CONFIG.moveKey,
      });
      if (res && res.ok) {
        if (ui.isDialogOpen()) handleOpenDialog(4);
        markVisited(areaHash, npcTag);
      }
      return true;
    }
  }

  // 5) 寻找出城区域出口（优先匹配下一张图，其次任意未访问出口）
  const nextPat = zone && zone.nextTransitionPattern ? zone.nextTransitionPattern : PATTERNS.areaTransition;
  const backPat = zone && zone.backTransitionPattern ? zone.backTransitionPattern : "";
  const acted = tryTakeBestTransition(areaHash, nextPat, backPat, "[Act 5 城镇] 出城推进");
  if (acted) return true;

  // 6) 若尚未看到出口，探索城镇边缘
  const exp = nav.exploreNext({ moveKey: CONFIG.moveKey, label: "探索第五章城镇" });
  return !!(exp && exp.moved);
}

// ── 战斗与首领处理 (Combat & Multi-Phase Boss Handler) ──
function handleCombatAndBosses(areaInfo, areaHash, zone) {
  checkEmergencySurvival();

  // 1) 检查视野内存活的首领 / 传奇怪（含暂不可选的转阶段首领）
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

    script.setStep("[Act 5 首领战 | Boss] " + targetBoss.shortName + " (HP " + targetBoss.hpPct + "%)");
    log("[首领战 | Boss] 发现首领 " + targetBoss.shortName + " HP=" + targetBoss.hpPct + "% targetable=" + targetBoss.targetable + " d=" + targetBoss.dist);

    if (!targetBoss.targetable) {
      // 多阶段转换/唤醒期间先清理周围小怪并保持安全距离
      const adds = world.findMonsters(CONFIG.combatRadius);
      if (isList(adds) && adds.length > 0) {
        combat.clearNearby({
          radius: CONFIG.combatRadius,
          skills: CONFIG.skills,
          kiteHpPct: CONFIG.kiteHpPct,
        });
      } else if (targetBoss.dist > 36) {
        nav.stepToward(targetBoss.x, targetBoss.y, {
          moveKey: CONFIG.moveKey,
          arriveDist: 28,
          label: "接近首领 " + targetBoss.shortName,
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
        combat.clearNearby({ radius: CONFIG.combatRadius + 14, skills: CONFIG.bossSkills, kiteHpPct: CONFIG.kiteHpPct + 5, timeoutMs: 10000 });
      }
      if (typeof loot !== "undefined" && typeof loot.pickupNearby === "function") {
        loot.pickupNearby({ maxDist: 55, maxItems: 8, dangerRadius: 24 });
      }
    }

    if (zone && zone.isActBossZone) {
      script.set(stateKey("lumerius_engaged"), true);
    }
    return true;
  }

  // 2) 清理近身敌对怪物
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

  // 1) 优先匹配指定前方出口模式（且非回退出口）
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

  // 2) 其次选择未访问过且非回退方向的出口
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

  // 3) 兜底：若只有一个出口（如支线死路/首领房），使用之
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

// ── 野外推进（已知路由 + 动态 G5_* 回退引擎）──
function handleCombatZone(areaInfo, areaHash, zone) {
  const zoneLabel = zone ? zone.name : ("第五章未知区域 | Act 5 Dynamic Zone (" + areaInfo.base + ")");

  // 0) 处理可能打开的剧情对话框
  if (ui.isDialogOpen()) {
    handleOpenDialog(4);
    return true;
  }

  // 1) 首领战 & 近身清怪
  if (handleCombatAndBosses(areaInfo, areaHash, zone)) {
    return true;
  }

  // 2) 任务标记 NPC 优先交互（含动态 G5_* 区域的任意任务 NPC）
  const qNpcs = world.findQuestNpcs();
  if (isList(qNpcs) && qNpcs.length > 0) {
    for (let i = 0; i < qNpcs.length; i++) {
      const npc = qNpcs[i];
      const tag = "qnpc:" + (npc.shortName || npc.id);
      if (isVisited(areaHash, tag)) continue;
      script.setStep("[" + areaInfo.base + "] 交互任务 NPC: " + npc.shortName);
      log("[任务NPC | Quest NPC] 交互 " + npc.shortName + " (marker=" + npc.hasQuestMarker + ", d=" + npc.dist + ")");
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

  // 3) 激活传送点 / 检查点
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

  // 4) 区域任务物件 / 机关 / 雕像 / 水车 / 十字架
  const qObjPattern = (zone && zone.questObjPattern) ? (zone.questObjPattern + "|" + PATTERNS.questObject) : PATTERNS.questObject;
  const qObj = world.findNearest({ pattern: qObjPattern, targetable: true, maxDist: 140 });
  if (qObj && !isVisited(areaHash, "obj:" + qObj.id)) {
    script.setStep("[" + areaInfo.base + "] 交互任务物件: " + qObj.shortName);
    log("[任务物件 | Quest Object] 交互 " + qObj.shortName + " (d=" + qObj.dist + ")");
    const res = nav.interact(qObj.shortName || qObjPattern, {
      arriveDist: 18,
      expectZoneChange: false,
      moveKey: CONFIG.moveKey,
      combatRadius: CONFIG.combatRadius,
    });
    if (res && res.ok) markVisited(areaHash, "obj:" + qObj.id);
    return true;
  }

  // 5) 前往高优先级地标（Boss / Arena / Quest / 下一区域入口）
  const lmPattern = (zone && zone.landmarkPattern)
    ? zone.landmarkPattern
    : "Boss|Arena|Quest|Transition|Portal|Exit|首領|首领|競技場|竞技场|任務|任务|出口|傳送門|传送门";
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

  // 6) 若在第五章关底且已击杀卢米留斯（无存活 Boss），寻找通往第六章传送门/出口
  if (zone && zone.isActBossZone) {
    const bossLeft = world.findBosses(300);
    if (!isList(bossLeft) || bossLeft.length === 0) {
      if (script.get(stateKey("lumerius_engaged"), false)) {
        script.set(stateKey("lumerius_defeated"), true);
        log("[第五章通关 | Act 5 Boss Defeated] 救世主卢米留斯已击败，准备前往第六章「残存之地」！");
      }
      const portal = world.findNearest(PATTERNS.act6Portal + "|" + PATTERNS.portal);
      if (portal) {
        script.setStep("[Act 5 终战] 进入第六章传送门: " + portal.shortName);
        nav.interact(portal.shortName || PATTERNS.portal, {
          arriveDist: 18,
          expectZoneChange: true,
          moveKey: CONFIG.moveKey,
        });
        return true;
      }
    }
  }

  // 7) 优先通过前方出口进入下一张图
  const nextPat = zone && zone.nextTransitionPattern ? zone.nextTransitionPattern : PATTERNS.areaTransition;
  const backPat = zone && zone.backTransitionPattern ? zone.backTransitionPattern : "";
  if (tryTakeBestTransition(areaHash, nextPat, backPat, "[" + areaInfo.base + "] 前往下一区域")) {
    return true;
  }

  // 8) 探索未知前沿区域以发现 Boss / 地标 / 出口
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
function runAct5Campaign() {
  combat.setAutoRules(true);
  const dryRun = script.isDryRun();
  const configuredMaxTicks = Number(script.get("max_ticks", 0) || 0);
  const maxTicks = configuredMaxTicks > 0
    ? configuredMaxTicks
    : (dryRun ? CONFIG.dryRunDefaultTicks : CONFIG.liveDefaultMaxTicks);

  const prevArea = script.get(stateKey("last_area"), "");
  log("=== PoE2 第五章自动过剧情启动 | Act 5 Campaign Started (dryRun=" + dryRun + ", maxTicks=" + maxTicks + ", resumeFrom=" + (prevArea || "fresh") + ") ===");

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

    // 已推进至第六章或终局 -> 标记第五章完成并优雅退出
    if (isPostAct5Area(areaInfo.base)) {
      script.set(stateKey("completed"), true);
      script.setStep("第五章已完成 -> 已进入 " + areaInfo.raw);
      log("[第五章完成 | Act 5 Complete] 当前已抵达 " + areaInfo.raw + "，可切换至 campaign_act6.js 继续第六章终战！");
      break;
    }

    // 非第五章区域提示（仍允许在模拟/测试中安全单步或退出）
    if (!isAct5Area(areaInfo.base)) {
      log("[区域提示 | Area Check] 当前区域 " + areaInfo.raw + " (Lv" + areaLv + ") 不属于第五章 (G5_*)；按通用探索/退出策略安全处理。");
      script.setStep("非第五章区域: " + areaInfo.raw);
      logActiveQuestsIfChanged();
      if (dryRun) {
        log("[Dry-Run] 非第五章区域预览完毕，安全结束。");
        break;
      }
      stallTicks++;
      if (stallTicks >= 2) break;
      sleep(CONFIG.tickSleepMs);
      continue;
    }

    const zone = resolveAct5Zone(areaInfo.base);
    recordCheckpoint(areaInfo, zone ? zone.name : areaInfo.base);
    logAct5SurvivalReminder(areaInfo, zone);
    logActiveQuestsIfChanged();

    const modeTag = areaInfo.isCruel ? " [残酷/Cruel]" : "";
    const zoneDesc = zone ? zone.name : ("动态第五章区域/Dynamic " + areaInfo.base);
    log("[Tick " + ticks + "] 区域=" + areaInfo.raw + modeTag + " (Lv" + areaLv + ") | " + zoneDesc);

    const acted = (zone && zone.isTown) || areaInfo.base.toLowerCase() === "g5_town"
      ? handleAct5Town(areaInfo, areaHash, zone)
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
      log("[Dry-Run] 第五章模拟决策循环完成 (" + ticks + " 轮)。");
      break;
    }

    sleep(CONFIG.tickSleepMs);
  }

  nav.clearHighlight();
  log("=== PoE2 第五章脚本结束 | Act 5 Campaign Finished (ticks=" + ticks + ") ===");
}

runAct5Campaign();
