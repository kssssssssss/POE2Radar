// PoE2 第四章全流程自动开荒脚本 / PoE2 Act 4 Full Campaign Automation (Kingsmarch -> Heart of the Tribe)
// 支持 Normal (G4_*) 与 Cruel (C_G4_*) 区域自动识别、群岛航海顺序调度、断点续跑、首领/任务物件交互与金斯马奇港交接

const CONFIG = {
  moveKey: "LMB",
  skills: ["Q", "RMB"],
  combatRadius: 48,
  bossSearchRadius: 240,
  kiteHpPct: 35,
  healWellThresholdPct: 88,
  interactDist: 20,
  landmarkArriveDist: 18,
  dryRunMaxTicks: 3,
  liveMaxTicks: 380,
  maxIdleTicks: 6,
  maxZoneStagnantTicks: 18,
};

// ── 双语管道匹配模式 ("EN|繁中|简中"，对齐 poe2db.tw/cn/ 与 poe2db.tw/tw/ 官方译名) ──
const PATTERNS = {
  dialogQuest: "Continue|Accept|Complete|Claim|Reward|Next|Sail|Set Sail|Travel|Embark|Pay Respects|Weapon|Third Edict|Ngakanu|Arastas|Excavation|Kingsmarch|繼續|继续|接受|完成|領取|领取|獎勵|奖励|啟航|启航|出航|航行|前往|致敬|武器|第三戒律|納卡努|纳卡努|恩加卡努|阿拉斯塔|挖掘場|挖掘场|金司馬奇|金司马区|金斯馬奇|金斯马奇",
  dialogSkip: "Buy|Sell|Trade|Vendor|Gamble|Disenchant|Refund|Passive|Stash|Currency Exchange|購買|购买|販賣|贩卖|交易|賭博|赌博|分解|重置天賦|重置天赋|倉庫|仓库|通貨交易|通货交易",
  dialogGoodbye: "Goodbye|Leave|Close|Exit|Farewell|再會|再見|再见|離開|离开|關閉|关闭|告辭|告辞",
  waypoint: "Waypoint|傳送點|传送点",
  healingWell: "HealingWell|Healing Well|Well|治療之井|治疗之井|生命之井",
  boat: "Boat|Ship|KalguurShip|Makoru|Ange|小船|船隻|船只|船|馬科魯|马科鲁|安格|安潔|安洁",
  transition: "AreaTransition|Transition|Boat|Ship|Portal|Stairs|Entrance|區域出口|区域出口|傳送門|传送门|樓梯|楼梯|入口|船",
  questObject: "Quest|Deadman|Humming Pearl|Pearl|Birdnest|Map piece|Chapel|Key|Bell|Altar|Shrine|Test|Pay respects|Chest|任務|任务|亡者寶箱|亡者宝箱|珍珠|鳥巢|鸟巢|地圖|地图|教堂|鑰匙|钥匙|鐘|钟|祭壇|祭坛|神龕|神龛|試煉|试炼|致敬|寶箱|宝箱",
  townNpcs: "Ange|Makoru|Doryani|Alva|HoodedOne|HoodedMentor|Sin|Dannig|Rog|Tujen|Gwennen|Kanu|Matiki|安格|安潔|安洁|馬科魯|马科鲁|多里亞尼|多里亚尼|艾瓦|阿爾瓦|阿尔瓦|黑衣幽魂|兜帽人|罪|丹尼格|羅格|罗格|圖金|图金|格溫妮|格温妮|卡努|馬蒂基|马蒂基",
};

const QUESTS = {
  searchForWeapon: "The Search|Third Edict|Weapon|Vaal|第三戒律|尋找武器|寻找武器|瓦爾武器|瓦尔武器",
  isleOfKin: "Isle of Kin|Volcanic Warrens|Krutog|金氏島|金氏岛|親族之島|亲族之岛|火山迷窟|火山巢穴",
  kedgeBay: "Kedge Bay|Journey's End|Hartlin|落錨灣|落锚湾|凱奇灣|凯奇湾|旅途終點|旅途终点|旅程終點|旅程终点|哈特林",
  whakapanu: "Whakapanu|Singing Caverns|Pearl|Diamora|瓦卡帕努|冥曲洞窟|吟謠洞窟|吟谣洞窟|吟唱洞窟|珍珠|海妖",
  hinekora: "Eye of Hinekora|Halls of the Dead|Yama|悉妮蔻拉之眼|辛格拉之眼|希妮科拉|亡者之廳|亡者之厅|亡者之境|閻魔|阎魔",
  shrike: "Shrike Island|百舌島|百舌岛|伯勞之島|伯劳之岛",
  prison: "Abandoned Prison|Solitary Confinement|Prisoner|廢棄監牢|废弃监牢|被棄監獄|被弃监狱|單獨禁閉室|单独禁闭室|孤寂拘留所",
  arastas: "Arastas|Excavation|Twilight|Benedictus|阿拉斯塔|挖掘場|挖掘场|挖掘營地|挖掘营地|暮光之島|暮光之岛|先驅遺跡|先驱遗迹",
  ngakanu: "Ngakanu|Heart of the Tribe|Tavakai|納卡努|纳卡努|尼加卡努|恩加卡努|部族之心|塔瓦凱|塔瓦凯",
};

// ── 群岛航海推进顺序 (金司马区/金斯马奇港动态调度用) ──
const ISLAND_SAIL_ORDER = [
  { flag: "a4_kin_done", label: "Isle of Kin|金氏島|金氏岛|親族之島|亲族之岛", code: "G4_1_1" },
  { flag: "a4_kedge_done", label: "Kedge Bay|落錨灣|落锚湾|凱奇灣|凯奇湾", code: "G4_2_1" },
  { flag: "a4_whakapanu_done", label: "Whakapanu Island|Whakapanu|瓦卡帕努島|瓦卡帕努岛", code: "G4_3_1" },
  { flag: "a4_hinekora_done", label: "Eye of Hinekora|Hinekora|悉妮蔻拉之眼|辛格拉之眼|希妮科拉之眼", code: "G4_4_1" },
  { flag: "a4_shrike_done", label: "Shrike Island|Shrike|百舌島|百舌岛|伯勞之島|伯劳之岛", code: "G4_7" },
  { flag: "a4_prison_done", label: "Abandoned Prison|Prison|廢棄監牢|废弃监牢|被棄監獄|被弃监狱", code: "G4_5_1" },
  { flag: "a4_arastas_done", label: "Arastas|Twilight Island|阿拉斯塔|暮光之島|暮光之岛", code: "G4_6" },
  { flag: "a4_excavation_done", label: "Excavation|Precursor Ruins|挖掘場|挖掘场|挖掘營地|挖掘营地|先驅遺跡|先驱遗迹", code: "G4_10" },
  { flag: "a4_completed", label: "Ngakanu|Heart of the Tribe|納卡努|纳卡努|尼加卡努|恩加卡努|部族之心", code: "G4_11_1" },
];

