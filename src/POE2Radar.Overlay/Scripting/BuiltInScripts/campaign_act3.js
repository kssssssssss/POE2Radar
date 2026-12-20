// PoE2 第三章全流程自动开荒脚本 / PoE2 Act 3 Full Campaign Automation (Sandswept Marsh -> Doryani)
// 支持 Normal (G3_*) 与 Cruel (C_G3_*) 区域自动识别、断点续跑、Soul Core/水闸机关/祭坛交互、Boss 唤醒击杀与城镇交接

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
  liveMaxTicks: 360,
  maxIdleTicks: 6,
  maxZoneStagnantTicks: 18,
};

// ── 双语管道匹配模式 ("EN|繁中|简中"，对齐 poe2db.tw/cn/ 与 poe2db.tw/tw/ 官方译名) ──
const PATTERNS = {
  dialogQuest: "Continue|Accept|Complete|Claim|Reward|Next|Legacy|Venom|Hammer|Temple|Gateway|Time|Soul Core|Doryani|Alva|Third Edict|繼續|继续|接受|完成|領取|领取|獎勵|奖励|瓦爾|瓦尔|劇毒|剧毒|錘|锤|神殿|時空|时空|靈核|灵核|核心|多里亞尼|多里亚尼|艾瓦|阿爾瓦|阿尔瓦|第三戒律",
  dialogSkip: "Buy|Sell|Trade|Vendor|Gamble|Disenchant|Refund|Passive|Stash|購買|购买|販賣|贩卖|交易|賭博|赌博|分解|重置天賦|重置天赋|倉庫|仓库",
  dialogGoodbye: "Goodbye|Leave|Close|Exit|Farewell|再會|再見|再见|離開|离开|關閉|关闭|告辭|告辞",
  waypoint: "Waypoint|傳送點|传送点",
  healingWell: "HealingWell|Healing Well|Well|治療之井|治疗之井|生命之井",
  checkpoint: "Checkpoint|檢查點|检查点",
  transition: "AreaTransition|Transition|Gateway|Portal|Stairs|區域出口|区域出口|傳送門|传送门|樓梯|楼梯",
  soulCore: "SoulCore|Soul Core|SmallSoulCore|MediumSoulCore|LargeSoulCore|靈魂核心|灵魂核心|靈核|灵核",
  stoneAltar: "StoneAltar|SoulCoreAltar|VaalGenerator|Generator|Canal Mechanism|WaterwayAltar|Altar|Pedestal|石壇|石坛|發電機|发电机|運河機關|运河机关|祭壇|祭坛|基座",
  lever: "WaterwaysLever|Waterways Lever|Lever|Switch|Valve|水閘|水闸|拉桿|拉杆|開關|开关|機關|机关",
  questObject: "Quest|Corpse|Venom|Sacrificial|Dagger|AtziriAltar|Idol|Cauldron|SoulCore|Generator|WaterwaysLever|Lever|Altar|任務|任务|屍體|尸体|劇毒|剧毒|祭祀|獻祭|献祭|匕首|神像|雕像|鍋釜|锅釜|鍋爐|锅炉|靈核|灵核|核心|發電機|发电机|拉桿|拉杆|祭壇|祭坛",
  townNpcs: "Alva|Oswald|Servi|HoodedOne|HoodedMentor|Sin|Doryani|艾瓦|阿爾瓦|阿尔瓦|奧斯瓦德|奥斯瓦德|奧斯瓦爾德|奥斯瓦尔德|瑟維|瑟维|塞爾維|塞尔维|黑衣幽魂|兜帽人|罪|多里亞尼|多里亚尼",
  bossGeneric: "Boss|Arena|首領|首领|頭目|头目|競技場|竞技场",
};

const QUESTS = {
  legacyOfVaal: "Legacy of the Vaal|瓦爾的遺產|瓦尔的遗产",
  slitheringDead: "The Slithering Dead|Slithering Dead|Venom|滑行死者|蠕動與逝去|蠕动与逝去|蜿蜒亡者|劇毒墓穴|剧毒地穴|蛇毒地窟",
  treasuresOfUtzaal: "Treasures of Utzaal|Molten Vault|Hammer|烏扎爾的寶藏|乌扎尔的宝藏|熔火寶庫|熔火宝库|熔岩寶庫|熔岩宝库",
  trialOfChaos: "Trial of Chaos|Temple of Chaos|混沌試煉|混沌试炼|混沌神殿",
  doryaniQuest: "Doryani|Black Chambers|Utzaal|Third Edict|多里亞尼|多里亚尼|漆黑密室|暗朧殿堂|暗胧殿堂|黑曜秘室|烏扎爾|乌扎尔|第三戒律",
};

