// PoE2 第一章全自动剧情脚本 / Act 1 Full Campaign (Riverbank -> Clearfell -> Ogham Manor -> Count Geonor)
// 支持任意第一章区域断点续跑 (script.get/set)、残酷难度 (C_G1_*) 自动归一、简繁英三语匹配与 Dry-Run / 离线模拟安全退出。

const CONFIG = {
  moveKey: "LMB",
  skills: ["Q", "RMB"],
  combatRadius: 44,
  bossSearchRadius: 240,
  kiteHpPct: 35,
  healTownHpPct: 95,
  healTownManaPct: 95,
  navTimeoutMs: 25000,
  bossCombatTimeoutMs: 18000,
  interactTimeoutMs: 12000,
  tickSleepMs: 180,
  dryRunMaxTicks: 3,
  defaultMaxTicks: 1200,
  maxStagnantTicks: 10,
  maxZoneRevisitsWithoutProgress: 2,
  includeOptionalSideRewards: true, // 包含 10% 冰抗 / +2 天赋点 / +30 精魂 / +20 最大生命 / 分解台等永久奖励支线
};

// ── 通用三语匹配常量 (EN|繁中|简中) ──
const PATTERNS = {
  waypoint: "Waypoint|傳送點|传送点",
  healingWell: "HealingWell|Healing Well|治療之井|治疗之井",
  checkpoint: "Checkpoint|檢查點|检查点",
  areaTransition: "AreaTransition|Area Transition|區域出口|区域出口",
  goodbye: "Goodbye|Farewell|Leave|Close|再會|再見|再见|離開|离开|關閉|关闭",
  continueDialog: "Continue|Accept|Complete|Reward|Take|Help|Talk|繼續|继续|接受|完成|獎勵|奖励|交付|領取|领取",
  questAdvance: "Reaching Clearfell|Secrets in the Dark|Treacherous Ground|The Mysterious Shade|Sorrow Among Stones|The Mad Wolf of Ogham|Ominous Altars|Finding the Forge|Una's Lute|抵達皆伐|抵达皆伐|黑暗中的秘密|險惡之地|险恶之地|神秘陰影|神秘阴影|石中哀傷|石中哀伤|奧格姆的瘋狼|奥格姆的疯狼|不祥祭壇|不祥祭坛|尋找鍛爐|寻找锻炉|烏娜的魯特琴|乌娜的鲁特琴",
  townNpcs: {
    una: "Una|烏娜|乌娜",
    renly: "Renly|倫利|伦利",
    finn: "Finn|芬恩",
    hooded: "HoodedMentor|HoodedOne|The Hooded One|蒙面者|兜帽密師|兜帽密师|兜帽人",
    leitis: "Leitis|蕾提絲|蕾提丝",
    lachlann: "Lachlann|拉克蘭|拉克兰",
  },
};