// ── Act 4 完整区域路线表 (严格对齐 Localization.cs、CustomLandmarks.json 与 poe2db.tw/cn/) ──
const ACT4_ZONES = {
  "G4_town": {
    name: "金司马区 / 金斯马奇港 / Kingsmarch",
    isTown: true,
    step: "Act 4 [G4_town] 金司马区：回血/交付任务/航海前往下一座岛屿 / Kingsmarch Island Hub",
    npcs: [
      "Doryani|多里亞尼|多里亚尼",
      "Alva|艾瓦|阿爾瓦|阿尔瓦",
      "HoodedOne|HoodedMentor|Sin|黑衣幽魂|兜帽人|罪",
      "Ange|安格|安潔|安洁",
      "Makoru|馬科魯|马科鲁",
      "Dannig|丹尼格",
      "Rog|羅格|罗格",
      "Tujen|圖金|图金",
      "Gwennen|格溫妮|格温妮",
      "Kanu|卡努",
    ],
    dynamicExit: function () {
      const next = getNextIslandTarget();
      if (!next) {
        return {
          landmark: "Boat|Ship|Portal|Refuge|Oriath|船|傳送門|传送门|庇護所|庇护所|奧瑞亞|奥瑞亚",
          transition: "Boat|Ship|Portal|G5_town|P1_town|AreaTransition|船|傳送門|传送门|區域出口|区域出口",
          sailPattern: "Oriath|Refuge|Interlude|Sail|奧瑞亞|奥瑞亚|庇護所|庇护所|間章|间章|啟航|启航",
        };
      }
      return {
        landmark: "Boat|Ship|Kalguur|" + next.label,
        transition: "Boat|Ship|Kalguur|" + next.code + "|" + next.label + "|AreaTransition|區域出口|区域出口",
        sailPattern: next.label + "|Sail|Set Sail|啟航|启航|出航",
      };
    },
  },
  "G4_1": { aliasOf: "G4_1_1" },
  "G4_1_1": {
    name: "金氏岛 / 亲族之岛 / Isle of Kin",
    isTown: false,
    step: "Act 4 [G4_1_1] 金氏岛：眼盲巨兽(+2天赋) -> 火山迷窟 / Isle of Kin -> Volcanic Warrens",
    bossLandmark: "Goblin Arena|Blind Beast|Passive|眼盲巨獸|眼盲巨兽|盲獸|盲兽|地精競技場|地精竞技场|天賦點|天赋点",
    bossPattern: "BlindBeast|Goblin|Beast|Boss|眼盲巨獸|眼盲巨兽|盲獸|盲兽|地精|首領|首领",
    bonusLandmarks: [
      "Treasure map|藏寶圖|藏宝图",
      "Lesser jewellers|低階工匠石|低阶工匠石",
      "Voltaxic spire|雷電尖塔|雷电尖塔",
    ],
    interactables: ["Quest|Treasure|Map|Waypoint|任務|任务|寶藏|宝藏|地圖|地图|傳送點|传送点"],
    exitLandmark: "Volcanic Warrens|GoblinMines|火山迷窟|火山巢穴",
    exitTransition: "Volcanic|Warrens|GoblinMines|G4_1_2|AreaTransition|火山迷窟|火山巢穴|區域出口|区域出口",
  },
  "G4_1_2": {
    name: "火山迷窟 / 火山巢穴 / Volcanic Warrens",
    isTown: false,
    step: "Act 4 [G4_1_2] 火山迷窟：击杀亲族之王克鲁托格 / Kill Krutog, Lord of Kin",
    bossLandmark: "Goblin Arena1|GoblinCaveArena|Krutog|地精競技場|地精竞技场|克魯托格|克鲁托格",
    bossPattern: "Krutog|Goblin|LordOfKin|Boss|克魯托格|克鲁托格|首領|首领",
    interactables: ["Shrine|Quest|Waypoint|神龕|神龛|任務|任务|傳送點|传送点"],
    checkpointOnBoss: "a4_kin_done",
    exitLandmark: "Isle of Kin|GoblinCaveEntrance|金氏島|金氏岛|親族之島|亲族之岛",
    exitTransition: "IsleOfKin|Isle of Kin|Kingsmarch|Boat|G4_1_1|G4_town|AreaTransition|金氏島|金氏岛|親族之島|亲族之岛|區域出口|区域出口",
  },
  "G4_2": { aliasOf: "G4_2_1" },
  "G4_2_1": {
    name: "落锚湾 / 凯奇湾 / Kedge Bay",
    isTown: false,
    step: "Act 4 [G4_2_1] 落锚湾：搜寻亡者宝箱并前往旅途终点 / Kedge Bay -> Journey's End",
    questLandmark: "deadman chest|Deadman|Quest|亡者寶箱|亡者宝箱|任務|任务",
    bossLandmark: "Arena|Orb of Alchemy|競技場|竞技场|點金石|点金石",
    bossPattern: "Boss|Arena|Pirate|首領|首领|海盜|海盗",
    interactables: ["Deadman|Chest|Quest|Waypoint|亡者|寶箱|宝箱|任務|任务|傳送點|传送点"],
    exitLandmark: "Journey's end|JourneysEnd|旅途終點|旅途终点|旅程終點|旅程终点|旅程之末",
    exitTransition: "Journey|JourneysEnd|G4_2_2|AreaTransition|旅途終點|旅途终点|旅程終點|旅程终点|區域出口|区域出口",
  },
  "G4_2_2": {
    name: "旅途终点 / 旅程终点 / Journey's End",
    isTown: false,
    step: "Act 4 [G4_2_2] 旅途终点：击杀哈特林船长 / Kill Captain Hartlin",
    bossLandmark: "Captain Hartlin|Hartlin|BossArena|哈特林船長|哈特林船长|哈特林|首領|首领",
    bossPattern: "Hartlin|Captain|Boss|哈特林|船長|船长|首領|首领",
    interactables: ["Quest|Chest|Waypoint|任務|任务|寶箱|宝箱|傳送點|传送点"],
    checkpointOnBoss: "a4_kedge_done",
    exitLandmark: "Kedge Bay|落錨灣|落锚湾|凱奇灣|凯奇湾",
    exitTransition: "Kedge|Kingsmarch|Boat|G4_2_1|G4_town|AreaTransition|落錨灣|落锚湾|凱奇灣|凯奇湾|區域出口|区域出口",
  },
  "G4_3": { aliasOf: "G4_3_1" },
  "G4_3_1": {
    name: "瓦卡帕努岛 / Whakapanu Island",
    isTown: false,
    step: "Act 4 [G4_3_1] 瓦卡帕努岛：击杀巨鲨并前往冥曲洞窟 / Whakapanu -> Singing Caverns",
    bossLandmark: "Boss - Shark|Shark_Arena|Shark|巨鯊|巨鲨|大白鯊|大白鲨",
    bossPattern: "Shark|GreatWhite|Boss|巨鯊|巨鲨|大白鯊|大白鲨|首領|首领",
    interactables: ["Waypoint|傳送點|传送点"],
    exitLandmark: "Singing Caverns|CrabCave|Cove|冥曲洞窟|吟謠洞窟|吟谣洞窟|吟唱洞窟",
    exitTransition: "Singing|Caverns|Cove|G4_3_2|AreaTransition|冥曲洞窟|吟謠洞窟|吟谣洞窟|吟唱洞窟|區域出口|区域出口",
  },
  "G4_3_2": {
    name: "冥曲洞窟 / 吟唱洞窟 / Singing Caverns",
    isTown: false,
    step: "Act 4 [G4_3_2] 冥曲洞窟：收集嗡鸣珍珠并击杀海妖迪亚莫拉 / Humming Pearl & Siren",
    questLandmark: "Humming Pearl|CoveTreasure|Pearl|嗡鳴珍珠|嗡鸣珍珠|珍珠",
    bossLandmark: "Boss - Siren|SirenDonut|Siren|Diamora|海妖|迪亞莫拉|迪亚莫拉",
    bossPattern: "Siren|Diamora|Boss|海妖|迪亞莫拉|迪亚莫拉|首領|首领",
    interactables: ["Pearl|Humming|CoveTreasure|Quest|Waypoint|珍珠|任務|任务|傳送點|传送点"],
    checkpointOnBoss: "a4_whakapanu_done",
    exitLandmark: "Whakapanu Island|SirenCoveEntrance|瓦卡帕努島|瓦卡帕努岛",
    exitTransition: "Whakapanu|Kingsmarch|Boat|G4_3_1|G4_town|AreaTransition|瓦卡帕努島|瓦卡帕努岛|區域出口|区域出口",
  },
  "G4_4": { aliasOf: "G4_4_2" },
  "G4_4_1": {
    name: "悉妮蔻拉之眼 / 希妮科拉之眼 / Eye of Hinekora",
    isTown: false,
    step: "Act 4 [G4_4_1] 悉妮蔻拉之眼：完成致敬试炼并前往亡者之厅 / Eye of Hinekora -> Halls of the Dead",
    questLandmark: "Pay respects|SudokuArena|致敬|試煉|试炼",
    interactables: ["Respects|Altar|Navali|Hinekora|Quest|Waypoint|致敬|祭壇|祭坛|悉妮蔻拉|希妮科拉|任務|任务|傳送點|传送点"],
    exitLandmark: "Hall of the dead|Halls of the Dead|Sinkhole|亡者之廳|亡者之厅|亡者之境",
    exitTransition: "HallsOfTheDead|Hall|Dead|G4_4_2|AreaTransition|亡者之廳|亡者之厅|亡者之境|區域出口|区域出口",
  },
  "G4_4_2": {
    name: "亡者之厅 / 亡者之境 / Halls of the Dead",
    isTown: false,
    step: "Act 4 [G4_4_2] 亡者之厅：完成三试炼并击杀白阎魔 / 3 Tests & Boss Yama",
    questLandmark: "3 Test Areas|Hinekora_Door|Test|試煉|试炼",
    bossLandmark: "Boss - Yama|YamaArena|Yama|閻魔|阎魔",
    bossPattern: "Yama|Boss|閻魔|阎魔|首領|首领",
    interactables: ["Test|Tawhoa|Tasalio|Ngamahu|Hinekora|Altar|Door|Waypoint|試煉|试炼|祭壇|祭坛|門|门|傳送點|传送点"],
    checkpointOnBoss: "a4_hinekora_done",
    exitLandmark: "Eye of Hinekora|Kingsmarch|Boat|悉妮蔻拉之眼|希妮科拉之眼|金司馬奇|金司马区|金斯馬奇|金斯马奇",
    exitTransition: "Hinekora|Kingsmarch|Boat|G4_4_1|G4_town|AreaTransition|區域出口|区域出口",
  },
  "G4_7": {
    name: "百舌岛 / 伯劳之岛 / Shrike Island",
    isTown: false,
    step: "Act 4 [G4_7] 百舌岛：拾取地图碎片并击杀天空灾厄 / Map Piece & Shrike Arena",
    questLandmark: "Map piece|Birdnest|地圖碎片|地图碎片|鳥巢|鸟巢",
    bossLandmark: "Arena|ShrikeIslandArena|Shrike|競技場|竞技场|百舌|伯勞|伯劳",
    bossPattern: "Shrike|Scourge|Bird|Boss|百舌|伯勞|伯劳|天空災厄|天空灾厄|首領|首领",
    interactables: ["Birdnest|Nest|Map|Quest|Waypoint|鳥巢|鸟巢|地圖|地图|任務|任务|傳送點|传送点"],
    checkpointOnBoss: "a4_shrike_done",
    exitLandmark: "Kingsmarch|Boat|Ship|金司馬奇|金司马区|金斯馬奇|金斯马奇|船",
    exitTransition: "Kingsmarch|Boat|Ship|G4_town|AreaTransition|金司馬奇|金司马区|金斯馬奇|金斯马奇|船|區域出口|区域出口",
  },
  "G4_5": { aliasOf: "G4_5_1" },
  "G4_5_1": {
    name: "废弃监牢 / 被弃监狱 / Abandoned Prison",
    isTown: false,
    step: "Act 4 [G4_5_1] 废弃监牢：教堂药剂增益并下楼前往单独禁闭室 / Abandoned Prison -> Solitary Confinement",
    questLandmark: "Flask buff|Chapel|Armoury|藥劑|药剂|教堂|軍械庫|军械库",
    interactables: ["Key|Chapel|Justice|Altar|Quest|Waypoint|鑰匙|钥匙|教堂|正義|正义|祭壇|祭坛|任務|任务|傳送點|传送点"],
    exitLandmark: "Dungeon entrance down|Solitary Confinement|LowerPrison|向下|單獨禁閉室|单独禁闭室|孤寂拘留所",
    exitTransition: "Solitary|LowerPrison|Prison|Down|G4_5_2|AreaTransition|單獨禁閉室|单独禁闭室|孤寂拘留所|區域出口|区域出口",
  },
  "G4_5_2": {
    name: "单独禁闭室 / 孤寂拘留所 / Solitary Confinement",
    isTown: false,
    step: "Act 4 [G4_5_2] 单独禁闭室：典狱长办公室并击杀囚犯首领 / Kill The Prisoner",
    questLandmark: "Warden office|Chapel|典獄長|典狱长|教堂",
    bossLandmark: "Boss|Maximumprison|Prisoner|首領|首领|囚犯",
    bossPattern: "Prisoner|Warden|Boss|囚犯|典獄長|典狱长|首領|首领",
    interactables: ["Warden|Key|Chapel|Lever|Quest|Waypoint|典獄長|典狱长|鑰匙|钥匙|教堂|拉桿|拉杆|任務|任务|傳送點|传送点"],
    checkpointOnBoss: "a4_prison_done",
    exitLandmark: "Abandoned Prison|Kingsmarch|Boat|廢棄監牢|废弃监牢|被棄監獄|被弃监狱|金司馬奇|金司马区|金斯馬奇|金斯马奇",
    exitTransition: "Abandoned|Prison|Kingsmarch|Boat|G4_5_1|G4_town|AreaTransition|廢棄監牢|废弃监牢|被棄監獄|被弃监狱|區域出口|区域出口",
  },
  "G4_6": {
    name: "阿拉斯塔 / Arastas",
    isTown: false,
    step: "Act 4 [G4_6] 阿拉斯塔：敲钟领奖并击杀救世主之手托维安 -> 挖掘场 / Arastas -> Excavation",
    questLandmark: "Bell|Lighthouse|Overlook|鐘|钟",
    bossLandmark: "Boss|Torvian|Tovian|TwilightArena|Arena|托維安|托维安|救世主之手|首領|首领|競技場|竞技场",
    bossPattern: "Torvian|Tovian|Saviour|Savior|Boss|托維安|托维安|救世主之手|首領|首领",
    interactables: ["Bell|Quest|Waypoint|鐘|钟|任務|任务|傳送點|传送点"],
    checkpointOnBoss: "a4_arastas_done",
    exitLandmark: "Excavation|DigSite|Precursor|挖掘場|挖掘场|挖掘營地|挖掘营地|先驅遺跡|先驱遗迹",
    exitTransition: "Excavation|DigSite|Precursor|G4_9|G4_10|AreaTransition|挖掘場|挖掘场|挖掘營地|挖掘营地|先驅遺跡|先驱遗迹|區域出口|区域出口",
  },
  "G4_8": { aliasOf: "G4_6" },
  "G4_8b": { aliasOf: "G4_6" },
  "G4_9": {
    name: "挖掘场 / 挖掘营地 / The Excavation",
    isTown: false,
    step: "Act 4 [G4_9] 挖掘场：推进至先驱遗迹首领 / The Excavation -> Precursor Ruins",
    questLandmark: "Chest|DigSite|Precursor|寶箱|宝箱|先驅|先驱",
    bossLandmark: "Boss|BossArena_Forge|Benedictus|本尼迪克圖斯|本尼迪克图斯|烏托邦首席使徒|乌托邦首席使徒|首領|首领",
    bossPattern: "Benedictus|Herald|Apostle|Boss|本尼迪克圖斯|本尼迪克图斯|烏托邦首席使徒|乌托邦首席使徒|首領|首领",
    interactables: ["Chest|Quest|Waypoint|寶箱|宝箱|任務|任务|傳送點|传送点"],
    checkpointOnBoss: "a4_excavation_done",
    exitLandmark: "Precursor Ruins|Ngakanu|Kingsmarch|先驅遺跡|先驱遗迹|納卡努|纳卡努|恩加卡努|金司馬奇|金司马区",
    exitTransition: "Precursor|Ngakanu|Kingsmarch|Boat|G4_10|G4_11|G4_town|AreaTransition|先驅遺跡|先驱遗迹|納卡努|纳卡努|恩加卡努|區域出口|区域出口",
  },
  "G4_10": {
    name: "先驱遗迹 / Precursor Ruins",
    isTown: false,
    step: "Act 4 [G4_10] 先驱遗迹：击杀乌托邦首席使徒本尼迪克图斯 / Kill Benedictus",
    questLandmark: "Chest|Uncovered_Precursor|寶箱|宝箱|先驅|先驱",
    bossLandmark: "Boss|BossArena_Forge|Benedictus|本尼迪克圖斯|本尼迪克图斯|烏托邦首席使徒|乌托邦首席使徒|首領|首领",
    bossPattern: "Benedictus|Herald|Apostle|Forge|Boss|本尼迪克圖斯|本尼迪克图斯|烏托邦首席使徒|乌托邦首席使徒|首領|首领",
    interactables: ["Chest|Quest|Waypoint|寶箱|宝箱|任務|任务|傳送點|传送点"],
    checkpointOnBoss: "a4_excavation_done",
    exitLandmark: "Ngakanu|Kingsmarch|Boat|納卡努|纳卡努|恩加卡努|金司馬奇|金司马区|金斯馬奇|金斯马奇",
    exitTransition: "Ngakanu|Kingsmarch|Boat|G4_11|G4_town|AreaTransition|納卡努|纳卡努|恩加卡努|金司馬奇|金司马区|區域出口|区域出口",
  },
  "G4_11": { aliasOf: "G4_11_1" },
  "G4_11_1": {
    name: "纳卡努 / 恩加卡努 / Ngakanu",
    isTown: false,
    step: "Act 4 [G4_11_1] 纳卡努：穿行部族营地前往部族之心 / Ngakanu -> Heart of the Tribe",
    bonusLandmarks: ["Medicine lady|藥師|药师"],
    interactables: ["Medicine|Quest|Waypoint|藥師|药师|任務|任务|傳送點|传送点"],
    exitLandmark: "Heart of the Tribe|NgakanuToBloodFever|BloodFever|部族之心",
    exitTransition: "HeartOfTheTribe|Heart|Tribe|BloodFever|G4_11_2|AreaTransition|部族之心|區域出口|区域出口",
  },
  "G4_11_1b": { aliasOf: "G4_11_1" },
  "G4_11_2": {
    name: "部族之心 / Heart of the Tribe",
    isTown: false,
    isFinalBossZone: true,
    step: "Act 4 [G4_11_2] 部族之心：最终首领战 图克哈玛酋长塔瓦凯 / Final Boss Tavakai",
    bossLandmark: "Boss|ArenaCombined|Tavakai|首領|首领|塔瓦凱|塔瓦凯|圖克哈瑪酋長|图克哈玛酋长",
    bossPattern: "Tavakai|Chieftain|Tukohama|BloodFever|Boss|塔瓦凱|塔瓦凯|圖克哈瑪酋長|图克哈玛酋长|酋長|酋长|首領|首领",
    bonusLandmarks: ["Rare chests|稀有寶箱|稀有宝箱"],
    interactables: [
      "HoodedOne|Doryani|Sin|Alva|Kanu|黑衣幽魂|兜帽人|多里亞尼|多里亚尼|罪|艾瓦|阿爾瓦|阿尔瓦|卡努",
      "Waypoint|傳送點|传送点",
    ],
    checkpointOnBoss: "a4_completed",
    exitLandmark: "Kingsmarch|Portal|Oriath|Refuge|金司馬奇|金司马区|金斯馬奇|金斯马奇|傳送門|传送门|奧瑞亞|奥瑞亚|庇護所|庇护所",
    exitTransition: "Kingsmarch|Portal|G4_town|G5_town|P1_town|AreaTransition|金司馬奇|金司马区|金斯馬奇|金斯马奇|傳送門|传送门|區域出口|区域出口",
  },
};

