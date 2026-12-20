// PoE2 全剧情统一总控状态机 (Acts 1-6 + 残酷 Cruel + 间章 Interludes 1-3 -> 终局神塔避难所)
// 自动识别当前区域、章节、残酷模式、活跃任务与检查点，一站式调度全剧情推进至 G_Endgame_Town。
// 仅调用已验证的脚本引擎 API (game/player/world/nav/combat/ui/quest/input/script)。

const CONFIG = {
  moveKey: "LMB",
  skills: ["Q", "RMB", "E"],
  combatRadius: 46,
  bossSearchRadius: 240,
  kiteHpPct: 35,
  healTownHpPct: 92,
  healTownManaPct: 90,
  stepDelayMs: 180,
  defaultLiveMaxTicks: 5000,
  defaultDryRunMaxTicks: 2,
  maxStalledTicks: 12,
};

// ── 通用双语匹配模式 ("EN|繁中|简中") ──
const PATTERNS = {
  healingWell: "HealingWell|Healing Well|治療之井|治疗之井|Well|水井",
  waypoint: "Waypoint|傳送點|传送点",
  portal: "Portal|TownPortal|傳送門|传送门",
  areaTransition: "AreaTransition|Transition|Exit|出口|入口",
  questObject: "Quest|Altar|Seal|Lever|Switch|Pillar|Monolith|Forge|Statue|Shrine|Bell|Soul Core|Generator|任務|任务|祭壇|祭坛|封印|機關|机关|石柱|巨石碑|鍛造台|锻造台|神龕|神龛|魂核|發電機|发电机",
  dialogProgress: "Continue|Travel|Sail|Depart|Enter|Proceed|Reward|Claim|Accept|Complete|Take|Caravan|Desert|Ziggurat|Kingsmarch|Oriath|Karui|Refuge|Khari|Glade|Endgame|繼續|继续|前往|啟程|启程|進入|进入|獎勵|奖励|領取|领取|接受|完成|商隊|商队|神塔|金斯馬奇|金斯马奇|奧瑞亞|奥瑞亚|卡魯|卡鲁|庇護所|庇护所|凱里|凯里|灰燼林地|灰烬林地|終局|终局",
  dialogClose: "Goodbye|Close|Farewell|Leave|Cancel|再會|再见|關閉|关闭|離開|离开|取消",
  dialogSkip: "Buy|Sell|Trade|Gamble|Disenchant|Identify|Stash|Salvage|Reforge|購買|购买|出售|交易|賭博|赌博|分解|鑑定|鉴定|倉庫|仓库|重鑄|重铸",
  endgameTown: "G_Endgame_Town|Endgame_Town|Ziggurat Refuge|金字塔避難所|金字塔避难所|終局神塔避難所|终局神塔避难所",
};

// ── 全剧情章节元信息 (Acts 1-6 + Interludes 1-3 + Endgame) ──
const CHAPTER_META = {
  act1:       { order: 1,  prefix: "G1_", name: "Act 1|第一章：奧格姆之影|第一章：奥格姆之影", town: "G1_town", resWarning: "" },
  act2:       { order: 2,  prefix: "G2_", name: "Act 2|第二章：瓦斯蒂里荒漠|第二章：瓦斯蒂里荒漠", town: "G2_town", resWarning: "" },
  act3:       { order: 3,  prefix: "G3_", name: "Act 3|第三章：瓦爾遺產|第三章：瓦尔遗产", town: "G3_town", resWarning: "" },
  act4:       { order: 4,  prefix: "G4_", name: "Act 4|第四章：卡魯群島|第四章：卡鲁群岛", town: "G4_town", resWarning: "" },
  act5:       { order: 5,  prefix: "G5_", name: "Act 5|第五章：奧瑞亞聖堂|第五章：奥瑞亚圣堂", town: "G5_town", resWarning: "第五章元素抗性惩罚提示：请确保火/冰/电抗性达标" },
  act6:       { order: 6,  prefix: "G6_", name: "Act 6|第六章：終章決戰|第六章：终章决战", town: "G6_town", resWarning: "第六章终战抗性惩罚提示：建议补足混沌与三抗" },
  interlude1: { order: 7,  prefix: "P1_", name: "Interlude 1|間章一：霍爾頓的詛咒|间章一：霍尔顿的诅咒", town: "P1_town", resWarning: "间章生存提示：注意防御面与元素抗性" },
  interlude2: { order: 8,  prefix: "P2_", name: "Interlude 2|間章二：被盜的巴雅|间章二：被盗的巴雅", town: "P2_town", resWarning: "" },
  interlude3: { order: 9,  prefix: "P3_", name: "Interlude 3|間章三：多里亞尼的應急預案|间章三：多里亚尼的应急预案", town: "P3_town", resWarning: "" },
  endgame:    { order: 10, prefix: "G_Endgame", name: "Endgame|終局異界|终局异界", town: "G_Endgame_Town", resWarning: "" },
};

