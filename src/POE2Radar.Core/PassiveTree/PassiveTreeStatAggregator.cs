using System.Globalization;
using System.Text.RegularExpressions;

namespace POE2Radar.Core.PassiveTree;

public static partial class PassiveTreeStatAggregator
{
    public const string DefaultDpsPolicyEn =
        "DPS calculation is intentionally omitted for unimplemented conditional/skill/gear mechanics to avoid fabricated numbers.";

    public const string DefaultDpsPolicyZh =
        "未实现复杂条件触发/技能/装备伤害机制，故意不输出伪造 DPS 数值。";

    private sealed record StatDefinition(string Key, string LabelEn, string LabelZh, string Unit, int Order);

    private static readonly StatDefinition[] StatDefinitions =
    [
        new("strength", "Strength", "力量", "", 10),
        new("dexterity", "Dexterity", "敏捷", "", 11),
        new("intelligence", "Intelligence", "智慧", "", 12),
        new("all_attributes", "All Attributes", "全属性", "", 13),

        new("max_life_flat", "Maximum Life", "最大生命", "", 20),
        new("max_life_pct", "Increased Maximum Life", "最大生命提高", "%", 21),
        new("max_mana_flat", "Maximum Mana", "最大魔力", "", 22),
        new("max_mana_pct", "Increased Maximum Mana", "最大魔力提高", "%", 23),
        new("max_es_flat", "Maximum Energy Shield", "最大能量护盾", "", 24),
        new("max_es_pct", "Increased Maximum Energy Shield", "最大能量护盾提高", "%", 25),
        new("spirit_flat", "Spirit", "精魂", "", 26),
        new("life_regen_pct", "Life Regeneration Rate", "生命回复速度", "%", 27),
        new("mana_regen_pct", "Mana Regeneration Rate", "魔力回复速度", "%", 28),

        new("evasion_pct", "Increased Evasion Rating", "闪避值提高", "%", 30),
        new("evasion_flat", "Evasion Rating", "闪避值", "", 31),
        new("armour_pct", "Increased Armour", "护甲提高", "%", 32),
        new("armour_flat", "Armour", "护甲", "", 33),

        new("fire_res", "Fire Resistance", "火焰抗性", "%", 40),
        new("cold_res", "Cold Resistance", "冰霜抗性", "%", 41),
        new("lightning_res", "Lightning Resistance", "闪电抗性", "%", 42),
        new("all_ele_res", "All Elemental Resistances", "所有元素抗性", "%", 43),
        new("chaos_res", "Chaos Resistance", "混沌抗性", "%", 44),

        new("movement_speed_pct", "Increased Movement Speed", "移动速度提高", "%", 50),
        new("attack_speed_pct", "Increased Attack Speed", "攻击速度提高", "%", 51),
        new("skill_speed_pct", "Increased Skill Speed", "技能速度提高", "%", 52),
        new("cast_speed_pct", "Increased Cast Speed", "施法速度提高", "%", 53),
        new("projectile_speed_pct", "Increased Projectile Speed", "投射物速度提高", "%", 54),

        new("generic_damage_pct", "Increased Damage", "通用伤害提高", "%", 60),
        new("elemental_damage_pct", "Increased Elemental Damage", "元素伤害提高", "%", 61),
        new("lightning_damage_pct", "Increased Lightning Damage", "闪电伤害提高", "%", 62),
        new("fire_damage_pct", "Increased Fire Damage", "火焰伤害提高", "%", 63),
        new("cold_damage_pct", "Increased Cold Damage", "冰霜伤害提高", "%", 64),
        new("physical_damage_pct", "Increased Physical Damage", "物理伤害提高", "%", 65),
        new("chaos_damage_pct", "Increased Chaos Damage", "混沌伤害提高", "%", 66),
        new("projectile_damage_pct", "Increased Projectile Damage", "投射物伤害提高", "%", 67),
        new("bow_damage_pct", "Increased Bow Damage", "弓类伤害提高", "%", 68),
        new("attack_damage_pct", "Increased Attack Damage", "攻击伤害提高", "%", 69),
        new("spell_damage_pct", "Increased Spell Damage", "法术伤害提高", "%", 70),
        new("minion_damage_pct", "Increased Minion Damage", "召唤物伤害提高", "%", 71),
        new("area_of_effect_pct", "Increased Area of Effect", "效果范围提高", "%", 72),

        new("crit_chance_pct", "Increased Critical Hit Chance", "暴击率提高", "%", 80),
        new("crit_damage_pct", "Increased Critical Damage Bonus", "暴击伤害加成提高", "%", 81),
        new("accuracy_pct", "Increased Accuracy Rating", "命中值提高", "%", 82),
        new("accuracy_flat", "Accuracy Rating", "命中值", "", 83),
        new("ele_penetration_pct", "Elemental Penetration", "元素抗性穿透", "%", 84),
        new("extra_projectiles", "Additional Projectiles", "额外投射物", "", 85),

        new("shock_chance_pct", "Chance to Shock", "感电几率提高", "%", 90),
        new("shock_magnitude_pct", "Shock Magnitude", "感电效果幅度", "%", 91),
        new("mark_effect_pct", "Mark Effect", "印记效果提高", "%", 92),
        new("frenzy_duration_pct", "Frenzy Charge Duration", "狂怒球持续时间", "%", 93),
        new("stun_threshold_pct", "Stun Threshold", "眩晕门槛提高", "%", 94),
        new("ailment_threshold_pct", "Elemental Ailment Threshold", "元素异常门槛提高", "%", 95)
    ];

