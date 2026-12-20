// PoE2 间章全自动过剧情 (Interludes 1-3: 庇护所/凯里市场/灰烬林地 -> 终局神塔避难所)
// 覆盖全部三个间章 (P1_* / P2_* / P3_*) 并平滑过渡至终局神塔避难所 (G_Endgame_Town)。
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
  defaultLiveMaxTicks: 4000,
  defaultDryRunMaxTicks: 2,
  maxStalledTicks: 10,
};

// ── 通用双语匹配模式 ("EN|繁中|简中") ──
const COMMON_PATTERNS = {
  healingWell: "HealingWell|Healing Well|治療之井|治疗之井|Well|水井",
  waypoint: "Waypoint|傳送點|传送点",
  portal: "Portal|TownPortal|傳送門|传送门",
  areaTransition: "AreaTransition|Transition|出口|入口",
  questObject: "Quest|Altar|Seal|Pillar|Monolith|Forge|Statue|Lever|Switch|Shrine|任務|任务|祭壇|祭坛|封印|石柱|巨石碑|鍛造台|锻造台|機關|机关|神龕|神龛",
  dialogProgress: "Continue|Travel|Sail|Depart|Enter|Proceed|Reward|Claim|Accept|Complete|Take|Refuge|Khari|Glade|Ziggurat|Endgame|Holten|Qimah|Kriar|繼續|继续|前往|啟程|启程|進入|进入|獎勵|奖励|領取|领取|接受|完成|庇護所|庇护所|凱里|凯里|灰燼林地|灰烬林地|神塔|終局|终局",
  dialogClose: "Goodbye|Close|Farewell|Leave|Cancel|再會|再见|關閉|关闭|離開|离开|取消",
  dialogSkip: "Buy|Sell|Trade|Gamble|Disenchant|Identify|Stash|購買|购买|出售|交易|賭博|赌博|分解|鑑定|鉴定|倉庫|仓库",
  endgameTown: "G_Endgame_Town|Endgame_Town|Ziggurat Refuge|金字塔避難所|金字塔避难所|終局神塔避難所|终局神塔避难所",
};