// ── 可复用全剧情区域路由表 (覆盖 G1..G6 + P1..P3 + G_Endgame_Town；残酷 C_* 自动映射) ──
const CAMPAIGN_ROUTES = {
  // ═══════════════ ACT 1 (G1_*) ═══════════════
  "G1_1": {
    chapter: "act1", isTown: false,
    name: "The Riverbank|河岸|河岸",
    bosses: "Bloated Miller|Miller|膨脹的磨坊主|膨胀的磨坊主|Boss|首領|首领",
    objectives: ["Chest|Weapon|寶箱|宝箱|武器"],
    landmarks: ["Clearfell Encampment|皆伐營地|皆伐营地"],
    nextTransition: "Clearfell Encampment|G1_town|皆伐營地|皆伐营地|AreaTransition",
    townNpcs: [],
    questHints: "Riverbank|Miller|Clearfell|河岸|磨坊主|皆伐",
  },
  "G1_town": {
    chapter: "act1", isTown: true,
    name: "Clearfell Encampment|皆伐營地|皆伐营地",
    bosses: "",
    objectives: [PATTERNS.healingWell, PATTERNS.waypoint],
    landmarks: ["Clearfell|皆伐荒野|皆伐荒野"],
    nextTransition: "Clearfell|G1_2|皆伐荒野|皆伐荒野|AreaTransition",
    townNpcs: ["Una|烏娜|乌娜", "Renly|倫利|伦利", "Finn|芬恩|芬恩", "Hooded|HoodedOne|HoodedMentor|兜帽人|兜帽人"],
    questHints: "Secrets in the Dark|Mysterious Shade|Treacherous Ground|Ogham|黑暗中的秘密|神秘幽影|奥格姆",
  },
  "G1_2": {
    chapter: "act1", isTown: false,
    name: "Clearfell|皆伐荒野|皆伐荒野",
    bosses: "Beira|HagWitch|腐爛貝拉|腐烂贝拉|Boss|首領|首领",
    objectives: [PATTERNS.waypoint],
    landmarks: ["Beira of the Rotten|HagWitch|腐爛貝拉|腐烂贝拉", "Mud Burrow|泥沼陋居|泥沼陋居", "The Grelwood|葛瑞爾林|葛瑞尔林"],
    nextTransition: "Mud Burrow|The Grelwood|G1_3|G1_4|泥沼陋居|葛瑞爾林|葛瑞尔林",
    townNpcs: [],
    questHints: "Clearfell|Beira|Mud Burrow|Grelwood|皆伐|貝拉|贝拉|泥沼",
  },
  "G1_3": {
    chapter: "act1", isTown: false,
    name: "Mud Burrow|泥沼陋居|泥沼陋居",
    bosses: "Devourer|吞噬獸|吞噬兽|Boss|首領|首领",
    objectives: [PATTERNS.waypoint],
    landmarks: ["To Devourer|吞噬獸|吞噬兽"],
    nextTransition: "Clearfell|G1_2|皆伐荒野|皆伐荒野|AreaTransition",
    townNpcs: [],
    questHints: "Devourer|Mud Burrow|吞噬獸|吞噬兽|泥沼",
  },
  "G1_4": {
    chapter: "act1", isTown: false,
    name: "The Grelwood|葛瑞爾林|葛瑞尔林",
    bosses: "Brambleghast|Moving Bramble|移動荊棘|移动荆棘|Boss|首領|首领",
    objectives: ["Corpse Tree|Tree|尸樹|尸树", PATTERNS.waypoint],
    landmarks: ["The Corpse Tree|尸樹|尸树", "The Red Vale|赤谷|赤谷", "The Grim Tangle|纏繞幽暗|缠绕幽暗"],
    nextTransition: "The Red Vale|The Grim Tangle|G1_5|G1_6|赤谷|纏繞幽暗|缠绕幽暗",
    townNpcs: ["Una|烏娜|乌娜"],
    questHints: "Grelwood|Red Vale|Runic|葛瑞爾林|葛瑞尔林|赤谷|符文",
  },
  "G1_5": {
    chapter: "act1", isTown: false,
    name: "The Red Vale|赤谷|赤谷",
    bosses: "Rust King|鏽蝕之王|锈蚀之王|Boss|首領|首领",
    objectives: ["Obelisk|Altar|Runic|方尖碑|祭壇|祭坛|符文", PATTERNS.waypoint],
    landmarks: ["The Grelwood|葛瑞爾林|葛瑞尔林"],
    nextTransition: "The Grelwood|G1_4|葛瑞爾林|葛瑞尔林|Waypoint|傳送點|传送点",
    townNpcs: [],
    questHints: "Red Vale|Rust King|Runic|赤谷|鏽蝕|锈蚀",
  },
  "G1_6": {
    chapter: "act1", isTown: false,
    name: "The Grim Tangle|纏繞幽暗|缠绕幽暗",
    bosses: "Rotten Druid|Druid|腐朽德魯伊|腐朽德鲁伊|Boss|首領|首领",
    objectives: [PATTERNS.waypoint],
    landmarks: ["Den of the Druid|德魯伊巢穴|德鲁伊巢穴", "Cemetery of the Eternals|永恆墓園|永恒墓园"],
    nextTransition: "Cemetery of the Eternals|G1_7|永恆墓園|永恒墓园",
    townNpcs: [],
    questHints: "Grim Tangle|Cemetery|纏繞幽暗|缠绕幽暗|墓園|墓园",
  },
  "G1_7": {
    chapter: "act1", isTown: false,
    name: "Cemetery of the Eternals|永恆墓園|永恒墓园",
    bosses: "Lachlann|拉克蘭|拉克兰|Boss|首領|首领",
    objectives: [PATTERNS.waypoint, "Gate|Key|大門|大门|鑰匙|钥匙"],
    landmarks: ["Mausoleum of the Praetor|執政官陵墓|执政官陵墓", "Tomb of the Consort|妃子之墓|妃子之墓", "Hunting Grounds|Arena|狩獵場|狩猎场"],
    nextTransition: "Mausoleum of the Praetor|Tomb of the Consort|Hunting Grounds|G1_8|G1_9|G1_11|執政官陵墓|执政官陵墓|妃子之墓|狩獵場|狩猎场",
    townNpcs: ["Lachlann|拉克蘭|拉克兰"],
    questHints: "Cemetery|Lachlann|Mausoleum|Consort|永恆墓園|永恒墓园|拉克蘭|拉克兰",
  },
  "G1_8": {
    chapter: "act1", isTown: false,
    name: "Mausoleum of the Praetor|執政官陵墓|执政官陵墓",
    bosses: "Draven|Praetor|德雷文|執政官|执政官|Boss|首領|首领",
    objectives: ["Memorial|Key|Quest|紀念碑|纪念碑|任務|任务"],
    landmarks: ["MausoleumBoss|Boss|首領|首领", "Cemetery of the Eternals|永恆墓園|永恒墓园"],
    nextTransition: "Cemetery of the Eternals|G1_7|永恆墓園|永恒墓园",
    townNpcs: [],
    questHints: "Draven|Mausoleum|德雷文|陵墓",
  },
  "G1_9": {
    chapter: "act1", isTown: false,
    name: "Tomb of the Consort|妃子之墓|妃子之墓",
    bosses: "Asinia|Consort|阿西尼亞|阿西尼亚|Boss|首領|首领",
    objectives: ["Memorial|Key|Quest|紀念碑|纪念碑|任務|任务"],
    landmarks: ["Asinia|TombBoss|阿西尼亞|阿西尼亚|首領|首领"],
    nextTransition: "Cemetery of the Eternals|G1_7|永恆墓園|永恒墓园",
    townNpcs: [],
    questHints: "Asinia|Consort|阿西尼亞|阿西尼亚|妃子之墓",
  },
  "G1_10": {
    chapter: "act1", isTown: false,
    name: "Graveyard Arena|永恆墓園競技場|永恒墓园竞技场",
    bosses: "Lachlann|拉克蘭|拉克兰|Boss|首領|首领",
    objectives: [PATTERNS.questObject],
    landmarks: ["Hunting Grounds|狩獵場|狩猎场"],
    nextTransition: "Hunting Grounds|G1_11|狩獵場|狩猎场",
    townNpcs: [],
    questHints: "Lachlann|Hunting Grounds|拉克蘭|拉克兰|狩獵場|狩猎场",
  },
  "G1_11": {
    chapter: "act1", isTown: false,
    name: "Hunting Grounds|狩獵場|狩猎场",
    bosses: "Crowbell|鴉鐘|鸦钟|Boss|首領|首领",
    objectives: [PATTERNS.waypoint, "Ritual|祭祀"],
    landmarks: ["Crowbell Arena|鴉鐘競技场|鸦钟竞技场", "Freythorn|弗雷索恩", "Ogham Farmlands|奧格姆農田|奥格姆农田"],
    nextTransition: "Freythorn|Ogham Farmlands|G1_12|G1_13_1|弗雷索恩|奧格姆農田|奥格姆农田",
    townNpcs: [],
    questHints: "Crowbell|Freythorn|Hunting Grounds|鴉鐘|鸦钟|弗雷索恩|狩獵場|狩猎场",
  },
  "G1_12": {
    chapter: "act1", isTown: false,
    name: "Freythorn|弗雷索恩|弗雷索恩",
    bosses: "King in the Mists|迷霧之王|迷雾之王|Boss|首領|首领",
    objectives: ["Ritual|Altar|祭祀|祭壇|祭坛"],
    landmarks: ["The King in the Mists|CanopyArena|迷霧之王|迷雾之王", "Hunting Grounds|狩獵場|狩猎场"],
    nextTransition: "Hunting Grounds|G1_11|狩獵場|狩猎场",
    townNpcs: [],
    questHints: "King in the Mists|Freythorn|迷霧之王|迷雾之王|弗雷索恩",
  },
  "G1_13": {
    chapter: "act1", isTown: false,
    name: "Ogham Farmlands|奧格姆農田|奥格姆农田",
    bosses: "Boss|Unique|首領|首领",
    objectives: ["Una's Lute|Lute|魯特琴|鲁特琴", PATTERNS.waypoint],
    landmarks: ["Una's Lute|烏娜的魯特琴|乌娜的鲁特琴", "Ogham Village|奧格姆村|奥格姆村"],
    nextTransition: "Ogham Village|G1_13_2|奧格姆村|奥格姆村",
    townNpcs: [],
    questHints: "Lute|Ogham|魯特琴|鲁特琴|奧格姆|奥格姆",
  },
  "G1_13_1": {
    chapter: "act1", isTown: false,
    name: "Ogham Farmlands|奧格姆農田|奥格姆农田",
    bosses: "Boss|Unique|首領|首领",
    objectives: ["Una's Lute|Lute|魯特琴|鲁特琴", PATTERNS.waypoint],
    landmarks: ["Una's Lute|烏娜的魯特琴|乌娜的鲁特琴", "Ogham Village|奧格姆村|奥格姆村"],
    nextTransition: "Ogham Village|G1_13_2|奧格姆村|奥格姆村",
    townNpcs: [],
    questHints: "Lute|Ogham Farmlands|魯特琴|鲁特琴|奧格姆農田|奥格姆农田",
  },
  "G1_13_2": {
    chapter: "act1", isTown: false,
    name: "Ogham Village|奧格姆村|奥格姆村",
    bosses: "Executioner|劊子手|刽子手|Boss|首領|首领",
    objectives: ["Renly's Tools|Tools|Blacksmith|倫利的工具|伦利的工具", PATTERNS.waypoint],
    landmarks: ["Renly's Tools|倫利的工具|伦利的工具", "Executioner's Block|劊子手刑台|刽子手刑台"],
    nextTransition: "Manor Ramparts|G1_14|莊園城牆|庄园城墙",
    townNpcs: ["Leitis|萊蒂斯|莱蒂斯"],
    questHints: "Executioner|Renly|Ogham Village|劊子手|刽子手|倫利|伦利|奧格姆村|奥格姆村",
  },
  "G1_14": {
    chapter: "act1", isTown: false,
    name: "The Manor Ramparts|莊園城牆|庄园城墙",
    bosses: "Boss|Unique|首領|首领",
    objectives: ["Gallows|絞刑架|绞刑架", PATTERNS.waypoint],
    landmarks: ["Oghams Manor|Ogham Manor|奧格姆莊園|奥格姆庄园"],
    nextTransition: "Ogham Manor|Oghams Manor|G1_15|奧格姆莊園|奥格姆庄园",
    townNpcs: [],
    questHints: "Manor Ramparts|Ogham Manor|莊園城牆|庄园城墙|奧格姆莊園|奥格姆庄园",
  },
  "G1_15": {
    chapter: "act1", isTown: false,
    name: "Ogham Manor|奧格姆莊園|奥格姆庄园",
    bosses: "Geonor|Count|Candlemass|傑諾爾|杰诺尔|燭祭魔|烛祭魔|Boss|首領|首领",
    objectives: ["Candlemass|Altar|燭祭魔|烛祭魔|祭壇|祭坛", PATTERNS.waypoint],
    landmarks: ["Candlemass|燭祭魔|烛祭魔", "Stairs Down|向下樓梯|向下楼梯", "Throne of the Wolf|狼王寶座|狼王宝座"],
    nextTransition: "Clearfell Encampment|Ardura Caravan|G1_town|G2_1|皆伐營地|皆伐营地|阿杜拉商隊|阿杜拉商队",
    townNpcs: ["Hooded|兜帽人|兜帽人"],
    questHints: "Geonor|Iron Count|Ogham Manor|傑諾爾|杰诺尔|鐵伯爵|铁伯爵",
  },

  // ═══════════════ ACT 2 (G2_*) ═══════════════
  "G2_1": {
    chapter: "act2", isTown: false,
    name: "Vastiri Outskirts|瓦斯蒂里郊外|瓦斯蒂里郊外",
    bosses: "Rathbreaker|拉斯布雷克|拉斯布雷克|Boss|首領|首领",
    objectives: [PATTERNS.waypoint],
    landmarks: ["Raiders Cliffs|掠奪者懸崖|掠夺者悬崖", "Ardura Caravan|阿杜拉商隊|阿杜拉商队"],
    nextTransition: "Ardura Caravan|G2_town|阿杜拉商隊|阿杜拉商队|AreaTransition",
    townNpcs: ["Asala|阿薩拉|阿萨拉"],
    questHints: "Vastiri|Rathbreaker|Caravan|瓦斯蒂里|商隊|商队",
  },
  "G2_town": {
    chapter: "act2", isTown: true,
    name: "The Ardura Caravan|阿杜拉商隊|阿杜拉商队",
    bosses: "",
    objectives: [PATTERNS.healingWell, PATTERNS.waypoint, "Desert Map|Map|沙漠地圖|沙漠地图"],
    landmarks: ["Desert Map|Waypoint|沙漠地圖|沙漠地图|傳送點|传送点"],
    nextTransition: "Mawdun Quarry|Traitor's Passage|Halani Gates|Keth|Deshar|Dreadnought|G2_10_1|G2_2|AreaTransition|莫頓採石場|莫顿采石场|叛徒通道|哈拉尼之門|哈拉尼之门|凱斯|凯斯|戴沙爾|戴沙尔|無畏號|无畏号",
    townNpcs: ["Asala|阿薩拉|阿萨拉", "Zarka|扎卡|扎卡", "Shambrin|尚布林|尚布林", "Sekhema|塞赫瑪|塞赫玛", "Hooded|兜帽人|兜帽人"],
    questHints: "Trail of Corruption|Horn of the Vastiri|Jamanra|腐化之跡|腐化之迹|號角|号角|賈曼拉|贾曼拉",
  },
  "G2_2": {
    chapter: "act2", isTown: false,
    name: "Traitor's Passage|叛徒通道|叛徒通道",
    bosses: "Balbala|巴爾巴拉|巴尔巴拉|Boss|首領|首领",
    objectives: ["Prison of the Disgraced|Djinn Barya|恥辱之獄|耻辱之狱", PATTERNS.waypoint],
    landmarks: ["Prison of the Disgraced|恥辱之獄|耻辱之狱", "The Halani Gates|哈拉尼之門|哈拉尼之门"],
    nextTransition: "The Halani Gates|Halani Gates|G2_3|哈拉尼之門|哈拉尼之门",
    townNpcs: [],
    questHints: "Balbala|Traitor|Halani|巴爾巴拉|巴尔巴拉|叛徒|哈拉尼",
  },
  "G2_3": {
    chapter: "act2", isTown: false,
    name: "The Halani Gates|哈拉尼之門|哈拉尼之门",
    bosses: "Jamanra|賈曼拉|贾曼拉|Boss|首領|首领",
    objectives: [PATTERNS.waypoint, "Gate|大門|大门"],
    landmarks: ["Infested Tower|boss_arena|首領|首领"],
    nextTransition: "Ardura Caravan|Traitor's Passage|G2_town|G2_2|阿杜拉商隊|阿杜拉商队",
    townNpcs: ["Asala|阿薩拉|阿萨拉"],
    questHints: "Halani Gates|Jamanra|哈拉尼之門|哈拉尼之门|賈曼拉|贾曼拉",
  },
  "G2_4": { chapter: "act2", isTown: false, name: "Keth|凱斯|凯斯", bosses: "Kabala|卡巴拉|Boss|首領|首领", objectives: [PATTERNS.waypoint], landmarks: ["Kabala|卡巴拉", "The Lost City|失落之城"], nextTransition: "The Lost City|G2_4_2|失落之城", townNpcs: [], questHints: "Keth|Kabala|凱斯|凯斯|卡巴拉" },
  "G2_4_1": {
    chapter: "act2", isTown: false,
    name: "Keth|凱斯|凯斯",
    bosses: "Kabala|Constrictor Queen|卡巴拉|卡巴拉|Boss|首領|首领",
    objectives: [PATTERNS.waypoint, "Relic|聖物|圣物"],
    landmarks: ["Kabala|卡巴拉", "The Lost City|失落之城|失落之城"],
    nextTransition: "The Lost City|G2_4_2|失落之城|失落之城",
    townNpcs: [],
    questHints: "Keth|Kabala|Lost City|凱斯|凯斯|失落之城",
  },
  "G2_4_2": {
    chapter: "act2", isTown: false,
    name: "The Lost City|失落之城|失落之城",
    bosses: "Boss|Unique|首領|首领",
    objectives: [PATTERNS.waypoint],
    landmarks: ["Buried Shrines|埋葬神龕|埋葬神龛"],
    nextTransition: "Buried Shrines|G2_4_3|埋葬神龕|埋葬神龛",
    townNpcs: [],
    questHints: "Lost City|Buried Shrines|失落之城|埋葬神龕|埋葬神龛",
  },
  "G2_4_3": {
    chapter: "act2", isTown: false,
    name: "Buried Shrines|埋葬神龕|埋葬神龛",
    bosses: "Azarian|Essence of Water|阿札里安|阿扎里安|Boss|首領|首领",
    objectives: ["Elemental Offering|Water Goddess|元素獻祭|元素献祭|水之女神", PATTERNS.waypoint],
    landmarks: ["The Heart of Keth|凱斯之心|凯斯之心", "The Water Goddess|水之女神"],
    nextTransition: "Ardura Caravan|The Lost City|G2_town|G2_4_2|阿杜拉商隊|阿杜拉商队|失落之城",
    townNpcs: [],
    questHints: "Buried Shrines|Essence of Water|埋葬神龕|埋葬神龛",
  },
  "G2_5": { chapter: "act2", isTown: false, name: "Mastodon Badlands|乳齒象荒原|乳齿象荒原", bosses: "Boss|首領|首领", objectives: [PATTERNS.waypoint], landmarks: ["The Bone Pits|骸骨之坑"], nextTransition: "The Bone Pits|G2_5_2|骸骨之坑", townNpcs: [], questHints: "Mastodon|Bone Pits|乳齒象|乳齿象|骸骨之坑" },
  "G2_5_1": {
    chapter: "act2", isTown: false,
    name: "Mastodon Badlands|乳齒象荒原|乳齿象荒原",
    bosses: "Boss|Unique|首領|首领",
    objectives: ["Fossilised Memorial|化石紀念碑|化石纪念碑", PATTERNS.waypoint],
    landmarks: ["The Bone Pits|骸骨之坑|骸骨之坑", "Lightless Passage|無光通道|无光通道"],
    nextTransition: "The Bone Pits|G2_5_2|骸骨之坑|骸骨之坑",
    townNpcs: [],
    questHints: "Mastodon|Bone Pits|乳齒象|乳齿象|骸骨之坑",
  },
  "G2_5_2": {
    chapter: "act2", isTown: false,
    name: "The Bone Pits|骸骨之坑|骸骨之坑",
    bosses: "Iktab|Ekbab|Mastodon|伊克塔布|乳齒象|乳齿象|Boss|首領|首领",
    objectives: ["Sun Clan Relic|Horn|Relic|聖物|圣物|號角|号角"],
    landmarks: ["Blackrib Pit|MastodonArena|首領|首领"],
    nextTransition: "Mastodon Badlands|G2_5_1|乳齒象荒原|乳齿象荒原",
    townNpcs: [],
    questHints: "Bone Pits|Horn|骸骨之坑|號角|号角",
  },
  "G2_5_3": { chapter: "act2", isTown: false, name: "Buried Shrines|埋葬神龕|埋葬神龛", bosses: "Azarian|Boss|首領|首领", objectives: [PATTERNS.questObject], landmarks: ["The Heart of Keth|凱斯之心|凯斯之心"], nextTransition: "Ardura Caravan|G2_town|阿杜拉商隊|阿杜拉商队", townNpcs: [], questHints: "Buried Shrines|埋葬神龕|埋葬神龛" },
  "G2_6": {
    chapter: "act2", isTown: false,
    name: "Valley of the Titans|泰坦之谷|泰坦之谷",
    bosses: "Boss|Unique|首領|首领",
    objectives: ["Ancient Seal|Medallion|遠古封印|远古封印|徽章", PATTERNS.waypoint],
    landmarks: ["Ancient Seal|遠古封印|远古封印", "The Titan Grotto|泰坦石窟|泰坦石窟"],
    nextTransition: "The Titan Grotto|G2_7|泰坦石窟|泰坦石窟",
    townNpcs: [],
    questHints: "Titans|Ancient Seal|泰坦之谷|遠古封印|远古封印",
  },
  "G2_7": {
    chapter: "act2", isTown: false,
    name: "The Titan Grotto|泰坦石窟|泰坦石窟",
    bosses: "Zalmarath|Colossus|札瑪拉斯|扎玛拉斯|巨像|Boss|首領|首领",
    objectives: ["Flame Ruby|Relic|火焰紅寶石|火焰红宝石"],
    landmarks: ["Dais of Reckoning|Titan_Arena|首領|首领"],
    nextTransition: "Valley of the Titans|G2_6|泰坦之谷|泰坦之谷",
    townNpcs: [],
    questHints: "Titan Grotto|Zalmarath|泰坦石窟",
  },
  "G2_8": {
    chapter: "act2", isTown: false,
    name: "Deshar|戴沙爾|戴沙尔",
    bosses: "Boss|Unique|首領|首领",
    objectives: ["Final Letter|Fallen Dekhara|信件|信件", PATTERNS.waypoint],
    landmarks: ["Forgotten Corpses|被遺忘的屍體|被遗忘的尸体", "Path of Mourning|哀悼之路|哀悼之路"],
    nextTransition: "Path of Mourning|G2_9_1|哀悼之路|哀悼之路",
    townNpcs: [],
    questHints: "Deshar|Final Letter|Path of Mourning|戴沙爾|戴沙尔|哀悼之路",
  },
  "G2_9": { chapter: "act2", isTown: false, name: "Path of Mourning|哀悼之路|哀悼之路", bosses: "Boss|首領|首领", objectives: [PATTERNS.waypoint], landmarks: ["The Spires of Deshar|戴沙爾尖塔|戴沙尔尖塔"], nextTransition: "The Spires of Deshar|G2_9_2|戴沙爾尖塔|戴沙尔尖塔", townNpcs: [], questHints: "Path of Mourning|Spires|哀悼之路|尖塔" },
  "G2_9_1": {
    chapter: "act2", isTown: false,
    name: "Path of Mourning|哀悼之路|哀悼之路",
    bosses: "Boss|Unique|首領|首领",
    objectives: [PATTERNS.waypoint],
    landmarks: ["The Spires of Deshar|戴沙爾尖塔|戴沙尔尖塔"],
    nextTransition: "The Spires of Deshar|G2_9_2|戴沙爾尖塔|戴沙尔尖塔",
    townNpcs: [],
    questHints: "Path of Mourning|Spires of Deshar|哀悼之路|戴沙爾尖塔|戴沙尔尖塔",
  },
  "G2_9_2": {
    chapter: "act2", isTown: false,
    name: "The Spires of Deshar|戴沙爾尖塔|戴沙尔尖塔",
    bosses: "Tor Gul|托古爾|托古尔|Boss|首領|首领",
    objectives: ["Sisters of Garukhan|Shrine|加魯汗姐妹|加鲁汗姐妹|神龕|神龛"],
    landmarks: ["Sisters of Garukhan|加魯汗姐妹|加鲁汗姐妹", "Arena|PillarArena|競技場|竞技场"],
    nextTransition: "Path of Mourning|Ardura Caravan|G2_9_1|G2_town|哀悼之路|阿杜拉商隊|阿杜拉商队",
    townNpcs: [],
    questHints: "Spires of Deshar|Tor Gul|Garukhan|戴沙爾尖塔|戴沙尔尖塔",
  },
  "G2_10": { chapter: "act2", isTown: false, name: "Mawdun Quarry|莫頓採石場|莫顿采石场", bosses: "Boss|首領|首领", objectives: [PATTERNS.waypoint], landmarks: ["Mawdun Mine|莫頓礦井|莫顿矿井"], nextTransition: "Mawdun Mine|G2_10_2|莫頓礦井|莫顿矿井", townNpcs: [], questHints: "Mawdun|莫頓|莫顿" },
  "G2_10_1": {
    chapter: "act2", isTown: false,
    name: "Mawdun Quarry|莫頓採石場|莫顿采石场",
    bosses: "Boss|Unique|首領|首领",
    objectives: [PATTERNS.waypoint],
    landmarks: ["Mawdun Mine|莫頓礦井|莫顿矿井"],
    nextTransition: "Mawdun Mine|G2_10_2|莫頓礦井|莫顿矿井",
    townNpcs: [],
    questHints: "Mawdun Quarry|Mawdun Mine|莫頓採石場|莫顿采石场|莫頓礦井|莫顿矿井",
  },
  "G2_10_2": {
    chapter: "act2", isTown: false,
    name: "Mawdun Mine|莫頓礦井|莫顿矿井",
    bosses: "Rudja|Dread Engineer|魯賈|鲁贾|Boss|首領|首领",
    objectives: ["Risu|Cage|里蘇|里苏|牢籠|牢笼"],
    landmarks: ["Munitions Bunker|Foundry_Bossroom|首領|首领"],
    nextTransition: "Mawdun Quarry|Ardura Caravan|G2_10_1|G2_town|莫頓採石場|莫顿采石场|阿杜拉商隊|阿杜拉商队",
    townNpcs: ["Risu|里蘇|里苏"],
    questHints: "Mawdun Mine|Rudja|Risu|莫頓礦井|莫顿矿井",
  },
  "G2_10_3": { chapter: "act2", isTown: false, name: "The Spires of Deshar|戴沙爾尖塔|戴沙尔尖塔", bosses: "Tor Gul|Boss|首領|首领", objectives: ["Garukhan|Shrine|神龕|神龛"], landmarks: ["Arena|競技場|竞技场"], nextTransition: "Ardura Caravan|G2_town|阿杜拉商隊|阿杜拉商队", townNpcs: [], questHints: "Spires of Deshar|戴沙爾尖塔|戴沙尔尖塔" },
  "G2_11": { chapter: "act2", isTown: false, name: "The Halani Wastes|哈拉尼荒原|哈拉尼荒原", bosses: "Boss|首領|首领", objectives: [PATTERNS.waypoint], landmarks: ["The Dreadnought|無畏號|无畏号"], nextTransition: "The Dreadnought|G2_12_1|無畏號|无畏号", townNpcs: [], questHints: "Halani|Dreadnought|哈拉尼|無畏號|无畏号" },
  "G2_12": { chapter: "act2", isTown: false, name: "The Dreadnought|無畏號|无畏号", bosses: "Boss|首領|首领", objectives: [PATTERNS.waypoint], landmarks: ["Dreadnought Vanguard|無畏號先鋒|无畏号先锋"], nextTransition: "Dreadnought Vanguard|G2_12_2|無畏號先鋒|无畏号先锋", townNpcs: [], questHints: "Dreadnought|無畏號|无畏号" },
  "G2_12_1": {
    chapter: "act2", isTown: false,
    name: "The Dreadnought|無畏號|无畏号",
    bosses: "Boss|Unique|首領|首领",
    objectives: [PATTERNS.waypoint],
    landmarks: ["Dreadnought Vanguard|無畏號先鋒|无畏号先锋"],
    nextTransition: "Dreadnought Vanguard|G2_12_2|無畏號先鋒|无畏号先锋",
    townNpcs: [],
    questHints: "Dreadnought|無畏號|无畏号",
  },
  "G2_12_2": {
    chapter: "act2", isTown: false,
    name: "Dreadnought Vanguard|無畏號先鋒|无畏号先锋",
    bosses: "Jamanra|Abomination|賈曼拉|贾曼拉|Boss|首領|首领",
    objectives: [PATTERNS.questObject],
    landmarks: ["The Faridun Throne|DreadnoughtArena|法里頓王座|法里顿王座"],
    nextTransition: "Ardura Caravan|Sandswept Marsh|G2_town|G3_1|阿杜拉商隊|阿杜拉商队|沙風沼澤|沙风沼泽",
    townNpcs: ["Asala|阿薩拉|阿萨拉", "Hooded|兜帽人|兜帽人"],
    questHints: "Jamanra|Dreadnought Vanguard|賈曼拉|贾曼拉|無畏號先鋒|无畏号先锋",
  },
  "G2_13": { chapter: "act2", isTown: false, name: "Trial of the Sekhemas|塞赫瑪試煉|塞赫玛试炼", bosses: "Boss|首領|首领", objectives: ["Relic Altar|聖物祭壇|圣物祭坛"], landmarks: ["Relic Altar|聖物祭壇|圣物祭坛"], nextTransition: "Ardura Caravan|G2_town|阿杜拉商隊|阿杜拉商队", townNpcs: ["Balbala|巴爾巴拉|巴尔巴拉"], questHints: "Sekhemas|Trial|塞赫瑪|塞赫玛" },

  // ═══════════════ ACT 3 (G3_*) ═══════════════
  "G3_1": {
    chapter: "act3", isTown: false,
    name: "Sandswept Marsh|沙風沼澤|沙风沼泽",
    bosses: "Rootdredge|Foul Ritual|根沼怪|Boss|首領|首领",
    objectives: ["Orok Campfire|營火|营火", PATTERNS.waypoint],
    landmarks: ["Foul Ritual|邪惡祭祀|邪恶祭祀", "Ziggurat Encampment|神塔營地|神塔营地"],
    nextTransition: "Ziggurat Encampment|G3_town|神塔營地|神塔营地|AreaTransition",
    townNpcs: [],
    questHints: "Sandswept Marsh|Ziggurat|沙風沼澤|沙风沼泽|神塔",
  },
  "G3_town": {
    chapter: "act3", isTown: true,
    name: "Ziggurat Encampment|神塔營地|神塔营地",
    bosses: "",
    objectives: [PATTERNS.healingWell, PATTERNS.waypoint, "Gateway|Portal|時空門|时空门"],
    landmarks: ["Jungle Ruins|叢林廢墟|丛林废墟", "Utzaal|烏扎爾|乌扎尔"],
    nextTransition: "Jungle Ruins|Infested Barrens|Utzaal|G3_3|G3_2_1|G3_14|叢林廢墟|丛林废墟|蔓延荒原|烏扎爾|乌扎尔|AreaTransition",
    townNpcs: ["Alva|阿爾瓦|阿尔瓦", "Servi|塞爾維|塞尔维", "Oswald|奧斯瓦爾德|奥斯瓦尔德", "Hooded|兜帽人|兜帽人", "Doryani|多里亞尼|多里亚尼"],
    questHints: "Legacy of the Vaal|Doryani|Ziggurat|瓦爾遺產|瓦尔遗产|多里亞尼|多里亚尼",
  },
  "G3_2": { chapter: "act3", isTown: false, name: "Infested Barrens|蔓延荒原|蔓延荒原", bosses: "Boss|首領|首领", objectives: ["Canal Mechanism|水渠機關|水渠机关", PATTERNS.waypoint], landmarks: ["Chimeral Wetlands|奇美拉濕地|奇美拉湿地", "The Azak Bog|阿扎克泥沼", "The Matlan Waterways|馬特蘭水道|马特兰水道"], nextTransition: "Chimeral Wetlands|The Azak Bog|The Matlan Waterways|G3_5|G3_7|G3_2_2|奇美拉濕地|奇美拉湿地|阿扎克泥沼|馬特蘭水道|马特兰水道", townNpcs: [], questHints: "Infested Barrens|Matlan|蔓延荒原|馬特蘭|马特兰" },
  "G3_2_1": {
    chapter: "act3", isTown: false,
    name: "Infested Barrens|蔓延荒原|蔓延荒原",
    bosses: "Boss|Unique|首領|首领",
    objectives: ["Canal Mechanism|Altar|水渠機關|水渠机关", PATTERNS.waypoint],
    landmarks: ["Chimeral Wetlands|奇美拉濕地|奇美拉湿地", "The Azak Bog|阿扎克泥沼|阿扎克泥沼", "The Matlan Waterways|馬特蘭水道|马特兰水道"],
    nextTransition: "Chimeral Wetlands|The Azak Bog|The Matlan Waterways|G3_5|G3_7|G3_2_2|奇美拉濕地|奇美拉湿地|阿扎克泥沼|馬特蘭水道|马特兰水道",
    townNpcs: [],
    questHints: "Infested Barrens|Chimeral|Azak|Matlan|蔓延荒原|奇美拉|阿扎克|馬特蘭|马特兰",
  },
  "G3_2_2": {
    chapter: "act3", isTown: false,
    name: "The Matlan Waterways|馬特蘭水道|马特兰水道",
    bosses: "Boss|Unique|首領|首领",
    objectives: ["Waterways Lever|Lever|水道機關|水道机关|拉桿|拉杆", PATTERNS.waypoint],
    landmarks: ["Waterways Lever|機關|机关", "Narag's Hut|納拉格小屋|纳拉格小屋"],
    nextTransition: "The Drowned City|Ziggurat Encampment|G3_8|G3_town|沉沒之城|沉没之城|神塔營地|神塔营地",
    townNpcs: [],
    questHints: "Matlan Waterways|Lever|馬特蘭水道|马特兰水道",
  },
  "G3_3": {
    chapter: "act3", isTown: false,
    name: "Jungle Ruins|叢林廢墟|丛林废墟",
    bosses: "Mighty Silverfist|Monkeee|巨銀拳|巨银拳|Boss|首領|首领",
    objectives: [PATTERNS.waypoint],
    landmarks: ["The Venom Crypts|劇毒地穴|剧毒地穴", "Infested Barrens|蔓延荒原|蔓延荒原"],
    nextTransition: "The Venom Crypts|Infested Barrens|G3_4|G3_2_1|劇毒地穴|剧毒地穴|蔓延荒原",
    townNpcs: [],
    questHints: "Jungle Ruins|Venom Crypts|Silverfist|叢林廢墟|丛林废墟|劇毒地穴|剧毒地穴",
  },
  "G3_4": {
    chapter: "act3", isTown: false,
    name: "The Venom Crypts|劇毒地穴|剧毒地穴",
    bosses: "Boss|Unique|首領|首领",
    objectives: ["Corpse|Altar|Venom|屍體|尸体|祭壇|祭坛|毒液"],
    landmarks: ["Quest close|Altar|祭壇|祭坛", "Jungle Ruins|叢林廢墟|丛林废墟"],
    nextTransition: "Jungle Ruins|G3_3|叢林廢墟|丛林废墟",
    townNpcs: [],
    questHints: "Venom Crypts|Servi|劇毒地穴|剧毒地穴",
  },
  "G3_5": {
    chapter: "act3", isTown: false,
    name: "Chimeral Wetlands|奇美拉濕地|奇美拉湿地",
    bosses: "Xyclucian|Chimera|奇美拉|Boss|首領|首领",
    objectives: [PATTERNS.waypoint],
    landmarks: ["Jiquani's Machinarium|吉夸尼機械廳|吉夸尼机械厅", "The Temple of Chaos|混沌神殿|混沌神殿"],
    nextTransition: "Jiquani's Machinarium|G3_6_1|吉夸尼機械廳|吉夸尼机械厅",
    townNpcs: [],
    questHints: "Chimeral Wetlands|Machinarium|奇美拉濕地|奇美拉湿地|機械廳|机械厅",
  },
  "G3_6": { chapter: "act3", isTown: false, name: "Jiquani's Machinarium|吉夸尼機械廳|吉夸尼机械厅", bosses: "Blackjaw|黑顎|黑颚|Boss|首領|首领", objectives: ["Soul Core|魂核"], landmarks: ["Jiquani's Sanctum|吉夸尼聖殿|吉夸尼圣殿"], nextTransition: "Jiquani's Sanctum|G3_6_2|吉夸尼聖殿|吉夸尼圣殿", townNpcs: [], questHints: "Machinarium|Soul Core|機械廳|机械厅|魂核" },
  "G3_6_1": {
    chapter: "act3", isTown: false,
    name: "Jiquani's Machinarium|吉夸尼機械廳|吉夸尼机械厅",
    bosses: "Blackjaw|Oubliette|黑顎|黑颚|Boss|首領|首领",
    objectives: ["Soul Core|Altar|Pedestal|魂核|祭壇|祭坛", PATTERNS.waypoint],
    landmarks: ["The Oubliette|密牢", "Jiquani's Sanctum|吉夸尼聖殿|吉夸尼圣殿"],
    nextTransition: "Jiquani's Sanctum|G3_6_2|吉夸尼聖殿|吉夸尼圣殿",
    townNpcs: [],
    questHints: "Machinarium|Blackjaw|Soul Core|機械廳|机械厅|魂核",
  },
  "G3_6_2": {
    chapter: "act3", isTown: false,
    name: "Jiquani's Sanctum|吉夸尼聖殿|吉夸尼圣殿",
    bosses: "Zicoatl|Warden of the Core|齊科阿特爾|齐科阿特尔|Boss|首領|首领",
    objectives: ["Generator|Soul Core|Corruption Altar|發電機|发电机|魂核|腐化祭壇|腐化祭坛"],
    landmarks: ["Generator|發電機|发电机", "Boss|BossWall|首領|首领"],
    nextTransition: "Infested Barrens|Ziggurat Encampment|G3_2_1|G3_town|蔓延荒原|神塔營地|神塔营地",
    townNpcs: [],
    questHints: "Sanctum|Generator|Zicoatl|聖殿|圣殿|發電機|发电机",
  },
  "G3_7": {
    chapter: "act3", isTown: false,
    name: "The Azak Bog|阿扎克泥沼|阿扎克泥沼",
    bosses: "Ignagduk|Bog Witch|伊格納格杜克|伊格纳格杜克|沼澤女巫|沼泽女巫|Boss|首領|首领",
    objectives: [PATTERNS.waypoint],
    landmarks: ["Ignagduk|BurningWitchArena|沼澤女巫|沼泽女巫"],
    nextTransition: "Infested Barrens|G3_2_1|蔓延荒原|蔓延荒原",
    townNpcs: [],
    questHints: "Azak Bog|Ignagduk|阿扎克泥沼|沼澤女巫|沼泽女巫",
  },
  "G3_8": {
    chapter: "act3", isTown: false,
    name: "The Drowned City|沉沒之城|沉没之城",
    bosses: "Boss|Unique|首領|首领",
    objectives: [PATTERNS.waypoint],
    landmarks: ["The Molten Vault|熔火寶庫|熔火宝库", "Apex of Filth|污穢之巔|污秽之巅"],
    nextTransition: "The Molten Vault|Apex of Filth|G3_9|G3_11|熔火寶庫|熔火宝库|污穢之巔|污秽之巅",
    townNpcs: [],
    questHints: "Drowned City|Molten Vault|Apex of Filth|沉沒之城|沉没之城|熔火寶庫|熔火宝库|污穢之巔|污秽之巅",
  },
  "G3_9": {
    chapter: "act3", isTown: false,
    name: "The Molten Vault|熔火寶庫|熔火宝库",
    bosses: "Mektul|Forgemaster|梅克圖爾|梅克图尔|鍛造大師|锻造大师|Boss|首領|首领",
    objectives: ["Hammer|Reforging|戰錘|战锤|重鑄|重铸"],
    landmarks: ["Mektul|BossChannel|梅克圖爾|梅克图尔"],
    nextTransition: "The Drowned City|G3_8|沉沒之城|沉没之城",
    townNpcs: [],
    questHints: "Molten Vault|Mektul|熔火寶庫|熔火宝库|梅克圖爾|梅克图尔",
  },
  "G3_10": { chapter: "act3", isTown: false, name: "The Temple of Chaos|混沌試煉神殿|混沌试炼神殿", bosses: "Boss|首領|首领", objectives: [PATTERNS.questObject], landmarks: ["Temple of Chaos|混沌神殿"], nextTransition: "Chimeral Wetlands|G3_5|奇美拉濕地|奇美拉湿地", townNpcs: [], questHints: "Temple of Chaos|混沌神殿" },
  "G3_11": {
    chapter: "act3", isTown: false,
    name: "Apex of Filth|污穢之巔|污秽之巅",
    bosses: "Queen of Filth|污穢女王|污秽女王|Boss|首領|首领",
    objectives: ["Idol|Cauldron|神像|坩堝|坩埚", PATTERNS.waypoint],
    landmarks: ["Queen of Filth|AggoratArena|污穢女王|污秽女王"],
    nextTransition: "The Drowned City|Temple of Kopec|G3_8|G3_12|沉沒之城|沉没之城|科佩克神殿",
    townNpcs: [],
    questHints: "Apex of Filth|Queen of Filth|污穢之巔|污秽之巅|污穢女王|污秽女王",
  },
  "G3_12": {
    chapter: "act3", isTown: false,
    name: "Temple of Kopec|科佩克神殿|科佩克神殿",
    bosses: "Ketzuli|Sun Priest|凱祖利|凯祖利|太陽祭司|太阳祭司|Boss|首領|首领",
    objectives: [PATTERNS.waypoint],
    landmarks: ["Stairs Up|向上樓梯|向上楼梯", "Ziggurat Encampment|神塔營地|神塔营地"],
    nextTransition: "Ziggurat Encampment|Utzaal|G3_town|G3_14|神塔營地|神塔营地|烏扎爾|乌扎尔",
    townNpcs: ["Alva|阿爾瓦|阿尔瓦"],
    questHints: "Kopec|Ketzuli|Utzaal|科佩克|烏扎爾|乌扎尔",
  },
  "G3_13": { chapter: "act3", isTown: false, name: "The Temple of Chaos|混沌神殿|混沌神殿", bosses: "Boss|首領|首领", objectives: [PATTERNS.questObject], landmarks: ["Altar|祭壇|祭坛"], nextTransition: "Chimeral Wetlands|G3_5|奇美拉濕地|奇美拉湿地", townNpcs: [], questHints: "Chaos|混沌" },
  "G3_14": {
    chapter: "act3", isTown: false,
    name: "Utzaal|烏扎爾|乌扎尔",
    bosses: "Viper Napuatzi|納普阿齊|纳普阿齐|Boss|首領|首领",
    objectives: [PATTERNS.waypoint],
    landmarks: ["Aggorat|阿戈拉特|阿戈拉特"],
    nextTransition: "Aggorat|G3_16|阿戈拉特|阿戈拉特",
    townNpcs: [],
    questHints: "Utzaal|Viper|Aggorat|烏扎爾|乌扎尔|阿戈拉特",
  },
  "G3_15": { chapter: "act3", isTown: false, name: "Utzaal|烏扎爾|乌扎尔", bosses: "Viper Napuatzi|Boss|首領|首领", objectives: [PATTERNS.waypoint], landmarks: ["Aggorat|阿戈拉特"], nextTransition: "Aggorat|G3_16|阿戈拉特", townNpcs: [], questHints: "Utzaal|烏扎爾|乌扎尔" },
  "G3_16": {
    chapter: "act3", isTown: false,
    name: "Aggorat|阿戈拉特|阿戈拉特",
    bosses: "Boss|Unique|首領|首领",
    objectives: ["Sacrificial Dagger|Altar|祭祀匕首|祭壇|祭坛", PATTERNS.waypoint],
    landmarks: ["Sacrificial Dagger|祭祀匕首", "The Black Chambers|黑曜秘室|黑曜秘室"],
    nextTransition: "The Black Chambers|G3_17|黑曜秘室|黑曜秘室",
    townNpcs: [],
    questHints: "Aggorat|Black Chambers|Sacrificial|阿戈拉特|黑曜秘室",
  },
  "G3_17": {
    chapter: "act3", isTown: false,
    name: "The Black Chambers|黑曜秘室|黑曜秘室",
    bosses: "Doryani|Royal Thaumaturge|多里亞尼|多里亚尼|Boss|首領|首领",
    objectives: [PATTERNS.questObject],
    landmarks: ["Arena|Doryani_Arena|競技場|竞技场"],
    nextTransition: "Ziggurat Encampment|Kingsmarch|G3_town|G4_town|神塔營地|神塔营地|金斯馬奇港|金斯马奇港",
    townNpcs: ["Doryani|多里亞尼|多里亚尼", "Alva|阿爾瓦|阿尔瓦"],
    questHints: "Black Chambers|Doryani|黑曜秘室|多里亞尼|多里亚尼",
  },

  // ═══════════════ ACT 4 (G4_*) ═══════════════
  "G4_town": {
    chapter: "act4", isTown: true,
    name: "Kingsmarch|金斯馬奇港|金斯马奇港",
    bosses: "",
    objectives: [PATTERNS.healingWell, PATTERNS.waypoint],
    landmarks: ["Boat|Ship|船|小船", "Waypoint|傳送點|传送点"],
    nextTransition: "Isle of Kin|Kedge Bay|Whakapanu|Shrike|Abandoned Prison|Ngakanu|Boat|G4_1_1|G4_2_1|G4_3_1|G4_11_1|親族之島|亲族之岛|凱奇灣|凯奇湾|瓦卡帕努島|瓦卡帕努岛|小船|AreaTransition",
    townNpcs: ["Makoru|馬科魯|马科鲁", "Tujen|圖金|图金", "Dannig|丹尼格|丹尼格", "Rog|羅格|罗格", "Ange|安格|安格", "Hooded|兜帽人|兜帽人", "Doryani|多里亞尼|多里亚尼"],
    questHints: "Search|Karui|Weapon|Kingsmarch|Ngakanu|卡魯|卡鲁|金斯馬奇|金斯马奇|恩加卡努",
  },
  "G4_1": { chapter: "act4", isTown: false, name: "Isle of Kin|親族之島|亲族之岛", bosses: "Boss|首領|首领", objectives: [PATTERNS.waypoint], landmarks: ["Volcanic Warrens|火山巢穴"], nextTransition: "Volcanic Warrens|G4_1_2|火山巢穴", townNpcs: [], questHints: "Isle of Kin|親族之島|亲族之岛" },
  "G4_1_1": {
    chapter: "act4", isTown: false,
    name: "Isle of Kin|親族之島|亲族之岛",
    bosses: "Blind Beast|Goblin|盲獸|盲兽|地精|Boss|首領|首领",
    objectives: ["Treasure|Quest|寶藏|宝藏|任務|任务", PATTERNS.waypoint],
    landmarks: ["Goblin Arena|地精競技場|地精竞技场", "Volcanic Warrens|火山巢穴|火山巢穴"],
    nextTransition: "Volcanic Warrens|G4_1_2|火山巢穴|火山巢穴",
    townNpcs: [],
    questHints: "Isle of Kin|Volcanic Warrens|親族之島|亲族之岛|火山巢穴",
  },
  "G4_1_2": {
    chapter: "act4", isTown: false,
    name: "Volcanic Warrens|火山巢穴|火山巢穴",
    bosses: "Krutog|Lord of Kin|克魯托格|克鲁托格|Boss|首領|首领",
    objectives: [PATTERNS.questObject],
    landmarks: ["Goblin Arena|地精競技場|地精竞技场"],
    nextTransition: "Isle of Kin|Kingsmarch|G4_1_1|G4_town|親族之島|亲族之岛|金斯馬奇港|金斯马奇港",
    townNpcs: [],
    questHints: "Volcanic Warrens|Krutog|火山巢穴",
  },
  "G4_2": { chapter: "act4", isTown: false, name: "Kedge Bay|凱奇灣|凯奇湾", bosses: "Boss|首領|首领", objectives: [PATTERNS.waypoint], landmarks: ["Journey's End|旅程終點|旅程终点"], nextTransition: "Journey's End|G4_2_2|旅程終點|旅程终点", townNpcs: [], questHints: "Kedge Bay|凱奇灣|凯奇湾" },
  "G4_2_1": {
    chapter: "act4", isTown: false,
    name: "Kedge Bay|凱奇灣|凯奇湾",
    bosses: "Boss|Unique|首領|首领",
    objectives: ["Deadman Chest|Chest|Quest|寶箱|宝箱|任務|任务", PATTERNS.waypoint],
    landmarks: ["Journey's end|Journey's End|旅程終點|旅程终点"],
    nextTransition: "Journey's End|Journey's end|G4_2_2|旅程終點|旅程终点",
    townNpcs: [],
    questHints: "Kedge Bay|Journey's End|凱奇灣|凯奇湾|旅程終點|旅程终点",
  },
  "G4_2_2": {
    chapter: "act4", isTown: false,
    name: "Journey's End|旅程終點|旅程终点",
    bosses: "Captain Hartlin|Hartlin|哈特林船長|哈特林船长|Boss|首領|首领",
    objectives: [PATTERNS.questObject],
    landmarks: ["Captain Hartlin|哈特林|Boss|首領|首领"],
    nextTransition: "Kedge Bay|Kingsmarch|G4_2_1|G4_town|凱奇灣|凯奇湾|金斯馬奇港|金斯马奇港",
    townNpcs: [],
    questHints: "Journey's End|Hartlin|旅程終點|旅程终点|哈特林",
  },
  "G4_3": { chapter: "act4", isTown: false, name: "Whakapanu Island|瓦卡帕努島|瓦卡帕努岛", bosses: "Shark|巨鯊|巨鲨|Boss|首領|首领", objectives: [PATTERNS.waypoint], landmarks: ["Singing Caverns|吟唱洞窟"], nextTransition: "Singing Caverns|G4_3_2|吟唱洞窟", townNpcs: [], questHints: "Whakapanu|瓦卡帕努" },
  "G4_3_1": {
    chapter: "act4", isTown: false,
    name: "Whakapanu Island|瓦卡帕努島|瓦卡帕努岛",
    bosses: "Great White|Shark|巨鯊|巨鲨|Boss|首領|首领",
    objectives: [PATTERNS.waypoint],
    landmarks: ["Boss - Shark|巨鯊|巨鲨", "Singing Caverns|吟唱洞窟|吟唱洞窟"],
    nextTransition: "Singing Caverns|G4_3_2|吟唱洞窟|吟唱洞窟",
    townNpcs: [],
    questHints: "Whakapanu|Singing Caverns|瓦卡帕努|吟唱洞窟",
  },
  "G4_3_2": {
    chapter: "act4", isTown: false,
    name: "Singing Caverns|吟唱洞窟|吟唱洞窟",
    bosses: "Diamora|Siren|海妖|Boss|首領|首领",
    objectives: ["Humming Pearl|Pearl|Quest|珍珠|任務|任务"],
    landmarks: ["Boss - Siren|海妖", "Humming Pearl|珍珠"],
    nextTransition: "Whakapanu Island|Kingsmarch|G4_3_1|G4_town|瓦卡帕努島|瓦卡帕努岛|金斯馬奇港|金斯马奇港",
    townNpcs: [],
    questHints: "Singing Caverns|Siren|Pearl|吟唱洞窟|海妖|珍珠",
  },
  "G4_4": { chapter: "act4", isTown: false, name: "Halls of the Dead|亡者之廳|亡者之厅", bosses: "Yama|閻魔|阎魔|Boss|首領|首领", objectives: ["Test|Altar|試煉|试炼|祭壇|祭坛"], landmarks: ["Boss - Yama|閻魔|阎魔"], nextTransition: "Kingsmarch|G4_town|金斯馬奇港|金斯马奇港", townNpcs: [], questHints: "Halls of the Dead|Yama|亡者之廳|亡者之厅|閻魔|阎魔" },
  "G4_4_1": {
    chapter: "act4", isTown: false,
    name: "Eye of Hinekora|希妮科拉之眼|希妮科拉之眼",
    bosses: "Boss|Unique|首領|首领",
    objectives: ["Pay respects|Altar|祭壇|祭坛", PATTERNS.waypoint],
    landmarks: ["Hall of the dead|亡者之廳|亡者之厅"],
    nextTransition: "Halls of the Dead|Hall of the dead|G4_4_2|亡者之廳|亡者之厅",
    townNpcs: [],
    questHints: "Hinekora|Shrike|Halls of the Dead|希妮科拉|亡者之廳|亡者之厅",
  },
  "G4_4_2": {
    chapter: "act4", isTown: false,
    name: "Halls of the Dead|亡者之廳|亡者之厅",
    bosses: "Yama|閻魔|阎魔|Boss|首領|首领",
    objectives: ["Test|Tattoo|Hinekora|試煉|试炼|紋身|纹身"],
    landmarks: ["3 Test Areas|試煉|试炼", "Boss - Yama|閻魔|阎魔"],
    nextTransition: "Eye of Hinekora|Kingsmarch|G4_4_1|G4_town|希妮科拉之眼|金斯馬奇港|金斯马奇港",
    townNpcs: [],
    questHints: "Halls of the Dead|Yama|亡者之廳|亡者之厅|閻魔|阎魔",
  },
  "G4_5": { chapter: "act4", isTown: false, name: "Abandoned Prison|被棄監獄|被弃监狱", bosses: "Boss|首領|首领", objectives: ["Chapel|Key|鑰匙|钥匙"], landmarks: ["Solitary Confinement|孤寂拘留所"], nextTransition: "Solitary Confinement|G4_5_2|孤寂拘留所", townNpcs: [], questHints: "Prison|監獄|监狱" },
  "G4_5_1": {
    chapter: "act4", isTown: false,
    name: "Abandoned Prison|被棄監獄|被弃监狱",
    bosses: "Boss|Unique|首領|首领",
    objectives: ["Chapel|Key|Armoury|鑰匙|钥匙|軍械庫|军械库", PATTERNS.waypoint],
    landmarks: ["Dungeon entrance down|向下入口", "Solitary Confinement|孤寂拘留所|孤寂拘留所"],
    nextTransition: "Solitary Confinement|Dungeon entrance down|G4_5_2|孤寂拘留所|向下入口",
    townNpcs: [],
    questHints: "Abandoned Prison|Solitary|被棄監獄|被弃监狱|孤寂拘留所",
  },
  "G4_5_2": {
    chapter: "act4", isTown: false,
    name: "Solitary Confinement|孤寂拘留所|孤寂拘留所",
    bosses: "Prisoner|Warden|囚犯|典獄長|典狱长|Boss|首領|首领",
    objectives: ["Warden|Chapel|Key|典獄長|典狱长|鑰匙|钥匙"],
    landmarks: ["Boss|Maximumprison|首領|首领", "Warden office|典獄長辦公室|典狱长办公室"],
    nextTransition: "Abandoned Prison|Kingsmarch|G4_5_1|G4_town|被棄監獄|被弃监狱|金斯馬奇港|金斯马奇港",
    townNpcs: [],
    questHints: "Solitary Confinement|Prisoner|孤寂拘留所",
  },
  "G4_6": { chapter: "act4", isTown: false, name: "Arastas|阿拉斯塔島|阿拉斯塔岛", bosses: "Torvian|托維安|托维安|Boss|首領|首领", objectives: ["Bell|鐘|钟"], landmarks: ["Excavation|挖掘營地|挖掘营地"], nextTransition: "Excavation|G4_8|G4_9|挖掘營地|挖掘营地", townNpcs: [], questHints: "Arastas|阿拉斯塔" },
  "G4_7": {
    chapter: "act4", isTown: false,
    name: "Shrike Island|伯勞之島|伯劳之岛",
    bosses: "Scourge of the Skies|Shrike|天空災厄|天空灾厄|Boss|首領|首领",
    objectives: ["Map piece|Birdnest|Quest|地圖碎片|地图碎片|任務|任务"],
    landmarks: ["Quest - Map piece|地圖碎片|地图碎片", "Arena|競技場|竞技场"],
    nextTransition: "Kingsmarch|G4_town|金斯馬奇港|金斯马奇港|AreaTransition",
    townNpcs: [],
    questHints: "Shrike|Arastas|Map|伯勞|伯劳|阿拉斯塔",
  },
  "G4_8": { chapter: "act4", isTown: false, name: "The Excavation|挖掘營地|挖掘营地", bosses: "Benedictus|本尼迪克圖斯|本尼迪克图斯|Boss|首領|首领", objectives: ["Bell|鐘|钟"], landmarks: ["Boss|首領|首领"], nextTransition: "Precursor Ruins|Ngakanu|G4_10|G4_11_1|先驅遺跡|先驱遗迹|恩加卡努", townNpcs: [], questHints: "Excavation|挖掘" },
  "G4_8b": {
    chapter: "act4", isTown: false,
    name: "Twilight Island|暮光之島|暮光之岛",
    bosses: "Torvian|Boss|托維安|托维安|首領|首领",
    objectives: ["Bell|TwilightLighthouse|鐘|钟"],
    landmarks: ["Bell|鐘|钟", "Boss|TwilightArena|首領|首领"],
    nextTransition: "Precursor Ruins|Kingsmarch|G4_10|G4_town|先驅遺跡|先驱遗迹|金斯馬奇港|金斯马奇港",
    townNpcs: [],
    questHints: "Twilight|Arastas|Bell|暮光|阿拉斯塔",
  },
  "G4_9": { chapter: "act4", isTown: false, name: "Excavation|挖掘營地|挖掘营地", bosses: "Boss|首領|首领", objectives: [PATTERNS.questObject], landmarks: ["Precursor Ruins|先驅遺跡|先驱遗迹"], nextTransition: "Precursor Ruins|G4_10|先驅遺跡|先驱遗迹", townNpcs: [], questHints: "Excavation|挖掘" },
  "G4_10": {
    chapter: "act4", isTown: false,
    name: "Precursor Ruins|先驅遺跡|先驱遗迹",
    bosses: "Benedictus|Boss|本尼迪克圖斯|本尼迪克图斯|首領|首领",
    objectives: ["Chest|Uncovered|寶箱|宝箱"],
    landmarks: ["Boss|BossArena_Forge|首領|首领"],
    nextTransition: "Ngakanu|Kingsmarch|G4_11_1|G4_town|恩加卡努|金斯馬奇港|金斯马奇港",
    townNpcs: [],
    questHints: "Precursor|Excavation|Ngakanu|先驅|先驱|恩加卡努",
  },
  "G4_11": { chapter: "act4", isTown: false, name: "Ngakanu|恩加卡努|恩加卡努", bosses: "Boss|首領|首领", objectives: [PATTERNS.waypoint], landmarks: ["Heart of the Tribe|部族之心"], nextTransition: "Heart of the Tribe|G4_11_2|部族之心", townNpcs: [], questHints: "Ngakanu|Heart of the Tribe|恩加卡努|部族之心" },
  "G4_11_1": {
    chapter: "act4", isTown: false,
    name: "Ngakanu|恩加卡努|恩加卡努",
    bosses: "Boss|Unique|首領|首领",
    objectives: ["Medicine|Quest|草藥|草药|任務|任务", PATTERNS.waypoint],
    landmarks: ["Heart of the Tribe|部族之心|部族之心"],
    nextTransition: "Heart of the Tribe|G4_11_2|部族之心|部族之心",
    townNpcs: [],
    questHints: "Ngakanu|Heart of the Tribe|恩加卡努|部族之心",
  },
  "G4_11_1b": {
    chapter: "act4", isTown: false,
    name: "Ngakanu|恩加卡努|恩加卡努",
    bosses: "Boss|Unique|首領|首领",
    objectives: ["Medicine lady|Medicine|草藥師|草药师", PATTERNS.waypoint],
    landmarks: ["Heart of the Tribe|部族之心|部族之心"],
    nextTransition: "Heart of the Tribe|G4_11_2|部族之心|部族之心",
    townNpcs: [],
    questHints: "Ngakanu|Heart of the Tribe|恩加卡努|部族之心",
  },
  "G4_11_2": {
    chapter: "act4", isTown: false,
    name: "Heart of the Tribe|部族之心|部族之心",
    bosses: "Tavakai|塔瓦凱|塔瓦凯|Boss|首領|首领",
    objectives: [PATTERNS.questObject],
    landmarks: ["Boss|ArenaCombined|首領|首领"],
    nextTransition: "Kingsmarch|Oriath|Refuge|G4_town|G5_town|P1_town|金斯馬奇港|金斯马奇港|奧瑞亞|奥瑞亚|庇護所|庇护所",
    townNpcs: ["Hooded|兜帽人|兜帽人", "Doryani|多里亞尼|多里亚尼"],
    questHints: "Heart of the Tribe|Tavakai|部族之心|塔瓦凱|塔瓦凯",
  },

  // ═══════════════ ACT 5 (G5_*) — Oriath (poe2db.tw/cn 第5章：奥瑞亚) ═══════════════
  "G5_town": {
    chapter: "act5", isTown: true,
    name: "The Hideaway|藏匿處|藏匿处",
    bosses: "",
    objectives: [PATTERNS.healingWell, PATTERNS.waypoint],
    landmarks: ["Waypoint|傳送點|传送点", "AreaTransition|出口"],
    nextTransition: "G5_1|Oriath Docks|Theopolis|Slums|奧瑞亞港口|奥瑞亚港口|費歐普洛斯貧民窟|费欧普洛斯贫民窟|AreaTransition",
    townNpcs: ["Sin|罪|罪", "Hooded|黑衣幽魂|兜帽人", "Doryani|多里亞尼|多里亚尼", "Alva|阿爾瓦|阿尔瓦", "Lani|拉尼|拉尼", "Bannon|班農|班农"],
    questHints: "Act 5|Oriath|Hideaway|Theopolis|Dominus|Dawn|奧瑞亞|奥瑞亚|藏匿處|藏匿处|黎明教團|黎明教团",
  },
  "G5_1": {
    chapter: "act5", isTown: false,
    name: "Oriath Docks|奧瑞亞港口|奥瑞亚港口",
    bosses: "Boss|Templar|首領|首领|聖堂|圣堂",
    objectives: [PATTERNS.waypoint, PATTERNS.questObject],
    landmarks: ["The Hideaway|藏匿處|藏匿处", "Theopolis Slums|費歐普洛斯貧民窟|费欧普洛斯贫民窟", "Boss|首領|首领"],
    nextTransition: "G5_town|G5_2|The Hideaway|Theopolis|藏匿處|藏匿处|貧民窟|贫民窟|AreaTransition",
    townNpcs: [],
    questHints: "Oriath Docks|Hideaway|奧瑞亞港口|奥瑞亚港口|藏匿處|藏匿处",
  },
  "G5_2": {
    chapter: "act5", isTown: false,
    name: "Theopolis Slums|費歐普洛斯貧民窟|费欧普洛斯贫民窟",
    bosses: "Boss|Justicar|Casticus|卡斯提庫斯|卡斯提库斯|首領|首领",
    objectives: [PATTERNS.waypoint, PATTERNS.questObject],
    landmarks: ["Cistern|蓄水池", "Plaza of the Protector|庇護者廣場|庇护者广场", "Boss|首領|首领"],
    nextTransition: "G5_3|Cistern|Plaza|蓄水池|庇護者廣場|庇护者广场|AreaTransition",
    townNpcs: [],
    questHints: "Theopolis|Slums|Cistern|費歐普洛斯|费欧普洛斯|蓄水池",
  },
  "G5_3": {
    chapter: "act5", isTown: false,
    name: "The Cistern|蓄水池|蓄水池",
    bosses: "Boss|Unique|首領|首领",
    objectives: [PATTERNS.waypoint, PATTERNS.questObject],
    landmarks: ["Plaza of the Protector|庇護者廣場|庇护者广场", "Underground Passage|地下暗道", "Boss|首領|首领"],
    nextTransition: "G5_4|Plaza of the Protector|庇護者廣場|庇护者广场|AreaTransition",
    townNpcs: [],
    questHints: "Cistern|Plaza|蓄水池|庇護者廣場|庇护者广场",
  },
  "G5_4": {
    chapter: "act5", isTown: false,
    name: "Plaza of the Protector|庇護者廣場|庇护者广场",
    bosses: "Boss|Templar|首領|首领",
    objectives: [PATTERNS.waypoint, PATTERNS.questObject],
    landmarks: ["Grand Arena|大競技場|大竞技场", "Eternal Temple|永恆神殿|永恒神殿", "Boss|首領|首领"],
    nextTransition: "G5_5|Grand Arena|Eternal Temple|大競技場|大竞技场|永恆神殿|永恒神殿|AreaTransition",
    townNpcs: [],
    questHints: "Plaza|Grand Arena|Eternal Temple|庇護者廣場|庇护者广场|大競技場|大竞技场|永恆神殿|永恒神殿",
  },
  "G5_5": {
    chapter: "act5", isTown: false,
    name: "Grand Arena & Eternal Temple|大競技場與永恆神殿|大竞技场与永恒神殿",
    bosses: "Avarius|Innocence|Boss|阿瓦里烏斯|阿瓦里乌斯|首領|首领",
    objectives: [PATTERNS.waypoint, PATTERNS.questObject],
    landmarks: ["Hallowed Crypt|聖潔墓所|圣洁墓所", "Blighted Crypt|菌潮地穴", "Cecilia's Garden|塞西莉亞花園|塞西莉亚花园"],
    nextTransition: "G5_6|Hallowed Crypt|Cecilia|Fallen Manor|Dominus|聖潔墓所|圣洁墓所|塞西莉亞花園|塞西莉亚花园|莊園|庄园|AreaTransition",
    townNpcs: ["Sin|罪|罪"],
    questHints: "Eternal Temple|Hallowed Crypt|Cecilia|永恆神殿|永恒神殿|聖潔墓所|圣洁墓所",
  },
  "G5_6": {
    chapter: "act5", isTown: false,
    name: "Dominus's Manor & Cradle of the Nine|神主莊園與九子搖籃|神主庄园与九子摇篮",
    bosses: "Dominus|Orion|Boss|神主|奧萊恩|奥莱恩|首領|首领",
    objectives: [PATTERNS.waypoint, PATTERNS.questObject],
    landmarks: ["Fallen Manor|墮落莊園|堕落庄园", "Dominus's Manor|神主莊園|神主庄园", "Cradle of the Nine|九子搖籃|九子摇篮"],
    nextTransition: "G6_town|G5_town|All That Remains|Portal|留存之境|僅存之物|仅存之物|傳送門|传送门|AreaTransition",
    townNpcs: ["Sin|罪|罪", "Hooded|黑衣幽魂|兜帽人"],
    questHints: "Dominus|Cradle of the Nine|Act 5|神主莊園|神主庄园|九子搖籃|九子摇篮",
  },

  // ═══════════════ ACT 6 (G6_*) — Nightmares & Beast Finale (poe2db.tw/cn 第6章) ═══════════════
  "G6_town": {
    chapter: "act6", isTown: true,
    name: "All That Remains|留存之境|仅存之物",
    bosses: "",
    objectives: [PATTERNS.healingWell, PATTERNS.waypoint],
    landmarks: ["Corrupted Wastes|腐化荒原", "Waypoint|傳送點|传送点"],
    nextTransition: "G6_1|Corrupted Wastes|Dream|腐化荒原|之夢|之梦|AreaTransition",
    townNpcs: ["Sin|罪|罪", "Hooded|黑衣幽魂|兜帽人", "Doryani|多里亞尼|多里亚尼", "Alva|阿爾瓦|阿尔瓦", "Asala|阿薩拉|阿萨拉"],
    questHints: "Act 6|All That Remains|Beast|Dream|Nightmare|留存之境|僅存之物|仅存之物|邪獸|邪兽|夢魘|梦魇",
  },
  "G6_1": {
    chapter: "act6", isTown: false,
    name: "Corrupted Wastes|腐化荒原|腐化荒原",
    bosses: "Boss|Unique|首領|首领",
    objectives: [PATTERNS.waypoint, PATTERNS.questObject],
    landmarks: ["Asala's Dream|艾薩拉之夢|艾萨拉之梦", "Doryani's Dream|多里亞尼之夢|多里亚尼之梦", "Boss|首領|首领"],
    nextTransition: "G6_2|Asala's Dream|Doryani's Dream|艾薩拉之夢|艾萨拉之梦|多里亞尼之夢|多里亚尼之梦|AreaTransition",
    townNpcs: [],
    questHints: "Corrupted Wastes|Dream|腐化荒原|之夢|之梦",
  },
  "G6_2": {
    chapter: "act6", isTown: false,
    name: "Dreams of the Fallen|艾薩拉與多里亞尼之夢|艾萨拉与多里亚尼之梦",
    bosses: "Boss|Unique|首領|首领",
    objectives: [PATTERNS.waypoint, PATTERNS.questObject],
    landmarks: ["Tavakai's Dream|塔瓦凱之夢|塔瓦凯之梦", "Oriana's Dream|奧莉安娜之夢|奥莉安娜之梦", "Boss|首領|首领"],
    nextTransition: "G6_3|Tavakai's Dream|Oriana's Dream|塔瓦凱之夢|塔瓦凯之梦|奧莉安娜之夢|奥莉安娜之梦|AreaTransition",
    townNpcs: [],
    questHints: "Asala's Dream|Doryani's Dream|Tavakai's Dream|Oriana's Dream|艾薩拉之夢|多里亞尼之夢|塔瓦凱之夢|奧莉安娜之夢",
  },
  "G6_3": {
    chapter: "act6", isTown: false,
    name: "Realm of the Beast|邪獸領域|邪兽领域",
    bosses: "Boss|Beast|邪獸|邪兽|首領|首领",
    objectives: [PATTERNS.waypoint, PATTERNS.questObject],
    landmarks: ["Nexus of Nightmares|夢魘樞紐|梦魇枢纽", "Boss|首領|首领"],
    nextTransition: "G6_4|G6_5|G6_6|Nexus of Nightmares|夢魘樞紐|梦魇枢纽|AreaTransition",
    townNpcs: [],
    questHints: "Realm of the Beast|Nexus|邪獸領域|邪兽领域|夢魘樞紐|梦魇枢纽",
  },
  "G6_6": {
    chapter: "act6", isTown: false,
    name: "Nexus of Nightmares|夢魘樞紐|梦魇枢纽",
    bosses: "Beast|Oriana|Countess|Final Boss|邪獸|邪兽|奧莉安娜|奥莉安娜|終局首領|终局首领|Boss|首領|首领",
    objectives: [PATTERNS.questObject, PATTERNS.portal],
    landmarks: ["Arena|Boss|競技場|竞技场|首領|首领", "Ziggurat Refuge|金字塔避難所|金字塔避难所"],
    nextTransition: "G_Endgame_Town|Endgame_Town|Ziggurat Refuge|Portal|金字塔避難所|金字塔避难所|終局神塔避難所|终局神塔避难所|傳送門|传送门",
    townNpcs: ["Doryani|多里亞尼|多里亚尼", "Hooded|黑衣幽魂|兜帽人", "Sin|罪|罪"],
    questHints: "Nexus of Nightmares|Ziggurat Refuge|Endgame|夢魘樞紐|梦魇枢纽|金字塔避難所|金字塔避难所|終局|终局",
  },

  // ═══════════════ INTERLUDES 1-3 (P1_* / P2_* / P3_*) ═══════════════
  "P1_town": {
    chapter: "interlude1", isTown: true,
    name: "The Refuge|庇護所營地|庇护所营地",
    bosses: "",
    objectives: [PATTERNS.healingWell, PATTERNS.waypoint],
    landmarks: ["Scorched Farmlands|火噬農地|火噬农地|焦灼农田"],
    nextTransition: "Scorched Farmlands|Farmlands|P1_1|火噬農地|火噬农地|焦灼農田|焦灼农田|AreaTransition",
    townNpcs: ["Hooded|黑衣幽魂|兜帽人", "Una|烏娜|乌娜", "Renly|倫利|伦利", "Finn|芬恩|芬恩", "Delilah|黛麗拉|黛丽拉"],
    questHints: "Curse of Holten|Refuge|Holten|霍爾頓的詛咒|霍尔顿的诅咒|庇護所|庇护所",
  },
  "P1_1": {
    chapter: "interlude1", isTown: false,
    name: "Scorched Farmlands|火噬農地|火噬农地|焦灼农田",
    bosses: "Isolde|Heldra|漆黑燃焰|希爾德菈|希尔德菈|白色幽影|伊索德|Boss|首領|首领",
    objectives: [PATTERNS.waypoint, PATTERNS.questObject],
    landmarks: ["Stones of Serle|Stones of serle|塞爾巨石群|塞爾之石|塞尔之石", "Forest 1 of 2|Blackwood|焦黑林地"],
    nextTransition: "Stones of Serle|The Blackwood|Blackwood|P1_2|P1_3|塞爾巨石群|塞爾之石|塞尔之石|焦黑林地",
    townNpcs: [],
    questHints: "Scorched Farmlands|Stones of Serle|火噬農地|火噬农地|焦灼农田|塞爾巨石群|塞尔之石",
  },
  "P1_2": {
    chapter: "interlude1", isTown: false,
    name: "Stones of Serle|塞爾巨石群|塞尔之石",
    bosses: "Siora|Megalith|Boss|希奧拉|希奥拉|首領|首领",
    objectives: ["Monolith|Altar|Ritual|巨石碑|祭壇|祭坛|祭祀", PATTERNS.waypoint],
    landmarks: ["Boss|RitualClearing|首領|首领", "Farmlands|火噬農地|火噬农地|焦灼农田"],
    nextTransition: "Scorched Farmlands|Farmlands|P1_1|火噬農地|火噬农地|焦灼农田",
    townNpcs: [],
    questHints: "Stones of Serle|Siora|塞爾巨石群|塞尔之石",
  },
  "P1_3": {
    chapter: "interlude1", isTown: false,
    name: "The Blackwood|焦黑林地|焦黑林地",
    bosses: "Boss|Unique|首領|首领",
    objectives: ["Omen|Shrine|Altar|神龕|神龛|祭壇|祭坛", PATTERNS.waypoint],
    landmarks: ["Holten|霍爾頓|霍尔顿"],
    nextTransition: "Holten|P1_4|霍爾頓|霍尔顿",
    townNpcs: [],
    questHints: "Blackwood|Holten|焦黑林地|霍爾頓|霍尔顿",
  },
  "P1_4": {
    chapter: "interlude1", isTown: false,
    name: "Holten|霍爾頓|霍尔顿",
    bosses: "Sigbert|Godwin|Boss|西格伯特|戈德溫|戈德温|首領|首领",
    objectives: ["Soul Ferryman|渡船人", PATTERNS.waypoint],
    landmarks: ["Bosses|Chaple|首領|首领", "Woven|Wolvenhold|狼嚎要塞", "Holten Estate|Holton Estate|霍爾頓莊園|霍尔顿庄园"],
    nextTransition: "Wolvenhold|Holten Estate|Holton Estate|P1_5|P1_6|狼嚎要塞|霍爾頓莊園|霍尔顿庄园",
    townNpcs: [],
    questHints: "Holten|Wolvenhold|Estate|霍爾頓|霍尔顿|狼嚎要塞|莊園|庄园",
  },
  "P1_5": {
    chapter: "interlude1", isTown: false,
    name: "Wolvenhold|狼嚎要塞|狼嚎要塞",
    bosses: "Oswin|Dread Warden|Boss|奧斯溫|奥斯温|典獄長|典狱长|首領|首领",
    objectives: [PATTERNS.waypoint, PATTERNS.questObject],
    landmarks: ["Boss|Holten_Prison_Bossroom|首領|首领"],
    nextTransition: "Holten|P1_4|Waypoint|霍爾頓|霍尔顿|傳送點|传送点",
    townNpcs: [],
    questHints: "Wolvenhold|Oswin|狼嚎要塞",
  },
  "P1_6": {
    chapter: "interlude1", isTown: false,
    name: "Holten Estate|霍爾頓莊園|霍尔顿庄园",
    bosses: "Wulfric|Elswyth|Boss|沃爾夫里克|沃尔夫里克|艾爾絲薇絲|艾尔丝薇丝|首領|首领",
    objectives: [PATTERNS.waypoint, PATTERNS.questObject],
    landmarks: ["Boss stairs|首領樓梯|首领楼梯", "Boss|首領|首领"],
    nextTransition: "Refuge|Khari Bazaar|Portal|P1_town|P2_town|庇護所|庇护所|凱里市場|凯里市场|傳送門|传送门",
    townNpcs: ["Hooded|兜帽人|兜帽人"],
    questHints: "Holten Estate|Wulfric|霍爾頓莊園|霍尔顿庄园",
  },
  "P2_town": {
    chapter: "interlude2", isTown: true,
    name: "The Khari Bazaar|卡里市集|卡里市集|凯里市场",
    bosses: "",
    objectives: [PATTERNS.healingWell, PATTERNS.waypoint],
    landmarks: ["Khari Crossing|卡里交匯道|卡里交汇道|凯里路口"],
    nextTransition: "Khari Crossing|P2_1|卡里交匯道|卡里交汇道|凯里路口|AreaTransition",
    townNpcs: ["Asala|Sekhema|絲克瑪·阿薩拉|丝克玛·阿萨拉|阿薩拉|阿萨拉", "Zarka|札卡|扎卡", "Risu|芮蘇|芮苏|里苏", "Hooded|黑衣幽魂|兜帽人"],
    questHints: "Stolen Barya|Stolen Djinn|Khari|Qimah|被偷的巨靈之幣|被偷的巨灵之币|卡里|凱里|凯里|奇瑪|奇玛",
  },
  "P2_1": {
    chapter: "interlude2", isTown: false,
    name: "The Khari Crossing|卡里交匯道|卡里交汇道|凯里路口",
    bosses: "Akthi|Anundr|最終之刺|艾克提|阿克提|沙蟲|艾能德|阿农德|Boss|首領|首领",
    objectives: ["Seal|Forge|Torbik|封印|鍛造台|锻造台|托比克", PATTERNS.waypoint],
    landmarks: ["Bosses|Salt_Waste_Bossroom|首領|首领", "Pools of Khatal|卡塔爾之池|卡塔尔之池", "Galai Gates|The Galai Gates|加萊之門|加莱之门"],
    nextTransition: "Pools of Khatal|Galai Gates|The Galai Gates|P2_2|P2_5|P2_4|卡塔爾之池|卡塔尔之池|加萊之門|加莱之门",
    townNpcs: [],
    questHints: "Khari Crossing|Khatal|Galai|卡里交匯道|卡里交汇道|凯里路口",
  },
  "P2_2": {
    chapter: "interlude2", isTown: false,
    name: "Pools of Khatal|卡塔爾之池|卡塔尔之池",
    bosses: "Boss|Unique|首領|首领",
    objectives: [PATTERNS.waypoint],
    landmarks: ["Sel Khari Sanctuary|Exit|塞爾卡里庇護所|塞尔卡里庇护所|塞尔卡里圣所|出口"],
    nextTransition: "Sel Khari Sanctuary|Exit|P2_3|塞爾卡里庇護所|塞尔卡里庇护所|塞尔卡里圣所|出口",
    townNpcs: [],
    questHints: "Pools of Khatal|Sel Khari|卡塔爾之池|卡塔尔之池",
  },
  "P2_3": {
    chapter: "interlude2", isTown: false,
    name: "Sel Khari Sanctuary|塞爾卡里庇護所|塞尔卡里庇护所|塞尔卡里圣所",
    bosses: "Elzarah|Cobra|Boss|艾爾扎拉|艾尔扎拉|首領|首领",
    objectives: ["Seal|SealPillar|封印|石柱", PATTERNS.waypoint],
    landmarks: ["2 Seal|SealPillar|封印", "Boss|BossRoomTile|首領|首领"],
    nextTransition: "Khari Crossing|Galai Gates|P2_1|P2_5|Waypoint|卡里交匯道|卡里交汇道|凯里路口|加萊之門|加莱之门|傳送點|传送点",
    townNpcs: [],
    questHints: "Sel Khari|Elzarah|塞爾卡里|塞尔卡里",
  },
  "P2_4": {
    chapter: "interlude2", isTown: false,
    name: "The Galai Gates Approach|加萊之門外圍|加莱之门外围",
    bosses: "Vornas|Boss|沃納斯|沃纳斯|首領|首领",
    objectives: [PATTERNS.waypoint, PATTERNS.questObject],
    landmarks: ["Saitwaste Entrance|Galai Gates|加萊之門|加莱之门"],
    nextTransition: "Galai Gates|Qimah|P2_5|P2_6|加萊之門|加莱之门|奇瑪|奇玛",
    townNpcs: [],
    questHints: "Galai Gates|加萊之門|加莱之门",
  },
  "P2_5": {
    chapter: "interlude2", isTown: false,
    name: "The Galai Gates|加萊之門|加莱之门",
    bosses: "Vornas|Fell Flame|Boss|沃納斯|沃纳斯|首領|首领",
    objectives: [PATTERNS.waypoint, PATTERNS.questObject],
    landmarks: ["Gates end|GatesEnd|出口", "Boss|首領|首领"],
    nextTransition: "Qimah|Gates end|P2_6|奇瑪|奇玛|出口",
    townNpcs: [],
    questHints: "Galai Gates|Vornas|Qimah|加萊之門|加莱之门|奇瑪|奇玛",
  },
  "P2_6": {
    chapter: "interlude2", isTown: false,
    name: "Qimah|奇瑪|奇玛",
    bosses: "Boss|Unique|首領|首领",
    objectives: ["Pillars|Seven Pillars|Altar|石柱|祭壇|祭坛", PATTERNS.waypoint],
    landmarks: ["Pillars|Buff choice|石柱|增益", "Entrance|Qimah Reservoir|奇瑪水庫|奇玛水库"],
    nextTransition: "Qimah Reservoir|Sanctum|P2_7|奇瑪水庫|奇玛水库|奇瑪聖壇|奇玛圣坛",
    townNpcs: [],
    questHints: "Qimah|Pillars|奇瑪|奇玛|石柱",
  },
  "P2_7": {
    chapter: "interlude2", isTown: false,
    name: "Qimah Reservoir|奇瑪水庫|奇玛水库",
    bosses: "Azmadi|Faridun|法里登王子|亞茲馬迪|亚兹马迪|阿兹马迪|Boss|首領|首领",
    objectives: ["Sacred Water|Pillar|Quest|聖水|圣水|石柱|任務|任务"],
    landmarks: ["Boss|Qimah_bossroom|首領|首领", "Pillars|石柱"],
    nextTransition: "Khari Bazaar|Glade|Portal|P2_town|P3_town|卡里市集|凱里市場|凯里市场|灰燼林地|灰烬林地|傳送門|传送门",
    townNpcs: [],
    questHints: "Qimah Reservoir|Azmadi|奇瑪水庫|奇玛水库|亞茲馬迪|亚兹马迪",
  },
  "P3_town": {
    chapter: "interlude3", isTown: true,
    name: "The Glade|灰燼林地營地|灰烬林地营地",
    bosses: "",
    objectives: [PATTERNS.healingWell, PATTERNS.waypoint],
    landmarks: ["Ashen Forest|灰燼森林|灰烬森林|灰烬之森"],
    nextTransition: "Ashen Forest|P3_1|灰燼森林|灰烬森林|灰烬之森|AreaTransition",
    townNpcs: ["Doryani|多里亞尼|多里亚尼", "Delwyn|德爾溫|德尔温", "Hooded|黑衣幽魂|兜帽人", "Alva|阿爾瓦|阿尔瓦"],
    questHints: "Contingency|Doryani|Glade|Kriar|Cuachic|多里亞尼的意外事件|多里亚尼的意外事件|庫萊亞山|库莱亚山",
  },
  "P3_1": {
    chapter: "interlude3", isTown: false,
    name: "Ashen Forest|灰燼森林|灰烬森林|灰烬之森",
    bosses: "Boss|Unique|首領|首领",
    objectives: [PATTERNS.waypoint, PATTERNS.questObject],
    landmarks: ["Kriar Village|庫萊亞村|库莱亚村|克里亚村"],
    nextTransition: "Kriar Village|P3_2|庫萊亞村|库莱亚村|克里亞村|克里亚村",
    townNpcs: [],
    questHints: "Ashen Forest|Kriar Village|灰燼森林|灰烬森林|庫萊亞村|库莱亚村",
  },
  "P3_2": {
    chapter: "interlude3", isTown: false,
    name: "Kriar Village|庫萊亞村|库莱亚村|克里亚村",
    bosses: "Lythara|Wayward Spear|Boss|莉莎拉|首領|首领",
    objectives: [PATTERNS.waypoint, PATTERNS.questObject],
    landmarks: ["Boss|KriarVillage_Bossroom|首領|首领", "Glacial Tarn|冰川山湖"],
    nextTransition: "Glacial Tarn|P3_3|冰川山湖|冰川山湖",
    townNpcs: [],
    questHints: "Kriar Village|Lythara|庫萊亞村|库莱亚村|克里亚村",
  },
  "P3_3": {
    chapter: "interlude3", isTown: false,
    name: "Glacial Tarn|冰川山湖|冰川山湖",
    bosses: "Rakkar|Frozen Talon|Boss|拉卡爾|拉卡尔|首領|首领",
    objectives: [PATTERNS.waypoint],
    landmarks: ["Boss|GlacialTarn_Bossroom|首領|首领", "Howling Caves|Coves|咆哮洞窟", "Kriar Peaks|庫萊亞山|库莱亚山|克里亚山峰"],
    nextTransition: "Howling Caves|Kriar Peaks|P3_4|P3_5|咆哮洞窟|庫萊亞山|库莱亚山|克里亞山峰|克里亚山峰",
    townNpcs: [],
    questHints: "Glacial Tarn|Howling Caves|Kriar Peaks|冰川山湖|咆哮洞窟|庫萊亞山|库莱亚山",
  },
  "P3_4": {
    chapter: "interlude3", isTown: false,
    name: "Howling Caves|咆哮洞窟|咆哮洞窟",
    bosses: "Yeti|Abominable|Boss|雪怪|首領|首领",
    objectives: [PATTERNS.waypoint, PATTERNS.questObject],
    landmarks: ["Boss|Cave_Bossroom|首領|首领"],
    nextTransition: "Glacial Tarn|Kriar Peaks|P3_3|P3_5|Waypoint|冰川山湖|庫萊亞山|库莱亚山|克里亚山峰|傳送點|传送点",
    townNpcs: [],
    questHints: "Howling Caves|Yeti|咆哮洞窟|雪怪",
  },
  "P3_5": {
    chapter: "interlude3", isTown: false,
    name: "Kriar Peaks|庫萊亞山|库莱亚山|克里亚山峰",
    bosses: "Boss|Unique|首領|首领",
    objectives: ["Madox|Elder|馬多克斯|马多克斯|長老|长老", PATTERNS.waypoint],
    landmarks: ["Medition_Ridge|冥想山脊", "Ravine|Etched Ravine|蝕刻峽谷|蚀刻峡谷"],
    nextTransition: "Etched Ravine|Ravine|P3_6|蝕刻峽谷|蚀刻峡谷",
    townNpcs: [],
    questHints: "Kriar Peaks|Etched Ravine|庫萊亞山|库莱亚山|蝕刻峽谷|蚀刻峡谷",
  },
  "P3_6": {
    chapter: "interlude3", isTown: false,
    name: "Etched Ravine|蝕刻峽谷|蚀刻峡谷",
    bosses: "Stormgore|Boss|暴怒者|首領|首领",
    objectives: [PATTERNS.waypoint, PATTERNS.questObject],
    landmarks: ["Boss|Ravine_Bossroom|首領|首领", "Cuachic Vault|庫勒馬克聖庫|库勒马克圣库"],
    nextTransition: "Cuachic Vault|BloodVault|P3_7|庫勒馬克聖庫|库勒马克圣库",
    townNpcs: [],
    questHints: "Etched Ravine|Cuachic Vault|蝕刻峽谷|蚀刻峡谷|庫勒馬克聖庫|库勒马克圣库",
  },
  "P3_7": {
    chapter: "interlude3", isTown: false,
    name: "The Cuachic Vault|庫勒馬克聖庫|库勒马克圣库",
    bosses: "Zelina|Zolin|Blood Priest|鮮血祭司|鲜血祭司|澤莉娜|泽莉娜|佐林|Boss|首領|首领",
    objectives: ["Doryani|Hooded|Portal|多里亞尼|多里亚尼|黑衣幽魂|兜帽人|傳送門|传送门"],
    landmarks: ["Boss|BloodVault_Bossroom|首領|首领"],
    nextTransition: "G_Endgame_Town|Ziggurat Refuge|Endgame|Portal|金字塔避難所|金字塔避难所|終局神塔避難所|终局神塔避难所|傳送門|传送门",
    townNpcs: ["Doryani|多里亞尼|多里亚尼", "Hooded|黑衣幽魂|兜帽人"],
    questHints: "Cuachic Vault|Zelina|Zolin|Ziggurat|庫勒馬克聖庫|库勒马克圣库|金字塔避難所|神塔",
  },

  // ═══════════════ ENDGAME TOWN ═══════════════
  "G_Endgame_Town": {
    chapter: "endgame", isTown: true,
    name: "Ziggurat Refuge (Endgame)|終局神塔避難所|终局神塔避难所",
    bosses: "",
    objectives: ["MapDevice|地圖儀|地图仪", PATTERNS.waypoint],
    landmarks: ["MapDevice|地圖儀|地图仪"],
    nextTransition: "",
    townNpcs: ["Doryani|多里亞尼|多里亚尼", "Alva|阿爾瓦|阿尔瓦", "Hooded|兜帽人|兜帽人"],
    questHints: "Atlas|Endgame|Waystone|異界|异界|終局|终局|引路石",
  },
  "Endgame_Town": {
    chapter: "endgame", isTown: true,
    name: "Ziggurat Refuge (Endgame)|終局神塔避難所|终局神塔避难所",
    bosses: "",
    objectives: ["MapDevice|地圖儀|地图仪", PATTERNS.waypoint],
    landmarks: ["MapDevice|地圖儀|地图仪"],
    nextTransition: "",
    townNpcs: ["Doryani|多里亞尼|多里亚尼", "Alva|阿爾瓦|阿尔瓦", "Hooded|兜帽人|兜帽人"],
    questHints: "Atlas|Endgame|Waystone|異界|异界|終局|终局|引路石",
  },
};