    private static readonly Dictionary<string, StatDefinition> DefinitionsByKey =
        StatDefinitions.ToDictionary(d => d.Key, StringComparer.Ordinal);

    private static readonly Dictionary<string, string> PercentTargetToKey = new(StringComparer.OrdinalIgnoreCase)
    {
        ["maximum life"] = "max_life_pct",
        ["maximum mana"] = "max_mana_pct",
        ["maximum energy shield"] = "max_es_pct",
        ["energy shield"] = "max_es_pct",
        ["evasion rating"] = "evasion_pct",
        ["evasion"] = "evasion_pct",
        ["armour"] = "armour_pct",
        ["movement speed"] = "movement_speed_pct",
        ["attack speed"] = "attack_speed_pct",
        ["attack speed with bows"] = "attack_speed_pct",
        ["skill speed"] = "skill_speed_pct",
        ["cast speed"] = "cast_speed_pct",
        ["projectile speed"] = "projectile_speed_pct",
        ["damage"] = "generic_damage_pct",
        ["damage with hits"] = "generic_damage_pct",
        ["elemental damage"] = "elemental_damage_pct",
        ["elemental damage with attacks"] = "elemental_damage_pct",
        ["attack elemental damage"] = "elemental_damage_pct",
        ["lightning damage"] = "lightning_damage_pct",
        ["lightning damage with attacks"] = "lightning_damage_pct",
        ["fire damage"] = "fire_damage_pct",
        ["fire damage with attacks"] = "fire_damage_pct",
        ["cold damage"] = "cold_damage_pct",
        ["cold damage with attacks"] = "cold_damage_pct",
        ["physical damage"] = "physical_damage_pct",
        ["physical damage with attacks"] = "physical_damage_pct",
        ["chaos damage"] = "chaos_damage_pct",
        ["projectile damage"] = "projectile_damage_pct",
        ["projectile attack damage"] = "projectile_damage_pct",
        ["bow damage"] = "bow_damage_pct",
        ["damage with bows"] = "bow_damage_pct",
        ["attack damage"] = "attack_damage_pct",
        ["damage with attacks"] = "attack_damage_pct",
        ["spell damage"] = "spell_damage_pct",
        ["minion damage"] = "minion_damage_pct",
        ["minions deal increased damage"] = "minion_damage_pct",
        ["area of effect"] = "area_of_effect_pct",
        ["area of effect for attacks"] = "area_of_effect_pct",
        ["area of effect for spells"] = "area_of_effect_pct",
        ["critical hit chance"] = "crit_chance_pct",
        ["critical hit chance for attacks"] = "crit_chance_pct",
        ["critical hit chance for spells"] = "crit_chance_pct",
        ["critical strike chance"] = "crit_chance_pct",
        ["critical damage bonus"] = "crit_damage_pct",
        ["critical damage bonus for attacks"] = "crit_damage_pct",
        ["accuracy rating"] = "accuracy_pct",
        ["accuracy rating with bows"] = "accuracy_pct",
        ["life regeneration rate"] = "life_regen_pct",
        ["mana regeneration rate"] = "mana_regen_pct",
        ["chance to shock"] = "shock_chance_pct",
        ["magnitude of shock you inflict"] = "shock_magnitude_pct",
        ["mark effect"] = "mark_effect_pct",
        ["frenzy charge duration"] = "frenzy_duration_pct",
        ["stun threshold"] = "stun_threshold_pct",
        ["elemental ailment threshold"] = "ailment_threshold_pct",
        ["ailment threshold"] = "ailment_threshold_pct"
    };