// ── 第一章完整区域路由表 (基于 Localization.cs AreaNames & CustomLandmarks.json) ──
const ACT1_ZONES = {
  "G1_1": {
    order: 1,
    name: "The Riverbank|河岸|河岸",
    isTown: false,
    optional: false,
    bossPattern: "Miller|BloatedMiller|Bloated Miller|浮腫米勒|浮肿米勒|浮肿的伐木工|磨坊主",
    bossMilestone: "a1_miller_killed",
    landmarks: [
      { id: "riverbank_boss", pattern: "Miller|Boss|Arena|浮腫米勒|浮肿米勒|磨坊主|首領|首领", milestone: "a1_miller_killed" },
    ],
    interactables: [
      { id: "riverbank_chest", pattern: "Chest|Weapon|Cache|寶箱|宝箱|武器", optional: true },
    ],
    nextTransition: "Clearfell|Encampment|Town|G1_town|皆伐營地|皆伐营地",
    nextLandmark: "Clearfell|Encampment|Town|皆伐營地|皆伐营地",
    avoidTransition: "",
  },
  "G1_town": {
    order: 2,
    name: "Clearfell Encampment|皆伐營地|皆伐营地",
    isTown: true,
    optional: false,
    npcs: [
      PATTERNS.townNpcs.una,
      PATTERNS.townNpcs.renly,
      PATTERNS.townNpcs.hooded,
      PATTERNS.townNpcs.finn,
    ],
    nextTransition: "Clearfell|G1_2|皆伐荒野|皆伐",
    nextLandmark: "Clearfell|皆伐荒野|皆伐",
    avoidTransition: "Riverbank|G1_1|河岸",
  },
  "G1_2": {
    order: 3,
    name: "Clearfell|皆伐|皆伐荒野",
    isTown: false,
    optional: false,
    bossPattern: "Beira|HagWitch|Rotten|貝伊拉|贝伊拉|貝拉|贝拉|腐敗獸群|腐烂贝拉",
    bossMilestone: "a1_beira_killed",
    landmarks: [
      { id: "clearfell_beira", pattern: "Beira|HagWitch|Cold Res|貝伊拉|贝伊拉|腐爛貝拉|腐烂贝拉|冰抗", milestone: "a1_beira_killed" },
      { id: "clearfell_mud_burrow", pattern: "Mud Burrow|MudBurrow|泥沼陋居", milestone: "a1_devourer_killed", optional: true },
    ],
    interactables: [],
    nextTransitionWhen: [
      { requireNotDone: "a1_devourer_killed", optional: true, pattern: "MudBurrow|Mud Burrow|G1_3|泥沼陋居", landmark: "Mud Burrow|泥沼陋居" },
      { pattern: "Grelwood|OldForest|G1_4|葛瑞爾林|葛瑞尔林", landmark: "The Grelwood|Grelwood|葛瑞爾林|葛瑞尔林" },
    ],
    nextTransition: "Grelwood|OldForest|MudBurrow|Mud Burrow|葛瑞爾林|葛瑞尔林|泥沼陋居",
    nextLandmark: "The Grelwood|Mud Burrow|葛瑞爾林|葛瑞尔林|泥沼陋居",
    avoidTransition: "Town|Encampment|G1_town|皆伐營地|皆伐营地",
  },
  "G1_3": {
    order: 4,
    name: "Mud Burrow|泥沼陋居|泥沼陋居",
    isTown: false,
    optional: true,
    bossPattern: "Devourer|吞噬獸|吞噬兽",
    bossMilestone: "a1_devourer_killed",
    landmarks: [
      { id: "mud_devourer", pattern: "To Devourer|Devourer|吞噬獸|吞噬兽", milestone: "a1_devourer_killed" },
    ],
    interactables: [],
    nextTransition: "Clearfell|G1_2|皆伐荒野|皆伐",
    nextLandmark: "Clearfell|皆伐荒野|皆伐",
    avoidTransition: "",
  },
  "G1_4": {
    order: 5,
    name: "The Grelwood|葛瑞爾林|葛瑞尔林",
    isTown: false,
    optional: false,
    bossPattern: "Bramble|Brambleghast|PlantBoss|移動荊棘|移动荆棘|荊棘|荆棘",
    bossMilestone: "a1_bramble_killed",
    landmarks: [
      { id: "grelwood_tree", pattern: "The Corpse Tree|Corpse Tree|屍樹|尸树", milestone: "a1_corpse_tree_visited" },
      { id: "grelwood_bramble", pattern: "The Moving Bramble|PlantBoss|移動荊棘|移动荆棘", milestone: "a1_bramble_killed", optional: true },
      { id: "grelwood_hut", pattern: "Areagne|Hut|阿瑞涅小屋", milestone: "a1_areagne_hut", optional: true },
    ],
    interactables: [
      { id: "grelwood_corpse_tree", pattern: "CorpseTree|Corpse Tree|Hooded|Runed|Tree|屍樹|尸树|兜帽人|符文", milestone: "a1_hooded_freed" },
    ],
    nextTransitionWhen: [
      { requireNotDone: "a1_red_vale_done", pattern: "RedVale|Red Vale|G1_5|赤谷|緋紅谷", landmark: "The Red Vale|Red Vale|赤谷|緋紅谷" },
      { pattern: "GrimTangle|Grim Tangle|G1_6|纏繞幽暗|缠绕幽暗|陰鬱纏繞", landmark: "The Grim Tangle|Grim Tangle|纏繞幽暗|缠绕幽暗" },
    ],
    nextTransition: "GrimTangle|Grim Tangle|RedVale|Red Vale|纏繞幽暗|缠绕幽暗|赤谷",
    nextLandmark: "The Grim Tangle|The Red Vale|纏繞幽暗|缠绕幽暗|赤谷",
    avoidTransition: "Clearfell|G1_2|皆伐荒野|皆伐",
  },
  "G1_5": {
    order: 6,
    name: "The Red Vale|赤谷|赤谷",
    isTown: false,
    optional: false,
    bossPattern: "RustKing|Rust King|鏽蝕之王|锈蚀之王",
    bossMilestone: "a1_red_vale_done",
    landmarks: [
      { id: "red_vale_obelisk", pattern: "Obelisk|Altar|Runed|Rust|方尖碑|祭壇|祭坛|符文|鏽蝕|锈蚀", milestone: "a1_red_vale_done" },
    ],
    interactables: [
      { id: "red_vale_altar", pattern: "Obelisk|Altar|Runed|Rust|Quest|方尖碑|祭壇|祭坛|符文|任務|任务", repeatUntilMilestone: "a1_red_vale_done" },
    ],
    nextTransition: "Grelwood|OldForest|G1_4|葛瑞爾林|葛瑞尔林",
    nextLandmark: "The Grelwood|Grelwood|葛瑞爾林|葛瑞尔林",
    avoidTransition: "",
  },
  "G1_6": {
    order: 7,
    name: "The Grim Tangle|纏繞幽暗|缠绕幽暗",
    isTown: false,
    optional: false,
    bossPattern: "Ervig|Druid|RottenDruid|厄維格|厄维格|德魯伊|德鲁伊",
    bossMilestone: "a1_druid_killed",
    landmarks: [
      { id: "grim_druid", pattern: "Den of the Druid|BossArena|德魯伊巢穴|德鲁伊巢穴", milestone: "a1_druid_killed", optional: true },
    ],
    interactables: [],
    nextTransition: "Cemetery|Graveyard|G1_7|永恆墓園|永恒墓园",
    nextLandmark: "Cemetery of the Eternals|Cemetery|永恆墓園|永恒墓园",
    avoidTransition: "Grelwood|IntroArea|G1_4|葛瑞爾林|葛瑞尔林",
  },
  "G1_7": {
    order: 8,
    name: "Cemetery of the Eternals|永恆墓園|永恒墓园",
    isTown: false,
    optional: false,
    bossPattern: "Lachlann|拉克蘭|拉克兰",
    bossMilestone: "a1_lachlann_killed",
    landmarks: [
      { id: "cemetery_mausoleum", pattern: "Mausoleum of the Praetor|Mausoleum|執政官陵墓|执政官陵墓", milestone: "a1_draven_killed" },
      { id: "cemetery_tomb", pattern: "Tomb of the Consort|Tomb|妃子之墓", milestone: "a1_asinia_killed" },
      { id: "cemetery_arena", pattern: "Arena|Hunting Grounds|GraveyardArena|競技場|竞技场|狩獵場|狩猎场", milestone: "a1_lachlann_killed" },
    ],
    interactables: [
      { id: "cemetery_lachlann_npc", pattern: "Lachlann|Memorial|Gate|拉克蘭|拉克兰|紀念門|纪念门|大門|大门", milestone: "a1_lachlann_gate_opened" },
    ],
    nextTransitionWhen: [
      { requireNotDone: "a1_draven_killed", pattern: "Mausoleum|G1_8|執政官陵墓|执政官陵墓", landmark: "Mausoleum of the Praetor|執政官陵墓|执政官陵墓" },
      { requireNotDone: "a1_asinia_killed", pattern: "Tomb|G1_9|妃子之墓", landmark: "Tomb of the Consort|妃子之墓" },
      { pattern: "HuntingGrounds|Hunting Grounds|G1_11|狩獵場|狩猎场", landmark: "Arena / Hunting Grounds|Hunting Grounds|狩獵場|狩猎场" },
    ],
    nextTransition: "HuntingGrounds|Hunting Grounds|G1_11|狩獵場|狩猎场",
    nextLandmark: "Arena / Hunting Grounds|Hunting Grounds|狩獵場|狩猎场",
    avoidTransition: "GrimTangle|Grim Tangle|G1_6|纏繞幽暗|缠绕幽暗",
  },
  "G1_8": {
    order: 9,
    name: "Mausoleum of the Praetor|執政官陵墓|执政官陵墓",
    isTown: false,
    optional: false,
    bossPattern: "Draven|Praetor|德雷文|執政官|执政官",
    bossMilestone: "a1_draven_killed",
    landmarks: [
      { id: "mausoleum_boss", pattern: "MausoleumBoss|Arena|Draven|德雷文|首領|首领", milestone: "a1_draven_killed" },
    ],
    interactables: [
      { id: "mausoleum_key", pattern: "Memorial|Key|Tomb|Quest|紀念|纪念|鑰匙|钥匙|任務|任务", milestone: "a1_draven_key" },
    ],
    nextTransition: "Cemetery|Graveyard|G1_7|永恆墓園|永恒墓园",
    nextLandmark: "Cemetery of the Eternals|Cemetery|永恆墓園|永恒墓园",
    avoidTransition: "",
  },
  "G1_9": {
    order: 10,
    name: "Tomb of the Consort|妃子之墓|妃子之墓",
    isTown: false,
    optional: false,
    bossPattern: "Asinia|Consort|阿西尼亞|阿西尼亚",
    bossMilestone: "a1_asinia_killed",
    landmarks: [
      { id: "tomb_boss", pattern: "Asinia|TombBoss|Arena|阿西尼亞|阿西尼亚|首領|首领", milestone: "a1_asinia_killed" },
      { id: "tomb_trove", pattern: "Embattled Trove|激戰寶藏|激战宝藏", milestone: "a1_tomb_trove", optional: true },
    ],
    interactables: [
      { id: "tomb_key", pattern: "Memorial|Key|Consort|Quest|紀念|纪念|鑰匙|钥匙|任務|任务", milestone: "a1_asinia_key" },
    ],
    nextTransition: "Cemetery|Graveyard|G1_7|永恆墓園|永恒墓园",
    nextLandmark: "Cemetery of the Eternals|Cemetery|永恆墓園|永恒墓园",
    avoidTransition: "",
  },
  "G1_10": {
    order: 11,
    name: "Graveyard Arena|永恆墓園競技場|永恒墓园竞技场",
    isTown: false,
    optional: false,
    bossPattern: "Lachlann|拉克蘭|拉克兰",
    bossMilestone: "a1_lachlann_killed",
    landmarks: [
      { id: "graveyard_arena_exit", pattern: "Hunting Grounds|Cemetery|狩獵場|狩猎场|永恆墓園|永恒墓园" },
    ],
    interactables: [],
    nextTransition: "HuntingGrounds|Hunting Grounds|G1_11|Cemetery|G1_7|狩獵場|狩猎场|永恆墓園|永恒墓园",
    nextLandmark: "Hunting Grounds|狩獵場|狩猎场",
    avoidTransition: "",
  },
  "G1_11": {
    order: 12,
    name: "Hunting Grounds|狩獵場|狩猎场|猎场",
    isTown: false,
    optional: false,
    bossPattern: "Crowbell|鴉鈴|鸦铃|鴉鐘|鸦钟|悬铃巨鸦",
    bossMilestone: "a1_crowbell_killed",
    landmarks: [
      { id: "hg_crowbell_start", pattern: "Crowbell Start|鴉鈴|鴉鐘起點|鸦钟起点", milestone: "a1_crowbell_killed", optional: true },
      { id: "hg_crowbell_arena", pattern: "Crowbell Arena|鴉鈴|鴉鐘競技場|鸦钟竞技场", milestone: "a1_crowbell_killed", optional: true },
      { id: "hg_ritual", pattern: "Ritual Site|Dryadic Ritual|祭祀點|祭祀点|樹精祭祀|树精祭祀", milestone: "a1_hg_ritual", optional: true },
    ],
    interactables: [],
    nextTransitionWhen: [
      { requireNotDone: "a1_king_in_mists_killed", optional: true, pattern: "Freythorn|Canopy|G1_12|弗雷索恩", landmark: "Freythorn|弗雷索恩" },
      { pattern: "OghamFarmlands|Farmlands|Bramble|G1_13|奧格姆農地|奥格姆农地|奧格姆農田|奥格姆农田", landmark: "Ogham Farmlands|奧格姆農地|奥格姆农地|奧格姆農田|奥格姆农田" },
    ],
    nextTransition: "OghamFarmlands|Farmlands|G1_13|奧格姆農地|奥格姆农地|奧格姆農田|奥格姆农田",
    nextLandmark: "Ogham Farmlands|奧格姆農地|奥格姆农地|奧格姆農田|奥格姆农田",
    avoidTransition: "Cemetery|Graveyard|G1_7|永恆墓園|永恒墓园",
  },
  "G1_12": {
    order: 13,
    name: "Freythorn|弗雷索恩|弗雷索恩",
    isTown: false,
    optional: true,
    bossPattern: "KingInTheMists|King in the Mists|MistKing|迷霧之王|迷雾之王",
    bossMilestone: "a1_king_in_mists_killed",
    landmarks: [
      { id: "freythorn_boss", pattern: "The King in the Mists|CanopyArena|迷霧之王|迷雾之王", milestone: "a1_king_in_mists_killed" },
    ],
    interactables: [
      { id: "freythorn_ritual", pattern: "Ritual|Altar|祭祀|祭壇|祭坛", repeatUntilMilestone: "a1_king_in_mists_killed" },
    ],
    nextTransition: "HuntingGrounds|Hunting Grounds|G1_11|狩獵場|狩猎场",
    nextLandmark: "Hunting Grounds|狩獵場|狩猎场",
    avoidTransition: "",
  },
  "G1_13_1": {
    order: 14,
    name: "Ogham Farmlands|奧格姆農田|奥格姆农田",
    isTown: false,
    optional: false,
    bossPattern: "CropCircle|Rare|Boss|麥田|麦田|首領|首领",
    bossMilestone: "a1_farmlands_boss",
    landmarks: [
      { id: "farmlands_lute", pattern: "Una's Lute|YurtUna|烏娜的魯特琴|乌娜的鲁特琴", milestone: "a1_unas_lute", optional: true },
      { id: "farmlands_crop", pattern: "Crop Circle|麥田怪圈|麦田怪圈", milestone: "a1_crop_circle", optional: true },
    ],
    interactables: [
      { id: "farmlands_lute_obj", pattern: "Lute|YurtUna|Una|魯特琴|鲁特琴|烏娜|乌娜", milestone: "a1_unas_lute", optional: true },
    ],
    nextTransition: "OghamVillage|Ogham Village|RoadVillage|G1_13_2|奧格姆村|奥格姆村",
    nextLandmark: "Ogham Village|奧格姆村|奥格姆村",
    avoidTransition: "HuntingGrounds|Hunting Grounds|G1_11|狩獵場|狩猎场",
  },
  "G1_13_2": {
    order: 15,
    name: "Ogham Village|奧格姆村|奥格姆村",
    isTown: false,
    optional: false,
    bossPattern: "Executioner|劊子手|刽子手",
    bossMilestone: "a1_executioner_killed",
    landmarks: [
      { id: "village_tools", pattern: "Renly's Tools|Blacksmith|Salvaging Bench|倫利的工具|伦利的工具|分解台", milestone: "a1_renlys_tools", optional: true },
      { id: "village_exec", pattern: "Executioner's Block|VillageArena|劊子手刑台|刽子手刑台", milestone: "a1_executioner_killed" },
    ],
    interactables: [
      { id: "village_tools_obj", pattern: "Smithing|Tools|Renly|Blacksmith|工具|倫利|伦利|鍛造|锻造", milestone: "a1_renlys_tools", optional: true },
      { id: "village_leitis", pattern: "Leitis|Cage|Guillotine|蕾提絲|蕾提丝|牢籠|牢笼", milestone: "a1_leitis_freed" },
    ],
    nextTransition: "ManorRamparts|Ramparts|G1_14|莊園城牆|庄园城墙",
    nextLandmark: "The Manor Ramparts|Ramparts|Executioner's Block|莊園城牆|庄园城墙",
    avoidTransition: "OghamFarmlands|Farmlands|G1_13_1|奧格姆農田|奥格姆农田",
  },
  "G1_14": {
    order: 16,
    name: "The Manor Ramparts|莊園城牆|庄园城墙",
    isTown: false,
    optional: false,
    bossPattern: "",
    bossMilestone: "",
    landmarks: [
      { id: "ramparts_gallows", pattern: "Gallows|絞刑架|绞刑架", milestone: "a1_gallows", optional: true },
    ],
    interactables: [
      { id: "ramparts_gallows_obj", pattern: "Gallows|Noose|Body|絞刑架|绞刑架", milestone: "a1_gallows", optional: true },
    ],
    nextTransition: "OghamManor|Oghams Manor|Manor|GrandEntrance|G1_15|奧格姆莊園|奥格姆庄园",
    nextLandmark: "Oghams Manor|Ogham Manor|奧格姆莊園|奥格姆庄园",
    avoidTransition: "OghamVillage|Village|Entrance|G1_13_2|奧格姆村|奥格姆村",
  },
  "G1_15": {
    order: 17,
    name: "Ogham Manor|奧格姆宅第|奥格姆庄园",
    isTown: false,
    optional: false,
    bossPattern: "Geonor|IronCount|PutridWolf|Candlemass|傑諾爾|杰诺尔|燭光|烛火雕像|燭祭魔|烛祭魔|鐵伯爵|铁伯爵",
    bossMilestone: "a1_geonor_killed",
    landmarks: [
      { id: "manor_candlemass", pattern: "Candlemass|Chapel|Max Life|存活儀式|燭光|烛火雕像|燭祭魔|烛祭魔|最大生命", milestone: "a1_candlemass_killed", optional: true },
      { id: "manor_stairs_down", pattern: "Stairs Down|向下樓梯|向下楼梯" },
      { id: "manor_throne", pattern: "Throne of the Wolf|ArenaTop|狼王寶座|狼王宝座", milestone: "a1_geonor_killed" },
    ],
    interactables: [
      { id: "manor_candlemass_altar", pattern: "Candlemass|Altar|Shrine|燭光|燭祭魔|烛祭魔|祭壇|祭坛", milestone: "a1_candlemass_killed", optional: true },
      { id: "manor_hooded", pattern: PATTERNS.townNpcs.hooded, milestone: "a1_geonor_turnin" },
    ],
    nextTransition: "StairsDown|Stairs Down|Throne|Lift|Elevator|Geonor|Act2|向下樓梯|向下楼梯|狼王寶座|狼王宝座|電梯|电梯",
    nextLandmark: "Throne of the Wolf|Stairs Down|狼王寶座|狼王宝座|向下樓梯|向下楼梯",
    avoidTransition: "ManorRamparts|StairsUp|Stairs Up|Entrance|G1_14|莊園城牆|庄园城墙|向上樓梯|向上楼梯",
    isFinalActZone: true,
  },
};