// ── Jint 4 兼容辅助函数 (使用长度属性检测 CLR 集合) ──
function isList(v) {
  return v != null && typeof v.length === "number";
}

function getFlag(key) {
  return !!script.get(key, false);
}

function setFlag(key, val) {
  script.set(key, val === undefined ? true : val);
}

function normalizeAreaCode(rawCode) {
  if (!rawCode || typeof rawCode !== "string") return "";
  const trimmed = rawCode.trim();
  if (trimmed.length > 2 && (trimmed.slice(0, 2) === "C_" || trimmed.slice(0, 2) === "c_")) {
    return trimmed.slice(2);
  }
  return trimmed;
}

function isCruelArea(rawCode) {
  return typeof rawCode === "string" && rawCode.length > 2 && (rawCode.slice(0, 2) === "C_" || rawCode.slice(0, 2) === "c_");
}

function getNextIslandTarget() {
  for (let i = 0; i < ISLAND_SAIL_ORDER.length; i++) {
    if (!getFlag(ISLAND_SAIL_ORDER[i].flag)) return ISLAND_SAIL_ORDER[i];
  }
  return null;
}

function resolveZonePlan(normArea) {
  const entry = ACT4_ZONES[normArea];
  if (!entry) return null;
  if (entry.aliasOf && ACT4_ZONES[entry.aliasOf]) return ACT4_ZONES[entry.aliasOf];
  return entry;
}