// ── Jint 4 安全工具函数 (兼容 CLR 集合长度判定) ──
function isList(v) {
  return v != null && typeof v.length === "number";
}

function listLen(v) {
  return isList(v) ? v.length : 0;
}

function matchesAnyAlias(text, pipePattern) {
  if (!pipePattern) return true;
  if (!text) return false;
  const hay = String(text).toLowerCase();
  const parts = String(pipePattern).split("|");
  for (let i = 0; i < parts.length; i++) {
    const seg = parts[i].trim().toLowerCase();
    if (seg.length > 0 && hay.indexOf(seg) >= 0) return true;
  }
  return false;
}

function displayBilingual(pipeName) {
  if (!pipeName) return "";
  const parts = String(pipeName).split("|");
  if (parts.length >= 3) return `${parts[2]} (${parts[0]})`;
  if (parts.length === 2) return `${parts[1]} (${parts[0]})`;
  return parts[0];
}

function normalizeAreaCode(rawCode) {
  const code = String(rawCode || "").trim();
  if (code.length > 2 && (code.slice(0, 2) === "C_" || code.slice(0, 2) === "c_")) {
    return { raw: code, base: code.slice(2), isCruel: true };
  }
  return { raw: code, base: code, isCruel: false };
}

function detectChapter(rawCode) {
  const norm = normalizeAreaCode(rawCode);
  const upper = norm.base.toUpperCase();

  if (matchesAnyAlias(norm.base, PATTERNS.endgameTown)) {
    return { key: "endgame", isCruel: false, meta: CHAPTER_META.endgame, norm: norm };
  }
  if (upper.indexOf("G1_") === 0) return { key: "act1", isCruel: norm.isCruel, meta: CHAPTER_META.act1, norm: norm };
  if (upper.indexOf("G2_") === 0) return { key: "act2", isCruel: norm.isCruel, meta: CHAPTER_META.act2, norm: norm };
  if (upper.indexOf("G3_") === 0) return { key: "act3", isCruel: norm.isCruel, meta: CHAPTER_META.act3, norm: norm };
  if (upper.indexOf("G4_") === 0) return { key: "act4", isCruel: norm.isCruel, meta: CHAPTER_META.act4, norm: norm };
  if (upper.indexOf("G5_") === 0) return { key: "act5", isCruel: norm.isCruel, meta: CHAPTER_META.act5, norm: norm };
  if (upper.indexOf("G6_") === 0) return { key: "act6", isCruel: norm.isCruel, meta: CHAPTER_META.act6, norm: norm };
  if (upper.indexOf("P1_") === 0) return { key: "interlude1", isCruel: false, meta: CHAPTER_META.interlude1, norm: norm };
  if (upper.indexOf("P2_") === 0) return { key: "interlude2", isCruel: false, meta: CHAPTER_META.interlude2, norm: norm };
  if (upper.indexOf("P3_") === 0) return { key: "interlude3", isCruel: false, meta: CHAPTER_META.interlude3, norm: norm };

  return {
    key: "unknown",
    isCruel: norm.isCruel,
    meta: { order: 0, prefix: "", name: `Zone ${norm.base}|未知區域 ${norm.base}|未知区域 ${norm.base}`, town: "", resWarning: "" },
    norm: norm,
  };
}