// 区域别名映射（例如 G1_13 -> G1_13_1）
const AREA_ALIASES = {
  "G1_13": "G1_13_1",
};

// ── Jint 4 CLR 数组安全辅助函数 ──
function isList(v) {
  return v != null && typeof v.length === "number";
}

function listLen(v) {
  return isList(v) ? v.length : 0;
}

function normalizeArea(rawCode) {
  const raw = rawCode || "";
  const isCruel = raw.length > 2 && (raw.slice(0, 2) === "C_" || raw.slice(0, 2) === "c_");
  const stripped = isCruel ? raw.slice(2) : raw;
  const base = AREA_ALIASES[stripped] || stripped;
  return {
    raw: raw,
    base: base,
    isCruel: isCruel,
    ns: isCruel ? "act1:cruel" : "act1:normal",
  };
}

function matchesPattern(text, pattern) {
  if (!pattern) return true;
  if (!text) return false;
  const hay = String(text).toLowerCase();
  const parts = String(pattern).split("|");
  for (let i = 0; i < parts.length; i++) {
    const seg = parts[i].trim().toLowerCase();
    if (seg.length > 0 && hay.indexOf(seg) >= 0) return true;
  }
  return false;
}

function stateKey(ns, key) {
  return ns + ":" + key;
}

function isDone(ns, key) {
  return script.get(stateKey(ns, key), false) === true;
}