function matchesAnyToken(text, pattern) {
  if (!text || !pattern) return false;
  const lower = String(text).toLowerCase();
  const parts = String(pattern).split("|");
  for (let i = 0; i < parts.length; i++) {
    const seg = parts[i].trim().toLowerCase();
    if (seg.length > 0 && lower.indexOf(seg) >= 0) return true;
  }
  return false;
}

function markEntityDone(areaHash, entity) {
  if (!entity) return;
  setFlag("a4_used:" + areaHash + ":" + entity.id, true);
}

function isEntityDone(areaHash, entity) {
  if (!entity) return true;
  return getFlag("a4_used:" + areaHash + ":" + entity.id);
}

// ── 通用 NPC / 航海对话推进器 ──
function handleOpenDialog(label, preferredPattern) {
  if (!ui.isDialogOpen()) return false;
  const title = ui.dialogTitle();
  log("[Act4][Dialog] 打开对话 / Dialog open: " + (title || label || "NPC"));

  for (let step = 0; step < 6; step++) {
    if (!isRunning() || !ui.isDialogOpen()) break;
    const opts = ui.dialogOptions();
    if (!isList(opts) || opts.length === 0) {
      ui.closeDialog(false, 120);
      break;
    }

    let pickedIndex = -1;
    // 1) 优先匹配指定目标岛屿 / 航海选项
    if (preferredPattern) {
      for (let i = 0; i < opts.length; i++) {
        const o = opts[i];
        if (!o || !o.visible) continue;
        if (matchesAnyToken(o.text, preferredPattern)) {
          pickedIndex = o.index;
          break;
        }
      }
    }
    // 2) 其次匹配任务/奖励/继续选项
    if (pickedIndex < 0) {
      for (let i = 0; i < opts.length; i++) {
        const o = opts[i];
        if (!o || !o.visible) continue;
        if (matchesAnyToken(o.text, PATTERNS.dialogSkip)) continue;
        if (matchesAnyToken(o.text, PATTERNS.dialogGoodbye)) continue;
        if (matchesAnyToken(o.text, PATTERNS.dialogQuest)) {
          pickedIndex = o.index;
          break;
        }
      }
    }
    // 3) 兜底选择首个非商店/非再见选项
    if (pickedIndex < 0) {
      for (let i = 0; i < opts.length; i++) {
        const o = opts[i];
        if (!o || !o.visible) continue;
        if (matchesAnyToken(o.text, PATTERNS.dialogSkip)) continue;
        if (matchesAnyToken(o.text, PATTERNS.dialogGoodbye)) continue;
        pickedIndex = o.index;
        break;
      }
    }

    if (pickedIndex >= 0) {
      const sel = ui.selectDialog(pickedIndex, 180);
      log("[Act4][Dialog] 选择选项 / Select: " + (sel && sel.option ? sel.option.text : pickedIndex));
      if (script.isDryRun()) break;
      continue;
    }

    const bye = ui.selectDialog(PATTERNS.dialogGoodbye, 150);
    if (!bye || !bye.ok) ui.closeDialog(false, 150);
    break;
  }

  if (ui.isDialogOpen() && !script.isDryRun()) {
    ui.closeDialog(true, 120);
  }
  return true;
}