function resolveRoute(rawCode) {
  const info = detectChapter(rawCode);
  const direct = CAMPAIGN_ROUTES[info.norm.raw] || CAMPAIGN_ROUTES[info.norm.base];
  if (direct) {
    return { info: info, route: direct };
  }

  // 通用动态章节兜底（兼容 G5_*/G6_*/C_G*_*/P*_* 的任意补丁变体区域码）
  const upper = info.norm.base.toUpperCase();
  const isTown = upper.indexOf("TOWN") >= 0 || upper.indexOf("HIDEOUT") >= 0;
  return {
    info: info,
    route: {
      chapter: info.key,
      isTown: isTown,
      name: `${info.norm.base}|區域 ${info.norm.base}|区域 ${info.norm.base}`,
      bosses: "Boss|Unique|首領|首领",
      objectives: [PATTERNS.waypoint, PATTERNS.questObject],
      landmarks: ["Boss|首領|首领", PATTERNS.areaTransition],
      nextTransition: PATTERNS.areaTransition,
      townNpcs: ["Hooded|兜帽人|兜帽人", "Doryani|多里亞尼|多里亚尼", "Sin|罪|罪", "Asala|阿薩拉|阿萨拉", "Alva|阿爾瓦|阿尔瓦", "Una|烏娜|乌娜"],
      questHints: "",
    },
  };
}