// ── 间章 1-3 完整区域路线表 (P1_* / P2_* / P3_* -> G_Endgame_Town) ──
const INTERLUDE_ROUTES = {
  // ══ Interlude 1: The Curse of Holten (霍尔顿的诅咒) ══
  "P1_town": {
    chapter: 1,
    chapterName: "Interlude 1|間章一：霍爾頓的詛咒|间章一：霍尔顿的诅咒",
    name: "The Refuge|庇護所營地|庇护所营地",
    isTown: true,
    townNpcs: [
      "Hooded|HoodedOne|HoodedMentor|黑衣幽魂|兜帽人",
      "Una|烏娜|乌娜",
      "Renly|倫利|伦利",
      "Finn|芬恩|芬恩",
      "Varek|瓦雷克|瓦雷克",
      "Delilah|黛麗拉|黛丽拉",
    ],
    landmarks: ["Scorched Farmlands|Farmlands|火噬農地|火噬农地|焦灼農田|焦灼农田|Waypoint|傳送點|传送点"],
    nextTransition: "Scorched Farmlands|Farmlands|P1_1|火噬農地|火噬农地|焦灼農田|焦灼农田|AreaTransition",
    questHints: "Curse of Holten|Holten|Refuge|Serle|霍爾頓的詛咒|霍尔顿的诅咒|庇護所|庇护所|塞爾|塞尔",
  },
  "P1_1": {
    chapter: 1,
    chapterName: "Interlude 1|間章一：霍爾頓的詛咒|间章一：霍尔顿的诅咒",
    name: "Scorched Farmlands|火噬農地|火噬农地|焦灼农田",
    isTown: false,
    bosses: "Isolde|Heldra|漆黑燃焰|希爾德菈|希尔德菈|白色幽影|伊索德|Boss|首領|首领",
    objectives: [
      "Waypoint|傳送點|传送点",
      "Quest|Altar|Shrine|任務|任务|祭壇|祭坛|神龕|神龛",
    ],
    landmarks: [
      "Stones of Serle|Stones of serle|monolith_transition|塞爾巨石群|塞爾之石|塞尔之石",
      "Forest 1 of 2|Blackwood|forest_transition|焦黑林地|焦黑林地",
    ],
    optionalTransition: "Stones of Serle|monolith_transition|P1_2|塞爾巨石群|塞爾之石|塞尔之石",
    optionalDoneKey: "interlude1_stones_done",
    nextTransition: "The Blackwood|Blackwood|Forest|forest_transition|P1_3|焦黑林地|焦黑林地",
    questHints: "Scorched Farmlands|Stones of Serle|Blackwood|火噬農地|火噬农地|焦灼农田|塞爾巨石群|塞尔之石|焦黑林地",
  },
  "P1_2": {
    chapter: 1,
    chapterName: "Interlude 1|間章一：霍爾頓的詛咒|间章一：霍尔顿的诅咒",
    name: "Stones of Serle|塞爾巨石群|塞尔之石",
    isTown: false,
    bosses: "Siora|Megalith|Boss|希奧拉|希奥拉|巨石|首領|首领",
    objectives: [
      "Monolith|Stone|Altar|Ritual|Seal|巨石碑|石碑|祭壇|祭坛|祭祀|封印",
      "Waypoint|傳送點|传送点",
    ],
    landmarks: [
      "Boss|RitualClearing|首領|首领|祭祀",
      "Farmlands|farmlands_transition|火噬農地|火噬农地|焦灼农田",
    ],
    markDoneOnBossClear: "interlude1_stones_done",
    nextTransition: "Scorched Farmlands|Farmlands|farmlands_transition|P1_1|火噬農地|火噬农地|焦灼农田",
    questHints: "Stones of Serle|Siora|Megalith|塞爾巨石群|塞尔之石|希奧拉|希奥拉",
  },
  "P1_3": {
    chapter: 1,
    chapterName: "Interlude 1|間章一：霍爾頓的詛咒|间章一：霍尔顿的诅咒",
    name: "The Blackwood|焦黑林地|焦黑林地",
    isTown: false,
    bosses: "Boss|Unique|首領|首领",
    objectives: [
      "Omen|Altar|Shrine|Quest|預兆|预兆|祭壇|祭坛|神龕|神龛|任務|任务",
      "Waypoint|傳送點|传送点",
    ],
    landmarks: [
      "Holten|holten_transition|霍爾頓|霍尔顿",
    ],
    nextTransition: "Holten|holten_transition|P1_4|霍爾頓|霍尔顿",
    questHints: "Blackwood|Holten|焦黑林地|霍爾頓|霍尔顿",
  },
  "P1_4": {
    chapter: 1,
    chapterName: "Interlude 1|間章一：霍爾頓的詛咒|间章一：霍尔顿的诅咒",
    name: "Holten|霍爾頓|霍尔顿",
    isTown: false,
    bosses: "Sigbert|Godwin|Boss|西格伯特|戈德溫|戈德温|首領|首领",
    objectives: [
      "Soul Ferryman|Ferryman|holtondock|靈魂渡船人|灵魂渡船人|渡船人",
      "Waypoint|傳送點|传送点",
      "Quest|Altar|任務|任务|祭壇|祭坛",
    ],
    landmarks: [
      "Bosses|Chaple|教堂|首領|首领",
      "Woven|Wolvenhold|Prison_entrance|狼嚎要塞|狼嚎要塞",
      "Holten Estate|Holton Estate|holton_estate_transition|霍爾頓莊園|霍尔顿庄园",
    ],
    optionalTransition: "Wolvenhold|Woven|Prison_entrance|P1_5|狼嚎要塞|狼嚎要塞",
    optionalDoneKey: "interlude1_wolvenhold_done",
    nextTransition: "Holten Estate|Holton Estate|holton_estate_transition|P1_6|霍爾頓莊園|霍尔顿庄园",
    questHints: "Holten|Wolvenhold|Estate|霍爾頓|霍尔顿|狼嚎要塞|莊園|庄园",
  },
  "P1_5": {
    chapter: 1,
    chapterName: "Interlude 1|間章一：霍爾頓的詛咒|间章一：霍尔顿的诅咒",
    name: "Wolvenhold|狼嚎要塞|狼嚎要塞",
    isTown: false,
    bosses: "Oswin|Dread Warden|Warden|Boss|奧斯溫|奥斯温|典獄長|典狱长|首領|首领",
    objectives: [
      "Waypoint|傳送點|传送点",
      "Quest|Book|Passive|任務|任务|天賦書|天赋书",
    ],
    landmarks: [
      "Boss|Holten_Prison_Bossroom|首領|首领",
    ],
    markDoneOnBossClear: "interlude1_wolvenhold_done",
    nextTransition: "Holten|P1_4|Waypoint|霍爾頓|霍尔顿|傳送點|传送点",
    questHints: "Wolvenhold|Oswin|Warden|狼嚎要塞|奧斯溫|奥斯温",
  },
  "P1_6": {
    chapter: 1,
    chapterName: "Interlude 1|間章一：霍爾頓的詛咒|间章一：霍尔顿的诅咒",
    name: "Holten Estate|霍爾頓莊園|霍尔顿庄园",
    isTown: false,
    bosses: "Wulfric|Elswyth|Thane|Lady|Boss|沃爾夫里克|沃尔夫里克|艾爾絲薇絲|艾尔丝薇丝|首領|首领",
    objectives: [
      "Waypoint|傳送點|传送点",
      "Quest|Portal|Hooded|任務|任务|傳送門|传送门|兜帽人",
    ],
    landmarks: [
      "Boss stairs|StairsUp|HoltenBossStairsDown|首領樓梯|首领楼梯",
      "Boss|首領|首领",
    ],
    markDoneOnBossClear: "interlude1_completed",
    nextTransition: "Refuge|Khari|Portal|P1_town|P2_town|庇護所|庇护所|凱里|凯里|傳送門|传送门",
    questHints: "Holten Estate|Wulfric|Elswyth|霍爾頓莊園|霍尔顿庄园",
  },

  // ══ Interlude 2: The Stolen Barya (被偷的巨灵之币 / 被盗的巴雅) ══
  "P2_town": {
    chapter: 2,
    chapterName: "Interlude 2|間章二：被偷的巨靈之幣|间章二：被偷的巨灵之币",
    name: "The Khari Bazaar|卡里市集|卡里市集|凯里市场",
    isTown: true,
    townNpcs: [
      "Asala|Sekhema|絲克瑪·阿薩拉|丝克玛·阿萨拉|阿薩拉|阿萨拉",
      "Zarka|札卡|扎卡",
      "Risu|芮蘇|芮苏|里苏",
      "Hooded|HoodedOne|黑衣幽魂|兜帽人",
    ],
    landmarks: ["Khari Crossing|卡里交匯道|卡里交汇道|凯里路口|Waypoint|傳送點|传送点"],
    nextTransition: "Khari Crossing|P2_1|卡里交匯道|卡里交汇道|凯里路口|AreaTransition",
    questHints: "Stolen Barya|Stolen Djinn|Khari|Asala|Qimah|被偷的巨靈之幣|被偷的巨灵之币|水之贈禮|水之赠礼|卡里|凱里|凯里|奇瑪|奇玛",
  },
  "P2_1": {
    chapter: 2,
    chapterName: "Interlude 2|間章二：被偷的巨靈之幣|间章二：被偷的巨灵之币",
    name: "The Khari Crossing|卡里交匯道|卡里交汇道|凯里路口",
    isTown: false,
    bosses: "Akthi|Anundr|最終之刺|艾克提|阿克提|沙蟲|艾能德|阿农德|Boss|首領|首领",
    objectives: [
      "Seal|SaltWaste_Building|Altar|Forge|Titan_Forge|Skull|封印|祭壇|祭坛|鍛造台|锻造台",
      "Torbik|托比克|托比克",
      "Waypoint|傳送點|传送点",
    ],
    landmarks: [
      "Bosses|Salt_Waste_Bossroom|首領|首领",
      "Seal|Forge|Titan_Forge|封印|鍛造台|锻造台",
      "Pools of Khatal|Dregs_Transition|卡塔爾之池|卡塔尔之池",
      "Galai Gates|The Galai Gates|gates_exit_transition|加萊之門|加莱之门",
    ],
    optionalTransition: "Pools of Khatal|Dregs_Transition|P2_2|卡塔爾之池|卡塔尔之池",
    optionalDoneKey: "interlude2_sanctuary_done",
    nextTransition: "Galai Gates|The Galai Gates|gates_exit_transition|P2_5|P2_4|加萊之門|加莱之门",
    questHints: "Khari Crossing|Khatal|Galai|卡里交匯道|卡里交汇道|凯里路口|卡塔爾|卡塔尔|加萊|加莱",
  },
  "P2_2": {
    chapter: 2,
    chapterName: "Interlude 2|間章二：被偷的巨靈之幣|间章二：被偷的巨灵之币",
    name: "Pools of Khatal|卡塔爾之池|卡塔尔之池",
    isTown: false,
    bosses: "Boss|Unique|首領|首领",
    objectives: [
      "Waypoint|傳送點|传送点",
      "Quest|Altar|任務|任务|祭壇|祭坛",
    ],
    landmarks: [
      "Sel Khari Sanctuary|PenitentArchive_Exit|Exit|塞爾卡里庇護所|塞尔卡里庇护所|塞尔卡里圣所|出口",
    ],
    nextTransition: "Sel Khari Sanctuary|PenitentArchive_Exit|Exit|P2_3|塞爾卡里庇護所|塞尔卡里庇护所|塞尔卡里圣所|出口",
    questHints: "Pools of Khatal|Sel Khari|卡塔爾之池|卡塔尔之池|塞爾卡里|塞尔卡里",
  },
  "P2_3": {
    chapter: 2,
    chapterName: "Interlude 2|間章二：被偷的巨靈之幣|间章二：被偷的巨灵之币",
    name: "Sel Khari Sanctuary|塞爾卡里庇護所|塞尔卡里庇护所|塞尔卡里圣所",
    isTown: false,
    bosses: "Elzarah|Cobra|Boss|艾爾扎拉|艾尔扎拉|眼鏡蛇|眼镜蛇|首領|首领",
    objectives: [
      "Seal|SealPillar|Pillar|Altar|封印|石柱|祭壇|祭坛",
      "Waypoint|傳送點|传送点",
    ],
    landmarks: [
      "2 Seal|SealPillar|封印|石柱",
      "Boss|BossRoomTile|首領|首领",
    ],
    markDoneOnBossClear: "interlude2_sanctuary_done",
    nextTransition: "Khari Crossing|Pools of Khatal|Galai Gates|P2_1|P2_5|Waypoint|卡里交匯道|卡里交汇道|凯里路口|加萊之門|加莱之门|傳送點|传送点",
    questHints: "Sel Khari|Elzarah|Seal|塞爾卡里|塞尔卡里|艾爾扎拉|艾尔扎拉|封印",
  },
  "P2_4": {
    chapter: 2,
    chapterName: "Interlude 2|間章二：被盜的巴雅|间章二：被盗的巴雅",
    name: "The Galai Gates Approach|加萊之門外圍|加莱之门外围",
    isTown: false,
    bosses: "Vornas|Boss|沃納斯|沃纳斯|首領|首领",
    objectives: [
      "Waypoint|傳送點|传送点",
      "Quest|Seal|Gate|任務|任务|封印|大門|大门",
    ],
    landmarks: [
      "Saitwaste Entrance|Galai Gates|Gates|加萊之門|加莱之门|入口",
    ],
    nextTransition: "Galai Gates|Qimah|P2_5|P2_6|加萊之門|加莱之门|奇瑪|奇玛",
    questHints: "Galai Gates|Qimah|加萊之門|加莱之门|奇瑪|奇玛",
  },
  "P2_5": {
    chapter: 2,
    chapterName: "Interlude 2|間章二：被盜的巴雅|间章二：被盗的巴雅",
    name: "The Galai Gates|加萊之門|加莱之门",
    isTown: false,
    bosses: "Vornas|Fell Flame|Boss|沃納斯|沃纳斯|墮焰|堕焰|首領|首领",
    objectives: [
      "Waypoint|傳送點|传送点",
      "Gate|Lever|Quest|大門|大门|機關|机关|任務|任务",
    ],
    landmarks: [
      "Gates end|GatesEnd|加萊之門|加莱之门|出口",
      "Boss|首領|首领",
    ],
    nextTransition: "Qimah|Gates end|GatesEnd|P2_6|奇瑪|奇玛|出口",
    questHints: "Galai Gates|Vornas|Qimah|加萊之門|加莱之门|沃納斯|沃纳斯|奇瑪|奇玛",
  },
  "P2_6": {
    chapter: 2,
    chapterName: "Interlude 2|間章二：被盜的巴雅|间章二：被盗的巴雅",
    name: "Qimah|奇瑪|奇玛",
    isTown: false,
    bosses: "Boss|Unique|首領|首领",
    objectives: [
      "Pillar|Seven Pillars|Altar|Shrine|Buff|石柱|祭壇|祭坛|神龕|神龛",
      "Waypoint|傳送點|传送点",
    ],
    landmarks: [
      "Pillars|Buff choice|SevenWaters|石柱|增益",
      "Entrance|Arena_Transition|Qimah Reservoir|奇瑪水庫|奇玛水库|入口",
    ],
    nextTransition: "Qimah Reservoir|Reservoir|Sanctum|P2_7|奇瑪水庫|奇玛水库|奇瑪聖壇|奇玛圣坛",
    questHints: "Qimah|Pillars|Reservoir|奇瑪|奇玛|石柱|水庫|水库",
  },
  "P2_7": {
    chapter: 2,
    chapterName: "Interlude 2|間章二：被偷的巨靈之幣|间章二：被偷的巨灵之币",
    name: "Qimah Reservoir|奇瑪水庫|奇玛水库",
    isTown: false,
    bosses: "Azmadi|Faridun|Prince|法里登王子|亞茲馬迪|亚兹马迪|阿茲馬迪|阿兹马迪|Boss|首領|首领",
    objectives: [
      "Sacred Water|Water|Pillar|Altar|Quest|聖水|圣水|石柱|祭壇|祭坛|任務|任务",
      "Waypoint|傳送點|传送点",
    ],
    landmarks: [
      "Boss|Qimah_bossroom|首領|首领",
      "Pillars|Buff choice|石柱|增益",
    ],
    markDoneOnBossClear: "interlude2_completed",
    nextTransition: "Khari Bazaar|Glade|Portal|P2_town|P3_town|卡里市集|凱里市場|凯里市场|灰燼林地|灰烬林地|傳送門|传送门",
    questHints: "Qimah Reservoir|Azmadi|Sacred Water|奇瑪水庫|奇玛水库|亞茲馬迪|亚兹马迪",
  },

  // ══ Interlude 3: Doryani's Contingency (多里亚尼的意外事件 / 应急预案) ══
  "P3_town": {
    chapter: 3,
    chapterName: "Interlude 3|間章三：多里亞尼的意外事件|间章三：多里亚尼的意外事件",
    name: "The Glade|灰燼林地營地|灰烬林地营地",
    isTown: true,
    townNpcs: [
      "Doryani|多里亞尼|多里亚尼",
      "Delwyn|德爾溫|德尔温",
      "Hooded|HoodedOne|黑衣幽魂|兜帽人",
      "Alva|阿爾瓦|阿尔瓦",
    ],
    landmarks: ["Ashen Forest|灰燼森林|灰烬森林|灰烬之森|Waypoint|傳送點|传送点"],
    nextTransition: "Ashen Forest|P3_1|灰燼森林|灰烬森林|灰烬之森|AreaTransition",
    questHints: "Contingency|Doryani|Glade|Ashen|Kriar|Cuachic|多里亞尼的意外事件|多里亚尼的意外事件|庫萊亞山|库莱亚山|灰燼|灰烬|庫勒馬克|库勒马克",
  },
  "P3_1": {
    chapter: 3,
    chapterName: "Interlude 3|間章三：多里亞尼的意外事件|间章三：多里亚尼的意外事件",
    name: "Ashen Forest|灰燼森林|灰烬森林|灰烬之森",
    isTown: false,
    bosses: "Boss|Unique|首領|首领",
    objectives: [
      "Monument|Altar|Quest|紀念碑|纪念碑|祭壇|祭坛|任務|任务",
      "Waypoint|傳送點|传送点",
    ],
    landmarks: [
      "Kriar Village|Jungle_to_KriarVillage|庫萊亞村|库莱亚村|克里亞村|克里亚村",
    ],
    nextTransition: "Kriar Village|Jungle_to_KriarVillage|P3_2|庫萊亞村|库莱亚村|克里亞村|克里亚村",
    questHints: "Ashen Forest|Kriar Village|灰燼森林|灰烬森林|庫萊亞村|库莱亚村|克里亚村",
  },
  "P3_2": {
    chapter: 3,
    chapterName: "Interlude 3|間章三：多里亞尼的意外事件|间章三：多里亚尼的意外事件",
    name: "Kriar Village|庫萊亞村|库莱亚村|克里亚村",
    isTown: false,
    bosses: "Lythara|Wayward Spear|Boss|莉莎拉|迷途之槍|迷途之枪|首領|首领",
    objectives: [
      "Spirit|Gem|Quest|精魂|任務|任务",
      "Waypoint|傳送點|传送点",
    ],
    landmarks: [
      "Boss|KriarVillage_Bossroom|首領|首领",
      "Glacial Tarn|冰川山湖|冰川山湖",
    ],
    nextTransition: "Glacial Tarn|P3_3|冰川山湖|冰川山湖|AreaTransition",
    questHints: "Kriar Village|Lythara|Glacial Tarn|庫萊亞村|库莱亚村|克里亚村|莉莎拉|冰川山湖",
  },
  "P3_3": {
    chapter: 3,
    chapterName: "Interlude 3|間章三：多里亞尼的意外事件|间章三：多里亚尼的意外事件",
    name: "Glacial Tarn|冰川山湖|冰川山湖",
    isTown: false,
    bosses: "Rakkar|Frozen Talon|Boss|拉卡爾|拉卡尔|冰爪|首領|首领",
    objectives: [
      "Waypoint|傳送點|传送点",
      "Quest|Altar|任務|任务|祭壇|祭坛",
    ],
    landmarks: [
      "Boss|GlacialTarn_Bossroom|首領|首领",
      "Howling Caves|Coves|咆哮洞窟|洞穴",
      "Kriar Peaks|庫萊亞山|库莱亚山|克里亞山峰|克里亚山峰",
    ],
    optionalTransition: "Howling Caves|P3_4|咆哮洞窟|咆哮洞窟",
    optionalDoneKey: "interlude3_caves_done",
    nextTransition: "Kriar Peaks|P3_5|庫萊亞山|库莱亚山|克里亞山峰|克里亚山峰|AreaTransition",
    questHints: "Glacial Tarn|Rakkar|Howling Caves|Kriar Peaks|冰川山湖|咆哮洞窟|庫萊亞山|库莱亚山|克里亚山峰",
  },
  "P3_4": {
    chapter: 3,
    chapterName: "Interlude 3|間章三：多里亞尼的意外事件|间章三：多里亚尼的意外事件",
    name: "Howling Caves|咆哮洞窟|咆哮洞窟",
    isTown: false,
    bosses: "Yeti|Abominable|Boss|雪怪|憎惡雪怪|憎恶雪怪|首領|首领",
    objectives: [
      "Waypoint|傳送點|传送点",
      "Quest|Passive|任務|任务|天賦|天赋",
    ],
    landmarks: [
      "Boss|Cave_Bossroom|首領|首领",
    ],
    markDoneOnBossClear: "interlude3_caves_done",
    nextTransition: "Glacial Tarn|Kriar Peaks|P3_3|P3_5|Waypoint|冰川山湖|庫萊亞山|库莱亚山|克里亚山峰|傳送點|传送点",
    questHints: "Howling Caves|Yeti|咆哮洞窟|雪怪",
  },
  "P3_5": {
    chapter: 3,
    chapterName: "Interlude 3|間章三：多里亞尼的意外事件|间章三：多里亚尼的意外事件",
    name: "Kriar Peaks|庫萊亞山|库莱亚山|克里亚山峰",
    isTown: false,
    bosses: "Boss|Unique|首領|首领",
    objectives: [
      "Madox|Elder|Medition|馬多克斯|马多克斯|長老|长老",
      "Waypoint|傳送點|传送点",
    ],
    landmarks: [
      "Medition_Ridge|Madox|冥想山脊|馬多克斯|马多克斯",
      "Ravine|Etched Ravine|Ravine_Exit_Transition|蝕刻峽谷|蚀刻峡谷",
    ],
    nextTransition: "Etched Ravine|Ravine|Ravine_Exit_Transition|P3_6|蝕刻峽谷|蚀刻峡谷",
    questHints: "Kriar Peaks|Madox|Etched Ravine|庫萊亞山|库莱亚山|克里亚山峰|蝕刻峽谷|蚀刻峡谷",
  },
  "P3_6": {
    chapter: 3,
    chapterName: "Interlude 3|間章三：多里亞尼的意外事件|间章三：多里亚尼的意外事件",
    name: "Etched Ravine|蝕刻峽谷|蚀刻峡谷",
    isTown: false,
    bosses: "Stormgore|Guardian|Boss|暴怒者|風暴踐踏者|风暴践踏者|守衛|守卫|首領|首领",
    objectives: [
      "Waypoint|傳送點|传送点",
      "Quest|Gate|Altar|任務|任务|大門|大门|祭壇|祭坛",
    ],
    landmarks: [
      "Boss|Ravine_Bossroom|首領|首领",
      "Cuachic Vault|BloodVault|庫勒馬克聖庫|库勒马克圣库",
    ],
    nextTransition: "Cuachic Vault|BloodVault|Vault|P3_7|庫勒馬克聖庫|库勒马克圣库|聖庫|圣库",
    questHints: "Etched Ravine|Stormgore|Cuachic Vault|蝕刻峽谷|蚀刻峡谷|庫勒馬克聖庫|库勒马克圣库",
  },
  "P3_7": {
    chapter: 3,
    chapterName: "Interlude 3|間章三：多里亞尼的意外事件|间章三：多里亚尼的意外事件",
    name: "The Cuachic Vault|庫勒馬克聖庫|库勒马克圣库",
    isTown: false,
    bosses: "Zelina|Zolin|Blood Priest|鮮血祭司|鲜血祭司|澤莉娜|泽莉娜|佐林|Boss|首領|首领",
    objectives: [
      "Doryani|Hooded|Portal|Altar|Quest|多里亞尼|多里亚尼|黑衣幽魂|兜帽人|傳送門|传送门|祭壇|祭坛|任務|任务",
      "Waypoint|傳送點|传送点",
    ],
    landmarks: [
      "Boss|BloodVault_Bossroom|首領|首领",
    ],
    markDoneOnBossClear: "interlude3_completed",
    nextTransition: "Ziggurat Refuge|Endgame|Glade|Portal|G_Endgame_Town|P3_town|金字塔避難所|金字塔避难所|終局神塔避難所|终局神塔避难所|神塔|灰燼林地|灰烬林地|傳送門|传送门",
    questHints: "Cuachic Vault|Zelina|Zolin|Ziggurat|庫勒馬克聖庫|库勒马克圣库|金字塔避難所|神塔",
  },
};

