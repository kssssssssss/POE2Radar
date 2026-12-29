namespace POE2Radar.Core.Domain;

/// <summary>
/// Data-driven tactical profile for a PoE2 campaign or endgame Boss.
/// Encodes spacing, orbital strafing, hazard dodge margin, add priority, and elemental resistance threats.
/// </summary>
public sealed record BossTacticalProfile(
    string Id,
    string Name,
    string NameZh,
    int Act,
    string[] Patterns,
    float PreferredMinRange,
    float PreferredMaxRange,
    float KiteHpPct,
    float HazardMarginBonus,
    bool OrbitStrafe,
    bool PrioritizeAdds,
    int OrbitIntervalMs,
    string PrimaryElement,      // Physical | Cold | Fire | Lightning | Chaos
    string TacticalNoteZh,
    string GearTipZh);

/// <summary>
/// Structured telemetry and root-cause diagnosis produced after a Boss or pack encounter.
/// </summary>
public sealed record CombatEncounterReport(
    DateTime TimestampUtc,
    string AreaCode,
    string TargetName,
    string BossProfileId,
    string BossNameZh,
    double DurationSec,
    double StartBossHpPct,
    double EndBossHpPct,
    double BossHpPerSec,
    double MinPlayerHpPct,
    int BurstHitsTaken,
    int HazardsDodged,
    int KitesPerformed,
    int OrbitMoves,
    int TotalSwings,
    int BasicFallbackSwings,
    bool PlayerDied,
    bool TargetDefeated,
    string OutcomeReason,
    string[] DiagnosisZh,
    string[] GearRecommendationsZh);

/// <summary>
/// Central registry of PoE2 Act 1-6 campaign Boss tactical profiles.
/// Adding a new Boss only requires adding one typed entry here — no scattered script conditionals.
/// </summary>
public static class BossStrategyRegistry
{
    public static readonly BossTacticalProfile GenericBoss = new(
        Id: "generic_boss",
        Name: "Campaign Boss",
        NameZh: "剧情首领（通用高危策略）",
        Act: 0,
        Patterns: [],
        PreferredMinRange: 16f,
        PreferredMaxRange: 48f,
        KiteHpPct: 45f,
        HazardMarginBonus: 4.0f,
        OrbitStrafe: true,
        PrioritizeAdds: false,
        OrbitIntervalMs: 2400,
        PrimaryElement: "Physical",
        TacticalNoteZh: "远程保持满射程输出，检测首领冲锋与地面预警立即翻滚脱开。",
        GearTipZh: "检查主手武器秒伤、生命值与当前章节抗性。");