function getMaxTicks() {
  const configured = script.get("max_ticks", null);
  if (typeof configured === "number" && configured > 0) {
    return Math.floor(configured);
  }
  return script.isDryRun() ? CONFIG.defaultDryRunMaxTicks : CONFIG.defaultLiveMaxTicks;
}

function collectQuestKeywords(route) {
  const parts = [];
  if (route && route.questHints) parts.push(route.questHints);
  const active = quest.active();
  if (isList(active)) {
    for (let i = 0; i < active.length && i < 3; i++) {
      if (active[i] && active[i].title) parts.push(active[i].title);
    }
  }
  return parts.join("|");
}

// ── 对话框智能选择 ──
function handleDialog(route) {
  if (!ui.isDialogOpen()) return false;
  const title = ui.dialogTitle();
  const opts = ui.dialogOptions();
  const questHintPattern = collectQuestKeywords(route);
  log(`[全剧情对话] NPC="${title}" 选项数=${listLen(opts)}`);

  if (isList(opts)) {
    // 1) 优先匹配当前活跃任务标题或剧情推进关键字
    for (let i = 0; i < opts.length; i++) {
      const opt = opts[i];
      if (!opt || !opt.visible) continue;
      if (matchesAnyAlias(opt.text, PATTERNS.dialogSkip)) continue;
      if (matchesAnyAlias(opt.text, PATTERNS.dialogClose)) continue;

      if ((questHintPattern && matchesAnyAlias(opt.text, questHintPattern))
          || matchesAnyAlias(opt.text, PATTERNS.dialogProgress)) {
        const res = ui.selectDialog(opt.index, 250);
        log(`[全剧情对话] 点击剧情选项 [${opt.index}] "${opt.text}" ok=${res.ok} reason=${res.reason}`);
        return true;
      }
    }

    // 2) 其次点击任意非商店/非关闭的可见选项
    for (let i = 0; i < opts.length; i++) {
      const opt = opts[i];
      if (!opt || !opt.visible) continue;
      if (matchesAnyAlias(opt.text, PATTERNS.dialogSkip)) continue;
      if (matchesAnyAlias(opt.text, PATTERNS.dialogClose)) continue;
      const res = ui.selectDialog(opt.index, 250);
      log(`[全剧情对话] 点击默认选项 [${opt.index}] "${opt.text}" ok=${res.ok}`);
      return true;
    }
  }

  const bye = ui.selectDialog(PATTERNS.dialogClose, 200);
  if (!bye.ok) {
    ui.closeDialog(false, 200);
  }
  return true;
}