// ── Jint 4 兼容辅助工具 ──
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

function isEndgameTown(areaCode) {
  return matchesAnyAlias(areaCode, COMMON_PATTERNS.endgameTown);
}

function resolveInterludeRoute(rawCode) {
  const norm = normalizeAreaCode(rawCode);
  if (INTERLUDE_ROUTES[norm.raw]) return INTERLUDE_ROUTES[norm.raw];
  if (INTERLUDE_ROUTES[norm.base]) return INTERLUDE_ROUTES[norm.base];

  const upper = norm.base.toUpperCase();
  if (upper.indexOf("P1_") === 0 || upper.indexOf("P2_") === 0 || upper.indexOf("P3_") === 0) {
    const ch = upper.charAt(1) === "1" ? 1 : (upper.charAt(1) === "2" ? 2 : 3);
    const isTown = upper.indexOf("TOWN") >= 0;
    return {
      chapter: ch,
      chapterName: `Interlude ${ch}|間章 ${ch}|间章 ${ch}`,
      name: `${norm.base}|間章區域 ${norm.base}|间章区域 ${norm.base}`,
      isTown: isTown,
      townNpcs: ["Doryani|多里亞尼|多里亚尼", "Asala|阿薩拉|阿萨拉", "Hooded|兜帽人|兜帽人"],
      bosses: "Boss|Unique|首領|首领",
      objectives: [COMMON_PATTERNS.waypoint, COMMON_PATTERNS.questObject],
      landmarks: ["Boss|首領|首领", COMMON_PATTERNS.areaTransition],
      nextTransition: COMMON_PATTERNS.areaTransition,
      questHints: "",
    };
  }
  return null;
}