// ── 清理周围怪物 ──
function clearNearbyMonsters(areaLabel) {
  const monsters = world.findMonsters(CONFIG.combatRadius);
  if (!isList(monsters) || monsters.length === 0) return false;
  script.setStep("[" + areaLabel + "] 清理周围怪物 (" + monsters.length + ") / Clearing monsters");
  combat.clearNearby({
    radius: CONFIG.combatRadius,
    skills: CONFIG.skills,
    kiteHpPct: CONFIG.kiteHpPct,
    timeoutMs: script.isDryRun() ? 1500 : 10000,
  });
  return true;
}

// ── 首领战斗处理 (兼容休眠无敌阶段与多阶段转换) ──
function engageVisibleBoss(areaLabel, areaHash, plan) {
  const bosses = world.findBosses(CONFIG.bossSearchRadius);
  if (!isList(bosses) || bosses.length === 0) return { acted: false, killed: false };

  let targetBoss = bosses[0];
  if (plan && plan.bossPattern) {
    for (let i = 0; i < bosses.length; i++) {
      const b = bosses[i];
      if (matchesAnyToken(b.metadata, plan.bossPattern) || matchesAnyToken(b.shortName, plan.bossPattern)) {
        targetBoss = b;
        break;
      }
    }
  }

  script.setStep("[" + areaLabel + "] 迎战首领 / Boss: " + targetBoss.shortName + " (" + targetBoss.hpPct + "%)");
  log("[Act4][Boss] 发现首领 / Found boss: " + targetBoss.shortName + " dist=" + targetBoss.dist + " targetable=" + targetBoss.targetable);

  if (!targetBoss.targetable || targetBoss.dist > CONFIG.combatRadius) {
    nav.moveTo(targetBoss.x, targetBoss.y, {
      arriveDist: 22,
      moveKey: CONFIG.moveKey,
      combatRadius: 32,
      skills: CONFIG.skills,
      timeoutMs: script.isDryRun() ? 1500 : 12000,
      label: targetBoss.shortName,
    });
    if (!targetBoss.targetable && !script.isDryRun()) {
      waitUntil(function () {
        const cur = world.findBosses(CONFIG.bossSearchRadius);
        return isList(cur) && cur.length > 0 && cur[0].targetable;
      }, 3000, 100);
    }
  }

  if (typeof combat.fightBoss === "function") {
    const br = combat.fightBoss(targetBoss, { timeoutMs: script.isDryRun() ? 1500 : 25000 });
    if (br && (br.defeated || br.reason === "player_died") && typeof build !== "undefined" && typeof build.analyzeCombatAndGear === "function") {
      const gd = build.analyzeCombatAndGear(targetBoss.metadata);
      if (gd && gd.recommendationsZh && gd.recommendationsZh.length > 0) log("[GEAR-DIAG] " + gd.recommendationsZh.join(" | "));
    }
  } else {
    combat.clearNearby({ radius: Math.max(CONFIG.combatRadius, 65), skills: CONFIG.skills, kiteHpPct: CONFIG.kiteHpPct, timeoutMs: script.isDryRun() ? 1500 : 18000 });
  }
  if (typeof loot !== "undefined" && typeof loot.pickupNearby === "function") {
    loot.pickupNearby({ maxDist: 55, maxItems: 8, dangerRadius: 24 });
  }

  if (game.areaHash() !== areaHash) return { acted: true, killed: false };

  const remaining = world.findBosses(CONFIG.bossSearchRadius);
  let stillAlive = false;
  if (isList(remaining)) {
    for (let i = 0; i < remaining.length; i++) {
      if (remaining[i].id === targetBoss.id) {
        stillAlive = true;
        break;
      }
    }
  }

  if (!stillAlive && !script.isDryRun()) {
    log("[Act4][Boss] 首领已击败 / Boss defeated: " + targetBoss.shortName);
    if (plan && plan.checkpointOnBoss) {
      setFlag(plan.checkpointOnBoss, true);
      log("[Act4][Checkpoint] 记录进度 / Saved: " + plan.checkpointOnBoss + "=true");
    }
    return { acted: true, killed: true };
  }

  return { acted: true, killed: false };
}