// ── 城镇状态处理 ──
function runTownTick(areaCode, areaHash, ctx) {
  const route = ctx.route;
  const tag = (ctx.info.isCruel ? "[残酷] " : "") + displayBilingual(route.name);
  script.setStep(`${tag} · 城镇补给/交接任务`);

  if (handleDialog(route)) return true;

  // 1) 血蓝未满优先使用治疗之井
  if (player.hpPct() < CONFIG.healTownHpPct || player.manaPct() < CONFIG.healTownManaPct) {
    const well = world.findNearest(PATTERNS.healingWell);
    if (well) {
      script.setStep(`${tag} · 使用治疗之井`);
      const res = nav.interact(PATTERNS.healingWell, {
        arriveDist: 18,
        expectZoneChange: false,
        moveKey: CONFIG.moveKey,
      });
      if (res.ok) return true;
    }
  }

  // 2) 优先交互带任务标记的 NPC
  const questNpcs = world.findQuestNpcs();
  if (listLen(questNpcs) > 0) {
    for (let i = 0; i < questNpcs.length; i++) {
      const npc = questNpcs[i];
      const visitedKey = `full_npc:${areaHash}:${npc.shortName}`;
      if (script.get(visitedKey, false)) continue;

      script.setStep(`${tag} · 任务NPC: ${npc.shortName}`);
      log(`[全剧情城镇] 交互任务NPC ${npc.shortName} (dist=${npc.dist}, marker=${npc.hasQuestMarker})`);
      const res = nav.interact(npc.shortName, {
        arriveDist: 18,
        expectZoneChange: false,
        moveKey: CONFIG.moveKey,
      });
      if (res.ok) {
        if (!script.isDryRun()) sleep(240);
        handleDialog(route);
        script.set(visitedKey, true);
        return true;
      }
    }
  }

  // 3) 若路由定义了核心剧情 NPC，检查是否需要推进
  if (isList(route.townNpcs)) {
    for (let i = 0; i < route.townNpcs.length; i++) {
      const npcPat = route.townNpcs[i];
      const visitedKey = `full_town_npc:${areaHash}:${i}`;
      if (script.get(visitedKey, false)) continue;
      const npcs = world.findNpcs(npcPat);
      if (listLen(npcs) > 0 && npcs[0].targetable) {
        script.setStep(`${tag} · 对话剧情NPC: ${npcs[0].shortName}`);
        const res = nav.interact(npcPat, {
          arriveDist: 18,
          expectZoneChange: false,
          moveKey: CONFIG.moveKey,
        });
        if (res.ok) {
          if (!script.isDryRun()) sleep(220);
          handleDialog(route);
          script.set(visitedKey, true);
          return true;
        }
      }
    }
  }

  // 4) 寻找出城传送口
  const matchedTrans = route.nextTransition ? world.findTransitions(route.nextTransition) : [];
  const transList = listLen(matchedTrans) > 0 ? matchedTrans : world.findTransitions();
  if (listLen(transList) > 0) {
    const exit = transList[0];
    script.setStep(`${tag} · 前往出口: ${exit.shortName}`);
    log(`[全剧情城镇] 前往出口 ${exit.shortName} (${exit.x}, ${exit.y}) dist=${exit.dist}`);
    const res = nav.interact(exit.shortName, {
      arriveDist: 18,
      expectZoneChange: true,
      moveKey: CONFIG.moveKey,
    });
    return res.ok || res.zoneChanged;
  }

  // 5) 沿地标或探索城镇边缘
  if (isList(route.landmarks)) {
    for (let i = 0; i < route.landmarks.length; i++) {
      const lm = world.nearestLandmark(route.landmarks[i]);
      if (lm && lm.dist > 16) {
        script.setStep(`${tag} · 走向地标: ${lm.name}`);
        nav.moveTo(lm.x, lm.y, { arriveDist: 16, moveKey: CONFIG.moveKey, label: lm.name });
        return true;
      }
    }
  }

  const exp = nav.exploreNext({ moveKey: CONFIG.moveKey, label: `${tag} 探索` });
  return !!exp.moved;
}