function getMaxTicks() {
  const configured = script.get("max_ticks", null);
  if (typeof configured === "number" && configured > 0) {
    return Math.floor(configured);
  }
  return script.isDryRun() ? CONFIG.defaultDryRunMaxTicks : CONFIG.defaultLiveMaxTicks;
}

// ── 对话框与城镇交互处理 ──
function handleOpenDialog(route) {
  if (!ui.isDialogOpen()) return false;
  const title = ui.dialogTitle();
  const opts = ui.dialogOptions();
  log(`[间章对话] NPC="${title}" 选项数=${listLen(opts)}`);

  // 1) 优先点击剧情/任务推进选项（跳过商店/仓库等无关选项）
  if (isList(opts)) {
    for (let i = 0; i < opts.length; i++) {
      const opt = opts[i];
      if (!opt || !opt.visible) continue;
      if (matchesAnyAlias(opt.text, COMMON_PATTERNS.dialogSkip)) continue;
      if (matchesAnyAlias(opt.text, COMMON_PATTERNS.dialogClose)) continue;

      if ((route && route.questHints && matchesAnyAlias(opt.text, route.questHints))
          || matchesAnyAlias(opt.text, COMMON_PATTERNS.dialogProgress)) {
        const res = ui.selectDialog(opt.index, 260);
        log(`[间章对话] 选择任务选项 [${opt.index}] "${opt.text}" ok=${res.ok} reason=${res.reason}`);
        return true;
      }
    }

    // 2) 若有非跳过/非关闭选项，尝试第一个可见选项
    for (let i = 0; i < opts.length; i++) {
      const opt = opts[i];
      if (!opt || !opt.visible) continue;
      if (matchesAnyAlias(opt.text, COMMON_PATTERNS.dialogSkip)) continue;
      if (matchesAnyAlias(opt.text, COMMON_PATTERNS.dialogClose)) continue;
      const res = ui.selectDialog(opt.index, 260);
      log(`[间章对话] 选择可见选项 [${opt.index}] "${opt.text}" ok=${res.ok}`);
      return true;
    }
  }

  // 3) 关闭对话
  const bye = ui.selectDialog(COMMON_PATTERNS.dialogClose, 220);
  if (!bye.ok) {
    ui.closeDialog(false, 200);
  }
  return true;
}