// ── 金斯马奇港城镇与航海调度 (G4_town) ──
function handleTownTick(normArea, areaHash, plan) {
  const exitCfg = plan.dynamicExit ? plan.dynamicExit() : null;
  const sailPat = exitCfg ? exitCfg.sailPattern : null;

  if (ui.isDialogOpen()) {
    handleOpenDialog("Kingsmarch NPC", sailPat);
    return true;
  }

  // 1) 状态不满时使用治疗之井
  if (player.hpPct() < CONFIG.healWellThresholdPct || player.manaPct() < CONFIG.healWellThresholdPct) {
    const well = world.findNearest({ pattern: PATTERNS.healingWell, targetable: true });
    if (well && !isEntityDone(areaHash, well)) {
      script.setStep("[G4_town] 前往治疗之井回复 / Healing Well");
      const r = nav.interact({ pattern: PATTERNS.healingWell, targetable: true }, {
        arriveDist: CONFIG.interactDist,
        expectZoneChange: false,
        moveKey: CONFIG.moveKey,
        timeoutMs: script.isDryRun() ? 1500 : 10000,
      });
      if (r && r.ok) markEntityDone(areaHash, well);
      return true;
    }
  }

  // 2) 与有任务标记的港内 NPC 交接
  const questNpcs = world.findQuestNpcs();
  if (isList(questNpcs) && questNpcs.length > 0) {
    for (let i = 0; i < questNpcs.length; i++) {
      const npc = questNpcs[i];
      if (!npc || !npc.targetable || isEntityDone(areaHash, npc)) continue;
      script.setStep("[G4_town] 任务 NPC 交接 / Quest NPC: " + npc.shortName);
      log("[Act4][Town] 交互任务 NPC / Talking to Quest NPC: " + npc.shortName);
      const res = nav.interact({ category: "Npc", targetable: true, pattern: npc.shortName }, {
        arriveDist: CONFIG.interactDist,
        expectZoneChange: false,
        moveKey: CONFIG.moveKey,
        timeoutMs: script.isDryRun() ? 1500 : 12000,
      });
      if (res && res.ok) {
        markEntityDone(areaHash, npc);
        if (!script.isDryRun()) {
          waitUntil(function () { return ui.isDialogOpen(); }, 1500, 80);
          handleOpenDialog(npc.shortName, sailPat);
        }
      }
      return true;
    }
  }

  if (getFlag("a4_completed")) {
    log("[Act4] ACT4_CAMPAIGN_COMPLETE (金斯马奇港第四章全流程完成 / Act 4 Complete in Kingsmarch)");
    return false;
  }

  // 3) 优先尝试直接通过港内船只/传送门切图
  if (tryZoneExit(normArea, areaHash, plan, exitCfg)) return true;

  // 4) 若未发现直接出口实体，找航海 NPC (安格/安洁/马科鲁) 对话启航
  const sailors = world.findNpcs("Ange|Makoru|Boat|Ship|安格|安潔|安洁|馬科魯|马科鲁|船");
  if (isList(sailors) && sailors.length > 0) {
    for (let i = 0; i < sailors.length; i++) {
      const sNpc = sailors[i];
      if (!sNpc || !sNpc.targetable || isEntityDone(areaHash, sNpc)) continue;
      script.setStep("[G4_town] 对话启航 / Sailing via: " + sNpc.shortName);
      const r = nav.interact({ category: "Npc", targetable: true, pattern: sNpc.shortName }, {
        arriveDist: CONFIG.interactDist,
        expectZoneChange: false,
        moveKey: CONFIG.moveKey,
        timeoutMs: script.isDryRun() ? 1500 : 12000,
      });
      if (r && r.ok) {
        markEntityDone(areaHash, sNpc);
        if (!script.isDryRun()) {
          waitUntil(function () { return ui.isDialogOpen(); }, 1500, 80);
          handleOpenDialog(sNpc.shortName, sailPat);
        }
      }
      return true;
    }
  }

  return false;
}