// ── 野外/地城战斗状态处理 ──
function runCombatTick(areaCode, areaHash, ctx) {
  const route = ctx.route;
  const tag = (ctx.info.isCruel ? "[残酷] " : "") + displayBilingual(route.name);

  if (handleDialog(route)) return true;

  // 1) 优先清怪保命
  const nearby = world.findMonsters(CONFIG.combatRadius);
  if (listLen(nearby) > 0) {
    script.setStep(`${tag} · 清理附近怪物 (${nearby.length})`);
    combat.clearNearby({
      radius: CONFIG.combatRadius,
      skills: CONFIG.skills,
      kiteHpPct: CONFIG.kiteHpPct,
    });
    return true;
  }

  // 2) 首领检测与讨伐（支持无敌态 Boss 接近触发苏醒）
  const bosses = world.findBosses(CONFIG.bossSearchRadius);
  if (listLen(bosses) > 0) {
    const boss = bosses[0];
    script.setStep(`${tag} · 讨伐首领: ${boss.shortName} (${boss.hpPct}%)`);
    log(`[全剧情首领] ${areaCode} 发现 ${boss.shortName} targetable=${boss.targetable} hp=${boss.hpPct}% dist=${boss.dist}`);
    if (boss.dist > 28 || !boss.targetable) {
      nav.moveTo(boss.x, boss.y, {
        arriveDist: 22,
        moveKey: CONFIG.moveKey,
        combatRadius: CONFIG.combatRadius,
        skills: CONFIG.skills,
        label: boss.shortName,
      });
    } else {
      if (typeof combat.fightBoss === "function") {
        const br = combat.fightBoss(boss, { timeoutMs: 25000 });
        if (br && (br.defeated || br.reason === "player_died") && typeof build !== "undefined" && typeof build.analyzeCombatAndGear === "function") {
          const gd = build.analyzeCombatAndGear(boss.metadata);
          if (gd && gd.recommendationsZh && gd.recommendationsZh.length > 0) log("[GEAR-DIAG] " + gd.recommendationsZh.join(" | "));
        }
      } else {
        combat.clearNearby({ radius: 65, skills: CONFIG.skills, kiteHpPct: CONFIG.kiteHpPct, timeoutMs: 12000 });
      }
      if (typeof loot !== "undefined" && typeof loot.pickupNearby === "function") {
        loot.pickupNearby({ maxDist: 55, maxItems: 8, dangerRadius: 24 });
      }
    }
    return true;
  }

  // 3) 野外任务 NPC
  const questNpcs = world.findQuestNpcs();
  if (listLen(questNpcs) > 0) {
    for (let i = 0; i < questNpcs.length; i++) {
      const npc = questNpcs[i];
      const visitedKey = `full_field_npc:${areaHash}:${npc.shortName}`;
      if (script.get(visitedKey, false)) continue;
      script.setStep(`${tag} · 交互任务NPC: ${npc.shortName}`);
      const res = nav.interact(npc.shortName, {
        arriveDist: 18,
        expectZoneChange: false,
        moveKey: CONFIG.moveKey,
        combatRadius: CONFIG.combatRadius,
      });
      if (res.ok) {
        if (!script.isDryRun()) sleep(220);
        handleDialog(route);
        script.set(visitedKey, true);
        return true;
      }
    }
  }

  // 4) 关键任务物件 / 机关 / 封印 / 传送点
  if (isList(route.objectives)) {
    for (let i = 0; i < route.objectives.length; i++) {
      const pat = route.objectives[i];
      const visitedKey = `full_obj:${areaHash}:${i}`;
      if (script.get(visitedKey, false)) continue;
      const target = world.findNearest({ pattern: pat, targetable: true });
      if (target) {
        script.setStep(`${tag} · 交互目标: ${target.shortName}`);
        const res = nav.interact(target.shortName, {
          arriveDist: 18,
          expectZoneChange: false,
          moveKey: CONFIG.moveKey,
          combatRadius: CONFIG.combatRadius,
        });
        if (res.ok) script.set(visitedKey, true);
        return true;
      }
    }
  }

  // 5) 匹配下一张图的主线出口
  if (route.nextTransition) {
    const nextTrans = world.findTransitions(route.nextTransition);
    if (listLen(nextTrans) > 0) {
      const exit = nextTrans[0];
      script.setStep(`${tag} · 前往下一区域: ${exit.shortName}`);
      log(`[全剧情推进] ${areaCode} -> 出口 ${exit.shortName} (dist=${exit.dist})`);
      const res = nav.interact(exit.shortName, {
        arriveDist: 18,
        expectZoneChange: true,
        moveKey: CONFIG.moveKey,
        combatRadius: CONFIG.combatRadius,
      });
      return res.ok || res.zoneChanged;
    }
  }

  // 6) 按地标清单推进（首领房 / 支线奖励 / 出口地标）
  if (isList(route.landmarks)) {
    for (let i = 0; i < route.landmarks.length; i++) {
      const lmKey = `full_lm:${areaHash}:${i}`;
      if (script.get(lmKey, false)) continue;
      const lm = world.nearestLandmark(route.landmarks[i]);
      if (lm) {
        if (lm.dist <= 18) {
          script.set(lmKey, true);
          continue;
        }
        script.setStep(`${tag} · 前往地标: ${lm.name}`);
        log(`[全剧情地标] ${areaCode} -> ${lm.name} (${lm.x}, ${lm.y}) dist=${lm.dist}`);
        nav.moveTo(lm.x, lm.y, {
          arriveDist: 16,
          moveKey: CONFIG.moveKey,
          combatRadius: CONFIG.combatRadius,
          skills: CONFIG.skills,
          label: lm.name,
        });
        return true;
      }
    }
  }

  // 7) 兜底任意可用出口
  const allTrans = world.findTransitions();
  if (listLen(allTrans) > 0) {
    const exit = allTrans[0];
    script.setStep(`${tag} · 尝试区域出口: ${exit.shortName}`);
    const res = nav.interact(exit.shortName, {
      arriveDist: 18,
      expectZoneChange: true,
      moveKey: CONFIG.moveKey,
      combatRadius: CONFIG.combatRadius,
    });
    return res.ok || res.zoneChanged;
  }

  // 8) 探索未开图前沿
  script.setStep(`${tag} · 探索未开图前沿...`);
  const exp = nav.exploreNext({ moveKey: CONFIG.moveKey, label: `${tag} 探索` });
  return !!exp.moved;
}

