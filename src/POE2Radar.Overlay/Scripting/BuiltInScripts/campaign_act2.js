// PoE2 第二章全自动剧情脚本 / Act 2 Full Campaign (Vastiri Outskirts -> Ardura Caravan -> Dreadnought -> Jamanra)
// 支持任意第二章区域断点续跑 (script.get/set)、残酷难度 (C_G2_*) 自动归一、简繁英三语匹配与 Dry-Run / 离线模拟安全退出。

const CONFIG = {
  moveKey: "LMB",
  skills: ["Q", "RMB"],
  combatRadius: 46,
  bossSearchRadius: 240,
  kiteHpPct: 35,
  healTownHpPct: 95,
  healTownManaPct: 95,
  navTimeoutMs: 25000,
  bossCombatTimeoutMs: 20000,
  interactTimeoutMs: 12000,
  tickSleepMs: 180,
  dryRunMaxTicks: 3,
  defaultMaxTicks: 1400,
  maxStagnantTicks: 10,
  maxZoneRevisitsWithoutProgress: 2,
  includeOptionalSideRewards: true, // 包含卡巴拉 (+2 天赋点) / 遗书 (+2 天赋点) / 加鲁汗姐妹 (+10% 电抗) / 巴尔巴拉 (圣所试炼令牌)
};

// ── 通用三语匹配常量 (EN|繁中|简中) ──
const PATTERNS = {
  waypoint: "Waypoint|傳送點|传送点",
  healingWell: "HealingWell|Healing Well|治療之井|治疗之井",
  desertMap: "DesertMap|CaravanMap|WorldMap|Desert Map|沙漠地圖|沙漠地图",
  areaTransition: "AreaTransition|Area Transition|區域出口|区域出口",
  goodbye: "Goodbye|Farewell|Leave|Close|再會|再見|再见|離開|离开|關閉|关闭",
  continueDialog: "Continue|Accept|Complete|Reward|Travel|Sail|Board|Sound the Horn|繼續|继续|接受|完成|獎勵|奖励|前往|啟程|启程|吹響號角|吹响号角",
  questAdvance: "Earning Passage|The Trail of Corruption|A Crown of Stone|The City of Seven Waters|A Theft of Ivory|The Horn of the Vastiri|Ascent to Power|Tradition's Toll|勇者可得前|獲得通行權|获得通行权|腐化之跡|腐化之迹|石之王冠|七水之城|象牙失竊|象牙失窃|瓦斯蒂里號角|瓦斯蒂里号角|權力晉升|权力晋升|傳統代價|传统代价",
  townNpcs: {
    asala: "Asala|Sekhema Asala|絲克瑪．阿薩拉|阿薩拉|阿萨拉",
    zarka: "Zarka|札卡|扎卡",
    shambrin: "Shambrin|尚布林",
    risu: "Risu|莉蘇|莉苏",
    hooded: "HoodedMentor|HoodedOne|The Hooded One|蒙面者|兜帽密師|兜帽密师|兜帽人",
  },
};