// ── Act 3 完整区域路线表 (严格对齐 Localization.cs、CustomLandmarks.json 与 poe2db.tw/cn/) ──
const ACT3_ZONES = {
  "G3_1": {
    name: "飞沙沼泽 / 沙风沼泽 / Sandswept Marsh",
    isTown: false,
    step: "Act 3 [G3_1] 飞沙沼泽：清怪并前往高地神塔营地 / Sandswept Marsh -> Ziggurat Encampment",
    bossLandmark: "Foul Ritual|Rootdredge|根生污泥|根淤|腐根|邪惡儀式|邪恶仪式",
    bossPattern: "Rootdredge|Bog|Boss|根生污泥|根淤|腐根|首領|首领",
    bonusLandmarks: ["Orok Campfire|Lesser Jeweller|奧洛克篝火|奥洛克篝火|奧洛克營火|低階工匠石|低阶工匠石"],
    interactables: ["Waypoint|傳送點|传送点"],
    exitLandmark: "Ziggurat Encampment|marsh_exit|高地神塔營地|高地神塔营地|金字塔營地|金字塔营地|神塔營地|神塔营地|Mini Town",
    exitTransition: "Ziggurat|Encampment|Town|G3_town|AreaTransition|高地神塔|金字塔營地|金字塔营地|神塔營地|神塔营地|區域出口|区域出口",
    checkpointOnExit: "a3_marsh_cleared",
  },
  "G3_town": {
    name: "高地神塔营地 / 金字塔营地 / Ziggurat Encampment",
    isTown: true,
    step: "Act 3 [G3_town] 高地神塔营地：回血/交付任务/前往下一区域 / Ziggurat Encampment Hub",
    npcs: [
      "Alva|艾瓦|阿爾瓦|阿尔瓦",
      "Servi|瑟維|瑟维|塞爾維|塞尔维",
      "Oswald|奧斯瓦德|奥斯瓦德|奧斯瓦爾德|奥斯瓦尔德",
      "HoodedOne|HoodedMentor|Sin|黑衣幽魂|兜帽人|罪",
      "Doryani|多里亞尼|多里亚尼",
    ],
    dynamicExit: function () {
      if (getFlag("a3_completed")) {
        return {
          landmark: "Gateway|Portal|Kingsmarch|Doryani|傳送門|传送门|金司馬奇|金司马区|金斯馬奇|金斯马奇",
          transition: "Gateway|Portal|G4_town|Kingsmarch|AreaTransition|傳送門|传送门|區域出口|区域出口",
        };
      }
      if (getFlag("a3_gateway_open")) {
        return {
          landmark: "Utzaal|Gateway|TimePortal|SunkenCity|烏扎爾|乌扎尔|奧札爾|奥扎尔|時空|时空",
          transition: "Utzaal|G3_14|Gateway|TimePortal|Portal|AreaTransition|烏扎爾|乌扎尔|奧札爾|傳送門|传送门",
        };
      }
      if (getFlag("a3_kopec_ready")) {
        return {
          landmark: "Temple of Kopec|Kopec|Ziggurat|科佩克之殿|科佩克神殿|神塔",
          transition: "Kopec|G3_12|Ziggurat|AreaTransition|科佩克之殿|科佩克神殿|區域出口|区域出口",
        };
      }
      if (getFlag("a3_waterways_drained")) {
        return {
          landmark: "The Drowned City|Drowned City|SunkenCity|沉沒之城|沉没之城",
          transition: "Drowned|SunkenCity|G3_8|AreaTransition|沉沒之城|沉没之城|區域出口|区域出口",
        };
      }
      return {
        landmark: "Jungle Ruins|JungleDepths|叢林遺跡|叢林廢墟|丛林废墟",
        transition: "Jungle|G3_3|AreaTransition|叢林遺跡|叢林廢墟|丛林废墟|區域出口|区域出口",
      };
    },
  },
  "G3_3": {
    name: "丛林废墟 / Jungle Ruins",
    isTown: false,
    step: "Act 3 [G3_3] 丛林废墟：击杀神威银拳(+2天赋) -> 剧毒墓穴 / 滋孽荒原",
    bossLandmark: "Monkeee|Silverfist|Passive|神威銀拳|神威银拳|銀拳|银拳|天賦點|天赋点",
    bossPattern: "Silverfist|Gorilla|Ape|Boss|神威銀拳|神威银拳|銀拳|银拳|首領|首领",
    interactables: ["Waypoint|傳送點|传送点"],
    dynamicExit: function () {
      if (!getFlag("a3_venom_done") && !quest.isCompleted(QUESTS.slitheringDead)) {
        return {
          landmark: "The Venom Crypts|Venom Crypts|SnakePit|劇毒墓穴|劇毒地穴|剧毒地穴|蛇毒地窟",
          transition: "Venom|SnakePit|G3_4|AreaTransition|劇毒墓穴|劇毒地穴|剧毒地穴|蛇毒地窟|區域出口|区域出口",
        };
      }
      return {
        landmark: "Infested Barrens|Waterways|滋孽荒原|感染荒地|蔓延荒原",
        transition: "Infested|Barrens|G3_2|AreaTransition|滋孽荒原|感染荒地|蔓延荒原|區域出口|区域出口",
      };
    },
  },
  "G3_4": {
    name: "剧毒墓穴 / 蛇毒地窟 / The Venom Crypts",
    isTown: false,
    step: "Act 3 [G3_4] 剧毒墓穴：拾取尸蛇毒液并返回丛林废墟 / Venom Crypts Quest",
    questLandmark: "Quest close|dungeon_altar|Venom|Corpse|任務|任务|祭壇|祭坛|劇毒|剧毒|屍蛇毒液|尸蛇毒液",
    interactables: [
      "Venom|Corpse|Altar|Quest|劇毒|剧毒|屍蛇|尸蛇|屍體|尸体|祭壇|祭坛|任務|任务",
      "Waypoint|傳送點|传送点",
    ],
    checkpointOnInteract: "a3_venom_done",
    exitLandmark: "Jungle Ruins|JungleDepths|叢林遺跡|叢林廢墟|丛林废墟",
    exitTransition: "Jungle|G3_3|AreaTransition|叢林遺跡|叢林廢墟|丛林废墟|區域出口|区域出口",
  },
  "G3_2": {
    aliasOf: "G3_2_1",
  },
  "G3_2_1": {
    name: "滋孽荒原 / 蔓延荒原 / Infested Barrens",
    isTown: false,
    step: "Act 3 [G3_2_1] 滋孽荒原：激活运河机关 -> 阿扎卡泥沼 / 奇美拉湿地 / 马特兰水道",
    questLandmark: "Canal Mechanism|WaterwayAltar|運河機關|运河机关",
    interactables: [
      "Waypoint|傳送點|传送点",
      "Canal|WaterwayAltar|Altar|Mechanism|運河機關|运河机关|祭壇|祭坛|機關|机关",
    ],
    dynamicExit: function () {
      if (!getFlag("a3_bog_done")) {
        return {
          landmark: "The Azak Bog|Azak Bog|EntranceBog|阿扎卡泥沼|阿扎克泥沼",
          transition: "Azak|Bog|G3_7|AreaTransition|阿扎卡泥沼|阿扎克泥沼|區域出口|区域出口",
        };
      }
      if (!getFlag("a3_sanctum_done")) {
        return {
          landmark: "Chimeral Wetlands|奇美拉濕地|奇美拉湿地|幻緲濕地|幻缈湿地",
          transition: "Chimeral|Wetlands|G3_5|AreaTransition|奇美拉濕地|奇美拉湿地|幻緲濕地|幻缈湿地|區域出口|区域出口",
        };
      }
      return {
        landmark: "The Matlan Waterways|Matlan Waterways|Waterway_Ramp|馬特蘭水道|马特兰水道",
        transition: "Matlan|Waterways|G3_2_2|AreaTransition|馬特蘭水道|马特兰水道|區域出口|区域出口",
      };
    },
  },
  "G3_7": {
    name: "阿扎卡泥沼 / 阿扎克泥沼 / The Azak Bog",
    isTown: false,
    step: "Act 3 [G3_7] 阿扎卡泥沼：击杀沼泽老妪伊格纳杜克(+30精魂) / Kill Ignagduk",
    bossLandmark: "Ignagduk|Bog Witch|BurningWitch|沼澤老嫗|沼泽老妪|沼澤女巫|沼泽女巫|伊格納杜克|伊格纳杜克|尹娜杜克|伊格纳格杜克",
    bossPattern: "Ignagduk|BogWitch|Witch|Boss|沼澤老嫗|沼泽老妪|沼澤女巫|沼泽女巫|伊格納杜克|伊格纳杜克|尹娜杜克|首領|首领",
    interactables: ["Waypoint|傳送點|传送点", "Altar|Pyre|Quest|祭壇|祭坛|火堆|任務|任务"],
    checkpointOnBoss: "a3_bog_done",
    exitLandmark: "Infested Barrens|EntranceBog|滋孽荒原|感染荒地|蔓延荒原",
    exitTransition: "Infested|Barrens|G3_2|AreaTransition|滋孽荒原|感染荒地|蔓延荒原|區域出口|区域出口",
  },
  "G3_5": {
    name: "奇美拉湿地 / 幻缈湿地 / Chimeral Wetlands",
    isTown: false,
    step: "Act 3 [G3_5] 奇美拉湿地：击杀赛克鲁西安并前往佳华尼的机械迷城 / Chimeral Wetlands -> Machinarium",
    bossLandmark: "Deadly Nest|Observatory|Xyclucian|致命巢穴|賽克魯西安|赛克鲁西安|奇美拉",
    bossPattern: "Xyclucian|Chimera|Boss|賽克魯西安|赛克鲁西安|奇美拉|首領|首领",
    interactables: ["Waypoint|傳送點|传送点"],
    exitLandmark: "Jiquani's Machinarium|Machinarium|佳華尼的機械迷城|佳华尼的机械迷城|吉卡尼機械迷城|吉夸尼機械廳|吉夸尼机械厅",
    exitTransition: "Machinarium|Jiquani|G3_6|AreaTransition|佳華尼|佳华尼|吉卡尼|吉夸尼|機械迷城|机械迷城|區域出口|区域出口",
    avoidTransition: "Chaos|G3_10|G3_13|混沌",
  },
  "G3_10": {
    name: "混沌试炼神殿 / The Temple of Chaos",
    isTown: false,
    step: "Act 3 [G3_10] 混沌试炼神殿：激活传送点并返回奇美拉湿地 / Temple of Chaos -> Return",
    interactables: ["Waypoint|傳送點|传送点"],
    exitLandmark: "Chimeral Wetlands|奇美拉濕地|奇美拉湿地|幻緲濕地|幻缈湿地",
    exitTransition: "Chimeral|Wetlands|G3_5|AreaTransition|奇美拉濕地|奇美拉湿地|幻緲濕地|幻缈湿地|區域出口|区域出口",
  },
  "G3_13": {
    aliasOf: "G3_10",
  },
  "G3_6": {
    aliasOf: "G3_6_1",
  },
  "G3_6_1": {
    name: "佳华尼的机械迷城 / 吉夸尼机械厅 / Jiquani's Machinarium",
    isTown: false,
    step: "Act 3 [G3_6_1] 佳华尼的机械迷城：收集灵核启动石坛 -> 佳华尼的密殿 / Soul Cores -> Sanctum",
    bossLandmark: "The Oubliette|Oubliette|Fire Res|Blackjaw|黑顎|黑颚|火抗",
    bossPattern: "Blackjaw|Remnant|Boss|黑顎|黑颚|首領|首领",
    interactables: [
      "SmallSoulCore|SoulCore|Soul Core|靈核|灵核|靈魂核心|灵魂核心",
      "StoneAltar|SoulCoreAltar|Altar|Pedestal|Door|石壇|石坛|祭壇|祭坛|門|门",
      "Waypoint|傳送點|传送点",
    ],
    exitLandmark: "Jiquani's Sanctum|Machinarium_Entrance|佳華尼的密殿|佳华尼的密殿|吉卡尼的聖域|吉夸尼聖殿|吉夸尼圣殿",
    exitTransition: "Sanctum|G3_6_2|AreaTransition|佳華尼的密殿|佳华尼的密殿|吉卡尼的聖域|吉夸尼聖殿|吉夸尼圣殿|區域出口|区域出口",
  },
  "G3_6_2": {
    name: "佳华尼的密殿 / 吉夸尼圣殿 / Jiquani's Sanctum",
    isTown: false,
    step: "Act 3 [G3_6_2] 佳华尼的密殿：启动双发电机并击杀护核卫士吉柯塔尔 / Generators & Zicoatl",
    questLandmark: "Generator|VaalGenerator|發電機|发电机",
    bossLandmark: "Boss|BossWall|Zicoatl|首領|首领|吉柯塔爾|吉柯塔尔|齊科阿特爾|齐科阿特尔",
    bossPattern: "Zicoatl|Warden|Boss|吉柯塔爾|吉柯塔尔|齊科阿特爾|齐科阿特尔|護核衛士|护核卫士|守衛者|守卫者|首領|首领",
    interactables: [
      "MediumSoulCore|LargeSoulCore|SoulCore|Soul Core|靈核|灵核|靈魂核心|灵魂核心",
      "VaalGenerator|Generator|StoneAltar|Altar|發電機|发电机|石壇|石坛|祭壇|祭坛",
      "Waypoint|傳送點|传送点",
    ],
    checkpointOnBoss: "a3_sanctum_done",
    exitLandmark: "Infested Barrens|Machinarium|Waypoint|滋孽荒原|蔓延荒原|佳華尼|佳华尼|吉夸尼|傳送點|传送点",
    exitTransition: "Machinarium|Infested|Barrens|G3_6_1|G3_2|AreaTransition|區域出口|区域出口",
  },
  "G3_2_2": {
    name: "马特兰水道 / The Matlan Waterways",
    isTown: false,
    step: "Act 3 [G3_2_2] 马特兰水道：依次拉动水闸机关排干河道 / Pull Waterways Levers",
    questLandmark: "Waterways Lever|WaterwaysLever|Narag|水閘|水闸|機關|机关",
    interactables: [
      "WaterwaysLever|Waterways Lever|Lever|Switch|Valve|水閘|水闸|拉桿|拉杆|機關|机关",
      "Waypoint|傳送點|传送点",
    ],
    checkpointOnInteract: "a3_waterways_drained",
    exitLandmark: "Ziggurat Encampment|Drowned City|高地神塔營地|金字塔营地|神塔營地|神塔营地|沉沒之城|沉没之城",
    exitTransition: "Ziggurat|Drowned|Town|G3_town|G3_8|AreaTransition|高地神塔|金字塔营地|神塔營地|沉沒之城|沉没之城|區域出口|区域出口",
  },
  "G3_8": {
    name: "沉没之城 / The Drowned City",
    isTown: false,
    step: "Act 3 [G3_8] 沉没之城：前往熔火宝库(重铸台) / 污秽巅峰 / Drowned City",
    interactables: ["Waypoint|傳送點|传送点"],
    dynamicExit: function () {
      if (!getFlag("a3_molten_done") && !quest.isCompleted(QUESTS.treasuresOfUtzaal)) {
        return {
          landmark: "The Molten Vault|Molten Vault|entrance_vault|熔火寶庫|熔火宝库|熔岩寶庫|熔岩宝库",
          transition: "Molten|Vault|G3_9|AreaTransition|熔火寶庫|熔火宝库|熔岩寶庫|熔岩宝库|區域出口|区域出口",
        };
      }
      return {
        landmark: "Apex of Filth|entrance_atziri|污穢巔峰|污秽巅峰|污穢之巔|污秽之巅",
        transition: "Apex|Filth|G3_11|AreaTransition|污穢巔峰|污秽巅峰|污穢之巔|污秽之巅|區域出口|区域出口",
      };
    },
  },
  "G3_9": {
    name: "熔火宝库 / 熔岩宝库 / The Molten Vault",
    isTown: false,
    step: "Act 3 [G3_9] 熔火宝库：击杀冶炼师范梅克图尔解锁重铸台 / Kill Mektul",
    bossLandmark: "Mektul|Forgemaster|BossChannel|梅克圖爾|梅克图尔|冶煉師範|冶炼师范|鍛造大師|锻造大师",
    bossPattern: "Mektul|Forgemaster|Boss|梅克圖爾|梅克图尔|冶煉師範|冶炼师范|鍛造大師|锻造大师|首領|首领",
    interactables: ["Lever|Hammer|Quest|Waypoint|拉桿|拉杆|錘|锤|任務|任务|傳送點|传送点"],
    checkpointOnBoss: "a3_molten_done",
    exitLandmark: "The Drowned City|Drowned City|沉沒之城|沉没之城",
    exitTransition: "Drowned|G3_8|AreaTransition|沉沒之城|沉没之城|區域出口|区域出口",
  },
  "G3_11": {
    name: "污秽巅峰 / 污秽之巅 / Apex of Filth",
    isTown: false,
    step: "Act 3 [G3_11] 污秽巅峰：击杀污秽女王获取神殿门神像 / Kill Queen of Filth",
    bossLandmark: "Queen of Filth|AggoratArena|污穢女王|污秽女王",
    bossPattern: "QueenOfFilth|Queen|Filth|Boss|污穢女王|污秽女王|首領|首领",
    bonusLandmarks: ["Cauldron Keeper|鍋爐守護者|锅炉守护者|鍋釜|锅釜"],
    interactables: ["Idol|Quest|Waypoint|神像|雕像|任務|任务|傳送點|传送点"],
    checkpointOnBoss: "a3_kopec_ready",
    exitLandmark: "The Drowned City|Waypoint|沉沒之城|沉没之城|傳送點|传送点",
    exitTransition: "Drowned|Ziggurat|Kopec|G3_8|G3_town|G3_12|AreaTransition|沉沒之城|沉没之城|區域出口|区域出口",
  },
  "G3_12": {
    name: "科佩克之殿 / 科佩克神殿 / The Temple of Kopec",
    isTown: false,
    step: "Act 3 [G3_12] 科佩克之殿：逐层登顶击杀艳阳神圣主教凯祖利并激活时空门 / Temple of Kopec",
    bossLandmark: "Stairs Up|Ketzuli|Sun|向上樓梯|向上楼梯|凱祖利|凯祖利|豔陽神聖主教|艳阳神圣主教",
    bossPattern: "Ketzuli|HighPriest|Priest|Sun|Boss|凱祖利|凯祖利|豔陽神聖主教|艳阳神圣主教|太陽大祭司|太阳大祭司|首領|首领",
    interactables: ["Alva|Stairs|Gateway|Waypoint|艾瓦|阿爾瓦|阿尔瓦|樓梯|楼梯|傳送點|传送点"],
    checkpointOnBoss: "a3_gateway_open",
    exitLandmark: "Stairs Up|Ziggurat Encampment|向上樓梯|向上楼梯|高地神塔營地|金字塔营地|神塔營地|神塔营地",
    exitTransition: "Stairs|Ziggurat|Gateway|Utzaal|G3_town|G3_14|AreaTransition|樓梯|楼梯|區域出口|区域出口",
  },
  "G3_14": {
    name: "乌扎尔 / 奥札尔 / Utzaal",
    isTown: false,
    step: "Act 3 [G3_14] 乌扎尔(过去)：击杀蝰蛇娜帕齐并前往阿戈拉 / Utzaal -> Aggorat",
    bossLandmark: "Napuatzi|Viper|Arena|蝰蛇娜帕齊|蝰蛇娜帕齐|納普阿齊|纳普阿齐|毒蛇|競技場|竞技场",
    bossPattern: "Napuatzi|Viper|Boss|蝰蛇娜帕齊|蝰蛇娜帕齐|納普阿齊|纳普阿齐|毒蛇|首領|首领",
    interactables: ["Waypoint|傳送點|传送点"],
    exitLandmark: "Aggorat|entrance_atziri|阿戈拉|阿戈拉特",
    exitTransition: "Aggorat|G3_16|AreaTransition|阿戈拉|阿戈拉特|區域出口|区域出口",
  },
  "G3_15": {
    aliasOf: "G3_14",
  },
  "G3_16": {
    name: "阿戈拉 / 阿戈拉特 / Aggorat",
    isTown: false,
    step: "Act 3 [G3_16] 阿戈拉：献祭讲坛祭祀匕首(+2天赋)并前往漆黑密室 / Aggorat -> Black Chambers",
    questLandmark: "Sacrificial Dagger|Altar|AtziriAltar|祭祀匕首|獻祭講壇|献祭讲坛|祭壇|祭坛",
    interactables: [
      "Sacrificial|Dagger|AtziriAltar|Altar|Idol|祭祀|獻祭|献祭|匕首|祭壇|祭坛|神像|雕像",
      "Waypoint|傳送點|传送点",
    ],
    checkpointOnInteract: "a3_aggorat_altar_done",
    exitLandmark: "The Black Chambers|Black Chambers|DoryanisSanctum|漆黑密室|暗朧殿堂|暗胧殿堂|黑曜秘室",
    exitTransition: "BlackChambers|Black Chambers|Doryani|G3_17|AreaTransition|漆黑密室|暗朧殿堂|暗胧殿堂|黑曜秘室|區域出口|区域出口",
  },
  "G3_17": {
    name: "漆黑密室 / 暗胧殿堂 / The Black Chambers",
    isTown: false,
    isFinalBossZone: true,
    step: "Act 3 [G3_17] 漆黑密室：最终首领战 皇家奇术师多里亚尼 / Final Boss Doryani",
    bossLandmark: "Arena|Doryani_Arena|Doryani|競技場|竞技场|多里亞尼|多里亚尼",
    bossPattern: "Doryani|Triumph|Thaumaturge|Boss|多里亞尼|多里亚尼|皇家奇術師|皇家奇术师|皇家血祭司|首領|首领",
    interactables: [
      "Doryani|Alva|HoodedOne|Sin|多里亞尼|多里亚尼|艾瓦|阿爾瓦|阿尔瓦|黑衣幽魂|兜帽人|罪",
      "Waypoint|傳送點|传送点",
    ],
    checkpointOnBoss: "a3_completed",
    exitLandmark: "Gateway|Portal|Ziggurat|Kingsmarch|傳送門|传送门|高地神塔|金司馬奇|金司马区|金斯馬奇|金斯马奇",
    exitTransition: "Gateway|Portal|G3_town|G4_town|AreaTransition|傳送門|传送门|區域出口|区域出口",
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

function resolveZonePlan(normArea) {
  const entry = ACT3_ZONES[normArea];
  if (!entry) return null;
  if (entry.aliasOf && ACT3_ZONES[entry.aliasOf]) return ACT3_ZONES[entry.aliasOf];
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
  setFlag("a3_used:" + areaHash + ":" + entity.id, true);
}

function isEntityDone(areaHash, entity) {
  if (!entity) return true;
  return getFlag("a3_used:" + areaHash + ":" + entity.id);
}

// ── 通用 NPC 对话推进器 (双语自动选择任务项并安全关闭) ──
function handleOpenDialog(label) {
  if (!ui.isDialogOpen()) return false;
  const title = ui.dialogTitle();
  log("[Act3][Dialog] 打开对话 / Dialog open: " + (title || label || "NPC"));

  for (let step = 0; step < 6; step++) {
    if (!isRunning() || !ui.isDialogOpen()) break;
    const opts = ui.dialogOptions();
    if (!isList(opts) || opts.length === 0) {
      ui.closeDialog(false, 120);
      break;
    }

    let pickedIndex = -1;
    // 1) 优先匹配任务/奖励/继续选项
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
    // 2) 若无精确关键词，选择首个非商店/非再见的可点击剧情项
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
      log("[Act3][Dialog] 选择选项 / Select: " + (sel && sel.option ? sel.option.text : pickedIndex));
      if (script.isDryRun()) break;
      continue;
    }

    // 3) 点击再见或按 Esc 关闭
    const bye = ui.selectDialog(PATTERNS.dialogGoodbye, 150);
    if (!bye || !bye.ok) ui.closeDialog(false, 150);
    break;
  }

  if (ui.isDialogOpen() && !script.isDryRun()) {
    ui.closeDialog(true, 120);
  }
  return true;
}

// ── 清理周围威胁怪物 ──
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

// ── 首领战斗处理 (支持休眠无敌阶段唤醒 + 多阶段等待) ──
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
  log("[Act3][Boss] 发现首领 / Found boss: " + targetBoss.shortName + " dist=" + targetBoss.dist + " targetable=" + targetBoss.targetable);

  // 若首领尚未激活或距离较远，先靠近触发唤醒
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

  // 检查首领是否已被击杀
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
    log("[Act3][Boss] 首领已击败 / Boss defeated: " + targetBoss.shortName);
    if (plan && plan.checkpointOnBoss) {
      setFlag(plan.checkpointOnBoss, true);
      log("[Act3][Checkpoint] 记录进度 / Saved: " + plan.checkpointOnBoss + "=true");
    }
    return { acted: true, killed: true };
  }

  return { acted: true, killed: false };
}

