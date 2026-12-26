namespace POE2Radar.Core.Domain;

public enum LootKind
{
    QuestItem,
    Currency,
    SkillGem,
    Gold,
    Equipment,
    Flask,
    Other
}

public sealed record ClassifiedLoot(
    LootKind Kind,
    int Priority,
    bool ShouldPickup,
    string CategoryZh,
    string Label,
    string Metadata);

/// <summary>
/// Pure domain classifier for PoE2 ground drops (quest items, currency, uncut gems, gold,
/// flasks, and build-relevant equipment) across EN / Traditional ZH / Simplified ZH labels and metadata paths.
/// </summary>
public static class LootClassifier
{
    private static readonly string[] NonLootExclusions =
    [
        "/Terrain/", "/NPC/", "/Chests", "AreaTransition", "Waypoint", "Checkpoint",
        "HealingWell", "Stash", "Portal", "Bench", "Altar", "Shrine", "Lever", "Door",
        "儲物箱", "储物箱", "寶箱", "宝箱", "傳送點", "传送点", "檢查點", "检查点", "治療之井", "治疗之井"
    ];

    private static readonly string[] QuestKeywords =
    [
        "/QuestItems/", "QuestItem", "Una's Lute", "烏娜的魯特琴", "乌娜的鲁特琴",
        "Renly's Tools", "倫利的工具", "伦利的工具", "Runic", "Runed", "符文石", "符文之釘", "符文之钉",
        "Rust Spike", "鐵鏽之釘", "铁锈之钉", "Memorial Key", "紀念鑰匙", "纪念钥匙", "任務物品", "任务物品"
    ];

    private static readonly string[] HighCurrencyKeywords =
    [
        "Exalted", "崇高", "Divine", "神聖", "神圣", "Chaos", "混沌",
        "Regal", "富豪", "Alchemy", "點金", "点金", "Vaal", "瓦爾", "瓦尔",
        "Artificer", "工匠", "Jeweller", "珠寶匠", "珠宝匠", "Gemcutter", "寶石匠", "宝石匠",
        "Mirror", "卡蘭德", "Chance", "機會", "机会", "Annulment", "剝離", "剥离",
        "Glassblower", "玻璃彈珠", "Blacksmith", "磨刀石", "Armourer", "護甲片", "护甲片",
        "Arcanist", "蝕刻", "Rune", "符文", "Soul Core", "靈魂核心", "灵魂核心"
    ];

    private static readonly string[] GemKeywords =
    [
        "/Gems/", "Uncut", "未切割", "技能寶石", "技能宝石", "輔助寶石", "辅助宝石",
        "精魂寶石", "精魂宝石", "Skill Gem", "Support Gem", "Spirit Gem"
    ];

    private static readonly string[] BasicCurrencyKeywords =
    [
        "/Currency/", "Transmutation", "蛻變", "蜕变", "Augmentation", "增幅",
        "Wisdom", "知識卷軸", "知识卷轴", "Scroll", "卷軸", "卷轴",
        "Shard", "碎片", "Essence", "精髓", "Orb", "寶珠", "宝珠"
    ];

    private static readonly string[] GoldKeywords =
    [
        "Gold", "金幣", "金币"
    ];

    private static readonly string[] FlaskKeywords =
    [
        "/Flasks/", "Flask", "藥劑", "药剂", "Charm", "Talisman", "護符", "护符", "魔符"
    ];

    private static readonly string[] EquipmentKeywords =
    [
        "/Weapons/", "/Armours/", "/Rings/", "/Amulets/", "/Belts/", "/Quivers/", "/Jewels/",
        "Bow", "Quiver", "Crossbow", "Wand", "Staff", "Sceptre", "Mace", "Quarterstaff", "Spear", "Shield",
        "Helm", "Hood", "Mask", "Circlet", "Cap", "Crown",
        "Vest", "Garb", "Jacket", "Armour", "Robe", "Coat", "Cuirass", "Mail", "Brigandine",
        "Gloves", "Gauntlets", "Mitts", "Bracers", "Wraps",
        "Boots", "Greaves", "Shoes", "Sandals", "Slippers",
        "Ring", "Amulet", "Belt", "Sash", "Jewel",
        "弓", "箭袋", "弩", "法杖", "權杖", "权杖", "頭盔", "头盔", "兜帽", "胸甲", "護甲", "护甲", "外套", "長袍", "长袍",
        "手套", "護手", "护手", "長靴", "长靴", "鞋子", "護脛", "护胫", "戒指", "指環", "指环", "項鍊", "项链", "護身符", "护身符", "腰帶", "腰带", "珠寶", "珠宝"
    ];