// ── 第二章完整区域路由表（严格对齐 Localization.cs AreaNames & CustomLandmarks.json GGPK 区域码） ──
// 剧情顺序：
//   G2_1 Vastiri Outskirts -> G2_town Ardura Caravan
//   -> G2_10_1 Mawdun Quarry -> G2_10_2 Mawdun Mine (救莉苏)
//   -> G2_2 Traitor's Passage (巴尔巴拉) -> G2_3 The Halani Gates (初遇贾曼拉 / 吹号角)
//   -> G2_4_1 Keth -> G2_4_2 Lost City -> G2_4_3 Buried Shrines (水之精华)
//   -> G2_5_1 Mastodon Badlands -> G2_5_2 Bone Pits (乳齿象牙)
//   -> G2_6 Valley of the Titans -> G2_7 Titan Grotto (烈焰红宝石)
//   -> G2_8 Deshar -> G2_9_1 Path of Mourning -> G2_9_2 Spires of Deshar (托古尔)
//   -> G2_12_1 The Dreadnought -> G2_12_2 Dreadnought Vanguard (憎恶贾曼拉)
const ACT2_ZONES = {
  "G2_1": {
    order: 1,
    name: "Vastiri Outskirts|瓦斯提里郊區|瓦斯提里外沿|瓦斯蒂里郊外",
    isTown: false,
    optional: false,
    bossPattern: "Rathbreaker|Hyena|Raider|摧寨魔|斷怒者|断怒者|掠奪者|掠夺者",
    bossMilestone: "a2_rathbreaker_killed",
    landmarks: [
      { id: "outskirts_cliffs", pattern: "Raiders Cliffs|Dune_Platform|掠奪者懸崖|掠夺者悬崖", milestone: "a2_rathbreaker_killed" },
    ],
    interactables: [
      { id: "outskirts_zarka", pattern: PATTERNS.townNpcs.zarka, milestone: "a2_outskirts_zarka" },
    ],
    nextTransition: "Caravan|Ardura|Town|G2_town|阿杜拉車隊|阿杜拉商隊|阿杜拉商队",
    nextLandmark: "The Ardura Caravan|Caravan|阿杜拉車隊|阿杜拉商隊|阿杜拉商队",
    avoidTransition: "",
  },
  "G2_town": {
    order: 2,
    name: "The Ardura Caravan|阿杜拉車隊|阿杜拉的商隊|阿杜拉商队",
    isTown: true,
    optional: false,
    npcs: [
      PATTERNS.townNpcs.asala,
      PATTERNS.townNpcs.zarka,
      PATTERNS.townNpcs.hooded,
      PATTERNS.townNpcs.risu,
      PATTERNS.townNpcs.shambrin,
    ],
    // 根据已完成的里程碑提示下一目标区域（支持沙漠地图/商队出口）
    nextTransitionWhen: [
      { requireNotDone: "a2_rudja_killed", pattern: "MawdunQuarry|Mawdun Quarry|Quarry|G2_10_1|莫頓採石場|莫顿采石场", landmark: "Mawdun Quarry|莫頓採石場|莫顿采石场" },
      { requireNotDone: "a2_halani_intro", pattern: "TraitorsPassage|Traitor's Passage|G2_2|叛徒通道", landmark: "Traitor's Passage|叛徒通道" },
      { requireNotDone: "a2_azarian_killed", pattern: "Keth|G2_4_1|凱斯|凯斯", landmark: "Keth|凱斯|凯斯" },
      { requireNotDone: "a2_bone_pits_killed", pattern: "Mastodon|Badlands|G2_5_1|乳齒象荒原|乳齿象荒原", landmark: "Mastodon Badlands|乳齒象荒原|乳齿象荒原" },
      { requireNotDone: "a2_zalmarath_killed", pattern: "Titans|Valley|G2_6|泰坦之谷", landmark: "Valley of the Titans|泰坦之谷" },
      { requireNotDone: "a2_horn_blown", pattern: "HalaniGates|Halani Gates|G2_3|哈拉尼之門|哈拉尼之门", landmark: "The Halani Gates|哈拉尼之門|哈拉尼之门" },
      { requireNotDone: "a2_tor_gul_killed", pattern: "Deshar|G2_8|戴沙爾|戴沙尔", landmark: "Deshar|戴沙爾|戴沙尔" },
      { pattern: "Dreadnought|G2_12_1|無畏號|无畏号", landmark: "The Dreadnought|無畏號|无畏号" },
    ],
    nextTransition: "AreaTransition|Mawdun|Traitor|Keth|Mastodon|Titans|Deshar|Dreadnought|區域出口|区域出口",
    nextLandmark: "Mawdun Quarry|Traitor's Passage|Keth|Deshar|The Dreadnought|莫頓採石場|莫顿采石场|叛徒通道|凱斯|凯斯|戴沙爾|戴沙尔|無畏號|无畏号",
    avoidTransition: "Outskirts|G2_1|瓦斯蒂里郊外",
  },
  "G2_10_1": {
    order: 3,
    name: "Mawdun Quarry|莫頓採石場|莫顿采石场",
    isTown: false,
    optional: false,
    bossPattern: "",
    bossMilestone: "",
    landmarks: [
      { id: "quarry_mine_crane", pattern: "Mawdun Mine|MiningShaftCrane|莫頓礦井|莫顿矿井" },
    ],
    interactables: [],
    nextTransition: "MawdunMine|Mawdun Mine|Mine|Foundry|G2_10_2|莫頓礦井|莫顿矿井",
    nextLandmark: "Mawdun Mine|莫頓礦井|莫顿矿井",
    avoidTransition: "Caravan|Ardura|G2_town|阿杜拉商隊|阿杜拉商队",
  },
  "G2_10_2": {
    order: 4,
    name: "Mawdun Mine|莫頓礦井|莫顿矿井",
    isTown: false,
    optional: false,
    bossPattern: "Rudja|Engineer|DreadEngineer|魯賈|鲁贾|工程師|工程师",
    bossMilestone: "a2_rudja_killed",
    landmarks: [
      { id: "mine_bunker", pattern: "Munitions Bunker|Foundry_Bossroom|彈藥掩體|弹药掩体", milestone: "a2_rudja_killed" },
    ],
    interactables: [
      { id: "mine_risu", pattern: "Risu|Cage|莉蘇|莉苏|牢籠|牢笼", milestone: "a2_risu_freed" },
    ],
    nextTransition: "Caravan|MawdunQuarry|Mawdun Quarry|G2_10_1|G2_town|阿杜拉商隊|阿杜拉商队|莫頓採石場|莫顿采石场",
    nextLandmark: "Mawdun Quarry|莫頓採石場|莫顿采石场",
    avoidTransition: "",
  },
  "G2_2": {
    order: 5,
    name: "Traitor's Passage|叛徒通道|叛徒通道",
    isTown: false,
    optional: false,
    bossPattern: "Balbala|Traitor|巴爾巴拉|巴尔巴拉|叛徒",
    bossMilestone: "a2_balbala_killed",
    landmarks: [
      { id: "tp_balbala", pattern: "Prison of the Disgraced|Djinn Barya|恥辱之獄|耻辱之狱|巴爾巴拉|巴尔巴拉", milestone: "a2_balbala_killed", optional: true },
      { id: "tp_bell_chest", pattern: "Bell Chest|鐘寶箱|钟宝箱", milestone: "a2_tp_bell_chest", optional: true },
    ],
    interactables: [
      { id: "tp_seal_door", pattern: "Seal|Prison|Door|封印|牢門|牢门", milestone: "a2_balbala_seal", optional: true },
    ],
    nextTransition: "HalaniGates|Halani Gates|Thickwall_Cave|G2_3|哈拉尼之門|哈拉尼之门",
    nextLandmark: "The Halani Gates|Halani Gates|哈拉尼之門|哈拉尼之门",
    avoidTransition: "Caravan|Ardura|G2_town|阿杜拉商隊|阿杜拉商队",
  },
  "G2_3": {
    order: 6,
    name: "The Halani Gates|哈拉尼之門|哈拉尼之门",
    isTown: false,
    optional: false,
    bossPattern: "Jamanra|RisenKing|Risen King|亞曼拉|亚曼拉|賈嫚拉|賈曼拉|贾曼拉|復活之王|复活之王",
    bossMilestone: "a2_halani_intro",
    landmarks: [
      { id: "halani_tower", pattern: "Infested Tower|boss_arena|蟲害高塔|虫害高塔|競技場|竞技场", milestone: "a2_halani_intro" },
    ],
    interactables: [
      { id: "halani_horn_asala", pattern: "Asala|Horn|Gate|阿薩拉|阿萨拉|號角|号角|大門|大门", milestone: "a2_halani_gate_talk" },
    ],
    nextTransition: "Caravan|TraitorsPassage|Traitor's Passage|G2_2|G2_town|阿杜拉商隊|阿杜拉商队|叛徒通道",
    nextLandmark: "Traitor's Passage|叛徒通道",
    avoidTransition: "",
  },
  "G2_4_1": {
    order: 7,
    name: "Keth|凱斯|凯斯",
    isTown: false,
    optional: false,
    bossPattern: "Kabala|Constrictor|卡巴拉|蛇后",
    bossMilestone: "a2_kabala_killed",
    landmarks: [
      { id: "keth_kabala", pattern: "Kabala|QueenKabala|Passive|卡巴拉|天賦點|天赋点", milestone: "a2_kabala_killed", optional: true },
      { id: "keth_vault", pattern: "Looted Vault|洗劫秘庫|洗劫秘库", milestone: "a2_keth_vault", optional: true },
    ],
    interactables: [
      { id: "keth_relic", pattern: "Relic|Venom|Quest|聖物|圣物|任務|任务", milestone: "a2_keth_relic", optional: true },
    ],
    nextTransition: "LostCity|Lost City|RuinEntrance|G2_4_2|失落之城",
    nextLandmark: "The Lost City|Lost City|失落之城",
    avoidTransition: "Caravan|Ardura|G2_town|阿杜拉商隊|阿杜拉商队",
  },
  "G2_4_2": {
    order: 8,
    name: "The Lost City|失落之城|失落之城",
    isTown: false,
    optional: false,
    bossPattern: "Beetle|Scarab|NinthTreasure|甲蟲|甲虫|首領|首领",
    bossMilestone: "a2_lost_city_boss",
    landmarks: [
      { id: "lost_city_shrines", pattern: "Buried Shrines|StairsDown|埋葬神龕|埋葬神龛" },
    ],
    interactables: [],
    nextTransition: "BuriedShrines|Buried Shrines|StairsDown|G2_4_3|埋葬神龕|埋葬神龛",
    nextLandmark: "Buried Shrines|埋葬神龕|埋葬神龛",
    avoidTransition: "Keth|G2_4_1|凱斯|凯斯",
  },
  "G2_4_3": {
    order: 9,
    name: "Buried Shrines|埋葬神龕|埋葬神龛",
    isTown: false,
    optional: false,
    bossPattern: "Azarian|ForsakenSon|Forsaken|阿扎里安|遺棄之子|遗弃之子",
    bossMilestone: "a2_azarian_killed",
    landmarks: [
      { id: "shrines_offering", pattern: "Elemental Offering|Res Ring|元素獻祭|元素献祭", milestone: "a2_elemental_offering", optional: true },
      { id: "shrines_heart", pattern: "The Heart of Keth|The Vestibule|The Water Goddess|凱斯之心|凯斯之心|水之女神", milestone: "a2_azarian_killed" },
    ],
    interactables: [
      { id: "shrines_goddess", pattern: "Goddess|Water|Essence|Altar|Offering|女神|水之精華|水之精华|祭壇|祭坛|獻祭|献祭", milestone: "a2_water_essence" },
    ],
    nextTransition: "HeartOfKeth|Heart of Keth|LostCity|Lost City|G2_4_2|凱斯之心|凯斯之心|失落之城",
    nextLandmark: "The Heart of Keth|The Lost City|凱斯之心|凯斯之心|失落之城",
    avoidTransition: "",
  },
  "G2_5_1": {
    order: 10,
    name: "Mastodon Badlands|乳齒象荒原|乳齿象荒原",
    isTown: false,
    optional: false,
    bossPattern: "",
    bossMilestone: "",
    landmarks: [
      { id: "badlands_memorial", pattern: "Fossilised Memorial|化石紀念碑|化石纪念碑", milestone: "a2_badlands_memorial", optional: true },
    ],
    interactables: [],
    nextTransition: "BonePits|Bone Pits|BadlandsToPits|G2_5_2|骸骨之坑",
    nextLandmark: "The Bone Pits|Bone Pits|骸骨之坑",
    avoidTransition: "Caravan|Ardura|Lightless|Abyss|G2_town|阿杜拉商隊|阿杜拉商队|深淵|深渊",
  },
  "G2_5_2": {
    order: 11,
    name: "The Bone Pits|骸骨之坑|骸骨之坑",
    isTown: false,
    optional: false,
    bossPattern: "Ekbab|Iktab|Mastodon|Deathlord|埃克巴布|伊克塔布|乳齒象|乳齿象|亡靈領主|亡灵领主",
    bossMilestone: "a2_bone_pits_killed",
    landmarks: [
      { id: "bone_pits_arena", pattern: "Blackrib Pit|MastodonArena|黑肋深坑|競技場|竞技场", milestone: "a2_bone_pits_killed" },
    ],
    interactables: [
      { id: "bone_pits_tusk", pattern: "Tusk|Horn|Relic|Quest|象牙|號角|号角|聖物|圣物|任務|任务", milestone: "a2_mastodon_tusks" },
    ],
    nextTransition: "Mastodon|Badlands|G2_5_1|乳齒象荒原|乳齿象荒原",
    nextLandmark: "Mastodon Badlands|乳齒象荒原|乳齿象荒原",
    avoidTransition: "",
  },
  "G2_6": {
    order: 12,
    name: "Valley of the Titans|泰坦之谷|泰坦之谷",
    isTown: false,
    optional: false,
    bossPattern: "Medallion|Titan|Boss|獎章|奖章|泰坦|首領|首领",
    bossMilestone: "a2_valley_medallion",
    landmarks: [
      { id: "valley_seal", pattern: "Ancient Seal|TitanQuest|遠古封印|远古封印", milestone: "a2_titan_seals_done" },
      { id: "valley_medallion", pattern: "Medallion|titan_valley_boss|獎章|奖章", milestone: "a2_valley_medallion", optional: true },
    ],
    interactables: [
      { id: "valley_seal_obj", pattern: "AncientSeal|Ancient Seal|Seal|TitanQuest|Altar|遠古封印|远古封印|封印|祭壇|祭坛", repeatUntilMilestone: "a2_titan_seals_done" },
    ],
    nextTransition: "TitanGrotto|Titan Grotto|GrottoExit|G2_7|泰坦石窟",
    nextLandmark: "The Titan Grotto|Titan Grotto|泰坦石窟",
    avoidTransition: "Caravan|Ardura|CartEntrance|G2_town|阿杜拉商隊|阿杜拉商队",
  },
  "G2_7": {
    order: 13,
    name: "The Titan Grotto|泰坦石窟|泰坦石窟",
    isTown: false,
    optional: false,
    bossPattern: "Zalmarath|Colossus|扎爾馬拉特|扎尔马拉特|巨像",
    bossMilestone: "a2_zalmarath_killed",
    landmarks: [
      { id: "grotto_arena", pattern: "Dais of Reckoning|Titan_Arena|審判高台|审判高台|泰坦", milestone: "a2_zalmarath_killed" },
    ],
    interactables: [
      { id: "grotto_ruby", pattern: "FlameRuby|Flame Ruby|Ruby|Quest|烈焰紅寶石|烈焰红宝石|任務|任务", milestone: "a2_flame_ruby" },
    ],
    nextTransition: "Valley|Titans|G2_6|泰坦之谷",
    nextLandmark: "Valley of the Titans|泰坦之谷",
    avoidTransition: "",
  },
  "G2_8": {
    order: 14,
    name: "Deshar|戴沙爾|戴沙尔",
    isTown: false,
    optional: false,
    bossPattern: "",
    bossMilestone: "",
    landmarks: [
      { id: "deshar_corpses", pattern: "Forgotten Corpses|Fallen Dekhara|Final Letter|被遺忘的屍體|被遗忘的尸体|遺書|遗书", milestone: "a2_final_letter", optional: true },
    ],
    interactables: [
      { id: "deshar_letter", pattern: "Corpse|Dekhara|Letter|Shambrin|Fallen|屍體|尸体|遺書|遗书|尚布林", milestone: "a2_final_letter", optional: true },
    ],
    nextTransition: "PathOfMourning|Path of Mourning|StairsUp|G2_9_1|哀悼之路",
    nextLandmark: "Path of Mourning|哀悼之路",
    avoidTransition: "Caravan|Ardura|CartTransition|G2_town|阿杜拉商隊|阿杜拉商队",
  },
  "G2_9_1": {
    order: 15,
    name: "Path of Mourning|哀悼之路|哀悼之路",
    isTown: false,
    optional: false,
    bossPattern: "",
    bossMilestone: "",
    landmarks: [
      { id: "mourning_vases", pattern: "Shifting Vases|移動花瓶|移动花瓶", milestone: "a2_shifting_vases", optional: true },
    ],
    interactables: [],
    nextTransition: "SpiresOfDeshar|Spires of Deshar|StairsUp|G2_9_2|戴沙爾尖塔|戴沙尔尖塔",
    nextLandmark: "The Spires of Deshar|Spires of Deshar|戴沙爾尖塔|戴沙尔尖塔",
    avoidTransition: "Deshar|StairsDown|G2_8|戴沙爾|戴沙尔",
  },
  "G2_9_2": {
    order: 16,
    name: "The Spires of Deshar|戴沙爾尖塔|戴沙尔尖塔",
    isTown: false,
    optional: false,
    bossPattern: "TorGul|Tor Gul|Defiler|托古爾|托古尔|褻瀆者|亵渎者",
    bossMilestone: "a2_tor_gul_killed",
    landmarks: [
      { id: "spires_garukhan", pattern: "Sisters of Garukhan|Lightning Res|加魯汗姐妹|加鲁汗姐妹|電抗|电抗", milestone: "a2_garukhan_shrine", optional: true },
      { id: "spires_arena", pattern: "Arena|PillarArena|競技場|竞技场", milestone: "a2_tor_gul_killed" },
    ],
    interactables: [
      { id: "spires_shrine", pattern: "Garukhan|Shrine|Statue|加魯汗|加鲁汗|神龕|神龛|雕像", milestone: "a2_garukhan_shrine", optional: true },
    ],
    nextTransition: "PathOfMourning|Path of Mourning|Caravan|G2_9_1|G2_town|哀悼之路|阿杜拉商隊|阿杜拉商队",
    nextLandmark: "Path of Mourning|哀悼之路",
    avoidTransition: "",
  },
  "G2_11": {
    order: 17,
    name: "The Halani Wastes|哈拉尼荒原|哈拉尼荒原",
    isTown: false,
    optional: true,
    bossPattern: "",
    bossMilestone: "",
    landmarks: [
      { id: "wastes_next", pattern: "Dreadnought|Deshar|Caravan|無畏號|无畏号|戴沙爾|戴沙尔|阿杜拉商隊|阿杜拉商队" },
    ],
    interactables: [],
    nextTransition: "Dreadnought|Deshar|Caravan|G2_12_1|G2_8|G2_town|無畏號|无畏号|戴沙爾|戴沙尔|阿杜拉商隊|阿杜拉商队",
    nextLandmark: "The Dreadnought|Deshar|無畏號|无畏号|戴沙爾|戴沙尔",
    avoidTransition: "",
  },
  "G2_12_1": {
    order: 18,
    name: "The Dreadnought|無畏戰車|无畏战车|無畏號|无畏号",
    isTown: false,
    optional: false,
    bossPattern: "",
    bossMilestone: "",
    landmarks: [
      { id: "dreadnought_vanguard", pattern: "Dreadnought Vanguard|cart_walkway|無畏號先鋒|无畏号先锋|無畏戰車先鋒|无畏战车先锋" },
    ],
    interactables: [],
    nextTransition: "DreadnoughtVanguard|Dreadnought Vanguard|Vanguard|G2_12_2|無畏號先鋒|无畏号先锋|無畏戰車先鋒|无畏战车先锋",
    nextLandmark: "Dreadnought Vanguard|無畏號先鋒|无畏号先锋|無畏戰車先鋒|无畏战车先锋",
    avoidTransition: "Caravan|G2_town|阿杜拉車隊|阿杜拉商隊|阿杜拉商队",
  },
  "G2_12_2": {
    order: 19,
    name: "Dreadnought Vanguard|無畏號先鋒|无畏号先锋",
    isTown: false,
    optional: false,
    bossPattern: "Jamanra|Abomination|Faridun|亞曼拉|亚曼拉|厭惡之軀|厌恶之躯|賈嫚拉|賈曼拉|贾曼拉|憎惡|憎恶",
    bossMilestone: "a2_jamanra_killed",
    landmarks: [
      { id: "vanguard_throne", pattern: "The Faridun Throne|DreadnoughtArena|法里頓王座|法里顿王座|競技場|竞技场", milestone: "a2_jamanra_killed" },
    ],
    interactables: [
      { id: "vanguard_asala", pattern: "Asala|Hooded|Portal|阿薩拉|阿萨拉|兜帽人|傳送門|传送门", milestone: "a2_jamanra_turnin" },
    ],
    nextTransition: "Caravan|Act3|Sandswept|Portal|G2_town|G3_1|阿杜拉商隊|阿杜拉商队|沙風沼澤|沙风沼泽|傳送門|传送门",
    nextLandmark: "The Faridun Throne|法里頓王座|法里顿王座",
    avoidTransition: "The Dreadnought|G2_12_1|無畏號|无畏号",
    isFinalActZone: true,
  },
  "G2_13": {
    order: 20,
    name: "Trial of the Sekhemas|塞赫瑪試煉|塞赫玛试炼",
    isTown: false,
    optional: true,
    bossPattern: "Rattlecage|Earthbreaker|Boss|響骨|响骨|首領|首领",
    bossMilestone: "a2_sekhema_boss",
    landmarks: [
      { id: "sekhema_altar", pattern: "Relic Altar|聖物祭壇|圣物祭坛" },
    ],
    interactables: [
      { id: "sekhema_balbala", pattern: "Balbala|Relic|Altar|巴爾巴拉|巴尔巴拉|聖物祭壇|圣物祭坛" },
    ],
    nextTransition: "Caravan|Portal|Exit|G2_town|阿杜拉商隊|阿杜拉商队|傳送門|传送门|出口",
    nextLandmark: "Relic Altar|聖物祭壇|圣物祭坛",
    avoidTransition: "",
  },
};