// ── 城镇流程 (G3_town 神塔营地) ──
function handleTownTick(normArea, areaHash, plan) {
  // 1) 若对话框已打开，优先处理
  if (ui.isDialogOpen()) {
    handleOpenDialog("Town NPC");
    return true;
  }

  // 2) 血量或蓝量不足时使用治疗之井
  if (player.hpPct() < CONFIG.healWellThresholdPct || player.manaPct() < CONFIG.healWellThresholdPct) {
    const well = world.findNearest({ pattern: PATTERNS.healingWell, targetable: true });
    if (well && !isEntityDone(areaHash, well)) {
      script.setStep("[G3_town] 前往治疗之井回复 / Healing Well");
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

  // 3) 优先与有任务标记的可交互 NPC 交接
  const questNpcs = world.findQuestNpcs();
  if (isList(questNpcs) && questNpcs.length > 0) {
    for (let i = 0; i < questNpcs.length; i++) {
      const npc = questNpcs[i];
      if (!npc || !npc.targetable || isEntityDone(areaHash, npc)) continue;
      script.setStep("[G3_town] 任务 NPC 交接 / Quest NPC: " + npc.shortName);
      log("[Act3][Town] 交互任务 NPC / Talking to Quest NPC: " + npc.shortName + " (marker=" + npc.hasQuestMarker + ")");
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
          handleOpenDialog(npc.shortName);
        }
      }
      return true;
    }
  }

  // 4) 若第三章已全部完成，记录并结束
  if (getFlag("a3_completed")) {
    log("[Act3] ACT3_CAMPAIGN_COMPLETE (神塔营地最终交接完成 / Act 3 Complete in Ziggurat Encampment)");
    return false;
  }

  // 5) 寻找当前阶段对应的城外出口或时空门
  const exitCfg = plan.dynamicExit ? plan.dynamicExit() : { landmark: plan.exitLandmark, transition: plan.exitTransition };
  return tryZoneExit(normArea, areaHash, plan, exitCfg);
}