    private static readonly (string Token, string ReasonEn, string ReasonZh)[] ConditionalTokens =
    [
        ("lucky", "Lucky damage roll probability depends on hit damage spread and skill configuration; DPS is not fabricated.", "幸运伤害期望依赖技能单次伤害区间与配置，不输出伪造 DPS。"),
        ("tailwind", "Tailwind stack uptime and action-speed scaling depend on combat cadence; DPS is not fabricated.", "顺风层数覆盖率与行动速度收益依赖实战节奏，不输出伪造 DPS。"),
        ("also apply to", "Cross-stat conversion (e.g. Projectile Speed applying to Bow Damage) interacts with gear and skill gems; DPS is not fabricated.", "跨属性转化（如投射物速度作用于弓伤害）依赖装备与技能宝石，不输出伪造 DPS。"),
        ("for each", "Dynamic per-stack/per-ailment/per-charge scaling depends on runtime combat state; DPS is not fabricated.", "动态按层数/异常种类加成依赖实战目标状态，不输出伪造 DPS。"),
        ("herald", "Herald-conditional bonuses require active skill/buff state; DPS is not fabricated.", "捷光环条件加成依赖激活技能与光环状态，不输出伪造 DPS。"),
        ("against rare", "Conditional bonuses against Rare/Unique targets vary by encounter; DPS is not fabricated.", "对稀有/传奇目标的条件加成随战斗对象变化，不输出伪造 DPS。"),
        ("against unique", "Conditional bonuses against Unique targets vary by encounter; DPS is not fabricated.", "对传奇目标的条件加成随战斗对象变化，不输出伪造 DPS。"),
        ("metres", "Distance-dependent damage scaling (e.g. Point Blank / Far Shot) depends on combat range; DPS is not fabricated.", "基于距离的伤害修正（如零点射击/远射）依赖交战距离，不输出伪造 DPS。"),
        ("meters", "Distance-dependent damage scaling depends on combat range; DPS is not fabricated.", "基于距离的伤害修正依赖交战距离，不输出伪造 DPS。"),
        ("scaling up", "Variable distance/duration scaling depends on combat conditions; DPS is not fabricated.", "动态渐变加成依赖战斗条件，不输出伪造 DPS。"),
        ("while ", "Conditional 'while ...' modifier depends on live character state; DPS is not fabricated.", "“处于……状态时”的条件词缀依赖实时角色状态，不输出伪造 DPS。"),
        ("on kill", "On-kill trigger uptime depends on clear speed and encounter type; DPS is not fabricated.", "击杀触发效果依赖清图节奏与战斗场景，不输出伪造 DPS。"),
        ("on hit", "On-hit proc mechanics depend on attack rate and skill mechanics; DPS is not fabricated.", "击中触发机制依赖攻速与技能机制，不输出伪造 DPS。"),
        ("on skill use", "On-skill-use trigger mechanics depend on combat rotation; DPS is not fabricated.", "使用技能触发机制依赖技能循环，不输出伪造 DPS。"),
        ("if you", "Conditional 'if you ...' modifier depends on recent combat actions; DPS is not fabricated.", "“若你近期……”条件词缀依赖战斗行为，不输出伪造 DPS。"),
        ("recently", "Conditional 'recently' modifier depends on combat timeline; DPS is not fabricated.", "“近期”条件词缀依赖战斗时间线，不输出伪造 DPS。"),
        ("taken as", "Damage-taken conversion interacts with resistances and mitigation formulas; effective EHP/DPS is not fabricated.", "承伤转化与抗性减伤公式耦合，不输出伪造 EHP/DPS。"),
        ("shrine", "Shrine mechanics depend on map/encounter state; DPS is not fabricated.", "神龛机制依赖地图状态，不输出伪造 DPS。"),
        ("more ", "Multiplicative 'more' damage/speed modifier depends on skill and condition context; DPS is not fabricated.", "“额外提高(more)”乘算修正依赖技能与触发条件，不输出伪造 DPS。"),
        ("less ", "Multiplicative 'less' modifier depends on skill and condition context; DPS is not fabricated.", "“额外降低(less)”乘算修正依赖技能与触发条件，不输出伪造 DPS。")
    ];