// ── 场景任务物件 / 珍珠 / 亡者宝箱 / 鸟巢地图 / 钟 / 教堂 / 试炼交互 ──
function tryZoneInteractables(normArea, areaHash, plan) {
  if (!plan || !isList(plan.interactables)) return false;

  for (let i = 0; i < plan.interactables.length; i++) {
    const pat = plan.interactables[i];
    const candidates = world.entities({ pattern: pat, targetable: true });
    if (!isList(candidates) || candidates.length === 0) continue;

    for (let j = 0; j < candidates.length; j++) {
      const ent = candidates[j];
      if (!ent || ent.opened || ent.iconComplete || isEntityDone(areaHash, ent)) continue;
      if (ent.category === "Monster" && ent.alive && !ent.friendly) continue;
      if (ent.category === "Transition") continue;

      script.setStep("[" + normArea + "] 交互任务物件 / Interact: " + ent.shortName);
      log("[Act4][Interact] 交互 / Interacting: " + ent.shortName + " dist=" + ent.dist);
      const res = nav.interact({ pattern: ent.shortName, targetable: true }, {
        arriveDist: CONFIG.interactDist,
        expectZoneChange: false,
        moveKey: CONFIG.moveKey,
        combatRadius: CONFIG.combatRadius,
        timeoutMs: script.isDryRun() ? 1500 : 12000,
      });
      if (res && res.ok) {
        markEntityDone(areaHash, ent);
        if (ui.isDialogOpen()) handleOpenDialog(ent.shortName, null);
      }
      return true;
    }
  }

  // 若附近有未开启的 POI 宝箱，也一并开启
  const chests = world.findChests(true);
  if (isList(chests) && chests.length > 0) {
    for (let i = 0; i < chests.length; i++) {
      const c = chests[i];
      if (!c || !c.poi || !c.targetable || c.locked || isEntityDone(areaHash, c)) continue;
      script.setStep("[" + normArea + "] 开启关键宝箱 / Open POI Chest: " + c.shortName);
      const r = nav.interact({ category: "Chest", pattern: c.shortName, opened: false }, {
        arriveDist: CONFIG.interactDist,
        expectZoneChange: false,
        moveKey: CONFIG.moveKey,
        combatRadius: CONFIG.combatRadius,
        timeoutMs: script.isDryRun() ? 1500 : 10000,
      });
      if (r && r.ok) markEntityDone(areaHash, c);
      return true;
    }
  }

  return false;
}

// ── 寻找并穿越区域出口 / 船只 ──
function tryZoneExit(normArea, areaHash, plan, exitCfg) {
  const transPat = (exitCfg && exitCfg.transition) ? exitCfg.transition : PATTERNS.transition;
  const lmPat = (exitCfg && exitCfg.landmark) ? exitCfg.landmark : null;

  const matchedTrans = world.findTransitions(transPat);
  if (isList(matchedTrans) && matchedTrans.length > 0) {
    const t = matchedTrans[0];
    script.setStep("[" + normArea + "] 前往区域出口 / Transition: " + t.shortName);
    log("[Act4][Exit] 切图目标 / Transition: " + t.shortName + " dist=" + t.dist);
    nav.interact({ category: "Transition", pattern: t.shortName }, {
      arriveDist: CONFIG.interactDist,
      expectZoneChange: true,
      moveKey: CONFIG.moveKey,
      combatRadius: plan && plan.isTown ? 0 : CONFIG.combatRadius,
      timeoutMs: script.isDryRun() ? 1500 : 15000,
    });
    return true;
  }

  if (lmPat) {
    const lm = world.nearestLandmark(lmPat);
    if (lm && lm.dist > CONFIG.landmarkArriveDist) {
      script.setStep("[" + normArea + "] 前往出口地标 / Landmark: " + lm.name);
      log("[Act4][Nav] 移动至出口地标 / Moving to exit landmark: " + lm.name + " (" + lm.x + "," + lm.y + ") dist=" + lm.dist);
      nav.moveTo(lm.x, lm.y, {
        arriveDist: CONFIG.landmarkArriveDist,
        moveKey: CONFIG.moveKey,
        combatRadius: plan && plan.isTown ? 0 : CONFIG.combatRadius,
        skills: CONFIG.skills,
        timeoutMs: script.isDryRun() ? 1500 : 15000,
        label: lm.name,
      });
      return true;
    }
  }

  const allTrans = world.findTransitions();
  if (isList(allTrans) && allTrans.length > 0) {
    const t = allTrans[0];
    script.setStep("[" + normArea + "] 交互出口 / Fallback Transition: " + t.shortName);
    nav.interact({ category: "Transition", pattern: t.shortName }, {
      arriveDist: CONFIG.interactDist,
      expectZoneChange: true,
      moveKey: CONFIG.moveKey,
      combatRadius: plan && plan.isTown ? 0 : CONFIG.combatRadius,
      timeoutMs: script.isDryRun() ? 1500 : 15000,
    });
    return true;
  }

  return false;
}