function markDone(ns, key) {
  script.set(stateKey(ns, key), true);
}

function hashDone(areaHash, tag) {
  return script.get("a1:h:" + areaHash + ":" + tag, false) === true;
}

function markHashDone(areaHash, tag) {
  script.set("a1:h:" + areaHash + ":" + tag, true);
}

function findZoneSpec(baseCode) {
  if (ACT1_ZONES[baseCode]) return ACT1_ZONES[baseCode];
  return null;
}

function isAct1Area(baseCode) {
  return baseCode.indexOf("G1_") === 0 || baseCode.indexOf("g1_") === 0;
}

function isPastAct1Area(baseCode) {
  return baseCode.indexOf("G2_") === 0
    || baseCode.indexOf("G3_") === 0
    || baseCode.indexOf("G4_") === 0
    || baseCode.indexOf("G5_") === 0
    || baseCode.indexOf("G6_") === 0
    || baseCode.indexOf("P1_") === 0
    || baseCode.indexOf("P2_") === 0
    || baseCode.indexOf("P3_") === 0
    || baseCode.indexOf("G_Endgame") === 0
    || baseCode.indexOf("Endgame_Town") === 0;
}

function combatOpts(radiusOverride) {
  return {
    radius: radiusOverride || CONFIG.combatRadius,
    combatRadius: radiusOverride || CONFIG.combatRadius,
    skills: CONFIG.skills,
    kiteHpPct: CONFIG.kiteHpPct,
    timeoutMs: CONFIG.bossCombatTimeoutMs,
  };
}