// ── 交互场景任务物件 / 灵魂核心 / 水闸拉杆 / 传送点 ──
function tryZoneInteractables(normArea, areaHash, plan) {
  if (!plan || !isList(plan.interactables)) return false;

  for (let i = 0; i < plan.interactables.length; i++) {
    const pat = plan.interactables[i];
    const candidates = world.entities({ pattern: pat, targetable: true });
    if (!isList(candidates) || candidates.length === 0) continue;

    for (let j = 0; j < candidates.length; j++) {
      const ent = candidates[j];
      if (!ent || ent.opened || ent.iconComplete || isEntityDone(areaHash, ent)) continue;
      // 跳过敌对活怪和普通区域出口(区域出口留给 exit 阶段)
      if (ent.category === "Monster" && ent.alive && !ent.friendly) continue;
      if (ent.category === "Transition") continue;

      script.setStep("[" + normArea + "] 交互物件 / Interact: " + ent.shortName);
      log("[Act3][Interact] 交互 / Interacting: " + ent.shortName + " dist=" + ent.dist);
      const res = nav.interact({ pattern: ent.shortName, targetable: true }, {
        arriveDist: CONFIG.interactDist,
        expectZoneChange: false,
        moveKey: CONFIG.moveKey,
        combatRadius: CONFIG.combatRadius,
        timeoutMs: script.isDryRun() ? 1500 : 12000,
      });
      if (res && res.ok) {
        markEntityDone(areaHash, ent);
        if (ui.isDialogOpen()) handleOpenDialog(ent.shortName);
        if (plan.checkpointOnInteract && !matchesAnyToken(ent.shortName, PATTERNS.waypoint)) {
          setFlag(plan.checkpointOnInteract, true);
          log("[Act3][Checkpoint] 记录进度 / Saved: " + plan.checkpointOnInteract + "=true");
        }
      }
      return true;
    }
  }
  return false;
}