    [GeneratedRegex(@"^([+-]?\d+(?:\.\d+)?)\s+to\s+(Strength|Dexterity|Intelligence|all Attributes|any Attribute)$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex SingleAttributeRegex();

    [GeneratedRegex(@"^([+-]?\d+(?:\.\d+)?)\s+to\s+(Strength|Dexterity|Intelligence)\s+and\s+(Strength|Dexterity|Intelligence)$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex DualAttributeRegex();

    [GeneratedRegex(@"^([+-]?\d+(?:\.\d+)?)\s+to\s+(maximum Life|maximum Mana|maximum Energy Shield|Accuracy Rating|Evasion Rating|Armour|Spirit)$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex FlatStatRegex();

    [GeneratedRegex(@"^([+-]?\d+(?:\.\d+)?)%\s+to\s+(Fire|Cold|Lightning|Chaos|all Elemental|Elemental)\s+Resistances?$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ResistanceRegex();

    [GeneratedRegex(@"^([+-]?\d+(?:\.\d+)?)%\s+to\s+(Fire|Cold|Lightning|Chaos)\s+and\s+(Fire|Cold|Lightning|Chaos)\s+Resistances?$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex DualResistanceRegex();

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)%\s+(increased|reduced)\s+(.+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex PercentModifierRegex();

    [GeneratedRegex(@"^Damage Penetrates\s+(\d+(?:\.\d+)?)%\s+(Elemental|Lightning|Fire|Cold|Chaos)\s+Resistances?$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex PenetrationRegex();

    [GeneratedRegex(@"^Skills fire an additional Projectile$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex SingleExtraProjectileRegex();

    [GeneratedRegex(@"^Skills fire (\d+) additional Projectiles$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex MultiExtraProjectileRegex();

    [GeneratedRegex(@"^([+-]?\d+(?:\.\d+)?)\s+to\s+any Attribute$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex GenericAttributeAmountRegex();

    [GeneratedRegex(@"^Minions deal (\d+(?:\.\d+)?)%\s+(increased|reduced)\s+Damage$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex MinionDamageRegex();

    [GeneratedRegex(@"^Regenerate (\d+(?:\.\d+)?)%\s+of (Life|Mana) per second$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex FlatRegenPercentRegex();

    public static TreeStatReport Evaluate(PassiveTreeData tree, TreeBuildSnapshot build)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(build);

        var validation = PassiveTreeSimulator.ValidateConnectivity(tree, build);
        var unimplemented = new List<UnimplementedMechanicNote>();
        var unimplementedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var mainLayer = EvaluateLayer(tree, build, build.AllocatedNodeIds, unimplemented, unimplementedKeys);

        var set1Ids = UnionDistinct(build.AllocatedNodeIds, build.WeaponSet1NodeIds);
        var set1Layer = EvaluateLayer(tree, build, set1Ids, unimplemented, unimplementedKeys);

        var set2Ids = UnionDistinct(build.AllocatedNodeIds, build.WeaponSet2NodeIds);
        var set2Layer = EvaluateLayer(tree, build, set2Ids, unimplemented, unimplementedKeys);

        return new TreeStatReport(
            Points: validation.Points,
            Validation: validation,
            Main: mainLayer,
            WeaponSet1: set1Layer,
            WeaponSet2: set2Layer,
            UnimplementedMechanics: unimplemented,
            DpsPolicyEn: DefaultDpsPolicyEn,
            DpsPolicyZh: DefaultDpsPolicyZh);
    }

    internal static string GetDefaultPrimaryAttribute(PassiveTreeData tree, int classIndex)
    {
        var cls = tree.GetClassByIndex(classIndex);
        if (cls is null)
            return "Dexterity";

        if (cls.BaseDexterity >= cls.BaseStrength && cls.BaseDexterity >= cls.BaseIntelligence)
            return "Dexterity";

        return cls.BaseStrength >= cls.BaseIntelligence ? "Strength" : "Intelligence";
    }

    internal static string NormalizeAttributeChoice(string? choice, string fallback)
    {
        if (string.IsNullOrWhiteSpace(choice))
            return fallback;

        return choice.Trim().ToLowerInvariant() switch
        {
            "str" or "strength" or "力量" => "Strength",
            "dex" or "dexterity" or "敏捷" => "Dexterity",
            "int" or "intelligence" or "智慧" => "Intelligence",
            _ => fallback
        };
    }

    private static TreeLayerStats EvaluateLayer(
        PassiveTreeData tree,
        TreeBuildSnapshot build,
        IReadOnlyList<string> nodeIds,
        List<UnimplementedMechanicNote> unimplemented,
        HashSet<string> unimplementedKeys)
    {
        var cls = tree.GetClassByIndex(build.ClassIndex);
        var baseStr = cls?.BaseStrength ?? 0;
        var baseDex = cls?.BaseDexterity ?? 0;
        var baseInt = cls?.BaseIntelligence ?? 0;
        var fallbackAttr = GetDefaultPrimaryAttribute(tree, build.ClassIndex);

        var totals = new Dictionary<string, double>(StringComparer.Ordinal);
        var rawStatsEn = new List<string>();
        var rawStatsZh = new List<string>();
        var visited = new HashSet<string>(StringComparer.Ordinal);

        foreach (var id in nodeIds)
        {
            if (string.IsNullOrWhiteSpace(id) || !visited.Add(id))
                continue;

            var node = tree.GetNode(id);
            if (node is null || node.Kind == TreeNodeKind.Root)
                continue;

            if (node.IsGenericAttribute)
            {
                var chosen = build.AttributeChoices.TryGetValue(node.Id, out var rawChoice)
                    ? NormalizeAttributeChoice(rawChoice, fallbackAttr)
                    : fallbackAttr;
                var amount = ResolveGenericAttributeAmount(node);
                var chosenZh = chosen switch
                {
                    "Strength" => "力量",
                    "Dexterity" => "敏捷",
                    _ => "智慧"
                };

                rawStatsEn.Add($"+{FormatNum(amount)} to {chosen}");
                rawStatsZh.Add($"+{FormatNum(amount)} {chosenZh}");
                AddBucket(totals, chosen.ToLowerInvariant(), amount);
                continue;
            }

            IReadOnlyList<string> activeStatsEn;
            IReadOnlyList<string> activeStatsZh;

            if (node.IsMultipleChoiceVariant && node.VariantEffects.Count > 0)
            {
                var idx = build.VariantChoices.TryGetValue(node.Id, out var chosenIdx)
                    ? Math.Clamp(chosenIdx, 0, node.VariantEffects.Count - 1)
                    : 0;
                var variant = node.VariantEffects[idx];
                activeStatsEn = variant.Stats;
                activeStatsZh = variant.StatsZh;
            }
            else
            {
                activeStatsEn = node.Stats;
                activeStatsZh = node.StatsZh;
            }

            bool parsedStrFromLine = false;
            bool parsedDexFromLine = false;
            bool parsedIntFromLine = false;

            for (var i = 0; i < activeStatsEn.Count; i++)
            {
                var lineEn = activeStatsEn[i].Trim();
                if (lineEn.Length == 0)
                    continue;

                var lineZh = i < activeStatsZh.Count && !string.IsNullOrWhiteSpace(activeStatsZh[i])
                    ? activeStatsZh[i].Trim()
                    : PassiveTreeLocalization.TranslateStatLineZh(lineEn);

                rawStatsEn.Add(lineEn);
                rawStatsZh.Add(lineZh);

                if (node.IsKeystone)
                {
                    AddUnimplemented(
                        unimplemented,
                        unimplementedKeys,
                        node,
                        lineEn,
                        lineZh,
                        "Keystone rules alter core combat/defense mechanics and are excluded from simplified DPS estimation.",
                        "核心基石会改变底层战斗或防御机制，不纳入简化数值或伪造 DPS 计算。");
                    continue;
                }

                ParseStatLine(
                    node,
                    lineEn,
                    lineZh,
                    totals,
                    unimplemented,
                    unimplementedKeys,
                    ref parsedStrFromLine,
                    ref parsedDexFromLine,
                    ref parsedIntFromLine);
            }

            // Fallback to explicit granted attribute fields only if not already present in stats lines
            if (node.GrantedStrength != 0 && !parsedStrFromLine)
                AddBucket(totals, "strength", node.GrantedStrength);
            if (node.GrantedDexterity != 0 && !parsedDexFromLine)
                AddBucket(totals, "dexterity", node.GrantedDexterity);
            if (node.GrantedIntelligence != 0 && !parsedIntFromLine)
                AddBucket(totals, "intelligence", node.GrantedIntelligence);
        }

        var allAttr = totals.GetValueOrDefault("all_attributes");
        var totalStr = baseStr + (int)Math.Round(totals.GetValueOrDefault("strength") + allAttr);
        var totalDex = baseDex + (int)Math.Round(totals.GetValueOrDefault("dexterity") + allAttr);
        var totalInt = baseInt + (int)Math.Round(totals.GetValueOrDefault("intelligence") + allAttr);

        var aggregated = new List<TreeStatValue>(totals.Count);
        foreach (var def in StatDefinitions)
        {
            if (totals.TryGetValue(def.Key, out var value) && Math.Abs(value) > 1e-9)
            {
                aggregated.Add(new TreeStatValue(
                    Key: def.Key,
                    LabelEn: def.LabelEn,
                    LabelZh: def.LabelZh,
                    Value: Math.Round(value, 2),
                    Unit: def.Unit));
            }
        }

        return new TreeLayerStats(
            AggregatedStats: aggregated,
            RawStatsEn: rawStatsEn,
            RawStatsZh: rawStatsZh,
            TotalStrength: totalStr,
            TotalDexterity: totalDex,
            TotalIntelligence: totalInt);
    }

    private static void ParseStatLine(
        TreeNode node,
        string lineEn,
        string lineZh,
        Dictionary<string, double> totals,
        List<UnimplementedMechanicNote> unimplemented,
        HashSet<string> unimplementedKeys,
        ref bool parsedStr,
        ref bool parsedDex,
        ref bool parsedInt)
    {
        // 1. Resistance penetration: aggregate deterministic % AND explicitly mark unimplemented for DPS
        if (PenetrationRegex().Match(lineEn) is { Success: true } penMatch)
        {
            var penVal = ParseDouble(penMatch.Groups[1].Value);
            var penType = penMatch.Groups[2].Value;
            if (!string.Equals(penType, "Chaos", StringComparison.OrdinalIgnoreCase))
                AddBucket(totals, "ele_penetration_pct", penVal);

            AddUnimplemented(
                unimplemented,
                unimplementedKeys,
                node,
                lineEn,
                lineZh,
                "Resistance penetration effectiveness depends on enemy resistance; DPS is not fabricated.",
                "抗性穿透收益取决于目标实际抗性，不输出伪造 DPS。");
            return;
        }

        // 2. Extra projectiles: aggregate deterministic count AND explicitly mark unimplemented for DPS
        if (SingleExtraProjectileRegex().IsMatch(lineEn))
        {
            AddBucket(totals, "extra_projectiles", 1);
            AddUnimplemented(
                unimplemented,
                unimplementedKeys,
                node,
                lineEn,
                lineZh,
                "Additional projectiles affect coverage and skill-specific overlap/shotgunning; DPS is not fabricated.",
                "额外投射物影响清图覆盖与技能重叠机制，不输出伪造 DPS。");
            return;
        }

        if (MultiExtraProjectileRegex().Match(lineEn) is { Success: true } multiProjMatch)
        {
            var count = ParseDouble(multiProjMatch.Groups[1].Value);
            AddBucket(totals, "extra_projectiles", count);
            AddUnimplemented(
                unimplemented,
                unimplementedKeys,
                node,
                lineEn,
                lineZh,
                "Additional projectiles affect coverage and skill-specific overlap/shotgunning; DPS is not fabricated.",
                "额外投射物影响清图覆盖与技能重叠机制，不输出伪造 DPS。");
            return;
        }

        // 3. Detect conditional / complex / proc / multiplicative mechanics BEFORE simple additive regexes
        if (TryMatchConditionalMechanic(lineEn, out var condReasonEn, out var condReasonZh))
        {
            AddUnimplemented(unimplemented, unimplementedKeys, node, lineEn, lineZh, condReasonEn, condReasonZh);
            return;
        }

        // 4. Flat attributes
        if (SingleAttributeRegex().Match(lineEn) is { Success: true } attrMatch)
        {
            var val = ParseDouble(attrMatch.Groups[1].Value);
            var target = attrMatch.Groups[2].Value.ToLowerInvariant();
            switch (target)
            {
                case "strength":
                    AddBucket(totals, "strength", val);
                    parsedStr = true;
                    return;
                case "dexterity":
                    AddBucket(totals, "dexterity", val);
                    parsedDex = true;
                    return;
                case "intelligence":
                    AddBucket(totals, "intelligence", val);
                    parsedInt = true;
                    return;
                case "all attributes":
                    AddBucket(totals, "all_attributes", val);
                    parsedStr = parsedDex = parsedInt = true;
                    return;
            }
        }

        if (DualAttributeRegex().Match(lineEn) is { Success: true } dualAttrMatch)
        {
            var val = ParseDouble(dualAttrMatch.Groups[1].Value);
            ApplySingleAttribute(dualAttrMatch.Groups[2].Value, val, totals, ref parsedStr, ref parsedDex, ref parsedInt);
            ApplySingleAttribute(dualAttrMatch.Groups[3].Value, val, totals, ref parsedStr, ref parsedDex, ref parsedInt);
            return;
        }

        // 5. Flat numeric stats
        if (FlatStatRegex().Match(lineEn) is { Success: true } flatMatch)
        {
            var val = ParseDouble(flatMatch.Groups[1].Value);
            var key = flatMatch.Groups[2].Value.ToLowerInvariant() switch
            {
                "maximum life" => "max_life_flat",
                "maximum mana" => "max_mana_flat",
                "maximum energy shield" => "max_es_flat",
                "accuracy rating" => "accuracy_flat",
                "evasion rating" => "evasion_flat",
                "armour" => "armour_flat",
                "spirit" => "spirit_flat",
                _ => null
            };
            if (key is not null)
            {
                AddBucket(totals, key, val);
                return;
            }
        }

        // 6. Resistances
        if (ResistanceRegex().Match(lineEn) is { Success: true } resMatch)
        {
            var val = ParseDouble(resMatch.Groups[1].Value);
            var key = resMatch.Groups[2].Value.ToLowerInvariant() switch
            {
                "fire" => "fire_res",
                "cold" => "cold_res",
                "lightning" => "lightning_res",
                "chaos" => "chaos_res",
                "all elemental" or "elemental" => "all_ele_res",
                _ => null
            };
            if (key is not null)
            {
                AddBucket(totals, key, val);
                return;
            }
        }

        if (DualResistanceRegex().Match(lineEn) is { Success: true } dualResMatch)
        {
            var val = ParseDouble(dualResMatch.Groups[1].Value);
            ApplySingleResistance(dualResMatch.Groups[2].Value, val, totals);
            ApplySingleResistance(dualResMatch.Groups[3].Value, val, totals);
            return;
        }

        // 7. Minion damage phrasing
        if (MinionDamageRegex().Match(lineEn) is { Success: true } minionMatch)
        {
            var val = ParseDouble(minionMatch.Groups[1].Value);
            var sign = string.Equals(minionMatch.Groups[2].Value, "reduced", StringComparison.OrdinalIgnoreCase) ? -1.0 : 1.0;
            AddBucket(totals, "minion_damage_pct", val * sign);
            return;
        }

        // 8. Regenerate X% of Life/Mana per second
        if (FlatRegenPercentRegex().Match(lineEn) is { Success: true } regenMatch)
        {
            var val = ParseDouble(regenMatch.Groups[1].Value);
            var key = string.Equals(regenMatch.Groups[2].Value, "Life", StringComparison.OrdinalIgnoreCase)
                ? "life_regen_pct"
                : "mana_regen_pct";
            AddBucket(totals, key, val);
            return;
        }

        // 9. Simple additive "% increased / reduced <Target>"
        if (PercentModifierRegex().Match(lineEn) is { Success: true } pctMatch)
        {
            var val = ParseDouble(pctMatch.Groups[1].Value);
            var sign = string.Equals(pctMatch.Groups[2].Value, "reduced", StringComparison.OrdinalIgnoreCase) ? -1.0 : 1.0;
            var target = pctMatch.Groups[3].Value.Trim();

            if (PercentTargetToKey.TryGetValue(target, out var bucketKey))
            {
                AddBucket(totals, bucketKey, val * sign);
                return;
            }
        }

        // 10. Anything else not cleanly mapped into a deterministic additive stat -> record transparently!
        AddUnimplemented(
            unimplemented,
            unimplementedKeys,
            node,
            lineEn,
            lineZh,
            "Mechanic is not modeled as a simple additive stat; omitted from numeric totals and DPS.",
            "该词缀机制不属于简单线性叠加属性，未纳入数值汇总或伪造 DPS。");
    }

    private static bool TryMatchConditionalMechanic(string lineEn, out string reasonEn, out string reasonZh)
    {
        foreach (var (token, en, zh) in ConditionalTokens)
        {
            if (lineEn.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                reasonEn = en;
                reasonZh = zh;
                return true;
            }
        }

        reasonEn = string.Empty;
        reasonZh = string.Empty;
        return false;
    }

    private static void ApplySingleAttribute(
        string attrName,
        double val,
        Dictionary<string, double> totals,
        ref bool parsedStr,
        ref bool parsedDex,
        ref bool parsedInt)
    {
        switch (attrName.ToLowerInvariant())
        {
            case "strength":
                AddBucket(totals, "strength", val);
                parsedStr = true;
                break;
            case "dexterity":
                AddBucket(totals, "dexterity", val);
                parsedDex = true;
                break;
            case "intelligence":
                AddBucket(totals, "intelligence", val);
                parsedInt = true;
                break;
        }
    }

    private static void ApplySingleResistance(string resName, double val, Dictionary<string, double> totals)
    {
        var key = resName.ToLowerInvariant() switch
        {
            "fire" => "fire_res",
            "cold" => "cold_res",
            "lightning" => "lightning_res",
            "chaos" => "chaos_res",
            _ => null
        };
        if (key is not null)
            AddBucket(totals, key, val);
    }

    private static double ResolveGenericAttributeAmount(TreeNode node)
    {
        foreach (var stat in node.Stats)
        {
            if (GenericAttributeAmountRegex().Match(stat.Trim()) is { Success: true } m)
                return ParseDouble(m.Groups[1].Value);
        }

        return 5.0;
    }

    private static void AddUnimplemented(
        List<UnimplementedMechanicNote> list,
        HashSet<string> seen,
        TreeNode node,
        string statEn,
        string statZh,
        string reasonEn,
        string reasonZh)
    {
        var dedupeKey = $"{node.Id}|{statEn}";
        if (!seen.Add(dedupeKey))
            return;

        list.Add(new UnimplementedMechanicNote(
            NodeId: node.Id,
            NodeName: node.Name,
            NodeNameZh: node.NameZh,
            StatEn: statEn,
            StatZh: statZh,
            ReasonEn: reasonEn,
            ReasonZh: reasonZh));
    }

    private static void AddBucket(Dictionary<string, double> totals, string key, double delta)
    {
        if (!DefinitionsByKey.ContainsKey(key))
            return;

        totals[key] = totals.GetValueOrDefault(key) + delta;
    }

    private static List<string> UnionDistinct(IReadOnlyList<string> first, IReadOnlyList<string> second)
    {
        var result = new List<string>(first.Count + second.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in first)
        {
            if (seen.Add(id))
                result.Add(id);
        }

        foreach (var id in second)
        {
            if (seen.Add(id))
                result.Add(id);
        }

        return result;
    }

    private static double ParseDouble(string text)
    {
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : 0.0;
    }

    private static string FormatNum(double value)
    {
        return Math.Abs(value - Math.Round(value)) < 1e-9
            ? ((int)Math.Round(value)).ToString(CultureInfo.InvariantCulture)
            : value.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