// ── 主状态机循环 ──
function runFullCampaignRunner() {
  combat.setAutoRules(true);
  const maxTicks = getMaxTicks();
  const prevCheckpoint = script.get("campaign_runner_last_area", "");
  log(`[全剧情总控] 启动 PoE2 Full Campaign Runner (Acts 1-6 + Cruel + Interludes 1-3 -> Endgame) | dryRun=${script.isDryRun()} maxTicks=${maxTicks} prevCheckpoint=${prevCheckpoint || "none"}`);

  let ticks = 0;
  let stalledTicks = 0;
  let lastArea = "";
  let lastChapter = "";
  let lastPosKey = "";

  while (isRunning() && ticks < maxTicks) {
    ticks++;

    if (!game.inGame()) {
      script.setStep("等待进入游戏...");
      if (script.isDryRun() || !game.waitInGame(8000)) {
        log("[全剧情总控] 当前未处于游戏内，安全退出。");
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

    const areaCode = game.areaCode();
    const areaHash = game.areaHash();
    const areaLevel = game.areaLevel();
    const ctx = resolveRoute(areaCode);

    // 抵达终局神塔避难所 -> 全剧情通关完成
    if (ctx.info.key === "endgame") {
      script.setStep("已抵达终局神塔避难所 (G_Endgame_Town) · 全剧情通关完成！");
      script.set("campaign_runner_completed", true);
      script.set("campaign_runner_last_area", areaCode);
      script.set("campaign_runner_last_chapter", "endgame");
      log(`[全剧情通关] 抵达 ${areaCode} (Lv${areaLevel}) | FULL_CAMPAIGN_ENDGAME_REACHED`);
      break;
    }

    // 章节切换日志 & 抗性惩罚提醒
    const chapterKey = (ctx.info.isCruel ? "cruel_" : "") + ctx.info.key;
    if (chapterKey !== lastChapter) {
      lastChapter = chapterKey;
      script.set("campaign_runner_last_chapter", chapterKey);
      const chLabel = (ctx.info.isCruel ? "[残酷/Cruel] " : "") + displayBilingual(ctx.info.meta.name);
      log(`[全剧情章节] 切换至 ${chLabel}`);
      if (ctx.info.meta.resWarning) {
        log(`[生存提醒] ${ctx.info.meta.resWarning}`);
      } else if (ctx.info.isCruel) {
        log("[生存提醒] 当前处于残酷难度 (Cruel)，请注意补充元素抗性与血量！");
      }
    }

    // 区域切换日志 & 检查点持久化
    if (areaCode !== lastArea) {
      lastArea = areaCode;
      script.set("campaign_runner_last_area", areaCode);
      const quests = quest.list();
      const active = quest.active();
      const qTitle = listLen(active) > 0 ? active[0].title : (listLen(quests) > 0 ? quests[0].title : "无");
      log(`[全剧情区域] ${areaCode} - ${displayBilingual(ctx.route.name)} (Lv${areaLevel}, town=${ctx.route.isTown}) | 任务数=${listLen(quests)} 活跃="${qTitle}"`);
    }

    const acted = ctx.route.isTown
      ? runTownTick(areaCode, areaHash, ctx)
      : runCombatTick(areaCode, areaHash, ctx);

    const posNow = player.grid();
    const posKey = `${areaHash}:${Math.round(posNow.x)},${Math.round(posNow.y)}`;
    if (!acted && posKey === lastPosKey) {
      stalledTicks++;
      if (stalledTicks >= CONFIG.maxStalledTicks) {
        log(`[全剧情总控] 区域 ${areaCode} 连续 ${stalledTicks} 步无新目标或可探索区域，安全结束本轮运行。`);
        break;
      }
    } else {
      stalledTicks = 0;
    }
    lastPosKey = posKey;

    if (script.isDryRun() && ticks >= maxTicks) {
      log(`[全剧情总控] Dry-Run 单轮验证完成 (ticks=${ticks}, area=${areaCode}, chapter=${chapterKey})。`);
      break;
    }

    sleep(CONFIG.stepDelayMs);
  }

  nav.clearHighlight();
  script.set("campaign_runner_ticks", ticks);
  log(`[全剧情总控] 本次运行结束 (ticks=${ticks}, lastArea=${lastArea || game.areaCode()}, chapter=${lastChapter || "none"})`);
}

runFullCampaignRunner();
