using System.Text;
using System.Text.RegularExpressions;
using POE2Radar.Core.Game;

namespace POE2Radar.Overlay;

internal static class L10n
{
    public static bool IsZh(RadarSettings? rs)
        => rs?.Language is null || !rs.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase);

    public static string Pick(bool zh, string zhText, string enText) => zh ? zhText : enText;

    public static string CheatName(string name, string fallbackShort, bool zh)
    {
        if (!zh) return fallbackShort;
        return name switch
        {
            "NoAtlasFog"        => "去迷雾",
            "RevealMap"         => "全图",
            "InfiniteZoom"      => "无限视距",
            "EnemyHealthBars"   => "敌血条",
            "PlayerLightRadius" => "光照",
            _                   => fallbackShort,
        };
    }

    public static string CheatFullName(string name, string fallbackShort, bool zh)
    {
        if (!zh) return fallbackShort;
        return name switch
        {
            "NoAtlasFog"        => "去异界迷雾 (F1)",
            "RevealMap"         => "全图高亮 (F2)",
            "InfiniteZoom"      => "无限视距 (F3)",
            "EnemyHealthBars"   => "敌人血条 (F4)",
            "PlayerLightRadius" => "玩家光照 (F5)",
            _                   => fallbackShort,
        };
    }

    public static string LeagueName(Poe2Live.LeagueMechanic league, string enLabel, bool zh)
    {
        if (!zh) return enLabel;
        return league switch
        {
            Poe2Live.LeagueMechanic.Expedition => "先祖秘藏",
            Poe2Live.LeagueMechanic.Breach     => "裂隙",
            Poe2Live.LeagueMechanic.Ritual     => "祭祀",
            Poe2Live.LeagueMechanic.Delirium   => "惊悸迷雾",
            Poe2Live.LeagueMechanic.Abyss      => "深渊",
            Poe2Live.LeagueMechanic.Incursion  => "穿越",
            Poe2Live.LeagueMechanic.Legion     => "军团",
            Poe2Live.LeagueMechanic.Betrayal   => "辛迪加",
            Poe2Live.LeagueMechanic.Ultimatum  => "致命贪婪",
            Poe2Live.LeagueMechanic.Sanctum    => "圣所",
            Poe2Live.LeagueMechanic.Delve      => "矿坑",
            Poe2Live.LeagueMechanic.Heist      => "夺宝奇兵",
            Poe2Live.LeagueMechanic.Blight     => "菌潮",
            Poe2Live.LeagueMechanic.Hellscape  => "天灾",
            _                                  => enLabel,
        };
    }

    public static string CategoryName(Poe2Live.EntityCategory cat, bool zh)
    {
        if (!zh) return cat.ToString();
        return cat switch
        {
            Poe2Live.EntityCategory.Player     => "玩家",
            Poe2Live.EntityCategory.Monster    => "怪物",
            Poe2Live.EntityCategory.Npc        => "NPC",
            Poe2Live.EntityCategory.Chest      => "宝箱",
            Poe2Live.EntityCategory.Transition => "出口",
            Poe2Live.EntityCategory.Object     => "物件",
            _                                  => "其他",
        };
    }

    public static string DbCategoryName(string cat, bool zh)
    {
        if (string.IsNullOrWhiteSpace(cat)) return zh ? "其他" : "Other";
        return cat.ToLowerInvariant() switch
        {
            "monsters" or "monster"                     => zh ? "怪物" : "Monsters",
            "npc" or "npcs"                             => "NPC",
            "miscellaneousobjects" or "misc objects"    => zh ? "场景物件" : "Misc Objects",
            "chests" or "chest"                         => zh ? "宝箱" : "Chests",
            "characters" or "character"                 => zh ? "玩家角色" : "Characters",
            "shrines" or "shrine"                       => zh ? "神龛" : "Shrines",
            "critters" or "critter"                     => zh ? "小动物" : "Critters",
            "questobjects" or "quest objects"           => zh ? "任务物件" : "Quest Objects",
            "items"                                     => zh ? "物品" : "Items",
            "terrain"                                   => zh ? "地形" : "Terrain",
            "effects"                                   => zh ? "特效" : "Effects",
            "projectiles"                               => zh ? "投射物" : "Projectiles",
            "traps"                                     => zh ? "陷阱" : "Traps",
            "environment"                               => zh ? "环境" : "Environment",
            "pet" or "pets"                             => zh ? "宠物" : "Pets",
            "microtransactions"                         => zh ? "商城外观" : "Microtransactions",
            "ui"                                        => zh ? "界面" : "UI",
            "audio"                                     => zh ? "音频" : "Audio",
            "art"                                       => zh ? "美术资源" : "Art",
            "shaders"                                   => zh ? "着色器" : "Shaders",
            _                                           => cat,
        };
    }

    public static string RarityName(Poe2Live.Rarity rarity, bool zh)
    {
        if (!zh) return rarity.ToString();
        return rarity switch
        {
            Poe2Live.Rarity.Normal => "普通",
            Poe2Live.Rarity.Magic  => "魔法",
            Poe2Live.Rarity.Rare   => "稀有",
            Poe2Live.Rarity.Unique => "传奇",
            _                      => "",
        };
    }

    public static string ChestType(string enType, bool zh)
    {
        if (!zh || string.IsNullOrEmpty(enType)) return enType;
        return enType switch
        {
            "Strongbox"   => "保险箱",
            "Abyss Chest" => "深渊宝箱",
            "Ritual"      => "祭祀",
            "Expedition"  => "先祖秘藏",
            "Breach"      => "裂隙",
            "Delve"       => "矿坑",
            "Heist"       => "夺宝",
            "Megalith"    => "巨石",
            "Reward"      => "奖励箱",
            "Spire"       => "尖塔",
            "Trap Chest"  => "陷阱箱",
            "Tutorial"    => "教学箱",
            _             => enType,
        };
    }

    public static string FlaskStatus(string note, bool zh)
    {
        if (!zh || string.IsNullOrEmpty(note)) return note ?? "";
        return note.ToLowerInvariant() switch
        {
            "armed" or "ready" => "就绪",
            "paused"           => "暂停",
            "off (f8)"         => "关闭(F8)",
            "off"              => "关闭",
            "active"           => "生效中",
            _                  => note,
        };
    }

    public static string SessionState(string state, bool zh)
    {
        if (string.IsNullOrEmpty(state)) return "";
        return state.ToLowerInvariant() switch
        {
            "idle"      => zh ? "空闲" : "Idle",
            "starting"  => zh ? "启动中" : "Starting",
            "running"   => zh ? "运行中" : "Running",
            "paused"    => zh ? "已暂停" : "Paused",
            "stopping"  => zh ? "停止中" : "Stopping",
            "completed" => zh ? "已完成" : "Completed",
            "cancelled" => zh ? "已取消" : "Cancelled",
            "faulted"   => zh ? "异常终止" : "Faulted",
            _           => state,
        };
    }

    public static string DecisionBandName(string band, bool zh)
    {
        if (string.IsNullOrEmpty(band)) return "";
        return band.ToLowerInvariant() switch
        {
            "idle"        => zh ? "空闲" : "Idle",
            "survival"    => zh ? "生存保命" : "Survival",
            "hazarddodge" => zh ? "规避危险" : "Hazard Dodge",
            "interrupt"   => zh ? "打断/防卡" : "Interrupt",
            "combat"      => zh ? "自动战斗" : "Combat",
            "objective"   => zh ? "剧情目标" : "Objective",
            "navigation"  => zh ? "路径导航" : "Navigation",
            _             => band,
        };
    }

    // ── PoE2 Area Names ──

    private static readonly Dictionary<string, (string Zh, string En)> AreaNames = new(StringComparer.OrdinalIgnoreCase)
    {
        // Act 1
        ["G1_town"] = ("皆伐营地", "Clearfell Encampment"),
        ["G1_1"]    = ("河岸", "The Riverbank"),
        ["G1_2"]    = ("皆伐荒野", "Clearfell"),
        ["G1_3"]    = ("泥沼陋居", "Mud Burrow"),
        ["G1_4"]    = ("葛瑞尔林", "The Grelwood"),
        ["G1_5"]    = ("赤谷", "The Red Vale"),
        ["G1_6"]    = ("缠绕幽暗", "The Grim Tangle"),
        ["G1_7"]    = ("永恒墓园", "Cemetery of the Eternals"),
        ["G1_8"]    = ("执政官陵墓", "Mausoleum of the Praetor"),
        ["G1_9"]    = ("妃子之墓", "Tomb of the Consort"),
        ["G1_10"]   = ("永恒墓园竞技场", "Graveyard Arena"),
        ["G1_11"]   = ("狩猎场", "Hunting Grounds"),
        ["G1_12"]   = ("弗雷索恩", "Freythorn"),
        ["G1_13"]   = ("奥格姆农田", "Ogham Farmlands"),
        ["G1_13_1"] = ("奥格姆农田", "Ogham Farmlands"),
        ["G1_13_2"] = ("奥格姆村", "Ogham Village"),
        ["G1_14"]   = ("庄园城墙", "The Manor Ramparts"),
        ["G1_15"]   = ("奥格姆庄园", "Ogham Manor"),

        // Act 2
        ["G2_town"] = ("阿杜拉商队", "The Ardura Caravan"),
        ["G2_1"]    = ("瓦斯蒂里郊外", "Vastiri Outskirts"),
        ["G2_2"]    = ("叛徒通道", "Traitor's Passage"),
        ["G2_3"]    = ("哈拉尼之门", "The Halani Gates"),
        ["G2_4"]    = ("凯斯", "Keth"),
        ["G2_4_1"]  = ("凯斯", "Keth"),
        ["G2_4_2"]  = ("失落之城", "The Lost City"),
        ["G2_4_3"]  = ("埋葬神龛", "Buried Shrines"),
        ["G2_5"]    = ("乳齿象荒原", "Mastodon Badlands"),
        ["G2_5_1"]  = ("乳齿象荒原", "Mastodon Badlands"),
        ["G2_5_2"]  = ("骸骨之坑", "The Bone Pits"),
        ["G2_6"]    = ("泰坦之谷", "Valley of the Titans"),
        ["G2_7"]    = ("泰坦石窟", "The Titan Grotto"),
        ["G2_8"]    = ("戴沙尔", "Deshar"),
        ["G2_9"]    = ("哀悼之路", "Path of Mourning"),
        ["G2_9_1"]  = ("哀悼之路", "Path of Mourning"),
        ["G2_9_2"]  = ("戴沙尔尖塔", "The Spires of Deshar"),
        ["G2_10"]   = ("莫顿采石场", "Mawdun Quarry"),
        ["G2_10_1"] = ("莫顿采石场", "Mawdun Quarry"),
        ["G2_10_2"] = ("莫顿矿井", "Mawdun Mine"),
        ["G2_11"]   = ("哈拉尼荒原", "The Halani Wastes"),
        ["G2_12"]   = ("无畏号", "The Dreadnought"),
        ["G2_12_1"] = ("无畏号", "The Dreadnought"),
        ["G2_12_2"] = ("无畏号先锋", "Dreadnought Vanguard"),
        ["G2_13"]   = ("塞赫玛试炼", "Trial of the Sekhemas"),

        // Act 3
        ["G3_town"] = ("神塔营地", "Ziggurat Encampment"),
        ["G3_1"]    = ("沙风沼泽", "Sandswept Marsh"),
        ["G3_2"]    = ("蔓延荒原", "Infested Barrens"),
        ["G3_2_1"]  = ("蔓延荒原", "Infested Barrens"),
        ["G3_2_2"]  = ("马特兰水道", "The Matlan Waterways"),
        ["G3_3"]    = ("丛林废墟", "Jungle Ruins"),
        ["G3_4"]    = ("剧毒地穴", "The Venom Crypts"),
        ["G3_5"]    = ("奇美拉湿地", "Chimeral Wetlands"),
        ["G3_6"]    = ("吉夸尼机械厅", "Jiquani's Machinarium"),
        ["G3_6_1"]  = ("吉夸尼机械厅", "Jiquani's Machinarium"),
        ["G3_6_2"]  = ("吉夸尼圣殿", "Jiquani's Sanctum"),
        ["G3_7"]    = ("阿扎克泥沼", "The Azak Bog"),
        ["G3_8"]    = ("沉没之城", "The Drowned City"),
        ["G3_9"]    = ("熔火宝库", "The Molten Vault"),
        ["G3_10"]   = ("混沌试炼神殿", "The Temple of Chaos"),
        ["G3_11"]   = ("污秽之巅", "Apex of Filth"),
        ["G3_12"]   = ("神塔避难所", "Ziggurat Refuge"),
        ["G3_13"]   = ("混沌神殿", "The Temple of Chaos"),
        ["G3_14"]   = ("乌扎尔", "Utzaal"),
        ["G3_15"]   = ("乌扎尔", "Utzaal"),
        ["G3_16"]   = ("阿戈拉特", "Aggorat"),
        ["G3_17"]   = ("黑曜秘室", "The Black Chambers"),

        // Act 4
        ["G4_town"]   = ("金斯马奇港", "Kingsmarch"),
        ["G4_1"]      = ("亲族之岛", "Isle of Kin"),
        ["G4_1_1"]    = ("亲族之岛", "Isle of Kin"),
        ["G4_1_2"]    = ("火山巢穴", "Volcanic Warrens"),
        ["G4_2"]      = ("凯奇湾", "Kedge Bay"),
        ["G4_2_1"]    = ("凯奇湾", "Kedge Bay"),
        ["G4_2_2"]    = ("旅程终点", "Journey's End"),
        ["G4_3"]      = ("瓦卡帕努岛", "Whakapanu Island"),
        ["G4_3_1"]    = ("瓦卡帕努岛", "Whakapanu Island"),
        ["G4_3_2"]    = ("吟唱洞窟", "Singing Caverns"),
        ["G4_4"]      = ("亡者之厅", "Halls of the Dead"),
        ["G4_4_1"]    = ("希妮科拉之眼", "Eye of Hinekora"),
        ["G4_4_2"]    = ("亡者之厅", "Halls of the Dead"),
        ["G4_5"]      = ("被弃监狱", "Abandoned Prison"),
        ["G4_5_1"]    = ("被弃监狱", "Abandoned Prison"),
        ["G4_5_2"]    = ("孤寂拘留所", "Solitary Confinement"),
        ["G4_6"]      = ("阿拉斯塔岛", "Arastas"),
        ["G4_7"]      = ("伯劳之岛", "Shrike Island"),
        ["G4_8"]      = ("暮光之岛", "Twilight Island"),
        ["G4_8b"]     = ("暮光之岛", "Twilight Island"),
        ["G4_9"]      = ("挖掘营地", "Excavation"),
        ["G4_10"]     = ("先驱遗迹", "Precursor Ruins"),
        ["G4_11"]     = ("恩加卡努", "Ngakanu"),
        ["G4_11_1"]   = ("恩加卡努", "Ngakanu"),
        ["G4_11_1b"]  = ("恩加卡努", "Ngakanu"),
        ["G4_11_2"]   = ("部族之心", "Heart of the Tribe"),

        // Interludes
        ["P1_town"] = ("庇护所营地", "The Refuge"),
        ["P1_1"]    = ("焦灼农田", "Scorched Farmlands"),
        ["P1_2"]    = ("塞尔之石", "Stones of Serle"),
        ["P1_3"]    = ("焦黑林地", "The Blackwood"),
        ["P1_4"]    = ("霍尔顿", "Holten"),
        ["P1_5"]    = ("狼嚎要塞", "Wolvenhold"),
        ["P1_6"]    = ("霍尔顿庄园", "Holten Estate"),
        ["P2_town"] = ("凯里市场", "The Khari Bazaar"),
        ["P2_1"]    = ("凯里路口", "The Khari Crossing"),
        ["P2_2"]    = ("卡塔尔之池", "Pools of Khatal"),
        ["P2_3"]    = ("塞尔卡里圣所", "Sel Khari Sanctuary"),
        ["P2_4"]    = ("加莱之门", "The Galai Gates"),
        ["P2_5"]    = ("奇玛", "Qimah"),
        ["P2_6"]    = ("奇玛水库", "Qimah Reservoir"),
        ["P2_7"]    = ("奇玛圣坛", "Qimah Sanctum"),
        ["P3_town"] = ("灰烬林地营地", "The Glade"),
        ["P3_1"]    = ("灰烬之森", "Ashen Forest"),
        ["P3_2"]    = ("克里亚村", "Kriar Village"),
        ["P3_3"]    = ("冰川山湖", "Glacial Tarn"),
        ["P3_4"]    = ("咆哮洞窟", "Howling Caves"),
        ["P3_5"]    = ("克里亚山峰", "Kriar Peaks"),
        ["P3_6"]    = ("蚀刻峡谷", "Etched Ravine"),
        ["P3_7"]    = ("库勒马克圣库", "The Cuachic Vault"),

        // Endgame & Special
        ["G_Endgame_Town"]      = ("终局神塔避难所", "Ziggurat Refuge (Endgame)"),
        ["Endgame_Town"]        = ("终局神塔避难所", "Ziggurat Refuge (Endgame)"),
        ["Abyss_Intro"]         = ("深渊入口", "Lightless Passage"),
        ["MapBluff"]            = ("悬崖", "Bluff"),
        ["MapLostTowers"]       = ("失落高塔", "Lost Towers"),
        ["MapLostTowers_NoBoss"]= ("失落高塔", "Lost Towers"),
        ["MapMesa"]             = ("台地", "Mesa"),
        ["MapSwampTower"]       = ("沼泽高塔", "Swamp Tower"),
        ["MapCrypt"]            = ("地穴", "Crypt"),
        ["MapSteppe"]           = ("草原", "Steppe"),
        ["MapOasis"]            = ("绿洲", "Oasis"),
        ["MapSavannah"]         = ("稀树草原", "Savannah"),
        ["MapBloomingField"]    = ("繁花原野", "Blooming Field"),
        ["MapWillow"]           = ("柳林", "Willow"),
        ["MapSandspit"]         = ("沙嘴", "Sandspit"),
        ["MapMire"]             = ("泥潭", "Mire"),
        ["MapDecay"]            = ("腐朽", "Decay"),
        ["MapAugury"]           = ("占卜", "Augury"),
        ["MapSeepage"]          = ("渗流", "Seepage"),
        ["MapBastille"]         = ("堡垒", "Bastille"),
        ["MapCitadel"]          = ("城堡", "Citadel"),
    };

    public static string AreaName(string areaCode, bool zh)
    {
        if (string.IsNullOrWhiteSpace(areaCode)) return "";
        if (AreaNames.TryGetValue(areaCode, out var hit))
            return zh ? hit.Zh : hit.En;

        if (areaCode.StartsWith("C_", StringComparison.OrdinalIgnoreCase)
            && AreaNames.TryGetValue(areaCode[2..], out var cruelHit))
            return zh ? $"{cruelHit.Zh} (残酷)" : $"{cruelHit.En} (Cruel)";

        if (areaCode.StartsWith("Hideout", StringComparison.OrdinalIgnoreCase))
        {
            var suffix = areaCode[7..].Trim('_');
            if (string.IsNullOrEmpty(suffix)) return zh ? "藏身处" : "Hideout";
            var sub = TranslateTokenized(suffix, zh, out var matched);
            if (zh) return matched ? $"藏身处 · {sub}" : $"藏身处 · {SplitIdentifierToEnglish(suffix)}";
            return $"{SplitIdentifierToEnglish(suffix)} Hideout";
        }

        if (areaCode.StartsWith("Map", StringComparison.OrdinalIgnoreCase) && areaCode.Length > 3)
        {
            var suffix = areaCode[3..].Trim('_');
            var sub = TranslateTokenized(suffix, zh, out var matched);
            if (zh) return matched ? $"异界地图 · {sub}" : $"异界地图 · {SplitIdentifierToEnglish(suffix)}";
            return $"{SplitIdentifierToEnglish(suffix)} (Map)";
        }

        if (areaCode.StartsWith("Sanctum", StringComparison.OrdinalIgnoreCase))
            return zh ? "塞赫玛试炼" : "Trial of the Sekhemas";

        return areaCode;
    }

    // ── Bilingual Term Engine (Trie + DP Segmentation for PascalCase & lowercase GGPK slugs) ──

    private enum TermKind { Normal, Npc, NpcPhase, Noise, Context, Connector }

    private sealed class TrieNode
    {
        public readonly Dictionary<char, TrieNode> Next = new();
        public string? Zh;
        public string? En;
        public TermKind Kind;
        public bool IsTerminal;
    }

    private static readonly Lazy<TrieNode> TermTrie = new(BuildTermTrie);

    private static readonly Dictionary<string, (string Zh, string En)> ExactEntityNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Una"]                  = ("乌娜", "Una"),
        ["Renly"]                = ("伦利", "Renly"),
        ["Finn"]                 = ("芬恩", "Finn"),
        ["HoodedMentor"]         = ("兜帽人", "The Hooded One"),
        ["HoodedOne"]            = ("兜帽人", "The Hooded One"),
        ["Varek"]                = ("瓦雷克", "Varek"),
        ["Executioner"]          = ("刽子手", "The Executioner"),
        ["Alva"]                 = ("阿尔瓦", "Alva"),
        ["Doryani"]              = ("多里亚尼", "Doryani"),
        ["Sin"]                  = ("罪", "Sin"),
        ["Servi"]                = ("塞尔维", "Servi"),
        ["Asala"]                = ("阿萨拉", "Asala"),
        ["Zarka"]                = ("扎卡", "Zarka"),
        ["Shambrin"]             = ("尚布林", "Shambrin"),
        ["Oswald"]               = ("奥斯瓦尔德", "Oswald"),
        ["Ange"]                 = ("安格", "Ange"),
        ["Dannig"]               = ("丹尼格", "Dannig"),
        ["Rog"]                  = ("罗格", "Rog"),
        ["Tujen"]                = ("图金", "Tujen"),
        ["Gwennen"]              = ("格温妮", "Gwennen"),
        ["ClearfellPosting"]     = ("皆伐告示板", "Clearfell Notice Board"),
        ["Waypoint"]             = ("传送点", "Waypoint"),
        ["Stash"]                = ("仓库", "Stash"),
        ["GuildStash"]           = ("公会仓库", "Guild Stash"),
        ["HealingWell"]          = ("治疗之井", "Healing Well"),
        ["Checkpoint"]           = ("检查点", "Checkpoint"),
        ["Checkpoints"]          = ("检查点", "Checkpoints"),
        ["SalvageBench"]         = ("分解台", "Salvage Bench"),
        ["ReforgingBench"]       = ("重铸台", "Reforging Bench"),
        ["AreaTransition"]       = ("区域出口", "Area Transition"),
        ["Portal"]               = ("传送门", "Portal"),
        ["TownPortal"]           = ("回城传送门", "Town Portal"),
        ["Shrine"]               = ("神龛", "Shrine"),
        ["Altar"]                = ("祭坛", "Altar"),
        ["StrongBox"]            = ("保险箱", "Strongbox"),
        ["Chest"]                = ("宝箱", "Chest"),
        ["MossyChest"]           = ("苔藓宝箱", "Mossy Chest"),
        ["NoticeBoard"]          = ("告示板", "Notice Board"),
        ["MapDevice"]            = ("地图仪", "Map Device"),
        ["WorldItem"]            = ("地面物品", "World Item"),
        ["character"]            = ("玩家基础实体", "Base Player Entity"),
        ["character_login"]      = ("登录界面角色", "Login Screen Character"),
        ["character_mobile"]     = ("移动端角色模型", "Mobile Character Model"),
        ["demonform"]            = ("恶魔形态 (狱火师)", "Demon Form (Infernalist)"),
        ["forms"]                = ("变身形态", "Character Forms"),
        ["microtransactions"]    = ("商城特效", "Microtransactions"),
        ["microtransations"]     = ("商城特效", "Microtransactions"),
        ["unqiues"]              = ("传奇特效", "Unique Effects"),
    };

    private static readonly Dictionary<string, (string Zh, string En)> ContextSegments = new(StringComparer.OrdinalIgnoreCase)
    {
        ["four_act1"]      = ("第一章", "Act 1"),
        ["four_act2"]      = ("第二章", "Act 2"),
        ["four_act3"]      = ("第三章", "Act 3"),
        ["four_act4"]      = ("第四章", "Act 4"),
        ["four_act5"]      = ("第五章", "Act 5"),
        ["four_endgame"]   = ("终局", "Endgame"),
        ["four_interlude"] = ("间章", "Interlude"),
        ["act1"]           = ("第一章", "Act 1"),
        ["act2"]           = ("第二章", "Act 2"),
        ["act3"]           = ("第三章", "Act 3"),
        ["act4"]           = ("第四章", "Act 4"),
        ["act5"]           = ("第五章", "Act 5"),
        ["epilogue"]       = ("尾声", "Epilogue"),
        ["hideout"]        = ("藏身处", "Hideout"),
        ["missions"]       = ("任务", "Missions"),
        ["league"]         = ("赛季", "League"),
        ["endgame"]        = ("终局", "Endgame"),
    };

    private static readonly HashSet<string> GenericSubfolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "objects", "arenaobjects", "timelines", "graphs", "graph", "fx", "ao", "epk", "mat",
        "attachments", "outfits", "hairstyles", "hairtsyles", "minions", "masks", "skills",
        "projectiles", "weapons", "effects", "animations", "audio", "pet", "clone", "daemon",
        "daemons", "phase1", "phase2", "phase3", "phase4", "a4bossfight", "humanform",
        "normal", "hard", "boss", "unique", "rare", "magic", "variants", "variant",
        "models", "textures", "materials", "particles", "sounds", "misc", "other", "common",
        "general", "default", "base", "info", "props", "decals", "lights", "camera", "ui",
        "arena", "room", "floor", "walls", "wall", "doors", "door", "portal", "portals",
    };

    private static TrieNode BuildTermTrie()
    {
        var root = new TrieNode();
        void Add(string key, string zh, string en, TermKind kind = TermKind.Normal)
        {
            var node = root;
            foreach (var ch in key.ToLowerInvariant())
            {
                if (!node.Next.TryGetValue(ch, out var child))
                {
                    child = new TrieNode();
                    node.Next[ch] = child;
                }
                node = child;
            }
            node.Zh = zh;
            node.En = en;
            node.Kind = kind;
            node.IsTerminal = true;
        }

        // ── Noise / Technical Suffixes ──
        foreach (var n in new[] { "animate", "animated", "animation", "animations", "client", "standalone", "default", "remake", "playernew", "superunique", "new", "old", "test", "copy", "dummy", "helper", "handler", "handlers", "manager", "spawner", "trigger", "controller", "marker", "minimapicon", "nointeract", "interact" })
            Add(n, "", "", TermKind.Noise);

        // ── Connectors ──
        Add("of", "", "of", TermKind.Connector);
        Add("the", "", "the", TermKind.Connector);
        Add("and", "", "and", TermKind.Connector);

        // ── PoE2 NPCs ──
        Add("una", "乌娜", "Una", TermKind.Npc);
        Add("renly", "伦利", "Renly", TermKind.Npc);
        Add("finn", "芬恩", "Finn", TermKind.Npc);
        Add("hoodedmentor", "兜帽人", "Hooded Mentor", TermKind.Npc);
        Add("hoodedone", "兜帽人", "Hooded One", TermKind.Npc);
        Add("varek", "瓦雷克", "Varek", TermKind.Npc);
        Add("executioner", "刽子手", "Executioner", TermKind.Npc);
        Add("alva", "阿尔瓦", "Alva", TermKind.Npc);
        Add("alvarez", "阿尔瓦雷斯", "Alvarez", TermKind.Npc);
        Add("doryani", "多里亚尼", "Doryani", TermKind.Npc);
        Add("sin", "罪", "Sin", TermKind.Npc);
        Add("servi", "塞尔维", "Servi", TermKind.Npc);
        Add("asala", "阿萨拉", "Asala", TermKind.Npc);
        Add("zarka", "扎卡", "Zarka", TermKind.Npc);
        Add("shambrin", "尚布林", "Shambrin", TermKind.Npc);
        Add("oswald", "奥斯瓦尔德", "Oswald", TermKind.Npc);
        Add("ange", "安格", "Ange", TermKind.Npc);
        Add("dannig", "丹尼格", "Dannig", TermKind.Npc);
        Add("danning", "丹尼格", "Dannig", TermKind.Npc);
        Add("rog", "罗格", "Rog", TermKind.Npc);
        Add("tujen", "图金", "Tujen", TermKind.Npc);
        Add("gwennen", "格温妮", "Gwennen", TermKind.Npc);
        Add("clearfellposting", "皆伐告示板", "Clearfell Notice Board", TermKind.Npc);
        Add("einhar", "埃哈", "Einhar", TermKind.Npc);
        Add("niko", "尼科", "Niko", TermKind.Npc);
        Add("jun", "琼", "Jun", TermKind.Npc);
        Add("zana", "札娜", "Zana", TermKind.Npc);
        Add("zanas", "札娜", "Zana", TermKind.Npc);
        Add("kirac", "基拉克", "Kirac", TermKind.Npc);
        Add("piety", "派蒂", "Piety", TermKind.Npc);
        Add("atziri", "阿兹里", "Atziri", TermKind.Npc);
        Add("balbala", "巴尔巴拉", "Balbala", TermKind.Npc);
        Add("geonor", "杰诺尔", "Geonor", TermKind.Npc);
        Add("beira", "贝拉", "Beira", TermKind.Npc);
        Add("crowbell", "鸦钟", "Crowbell", TermKind.Npc);
        Add("draven", "德雷文", "Draven", TermKind.Npc);
        Add("asinia", "阿西尼亚", "Asinia", TermKind.Npc);
        Add("lachlann", "拉克兰", "Lachlann", TermKind.Npc);
        Add("kabala", "卡巴拉", "Kabala", TermKind.Npc);
        Add("olroth", "奥尔罗斯", "Olroth", TermKind.Npc);
        Add("avarius", "阿瓦里乌斯", "Avarius", TermKind.Npc);
        Add("casticus", "卡斯提库斯", "Casticus", TermKind.Npc);
        Add("orion", "奥莱恩", "Orion", TermKind.Npc);
        Add("yama", "阎魔", "Yama", TermKind.Npc);
        Add("hinekora", "希妮科拉", "Hinekora", TermKind.Npc);
        Add("hartlin", "哈特林", "Hartlin", TermKind.Npc);
        Add("candlemass", "烛祭魔", "Candlemass", TermKind.Npc);
        Add("mektul", "梅克图尔", "Mektul", TermKind.Npc);
        Add("ignagduk", "伊格纳格杜克", "Ignagduk", TermKind.Npc);
        Add("maven", "释界", "Maven", TermKind.Npc);
        Add("shaper", "塑界者", "Shaper", TermKind.Npc);
        Add("elder", "裂界者", "Elder", TermKind.Npc);
        Add("sirus", "希鲁斯", "Sirus", TermKind.Npc);
        Add("delilah", "黛丽拉", "Delilah", TermKind.Npc);
        Add("aoife", "艾菲", "Aoife", TermKind.Npc);
        Add("aiofe", "艾菲", "Aoife", TermKind.Npc);

        // ── NPC Phase Suffixes ──
        Add("afterironcount", "铁伯爵战后", "After Iron Count", TermKind.NpcPhase);
        Add("visitedact2", "第二章后", "Visited Act 2", TermKind.NpcPhase);
        Add("visitedact3", "第三章后", "Visited Act 3", TermKind.NpcPhase);
        Add("afterheal", "治愈后", "After Heal", TermKind.NpcPhase);
        Add("injured", "受伤", "Injured", TermKind.NpcPhase);
        Add("wounded", "受伤", "Wounded", TermKind.NpcPhase);
        Add("intro", "初遇", "Intro", TermKind.NpcPhase);
        Add("tutorial", "教学", "Tutorial", TermKind.NpcPhase);
        Add("weaponcache", "武器库", "Weapon Cache", TermKind.NpcPhase);
        Add("a4bossfight", "第四章首领战", "Act 4 Boss Fight", TermKind.NpcPhase);
        Add("humanform", "人形", "Human Form", TermKind.NpcPhase);
        Add("phase1", "第一阶段", "Phase 1", TermKind.NpcPhase);
        Add("phase2", "第二阶段", "Phase 2", TermKind.NpcPhase);
        Add("phase3", "第三阶段", "Phase 3", TermKind.NpcPhase);
        Add("phase4", "第四阶段", "Phase 4", TermKind.NpcPhase);

        // ── Scene & Interactive Objects ──
        Add("waypoint", "传送点", "Waypoint");
        Add("waypoints", "传送点", "Waypoints");
        Add("waystone", "引路石", "Waystone");
        Add("waystones", "引路石", "Waystones");
        Add("guildstash", "公会仓库", "Guild Stash");
        Add("affinitystashes", "亲和仓库", "Affinity Stashes");
        Add("stash", "仓库", "Stash");
        Add("stashes", "仓库", "Stashes");
        Add("healingwell", "治疗之井", "Healing Well");
        Add("checkpoint", "检查点", "Checkpoint");
        Add("checkpoints", "检查点", "Checkpoints");
        Add("salvagebench", "分解台", "Salvage Bench");
        Add("salvagingbench", "分解台", "Salvaging Bench");
        Add("reforgingbench", "重铸台", "Reforging Bench");
        Add("areatransition", "区域出口", "Area Transition");
        Add("transition", "区域出口", "Transition");
        Add("transitions", "区域出口", "Transitions");
        Add("townportal", "回城传送门", "Town Portal");
        Add("portal", "传送门", "Portal");
        Add("portals", "传送门", "Portals");
        Add("cultureshrines", "文化神龛", "Culture Shrines");
        Add("cultureshrine", "文化神龛", "Culture Shrine");
        Add("shrine", "神龛", "Shrine");
        Add("shrines", "神龛", "Shrines");
        Add("altar", "祭坛", "Altar");
        Add("altars", "祭坛", "Altars");
        Add("strongbox", "保险箱", "Strongbox");
        Add("strongboxes", "保险箱", "Strongboxes");
        Add("mossychest", "苔藓宝箱", "Mossy Chest");
        Add("chest", "宝箱", "Chest");
        Add("chests", "宝箱", "Chests");
        Add("cache", "藏匿箱", "Cache");
        Add("caches", "藏匿箱", "Caches");
        Add("casket", "宝匣", "Casket");
        Add("caskets", "宝匣", "Caskets");
        Add("coffer", "金库箱", "Coffer");
        Add("lockbox", "锁箱", "Lockbox");
        Add("barrel", "木桶", "Barrel");
        Add("barrels", "木桶", "Barrels");
        Add("crate", "木箱", "Crate");
        Add("crates", "木箱", "Crates");
        Add("basket", "篮筐", "Basket");
        Add("baskets", "篮筐", "Baskets");
        Add("wicker", "藤编", "Wicker");
        Add("urn", "瓮", "Urn");
        Add("urns", "瓮", "Urns");
        Add("vase", "花瓶", "Vase");
        Add("vases", "花瓶", "Vases");
        Add("boulder", "巨石", "Boulder");
        Add("boulders", "巨石", "Boulders");
        Add("sarcophagus", "石棺", "Sarcophagus");
        Add("corpse", "尸体", "Corpse");
        Add("corpses", "尸体", "Corpses");
        Add("switch", "机关", "Switch");
        Add("switches", "机关", "Switches");
        Add("lever", "机关", "Lever");
        Add("levers", "机关", "Levers");
        Add("door", "门", "Door");
        Add("doors", "门", "Doors");
        Add("gate", "大门", "Gate");
        Add("gates", "大门", "Gates");
        Add("quest", "任务物件", "Quest");
        Add("questobjects", "任务物件", "Quest Objects");
        Add("worlditem", "地面物品", "World Item");
        Add("well", "水井", "Well");
        Add("wells", "水井", "Wells");
        Add("noticeboard", "告示板", "Notice Board");
        Add("mapdevice", "地图仪", "Map Device");
        Add("maproom", "地图室", "Map Room");
        Add("bench", "工作台", "Bench");
        Add("pillar", "石柱", "Pillar");
        Add("pillars", "石柱", "Pillars");
        Add("statue", "雕像", "Statue");
        Add("statues", "雕像", "Statues");
        Add("monolith", "巨石碑", "Monolith");
        Add("monoliths", "巨石碑", "Monoliths");
        Add("obelisk", "方尖碑", "Obelisk");
        Add("obelisks", "方尖碑", "Obelisks");
        Add("totem", "图腾", "Totem");
        Add("totems", "图腾", "Totems");
        Add("turret", "炮塔", "Turret");
        Add("turrets", "炮塔", "Turrets");
        Add("trap", "陷阱", "Trap");
        Add("traps", "陷阱", "Traps");
        Add("beacon", "信标", "Beacon");
        Add("campfire", "篝火", "Campfire");
        Add("brazier", "火盆", "Brazier");
        Add("cairn", "石堆", "Cairn");
        Add("bridge", "桥梁", "Bridge");
        Add("stairs", "楼梯", "Stairs");
        Add("ladder", "梯子", "Ladder");
        Add("caravan", "商队", "Caravan");
        Add("cart", "马车", "Cart");
        Add("carts", "马车", "Carts");
        Add("boat", "小船", "Boat");
        Add("ship", "船只", "Ship");
        Add("cage", "牢笼", "Cage");
        Add("bell", "钟", "Bell");
        Add("mirror", "镜子", "Mirror");
        Add("seal", "封印", "Seal");
        Add("seals", "封印", "Seals");
        Add("forge", "锻造台", "Forge");
        Add("vault", "秘库", "Vault");
        Add("arena", "竞技场", "Arena");
        Add("arenaobjects", "竞技场物件", "Arena Objects");
        Add("landmark", "地标", "Landmark");
        Add("landmarks", "地标", "Landmarks");
        Add("objects", "物件", "Objects");
        Add("object", "物件", "Object");
        Add("generic", "通用", "Generic");
        Add("smashable", "可破坏", "Smashable");
        Add("moving", "移动", "Moving");
        Add("floating", "漂浮", "Floating");
        Add("spinning", "旋转", "Spinning");
        Add("glowing", "发光", "Glowing");
        Add("burning", "燃烧", "Burning");
        Add("frozen", "冰封", "Frozen");
        Add("broken", "破损", "Broken");
        Add("hidden", "隐藏", "Hidden");
        Add("secret", "秘密", "Secret");
        Add("locked", "上锁", "Locked");
        Add("opened", "已开启", "Opened");
        Add("closed", "关闭", "Closed");
        Add("room", "房间", "Room");
        Add("floor", "地板", "Floor");
        Add("wall", "墙壁", "Wall");
        Add("walls", "墙壁", "Walls");
        Add("tower", "高塔", "Tower");
        Add("towers", "高塔", "Towers");
        Add("hut", "小屋", "Hut");
        Add("camp", "营地", "Camp");
        Add("town", "城镇", "Town");
        Add("village", "村庄", "Village");
        Add("temple", "神殿", "Temple");
        Add("crypt", "地穴", "Crypt");
        Add("tomb", "古墓", "Tomb");
        Add("grave", "坟墓", "Grave");
        Add("prison", "监狱", "Prison");
        Add("mine", "矿井", "Mine");
        Add("cave", "洞窟", "Cave");
        Add("pit", "深坑", "Pit");
        Add("swamp", "沼泽", "Swamp");
        Add("bog", "泥沼", "Bog");
        Add("forest", "森林", "Forest");
        Add("woods", "林地", "Woods");
        Add("jungle", "丛林", "Jungle");
        Add("desert", "沙漠", "Desert");
        Add("ruins", "废墟", "Ruins");
        Add("ruin", "废墟", "Ruin");
        Add("island", "岛屿", "Island");
        Add("oasis", "绿洲", "Oasis");
        Add("volcano", "火山", "Volcano");
        Add("glacier", "冰川", "Glacier");
        Add("hideout", "藏身处", "Hideout");

        // ── League Mechanics & Endgame Systems ──
        Add("atlasbosses", "异界首领", "Atlas Bosses");
        Add("atlasexiles", "异界流放者", "Atlas Exiles");
        Add("atlas", "异界", "Atlas");
        Add("breach", "裂隙", "Breach");
        Add("ritual", "祭祀", "Ritual");
        Add("expedition", "先祖秘藏", "Expedition");
        Add("delirium", "惊悸迷雾", "Delirium");
        Add("abyss", "深渊", "Abyss");
        Add("abyssal", "深渊", "Abyssal");
        Add("blight", "枯疫", "Blight");
        Add("harvest", "庄园", "Harvest");
        Add("heist", "夺宝奇兵", "Heist");
        Add("incursion", "穿越", "Incursion");
        Add("beyond", "超越", "Beyond");
        Add("essence", "精华", "Essence");
        Add("delve", "矿坑", "Delve");
        Add("ultimatum", "致命贪婪", "Ultimatum");
        Add("sanctum", "圣所", "Sanctum");
        Add("azmeri", "阿兹梅里", "Azmeri");
        Add("affliction", "灾变", "Affliction");
        Add("ancestraltrial", "先祖试炼", "Ancestral Trial");
        Add("ascendancy", "升华", "Ascendancy");
        Add("bestiary", "魔物园", "Bestiary");
        Add("legion", "军团", "Legion");
        Add("betrayal", "辛迪加", "Betrayal");
        Add("hellscape", "天灾", "Hellscape");
        Add("metamorph", "灾变融合", "Metamorph");
        Add("synthesis", "虚空忆境", "Synthesis");
        Add("sentinel", "哨兵", "Sentinel");
        Add("kalguur", "卡古兰", "Kalguur");
        Add("crucible", "熔炉", "Crucible");
        Add("necropolis", "死灵地", "Necropolis");
        Add("settlers", "拓荒者", "Settlers");
        Add("dawnofthehunt", "狩猎黎明", "Dawn of the Hunt");

        // ── Classes & Attributes ──
        Add("characters", "玩家角色", "Characters");
        Add("character", "玩家角色", "Character");
        Add("player", "玩家", "Player");
        Add("dexint", "敏智系角色 (武僧/暗影)", "Dex/Int (Monk/Shadow)");
        Add("strdexint", "全属性角色 (贵族)", "Str/Dex/Int (Scion)");
        Add("strdex", "力敏系角色 (雇佣兵/决斗者)", "Str/Dex (Mercenary/Duelist)");
        Add("strint", "力智系角色 (德鲁伊/圣堂武僧)", "Str/Int (Druid/Templar)");
        Add("dex", "敏捷系角色 (游侠/女猎手)", "Dexterity (Ranger/Huntress)");
        Add("int", "智慧系角色 (女巫/魔巫)", "Intelligence (Witch/Sorceress)");
        Add("str", "力量系角色 (战士/野蛮人)", "Strength (Warrior/Marauder)");
        Add("ranger", "游侠", "Ranger");
        Add("huntress", "女猎手", "Huntress");
        Add("monk", "武僧", "Monk");
        Add("sorceress", "魔巫", "Sorceress");
        Add("witch", "女巫", "Witch");
        Add("warrior", "战士", "Warrior");
        Add("mercenary", "雇佣兵", "Mercenary");
        Add("druid", "德鲁伊", "Druid");
        Add("druidic", "德鲁伊", "Druidic");
        Add("shadow", "暗影刺客", "Shadow");
        Add("templar", "圣堂武僧", "Templar");
        Add("marauder", "野蛮人", "Marauder");
        Add("duelist", "决斗者", "Duelist");
        Add("warbringer", "战争使者", "Warbringer");
        Add("wildspeaker", "荒野低语者", "Wildspeaker");
        Add("deadeye", "锐眼", "Deadeye");
        Add("pathfinder", "追猎者", "Pathfinder");
        Add("invoker", "祈求者", "Invoker");
        Add("acolyte", "侍僧", "Acolyte");
        Add("infernalist", "狱火师", "Infernalist");
        Add("bloodmage", "血法师", "Blood Mage");
        Add("stormweaver", "风暴编织者", "Stormweaver");
        Add("chronomancer", "时空法师", "Chronomancer");
        Add("witchhunter", "猎巫人", "Witchhunter");
        Add("gemling", "宝石使", "Gemling");
        Add("titan", "泰坦", "Titan");

        // ── Biomes & Cultures ──
        Add("ezomyte", "艾佐麦特", "Ezomyte");
        Add("vaal", "瓦尔", "Vaal");
        Add("karui", "卡鲁", "Karui");
        Add("maraketh", "马拉克斯", "Maraketh");
        Add("farudin", "法里敦", "Faridun");
        Add("faridun", "法里敦", "Faridun");
        Add("keth", "凯斯", "Keth");
        Add("precursor", "先驱", "Precursor");
        Add("badlands", "荒原", "Badlands");
        Add("twilight", "暮光", "Twilight");
        Add("frostcult", "冰霜邪教", "Frost Cult");
        Add("bloodwood", "血木", "Bloodwood");
        Add("bloodfever", "血热", "Bloodfever");
        Add("carvertribe", "雕刻部族", "Carver Tribe");
        Add("ogham", "奥格姆", "Ogham");
        Add("clearfell", "皆伐", "Clearfell");
        Add("freythorn", "弗雷索恩", "Freythorn");
        Add("grelwood", "葛瑞尔林", "Grelwood");
        Add("deshar", "戴沙尔", "Deshar");
        Add("utzaal", "乌扎尔", "Utzaal");
        Add("aggorat", "阿戈拉特", "Aggorat");
        Add("ziggurat", "神塔", "Ziggurat");
        Add("oriath", "奥瑞亚", "Oriath");
        Add("wraeclast", "瓦尔克拉斯", "Wraeclast");
        Add("eternal", "永恒", "Eternal");
        Add("imperial", "帝国", "Imperial");
        Add("gothic", "哥特", "Gothic");
        Add("cenobite", "苦修士", "Cenobite");
        Add("anchorite", "隐修士", "Anchorite");
        Add("axis", "黑卫", "Blackguard");

        // ── Monster Archetypes & Bosses ──
        Add("boss", "首领", "Boss");
        Add("bosses", "首领", "Bosses");
        Add("miniboss", "小首领", "Miniboss");
        Add("arbiter", "仲裁者", "Arbiter");
        Add("divinity", "神性", "Divinity");
        Add("devourer", "吞噬兽", "Devourer");
        Add("miller", "磨坊主", "Miller");
        Add("hag", "女巫", "Hag");
        Add("hags", "女巫", "Hags");
        Add("count", "伯爵", "Count");
        Add("baron", "男爵", "Baron");
        Add("king", "国王", "King");
        Add("queen", "女王", "Queen");
        Add("lord", "领主", "Lord");
        Add("lady", "夫人", "Lady");
        Add("emperor", "皇帝", "Emperor");
        Add("captain", "船长", "Captain");
        Add("chieftain", "酋长", "Chieftain");
        Add("warden", "典狱长", "Warden");
        Add("guardian", "守护者", "Guardian");
        Add("sentinel", "哨卫", "Sentinel");
        Add("sentinels", "哨卫", "Sentinels");
        Add("champion", "精英", "Champion");
        Add("elite", "精英", "Elite");
        Add("skeleton", "骷髅", "Skeleton");
        Add("skeletons", "骷髅", "Skeletons");
        Add("skeletal", "骷髅", "Skeletal");
        Add("zombie", "僵尸", "Zombie");
        Add("zombies", "僵尸", "Zombies");
        Add("ghoul", "食尸鬼", "Ghoul");
        Add("ghouls", "食尸鬼", "Ghouls");
        Add("risen", "复生", "Risen");
        Add("undead", "不死", "Undead");
        Add("mummy", "木乃伊", "Mummy");
        Add("lich", "巫妖", "Lich");
        Add("banshee", "女妖", "Banshee");
        Add("wraith", "幽灵", "Wraith");
        Add("ghost", "幽灵", "Ghost");
        Add("spirit", "幽灵", "Spirit");
        Add("spirits", "幽灵", "Spirits");
        Add("apparition", "幻影", "Apparition");
        Add("phantom", "幻影", "Phantom");
        Add("spectral", "幽魂", "Spectral");
        Add("ethereal", "虚灵", "Ethereal");
        Add("vampire", "吸血鬼", "Vampire");
        Add("wolf", "狼", "Wolf");
        Add("wolves", "狼", "Wolves");
        Add("werewolf", "狼人", "Werewolf");
        Add("hound", "猎犬", "Hound");
        Add("hounds", "猎犬", "Hounds");
        Add("dog", "猎犬", "Dog");
        Add("hyena", "鬣狗", "Hyena");
        Add("bear", "熊", "Bear");
        Add("boar", "野猪", "Boar");
        Add("stag", "牡鹿", "Stag");
        Add("deer", "鹿", "Deer");
        Add("gorilla", "猩猩", "Gorilla");
        Add("ape", "巨猿", "Ape");
        Add("monkey", "猿猴", "Monkey");
        Add("elephant", "巨象", "Elephant");
        Add("rhino", "犀牛", "Rhino");
        Add("mastodon", "乳齿象", "Mastodon");
        Add("mammoth", "猛犸", "Mammoth");
        Add("lion", "雄狮", "Lion");
        Add("tiger", "猛虎", "Tiger");
        Add("panther", "黑豹", "Panther");
        Add("cat", "猫", "Cat");
        Add("rat", "鼠", "Rat");
        Add("rats", "鼠", "Rats");
        Add("bat", "蝙蝠", "Bat");
        Add("bats", "蝙蝠", "Bats");
        Add("bird", "飞禽", "Bird");
        Add("birds", "飞禽", "Birds");
        Add("crow", "乌鸦", "Crow");
        Add("raven", "渡鸦", "Raven");
        Add("vulture", "秃鹫", "Vulture");
        Add("harpy", "鹰身女妖", "Harpy");
        Add("gull", "海鸥", "Gull");
        Add("chicken", "鸡", "Chicken");
        Add("duck", "鸭", "Duck");
        Add("pigeon", "鸽子", "Pigeon");
        Add("turkey", "火鸡", "Turkey");
        Add("owl", "猫头鹰", "Owl");
        Add("hawk", "苍鹰", "Hawk");
        Add("eagle", "雄鹰", "Eagle");
        Add("rhoa", "恐喙鸟", "Rhoa");
        Add("spider", "蜘蛛", "Spider");
        Add("spiders", "蜘蛛", "Spiders");
        Add("arachnid", "蛛魔", "Arachnid");
        Add("scorpion", "蝎子", "Scorpion");
        Add("crab", "蟹", "Crab");
        Add("crabs", "蟹", "Crabs");
        Add("barnacle", "藤壶", "Barnacle");
        Add("starfish", "海星", "Starfish");
        Add("shark", "巨鲨", "Shark");
        Add("stingray", "鳐鱼", "Stingray");
        Add("fish", "鱼", "Fish");
        Add("clam", "巨蛤", "Clam");
        Add("siren", "海妖", "Siren");
        Add("snake", "毒蛇", "Snake");
        Add("serpent", "毒蛇", "Serpent");
        Add("viper", "毒蛇", "Viper");
        Add("cobra", "眼镜蛇", "Cobra");
        Add("lizard", "蜥蜴", "Lizard");
        Add("lizards", "蜥蜴", "Lizards");
        Add("basilisk", "石化蜥蜴", "Basilisk");
        Add("tortoise", "陆龟", "Tortoise");
        Add("turtle", "海龟", "Turtle");
        Add("crocodile", "鳄鱼", "Crocodile");
        Add("frog", "蛙", "Frog");
        Add("toad", "蟾蜍", "Toad");
        Add("beetle", "甲虫", "Beetle");
        Add("beetles", "甲虫", "Beetles");
        Add("scarab", "甲虫", "Scarab");
        Add("ant", "巨蚁", "Ant");
        Add("ants", "巨蚁", "Ants");
        Add("insect", "毒虫", "Insect");
        Add("wasp", "毒虫", "Wasp");
        Add("bee", "蜂", "Bee");
        Add("beehive", "蜂巢", "Beehive");
        Add("fly", "毒虫", "Fly");
        Add("flies", "毒虫", "Flies");
        Add("moth", "蛾", "Moth");
        Add("butterfly", "蝴蝶", "Butterfly");
        Add("larva", "幼虫", "Larva");
        Add("maggot", "蛆虫", "Maggot");
        Add("worm", "蠕虫", "Worm");
        Add("worms", "蠕虫", "Worms");
        Add("leech", "水蛭", "Leech");
        Add("parasitic", "寄生", "Parasitic");
        Add("parasite", "寄生虫", "Parasite");
        Add("swarm", "虫群", "Swarm");
        Add("hatchling", "幼体", "Hatchling");
        Add("spawn", "衍生物", "Spawn");
        Add("armadillo", "犰狳", "Armadillo");
        Add("hedgehog", "刺猬", "Hedgehog");
        Add("ferret", "雪貂", "Ferret");
        Add("lemur", "狐猴", "Lemur");
        Add("dragon", "巨龙", "Dragon");
        Add("wyvern", "双足飞龙", "Wyvern");
        Add("chimera", "奇美拉", "Chimera");
        Add("gargoyle", "石像鬼", "Gargoyle");
        Add("golem", "魔像", "Golem");
        Add("golems", "魔像", "Golems");
        Add("construct", "构装体", "Construct");
        Add("automaton", "机关人偶", "Automaton");
        Add("behemoth", "巨兽", "Behemoth");
        Add("colossus", "巨像", "Colossus");
        Add("goliath", "巨人", "Goliath");
        Add("giant", "巨型", "Giant");
        Add("beast", "野兽", "Beast");
        Add("beasts", "野兽", "Beasts");
        Add("demon", "恶魔", "Demon");
        Add("demons", "恶魔", "Demons");
        Add("fiend", "恶魔", "Fiend");
        Add("imp", "小恶魔", "Imp");
        Add("devil", "魔鬼", "Devil");
        Add("angel", "天使", "Angel");
        Add("elemental", "元素", "Elemental");
        Add("goblin", "地精", "Goblin");
        Add("goblins", "地精", "Goblins");
        Add("orc", "兽人", "Orc");
        Add("troll", "巨魔", "Troll");
        Add("ogre", "食人魔", "Ogre");
        Add("mutant", "变异体", "Mutant");
        Add("slime", "史莱姆", "Slime");
        Add("ooze", "软泥", "Ooze");
        Add("plant", "荆棘魔", "Plant");
        Add("bramble", "荆棘魔", "Bramble");
        Add("treant", "树人", "Treant");
        Add("sapling", "树苗", "Sapling");
        Add("fungus", "真菌", "Fungus");
        Add("mushroom", "蘑菇", "Mushroom");
        Add("spore", "孢子", "Spore");
        Add("vine", "藤蔓", "Vine");
        Add("root", "根须", "Root");
        Add("tree", "古树", "Tree");
        Add("seed", "魔种", "Seed");
        Add("flower", "花妖", "Flower");
        Add("thorn", "荆棘", "Thorn");
        Add("carrion", "食腐", "Carrion");

        // ── Humanoids / Roles / Combatants ──
        Add("bandit", "盗贼", "Bandit");
        Add("bandits", "盗贼", "Bandits");
        Add("pirate", "海盗", "Pirate");
        Add("pirates", "海盗", "Pirates");
        Add("cultist", "邪教徒", "Cultist");
        Add("cultists", "邪教徒", "Cultists");
        Add("cult", "邪教", "Cult");
        Add("necromancer", "死灵师", "Necromancer");
        Add("archer", "弓箭手", "Archer");
        Add("archers", "弓箭手", "Archers");
        Add("crossbow", "弩", "Crossbow");
        Add("sniper", "狙击手", "Sniper");
        Add("fighter", "战士", "Fighter");
        Add("soldier", "士兵", "Soldier");
        Add("soldiers", "士兵", "Soldiers");
        Add("knight", "骑士", "Knight");
        Add("knights", "骑士", "Knights");
        Add("paladin", "圣骑士", "Paladin");
        Add("guard", "守卫", "Guard");
        Add("guards", "守卫", "Guards");
        Add("brute", "蛮徒", "Brute");
        Add("berserker", "狂战士", "Berserker");
        Add("gladiator", "角斗士", "Gladiator");
        Add("shaman", "萨满", "Shaman");
        Add("mage", "法师", "Mage");
        Add("mages", "法师", "Mages");
        Add("sorcerer", "法师", "Sorcerer");
        Add("wizard", "巫师", "Wizard");
        Add("warlock", "术士", "Warlock");
        Add("priest", "牧师", "Priest");
        Add("priestess", "女祭司", "Priestess");
        Add("cleric", "牧师", "Cleric");
        Add("monks", "武僧", "Monks");
        Add("assassin", "刺客", "Assassin");
        Add("rogue", "盗贼", "Rogue");
        Add("exile", "流放者", "Exile");
        Add("exiles", "流放者", "Exiles");
        Add("miner", "矿工", "Miner");
        Add("miners", "矿工", "Miners");
        Add("drudge", "苦工", "Drudge");
        Add("civilian", "平民", "Civilian");
        Add("villager", "村民", "Villager");
        Add("merchant", "商人", "Merchant");
        Add("vendor", "商人", "Vendor");
        Add("trader", "商人", "Trader");
        Add("mentor", "导师", "Mentor");
        Add("blacksmith", "铁匠", "Blacksmith");
        Add("alchemist", "炼金师", "Alchemist");
        Add("scientist", "科学家", "Scientist");
        Add("hunter", "猎人", "Hunter");
        Add("tracker", "追踪者", "Tracker");
        Add("rider", "骑手", "Rider");
        Add("horsemen", "骑士", "Horsemen");
        Add("horseman", "骑士", "Horseman");
        Add("charger", "冲锋者", "Charger");
        Add("strider", "行者", "Strider");
        Add("crawler", "爬行者", "Crawler");
        Add("stalker", "潜行者", "Stalker");
        Add("slayer", "屠杀者", "Slayer");
        Add("reaper", "收割者", "Reaper");
        Add("carrier", "搬运者", "Carrier");
        Add("bather", "浴血者", "Bather");
        Add("bathers", "浴血者", "Bathers");
        Add("clan", "氏族", "Clan");
        Add("tribe", "部族", "Tribe");
        Add("drone", "工蜂", "Drone");
        Add("drones", "工蜂", "Drones");
        Add("mother", "母体", "Mother");
        Add("father", "父体", "Father");
        Add("wife", "妻子", "Wife");
        Add("son", "之子", "Son");
        Add("daughter", "之女", "Daughter");
        Add("male", "男性", "Male");
        Add("female", "女性", "Female");
        Add("man", "男子", "Man");
        Add("men", "人", "Men");
        Add("woman", "女子", "Woman");
        Add("npc", "NPC", "NPC");
        Add("monster", "怪物", "Monster");
        Add("monsters", "怪物", "Monsters");
        Add("creature", "生物", "Creature");
        Add("minion", "召唤物", "Minion");
        Add("minions", "召唤物", "Minions");
        Add("summon", "召唤物", "Summon");
        Add("companion", "伙伴", "Companion");
        Add("daemon", "魔灵", "Daemon");
        Add("god", "神祇", "God");
        Add("gods", "众神", "Gods");
        Add("anomalies", "异象", "Anomalies");
        Add("anomaly", "异象", "Anomaly");

        // ── Elements, Materials, Modifiers, Colors, Body Parts, Weapons ──
        Add("fire", "火焰", "Fire");
        Add("flame", "火焰", "Flame");
        Add("infernal", "狱火", "Infernal");
        Add("ember", "余烬", "Ember");
        Add("magma", "岩浆", "Magma");
        Add("lava", "熔岩", "Lava");
        Add("ash", "灰烬", "Ash");
        Add("ashen", "灰烬", "Ashen");
        Add("cold", "冰霜", "Cold");
        Add("frost", "冰霜", "Frost");
        Add("ice", "冰霜", "Ice");
        Add("glacial", "冰川", "Glacial");
        Add("snow", "冰雪", "Snow");
        Add("lightning", "闪电", "Lightning");
        Add("storm", "风暴", "Storm");
        Add("shock", "感电", "Shock");
        Add("electric", "雷电", "Electric");
        Add("thunder", "雷霆", "Thunder");
        Add("chaos", "混沌剧毒", "Chaos");
        Add("poison", "混沌剧毒", "Poison");
        Add("venom", "剧毒", "Venom");
        Add("toxic", "剧毒", "Toxic");
        Add("acid", "强酸", "Acid");
        Add("blood", "鲜血", "Blood");
        Add("gore", "血腥", "Gore");
        Add("crimson", "猩红", "Crimson");
        Add("bone", "骸骨", "Bone");
        Add("skull", "骷髅头", "Skull");
        Add("iron", "钢铁", "Iron");
        Add("steel", "钢铁", "Steel");
        Add("gold", "黄金", "Gold");
        Add("golden", "黄金", "Golden");
        Add("silver", "白银", "Silver");
        Add("copper", "青铜", "Copper");
        Add("bronze", "青铜", "Bronze");
        Add("crystal", "水晶", "Crystal");
        Add("shard", "碎片", "Shard");
        Add("stone", "岩石", "Stone");
        Add("rock", "岩石", "Rock");
        Add("earth", "大地", "Earth");
        Add("sand", "流沙", "Sand");
        Add("mud", "泥沼", "Mud");
        Add("water", "流水", "Water");
        Add("sea", "深海", "Sea");
        Add("ocean", "海洋", "Ocean");
        Add("wind", "狂风", "Wind");
        Add("solar", "烈日", "Solar");
        Add("sun", "烈日", "Sun");
        Add("lunar", "明月", "Lunar");
        Add("moon", "明月", "Moon");
        Add("star", "星辰", "Star");
        Add("void", "虚空", "Void");
        Add("dark", "暗黑", "Dark");
        Add("black", "黑", "Black");
        Add("white", "白", "White");
        Add("red", "赤红", "Red");
        Add("blue", "幽蓝", "Blue");
        Add("green", "翠绿", "Green");
        Add("yellow", "金黄", "Yellow");
        Add("purple", "暗紫", "Purple");
        Add("grey", "灰", "Grey");
        Add("gray", "灰", "Gray");
        Add("rotten", "腐化", "Rotten");
        Add("plague", "腐化", "Plague");
        Add("corrupted", "腐化", "Corrupted");
        Add("corruption", "腐化", "Corruption");
        Add("cleansed", "净化", "Cleansed");
        Add("cursed", "诅咒", "Cursed");
        Add("curse", "诅咒", "Curse");
        Add("blessed", "祝福", "Blessed");
        Add("sacred", "神圣", "Sacred");
        Add("holy", "神圣", "Holy");
        Add("royal", "皇家", "Royal");
        Add("ancient", "远古", "Ancient");
        Add("forsaken", "遗弃", "Forsaken");
        Add("fallen", "堕落", "Fallen");
        Add("lost", "失落", "Lost");
        Add("living", "活体", "Living");
        Add("dead", "亡者", "Dead");
        Add("executed", "处决", "Executed");
        Add("great", "巨型", "Great");
        Add("large", "巨型", "Large");
        Add("colossal", "巨型", "Colossal");
        Add("huge", "巨大", "Huge");
        Add("big", "大型", "Big");
        Add("small", "小型", "Small");
        Add("lesser", "小型", "Lesser");
        Add("mini", "迷你", "Mini");
        Add("heavy", "重型", "Heavy");
        Add("light", "轻型", "Light");
        Add("fast", "疾速", "Fast");
        Add("ugly", "丑陋", "Ugly");
        Add("etched", "蚀刻", "Etched");
        Add("bitter", "苦寒", "Bitter");
        Add("bane", "灾厄", "Bane");
        Add("guillotine", "断头台", "Guillotine");
        Add("gunpowder", "火药", "Gunpowder");
        Add("reactor", "反应堆", "Reactor");
        Add("genetics", "基因", "Genetics");
        Add("aura", "光环", "Aura");
        Add("normal", "普通", "Normal");
        Add("magic", "魔法", "Magic");
        Add("rare", "稀有", "Rare");
        Add("unique", "传奇", "Unique");

        // ── Weapons, Gear, Body Parts ──
        Add("weapon", "武器", "Weapon");
        Add("weapons", "武器", "Weapons");
        Add("armor", "护甲", "Armor");
        Add("armour", "护甲", "Armour");
        Add("shield", "盾牌", "Shield");
        Add("bow", "弓", "Bow");
        Add("staff", "法杖", "Staff");
        Add("wand", "魔杖", "Wand");
        Add("sword", "剑", "Sword");
        Add("axe", "斧", "Axe");
        Add("mace", "锤", "Mace");
        Add("flail", "连枷", "Flail");
        Add("dagger", "匕首", "Dagger");
        Add("spear", "长矛", "Spear");
        Add("hammer", "战锤", "Hammer");
        Add("club", "棍棒", "Club");
        Add("claw", "利爪", "Claw");
        Add("dualwield", "双持", "Dual Wield");
        Add("twohand", "双手", "Two-Hand");
        Add("onehand", "单手", "One-Hand");
        Add("unarmed", "空手", "Unarmed");
        Add("anchor", "船锚", "Anchor");
        Add("rune", "符文", "Rune");
        Add("orb", "通货球", "Orb");
        Add("flask", "药剂", "Flask");
        Add("gem", "宝石", "Gem");
        Add("ring", "戒指", "Ring");
        Add("amulet", "护身符", "Amulet");
        Add("mask", "面具", "Mask");
        Add("masks", "面具", "Masks");
        Add("crown", "王冠", "Crown");
        Add("helmet", "头盔", "Helmet");
        Add("head", "头颅", "Head");
        Add("eye", "之眼", "Eye");
        Add("jaw", "巨颚", "Jaw");
        Add("wing", "之翼", "Wing");
        Add("wings", "之翼", "Wings");
        Add("tentacle", "触手", "Tentacle");
        Add("tentacles", "触手", "Tentacles");
        Add("body", "躯体", "Body");
        Add("hand", "之手", "Hand");
        Add("heart", "之心", "Heart");
        Add("horn", "之角", "Horn");
        Add("tail", "之尾", "Tail");
        Add("fang", "毒牙", "Fang");
        Add("gut", "脏腑", "Gut");
        Add("egg", "蛋", "Egg");
        Add("eggs", "蛋", "Eggs");
        Add("nest", "巢穴", "Nest");
        Add("hive", "巢穴", "Hive");
        Add("item", "物品", "Item");
        Add("items", "物品", "Items");
        Add("equipment", "装备", "Equipment");
        Add("outfit", "外观", "Outfit");
        Add("outfits", "外观", "Outfits");
        Add("hairstyle", "发型", "Hairstyle");
        Add("hairstyles", "发型", "Hairstyles");
        Add("hairtsyles", "发型", "Hairstyles");
        Add("attachments", "挂件", "Attachments");
        Add("attachment", "挂件", "Attachment");
        Add("timelines", "动作时间线", "Action Timelines");
        Add("microtransactions", "商城特效", "Microtransactions");
        Add("microtransations", "商城特效", "Microtransactions");
        Add("unqiues", "传奇特效", "Unique Effects");
        Add("forms", "变身形态", "Forms");
        Add("form", "形态", "Form");
        Add("demonform", "恶魔形态", "Demon Form");
        Add("login", "登录界面", "Login");
        Add("mobile", "移动端", "Mobile");
        Add("base", "基础", "Base");
        Add("dash", "冲刺", "Dash");
        Add("ranged", "远程", "Ranged");
        Add("channelled", "引导", "Channelled");
        Add("blink", "闪现", "Blink");
        Add("blade", "利刃", "Blade");
        Add("dance", "舞", "Dance");
        Add("maul", "巨锤", "Maul");
        Add("additive", "叠加", "Additive");
        Add("movement", "移动", "Movement");
        Add("mount", "骑乘", "Mount");
        Add("crouching", "蹲伏", "Crouching");
        Add("upward", "向上", "Upward");
        Add("strike", "打击", "Strike");
        Add("leap", "跃击", "Leap");
        Add("slam", "猛击", "Slam");
        Add("spin", "旋风", "Spin");
        Add("throw", "投掷", "Throw");
        Add("nova", "新星", "Nova");
        Add("mortar", "迫击炮", "Mortar");
        Add("sweep", "横扫", "Sweep");
        Add("stance", "姿态", "Stance");
        Add("hexes", "诅咒", "Hexes");
        Add("gale", "狂风", "Gale");
        Add("palm", "掌击", "Palm");
        Add("evasive", "闪避", "Evasive");
        Add("stealing", "窃取", "Stealing");
        Add("double", "双重", "Double");
        Add("power", "蓄力", "Power");
        Add("charged", "充能", "Charged");
        Add("martial", "武术", "Martial");
        Add("artist", "大师", "Artist");
        Add("primalist", "原始使者", "Primalist");
        Add("oval", "椭圆", "Oval");
        Add("graphs", "动画图", "Graphs");
        Add("camerazoom", "镜头缩放", "Camera Zoom");
        Add("drawcircleradius", "范围圆环", "Circle Radius");
        Add("frostwall", "冰墙", "Frost Wall");
        Add("split", "分裂", "Split");
        Add("splited", "分裂", "Split");
        Add("empty", "空心", "Empty");
        Add("flat", "扁平", "Flat");
        Add("floppy", "弹跳", "Floppy");
        Add("roast", "炙烤", "Roast");
        Add("cane", "蔗", "Cane");
        Add("paradise", "天堂", "Paradise");
        Add("curl", "卷羽", "Curl");
        Add("crested", "冠", "Crested");
        Add("aracari", "簇舌巨嘴鸟", "Aracari");
        Add("four", "四", "Four");
        Add("blackstar", "黑星", "Black Star");
        Add("brequel", "裂隙", "Breach");

        return root;
    }

    private readonly record struct SegToken(string Raw, string? Zh, string? En, TermKind Kind);

    private static List<SegToken> SegmentSlug(string slug)
    {
        var result = new List<SegToken>();
        if (string.IsNullOrEmpty(slug)) return result;

        var trie = TermTrie.Value;
        // Split on delimiters first
        var rawPieces = slug.Split(['_', '-', ' '], StringSplitOptions.RemoveEmptyEntries);
        foreach (var rawPiece in rawPieces)
        {
            // Trim trailing pure numeric version ids like "01", "2", "95702" when preceded by letters
            var piece = TrimTrailingDigits(rawPiece);
            if (string.IsNullOrEmpty(piece)) continue;

            // Check if piece is pure digits
            if (piece.All(char.IsDigit))
                continue;

            var lower = piece.ToLowerInvariant();
            int n = lower.Length;

            // DP best segmentation: maximize score = sum(matchLen^2) - 4 * unmatchedChars
            var dpScore = new int[n + 1];
            var dpNext = new int[n + 1];
            var dpNode = new TrieNode?[n + 1];
            Array.Fill(dpScore, int.MinValue / 4);
            dpScore[n] = 0;

            for (int i = n - 1; i >= 0; i--)
            {
                // Option 1: skip char i as unmatched
                dpScore[i] = dpScore[i + 1] - 4;
                dpNext[i] = i + 1;
                dpNode[i] = null;

                // Option 2: match any trie word starting at i
                var cur = trie;
                for (int j = i; j < n; j++)
                {
                    if (!cur.Next.TryGetValue(lower[j], out cur)) break;
                    if (!cur.IsTerminal) continue;
                    int len = j - i + 1;
                    // Strongly prefer longer matches; small bonus for exact full-piece match
                    int weight = len * len + (len >= 4 ? 6 : 1);
                    if (cur.Kind == TermKind.Connector) weight = len * 2;
                    int cand = weight + dpScore[j + 1];
                    if (cand > dpScore[i])
                    {
                        dpScore[i] = cand;
                        dpNext[i] = j + 1;
                        dpNode[i] = cur;
                    }
                }
            }

            // Reconstruct tokens & verify coverage to prevent false short-word hits in unknown proper nouns
            var pieceTokens = new List<SegToken>();
            int matchedChars = 0;
            int realTermCount = 0;
            int maxTermLen = 0;
            int pos = 0;
            while (pos < n)
            {
                if (dpNode[pos] is { } node)
                {
                    int end = dpNext[pos];
                    int len = end - pos;
                    if (node.Kind != TermKind.Connector)
                    {
                        matchedChars += len;
                        realTermCount++;
                        if (len > maxTermLen) maxTermLen = len;
                    }
                    pieceTokens.Add(new SegToken(piece[pos..end], node.Zh, node.En, node.Kind));
                    pos = end;
                }
                else
                {
                    int start = pos;
                    while (pos < n && dpNode[pos] == null) pos++;
                    pieceTokens.Add(new SegToken(piece[start..pos], null, null, TermKind.Normal));
                }
            }

            // Reject weak accidental 2-3 char fragment matches (e.g. "ash" inside "dash")
            // and interior short NPC hits inside longer words (e.g. "ange" inside "ranged").
            bool hasShortNpcWithUnmatched = matchedChars < n
                && pieceTokens.Any(t => t.Kind == TermKind.Npc && t.Raw.Length <= 4);
            bool acceptPiece = realTermCount > 0 && !hasShortNpcWithUnmatched && (
                matchedChars == n ||
                (maxTermLen >= 4 && matchedChars * 10 >= n * 5));

            if (acceptPiece)
            {
                result.AddRange(pieceTokens);
            }
            else
            {
                // Keep as untranslated token (splitting PascalCase if applicable)
                foreach (var w in SplitPascalCase(piece))
                    result.Add(new SegToken(w, null, null, TermKind.Normal));
            }
        }

        return result;
    }

    private static string TrimTrailingDigits(string s)
    {
        int end = s.Length;
        while (end > 0 && char.IsDigit(s[end - 1])) end--;
        // Keep trailing digit if it's part of a meaningful token like Act1 / Act2 / Phase1 / Phase2
        if (end > 0 && end < s.Length)
        {
            var prefix = s[..end];
            if (prefix.EndsWith("act", StringComparison.OrdinalIgnoreCase)
                || prefix.EndsWith("phase", StringComparison.OrdinalIgnoreCase)
                || prefix.EndsWith("part", StringComparison.OrdinalIgnoreCase)
                || prefix.Equals("t", StringComparison.OrdinalIgnoreCase))
                return s;
            return prefix;
        }
        return s;
    }

    private static List<string> SplitPascalCase(string raw)
    {
        var words = new List<string>();
        if (string.IsNullOrEmpty(raw)) return words;

        int start = 0;
        for (int i = 1; i < raw.Length; i++)
        {
            bool prevLower = char.IsLower(raw[i - 1]);
            bool curUpper = char.IsUpper(raw[i]);
            bool prevUpper = char.IsUpper(raw[i - 1]);
            bool nextLower = i + 1 < raw.Length && char.IsLower(raw[i + 1]);
            bool digitBoundary = char.IsDigit(raw[i]) != char.IsDigit(raw[i - 1]);

            if ((prevLower && curUpper) || (prevUpper && curUpper && nextLower) || digitBoundary)
            {
                words.Add(raw[start..i]);
                start = i;
            }
        }
        words.Add(raw[start..]);
        return words;
    }

    private static string SplitIdentifierToEnglish(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        var clean = StripAtSuffix(raw);
        bool hasUpper = clean.Any(char.IsUpper);

        if (hasUpper)
        {
            var outWords = new List<string>();
            foreach (var part in clean.Split(['_', '-', ' '], StringSplitOptions.RemoveEmptyEntries))
            {
                var trimmed = TrimTrailingDigits(part);
                if (string.IsNullOrEmpty(trimmed) || trimmed.All(char.IsDigit)) continue;
                var lower = trimmed.ToLowerInvariant();
                if (IsNoiseWord(lower) && outWords.Count > 0) continue;
                foreach (var w in SplitPascalCase(trimmed))
                {
                    if (IsNoiseWord(w.ToLowerInvariant()) && outWords.Count > 0) continue;
                    outWords.Add(Capitalize(w));
                }
            }
            return outWords.Count > 0 ? string.Join(" ", outWords) : clean;
        }

        // All-lowercase GGPK slug: use Trie segmentation for readable English words
        var tokens = SegmentSlug(clean);
        var words = new List<string>();
        foreach (var tok in tokens)
        {
            if (tok.Kind == TermKind.Noise) continue;
            var en = !string.IsNullOrEmpty(tok.En) ? tok.En : Capitalize(tok.Raw);
            if (!string.IsNullOrEmpty(en)) words.Add(en);
        }
        return words.Count > 0 ? string.Join(" ", words) : Capitalize(clean);
    }

    private static bool IsNoiseWord(string lower)
        => lower is "animate" or "animated" or "client" or "standalone" or "default" or "nointeract" or "v01" or "v02";

    private static string Capitalize(string s)
        => string.IsNullOrEmpty(s) ? s : (s.Length == 1 ? s.ToUpperInvariant() : char.ToUpperInvariant(s[0]) + s[1..]);

    private static string StripAtSuffix(string s)
    {
        var at = s.IndexOf('@');
        return at >= 0 ? s[..at] : s;
    }

    private static string TranslateTokenized(string slug, bool zh, out bool hasChineseMatch)
    {
        hasChineseMatch = false;
        if (string.IsNullOrEmpty(slug)) return "";

        var clean = StripAtSuffix(slug);
        if (ExactEntityNames.TryGetValue(clean, out var exact))
        {
            hasChineseMatch = true;
            return zh ? exact.Zh : exact.En;
        }

        if (!zh)
            return SplitIdentifierToEnglish(clean);

        var tokens = SegmentSlug(clean);
        var mainParts = new List<string>();
        var phaseParts = new List<string>();
        bool sawNpc = false;

        foreach (var tok in tokens)
        {
            if (tok.Kind is TermKind.Noise or TermKind.Connector) continue;
            if (string.IsNullOrEmpty(tok.Zh)) continue;

            hasChineseMatch = true;
            if (tok.Kind == TermKind.Npc) sawNpc = true;

            if (tok.Kind == TermKind.NpcPhase && sawNpc)
            {
                if (phaseParts.Count == 0 || phaseParts[^1] != tok.Zh)
                    phaseParts.Add(tok.Zh);
            }
            else
            {
                if (mainParts.Count == 0 || mainParts[^1] != tok.Zh)
                    mainParts.Add(tok.Zh);
            }
        }

        if (!hasChineseMatch) return clean;

        var main = string.Concat(mainParts);
        if (phaseParts.Count > 0)
            return $"{main} ({string.Join("·", phaseParts)})";
        return main;
    }

    public static string EntityDisplayName(string metadata, Poe2Live.EntityCategory category, bool zh)
    {
        if (string.IsNullOrWhiteSpace(metadata))
            return CategoryName(category, zh);

        var slash = metadata.LastIndexOf('/');
        var shortName = StripAtSuffix(slash >= 0 ? metadata[(slash + 1)..] : metadata);
        if (string.IsNullOrEmpty(shortName))
            return CategoryName(category, zh);

        if (!zh)
        {
            if (ExactEntityNames.TryGetValue(shortName, out var ex))
                return ex.En;
            return SplitIdentifierToEnglish(shortName);
        }

        var translated = TranslateTokenized(shortName, zh: true, out var matched);
        if (matched && !string.IsNullOrWhiteSpace(translated))
            return translated;

        // Try parent folder context if leaf was opaque (e.g. Metadata/Monsters/Skeletons/VarA)
        var segments = metadata.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (int i = segments.Length - 2; i >= 2; i--)
        {
            var parentTr = TranslateTokenized(segments[i], zh: true, out var parentMatched);
            if (parentMatched && !string.IsNullOrWhiteSpace(parentTr))
                return $"{parentTr} · {shortName}";
        }

        return $"{CategoryName(category, true)} · {shortName}";
    }

    public static string EntityDisplayName(string metadata, string category, bool zh)
    {
        if (Enum.TryParse<Poe2Live.EntityCategory>(category, ignoreCase: true, out var cat))
            return EntityDisplayName(metadata, cat, zh);
        return DatabaseEntryName(metadata, zh);
    }

    public static string DatabaseEntryName(string metadata, bool zh)
    {
        if (string.IsNullOrWhiteSpace(metadata)) return "";
        var segments = metadata.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2) return metadata;

        var rawCat = segments[1];
        if (segments.Length == 2)
            return DbCategoryName(rawCat, zh);

        string? contextLabel = null;
        int contentStart = 2;
        if (ContextSegments.TryGetValue(segments[2], out var ctxHit))
        {
            contextLabel = zh ? ctxHit.Zh : ctxHit.En;
            contentStart = 3;
        }

        // Only context segment present (e.g. Metadata/npc/four_act1)
        if (contentStart >= segments.Length)
        {
            var catLabel = DbCategoryName(rawCat, zh);
            return contextLabel != null ? $"{contextLabel} · {catLabel}" : catLabel;
        }

        var leaf = StripAtSuffix(segments[^1]);
        var leafLabel = TranslateTokenized(leaf, zh, out var leafMatched);
        if (!zh) leafMatched = !string.IsNullOrWhiteSpace(leafLabel);

        // If leaf is a generic subfolder/asset name or failed to translate, pull meaningful parent context
        string? parentLabel = null;
        if (segments.Length - 1 > contentStart && (GenericSubfolderNames.Contains(leaf) || !leafMatched))
        {
            for (int i = segments.Length - 2; i >= contentStart; i--)
            {
                var seg = segments[i];
                if (ContextSegments.TryGetValue(seg, out var midCtx))
                {
                    contextLabel ??= zh ? midCtx.Zh : midCtx.En;
                    continue;
                }
                if (GenericSubfolderNames.Contains(seg)) continue;

                var pText = TranslateTokenized(seg, zh, out var pMatched);
                if (!zh || pMatched)
                {
                    parentLabel = pText;
                    break;
                }
            }
        }

        var parts = new List<string>(3);
        if (!string.IsNullOrEmpty(contextLabel))
            parts.Add(contextLabel);

        if (!string.IsNullOrEmpty(parentLabel) && !string.Equals(parentLabel, leafLabel, StringComparison.OrdinalIgnoreCase))
            parts.Add(parentLabel);

        if (zh)
        {
            if (leafMatched && !string.IsNullOrWhiteSpace(leafLabel))
                parts.Add(leafLabel);
            else if (parts.Count > 0)
                parts.Add(leaf);
            else
                return $"{DbCategoryName(rawCat, true)} · {leaf}";
        }
        else
        {
            parts.Add(string.IsNullOrWhiteSpace(leafLabel) ? leaf : leafLabel);
        }

        return string.Join(" · ", parts);
    }

    // ── PoE2 Landmark Display Names ──

    private static readonly (string Pattern, string Zh)[] LandmarkPhrases =
    [
        // Longer phrases first (matched case-insensitively with word boundaries)
        ("The King in the Mists", "迷雾之王"),
        ("Cemetery of the Eternals", "永恒墓园"),
        ("Mausoleum of the Praetor", "执政官陵墓"),
        ("Tomb of the Consort", "妃子之墓"),
        ("Beira of the Rotten", "腐烂贝拉"),
        ("Ignagduk, The Bog Witch", "沼泽女巫伊格纳格杜克"),
        ("Mektul, The Forgemaster", "锻造大师梅克图尔"),
        ("Prison of the Disgraced", "耻辱之狱"),
        ("Sisters of Garukhan", "加鲁汗姐妹"),
        ("The Moving Bramble", "移动荆棘"),
        ("The Ardura Caravan", "阿杜拉商队"),
        ("The Spires of Deshar", "戴沙尔尖塔"),
        ("Valley of the Titans", "泰坦之谷"),
        ("The Matlan Waterways", "马特兰水道"),
        ("The Temple of Chaos", "混沌神殿"),
        ("Ziggurat Encampment", "神塔营地"),
        ("The Black Chambers", "黑曜秘室"),
        ("Clearfell Encampment", "皆伐营地"),
        ("The Manor Ramparts", "庄园城墙"),
        ("Executioner's Block", "刽子手刑台"),
        ("Dreadnought Vanguard", "无畏号先锋"),
        ("Jiquani's Sanctum", "吉夸尼圣殿"),
        ("The Halani Gates", "哈拉尼之门"),
        ("Traitor's Passage", "叛徒通道"),
        ("The Drowned City", "沉没之城"),
        ("The Molten Vault", "熔火宝库"),
        ("The Venom Crypts", "剧毒地穴"),
        ("The Heart of Keth", "凯斯之心"),
        ("The Titan Grotto", "泰坦石窟"),
        ("The Grim Tangle", "缠绕幽暗"),
        ("The Corpse Tree", "尸树"),
        ("Throne of the Wolf", "狼王宝座"),
        ("Den of the Druid", "德鲁伊巢穴"),
        ("Fossilised Memorial", "化石纪念碑"),
        ("Elemental Offering", "元素献祭"),
        ("Lesser Jeweller's Orb", "低阶工匠石"),
        ("Lesser jewellers orb", "低阶工匠石"),
        ("Heart of the Tribe", "部族之心"),
        ("Hall of the dead", "亡者之厅"),
        ("Whakapanu Island", "瓦卡帕努岛"),
        ("Volcanic Warrens", "火山巢穴"),
        ("Singing Caverns", "吟唱洞窟"),
        ("Pools of Khatal", "卡塔尔之池"),
        ("The Galai Gates", "加莱之门"),
        ("Stones of serle", "塞尔之石"),
        ("Ogham Farmlands", "奥格姆农田"),
        ("Hunting Grounds", "狩猎场"),
        ("Mastodon Badlands", "乳齿象荒原"),
        ("Chimeral Wetlands", "奇美拉湿地"),
        ("Infested Barrens", "蔓延荒原"),
        ("Path of Mourning", "哀悼之路"),
        ("Forgotten Corpses", "被遗忘的尸体"),
        ("Forgotten Riches", "被遗忘的财富"),
        ("Embattled Trove", "激战宝藏"),
        ("Sacrificial Dagger", "祭祀匕首"),
        ("Corruption Altar", "腐化祭坛"),
        ("Salvaging Bench", "分解台"),
        ("Reforging Bench", "重铸台"),
        ("The Dreadnought", "无畏号"),
        ("The Grelwood", "葛瑞尔林"),
        ("The Red Vale", "赤谷"),
        ("The Lost City", "失落之城"),
        ("The Bone Pits", "骸骨之坑"),
        ("The Azak Bog", "阿扎克泥沼"),
        ("Oghams Manor", "奥格姆庄园"),
        ("Ogham Manor", "奥格姆庄园"),
        ("Ogham Village", "奥格姆村"),
        ("Buried Shrines", "埋葬神龛"),
        ("Crowbell Arena", "鸦钟竞技场"),
        ("Crowbell Start", "鸦钟起点"),
        ("Una's Lute", "乌娜的鲁特琴"),
        ("Renly's Tools", "伦利的工具"),
        ("Areagne's Hut", "阿瑞涅小屋"),
        ("Dryadic Ritual", "树精祭祀"),
        ("Jungle Ruins", "丛林废墟"),
        ("Apex of Filth", "污秽之巅"),
        ("Queen of Filth", "污秽女王"),
        ("Mawdun Quarry", "莫顿采石场"),
        ("Mawdun Mine", "莫顿矿井"),
        ("Ancient Seal", "远古封印"),
        ("Relic Altar", "圣物祭坛"),
        ("Looted Vault", "洗劫秘库"),
        ("Holten Estate", "霍尔顿庄园"),
        ("Holton Estate", "霍尔顿庄园"),
        ("Kriar Village", "克里亚村"),
        ("Ashen Forest", "灰烬之森"),
        ("Journey's end", "旅程终点"),
        ("Isle of Kin", "亲族之岛"),
        ("Kedge Bay", "凯奇湾"),
        ("Galai Gates", "加莱之门"),
        ("Mud Burrow", "泥沼陋居"),
        ("To Devourer", "通往吞噬兽"),
        ("Or Deadend", "或死路"),
        ("Ritual Site", "祭祀点"),
        ("Crop Circle", "麦田怪圈"),
        ("Stairs Down", "向下楼梯"),
        ("Stairs Up", "向上楼梯"),
        ("Boss stairs", "首领楼梯"),
        ("Orb of Alchemy", "点金石"),
        ("Lightning Res", "电抗"),
        ("Cold Res", "冰抗"),
        ("Fire Res", "火抗"),
        ("Max Life", "最大生命"),
        ("Spirit Gem", "精魂宝石"),
        ("Skill Gem", "技能宝石"),
        ("Support Gem", "辅助宝石"),
        ("Clearfell", "皆伐荒野"),
        ("Freythorn", "弗雷索恩"),
        ("Candlemass", "烛祭魔"),
        ("Crowbell", "鸦钟"),
        ("Gallows", "绞刑架"),
        ("Aggorat", "阿戈拉特"),
        ("Utzaal", "乌扎尔"),
        ("Deshar", "戴沙尔"),
        ("Asinia", "阿西尼亚"),
        ("Kabala", "卡巴拉"),
        ("Holten", "霍尔顿"),
        ("Blackwood", "焦黑林地"),
        ("Farmlands", "农田"),
        ("Keth", "凯斯"),
        ("Waypoint", "传送点"),
        ("Checkpoint", "检查点"),
        ("Transition", "区域出口"),
        ("Entrance", "入口"),
        ("Treasure", "宝藏"),
        ("Passive", "天赋点"),
        ("Spirit", "精魂"),
        ("Shrine", "神龛"),
        ("Altar", "祭坛"),
        ("Vault", "秘库"),
        ("Arena", "竞技场"),
        ("Bosses", "首领"),
        ("Boss", "首领"),
        ("Level", "等级"),
        ("Stairs", "楼梯"),
        ("Beacon", "信标"),
        ("Crystal", "水晶"),
        ("Lever", "机关"),
        ("Chest", "宝箱"),
        ("Chests", "宝箱"),
        ("Quest", "任务"),
        ("Flask", "药剂"),
        ("Flasks", "药剂"),
        ("Currency", "通货"),
        ("Rewards", "奖励"),
        ("Reward", "奖励"),
        ("Rares", "稀有怪"),
        ("Rare", "稀有"),
        ("Forge", "锻造台"),
        ("Seal", "封印"),
        ("Town", "城镇"),
        ("Exit", "出口"),
        ("Loot", "战利品"),
        ("Bell", "钟"),
        ("Shark", "巨鲨"),
        ("Siren", "海妖"),
        ("Goblin", "地精"),
        ("Rhoa", "恐喙鸟"),
        ("Crab", "蟹"),
        ("Boat", "船"),
    ];

    private static readonly (Regex Regex, string Zh)[] LandmarkRegexes =
        LandmarkPhrases
            .Select(p => (new Regex($@"(?<![A-Za-z]){Regex.Escape(p.Pattern)}(?![A-Za-z])", RegexOptions.IgnoreCase | RegexOptions.Compiled), p.Zh))
            .ToArray();

    public static string LandmarkDisplayName(string name, bool zh)
    {
        if (!zh || string.IsNullOrWhiteSpace(name)) return name?.Trim() ?? "";
        var text = name.Trim();
        foreach (var (rx, zhText) in LandmarkRegexes)
            text = rx.Replace(text, zhText);
        return text;
    }

    public static bool ContainsCjk(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (var ch in text)
            if (ch >= 0x4E00 && ch <= 0x9FFF) return true;
        return false;
    }

    /// <summary>
    /// Estimate display width in pixels for mixed ASCII + CJK text so Direct2D panels
    /// and segmented HUD text never clip or overlap when rendering Chinese characters.
    /// </summary>
    public static float EstimateTextWidth(string text, float fontSize)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        float w = 0f;
        foreach (var ch in text)
            w += ch >= 0x2E80 ? fontSize * 1.04f : fontSize * 0.58f;
        return w;
    }
}