function handleTownZone(areaCode, areaHash, route) {
  const zoneLabel = displayBilingual(route.name);
  script.setStep(`[间章${route.chapter}·城镇] ${zoneLabel}: 状态补给与任务交付`);

  if (handleOpenDialog(route)) return true;

  // 1) 血量或魔力偏低时优先使用治疗之井
  if (player.hpPct() < CONFIG.healTownHpPct || player.manaPct() < CONFIG.healTownManaPct) {
    const well = world.findNearest(COMMON_PATTERNS.healingWell);
    if (well) {
      script.setStep(`[${zoneLabel}] 前往治疗之井恢复状态`);
      const wRes = nav.interact(COMMON_PATTERNS.healingWell, {
        arriveDist: 18,
        expectZoneChange: false,
        moveKey: CONFIG.moveKey,
      });
      if (wRes.ok) return true;
    }
  }

  // 2) 与带任务标记的 NPC 对话交付/接取任务
  const questNpcs = world.findQuestNpcs();
  if (listLen(questNpcs) > 0) {
    for (let i = 0; i < questNpcs.length; i++) {
      const npc = questNpcs[i];
      const visitedKey = `interlude_npc:${areaHash}:${npc.shortName}`;
      if (script.get(visitedKey, false)) continue;

      script.setStep(`[${zoneLabel}] 任务NPC交互: ${npc.shortName}`);
      log(`[间章城镇] 发现任务NPC ${npc.shortName} (dist=${npc.dist}, marker=${npc.hasQuestMarker})`);
      const res = nav.interact(npc.shortName, {
        arriveDist: 18,
        expectZoneChange: false,
        moveKey: CONFIG.moveKey,
      });
      if (res.ok) {
        if (!script.isDryRun()) sleep(250);
        handleOpenDialog(route);
        script.set(visitedKey, true);
        return true;
      }
    }
  }

  // 3) 若尚未发现带标NPC，尝试路由表内核心剧情NPC（如兜帽人/阿萨拉/多里亚尼）
  if (isList(route.townNpcs)) {
    for (let i = 0; i < route.townNpcs.length; i++) {
      const npcPat = route.townNpcs[i];
      const visitedKey = `interlude_story_npc:${areaHash}:${i}`;
      if (script.get(visitedKey, false)) continue;
      const npcs = world.findNpcs(npcPat);
      if (listLen(npcs) > 0 && npcs[0].targetable) {
        script.setStep(`[${zoneLabel}] 对话剧情NPC: ${npcs[0].shortName}`);
        const res = nav.interact(npcPat, {
          arriveDist: 18,
          expectZoneChange: false,
          moveKey: CONFIG.moveKey,
        });
        if (res.ok) {
          if (!script.isDryRun()) sleep(250);
          handleOpenDialog(route);
          script.set(visitedKey, true);
          return true;
        }
      }
    }
  }

  // 4) 寻找出城传送口或传送点推进下一张图
  const trans = world.findTransitions(route.nextTransition);
  const anyTrans = listLen(trans) > 0 ? trans : world.findTransitions();
  if (listLen(anyTrans) > 0) {
    const exit = anyTrans[0];
    script.setStep(`[${zoneLabel}] 前往区域出口: ${exit.shortName}`);
    log(`[间章城镇] 前往出口 ${exit.shortName} (${exit.x}, ${exit.y}) dist=${exit.dist}`);
    const res = nav.interact(exit.shortName, {
      arriveDist: 18,
      expectZoneChange: true,
      moveKey: CONFIG.moveKey,
    });
    return res.ok || res.zoneChanged;
  }

  // 5) 查找地标或探索城镇边缘
  if (isList(route.landmarks)) {
    for (let i = 0; i < route.landmarks.length; i++) {
      const lm = world.nearestLandmark(route.landmarks[i]);
      if (lm && lm.dist > 16) {
        script.setStep(`[${zoneLabel}] 走向地标: ${lm.name}`);
        nav.moveTo(lm.x, lm.y, { arriveDist: 16, moveKey: CONFIG.moveKey, label: lm.name });
        return true;
      }
    }
  }

  const exp = nav.exploreNext({ moveKey: CONFIG.moveKey, label: `${zoneLabel} 探索` });
  return !!exp.moved;
}