function navOpts(label, arriveDist) {
  return {
    arriveDist: arriveDist || 16,
    moveKey: CONFIG.moveKey,
    combatRadius: CONFIG.combatRadius,
    skills: CONFIG.skills,
    kiteHpPct: CONFIG.kiteHpPct,
    timeoutMs: CONFIG.navTimeoutMs,
    label: label || "Act1 Nav",
  };
}

// ── 对话框处理（支持三语选项匹配） ──
function handleOpenDialog(preferredOptionPattern) {
  if (!ui.isDialogOpen()) return false;
  const title = ui.dialogTitle();
  const opts = ui.dialogOptions();
  const optCount = listLen(opts);
  log("[A1-UI] 检测到 NPC 对话框 [" + title + "] 选项数=" + optCount);

  if (preferredOptionPattern) {
    const selPref = ui.selectDialog(preferredOptionPattern, 260);
    if (selPref && selPref.ok) {
      log("[A1-UI] 选择指定剧情选项: " + (selPref.option ? selPref.option.text : preferredOptionPattern));
      if (!script.isDryRun() && ui.isDialogOpen()) ui.closeDialog(false, 180);
      return true;
    }
  }

  const selQuest = ui.selectDialog(PATTERNS.questAdvance, 260);
  if (selQuest && selQuest.ok) {
    log("[A1-UI] 选择主线任务选项: " + (selQuest.option ? selQuest.option.text : "quest"));
    if (!script.isDryRun() && ui.isDialogOpen()) ui.closeDialog(false, 180);
    return true;
  }

  const selCont = ui.selectDialog(PATTERNS.continueDialog, 260);
  if (selCont && selCont.ok) {
    log("[A1-UI] 选择对话继续/奖励选项: " + (selCont.option ? selCont.option.text : "continue"));
    if (!script.isDryRun() && ui.isDialogOpen()) ui.closeDialog(false, 180);
    return true;
  }

  const selBye = ui.selectDialog(PATTERNS.goodbye, 200);
  if (selBye && selBye.ok) {
    log("[A1-UI] 点击告别关闭对话");
    return true;
  }

  ui.closeDialog(false, 200);
  return true;
}

// ── 清理周围怪物 ──
function clearNearbyIfNeeded(areaLabel) {
  const monsters = world.findMonsters(CONFIG.combatRadius);
  if (listLen(monsters) > 0) {
    script.setStep("[" + areaLabel + "] 清理怪物 (" + monsters.length + ")");
    combat.clearNearby(combatOpts(CONFIG.combatRadius));
    return true;
  }
  return false;
}