// 区域别名映射（兼容基础父区域码与变体码）
const AREA_ALIASES = {
  "G2_4": "G2_4_1",
  "G2_5": "G2_5_1",
  "G2_9": "G2_9_1",
  "G2_10": "G2_10_1",
  "G2_12": "G2_12_1",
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
    ns: isCruel ? "act2:cruel" : "act2:normal",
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
  return script.get("a2:h:" + areaHash + ":" + tag, false) === true;
}

function markHashDone(areaHash, tag) {
  script.set("a2:h:" + areaHash + ":" + tag, true);
}

function findZoneSpec(baseCode) {
  if (ACT2_ZONES[baseCode]) return ACT2_ZONES[baseCode];
  return null;
}

function isAct2Area(baseCode) {
  return baseCode.indexOf("G2_") === 0 || baseCode.indexOf("g2_") === 0;
}

function isPastAct2Area(baseCode) {
  return baseCode.indexOf("G3_") === 0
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
    label: label || "Act2 Nav",
  };
}

// ── 对话框处理（支持简繁英三语选项） ──
function handleOpenDialog(preferredOptionPattern) {
  if (!ui.isDialogOpen()) return false;
  const title = ui.dialogTitle();
  const opts = ui.dialogOptions();
  log("[A2-UI] 检测到 NPC 对话框 [" + title + "] 选项数=" + listLen(opts));

  if (preferredOptionPattern) {
    const selPref = ui.selectDialog(preferredOptionPattern, 260);
    if (selPref && selPref.ok) {
      log("[A2-UI] 选择指定剧情选项: " + (selPref.option ? selPref.option.text : preferredOptionPattern));
      if (!script.isDryRun() && ui.isDialogOpen()) ui.closeDialog(false, 180);
      return true;
    }
  }

  const selQuest = ui.selectDialog(PATTERNS.questAdvance, 260);
  if (selQuest && selQuest.ok) {
    log("[A2-UI] 选择第二章任务选项: " + (selQuest.option ? selQuest.option.text : "quest"));
    if (!script.isDryRun() && ui.isDialogOpen()) ui.closeDialog(false, 180);
    return true;
  }

  const selCont = ui.selectDialog(PATTERNS.continueDialog, 260);
  if (selCont && selCont.ok) {
    log("[A2-UI] 选择对话推进/旅行选项: " + (selCont.option ? selCont.option.text : "continue"));
    if (!script.isDryRun() && ui.isDialogOpen()) ui.closeDialog(false, 180);
    return true;
  }

  const selBye = ui.selectDialog(PATTERNS.goodbye, 200);
  if (selBye && selBye.ok) {
    log("[A2-UI] 点击告别关闭对话");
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

// ── 首领唤醒与击杀（兼容 dormant targetable=false 首领） ──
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
  log("[A2-BOSS] 发现首领 " + chosen.shortName + " dist=" + chosen.dist + " targetable=" + chosen.targetable + " hp=" + chosen.hpPct + "%");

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

  if (typeof combat.fightBoss === "function") {
    const br = combat.fightBoss(chosen, { timeoutMs: CONFIG.bossCombatTimeoutMs || 30000 });
    if (br && (br.defeated || br.reason === "player_died") && typeof build !== "undefined" && typeof build.analyzeCombatAndGear === "function") {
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
      log("[A2-CHECKPOINT] 首领击杀已记录: " + spec.bossMilestone);
      if (spec.isFinalActZone && matchesPattern(chosen.metadata + " " + chosen.shortName, "Jamanra|Abomination|亞曼拉|亚曼拉|賈嫚拉|賈曼拉|贾曼拉")) {
        markDone(areaInfo.ns, "a2_act2_boss_defeated");
      }
    }
  }
  return true;
}

// ── 选择下一区域目标（支持商队多分支推进） ──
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
  if (target.transition) {
    for (let i = 0; i < transCount; i++) {
      const t = allTrans[i];
      if (matchesPattern(t.metadata, target.transition) || matchesPattern(t.shortName, target.transition)) {
        chosen = t;
        break;
      }
    }
  }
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
    log("[A2-NAV] 交互出口: " + chosen.shortName + " dist=" + chosen.dist);
    const res = nav.interact({ category: "Transition", pattern: chosen.shortName }, {
      arriveDist: 18,
      expectZoneChange: true,
      moveKey: CONFIG.moveKey,
      combatRadius: spec && spec.isTown ? 0 : CONFIG.combatRadius,
      timeoutMs: CONFIG.navTimeoutMs,
    });
    if (res && res.zoneChanged) {
      log("[A2-ZONE] 过图成功 -> " + game.areaCode());
    }
    return true;
  }

  if (target.landmark) {
    const lm = world.nearestLandmark(target.landmark);
    if (lm && lm.dist > 16) {
      script.setStep("[" + areaInfo.base + "] 前往出口地标: " + lm.name);
      log("[A2-LM] 导航至出口地标 " + lm.name + " (" + lm.x + "," + lm.y + ") d=" + lm.dist);
      nav.moveTo(lm.x, lm.y, navOpts("Exit: " + lm.name, 14));
      return true;
    }
  }

  return false;
}