    public static ClassifiedLoot Classify(
        string metadata,
        string label,
        bool pickupGold = true,
        bool pickupCurrency = true,
        bool pickupGems = true,
        bool pickupEquipment = true,
        bool pickupFlasks = true,
        IReadOnlyList<string>? preferredWeaponTypes = null)
    {
        var meta = metadata ?? "";
        var text = label ?? "";
        var combined = string.IsNullOrEmpty(text) ? meta : $"{meta} {text}";

        if (string.IsNullOrWhiteSpace(combined) || ContainsAny(combined, NonLootExclusions))
            return new ClassifiedLoot(LootKind.Other, 0, false, "非拾取物", text, meta);

        if (ContainsAny(combined, QuestKeywords))
            return new ClassifiedLoot(LootKind.QuestItem, 100, true, "任务物品", text, meta);

        if (ContainsAny(combined, GoldKeywords))
            return new ClassifiedLoot(LootKind.Gold, 80, pickupGold, "金币", text, meta);

        if (ContainsAny(combined, HighCurrencyKeywords))
            return new ClassifiedLoot(LootKind.Currency, 96, pickupCurrency, "高价值通货", text, meta);

        if (ContainsAny(combined, GemKeywords))
            return new ClassifiedLoot(LootKind.SkillGem, 92, pickupGems, "技能/辅助宝石", text, meta);

        if (ContainsAny(combined, BasicCurrencyKeywords))
            return new ClassifiedLoot(LootKind.Currency, 86, pickupCurrency, "基础通货", text, meta);

        if (ContainsAny(combined, FlaskKeywords))
            return new ClassifiedLoot(LootKind.Flask, 62, pickupFlasks, "药剂/护符", text, meta);

        if (ContainsAny(combined, EquipmentKeywords))
        {
            var prio = 70;
            if (preferredWeaponTypes is { Count: > 0 } && preferredWeaponTypes.Any(w => !string.IsNullOrWhiteSpace(w) && combined.Contains(w, StringComparison.OrdinalIgnoreCase)))
                prio = 82;
            else if (combined.Contains("Ring", StringComparison.OrdinalIgnoreCase) || combined.Contains("Amulet", StringComparison.OrdinalIgnoreCase)
                     || combined.Contains("Belt", StringComparison.OrdinalIgnoreCase) || combined.Contains("Boots", StringComparison.OrdinalIgnoreCase)
                     || combined.Contains("戒指", StringComparison.Ordinal) || combined.Contains("項鍊", StringComparison.Ordinal) || combined.Contains("项链", StringComparison.Ordinal)
                     || combined.Contains("腰帶", StringComparison.Ordinal) || combined.Contains("腰带", StringComparison.Ordinal) || combined.Contains("靴", StringComparison.Ordinal) || combined.Contains("鞋", StringComparison.Ordinal))
                prio = 78;

            return new ClassifiedLoot(LootKind.Equipment, prio, pickupEquipment, "装备", text, meta);
        }

        // Generic WorldItem fallback (entity exists on ground with no parsed label yet)
        if (meta.Contains("WorldItem", StringComparison.OrdinalIgnoreCase) || meta.Contains("/Items/", StringComparison.OrdinalIgnoreCase))
            return new ClassifiedLoot(LootKind.Equipment, 64, pickupEquipment || pickupCurrency, "地面掉落", text, meta);

        return new ClassifiedLoot(LootKind.Other, 0, false, "其他", text, meta);
    }

    private static bool ContainsAny(string haystack, string[] needles)
    {
        for (int i = 0; i < needles.Length; i++)
        {
            if (haystack.Contains(needles[i], StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}