// ── Boss 唤醒与击杀（支持 dormant targetable=false 首领） ──
function engageMatchingBoss(areaInfo, spec, areaHash) {
  const bosses = world.findBosses(CONFIG.bossSearchRadius);
  const count = listLen(bosses);
  if (count === 0) return false;

  let chosen = null;
  for (let i = 0; i < count; i++) {
    const b = bosses[i];
    if (!spec.bossPattern || matchesPattern(b.metadata, spec.bossPattern) || matchesPattern(b.shortName, spec.bossPattern)) {
      chosen = b;
      break;
    }
  }
  if (!chosen) chosen = bosses[0];

  script.setStep("[" + areaInfo.base + "] 交战首领: " + chosen.shortName);
  log("[A1-BOSS] 发现首领 " + chosen.shortName + " dist=" + chosen.dist + " targetable=" + chosen.targetable + " hp=" + chosen.hpPct + "%");

  if (!chosen.targetable || chosen.dist > 28) {
    nav.moveTo(chosen.x, chosen.y, navOpts("Boss: " + chosen.shortName, 18));
    if (!isRunning() || game.areaHash() !== areaHash) return true;

    if (!script.isDryRun()) {
      const targetId = chosen.id;
      waitUntil(function () {
        if (game.areaHash() !== areaHash) return true;
        const cur = world.findBosses(CONFIG.bossSearchRadius);
        for (let j = 0; j < listLen(cur); j++) {
          if (cur[j].id === targetId) return cur[j].targetable === true;
        }
        return true;
      }, 3000, 120);
    }
  }

  combat.clearNearby(combatOpts(Math.max(CONFIG.combatRadius, 60)));

  if (!script.isDryRun() && spec.bossMilestone) {
    const remaining = world.findBosses(CONFIG.bossSearchRadius);
    let stillAlive = false;
    for (let k = 0; k < listLen(remaining); k++) {
      if (remaining[k].id === chosen.id) {
        stillAlive = true;
        break;
      }
    }
    if (!stillAlive) {
      markDone(areaInfo.ns, spec.bossMilestone);
      log("[A1-CHECKPOINT] 首领击杀已记录: " + spec.bossMilestone);
      if (spec.isFinalActZone && matchesPattern(chosen.metadata + " " + chosen.shortName, "Geonor|IronCount|PutridWolf|傑諾爾|杰诺尔")) {
        markDone(areaInfo.ns, "a1_act1_boss_defeated");
      }
    }
  }
  return true;
}

// ── 城镇流程：回血井 + 任务 NPC 交接 + 激活传送点 + 出城 ──
function runTownStep(areaInfo, spec, areaHash) {
  if (handleOpenDialog(null)) return true;

  // 1) 治疗之井补满血蓝
  if (!hashDone(areaHash, "healing_well") && (player.hpPct() < CONFIG.healTownHpPct || player.manaPct() < CONFIG.healTownManaPct)) {
    const well = world.findNearest(PATTERNS.healingWell);
    if (well) {
      script.setStep("[" + areaInfo.base + "] 使用治疗之井");
      const wr = nav.interact(PATTERNS.healingWell, { arriveDist: 16, expectZoneChange: false, moveKey: CONFIG.moveKey, timeoutMs: CONFIG.interactTimeoutMs });
      if (wr && wr.ok) markHashDone(areaHash, "healing_well");
      return true;
    }
  }

  // 2) 优先与带任务标记的可交互 NPC 对话
  const questNpcs = world.findQuestNpcs();
  for (let i = 0; i < listLen(questNpcs); i++) {
    const npc = questNpcs[i];
    const npcTag = "npc:" + npc.id;
    if (hashDone(areaHash, npcTag)) continue;

    script.setStep("[" + areaInfo.base + "] 交接任务 NPC: " + npc.shortName);
    log("[A1-TOWN] 前往任务 NPC: " + npc.shortName + " (marker=" + npc.hasQuestMarker + ", dist=" + npc.dist + ")");
    const ir = nav.interact({ category: "Npc", pattern: npc.shortName, targetable: true }, {
      arriveDist: 18,
      expectZoneChange: false,
      moveKey: CONFIG.moveKey,
      timeoutMs: CONFIG.interactTimeoutMs,
    });
    if (ir && ir.ok) {
      markHashDone(areaHash, npcTag);
      if (!script.isDryRun()) {
        waitUntil(function () { return ui.isDialogOpen(); }, 1200, 100);
      }
      handleOpenDialog(null);
      return true;
    }
  }

  // 3) 激活城镇传送点（若未记录）
  if (!hashDone(areaHash, "waypoint")) {
    const wp = world.findNearest(PATTERNS.waypoint);
    if (wp) {
      script.setStep("[" + areaInfo.base + "] 激活传送点");
      const wpr = nav.interact(PATTERNS.waypoint, { arriveDist: 18, expectZoneChange: false, moveKey: CONFIG.moveKey, timeoutMs: CONFIG.interactTimeoutMs });
      if (wpr && wpr.ok) markHashDone(areaHash, "waypoint");
      return true;
    }
  }

  // 4) 寻找出城出口
  return tryTransitionToNext(areaInfo, spec, areaHash);
}

// ── 选择当前区域目标出口（按支线/主线里程碑动态切换） ──
function resolveTargetTransition(areaInfo, spec) {
  if (spec && isList(spec.nextTransitionWhen)) {
    for (let i = 0; i < spec.nextTransitionWhen.length; i++) {
      const rule = spec.nextTransitionWhen[i];
      if (rule.optional && !CONFIG.includeOptionalSideRewards) continue;
      if (!rule.requireNotDone || !isDone(areaInfo.ns, rule.requireNotDone)) {
        return { transition: rule.pattern, landmark: rule.landmark || rule.pattern };
      }
    }
  }
  return {
    transition: (spec && spec.nextTransition) ? spec.nextTransition : PATTERNS.areaTransition,
    landmark: (spec && spec.nextLandmark) ? spec.nextLandmark : "",
  };
}

function tryTransitionToNext(areaInfo, spec, areaHash) {
  const target = resolveTargetTransition(areaInfo, spec);
  const allTrans = world.findTransitions();
  const transCount = listLen(allTrans);

  let chosen = null;
  // 优先匹配目标区域出口
  if (target.transition) {
    for (let i = 0; i < transCount; i++) {
      const t = allTrans[i];
      if (matchesPattern(t.metadata, target.transition) || matchesPattern(t.shortName, target.transition)) {
        chosen = t;
        break;
      }
    }
  }
  // 次选：避开回退出口的任意 AreaTransition
  if (!chosen && transCount > 0) {
    for (let i = 0; i < transCount; i++) {
      const t = allTrans[i];
      if (spec && spec.avoidTransition && (matchesPattern(t.metadata, spec.avoidTransition) || matchesPattern(t.shortName, spec.avoidTransition))) {
        continue;
      }
      chosen = t;
      break;
    }
  }

  if (chosen) {
    script.setStep("[" + areaInfo.base + "] 切换区域 -> " + chosen.shortName);
    log("[A1-NAV] 交互出口: " + chosen.shortName + " dist=" + chosen.dist);
    const res = nav.interact({ category: "Transition", pattern: chosen.shortName }, {
      arriveDist: 18,
      expectZoneChange: true,
      moveKey: CONFIG.moveKey,
      combatRadius: spec && spec.isTown ? 0 : CONFIG.combatRadius,
      timeoutMs: CONFIG.navTimeoutMs,
    });
    if (res && res.zoneChanged) {
      log("[A1-ZONE] 过图成功 -> " + game.areaCode());
    }
    return true;
  }

  // 若出口尚未进入视野，尝试前往对应地标方向
  if (target.landmark) {
    const lm = world.nearestLandmark(target.landmark);
    if (lm && lm.dist > 16) {
      script.setStep("[" + areaInfo.base + "] 前往出口地标: " + lm.name);
      log("[A1-LM] 导航至出口地标 " + lm.name + " (" + lm.x + "," + lm.y + ") d=" + lm.dist);
      nav.moveTo(lm.x, lm.y, navOpts("Exit: " + lm.name, 14));
      return true;
    }
  }

  return false;
}