// ── 阿杜拉商队城镇流程：治疗之井 + 任务 NPC + 沙漠地图/传送点 + 出城 ──
function runTownStep(areaInfo, spec, areaHash) {
  if (handleOpenDialog(null)) return true;

  // 1) 治疗之井
  if (!hashDone(areaHash, "healing_well") && (player.hpPct() < CONFIG.healTownHpPct || player.manaPct() < CONFIG.healTownManaPct)) {
    const well = world.findNearest(PATTERNS.healingWell);
    if (well) {
      script.setStep("[" + areaInfo.base + "] 使用治疗之井");
      const wr = nav.interact(PATTERNS.healingWell, { arriveDist: 16, expectZoneChange: false, moveKey: CONFIG.moveKey, timeoutMs: CONFIG.interactTimeoutMs });
      if (wr && wr.ok) markHashDone(areaHash, "healing_well");
      return true;
    }
  }

  // 2) 任务标记 NPC 交接（阿萨拉 / 扎卡 / 兜帽人 / 莉苏 / 尚布林）
  const questNpcs = world.findQuestNpcs();
  for (let i = 0; i < listLen(questNpcs); i++) {
    const npc = questNpcs[i];
    const npcTag = "npc:" + npc.id;
    if (hashDone(areaHash, npcTag)) continue;

    script.setStep("[" + areaInfo.base + "] 交接商队任务 NPC: " + npc.shortName);
    log("[A2-TOWN] 前往任务 NPC: " + npc.shortName + " (marker=" + npc.hasQuestMarker + ", dist=" + npc.dist + ")");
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

  // 3) 激活城镇传送点
  if (!hashDone(areaHash, "waypoint")) {
    const wp = world.findNearest(PATTERNS.waypoint);
    if (wp) {
      script.setStep("[" + areaInfo.base + "] 激活商队传送点");
      const wpr = nav.interact(PATTERNS.waypoint, { arriveDist: 18, expectZoneChange: false, moveKey: CONFIG.moveKey, timeoutMs: CONFIG.interactTimeoutMs });
      if (wpr && wpr.ok) markHashDone(areaHash, "waypoint");
      return true;
    }
  }

  // 4) 尝试通过商队出口离开；若需移动商队则交互沙漠地图
  if (tryTransitionToNext(areaInfo, spec, areaHash)) return true;

  if (!hashDone(areaHash, "desert_map")) {
    const dmap = world.findNearest(PATTERNS.desertMap);
    if (dmap) {
      const target = resolveTargetTransition(areaInfo, spec);
      script.setStep("[" + areaInfo.base + "] 打开沙漠地图前往: " + target.landmark);
      log("[A2-TOWN] 交互沙漠地图，目标=" + target.landmark);
      const mr = nav.interact(PATTERNS.desertMap, { arriveDist: 18, expectZoneChange: false, moveKey: CONFIG.moveKey, timeoutMs: CONFIG.interactTimeoutMs });
      if (mr && mr.ok) markHashDone(areaHash, "desert_map");
      return true;
    }
  }

  return false;
}

// ── 第二章野外区域推进 ──
function runCombatZoneStep(areaInfo, spec, areaHash) {
  if (handleOpenDialog(null)) return true;

  // 1) 清怪
  if (clearNearbyIfNeeded(areaInfo.base)) return true;

  // 2) 首领战
  if (engageMatchingBoss(areaInfo, spec, areaHash)) return true;

  // 3) 激活区域传送点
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

  // 4) 交互任务物件（远古封印 / 遗书 / 加鲁汗神龛 / 莉苏牢笼 / 水之精华等）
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
        log("[A2-OBJ] 交互 " + ent.shortName + " (" + obj.id + ") d=" + ent.dist);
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

  // 5) 区域任务 NPC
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

  // 6) 前往区域地标（Boss 房 / 封印 / 永久属性奖励点）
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
        log("[A2-LM] 前往地标 " + lm.name + " (" + lm.x + "," + lm.y + ") d=" + lm.dist);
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

  // 7) 寻找并切换下一区域出口
  if (tryTransitionToNext(areaInfo, spec, areaHash)) return true;

  // 8) 探索未知前沿区域
  script.setStep("[" + areaInfo.base + "] 探索未探明区域...");
  const exp = nav.exploreNext({ moveKey: CONFIG.moveKey, label: "Act2 Explore " + areaInfo.base });
  return !!(exp && exp.moved);
}

// ── 未知/变体 G2_* 区域通用兜底（兼容 G2_5_3 / G2_10_3 / 自定义测试场景） ──
function runGenericAct2Step(areaInfo, areaHash) {
  const genericSpec = {
    name: areaInfo.base,
    isTown: false,
    bossPattern: "",
    bossMilestone: "generic_" + areaInfo.base + "_boss",
    landmarks: [{ id: "generic_boss", pattern: "Boss|Arena|Throne|Seal|Shrine|首領|首领|競技場|竞技场|封印|神龕|神龛" }],
    interactables: [{ id: "generic_quest", pattern: "Quest|Seal|Altar|Shrine|Chest|任務|任务|封印|祭壇|祭坛|神龕|神龛|寶箱|宝箱" }],
    nextTransition: PATTERNS.areaTransition,
    nextLandmark: "Exit|Transition|Vanguard|Dreadnought|出口",
    avoidTransition: "",
  };
  return runCombatZoneStep(areaInfo, genericSpec, areaHash);
}

// ── 主状态机循环 ──
function runAct2Campaign() {
  combat.setAutoRules(true);
  const dryRun = script.isDryRun();
  const configuredMax = Number(script.get("max_ticks", 0) || 0);
  const maxTicks = configuredMax > 0
    ? configuredMax
    : (dryRun ? CONFIG.dryRunMaxTicks : CONFIG.defaultMaxTicks);

  log("[A2] 第二章全自动剧情脚本启动 (dryRun=" + dryRun + ", maxTicks=" + maxTicks + ")");

  const zoneVisits = {};
  let stagnantTicks = 0;
  let lastAreaHash = 0;
  let ticks = 0;

  while (isRunning() && ticks < maxTicks) {
    ticks++;

    if (!game.inGame()) {
      script.setStep("[Act 2] 等待进入游戏世界...");
      if (dryRun || !game.waitInGame(8000)) {
        log("[A2] 当前未进入游戏，安全退出。");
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

    const areaInfo = normalizeArea(game.areaCode());
    const areaHash = game.areaHash();
    const pos = player.grid();
    const posKey = areaHash + ":" + Math.round(pos.x) + "," + Math.round(pos.y);

    // 若已进入第三章或更后章节，标记第二章完成并退出
    if (isPastAct2Area(areaInfo.base)) {
      markDone(areaInfo.ns, "act2_completed");
      script.setStep("第二章已完成，已进入 " + areaInfo.raw);
      log("[A2] 检测到已进入后续章节区域 " + areaInfo.raw + "，第二章剧情流程完成！");
      break;
    }

    if (!isAct2Area(areaInfo.base)) {
      log("[A2] 当前区域 " + areaInfo.raw + " 不属于第二章 (G2_*)，已安全结束（请进入第二章后运行或使用全章节脚本）。");
      script.setStep("非第二章区域: " + areaInfo.raw);
      break;
    }

    if (areaHash !== lastAreaHash) {
      lastAreaHash = areaHash;
      zoneVisits[areaInfo.base] = (zoneVisits[areaInfo.base] || 0) + 1;
      script.set(stateKey(areaInfo.ns, "last_zone"), areaInfo.base);
      stagnantTicks = 0;

      const activeQuests = quest.active();
      log("[A2-ZONE] 进入区域 " + areaInfo.raw + " (base=" + areaInfo.base + ", Lv" + game.areaLevel() + ", cruel=" + areaInfo.isCruel + ", visits=" + zoneVisits[areaInfo.base] + ", activeQuests=" + listLen(activeQuests) + ")");

      if (!dryRun && zoneVisits[areaInfo.base] > CONFIG.maxZoneRevisitsWithoutProgress) {
        const noActiveQuests = quest.isAvailable() && listLen(activeQuests) === 0;
        const noBosses = listLen(world.findBosses(CONFIG.bossSearchRadius)) === 0;
        if (noActiveQuests && noBosses) {
          log("[A2] 检测到区域 " + areaInfo.base + " 已完成全部目标且无剩余活跃任务，提前收敛结束。");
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
      progressed = runGenericAct2Step(areaInfo, areaHash);
    }

    if (isDone(areaInfo.ns, "a2_jamanra_killed") && isDone(areaInfo.ns, "a2_jamanra_turnin")) {
      markDone(areaInfo.ns, "act2_completed");
      script.setStep("第二章通关完成 (Jamanra 已击败)");
      log("[A2] Jamanra 已击败并完成交接，第二章主线流程结束！");
      break;
    }

    const afterPos = player.grid();
    const afterPosKey = game.areaHash() + ":" + Math.round(afterPos.x) + "," + Math.round(afterPos.y);
    if (!progressed && afterPosKey === posKey) {
      stagnantTicks++;
      if (stagnantTicks >= CONFIG.maxStagnantTicks) {
        log("[A2] 区域 " + areaInfo.base + " 连续 " + stagnantTicks + " 轮无新增可执行目标，安全结束本次运行。");
        break;
      }
    } else {
      stagnantTicks = 0;
    }

    if (dryRun) {
      log("[A2-DRYRUN] 已完成模拟决策轮次 " + ticks + "/" + maxTicks + " @ " + areaInfo.base);
      if (ticks >= maxTicks) break;
    }

    sleep(CONFIG.tickSleepMs);
  }

  nav.clearHighlight();
  log("[A2] 第二章脚本运行结束 (ticks=" + ticks + ", lastArea=" + game.areaCode() + ")");
}

runAct2Campaign();