// ── 野外与地城战斗区域推进 ──
function handleCombatZone(areaCode, areaHash, route) {
  const zoneLabel = displayBilingual(route.name);

  if (handleOpenDialog(route)) return true;

  // 1) 近身清怪
  const nearby = world.findMonsters(CONFIG.combatRadius);
  if (listLen(nearby) > 0) {
    script.setStep(`[间章${route.chapter}·${zoneLabel}] 清理怪物 (${nearby.length})`);
    combat.clearNearby({
      radius: CONFIG.combatRadius,
      skills: CONFIG.skills,
      kiteHpPct: CONFIG.kiteHpPct,
    });
    return true;
  }

  // 2) 首领检测与激活（支持无敌/休眠态首领接近唤醒）
  const bosses = world.findBosses(CONFIG.bossSearchRadius);
  if (listLen(bosses) > 0) {
    const boss = bosses[0];
    script.setStep(`[${zoneLabel}] 讨伐首领: ${boss.shortName} (HP ${boss.hpPct}%)`);
    log(`[间章首领] 发现 ${boss.shortName} targetable=${boss.targetable} hp=${boss.hpPct}% dist=${boss.dist}`);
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
  } else if (route.markDoneOnBossClear && script.get(`saw_boss:${areaHash}`, false)) {
    script.set(route.markDoneOnBossClear, true);
  }

  // 3) 优先交互区域内任务NPC（如灵魂渡船人/长老马多克斯/多里亚尼）
  const questNpcs = world.findQuestNpcs();
  if (listLen(questNpcs) > 0) {
    for (let i = 0; i < questNpcs.length; i++) {
      const npc = questNpcs[i];
      const visitedKey = `interlude_field_npc:${areaHash}:${npc.shortName}`;
      if (script.get(visitedKey, false)) continue;
      script.setStep(`[${zoneLabel}] 交互任务NPC: ${npc.shortName}`);
      const res = nav.interact(npc.shortName, {
        arriveDist: 18,
        expectZoneChange: false,
        moveKey: CONFIG.moveKey,
        combatRadius: CONFIG.combatRadius,
      });
      if (res.ok) {
        if (!script.isDryRun()) sleep(220);
        handleOpenDialog(route);
        script.set(visitedKey, true);
        return true;
      }
    }
  }

  // 4) 区域关键物件（封印/石柱/祭坛/锻造台/传送点）
  if (isList(route.objectives)) {
    for (let i = 0; i < route.objectives.length; i++) {
      const objPat = route.objectives[i];
      const visitedKey = `interlude_obj:${areaHash}:${i}`;
      if (script.get(visitedKey, false)) continue;
      const obj = world.findNearest({ pattern: objPat, targetable: true });
      if (obj) {
        script.setStep(`[${zoneLabel}] 交互目标: ${obj.shortName}`);
        log(`[间章目标] 发现物件 ${obj.shortName} dist=${obj.dist}`);
        const res = nav.interact(obj.shortName, {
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

  // 5) 支线高价值分支（塞尔之石/狼嚎要塞+2天赋/卡塔尔之池/咆哮洞窟+2天赋）
  if (route.optionalTransition && route.optionalDoneKey && !script.get(route.optionalDoneKey, false)) {
    const optTrans = world.findTransitions(route.optionalTransition);
    if (listLen(optTrans) > 0) {
      const target = optTrans[0];
      script.setStep(`[${zoneLabel}] 前往支线奖励区: ${target.shortName}`);
      log(`[间章支线] 发现支线入口 ${target.shortName} dist=${target.dist}`);
      const res = nav.interact(target.shortName, {
        arriveDist: 18,
        expectZoneChange: true,
        moveKey: CONFIG.moveKey,
        combatRadius: CONFIG.combatRadius,
      });
      return res.ok || res.zoneChanged;
    }
  }

  // 6) 主线出口过图
  if (route.nextTransition) {
    const nextTrans = world.findTransitions(route.nextTransition);
    if (listLen(nextTrans) > 0) {
      const target = nextTrans[0];
      script.setStep(`[${zoneLabel}] 前往下一区域: ${target.shortName}`);
      log(`[间章推进] 发现主线出口 ${target.shortName} dist=${target.dist}`);
      const res = nav.interact(target.shortName, {
        arriveDist: 18,
        expectZoneChange: true,
        moveKey: CONFIG.moveKey,
        combatRadius: CONFIG.combatRadius,
      });
      return res.ok || res.zoneChanged;
    }
  }

  // 7) 沿已知地标方向推进（首领房 / 封印 / 出口地标）
  if (isList(route.landmarks)) {
    for (let i = 0; i < route.landmarks.length; i++) {
      const lmKey = `interlude_lm:${areaHash}:${i}`;
      if (script.get(lmKey, false)) continue;
      const lm = world.nearestLandmark(route.landmarks[i]);
      if (lm) {
        if (lm.dist <= 18) {
          script.set(lmKey, true);
          continue;
        }
        script.setStep(`[${zoneLabel}] 前往地标: ${lm.name}`);
        log(`[间章地标] 导航至 ${lm.name} (${lm.x}, ${lm.y}) dist=${lm.dist}`);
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

  // 8) 兜底寻找任意未访问的传送口
  const fallbackTrans = world.findTransitions();
  if (listLen(fallbackTrans) > 0) {
    const chosen = fallbackTrans[0];
    script.setStep(`[${zoneLabel}] 尝试区域出口: ${chosen.shortName}`);
    const res = nav.interact(chosen.shortName, {
      arriveDist: 18,
      expectZoneChange: true,
      moveKey: CONFIG.moveKey,
      combatRadius: CONFIG.combatRadius,
    });
    return res.ok || res.zoneChanged;
  }

  // 9) 探索未开图前沿
  script.setStep(`[${zoneLabel}] 探索未开图区域...`);
  const exp = nav.exploreNext({ moveKey: CONFIG.moveKey, label: `${zoneLabel} 探索` });
  return !!exp.moved;
}

// ── 主入口循环 ──
function runInterludesCampaign() {
  combat.setAutoRules(true);
  const maxTicks = getMaxTicks();
  log(`[间章脚本] 启动 PoE2 Interludes 1-3 自动化 (dryRun=${script.isDryRun()}, maxTicks=${maxTicks})`);

  let ticks = 0;
  let stalledTicks = 0;
  let lastArea = "";
  let lastPosKey = "";

  while (isRunning() && ticks < maxTicks) {
    ticks++;

    if (!game.inGame()) {
      script.setStep("等待进入游戏世界...");
      if (script.isDryRun() || !game.waitInGame(8000)) {
        log("[间章脚本] 当前未处于游戏内，安全退出。");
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
    const areaLvl = game.areaLevel();
    const pos = player.grid();

    // 记录首领发现状态用于击杀判定
    if (listLen(world.findBosses(CONFIG.bossSearchRadius)) > 0) {
      script.set(`saw_boss:${areaHash}`, true);
    }

    // 检测到抵达终局神塔避难所 -> 间章全部完成！
    if (isEndgameTown(areaCode)) {
      script.setStep("已抵达终局神塔避难所 (Ziggurat Refuge)，间章全部完成！");
      script.set("interludes_completed", true);
      script.set("campaign_completed", true);
      script.set("interludes_last_area", areaCode);
      log(`[间章完成] 抵达终局城镇 ${areaCode} (Lv${areaLvl}) | INTERLUDES_COMPLETE_ENDGAME_REACHED`);
      break;
    }

    const route = resolveInterludeRoute(areaCode);
    if (!route) {
      script.setStep(`当前区域 [${areaCode}] 不属于间章 (P1/P2/P3)`);
      log(`[间章提示] 当前区域 ${areaCode} 非间章区域，请先传送至庇护所(P1_town)/凯里市场(P2_town)/灰烬林地(P3_town) 或使用 campaign_full_runner.js。`);
      break;
    }

    if (areaCode !== lastArea) {
      lastArea = areaCode;
      script.set("interludes_last_area", areaCode);
      script.set("interludes_last_chapter", route.chapter);
      const activeQuests = quest.active();
      const qSummary = listLen(activeQuests) > 0
        ? activeQuests[0].title
        : "无右侧追踪任务";
      log(`[间章${route.chapter}] 进入区域 ${areaCode} - ${displayBilingual(route.name)} (Lv${areaLvl}) | 当前任务: ${qSummary}`);
    }

    const acted = route.isTown
      ? handleTownZone(areaCode, areaHash, route)
      : handleCombatZone(areaCode, areaHash, route);

    const posNow = player.grid();
    const posKey = `${areaHash}:${Math.round(posNow.x)},${Math.round(posNow.y)}`;
    if (!acted && posKey === lastPosKey) {
      stalledTicks++;
      if (stalledTicks >= CONFIG.maxStalledTicks) {
        log(`[间章脚本] 区域 ${areaCode} 已无更多可执行目标/未探索格，安全结束本轮运行。`);
        break;
      }
    } else {
      stalledTicks = 0;
    }
    lastPosKey = posKey;

    if (script.isDryRun() && ticks >= maxTicks) {
      log(`[间章脚本] Dry-Run 模拟决策完成 (ticks=${ticks}, area=${areaCode})。`);
      break;
    }

    sleep(CONFIG.stepDelayMs);
  }

  nav.clearHighlight();
  script.set("interludes_last_ticks", ticks);
  log(`[间章脚本] 本次运行结束 (ticks=${ticks}, lastArea=${lastArea || game.areaCode()})`);
}

runInterludesCampaign();