    public static readonly IReadOnlyList<BossTacticalProfile> Profiles =
    [
        // ── Act 1 ──
        new("a1_miller", "The Bloated Miller", "浮肿米勒", 1,
            ["Miller", "BloatedMiller", "SwollenMiller", "米勒", "磨坊主"],
            PreferredMinRange: 22f, PreferredMaxRange: 40f, KiteHpPct: 52f, HazardMarginBonus: 5.0f,
            OrbitStrafe: true, PrioritizeAdds: true, OrbitIntervalMs: 3400, PrimaryElement: "Physical",
            TacticalNoteZh: "优先清理附近小怪（避免 5 只 LumberingDrownedMiller 杂兵围攻消耗药剂），远程保持 22-40 格高角速度紧凑环绕风筝，米勒冲锋与重锤预警立即垂直翻滚避开，绝不近身站桩。",
            GearTipZh: "确保装备了开局主武器和生命药剂，优先提升移速方便拉扯。"),

        new("a1_beira", "Beira of the Rotten Pack", "腐烂贝伊拉", 1,
            ["UrchinHagBoss", "Beira", "HagWitch", "Rotten", "貝伊拉", "贝伊拉", "貝拉"],
            PreferredMinRange: 20f, PreferredMaxRange: 52f, KiteHpPct: 50f, HazardMarginBonus: 6.0f,
            OrbitStrafe: true, PrioritizeAdds: true, OrbitIntervalMs: 2200, PrimaryElement: "Cold",
            TacticalNoteZh: "高危地面冰爆与尸爆！保持满射程远程距离，加大地面预警躲避余量并优先清狼群防包围。",
            GearTipZh: "强烈建议佩戴冰霜抗性戒指/装备（击杀奖励+10%冰抗）并提升移速。"),

        new("a1_devourer", "The Devourer", "吞噬兽", 1,
            ["Devourer", "吞噬獸", "吞噬兽"],
            PreferredMinRange: 18f, PreferredMaxRange: 50f, KiteHpPct: 48f, HazardMarginBonus: 5.0f,
            OrbitStrafe: true, PrioritizeAdds: true, OrbitIntervalMs: 2200, PrimaryElement: "Chaos",
            TacticalNoteZh: "躲避钻地突袭与喷毒地面，保持远距离持续侧移。",
            GearTipZh: "补足最大生命与移动速度，优先用连招技能快速压血。"),

        new("a1_brambleghast", "Brambleghast", "移动荆棘", 1,
            ["Bramble", "PlantBoss", "荊棘", "荆棘"],
            PreferredMinRange: 18f, PreferredMaxRange: 42f, KiteHpPct: 45f, HazardMarginBonus: 5.0f,
            OrbitStrafe: true, PrioritizeAdds: true, OrbitIntervalMs: 1700, PrimaryElement: "Chaos",
            TacticalNoteZh: "避开地面荆棘与毒云扩散，绕圈风筝输出。",
            GearTipZh: "补充武器点伤与生命恢复药剂。"),

        new("a1_rust_king", "The Rust King", "锈蚀之王", 1,
            ["RustKing", "Rust King", "鏽蝕之王", "锈蚀之王"],
            PreferredMinRange: 18f, PreferredMaxRange: 44f, KiteHpPct: 48f, HazardMarginBonus: 5.0f,
            OrbitStrafe: true, PrioritizeAdds: false, OrbitIntervalMs: 1500, PrimaryElement: "Physical",
            TacticalNoteZh: "高频召唤飞剑与无限骸骨小兵，切忌追小怪拖延战线，应集中火力打 Boss 本体并绕圈规避剑雨齐射。",
            GearTipZh: "提升单体与群体清怪伤害、补充护甲/闪避。"),

        new("a1_draven_asinia", "Draven, the Eternal Praetor", "永恒政务官·德雷文", 1,
            ["Draven", "HusbandMonster", "Praetor", "德雷文", "執政官", "政務官"],
            PreferredMinRange: 22f, PreferredMaxRange: 44f, KiteHpPct: 52f, HazardMarginBonus: 7.5f,
            OrbitStrafe: true, PrioritizeAdds: false, OrbitIntervalMs: 1100, PrimaryElement: "Fire",
            TacticalNoteZh: "训练场学习最优：45%火抗/0%冰混沌抗；保持22-44格中远距高频侧移（1100ms），踏地直线绿焰与180度扇形垂直侧滚，幻影延迟大法阵立刻远离。",
            GearTipZh: "建议红玉戒指/火抗护符 + 移速鞋 + 高生命装。"),

        new("a1_asinia", "Asinia, the Praetor's Consort", "政务官之妻·阿西尼亚", 1,
            ["Asinia", "WifeMonster", "Consort", "阿西尼亞", "阿西尼亚"],
            PreferredMinRange: 26f, PreferredMaxRange: 46f, KiteHpPct: 52f, HazardMarginBonus: 9.0f,
            OrbitStrafe: true, PrioritizeAdds: true, OrbitIntervalMs: 2400, PrimaryElement: "Fire",
            TacticalNoteZh: "训练场学习最优：45%冰抗/0%火抗；保持26-46格宽距避开化烟瞬移旋斩与三重延迟法阵，骨牢出现立即优先破壁逃生。",
            GearTipZh: "建议烈焰之墙/火系与混沌输出 + 红玉护符 + 高生命。"),

        new("a1_lachlann", "Lachlann of Endless Lament", "无尽哀伤·拉克兰", 1,
            ["Lachlann", "BitterGuy", "GraveyardBoss", "拉克蘭", "拉克兰"],
            PreferredMinRange: 32f, PreferredMaxRange: 54f, KiteHpPct: 52f, HazardMarginBonus: 9.0f,
            OrbitStrafe: true, PrioritizeAdds: false, OrbitIntervalMs: 950, PrimaryElement: "Cold",
            TacticalNoteZh: "远程保持 32-54 格远离拉克兰脚下冰缓池，高频 950ms 利用整个大墓园绕干净地面侧移输出，绝不近身踩冰减速吃双砸。",
            GearTipZh: "必须堆高冰霜抗性（蓝玉戒指）与最大生命，防止冰缓叠高吃双砸秒杀。"),

        new("a1_crowbell", "The Crowbell", "悬铃巨鸦·鸦钟", 1,
            ["CrowBell", "Crowbell", "鴉鐘", "鸦钟", "懸鈴巨鴉", "悬铃巨鸦"],
            PreferredMinRange: 26f, PreferredMaxRange: 52f, KiteHpPct: 50f, HazardMarginBonus: 7.5f,
            OrbitStrafe: true, PrioritizeAdds: false, OrbitIntervalMs: 1100, PrimaryElement: "Physical",
            TacticalNoteZh: "多阶段三区追击首领！保持 26-52 格远程环绕风筝，躲避跳跃重砸与巨钟冲击波，首领转场后及时跟进下一区（击杀奖励+2永久天赋点）。",
            GearTipZh: "确保主力骷髅纵火者与狙击手全部满编并连辅助宝石，补齐护符与高生命/护盾装备。"),

        new("a1_king_in_mists", "The King in the Mists", "迷雾之王", 1,
            ["KingInTheMists", "King in the Mists", "MistKing", "VoodooKing", "FreythornBoss", "迷霧之王", "迷雾之王"],
            PreferredMinRange: 18f, PreferredMaxRange: 34f, KiteHpPct: 54f, HazardMarginBonus: 8.5f,
            OrbitStrafe: true, PrioritizeAdds: true, OrbitIntervalMs: 1600, PrimaryElement: "Chaos",
            TacticalNoteZh: "训练场学习最优（胜率50%->100%）：射程收紧至18-34格速清苦痛图腾与自爆蟾蜍，margin=8.5避开荆棘扇形与激活雕像紫雾；红圈停步紫圈移动。",
            GearTipZh: "推荐 Lv 11-13，优先高生命/护盾与+召唤技能等级权杖，首次击杀拿永久+30精魂。"),

        new("a1_executioner", "The Executioner", "刽子手", 1,
            ["Executioner", "VillageBoss", "Guillotine", "劊子手", "刽子手"],
            PreferredMinRange: 18f, PreferredMaxRange: 32f, KiteHpPct: 58f, HazardMarginBonus: 7.5f,
            OrbitStrafe: true, PrioritizeAdds: true, OrbitIntervalMs: 750, PrimaryElement: "Fire",
            TacticalNoteZh: "实战黑盒最优：750ms高频垂直走位防断头台白圈与直线红光重砸零命中；45%火抗/0%冰电混沌抗，保持18-32格清小怪并风筝回药。",
            GearTipZh: "推荐 Lv 13-15，堆火焰抗性与生命/护甲，使用混沌DoT或冰缓技能克制。"),

        new("a1_geonor", "Count Geonor", "吉奥诺伯爵（狼王）", 1,
            ["Geonor", "WolfBoss", "Count", "IronCount", "PutridWolf", "BaronBossHumanForm", "BaronBossCorruptedWolfForm", "CountGeonor", "ManorBoss", "吉奧諾", "吉奥诺", "傑諾爾", "杰诺尔", "瘋狼", "疯狼"],
            PreferredMinRange: 24f, PreferredMaxRange: 42f, KiteHpPct: 65f, HazardMarginBonus: 8.5f,
            OrbitStrafe: true, PrioritizeAdds: true, OrbitIntervalMs: 1000, PrimaryElement: "Cold",
            TacticalNoteZh: "实战黑盒最优：开启优先清狼（消除-781HP小怪围杀并补血瓶），保持24-42格与1000ms高频侧移躲避冰剑/重刺/光束，狼雾阶段独立520ms绕圈并翻滚脱困，冰抗堆至55-75%防冰爆秒杀。",
            GearTipZh: "强烈建议 Lv 15-17、冰霜抗性 55-75%（蓝玉戒指+蓝玉护符+解冻护符）、最大生命 350+（先杀庄园 Candlemass 拿+20永久生命）、高阶生命药剂与火/混沌核心输出。"),

        // ── Act 2 ──
        new("a2_rathbreaker", "Rathbreaker", "撕裂者", 2,
            ["Rathbreaker", "RathbreakerBoss", "撕裂者", "斷誓者", "断誓者"],
            PreferredMinRange: 30f, PreferredMaxRange: 48f, KiteHpPct: 80f, HazardMarginBonus: 5.0f,
            OrbitStrafe: true, PrioritizeAdds: true, OrbitIntervalMs: 850, PrimaryElement: "Physical",
            TacticalNoteZh: "纯物理重劈/跳砸+流血+鬣狗群：严禁靠近上方/东侧不可通行高台标枪手区（齐射秒杀），保持30-48格远离跳砸与流血并在场地中下部绕圈防脱战；优先让纵火者+烈焰之墙清掉地面小鬣狗。",
            GearTipZh: "确保武器 DPS 达标、堆高生命/护盾与护甲，并携带高回生命药剂。"),

        new("a2_rudja", "Rudja, the Dread Engineer", "恐惧工程师·鲁贾", 2,
            ["Rudja", "魯賈", "鲁贾"],
            PreferredMinRange: 22f, PreferredMaxRange: 44f, KiteHpPct: 52f, HazardMarginBonus: 7.0f,
            OrbitStrafe: true, PrioritizeAdds: false, OrbitIntervalMs: 1300, PrimaryElement: "Fire",
            TacticalNoteZh: "极高火焰自爆与手雷预警，保持 22+ 远程并第一时间翻滚离开地面红圈。",
            GearTipZh: "必须补充火焰抗性（红玉戒指）与高移速鞋。"),

        new("a2_balbala", "Balbala, the Traitor", "叛徒巴尔巴拉", 2,
            ["Balbala", "巴爾巴拉", "巴尔巴拉"],
            PreferredMinRange: 16f, PreferredMaxRange: 40f, KiteHpPct: 50f, HazardMarginBonus: 5.5f,
            OrbitStrafe: true, PrioritizeAdds: false, OrbitIntervalMs: 1400, PrimaryElement: "Chaos",
            TacticalNoteZh: "毒雾阶段规避边缘毒气并寻找隐身位置，高机动环绕躲飞刀。",
            GearTipZh: "提升最大生命、生命药剂回复量与移速。"),

        new("a2_azarian", "Azarian, the Forsaken Son", "被遗弃之子·阿扎里安", 2,
            ["Azarian", "ForsakenSon", "阿扎里安", "被遺棄之子"],
            PreferredMinRange: 20f, PreferredMaxRange: 36f, KiteHpPct: 68f, HazardMarginBonus: 7.5f,
            OrbitStrafe: true, PrioritizeAdds: false, OrbitIntervalMs: 750, PrimaryElement: "Fire",
            TacticalNoteZh: "四座香炉围成 100x100 方形火圈场地（ForsakenSonCenser 为不可攻击物件）：严禁贴近四角/东墙直线退行至 45-54 格（会被火浪/榴弹 340+ 秒杀），保持 20-36 格高频 750ms 切向绕圈，躲避 FireGrenade 与地面火浪。",
            GearTipZh: "建议火焰抗性 >= 50%（红玉戒指/火抗腰带）、最大生命 400+，并优先避开 Boss 正南/正北直线。"),

        new("a2_bone_pits_boss", "Ekbab & Iktab (Bone Pits)", "埃克巴勃与伊克塔（骨坑双首领）", 2,
            ["MastodonBoss", "BoneCultist_NecromancerBoss", "Ekbab", "Iktab", "埃克巴布", "埃克巴勃", "伊克塔"],
            PreferredMinRange: 22f, PreferredMaxRange: 36f, KiteHpPct: 60f, HazardMarginBonus: 5.5f,
            OrbitStrafe: true, PrioritizeAdds: false, OrbitIntervalMs: 950, PrimaryElement: "Physical",
            TacticalNoteZh: "Blackrib Pit 双首领战：保持 22-36 格高频 950ms 绕圈并优先维持烈焰之墙触发怒灵输出，规避乳齿象冲锋、死灵师法球及陨石雷暴。",
            GearTipZh: "优先提升最大生命、护甲/闪避与召唤技能等级。"),

        new("a2_zalmarath", "Zalmarath, the Colossus", "巨像·扎尔马拉特", 2,
            ["TitanBoss", "Zalmarath", "Colossus", "扎爾馬拉特", "扎尔马拉特"],
            PreferredMinRange: 18f, PreferredMaxRange: 36f, KiteHpPct: 60f, HazardMarginBonus: 5.5f,
            OrbitStrafe: true, PrioritizeAdds: false, OrbitIntervalMs: 950, PrimaryElement: "Physical",
            TacticalNoteZh: "Dais of Reckoning 半圆形高台巨像战（34800 HP）：保持 18-36 格高频 950ms 横移规避巨剑砸击、TitanBossFlameWalk 与 TitanBossFissureLineEnd，顺带清理 140 HP 火焰浮灵。",
            GearTipZh: "提升最大生命、护甲/闪避与召唤技能等级。"),

        new("a2_halani_jamanra", "Jamanra, the Risen King", "复活之王·贾曼拉（哈拉尼关口）", 2,
            ["PerennialKingHumanBoss"],
            PreferredMinRange: 22f, PreferredMaxRange: 36f, KiteHpPct: 60f, HazardMarginBonus: 6.5f,
            OrbitStrafe: true, PrioritizeAdds: true, OrbitIntervalMs: 1100, PrimaryElement: "Lightning",
            TacticalNoteZh: "哈拉妮关口圆形狭小塔台（71x63格），保持 22-36 格既避开近战冲锋又避免贴死外墙，绕圈躲避黑曜风暴与雷电浪潮，压至 33% 时优先清掉召唤甲虫即可逼退。",
            GearTipZh: "优先补足闪电抗性与最大生命值（当前电抗较低时尽量避开雷波与风暴）。"),

        new("a2_jamanra", "Jamanra, the Abomination", "憎恶·贾曼拉", 2,
            ["PerennialKing", "Jamanra", "賈曼拉", "贾曼拉"],
            PreferredMinRange: 18f, PreferredMaxRange: 42f, KiteHpPct: 55f, HazardMarginBonus: 6.5f,
            OrbitStrafe: true, PrioritizeAdds: true, OrbitIntervalMs: 1200, PrimaryElement: "Lightning",
            TacticalNoteZh: "第二章终极多阶段 Boss！躲避电柱连线与旋风斩，沙暴阶段紧跟安全区并保留翻滚冷却。",
            GearTipZh: "强烈建议闪电抗性 >= 55%（黄玉戒指）、武器更新至 25+ 级底材。"),

        // ── Act 3 ──
        new("a3_silverfist", "Mighty Silverfist", "银拳巨猿", 3,
            ["Silverfist", "銀拳", "银拳"],
            PreferredMinRange: 20f, PreferredMaxRange: 44f, KiteHpPct: 55f, HazardMarginBonus: 6.5f,
            OrbitStrafe: true, PrioritizeAdds: false, OrbitIntervalMs: 1200, PrimaryElement: "Physical",
            TacticalNoteZh: "柱子重砸与翻滚一击秒杀风险极高！全程侧向大半径环绕，绝不站在其正前方直线。",
            GearTipZh: "堆高最大生命与闪避/护甲，移速鞋必备。"),

        new("a3_blackjaw", "Blackjaw, the Remnant", "残存者·黑颚", 3,
            ["Blackjaw", "黑顎", "黑颚"],
            PreferredMinRange: 18f, PreferredMaxRange: 40f, KiteHpPct: 55f, HazardMarginBonus: 6.5f,
            OrbitStrafe: true, PrioritizeAdds: false, OrbitIntervalMs: 1200, PrimaryElement: "Fire",
            TacticalNoteZh: "三连火斩追踪性强，绕贴身侧后方或翻滚穿身躲避扇形火焰。",
            GearTipZh: "必须堆高火焰抗性（>= 60%）和生命值。"),

        new("a3_viper", "Viper Napuatzi", "毒蛇纳普阿齐", 3,
            ["Napuatzi", "Viper", "納普阿齊", "纳普阿齐"],
            PreferredMinRange: 16f, PreferredMaxRange: 38f, KiteHpPct: 55f, HazardMarginBonus: 6.0f,
            OrbitStrafe: true, PrioritizeAdds: false, OrbitIntervalMs: 1200, PrimaryElement: "Chaos",
            TacticalNoteZh: "长矛方阵缩圈与毒雨密集，保持场地中央附近高频小步侧移与翻滚。",
            GearTipZh: "补充混沌抗性与高恢复生命药剂，提升单体爆发缩短战斗时长。"),

        new("a3_doryani", "Doryani, Royal Thaumaturge", "皇家奇术师·多里亚尼", 3,
            ["Doryani", "多里亞尼", "多里亚尼"],
            PreferredMinRange: 18f, PreferredMaxRange: 42f, KiteHpPct: 55f, HazardMarginBonus: 7.0f,
            OrbitStrafe: true, PrioritizeAdds: false, OrbitIntervalMs: 1100, PrimaryElement: "Lightning",
            TacticalNoteZh: "第三章终极多阶段机甲 Boss！躲避旋转激光、全屏重击与冰火电三系大招，贴着激光旋转方向持续环绕。",
            GearTipZh: "建议三元素抗性 >= 60%、生命 >= 900、武器更新至 40+ 级底材。"),
    ];

    public static BossTacticalProfile Match(string metadataOrName, string? areaCode = null)
    {
        var key = metadataOrName ?? "";
        if (!string.IsNullOrWhiteSpace(key))
        {
            for (int i = 0; i < Profiles.Count; i++)
            {
                var p = Profiles[i];
                for (int j = 0; j < p.Patterns.Length; j++)
                {
                    if (key.Contains(p.Patterns[j], StringComparison.OrdinalIgnoreCase))
                        return p;
                }
            }
        }

        // Act-aware fallback tuning if boss name is localized/unseen
        if (!string.IsNullOrWhiteSpace(areaCode) && areaCode.StartsWith("C_", StringComparison.OrdinalIgnoreCase))
        {
            return GenericBoss with
            {
                Id = "cruel_generic_boss",
                NameZh = "残酷难度首领（高危通用策略）",
                KiteHpPct = 55f,
                HazardMarginBonus = 6.0f,
                OrbitIntervalMs = 1200,
                GearTipZh = "残酷难度抗性惩罚加剧，请优先补满三抗与高装等武器。",
            };
        }

        return GenericBoss;
    }
}
