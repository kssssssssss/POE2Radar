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
      // 引导人物只由 handleRiverbankTutorial 处理，避免已装备后折返。
      { id: "riverbank_chest", pattern: "Chest|Cache|寶箱|宝箱", optional: true },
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
    bossPattern: "UrchinHagBoss|UrchinHag|Beira|HagWitch|Rotten|貝伊拉|贝伊拉|貝拉|贝拉|腐敗獸群|腐烂贝拉",
    bossMilestone: "a1_beira_killed",
    landmarks: [
      { id: "clearfell_beira", pattern: "Beira|HagWitch|Cold Res|貝伊拉|贝伊拉|腐爛貝拉|腐烂贝拉|冰抗", milestone: "a1_beira_killed" },
      { id: "clearfell_mud_burrow", pattern: "Mud Burrow|MudBurrow|泥沼陋居", milestone: "a1_devourer_killed", skipMilestone: "a1_mud_burrow_skipped", optional: true },
    ],
    interactables: [],
    nextTransitionWhen: [
      { requireNotDone: "a1_devourer_killed", requireNotSkipped: "a1_mud_burrow_skipped", optional: true, pattern: "MudBurrow|Mud Burrow|G1_3|泥沼陋居", landmark: "Mud Burrow|泥沼陋居" },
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
    bossPattern: "Geonor|IronCount|PutridWolf|傑諾爾|杰诺尔|鐵伯爵|铁伯爵",
    bossMilestone: "a1_geonor_killed",
    sideBossPattern: "Candlemass|燭光|烛火雕像|燭祭魔|烛祭魔",
    sideBossMilestone: "a1_candlemass_killed",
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
    if (!script.isDryRun() && ui.isDialogOpen()) ui.closeDialog(true, 200);
    return true;
  }

  const selCont = ui.selectDialog(PATTERNS.continueDialog, 260);
  if (selCont && selCont.ok) {
    log("[A1-UI] 选择对话继续/奖励选项: " + (selCont.option ? selCont.option.text : "continue"));
    if (!script.isDryRun() && ui.isDialogOpen()) ui.closeDialog(true, 200);
    return true;
  }

  const selBye = ui.selectDialog(PATTERNS.goodbye, 200);
  if (selBye && selBye.ok) {
    log("[A1-UI] 点击告别关闭对话");
    if (!script.isDryRun() && ui.isDialogOpen()) ui.closeDialog(true, 180);
    return true;
  }

  ui.closeDialog(true, 200);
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

  if (!chosen.targetable || chosen.dist > 54) {
    const approachOpts = navOpts("Boss: " + chosen.shortName, chosen.targetable ? 50 : 32);
    // Keep approach distance at max ranged edge so Witch/Ranger never walks into Boss melee slam range
    approachOpts.combatRadius = 42;
    nav.moveTo(chosen.x, chosen.y, approachOpts);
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

  let bossResult = null;
  if (typeof combat.fightBoss === "function") {
    if (typeof build !== "undefined" && typeof build.evaluateBossReadiness === "function") {
      const ready = build.evaluateBossReadiness(chosen.metadata || chosen.shortName);
      if (ready && ready.verdict) {
        log("[BOSS-PREP] 战前评估 [" + (ready.bossNameZh || chosen.shortName) + "] 结论=" + ready.verdict + " (v" + (ready.stateVersion || 1) + ")");
      }
    }
    bossResult = combat.fightBoss(chosen, { timeoutMs: CONFIG.bossCombatTimeoutMs || 30000 });
    if (bossResult && (bossResult.defeated || bossResult.reason === "player_died") && typeof build !== "undefined" && typeof build.analyzeCombatAndGear === "function") {
      const gearDiag = build.analyzeCombatAndGear(chosen.metadata);
      if (gearDiag && gearDiag.recommendationsZh && gearDiag.recommendationsZh.length > 0) {
        log("[GEAR-DIAG] " + gearDiag.recommendationsZh.join(" | "));
      }
    }
  } else {
    combat.clearNearby(combatOpts(Math.max(CONFIG.combatRadius, 60)));
  }
  if (typeof loot !== "undefined" && typeof loot.pickupNearby === "function") {
    loot.pickupNearby({ maxDist: 55, maxItems: 8, dangerRadius: 24 });
  }

  if (!script.isDryRun() && bossResult && (bossResult.confirmedKilled === true || (bossResult.defeated === true && bossResult.reason === "boss_defeated")) && !player.isDead() && game.areaHash() === areaHash) {
    const remaining = world.findBosses(CONFIG.bossSearchRadius);
    let stillAlive = false;
    for (let k = 0; k < listLen(remaining); k++) {
      if (remaining[k].id === chosen.id) {
        stillAlive = true;
        break;
      }
    }
    if (!stillAlive) {
      const chosenIdentity = (chosen.metadata || "") + " " + (chosen.shortName || "");
      const matchesMainBoss = !spec.bossPattern || matchesPattern(chosenIdentity, spec.bossPattern);
      const matchesSideBoss = !!(spec.sideBossPattern && matchesPattern(chosenIdentity, spec.sideBossPattern));
      if (matchesSideBoss && spec.sideBossMilestone) {
        markDone(areaInfo.ns, spec.sideBossMilestone);
        log("[A1-CHECKPOINT] 支线首领击杀已记录: " + spec.sideBossMilestone);
      } else if (matchesMainBoss && spec.bossMilestone) {
        markDone(areaInfo.ns, spec.bossMilestone);
        log("[A1-CHECKPOINT] 首领击杀已记录: " + spec.bossMilestone);
        if (spec.isFinalActZone && matchesPattern(chosenIdentity, "Geonor|IronCount|PutridWolf|傑諾爾|杰诺尔")) {
          markDone(areaInfo.ns, "a1_act1_boss_defeated");
        }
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

  // 1.5) 城内安全自动检查并引导加点（每级检测一次，有未分配天赋点时打开天赋树搜索高亮/应用）
  if (!hashDone(areaHash, "town_passive_assist") && typeof build !== "undefined" && typeof build.assistPassiveAllocation === "function") {
    markHashDone(areaHash, "town_passive_assist");
    const pr = build.assistPassiveAllocation({ checkInTownOncePerLevel: true, openTreeAndSearch: true, clickApplyIfUnconfirmed: true });
    if (pr && pr.reason === "highlighted_in_tree") {
      script.setStep("[" + areaInfo.base + "] 天赋树已高亮推荐节点: " + (pr.searchTerm || ""));
      if (!script.isDryRun()) {
        // 给玩家 4 秒确认或自动关闭继续主线
        sleep(4000);
        if (build.getProgressionUi && build.getProgressionUi().isPassiveTreeOpen) {
          build.assistPassiveAllocation({ openTreeAndSearch: false, clickApplyIfUnconfirmed: true });
          input.tap("Escape", 40);
          sleep(220);
        }
      }
      return true;
    }
  }

  // 2) 若城内存在玩家自己的回城传送门 (MultiplexPortal)，尝试快速通过传送门返回先前 Boss/野外位置；
  // 若另一端已过期/无法进入，按传送门 ID 标记失效并立即继续执行后续城镇出口/NPC流程！
  if (typeof world.findPortals === "function") {
    const portals = world.findPortals();
    let activePortal = null;
    for (let pi = 0; pi < listLen(portals); pi++) {
      const cand = portals[pi];
      if (!hashDone(areaHash, "portal_bad:" + cand.id)) {
        activePortal = cand;
        break;
      }
    }
    if (activePortal) {
      script.setStep("[" + areaInfo.base + "] 尝试通过回城传送门返回野外/首领战");
      log("[A1-TOWN] 检测到玩家回城传送门 " + activePortal.shortName + " #" + activePortal.id + " (" + activePortal.x + "," + activePortal.y + ") d=" + activePortal.dist + "，尝试快速返回");
      const pr = nav.interact({ id: activePortal.id }, {
        arriveDist: 22,
        expectZoneChange: true,
        retries: 2,
        timeoutMs: 7000,
        zoneChangeWaitMs: 2000,
        moveKey: CONFIG.moveKey,
      });
      if (pr && pr.zoneChanged) return true;
      if (!script.isDryRun()) {
        markHashDone(areaHash, "portal_bad:" + activePortal.id);
        log("[A1-TOWN] 传送门 #" + activePortal.id + " 另一端无法使用或已失效 (" + (pr ? pr.reason : "unknown") + ")，已跳过并立即改走正常城镇/出口路线");
      }
    }
  }

  // 3) 仅与去重后的基础任务 NPC 对话（跳过阶段幻影 NPC，每次进城最多尝试 2 个）
  const questNpcs = world.findQuestNpcs();
  let triedNpcs = 0;
  for (let i = 0; i < listLen(questNpcs) && triedNpcs < 2; i++) {
    const npc = questNpcs[i];
    const npcTag = "npc:" + npc.id;
    if (hashDone(areaHash, npcTag)) continue;
    triedNpcs++;
    markHashDone(areaHash, npcTag);

    script.setStep("[" + areaInfo.base + "] 交接任务 NPC: " + npc.shortName);
    log("[A1-TOWN] 前往任务 NPC: " + npc.shortName + " (marker=" + npc.hasQuestMarker + ", dist=" + npc.dist + ")");
    const ir = nav.interact({ category: "Npc", pattern: npc.shortName, targetable: true }, {
      arriveDist: 18,
      expectZoneChange: false,
      moveKey: CONFIG.moveKey,
      timeoutMs: CONFIG.interactTimeoutMs,
    });
    if (ir && ir.ok) {
      if (!script.isDryRun()) {
        waitUntil(function () { return ui.isDialogOpen(); }, 900, 100);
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
      if (rule.requireNotSkipped && isDone(areaInfo.ns, rule.requireNotSkipped)) continue;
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

const ENTRY_GATES_BY_HASH = {};
const SPAWN_POS_BY_HASH = {};

function recordEntryGatesForHash(areaHash, isTown) {
  if (ENTRY_GATES_BY_HASH[areaHash]) return;
  const p0 = player.grid();
  SPAWN_POS_BY_HASH[areaHash] = { x: p0.x, y: p0.y };
  const gates = {};
  if (!isTown && typeof world.findTransitions === "function") {
    const trans = world.findTransitions();
    for (let i = 0; i < listLen(trans); i++) {
      if (trans[i].dist <= 75) gates[trans[i].id] = true;
    }
  }
  ENTRY_GATES_BY_HASH[areaHash] = gates;
}

function isEntryBacktrackGate(areaHash, spec, t) {
  if (spec === ACT1_ZONES.G1_1) return false; // 河岸没有上一张图，断点可能就在出口旁。
  if (spec && spec.isTown) return false;
  const gates = ENTRY_GATES_BY_HASH[areaHash];
  if (gates && gates[t.id]) return true;
  const sp0 = SPAWN_POS_BY_HASH[areaHash];
  if (sp0 && Math.hypot(t.x - sp0.x, t.y - sp0.y) <= 60) return true;
  return false;
}

function tryTransitionToNext(areaInfo, spec, areaHash) {
  const target = resolveTargetTransition(areaInfo, spec);
  const allTrans = world.findTransitions();
  const transCount = listLen(allTrans);
  const exitLm = target.landmark ? world.nearestLandmark(target.landmark) : null;

  let chosen = null;
  // 1) 优先匹配按名称明确命中的目标区域出口（排除出生点回退门）
  if (target.transition) {
    for (let i = 0; i < transCount; i++) {
      const t = allTrans[i];
      if (isEntryBacktrackGate(areaHash, spec, t)) continue;
      if (matchesPattern(t.metadata, target.transition) || matchesPattern(t.shortName, target.transition)) {
        chosen = t;
        break;
      }
    }
  }
  // 2) 若已知目标出口地标（如 Grelwood / Mud Burrow），优先选择距该地标最近的非回退出口；
  //    若目标出口地标仍在远方（> 95 格）且附近无对应门，则先走向该地标，防止误点通用 AreaTransition_Animate 回城！
  if (!chosen && exitLm && transCount > 0) {
    let bestD = 95;
    for (let i = 0; i < transCount; i++) {
      const t = allTrans[i];
      if (isEntryBacktrackGate(areaHash, spec, t)) continue;
      if (spec && spec.avoidTransition && (matchesPattern(t.metadata, spec.avoidTransition) || matchesPattern(t.shortName, spec.avoidTransition))) continue;
      const dLm = Math.hypot(t.x - exitLm.x, t.y - exitLm.y);
      if (dLm < bestD) {
        bestD = dLm;
        chosen = t;
      }
    }
  }
  // 3) 若未匹配到明确地标（或地标已在眼前），兜底选取非回退门且未命中 avoidTransition 的出口
  if (!chosen && (!exitLm || exitLm.dist <= 95) && transCount > 0) {
    for (let i = 0; i < transCount; i++) {
      const t = allTrans[i];
      if (isEntryBacktrackGate(areaHash, spec, t)) continue;
      if (spec && spec.avoidTransition && (matchesPattern(t.metadata, spec.avoidTransition) || matchesPattern(t.shortName, spec.avoidTransition))) {
        continue;
      }
      chosen = t;
      break;
    }
  }

  if (chosen) {
    script.setStep("[" + areaInfo.base + "] 切换区域 -> " + chosen.shortName);
    log("[A1-NAV] 交互出口: " + chosen.shortName + " #" + chosen.id + " dist=" + chosen.dist);
    const res = nav.interact({ id: chosen.id }, {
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
  if (exitLm && exitLm.dist > 16) {
    script.setStep("[" + areaInfo.base + "] 前往出口地标: " + exitLm.name);
    log("[A1-LM] 导航至出口地标 " + exitLm.name + " (" + exitLm.x + "," + exitLm.y + ") d=" + exitLm.dist);
    nav.moveTo(exitLm.x, exitLm.y, navOpts("Exit: " + exitLm.name, 14));
    return true;
  }

  return false;
}

const RIVERBANK_STARTER_LOOT_PATTERN = "Wand|Staff|Sceptre|Bow|Crossbow|Mace|Club|Quarterstaff|Spear|Sword|Axe|Weapon|Shield|WorldItem|/Items/|法杖|長杖|长杖|細杖|细杖|權杖|权杖|弓|弩|錘|锤|木棒|矛|武器|盾";
const RIVERBANK_TUTORIAL_EXCLUDE_PATTERN = "TutorialBlocker|TutorialNPC|Dying|Exile|Waypoint|Checkpoint|AreaTransition|Portal|Chest|Barrel|Urn|Crate|教學NPC|教学NPC|傳送點|传送点|檢查點|检查点|寶箱|宝箱";
const PRIORITY_CAMPAIGN_CHEST_PATTERN = "GallowsTutorialChest|TutorialChest|SkillGem|QuestChest|LargeChest|教學寶箱|教学宝箱|技能寶石|技能宝石";
const SKILL_GEM_LOOT_PATTERN = "Uncut|Skill Gem|Support Gem|Spirit Gem|/Gems/|未切割|技能寶石|技能宝石|輔助寶石|辅助宝石|精魂寶石|精魂宝石";

const RIVERBANK_TUTORIAL_STATE = {};
const CHEST_ATTEMPTS_BY_HASH = {};
// 可选的单次运行参数。不把人工核验过的界面状态写入角色存档。
const riverbankRun = typeof RIVERBANK_RUN === "object" && RIVERBANK_RUN || {};
function starterConfirmed(areaHash) {
  return riverbankRun.areaHash === areaHash && riverbankRun.starterRmb === true;
}

function getRiverbankTutorialState(areaHash) {
  if (!RIVERBANK_TUTORIAL_STATE[areaHash]) {
    RIVERBANK_TUTORIAL_STATE[areaHash] = {
      ready: false,
      npcClicked: false,
      npcAttempts: 0,
      pickupAttempts: 0,
      probeAttempts: 0,
      pickedWeapon: false,
      inventoryOpened: false,
      waitingEquip: false,
      waitStartPos: null,
      blocker1Dir: null,
      lastWaitLogTick: 0,
      waitTicks: 0,
      // Stage 2: GallowsTutorialChest1 + Uncut Skill Gem + TutorialBlocker2
      skillChestHandled: false,
      pickedSkillGem: false,
      blocker2Dir: null,
      blocker2RefPos: null,
      blocker2ProbeAttempts: 0,
      waitingGemSocket: false,
      gemWaitStartPos: null,
      gemWaitTicks: 0,
      lastGemWaitLogTick: 0,
    };
  }
  return RIVERBANK_TUTORIAL_STATE[areaHash];
}

function getRiverbankBlockerDirection(areaHash, blocker, pos, dirField, refPos) {
  const st = getRiverbankTutorialState(areaHash);
  const field = dirField || "blocker1Dir";
  if (st[field]) return st[field];
  const ref = refPos || SPAWN_POS_BY_HASH[areaHash] || pos;
  const dx = blocker.x - ref.x;
  const dy = blocker.y - ref.y;
  const len = Math.hypot(dx, dy);
  if (len >= 5) {
    st[field] = { x: dx / len, y: dy / len };
  } else {
    st[field] = { x: 0, y: -1 };
  }
  return st[field];
}

function hasPassedRiverbankBlocker(areaHash, blocker, pos, margin, dirField, refPos) {
  const dir = getRiverbankBlockerDirection(areaHash, blocker, pos, dirField, refPos);
  const proj = (pos.x - blocker.x) * dir.x + (pos.y - blocker.y) * dir.y;
  return proj > (margin || 12);
}

function closeTutorialInventoryIfOpened(st) {
  if (st && st.inventoryOpened && !script.isDryRun()) {
    input.tap("Escape", 40);
    sleep(180);
    st.inventoryOpened = false;
  }
}

function isTutorialBlocker2Entity(ent) {
  if (!ent) return false;
  const text = (ent.metadata || "") + " " + (ent.shortName || "");
  return /TutorialBlocker2/i.test(text);
}

function isTutorialBlocker1Entity(ent) {
  if (!ent) return false;
  const text = (ent.metadata || "") + " " + (ent.shortName || "");
  if (/TutorialBlocker2/i.test(text)) return false;
  return /TutorialBlocker1|TutorialBlocker/i.test(text);
}

function findActiveRiverbankBlocker1() {
  const blockers = world.entities("TutorialBlocker");
  for (let i = 0; i < listLen(blockers); i++) {
    const b = blockers[i];
    if (b && isTutorialBlocker1Entity(b) && b.dist <= 150 && b.targetable && !b.opened) return b;
  }
  return null;
}

function findActiveRiverbankBlocker2() {
  const blockers = world.entities("TutorialBlocker2");
  for (let i = 0; i < listLen(blockers); i++) {
    const b = blockers[i];
    if (b && isTutorialBlocker2Entity(b) && b.dist <= 150 && b.targetable && !b.opened) return b;
  }
  return null;
}

function clickGroundDropItem(item, label) {
  if (!item) return false;
  if (item.hasScreenRect && item.screenX > 0 && item.screenY > 0) {
    if (!script.isDryRun()) {
      input.moveMouse(item.screenX, item.screenY);
      sleep(55);
    }
    input.click(item.screenX, item.screenY, "LMB", 65);
    if (!script.isDryRun()) sleep(450);
    return true;
  }
  if (item.x && item.y) {
    if (item.dist > 12) {
      nav.stepToward(item.x, item.y, {
        arriveDist: 10,
        moveKey: CONFIG.moveKey,
        label: label || "GroundItem",
      });
      if (!script.isDryRun()) sleep(220);
    }
    const sp = world.gridToScreen(item.x, item.y);
    if (sp && sp.onScreen) {
      if (!script.isDryRun()) {
        input.moveMouse(sp.screenX, sp.screenY);
        sleep(55);
      }
      input.click(sp.screenX, sp.screenY, "LMB", 65);
      if (!script.isDryRun()) sleep(450);
      return true;
    }
  }
  return false;
}

function groundDropKey(it) {
  if (!it) return "";
  if (it.key) return String(it.key);
  return String(it.name || it.metadata || "") + "@" + Math.round(it.x || 0) + "," + Math.round(it.y || 0);
}

function snapshotGroundDropKeys(maxDist) {
  const keys = {};
  if (typeof loot === "undefined" || typeof loot.findGroundItems !== "function") return keys;
  const items = loot.findGroundItems({ maxDist: maxDist || 65, onlyPickupable: false });
  for (let i = 0; i < listLen(items); i++) {
    const k = groundDropKey(items[i]);
    if (k) keys[k] = true;
  }
  return keys;
}

function findSkillGemGroundDrops(maxDist) {
  const out = [];
  if (typeof loot === "undefined" || typeof loot.findGroundItems !== "function") return out;
  const items = loot.findGroundItems({
    maxDist: maxDist || 65,
    gold: false,
    currency: false,
    gems: true,
    equipment: false,
    flasks: false,
    onlyPickupable: false,
  });
  for (let i = 0; i < listLen(items); i++) {
    const it = items[i];
    if (!it) continue;
    const text = (it.metadata || "") + " " + (it.name || "");
    if (matchesPattern(text, RIVERBANK_TUTORIAL_EXCLUDE_PATTERN)) continue;
    if (it.kind === "SkillGem" || matchesPattern(text, SKILL_GEM_LOOT_PATTERN)) {
      out.push(it);
    }
  }
  return out;
}

function hasNewOrGemGroundDrop(beforeKeys, maxDist) {
  if (typeof loot === "undefined" || typeof loot.findGroundItems !== "function") return false;
  const items = loot.findGroundItems({ maxDist: maxDist || 65, onlyPickupable: false });
  for (let i = 0; i < listLen(items); i++) {
    const it = items[i];
    if (!it) continue;
    const text = (it.metadata || "") + " " + (it.name || "");
    if (matchesPattern(text, RIVERBANK_TUTORIAL_EXCLUDE_PATTERN)) continue;
    if (it.kind === "SkillGem" || matchesPattern(text, SKILL_GEM_LOOT_PATTERN)) return true;
    const k = groundDropKey(it);
    if (k && !beforeKeys[k]) return true;
  }
  return false;
}

function pickupSkillGemAndChestLoot(areaHash, maxDist) {
  const distLimit = maxDist || 65;
  let pickedCount = 0;
  let pickedGem = false;
  const hadGemBefore = findSkillGemGroundDrops(distLimit).length > 0;

  if (typeof loot !== "undefined" && typeof loot.pickupNearby === "function") {
    const lr = loot.pickupNearby({
      maxDist: distLimit,
      maxItems: 6,
      dangerRadius: 24,
      gems: true,
      equipment: true,
      currency: true,
      gold: true,
    });
    if (lr && lr.picked > 0) {
      pickedCount += lr.picked;
      if (lr.items && isList(lr.items)) {
        for (let i = 0; i < lr.items.length; i++) {
          if (matchesPattern(lr.items[i], SKILL_GEM_LOOT_PATTERN)) {
            pickedGem = true;
            break;
          }
        }
      }
      log("[A1-CHEST] 已拾取宝箱掉落物 / Picked chest drops: " + (lr.items ? lr.items.join(", ") : lr.picked));
      if (!script.isDryRun()) sleep(350);
    }
  }

  // 直接地面标签/实体兜底：确保未切割技能宝石/辅助宝石在任意语言下都能被立即拾取
  const remainingGems = findSkillGemGroundDrops(distLimit);
  if (hadGemBefore && remainingGems.length === 0) pickedGem = true;
  for (let i = 0; i < remainingGems.length && i < 3; i++) {
    const gem = remainingGems[i];
    script.setStep("[A1-CHEST] 拾取技能宝石 / Pickup Skill Gem: " + (gem.name || gem.metadata || "Uncut Skill Gem"));
    log("[A1-CHEST] 兜底拾取地面技能宝石: " + (gem.name || gem.metadata) + " source=" + gem.source + " dist=" + gem.dist);
    if (clickGroundDropItem(gem, "SkillGem")) {
      pickedCount++;
      pickedGem = true;
    }
  }

  return { picked: pickedCount, pickedGem: pickedGem };
}

function isPriorityCampaignChest(areaInfo, chest) {
  if (!chest) return false;
  const text = (chest.metadata || "") + " " + (chest.shortName || "");
  if (matchesPattern(text, PRIORITY_CAMPAIGN_CHEST_PATTERN)) return true;
  if (chest.poi === true) return true;
  if (areaInfo && areaInfo.base === "G1_1" && chest.locked === true) return true;
  return false;
}

function findCampaignChestCandidates(areaInfo, areaHash, priorityOnly) {
  const seen = {};
  const out = [];

  function consider(c, allowOpenedIfPriority) {
    if (!c || !c.id || seen[c.id]) return;
    if (hashDone(areaHash, "chest:" + c.id)) return;
    if (c.targetable === false) return;
    const isPriority = isPriorityCampaignChest(areaInfo, c);
    if (priorityOnly && !isPriority) return;

    if (isPriority) {
      if (c.dist > 85) return;
      if (c.opened && !allowOpenedIfPriority) return;
    } else {
      if (c.opened || c.locked || c.dist > 65) return;
    }

    seen[c.id] = true;
    out.push({ entity: c, priority: isPriority });
  }

  if (typeof world.findChests === "function") {
    const closed = world.findChests(true);
    for (let i = 0; i < listLen(closed); i++) {
      consider(closed[i], true);
    }
  }

  // 额外扫描 targetable 宝箱：捕获 GallowsTutorialChest1 等在特殊标记下仍可点击的剧情/教学技能宝石宝箱
  const targetableChests = world.entities({ category: "Chest", targetable: true, maxDist: 85 });
  for (let i = 0; i < listLen(targetableChests); i++) {
    consider(targetableChests[i], true);
  }

  out.sort(function (a, b) {
    if (a.priority !== b.priority) return a.priority ? -1 : 1;
    const aPoi = a.entity.poi ? 1 : 0;
    const bPoi = b.entity.poi ? 1 : 0;
    if (aPoi !== bPoi) return bPoi - aPoi;
    return (a.entity.dist || 0) - (b.entity.dist || 0);
  });

  return out;
}

function interactNearbyCampaignChests(areaInfo, areaHash, priorityOnly) {
  const candidates = findCampaignChestCandidates(areaInfo, areaHash, !!priorityOnly);
  if (candidates.length === 0) return false;

  const pickedCand = candidates[0];
  const chest = pickedCand.entity;
  const isPriority = pickedCand.priority;
  const attemptKey = areaHash + ":" + chest.id;
  const attempts = (CHEST_ATTEMPTS_BY_HASH[attemptKey] || 0) + 1;
  CHEST_ATTEMPTS_BY_HASH[attemptKey] = attempts;

  const wasInitiallyOpened = chest.opened === true;
  const beforeDropKeys = snapshotGroundDropKeys(65);

  script.setStep("[" + areaInfo.base + "] 开启宝箱 / Open Chest: " + chest.shortName + " (" + attempts + "/3)");
  log("[A1-CHEST] 交互" + (isPriority ? "关键/技能宝石" : "剧情") + "宝箱 " + chest.shortName + " #" + chest.id
    + " (attempt=" + attempts + "/3, dist=" + chest.dist + ", opened=" + chest.opened + ", locked=" + chest.locked + ")");

  const ir = nav.interact({ id: chest.id }, {
    arriveDist: 14,
    expectZoneChange: false,
    moveKey: CONFIG.moveKey,
    combatRadius: CONFIG.combatRadius,
    timeoutMs: CONFIG.interactTimeoutMs,
  });

  if (!ir || !ir.ok) {
    log("[A1-CHEST] 宝箱 #" + chest.id + " 本次交互未完成 (" + (ir ? ir.reason : "no_result") + ", attempt=" + attempts + "/3)");
    if (attempts >= 3) {
      markHashDone(areaHash, "chest:" + chest.id);
      log("[A1-CHEST] 宝箱 #" + chest.id + " 已达到最大重试次数 (3/3)，跳过以避免卡死。");
    }
    return true;
  }

  if (script.isDryRun()) {
    markHashDone(areaHash, "chest:" + chest.id);
    return true;
  }

  // 点击后等待最多 1800ms（每 150ms 轮询），确认技能宝石/掉落物出现或宝箱开启状态切换
  let sawDrop = false;
  let sawOpened = false;
  waitUntil(function () {
    if (game.areaHash() !== areaHash) return true;
    if (hasNewOrGemGroundDrop(beforeDropKeys, 65)) {
      sawDrop = true;
      return true;
    }
    const cur = world.findNearest({ id: chest.id });
    if (!cur || !cur.targetable || (!wasInitiallyOpened && cur.opened === true)) {
      sawOpened = true;
      return true;
    }
    return false;
  }, 1800, 150);

  // 立即拾取宝箱掉落的未切割技能宝石与战利品
  const lootRes = pickupSkillGemAndChestLoot(areaHash, 65);
  const verified = sawOpened || sawDrop || lootRes.picked > 0;

  if (verified || attempts >= 3) {
    markHashDone(areaHash, "chest:" + chest.id);
    if (areaInfo.base === "G1_1" && isPriority) {
      const st = getRiverbankTutorialState(areaHash);
      st.skillChestHandled = true;
      if (lootRes.pickedGem || lootRes.picked > 0) st.pickedSkillGem = true;
    }
    log("[A1-CHEST] 宝箱 #" + chest.id + " 处理完成 (verified=" + verified + ", opened=" + sawOpened
      + ", drop=" + sawDrop + ", picked=" + lootRes.picked + ", gem=" + lootRes.pickedGem + ", attempts=" + attempts + "/3)");
  } else {
    log("[A1-CHEST] 宝箱 #" + chest.id + " 点击后暂未检测到开启或掉落，下一拍自动重试 (" + attempts + "/3)。");
  }

  return true;
}

function findRiverbankStarterGroundItem() {
  if (typeof loot === "undefined" || typeof loot.findGroundItems !== "function") return null;
  const items = loot.findGroundItems({
    maxDist: 85,
    gold: false,
    currency: true,
    gems: true,
    equipment: true,
    flasks: false,
    onlyPickupable: false,
  });
  for (let i = 0; i < listLen(items); i++) {
    const it = items[i];
    if (!it) continue;
    const text = (it.metadata || "") + " " + (it.name || "");
    if (matchesPattern(text, RIVERBANK_TUTORIAL_EXCLUDE_PATTERN)) continue;
    if (it.shouldPickup && it.kind !== "Other") return it;
    if (it.source === "entity") return it;
    if (matchesPattern(text, RIVERBANK_STARTER_LOOT_PATTERN)) return it;
  }
  return null;
}

function pickupRiverbankStarterWeapon(areaHash) {
  let picked = false;
  if (typeof loot !== "undefined" && typeof loot.pickupNearby === "function") {
    const lr = loot.pickupNearby({
      maxDist: 85,
      maxItems: 6,
      dangerRadius: 0,
      equipment: true,
      gold: true,
      currency: true,
      gems: true,
      flasks: true,
    });
    if (lr && lr.picked > 0) {
      picked = true;
      log("[A1-TUTORIAL] 已拾取河岸新手掉落物: " + (lr.items ? lr.items.join(", ") : lr.picked));
      if (!script.isDryRun()) sleep(600);
    }
  }

  // 兜底：若新手武器为未命中通用过滤器的白装/中文底材，直接按地面标签或 WorldItem 坐标拾取
  const starter = findRiverbankStarterGroundItem();
  if (starter) {
    script.setStep("[G1_1] 拾取新手装备: " + (starter.name || starter.metadata || "StarterWeapon"));
    log("[A1-TUTORIAL] 发现河岸新手装备掉落: " + (starter.name || starter.metadata) + " source=" + starter.source + " dist=" + starter.dist);
    if (clickGroundDropItem(starter, "StarterWeapon")) {
      picked = true;
    }
  }

  return picked;
}

function handleRiverbankSkillGemStage(areaInfo, areaHash, st) {
  if (hashDone(areaHash, "riverbank_blocker2_unlocked")) return false;

  const blocker2 = findActiveRiverbankBlocker2();
  const priorityChests = findCampaignChestCandidates(areaInfo, areaHash, true);
  const groundGems = findSkillGemGroundDrops(65);

  // 若无技能宝石宝箱、无地面技能宝石且无 TutorialBlocker2，直接放行（零额外开销）
  if (!blocker2 && priorityChests.length === 0 && groundGems.length === 0) {
    if (st.skillChestHandled || st.pickedSkillGem || st.waitingGemSocket) {
      markHashDone(areaHash, "riverbank_blocker2_unlocked");
      log("[A1-TUTORIAL] 河岸技能宝石教学屏障 (TutorialBlocker2) 已解除，继续推进第一章主线！");
    }
    return false;
  }

  // 1) 附近有普通敌怪时先清理，保障开箱与拾取技能宝石安全
  if (listLen(world.findMonsters(38)) > 0) {
    if (clearNearbyIfNeeded(areaInfo.base)) return true;
  }

  // 2) 最高优先级：先开启 GallowsTutorialChest1 / 教学技能宝石宝箱并拾取掉落的未切割技能宝石
  if (priorityChests.length > 0) {
    return interactNearbyCampaignChests(areaInfo, areaHash, true);
  }

  // 3) 若地上仍有未拾取的技能宝石/辅助宝石，立即拾取
  if (groundGems.length > 0) {
    const lr = pickupSkillGemAndChestLoot(areaHash, 65);
    if (lr.picked > 0) {
      if (lr.pickedGem) st.pickedSkillGem = true;
      return true;
    }
  }

  // 4) 若没有 TutorialBlocker2 阻挡，说明已完成技能宝石宝箱交互，直接继续主线
  if (!blocker2) {
    markHashDone(areaHash, "riverbank_blocker2_unlocked");
    return false;
  }

  const pos = player.grid();
  if (!st.blocker2RefPos && Math.hypot(blocker2.x - pos.x, blocker2.y - pos.y) >= 5) {
    st.blocker2RefPos = { x: pos.x, y: pos.y };
  }
  const dir2 = getRiverbankBlockerDirection(areaHash, blocker2, pos, "blocker2Dir", st.blocker2RefPos);

  // 若角色已穿过 TutorialBlocker2 或已接近米勒首领，自动解除等待并继续主线
  if (listLen(world.findBosses(200)) > 0 || hasPassedRiverbankBlocker(areaHash, blocker2, pos, 14, "blocker2Dir", st.blocker2RefPos)) {
    st.waitingGemSocket = false;
    markHashDone(areaHash, "riverbank_blocker2_unlocked");
    log("[A1-TUTORIAL] 已通过技能宝石教学屏障 (TutorialBlocker2)，继续前往浮肿米勒与皆伐营地！");
    return false;
  }

  // 5) 开启宝箱/拾取宝石后试探向前迈进一次，验证 TutorialBlocker2 是否已解锁（兼容内存残留实体与离线模拟）
  if (st.blocker2ProbeAttempts < 1 && !script.isDryRun()) {
    st.blocker2ProbeAttempts++;
    const beyondX = Math.max(10, blocker2.x + dir2.x * 26);
    const beyondY = Math.max(10, blocker2.y + dir2.y * 26);
    script.setStep("[G1_1] 验证技能宝石屏障 (TutorialBlocker2) 是否已解锁...");
    log("[A1-TUTORIAL] 试探向 TutorialBlocker2 前方移动以确认是否已解锁 (" + Math.round(beyondX) + "," + Math.round(beyondY) + ")");
    const probe = nav.moveTo(beyondX, beyondY, {
      arriveDist: 14,
      moveKey: CONFIG.moveKey,
      combatRadius: 24,
      timeoutMs: 4500,
      stuckTimeoutMs: 1400,
      maxStuckRecoveries: 0,
      label: "VerifyTutorialBlocker2Unlock",
    });
    const afterP = player.grid();
    if (!findActiveRiverbankBlocker2()
      || (probe && probe.arrived)
      || hasPassedRiverbankBlocker(areaHash, blocker2, afterP, 12, "blocker2Dir", st.blocker2RefPos)) {
      st.waitingGemSocket = false;
      markHashDone(areaHash, "riverbank_blocker2_unlocked");
      log("[A1-TUTORIAL] TutorialBlocker2 已解锁/通过，继续推进第一章主线！");
      return true;
    }
    log("[A1-TUTORIAL] TutorialBlocker2 仍处于锁定状态，需要切割并镶嵌未切割技能宝石。");
  }

  // 6) TutorialBlocker2 仍锁定 -> 明确双语提示切割并镶嵌技能宝石，解锁或通过后自动恢复
  if (!st.waitingGemSocket) {
    st.waitingGemSocket = true;
    st.gemWaitStartPos = { x: pos.x, y: pos.y };
    st.gemWaitTicks = 0;
    st.lastGemWaitLogTick = 0;
    script.setStep("[G1_1] 请切割并镶嵌技能宝石以解锁屏障2 / Cut & socket Skill Gem to unlock TutorialBlocker2");
    log("[A1-TUTORIAL] 已完成技能宝石宝箱交互，但前方仍被 TutorialBlocker2 锁定：请右键背包中的未切割技能宝石完成切割并镶嵌技能，解锁或向前通过屏障后脚本将自动恢复！ / GallowsTutorialChest1 handled, but TutorialBlocker2 is still blocking: please cut & socket your Uncut Skill Gem; script will auto-resume once unlocked or passed.");
    return true;
  }

  st.gemWaitTicks++;
  if (script.isDryRun()) return true;

  if (st.gemWaitStartPos
    && Math.hypot(pos.x - st.gemWaitStartPos.x, pos.y - st.gemWaitStartPos.y) >= 14
    && hasPassedRiverbankBlocker(areaHash, blocker2, pos, 8, "blocker2Dir", st.blocker2RefPos)) {
    st.waitingGemSocket = false;
    markHashDone(areaHash, "riverbank_blocker2_unlocked");
    log("[A1-TUTORIAL] 检测到角色已通过 TutorialBlocker2，自动恢复第一章主线！");
    return true;
  }

  if (st.gemWaitTicks - st.lastGemWaitLogTick >= 15) {
    st.lastGemWaitLogTick = st.gemWaitTicks;
    log("[A1-TUTORIAL] 等待切割并镶嵌技能宝石以解锁 TutorialBlocker2 / Waiting for Skill Gem cut & socket to unlock TutorialBlocker2 (auto-resumes once unlocked or passed)...");
  }
  sleep(350);
  return true;
}

function handleRiverbankTutorial(areaInfo, areaHash) {
  if (areaInfo.base !== "G1_1") return false;
  const st = getRiverbankTutorialState(areaHash);

  if (starterConfirmed(areaHash)) {
    if (!st.ready) {
      if (riverbankRun.inventoryOpen === true && !script.isDryRun()) {
        script.setStep("[G1_1] 收起已核验的背包");
        input.tap("I", 45);
        sleep(400);
      }
      st.ready = true;
      markHashDone(areaHash, "riverbank_blocker1_unlocked");
      log("[A1-TUTORIAL] 本图已核验主手和右键技能，跳过新手武器引导阶段，继续检查技能宝石宝箱。");
    }
    return handleRiverbankSkillGemStage(areaInfo, areaHash, st);
  }

  // Stage 1: TutorialBlocker1 + TutorialNPCZombie + 新手武器拾取/装备（绝不与 TutorialBlocker2 冲突）
  if (!hashDone(areaHash, "riverbank_blocker1_unlocked")) {
    const blocker1 = findActiveRiverbankBlocker1();
    if (!blocker1) {
      closeTutorialInventoryIfOpened(st);
      markHashDone(areaHash, "riverbank_blocker1_unlocked");
      if (st.waitingEquip || st.npcAttempts > 0 || st.pickedWeapon) {
        log("[A1-TUTORIAL] 河岸新手武器屏障 (TutorialBlocker1) 已解除，继续推进！");
      }
      return handleRiverbankSkillGemStage(areaInfo, areaHash, st);
    }

    const pos = player.grid();
    const dir = getRiverbankBlockerDirection(areaHash, blocker1, pos, "blocker1Dir");

    // 若角色已明显穿过 TutorialBlocker1 前进（或前方首领已进入视野），说明屏障已解锁
    if (st.pickedWeapon && (listLen(world.findBosses(200)) > 0 || hasPassedRiverbankBlocker(areaHash, blocker1, pos, 14, "blocker1Dir"))) {
      closeTutorialInventoryIfOpened(st);
      markHashDone(areaHash, "riverbank_blocker1_unlocked");
      log("[A1-TUTORIAL] 河岸新手武器区域 (TutorialBlocker1) 已解锁，继续推进！");
      return handleRiverbankSkillGemStage(areaInfo, areaHash, st);
    }

    // 1) 若点击引导人物后刷出新手僵尸，优先清理
    if (listLen(world.findMonsters(38)) > 0) {
      if (clearNearbyIfNeeded(areaInfo.base)) return true;
    }

    // 2) 若地上已有新手装备/武器掉落，立即拾取（主手为空时通常会自动装备）
    if (findRiverbankStarterGroundItem()) {
      st.pickupAttempts++;
      const picked = pickupRiverbankStarterWeapon(areaHash);
      if (picked) {
        st.pickedWeapon = true;
        st.waitingEquip = false;
        if (!findActiveRiverbankBlocker1()) {
          markHashDone(areaHash, "riverbank_blocker1_unlocked");
          log("[A1-TUTORIAL] 新手武器已拾取并自动装备，TutorialBlocker1 已解锁！");
        }
        return true;
      }
    }

    // 3) 若河岸新手引导人物 (TutorialNPCZombie) 仍在且可交互，先与其交互触发新手武器掉落
    const tutorialNpc = world.findNearest({ pattern: "TutorialNPCZombie|TutorialNPC", targetable: true });
    if (tutorialNpc && !tutorialNpc.opened && !st.npcClicked && st.npcAttempts < 3) {
      st.npcAttempts++;
      script.setStep("[G1_1] 交互河岸引导人物获取新手装备: " + tutorialNpc.shortName);
      log("[A1-TUTORIAL] 检测到河岸新手屏障 (" + blocker1.shortName + ")，与引导人物交互 (" + st.npcAttempts + "/3): " + tutorialNpc.shortName + " d=" + tutorialNpc.dist);
      const ir = nav.interact({ id: tutorialNpc.id }, {
        arriveDist: st.npcAttempts > 1 ? 10 : 15,
        expectZoneChange: false,
        moveKey: CONFIG.moveKey,
        combatRadius: 0,
        timeoutMs: CONFIG.interactTimeoutMs,
      });

      if (ir && ir.ok) {
        if (script.isDryRun()) {
          st.npcClicked = true;
          return true;
        }

        // 等待动画播放、掉落新手武器或刷出僵尸（最多 2.4 秒）
        let progressedAfterClick = false;
        waitUntil(function () {
          if (game.areaHash() !== areaHash) return true;
          if (ui.isDialogOpen()) { progressedAfterClick = true; return true; }
          if (!findActiveRiverbankBlocker1()) { progressedAfterClick = true; return true; }
          if (findRiverbankStarterGroundItem()) { progressedAfterClick = true; return true; }
          if (listLen(world.findMonsters(38)) > 0) { progressedAfterClick = true; return true; }
          const curNpc = world.findNearest({ id: tutorialNpc.id, targetable: true });
          if (!curNpc || curNpc.opened) { progressedAfterClick = true; return true; }
          return false;
        }, 2400, 150);

        if (ui.isDialogOpen()) handleOpenDialog(null);

        // 点击后立刻尝试拾取可能刚掉落的新手武器
        if (findRiverbankStarterGroundItem()) {
          if (pickupRiverbankStarterWeapon(areaHash)) {
            st.pickedWeapon = true;
          }
        }

        if (progressedAfterClick || st.pickedWeapon || !findActiveRiverbankBlocker1()) {
          st.npcClicked = true;
          markHashDone(areaHash, "obj:riverbank_tutorial_npc");
          if (!findActiveRiverbankBlocker1()) {
            markHashDone(areaHash, "riverbank_blocker1_unlocked");
            log("[A1-TUTORIAL] 新手武器已装备，TutorialBlocker1 已解锁！");
          }
        } else {
          log("[A1-TUTORIAL] 引导人物点击后尚未检测到武器掉落或状态变化，将自动重试交互。");
        }
      }
      return true;
    }

    // 4) 若已拾取武器但屏障实体仍在内存中，试探沿出生点->屏障方向迈进一次确认是否已解锁
    if (st.pickedWeapon && st.probeAttempts < 1 && !script.isDryRun()) {
      st.probeAttempts++;
      const beyondX = Math.max(10, blocker1.x + dir.x * 26);
      const beyondY = Math.max(10, blocker1.y + dir.y * 26);
      script.setStep("[G1_1] 验证新手武器是否已解锁河岸区域...");
      log("[A1-TUTORIAL] 已拾取新手武器，向 TutorialBlocker1 前方试探移动以确认区域是否解锁 (" + Math.round(beyondX) + "," + Math.round(beyondY) + ")");
      const probe = nav.moveTo(beyondX, beyondY, {
        arriveDist: 14,
        moveKey: CONFIG.moveKey,
        combatRadius: 24,
        timeoutMs: 4500,
        stuckTimeoutMs: 1400,
        maxStuckRecoveries: 0,
        label: "VerifyRiverbankUnlock",
      });
      const afterP = player.grid();
      if (!findActiveRiverbankBlocker1() || (probe && probe.arrived) || hasPassedRiverbankBlocker(areaHash, blocker1, afterP, 12, "blocker1Dir")) {
        closeTutorialInventoryIfOpened(st);
        markHashDone(areaHash, "riverbank_blocker1_unlocked");
        log("[A1-TUTORIAL] TutorialBlocker1 已成功解锁，继续推进第一章主线！");
        return true;
      }
      log("[A1-TUTORIAL] TutorialBlocker1 仍处于锁定状态，新手武器可能位于背包中尚未装备到主手。");
    }

    // 5) 已点击引导人物且地面无剩余掉落，但 TutorialBlocker1 仍锁定 -> 等待装备新手武器
    if (!st.waitingEquip) {
      st.waitingEquip = true;
      st.waitStartPos = { x: pos.x, y: pos.y };
      st.waitTicks = 0;
      st.lastWaitLogTick = 0;
      script.setStep("[G1_1] 请在背包装备新手武器以解锁区域（装备后脚本将自动继续）");
      log("[A1-TUTORIAL] 已完成河岸引导人物交互，但区域仍被屏障 (" + blocker1.shortName + ") 锁定：请将背包中的新手装备拖入主手栏，解锁后脚本将自动继续！");
      if (!script.isDryRun() && !st.inventoryOpened) {
        input.tap("I", 45);
        st.inventoryOpened = true;
        sleep(250);
      }
      return true;
    }

    st.waitTicks++;
    if (script.isDryRun()) return true;

    // 若玩家手动装备并移动过屏障或屏障消失，自动恢复主线
    if (st.waitStartPos && Math.hypot(pos.x - st.waitStartPos.x, pos.y - st.waitStartPos.y) >= 14 && hasPassedRiverbankBlocker(areaHash, blocker1, pos, 8, "blocker1Dir")) {
      st.waitingEquip = false;
      st.inventoryOpened = false;
      markHashDone(areaHash, "riverbank_blocker1_unlocked");
      log("[A1-TUTORIAL] 检测到角色已通过 TutorialBlocker1，自动恢复第一章主线！");
      return true;
    }

    if (st.waitTicks - st.lastWaitLogTick >= 15) {
      st.lastWaitLogTick = st.waitTicks;
      log("[A1-TUTORIAL] 等待装备新手武器以解锁 TutorialBlocker1（装备并关闭背包后若屏障未自动消失，可向前走一步触发恢复）...");
    }
    sleep(350);
    return true;
  }

  // Stage 2: GallowsTutorialChest1 + 未切割技能宝石 + TutorialBlocker2
  return handleRiverbankSkillGemStage(areaInfo, areaHash, st);
}

// ── 野外区域执行一步 ──
function runCombatZoneStep(areaInfo, spec, areaHash) {
  if (handleOpenDialog(null)) return true;

  // 0a) 河岸 (G1_1) 新手区特殊机制：
  //     - Stage 1: TutorialBlocker1 -> 交互引导人物 + 拾取并装备新手武器
  //     - Stage 2: GallowsTutorialChest1 -> 开启技能宝石宝箱 + 拾取未切割技能宝石 + TutorialBlocker2 解锁引导
  if (handleRiverbankTutorial(areaInfo, areaHash)) return true;

  // 0) 泥沼陋居双路线策略：若配置允许跳过泥穴（已具备重塑/无需开掘与吞噬兽辅助石），记录独立跳过标记且不伪造击杀
  if (areaInfo.base === "G1_2"
    && !isDone(areaInfo.ns, "a1_devourer_killed")
    && !isDone(areaInfo.ns, "a1_mud_burrow_skipped")
    && script.get("skip_mud_burrow", false) === true) {
    markDone(areaInfo.ns, "a1_mud_burrow_skipped");
    log("[A1-ROUTE] 满足重塑/资源条件，跳过泥沼陋居 (a1_mud_burrow_skipped=true, 与 a1_devourer_killed 严格分离，不发放辅助石奖励)");
  }

  // 1) 优先将可见/休眠首领交由专用 fightBoss 策略处理（避免被通用 clearNearby 拦截）
  if (engageMatchingBoss(areaInfo, spec, areaHash)) return true;

  // 2) 清理近身普通敌怪
  if (clearNearbyIfNeeded(areaInfo.base)) return true;

  // 2.5) 周边安全时自动拾取通货、金币、技能宝石、任务物品与适配装备
  if (typeof loot !== "undefined" && typeof loot.pickupNearby === "function") {
    const lr = loot.pickupNearby({ maxDist: 45, maxItems: 5, dangerRadius: 28 });
    if (lr && lr.picked > 0) return true;
  }

  // 2.8) 交互附近第一章剧情宝箱与技能宝石宝箱（位于传送点与通用探索之前，优先处理教学/任务/大型宝箱）
  if (interactNearbyCampaignChests(areaInfo, areaHash, false)) return true;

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
        if (ent.category === "Chest" && (hashDone(areaHash, "chest:" + ent.id) || ent.opened)) continue;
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
    if (areaInfo.base === "G1_1" && /TutorialNPC|Dying|Exile/.test(qn.metadata || qn.shortName)) continue;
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
      if (lmSpec.skipMilestone && isDone(areaInfo.ns, lmSpec.skipMilestone)) continue;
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
        else if (mr && (mr.reason === "stuck_aborted" || mr.reason === "unreachable")) {
          log("[NAV-FALLBACK] 地标 " + lm.name + " 暂时受阻(" + mr.reason + ")，先探索周边开阔路径");
          nav.exploreNext({ moveKey: CONFIG.moveKey, label: "Detour " + lm.name });
        }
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
  const stopAtFirstTown = riverbankRun.stopAtFirstTown === true || script.get("stop_at_first_town", false) === true;
  const priorRules = typeof combat.isAutoRulesEnabled === "function" ? combat.isAutoRulesEnabled() : true;
  combat.setAutoRules(!stopAtFirstTown);
  try {
    runAct1Loop(stopAtFirstTown);
  } finally {
    if (stopAtFirstTown) combat.setAutoRules(priorRules);
    nav.clearHighlight();
  }
}

function runAct1Loop(stopAtFirstTown) {
  const dryRun = script.isDryRun();
  const configuredMax = Number(script.get("max_ticks", 0) || 0);
  const maxTicks = configuredMax > 0
    ? configuredMax
    : (dryRun ? CONFIG.dryRunMaxTicks : CONFIG.defaultMaxTicks);

  const activeScope = (typeof script.characterScope === "function" ? script.characterScope() : "")
    || (typeof build !== "undefined" && typeof build.getCharacterScope === "function" ? build.getCharacterScope() : "");
  const activeBuild = (typeof build !== "undefined" && typeof build.getProfile === "function") ? build.getProfile() : null;
  const activeCombat = (typeof combat !== "undefined" && typeof combat.getConfigStatus === "function") ? combat.getConfigStatus() : null;
  log("[A1] 第一章全自动剧情脚本启动 (dryRun=" + dryRun
    + ", maxTicks=" + maxTicks
    + ", scope=" + (activeScope || "unscoped")
    + ", class=" + (activeBuild && activeBuild.className ? activeBuild.className : "unknown")
    + ", buildProfileId=" + (activeBuild && activeBuild.id ? activeBuild.id : "none")
    + ", combatProfileId=" + (activeCombat && activeCombat.profileId ? activeCombat.profileId : "none")
    + ", configSource=" + (activeCombat && activeCombat.source ? activeCombat.source : "unknown")
    + ", plugin=" + (activeCombat && activeCombat.pluginName ? activeCombat.pluginName : "none")
    + ")");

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
    if (stopAtFirstTown) {
      if (areaInfo.base.toLowerCase() === "g1_town") {
        script.setStep("[G1_town] 已抵达皆伐营地，停止脚本");
        log("[A1] 已抵达皆伐营地 (G1_town)，本次河岸任务结束。");
        break;
      }
      if (areaInfo.base !== "G1_1" || (riverbankRun.areaHash && riverbankRun.areaHash !== areaHash)) {
        log("[A1] 区域或实例已变化，停止河岸任务 " + areaInfo.raw);
        break;
      }
      const current = player.grid();
      if (!current || !(current.x > 0 && current.y > 0)) {
        sleep(250);
        continue;
      }
    }

    // 启动/每拍生存自检：死亡自动重生 + 地面爆炸/预警主动翻滚躲避
    if ((typeof player.isDead === "function" && player.isDead()) ||
        (typeof ui.isResurrectOpen === "function" && ui.isResurrectOpen())) {
      script.setStep("检测到角色死亡，正在点击重生...");
      log("[生存] 检测到角色死亡，尝试点击重生");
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

    // 构筑引擎联动：按角色等级/章节自动同步多技能战斗循环、提示新解锁宝石并检测未分配天赋点
    if (!stopAtFirstTown && typeof build !== "undefined" && typeof build.checkLevelUpProgression === "function") {
      build.checkLevelUpProgression({ autoAssistInTown: true });
    }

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
      const zSpecInit = findZoneSpec(areaInfo.base);
      recordEntryGatesForHash(areaHash, !!(zSpecInit && zSpecInit.isTown));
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
    if (!stopAtFirstTown && isDone(areaInfo.ns, "a1_geonor_killed") && isDone(areaInfo.ns, "a1_geonor_turnin")) {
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

  log("[A1] 第一章脚本运行结束 (ticks=" + ticks + ", lastArea=" + game.areaCode() + ")");
}

runAct1Campaign();