// ── 寻找并穿越区域出口 ──
function tryZoneExit(normArea, areaHash, plan, exitCfg) {
  const transPat = (exitCfg && exitCfg.transition) ? exitCfg.transition : PATTERNS.transition;
  const lmPat = (exitCfg && exitCfg.landmark) ? exitCfg.landmark : null;

  // 1) 先查精确匹配的区域出口实体
  const matchedTrans = world.findTransitions(transPat);
  if (isList(matchedTrans) && matchedTrans.length > 0) {
    for (let i = 0; i < matchedTrans.length; i++) {
      const t = matchedTrans[i];
      if (!t) continue;
      if (plan && plan.avoidTransition && matchesAnyToken(t.metadata, plan.avoidTransition)) continue;
      script.setStep("[" + normArea + "] 前往区域出口 / Transition: " + t.shortName);
      log("[Act3][Exit] 切图目标 / Transition: " + t.shortName + " dist=" + t.dist);
      const res = nav.interact({ category: "Transition", pattern: t.shortName }, {
        arriveDist: CONFIG.interactDist,
        expectZoneChange: true,
        moveKey: CONFIG.moveKey,
        combatRadius: plan && plan.isTown ? 0 : CONFIG.combatRadius,
        timeoutMs: script.isDryRun() ? 1500 : 15000,
      });
      if (res && res.zoneChanged && plan && plan.checkpointOnExit) {
        setFlag(plan.checkpointOnExit, true);
      }
      return true;
    }
  }

  // 2) 再查出口地标并朝地标移动
  if (lmPat) {
    const lm = world.nearestLandmark(lmPat);
    if (lm && lm.dist > CONFIG.landmarkArriveDist) {
      script.setStep("[" + normArea + "] 前往出口地标 / Landmark: " + lm.name);
      log("[Act3][Nav] 移动至出口地标 / Moving to exit landmark: " + lm.name + " (" + lm.x + "," + lm.y + ") dist=" + lm.dist);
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

  // 3) 若精确模式未匹配，回退至任意非规避出口
  const allTrans = world.findTransitions();
  if (isList(allTrans) && allTrans.length > 0) {
    for (let i = 0; i < allTrans.length; i++) {
      const t = allTrans[i];
      if (!t) continue;
      if (plan && plan.avoidTransition && matchesAnyToken(t.metadata, plan.avoidTransition)) continue;
      script.setStep("[" + normArea + "] 交互出口 / Fallback Transition: " + t.shortName);
      const res = nav.interact({ category: "Transition", pattern: t.shortName }, {
        arriveDist: CONFIG.interactDist,
        expectZoneChange: true,
        moveKey: CONFIG.moveKey,
        combatRadius: plan && plan.isTown ? 0 : CONFIG.combatRadius,
        timeoutMs: script.isDryRun() ? 1500 : 15000,
      });
      if (res && res.zoneChanged && plan && plan.checkpointOnExit) {
        setFlag(plan.checkpointOnExit, true);
      }
      return true;
    }
  }

  return false;
}

// ── 野外战斗区域单轮决策 ──
function handleCombatZoneTick(normArea, areaHash, plan) {
  if (ui.isDialogOpen()) {
    handleOpenDialog(normArea);
    return true;
  }

  // 1) 近身清怪
  if (clearNearbyMonsters(normArea)) return true;

  // 2) 首领击杀 (可见或休眠 Boss)
  const bossRes = engageVisibleBoss(normArea, areaHash, plan);
  if (bossRes.acted) {
    if (bossRes.killed && plan && plan.isFinalBossZone) {
      log("[Act3] ACT3_CAMPAIGN_COMPLETE (多里亚尼已击败 / Doryani defeated in Black Chambers)");
    }
    return true;
  }

  // 3) 交互本图关键任务物件 / 灵魂核心 / 发电机 / 水闸拉杆 / 祭坛 / 传送点
  if (tryZoneInteractables(normArea, areaHash, plan)) return true;

  // 4) 若本图有尚未完成的首领地标或任务地标，先前往地标
  const bossFlagDone = plan && plan.checkpointOnBoss && getFlag(plan.checkpointOnBoss);
  if (plan && plan.bossLandmark && !bossFlagDone) {
    const bossLm = world.nearestLandmark(plan.bossLandmark);
    if (bossLm && bossLm.dist > CONFIG.landmarkArriveDist && !getFlag("a3_lm_visited:" + areaHash + ":" + bossLm.name)) {
      script.setStep("[" + normArea + "] 前往首领地标 / Boss Landmark: " + bossLm.name);
      log("[Act3][Nav] 移动至首领地标 / Moving to boss landmark: " + bossLm.name + " dist=" + bossLm.dist);
      const mv = nav.moveTo(bossLm.x, bossLm.y, {
        arriveDist: CONFIG.landmarkArriveDist,
        moveKey: CONFIG.moveKey,
        combatRadius: CONFIG.combatRadius,
        skills: CONFIG.skills,
        timeoutMs: script.isDryRun() ? 1500 : 15000,
        label: bossLm.name,
      });
      if (mv && mv.arrived) setFlag("a3_lm_visited:" + areaHash + ":" + bossLm.name, true);
      return true;
    }
  }

  const questFlagDone = plan && plan.checkpointOnInteract && getFlag(plan.checkpointOnInteract);
  if (plan && plan.questLandmark && !questFlagDone) {
    const qLm = world.nearestLandmark(plan.questLandmark);
    if (qLm && qLm.dist > CONFIG.landmarkArriveDist && !getFlag("a3_lm_visited:" + areaHash + ":" + qLm.name)) {
      script.setStep("[" + normArea + "] 前往任务地标 / Quest Landmark: " + qLm.name);
      log("[Act3][Nav] 移动至任务地标 / Moving to quest landmark: " + qLm.name + " dist=" + qLm.dist);
      const mv = nav.moveTo(qLm.x, qLm.y, {
        arriveDist: CONFIG.landmarkArriveDist,
        moveKey: CONFIG.moveKey,
        combatRadius: CONFIG.combatRadius,
        skills: CONFIG.skills,
        timeoutMs: script.isDryRun() ? 1500 : 15000,
        label: qLm.name,
      });
      if (mv && mv.arrived) setFlag("a3_lm_visited:" + areaHash + ":" + qLm.name, true);
      return true;
    }
  }

  // 5) 最终首领区若已完成则不再硬找出口
  if (plan && plan.isFinalBossZone && getFlag("a3_completed")) {
    return false;
  }

  // 6) 若必做首领/任务已完成(或本图无必做首领)，尝试通过目标出口切图
  const exitCfg = (plan && plan.dynamicExit)
    ? plan.dynamicExit()
    : { landmark: plan ? plan.exitLandmark : null, transition: plan ? plan.exitTransition : PATTERNS.transition };
  if (tryZoneExit(normArea, areaHash, plan, exitCfg)) return true;

  // 7) 探索未探索前沿区域
  script.setStep("[" + normArea + "] 探索未知区域 / Exploring frontier");
  const exp = nav.exploreNext({
    moveKey: CONFIG.moveKey,
    label: "探索 " + normArea,
  });
  if (exp && exp.moved) return true;

  return false;
}

// ── 主状态机循环 ──
function runAct3Campaign() {
  combat.setAutoRules(true);
  const dryRun = script.isDryRun();
  const customMaxTicks = Number(script.get("max_ticks", 0)) || 0;
  const maxTicks = customMaxTicks > 0 ? customMaxTicks : (dryRun ? CONFIG.dryRunMaxTicks : CONFIG.liveMaxTicks);

  log("==========================================");
  log("[Act3] PoE2 第三章全流程脚本启动 / Act 3 Campaign Started (dryRun=" + dryRun + ", maxTicks=" + maxTicks + ")");
  log("==========================================");

  let idleTicks = 0;
  let lastAreaHash = 0;
  let sameHashStagnantTicks = 0;
  let lastPlayerX = -9999;
  let lastPlayerY = -9999;
  let enteredAct3 = false;

  for (let tick = 0; tick < maxTicks && isRunning(); tick++) {
    if (!game.inGame()) {
      script.setStep("[Act3] 等待进入游戏地图 / Waiting for in-game...");
      if (!game.waitInGame(dryRun ? 100 : 8000)) {
        log("[Act3] 未进入游戏地图，安全结束 / Not in-game, exiting cleanly.");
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
      script.set("a3_last_area", rawArea);
      const activeQ = quest.active();
      const qCount = isList(activeQ) ? activeQ.length : 0;
      log("[Act3][Zone] 进入区域 / Entered: " + rawArea + " (norm=" + normArea + (cruel ? ", Cruel" : "") + ", Lv" + game.areaLevel() + ", quests=" + qCount + ")");
    } else if (Math.abs(pos.x - lastPlayerX) < 1.5 && Math.abs(pos.y - lastPlayerY) < 1.5) {
      sameHashStagnantTicks++;
    } else {
      sameHashStagnantTicks = 0;
    }
    lastPlayerX = pos.x;
    lastPlayerY = pos.y;

    const plan = resolveZonePlan(normArea);
    if (plan) {
      enteredAct3 = true;
      script.setStep(plan.step);
      const acted = plan.isTown
        ? handleTownTick(normArea, areaHash, plan)
        : handleCombatZoneTick(normArea, areaHash, plan);

      if (acted) {
        idleTicks = 0;
      } else {
        idleTicks++;
      }

      if (getFlag("a3_completed") && (plan.isFinalBossZone || plan.isTown) && !acted) {
        log("[Act3] 第三章主线已完成 / Act 3 Campaign Completed!");
        break;
      }
    } else {
      // 当前不在第三章区域：若此前已在第三章且已切出到第四章/终局，则视为完成；否则执行有限通用推进后安全退出
      if (enteredAct3 && (normArea.indexOf("G4_") === 0 || normArea.indexOf("Endgame") >= 0)) {
        setFlag("a3_completed", true);
        log("[Act3] 已进入后续章节 (" + rawArea + ")，第三章完成 / Advanced to " + rawArea + ", ACT3_CAMPAIGN_COMPLETE");
        break;
      }
      script.setStep("[Act3] 非第三章区域 [" + rawArea + "] 通用兼容推进 / Generic fallback");
      log("[Act3][Fallback] 当前区域 " + rawArea + " 非 G3_*，执行兼容探测与推进");
      const fallbackPlan = {
        isTown: false,
        interactables: [PATTERNS.questObject, PATTERNS.waypoint],
        exitTransition: PATTERNS.transition,
      };
      const acted = handleCombatZoneTick(rawArea, areaHash, fallbackPlan);
      idleTicks += acted ? 1 : 2;
    }

    if (idleTicks >= CONFIG.maxIdleTicks) {
      log("[Act3] 当前区域目标已全部完成或无可继续推进目标，安全结束 / No remaining objectives in current zone, stopping cleanly.");
      break;
    }
    if (!dryRun && sameHashStagnantTicks >= CONFIG.maxZoneStagnantTicks) {
      log("[Act3] 区域 [" + rawArea + "] 连续多轮位置无变化，安全中止防死循环 / Stagnation guard triggered.");
      break;
    }

    sleep(dryRun ? 25 : 140);
  }

  nav.clearHighlight();
  log("[Act3] 第三章脚本结束 / Act 3 Campaign Script Finished (lastArea=" + script.get("a3_last_area", "") + ", completed=" + getFlag("a3_completed") + ")");
}

runAct3Campaign();