// ── 野外区域执行一步 ──
function runCombatZoneStep(areaInfo, spec, areaHash) {
  if (handleOpenDialog(null)) return true;

  // 1) 清理近身敌怪
  if (clearNearbyIfNeeded(areaInfo.base)) return true;

  // 2) 优先击杀可见/休眠首领
  if (engageMatchingBoss(areaInfo, spec, areaHash)) return true;

  // 3) 激活本图传送点
  if (!hashDone(areaHash, "waypoint")) {
    const wp = world.findNearest(PATTERNS.waypoint);
    if (wp && wp.dist <= 95) {
      script.setStep("[" + areaInfo.base + "] 激活区域传送点");
      const wpr = nav.interact(PATTERNS.waypoint, {
        arriveDist: 18,
        expectZoneChange: false,
        moveKey: CONFIG.moveKey,
        combatRadius: CONFIG.combatRadius,
        timeoutMs: CONFIG.interactTimeoutMs,
      });
      if (wpr && wpr.ok) markHashDone(areaHash, "waypoint");
      return true;
    }
  }

  // 4) 交互任务物件 / NPC（如尸树、方尖碑、鲁特琴、伦利工具、蕾提丝等）
  if (spec && isList(spec.interactables)) {
    for (let i = 0; i < spec.interactables.length; i++) {
      const obj = spec.interactables[i];
      if (obj.optional && !CONFIG.includeOptionalSideRewards) continue;
      if (obj.milestone && isDone(areaInfo.ns, obj.milestone)) continue;
      if (obj.repeatUntilMilestone && isDone(areaInfo.ns, obj.repeatUntilMilestone)) continue;
      if (hashDone(areaHash, "obj:" + obj.id)) continue;

      const ent = world.findNearest(obj.pattern);
      if (ent && ent.category !== "Monster") {
        script.setStep("[" + areaInfo.base + "] 交互任务目标: " + ent.shortName);
        log("[A1-OBJ] 交互 " + ent.shortName + " (" + obj.id + ") d=" + ent.dist);
        const ir = nav.interact({ category: ent.category, pattern: ent.shortName }, {
          arriveDist: 18,
          expectZoneChange: false,
          moveKey: CONFIG.moveKey,
          combatRadius: CONFIG.combatRadius,
          timeoutMs: CONFIG.interactTimeoutMs,
        });
        if (ir && ir.ok) {
          markHashDone(areaHash, "obj:" + obj.id);
          if (obj.milestone && !script.isDryRun()) markDone(areaInfo.ns, obj.milestone);
          handleOpenDialog(null);
        }
        return true;
      }
    }
  }

  // 5) 区域任务 NPC（如墓园拉克兰 / 庄园战后兜帽人）
  const qNpcs = world.findQuestNpcs();
  for (let i = 0; i < listLen(qNpcs); i++) {
    const qn = qNpcs[i];
    const tag = "qnpc:" + qn.id;
    if (hashDone(areaHash, tag)) continue;
    script.setStep("[" + areaInfo.base + "] 对话区域任务 NPC: " + qn.shortName);
    const ir = nav.interact({ category: "Npc", pattern: qn.shortName, targetable: true }, {
      arriveDist: 18,
      expectZoneChange: false,
      moveKey: CONFIG.moveKey,
      combatRadius: CONFIG.combatRadius,
      timeoutMs: CONFIG.interactTimeoutMs,
    });
    if (ir && ir.ok) {
      markHashDone(areaHash, tag);
      if (!script.isDryRun()) waitUntil(function () { return ui.isDialogOpen(); }, 1000, 100);
      handleOpenDialog(null);
      return true;
    }
  }

  // 6) 前往尚未完成的区域地标（Boss 房 / 永久奖励点）
  if (spec && isList(spec.landmarks)) {
    for (let i = 0; i < spec.landmarks.length; i++) {
      const lmSpec = spec.landmarks[i];
      if (lmSpec.optional && !CONFIG.includeOptionalSideRewards) continue;
      if (lmSpec.milestone && isDone(areaInfo.ns, lmSpec.milestone)) continue;
      if (hashDone(areaHash, "lm:" + lmSpec.id)) continue;

      const lm = world.nearestLandmark(lmSpec.pattern);
      if (lm) {
        if (lm.dist <= 20) {
          markHashDone(areaHash, "lm:" + lmSpec.id);
          continue;
        }
        script.setStep("[" + areaInfo.base + "] 前往地标: " + lm.name);
        log("[A1-LM] 前往地标 " + lm.name + " (" + lm.x + "," + lm.y + ") d=" + lm.dist);
        const mr = nav.moveTo(lm.x, lm.y, navOpts("LM: " + lm.name, 16));
        if (mr && mr.arrived) markHashDone(areaHash, "lm:" + lmSpec.id);
        return true;
      }
    }
  }

  // 7) 检查是否已达成主线目标或可直接切换至下一区域
  if (tryTransitionToNext(areaInfo, spec, areaHash)) return true;

  // 8) 探索未知前沿区域
  script.setStep("[" + areaInfo.base + "] 探索未探明区域...");
  const exp = nav.exploreNext({ moveKey: CONFIG.moveKey, label: "Act1 Explore " + areaInfo.base });
  return !!(exp && exp.moved);
}