// ── 野外岛屿战斗区域单轮决策 ──
function handleCombatZoneTick(normArea, areaHash, plan) {
  if (ui.isDialogOpen()) {
    handleOpenDialog(normArea, null);
    return true;
  }

  // 1) 清怪
  if (clearNearbyMonsters(normArea)) return true;

  // 2) 首领击杀
  const bossRes = engageVisibleBoss(normArea, areaHash, plan);
  if (bossRes.acted) {
    if (bossRes.killed && plan && plan.isFinalBossZone) {
      log("[Act4] ACT4_CAMPAIGN_COMPLETE (酋长塔瓦凯已击败 / Tavakai defeated in Heart of the Tribe)");
    }
    return true;
  }

  // 3) 交互任务物件 / 宝箱 / 机关 / 传送点
  if (tryZoneInteractables(normArea, areaHash, plan)) return true;

  // 4) 前往未探索的任务地标或首领地标
  const bossFlagDone = plan && plan.checkpointOnBoss && getFlag(plan.checkpointOnBoss);
  if (plan && plan.questLandmark) {
    const qLm = world.nearestLandmark(plan.questLandmark);
    if (qLm && qLm.dist > CONFIG.landmarkArriveDist && !getFlag("a4_lm_visited:" + areaHash + ":" + qLm.name)) {
      script.setStep("[" + normArea + "] 前往任务地标 / Quest Landmark: " + qLm.name);
      log("[Act4][Nav] 移动至任务地标 / Moving to quest landmark: " + qLm.name + " dist=" + qLm.dist);
      const mv = nav.moveTo(qLm.x, qLm.y, {
        arriveDist: CONFIG.landmarkArriveDist,
        moveKey: CONFIG.moveKey,
        combatRadius: CONFIG.combatRadius,
        skills: CONFIG.skills,
        timeoutMs: script.isDryRun() ? 1500 : 15000,
        label: qLm.name,
      });
      if (mv && mv.arrived) setFlag("a4_lm_visited:" + areaHash + ":" + qLm.name, true);
      return true;
    }
  }

  if (plan && plan.bossLandmark && !bossFlagDone) {
    const bLm = world.nearestLandmark(plan.bossLandmark);
    if (bLm && bLm.dist > CONFIG.landmarkArriveDist && !getFlag("a4_lm_visited:" + areaHash + ":" + bLm.name)) {
      script.setStep("[" + normArea + "] 前往首领地标 / Boss Landmark: " + bLm.name);
      log("[Act4][Nav] 移动至首领地标 / Moving to boss landmark: " + bLm.name + " dist=" + bLm.dist);
      const mv = nav.moveTo(bLm.x, bLm.y, {
        arriveDist: CONFIG.landmarkArriveDist,
        moveKey: CONFIG.moveKey,
        combatRadius: CONFIG.combatRadius,
        skills: CONFIG.skills,
        timeoutMs: script.isDryRun() ? 1500 : 15000,
        label: bLm.name,
      });
      if (mv && mv.arrived) setFlag("a4_lm_visited:" + areaHash + ":" + bLm.name, true);
      return true;
    }
  }

  if (plan && plan.isFinalBossZone && getFlag("a4_completed")) {
    return false;
  }

  // 5) 寻找并前往出口
  const exitCfg = (plan && plan.dynamicExit)
    ? plan.dynamicExit()
    : { landmark: plan ? plan.exitLandmark : null, transition: plan ? plan.exitTransition : PATTERNS.transition };
  if (tryZoneExit(normArea, areaHash, plan, exitCfg)) return true;

  // 6) 探索未知前沿区域
  script.setStep("[" + normArea + "] 探索未知岛屿区域 / Exploring island frontier");
  const exp = nav.exploreNext({
    moveKey: CONFIG.moveKey,
    label: "探索 " + normArea,
  });
  if (exp && exp.moved) return true;

  return false;
}

// ── 主状态机循环 ──
function runAct4Campaign() {
  combat.setAutoRules(true);
  const dryRun = script.isDryRun();
  const customMaxTicks = Number(script.get("max_ticks", 0)) || 0;
  const maxTicks = customMaxTicks > 0 ? customMaxTicks : (dryRun ? CONFIG.dryRunMaxTicks : CONFIG.liveMaxTicks);

  log("==========================================");
  log("[Act4] PoE2 第四章全流程脚本启动 / Act 4 Campaign Started (dryRun=" + dryRun + ", maxTicks=" + maxTicks + ")");
  log("==========================================");

  let idleTicks = 0;
  let lastAreaHash = 0;
  let sameHashStagnantTicks = 0;
  let lastPlayerX = -9999;
  let lastPlayerY = -9999;
  let enteredAct4 = false;

  for (let tick = 0; tick < maxTicks && isRunning(); tick++) {
    if (!game.inGame()) {
      script.setStep("[Act4] 等待进入游戏地图 / Waiting for in-game...");
      if (!game.waitInGame(dryRun ? 100 : 8000)) {
        log("[Act4] 未进入游戏地图，安全结束 / Not in-game, exiting cleanly.");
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

    const rawArea = game.areaCode();
    const normArea = normalizeAreaCode(rawArea);
    const cruel = isCruelArea(rawArea);
    const areaHash = game.areaHash();
    const pos = player.grid();

    if (areaHash !== lastAreaHash) {
      lastAreaHash = areaHash;
      sameHashStagnantTicks = 0;
      idleTicks = 0;
      script.set("a4_last_area", rawArea);
      const activeQ = quest.active();
      const qCount = isList(activeQ) ? activeQ.length : 0;
      log("[Act4][Zone] 进入区域 / Entered: " + rawArea + " (norm=" + normArea + (cruel ? ", Cruel" : "") + ", Lv" + game.areaLevel() + ", quests=" + qCount + ")");
    } else if (Math.abs(pos.x - lastPlayerX) < 1.5 && Math.abs(pos.y - lastPlayerY) < 1.5) {
      sameHashStagnantTicks++;
    } else {
      sameHashStagnantTicks = 0;
    }
    lastPlayerX = pos.x;
    lastPlayerY = pos.y;

    const plan = resolveZonePlan(normArea);
    if (plan) {
      enteredAct4 = true;
      script.setStep(plan.step);
      const acted = plan.isTown
        ? handleTownTick(normArea, areaHash, plan)
        : handleCombatZoneTick(normArea, areaHash, plan);

      if (acted) {
        idleTicks = 0;
      } else {
        idleTicks++;
      }

      if (getFlag("a4_completed") && (plan.isFinalBossZone || plan.isTown) && !acted) {
        log("[Act4] 第四章主线已完成 / Act 4 Campaign Completed!");
        break;
      }
    } else {
      // 已切入第五章 (G5_*)、间章 (P1_*) 或终局 (G_Endgame_Town) 则结束第四章
      if (enteredAct4 && (normArea.indexOf("G5_") === 0 || normArea.indexOf("P1_") === 0 || normArea.indexOf("P2_") === 0 || normArea.indexOf("P3_") === 0 || normArea.indexOf("Endgame") >= 0)) {
        setFlag("a4_completed", true);
        log("[Act4] 已进入后续章节 (" + rawArea + ")，第四章完成 / Advanced to " + rawArea + ", ACT4_CAMPAIGN_COMPLETE");
        break;
      }
      script.setStep("[Act4] 非第四章区域 [" + rawArea + "] 通用兼容推进 / Generic fallback");
      log("[Act4][Fallback] 当前区域 " + rawArea + " 非 G4_*，执行兼容探测与推进");
      const fallbackPlan = {
        isTown: false,
        interactables: [PATTERNS.questObject, PATTERNS.waypoint],
        exitTransition: PATTERNS.transition,
      };
      const acted = handleCombatZoneTick(rawArea, areaHash, fallbackPlan);
      idleTicks += acted ? 1 : 2;
    }

    if (idleTicks >= CONFIG.maxIdleTicks) {
      log("[Act4] 当前区域目标已全部完成或无可继续推进目标，安全结束 / No remaining objectives in current zone, stopping cleanly.");
      break;
    }
    if (!dryRun && sameHashStagnantTicks >= CONFIG.maxZoneStagnantTicks) {
      log("[Act4] 区域 [" + rawArea + "] 连续多轮位置无变化，安全中止防死循环 / Stagnation guard triggered.");
      break;
    }

    sleep(dryRun ? 25 : 140);
  }

  nav.clearHighlight();
  log("[Act4] 第四章脚本结束 / Act 4 Campaign Script Finished (lastArea=" + script.get("a4_last_area", "") + ", completed=" + getFlag("a4_completed") + ")");
}

runAct4Campaign();
