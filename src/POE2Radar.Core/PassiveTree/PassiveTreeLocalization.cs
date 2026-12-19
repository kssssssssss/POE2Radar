using System.Text.RegularExpressions;

namespace POE2Radar.Core.PassiveTree;

public static partial class PassiveTreeLocalization
{
    private static readonly Dictionary<string, string> ClassNamesZh = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Marauder"] = "野蛮人",
        ["Witch"] = "女巫",
        ["Ranger"] = "游侠",
        ["Duelist"] = "决斗者",
        ["Shadow"] = "暗影刺客",
        ["Templar"] = "圣堂武僧",
        ["Warrior"] = "战士",
        ["Sorceress"] = "魔巫",
        ["Huntress"] = "女猎手",
        ["Mercenary"] = "雇佣兵",
        ["Monk"] = "武僧",
        ["Druid"] = "德鲁伊"
    };

    private static readonly Dictionary<string, string> AscendancyNamesZh = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Deadeye"] = "锐眼",
        ["Pathfinder"] = "追猎者",
        ["Infernalist"] = "狱火师",
        ["Blood Mage"] = "血法师",
        ["Lich"] = "巫妖",
        ["Abyssal Lich"] = "深渊巫妖",
        ["Titan"] = "泰坦",
        ["Warbringer"] = "战争使者",
        ["Smith of Kitava"] = "奇塔弗铁匠",
        ["Stormweaver"] = "风暴编织者",
        ["Chronomancer"] = "时空法师",
        ["Disciple of Varashta"] = "瓦拉什塔门徒",
        ["Amazon"] = "亚马逊",
        ["Spirit Walker"] = "灵行者",
        ["Ritualist"] = "仪式师",
        ["Tactician"] = "战术家",
        ["Witchhunter"] = "猎巫人",
        ["Gemling Legionnaire"] = "宝石使",
        ["Martial Artist"] = "武术家",
        ["Invoker"] = "祈求者",
        ["Acolyte of Chayula"] = "夏乌拉侍僧",
        ["Oracle"] = "神谕者",
        ["Shaman"] = "萨满",
        ["Master at Arms"] = "兵器大师",
        ["Knight"] = "骑士",
        ["Assassin"] = "刺客",
        ["Infiltrator"] = "渗透者"
    };

    private static readonly Dictionary<TreeNodeKind, string> NodeKindNamesZh = new()
    {
        [TreeNodeKind.Root] = "根节点",
        [TreeNodeKind.Small] = "小天赋",
        [TreeNodeKind.AttributeChoice] = "属性选择节点",
        [TreeNodeKind.Notable] = "天赋大点",
        [TreeNodeKind.Keystone] = "核心基石",
        [TreeNodeKind.JewelSocket] = "珠宝插槽",
        [TreeNodeKind.ClassStart] = "职业起点",
        [TreeNodeKind.AscendancyStart] = "升华起点",
        [TreeNodeKind.AscendancySmall] = "升华小点",
        [TreeNodeKind.AscendancyNotable] = "升华大点",
        [TreeNodeKind.MultipleChoice] = "多选节点",
        [TreeNodeKind.MultipleChoiceOption] = "多选分支",
        [TreeNodeKind.Mastery] = "专精节点"
    };

    private static readonly Dictionary<string, string> CuratedNodeNamesZh = new(StringComparer.OrdinalIgnoreCase)
    {
        // Deadeye guide notables & ascendancies
        ["Primal Sundering"] = "原始裂解",
        ["Harness the Elements"] = "驾驭元素",
        ["Catalysis"] = "催化",
        ["Acceleration"] = "加速",
        ["Coming Calamity"] = "灾厄降临",
        ["Feathered Fletching"] = "羽箭制羽",
        ["Blur"] = "模糊",
        ["Lightning Rod"] = "引雷针",
        ["Giantslayer"] = "巨人杀手",
        ["Projectile Proximity Specialisation"] = "投射物距离专精",
        ["Endless Munitions"] = "无尽弹药",
        ["Gathering Winds"] = "聚风",
        ["Bullseye"] = "靶心",
        ["Called Shots"] = "精准点射",
        ["Avidity"] = "贪婪渴望",
        ["Thrilling Chase"] = "惊险追逐",
        ["Mirage Deadeye"] = "幻影锐眼",

        // Common PoE2 keystones
        ["Chaos Inoculation"] = "异灵之体",
        ["Acrobatics"] = "移形换影",
        ["Resolute Technique"] = "坚毅之心",
        ["Mind Over Matter"] = "异能魔力",
        ["Eldritch Battery"] = "异能之盾",
        ["Blood Magic"] = "祭血术",
        ["Iron Reflexes"] = "霸体",
        ["Zealot's Oath"] = "狂热誓言",
        ["Giant's Blood"] = "巨人之血",
        ["Ancestral Bond"] = "先祖魂约",
        ["Point Blank"] = "零点射击",
        ["Far Shot"] = "远射",

        // Common small & utility nodes
        ["Attribute"] = "属性选择",
        ["Projectile Speed"] = "投射物速度",
        ["Projectile Damage"] = "投射物伤害",
        ["Attack Speed"] = "攻击速度",
        ["Skill Speed"] = "技能速度",
        ["Elemental Damage"] = "元素伤害",
        ["Lightning Damage"] = "闪电伤害",
        ["Fire Damage"] = "火焰伤害",
        ["Cold Damage"] = "冰霜伤害",
        ["Physical Damage"] = "物理伤害",
        ["Evasion"] = "闪避",
        ["Armour"] = "护甲",
        ["Energy Shield"] = "能量护盾",
        ["Maximum Life"] = "最大生命",
        ["Movement Speed"] = "移动速度",
        ["Critical Hit Chance"] = "暴击率",
        ["Critical Damage Bonus"] = "暴击伤害加成",
        ["Mark Effect"] = "印记效果",
        ["Frenzy Charge Duration"] = "狂怒球持续时间",
        ["Jewel Socket"] = "珠宝插槽"
    };

    private static readonly Dictionary<string, string> AttributeNamesZh = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Strength"] = "力量",
        ["Dexterity"] = "敏捷",
        ["Intelligence"] = "智慧",
        ["any Attribute"] = "任意属性",
        ["all Attributes"] = "全属性"
    };

    private static readonly Dictionary<string, string> FlatStatNamesZh = new(StringComparer.OrdinalIgnoreCase)
    {
        ["maximum Life"] = "最大生命",
        ["maximum Mana"] = "最大魔力",
        ["maximum Energy Shield"] = "最大能量护盾",
        ["Accuracy Rating"] = "命中值",
        ["Evasion Rating"] = "闪避值",
        ["Armour"] = "护甲",
        ["Spirit"] = "精魂",
        ["Stun Threshold"] = "眩晕门槛",
        ["Elemental Ailment Threshold"] = "元素异常门槛",
        ["Ailment Threshold"] = "异常门槛"
    };

    private static readonly Dictionary<string, string> ResistanceNamesZh = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Fire"] = "火焰",
        ["Cold"] = "冰霜",
        ["Lightning"] = "闪电",
        ["Chaos"] = "混沌",
        ["Elemental"] = "元素",
        ["all Elemental"] = "所有元素"
    };

    private static readonly Dictionary<string, string> HeraldNamesZh = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Herald of Ice"] = "寒冰之捷",
        ["Herald of Ash"] = "灰烬之捷",
        ["Herald of Thunder"] = "闪电之捷"
    };

    private static readonly Dictionary<string, string> ModifierTargetsZh = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Movement Speed"] = "移动速度",
        ["Skill Speed"] = "技能速度",
        ["Attack Speed"] = "攻击速度",
        ["Cast Speed"] = "施法速度",
        ["Projectile Speed"] = "投射物速度",
        ["Projectile Damage"] = "投射物伤害",
        ["Elemental Damage"] = "元素伤害",
        ["Elemental Damage with Attacks"] = "攻击元素伤害",
        ["Attack Damage"] = "攻击伤害",
        ["Spell Damage"] = "法术伤害",
        ["Damage"] = "伤害",
        ["Damage with Bows"] = "弓类伤害",
        ["Damage with Attacks"] = "攻击伤害",
        ["Damage with Hits"] = "击中伤害",
        ["Lightning Damage"] = "闪电伤害",
        ["Lightning Damage with Attacks"] = "攻击闪电伤害",
        ["Fire Damage"] = "火焰伤害",
        ["Fire Damage with Attacks"] = "攻击火焰伤害",
        ["Cold Damage"] = "冰霜伤害",
        ["Cold Damage with Attacks"] = "攻击冰霜伤害",
        ["Physical Damage"] = "物理伤害",
        ["Physical Damage with Attacks"] = "攻击物理伤害",
        ["Chaos Damage"] = "混沌伤害",
        ["Area of Effect"] = "效果范围",
        ["Area of Effect for Attacks"] = "攻击效果范围",
        ["Area of Effect for Spells"] = "法术效果范围",
        ["Evasion Rating"] = "闪避值",
        ["Evasion"] = "闪避",
        ["Armour"] = "护甲",
        ["Energy Shield"] = "能量护盾",
        ["maximum Energy Shield"] = "最大能量护盾",
        ["maximum Life"] = "最大生命",
        ["maximum Mana"] = "最大魔力",
        ["Critical Hit Chance"] = "暴击率",
        ["Critical Hit Chance for Attacks"] = "攻击暴击率",
        ["Critical Hit Chance for Spells"] = "法术暴击率",
        ["Critical Damage Bonus"] = "暴击伤害加成",
        ["Accuracy Rating"] = "命中值",
        ["Mana Regeneration Rate"] = "魔力回复速度",
        ["Life Regeneration Rate"] = "生命回复速度",
        ["Energy Shield Recharge Rate"] = "能量护盾充能速度",
        ["Mark Effect"] = "印记效果",
        ["Curse Effect"] = "诅咒效果",
        ["Frenzy Charge Duration"] = "狂怒球持续时间",
        ["Power Charge Duration"] = "暴击球持续时间",
        ["Endurance Charge Duration"] = "耐力球持续时间",
        ["Skill Effect Duration"] = "技能效果持续时间",
        ["Stun Threshold"] = "眩晕门槛",
        ["Elemental Ailment Threshold"] = "元素异常门槛",
        ["Ailment Threshold"] = "异常门槛",
        ["Chance to Shock"] = "感电几率",
        ["Chance to Freeze"] = "冰冻几率",
        ["Chance to Ignite"] = "点燃几率",
        ["Magnitude of Shock you inflict"] = "你施加的感电效果幅度",
        ["Magnitude of Ignite you inflict"] = "你施加的点燃效果幅度",
        ["Magnitude of Elemental Ailments you inflict"] = "你施加的元素异常幅度",
        ["Cooldown Recovery Rate"] = "冷却回复速度",
        ["Flask Charges gained"] = "药剂充能获取",
        ["Life Recovery from Flasks"] = "药剂生命回复",
        ["Mana Recovery from Flasks"] = "药剂魔力回复"
    };

    private static readonly Dictionary<string, string> ExactStatTranslationsZh = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Skills fire an additional Projectile"] = "技能额外发射 1 个投射物",
        ["Gain Tailwind on Skill use"] = "使用技能时获得顺风",
        ["Increases and Reductions to Projectile Speed also apply to Damage with Bows"] = "投射物速度的提高与降低同样作用于弓类伤害"
    };

    [GeneratedRegex(@"\[(?:[^|\]]+\|)?([^\]]+)\]", RegexOptions.Compiled)]
    private static partial Regex GlossaryMarkupRegex();

    [GeneratedRegex(@"<[^>]+>\{([^}]*)\}", RegexOptions.Compiled)]
    private static partial Regex TagMarkupRegex();

    [GeneratedRegex(@"^([+-]?\d+(?:\.\d+)?)\s+to\s+(Strength|Dexterity|Intelligence|any Attribute|all Attributes)$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex FlatAttributeRegex();

    [GeneratedRegex(@"^([+-]?\d+(?:\.\d+)?)\s+to\s+(maximum Life|maximum Mana|maximum Energy Shield|Accuracy Rating|Evasion Rating|Armour|Spirit|Stun Threshold|Elemental Ailment Threshold|Ailment Threshold)$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex FlatStatRegex();

    [GeneratedRegex(@"^([+-]?\d+(?:\.\d+)?)%\s+to\s+(maximum\s+)?(Fire|Cold|Lightning|Chaos|all Elemental|Elemental)\s+Resistances?$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ResistanceRegex();

    [GeneratedRegex(@"^Damage Penetrates\s+(\d+(?:\.\d+)?)%\s+(Elemental|Lightning|Fire|Cold|Chaos)\s+Resistances?$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex PenetrationRegex();

    [GeneratedRegex(@"^Skills fire (\d+) additional Projectiles$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex AdditionalMultiProjectileRegex();

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)%\s+chance for\s+(Lightning|Fire|Cold|Elemental)\s+Damage with Hits to be Lucky$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex LuckyDamageRegex();

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)%\s+of Physical Damage from Hits taken as Damage of a Random Element$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex PhysTakenAsRandomElementRegex();

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)%\s+increased Damage for each type of Elemental Ailment on Enemy$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex DamagePerElementalAilmentRegex();

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)%\s+increased\s+(Cold|Fire|Lightning)\s+Damage while affected by\s+(Herald of Ice|Herald of Ash|Herald of Thunder)$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex HeraldAffectedDamageRegex();

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)%\s+increased Damage with Hits against Rare and Unique Enemies$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex HitDamageVsRareUniqueRegex();

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)%\s+increased chance to inflict Ailments against Rare or Unique Enemies$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex AilmentChanceVsRareUniqueRegex();

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)%\s+(increased|reduced|more|less)\s+(.+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex PercentModifierRegex();

    public static string CleanStatText(string raw)
    {
        if (string.IsNullOrEmpty(raw))
            return string.Empty;

        var cleaned = raw.Contains('[') ? GlossaryMarkupRegex().Replace(raw, "$1") : raw;
        if (cleaned.Contains('<'))
            cleaned = TagMarkupRegex().Replace(cleaned, "$1");

        return cleaned.Trim();
    }

    public static string GetClassNameZh(string? className)
    {
        if (string.IsNullOrWhiteSpace(className))
            return string.Empty;

        return ClassNamesZh.TryGetValue(className.Trim(), out var zh) ? zh : className;
    }

    public static string GetAscendancyNameZh(string? ascendancyName)
    {
        if (string.IsNullOrWhiteSpace(ascendancyName))
            return string.Empty;

        return AscendancyNamesZh.TryGetValue(ascendancyName.Trim(), out var zh) ? zh : ascendancyName;
    }

    public static string GetNodeKindZh(TreeNodeKind kind)
    {
        return NodeKindNamesZh.TryGetValue(kind, out var zh) ? zh : kind.ToString();
    }

    public static string GetNodeNameZh(string? nodeName, TreeNodeKind kind = TreeNodeKind.Small)
    {
        if (string.IsNullOrWhiteSpace(nodeName))
            return GetNodeKindZh(kind);

        var trimmed = nodeName.Trim();
        if (CuratedNodeNamesZh.TryGetValue(trimmed, out var zh))
            return zh;

        if (ClassNamesZh.TryGetValue(trimmed, out var classZh))
            return classZh;

        if (AscendancyNamesZh.TryGetValue(trimmed, out var ascZh))
            return ascZh;

        return trimmed;
    }

    public static string TranslateStatLineZh(string cleanStat)
    {
        if (string.IsNullOrWhiteSpace(cleanStat))
            return string.Empty;

        var stat = cleanStat.Trim();
        if (ExactStatTranslationsZh.TryGetValue(stat, out var exactZh))
            return exactZh;

        var first = stat[0];
        if (first is '+' or '-')
        {
            if (stat.Contains('%'))
            {
                if (ResistanceRegex().Match(stat) is { Success: true } resMatch)
                {
                    var value = resMatch.Groups[1].Value;
                    var isMax = resMatch.Groups[2].Success;
                    var element = ResistanceNamesZh[resMatch.Groups[3].Value];
                    return isMax
                        ? $"{value}% {element}抗性上限"
                        : $"{value}% {element}抗性";
                }
            }
            else
            {
                if (FlatAttributeRegex().Match(stat) is { Success: true } attrMatch)
                {
                    var value = attrMatch.Groups[1].Value;
                    var target = AttributeNamesZh[attrMatch.Groups[2].Value];
                    return $"{value} {target}";
                }

                if (FlatStatRegex().Match(stat) is { Success: true } flatMatch)
                {
                    var value = flatMatch.Groups[1].Value;
                    var target = FlatStatNamesZh[flatMatch.Groups[2].Value];
                    return $"{value} {target}";
                }
            }

            return stat;
        }

        if (char.IsAsciiDigit(first))
        {
            if (PercentModifierRegex().Match(stat) is { Success: true } pctMatch)
            {
                var value = pctMatch.Groups[1].Value;
                var verb = pctMatch.Groups[2].Value.ToLowerInvariant() switch
                {
                    "increased" => "提高",
                    "reduced" => "降低",
                    "more" => "额外提高",
                    "less" => "额外降低",
                    _ => "提高"
                };
                var rawTarget = pctMatch.Groups[3].Value.Trim();
                if (ModifierTargetsZh.TryGetValue(rawTarget, out var targetZh))
                    return $"{targetZh}{verb} {value}%";
            }

            if (stat.Contains("Herald", StringComparison.OrdinalIgnoreCase) &&
                HeraldAffectedDamageRegex().Match(stat) is { Success: true } heraldMatch)
            {
                var value = heraldMatch.Groups[1].Value;
                var element = ResistanceNamesZh[heraldMatch.Groups[2].Value];
                var herald = HeraldNamesZh[heraldMatch.Groups[3].Value];
                return $"受{herald}影响时，{element}伤害提高 {value}%";
            }

            if (stat.Contains("Elemental Ailment", StringComparison.OrdinalIgnoreCase) &&
                DamagePerElementalAilmentRegex().Match(stat) is { Success: true } ailmentDmgMatch)
            {
                return $"敌人每有一种元素异常状态，伤害提高 {ailmentDmgMatch.Groups[1].Value}%";
            }

            if (stat.Contains("Lucky", StringComparison.OrdinalIgnoreCase) &&
                LuckyDamageRegex().Match(stat) is { Success: true } luckyMatch)
            {
                var value = luckyMatch.Groups[1].Value;
                var element = ResistanceNamesZh[luckyMatch.Groups[2].Value];
                return $"击中造成的{element}伤害有 {value}% 几率变为幸运伤害";
            }

            if (stat.Contains("Random Element", StringComparison.OrdinalIgnoreCase) &&
                PhysTakenAsRandomElementRegex().Match(stat) is { Success: true } physMatch)
            {
                return $"承受的击中物理伤害有 {physMatch.Groups[1].Value}% 转化为随机元素伤害";
            }

            if (stat.Contains("Rare", StringComparison.OrdinalIgnoreCase))
            {
                if (HitDamageVsRareUniqueRegex().Match(stat) is { Success: true } giantMatch)
                    return $"对稀有和传奇敌人的击中伤害提高 {giantMatch.Groups[1].Value}%";

                if (AilmentChanceVsRareUniqueRegex().Match(stat) is { Success: true } giantAilmentMatch)
                    return $"对稀有或传奇敌人施加异常状态的几率提高 {giantAilmentMatch.Groups[1].Value}%";
            }

            return stat;
        }

        if ((first is 'D' or 'd') && PenetrationRegex().Match(stat) is { Success: true } penMatch)
        {
            var value = penMatch.Groups[1].Value;
            var element = ResistanceNamesZh[penMatch.Groups[2].Value];
            return $"伤害穿透 {value}% {element}抗性";
        }

        if ((first is 'S' or 's') && AdditionalMultiProjectileRegex().Match(stat) is { Success: true } projMatch)
            return $"技能额外发射 {projMatch.Groups[1].Value} 个投射物";

        return stat;
    }
}