// ── 未知 Act 1 区域通用兜底（支持模拟场景如 G1_boss_arena / G1_maze） ──
function runGenericAct1Step(areaInfo, areaHash) {
  const genericSpec = {
    name: areaInfo.base,
    isTown: false,
    bossPattern: "",
    bossMilestone: "generic_" + areaInfo.base + "_boss",
    landmarks: [{ id: "generic_boss", pattern: "Boss|Arena|Vault|Goal|首領|首领|競技場|竞技场" }],
    interactables: [{ id: "generic_quest", pattern: "Quest|Chest|Altar|任務|任务|寶箱|宝箱|祭壇|祭坛" }],
    nextTransition: PATTERNS.areaTransition,
    nextLandmark: "Exit|Transition|出口",
    avoidTransition: "",
  };
  return runCombatZoneStep(areaInfo, genericSpec, areaHash);
}

// ── 主状态机循环 ──
function runAct1Campaign() {
  combat.setAutoRules(true);
  const dryRun = script.isDryRun();
  const configuredMax = Number(script.get("max_ticks", 0) || 0);
  const maxTicks = configuredMax > 0
    ? configuredMax
    : (dryRun ? CONFIG.dryRunMaxTicks : CONFIG.defaultMaxTicks);

  log("[A1] 第一章全自动剧情脚本启动 (dryRun=" + dryRun + ", maxTicks=" + maxTicks + ")");

  const zoneVisits = {};
  let stagnantTicks = 0;
  let lastAreaHash = 0;
  let ticks = 0;

  while (isRunning() && ticks < maxTicks) {
    ticks++;

    if (!game.inGame()) {
      script.setStep("[Act 1] 等待进入游戏世界...");
      if (dryRun || !game.waitInGame(8000)) {
        log("[A1] 当前未进入游戏，安全退出。");
        break;
      }
    }

    const areaInfo = normalizeArea(game.areaCode());
    const areaHash = game.areaHash();
    const pos = player.grid();
    const posKey = areaHash + ":" + Math.round(pos.x) + "," + Math.round(pos.y);

    // 检测是否已进入第二章或更后章节
    if (isPastAct1Area(areaInfo.base)) {
      markDone(areaInfo.ns, "act1_completed");
      script.setStep("第一章已完成，已进入 " + areaInfo.raw);
      log("[A1] 检测到已进入后续章节区域 " + areaInfo.raw + "，第一章剧情流程完成！");
      break;
    }

    if (!isAct1Area(areaInfo.base)) {
      log("[A1] 当前区域 " + areaInfo.raw + " 不属于第一章 (G1_*)，已安全暂停。");
      script.setStep("非第一章区域: " + areaInfo.raw);
      break;
    }

    // 记录跨区与断点续跑信息
    if (areaHash !== lastAreaHash) {
      lastAreaHash = areaHash;
      zoneVisits[areaInfo.base] = (zoneVisits[areaInfo.base] || 0) + 1;
      script.set(stateKey(areaInfo.ns, "last_zone"), areaInfo.base);
      stagnantTicks = 0;

      const activeQuests = quest.active();
      log("[A1-ZONE] 进入区域 " + areaInfo.raw + " (base=" + areaInfo.base + ", Lv" + game.areaLevel() + ", cruel=" + areaInfo.isCruel + ", visits=" + zoneVisits[areaInfo.base] + ", activeQuests=" + listLen(activeQuests) + ")");

      // 防小地图离线模拟双区来回死循环：若同一区域重复往返且已无活跃任务与 Boss
      if (!dryRun && zoneVisits[areaInfo.base] > CONFIG.maxZoneRevisitsWithoutProgress) {
        const noActiveQuests = quest.isAvailable() && listLen(activeQuests) === 0;
        const noBosses = listLen(world.findBosses(CONFIG.bossSearchRadius)) === 0;
        if (noActiveQuests && noBosses) {
          log("[A1] 检测到区域 " + areaInfo.base + " 已完成全部目标且无剩余活跃任务，提前收敛结束。");
          break;
        }
      }
    }

    const spec = findZoneSpec(areaInfo.base);
    let progressed = false;

    if (spec && spec.isTown) {
      progressed = runTownStep(areaInfo, spec, areaHash);
    } else if (spec) {
      progressed = runCombatZoneStep(areaInfo, spec, areaHash);
    } else {
      progressed = runGenericAct1Step(areaInfo, areaHash);
    }

    // 终战完成后检测结束条件
    if (isDone(areaInfo.ns, "a1_geonor_killed") && isDone(areaInfo.ns, "a1_geonor_turnin")) {
      markDone(areaInfo.ns, "act1_completed");
      script.setStep("第一章通关完成 (Count Geonor 已击败)");
      log("[A1] Count Geonor 已击败并完成交接，第一章主线流程结束！");
      break;
    }

    const afterPos = player.grid();
    const afterPosKey = game.areaHash() + ":" + Math.round(afterPos.x) + "," + Math.round(afterPos.y);
    if (!progressed && afterPosKey === posKey) {
      stagnantTicks++;
      if (stagnantTicks >= CONFIG.maxStagnantTicks) {
        log("[A1] 区域 " + areaInfo.base + " 连续 " + stagnantTicks + " 轮无新增可执行目标，安全结束本次运行。");
        break;
      }
    } else {
      stagnantTicks = 0;
    }

    if (dryRun) {
      log("[A1-DRYRUN] 已完成模拟决策轮次 " + ticks + "/" + maxTicks + " @ " + areaInfo.base);
      if (ticks >= maxTicks) break;
    }

    sleep(CONFIG.tickSleepMs);
  }

  nav.clearHighlight();
  log("[A1] 第一章脚本运行结束 (ticks=" + ticks + ", lastArea=" + game.areaCode() + ")");
}

runAct1Campaign();
