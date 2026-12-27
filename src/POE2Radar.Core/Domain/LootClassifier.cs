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
        "Rust Spike", "鐵鏽之釘", "铁锈之钉", "Memorial Key", "紀念鑰匙", "纪念钥匙", "任務物品", "任务物品",
        "Gembloom Skull", "寶石花顱骨", "宝石花颅骨"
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
        "精魂寶石", "精魂宝石", "Skill Gem", "Support Gem", "Spirit Gem",
        "SkillGem", "SupportGem", "SpiritGem", "寶石", "宝石"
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
        "/Flasks/", "Flask", "藥劑", "药剂", "Charm", "Talisman", "護符", "护符", "咒符", "魔符"
    ];

    private static readonly string[] EquipmentKeywords =
    [
        "/Weapons/", "/Armours/", "/Rings/", "/Amulets/", "/Belts/", "/Quivers/", "/Jewels/",
        "Bow", "Quiver", "Crossbow", "Wand", "Staff", "Sceptre", "Mace", "Quarterstaff", "Spear", "Shield", "Buckler", "Focus", "Dagger", "Sword", "Axe", "Claw", "Flail",
        "Helm", "Hood", "Mask", "Circlet", "Cap", "Crown",
        "Vest", "Garb", "Jacket", "Armour", "Robe", "Coat", "Cuirass", "Mail", "Brigandine",
        "Gloves", "Gauntlets", "Mitts", "Bracers", "Wraps",
        "Boots", "Greaves", "Shoes", "Sandals", "Slippers",
        "Ring", "Amulet", "Belt", "Sash", "Jewel",
        "弓", "箭袋", "弩", "法杖", "權杖", "权杖", "法器", "聚能器", "匕首", "短劍", "長劍", "巨劍", "劍", "剑", "斧", "爪", "錘", "鎚", "锤", "細杖", "细杖", "長杖", "长杖", "戰杖", "战杖", "長矛", "长矛", "連枷", "盾",
        "頭盔", "头盔", "兜帽", "法帽", "頭環", "头环", "巨盔", "胸甲", "護甲", "护甲", "外套", "長袍", "长袍", "法袍", "鎖甲", "锁甲",
        "手套", "護手", "护手", "腕甲", "裹手", "長靴", "长靴", "鞋子", "便鞋", "護脛", "护胫",
        "戒指", "指環", "指环", "項鍊", "项链", "護身符", "护身符", "腰帶", "腰带", "珠寶", "珠宝"
    ];

    private static readonly string[] OffClassWeaponKeywords =
    [
        "Bow", "Quiver", "Crossbow", "Mace", "Quarterstaff", "Staff", "Spear", "Flail", "Axe", "Sword", "Dagger", "Claw", "Shield", "Buckler",
        "弓", "箭袋", "弩", "錘", "鎚", "锤", "細杖", "细杖", "長杖", "长杖", "戰杖", "战杖", "長矛", "长矛", "連枷", "斧", "劍", "剑", "匕首", "爪", "盾"
    ];

    public static ClassifiedLoot Classify(
        string metadata,
        string label,
        bool pickupGold = true,
        bool pickupCurrency = true,
        bool pickupGems = true,
        bool pickupEquipment = true,
        bool pickupFlasks = true,
        IReadOnlyList<string>? preferredWeaponTypes = null,
        IReadOnlyCollection<string>? emptyEquipmentSlots = null)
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
            return new ClassifiedLoot(LootKind.Currency, 97, pickupCurrency, "高价值通货", text, meta);

        if (ContainsAny(combined, GemKeywords))
            return new ClassifiedLoot(LootKind.SkillGem, 96, pickupGems, "技能/辅助宝石", text, meta);

        if (ContainsAny(combined, BasicCurrencyKeywords))
            return new ClassifiedLoot(LootKind.Currency, 86, pickupCurrency, "基础通货", text, meta);

        if (ContainsAny(combined, FlaskKeywords))
        {
            // User directive: ALWAYS pick up Charms (護符/咒符/Charm, prio=93) and Magic/Blue+ Flasks (prio=89)
            // immediately even during fast en-route sprints!
            var isCharm = combined.Contains("Charm", StringComparison.OrdinalIgnoreCase)
                || combined.Contains("護符", StringComparison.Ordinal) || combined.Contains("护符", StringComparison.Ordinal)
                || combined.Contains("咒符", StringComparison.Ordinal) || combined.Contains("魔符", StringComparison.Ordinal)
                || combined.Contains("Talisman", StringComparison.OrdinalIgnoreCase);
            if (isCharm)
                return new ClassifiedLoot(LootKind.Flask, 93, pickupFlasks, "护符", text, meta);

            var isValuableFlask = combined.Contains("Magic", StringComparison.OrdinalIgnoreCase)
                || combined.Contains("Rare", StringComparison.OrdinalIgnoreCase)
                || combined.Contains("Unique", StringComparison.OrdinalIgnoreCase)
                || combined.Contains("良質", StringComparison.Ordinal) || combined.Contains("良质", StringComparison.Ordinal)
                || combined.Contains("大型", StringComparison.Ordinal) || combined.Contains("宏偉", StringComparison.Ordinal)
                || combined.Contains("巨型", StringComparison.Ordinal) || combined.Contains("終極", StringComparison.Ordinal)
                || text.Contains("的", StringComparison.Ordinal) || text.Contains("之", StringComparison.Ordinal)
                || text.Contains(" of ", StringComparison.OrdinalIgnoreCase);
            return isValuableFlask
                ? new ClassifiedLoot(LootKind.Flask, 89, pickupFlasks, "魔法药剂", text, meta)
                : new ClassifiedLoot(LootKind.Flask, 72, pickupFlasks, "药剂", text, meta);
        }

        if (ContainsAny(combined, EquipmentKeywords))
        {
            var isConfirmedRareOrUnique = text.Contains('\n')
                || combined.Contains("Unique", StringComparison.OrdinalIgnoreCase)
                || combined.Contains("傳奇", StringComparison.Ordinal)
                || combined.Contains("传奇", StringComparison.Ordinal)
                || combined.Contains("Rare", StringComparison.OrdinalIgnoreCase);

            var matchesEmptySlot = MatchesEmptySlot(combined, emptyEquipmentSlots);
            var isPreferredWeapon = preferredWeaponTypes is { Count: > 0 }
                && (preferredWeaponTypes.Any(w => !string.IsNullOrWhiteSpace(w) && combined.Contains(w, StringComparison.OrdinalIgnoreCase))
                    || (preferredWeaponTypes.Any(w => w.Contains("Bow", StringComparison.OrdinalIgnoreCase))
                        && (combined.Contains("Quiver", StringComparison.OrdinalIgnoreCase) || combined.Contains("箭袋", StringComparison.Ordinal)))
                    || (preferredWeaponTypes.Any(w => w.Contains("Wand", StringComparison.OrdinalIgnoreCase) || w.Contains("Sceptre", StringComparison.OrdinalIgnoreCase))
                        && (combined.Contains("Focus", StringComparison.OrdinalIgnoreCase) || combined.Contains("法器", StringComparison.Ordinal))));
            var isJewelleryOrBoots = combined.Contains("Ring", StringComparison.OrdinalIgnoreCase)
                || combined.Contains("Amulet", StringComparison.OrdinalIgnoreCase)
                || combined.Contains("Belt", StringComparison.OrdinalIgnoreCase)
                || combined.Contains("Boots", StringComparison.OrdinalIgnoreCase)
                || combined.Contains("戒指", StringComparison.Ordinal) || combined.Contains("指環", StringComparison.Ordinal)
                || combined.Contains("項鍊", StringComparison.Ordinal) || combined.Contains("项链", StringComparison.Ordinal)
                || combined.Contains("腰帶", StringComparison.Ordinal) || combined.Contains("腰带", StringComparison.Ordinal)
                || combined.Contains("靴", StringComparison.Ordinal) || combined.Contains("鞋", StringComparison.Ordinal);

            // Efficiency filter (user directive): ALWAYS pick up Confirmed Rare/Unique, Empty-Slot gear,
            // preferred class weapons, jewellery, and boots; skip 1-line white/blue off-class weapons & filled-slot white armor!
            if (isConfirmedRareOrUnique)
                return new ClassifiedLoot(LootKind.Equipment, 94, pickupEquipment, "稀有/传奇装备", text, meta);

            // User directive: Sceptres (+Max Spirit / +Minion Skill Levels) are top-priority Witch leveling drops;
            // ALWAYS pick up Sceptres en route (prio 88 >= 86) to inspect for Spirit & Minion Levels!
            var isSceptre = combined.Contains("Sceptre", StringComparison.OrdinalIgnoreCase)
                || combined.Contains("權杖", StringComparison.Ordinal) || combined.Contains("权杖", StringComparison.Ordinal);
            if (isSceptre)
                return new ClassifiedLoot(LootKind.Equipment, 88, pickupEquipment, "召唤权杖", text, meta);

            if (matchesEmptySlot)
                return new ClassifiedLoot(LootKind.Equipment, 92, pickupEquipment, "空槽位必捡装备", text, meta);

            var isOffClassWeapon = preferredWeaponTypes is { Count: > 0 }
                && !isPreferredWeapon
                && ContainsAny(combined, OffClassWeaponKeywords);
            if (isOffClassWeapon && !string.IsNullOrWhiteSpace(text))
                return new ClassifiedLoot(LootKind.Equipment, 20, false, "非本职业白/蓝武器(跳过)", text, meta);

            if (isPreferredWeapon)
                return new ClassifiedLoot(LootKind.Equipment, 88, pickupEquipment, "本职业武器", text, meta);

            if (isJewelleryOrBoots)
                return new ClassifiedLoot(LootKind.Equipment, 87, pickupEquipment, "首饰/移速鞋", text, meta);

            var looksMagic = text.Contains("之", StringComparison.Ordinal) || text.Contains("的", StringComparison.Ordinal) || text.Contains(" of ", StringComparison.OrdinalIgnoreCase);
            if (looksMagic)
                return new ClassifiedLoot(LootKind.Equipment, 84, pickupEquipment, "魔法装备", text, meta);

            var hasObservedSlots = emptyEquipmentSlots is not null;
            if (hasObservedSlots && !string.IsNullOrWhiteSpace(text) && !looksMagic)
                return new ClassifiedLoot(LootKind.Equipment, 25, false, "已有栏位白装(跳过)", text, meta);

            return new ClassifiedLoot(LootKind.Equipment, 70, pickupEquipment, "装备", text, meta);
        }

        // Generic WorldItem fallback (entity exists on ground with no parsed label yet)
        if (meta.Contains("WorldItem", StringComparison.OrdinalIgnoreCase) || meta.Contains("/Items/", StringComparison.OrdinalIgnoreCase))
            return new ClassifiedLoot(LootKind.Equipment, 64, pickupEquipment || pickupCurrency, "地面掉落", text, meta);

        return new ClassifiedLoot(LootKind.Other, 0, false, "其他", text, meta);
    }

    private static bool MatchesEmptySlot(string combined, IReadOnlyCollection<string>? emptySlots)
    {
        if (emptySlots is null || emptySlots.Count == 0) return false;
        foreach (var slot in emptySlots)
        {
            if (string.IsNullOrWhiteSpace(slot)) continue;
            var s = slot.Trim();
            if (s.StartsWith("Ring", StringComparison.OrdinalIgnoreCase)
                && (combined.Contains("Ring", StringComparison.OrdinalIgnoreCase) || combined.Contains("戒指", StringComparison.Ordinal) || combined.Contains("指環", StringComparison.Ordinal)))
                return true;
            if (s.Equals("Amulet", StringComparison.OrdinalIgnoreCase)
                && (combined.Contains("Amulet", StringComparison.OrdinalIgnoreCase) || combined.Contains("項鍊", StringComparison.Ordinal) || combined.Contains("项链", StringComparison.Ordinal) || combined.Contains("護身符", StringComparison.Ordinal)))
                return true;
            if (s.StartsWith("Charm", StringComparison.OrdinalIgnoreCase)
                && (combined.Contains("Charm", StringComparison.OrdinalIgnoreCase) || combined.Contains("護符", StringComparison.Ordinal) || combined.Contains("护符", StringComparison.Ordinal) || combined.Contains("咒符", StringComparison.Ordinal)))
                return true;
            if (s.Equals("Belt", StringComparison.OrdinalIgnoreCase)
                && (combined.Contains("Belt", StringComparison.OrdinalIgnoreCase) || combined.Contains("Sash", StringComparison.OrdinalIgnoreCase) || combined.Contains("腰帶", StringComparison.Ordinal) || combined.Contains("腰带", StringComparison.Ordinal)))
                return true;
            if ((s.Equals("Helm", StringComparison.OrdinalIgnoreCase) || s.Equals("Helmet", StringComparison.OrdinalIgnoreCase))
                && (combined.Contains("Helm", StringComparison.OrdinalIgnoreCase) || combined.Contains("Hood", StringComparison.OrdinalIgnoreCase) || combined.Contains("Circlet", StringComparison.OrdinalIgnoreCase) || combined.Contains("Cap", StringComparison.OrdinalIgnoreCase) || combined.Contains("Crown", StringComparison.OrdinalIgnoreCase) || combined.Contains("頭盔", StringComparison.Ordinal) || combined.Contains("兜帽", StringComparison.Ordinal)))
                return true;
            if (s.Equals("BodyArmour", StringComparison.OrdinalIgnoreCase)
                && (combined.Contains("Armour", StringComparison.OrdinalIgnoreCase) || combined.Contains("Robe", StringComparison.OrdinalIgnoreCase) || combined.Contains("Vest", StringComparison.OrdinalIgnoreCase) || combined.Contains("Coat", StringComparison.OrdinalIgnoreCase) || combined.Contains("Garb", StringComparison.OrdinalIgnoreCase) || combined.Contains("長袍", StringComparison.Ordinal) || combined.Contains("胸甲", StringComparison.Ordinal) || combined.Contains("外套", StringComparison.Ordinal)))
                return true;
            if (s.Equals("Gloves", StringComparison.OrdinalIgnoreCase)
                && (combined.Contains("Gloves", StringComparison.OrdinalIgnoreCase) || combined.Contains("Mitts", StringComparison.OrdinalIgnoreCase) || combined.Contains("Wraps", StringComparison.OrdinalIgnoreCase) || combined.Contains("Bracers", StringComparison.OrdinalIgnoreCase) || combined.Contains("手套", StringComparison.Ordinal) || combined.Contains("護手", StringComparison.Ordinal)))
                return true;
            if (s.Equals("Boots", StringComparison.OrdinalIgnoreCase)
                && (combined.Contains("Boots", StringComparison.OrdinalIgnoreCase) || combined.Contains("Shoes", StringComparison.OrdinalIgnoreCase) || combined.Contains("Sandals", StringComparison.OrdinalIgnoreCase) || combined.Contains("Slippers", StringComparison.OrdinalIgnoreCase) || combined.Contains("靴", StringComparison.Ordinal) || combined.Contains("鞋", StringComparison.Ordinal)))
                return true;
        }
        return false;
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
